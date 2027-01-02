using System;
using Godot;
using UnitSport.Avatar;

namespace UnitSport.Trailer;

// Parts 3 to 6 (#3150). Each move's timing, in seconds from its beat ("s"):
//   KneelReach    down on both knees by itself (blend), right arm out over the edge, fully at 0.5, trembling on
//   KneelFrozen   both knees, hands on the ground, shaking; head down until 0.8, raised by 1.2
//   VoidWalk      one step every 0.5 s while the next beat stands elsewhere (0.5 to 1.3 m/s), arms a little out
//   RopePull      leaning back, both fists on a rope ahead (RopeAt), a heave every 1.2 s
//   Cling         hanging by both hands ClingHeight over its origin, swinging every 1.6 s
//   GrabScarf     draws back to 0.1, lunges, the right fist closes on the grab at 0.35, holds
//   GrabbedBack   jerked at 0.15, leaning back on one foot, holds with a sway
//   ShareOut      right hand offering at the chest by 0.35 (HandAt(false)); left keeps its half (HandAt(true))
//   TakeShare     right hand takes it at 0.5 (0.85 rig m in front of the giver), draws it back by 1.0
//   PushAway      right palm thrust out by 0.25, head turned away
//   ShieldHold    left forearm and shield up by 0.25
//   HitFall       struck at 0, staggers to 0.35, falls to 1.2 on its right side, up on the elbow by 1.6
//   WallHold      both palms out at the shoulders by 0.3, braced, trembling
//   HelpUp        bends and offers the right hand at 0.45, pulls until 1.3, keeps hold (the other HelpApart ahead, facing back)
//   HelpedUp      half lying, hand up into the helper's fist at 0.45, standing at 1.3, still held; both beats start together
//   PunchGround   right fist up 0 to 0.35, into the ground at 0.45 with a knee down, holds
//   RubArm        left forearm up by 0.4, the right hand strokes it, 1.6 strokes a second
//   Greet         hand to the brim at 0.3, hat lifted by 0.7, bow by 0.9, holds
//   Point         right arm straight ahead by 0.3
//   TakeHand      right fist closed round the smaller one's hand, who stands HandSpacing metres to the right; HandHeld is that one
//   HoldBook      an open exercise book in both hands at the chest, its pages to the front
//   ClawSlam      arm raised to 0.7, hand down on the ground ahead at 1.0, holds, shaking
public sealed partial class FilmFigure
{
    /// <summary>How far to the right of a <see cref="Move.TakeHand"/> figure the <see cref="Move.HandHeld"/> one stands (metres).</summary>
    public const float HandSpacing = 0.62f;

    // where the two hands meet, in the holder's own terms (metres)
    private static readonly Vector3 HeldAt = new(0.28f, 0.86f, 0.10f);
    private const float HelpApart = 0.74f;   // HelpUp to HelpedUp, metres
    // a fist's closed fingers ring this point of its hand (HandGrip.Sword.Centre): along it, and into the palm
    private const float FistAlong = 0.082f, FistIn = 0.0285f;
    private const float PalmAlong = 0.042f;   // the middle of an open palm from its wrist

    private Vector3 _aimR, _aimL;             // the drawn hands' bend, author space
    private FigureSkin? _oneRight;
    private Node3D? _shieldNode, _book, _hat;
    private MeshInstance3D? _cracks, _horns;
    private bool _hasShield;
    private double _crackAt = double.MaxValue;

    /// <summary>A riot shield on the left forearm, in every move.</summary>
    public bool Shield
    {
        get => _hasShield;
        init
        {
            _hasShield = value;
            if (value) _body.AddChild(_shieldNode = ShieldNode(out _cracks));
        }
    }

    /// <summary>The shot's time from which the shield is cracked.</summary>
    public double ShieldCrackAt
    {
        get => _crackAt;
        set => _crackAt = value;
    }

    public bool ShieldCracked
    {
        get => _crackAt == double.MinValue;
        set => _crackAt = value ? double.MinValue : double.MaxValue;
    }

    /// <summary><see cref="Move.Cling"/>: how high over the figure's origin its hands hold (metres).</summary>
    public float ClingHeight => (_collector ? 2.16f : 1.98f * _legs) * _scale;

    /// <summary><see cref="Move.RopePull"/>: the front and the rear fist, after <see cref="Show"/>; the rope runs through both.</summary>
    public (Vector3 Front, Vector3 Rear) RopeAt() => (HandAt(true), HandAt(false));

    private void PreparePart3(Move move)
    {
        if (move == Move.TakeHand) _fist ??= HumanMeshBuilder.FilmSkin(_look with { Grip = GripId.Sword }, _role, _white);
        if (move is Move.GrabScarf or Move.HelpUp or Move.PunchGround or Move.TakeHand && _oneRight == null)
            _oneRight = HumanMeshBuilder.FilmOneFist(_open, _fist!, figureRight: true);
        if (move == Move.HoldBook && _book == null) _body.AddChild(_book = BookNode());
    }

    // the right hand closed, from when it has hold of something
    private FigureSkin? OneFist(Move move, float s) => move switch
    {
        Move.GrabScarf when s >= 0.33f => _oneRight,
        Move.HelpUp when s >= 0.45f => _oneRight,
        Move.PunchGround or Move.TakeHand => _oneRight,
        Move.TearPage => _bothFists,
        _ => null,
    };

    // ---- the bodies ----

