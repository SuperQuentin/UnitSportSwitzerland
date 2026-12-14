using Godot;

namespace UnitSport.Terrain.Rail;

/// <summary>Which way a turnout's diverging route leaves, seen by a train running from the toe to the frog.</summary>
public enum SwitchHand : byte { Left, Right }

/// <summary>
/// A built switch (#2087): its fixed parts (stock, closure, wing and check rails, the frog, the point machine) as one parts
/// list, and its blades apart, each a rigid piece turned about its heel (<see cref="RailSwitchBlades"/>), so throwing the
/// switch never rebuilds a mesh (<c>general/no-mesh-rebuild-per-frame</c>).
/// </summary>
public sealed class SwitchModel
{
    public readonly RailParts Fixed = new();
    public readonly List<Blade> Blades = new();
    /// <summary>The track centrelines through it (the viewer's bed, and where the tile's ballast must run).</summary>
    public readonly List<List<Vector3>> Centres = new();
    public float Gauge;

    /// <summary>
    /// One blade: its parts in its own frame, origin at its heel (the pivot); <see cref="Pair"/> the blades thrown
    /// together; <see cref="Swing"/> the yaw (radians) that opens it from where it is drawn; <see cref="ClosedWhenDiverging"/>
    /// whether it is drawn closed for the diverging route (the curved blade) or the straight one.
    /// </summary>
    public sealed record Blade(RailParts Parts, Vector3 Heel, float Swing, int Pair, bool ClosedWhenDiverging);
}

/// <summary>
/// The switches and crossings of the rail network (#2087, drawn from #2063's <c>RNOD</c>): a turnout either hand, a
/// diamond crossing, a double slip. Frame: the trunk runs along +z from the toe at the origin, track line at y 0 (rail
/// heads at <see cref="RailGeometry.RailTop"/>). Proportions after SBB turnouts: the diverging route a circle from the toe
/// (R 190-1200 m), the crossing nose where its far rail meets the straight near rail (√(2Rg) from the toe: 29 m at
/// R 300), blades of about R/20 opening 16 cm, wing and check rails a flangeway (4.5 cm) from the running rails.
/// Notes: <c>docs/notes/terrain/rail-furniture.md</c>.
/// </summary>
public static class RailSwitch
{
    /// <summary>How far an open blade's toe stands off its stock rail.</summary>
    public const float Opening = 0.16f;

    /// <summary>A blade's length for a turnout of radius <paramref name="radius"/>.</summary>
    public static float BladeLength(float radius) => Mathf.Clamp(radius * 0.05f, 6f, 20f);

    /// <summary>Metres from the toe to the frog's theoretical point: where the diverging far rail crosses the straight near rail.</summary>
    public static float FrogDistance(float radius, float gauge) => Mathf.Sqrt(2f * radius * gauge);

    private static Vector3 Up(float y) => new(0, y, 0);

