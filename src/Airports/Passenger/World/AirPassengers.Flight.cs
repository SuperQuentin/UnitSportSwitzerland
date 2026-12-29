using Godot;
using UnitSport.Adventure.Navigation;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// The flight itself (#2935): who is aboard when the doors shut flies, whatever ticket they had, until they are off the aircraft at
/// the destination or put there. Where the aircraft is, is air traffic's (<see cref="AirTraffic.EnRoute"/>); here is who is in it.
/// </summary>
public partial class AirPassengers
{
    /// <summary>Out of the aircraft for so long while it flies: gone from it, not a moment between two words of the network.</summary>
    private const double OffSeconds = 2.5;
    /// <summary>Sent somewhere: until then where they are says nothing.</summary>
    private const double SentSeconds = 90;
    /// <summary>So long at most a player who has just joined is waited for to stand on their ground before they are sent on: seconds.</summary>
    private const double InWorldSeconds = 60;

    private readonly Dictionary<string, double> _off = [], _sent = [];

    /// <summary>Put on the ground somewhere: the airport they left from, should there be no ground.</summary>
    private readonly Dictionary<string, string> _leftFrom = [];

    /// <summary>Told to go somewhere and not there yet.</summary>
    private bool SentAway(string id, PassengerRecord r, in PassengerPlaces.Spot at, double now)
    {
        if (!_sent.TryGetValue(id, out double until)) return false;
        if (now < until && at.Place != PassengerPlace.Landside && (at.Airport == "" || at.Airport != r.Trip?.Airport)) return true;
        _sent.Remove(id);
        return false;
    }

    /// <summary>Whether somebody's body is no more than its place in a flight that is under way: nobody lies down to sleep there.</summary>
    public bool UnderWay(FootPlayer p) => RecordOf(p).Step == PassengerStep.Flying;

    /// <summary>The server, every half second, for everybody.</summary>
    private void Fly(FootPlayer p, long peer, string id, in PassengerPlaces.Spot at, double now)
    {
        _records.TryGetValue(id, out var r);
        if (at.Place == PassengerPlace.Aboard)
        {
            _off.Remove(id);
            if (AirTraffic.Instance is not { } air) return;
            string body = p.DeckOn[2..];
            if (r?.Step != PassengerStep.Flying)
            {
                if (PassengerPlaces.FlightOf(p.DeckOn) is not var (airport, flight, _) || air.CraftOf(body) is not var (field, craft)) return;
                var look = craft.Track.At(AirTraffic.Clock);
                if (!PassengerRules.DoorsShut(flight, AirportFlights.Now, (look.Look & (TrafficLook.DoorsOpen | TrafficLook.FrontDoor)) != 0)) return;
                PassengerRules.Depart(r ?? (r = RecordOf(id)), airport, flight, TripOf(air, flight, field.Wire.Info));
                GD.Print($"[passenger] {id}: flies {flight.Number} to {flight.Other.City}{(r.HasPass ? "" : ", without a pass")}, {(r.Trip!.Airport.Length > 0 ? $"an airport here ({r.Trip.Airport})" : "no airport here")}");
                Tell(peer, id);
                return;
            }
            if (r.Trip is not { } trip) return;
            var was = trip;
            if (air.EnRouteOf(body) is { } e)
            {
                trip = trip with { Airborne = true, Airport = e.To, Due = Math.Abs(trip.Due - e.Due) > 90 ? e.Due : trip.Due };
                if (e.Stand.Length > 0) trip = trip with { Stand = e.Stand };
                // no airport to land at, and its way is at its end: put down there
                if (e.To.Length == 0 && AirTraffic.Clock >= e.Due)
                {
                    r.Trip = trip;
                    ToTheEnd(peer, id, r);
                    return;
                }
            }
            else if (air.CraftOf(body) is var (field, craft) && craft.Track.Any)
            {
                var look = craft.Track.At(AirTraffic.Clock);
                if ((look.Look & TrafficLook.Airborne) != 0) trip = trip with { Airborne = true };
                // there, and the doors open: arrived, though still aboard
                if (trip.Airborne && (look.Look & (TrafficLook.DoorsOpen | TrafficLook.FrontDoor)) != 0)
                {
                    r.Trip = trip;
                    Arrived(peer, id, r);
                    return;
                }
            }
            if (trip == was) return;
            r.Trip = trip;
            Tell(peer, id);
            return;
        }
        // (once arrived, the way to the street is Arrival's)
        if (r is not { Step: PassengerStep.Flying }) return;
        // not in the aircraft any more: logged off and back, or fallen out of it
        if (at.Place == PassengerPlace.Unknown && p.NetTime <= 0 && _server) return;
        if (!_off.TryGetValue(id, out double since)) { _off[id] = now; return; }
        if (now - since < OffSeconds) return;
        _off.Remove(id);
        if (r.Trip is { Airborne: true } far)
        {
            if (at.Airport.Length > 0 && at.Airport == far.Airport) { Arrived(peer, id, r); return; }
            ToTheEnd(peer, id, r);
        }
        else BackToTheStreet(peer, id, r);
    }

