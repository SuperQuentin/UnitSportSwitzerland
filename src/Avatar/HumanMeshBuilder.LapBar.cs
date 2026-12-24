using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// A coaster's rider (#2585): sat back in the seat, both fists on the upright handles of the lap bar. The hands say where the
/// handles are (<see cref="LapBarHandles"/>, from <see cref="HandGrip.LapBar"/>), and the bar is built to them.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>The seat back's lean, and the floor under the hip, m.</summary>
    public const float LapBarRecline = 0.2f, LapBarFloor = -0.42f;

    /// <summary>A handle's length, the fist in its middle.</summary>
    public const float LapBarHandleLength = 0.13f;

    private static readonly DriverSeat LapBarSeat = new(Vector3.Zero, LapBarRecline, new Vector3(0, 0.17f, 0.3f), Vector3.Up, 0.15f,
        Vector3.Zero, Vector3.Zero, Vector3.Zero);

    private static Rig LapBarRig()
    {
        const float hand = 0.17f, foot = 0.13f, ball = LapBarFloor + 0.05f;
        return PilotRig(LapBarSeat, new Vector3(hand, 0.30f, 0.21f), new Vector3(-hand, 0.30f, 0.21f),
            new Vector3(foot, ball, 0.56f), new Vector3(-foot, ball, 0.56f));
    }

    /// <summary>The rider round the hip at the origin (node space, -Z forward), hands on the bar.</summary>
    public static void PoseLapBar(SkinnedFigure figure) => PoseRig(figure, LapBarRig(), Vector3.Zero, tuck: SeatTuck);

    /// <summary>The two handles (the rig's left hand, its right) round the same hip, node space: the origin in the middle of the fist, Z along the handle.</summary>
    public static Transform3D[] LapBarHandles()
    {
        var r = LapBarRig();
        return [Handle(r.ElbowL, r.WristL, -1f), Handle(r.ElbowR, r.WristR, 1f)];

        static Transform3D Handle(Vector3 elbow, Vector3 wrist, float side)
        {
            var h = HandFrameOf(elbow, wrist, side, 1f);
            // (GripFrame takes the bone's basis, whose Z is the palm's inside on the rig's left hand and its opposite on the right)
            var frame = GripFrame(HandGrip.LapBar, wrist, new Basis(h.Thumb, h.Along, -side * h.Inward), side);
            if (frame.Basis.Determinant() < 0f) frame.Basis = new Basis(-frame.Basis.X, frame.Basis.Y, frame.Basis.Z);   // the handle's mesh is never mirrored
            return new Transform3D(new Basis(AircraftMeshBuilder.Flip(frame.Basis.X), AircraftMeshBuilder.Flip(frame.Basis.Y), AircraftMeshBuilder.Flip(frame.Basis.Z)), AircraftMeshBuilder.Flip(frame.Origin));
        }
    }

    /// <summary>A handle alone, along its Z: what <c>--gripcheck</c> measures the fists against.</summary>
    internal static ArrayMesh LapBarHandleMesh()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, 0, -LapBarHandleLength / 2), new Vector3(0, 0, LapBarHandleLength / 2), HandGrip.LapBar.HandleRadius, new Color(0.1f, 0.1f, 0.11f), 10);
        return s.Build();
    }

    /// <summary>Where that rider's eyes are, node space, from the hip.</summary>
    public static Vector3 LapBarEye => AircraftMeshBuilder.Flip(DriverEye(Vector3.Zero, LapBarRecline));
}
