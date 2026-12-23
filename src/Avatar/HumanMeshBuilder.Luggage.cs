using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// Walking with luggage (#2609): an upright case rolled beside the body by its handle, or a trolley pushed by its two uprights. The arm is worked
/// out backwards from the thing (rule 3 of the hand and object rules): how high and how far out its handle is, then the hand that closes on it
/// (<see cref="HandGrip"/>), then the wrist and the elbow. What gives way as the shoulders rise and fall is how far ahead the thing is.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>The case's handle: over the floor and out from the body's middle, m. Its middle is <see cref="LuggageModel"/>'s case's origin, at that height.</summary>
    public const float CaseHandleY = 0.92f, CaseHandleX = 0.36f;
    /// <summary>Where the hands are on the trolley's uprights: over the floor and out from the middle, m.</summary>
    public const float CartHandY = 1.115f, CartHandX = 0.27f;
    private static readonly float CartSlope = -HandGrip.Cart.DiagonalDeg * Mathf.Pi / 180f;

    /// <summary>
    /// Poses <paramref name="f"/> (its look built with <see cref="GripId.Case"/> or <see cref="GripId.Cart"/>) walking at <paramref name="speed"/> with its
    /// luggage; the answer is where the luggage's node goes, in the figure's own space.
    /// </summary>
    public static Transform3D PoseLuggage(SkinnedFigure f, float speed, float phase, bool cart)
    {
        PoseRig(f, LuggageRig(speed, phase, cart, out var at), Vector3.Zero, speed, phase);
        return at;
    }

    /// <summary>The other arm over a case held at a stand: a wrist's place, author space; null leaves it hanging.</summary>
    public static Transform3D PoseLuggageBusy(SkinnedFigure f, Vector3 otherWrist)
    {
        var rig = LuggageRig(0f, 0f, false, out var at);
        PoseRig(f, rig with { WristR = otherWrist, ElbowR = Limb.Solve(rig.ShoulderR, otherWrist, UpperArmLength, ForearmLength, new Vector3(0.5f, -1f, -0.2f)) }, Vector3.Zero);
        return at;
    }

    private static Rig LuggageRig(float speed, float phase, bool cart, out Transform3D at)
    {
        var rig = GaitRig(speed, phase);
        if (cart)
        {
            var d = new Vector3(0f, -Mathf.Sin(CartSlope), Mathf.Cos(CartSlope));
            float z = 0f;
            for (int side = -1; side <= 1; side += 2)
            {
                // both arms alike: the elbows ahead of the shoulders, the trolley clear of the feet
                var (elbow, wrist, middle) = GripArm(side < 0 ? rig.ShoulderL : rig.ShoulderR, side, new Vector2(side * CartHandX, CartHandY), d, HandGrip.Cart, ahead: true);
                rig = side < 0 ? rig with { ElbowL = elbow, WristL = wrist } : rig with { ElbowR = elbow, WristR = wrist };
                z = middle.Z;
            }
            at = new Transform3D(Basis.Identity, new Vector3(0f, 0f, -z));
        }
        else
        {
            var (elbow, wrist, middle) = GripArm(rig.ShoulderL, -1f, new Vector2(-CaseHandleX, CaseHandleY), Vector3.Down, HandGrip.Case, ahead: false);
            rig = rig with { ElbowL = elbow, WristL = wrist };
            at = new Transform3D(Basis.Identity, new Vector3(-middle.X, 0f, -middle.Z));
        }
        return rig;
    }

    /// <summary>
    /// The arm whose fist closes round a handle at <paramref name="handle"/> (x, y) with the forearm along <paramref name="d"/> (upright and ahead only):
    /// the elbow is where the forearm needs it, and how far ahead it all is follows from the upper arm's length.
    /// </summary>
    private static (Vector3 Elbow, Vector3 Wrist, Vector3 Middle) GripArm(Vector3 shoulder, float side, Vector2 handle, Vector3 d, in HandGrip grip, bool ahead)
    {
        var inward = new Vector3(-side, 0f, 0f);
        var thumb = d.Cross(inward) * -side;
        var c = grip.Centre;
        var toMiddle = thumb * c.X + d * c.Y + inward * c.Z;
        // the wrist and elbow at z 0, then slid
        var wrist = new Vector3(handle.X, handle.Y, 0f) - toMiddle with { Z = 0f };
        var elbow = wrist - d * ForearmLength;
        float dx = elbow.X - shoulder.X, dy = elbow.Y - shoulder.Y;
        float dz = Mathf.Sqrt(Mathf.Max(0f, UpperArmLength * UpperArmLength - dx * dx - dy * dy)) * (ahead ? 1f : -1f);
        var slide = new Vector3(0f, 0f, shoulder.Z + dz - elbow.Z);
        return (elbow + slide, wrist + slide, wrist + slide + toMiddle);
    }
}
