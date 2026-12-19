using System.Globalization;
using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.RangeSight;

/// <summary>What became of a lane of a row with a firing line: <c>open</c>, or why it cannot be shot; where its shooter (0 without a pad) and its target stand, for a check by other means.</summary>
public sealed record LaneFate(string Row, int Distance, int Lane, string Fate, bool HasPad, double Setback, double EyeE, double EyeN, double AimE, double AimN);

/// <summary>The sight pass over the rows standing round each other (<see cref="ShootingRanges.Around(ShootingRangeRecord)"/>).</summary>
public sealed class SitePass(RealGround ground, Dictionary<string, (ShootingRangeRecord Row, List<string> Around)> rows)
{
    /// <summary>The eyes a lane is looked down from, m over the pad's ground: prone on the mat (the 5 cm pad and 0.30 m); at a pistol table standing too.</summary>
    private static double[] Eyes(int distanceM) => RangeParts.HasMat(distanceM) ? [0.35] : [0.35, 1.55];

    private const double Margin = 0.20;            // a line clears the ground by this: the Earth's own leaves differ from the flat tiles by a decimetre or two (a lane at Gingins)
    private const double Side = 0.15;              // a line is three, this far apart, so a lane is never open by a hair's breadth
    private const double PadSide = 0.22;           // the canopy's overhang either side of the pad
    private const double PadRear = RangeLayout.PadBehind + 0.15, PadFront = RangeLayout.PadDepth - RangeLayout.PadBehind + 0.25;
    private const double LiftStep = 0.1;

    /// <summary>How far in front of the nominal line a pad may stand at most, m: the matcher takes a front up to 12 m (4 m up to 100 m) nearer than nominal, then half the pad.</summary>
    public static double MaxSetback(int distanceM) => distanceM >= 100 ? 15 : distanceM >= 45 ? 8 : 6;

    public Dictionary<string, ShootingRangeRecord> Current { get; } = rows.ToDictionary(r => r.Key, r => r.Value.Row with
    {
        FiringLift = 0, TargetLift = 0, Blocked = "", Setback = "", Omit = "", Bank = "", Flag = 0, ClearWalls = false, NoSteps = "",
    });

    public List<LaneFate> Fates { get; } = new();

    /// <summary>What stands on the real ground round a row, in its frame: triangles (x, y, z each corner) by cause.</summary>
    private sealed class Scene
    {
        public required PlanFrame Frame;
        public double X0, X1, Z1;
        public readonly List<(string What, double[] Tri)> Solids = new();
        public readonly List<(double X, double Z)[]> Plans = new();   // what a pad may not stand on
        public readonly List<double[]> Walls = new();                 // mapped walls: cleared where a lane needs it
    }

    private readonly Dictionary<string, Scene> _scenes = new();
    private readonly Dictionary<string, HashSet<int>> _closed = rows.ToDictionary(r => r.Key, _ => new HashSet<int>());
    private readonly Dictionary<(string Row, int Lane), string> _why = new();
    private readonly Dictionary<(string Row, int Lane), string> _partly = new();   // open lanes whose card's edge is hidden, and by what
    private readonly Dictionary<string, (PlanFrame Frame, RangeMesh Targets, RangeMesh Firing)> _longer = new();

    private sealed record Ray(string Row, int Lane, PlanFrame Frame, double X0, double Y0, double Z0, double X1, double Y1, double Z1, bool Whole = false);

    private RangeLayout Layout(string id) => RangeLayout.Of(Current[id], rows[id].Around.Select(a => Current[a]).ToList());