    private static PassengerTrip TripOf(AirTraffic air, Flight flight, AirportInfo home)
    {
        var to = air.ArrivalOf(flight, home);
        return new PassengerTrip
        {
            Airport = to == null ? "" : flight.Other.Icao, Lat = flight.Other.Lat, Lon = flight.Other.Lon, Border = flight.Border == BorderSide.Controlled,
            Flight = to != null && !OnwardFlight.MadeUp(to) ? to.Id : "", Stand = to?.Stand ?? "", Belt = to?.Belt ?? 0,
            Gate = to == null ? "" : PassengerPlaces.GateOf(flight.Other.Icao, to, out _) ?? "",
            Due = (OnwardFlight.Lands(flight, home) - DateTime.UnixEpoch).TotalSeconds,
        };
    }

    private void Arrived(long peer, string id, PassengerRecord r)
    {
        PassengerRules.Arrive(r);
        GD.Print($"[passenger] {id}: is in {r.City}");
        Tell(peer, id);
    }

    /// <summary>To where the flight goes, now: its gate there, or the ground near it. The aircraft goes on with whoever else is in it.</summary>
    private void ToTheEnd(long peer, string id, PassengerRecord r)
    {
        var trip = r.Trip!;
        string city = r.City;
        _off.Remove(id);
        _sent[id] = GameClock.Now + SentSeconds;
        if (trip.Airport.Length > 0) Arrived(peer, id, r);
        else
        {
            GD.Print($"[passenger] {id}: is put on the ground near {city}");
            _leftFrom[id] = r.Airport;
            r.EndJourney();
            Tell(peer, id);
        }
        Send(peer, trip.Airport, trip.Stand, trip.Lat, trip.Lon, city);
    }

    /// <summary>Gone from an aircraft that had not left the ground: at the airport it leaves from, in the street.</summary>
    private void BackToTheStreet(long peer, string id, PassengerRecord r)
    {
        string airport = r.Airport;
        GD.Print($"[passenger] {id}: is not aboard {r.Number} any more, back at {airport}");
        r.EndJourney();
        Tell(peer, id);
        ToOwner(peer, MethodName.Said, () => TakeAnswer(PassengerAsk.GiveUp, PassengerAnswer.GateClosed), (byte)PassengerAsk.GiveUp, (byte)PassengerAnswer.GateClosed);
        ToStreet(peer, airport);
    }

    private bool ToStreet(long peer, string airport)
    {
        if (PassengerPlaces.Street(airport) is not { } street) return false;
        var g = street.Geodetic;
        Send(peer, "", "", g.LatDeg, g.LonDeg, AirTraffic.Instance?.FieldOf(airport)?.Wire.Info.Name ?? airport);
        return true;
    }

    /// <summary>
    /// No ground came where they were put down (the generated terrain is off, or a fixture course is all there is): nobody is left hanging
    /// in the sky. Once for each time they were sent.
    /// </summary>
    private PassengerAnswer DecideNoGround(long peer) =>
        _leftFrom.Remove(KeyOf(peer), out string? airport) && ToStreet(peer, airport) ? PassengerAnswer.Ok : PassengerAnswer.NotFlying;

    private void Send(long peer, string airport, string stand, double lat, double lon, string name)
    {
        if (_flownBots.TryGetValue(peer, out var over)) { over(); return; }
        ToOwner(peer, MethodName.Goes, () => Goes(airport, stand, lat, lon, name), airport, stand, lat, lon, name);
    }

