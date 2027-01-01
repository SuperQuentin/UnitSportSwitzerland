using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>What <see cref="CadastreGeoPackage"/> has read so far, summed over every query.</summary>
public sealed class CadastreReport
{
    private const int MaxUnknownValues = 50;

    public Dictionary<CoverClass, long> Areas { get; } = new();
    public long Buildings, Water, NoClass, BadGeometry, Oversized;
    /// <summary>Values no class is mapped to, sanitised, with their counts; past 50 of them all go under "(others)".</summary>
    public Dictionary<string, long> Unknown { get; } = new(StringComparer.Ordinal);

    internal void AddUnknown(string value)
    {
        string key = CadastreClasses.Sanitise(value);
        if (Unknown.Count >= MaxUnknownValues && !Unknown.ContainsKey(key)) key = "(others)";
        Unknown[key] = Unknown.GetValueOrDefault(key) + 1;
    }
}

/// <summary>
/// The land cover layer (<c>LCSF</c>) of a cadastral GeoPackage the person fetched themselves (#3565,
/// docs/notes/tools/cadastre-cover.md). No other layer is read: never parcels, EGRID or owners.
///
/// <para>
/// The file is untrusted. It is opened read only and immutable, without extensions and with SQLite's limits set;
/// only real tables are accepted (no view, no stand-in virtual table); no text read from it is ever put into SQL:
/// its table and column names are only compared with the constants here, and those constants are what is queried.
/// </para>
/// </summary>
public sealed class CadastreGeoPackage : ICadastreCover
{
    public const int MaxBlobBytes = 8 << 20;

    private const string Layer = "LCSF";
    // the class and geometry columns geodienste.ch serves in German, French and Italian, and the DMAV attribute
    private static readonly string[] ClassColumns = { "Art", "Genre", "Genere", "Bodenbedeckungsart" };
    private static readonly string[] GeometryColumns = { "geom", "geometry", "msGeometry", "shape", "the_geom" };

    private readonly string _path;
    private readonly string _query;
    private readonly int _srsId;

    /// <summary>The attribution line for the region's manifest sources.</summary>
    public string Attribution { get; }

    public CadastreReport Report { get; } = new();

