using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// What a street tree is (#2289, street life S5), from OSM's <c>genus</c>/<c>species</c>/<c>leaf_type</c>, or chosen for a kerb by the
/// settlement class. Stored as numbers: never renumber.
/// </summary>
public enum StreetTreeSpecies : byte
{
    /// <summary>A broadleaf OSM names no genus for.</summary>
    Broadleaf = 0,
    /// <summary>Plane (<i>Platanus</i>): the boulevards' and quays' big tree, pale trunk, wide crown.</summary>
    Plane = 1,
    /// <summary>Lime (<i>Tilia</i>): the avenue and square tree, dense rounded crown.</summary>
    Lime = 2,
    /// <summary>Maple (<i>Acer</i>).</summary>
    Maple = 3,
    /// <summary>Horse chestnut (<i>Aesculus</i>) and sweet chestnut.</summary>
    Chestnut = 4,
    /// <summary>A small street tree: cherry, rowan, hornbeam, pear, hawthorn, magnolia.</summary>
    Small = 5,
    /// <summary>A conifer (OSM <c>leaf_type=needleleaved</c>, pines, spruces, cedars...).</summary>
    Conifer = 6,
}

/// <summary>One tree OSM maps as a point, or one sampled along a mapped row. Height 0: the species' usual height.</summary>
public sealed record StreetTreeRecord(GeoPoint Geo, StreetTreeSpecies Species, float Height, bool Row);

/// <summary>
/// <c>street_trees.tsv.gz</c> (#2289): the trees OSM maps in Swiss towns (<c>natural=tree</c> points and <c>natural=tree_row</c>
/// ways sampled every <see cref="RowSpacing"/>), written by <c>TerrainPreprocessor --streettrees</c> and embedded in the game. Line 1
/// is a <c># street trees v1</c> header with the source, line 2 the column names, then one row per tree sorted by latitude and
/// longitude. Columns: <c>lat lon h species height row</c> (degrees to 1e-6, about 10 cm; the ellipsoidal height of the
/// ground to the metre; the height in metres, 0 when OSM has none; row 1 for a point sampled along a tree row).
/// Earth positions (G2): never an LV95 store.
/// </summary>
public static class StreetTreeFormat
{
    public const string Header = "# street trees v1";
    public const string Columns = "lat\tlon\th\tspecies\theight\trow";

    /// <summary>A mapped tree row is sampled every this many metres.</summary>
    public const float RowSpacing = 9f;

    /// <summary>A tree's species from an OSM object's tags (<c>genus</c>, <c>species</c>, <c>taxon</c>, their German forms, <c>leaf_type</c>).</summary>
    public static StreetTreeSpecies SpeciesOf(Func<string, string?> tag)
    {
        string name = string.Join(' ', new[] { "genus", "species", "taxon", "genus:de", "species:de", "species:fr", "taxon:de" }
            .Select(tag).Where(v => v != null)).ToLowerInvariant();
        if (name.Length > 0)
        {
            if (Has(name, "platan")) return StreetTreeSpecies.Plane;
            if (Has(name, "tilia", "linde", "tilleul")) return StreetTreeSpecies.Lime;
            if (Has(name, "aesculus", "castanea", "kastanie", "marronnier", "châtaignier")) return StreetTreeSpecies.Chestnut;
            if (Has(name, "acer", "ahorn", "érable")) return StreetTreeSpecies.Maple;
            if (Has(name, "prunus", "sorbus", "carpinus", "pyrus", "crataegus", "magnolia", "malus", "kirsch", "cerisier", "hainbuche",
                "charme", "eberesche", "sorbier", "koelreuteria", "amelanchier", "cercis"))
                return StreetTreeSpecies.Small;
            if (Has(name, "pinus", "picea", "abies", "cedrus", "taxus", "larix", "sequoia", "thuja", "cupressus", "pseudotsuga",
                "kiefer", "föhre", "fichte", "tanne", "zeder", "eibe", "lärche", "pin ", "sapin", "épicéa", "cèdre"))
                return StreetTreeSpecies.Conifer;
        }
        return tag("leaf_type") == "needleleaved" ? StreetTreeSpecies.Conifer : StreetTreeSpecies.Broadleaf;

        static bool Has(string s, params string[] words)
        {
            foreach (var w in words) if (s.Contains(w, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>A height from an OSM <c>height</c> value ("12", "12 m", "12.5"), 0 when absent or not believable for a tree.</summary>
    public static float HeightOf(string? value)
    {
        if (value == null) return 0f;
        var v = value.Trim().TrimEnd('m').Trim().Replace(',', '.');
        return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float h) && h is >= 2f and <= 45f ? h : 0f;
    }

    public static void Write(Stream stream, string source, IEnumerable<StreetTreeRecord> rows)
    {
        // no file name or time in the gzip header (.NET writes none), so the same rows give the same bytes
        using var gz = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var w = new StreamWriter(gz, new UTF8Encoding(false)) { NewLine = "\n" };
        w.WriteLine($"{Header} {source.Replace('\t', ' ').Replace('\n', ' ')}");
        w.WriteLine(Columns);
        var inv = CultureInfo.InvariantCulture;
        foreach (var r in rows)
            w.WriteLine(string.Join('\t', r.Geo.Lat.ToString("F6", inv), r.Geo.Lon.ToString("F6", inv), r.Geo.H.ToString("F0", inv),
                ((int)r.Species).ToString(inv), r.Height.ToString("0.#", inv), r.Row ? "1" : "0"));
    }

    public static List<StreetTreeRecord> Read(Stream stream)
    {
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        var rows = new List<StreetTreeRecord>();
        var inv = CultureInfo.InvariantCulture;
        string? line = r.ReadLine();
        if (line == null || !line.StartsWith(Header, StringComparison.Ordinal))
            throw new InvalidDataException("not a street trees v1 file");
        r.ReadLine();   // the column names
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var c = line.Split('\t');
            if (c.Length < 6) throw new InvalidDataException($"street trees: {c.Length} columns in \"{line}\"");
            rows.Add(new StreetTreeRecord(new GeoPoint(double.Parse(c[0], inv), double.Parse(c[1], inv), double.Parse(c[2], inv)),
                (StreetTreeSpecies)int.Parse(c[3], inv), float.Parse(c[4], inv), c[5] == "1"));
        }
        return rows;
    }
}
