using Godot;

namespace UnitSport.Avatar;

/// <summary>Where a standing skier's gear goes, in the figure's own space (-Z forward), the origin on the snow between the boots.</summary>
public readonly record struct SkierGear(Transform3D SkiL, Transform3D SkiR, Transform3D PoleL, Transform3D PoleR)
{
    /// <summary>The boots' cuffs, each at its ankle, up along its shin: a skier's knees go forward and the boot gives.</summary>
    public Transform3D CuffL { get; init; }
    public Transform3D CuffR { get; init; }
}

/// <summary>
/// A skier who waits or slides along on the flat (#3383), upright, a pole in each hand: the queue at a lift. The skier who skis is
/// <see cref="SnowPose"/>. The hands are worked out from the poles (rule 3 of the hand and object rules): an elbow stays where it is and the
/// forearm swings the pole, upright at a stand, its foot trailing on the way.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>The feet from the middle, the ankle over the snow in a boot on its ski, and how far a foot slides to and fro, m.</summary>
    private const float SkiStance = 0.115f, SkiAnkle = 0.112f, SkiSlide = 0.07f;
    /// <summary>The elbow over the snow and the hand out from the middle, m.</summary>
    private const float PoleElbowY = 1.165f, PoleHandX = 0.29f;
    /// <summary>How far a pole leans on the way, its foot behind, and how far it swings, rad.</summary>
    private const float PoleTrail = 0.42f, PoleSwing = 0.24f;
    /// <summary>The metres of one turn of it: both feet once forward.</summary>
    public const float SkierStride = 1.1f;

    /// <summary>
    /// Poses <paramref name="f"/>, its look built with <see cref="GripId.SkiPoles"/>. <paramref name="along"/>: 0 waits, 1 slides along;
    /// <paramref name="phase"/> turns, one each <see cref="SkierStride"/>.
    /// </summary>
    public static SkierGear PoseSkier(SkinnedFigure f, float along, float phase)
    {
        PoseRig(f, SkierRig(along, phase, out var gear), Vector3.Zero);
        return gear;
    }

    private static Rig SkierRig(float along, float phase, out SkierGear gear)
    {
        along = Mathf.Clamp(along, 0f, 1f);
        float swing = Mathf.Sin(phase * Mathf.Tau) * along;
        var rig = GaitRig(0f, 0f);
        var footL = new Vector3(-SkiStance, SkiAnkle, SkiSlide * swing);
        var footR = new Vector3(SkiStance, SkiAnkle, -SkiSlide * swing);
        // the knees bent as the boots ask
        rig = rig with
        {
            AnkleL = footL, ToeL = footL + new Vector3(0f, -0.045f, 0.145f), KneeL = Limb.Solve(rig.HipL, footL, ThighLength, ShinLength, new Vector3(0f, 0f, 1f)),
            AnkleR = footR, ToeR = footR + new Vector3(0f, -0.045f, 0.145f), KneeR = Limb.Solve(rig.HipR, footR, ThighLength, ShinLength, new Vector3(0f, 0f, 1f)),
        };
        // each arm against its own foot
        var (elbowL, wristL, poleL) = PoleArm(rig.ShoulderL, -1f, PoleTrail * along + PoleSwing * swing);
        var (elbowR, wristR, poleR) = PoleArm(rig.ShoulderR, 1f, PoleTrail * along - PoleSwing * swing);
        gear = new SkierGear(
            new Transform3D(Basis.Identity, new Vector3(SkiStance, 0f, -footL.Z)), new Transform3D(Basis.Identity, new Vector3(-SkiStance, 0f, -footR.Z)), poleL, poleR) { CuffL = Cuff(rig.AnkleL, rig.KneeL), CuffR = Cuff(rig.AnkleR, rig.KneeR) };
        return rig with { ElbowL = elbowL, WristL = wristL, ElbowR = elbowR, WristR = wristR };
    }

    /// <summary>
    /// A skier on a chair, <see cref="PoseChairlift"/>'s pose round the hip at the origin: skis on the feet, both poles between the knees, their
    /// grips in the lap.
    /// </summary>
    public static SkierGear PoseChairSkier(SkinnedFigure f, float reach)
    {
        Vector3 hand = ChairHand.Lerp(BarHand, reach), foot = ChairliftFoot(reach, DragStance.Skis);
        var rig = PilotRig(LapBarSeat, hand, hand with { X = -hand.X }, foot, foot with { X = -foot.X });
        PoseRig(f, rig, Vector3.Zero, tuck: SeatTuck);
        var down = new Basis(Vector3.Right, 0.64f);
        return new SkierGear(SkiUnder(rig.AnkleL, rig.ToeL), SkiUnder(rig.AnkleR, rig.ToeR),
            new Transform3D(down, new Vector3(0.022f, 0.15f, -0.15f)), new Transform3D(down, new Vector3(-0.022f, 0.13f, -0.165f))) { CuffL = Cuff(rig.AnkleL, rig.KneeL), CuffR = Cuff(rig.AnkleR, rig.KneeR) };
    }

    /// <summary>A skier on a drag lift, <see cref="PoseDragLift"/>'s pose on the snow: the poles hang by their straps from the free wrist and trail.</summary>
    public static SkierGear PoseDragSkier(SkinnedFigure f, float stemRight, float hold, float slope)
    {
        var rig = DragRig(DragStance.Skis, stemRight, hold, 0f, 0f, slope);
        PoseRig(f, rig, Vector3.Zero);
        var tilt = new Basis(Vector3.Right, Mathf.Atan(slope));
        Transform3D Ski(Vector3 ankle) => new(tilt, AircraftMeshBuilder.Flip(ankle) - tilt.Y * (AnkleHeight + SkiThick));
        var wrist = AircraftMeshBuilder.Flip(stemRight > 0 ? rig.WristR : rig.WristL) + new Vector3(0f, -0.075f, -0.01f);
        // as steep as lets the tips reach the snow behind
        var back = new Basis(Vector3.Right, -Mathf.Acos(Mathf.Clamp(wrist.Y / SkiGearMeshes.Down, 0f, 0.95f)) - Mathf.Atan(slope) * 0.5f);
        return new SkierGear(Ski(rig.AnkleL), Ski(rig.AnkleR), new Transform3D(back, wrist + new Vector3(0.016f, 0f, 0f)), new Transform3D(back, wrist - new Vector3(0.016f, 0f, 0f))) { CuffL = Cuff(rig.AnkleL, rig.KneeL), CuffR = Cuff(rig.AnkleR, rig.KneeR) };
    }

    /// <summary>A skier who walks with the skis off: <see cref="PoseStride"/>, and where the boots go (<see cref="SkiGearMeshes.Boot"/> at the skis' places).</summary>
    public static SkierGear PoseBootStride(SkinnedFigure f, float speed, float phase)
    {
        var rig = GaitRig(speed, phase);
        PoseRig(f, rig, Vector3.Zero, speed, phase);
        return BootsOn(rig.AnkleL, rig.ToeL, rig.KneeL, rig.AnkleR, rig.ToeR, rig.KneeR);
    }

    /// <summary>The boots of who is posed by joints (<see cref="PoseJoints"/>).</summary>
    public static SkierGear BootsOf(ReadOnlySpan<Vector3> j) =>
        BootsOn(j[(int)Joint.AnkleL], j[(int)Joint.ToeL], j[(int)Joint.KneeL], j[(int)Joint.AnkleR], j[(int)Joint.ToeR], j[(int)Joint.KneeR]);

    private static SkierGear BootsOn(Vector3 ankleL, Vector3 toeL, Vector3 kneeL, Vector3 ankleR, Vector3 toeR, Vector3 kneeR) =>
        new(SkiUnder(ankleL, toeL), SkiUnder(ankleR, toeR), Transform3D.Identity, Transform3D.Identity) { CuffL = Cuff(ankleL, kneeL), CuffR = Cuff(ankleR, kneeR) };

    /// <summary>A boot's cuff at an ankle, along the shin.</summary>
    private static Transform3D Cuff(Vector3 ankle, Vector3 knee)
    {
        var up = AircraftMeshBuilder.Flip(knee - ankle).Normalized();
        var side = (Vector3.Right - up * up.X).Normalized();
        return new Transform3D(new Basis(side, up, side.Cross(up)), AircraftMeshBuilder.Flip(ankle));
    }

    /// <summary>The ski under a boot, turned as the foot is.</summary>
    private static Transform3D SkiUnder(Vector3 ankle, Vector3 toe)
    {
        var d = toe - ankle;
        var turn = new Basis(Vector3.Right, Mathf.Atan2(d.Y, d.Z) - Mathf.Atan2(-0.045f, 0.145f));
        return new Transform3D(turn, AircraftMeshBuilder.Flip(ankle) - turn.Y * SkiAnkle);
    }

    /// <summary>An arm that holds a pole leaning <paramref name="lean"/> rad forward, and the pole.</summary>
    private static (Vector3 Elbow, Vector3 Wrist, Transform3D Pole) PoleArm(Vector3 shoulder, float side, float lean)
    {
        var grip = HandGrip.SkiPole;
        // the pole is square to the forearm but for the grip's angle, so the forearm slopes down by both
        float slope = lean - grip.DiagonalDeg * Mathf.Pi / 180f;
        var d = new Vector3(0f, -Mathf.Sin(slope), Mathf.Cos(slope));
        var thumb = new Vector3(0f, Mathf.Cos(slope), Mathf.Sin(slope));
        var c = grip.Centre;
        float handY = PoleElbowY + d.Y * (ForearmLength + c.Y) + thumb.Y * c.X;
        var (elbow, wrist, middle) = GripArm(shoulder, side, new Vector2(side * PoleHandX, handY), d, grip, ahead: false);
        return (elbow, wrist, new Transform3D(new Basis(Vector3.Right, -lean), new Vector3(-middle.X, middle.Y, -middle.Z)));
    }
}
