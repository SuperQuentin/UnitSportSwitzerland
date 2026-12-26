using Godot;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Avatar;

/// <summary>
/// The joints of a tracked performer (<see cref="MotionTrack.SampleBody"/>) to lay over a figure's own pose. One instance a figure,
/// filled again every frame.
/// </summary>
public sealed class TrackedPose
{
    /// <summary>x, y, z of each <see cref="MotionJoint"/>, author space, m.</summary>
    public readonly float[] Joints = new float[MotionTrack.Joints * 3];
    /// <summary>How much of it is shown, 0 the figure's own pose .. 1.</summary>
    public float Weight;
    /// <summary>How open each hand is, 0 a fist .. 1 open; below 0 where the video did not show it.</summary>
    public float HandL = -1f, HandR = -1f;
    /// <summary>How much of the legs is the track's; the rest stays on the steps they take (a body crossing the stage steps on the music).</summary>
    public float Legs = 1f;

    public Vector3 this[MotionJoint j]
    {
        get => new(Joints[(int)j * 3], Joints[(int)j * 3 + 1], Joints[(int)j * 3 + 2]);
        set => (Joints[(int)j * 3], Joints[(int)j * 3 + 1], Joints[(int)j * 3 + 2]) = (value.X, value.Y, value.Z);
    }
}

/// <summary>
/// A tracked performance on the figure (docs/notes/concert/tracked-performance.md): the hands and feet where the track has them (the
/// feet no lower than the floor), the figure's own bones between, mixed with the pose the figure would have had.
/// </summary>
public static partial class HumanMeshBuilder
{
    private static Rig ApplyTracked(in Rig rig, TrackedPose? pose, in DanceParams? dance)
    {
        if (pose is not { Weight: > 0.001f } p) return rig;
        return MixRigs(rig, TrackedRig(rig, p, dance), DSm(p.Weight));
    }

    private static Rig TrackedRig(in Rig rig, TrackedPose p, in DanceParams? dance)
    {
        float legs = Mathf.Clamp(p.Legs, 0f, 1f);
        var (ankleL, toeL) = TrackedFoot(p[MotionJoint.AnkleL], p[MotionJoint.ToeL]);
        var (ankleR, toeR) = TrackedFoot(p[MotionJoint.AnkleR], p[MotionJoint.ToeR]);
        ankleL = Mx(rig.AnkleL, ankleL, legs); toeL = Mx(rig.ToeL, toeL, legs);
        ankleR = Mx(rig.AnkleR, ankleR, legs); toeR = Mx(rig.ToeR, toeR, legs);

        // the hips where the track has them, as low as the legs need
        var hip = new Vector3(rig.Hip.X * (1f - legs), Mathf.Clamp(p[MotionJoint.Pelvis].Y, 0.25f, 1.6f), rig.Hip.Z * (1f - legs));
        hip.Y = Mathf.Min(hip.Y, Mathf.Min(FitY(ankleL, hip, -1f, 0f), FitY(ankleR, hip, 1f, 0f)));
        var hipL = hip + new Vector3(-0.09f, 0f, 0f);
        var hipR = hip + new Vector3(0.09f, 0f, 0f);
        var kneeL = Limb.Solve(hipL, ankleL, ThighLength, ShinLength, Mx(rig.KneeL - rig.HipL, p[MotionJoint.KneeL] - p[MotionJoint.HipL] + new Vector3(0f, 0f, 0.03f), legs));
        var kneeR = Limb.Solve(hipR, ankleR, ThighLength, ShinLength, Mx(rig.KneeR - rig.HipR, p[MotionJoint.KneeR] - p[MotionJoint.HipR] + new Vector3(0f, 0f, 0.03f), legs));

        // the trunk: its lean and the line of its shoulders
        var up = Way(p[MotionJoint.Neck] - p[MotionJoint.Pelvis], Vector3.Up);
        var across = p[MotionJoint.ShoulderR] - p[MotionJoint.ShoulderL];
        across.X = Mathf.Max(across.X, 0.05f);   // never back to front: the turn of the body is not in the joints
        across = Way(across - up * across.Dot(up), Vector3.Right);
        var middle = hip + up * 0.510f;
        var shoulderL = middle - across * 0.18f;
        var shoulderR = middle + across * 0.18f;
        var neck = hip + up * 0.590f;
        var look = Way(Way(p[MotionJoint.Head] - p[MotionJoint.Neck], up) + up * 0.5f, up);   // half a share of the trunk's way: a neck bends only so far
        var headBase = neck + look * 0.065f;
        var headTop = neck + look * 0.255f;

        var (elbowL, wristL) = TrackedArm(p, MotionJoint.ShoulderL, MotionJoint.ElbowL, MotionJoint.WristL, shoulderL, hip, neck, headBase, headTop);
        var (elbowR, wristR) = TrackedArm(p, MotionJoint.ShoulderR, MotionJoint.ElbowR, MotionJoint.WristR, shoulderR, hip, neck, headBase, headTop);
        float lean = Mathf.Atan2(up.Z, up.Y);
        // the microphone is at the mouth while they sing; between the lines it goes where the hand does
        if (dance is { Mic: > 0.001f } d)
        {
            // put away for a headset it goes to the hip as in any dance, wherever the hand was
            float sing = Mathf.Lerp(1f - DSm(d.MicLow), 1f, DSm(Mathf.Min(1f, (1f - d.Mic) / 0.3f)));
            if (sing > 0.001f)
            {
                var (elbow, wrist, freeElbow, freeWrist) = (elbowL, wristL, elbowR, wristR);
                MicArms(d.Mic, 0f, d.MicAt, 0f, new Spine(lean, 0f, 0f), shoulderL, shoulderR, hip, neck, hip + up * 0.410f, headBase, headTop,
                    ref elbow, ref wrist, ref freeElbow, ref freeWrist, ownHand: 1f);
                wristL = Mx(wristL, wrist, sing);
                elbowL = Limb.Solve(shoulderL, wristL, UpperArmLength, ForearmLength, Mx(elbowL, elbow, sing) - shoulderL);
            }
        }
        return OffTheFloor(new Rig(
            HeadTop: headTop, HeadBase: headBase, Neck: neck,
            Chest: hip + up * 0.410f, Waist: hip + up * 0.155f, Hip: hip,
            ShoulderL: shoulderL, ElbowL: elbowL, WristL: wristL,
            ShoulderR: shoulderR, ElbowR: elbowR, WristR: wristR,
            HipL: hipL, KneeL: kneeL, AnkleL: ankleL, ToeL: toeL,
            HipR: hipR, KneeR: kneeR, AnkleR: ankleR, ToeR: toeR,
            TorsoLean: lean, HandDir: rig.HandDir));
    }

