using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>The stage's pure part (#2229): OSM's areas and POIs into the three lists, no files (unit-tested).</summary>
public static partial class GeoLivingStage
{
    /// <summary>A point this close to an OSM building, and in none, is moved into it (the Swiss stage's reach).</summary>
    public const double SnapM = VenueStage.SnapReach;

    /// <summary>The made-up coffee-and-doughnut chain a branded coffee shop's sign reads: no real brand in the game.</summary>
    public const string CoffeeChain = "Maple Cup";

    /// <summary>The place kinds kept, with the size a search ranks them by when OSM gives no population.</summary>
    public static readonly Dictionary<string, int> PlaceSizes = new()
    {
        ["city"] = 400_000, ["town"] = 20_000, ["suburb"] = 8_000, ["quarter"] = 4_000, ["neighbourhood"] = 2_000,
        ["village"] = 1_000, ["hamlet"] = 100,
    };

    public sealed record Result(List<VenueRecord> Venues, List<ShopPoint> Shops, List<Place> Places, string Report);

    /// <summary>The three lists from OSM's areas and POIs, a point kept when <paramref name="keep"/> says so. Pure.</summary>
    public static Result Build(OsmAreas.Data osm, Func<(double Lat, double Lon), bool> keep)
    {
        var buildings = osm.Areas.Where(GeoBuildings.IsOsmBuilding).Select(a => a.Rings[0]).ToList();
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < buildings.Count; i++)
            foreach (var cell in Cells(buildings[i])) (grid.TryGetValue(cell, out var l) ? l : grid[cell] = new()).Add(i);

        // every tagged thing as one point: a POI node as it is, an area at a point inside its outer ring
        var things = osm.Pois.Select(p => (Osm: $"n{p.Id}", Lat: p.Lat, Lon: p.Lon, Tags: p.Tags, Area: false))
            .Concat(osm.Areas.Select(a => { var (lat, lon) = PointIn(a.Rings[0]); return (Osm: (a.Relation ? "r" : "w") + a.Id, Lat: lat, Lon: lon, Tags: a.Tags, Area: true); }))
            .Where(t => keep((t.Lat, t.Lon)))
            .ToList();

