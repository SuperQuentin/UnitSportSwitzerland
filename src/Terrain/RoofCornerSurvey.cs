using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --roofcornersurvey REPS --leaves DIR --spots "A,B;A,B;..."</c> (#3484; a spot is LV95 E,N, or lat,lon, or a leaf X_Y of face 0):
/// the roof overhangs of the leaf under each spot by the triangles' rounded plane keys alone (before) and by the faces they lie in
/// (after): the corners that run more than <see cref="RoofOverhangs.MitreLimit"/> past the overhang's own depth, the edges that had a strip
/// and lost it, the looks with wide eaves and how deep theirs reach, the mesh's triangles and the best build time of REPS. FAIL on such a
/// corner after, or a lost strip. Real data only: in no tier.
/// </summary>
public static class RoofCornerSurvey
{
    public static bool Requested => CmdArgs.Has("--roofcornersurvey");

    public static int Run()
    {
        var store = LeafStore.Open(CmdArgs.Value("--leaves")!);
        int reps = Math.Max(1, (int)(CmdArgs.Double("--roofcornersurvey") ?? 5));
        bool ok = true;
        foreach (string spot in (CmdArgs.Value("--spots") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = spot.Split(',', '_').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var key = spot.Contains('_') ? new CubeKey(0, LeafFrames.LeafLevel, (int)at[0], (int)at[1])
                : Math.Abs(at[0]) <= 90 ? CubeKey.FromLatLon(at[0], at[1], LeafFrames.LeafLevel)
                : CubeKey.FromEcef(SwissGeodesy.ToEcef(at[0], at[1], 0), LeafFrames.LeafLevel);
            if (store.Get(key) is not { Heights: not null, Buildings.Buildings.Count: > 0 } content) { GD.Print($"[roofcorners] {spot}: no built leaf with buildings"); ok = false; continue; }
            if (LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand.Buildings is not { } tile) { ok = false; continue; }

            var looks = Enumerable.Range(0, tile.Buildings.Count).Select(i => BuildingMeshBuilder.DressOf(tile, i).Look).ToArray();
            Dictionary<(int, long, long), float> Edges(bool off, out int far, out int solids, out List<string> which)
            {
                RoofPlanes.Off = off;
                var cover = new RoofCover(tile, _ => true);
                var edges = new Dictionary<(int, long, long), float>();
                (far, solids, which) = (0, 0, []);
                for (int i = 0; i < tile.Buildings.Count; i++)
                {
                    var b = tile.Buildings[i];
                    var strips = RoofOverhangs.Plan(b, i, RegionalLooks.Reach(looks[i]) ?? RoofOverhangs.For(b.Kind), cover);
                    // how deep the strips at each vertex reach
                    var deep = new Dictionary<long, float>();
                    float Depth(RoofOverhangs.Strip s) => (s.OuterP - s.P).Cross((s.Q - s.P).Normalized()).Length();
                    foreach (var s in strips)
                        foreach (var p in new[] { s.P, s.Q }) deep[Key(p)] = Math.Max(deep.GetValueOrDefault(Key(p)), Depth(s));
                    int here = 0;
                    foreach (var s in strips)
                    {
                        var dir = (s.Q - s.P).Normalized();
                        long p = Key(s.P), q = Key(s.Q);
                        edges[p < q ? (i, p, q) : (i, q, p)] = Depth(s);
                        foreach (var (v, outer, sign) in new[] { (s.P, s.OuterP, -1f), (s.Q, s.OuterQ, 1f) })
                            if ((outer - v).Dot(dir) * sign > deep[Key(v)] + RoofOverhangs.MitreLimit + 0.02f)
                            {
                                here++;
                                if (which.Count < 20) which.Add($"{i} EGID {b.Egid} {b.Kind} {looks[i]}: {(outer - v).Dot(dir) * sign:F2} m past at {v}, depth {deep[Key(v)]:F2}");
                            }
                    }
                    far += here;
                    if (here > 0) solids++;
                }
                RoofPlanes.Off = false;
                return edges;
            }
            var before = Edges(true, out int far0, out int on0, out _);
            var after = Edges(false, out int far1, out int on1, out var left);
            var lost = before.Keys.Where(k => !after.ContainsKey(k)).ToArray();
            int gained = after.Keys.Count(k => !before.ContainsKey(k));

            double[] best = [double.MaxValue, double.MaxValue];
            int[] verts = [0, 0];
            for (int r = 0; r < 2 * reps + 2; r++)
            {
                RoofPlanes.Off = r % 2 == 0;
                long t0 = Stopwatch.GetTimestamp();
                verts[r % 2] = BuildingMeshBuilder.Build(tile, null, Styles.MeshDetail.High)?.Vertices.Length ?? 0;
                if (r > 1) best[r % 2] = Math.Min(best[r % 2], Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            }
            RoofPlanes.Off = false;
            GD.Print(FormattableString.Invariant($"[roofcorners] {spot} leaf {key.X}_{key.Y}: {tile.Buildings.Count} solids; corners too far {far0} -> {far1}, on {on0} -> {on1} buildings; strips {before.Count} -> {after.Count} (lost {lost.Length} on {lost.Select(k => k.Item1).Distinct().Count()} buildings, new {gained}); triangles {verts[0] / 3} -> {verts[1] / 3}; build {best[0]:F1} -> {best[1]:F1} ms"));
            foreach (var g in Enumerable.Range(0, looks.Length).GroupBy(i => looks[i]).OrderByDescending(g => g.Count()))
            {
                var mine = g.ToHashSet();
                float Mean(Dictionary<(int, long, long), float> e) => e.Where(x => mine.Contains(x.Key.Item1)).Select(x => x.Value).DefaultIfEmpty(0).Average();
                GD.Print(FormattableString.Invariant($"[roofcorners]   {g.Key}: {mine.Count} solids, strips {before.Keys.Count(k => mine.Contains(k.Item1))} -> {after.Keys.Count(k => mine.Contains(k.Item1))}, mean depth {Mean(before):F2} -> {Mean(after):F2} m"));
            }
            foreach (string line in left) GD.Print($"[roofcorners]   left: {line}");
            foreach (var k in lost.Take(20)) GD.Print(FormattableString.Invariant($"[roofcorners]   lost: {k.Item1} EGID {tile.Buildings[k.Item1].Egid} {looks[k.Item1]}, was {before[k]:F2} m deep"));
            ok &= far1 == 0 && lost.Length == 0;
        }
        GD.Print($"RESULT roofcorners {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }

    private static long Key(Vector3 p) =>
        ((long)((int)MathF.Round(p.X * 100f) + (1 << 20)) << 42) | ((long)((int)MathF.Round(p.Y * 100f) + (1 << 20)) << 21) | (long)((int)MathF.Round(p.Z * 100f) + (1 << 20));
}
