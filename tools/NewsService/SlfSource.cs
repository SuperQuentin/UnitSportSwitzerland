using System.Text.Json;
using UnitSport.Npc.News;

namespace UnitSport.NewsService;

/// <summary>The avalanche bulletin of the SLF (CC BY 4.0): one fact per warning region, with its highest danger level.</summary>
public sealed class SlfSource : ISource
{
    public const string Url = "https://aws.slf.ch/api/bulletin/caaml/en/geojson";
    public string Name => "slf";
    public TimeSpan Every => TimeSpan.FromMinutes(30);
    public bool Snapshot => true;

    public async Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct) =>
        Parse(System.Text.Encoding.UTF8.GetString(await ctx.Http.Get(Url, null, ct)), ctx);

    static readonly string[] Levels = ["low", "moderate", "considerable", "high", "very high"];

    public static List<NewsFact> Parse(string json, Intake ctx)
    {
        var res = new List<NewsFact>();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw new UnreadableException("the bulletin is not JSON"); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
                throw new UnreadableException("the bulletin has no features");
            var seen = new HashSet<string>();
            foreach (var f in features.EnumerateArray())
            {
                if (!f.TryGetProperty("properties", out var p) || p.ValueKind != JsonValueKind.Object) { ctx.Skip("slf:feature", "no properties"); continue; }
                // a region without a bulletin (no snow, not yet published) has no validTime or ratings: nothing to say
                if (!p.TryGetProperty("validTime", out var vt) || !p.TryGetProperty("dangerRatings", out var dr) || dr.ValueKind != JsonValueKind.Array || dr.GetArrayLength() == 0) continue;
                string id = Str(p, "bulletinID") ?? "?";
                var region = p.TryGetProperty("regions", out var rs) && rs.ValueKind == JsonValueKind.Array && rs.GetArrayLength() > 0 ? rs[0] : default;
                string? regionId = region.ValueKind == JsonValueKind.Object ? Str(region, "regionID") : null;
                string? name = region.ValueKind == JsonValueKind.Object ? Fmt.Tidy(Str(region, "name")) : null;
                if (string.IsNullOrEmpty(name) || regionId is null) { ctx.Skip("slf:" + id, "no region"); continue; }
                if (!Fmt.TryUtc(Str(vt, "startTime"), out var start) || !Fmt.TryUtc(Str(vt, "endTime"), out var end)) { ctx.Skip("slf:" + regionId, "no valid time"); continue; }
                if (end <= ctx.Now || start > ctx.Now.AddHours(12)) continue;      // over, or not yet
                int level = 0;
                foreach (var r in dr.EnumerateArray())
                    level = Math.Max(level, Array.IndexOf(Levels, (Str(r, "mainValue") ?? "").Replace('_', ' ')) + 1);
                if (level == 0) { ctx.Skip("slf:" + regionId, "no known danger rating"); continue; }
                if (!seen.Add(regionId)) continue;
                var pts = Points(f.TryGetProperty("geometry", out var g) ? g : default);
                if (pts.Count < 3) { ctx.Skip("slf:" + regionId, "no polygon"); continue; }
                var (clat, clon) = Centroid(pts);
                var cantons = pts.Append((clat, clon)).Select(q => ctx.Places.CantonAt(q.Item1, q.Item2)).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();
                if (cantons.Length == 0) continue;                                   // Liechtenstein, over the border
                var localEnd = Fmt.Local(end);
                var fact = new NewsFact
                {
                    Id = "slf:" + Fmt.Hash(regionId, Str(vt, "endTime") ?? "", level.ToString(Fmt.Inv)),
                    Kind = NewsKind.Avalanche,
                    What = $"the avalanche danger is {Levels[level - 1]} (level {level} of 5)",
                    Where = "in the " + (name.EndsWith(" area", StringComparison.Ordinal) || name.EndsWith(" region", StringComparison.Ordinal) ? name : name + " area"),
                    When = $"until {Fmt.Clock(localEnd)} on {Fmt.Day(localEnd)}",
                    Numbers = [level.ToString(Fmt.Inv), Fmt.Clock(localEnd), Fmt.DayNum(localEnd)],
                    Names = [[name]],
                    Source = "the avalanche institute SLF",
                    Url = "https://www.slf.ch/en/avalanche-bulletin-and-snow-situation/",
                    Published = Fmt.TryUtc(Str(p, "publicationTime"), out var pub) ? pub : ctx.Now,
                    Expires = end,
                    Cantons = cantons,
                    Place = new NewsPlace(name, ctx.Places.CantonAt(clat, clon) ?? cantons[0], clat, clon),
                };
                if (ctx.Ok(fact)) res.Add(fact);
            }
        }
        return res;
    }

    static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // every [lon,lat] pair of the geometry's outer rings (Polygon and MultiPolygon), as (lat, lon)
    static List<(double, double)> Points(JsonElement geometry)
    {
        var res = new List<(double, double)>();
        if (geometry.ValueKind != JsonValueKind.Object || !geometry.TryGetProperty("coordinates", out var c)) return res;
        bool multi = Str(geometry, "type") == "MultiPolygon";
        foreach (var poly in multi ? c.EnumerateArray().ToArray() : [c])
            if (poly.ValueKind == JsonValueKind.Array && poly.GetArrayLength() > 0) Ring(poly[0], res);
        return res;
    }

    static void Ring(JsonElement ring, List<(double, double)> into)
    {
        if (ring.ValueKind != JsonValueKind.Array) return;
        foreach (var pt in ring.EnumerateArray())
            if (pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() >= 2 && pt[0].TryGetDouble(out var lon) && pt[1].TryGetDouble(out var lat)
                && lat is > -90 and < 90 && lon is > -180 and < 180) into.Add((lat, lon));
    }

    // area centroid of the ring in degrees (a region is small enough for that), the mean of its corners when it has no area
    static (double Lat, double Lon) Centroid(List<(double, double)> p)
    {
        double a = 0, cx = 0, cy = 0;
        for (int i = 0; i < p.Count; i++)
        {
            var (y0, x0) = p[i]; var (y1, x1) = p[(i + 1) % p.Count];
            double cross = x0 * y1 - x1 * y0;
            a += cross; cx += (x0 + x1) * cross; cy += (y0 + y1) * cross;
        }
        if (Math.Abs(a) < 1e-12) return (p.Average(q => q.Item1), p.Average(q => q.Item2));
        return (cy / (3 * a), cx / (3 * a));
    }
}
