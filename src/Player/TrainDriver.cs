namespace UnitSport.Player;

/// <summary>
/// The scripted train driver (#71, #837): the intent a bot or a check gives a driven train through
/// <see cref="FootPlayer.RideControls"/>. It holds the target the cab shows (the braking curve to every limit ahead, less
/// 3 km/h): power while well under it, a brake notch by how far over, coasting between; it answers the deadman as a driver
/// working the lever does, and leaves the switches as they are (a route is set with <see cref="Choose"/>).
/// </summary>
public static class TrainDriver
{
    /// <summary>The driver's input for <paramref name="me"/>'s train, read every step.</summary>
    /// <param name="capKmh">The most it drives at (#2135: a check holding 80 km/h), the cab's target under it.</param>
    public static Func<RideInput> Controls(FootPlayer me, float capKmh = float.PositiveInfinity) => () => Step(me, capKmh);

    /// <summary>One step of the driver: the lever moved toward the notch it wants.</summary>
    public static RideInput Step(FootPlayer me, float capKmh = float.PositiveInfinity)
    {
        if (me.TrainState is not { Dynamics: var d, Target: var cabTarget }) return new RideInput(0f, 0f, 0f, false);
        float target = Godot.Mathf.Min(cabTarget, capKmh / 3.6f);
        float v = Godot.Mathf.Abs(d.Speed);
        float over = v - (target - 3f / 3.6f);
        if (over < -1f) return new RideInput(d.Lever < 0.75f ? 1f : 0f, 0f, 0f, true);
        if (over > 0.5f) return new RideInput(0f, d.Lever > -Godot.Mathf.Clamp(over / 2f, 0.45f, 1f) ? 1f : 0f, 0f, true);
        return new RideInput(0f, d.Lever > 0f ? 1f : 0f, 0f, true);
    }

    /// <summary>Sets the next facing switch for a scripted driver (a bot's route), as A / D do for a player.</summary>
    public static void Choose(FootPlayer me, World.Rail.RouteChoice choice)
    {
        if (me.TrainState is { Path: { } path }) path.SetChoice(choice);
    }
}
