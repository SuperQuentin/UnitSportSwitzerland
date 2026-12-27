using Godot;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// An airport's control tower from inside (#2642): E at the door at its foot is the lift up to the cab, E at the cab's lift is the way
/// down again. The same for a bot, in the server's own copy (<see cref="TryUse"/>).
/// </summary>
public static class TowerCabs
{
    private const float DoorReach = 2.0f, LiftReach = 1.9f;

    public readonly record struct Ride(bool Up, Vector3 To, float Yaw, Outline Door);

    /// <summary>The airport whose tower a body stands in the cab of, null in none.</summary>
    public static AirportSite? In(Node3D body)
    {
        foreach (var (site, s) in AirfieldLook.Round(body)) if (s.CabAt(body.GlobalPosition + Vector3.Up * 0.5f) >= 0) return site;
        return null;
    }

    /// <summary>What E would do here, null for nothing.</summary>
    public static Ride? At(Node3D body)
    {
        var feet = body.GlobalPosition;
        foreach (var (_, s) in AirfieldLook.Round(body))
            for (int i = 0; i < s.Made.Towers.Count; i++)
            {
                var (at, t) = s.Made.Towers[i];
                var tower = s.GlobalTransform * at;
                var door = s.GlobalTransform * s.Made.TowerDoors[i];
                var (lift, box) = AirfieldModels.CabLift(t);
                var before = tower * (lift + new Vector3(0, 0.05f, -box.Z / 2 - 0.75f));
                if (s.CabAt(feet + Vector3.Up * 0.5f) == i)
                    return feet.DistanceTo(before) < LiftReach ? new(false, door * new Vector3(0, 0.15f, -1.1f), Facing(door.Basis),
                        Outline.Box(s, at * new Transform3D(Basis.Identity, lift + new Vector3(0, 1.02f, -box.Z / 2)), new(1.0f, 2.04f, 0.1f))) : null;
                if (feet.DistanceTo(door.Origin) < DoorReach && (door.AffineInverse() * feet).Z < 0.4f) return new(true, before, Facing(tower.Basis),
                    Outline.Box(s, s.Made.TowerDoors[i] * new Transform3D(Basis.Identity, new(0, 1.02f, -0.11f)), new(1.1f, 2.08f, 0.12f)));
            }
        return null;
    }

    /// <summary>The body's yaw to look along a frame's -Z.</summary>
    private static float Facing(Basis b) => Mathf.Atan2(b.Z.X, b.Z.Z);

    public static bool TryUse(FootPlayer player)
    {
        if (At(player) is not { } ride) return false;
        player.RideLiftTo(ride.To, ride.Yaw);
        return true;
    }

    /// <summary>The prompt bar's row and what it outlines: the door, the lift's.</summary>
    public static Interaction? InteractionFor(FootPlayer player) => player is { Ride: RideKind.OnFoot, Indoors: false } && At(player) is { } ride
        ? new(ride.Up ? "Go up the tower" : "Go down", ride.Door, InBar: true) : null;

    /// <summary>For the checks: where one stands before the door of an airport's tower, and what it looks at.</summary>
    public static (Vector3 At, float Yaw)? Door(string code)
    {
        if (AirfieldLook.Instance?.For(code) is not { Complete: true } s || s.Made.TowerDoors.Count == 0) return null;
        var door = s.GlobalTransform * s.Made.TowerDoors[0];
        return (door * new Vector3(0, 0.15f, -1.3f), Facing(door.Basis) + Mathf.Pi);
    }
}
