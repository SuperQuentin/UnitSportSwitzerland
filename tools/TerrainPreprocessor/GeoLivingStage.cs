using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The living city's OSM data for a region built from OSM (#2229, Ontario P7a): venues, shops and place names, written as
/// region files beside the leaves, every point by latitude and longitude. The game matches a venue or a shop to the
/// footprint holding it on the leaf (<c>Interiors.Venues</c>, <c>Interiors.ShopPoints</c>), and searches the places
/// (<c>PlaceSearchUi</c>). Reads <see cref="OsmAreas"/>' cache, the one the buildings stage made.
///
/// <code>
/// --cube-living --cube-out REGION --osm-pbf PBF --cube-geo-box S,W,N,E [--temp DIR] [--jobs N]
/// </code>
/// <list type="bullet">
/// <item><c>venues.tsv.gz</c>: restaurants, cafés, bars, pubs, cinemas, bowling, arcades (<see cref="VenueStage.KindOf"/>).</item>
/// <item><c>shops.tsv.gz</c>: every <c>shop=*</c> and <c>amenity=pharmacy</c> (<see cref="ShopPointFormat"/>).</item>
/// <item><c>places.json</c>: <c>place=city|town|suburb|quarter|neighbourhood|village|hamlet</c> nodes and areas.</item>
/// </list>
/// A point mapped on the pavement in front of its shop is moved into the OSM building it is nearest within
/// <see cref="SnapM"/>, as the Swiss venue stage moves one onto its solid. Only points on a built leaf are kept. A chain
/// (<c>brand</c>) shows no real name: a coffee-and-doughnut chain becomes <see cref="CoffeeChain"/>, the rest the generic name.
/// </summary>
public static partial class GeoLivingStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-living");

    /// <summary>The box round the region <see cref="OsmAreas"/> reads, the buildings stage's (so its cache is shared).</summary>
    private const double OsmMarginDeg = 0.05;

    public static int Run(IReadOnlyList<string> args)
    {
        string? region = null, pbf = null, temp = null;
        (double S, double W, double N, double E)? box = null;
        int jobs = Environment.ProcessorCount;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-living": break;
                case "--cube-out": region = args[++i]; break;
                case "--osm-pbf": pbf = args[++i]; break;
                case "--temp": temp = args[++i]; break;
                case "--jobs": jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--cube-geo-box":
                    var g = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (g.Length != 4) { Console.Error.WriteLine("--cube-geo-box S,W,N,E (degrees)"); return 2; }
                    box = (g[0], g[1], g[2], g[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-living: unknown option {args[i]}"); return 2;
            }
        }
        if (region == null || pbf == null || box == null)
        {
            Console.Error.WriteLine("--cube-living --cube-out REGION --osm-pbf PBF --cube-geo-box S,W,N,E [--temp DIR] [--jobs N]");
            return 2;
        }
        var b = box.Value;
        var osm = OsmAreas.Load(pbf, (b.S - OsmMarginDeg, b.W - OsmMarginDeg, b.N + OsmMarginDeg, b.E + OsmMarginDeg),
            Path.Combine(temp ?? Path.Combine(Path.GetTempPath(), "unitsport-living"), "osm"), jobs);
        var heights = new RegionHeights(region);
        int level = heights.Leaves.Count > 0 ? heights.Leaves[0].Level : 14;
        var built = heights.Leaves.ToHashSet();
        var result = Build(osm, p => built.Contains(CubeKey.FromLatLon(p.Lat, p.Lon, level)));

        string source = $"osm={Path.GetFileName(pbf)} box={b.S.ToString(CultureInfo.InvariantCulture)},{b.W.ToString(CultureInfo.InvariantCulture)},"
            + $"{b.N.ToString(CultureInfo.InvariantCulture)},{b.E.ToString(CultureInfo.InvariantCulture)}";
        using (var f = File.Create(Path.Combine(region, "venues.tsv.gz"))) VenueFormat.Write(f, source, result.Venues);
        using (var f = File.Create(Path.Combine(region, ShopPointFormat.FileName))) ShopPointFormat.Write(f, source, result.Shops);
        File.WriteAllText(Path.Combine(region, PlaceIndex.FileName), new PlaceIndex { Places = result.Places }.ToJson());

        // read back: every row, every point
        List<VenueRecord> venues;
        using (var f = File.OpenRead(Path.Combine(region, "venues.tsv.gz"))) venues = VenueFormat.Read(f);
        List<ShopPoint> shops;
        using (var f = File.OpenRead(Path.Combine(region, ShopPointFormat.FileName))) shops = ShopPointFormat.Read(f);
        var places = PlaceIndex.FromJson(File.ReadAllText(Path.Combine(region, PlaceIndex.FileName))).Places;
        bool ok = venues.Count == result.Venues.Count && shops.Count == result.Shops.Count && places.Count == result.Places.Count
            && venues.All(v => v.Geo != null) && places.All(p => p.Geo != null);
        Console.WriteLine(result.Report);
        Console.WriteLine($"  written: {venues.Count:N0} venues, {shops.Count:N0} shops, {places.Count:N0} places; read back {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }
}
