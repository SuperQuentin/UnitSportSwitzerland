using System;
using System.Collections.Generic;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

public enum TrafficPhase : byte { Parked, Approach, GoAround, Rollout, TaxiIn, Push, Starting, TaxiOut, HoldShort, LineUp, TakeOff, Climb }

/// <summary>What its parts do: enough to draw it, light it and hear it.</summary>
[Flags]
public enum TrafficLook : ushort
{
    None = 0, GearDown = 1, Engines = 2, Reverse = 4, Spoilers = 8, Nav = 16, Beacon = 32, Strobe = 64, Landing = 128, DoorsOpen = 256, Airborne = 512,
    /// <summary>The front door: on a remote stand, where stairs go to both; at a gate while the jet bridge is at it (#424).</summary>
    FrontDoor = 1024,
    /// <summary>It has leave to pass the runway's holding position ahead of it, until it is over it: the stop bar there is off.</summary>
    Leave = 2048,
}

/// <summary>An aircraft at an airport, from the approach to the climb (#2606), as <see cref="AirportTraffic"/> runs it.</summary>
public sealed class TrafficAircraft
{
    /// <summary>Its number at this airport, given in order: its name on the wire.</summary>
    public required int Number { get; init; }
    public required AircraftKind Kind { get; init; }
    public required AirFrame Frame { get; init; }
    /// <summary>The flight that brings or brought it, and the one it leaves as; one of them may be unknown.</summary>
    public Flight? Arrival { get; internal set; }
    public Flight? Departure { get; internal set; }
    /// <summary>The flight it is making or getting ready for.</summary>
    public Flight? Flight => (Leaving || Phase == TrafficPhase.Parked) && Departure != null ? Departure : Arrival ?? Departure;
    internal bool Leaving => Phase is >= TrafficPhase.Push;

    /// <summary>The stand it stands on, goes to or comes from.</summary>
    public SiteStand Stand { get; internal set; } = null!;
    public TrafficPhase Phase { get; internal set; }
    /// <summary>The line it follows, null while parked; how far along it is and how fast, m and m/s.</summary>
    public Rail? Rail { get; internal set; }
    public double S { get; internal set; }
    public double V { get; internal set; }
    /// <summary>The runway it lands on or leaves from (its index), and the end it does it over.</summary>
    public int Runway { get; internal set; } = -1;
    public RunwayEnd? End { get; internal set; }
    /// <summary>When it passes the threshold.</summary>
    public DateTime ThresholdAt { get; internal set; }
    /// <summary>The aircraft it stands still for, or null; whether something else is in its way.</summary>
    public TrafficAircraft? WaitsFor { get; internal set; }
    public bool Obstructed { get; internal set; }
    /// <summary>Held so long that it is out of the order: it waits where it is, the others go round it (#2916).</summary>
    public bool Aside { get; internal set; }

    /// <summary>
    /// One that is still on its way from elsewhere with somebody aboard (<c>AirportTraffic.Expect</c>, #2935): it has the runway and a
    /// stand, and is at the beginning of its approach then. Not on anybody's list before.
    /// </summary>
    internal DateTime Enters { get; init; }
    /// <summary>The body it came in, "" for one of this airport's own.</summary>
    internal string Body { get; init; } = "";
    internal bool Coming(DateTime now) => now < Enters;

    /// <summary>Stands for a player who has the runway (<c>AirportTraffic.Ask</c>): on no rail, never drawn.</summary>
    internal bool Visits { get; init; }

    internal int NextStop, Rounds;
    /// <summary>Why it was not cleared to land the last time it asked: what a go-around is told.</summary>
    internal string Refused = "";
    internal bool Cleared, ToldToWait, TaxiGiven, HasClearance;
    /// <summary>On its stand, and its way out is closed: nobody waits for it.</summary>
    internal bool ShutIn;
    internal double Stopped, Blocked, Pace = 1;
    /// <summary>Since when something is in its way; when it next tries to find another.</summary>
    internal DateTime ReadyAt, Since, HeldSince, Retry;
    /// <summary>Not pushed back before this, however late it is: its time on the ground.</summary>
    internal DateTime Earliest;
    /// <summary>What its stand's jet bridge was last told for it, null when nothing (#424); how long that takes, s, −1 without one.</summary>
    public BridgeOrder? Bridge { get; internal set; }
    internal float? BridgeTakes;
    /// <summary>No bridge reaches it on its stand, and stairs have room at its front door (#3154); null until that is looked at.</summary>
    internal bool? FrontStairs;
    internal DateTime? BridgeHeld;
    internal readonly HashSet<int> LetPast = [];