    private static string Lv(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    public void Run()
    {
        var resolved = rows.Values.Select(r => r.Row).Where(r => r.FiringA != null).OrderByDescending(r => r.DistanceM).ThenBy(r => r.Id, StringComparer.Ordinal).Select(r => r.Id).ToList();
        var unresolved = rows.Keys.Where(id => rows[id].Row.FiringA == null).Order(StringComparer.Ordinal).ToList();
        foreach (var id in resolved) Pads(id);
        var pads = Current.ToDictionary();
        // a lane closed at the end frees its ground for a shorter range, whose lanes then need looking down: again until nothing more closes
        for (int round = 0; ; round++)
        {
            if (round > 40) throw new InvalidOperationException($"the site of {rows.Keys.First()} does not settle");
            foreach (var (id, r) in pads) Current[id] = r with { Blocked = string.Join(',', _closed[id].Order()) };
            _longer.Clear();
            var rays = new List<Ray>();
            foreach (var id in resolved) Look(id, rays);
            foreach (var id in unresolved) Yield(id, rays);
            foreach (var id in resolved.Concat(unresolved)) Banks(id, rays);
            foreach (var id in resolved) Flag(id);
            if (!Verify(resolved)) break;
        }
        foreach (var id in resolved) Judge(id);
        // closed is what has a pad and no view: a lane that lost its pad too is not listed
        foreach (var id in resolved)
        {
            var l = Layout(id);
            Current[id] = Current[id] with { Blocked = string.Join(',', _closed[id].Where(n => l.Lanes[n - 1].Firing != null).Order()) };
        }
    }

    // ---- what stands there ----------------------------------------------------------------------------------------------------------------------

    private Scene Of(string id, RangeLayout l)
    {
        if (_scenes.TryGetValue(id, out var a)) return a;
        var frame = new PlanFrame(l);
        var line = l.FiringLine!.Value;
        double zf = Math.Max(line.A.Z, line.B.Z);
        double x0 = Math.Min(l.Lanes[0].Target.X - l.PitchM, Math.Min(line.A.X, line.B.X) - 6), x1 = Math.Max(l.Lanes[^1].Target.X + l.PitchM, Math.Max(line.A.X, line.B.X) + 6);
        a = new Scene { Frame = frame, X0 = x0, X1 = x1, Z1 = zf };
        var box = new[] { frame.At(x0, -2), frame.At(x1, -2), frame.At(x0, zf + 6), frame.At(x1, zf + 6) };
        var (e0, e1, n0, n1) = (box.Min(p => p.E), box.Max(p => p.E), box.Min(p => p.N), box.Max(p => p.N));
        bool Away((double X, double Z)[] q) => q.All(v => v.X < x0) || q.All(v => v.X > x1) || q.All(v => v.Z < -2) || q.All(v => v.Z > zf + 6);
        var built = new List<(double X, double S)[]>();
        foreach (var t in ground.Houses(e0, n0, e1, n1))
            for (int i = 0; i < t.Length; i += 9)
            {
                var p = new (double X, double Z)[3];
                for (int k = 0; k < 3; k++) p[k] = frame.From(t[i + k * 3], t[i + k * 3 + 1]);
                if (Away(p)) continue;
                a.Solids.Add(("a house", [p[0].X, t[i + 2], p[0].Z, p[1].X, t[i + 5], p[1].Z, p[2].X, t[i + 8], p[2].Z]));
                double area = (p[1].X - p[0].X) * (p[2].Z - p[0].Z) - (p[1].Z - p[0].Z) * (p[2].X - p[0].X);
                if (Math.Abs(area) < 0.02) continue;   // a wall from above
                built.Add(p);
                // an eave over the canopy takes no ground
                double low = Math.Min(t[i + 2], Math.Min(t[i + 5], t[i + 8]));
                if (ground.Height((t[i] + t[i + 3] + t[i + 6]) / 3, (t[i + 1] + t[i + 4] + t[i + 7]) / 3) is { } g && low < g + 3.2) a.Plans.Add(p);
            }
        foreach (var ring in ground.Footprints(e0, n0, e1, n1))
        {
            var p = ring.Select(v => frame.From(v.E, v.N)).ToArray();
            if (Away(p)) continue;
            a.Plans.Add(p);
            // a footprint the buildings' file has no solid for: four metres over its ground, so it blocks like a shed
            double cx = p.Average(v => v.X), cz = p.Average(v => v.Z);
            if (built.Any(b => LanePlanner.Overlaps(b, cx - 0.5, cz - 0.5, cx + 0.5, cz + 0.5))) continue;
            double top = ring.Max(v => ground.Height(v.E, v.N) ?? v.H) + 4, foot = ring.Min(v => ground.Height(v.E, v.N) ?? v.H) - 1;
            for (int i = 0; i < p.Length; i++) a.Solids.AddRange(Upright("a house (footprint only)", p[i], foot, top, p[(i + 1) % p.Length], foot, top));
        }
        foreach (var u in ground.Upright(e0, n0, e1, n1))
        {
            var p = frame.From(u.E0, u.N0); var q = frame.From(u.E1, u.N1);
            if (Away([p, q])) continue;
            var tris = Upright(u.What, p, u.Low0, u.Top0, q, u.Low1, u.Top1);
            if (u.What == "a wall") a.Walls.AddRange(tris.Select(t => t.Tri)); else a.Solids.AddRange(tris);
        }
        return _scenes[id] = a;
    }

    private static (string What, double[] Tri)[] Upright(string what, (double X, double Z) p, double low0, double top0, (double X, double Z) q, double low1, double top1) =>
    [
        (what, [p.X, low0, p.Z, q.X, low1, q.Z, q.X, top1, q.Z]),
        (what, [p.X, low0, p.Z, q.X, top1, q.Z, p.X, top0, p.Z]),
    ];

    private Func<double, double, double> GroundOf(RangeLayout l, PlanFrame f) => (x, z) =>
    {
        var (e, n) = f.At(x, z);
        return ground.Height(e, n) ?? l.TableGround(x, z) + l.Row.TargetA.H;
    };

    // ---- the pads -----------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The setbacks: every lane's pad in front of the real front of the house, as near to it as it fits with nothing of the house ahead; next-door lanes within a metre stand in one line.</summary>
    private void Pads(string id)
    {
        var l = RangeLayout.Of(Current[id], []);
        var a = Of(id, l);
        var g = GroundOf(l, a.Frame);
        double half = l.PadWidthM / 2 + PadSide, max = MaxSetback(l.Row.DistanceM);
        var houses = a.Solids.Where(s => s.What.StartsWith("a house")).Select(s => s.Tri).ToList();
        var back = new double?[l.Lanes.Count];
        double Line(int i) => l.Lanes[i].Firing!.Value.Z + RangeLayout.SetbackM;
        List<(double X, double S)[]> Seen(int i) => a.Plans.Select(p => p.Select(v => (v.X, Line(i) - v.Z)).ToArray()).ToList();
        bool Clear(int i, double s)
        {
            var lane = l.Lanes[i];
            double x = lane.Firing!.Value.X, z = Line(i) - s, eye = g(x, z), aim = g(lane.Target.X, 0) + lane.FaceHeight;
            return new[] { 0, ShootingRangeFormat.MaxLiftM }.Any(lift => Eyes(l.Row.DistanceM).All(h => !Hits(houses, x, eye + h + lift, z, lane.Target.X, aim, 0.1)));
        }
        for (int i = 0; i < back.Length; i++)
            if (l.Lanes[i].Firing is { } f)
            {
                int lane = i;
                back[i] = LanePlanner.Setback(f.X - half, f.X + half, Seen(i), RangeLayout.SetbackM, max, PadRear, PadFront, s => Clear(lane, s));
            }
        for (int i = 0; i < back.Length;)
        {
            int j = i + 1;
            if (back[i] is not { } low) { i = j; continue; }
            double high = low;
            while (j < back.Length && back[j] is { } v && Math.Max(high, v) - Math.Min(low, v) <= 1.0) { low = Math.Min(low, v); high = Math.Max(high, v); j++; }
            for (int k = i; k < j; k++)
            {
                double fx = l.Lanes[k].Firing!.Value.X;
                if (LanePlanner.Setback(fx - half, fx + half, Seen(k), high, high, PadRear, PadFront) != null && (Clear(k, high) || !Clear(k, back[k]!.Value))) back[k] = high;
            }
            i = j;
        }
        // a lane with no firing point of its own writes the first one's number, so a straight front is one value; one whose pad fits nowhere writes none
        string first = back.FirstOrDefault(b => b != null) is { } some ? Lv(some) : Lv(RangeLayout.SetbackM);
        var text = back.Select((b, i) => l.Lanes[i].Firing == null ? first : b is { } v ? Lv(v) : "").ToList();
        Current[id] = Current[id] with { Setback = text.Distinct().Count() == 1 && text[0].Length > 0 ? text[0] : text.Count == 1 ? "," : string.Join(',', text) };
    }

    // ---- the lines of sight --------------------------------------------------------------------------------------------------------------------------

    /// <summary>One row, after every longer one: its lifts, the targets that make way for the longer ranges' lines, the lanes the ground, the houses and the longer ranges' parts block; its own open lines are added.</summary>
    private void Look(string id, List<Ray> rays)
    {
        var l = Layout(id);
        var a = Of(id, l);
        var g = GroundOf(l, a.Frame);
        Lift(id, l, a, g);
        Yield(id, rays);
        l = Layout(id);
        var solids = new List<(string What, double[] Tri)>(a.Solids);
        foreach (var o in rows[id].Around)
            if (o != id && _longer.TryGetValue(o, out var p))
            {
                solids.AddRange(Into(p.Frame, "a longer range's targets", p.Targets, a));
                solids.AddRange(Into(p.Frame, "a longer range's firing end", p.Firing, a));
            }
        bool walls = false;
        foreach (var lane in l.Lanes)
        {
            if (lane.Firing is not { } f || !lane.Shootable) continue;
            if (Blocked(l, lane, a, g, solids) is { } why) { Close(id, lane.Number, why); continue; }
            foreach (var r in Sights(l, lane, a, g))
            {
                rays.Add(r with { Row = id, Lane = lane.Number });
                walls |= Hits(a.Walls, r.X0, r.Y0, r.Z0, r.X1, r.Y1, r.Z1);
            }
            // the card's edge too, where it is seen: the banks and the mapped walls make way for it, a shorter range's target does not
            foreach (var r in Sights(l, lane, a, g, whole: true))
                if (Blocked(r, g, solids) == null)
                {
                    rays.Add(r with { Row = id, Lane = lane.Number });
                    walls |= Hits(a.Walls, r.X0, r.Y0, r.Z0, r.X1, r.Y1, r.Z1);
                }
            // or across the mat itself
            walls |= a.Walls.Any(w => LanePlanner.Span((w[0], w[2]), (w[3], w[5]), f.X - l.PadWidthM / 2, f.Z - PadFront, f.X + l.PadWidthM / 2, f.Z + PadRear) is var (t0, t1) && t1 > t0);
        }
        if (walls) Current[id] = Current[id] with { ClearWalls = true };
        l = Layout(id);
        var blind = RangeParts.Firing(l, g).Steps.Where(s => a.Plans.Any(p => LanePlanner.Overlaps(p, s.Centre.X - s.Size.X / 2, s.Centre.Z - s.Size.Z / 2, s.Centre.X + s.Size.X / 2, s.Centre.Z + s.Size.Z / 2)));
        Current[id] = Current[id] with { NoSteps = string.Join(',', blind.Select(s => s.End).Distinct().Order()) };
        l = Layout(id);
        _longer[id] = (a.Frame, RangeParts.Targets(l, g, bank: false).Mesh, RangeParts.Firing(l, g).Mesh);
    }

    private void Close(string id, int lane, string why)
    {
        _closed[id].Add(lane);
        _why.TryAdd((id, lane), why);
        Current[id] = Current[id] with { Blocked = string.Join(',', _closed[id].Order()) };
    }

    /// <summary>The points of a card looked at: its centre, and the bottom, the top and both sides <paramref name="reach"/> from it.</summary>
    private static (double X, double Y)[] Aims(double reach) => [(0, 0), (0, -reach), (0, reach), (-reach, 0), (reach, 0)];

    /// <summary>One line from a lane's prone eye to a point of its card: what the ground asks of the lifts along it, and the solids near enough to meet it.</summary>
    private sealed record Line(double EyeX, double Eye, double EyeZ, double AimX, double Aim, List<(double T, double Need)> Ground, List<double[]> Near)
    {
        public bool Clear(double firing, double target) =>
            Ground.All(c => firing * (1 - c.T) + target * c.T >= c.Need - 1e-9) && !Hits(Near, EyeX, Eye + firing, EyeZ, AimX, Aim + target, 0.1);
    }

    /// <summary>
    /// The smallest pair of lifts (0..1.5 m) that opens the most lanes (the whole black seen), and among those the one that shows the whole card, ring 1 and its edge, at the most of them.
    /// </summary>
    private void Lift(string id, RangeLayout l, Scene a, Func<double, double, double> g)
    {
        var lanes = new List<(double? Held, List<Line> Black, List<Line> Card)>();
        foreach (var lane in l.Lanes)
        {
            if (lane.Firing is not { } f || !lane.Shootable) continue;
            double eye = g(f.X, f.Z) + 0.35, aim = g(lane.Target.X, 0) + lane.FaceHeight, wide = l.Face.CardHalf + Side + 0.05;
            double x0 = Math.Min(f.X, lane.Target.X) - wide, x1 = Math.Max(f.X, lane.Target.X) + wide, z1 = f.Z, low = Math.Min(eye, aim - l.Face.CardHalf);
            var near = a.Solids.Select(s => s.Tri).Where(t => Math.Min(t[0], Math.Min(t[3], t[6])) <= x1 && Math.Max(t[0], Math.Max(t[3], t[6])) >= x0
                && Math.Min(t[2], Math.Min(t[5], t[8])) <= z1 && Math.Max(t[2], Math.Max(t[5], t[8])) >= 0 && Math.Max(t[1], Math.Max(t[4], t[7])) >= low).ToList();
            Line To((double X, double Y) p)
            {
                double tx = lane.Target.X + p.X, ty = aim + p.Y, len = Math.Sqrt((tx - f.X) * (tx - f.X) + f.Z * f.Z);
                var need = new List<(double, double)>();
                for (double d = 1; d < len - 0.5; d += 1)
                {
                    double t = d / len, over = g(f.X + (tx - f.X) * t, f.Z * (1 - t)) + Margin - (eye + (ty - eye) * t);
                    if (over > 0) need.Add((t, over));
                }
                return new Line(f.X, eye, f.Z, tx, ty, need, near);
            }
            lanes.Add((lane.Shared ? lane.PadLift : null, Aims(l.Face.BlackRadius).Select(To).ToList(), Aims(l.Face.CardHalf).Skip(1).Select(To).ToList()));
        }
        (int Open, int Whole) Count(double lf, double lt)
        {
            int open = 0, whole = 0;
            foreach (var (held, black, card) in lanes)
            {
                if (!black.All(s => s.Clear(held ?? lf, lt))) continue;
                open++;
                if (card.All(s => s.Clear(held ?? lf, lt))) whole++;
            }
            return (open, whole);
        }
        var most = Count(0, 0);
        int steps = (int)Math.Round(ShootingRangeFormat.MaxLiftM / LiftStep);
        (double F, double T) pick = (0, 0);
        // the smallest sum first, then the most even, then the lower platform: the first to show more than any before it wins
        if (most != (lanes.Count, lanes.Count))
            foreach (var (i, j) in Enumerable.Range(0, steps + 1).SelectMany(i => Enumerable.Range(0, steps + 1).Select(j => (i, j))).OrderBy(p => p.i + p.j).ThenBy(p => Math.Abs(p.i - p.j)).ThenBy(p => p.i))
            {
                var c = Count(i * LiftStep, j * LiftStep);
                if (c.CompareTo(most) <= 0) continue;
                (most, pick) = (c, (i * LiftStep, j * LiftStep));
                if (c == (lanes.Count, lanes.Count)) break;
            }
        Current[id] = Current[id] with { FiringLift = Math.Round(pick.F, 2), TargetLift = Math.Round(pick.T, 2) };
    }

    /// <summary>The lines from a lane's eyes to five points of its target (<see cref="Aims"/>): of the black, which all must be clear, or of the whole card.</summary>
    private static IEnumerable<Ray> Sights(RangeLayout l, RangeLane lane, Scene a, Func<double, double, double> g, bool whole = false)
    {
        var f = lane.Firing!.Value;
        double y = g(f.X, f.Z) + lane.PadLift, aim = g(lane.Target.X, 0) + l.TargetLiftM + lane.FaceHeight;
        foreach (double h in Eyes(l.Row.DistanceM))
            foreach (var (x, up) in Aims(whole ? l.Face.CardHalf : l.Face.BlackRadius))
                yield return new Ray("", 0, a.Frame, f.X, y + h, f.Z, lane.Target.X + x, aim + up, 0.1, whole);
    }

    private static string? Blocked(RangeLayout l, RangeLane lane, Scene a, Func<double, double, double> g, List<(string What, double[] Tri)> solids)
    {
        foreach (var r in Sights(l, lane, a, g))
            if (Blocked(r, g, solids) is { } why) return why;
        return null;
    }

    private static string? Blocked(Ray r, Func<double, double, double> g, List<(string What, double[] Tri)> solids)
    {
        double len = Math.Sqrt((r.X1 - r.X0) * (r.X1 - r.X0) + (r.Z1 - r.Z0) * (r.Z1 - r.Z0));
        for (double d = 1; d < len - 0.3; d += 1)
        {
            double t = d / len;
            if (g(r.X0 + (r.X1 - r.X0) * t, r.Z0 + (r.Z1 - r.Z0) * t) + Margin - 1e-6 > r.Y0 + (r.Y1 - r.Y0) * t) return "the ground";
        }
        foreach (var (what, tri) in solids)
            if (Hits(tri, r.X0, r.Y0, r.Z0, r.X1, r.Y1, r.Z1)) return what;
        return null;
    }

    private static bool Hits(List<double[]> tris, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        foreach (var t in tris)
            if (Hits(t, x0, y0, z0, x1, y1, z1)) return true;
        return false;
    }

    /// <summary>Whether a line of sight, or one of the two a hand's breadth beside it, meets a triangle.</summary>
    private static bool Hits(double[] t, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        if (Math.Min(t[0], Math.Min(t[3], t[6])) > Math.Max(x0, x1) + Side || Math.Max(t[0], Math.Max(t[3], t[6])) < Math.Min(x0, x1) - Side
            || Math.Min(t[2], Math.Min(t[5], t[8])) > Math.Max(z0, z1) || Math.Max(t[2], Math.Max(t[5], t[8])) < Math.Min(z0, z1)
            || Math.Min(t[1], Math.Min(t[4], t[7])) > Math.Max(y0, y1) || Math.Max(t[1], Math.Max(t[4], t[7])) < Math.Min(y0, y1)) return false;
        return Meets(t, x0, y0, z0, x1, y1, z1) || Meets(t, x0 - Side, y0, z0, x1 - Side, y1, z1) || Meets(t, x0 + Side, y0, z0, x1 + Side, y1, z1);
    }

    private static bool Meets(double[] t, double ox, double oy, double oz, double tx, double ty, double tz)
    {
        double dx = tx - ox, dy = ty - oy, dz = tz - oz;
        double ax = t[3] - t[0], ay = t[4] - t[1], az = t[5] - t[2], bx = t[6] - t[0], by = t[7] - t[1], bz = t[8] - t[2];
        double px = dy * bz - dz * by, py = dz * bx - dx * bz, pz = dx * by - dy * bx, det = ax * px + ay * py + az * pz;
        if (Math.Abs(det) < 1e-12) return false;
        double sx = ox - t[0], sy = oy - t[1], sz = oz - t[2], u = (sx * px + sy * py + sz * pz) / det;
        if (u < 0 || u > 1) return false;
        double qx = sy * az - sz * ay, qy = sz * ax - sx * az, qz = sx * ay - sy * ax, v = (dx * qx + dy * qy + dz * qz) / det;
        if (v < 0 || u + v > 1) return false;
        double w = (bx * qx + by * qy + bz * qz) / det;
        return w is > 0 and < 1;
    }

    /// <summary>A range's parts as triangles in another row's frame, those over its ground.</summary>
    private static IEnumerable<(string What, double[] Tri)> Into(PlanFrame from, string what, RangeMesh mesh, Scene a)
    {
        var at = mesh.Points.Select(p => { var (e, n) = from.At(p.X, p.Z); var (x, z) = a.Frame.From(e, n); return (X: x, Y: (double)p.Y, Z: z); }).ToArray();
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            var (p, q, r) = (at[mesh.Indices[i]], at[mesh.Indices[i + 1]], at[mesh.Indices[i + 2]]);
            if (Math.Min(p.X, Math.Min(q.X, r.X)) > a.X1 || Math.Max(p.X, Math.Max(q.X, r.X)) < a.X0 || Math.Min(p.Z, Math.Min(q.Z, r.Z)) > a.Z1 || Math.Max(p.Z, Math.Max(q.Z, r.Z)) < 0) continue;
            yield return (what, [p.X, p.Y, p.Z, q.X, q.Y, q.Z, r.X, r.Y, r.Z]);
        }
    }