    /// <summary>A tracked ankle's height over a foot standing on the floor, m.</summary>
    internal static float AnkleLift(float y) => Mathf.Max(0f, y - AnkleHeight);

    private static Vector3 Way(Vector3 v, Vector3 otherwise) => v.LengthSquared() > 1e-4f ? v.Normalized() : otherwise;

    /// <summary>A tracked foot at the figure's size, its sole no lower than the floor.</summary>
    private static (Vector3 Ankle, Vector3 Toe) TrackedFoot(Vector3 ankle, Vector3 toe)
    {
        var way = Way(toe - ankle, new Vector3(0f, -ToeDrop, ToeLength).Normalized());
        ankle.Y = Mathf.Max(ankle.Y, AnkleHeight);
        toe = ankle + way * Mathf.Sqrt(ToeLength * ToeLength + ToeDrop * ToeDrop);
        toe.Y = Mathf.Max(toe.Y, AnkleHeight - ToeDrop);
        return (ankle, toe);
    }

    private static (Vector3 Elbow, Vector3 Wrist) TrackedArm(TrackedPose p, MotionJoint s, MotionJoint e, MotionJoint w, Vector3 shoulder,
        Vector3 hip, Vector3 neck, Vector3 headBase, Vector3 headTop)
    {
        // the hand where it was seen from the shoulder: the elbow bends as the figure's own bones need
        var elbow = shoulder + Way(p[e] - p[s], Vector3.Down) * UpperArmLength;
        var wrist = ClearOfBody(shoulder + p[w] - p[s], hip, neck, headBase, headTop);
        var reach = wrist - shoulder;
        if (reach.Length() > 0.51f) wrist = shoulder + reach.Normalized() * 0.51f;
        return (Limb.Solve(shoulder, wrist, UpperArmLength, ForearmLength, elbow - shoulder), wrist);
    }

    /// <summary>The joints a tracked figure is drawn with, author space, for the checks: hip, the wrists, the ankles, and the longest any bone is off its length, m.</summary>
    internal static (Vector3 Hip, Vector3 WristL, Vector3 WristR, Vector3 AnkleL, Vector3 AnkleR, float Off) TrackedJoints(TrackedPose? pose, in DanceParams? dance, in StageStep? step)
    {
        var r = GaitWithDance(0f, 0f, dance, step, pose);
        float off = 0f;
        void Bone(Vector3 a, Vector3 b, float length) => off = Mathf.Max(off, Mathf.Abs((b - a).Length() - length));
        Bone(r.ShoulderL, r.ElbowL, UpperArmLength); Bone(r.ElbowL, r.WristL, ForearmLength);
        Bone(r.ShoulderR, r.ElbowR, UpperArmLength); Bone(r.ElbowR, r.WristR, ForearmLength);
        Bone(r.HipL, r.KneeL, ThighLength); Bone(r.KneeL, r.AnkleL, ShinLength);
        Bone(r.HipR, r.KneeR, ThighLength); Bone(r.KneeR, r.AnkleR, ShinLength);
        return (r.Hip, r.WristL, r.WristR, r.AnkleL, r.AnkleR, off);
    }
}
