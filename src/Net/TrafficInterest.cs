using System;

namespace UnitSport.Net;

/// <summary>
/// Which server-traffic vehicles a peer gets, and how often (#2062 P3, <c>docs/plans/server-traffic.md</c> section 2.3):
/// pure, tier-0 tested (<c>TrafficWireTests</c>). Ranges are each kind's drawn range plus a margin, so a vehicle exists on
/// the peer before it is drawn (cars are drawn to 600 m, riders 400 m, walkers 250 m, trams 1.2 km; trains always, within
/// the 3.2 km they live). A vehicle enters at its range and leaves past <see cref="Hysteresis"/> times it. States go at
/// <see cref="NearHz"/> within <see cref="NearM"/> (what a player can touch), else at <see cref="FarHz"/>, the far ones
/// spread over the send ticks by id so a packet never carries them all at once.
/// </summary>
public static class TrafficInterest
{
    public const float NearM = 150f;
    public const float NearHz = 10f;
    public const float FarHz = 10f / 3f;
    public const float Hysteresis = 1.15f;

    /// <summary>The server's traffic send rounds a second: every near state each round, a far one every third.</summary>
    public const int RoundsPerSecond = 10;

    /// <summary>New vehicles a peer is sent a round at most, nearest first (a join or a teleport does not burst; as <c>EntityInterest</c>).</summary>
    public const int SpawnsPerRound = 32;

    /// <summary>Metres within which a peer gets a vehicle of this kind.</summary>
    public static float Range(TrafficWire.Kind kind) => kind switch
    {
        TrafficWire.Kind.Train => 3200f,
        TrafficWire.Kind.Tram => 1300f,
        TrafficWire.Kind.Rider => 450f,
        TrafficWire.Kind.Walker => 280f,
        // a timetabled bus, drawn to 1000 m as a client's own were (#2062 P6)
        TrafficWire.Kind.Bus or TrafficWire.Kind.Trolleybus => 1000f,
        _ => 650f,   // cars, vans, buses: drawn to 600 m
    };

    /// <summary>Whether a peer at <paramref name="distance"/> m should have the vehicle, given whether it has it now.</summary>
    public static bool Wanted(TrafficWire.Kind kind, float distance, bool has) =>
        distance < Range(kind) * (has ? Hysteresis : 1f);

    /// <summary>Rounds between two states of a vehicle at this distance.</summary>
    public static int Every(float distance) => distance <= NearM ? 1 : (int)Math.Round(RoundsPerSecond / FarHz);

    /// <summary>Whether the vehicle's state goes out in send round <paramref name="round"/> (a far one on its own phase, from its id).</summary>
    public static bool Due(uint id, long round, float distance)
    {
        int every = Every(distance);
        return every == 1 || (round + Phase(id)) % every == 0;
    }

    private static long Phase(uint id)
    {
        uint h = id * 0x9E3779B1u;
        return h >> 16;
    }
}
