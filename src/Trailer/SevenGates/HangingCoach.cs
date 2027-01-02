using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A post coach hanging on two ropes (#3150). Origin at the ropes' anchors (on the Z axis, ±<see cref="Span"/>), the body
/// <see cref="RopeLength"/> m under them, its front (nose) toward -Z. <see cref="Tilt"/> pitches it nose down; after
/// <see cref="SnapsAt"/> the front rope breaks and the coach settles under the rear one. Lit windows, waving passengers.
/// </summary>
public sealed partial class HangingCoach : Node3D, IFilmPiece
{
    public const float Length = 10.4f, Width = 2.5f, Height = 3f, Span = 3.2f;
    private const float HalfW = Width / 2f, HalfL = Length / 2f, HalfH = Height / 2f;
    private const int PerSide = 7;
    private const float Hook = HalfH + 0.12f, HookZ = 3.9f, RopeRadius = 0.09f;
    private static readonly Color Yellow = new("f7c80a"), White = new("f4f1e8"), Black = new("15131a"), Red = new("c81e22"), Steel = new("8d8f96");

    private readonly Node3D _body = new();
    private readonly Node3D[] _arms;
    private readonly Rope _front, _rear;
    private readonly Vector3[] _frontPath = new Vector3[12], _rearPath = new Vector3[2];
    private Transform3D _pose = Transform3D.Identity;

    /// <summary>Degrees at t: 0 level, 90 nose down.</summary>
    public Func<double, float>? Tilt { get; init; }
    /// <summary>Metres below its rest at t.</summary>
    public Func<double, float>? Drop { get; init; }
    /// <summary>The sideways swing about the anchors, degrees to each side.</summary>
    public float Swing { get; init; } = 3f;
    /// <summary>When the front rope breaks.</summary>
    public double SnapsAt { get; init; } = double.PositiveInfinity;
    /// <summary>Anchors to the coach's middle, metres.</summary>
    public float RopeLength { get; init; } = 9f;

    public Func<Vector3, float>? Floor { set { } }

    public HangingCoach()
    {
        var m = new FilmMesh();
        Body(m);
        _body.AddChild(m.Node());
        var glow = new FilmMesh();
        var people = new FilmMesh();
        var arms = new System.Collections.Generic.List<Node3D>();
        foreach (float side in new[] { 1f, -1f })
            for (int i = 0; i < PerSide; i++)
            {
                float z = WindowZ(i);
                float x = side * (HalfW + 0.012f);
                glow.Quad(new(x, -0.02f, z - 0.55f), new(x, -0.02f, z + 0.55f), new(x, 0.98f, z + 0.55f), new(x, 0.98f, z - 0.55f),
                    new Color("ffe9a8"), new Vector3(side, 0f, 0f));
                int n = i + (side > 0 ? 0 : 20);
                if (i % 3 == 2 && side < 0) continue;
                float px = side * (HalfW + 0.04f), at = z + FilmMesh.Noise(n, -0.18f, 0.18f);
                var dark = new Color("3a2438");
                people.Ball(new(px, 0.42f, at), new(0.012f, 0.2f, 0.19f), dark, 10, 8);
                people.Ball(new(px, 0.1f, at), new(0.012f, 0.17f, 0.34f), dark, 10, 6);
                if (n % 2 != 0) continue;
                var arm = new FilmMesh();
                arm.Box(new(0f, 0.22f, 0f), new(0.02f, 0.44f, 0.09f), dark);
                arm.Ball(new(0f, 0.5f, 0f), new(0.015f, 0.09f, 0.085f), dark, 8, 6);
                var node = arm.Node(FilmMesh.Glow());
                node.Position = new Vector3(side * (HalfW + 0.075f), 0.2f, at + (n % 4 == 0 ? 0.28f : -0.28f));
                arms.Add(node);
                _body.AddChild(node);
            }
        // the windscreen, lit too, with the driver
        foreach (float end in new[] { -1f, 1f })
        {
            float z = end * (HalfL + 0.012f);
            glow.Quad(new(-1.08f, -0.1f, z), new(1.08f, -0.1f, z), new(1.08f, 1.02f, z), new(-1.08f, 1.02f, z), new Color("ffe9a8"), new Vector3(0f, 0f, end));
            people.Ball(new(0.55f * end, 0.45f, end * (HalfL + 0.04f)), new(0.19f, 0.2f, 0.012f), new Color("3a2438"), 10, 8);
            people.Ball(new(0.55f * end, 0.1f, end * (HalfL + 0.04f)), new(0.34f, 0.18f, 0.012f), new Color("3a2438"), 10, 6);
        }
        _body.AddChild(glow.Node(FilmMesh.Glow()));
        _body.AddChild(people.Node(FilmMesh.Glow()));
        _arms = [.. arms];
        AddChild(_body);
        _front = new Rope(_ => _frontPath, RopeRadius);
        _rear = new Rope(_ => _rearPath, RopeRadius);
        AddChild(_front);
        AddChild(_rear);
    }

    private static float WindowZ(int i) => -HalfL + 1.25f + i * 1.32f;

    /// <summary>A point on the roof, <paramref name="along"/> 0 (front) to 1 (rear), as last shown, in the parent's frame.</summary>
    public Vector3 RoofAt(float along) => Transform * (_pose * new Vector3(0f, HalfH + 0.12f, Mathf.Lerp(-HalfL + 0.4f, HalfL - 0.4f, along)));

    /// <summary>
    /// The sill of side window <paramref name="i"/>, outside the glass, where a child leans from: 0-6 the right side (+X) front
    /// to back, 7-13 the left. As last shown, in the parent's frame.
    /// </summary>
    public Vector3 WindowAt(int i)
    {
        float side = i / PerSide % 2 == 0 ? 1f : -1f;
        return Transform * (_pose * new Vector3(side * (HalfW + 0.12f), 0.02f, WindowZ(i % PerSide)));
    }

    public void Show(double t)
    {
        float tilt = Mathf.DegToRad(Tilt?.Invoke(t) ?? 0f), drop = Drop?.Invoke(t) ?? 0f;
        float since = (float)(t - SnapsAt);
        var turn = new Basis(Vector3.Right, -tilt);
        var centre = new Vector3(0f, -RopeLength - drop, 0f);
        float jolt = 0f;
        if (since > 0f)
        {
            // it falls to hang under the rear rope, overshooting once or twice
            float k = 1f - Mathf.Exp(-since * 3f) * Mathf.Cos(since * 6f);
            var hang = turn * new Vector3(0f, Hook, HookZ);
            var under = new Vector3(0f, -(RopeLength - Hook) - drop, Span) - hang;
            centre = centre.Lerp(under, k);
            jolt = 7f * Mathf.Exp(-since * 1.2f) * Mathf.Sin(since * 4f);
        }
        var sway = new Basis(Vector3.Back, Mathf.DegToRad(Swing * Mathf.Sin((float)t * 1.7f) + jolt * 0.6f));
        _pose = new Transform3D(sway, Vector3.Zero) * new Transform3D(turn, centre);
        _body.Transform = _pose;

        var hookFront = _pose * new Vector3(0f, Hook, -HookZ);
        var hookRear = _pose * new Vector3(0f, Hook, HookZ);
        _rearPath[0] = new Vector3(0f, 0f, Span);
        _rearPath[1] = hookRear;
        var anchor = new Vector3(0f, 0f, -Span);
        int last = _frontPath.Length - 1;
        for (int i = 0; i <= last; i++)
        {
            float k = i / (float)last;
            var p = anchor.Lerp(hookFront, k);
            if (since > 0f)
            {
                // the upper stump whips back and falls slack
                float whip = Mathf.Exp(-since * 1.6f);
                float stump = Mathf.Lerp(0.35f, 0.75f, Mathf.Exp(-since * 2f));
                p = anchor + new Vector3(Mathf.Sin(since * 11f - k * 5f) * 2.2f * whip * k, -RopeLength * stump * k,
                    Mathf.Sin(since * 8f - k * 4f) * 1.6f * whip * k - 1.2f * whip * k);
            }
            _frontPath[i] = p;
        }
        _front.Show(t);
        _rear.Show(t);
        for (int i = 0; i < _arms.Length; i++)
            _arms[i].Rotation = new Vector3(Mathf.Sin((float)t * (8f + i % 3) + i * 2.1f) * 0.6f, 0f, 0f);
    }

    private static void Body(FilmMesh m)
    {
        // the shell: a yellow lower body, a black window band, a white roof
        m.Block(-HalfW, HalfW, -HalfH + 0.35f, -0.12f, -HalfL, HalfL, Yellow);
        m.Block(-HalfW + 0.012f, HalfW - 0.012f, -0.14f, 1.12f, -HalfL + 0.012f, HalfL - 0.012f, Black);
        m.Block(-HalfW, HalfW, 1.1f, 1.3f, -HalfL, HalfL, Yellow);
        m.Block(-HalfW + 0.08f, HalfW - 0.08f, 1.28f, HalfH + 0.05f, -HalfL + 0.12f, HalfL - 0.12f, White);
        // a yellow rim, a luggage hatch and a Swiss cross: nose down, the roof is what is seen
        foreach (float x in new[] { -1f, 0.85f })
            m.Block(x, x + 0.15f, HalfH + 0.035f, HalfH + 0.075f, -HalfL + 0.35f, HalfL - 0.35f, Yellow);
        m.Block(-0.72f, 0.72f, HalfH + 0.033f, HalfH + 0.09f, -1.62f, -0.18f, Red);
        m.Block(-0.14f, 0.14f, HalfH + 0.08f, HalfH + 0.1f, -1.38f, -0.42f, White);
        m.Block(-0.48f, -0.14f, HalfH + 0.08f, HalfH + 0.1f, -1.04f, -0.76f, White);
        m.Block(0.14f, 0.48f, HalfH + 0.08f, HalfH + 0.1f, -1.04f, -0.76f, White);
        m.Block(-0.6f, 0.6f, HalfH + 0.03f, HalfH + 0.25f, 0.9f, 2.7f, Steel);
        foreach (float z in new[] { -HookZ, HookZ })
        {
            m.Block(-0.3f, 0.3f, HalfH + 0.028f, Hook, z - 0.3f, z + 0.3f, Black);
            m.Torus(new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2f), new(0f, Hook + 0.08f, z)), 0.18f, 0.06f, Steel);
        }
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * HalfW;
            m.Block(x - 0.02f, x + 0.02f, -0.42f, -0.3f, -HalfL + 0.05f, HalfL - 0.05f, Red);
            m.Block(x - 0.025f, x + 0.025f, -0.56f, -0.48f, -HalfL + 0.05f, HalfL - 0.05f, White);
            foreach (float z in new[] { -3.2f, 2.4f, 3.7f })
            {
                m.Cone(new(side * (HalfW - 0.3f), -HalfH + 0.42f, z), new(side * (HalfW + 0.07f), -HalfH + 0.42f, z), 0.55f, 0.55f, Black, 16, false);
                m.Cone(new(side * (HalfW + 0.07f), -HalfH + 0.42f, z), new(side * (HalfW + 0.1f), -HalfH + 0.42f, z), 0.27f, 0.24f, Steel, 12, false);
            }
            // mirrors
            m.Cone(new(side * HalfW, 1.05f, -HalfL), new(side * (HalfW + 0.32f), 0.7f, -HalfL - 0.45f), 0.035f, 0.035f, Black, 6);
            m.Box(new(side * (HalfW + 0.32f), 0.45f, -HalfL - 0.45f), new(0.14f, 0.55f, 0.24f), Black);
            foreach (float end in new[] { -1f, 1f })
                m.Ball(new(side * 0.88f, -0.75f, end * HalfL), new(0.2f, 0.13f, 0.05f), end < 0 ? new Color("fff6c8") : Red, 10, 6);
        }
        m.Block(-1.2f, 1.2f, -HalfH + 0.33f, -HalfH + 0.55f, -HalfL - 0.08f, HalfL + 0.08f, Black);
        // a Swiss plate on the nose
        float nose = -HalfL - 0.025f;
        m.Block(-0.3f, 0.3f, -0.75f, -0.2f, nose, nose + 0.02f, Red);
        m.Block(-0.06f, 0.06f, -0.66f, -0.29f, nose - 0.012f, nose, White);
        m.Block(-0.19f, -0.06f, -0.535f, -0.415f, nose - 0.012f, nose, White);
        m.Block(0.06f, 0.19f, -0.535f, -0.415f, nose - 0.012f, nose, White);
    }
}
