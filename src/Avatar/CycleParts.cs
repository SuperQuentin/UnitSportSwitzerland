using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// What the realistic bicycles and motorbikes are made of (#2864): bent pipes, turned parts, hulls lofted through rounded
/// sections, thin panels, toothed rings, chains, spokes and lettering, all smooth-shaded into one <see cref="MeshScratch"/>.
/// Authored as the rest: metres, +Z forward, +X the rider's left. Colours are sRGB; the realistic vehicle shader
/// (<c>shaders/body/vehicle_real.gdshaderinc</c>) tells the materials apart by them, so use the ones named here.
/// </summary>
internal sealed class CycleParts(bool fine)
{
    /// <summary>Rubber, plastic and leather: dark enough for the shader's matt black.</summary>
    public static readonly Color Rubber = new(0.07f, 0.07f, 0.07f), Plastic = new(0.085f, 0.085f, 0.088f);
    /// <summary>Its bright metal (polished steel) and its dull ones (cast and brushed aluminium, dark castings).</summary>
    public static readonly Color Polished = new(0.82f, 0.84f, 0.86f), Alloy = new(0.70f, 0.71f, 0.72f), Steel = new(0.62f, 0.63f, 0.66f),
        Cast = new(0.45f, 0.46f, 0.48f), Dark = new(0.42f, 0.43f, 0.45f);
    /// <summary>A lamp's glass, as its painted panes are drawn: near black, a hard shine.</summary>
    public static readonly Color Lens = new(0.20f, 0.24f, 0.30f);

    public readonly MeshScratch M = new() { Smooth = true };
    /// <summary>The full detail of Realistic+, or the lighter one of Realistic−.</summary>
    public readonly bool Fine = fine;

    /// <summary>Leaves out wheels, mudguards and their stays: a distant bike gets plain ones (<see cref="BikeMeshBuilder.DistantWheels"/>, #2952).</summary>
    public bool Bare { get; init; }

    private int N(int sides) => Fine ? sides <= 6 ? sides : (sides * 3 + 2) / 4 : Mathf.Max(3, (sides * 9 + 10) / 20);

    // ---- a grid of points ----

