using Godot;
using UnitSport.Adventure;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Journey;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Playtest.Scenarios;

/// <summary>
/// What the airport scenarios (<see cref="AirportScenarios"/>, #3137) set up with: the main terminal of the airport the launch stands at,
/// places in it and round it, and the flight that fits. No gate, flight or time is written down: each is looked for in the plan and
/// the timetable as they are, so the scenarios survive another timetable or map.
/// </summary>
internal sealed class AirportStage
{
    private const int Hurry = 8;

    private readonly PlaytestContext _c;
    public FootPlayer Me { get; private set; } = null!;
    public TerminalPlace Place { get; private set; } = null!;
    public TerminalBuilding Building { get; private set; } = null!;
    public TerminalPlan Plan => Building.Shape.Plan;
    public AirportSite Site => Place.Site;
    public AirPassengers Desk => AirPassengers.Instance!;

    private AirportStage(PlaytestContext c) => _c = c;

    private static InvalidOperationException Missing(string what) => new($"{what} (launch with tools/playtest.sh airport)");

    /// <summary>Waits in real seconds: the simulation may be running faster.</summary>
    private async Task Until(Func<bool> what, double seconds, string? orFail)
    {
        double from = RealClock.Now;
        while (!what())
        {
            if (RealClock.Now - from > seconds) { if (orFail != null) throw Missing(orFail); return; }
            await _c.Wait(0.1);
        }
    }

    /// <summary>The player on foot, no journey begun, normal speed and weather, the terminal, its signs, its street side and its flights there.</summary>
    public static async Task<AirportStage> Begin(PlaytestContext c)
    {
        Bank.Scratch = true;
        var s = new AirportStage(c) { Me = await c.OnFoot() };
        if (Math.Abs(SimClock.Scale - 1) > 1e-6) c.Command("/speed 1");
        await s.Until(() => AirPassengers.Instance != null && Main() != null, 180, "no airport with a terminal here");
        s.Desk.Set(s.Me, r => { r.EndJourney(); r.Held.Clear(); });
        s.Place = Main()!;
        TerminalBuilding? there = null;
        bool Stands() => AirportTerminals.Instance?.Standing.TryGetValue(s.Place.Key, out there) == true;
        if (!Stands())
        {
            s.Me.DebugLaunch(s.Me.Origin!.ToWorld(GlobalPos.FromEcef(s.Place.Frame.ToEcef(0, 3, s.Place.Outline.Min.Y - 12))), Vector3.Zero);
            await s.Until(Stands, 240, "the terminal does not come");
        }
        s.Building = there!;
        await s.Until(() => s.Street != null && s.Ways != null && AirportFlights.Book(s.Site.Code) != null, 240, "the terminal's signs, street side or flights do not come");
        await s.Until(() => AirTraffic.Instance?.Fields.Any(f => f.Code == s.Site.Code && f.Craft.Count > 0) == true, 240, "no aircraft at the airport");
        return s;
    }

    /// <summary>The terminal with the longest kerb: the one the road signs lead to.</summary>
    private static TerminalPlace? Main() => AirportTerminals.Known.Where(p => p.Input.Role == TerminalRole.Main).OrderByDescending(p => p.Site.Landside.Kerbs
        .Where(k => k.Terminal == p.Terminal.Id && k.Line.Count > 1).Select(k => SiteGeometry.Length(k.Line)).DefaultIfEmpty(0).Max()).FirstOrDefault();

    private WayPlan? Ways => AirportInfoNode.Instance?.Infos.GetValueOrDefault(Place.Key) is { Ready: true } info ? info.Ways : null;
    private LandsideReady? Street => LandsideStore.Of(Place, Plan);

    // ---- places ------------------------------------------------------------------------------------------------------------------

    public static Vector2 Before(TerminalAnchor a, float off) => a.Frame.Out(new Vector2(0, a.D / 2 + off));

    /// <summary>On a floor of the terminal, once it is there, looking towards another point of it.</summary>
    public async Task Put(int level, Vector2 at, Vector2 toward)
    {
        var (to, look) = (AirportTerminals.At3(Plan, level, at), AirportTerminals.At3(Plan, level, toward));
        for (int k = 0; k < 60; k++)
        {
            var spot = Building.ToGlobal(to);
            Me.PlaceAt(spot + Vector3.Up * 0.15f, PlaytestContext.Facing(spot, Building.ToGlobal(look)));
            Me.Velocity = Vector3.Zero;
            await _c.Wait(0.5);
            if (Building.Ready(Building.ToLocal(Me.GlobalPosition), 12) && Me.IsOnFloor() && Me.GlobalPosition.DistanceTo(Building.ToGlobal(to)) < 1.2f) return;
        }
        throw Missing($"no floor on level {level} at {at}");
    }

