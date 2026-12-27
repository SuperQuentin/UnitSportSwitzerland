using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RangeSight;

// RangeSight (#2407): the second pass of the shooting-range table. It makes every lane that stays open see its target, over the real world and past everything the game builds.
//
//   RangeSight --table shooting_ranges.tsv.gz --chunks <terrain_chunks> --tlm <SWISSTLM3D_..._LV95_LN02.gpkg> --out shooting_ranges.tsv.gz [--lanes lanes.tsv] [--jobs N]
//
// Per row it writes: the setback (pads in front of the real front of the house, lane by lane), the platform and frame lifts, the lanes with no target (their frame would stand in a longer
// range's line of fire), the bank's limits (same reason), the side the flagpole has room on, whether a mapped wall must be cleared, and the lanes still blocked, which are closed.
// Everything is laid out and built with the game's own RangeLayout and RangeParts over the built tiles (ground, buildings, roads) and the swissTLM3D footprints.
// The method: docs/notes/terrain/shooting-ranges.md. Deterministic: rows that stand round each other are worked out together, the longest range first.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string? Arg(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
if (Arg("--table") is not { } table || Arg("--chunks") is not { } chunks || Arg("--tlm") is not { } tlm || Arg("--out") is not { } outFile)
{
    Console.Error.WriteLine("RangeSight --table <in.tsv.gz> --chunks <terrain_chunks> --tlm <swissTLM3D.gpkg> --out <out.tsv.gz> [--lanes <lanes.tsv>] [--jobs N]");
    return 2;
}
int jobs = int.Parse(Arg("--jobs") ?? "4");

string header;
using (var fs = File.OpenRead(table))
{
    using var gz = new GZipStream(fs, CompressionMode.Decompress);
    using var r = new StreamReader(gz);
    header = r.ReadLine()![ShootingRangeFormat.Header.Length..].Trim();
}
List<ShootingRangeRecord> rows;
using (var fs = File.OpenRead(table)) rows = ShootingRangeFormat.Read(fs);

// the rows standing round each other, whatever facility they are filed under
var circles = rows.Select(ShootingRanges.Circle).ToList();
var index = rows.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);
var parent = Enumerable.Range(0, rows.Count).ToArray();
int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
var around = new List<string>[rows.Count];
for (int i = 0; i < rows.Count; i++)
{
    around[i] = ShootingRanges.Around(rows[i], rows, circles).Select(r => r.Id).ToList();
    foreach (var id in around[i]) parent[Find(i)] = Find(index[id]);
}
var sites = Enumerable.Range(0, rows.Count).GroupBy(Find).Select(g => g.ToList()).OrderByDescending(g => g.Count).ToList();

var done = new ConcurrentDictionary<string, ShootingRangeRecord>();
var lanes = new ConcurrentBag<LaneFate>();
int count = 0;
using (var grounds = new ThreadLocal<RealGround>(() => new RealGround(chunks, tlm), true))
{
    Parallel.ForEach(sites, new ParallelOptions { MaxDegreeOfParallelism = jobs }, site =>
    {
        var pass = new SitePass(grounds.Value!, site.ToDictionary(i => rows[i].Id, i => (rows[i], around[i])));
        pass.Run();
        foreach (var (id, r) in pass.Current) done[id] = r;
        foreach (var f in pass.Fates) lanes.Add(f);
        int n = Interlocked.Increment(ref count);
        if (n % 400 == 0) Console.WriteLine($"rangesight: {n} of {sites.Count} sites");
    });
    foreach (var g in grounds.Values) g.Dispose();
}

using (var fs = File.Create(outFile))
    ShootingRangeFormat.Write(fs, header.Contains("+sight") ? header : header + " +sight", rows.Select(r => done[r.Id]).ToList());

// ---- the numbers ------------------------------------------------------------------------------------------------------------------------------------------
var fates = lanes.OrderBy(f => f.Row, StringComparer.Ordinal).ThenBy(f => f.Lane).ToList();
if (Arg("--lanes") is { } lanesFile)
    File.WriteAllLines(lanesFile, fates.Select(f => FormattableString.Invariant($"{f.Row}\t{f.Distance}\t{f.Lane}\t{f.Fate}\t{f.Setback:F1}\t{f.EyeE:F2}\t{f.EyeN:F2}\t{f.AimE:F2}\t{f.AimN:F2}")).Prepend("row\tdist\tlane\tfate\tsetback\teyee\teyen\taime\taimn"));
Console.WriteLine($"rangesight: {rows.Count} rows, {rows.Count(r => r.FiringA != null)} with a firing line, {sites.Count} sites (largest {sites[0].Count} rows); written {outFile}");
foreach (var band in fates.GroupBy(f => f.Distance >= 100 ? "100 m+" : f.Distance >= 45 ? "45-99 m" : "up to 44 m").OrderBy(g => g.Key, StringComparer.Ordinal))
{
    var open = band.Where(f => f.Fate.StartsWith("open")).ToList();
    var byRow = band.GroupBy(f => f.Row).ToList();
    Console.WriteLine($"  {band.Key}: {byRow.Count} rows, {band.Count()} lanes, {band.Count(f => f.HasPad)} with a firing point, {open.Count} shootable; rows with no shootable lane {byRow.Count(g => g.All(f => !f.Fate.StartsWith("open")))}");
    foreach (var g in band.Where(f => !f.Fate.StartsWith("open")).GroupBy(f => f.Fate).OrderByDescending(g => g.Count()))
        Console.WriteLine($"      {g.Key}: {g.Count()} lanes in {g.Select(f => f.Row).Distinct().Count()} rows");
    var set = open.Select(f => f.Setback).Order().ToList();
    if (set.Count > 0) Console.WriteLine(FormattableString.Invariant($"      setback of the shootable lanes, m: median {set[set.Count / 2]:F1}, 90 % {set[set.Count * 9 / 10]:F1}, most {set[^1]:F1}"));
}
var all = done.Values.ToList();
Console.WriteLine($"  rows lifted {all.Count(r => r.FiringLift > 0 || r.TargetLift > 0)}, with targets left out {all.Count(r => r.Omit.Length > 0)} ({all.Sum(r => r.OmittedLanes.Count)} targets), with a limited bank {all.Count(r => r.Bank.Length > 0)}, "
    + $"with walls cleared {all.Count(r => r.ClearWalls)}, with a firing line and no room for the flag {all.Count(r => r.FiringA != null && r.Flag == 0)}");
return 0;
