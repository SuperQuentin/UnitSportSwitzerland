using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UnitSport.Map;
using UnitSport.Npc.News;
using UnitSport.Terrain.Format;

namespace UnitSport.NewsService;

/// <summary>MeteoSwiss's local forecast (CC BY 4.0, "Source: MeteoSwiss"): the day's low, high and rain in each canton's biggest towns.</summary>
public sealed partial class ForecastSource : ISource
{
    const string Stac = "https://data.geo.admin.ch/api/stac/v1/collections/ch.meteoschweiz.ogd-local-forecasting/items/";
    const string MetaUrl = "https://data.geo.admin.ch/ch.meteoschweiz.ogd-local-forecasting/ogd-local-forecasting_meta_point.csv";
    public static readonly string[] Params = ["tre200dn", "tre200dx", "rka150d0"];
    public string Name => "meteoswiss";
    public TimeSpan Every => TimeSpan.FromHours(1);
    public bool Snapshot => true;

    [GeneratedRegex(@"^vnut12\.lssw\.(\d{12})\.(\w+)\.csv$")] private static partial Regex AssetRe();

    public async Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct)
    {
        (DateTime Run, Dictionary<string, string> Hrefs)? run = null;
        string item = "";
        for (int back = 0; back < 2 && run is null; back++)      // early in the UTC day the new item has no complete run yet
        {
            item = Stac + ctx.Now.Date.AddDays(-back).ToString("yyyyMMdd", Fmt.Inv) + "-ch";
            try { run = PickRun(Encoding.UTF8.GetString(await ctx.Http.Get(item, null, ct))); }
            catch (FetchException e) when (e.Status == 404) { }
        }
        if (run is not { } r) throw new FetchException("no forecast run with all three parameters", 0);
        var csv = await Task.WhenAll(Params.Select(async p => Encoding.UTF8.GetString(await ctx.Http.Get(r.Hrefs[p], null, ct))));
        string meta = Encoding.Latin1.GetString(await ctx.Http.Get(MetaUrl, null, ct));
        return Parse(Params.Zip(csv).ToDictionary(x => x.First, x => x.Second), meta, r.Run, item, ctx);
    }

    /// <summary>The latest run (UTC) that has all three parameters, with each one's address.</summary>
    public static (DateTime Run, Dictionary<string, string> Hrefs)? PickRun(string stacItemJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(stacItemJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object) return null;
            var runs = new Dictionary<string, Dictionary<string, string>>();
            foreach (var a in assets.EnumerateObject())
            {
                var m = AssetRe().Match(a.Name);
                if (!m.Success || !Params.Contains(m.Groups[2].Value) || !a.Value.TryGetProperty("href", out var h) || h.GetString() is not { } href) continue;
                if (!runs.TryGetValue(m.Groups[1].Value, out var d)) runs[m.Groups[1].Value] = d = new();
                d[m.Groups[2].Value] = href;
            }
            foreach (var key in runs.Keys.Order(StringComparer.Ordinal).Reverse())
                if (runs[key].Count == Params.Length && Fmt.TryStamp(key, out var t)) return (t, runs[key]);
        }
        catch (JsonException) { }
        return null;
    }

    public static List<NewsFact> Parse(IReadOnlyDictionary<string, string> csv, string meta, DateTime run, string page, Intake ctx)
    {
        var res = new List<NewsFact>();
        var local = Fmt.Local(ctx.Now);
        var day = local.Hour >= 18 ? local.Date.AddDays(1) : local.Date;    // the evening is about tomorrow
        string stamp = day.ToString("yyyyMMdd", Fmt.Inv);
        var values = new Dictionary<string, Dictionary<string, double>>();
        foreach (var p in Params)
        {
            var d = values[p] = new();
            if (!csv.TryGetValue(p, out var text)) { ctx.Skip("meteoswiss:" + p, "no data"); continue; }
            foreach (var row in Csv.Table(text, ctx))
                if (row.TryGetValue("Date", out var date) && date.StartsWith(stamp, StringComparison.Ordinal) && row.TryGetValue("point_id", out var id)
                    && row.TryGetValue(p, out var v) && Fmt.TryDouble(v, out var x)) d[id] = x;
        }
        var points = new List<(string Id, double E, double N)>();
        foreach (var row in Csv.Table(meta, ctx))
        {
            if (!row.TryGetValue("point_id", out var id)) continue;
            if (row.TryGetValue("point_coordinates_lv95_east", out var e) && row.TryGetValue("point_coordinates_lv95_north", out var n) && Fmt.TryDouble(e, out var pe) && Fmt.TryDouble(n, out var pn))
                points.Add((id, pe, pn));
            else if (row.TryGetValue("point_coordinates_wgs84_lat", out var la) && row.TryGetValue("point_coordinates_wgs84_lon", out var lo) && Fmt.TryDouble(la, out var lat) && Fmt.TryDouble(lo, out var lon))
            { var (x, y) = SwissGeodesy.ToLv95(lat, lon); points.Add((id, x, y)); }
        }
        points = points.Where(p => Params.All(q => values[q].ContainsKey(p.Id))).ToList();
        if (points.Count == 0) throw new UnreadableException("no point with a forecast for " + stamp);

        var localEnd = day;
        foreach (var g in ctx.Places.Data.Towns.Where(t => t.Kind == PlaceKind.Town).GroupBy(t => t.Canton))
            foreach (var town in g.OrderByDescending(t => t.Rank).Take(4))
            {
                var best = points.Select(p => (p.Id, D: Math.Sqrt((p.E - town.E) * (p.E - town.E) + (p.N - town.N) * (p.N - town.N)))).MinBy(x => x.D);
                if (best.Id is null || best.D > 3000) continue;
                int lo = Round(values["tre200dn"][best.Id]), hi = Round(values["tre200dx"][best.Id]), rain = Round(values["rka150d0"][best.Id]);
                if (hi < lo) (lo, hi) = (hi, lo);
                string temp = lo == hi ? $"it will be about {lo.ToString(Fmt.Inv)} degree{(Math.Abs(lo) == 1 ? "" : "s")}" : $"it will be between {lo.ToString(Fmt.Inv)} and {hi.ToString(Fmt.Inv)} degrees";
                string wet = rain < 1 ? " and dry" : $" with about {rain.ToString(Fmt.Inv)} millimetre{(rain == 1 ? "" : "s")} of rain or snow";
                var nums = new List<string> { lo.ToString(Fmt.Inv) };
                if (hi != lo) nums.Add(hi.ToString(Fmt.Inv));
                if (rain >= 1) nums.Add(rain.ToString(Fmt.Inv));
                nums.Add(Fmt.DayNum(day));
                var fact = new NewsFact
                {
                    Id = "meteoswiss:" + Fmt.Hash(town.Name, town.Canton, stamp),
                    Kind = NewsKind.Weather,
                    What = temp + wet,
                    Where = "in " + town.Name,
                    When = "on " + Fmt.Day(day),
                    Numbers = nums.ToArray(),
                    Names = [[town.Name]],
                    Source = "MeteoSwiss",
                    Url = page,
                    Published = run,
                    Expires = Fmt.EndOfDay(localEnd),
                    Cantons = [town.Canton],
                    Place = ctx.Places.ToPlace(town),
                };
                if (ctx.Ok(fact)) res.Add(fact);
            }
        return res;
    }

    static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
}

