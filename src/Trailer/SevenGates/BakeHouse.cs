using System;
using Godot;

namespace UnitSport.Trailer;

// the shop's breads, for the bakehouse's shelves too
public sealed partial class BakeryFront
{
    internal static void ShelfLoaf(FilmMesh m, Vector3 at, float length, float turn) => Loaf(m, at, length, turn);
    internal static void ShelfWreath(FilmMesh m, Vector3 at, float radius) => Wreath(m, at, radius);
    internal static void ShelfBasket(FilmMesh m, Vector3 at, float radius, int seed, bool sticks) => Basket(m, at, radius, seed, sticks);
}

/// <summary>
/// The bakehouse of the Echallens bakery (#3150), seen from inside: 7.2 x 10 m, 3.5 m high, origin at the middle of the
/// floor, the oven wall toward -Z, the door toward +Z. From <see cref="BreaksAt"/> the floor before the right half of the
/// oven wall bursts open round <see cref="Hole"/> (the Gate is the shot's own).
/// </summary>
public sealed partial class BakeHouse : Node3D, IFilmPiece
{
    public const float FloorTop = 0.02f;
    /// <summary>The middle of the worktable's top: 1.9 m along x, 0.85 along z.</summary>
    public static readonly Vector3 Table = new(-1.5f, 0.92f, -1.0f);
    /// <summary>The middle of the hole in the floor, about 2.6 x 1.6 m.</summary>
    public static readonly Vector3 Hole = new(1.0f, FloorTop, -3.2f);

    private const float HalfW = 3.6f, HalfD = 5f, High = 3.5f, OvenX = -1.9f, OvenFace = -4.4f, Sill = 0.95f;
    private const float HoleX = 1.3f, HoleZ = 0.8f;
    private const int Slabs = 13, Stones = 34, Flames = 7;

    private static readonly Color Plaster = new("d6b47e"), PlasterDark = new("c29d6c"), Beam = new("3d2616"), Wood = new("6a4226"),
        WoodPale = new("a8713c"), Stone = new("9a9388"), StoneDark = new("6f6a62"), Brick = new("a8492c"), Mortar = new("4a2c20"),
        Iron = new("2b282c"), Copper = new("c4713a"), Sack = new("cbae7a"), Flour = new("f7f0dc"), Crust = new("b9732f"),
        Night = new("101c4a"), Linen = new("efe4cc"), Red = new("b32a26"), Green = new("2f5d42"), Soot = new("1c100c");

    /// <summary>When the floor bursts (seconds of the shot).</summary>
    public double BreaksAt { get; init; } = double.PositiveInfinity;

    /// <summary>The door's leaves shut; they stand open against the wall otherwise.</summary>
    public bool DoorShut { get; init; }

    /// <summary>The same room two hundred years ago: candles, iron for copper, no lamp.</summary>
    public bool Old { get; init; }

    /// <summary>Scales the soft light over the front half of the room.</summary>
    public float Fill { get; init; } = 1f;

    /// <summary>Without front wall, ceiling and beams, to be looked into from outside.</summary>
    public bool Open { get; init; }

    public Func<Vector3, float>? Floor { set { } }

    private readonly Node3D[] _flames = new Node3D[Flames];
    private readonly Node3D[] _slabs = new Node3D[Slabs];
    private readonly Node3D[] _candles = new Node3D[3];
    private readonly OmniLight3D[] _candleLights = new OmniLight3D[3];
    private Node3D _patch = null!, _hole = null!;
    private MultiMeshInstance3D _stones = null!;
    private OmniLight3D _fire = null!, _red = null!, _fill = null!;
    private OmniLight3D? _lamp;
    private bool _built;

    // built on entering the tree (or the first Show), when the init flags are known
    public override void _Ready() => Build();

    private void Build()
    {
        if (_built) return;
        _built = true;
        var room = new FilmMesh();
        var glow = new FilmMesh();
        FloorStones(room);
        Walls(room);
        Oven(room, glow);
        Worktable(room);
        LeftWall(room);
        RightWall(room, glow);
        BackRight(room);
        Sacks(room);
        if (!Open)
        {
            Ceiling(room);
            FrontWall(room, glow);
        }
        if (Old) Candles();
        else Lamp(room, glow);
        AddChild(room.Node());
        AddChild(glow.Node(FilmMesh.Glow()));
        Fire();
        Break();

        _fire = Light(new Vector3(OvenX, 1.4f, OvenFace + 0.35f), new Color("ff8a2a"), 5.5f);
        _fill = Light(new Vector3(0f, 2.6f, 1.5f), Old ? new Color("ffbd74") : new Color("ffd9ac"), 9f);
        _red = Light(Hole + new Vector3(0f, 0.6f, 0f), new Color("e0161a"), 6f);
    }

    public void Show(double t)
    {
        Build();
        float time = (float)t;
        float flicker = 1f + 0.14f * Mathf.Sin(time * 11.3f) + 0.09f * Mathf.Sin(time * 23.7f + 1.4f) + 0.05f * Mathf.Sin(time * 41f);
        _fire.LightEnergy = 1.7f * flicker;
        _fill.LightEnergy = (Old ? 0.55f : 0.8f) * Fill;
        for (int i = 0; i < Flames; i++)
        {
            float k = Mathf.Sin(time * (9f + i * 1.3f) + i * 2.1f), w = Mathf.Sin(time * (6.5f + i) + i);
            _flames[i].Scale = new Vector3(1f - 0.12f * k, 1f + 0.28f * k + 0.1f * w, 1f);
            _flames[i].Rotation = new Vector3(0f, 0f, 0.13f * w);
        }
        if (_lamp != null) _lamp.LightEnergy = 1.3f;
        if (Old)
            for (int i = 0; i < _candles.Length; i++)
            {
                float k = Mathf.Sin(time * (10f + i * 2.3f) + i * 1.7f);
                _candles[i].Scale = new Vector3(1f, 1f + 0.2f * k, 1f);
                _candleLights[i].LightEnergy = 0.75f + 0.1f * k;
            }
        Burst((float)(t - BreaksAt));
    }

