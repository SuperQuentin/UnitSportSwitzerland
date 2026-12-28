using Godot;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Guards;

// Plain C# (linked into the unit tests).

/// <summary>Why a guard comes.</summary>
public enum GuardReason : byte { None, Weapon, NoPass, Apron }

/// <summary>What a guard says. Added at the end only: on the wire.</summary>
public enum GuardLine : byte { Weapon, NoPass, Apron, Follow, Wait, Thanks, Out, GiveUp }

/// <summary>What the guards know of somebody at an airport.</summary>
/// <param name="Inside">In the building, or the apron: a weapon in the street is not the airport's.</param>
/// <param name="Pass">Checked in, flying or just arrived.</param>
/// <param name="Boarded">A gate has read the pass, or the aircraft brought them.</param>
/// <param name="Crew">Came in an aircraft of their own.</param>
public readonly record struct GuardSubject(PassengerPlace Place, bool Inside, bool Armed, bool Pass, bool Boarded, bool Crew);

/// <summary>
/// The airport's guards (#2935): soft in every case. They come, say it, lead the way out, and leave alone who does not follow.
/// Nobody is ever stopped, moved or shut in.
/// </summary>
public static class GuardRules
{
    /// <summary>How far staff sees somebody, in the building and across the apron, metres; and how long it takes to notice, seconds.</summary>
    public const float SightM = 25, ApronSightM = 70;
    public const double NoticeSeconds = 1.5;
    /// <summary>A guard comes round the corner, no further off than this, metres of way.</summary>
    public const float ComesFromM = 60, NearestM = 14;
    /// <summary>After a guard has gone: quiet for this long, and for longer when they gave up, seconds.</summary>
    public const double Quiet = 45, QuietGivenUp = 240;
    /// <summary>And when they never got to say a word, seconds.</summary>
    public const double QuietUnsaid = 8;

    public static GuardReason Reason(in GuardSubject s)
    {
        if (s.Place is PassengerPlace.Unknown or PassengerPlace.Away or PassengerPlace.Aboard) return GuardReason.None;
        if (s.Armed && s.Inside) return GuardReason.Weapon;
        if (s.Crew) return GuardReason.None;
        return s.Place switch
        {
            PassengerPlace.Airside when !s.Pass => GuardReason.NoPass,
            PassengerPlace.Apron when !s.Boarded => GuardReason.Apron,
            _ => GuardReason.None,
        };
    }

    public static GuardLine LineOf(GuardReason r) => r switch { GuardReason.Weapon => GuardLine.Weapon, GuardReason.Apron => GuardLine.Apron, _ => GuardLine.NoPass };

    public static string Say(GuardLine l) => l switch
    {
        GuardLine.Weapon => "Put that away, please.",
        GuardLine.NoPass => "Hello. This area is for passengers with a boarding pass.",
        GuardLine.Apron => "Hello. The apron is not a place to walk.",
        GuardLine.Follow => "Follow me, please. I'll show you the way out.",
        GuardLine.Wait => "This way, please.",
        GuardLine.Thanks => "Thank you. Have a good day.",
        GuardLine.Out => "Here we are. A ticket and a pass are free at any check-in desk.",
        _ => "Well, I have told you. Find your own way out, please.",
    };

    // ---- who sees, and the ways -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Where staff stands that calls a guard at a moment, by the clock the flights' times are in: a counter without anybody sees nothing (#3224).
    /// Without a timetable the controls and the counters open all day.
    /// </summary>
    public static IEnumerable<TerminalAnchor> Eyes(TerminalPlan plan, IReadOnlyList<CrowdFlight>? flights, int t = 0) => plan.Anchors.Where(a => flights != null
        ? StaffHours.There(plan, a, flights, t)
        : a.Kind is AnchorKind.Lane or AnchorKind.PassportBooth or AnchorKind.InfoDesk or AnchorKind.TicketDesk or AnchorKind.RentalDesk);

