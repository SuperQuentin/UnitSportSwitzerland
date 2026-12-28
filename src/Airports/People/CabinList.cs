using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;

namespace UnitSport.Airports.People;

// Plain C# (linked into the unit tests).

/// <summary>How somebody sits in a cabin.</summary>
public enum CabinHold : byte { Rest, Sleep, Folded, Lap }

/// <summary>One of a flight's passengers in the cabin: the seat (as <see cref="SeatPlan"/> counts), who it is, how they sit.</summary>
public readonly record struct CabinPassenger(int Seat, int Look, CabinHold Hold);

/// <summary>
/// Who sits where on a flight (#3049): as many as its crowd in the terminal has (<see cref="CrowdFlight.PeopleOf"/>), party by party. From
/// the callsign and the type alone, so it is the same on every peer, at check-in, on the way and at the airport it comes to. Check-in gives
/// a player or a bot none of these seats: theirs is free from the start, and nothing has to be told.
/// </summary>
public sealed class CabinList
{
    /// <summary>In the order they board.</summary>
    public CabinPassenger[] All { get; }
    /// <summary>For each of them the place in the line out: the front rows first, the aisle before the window.</summary>
    public int[] Out { get; }
    private readonly HashSet<int> _seats;

    /// <summary>At most this part of the seats, percent: the others are the players'.</summary>
    public const int MostPercent = 60;

    private CabinList(CabinPassenger[] all, SeatPlan plan)
    {
        All = all;
        _seats = [.. all.Select(p => p.Seat)];
        Out = new int[all.Length];
        int k = 0;
        foreach (int i in Enumerable.Range(0, all.Length).OrderBy(i => plan.Row(all[i].Seat)).ThenBy(i => plan.Aisle(all[i].Seat) ? 0 : plan.Window(all[i].Seat) ? 2 : 1).ThenBy(i => all[i].Seat)) Out[i] = k++;
    }

    public bool Has(int seat) => _seats.Contains(seat);
    public IReadOnlyCollection<int> Seats => _seats;

    private static readonly ConcurrentDictionary<(string, int, SeatPlan), CabinList> Made = new();

    /// <param name="seats">The type's, as the schedule counts them (<see cref="AircraftKind.Seats"/>).</param>
    public static CabinList Of(string callsign, int seats, SeatPlan plan)
    {
        if (Made.Count > 2000) Made.Clear();
        return Made.GetOrAdd((callsign, seats, plan), static k => Make(k.Item1, k.Item2, k.Item3));
    }

    private static CabinList Make(string callsign, int seats, SeatPlan plan)
    {
        int n = Math.Min(CrowdFlight.PeopleOf(seats), plan.Count * MostPercent / 100);
        var dice = new CrowdDice(CrowdDice.Seed(callsign, 3049));
        var taken = new bool[plan.Count];
        var all = new List<CabinPassenger>(n);
        while (all.Count < n)
        {
            int d = dice.Next(100), party = Math.Min(n - all.Count, d < 52 ? 1 : d < 84 ? 2 : 3);
            int first = -1;
            for (int turn = 0; turn < 60 && first < 0; turn++)
            {
                // side by side, on one side of the aisle
                bool left = dice.Next(plan.Across) < plan.Left;
                int wide = left ? plan.Left : plan.Right, from = (left ? 0 : plan.Left) + dice.Next(Math.Max(1, wide - party + 1));
                if (party > wide) { party = wide; continue; }
                int at = dice.Next(plan.Rows) * plan.Across + from;
                bool free = true;
                for (int k = 0; k < party; k++) free &= !taken[at + k];
                if (free) first = at;
            }
            if (first < 0) (first, party) = (Array.IndexOf(taken, false), 1);
            for (int k = 0; k < party; k++)
            {
                taken[first + k] = true;
                int seat = SeatPlan.First + first + k, look = dice.Next(CrowdPlan.Looks);
                // nobody within two rows of a double
                for (int turn = 0; turn < CrowdPlan.Looks && all.Exists(o => o.Look == look && Math.Abs(plan.Row(o.Seat) - plan.Row(seat)) <= 2); turn++) look = (look + 1) % CrowdPlan.Looks;
                int h = dice.Next(100);
                all.Add(new CabinPassenger(seat, look, h < 45 ? CabinHold.Rest : h < 65 ? CabinHold.Sleep : h < 82 ? CabinHold.Folded : CabinHold.Lap));
            }
        }
        return new CabinList([.. all], plan);
    }
}

/// <summary>When a flight's passengers take their seats and leave them, milliseconds.</summary>
public static class CabinTimes
{
    /// <summary>Between two who come out of the aircraft, one after the other.</summary>
    internal static int Gap(ref CrowdDice dice) => dice.Between(1600, 4600);
    /// <summary>From the seat to the gate's door, a little more than a bridge takes: nobody is in it and in their seat too.</summary>
    public const int Walk = 60_000;
    /// <summary>What the gate's reader takes for one, and the way from it to the seat.</summary>
    private const int Reads = 7500, ToSeat = 60_000;

    /// <summary>When the first out, the second... are at the gate's door, after the time the book opens the doors: as the terminal's crowd has it.</summary>
    public static int[] Leave(string flight, int people)
    {
        var l = new int[people];
        for (int i = 0, off = 0; i < people; i++)
        {
            var dice = new CrowdDice(CrowdDice.Seed(flight, i + 1));
            off += Gap(ref dice);
            l[i] = off;
        }
        return l;
    }

    /// <summary>
    /// When a flight's passengers are let out to it: at its boarding, but not before the last of those who came with the aircraft is through the
    /// gate's door, for a bridge and stairs are too narrow for both ways at once (#3102). Ten minutes before the gate shuts at the latest.
    /// </summary>
    /// <param name="came">The flight it came as, on the same way; null: none, or they go by bus, which has its own times.</param>
    /// <param name="later"><see cref="GateWay.Later"/>.</param>
    public static DateTime Called(DateTime boards, DateTime closed, Flights.Flight? came, int later)
    {
        if (came is not { Arrives: true, Cargo: false, Cancelled: false } || came.At(Flights.FlightEventKind.DoorsOpen) is not { } open) return boards;
        var clear = open.AddMilliseconds(later + Leave(came.Id, CrowdFlight.PeopleOf(came.Aircraft.Seats))[^1] + Clear);
        var last = closed.AddMinutes(-10);
        if (clear > last) clear = last;
        return clear > boards ? clear : boards;
    }

    /// <summary>After the last who comes in: some of a first group go out a little before it is called.</summary>
    private const int Clear = 3 * CrowdFlight.Minute;

    /// <summary>
    /// After boarding begins: when each is seated, for <see cref="CabinList.All"/>. Called in four groups and read one by one, as at the
    /// gate; not the very persons of the terminal, but as many in the same minutes, and worked out without the terminal's day.
    /// </summary>
    public static int[] Seated(string flight, int people, int span)
    {
        span = Math.Max(4 * CrowdFlight.Minute, span);
        int apart = Math.Clamp((span - people * Reads - 3 * CrowdFlight.Minute) / 4, 20_000, 5 * CrowdFlight.Minute);
        var call = new int[people];
        var dice = new CrowdDice(CrowdDice.Seed(flight, 3049));
        for (int i = 0; i < people; i++) call[i] = i * 4 / Math.Max(1, people) * apart + dice.Next(45_000);
        Array.Sort(call);
        int free = 0;
        for (int i = 0; i < people; i++)
        {
            free = Math.Max(free, call[i]) + Reads;
            call[i] = Math.Min(free + ToSeat, span);
        }
        return call;
    }
}
