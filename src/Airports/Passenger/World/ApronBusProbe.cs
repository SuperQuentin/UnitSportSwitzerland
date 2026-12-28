using System.Globalization;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// <c>--apronbus A|B|SOLO</c> (#3010; online driven by <c>tools/apronbuscheck.sh</c>): with a ticket for a flight on a stand without a bridge, out by the
/// gate's door into its bus, along to the aircraft, up its stairs; then with a landed flight's bus to the terminal and in by the door. <b>A</b> and <b>B</b>
/// ride together, each at its own place in the bus, and each must see the other there all the way. <c>--passengershots DIR</c>: pictures.
/// </summary>
public partial class ApronBusProbe : PassengerProbe
{
    public new static string? Role => RoleArg("--apronbus");
    private protected override string? RoleNow => Role;

    public ApronBusProbe(ItemController items) : base(items, "apronbus", "AB") { }
    public ApronBusProbe() : this(null!) { }

    /// <summary><c>--airportbuses</c>, a check's: the airport with nothing but the stands a bus goes to, by a name
    /// whose rule brings it aircraft with a cabin (the airlines are drawn by it).</summary>
    public static AirportSite ByBus(AirportSite site)
    {
        var made = AirportSite.FromJson(site.ToJson());
        made.Code = "LSXG";
        made.Stands.RemoveAll(s => s.Kind == StandKind.Contact || s.Use == ApronUse.Cargo);
        return made;
    }

    /// <summary><c>--airportfoot</c>, a check's: the airport with one floor and no bridge, whose passengers walk to its stands (#3102).</summary>
    public static AirportSite ByFoot(AirportSite site)
    {
        var made = AirportSite.FromJson(site.ToJson());
        made.Code = "LSXG";
        made.Stands.RemoveAll(s => s.Kind != StandKind.Contact || s.Use == ApronUse.Cargo);
        made.JetBridges.Clear();
        foreach (var t in made.Terminals) t.Levels = 1;
        return made;
    }

    private static readonly double Fast = CmdArgs.Double("--checkspeed") ?? 8;
    private string _airport = "";
    private bool _listed;
    private int _told;
    private AirRamp Ramp => AirRamp.Instance!;
    private int Mine => _role == "B" ? 1 : 0;
    private static readonly string s_only = CmdArgs.Value("--apronbusonly", notFlag: true) ?? "leave,land";

    private async Task Pace(double speed)
    {
        if (_role == "B" || Math.Abs(SimClock.Scale - speed) < 1e-6) return;
        if (Solo) SimClock.Schedule(speed, ClockSync.ServerNow);
        else if (await LogIn("test")) Chat!.Send(F($"/speed {speed}"));
        Expect(await Until(() => Math.Abs(SimClock.Scale - speed) < 1e-6, 20 * Math.Max(1, speed)), F($"the simulation at x{speed}"));
    }

    private protected override async Task Play()
    {
        _airport = Desk.At.Airport;
        Expect(await Until(() => AirRamp.Instance != null && Ramp.Planned(_airport), 200), "the airport's buses are planned");
        if (_failures > 0) return;
        if (s_only.Contains("land", StringComparison.Ordinal)) await Land();
        if (s_only.Contains("leave", StringComparison.Ordinal)) await Leave();
        if (s_only.Contains("foot", StringComparison.Ordinal))
        {
            await Foot("f", static t => t.Walkable);
            // one that is not walked into: its stairs are drawn, its people end at the door; and one that brings its own steps, if it comes (#3154)
            await Foot("g", static t => !t.Walkable && !t.OwnStairs);
            await Foot("h", static t => t.OwnStairs, must: false);
        }
        Say("done");
    }

