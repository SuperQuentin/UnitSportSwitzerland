using System.Collections.Concurrent;
using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Construction;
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
        long ticks = 0, findTicks = 0, openTicks = 0;
        int spiked = 0, still = 0, cells = 0, bottomless = 0;
        var bank = new Bank();
        var where = new ConcurrentDictionary<string, int>();
        var spikes = new ConcurrentBag<string>();
        Parallel.ForEach(Partitioner.Create(keys, EnumerablePartitionerOptions.NoBuffering),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4) }, key =>
        {
            try
            {
                if (store.Get(key) is not { Heights: not null, Roads: { } roads } content || !roads.Segments.Exists(s => (s.Flags & RoadFlags.Tunnel) != 0)) return;
                Interlocked.Increment(ref leaves);
                var prepared = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, drawn: false, neighbours: k => store.Get(k));
                var stand = prepared.Stand;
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
                // the ground standing in the openings (#3515): by the leaf's own holes, by those it is drawn and collided with, and
                // whether something is underfoot all over the opening
                long o0 = System.Diagnostics.Stopwatch.GetTimestamp();
                works.Open(stand.Roads!, stand.Walked, prepared.Side, (float)LeafStandIn.Offset, content.Holes?.ToHashSet());
                Interlocked.Add(ref openTicks, System.Diagnostics.Stopwatch.GetTimestamp() - o0);
                var walked = LeafCollision.PatchesOf(key).SelectMany(p => prepared.Patch(p, buildings: false)).ToArray();
                // the same with the squares still there: what was underfoot before
                var before = new List<Vector3>(walked);
                foreach (int q in works.Opened)
                {
                    int cellBits = System.Numerics.BitOperations.Log2((uint)(prepared.Side - 1)), a = (q >> cellBits) * prepared.Side + (q & ((1 << cellBits) - 1));
                    Vector3 V(int k) => new(stand.Walked[k * 3], stand.Walked[k * 3 + 1], stand.Walked[k * 3 + 2]);
                    before.AddRange([V(a), V(a + prepared.Side + 1), V(a + 1), V(a), V(a + prepared.Side), V(a + prepared.Side + 1)]);
                }
                var beforeFaces = before.ToArray();
                bank.Look(key, prepared, works, inv);
                foreach (var (p, _) in works.Faces)
                {
                    int was = MouthWorks.InOpening(stand.Roads!, p, stand.Walked, prepared.Side, (float)LeafStandIn.Offset, content.Holes?.ToHashSet(), 20).Count;
                    int now = MouthWorks.InOpening(stand.Roads!, p, stand.Walked, prepared.Side, (float)LeafStandIn.Offset, prepared.Holes?.ToHashSet(), 20).Count;
                    var open = Gaps(stand.Roads!, p, walked);
                    var had = Gaps(stand.Roads!, p, beforeFaces).Select(g => g.At).ToHashSet();
                    string road = stand.Roads!.Segments.Exists(s => RoadTunnels.IsBore(s) && MouthWorks.EndsAt(s, p.Inward)) ? "road" : "rail or water";
                    int gaps = 0, side = prepared.Side - 1, bits = System.Numerics.BitOperations.Log2((uint)side);
                    var lattice = LeafFrames.Swiss.TransformOf(key);
                    foreach (var (at0, along, off) in open)
                    {
                        var (i, j, _) = lattice.LocalToLattice(at0.X, at0.Y, at0.Z);
                        int cell = LeafHoles.Quad((int)Math.Floor(i), (int)Math.Floor(j), bits);
                        string kind = i < 0 || j < 0 || i >= side || j >= side ? "outside the leaf"
                            : works.Opened.Contains(cell) ? "opened" : prepared.Holes?.Contains(cell) == true ? "the leaf's own hole" : "ground there";
                        // ours: a floor lost with the squares, or none laid where they went
                        bool ours = kind == "opened" || !had.Contains(at0);
                        if (ours) gaps++;
                        where.AddOrUpdate(string.Create(inv, $"{road}, {(ours ? "new" : "old")}, {kind}, {along:F1} m in, nearest {(off > 90 ? "none" : off.ToString("F0", inv) + " m")}"), 1, (_, c) => c + 1);
                    }
                    if (was > 0) Interlocked.Increment(ref spiked);
                    if (now > 0) Interlocked.Increment(ref still);
                    if (gaps > 0) Interlocked.Increment(ref bottomless);
                    Interlocked.Add(ref cells, was);
                    if (was == 0 && now == 0 && gaps == 0) continue;
                    var at = GlobalPos.OfTile(stand.Id, p.Mouth.X, p.Mouth.Y, p.Mouth.Z).Geodetic;
                    spikes.Add(string.Create(inv, $"[mouthcheck]   {at.LatDeg:F6},{at.LonDeg:F6} ({key}): {was} squares stood in the opening, {now} now, {gaps} points left without a floor ({open.Count} with those that had none before, {road})"));
                }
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
        foreach (var r in rows.Where(r => r.Left > 0 || r.Cut > 0).OrderByDescending(r => r.Left).ThenByDescending(r => r.Cut).ThenBy(r => r.Place)) GD.Print(Text(r));
        GD.Print(string.Create(inv, $"[mouthcheck] ground in the opening (#3515): {spiked} of {mouths} mouths by the leaves' own holes, {cells} squares; {still} now; {bottomless} left with a point without a floor; {openTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, leaves):F1} ms a leaf"));
        bank.Print(inv);
        foreach (var (k, c) in where.OrderBy(w => w.Key, StringComparer.Ordinal)) GD.Print($"[mouthcheck] gap {k}: {c}");
        foreach (string s in spikes.OrderBy(s => s, StringComparer.Ordinal)) GD.Print(s);
        bool ok = failed == 0 && worst < 3 && still == 0 && bottomless == 0 && bank.Ok;
        GD.Print($"RESULT mouthcheck {(ok ? "PASS" : "FAIL")}: the longest open run {worst} m, {still} mouths with ground in the opening, {bottomless} with a point without a floor");
        return ok ? 0 : 1;
    }

    /// <summary>The ground before the walls (#3515, <see cref="GroundDrop"/>): where it stood over the road at their feet, and what the cut left.</summary>
    private sealed class Bank
    {
        private int _leaves, _walls, _drops, _points, _lumps, _left, _over, _holes, _edge, _bare;
        private long _ticks, _worst, _planTicks, _drawTicks;
        private readonly ConcurrentDictionary<string, int> _why = new();
        private readonly ConcurrentBag<string> _places = new();

        public bool Ok => _left == 0 && _over == 0 && _holes == 0 && _edge == 0;

        public void Look(CubeKey key, LeafCollision prepared, MouthWorks fresh, CultureInfo inv)
        {
            if (prepared.Stand.Mouths is not { Walls.Count: > 0 } works) return;
            Interlocked.Increment(ref _leaves);
            Interlocked.Add(ref _walls, works.Walls.Count);
            Interlocked.Add(ref _drops, works.Drops.Count);
            // the wall points with no road at their foot, over the way through or by the leaf's edge: nothing is taken down there
            Interlocked.Add(ref _bare, works.Walls.Sum(w => w.Length) - works.Drops.Sum(d => d.Line.Length));
            long p0 = System.Diagnostics.Stopwatch.GetTimestamp();
            fresh.PlanDrops(prepared.Stand.Roads!, null);
            Interlocked.Add(ref _planTicks, System.Diagnostics.Stopwatch.GetTimestamp() - p0);
            var why = new Dictionary<string, int>();
            fresh.PlanDrops(prepared.Stand.Roads!, null, why);
            foreach (var (reason, count) in why) _why.AddOrUpdate(reason, count, (_, c) => c + count);
            if (works.Drops.Count == 0) return;
            int n = prepared.Side, bits = System.Numerics.BitOperations.Log2((uint)(n - 1));
            var drops = works.DropsInAnchor((float)LeafStandIn.Offset);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var (cells, was) = LeafCollision.DropCells(prepared.Stand.Walked, n, prepared.Holes?.ToHashSet(), null, drops);
            var now = PitTerrain.DropFaces(was, drops);
            long t = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            Interlocked.Add(ref _ticks, t);
            for (long w = Interlocked.Read(ref _worst); t > w; w = Interlocked.Read(ref _worst)) if (Interlocked.CompareExchange(ref _worst, t, w) == w) break;
            // the same on a whole mesh, as drawn
            var mesh = new Vector3[n * n];
            for (int k = 0; k < mesh.Length; k++) mesh[k] = new Vector3(prepared.Stand.Walked[k * 3], prepared.Stand.Walked[k * 3 + 1], prepared.Stand.Walked[k * 3 + 2]);
            var ix = new List<int>(n * n * 6);
            for (int j = 0; j + 1 < n; j++)
                for (int i = 0; i + 1 < n; i++)
                    if (prepared.Holes?.Contains(i + (j << bits)) != true) { int a = j * n + i; ix.AddRange([a, a + n + 1, a + 1, a, a + n, a + n + 1]); }
            var index = ix.ToArray();
            long d0 = System.Diagnostics.Stopwatch.GetTimestamp();
            PitTerrain.DropMesh(mesh, new Color[mesh.Length], new Vector3[mesh.Length], index, drops);
            Interlocked.Add(ref _drawTicks, System.Diagnostics.Stopwatch.GetTimestamp() - d0);
            // the leaf's last squares are its neighbour's too: untouched
            var kept = new HashSet<(Vector3, Vector3, Vector3)>();
            for (int k = 0; k + 2 < now.Count; k += 3) kept.Add((now[k], now[k + 1], now[k + 2]));
            int c = 0;
            foreach (int cell in cells)
            {
                int i = cell & ((1 << bits) - 1), j = cell >> bits, at = c++ * 6;
                if (i > 0 && j > 0 && i < n - 2 && j < n - 2) continue;
                if (!kept.Contains((was[at], was[at + 1], was[at + 2])) || !kept.Contains((was[at + 3], was[at + 4], was[at + 5]))) Interlocked.Increment(ref _edge);
            }
            foreach (var d in drops)
            {
                List<Vector3> Near(List<Vector3> all)
                {
                    var near = new List<Vector3>();
                    Rect2[] box = [d.Box.Grow(0.5f)];
                    for (int k = 0; k + 2 < all.Count; k += 3) if (PitTerrain.Meets(all[k], all[k + 1], all[k + 2], box)) near.AddRange([all[k], all[k + 1], all[k + 2]]);
                    return near;
                }
                List<Vector3> nearWas = Near(was), nearNow = Near(now);
                PitTerrain.MeshProfile before = new(nearWas), after = new(nearNow);
                int lumps = 0, left = 0, holes = 0;
                for (int k = 0; k + 1 < d.Line.Length; k++)
                    for (float s = 0.05f; s < 1; s += 0.3f)
                        for (float o = 0.05f; o < Math.Max(1f, Mathf.Lerp(d.Flat[k], d.Flat[k + 1], s)); o += 0.23f)
                        {
                            var p = d.Line[k].Lerp(d.Line[k + 1], s) + d.Out[k].Lerp(d.Out[k + 1], s) * o;
                            float level = Mathf.Lerp(d.Level[k], d.Level[k + 1], s), flat = Mathf.Lerp(d.Flat[k], d.Flat[k + 1], s);
                            float a = before.At(p), b = after.At(p), bound = level + Math.Max(0, o - flat) * GroundDrop.Rise;
                            Interlocked.Increment(ref _points);
                            if (a > bound + 0.3f) lumps++;
                            if (b > bound + 0.1f) left++;
                            if (Under(nearWas, p, -0.002f) && !Under(nearNow, p, 0.002f)) holes++;
                        }
                Interlocked.Add(ref _lumps, lumps);
                Interlocked.Add(ref _left, left);
                Interlocked.Add(ref _holes, holes);
                if (lumps == 0 && left == 0 && holes == 0) continue;
                var g = GlobalPos.OfTile(prepared.Stand.Id, d.Line[0].X + LeafStandIn.Offset, d.Level[0], d.Line[0].Y + LeafStandIn.Offset).Geodetic;
                _places.Add(string.Create(inv, $"[mouthcheck] bank {g.LatDeg:F6},{g.LonDeg:F6} ({key}), {d.Line.Length - 1} m: {lumps} points over the road, {left} now, {holes} holes"));
            }
            // over a wall's own top, a metre before it and behind
            var whole = new PitTerrain.MeshProfile(now);
            foreach (var d in works.Drops)
                foreach (var wall in works.Walls)
                    foreach (var p in wall)
                    {
                        if (p.Outer.DistanceTo(d.Line[0]) > 60 || !d.Line.Any(q => q.DistanceTo(p.Outer) < 0.2f)) continue;
                        var o = (p.Outer - p.Inner).Normalized();
                        foreach (float at in new[] { 0.1f, 0.5f, 0.9f })
                            if (whole.At(p.Outer + o * at - new Vector2((float)LeafStandIn.Offset, (float)LeafStandIn.Offset)) > p.Top) Interlocked.Increment(ref _over);
                    }
        }

        /// <summary>Whether a triangle lies under a point, its sides moved out by <paramref name="by"/> m.</summary>
        private static bool Under(List<Vector3> t, Vector2 p, float by)
        {
            for (int k = 0; k + 2 < t.Count; k += 3)
            {
                float Off(Vector3 a, Vector3 b) => ((b.X - a.X) * (p.Y - a.Z) - (b.Z - a.Z) * (p.X - a.X)) / Math.Max(1e-4f, new Vector2(b.X - a.X, b.Z - a.Z).Length());
                float x = Off(t[k], t[k + 1]), y = Off(t[k + 1], t[k + 2]), z = Off(t[k + 2], t[k]);
                if (x >= -by && y >= -by && z >= -by) return true;
            }
            return false;
        }

        public void Print(CultureInfo inv)
        {
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            GD.Print(string.Create(inv, $"[mouthcheck] ground before the walls: {_walls} walls on {_leaves} leaves, {_drops} stretches taken down; of {_points} points {_lumps} stood over the road at the foot, {_left} now; {_over} over a wall's top; {_holes} holes; {_edge} squares changed at a leaf's edge; {_bare} wall points with nothing to take down; {_ticks * ms / Math.Max(1, _leaves):F1} ms a leaf, {_worst * ms:F1} at most; planned in {_planTicks * ms / Math.Max(1, _leaves):F1}, cut in the drawn mesh in {_drawTicks * ms / Math.Max(1, _leaves):F1} ms"));
            GD.Print("[mouthcheck] nothing taken down before the walls: " + string.Join(", ", _why.OrderByDescending(w => w.Value).Select(w => $"{w.Key} {w.Value}")));
            foreach (string s in _places.OrderBy(s => s, StringComparer.Ordinal)) GD.Print(s);
        }
    }

    /// <summary>The points of a mouth's carriageway, 2.5 m before its end to 2.5 m in, half a metre apart, with nothing solid near the road's height.</summary>
    /// <param name="walked">The leaf's collision triangles, anchor frame.</param>
    private static List<(Vector3 At, float Along, float Off)> Gaps(RoadTile tile, RoadMeshBuilder.TunnelPortal p, Vector3[] walked)
    {
        var level = MouthWorks.Level(tile, p);
        var inward = (new Vector2(p.Inward.X, p.Inward.Z) - new Vector2(p.Mouth.X, p.Mouth.Z)).Normalized();
        var side = new Vector2(-inward.Y, inward.X);
        const float Off = (float)LeafStandIn.Offset;
        float reach = p.HalfWidth + 3f;
        var near = new List<(Vector2 A, Vector2 B, Vector2 C, float Ya, float Yb, float Yc)>();
        for (int k = 0; k + 2 < walked.Length; k += 3)
        {
            Vector3 a = walked[k], b = walked[k + 1], c = walked[k + 2];
            float x = p.Inward.X - Off, z = p.Inward.Z - Off;
            if (Math.Min(a.X, Math.Min(b.X, c.X)) > x + reach || Math.Max(a.X, Math.Max(b.X, c.X)) < x - reach
                || Math.Min(a.Z, Math.Min(b.Z, c.Z)) > z + reach || Math.Max(a.Z, Math.Max(b.Z, c.Z)) < z - reach) continue;
            near.Add((new(a.X + Off, a.Z + Off), new(b.X + Off, b.Z + Off), new(c.X + Off, c.Z + Off), a.Y, b.Y, c.Y));
        }
        var gaps = new List<(Vector3, float, float)>();
        for (float along = -2.5f; along <= 2.5f; along += 0.5f)
            for (float across = -p.HalfWidth + 0.3f; across <= p.HalfWidth - 0.3f; across += 0.5f)
            {
                var q = new Vector2(p.Inward.X, p.Inward.Z) + inward * along + side * across;
                float y = level(q.X, q.Y);
                float off = 99;   // the solid nearest the road's height there, over it or under
                foreach (var t in near)
                {
                    float area = (t.B - t.A).Cross(t.C - t.A);
                    if (Math.Abs(area) < 1e-6f) continue;
                    float u = (q - t.A).Cross(t.C - t.A) / area, w = (t.B - t.A).Cross(q - t.A) / area;
                    if (u < -0.001f || w < -0.001f || u + w > 1.001f) continue;
                    float dy = t.Ya + (t.Yb - t.Ya) * u + (t.Yc - t.Ya) * w - y;
                    if (Math.Abs(dy) < Math.Abs(off)) off = dy;
                }
                if (Math.Abs(off) >= 0.6f) gaps.Add((new Vector3(q.X - Off, y, q.Y - Off), along, off));
            }
        return gaps;
    }
}
