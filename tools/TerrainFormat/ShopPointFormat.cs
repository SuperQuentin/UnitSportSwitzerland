using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// One mapped shop (#2229, Ontario P7a): an OSM <c>shop=*</c> (or <c>amenity=pharmacy</c>) point, kept as its raw tag so
/// the game decides what each sells (<c>Loot.ShopTables.TypeOfOsm</c>) without a rebuild. A shop mapped as an area takes
/// a point inside it. <see cref="Geo"/>'s height is 0: the point is matched to a footprint in plan only.
/// </summary>
public sealed record ShopPoint(string Osm, string Tag, GeoPoint Geo, string Name);

/// <summary>
/// <c>shops.tsv.gz</c>, a region file beside the leaves (#2229): line 1 a <c># shops v1</c> header with the source, line 2
/// the column names, then one row a shop sorted by OSM id. Columns: <c>osm tag lat lon name</c>, the tag as
/// <c>key=value</c>. Tabs and line breaks in names are written as spaces. A building holding one takes the shop it names
/// (<c>Interiors.ShopPoints</c>); without the file a shop's type is the building key's hash, as in Switzerland.
/// </summary>
public static class ShopPointFormat
{
    public const string FileName = "shops.tsv.gz";
    public const string Header = "# shops v1";
    public const string Columns = "osm\ttag\tlat\tlon\tname";

    public static void Write(Stream stream, string source, IEnumerable<ShopPoint> rows)
    {
        // no file name or time in the gzip header (.NET writes none), so the same rows give the same bytes
        using var gz = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var w = new StreamWriter(gz, new UTF8Encoding(false)) { NewLine = "\n" };
        var inv = CultureInfo.InvariantCulture;
        w.WriteLine($"{Header} {Clean(source)}");
        w.WriteLine(Columns);
        foreach (var r in rows)
            w.WriteLine(string.Join('\t', r.Osm, Clean(r.Tag), r.Geo.Lat.ToString("F7", inv), r.Geo.Lon.ToString("F7", inv), Clean(r.Name)));
    }

    public static List<ShopPoint> Read(Stream stream)
    {
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        var inv = CultureInfo.InvariantCulture;
        string? line = r.ReadLine();
        if (line == null || !line.StartsWith(Header, StringComparison.Ordinal)) throw new InvalidDataException("not a shops v1 file");
        r.ReadLine();   // the column names
        var rows = new List<ShopPoint>();
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var c = line.Split('\t');
            if (c.Length < 5) throw new InvalidDataException($"shops: {c.Length} columns in \"{line}\"");
            rows.Add(new ShopPoint(c[0], c[1], new GeoPoint(double.Parse(c[2], inv), double.Parse(c[3], inv), 0), c[4]));
        }
        return rows;
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
}
