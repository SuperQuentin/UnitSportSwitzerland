using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// Accumulates flat-shaded, vertex-coloured geometry and bakes it into one <see cref="ArrayMesh"/>.
///
/// <para>
/// <b>Author facing +Z; <see cref="Build"/> emits facing −Z</b>, which is what a Godot node
/// expects. See the note there — getting this wrong does not look like a modelling mistake, it
/// looks like the vehicle is in reverse.
/// </para>
///
/// <para>
/// Everything here is built from two primitives — a tapered tube between two points, and a box.
/// A bicycle frame is tubes, a limb is a tube, a torso is a box: at this fidelity there is
/// nothing else worth having. Keeping to two primitives is also what keeps the whole avatar in
/// a single surface and therefore a single draw call.
/// </para>
///
/// <para>
/// No normals are written: the flat facets <i>are</i> the look. Colours are baked per vertex and
/// converted to linear here — Godot converts sRGB automatically for shader uniforms marked
/// <c>source_color</c> but never for raw vertex colours, and skipping it washes every dark colour
/// out.
/// </para>
///
/// <para>
/// <see cref="Smooth"/> is the exception (#311): the lit styles' figures, drawn with
/// <c>MeshDetail.High</c>, get rounder tubes and real normals for the cel light and the rim. A
/// scratch with any smooth primitive writes a normal for every vertex of its body surface; the
/// rest (a motorbike under its rider) keep the normal Godot gives a mesh that has none.
/// </para>
/// </summary>
public sealed class MeshScratch
{
    private readonly List<Vector3> _vertices = new();
    private readonly List<Color> _colors = new();
    private readonly List<int> _indices = new();
    // filled only once a smooth primitive is drawn (see Smooth); otherwise no normals at all
    private readonly List<Vector3> _normals = new();
    // filled only once a textured primitive is drawn (FaceBand, #394); otherwise no UVs at all
    private readonly List<Vector2> _uvs = new();
    // and its second UV: the face's genome (Face.FaceGenome.Code, #657), filled alongside
    private readonly List<Vector2> _uv2s = new();
    // filled only once a vertex is drawn under a Rest map (a figure, #724); otherwise no CUSTOM0 at all
    private readonly List<Vector3> _rest = new();
    // filled only once fur is drawn (#2178): each vertex's region and base-colour slot, which go in CUSTOM0.w
    private readonly List<byte> _fur = new();
    // filled only while a Weigher is set (a skinned figure, #1202): four bones and weights a vertex; otherwise none
    private readonly List<int> _bones = new();
    private readonly List<float> _weights = new();
    // filled only once a drape's hem flutters (#1202): its ripple, for the figure's shader, in CUSTOM1
    private readonly List<Vector4> _flutter = new();
    // filled only once a realistic figure is in it (#309, Take): a tangent a vertex, its own triangles' place in the
    // index list, and its lighter levels, each with the edge length it may be drawn from
    private readonly List<float> _tangents = new();
    private readonly List<(float Edge, List<int> Tri)> _levels = new();
    private int _ownFrom, _ownCount;
    // panes go in a second surface, so they can take a translucent material of their own
    private readonly List<Vector3> _glassVertices = new();
    private readonly List<Color> _glassColors = new();
    private readonly List<int> _glassIndices = new();
    // filled only once a curved pane is drawn (GlassPoint, #310): flat panes carry no normals
    private readonly List<Vector3> _glassNormals = new();

    /// <summary>The name <see cref="Build(Vector3)"/> gives the surface <see cref="Pane"/> fills.</summary>
    public const string GlassSurface = "glass";

    internal int VertexCount => _vertices.Count;
    public int TriangleCount => (_indices.Count + _glassIndices.Count) / 3;

    /// <summary>How many triangles the body surface has so far (the order of its index array: <c>--gripcheck</c> labels a hand's parts by range).</summary>
    public int BodyTriangleCount => _indices.Count / 3;

    /// <summary>
    /// While set, <see cref="Tube"/>, <see cref="Box"/> and <see cref="Skirt"/> draw for a lit
    /// style (#311): tubes get at least <see cref="SmoothSides"/> sides and smooth normals, boxes
    /// flat normals, skirts (same sides, so their flutter is unchanged) normals on both faces;
    /// <see cref="RoundedBox"/> is rounded only then. The figure builders set it around a figure for
    /// <c>MeshDetail.High</c> (<see cref="Smoothing"/>), so a vehicle in the same scratch is
    /// unchanged. Off, every primitive is exactly what it always was.
    /// </summary>
    public bool Smooth { get; set; }

    /// <summary>The fewest sides a <see cref="Smooth"/> tube has: round under the cel light, still low-poly.</summary>
    public const int SmoothSides = 12;

    /// <summary>
    /// Sets <see cref="Smooth"/> until the returned scope is disposed, then puts it back:
    /// <c>using var _ = scratch.Smoothing(on);</c> around a figure.
    /// </summary>
    public SmoothScope Smoothing(bool on)
    {
        var scope = new SmoothScope(this, Smooth);
        Smooth = on;
        return scope;
    }

    public readonly struct SmoothScope(MeshScratch scratch, bool was) : IDisposable
    {
        public void Dispose() => scratch.Smooth = was;
    }

    /// <summary>
    /// While set, every vertex also records where it sits on its figure standing at rest (#724):
    /// the clothes' patterns (<c>shaders/body/avatar.gdshaderinc</c>) are laid out from that, in
    /// <c>CUSTOM0</c>, so they stay on the cloth while the figure runs, jumps or bends rather than
    /// the body sliding through a pattern pinned to its feet. The figure builders set it per body
    /// part (<see cref="Resting"/>); a vertex drawn without it rests where it is drawn.
    /// </summary>
    public RestMap? Rest { get; set; }

    /// <summary>Sets <see cref="Rest"/> until the returned scope is disposed, then puts it back.</summary>
    public RestScope Resting(RestMap? map)
    {
        var scope = new RestScope(this, Rest);
        Rest = map;
        return scope;
    }

    public readonly struct RestScope(MeshScratch scratch, RestMap? was) : IDisposable
    {
        public void Dispose() => scratch.Rest = was;
    }

    /// <summary>The finish alpha a fursuit's fur carries (<c>Finish.Fur</c>, 16).</summary>
    private const float FurAlpha = 1f - 16f / 255f;

    /// <summary>
    /// While nonzero, a vertex whose colour is one of the fursuit's four base colours (<see cref="Furring"/>) is fur (#2178): its colour's
    /// alpha is the Fur finish and its tag (the region it was drawn for and which base colour it is, <c>2 + region + 32 * slot</c>) goes in
    /// <c>CUSTOM0.w</c> (1 on every vertex that is not fur), so the shader knows which paint layers cover it and which colour of the
    /// suit's texture it takes. A vertex of any other colour (a garment's cloth on the suit's body) is left as it is. Needs the
    /// <see cref="Rest"/> channel (a figure).
    /// </summary>
    public byte Fur { get; set; }

    /// <summary>
    /// Tags what is drawn until the scope is disposed as fur of <paramref name="region"/> in <paramref name="suit"/>'s colours
    /// (<paramref name="on"/> false: a scope that changes nothing, for a figure without a suit).
    /// </summary>
    public FurScope Furring(FursuitRegion region, Fursuit? suit, bool on = true)
    {
        var scope = new FurScope(this, Fur, _furPalette);
        if (!on || suit == null) return scope;
        Fur = (byte)(1 + (int)region);
        _furPalette = new[]
        {
            suit.Main.ToColor().SrgbToLinear(), suit.Secondary.ToColor().SrgbToLinear(),
            suit.Accent.ToColor().SrgbToLinear(), suit.Pads.ToColor().SrgbToLinear(),
        };
        return scope;
    }

    private Color[]? _furPalette;

    public readonly struct FurScope(MeshScratch scratch, byte was, Color[]? palette) : IDisposable
    {
        public void Dispose() => (scratch.Fur, scratch._furPalette) = (was, palette);
    }

    // the vertex's tag (0: not fur): its region and which of the suit's four colours it is
    private byte FurTag(Color linear)
    {
        if (Fur == 0 || _furPalette is not { } p) return 0;
        for (int i = 0; i < p.Length; i++)
            if (p[i].R == linear.R && p[i].G == linear.G && p[i].B == linear.B) return (byte)(Fur + 32 * i);
        return 0;
    }

    /// <summary>
    /// Takes a point of a posed figure back to where it is when the figure stands at rest: one
    /// bone's rigid motion undone (<see cref="Rigid"/>), or two bones' meeting at a joint (a limb,
    /// the trunk): <see cref="First"/> before the plane through <see cref="Joint"/> square to
    /// <see cref="Split"/>, <see cref="Second"/> after it, blended over <see cref="Blend"/> metres
    /// either side so the cloth over the joint stretches instead of tearing. Both take the joint
    /// to the same place, so the blend never jumps.
    /// </summary>
    /// <remarks>
    /// <paramref name="Part"/> names the body part it maps (the figure builder's own numbering), for
    /// a skinned build's <see cref="Weigher"/> (#1202); 0 is none.
    /// </remarks>
    public readonly record struct RestMap(Transform3D First, Transform3D Second, Vector3 Joint, Vector3 Split, float Blend, int Part = 0)
    {
        public static RestMap Rigid(Transform3D t, int part = 0) => new(t, t, Vector3.Zero, Vector3.Zero, 1f, part);

        public Vector3 Of(Vector3 p)
        {
            float d = (p - Joint).Dot(Split);
            if (d <= -Blend) return First * p;
            if (d >= Blend) return Second * p;
            return (First * p).Lerp(Second * p, (d + Blend) / (2f * Blend));
        }
    }

