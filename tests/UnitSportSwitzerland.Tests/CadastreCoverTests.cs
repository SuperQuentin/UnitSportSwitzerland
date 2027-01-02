using Microsoft.Data.Sqlite;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The cadastral land cover reader (#3565), on GeoPackages made here: no real cadastral data.</summary>
public sealed class CadastreCoverTests : IDisposable
{
    private const double E = 2_596_000, N = 1_119_000;
    private readonly string _dir = Directory.CreateTempSubdirectory("cadastre").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    // ---- a GeoPackage of our own -------------------------------------------------------------------------------

    private string Gpkg(Action<Action<string, (string, object?)[]>> fill, string name = "a.gpkg", string cls = "Art", int srs = 2056, bool layer = true)
    {
        string path = Path.Combine(_dir, name);
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        conn.Open();
        void Exec(string sql, params (string, object?)[] values)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in values) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        Exec("create table gpkg_spatial_ref_sys(srs_name text, srs_id integer primary key, organization text, organization_coordsys_id integer, definition text)");
        Exec($"insert into gpkg_spatial_ref_sys values('x', {srs}, 'EPSG', {srs}, '')");
        Exec("create table gpkg_geometry_columns(table_name text, column_name text, geometry_type_name text, srs_id integer, z integer, m integer)");
        Exec($"insert into gpkg_geometry_columns values('LCSF', 'geom', 'MULTIPOLYGON', {srs}, 0, 0)");
        if (layer)
        {
            Exec($"create table LCSF(fid integer primary key, geom blob, \"{cls}\" text)");
            Exec("create virtual table rtree_LCSF_geom using rtree(id, minx, maxx, miny, maxy)");
        }
        fill(Exec);
        return path;
    }

    private static void Add(Action<string, (string, object?)[]> exec, object? value, byte[]? blob, double e = E, double n = N, string cls = "Art")
    {
        exec($"insert into LCSF(geom, \"{cls}\") values($g, $v)", new (string, object?)[] { ("$g", blob), ("$v", value) });
        exec("insert into rtree_LCSF_geom values(last_insert_rowid(), $a, $b, $c, $d)",
            new (string, object?)[] { ("$a", e), ("$b", e + 10), ("$c", n), ("$d", n + 10) });
    }

    private static (double, double)[] Square(double e, double n, double side) =>
        new[] { (e, n), (e + side, n), (e + side, n + side), (e, n + side), (e, n) };

    // ---- WKB ---------------------------------------------------------------------------------------------------

    private static byte[] Wkb(uint type, Action<BinaryWriter> body)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((byte)1);
        w.Write(type);
        body(w);
        return ms.ToArray();
    }

    private static void Points(BinaryWriter w, params (double, double)[] points)
    {
        w.Write(points.Length);
        foreach (var (e, n) in points) { w.Write(e); w.Write(n); }
    }

    private static byte[] Polygon(params (double, double)[][] rings) => Wkb(3, w =>
    {
        w.Write(rings.Length);
        foreach (var ring in rings) Points(w, ring);
    });

    private static byte[] Multi(uint type, params byte[][] parts) => Wkb(type, w =>
    {
        w.Write(parts.Length);
        foreach (var part in parts) w.Write(part);
    });

    private static byte[] Blob(byte[] wkb, int srs = 2056) =>
        new byte[] { (byte)'G', (byte)'P', 0, 1 }.Concat(BitConverter.GetBytes(srs)).Concat(wkb).ToArray();

    private static byte[] At(double e = E, double n = N) => Blob(Polygon(Square(e, n, 10)));

    private static List<CadastreArea> Read(CadastreGeoPackage cover) => cover.AreasIn(E - 1000, N - 1000, E + 1000, N + 1000).ToList();

    // ---- classes -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Art", CoverClass.PavedArea, "Strasse_Weg", "befestigt.Trottoir", "BAHN", "uebrige_befestigte", "Strasse, Weg")]
    [InlineData("Genre", CoverClass.PavedArea, "route_chemin", "trottoir", "chemin_de_fer", "revetement_dur.autre_revetement_dur")]
    [InlineData("Genere", CoverClass.PavedArea, "strada_sentiero", "marciapiede", "ferrovia")]
    [InlineData("Art", CoverClass.TownPaving, "Verkehrsinsel", "ilot", "spartitraffico")]
    [InlineData("Art", CoverClass.Park, "Gartenanlage", "jardin", "giardino")]
    [InlineData("Art", CoverClass.Open, "Acker_Wiese_Weide", "champ_pre_paturage", "campo_prato_pascolo")]
    [InlineData("Bodenbedeckungsart", CoverClass.Vineyard, "Reben", "Intensivkultur.Reben", "vigne", "vigna")]
    [InlineData("Art", CoverClass.Orchard, "uebrige_Intensivkultur", "autre_culture_intensive")]
    [InlineData("Art", CoverClass.Wetland, "Hoch_Flachmoor", "Schilfguertel", "Schilfgürtel", "tourbiere", "canneti")]
    [InlineData("Art", CoverClass.Forest, "geschlossener_Wald", "forêt_dense", "bosco_fitto")]
    [InlineData("Art", CoverClass.OpenForest, "Wytweide_dicht", "paturage_boise_ouvert")]
    [InlineData("Art", CoverClass.Woodland, "uebrige_bestockte", "autre_boisee")]
    [InlineData("Art", CoverClass.Rock, "Fels", "rocher", "roccia")]
    [InlineData("Art", CoverClass.Glacier, "Gletscher_Firn", "glacier_névé", "ghiacciaio_nevaio")]
    [InlineData("Art", CoverClass.Scree, "Geroell_Sand", "eboulis_sable")]
    [InlineData("Art", CoverClass.Quarry, "Abbau_Deponie", "graviere_decharge")]
    public void MapsTheSurveysValues(string column, CoverClass expected, params string[] values)
    {
        string path = Gpkg(x => { foreach (var v in values) Add(x, v, At(), cls: column); }, cls: column);
        var areas = Read(new CadastreGeoPackage(path, "VS"));
        Assert.Equal(values.Length, areas.Count);
        Assert.All(areas, a => Assert.Equal(expected, a.Class));
    }

    [Fact]
    public void SkipsAndCountsBuildingsWaterUnknownAndNoClass()
    {
        string path = Gpkg(x =>
        {
            foreach (var v in new object?[] { "Gebaeude", "batiment", "stehendes", "cours_eau", "Mars\u001b[2J\n\u202e", "Mars\u001b[2J\n\u202e", 7, null })
                Add(x, v, At());
        });
        var cover = new CadastreGeoPackage(path, "ge");
        Assert.Empty(Read(cover));
        var r = cover.Report;
        Assert.Equal((2, 2, 1), (r.Buildings, r.Water, r.NoClass));
        Assert.Equal(2, r.Unknown["Mars?[2J??"]);
        Assert.Equal(1, r.Unknown.Values.Sum() - 2);   // the number, not text
    }

    // ---- geometry ------------------------------------------------------------------------------------------------

    [Fact]
    public void KeepsHolesAndSplitsMultiPolygons()
    {
        byte[] holed = Polygon(Square(E, N, 100), Square(E + 10, N + 10, 10), Square(E + 40, N + 40, 10));
        string path = Gpkg(x => Add(x, "Fels", Blob(Multi(6, holed, Polygon(Square(E + 200, N, 20))))));
        var cover = new CadastreGeoPackage(path, "VS");
        var areas = Read(cover);
        Assert.Equal(2, areas.Count);
        Assert.Equal(new[] { 5, 5, 5 }, areas[0].Rings.Select(r => r.Length));
        Assert.Equal((E + 10, N + 10), areas[0].Rings[1][0]);
        Assert.Single(areas[1].Rings);
        Assert.Equal(2, cover.Report.Areas[CoverClass.Rock]);
    }

    [Fact]
    public void StrokesArcs()
    {
        // a half disc of radius 50: an arc closed by a straight line, as a curve polygon of a compound curve
        var arc = Wkb(8, w => Points(w, (E, N), (E + 50, N + 50), (E + 100, N)));
        var line = Wkb(2, w => Points(w, (E + 100, N), (E, N)));
        var ring = Multi(9, arc, line);
        string path = Gpkg(x => Add(x, "Fels", Blob(Multi(10, ring))));
        var points = Assert.Single(Read(new CadastreGeoPackage(path, "VS"))).Rings[0];
        Assert.True(points.Length > 20);
        Assert.Equal(points[0], points[^1]);
        Assert.All(points[..^1], p => Assert.Equal(50, Math.Sqrt(Math.Pow(p.E - E - 50, 2) + Math.Pow(p.N - N, 2)), 6));
        Assert.Equal(N + 50, points.Max(p => p.N), 0);
    }

    [Fact]
    public void RefusesBadGeometry()
    {
        byte[] Huge(uint count) => Blob(Wkb(3, w => { w.Write(1u); w.Write(count); }));
        var bad = new byte[]?[]
        {
            Blob(Polygon(Square(0, 0, 10))),                                   // outside LV95
            Blob(Polygon(new[] { (E, N), (double.NaN, N), (E, N + 1), (E, N) })),
            Blob(Polygon(Square(E, N, 10), new[] { (E, N), (E + 1, N), (E, N) })),   // a short hole
            Huge(uint.MaxValue), Huge(400_000),                                // counts the blob cannot hold
            Blob(Wkb(6, w => w.Write(100_000u))),
            Blob(Multi(7, Multi(7, Multi(7, Polygon(Square(E, N, 10)))))),     // nested too deep
            Blob(Wkb(1, w => { w.Write(E); w.Write(N); })),                    // a point
            Blob(Polygon(Square(E, N, 10)), srs: 4326),
            Blob(Polygon(Square(E, N, 10)))[..30],
            new byte[] { 1, 2, 3 },
            null,
        };
        string path = Gpkg(x =>
        {
            foreach (var blob in bad) Add(x, "Fels", blob);
            Add(x, "Fels", new byte[CadastreGeoPackage.MaxBlobBytes + 1]);
            Add(x, "Fels", At());
        });
        var cover = new CadastreGeoPackage(path, "VS");
        Assert.Single(Read(cover));
        Assert.Equal((bad.Length, 1), (cover.Report.BadGeometry, cover.Report.Oversized));
    }

    [Fact]
    public void AnswersByBox()
    {
        string path = Gpkg(x =>
        {
            Add(x, "Fels", At());
            Add(x, "Reben", At(E + 5000, N), e: E + 5000);
        });
        var cover = new CadastreGeoPackage(path, "VS");
        Assert.Equal(CoverClass.Vineyard, Assert.Single(cover.AreasIn(E + 4900, N - 100, E + 5100, N + 100)).Class);
        Assert.Empty(cover.AreasIn(E + 1000, N, E + 2000, N + 100));
    }

    // ---- the file is hostile -------------------------------------------------------------------------------------

    [Fact]
    public void RefusesAnythingButARealTableInLv95()
    {
        string view = Gpkg(x =>
        {
            x("create table other(fid integer primary key, geom blob, Art text)", Array.Empty<(string, object?)>());
            x("create view LCSF as select * from other", Array.Empty<(string, object?)>());
        }, "view.gpkg", layer: false);
        Assert.Contains("LCSF is not a plain table", Assert.Throws<InvalidDataException>(() => new CadastreGeoPackage(view, "VS")).Message);

        string fakeIndex = Gpkg(x =>
        {
            x("drop table rtree_LCSF_geom", Array.Empty<(string, object?)>());
            x("create view rtree_LCSF_geom as select 1 id, 0 minx, 0 maxx, 0 miny, 0 maxy", Array.Empty<(string, object?)>());
        }, "index.gpkg");
        Assert.Throws<InvalidDataException>(() => new CadastreGeoPackage(fakeIndex, "VS"));

        Assert.Throws<InvalidDataException>(() => new CadastreGeoPackage(Gpkg(_ => { }, "srs.gpkg", srs: 4326), "VS"));
        Assert.Throws<InvalidDataException>(() => new CadastreGeoPackage(Gpkg(_ => { }, "col.gpkg", cls: "Art\"; drop table LCSF; --".Replace("\"", "\"\"")), "VS"));

        string junk = Path.Combine(_dir, "junk.gpkg");
        File.WriteAllText(junk, new string('x', 5000));
        Assert.Throws<InvalidDataException>(() => new CadastreGeoPackage(junk, "VS"));
    }

    [Fact]
    public void NamesFromTheFileNeverReachSql()
    {
        // hostile names beside the real ones, in the layer and the file; and a path that would end a URI early
        string path = Gpkg(x =>
        {
            x("create table \"LCSF'; drop table LCSF; --\"(a)", Array.Empty<(string, object?)>());
            x("alter table LCSF add column \"x\"\"; drop table LCSF; --\" text", Array.Empty<(string, object?)>());
            x("insert into gpkg_geometry_columns values('LCSF''; --', 'geom\"; --', 'X', 2056, 0, 0)", Array.Empty<(string, object?)>());
            Add(x, "Fels'; drop table LCSF; --", At());
            Add(x, "Fels", At());
        }, "a %41#'b.gpkg");
        long before = new FileInfo(path).Length;
        var cover = new CadastreGeoPackage(path, "VS");
        Assert.Single(Read(cover));
        Assert.Single(Read(cover));
        Assert.Equal(before, new FileInfo(path).Length);
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void ReadsNothingFromParcelTables()
    {
        void Parcels(Action<string, (string, object?)[]> x)
        {
            x("create table RESF(fid integer primary key, geom blob, Art text, EGRIS_EGRID text, Owner text)", Array.Empty<(string, object?)>());
            x("insert into RESF(geom, Art, EGRIS_EGRID, Owner) values($g, 'Fels', 'CH000000000000', 'nobody')", new (string, object?)[] { ("$g", At()) });
        }
        Assert.Throws<InvalidDataException>(() => new CadastreGeoPackage(Gpkg(Parcels, "only.gpkg", layer: false), "VS"));
        var cover = new CadastreGeoPackage(Gpkg(x => { Parcels(x); Add(x, "Reben", At()); }, "both.gpkg"), "VS");
        Assert.Equal(CoverClass.Vineyard, Assert.Single(Read(cover)).Class);
    }

    [Theory]
    [InlineData("VD", "viageo.ch")]
    [InlineData("NE", "paid contract")]
    [InlineData("JU", "approval")]
    [InlineData("lu", "approval")]
    [InlineData("NW", "approval")]
    [InlineData("OW", "approval")]
    [InlineData("XX", "unknown canton")]
    [InlineData("", "unknown canton")]
    public void RefusesCantons(string canton, string why)
    {
        var ex = Assert.Throws<UnauthorizedAccessException>(() => new CadastreGeoPackage(Gpkg(_ => { }), canton));
        Assert.Contains(why, ex.Message);
    }

    [Fact]
    public void AllowsTheFreeCantonsWithAnAttribution()
    {
        foreach (var canton in "GE FR BE ZH AG AI AR BL BS GL GR SG SH SO SZ TG TI UR ZG VS".Split(' '))
        {
            Assert.True(CantonPolicy.TryAllow(canton, out var text));
            Assert.Equal($"source: official cadastral survey, canton {canton}", text);
        }
    }

    [Fact]
    public void TheCheckCommandWritesNothing()
    {
        string path = Gpkg(x => Add(x, "Fels", At()));
        Assert.Equal(0, CadastreCheck.Run(new[] { "--cadastre-check", path, "--canton", "VS", "--cube-box", "2595000,1118000,2597000,1120000" }));
        Assert.Equal(3, CadastreCheck.Run(new[] { "--cadastre-check", path, "--canton", "VD" }));
        Assert.Equal(2, CadastreCheck.Run(new[] { "--cadastre-check", path, "--canton", "--cube-box" }));
        Assert.Equal(1, CadastreCheck.Run(new[] { "--cadastre-check", path + ".missing", "--canton", "VS" }));
        Assert.Single(Directory.GetFiles(_dir));
    }
}
