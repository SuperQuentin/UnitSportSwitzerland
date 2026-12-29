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
    /// spot. With <paramref name="ground"/> a drag lift's station stands on the terrain, which its cable does not tell.
    /// </summary>
    public static Transform3D Frame(this LiftStationPlan plan, WorldOrigin origin, IWorldGround? ground = null)
    {
        var here = plan.InWorld(new LiftSpot(0, 0, 0, 0, 1));
        var there = plan.InWorld(new LiftSpot(0, 10, 0, 0, 1));
        var at = origin.ToWorld(here.E, here.N, here.Alt);
        var up = (origin.ToWorld(there.E, there.N, there.Alt) - at) with { Y = 0 };
        up = up.LengthSquared() < 1e-6f ? Vector3.Forward : up.Normalized();
        if (!plan.Line.Cabin && plan.Line.Kind != RopewayKind.Chair && ground != null && ground.TryGetHeight(at, out float height))
            at.Y = height;
        return new Transform3D(new Basis(up.Cross(Vector3.Up), Vector3.Up, -up), at);
    }

    /// <summary>A spot in the station's own axes.</summary>
    public static Vector3 Local(this in LiftSpot spot) => new(spot.Right, spot.Y, -spot.Up);

    /// <summary>A spot standing in the world, -z the way it faces.</summary>
    public static Transform3D World(this in Transform3D frame, in LiftSpot spot) =>
        frame * new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-spot.FaceRight, spot.FaceUp)), spot.Local());

    /// <summary>A world point in the station's frame, facing up the line.</summary>
    public static LiftSpot Spot(this in Transform3D frame, Vector3 world)
    {
        var local = frame.AffineInverse() * world;
        return new LiftSpot(local.X, -local.Z, local.Y, 0, 1);
    }
}
