using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// One half of a Swiss chocolate bar, 8 x 6.4 cm, in its red paper with a white cross: origin at the paper's middle,
/// the face toward -Z, the broken end toward the reader's right (<c>left</c>) or left.
/// </summary>
public sealed partial class HalfChocolate : Node3D
{
    private static readonly Color Cocoa = new("5a2f18"), Square = new("7d4726"), Red = new("d2161d"), White = new("ffffff"), Foil = new("dfe3e8");

    public HalfChocolate(bool left = true)
    {
        // drawn as the left half: the paper round x = 0, the break at +0.052
        var body = new Node3D { Rotation = new Vector3(0f, Mathf.Pi, 0f), Scale = new Vector3(left ? 1f : -1f, 1f, 1f) };
        AddChild(body);
        // well inside the paper all round, so their edges never run side by side
        const float Half = 0.0255f;
        // both halves cut along the same broken line, one its mirror
        float flip = left ? 1f : -1f;
        Vector2[] broken =
        [
            new(-0.022f, -Half), new(0.052f + 0.004f * flip, -Half), new(0.052f - 0.006f * flip, -0.011f),
            new(0.052f + 0.005f * flip, -0.003f), new(0.052f - 0.004f * flip, 0.010f), new(0.052f + 0.003f * flip, Half), new(-0.022f, Half),
        ];
        body.AddChild(FilmHand.Part(Grip.Slab(broken, -0.006f, 0.006f), Cocoa, 0f));
        foreach (float y in new[] { -0.012f, 0.012f })
            body.AddChild(FilmHand.Part(Grip.Slab(Grip.Box(0.034f, y - 0.0095f, 0.046f, y + 0.0095f), 0.0062f, 0.0152f), Square, 0f));
        // silver peeking from the torn end of the paper; beside it, not under it, so no two faces lie over each other
        Vector2[] red = Torn(0.014f, 0.0045f, 0.0345f), silver = Torn(0.025f, 0.006f, 0.0345f);
        var strip = new List<Vector2>(red[1..^1]);
        for (int i = silver.Length - 2; i >= 1; i--) strip.Add(silver[i]);
        body.AddChild(Flat(Grip.Slab([.. strip], -0.015f, 0.0155f), Foil, 0f));
        body.AddChild(Flat(Grip.Slab(red, -0.015f, 0.0165f), Red));
        const float A = 0.0055f, B = 0.017f;
        Vector2[] cross = [new(-A, -B), new(A, -B), new(A, -A), new(B, -A), new(B, A), new(A, A), new(A, B), new(-A, B), new(-A, A), new(-B, A), new(-B, -A), new(-A, -A)];
        for (int i = 0; i < cross.Length; i++) cross[i] += new Vector2(-0.005f, 0.006f);
        body.AddChild(Flat(Grip.Slab(cross, 0.012f, 0.0255f), White, 0f));
    }