    private readonly Dictionary<long, Action> _flownBots = [];

    /// <summary>A bot flies: instead of being sent anywhere it is told that its flight is over (<c>BotTerminalVisit</c>). Null: it is not in one any more.</summary>
    public void FlyBot(FootPlayer bot, Action? over)
    {
        if (over == null) _flownBots.Remove(PeerOf(bot));
        else _flownBots[PeerOf(bot)] = over;
    }

    /// <summary>Asked for by the button, or by a bot.</summary>
    private PassengerAnswer DecideToDestination(long peer, PassengerRecord r)
    {
        // (in the seat with the doors still open: as if they had shut, #3075)
        if (r.Step is not (PassengerStep.Flying or PassengerStep.Arrived) && BodyOf(peer) is { } p && BoundFor(p) is var (airport, flight, there)) PassengerRules.Depart(r, airport, flight, there);
        if (r is not { Step: PassengerStep.Flying, Trip: not null }) return PassengerAnswer.NotFlying;
        ToTheEnd(peer, KeyOf(peer), r);
        return PassengerAnswer.Ok;
    }

    // ---- the player's own side ---------------------------------------------------------------------------------------------------

    /// <summary>The departure whose aircraft somebody is in, and where it goes: whoever is in it when its doors shut flies.</summary>
    private static (string Airport, Flight Flight, PassengerTrip Trip)? BoundFor(FootPlayer p) =>
        AirTraffic.Instance is { } air && PassengerPlaces.FlightOf(p.DeckOn) is var (airport, flight, _) && !flight.Cancelled && air.CraftOf(p.DeckOn[2..]) is var (field, _)
            ? (airport, flight, TripOf(air, flight, field.Wire.Info)) : null;

    /// <summary>Seated in an aircraft whose doors are still open: its departure, looked up with <see cref="At"/>.</summary>
    private (string Airport, Flight Flight, PassengerTrip Trip)? _bound;

    /// <summary>Where the button leads, null where there is none: under way, or in a seat of an aircraft that is to leave.</summary>
    private (string City, PassengerTrip Trip)? Destination => At.Place != PassengerPlace.Aboard || _goal != null ? null
        : Record is { Step: PassengerStep.Flying, Trip: { } trip } r ? (r.City, trip) : _bound is { } b ? (b.Flight.Other.City, b.Trip) : null;

    /// <summary>What the button says; null where there is none.</summary>
    public string? DestinationText => Destination is { } to ? $"To {to.City} now" : null;
    public string DestinationCity => Destination?.City ?? "";

    /// <summary>What is asked before one goes: where one will stand, and that the flight goes on.</summary>
    public string DestinationQuestion
    {
        get
        {
            if (Destination is not var (city, trip)) return "";
            string where = trip.Airport.Length == 0 ? $"on the ground near {city}: its airport is not in the game"
                : PassengerPlaces.ArrivalAt(trip.Airport, trip.Stand, out _) is { } a ? $"at gate {a.Gate} of {city}'s airport" : $"at {city}'s airport";
            return $"You will stand {where}. The flight goes on without you.";
        }
    }

    /// <summary>When it lands, on the wall clock where it left; "" while that is not known.</summary>
    private string LandsText => Record.Trip is { Due: > 0 } trip && Flight is { } f ? $", landing about {Clock(f, DateTime.UnixEpoch.AddSeconds(trip.Due))}" : "";

    /// <summary>G, or X on the pad, aboard: the question. True when it was asked.</summary>
    public static bool TryAskDestination(FootPlayer p)
    {
        if (Instance is not { DestinationText: not null, _travel: { } ui } me || me._me() != p) return false;
        ui.Open();
        return true;
    }

    public static string? DestinationHint(FootPlayer p) => Instance is { } me && me._me() == p ? me.DestinationText : null;

    private PassengerTravelUi? _travel;

    /// <summary>Where this player is held until its floor is there.</summary>
    private sealed record Goal(string Airport, string Stand, double Lat, double Lon, string Name, double Until);
    private Goal? _goal;

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Goes(string airport, string stand, double lat, double lon, string name)
    {
        _travel?.Close();
        _goal = new Goal(airport, stand, lat, lon, name, 0);
        _landing = null;
        (_leaving, _toldAt) = (false, GameClock.Now);
        SetOut();
    }

