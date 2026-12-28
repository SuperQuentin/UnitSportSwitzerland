using System;
using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Traffic;
using UnitSport.Player;

namespace UnitSport.Airports.Passenger;

/// <summary>What a passenger is told of the apron buses (#3010): with the way on (<see cref="NextText"/>), each thing once.</summary>
public partial class AirPassengers
{
    private BusNews _bus;
    private string _busWord = "";

    /// <summary>The way on by bus, "" where none is to be spoken of.</summary>
    public string BusWord => _busWord;
    public BusNews Bus => _bus;

    /// <summary>Looks what the buses do for them now; true when it is something else than before.</summary>
    private bool BusLook(FootPlayer p, PassengerNext next)
    {
        var news = BusNews.None;
        string word = "";
        if (next is PassengerNext.GoAboard or PassengerNext.GoOut && AirRamp.Instance is { } ramp && AirTraffic.Instance != null)
        {
            double now = AirTraffic.Clock;
            (BusTrip Trip, double Clock)? inside = ApronBusHost.Aboard(p.DeckOn) && DeckHosts.Of(p.DeckOn) is ApronBusHost { Trip: { } on } host ? (on, host.Clock) : null;
            if (next == PassengerNext.GoAboard && Flight is { } f)
            {
                string gate = PassengerPlaces.GateOf(Record.Airport, f, out _) ?? "";
                float far = f.Stand is { } stand ? ramp.Far(Record.Airport, stand, p.GlobalPosition) ?? 0 : 0;
                var its = ramp.BusesOf(Record.Airport, f.Id);
                news = BusWords.Leaving(its, now, inside, far is > 0 and < 45);
                if (news != _bus)
                {
                    var trip = news is BusNews.Comes or BusNews.Stands ? its!.Now(now).Trip : null;
                    var (off, by) = trip == null ? (0, "") : ramp.StopOf(Record.Airport, trip);
                    word = BusWords.Say(news, gate, f.Stand ?? "", Record.SeatName, trip == null ? 0 : trip.In.From - now, far, off, by);
                }
            }
            else if (next == PassengerNext.GoOut)
            {
                news = BusWords.Landed(inside, At.Place is PassengerPlace.Apron or PassengerPlace.Aboard && ramp.WaitsNear(p.GlobalPosition, 90));
                word = BusWords.Say(news, "", "", "");
            }
        }
        if (news == _bus) return false;
        (_bus, _busWord) = (news, word);
        return true;
    }
}
