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
    /// <summary>What feet and wheels take between two points a metre apart.</summary>
    private const float Step = 0.35f;
    /// <summary>A kerb has this much in one go for cars and buses, metres, or half of a short one.</summary>
    private const float Stretch = 40;

    /// <summary>Ground this far over a floor shows, metres.</summary>
    private const float Through = 0.01f;

    /// <summary>A point of the ground over the floor: where, how high; the height the leaf has there as it is read, and what the town paving's grade and then the roads and the building sites added.</summary>
    private readonly record struct Point(Vector2 At, float Y, float Read, float Graded, float Blended, bool Floored);

    /// <summary>The ground that comes through a floor by patches of it, the highest first: how large, where, and who raised it.</summary>
    private static string Patches(List<Point> points)
    {
        var left = new List<Point>(points);
        var patches = new List<List<Point>>();
        while (left.Count > 0)
        {
            var patch = new List<Point> { left[^1] };
            left.RemoveAt(left.Count - 1);
            for (int i = 0; i < patch.Count; i++)
                for (int k = left.Count - 1; k >= 0; k--)
                    if (left[k].At.DistanceTo(patch[i].At) < 2) { patch.Add(left[k]); left.RemoveAt(k); }
            patches.Add(patch);
        }
        return string.Concat(patches.OrderByDescending(q => q.Max(o => o.Y)).Take(8).Select(q => q.MaxBy(o => o.Y) is var o
            ? $"\n[terminalground]        {q.Count} points at ({o.At.X:F0},{o.At.Y:F0}): {o.Y:F2} m; read {o.Read:F2}, paving {o.Graded:+0.00;-0.00;0}, roads and sites {o.Blended:+0.00;-0.00;0}{(o.Floored ? "" : ", not known as under a floor")}" : ""));
    }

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
            var ground = new Dictionary<CubeKey, (float[] Walked, float[] Laid, float[] Dressed, CubeLeafContent Leaf)?>();
            foreach (var (p, plan) in known)
            {
                float top = float.MinValue;
                int inside = 0;
                var through = new List<Point>();
                (float Off, Vector2 At) over = default, under = default;
                var (apron, frame) = p.Laid!.Value;
                var near = new Dictionary<(int, int), List<(Vector3 At, float Road)>>();
                foreach (var key in TerminalGround.Leaves(p, LeafFrames.LeafLevel))
                {
                    if (!ground.TryGetValue(key, out var v))
                    {
                        v = null;
                        if (leaves.Get(key) is { Heights: not null } c)
                        {
                            var made = LeafCollision.Prepare(c, k => leaves.Get(k)?.Roads, neighbours: leaves.Get);
                            v = (made.Vertices.ToArray(), made.Bare, CubeGeometry.Vertices(key, c.Heights!.Bits, c.Heights.Heights), c);
                        }
                        ground[key] = v;
                    }
                    if (v is not var (walked, laid, dressed, leaf)) continue;
                    for (int i = 0; i + 2 < walked.Length; i += 3)
                    {
                        if (float.IsNaN(walked[i + 1])) continue;
                        var (x, y, z) = p.Frame.ToLocal(key.Anchor.ToEcef(walked[i], walked[i + 1], walked[i + 2]));
                        var at = new Vector2((float)x, (float)z);
                        if (at.Length() > p.Radius + 60) continue;
                        if (p.Outline.Contains(at))
                        {
                            inside++;
                            top = Math.Max(top, (float)y);
                            if (y > Through) through.Add(new(at, (float)y, dressed[i + 1] - walked[i + 1] + (float)y, laid[i + 1] - dressed[i + 1], walked[i + 1] - laid[i + 1], leaf.Floored?[i / 3] == true));
                        }
                        // at the foot of the walls it is what the apron asks for, or a step or a gap shows there
                        else if (p.Outline.EdgeDistance(at) < TerminalApron.Flat && apron.Ground(frame.In(at), (float)y) is { } wanted)
                        {
                            float off = (float)y - wanted;
                            if (off > over.Off) over = (off, at);
                            if (off < under.Off) under = (off, at);
                        }
                        var cell = ((int)MathF.Floor(at.X / 2), (int)MathF.Floor(at.Y / 2));
                        if (!near.TryGetValue(cell, out var there)) near[cell] = there = [];
                        there.Add((new Vector3(at.X, (float)y, at.Y), walked[i + 1] - laid[i + 1]));
                    }
                }
                bool dry = inside > 0 && top < Through;
                ok &= dry;
                GD.Print($"[terminalground] {(dry ? "ok  " : "FAIL")} {p.Key}: {inside} points under it, the highest {top:F2} m over the floor{Patches(through)}");
                GD.Print($"[terminalground]      {p.Key} at the walls' foot: the ground up to {over.Off:F2} m over what is laid there ({over.At.X:F0},{over.At.Y:F0}), {-under.Off:F2} m under it ({under.At.X:F0},{under.At.Y:F0})");
                var kerb = site.Landside.Kerbs.Where(k => k.Terminal == p.Terminal.Id && k.Layer <= 0).SelectMany(k => LandsideRules.Every(k.Line, 1)).Select(p.In).ToList();
                if (kerb.Count == 0) continue;
                var stand = TerminalPlace.Stand(plan!);
                // a bus stops along it: the longest stretch without a step
                float steep = 0, run = 0, best = 0;
                for (int i = 1; i < kerb.Count; i++)
                {
                    float rise = kerb[i].DistanceTo(kerb[i - 1]) < 1.5f && Height(near, kerb[i - 1]) is var (h0, _) && Height(near, kerb[i]) is var (h1, _) ? Math.Abs(h1 - h0) : 99;
                    run = rise <= Step ? run + 1 : 0;
                    (best, steep) = (Math.Max(best, run), rise < 99 ? Math.Max(steep, rise) : steep);
                }
                bool drives = best >= Math.Min(Stretch, kerb.Count / 2f);
                ok &= drives;
                GD.Print($"[terminalground] {(drives ? "ok  " : "FAIL")} {p.Key} kerb of {kerb.Count} m: {best:F0} m of it in one go, steepest metre {steep:F2}{(steep <= Step ? "" : "; its steps: " + Steps())}");
                string Steps() => string.Join(", ", Enumerable.Range(1, kerb.Count - 1).Where(i => kerb[i].DistanceTo(kerb[i - 1]) < 1.5f)
                    .Select(i => (At: kerb[i], A: Height(near, kerb[i - 1]), B: Height(near, kerb[i]))).Where(k => k is { A: not null, B: not null } && Math.Abs(k.A.Value.Y - k.B.Value.Y) > Step).Take(12)
                    .Select(k => $"({k.At.X:F0},{k.At.Y:F0}) {k.A!.Value.Y:F1} (road {k.A.Value.Road:F1}) to {k.B!.Value.Y:F1} (road {k.B.Value.Road:F1}), most {p.Street?.Most(k.At):F1}"));
                foreach (var d in plan!.Doors.Where(d => d.Kind == DoorKind.Entrance))
                {
                    var q = d.At + d.Out * (TerminalApron.Flat + TerminalApron.Flange);
                    var w = stand * new Vector3(q.X, 0, q.Y);
                    var (way, high) = Walk(near, new Vector2(w.X, w.Z), plan.Levels[d.Level].Y, kerb, [p.Outline]);
                    bool walks = way != null;
                    ok &= walks;
                    GD.Print($"[terminalground] {(walks ? "ok  " : "FAIL")} {p.Key} street door at {d.At.X:F0},{d.At.Y:F0}: {(walks ? $"{way:F0} m on foot to the kerb, {high:F2} m off the floor at most" : "no way to the kerb without a step")}");
                }
            }
        }
        finally { TerminalGround.Clear(); }
        return ok;
    }

    /// <summary>The shortest way over the ground from a door to its kerb, a metre at a time and never over <see cref="Step"/>; null without one.</summary>
    private static (float? Length, float High) Walk(Dictionary<(int, int), List<(Vector3 At, float Road)>> near, Vector2 from, float floor, List<Vector2> kerb, List<Region> walls)
    {
        var done = new HashSet<(int, int)>();
        var open = new PriorityQueue<(int X, int Z, float Y, float High), float>();
        if (Height(near, from) is not var (start, _) || Math.Abs(start - floor) > Step) return (null, 0);
        open.Enqueue((0, 0, start, Math.Abs(start - floor)), 0);
        while (open.TryDequeue(out var c, out float gone))
        {
            if (!done.Add((c.X, c.Z))) continue;
            var at = from + new Vector2(c.X, c.Z);
            if (kerb.Any(k => k.DistanceSquaredTo(at) < 1)) return (gone, c.High);
            if (gone > 80) return (null, 0);
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    var to = at + new Vector2(i, j);
                    if ((i, j) == (0, 0) || walls.Any(r => r.Contains(to)) || Height(near, to) is not var (y, _)) continue;
                    float step = i != 0 && j != 0 ? 1.4142f : 1;
                    if (Math.Abs(y - c.Y) <= Step * step) open.Enqueue((c.X + i, c.Z + j, y, Math.Max(c.High, Math.Abs(y - floor))), gone + step);
                }
        }
        return (null, 0);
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