    private bool Part3(Move move, float s, float time, float phase, float speed, Span<Vector3> j)
    {
        var b = Body.Stand();
        float breath = Mathf.Sin(time * 2.1f), shiver = Mathf.Sin(time * 33f);
        switch (move)
        {
            case Move.KneelReach:
            {
                float out_ = Smooth(0f, 0.5f, s);
                BothKnees(ref b);
                b.Hip.Y = 0.43f - 0.05f * out_; b.Hip.X = 0.004f * shiver;
                b.Lean = 0.55f + 0.72f * out_; b.Twist = 0.30f * out_; b.Roll = 0.006f * shiver; b.Nod = 0.1f;
                break;
            }
            case Move.KneelFrozen:
                BothKnees(ref b);
                b.Hip.X = 0.006f * shiver; b.Hip.Y = 0.41f + 0.003f * Mathf.Sin(time * 27f);
                b.Lean = 1.12f; b.Hunch = 0.16f;
                b.Nod = Mathf.Lerp(0.75f, -0.35f, Smooth(0.8f, 1.2f, s));
                break;
            case Move.VoidWalk:
            {
                float v = speed < 0.05f ? 0f : Mathf.Min(speed, 1.3f);
                const float duty = 0.56f;   // of a 1 s cycle: a foot is planted while the other swings
                float reach = v * duty * 0.5f;
                b.Hip = new(0f, Mathf.Min(0.95f, 0.115f + Mathf.Sqrt(Mathf.Max(0.3f, 0.845f * 0.845f - reach * reach))), 0f);
                b.Nod = -0.04f;
                for (int side = 0; side < 2; side++)
                {
                    float u = Mathf.PosMod(phase + side * 0.5f, 1f), z = 0f, y = Ankle;
                    if (v > 0f)
                    {
                        if (u < duty) z = reach - v * u;
                        else
                        {
                            float w = (u - duty) / (1f - duty);
                            // leaves and lands at the ground's own pace
                            float m = -v * (1f - duty), w2 = w * w, w3 = w2 * w;
                            z = (2f * w3 - 3f * w2 + 1f) * -reach + (w3 - 2f * w2 + w) * m + (-2f * w3 + 3f * w2) * reach + (w3 - w2) * m;
                            y += 0.09f * Mathf.Sin(Mathf.Pi * w);
                        }
                    }
                    if (side == 0) b.FootR = new(0.08f, y, z);
                    else b.FootL = new(0.08f, y, z);
                }
                b.HandR = new(0.24f, -0.44f, 0.02f); b.HandL = new(0.24f, -0.44f, 0.02f);
                b.ElbowR = new(1f, 0f, -0.5f); b.ElbowL = new(1f, 0f, -0.5f);
                break;
            }
            case Move.RopePull:
            {
                float heave = Smooth(0.2f, 0.7f, Mathf.PosMod(s, 1.2f)) - Smooth(0.85f, 1.2f, Mathf.PosMod(s, 1.2f));
                float strain = 0.004f * shiver;
                b.Hip = new(strain, 0.78f - 0.03f * heave, -0.16f - 0.07f * heave);
                b.Lean = -0.36f - 0.14f * heave; b.Nod = 0.30f; b.Twist = -0.15f;
                b.FootL = new(0.14f, Ankle, 0.38f); b.FootR = new(0.20f, Ankle, -0.20f);
                b.KneeR = new(0.45f, 0f, 1f); b.KneeL = new(0.3f, 0f, 1f);
                break;
            }
            case Move.Cling:
                b.Lean = 0.04f; b.Nod = -0.20f;
                b.FootR = new(0.12f, 0.20f, 0.10f); b.FootL = new(0.10f, 0.13f, -0.03f);
                b.KneeR = new(0.15f, 0f, 1f); b.ToeR = 0.09f; b.ToeL = 0.11f;
                break;
            case Move.GrabScarf:
            {
                float back = Smooth(0f, 0.10f, s) * (1f - Smooth(0.12f, 0.3f, s)), lunge = Smooth(0.12f, 0.35f, s);
                b.Hip = new(0f, 0.95f - 0.09f * lunge, 0.22f * lunge - 0.05f * back);
                b.Lean = 0.26f * lunge - 0.06f * back; b.Twist = 0.35f * lunge - 0.2f * back; b.Nod = -0.05f;
                b.FootR = new(0.14f, Ankle, 0.55f * lunge); b.FootL = new(0.17f, Ankle, -0.12f * lunge);
                b.KneeR = new(0.25f, 0f, 1f);
                break;
            }
            case Move.GrabbedBack:
            {
                float jerk = Smooth(0f, 0.15f, s), sway = Mathf.Sin(time * 3.1f) * 0.012f * jerk;
                b.Hip = new(sway, 0.93f, -0.10f * jerk);
                b.Lean = -0.30f * jerk + 0.06f * jerk * Mathf.Sin(Mathf.Pi * Smooth(0.15f, 0.5f, s));
                b.Nod = 0.20f * jerk; b.Roll = sway * 2f;
                b.FootL = new(0.12f, Ankle, -0.12f * jerk);
                b.FootR = new(0.14f, Ankle + 0.24f * jerk, 0.34f * jerk); b.ToeR = -0.02f;
                break;
            }
            case Move.ShareOut:
                b.Hip.Y += 0.003f * breath; b.Lean = 0.05f; b.Nod = 0.06f;
                break;
            case Move.TakeShare:
                b.Hip.Y += 0.003f * breath; b.Lean = 0.05f + 0.06f * (Smooth(0.2f, 0.5f, s) - Smooth(0.6f, 1.0f, s)); b.Nod = 0.14f;
                break;
            case Move.PushAway:
            {
                float push = Smooth(0f, 0.25f, s);
                b.Hip = new(0f, 0.93f, -0.07f * push);
                b.Lean = -0.11f * push; b.Twist = -0.22f * push; b.Nod = 0.10f * push;
                b.FootR = new(0.14f, Ankle, 0.14f); b.FootL = new(0.16f, Ankle, -0.22f * push);
                break;
            }
            case Move.ShieldHold:
                b.Hip = new(0f, 0.89f, 0f); b.Lean = 0.15f; b.Twist = 0.20f; b.Nod = -0.04f;
                b.FootL = new(0.17f, Ankle, 0.26f); b.FootR = new(0.19f, Ankle, -0.22f);
                b.KneeR = new(0.35f, 0f, 1f); b.KneeL = new(0.35f, 0f, 1f);
                b.HandR = new(0.14f, -0.42f, 0.06f);
                break;
            case Move.HitFall:
                Falling(s, j);
                return true;
            case Move.HelpedUp:
                Rising(s, j);
                return true;
            case Move.WallHold:
            {
                float brace = Smooth(0f, 0.3f, s), strain = 0.005f * shiver * brace;
                b.Hip = new(strain, 0.95f - 0.15f * brace, -0.05f * brace);
                b.Lean = 0.27f * brace; b.Hunch = 0.06f; b.Nod = -0.05f;
                b.FootL = new(0.21f, Ankle, 0.34f * brace); b.FootR = new(0.23f, Ankle, -0.40f * brace);
                b.KneeR = new(0.4f, 0f, 1f); b.KneeL = new(0.4f, 0f, 1f);
                break;
            }
            case Move.HelpUp:
            {
                float bend = Smooth(0f, 0.45f, s), pull = Smooth(0.5f, 1.3f, s), down = bend * (1f - pull);
                b.Hip = new(0f, 0.95f - 0.20f * down, -0.06f * down - 0.04f * pull);
                b.Lean = 0.55f * down - 0.08f * pull; b.Nod = 0.20f * down;
                b.FootR = new(0.13f, Ankle, 0.24f); b.FootL = new(0.17f, Ankle, -0.18f);
                b.KneeR = new(0.25f, 0f, 1f); b.KneeL = new(0.3f, 0f, 1f);
                b.HandL = new(0.12f, -0.47f, -0.05f);
                break;
            }
            case Move.PunchGround:
            {
                float up = Smooth(0f, 0.33f, s) * (1f - Smooth(0.35f, 0.45f, s)), hit = Smooth(0.35f, 0.45f, s);
                float ring = 0.02f * Mathf.Sin(Mathf.Pi * Mathf.Clamp((s - 0.45f) / 0.2f, 0f, 1f));
                b.Hip = new(0f, 0.95f + 0.16f * up - 0.53f * hit - ring, 0.02f * hit);
                b.Lean = -0.10f * up + 1.05f * hit; b.Twist = 0.45f * up - 0.20f * hit; b.Nod = 0.20f * hit - 0.15f * up;
                // left foot planted ahead, the right knee on the ground behind
                b.FootR = new Vector3(0.13f, Ankle + 0.22f * up, -0.08f * up).Lerp(new(0.14f, 0.16f, -0.38f), hit);
                b.FootL = new Vector3(0.13f, Ankle + 0.10f * up, 0.10f * up).Lerp(new(0.20f, Ankle, 0.30f), hit);
                b.KneeR = new Vector3(0.15f, 0f, 1f).Lerp(new(0.1f, -1f, 0.5f), hit); b.ToeR = 0.09f * Mathf.Max(hit, up);
                b.KneeL = new(0.35f, 0f, 1f);
                break;
            }
            case Move.RubArm:
                b.Hip.Y += 0.003f * breath; b.Lean = 0.07f; b.Hunch = 0.08f; b.Nod = 0.50f * Smooth(0f, 0.4f, s);
                break;
            case Move.Greet:
            {
                float bow = Smooth(0.45f, 0.9f, s);
                b.Lean = 0.24f * bow; b.Nod = 0.16f * bow;
                b.Hip.Z = -0.05f * bow;
                b.FootR = new(0.10f, Ankle, -0.12f); b.FootL = new(0.10f, Ankle, 0.08f);
                break;
            }
            case Move.Point:
            {
                float go = Smooth(0f, 0.3f, s);
                b.Lean = 0.06f * go; b.Twist = -0.12f * go; b.Nod = -0.04f;
                b.FootR = new(0.12f, Ankle, 0.18f * go); b.FootL = new(0.15f, Ankle, -0.12f * go);
                break;
            }
            case Move.TakeHand or Move.HandHeld:
                if (speed >= HumanMeshBuilder.StandingSpeed)
                {
                    HumanMeshBuilder.FilmGait(speed, Mathf.PosMod(phase, 1f), j);
                    return true;
                }
                b.Hip.Y += 0.003f * breath;
                break;
            case Move.HoldBook:
                b.Hip.Y += 0.003f * breath; b.Lean = -0.03f; b.Nod = 0.02f;
                b.FootL.Z = 0.05f;
                break;
            case Move.ClawSlam:
            {
                Stalking(ref b, _seed, 0f, time);
                Raised(ref b, Smooth(0f, 0.7f, s));
                float slam = Smooth(0.74f, 1.0f, s);
                slam *= slam;
                var low = b;
                low.Hip = new(0f, 0.55f, 0.02f);
                low.Lean = 1.05f; low.Twist = 0.15f; low.Nod = -0.45f; low.Hunch = 0.15f;
                low.FootR = new(0.24f, Ankle, 0.34f); low.FootL = new(0.30f, Ankle, -0.30f);
                low.KneeR = new(0.6f, 0f, 1f); low.KneeL = new(0.6f, 0f, 1f);
                low.HandL = new(0.30f, -0.34f, -0.10f);
                Span<Vector3> high = stackalloc Vector3[20];
                Solve(b, high);
                Solve(low, j);
                Mix(high, j, slam);
                return true;
            }
            default:
                return false;
        }
        Solve(b, j);
        return true;
    }