    /// <summary>
    /// A turnout: radius <paramref name="radius"/> m, <paramref name="hand"/>, standard or metre gauge. The straight leg
    /// runs on to <paramref name="legPast"/> m past the frog, the diverging leg as far along the circle.
    /// </summary>
    /// <param name="trackRails">False in a tile (#2063): its tracks' rails run on through the node uncut, so only what they
    /// lack is drawn (wing and check rails, the frog's casting, the blades, the point machine).</param>
    public static SwitchModel Turnout(float radius, SwitchHand hand, bool metre = false, float legPast = 6f, bool trackRails = true)
    {
        float g = RailGeometry.Gauge(metre);
        float s = hand == SwitchHand.Left ? 1f : -1f;   // the side the diverging route goes (+x is a train's left running +z)
        float lb = BladeLength(radius);
        float zf = FrogDistance(radius, g);
        float zEnd = zf + legPast;
        float top = RailGeometry.RailTop;
        float hw = RailGeometry.HeadWidth;
        float apart = hw + RailGeometry.Flangeway;
        var m = new SwitchModel { Gauge = g };

        // s·x of a circle of radius rho round the diverging centre, at z
        float Arc(float rho, float z) => radius - Mathf.Sqrt(Mathf.Max(0f, rho * rho - z * z));
        float far = radius + g * 0.5f, near = radius - g * 0.5f;
        Vector3 P(float sx, float z) => new(s * sx, top, z);
        List<Vector3> Along(float z0, float z1, Func<float, float> sx, float step = 1f)
        {
            int n = Math.Max(1, Mathf.CeilToInt((z1 - z0) / step));
            var r = new List<Vector3>(n + 1);
            for (int i = 0; i <= n; i++)
            {
                float z = z0 + (z1 - z0) * i / n;
                r.Add(P(sx(z), z));
            }
            return r;
        }

        var steel = RailGeometry.Steel;
        // the stock rails: the far one straight, the near one the diverging route's near rail
        if (trackRails)
        {
            m.Fixed.Rail(Along(-2f, zEnd, _ => -g * 0.5f, 4f), steel);
            m.Fixed.Rail(Along(-2f, zEnd, z => z < 0 ? g * 0.5f : NearRail(z)), steel);
        }

        // the closure rails, running on into the wing rails past the throat
        float wingEnd = zf + 2.5f;
        // in a tile only the wings, from the throat on (before it the closure rails lie on the tracks' own)
        float closureFrom = trackRails ? lb : Mathf.Max(lb, zf - 1.5f);
        m.Fixed.Rail(Along(closureFrom, wingEnd, z => Mathf.Max(g * 0.5f, FarRail(z) + apart)), steel);
        m.Fixed.Rail(Along(closureFrom, wingEnd, z => Mathf.Min(FarRail(z), g * 0.5f - apart)), steel);

        // the crossing nose: both legs from just past the point, on to the end
        float nose = zf + 0.35f;
        if (trackRails)
        {
            m.Fixed.Rail(Along(nose, zEnd, _ => g * 0.5f, 2f), steel);
            m.Fixed.Rail(Along(nose, zEnd, FarRail), steel);
        }
        // the frog's casting under the nose and wings
        float frogMid = zf + 0.6f;
        float frogAngle = Mathf.Atan(zf / Mathf.Sqrt(far * far - zf * zf));
        m.Fixed.Box(P(g * 0.5f + 0.04f, frogMid) + Up(-RailGeometry.RailHeight - 0.01f),
            new Vector3(0.62f, 0.04f, 5.2f), RailGeometry.Casting, s * frogAngle * 0.5f);

        // check rails opposite the frog, on the inner side of the far stock rail and of the near stock rail
        m.Fixed.Rail(Along(zf - 2.5f, zf + 2.5f, _ => -g * 0.5f + apart), RailGeometry.SteelDark, hw, 0.14f);
        m.Fixed.Rail(Along(zf - 2.5f, zf + 2.5f, z => NearRail(z) - apart), RailGeometry.SteelDark, hw, 0.14f);

        // the blades: the straight one (the straight route's near rail) and the curved one (the diverging route's far
        // rail), each tucked inside its stock rail at the toe and tapering in, turned about its heel
        m.Blades.Add(Blade(lb, z => g * 0.5f - 0.05f * (1f - z / lb), s, P, s * Opening / lb, pair: 0, closedWhenDiverging: false));
        m.Blades.Add(Blade(lb, z => FarRail(z) + 0.05f * (1f - z / lb), s, P, -s * Opening / lb, pair: 0, closedWhenDiverging: true));

        PointMachine(m.Fixed, -s, g, 0.6f);

        m.Centres.Add(Along(-4f, zEnd, _ => 0f, 4f).ConvertAll(v => v with { Y = 0f }));
        m.Centres.Add(Along(0f, zEnd, z => Arc(radius, z), 2f).ConvertAll(v => v with { Y = 0f }));
        return m;

        // s·x of the diverging route's far rail (−g/2 at the toe) and near rail (+g/2 at the toe)
        float FarRail(float z) => Arc(far, z);
        float NearRail(float z) => Arc(near, z);
    }