    /// <summary>
    /// What a skinned figure (#1202) gives each vertex: up to four bones and the weights of the
    /// last three (the first takes the rest). A figure's bones are the figure builder's
    /// (<c>HumanMeshBuilder.Skin.cs</c>); bone 0 is the figure's own origin.
    /// </summary>
    public readonly record struct BoneWeights(int A, int B = 0, float WeightB = 0f, int C = 0, float WeightC = 0f, int D = 0, float WeightD = 0f);

    /// <summary>
    /// Weighs each vertex of a skinned build by the part it is drawn for (<see cref="RestMap.Part"/>)
    /// and where it is; <paramref name="centre"/> is the middle of the primitive it belongs to (a
    /// box, ring, tube or skirt; null for a loft's, a drape's, a face's), <paramref name="compact"/>
    /// whether that is a small solid (a box, a ring) rather than a long one.
    /// </summary>
    public interface IBoneWeigher
    {
        BoneWeights Weigh(int part, Vector3 position, Vector3? centre, bool compact);
    }

    /// <summary>
    /// While set, every vertex is also given bones and weights (#1202): the figure is built once,
    /// standing at rest, and posed by its bones from then on. A vertex drawn under no
    /// <see cref="Rest"/> map is part 0.
    /// </summary>
    public IBoneWeigher? Weigher { get; set; }

    /// <summary>
    /// While set, every vertex is marked as a skinned skirt's (#1202, CUSTOM1.w = −1): the figure's
    /// shader keeps it over the figure's floor (<c>skirt_floor</c>), as the drape did (<c>HangSkirt</c>).
    /// </summary>
    public bool OverFloor { get; set; }

    // the primitive being drawn, for the weigher: a buckle across two trunk rings is weighed at its
    // middle, so it moves as one piece instead of stretching with the spine
    private Vector3? _anchor;
    private bool _compact;

    private AnchorScope Anchored(Vector3 at, bool compact = true)
    {
        var scope = new AnchorScope(this, _anchor, _compact);
        if (_anchor == null) (_anchor, _compact) = (at, compact);
        return scope;
    }

    private readonly struct AnchorScope(MeshScratch scratch, Vector3? was, bool compact) : IDisposable
    {
        public void Dispose() => (scratch._anchor, scratch._compact) = (was, compact);
    }

    /// <summary>
    /// <c>--skincheck</c> only: turns each tube's and ring's facets with the part they are drawn
    /// for (part to turn), so a figure rebuilt in a pose has them where its skinned figure does.
    /// Null in the game: their facets lie as world up puts them.
    /// </summary>
    internal Func<int, Basis>? FacetTurn { get; set; }

    private Vector3 Reference(Vector3 axis)
    {
        if (FacetTurn is not { } turn) return Mathf.Abs(axis.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up;
        var basis = turn(Rest?.Part ?? 0);
        var up = basis * Vector3.Up;
        return Mathf.Abs(axis.Dot(up)) > 0.95f ? basis * Vector3.Right : up;
    }

    /// <summary>
    /// A tapered tube from <paramref name="a"/> to <paramref name="b"/>. Six sides by default:
    /// enough that a bicycle tube does not read as a plank, few enough to stay in period.
    /// </summary>
    public void Tube(Vector3 a, Vector3 b, float radiusA, float radiusB, Color colour, int sides = 6)
    {
        var axis = b - a;
        float length = axis.Length();
        if (length < 1e-5f || sides < 3) return;

        axis /= length;
        using var anchor = Anchored((a + b) * 0.5f, compact: false);
        if (Smooth)
        {
            SmoothTube(a, b, axis, length, radiusA, radiusB, colour.SrgbToLinear(), Math.Max(sides, SmoothSides));
            return;
        }

        // any vector not parallel to the axis will do for the first perpendicular
        var reference = Reference(axis);
        var u = axis.Cross(reference).Normalized();
        var v = axis.Cross(u);

        int start = _vertices.Count;
        var linear = colour.SrgbToLinear();

        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides;
            var offset = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
            Add(a + offset * radiusA, linear);
            Add(b + offset * radiusB, linear);
        }

        for (int i = 0; i < sides; i++)
        {
            int p = start + i * 2;
            int q = start + ((i + 1) % sides) * 2;
            Quad(p, p + 1, q + 1, q);
        }

        // caps, so a limb does not show its hollow interior when seen end-on; clockwise from
        // outside like the sides (they used to be the other way round, facing into the tube)
        CapFan(start, sides, evenOffset: 0, flip: false, linear);
        CapFan(start, sides, evenOffset: 1, flip: true, linear);
    }

    public void Tube(Vector3 a, Vector3 b, float radius, Color colour, int sides = 6) =>
        Tube(a, b, radius, radius, colour, sides);