    // ---- making way -----------------------------------------------------------------------------------------------------------------------------------------

    private static LanePlanner.Sight In(PlanFrame f, Ray r)
    {
        (double X, double Z) To(double x, double z) { var (e, n) = r.Frame.At(x, z); return f.From(e, n); }
        var a = To(r.X0, r.Z0); var b = To(r.X1, r.Z1);
        return new LanePlanner.Sight(a.X, r.Y0, a.Z, b.X, r.Y1, b.Z);
    }

    /// <summary>
    /// The targets whose frames stand in a line of sight of a longer range are left out. A range never loses its last one for this: that lane stays and the longer range's lanes it blocks close
    /// instead, as long as that range keeps another.
    /// </summary>
    private void Yield(string id, List<Ray> rays)
    {
        var l = Layout(id);
        var f = new PlanFrame(l);
        var g = GroundOf(l, f);
        // the frame with its number; under raised frames the low wall, as wide as the lane
        double half = RangeParts.FrameHalf(l.Type) + Side + 0.1, top = RangeParts.FrameTop(l) + Margin, wide = Math.Max(half, l.PitchM / 2 + Side), foot = l.TargetLiftM > 0.02 ? l.TargetLiftM + Margin : 0;
        var taken = new SortedDictionary<int, HashSet<(string Row, int Lane)>>();
        foreach (var r in rays)
        {
            if (r.Row == id || r.Whole) continue;
            var s = In(f, r);
            foreach (var lane in l.Lanes)
            {
                bool Under(double w, double height)
                {
                    var (t0, t1) = LanePlanner.Span((s.X0, s.Z0), (s.X1, s.Z1), lane.Target.X - w, -0.6, lane.Target.X + w, 0.4);
                    return t1 > t0 && Math.Min(s.Y0 + (s.Y1 - s.Y0) * t0, s.Y0 + (s.Y1 - s.Y0) * t1) - g(lane.Target.X, 0) < height;
                }
                if (!Under(half, top) && !Under(wide, foot)) continue;
                if (!taken.TryGetValue(lane.Number, out var by)) taken[lane.Number] = by = new();
                by.Add((r.Row, r.Lane));
            }
        }
        if (taken.Count == 0) return;
        var omit = taken.Keys.ToHashSet();
        var playable = l.Lanes.Where(x => x.Firing != null && x.Shootable).Select(x => x.Number).ToList();
        if (playable.Count > 0 && playable.All(omit.Contains))
            foreach (int keep in playable.OrderBy(n => taken[n].Count).ThenBy(n => n))
            {
                // the longer range must keep a lane of its own
                if (taken[keep].GroupBy(t => t.Row).Any(t => rays.Where(r => r.Row == t.Key).Select(r => r.Lane).Distinct().Count() <= t.Count())) continue;
                omit.Remove(keep);
                foreach (var (row, lane) in taken[keep])
                {
                    Close(row, lane, "the last target of a shorter range");
                    rays.RemoveAll(r => r.Row == row && r.Lane == lane);
                }
                break;
            }
        Current[id] = Current[id] with { Omit = string.Join(',', omit.Order()) };
    }