    /// <summary>A flight whose people walk over the apron (#3102): out of the gate, round the aircraft, up its stairs.</summary>
    private async Task Foot(string shot, Func<global::UnitSport.Airports.Fleet.AircraftType, bool> kind, bool must = true)
    {
        var known = AirportTerminals.Known.Where(t => t.Site.Code == _airport).ToList();
        bool Walks(Flight f) => f is { Cancelled: false, Cargo: false, Arrives: false, Stand: { } s } && AirportTerminals.Instance!.WayTo(_airport, s).Way == People.ApronWay.Foot
            && kind(global::UnitSport.Airports.Fleet.AircraftDress.Of(f).Type);
        Flight? flight = null;
        foreach (var place in known)
        {
            TerminalBuilding? there = null;
            if (AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out there) != true)
            {
                Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(0, 3, place.Outline.Min.Y - 12))), Vector3.Zero);
                await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out there) == true, 60);
            }
            var now = AirportFlights.Now;
            if (there == null || AirportFlights.Book(_airport)!.Between(now, now.AddHours(20)).Where(f => Walks(f) && f.At(FlightEventKind.Boarding) > now && there.Shape.Ways.ContainsKey(f.Stand!)).MinBy(f => f.Blocks) is not { } its) continue;
            (_building, flight) = (there, its);
            break;
        }
        if (flight == null) { if (must) Expect(false, $"a flight leaves from a gate one walks from ({shot})"); else GD.Print($"{Log} {shot}: none leaves from a gate one walks from"); return; }
        var gate = Plan.Gates.Find(g => g.Stand == flight.Stand)!;
        var door = Plan.Doors[gate.Door];
        GD.Print($"{Log} {flight.Number}, {flight.Aircraft}, at {flight.Blocks:HH:mm} from stand {flight.Stand}, on foot from gate {gate.Ref}, {AirportTerminals.Instance!.WayTo(_airport, flight.Stand!)}");
        await Pace(Fast);
        await Until(() => AirportFlights.Now > flight.At(FlightEventKind.Boarding)!.Value.AddMinutes(-1), 7200);
        await Pace(1);
        Me!.DebugLaunch(At(door.Level, door.At + door.Out * 5 + new Vector2(-door.Out.Y, door.Out.X) * 5, 0.5f), Vector3.Zero);
        // (its boarding may be called while those who came with it still leave)
        await Pace(Fast);
        Expect(await Until(() => Ramp.StairsFrom(_airport, flight.Stand!) != null, 3600), "stairs stand at the aircraft");
        await Pace(1);
        // the stairs' own frame: their foot at +Z
        Transform3D? Up()
        {
            if (Ramp.StairsFrom(_airport, flight.Stand!) is not { } way) return null;
            var back = ((way.Foot - way.Points[^1]) with { Y = 0 }).Normalized();
            return new Transform3D(new Basis(Vector3.Up.Cross(back), Vector3.Up, back), way.Foot - back * 5.1f);
        }
        People.TerminalPeople? Hall() => People.AirportPeople.Instance?.Standing.Values.FirstOrDefault(p => IsInstanceValid(p) && p.GetParent() == _building);
        Expect(await Until(() => Hall() is { InBridge: >= 4 }, 600), $"some are on foot between aircraft and gate ({Hall()?.InBridge}, {Hall()?.Boarding} of them board)");
        if (Hall() is { Boarding: 0 } && Up() is { } down)
            await Picture(shot + "0_down_the_stairs", from: (down * new Vector3(-6, 2.4f, 9), down * new Vector3(0, 2, 0)));
        Expect(await Until(() => Hall() is { InBridge: 0 }, 1200), "all who came are in the hall before the first boards");
        if (Hall() is { } still) still.WorstMs = 0;
        await Until(() => Hall() is { Boarding: > 0 }, 2400);
        GD.Print(F($"{Log} worst step of the hall with nobody between gate and seat {Hall()?.WorstMs:0.00} ms"));
        Expect(await Until(() => Hall() is { Boarding: >= 4 }, 2400), $"they walk to the aircraft ({Hall()?.Boarding})");
        if (Hall() is not { } hall || Up() is not { } stairs) return;
        GD.Print(F($"{Log} {hall.InBridge} of {hall.People} people are on foot between gate and seat, step {hall.StepMs:0.00} ms"));
        hall.WorstMs = 0;
        var side = new Vector2(-door.Out.Y, door.Out.X);
        await Picture(shot + "1_out_of_the_gate", from: (At(door.Level, door.At + door.Out * 9 + side * 6, 2.2f), At(door.Level, door.At + door.Out * 2, 1)));
        await Picture(shot + "2_over_the_apron", from: (stairs * new Vector3(-10, 7, 20), (stairs * new Vector3(0, 0, 6)).Lerp(At(door.Level, door.At + door.Out * 2, 0), 0.4f)));
        await Until(() => hall.Boarding >= 8, 400);   // (some go out three minutes before the first group)
        await Picture(shot + "3_up_the_stairs", from: (stairs * new Vector3(-6, 2.4f, 9), stairs * new Vector3(0, 2, 0)));
        GD.Print(F($"{Log} {hall.Boarding} board, worst step of the hall since {hall.WorstMs:0.00} ms"));
    }

    /// <summary>The first bus from now on of a flight that arrives or leaves, and the building and the door it is from.</summary>
    private (Flight F, BusTrip T, (string Terminal, string Gate) At)? Next(bool arrives, double from)
    {
        (Flight, BusTrip, (string, string))? best = null;
        double first = double.MaxValue;
        var now = AirTraffic.At(AirTraffic.Clock);
        var gates = TerminalPlace.BusGates(AirportTerminals.Known.First(t => t.Site.Code == _airport).Site);
        foreach (var f in AirportFlights.Book(_airport)!.Between(now.AddHours(-1), now.AddHours(20)))
        {
            if (f.Arrives == arrives && !_listed)
                GD.Print($"{Log} {f.Number} {f.Direction} {f.Blocks:HH:mm} {f.Aircraft} stand {f.Stand} gate {(f.Stand is { } at && gates.TryGetValue(at, out var g) ? g.Gate : "-")} buses {Ramp.BusesOf(_airport, f.Id)?.Trips.Count ?? 0} seats {PassengerPlaces.SeatsOf(_airport, f)}{(f.Cancelled ? " cancelled" : "")}");
            if (f.Arrives != arrives || f.Cancelled || f.Stand is not { } stand || Ramp.BusesOf(_airport, f.Id) is not { } its) continue;
            if (!gates.TryGetValue(stand, out var gate)) continue;
            foreach (var t in its.Trips)
                if (t.In.From > from && t.In.From < first && (arrives || PassengerPlaces.SeatsOf(_airport, f) != null)) (first, best) = (t.In.From, (f, t, gate));
        }
        _listed = true;
        return best;
    }

    /// <summary>To the building a gate is in, and its door to the buses.</summary>
    private async Task<TerminalDoor?> DoorOf((string Terminal, string Gate) at)
    {
        var place = AirportTerminals.Known.First(t => t.Site.Code == _airport && t.Terminal.Id == at.Terminal);
        TerminalBuilding? there = null;
        if (AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out there) != true)
        {
            Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(0, 3, place.Outline.Min.Y - 12))), Vector3.Zero);
            await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out there) == true, 200);
        }
        if (there != null) _building = there;
        var door = there?.Shape.Plan.Doors.Find(d => d.Kind == DoorKind.Apron && d.Ref == at.Gate);
        Expect(door != null, $"gate {at.Gate} of {place.Key} has a door to the buses");
        return door;
    }

    private Vector3 At(int level, Vector2 at, float up = 0) => _building.ToGlobal(AirportTerminals.At3(Plan, level, at) + Vector3.Up * up);
    private static string Clock(double t) => AirTraffic.At(t).ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Straight to a place that may move, on one's own feet.</summary>
    private async Task<bool> To(Func<Vector3> goal, double seconds, float near = 0.3f)
    {
        bool There() => ((goal() - Me!.GlobalPosition) with { Y = 0 }).Length() < near;
        Me!.WalkControls = () => There() ? (Vector3.Zero, false) : (((goal() - Me.GlobalPosition) with { Y = 0 }).Normalized(), false);
        bool ok = await Until(There, seconds);
        Me.WalkControls = null;
        if (!ok) GD.Print(F($"{Log} stuck {((goal() - Me.GlobalPosition) with { Y = 0 }).Length():F1} m before it, in the building's frame {_building.ToLocal(Me.GlobalPosition)}, deck '{Me.DeckOn}'"));
        return ok;
    }

    private float DoorAt => RampModels.BusDoorsAt[1 + Mine];
    private Vector3 InBus => new(Mine == 0 ? 0.35f : -0.35f, 0, -DoorAt + 0.2f);

    // ---- to the aircraft --------------------------------------------------------------------------------------------------------

    private async Task Leave()
    {
        // (time enough for the ticket: the gate's buses come half an hour before)
        if (Next(false, AirTraffic.Clock + 90) is not var (flight, trip, gate)) { Expect(false, "a flight leaves by bus"); return; }
        if (await DoorOf(gate) is not { } door) return;
        GD.Print(F($"{Log} {flight.Number} at {flight.Blocks:HH:mm} from stand {flight.Stand}, gate {door.Ref}: buses {string.Join(", ", Ramp.BusesOf(_airport, flight.Id)!.Trips.Select(t => $"{Clock(t.In.From)}-{Clock(t.In.To)} there {Clock(t.Out.From)}"))}; now {Clock(AirTraffic.Clock)}"));
        await Pace(Fast);
        // it is on sale from some hours before on
        for (int k = 0; k < 400 && Desk.Record.Step != PassengerStep.Ticket; k++)
        {
            Desk.Request(PassengerAsk.Buy, _airport, flight.Id);
            await Until(() => Desk.Record.Step == PassengerStep.Ticket, 20);
        }
        Desk.Request(PassengerAsk.CheckIn);
        Expect(await Until(() => Desk.Record.HasPass, 20), $"checked in, seat {Desk.Record.SeatName}");
        var reader = Plan.Anchors.Find(a => PassengerRules.ServiceOf(Plan, a) == CounterService.Gate && a.Ref == door.Ref);
        Expect(reader != null, $"gate {door.Ref} has a reader");
        if (reader == null) return;
        await Put(reader.Level, reader.Frame.Out(new Vector2(Mine * 0.7f, reader.D / 2 + 0.7f)));
        Expect(await Until(() => PassengerRules.Boards(flight, AirportFlights.Now) || AirTraffic.Clock > trip.In.From - 40, 7200), "boarding is called");
        await Pace(1);
        // the first bus that is still to be caught
        if (Ramp.BusesOf(_airport, flight.Id)!.Trips.Find(t => t.In.To - AirTraffic.Clock > 40) is not { } mine) { Expect(false, "a bus is still to come after boarding is called"); return; }
        trip = mine;
        Me!.TryInteract();
        Expect(await Until(() => Desk.Record.Step == PassengerStep.Boarded, 10), $"the pass is read ({Desk.Word})");
        Expect(await Until(() => Desk.Bus is BusNews.Comes or BusNews.Stands && Desk.NextText.Contains("bus", StringComparison.Ordinal), 20), $"and the bus is spoken of: {Desk.NextText}");
        await Picture("b1_gate");
        Vector3 Inside() => At(door.Level, door.At - door.Out * 1.6f + new Vector2(-door.Out.Y, door.Out.X) * (Mine - 0.5f) * 1.1f);
        Vector3 Outside() => At(door.Level, door.At + door.Out * 1.2f + new Vector2(-door.Out.Y, door.Out.X) * (Mine - 0.5f) * 1.1f);
        await Put(door.Level, door.At - door.Out * 2.2f + new Vector2(-door.Out.Y, door.Out.X) * (Mine - 0.5f) * 1.1f);
        if (trip.In.From - AirTraffic.Clock > 60)
        {
            // boarding is called a quarter of an hour before the first one comes
            await Pace(Fast);
            await Until(() => AirTraffic.Clock > trip.In.From - 45, 7200);
            await Pace(1);
        }
        Expect(await Until(() => Ramp.Find(_airport, trip) is { Host.DeckReady: true, Host.DeckDoors: not 0 }, 400), $"the bus stands there, its doors open ({Clock(AirTraffic.Clock)})");
        if (Ramp.Find(_airport, trip) is not var (host, _)) { Expect(false, "its bus is there"); return; }
        Expect(await Until(() => Desk.Bus == BusNews.Stands, 5), $"said too: {Desk.NextText}");
        var stop = host.GlobalPosition;
        await Picture("b2_bus_at_the_gate", from: Beside(host, trip.First, 13, 4.5f, -9));
        Expect(await To(Inside, 20) && await To(Outside, 20), "out by the gate's door");
        // round a corner of the building it is not straight on
        var (off, by) = Ramp.StopOf(_airport, trip);
        if (off > BusWords.Outside)
        {
            GD.Print(F($"{Log} the bus stops {off:F0} m from the door, at '{by}': put beside it"));
            Me.DebugLaunch(host.ToGlobal(new Vector3(trip.First * (RampModels.BusHalf + 1), 0.4f, -DoorAt)), Vector3.Zero);
            await Until(() => Me.IsOnFloor(), 5);
        }
        Expect(await Board(host, trip.First), "into the bus");
        Expect(Me.DeckOn == host.DeckKey, $"aboard of it ({Me.DeckOn})");
        Expect(await Until(() => Desk.Bus == BusNews.Rides, 5), $"it is the right one: {Desk.NextText}");
        await Picture("b3_in_the_bus", from: (host.ToGlobal(new Vector3(0.2f, 1.75f, 2.4f)), host.ToGlobal(new Vector3(-0.1f, 1.35f, -5))));
        await Ride(host, trip, stop);
        Expect(await Until(() => Desk.Bus == BusNews.There, 10), $"said where to go: {Desk.NextText}");
        await Picture("b5_at_the_aircraft", from: Beside(host, -trip.Second, 9, 5, 7));
        Expect(await Alight(host, trip.Second), "out at the aircraft");
        Expect(await Until(() => Ramp.StairsAt(_airport, flight.Stand!) != null, 60), "stairs stand at it");
        if (Ramp.StairsAt(_airport, flight.Stand!) is not { } stairs) return;
        // round the bus's end, whatever side its doors are; there may be but 2 m between it and the stairs
        Expect(await To(() => stairs.ToGlobal(StairsWalk.Before), 90, 0.5f), "to the foot of the stairs");
        if (Drawn("climb") && AirTraffic.Clock < trip.Out.From + (trip.Out.To - trip.Out.From) * 0.6)
        {
            Expect(await Until(() => Ramp.Climbing(_airport).On >= 3, 60), $"others climb the stairs too ({Ramp.Climbing(_airport).On})");
            GD.Print(F($"{Log} {Ramp.Climbing(_airport).On} on the stairs, the buses' people {Ramp.Climbing(_airport).Ms:0.00} ms"));
            await Picture("b6_on_the_stairs", from: (stairs.ToGlobal(new Vector3(-6, 2.4f, 8)), stairs.ToGlobal(new Vector3(0, 2, 0))));
        }
        await Picture("b6_stairs", from: (stairs.ToGlobal(new Vector3(7, 3.5f, 13)), stairs.ToGlobal(new Vector3(0, 2, 0))));
        Me.WalkControls = () => (((stairs.ToGlobal(StairsWalk.Goal(stairs.ToLocal(Me.GlobalPosition))) - Me.GlobalPosition) with { Y = 0 }).Normalized(), false);
        bool up = await Until(() => PassengerPlaces.AboardAircraft(Me.DeckOn), 60);
        Me.WalkControls = null;
        if (!up) GD.Print(F($"{Log} in the stairs' frame at {stairs.ToLocal(Me.GlobalPosition)}"));
        Expect(up, $"up the stairs and into the cabin (deck '{Me.DeckOn}')");
        await Until(() => Desk.Next == PassengerNext.Sit, 5);
        Expect(Desk.Next == PassengerNext.Sit, $"to the seat: {Desk.NextText}");
        Say("in the cabin");
        if (!Solo) Expect(await Heard(Other, "in the cabin", 60), "the other one is in it too");
        // a server's bot may still be on the stairs, or in the second bus: with the last player gone its aircraft and stairs go too
        if (CmdArgs.Has("--apronbusbot")) Expect(await Until(BotSeated, 420), "the server's bot has come by bus too, and sits");
        Desk.Request(PassengerAsk.GiveUp);
        await Until(() => !Desk.Record.Travels, 5);
    }

    private bool BotSeated()
    {
        foreach (var p in FootPlayer.InTree) if (p.Npc && p.PoseKind == FootPlayer.PoseSit && p.DeckOn == Me!.DeckOn) return true;
        return false;
    }

    private string Other => _role == "A" ? "B" : "A";
    // (at an aircraft from the side away from it: on the other the camera stood in its fuselage)
    private static (Vector3, Vector3) Beside(ApronBusHost host, int side, float off, float up, float ahead) =>
        (host.ToGlobal(new Vector3(side * off, up, -5 - ahead)), host.ToGlobal(new Vector3(0, 1.4f, -4)));

    /// <summary>In by its door; others go in too, and who is pushed off tries once more.</summary>
    private async Task<bool> Board(ApronBusHost host, int side)
    {
        if (await In(host, side)) return true;
        GD.Print($"{Log} not in at the first try");
        return await In(host, side);
    }

    private async Task<bool> In(ApronBusHost host, int side) =>
        await To(() => host.ToGlobal(new Vector3(side * (RampModels.BusHalf + 1), 0, -DoorAt)), 40) && await To(() => host.ToGlobal(new Vector3(0, 0, -DoorAt)), 15) && await To(() => host.ToGlobal(InBus), 10, 0.2f);

    private async Task<bool> Alight(ApronBusHost host, int side) =>
        await To(() => host.ToGlobal(new Vector3(0, 0, -DoorAt)), 10) && await To(() => host.ToGlobal(new Vector3(side * (RampModels.BusHalf + 1.3f), 0, -DoorAt)), 15) && await Until(() => Me!.DeckOn == "", 5);

    private float _wall, _person;

    /// <summary>How near the wall and the nearest passenger come to the eye in the bus, which stands over the body's middle.</summary>
    private void Look(ApronBusHost host, BusTrip trip)
    {
        if (Me!.DeckOn != host.DeckKey) return;
        var q = host.ToLocal(Me.GlobalPosition);
        var at = new Vector2(q.X, q.Z);
        _wall = Math.Min(_wall, RampModels.BusHalf - RampModels.BusWall - MathF.Abs(q.X));
        if (host.GetParent() is RampRig { Cabin: { } cabin }) { _person = Math.Min(_person, cabin.Nearest(at)); return; }
        // nothing is drawn without a screen: where they would stand
        for (int i = 0, n = BusCabin.Shown(trip.Aboard(host.Clock)); i < n; i++)
            if (RampModels.BusSpots[i] is var s) _person = Math.Min(_person, BusRoom.Stand(new Vector2(-s.X, -s.Z), [at], BusCabin.Room).DistanceTo(at));
    }

    /// <summary>Whether the other passengers can be counted on the stairs: a game without a window draws nobody.</summary>
    private bool Drawn(string what)
    {
        if (!Solo) return false;
        if (DisplayServer.GetName() != "headless") return true;
        GD.Print($"{Log} not looked at without a window (SHOTS=<dir>): others {what} the stairs");
        return false;
    }

    /// <summary>In the bus until its doors open at the other end: carried, and the other one seen beside.</summary>
    private async Task Ride(ApronBusHost host, BusTrip trip, Vector3 stop)
    {
        string way = trip.Visit.Arrives ? "in" : "out";
        Say($"rides {way}");
        if (!Solo) Expect(await Heard(Other, $"rides {way}", 60), "the other one is in it too");
        int steps = 0, falling = 0, seen = 0, hidden = 0;
        (_wall, _person) = (float.PositiveInfinity, float.PositiveInfinity);
        float most = 0;
        // where both stand by the bus's own clock: they stagger as it brakes and turns, so it is compared where they stood still (#3183)
        double moment = (trip.With.From + trip.With.To) / 2;
        RideTrack mine = new(), theirs = new();
        var was = host.ToLocal(Me!.GlobalPosition);
        bool pictured = false, waited = true;
        while (host.Clock < trip.Out.From + BusTrip.Leaf)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (AirTraffic.Clock > trip.Out.From + 400) { waited = false; break; }
            Look(host, trip);
            if (host.Clock < trip.With.From) { was = host.ToLocal(Me.GlobalPosition); continue; }
            steps++;
            if (Me.DeckOn != host.DeckKey || MathF.Abs(host.ToLocal(Me.GlobalPosition).Y - RampModels.BusFloor) > 0.3f) falling++;
            var q = host.ToLocal(Me.GlobalPosition);
            if (q.DistanceTo(was) > 0.15f && _told++ < 6)
                GD.Print(F($"{Log} at {Clock(AirTraffic.Clock)}, the bus's {Clock(host.Clock)} (rides {Clock(trip.With.From)}-{Clock(trip.With.To)}): {q} was {was}, deck '{Me.DeckOn}' of '{host.DeckKey}', ready {host.DeckReady}, doors {host.DeckDoors}, floor {Me.IsOnFloor()}, {Me.WalkState}"));
            most = Math.Max(most, q.DistanceTo(was));
            was = q;
            foreach (var p in FootPlayer.InTree)
                if (p != Me && !p.Npc && !p.IsMultiplayerAuthority() && FootPlayer.NetId(p.Name) is > 0 && p.DeckOn == host.DeckKey)
                {
                    seen++;
                    if (!p.IsVisibleInTree()) hidden++;
                    var there = host.ToLocal(p.GlobalPosition);
                    theirs.Add(host.Clock - trip.With.From, new Vector2(there.X, there.Z));
                }
            mine.Add(host.Clock - trip.With.From, new Vector2(q.X, q.Z));
            if (!pictured && host.Clock > moment)
            {
                pictured = true;
                await Picture("b4_under_way", from: Beside(host, 1, 16, 5, 6));
            }
        }
        Expect(waited, "the bus arrives");
        Expect(steps > 300 && falling == 0 && most < 0.15f, F($"carried by the bus: {steps} steps, {falling} not on its floor, {most * 100:F0} cm the most in one, {stop.DistanceTo(host.GlobalPosition):F0} m along"));
        Expect(_wall > 0.2f && _person > 0.45f, F($"room round the eye: {_wall:F2} m to the wall, {_person:F2} m to the middle of the nearest passenger, at least"));
        if (Solo) return;
        Say($"stood {way} " + string.Join(' ', mine.Still(30).Select(m => F($"{m.T:F1} {m.At.X:F2} {m.At.Y:F2}"))));
        string? told = await HeardStarting(Other, $"stood {way}", 60);
        var n = (told ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(2).Select(w => float.Parse(w, CultureInfo.InvariantCulture)).ToArray();
        var still = Enumerable.Range(0, n.Length / 3).Select(i => new RideTrack.Spot(n[i * 3], new Vector2(n[i * 3 + 1], n[i * 3 + 2]))).ToList();
        var (times, off, when) = theirs.Against(still);
        Expect(seen > steps * 0.8 && hidden == 0, F($"the other one was seen in the bus {seen} of {steps} steps, {hidden} hidden"));
        Expect(times >= 3 && off < 0.1f, F($"and where it stood: {off:F2} m off at most (at {when:F0} s), at {times} of {still.Count} moments it stood still and both games ran on"));
    }

    // ---- from the aircraft ------------------------------------------------------------------------------------------------------

    private async Task Land()
    {
        (Flight F, BusTrip T, (string Terminal, string Gate) At)? next;
        if (_role == "B")
        {
            string? said = await HeardStarting("A", "lands", 300);
            next = said == null ? null : Next(true, double.Parse(said.Split(' ')[1], CultureInfo.InvariantCulture) - 1);
        }
        else
        {
            next = Next(true, AirTraffic.Clock + 60);
            if (next is { } n) Say(F($"lands {n.T.In.From:F1}"));
        }
        if (next is not var (flight, trip, gate)) { Expect(false, "a flight comes in to a stand with a bus"); return; }
        if (await DoorOf(gate) is not { } door) return;
        GD.Print(F($"{Log} {flight.Number} comes in to stand {flight.Stand} at {flight.Blocks:HH:mm}, its bus {Clock(trip.In.From)}-{Clock(trip.In.To)} to gate {door.Ref}; now {Clock(AirTraffic.Clock)}"));
        await Pace(Fast);
        await Until(() => AirTraffic.Clock > trip.In.From - 45, 7200);
        await Pace(1);
        // beside where the bus stops
        Expect(await Until(() => Ramp.Find(_airport, trip) != null && Ramp.OnGround(_airport, trip.From.Move(DoorAt, trip.First * 6).At) != null, 60), "the stand is here");
        Me!.DebugLaunch(Ramp.OnGround(_airport, trip.From.Move(DoorAt, trip.First * 6).At)!.Value + Vector3.Up * 0.5f, Vector3.Zero);
        Expect(await Until(() => Ramp.Find(_airport, trip) is { Host.DeckReady: true, Host.DeckDoors: not 0 }, 200), $"the bus stands there, its doors open ({Clock(AirTraffic.Clock)})");
        if (Ramp.Find(_airport, trip) is not var (host, _)) return;
        var stop = host.GlobalPosition;
        await Picture("c1_after_landing", from: Beside(host, -trip.First, 9, 5, 7));
        if (Drawn("come down") && Ramp.StairsAt(_airport, flight.Stand!) is { } stairs)
        {
            Expect(await Until(() => Ramp.Climbing(_airport).On >= 3, 60), $"they come down the stairs ({Ramp.Climbing(_airport).On})");
            await Picture("c1_down_the_stairs", from: (stairs.ToGlobal(new Vector3(6, 2.4f, 9)), stairs.ToGlobal(new Vector3(0, 2, 0))));
        }
        Expect(await Board(host, trip.First), "into the bus");
        await Ride(host, trip, stop);
        await Picture("c2_at_the_door", from: Beside(host, trip.Second, 13, 4.5f, -9));
        Expect(await Alight(host, trip.Second), "out at the terminal");
        var side = new Vector2(-door.Out.Y, door.Out.X) * (Mine - 0.5f) * 1.1f;
        Expect(await To(() => At(door.Level, door.At + door.Out * 1.1f + side), 90) && await Until(() => _building.Ready(_building.ToLocal(Me.GlobalPosition), 12), 30)
            && await To(() => At(door.Level, door.At - door.Out * 2 + side), 20), "in by the gate's door");
        Expect(await Until(() => Desk.At.Place == PassengerPlace.Airside, 5), $"in the terminal ({Desk.At.Place})");
        Say("in the terminal");
        if (!Solo) Expect(await Heard(Other, "in the terminal", 60), "the other one too");
    }
}
