using System.Globalization;
using System.IO.Compression;
using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;

// RangeSight (#2407): the lifts that make every lane's face visible over the terrain, written into the shooting-range table.
//
//   RangeSight --table shooting_ranges.tsv.gz --chunks <terrain_chunks> --out shooting_ranges.tsv.gz [--report]
//
// For every row with a firing line it lays the row out with the game's own RangeLayout (the same lanes and firing points, the same trimming
// against the facility's other rows), and for each lane with a firing point walks the ground of the real built tiles (ChunkGrid.SampleMeshHeight:
// the surface the mesh draws) in 1 m steps from the shooter's eye to the middle of its face. The eye is 0.35 m over the firing point's ground (a prone
// shooter on a 5 cm pad) plus the firing platform's lift; the aim is the face's centre over the target's ground plus the target frames' lift. Where
// the ground (plus a margin) stands over that line, the platform and the frames must be raised: a point at the fraction t of the way needs
// lift_firing * (1 - t) + lift_target * t >= the ground's height over the unlifted line. The pair (firing, target), each 0..1.5 m in 0.1 m steps,
// that clears the most lanes is chosen, the smallest sum first (then the most even, then the lower platform); the lanes still blocked at that
// pair are listed as not shootable. Pure of the game's runtime: the lifts go in the table, so every peer builds and aims the same.
var opt = args.Where(a => a.StartsWith("--")).ToDictionary(a => a, a => Array.IndexOf(args, a) + 1 < args.Length ? args[Array.IndexOf(args, a) + 1] : "");
string table = opt["--table"], chunks = opt["--chunks"], outFile = opt["--out"];

const double EyeOverGround = 0.35;   // a prone eye over the pad's ground: the 5 cm pad and 0.30 m
const double Margin = 0.10;          // the line must clear the ground by this: the game's own tiles (earth leaves) differ from the flat ones by centimetres
const double Step = 0.1, Cap = ShootingRangeFormat.MaxLiftM;
int steps = (int)Math.Round(Cap / Step);

List<ShootingRangeRecord> rows;
string header;
using (var fs = File.OpenRead(table))
{
    using var gz = new GZipStream(fs, CompressionMode.Decompress);
    using var r = new StreamReader(gz);
    header = r.ReadLine()![ShootingRangeFormat.Header.Length..].Trim();
}
using (var fs = File.OpenRead(table)) rows = ShootingRangeFormat.Read(fs);
// the rows as they stand while the pass runs: a range whose pad is a longer range's (one facade, one pad) reads that range's lift, so the longer ranges go first
var current = rows.ToDictionary(r => r.Id);
var facilityIds = rows.GroupBy(r => r.Facility).ToDictionary(g => g.Key, g => g.Select(r => r.Id).ToList());

var cache = new Dictionary<(int, int), ChunkGrid?>();
var order = new Queue<(int, int)>();
int missingTiles = 0;
ChunkGrid? Tile(double e, double n)
{
    var id = TileId.FromLv95(e, n);
    var key = (id.E, id.N);
    if (cache.TryGetValue(key, out var g)) return g;
    string path = Path.Combine(chunks, ChunkFormat.ChunkFileName(id));
    ChunkGrid? grid = null;
    if (File.Exists(path)) { using var fs = File.OpenRead(path); grid = ChunkCodec.Decode(fs); }
    cache[key] = grid; order.Enqueue(key);
    while (order.Count > 60) cache.Remove(order.Dequeue());
    return grid;
}
double? Ground(double e, double n) => Tile(e, n) is { } t ? t.SampleMeshHeight(e, n) : null;
(double E, double N) Lv95(RangeLayout l, RangePoint p)
{
    var (e, n, _) = SwissGeodesy.FromWgs84(Ellipsoid.Wgs84.ToGeodetic(l.ToEcef(p)));
    return (e, n);
}

