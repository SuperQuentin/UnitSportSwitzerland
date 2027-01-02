using System.Globalization;
using UnitSport.Npc.News;
using UnitSport.NewsService;

// The news worker (#2347). Settings come from the environment:
//   NEWS_OUT            where the packs go (default ./news): the web server serves index.json and <canton>.json from there
//   NEWS_DATA           the service's own folder (default ./news-data): facts, lines, cached answers. Never public.
//   NEWS_OTD_KEY        the free opentransportdata.swiss key; without it the SIRI-SX source is off
//   NEWS_ALLOW          comma list of the sources that are off by default: sed, police-vd, police-vs
//   NEWS_MODEL_URL      an OpenAI-compatible base ("http://localhost:8080/v1"); without it the written lines are published as they are
//   NEWS_MODEL          the model's name for that server
//   NEWS_REMARK_TEMP    the temperature for the casual remarks (default 0.8; the report is asked at 0.1)
//   NEWS_MODEL_SECONDS  how long a round may spend asking the model (default 600)
// --once: one round of every source, then exit; non-zero when every source failed.
string Env(string name, string fallback = "") => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
string outDir = Env("NEWS_OUT", "./news"), dataDir = Env("NEWS_DATA", "./news-data"), key = Env("NEWS_OTD_KEY");
var allow = Env("NEWS_ALLOW").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(a => a.ToLowerInvariant()).ToHashSet();
bool once = args.Contains("--once");
var budget = TimeSpan.FromSeconds(int.TryParse(Env("NEWS_MODEL_SECONDS"), NumberStyles.None, CultureInfo.InvariantCulture, out var secs) ? secs : 600);

void Log(string msg) => Console.WriteLine($"{DateTime.UtcNow:HH:mm:ss}Z {msg}");

var sources = new List<ISource> { new SlfSource(), new ForecastSource(), new GustSource(), new BaselSource() };
if (key.Length > 0) sources.Add(new SiriSource(key)); else Log("siri: off (no NEWS_OTD_KEY)");
foreach (var a in allow)
    switch (a)
    {
        case "sed": sources.Add(new SedSource()); break;
        case "police-vd": sources.Add(new PoliceSource(a, "https://www.vd.ch/djes/polcant/medias/communiques-de-presse/flux.rss", "VD", "the cantonal police of Vaud")); break;
        case "police-vs": sources.Add(new PoliceSource(a, "https://www.policevalais.ch/feed/", "VS", "the cantonal police of Valais")); break;
        default: Log($"NEWS_ALLOW: no source called {a}"); break;
    }

Directory.CreateDirectory(dataDir);
var places = PlaceFinder.Embedded();
var state = new State(Path.Combine(dataDir, "state.json"));
state.Load(DateTime.UtcNow);
var lines = new LineStore(Path.Combine(dataDir, "lines.json"));
lines.Load();
using var fetcher = new Fetcher(Path.Combine(dataDir, "http"), Log);
using var model = Env("NEWS_MODEL_URL") is { Length: > 0 } url ? new ModelClient(url, Env("NEWS_MODEL", "default")) : null;
using var remarkModel = Env("NEWS_MODEL_URL") is { Length: > 0 } url2
    ? new ModelClient(url2, Env("NEWS_MODEL", "default"), double.TryParse(Env("NEWS_REMARK_TEMP"), NumberStyles.Float, CultureInfo.InvariantCulture, out var temp) ? temp : 0.8) : null;
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
var ct = cts.Token;

var next = sources.ToDictionary(s => s.Name, _ => DateTime.MinValue);
var fails = sources.ToDictionary(s => s.Name, _ => 0);
Log($"news service: {sources.Count} sources ({string.Join(", ", sources.Select(s => s.Name))}), model {(model is null ? "off" : "on")}, out {outDir}");

bool anyOk = false;
while (!ct.IsCancellationRequested)
{
    var due = sources.Where(s => next[s.Name] <= DateTime.UtcNow).ToList();
    var runs = due.Select(s => (Source: s, Ctx: Context(s))).ToList();
    var results = await Task.WhenAll(runs.Select(r => FetchOne(r.Source, r.Ctx)));
    // one after the other, here: the fetches ran side by side and the state is not for that
    foreach (var (s, facts) in due.Zip(results))
        if (facts != null) { state.Apply(s, facts, DateTime.UtcNow); anyOk = true; }
    if (due.Count > 0) { state.Save(); Publish(); }
    if (model != null && remarkModel != null && await lines.Ask(state.All.ToList(), model, remarkModel, budget, () => sources.Any(s => next[s.Name] <= DateTime.UtcNow), Log, ct) > 0) Publish();
    if (once) break;
    var wait = next.Values.Min() - DateTime.UtcNow;
    try { await Task.Delay(wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait, ct); }
    catch (OperationCanceledException) { }
}
return once && !anyOk ? 1 : 0;

Intake Context(ISource s)
{
    int shown = 0;
    return new Intake(places, DateTime.UtcNow, fetcher, state.Of(s.Name), m => { if (shown++ < 20) Log($"{s.Name} {m}"); });
}

async Task<IReadOnlyList<NewsFact>?> FetchOne(ISource s, Intake ctx)
{
    try
    {
        var facts = await s.Fetch(ctx, ct);
        lock (next) { fails[s.Name] = 0; next[s.Name] = DateTime.UtcNow + s.Every; }
        Log($"{s.Name} ok: {facts.Count.ToString(CultureInfo.InvariantCulture)} facts, {ctx.Unread.ToString(CultureInfo.InvariantCulture)} unread");
        return facts;
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
    catch (Exception e)
    {
        // a failed fetch keeps what the source had; the next try waits 5 minutes (or the source's period, if shorter), then twice that, up to an hour
        TimeSpan wait;
        lock (next)
        {
            int n = fails[s.Name]++;
            var first = s.Every < TimeSpan.FromMinutes(5) ? s.Every : TimeSpan.FromMinutes(5);
            wait = TimeSpan.FromTicks(Math.Min(first.Ticks << Math.Min(n, 6), TimeSpan.TicksPerHour));
            if (e is FetchException { RetryAfter: { } ra } && ra > wait) wait = ra;
            next[s.Name] = DateTime.UtcNow + wait;
        }
        Log($"{s.Name} failed ({e.GetType().Name}: {e.Message}); keeping {state.Of(s.Name).Count.ToString(CultureInfo.InvariantCulture)} facts, next try in {wait.TotalMinutes.ToString("F0", CultureInfo.InvariantCulture)} min");
        return null;
    }
}

void Publish()
{
    var now = DateTime.UtcNow;
    var entries = state.All.Select(f => lines.Get(f) is { } l ? new NewsEntry(f, l.Text, l.By) { Remarks = l.Remarks ?? [] } : new NewsEntry(f, NewsWriter.Written(f), NewsWriter.By.Written)).ToList();
    int written = Packs.Write(outDir, entries, now);
    lines.Save(state.All);
    Log($"packs: {entries.Count.ToString(CultureInfo.InvariantCulture)} lines, {written.ToString(CultureInfo.InvariantCulture)} files changed in {outDir}");
}