    /// <summary>
    /// A tapered tube with no ends, each side wound both ways so it is seen from inside as well as
    /// out: a skirt, a flared sleeve (#251). Faces whose middle points within
    /// <paramref name="gapAngle"/> radians of <paramref name="gap"/> are left out, which makes a
    /// slit. Not closed, so like <see cref="Pane"/> it has no volume for <c>--meshcheck</c>.
    /// <paramref name="ripple"/> (a fraction of the hem radius) waves the hem in and out and up and
    /// down round its edge, at <paramref name="phase"/>: a skirt fluttering in the wind. No hem point
    /// goes below height <paramref name="floor"/> (the ground under a figure, #671).
    /// </summary>
    public void Skirt(Vector3 a, Vector3 b, float radiusA, float radiusB, Color colour, int sides = 10,
        Vector3 gap = default, float gapAngle = 0f, float ripple = 0f, float phase = 0f, float floor = float.NegativeInfinity)
    {
        var axis = b - a;
        float length = axis.Length();
        if (length < 1e-5f || sides < 3) return;
        axis /= length;
        using var anchor = Anchored((a + b) * 0.5f, compact: false);

        // the same frame as Tube, so a skirt's facets line up with the body's
        var reference = Reference(axis);
        var u = axis.Cross(reference).Normalized();
        var v = axis.Cross(u);
        var slit = gap - axis * gap.Dot(axis);
        bool open = gapAngle > 0f && slit.LengthSquared() > 1e-8f;
        if (open) slit = slit.Normalized();

        int start = _vertices.Count;
        var linear = colour.SrgbToLinear();
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides;
            var offset = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
            // two waves of different speed round the hem, so it never pulses as one
            float wave = Mathf.Sin(phase + i * 2.4f) * 0.7f + Mathf.Sin(phase * 1.7f + i * 1.1f) * 0.3f;
            float lift = Mathf.Cos(phase * 1.3f + i * 1.9f);
            var top = a + offset * radiusA;
            var hem = b + offset * radiusB * (1f + ripple * wave) + axis * (radiusB * ripple * 0.6f * lift);
            hem.Y = Mathf.Max(hem.Y, floor);
            if (Smooth)
            {
                // the outside and the inside each their own vertices: shared, their normals cancel
                var n = TaperNormal(offset, axis, radiusA, radiusB, length);
                Add(top, linear, n); Add(hem, linear, n); Add(top, linear, -n); Add(hem, linear, -n);
            }
            else
            {
                Add(top, linear);
                Add(hem, linear);
            }
        }
        int stride = Smooth ? 4 : 2, inside = Smooth ? 2 : 0;
        for (int i = 0; i < sides; i++)
        {
            if (open)
            {
                float mid = Mathf.Tau * (i + 0.5f) / sides;
                if ((u * Mathf.Cos(mid) + v * Mathf.Sin(mid)).AngleTo(slit) < gapAngle) continue;
            }
            int p = start + i * stride;
            int q = start + ((i + 1) % sides) * stride;
            Quad(p, p + 1, q + 1, q);   // outside
            Quad(p + inside, q + inside, q + inside + 1, p + inside + 1);   // inside
        }
    }

    /// <summary>
    /// An open sheet through closed rings <paramref name="rings"/>[<paramref name="from"/>] to
    /// [<paramref name="from"/> + <paramref name="count"/> − 1], seen from inside and out: a draped
    /// skirt (#671). Band <c>i</c> (between ring <c>from + i</c> and the next) is
    /// <paramref name="bands"/>[i]. Faces round the rings within <paramref name="gapAngle"/> radians
    /// of <paramref name="slit"/> are left out. Under <see cref="Smooth"/> each point gets a normal
    /// from its neighbours, so the light rolls over the folds.
    /// </summary>
    /// <remarks>
    /// <paramref name="hem"/>, one per point of the last ring: how its point flutters (#1202), the
    /// offset it ripples along and its index round the hem (<see cref="Flutter"/>); empty: none.
    /// </remarks>
    public void Drape(Vector3[][] rings, int from, int count, ReadOnlySpan<Color> bands, Vector3 slit = default, float gapAngle = 0f,
        ReadOnlySpan<Vector4> hem = default)
    {
        if (count < 2) return;
        int m = rings[from].Length;
        int last = from + count - 1;
        Span<Vector3> centres = stackalloc Vector3[count];
        for (int i = 0; i < count; i++)
        {
            var c = Vector3.Zero;
            foreach (var p in rings[from + i]) c += p;
            centres[i] = c / m;
        }
        var axis = (centres[^1] - centres[0]).Normalized();
        var cut = slit - axis * slit.Dot(axis);
        bool open = gapAngle > 0f && cut.LengthSquared() > 1e-8f;
        if (open) cut = cut.Normalized();

        for (int i = 0; i + 1 < count; i++)
        {
            var linear = bands[Math.Min(i, bands.Length - 1)].SrgbToLinear();
            var (r0, r1) = (rings[from + i], rings[from + i + 1]);
            var middle = (centres[i] + centres[i + 1]) * 0.5f;
            for (int k = 0; k < m; k++)
            {
                int k1 = (k + 1) % m;
                Vector3 a = r0[k], b = r1[k], c = r1[k1], d = r0[k1];
                var outward = (a + b + c + d) * 0.25f - middle;
                if (open && (outward - axis * outward.Dot(axis)).AngleTo(cut) < gapAngle) continue;
                // the outside clockwise seen from outside, as everywhere in the scratch
                bool flip = (c - a).Cross(b - a).Dot(outward) < 0f;
                if (flip) (b, d) = (d, b);
                int s = _vertices.Count;
                // the hem ring's points flutter: the last band's r1, b and c (d and c once flipped)
                bool atHem = hem.Length == m && i + 2 == count;
                if (Smooth)
                {
                    int ib = flip ? k1 : k, id = flip ? k : k1;
                    int jb = flip ? i : i + 1, jd = flip ? i + 1 : i;
                    var na = DrapeNormal(rings, from, last, from + i, k, centres[i]);
                    var nb = DrapeNormal(rings, from, last, from + jb, ib, centres[jb]);
                    var nc = DrapeNormal(rings, from, last, from + i + 1, k1, centres[i + 1]);
                    var nd = DrapeNormal(rings, from, last, from + jd, id, centres[jd]);
                    Add(a, linear, na); Add(b, linear, nb); Add(c, linear, nc); Add(d, linear, nd);
                    Add(a, linear, -na); Add(b, linear, -nb); Add(c, linear, -nc); Add(d, linear, -nd);
                }
                else
                {
                    Add(a, linear); Add(b, linear); Add(c, linear); Add(d, linear);
                    Add(a, linear); Add(b, linear); Add(c, linear); Add(d, linear);
                }
                if (atHem)
                    for (int side = 0; side < 8; side += 4)
                    {
                        Flutter(s + side + 2, hem[k1]);
                        Flutter(s + side + (flip ? 3 : 1), hem[k]);
                    }
                Quad(s, s + 1, s + 2, s + 3);           // outside
                Quad(s + 4, s + 7, s + 6, s + 5);       // inside
            }
        }
    }

    // a drape point's outward normal: across its ring and along the drape, away from the ring's middle
    private static Vector3 DrapeNormal(Vector3[][] rings, int first, int last, int i, int k, Vector3 centre)
    {
        var ring = rings[i];
        int m = ring.Length;
        var around = ring[(k + 1) % m] - ring[(k + m - 1) % m];
        var along = rings[Math.Min(i + 1, last)][k] - rings[Math.Max(i - 1, first)][k];
        var n = around.Cross(along);
        if (n.LengthSquared() < 1e-12f) n = ring[k] - centre;
        n = n.Normalized();
        return n.Dot(ring[k] - centre) < 0f ? -n : n;
    }

    /// <summary>An axis-aligned box, optionally rotated about its own centre.</summary>
    public void Box(Vector3 centre, Vector3 size, Color colour, Basis? orientation = null)
    {
        using var anchor = Anchored(centre);
        var basis = orientation ?? Basis.Identity;
        var half = size * 0.5f;
        int start = _vertices.Count;
        var linear = colour.SrgbToLinear();
        if (Smooth)
        {
            FlatBox(centre, half, basis, linear);
            return;
        }

        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3(
                (i & 1) == 0 ? -half.X : half.X,
                (i & 2) == 0 ? -half.Y : half.Y,
                (i & 4) == 0 ? -half.Z : half.Z);
            Add(centre + basis * corner, linear);
        }

        // 0=---, 1=+--, 2=-+-, 3=++-, 4=--+, 5=+-+, 6=-++, 7=+++
        // Clockwise seen from outside, which is Godot's front face. The order used to be the
        // reverse, so every box was drawn inside out: from outside you saw its far inner walls,
        // which passes on a plain block but shows a head straight through a helmet.
        Quad(start + 0, start + 1, start + 3, start + 2);   // back
        Quad(start + 4, start + 6, start + 7, start + 5);   // front
        Quad(start + 0, start + 2, start + 6, start + 4);   // left
        Quad(start + 1, start + 5, start + 7, start + 3);   // right
        Quad(start + 2, start + 3, start + 7, start + 6);   // top
        Quad(start + 0, start + 4, start + 5, start + 1);   // bottom
    }

    /// <summary>
    /// A box with rounded edges and corners (a superellipsoid filling <paramref name="size"/>):
    /// a figure's head and hands in a lit style (#311). Its faces stay nearly flat, so what sits
    /// on a box head (a mask, glasses, a helmet) still sits flush. Smooth normals; without
    /// <see cref="Smooth"/> it is a plain <see cref="Box"/>.
    /// </summary>
    public void RoundedBox(Vector3 centre, Vector3 size, Color colour, Basis? orientation = null,
        int rings = 8, int segments = 12)
    {
        if (!Smooth)
        {
            Box(centre, size, colour, orientation);
            return;
        }
        using var anchor = Anchored(centre);
        var basis = orientation ?? Basis.Identity;
        var half = size * 0.5f;
        var linear = colour.SrgbToLinear();
        int start = _vertices.Count;

        // |x/a|^4 + |y/b|^4 + |z/c|^4 = 1, walked by latitude and longitude with exponent 1/2
        for (int j = 0; j <= rings; j++)
        {
            float lat = -Mathf.Pi / 2f + Mathf.Pi * j / rings;
            for (int i = 0; i < segments; i++)
            {
                float lon = Mathf.Tau * i / segments;
                var local = new Vector3(
                    half.X * Root(Mathf.Cos(lat)) * Root(Mathf.Cos(lon)),
                    half.Y * Root(Mathf.Sin(lat)),
                    half.Z * Root(Mathf.Cos(lat)) * Root(Mathf.Sin(lon)));
                // the gradient of the implicit surface
                var gradient = new Vector3(Cube(local.X / half.X) / half.X, Cube(local.Y / half.Y) / half.Y,
                    Cube(local.Z / half.Z) / half.Z);
                var n = gradient.LengthSquared() > 1e-12f ? (basis * gradient).Normalized() : basis.Y * Mathf.Sign(local.Y);
                Add(centre + basis * local, linear, n);
            }
        }
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < segments; i++)
            {
                int p = start + j * segments + i, q = start + j * segments + (i + 1) % segments;
                OutwardTriangle(p, q, q + segments, centre);
                OutwardTriangle(p, q + segments, p + segments, centre);
            }

        static float Root(float w) => Mathf.Sign(w) * Mathf.Sqrt(Mathf.Abs(w));
        static float Cube(float w) => w * w * w;
    }

    /// <summary>
    /// A flat ring in the plane whose normal is <paramref name="normal"/> — a wheel rim, or a
    /// tyre, depending on how thick you make it.
    /// </summary>
    public void Ring(Vector3 centre, Vector3 normal, float innerRadius, float outerRadius,
        float thickness, Color colour, int segments = 16)
    {
        using var anchor = Anchored(centre);
        normal = normal.Normalized();
        var reference = Reference(normal);
        var u = normal.Cross(reference).Normalized();
        var v = normal.Cross(u);
        var half = normal * (thickness * 0.5f);

        int start = _vertices.Count;
        var linear = colour.SrgbToLinear();

        if (Smooth)
        {
            // a lit style's (#760: a cartoon car's tyres and steering wheel): each face its own
            // vertices, the two flat ones flat, the rims round
            for (int face = 0; face < 4; face++)
            {
                int from = _vertices.Count;
                for (int i = 0; i < segments; i++)
                {
                    float angle = Mathf.Tau * i / segments;
                    var radial = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                    var (p, q, n) = face switch
                    {
                        0 => (radial * innerRadius - half, radial * outerRadius - half, -normal),
                        1 => (radial * outerRadius - half, radial * outerRadius + half, radial),
                        2 => (radial * outerRadius + half, radial * innerRadius + half, normal),
                        _ => (radial * innerRadius + half, radial * innerRadius - half, -radial),
                    };
                    Add(centre + p, linear, n);
                    Add(centre + q, linear, n);
                }
                for (int i = 0; i < segments; i++)
                {
                    int p = from + i * 2, q = from + (i + 1) % segments * 2;
                    Quad(p, p + 1, q + 1, q);
                }
            }
            return;
        }

        for (int i = 0; i < segments; i++)
        {
            float angle = Mathf.Tau * i / segments;
            var radial = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
            Add(centre + radial * innerRadius - half, linear);
            Add(centre + radial * outerRadius - half, linear);
            Add(centre + radial * outerRadius + half, linear);
            Add(centre + radial * innerRadius + half, linear);
        }

        for (int i = 0; i < segments; i++)
        {
            int p = start + i * 4;
            int q = start + ((i + 1) % segments) * 4;
            Quad(p + 0, p + 1, q + 1, q + 0);   // inner-to-outer, one face
            Quad(p + 1, p + 2, q + 2, q + 1);   // outer rim
            Quad(p + 2, p + 3, q + 3, q + 2);   // the other face
            Quad(p + 3, p + 0, q + 0, q + 3);   // inner rim
        }
    }

    // the averaged lofts' face normals summed per ring point, kept so a figure's rebuild allocates nothing
    private Vector3[] _faceSums = Array.Empty<Vector3>();

    /// <summary>
    /// A closed solid through <paramref name="sections"/>: rings of the same number of points, in
    /// order along the solid (a hull's stations, transom to stem), joined face to face, the first
    /// and last rings capped. <paramref name="edgeColours"/>[i] colours the band between ring points
    /// i and i + 1 (a hull's bottom, topsides and deck); the caps take <paramref name="capColour"/>.
    /// The rings may wind either way: the result is turned to face out by its own signed volume
    /// (#302: boat hulls; <c>--meshcheck</c> checks it).
    /// Under <see cref="Smooth"/> the bands get normals straight out from each ring's middle (a
    /// round trunk), or with <paramref name="averaged"/> each ring point the mean of the faces round
    /// it (a car body's flat-ish panels and rounded shoulders, #760); a point repeated in a ring, or
    /// a ring repeated, puts a hard crease there, the faces between being empty.
    /// <paramref name="band"/>: each ring is a bent strip, its one side in its first half and the other, backwards, in its second (a
    /// door cut from a round hull). Its caps follow the strip; from the ring's middle they would fill the hollow (#424).
    /// </summary>
    public void Loft(IReadOnlyList<Vector3[]> sections, IReadOnlyList<Color> edgeColours, Color capColour, bool averaged = false, bool band = false)
    {
        if (sections.Count < 2) return;
        int m = sections[0].Length;
        if (m < 3 || edgeColours.Count < m) return;
        int first = _indices.Count;
        for (int k = 0; k + 1 < sections.Count; k++)
        {
            var a = sections[k];
            var b = sections[k + 1];
            for (int i = 0; i < m; i++)
            {
                int j = (i + 1) % m;
                var linear = edgeColours[i].SrgbToLinear();
                int s = _vertices.Count;
                Add(a[i], linear); Add(a[j], linear); Add(b[j], linear); Add(b[i], linear);
                Quad(s, s + 1, s + 2, s + 3);
            }
        }
        int firstVertex = _vertices.Count - (sections.Count - 1) * m * 4;
        var cap = capColour.SrgbToLinear();
        void Cap(Vector3[] ring, bool end)
        {
            if (band)
            {
                for (int i = 0; i + 1 < m / 2; i++)
                {
                    int s = _vertices.Count;
                    Add(ring[i], cap); Add(ring[i + 1], cap); Add(ring[m - 2 - i], cap); Add(ring[m - 1 - i], cap);
                    if (end) Quad(s, s + 1, s + 2, s + 3);
                    else Quad(s + 3, s + 2, s + 1, s);
                }
                return;
            }
            var centre = Vector3.Zero;
            foreach (var p in ring) centre += p;
            centre /= ring.Length;
            for (int i = 0; i < m; i++)
            {
                int j = (i + 1) % m;
                int s = _vertices.Count;
                Add(centre, cap);
                // the sides run a_i -> a_j, so the start cap runs a_j -> a_i (and the end the other way)
                if (end) { Add(ring[i], cap); Add(ring[j], cap); }
                else { Add(ring[j], cap); Add(ring[i], cap); }
                _indices.Add(s); _indices.Add(s + 1); _indices.Add(s + 2);
            }
        }
        Cap(sections[0], end: false);
        Cap(sections[^1], end: true);
        // clockwise from outside is a negative signed volume: flip the lot if it came out positive
        float volume = 0f;
        for (int i = first; i < _indices.Count; i += 3)
            volume += _vertices[_indices[i]].Dot(_vertices[_indices[i + 1]].Cross(_vertices[_indices[i + 2]]));
        if (volume > 0f)
            for (int i = first; i < _indices.Count; i += 3)
                (_indices[i + 1], _indices[i + 2]) = (_indices[i + 2], _indices[i + 1]);
        // a lit style's figure (#394: the lofted torso, head and boots): the caps flat, each face out of
        // itself; the bands round, every ring point's normal straight out from its ring's middle, so
        // the cel light rolls round the trunk instead of breaking at each facet
        if (Smooth)
        {
            while (_normals.Count < _vertices.Count) _normals.Add(NoNormal);
            for (int i = first; i < _indices.Count; i += 3)
            {
                Vector3 a = _vertices[_indices[i]], b = _vertices[_indices[i + 1]], c = _vertices[_indices[i + 2]];
                var n = (c - a).Cross(b - a);
                if (n.LengthSquared() < 1e-14f) continue;
                n = n.Normalized();
                for (int k = 0; k < 3; k++)
                    if (_indices[i + k] >= firstVertex) _normals[_indices[i + k]] = n;
            }
            if (averaged)
            {
                // each ring point's faces, weighted by their area (a degenerate face adds nothing)
                int points = sections.Count * m;
                if (_faceSums.Length < points) _faceSums = new Vector3[Math.Max(points, 2 * _faceSums.Length)];
                var sum = _faceSums;
                Array.Clear(sum, 0, points);
                for (int k = 0; k + 1 < sections.Count; k++)
                    for (int i = 0; i < m; i++)
                    {
                        int j = (i + 1) % m, q = first + (k * m + i) * 6;
                        Vector3 a = _vertices[_indices[q]], b = _vertices[_indices[q + 1]], c = _vertices[_indices[q + 2]];
                        Vector3 a2 = _vertices[_indices[q + 3]], b2 = _vertices[_indices[q + 4]], c2 = _vertices[_indices[q + 5]];
                        var n = (c - a).Cross(b - a) + (c2 - a2).Cross(b2 - a2);
                        sum[k * m + i] += n; sum[k * m + j] += n; sum[(k + 1) * m + j] += n; sum[(k + 1) * m + i] += n;
                    }
                for (int k = 0; k + 1 < sections.Count; k++)
                    for (int i = 0; i < m; i++)
                    {
                        int j = (i + 1) % m, v = firstVertex + (k * m + i) * 4, q = first + (k * m + i) * 6;
                        // where the faces round a point cancel out, this face's own (as wound)
                        var own = (_vertices[_indices[q + 2]] - _vertices[_indices[q]]).Cross(_vertices[_indices[q + 1]] - _vertices[_indices[q]]);
                        Mean(v, sum[k * m + i], own);
                        Mean(v + 1, sum[k * m + j], own);
                        Mean(v + 2, sum[(k + 1) * m + j], own);
                        Mean(v + 3, sum[(k + 1) * m + i], own);
                    }
                return;
            }
            for (int k = 0; k + 1 < sections.Count; k++)
            {
                var ca = Middle(sections[k]);
                var cb = Middle(sections[k + 1]);
                for (int i = 0; i < m; i++)
                {
                    int j = (i + 1) % m, v = firstVertex + (k * m + i) * 4;
                    Radial(v, sections[k][i], ca);
                    Radial(v + 1, sections[k][j], ca);
                    Radial(v + 2, sections[k + 1][j], cb);
                    Radial(v + 3, sections[k + 1][i], cb);
                }
            }
        }

        void Mean(int v, Vector3 sum, Vector3 own)
        {
            var n = sum.LengthSquared() > 1e-14f ? sum : own;
            if (n.LengthSquared() > 1e-14f) _normals[v] = n.Normalized();
        }

        void Radial(int v, Vector3 p, Vector3 middle)
        {
            var n = p - middle;
            if (n.LengthSquared() > 1e-12f) _normals[v] = n.Normalized();
        }

        static Vector3 Middle(Vector3[] ring)
        {
            var sum = Vector3.Zero;
            foreach (var p in ring) sum += p;
            return sum / ring.Length;
        }
    }

    /// <summary>
    /// A textured band over the front of a convex solid (#394: a figure's face): <paramref name="rows"/>
    /// are polylines of the same length, top to bottom, joined quad by quad. Texture coordinates run
    /// across <paramref name="uv"/>, u along a row and v down the rows; every other primitive has
    /// UV (0, 0). Each face is wound clockwise as seen from away from <paramref name="centre"/>.
    /// Not closed (like <see cref="Pane"/>), so <c>--meshcheck</c> leaves it out. Every vertex of
    /// it carries <paramref name="code"/> as its second UV: the procedural face's genome (#657,
    /// <c>Face.FaceGenome.Code</c>), whole numbers below 2^24 so a float holds them exactly.
    /// </summary>
    public void FaceBand(IReadOnlyList<Vector3[]> rows, Rect2 uv, Color colour, Vector3 centre, Vector2 code = default, float extraRowV = 0f)
    {
        if (rows.Count < 2) return;
        int n = rows[0].Length;
        if (n < 2) return;
        var linear = colour.SrgbToLinear();
        while (_uvs.Count < _vertices.Count) _uvs.Add(Vector2.Zero);
        while (_uv2s.Count < _vertices.Count) _uv2s.Add(Vector2.Zero);
        int start = _vertices.Count;
        for (int r = 0; r < rows.Count; r++)
            for (int i = 0; i < n; i++)
            {
                var p = rows[r][i];
                if (Smooth) Add(p, linear, (p - centre).Normalized());
                else Add(p, linear);
                // #2556: with extraRowV the last row is an extra one under the chin, at that v (> 1); the others keep their v as without it
                float v = extraRowV > 0f ? (r == rows.Count - 1 ? extraRowV : r / (rows.Count - 2f)) : r / (rows.Count - 1f);
                _uvs[^1] = uv.Position + uv.Size * new Vector2(i / (n - 1f), v);
                _uv2s[^1] = code;
            }
        for (int r = 0; r + 1 < rows.Count; r++)
            for (int i = 0; i + 1 < n; i++)
            {
                int a = start + r * n + i, b = a + 1, c = a + n + 1, d = a + n;
                OutwardTriangle(a, b, c, centre);
                OutwardTriangle(a, c, d, centre);
            }
    }

    /// <summary>A flat convex polygon on the body surface, seen from the side <paramref name="outward"/> points to: lettering laid on a skin (#2637).</summary>
    public void Face(ReadOnlySpan<Vector3> corners, Vector3 outward, Color colour)
    {
        if (corners.Length < 3) return;
        int start = _vertices.Count;
        var linear = colour.SrgbToLinear();
        foreach (var c in corners) Add(c, linear);
        for (int i = 1; i < corners.Length - 1; i++)
        {
            // clockwise from outside is Godot's front
            bool turned = (corners[i] - corners[0]).Cross(corners[i + 1] - corners[0]).Dot(outward) > 0f;
            _indices.Add(start); _indices.Add(start + (turned ? i + 1 : i)); _indices.Add(start + (turned ? i : i + 1));
        }
    }

    /// <summary>
    /// A flat convex polygon, <paramref name="corners"/> in order round its edge, seen from both
    /// sides: a window. It goes in the mesh's second surface (<see cref="GlassSurface"/>), for a
    /// translucent material. One sheet rather than a thin box, because behind glass you can see
    /// through, a box's far face tints everything a second time.
    /// </summary>
    public void Pane(ReadOnlySpan<Vector3> corners, Color colour)
    {
        if (corners.Length < 3) return;
        int start = _glassVertices.Count;
        var linear = colour.SrgbToLinear();
        foreach (var c in corners)
        {
            _glassVertices.Add(c);
            _glassColors.Add(linear);
            if (_glassNormals.Count > 0) _glassNormals.Add(NoNormal);
        }
        for (int i = 1; i < corners.Length - 1; i++)
        {
            _glassIndices.Add(start); _glassIndices.Add(start + i); _glassIndices.Add(start + i + 1);
            _glassIndices.Add(start); _glassIndices.Add(start + i + 1); _glassIndices.Add(start + i);
        }
    }

    /// <summary>
    /// One vertex of a surface a builder works out itself (the realistic car bodies, #310), its colour already linear;
    /// join them with <see cref="Join"/>. <paramref name="glass"/>: on the panes' surface.
    /// </summary>
    internal int Point(Vector3 position, Vector3 normal, Color linear, bool glass = false)
    {
        if (!glass)
        {
            Add(position, linear, normal);
            return _vertices.Count - 1;
        }
        while (_glassNormals.Count < _glassVertices.Count) _glassNormals.Add(NoNormal);
        _glassVertices.Add(position);
        _glassColors.Add(linear);
        _glassNormals.Add(normal);
        return _glassVertices.Count - 1;
    }

    /// <summary>The surface of the shut lines (<see cref="Seam"/>), drawn by <c>shaders/real_car_seam.gdshader</c>.</summary>
    public const string SeamSurface = "seams";
    /// <summary>How wide a shut line is, and its colour as a shade of the paint under it: both known to the shader.</summary>
    internal const float SeamWidth = 0.005f, SeamShade = 0.25f;

    private readonly List<Vector3> _seamVertices = new(), _seamNormals = new();
    private readonly List<Color> _seamColors = new();
    private readonly List<int> _seamIndices = new();
    private readonly List<Vector3> _seamAcross = new();

    /// <summary>
    /// A shut line along <paramref name="at"/>, lying on a panel with these normals (#310): a strip of its own the shader keeps a
    /// pixel wide, <paramref name="under"/> the linear paint beneath each stretch (one fewer than the points).
    /// </summary>
    internal void Seam(ReadOnlySpan<Vector3> at, ReadOnlySpan<Vector3> normals, ReadOnlySpan<Color> under)
    {
        for (int i = 0; i + 1 < at.Length; i++)
        {
            if ((at[i + 1] - at[i]).LengthSquared() < 1e-9f) continue;
            int start = _seamVertices.Count;
            for (int k = i; k <= i + 1; k++)
            {
                var along = at[Mathf.Min(k + 1, at.Length - 1)] - at[Mathf.Max(k - 1, 0)];
                var across = along.Cross(normals[k]).Normalized();
                foreach (float side in stackalloc[] { 1f, -1f })
                {
                    _seamVertices.Add(at[k] + normals[k] * 0.0015f + across * (side * SeamWidth * 0.5f));
                    _seamNormals.Add(normals[k]);
                    _seamAcross.Add(across * side);
                    var c = under[i];
                    _seamColors.Add(new Color(c.R * SeamShade, c.G * SeamShade, c.B * SeamShade));
                }
            }
            foreach (var (a, b, c) in stackalloc[] { (start, start + 1, start + 2), (start + 1, start + 3, start + 2) })
            {
                bool turn = (_seamVertices[b] - _seamVertices[a]).Cross(_seamVertices[c] - _seamVertices[a]).Dot(_seamNormals[a]) > 0f;
                _seamIndices.Add(a); _seamIndices.Add(turn ? c : b); _seamIndices.Add(turn ? b : c);
            }
        }
    }

    /// <summary>A triangle of three <see cref="Point"/>s, wound so that it is seen from the side its normals point to; slivers dropped.</summary>
    internal void Join(int a, int b, int c, bool glass = false)
    {
        var (v, n, to) = glass ? (_glassVertices, _glassNormals, _glassIndices) : (_vertices, _normals, _indices);
        var cross = (v[b] - v[a]).Cross(v[c] - v[a]);
        if (cross.LengthSquared() < 1e-14f) return;
        // clockwise from outside is a cross product pointing in
        if (cross.Dot(n[a] + n[b] + n[c]) > 0f) (b, c) = (c, b);
        to.Add(a); to.Add(b); to.Add(c);
    }

    /// <summary>
    /// Bakes the geometry, turning it to face <b>−Z</b> on the way out.
    ///
    /// <para>
    /// Everything here is authored facing +Z, because that is the readable direction to think in
    /// while placing a saddle at "0.79 m forward". Godot's convention is the opposite: a Node3D
    /// faces −Z. Drop a +Z mesh into a node and the model points the way the node came from — the
    /// body travels correctly and the machine is turned around, which from a chase camera reads
    /// unmistakably as riding backwards. It is subtle enough to survive a preview turntable,
    /// where there is no direction of travel to contradict it.
    /// </para>
    ///
    /// <para>
    /// So the flip happens once, here, rather than at each of the four places a figure is
    /// parented to a node. A half turn about Y is a proper rotation, so the winding — and
    /// therefore the backface culling — is untouched.
    /// </para>
    /// </summary>
    public ArrayMesh Build() => Build(Vector3.Zero);

    /// <summary>
    /// As <see cref="Build()"/>, but for a prop authored in the mesh's own frame — facing <b>−Z</b>, +X its
    /// right — rather than in the +Z authoring frame: the scratch is turned a half turn about Y first, so
    /// <see cref="Build()"/>'s own half turn cancels it and the prop renders exactly as its coordinates
    /// read. A stage prop whose comments place its kick drum "in front" at −Z is written this way; both
    /// turns are proper rotations, so the winding is untouched.
    /// </summary>
    public ArrayMesh BuildMeshSpace()
    {
        TurnHalf();
        return Build();
    }

    private void TurnHalf()
    {
        for (int i = 0; i < _vertices.Count; i++) { var v = _vertices[i]; _vertices[i] = new Vector3(-v.X, v.Y, -v.Z); }
        for (int i = 0; i < _normals.Count; i++) { var n = _normals[i]; _normals[i] = new Vector3(-n.X, n.Y, -n.Z); }
        for (int i = 0; i < _glassVertices.Count; i++) { var v = _glassVertices[i]; _glassVertices[i] = new Vector3(-v.X, v.Y, -v.Z); }
        for (int i = 0; i < _glassNormals.Count; i++) { var n = _glassNormals[i]; _glassNormals[i] = new Vector3(-n.X, n.Y, -n.Z); }
        for (int i = 0; i < _rest.Count; i++) { var v = _rest[i]; _rest[i] = new Vector3(-v.X, v.Y, -v.Z); }
    }


    /// <summary>
    /// As <see cref="Build()"/>, with <paramref name="pivot"/> (authored space, facing +Z) as the
    /// mesh's origin: for a part that swings on a hinge, authored in place with the rest of the
    /// machine. Its node goes at the pivot turned the same way, <c>(−x, y, −z)</c>.
    /// </summary>
    public ArrayMesh Build(Vector3 pivot)
    {
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        AddSurface(mesh, _vertices, _colors, _normals, _uvs, _uv2s, _rest, _indices, pivot, "body", _bones, _weights, _flutter, _fur, _tangents, Levels());
        AddSurface(mesh, _glassVertices, _glassColors, _glassNormals, null, null, null, _glassIndices, pivot, GlassSurface);
        AddSurface(mesh, _seamVertices, _seamColors, _seamNormals, null, null, null, _seamIndices, pivot, SeamSurface, across: _seamAcross);
        return mesh;
    }

    /// <summary>
    /// Empties the scratch for the next figure: a figure redrawn every frame reuses one scratch
    /// (and its lists' capacity) instead of a new one per frame (#221).
    /// </summary>
    public void Clear()
    {
        _vertices.Clear(); _colors.Clear(); _indices.Clear(); _normals.Clear(); _uvs.Clear(); _uv2s.Clear(); _rest.Clear();
        _bones.Clear(); _weights.Clear(); _flutter.Clear(); _fur.Clear();
        _tangents.Clear(); _levels.Clear(); _ownFrom = _ownCount = 0; Thin = null;
        _glassVertices.Clear(); _glassNormals.Clear(); _glassColors.Clear(); _glassIndices.Clear();
        _seamVertices.Clear(); _seamNormals.Clear(); _seamColors.Clear(); _seamIndices.Clear(); _seamAcross.Clear();
    }

    /// <summary>
    /// As <see cref="Build()"/>, into <paramref name="mesh"/>, whose surfaces are replaced: an
    /// animated figure keeps one <see cref="ArrayMesh"/> (one RID) for its whole life rather than
    /// a new one per frame left to the finalizer (#221).
    /// </summary>
    public ArrayMesh BuildInto(ArrayMesh mesh)
    {
        Core.ShowcaseTrace.Mark();
        mesh.ClearSurfaces();
        AddSurface(mesh, _vertices, _colors, _normals, _uvs, _uv2s, _rest, _indices, Vector3.Zero, "body", _bones, _weights, _flutter, _fur, _tangents, Levels());
        AddSurface(mesh, _glassVertices, _glassColors, _glassNormals, null, null, null, _glassIndices, Vector3.Zero, GlassSurface);
        return mesh;
    }

    private static void AddSurface(ArrayMesh mesh, List<Vector3> vertices, List<Color> colors, List<Vector3>? normals,
        List<Vector2>? uvs, List<Vector2>? uv2s, List<Vector3>? rest, List<int> indices, Vector3 pivot, string name,
        List<int>? bones = null, List<float>? weights = null, List<Vector4>? flutter = null, List<byte>? fur = null,
        List<float>? tangents = null, Godot.Collections.Dictionary? levels = null, List<Vector3>? across = null)
    {
        if (indices.Count == 0) return;
        var facing = new Vector3[vertices.Count];
        for (int i = 0; i < vertices.Count; i++)
        {
            var v = vertices[i] - pivot;
            facing[i] = new Vector3(-v.X, v.Y, -v.Z);
        }
        MeshBounds.Meshed(mesh, facing);

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = facing;
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        if (normals is { Count: > 0 })
        {
            // turned round like the positions
            var turned = new Vector3[normals.Count];
            for (int i = 0; i < normals.Count; i++) turned[i] = new Vector3(-normals[i].X, normals[i].Y, -normals[i].Z);
            arrays[(int)Mesh.ArrayType.Normal] = turned;
        }
        else if (RealFiguresOn())
        {
            // the realistic shaders read tangents, which come with normals: what has none gets the engine's own default, spelled out
            var none = new Vector3[vertices.Count];
            Array.Fill(none, new Vector3(0f, 0f, 1f));
            arrays[(int)Mesh.ArrayType.Normal] = none;
        }
        if (uvs is { Count: > 0 })
        {
            // a textured primitive drawn last leaves the vertices after it without a UV of their own
            while (uvs.Count < vertices.Count) uvs.Add(Vector2.Zero);
            arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        }
        if (uv2s is { Count: > 0 })
        {
            while (uv2s.Count < vertices.Count) uv2s.Add(Vector2.Zero);
            arrays[(int)Mesh.ArrayType.TexUV2] = uv2s.ToArray();
        }
        if (across != null)
        {
            var lines = new float[across.Count * 4];
            for (int i = 0; i < across.Count; i++)
                (lines[i * 4], lines[i * 4 + 1], lines[i * 4 + 2], lines[i * 4 + 3]) = (-across[i].X, across[i].Y, -across[i].Z, 1f);
            arrays[(int)Mesh.ArrayType.Tangent] = lines;
        }
        var flags = (Mesh.ArrayFormat)0;
        if (rest is { Count: > 0 })
        {
            // turned round like the positions; w = 1 tells the shader the channel is there
            var packed = new float[vertices.Count * 4];
            for (int i = 0; i < vertices.Count; i++)
            {
                var v = (i < rest.Count ? rest[i] : vertices[i]) - pivot;
                packed[i * 4] = -v.X; packed[i * 4 + 1] = v.Y; packed[i * 4 + 2] = -v.Z;
                // w = 1 tells the shader the channel is there, a fursuit's fur adds its tag (#2178)
                packed[i * 4 + 3] = 1f + (fur != null && i < fur.Count ? fur[i] : 0);
            }
            arrays[(int)Mesh.ArrayType.Custom0] = packed;
            flags = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
        }
        if (bones is { Count: > 0 } && weights != null)
        {
            // a skinned figure (#1202): the vertices after the last weighed one ride on bone 0
            while (bones.Count < vertices.Count * 4) { bones.Add(0); weights.Add(bones.Count % 4 == 1 ? 1f : 0f); }
            arrays[(int)Mesh.ArrayType.Bones] = bones.ToArray();
            arrays[(int)Mesh.ArrayType.Weights] = weights.ToArray();
        }
        if (flutter is { Count: > 0 })
        {
            // turned round like the positions; w is the hem index plus one, −1 the rest of a skirt, 0 every other vertex
            while (flutter.Count < vertices.Count) flutter.Add(Vector4.Zero);
            var packed = new float[vertices.Count * 4];
            for (int i = 0; i < vertices.Count; i++)
            {
                var f = flutter[i];
                packed[i * 4] = -f.X; packed[i * 4 + 1] = f.Y; packed[i * 4 + 2] = -f.Z; packed[i * 4 + 3] = f.W;
            }
            arrays[(int)Mesh.ArrayType.Custom1] = packed;
            flags |= (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift);
        }

        if (tangents is { Count: > 0 })
        {
            while (tangents.Count < vertices.Count * 4) tangents.Add(tangents.Count % 4 is 0 or 3 ? 1f : 0f);
            var turned = tangents.ToArray();
            for (int i = 0; i < turned.Length; i += 4) { turned[i] = -turned[i]; turned[i + 2] = -turned[i + 2]; }
            arrays[(int)Mesh.ArrayType.Tangent] = turned;
        }
        else if (across == null && RealFiguresOn())
        {
            // the realistic figure shader turns a face's moves by the tangents, and warns of every mesh in its material that has none (a bike)
            var flat = new float[vertices.Count * 4];
            for (int i = 0; i < flat.Length; i += 4) flat[i] = flat[i + 3] = 1f;
            arrays[(int)Mesh.ArrayType.Tangent] = flat;
        }
        if (levels != null) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, levels, flags);
        else mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: flags);
        mesh.SurfaceSetName(mesh.GetSurfaceCount() - 1, name);
    }

    private static bool RealFiguresOn() => HumanMeshBuilder.RealFigures != HumanMeshBuilder.RealNone;

    /// <summary>
    /// Gives <paramref name="instance"/> <paramref name="body"/> on its solid surface and
    /// <paramref name="glass"/> on its panes (a mesh from <see cref="Build(Vector3)"/>).
    /// </summary>
    public static void Paint(MeshInstance3D instance, Material body, Material glass)
    {
        instance.MaterialOverride = null;
        if (instance.Mesh is not ArrayMesh mesh) return;
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            instance.SetSurfaceOverrideMaterial(i, mesh.SurfaceGetName(i).ToString() switch { GlassSurface => glass, SeamSurface => SeamMaterial, _ => body });
    }

    internal static Material SeamMaterial
    {
        get => _seamMaterial ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/real_car_seam.gdshader") };
        set => _seamMaterial = value;
    }
    private static Material? _seamMaterial;

    /// <summary>
    /// Volume enclosed by the triangles, signed by their winding: negative when every face is
    /// clockwise seen from outside (Godot's front face), positive when the mesh is inside out.
    /// </summary>
    public float SignedVolume
    {
        get
        {
            float sum = 0;
            for (int i = 0; i < _indices.Count; i += 3)
                sum += _vertices[_indices[i]].Dot(_vertices[_indices[i + 1]].Cross(_vertices[_indices[i + 2]]));
            return sum / 6f;
        }
    }

    /// <summary>
    /// <c>--meshcheck</c>: each primitive, alone and off the origin, must enclose its own volume
    /// with every face clockwise from outside — an inside-out primitive shows its far inner walls
    /// and nothing tucked into it is hidden (#54). The <see cref="Smooth"/> ones (#311) too, and
    /// every normal they write must point out of the shape. Non-zero exit on the first one that
    /// is not.
    /// </summary>
    public static int Check()
    {
        var at = new Vector3(0.3f, 1.1f, -0.7f);
        var size = new Vector3(0.4f, 0.6f, 0.8f);
        float box = size.X * size.Y * size.Z;
        float tube = Polygon(6, 0.1f) * new Vector3(0.2f, 0.9f, 0.1f).Length();
        float taper = (Polygon(6, 0.2f) + Polygon(6, 0.1f) + Mathf.Sqrt(Polygon(6, 0.2f) * Polygon(6, 0.1f))) / 3f;
        float smoothTaper = (Polygon(SmoothSides, 0.2f) + Polygon(SmoothSides, 0.1f)
            + Mathf.Sqrt(Polygon(SmoothSides, 0.2f) * Polygon(SmoothSides, 0.1f))) / 3f;
        // |x|^4 + |y|^4 + |z|^4 <= 1 fills Γ(5/4)³/Γ(7/4) = 0.810 of its box; the mesh, flat between its rings, a little less
        const float superellipsoid = 0.810f;
        Action<MeshScratch> ring = m => m.Ring(at, Vector3.Right, 0.2f, 0.3f, 0.1f, Colors.White);
        var cases = new (string Name, bool Smooth, Action<MeshScratch> Draw, float Volume, float Tolerance)[]
        {
            ("box", false, m => m.Box(at, size, Colors.White), box, 1e-4f),
            ("turned box", false, m => m.Box(at, size, Colors.White, new Basis(Vector3.Up, 0.6f)), box, 1e-4f),
            ("tube", false, m => m.Tube(at, at + new Vector3(0.2f, 0.9f, 0.1f), 0.1f, Colors.White), tube, 1e-4f),
            ("tapered tube", false, m => m.Tube(at, at + Vector3.Back, 0.2f, 0.1f, Colors.White), taper, 1e-4f),
            ("ring", false, ring, (Polygon(16, 0.3f) - Polygon(16, 0.2f)) * 0.1f, 1e-4f),
            ("smooth box", true, m => m.Box(at, size, Colors.White, new Basis(Vector3.Up, 0.6f)), box, 1e-4f),
            ("smooth tube", true, m => m.Tube(at, at + Vector3.Back, 0.2f, 0.1f, Colors.White), smoothTaper, 1e-4f),
            ("rounded box", true, m => m.RoundedBox(at, size, Colors.White, new Basis(Vector3.Up, 0.6f)),
                box * superellipsoid, box * 0.1f),
            // a 0.4 x 0.6 square prism 0.8 long, its rings wound the "wrong" way: Loft turns it out (#302)
            ("loft", false, m => m.Loft(new[]
                {
                    new[] { at, at + new Vector3(0, 0.6f, 0), at + new Vector3(0.4f, 0.6f, 0), at + new Vector3(0.4f, 0, 0) },
                    new[] { at + new Vector3(0, 0, 0.8f), at + new Vector3(0, 0.6f, 0.8f), at + new Vector3(0.4f, 0.6f, 0.8f), at + new Vector3(0.4f, 0, 0.8f) },
                }, new[] { Colors.White, Colors.White, Colors.White, Colors.White }, Colors.White), box, 1e-4f),
            // the rounded cars' (#760): a ring with normals, and the same prism with averaged ones
            ("smooth ring", true, ring, (Polygon(16, 0.3f) - Polygon(16, 0.2f)) * 0.1f, 1e-4f),
            ("averaged loft", true, m => m.Loft(new[]
                {
                    new[] { at, at + new Vector3(0, 0.6f, 0), at + new Vector3(0.4f, 0.6f, 0), at + new Vector3(0.4f, 0, 0) },
                    new[] { at + new Vector3(0, 0, 0.8f), at + new Vector3(0, 0.6f, 0.8f), at + new Vector3(0.4f, 0.6f, 0.8f), at + new Vector3(0.4f, 0, 0.8f) },
                }, new[] { Colors.White, Colors.White, Colors.White, Colors.White }, Colors.White, averaged: true), box, 1e-4f),
        };
        int failed = 0;
        foreach (var (name, smooth, draw, volume, tolerance) in cases)
        {
            var m = new MeshScratch { Smooth = smooth };
            draw(m);
            float v = m.SignedVolume;
            // one face the wrong way round takes its share off twice, so the total is off
            // the face and normal tests hold for a convex shape: all but the ring
            bool convex = draw != ring;
            bool ok = Mathf.Abs(-v - volume) < tolerance && (!convex || m.FacesOut() && m.NormalsOut());
            GD.Print($"[meshcheck] {name,-13} signed volume {v:F5} (expect -{volume:F5})  {(ok ? "ok" : "INSIDE OUT")}");
            if (!ok) failed++;
        }
        GD.Print(failed == 0 ? "[meshcheck] RESULT: every primitive faces out" : $"[meshcheck] RESULT: FAILED — {failed} inside out");
        return failed == 0 ? 0 : 1;
    }

    private Vector3 Centroid
    {
        get
        {
            var sum = Vector3.Zero;
            foreach (var v in _vertices) sum += v;
            return sum / Math.Max(1, _vertices.Count);
        }
    }

    /// <summary>Every face of a convex shape clockwise from outside: its cross product points in.</summary>
    private bool FacesOut()
    {
        var c = Centroid;
        for (int i = 0; i < _indices.Count; i += 3)
        {
            Vector3 a = _vertices[_indices[i]], b = _vertices[_indices[i + 1]], d = _vertices[_indices[i + 2]];
            if ((b - a).Cross(d - a).Dot((a + b + d) / 3f - c) > 1e-9f) return false;
        }
        return true;
    }

    /// <summary>Every normal written (a smooth primitive's) points out of a convex shape.</summary>
    private bool NormalsOut()
    {
        var c = Centroid;
        for (int i = 0; i < _normals.Count; i++)
            if (_normals[i].Dot(_vertices[i] - c) <= 0f) return false;
        return true;
    }

    /// <summary>Area of a regular polygon of <paramref name="sides"/> with corners at <paramref name="radius"/>.</summary>
    private static float Polygon(int sides, float radius) => sides / 2f * radius * radius * Mathf.Sin(Mathf.Tau / sides);

    // ---- a realistic figure (#309) -----------------------------------------------------------------------------------

    /// <summary>
    /// Bones worked out by who draws, in place of <see cref="Weigher"/>'s: a cuff or a stripe on a realistic figure bends
    /// at the elbow as softly as the sleeve under it.
    /// </summary>
    public Func<Vector3, Real.Bones4>? Soft { get; set; }

    /// <summary>
    /// Adds a realistic figure (built at rest, on its own bones). Its lighter levels go into the mesh as levels of detail; what is
    /// drawn over it afterwards (a belt, a hat) is in every one of them. One a scratch has levels; a second has its finest only.
    /// </summary>
    public void Take(Real.RealMesh m)
    {
        int start = _vertices.Count, first = m.First;
        while (_normals.Count < start) _normals.Add(NoNormal);
        while (_uvs.Count < start) _uvs.Add(Vector2.Zero);
        while (_uv2s.Count < start) _uv2s.Add(Vector2.Zero);
        while (_rest.Count < start) _rest.Add(_vertices[_rest.Count]);
        while (_flutter.Count < start) _flutter.Add(Vector4.Zero);
        while (_tangents.Count < start * 4) _tangents.Add(_tangents.Count % 4 is 0 or 3 ? 1f : 0f);
        while (_bones.Count < start * 4) { _bones.Add(0); _weights.Add(_bones.Count % 4 == 1 ? 1f : 0f); }
        for (int i = 0; i < m.P.Count; i++)
        {
            _vertices.Add(m.P[i]);
            _normals.Add(m.Nor[i]);
            _colors.Add(m.Col[i]);
            _uvs.Add(m.UV[i]);
            _uv2s.Add(m.UV2[i]);
            _rest.Add(m.P[i]);
            if (_fur.Count > 0) _fur.Add(0);
            var k = m.Mark[i];
            // the surface turns every mark round with the figure: only an eye's is a direction, the others are turned back here
            _flutter.Add(k.W == -(int)Real.RealKind.Eye ? k : new Vector4(-k.X, k.Y, -k.Z, k.W));
            var up = Real.RealMesh.Tangent(m.Nor[i]);
            _tangents.Add(up.X); _tangents.Add(up.Y); _tangents.Add(up.Z); _tangents.Add(1f);
            var b = m.Bones[i];
            _bones.Add(b.A); _bones.Add(b.B); _bones.Add(b.C); _bones.Add(b.D);
            _weights.Add(b.Wa); _weights.Add(b.Wb); _weights.Add(b.Wc); _weights.Add(b.Wd);
        }
        bool only = _ownCount == 0;
        int from = _indices.Count;
        foreach (int i in m.Tri[first]) _indices.Add(start + i);
        if (!only) return;
        (_ownFrom, _ownCount) = (from, _indices.Count - from);
        for (int level = first + 1; level < m.Tri.Length; level++)
            if (m.Tri[level].Count > 0) _levels.Add((Real.RealMesh.Edge[level], m.Tri[level].ConvertAll(i => start + i)));
    }

    /// <summary>The lighter levels' index lists by the edge length each may be drawn from, with what lies over the figure; null without a realistic figure.</summary>
    private Godot.Collections.Dictionary? Levels()
    {
        if (_ownCount == 0 || _bones.Count == 0) return null;
        var o = new Godot.Collections.Dictionary();
        var last = _indices;
        foreach (var (edge, tri) in _levels)
        {
            var all = new List<int>(tri.Count + _indices.Count - _ownCount);
            all.AddRange(_indices.GetRange(0, _ownFrom));
            all.AddRange(tri);
            all.AddRange(_indices.GetRange(_ownFrom + _ownCount, _indices.Count - _ownFrom - _ownCount));
            o[edge] = all.ToArray();
            last = all;
        }
        o[Real.RealThin.Edge] = Thin = Real.RealThin.Of(last, _vertices, _colors, _flutter, _bones, _weights);
        return o;
    }

    /// <summary>After a build, a skinned realistic figure's triangles for far off, all it wears included (<see cref="Real.RealThin"/>); null for any other mesh.</summary>
    internal int[]? Thin { get; private set; }

    /// <summary>
    /// Adds <paramref name="figure"/> (a skinned one at rest) as <paramref name="bones"/> pose it (author space, from its rest): a figure
    /// baked into another mesh (a bus's passengers, a still), its finest triangles only, nothing lower than <paramref name="floor"/> on a skirt.
    /// </summary>
    public void Bake(MeshScratch figure, ReadOnlySpan<Transform3D> bones, float floor)
    {
        int start = _vertices.Count, n = figure._vertices.Count;
        bool weighed = _bones.Count > 0;
        while (_normals.Count < start) _normals.Add(NoNormal);
        while (_uvs.Count < start) _uvs.Add(Vector2.Zero);
        while (_uv2s.Count < start) _uv2s.Add(Vector2.Zero);
        while (_rest.Count < start) _rest.Add(_vertices[_rest.Count]);
        while (_flutter.Count < start) _flutter.Add(Vector4.Zero);
        while (_tangents.Count < start * 4) _tangents.Add(_tangents.Count % 4 is 0 or 3 ? 1f : 0f);
        for (int i = 0; i < n; i++)
        {
            Vector3 p = Vector3.Zero, nn = Vector3.Zero, tt = Vector3.Zero;
            bool flat = i >= figure._normals.Count || figure._normals[i] == NoNormal;
            var normal = flat ? Vector3.Zero : figure._normals[i];
            var tangent = figure._tangents.Count > i * 4 + 3
                ? new Vector3(figure._tangents[i * 4], figure._tangents[i * 4 + 1], figure._tangents[i * 4 + 2]) : Vector3.Right;
            for (int k = 0; k < 4; k++)
            {
                float w = figure._weights[i * 4 + k];
                if (w <= 0f) continue;
                ref readonly var b = ref bones[figure._bones[i * 4 + k]];
                p += b * figure._vertices[i] * w;
                nn += b.Basis * normal * w;
                tt += b.Basis * tangent * w;
            }
            var mark = i < figure._flutter.Count ? figure._flutter[i] : Vector4.Zero;
            if (mark.W != 0f && mark.W > -1.5f) p.Y = Mathf.Max(p.Y, floor);
            _vertices.Add(p);
            _normals.Add(flat ? NoNormal : nn.Normalized());
            tt = tt.LengthSquared() > 1e-8f ? tt.Normalized() : Vector3.Right;
            _tangents.Add(tt.X); _tangents.Add(tt.Y); _tangents.Add(tt.Z); _tangents.Add(1f);
            _colors.Add(figure._colors[i]);
            _uvs.Add(i < figure._uvs.Count ? figure._uvs[i] : Vector2.Zero);
            _uv2s.Add(i < figure._uv2s.Count ? figure._uv2s[i] : Vector2.Zero);
            _rest.Add(i < figure._rest.Count ? figure._rest[i] : figure._vertices[i]);
            _flutter.Add(mark);
            if (_fur.Count > 0) _fur.Add(0);
            if (weighed) for (int k = 0; k < 4; k++) { _bones.Add(0); _weights.Add(k == 0 ? 1f : 0f); }
        }
        foreach (int i in figure._indices) _indices.Add(start + i);
    }

    private void Add(Vector3 position, Color linear)
    {
        byte fur = FurTag(linear);
        if (fur != 0) linear.A = FurAlpha;
        AddRest(position, fur);
        _vertices.Add(position);
        _colors.Add(linear);
        if (_normals.Count > 0) _normals.Add(NoNormal);
        if (_uvs.Count > 0) _uvs.Add(Vector2.Zero);
        if (_uv2s.Count > 0) _uv2s.Add(Vector2.Zero);
    }

    private void Add(Vector3 position, Color linear, Vector3 normal)
    {
        // the first normal: every vertex before it gets the one Godot would have given it
        while (_normals.Count < _vertices.Count) _normals.Add(NoNormal);
        byte fur = FurTag(linear);
        if (fur != 0) linear.A = FurAlpha;
        AddRest(position, fur);
        _vertices.Add(position);
        _colors.Add(linear);
        _normals.Add(normal);
        if (_uvs.Count > 0) _uvs.Add(Vector2.Zero);
        if (_uv2s.Count > 0) _uv2s.Add(Vector2.Zero);
    }

    // the rest position of the vertex about to be added; the first one under a map gives every
    // vertex before it its own position (a vehicle drawn first, a figure's rider after)
    private void AddRest(Vector3 position, byte fur = 0)
    {
        if (Soft is { } soft)
        {
            while (_bones.Count < _vertices.Count * 4) { _bones.Add(0); _weights.Add(_bones.Count % 4 == 1 ? 1f : 0f); }
            var b = soft(position);
            _bones.Add(b.A); _bones.Add(b.B); _bones.Add(b.C); _bones.Add(b.D);
            _weights.Add(b.Wa); _weights.Add(b.Wb); _weights.Add(b.Wc); _weights.Add(b.Wd);
        }
        else if (Weigher is { } weigher)
        {
            // a vehicle drawn before the figure rides on its origin, bone 0 at full weight
            while (_bones.Count < _vertices.Count * 4) { _bones.Add(0); _weights.Add(_bones.Count % 4 == 1 ? 1f : 0f); }
            var w = weigher.Weigh(Rest?.Part ?? 0, position, _anchor, _compact);
            _bones.Add(w.A); _bones.Add(w.B); _bones.Add(w.C); _bones.Add(w.D);
            _weights.Add(1f - w.WeightB - w.WeightC - w.WeightD); _weights.Add(w.WeightB); _weights.Add(w.WeightC); _weights.Add(w.WeightD);
        }
        else if (_bones.Count > 0)
        {
            _bones.Add(0); _bones.Add(0); _bones.Add(0); _bones.Add(0);
            _weights.Add(1f); _weights.Add(0f); _weights.Add(0f); _weights.Add(0f);
        }
        if (OverFloor)
        {
            while (_flutter.Count < _vertices.Count) _flutter.Add(Vector4.Zero);
            _flutter.Add(new Vector4(0, 0, 0, -1f));
        }
        else if (_flutter.Count > 0) _flutter.Add(Vector4.Zero);
        if (Rest is { } map)
        {
            while (_rest.Count < _vertices.Count) _rest.Add(_vertices[_rest.Count]);
            _rest.Add(map.Of(position));
        }
        else if (_rest.Count > 0) _rest.Add(position);
        if (fur != 0)
        {
            while (_fur.Count < _vertices.Count) _fur.Add(0);
            _fur.Add(fur);
        }
        else if (_fur.Count > 0) _fur.Add(0);
    }

    /// <summary>
    /// Marks vertex <paramref name="v"/> as a fluttering hem's (#1202): <paramref name="f"/> is the
    /// offset it ripples along (xyz, metres, author space) and its index round the hem plus one (w).
    /// The figure's shader ripples it (<c>shaders/body/avatar.gdshaderinc</c>, <c>skirt_flutter</c>).
    /// </summary>
    private void Flutter(int v, Vector4 f)
    {
        while (_flutter.Count < _vertices.Count) _flutter.Add(Vector4.Zero);
        _flutter[v] = f;
    }

    /// <summary>
    /// What a vertex drawn without <see cref="Smooth"/> gets in a scratch that has normals: Godot's
    /// default for a mesh without any, +Z once <see cref="AddSurface"/> turns the mesh round.
    /// </summary>
    private static readonly Vector3 NoNormal = new(0, 0, -1);

    /// <summary>The outward normal of a tapered tube's side at <paramref name="offset"/> round it.</summary>
    private static Vector3 TaperNormal(Vector3 offset, Vector3 axis, float radiusA, float radiusB, float length) =>
        (offset + axis * ((radiusA - radiusB) / length)).Normalized();

    private void SmoothTube(Vector3 a, Vector3 b, Vector3 axis, float length, float radiusA, float radiusB,
        Color linear, int sides)
    {
        var reference = Reference(axis);
        var u = axis.Cross(reference).Normalized();
        var v = axis.Cross(u);

        int start = _vertices.Count;
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides;
            var offset = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
            var n = TaperNormal(offset, axis, radiusA, radiusB, length);
            Add(a + offset * radiusA, linear, n);
            Add(b + offset * radiusB, linear, n);
        }
        for (int i = 0; i < sides; i++)
        {
            int p = start + i * 2;
            int q = start + ((i + 1) % sides) * 2;
            Quad(p, p + 1, q + 1, q);
        }

        // the caps are flat: their own vertices, facing along the axis
        int caps = _vertices.Count;
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides;
            var offset = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
            Add(a + offset * radiusA, linear, -axis);
            Add(b + offset * radiusB, linear, axis);
        }
        CapFan(caps, sides, evenOffset: 0, flip: false, linear);
        CapFan(caps, sides, evenOffset: 1, flip: true, linear);
    }

    /// <summary><see cref="Box"/> with each face its own four vertices and its own normal.</summary>
    private void FlatBox(Vector3 centre, Vector3 half, Basis basis, Color linear)
    {
        // the same faces as Box, each wound clockwise from outside: corner bits (x, y, z) and the face's normal
        ReadOnlySpan<int> faces = [0, 1, 3, 2, 4, 6, 7, 5, 0, 2, 6, 4, 1, 5, 7, 3, 2, 3, 7, 6, 0, 4, 5, 1];
        ReadOnlySpan<Vector3> normals = [Vector3.Forward, Vector3.Back, Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down];
        for (int f = 0; f < 6; f++)
        {
            int start = _vertices.Count;
            var n = (basis * normals[f]).Normalized();
            for (int k = 0; k < 4; k++)
            {
                int i = faces[f * 4 + k];
                var corner = new Vector3(
                    (i & 1) == 0 ? -half.X : half.X,
                    (i & 2) == 0 ? -half.Y : half.Y,
                    (i & 4) == 0 ? -half.Z : half.Z);
                Add(centre + basis * corner, linear, n);
            }
            Quad(start, start + 1, start + 2, start + 3);
        }
    }

    /// <summary>A triangle of a convex shape round <paramref name="centre"/>, wound clockwise from outside; slivers dropped.</summary>
    private void OutwardTriangle(int a, int b, int c, Vector3 centre)
    {
        var pa = _vertices[a];
        var cross = (_vertices[b] - pa).Cross(_vertices[c] - pa);
        if (cross.LengthSquared() < 1e-14f) return;
        // clockwise from outside is a cross product pointing in (SignedVolume)
        if (cross.Dot((pa + _vertices[b] + _vertices[c]) / 3f - centre) > 0f) (b, c) = (c, b);
        _indices.Add(a); _indices.Add(b); _indices.Add(c);
    }

    private void Quad(int a, int b, int c, int d)
    {
        _indices.Add(a); _indices.Add(b); _indices.Add(c);
        _indices.Add(a); _indices.Add(c); _indices.Add(d);
    }

    private void CapFan(int start, int sides, int evenOffset, bool flip, Color linear)
    {
        // reuse the ring vertices; a fan off vertex 0 is fine for a convex polygon
        for (int i = 1; i < sides - 1; i++)
        {
            int a = start + evenOffset;
            int b = start + i * 2 + evenOffset;
            int c = start + (i + 1) * 2 + evenOffset;
            if (flip) (b, c) = (c, b);
            _indices.Add(a); _indices.Add(b); _indices.Add(c);
        }
    }
}
