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
/// <c>--sitesout DIR</c> writes each airport's network as the game has it there, levels, kerbs and decks filled in: what a test needs to plan the same terminals.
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
    private readonly record struct Point(Vector2 At, float Y, float Read, float Graded, float Blended, bool Floored, string By = "");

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
            ? $"\n[terminalground]        {q.Count} points at ({o.At.X:F0},{o.At.Y:F0}): {o.Y:F2} m; read {o.Read:F2}, paving {o.Graded:+0.00;-0.00;0}, roads and sites {o.Blended:+0.00;-0.00;0}{(o.Floored ? "" : ", not known as under a floor")}{o.By}" : ""));
    }

    public static bool Requested => CmdArgs.Value("--terminalgroundcheck") != null;

    public static int Run()
    {
        bool ok = true;
        foreach (string dir in CmdArgs.Value("--terminalgroundcheck")!.Split(','))
            foreach (var site in AirportSites.Read(dir))
            {
                if (CmdArgs.Value("--sitesout") is { } to) File.WriteAllText(Path.Combine(to, $"airport_settled_{site.Code}.json"), site.ToJson());
                ok &= Check(dir, site);
            }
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
                var (over, under, hung) = (new List<Point>(), new List<Point>(), 0);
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
                            float off = (float)y - wanted, slab = apron.HeightAt(frame.In(at));
                            // (under a slab the ground is kept down on purpose; anywhere else the wall has to reach it)
                            if (off < 0 && slab > 0.02f) off = 0;
                            else if (y < Math.Min(slab, 0) - TerminalApron.Footing) hung++;
                            if (Math.Abs(off) > Step) (off > 0 ? over : under).Add(new(at, Math.Abs(off), dressed[i + 1] - walked[i + 1] + off, laid[i + 1] - dressed[i + 1], walked[i + 1] - laid[i + 1], true, By(p, at, wanted)));
                        }
                        var cell = ((int)MathF.Floor(at.X / 2), (int)MathF.Floor(at.Y / 2));
                        if (!near.TryGetValue(cell, out var there)) near[cell] = there = [];
                        there.Add((new Vector3(at.X, (float)y, at.Y), walked[i + 1] - laid[i + 1]));
                    }
                }
                bool dry = inside > 0 && top < Through && hung == 0;
                ok &= dry;
                GD.Print($"[terminalground] {(dry ? "ok  " : "FAIL")} {p.Key} ({Middle(p)}): {inside} points under it, the highest {top:F2} m over the floor{Patches(through)}{(hung > 0 ? $"; its walls end over the ground at {hung} points" : "")}");
                GD.Print($"[terminalground]      {p.Key} at the walls' foot, over what is laid there: {over.Count} points{Patches(over)}");
                GD.Print($"[terminalground]      {p.Key} at the walls' foot, under it: {under.Count} points{Patches(under)}");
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
                foreach (var d in plan!.Doors.Where(d => d.Upper)) ok &= Deck(site, p, plan, d);
                if (p.Input.Upper.Count > 0)
                {
                    GD.Print(FormattableString.Invariant($"[terminalground] {p.Key} has a street on a deck, {p.Input.Upper.Min(r => r.Y):F2} to {p.Input.Upper.Max(r => r.Y):F2} m over its floor, and {plan.Doors.Count(d => d.Upper)} doors to it from the floor at {string.Join(" or ", plan.Levels.Select(l => l.Y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))}: {string.Join("; ", plan.Notes)}"));
                    // as the plan gets it, for a test of its own (tests/fixtures/airports)
                    if (UnitSport.Core.CmdArgs.Value("--terminaldecks", notFlag: true) is { } into)
                    {
                        string N(IEnumerable<Vector2> ring) => "[" + string.Join(",", ring.Select(q => FormattableString.Invariant($"[{q.X:F2},{q.Y:F2}]"))) + "]";
                        System.IO.Directory.CreateDirectory(into);
                        System.IO.File.WriteAllText(System.IO.Path.Combine(into, $"deck_{p.Key.Replace('/', '_')}.json"), "{\"street\":[" + string.Join(",", p.Input.Upper.Select(r => FormattableString.Invariant($"[{r.At.X:F2},{r.At.Y:F2},{r.Y:F2}]")))
                            + "],\n\"decks\":[" + string.Join(",\n", p.Input.UpperDecks.Select(r => "{\"outer\":" + N(r.Outer) + ",\"holes\":[" + string.Join(",", r.Holes.Select(h => N(h))) + "]}"))
                            + "],\n\"wall\":[" + string.Join(",", p.Input.UpperWall.Select(r => FormattableString.Invariant($"[{r.At.X:F2},{r.At.Y:F2},{r.Y:F2}]")))
                            + "],\n\"streets\":[" + string.Join(",\n", site.Landside.Forecourts.Where(c => c.Decks.Count > 0).SelectMany(c => c.Upper).Select(l => FormattableString.Invariant($"{{\"half\":{l.Half:F2},\"line\":") + N(l.Line.Select(p.In)) + "}")) + "]}");
                    }
                }
                foreach (var d in plan!.Doors.Where(d => d.FromGround))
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

        // for --at: the points below are metres east and south of here
        static string Middle(TerminalPlace p) => Ellipsoid.Wgs84.ToGeodetic(p.Frame.Origin) is var g ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{g.LatDeg:F6},{g.LonDeg:F6}") : "";

        // what else has a say in the ground at a point outside a terminal's walls, and the height its own apron asks for
        string By(TerminalPlace p, Vector2 at, float wanted)
        {
            string by = $"; laid to {wanted:F2}";
            var place = p.Frame.ToEcef(at.X, 0, at.Y);
            foreach (var (o, _) in known)
            {
                if (o == p) continue;
                var (x, y, z) = o.Frame.ToLocal(place);
                var there = new Vector2((float)x, (float)z);
                if (o.Outline.Contains(there)) by += $", inside {o.Key}, floor {-y:F2}";
                else if (o.Outline.EdgeDistance(there) is var d && d < TerminalApron.Blend) by += $", {d:F1} m from {o.Key}, floor {-y:F2}";
            }
            var (sx, _, sz) = site.Frame().ToLocal(place);
            foreach (var l in site.Landside.Lanes)
                if (l.Near(new(sx, -sz)) is var (far, up, _) && far < l.Half + 20) { by += $", {far:F1} m from a lane"; break; }
            return by;
        }
    }

    /// <summary>A door to the street on the deck (#3177): the deck lies before it over its whole width, without a step over the sill or a parapet, as far as the street.</summary>
    private static bool Deck(AirportSite site, TerminalPlace p, TerminalPlan plan, TerminalDoor d)
    {
        var stand = TerminalPlace.Stand(plan);
        SitePoint On(Vector2 q)
        {
            var w = stand * new Vector3(q.X, 0, q.Y);
            var (x, _, z) = site.Frame().ToLocal(p.Frame.ToEcef(w.X, 0, w.Z));
            return new(x, -z);
        }
        var shapes = site.Landside.Forecourts.Where(c => c.Decks.Count > 0).Select(c => (Court: c, Shape: Landside.ForecourtLeaves.ShapeOf(site, c))).ToList();
        float floor = plan.Levels[d.Level].Y, was = floor, most = 0, sill = float.NaN;
        string wrong = "";
        // the nearest place of the street it was made for; its landing and ramp lie on the deck on the way
        var line = p.Input.Upper.Select(r => plan.Frame.In(r.At)).ToList();
        var to = Enumerable.Range(1, line.Count - 1).Select(i => Geometry2D.GetClosestPointToSegment(d.At, line[i - 1], line[i])).Where(q => (q - d.At).Dot(d.Out) > 0.7f * q.DistanceTo(d.At)).MinBy(q => q.DistanceSquaredTo(d.At));
        var way = (to - d.At).Normalized();
        double far = 0;
        float Off(double gone) => 0.3f + (float)gone * way.Dot(d.Out);
        for (; far < 60 && wrong.Length == 0; far += 0.5)
        {
            bool street = false;
            foreach (float side in new[] { 0, -d.Width / 2, d.Width / 2 })
            {
                // (its width along the wall: across an oblique way, a corner of it was inside the building)
                var at = On(d.At + d.Out * 0.3f + way * (float)far + d.Out.Orthogonal() * side);
                if (shapes.FirstOrDefault(s => s.Shape.OnDeck(at)) is not { Shape: { } shape } on) { wrong = FormattableString.Invariant($"no deck {far + 0.3:F1} m before it"); break; }
                if (shape.Parapets.Any(r => new SitePoint(r.At.X, -r.At.Y).DistanceTo(at) < 0.5)) { wrong = FormattableString.Invariant($"a parapet {far + 0.3:F1} m before it"); break; }
                float y = (float)(shape.High(at) + Landside.ForecourtShape.Over - (p.Floor - site.Origin.H));
                if (side != 0) continue;
                if (far == 0) sill = y - floor;
                y = Math.Max(y, floor - Math.Max(0, Off(far) - TerminalDoor.Landing) * TerminalDoor.Grade);
                most = Math.Max(most, Math.Abs(y - was));
                was = y;
                street = on.Court.Upper.Any(s => s.Near(at) is var n && n.Far < s.Half);
            }
            if (street) break;
        }
        if (wrong.Length == 0 && Math.Abs(sill + d.Rise) > 0.1f) wrong = FormattableString.Invariant($"the plan has it {-d.Rise:F2} m to the sill");
        if (wrong.Length == 0 && most > 0.06f) wrong = "a step";
        // the ramp goes straight out, whichever way the street is
        for (float s = 0.3f; wrong.Length == 0 && d.Rise > 0.02f && s < TerminalDoor.Landing + d.Rise / TerminalDoor.Grade; s += 0.5f)
            foreach (float side in new[] { 0, -d.Width / 2, d.Width / 2 })
                if (On(d.At + d.Out * s + d.Out.Orthogonal() * side) is var at && !shapes.Any(c => c.Shape.OnDeck(at))) wrong = FormattableString.Invariant($"no deck under its ramp {s:F1} m out");
        if (wrong.Length == 0 && d.Rise > 0.02f && TerminalDoor.Landing + d.Rise / TerminalDoor.Grade > Off(far)) wrong = "its ramp ends in the street";
        GD.Print(FormattableString.Invariant($"[terminalground] {(wrong.Length == 0 ? "ok  " : "FAIL")} {p.Key} door to the upper street at {d.At.X:F0},{d.At.Y:F0} on level {d.Level}: the deck {sill:F2} m to the sill, {far:F0} m to the street, the steepest half metre {most:F2} m{(wrong.Length == 0 ? "" : ": " + wrong)}"));
        return wrong.Length == 0;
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
