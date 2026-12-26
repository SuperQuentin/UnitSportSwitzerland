using System;
using System.Collections.Generic;
using UnitSport.Airports.Traffic;

namespace UnitSport.Airports.Radio;

// Plain C# (linked into the unit tests).

/// <summary>
/// The controllers of one airport at their microphones (#2642), on the peer that decides: takes what
/// <see cref="AirportTraffic"/> decided and puts it on the frequencies, one exchange at a time on each and never cut off. The most
/// important goes first; what has waited too long is not said any more, so a busy hour leaves no queue behind it. One aircraft is
/// never in two exchanges at once, and hears its own in the order they were decided.
/// </summary>
public sealed class RadioDesk(RadioStation station)
{
    /// <summary>The quiet after an exchange, and how long before its start one is given out: the way to the clients. Seconds.</summary>
    public const double After = 1.1, Lead = 0.6;

    /// <summary>
    /// A clearance for the runway is not given up for having waited: it is said until what it allows has happened (an aircraft that
    /// leaves the ground without one is a fault, one that hears it late is not).
    /// </summary>
    private const double UntilDone = 600;

    private sealed record Item(RadioCall Call, DateTime At, int Rank, double Patience, long Order);

    private readonly List<Item> _waiting = [];
    private readonly DateTime[] _free = new DateTime[4];
    private readonly Dictionary<int, DateTime> _busy = [];
    private readonly Dictionary<int, RadioChannel> _on = [];
    private long _order;

    public int Waiting => _waiting.Count;
    /// <summary>Said, and given up because they came too late.</summary>
    public int Said { get; private set; }
    public int Dropped { get; private set; }

    /// <summary>The airport started anew: nothing of before is said any more.</summary>
    public void Clear()
    {
        _waiting.Clear();
        _busy.Clear();
        _on.Clear();
        Array.Clear(_free);
    }

