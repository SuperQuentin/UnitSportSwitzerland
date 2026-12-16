namespace UnitSport.World;

/// <summary>
/// One trip of a bus line's repeated hour (#2064): when it is due at each of its line's stops, seconds into the pattern
/// (<see cref="BusTimetable.Period"/>; a trip that runs past the hour has times past it). <see cref="Arrive"/>[i] ≤
/// <see cref="Depart"/>[i] ≤ <see cref="Arrive"/>[i + 1], one entry per stop of the line, in route order.
/// </summary>
public sealed record BusTrip(double[] Arrive, double[] Depart)
{
    public double Start => Arrive[0];
    public double End => Depart[^1];
}

/// <summary>One trip running now: which (its index in the pattern) and which repeat of the hour (the same on every peer).</summary>
public readonly record struct BusRun(int Trip, long Repeat)
{
    /// <summary>A key for the trip that every client computes alike from the shared clock.</summary>
    public long Key => Repeat * 4096 + Trip;

    /// <summary>The run a <see cref="Key"/> names; a repeat before the timetable's origin gives a negative key, decoded by floor.</summary>
    public static BusRun FromKey(long key)
    {
        long repeat = key >= 0 ? key / 4096 : -((-key + 4095) / 4096);
        return new BusRun((int)(key - repeat * 4096), repeat);
    }
}

/// <summary>Where a trip should be at a moment: metres along its route, the stop it stands at (-1 between stops) and the next.</summary>
public readonly record struct BusPlace(double Distance, int AtStop, int NextStop, double Speed);

/// <summary>
/// The timetable of one bus line (#2064): its stops along the route (m) and one hour of trips repeated every
/// <see cref="Period"/> s. Pure: it answers from the times alone which trips run at a moment and where each should be, driving
/// between its stops as a bus does (pulls away at <see cref="Accel"/>, cruises, brakes at <see cref="Brake"/> to stand at the next
/// stop on time). It knows nothing of the traffic around it (#2062: the same answers on the server later), only the clock it is
/// asked at: the server-owned simulation clock (<c>Net.ClockSync.SimNow</c>), so every client finds a trip in the same place.
/// Docs: <c>docs/notes/world/traffic-buses.md</c>.
/// </summary>
public sealed class BusTimetable
{
    public const double Accel = 1.0, Brake = 1.2;

    /// <summary>The trips' pattern repeats this often (s): one hour (#72, the Taktfahrplan).</summary>
    public readonly double Period;

    /// <summary>Each stop's distance along the route (m), increasing; the first is the start, the last the terminus.</summary>
    public readonly double[] StopAt;

    public readonly IReadOnlyList<BusTrip> Trips;

    public BusTimetable(double[] stopAt, IReadOnlyList<BusTrip> trips, double period = 3600)
    {
        if (stopAt.Length < 2) throw new ArgumentException("a line needs two stops", nameof(stopAt));
        for (int i = 1; i < stopAt.Length; i++)
            if (stopAt[i] < stopAt[i - 1]) throw new ArgumentException($"stop {i} lies before stop {i - 1}", nameof(stopAt));
        foreach (var t in trips)
        {
            if (t.Arrive.Length != stopAt.Length || t.Depart.Length != stopAt.Length)
                throw new ArgumentException("a trip needs a time at every stop", nameof(trips));
            for (int i = 0; i < stopAt.Length; i++)
                if (t.Depart[i] < t.Arrive[i] || i > 0 && t.Arrive[i] < t.Depart[i - 1])
                    throw new ArgumentException($"a trip's times go back at stop {i}", nameof(trips));
        }
        StopAt = stopAt;
        Trips = trips;
        Period = period;
    }

    /// <summary>The route's length to its terminus (m).</summary>
    public double Length => StopAt[^1];

    /// <summary>When <paramref name="run"/> is due to arrive at stop <paramref name="stop"/> (clock seconds).</summary>
    public double ArriveAt(BusRun run, int stop) => Trips[run.Trip].Arrive[stop] + run.Repeat * Period;

    /// <summary>When <paramref name="run"/> is due to leave stop <paramref name="stop"/> (clock seconds).</summary>
    public double DepartAt(BusRun run, int stop) => Trips[run.Trip].Depart[stop] + run.Repeat * Period;