var stats = new Dictionary<string, Stat>();
foreach (var first in rows.Where(r => r.FiringA != null).OrderByDescending(r => r.DistanceM).ThenBy(r => r.Id, StringComparer.Ordinal))
{
    var row = current[first.Id] = first with { FiringLift = 0, TargetLift = 0, Blocked = "" };
    var l = RangeLayout.Of(row, facilityIds[row.Facility].Select(id => current[id]).ToList());
    string cls = row.DistanceM >= 100 ? "100+ m" : row.DistanceM >= 50 ? "50-60 m" : "25-40 m";
    var st = stats.TryGetValue(cls, out var s0) ? s0 : stats[cls] = new Stat();
    // every lane with a firing point: the constraints its line of sight puts on the lifts
    var lanes = new List<(int Number, List<(double T, double Need)> Need, double Worst, double? Fixed)>();
    bool missing = false;
    foreach (var lane in l.Lanes)
    {
        if (lane.Firing is not { } f) continue;
        var tg = Lv95(l, new RangePoint(lane.Target.X, 0, 0));
        var fp = Lv95(l, new RangePoint(f.X, f.Y, f.Z));
        var gt = Ground(tg.E, tg.N); var gf = Ground(fp.E, fp.N);
        if (gt is null || gf is null) { missing = true; break; }
        double eye = gf.Value + EyeOverGround, aim = gt.Value + lane.FaceHeight;
        double dx = tg.E - fp.E, dy = tg.N - fp.N, len = Math.Sqrt(dx * dx + dy * dy);
        var need = new List<(double, double)>();
        double worst = 0;
        for (double d = 1; d < len - 1; d += 1)
        {
            var g = Ground(fp.E + dx * d / len, fp.N + dy * d / len);
            if (g is null) { missing = true; break; }
            double t = d / len, over = g.Value + Margin - (eye + (aim - eye) * t);
            if (over > 0) need.Add((t, over));
            worst = Math.Max(worst, g.Value - (eye + (aim - eye) * t));
        }
        if (missing) break;
        lanes.Add((lane.Number, need, worst, lane.Shared ? lane.PadLift : null));
    }
    if (missing)
    {
        missingTiles++;
        continue;
    }
    bool Clear(int lane, double lf, double lt) => lanes[lane].Need.All(c => (lanes[lane].Fixed ?? lf) * (1 - c.T) + lt * c.T >= c.Need - 1e-9);
    int ClearCount(double lf, double lt) => Enumerable.Range(0, lanes.Count).Count(i => Clear(i, lf, lt));
    int reach = ClearCount(Cap, Cap);
    (double Lf, double Lt) pick = (0, 0);
    if (lanes.Count > 0)
    {
        var best = (Sum: double.MaxValue, Uneven: double.MaxValue, Lf: double.MaxValue);
        for (int i = 0; i <= steps; i++)
            for (int j = 0; j <= steps; j++)
            {
                double lf = i * Step, lt = j * Step;
                if (ClearCount(lf, lt) < reach) continue;
                var key = (Sum: (double)(i + j), Uneven: (double)Math.Abs(i - j), Lf: (double)i);
                if (key.CompareTo(best) < 0) { best = key; pick = (lf, lt); }
            }
    }
    var blocked = Enumerable.Range(0, lanes.Count).Where(i => !Clear(i, pick.Lf, pick.Lt)).Select(i => lanes[i].Number).ToList();
    current[row.Id] = row with { FiringLift = Math.Round(pick.Lf, 2), TargetLift = Math.Round(pick.Lt, 2), Blocked = string.Join(',', blocked) };
    // the numbers: before any lift, and after
    st.Rows++;
    st.Lanes += lanes.Count;
    int blockedBefore = Enumerable.Range(0, lanes.Count).Count(i => !Clear(i, 0, 0));
    st.LanesBlockedBefore += blockedBefore;
    if (blockedBefore > 0) st.RowsBlockedBefore++;
    st.MiddleBlockedBefore += lanes.Count > 0 && !Clear(lanes.Count / 2, 0, 0) ? 1 : 0;
    foreach (int i in Enumerable.Range(0, lanes.Count).Where(i => !Clear(i, 0, 0))) st.Penetration.Add(lanes[i].Worst);
    if (pick.Lf > 0 || pick.Lt > 0) st.RowsLifted++;
    st.LanesBlockedAfter += blocked.Count;
    if (blocked.Count > 0) st.RowsBlockedAfter++;
    st.Lf.Add(pick.Lf); st.Lt.Add(pick.Lt);
    if (blockedBefore > 0 && blocked.Count == 0) st.RowsCleared++;
}

using (var fs = File.Create(outFile))
    ShootingRangeFormat.Write(fs, header.Contains(" +sight") ? header : header + " +sight", rows.Select(r => current[r.Id]).ToList());

Console.WriteLine($"rangesight: {rows.Count} rows, {rows.Count(r => r.FiringA != null)} with a firing line, {missingTiles} without a real tile under them (no lift, nothing marked); written {outFile}");
foreach (var (cls, s) in stats.OrderBy(k => k.Key))
{
    double Q(List<double> v, double p) => v.Count == 0 ? 0 : v.Order().ElementAt(Math.Min(v.Count - 1, (int)(v.Count * p)));
    Console.WriteLine($"  {cls}: {s.Rows} rows, {s.Lanes} lanes with a firing point");
    Console.WriteLine($"    before: {s.LanesBlockedBefore} lanes blocked ({Pct(s.LanesBlockedBefore, s.Lanes)}), {s.RowsBlockedBefore} rows with a lane blocked ({Pct(s.RowsBlockedBefore, s.Rows)}), middle lane {s.MiddleBlockedBefore} rows ({Pct(s.MiddleBlockedBefore, s.Rows)}); "
        + $"worst penetration of a blocked lane median {Q(s.Penetration, .5):F2} m, 90 % under {Q(s.Penetration, .9):F2} m");
    Console.WriteLine($"    after:  {s.RowsLifted} rows lifted ({Pct(s.RowsLifted, s.Rows)}), {s.RowsCleared} of the blocked rows cleared; platform lift median {Q(s.Lf, .5):F1} m, 90 % {Q(s.Lf, .9):F1} m; "
        + $"frame lift median {Q(s.Lt, .5):F1} m, 90 % {Q(s.Lt, .9):F1} m; {s.LanesBlockedAfter} lanes not shootable ({Pct(s.LanesBlockedAfter, s.Lanes)}) in {s.RowsBlockedAfter} rows ({Pct(s.RowsBlockedAfter, s.Rows)})");
}
return 0;

static string Pct(int a, int b) => b == 0 ? "-" : $"{100.0 * a / b:F1} %";

sealed class Stat
{
    public int Rows, Lanes, LanesBlockedBefore, RowsBlockedBefore, MiddleBlockedBefore, RowsLifted, LanesBlockedAfter, RowsBlockedAfter, RowsCleared;
    public readonly List<double> Penetration = new(), Lf = new(), Lt = new();
}