    /// <param name="name">What it is called on the radio, from its callsign.</param>
    public void Hear(in TrafficEvent e, (double From, double Speed) wind, Func<string, string> name)
    {
        var at = e.At;
        int n = e.Aircraft;
        var blank = new RadioCall(RadioChannel.Ground, RadioKind.GoOn, 0, 1, (ushort)n, n == 0 ? "" : name(e.Callsign), Runway: e.Runway, Stand: e.Stand, Via: e.Via,
            WindFrom: (short)Math.Round(wind.From), WindKnots: (byte)Math.Clamp(Math.Round(wind.Speed * 1.943844), 0, 99));
        // rank: 3 what an aircraft may not do without, 2 what moves it, 1 what tells it more, 0 courtesy
        void Put(RadioChannel on, RadioKind kind, int rank, double patience, RadioCall? call = null)
        {
            on = station.At(on);
            // what it may not do without does not wait behind what is worth less, and that is out of date after it
            if (rank >= 3)
                for (int i = _waiting.Count - 1; i >= 0; i--)
                    if (n != 0 && _waiting[i].Call.Number == n && _waiting[i].Rank < rank) { _waiting.RemoveAt(i); Dropped++; }
            _waiting.Add(new Item((call ?? blank) with { Channel = on, Kind = kind }, at, rank, patience, _order++));
        }
        // an instruction that an older one still waiting has led to: that one is history
        void Instead(params RadioKind[] of)
        {
            for (int i = _waiting.Count - 1; i >= 0; i--)
                if (_waiting[i].Call.Number == n && Array.IndexOf(of, _waiting[i].Call.Kind) >= 0) { _waiting.RemoveAt(i); Dropped++; }
        }
        switch (e.Kind)
        {
            case TrafficEventKind.RunwayInUse: Put(RadioChannel.Tower, RadioKind.RunwayChange, 1, 60); break;
            case TrafficEventKind.Clearance: Put(RadioChannel.Delivery, RadioKind.Clearance, 1, 150, blank with { Other = e.Via, Via = "" }); break;
            case TrafficEventKind.HoldOnStand: Put(RadioChannel.Ground, RadioKind.HoldStand, 1, 20); break;
            case TrafficEventKind.Pushback: Instead(RadioKind.HoldStand); Put(RadioChannel.Ground, RadioKind.StartPush, 2, 25); break;
            case TrafficEventKind.TaxiOut: Instead(RadioKind.StartPush); Put(RadioChannel.Ground, RadioKind.Taxi, 2, 40, blank with { Hold = e.Other }); break;
            case TrafficEventKind.GiveWay: Put(RadioChannel.Ground, RadioKind.GiveWay, 1, 10, blank with { Other = e.Other.Length > 0 ? name(e.Other) : "" }); break;
            case TrafficEventKind.Resume: Instead(RadioKind.GiveWay); Put(RadioChannel.Ground, RadioKind.GoOn, 0, 8); break;
            case TrafficEventKind.Blocked: Put(On(n), RadioKind.Blocked, 1, 6); break;
            case TrafficEventKind.Unblocked: Instead(RadioKind.Blocked); Put(On(n), RadioKind.GoOn, 0, 6); break;
            // something stands on a taxiway (#2916): worth hearing, but the first to go in a busy hour. TakenOver is said to nobody.
            case TrafficEventKind.WayClosed: Put(RadioChannel.Ground, RadioKind.WayClosed, 0, 12); break;
            case TrafficEventKind.WayFree:
                string way = e.Via;
                Dropped += _waiting.RemoveAll(w => w.Call.Kind == RadioKind.WayClosed && w.Call.Via == way);
                Put(RadioChannel.Ground, RadioKind.WayOpen, 0, 12);
                break;
            case TrafficEventKind.Rerouted: Instead(RadioKind.Blocked, RadioKind.NewWay); Put(On(n), RadioKind.NewWay, 0, 12); break;
            case TrafficEventKind.GoesPast: Instead(RadioKind.Blocked); Put(On(n), RadioKind.PassBy, 0, 8); break;
            case TrafficEventKind.StandsAside: Instead(RadioKind.Blocked); Put(On(n), RadioKind.StandAside, 0, 12); break;
            case TrafficEventKind.HoldShort: Put(RadioChannel.Ground, RadioKind.HoldShort, 2, 15); break;
            case TrafficEventKind.Cross: Instead(RadioKind.HoldShort); Put(RadioChannel.Ground, RadioKind.Cross, 3, 40); break;
            case TrafficEventKind.LineUp: Put(RadioChannel.Tower, RadioKind.LineUp, 2, 20, blank with { Hold = e.Other }); break;
            case TrafficEventKind.ClearedForTakeOff: Instead(RadioKind.LineUp, RadioKind.OwnHold); Put(RadioChannel.Tower, RadioKind.TakeOff, 3, UntilDone); break;
            case TrafficEventKind.Airborne:
                Instead(RadioKind.LineUp, RadioKind.TakeOff);
                Put(RadioChannel.Tower, RadioKind.Departure, 1, 25);
                Put(RadioChannel.Approach, RadioKind.Identified, 0, 45);
                break;
            case TrafficEventKind.Inbound: Put(RadioChannel.Approach, RadioKind.Arrival, 2, 60); break;
            case TrafficEventKind.ClearedToLand: Instead(RadioKind.OwnContinue); Put(RadioChannel.Tower, RadioKind.Land, 3, UntilDone); break;
            case TrafficEventKind.Touchdown: Instead(RadioKind.Land); break;
            case TrafficEventKind.GoAround: Instead(RadioKind.Land); Put(RadioChannel.Tower, RadioKind.GoAround, 4, 40); break;
            case TrafficEventKind.Diverts: Put(RadioChannel.Tower, RadioKind.Divert, 2, 60); break;
            case TrafficEventKind.StandChanged: Put(On(n), RadioKind.NewStand, 1, 60); break;
            case TrafficEventKind.Vacated: Put(RadioChannel.Tower, RadioKind.Vacate, 1, 15); break;
            case TrafficEventKind.TaxiIn: Put(RadioChannel.Ground, RadioKind.TaxiIn, 2, 40); break;
            case TrafficEventKind.OnBlocks: Put(RadioChannel.Ground, RadioKind.OnStand, 0, 20); break;
            // a player's: an answer to somebody who waits for it
            case TrafficEventKind.OwnStart: Put(RadioChannel.Ground, RadioKind.OwnStart, 3, 60); break;
            case TrafficEventKind.OwnTaxi: Put(RadioChannel.Ground, RadioKind.OwnTaxi, 3, 60, blank with { Hold = e.Other }); break;
            case TrafficEventKind.OwnHold: Put(RadioChannel.Tower, RadioKind.OwnHold, 3, 60); break;
            case TrafficEventKind.OwnContinue: Put(RadioChannel.Tower, RadioKind.OwnContinue, 3, 60); break;
            case TrafficEventKind.OwnCancel: Instead(RadioKind.TakeOff, RadioKind.Land, RadioKind.OwnContinue); Put(RadioChannel.Tower, RadioKind.OwnCancel, 3, 60, blank with { Other = e.Other }); break;
            case TrafficEventKind.OwnPark: Put(RadioChannel.Ground, RadioKind.OwnPark, 2, 60); break;
            case TrafficEventKind.OwnFirst: Put(RadioChannel.Tower, RadioKind.OwnFirst, 3, 60, blank with { Hold = e.Other }); break;
            case TrafficEventKind.OwnJoin: Put(RadioChannel.Tower, RadioKind.OwnJoin, 3, 60); break;
        }
    }