/// <summary>MeteoSwiss's stations (same terms): a gust of 75 km/h or more, the strongest of its local day.</summary>
public sealed class GustSource : ISource
{
    const string NowUrl = "https://data.geo.admin.ch/ch.meteoschweiz.messwerte-aktuell/VQHA80.csv";
    const string MetaUrl = "https://data.geo.admin.ch/ch.meteoschweiz.ogd-smn/ogd-smn_meta_stations.csv";
    public const int MinKmh = 75;
    public string Name => "gusts";
    public TimeSpan Every => TimeSpan.FromMinutes(10);
    public bool Snapshot => false;

    public async Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct)
    {
        string now = Encoding.UTF8.GetString(await ctx.Http.Get(NowUrl, null, ct));
        string meta = Encoding.Latin1.GetString(await ctx.Http.Get(MetaUrl, null, ct));
        return Parse(now, meta, ctx);
    }

    public static List<NewsFact> Parse(string measured, string meta, Intake ctx)
    {
        var res = new List<NewsFact>();
        var stations = new Dictionary<string, Dictionary<string, string>>();
        foreach (var row in Csv.Table(meta, ctx)) if (row.TryGetValue("station_abbr", out var a)) stations[a] = row;
        foreach (var row in Csv.Table(measured, ctx))
        {
            if (!row.TryGetValue("Station/Location", out var abbr) || !row.TryGetValue("fu3010z1", out var v) || v is "-" or "") continue;
            if (!Fmt.TryDouble(v, out var speed)) { ctx.Skip("gusts:" + abbr, "gust is no number"); continue; }
            int kmh = (int)Math.Round(speed, MidpointRounding.AwayFromZero);
            if (kmh < MinKmh) continue;
            if (!row.TryGetValue("Date", out var date) || !Fmt.TryStamp(date, out var at)) { ctx.Skip("gusts:" + abbr, "no time"); continue; }
            if (at < ctx.Now.AddHours(-3) || at > ctx.Now.AddMinutes(30)) continue;     // a station that stopped reporting
            if (!stations.TryGetValue(abbr, out var st) || !st.TryGetValue("station_name", out var sname) || Fmt.Tidy(sname).Length == 0
                || !st.TryGetValue("station_coordinates_wgs84_lat", out var la) || !st.TryGetValue("station_coordinates_wgs84_lon", out var lo)
                || !Fmt.TryDouble(la, out var lat) || !Fmt.TryDouble(lo, out var lon)) { ctx.Skip("gusts:" + abbr, "station not in the list"); continue; }
            sname = Fmt.Tidy(sname);
            var local = Fmt.Local(at);
            string id = $"gusts:{abbr}:{local.ToString("yyyyMMdd", Fmt.Inv)}";
            // the day's first fact for a station, or a stronger one that replaces it (same id)
            if (ctx.Known.FirstOrDefault(k => k.Id == id) is { Numbers.Length: > 0 } old && Fmt.TryDouble(old.Numbers[0], out var oldKmh) && oldKmh >= kmh) continue;
            string canton = st.TryGetValue("station_canton", out var c) && c.Length == 2 ? c.ToUpperInvariant() : ctx.Places.CantonAt(lat, lon) ?? "";
            var near = ctx.Places.Nearest(lat, lon, summits: true);
            var fact = new NewsFact
            {
                Id = id,
                Kind = NewsKind.Weather,
                What = $"there was a gust of wind of {kmh.ToString(Fmt.Inv)} km/h",
                Where = "at " + sname,
                When = $"around {Fmt.Clock(local)} on {Fmt.Day(local)}",
                Numbers = [kmh.ToString(Fmt.Inv), Fmt.Clock(local), Fmt.DayNum(local)],
                Names = [[sname]],
                Source = "MeteoSwiss",
                Url = "https://www.meteoswiss.admin.ch/",
                Published = at,
                Expires = Fmt.EndOfDay(local),
                Cantons = canton.Length == 2 ? [canton] : [],
                Place = near is null ? null : near with { Canton = canton.Length == 2 ? canton : near.Canton },
            };
            if (ctx.Ok(fact)) res.Add(fact);
        }
        return res;
    }
}