    /// <summary>Whether any staff sees a place: in the building by a free line, on the apron from the doors to it.</summary>
    public static bool Seen(TerminalPlan plan, TerminalWalk walk, IEnumerable<TerminalAnchor> eyes, int level, Vector2 at, bool outside)
    {
        if (outside) return ApronDoor(plan, at) is { } d && d.At.DistanceTo(at) < ApronSightM;
        foreach (var e in eyes)
            if (e.Level == level && e.At.DistanceSquaredTo(at) < SightM * SightM && walk.Sees(level, e.Frame.Out(new Vector2(0, e.D / 2 + 0.6f)), at)) return true;
        return false;
    }

    /// <summary>The nearest door to the apron, on the floor that is on its ground, with a straight way to somebody out there; null when the building is between.</summary>
    public static TerminalDoor? ApronDoor(TerminalPlan plan, Vector2 at)
    {
        TerminalDoor? best = null;
        float near = float.MaxValue;
        foreach (var d in plan.Doors)
        {
            if (d.To != TerminalDoor.Outside || d.Level != plan.ApronLevel || d.Kind is not (DoorKind.Apron or DoorKind.Gate or DoorKind.Staff)) continue;
            float far = d.At.DistanceTo(at);
            if (far >= near || !Clear(plan, d.At + d.Out, at)) continue;
            (best, near) = (d, far);
        }
        return best;
    }

    private static bool Clear(TerminalPlan plan, Vector2 a, Vector2 b)
    {
        int n = Math.Max(1, (int)(a.DistanceTo(b) / 2));
        for (int i = 0; i <= n; i++) if (plan.Outline.Contains(a.Lerp(b, i / (float)n))) return false;
        return true;
    }

    private static Vector3 At3(TerminalPlan plan, int level, Vector2 at) => new(at.X, plan.Levels[level].Y, at.Y);

    /// <summary>
    /// The way a guard takes to somebody, points of the building's frame, its last <see cref="ComesFromM"/> metres: from the security
    /// lanes, or on the apron out by the door they are seen from. Empty when there is none. For a worker thread.
    /// </summary>
    public static List<Vector3> Coming(TerminalPlan plan, TerminalWalk walk, int level, Vector3 to, bool outside)
    {
        var flat = new Vector2(to.X, to.Z);
        if (outside)
        {
            if (ApronDoor(plan, flat) is not { } d) return [];
            return [At3(plan, 0, d.At - d.Out * 1.1f), At3(plan, 0, d.At + d.Out), to];
        }
        var post = plan.Anchors.Where(a => a.Kind == AnchorKind.Lane).OrderBy(a => a.At.DistanceSquaredTo(flat) + (a.Level == level ? 0 : 1e6f)).FirstOrDefault();
        var starts = new List<(int Level, Vector2 At)>();
        // past the arch, where its guard stands, then before it, then the street
        if (post != null) foreach (float z in new[] { 1.6f, -2.6f }) starts.Add((post.Level, post.Frame.Out(new Vector2(TerminalFootprint.ArchX(post), z))));
        foreach (var e in plan.Doors.Where(x => x.Kind == DoorKind.Entrance).OrderBy(x => x.At.DistanceSquaredTo(flat)).Take(1)) starts.Add((e.Level, e.At - e.Out * 1.1f));
        List<Vector3> best = [];
        foreach (var s in starts)
        {
            var way = walk.From(s.Level, s.At, staff: true).Path(level, flat).Select(p => At3(plan, p.Level, p.At)).ToList();
            if (way.Count > 0 && (best.Count == 0 || Length(way) < Length(best))) best = way;
            if (best.Count > 0 && Length(best) < ComesFromM) break;
        }
        return Last(best, ComesFromM);
    }