    // on both knees, the toes tucked under
    private static void BothKnees(ref Body b)
    {
        b.Hip = new(0f, 0.43f, 0f);
        b.FootR = new(0.14f, 0.19f, -0.20f); b.FootL = new(0.14f, 0.19f, -0.20f);
        b.KneeR = new(0.15f, -0.5f, 1f); b.KneeL = new(0.15f, -0.5f, 1f);
        b.ToeR = 0.13f; b.ToeL = 0.13f;
    }

    // ---- lying, falling and getting up: whole joint sets ----

    // struck down: on its right side, up on that elbow by 'prop' (0 to 1); written x right, y up, z ahead
    private static void Lying(Span<Vector3> j, float prop)
    {
        var u = new Vector3(1f, Mathf.Lerp(0.12f, 0.55f, prop), 0f).Normalized();   // hip to neck
        var down = new Vector3(u.Y, -u.X, 0f);                                      // the body's right
        var hip = new Vector3(-0.20f, 0.17f, -0.30f);
        var waist = hip + u * 0.125f;
        var chest = waist + u * 0.255f;
        var neck = chest + u * 0.18f;
        var head = new Vector3(Mathf.Lerp(1f, 0.35f, prop), Mathf.Lerp(0.05f, 1f, prop), 0f).Normalized();
        (j[5], j[4], j[3], j[2]) = (hip, waist, chest, neck);
        j[1] = neck + head * 0.065f;
        j[0] = neck + head * 0.255f;
        var shoulderR = chest + u * 0.10f + down * 0.15f;
        shoulderR.Y = Mathf.Max(shoulderR.Y, 0.07f);
        var shoulderL = chest + u * 0.10f - down * 0.17f;
        var wristR = new Vector3(shoulderR.X + 0.04f, 0.05f, shoulderR.Z + Mathf.Lerp(0.40f, 0.26f, prop));
        j[6] = shoulderR; j[8] = wristR;
        j[7] = Limb.Solve(shoulderR, wristR, UpperArm, Forearm, new Vector3(0.6f, -1f, -0.3f));
        var wristL = new Vector3(chest.X - 0.05f, 0.14f, hip.Z + 0.34f);
        j[9] = shoulderL; j[11] = wristL;
        j[10] = Limb.Solve(shoulderL, wristL, UpperArm, Forearm, new Vector3(-0.3f, 1f, 0f));
        foreach (var (at, side, ankle) in (ReadOnlySpan<(int, float, Vector3)>)[
            (12, 1f, new Vector3(-0.94f, 0.09f, -0.34f)), (16, -1f, new Vector3(-0.84f, 0.15f, -0.14f))])
        {
            var top = hip + down * (side * 0.085f);
            var end = top + (ankle - top).LimitLength((Thigh + Shin) * 0.99f);
            j[at] = top; j[at + 2] = end;
            j[at + 1] = Limb.Solve(top, end, Thigh, Shin, new Vector3(0f, 0.1f, 1f));
            j[at + 3] = end + new Vector3(-0.11f, -0.02f, 0.08f);
        }
        for (int i = 0; i < 20; i++) j[i].X = -j[i].X;
    }

