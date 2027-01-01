using Godot;
using UnitSport.Core;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A <see cref="LiftStationPlan"/>'s places in this peer's world (#3383): the same on every peer, whatever its origin.
/// Worked out when asked, so nothing has to be kept over an origin shift.
/// </summary>
public static class LiftStationPlace
{
    /// <summary>
    /// The station's frame in the world: x to the right of the way up, y up, -z up the line; <c>frame * Local(spot)</c> is a
    /// spot. A station whose ground the lifts' data does not know stands on <paramref name="ground"/>, when given.
    /// </summary>
    public static Transform3D Frame(this LiftStationPlan plan, WorldOrigin origin, IWorldGround? ground = null)
    {
        var (e, n, alt, _, _) = plan.InWorld(new LiftSpot(0, 0, 0, 0, 1));
        var (e1, n1, alt1, _, _) = plan.InWorld(new LiftSpot(0, 10, 0, 0, 1));
        var at = origin.ToWorld(e, n, alt);
        var up = (origin.ToWorld(e1, n1, alt1) - at) with { Y = 0 };
        up = up.LengthSquared() < 1e-6f ? Vector3.Forward : up.Normalized();
        if (!plan.Line.Grounded(plan.Top) && ground != null && ground.TryGetHeight(at, out float height))
            at.Y = height;
        return new Transform3D(new Basis(up.Cross(Vector3.Up), Vector3.Up, -up), at);
    }

    /// <summary>A spot in the station's own axes.</summary>
    public static Vector3 Local(this in LiftSpot spot) => new(spot.Right, spot.Y, -spot.Up);

    /// <summary>A spot standing in the world, -z the way it faces.</summary>
    public static Transform3D World(this in Transform3D frame, in LiftSpot spot) =>
        frame * new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-spot.FaceRight, spot.FaceUp)), spot.Local());

    /// <summary>
    /// The terrain round a station as its plan asks for it (<see cref="LiftStationPlan.Walks"/>, <see cref="LiftStationPlan.Height"/>): what
    /// stands in a queue or on a way out (pass gates, boards, people) stands at that height, not at the platform's.
    /// </summary>
    public static System.Func<float, float, float> Terrain(this Transform3D frame, IWorldGround ground) =>
        (right, up) => ground.TryGetHeight(frame * new Vector3(right, 0, -up), out float h) ? h - frame.Origin.Y : 0;

    /// <summary>A world point in the station's frame, facing up the line.</summary>
    public static LiftSpot Spot(this in Transform3D frame, Vector3 world)
    {
        var local = frame.AffineInverse() * world;
        return new LiftSpot(local.X, -local.Z, local.Y, 0, 1);
    }
}
