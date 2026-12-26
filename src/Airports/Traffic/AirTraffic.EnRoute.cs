using System.Text.Json;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// The aircraft between two airports with somebody aboard (#2935). An airport's aircraft goes out of its hands at the end of the climb;
/// with nobody aboard that is the last of it. With somebody, the same body flies on, along a <see cref="FlightPath"/>: worked out by the
/// deciding peer, told once, and flown by every peer from the clock alone, so that no airport has to stay awake for it. Is the
/// destination an airport of this world, its controller gives it a landing (<see cref="AirportTraffic.Expect"/>), the way is made anew to
/// end where that approach begins, and from there on it is that airport's aircraft: still the same body, with its deck, its seats and
/// everybody in them. Else it comes down towards the destination, and whoever is aboard is put on the ground there (<c>AirPassengers</c>).
/// </summary>
public partial class AirTraffic
{
    public sealed class EnRoute
    {
        public required int Id { get; init; }
        /// <summary>The name of the aircraft one is in.</summary>
        public required string Body { get; init; }
        public required AircraftCard Card { get; init; }
        public required AircraftDress Dress { get; init; }
        /// <summary>ICAO of the airport it left, and of the one it goes to when that is in this world ("" else).</summary>
        public required string From { get; init; }
        public string To { get; internal set; } = "";
        public required string City { get; init; }
        /// <summary>The ways it was given; each holds from its start until the next one's.</summary>
        internal readonly List<FlightPath> Ways = [];
        /// <summary>The last one ends where <see cref="To"/>'s approach begins, and that airport has it from then on.</summary>
        public bool Lands { get; internal set; }
        public VehicleBody? Plane { get; internal set; }
        /// <summary>When its way ends, s of <see cref="Clock"/>.</summary>
        public double Due => Ways[^1].Leg.End;

        // the deciding peer's
        internal Flight? Leaves, Arrives;
        internal string Stand = "", Bound = "";
        internal Task<FlightPath>? Finding;
        internal Slot? For;
        internal double Lead, First, Empty;
        internal DateTime NotBefore;

        internal FlightPath WayAt(double t)
        {
            for (int i = Ways.Count - 1; i > 0; i--) if (Ways[i].Leg.Start <= t) return Ways[i];
            return Ways[0];
        }

        public FlightPose At(double t) => WayAt(t).At(t);

        internal void Go(FlightPath way, double now)
        {
            // one not begun yet is not flown any more
            Ways.RemoveAll(w => w.Leg.Start >= way.Leg.Start);
            Ways.Add(way);
            while (Ways.Count > 2 && Ways[1].Leg.Start <= now) Ways.RemoveAt(0);
        }