    /// <summary>
    /// A smooth sheet of points. <paramref name="round"/>: the columns close on themselves. Its faces look away from
    /// <paramref name="behind"/> (given per row), and a row whose points all meet closes it.
    /// </summary>
    public void Sheet(int rows, int cols, Func<int, int, Vector3> at, Func<int, Vector3> behind, Func<int, int, Color?> colour, bool round = false)
    {
        var p = new Vector3[rows * cols];
        var n = new Vector3[rows * cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) p[r * cols + c] = at(r, c);
        int wide = round ? cols : cols - 1;
        for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c < wide; c++)
            {
                int a = r * cols + c, b = r * cols + (c + 1) % cols, d = a + cols, e = b + cols;
                var f = (p[e] - p[a]).Cross(p[d] - p[b]);
                n[a] += f; n[b] += f; n[d] += f; n[e] += f;
            }
        float facing = 0f;
        for (int r = 0; r < rows; r++)
        {
            var from = behind(r);
            for (int c = 0; c < cols; c++) facing += n[r * cols + c].Dot(p[r * cols + c] - from);
        }
        for (int r = 0; r < rows; r++)
        {
            // a row drawn to a point has one normal, or its slivers each their own
            bool tip = p[r * cols].DistanceSquaredTo(p[r * cols + cols / 2]) < 1e-10f;
            var sum = Vector3.Zero;
            if (tip) for (int c = 0; c < cols; c++) sum += n[r * cols + c];
            for (int c = 0; c < cols; c++)
            {
                int i = r * cols + c;
                var v = (tip ? sum : n[i]) * (facing < 0f ? -1f : 1f);
                n[i] = v.LengthSquared() > 1e-18f ? v.Normalized() : (p[i] - behind(r)).Normalized();
            }
        }
        var index = new int[p.Length];
        var painted = new Color?[p.Length];
        int Corner(int i, Color c)
        {
            if (painted[i] == c) return index[i];
            painted[i] = c;
            return index[i] = M.Point(p[i], n[i], c.SrgbToLinear());
        }
        for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c < wide; c++)
            {
                if (colour(r, c) is not { } k) continue;
                int a = r * cols + c, b = r * cols + (c + 1) % cols;
                int pa = Corner(a, k), pb = Corner(b, k), pd = Corner(a + cols, k), pe = Corner(b + cols, k);
                M.Join(pa, pb, pe);
                M.Join(pa, pe, pd);
            }
    }

    /// <summary>A clear, bent screen on the panes' surface, seen from both sides; the colour's alpha is its tint.</summary>
    public void Screen(int rows, int cols, Func<float, float, Vector3> at, Color tint)
    {
        var c = tint.SrgbToLinear();
        foreach (float face in new[] { 1f, -1f })
        {
            var index = new int[rows * cols];
            for (int r = 0; r < rows; r++)
                for (int k = 0; k < cols; k++)
                {
                    float t = r / (rows - 1f), s = k / (cols - 1f);
                    var n = (at(t + 0.01f, s) - at(t - 0.01f, s)).Cross(at(t, s + 0.01f) - at(t, s - 0.01f)).Normalized() * face;
                    index[r * cols + k] = M.Point(at(t, s) + n * 0.001f, n, c, glass: true);
                }
            for (int r = 0; r + 1 < rows; r++)
                for (int k = 0; k + 1 < cols; k++)
                {
                    int i = r * cols + k;
                    M.Join(index[i], index[i + 1], index[i + cols + 1], glass: true);
                    M.Join(index[i], index[i + cols + 1], index[i + cols], glass: true);
                }
        }
    }

    /// <summary>A flat fan closing a ring of points, seen from <paramref name="way"/>.</summary>
    private void Cap(ReadOnlySpan<Vector3> ring, Vector3 way, Color colour)
    {
        var c = colour.SrgbToLinear();
        way = way.Normalized();
        int first = -1, last = -1;
        foreach (var p in ring)
        {
            int i = M.Point(p, way, c);
            if (first < 0) first = i;
            else if (last > first) M.Join(first, last, i);
            last = i;
        }
    }

    // ---- pipes ----

    /// <summary>A line of points rounded through its corners: <paramref name="reach"/> of each side is bent.</summary>
    public Vector3[] Bend(float reach, params Vector3[] through)
    {
        int steps = Fine ? 3 : 1;
        var to = new List<Vector3> { through[0] };
        for (int i = 1; i + 1 < through.Length; i++)
        {
            Vector3 a = through[i - 1] - through[i], b = through[i + 1] - through[i];
            float cut = Mathf.Min(reach, 0.48f * Mathf.Min(a.Length(), b.Length()));
            Vector3 p = through[i] + a.Normalized() * cut, q = through[i] + b.Normalized() * cut;
            for (int k = 0; k <= steps; k++)
            {
                float t = k / (float)steps;
                to.Add(p.Lerp(through[i], t).Lerp(through[i].Lerp(q, t), t));
            }
        }
        to.Add(through[^1]);
        return to.ToArray();
    }

    public void Pipe(Vector3 a, Vector3 b, float radius, Color colour, int sides = 10, bool caps = true) =>
        Pipe([a, b], _ => radius, colour, sides, caps);

    public void Pipe(Vector3 a, Vector3 b, float from, float to, Color colour, int sides = 12, bool caps = true) =>
        Pipe([a, b], t => Mathf.Lerp(from, to, t), colour, sides, caps);

    public void Pipe(Vector3[] path, float radius, Color colour, int sides = 8, bool caps = true) =>
        Pipe(path, _ => radius, colour, sides, caps);

    /// <summary>
    /// A pipe along <paramref name="path"/>, its radius by the share of its length. <paramref name="flat"/> squashes it along
    /// <paramref name="thin"/>: an oval tube, a lever, a crank.
    /// </summary>
    public void Pipe(Vector3[] path, Func<float, float> radius, Color colour, int sides = 10, bool caps = true, float flat = 1f, Vector3 thin = default)
    {
        sides = N(sides);
        var along = new float[path.Length];
        for (int i = 1; i < path.Length; i++) along[i] = along[i - 1] + path[i].DistanceTo(path[i - 1]);
        var rings = new Vector3[path.Length][];
        Vector3 u = default;
        for (int i = 0; i < path.Length; i++)
        {
            var way = (path[Mathf.Min(i + 1, path.Length - 1)] - path[Mathf.Max(i - 1, 0)]).Normalized();
            var hint = i > 0 ? u : thin != default ? thin : Mathf.Abs(way.X) < 0.8f ? Vector3.Right : Vector3.Up;
            u = (hint - way * hint.Dot(way)).Normalized();
            var v = way.Cross(u);
            float r = radius(along[^1] > 0f ? along[i] / along[^1] : 0f);
            rings[i] = new Vector3[sides];
            for (int k = 0; k < sides; k++)
            {
                float a = Mathf.Tau * k / sides;
                rings[i][k] = path[i] + u * (Mathf.Cos(a) * r * flat) + v * (Mathf.Sin(a) * r);
            }
        }
        Sheet(path.Length, sides, (r, c) => rings[r][c], r => path[r], (_, _) => colour, round: true);
        if (!caps) return;
        Cap(rings[0], path[0] - path[1], colour);
        Cap(rings[^1], path[^1] - path[^2], colour);
    }

    /// <summary>A coil spring round the line from <paramref name="a"/> to <paramref name="b"/>.</summary>
    public void Spring(Vector3 a, Vector3 b, float radius, float wire, int turns, Color colour)
    {
        var way = (b - a).Normalized();
        var u = way.Cross(Vector3.Right).Normalized();
        var v = way.Cross(u);
        int per = Fine ? 12 : 7;
        var path = new Vector3[turns * per + 1];
        for (int i = 0; i < path.Length; i++)
        {
            float t = Mathf.Tau * i / per;
            path[i] = a.Lerp(b, i / (float)(path.Length - 1)) + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * radius;
        }
        Pipe(path, wire, colour, 6, caps: false);
    }

    // ---- turned parts ----

    /// <summary>
    /// A profile turned about <paramref name="axis"/> through <paramref name="centre"/>: points (along the axis, radius), walked so
    /// that the outside is on the left of the way (outward along +axis at a steady radius). A corner sharper than 50° stays an edge.
    /// </summary>
    public void Lathe(Vector3 centre, Vector3 axis, int sides, Func<int, Color> colour, params (float X, float R)[] profile)
    {
        sides = N(sides);
        axis = axis.Normalized();
        var u = axis.Cross(Mathf.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Forward).Normalized();
        var v = axis.Cross(u);
        Vector2 One(int k)
        {
            var (a, b) = (profile[k], profile[k + 1]);
            return new Vector2(a.R - b.R, b.X - a.X).Normalized();
        }
        for (int k = 0; k + 1 < profile.Length; k++)
        {
            var own = One(k);
            Vector2 With(int q) => q >= 0 && q + 1 < profile.Length && One(q).Dot(own) > 0.64f ? (own + One(q)).Normalized() : own;
            Vector2 na = With(k - 1), nb = With(k + 1);
            var c = colour(k).SrgbToLinear();
            int pa = 0, pb = 0;
            for (int i = 0; i <= sides; i++)
            {
                float t = Mathf.Tau * i / sides;
                var way = u * Mathf.Cos(t) + v * Mathf.Sin(t);
                int a = M.Point(centre + axis * profile[k].X + way * profile[k].R, axis * na.X + way * na.Y, c);
                int b = M.Point(centre + axis * profile[k + 1].X + way * profile[k + 1].R, axis * nb.X + way * nb.Y, c);
                if (i > 0) { M.Join(pa, pb, b); M.Join(pa, b, a); }
                (pa, pb) = (a, b);
            }
        }
    }

    public void Lathe(Vector3 centre, Vector3 axis, int sides, Color colour, params (float X, float R)[] profile) =>
        Lathe(centre, axis, sides, _ => colour, profile);

    /// <summary>
    /// A tyre about the X axis: round, <paramref name="width"/> wide and <paramref name="height"/> high over the rim's edge.
    /// <paramref name="stripe"/>: a reflecting line on its sidewalls.
    /// </summary>
    public void Tyre(Vector3 centre, float radius, float width, float height, int sides, Color? stripe = null)
    {
        int steps = Fine ? 8 : 6;
        var profile = new (float, float)[steps + 1];
        float middle = radius - Mathf.Min(width * 0.5f, height * 0.55f), up = radius - middle, down = middle - (radius - height);
        for (int i = 0; i <= steps; i++)
        {
            float a = Mathf.Lerp(-2.45f, 2.45f, i / (float)steps);   // from one bead over the tread to the other
            float y = Mathf.Cos(a);
            profile[i] = (Mathf.Sin(a) * width * 0.5f, middle + (y > 0f ? y * up : y / 0.77f * down));
        }
        Lathe(centre, Vector3.Right, sides, k => stripe is { } s && (k == 1 || k == steps - 2) ? s : Rubber, profile);
    }

    /// <summary>A brake disc about the X axis: a drilled band on swept arms.</summary>
    public void BrakeDisc(Vector3 centre, float radius, float band, float thick, float hub, int arms, Color armColour)
    {
        float half = thick * 0.5f, inner = radius - band;
        if (!Fine)
        {
            Lathe(centre, Vector3.Right, 40, Steel, (-half, inner), (-half, radius), (half, radius), (half, inner), (-half, inner));
        }
        else
        {
            // two faces of quads, one left out in turn for each hole, and the band's two edges
            int n = radius > 0.1f ? 48 : 36;
            foreach (float side in new[] { -1f, 1f })
                Sheet(4, n, (r, c) => centre + new Vector3(side * half, 0, 0) + Way(c / (float)n + r * 0.004f) * (inner + band * r switch { 0 => 0f, 1 => 0.36f, 2 => 0.64f, _ => 1f }),
                    _ => centre, (r, c) => r == 1 && c % 3 == 0 ? null : Steel, round: true);
            Lathe(centre, Vector3.Right, n, Steel, (-half, radius), (half, radius));
            Lathe(centre, Vector3.Right, n, Steel, (half, inner), (-half, inner));
        }
        for (int i = 0; i < arms; i++)
        {
            float a = i / (float)arms;
            Pipe([centre + Way(a) * hub, centre + Way(a + 0.045f) * ((hub + inner) * 0.5f), centre + Way(a + 0.06f) * (inner + band * 0.3f)],
                _ => radius * 0.05f, armColour, 4, caps: false, flat: thick / (radius * 0.1f), thin: Vector3.Right);
        }
        Lathe(centre, Vector3.Right, 20, armColour, (-half * 1.6f, hub * 0.4f), (-half * 1.6f, hub * 1.1f), (half * 1.6f, hub * 1.1f), (half * 1.6f, hub * 0.4f));
    }

    /// <summary>Round the X axis, <paramref name="turn"/> in whole turns: 0 up, a quarter forward.</summary>
    public static Vector3 Way(float turn) => new(0, Mathf.Cos(turn * Mathf.Tau), Mathf.Sin(turn * Mathf.Tau));

    /// <summary>
    /// Wire spokes from the hub's two flanges to the rim, crossing. <paramref name="lace"/>: how far round the hub a spoke leaves
    /// ahead of or behind where it meets the rim, in turns.
    /// </summary>
    public void Spokes(Vector3 centre, int count, float flange, float hub, float rim, float thick, float lace, Color colour)
    {
        for (int i = 0; i < count; i++)
        {
            float at = i / (float)count, side = i % 2 == 0 ? 1f : -1f, turn = i % 4 < 2 ? lace : -lace;
            var from = centre + new Vector3(side * flange, 0, 0) + Way(at + turn) * hub;
            var to = centre + new Vector3(side * 0.004f, 0, 0) + Way(at) * rim;
            Pipe([from, to], _ => thick, colour, 3, caps: false);
        }
    }

    // ---- the drive ----

    /// <summary>A toothed ring about the X axis: both faces from <paramref name="inner"/> to the teeth.</summary>
    public void Sprocket(Vector3 centre, int teeth, float pitchRadius, float inner, float thick, Color colour, bool bothSides = true)
    {
        int n = Fine ? teeth * 2 : Mathf.Max(teeth, 12);
        float tooth = Fine ? pitchRadius * 0.012f + 0.0022f : 0f;
        Vector3 Edge(int i) => Way(i / (float)n) * (pitchRadius + (i % 2 == 0 ? tooth : -tooth));
        foreach (float side in bothSides ? new[] { -1f, 1f } : new[] { -1f })
            Sheet(2, n, (r, c) => centre + new Vector3(side * thick * 0.5f, 0, 0) + (r == 0 ? Way(c / (float)n) * inner : Edge(c)),
                _ => centre, (_, _) => colour, round: true);
        // a cog among others shows no edge
        if (bothSides) Sheet(2, n, (r, c) => centre + new Vector3((r - 0.5f) * thick, 0, 0) + Edge(c), r => centre, (_, _) => colour, round: true);
    }

    /// <summary>
    /// A chain round wheels about the X axis, each (centre, radius, x); a negative radius is passed on its other side. In order
    /// rearward over the top. Drawn as its links, every other one wider, or as a plain band.
    /// </summary>
    public void Chain(float pitch, float width, float height, Color colour, params (Vector2 At, float R, float X)[] wheels)
    {
        // At is (z, y)
        int n = wheels.Length;
        var normal = new Vector2[n];   // the way out of the run from wheel i to the next
        for (int i = 0; i < n; i++)
        {
            var d = wheels[(i + 1) % n].At - wheels[i].At;
            float k = Mathf.Clamp((wheels[i].R - wheels[(i + 1) % n].R) / d.Length(), -1f, 1f);
            d = d.Normalized();
            normal[i] = d * k + new Vector2(d.Y, -d.X) * Mathf.Sqrt(1f - k * k);
        }
        var path = new List<(Vector2 At, float X)>();
        for (int i = 0; i < n; i++)
        {
            var (at, r, x) = wheels[i];
            float a = normal[(i + n - 1) % n].Angle(), b = normal[i].Angle();
            float turn = r > 0f ? Mathf.PosMod(b - a, Mathf.Tau) : -Mathf.PosMod(a - b, Mathf.Tau);
            if (Mathf.Abs(turn) > Mathf.Tau * 0.95f) turn = 0f;   // a wheel it only brushes
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(turn) / 0.2f));
            for (int k = 0; k <= steps; k++)
                path.Add((at + Vector2.FromAngle(a + turn * k / steps) * r, x));
        }
        path.Add(path[0]);
        float total = 0f;
        for (int i = 1; i < path.Count; i++) total += path[i].At.DistanceTo(path[i - 1].At);
        int links = Mathf.Max(2, Mathf.RoundToInt(total / (Fine ? pitch : pitch * 4f)));
        var pins = new (Vector2 At, float X)[links + 1];
        float walked = 0f;
        for (int i = 1, k = 0; i < path.Count; i++)
        {
            float step = path[i].At.DistanceTo(path[i - 1].At);
            for (; k <= links && total * k / links <= walked + step + 1e-6f; k++)
            {
                float t = step > 0f ? (total * k / links - walked) / step : 0f;
                pins[k] = (path[i - 1].At.Lerp(path[i].At, t), Mathf.Lerp(path[i - 1].X, path[i].X, t));
            }
            walked += step;
        }
        pins[links] = pins[0];
        for (int i = 0; i < links; i++)
        {
            var (a, b) = (pins[i], pins[i + 1]);
            var way = (b.At - a.At).Normalized();
            var out2 = new Vector2(way.Y, -way.X) * (height * 0.5f);
            float half = width * 0.5f * (Fine && i % 2 == 0 ? 0.68f : 1f);
            var over = way * (Fine ? pitch * 0.22f : 0f);
            Vector3 P(Vector2 q, float x) => new(x, q.Y, q.X);
            var c = colour.SrgbToLinear();
            void Face(Vector3 p, Vector3 q, Vector3 r, Vector3 s, Vector3 out3)
            {
                int i0 = M.Point(p, out3, c), i1 = M.Point(q, out3, c), i2 = M.Point(r, out3, c), i3 = M.Point(s, out3, c);
                M.Join(i0, i1, i2);
                M.Join(i0, i2, i3);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                Face(P(a.At - over + out2, a.X + s * half), P(b.At + over + out2, b.X + s * half), P(b.At + over - out2, b.X + s * half), P(a.At - over - out2, a.X + s * half), new Vector3(s, 0, 0));
                Face(P(a.At - over + out2 * s, a.X - half), P(b.At + over + out2 * s, b.X - half), P(b.At + over + out2 * s, b.X + half), P(a.At - over + out2 * s, a.X + half), P(out2 * s, 0f).Normalized());
            }
        }
    }

    // ---- hulls and panels ----

    /// <summary>One section of a <see cref="Hull"/>: its middle, half width, height over and under the middle, and how square it is (2 round).</summary>
    public readonly record struct Slice(Vector3 At, float Half, float Up, float Down, float Square = 2.4f);

    /// <summary>
    /// A closed body lofted smoothly through sections that stand square to its line, each mirrored about the middle plane or, off
    /// it, about its own. Its ends are rounded over. <paramref name="colour"/>: by the share of its length and of its way round (0 the top).
    /// </summary>
    public void Hull(Func<float, float, Color> colour, params Slice[] slices)
    {
        int cols = Fine ? 16 : 10, between = Fine ? 3 : 2;
        var all = new List<(Slice S, float T)>();
        float whole = slices.Length - 1;
        for (int i = 0; i + 1 < slices.Length; i++)
        {
            Slice a = slices[Mathf.Max(i - 1, 0)], b = slices[i], c = slices[i + 1], d = slices[Mathf.Min(i + 2, slices.Length - 1)];
            for (int k = 0; k < between; k++)
            {
                float t = k / (float)between;
                float Q(float p, float q, float r, float s) => Mathf.CubicInterpolate(q, r, p, s, t);
                all.Add((new Slice(new Vector3(Q(a.At.X, b.At.X, c.At.X, d.At.X), Q(a.At.Y, b.At.Y, c.At.Y, d.At.Y), Q(a.At.Z, b.At.Z, c.At.Z, d.At.Z)),
                    Mathf.Max(Q(a.Half, b.Half, c.Half, d.Half), 0.001f), Mathf.Max(Q(a.Up, b.Up, c.Up, d.Up), 0.001f),
                    Mathf.Max(Q(a.Down, b.Down, c.Down, d.Down), 0.001f), Mathf.Lerp(b.Square, c.Square, t)), (i + t) / whole));
            }
        }
        all.Add((slices[^1], 1f));
        // the ends rolled over: three smaller sections a little further out, to a point
        void End(bool first)
        {
            var (s, t) = first ? all[0] : all[^1];
            var way = (first ? all[0].S.At - all[1].S.At : all[^1].S.At - all[^2].S.At).Normalized();
            float roll = Mathf.Min(s.Half, (s.Up + s.Down) * 0.5f) * 0.35f;
            foreach (var (o, k) in Fine ? new[] { (0.6f, 0.85f), (1f, 0f) } : new[] { (0.8f, 0.7f), (1f, 0f) })
            {
                var e = (new Slice(s.At + way * (roll * o), s.Half * k, s.Up * k, s.Down * k, s.Square), t);
                if (first) all.Insert(0, e); else all.Add(e);
            }
        }
        End(true);
        End(false);
        var ups = new Vector3[all.Count];
        for (int i = 0; i < all.Count; i++)
        {
            var way = all[Mathf.Min(i + 1, all.Count - 1)].S.At - all[Mathf.Max(i - 1, 0)].S.At;
            var side = Mathf.Abs(way.Normalized().X) > 0.9f ? Vector3.Forward : Vector3.Right;
            ups[i] = way.Cross(side).Normalized();
            // a hull standing on its end has its front for a top
            if (ups[i].Y < -0.02f || (Mathf.Abs(ups[i].Y) <= 0.02f && ups[i].Z < 0f)) ups[i] = -ups[i];
        }
        Sheet(all.Count, cols, (r, c) =>
        {
            var s = all[r].S;
            float a = Mathf.Tau * c / cols, sin = Mathf.Sin(a), cos = Mathf.Cos(a), e = 2f / s.Square;
            float x = Mathf.Sign(sin) * Mathf.Pow(Mathf.Abs(sin), e) * s.Half, y = Mathf.Sign(cos) * Mathf.Pow(Mathf.Abs(cos), e) * (cos > 0f ? s.Up : s.Down);
            return s.At + (Mathf.Abs(ups[r].X) > 0.9f ? Vector3.Forward : Vector3.Right) * x + ups[r] * y;
        }, r => all[r].S.At, (r, c) => colour(all[r].T, (c + 0.5f) / cols), round: true);
    }

    public void Hull(Color colour, params Slice[] slices) => Hull((_, _) => colour, slices);

    /// <summary>A rounded block: a casting, a housing, a pad.</summary>
    public void Block(Vector3 centre, Vector3 size, Color colour, Basis? turned = null, float round = 0.25f)
    {
        var q = turned ?? Basis.Identity;
        float edge = Mathf.Min(size.X, Mathf.Min(size.Y, size.Z)) * round;
        int corner = Fine ? 3 : 2, cols = corner * 4;
        // from the bottom up: the rounded foot, the walls, the rounded top
        var profile = new List<(float Y, float In)>();
        for (int i = 0; i < corner; i++) { float a = Mathf.Pi * 0.5f * i / (corner - 1f); profile.Add((-size.Y * 0.5f + edge * (1f - Mathf.Sin(a)), edge * (1f - Mathf.Cos(a)))); }
        profile.Reverse();
        for (int i = corner - 1; i >= 0; i--) profile.Add((-profile[i].Y, profile[i].In));
        Vector3 At(int r, int c)
        {
            int k = c / corner;
            float a = Mathf.Pi * 0.5f * (k + (c % corner) / (corner - 1f));
            var (y, inset) = profile[r];
            float sx = k is 0 or 3 ? 1f : -1f, sz = k is 0 or 1 ? 1f : -1f, rad = edge - inset;
            return centre + q * new Vector3(sx * (size.X * 0.5f - edge) + Mathf.Cos(a) * rad, y, sz * (size.Z * 0.5f - edge) + Mathf.Sin(a) * rad);
        }
        Sheet(profile.Count, cols, At, r => centre + q * new Vector3(0, profile[r].Y * 0.5f, 0), (_, _) => colour, round: true);
        var ring = new Vector3[cols];
        foreach (int r in new[] { 0, profile.Count - 1 })
        {
            for (int c = 0; c < cols; c++) ring[c] = At(r, c);
            Cap(ring, q * new Vector3(0, r == 0 ? -1f : 1f, 0), colour);
        }
    }

    /// <summary>
    /// A thin panel: its outer face, an inner one <paramref name="thick"/> behind it, and the edge between. <paramref name="mirror"/>:
    /// drawn on either side of the machine.
    /// </summary>
    public void Panel(int rows, int cols, Func<float, float, Vector3> at, float thick, Vector3 behind, Func<float, float, Color?> colour, Color inside, bool mirror = true)
    {
        if (!Fine) (rows, cols) = ((rows + 1) / 2 + 1, (cols + 1) / 2 + 1);
        foreach (float side in mirror ? new[] { 1f, -1f } : new[] { 1f })
        {
            Vector3 On(int r, int c) { var p = at(r / (rows - 1f), c / (cols - 1f)); return p with { X = p.X * side }; }
            var back = behind with { X = behind.X * side };
            Vector3 In(int r, int c)
            {
                var p = On(r, c);
                var n = (On(Mathf.Min(r + 1, rows - 1), c) - On(Mathf.Max(r - 1, 0), c)).Cross(On(r, Mathf.Min(c + 1, cols - 1)) - On(r, Mathf.Max(c - 1, 0)));
                if (n.LengthSquared() < 1e-14f) return p;
                n = n.Normalized();
                return p - n * (n.Dot(p - back) < 0f ? -thick : thick);
            }
            Color? Hue(int r, int c) => colour((r + 0.5f) / (rows - 1f), (c + 0.5f) / (cols - 1f));
            Sheet(rows, cols, On, _ => back, Hue, round: false);
            // the inner face looks at what is behind it
            Sheet(rows, cols, In, r => In(r, cols / 2) * 2f - back, (r, c) => Hue(r, c) == null ? null : inside);
            var middle = On(rows / 2, cols / 2);
            Sheet(2, cols, (r, c) => r == 0 ? On(0, c) : In(0, c), _ => middle, (_, c) => Hue(0, c));
            Sheet(2, cols, (r, c) => r == 0 ? On(rows - 1, c) : In(rows - 1, c), _ => middle, (_, c) => Hue(rows - 2, c));
            Sheet(2, rows, (r, c) => r == 0 ? On(c, 0) : In(c, 0), _ => middle, (_, c) => Hue(c, 0));
            Sheet(2, rows, (r, c) => r == 0 ? On(c, cols - 1) : In(c, cols - 1), _ => middle, (_, c) => Hue(c, cols - 2));
        }
    }

    /// <summary>
    /// A mudguard over a wheel about the X axis, from one angle to the other (degrees, 0 up, forward positive), curved over the tyre.
    /// </summary>
    public void Mudguard(Vector3 axle, float radius, float half, float drop, float fromDeg, float toDeg, Color colour, float thick = 0.003f, int along = 0, int over = 0)
    {
        if (Bare) return;
        Panel(along > 0 ? along : Fine ? 18 : 16, over > 0 ? over : Fine ? 7 : 5, (t, s) =>
        {
            float across = s * 2f - 1f, ends = Mathf.Min(1f, 6f * Mathf.Min(t, 1f - t) + 0.55f);
            return axle + new Vector3(across * half * ends, 0, 0) + Way(Mathf.Lerp(fromDeg, toDeg, t) / 360f) * (radius - drop * Mathf.Pow(Mathf.Abs(across), 2.2f));
        }, thick, axle, (_, _) => colour, Plastic, mirror: false);
    }

    // ---- lettering ----

    private const string Glyphs = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    // seven rows of five dots each, the top row first, two hexadecimal digits a row
    private static readonly string[] Dots =
    [
        "0E11131519110E", "040C040404040E", "0E11010204081F", "1F02040201110E", "02060A121F0202", "1F101E0101110E", "0608101E11110E", "1F010204080808", "0E11110E11110E", "0E11110F01020C",
        "0E11111F111111", "1E11111E11111E", "0E11101010110E", "1C12111111121C", "1F10101E10101F", "1F10101E101010", "0E11101711110F", "1111111F111111", "0E04040404040E", "0702020202120C",
        "11121418141211", "1010101010101F", "111B1515111111", "11111915131111", "0E11111111110E", "1E11111E101010", "0E11111115120D", "1E11111E141211", "0F10100E01011E", "1F040404040404",
        "1111111111110E", "11111111110A04", "11111115151B11", "11110A040A1111", "11110A04040404", "1F01020408101F",
    ];

    /// <summary>
    /// Letters and figures on a surface: <paramref name="on"/> gives the point and the way out for a place in the text, both in
    /// letter heights, along from its middle and up from its middle. Lifted a millimetre off it.
    /// </summary>
    public void Letter(string text, Func<float, float, (Vector3 At, Vector3 Out)> on, Color colour, float lift = 0.001f)
    {
        var c = colour.SrgbToLinear();
        float wide = (text.Length * 6 - 1) / 7f;
        for (int i = 0; i < text.Length; i++)
        {
            int g = Glyphs.IndexOf(text[i]);
            if (g < 0) continue;
            for (int row = 0; row < 7; row++)
            {
                int dots = Convert.ToInt32(Dots[g].Substring(row * 2, 2), 16);
                for (int k = 0; k < 5; k++)
                {
                    if ((dots >> (4 - k) & 1) == 0) continue;
                    int from = k;
                    while (k < 4 && (dots >> (3 - k) & 1) == 1) k++;
                    float x0 = (i * 6 + from) / 7f - wide * 0.5f, x1 = (i * 6 + k + 1) / 7f - wide * 0.5f, y1 = 0.5f - row / 7f, y0 = y1 - 1f / 7f;
                    int Corner(float x, float y) { var (p, n) = on(x, y); return M.Point(p + n * lift, n, c); }
                    int a = Corner(x0, y0), b = Corner(x1, y0), d = Corner(x1, y1), e = Corner(x0, y1);
                    M.Join(a, b, d);
                    M.Join(a, d, e);
                }
            }
        }
    }
}