    /// <summary>
    /// A blade along <paramref name="sx"/> from the toe (z 0) to its heel (<paramref name="length"/>): its head 2 cm wide
    /// at the toe and full width from a third of its length, in its own frame with the heel at the origin.
    /// </summary>
    private static SwitchModel.Blade Blade(float length, Func<float, float> sx, float s, Func<float, float, Vector3> at, float swing, int pair, bool closedWhenDiverging)
    {
        var heel = at(sx(length), length);
        var parts = new RailParts();
        int n = Math.Max(4, Mathf.CeilToInt(length / 1f));
        for (int i = 0; i < n; i++)
        {
            float z0 = length * i / n, z1 = length * (i + 1) / n;
            float w = Mathf.Lerp(0.02f, RailGeometry.HeadWidth, Mathf.Clamp((z0 + z1) * 0.5f / (length / 3f), 0f, 1f));
            var a = at(sx(z0), z0) - heel;
            var b = at(sx(z1), z1) - heel;
            var d = (b - a).Normalized() * 0.005f;
            // 5 mm under the stock rail's head, so the two never fight where the blade lies against it
            parts.Beam(a - d + Up(-RailGeometry.RailHeight * 0.5f - 0.005f), b + d + Up(-RailGeometry.RailHeight * 0.5f - 0.005f),
                w, RailGeometry.RailHeight - 0.01f, RailGeometry.Steel);
        }
        return new SwitchModel.Blade(parts, heel, swing, pair, closedWhenDiverging);
    }

    /// <summary>A point machine (Weichenantrieb) beside the toe on the <paramref name="side"/>, its throw rod across under the rails.</summary>
    private static void PointMachine(RailParts p, float side, float gauge, float z)
    {
        float x = side * (gauge * 0.5f + 0.85f);
        p.Box(new Vector3(x, 0.12f, z), new Vector3(0.9f, 0.32f, 0.5f), RailGeometry.MachineGrey);
        p.Box(new Vector3(x, 0.30f, z), new Vector3(0.94f, 0.04f, 0.54f), RailGeometry.SteelDark);
        p.Box(new Vector3(x + side * 0.2f, 0.33f, z), new Vector3(0.3f, 0.03f, 0.2f), RailGeometry.Yellow);   // the hand-crank cover
        p.Beam(new Vector3(x - side * 0.45f, 0.06f, z), new Vector3(-side * (gauge * 0.5f + 0.1f), 0.06f, z), 0.06f, 0.04f, RailGeometry.SteelDark);
    }

    /// <summary>
    /// A diamond crossing: two straight tracks crossing at <paramref name="angle"/> radians through the origin, each
    /// <paramref name="half"/> m either side. The four rail crossings are cut by a flangeway with a casting under each,
    /// check rails opposite the two acute ones.
    /// </summary>
    public static SwitchModel Diamond(float angle, bool metre = false, float half = 14f, bool trackRails = true)
    {
        float g = RailGeometry.Gauge(metre);
        var m = new SwitchModel { Gauge = g };
        var dirA = Vector3.Back;                                         // +z
        var dirB = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
        DiamondRails(m, dirA, dirB, g, half, trackRails);
        return m;
    }

    private static void DiamondRails(SwitchModel m, Vector3 dirA, Vector3 dirB, float g, float half, bool trackRails = true)
    {
        float top = RailGeometry.RailTop;
        float apart = RailGeometry.HeadWidth + RailGeometry.Flangeway;
        Vector3 Side(Vector3 dir) => new(dir.Z, 0, -dir.X);
        var rails = new List<(Vector3 A, Vector3 B, Vector3 Dir, int Track)>();
        foreach (var (dir, track) in (ReadOnlySpan<(Vector3, int)>)[(dirA, 0), (dirB, 1)])
            foreach (float o in (ReadOnlySpan<float>)[-g * 0.5f, g * 0.5f])
            {
                var off = Side(dir) * o + Up(top);
                rails.Add((off - dir * half, off + dir * half, dir, track));
            }
        // every crossing of a rail of one track with a rail of the other
        var cuts = new List<float>[rails.Count];
        for (int i = 0; i < rails.Count; i++) cuts[i] = new();
        var points = new List<(Vector3 At, int A, int B)>();
        for (int i = 0; i < rails.Count; i++)
            for (int j = i + 1; j < rails.Count; j++)
            {
                if (rails[i].Track == rails[j].Track) continue;
                if (Cross(rails[i].A, rails[i].Dir, rails[j].A, rails[j].Dir) is not { } t) continue;
                float u = Cross(rails[j].A, rails[j].Dir, rails[i].A, rails[i].Dir)!.Value;
                if (t < 0 || t > half * 2 || u < 0 || u > half * 2) continue;
                cuts[i].Add(t);
                cuts[j].Add(u);
                points.Add((rails[i].A + rails[i].Dir * t, i, j));
            }
        for (int i = 0; i < rails.Count && trackRails; i++)
        {
            cuts[i].Sort();
            float from = 0;
            foreach (float c in cuts[i])
            {
                if (c - 0.1f > from) m.Fixed.Rail(RailGeometry.Line(rails[i].A + rails[i].Dir * from, rails[i].A + rails[i].Dir * (c - 0.1f), 4f), RailGeometry.Steel);
                from = c + 0.1f;
            }
            m.Fixed.Rail(RailGeometry.Line(rails[i].A + rails[i].Dir * from, rails[i].B, 4f), RailGeometry.Steel);
        }
        var centre = Up(top);
        foreach (var (at, a, b) in points)
        {
            var bis = (rails[a].Dir + rails[b].Dir).Normalized();
            float yaw = Mathf.Atan2(bis.X, bis.Z);
            m.Fixed.Box(at + Up(-RailGeometry.RailHeight - 0.01f), new Vector3(0.5f, 0.04f, 2.6f), RailGeometry.Casting, yaw);
            // the acute crossings lie far out along the tracks; a check rail on each track's other rail opposite them
            if ((at - centre).Length() < g) continue;
            foreach (int r in (ReadOnlySpan<int>)[a, b])
            {
                int other = rails[r].Track * 2 + (r % 2 == 0 ? 1 : 0);
                var o = rails[other];
                float t = (at - o.A).Dot(o.Dir);
                var inward = Side(o.Dir) * (r % 2 == 0 ? 1f : -1f) * -apart;
                m.Fixed.Rail(RailGeometry.Line(o.A + o.Dir * (t - 2.2f) + inward, o.A + o.Dir * (t + 2.2f) + inward, 2f), RailGeometry.SteelDark, RailGeometry.HeadWidth, 0.14f);
            }
        }
        m.Centres.Add(RailGeometry.Line(-dirA * (half + 2f), dirA * (half + 2f), 4f));
        m.Centres.Add(RailGeometry.Line(-dirB * (half + 2f), dirB * (half + 2f), 4f));
    }

