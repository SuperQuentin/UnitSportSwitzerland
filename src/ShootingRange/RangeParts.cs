using Godot;

namespace UnitSport.ShootingRange;

/// <summary>A lane's number as lettering: where its centre stands, its height, whether a second one turned half round backs it, dark letters on a plate or light ones with an outline.</summary>
public readonly record struct RangeNumber(int Number, Vector3 At, float Height, bool Both, bool Dark);

/// <summary>What an end of a range is made of, in the range's frame: its triangles, its solid boxes (centre, size), its lane numbers, where the flag's cloth hangs (null: no flag)
/// and which of the solids are steps (by the end they stand at: minus the lane number at its left, the lane number at its right).</summary>
public sealed record RangePartList(RangeMesh Mesh, List<(Vector3 Centre, Vector3 Size)> Solids, List<RangeNumber> Numbers)
{
    public Vector3? Flag { get; set; }
    public List<(int End, Vector3 Centre, Vector3 Size)> Steps { get; } = new();
}

/// <summary>
/// The geometry of a shooting range's two ends (#2407), from a <see cref="RangeLayout"/> and a ground: no engine object, only numbers, so the game's models
/// (<c>RangeScenery</c>) and the offline sight pass (<c>tools/RangeSight</c>), which looks down every lane past every range's parts, use the same triangles.
/// </summary>
public static class RangeParts
{
    // ---- colours (matte: the prop shader reads alpha as a light) -------------------------------------------------------------------------
    private static readonly Color Timber = Matte(0.60f, 0.43f, 0.26f), TimberDark = Matte(0.36f, 0.25f, 0.15f),
        Card = Matte(1.00f, 0.92f, 0.62f), Black = Matte(0.07f, 0.07f, 0.08f),
        Dark = Matte(0.15f, 0.15f, 0.16f), Earth = Matte(0.45f, 0.36f, 0.24f), Grass = Matte(0.32f, 0.50f, 0.24f), GrassLight = Matte(0.40f, 0.57f, 0.27f), GrassDark = Matte(0.27f, 0.43f, 0.21f),
        Red = Matte(0.78f, 0.12f, 0.10f),
        Concrete = Matte(0.70f, 0.70f, 0.67f), Roof = Matte(0.36f, 0.45f, 0.54f), Mat = Matte(0.22f, 0.36f, 0.25f),
        Plate = Matte(0.95f, 0.95f, 0.92f), Pole = Matte(0.90f, 0.90f, 0.88f), Steel = Matte(0.45f, 0.47f, 0.50f);

    /// <summary>A surface that is not a light: the prop shader reads alpha as one.</summary>
    private static Color Matte(float r, float g, float b) => new(r, g, b, 0f);

    /// <summary>Faces of more lanes than this are drawn with 8 segments and no ring lines (a 40-lane stand would be 28 k triangles).</summary>
    public const int FullFaceLanes = 8;

    /// <summary>How far the butt's crown stands over a face's top, m: SSV RSAnl 1.10.4040 (2022) 4.4 (2 m; 1 m exceptionally).</summary>
    public const double CrownOverFace = 2.0;

    /// <summary>The butt reaches this far past the outermost target, m (RSAnl 4.4: 2 m each side).</summary>
    public const double ButtOverhang = 2.0;

    private const float ButtFrontZ = -0.55f, ButtWall = 0.30f, CrownWidth = 1.0f, BackSlope = 1.5f;

    // ---- the target end ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The target end: frames with faces and numbers, the stop butt. <paramref name="ground"/> gives the ground's Y in the range frame at (X, Z).
    /// A row of unknown facing (<see cref="RangeLayout.BothSides"/>) gets frames with a face on both sides and no butt; a lane with no target (<see cref="RangeLane.HasTarget"/>) gets no frame.
    /// </summary>
    public static RangePartList Targets(RangeLayout l, Func<double, double, double> ground, bool bank = true)
    {
        var m = new RangeMesh();
        var body = new List<(Vector3, Vector3)>();
        var numbers = new List<RangeNumber>();
        bool detail = l.Lanes.Count <= FullFaceLanes;
        var face = TargetFace.Of(l.Type);
        double lift = l.TargetLiftM, p = l.PitchM;
        foreach (var lane in l.Lanes)
        {
            if (!lane.HasTarget) continue;
            double x = lane.Target.X, yRaw = ground(x, 0), yg = yRaw + lift;
            // the frames stand over a low wall (a marker pit's rim) when the sight line to them needs lifting
            if (lift > 0.02)
            {
                double low = Math.Min(Math.Min(ground(x - p / 2, ButtFrontZ), ground(x + p / 2, ButtFrontZ)), Math.Min(ground(x - p / 2, WallFront), ground(x + p / 2, WallFront))) - 0.2;
                const float back = ButtFrontZ - 0.02f;   // a little into the bank: flush with its timber face the two flicker
                var c = new Vector3((float)x, (float)((low + yg) / 2), (back + WallFront) / 2);
                var size = new Vector3((float)p, (float)(yg - low), WallFront - back);
                m.Box(c, size, Concrete);
                body.Add((c, size));
            }
            AddFrame(m, body, l.Type, x, yg, lane.FaceHeight, l.BothSides, detail);
            numbers.Add(new RangeNumber(lane.Number, new Vector3((float)x, (float)(yg + lane.FaceHeight + face.CardHalf + 0.18 + NumberHeight(l.Type) / 2), 0.02f),
                NumberHeight(l.Type), l.BothSides, Dark: false));
        }
        if (bank && !l.BothSides) AddButt(m, body, l, ground, face);
        return new RangePartList(m, body, numbers);
    }