    private static void Falling(float s, Span<Vector3> j)
    {
        float hit = Smooth(0f, 0.14f, s), drop = Smooth(0.35f, 0.8f, s), lie = Smooth(0.72f, 1.2f, s), prop = Smooth(1.2f, 1.6f, s);
        var b = Body.Stand();
        b.Hip = new(0.02f * hit, 0.95f - 0.10f * hit, -0.20f * hit);
        b.Lean = -0.40f * hit; b.Nod = -0.45f * hit; b.Twist = -0.25f * hit;
        b.HandR = new(0.36f, -0.50f + 0.55f * hit, 0.20f * hit);
        b.HandL = new(0.34f, -0.50f + 0.40f * hit, 0.18f * hit);
        b.FootL = new(0.14f, Ankle, -0.34f * hit); b.FootR = new(0.14f, Ankle + 0.12f * hit * (1f - drop), 0.04f);
        Solve(b, j);
        if (drop <= 0f) return;
        // the legs give way: down on one side, the arm out to catch herself
        var sag = b;
        sag.Hip = new(-0.10f, 0.40f, -0.30f);
        sag.Lean = -0.10f; sag.Roll = 0.75f; sag.Twist = -0.10f; sag.Nod = 0.1f;
        sag.FootR = new(0.20f, Ankle, -0.05f); sag.FootL = new(0.06f, Ankle, -0.40f);
        sag.KneeR = new(0.4f, 0.2f, 1f); sag.KneeL = new(0f, 0.2f, 1f);
        sag.HandR = new(0.34f, -0.40f, 0.20f); sag.HandL = new(0.16f, -0.30f, 0.28f);
        Span<Vector3> to = stackalloc Vector3[20];
        Solve(sag, to);
        Blend(j, to, drop);
        if (lie <= 0f) return;
        Lying(to, prop);
        Blend(j, to, lie);
    }

    private static void Rising(float s, Span<Vector3> j)
    {
        // sat back on the floor, a hand behind; then over the feet, then up
        var sat = Body.Stand();
        sat.Hip = new(0f, 0.17f, 0.02f);
        sat.Lean = -0.28f; sat.Nod = -0.15f;
        sat.FootR = new(0.14f, Ankle, 0.50f); sat.FootL = new(0.20f, Ankle, 0.38f);
        sat.KneeR = new(0.2f, 1f, 0.2f); sat.KneeL = new(0.35f, 1f, 0.2f);
        sat.HandL = new(0.16f, -0.42f, -0.20f); sat.ElbowL = new(0.6f, 0f, -1f);
        var over = Body.Stand();
        over.Hip = new(0f, 0.55f, 0.06f);
        over.Lean = 0.30f; over.Nod = -0.2f;
        over.FootR = new(0.14f, Ankle, 0.34f); over.FootL = new(0.17f, Ankle, 0.10f);
        over.KneeR = new(0.25f, 0.2f, 1f); over.KneeL = new(0.3f, 0.2f, 1f);
        over.HandL = new(0.30f, -0.36f, -0.10f);
        var stand = Body.Stand();
        stand.FootR = new(0.11f, Ankle, 0.04f); stand.FootL = new(0.12f, Ankle, -0.04f);
        Solve(sat, j);
        float a = Smooth(0.5f, 0.9f, s), c = Smooth(0.85f, 1.3f, s);
        Span<Vector3> to = stackalloc Vector3[20];
        if (a > 0f) { Solve(over, to); Blend(j, to, a); }
        if (c > 0f) { Solve(stand, to); Blend(j, to, c); }
    }

    // j towards 'to' by e, the limbs kept whole
    private static void Blend(Span<Vector3> j, ReadOnlySpan<Vector3> to, float e)
    {
        Span<Vector3> end = stackalloc Vector3[20];
        to.CopyTo(end);
        Mix(j, end, e);
        end.CopyTo(j);
    }

    // ---- the hands, after the proportions (so a child's and a giant's reach where asked) ----

    // the middle of a hand put at 'at' (figure's own terms, rig units), the fingers along 'aim' (or along the forearm)
    private static void Put(Span<Vector3> j, int arm, Vector3 at, Vector3 hint, Vector3 aim = default)
    {
        var wrist = at;
        if (aim != Vector3.Zero) wrist = at - aim.Normalized() * 0.07f;
        else
        {
            var shoulder = new Vector3(-j[arm].X, j[arm].Y, j[arm].Z);
            wrist = at - (at - shoulder).Normalized() * 0.07f;
        }
        Reach(j, arm, wrist, hint);
    }

    private static Vector3 Own(Vector3 author) => new(-author.X, author.Y, author.Z);

    // a palm in the figure's own terms, as Extra takes it
    private static Vector3 Palm(float x, float y, float z) => new(x, y, -z);

