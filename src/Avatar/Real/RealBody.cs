using Godot;

namespace UnitSport.Avatar.Real;

/// <summary>What a realistic figure is built from: a <see cref="BodyLook"/>'s colours and lengths, and what the realistic one needs besides.</summary>
public readonly record struct RealSpec
{
    /// <summary>0-4, <see cref="BodyBuild"/>'s human ones; 0 and 1 have the woman's head, the others the man's.</summary>
    public int Build { get; init; }
    public Color Skin { get; init; }
    public Color Top { get; init; }
    public Color Bottom { get; init; }
    public Color Shoes { get; init; }
    public Color Sole { get; init; }
    public Color Hair { get; init; }
    public Color Eyes { get; init; }
    public Color? Legwear { get; init; }
    public Color? Gloves { get; init; }
    public bool LegwearOver { get; init; }
    public bool Fingerless { get; init; }
    public float TopFrom { get; init; }
    public float TopTo { get; init; }
    public float Waistband { get; init; }
    public float SleeveTo { get; init; }
    public float GloveFrom { get; init; }
    public float LegTo { get; init; }
    public float LegwearFrom { get; init; }
    public float BootFrom { get; init; }
    /// <summary>How loose the top and the bottom hang: 0 on the skin, 1 a T-shirt or jeans, 2 and more a wide sweatshirt.</summary>
    public float TopLoose { get; init; }
    public float BottomLoose { get; init; }
    /// <summary>How far down the legs a long skirt hides them (the leg's parameter): not drawn to there. 0: nothing hides them.</summary>
    public float HideTo { get; init; }
    /// <summary>Sleeves gathered at the wrist.</summary>
    public bool Cuffed { get; init; }
    /// <summary>One of the pack's hairs, or none.</summary>
    public string? HairName { get; init; }
    /// <summary>A hat on it: the hair over the band lies flat.</summary>
    public bool UnderHat { get; init; }
    /// <summary>Something round the whole head: no face, no hair, no head.</summary>
    public bool Covered { get; init; }
    /// <summary><see cref="RealBody.NoHelmet"/>, <see cref="RealBody.CyclingHelmet"/> or <see cref="RealBody.FullFaceHelmet"/>.</summary>
    public int Helmet { get; init; }
    public Color HelmetColour { get; init; }
    /// <summary><see cref="RealBody.NoCollar"/>, a folded or a standing one, or a hood lying on the back.</summary>
    public int Collar { get; init; }
    public Color CollarColour { get; init; }
    public string Shoe { get; init; }
    public bool Body { get; init; }
    public bool Head { get; init; }
    public bool Legs { get; init; }
    /// <summary>The face's genome (<see cref="Face.FaceGenome.Code"/>).</summary>
    public int GenomeLow { get; init; }
    public int GenomeHigh { get; init; }
    /// <summary>How old the face is: 0 in its twenties, 0.5 around fifty, 1 past seventy.</summary>
    public float Age { get; init; }
    /// <summary>The finest level built: 0 a figure's nearest, 1 the light style's, 2 only the farthest.</summary>
    public int Level { get; init; }
    public GripId GripL { get; init; }
    public GripId GripR { get; init; }
    public bool Point { get; init; }
}

/// <summary>
/// The realistic styles' figure (#309, docs/notes/avatar/realistic-people.md): a scanned-topology human body fitted to the game's own rest rig
/// (<see cref="RealPack"/>), dressed by cutting its clothes out of it: each garment is the body's surface inside the garment's edges, pushed out
/// and hung from what carries it, with a turned hem. Built once a look, at rest; the bones move it from then on. No engine call in here.
/// </summary>
public sealed partial class RealBody
{
    // the rig's joints at rest (HumanMeshBuilder's standing figure), the +X side
    internal static readonly Vector3 Shoulder = new(0.180f, 1.445f, 0f), Elbow = new(0.205f, 1.175f, 0.015f), Wrist = new(0.215f, 0.930f, 0.030f),
        Hip = new(0.090f, 0.935f, 0f), Knee = new(0.095f, 0.500f, 0.010f), Ankle = new(0.098f, 0.085f, 0f);
    private static readonly float[] SpineY = [0.880f, 0.965f, 1.090f, 1.345f, 1.525f];
    public const float HeadBase = 1.590f;

    // the figure's bones (HumanMeshBuilder.Skin.cs), checked there
    public const int Trunk0 = 1, ArmL = 18, ArmR = 22, LegL = 26, LegR = 30, HeadBone = 34, NeckBone = 35;

    private const int WTrunk = 0, WNeck = 1, WArm = 2, WLeg = 3, WHand = 4, WFoot = 5, WFace = 6;

    private readonly RealPack _pack;
    private readonly int _n;
    private readonly Vector3[][] _pos = new Vector3[5][], _nrm = new Vector3[5][];
    private readonly int[][] _tri = new int[3][];
    private readonly Vector2[] _uv;
    private readonly float[] _w;
    private readonly bool[] _inner;
    private readonly int[] _weld;
    private readonly Vector3[] _ident;
    private readonly int _idents;
    private readonly Vector2[] _finger;
    private readonly Vector3[] _joints;
    private readonly Bones4[] _bones;
    private readonly float[] _side;
    private readonly int[] _morphCol;
    /// <summary>The face's moves: column major, 9 rows a column; column 0 moves nothing. For the shader's texture.</summary>
    public readonly List<Vector3> Morphs = new();
    public const int MorphRows = 9;
    public readonly string[] HairNames;

    private sealed class Part
    {
        public int[][] Tri = null!;
        public Vector3[][] Pos = null!, Nrm = null!;   // the woman's, the man's
        public Vector2[] UV = null!;
        public Vector3[] Ident = null!;
        public int Col;
    }

    private readonly Part _eyeL, _eyeR, _teeth, _lash;
    private readonly Dictionary<string, Part> _hair = new();

    private sealed class ShoeMesh
    {
        public int[][] Tri = null!;
        public Vector3[] Pos = null!, Nrm = null!;
        public float[] Lum = null!;
        public Bones4[] Bones = null!;
        /// <summary>Which vertices are the sock in it, and the top of the shoe without.</summary>
        public bool[] Sock = null!;
        public float Top, Rim;
        /// <summary>How far it is from the shin's axis at the leg grid's rows, for the trouser leg over it.</summary>
        public float[,] Round = null!;
        /// <summary>Each vertex on the foot: metres across from its middle line, share along it from the heel to the toe (the shader's seams and laces).</summary>
        public Vector2[] Foot = null!;
        /// <summary>How far it stands out from the shin's axis, by height (<see cref="Step"/> each) and direction: what a hem comes to rest on.</summary>
        public float[,] Out = null!;
        public const float Step = 0.005f;
        public const int Steps = 40;