    private void Banks(string id, List<Ray> rays)
    {
        var l = Layout(id);
        if (l.BothSides) return;
        var f = new PlanFrame(l);
        var g = GroundOf(l, f);
        var xs = RangeParts.ButtBorders(l);
        var limits = LanePlanner.Bank(xs, xs.Select(x => g(x, 0)).ToList(), RangeParts.CrownTop(l), 12, RangeParts.HipReach, RangeParts.MinBank, rays.Where(r => r.Row != id).Select(r => In(f, r)));
        Current[id] = Current[id] with { Bank = string.Join(',', limits.Select(v => v is { } x ? Lv(x) : "")) };
    }

    private void Flag(string id)
    {
        var l = Layout(id);
        if (!l.Lanes.Any(x => x.Firing != null && !x.Shared)) return;
        var a = Of(id, l);
        foreach (int side in new[] { 1, 2 })
        {
            var (x, z) = RangeParts.FlagSpot(l, side);
            if (!l.FreeOfOthers(x, z) || a.Plans.Any(p => LanePlanner.Overlaps(p, x - 0.3, z - 0.3, x + 0.3, z + 0.3))) continue;
            Current[id] = Current[id] with { Flag = side };
            return;
        }
    }

    // ---- the last look ---------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Every open lane once more, past everything as the game will build it, its own range's parts too. True when one had to close: the site is then worked out again.</summary>
    private bool Verify(List<string> resolved)
    {
        _partly.Clear();
        var built = new Dictionary<string, (PlanFrame Frame, RangeMesh Targets, RangeMesh Firing)>();
        foreach (var id in rows.Keys)
        {
            var l = Layout(id);
            var f = new PlanFrame(l);
            var g = GroundOf(l, f);
            built[id] = (f, RangeParts.Targets(l, g).Mesh, RangeParts.Firing(l, g).Mesh);
        }
        var shut = new List<(string Id, int Lane, string Why)>();
        foreach (var id in resolved)
        {
            var l = Layout(id);
            var a = Of(id, l);
            var g = GroundOf(l, a.Frame);
            var solids = new List<(string, double[])>(a.Solids);
            foreach (var o in rows[id].Around.Append(id).Distinct())
            {
                var (f, targets, firing) = built[o];
                solids.AddRange(Into(f, o == id ? "its own targets" : "another range's targets or bank", targets, a));
                solids.AddRange(Into(f, o == id ? "its own firing end" : "another range's firing end", firing, a));
            }
            foreach (var lane in l.Lanes)
            {
                if (lane.Firing == null || !lane.Shootable) continue;
                if (Blocked(l, lane, a, g, solids) is { } why) { shut.Add((id, lane.Number, why)); continue; }
                if (Sights(l, lane, a, g, whole: true).Select(r => Blocked(r, g, solids)).FirstOrDefault(x => x != null) is { } edge) _partly[(id, lane.Number)] = edge;
            }
        }
        foreach (var (id, lane, why) in shut) Close(id, lane, why);
        return shut.Count > 0;
    }

