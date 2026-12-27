using System.Diagnostics;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--leafliftcheck [--leaves dir] [--box E0,N0,E1,N1]</c> (#3031): the floor lift on earth's leaf stand-ins.
/// It prepares every leaf of an LV95 box as the collision source does, twice: with the lift off (the before) and on.
/// For each it gives the time, the buildings lifted, and every drawn door's sill against the stand-in's walked ground
/// 0.8 m in front, as <c>--groundcheck</c> judges a flat tile's: buried over 10 cm, floating over 15 cm after the stoop.
/// The default box is Lausanne's slope (Ouchy to the cathedral); the leaves default to B4's.
/// Builds no world; prints a RESULT line and exits 0, or 1 when the lift adds buried or floating doors.
/// </summary>
public static class LeafLiftCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--leafliftcheck") >= 0;

    private record struct Pass(double Ms, double LiftMs, int Leaves, int Buildings, int Lifted, float MaxLift, int Doors, int Buried, int Floating,
        int Stoops, List<(float Off, string What)> Worst, List<float> Lifts, Dictionary<string, string> Bad);

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        string leavesDir = Arg("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube";
        var box = (Arg("--box") ?? "2537600,1151800,2538800,1153200").Split(',')
            .Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var store = LeafStore.Open(leavesDir);

        // the leaves under the box, every 100 m
        var keys = new List<CubeKey>();
        for (double e = box[0]; e <= box[2]; e += 100)
            for (double n = box[1]; n <= box[3]; n += 100)
            {
                var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                if (!keys.Contains(key) && store.Get(key) is { Heights: not null, Buildings.Buildings.Count: > 0 }) keys.Add(key);
            }
        GD.Print($"[leafliftcheck] {keys.Count} leaves with buildings under {string.Join(",", box)} in {leavesDir}");
        if (keys.Count == 0) { GD.Print("[leafliftcheck] RESULT FAIL no leaves"); return 1; }

        // every off pass before the on pass: a lift set on a building must not reach a later "before"
        FloorLift.Off = true;
        Measure(store, keys);
        var before = Measure(store, keys);
        FloorLift.Off = false;
        var after = Measure(store, keys);
        Say("before (--no-floorlift)", before);
        Say("after", after);
        var lifts = after.Lifts.Where(l => l > 0.05f).OrderBy(l => l).ToList();
        if (lifts.Count > 0)
            GD.Print($"[leafliftcheck] lifts over 5 cm: median {lifts[lifts.Count / 2]:F2} m, p90 {lifts[(int)(lifts.Count * 0.9)]:F2} m, max {lifts[^1]:F2} m");
        foreach (var (id, what) in after.Bad.Where(kv => !before.Bad.ContainsKey(kv.Key)).Take(20))
            GD.Print($"[leafliftcheck] new {id}: {what}");
        foreach (var (id, what) in before.Bad.Where(kv => !after.Bad.ContainsKey(kv.Key)).Take(8))
            GD.Print($"[leafliftcheck] cured {id}: {what}");
        GD.Print($"[leafliftcheck] bad doors new {after.Bad.Keys.Count(k => !before.Bad.ContainsKey(k))}, cured {before.Bad.Keys.Count(k => !after.Bad.ContainsKey(k))}");
        // the bar: at most half a percent of the doors more buried or floating than with no lift. The flat world took the same
        // lift with its floating doors from 39 to 48 over four Geneva and Lausanne tiles (#2271)
        int worse = after.Buried + after.Floating - before.Buried - before.Floating;
        bool ok = after.Lifted > 0 && worse <= 0.005 * after.Doors;
        GD.Print($"[leafliftcheck] RESULT {(ok ? "PASS" : "FAIL")} {after.Lifted} of {after.Buildings} buildings lifted; doors buried "
            + $"{before.Buried} -> {after.Buried}, floating {before.Floating} -> {after.Floating} ({100.0 * worse / Math.Max(1, after.Doors):F2} % of {after.Doors} doors worse); "
            + $"prepare {before.Ms / before.Leaves:F0} -> {after.Ms / after.Leaves:F0} ms a leaf, the lift itself {after.LiftMs / after.Leaves:F1} ms a leaf");
        return ok ? 0 : 1;
    }

    private static void Say(string what, Pass p) =>
        GD.Print($"[leafliftcheck] {what}: {p.Leaves} leaves in {p.Ms:F0} ms ({p.Ms / p.Leaves:F0} ms a leaf); {p.Buildings} buildings, {p.Lifted} lifted over 5 cm (max {p.MaxLift:F2} m); "
            + $"{p.Doors} doors, buried>10cm {p.Buried}, floating>15cm {p.Floating}, with a stoop {p.Stoops}"
            + (p.Worst.Count > 0 ? "; worst: " + string.Join(" | ", p.Worst.OrderByDescending(w => w.Off).Take(4).Select(w => $"{w.Off:F2} m {w.What}")) : ""));

    private static string LiftWalk(Building b) => $"floor {b.FloorY:F2} base {b.MinY:F2}";

    private static Pass Measure(LeafStore store, List<CubeKey> keys)
    {
        var p = new Pass(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, new(), new(), new());
        foreach (var key in keys)
        {
            if (store.Get(key) is not { } content) continue;
            var sw = Stopwatch.StartNew();
            var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads).Stand;
            p.Ms += sw.Elapsed.TotalMilliseconds;
            p.Leaves++;
            if (stand.Buildings is not { } bt) continue;
            if (!FloorLift.Off)
            {
                // the lift alone, again on the same stand-in (it sets every building's lift afresh): what the fix adds
                var lw = Stopwatch.StartNew();
                FloorLift.Apply(bt, stand.Grid, stand.Roads);
                p.LiftMs += lw.Elapsed.TotalMilliseconds;
            }
            foreach (var b in bt.Buildings)
            {
                p.Buildings++;
                p.Lifts.Add(b.FloorLift);
                if (b.FloorLift > 0.05f) p.Lifted++;
                p.MaxLift = Mathf.Max(p.MaxLift, b.FloorLift);
            }
            float Ground(Vector3 at) { var (e, n) = bt.Id.Global(at.X, at.Z); return (float)stand.Grid.SampleMeshHeight(e, n); }
            foreach (var d in stand.Doors ?? [])
            {
                if (d.Width <= 0 || !BuildingMeshBuilder.Drawn(bt.Buildings[d.Index])) continue;
                p.Doors++;
                var along = new Vector3(-d.Outward.Z, 0, d.Outward.X);
                float hw = Mathf.Min(d.Width / 2, 1.5f);
                var front = d.Position + d.Outward * 0.8f;
                float gl = Ground(front - along * hw), gr = Ground(front + along * hw), gm = Ground(front);
                float high = Mathf.Max(gm, Mathf.Max(gl, gr)), low = Mathf.Min(gm, Mathf.Min(gl, gr));
                float sill = d.Position.Y, drop = sill - low - d.Steps * d.Rise;
                if (d.Steps > 0) p.Stoops++;
                string where = $"leaf {key} door of #{d.Index} sill {sill:F2} front {low:F2}..{high:F2} steps {d.Steps} lift {bt.Buildings[d.Index].FloorLift:F2}";
                var at = bt.Id.Global(d.Position.X, d.Position.Z);
                string id = $"{key} {MathF.Round(d.Position.X * 2) / 2:F1},{MathF.Round(d.Position.Z * 2) / 2:F1}", full = $"{where} --at {at.E:F0},{at.N:F0} walk {LiftWalk(bt.Buildings[d.Index])}";
                if (high - sill > 0.1f) { p.Buried++; p.Worst.Add((high - sill, "buried " + where)); p.Bad[id] = $"buried {high - sill:F2} {full}"; }
                else if (drop > 0.15f) { p.Floating++; p.Worst.Add((drop, "floating " + where)); p.Bad[id] = $"floating {drop:F2} {full}"; }
            }
        }
        return p;
    }
}
