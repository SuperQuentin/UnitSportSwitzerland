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

    /// <summary>
    /// A timetabled trip's driver (#76 T3): toward the next stop's board on the braking curve (<see cref="StopBrake"/>), the
    /// cab's target above; standing there, the doors opened, shut again once the departure time has come and they stood open
    /// <see cref="MinDoorsOpen"/> s, then off; at the terminus the doors opened ends it. Its route is the trip's
    /// (<see cref="PlayerTrainTrips.Take"/> set it). Without a trip it holds the cab's target as <see cref="Step"/>.
    /// </summary>
    public static Func<RideInput> Service(FootPlayer me) => () => ServiceStep(me);

    /// <summary>The deceleration the service driver plans its stops on (m/s²): under the rating's smooth limit, room for the air.</summary>
    public const float StopBrake = 0.6f;
    /// <summary>The least the doors stand open at a stop (s).</summary>
    public const double MinDoorsOpen = 15;
    /// <summary>
    /// Pacing to the arrival: the speed the distance needs in the time left (to <see cref="PaceSlack"/> s before it), times
    /// <see cref="PaceAbove"/> for the start and the stop, never under <see cref="PaceLeast"/> m/s.
    /// </summary>
    private const float PaceAbove = 1.25f, PaceLeast = 4f;
    private const double PaceSlack = 5;
    /// <summary>The seconds the brake lags at the end of a stop: the room to the board shrinks by the speed times this.</summary>
    private const float BrakeLead = 0.6f;

    public static RideInput ServiceStep(FootPlayer me)
    {
        if (me.Trips.Current is not { } run || me.TrainState is not { Dynamics: var d, Target: var cabTarget }) return Step(me);
        float v = Godot.Mathf.Abs(d.Speed);
        double now = World.Traffic.BusClock();
        if (!double.IsNaN(run.StoodAt))
        {
            // standing at the stop: the doors open, then shut at the departure time, then off
            int s = Math.Min(run.Next, run.Plan.Last);
            if (!run.DoorsOpened)
            {
                if (!me.TrainDoorsOpen) { me.TrainDoors(); run.OpenedAt = now; }
                return Hold(d);
            }
            if (me.TrainDoorsOpen)
            {
                if (now >= run.Plan.Depart[s] && now - run.OpenedAt >= MinDoorsOpen) me.TrainDoors();
                return Hold(d);
            }
            if (me.TrainDoorsMoving) return Hold(d);
        }
        // the braking curve to the board, the cab's target above it
        float target = cabTarget;
        if (!float.IsNaN(run.ToBoard))
        {
            // paced to the timetable's arrival (a driver early on a slack timetable runs slower, never waits on the line)
            int next = Math.Min(run.Next, run.Plan.Last);
            double left = run.Plan.Arrive[next] - now - PaceSlack;
            if (left > 1) target = Godot.Mathf.Min(target, Godot.Mathf.Max(PaceLeast, run.ToBoard / (float)left * PaceAbove));
            // the brake's lag: the lever takes time to bite, the room ahead shrinks by what that time runs
            float room = run.ToBoard - 0.5f - v * BrakeLead;
            target = Godot.Mathf.Min(target, room <= 0f ? 0f : Godot.Mathf.Max(0.4f, Godot.Mathf.Sqrt(2f * StopBrake * room)));
            if (room <= 0f && v < 3f) return new RideInput(0f, d.Lever > -1f ? 1f : 0f, 0f, true);
        }
        return StepTo(d, target);
    }

    private static RideInput Hold(TrainDynamics d) => new(0f, d.Lever > -0.6f ? 1f : 0f, 0f, true);

    private static RideInput StepTo(TrainDynamics d, float target)
    {
        float v = Godot.Mathf.Abs(d.Speed);
        float over = v - target;
        if (over < -1f) return new RideInput(d.Lever < 0.75f ? 1f : 0f, 0f, 0f, true);
        if (over > 0.2f) return new RideInput(0f, d.Lever > -Godot.Mathf.Clamp(over / 2f, 0.3f, 1f) ? 1f : 0f, 0f, true);
        return new RideInput(0f, d.Lever > 0f ? 1f : 0f, 0f, true);
    }

    /// <summary>Sets the next facing switch for a scripted driver (a bot's route), as A / D do for a player.</summary>
    public static void Choose(FootPlayer me, World.Rail.RouteChoice choice)
    {
        if (me.TrainState is { Path: { } path }) path.SetChoice(choice);
    }
}
