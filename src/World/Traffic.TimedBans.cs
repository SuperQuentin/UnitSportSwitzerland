using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Timed turn bans (#2265, P5c of #2183): OSM's <c>restriction:conditional=no_left_turn @ (Mo-Fr 07:00-09:00)</c>, carried by
/// P5a's <see cref="RoadEndControl.Bans"/>, obeyed by the local civil time where the drivers are (Toronto time in London,
/// <see cref="RulesProfile.Zone"/>). A car choosing its next leg at the approach does not take a banned move while the ban
/// holds, if anything else is left; a car that took it before the ban began finishes it (it is on the junction's path by
/// then). A generated car whose planned way turns there drops its plan and drives on. Rules: docs/notes/world/ontario-driving-rules.md.
/// </summary>
public partial class Traffic
{
    /// <summary>Cars that took another way because a timed ban held at their approach.</summary>
    public int TimedBanTurns { get; private set; }

    /// <summary>Generated cars whose planned way a timed ban closed, so they dropped it.</summary>
    public int TimedBanReplans { get; private set; }

    /// <summary>Test seam: the local time the bans are read at; null = the world clock in the rules' zone.</summary>
    public static Func<DateTime>? LocalNowOverride { get; set; }

    /// <summary>
    /// The local civil time the drivers here read the bans by: the world clock's hour on today's date, in the zone of the rules
    /// they follow (<c>--rules</c> first, then the near leaves' profile).
    /// </summary>
    public DateTime LocalNow()
    {
        if (LocalNowOverride is { } o) return o();
        var profile = World.Rules.PlaceRules.Override is { } id ? RulesProfile.Of(id) : Rules;
        return profile.Zone.ToLocal(Core.SwissTime.ToUtc(SunPath.Today(), WorldClock.CurrentHour));
    }

    /// <summary>The moves a timed ban forbids now on <paramref name="leg"/>'s end; none where it has no bans.</summary>
    private SignalMoves TimedBanned((LaneEdge Edge, bool Forward) leg) =>
        leg.Edge.ControlLeaving(leg.Forward) is { Bans.Count: > 0 } control ? control.BannedAt(LocalNow()) : SignalMoves.None;

    /// <summary>The move <paramref name="option"/> makes leaving <paramref name="leg"/>: its junction path's, else the approach's turn into it.</summary>
    private SignalMoves MoveInto((LaneEdge Edge, bool Forward) leg, (LaneEdge Edge, bool Forward) option)
    {
        if (option.Edge.Path is { } path) return path.Move;
        if ((leg.Forward ? leg.Edge.ApproachAtEnd : leg.Edge.ApproachAtStart) is not var (approach, _)) return SignalMoves.None;
        var end = leg.Forward ? leg.Edge.Points[^1] : leg.Edge.Points[0];
        return TurnOf(approach, WayInto(end, option));
    }

    /// <summary>
    /// <paramref name="options"/> less the moves a timed ban forbids now, where anything is left (a ban never strands a car);
    /// <paramref name="options"/> itself where nothing is banned.
    /// </summary>
    private List<(LaneEdge Edge, bool Forward)> WithoutTimedBans((LaneEdge Edge, bool Forward) leg, List<(LaneEdge Edge, bool Forward)> options, SignalMoves banned)
    {
        if (banned == SignalMoves.None || options.Count < 2) return options;
        var allowed = options.FindAll(o => (MoveInto(leg, o) & banned) == 0);
        if (allowed.Count == 0 || allowed.Count == options.Count) return options;
        TimedBanTurns++;
        return allowed;
    }
}
