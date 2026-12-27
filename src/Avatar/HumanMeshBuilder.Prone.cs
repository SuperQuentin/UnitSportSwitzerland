using Godot;

namespace UnitSport.Avatar;

public static partial class HumanMeshBuilder
{
    /// <summary>
    /// Lying on the belly behind a rifle (#2407), authored standing as every rig is (up the body +Y, the belly +Z) and laid down by the player's
    /// <c>BodyPose</c> (a quarter turn forward): the chest propped on the elbows, the head tipped back to look ahead, one hand at the grip by the
    /// cheek, the other under the fore-end, the legs apart with the feet turned out. Bone lengths as the standing rig's, elbows and knees solved.
    /// </summary>
    private static Rig ProneRig()
    {
        var r = RigFor(HumanPose.Standing) with { TorsoLean = 0f };
        Vector3 shoulderL = new(-0.175f, 1.420f, -0.150f), shoulderR = new(0.175f, 1.420f, -0.150f);
        Vector3 wristL = new(-0.055f, 1.660f, -0.185f), wristR = new(0.020f, 1.860f, -0.150f);
        var down = new Vector3(0f, 0.15f, 1f);   // the elbows go to the ground
        (Vector3, Vector3, Vector3) Leg(Vector3 hip, float side)
        {
            var ankle = hip + new Vector3(side * 0.20f, -0.82f, 0.05f);
            return (Limb.Solve(hip, ankle, ThighLength, ShinLength, new Vector3(side, 0f, 0.1f)), ankle, ankle + new Vector3(side * 0.12f, -0.075f, 0.035f));
        }
        var (kneeL, ankleL, toeL) = Leg(r.HipL, -1f);
        var (kneeR, ankleR, toeR) = Leg(r.HipR, 1f);
        return r with
        {
            Waist = new(0, 1.085f, -0.015f), Chest = new(0, 1.325f, -0.085f), Neck = new(0, 1.490f, -0.170f),
            HeadBase = new(0, 1.540f, -0.205f), HeadTop = new(0, 1.600f, -0.385f),
            ShoulderL = shoulderL, ShoulderR = shoulderR, WristL = wristL, WristR = wristR,
            ElbowL = Limb.Solve(shoulderL, wristL, UpperArmLength, ForearmLength, down + new Vector3(-0.35f, 0f, 0f)),
            ElbowR = Limb.Solve(shoulderR, wristR, UpperArmLength, ForearmLength, down + new Vector3(0.35f, 0f, 0f)),
            KneeL = kneeL, AnkleL = ankleL, ToeL = toeL, KneeR = kneeR, AnkleR = ankleR, ToeR = toeR,
            HandDir = Vector3.Up,
        };
    }

    /// <summary>The prone shooter (<see cref="ProneRig"/>): still, so a figure is posed once.</summary>
    public static void PoseProne(SkinnedFigure f) => PoseRig(f, ProneRig(), Vector3.Zero);

    /// <summary>Mounts for <see cref="PoseProne"/>. The gun points up the body, so its top is turned to the back (which is up once the body lies), not to the world's up.</summary>
    public static GaitMounts MountsForProne() => MountsForRig(ProneRig()) with { HandBasis = Basis.LookingAt(Vector3.Up, Vector3.Back) };
}
