using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Core;

namespace UnitSport.Trailer;

// Part 7. Each move's timing, in seconds from its beat ("s"):
//   Knead         both palms on the dough lying KneadDough from the figure's origin, forward and back every 0.9 s
//   HoldLoaf      the loaf on both open hands before the belly, palms up, elbows down
//   OfferLoaf     from there, stretched out at chest height by 0.45, a slight bow, holds
//   BiteLoaf      both hands at the loaf's sides, at the mouth by 0.5, bitten at 0.65, back to the chest by 1.1, chewing
//   TearPage      both fists together before the chest, torn apart by 0.3, down to the sides by 0.7
//   Embrace       his arms round somebody 0.34 m ahead (Move.Hug) by 0.5, head bowed onto their left shoulder
//   Writhe        hands to the throat by 0.25, staggering where it stands, arched back, shaking
public sealed partial class FilmFigure
{
    private const double BiteTime = 0.65;
    private const float BurnAwaySeconds = 1.6f;

    /// <summary><see cref="Move.Knead"/>: the underside of the dough, from the figure's origin (right, up, ahead; metres).</summary>
    public static readonly Vector3 KneadDough = new(0f, 0.92f, 0.40f);

    private Loaf? _loaf;
    private Vector3 _loafAt;
    private FigureSkin? _bothFists;
    private MeshInstance3D? _beard;

    private double? _burnsAt;
    private ShaderMaterial? _burnMat;
    private BurningShards? _sparks;

    /// <summary>The shot's time from which the figure burns away like paper, feet first, over 1.6 s (not for the Collector).</summary>
    public double? BurnsAt
    {
        get => _burnsAt;
        init
        {
            _burnsAt = value;
            if (value is not { } at || _collector) return;
            _burnMat = (ShaderMaterial)FigureFilmMaterial().Duplicate();
            _burnMat.Shader = GD.Load<Shader>("res://shaders/film_paperburn.gdshader");
            AddChild(_sparks = new BurningShards(at + 0.8) { Size = 0.28f * _scale });
        }
    }

    /// <summary>Where the loaf in this figure's hands is after <see cref="Show"/> (its underside's middle), in the frame of this node's parent.</summary>
    public Vector3 LoafAt() => _loafAt;

    private static bool HoldsLoaf(Move m) => m is Move.HoldLoaf or Move.OfferLoaf or Move.BiteLoaf;

    private void PreparePart7(Move move)
    {
        if (HoldsLoaf(move) && _loaf == null)
        {
            _body.AddChild(_loaf = new Loaf { Scale = Vector3.One / _scale, Visible = false });
        }
        if (move == Move.TearPage) _bothFists ??= HumanMeshBuilder.FilmSkin(_look with { Grip = GripId.Wand }, _role, _white);
    }

    // ---- the bodies ----

