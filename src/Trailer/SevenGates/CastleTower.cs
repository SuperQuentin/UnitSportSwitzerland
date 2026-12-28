using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A tower of Echallens castle (#3150): round, 3.2 m radius, 15 m to the eaves and a tiled cone to 21 m, origin at the
/// middle of its foot; 14 m of roofed wall 9 m high runs from it toward +X (screen left seen from the front, -Z).
/// From <see cref="ShakesAt"/> it shudders and stones come loose.
/// </summary>
public sealed partial class CastleTower : Node3D, IFilmPiece
{
    public const float Radius = 3.2f, Eaves = 15f, Top = 21f;
    private const int Stones = 40;
    private static readonly Color Stone = new("b0a58e"), Dark = new("7a7060"), Slit = new("211c18"), Tile = new("8a3a27");

    private readonly Node3D _building = new();
    private readonly MultiMeshInstance3D _loose;

    public double ShakesAt { get; init; } = double.PositiveInfinity;

    public Func<Vector3, float>? Floor { set { } }

    public CastleTower()
    {
        var m = new FilmMesh();
        Tower(m);
        Wall(m);
        _building.AddChild(m.Node());
        AddChild(_building);
        var stone = new FilmMesh();
        stone.Box(Vector3.Zero, new Vector3(0.5f, 0.32f, 0.36f), Stone);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = stone.Build(), InstanceCount = Stones };
        for (int i = 0; i < Stones; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-10f, -1f, -10f), new Vector3(20f, 20f, 20f));
        _loose = new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = FilmMesh.Lit, Visible = false };
        AddChild(_loose);
    }

    public void Show(double t)
    {
        // before the blow (or without one) nothing moves
        float s = (float)Math.Max(t - ShakesAt, -1.0);
        float shake = s < 0f ? 0f : Mathf.Exp(-s * 2.2f);
        _building.Rotation = new Vector3(Mathf.Sin(s * 41f) * 0.006f * shake, 0f, Mathf.Sin(s * 33f) * 0.009f * shake);
        _building.Position = new Vector3(Mathf.Sin(s * 57f) * 0.05f * shake, 0f, 0f);
        _loose.Visible = s >= 0f && s < 4f;
        if (!_loose.Visible) return;
        for (int i = 0; i < Stones; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 11 + k);
            // off the face the camera sees
            float a = -Mathf.Pi / 2f + (N(0) - 0.5f) * 2.6f;
            var round = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var from = round * (Radius + 0.1f) + Vector3.Up * (6f + N(1) * 9f);
            float u = Mathf.Max(s - N(2) * 0.6f, 0f);
            float land = Mathf.Sqrt(2f * (from.Y - 0.15f) / 9.8f);
            float fly = Mathf.Min(u, land);
            var at = from + round * (1f + N(3) * 2f) * fly + Vector3.Down * (4.9f * fly * fly);
            var turn = new Basis(new Vector3(N(4) - 0.5f, N(5), N(6) - 0.5f).Normalized(), fly * (2f + 5f * N(7)));
            _loose.Multimesh.SetInstanceTransform(i, new Transform3D(turn.Scaled(Vector3.One * (u > 0f ? 0.6f + 0.7f * N(8) : 0.001f)), at));
        }
    }

    private static Vector3 Round(float a, float radius, float y) => new(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius);

    private static void Tower(FilmMesh m)
    {
        const int courses = 30, around = 34;
        // the mortar behind the stones
        m.Cone(Vector3.Zero, Vector3.Up * Eaves, Radius - 0.04f, Radius - 0.04f, Dark * 1.1f, around);
        for (int r = 0; r < courses; r++)
        {
            float y0 = r * Eaves / courses + 0.025f, y1 = (r + 1) * Eaves / courses - 0.025f;
            bool band = r is 9 or 24 or 29;
            float out_ = band ? Radius + 0.12f : Radius;
            // a splayed foot
            float foot = r < 3 ? (3 - r) * 0.1f : 0f;
            for (int i = 0; i < around; i++)
            {
                float a0 = (i + r % 2 * 0.5f) * Mathf.Tau / around + 0.006f, a1 = a0 + Mathf.Tau / around - 0.012f;
                var colour = (band ? Dark : Stone) * FilmMesh.Noise(r * 97 + i, 0.84f, 1.12f);
                var normal = Round((a0 + a1) / 2f, 1f, 0f);
                Vector3 p = Round(a0, out_ + foot, y0), q = Round(a1, out_ + foot, y0), t = Round(a1, out_ + foot, y1), s = Round(a0, out_ + foot, y1);
                m.Quad(p, q, t, s, colour, normal);
                if (band || foot > 0f)
                {
                    m.Quad(s, t, Round(a1, Radius - 0.04f, y1), Round(a0, Radius - 0.04f, y1), colour, Vector3.Up);
                    m.Quad(p, q, Round(a1, Radius - 0.04f, y0), Round(a0, Radius - 0.04f, y0), colour, Vector3.Down);
                }
            }
        }
        // arrow slits, a stone surround round each
        foreach (var (a, y) in new[] { (-1.57f, 3.4f), (-1.0f, 7.2f), (-2.15f, 9.6f), (-1.57f, 13.2f), (-0.35f, 11f), (-2.8f, 6f), (1.2f, 8f) })
        {
            var basis = new Basis(Vector3.Up, -a + Mathf.Pi / 2f);
            var at = Round(a, Radius + 0.01f, y);
            m.Box(at, new Vector3(0.48f, 1.25f, 0.06f), Stone * 1.18f, basis);
            m.Box(at + Round(a, 0.045f, 0f), new Vector3(0.15f, 0.95f, 0.03f), Slit, basis);
            m.Box(at + Round(a, 0.045f, 0.12f), new Vector3(0.3f, 0.12f, 0.032f), Slit, basis);
        }
        // the roof: rows of tiles up the cone
        const float eaveRadius = 3.75f, eaveY = Eaves - 0.15f;
        const int rows = 18, per = 40;
        m.Cone(Vector3.Up * (Eaves - 0.1f), Vector3.Up * (Top - 0.1f), eaveRadius - 0.12f, 0.02f, Tile * 0.6f, per);
        for (int r = 0; r < rows; r++)
        {
            float k0 = r / (float)rows, k1 = (r + 1.18f) / rows;
            float r0 = Mathf.Lerp(eaveRadius, 0.06f, k0) + 0.02f, r1 = Mathf.Lerp(eaveRadius, 0.06f, Mathf.Min(k1, 1f)) - 0.05f;
            float y0 = Mathf.Lerp(eaveY, Top, k0), y1 = Mathf.Lerp(eaveY, Top, Mathf.Min(k1, 1f));
            for (int i = 0; i < per; i++)
            {
                float a0 = (i + r % 2 * 0.5f) * Mathf.Tau / per, a1 = a0 + Mathf.Tau / per - 0.008f;
                m.Quad(Round(a0, r0, y0), Round(a1, r0, y0), Round(a1, r1, y1), Round(a0, r1, y1),
                    Tile * FilmMesh.Noise(r * 131 + i, 0.78f, 1.2f), Round((a0 + a1) / 2f, 1f, 0.6f));
            }
        }
        m.Cone(Vector3.Up * (Top - 0.25f), Vector3.Up * (Top + 0.25f), 0.2f, 0.07f, Dark * 0.6f, 10);
        m.Ball(Vector3.Up * (Top + 0.38f), Vector3.One * 0.17f, new Color("caa04a"));
        m.Cone(Vector3.Up * (Top + 0.4f), Vector3.Up * (Top + 1.1f), 0.035f, 0.008f, new Color("caa04a"), 6);
    }

    private static void Wall(FilmMesh m)
    {
        const float x0 = 2.9f, x1 = 17.2f, height = 9f, half = 0.6f, over = 0.9f, low = 8.85f, ridge = 10.7f;
        m.Block(x0, x1, 0f, height - 0.03f, -half + 0.04f, half, Dark * 1.1f);
        const int courses = 18;
        for (int r = 0; r < courses; r++)
        {
            float x = x0 + (r % 2) * 0.35f;
            for (int i = 0; x < x1 - 0.05f; i++)
            {
                float w = FilmMesh.Noise(r * 53 + i, 0.55f, 1.05f), end = Mathf.Min(x + w, x1);
                var colour = (r == 9 ? Dark : Stone) * FilmMesh.Noise(r * 89 + i, 0.84f, 1.12f);
                m.Block(x + 0.015f, end - 0.015f, r * height / courses + 0.035f, (r + 1) * height / courses - 0.005f, -half - (r == 9 ? 0.06f : 0f), -half + 0.1f, colour);
                x = end;
            }
        }
        for (float x = 5.6f; x < 16f; x += 2.6f)
            foreach (float y in new[] { 3.6f, 6.9f })
            {
                m.Block(x - 0.45f, x + 0.45f, y - 0.65f, y + 0.65f, -half - 0.05f, -half, Stone * 1.18f);
                m.Block(x - 0.3f, x + 0.3f, y - 0.5f, y + 0.5f, -half - 0.07f, -half - 0.05f, Slit);
                m.Block(x - 0.03f, x + 0.03f, y - 0.5f, y + 0.5f, -half - 0.09f, -half - 0.07f, Stone);
            }
        foreach (float side in new[] { -1f, 1f })
        {
            const int rows = 7;
            float length = new Vector2(over, ridge - low).Length();
            var normal = new Vector3(0f, over, side * (ridge - low)).Normalized();
            for (int r = 0; r < rows; r++)
                for (float x = x0; x < x1; x += 0.42f)
                {
                    // the last one stops at the gable, lapping rows 3 cm apart there so their ends do not fight
                    float wide = Mathf.Min(0.405f, x1 + 0.1f + (r % 2) * 0.03f - x);
                    var at = new Vector3(x + wide / 2f, 0f, 0f) + new Vector3(0f, low, side * over).Lerp(new Vector3(0f, ridge, 0f), (r + 0.5f) / rows);
                    var basis = new Basis(Vector3.Right, normal, Vector3.Right.Cross(normal)).Rotated(Vector3.Right, side * -0.08f);
                    m.Box(at, new Vector3(wide, 0.08f, length / rows + 0.07f), Tile * FilmMesh.Noise((int)(x * 40f) + r * 17, 0.78f, 1.2f), basis);
                }
        }
        m.Cone(new Vector3(x0, ridge + 0.05f, 0f), new Vector3(x1 + 0.17f, ridge + 0.05f, 0f), 0.13f, 0.13f, Tile * 0.7f);
        m.Tri(new(x1, height, -half), new(x1, height, half), new(x1, ridge - 0.1f, 0f), Stone, Vector3.Right);
    }
}