    /// <summary>How far either side of its target's middle a frame's posts reach, m.</summary>
    public static double FrameHalf(TargetType t) => TargetFace.Of(t).CardHalf + 0.15;

    /// <summary>How far over the ground the top of a frame with its lane's number stands, m.</summary>
    public static double FrameTop(RangeLayout l) => l.TargetLiftM + l.Lanes[0].FaceHeight + TargetFace.Of(l.Type).CardHalf + 0.18 + NumberHeight(l.Type);

    /// <summary>How far over the ground at the frames an unlimited butt's crown stands, m.</summary>
    public static double CrownTop(RangeLayout l) => l.TargetLiftM + l.Lanes[0].FaceHeight + TargetFace.Of(l.Type).CardHalf + CrownOverFace;

    /// <summary>The front of the low wall under raised frames, m in front of the frames' plane (the wall is 0.9 m deep with the butt's front behind it).</summary>
    private const float WallFront = 0.35f;

    private static float NumberHeight(TargetType t) => t == TargetType.Rifle300 ? 0.45f : 0.22f;

    /// <summary>One target frame: two posts, a backing board and the ring face, a face on both sides when the facing is unknown.</summary>
    public static void AddFrame(RangeMesh m, List<(Vector3, Vector3)> solids, TargetType type, double x, double yGround, double faceHeight, bool both, bool detail)
    {
        var face = TargetFace.Of(type);
        float half = (float)face.HalfWidth, tall = (float)face.HalfHeight, cy = (float)(yGround + faceHeight), top = cy + tall + 0.12f, bottom = (float)yGround - 0.4f;
        float bz = both ? 0f : -0.035f, gap = both ? 0.035f : 0.035f;
        float px = (float)x;
        // the posts, either side of the card
        foreach (int s in new[] { -1, 1 })
        {
            var c = new Vector3(px + s * (half + 0.09f), (top + bottom) / 2, bz);
            var size = new Vector3(0.12f, top - bottom, 0.12f);
            m.Box(c, size, TimberDark);
            solids.Add((c, size));
        }
        // the backing board, then the face
        m.Box(new Vector3(px, cy, bz), new Vector3(half * 2 + 0.06f, tall * 2 + 0.06f, 0.05f), Timber);
        var geo = FaceGeometry(type, detail);
        m.Append(geo, new Transform3D(Basis.Identity, new Vector3(px, cy, bz + gap)));
        if (both) m.Append(geo, new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(px, cy, bz - gap)));
    }

    private static readonly Dictionary<(TargetType, bool), RangeMesh> Faces = new();

    /// <summary>A face's rings in the plane Z = 0 facing +Z, centred: zones and ring lines as one planar partition (no overlap, nothing to z-fight), built once.</summary>
    private static RangeMesh FaceGeometry(TargetType type, bool detail)
    {
        lock (Faces)
        {
            if (Faces.TryGetValue((type, detail), out var cached)) return cached;
            if (type is TargetType.B4 or TargetType.RapidPistol) return Faces[(type, detail)] = type == TargetType.B4 ? FieldFace() : RapidFace();
            var f = TargetFace.Of(type);
            var g = new RangeMesh();
            // the A5 hangs on a held lane alone and is looked at through the sight: round, on the ordinance's white
            bool a5 = type == TargetType.A5;
            var Card = a5 ? White : RangeParts.Card;
            int seg = a5 ? 48 : detail ? 12 : 8;
            double w = detail ? (type is TargetType.Rifle300 or TargetType.A5 ? 0.004 : type == TargetType.Pistol ? 0.0015 : 0.0004) : 0;
            var bands = new List<(double R0, double R1, Color C)>();
            double r = 0;
            for (int i = 0; i < f.RingRadii.Count; i++)
            {
                double edge = f.RingRadii[i];
                bool black = (r + edge) / 2 < f.BlackRadius;
                // no lines inside the black round: thin pale rings on black alias into a speckled smudge from 15 m, and the black is one disc
                double lw = edge <= f.BlackRadius + 1e-9 ? 0 : w;
                bands.Add((r, edge - lw, black ? Black : Card));
                if (lw > 0) bands.Add((edge - lw, edge + lw, Dark));
                r = edge + lw;
            }
            var outer = r;
            foreach (var (r0, r1, c) in bands)
                for (int s = 0; s < seg; s++)
                {
                    double a0 = s * 2 * Math.PI / seg, a1 = (s + 1) * 2 * Math.PI / seg;
                    var p1 = Pt(r1, a0); var p2 = Pt(r1, a1);
                    if (r0 <= 0) g.Tri(Vector3.Zero, p1, p2, Vector3.Back, c);
                    else g.Quad(Pt(r0, a0), p1, p2, Pt(r0, a1), Vector3.Back, c);
                }
            // the card outside the last ring: its corners sit on sector boundaries (12 and 8 segments are multiples of 4)
            for (int s = 0; s < seg; s++)
            {
                double a0 = s * 2 * Math.PI / seg, a1 = (s + 1) * 2 * Math.PI / seg;
                g.Quad(Pt(outer, a0), Square(f.CardHalf, a0), Square(f.CardHalf, a1), Pt(outer, a1), Vector3.Back, Card);
            }
            return Faces[(type, detail)] = g;
        }
    }

    // ---- the programmes' cards (#2499) ---------------------------------------------------------------------------------------------------

    // warmer than they are to look like: most ranges fire north to south or near it, the faces stand in the shade and its light is blue (Card above is as warm)
    private static readonly Color White = Matte(1.00f, 0.95f, 0.72f), FieldGround = Matte(0.88f, 0.83f, 0.62f), CamoGrey = Matte(0.66f, 0.63f, 0.46f), CamoOlive = Matte(0.50f, 0.49f, 0.24f),
        BustGreen = Matte(0.10f, 0.20f, 0.07f), FieldLine = Matte(0.32f, 0.34f, 0.30f), RapidLine = Matte(0.55f, 0.55f, 0.55f);

    /// <summary>What lies on a card lies this far in front of what is under it, m: past what <c>--zfightcheck</c> calls a flicker (8 mm).</summary>
    private const float Layer = 0.009f;

    private static void Sheet(RangeMesh g, double halfWidth, double halfHeight, int layer, Color c)
    {
        float w = (float)halfWidth, h = (float)halfHeight, z = layer * Layer;
        g.Quad(new(-w, -h, z), new(w, -h, z), new(w, h, z), new(-w, h, z), Vector3.Back, c);
    }

    /// <summary>A convex outline, filled.</summary>
    private static void Patch(RangeMesh g, IReadOnlyList<(double X, double Y)> p, int layer, Color c)
    {
        Vector3 V(int i) => new((float)p[i].X, (float)p[i].Y, layer * Layer);
        for (int i = 2; i < p.Count; i++) g.Tri(V(0), V(i - 1), V(i), Vector3.Back, c);
    }

    private static void Ring(RangeMesh g, double radius, double halfWidth, int layer, Color c)
    {
        const int seg = 48;
        var up = new Vector3(0, 0, layer * Layer);
        for (int s = 0; s < seg; s++)
        {
            double a0 = s * Math.Tau / seg, a1 = (s + 1) * Math.Tau / seg;
            g.Quad(Pt(radius - halfWidth, a0) + up, Pt(radius + halfWidth, a0) + up, Pt(radius + halfWidth, a1) + up, Pt(radius - halfWidth, a1) + up, Vector3.Back, c);
        }
    }

    /// <summary>The field target B4: the camouflage on its grey ground, the bust, the zones' lines.</summary>
    private static RangeMesh FieldFace()
    {
        var f = TargetFace.Of(TargetType.B4);
        var g = new RangeMesh();
        Sheet(g, f.HalfWidth, f.HalfHeight, 0, FieldGround);
        Sheet(g, TargetFace.CamouflageHalf, TargetFace.CamouflageHalf, 1, CamoGrey);
        foreach (var patch in TargetFace.Camouflage) Patch(g, patch, 2, CamoOlive);
        // the bust is not convex: its body without the head's two upper corners, and the head
        var b = TargetFace.Bust;
        Patch(g, [b[0], b[1], b[2], b[3], b[6], b[7]], 3, BustGreen);
        Patch(g, [b[3], b[4], b[5], b[6]], 3, BustGreen);
        foreach (double r in f.RingRadii) Ring(g, r, 0.002, 4, FieldLine);
        return g;
    }

    /// <summary>The 25 m rapid-fire target: the tall black on its white card, the zones' lines in it.</summary>
    private static RangeMesh RapidFace()
    {
        var f = TargetFace.Of(TargetType.RapidPistol);
        var g = new RangeMesh();
        Sheet(g, f.HalfWidth, f.HalfHeight, 0, White);
        Sheet(g, TargetFace.RapidWidth / 2, TargetFace.RapidHeight / 2, 1, Black);
        for (int value = 10; value >= 6; value--)
        {
            var line = TargetFace.RapidOutline(value);
            for (int i = 0; i < line.Length; i++)
            {
                var (ax, ay) = line[i];
                var (bx, by) = line[(i + 1) % line.Length];
                // a line along the black's own edge is the edge
                if (Math.Abs(ax) >= TargetFace.RapidWidth / 2 - 1e-6 && Math.Abs(bx) >= TargetFace.RapidWidth / 2 - 1e-6) continue;
                double dx = bx - ax, dy = by - ay, l = Math.Sqrt(dx * dx + dy * dy);
                if (l < 1e-6) continue;
                float nx = (float)(dy / l * 0.001), ny = (float)(-dx / l * 0.001), z = 2 * Layer;
                g.Quad(new((float)ax - nx, (float)ay - ny, z), new((float)ax + nx, (float)ay + ny, z), new((float)bx + nx, (float)by + ny, z), new((float)bx - nx, (float)by - ny, z), Vector3.Back, RapidLine);
            }
        }
        return g;
    }

    /// <summary>
    /// A programme's card to hang over a lane's own (<paramref name="lane"/>), its middle at the origin: the face, on a board of its own where the lane's card would show past it
    /// (the tall rapid-fire target over the square pistol one).
    /// </summary>
    public static RangeMesh HungCard(TargetType type, TargetType lane)
    {
        var (f, under) = (TargetFace.Of(type), TargetFace.Of(lane));
        var g = new RangeMesh();
        float z = 0;
        if (NeedsBoard(type, lane))
        {
            // a hair narrower than the lane's board, so that no two sides lie in one plane
            g.Box(new Vector3(0, 0, Layer * 2), new Vector3((float)Math.Max(f.HalfWidth, under.HalfWidth) * 2 + 0.05f, (float)Math.Max(f.HalfHeight, under.HalfHeight) * 2 + 0.06f, Layer * 4), Timber);
            z = Layer * 5;
        }
        g.Append(FaceGeometry(type, true), new Transform3D(Basis.Identity, new Vector3(0, 0, z)));
        return g;
    }

    private static bool NeedsBoard(TargetType type, TargetType lane) => TargetFace.Of(type).HalfWidth < TargetFace.Of(lane).HalfWidth || TargetFace.Of(type).HalfHeight < TargetFace.Of(lane).HalfHeight;

    /// <summary>How far in front of the lane's own face a programme's card hangs, m.</summary>
    public const float HungAt = 0.012f;

    /// <summary>How far in front of the lane's own face the marks on a hung card lie, m: past its board and everything on it.</summary>
    public static float HungMarks(TargetType type, TargetType lane) => HungAt + Layer * ((NeedsBoard(type, lane) ? 5 : 0) + type switch { TargetType.B4 => 5, TargetType.RapidPistol => 3, _ => 1 });

    private static Vector3 Pt(double r, double a) => new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)), 0);

    private static Vector3 Square(double half, double a)
    {
        double c = Math.Cos(a), s = Math.Sin(a), k = half / Math.Max(Math.Abs(c), Math.Abs(s));
        return new((float)(c * k), (float)(s * k), 0);
    }

    /// <summary>
    /// The stop butt behind the targets (SSV RSAnl 4.4): an earth bank, grassed, its front slope rising from a low timber face right behind the frames up to a flat crown 2 m over
    /// the face's top, a back slope down to the ground, the ends sloping away (a hip). One timber colour for the whole front. Per lane section, left out where the ground behind rises past the crown already.
    /// Where it would stand in another range's line of fire the table limits its height (<see cref="RangeLayout.BankLimits"/>): the section is lower there, or not built, and the higher one
    /// beside it ends in an upright timber end instead of a slope.
    /// </summary>
    private static void AddButt(RangeMesh m, List<(Vector3, Vector3)> solids, RangeLayout l, Func<double, double, double> ground, TargetFace face)
    {
        int n = l.Lanes.Count;
        double lift = l.TargetLiftM, faceTop = l.Lanes[0].FaceHeight + face.CardHalf, over = CrownTop(l);
        var xs = ButtBorders(l);
        double? Limit(int entry) => l.BankLimits.Count == n + 2 ? l.BankLimits[entry] : null;
        double Over(int lane) => Math.Min(over, Limit(lane + 1) ?? over);
        bool Needed(int lane)
        {
            if (Over(lane) < MinBank) return false;
            double x = l.Lanes[lane].Target.X, yg = ground(x, 0);
            // the hillside behind already as high as the crown: nothing to stop the bullets with
            return ground(x, -4.0) - yg < Over(lane) - 0.5;
        }
        Profile Section(double x, double top)
        {
            double gF = ground(x, ButtFrontZ), g0 = ground(x, 0), crown = g0 + top, wallTop = Math.Min(g0 + lift + faceTop + 0.35, crown - 0.25);
            // front slope 1:1 from the wall's top to the crown, 1 m of crown, the back slope 1.5:1 down to the ground behind
            double zc0 = ButtFrontZ - (crown - wallTop), zc1 = zc0 - CrownWidth, zb = zc1 - BackSlope * Math.Max(0.5, crown - gF);
            return new Profile((float)(gF - 0.3), (float)wallTop, (float)crown, (float)zc0, (float)zc1, (float)zb, (float)(ground(x, zb) - 0.3));
        }
        const float zf = ButtFrontZ;
        for (int i = 0; i < n; i++)
        {
            if (!Needed(i)) continue;
            var a = Section(xs[i], Over(i)); var b = Section(xs[i + 1], Over(i));
            float x0 = (float)xs[i], x1 = (float)xs[i + 1];
            // the timber face, the front slope, the crown, the back slope
            m.Quad(new(x0, a.Foot, zf), new(x1, b.Foot, zf), new(x1, b.WallTop, zf), new(x0, a.WallTop, zf), Vector3.Back, Timber);
            m.Quad(new(x0, a.WallTop, zf), new(x1, b.WallTop, zf), new(x1, b.Crown, b.CrownFront), new(x0, a.Crown, a.CrownFront), new Vector3(0, 0.7f, 0.7f), Grass);
            m.Quad(new(x0, a.Crown, a.CrownFront), new(x1, b.Crown, b.CrownFront), new(x1, b.Crown, b.CrownBack), new(x0, a.Crown, a.CrownBack), Vector3.Up, GrassLight);
            m.Quad(new(x0, a.Crown, a.CrownBack), new(x1, b.Crown, b.CrownBack), new(x1, b.BackFoot, b.BackZ), new(x0, a.BackFoot, a.BackZ), new Vector3(0, 0.55f, -1), GrassDark);
            End(i, -1, x0, a);
            End(i, 1, x1, b);
            // solid from the face to the crown's back, foot to crown: a walker cannot enter the bank
            float lo = Math.Min(a.Foot, b.Foot), hi = Math.Max(a.Crown, b.Crown), zb = Math.Min(a.CrownBack, b.CrownBack);
            solids.Add((new Vector3((x0 + x1) / 2, (lo + hi) / 2, (zf + zb) / 2), new Vector3(x1 - x0, hi - lo, zf - zb)));
        }

        // how section i ends on one side: carried on by its neighbour, an upright end beside a lower or a left-out one, else a slope down to the ground
        void End(int i, int dir, float x, Profile s)
        {
            int next = i + dir;
            if (next >= 0 && next < n && Needed(next))
            {
                if (Over(i) > Over(next) + 1e-6) Upright(m, x, s, dir);
            }
            else if (Limit(next + 1) is not null) Upright(m, x, s, dir);
            else Hip(m, x, s, dir, ground);
        }
    }

    /// <summary>A bank lower than this is not worth building, m: the section is left out.</summary>
    public const double MinBank = 0.6;

    /// <summary>The borders of the butt's sections: between lanes, the outer ones <see cref="ButtOverhang"/> past the last targets.</summary>
    public static double[] ButtBorders(RangeLayout l)
    {
        var xs = new double[l.Lanes.Count + 1];
        for (int i = 0; i < xs.Length; i++) xs[i] = l.Lanes[0].Target.X - l.PitchM / 2 + i * l.PitchM;
        xs[0] -= ButtOverhang;
        xs[^1] += ButtOverhang;
        return xs;
    }

    /// <summary>The upright end of a section beside a lower one: its profile boarded up.</summary>
    private static void Upright(RangeMesh m, float x, Profile s, int dir)
    {
        var foot = new Vector3(x, s.Foot, ButtFrontZ);
        Vector3[] ring = [new(x, s.WallTop, ButtFrontZ), new(x, s.Crown, s.CrownFront), new(x, s.Crown, s.CrownBack), new(x, s.BackFoot, s.BackZ)];
        for (int k = 0; k + 1 < ring.Length; k++) m.Tri(foot, ring[k], ring[k + 1], new Vector3(dir, 0, 0), TimberDark);
    }

    /// <summary>How far past the butt's outer border its sloped end reaches at most, m.</summary>
    public const double HipReach = 4;

    /// <summary>One section of the butt: heights and depths in the range frame (Z toward the shooters, so the bank lies at negative Z).</summary>
    private readonly record struct Profile(float Foot, float WallTop, float Crown, float CrownFront, float CrownBack, float BackZ, float BackFoot);

    /// <summary>The end of a run of the bank: its profile squashed down to the ground over a few metres (<paramref name="dir"/> -1 at the left end, +1 at the right).</summary>
    private static void Hip(RangeMesh m, float x, Profile s, int dir, Func<double, double, double> ground)
    {
        float run = Math.Clamp(1.2f * (s.Crown - s.Foot), 2f, 4f), xe = x + dir * run;
        Vector3 Foot(float z) => new(xe, (float)ground(xe, z) - 0.05f, z);
        var wall = new Vector3(x, s.WallTop, ButtFrontZ);
        var c0 = new Vector3(x, s.Crown, s.CrownFront);
        var c1 = new Vector3(x, s.Crown, s.CrownBack);
        var bk = new Vector3(x, s.BackFoot, s.BackZ);
        var f0 = Foot(ButtFrontZ); var f1 = Foot(s.CrownFront); var f2 = Foot(s.CrownBack); var f3 = Foot(s.BackZ);
        // the flank of the front slope, the crown, the back slope, and the wall's own end tapering to the ground
        m.Quad(wall, f0, f1, c0, new Vector3(dir, 0.6f, 0.3f), Grass);
        m.Quad(c0, f1, f2, c1, new Vector3(dir, 0.7f, 0), GrassLight);
        m.Quad(c1, f2, f3, bk, new Vector3(dir, 0.6f, -0.3f), GrassDark);
        m.Tri(new Vector3(x, s.Foot, ButtFrontZ), f0, wall, new Vector3(0, 0, 1), Timber);
    }

    // ---- the firing end -------------------------------------------------------------------------------------------------------------------------

    /// <summary>Which lanes get a mat (rifle and 50 m pistol) and which a table (25 m and shorter): the same rule as the face.</summary>
    public static bool HasMat(int distanceM) => distanceM >= 50 || distanceM == 0;

    /// <summary>A closed lane's barrier, m in front of the pad's rear: clear of the canopy's posts there.</summary>
    private const float BarrierIn = 0.2f;

    /// <summary>The steps up to a raised platform rise at most this much each, m.</summary>
    public const double StepRise = 0.18;

    /// <summary>
    /// The firing end: for every lane with a firing point a pad just outside the facade (a plinth with steps up to it when the table lifts the platform), a mat or a table, a
    /// number plate, a barrier at the back of a lane that is not shootable; a light canopy on posts over each run of lanes and a red flag on a pole at the end the table gives it.
    /// Empty for a row with no firing point.
    /// </summary>
    public static RangePartList Firing(RangeLayout l, Func<double, double, double> ground)
    {
        var m = new RangeMesh();
        var body = new List<(Vector3, Vector3)>();
        var numbers = new List<RangeNumber>();
        var parts = new RangePartList(m, body, numbers);
        var lanes = l.Lanes.Where(x => x.Firing != null && !x.Shared).ToList();
        if (lanes.Count == 0) return parts;
        double pw = l.PadWidthM, lift = l.FiringLiftM;
        bool mats = HasMat(l.Row.DistanceM);
        float depth = (float)RangeLayout.PadDepth, behind = (float)RangeLayout.PadBehind;
        // a run is lanes with firing points next to each other, as far in front of the house: one canopy over it, steps at its two ends
        var runs = new List<List<RangeLane>>();
        foreach (var lane in lanes)
            if (runs.Count > 0 && runs[^1][^1].Number == lane.Number - 1 && Math.Abs(runs[^1][^1].Firing!.Value.Z - lane.Firing!.Value.Z) < 0.05) runs[^1].Add(lane); else runs.Add([lane]);
        foreach (var run in runs)
        {
            foreach (var lane in run)
            {
                var f = lane.Firing!.Value;
                float x = (float)f.X, z0 = (float)f.Z + behind, z1 = z0 - depth;
                // the pad stands on the lowest ground under it, its top level with the firing point's ground (plus the platform's lift)
                float top = (float)(ground(f.X, f.Z) + lift) + 0.05f;
                float low = top - 0.05f;
                foreach (double dx in new[] { -pw / 2, pw / 2 })
                    foreach (float zz in new[] { z0, z1 })
                        low = Math.Min(low, (float)ground(f.X + dx, zz));
                low -= 0.1f;
                var padC = new Vector3(x, (top + low) / 2, (z0 + z1) / 2);
                var padS = new Vector3((float)pw - 0.02f, top - low, depth);
                m.Box(padC, padS, Concrete);
                if (lift > 0.02) body.Add((padC, padS));
                if (!lane.Shootable)
                {
                    // closed: a red and a white rail across the back of the pad, where one comes on to it (a shorter range may fire from it: nothing in front)
                    foreach (var (h, c) in new[] { (0.85f, Red), (0.6f, Plate) })
                        m.Box(new Vector3(x, top + h, z0 - BarrierIn), new Vector3((float)pw - 0.1f, 0.12f, 0.04f), c);
                    foreach (float sx in new[] { -1f, 1f })
                        m.Box(new Vector3(x + sx * ((float)pw / 2 - 0.09f), top + 0.45f, z0 - BarrierIn), new Vector3(0.05f, 0.94f, 0.07f), Pole);
                }
                else if (mats)
                    m.Box(new Vector3(x, top + 0.015f, (float)f.Z), new Vector3(Math.Min(0.8f, (float)pw - 0.1f), 0.03f, 2.0f), Mat);
                else
                {
                    // a shooter's table for the pistol: top at 0.85 m, in front of the standing place
                    var tc = new Vector3(x, top + 0.43f, (float)f.Z - 0.5f);
                    var ts = new Vector3(Math.Min(1.0f, (float)pw - 0.3f), 0.86f, 0.5f);
                    m.Box(tc with { Y = top + 0.85f - 0.02f }, new Vector3(ts.X, 0.04f, ts.Z), Timber);
                    foreach (float lx in new[] { -ts.X / 2 + 0.05f, ts.X / 2 - 0.05f })
                        m.Box(new Vector3(x + lx, top + 0.4f, tc.Z), new Vector3(0.06f, 0.8f, 0.06f), TimberDark);
                    // solid is the top only: a walker stops at it, and a prone eye looks under it as it does between the drawn legs
                    body.Add((tc with { Y = top + 0.81f }, ts with { Y = 0.08f }));
                }
            }
            double xl = run[0].Firing!.Value.X - pw / 2, xr = run[^1].Firing!.Value.X + pw / 2;
            float zRear = (float)run.Average(x => x.Firing!.Value.Z) + behind;
            // steps where the platform ends: not against the next lane's pad standing a little farther out, nor where the table says a house is in their way
            foreach (int end in lift > 0.02 ? new[] { -run[0].Number, run[^1].Number } : [])
                if (!l.Row.StepsLeftOut.Contains(end) && !lanes.Any(o => o.Number == Math.Abs(end) + Math.Sign(end)))
                    AddSteps(parts, end, ground, lift, end < 0 ? xl : xr, zRear - depth / 2, depth);
            AddCanopy(m, numbers, body, ground, run, xl, xr, zRear, depth, lift);
        }
        // the flag's pole, where the table found room for it: clear of every range's lanes and of the houses
        if (l.Row.Flag != 0)
        {
            var (px, pz) = FlagSpot(l, l.Row.Flag);
            float fx = (float)px, fz = (float)pz, fg = (float)ground(px, pz);
            m.Box(new Vector3(fx, fg - 0.2f + 2.35f, fz), new Vector3(0.07f, 4.7f, 0.07f), Pole);
            body.Add((new Vector3(fx, fg + 1.2f, fz), new Vector3(0.1f, 2.4f, 0.1f)));
            parts.Flag = new Vector3(fx + 0.04f, fg + 4.0f, fz);
        }
        return parts;
    }

    /// <summary>Where the flagpole can stand: 1 m outside the lanes (pads and lines of fire) at the shooters' left (1) or right (2).</summary>
    public static (double X, double Z) FlagSpot(RangeLayout l, int side)
    {
        var lanes = l.Lanes.Where(x => x.Firing != null && !x.Shared).ToList();
        double pw = l.PadWidthM, z = lanes[0].Firing!.Value.Z - 0.6;
        return side == 1 ? (lanes.Min(x => Math.Min(x.Firing!.Value.X - pw / 2, x.Target.X - l.PitchM / 2)) - 1.0, z)
            : (lanes.Max(x => Math.Max(x.Firing!.Value.X + pw / 2, x.Target.X + l.PitchM / 2)) + 1.0, z);
    }

    /// <summary>Steps up to a raised platform at one end of a run of pads (its left for a negative <paramref name="end"/>), <paramref name="x"/> the platform's edge: risers of at most <see cref="StepRise"/>, 0.32 m treads, each a solid box.</summary>
    private static void AddSteps(RangePartList parts, int end, Func<double, double, double> ground, double lift, double x, float zMid, float width)
    {
        int n = (int)Math.Ceiling(lift / StepRise - 1e-9);
        if (n < 2) return;   // one rise of 18 cm or less is no step to build
        const float tread = 0.32f;
        for (int k = 1; k < n; k++)
        {
            double xc = x + Math.Sign(end) * ((n - k) + 0.5) * tread;
            float top = (float)(ground(xc, zMid) + lift * k / n) + 0.05f;
            float low = Math.Min(top - 0.05f, (float)Math.Min(ground(xc - tread / 2, zMid - width / 2), ground(xc + tread / 2, zMid + width / 2))) - 0.1f;
            var c = new Vector3((float)xc, (low + top) / 2, zMid);
            var s = new Vector3(tread, top - low, width * 0.45f);
            parts.Mesh.Box(c, s, Concrete);
            parts.Solids.Add((c, s));
            parts.Steps.Add((end, c, s));
        }
    }

    /// <summary>A light tilted roof over a run of pads, on posts along their rear so that none stands before a shooter, with each lane's number plate hung from it.</summary>
    private static void AddCanopy(RangeMesh m, List<RangeNumber> numbers, List<(Vector3, Vector3)> solids, Func<double, double, double> ground, List<RangeLane> run,
        double xl, double xr, float zRear, float depth, double lift)
    {
        float roofFront = zRear - depth - 0.2f;
        // level over the run's highest ground: the line of fire of the lane standing there passes under it too
        float yFront = (float)(run.Max(x => Math.Max(ground(x.Firing!.Value.X, x.Firing!.Value.Z), ground(x.Firing!.Value.X, roofFront))) + lift) + 2.45f, yRear = yFront + 0.5f;
        var roofC = new Vector3((float)((xl + xr) / 2), (yFront + yRear) / 2, (roofFront + zRear) / 2);
        float tilt = Mathf.Atan2(yRear - yFront, zRear - roofFront);
        m.Box(roofC, new Vector3((float)(xr - xl) + 0.4f, 0.08f, Mathf.Sqrt((zRear - roofFront) * (zRear - roofFront) + (yRear - yFront) * (yRear - yFront))),
            Roof, new Basis(Vector3.Right, tilt));
        double step = 2 * Math.Max(0.5, (xr - xl) / run.Count);
        var postXs = new List<double> { xl + 0.1 };
        for (double px = xl + step; px < xr - step / 4; px += step) postXs.Add(px);
        postXs.Add(xr - 0.1);
        foreach (double px in postXs)
        {
            float z = zRear - 0.1f, g = (float)(ground(px, z) + lift), h = yRear - 0.02f - g + 0.3f;
            var c = new Vector3((float)px, g - 0.3f + h / 2, z);
            var s = new Vector3(0.12f, h, 0.12f);
            m.Box(c, s, TimberDark);
            solids.Add((c, s));
        }
        // the number plates, hung from the roof's underside over each lane (its top touching it)
        foreach (var lane in run)
        {
            float z = (float)lane.Firing!.Value.Z + (float)RangeLayout.PadBehind - depth + 0.1f;
            float roofY = yFront + (z - roofFront) * Mathf.Tan(tilt) - 0.04f / Mathf.Cos(tilt) - 0.2f;
            var at = new Vector3((float)lane.Firing!.Value.X, roofY, z);
            m.Box(at, new Vector3(0.5f, 0.4f, 0.03f), Plate);
            numbers.Add(new RangeNumber(lane.Number, at + new Vector3(0, 0, 0.02f), 0.3f, Both: false, Dark: true));
        }
    }
}

