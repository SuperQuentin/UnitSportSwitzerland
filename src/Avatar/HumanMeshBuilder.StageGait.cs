using Godot;
using UnitSport.Concert;

namespace UnitSport.Avatar;

/// <summary>
/// A performer's steps on a stage (#2597): the legs solved onto the feet the music's footwork put down (<see cref="StageFeet"/>)
/// instead of the walking gait's sweep, so the feet stay where they land walking forwards, backwards, sideways or turning. The
/// walking gait (<see cref="GaitRig"/>) is left as it is for everyone else.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>
    /// The feet in the figure's own author space (+Z forward): ankle and toe of rig L (the figure's right) and R (its left), and
    /// <paramref name="Moving"/> 0 standing (a dance move may take the legs) .. 1 stepping (the legs keep the steps).
    /// </summary>
    public readonly record struct StageStep(Vector3 AnkleL, Vector3 ToeL, Vector3 AnkleR, Vector3 ToeR, float Moving)
    {
        /// <summary>The sole's points under a foot: the heel and the ball, from the ankle and toe joints.</summary>
        public static (Vector3 Heel, Vector3 Ball) Sole(Vector3 ankle, Vector3 toe)
        {
            var flat = new Vector3(toe.X - ankle.X, 0f, toe.Z - ankle.Z).Normalized();
            float pitch = Mathf.Atan2(toe.Y - ankle.Y, new Vector2(toe.X - ankle.X, toe.Z - ankle.Z).Length()) - Mathf.Atan2(-ToeDrop, ToeLength);
            return (ankle + Turned(flat, -HeelBack, -AnkleHeight, pitch), ankle + Turned(flat, BallAhead, -AnkleHeight, pitch));
        }

        /// <summary>The footwork (stage frame) seen from the body standing at <paramref name="body"/>.</summary>
        public static StageStep From(in FeetState feet, in StageState body)
        {
            var (al, tl) = Of(feet.Right, body);   // rig L is the figure's own right
            var (ar, tr) = Of(feet.Left, body);
            return new StageStep(al, tl, ar, tr, Mathf.Clamp(body.Speed / 0.2f, 0f, 1f));
        }

        private static (Vector3 Ankle, Vector3 Toe) Of(in FootState foot, in StageState body)
        {
            float sin = Mathf.Sin(body.Yaw), cos = Mathf.Cos(body.Yaw), dx = foot.X - body.X, dz = foot.Z - body.Z;
            var flat = new Vector3(dx * -cos + dz * sin, AnkleHeight, dx * sin + dz * cos);
            float turn = foot.Yaw - body.Yaw;
            var way = new Vector3(-Mathf.Sin(turn), 0f, Mathf.Cos(turn));
            // the foot turns about what stays on the ground: the heel toe up, the ball heel up
            float pivot = foot.Pitch >= 0f ? -HeelBack : BallAhead;
            var ankle = flat + way * pivot + new Vector3(0f, -AnkleHeight + foot.Lift, 0f) + Turned(way, -pivot, AnkleHeight, foot.Pitch);
            return (ankle, ankle + Turned(way, ToeLength, -ToeDrop, foot.Pitch));
        }

        private static Vector3 Turned(Vector3 way, float forward, float up, float pitch)
        {
            float c = Mathf.Cos(pitch), s = Mathf.Sin(pitch);
            return way * (forward * c - up * s) + new Vector3(0f, forward * s + up * c, 0f);
        }
    }

    private const float HeelBack = 0.05f, BallAhead = 0.12f, ToeLength = 0.145f, ToeDrop = 0.045f;
    /// <summary>The hips of a figure stepping on a stage stand this high at most, m.</summary>
    private const float StageHip = 0.928f;

    private static Rig StageGaitRig(in StageStep step)
    {
        var stand = GaitRig(0f, 0f);
        // the hips as high as both legs allow: they sink as the feet part, as a walker's do
        float sway = Mathf.Clamp((step.AnkleL.Y - step.AnkleR.Y) * 0.25f, -0.02f, 0.02f);
        float hipY = SoftMin(StageHip, SoftMin(HipOver(step.AnkleL, sway - 0.09f), HipOver(step.AnkleR, sway + 0.09f)));
        var hip = new Vector3(sway, hipY, 0f);
        var shift = hip - stand.Hip;

        (Vector3 Hip, Vector3 Knee) Leg(float side, Vector3 ankle, Vector3 toe)
        {
            var root = new Vector3(sway + side * 0.09f, hipY, 0f);
            var way = new Vector3(toe.X - ankle.X, 0f, toe.Z - ankle.Z).Normalized();
            return (root, Limb.Solve(root, ankle, ThighLength, ShinLength, way + new Vector3(side * 0.08f, 0f, 0f)));
        }
        // each arm swings against its own side's foot
        (Vector3 Elbow, Vector3 Wrist) Arm(Vector3 shoulder, float side, float foot, float moving)
        {
            var wrist = new Vector3(shoulder.X + side * 0.035f, hipY + 0.02f, Mathf.Clamp(-foot * 0.35f, -0.18f, 0.18f) * moving + 0.02f);
            return (Limb.Solve(shoulder, wrist, UpperArmLength, ForearmLength, new Vector3(side * 0.35f, -0.25f, -1f)), wrist);
        }

        var legL = Leg(-1f, step.AnkleL, step.ToeL);
        var legR = Leg(1f, step.AnkleR, step.ToeR);
        var shoulderL = stand.ShoulderL + shift;
        var shoulderR = stand.ShoulderR + shift;
        var armL = Arm(shoulderL, -1f, step.AnkleL.Z, step.Moving);
        var armR = Arm(shoulderR, 1f, step.AnkleR.Z, step.Moving);
        return new Rig(
            HeadTop: stand.HeadTop + shift, HeadBase: stand.HeadBase + shift, Neck: stand.Neck + shift,
            Chest: stand.Chest + shift, Waist: stand.Waist + shift, Hip: hip,
            ShoulderL: shoulderL, ElbowL: armL.Elbow, WristL: armL.Wrist,
            ShoulderR: shoulderR, ElbowR: armR.Elbow, WristR: armR.Wrist,
            HipL: legL.Hip, KneeL: legL.Knee, AnkleL: step.AnkleL, ToeL: step.ToeL,
            HipR: legR.Hip, KneeR: legR.Knee, AnkleR: step.AnkleR, ToeR: step.ToeR,
            TorsoLean: 0f);
    }

    /// <summary>The head travels this much of the body's bounce: a singer's neck takes some of it.</summary>
    private const float HeadBounce = 0.75f;

    /// <summary>
    /// The whole body let down <paramref name="dip"/> m over its feet, the knees bending to it (#2597): ankles and toes stay,
    /// bones keep their length. Nothing off the ground or down on a knee.
    /// </summary>
    private static Rig Bounced(in Rig rig, float dip)
    {
        dip *= Mathf.Clamp(1f - (Mathf.Min(rig.AnkleL.Y, rig.AnkleR.Y) - AnkleHeight - 0.02f) / 0.05f, 0f, 1f)
            * Mathf.Clamp((Mathf.Min(rig.KneeL.Y, rig.KneeR.Y) - 0.2f) / 0.15f, 0f, 1f);
        if (dip <= 0f) return rig;
        var down = new Vector3(0f, -dip, 0f);
        static Vector3 Knee(Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 toe, Vector3 down) =>
            Limb.Solve(hip + down, ankle, (knee - hip).Length(), (ankle - knee).Length(),
                knee - (hip + ankle) * 0.5f + new Vector3(toe.X - ankle.X, 0f, toe.Z - ankle.Z).Normalized() * 0.02f);
        return rig with
        {
            HeadTop = rig.HeadTop + down * HeadBounce, HeadBase = rig.HeadBase + down * HeadBounce, Neck = rig.Neck + down,
            Chest = rig.Chest + down, Waist = rig.Waist + down, Hip = rig.Hip + down,
            ShoulderL = rig.ShoulderL + down, ElbowL = rig.ElbowL + down, WristL = rig.WristL + down,
            ShoulderR = rig.ShoulderR + down, ElbowR = rig.ElbowR + down, WristR = rig.WristR + down,
            HipL = rig.HipL + down, KneeL = Knee(rig.HipL, rig.KneeL, rig.AnkleL, rig.ToeL, down),
            HipR = rig.HipR + down, KneeR = Knee(rig.HipR, rig.KneeR, rig.AnkleR, rig.ToeR, down),
        };
    }

    private static float HipOver(Vector3 ankle, float x)
    {
        float dx = ankle.X - x, r = LegReach * 0.995f;
        return ankle.Y + Mathf.Sqrt(Mathf.Max(0.04f, r * r - dx * dx - ankle.Z * ankle.Z));
    }

    /// <summary>The lower of two heights, rounded where they cross, so the hips never jerk.</summary>
    private static float SoftMin(float a, float b)
    {
        const float k = 0.012f;
        float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k;
        return Mathf.Min(a, b) - h * h * k * 0.25f;
    }

    /// <summary>The leg joints of a stepping figure, author space, for the check: hips, knees, ankles, toes, L then R.</summary>
    public static (Vector3 HipL, Vector3 KneeL, Vector3 AnkleL, Vector3 ToeL, Vector3 HipR, Vector3 KneeR, Vector3 AnkleR, Vector3 ToeR)
        StageLegs(in StageStep step, in DanceParams? dance = null)
    {
        var r = GaitWithDance(0f, 0f, dance, step);
        return (r.HipL, r.KneeL, r.AnkleL, r.ToeL, r.HipR, r.KneeR, r.AnkleR, r.ToeR);
    }
}