    /// <exception cref="UnauthorizedAccessException">The canton is not on the allowlist.</exception>
    /// <exception cref="InvalidDataException">Not a land cover GeoPackage in LV95.</exception>
    public CadastreGeoPackage(string path, string canton)
    {
        if (!CantonPolicy.TryAllow(canton, out var text)) throw new UnauthorizedAccessException(text);
        Attribution = text;
        _path = Path.GetFullPath(path);
        if (!File.Exists(_path)) throw new FileNotFoundException("no such cadastre file", _path);

        try
        {
            using var conn = Open();
            foreach (var table in new[] { Layer, "gpkg_geometry_columns", "gpkg_spatial_ref_sys" })
                RequireTable(conn, table, virtualRtree: false);

            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = Command(conn, "select name from pragma_table_info($t)", ("$t", Layer)))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    columns.Add(r.GetString(0));
            string cls = ClassColumns.FirstOrDefault(columns.Contains)
                ?? throw new InvalidDataException($"{Layer} has none of the columns {string.Join(", ", ClassColumns)}");
            string geom = GeometryColumns.FirstOrDefault(columns.Contains)
                ?? throw new InvalidDataException($"{Layer} has none of the geometry columns {string.Join(", ", GeometryColumns)}");

            using (var cmd = Command(conn, """
                select g.srs_id from gpkg_geometry_columns g join gpkg_spatial_ref_sys s on s.srs_id = g.srs_id
                where g.table_name = $t collate nocase and g.column_name = $c collate nocase
                  and s.organization = 'EPSG' collate nocase and s.organization_coordsys_id = 2056
                """, ("$t", Layer), ("$c", geom)))
                _srsId = cmd.ExecuteScalar() is long id and >= int.MinValue and <= int.MaxValue
                    ? (int)id
                    : throw new InvalidDataException($"{Layer} is not in LV95 (EPSG:2056): export it in that system");

            string rtree = $"rtree_{Layer}_{geom}";
            RequireTable(conn, rtree, virtualRtree: true);

            // every name below is a constant of this class
            _query = $"""
                select case when typeof(t."{cls}") = 'text' then substr(t."{cls}", 1, 200) end,
                       t."{cls}" is null,
                       case when length(t."{geom}") <= {MaxBlobBytes} then t."{geom}" end,
                       length(t."{geom}")
                from "{Layer}" t join "{rtree}" r on t.rowid = r.id
                where r.maxx >= $minE and r.minx <= $maxE and r.maxy >= $minN and r.miny <= $maxN
                order by t.rowid
                """;
        }
        catch (SqliteException ex)
        {
            throw Unreadable(ex);
        }
    }

    public IEnumerable<CadastreArea> AreasIn(double minE, double minN, double maxE, double maxN)
    {
        // a connection per query, so queries may run on several threads
        using var conn = Open();
        using var cmd = Command(conn, _query, ("$minE", minE), ("$minN", minN), ("$maxE", maxE), ("$maxN", maxN));
        using var r = Guarded(() => cmd.ExecuteReader());
        var areas = new List<CadastreArea>();
        while (Guarded(r.Read))
        {
            areas.Clear();
            Guarded(() => Read(r, minE, minN, maxE, maxN, areas));
            foreach (var area in areas) yield return area;
        }
    }

    private bool Read(SqliteDataReader r, double minE, double minN, double maxE, double maxN, List<CadastreArea> into)
    {
        CadastreClasses.Kind kind = CadastreClasses.Kind.Unknown;
        CoverClass cover = CoverClass.Open;
        string? value = r.IsDBNull(0) ? null : r.GetString(0);
        if (value != null) kind = CadastreClasses.Map(value, out cover);

        lock (Report)
        {
            if (value == null)
            {
                if (r.GetInt64(1) != 0) Report.NoClass++;
                else Report.AddUnknown("(not text)");
                return false;
            }
            switch (kind)
            {
                case CadastreClasses.Kind.Building: Report.Buildings++; return false;
                case CadastreClasses.Kind.Water: Report.Water++; return false;
                case CadastreClasses.Kind.Unknown: Report.AddUnknown(value); return false;
            }
            if (r.IsDBNull(2))
            {
                if (!r.IsDBNull(3) && r.GetInt64(3) > MaxBlobBytes) Report.Oversized++;
                else Report.BadGeometry++;
                return false;
            }
        }

        List<(double E, double N)[][]> polygons;
        try
        {
            polygons = CadastreGeometry.Parse(r.GetValue(2) as byte[] ?? throw new InvalidDataException("not a blob"), _srsId);
        }
        catch (InvalidDataException)
        {
            lock (Report) Report.BadGeometry++;
            return false;
        }

        foreach (var rings in polygons)
        {
            var outer = rings[0];
            if (outer.Max(p => p.E) < minE || outer.Min(p => p.E) > maxE || outer.Max(p => p.N) < minN || outer.Min(p => p.N) > maxN)
                continue;
            into.Add(new CadastreArea(cover, rings));
        }
        lock (Report)
            if (into.Count > 0) Report.Areas[cover] = Report.Areas.GetValueOrDefault(cover) + into.Count;
        return true;
    }

    private SqliteConnection Open()
    {
        // a file: URI, for immutable: no journal or -wal beside the file is read, nothing is written
        string p = _path.Replace("%", "%25").Replace("?", "%3f").Replace("#", "%23").Replace('\\', '/');
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = (p.StartsWith('/') ? "file://" : "file:///") + p + "?immutable=1",
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        try
        {
            conn.Open();
            conn.EnableExtensions(false);
            raw.sqlite3_limit(conn.Handle, raw.SQLITE_LIMIT_LENGTH, 64 << 20);
            raw.sqlite3_limit(conn.Handle, raw.SQLITE_LIMIT_SQL_LENGTH, 10_000);
            raw.sqlite3_limit(conn.Handle, raw.SQLITE_LIMIT_COLUMN, 200);
            raw.sqlite3_limit(conn.Handle, raw.SQLITE_LIMIT_EXPR_DEPTH, 50);
            raw.sqlite3_limit(conn.Handle, raw.SQLITE_LIMIT_ATTACHED, 0);
            raw.sqlite3_limit(conn.Handle, raw.SQLITE_LIMIT_TRIGGER_DEPTH, 0);
            using var pragma = Command(conn, "pragma trusted_schema = off; pragma cell_size_check = on; pragma mmap_size = 0;");
            pragma.ExecuteNonQuery();
            return conn;
        }
        catch (SqliteException ex)
        {
            conn.Dispose();
            throw Unreadable(ex);
        }
    }

    private static void RequireTable(SqliteConnection conn, string name, bool virtualRtree)
    {
        using var cmd = Command(conn, "select type, sql from sqlite_master where name = $n collate nocase", ("$n", name));
        using var r = cmd.ExecuteReader();
        if (!r.Read()) throw new InvalidDataException($"no table {name} in the file");
        string type = r.GetString(0), sql = r.IsDBNull(1) ? "" : r.GetString(1);
        bool isVirtual = Regex.IsMatch(sql, @"^\s*CREATE\s+VIRTUAL\s", RegexOptions.IgnoreCase);
        bool ok = type == "table" && isVirtual == virtualRtree
            && (!virtualRtree || Regex.IsMatch(sql, @"\sUSING\s+rtree\b", RegexOptions.IgnoreCase));
        if (!ok) throw new InvalidDataException($"{name} is not a {(virtualRtree ? "spatial index" : "plain table")}");
    }

    private static SqliteCommand Command(SqliteConnection conn, string sql, params (string Name, object Value)[] values)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    private static T Guarded<T>(Func<T> read)
    {
        try { return read(); }
        catch (SqliteException ex) { throw Unreadable(ex); }
    }

    // SQLite's message may quote names out of the file
    private static InvalidDataException Unreadable(SqliteException ex) =>
        new($"unreadable cadastre file (SQLite {ex.SqliteErrorCode}): {CadastreClasses.Sanitise(ex.Message)}", ex);
}
