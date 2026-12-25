using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The moves of an airport's ground crew (#2818): a marshaller's two wands, somebody down at a wheel, a bag from a cart to a belt. Author space
/// (+Z ahead), the rig's left hand is the figure's right.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>
    /// Poses a marshaller (a look with <see cref="GripId.Wand"/>): <paramref name="cross"/> 0 beckons, 1 holds both wands crossed over the head;
    /// <paramref name="beckon"/> 0 the forearms towards the aircraft, 1 drawn back upright. The answer is where the wands' nodes go: the item hand's, the other's.
    /// </summary>
    public static (Transform3D Item, Transform3D Other) PoseWands(SkinnedFigure f, float cross, float beckon)
    {
        var rig = WandRig(cross, beckon);
        PoseRig(f, rig, Vector3.Zero);
        var m = MountsForRig(rig);
        return (RodNodeAt(HandGrip.Wand, m, true), RodNodeAt(HandGrip.Wand, m, false));
    }

    private static Rig WandRig(float cross, float beckon)
    {
        var rig = GaitRig(0f, 0f);
        for (int side = -1; side <= 1; side += 2)
        {
            var shoulder = side < 0 ? rig.ShoulderL : rig.ShoulderR;
            // the elbows out at the shoulders' height; crossed: up beside the head
            var upper = new Vector3(side * 0.85f, -0.12f, 0.42f).Lerp(new Vector3(side * 0.62f, 0.72f, 0.32f), cross).Normalized();
            var fore = new Vector3(side * 0.18f, 0.42f, 0.88f).Lerp(new Vector3(side * 0.04f, 0.98f, 0.05f), beckon).Lerp(new Vector3(-side * 0.42f, 0.88f, 0.2f), cross).Normalized();
            var elbow = shoulder + upper * UpperArmLength;
            var wrist = elbow + fore * ForearmLength;
            rig = side < 0 ? rig with { ElbowL = elbow, WristL = wrist } : rig with { ElbowR = elbow, WristR = wrist };
        }
        return rig;
    }

    /// <summary>
    /// Poses somebody bent down: the hips <paramref name="drop"/> m lower, the back <paramref name="lean"/> rad forward, each hand towards a
    /// place (null: it hangs). The feet stay where they stand.
    /// </summary>
    public static void PoseBent(SkinnedFigure f, float drop, float lean, Vector3? right, Vector3? left)
    {
        var r = GaitRig(0f, 0f);
        // the hips go back as they go down: the weight stays over the feet
        var hip = r.Hip + new Vector3(0f, -drop, -0.35f * drop - 0.1f * lean);
        var turn = new Basis(Vector3.Right, lean);
        var from = r.Hip;
        Vector3 Up(Vector3 p) => hip + turn * (p - from);
        // who looks at his hands does not look at his feet: the head comes half way up again
        var headBase = Up(r.HeadBase);
        var head = headBase + new Basis(Vector3.Right, lean * 0.55f) * (r.HeadTop - r.HeadBase);
        var (sl, sr) = (Up(r.ShoulderL), Up(r.ShoulderR));
        static (Vector3 Elbow, Vector3 Wrist) Arm(Vector3 shoulder, Vector3 hangs, Vector3? to, float side)
        {
            var wrist = shoulder + (to is { } at ? at - shoulder : hangs).LimitLength(0.5f);
            return (Limb.Solve(shoulder, wrist, UpperArmLength, ForearmLength, new Vector3(side * 0.5f, -0.6f, -0.6f)), wrist);
        }
        var armL = Arm(sl, r.WristL - r.ShoulderL, right, -1f);
        var armR = Arm(sr, r.WristR - r.ShoulderR, left, 1f);
        var (hl, hr) = (hip + (r.HipL - from), hip + (r.HipR - from));
        PoseRig(f, r with
        {
            Hip = hip, Waist = Up(r.Waist), Chest = Up(r.Chest), Neck = Up(r.Neck), HeadBase = headBase, HeadTop = head,
            ShoulderL = sl, ShoulderR = sr, ElbowL = armL.Elbow, WristL = armL.Wrist, ElbowR = armR.Elbow, WristR = armR.Wrist,
            HipL = hl, HipR = hr,
            KneeL = Limb.Solve(hl, r.AnkleL, ThighLength, ShinLength, new Vector3(-0.3f, 0f, 1f)),
            KneeR = Limb.Solve(hr, r.AnkleR, ThighLength, ShinLength, new Vector3(0.3f, 0f, 1f)),
            TorsoLean = 0f,
        }, Vector3.Zero);
    }
}