    private void Burst(float s)
    {
        bool broken = s >= 0f;
        _patch.Visible = !broken;
        _hole.Visible = broken;
        _stones.Visible = broken;
        _red.Visible = broken;
        foreach (var slab in _slabs) slab.Visible = broken;
        if (!broken) return;
        float grow = Mathf.Clamp(s / 0.2f, 0f, 1f);
        _hole.Scale = new Vector3(0.3f + 0.7f * grow, 1f, 0.3f + 0.7f * grow);
        _red.LightEnergy = Mathf.Min(s / 0.25f, 1f) * (2.6f + 0.3f * Mathf.Sin(s * 7f));
        float k = Mathf.Clamp(s / 0.3f, 0f, 1f);
        // thrown past where they stay, then they settle
        float up = 1f - Mathf.Pow(1f - k, 2f) + Mathf.Sin(k * Mathf.Pi) * 0.35f;
        for (int i = 0; i < Slabs; i++)
            _slabs[i].GetChild<Node3D>(0).Rotation = new Vector3((0.28f + 0.55f * FilmMesh.Noise(i * 5 + 3)) * up, 0f, 0f);
        var multi = _stones.Multimesh;
        for (int i = 0; i < Stones; i++)
        {
            float N(int n) => FilmMesh.Noise(i * 9 + n + 50);
            float a = i * Mathf.Tau / Stones + N(0), size = 0.55f + 1.1f * N(1) * N(1);
            var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var from = Hole + new Vector3(out_.X * HoleX * 0.6f, 0.05f, out_.Z * HoleZ * 0.6f);
            var speed = out_ * (0.3f + 1.6f * N(2)) + Vector3.Up * (2f + 2.6f * N(3));
            float rest = FloorTop + 0.03f * size;
            float land = (speed.Y + Mathf.Sqrt(speed.Y * speed.Y + 2f * 9.8f * (from.Y - rest))) / 9.8f;
            float fly = Mathf.Min(s, land);
            var at = from + speed * fly + Vector3.Down * (4.9f * fly * fly);
            at.X = Mathf.Clamp(at.X, -HalfW + 0.3f, HalfW - 0.2f);
            at.Z = Mathf.Max(at.Z, -HalfD + 0.2f);
            var turn = s >= land ? new Basis(Vector3.Up, N(4) * Mathf.Tau)
                : new Basis(new Vector3(N(4) - 0.5f, N(5), N(6) - 0.5f).Normalized(), s * (4f + 9f * N(7)));
            multi.SetInstanceTransform(i, new Transform3D(turn.Scaled(Vector3.One * size), at));
        }
    }

    private OmniLight3D Light(Vector3 at, Color colour, float range)
    {
        var light = new OmniLight3D { Position = at, LightColor = colour, OmniRange = range, ShadowEnabled = false };
        AddChild(light);
        return light;
    }

    // ---- the floor -------------------------------------------------------------------------

    // flags in rows; those over the hole are a node of their own, gone once it bursts
    private void FloorStones(FilmMesh m)
    {
        var patch = new FilmMesh();
        m.Block(-HalfW, HalfW, -0.6f, 0.002f, -HalfD, HalfD, new Color("4d4238"));
        const int rows = 16;
        for (int r = 0; r < rows; r++)
        {
            float z0 = -HalfD + r * 2f * HalfD / rows, z1 = z0 + 2f * HalfD / rows;
            float x = -HalfW;
            for (int i = 0; x < HalfW - 0.01f; i++)
            {
                float end = x + FilmMesh.Noise(r * 41 + i, 0.45f, 0.95f);
                if (end > HalfW - 0.3f) end = HalfW;
                var colour = Stone.Lerp(new Color("b08a62"), FilmMesh.Noise(r * 67 + i + 5)) * FilmMesh.Noise(r * 97 + i, 0.82f, 1.08f);
                float dx = ((x + end) / 2f - Hole.X) / (HoleX + 0.1f), dz = ((z0 + z1) / 2f - Hole.Z) / (HoleZ + 0.1f);
                (dx * dx + dz * dz < 1f ? patch : m).Block(x + 0.01f, end - 0.01f, -0.02f, FloorTop, z0 + 0.01f, z1 - 0.01f, colour);
                x = end;
            }
        }
        _patch = patch.Node();
        AddChild(_patch);
    }

