using Godot;

namespace UnitSport.Terrain.Village;

/// <summary>
/// The village dressing's pieces (#2267): low-poly boxes, prisms and blobs in vertex colours (raw linear, alpha 0: no glow, as the
/// prop shader takes them), written straight into a tile's prop mesh lists, and the solid ones' collision boxes. Each piece is
/// authored at its foot's middle, +Z its front (the street, the open side), X along it; a running piece (fence, hedge, wall,
/// woodpile) is <see cref="DressItem.Length"/> long along X. Any thread. Every piece is in the model viewer under "Village".
/// </summary>
public static partial class VillagePieces
{
    /// <summary>A piece reaches this far below its foot, so it meets the ground whatever the lattice does between its points.</summary>
    public const float Sink = 0.35f;

    private static Color C(float r, float g, float b) => new Color(r, g, b).SrgbToLinear() with { A = 0f };

    /// <summary>A colour darkened or lightened by <paramref name="k"/>, still with no glow.</summary>
    private static Color Shade(Color c, float k) => new(c.R * k, c.G * k, c.B * k, 0f);

    private static readonly Color HedgeGreen = C(0.20f, 0.38f, 0.16f), HedgeDark = C(0.15f, 0.30f, 0.12f);
    private static readonly Color PaintWhite = C(0.90f, 0.89f, 0.85f), Wood = C(0.52f, 0.38f, 0.24f), WoodDark = C(0.36f, 0.26f, 0.17f),
        WoodGrey = C(0.55f, 0.52f, 0.47f), Larch = C(0.48f, 0.32f, 0.20f);
    private static readonly Color StoneJura = C(0.70f, 0.66f, 0.56f), StoneValais = C(0.46f, 0.43f, 0.39f), StoneCap = C(0.58f, 0.56f, 0.52f);
    private static readonly Color Concrete = C(0.72f, 0.71f, 0.68f), Railing = C(0.22f, 0.23f, 0.24f);
    private static readonly Color Soil = C(0.33f, 0.23f, 0.15f), Leaf = C(0.30f, 0.52f, 0.20f), LeafPale = C(0.45f, 0.60f, 0.25f), Board = C(0.45f, 0.34f, 0.22f);
    private static readonly Color Bark = C(0.33f, 0.25f, 0.18f), Crown = C(0.25f, 0.39f, 0.17f), CrownLight = C(0.32f, 0.47f, 0.20f);
    private static readonly Color[] Fruit = [C(0.78f, 0.12f, 0.10f), C(0.85f, 0.70f, 0.15f), C(0.55f, 0.70f, 0.18f), C(0.45f, 0.18f, 0.35f)];
    private static readonly Color LogEnd = C(0.78f, 0.63f, 0.42f), LogEndDark = C(0.66f, 0.50f, 0.32f);
    private static readonly Color[] Cloth = [C(0.92f, 0.92f, 0.90f), C(0.30f, 0.45f, 0.75f), C(0.85f, 0.30f, 0.28f), C(0.95f, 0.80f, 0.25f),
        C(0.55f, 0.75f, 0.85f), C(0.90f, 0.60f, 0.70f), C(0.40f, 0.62f, 0.35f), C(0.85f, 0.85f, 0.82f)];
    private static readonly Color Wrap = C(0.92f, 0.93f, 0.90f), Straw = C(0.86f, 0.73f, 0.40f), StrawEnd = C(0.78f, 0.64f, 0.34f), WrapEnd = C(0.84f, 0.85f, 0.82f);
    private static readonly Color Granite = C(0.62f, 0.62f, 0.60f), GraniteDark = C(0.50f, 0.50f, 0.49f), Water = C(0.25f, 0.45f, 0.60f), Brass = C(0.70f, 0.58f, 0.25f);
    private static readonly Color Pole = C(0.75f, 0.75f, 0.73f);

    /// <summary>The lists a tile's dressing is drawn into, and its collision triangles.</summary>
    public sealed class Geo
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<Color> Colors = new();
        public readonly List<int> Indices = new();
        public readonly List<Vector3> Faces = new();
        public bool Mesh = true, Collision = true;
        public Transform3D T = Transform3D.Identity;

        /// <summary>
        /// The drawn ground's height at a tile-local point (x, z), when the pieces are drawn on a tile (#2570): a path, a forecourt
        /// and a door's steps follow it instead of lying as flat slabs. Null in the model viewer and the collision targets.
        /// </summary>
        public Func<Vector2, float>? Ground;

        /// <summary>Set by the realistic styles (#2885): stone and leaves go there, under materials of their own. Null in the others and in the collision pass.</summary>
        public RealGeo? Real;