    private void Judge(string id)
    {
        var l = Layout(id);
        var plain = RangeLayout.Of(Current[id] with { Omit = "" }, []);
        var line = RangeLayout.Of(Current[id] with { Omit = "", Setback = "" }, []);
        var a = Of(id, l);
        var g = GroundOf(l, a.Frame);
        // what the pass promises: nothing of a pad, a step or a post inside a house
        foreach (var (c, s) in RangeParts.Firing(l, g).Solids)
            if (a.Plans.Any(p => LanePlanner.Overlaps(p, c.X - s.X / 2, c.Z - s.Z / 2, c.X + s.X / 2, c.Z + s.Z / 2)))
            {
                Console.WriteLine(FormattableString.Invariant($"rangesight: {id} ({l.Row.DistanceM} m): a part of the firing end stands in a house at x {c.X:F1}, z {c.Z:F1}, {s.X:F1} x {s.Z:F1} m"));
                break;
            }
        foreach (var lane in l.Lanes)
        {
            int i = lane.Number - 1;
            string fate = !lane.HasTarget ? "its target would stand in a longer range's line of fire"
                : line.Lanes[i].Firing == null ? "opposite no part of the house"
                : plain.Lanes[i].Firing == null ? "no room for a pad in front of the house"
                : lane.Firing == null ? "its pad or line crosses a longer range's"
                : !lane.Shootable ? "blocked by " + _why[(id, lane.Number)] : _partly.TryGetValue((id, lane.Number), out var edge) ? "open, the card's edge hidden by " + edge : "open";
            var aim = a.Frame.At(lane.Target.X, 0);
            var eye = lane.Firing is { } p ? a.Frame.At(p.X, p.Z) : (E: 0, N: 0);
            Fates.Add(new LaneFate(id, l.Row.DistanceM, lane.Number, fate, lane.Firing != null,
                lane.Firing is { } at && line.Lanes[i].Firing is { } from ? from.Z + RangeLayout.SetbackM - at.Z : 0, eye.E, eye.N, aim.E, aim.N));
        }
    }
}