    private bool Part7(Move move, float s, float time, Span<Vector3> j, ref Extra extra)
    {
        var b = Body.Stand();
        float breath = Mathf.Sin(time * 2.1f);
        switch (move)
        {
            case Move.Knead:
            {
                float k = 0.5f - 0.5f * Mathf.Cos(Mathf.Tau * s / 0.9f);
                b.Hip = new(0f, 0.93f - 0.015f * k, -0.05f + 0.035f * k);
                b.Lean = 0.17f + 0.15f * k; b.Hunch = 0.06f; b.Nod = 0.36f;
                b.FootL = new(0.12f, Ankle, 0.04f); b.FootR = new(0.14f, Ankle, -0.20f);
                extra = new Extra(Lift: 0f);
                break;
            }
            case Move.HoldLoaf:
                b.Hip.Y += 0.003f * breath; b.Lean = -0.04f; b.Nod = 0.04f;
                b.FootL.Z = 0.05f;
                break;
            case Move.OfferLoaf:
            {
                float go = Smooth(0f, 0.45f, s);
                b.Hip = new(0f, 0.945f, -0.03f * go);
                b.Lean = -0.04f + 0.18f * go; b.Nod = 0.04f + 0.04f * go;
                b.FootR = new(0.11f, Ankle, 0.16f * go); b.FootL = new(0.13f, Ankle, -0.10f * go);
                break;
            }
            case Move.BiteLoaf:
            {
                float up = Lifted(s), snap = Snap(s), chew = Smooth(1.0f, 1.2f, s);
                b.Hip.Y += 0.002f * breath;
                b.Lean = 0.02f + 0.04f * snap; b.Hunch = 0.04f * up;
                b.Nod = 0.02f * up + 0.20f * snap + 0.05f * chew * Mathf.Sin(s * 15f);
                b.Tilt = 0.035f * chew * Mathf.Sin(s * 7.5f);
                break;
            }
            case Move.TearPage:
            {
                float pull = Smooth(0.14f, 0.3f, s), down = Smooth(0.35f, 0.7f, s);
                b.Hip = new(0f, 0.94f, -0.02f * pull);
                b.Lean = 0.08f - 0.14f * pull; b.Nod = 0.22f * (1f - pull) - 0.08f * pull;
                b.FootR = new(0.10f + 0.07f * pull, Ankle, 0.04f); b.FootL = new(0.11f + 0.07f * pull, Ankle, -0.04f);
                extra = new Extra(Lift: 0.10f * down);
                break;
            }
            case Move.Embrace:
            {
                float e = Smooth(0f, 0.5f, s), squeeze = Smooth(0.6f, 1.4f, s);
                b.Hip = new(0f, 0.94f + 0.003f * breath, 0.01f * e);
                b.Lean = 0.10f * e + 0.02f * squeeze; b.Roll = 0.05f * e; b.Nod = 0.34f * e; b.Tilt = 0.40f * e;
                b.FootR = new(0.12f, Ankle, -0.04f); b.FootL = new(0.11f, Ankle, 0.04f);
                extra = new Extra(Gaze: -0.25f * e);
                break;
            }
            case Move.Writhe:
            {
                float hit = Smooth(0f, 0.25f, s), sway = Mathf.Sin(time * 7.3f) * hit, shake = Mathf.Sin(time * 31f) * hit;
                b.Hip = new(0.06f * sway + 0.006f * shake, 0.95f - 0.07f * hit, -0.07f * hit + 0.06f * Mathf.Sin(time * 4.1f) * hit);
                b.Lean = -0.26f * hit + 0.08f * Mathf.Sin(time * 5.2f) * hit; b.Roll = 0.10f * sway + 0.012f * shake;
                b.Twist = 0.22f * Mathf.Sin(time * 3.7f) * hit; b.Nod = -0.34f * hit + 0.02f * shake; b.Tilt = 0.14f * Mathf.Sin(time * 8.6f) * hit;
                b.FootR = new(0.17f, Ankle + 0.09f * Mathf.Max(0f, sway), 0.12f + 0.08f * sway);
                b.FootL = new(0.19f, Ankle + 0.09f * Mathf.Max(0f, -sway), -0.20f - 0.06f * sway);
                b.KneeR = new(0.35f, 0f, 1f); b.KneeL = new(0.35f, 0f, 1f);
                extra = new Extra(Lift: 0.15f * hit);
                break;
            }
            default:
                return false;
        }
        Solve(b, j);
        return true;
    }

    private static float Lifted(float s) => Smooth(0.05f, 0.5f, s) * (1f - Smooth(0.75f, 1.1f, s));

    private static float Snap(float s) => Smooth(0.5f, 0.65f, s) * (1f - Smooth(0.72f, 0.9f, s));

    // ---- the hands, after the proportions ----