    private void Hands(double t, Span<Vector3> j, ref Extra extra)
    {
        var (i, at) = Effective(t);
        var beat = _beats[i];
        var move = beat.Move;
        if (move < Move.KneelReach) return;
        float s = (float)Math.Max(0.0, at - beat.T), time = (float)at + _seed * 7f;
        Span<Vector3> was = stackalloc Vector3[20];
        j.CopyTo(was);
        const int R = 6, L = 9;
        var down = new Vector3(1f, -0.6f, -0.4f);      // the right elbow's way
        var downL = new Vector3(-1f, -0.6f, -0.4f);
        var chest = Own(j[3]);
        var neck = Own(j[2]);
        var head = Own(j[1].Lerp(j[0], 0.5f));
        float tremble = Mathf.Sin(time * 37f) * 0.008f;
        switch (move)
        {
            case Move.KneelReach:
            {
                float out_ = Smooth(0.05f, 0.5f, s);
                Put(j, R, new Vector3(0.20f, 0.45f, 0.45f).Lerp(new(0.10f + tremble, 0.10f + tremble, 0.98f), out_), down);
                Put(j, L, new(-0.30f, 0.05f, 0.42f), downL, new(0f, -0.25f, 1f));
                extra = extra with { AimL = new(0f, -0.25f, 1f), PalmSword = Palm(0f, -1f, 0f), Lift = 0.10f };
                break;
            }
            case Move.KneelFrozen:
                Put(j, R, new(0.21f + tremble * 0.6f, 0.035f, 0.55f), new(1f, 0.3f, -0.6f), new(-0.1f, -0.12f, 1f));
                Put(j, L, new(-0.21f - tremble * 0.6f, 0.035f, 0.55f), new(-1f, 0.3f, -0.6f), new(0.1f, -0.12f, 1f));
                extra = extra with
                {
                    AimR = new(-0.1f, -0.12f, 1f), AimL = new(0.1f, -0.12f, 1f), PalmPhone = Palm(0f, -1f, 0f), PalmSword = Palm(0f, -1f, 0f),
                };
                break;
            case Move.RopePull:
            {
                // a line from ahead into the hands: the front fist, then the rear one by the ribs
                float heave = Smooth(0.2f, 0.7f, Mathf.PosMod(s, 1.2f)) - Smooth(0.85f, 1.2f, Mathf.PosMod(s, 1.2f));
                var front = new Vector3(0f, chest.Y - 0.14f, chest.Z + 0.52f - 0.05f * heave);
                var rear = front + new Vector3(0.03f, -0.035f, -0.17f);
                Put(j, L, front, new(-1f, -0.7f, -0.2f));
                Put(j, R, rear, new(1f, -0.5f, -0.7f));
                extra = extra with { PalmPhone = Palm(-1f, 0.3f, 0f), PalmSword = Palm(1f, -0.3f, 0f) };
                break;
            }
            case Move.Cling:
            {
                float height = _collector ? 2.16f : 1.98f * _legs;
                Reach(j, R, new(0.17f, height - 0.07f, 0.03f), new(1f, -0.2f, 0.1f));
                Reach(j, L, new(-0.17f, height - 0.07f, 0.03f), new(-1f, -0.2f, 0.1f));
                // the whole of it swings about the hands
                var pivot = new Vector3(0f, (Own(j[8]).Y + Own(j[11]).Y) * 0.5f + 0.06f, 0.03f);
                var lift = new Vector3(0f, height - pivot.Y, 0f);
                var swing = new Basis(Vector3.Back, 0.22f * Mathf.Sin(Mathf.Tau * time / 1.6f))
                    * new Basis(Vector3.Right, 0.14f * Mathf.Sin(Mathf.Tau * time / 1.3f));
                for (int k = 0; k < 20; k++) j[k] = pivot + swing * (j[k] - pivot) + lift;
                extra = extra with { PalmPhone = Palm(0f, 0f, 1f), PalmSword = Palm(0f, 0f, 1f), Lift = 0.2f };
                break;
            }
            case Move.GrabScarf:
            {
                float lunge = Smooth(0.12f, 0.35f, s);
                var rest = new Vector3(0.24f, chest.Y - 0.16f, chest.Z + 0.05f);
                Put(j, R, rest.Lerp(new(0.02f, 1.34f, 0.80f), lunge), down);
                Put(j, L, new(-0.34f, 0.96f, -0.16f + 0.1f * lunge), downL);
                extra = extra with { PalmPhone = Palm(-1f, -0.2f, 0f) };
                break;
            }
            case Move.GrabbedBack:
            {
                float jerk = Smooth(0f, 0.18f, s), flail = Mathf.Sin(time * 9f) * 0.025f * jerk;
                var rest = new Vector3(0.24f, 0.87f, 0f);
                Put(j, R, rest.Lerp(new(0.46f, 1.22f + flail, chest.Z + 0.34f), jerk), down);
                Put(j, L, new Vector3(-rest.X, rest.Y, 0f).Lerp(new(-0.50f, 1.08f - flail, chest.Z + 0.24f), jerk), downL);
                extra = extra with { Lift = 0.18f * jerk };
                break;
            }
            case Move.ShareOut:
            {
                float give = Smooth(0f, 0.35f, s);
                var rest = new Vector3(0.23f, 0.87f, 0.04f);
                Put(j, R, rest.Lerp(new(0.04f, 1.18f, 0.43f), give), down, new(-0.25f, 0f, 1f));
                Put(j, L, new Vector3(-rest.X, rest.Y, 0.04f).Lerp(new(-0.12f, 1.16f, 0.24f), give), new(-1f, -0.8f, -0.2f), new(0.5f, 0.2f, 0.8f));
                extra = extra with
                {
                    AimR = new Vector3(-0.25f, 0f, 1f) * give, AimL = new Vector3(0.5f, 0.2f, 0.8f) * give,
                    PalmPhone = Palm(0f, 1f, 0f), PalmSword = Palm(0.4f, 1f, -0.3f),
                };
                break;
            }
            case Move.TakeShare:
            {
                float reach = Smooth(0.05f, 0.5f, s), back = Smooth(0.6f, 1.05f, s);
                var rest = new Vector3(0.23f, 0.87f, 0.04f);
                Put(j, R, rest.Lerp(new(-0.02f, 1.215f, 0.43f), reach).Lerp(new(0.09f, 1.20f, 0.25f), back), down, new(-0.3f, -0.1f, 1f));
                extra = extra with { AimR = new Vector3(-0.3f, -0.1f, 1f) * reach, PalmPhone = Palm(0f, -1f, 0f) };
                break;
            }
            case Move.PushAway:
            {
                float push = Smooth(0f, 0.25f, s);
                var aim = new Vector3(-0.1f, 0.85f, 0.45f);
                Put(j, R, new Vector3(0.20f, 1.08f, 0.16f).Lerp(new(0.06f, chest.Y + 0.10f, chest.Z + 0.56f), push), new(1f, -1f, -0.1f), aim);
                Put(j, L, new(-0.34f, 0.93f, -0.14f), downL);
                extra = extra with { AimR = aim, PalmPhone = Palm(0f, -0.35f, 1f), Gaze = -1.0f * push, Lift = -0.08f * push };
                break;
            }
            case Move.ShieldHold:
                ShieldArm(j, Smooth(0f, 0.25f, s), chest);
                extra = extra with { PalmSword = Palm(0f, 0f, -1f) };
                break;
            case Move.WallHold:
            {
                float push = Smooth(0f, 0.3f, s);
                var aim = new Vector3(0f, 0.9f, 0.4f);
                foreach (var (arm, x) in (ReadOnlySpan<(int, float)>)[(R, 1f), (L, -1f)])
                    Put(j, arm, new Vector3(x * 0.24f, 0.90f, 0.05f).Lerp(new(x * (0.20f + tremble * 0.3f), chest.Y + 0.12f + tremble, chest.Z + 0.64f), push),
                        new(x, -0.8f, -0.2f), aim);
                extra = extra with { AimR = aim * push, AimL = aim * push, PalmPhone = Palm(0f, -0.3f, 1f), PalmSword = Palm(0f, -0.3f, 1f) };
                break;
            }
            case Move.HelpUp:
            {
                float bend = Smooth(0f, 0.45f, s), pull = Smooth(0.5f, 1.3f, s);
                // down to her reaching up, then level as in a handshake, the palm inward
                var along = new Vector3(0f, -0.94f, 0.34f).Lerp(new(0f, -0.64f, 0.77f), pull).Normalized();
                var wrist = HelpHand(pull) / _scale - along * FistAlong - new Vector3(-FistIn, 0f, 0f);
                Reach(j, R, new Vector3(0.23f, 0.87f, 0.04f).Lerp(wrist, bend), down);
                extra = extra with { AimR = along * bend, PalmPhone = Palm(-1f, 0f, 0f) };
                break;
            }
            case Move.HelpedUp:
            {
                float up = Smooth(0.05f, 0.45f, s), pull = Smooth(0.5f, 1.3f, s);
                var held = HelpHand(pull);
                // her palm lies in the fist: fingers towards the helper, the same point seen from the other side
                var grip = new Vector3(-held.X, held.Y, HelpApart - held.Z) / _scale;
                var aim = new Vector3(0f, 0.5f, 0.87f).Lerp(new(0f, 0f, 1f), pull).Normalized();
                Reach(j, R, new Vector3(0.30f, 0.20f, 0.05f).Lerp(grip - aim * PalmAlong, up), down);
                extra = extra with { AimR = aim * up, PalmPhone = Palm(-1f, 0f, 0f), Lift = 0.15f * (1f - pull) };
                break;
            }
            case Move.PunchGround:
            {
                float up = Smooth(0f, 0.3f, s), hit = Smooth(0.35f, 0.45f, s);
                var rest = new Vector3(0.24f, 0.88f, 0f);
                var high = new Vector3(0.30f, neck.Y + 0.50f, neck.Z - 0.08f);
                Put(j, R, rest.Lerp(high, up).Lerp(new(0.16f, 0.07f, 0.46f), hit), new(1f, 0.2f, -0.3f));
                Put(j, L, new Vector3(-rest.X, 0.95f, 0f).Lerp(new(-0.36f, neck.Y - 0.10f, 0.30f), up).Lerp(new(-0.30f, 0.56f, 0.20f), hit), downL);
                extra = extra with { PalmPhone = Palm(-1f, 0f, 0f), Gaze = 0f };
                break;
            }
            case Move.RubArm:
            {
                float raise = Smooth(0f, 0.4f, s);
                var elbow = new Vector3(-0.24f, chest.Y - 0.14f, chest.Z + 0.12f);
                var wrist = new Vector3(0.02f, chest.Y - 0.06f, chest.Z + 0.39f);
                var stroke = elbow.Lerp(wrist, 0.60f + 0.28f * Mathf.Sin(Mathf.Tau * 1.6f * s));
                Reach(j, L, new Vector3(-0.23f, 0.93f, 0.03f).Lerp(wrist, raise), new(-1f, -1f, 0f));
                Put(j, R, new Vector3(0.23f, 0.87f, 0.03f).Lerp(stroke + new Vector3(0.02f, 0.052f, 0f), raise), new(1f, -0.3f, 0.1f), new(-1f, -0.35f, 0.3f));
                extra = extra with
                {
                    AimR = new Vector3(-1f, -0.35f, 0.3f) * raise, PalmPhone = Palm(0f, -1f, 0f), PalmSword = Palm(0f, 1f, 0f), Gaze = 0.25f * raise,
                };
                break;
            }
            case Move.Greet:
            {
                float to = Smooth(0f, 0.3f, s);
                var rest = new Vector3(0.23f, 0.87f, 0.03f);
                var grip = Grip(j);
                Reach(j, R, rest.Lerp(grip, to).Lerp(grip + new Vector3(0.20f, 0.10f, 0.14f), Smooth(0.3f, 0.7f, s)) - HatAim.Normalized() * (0.07f * to),
                    new(1f, -0.5f, 0.1f));
                Put(j, L, new(-0.06f, chest.Y - 0.22f, chest.Z - 0.20f), new(-1f, 0f, -0.6f));
                extra = extra with { AimR = HatAim * to, PalmPhone = Palm(-0.3f, -1f, 0f) };
                break;
            }
            case Move.Point:
            {
                float go = Smooth(0f, 0.3f, s);
                Put(j, R, new Vector3(0.23f, 0.87f, 0.03f).Lerp(new(0.16f, neck.Y + 0.02f, neck.Z + 0.75f), go), new(1f, -1f, 0f));
                extra = extra with { PalmPhone = Palm(-1f, -0.3f, 0f) };
                break;
            }
            case Move.TakeHand:
            {
                // the fist reaches out and down, its palm forward, round the other's hand
                var along = new Vector3(0.64f, -0.77f, 0f).Normalized();
                Reach(j, R, HeldAt / _scale - along * FistAlong - new Vector3(0f, 0f, FistIn), new(1f, 0f, -1f));
                extra = extra with { AimR = along, PalmPhone = Palm(0f, 0f, 1f), Gaze = -0.7f, Lift = -0.42f };
                break;
            }
            case Move.HandHeld:
            {
                // level into that fist, the palm against it: the one point between them, HandSpacing off
                var aim = new Vector3(-1f, 0f, 0f);
                Reach(j, L, (HeldAt - new Vector3(HandSpacing, 0f, 0f)) / _scale - aim * PalmAlong, new(-0.3f, -0.6f, -1f));
                extra = extra with { AimL = aim, PalmSword = Palm(0f, 0f, -1f), Gaze = 0.6f, Lift = 0.4f };
                break;
            }
            case Move.HoldBook:
            {
                float up = Smooth(0f, 0.4f, s);
                foreach (var (arm, x) in (ReadOnlySpan<(int, float)>)[(R, 1f), (L, -1f)])
                    Put(j, arm, new Vector3(x * 0.23f, 0.87f, 0.03f).Lerp(new(x * 0.150f, chest.Y - 0.05f, chest.Z + 0.30f), up),
                        new(x, -1f, -0.3f), new(-x * 0.25f, 0.55f, 0.8f));
                var aim = new Vector3(-0.25f, 0.55f, 0.8f);
                extra = extra with
                {
                    AimR = aim * up, AimL = new Vector3(-aim.X, aim.Y, aim.Z) * up, PalmPhone = Palm(-1f, 0f, 0.2f), PalmSword = Palm(1f, 0f, 0.2f),
                };
                break;
            }
            case Move.ClawSlam:
            {
                float raise = Smooth(0f, 0.7f, s), slam = Smooth(0.74f, 1.0f, s), shake = s > 1f ? 0.02f * Mathf.Sin(s * 47f) * Mathf.Exp(-(s - 1f) * 5f) : 0f;
                slam *= slam;
                var high = new Vector3(0.40f, neck.Y + 0.55f, neck.Z - 0.15f);
                var rest = new Vector3(0.30f, 0.80f, 0.2f);
                Reach(j, R, rest.Lerp(high, raise).Lerp(new(0.22f, 0.12f + shake, 0.95f), slam), new(1f, 0.1f, -0.2f));
                break;
            }
            default:
                if (!Hands7(move, s, time, j, ref extra)) return;
                break;
        }
        // come into it as the body does
        float blend = beat.Blend > 0f ? Mathf.Clamp(s / beat.Blend, 0f, 1f) : 1f;
        if (i == 0 || blend >= 1f) return;
        float e = blend * blend * (3f - 2f * blend);
        if (move == Move.Cling)   // the whole body hangs, not only the arms
            for (int k = 0; k < 20; k++)
                if (k is not (7 or 8 or 10 or 11)) j[k] = was[k].Lerp(j[k], e);
        foreach (int arm in (ReadOnlySpan<int>)[R, L])
        {
            float upper = j[arm].DistanceTo(j[arm + 1]), lower = j[arm + 1].DistanceTo(j[arm + 2]);
            j[arm + 1] = was[arm + 1].Lerp(j[arm + 1], e);
            j[arm + 2] = was[arm + 2].Lerp(j[arm + 2], e);
            var bend = j[arm + 1] - (j[arm] + j[arm + 2]) * 0.5f;
            j[arm + 1] = Limb.Solve(j[arm], j[arm + 2], upper, lower, bend);
        }
        extra = extra with { AimR = extra.AimR * e, AimL = extra.AimL * e, Roll = extra.Roll * e };
    }