        /// <summary>How far out the shoe is at a point beside the right shin's foot (<paramref name="d"/> from the ankle's axis).</summary>
        public float OutAt(float y, Vector2 d)
        {
            int r = Mathf.RoundToInt(y / Step);
            if (r < 0 || r >= Steps) return 0f;
            float a = Mathf.PosMod(d.Angle() / Mathf.Tau, 1f) * Grid.Round;
            int i = (int)a % Grid.Round;
            return Mathf.Lerp(Out[r, i], Out[r, (i + 1) % Grid.Round], a - Mathf.Floor(a));
        }
    }

    private Vector3 _ankle;   // the right one

    /// <summary>The shoes as the shader draws them (real_person.gdshaderinc's RP_SHOE), in its order.</summary>
    private static readonly string[] ShoeKinds = { "sneaker", "leather", "maryjane", "combat", "platform" };

    // the seams' coordinates and the shoe's outline round the ankle, both feet alike (the left one mirrored)
    private static void Measure(ShoeMesh s, Vector3 ankle)
    {
        var right = Enumerable.Range(0, s.Pos.Length).Where(i => s.Pos[i].X > 0f && s.Pos[i].Y < 0.06f && !s.Sock[i]).Select(i => s.Pos[i]).ToArray();
        float heel = right.Min(p => p.Z), toe = right.Max(p => p.Z);
        float Mid(Func<Vector3, bool> of) { var q = right.Where(of); return (q.Min(p => p.X) + q.Max(p => p.X)) * 0.5f; }
        float back = Mid(p => p.Z < heel + 0.05f), front = Mid(p => p.Z > toe - 0.06f);
        s.Foot = s.Pos.Select(p =>
        {
            float t = (p.Z - heel) / (toe - heel);
            return new Vector2(Mathf.Abs(p.X) - Mathf.Lerp(back, front, t), t);
        }).ToArray();
        s.Out = new float[ShoeMesh.Steps, Grid.Round];
        var tri = s.Tri[0];
        for (int i = 0; i < tri.Length; i += 3)
        {
            if (s.Sock[tri[i]] || s.Pos[tri[i]].X < 0f) continue;
            // (its triangles are a centimetre wide: points on them are close enough)
            for (int u = 0; u <= 6; u++)
                for (int v = 0; u + v <= 6; v++)
                {
                    var p = (s.Pos[tri[i]] * u + s.Pos[tri[i + 1]] * v + s.Pos[tri[i + 2]] * (6 - u - v)) / 6f;
                    int r = Mathf.RoundToInt(p.Y / ShoeMesh.Step);
                    if (r < 0 || r >= ShoeMesh.Steps) continue;
                    var d = new Vector2(p.X - ankle.X, p.Z - ankle.Z);
                    int a = Mathf.RoundToInt(Mathf.PosMod(d.Angle() / Mathf.Tau, 1f) * Grid.Round) % Grid.Round;
                    s.Out[r, a] = Mathf.Max(s.Out[r, a], d.Length());
                }
        }
        // no gap between the samples, and no step a hem would follow
        for (int pass = 0; pass < 2; pass++)
        {
            var o = (float[,])s.Out.Clone();
            for (int r = 0; r < ShoeMesh.Steps; r++)
                for (int a = 0; a < Grid.Round; a++)
                {
                    float x = o[r, (a + 1) % Grid.Round], y = o[r, (a + Grid.Round - 1) % Grid.Round];
                    s.Out[r, a] = Mathf.Max(o[r, a], (x + y) * 0.5f);
                }
        }
    }

    private readonly Dictionary<string, ShoeMesh> _shoes = new();

    public RealBody(RealPack pack)
    {
        _pack = pack;
        _uv = Upright(pack.Pairs("body.uv"));
        _n = _uv.Length;
        var p = pack.Points("body.pos");
        var q = pack.Points("body.nrm");
        for (int b = 0; b < 5; b++) (_pos[b], _nrm[b]) = (p[(b * _n)..((b + 1) * _n)], q[(b * _n)..((b + 1) * _n)]);
        for (int i = 0; i < 3; i++) _tri[i] = OrientedWhole(pack.Ints($"body.tri{i}"), _pos[2], _nrm[2]);
        _w = pack.Floats("body.w");
        // (the mouth's lining is painted just below the face's own part of the sheet)
        _inner = pack.Floats("body.inner").Select((x, i) => x > 0f || _w[i * 7 + WFace] > 0.9f && _uv[i].Y > 1.02f).ToArray();
        _ident = pack.Points("body.ident");
        _idents = _ident.Length / _n;
        _finger = pack.Pairs("body.finger");
        _joints = pack.Points("hand.joints");
        _weld = new int[_n];
        var first = new Dictionary<Vector3, int>();
        for (int i = 0; i < _n; i++) _weld[i] = first.TryGetValue(_pos[0][i], out int at) ? at : first[_pos[0][i]] = i;
        _side = Sides();
        _bones = new Bones4[_n];
        var soft = Softened();
        for (int i = 0; i < _n; i++) _bones[i] = Weigh(_pos[2][i], soft.AsSpan(i * 7, 7), _side[i]);

        for (int r = 0; r < MorphRows; r++) Morphs.Add(Vector3.Zero);
        _morphCol = Columns(pack.Points("body.morph"), _n);
        _eyeL = Card("eye_l", false); _eyeR = Card("eye_r", false); _teeth = Card("teeth", false);
        _lash = Card("lash", true);
        HairNames = pack.Names("hair.names");
    }

    /// <summary>
    /// Which leg (−1 the left one, +1 the right) each vertex is on, by what hangs together below the crotch: thighs touch and pass the
    /// middle a little, and by their place alone those would go with the other leg.
    /// </summary>
    private float[] Sides()
    {
        var part = new int[_n];
        for (int i = 0; i < _n; i++) part[i] = i;
        int Root(int v) { while (part[v] != v) v = part[v] = part[part[v]]; return v; }
        bool On(int v) => _pos[2][v].Y < 0.875f && _w[v * 7 + WLeg] + _w[v * 7 + WFoot] > 0.3f;
        for (int i = 0; i < _n; i++) part[Root(i)] = Root(_weld[i]);
        var t = _tri[0];
        for (int i = 0; i < t.Length; i += 3)
        {
            if (!On(t[i]) || !On(t[i + 1]) || !On(t[i + 2])) continue;
            part[Root(t[i + 1])] = Root(t[i]);
            part[Root(t[i + 2])] = Root(t[i]);
        }
        var sum = new float[_n];
        for (int i = 0; i < _n; i++) sum[Root(i)] += _pos[2][i].X;
        var o = new float[_n];
        for (int i = 0; i < _n; i++) o[i] = (On(i) ? sum[Root(i)] : _pos[2][i].X) < 0f ? -1f : 1f;
        return o;
    }