        public GlobalPos Where(double t) => GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(At(t).Place));
    }

    private readonly Dictionary<int, EnRoute> _enRoute = [];
    private int _flights;
    /// <summary>The aircraft on their way from one place to another with somebody aboard.</summary>
    public IReadOnlyCollection<EnRoute> UnderWay => _enRoute.Values;

    /// <summary>The one a vehicle is, by the vehicle's name; null for one that is an airport's.</summary>
    public EnRoute? EnRouteOf(string body)
    {
        foreach (var e in _enRoute.Values) if (e.Body == body && (!e.Lands || Clock < e.Due)) return e;
        return null;
    }

    /// <summary>The airport's aircraft a vehicle is, by the vehicle's name.</summary>
    public (Field Field, Craft Craft)? CraftOf(string body)
    {
        foreach (var f in _fields)
            foreach (var c in f.Craft.Values)
                if (c.Body is { } b && IsInstanceValid(b) && b.Name == body) return (f, c);
        return null;
    }

    public Field? FieldOf(string code)
    {
        foreach (var f in _fields) if (f.Code == code) return f;
        return null;
    }

    // ---- where it is ------------------------------------------------------------------------------------

    /// <summary>Whether it is flown by its way now rather than by an airport.</summary>
    private static bool Flown(EnRoute e, double now) => now >= e.Ways[0].Leg.Start && !(e.Lands && now >= e.Due);

    private bool Flown(VehicleBody body, double now)
    {
        foreach (var e in _enRoute.Values) if (e.Plane == body) return Flown(e, now);
        return false;
    }

    /// <summary>Each physics step, on every peer.</summary>
    private void MoveEnRoute(WorldOrigin origin, double now)
    {
        foreach (var e in _enRoute.Values)
        {
            if (e.Plane is not { } body || !IsInstanceValid(body) || body.IsQueuedForDeletion()) { e.Plane = null; continue; }
            if (!body.IsNodeReady()) continue;
            // (at the end of a way that is an airport's from there on it goes straight on until that airport's word is here)
            if (!Flown(e, now) && (now < e.Ways[0].Leg.Start || CraftOf(e.Body) is { Craft.Track.Any: true })) continue;
            var p = e.At(now);
            var at = origin.ToWorld(GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(p.Place)));
            var enu = new Basis(Vector3.Up, -(float)p.Heading) * new Basis(Vector3.Right, (float)p.Pitch) * new Basis(Vector3.Forward, (float)p.Bank);
            body.RailMove(at, new Basis(origin.WorldTurn(at, enu.GetRotationQuaternion())),
                origin.WorldOfEnu(at, new Vector3((float)(Math.Sin(p.Heading) * p.Speed), (float)p.Climb, -(float)(Math.Cos(p.Heading) * p.Speed))), Cruising(e, p, now));
        }
    }

    private static VehicleBody.RailParts Cruising(EnRoute e, in FlightPose p, double now)
    {
        var lights = Avatar.AirlinerLights.Nav | Avatar.AirlinerLights.Beacon | Avatar.AirlinerLights.Strobe | (p.H < 3000 ? Avatar.AirlinerLights.Landing : 0);
        double spool = p.Climb > 0 ? Math.Min(0.85, 0.68 + p.Climb * 0.02) : Math.Max(0.38, 0.68 + p.Climb * 0.036);
        return new(0f, e.Lands && e.Due - now < 20 ? 1 : 0, 0f, (float)spool, true, false, true, lights);
    }

    // ---- the ends of a way ------------------------------------------------------------------------------

    /// <summary>A place on an airport's rails as the end of a way: to the same height every peer has it at (<see cref="Place"/>).</summary>
    private static FlightEnd EndOf(Field f, double x, double y, double h, double heading, double speed, double climb, double pitch, double bank)
    {
        var g = Ellipsoid.Wgs84.ToGeodetic(f.Frame.ToEcef(x, 0, -y));
        return new(g.LatDeg, g.LonDeg, Level(f.Wire, x, y) + h, heading, speed, climb, pitch, bank);
    }

    private static FlightEnd EndOf(Field f, in RailPose p, double speed, double climb) => EndOf(f, p.X, p.Y, p.H, p.Heading, speed, climb, p.Pitch, p.Bank);

    private static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, d = (lon2 - lon1) * r;
        return Math.Atan2(Math.Sin(d) * Math.Cos(lat2 * r), Math.Cos(lat1 * r) * Math.Sin(lat2 * r) - Math.Sin(lat1 * r) * Math.Cos(lat2 * r) * Math.Cos(d));
    }

    private static (double Speed, double Ceiling) Usual(AircraftType t) => t.Propellers ? (140, 6500) : t.Size > StandSize.C ? (250, 11300) : (230, 10700);

    private static PyramidGround? s_pyramid;
    private static readonly object s_pyramidLock = new();

    /// <summary>The ground's height anywhere, coarse, for a worker; null where nothing is known.</summary>
    private static Func<double, double, double?>? GroundAnywhere()
    {
        if (UnitSport.World.Globe.DataSource is not { Count: > 0 } source) return null;
        return (lat, lon) => { lock (s_pyramidLock) return (s_pyramid ??= new PyramidGround(source, 8)).HeightAt(Ellipsoid.Wgs84.ToEcef(new Geodetic(lat, lon, 0))); };
    }

    // ---- the deciding peer --------------------------------------------------------------------------------

    /// <summary>How long before it is there its landing is settled, s; how long it waits in the air for one; how long it stays with nobody aboard.</summary>
    private const double Settles = 12 * 60, Waits = 40 * 60, Deserted = 6;
    /// <summary>The airport it goes to wakes this long before, s.</summary>
    private const double WakesFor = 16 * 60;

    /// <summary>Real seconds as they pass on the flights' clock.</summary>
    private static double Pace => Math.Max(1, SimClock.Scale);

    /// <summary>
    /// Out of the airport's hands at the end of its track, with somebody aboard: on to where its flight goes. One that was turned away
    /// from here comes back here.
    /// </summary>
    private void SetOff(Field f, Craft c, Flight flight)
    {
        if (c.Body is not { } body || !c.Track.Any || EnRouteOf(body.Name) != null) return;
        var last = c.Track.Last;
        var to = flight.Arrives || flight.Other is { Lat: 0, Lon: 0 } ? f.Wire.Info : flight.Other;
        var field = FieldOf(to.Icao);
        var e = new EnRoute
        {
            Id = ++_flights, Body = body.Name, Card = c.Card, Dress = c.Dress, From = f.Code, To = field?.Code ?? "", City = to.City, Leaves = flight.Arrives ? null : flight, Plane = body,
            Arrives = flight.Arrives ? flight with { Id = flight.Id + " again", Stand = null } : ArrivalOf(flight, f.Wire.Info),
        };
        var from = EndOf(f, last.X, last.Y, last.H, last.Heading, last.Speed, last.Vz, last.Pitch, last.Bank);
        var (speed, ceiling) = Usual(c.Dress.Type);
        // straight on at first: a way that sees the ground is found meanwhile
        e.Go(FlightPath.Find(from, Over(from, to, field, null), last.T, 0, speed, ceiling, straight: 15_000), last.T);
        e.First = e.Due;
        _enRoute[e.Id] = e;
        Tell(e);
        GD.Print(FormattableString.Invariant($"[airtraffic] {c.Card.Callsign} flies on to {to.City} ({(field != null ? field.Code : "no airport here")}) with somebody aboard, {e.Ways[0].Length / 1000:0} km, {(e.Due - last.T) / 60:0} min"));
        double wished = field != null && e.Arrives is { } a ? (a.Runway - DateTime.UnixEpoch).TotalSeconds - 210 : 0;
        Seek(e, Clock, way => way.Leg.To, wished);
    }

    /// <summary>The arrival a departure from here is where it goes; null where that is no airport of this world.</summary>
    public Flight? ArrivalOf(Flight departure, AirportInfo home) =>
        FieldOf(departure.Other.Icao) is { } to ? OnwardFlight.Arrival(departure, home, to.Wire.Info, AirportFlights.Book(to.Code), to.Wire.Facilities.Belts) : null;

    /// <summary>Over the destination, still well up: for one whose landing is not known yet, or that never will.</summary>
    private static FlightEnd Over(in FlightEnd from, AirportInfo to, Field? field, Func<double, double, double?>? ground)
    {
        double level = field?.Wire.H ?? ground?.Invoke(to.Lat, to.Lon) ?? 500;
        return new(to.Lat, to.Lon, Math.Max(0, level) + 1500, Bearing(from.Lat, from.Lon, to.Lat, to.Lon), 110, -5, 0.05);
    }

    /// <summary>On a worker: a better way from a moment from now on, to the end <paramref name="to"/> makes of the one it has.</summary>
    private void Seek(EnRoute e, double now, Func<FlightPath, FlightEnd> to, double due, Slot? slot = null)
    {
        double start = now + e.Lead;
        var way = e.WayAt(start);
        var (speed, ceiling) = Usual(e.Dress.Type);
        e.For = slot;
        e.Finding = Task.Run(() => FlightPath.Find(way.EndAt(start), to(way), start, due, speed, ceiling, GroundAnywhere(), onTime: slot != null));
    }

    /// <summary>Four times a second.</summary>
    private void LookEnRoute(double now, double delta)
    {
        if (_enRoute.Count == 0) return;
        foreach (var e in _enRoute.Values.ToList())
        {
            e.Lead = Math.Max(e.Lead, 4 * Pace + 1);
            // nobody left in it: gone, as any other aircraft up there
            // (bots alone are not flown on for: theirs is over with it)
            e.Empty = _people.Contains("v:" + e.Body) ? 0 : e.Empty + delta;
            if (e.Empty > Deserted) { End(e, theirs: false); continue; }
            // the airport's from here on
            if (e.Lands && now > e.Due + 1 && CraftOf(e.Body) is { Craft.Track.Any: true }) { End(e, theirs: true); continue; }
            if (e.Finding is { IsCompleted: true } done)
            {
                var slot = e.For;
                (e.Finding, e.For) = (null, null);
                if (!done.IsCompletedSuccessfully) GD.PushError($"[airtraffic] {e.Card.Callsign}: {done.Exception?.GetBaseException()}");
                else if (done.Result is var way && way.Leg.Start < now + 0.5 * Pace) { e.Lead *= 2; if (slot is { } same) Given(e, same, now); }   // too late to turn into it
                else if (slot is { } its && way.Leg.End > Seconds(its.At) + 0.01) e.NotBefore = At(way.Leg.End + 60);
                else
                {
                    e.Go(way, now);
                    if (slot is { } given) (e.Lands, e.Stand) = (true, given.Stand);
                    Tell(e);
                    GD.Print(FormattableString.Invariant($"[airtraffic] {e.Card.Callsign}: {way.Length / 1000:0} km more to {e.City}, there at {At(way.Leg.End):HH:mm:ss}{(slot is { } s ? $" for runway {s.Runway} and stand {s.Stand}" : "")}{(way.Leg.Loops > 0 ? $", {way.Leg.Loops} circles" : "")}, over the ground by {way.Clears(GroundAnywhere() ?? ((_, _) => null)):0} m"));
                }
            }
            if (e.To == "" || e.Lands || e.Finding != null || now < e.Due - 45 * Pace - e.Lead) continue;
            // no landing yet: round and round, and after a long time down as where there is no airport
            if (now > e.First + Waits) { GD.Print($"[airtraffic] {e.Card.Callsign}: {e.To} has no room for it"); e.To = ""; Tell(e); }
            else Seek(e, now, w => w.Leg.To, Math.Max(e.Due, now) + 240 * Pace);
        }
    }

    private static double Seconds(DateTime t) => (t - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>The airport it goes to has given it a landing: there, at that moment.</summary>
    private void Given(EnRoute e, Slot slot, double now)
    {
        if (FieldOf(e.To) is not { } f) return;
        var end = EndOf(f, slot.Pose, slot.Speed, slot.Climb);
        Seek(e, now, _ => end, Seconds(slot.At), slot);
    }

    /// <summary>Those on their way to an airport, for its controller.</summary>
    private Expected[] Coming(Field f, double now)
    {
        if (_enRoute.Count == 0) return [];
        var l = new List<Expected>();
        foreach (var e in _enRoute.Values)
        {
            if (e.To != f.Code || e.Arrives is not { } flight) continue;
            var way = e.Ways[^1];
            var (speed, ceiling) = Usual(e.Dress.Type);
            // (time for the way there to be found, besides)
            double start = Math.Max(now + e.Lead * 2 + 2 * Pace, way.Leg.Start);
            l.Add(new Expected(e.Id, flight.Aircraft, flight, (pose, v, climb) => At(FlightPath.Soonest(way.EndAt(start), EndOf(f, pose, v, climb), start, speed, ceiling)),
                At(e.First - Settles), e.NotBefore) { Body = e.Body });
        }
        return [.. l];
    }

    /// <summary>Whether an airport is to be awake for one that comes.</summary>
    private bool Awaits(Field f, double now)
    {
        foreach (var e in _enRoute.Values) if (e.To == f.Code && now > e.Due - WakesFor) return true;
        return false;
    }

    /// <param name="theirs">The body goes on as an airport's.</param>
    private void End(EnRoute e, bool theirs)
    {
        _enRoute.Remove(e.Id);
        if (!theirs && e.Plane is { } body && IsInstanceValid(body)) body.QueueFree();
        GD.Print($"[airtraffic] {e.Card.Callsign}: {(theirs ? $"{e.To} has it" : "nobody is aboard any more")}");
        if (_server && Online) foreach (long peer in _told) RpcId(peer, MethodName.FliesNoMore, e.Id);
    }

    // ---- the wire -----------------------------------------------------------------------------------------

    /// <summary>What a flight between two airports is told as. The ways are what every peer works its place out from.</summary>
    private sealed record EnRouteWire(int Id, string Body, string Type, string Airline, string Callsign, string From, string To, string City, bool Lands, FlightLeg[] Ways);

    private void Tell(EnRoute e)
    {
        if (!_server || !Online) return;
        foreach (long peer in _told) Tell(e, peer);
    }

    private void Tell(EnRoute e, long peer) => RpcId(peer, MethodName.Flies, JsonSerializer.Serialize(
        new EnRouteWire(e.Id, e.Body, e.Card.Type, e.Card.Airline, e.Card.Callsign, e.From, e.To, e.City, e.Lands, [.. e.Ways.Select(w => w.Leg)])));

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Flies(string text)
    {
        EnRouteWire? w = null;
        try { w = JsonSerializer.Deserialize<EnRouteWire>(text); }
        catch (JsonException) { }
        if (w?.Ways is not { Length: > 0 and < 8 }) return;
        if (!_enRoute.TryGetValue(w.Id, out var e))
            e = new EnRoute { Id = w.Id, Body = w.Body, Card = new AircraftCard(0, w.Type, w.Airline, w.Callsign), Dress = AircraftDress.Of(w.Type, w.Airline), From = w.From, City = w.City };
        double now = Clock;
        foreach (var leg in w.Ways)
            if (!e.Ways.Exists(x => x.Leg == leg) && FlightPath.Of(leg) is { } way) e.Go(way, now);
        if (e.Ways.Count == 0) return;
        (e.To, e.Lands) = (w.To, w.Lands);
        _enRoute[w.Id] = e;
        e.Plane ??= VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(w.Body);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void FliesNoMore(int id) => _enRoute.Remove(id);
}