        var venues = new List<VenueRecord>();
        var shops = new List<ShopPoint>();
        var places = new List<Place>();
        int snapped = 0, inside = 0, open = 0, chains = 0;
        var byKind = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, lat0, lon0, tags, area) in things)
        {
            var venue = VenueStage.KindOf(tags);
            string? shop = ShopTag(tags);
            string? place = tags.GetValueOrDefault("place") is { } pk && PlaceSizes.ContainsKey(pk) ? pk : null;
            if (venue == VenueType.None && shop == null && place == null) continue;
            if (place != null)
            {
                if (tags.GetValueOrDefault("name") is not { Length: > 0 } name) continue;
                int size = int.TryParse(tags.GetValueOrDefault("population"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pop) && pop > 0
                    ? pop : PlaceSizes[place];
                var (e, n) = SwissGeodesy.ToLv95(lat0, lon0);
                places.Add(new Place { Name = name, Canton = "ON", E = Math.Round(e, 1), N = Math.Round(n, 1), Buildings = size, Geo = new GeoPoint(lat0, lon0, 0) });
                Count(byKind, "place=" + place);
                continue;
            }
            // a POI node on the pavement goes into the building it fronts; an area is already where it is
            var (lat, lon) = (lat0, lon0);
            if (!area)
            {
                if (InBuilding(buildings, grid, lat, lon)) inside++;
                else if (Nearest(buildings, grid, lat, lon) is { } into) { (lat, lon) = into; snapped++; }
                else open++;
            }
            string name0 = tags.GetValueOrDefault("name") ?? "";
            bool chain = tags.ContainsKey("brand") || tags.ContainsKey("brand:wikidata");
            if (chain) chains++;
            if (venue != VenueType.None)
            {
                string shown = !chain ? name0 : venue == VenueType.Cafe && CoffeeAndDoughnuts(tags) ? CoffeeChain : "";
                venues.Add(VenueStage.Record(id, tags, 0, 0) with { Name = shown, Geo = new GeoPoint(lat, lon, 0) });
                Count(byKind, "venue=" + venue);
            }
            else
            {
                shops.Add(new ShopPoint(id, shop!, new GeoPoint(lat, lon, 0), chain ? "" : name0));
                Count(byKind, shop!);
            }
        }
        venues.Sort((a, c) => string.CompareOrdinal(a.Osm, c.Osm));
        shops.Sort((a, c) => string.CompareOrdinal(a.Osm, c.Osm));
        places.Sort((a, c) => c.Buildings != a.Buildings ? c.Buildings.CompareTo(a.Buildings) : string.CompareOrdinal(a.Name, c.Name));

        var report = new System.Text.StringBuilder();
        report.AppendLine($"  living city: {venues.Count:N0} venues, {shops.Count:N0} shops, {places.Count:N0} places from {things.Count:N0} tagged OSM points and areas on the leaves");
        report.AppendLine($"  POI nodes: {inside:N0} in an OSM building, {snapped:N0} moved in (within {SnapM} m), {open:N0} in none; {chains:N0} chains shown without their brand");
        foreach (var (k, c) in byKind.OrderByDescending(kv => kv.Value).Take(40)) report.AppendLine($"    {k,-28} {c,6:N0}");
        return new Result(venues, shops, places, report.ToString().TrimEnd());
    }

    /// <summary>The shop tag a POI carries (<c>shop=value</c>), <c>amenity=pharmacy</c>, or null; a disused or vacant shop none.</summary>
    public static string? ShopTag(Dictionary<string, string> t)
    {
        if (t.ContainsKey("disused")) return null;
        if (t.GetValueOrDefault("shop") is { Length: > 0 } s && s is not ("vacant" or "no" or "yes")) return "shop=" + s;
        if (t.GetValueOrDefault("shop") == "yes") return "shop=yes";
        return t.GetValueOrDefault("amenity") == "pharmacy" ? "amenity=pharmacy" : null;
    }

    private static bool CoffeeAndDoughnuts(Dictionary<string, string> t)
    {
        string c = ";" + (t.GetValueOrDefault("cuisine") ?? "") + ";";
        return c.Contains(";donut;") || c.Contains(";coffee_shop;") || c.Contains(";doughnut;");
    }

    private static void Count(SortedDictionary<string, int> d, string k) => d[k] = d.GetValueOrDefault(k) + 1;

    // ---- points and buildings in latitude and longitude (an equirectangular plane per point: a few metres) ----------------

    private const double CellDeg = 0.002;   // ~220 m by 160 m in London

    private static (int, int) Cell(double lat, double lon) => ((int)Math.Floor(lat / CellDeg), (int)Math.Floor(lon / CellDeg));

    private static IEnumerable<(int, int)> Cells((double Lat, double Lon)[] ring)
    {
        var (a0, b0) = Cell(ring.Min(p => p.Lat), ring.Min(p => p.Lon));
        var (a1, b1) = Cell(ring.Max(p => p.Lat), ring.Max(p => p.Lon));
        for (int a = a0; a <= a1; a++) for (int c = b0; c <= b1; c++) yield return (a, c);
    }

    private static bool InBuilding(List<(double Lat, double Lon)[]> rings, Dictionary<(int, int), List<int>> grid, double lat, double lon) =>
        grid.TryGetValue(Cell(lat, lon), out var l) && l.Any(i => OsmAreas.Contains(rings[i], lat, lon));

    /// <summary>A point inside the OSM building whose outline is nearest, within <see cref="SnapM"/>; null when none is.</summary>
    private static (double Lat, double Lon)? Nearest(List<(double Lat, double Lon)[]> rings, Dictionary<(int, int), List<int>> grid, double lat, double lon)
    {
        double my = 111_320.0, mx = 111_320.0 * Math.Cos(lat * Math.PI / 180);
        var (ca, cb) = Cell(lat, lon);
        int best = -1;
        double bestD = SnapM;
        var seen = new HashSet<int>();
        for (int a = ca - 1; a <= ca + 1; a++)
            for (int c = cb - 1; c <= cb + 1; c++)
            {
                if (!grid.TryGetValue((a, c), out var l)) continue;
                foreach (int i in l)
                {
                    if (!seen.Add(i)) continue;
                    var r = rings[i];
                    for (int k = 0; k + 1 < r.Length; k++)
                    {
                        double d = SegmentM((r[k].Lon - lon) * mx, (r[k].Lat - lat) * my, (r[k + 1].Lon - lon) * mx, (r[k + 1].Lat - lat) * my);
                        if (d < bestD) { bestD = d; best = i; }
                    }
                }
            }
        return best < 0 ? null : PointIn(rings[best]);
    }

    /// <summary>The distance from the origin to a segment, metres.</summary>
    private static double SegmentM(double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
        double t = len > 0 ? Math.Clamp(-(ax * dx + ay * dy) / len, 0, 1) : 0;
        double x = ax + t * dx, y = ay + t * dy;
        return Math.Sqrt(x * x + y * y);
    }

    /// <summary>A point inside a ring (<see cref="VenueStage.PointIn"/> in degrees: the centroid, else the inside sample nearest it).</summary>
    private static (double Lat, double Lon) PointIn((double Lat, double Lon)[] ring)
    {
        var (lon, lat) = VenueStage.PointIn(ring.Select(p => (p.Lon, p.Lat)).ToList());
        return (lat, lon);
    }
}
