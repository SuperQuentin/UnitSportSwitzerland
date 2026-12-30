using Godot;

namespace UnitSport.Avatar;

/// <summary>Where a standing skier's gear goes, in the figure's own space (-Z forward), the origin on the snow between the boots.</summary>
public readonly record struct SkierGear(Transform3D SkiL, Transform3D SkiR, Transform3D PoleL, Transform3D PoleR);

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
            new Transform3D(Basis.Identity, new Vector3(SkiStance, 0f, -footL.Z)), new Transform3D(Basis.Identity, new Vector3(-SkiStance, 0f, -footR.Z)), poleL, poleR);
        return rig with { ElbowL = elbowL, WristL = wristL, ElbowR = elbowR, WristR = wristR };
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