    private bool Hands7(Move move, float s, float time, Span<Vector3> j, ref Extra extra)
    {
        const int R = 6, L = 9;
        var chest = Own(j[3]);
        var neck = Own(j[2]);
        var rest = new Vector3(0.23f, 0.87f, 0.04f);
        // both arms: 'at' the right hand's middle, 'aim' its fingers, 'palm' where it faces (both mirrored for the left)
        void Both(Span<Vector3> joints, Vector3 at, Vector3 hint, Vector3 aim, Vector3 palm, ref Extra e)
        {
            Put(joints, R, at, hint, aim);
            Put(joints, L, at with { X = -at.X }, hint with { X = -hint.X }, aim with { X = -aim.X });
            e = e with { AimR = aim, AimL = aim with { X = -aim.X }, PalmPhone = Palm(palm.X, palm.Y, palm.Z), PalmSword = Palm(-palm.X, palm.Y, palm.Z) };
        }
        switch (move)
        {
            case Move.Knead:
            {
                float k = 0.5f - 0.5f * Mathf.Cos(Mathf.Tau * s / 0.9f);
                var at = new Vector3(0.062f, KneadDough.Y + DoughSurface + 0.022f - 0.022f * k, KneadDough.Z - 0.075f + 0.095f * k) / _scale;
                Both(j, at, new(1f, 0.1f, -0.5f), new(-0.2f, -0.12f - 0.22f * (1f - k), 1f), new(0f, -1f, 0f), ref extra);
                return true;
            }
            case Move.HoldLoaf:
            case Move.OfferLoaf:
            {
                float go = move == Move.OfferLoaf ? Smooth(0f, 0.45f, s) : 0f;
                var at = Carried(chest).Lerp(new Vector3(0f, chest.Y - 0.10f, chest.Z + 0.48f), go);
                at.X = UnderHalf / _scale;
                Both(j, at, new(1f, -1.2f, -0.3f), new(-0.45f, 0.05f, 0.9f), new(0f, 1f, 0f), ref extra);
                return true;
            }
            case Move.BiteLoaf:
            {
                float up = Lifted(s), snap = Snap(s);
                // the mouth, from the head as posed
                var head = (Own(j[0]) - Own(j[1])).Normalized();
                var ahead = new Vector3(0f, -head.Z, head.Y);
                var mouth = Own(j[1]) + head * 0.045f + ahead * 0.115f;
                var low = new Vector3(0f, chest.Y - 0.16f, chest.Z + 0.17f + Loaf.HalfDepth / _scale);
                var high = mouth + new Vector3(0f, -0.125f, Loaf.HalfDepth - 0.022f - 0.030f * snap) / _scale;
                var loaf = low.Lerp(high, up);
                var at = loaf + new Vector3(SideHalf, SideUp, 0f) / _scale;
                Both(j, at, new(1f, -0.9f, -0.2f), new(-0.12f, -0.1f, 1f), new(-1f, 0.1f, 0f), ref extra);
                return true;
            }
            case Move.TearPage:
            {
                float pull = Smooth(0.14f, 0.3f, s), down = Smooth(0.35f, 0.7f, s);
                var at = new Vector3(0.045f / _scale, chest.Y - 0.05f, chest.Z + 0.36f)
                    .Lerp(new(0.40f, chest.Y + 0.03f, chest.Z + 0.26f), pull).Lerp(new(0.38f, 0.93f, chest.Z + 0.12f), down);
                var aim = new Vector3(-0.35f, 0.15f, 1f).Lerp(new(0.3f, 0.1f, 1f), pull).Lerp(new(0.25f, -0.8f, 0.5f), down);
                Both(j, at, new(1f, -0.9f, -0.3f), aim, new(-1f, 0f, 0f), ref extra);
                return true;
            }
            case Move.Embrace:
            {
                float open = Smooth(0f, 0.22f, s), close = Smooth(0.2f, 0.5f, s), squeeze = Smooth(0.6f, 1.4f, s);
                foreach (var (arm, x, y) in (ReadOnlySpan<(int, float, float)>)[(R, 1f, 1.17f), (L, -1f, 1.25f)])
                {
                    var from = new Vector3(x * rest.X, rest.Y, rest.Z);
                    var wide = new Vector3(x * 0.50f, 1.24f, 0.20f);
                    var round = new Vector3(x * 0.075f, y, 0.39f - 0.012f * squeeze);
                    var aim = new Vector3(-x * 1f, 0.05f, 0.25f);
                    Put(j, arm, from.Lerp(wide, open).Lerp(round, close), new(x * 1f, -0.15f, 0f), close > 0f ? aim : default);
                    extra = arm == R
                        ? extra with { AimR = aim * close, PalmPhone = Palm(-x * 0.2f, 0f, -1f) }
                        : extra with { AimL = aim * close, PalmSword = Palm(-x * 0.2f, 0f, -1f) };
                }
                return true;
            }
            case Move.Writhe:
            {
                float to = Smooth(0f, 0.25f, s), claw = Mathf.Sin(time * 19f) * 0.012f;
                var at = rest.Lerp(new(0.062f, neck.Y - 0.035f + claw, neck.Z + 0.085f), to);
                var aim = new Vector3(-0.8f, 0.55f, -0.2f);
                Both(j, at, new(1f, -0.7f, 0.4f), aim, new(0f, 0f, -1f), ref extra);
                extra = extra with { AimR = aim * to, AimL = extra.AimL * to };
                return true;
            }
            default:
                return false;
        }
    }

