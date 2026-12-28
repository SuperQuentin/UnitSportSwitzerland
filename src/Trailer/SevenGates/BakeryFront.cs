using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A small Vaud bakery (#3150): 8 m wide, 6 m deep, 7.5 m to the ridge, origin at the middle of its footprint, the shop
/// front toward -Z at z = -3. From <see cref="BreaksAt"/> the awning gives way and tiles fly off the roof.
/// </summary>
public sealed partial class BakeryFront : Node3D, IFilmPiece
{
    private const float Front = -3f, Eaves = 5.3f, Ridge = 7.5f, HalfWidth = 4f;
    private const int Flying = 70;
    private static readonly Color Cream = new("f6e6bc"), Stone = new("9a9388"), StoneDark = new("7d776e"), Wood = new("5a3a24"),
        Green = new("2f5d42"), Tile = new("8e3d28"), Crust = new("b9732f"), CrustPale = new("dba254"), Wicker = new("8a6232"),
        Gold = new("e2ac35"), Red = new("b32a26"), Canvas = new("efe4cc"), Glass = new("2c3846");

    private readonly Node3D _awning = new() { Position = new Vector3(0f, 2.72f, Front) };
    private readonly MultiMeshInstance3D _tiles;

    /// <summary>When the blow lands (seconds of the shot).</summary>
    public double BreaksAt { get; init; } = double.PositiveInfinity;

    public Func<Vector3, float>? Floor { set { } }

    public BakeryFront()
    {
        var house = new FilmMesh();
        Walls(house);
        Roof(house);
        Upstairs(house);
        Door(house);
        Window(house);
        SignBoard(house);
        AddChild(house.Node());

        var inside = new FilmMesh { Bake = new Vector3(0.3f, 0.8f, -0.6f) };
        Shop(inside);
        AddChild(inside.Node(FilmMesh.Glow()));
        AddSign();

        var cloth = new FilmMesh();
        Awning(cloth);
        _awning.AddChild(cloth.Node());
        AddChild(_awning);

        var tile = new FilmMesh();
        tile.Box(Vector3.Zero, new Vector3(0.28f, 0.05f, 0.36f), Tile);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = tile.Build(), InstanceCount = Flying };
        for (int i = 0; i < Flying; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-12f, -1f, -14f), new Vector3(24f, 16f, 18f));
        _tiles = new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = FilmMesh.Lit, Visible = false };
        AddChild(_tiles);
    }

    public void Show(double t)
    {
        float s = (float)(t - BreaksAt);
        _tiles.Visible = s >= 0f && s < 4f;
        float fall = s < 0f ? 0f : Mathf.Min(s / 0.45f, 1f);
        fall *= fall;
        float bounce = s > 0.45f ? 0.14f * Mathf.Exp(-(s - 0.45f) * 5f) * Mathf.Abs(Mathf.Sin((s - 0.45f) * 14f)) : 0f;
        _awning.Rotation = new Vector3(-(1.2f * fall - bounce), 0f, -0.14f * fall);
        _awning.Position = new Vector3(-0.25f * fall, 2.72f - 0.4f * fall, Front - 0.14f * fall);
        if (!_tiles.Visible) return;
        var multi = _tiles.Multimesh;
        for (int i = 0; i < Flying; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 7 + k);
            var from = new Vector3((N(0) - 0.5f) * 7.6f, Eaves + 0.3f + N(1) * 1.6f, -2.9f + N(1) * 2.2f);
            var speed = new Vector3((N(2) - 0.5f) * 6f, 1.5f + N(3) * 5f, -1f - N(4) * 4f);
            float u = Mathf.Max(s - N(5) * 0.25f, 0f);
            // until it lands, then it lies where it fell
            float land = (speed.Y + Mathf.Sqrt(speed.Y * speed.Y + 2f * 9.8f * from.Y)) / 9.8f;
            float fly = Mathf.Min(u, land);
            var at = from + speed * fly + Vector3.Down * (4.9f * fly * fly);
            at.Y = Mathf.Max(at.Y, 0.04f);
            var turn = u >= land ? new Basis(Vector3.Up, N(6) * Mathf.Tau)
                : new Basis(new Vector3(N(6) - 0.5f, N(7) - 0.5f, N(8) - 0.5f).Normalized(), u * (4f + 8f * N(9)));
            multi.SetInstanceTransform(i, new Transform3D(turn, at));
        }
    }

    private static void Walls(FilmMesh m)
    {
        const float back = 3f, thick = 0.25f, f1 = Front + thick;
        // the front wall round its two openings
        m.Block(-4f, -2.7f, 0f, 2.45f, Front, f1, Cream);
        m.Block(-1.5f, -0.4f, 0f, 2.45f, Front, f1, Cream);
        m.Block(3.4f, 4f, 0f, 2.45f, Front, f1, Cream);
        m.Block(-0.4f, 3.4f, 0f, 0.7f, Front, f1, Cream);
        m.Block(-4f, 4f, 2.45f, Eaves, Front, f1, Cream);
        m.Block(-4f, -3.75f, 0f, Eaves, f1, back, Cream);
        m.Block(3.75f, 4f, 0f, Eaves, f1, back, Cream);
        m.Block(-3.75f, 3.75f, 0f, Eaves, back - thick, back, Cream);
        foreach (float x in new[] { -4f, 3.75f })
        {
            float x1 = x + 0.25f;
            Vector3 a = new(x, Eaves, Front), b = new(x, Eaves, back), c = new(x, Ridge - 0.12f, 0f);
            Vector3 d = new(x1, Eaves, Front), e = new(x1, Eaves, back), f = new(x1, Ridge - 0.12f, 0f);
            m.Tri(a, b, c, Cream, Vector3.Left);
            m.Tri(d, e, f, Cream, Vector3.Right);
        }
        // the stone plinth, open at the door, and the corner stones
        m.Block(-4.05f, -2.7f, 0f, 0.45f, Front - 0.05f, Front, Stone);
        m.Block(-1.5f, 4.05f, 0f, 0.45f, Front - 0.05f, Front, Stone);
        m.Block(-4.05f, -4f, 0f, 0.45f, Front, back, Stone);
        m.Block(4f, 4.05f, 0f, 0.45f, Front, back, Stone);
        for (int i = 0; i < 14; i++)
            foreach (float x in new[] { -4f, 4f })
            {
                float w = i % 2 == 0 ? 0.42f : 0.28f, y = 0.45f + i * 0.345f;
                m.Block(x < 0f ? x - 0.03f : x - w, x < 0f ? x + w : x + 0.03f, y, y + 0.32f, Front - 0.03f, Front + 0.02f, i % 2 == 0 ? Stone : StoneDark);
            }
        m.Block(-1.8f, -1.2f, 6.4f, 8.1f, 0.6f, 1.2f, StoneDark);
        m.Block(-1.9f, -1.1f, 8.1f, 8.22f, 0.5f, 1.3f, Stone);
    }

    private static void Roof(FilmMesh m)
    {
        const float over = 3.45f, low = 5.02f, halfSpan = 4.35f;
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 eave = new(0f, low, side * over), top = new(0f, Ridge, 0f);
            var up = (top - eave).Normalized();
            var normal = new Vector3(0f, over, side * (Ridge - low)).Normalized();
            float length = eave.DistanceTo(top);
            var basis = new Basis(Vector3.Right, normal, Vector3.Right.Cross(normal));
            m.Box((eave + top) / 2f, new Vector3(halfSpan * 2f, 0.09f, length), Wood, basis);
            const int rows = 12, along = 30;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < along; c++)
                {
                    float w = halfSpan * 2f / along;
                    float x = -halfSpan + w * (c + 0.5f) + (r % 2 == 0 ? 0.04f : -0.04f);
                    int n = r * along + c + (side < 0 ? 0 : 1000);
                    var at = eave + up * (length * (r + 0.5f) / rows) + normal * 0.085f + Vector3.Right * x;
                    // each row laps over the one under it
                    var lap = basis.Rotated(Vector3.Right, side * -0.07f);
                    m.Box(at, new Vector3(w - 0.015f, 0.055f, length / rows + 0.06f), Tile * FilmMesh.Noise(n, 0.8f, 1.18f), lap);
                }
        }
        m.Cone(new Vector3(-halfSpan - 0.07f, Ridge + 0.09f, 0f), new Vector3(halfSpan + 0.07f, Ridge + 0.09f, 0f), 0.12f, 0.12f, Tile * 0.75f, 8);
    }

    private static void Upstairs(FilmMesh m)
    {
        foreach (float x in new[] { -2.5f, 0.1f, 2.5f })
        {
            const float y = 4.25f, w = 0.42f, h = 0.55f;
            m.Block(x - w, x + w, y - h, y + h, Front - 0.015f, Front, Glass);
            foreach (float dx in new[] { -w - 0.04f, -0.025f, w - 0.01f })
                m.Block(x + dx, x + dx + 0.05f, y - h - 0.08f, y + h + 0.08f, Front - 0.05f, Front, Stone);
            foreach (float dy in new[] { -h - 0.09f, 0.1f, h })
                m.Block(x - w - 0.08f, x + w + 0.08f, y + dy, y + dy + 0.08f, Front - 0.06f, Front, Stone);
            foreach (float s in new[] { -1f, 1f })
            {
                float cx = x + s * (w + 0.33f);
                m.Block(cx - 0.22f, cx + 0.22f, y - h, y + h, Front - 0.06f, Front, Green);
                for (int k = 0; k < 8; k++)
                    m.Block(cx - 0.17f, cx + 0.17f, y - h + 0.09f + k * 0.128f, y - h + 0.16f + k * 0.128f, Front - 0.075f, Front - 0.06f, Green * 1.25f);
            }
            m.Block(x - 0.55f, x + 0.55f, y - h - 0.3f, y - h - 0.09f, Front - 0.24f, Front, Wood);
            for (int i = 0; i < 16; i++)
            {
                float px = x - 0.5f + i / 15f, py = y - h - 0.05f + FilmMesh.Noise(i + (int)(x * 9f), 0f, 0.08f);
                m.Ball(new Vector3(px, py - 0.03f, Front - 0.14f), new Vector3(0.09f, 0.07f, 0.08f), Green * 1.2f, 7, 4);
                m.Ball(new Vector3(px, py + 0.04f, Front - 0.17f - 0.04f * (i % 2)), Vector3.One * 0.05f, i % 5 == 2 ? Canvas : Red, 7, 4);
            }
        }
    }

    private static void Door(FilmMesh m)
    {
        const float z = Front + 0.14f;
        m.Block(-2.7f, -2.55f, 0f, 2.45f, Front + 0.06f, z + 0.05f, Wood);
        m.Block(-1.65f, -1.5f, 0f, 2.45f, Front + 0.06f, z + 0.05f, Wood);
        m.Block(-2.55f, -1.65f, 2.3f, 2.45f, Front + 0.06f, z + 0.05f, Wood);
        m.Block(-2.55f, -1.65f, 0f, 0.7f, Front + 0.1f, z, Wood * 1.2f);
        m.Block(-2.45f, -1.75f, 0.12f, 0.58f, Front + 0.08f, Front + 0.1f, Wood * 0.9f);
        m.Block(-2.13f, -2.07f, 0.7f, 2.3f, Front + 0.09f, Front + 0.12f, Wood * 1.2f);
        m.Block(-2.55f, -1.65f, 1.5f, 1.56f, Front + 0.09f, Front + 0.12f, Wood * 1.2f);
        m.Ball(new Vector3(-1.77f, 1.05f, Front + 0.06f), new Vector3(0.035f, 0.035f, 0.05f), Gold);
        // the step
        m.Block(-2.85f, -1.35f, 0f, 0.1f, Front - 0.35f, Front, Stone);
    }

    private static void Window(FilmMesh m)
    {
        const float z0 = Front - 0.06f, z1 = Front + 0.08f;
        m.Block(-0.5f, -0.38f, 0.62f, 2.45f, z0, z1, Wood);
        m.Block(3.38f, 3.5f, 0.62f, 2.45f, z0, z1, Wood);
        m.Block(-0.5f, 3.5f, 2.35f, 2.47f, z0 - 0.01f, z1, Wood);
        m.Block(-0.55f, 3.55f, 0.6f, 0.72f, Front - 0.12f, z1, Stone);
        foreach (float x in new[] { 0.87f, 2.13f })
            m.Block(x - 0.025f, x + 0.025f, 0.72f, 2.35f, Front + 0.01f, Front + 0.05f, Wood);
        m.Block(-0.38f, 3.38f, 2.05f, 2.09f, Front + 0.01f, Front + 0.05f, Wood);
    }

    // lit from its own lamps: drawn unshaded, the light painted in
    private static void Shop(FilmMesh m)
    {
        Color wall = new("e9a850"), floor = new("8a5a2c"), shelf = new("6b4020");
        const float deep = -1.95f, near = Front + 0.25f;
        m.Quad(new(-0.5f, 0f, deep), new(3.5f, 0f, deep), new(3.5f, 2.5f, deep), new(-0.5f, 2.5f, deep), wall, Vector3.Forward);
        m.Quad(new(-0.5f, 0f, near), new(-0.5f, 0f, deep), new(-0.5f, 2.5f, deep), new(-0.5f, 2.5f, near), wall * 0.8f, Vector3.Right);
        m.Quad(new(3.5f, 0f, near), new(3.5f, 0f, deep), new(3.5f, 2.5f, deep), new(3.5f, 2.5f, near), wall * 0.8f, Vector3.Left);
        m.Quad(new(-0.5f, 2.46f, near), new(3.5f, 2.46f, near), new(3.5f, 2.46f, deep), new(-0.5f, 2.46f, deep), wall * 0.65f, Vector3.Down);
        m.Quad(new(-0.5f, 0.68f, Front), new(3.5f, 0.68f, Front), new(3.5f, 0.68f, deep), new(-0.5f, 0.68f, deep), floor, Vector3.Up);
        // the lamps
        foreach (float x in new[] { 0.55f, 2.45f })
        {
            m.Cone(new(x, 2.46f, -2.35f), new(x, 2.26f, -2.35f), 0.008f, 0.008f, shelf, 6);
            m.Cone(new(x, 2.26f, -2.35f), new(x, 2.13f, -2.35f), 0.04f, 0.15f, new Color("3b2a1c"), 12);
            m.Ball(new(x, 2.12f, -2.35f), new Vector3(0.09f, 0.04f, 0.09f), new Color("fff3c4"));
        }
        for (int s = 0; s < 2; s++)
        {
            float y = 1.22f + s * 0.45f;
            m.Block(-0.5f, 3.5f, y, y + 0.045f, deep - 0.02f, deep + 0.36f, shelf);
            for (int i = 0; i < 8; i++)
            {
                var at = new Vector3(-0.23f + i * 0.49f, y + 0.05f, deep + 0.2f);
                switch ((i + s * 2) % 4)
                {
                    case 0: Wreath(m, at + new Vector3(0f, 0.17f, 0f), 0.125f); break;
                    case 2: Basket(m, at, 0.17f, i * 5 + s, sticks: true); break;
                    default: Loaf(m, at, 0.19f, FilmMesh.Noise(i * 3 + s, -0.4f, 0.4f)); break;
                }
            }
        }
        // the display just behind the pane
        for (int i = 0; i < 6; i++)
        {
            var at = new Vector3(-0.08f + i * 0.63f, 0.7f, Front + 0.45f + 0.08f * (i % 2));
            if (i % 2 == 0) Basket(m, at, 0.29f, i, sticks: i == 4);
            else
            {
                Loaf(m, at, 0.25f, 0.3f - 0.2f * i);
                Loaf(m, at + new Vector3(0.03f, 0.16f, 0.02f), 0.2f, -0.5f);
            }
        }
        // behind the door's glass
        m.Quad(new(-2.62f, 0f, Front + 0.3f), new(-1.58f, 0f, Front + 0.3f), new(-1.58f, 2.4f, Front + 0.3f), new(-2.62f, 2.4f, Front + 0.3f), new Color("d8963f"), Vector3.Forward);
    }

    private static void Loaf(FilmMesh m, Vector3 at, float length, float turn)
    {
        var basis = new Basis(Vector3.Up, turn);
        var middle = at + new Vector3(0f, length * 0.4f, 0f);
        m.Ball(middle, new Vector3(length, length * 0.45f, length * 0.6f), Crust, 12, 7, basis);
        for (int i = -1; i <= 1; i++)
            m.Ball(middle + basis * new Vector3(i * length * 0.45f, length * 0.37f, 0f), new Vector3(length * 0.08f, length * 0.1f, length * 0.38f), CrustPale, 8, 4, basis * new Basis(Vector3.Up, 0.5f));
    }

    private static void Wreath(FilmMesh m, Vector3 at, float radius)
    {
        m.Torus(new Transform3D(Basis.Identity, at), radius, radius * 0.3f, Crust, 16, 8);
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.Tau / 8f;
            m.Ball(at + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius + Vector3.Forward * radius * 0.14f, Vector3.One * radius * 0.27f, CrustPale, 8, 5);
        }
    }

    private static void Basket(FilmMesh m, Vector3 at, float radius, int seed, bool sticks)
    {
        m.Cone(at, at + Vector3.Up * radius * 0.7f, radius * 0.72f, radius, Wicker, 14);
        m.Torus(new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), at + Vector3.Up * radius * 0.7f), radius, radius * 0.1f, Wicker * 1.25f, 16, 6);
        m.Torus(new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), at + Vector3.Up * radius * 0.35f), radius * 0.88f, radius * 0.06f, Wicker * 0.75f, 16, 4);
        for (int i = 0; i < (sticks ? 6 : 4); i++)
        {
            float N(int k) => FilmMesh.Noise(seed * 31 + i * 5 + k) - 0.5f;
            var p = at + new Vector3(N(0) * radius, radius * 0.75f, N(1) * radius * 0.7f);
            if (sticks)
            {
                var lean = new Vector3((i - 2.5f) * 0.17f, 1f, N(2) * 0.3f).Normalized();
                m.Ball(p + lean * radius * 0.7f, new Vector3(radius * 0.17f, radius * 1.4f, radius * 0.17f), i % 2 == 0 ? Crust : CrustPale, 8, 8, new Basis(new Quaternion(Vector3.Up, lean)));
            }
            else
                m.Ball(p, new Vector3(radius * 0.5f, radius * 0.33f, radius * 0.42f), i % 2 == 0 ? Crust : CrustPale, 10, 6, new Basis(Vector3.Up, N(3) * 3f));
        }
    }

    private static void SignBoard(FilmMesh m)
    {
        m.Block(-1.9f, 2.9f, 2.84f, 3.42f, Front - 0.07f, Front, Wood * 0.8f);
        // the gilt edges stand a little over the board, or their faces fight with its own
        foreach (float y in new[] { 2.825f, 3.385f }) m.Block(-1.93f, 2.93f, y, y + 0.05f, Front - 0.09f, Front, Gold);
        // the hanging pretzel on its bracket
        const float x = -3.35f, z = Front - 0.6f;
        m.Block(x - 0.03f, x + 0.03f, 3.62f, 3.68f, z - 0.15f, Front, Wood * 0.5f);
        m.Block(x - 0.012f, x + 0.012f, 3.34f, 3.62f, z - 0.01f, z + 0.01f, Wood * 0.5f);
        var at = new Vector3(x, 3.08f, z);
        m.Torus(new Transform3D(Basis.Identity, at), 0.27f, 0.055f, Gold, 18, 8);
        foreach (float s in new[] { -1f, 1f })
        {
            m.Torus(new Transform3D(Basis.Identity, at + new Vector3(s * 0.11f, 0.04f, 0f)), 0.125f, 0.05f, Gold, 14, 8);
        }
        m.Cone(at + new Vector3(-0.19f, -0.17f, -0.05f), at + new Vector3(0.05f, 0.05f, -0.05f), 0.045f, 0.045f, Gold * 0.9f);
        m.Cone(at + new Vector3(0.19f, -0.17f, -0.07f), at + new Vector3(-0.05f, 0.05f, -0.07f), 0.045f, 0.045f, Gold * 0.9f);
    }

    private void AddSign()
    {
        var font = ResourceLoader.Load<FontFile>("res://assets/fonts/SairaCondensed-ExtraBold.ttf");
        const string text = "BOULANGERIE";
        const int pixels = 96;
        float wide = font.GetStringSize(text, HorizontalAlignment.Left, -1, pixels).X;
        AddChild(new Label3D
        {
            Text = text, Font = font, FontSize = pixels, PixelSize = Mathf.Min(4.1f / wide, 0.0047f), Shaded = false, DoubleSided = false,
            OutlineSize = 4, OutlineModulate = new Color("2a1a0e"), Modulate = new Color("f6cf6a"),
            Position = new Vector3(0.5f, 3.13f, Front - 0.095f), Rotation = new Vector3(0f, Mathf.Pi, 0f),
        });
    }

    // hinged on the wall: its root is at the node's origin
    private static void Awning(FilmMesh m)
    {
        const float x0 = -2.95f, x1 = 3.7f, reach = -0.95f, drop = -0.22f;
        const int stripes = 17;
        for (int i = 0; i < stripes; i++)
        {
            float a = Mathf.Lerp(x0, x1, i / (float)stripes), b = Mathf.Lerp(x0, x1, (i + 1f) / stripes);
            var colour = i % 2 == 0 ? Red : Canvas;
            Vector3 p = new(a, 0f, -0.02f), q = new(b, 0f, -0.02f), r = new(b, drop, reach), s = new(a, drop, reach);
            var up = new Vector3(0f, -reach, drop).Normalized();
            m.Quad(p, q, r, s, colour, up);
            var under = Vector3.Down * 0.025f;
            m.Quad(p + under, q + under, r + under, s + under, colour * 0.7f, -up);
            // the scalloped edge
            float mid = (a + b) / 2f;
            m.Quad(new(a, drop, reach), new(b, drop, reach), new(b, drop - 0.13f, reach), new(a, drop - 0.13f, reach), colour, Vector3.Forward);
            m.Tri(new(a, drop - 0.13f, reach), new(b, drop - 0.13f, reach), new(mid, drop - 0.21f, reach), colour, Vector3.Forward);
            m.Quad(new(a, drop, reach + 0.01f), new(b, drop, reach + 0.01f), new(b, drop - 0.13f, reach + 0.01f), new(a, drop - 0.13f, reach + 0.01f), colour * 0.7f, Vector3.Back);
        }
        foreach (float x in new[] { x0 + 0.02f, x1 - 0.02f })
            m.Cone(new(x, -0.55f, -0.02f), new(x, drop - 0.02f, reach + 0.02f), 0.02f, 0.02f, new Color("3a3a40"), 6);
        m.Cone(new(x0, drop, reach), new(x1, drop, reach), 0.022f, 0.022f, new Color("3a3a40"), 6);
    }
}
