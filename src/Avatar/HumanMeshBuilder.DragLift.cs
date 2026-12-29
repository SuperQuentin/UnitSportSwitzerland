using Godot;

namespace UnitSport.Avatar;

/// <summary>How a drag lift's rider stands (#3383).</summary>
public enum DragStance : byte { Walk, Skis, Board }

/// <summary>
/// A drag lift's rider (#3383): the bar behind the thighs, the near hand closed round its stem at the chest, the other arm loose. On
/// skis the knees are bent and the back leans into the bar; on foot it walks. The stem is where it is because of the bar's pull, so
/// the arm is solved to it (<see cref="StemArm"/>), and the bar's mesh is built and hung from the numbers here.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>The bar's height over the snow, how far it is behind the middle of the feet, m, and how far its stem leans forward under the pull, radians.</summary>
    public const float DragBarHeight = 0.72f, DragBarBehind = 0.2f, DragStemLean = Mathf.Pi / 6;
    /// <summary>What a walker covers in one cycle of the gait at <see cref="DragWalkSpeed"/>, m: the steps go by the way made, so no foot slides.</summary>
    public const float DragStride = 2f * DragWalkSpeed / 2.046f;
    private const float DragWalkSpeed = 1.6f;
    private const float SkiThick = 0.022f;

    /// <summary>Which hand's fist holds a stem <paramref name="stemRight"/> m to the rider's right (negative: to the left). The two riders of a T-bar
    /// share one: one holds it lower than the other.</summary>
    public static GripId DragGrip(float stemRight) => stemRight > 0 ? GripId.StemRight : GripId.StemLeft;

    /// <summary>
    /// The rider, its feet's ground at the origin (node space, -Z forward). <paramref name="hold"/> 0 before it has the stem, 1 holding it;
    /// <paramref name="phase"/> the walk's; <paramref name="moving"/> its speed, m/s; <paramref name="slope"/> the ground's rise ahead.
    /// </summary>
    public static void PoseDragLift(SkinnedFigure figure, DragStance stance, float stemRight, float hold, float phase, float moving, float slope) =>
        PoseRig(figure, DragRig(stance, stemRight, hold, phase, moving, slope), Vector3.Zero, moving, phase);

    private static Rig DragRig(DragStance stance, float stemRight, float hold, float phase, float moving, float slope)
    {
        bool walk = stance == DragStance.Walk;
        // the hips steady, for the hand on the stem is: only the legs step
        var hip = new Vector3(0, walk ? 0.855f : 0.80f, walk ? -0.05f : -0.10f);
        float lean = walk ? -0.06f : -0.12f;
        float c = Mathf.Cos(lean), s = Mathf.Sin(lean);
        Vector3 Torso(float x, float above) => hip + new Vector3(x, above * c, above * s);
        var neck = Torso(0, 0.590f);
        Vector3 shoulderL = Torso(-0.180f, 0.510f), shoulderR = Torso(0.180f, 0.510f);

        var gait = walk ? GaitRig(Mathf.Min(moving, DragWalkSpeed), phase) : default;
        (Vector3 Hip, Vector3 Knee, Vector3 Ankle, Vector3 Toe) Leg(float side)
        {
            var root = hip + new Vector3(side * 0.09f, 0, 0);
            Vector3 ankle, toe;
            switch (stance)
            {
                case DragStance.Skis:
                    ankle = new Vector3(side * 0.13f, AnkleHeight + SkiThick, 0.02f);
                    toe = ankle + new Vector3(0, -0.045f, 0.145f);
                    break;
                case DragStance.Board:   // along the board, the figure's left foot in front
                    ankle = new Vector3(side * 0.02f, AnkleHeight + SkiThick, side * 0.27f);
                    toe = ankle + new Vector3(-0.09f, -0.045f, 0.11f);
                    break;
                default:
                    ankle = side < 0 ? gait.AnkleL : gait.AnkleR;
                    toe = side < 0 ? gait.ToeL : gait.ToeR;
                    break;
            }
            ankle.Y += slope * ankle.Z;
            toe.Y += slope * toe.Z;
            return (root, Limb.Solve(root, ankle, ThighLength, ShinLength, new Vector3(side * 0.1f, 0, 1)), ankle, toe);
        }
        var legL = Leg(-1);
        var legR = Leg(1);

        // the free arm hangs a little ahead
        (Vector3 Elbow, Vector3 Wrist) Loose(Vector3 shoulder, float side)
        {
            var wrist = shoulder + new Vector3(side * 0.06f, -0.45f, 0.14f);
            return (Limb.Solve(shoulder, wrist, UpperArmLength, ForearmLength, new Vector3(side * 0.4f, -0.3f, -1)), wrist);
        }
        // the figure's left is the rig's +X, its R limbs
        float near = stemRight > 0 ? -1 : 1;
        var armL = Loose(shoulderL, -1);
        var armR = Loose(shoulderR, 1);
        var shoulderNear = near < 0 ? shoulderL : shoulderR;
        var held = StemArm(shoulderNear, near, -stemRight, HandGrip.Of(DragGrip(stemRight)));
        var loose = near < 0 ? armL : armR;
        if (hold < 0.999f)
        {
            var wrist = loose.Wrist.Lerp(held.Wrist, hold);
            held = (Limb.Solve(shoulderNear, wrist, UpperArmLength, ForearmLength, new Vector3(near * 0.5f, -0.5f, -1)), wrist);
        }
        if (near < 0) armL = held; else armR = held;

        return new Rig(
            HeadTop: neck + new Vector3(0, 0.255f, 0), HeadBase: neck + new Vector3(0, 0.065f, 0), Neck: neck,
            Chest: Torso(0, 0.410f), Waist: Torso(0, 0.155f), Hip: hip,
            ShoulderL: shoulderL, ElbowL: armL.Elbow, WristL: armL.Wrist,
            ShoulderR: shoulderR, ElbowR: armR.Elbow, WristR: armR.Wrist,
            HipL: legL.Hip, KneeL: legL.Knee, AnkleL: legL.Ankle, ToeL: legL.Toe,
            HipR: legR.Hip, KneeR: legR.Knee, AnkleR: legR.Ankle, ToeR: legR.Toe,
            TorsoLean: lean);
    }

    /// <summary>
    /// The arm whose fist closes round the leaning stem at <paramref name="x"/> (the rig's own axes). The grip's angle and the stem's lean give
    /// the forearm's direction; where along the stem the hand is follows from the upper arm's length.
    /// </summary>
    private static (Vector3 Elbow, Vector3 Wrist) StemArm(Vector3 shoulder, float side, float x, in HandGrip grip)
    {
        float up = Mathf.DegToRad(grip.DiagonalDeg) - DragStemLean;
        var along = new Vector3(0, Mathf.Sin(up), Mathf.Cos(up));
        float low = shoulder.Y - 0.5f, high = shoulder.Y + 0.05f;
        for (int i = 0; i < 24; i++)
        {
            float y = (low + high) / 2;
            float stem = -DragBarBehind + (y - DragBarHeight) * Mathf.Tan(DragStemLean);
            if (GripArm(shoulder, side, new Vector2(x, y), along, grip, ahead: false).Middle.Z > stem) low = y; else high = y;
        }
        var arm = GripArm(shoulder, side, new Vector2(x, (low + high) / 2), along, grip, ahead: false);
        return (arm.Elbow, arm.Wrist);
    }

    /// <summary>The stem from the bar's middle, its Y along it, in that rider's node space.</summary>
    public static Transform3D DragStem(float stemRight) =>
        new(new Basis(Vector3.Right, -DragStemLean), new Vector3(stemRight, DragBarHeight, DragBarBehind));
}