    // where the hands are clasped, in the helper's own terms (metres)
    private static Vector3 HelpHand(float pull) => new Vector3(0.03f, 0.68f, 0.40f).Lerp(new(-0.02f, 1.08f, 0.36f), pull);

    private static void ShieldArm(Span<Vector3> j, float up, Vector3 chest)
    {
        var wrist = new Vector3(-0.23f, 0.93f, 0.03f).Lerp(new(0.02f, chest.Y - 0.02f, chest.Z + 0.34f), up);
        Reach(j, 9, wrist, new(-1f, -0.6f, 0.1f));
    }

    // ---- the top hat ----

    private static readonly Vector3 HatAim = new(-0.75f, 0.35f, -0.2f);

    // where the hand takes the brim, in the figure's own terms: its front right, over the head
    private Vector3 Grip(ReadOnlySpan<Vector3> j) => Own(j[1]) + new Vector3(0.14f, _hatGrip.Y - 1.575f, 0.07f);

    private Vector3 _hatGrip;   // the same point on the hat's mesh

    private void BuildHat(HumanMeshBuilder.GateHat hat)
    {
        var meshes = HumanMeshBuilder.GateGear(_look, hat);
        var node = new MeshInstance3D { Mesh = meshes[0], MaterialOverride = FigureFilmMaterial() };
        _body.AddChild(_hat = node);
        if (meshes.Length > 1) _body.AddChild(_horns = new MeshInstance3D { Mesh = meshes[1], MaterialOverride = FigureFilmMaterial() });
        if (hat != HumanMeshBuilder.GateHat.TopHat) return;
        var box = meshes[0].GetAabb();
        // mesh space: +X the figure's right, -Z ahead
        _hatGrip = new Vector3(0.14f, box.Position.Y + 0.012f, -0.07f);
    }