    // one description of how the loaf sits in the hands, metres: what the arms are solved to and what the loaf is placed by
    private const float UnderHalf = 0.085f, UnderDrop = 0.020f;    // palms up under it: their middles aside, and under its underside
    private const float SideHalf = 0.172f, SideUp = 0.052f;        // palms against its sides: aside, and over its underside
    private const float DoughSurface = 0.088f;                     // the dough's top where the palms press it

    // the carried loaf, its near edge clear of the belly (the figure's own terms, rig units)
    private Vector3 Carried(Vector3 chest) => new(0f, chest.Y - 0.21f, chest.Z + 0.17f + Loaf.HalfDepth / _scale);

    private void ShowPart7(double t, ReadOnlySpan<Vector3> j)
    {
        var (i, at) = Effective(t);
        var beat = _beats[i];
        if (_loaf != null)
        {
            _loaf.Visible = HoldsLoaf(beat.Move);
            if (_loaf.Visible)
            {
                double bitten = double.PositiveInfinity;
                foreach (var b in _beats)
                    if (b.Move == Move.BiteLoaf) { bitten = b.T + BiteTime; break; }
                _loaf.SetBitten(t >= bitten);
                var middle = (HandMiddle(j, false) + HandMiddle(j, true)) * 0.5f;
                middle += Vector3.Up * ((beat.Move == Move.BiteLoaf ? -SideUp : UnderDrop) / _scale);
                // its -Z edge (the bitten one) to the holder's face
                _loaf.Position = middle;
                _loaf.Rotation = new Vector3(0f, Mathf.Pi, 0f);
                _loafAt = Transform * (_body.Transform * middle);
            }
        }
        if (_beard != null) _beard.Transform = _figure.BoneMove(HumanMeshBuilder.BoneHead);
        if (_burnsAt != null && !_collector) ShowBurn(t);
    }

    // the middle of a posed hand in the figure's mesh space (-Z ahead)
    private Vector3 HandMiddle(ReadOnlySpan<Vector3> j, bool left)
    {
        int w = left ? 11 : 8;
        var aim = left ? _aimL : _aimR;
        var along = aim != Vector3.Zero ? Flip(aim).Normalized() : (Flip(j[w]) - Flip(j[w - 1])).Normalized();
        return Flip(j[w]) + along * 0.07f;
    }