    /// <summary>Where along the first line (from <paramref name="a"/>, direction <paramref name="da"/>) it meets the second, in plan.</summary>
    private static float? Cross(Vector3 a, Vector3 da, Vector3 b, Vector3 db)
    {
        float den = da.X * db.Z - da.Z * db.X;
        if (Mathf.Abs(den) < 1e-6f) return null;
        var d = b - a;
        return (d.X * db.Z - d.Z * db.X) / den;
    }

    /// <summary>
    /// A double slip (Doppelte Kreuzungsweiche): a diamond at <paramref name="angle"/> with a curved route of radius
    /// <paramref name="radius"/> inside each obtuse side, from one track to the other. Each slip rail starts in a blade at
    /// both ends; the four blade pairs are thrown apart (<see cref="RailSwitchBlades.Throw"/> with pair 0-3).
    /// </summary>
    public static SwitchModel DoubleSlip(float angle, float radius = 190f, bool metre = false, float half = 16f, bool trackRails = true)
    {
        float g = RailGeometry.Gauge(metre);
        var m = new SwitchModel { Gauge = g };
        var dirA = Vector3.Back;
        var dirB = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
        DiamondRails(m, dirA, dirB, g, half, trackRails);

        // the slip from -A to +B turns towards +x; the one from -B to +A is its half turn about the centre
        float t = radius * Mathf.Tan(angle * 0.5f);
        int pair = 0;
        foreach (float flip in (ReadOnlySpan<float>)[1f, -1f])
        {
            var centre = new Vector3(radius, 0, -t);
            foreach (float o in (ReadOnlySpan<float>)[-g * 0.5f, g * 0.5f])
            {
                float rho = radius - o;       // o<0 is the far (outer) rail
                var line = new List<Vector3>();
                int n = 16;
                for (int i = 0; i <= n; i++)
                {
                    float phi = angle * i / n;
                    var p = centre + new Vector3(-rho * Mathf.Cos(phi), RailGeometry.RailTop, rho * Mathf.Sin(phi));
                    if (flip < 0) p = new Vector3(-p.X, p.Y, -p.Z);
                    line.Add(p);
                }
                if (flip < 0) line.Reverse();
                // blades at both ends (5 m), fixed rail between
                float bl = 5f, total = 0;
                for (int i = 0; i + 1 < line.Count; i++) total += line[i].DistanceTo(line[i + 1]);
                var mid = Trim(line, bl, total - bl);
                m.Fixed.Rail(mid, RailGeometry.Steel);
                var inward = o < 0 ? 1f : -1f;
                m.Blades.Add(SlipBlade(Trim(line, 0, bl), heelAtEnd: true, inward * flip, pair));
                m.Blades.Add(SlipBlade(Trim(line, total - bl, total), heelAtEnd: false, inward * flip, pair + 1));
            }
            pair += 2;
        }
        return m;
    }