    private void ShowPart3(double t, ReadOnlySpan<Vector3> j)
    {
        var (i, at) = Effective(t);
        var beat = _beats[i];
        float s = (float)Math.Max(0.0, at - beat.T);
        var head = _figure.BoneMove(HumanMeshBuilder.BoneHead);
        if (_hat != null)
        {
            var on = head;
            if (beat.Move == Move.Greet && s > 0.3f)
            {
                // lifted: the point the hand holds goes where the hand goes, the hat tipping forward
                var wrist = Flip(j[8]);
                var hand = wrist + Flip(_aimR).Normalized() * 0.07f;
                float u = Smooth(0.3f, 0.45f, s);
                var tip = head.Basis * new Basis(Vector3.Right, -0.35f * Smooth(0.35f, 0.9f, s)) * head.Basis.Inverse();
                var lifted = new Transform3D(tip * head.Basis, hand - tip * head.Basis * _hatGrip);
                on = new Transform3D(lifted.Basis, (head.Origin + lifted.Basis * _hatGrip - head.Basis * _hatGrip).Lerp(lifted.Origin, u));
            }
            _hat.Transform = on;
            if (_horns != null) _horns.Transform = head;
        }
        if (_shieldNode != null)
        {
            _cracks!.Visible = t >= _crackAt;
            _shieldNode.Transform = ShieldAt(j, beat.Move, s);
        }
        if (_book != null)
        {
            _book.Visible = beat.Move == Move.HoldBook;
            if (_book.Visible)
            {
                var mid = (Flip(j[8]) + Flip(j[11])) * 0.5f;
                var chest = Flip(j[3]);
                // between the hands, leant back a little, its pages to the front
                _book.Transform = new Transform3D(new Basis(Vector3.Right, 0.18f), new Vector3(chest.X, mid.Y + 0.085f, mid.Z - 0.085f));
            }
        }
    }

    // ---- the riot shield ----

    private const float ShieldTall = 0.88f;