    private void ShowBurn(double t)
    {
        float burn = Mathf.Clamp((float)(t - _burnsAt!.Value) / BurnAwaySeconds, 0f, 1f);
        _body.Visible = burn < 1f;
        var world = IsInsideTree() ? GlobalTransform : Transform;
        var feet = world * _body.Position;
        var material = burn > 0f ? _burnMat! : FigureFilmMaterial();
        foreach (var node in (ReadOnlySpan<GeometryInstance3D?>)[_figure, _apron, _cap, _beard, _hat as GeometryInstance3D, _horns])
            if (node != null && node.MaterialOverride != material) node.MaterialOverride = material;
        _loaf?.Paint(material);
        if (burn > 0f)
        {
            _burnMat!.SetShaderParameter("burn", burn);
            _burnMat.SetShaderParameter("burn_floor", feet.Y);
            _burnMat.SetShaderParameter("burn_height", 1.95f * _scale);
            // what has its own plain material goes when the burn passes the hands
            if (burn > 0.55f)
                foreach (var node in (ReadOnlySpan<Node3D?>)[_sword, _phone, _book, _notebook, _pencil, _shieldNode])
                    if (node != null) node.Visible = false;
        }
        _sparks!.Position = _body.Position + Vector3.Up * (1.05f * _scale);
        _sparks.Show(t);
    }

    // ---- the old baker's beard: grey tufts on the head bone, in the standing figure's mesh space (-Z ahead) ----

    private static ArrayMesh? _beardMesh;

    private static ArrayMesh Beard()
    {
        var m = new FilmMesh();
        var grey = new Color("b9b6b0");
        var light = new Color("d4d2cc");
        foreach (float side in new[] { -1f, 1f })
        {
            // the moustache under the nose
            m.Ball(new(side * 0.022f, 1.583f, -0.118f), new(0.026f, 0.008f, 0.012f), light, turn: new Basis(Vector3.Back, -side * 0.35f));
            // along the jaw from the ear to the chin, overlapping into one band
            for (int i = 0; i <= 8; i++)
            {
                float u = i / 8f;
                var at = new Vector3(side * 0.090f * Mathf.Cos(u * Mathf.Pi * 0.5f), Mathf.Lerp(1.600f, 1.522f, Mathf.Sin(u * Mathf.Pi * 0.5f)), -0.020f - 0.078f * Mathf.Sin(u * Mathf.Pi * 0.5f));
                float r = Mathf.Lerp(0.013f, 0.030f, u);
                m.Ball(at, new(r * 0.85f, r, r), grey, 8, 5);
            }
        }
        m.Ball(new(0f, 1.508f, -0.086f), new(0.046f, 0.036f, 0.036f), grey, 12, 7);
        return m.Build();
    }

    private void BuildBeard() => _body.AddChild(_beard = new MeshInstance3D { Mesh = _beardMesh ??= Beard(), MaterialOverride = FigureFilmMaterial() });

    // ---- the model viewer ----