        /// <summary>A face of a stone block: cut stone in the realistic styles, a <see cref="Quad"/> in the others.</summary>
        public void Block(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
        {
            if (Real != null && Mesh) Real.Quad(T, a, b, c, d, RealGeo.Cement, RealGeo.Kind.Slab);
            else Quad(a, b, c, d, col);
        }

        /// <summary>A stone block standing in the ground: cut stone in the realistic styles, a <see cref="Box"/> in the others.</summary>
        public void Block(Vector3 centre, Vector3 size, Color col)
        {
            if (Real != null && Mesh) Real.Box(T, centre, size, RealGeo.Cement, RealGeo.Kind.Slab);
            else Box(centre, size, col);
        }

        /// <summary>The ground under a point of the piece's frame, in that frame's height (NaN without <see cref="Ground"/>).</summary>
        public float GroundAt(float x, float z)
        {
            if (Ground == null) return float.NaN;
            var w = T * new Vector3(x, 0, z);
            return Ground(new Vector2(w.X, w.Z)) - T.Origin.Y;
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
        {
            if (!Mesh) return;
            int i0 = Vertices.Count;
            Vertices.Add(T * a); Vertices.Add(T * b); Vertices.Add(T * c); Vertices.Add(T * d);
            for (int k = 0; k < 4; k++) Colors.Add(col);
            // the prop material is cull_disabled: one winding does
            Indices.Add(i0); Indices.Add(i0 + 1); Indices.Add(i0 + 2);
            Indices.Add(i0); Indices.Add(i0 + 2); Indices.Add(i0 + 3);
        }

        /// <summary>
        /// A grid of <paramref name="nx"/> by <paramref name="nz"/> quads in one colour sharing their corners (a draped slab's top,
        /// #2570): (nx + 1)(nz + 1) vertices, not four a cell. <paramref name="at"/> gives corner (i, j) in the piece's frame.
        /// </summary>
        public void Lattice(int nx, int nz, Func<int, int, Vector3> at, Color col)
        {
            if (!Mesh) return;
            int i0 = Vertices.Count;
            for (int j = 0; j <= nz; j++)
                for (int i = 0; i <= nx; i++)
                {
                    Vertices.Add(T * at(i, j));
                    Colors.Add(col);
                }
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int a = i0 + j * (nx + 1) + i, b = a + 1, d = a + nx + 1, c = d + 1;
                    Indices.Add(a); Indices.Add(b); Indices.Add(c);
                    Indices.Add(a); Indices.Add(c); Indices.Add(d);
                }
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            if (!Mesh) return;
            int i0 = Vertices.Count;
            Vertices.Add(T * a); Vertices.Add(T * b); Vertices.Add(T * c);
            for (int k = 0; k < 3; k++) Colors.Add(col);
            Indices.Add(i0); Indices.Add(i0 + 1); Indices.Add(i0 + 2);
        }

        /// <summary>An axis-aligned box (in the piece's frame) from its centre and size; the sides a shade darker than the top.</summary>
        public void Box(Vector3 centre, Vector3 size, Color col, bool bottom = false)
        {
            var h = size * 0.5f;
            Vector3 P(float x, float y, float z) => centre + new Vector3(x * h.X, y * h.Y, z * h.Z);
            var side = Shade(col, 0.86f);
            Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col);
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), side);
            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), side);
            Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), Shade(side, 0.95f));
            Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), Shade(side, 0.95f));
            if (bottom) Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), side);
        }

        /// <summary>A slat seen from the front and the top only (a rail, a board): two quads where a box is five.</summary>
        public void Slat(Vector3 centre, Vector3 size, Color col)
        {
            var h = size * 0.5f;
            Vector3 P(float x, float y, float z) => centre + new Vector3(x * h.X, y * h.Y, z * h.Z);
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), Shade(col, 0.9f));
            Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col);
        }

        /// <summary>Two crossed upright quads (a fruit, a bean plant): reads as a blob from any side for eight vertices.</summary>
        public void Cross(Vector3 c, float w, float h, Color col)
        {
            Quad(c + new Vector3(-w, -h, 0), c + new Vector3(w, -h, 0), c + new Vector3(w, h, 0), c + new Vector3(-w, h, 0), col);
            Quad(c + new Vector3(0, -h, -w), c + new Vector3(0, -h, w), c + new Vector3(0, h, w), c + new Vector3(0, h, -w), Shade(col, 0.88f));
        }

        /// <summary>A box along an arbitrary edge: from <paramref name="a"/> to <paramref name="b"/>, <paramref name="w"/> by <paramref name="h"/> across.</summary>
        public void Beam(Vector3 a, Vector3 b, float w, float h, Color col)
        {
            var d = b - a;
            float len = d.Length();
            if (len < 1e-4f) return;
            var x = d / len;
            var up = Math.Abs(x.Y) > 0.9f ? Vector3.Forward : Vector3.Up;
            var z = x.Cross(up).Normalized();
            var y = z.Cross(x);
            var saved = T;
            T = T * new Transform3D(new Basis(x, y, z), (a + b) * 0.5f);
            Box(Vector3.Zero, new Vector3(len, h, w), col);
            T = saved;
        }

        /// <summary>An upright prism of <paramref name="sides"/> sides, radius r at the foot and r2 at the top.</summary>
        public void Prism(Vector3 foot, float r, float r2, float height, int sides, Color col, bool cap = true)
        {
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * Mathf.Tau / sides, a1 = (s + 1) * Mathf.Tau / sides;
                var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)); var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                float shade = 0.82f + 0.18f * (0.5f + 0.5f * Mathf.Cos(a0 - 0.8f));
                Quad(foot + d0 * r, foot + d1 * r, foot + d1 * r2 + Vector3.Up * height, foot + d0 * r2 + Vector3.Up * height, Shade(col, shade));
                if (cap) Tri(foot + Vector3.Up * height, foot + d0 * r2 + Vector3.Up * height, foot + d1 * r2 + Vector3.Up * height, col);
            }
        }

        /// <summary>A lying cylinder along X (a bale): radius r, length len, centred on <paramref name="c"/>.</summary>
        public void Drum(Vector3 c, float r, float len, int sides, Color col, Color ends)
        {
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * Mathf.Tau / sides, a1 = (s + 1) * Mathf.Tau / sides;
                var d0 = new Vector3(0, Mathf.Sin(a0), Mathf.Cos(a0)) * r; var d1 = new Vector3(0, Mathf.Sin(a1), Mathf.Cos(a1)) * r;
                var hx = new Vector3(len * 0.5f, 0, 0);
                float shade = 0.80f + 0.20f * Mathf.Max(0, Mathf.Sin((a0 + a1) * 0.5f));
                Quad(c - hx + d0, c + hx + d0, c + hx + d1, c - hx + d1, Shade(col, shade));
                Tri(c - hx, c - hx + d0, c - hx + d1, ends);
                Tri(c + hx, c + hx + d1, c + hx + d0, ends);
            }
        }

        /// <summary>A low-poly blob (a crown, a hedge's top, a cabbage): an octagonal bipyramid with a middle band, radii per axis.</summary>
        public void Blob(Vector3 c, Vector3 r, Color col, Color light, int sides = 8)
        {
            var top = c + new Vector3(0, r.Y, 0);
            var bottom = c - new Vector3(0, r.Y, 0);
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * Mathf.Tau / sides, a1 = (s + 1) * Mathf.Tau / sides;
                Vector3 Ring(float a, float y, float k) => c + new Vector3(Mathf.Cos(a) * r.X * k, y, Mathf.Sin(a) * r.Z * k);
                var u0 = Ring(a0, r.Y * 0.45f, 0.85f); var u1 = Ring(a1, r.Y * 0.45f, 0.85f);
                var l0 = Ring(a0, -r.Y * 0.35f, 0.95f); var l1 = Ring(a1, -r.Y * 0.35f, 0.95f);
                bool lit = Mathf.Cos((a0 + a1) * 0.5f - 0.8f) > 0;
                Tri(top, u1, u0, light);
                Quad(u0, u1, l1, l0, lit ? light : col);
                Tri(bottom, l0, l1, Shade(col, 0.8f));
            }
        }

        /// <summary>A collision quad in the piece's frame, both windings (a ramp walked on from above).</summary>
        public void Surface(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            if (!Collision) return;
            Vector3 A = T * a, B = T * b, C = T * c, D = T * d;
            Faces.Add(A); Faces.Add(B); Faces.Add(C);
            Faces.Add(A); Faces.Add(C); Faces.Add(D);
            Faces.Add(A); Faces.Add(C); Faces.Add(B);
            Faces.Add(A); Faces.Add(D); Faces.Add(C);
        }

        /// <summary>A solid box for collision, in the piece's frame: a fence's, a wall's, a woodpile's whole block.</summary>
        public void Solid(Vector3 centre, Vector3 size)
        {
            if (!Collision) return;
            var h = size * 0.5f;
            Vector3 P(float x, float y, float z) => T * (centre + new Vector3(x * h.X, y * h.Y, z * h.Z));
            foreach (var (a, b, c, d) in (ReadOnlySpan<(Vector3, Vector3, Vector3, Vector3)>)
            [
                // no bottom face (#2570): every solid reaches the ground or below it (Sink), nothing meets it from underneath
                (P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1)),
                (P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1)),
                (P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1)),
                (P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1)),
                (P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), P(1, -1, -1)),
            ])
            {
                Faces.Add(a); Faces.Add(b); Faces.Add(c);
                Faces.Add(a); Faces.Add(c); Faces.Add(d);
            }
        }
    }

    /// <summary>Draws (and collides) one planned piece into the tile's lists.</summary>
    public static void Emit(Geo g, DressItem it, string? canton)
    {
        g.T = new Transform3D(new Basis(Vector3.Up, it.Yaw), new Vector3(it.At.X, it.Y, it.At.Y));
        if (g.Real is { } real && g.Mesh && EmitReal(g, real, it))
        {
            g.T = Transform3D.Identity;
            return;
        }
        switch (it.Kind)
        {
            case DressKind.Hedge: Hedge(g, it.Length, it.Variant); break;
            case DressKind.PicketFence: Picket(g, it.Length, it.Variant); break;
            case DressKind.RailFence: Rails(g, it.Length, it.Variant); break;
            case DressKind.StoneWall: Wall(g, it.Length, it.Variant); break;
            case DressKind.WallFence: WallFence(g, it.Length); break;
            case DressKind.GatePosts: GatePosts(g, it.Length, (DressKind)(it.Variant & 0xFF), it.Variant >> 8); break;
            case DressKind.VegetablePatch: Patch(g, it.Variant); break;
            case DressKind.FruitTree: FruitTree(g, it.Variant); break;
            case DressKind.LaundryLine: Laundry(g, it.Length, it.Variant); break;
            case DressKind.Woodpile: Woodpile(g, it.Length, it.Variant); break;
            case DressKind.Bench: Bench(g, it.Length); break;
            case DressKind.Flag: Flag(g, it.Variant == VillagePlan.FlagCanton ? canton ?? "CH" : "CH"); break;
            case DressKind.FacadeFlag: FacadeFlag(g, it.Variant, canton); break;
            case DressKind.Flagpole: Flagpole(g, it.Variant, canton); break;
            case DressKind.HayBales: Bales(g, (int)it.Length, it.Variant); break;
            case DressKind.Fountain: Fountain(g); break;
            case DressKind.Linden: Linden(g); break;
            case DressKind.Steps: Steps(g, it.Length, (it.Variant & 4095) / 100f, (it.Variant >> 12 & 1023) / 100f, (it.Variant & VillagePlan.StepsRamp) != 0); break;
            case DressKind.RetainingWall: RetainingWall(g, it.Length, (it.Variant & 4095) / 100f, ((it.Variant >> 12) - 2048) / 100f); break;
            case DressKind.Drive: Drive(g, it.Length, it.Variant); break;
            case DressKind.Letterbox: Letterbox(g, it.Variant); break;
            case DressKind.Tractor: break;   // a dormant vehicle, drawn by the fleet
        }
        g.T = Transform3D.Identity;
    }

    // ---- the frontage ------------------------------------------------------------------------------------------------------

    /// <summary>A clipped hedge (beech or thuja), 1.1-1.5 m, 0.7 m deep, its top a little narrower.</summary>
    private static void Hedge(Geo g, float len, int variant)
    {
        float h = 1.1f + (variant & 3) * 0.12f;
        var col = (variant & 4) == 0 ? HedgeGreen : HedgeDark;
        g.Box(new Vector3(0, (h - Sink) * 0.5f, 0), new Vector3(len + 0.05f, h + Sink, 0.7f), col);
        g.Box(new Vector3(0, h + 0.06f, 0), new Vector3(len, 0.12f, 0.55f), Shade(col, 1.1f));
        g.Solid(new Vector3(0, (h - Sink) * 0.5f, 0), new Vector3(len, h + Sink, 0.7f));
    }

    /// <summary>A picket fence, 1 m: posts at the ends, two rails, pickets every 0.28 m; white-painted or plain wood.</summary>
    private static void Picket(Geo g, float len, int variant)
    {
        var col = (variant & 1) == 0 ? PaintWhite : Wood;
        float half = len * 0.5f;
        g.Box(new Vector3(-half + 0.04f, (1.05f - Sink) * 0.5f, 0), new Vector3(0.09f, 1.05f + Sink, 0.09f), Shade(col, 0.9f));
        g.Slat(new Vector3(0, 0.30f, -0.06f), new Vector3(len, 0.07f, 0.03f), Shade(col, 0.85f));
        g.Slat(new Vector3(0, 0.75f, -0.06f), new Vector3(len, 0.07f, 0.03f), Shade(col, 0.85f));
        // pickets every 0.28 m, each one quad with its top cut to a point on one side
        int n = Math.Max(1, (int)(len / 0.28f));
        for (int i = 0; i < n; i++)
        {
            float x = -half + (i + 0.5f) * len / n;
            g.Quad(new Vector3(x - 0.05f, 0.05f, 0), new Vector3(x + 0.05f, 0.05f, 0), new Vector3(x + 0.05f, 0.93f, 0), new Vector3(x - 0.05f, 1.0f, 0), col);
        }
        g.Solid(new Vector3(0, 0.45f, -0.03f), new Vector3(len, 1.0f, 0.12f));
    }

    /// <summary>A post-and-rail fence of plain or greyed wood (a pasture's, a Valais garden's): posts each end, three rails.</summary>
    private static void Rails(Geo g, float len, int variant)
    {
        var col = (variant & 2) == 0 ? WoodGrey : Larch;
        float half = len * 0.5f;
        g.Prism(new Vector3(-half + 0.06f, -Sink, 0), 0.07f, 0.07f, 1.15f + Sink, 4, col);
        foreach (float y in (ReadOnlySpan<float>)[0.35f, 0.70f, 1.02f])
            g.Slat(new Vector3(0, y, -0.06f), new Vector3(len, 0.09f, 0.05f), Shade(col, 0.9f));
        g.Solid(new Vector3(0, 0.55f, -0.03f), new Vector3(len, 1.2f, 0.14f));
    }

    /// <summary>
    /// Stone steps set into a steep stretch of footpath (#2283), as wide as the path, along +X from the foot (y 0) to
    /// <paramref name="rise"/>: treads about 32 cm deep, each level with the path's ramp at its back edge, so the first riser
    /// starts on the path below and the last tread meets the path above flush; the risers face downhill (seen from below) and
    /// reach 5 cm under the ramp. Only treads and risers, no sides: never a box standing on the path. 4 triangles a step. Not
    /// collided: a walker climbs the ramp under them, at most a riser (15 cm at most on a 45 % path) under the nose.
    /// </summary>
    private static void Steps(Geo g, float len, float rise, float width, bool ramp = false)
    {
        // a footpath's steps are not collided (its ramp under them is); a door's steps (#2570) collide as their ramp, the treads'
        // noses, so a walker climbs them and a car is not stopped by a tread
        if (ramp && g.Collision)
        {
            float h = len * 0.5f, w = width * 0.5f;
            g.Surface(new Vector3(-h, 0, -w), new Vector3(h, rise, -w), new Vector3(h, rise, w), new Vector3(-h, 0, w));
        }
        if (!g.Mesh) return;   // nothing else collided: the collision pass skips the treads (#2405)
        if (ramp && g.Ground != null && SteppedBlocks(g, len, rise, width)) return;
        int n = Math.Clamp((int)MathF.Round(len / 0.32f), 1, 64);
        float run = len / n, step = rise / n, hw = width * 0.5f, x0 = -len * 0.5f;
        for (int k = 0; k < n; k++)
        {
            float xa = x0 + k * run, xb = xa + run;
            float top = (k + 1) * step, foot = k * step - 0.05f;
            var col = (k & 1) == 0 ? StoneValais : Shade(StoneValais, 1.08f);
            g.Block(new Vector3(xa, top, -hw), new Vector3(xa, top, hw), new Vector3(xb, top, hw), new Vector3(xb, top, -hw), Shade(col, 1.12f));
            g.Block(new Vector3(xa, foot, hw), new Vector3(xa, top, hw), new Vector3(xa, top, -hw), new Vector3(xa, foot, -hw), Shade(col, 0.7f));
        }
    }

    /// <summary>
    /// A door's steps on the drawn ground (#2570): each tread a stone block whose top stays above the ground over its whole width
    /// (raised where the bank under it bulges or falls across, never lower than the tread below) and whose front and sides go
    /// down into the ground, so a flight across a bank stands on it as cut stone instead of sinking into it or leaving gaps.
    /// </summary>
    private static bool SteppedBlocks(Geo g, float len, float rise, float width)
    {
        int n = Math.Clamp((int)MathF.Round(len / 0.32f), 1, 64);
        float run = len / n, step = rise / n, hw = width * 0.5f, x0 = -len * 0.5f;
        const float clear = 0.04f, foot = 0.12f;
        float last = float.MinValue;
        for (int k = 0; k < n; k++)
        {
            float xa = x0 + k * run, xb = xa + run;
            // the ground's highest point under the tread, across and along it
            float hi = float.MinValue;
            float loA = float.MaxValue, loL = float.MaxValue, loR = float.MaxValue;
            for (int s = 0; s <= 2; s++)
            {
                float z = -hw + hw * s;
                float ga = g.GroundAt(xa, z), gb = g.GroundAt(xb, z);
                if (float.IsNaN(ga) || float.IsNaN(gb)) return false;
                hi = MathF.Max(hi, MathF.Max(ga, gb));
                loA = MathF.Min(loA, ga);
            }
            loL = MathF.Min(g.GroundAt(xa, -hw), g.GroundAt(xb, -hw));
            loR = MathF.Min(g.GroundAt(xa, hw), g.GroundAt(xb, hw));
            float top = MathF.Max(MathF.Max((k + 1) * step, hi + clear), last);
            last = top;
            var col = (k & 1) == 0 ? StoneValais : Shade(StoneValais, 1.08f);
            g.Block(new Vector3(xa, top, -hw), new Vector3(xa, top, hw), new Vector3(xb, top, hw), new Vector3(xb, top, -hw), Shade(col, 1.12f));
            // the riser, and both cheeks, down into the ground
            g.Block(new Vector3(xa, loA - foot, hw), new Vector3(xa, top, hw), new Vector3(xa, top, -hw), new Vector3(xa, loA - foot, -hw), Shade(col, 0.7f));
            g.Block(new Vector3(xa, loL - foot, -hw), new Vector3(xb, loL - foot, -hw), new Vector3(xb, top, -hw), new Vector3(xa, top, -hw), Shade(col, 0.82f));
            g.Block(new Vector3(xa, loR - foot, hw), new Vector3(xb, loR - foot, hw), new Vector3(xb, top, hw), new Vector3(xa, top, hw), Shade(col, 0.82f));
        }
        return true;
    }

    /// <summary>
    /// A dry-stone wall at a steep lane's edge (#2283), <paramref name="h"/> tall from its foot and climbing
    /// <paramref name="rise"/> along +X with the lane, 0.5 m thick, its face to +Z (the lane): dark joints with the stones laid
    /// over them in staggered courses on both faces (a parapet shows its back from below), each stone its own shade, like a
    /// house's rubble plinth; a sloped cap course. Collided as boxes stepped up its length, a metre each.
    /// </summary>
    private static void RetainingWall(Geo g, float len, float h, float rise)
    {
        float half = len * 0.5f, t = 0.25f;
        float Base(float x) => rise * x / len;
        var joint = Shade(StoneValais, 0.42f);
        // the body: both faces and the ends, the joints' colour; the top under the cap
        foreach (float z in (ReadOnlySpan<float>)[t, -t])
            g.Quad(new Vector3(-half, Base(-half) - Sink, z), new Vector3(half, Base(half) - Sink, z),
                new Vector3(half, Base(half) + h, z), new Vector3(-half, Base(-half) + h, z), joint);
        foreach (float x in (ReadOnlySpan<float>)[-half, half])
            g.Quad(new Vector3(x, Base(x) - Sink, -t), new Vector3(x, Base(x) - Sink, t), new Vector3(x, Base(x) + h, t),
                new Vector3(x, Base(x) + h, -t), Shade(joint, 1.2f));
        // the cap: sloped slabs 0.1 m thick, a little narrower than the wall
        float ch = 0.1f, cz = t - 0.03f;
        g.Quad(new Vector3(-half, Base(-half) + h + ch, -cz), new Vector3(half, Base(half) + h + ch, -cz),
            new Vector3(half, Base(half) + h + ch, cz), new Vector3(-half, Base(-half) + h + ch, cz), StoneCap);
        foreach (float z in (ReadOnlySpan<float>)[cz, -cz])
            g.Quad(new Vector3(-half, Base(-half) + h, z), new Vector3(half, Base(half) + h, z),
                new Vector3(half, Base(half) + h + ch, z), new Vector3(-half, Base(-half) + h + ch, z), Shade(StoneCap, 0.85f));
        // the stones: courses about 0.4 m high, stones 0.5-0.9 m long, staggered, a centimetre proud of each face, following the
        // slope (each stone's corners on the course lines carried up the wall's grade)
        // (none of it collided: the collision pass skips them, #2405)
        int courses = g.Mesh ? Math.Max(1, (int)MathF.Round((h + Sink * 0.5f) / 0.4f)) : 0;
        float ch2 = (h + Sink * 0.5f) / courses, gap = 0.04f;
        int salt = (int)(len * 37f) + (int)(h * 53f);
        for (int course = 0; course < courses; course++)
        {
            float y0 = -Sink * 0.5f + course * ch2 + gap * 0.5f, y1 = y0 + ch2 - gap;
            float x = -half + 0.03f + ((course & 1) == 0 ? 0f : 0.3f);
            for (int k = 0; x < half - 0.1f; k++)
            {
                int r = (k * 7 + course * 5 + salt) & 0x7fffffff;
                float w = 0.5f + (r % 5) * 0.1f;
                float x1 = Math.Min(x + w, half - 0.03f);
                var c = Shade(StoneValais, 0.72f + (r % 4) * 0.07f);
                g.Quad(new Vector3(x, Base(x) + y0, t + 0.01f), new Vector3(x1, Base(x1) + y0, t + 0.01f),
                    new Vector3(x1, Base(x1) + y1, t + 0.01f), new Vector3(x, Base(x) + y1, t + 0.01f), c);
                g.Quad(new Vector3(x1, Base(x1) + y0, -t - 0.01f), new Vector3(x, Base(x) + y0, -t - 0.01f),
                    new Vector3(x, Base(x) + y1, -t - 0.01f), new Vector3(x1, Base(x1) + y1, -t - 0.01f), Shade(c, 0.95f));
                x = x1 + gap;
            }
        }
        // collision: a box a metre (or less) along, from its lower end's foot to its higher end's top
        int pieces = Math.Max(1, (int)MathF.Ceiling(len));
        for (int i = 0; i < pieces; i++)
        {
            float xa = -half + i * len / pieces, xb = xa + len / pieces;
            float lo = Math.Min(Base(xa), Base(xb)) - Sink, hi = Math.Max(Base(xa), Base(xb)) + h + ch;
            g.Solid(new Vector3((xa + xb) * 0.5f, (lo + hi) * 0.5f, 0), new Vector3(xb - xa, hi - lo, 2f * t));
        }
    }

    /// <summary>A dry-stone wall (Jura: pale limestone) or a rubble wall (Valais: grey), 0.9 m with a cap course.</summary>
    private static void Wall(Geo g, float len, int variant)
    {
        var col = (variant & 1) == 0 ? StoneJura : StoneValais;
        float h = 0.8f + (variant >> 1 & 3) * 0.08f;
        g.Box(new Vector3(0, (h - Sink) * 0.5f, 0), new Vector3(len + 0.02f, h + Sink, 0.5f), Shade(col, 0.8f));
        g.Box(new Vector3(0, h + 0.06f, 0), new Vector3(len + 0.02f, 0.12f, 0.42f), StoneCap);
        // the stones: two staggered courses a centimetre proud of each face, every stone its own shade
        float half = len * 0.5f;
        for (int course = 0; course < 2; course++)
        {
            float y0 = 0.05f + course * h * 0.48f, y1 = y0 + h * 0.42f;
            float x = -half + (course == 0 ? 0.04f : 0.3f);
            for (int k = 0; x < half - 0.15f; k++)
            {
                float w = 0.42f + ((k * 7 + course * 3 + variant) % 5) * 0.07f;
                float x1 = Math.Min(x + w, half - 0.04f);
                var c = Shade(col, 0.9f + ((k * 5 + course * 2 + variant) % 4) * 0.06f);
                g.Quad(new Vector3(x, y0, 0.26f), new Vector3(x1, y0, 0.26f), new Vector3(x1, y1, 0.26f), new Vector3(x, y1, 0.26f), c);
                g.Quad(new Vector3(x1, y0, -0.26f), new Vector3(x, y0, -0.26f), new Vector3(x, y1, -0.26f), new Vector3(x1, y1, -0.26f), c);
                x = x1 + 0.06f;
            }
        }
        g.Solid(new Vector3(0, (h - Sink) * 0.5f, 0), new Vector3(len, h + Sink + 0.1f, 0.5f));
    }

    /// <summary>A low concrete wall with dark railings on it (a newer house's), 1.1 m in all.</summary>
    private static void WallFence(Geo g, float len)
    {
        float half = len * 0.5f;
        g.Block(new Vector3(0, (0.45f - Sink) * 0.5f, 0), new Vector3(len + 0.02f, 0.45f + Sink, 0.25f), Concrete);
        g.Slat(new Vector3(0, 1.08f, 0), new Vector3(len, 0.05f, 0.05f), Railing);
        int n = Math.Max(1, (int)(len / 0.3f));
        for (int i = 0; i < n; i++)
        {
            float x = -half + (i + 0.5f) * len / n;
            g.Quad(new Vector3(x - 0.015f, 0.45f, 0), new Vector3(x + 0.015f, 0.45f, 0), new Vector3(x + 0.015f, 1.08f, 0), new Vector3(x - 0.015f, 1.08f, 0), Railing);
        }
        g.Solid(new Vector3(0, 0.45f, 0), new Vector3(len, 1.15f, 0.25f));
    }

    /// <summary>The posts either side of a gate's opening, as the frontage they close (<paramref name="front"/>).</summary>
    private static void GatePosts(Geo g, float gap, DressKind front, int variant)
    {
        var col = front switch
        {
            DressKind.StoneWall => (variant & 1) == 0 ? StoneJura : StoneValais,
            DressKind.WallFence => Concrete,
            DressKind.Hedge => WoodDark,
            DressKind.PicketFence => (variant & 1) == 0 ? PaintWhite : Wood,
            _ => (variant & 2) == 0 ? WoodGrey : Larch,
        };
        float s = front is DressKind.StoneWall or DressKind.WallFence ? 0.40f : 0.14f;
        float h = front is DressKind.StoneWall or DressKind.WallFence ? 1.15f : 1.25f;
        foreach (float x in (ReadOnlySpan<float>)[-gap * 0.5f - s * 0.5f, gap * 0.5f + s * 0.5f])
        {
            if (front is DressKind.StoneWall or DressKind.WallFence) g.Block(new Vector3(x, (h - Sink) * 0.5f, 0), new Vector3(s, h + Sink, s), col);
            else g.Box(new Vector3(x, (h - Sink) * 0.5f, 0), new Vector3(s, h + Sink, s), col);
            g.Solid(new Vector3(x, (h - Sink) * 0.5f, 0), new Vector3(s, h + Sink, s));
        }
    }

    // ---- the garden --------------------------------------------------------------------------------------------------------

    /// <summary>A vegetable patch, 3 x 4.5 m: a board edge, dug soil, rows of greens (lettuce, cabbages, beans on sticks).</summary>
    private static void Patch(Geo g, int variant)
    {
        const float w = 3.0f, d = 4.5f;
        // the board edge, a little proud of the soil inside it
        g.Box(new Vector3(0, -0.05f, 0), new Vector3(w + 0.1f, 0.30f + Sink * 0.4f, d + 0.1f), Board);
        g.Box(new Vector3(0, 0.0f, 0), new Vector3(w, 0.22f + Sink * 0.4f, d), Soil);
        const int rows = 4;
        for (int r = 0; r < rows; r++)
        {
            float x = -w * 0.5f + (r + 0.5f) * w / rows;
            if ((variant + r) % 4 == 3)
            {
                // beans up their sticks
                for (int k = 0; k < 4; k++)
                    g.Cross(new Vector3(x, 0.9f, -d * 0.5f + (k + 0.5f) * d / 4), 0.16f, 0.75f, Leaf);
            }
            // a row of greens, lettuce or cabbages: a low ridge
            else g.Box(new Vector3(x, 0.2f, 0), new Vector3(0.38f, 0.2f, d - 0.4f), (r + variant) % 2 == 0 ? Leaf : LeafPale);
        }
    }

    // The crown every fruit tree is drawn with (FruitTree's Blob): its centre, radii and sides, which FruitSpots hangs the fruit on.
    private static readonly Vector3 FruitCrownAt = new(0, 2.7f, 0), FruitCrownR = new(1.7f, 1.3f, 1.7f);
    private const int FruitCrownSides = 6;

    /// <summary>How far a fruit's quads stay off the crown's flats at the least, m: half again the z-fight reach (8 mm).</summary>
    internal const float FruitClear = 0.012f;

    /// <summary>The fruit by variant (red apple, pear, green apple, plum, the colours of <see cref="Fruit"/>): half its width and height, m, and how many a tree bears (#3232).</summary>
    private static readonly (float W, float H, int Count)[] FruitKind = [(0.04f, 0.04f, 24), (0.035f, 0.05f, 18), (0.04f, 0.04f, 24), (0.025f, 0.028f, 32)];

    /// <summary>Half the width and height of a fruit of <paramref name="variant"/>, m.</summary>
    internal static (float W, float H) FruitSize(int variant) => (FruitKind[variant & 3].W, FruitKind[variant & 3].H);

    /// <summary>A fruit tree (red apple, pear, green apple, plum by <paramref name="variant"/>): a 1.6 m trunk, a round crown, fruit on it.</summary>
    private static void FruitTree(Geo g, int variant)
    {
        g.Prism(new Vector3(0, -Sink, 0), 0.13f, 0.10f, 1.8f + Sink, 4, Bark, cap: false);
        g.Blob(FruitCrownAt, FruitCrownR, Crown, CrownLight, sides: FruitCrownSides);
        var fruit = Fruit[variant & 3];
        var (w, h) = FruitSize(variant);
        foreach (var at in FruitSpots(variant)) g.Cross(at, w, h, fruit);
        g.Solid(new Vector3(0, 1.0f, 0), new Vector3(0.28f, 2.0f + Sink, 0.28f));
    }

    /// <summary>
    /// Where a fruit tree's fruit hang (#3232): on the crown's own surface, never off it. Most on the lower two thirds of its
    /// side band, the rest on the outer half of its underside a little below it. Each centre 0.4 of its width out from the
    /// face (not the corner: a flat of the six-sided crown is cos 30° of the corner radius out): the fruit sits on the crown
    /// and shows whole, where a centre inside left the quad facing the eye behind the leaves. On the side band at least
    /// <see cref="FruitClear"/> out (and more for the band's lean), so neither cross quad lies within z-fight reach of a flat:
    /// at 0.4 of a plum's width a quad along a ±Z flat was 6-7 mm off it and flickered (zfight check). A golden-angle spiral
    /// spreads them round the tree and up it.
    /// </summary>
    internal static List<Vector3> FruitSpots(int variant)
    {
        var (w, h, n) = FruitKind[variant & 3];
        var spots = new List<Vector3>(n);
        float cy = FruitCrownAt.Y, R = FruitCrownR.X, ry = FruitCrownR.Y;
        // Blob's rings: the lower one at -0.35 ry and 0.95 R, the upper one at +0.45 ry and 0.85 R, the bottom point at -ry
        float yLow = cy - ry * 0.35f, yUp = cy + ry * 0.45f, yBottom = cy - ry;
        float seg = Mathf.Tau / FruitCrownSides;
        // the side band's lean: how much nearer the axis its flats come per metre up, between the two rings
        float lean = (0.95f - 0.85f) * R * Mathf.Cos(seg * 0.5f) / (yUp - yLow);
        for (int k = 0; k < n; k++)
        {
            // a golden-angle spiral up the crown: the height by order, so it is never tied to the angle
            float a = k * 2.39996f + variant * 0.7f;
            float v = ((k + 0.5f) / n + variant * 0.29f) % 1f;
            bool under = v >= 0.65f;
            float y, corner; // the height and the crown's corner radius there
            if (!under) { float f = v / 0.65f * 0.66f; y = yLow + (yUp - yLow) * f; corner = R * (0.95f - 0.10f * f); }
            else { float s = (v - 0.65f) / 0.35f * 0.5f; y = yLow + (yBottom - yLow) * s; corner = R * 0.95f * (1 - s); }
            float off = a - (Mathf.Floor(a / seg) + 0.5f) * seg;
            // how far off its flat, along the flat's normal: on the side band at least FruitClear plus the band's lean over
            // half the fruit, so a cross quad that lies along the flat clears it by FruitClear at its lowest corner
            float out_ = under ? w * 0.4f : Mathf.Max(w * 0.4f, FruitClear / Mathf.Cos(Mathf.Atan(lean)) + h * lean);
            float r = (corner * Mathf.Cos(seg * 0.5f) + out_) / Mathf.Cos(off);
            spots.Add(new Vector3(Mathf.Cos(a) * r, under ? y - h * 0.4f : y, Mathf.Sin(a) * r));
        }
        return spots;
    }

    /// <summary>A laundry line: two T posts <paramref name="len"/> apart, three lines, washing pegged on them.</summary>
    private static void Laundry(Geo g, float len, int variant)
    {
        float half = len * 0.5f;
        foreach (float x in (ReadOnlySpan<float>)[-half, half])
        {
            g.Prism(new Vector3(x, -Sink, 0), 0.04f, 0.04f, 1.85f + Sink, 4, Pole);
            g.Box(new Vector3(x, 1.82f, 0), new Vector3(0.05f, 0.05f, 0.9f), Pole);
            g.Solid(new Vector3(x, 0.9f, 0), new Vector3(0.1f, 1.8f + Sink, 0.1f));
        }
        foreach (float z in (ReadOnlySpan<float>)[-0.4f, 0f, 0.4f])
            g.Box(new Vector3(0, 1.80f, z), new Vector3(len, 0.012f, 0.012f), PaintWhite);
        // the washing: shirts, towels, sheets of a few colours, on the outer lines
        int n = 5 + variant % 3;
        for (int k = 0; k < n; k++)
        {
            float x = -half + 0.4f + k * (len - 0.8f) / Math.Max(1, n - 1);
            float z = k % 2 == 0 ? -0.4f : 0.4f;
            float w = 0.45f + (k * 7 + variant) % 3 * 0.2f, h = 0.5f + (k * 5 + variant) % 3 * 0.18f;
            var col = Cloth[(k * 3 + variant) % Cloth.Length];
            // hung just under the line: a top edge inside the line's box would lie a few millimetres off its face and fight it
            const float top = 1.785f;
            g.Quad(new Vector3(x - w * 0.5f, top - h, z), new Vector3(x + w * 0.5f, top - h, z), new Vector3(x + w * 0.5f, top, z), new Vector3(x - w * 0.5f, top, z), col);
        }
    }

    /// <summary>
    /// Firewood stacked against a wall, <paramref name="len"/> long, 1.4 m high, 0.5 m deep, the log ends out; under a plank roof on
    /// some (<paramref name="variant"/> bit 0). Its back (-Z) is the wall.
    /// </summary>
    private static void Woodpile(Geo g, float len, int variant)
    {
        // a mountain village's stack (#2283, VillagePlan.WoodTall) goes up to the eave of the ground storey, deeper
        bool tall = (variant & VillagePlan.WoodTall) != 0;
        float h = tall ? 1.95f : 1.4f, d = tall ? 0.6f : 0.5f;
        g.Box(new Vector3(0, (h - Sink) * 0.5f, -d * 0.5f + 0.25f), new Vector3(len, h + Sink, d), WoodDark);
        // the log ends: staggered rows of little faces on the front (a tall stack's a little sparser: it runs longer)
        float half = len * 0.5f;
        int rows = !g.Mesh ? 0 : tall ? 5 : 4, cols = Math.Max(2, (int)(len / (tall ? 0.42f : 0.34f)));
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                float x = -half + (c + 0.5f + (r % 2) * 0.5f) * len / (cols + 0.5f);
                float y = 0.1f + (r + 0.5f) * (h - 0.1f) / rows;
                float s = 0.14f;
                var col = (r * 3 + c) % 4 == 0 ? LogEndDark : LogEnd;
                g.Quad(new Vector3(x - s, y - s, 0.26f), new Vector3(x + s, y - s, 0.26f), new Vector3(x + s, y + s, 0.26f), new Vector3(x - s, y + s, 0.26f), col);
            }
        if ((variant & 1) != 0) g.Box(new Vector3(0, h + 0.08f, 0.05f), new Vector3(len + 0.3f, 0.05f, d + 0.3f), WoodGrey);
        g.Solid(new Vector3(0, (h - Sink) * 0.5f, 0), new Vector3(len, h + Sink, d));
    }

    /// <summary>A wooden bench against the wall by the door, <paramref name="len"/> long, facing out (+Z).</summary>
    private static void Bench(Geo g, float len)
    {
        float half = len * 0.5f - 0.15f;
        g.Box(new Vector3(0, 0.45f, 0.05f), new Vector3(len, 0.05f, 0.38f), Wood);
        g.Box(new Vector3(0, 0.75f, -0.15f), new Vector3(len, 0.28f, 0.04f), Wood);
        foreach (float x in (ReadOnlySpan<float>)[-half, half])
            g.Box(new Vector3(x, (0.45f - Sink) * 0.5f, 0.0f), new Vector3(0.06f, 0.45f + Sink, 0.36f), WoodDark);
        g.Solid(new Vector3(0, (0.47f - Sink) * 0.5f, 0.03f), new Vector3(len, 0.47f + Sink, 0.4f));
    }

    /// <summary>A flag on a short pole out from the facade at the door, slanting up, the canton's or the Swiss.</summary>
    private static void Flag(Geo g, string canton)
    {
        // the pole leaves the wall (-Z) 2.6 m up, out and up at 35°, 1.6 m long; the cloth hangs from its outer end
        var root = new Vector3(0, 2.6f, -0.1f);
        var tip = root + new Vector3(0, Mathf.Sin(0.61f), Mathf.Cos(0.61f)) * 1.6f;
        g.Beam(root, tip, 0.04f, 0.04f, Pole);
        g.Box(root, new Vector3(0.12f, 0.12f, 0.06f), Railing);
        const float side = 0.9f;
        float cell = side / 6f;
        // square cloth hanging down from the pole's outer part, across the pole (in X)
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
            {
                float x0 = -side * 0.5f + i * cell, y1 = tip.Y - 0.05f - j * cell;
                float z = tip.Z - 0.1f;
                var col = CantonFlags.Cell(canton, i, j).SrgbToLinear() with { A = 0f };
                g.Quad(new Vector3(x0, y1 - cell, z), new Vector3(x0 + cell, y1 - cell, z), new Vector3(x0 + cell, y1, z), new Vector3(x0, y1, z), col);
            }
    }

    // ---- the overhead layer (#2278) ----------------------------------------------------------------------------------------

    /// <summary>
    /// One cell of a flag's 6 x 6 grid (sRGB): the Swiss flag, the canton's (<see cref="CantonFlags"/>), or a commune's: two of the
    /// heraldic colours from the variant's upper bits, split across, down or quartered (no coats of arms at this size).
    /// </summary>
    public static Color FlagCell(int variant, string? canton, int i, int j)
    {
        switch (variant & 0xFF)
        {
            case VillagePlan.FlagCanton: return CantonFlags.Cell(canton ?? "CH", i, j);
            case VillagePlan.FlagCommune:
            {
                int key = variant >> 8;
                var a = Heraldic[key % Heraldic.Length];
                var b = Heraldic[(key / Heraldic.Length + 1 + key % Heraldic.Length) % Heraldic.Length];
                if (a == b) b = Heraldic[(key + 1) % Heraldic.Length];
                return (key >> 6 & 3) switch
                {
                    0 => j < 3 ? a : b,                   // per fess
                    1 => i < 3 ? a : b,                   // per pale
                    2 => (i < 3) == (j < 3) ? a : b,      // quartered
                    _ => i + j < 6 ? a : b,               // per bend sinister
                };
            }
            default: return CantonFlags.Cell("CH", i, j);
        }
    }

    // the tinctures a commune's field takes: gules, argent, azure, or, vert, sable
    private static readonly Color[] Heraldic =
    {
        new(0.85f, 0.10f, 0.12f), new(0.96f, 0.96f, 0.94f), new(0.05f, 0.35f, 0.72f), new(0.98f, 0.80f, 0.10f),
        new(0.05f, 0.55f, 0.25f), new(0.08f, 0.08f, 0.08f),
    };

    /// <summary>
    /// A flag on a facade at the first floor: the pole leaves the wall (-Z) <see cref="VillagePlan.FacadeFlagUp"/> m over the sill, out
    /// and up at 30°, 2.2 m long; a 1.2 m square cloth hangs from its outer part, face to the street.
    /// </summary>
    private static void FacadeFlag(Geo g, int variant, string? canton)
    {
        var root = new Vector3(0, VillagePlan.FacadeFlagUp, -0.1f);
        var tip = root + new Vector3(0, Mathf.Sin(0.52f), Mathf.Cos(0.52f)) * 2.2f;
        g.Beam(root, tip, 0.05f, 0.05f, Pole);
        g.Box(root, new Vector3(0.16f, 0.16f, 0.08f), Railing);
        g.Blob(tip, new Vector3(0.06f, 0.06f, 0.06f), Brass, Brass, sides: 4);
        FlagCloth(g, variant, canton, new Vector3(0, tip.Y - 0.06f, tip.Z - 0.15f), 1.2f);
    }

    /// <summary>
    /// A freestanding flagpole, 8 m, with a 1.65 m arm at its top along X and a 1.5 m banner hanging from it (no wind, so a banner
    /// reads where a flag would droop round its pole); a collar at its foot. Collides as its shaft.
    /// </summary>
    private static void Flagpole(Geo g, int variant, string? canton)
    {
        const float h = 8f;
        g.Prism(new Vector3(0, -Sink, 0), 0.07f, 0.05f, h + Sink, 6, Pole);
        g.Prism(new Vector3(0, -Sink, 0), 0.16f, 0.16f, 0.35f + Sink, 6, Concrete);
        g.Blob(new Vector3(0, h + 0.05f, 0), new Vector3(0.09f, 0.09f, 0.09f), Brass, Brass, sides: 6);
        g.Beam(new Vector3(0, h - 0.15f, 0), new Vector3(1.65f, h - 0.15f, 0), 0.04f, 0.04f, Pole);
        // the banner across the arm, its face along Z
        const float side = 1.5f;
        float cell = side / 6f, top = h - 0.22f;
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
            {
                float x0 = 0.1f + i * cell, y1 = top - j * cell;
                var col = FlagCell(variant, canton, i, j).SrgbToLinear() with { A = 0f };
                g.Quad(new Vector3(x0, y1 - cell, 0), new Vector3(x0 + cell, y1 - cell, 0), new Vector3(x0 + cell, y1, 0), new Vector3(x0, y1, 0), col);
            }
        g.Solid(new Vector3(0, h * 0.5f, 0), new Vector3(0.2f, h + Sink, 0.2f));
    }

    /// <summary>A square cloth <paramref name="side"/> m, its top middle at <paramref name="top"/>, hanging in X (face along Z).</summary>
    private static void FlagCloth(Geo g, int variant, string? canton, Vector3 top, float side)
    {
        float cell = side / 6f;
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
            {
                float x0 = top.X - side * 0.5f + i * cell, y1 = top.Y - j * cell;
                var col = FlagCell(variant, canton, i, j).SrgbToLinear() with { A = 0f };
                g.Quad(new Vector3(x0, y1 - cell, top.Z), new Vector3(x0 + cell, y1 - cell, top.Z), new Vector3(x0 + cell, y1, top.Z), new Vector3(x0, y1, top.Z), col);
            }
    }

    // ---- the farm ----------------------------------------------------------------------------------------------------------

    /// <summary><paramref name="n"/> round bales in a row along X, 1.25 m across, wrapped white (silage) or straw (<paramref name="variant"/> 1).</summary>
    private static void Bales(Geo g, int n, int variant)
    {
        const float r = 0.62f, w = 1.2f;
        bool straw = (variant & 1) != 0;
        float len = n * 1.3f;
        for (int k = 0; k < n; k++)
        {
            float x = -len * 0.5f + (k + 0.5f) * 1.3f;
            // round bales stand on their flat end in a yard as often as they lie: every third stands
            if (k % 3 == 2)
            {
                g.Prism(new Vector3(x, -0.05f, 0), r, r, w, 8, straw ? Straw : Wrap);
            }
            else
            {
                var saved = g.T;
                g.T = g.T * new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f), Vector3.Zero);
                g.Drum(new Vector3(0, r - 0.05f, x), r, w, 8, straw ? Straw : Wrap, straw ? StrawEnd : WrapEnd);
                g.T = saved;
            }
        }
        g.Solid(new Vector3(0, r - 0.05f, 0), new Vector3(len, 2 * r, 1.25f));
    }

    // ---- the square --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A Swiss village fountain: a long stone trough (3.2 x 1.2 m, 0.8 m high) full of water, the stock at one end (a squared pillar
    /// with a cap) and a brass spout over the water. Along X.
    /// </summary>
    private static void Fountain(Geo g)
    {
        const float l = 3.2f, w = 1.2f, h = 0.8f, wall = 0.16f;
        // an open trough: its floor, four walls and the water a hand below the rim
        g.Box(new Vector3(0, (0.2f - Sink) * 0.5f, 0), new Vector3(l, 0.2f + Sink, w), Granite);
        g.Box(new Vector3(0, h * 0.5f, w * 0.5f - wall * 0.5f), new Vector3(l, h, wall), Granite);
        g.Box(new Vector3(0, h * 0.5f, -w * 0.5f + wall * 0.5f), new Vector3(l, h, wall), Granite);
        g.Box(new Vector3(l * 0.5f - wall * 0.5f, h * 0.5f, 0), new Vector3(wall, h, w - 2 * wall), Granite);
        g.Box(new Vector3(-l * 0.5f + wall * 0.5f, h * 0.5f, 0), new Vector3(wall, h, w - 2 * wall), Granite);
        float wy = h - 0.12f;
        g.Quad(new Vector3(-l * 0.5f + wall, wy, w * 0.5f - wall), new Vector3(l * 0.5f - wall, wy, w * 0.5f - wall),
            new Vector3(l * 0.5f - wall, wy, -w * 0.5f + wall), new Vector3(-l * 0.5f + wall, wy, -w * 0.5f + wall), Water);
        g.Box(new Vector3(0, h + 0.03f, w * 0.5f - wall * 0.5f), new Vector3(l, 0.06f, wall), GraniteDark);
        g.Box(new Vector3(0, h + 0.03f, -w * 0.5f + wall * 0.5f), new Vector3(l, 0.06f, wall), GraniteDark);
        // the stock at the -X end
        float sx = -l * 0.5f - 0.2f;
        g.Box(new Vector3(sx, 0.85f - Sink * 0.5f, 0), new Vector3(0.38f, 1.7f + Sink, 0.38f), Granite);
        g.Box(new Vector3(sx, 1.76f, 0), new Vector3(0.48f, 0.12f, 0.48f), GraniteDark);
        g.Blob(new Vector3(sx, 1.92f, 0), new Vector3(0.18f, 0.16f, 0.18f), GraniteDark, Granite);
        g.Beam(new Vector3(sx + 0.12f, 1.26f, 0), new Vector3(sx + 0.55f, 1.18f, 0), 0.05f, 0.05f, Brass);   // its end inside the stock, not on its face
        // the jet falling into the trough
        g.Beam(new Vector3(sx + 0.50f, 1.19f, 0), new Vector3(sx + 0.76f, wy - 0.03f, 0), 0.028f, 0.028f, Shade(Water, 1.5f));   // from inside the spout to under the surface: no end of it lies on another face
        g.Solid(new Vector3(0, (h - Sink) * 0.5f, 0), new Vector3(l, h + Sink, w));
        g.Solid(new Vector3(sx, 0.85f - Sink * 0.5f, 0), new Vector3(0.38f, 1.7f + Sink, 0.38f));
    }

    /// <summary>The village linden: a 3 m trunk 0.8 m thick, a broad crown 13 m high in all.</summary>
    private static void Linden(Geo g)
    {
        g.Prism(new Vector3(0, -Sink, 0), 0.45f, 0.35f, 3.4f + Sink, 8, Bark, cap: false);
        g.Beam(new Vector3(0, 3.0f, 0), new Vector3(1.8f, 5.0f, 0.6f), 0.3f, 0.3f, Bark);
        g.Beam(new Vector3(0, 3.0f, 0), new Vector3(-1.5f, 5.2f, -0.9f), 0.3f, 0.3f, Bark);
        g.Blob(new Vector3(0, 8.0f, 0), new Vector3(5.8f, 4.6f, 5.8f), Crown, CrownLight);
        g.Blob(new Vector3(1.6f, 10.4f, -0.8f), new Vector3(3.6f, 2.6f, 3.6f), Crown, CrownLight);
        g.Solid(new Vector3(0, 1.6f, 0), new Vector3(0.85f, 3.4f + Sink, 0.85f));
    }
}