    // upright before the left forearm; dropped flat beside her when she falls
    private Transform3D ShieldAt(ReadOnlySpan<Vector3> j, Move move, float s)
    {
        var elbow = Flip(j[10]);
        var wrist = Flip(j[11]);
        var chest = ChestTransformLocal(j);
        var ahead = -chest.Z with { Y = 0f };
        ahead = ahead.LengthSquared() > 1e-4f ? ahead.Normalized() : Vector3.Forward;
        var centre = elbow.Lerp(wrist, 0.6f) + ahead * 0.085f;
        centre.Y = Mathf.Max(ShieldTall * 0.5f + 0.02f, centre.Y - 0.16f);
        var held = new Transform3D(Basis.LookingAt(ahead, Vector3.Up), centre);
        if (move != Move.HitFall) return held;
        float drop = Smooth(0.45f, 1.0f, s);
        if (drop <= 0f) return held;
        var flat = new Transform3D(new Basis(Vector3.Up, 0.5f) * new Basis(Vector3.Right, -Mathf.Pi * 0.5f), new Vector3(-0.25f, 0.06f, -0.55f));
        var q = held.Basis.GetRotationQuaternion().Slerp(flat.Basis.GetRotationQuaternion(), drop);
        return new Transform3D(new Basis(q), held.Origin.Lerp(flat.Origin, drop));
    }

    private static Basis ChestTransformLocal(ReadOnlySpan<Vector3> j)
    {
        var up = (Flip(j[2]) - Flip(j[4])).Normalized();
        var right = Flip(j[6]) - Flip(j[9]);
        right = (right - up * right.Dot(up)).Normalized();
        return new Basis(right, up, right.Cross(up));
    }

    private static MeshInstance3D Flat(Mesh mesh, Color colour, Vector3 at, float roll = 0f, bool clear = false) => new()
    {
        Mesh = mesh, Position = at, Rotation = new Vector3(0f, 0f, roll),
        MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = colour, Roughness = 0.35f,
            Transparency = clear ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        },
    };

    // front at -Z
    private static Node3D ShieldNode(out MeshInstance3D cracks)
    {
        var root = new Node3D();
        const float w = 0.52f, h = ShieldTall;
        var steel = new Color("cfd8de");
        root.AddChild(Flat(new BoxMesh { Size = new Vector3(w - 0.05f, h - 0.05f, 0.010f) }, new Color(0.72f, 0.86f, 0.95f, 0.30f), Vector3.Zero, clear: true));
        foreach (float side in new[] { -1f, 1f })
        {
            root.AddChild(Flat(new BoxMesh { Size = new Vector3(0.032f, h, 0.030f) }, steel, new Vector3(side * (w - 0.032f) * 0.5f, 0f, 0f)));
            root.AddChild(Flat(new BoxMesh { Size = new Vector3(w - 0.074f, 0.032f, 0.022f) }, steel, new Vector3(0f, side * (h - 0.032f) * 0.5f, 0f)));
        }
        root.AddChild(Flat(new BoxMesh { Size = new Vector3(w - 0.074f, 0.085f, 0.008f) }, new Color("31414e"), new Vector3(0f, 0.20f, -0.016f)));
        // the cracks, from where the blow lands
        cracks = new MeshInstance3D { Visible = false };
        var from = new Vector3(0.05f, -0.02f, -0.014f);
        for (int ray = 0; ray < 7; ray++)
        {
            float a = ray * 0.95f + 0.3f, z = from.Z - ray * 0.0004f;
            var p = new Vector3(from.X, from.Y, z);
            for (int k = 0; k < 3; k++)
            {
                float turn = a + ((k + ray) % 2 == 0 ? 0.35f : -0.3f), len = 0.085f - 0.012f * k;
                var q = p + new Vector3(Mathf.Cos(turn), Mathf.Sin(turn), 0f) * len;
                q.X = Mathf.Clamp(q.X, -w * 0.45f, w * 0.45f);
                q.Y = Mathf.Clamp(q.Y, -h * 0.46f, h * 0.46f);
                var d = q - p;
                cracks.AddChild(Flat(new BoxMesh { Size = new Vector3(d.Length() + 0.004f, 0.010f - 0.0025f * k, 0.002f) }, Colors.White,
                    (p + q) * 0.5f + Vector3.Back * (-0.0001f * k), Mathf.Atan2(d.Y, d.X)));
                p = q;
            }
        }
        root.AddChild(cracks);
        return root;
    }

    // an exercise book open at two written pages, facing -Z
    private static Node3D BookNode()
    {
        var book = new Node3D { Visible = false };
        var cover = new Color("b01822");
        var paper = new Color("f6efd9");
        var ink = new Color("27304a");
        var rule = new Color("8fc4de");
        const float w = 0.155f, h = 0.215f;
        foreach (float side in new[] { -1f, 1f })
        {
            var leaf = new Node3D { Position = new Vector3(side * w * 0.5f, 0f, -0.006f), Rotation = new Vector3(0f, side * 0.08f, 0f) };
            leaf.AddChild(Flat(new BoxMesh { Size = new Vector3(w + 0.006f, h + 0.012f, 0.006f) }, cover, Vector3.Zero));
            leaf.AddChild(Flat(new BoxMesh { Size = new Vector3(w - 0.006f, h - 0.004f, 0.004f) }, paper, new Vector3(0f, 0f, -0.008f)));
            for (int i = 0; i < 6; i++)
            {
                float y = 0.070f - 0.030f * i;
                leaf.AddChild(Flat(new BoxMesh { Size = new Vector3(w - 0.022f, 0.0014f, 0.001f) }, rule, new Vector3(0f, y - 0.010f, -0.0112f)));
                // words, as strokes of different lengths
                float x = -w * 0.38f;
                for (int k = 0; k < 4; k++)
                {
                    float len = 0.012f + 0.007f * ((i * 3 + k * 5 + (side > 0 ? 2 : 0)) % 4);
                    if (x + len > w * 0.40f) break;
                    leaf.AddChild(Flat(new BoxMesh { Size = new Vector3(len, 0.009f, 0.001f) }, ink, new Vector3(-(x + len * 0.5f), y, -0.0125f)));
                    x += len + 0.008f;
                }
            }
            leaf.AddChild(Flat(new BoxMesh { Size = new Vector3(0.002f, h - 0.012f, 0.001f) }, cover, new Vector3(w * 0.40f, 0f, -0.0138f)));
            book.AddChild(leaf);
        }
        return book;
    }
}