    /// <summary>The parts' weights with the armpit's evened out, so a raised arm draws the side out instead of tearing it.</summary>
    private float[] Softened()
    {
        var o = (float[])_w.Clone();
        var sum = new float[_n * 7];
        var count = new int[_n];
        var t = _tri[0];
        for (int round = 0; round < 8; round++)
        {
            Array.Clear(sum);
            Array.Clear(count);
            for (int i = 0; i < t.Length; i++)
            {
                int a = _weld[t[i]], b = _weld[t[i % 3 == 2 ? i - 2 : i + 1]];
                for (int c = 0; c < 7; c++) { sum[a * 7 + c] += o[b * 7 + c]; sum[b * 7 + c] += o[a * 7 + c]; }
                count[a]++;
                count[b]++;
            }
            for (int i = 0; i < _n; i++)
            {
                var p = _pos[2][i];
                int w = _weld[i];
                float share = 0.6f * Mathf.SmoothStep(0.09f, 0.13f, Mathf.Abs(p.X)) * Mathf.SmoothStep(1.20f, 1.28f, p.Y) * Mathf.SmoothStep(0.26f, 0.22f, Mathf.Abs(p.X));
                if (share <= 0f || count[w] == 0) continue;
                for (int c = 0; c < 7; c++) o[i * 7 + c] = Mathf.Lerp(o[i * 7 + c], sum[w * 7 + c] / count[w], share);
            }
        }
        return o;
    }

    // the pack counts a picture's rows from the bottom, a texture from the top
    private static Vector2[] Upright(Vector2[] uv)
    {
        for (int i = 0; i < uv.Length; i++) uv[i].Y = 1f - uv[i].Y;
        return uv;
    }

    // a column for each vertex something moves; the still ones share column 0
    private int[] Columns(Vector3[] rows, int n)
    {
        var col = new int[n];
        for (int i = 0; i < n; i++)
        {
            float most = 0f;
            for (int r = 0; r < MorphRows; r++) most = Mathf.Max(most, rows[r * n + i].LengthSquared());
            if (most < 1e-9f) continue;
            col[i] = Morphs.Count / MorphRows;
            for (int r = 0; r < MorphRows; r++) Morphs.Add(rows[r * n + i]);
        }
        return col;
    }

    private Part Card(string name, bool moves)
    {
        var pos = new[] { _pack.Points(name + ".pos.f"), _pack.Points(name + ".pos.m") };
        var nrm = new[] { _pack.Points(name + ".nrm.f"), _pack.Points(name + ".nrm.m") };
        var tri = _pack.Has(name + ".tri0")
            ? Enumerable.Range(0, 3).Select(i => _pack.Has($"{name}.tri{i}") ? Oriented(_pack.Ints($"{name}.tri{i}"), pos[1], nrm[1]) : []).ToArray()
            : [Oriented(_pack.Ints(name + ".tri"), pos[1], nrm[1])];
        var o = new Part
        {
            Tri = tri, Pos = pos, Nrm = nrm, UV = _pack.Has(name + ".uv") ? Upright(_pack.Pairs(name + ".uv")) : new Vector2[pos[0].Length],
            Ident = _pack.Points(name + ".ident"), Col = Morphs.Count / MorphRows,
        };
        if (moves)
        {
            var rows = _pack.Points(name + ".morph");
            int n = pos[0].Length;
            for (int i = 0; i < n; i++)
                for (int r = 0; r < MorphRows; r++) Morphs.Add(rows[r * n + i]);
        }
        return o;
    }

    private Part HairOf(string name)
    {
        lock (_hair)
            return _hair.TryGetValue(name, out var h) ? h : _hair[name] = Card("hair." + name, false);
    }

    private ShoeMesh ShoeOf(string name)
    {
        lock (_shoes)
        {
            if (_shoes.TryGetValue(name, out var s)) return s;
            var pos = _pack.Points($"shoe.{name}.pos");
            var nrm = _pack.Points($"shoe.{name}.nrm");
            s = new ShoeMesh
            {
                Pos = pos, Nrm = nrm, Lum = _pack.Floats($"shoe.{name}.lum"),
                Tri = Enumerable.Range(0, 3).Select(i => Oriented(_pack.Ints($"shoe.{name}.tri{i}"), pos, nrm)).ToArray(),
                Bones = pos.Select(p =>
                {
                    int leg = p.X < 0f ? LegL : LegR;
                    float up = Mathf.SmoothStep(0.085f, 0.15f, p.Y);
                    var b = new Bones4();
                    b.Add(leg + 3, 1f - up);
                    b.Add(leg + 2, up);
                    return b.Normalised();
                }).ToArray(),
                Top = pos.Max(p => p.Y),
            };
            s.Sock = SockOf(pos, s.Tri[0]);
            s.Rim = Enumerable.Range(0, pos.Length).Where(i => !s.Sock[i]).Max(i => pos[i].Y);
            _ankle = AxisAt(Region.Leg, 2f, 1f).Item1;
            Measure(s, _ankle);
            s.Round = new float[LegRows, Grid.Round];
            Span<float> ring = stackalloc float[Grid.Round];
            for (int r = 0; r < LegRows; r++)
            {
                float at = 2f * r / (LegRows - 1);
                if (at < 1.4f || at > 2.01f) continue;
                var (c, d, o, f) = AxisAt(Region.Leg, at, 1f);
                Slice(pos, s.Tri[1], v => pos[v].X > 0f, c, d, o, f, ring);
                for (int a = 0; a < Grid.Round; a++) s.Round[r, a] = ring[a];
            }
            return _shoes[name] = s;
        }
    }