    [Showcase("Seven Gates props")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseLoaves()
    {
        yield return ("Loaf", () => new Loaf());
        yield return ("Loaf bitten", () =>
        {
            var loaf = new Loaf { BittenAt = 0 };
            loaf.Show(1);
            return loaf;
        });
        yield return ("Loaf dough", Loaf.RawDough);
    }

    [Showcase("Seven Gates moves")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcasePart7()
    {
        Node3D Table(double t)
        {
            var all = new Node3D();
            var f = new FilmFigure("Mother") { Beats = [new Beat(0, Vector2.Zero, 0f, Move.Knead, FaceExpression.Happy, 0f)] };
            f.Show(t);
            all.AddChild(f);
            var table = new FilmMesh();
            var wood = new Color("8a5a30");
            table.Block(-0.55f, 0.55f, 0.86f, 0.92f, -0.85f, -0.15f, wood);
            foreach (float x in new[] { -0.5f, 0.5f })
                foreach (float z in new[] { -0.8f, -0.2f }) table.Block(x - 0.03f, x + 0.03f, 0f, 0.86f, z - 0.03f, z + 0.03f, wood.Darkened(0.2f));
            all.AddChild(table.Node());
            var dough = Loaf.RawDough();
            dough.Position = new Vector3(KneadDough.X, KneadDough.Y, -KneadDough.Z);
            all.AddChild(dough);
            return all;
        }
        Node3D Burning(double t)
        {
            var f = new FilmFigure("CreditorHat") { BurnsAt = 1.0, Beats = [new Beat(0, Vector2.Zero, 0f, Move.Writhe, FaceExpression.Furious, 0f)] };
            f.Show(t);
            f.RotationDegrees = new Vector3(0f, -20f, 0f);
            return f;
        }
        yield return ("Knead", () => Table(0.2));
        yield return ("Strip Knead", () => Strip(1.5f, new[] { 0.0, 0.22, 0.45, 0.68 }.Select(t =>
        {
            var n = Table(t);
            n.RotationDegrees = new Vector3(0f, -90f, 0f);
            return n;
        })));
        foreach (var who in new[] { "Kai", "CreditorHat" })
        {
            yield return ($"HoldLoaf {who}", () => Pose(who, Move.HoldLoaf, 1.0, 25f, FaceExpression.Happy));
            yield return ($"Strip OfferLoaf {who}", () => Strip(1.2f, new[] { 0.0, 0.2, 0.45, 1.0 }.Select(t => Pose(who, Move.OfferLoaf, t, 75f, FaceExpression.Calm))));
            yield return ($"Strip BiteLoaf {who}", () => Strip(1.2f, new[] { 0.0, 0.3, 0.5, 0.65, 0.9, 1.4 }.Select(t => Pose(who, Move.BiteLoaf, t, 30f, FaceExpression.Happy))));
            yield return ($"BiteLoaf at {who}", () => Pose(who, Move.BiteLoaf, 0.65, 0f));
            yield return ($"BiteLoaf after {who}", () => Pose(who, Move.BiteLoaf, 1.4, 0f));
        }
        yield return ("Strip TearPage", () => Strip(1.4f, new[] { 0.0, 0.2, 0.3, 0.5, 0.9 }.Select(t => Pose("Kai", Move.TearPage, t, 25f, FaceExpression.Determined))));
        yield return ("Embrace", () => Embracing(1.6, 80f));
        yield return ("Strip Embrace", () => Strip(1.3f, new[] { 0.0, 0.2, 0.35, 0.5, 1.4 }.Select(t => Embracing(t, 80f))));
        yield return ("Strip Writhe", () => Strip(1.3f, new[] { 0.1, 0.3, 0.55, 0.8, 1.05 }.Select(t => Pose("CreditorHat", Move.Writhe, t, 25f, FaceExpression.Pain))));
        yield return ("Burn 1.3", () => Burning(1.3));
        yield return ("Strip burning", () => Strip(1.4f, new[] { 1.3, 1.8, 2.3 }.Select(Burning)));
        yield return ("OldBaker", () => Pose("OldBaker", Move.Stand, 1.0, 25f, FaceExpression.Happy));
        yield return ("OldBaker kneads", () => Pose("OldBaker", Move.Knead, 0.45, 70f, FaceExpression.Happy));
    }

    // Kai returning his mother's hug, as part 2's shot stands them
    private static Node3D Embracing(double t, float yaw)
    {
        var pair = new Node3D { RotationDegrees = new Vector3(0f, -yaw, 0f) };
        var mother = new FilmFigure("Mother") { Beats = [new Beat(0, new Vector2(0f, -0.34f), 180f, Move.Hug, FaceExpression.Crying, 0f)] };
        var kai = new FilmFigure("Kai") { Beats = [new Beat(0, Vector2.Zero, 0f, Move.Embrace, FaceExpression.Crying, 0f)] };
        mother.Show(t + 1.0);
        kai.Show(t);
        pair.AddChild(mother);
        pair.AddChild(kai);
        return pair;
    }
}