    /// <summary>
    /// Every trip that runs at <paramref name="now"/> (clock seconds), from its arrival at its first stop to its departure from the
    /// last, into <paramref name="into"/> (cleared first; no allocation).
    /// </summary>
    public void Running(double now, List<BusRun> into)
    {
        into.Clear();
        for (int j = 0; j < Trips.Count; j++)
        {
            var trip = Trips[j];
            long first = (long)Math.Ceiling((now - trip.End) / Period), last = (long)Math.Floor((now - trip.Start) / Period);
            for (long n = first; n <= last; n++) into.Add(new BusRun(j, n));
        }
    }

    /// <summary>Where <paramref name="run"/> should be at <paramref name="now"/>: at its first stop before it starts, at the terminus after.</summary>
    public BusPlace Where(BusRun run, double now)
    {
        var trip = Trips[run.Trip];
        double t = now - run.Repeat * Period;
        int stops = StopAt.Length;
        if (t <= trip.Depart[0]) return new BusPlace(StopAt[0], 0, 1, 0);
        for (int i = 0; i + 1 < stops; i++)
        {
            if (t <= trip.Depart[i]) return new BusPlace(StopAt[i], i, Math.Min(i + 1, stops - 1), 0);
            if (t < trip.Arrive[i + 1])
            {
                var (s, v) = Profile(StopAt[i + 1] - StopAt[i], trip.Arrive[i + 1] - trip.Depart[i], t - trip.Depart[i]);
                return new BusPlace(StopAt[i] + s, -1, i + 1, v);
            }
        }
        return new BusPlace(StopAt[^1], stops - 1, stops - 1, 0);
    }

    /// <summary>
    /// A run of <paramref name="length"/> m from standing to standing in <paramref name="time"/> s: how far it is and how fast it goes
    /// <paramref name="into"/> s after it left. Pulls away at <see cref="Accel"/>, cruises, brakes at <see cref="Brake"/>; where the
    /// time is too short for that, the quickest such run, stretched to fit (the schedule is the schedule).
    /// </summary>
    public static (double Distance, double Speed) Profile(double length, double time, double into)
    {
        if (length <= 0) return (0, 0);
        if (time <= 0 || into >= time) return (length, 0);
        if (into <= 0) return (0, 0);
        double v = Cruise(length, time), scale = 1;
        const double k = 0.5 / Accel + 0.5 / Brake;
        double fastest = 2 * Math.Sqrt(length * k);   // the quickest run's time: v = sqrt(L / k), ta + tb = 2 k v
        if (double.IsNaN(v))
        {
            v = Math.Sqrt(length / k);
            scale = fastest / time;   // play the quickest run slowed to the time given
        }
        double tau = into * scale, total = time * scale;
        double ta = v / Accel, tb = v / Brake, tc = total - ta - tb;
        double s;
        if (tau < ta) s = 0.5 * Accel * tau * tau;
        else if (tau < ta + tc) s = 0.5 * Accel * ta * ta + v * (tau - ta);
        else { double left = total - tau; s = length - 0.5 * Brake * left * left; }
        double speed = tau < ta ? Accel * tau : tau < ta + tc ? v : Brake * (total - tau);
        return (Math.Clamp(s, 0, length), speed * scale);
    }

    /// <summary>
    /// The cruising speed of a run of <paramref name="length"/> m in <paramref name="time"/> s from standing to standing (accelerating
    /// and braking as in <see cref="Profile"/>); NaN where the time is too short for any.
    /// </summary>
    public static double Cruise(double length, double time)
    {
        const double k = 0.5 / Accel + 0.5 / Brake;
        double disc = time * time - 4 * k * length;
        return disc < 0 ? double.NaN : (time - Math.Sqrt(disc)) / (2 * k);
    }
}

/// <summary>
/// How a timetabled bus keeps to its times (#2064), apart from the traffic it drives in: pure, the same driver on every peer
/// (and on the server later, #2062).
/// <list type="bullet">
/// <item>Early: it stands at its stop until it is due to leave (each stop is a timing point).</item>
/// <item>Late: its stop takes only <see cref="MinDwell"/>, and it drives up to the speed limit, never above.</item>
/// <item>Far behind while nobody sees it: it is put where its schedule says (<see cref="SnapLate"/>).</item>
/// <item>At the terminus it stands <see cref="TerminusStand"/>, then goes.</item>
/// </list>
/// </summary>
public static class BusPacing
{
    /// <summary>Its doors are open at least this long at a stop (s): late, it leaves after this.</summary>
    public const double MinDwell = 8;