    // the sock is a piece of its own in the shoe's mesh: one that starts over the sole and goes up the shin
    private static bool[] SockOf(Vector3[] pos, int[] tri)
    {
        var at = new Dictionary<Vector3I, int>();
        var root = new int[pos.Length];
        for (int i = 0; i < pos.Length; i++)
        {
            var key = (Vector3I)(pos[i] * 1e5f).Round();
            root[i] = at.TryGetValue(key, out int j) ? j : at[key] = i;
        }
        int Find(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
        for (int i = 0; i < tri.Length; i += 3) { root[Find(tri[i])] = Find(tri[i + 1]); root[Find(tri[i + 1])] = Find(tri[i + 2]); }
        var span = new Dictionary<int, (float Lo, float Hi)>();
        for (int i = 0; i < pos.Length; i++)
        {
            int r = Find(i);
            var (lo, hi) = span.TryGetValue(r, out var q) ? q : (9f, 0f);
            span[r] = (Mathf.Min(lo, pos[i].Y), Mathf.Max(hi, pos[i].Y));
        }
        return Enumerable.Range(0, pos.Length).Select(i => span[Find(i)] is { Lo: > 0.05f, Hi: > 0.2f and < 0.3f }).ToArray();
    }

    // Godot's front is clockwise from outside: the cross product points in
    private static int[] Oriented(int[] t, Vector3[] p, Vector3[] n)
    {
        for (int i = 0; i < t.Length; i += 3)
        {
            var c = (p[t[i + 1]] - p[t[i]]).Cross(p[t[i + 2]] - p[t[i]]);
            if (c.Dot(n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) > 0f) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
        }
        return t;
    }

    /// <summary>
    /// The same for a closed body, all its triangles alike as most of them say: a sliver of a coarse level can lie against its corners'
    /// normals, and turned by itself it was a hole (a slit in the shorts, #309).
    /// </summary>
    private static int[] OrientedWhole(int[] t, Vector3[] p, Vector3[] n)
    {
        float most = 0f;
        for (int i = 0; i < t.Length; i += 3)
            most += (p[t[i + 1]] - p[t[i]]).Cross(p[t[i + 2]] - p[t[i]]).Dot(n[t[i]] + n[t[i + 1]] + n[t[i + 2]]);
        if (most > 0f)
            for (int i = 0; i < t.Length; i += 3) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
        return t;
    }

    // ---- where a point is along the body ----------------------------------------------------------------------------------

    /// <summary>The spine's place (0 crotch … 4 neck) at a height, carried on past both ends.</summary>
    private static float SpineAt(float y)
    {
        int i = 0;
        while (i < 3 && y > SpineY[i + 1]) i++;
        return i + (y - SpineY[i]) / (SpineY[i + 1] - SpineY[i]);
    }

    public static float SpineHeight(float s)
    {
        int i = Mathf.Clamp((int)s, 0, 3);
        return Mathf.Lerp(SpineY[i], SpineY[i + 1], s - i);
    }

    private static Vector3 Sided(Vector3 p, float side) => new(p.X * side, p.Y, p.Z);

    /// <summary>A point's place along a limb: 0 the root, 1 the joint, 2 the end, carried on past both.</summary>
    private static float LimbAt(Vector3 p, Vector3 root, Vector3 joint, Vector3 end)
    {
        var a = joint - root;
        var b = end - joint;
        float la = a.Length(), lb = b.Length();
        a /= la; b /= lb;
        return (p - joint).Dot((a + b).Normalized()) < 0f ? (p - root).Dot(a) / la : 1f + (p - joint).Dot(b) / lb;
    }

    /// <summary>The bones of a point on an arm's or a leg's cloth, bending at the joint as the sleeve does: for what is laid over it.</summary>
    public static Bones4 LimbBones(Vector3 p, bool arm)
    {
        Span<float> w = stackalloc float[7];
        w[arm ? WArm : WLeg] = 1f;
        return Weigh(p, w, p.X < 0f ? -1f : 1f);
    }

    private static Bones4 Weigh(Vector3 p, ReadOnlySpan<float> w, float side)
    {
        var o = new Bones4();
        void Trunk(ref Bones4 b, float k)
        {
            float q = Mathf.Clamp(SpineAt(p.Y), 0f, 4f) * 4f;
            int s = Mathf.Min((int)q, 15);
            b.Add(Trunk0 + s, k * (1f - (q - s)));
            b.Add(Trunk0 + s + 1, k * (q - s));
        }
        static void Limb(ref Bones4 b, float k, float d, float reach, int first)
        {
            // the upper bone, the joint's own ring, the lower bone
            float t = Mathf.Clamp(d / reach, -1f, 1f);
            float ring = 1f - Mathf.Abs(t);
            ring *= 0.8f;
            float low = t > 0f ? 1f - ring : (1f - ring) * Mathf.SmoothStep(-0.25f, 0.25f, t);
            if (t < -0.25f) low = 0f;
            else if (t > 0.25f) low = 1f - ring;
            b.Add(first + 1, k * ring);
            b.Add(first + 2, k * low);
            b.Add(first, k * (1f - ring - low));
        }
        bool left = side < 0f;
        if (w[WTrunk] > 0f) Trunk(ref o, w[WTrunk]);
        // the neck: its base goes with the trunk, its top with the head
        if (w[WNeck] > 0f)
        {
            float h = Mathf.Clamp((p.Y - 1.485f) / 0.10f, 0f, 1f);
            Trunk(ref o, w[WNeck] * (1f - h) * 0.6f);
            o.Add(NeckBone, w[WNeck] * (h + (1f - h) * 0.4f) * (1f - 0.6f * h));
            o.Add(HeadBone, w[WNeck] * h * 0.6f);
        }
        if (w[WFace] > 0f) o.Add(HeadBone, w[WFace]);
        if (w[WArm] > 0f)
        {
            Vector3 s = Sided(Shoulder, side), e = Sided(Elbow, side), r = Sided(Wrist, side);
            Limb(ref o, w[WArm], (p - e).Dot(((e - s).Normalized() + (r - e).Normalized()).Normalized()), 0.055f, left ? ArmL : ArmR);
        }
        if (w[WHand] > 0f) o.Add((left ? ArmL : ArmR) + 3, w[WHand]);
        if (w[WLeg] > 0f)
        {
            Vector3 s = Sided(Hip, side), e = Sided(Knee, side), r = Sided(Ankle, side);
            Limb(ref o, w[WLeg], (p - e).Dot(((e - s).Normalized() + (r - e).Normalized()).Normalized()), 0.075f, left ? LegL : LegR);
        }
        if (w[WFoot] > 0f) o.Add((left ? LegL : LegR) + 3, w[WFoot]);
        return o.Normalised();
    }

    // ---- one figure ----------------------------------------------------------------------------------------------------------

    /// <summary>Everything one build of a figure works on.</summary>
    private sealed class Work
    {
        public RealSpec S;
        public RealMesh M = null!;
        public Vector3[] P = null!, Nor = null!;
        /// <summary>The largest of the garments' inside distances at each vertex: where it is well over 0 the skin is hidden.</summary>
        public float[] Hidden = null!;
        public float[] ArmT = null!, LegT = null!;
        public Grid Trunk = null!, Arm = null!, Leg = null!;
    }

    /// <summary>A build's naked body with its hands as a look holds them, and the rings round it: the same for every look of that build.</summary>
    private sealed class Naked
    {
        public Vector3[] P = null!, Nor = null!;
        public float[] ArmT = null!, LegT = null!;
        public float[,] Trunk = null!, Arm = null!, Leg = null!;
        public float Neck;
    }

    private readonly Dictionary<(int, GripId, GripId, bool), Naked> _naked = new();

    private Naked NakedOf(int build, GripId left, GripId right, bool point)
    {
        lock (_naked)
        {
            if (_naked.TryGetValue((build, left, right, point), out var o)) return o;
            o = new Naked { P = (Vector3[])_pos[build].Clone(), Nor = (Vector3[])_nrm[build].Clone(), ArmT = new float[_n], LegT = new float[_n] };
            var head = _pos[build < 2 ? 0 : 2];
            for (int i = 0; i < _n; i++)
            {
                o.P[i] = o.P[i].Lerp(head[i], Mathf.Clamp(_w[i * 7 + WFace], 0f, 1f));
                float side = _side[i];
                // touching thighs press against each other, they do not pass
                if (_w[i * 7 + WLeg] > 0.5f && o.P[i].Y < 0.86f) o.P[i].X = side * Mathf.Max(side * o.P[i].X, 0.0005f);
                o.ArmT[i] = LimbAt(o.P[i], Sided(Shoulder, side), Sided(Elbow, side), Sided(Wrist, side));
                o.LegT[i] = LimbAt(o.P[i], Sided(Hip, side), Sided(Knee, side), Sided(Ankle, side));
            }
            o.Trunk = Slices(o.P, Region.Trunk);
            o.Arm = Slices(o.P, Region.Arm);
            o.Leg = Slices(o.P, Region.Leg);
            Hands(o.P, o.Nor, build, left, right, point);
            var r = new float[24];
            Slice(o.P, Only(_tri[1], t => _w[t * 7 + WNeck] + _w[t * 7 + WFace] > 0.3f && o.P[t].Y < 1.585f), null, new Vector3(0f, 1.535f, 0f), Vector3.Up, Vector3.Right, Vector3.Back, r);
            o.Neck = r.Max() * 0.9f;
            return _naked[(build, left, right, point)] = o;
        }
    }

    /// <summary>Set while the grip check builds a figure: <see cref="RealMesh.HandPart"/> is filled.</summary>
    [ThreadStatic] public static bool LabelHands;

    /// <summary>Notes which part of a hand mesh vertex <paramref name="at"/>, made from body vertex <paramref name="v"/>, is on.</summary>
    private int Labelled(RealMesh m, int at, int v)
    {
        if (m.HandPart is not { } parts) return at;
        int f = (int)Mathf.Round(_finger[v].X);
        if (f >= 0) parts[at] = f % 5 == 0 ? 5 : f % 5;
        else if (_w[v * 7 + WHand] > 0.3f) parts[at] = 0;   // (wherever the hand's bone can lead: the check asks after every triangle of it)
        return at;
    }

    public RealMesh Make(in RealSpec s)
    {
        var m = new RealMesh { HandPart = LabelHands ? new() : null };
        int build = Mathf.Clamp(s.Build, 0, 4), sex = build < 2 ? 0 : 1;
        var naked = NakedOf(build, s.GripL, s.GripR, s.Point);
        var k = new Work
        {
            S = s, M = m, Hidden = new float[_n], ArmT = naked.ArmT, LegT = naked.LegT, P = (Vector3[])naked.P.Clone(), Nor = naked.Nor,
            Trunk = GridOf(Region.Trunk, naked.Trunk), Arm = GridOf(Region.Arm, naked.Arm), Leg = GridOf(Region.Leg, naked.Leg),
        };
        var who = Who(s);
        Array.Fill(k.Hidden, -1f);
        if (s.Head)
        {
            for (int i = 0; i < _n; i++)
                if (_w[i * 7 + WFace] > 0f) k.P[i] += Moved(_ident, _n, i, who);
            k.Nor = Reshaded(naked, k.P);
        }
        if (s.Body) Dress(k);
        Skin(k, who);
        m.Form = FormOf(k);
        m.Form.Neck = naked.Neck;
        if (s.Body && s.Collar != NoCollar) Collar(k);
        if (s.Head && !s.Covered) HeadParts(k, sex, who);
        if (s.Head && s.Helmet != NoHelmet) Helmet(k);
        return m;
    }

    /// <summary>
    /// The normals of a head of its own shape: the finest sculpture's, turned by as much as this shape turns the mesh's own. With the mean head's
    /// every nose and cheek was lit alike (#309).
    /// </summary>
    private Vector3[] Reshaded(Naked naked, Vector3[] now)
    {
        var o = (Vector3[])naked.Nor.Clone();
        var turn = new Vector3[_n * 2];
        var t = _tri[0];
        for (int i = 0; i < t.Length; i += 3)
        {
            int a = t[i], b = t[i + 1], c = t[i + 2];
            if (_w[a * 7 + WFace] <= 0f && _w[b * 7 + WFace] <= 0f && _w[c * 7 + WFace] <= 0f) continue;
            for (int k = 0; k < 2; k++)
            {
                var p = k == 0 ? naked.P : now;
                // Godot's winding: the cross product points in
                var n = (p[c] - p[a]).Cross(p[b] - p[a]);
                turn[_weld[a] * 2 + k] += n; turn[_weld[b] * 2 + k] += n; turn[_weld[c] * 2 + k] += n;
            }
        }
        for (int i = 0; i < _n; i++)
        {
            float f = _w[i * 7 + WFace];
            Vector3 was = turn[_weld[i] * 2], to = turn[_weld[i] * 2 + 1];
            if (f <= 0f || was.LengthSquared() < 1e-16f || to.LengthSquared() < 1e-16f) continue;
            o[i] = (o[i].Normalized() + (to.Normalized() - was.Normalized()) * Mathf.Min(f, 1f)).Normalized();
        }
        return o;
    }

    // how much of each identity row this head has: from the skin's tone and the face's own number
    private float[] Who(in RealSpec s)
    {
        var o = new float[_idents];
        uint h = (uint)s.GenomeLow * 2654435761u ^ (uint)(s.GenomeHigh & ~0xF00000) * 2246822519u ^ (uint)s.Hair.ToRgba32() * 40503u;
        float Next()
        {
            h ^= h << 13; h ^= h >> 17; h ^= h << 5;
            return (h >> 8) / 16777216f * 2f - 1f;
        }
        Next(); Next();
        float lum = s.Skin.SrgbToLinear().Luminance;
        float dark = Mathf.SmoothStep(0.30f, 0.12f, lum);
        float some = Next();
        // (an even share is the mean head)
        float african = dark * 0.95f, asian = (1f - dark) * (some > AsianFrom ? 0.85f : 0.1f) * Mathf.SmoothStep(0.10f, 0.3f, lum);
        float european = Mathf.Max(0f, 1f - african - asian);
        (o[0], o[1], o[2]) = (african, asian, european);
        bool man = s.Build >= 2;
        // (small amounts each: a face is told from another by many small things, and one large one is a caricature)
        o[3] = Next() * 0.55f;                                  // the nose: broad, long, humped
        o[4] = Next() * 0.5f - 0.1f;
        o[5] = Next() * 0.5f + (man ? 0.1f : -0.15f);
        o[6] = Next() * 0.35f + (man ? 0.15f : -0.15f);         // the chin
        o[7] = Next() * 0.25f;
        o[8] = Next() * 0.5f;                                   // cheeks
        o[9] = Next() * 0.35f + (s.Build == 4 ? 0.4f : s.Build == 3 ? -0.2f : 0f);
        o[10] = Next() * 0.5f;                                  // the mouth
        o[11] = Next() * 0.45f + dark * 0.2f;
        o[12] = Next() * 0.4f + (man ? 0.45f : 0.75f) - 0.2f * s.Age;   // (the mean head's eyes are a little small)
        o[13] = Next() * 0.25f;
        o[14] = Mathf.Max(0f, Next()) * 0.15f + 0.35f * s.Age;
        if (o.Length < 35) return o;
        // the outline: one of five, a little of a second (0 an even head)
        int shape = (int)((Next() * 0.5f + 0.5f) * 4.999f);
        if (shape < 3) o[16 + shape] = 0.24f + 0.16f * Next();
        o[34] = -0.12f + (shape == 3 ? 0.15f : Next() * 0.08f);
        o[15] = 0.45f * s.Age;                                  // years: what they do to the whole head, the lids and the corners of the mouth
        o[19] = Next() * 0.2f;                                  // the jaw and the chin
        o[20] = Next() * 0.3f + (man ? 0.15f : -0.2f);
        o[21] = Next() * 0.35f;
        o[22] = Next() * 0.45f;                                 // cheekbones
        o[23] = Next() * 0.3f;                                  // the nose again: its wings, tip, bridge, how far it stands out
        o[24] = Next() * 0.35f - 0.15f * s.Age;
        o[25] = Next() * 0.35f;
        o[26] = Next() * 0.25f - 0.1f;
        o[27] = Next() * 0.35f;                                 // the eyes: their tilt, the fold over them, how far apart
        o[28] = Next() * 0.25f - 0.15f + 0.5f * s.Age;
        o[29] = Next() * 0.3f;
        o[30] = Mathf.Max(0f, Next()) * 0.25f + 0.6f * s.Age;
        o[31] = Mathf.Max(0f, Next()) * 0.2f + 0.7f * s.Age;
        o[32] = Next() * 0.3f;
        o[33] = -0.45f + Next() * 0.15f + 0.25f * s.Age;        // (the mean mouth's corners hang)
        return o;
    }

    /// <summary>The pack's face pictures (<see cref="SkinPicture"/>): the shader's <c>real_face_mean</c> has as many.</summary>
    public const int FacePictures = 12;

    private const float AsianFrom = 0.45f;

    /// <summary>
    /// The face's picture (build_people.py's FACES): a woman's or a man's, pale, dark or asian as the head's own shape is, young or in middle age.
    /// </summary>
    private int SkinPicture(in RealSpec s, float[] who)
    {
        int kind = who[0] > 0.45f ? 1 : who[1] > 0.5f ? 2 : 0;
        return (s.Age > 0.35f ? 6 : 0) + kind * 2 + (s.Build < 2 ? 0 : 1);
    }

    /// <summary>
    /// What the shader draws of a face that no vertex carries, in its second UV: the hair's colour (8 bits a channel, linear's square root), and the
    /// genome's high half with its drawn-only bits given over: 2-3 and 12 the brow's shape, 13-15 the age in sevenths (rp_age), the rest as it was.
    /// </summary>
    private static Vector2 FaceCode(in RealSpec s, Color hair)
    {
        static int Q(float c) => Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(Mathf.Max(c, 0f)) * 255f), 0, 255);
        int brow = (int)(((uint)s.GenomeLow * 2654435761u ^ (uint)(s.GenomeHigh & 0xFF0)) * 2246822519u >> 30) + (s.Build < 2 ? 0 : 4);
        int age = Mathf.RoundToInt(Mathf.Clamp(s.Age, 0f, 1f) * 7f);
        int high = s.GenomeHigh & ~0xF00C | (brow & 3) << 2 | (brow >> 2) << 12 | age << 13;
        return new Vector2(Q(hair.R) << 16 | Q(hair.G) << 8 | Q(hair.B), high);
    }

    private static Vector3 Moved(Vector3[] rows, int n, int i, float[] who)
    {
        var o = Vector3.Zero;
        for (int r = 0; r < who.Length; r++) o += rows[r * n + i] * who[r];
        return o;
    }

    // ---- the skin that shows ----------------------------------------------------------------------------------------------------

    private static readonly Color Gum = new(0.20f, 0.035f, 0.035f);

    private void Skin(Work k, float[] who)
    {
        var s = k.S;
        var m = k.M;
        var map = new int[_n];
        Array.Fill(map, -1);
        var skin = s.Skin.SrgbToLinear();
        skin.A = 1f;
        var hair = s.Hair.SrgbToLinear();
        var scalp = s.HairName is { } name && !s.Covered ? Rooted(name, s.Build < 2 ? 0 : 1) : null;
        int layer = SkinPicture(s, who);
        var code = FaceCode(s, hair);
        float mouthTop = Placed(_teeth, s.Build < 2 ? 0 : 1, who).Max(p => p.Y) + 0.02f;   // (the eyes' sockets are inside too)
        for (int lod = s.Level; lod < 3; lod++)
        {
            var t = _tri[lod];
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = t[i], b = t[i + 1], c = t[i + 2];
                if (Mathf.Min(k.Hidden[a], Mathf.Min(k.Hidden[b], k.Hidden[c])) > 0.03f) continue;
                bool onHead = _w[a * 7 + WFace] + _w[b * 7 + WFace] + _w[c * 7 + WFace] > 1.5f;
                float neck = (_w[a * 7 + WNeck] + _w[b * 7 + WNeck] + _w[c * 7 + WNeck]) / 3f;
                if (onHead || neck > 0.5f ? !s.Head || onHead && s.Covered : !s.Body) continue;
                if (s.HideTo > 0f && Veiled(a) && Veiled(b) && Veiled(c)) continue;
                if (!s.Legs && _w[a * 7 + WLeg] + _w[a * 7 + WFoot] > 0.6f) continue;
                m.Tri[lod].Add(Corner(a)); m.Tri[lod].Add(Corner(b)); m.Tri[lod].Add(Corner(c));
            }
        }

        bool Veiled(int v) => _w[v * 7 + WLeg] > 0.5f && k.P[v].Y < 0.86f && k.LegT[v] < s.HideTo;

        int Corner(int v)
        {
            if (map[v] >= 0) return map[v];
            float f = _w[v * 7 + WFace] + _w[v * 7 + WNeck];
            var uv = _uv[v];
            if (_inner[v] && k.P[v].Y < mouthTop)
            {
                // the mouth's lining moves with the jaw like the lip it hangs on, or it is torn across the opening. Its mark: a hair share below nothing
                var (mark, n) = MoveMark(_morphCol[v], k.Nor[v], -1f);
                return map[v] = m.Add(k.P[v], n, skin, RealKind.Face, mark, _bones[v], new Vector2(0.787f + layer * 2f, 0.512f), code);
            }
            if (_inner[v]) return map[v] = m.Add(k.P[v], k.Nor[v], Gum, RealKind.Mouth, default, _bones[v]);
            if (f > 0.02f && uv.X > -0.02f && uv.X < 1.02f && uv.Y > -0.02f && uv.Y < 1.02f)
            {
                // how much hair grows there rides along: the shader ends it in strands
                var (mark, n) = MoveMark(_morphCol[v], k.Nor[v], scalp == null ? 0f : Mathf.Clamp(scalp[v], 0f, 1f));
                return map[v] = m.Add(k.P[v], n, skin, RealKind.Face, mark, _bones[v], new Vector2(uv.X + layer * 2f, uv.Y), code);
            }
            return map[v] = Labelled(m, m.Add(k.P[v], k.Nor[v], skin, RealKind.Skin, default, _bones[v]), v);
        }
    }

    /// <summary>A moving vertex's mark: its column, and its rest normal folded on an octahedron (author space).</summary>
    /// <summary>
    /// A moved vertex's mark: its column in the face's moves, its rest normal (an octahedron's two coordinates, 12 bits each in one number), the hair's
    /// share there; and that normal as it is read back, which the mesh takes so that both sides build the same tangent.
    /// </summary>
    private static (Vector3 Mark, Vector3 Normal) MoveMark(int col, Vector3 n, float share = 0f)
    {
        n /= Mathf.Abs(n.X) + Mathf.Abs(n.Y) + Mathf.Abs(n.Z);
        var o = new Vector2(n.X, n.Y);
        if (n.Z < 0f) o = new Vector2((1f - Mathf.Abs(n.Y)) * (n.X < 0f ? -1f : 1f), (1f - Mathf.Abs(n.X)) * (n.Y < 0f ? -1f : 1f));
        float x = Mathf.Round((o.X * 0.5f + 0.5f) * 4095f), y = Mathf.Round((o.Y * 0.5f + 0.5f) * 4095f);
        o = new Vector2(x, y) / 4095f * 2f - Vector2.One;
        var back = new Vector3(o.X, o.Y, 1f - Mathf.Abs(o.X) - Mathf.Abs(o.Y));
        if (back.Z < 0f) (back.X, back.Y) = ((1f - Mathf.Abs(o.Y)) * (o.X < 0f ? -1f : 1f), (1f - Mathf.Abs(o.X)) * (o.Y < 0f ? -1f : 1f));
        return (new Vector3(col, x * 4096f + y, share), back.Normalized());
    }

    private readonly Dictionary<(string, int), float[]> _roots = new();

    // how much hair stands over each vertex of the head: the scalp under it takes the hair's colour, or skin shows between the cards
    private float[] Rooted(string name, int sex)
    {
        lock (_roots)
        {
            if (_roots.TryGetValue((name, sex), out var o)) return o;
            var cells = new HashSet<(int, int, int)>();
            const float cell = 0.014f;
            var h = HairOf(name);
            foreach (int v in h.Tri[0])
            {
                var p = h.Pos[sex][v];
                if (p.Y > 1.60f) cells.Add(((int)Mathf.Floor(p.X / cell), (int)Mathf.Floor(p.Y / cell), (int)Mathf.Floor(p.Z / cell)));
            }
            o = new float[_n];
            var pos = _pos[sex == 0 ? 0 : 2];
            float eyes = sex == 0 ? 1.683f : 1.708f;
            for (int i = 0; i < _n; i++)
            {
                if (_w[i * 7 + WFace] < 0.5f) continue;
                var p = pos[i];
                // never on the face, whatever falls over it
                float allowed = p.Z > 0.02f ? Mathf.SmoothStep(eyes + 0.055f, eyes + 0.075f, p.Y) : Mathf.SmoothStep(1.60f, 1.64f, p.Y);
                if (allowed <= 0f || Mathf.Abs(p.X) > 0.078f && p.Y < eyes + 0.03f) continue;
                int near = 0;
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        for (int z = -1; z <= 1; z++)
                            if (cells.Contains(((int)Mathf.Floor(p.X / cell) + x, (int)Mathf.Floor(p.Y / cell) + y, (int)Mathf.Floor(p.Z / cell) + z))) near++;
                o[i] = allowed * Mathf.Clamp(near / 4f, 0f, 1f);
            }
            return _roots[(name, sex)] = o;
        }
    }

    // ---- eyes, teeth, brows, lashes, hair ------------------------------------------------------------------------------------------

    private void HeadParts(Work k, int sex, float[] who)
    {
        var s = k.S;
        var m = k.M;
        var head = Bones4.One(HeadBone);
        var iris = s.Eyes.SrgbToLinear();
        iris.A = 1f;
        var hair = s.Hair.SrgbToLinear();
        hair.A = 1f;
        var genome = FaceCode(s, hair);
        foreach (var eye in new[] { _eyeL, _eyeR })
        {
            var p = Placed(eye, sex, who);
            Vector3 lo = p[0], hi = p[0];
            foreach (var v in p) { lo = lo.Min(v); hi = hi.Max(v); }
            var c = (lo + hi) * 0.5f;
            float r = (hi.Y - lo.Y) * 0.5f;
            c.Z = hi.Z - r;
            Solid(eye, 0, 2, i => m.Add(p[i], (p[i] - c).Normalized(), iris, RealKind.Eye, (p[i] - c) / r, head, default, genome));
        }
        var teeth = Placed(_teeth, sex, who);
        Solid(_teeth, 0, 1, i => m.Add(teeth[i], _teeth.Nrm[sex][i].Normalized(), new Color(0.62f, 0.57f, 0.48f), RealKind.Mouth, new Vector3(1f, 0f, 0f), head));

        // (the brows are in the skin's own colour: rp_surface)
        MovingCard(_lash, 0f, new Color(0.012f, 0.009f, 0.008f), 0);

        if (s.HairName is { } name) Hair(k, name, sex, who, hair);

        void Solid(Part part, int from, int to, Func<int, int> add)
        {
            var map = new int[part.Pos[0].Length];
            Array.Fill(map, -1);
            for (int lod = Mathf.Max(from, s.Level); lod <= to; lod++)
                foreach (int v in part.Tri[0])
                {
                    if (map[v] < 0) map[v] = add(v);
                    m.Tri[lod].Add(map[v]);
                }
        }

        void MovingCard(Part part, float layer, Color colour, int to)
        {
            var p = Placed(part, sex, who);
            Solid(part, 0, to, i =>
            {
                // a hair's breadth off the skin
                var n = part.Nrm[sex][i].Normalized();
                var (mark, normal) = MoveMark(part.Col + i, n);
                return m.Add(p[i] + n * 0.0009f + new Vector3(0f, 0f, 0.0011f), normal, colour, RealKind.Brow, mark, head,
                    new Vector2(Mathf.Clamp(part.UV[i].X, 0f, 1f) + layer * 2f, part.UV[i].Y), genome);
            });
        }
    }

    private static Vector3[] Placed(Part part, int sex, float[] who)
    {
        int n = part.Pos[sex].Length;
        var o = new Vector3[n];
        for (int i = 0; i < n; i++) o[i] = part.Pos[sex][i] + Moved(part.Ident, n, i, who);
        return o;
    }

    private void Hair(Work k, string name, int sex, float[] who, Color colour)
    {
        var s = k.S;
        var m = k.M;
        var h = HairOf(name);
        var form = m.Form;
        var p = Placed(h, sex, who);
        int layer = Array.IndexOf(HairNames, name);
        float seat = HeadBase + form.HeadY(0.162f);
        // how thick it lies, for what is worn over it
        float side = 0f, top = 0f;
        int sides = 0;
        foreach (int v in h.Tri[^1].Length > 0 ? h.Tri[^1] : h.Tri[0])
        {
            var q = p[v];
            top = Mathf.Max(top, q.Y - HeadBase - form.Crown);
            if (Mathf.Abs(q.Y - seat) < 0.03f && Mathf.Abs(q.X) > 0.05f) { side += Mathf.Abs(q.X) - ScalpAt(form, q); sides++; }
        }
        form.HairSide = Mathf.Clamp(sides > 0 ? side / sides : 0.01f, 0.004f, 0.03f);
        form.HairTop = Mathf.Clamp(top, 0.004f, 0.04f);
        var map = new int[p.Length];
        Array.Fill(map, -1);
        var free = new float[p.Length];
        for (int lod = s.Level; lod < 3; lod++)
        {
            var t = h.Tri[lod];
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = Corner(t[i]), b = Corner(t[i + 1]), c = Corner(t[i + 2]);
                m.Tri[lod].Add(a); m.Tri[lod].Add(b); m.Tri[lod].Add(c);
                // what hangs free is seen from inside as well; what lies on the skull never is
                if (Mathf.Max(free[t[i]], Mathf.Max(free[t[i + 1]], free[t[i + 2]])) < 0.016f) continue;
                m.Tri[lod].Add(a); m.Tri[lod].Add(c); m.Tri[lod].Add(b);
            }
        }

        int Corner(int v)
        {
            if (map[v] >= 0) return map[v];
            var q = p[v];
            float scalp = ScalpAt(form, q);
            float off = new Vector2(q.X, q.Z).Length() - scalp;
            // a fringe ends over the eyes: what hangs lower in front of them is drawn up
            float front = Mathf.SmoothStep(0.030f, 0.055f, q.Z) * Mathf.SmoothStep(0.070f, 0.050f, Mathf.Abs(q.X)), brow = HeadBase + form.Eyes + 0.048f;
            if (front > 0f && q.Y < brow) q.Y = Mathf.Lerp(q.Y, brow - (brow - q.Y) * 0.22f, front);
            free[v] = q.Y < HeadBase + form.Chin + 0.05f ? 1f : off;
            if (s.UnderHat && q.Y > seat - 0.03f)
            {
                // pressed onto the skull under the band and the crown
                float press = Mathf.SmoothStep(seat - 0.03f, seat, q.Y);
                float r = new Vector2(q.X, q.Z).Length(), to = Mathf.Min(r, scalp + 0.004f);
                float f = r > 1e-4f ? Mathf.Lerp(r, to, press) / r : 1f;
                q = new Vector3(q.X * f, Mathf.Min(q.Y, HeadBase + form.Crown + 0.004f), q.Z * f);
            }
            var bones = Bones4.One(HeadBone);
            if (q.Y < 1.52f)
            {
                // long hair lies on the clothes, and goes with the shoulders more than with the head
                float sp = Mathf.Clamp(SpineAt(q.Y), 0f, 4f), a = Mathf.Atan2(q.Z, q.X);
                float r = new Vector2(q.X, q.Z).Length(), min = form.TrunkAt(Mathf.Min(sp, 3.7f), a) + 0.008f;
                float lie = Mathf.SmoothStep(1.52f, 1.44f, q.Y);
                if (r < min && r > 1e-3f) { float f = Mathf.Lerp(1f, min / r, lie); q = new Vector3(q.X * f, q.Y, q.Z * f); }
                var body = new Bones4();
                int st = Mathf.Min((int)(sp * 4f), 15);
                body.Add(Trunk0 + st, 1f - (sp * 4f - st));
                body.Add(Trunk0 + st + 1, sp * 4f - st);
                bones = Bones4.Mix(bones, body, Mathf.SmoothStep(1.52f, 1.38f, q.Y) * 0.85f);
            }
            return map[v] = m.Add(q, h.Nrm[sex][v].Normalized(), colour, RealKind.Hair, new Vector3(layer, Mathf.Clamp(off / 0.05f, 0f, 1f), 0f), bones, h.UV[v],
                FaceCode(s, colour));
        }
    }

    private static float ScalpAt(RealForm form, Vector3 p)
    {
        float row = Mathf.Clamp((p.Y - HeadBase - form.Chin) / (form.Crown - form.Chin), 0f, 1f);
        // back to the classic profile's height, which the head's rings are asked by
        float y = p.Y - HeadBase;
        y = y <= form.Eyes ? (y - form.Chin) / (form.Eyes - form.Chin) * 0.122f - 0.022f : 0.1f + (y - form.Eyes) / (form.Crown - form.Eyes) * 0.15f;
        return row >= 1f ? 0f : form.HeadAt(Mathf.Min(y, 0.25f), Mathf.Atan2(p.Z, p.X));
    }
}
