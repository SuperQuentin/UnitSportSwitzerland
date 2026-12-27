using System;
using System.Collections.Generic;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>What the controller decides and what comes of it: what the radio says, and when the ramp and the bridges move.</summary>
public enum TrafficEventKind : byte
{
    /// <summary>The runway in use changes: <see cref="TrafficEvent.Runway"/> is the new one.</summary>
    RunwayInUse,
    /// <summary>First called in on the approach; cleared to land; told to go round (why: <see cref="TrafficEvent.Via"/>); given up and gone elsewhere; wheels on the runway; off it.</summary>
    Inbound, ClearedToLand, GoAround, Diverts, Touchdown, Vacated,
    /// <summary>The way in is given (<see cref="TrafficEvent.Via"/>); on its stand, brakes set.</summary>
    TaxiIn, OnBlocks,
    /// <summary>Another stand than the flight's own, which is not free: <see cref="TrafficEvent.Stand"/>.</summary>
    StandChanged,
    /// <summary>Ready but told to wait on the stand; pushed back; engines running and the tug gone; the way out is given.</summary>
    HoldOnStand, Pushback, Started, TaxiOut,
    /// <summary>Stops for another aircraft (<see cref="TrafficEvent.Other"/>), and goes on.</summary>
    GiveWay, Resume,
    /// <summary>Stops before a runway to cross it, and may.</summary>
    HoldShort, Cross,
    LineUp, ClearedForTakeOff, Airborne,
    /// <summary>Out of the airport's hands.</summary>
    Left,
    /// <summary>Something stands in the way on the ground; it is gone again.</summary>
    Blocked, Unblocked,
    /// <summary>The jet bridge of <see cref="TrafficEvent.Stand"/> sets off to the aircraft, and back from it (#424).</summary>
    BridgeTo, BridgeBack,
    /// <summary>A departure's clearance some minutes before it leaves: <see cref="TrafficEvent.Via"/> is where to.</summary>
    Clearance,
    /// <summary>
    /// To a player who flies (#2642, <c>AirportTraffic.Ask</c>): may start; may taxi; wait before the runway, or go on with the approach
    /// (what for: <see cref="TrafficEvent.Via"/>); a clearance is taken back; where to taxi after landing; asked for the runway away from
    /// it: to the holding point first; asked to land while flying elsewhere: come towards the airport first.
    /// </summary>
    OwnStart, OwnTaxi, OwnHold, OwnContinue, OwnCancel, OwnPark, OwnFirst, OwnJoin,
    /// <summary>
    /// Something has stood on a taxiway for a minute and that place is closed (<see cref="TrafficEvent.X"/>, <see cref="TrafficEvent.Y"/>):
    /// when to send somebody who asks them to leave. It is free again.
    /// </summary>
    WayClosed, WayFree,
    /// <summary>What one does about it: another way (<see cref="TrafficEvent.Via"/>); past it; out of the others' way until it is free; nobody saw it, and the plan has its flight again.</summary>
    Rerouted, GoesPast, StandsAside, TakenOver,
}

/// <param name="Aircraft">Its number at this airport (<see cref="TrafficAircraft.Number"/>); 0 for the airport's own.</param>
/// <param name="Flight">The id of the flight it is making.</param>
/// <param name="X">Where, in site metres, when it is about a place.</param>
/// <param name="Runway">A designator ("33"), empty when none is meant.</param>
/// <param name="Other">The callsign of another aircraft; on the way to a runway and lining up, the name of the holding point.</param>
public readonly record struct TrafficEvent(DateTime At, TrafficEventKind Kind, int Aircraft, string Flight = "", string Callsign = "", string Runway = "",
    string Stand = "", string Via = "", string Other = "", double X = 0, double Y = 0)
{
    public override string ToString() => FormattableString.Invariant($"{At:HH:mm:ss} {Callsign,-8} {Kind}")
        + (Runway.Length > 0 ? $" rwy {Runway}" : "") + (Stand.Length > 0 ? $" stand {Stand}" : "") + (Via.Length > 0 ? $" via {Via}" : "") + (Other.Length > 0 ? $" for {Other}" : "")
        + (Kind is TrafficEventKind.WayClosed or TrafficEventKind.WayFree ? FormattableString.Invariant($" at {X:F0},{Y:F0}") : "");
}

/// <summary>Someone or something that is not air traffic's, in site metres. <see cref="Tall"/>: a wing does not pass over it.</summary>
public readonly record struct Obstacle(double X, double Y, double Radius, bool Tall, double Height = 0);

/// <summary>What the controller decided ahead of the clock, told once its moment has come.</summary>
public sealed class DueEvents
{
    private readonly Queue<TrafficEvent> _waiting = new();
    public int Count => _waiting.Count;
    public void Add(TrafficEvent e) => _waiting.Enqueue(e);
    public void Clear() => _waiting.Clear();

    /// <summary>
    /// Takes out what is due at <paramref name="now"/>, in order, and tells it to whoever listens. Out of the queue first, never as the
    /// argument of a <c>?.Invoke</c>: with nobody listening that argument is not evaluated, and the loop goes on for ever.
    /// </summary>
    public void Tell(string code, DateTime now, Action<string, TrafficEvent>? listener)
    {
        while (_waiting.TryPeek(out var e) && e.At <= now)
        {
            _waiting.Dequeue();
            listener?.Invoke(code, e);
        }
    }
}