    private bool _leaving;
    private double _toldAt;

    /// <summary>
    /// On the way as soon as this player is in the world. Back after logging off in flight the word comes a second after the join, while the
    /// world still loads: the jump took the loading camera there, and the player was never put anywhere.
    /// </summary>
    private void SetOut()
    {
        if (_goal is not { } goal || _leaving) return;
        // (the teleporter moves whoever has the view: never the camera of the loading screen)
        if (_me() is not { } p || !IsInstanceValid(p) || Teleporter.Instance?.ActiveTarget() != p) return;
        if (!_noGround && !p.Placed && !p.Aboard && GameClock.Now - _toldAt < InWorldSeconds) return;
        _leaving = true;
        // (back from a place without ground: it is dark still, and nobody sees the sky they hang in)
        if (_noGround && TravelCurtain.Instance is { Running: true }) Leave();
        else TravelCurtain.Play("", $"Arriving in {goal.Name}", Leave, () => _goal == null && _landing == null && !_noGround);
    }

    /// <summary>Under the curtain: out of the aircraft, and there.</summary>
    private void Leave()
    {
        _noGround = false;
        if (_goal is not { } goal || _me() is not { } p || !IsInstanceValid(p)) { _goal = null; return; }
        p.LeaveDeck();
        if (goal.Airport.Length == 0) { _goal = null; OnTheGround(goal); return; }
        var (e, n) = SwissGeodesy.ToLv95(goal.Lat, goal.Lon);
        OriginShifter.Instance?.ShiftTo(e, n);
        _goal = goal with { Until = GameClock.Now + 75 };
        Hold(p);
    }

    /// <summary>A place under the open sky there, off water and roofs: the same search as for every jump.</summary>
    private void OnTheGround(Goal g)
    {
        if (Teleporter.Instance?.TeleportTo(BodyId.Earth, g.Lat, g.Lon, g.Name) == true) _landing = g;
    }

    /// <summary>On the way down to the ground of this place: the curtain stays shut until there is one.</summary>
    private Goal? _landing;
    /// <summary>None came, and the way back is asked for: the body hangs unplaced, which is not the wait of somebody who joins.</summary>
    private bool _noGround;

    /// <summary>The jump has ended: on ground, or none came and the body hangs where it was put to wait for it.</summary>
    private void Landed()
    {
        if (_landing is not { } g) return;
        _landing = null;
        if (_me() is not { } p || !IsInstanceValid(p)) return;
        if (p.Terrain?.TryGetSurface(p.GlobalPosition, out _) != false) { Request(PassengerAsk.Landed); return; }
        GD.Print($"[passenger] no ground near {g.Name}");
        if (g.Airport.Length > 0) return;
        _noGround = true;
        Request(PassengerAsk.NoGround);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_goal is { Until: > 0 } && _me() is { } p && IsInstanceValid(p)) Hold(p);
        else SetOut();
    }

    /// <summary>Held at the gate until the building is there to stand in; on the ground outside it when it never comes.</summary>
    private void Hold(FootPlayer p)
    {
        var goal = _goal!;
        if (p.Origin is not { } origin) return;
        var at = PassengerPlaces.ArrivalAt(goal.Airport, goal.Stand, out bool never);
        if (never || GameClock.Now > goal.Until)
        {
            GD.Print($"[passenger] no gate to stand at in {goal.Name}: on the ground");
            _goal = null;
            OnTheGround(goal);
            return;
        }
        if (at is not { } a)
        {
            // its plan is still made: over the place meanwhile
            p.DebugLaunch(origin.ToWorld(GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(goal.Lat, goal.Lon, 1000)))), Vector3.Zero);
            return;
        }
        var spot = origin.ToWorld(a.At);
        var inward = origin.ToWorld(a.Toward) - spot;
        p.PlaceAt(spot + Vector3.Up * 0.15f, Mathf.Atan2(-inward.X, -inward.Z));
        p.DebugLaunch(spot + Vector3.Up * 0.15f, Vector3.Zero);
        if (AirportTerminals.Instance?.Standing.GetValueOrDefault(a.Terminal.Key) is not { } building || !building.Ready(building.ToLocal(spot), 12)) return;
        GD.Print($"[passenger] at gate {a.Gate} in {goal.Name}");
        _goal = null;
        _look = 0;
    }
}