/// <summary>Flat-shaded vertex-coloured triangles in a list, baked into one <see cref="ArrayMesh"/>: no normals, colours linear, front faces clockwise as Godot wants.</summary>
public sealed class RangeMesh
{
    private readonly List<Vector3> _v = new();
    private readonly List<Color> _c = new();
    private readonly List<int> _i = new();

    public int Triangles => _i.Count / 3;
    public int Vertices => _v.Count;

    public IReadOnlyList<Vector3> Points => _v;
    public IReadOnlyList<Color> Colours => _c;
    public IReadOnlyList<int> Indices => _i;

    private int Add(Vector3 p, Color c)
    {
        _v.Add(p);
        _c.Add(c.SrgbToLinear() with { A = c.A });
        return _v.Count - 1;
    }

    /// <summary>A triangle seen from the side <paramref name="outward"/> points to (the winding is fixed to show it from there).</summary>
    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color colour)
    {
        bool ccw = (b - a).Cross(c - a).Dot(outward) > 0;   // counter-clockwise seen from outside: reversed, Godot's front is clockwise
        int ia = Add(a, colour), ib = Add(b, colour), ic = Add(c, colour);
        if (ccw) { _i.Add(ia); _i.Add(ic); _i.Add(ib); }
        else { _i.Add(ia); _i.Add(ib); _i.Add(ic); }
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color colour)
    {
        Tri(a, b, c, outward, colour);
        Tri(a, c, d, outward, colour);
    }

    /// <summary>A box, optionally turned about its centre.</summary>
    public void Box(Vector3 centre, Vector3 size, Color colour, Basis? turn = null)
    {
        var t = turn ?? Basis.Identity;
        var h = size / 2;
        Vector3 P(int sx, int sy, int sz) => centre + t * new Vector3(sx * h.X, sy * h.Y, sz * h.Z);
        Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), t * Vector3.Back, colour);
        Quad(P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), t * Vector3.Forward, colour);
        Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), t * Vector3.Left, colour);
        Quad(P(1, -1, 1), P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), t * Vector3.Right, colour);
        Quad(P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1), t * Vector3.Up, colour);
        Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), t * Vector3.Down, colour);
    }

    /// <summary>Another mesh's triangles under a transform (a proper rotation keeps their winding).</summary>
    public void Append(RangeMesh other, Transform3D xf)
    {
        int start = _v.Count;
        for (int k = 0; k < other._v.Count; k++)
        {
            _v.Add(xf * other._v[k]);
            _c.Add(other._c[k]);
        }
        foreach (int i in other._i) _i.Add(start + i);
    }
}
