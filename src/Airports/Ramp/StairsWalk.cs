using Godot;
using UnitSport.Avatar;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// Straight up an aircraft's stairs, for who does not look where they go (a bot, a check; #3183). In the stairs' own frame: the ground at 0, the
/// foot at +Z, the aircraft at −Z. Who was pushed off their line at the foot walked on beside the truck and ended under the aircraft; from there
/// it is out to the side, back along the truck and up again.
/// </summary>
public static class StairsWalk
{
    /// <summary>Where one stands before the first step.</summary>
    public static readonly Vector3 Before = new(0, 0, -AirstairsLayout.FootZ + 1.2f);

    private const float Line = 0.35f, Clear = AirstairsLayout.HalfWidth + 0.6f, Ahead = 1.2f;

    /// <summary>Where to walk to from a place, on the level.</summary>
    public static Vector3 Goal(Vector3 at)
    {
        float aside = MathF.Abs(at.X);
        const float foot = -AirstairsLayout.FootZ;
        if (OnThem(at) || at.Z >= foot && aside < Line) return new Vector3(0, 0, MathF.Max(-AirstairsLayout.LipZ - Ahead, at.Z - Ahead));
        if (at.Z >= foot + 0.5f) return Before;
        float side = at.X < 0 ? -1 : 1;
        // (what is ahead of the cab, or the bus's side, is left before going back along it)
        return new Vector3(side * Clear, 0, aside < Clear - 0.15f ? at.Z : Before.Z);
    }

    /// <summary>On the flight, the platform or past it in the door: as high as the lowest stairs are there, and between the rails.</summary>
    public static bool OnThem(Vector3 at) =>
        at.Z < -AirstairsLayout.FootZ && MathF.Abs(at.X) < AirstairsLayout.PlatformHalfWidth && at.Y > AirstairsLayout.FloorAt(AirstairsLayout.MinHeight, -at.Z) - 0.35f;
}
