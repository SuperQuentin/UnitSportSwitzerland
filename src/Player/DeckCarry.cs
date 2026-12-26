using Godot;

namespace UnitSport.Player;

/// <summary>
/// How a body aboard a moving deck is carried each frame (<see cref="PlayerDecks.Carry"/>), as pure maths.
/// A walker is carried by the section's motion since the last frame (its own steps happen between frames, so its place in the
/// deck's frame changes); a seated rider (#2235) is put back on its fixed spot in the frame instead: carried frame by frame,
/// each step's float rounding at world coordinates hundreds of metres out stayed in its place, and the spot it published
/// (<c>DeckPos</c>, from which every other peer draws it) walked off the seat, 0.24 m over a 1.3 km bus ride.
/// </summary>
public static class DeckCarry
{
    /// <summary>
    /// Where a body aboard goes this frame, and its place in the section's frame <paramref name="now"/>: on
    /// <paramref name="pinned"/> (a seat, in the frame) when given, else <paramref name="world"/> moved by the frame's motion since
    /// <paramref name="from"/> (null: not carried yet, left where it is).
    /// </summary>
    public static (Vector3 World, Vector3 Local) Place(Transform3D? from, Transform3D now, Vector3 world, Vector3? pinned)
    {
        if (pinned is { } spot) return (now * spot, spot);
        var carried = from is { } f ? now * f.AffineInverse() * world : world;
        return (carried, now.AffineInverse() * carried);
    }
}