    private static SwitchModel.Blade SlipBlade(List<Vector3> line, bool heelAtEnd, float inward, int pair)
    {
        if (!heelAtEnd) line.Reverse();
        var heel = line[^1];
        var parts = new RailParts();
        float total = 0;
        for (int i = 0; i + 1 < line.Count; i++) total += line[i].DistanceTo(line[i + 1]);
        float along = 0;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            float len = line[i].DistanceTo(line[i + 1]);
            float w = Mathf.Lerp(0.02f, RailGeometry.HeadWidth, Mathf.Clamp((along + len * 0.5f) / (total / 3f), 0f, 1f));
            parts.Beam(line[i] - heel + Up(-RailGeometry.RailHeight * 0.5f - 0.005f), line[i + 1] - heel + Up(-RailGeometry.RailHeight * 0.5f - 0.005f),
                w, RailGeometry.RailHeight - 0.01f, RailGeometry.Steel);
            along += len;
        }
        float swing = inward * Opening / Math.Max(1f, total) * (heelAtEnd ? 1f : -1f);
        return new SwitchModel.Blade(parts, heel, swing, pair, ClosedWhenDiverging: true);
    }

    /// <summary>The piece of a polyline between <paramref name="from"/> and <paramref name="to"/> metres along it.</summary>
    private static List<Vector3> Trim(List<Vector3> line, float from, float to)
    {
        var r = new List<Vector3>();
        float along = 0;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            float len = line[i].DistanceTo(line[i + 1]);
            float a = along, b = along + len;
            if (b >= from && a <= to)
            {
                float t0 = Mathf.Clamp((from - a) / len, 0, 1), t1 = Mathf.Clamp((to - a) / len, 0, 1);
                if (r.Count == 0) r.Add(line[i].Lerp(line[i + 1], t0));
                r.Add(line[i].Lerp(line[i + 1], t1));
            }
            along = b;
        }
        return r;
    }

    // ---- nodes ----------------------------------------------------------------------------------

    /// <summary>A switch as a node: its fixed parts and its blades (straight route set), with the viewer's bed under it when <paramref name="bed"/>.</summary>
    public static Node3D Node(SwitchModel m, string name, bool bed = true)
    {
        var root = new Node3D { Name = name };
        var parts = new RailParts();
        if (bed)
            foreach (var c in m.Centres) RailGeometry.Bed(parts, c, m.Gauge);
        parts.AddRange(m.Fixed);
        root.AddChild(parts.Node("Fixed"));
        var blades = new RailSwitchBlades { Name = "Blades" };
        root.AddChild(blades);
        blades.Build(m);
        return root;
    }
}

/// <summary>
/// A switch's blades (#2087): each a rigid mesh on its own node, pivoted at its heel and turned to throw the switch. The
/// meshes are built once; <see cref="Throw"/> only sets the nodes' turns (and only when the position changes).
/// </summary>
public partial class RailSwitchBlades : Node3D
{
    private readonly List<(Node3D Node, SwitchModel.Blade Blade)> _blades = new();
    private readonly Dictionary<int, bool> _set = new();

    public void Build(SwitchModel m)
    {
        foreach (var b in m.Blades)
        {
            var pivot = new Node3D { Name = $"Blade{_blades.Count}", Position = b.Heel };
            pivot.AddChild(b.Parts.Node("Mesh"));
            AddChild(pivot);
            _blades.Add((pivot, b));
        }
        foreach (var b in m.Blades) Throw(b.Pair, false);
    }

    /// <summary>Sets a blade pair for the straight route (<paramref name="diverging"/> false) or the diverging one.</summary>
    public void Throw(int pair, bool diverging)
    {
        if (_set.TryGetValue(pair, out bool now) && now == diverging) return;
        _set[pair] = diverging;
        foreach (var (node, blade) in _blades)
        {
            if (blade.Pair != pair) continue;
            bool closed = blade.ClosedWhenDiverging == diverging;
            node.Rotation = new Vector3(0, closed ? 0f : blade.Swing, 0);
        }
    }
}