    /// <summary>A few metres inside the street door nearest to the check-in, which may be a floor up.</summary>
    public async Task ToTheHall()
    {
        var desk = Plan.Anchors.First(a => a.Kind == AnchorKind.Desk && !Second(a));
        var door = Plan.Doors.Where(d => d.Kind == DoorKind.Entrance && d.To < 0).OrderBy(d => Math.Abs(d.Level - desk.Level)).ThenBy(d => d.At.DistanceTo(desk.At)).FirstOrDefault() ?? throw Missing("no door from the street");
        await Put(door.Level, door.At - door.Out * 3, door.At - door.Out * 12);
    }

    /// <summary>Whether something stands in the part of the terminal that is another country's.</summary>
    private bool Second(TerminalAnchor a) => Plan.Second != null && Plan.Zones[a.Zone].Land != null;

    /// <summary>Before security's arch, or behind it.</summary>
    public async Task AtSecurity(bool through)
    {
        var lane = Plan.Anchors.FirstOrDefault(a => a.Kind == AnchorKind.Lane && !Second(a)) ?? throw Missing("no security");
        Vector2 At(float z) => lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), z));
        await Put(lane.Level, At(through ? 5 : -5), At(through ? 12 : 0));
    }

    public async Task At(AnchorKind kind, float off)
    {
        var a = Plan.Anchors.FirstOrDefault(a => a.Kind == kind && !Second(a)) ?? throw Missing($"no {kind} here");
        await Put(a.Level, Before(a, off), a.At);
    }

    /// <summary>A point of the airport's plane in the world, on the ground there.</summary>
    public Vector3 World(SitePoint p)
    {
        var at = Me.Origin!.ToWorld(GlobalPos.FromEcef(Site.ToGeo(p, Site.Origin.H).ToEcef()));
        return at with { Y = _c.Ground(at) };
    }

    /// <summary>On foot at a point of the airport, once its ground is there.</summary>
    public async Task PutAt(SitePoint p, SitePoint toward)
    {
        for (int k = 0; k < 120; k++)
        {
            bool ground = Me.Terrain?.TryGetSurface(World(p), out _) == true;
            var at = World(p);
            Me.PlaceAt(at + Vector3.Up * 0.3f, PlaytestContext.Facing(at, World(toward)));
            Me.Velocity = Vector3.Zero;
            await _c.Wait(0.5);
            if (ground && Me.IsOnFloor() && ((Me.GlobalPosition - World(p)) with { Y = 0 }).Length() < 2) return;
        }
        throw Missing($"no ground at {p}");
    }

    private AccessWalk WalkOf(string park)
    {
        var walks = Street!.Plan.Walks;
        return walks.Walks.Find(w => walks.Places[w.Place] is { Kind: AccessPlaceKind.CarPark } p && p.Label == park) ?? throw Missing($"no marked way from {park}");
    }

    /// <summary>In a car park, where its marked way to the terminal begins.</summary>
    public async Task InThePark(string park)
    {
        var way = Street!.Plan.Walks.Whole(WalkOf(park));
        await PutAt(way[0], way[Math.Min(way.Count - 1, 1)]);
    }

    /// <summary>In a car where the road signs begin that lead to a car park.</summary>
    public async Task OnTheRoadTo(string park)
    {
        await Until(() => AirportLandside.Instance?.RoadSigns(Site) != null, 240, "the road signs do not come");
        var roads = Bots.BotDriving.LeafRoads ?? throw Missing("no roads to read");
        var road = await Task.Run(() => AirportRoadSigns.Plan(Site, roads, _ => { }) is { } routes ? SignedRoad.ToPark(routes, park, []) : throw Missing("no road signs"));
        if (road.Why.Length > 0) throw Missing(road.Why);
        var drive = SignedRoad.Driven(road.Line, 1.7);
        var (from, on) = (drive[0], drive[Math.Min(5, drive.Count - 1)]);
        await PutAt(from, on);
        await _c.Drive(CollisionScenarios.Car, World(from), PlaytestContext.Facing(World(from), World(on)));
    }

    // ---- flights -----------------------------------------------------------------------------------------------------------------

    public TerminalAnchor? ReaderOf(Flight f)
    {
        string? gate = PassengerPlaces.GateOf(Site.Code, f, out bool walk);
        return walk ? Plan.Anchors.Find(a => PassengerRules.ServiceOf(Plan, a) == CounterService.Gate && a.Ref == gate) : null;
    }

    public JetBridge? BridgeOf(Flight f) => Building.Bridges.All.FirstOrDefault(b => b.Plan.Stand == f.Stand);

    /// <summary>
    /// The flight from a gate of this terminal that can be boarded soonest, with some minutes left at the gate. What is still to wait goes by faster;
    /// <paramref name="late"/>: until only those minutes are left.
    /// </summary>
    public async Task<Flight> Boarding(Func<Flight, bool> fits, double minutes, bool late = false)
    {
        var flight = Find(fits, minutes) ?? throw Missing("no flight that fits in the next three hours");
        await HurryTo(late ? flight.At(FlightEventKind.GateClosed)!.Value.AddMinutes(-minutes) : From(flight));
        return flight;
    }

    /// <summary>From when on a flight can be boarded: now, when it is called already.</summary>
    private static DateTime From(Flight f) => f.At(FlightEventKind.Boarding) is { } b && b > AirportFlights.Now ? b : AirportFlights.Now;

    private Flight? Find(Func<Flight, bool> fits, double minutes) => AirportFlights.Book(Site.Code)!.Between(AirportFlights.Now, AirportFlights.Now.AddHours(3))
        .Where(f => !f.Arrives && !f.Cancelled && f.Stand != null && f.At(FlightEventKind.GateClosed) is { } shut && (shut - From(f)).TotalMinutes >= minutes
            && PassengerPlaces.SeatsOf(Site.Code, f) != null && ReaderOf(f) != null && fits(f))
        .OrderBy(From).ThenBy(f => f.Blocks).FirstOrDefault();

    /// <summary>The flights' clock at a moment, by running everything faster until then.</summary>
    public async Task HurryTo(DateTime then)
    {
        if (AirportFlights.Now >= then) return;
        _c.Command($"/speed {Hurry}");
        await Until(() => AirportFlights.Now >= then, 1500, "the clock does not run");
        _c.Command("/speed 1");
        await Until(() => Math.Abs(SimClock.Scale - 1) < 1e-6, 30, null);
    }

    /// <summary>A camera in a bag on the back: something to drop at a desk and to take off the belt.</summary>
    public void Pack()
    {
        if (ItemController.Instance?.Inventory is not { } pack) throw Missing("no inventory");
        if (!pack.Bag.IsEmpty) return;
        pack.Add(ItemId.HikingPack, 1);
        pack.WearBag(Enumerable.Range(0, pack.Capacity).First(i => pack[i].Id == ItemId.HikingPack));
        pack.Put(Inventory.HotbarSize + Inventory.BasePack, new ItemStack(ItemId.Camera, 1));
    }

    /// <summary>The ticket, the seat and the pass, as a desk gives them.</summary>
    public async Task CheckIn(Flight f, bool bag)
    {
        Desk.Request(PassengerAsk.Buy, Site.Code, f.Id);
        await Until(() => Desk.Record.Step == PassengerStep.Ticket, 15, $"no ticket for {f.Number}");
        Desk.Request(PassengerAsk.CheckIn, atCounter: true);
        await Until(() => Desk.Record.HasPass, 15, $"not checked in for {f.Number}");
        if (!bag) return;
        Pack();
        Desk.DropBag();
        await Until(() => Desk.Record.BagDropped, 15, "the bag is not taken");
    }

    /// <summary>At the gate of a flight that boards now, checked in, its aircraft there.</summary>
    public async Task<Flight> AtTheGate(Func<Flight, bool> fits, double minutes, bool late = false)
    {
        var f = await Boarding(fits, minutes, late);
        await CheckIn(f, bag: false);
        var reader = ReaderOf(f)!;
        await Put(reader.Level, Before(reader, 3), reader.At);
        GD.Print(FormattableString.Invariant($"[playtest] {f.Number} to {f.Other.City}, gate {reader.Ref}, stand {f.Stand}, off blocks {f.Blocks:HH:mm}, now {AirportFlights.Now:HH:mm}"));
        return f;
    }

    /// <summary>Just landed with a bag in the hold, inside a gate of this terminal.</summary>
    public async Task Landed()
    {
        var now = AirportFlights.Now;
        await Until(() => Desk.At.Airport == Site.Code, 15, "the terminal is not known here");
        // (any flight that can still be had: the bag needs a ticket to be dropped with)
        var sold = PassengerRules.Offers(AirportFlights.Book(Site.Code)!, now, 60, f => PassengerPlaces.SeatsOf(Site.Code, f)).Where(o => o.Refused == PassengerAnswer.Ok).Select(o => o.Flight).FirstOrDefault()
            ?? throw Missing("no flight to have a ticket for");
        await CheckIn(sold, bag: true);
        var from = AirportFlights.Book(Site.Code)!.Between(now.AddHours(-1), now).Where(f => f.Arrives && f.Border == BorderSide.Controlled && GateDoor(f) != null).MaxBy(f => f.Blocks)
            ?? throw Missing("nothing from abroad has landed in the last hour");
        var door = GateDoor(from)!;
        await Put(door.Level, door.At - door.Out * 2.5f, door.At - door.Out * 8);
        Desk.Set(Me, r => (r.Step, r.City, r.Trip) = (PassengerStep.Arrived, from.Other.City,
            new PassengerTrip { Airport = Site.Code, Stand = from.Stand ?? "", Gate = from.Gate ?? "", Belt = Math.Max(1, from.Belt), Border = true }));
        await Until(() => Desk.Record.Step == PassengerStep.Arrived, 5, "not landed");
    }

    private TerminalDoor? GateDoor(Flight f) => Plan.Gates.Find(g => g.Stand == f.Stand && g.Door >= 0) is { } gate && Plan.Anchors.Exists(a => a.Ref == gate.Ref && !Second(a)) ? Plan.Doors[gate.Door] : null;

    // ---- the airfield ------------------------------------------------------------------------------------------------------------

    /// <summary>Beside a stand of this terminal with a bridge, some minutes before its aircraft comes in.</summary>
    public async Task BesideAnArrival(double minutes)
    {
        var now = AirportFlights.Now;
        var f = AirportFlights.Book(Site.Code)!.Between(now.AddMinutes(minutes), now.AddHours(3))
            .Where(f => f.Arrives && !f.Cancelled && f.Stand != null && BridgeOf(f) != null && f.Turn != null).MinBy(f => f.Blocks) ?? throw Missing("no aircraft comes to a bridge in the next three hours");
        await HurryTo(f.Blocks.AddMinutes(-minutes));
        var (nose, beside) = AtStand(f.Stand!, 27, -6);
        await PutAt(beside, nose);
        GD.Print(FormattableString.Invariant($"[playtest] {f.Number} from {f.Other.City} comes to stand {f.Stand} at {f.Blocks:HH:mm}, now {AirportFlights.Now:HH:mm}"));
    }

    /// <summary>Beside an aircraft at a bridge, some minutes before it leaves.</summary>
    public async Task BesideADeparture(double minutes)
    {
        var now = AirportFlights.Now;
        var f = AirportFlights.Book(Site.Code)!.Between(now.AddMinutes(minutes), now.AddHours(3))
            .Where(f => !f.Arrives && !f.Cancelled && f.Stand != null && BridgeOf(f) != null).MinBy(f => f.Blocks) ?? throw Missing("no aircraft leaves a bridge in the next three hours");
        await HurryTo(f.Blocks.AddMinutes(-minutes));
        var (nose, beside) = AtStand(f.Stand!, 27, -6);
        await PutAt(beside, nose);
        GD.Print(FormattableString.Invariant($"[playtest] {f.Number} to {f.Other.City} leaves stand {f.Stand} at {f.Blocks:HH:mm}, now {AirportFlights.Now:HH:mm}"));
    }

    /// <summary>Snow all day until the scenario is over.</summary>
    public void Winter()
    {
        Adv3.OnClear(_c, () => { _c.Command("/weather auto"); _c.Command("/weather clear"); });
        _c.Command("/weather fall 60");
    }

    /// <summary>A stand's nose stop in the airport's plane, and a point so far to the right and ahead of the nose there.</summary>
    private (SitePoint Nose, SitePoint Beside) AtStand(string id, double right, double ahead)
    {
        var stand = Site.Stands.Find(s => s.Id == id) ?? throw Missing($"no stand {id}");
        var (sin, cos) = Math.SinCos(stand.Heading * Math.PI / 180);
        return (stand.At, new SitePoint(stand.At.X + right * cos + ahead * sin, stand.At.Y - right * sin + ahead * cos));
    }

    /// <summary>In the grass beside the longest runway, on the side without stands.</summary>
    public async Task BesideTheRunway()
    {
        var r = Site.Runways.MaxBy(r => r.Length) ?? throw Missing("no runway");
        SitePoint a = r.A.At, b = r.B.At;
        var (x, y) = ((b.X - a.X) / r.Length, (b.Y - a.Y) / r.Length);
        double side = Site.Stands.Sum(s => Math.Sign((s.At.X - a.X) * -y + (s.At.Y - a.Y) * x)) > 0 ? -1 : 1, off = side * (r.Width / 2 + 60);
        // a quarter along: near where one lands, and where the other way's take-offs are in the air
        var on = new SitePoint(a.X + (b.X - a.X) * 0.25, a.Y + (b.Y - a.Y) * 0.25);
        await PutAt(new SitePoint(on.X - y * off, on.Y + x * off), on);
    }

    /// <summary>At the controls of a light aeroplane, on a stand for general aviation no flight uses for some hours.</summary>
    public async Task InALightAeroplane()
    {
        var now = AirportFlights.Now;
        var taken = AirportFlights.Book(Site.Code)!.Between(now.AddHours(-12), now.AddHours(12)).Select(f => f.Stand).ToHashSet();
        var stand = Site.Stands.Where(s => s.Use == ApronUse.General && !taken.Contains(s.Id)).OrderBy(s => s.Size).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault() ?? throw Missing("no free stand for a light aeroplane");
        var (nose, ahead) = AtStand(stand.Id, 0, 20);
        await PutAt(nose, ahead);
        await _c.Drive(RideKind.Plane, World(nose), PlaytestContext.Facing(World(nose), World(ahead)));
    }

    /// <summary>On foot beside a taxiway near the fire engines, looking at it.</summary>
    public async Task<Vector2> ByATaxiway(float off)
    {
        await Until(() => AirCalls.Instance?.Taxiway(Site.Code) != null, 60, "no taxiway near a fire station");
        var at = AirCalls.Instance!.Taxiway(Site.Code)!.Value;
        var on = new SitePoint(at.X, at.Y);
        await PutAt(new SitePoint(at.X + off, at.Y), on);
        return at;
    }

    /// <summary>Before the door of the control tower.</summary>
    public async Task AtTheTower()
    {
        // (its look comes with the airfield round the player)
        await BesideTheRunway();
        await Until(() => TowerCabs.Door(Site.Code) != null, 240, "no control tower");
        var (at, yaw) = TowerCabs.Door(Site.Code)!.Value;
        for (int k = 0; k < 40; k++)
        {
            Me.PlaceAt(at + Vector3.Up * 0.2f, yaw);
            Me.Velocity = Vector3.Zero;
            await _c.Wait(0.5);
            if (Me.IsOnFloor() && TowerCabs.InteractionFor(Me) != null) return;
        }
        throw Missing("no way up at the tower's door");
    }

    /// <summary>At a gate whose passengers a bus takes, minutes before its first bus.</summary>
    public async Task AtABusGate()
    {
        await Until(() => AirRamp.Instance?.Planned(Site.Code) == true, 240, "the buses are not planned");
        var f = await AtAnyGate(f => AirRamp.Instance!.BusesOf(Site.Code, f.Id) is { } b && b.Trips.Exists(t => t.In.To > AirTraffic.Clock + 240));
        var bus = AirRamp.Instance!.BusesOf(Site.Code, f.Id)!.Trips.Find(t => t.In.To > AirTraffic.Clock + 60);
        if (bus != null) await HurryTo(AirTraffic.At(bus.In.From - 60));
    }

    /// <summary>At a gate from which one walks over the apron to the stairs (#3102).</summary>
    public Task AtAGateOnFoot() => AtAnyGate(f => AirportTerminals.Instance!.WayTo(Site.Code, f.Stand!).Way == UnitSport.Airports.People.ApronWay.Foot);

    /// <summary><see cref="AtTheGate"/> in whichever of the airport's buildings has such a gate, this one first.</summary>
    private async Task<Flight> AtAnyGate(Func<Flight, bool> fits)
    {
        var (place, building) = (Place, Building);
        foreach (var t in AirportTerminals.Known.Where(t => t.Site.Code == place.Site.Code).OrderBy(t => t.Key == place.Key ? 0 : 1).ThenBy(t => t.Key, StringComparer.Ordinal))
        {
            if (AirportTerminals.Instance?.Standing.TryGetValue(t.Key, out var there) != true) continue;
            (Place, Building) = (t, there!);
            if (Find(fits, 6) != null) break;
            (Place, Building) = (place, building);
        }
        return await AtTheGate(fits, 6);
    }
}
