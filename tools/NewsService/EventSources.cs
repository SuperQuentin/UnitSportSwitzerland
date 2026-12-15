using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using UnitSport.Npc.News;

namespace UnitSport.NewsService;

/// <summary>Events of the canton of Basel-Stadt (CC BY 4.0, dataset 100419: St. Jakob stadium and halls) in the next three days.</summary>
public sealed partial class BaselSource : ISource
{
    public string Name => "basel";
    public TimeSpan Every => TimeSpan.FromHours(6);
    public bool Snapshot => true;

    [GeneratedRegex(@"^\d{2}:\d{2}$")] private static partial Regex ClockRe();

    public async Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct)
    {
        string today = Fmt.Local(ctx.Now).ToString("yyyy-MM-dd", Fmt.Inv);
        string url = "https://data.bs.ch/api/explore/v2.1/catalog/datasets/100419/records?where=datum%3E%3Ddate%27" + today + "%27&order_by=datum&limit=100";
        return Parse(Encoding.UTF8.GetString(await ctx.Http.Get(url, null, ct)), ctx);
    }

    public static List<NewsFact> Parse(string json, Intake ctx)
    {
        var res = new List<NewsFact>();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw new UnreadableException("not JSON"); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("results", out var rs) || rs.ValueKind != JsonValueKind.Array) throw new UnreadableException("no results");
            var today = DateOnly.FromDateTime(Fmt.Local(ctx.Now));
            var basel = ctx.Places.Find("Basel", "BS");
            foreach (var r in rs.EnumerateArray())
            {
                string? id = S(r, "id"), name = Fmt.Tidy(S(r, "name"));
                if (id is null || name.Length == 0 || name.Length > 100) { ctx.Skip("basel:" + (id ?? "?"), "no id or a name that cannot be said"); continue; }
                if (!DateOnly.TryParseExact(S(r, "datum"), "yyyy-MM-dd", Fmt.Inv, System.Globalization.DateTimeStyles.None, out var date)) { ctx.Skip("basel:" + id, "no date"); continue; }
                if (date < today || date > today.AddDays(2)) continue;
                string hall = Fmt.Tidy(S(r, "standort")), begin = S(r, "beginn") ?? "";
                if (!ClockRe().IsMatch(begin)) begin = "";
                var day = date.ToDateTime(TimeOnly.MinValue);
                var names = new List<string[]> { new[] { name } };
                if (hall.Length > 0) names.Add([hall]);
                var nums = new List<string>();
                if (begin.Length > 0) nums.Add(begin);
                nums.Add(Fmt.DayNum(day));
                string link = S(r, "link") ?? "";
                var fact = new NewsFact
                {
                    Id = "basel:" + Fmt.Hash(id, date.ToString("yyyy-MM-dd", Fmt.Inv)),
                    Kind = NewsKind.Event,
                    What = "there is an event called " + name,
                    Where = hall.Length > 0 ? "at " + hall : "",
                    When = (begin.Length > 0 ? "starting at " + begin + " " : "") + "on " + Fmt.Day(day),
                    Numbers = nums.ToArray(),
                    Names = names.ToArray(),
                    Source = "the canton of Basel-Stadt",
                    Url = link.StartsWith("https://", StringComparison.Ordinal) ? link : "",
                    Published = Fmt.TryUtc(S(r, "lastmodified"), out var mod) ? mod : ctx.Now,
                    Expires = Fmt.EndOfDay(day),
                    Cantons = ["BS", "BL"],
                    Place = basel,
                };
                if (ctx.Ok(fact)) res.Add(fact);
            }
        }
        return res;
    }

    static string? S(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null } : null;
}