    /// <summary>
    /// The way out to the street from where a guard stands, as anybody without a flight goes; from the apron in by its door first.
    /// Empty when there is none. For a worker thread.
    /// </summary>
    public static List<Vector3> Out(TerminalPlan plan, TerminalWalk walk, int level, Vector3 from, bool outside)
    {
        var way = new List<Vector3> { from };
        var flat = new Vector2(from.X, from.Z);
        if (outside)
        {
            if (ApronDoor(plan, flat) is not { } d) return [];
            (level, flat) = (0, d.At - d.Out * 1.1f);
            way.Add(At3(plan, 0, d.At + d.Out));
        }
        var field = walk.From(level, flat);
        var round = Street(plan, field);
        // back through the nearest arch, as only a guard takes one: the hall is right behind it
        static Vector2 Arch(TerminalAnchor a, float z) => a.Frame.Out(new Vector2(TerminalFootprint.ArchX(a), z));
        var (lane, far) = plan.Anchors.Where(a => a.Kind == AnchorKind.Lane).Select(a => (Lane: a, Far: field.To(a.Level, Arch(a, 1.6f)))).Where(a => float.IsFinite(a.Far)).OrderBy(a => a.Far).FirstOrDefault();
        if (lane != null && (round.Count == 0 || far < ToLandside(plan, round)))
        {
            var back = field.Path(lane.Level, Arch(lane, 1.6f)).Select(p => At3(plan, p.Level, p.At)).ToList();
            var on = Street(plan, walk.From(lane.Level, Arch(lane, -2.6f)));
            back.Add(At3(plan, lane.Level, Arch(lane, 1.6f)));
            back.Add(At3(plan, lane.Level, Arch(lane, -2.6f)));
            back.AddRange(on);
            if (on.Count > 0) round = back;
        }
        if (round.Count == 0) return [];
        way.AddRange(round);
        return way;
    }

    /// <summary>How much of a way is still behind security, metres.</summary>
    public static float ToLandside(TerminalPlan plan, List<Vector3> way)
    {
        float sum = 0;
        for (int i = 1; i < way.Count; i++)
        {
            if (PassengerRules.PlaceIn(plan, AirportLevel(plan, way[i].Y), new Vector2(way[i].X, way[i].Z)) == PassengerPlace.Landside) break;
            sum += way[i].DistanceTo(way[i - 1]);
        }
        return sum;
    }

    private static int AirportLevel(TerminalPlan plan, float y) => Enumerable.Range(0, plan.Levels.Count).MinBy(i => Math.Abs(plan.Levels[i].Y - y));

    /// <summary>Out of the nearest door to the street; empty when none can be reached.</summary>
    private static List<Vector3> Street(TerminalPlan plan, TerminalWalk.Field field)
    {
        var exit = plan.Doors.Where(d => d.Kind == DoorKind.Entrance).Select(d => (Door: d, Far: field.To(d.Level, d.At - d.Out * 1.1f))).Where(d => float.IsFinite(d.Far)).OrderBy(d => d.Far).FirstOrDefault().Door;
        if (exit == null) return [];
        return [.. field.Path(exit.Level, exit.At - exit.Out * 1.1f).Select(p => At3(plan, p.Level, p.At)), At3(plan, exit.Level, exit.At + exit.Out * 2.5f)];
    }

    public static float Length(IReadOnlyList<Vector3> way)
    {
        float sum = 0;
        for (int i = 1; i < way.Count; i++) sum += way[i].DistanceTo(way[i - 1]);
        return sum;
    }

    /// <summary>The last metres of a way.</summary>
    public static List<Vector3> Last(List<Vector3> way, float metres)
    {
        for (int i = way.Count - 1; i > 0; i--)
        {
            float leg = way[i].DistanceTo(way[i - 1]);
            if (leg < metres) { metres -= leg; continue; }
            return [way[i] + (way[i - 1] - way[i]) * (metres / Math.Max(leg, 1e-3f)), .. way.Skip(i)];
        }
        return way;
    }
}
