using System;
using System.Collections.Generic;
using System.IO;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Radio;

// Plain C# (linked into the unit tests).

/// <summary>Who one talks to, each on a frequency of its own.</summary>
public enum RadioChannel : byte { Delivery, Ground, Tower, Approach }

/// <summary>What an exchange is about. On the wire: append only.</summary>
public enum RadioKind : byte
{
    Clearance, StartPush, HoldStand, Taxi, GiveWay, GoOn, Blocked, HoldShort, Cross, LineUp, TakeOff, Departure, Identified,
    Arrival, Land, GoAround, Divert, Vacate, TaxiIn, OnStand, NewStand, RunwayChange,
    /// <summary>To a player who flies: start-up, the way to the runway, wait (before the runway, on the approach), a clearance taken back, the way to the apron,
    /// to the holding point before the runway can be theirs, to the airport before a landing can.</summary>
    OwnStart, OwnTaxi, OwnHold, OwnContinue, OwnCancel, OwnPark, OwnFirst, OwnJoin,
    /// <summary>Something stands on a taxiway: closed, open again, another way, past it, out of the others' way (#2916).</summary>
    WayClosed, WayOpen, NewWay, PassBy, StandAside,
}

/// <summary>
/// One exchange on a frequency: what it is about and its facts. The words (<see cref="RadioWords"/>), who says them and how long it
/// takes follow from it, so every peer has the same from these few bytes.
/// </summary>
/// <param name="Start">On the flights' clock, seconds since 1970.</param>
/// <param name="Rate">How fast that clock went when it was said: at eight times the speed a call takes eight times as many of its seconds.</param>
/// <param name="Number">The aircraft's number at the airport; 0 for all.</param>
/// <param name="Callsign">As it is said: "Swiss 1013".</param>
/// <param name="Short">The frequency is busy: only the instruction and its readback.</param>
/// <param name="WindFrom">Degrees; <paramref name="WindKnots"/> in knots.</param>
public sealed record RadioCall(RadioChannel Channel, RadioKind Kind, double Start, float Rate, ushort Number, string Callsign, bool Short = false, string Runway = "",
    string Stand = "", string Via = "", string Other = "", string Hold = "", short WindFrom = 0, byte WindKnots = 0)
{
    public byte[] Write()
    {
        using var s = new MemoryStream();
        using var w = new BinaryWriter(s);
        w.Write((byte)((byte)Channel | (Short ? 0x80 : 0)));
        w.Write((byte)Kind);
        w.Write(Start);
        w.Write(Rate);
        w.Write(Number);
        foreach (string t in (string[])[Callsign, Runway, Stand, Via, Other, Hold]) w.Write(t);
        w.Write(WindFrom);
        w.Write(WindKnots);
        w.Flush();
        return s.ToArray();
    }

    /// <summary>Null when it is not one.</summary>
    public static RadioCall? Read(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data));
            byte head = r.ReadByte(), kind = r.ReadByte();
            if ((head & 0x7f) > (byte)RadioChannel.Approach || kind > (byte)RadioKind.StandAside) return null;
            double start = r.ReadDouble();
            float rate = r.ReadSingle();
            if (!double.IsFinite(start) || !(rate > 0) || !float.IsFinite(rate)) return null;
            return new RadioCall((RadioChannel)(head & 0x7f), (RadioKind)kind, start, rate, r.ReadUInt16(), r.ReadString(), (head & 0x80) != 0, r.ReadString(), r.ReadString(),
                r.ReadString(), r.ReadString(), r.ReadString(), r.ReadInt16(), r.ReadByte());
        }
        catch (Exception e) when (e is IOException or ArgumentException or FormatException) { return null; }
    }

    /// <summary>The frequency the aircraft is sent to by it, null when it stays.</summary>
    public RadioChannel? Next => Kind switch
    {
        RadioKind.Clearance => RadioChannel.Ground,
        RadioKind.Taxi or RadioKind.OwnTaxi or RadioKind.Arrival => RadioChannel.Tower,
        RadioKind.Departure or RadioKind.Divert => RadioChannel.Approach,
        RadioKind.Vacate => RadioChannel.Ground,
        _ => null,
    };
}

/// <summary>An airport as its radio names it, and its frequencies.</summary>
public sealed class RadioStation
{
    public string Code { get; }
    /// <summary>"Geneva": what every position's name begins with.</summary>
    public string City { get; }
    private readonly int[] _khz = new int[4];
    /// <summary>A small airport's Ground gives the clearances too.</summary>
    public bool HasDelivery { get; }

    /// <summary>Stands from which clearances have a frequency of their own.</summary>
    public const int Large = 30;

    /// <summary>
    /// Frequencies by rule, the same for the airport every time: each position in the part of the band it is usually found in
    /// (ground positions in 121.6-121.975 MHz), 25 kHz apart.
    /// </summary>
    public RadioStation(string code, string city, int stands)
    {
        (Code, City, HasDelivery) = (code, city, stands >= Large);
        int Pick(string what, int from, int steps) => from + FlightRules.Hash(code + what) % steps * 25;
        _khz[(int)RadioChannel.Tower] = Pick(".tower", 118100, 90);
        _khz[(int)RadioChannel.Ground] = Pick(".ground", 121600, 8);
        _khz[(int)RadioChannel.Delivery] = HasDelivery ? Pick(".delivery", 121800, 8) : _khz[(int)RadioChannel.Ground];
        _khz[(int)RadioChannel.Approach] = Pick(".approach", 124000, 160);
    }

    public int Khz(RadioChannel c) => _khz[(int)c];

    /// <summary>"118.7", "121.925".</summary>
    public string Frequency(RadioChannel c) => FormattableString.Invariant($"{_khz[(int)c] / 1000m:0.0##}");

    public string Name(RadioChannel c) => $"{City} {c}";

    /// <summary>The position that works a channel here.</summary>
    public RadioChannel At(RadioChannel c) => c == RadioChannel.Delivery && !HasDelivery ? RadioChannel.Ground : c;

    public IEnumerable<RadioChannel> Channels
    {
        get
        {
            if (HasDelivery) yield return RadioChannel.Delivery;
            yield return RadioChannel.Ground;
            yield return RadioChannel.Tower;
            yield return RadioChannel.Approach;
        }
    }
}