    // the wrapper's red and white stay themselves from every side: no shade
    private static MeshInstance3D Flat(Mesh mesh, Color color, float outline = 0.0013f)
    {
        var material = new StandardMaterial3D { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        if (outline > 0f)
            material.NextPass = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = FilmHand.Ink,
                CullMode = BaseMaterial3D.CullModeEnum.Front, Grow = true, GrowAmount = outline,
            };
        return new MeshInstance3D { Mesh = mesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    private static Vector2[] Torn(float at, float tooth, float half)
    {
        var line = new List<Vector2> { new(-0.034f, -half) };
        for (int i = 0; i <= 6; i++) line.Add(new Vector2(at + (i % 2 == 0 ? tooth : -tooth), -half + half * 2f * i / 6f));
        line.Add(new Vector2(-0.034f, half));
        return [.. line];
    }
}

/// <summary>
/// A close-up of friends sharing (#3150): a woman's hand in an army sleeve holds out a chocolate bar, a young man's in a
/// fingerless glove takes the other end; it breaks at <c>breaksAt</c> and his half goes with him. About 0.4 m wide,
/// origin at the bar, seen from -Z.
/// </summary>
public sealed partial class ChocolateShare : Node3D, IFilmPiece
{
    private static readonly Color Army = new("4d6b33"), Dark = new("2c2531"), Glove = new("17131a");

    private readonly double _breaksAt;
    private readonly Node3D _hers = new(), _his = new(), _hisHand = new(), _crumbs = new();
    private readonly Node3D[] _crumb = new Node3D[7];

    public Func<Vector3, float>? Floor { set { } }

    public ChocolateShare(double breaksAt)
    {
        _breaksAt = breaksAt;
        // drawn as seen: x to the reader's right, z toward the reader
        var scene = new Node3D { Rotation = new Vector3(0f, Mathf.Pi, 0f) };
        AddChild(scene);
        scene.AddChild(_hers);
        scene.AddChild(_his);
        scene.AddChild(_crumbs);
        // the halves meet at x = 0; each turns its face to the reader
        _hers.AddChild(new HalfChocolate(true) { Position = new Vector3(-0.052f, 0f, 0f), Rotation = new Vector3(0f, Mathf.Pi, 0f) });
        _his.AddChild(new HalfChocolate(false) { Position = new Vector3(0.052f, 0f, 0f), Rotation = new Vector3(0f, Mathf.Pi, 0f) });

        var hers = Holding(1, 0.9f, new Vector3(-0.078f, -0.026f, 0.002f), new Vector3(-0.72f, -0.69f, 0.05f));
        hers.AddChild(FilmHand.Sleeve(Army, 0.03f, 0.42f, 0.034f, 0.025f, rolled: false));
        _hers.AddChild(hers);
        var his = Holding(-1, 1.06f, new Vector3(0.078f, -0.026f, 0.002f), new Vector3(0.72f, -0.69f, 0.05f)).Glove(Glove);
        his.AddChild(FilmHand.Sleeve(Dark, 0.045f, 0.42f, 0.040f, 0.031f, rolled: false));
        _hisHand.AddChild(his);
        _his.AddChild(_hisHand);

        for (int i = 0; i < _crumb.Length; i++)
        {
            _crumb[i] = FilmHand.Part(new BoxMesh { Size = Vector3.One * (0.003f + 0.004f * FilmMesh.Noise(i)) }, new Color("5a2f18"), 0f);
            _crumbs.AddChild(_crumb[i]);
        }
    }

    // thumb in front of the paper, the fingers behind it, the wrist away toward 'wrist'
    private static FilmHand Holding(int side, float girth, Vector3 at, Vector3 wrist)
    {
        var hand = new FilmHand(side, girth, armTo: 0.05f);
        var (thumb, index) = Grip.Pinch(hand, 0.047f);
        Grip.Place(hand, (thumb + index) / 2f, index - thumb, Vector3.Back, at, Vector3.Forward, wrist);
        return hand;
    }

    public void Show(double t)
    {
        float since = (float)(t - _breaksAt);
        // his hand comes in before the break
        float arrive = Mathf.SmoothStep(0f, 1f, (since + 0.9f) / 0.65f);
        _hisHand.Position = new Vector3(0.16f, -0.09f, 0.01f) * (1f - arrive);
        // both bend it down, it snaps, then his half comes away with him
        float strain = since < 0f ? Mathf.Clamp(1f + since / 0.35f, 0f, 1f) : 0f;
        float apart = Mathf.SmoothStep(0f, 1f, since / 0.6f);
        float jolt = since < 0f ? 0f : Mathf.Exp(-since * 9f) * Mathf.Cos(since * 28f);
        var shake = new Vector3(0f, Mathf.Sin((float)t * 63f) * 0.0012f * strain, 0f);
        Bend(_hers, -1f, strain * 0.05f + (since < 0f ? 0f : 0.10f * jolt + 0.08f * apart));
        Bend(_his, 1f, strain * 0.05f + (since < 0f ? 0f : 0.14f * jolt + 0.10f * apart));
        _hers.Position += new Vector3(-0.012f, -0.008f, 0f) * apart + shake;
        _his.Position += new Vector3(0.058f, 0.030f, 0f) * apart + new Vector3(0.006f * jolt, 0f, 0f) + shake;

        _crumbs.Visible = since >= 0f && since < 0.9f;
        if (!_crumbs.Visible) return;
        for (int i = 0; i < _crumb.Length; i++)
        {
            float vx = FilmMesh.Noise(i * 3 + 1) - 0.5f, vy = FilmMesh.Noise(i * 3 + 2), delay = 0.04f * FilmMesh.Noise(i * 3 + 3);
            float s = Mathf.Max(since - delay, 0f);
            _crumb[i].Position = new Vector3(vx * 0.02f + vx * 0.18f * s, -0.01f + vy * 0.14f * s - 0.6f * s * s, 0.014f);
            _crumb[i].Rotation = new Vector3(s * 9f * vx, s * 7f, i);
        }
    }

    // turns a side about the break, its outer end going down
    private static void Bend(Node3D side, float way, float angle)
    {
        side.Rotation = new Vector3(0f, 0f, -way * angle);
        side.Position = Vector3.Zero;
    }
}
