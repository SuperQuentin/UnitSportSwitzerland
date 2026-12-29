using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Tools.TerminalPlans;

// TerminalPlans <out folder> <plan input .txt | random:<count> | an airport's network .json or .json.gz> ...
// Draws each terminal's levels as one PNG and prints what its check finds.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length < 2) { Console.WriteLine("TerminalPlans <out folder> <input.txt | random:<count> | airport_site.json[.gz]> ..."); return 1; }
Directory.CreateDirectory(args[0]);
var inputs = new List<TerminalInput>();
foreach (string a in args.Skip(1))
{
    if (a.StartsWith("random:", StringComparison.Ordinal)) for (int i = a.Contains('=') ? int.Parse(a[8..]) : 0; i < (a.Contains('=') ? int.Parse(a[8..]) + 1 : int.Parse(a[7..])); i++) inputs.Add(TerminalSamples.Random(i));
    else if (a.EndsWith(".json", StringComparison.Ordinal) || a.EndsWith(".json.gz", StringComparison.Ordinal))
    {
        // all of an airport's terminals, as the game plans them
        using Stream file = File.OpenRead(a);
        using var text = new StreamReader(a.EndsWith(".gz", StringComparison.Ordinal) ? new GZipStream(file, CompressionMode.Decompress) : file);
        inputs.AddRange(TerminalPlace.Of(TerminalFit.Settle(AirportSite.FromJson(text.ReadToEnd()))).Select(p => p.Input));
    }
    else inputs.Add(TerminalSamples.Read(a));
}
int bad = 0;
var said = new string[inputs.Count];
Parallel.For(0, inputs.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, i =>
{
    var o = new StringBuilder();
    var input = inputs[i];
    var clock = Stopwatch.StartNew();
    double cpu = Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;
    var plan = TerminalPlanner.Plan(input, out string why);
    double ms = inputs.Count == 1 ? Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds - cpu : clock.Elapsed.TotalMilliseconds;
    if (plan == null) { said[i] = $"{input.Key}: no plan ({why})\n"; return; }
    var problems = TerminalCheck.Problems(plan);
    if (problems.Count > 0) Interlocked.Increment(ref bad);
    PlanPicture.Write(plan, Path.Combine(args[0], input.Key.Replace('/', '-') + ".png"));
    o.Append($"{input.Key}: {plan.Outline.Area:F0} m2, {plan.Levels.Count} level(s), {plan.PeakPassengers:F0} pax/h, {plan.Zones.Count} zones, {plan.Gates.Count} gates, {plan.Anchors.Count} anchors, used {TerminalCheck.Used(plan):P0}, {ms:F0} ms, {problems.Count} problem(s), {plan.Fingerprint():x16}\n");
    foreach (string s in problems.Take(12)) o.Append("   ! " + s + "\n");
    foreach (string s in plan.Notes) o.Append("   - " + s + "\n");
    // PLANS_SURVEY=1: rooms and counters, empty floor, dead ends, walks
    if (Environment.GetEnvironmentVariable("PLANS_SURVEY") != null) o.Append(Survey.Of(plan, input));
    // PLANS_SIGNS=1: the hanging signs, and every trip walked by somebody who only reads them (=2: each sign's text)
    if (Environment.GetEnvironmentVariable("PLANS_SIGNS") is { } signs)
    {
        clock.Restart();
        var ways = new WayPlan(plan);
        double took = clock.Elapsed.TotalMilliseconds;
        int trips = 0, lost = 0;
        var goals = new SortedDictionary<WayKind, int>();
        foreach (var (level, at, from) in ways.Starts())
            foreach (var t in ways.Targets.Where(t => WayPlan.Wanted(from, t, ways.LandAt(level, at))))
            {
                trips++;
                goals[t.Kind] = goals.GetValueOrDefault(t.Kind) + 1;
                var trip = WayReader.Find(ways, level, at, t.Id);
                if (!trip.Found && lost++ < 12) o.Append($"   ? from {from} at {at} on {level} to {t.Kind} {t.Ref}: {trip.Why}; read {string.Join(",", trip.Signs)}\n");
            }
        o.Append($"   {ways.Signs.Count} signs in {took:F0} ms, {trips} trips ({string.Join(", ", goals.Select(g => $"{g.Key} {g.Value}"))}), {lost} lost, rows {string.Join("/", ways.Signs.GroupBy(q => q.Rows.Count).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}"))}\n");
        foreach (string q in ways.Notes.Take(12)) o.Append("   ~ " + q + "\n");
        foreach (var q in ways.Signs)
            if (ways.Sight.Worst(q.Level, q.At, q.Faces, q.Room, q.Y, q.Y + q.Rows.Count * WayPlan.RowHeight) is { Part: > BoardSight.Least } hid)
                o.Append($"   ! sign {q.Id} at {q.At} faces {q.Faces} room {q.Room:F1} hides {hid.Part:P0} of {hid.Board} from {hid.From}\n");
        foreach (var n in NameSigns.Of(ways).Where(n => NameSigns.Hides(ways, n))) o.Append($"   ! name {n.Ref} at {n.At} hides a board\n");
        if (signs == "2") foreach (var q in ways.Signs) o.Append($"   s {q.Id} level {q.Level} at {q.At} reads {q.Reads} room {q.Room:F1}{(q.Link >= 0 ? $" link {q.Link}" : "")}{(q.AtBorder ? " (the border says it)" : "")}: {string.Join(" | ", q.Rows.Select(r => $"{r.Arrow} {r.Sector}{(r.Sector != null ? ":" : "")}{r.Kind} {(r.All ? "ALL " : "")}{r.Gates} {r.Minutes}'{(r.Toilets ? " wc" : "")}"))}\n");
    }
    if (Environment.GetEnvironmentVariable("PLANS_DUMP") != null)
    {
        foreach (var z in plan.Zones) o.Append($"   z {z.Id} {z.Land}{(z.Land != null ? " " : "")}{z.Kind} {z.Access} level {z.Level} in {z.Parent}: {(z.IsHall ? string.Join(" ", z.Pieces.Select(p => $"[{p.Min}..{p.Max} {p.Area:F0}]")) : z.Room)}\n");
        foreach (var d in plan.Doors) o.Append($"   d {d.Kind} {d.Ref} {d.From} > {d.To} at {d.At} w {d.Width:F1}\n");
        foreach (var a in plan.Anchors) o.Append($"   a {a.Kind} {a.Ref} in {a.Zone} level {a.Level} at {a.At} yaw {a.Yaw:F2} {a.W:F1} x {a.D:F1} up {a.Y:F1}{(a.Solid ? " solid" : "")}\n");
    }
    said[i] = o.ToString();
    if (Environment.GetEnvironmentVariable("PLANS_LIVE") != null) Console.WriteLine($"done {input.Key} {clock.ElapsedMilliseconds}");
});
foreach (string s in said) Console.Write(s);
Console.WriteLine($"{inputs.Count} terminals, {bad} with problems");
return bad > 0 ? 2 : 0;
