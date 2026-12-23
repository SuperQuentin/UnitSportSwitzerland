using System;
using System.Collections.Generic;
using UnitSport.Airports.Bridges;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// The jet bridges as the controller runs them (#424): called once the brakes are set, sent back in good time, and nobody is pushed
/// back before the bridge is out of the way.
/// </summary>
public sealed partial class AirportTraffic
{
    /// <summary>
    /// From the brakes to the bridge, s; from its going back to the pushback, over the time it takes (boarding is over); the longest
    /// somebody in its doorway keeps it, s.
    /// </summary>
    public const double BridgeAfter = 25, BridgeBefore = 150, BridgeWaits = 180;

    /// <summary>How long the bridge of a stand takes to an aircraft's door, s; null without one (<see cref="SiteBridges.Seconds"/>).</summary>
    public Func<string, AirFrame, float?>? BridgeTime { get; init; }
    /// <summary>The stands whose bridge has somebody in the doorway to the aircraft now.</summary>
    public IReadOnlySet<string> InDoorway { get; set; } = new HashSet<string>();

    private void Bridges()
    {
        if (BridgeTime == null) return;
        foreach (var a in _all)
        {
            if (a.Phase != TrafficPhase.Parked) continue;
            a.BridgeTakes ??= BridgeTime(a.Stand.Id, a.Frame) ?? -1;
            if (a.BridgeTakes is not (> 0 and var takes)) continue;
            double now = Seconds(Now);
            var leaves = a.Departure is { } d ? d.Blocks > a.Earliest ? d.Blocks : a.Earliest : DateTime.MaxValue;
            double left = (leaves - Now).TotalSeconds, back = takes + BridgeBefore;
            if (a.Bridge is not { Out: true } to)
            {
                // to the aircraft, unless it is as good as gone. One that stood there before anybody looked has it since then
                if (a.Bridge is { } away && !away.Away(now, takes) || left < back + takes + 60) continue;
                double at = a.Bridge == null ? Seconds(a.Since) + BridgeAfter : now;
                if (at > now) continue;
                a.Bridge = new BridgeOrder(at, true);
                Say(TrafficEventKind.BridgeTo, a, stand: a.Stand.Id);
                continue;
            }
            bool done = a.Departure == null && Now >= a.Since.AddMinutes(a.Kind.Turnaround + 8);
            if (left > back && !done || !to.Docked(now, takes)) continue;
            // somebody steps through the door just now: a moment
            if (InDoorway.Contains(a.Stand.Id) && (a.BridgeHeld ??= Now) is var since && (Now - since).TotalSeconds < BridgeWaits) continue;
            (a.Bridge, a.BridgeHeld) = (new BridgeOrder(now, false), null);
            Say(TrafficEventKind.BridgeBack, a, stand: a.Stand.Id);
        }
    }

    /// <summary>Nothing of a bridge is at it or in its way.</summary>
    private bool BridgeClear(TrafficAircraft a) => a.Bridge is not { } b || b.Away(Seconds(Now), a.BridgeTakes ?? 0);

    /// <summary>A moment as <c>AirTraffic.Clock</c> has it.</summary>
    internal static double Seconds(DateTime at) => (at - DateTime.UnixEpoch).TotalSeconds;
}
