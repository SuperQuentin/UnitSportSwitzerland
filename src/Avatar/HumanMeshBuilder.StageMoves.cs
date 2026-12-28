using Godot;
using UnitSport.Concert;

namespace UnitSport.Avatar;

/// <summary>
/// What a singer does on a stage (#2597, <see cref="StageMove"/>): walking moves that work the free hand (the rig's R, the
/// figure's left; the microphone is in the other) and standing ones that take the legs too. Timed from the move's own start:
/// the caller passes the beats since then as bar and bar phase.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary><see cref="DanceParams.Move"/> values from here on are a performer's moves, <see cref="StageMove"/> added to it.</summary>
    public const int StageMoves = 8000;

    /// <summary>The <see cref="DanceParams.Move"/> of a stage move other than <see cref="StageMove.Dance"/>.</summary>
    public static int StageMoveIndex(StageMove move) => StageMoves + (int)move;

    private static DanceMove StageResolve(StageMove move) => move switch
    {
        StageMove.StarJump => DanceMove.StarJump, StageMove.SpinJump => DanceMove.SpinJump, StageMove.KneeSlide => DanceMove.KneeSlide,
        StageMove.Pogo => DanceMove.Pogo, StageMove.Moonwalk => DanceMove.Moonwalk, StageMove.Dance => DanceMove.Bounce,
        _ => (DanceMove)((int)DanceMove.StageStrut + ((int)move - (int)StageMove.Strut)),
    };

    private static void EvalStage(DanceMove move, in Beat t, bool mv, ref DanceCh ch)
    {
        // the free hand is the move's, not the microphone's idle gesture
        ch.OwnHand = 1f;
        float beats = t.Bar * 4f + t.C, hit = DDip(t.B);
        Planted(ref ch, 0.11f, 0.15f);
        switch (move)
        {
            case DanceMove.StageStrut:
                ch.Phi = 0.04f * t.D; ch.Psi = 0.12f * t.D; ch.ThN = -0.08f; ch.ShL = 0.012f * t.D; ch.ShR = -0.012f * t.D; ch.Px = 0.04f * t.D;
                Aim(ref ch, 1f, 0.16f, -0.38f + 0.06f * hit, 0.08f + 0.16f * t.D, HLow(1f));
                break;
            case DanceMove.StageNod:
                ch.ThN = 0.20f * hit - 0.04f; ch.Py = -0.035f * hit; ch.Px = 0.03f * t.D; ch.ShL = ch.ShR = 0.015f * hit;
                Aim(ref ch, 1f, 0.14f, -0.42f, 0.10f + 0.05f * hit, HLow(1f));
                HeelUp(ref ch, 1f, 0.03f * (1f - hit));
                break;
            case DanceMove.StagePointOut:
                ch.Theta = 0.10f + 0.04f * hit; ch.Psi = -0.15f; ch.ThN = -0.06f;
                Aim(ref ch, 1f, 0.04f, 0.04f, 0.42f + 0.07f * hit, HLow(1f));
                break;
            case DanceMove.StageReachUp:
                ch.Theta = -0.07f; ch.ThN = -0.22f; ch.Px = 0.04f * DSin(beats / 8f); ch.ShR = 0.03f;
                Aim(ref ch, 1f, 0.10f + 0.04f * DSin(beats / 4f), 0.46f, 0.14f, HOut(1f));
                break;
            case DanceMove.StageArmSweep:
            {
                float a = DSin(beats / 8f), b = DCos(beats / 8f);
                ch.Psi = 0.25f * a; ch.Px = 0.04f * a;
                Aim(ref ch, 1f, 0.12f + 0.32f * a, -0.04f + 0.06f * b, 0.34f - 0.12f * a * a, HLow(1f));
                break;
            }
            case DanceMove.StageHandToHeart:
                ch.ThN = 0.10f; ch.PhH = 0.10f * DSin(beats / 8f); ch.Theta = 0.04f; ch.Px = 0.03f * DSin(beats / 8f);
                AimO(ref ch, 1f, -0.13f, -0.17f, 0.22f, new Vector3(1f, -0.6f, 0f));
                break;
            case DanceMove.StageOverheadWave:
                ch.Px = 0.06f * t.D; ch.Phi = 0.05f * t.D; ch.ThN = -0.10f;
                Aim(ref ch, 1f, 0.12f + 0.24f * t.D, 0.44f - 0.06f * Mathf.Abs(t.D), 0.06f, HOut(1f));
                break;
            case DanceMove.StageOverheadClap:
            {
                // leading their clap with the free hand, high on the backbeat; the other holds the microphone where it was
                float cl = DCl(t.C);
                ch.ThN = -0.14f; ch.Py = -0.03f * hit;
                Aim(ref ch, 1f, 0.26f - 0.16f * cl, 0.42f + 0.04f * cl, 0.12f, HOut(1f));
                break;
            }
            case DanceMove.StageMicToCrowd:
                // the microphone held out to them: their turn to sing
                ch.Theta = 0.20f; ch.ThN = -0.14f; ch.Py = -0.04f - 0.02f * hit;
                ch.MicOut = 1f; ch.MicTo = new Vector3(0.06f, -0.02f, 0.55f);
                Aim(ref ch, 1f, 0.34f, -0.06f + 0.08f * hit, 0.16f, HLow(1f));
                Foot(ref ch, -1f, -0.12f, AnkleHeight, 0.18f, 0.15f, 0f);
                Foot(ref ch, 1f, 0.12f, AnkleHeight, -0.12f, 0.25f, 0f);
                break;
            case DanceMove.StageConduct:
            {
                // a conductor's four: down, across, out, up
                int k = t.K;
                var from = ConductPoint((k + 3) % 4);
                var at = from.Lerp(ConductPoint(k), DSm(t.B * 1.6f));
                ch.Psi = 0.10f * DSin(beats / 4f); ch.ThN = 0.06f * hit;
                Aim(ref ch, 1f, at.X, at.Y, at.Z, HLow(1f));
                break;
            }
            case DanceMove.StageLookToBand:
            {
                // round to the band over a shoulder, a hand out to them; the other side the next time
                float side = (t.Bar & 2) == 0 ? 1f : -1f, turn = DSm(beats / 1.5f);
                ch.Psi = 0.75f * side * turn; ch.ThN = 0.10f * hit; ch.Py = -0.03f * hit;
                Aim(ref ch, 1f, 0.20f + 0.12f * turn, -0.20f + 0.05f * hit, 0.30f, HLow(1f));
                HeelUp(ref ch, -side, 0.03f * turn);
                break;
            }
            case DanceMove.StageStepTouch:
            {
                // step out, bring the other foot to it; and back the other way. Each foot lands on a beat
                int k = Mathf.PosMod((int)beats, 4);
                float e = DSm((t.B - 0.3f) / 0.7f), up = 0.07f * Mathf.Sin(Mathf.Pi * DRamp((t.B - 0.3f) / 0.7f));
                float right = k switch { 0 => Mathf.Lerp(-0.095f, -0.335f, e), 1 or 2 => -0.335f, _ => Mathf.Lerp(-0.335f, -0.095f, e) };
                float left = k switch { 0 => 0.095f, 1 => Mathf.Lerp(0.095f, -0.145f, e), 2 => Mathf.Lerp(-0.145f, 0.095f, e), _ => 0.095f };
                Foot(ref ch, -1f, right, AnkleHeight + (k is 0 or 3 ? up : 0f), 0f, 0.12f, k is 0 or 3 ? up * 5f : 0f);
                Foot(ref ch, 1f, left, AnkleHeight + (k is 1 or 2 ? up : 0f), 0f, 0.12f, k is 1 or 2 ? up * 5f : 0f);
                ch.Px = (right + left) * 0.5f; ch.Py = -0.03f - 0.02f * hit; ch.Phi = 0.02f * t.D;
                FreeArm(ref ch, 1f, beats, StepTouchHand);
                break;
            }
            case DanceMove.StageGrapevine:
            {
                // side, behind, side, touch, and home again: a step on every beat
                int k = Mathf.PosMod((int)beats, 8);
                float e = DSm((t.B - 0.25f) / 0.75f), up = 0.08f * Mathf.Sin(Mathf.Pi * DRamp((t.B - 0.25f) / 0.75f));
                var (right, left) = Vine(k);
                var (rightWas, leftWas) = Vine((k + 7) % 8);
                bool rightMoves = right != rightWas, leftMoves = left != leftWas;
                var r = rightWas.Lerp(right, e);
                var l = leftWas.Lerp(left, e);
                Foot(ref ch, -1f, r.X, AnkleHeight + (rightMoves ? up : 0f), r.Y, 0.1f, rightMoves ? up * 4f : 0f);
                Foot(ref ch, 1f, l.X, AnkleHeight + (leftMoves ? up : 0f), l.Y, 0.1f, leftMoves ? up * 4f : 0f);
                ch.Px = (r.X + l.X) * 0.5f; ch.Pz = (r.Y + l.Y) * 0.4f; ch.Py = -0.05f - 0.02f * hit;
                FreeArm(ref ch, 1f, beats, GrapevineHand);
                break;
            }
            case DanceMove.StageLean:
            {
                // a stride to the front edge and lean out over it, the hand to the front rows
                float inn = DSm(beats / 1.5f);
                Foot(ref ch, -1f, -0.13f, AnkleHeight, 0.34f * inn, 0.1f, 0f);
                Foot(ref ch, 1f, 0.13f, AnkleHeight, -0.18f * inn, 0.4f, 0f);
                HeelUp(ref ch, 1f, 0.05f * inn);
                ch.Py = -0.11f * inn; ch.Pz = 0.10f * inn; ch.Theta = 0.36f * inn; ch.ThN = -0.28f * inn;
                Aim(ref ch, 1f, 0.14f, -0.22f + 0.05f * hit, 0.44f, HLow(1f));
                break;
            }
            case DanceMove.StageCrouch:
            {
                // down on the heels at the edge, eye to eye with the pit
                float inn = DSm(beats / 1.5f);
                Foot(ref ch, -1f, -0.17f, AnkleHeight, 0.06f * inn, 0.3f, 0f);
                Foot(ref ch, 1f, 0.17f, AnkleHeight, -0.14f * inn, 0.35f, 0f);
                HeelUp(ref ch, 1f, 0.07f * inn);
                ch.Py = (-0.40f - 0.02f * hit) * inn; ch.Pz = -0.10f * inn; ch.Theta = 0.42f * inn; ch.ThN = -0.34f * inn;
                Aim(ref ch, 1f, 0.16f, -0.16f, 0.45f, HLow(1f));
                break;
            }
            case DanceMove.StageKneel:
            {
                // down on one knee for the line that matters, up again by the end of the two bars
                float down = DSm(beats / 2f) * (1f - DSm((beats - 6.2f) / 1.6f));
                Foot(ref ch, -1f, -0.12f, AnkleHeight, 0.32f * down, 0.1f, 0f);
                Foot(ref ch, 1f, 0.12f, AnkleHeight + 0.035f * down, -0.45f * down, 0.05f, down);
                ch.Py = -0.42f * down; ch.Pz = -0.02f * down; ch.ThN = -0.10f * down; ch.Theta = 0.05f * down;
                var heart = new Vector3(-0.05f, -0.17f, 0.24f);
                var reach = new Vector3(0.10f, 0.12f, 0.45f);
                var hand = heart.Lerp(reach, DSm((beats - 2.5f) / 1.5f) * down);
                AimO(ref ch, 1f, hand.X, hand.Y, hand.Z, new Vector3(1f, -0.6f, 0f));
                break;
            }
            case DanceMove.StageSpin:
            {
                // once round on the balls of the feet (SpinYaw turns the figure), then open to them
                float x = DRamp(beats / 2f), open = DSm((beats - 1.6f) / 0.8f), turning = 4f * x * (1f - x);
                HeelUp(ref ch, -1f, 0.05f * turning); HeelUp(ref ch, 1f, 0.05f * turning);
                ch.Py = -0.05f * turning; ch.ThN = -0.12f * open;
                var hand = new Vector3(0.10f, -0.20f, 0.20f).Lerp(new Vector3(0.42f, 0.10f, 0.12f), open);
                Aim(ref ch, 1f, hand.X, hand.Y, hand.Z, HOut(1f));
                break;
            }
            case DanceMove.StageJump:
            {
                // a beat to gather, off on the drop's one, down on the next, then the arm up and bouncing
                float wind = DSm(beats / 0.7f) * (1f - DSm((beats - 0.85f) / 0.2f));
                float x = DRamp(beats - 1f), air = 4f * x * (1f - x), h = 0.34f * air;
                float land = Mathf.Exp(-Mathf.Pow((beats - 2.1f) / 0.22f, 2f));
                float after = DSm((beats - 2f) / 0.5f);
                ch.Py = h - 0.20f * wind - 0.12f * land - 0.04f * hit * after;
                ch.Theta = 0.25f * wind - 0.08f * air + 0.10f * land; ch.ThN = 0.15f * wind - 0.2f * air;
                var hand = new Vector3(0.16f, -0.34f, -0.08f).Lerp(new Vector3(0.20f, 0.44f, 0.08f), DSm((beats - 0.9f) / 0.35f));
                Aim(ref ch, 1f, hand.X, hand.Y, hand.Z, HOut(1f));
                Foot(ref ch, -1f, -0.12f, AnkleHeight + h + 0.10f * air, -0.08f * air, 0.15f, air);
                Foot(ref ch, 1f, 0.12f, AnkleHeight + h + 0.14f * air, -0.14f * air, 0.15f, air);
                break;
            }
            case DanceMove.StageBow:
            {
                float down = DSm((beats - 0.3f) / 1.0f) * (1f - DSm((beats - 2.6f) / 1.1f));
                ch.Theta = 0.85f * down; ch.ThN = 0.20f * down; ch.Pz = -0.10f * down; ch.Py = -0.02f * down;
                ch.MicOut = down; ch.MicTo = new Vector3(-0.16f, -0.40f, 0.20f);
                var hand = new Vector3(0.12f, -0.44f, 0.06f).Lerp(new Vector3(-0.10f, -0.36f, 0.22f), down);
                AimO(ref ch, 1f, hand.X, hand.Y, hand.Z, HOut(1f));
                break;
            }
        }
        if (mv) MovingScale(ref ch, 0.6f, 1f);
    }

    /// <summary>
    /// A performer's one-handed move danced with both hands free (#2888, a duet partner holds no microphone): the clap meets, the
    /// wave runs parallel, the rest mirrored. Pointing, sweeping and the like stay one-handed.
    /// </summary>
    private static void BothHands(ref DanceCh ch, DanceMove move, in Beat t)
    {
        switch (move)
        {
            case DanceMove.StageOverheadClap:
            {
                float cl = DCl(t.C);
                for (int i = 0; i < 2; i++)
                {
                    float s = i * 2f - 1f;
                    Aim(ref ch, s, 0.14f - 0.29f * cl, 0.42f + 0.04f * cl, 0.14f, HOut(s));
                }
                break;
            }
            case DanceMove.StageOverheadWave:
                Aim(ref ch, -1f, 0.12f - 0.24f * t.D, 0.44f - 0.06f * Mathf.Abs(t.D), 0.06f, HOut(-1f));
                break;
            // the two hands of the walking moves take turns: one is up while the other swings low
            case DanceMove.StageStepTouch or DanceMove.StageGrapevine:
                FreeArm(ref ch, -1f, t.Bar * 4f + t.C + 4f, move == DanceMove.StageStepTouch ? StepTouchHand : GrapevineHand);
                break;
            case DanceMove.StageNod or DanceMove.StageReachUp or DanceMove.StageSpin or DanceMove.StageJump:
                ch.ArmL = ch.ArmR;
                ch.ArmL.Off.X = -ch.ArmL.Off.X;
                ch.ArmL.Hint.X = -ch.ArmL.Hint.X;
                break;
        }
    }

    // Where a walking move has the free hand on each of its eight beats, as Aim's (outward, up, forward) from the shoulder.
    // Step touch: swung low with the step, then up and over on the way back.
    private static readonly Vector3[] StepTouchHand =
    {
        new(0.16f, -0.34f, 0.14f), new(0.32f, -0.22f, 0.20f), new(0.14f, -0.22f, 0.30f), new(0.30f, 0.02f, 0.30f),
        new(0.38f, 0.24f, 0.14f), new(0.20f, 0.43f, 0.10f), new(0.40f, 0.26f, 0.08f), new(0.34f, -0.06f, 0.22f),
    };

    // Grapevine: out to the side, offered to the front, then waved high on the way home.
    private static readonly Vector3[] GrapevineHand =
    {
        new(0.20f, -0.30f, 0.16f), new(0.42f, -0.10f, 0.14f), new(0.22f, -0.20f, 0.32f), new(0.24f, -0.02f, 0.40f),
        new(0.18f, 0.36f, 0.24f), new(0.40f, 0.30f, 0.08f), new(0.10f, 0.44f, 0.14f), new(0.36f, 0.16f, 0.16f),
    };

    /// <summary>A hand flowing through its eight places, each reached on its beat, round and round with no corner.</summary>
    private static void FreeArm(ref DanceCh ch, float s, float beats, Vector3[] keys)
    {
        float b = Mathf.PosMod(beats, 8f);
        int k = (int)b % 8;
        var at = keys[k].CubicInterpolate(keys[(k + 1) % 8], keys[(k + 7) % 8], keys[(k + 2) % 8], b - (int)b);
        // the elbow hangs under a low hand and goes out beside a high one
        Aim(ref ch, s, at.X, at.Y, at.Z, HLow(s).Lerp(HOut(s), DSm((at.Y + 0.2f) / 0.4f)));
    }

    private static Vector3 ConductPoint(int beat) => beat switch
    {
        0 => new Vector3(0.10f, -0.22f, 0.38f), 1 => new Vector3(-0.08f, -0.08f, 0.36f),
        2 => new Vector3(0.34f, -0.04f, 0.32f), _ => new Vector3(0.14f, 0.18f, 0.34f),
    };

    /// <summary>Where the grapevine has the right and left feet (x, z) once beat <paramref name="k"/>'s step has landed.</summary>
    private static (Vector2 Right, Vector2 Left) Vine(int k) => k switch
    {
        0 => (new(-0.40f, 0f), new(0.095f, 0f)),
        1 => (new(-0.40f, 0f), new(-0.46f, -0.18f)),
        2 => (new(-0.68f, 0f), new(-0.46f, -0.18f)),
        3 => (new(-0.68f, 0f), new(-0.48f, 0f)),
        4 => (new(-0.68f, 0f), new(-0.18f, 0f)),
        5 => (new(-0.12f, -0.18f), new(-0.18f, 0f)),
        6 => (new(-0.12f, -0.18f), new(0.095f, 0f)),
        _ => (new(-0.095f, 0f), new(0.095f, 0f)),
    };
}