    /// <summary>It stands this long at the terminus before it is dropped (s).</summary>
    public const double TerminusStand = 20;

    /// <summary>Later than this while nobody can see it, it is put where its schedule says (s).</summary>
    public const double SnapLate = 60;

    /// <summary>It never crawls slower than this between stops for being early (m/s): early, it waits at the next stop instead.</summary>
    public const double MinCruise = 5;

    /// <summary>Whether a bus standing at a stop for <paramref name="standing"/> s may leave at <paramref name="now"/> (due to at <paramref name="due"/>).</summary>
    public static bool MayLeave(double now, double due, double standing, double minDwell = MinDwell) => standing >= minDwell && now >= due;

    /// <summary>
    /// The speed a bus aims to cruise at (m/s) with <paramref name="remaining"/> m to its next stop, due there in
    /// <paramref name="timeLeft"/> s: what gets it there on time from standing, at least <see cref="MinCruise"/>, at most the
    /// <paramref name="limit"/>; the limit when it is late (or due now).
    /// </summary>
    public static double Pace(double remaining, double timeLeft, double limit)
    {
        if (remaining <= 0) return limit;
        if (timeLeft <= 0) return limit;
        double v = BusTimetable.Cruise(remaining, timeLeft);
        if (double.IsNaN(v)) return limit;
        return Math.Clamp(v, Math.Min(MinCruise, limit), limit);
    }

    /// <summary>Whether a bus <paramref name="late"/> s behind its schedule, <paramref name="seen"/> or not, is put where its schedule says.</summary>
    public static bool Snaps(double late, bool seen) => late > SnapLate && !seen;
}

/// <summary>
/// When a line runs (#2064, the user's decision): the trips' spacing is the timetable's (the simulation clock's repeated hour), but
/// its service follows the sky's hour (<c>WorldClock</c>): none between the last departure and the first, every other trip at
/// night. The baked data holds one daytime hour, so every line keeps the same hours until the data carries its own. Pure: every
/// peer (and #2071's stop displays) asks with the sky's hour at a run's start and gets the same answer.
/// </summary>
public static class BusService
{
    /// <summary>The first and last departures (sky hours; past 24 the night after midnight): 05:30 to 00:30, a Swiss town line's day.</summary>
    public const double FirstHour = 5.5, LastHour = 24.5;

    /// <summary>The night service (sky hours): from 20:30 to 06:30 every other trip runs.</summary>
    public const double NightFrom = 20.5, NightTo = 6.5;

    /// <summary>A line's first and last departure (sky hours, <see cref="LastHour"/> past 24 after midnight), for the paper timetable ("05:30-00:30").</summary>
    public static (double First, double Last) Hours(string lineId) => (FirstHour, LastHour);

    /// <summary>Whether the line is in service at <paramref name="skyHour"/> (0-24).</summary>
    public static bool InService(double skyHour)
    {
        double h = ((skyHour % 24) + 24) % 24;
        // the service day runs from FirstHour to LastHour, LastHour past midnight
        return h >= FirstHour || h < LastHour - 24;
    }

    /// <summary>Whether <paramref name="skyHour"/> is in the night service.</summary>
    public static bool Night(double skyHour)
    {
        double h = ((skyHour % 24) + 24) % 24;
        return h >= NightFrom || h < NightTo;
    }

    /// <summary>
    /// Whether trip <paramref name="trip"/> (its index in the line's hour, in departure order) runs when it starts at
    /// <paramref name="skyHour"/>: in service, and at night only the even ones (half the trips, evenly spaced).
    /// </summary>
    public static bool Runs(int trip, double skyHour) => InService(skyHour) && (!Night(skyHour) || trip % 2 == 0);

    /// <summary>The interval between a pattern's trips (s): the period over its trips, twice that at night.</summary>
    public static double Interval(int tripsInPeriod, double period, bool night) =>
        tripsInPeriod <= 0 ? double.PositiveInfinity : period / tripsInPeriod * (night ? 2 : 1);
}
