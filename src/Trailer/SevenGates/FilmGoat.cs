using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The baker's goat (#3150): white and brown, 0.75 m at the shoulder, a round loaf in its mouth, front toward -Z, origin on
/// the floor under it. From <see cref="EatsFrom"/> it chews, and the loaf goes in three bites.
/// </summary>
public sealed partial class FilmGoat : Node3D, IFilmPiece
{
    private const float ChewHz = 2.5f, FirstBite = 0.8f, BiteEvery = 1.0f;
    private const int Crumbs = 7;
    private const float Half = 0.13f;
    private static readonly Color White = new("fbf4e4"), Brown = new("a85a22"), BrownDark = new("6a3414"), Horn = new("e0bd7a"),
        Hoof = new("3a2416"), Pink = new("e89a8a"), Iris = new("ffc81e"), Black = new("150c06"), Crust = new("c07a2e"),
        CrustPale = new("e6b05c"), Crumb = new("f7e2ac"), Red = new("c42a22"), Gold = new("e8b32c");

    /// <summary>When it starts eating (seconds of the shot).</summary>
    public double EatsFrom { get; init; } = double.PositiveInfinity;

    public Func<Vector3, float>? Floor { set { } }

    // pivots: the neck's foot, the head on it, the jaw and ears on the head
    private readonly Node3D _neck = new() { Position = new Vector3(0f, 0.68f, -0.28f) };
    private readonly Node3D _head = new() { Position = new Vector3(0f, 0.29f, -0.17f) };
    private readonly Node3D _jaw = new() { Position = new Vector3(0f, -0.06f, -0.03f) };
    private readonly Node3D _tail = new() { Position = new Vector3(0f, 0.72f, 0.38f) };
    private readonly Node3D[] _ears = new Node3D[2], _loaf = new Node3D[4], _crumbs = new Node3D[Crumbs];

    public FilmGoat()
    {
        Body();
        Neck();
        Head();
        Jaw();
        Tail();
        Loaves();
        AddChild(_neck);
        AddChild(_tail);
        _neck.AddChild(_head);
        _head.AddChild(_jaw);
    }

    public void Show(double t)
    {
        float time = (float)t, s = (float)(t - EatsFrom);
        bool eating = s >= 0f;
        float chew = eating ? Mathf.Abs(Mathf.Sin(s * Mathf.Pi * ChewHz)) : 0f;
        _jaw.Rotation = new Vector3(-0.3f * chew, eating ? 0.14f * Mathf.Sin(s * Mathf.Pi * ChewHz) : 0f, 0f);
        _neck.Rotation = new Vector3(eating ? -0.08f * Mathf.Abs(Mathf.Sin(s * Mathf.Pi * ChewHz * 0.5f)) : 0.012f * Mathf.Sin(time * 2f), 0f, 0f);
        _head.Rotation = new Vector3(eating ? 0.07f * Mathf.Sin(s * Mathf.Tau * ChewHz * 0.5f) : 0f, 0f, 0.05f * Mathf.Sin(time * 0.9f));
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            // a quick flick now and then, each ear in its turn
            float beat = Mathf.PosMod(time + i * 0.57f, 1.3f);
            float flick = beat < 0.22f ? Mathf.Sin(beat / 0.22f * Mathf.Pi) : 0f;
            _ears[i].Rotation = new Vector3(0f, 0f, side * (-0.35f + 0.55f * flick));
        }
        _tail.Rotation = new Vector3(0f, 0f, Mathf.Sin(time * 7f) * (eating ? 0.45f : 0.15f));