    private void Break()
    {
        // the pit, painted: black in the middle, red-hot at its jagged lip
        var pit = new FilmMesh();
        const int n = 34;
        Vector3 Rim(int i, float k)
        {
            float a = Mathf.Tau * (i % n) / n, jag = 1f + (i % 2 == 0 ? 0.13f : -0.12f) + 0.16f * (FilmMesh.Noise(i % n + 3) - 0.5f);
            float r = k * jag;
            return new Vector3(Mathf.Cos(a) * HoleX * r, 0f, Mathf.Sin(a) * HoleZ * r);
        }
        (float K, Color Colour)[] rings =
        [
            (0f, new("050001")), (0.45f, new("0c0102")), (0.62f, new("2a0404")), (0.74f, new("120102")),
            (0.86f, new("8e0d08")), (0.95f, new("ff5a18")), (1.04f, new("3a0b06")),
        ];
        for (int r = 1; r < rings.Length; r++)
            for (int i = 0; i < n; i++)
            {
                if (r > 1) pit.Quad(Rim(i, rings[r - 1].K), Rim(i + 1, rings[r - 1].K), Rim(i + 1, rings[r].K), Rim(i, rings[r].K), rings[r].Colour, Vector3.Up);
                else pit.Tri(Vector3.Zero, Rim(i, rings[r].K), Rim(i + 1, rings[r].K), rings[r].Colour, Vector3.Up);
            }
        _hole = pit.Node(FilmMesh.Glow());
        _hole.Position = Hole with { Y = 0.0112f };
        AddChild(_hole);

        // broken flags round the lip, each hinged on its outer edge
        for (int i = 0; i < Slabs; i++)
        {
            float a = Mathf.Tau * (i + 0.35f * FilmMesh.Noise(i + 21)) / Slabs;
            var at = Hole + new Vector3(Mathf.Cos(a) * HoleX * 1.12f, -0.005f, Mathf.Sin(a) * HoleZ * 1.14f);
            var inward = new Vector3(Hole.X - at.X, 0f, Hole.Z - at.Z).Normalized();
            float wide = FilmMesh.Noise(i + 31, 0.34f, 0.5f), deep = FilmMesh.Noise(i + 41, 0.3f, 0.46f);
            var m = new FilmMesh();
            var colour = Stone.Lerp(new Color("b08a62"), FilmMesh.Noise(i + 8));
            // in the hinge's frame the slab reaches toward -Z, its end broken to a point
            Vector3 a0 = new(-wide / 2f, 0f, 0f), a1 = new(wide / 2f, 0f, 0f), b1 = new(wide * 0.38f, 0f, -deep * 0.7f),
                c = new(wide * FilmMesh.Noise(i + 51, -0.25f, 0.25f), 0f, -deep), b0 = new(-wide * 0.42f, 0f, -deep * 0.62f);
            Vector3[] line = [a0, a1, b1, c, b0];
            var top = Vector3.Up * 0.03f;
            var bottom = Vector3.Down * 0.035f;
            for (int k = 1; k < line.Length - 1; k++)
            {
                m.Tri(line[0] + top, line[k] + top, line[k + 1] + top, colour, Vector3.Up);
                m.Tri(line[0] + bottom, line[k] + bottom, line[k + 1] + bottom, new Color("8a2a14"), Vector3.Down);
            }
            var middle = new Vector3(0f, 0f, -deep * 0.45f);
            for (int k = 0; k < line.Length; k++)
            {
                Vector3 p = line[k], q = line[(k + 1) % line.Length];
                m.Quad(p + bottom, q + bottom, q + top, p + top, colour * 0.6f, (p + q) / 2f - middle);
            }
            var hinge = new Node3D { Position = at, Basis = Basis.LookingAt(inward, Vector3.Up) };
            hinge.AddChild(m.Node());
            _slabs[i] = hinge;
            AddChild(hinge);
        }

        var stone = new FilmMesh();
        stone.Ball(Vector3.Zero, new Vector3(0.08f, 0.055f, 0.07f), StoneDark, 6, 4, lumps: 0.5f, seed: 3);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = stone.Build(), InstanceCount = Stones };
        for (int i = 0; i < Stones; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-HalfW, -0.5f, -HalfD), new Vector3(HalfW * 2f, 4f, HalfD * 2f));
        _stones = new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = FilmMesh.Lit };
        AddChild(_stones);
    }

    // ---- walls, ceiling, door --------------------------------------------------------------

    private static void Walls(FilmMesh m)
    {
        const float o = 0.2f;
        m.Block(-HalfW - o, HalfW + o, -0.6f, High, -HalfD - o, -HalfD, Plaster);
        m.Block(-HalfW - o, -HalfW, -0.6f, High, -HalfD, HalfD, PlasterDark);
        m.Block(HalfW, HalfW + o, -0.6f, High, -HalfD, HalfD, PlasterDark);
        // a stone footing round the room, block by block
        for (float z = -HalfD; z < HalfD - 0.05f; z += 0.5f)
            foreach (float side in new[] { -1f, 1f })
                m.Box(new Vector3(side * (HalfW - 0.015f), 0.16f, z + 0.25f), new Vector3(0.05f, 0.3f, 0.44f),
                    Stone * FilmMesh.Noise((int)(z * 10f) + (int)side * 7, 0.75f, 1f));
        for (float x = -0.45f; x < HalfW - 0.1f; x += 0.51f)
        {
            float end = Mathf.Min(x + 0.495f, HalfW - 0.05f);
            m.Block(x, end, 0.01f, 0.31f, -HalfD - 0.01f, -HalfD + 0.04f, Stone * FilmMesh.Noise((int)(x * 13f), 0.75f, 1f));
        }
        // timber posts
        foreach (var (x, z) in new[] { (-HalfW, -HalfD), (HalfW, -HalfD), (-HalfW, 2.55f), (HalfW, -3f), (HalfW, 2.55f), (-HalfW, -4.15f) })
            m.Block(x - 0.08f, x + 0.08f, 0f, High - 0.01f, z - 0.075f, z + 0.085f, Beam);
    }

    private static void Ceiling(FilmMesh m)
    {
        m.Block(-HalfW - 0.2f, HalfW + 0.2f, High, High + 0.2f, -HalfD - 0.2f, HalfD + 0.2f, new Color("9a6c42"));
        foreach (float z in new[] { -3.7f, -2.0f, -0.3f, 1.4f, 3.1f, 4.6f })
            m.Block(-HalfW - 0.05f, HalfW + 0.05f, High - 0.2f, High + 0.02f, z - 0.1f, z + 0.1f, Beam);
        for (int i = 1; i < 12; i++)
        {
            float x = -HalfW + i * 0.6f;
            m.Block(x - 0.006f, x + 0.006f, High - 0.012f, High + 0.01f, -HalfD, HalfD, Beam * 1.6f);
        }
    }

    private void FrontWall(FilmMesh m, FilmMesh glow)
    {
        const float z = HalfD, o = 0.2f;
        m.Block(-HalfW - o, -0.9f, -0.6f, High, z, z + o, Plaster);
        m.Block(0.9f, HalfW + o, -0.6f, High, z, z + o, Plaster);
        m.Block(-0.9f, 0.9f, 2.4f, High, z, z + o, Plaster);
        m.Block(-0.9f, 0.9f, -0.6f, FloorTop, z, z + o, StoneDark);
        m.Block(-1.02f, -0.895f, 0f, 2.4f, z - 0.015f, z + 0.1f, Beam);
        m.Block(0.895f, 1.02f, 0f, 2.4f, z - 0.015f, z + 0.1f, Beam);
        m.Block(-1.1f, 1.1f, 2.39f, 2.56f, z - 0.03f, z + 0.1f, Beam);

        foreach (float side in new[] { -1f, 1f })
        {
            var leaf = new FilmMesh();
            float inward = -side;
            for (int i = 0; i < 5; i++)
                leaf.Box(new Vector3(inward * (0.09f + i * 0.178f), 1.205f, 0f), new Vector3(0.172f, 2.35f, 0.05f),
                    Wood * FilmMesh.Noise(i + (int)side * 9, 0.85f, 1.15f));
            foreach (float y in new[] { 0.3f, 1.25f, 2.15f })
                leaf.Box(new Vector3(inward * 0.45f, y, 0f), new Vector3(0.86f, 0.11f, 0.075f), Iron);
            leaf.Ball(new Vector3(inward * 0.76f, 1.1f, -0.06f * side), Vector3.One * 0.045f, new Color("e2ac35"));
            var node = leaf.Node();
            node.Position = new Vector3(side * 0.897f, 0f, z - 0.055f);
            // swung right round, flat against the wall
            if (!DoorShut) node.Rotation = new Vector3(0f, Mathf.Pi, 0f);
            AddChild(node);
        }

        // the night outside, and its stars
        glow.Quad(new(-HalfW, -0.6f, 6.5f), new(HalfW, -0.6f, 6.5f), new(HalfW, 4f, 6.5f), new(-HalfW, 4f, 6.5f), Night, Vector3.Forward);
        for (int i = 0; i < 26; i++)
            glow.Box(new Vector3(FilmMesh.Noise(i + 600, -2.2f, 2.2f), FilmMesh.Noise(i + 640, 1.1f, 3.2f), 6.46f),
                Vector3.One * FilmMesh.Noise(i + 680, 0.012f, 0.03f), new Color("dfe6ff"));

        // jars on two shelves beside the door
        foreach (float y in new[] { 1.35f, 1.9f })
        {
            m.Block(2.05f, 3.4f, y, y + 0.05f, z - 0.26f, z + 0.02f, Wood);
            foreach (float x in new[] { 2.2f, 3.25f })
                m.Block(x - 0.025f, x + 0.025f, y - 0.2f, y + 0.01f, z - 0.12f, z + 0.01f, Beam);
            for (int i = 0; i < 6; i++)
            {
                var at = new Vector3(2.18f + i * 0.215f, y + 0.045f, z - 0.14f);
                float h = FilmMesh.Noise(i + (int)(y * 20f), 0.15f, 0.25f);
                Color jar = new[] { new Color("d8a43a"), new Color("a9322a"), new Color("6f8f3a"), new Color("e8d8b0") }[(i + (int)(y * 3f)) % 4];
                m.Cone(at, at + Vector3.Up * h, 0.075f, 0.075f, jar, 10);
                m.Cone(at + Vector3.Up * (h - 0.01f), at + Vector3.Up * (h + 0.045f), 0.055f, 0.055f, i % 2 == 0 ? Linen : Wood, 10);
            }
        }
    }

    // ---- the oven --------------------------------------------------------------------------

    // half the mouth's width at a height
    private static float Mouth(float y)
    {
        if (y < Sill || y >= Sill + 0.7f) return 0f;
        float k = Mathf.Max(y - (Sill + 0.3f), 0f) / 0.4f;
        return 0.6f * Mathf.Sqrt(Mathf.Max(1f - k * k, 0f));
    }

    private void Oven(FilmMesh m, FilmMesh glow)
    {
        const float x0 = -3.3f, x1 = -0.5f, back = -4.98f;
        // the mortar behind the bricks, round the mouth
        m.Block(x0 + 0.02f, OvenX - 0.62f, 0f, 2.49f, back, OvenFace - 0.022f, Mortar);
        m.Block(OvenX + 0.62f, x1 - 0.02f, 0f, 2.49f, back, OvenFace - 0.022f, Mortar);
        m.Block(OvenX - 0.62f, OvenX + 0.62f, 0f, 0.93f, back, OvenFace - 0.022f, Mortar);
        m.Block(OvenX - 0.62f, OvenX + 0.62f, 1.68f, 2.49f, back, OvenFace - 0.022f, Mortar);
        for (int r = 0; r < 25; r++)
        {
            float y0 = -0.05f + r * 0.1f, half = Mouth(y0 + 0.001f);
            void Run(float from, float to, int seed)
            {
                float x = from;
                for (int i = 0; x < to - 0.02f; i++)
                {
                    float end = x + (i == 0 && r % 2 == 1 ? 0.13f : 0.26f);
                    if (end > to - 0.07f) end = to;
                    var colour = Brick.Lerp(new Color("c9693a"), FilmMesh.Noise(seed + i + 7)) * FilmMesh.Noise(seed + i, 0.78f, 1.1f);
                    m.Block(x + 0.006f, end - 0.006f, y0 + 0.006f, y0 + 0.094f, back + 0.005f, OvenFace, colour);
                    x = end;
                }
            }
            if (half <= 0f) Run(x0, x1, r * 31);
            else
            {
                Run(x0, OvenX - half, r * 31);
                Run(OvenX + half, x1, r * 31 + 17);
            }
        }
        // the arch's own bricks, each a hair before or behind its neighbour
        for (int i = 0; i < 13; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 13f;
            var at = new Vector3(OvenX - Mathf.Cos(a) * 0.68f, Sill + 0.3f + Mathf.Sin(a) * 0.48f, OvenFace - 0.02f + (i % 2) * 0.012f);
            var tangent = new Vector3(Mathf.Sin(a) * 0.68f, Mathf.Cos(a) * 0.48f, 0f).Normalized();
            var basis = new Basis(tangent, Vector3.Back.Cross(tangent), Vector3.Back);
            m.Box(at, new Vector3(0.15f, 0.17f, 0.11f), new Color("d27a44") * FilmMesh.Noise(i + 300, 0.82f, 1.08f), basis);
        }
        // the sill stone and the soot inside
        m.Block(OvenX - 0.74f, OvenX + 0.74f, 0.86f, Sill + 0.006f, back + 0.01f, OvenFace + 0.15f, Stone);
        glow.Block(OvenX - 0.61f, OvenX + 0.61f, Sill - 0.02f, Sill + 0.71f, back + 0.001f, back + 0.015f, Soot);
        glow.Block(OvenX - 0.5f, OvenX + 0.5f, Sill, Sill + 0.34f, back + 0.013f, back + 0.03f, new Color("8a2408"));
        // embers and logs on the oven's floor
        for (int i = 0; i < 26; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 7 + k + 900);
            var at = new Vector3(OvenX + (N(0) - 0.5f) * 0.95f, Sill + 0.015f + N(1) * 0.03f, back + 0.08f + N(2) * 0.25f);
            Color hot = new[] { new Color("ffd23a"), new Color("ff7a14"), new Color("d8300c"), new Color("5a1408") }[i % 4];
            glow.Ball(at, new Vector3(0.05f, 0.03f, 0.045f), hot, 6, 4);
        }
        foreach (float s in new[] { -1f, 1f })
            m.Cone(new(OvenX + s * 0.4f, Sill + 0.05f, back + 0.32f), new(OvenX - s * 0.12f, Sill + 0.1f, back + 0.12f), 0.045f, 0.04f, new Color("3a1c10"), 7);
        // the iron door, swung open to the left
        var turn = new Basis(Vector3.Up, -0.3f);
        var hinge = new Vector3(OvenX - 0.66f, 0f, OvenFace + 0.075f);
        var middle = hinge + turn * new Vector3(-0.31f, Sill + 0.3f, 0f);
        m.Box(middle, new Vector3(0.6f, 0.62f, 0.035f), Iron, turn);
        foreach (float y in new[] { -0.2f, 0.2f })
            m.Box(middle + new Vector3(0f, y, 0f), new Vector3(0.56f, 0.07f, 0.06f), Iron * 1.7f, turn);
        m.Ball(middle + turn * new Vector3(-0.2f, 0f, 0.055f), Vector3.One * 0.04f, new Color("caa04a"));
        foreach (float y in new[] { -0.2f, 0.2f })
            m.Cone(hinge + new Vector3(0f, Sill + 0.3f + y - 0.06f, 0f), hinge + new Vector3(0f, Sill + 0.3f + y + 0.06f, 0f), 0.03f, 0.03f, Iron, 8);
        // wood stacked under the sill
        for (int row = 0; row < 3; row++)
            for (int i = 0; i < 7 - row; i++)
            {
                var at = new Vector3(OvenX - 0.48f + i * 0.155f + row * 0.078f, 0.095f + row * 0.135f, OvenFace - 0.05f);
                float out_ = 0.2f + 0.08f * FilmMesh.Noise(row * 7 + i);
                m.Cone(at, at + Vector3.Back * out_, 0.074f, 0.074f, Wood * FilmMesh.Noise(row * 9 + i, 0.7f, 1f), 8, false);
                m.Cone(at + Vector3.Back * (out_ - 0.01f), at + Vector3.Back * (out_ + 0.012f), 0.058f, 0.058f, new Color("d9a562"), 8, false);
            }
        // the mantel, the hood over it, and pots
        m.Block(x0 - 0.06f, x1 + 0.06f, 2.49f, 2.62f, -HalfD - 0.01f, OvenFace + 0.08f, Beam);
        m.Block(-2.95f, -0.85f, 2.61f, High + 0.01f, -HalfD - 0.02f, -4.66f, Linen * 0.92f);
        for (int i = 0; i < 5; i++)
        {
            var at = new Vector3(-3f + i * 0.57f, 2.61f, -4.5f);
            float h = FilmMesh.Noise(i + 70, 0.14f, 0.28f);
            var colour = i % 2 == 0 ? new Color("8a4a24") : new Color("d8c08a");
            m.Ball(at + Vector3.Up * h * 0.5f, new Vector3(0.11f, h * 0.55f, 0.11f), colour, 10, 6);
            m.Cone(at + Vector3.Up * h * 0.85f, at + Vector3.Up * (h * 1.2f), 0.055f, 0.07f, colour * 0.8f, 10);
        }
        // the peel, leaning
        Vector3 foot = new(-0.22f, 0.03f, -4.2f), head = new(-0.42f, 2.05f, -4.86f);
        var along = (head - foot).Normalized();
        m.Cone(foot, head, 0.025f, 0.025f, WoodPale, 8);
        var side = along.Cross(Vector3.Back).Normalized();
        var flat = new Basis(side, along, side.Cross(along));
        m.Box(head + along * 0.2f, new Vector3(0.34f, 0.44f, 0.03f), WoodPale * 1.12f, flat);
    }

    private void Fire()
    {
        for (int i = 0; i < Flames; i++)
        {
            var m = new FilmMesh();
            float h = FilmMesh.Noise(i + 800, 0.2f, 0.42f);
            float z = (i % 2) * 0.07f;
            m.Cone(new(0f, 0f, z), new(0f, h * 0.45f, z), 0.075f, 0.05f, new Color("ff6a10"), 6, false);
            m.Cone(new(0f, h * 0.45f, z), new(0f, h, z), 0.05f, 0.003f, new Color("ff8c18"), 6, false);
            m.Cone(new(0f, 0.01f, z + 0.065f), new(0f, h * 0.5f, z + 0.06f), 0.038f, 0.002f, new Color("ffe060"), 5, false);
            var node = m.Node(FilmMesh.Glow());
            node.Position = new Vector3(OvenX - 0.36f + i * 0.12f, Sill + 0.02f, -4.84f);
            _flames[i] = node;
            AddChild(node);
        }
    }

    // ---- furniture -------------------------------------------------------------------------

    private void Worktable(FilmMesh m)
    {
        float x = Table.X, y = Table.Y, z = Table.Z;
        for (int i = 0; i < 4; i++)
        {
            float z0 = z - 0.425f + i * 0.2125f;
            m.Block(x - 0.95f, x + 0.95f, y - 0.075f, y, z0 + 0.002f, z0 + 0.2105f, WoodPale * FilmMesh.Noise(i + 60, 0.92f, 1.1f));
        }
        foreach (float sx in new[] { -0.84f, 0.84f })
            foreach (float sz in new[] { -0.33f, 0.33f })
                m.Block(x + sx - 0.05f, x + sx + 0.05f, 0f, y - 0.07f, z + sz - 0.05f, z + sz + 0.05f, Wood);
        foreach (float sz in new[] { -0.33f, 0.33f })
            m.Block(x - 0.8f, x + 0.8f, y - 0.18f, y - 0.065f, z + sz - 0.02f, z + sz + 0.02f, Wood * 1.15f);
        m.Block(x - 0.82f, x + 0.82f, 0.2f, 0.25f, z - 0.3f, z + 0.3f, Wood * 0.9f);
        BakeryFront.ShelfBasket(m, new Vector3(x - 0.45f, 0.25f, z), 0.22f, 11, false);
        FlourSack(m, new Vector3(x + 0.4f, 0.24f, z), 0.2f, 0.42f, 5);
        // flour thrown over the boards: all one white, so the patches may lie over one another
        for (int i = 0; i < 60; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 5 + k + 200);
            float r = i < 7 ? 0.07f + 0.08f * N(0) : 0.004f + 0.007f * N(0);
            var at = new Vector3(x - 0.1f + (N(1) - 0.5f) * (i < 7 ? 1.1f : 1.7f), y - 0.01f, z + (N(2) - 0.5f) * (0.8f - 2f * r));
            m.Cone(at, at + Vector3.Up * 0.02f, r, r, Flour, 9, false);
        }
        // at the left end: the bowl, dough and the pin
        var bowl = new Vector3(x - 0.7f, y, z - 0.16f);
        m.Cone(bowl, bowl + Vector3.Up * 0.13f, 0.1f, 0.19f, new Color("c65f30"), 16);
        m.Torus(new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), bowl + Vector3.Up * 0.132f), 0.18f, 0.018f, Linen, 18, 6);
        m.Ball(bowl + Vector3.Up * 0.152f, new Vector3(0.15f, 0.08f, 0.15f), new Color("f0d9a2"), 12, 6);
        m.Ball(new Vector3(x - 0.45f, y + 0.055f, z - 0.22f), new Vector3(0.1f, 0.065f, 0.085f), new Color("f0d9a2"), 10, 6);
        Vector3 p0 = new(x - 0.86f, y + 0.052f, z + 0.2f), p1 = new(x - 0.46f, y + 0.052f, z + 0.14f);
        var d = (p1 - p0).Normalized();
        m.Cone(p0, p1, 0.04f, 0.04f, new Color("d79a56"), 12);
        m.Cone(p0 - d * 0.09f, p0 + d * 0.005f, 0.016f, 0.02f, Wood, 8);
        m.Cone(p1 - d * 0.005f, p1 + d * 0.09f, 0.02f, 0.016f, Wood, 8);
    }

    private static void LeftWall(FilmMesh m)
    {
        const float x = -HalfW;
        float[] heights = [0.9f, 1.45f, 2.0f, 2.55f];
        foreach (float z in new[] { -3.75f, -1.85f, 0.05f, 1.95f })
        {
            m.Block(x - 0.01f, x + 0.06f, 0.35f, 2.95f, z - 0.035f, z + 0.035f, Beam);
            foreach (float y in heights) m.Block(x - 0.005f, x + 0.3f, y - 0.075f, y + 0.01f, z - 0.025f, z + 0.025f, Beam * 1.3f);
        }
        for (int s = 0; s < heights.Length; s++)
        {
            float y = heights[s];
            m.Block(x - 0.02f, x + 0.4f, y, y + 0.05f, -3.82f, 2.02f, Wood * 1.2f);
            for (int i = 0; i < 13; i++)
            {
                var at = new Vector3(x + 0.21f, y + 0.048f, -3.55f + i * 0.44f);
                float n = FilmMesh.Noise(i * 3 + s * 17);
                switch ((i + s * 3) % 5)
                {
                    case 0:
                        // a wreath lying flat, a second one on it
                        m.Torus(new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), at + Vector3.Up * 0.045f), 0.13f, 0.05f, Crust, 16, 8);
                        m.Torus(new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), at + Vector3.Up * 0.12f), 0.11f, 0.038f, Crust * 1.18f, 16, 8);
                        break;
                    case 2: BakeryFront.ShelfBasket(m, at, 0.18f, i * 5 + s, sticks: s == 3); break;
                    case 3:
                        m.Ball(at + Vector3.Up * 0.095f, new Vector3(0.16f, 0.11f, 0.16f), Crust * (0.9f + 0.25f * n), 12, 7);
                        foreach (float turn in new[] { 0.7f, -0.7f })
                            m.Box(at + Vector3.Up * 0.2f, new Vector3(0.18f, 0.03f, 0.026f + turn * 0.004f), new Color("f0c478"), new Basis(Vector3.Up, turn));
                        break;
                    default: BakeryFront.ShelfLoaf(m, at, 0.17f, 0.4f + n); break;
                }
            }
        }
        foreach (float z in new[] { 2.55f, -4.15f })
        {
            var at = new Vector3(x + 0.13f, 2.3f, z);
            m.Torus(new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2f), at), 0.19f, 0.058f, Crust, 18, 8);
            for (int i = 0; i < 9; i++)
            {
                float a = i * Mathf.Tau / 9f;
                m.Ball(at + new Vector3(0.045f, Mathf.Sin(a) * 0.19f, Mathf.Cos(a) * 0.19f), Vector3.One * 0.05f, new Color("dba254"), 8, 5);
            }
        }
        // bread sticks stood in a tall basket by the shelves' end
        BakeryFront.ShelfBasket(m, new Vector3(x + 0.35f, 0f, 2.35f), 0.27f, 77, sticks: true);
    }

    private void RightWall(FilmMesh m, FilmMesh glow)
    {
        const float x = HalfW;
        // the window on the night
        glow.Block(x - 0.012f, x, 1.35f, 2.45f, -0.85f, 0.45f, Night);
        for (int i = 0; i < 9; i++)
            glow.Box(new Vector3(x - 0.022f, FilmMesh.Noise(i + 720, 1.5f, 2.35f), FilmMesh.Noise(i + 740, -0.75f, 0.35f)),
                Vector3.One * 0.016f, new Color("dfe6ff"));
        glow.Cone(new(x - 0.02f, 2.15f, 0.15f), new(x - 0.03f, 2.15f, 0.15f), 0.085f, 0.085f, new Color("f6efc8"), 16);
        foreach (float z in new[] { -0.9f, -0.2f, 0.5f })
            m.Block(x - 0.08f, x + 0.01f, 1.3f, 2.5f, z - 0.045f, z + 0.045f, Wood);
        foreach (float y in new[] { 1.3f, 1.9f, 2.5f })
            m.Block(x - 0.07f, x + 0.01f, y - 0.04f, y + 0.04f, -0.96f, 0.56f, Wood * 1.15f);
        m.Block(x - 0.2f, x + 0.01f, 1.21f, 1.275f, -1.02f, 0.62f, Stone);
        BakeryFront.ShelfLoaf(m, new Vector3(x - 0.11f, 1.27f, -0.6f), 0.09f, Mathf.Pi / 2f);

        // the apron on its hook
        m.Block(x - 0.05f, x + 0.01f, 2.02f, 2.12f, 1.35f, 2.25f, Wood);
        foreach (float z in new[] { 1.55f, 2.05f })
            m.Cone(new(x - 0.04f, 2.07f, z), new(x - 0.12f, 2.09f, z), 0.018f, 0.018f, Iron, 8);
        foreach (float z in new[] { 1.48f, 1.62f })
            m.Cone(new(x - 0.09f, 2.08f, 1.55f), new(x - 0.07f, 1.62f, z), 0.012f, 0.012f, Linen, 6);
        Vector3[] outline = [new(0f, 1.65f, -0.13f), new(0f, 1.65f, 0.13f), new(0f, 1.25f, 0.15f), new(0f, 1.2f, 0.3f), new(0f, 0.65f, 0.34f),
            new(0f, 0.65f, -0.34f), new(0f, 1.2f, -0.3f), new(0f, 1.25f, -0.15f)];
        var centre = new Vector3(0f, 1.2f, 0f);
        for (int i = 0; i < outline.Length; i++)
        {
            var at = new Vector3(x - 0.07f, 0f, 1.55f);
            m.Tri(at + centre, at + outline[i], at + outline[(i + 1) % outline.Length], Linen, Vector3.Left);
        }
        m.Block(x - 0.09f, x - 0.075f, 1.17f, 1.23f, 1.24f, 1.86f, Red);
        m.Block(x - 0.085f, x - 0.072f, 0.82f, 1.05f, 1.42f, 1.68f, Linen * 0.85f);

        // a coat on the next hook
        m.Ball(new Vector3(x - 0.1f, 1.55f, 2.08f), new Vector3(0.1f, 0.5f, 0.2f), Green, 12, 8);

        // pans on a rail
        var pan = Old ? Iron * 1.5f : Copper;
        m.Cone(new(x - 0.06f, 2.3f, -2.85f), new(x - 0.06f, 2.3f, -1.3f), 0.016f, 0.016f, Iron, 8);
        foreach (float z in new[] { -2.8f, -1.35f })
            m.Cone(new(x - 0.06f, 2.3f, z), new(x + 0.01f, 2.3f, z), 0.014f, 0.014f, Iron, 6);
        for (int i = 0; i < 4; i++)
            Pan(m, new Vector3(x - 0.085f, 2.3f, -2.65f + i * 0.4f), Vector3.Left, 0.17f - i * 0.022f, pan);
        // a low chest with loaves cooling on it
        m.Block(x - 0.5f, x, 0f, 0.7f, -2.6f, -1.2f, Wood);
        m.Block(x - 0.55f, x + 0.01f, 0.69f, 0.76f, -2.66f, -1.14f, WoodPale);
        for (int i = 0; i < 4; i++)
        {
            m.Block(x - 0.515f, x - 0.49f, 0.08f, 0.62f, -2.54f + i * 0.34f, -2.26f + i * 0.34f, Wood * 1.25f);
            BakeryFront.ShelfLoaf(m, new Vector3(x - 0.27f, 0.75f, -2.4f + i * 0.33f), 0.13f, 0.2f * i);
        }
    }

    // hanging by its handle from 'at', its bottom facing into the room along 'face'
    private static void Pan(FilmMesh m, Vector3 at, Vector3 face, float radius, Color colour)
    {
        var centre = at + Vector3.Down * (radius + 0.19f);
        m.Cone(at + Vector3.Up * 0.02f, centre + Vector3.Up * (radius - 0.02f), 0.017f, 0.022f, Iron, 8);
        m.Cone(centre - face * 0.03f, centre + face * 0.03f, radius, radius * 0.9f, colour, 18);
        var basis = Basis.LookingAt(face, Vector3.Up);
        m.Torus(new Transform3D(basis, centre + face * 0.032f), radius * 0.7f, 0.011f, colour * 1.25f, 18, 6);
    }

    private void BackRight(FilmMesh m)
    {
        const float z = -HalfD;
        var pan = Old ? Iron * 1.5f : Copper;
        m.Block(2.05f, 3.3f, 2.38f, 2.46f, z - 0.01f, z + 0.05f, Wood);
        Pan(m, new Vector3(2.3f, 2.4f, z + 0.075f), Vector3.Back, 0.23f, pan);
        Pan(m, new Vector3(2.9f, 2.4f, z + 0.075f), Vector3.Back, 0.17f, pan);
        // a string of onions
        m.Cone(new(0.05f, 2.35f, z + 0.03f), new(0.05f, 1.6f, z + 0.03f), 0.008f, 0.008f, WoodPale, 6);
        for (int i = 0; i < 9; i++)
            m.Ball(new Vector3(0.05f + (i % 2 == 0 ? -0.055f : 0.055f), 1.62f + i * 0.075f, z + 0.06f), Vector3.One * 0.058f,
                i % 3 == 0 ? new Color("d9a02c") : new Color("b85a2a"), 8, 6);
    }

    private static void Sacks(FilmMesh m)
    {
        FlourSack(m, new Vector3(-3.2f, 0f, 4.35f), 0.3f, 0.82f, 1);
        FlourSack(m, new Vector3(-2.65f, 0f, 4.6f), 0.27f, 0.72f, 2);
        FlourSack(m, new Vector3(-3.25f, 0f, 3.75f), 0.25f, 0.62f, 3);
        FlourSack(m, new Vector3(3.2f, 0f, 4.45f), 0.29f, 0.8f, 4);
        FlourSack(m, new Vector3(3.15f, 0f, -4.5f), 0.31f, 0.85f, 6);
        FlourSack(m, new Vector3(3.25f, 0f, -3.9f), 0.25f, 0.64f, 7);
        FlourSack(m, new Vector3(-3.15f, 0f, -4.05f), 0.24f, 0.66f, 8);
    }

    private static void FlourSack(FilmMesh m, Vector3 at, float radius, float height, int seed)
    {
        var cloth = Sack * FilmMesh.Noise(seed + 90, 0.86f, 1.08f);
        m.Ball(at + Vector3.Up * height * 0.38f, new Vector3(radius, height * 0.4f, radius * 0.9f), cloth, 12, 8, lumps: 0.07f, seed: seed);
        m.Cone(at + Vector3.Up * height * 0.62f, at + Vector3.Up * height * 0.84f, radius * 0.62f, radius * 0.22f, cloth, 10);
        m.Torus(new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), at + Vector3.Up * height * 0.84f), radius * 0.23f, radius * 0.06f, Wood, 12, 5);
        m.Cone(at + Vector3.Up * height * 0.85f, at + Vector3.Up * height, radius * 0.2f, radius * 0.4f, cloth * 0.93f, 9, false);
        // the miller's red mark, a disc through the cloth's belly
        m.Cone(at + new Vector3(0f, height * 0.38f, -radius * 0.8f), at + new Vector3(0f, height * 0.38f, -radius * 0.9f - 0.05f), radius * 0.28f, radius * 0.28f, Red, 10);
        m.Cone(at + new Vector3(0f, height * 0.38f, radius * 0.8f), at + new Vector3(0f, height * 0.38f, radius * 0.9f + 0.05f), radius * 0.28f, radius * 0.28f, Red, 10);
    }

    // ---- light -----------------------------------------------------------------------------

    private void Lamp(FilmMesh m, FilmMesh glow)
    {
        var at = new Vector3(Table.X, 2.3f, Table.Z);
        m.Cone(at + Vector3.Up * 0.2f, new Vector3(at.X, High + 0.01f, at.Z), 0.008f, 0.008f, Iron, 6);
        m.Cone(at + Vector3.Up * 0.04f, at + Vector3.Up * 0.22f, 0.24f, 0.06f, Green, 18);
        m.Torus(new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), at + Vector3.Up * 0.045f), 0.235f, 0.014f, Linen, 20, 6);
        glow.Ball(at, new Vector3(0.075f, 0.085f, 0.075f), new Color("fff3c4"), 10, 6);
        _lamp = Light(at + Vector3.Down * 0.15f, new Color("ffca85"), 5.5f);
    }

    private void Candles()
    {
        Vector3[] spots = [new(Table.X - 0.82f, Table.Y, Table.Z + 0.33f), new(HalfW - 0.12f, 1.85f, 1.0f), new(1.55f, 1.85f, -HalfD + 0.12f)];
        for (int i = 0; i < spots.Length; i++)
        {
            var at = spots[i];
            var m = new FilmMesh();
            m.Cone(at, at + Vector3.Up * 0.025f, 0.075f, 0.085f, Iron, 12);
            m.Cone(at + Vector3.Up * 0.015f, at + Vector3.Up * 0.2f, 0.026f, 0.022f, Linen, 10);
            // a bracket back to its wall
            if (i == 1) m.Block(at.X, HalfW + 0.01f, at.Y - 0.015f, at.Y + 0.01f, at.Z - 0.02f, at.Z + 0.02f, Iron);
            if (i == 2) m.Block(at.X - 0.02f, at.X + 0.02f, at.Y - 0.015f, at.Y + 0.01f, -HalfD - 0.01f, at.Z, Iron);
            AddChild(m.Node());
            var flame = new FilmMesh();
            flame.Ball(Vector3.Up * 0.035f, new Vector3(0.02f, 0.045f, 0.02f), new Color("ffb528"), 8, 6);
            flame.Ball(Vector3.Up * 0.022f + Vector3.Back * 0.014f, new Vector3(0.01f, 0.022f, 0.012f), new Color("fff6c8"), 6, 4);
            var node = flame.Node(FilmMesh.Glow());
            node.Position = at + Vector3.Up * 0.205f;
            AddChild(node);
            _candles[i] = node;
            _candleLights[i] = Light(at + new Vector3(i == 1 ? -0.2f : 0f, 0.4f, i == 2 ? 0.2f : 0f), new Color("ffa648"), 4.5f);
        }
    }
}