    private double _rate = 1;

    /// <summary>The frequency an aircraft listens to as far as the desk has sent it.</summary>
    private RadioChannel On(int aircraft) => _on.GetValueOrDefault(aircraft, RadioChannel.Ground);

    /// <summary>
    /// The next exchange that may begin, or null: ask until there is none. It begins <see cref="Lead"/> from now.
    /// </summary>
    /// <param name="rate">The speed of the flights' clock: patience and talking are in real seconds.</param>
    public RadioCall? Next(DateTime now, double rate)
    {
        rate = Math.Max(rate, 0.1);
        if (rate != _rate)
        {
            // the clock goes at another speed: what is being said takes as long as before, and so more or less of the clock
            for (int i = 0; i < _free.Length; i++) _free[i] = Rescaled(_free[i]);
            foreach (int n in new List<int>(_busy.Keys)) _busy[n] = Rescaled(_busy[n]);
            // and what waits has waited as long as it has
            for (int i = 0; i < _waiting.Count; i++)
                if (_waiting[i].At < now) _waiting[i] = _waiting[i] with { At = now - (now - _waiting[i].At) * (rate / _rate) };
            _rate = rate;
        }
        for (int i = _waiting.Count - 1; i >= 0; i--)
            if ((now - _waiting[i].At).TotalSeconds > _waiting[i].Patience * Math.Max(1, rate)) { _waiting.RemoveAt(i); Dropped++; }
        int best = -1;
        for (int i = 0; i < _waiting.Count; i++)
        {
            var w = _waiting[i];
            int n = w.Call.Number;
            if (w.At > now || now < _free[(int)w.Call.Channel] || n != 0 && _busy.TryGetValue(n, out var until) && now < until) continue;
            if (n != 0 && _waiting.Exists(o => o.Call.Number == n && o.Order < w.Order)) continue;
            if (best >= 0 && (w.Rank, -w.Order).CompareTo((_waiting[best].Rank, -_waiting[best].Order)) <= 0) continue;
            best = i;
        }
        if (best < 0) return null;
        var item = _waiting[best];
        _waiting.RemoveAt(best);
        int others = 0;
        foreach (var o in _waiting) if (o.Call.Channel == item.Call.Channel && o.At <= now) others++;
        var start = now.AddSeconds(Lead * rate);
        var call = item.Call with { Start = (start - DateTime.UnixEpoch).TotalSeconds, Rate = (float)rate, Short = others >= 1 };
        var lines = RadioWords.Lines(call, station);
        var end = start.AddSeconds((RadioWords.Times(call, lines)[^1] + After) * rate);
        _free[(int)call.Channel] = end;
        if (call.Number != 0)
        {
            _busy[call.Number] = end;
            _on[call.Number] = station.At(call.Next ?? call.Channel);
            if (_busy.Count > 200) foreach (int old in new List<int>(_busy.Keys)) if (_busy[old] < now.AddMinutes(-60)) { _busy.Remove(old); _on.Remove(old); }
        }
        Said++;
        return call;

        DateTime Rescaled(DateTime until) => until <= now ? until : now + (until - now) * (rate / _rate);
    }
}