        int bites = !eating || s < FirstBite ? 0 : Math.Min(1 + (int)((s - FirstBite) / BiteEvery), 3);
        for (int i = 0; i < _loaf.Length; i++) _loaf[i].Visible = i == bites;
        float since = bites == 0 ? -1f : s - FirstBite - (bites - 1) * BiteEvery;
        for (int i = 0; i < Crumbs; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 5 + k + bites * 37);
            bool out_ = since >= 0f && since < 0.6f;
            _crumbs[i].Visible = out_;
            if (!out_) continue;
            var from = new Vector3((N(0) - 0.5f) * 0.24f, 0.86f, -0.72f);
            var speed = new Vector3((N(1) - 0.5f) * 1.2f, 0.4f + N(2), -0.3f - 0.6f * N(3));
            var at = from + speed * since + Vector3.Down * (4.9f * since * since);
            _crumbs[i].Position = at with { Y = Mathf.Max(at.Y, 0.015f) };
            _crumbs[i].Rotation = new Vector3(since * 9f * N(4), since * 7f, 0f);
        }
    }

    // a low-poly lump whose colour is painted on by direction, so no patch lies on another
    private static void Blob(FilmMesh m, Vector3 centre, Vector3 radii, Func<Vector3, Color> paint, int around = 16, int down = 11)
    {
        Vector3 At(int i, int j)
        {
            float theta = Mathf.Pi * j / down, phi = Mathf.Tau * (i % around) / around;
            return new Vector3(Mathf.Sin(theta) * Mathf.Cos(phi), Mathf.Cos(theta), Mathf.Sin(theta) * Mathf.Sin(phi));
        }
        for (int j = 0; j < down; j++)
            for (int i = 0; i < around; i++)
            {
                Vector3 a = At(i, j), b = At(i + 1, j), c = At(i + 1, j + 1), d = At(i, j + 1);
                var mid = (a + b + c + d).Normalized();
                m.Quad(centre + a * radii, centre + b * radii, centre + c * radii, centre + d * radii, paint(mid), mid);
            }
    }

    private void Body()
    {
        var m = new FilmMesh();
        // a brown saddle with a ragged hem, and a brown rump patch low on one side
        Blob(m, new Vector3(0f, 0.6f, 0.06f), new Vector3(0.215f, 0.215f, 0.41f), d =>
            d.Y > 0.2f + 0.14f * Mathf.Sin(d.Z * 9f + d.X * 3f) && d.Z is > -0.3f and < 0.82f
            || d.X < 0f && (d - new Vector3(-0.75f, -0.1f, 0.66f)).Length() < 0.45f ? Brown : White, 36, 26);
        // the thighs and shoulders over the legs
        foreach (float side in new[] { -1f, 1f })
        {
            m.Ball(new Vector3(side * 0.12f, 0.5f, 0.3f), new Vector3(0.07f, 0.13f, 0.1f), White, 10, 7);
            m.Ball(new Vector3(side * 0.105f, 0.51f, -0.21f), new Vector3(0.06f, 0.11f, 0.08f), White, 10, 7);
        }
        foreach (float x in new[] { -0.13f, 0.13f })
        {
            foreach (var (z, knee) in new[] { (-0.22f, -0.02f), (0.3f, 0.07f) })
            {
                Vector3 hip = new(x, 0.54f, z), joint = new(x * 1.03f, 0.27f, z + knee), ankle = new(x * 1.05f, 0.075f, z);
                var sock = x < 0f == z < 0f ? Brown : White;
                m.Cone(hip, joint, 0.065f, 0.035f, White, 9);
                m.Ball(joint, Vector3.One * 0.04f, sock, 8, 5);
                m.Cone(joint, ankle, 0.034f, 0.027f, sock, 9);
                // a cloven hoof
                foreach (float toe in new[] { -0.019f, 0.019f })
                    m.Cone(new(ankle.X + toe, 0.085f, z - 0.004f), new(ankle.X + toe * 1.25f, 0f, z - 0.015f), 0.022f, 0.031f, Hoof, 7, false);
            }
        }
        AddChild(m.Node());
    }

    // in the neck's frame: from the shoulders up and forward to the head
    private void Neck()
    {
        var m = new FilmMesh();
        m.Cone(new(0f, -0.08f, 0.05f), new(0f, 0.27f, -0.15f), 0.125f, 0.082f, White, 12);
        // a red collar and its bell
        var along = new Vector3(0f, 0.35f, -0.2f).Normalized();
        var ring = new Basis(Vector3.Right, along.Cross(Vector3.Right), along);
        var at = new Vector3(0f, 0.11f, -0.06f);
        m.Torus(new Transform3D(ring, at), 0.108f, 0.018f, Red, 18, 7);
        var bell = at + ring * new Vector3(0f, 0.13f, 0f);
        if (bell.Z > at.Z) bell = at - ring * new Vector3(0f, 0.13f, 0f);
        m.Cone(bell + Vector3.Up * 0.01f, bell + new Vector3(0f, -0.06f, -0.01f), 0.02f, 0.038f, Gold, 10);
        m.Ball(bell + new Vector3(0f, -0.062f, -0.01f), Vector3.One * 0.016f, BrownDark, 8, 5);
        _neck.AddChild(m.Node());
    }

    // in the head's frame: the skull at its middle, the face toward -Z and a little down
    private void Head()
    {
        var m = new FilmMesh();
        Blob(m, new Vector3(0f, 0.02f, 0f), new Vector3(0.125f, 0.12f, 0.13f), d => Mathf.Abs(d.X) < 0.24f && d.Z < 0f ? White : Brown);
        // the muzzle, soft and short
        m.Cone(new(0f, 0.01f, -0.07f), new(0f, -0.04f, -0.2f), 0.09f, 0.062f, White, 14);
        m.Ball(new Vector3(0f, -0.04f, -0.2f), new Vector3(0.064f, 0.05f, 0.042f), White, 14, 9);
        m.Ball(new Vector3(0f, -0.018f, -0.233f), new Vector3(0.033f, 0.02f, 0.018f), Pink, 10, 6);
        foreach (float side in new[] { -1f, 1f })
        {
            m.Ball(new Vector3(side * 0.017f, -0.017f, -0.249f), Vector3.One * 0.007f, BrownDark, 6, 4);
            // big yellow eyes, the pupils lying flat
            var look = new Vector3(side * 0.62f, 0.14f, -0.77f).Normalized();
            var eye = new Vector3(side * 0.074f, 0.052f, -0.092f);
            var basis = Basis.LookingAt(look, Vector3.Up);
            m.Ball(eye, new Vector3(0.048f, 0.048f, 0.03f), Iris, 14, 9, basis);
            m.Ball(eye + basis * new Vector3(0f, 0f, -0.028f), new Vector3(0.031f, 0.013f, 0.008f), Black, 12, 6, basis);
            m.Ball(eye + basis * new Vector3(0.016f, 0.017f, -0.033f), Vector3.One * 0.008f, White, 6, 4, basis);
            // a lid over the eye, for a smug look
            m.Torus(new Transform3D(basis, eye + basis * new Vector3(0f, 0.008f, -0.012f)), 0.046f, 0.01f, BrownDark, 12, 6, 0.3f, Mathf.Pi - 0.6f);
            // horns curving back
            var from = new Vector3(side * 0.05f, 0.11f, -0.01f);
            var dir = new Vector3(side * 0.22f, 0.95f, 0.15f).Normalized();
            for (int k = 0; k < 6; k++)
            {
                var to = from + dir * 0.05f;
                float r = 0.033f - k * 0.0047f;
                m.Cone(from, to, r, r - 0.0047f, k % 2 == 0 ? Horn : Horn * 0.82f, 8);
                m.Ball(to, Vector3.One * (r - 0.0047f), Horn, 8, 5);
                from = to;
                dir = dir.Rotated(Vector3.Right, 0.36f);
            }
        }
        // a tuft between them
        for (int i = -1; i <= 1; i++)
            m.Cone(new(i * 0.022f, 0.12f, -0.055f), new(i * 0.036f, 0.165f, -0.09f), 0.022f, 0.002f, i == 0 ? White : Brown, 6, false);
        _head.AddChild(m.Node());

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            var ear = new FilmMesh();
            var tilt = new Basis(Vector3.Back, side * -0.35f);
            var mid = tilt * new Vector3(side * 0.095f, 0f, 0f);
            ear.Ball(mid, new Vector3(0.105f, 0.048f, 0.022f), Brown, 12, 8, tilt);
            ear.Ball(mid + new Vector3(0f, 0f, -0.016f), new Vector3(0.072f, 0.027f, 0.013f), Pink, 12, 8, tilt);
            var node = ear.Node();
            node.Position = new Vector3(side * 0.1f, 0.045f, 0.015f);
            _ears[i] = node;
            _head.AddChild(node);
        }
    }

    private void Jaw()
    {
        var m = new FilmMesh();
        m.Cone(new(0f, -0.005f, 0f), new(0f, -0.028f, -0.15f), 0.055f, 0.037f, White, 12);
        m.Ball(new Vector3(0f, -0.028f, -0.15f), new Vector3(0.038f, 0.03f, 0.03f), White, 10, 7);
        // the beard
        for (int i = -2; i <= 2; i++)
            m.Cone(new(i * 0.011f, -0.04f, -0.11f + Math.Abs(i) * 0.012f), new(i * 0.022f, -0.17f + Math.Abs(i) * 0.025f, -0.09f), 0.02f, 0.001f,
                i % 2 == 0 ? White : new Color("f0dcb0"), 6, false);
        _jaw.AddChild(m.Node());
    }

    private void Tail()
    {
        var m = new FilmMesh();
        m.Cone(Vector3.Zero, new(0f, 0.11f, 0.08f), 0.05f, 0.035f, White, 9);
        m.Ball(new Vector3(0f, 0.12f, 0.09f), new Vector3(0.045f, 0.065f, 0.045f), Brown, 9, 6, new Basis(Vector3.Right, 0.6f));
        _tail.AddChild(m.Node());
    }

    // whole, then three bites shorter, each in the mouth
    private void Loaves()
    {
        float[] ends = [Half, 0.075f, 0.02f, -0.04f];
        for (int stage = 0; stage < 4; stage++)
        {
            var m = new FilmMesh();
            const int around = 16, along = 16;
            float cut = ends[stage];
            Vector3 At(int i, int j)
            {
                float x = -Half * Mathf.Cos(Mathf.Pi * j / along), a = Mathf.Tau * (i % around) / around;
                float r = Profile(x);
                var p = new Vector3(x, Mathf.Sin(a) * r * 0.082f, Mathf.Cos(a) * r * 0.115f);
                // the bitten end: scalloped, where the teeth went
                float edge = cut + ((i % around) % 2 == 0 ? 0.018f : -0.012f);
                if (stage > 0 && x > edge) p = new Vector3(edge, Mathf.Sin(a) * 0.082f * Profile(edge), Mathf.Cos(a) * 0.115f * Profile(edge));
                return p;
            }
            static float Profile(float x) => Mathf.Sqrt(Mathf.Max(1f - x * x / (Half * Half), 0f));
            for (int j = 0; j < along; j++)
                for (int i = 0; i < around; i++)
                {
                    Vector3 a = At(i, j), b = At(i + 1, j), c = At(i + 1, j + 1), d = At(i, j + 1);
                    var mid = (a + b + c + d) / 4f;
                    float x = -Half * Mathf.Cos(Mathf.Pi * (j + 0.5f) / along);
                    // two floured cuts across the top
                    var colour = Mathf.Sin(Mathf.Tau * (i + 0.5f) / around) > 0.6f && Mathf.Abs(Mathf.Abs(x) - 0.045f) < 0.017f ? CrustPale : Crust;
                    m.Quad(a, b, c, d, colour, mid with { X = mid.X * 0.4f });
                }
            if (stage > 0)
                for (int i = 0; i < around; i++)
                    m.Tri(At(i, along), At(i + 1, along), new Vector3(cut - 0.015f, 0f, 0f), Crumb, Vector3.Right);
            var node = m.Node();
            node.Position = new Vector3(0f, -0.105f, -0.255f);
            node.Visible = stage == 0;
            _loaf[stage] = node;
            _head.AddChild(node);
        }
        for (int i = 0; i < Crumbs; i++)
        {
            var m = new FilmMesh();
            m.Box(Vector3.Zero, Vector3.One * (0.018f + 0.016f * FilmMesh.Noise(i + 5)), i % 2 == 0 ? Crumb : CrustPale);
            var node = m.Node();
            node.Visible = false;
            _crumbs[i] = node;
            AddChild(node);
        }
    }
}
