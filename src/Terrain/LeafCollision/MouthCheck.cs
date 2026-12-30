using System.Collections.Concurrent;
using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--mouthcheck [--leaves dir] [--mouthat lat,lon,metres]</c> (#3343): the tunnel and underpass mouths of a store's earth leaves and the edges
/// of roads, footways and junctions that drop into their trenches (<see cref="MouthWorks"/>), without a world. Prints how many metres of edge
/// drop with nothing guarding them, how many the railings leave open, where the trench is cut into the road's own surface (what a road
/// build has to mend), the longest guarded and every open or cut place, and the planning's time. Fails when a run of 3 m or more stays open.
/// </summary>
public static class MouthCheck
{
    public static bool Requested => CmdArgs.Has("--mouthcheck");

    private sealed record Row(string Place, int Mouths, int Drops, int Left, int Cut, float Deepest, string Class);

    public static int Run()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var inv = CultureInfo.InvariantCulture;
        string dir = CmdArgs.Value("--leaves") ?? "E:/UnitSportSwitzerland/rebuild-street/cube";
        var store = LeafStore.Open(dir, kept: 48);
        var keys = store.Keys.OrderBy(k => k.Face).ThenBy(k => k.X >> 2).ThenBy(k => k.Y >> 2).ThenBy(k => k.X).ThenBy(k => k.Y).ToList();
        if (CmdArgs.Value("--mouthat")?.Split(',') is [var la, var lo, var ra])
        {
            double lat = double.Parse(la, inv), lon = double.Parse(lo, inv), metres = double.Parse(ra, inv);
            keys = keys.FindAll(k =>
            {
                var g = GlobalPos.OfTile(LeafStandIn.Id(k), LeafStandIn.Offset, 0, LeafStandIn.Offset).Geodetic;
                double north = (g.LatDeg - lat) * 111_200, east = (g.LonDeg - lon) * 111_200 * Math.Cos(lat * Math.PI / 180);
                return Math.Sqrt(north * north + east * east) <= metres;
            });
        }
        var rows = new ConcurrentBag<Row>();
        int leaves = 0, mouths = 0, rails = 0, failed = 0, worst = 0;
        long ticks = 0, findTicks = 0;
        Parallel.ForEach(Partitioner.Create(keys, EnumerablePartitionerOptions.NoBuffering),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4) }, key =>
        {
            try
            {
                if (store.Get(key) is not { Heights: not null, Roads: { } roads } content || !roads.Segments.Exists(s => (s.Flags & RoadFlags.Tunnel) != 0)) return;
                Interlocked.Increment(ref leaves);
                var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, drawn: false, neighbours: k => store.Get(k)).Stand;
                var samples = new List<MouthWorks.Sample>();
                long f0 = System.Diagnostics.Stopwatch.GetTimestamp();
                RoadMeshBuilder.ComputeTunnelPortals(stand.Roads!, stand.Grid);
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Interlocked.Add(ref findTicks, t0 - f0);
                var works = MouthWorks.Plan(stand.Roads!, stand.Grid, samples);
                Interlocked.Add(ref ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                if (works == null) return;
                Interlocked.Add(ref mouths, works.Faces.Count);
                Interlocked.Add(ref rails, works.Rails.Count);
                var guard = new List<Vector2>();
                foreach (var r in works.Rails)
                    for (int i = 0; i < r.PointCount; i++) guard.Add(new Vector2(r.Points[i * 4], r.Points[i * 4 + 2]));
                bool Guarded(MouthWorks.Sample s) => guard.Any(g => g.DistanceTo(new Vector2(s.At.X, s.At.Z)) < 1.2f);
                foreach (var (portal, _) in works.Faces)
                {
                    // each sample to its nearest mouth
                    var own = samples.Where(s => works.Faces.MinBy(f => f.Portal.Mouth.DistanceSquaredTo(s.At)).Portal.Mouth == portal.Mouth).ToList();
                    int run = 0, longest = 0;
                    Vector3 last = default;
                    foreach (var s in own)
                    {
                        run = !s.Open || Guarded(s) ? 0 : s.At.DistanceTo(last) < 1.6f ? run + 1 : 1;   // another edge starts anew
                        last = s.At;
                        longest = Math.Max(longest, run);
                    }
                    lock (rows) worst = Math.Max(worst, longest);
                    var g = GlobalPos.OfTile(stand.Id, portal.Mouth.X, portal.Mouth.Y, portal.Mouth.Z).Geodetic;
                    var open = own.Where(s => s.Open).ToList();
                    int cut = own.Count(s => s.CutIn);
                    if (open.Count > 0 || cut > 0)
                        rows.Add(new Row(string.Create(inv, $"{g.LatDeg:F6},{g.LonDeg:F6} ({key})"), 1, open.Count, open.Count(s => !Guarded(s)), cut,
                            open.Count > 0 ? open.Max(s => s.Drop) : 0, string.Join("/", own.Where(s => s.Open || s.CutIn).Select(s => s.Class).Distinct())));
                }
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failed) <= 5) GD.Print($"[mouthcheck] {key}: {e}");
            }
        });
        string Text(Row r) => string.Create(inv, $"[mouthcheck]   {r.Place}: {r.Drops} m drop, {r.Left} m left open, {r.Cut} m cut into the road, {r.Deepest:F1} m deep, {r.Class}");
        GD.Print(string.Create(inv, $"[mouthcheck] {leaves} leaves with tunnels of {keys.Count} from {dir}, {failed} failed, {clock.Elapsed.TotalSeconds:F0} s; planning {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, leaves):F1} ms a leaf, {findTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, leaves):F1} of it finding the mouths"));
        GD.Print(string.Create(inv, $"[mouthcheck] {mouths} mouths, {rows.Count(r => r.Drops > 0)} with an edge dropping into the trench: {rows.Sum(r => r.Drops)} m open before, {rows.Sum(r => r.Left)} m after, {rails} railings; {rows.Count(r => r.Cut > 0)} mouths cut into a road's surface along {rows.Sum(r => r.Cut)} m"));
        GD.Print("[mouthcheck] the longest guarded:");
        foreach (var r in rows.OrderByDescending(r => r.Drops - r.Left).ThenBy(r => r.Place).Take(20)) GD.Print(Text(r));
        GD.Print("[mouthcheck] left open or cut into the road:");
        foreach (var r in rows.Where(r => r.Left > 0 || r.Cut > 0).OrderByDescending(r => r.Left).ThenByDescending(r => r.Cut).ThenBy(r => r.Place).Take(200)) GD.Print(Text(r));
        bool ok = failed == 0 && worst < 3;
        GD.Print($"RESULT mouthcheck {(ok ? "PASS" : "FAIL")}: the longest open run {worst} m");
        return ok ? 0 : 1;
    }
}
