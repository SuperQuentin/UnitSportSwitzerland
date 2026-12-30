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
    private static readonly Vector3 ChairFoot = new(0.13f, -0.50f, 0.44f), BarFoot = new(0.13f, LapBarFloor + 0.05f, 0.56f);

    /// <summary>Under the ball of a seated foot (<see cref="Boot"/>, its toe a little down): how far down the sole is there, m, and how thick a ski.</summary>
    private const float SoleUnderBall = 0.022f, SoleUnderToe = 0.030f;

    /// <summary>The footrest's top under the middle of the boots with the bar down, from the hip, node space: a ski or a board lies on it, the boots higher by it.</summary>
    public static Vector3 ChairliftRest => AircraftMeshBuilder.Flip(BarFoot with { X = 0 }) + new Vector3(0, -SoleUnderBall, 0.02f);

    private static Vector3 ChairliftFoot(float reach, DragStance feet)
    {
        var foot = ChairFoot.Lerp(feet == DragStance.Walk ? BarFoot : BarFoot + new Vector3(0, SoleUnderToe + SkiThick - SoleUnderBall, 0), reach);
        return feet == DragStance.Board ? foot with { X = 0.25f } : foot;   // in the bindings, the board across
    }

    /// <summary>
    /// The rider round the hip at the origin (node space, -Z forward); <paramref name="reach"/> 0 with the bar up, 1 holding it;
    /// <paramref name="feet"/> what is on them.
    /// </summary>
    public static void PoseChairlift(SkinnedFigure figure, float reach, DragStance feet = DragStance.Walk)
    {
        Vector3 hand = ChairHand.Lerp(BarHand, reach), foot = ChairliftFoot(reach, feet);
        static Vector3 Other(Vector3 v) => v with { X = -v.X };
        PoseRig(figure, PilotRig(LapBarSeat, hand, Other(hand), foot, Other(foot)), Vector3.Zero, tuck: SeatTuck);
    }

    /// <summary>Under that rider's boots, node space: where the skis or the board hang (<see cref="SnowRig.Gear"/>).</summary>
    public static Transform3D ChairliftGear(float reach, bool board) => new(
        board ? new Basis(Vector3.Up, Mathf.Pi / 2) : Basis.Identity,
        AircraftMeshBuilder.Flip(ChairliftFoot(reach, board ? DragStance.Board : DragStance.Skis) with { X = 0 }) + new Vector3(0, -SoleUnderToe - SkiThick, 0.07f));
}
