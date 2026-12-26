using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;
using UnitSport.World;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// <c>--terminalgroundcheck DIR[,DIR]</c> (#2970), headless, no world: over a region folder's own leaves, prepared as a body stands
/// on them (dressed by the terminals, then blended to the roads), no ground comes through a terminal's floor, and from every street
/// door the ground leads to the kerb without a step. A road once raised the ground again inside Zurich's Terminal 1.
/// </summary>
public static class TerminalGroundCheck
{
    /// <summary>What a passenger's trolley and a car take between two points a metre apart, and the climb from door to kerb.</summary>
    private const float Step = 0.35f, Climb = 0.1f;

    public static bool Requested => CmdArgs.Value("--terminalgroundcheck") != null;

    public static int Run()
    {
        bool ok = true;
        foreach (string dir in CmdArgs.Value("--terminalgroundcheck")!.Split(','))
            foreach (var site in AirportSites.Read(dir)) ok &= Check(dir, site);
        GD.Print($"[terminalground] RESULT: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    private static bool Check(string dir, AirportSite site)
    {
        var known = TerminalPlace.Of(site).Select(p => (Place: p, Plan: TerminalPlanner.Plan(p.Input, out _))).Where(p => p.Plan != null).ToList();
        if (known.Count == 0) return true;
        bool ok = true;
        try
        {
            foreach (var (p, plan) in known) TerminalGround.Add(p, plan!);
            var leaves = EarthLeaves.Region(LeafStore.Open(dir));
            var ground = new Dictionary<CubeKey, (float[] Walked, float[] Laid)?>();
            foreach (var (p, plan) in known)
            {
                float top = float.MinValue;
                int inside = 0;
                var near = new Dictionary<(int, int), List<(Vector3 At, float Road)>>();
                foreach (var key in TerminalGround.Leaves(p, LeafFrames.LeafLevel))
                {
                    if (!ground.TryGetValue(key, out var v))
                    {
                        v = null;
                        if (leaves.Get(key) is { Heights: not null } c)
                        {
                            var made = LeafCollision.Prepare(c, k => leaves.Get(k)?.Roads);
                            v = (made.Vertices.ToArray(), made.Bare);
                        }
                        ground[key] = v;
                    }
                    if (v is not var (walked, laid)) continue;
                    for (int i = 0; i + 2 < walked.Length; i += 3)
                    {
                        if (float.IsNaN(walked[i + 1])) continue;
                        var (x, y, z) = p.Frame.ToLocal(key.Anchor.ToEcef(walked[i], walked[i + 1], walked[i + 2]));
                        var at = new Vector2((float)x, (float)z);
                        if (at.Length() > p.Radius + 60) continue;
                        if (p.Outline.Contains(at)) { inside++; top = Math.Max(top, (float)y); }
                        var cell = ((int)MathF.Floor(at.X / 2), (int)MathF.Floor(at.Y / 2));
                        if (!near.TryGetValue(cell, out var there)) near[cell] = there = [];
                        there.Add((new Vector3(at.X, (float)y, at.Y), walked[i + 1] - laid[i + 1]));
                    }
                }
                bool dry = inside > 0 && top < 0.01f;
                ok &= dry;
                GD.Print($"[terminalground] {(dry ? "ok  " : "FAIL")} {p.Key}: {inside} points under it, the highest {top:F2} m over the floor");
                var kerb = site.Landside.Kerbs.Where(k => k.Terminal == p.Terminal.Id && k.Layer <= 0).SelectMany(k => LandsideRules.Every(k.Line, 1)).Select(p.In).ToList();
                if (kerb.Count == 0) continue;
                var stand = TerminalPlace.Stand(plan!);
                foreach (var d in plan!.Doors.Where(d => d.Kind == DoorKind.Entrance))
                {
                    Vector2 Placed(Vector2 q) => stand * new Vector3(q.X, 0, q.Y) is var w ? new Vector2(w.X, w.Z) : q;
                    var (from, to) = (Placed(d.At + d.Out * (TerminalApron.Flat + TerminalApron.Flange)), kerb.MinBy(k => k.DistanceSquaredTo(Placed(d.At))));
                    float floor = plan.Levels[d.Level].Y, last = floor, worst = 0, high = 0, length = Math.Max(1, from.DistanceTo(to));
                    var way = new List<string>();
                    for (float s = 0; s <= length; s += 1)
                    {
                        if (Height(near, from.Lerp(to, s / length)) is not var (y, road)) continue;
                        way.Add(Math.Abs(road) > 0.02f ? $"{y:F1}r{road:+0.0;-0.0}" : $"{y:F1}");
                        (worst, high, last) = (Math.Max(worst, Math.Abs(y - last)), Math.Max(high, Math.Abs(y - floor)), y);
                    }
                    bool walks = worst <= Step && high <= Math.Max(1.2f, length * Climb);
                    ok &= walks;
                    GD.Print($"[terminalground] {(walks ? "ok  " : "FAIL")} {p.Key} street door at {d.At.X:F0},{d.At.Y:F0}: {length:F0} m to the kerb, steepest metre {worst:F2}, {high:F2} m off the floor at most{(walks ? "" : $"; over the floor, metre by metre (r: a road moved it): {string.Join(" ", way)}")}");
                }
            }
        }
        finally { TerminalGround.Clear(); }
        return ok;
    }

    private static (float Y, float Road)? Height(Dictionary<(int, int), List<(Vector3 At, float Road)>> near, Vector2 at)
    {
        float best = 4;
        (float, float)? y = null;
        var (cx, cz) = ((int)MathF.Floor(at.X / 2), (int)MathF.Floor(at.Y / 2));
        for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++)
                if (near.TryGetValue((cx + i, cz + j), out var there))
                    foreach (var (p, road) in there)
                        if (new Vector2(p.X, p.Z).DistanceSquaredTo(at) is var d && d < best) (best, y) = (d, (p.Y, road));
        return y;
    }
}
