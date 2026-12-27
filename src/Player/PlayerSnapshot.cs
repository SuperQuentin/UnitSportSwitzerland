using Godot;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// Every player in the tree (the local one, remote copies, race NPCs) with where it is and how it
/// moves, taken once per physics tick and shared by every caller that tick (#221). Replaces a
/// <c>GetNodesInGroup(FootPlayer.Group)</c> scan (a new Godot array, plus LINQ) per caller per tick:
/// traffic, combat, and later the slipstream and overlap checks of every rider. Since #2355 it reads
/// <see cref="FootPlayer.InTree"/> and asks Godot for no array at all.
/// </summary>
public static class PlayerSnapshot
{
    /// <summary>One player as it stood when the tick's snapshot was taken.</summary>
    /// <param name="Vel"><see cref="FootPlayer.WorldVelocity"/>: a remote's replicated velocity.</param>
    public readonly record struct Sample(FootPlayer Player, Vector3 Pos, Vector3 Vel, RideKind Ride);

    private static List<Sample> _samples = new();
    private static ulong _tick = ulong.MaxValue;

    /// <summary>The origin moved (#185): the next caller takes positions in the new world space.</summary>
    public static void Forget() => _tick = ulong.MaxValue;

    /// <summary>
    /// This physics tick's players. Built by the first caller of the tick, so positions are those
    /// at that moment: a player stepped later in the same tick shows where it was (one tick, at
    /// most). Read it from physics code only; never keep the list past the call. Who was freed since
    /// (a peer left between two ticks) is not in it (#3050).
    /// </summary>
    public static List<Sample> Of(SceneTree tree)
    {
        ulong tick = Engine.GetPhysicsFrames();
        if (tick == _tick) return _samples = SharedLists.Without(_samples, Freed);
        _tick = tick;
        _samples.Clear();
        // FootPlayer's own list, not GetNodesInGroup: no Godot array or interop walk per tick (#2355)
        foreach (var p in FootPlayer.InTree)
            if (GodotObject.IsInstanceValid(p))
                _samples.Add(new Sample(p, p.GlobalPosition, p.WorldVelocity, p.Ride));
        return _samples;
    }

    private static readonly Predicate<Sample> Freed = s => !GodotObject.IsInstanceValid(s.Player);
}
