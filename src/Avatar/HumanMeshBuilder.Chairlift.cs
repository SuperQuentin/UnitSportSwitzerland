using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// A chairlift's rider (#3383): legs hanging and hands on the thighs with the bar up, then feet on the footrest and both fists
/// on the bar's upright handles. With the bar down it is <see cref="PoseLapBar"/>'s pose, so the handles are
/// <see cref="LapBarHandles"/> and <c>--gripcheck</c>'s lap bar rows measure them.
/// </summary>
public static partial class HumanMeshBuilder
{
    private static readonly Vector3 ChairHand = new(0.13f, 0.13f, 0.27f), BarHand = new(0.17f, 0.30f, 0.21f);
    private static readonly Vector3 ChairFoot = new(0.11f, -0.50f, 0.44f), BarFoot = new(0.13f, LapBarFloor + 0.05f, 0.56f);

    /// <summary>The rider round the hip at the origin (node space, -Z forward); <paramref name="reach"/> 0 with the bar up, 1 holding it.</summary>
    public static void PoseChairlift(SkinnedFigure figure, float reach)
    {
        Vector3 hand = ChairHand.Lerp(BarHand, reach), foot = ChairFoot.Lerp(BarFoot, reach);
        static Vector3 Other(Vector3 v) => v with { X = -v.X };
        PoseRig(figure, PilotRig(LapBarSeat, hand, Other(hand), foot, Other(foot)), Vector3.Zero, tuck: SeatTuck);
    }

    /// <summary>Between the soles of that rider, node space: where the skis or the board hang.</summary>
    public static Vector3 ChairliftSoles(float reach) => AircraftMeshBuilder.Flip(ChairFoot.Lerp(BarFoot, reach) with { X = 0 }) + new Vector3(0, -0.075f, 0);
}