    internal bool Moving => Rail != null;

    public RailPose Pose
    {
        get
        {
            if (Rail != null) return Rail.At(S);
            double h = RailBuilder.Rad(Stand.Heading);
            return new(Stand.At.X - Math.Sin(h) * Frame.Wheelbase, Stand.At.Y - Math.Cos(h) * Frame.Wheelbase, 0, h, 0, 0);
        }
    }

    public Footprint Outline(double margin = 0) => new(Frame, Pose.X, Pose.Y, Pose.Heading, margin);

    /// <summary>The engines' fan speed, 0..1; the flap setting, 0..5 as on the A320's lever.</summary>
    public (double Spool, int Flaps) Power(DateTime now)
    {
        switch (Phase)
        {
            case TrafficPhase.Parked: return (0, 0);
            case TrafficPhase.Push: return (S > 25 ? 0.12 : 0, 0);
            case TrafficPhase.Starting: return (0.22, 1);
            case TrafficPhase.TaxiIn: return (V > 0.3 ? 0.27 : 0.22, S < Rail!.Vacated + 150 ? 3 : 0);
            case TrafficPhase.TaxiOut or TrafficPhase.HoldShort: return (V > 0.3 ? 0.28 : 0.22, 2);
            case TrafficPhase.LineUp: return (0.25, 2);
            case TrafficPhase.TakeOff: return (0.92, 2);
            case TrafficPhase.Climb: return (0.85, Pose.H < 350 ? 2 : Pose.H < 550 ? 1 : 0);
            case TrafficPhase.GoAround: return (Pose.H < 440 ? 0.9 : 0.55, 3);
            case TrafficPhase.Rollout: return (V > 38 ? 0.7 : 0.24, 5);
            default:
                double to = Rail!.Runway - S;
                return (to < 120 ? 0.25 : 0.5, to > 9500 ? 1 : to > 7000 ? 2 : to > 5000 ? 3 : 5);
        }
    }

    public TrafficLook Look(DateTime now)
    {
        var l = TrafficLook.None;
        if (Rail != null && NextStop > 0 && Rail.Stops[NextStop - 1] is { Kind: StopKind.Cross or StopKind.EnterRunway } given && S < given.S + Frame.Wheelbase + 10) l |= TrafficLook.Leave;
        var pose = Pose;
        bool air = pose.H > 0.05 || Phase is TrafficPhase.Approach or TrafficPhase.GoAround;
        if (air) l |= TrafficLook.Airborne;
        bool up = Phase == TrafficPhase.Climb && pose.H > 35 || Phase == TrafficPhase.GoAround && pose.H > 200 && Rail!.Runway - S > 7500
            || Phase == TrafficPhase.Approach && Rail!.Runway - S > 7500;
        if (!up) l |= TrafficLook.GearDown;
        if (Phase != TrafficPhase.Parked && !(Phase == TrafficPhase.Push && S < 25)) l |= TrafficLook.Engines;
        if (Phase == TrafficPhase.Rollout) l |= (V > 38 ? TrafficLook.Reverse : 0) | (V > 15 ? TrafficLook.Spoilers : 0);
        bool soon = Departure != null && now > Departure.Blocks.AddMinutes(-20);
        if (Phase != TrafficPhase.Parked || soon) l |= TrafficLook.Nav;
        if (Phase != TrafficPhase.Parked || Departure != null && now > Departure.Blocks.AddMinutes(-1)) l |= TrafficLook.Beacon;
        if (air || Phase is TrafficPhase.Rollout or TrafficPhase.LineUp or TrafficPhase.TakeOff) l |= TrafficLook.Strobe | (pose.H < 3000 ? TrafficLook.Landing : 0);
        // boarding and getting off: from three minutes after it stands to a few before it leaves. Without a bridge that reaches it, by the front door too (#3154)
        if (Phase == TrafficPhase.Parked && (Arrival == null || now > Since.AddMinutes(2)) && Departure != null && now < Departure.Blocks.AddMinutes(-4)
            && now > Departure.Blocks.AddMinutes(-50)) l |= TrafficLook.DoorsOpen | (Stand.Kind == StandKind.Remote || FrontStairs == true ? TrafficLook.FrontDoor : 0);
        // the front door is open as long as the bridge is at it: whoever is aboard gets out, whenever that is
        if (Phase == TrafficPhase.Parked && Bridge is { } b && b.Docked(AirportTraffic.Seconds(now), BridgeTakes ?? 0)) l |= TrafficLook.FrontDoor;
        return l;
    }
}