/// <summary>
/// Live public transport disruptions from opentransportdata.swiss (SIRI-SX, needs a free key). NEVER RUN against the live
/// feed: there was no key when this was written. The element names come from the SIRI 2.x standard and the platform's
/// cookbook; every one is optional and read by local name, and an item with no stop we can place is counted as unread.
/// The feed's own text (summary, description) is never read.
/// </summary>
public sealed class SiriSource(string key) : ISource
{
    public const string Url = "https://api.opentransportdata.swiss/la/siri-sx-unplanned";
    public string Name => "siri";
    public TimeSpan Every => TimeSpan.FromMinutes(2);
    public bool Snapshot => true;

    public async Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct) =>
        Parse(Encoding.UTF8.GetString(await ctx.Http.Get(Url, key, ct)), ctx);

    public static XDocument? Load(string xml)
    {
        try
        {
            using var sr = new StringReader(xml);
            using var xr = XmlReader.Create(sr, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 40_000_000 });
            return XDocument.Load(xr);
        }
        catch (XmlException) { return null; }
    }

    static IEnumerable<XElement> All(XElement e, string local) => e.Descendants().Where(d => d.Name.LocalName == local);
    static string? First(XElement e, string local) => All(e, local).Select(d => d.Value.Trim()).FirstOrDefault(v => v.Length > 0);

    public static List<NewsFact> Parse(string xml, Intake ctx)
    {
        var res = new List<NewsFact>();
        if (Load(xml) is not { Root: { } root }) throw new UnreadableException("not XML");
        var seen = new HashSet<string>();
        foreach (var s in root.Descendants().Where(d => d.Name.LocalName == "PtSituationElement"))
        {
            string? num = First(s, "SituationNumber");
            if (num is null || !seen.Add(num)) { if (num is null) ctx.Skip("siri:?", "no situation number"); continue; }
            if (string.Equals(First(s, "Progress"), "closed", StringComparison.OrdinalIgnoreCase)) continue;
            DateTime? start = null, end = null;
            bool valid = false;
            foreach (var vp in All(s, "ValidityPeriod"))
            {
                bool hasStart = Fmt.TryUtc(First(vp, "StartTime"), out var a), hasEnd = Fmt.TryUtc(First(vp, "EndTime"), out var b);
                if ((!hasStart || a <= ctx.Now) && (!hasEnd || b > ctx.Now)) { valid = true; start = hasStart ? a : null; end = hasEnd ? b : null; break; }
            }
            if (!valid) continue;

            var towns = new List<NewsPlace>();
            foreach (var n in All(s, "StopPlaceName").Concat(All(s, "StopPointName")).Concat(All(s, "PlaceName")).Select(d => Fmt.Tidy(d.Value)).Where(v => v.Length > 0))
                if ((ctx.Places.Find(n.Split(',')[0]) ?? ctx.Places.InHeadline(n)) is { } t && towns.All(x => x.Name != t.Name)) towns.Add(t);
            if (towns.Count == 0) { ctx.Skip("siri:" + num, "no stop we can place"); continue; }

            string cond = string.Join(' ', All(s, "Condition").Select(d => d.Value.ToLowerInvariant()));
            string mode = (First(s, "VehicleMode") ?? First(s, "Mode") ?? "").ToLowerInvariant();
            string noun = mode switch { "rail" or "metro" => "trains", "tram" => "trams", "bus" or "coach" or "trolleybus" => "buses", _ => "public transport services" };
            string state = cond.Contains("cancel") || cond.Contains("noservice") ? "cancelled" : cond.Contains("delay") ? "delayed" : "disrupted";
            var first = towns[0];
            var last = towns[^1];
            // "around", never "between": nothing says the stops are listed in the order of the line
            string where = towns.Count > 1 ? $"around {first.Name} and {last.Name}" : "around " + first.Name;
            string when; string[] nums;
            if (end is { } e) { var l = Fmt.Local(e); when = $"until {Fmt.Clock(l)} on {Fmt.Day(l)}"; nums = [Fmt.Clock(l), Fmt.DayNum(l)]; }
            else if (start is { } st) { var l = Fmt.Local(st); when = $"since {Fmt.Clock(l)} on {Fmt.Day(l)}"; nums = [Fmt.Clock(l), Fmt.DayNum(l)]; }
            else { when = ""; nums = []; }
            var fact = new NewsFact
            {
                Id = "siri:" + Fmt.Hash(num),
                Kind = mode is "bus" or "coach" or "trolleybus" or "tram" ? NewsKind.Road : NewsKind.Rail,
                What = $"{noun} are {state}",
                Where = where,
                When = when,
                Numbers = nums,
                Names = towns.Count > 1 ? [[first.Name], [last.Name]] : [[first.Name]],
                Source = "opentransportdata.swiss",
                Url = "https://opentransportdata.swiss/en/",
                Published = Fmt.TryUtc(First(s, "CreationTime"), out var created) ? created : ctx.Now,
                Expires = end is { } x && x < ctx.Now.AddHours(24) ? x : ctx.Now.Date.AddHours(ctx.Now.Hour + (end is null ? 4 : 24)),   // on the hour, or the pack would change at every fetch
                Cantons = towns.Select(t => t.Canton).Where(c => c.Length == 2).Distinct().Order(StringComparer.Ordinal).ToArray(),
                Place = first,
            };
            if (ctx.Ok(fact)) res.Add(fact);
        }
        return res;
    }
}

/// <summary>Earthquakes from the Swiss Seismological Service, magnitude 2.0 and up inside Switzerland. Off unless NEWS_ALLOW lists "sed".</summary>
public sealed class SedSource : ISource
{
    public const string Url = "https://eida.ethz.ch/fdsnws/event/1/query?format=text&orderby=time&limit=50";
    public string Name => "sed";
    public TimeSpan Every => TimeSpan.FromMinutes(10);
    public bool Snapshot => true;

    public async Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct) =>
        Parse(Encoding.UTF8.GetString(await ctx.Http.Get(Url, null, ct)), ctx);

    public static List<NewsFact> Parse(string text, Intake ctx)
    {
        var res = new List<NewsFact>();
        foreach (var row in Csv.Table(text, ctx, '|'))
        {
            if (!row.TryGetValue("EventID", out var id) || id.Length == 0) { ctx.Skip("sed:?", "no event id"); continue; }
            if (row.TryGetValue("EventType", out var type) && type.Length > 0 && type != "earthquake") continue;
            if (!row.TryGetValue("Magnitude", out var m) || !Fmt.TryDouble(m, out var mag)) { ctx.Skip("sed:" + id, "no magnitude"); continue; }
            if (mag < 2.0) continue;
            if (!row.TryGetValue("Time", out var ts) || !Fmt.TryUtc(ts, out var at) || !row.TryGetValue("Latitude", out var la) || !row.TryGetValue("Longitude", out var lo)
                || !Fmt.TryDouble(la, out var lat) || !Fmt.TryDouble(lo, out var lon)) { ctx.Skip("sed:" + id, "no time or place"); continue; }
            if (at < ctx.Now.AddHours(-24) || at > ctx.Now.AddMinutes(10)) continue;
            if (ctx.Places.CantonAt(lat, lon) is null || ctx.Places.Nearest(lat, lon) is not { } town) continue;     // abroad
            var local = Fmt.Local(at);
            var fact = new NewsFact
            {
                Id = "sed:" + Fmt.Hash(id),
                Kind = NewsKind.Quake,
                What = "there was an earthquake of magnitude " + Fmt.Num(mag, 1),
                Where = "near " + town.Name,
                When = $"on {Fmt.Day(local)} at {Fmt.Clock(local)}",
                Numbers = [Fmt.Num(mag, 1), Fmt.DayNum(local), Fmt.Clock(local)],
                Names = [[town.Name]],
                Source = "the Swiss Seismological Service",
                Url = "https://www.seismo.ethz.ch/en/earthquakes/switzerland/",
                Published = at,
                Expires = at.AddHours(24),
                Cantons = [town.Canton],
                Place = town with { Lat = lat, Lon = lon },
            };
            if (ctx.Ok(fact)) res.Add(fact);
        }
        return res;
    }
}
