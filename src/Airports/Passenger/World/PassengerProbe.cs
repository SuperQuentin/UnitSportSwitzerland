using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.World;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// <c>--passenger A|B|C|SOLO</c> (#2935; online driven by <c>tools/passengercheck.sh</c>), at an airport with flights and a terminal:
/// <list type="bullet">
/// <item><b>A</b> (and SOLO) gets a ticket at a desk, checks in, drops a bag, walks through security with a gun, leaves another way and has
/// it back, is knocked out airside and has it back, has the pass read when boarding is called and sits in the seat on it. Online it
/// then logs off with things held.</item>
/// <item><b>B</b>, without a ticket, hears the arch and the reader, is told so at the gate and let by, is refused A's seat and sees A in it.</item>
/// <item><b>C</b> is A come back in another run: what was held is given to it.</item>
/// <item><b>FLY</b>, <b>SEE</b> and <b>FLYSOLO</b>: the flight (<c>PassengerProbe.Flight.cs</c>, <c>tools/passengerflightcheck.sh</c>).</item>
/// <item><b>ARRIVALS</b> watches the others of a flight that lands get off, through the bridge into the hall (#3049).</item>
/// <item><b>HELP</b> asks at the information desk and goes through passport control (#3296).</item>
/// <item><c>--passengershots DIR</c> (windowed): a picture of each new thing.</item>
/// </list>
/// </summary>
public partial class PassengerProbe : ChatProbe
{
    public static string? Role => RoleArg("--passenger");

    public PassengerProbe(ItemController items) : base(items, "passenger", "PX") { }
    public PassengerProbe() : this(null!) { }
    private protected PassengerProbe(ItemController items, string tag, string prefix) : base(items, tag, prefix) { }

    private protected virtual string? RoleNow => Role;
    /// <summary>What is done once a terminal stands.</summary>
    private protected virtual Task Play() => _role == "B" ? Watch() : Go();

    private protected bool Solo => _role is "SOLO" or "FLYSOLO" or "ARRIVALS" or "VIEW" or "HELP";
    private protected readonly string? _dir = CmdArgs.Value("--passengershots", notFlag: true);
    private static readonly double Fast = CmdArgs.Double("--checkspeed") ?? 8;
    private protected TerminalBuilding _building = null!;
    private double _pressed, _wait;

    private protected AirPassengers Desk => AirPassengers.Instance!;
    private protected Inventory Pack => _items.Inventory;
    private protected TerminalPlan Plan => _building.Shape.Plan;
    private protected static string F(FormattableString s) => FormattableString.Invariant(s);

    public override void _PhysicsProcess(double delta) => _wait += delta;

    private async Task Pace(double speed)
    {
        if (Math.Abs(SimClock.Scale - speed) < 1e-6) return;
        if (Solo) SimClock.Schedule(speed, ClockSync.ServerNow);
        else if (await LogIn("test")) Chat!.Send(F($"/speed {speed}"));
        Expect(await Until(() => Math.Abs(SimClock.Scale - speed) < 1e-6, 20 * Math.Max(1, speed)), F($"the simulation at x{speed}"));
    }

    public override async void _Ready()
    {
        _role = RoleNow ?? "SOLO";
        bool up = Solo ? await Until(() => { Traffic.AirTrafficCheck.OnFoot(Me, _wait, ref _pressed); return Me is { Placed: true } me && me.IsOnFloor(); }, 200) : await Joined(600);
        if (!up) { if (Solo) Expect(false, "a player on the ground"); await Finish(0); return; }
        Expect(await Until(() => AirportTerminals.Known.Count > 0 && AirPassengers.Instance != null, 120), "there is an airport with a terminal");
        if (_failures > 0) { await Finish(0); return; }
        if (_role == "C") { await ComeBack(); await Finish(5); return; }
        if (_role is "FLY" or "FLYSOLO" or "SEE" or "BACK" or "VIEW")
        {
            // (one that breaks ends here, not when the run's time is up)
            try { if (_role == "SEE") await See(); else if (_role == "BACK") await Back(); else if (_role == "VIEW") await SeatViews(); else await FlyAway(); }
            catch (Exception e) { Expect(false, $"the probe itself: {e}"); }
            await Finish(5);
            return;
        }
        // the nearest terminal with security and a door to the street
        foreach (var place in AirportTerminals.Known.OrderBy(p => Me!.Origin!.ToWorld(GlobalPos.FromEcef(p.Frame.Origin)).DistanceTo(Me.GlobalPosition)).ToList())
        {
            TerminalBuilding? there = null;
            Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(0, 3, place.Outline.Min.Y - 12))), Vector3.Zero);
            if (!await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out there) == true, 200)) continue;
            if (!there!.Shape.Plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane)) continue;
            _building = there;
            break;
        }
        Expect(_building != null, "a terminal with security stands");
        if (_building == null) { await Finish(0); return; }
        Expect(await Until(() => AirportFlights.Book(Desk.At.Airport) != null, 60), "and its flights are known");
        if (_role == "ARRIVALS") await OthersArrive();
        else if (_role == "HELP") await Help();
        else await Play();
        await Finish(5);
    }

    // ---- getting about ----------------------------------------------------------------------------------------------------------

    private protected async Task<bool> Put(int level, Vector2 at)
    {
        var to = AirportTerminals.At3(Plan, level, at);
        await Until(() => _building.Ready(to, 12), 5);
        // (its floor is made as somebody comes near)
        for (int k = 0; k < 40; k++)
        {
            Me!.DebugLaunch(_building.ToGlobal(to + Vector3.Up * 0.15f), Vector3.Zero);
            if (await Until(() => _building.Ready(_building.ToLocal(Me.GlobalPosition), 12) && Me.IsOnFloor() && Me.GlobalPosition.DistanceTo(_building.ToGlobal(to)) < 1.2f, 1)) break;
        }
        await Until(() => Desk.At.Plan == Plan && Desk.At.Level == level && Desk.At.At.DistanceTo(at) < 1.5f, 3);
        return Desk.At.Plan == Plan;
    }

    private protected async Task<bool> Walk(Vector2 to, double seconds)
    {
        var goal = _building.ToGlobal(AirportTerminals.At3(Plan, Desk.At.Level, to));
        bool There() => new Vector2(goal.X - Me!.GlobalPosition.X, goal.Z - Me.GlobalPosition.Z).Length() < 0.35f;
        Me!.WalkControls = () => There() ? (Vector3.Zero, true) : (((goal - Me.GlobalPosition) with { Y = 0 }).Normalized(), true);
        bool ok = await Until(There, seconds);
        Me.WalkControls = null;
        return ok;
    }

    private protected TerminalAnchor Counter(CounterService does) => Plan.Anchors.First(a => (PassengerRules.ServiceOf(Plan, a) & does) == does
        && PassengerRules.PlaceIn(Plan, a.Level, a.Frame.Out(new Vector2(0, a.D / 2 + 0.6f))) == PassengerPlace.Landside);

    /// <summary>Through a lane's arch on one's own feet.</summary>
    private protected async Task<bool> ThroughSecurity()
    {
        var lane = _lane ??= Staffed();
        float x = TerminalFootprint.ArchX(lane);
        await Put(lane.Level, lane.Frame.Out(new Vector2(x, -1.4f)));
        return await Walk(lane.Frame.Out(new Vector2(x, 1.5f)), 15);
    }

    private TerminalAnchor? _lane;

    /// <summary>The lane with the most people at it now, by the crowd's plan: they are drawn in batches, and only those near.</summary>
    private TerminalAnchor Staffed()
    {
        var at = new List<Vector3>();
        if (People.AirportPeople.Instance?.Standing.TryGetValue(Plan.Key, out var people) == true && people.Crowd is { } crowd)
        {
            var now = AirportFlights.Now;
            int t = (int)(now - People.CrowdPlan.When(now, people.Longitude).Day).TotalMilliseconds;
            foreach (var p in crowd.People)
            {
                int hint = 0;
                if (p.Track.At(t, ref hint, out var pose)) at.Add(pose.At);
            }
        }
        int Near(TerminalAnchor l) => at.Count(p => p.DistanceTo(AirportTerminals.At3(Plan, l.Level, l.At)) < 4);
        var lane = Plan.Of(AnchorKind.Lane).MaxBy(Near)!;
        GD.Print($"{Log} {Near(lane)} people at the lane taken, {at.Count} in the terminal");
        return lane;
    }

    private protected TerminalDoor Street => Plan.Doors.First(d => d.Kind == DoorKind.Entrance && d.To == TerminalDoor.Outside);

    private protected async Task Outside()
    {
        var out3 = AirportTerminals.At3(Plan, Street.Level, Street.At + Street.Out * 6);
        Me!.DebugLaunch(_building.ToGlobal(out3 + Vector3.Up), Vector3.Zero);
        await Until(() => Desk.At.Place == PassengerPlace.Landside, 5);
    }

    private protected int Count(ItemId id)
    {
        int n = 0;
        for (int i = 0; i < Pack.Capacity; i++) if (Pack[i].Id == id) n += Pack[i].Count;
        return n;
    }

    private string? GunNumber => Enumerable.Range(0, Pack.Capacity).Select(i => Pack[i]).FirstOrDefault(s => s.Id == ItemId.Pistol).Data;

    // ---- A ----------------------------------------------------------------------------------------------------------------------

    private async Task Go()
    {
        var ui = Desk.GetNode<PassengerUi>("PassengerUi");
        Pack.Clear();
        Pack.Add(ItemId.Pistol, 1);
        Pack.Add(ItemId.Ammo9mm, 24);
        Pack.Add(ItemId.Bread, 2);
        Pack.Add(ItemId.HikingPack, 1);
        Pack.WearBag(Enumerable.Range(0, Pack.Capacity).First(i => Pack[i].Id == ItemId.HikingPack));
        int row = Inventory.HotbarSize + Inventory.BasePack;
        Expect(Pack.Capacity > row, "a bag is worn that adds rows");
        Pack.Put(row, new ItemStack(ItemId.Camera, 1));
        string number = GunNumber ?? "";
        Expect(number.Length > 0, "the pistol has a number");

        // the desk
        var desk = Counter(CounterService.Tickets | CounterService.Bags);
        Expect(await Put(desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 0.6f))), $"at a counter ({desk.Kind})");
        await Seconds(0.5);
        Expect(AirPassengers.InteractionFor(Me!) is { } prompt && prompt.Text.Contains("tickets", StringComparison.Ordinal), $"it offers tickets ({AirPassengers.InteractionFor(Me!)?.Text})");
        Expect(Me!.TryInteract() && ui.IsOpen, "E opens its screen");
        await Seconds(0.5);
        await Picture("1_flights");
        var offers = PassengerRules.Offers(AirportFlights.Book(Desk.At.Airport)!, AirportFlights.Now, PassengerSheet.Lines, f => PassengerPlaces.SeatsOf(Desk.At.Airport, f));
        GD.Print($"{Log} on offer at {AirportFlights.Now:HH:mm}: {string.Join(", ", offers.Select(o => $"{o.Flight.Number} {o.Flight.Blocks:HH:mm} stand {o.Flight.Stand} {o.Refused}"))}");
        var pick = offers.Find(o => o.Refused == PassengerAnswer.Ok);
        Expect(pick.Flight != null, "a flight one can have");
        if (pick.Flight is not { } flight) return;
        Expect(ui.Press(flight.Number) && await Until(() => Desk.Record.Step == PassengerStep.Ticket, 10), $"a ticket for {flight.Number}");
        await Until(() => false, 0.3);
        Expect(ui.Press("Check in") && await Until(() => Desk.Record.HasPass && Count(ItemId.BoardingPass) == 1, 10), $"checked in, seat {Desk.Record.SeatName}, the pass printed");
        await Until(() => false, 0.3);
        await Picture("2_checked_in");
        int had = Desk.Record.Seat;
        Expect(ui.Press("Another seat") && await Until(() => Desk.Record.Seat != had, 10) && Count(ItemId.BoardingPass) == 1, $"another seat: {Desk.Record.SeatName}");
        await Until(() => false, 0.3);
        Expect(ui.Press("Drop my bag") && await Until(() => Pack.Bag.IsEmpty && Desk.Record.BagDropped, 10), "the bag is dropped");
        Expect(Count(ItemId.Camera) == 0 && Count(ItemId.Pistol) == 1 && Count(ItemId.Bread) == 2, "with what was in its rows, nothing else");
        ui.Close();
        Expect(Desk.Record.Held.Count == 1, "the server keeps it");
        await Seconds(10);
        Expect(Pack.Bag.IsEmpty, "and does not give it back to who is still on their way");
        Hold(ItemId.BoardingPass);
        await Picture("3_pass_in_hand", (1.9f, 0.6f, 0.2f));
        await Picture("3b_pass_from_ahead", (0.55f, 0.1f, 0.12f));
        await Picture("3c_pass_from_the_side", (0.1f, 0.55f, 0.1f));
        await Picture("3d_pass_as_its_holder_sees_it", (-0.42f, 0.05f, 0.35f));

        if (_dir != null && Phone.PhoneController.Instance is { } phone)
        {
            phone.Open(Phone.PhoneScreens.Page.Flights);
            await Seconds(1.5);
            await Picture("3e_phone");
            phone.PutAway();
            await Seconds(0.5);
        }

        // security
        Say("to security");
        Expect(await ThroughSecurity(), "through security on foot");
        Expect(await Until(() => Count(ItemId.Pistol) == 0 && Count(ItemId.Ammo9mm) == 0, 10), "the pistol and its rounds are held");
        Expect(await Until(() => Desk.LastHeard?.Sound == 0, 5), "the arch was heard");
        Expect(Count(ItemId.Bread) == 2 && Count(ItemId.BoardingPass) == 1, "nothing else is");
        Expect(await Until(() => Desk.Word.Contains("Security keeps", StringComparison.Ordinal), 5), $"and it is said ({Desk.Word})");
        await Picture("4a_beep");
        var arch = _lane!.Frame;
        await Picture("4_security", from: (_building.ToGlobal(AirportTerminals.At3(Plan, _lane.Level, arch.Out(new Vector2(TerminalFootprint.ArchX(_lane) + 0.5f, -5.5f))) + Vector3.Up * 2.3f),
            _building.ToGlobal(AirportTerminals.At3(Plan, _lane.Level, arch.Out(new Vector2(TerminalFootprint.ArchX(_lane) - 0.5f, 1))) + Vector3.Up * 1.1f)));
        await Seconds(12);
        Expect(Count(ItemId.Pistol) == 0 && Desk.At.Place == PassengerPlace.Airside, $"and stays so airside ({Desk.At.Place})");
        // out by no door at all
        await Outside();
        Expect(await Until(() => Count(ItemId.Pistol) == 1 && Count(ItemId.Ammo9mm) == 24, 20), "in the street all of it is back");
        Expect(GunNumber == number, "the same pistol");
        Expect(await Until(() => !Pack.Bag.IsEmpty && Count(ItemId.Camera) == 1 && Desk.Record.Held.Count == 0, 20), "and the bag, with the camera");
        Expect(Desk.Record.HasPass, "the pass is still good");

        // knocked out airside
        Expect(await ThroughSecurity() && await Until(() => Count(ItemId.Pistol) == 0, 10), "through security again, held again");
        await Seconds(1);
        Me!.TakeDamage(1000);
        Expect(await Until(() => Me is { KnockedOut: true }, 5), "knocked out");
        Expect(await Until(() => Me is { KnockedOut: false } && Count(ItemId.Pistol) == 1 && GunNumber == number, 60), "and once up, it is back");

        // the gate
        await Until(() => Me is { KnockedOut: false } && Me.IsOnFloor(), 30);
        Expect(await Until(() => _building != null && IsInstanceValid(_building), 5), "the terminal still stands");
        string? gate = PassengerPlaces.GateOf(Desk.Record.Airport, flight, out bool walk);
        var reader = Plan.Anchors.Find(a => PassengerRules.ServiceOf(Plan, a) == CounterService.Gate && a.Ref == gate);
        Expect(walk && reader != null, $"gate {gate} has a reader");
        if (reader == null) return;
        Say($"gate {gate}");
        Expect(await ThroughSecurity() && await Until(() => Count(ItemId.Pistol) == 0, 10), "to the gate without the pistol");
        await Put(reader.Level, reader.Frame.Out(new Vector2(0, reader.D / 2 + 0.7f)));
        Expect(AirPassengers.InteractionFor(Me!)?.Text.Contains("boarding pass", StringComparison.Ordinal) == true, "the reader asks for the pass");
        if (!PassengerRules.Boards(flight, AirportFlights.Now))
        {
            Me!.TryInteract();
            Expect(await Until(() => Desk.Word.Contains("not been called", StringComparison.Ordinal), 5) && Desk.Record.Step == PassengerStep.CheckedIn, "too early is said");
            await Picture("4b_too_early");   // (the word over the prompt, each on its own line)
            await Pace(Fast);
            Expect(await Until(() => PassengerRules.Boards(flight, AirportFlights.Now), 7200), "boarding is called");
            await Pace(1);
        }
        GD.Print($"{Log} boarding {flight.Number}, {AirportFlights.Now:HH:mm:ss} for {flight.Blocks:HH:mm:ss}: {Desk.NextText}");
        if (_dir != null)
        {
            var voice = UnitSport.Airports.Info.AirportInfoNode.Instance?.Voice;
            Expect(await Until(() => voice?.Caption.Length > 0, 60), $"the call is written too ({voice?.Caption})");
            ItemController.Instance?.Toast(Desk.NextText);   // (faded by then: again, to see all three lines)
            await Picture("4c_called");
        }
        Me!.TryInteract();
        Expect(await Until(() => Desk.Record.Step == PassengerStep.Boarded, 10) && await Until(() => Desk.LastHeard?.Sound == 1, 5), "the pass is read, and it is heard");
        await Seconds(3);   // (a board is looked at about once a second)
        await Picture("5_gate");
        await ThroughTheBridge(flight);

        // the seat
        Vehicles.VehicleBody? plane = null;
        bool here = await Until(() => (plane = PlaneOf(flight)) != null, 60);
        Expect(here, "the aircraft stands there");
        if (plane == null) return;
        var seats = PassengerPlaces.SeatsOf(Desk.Record.Airport, flight)!.Value;
        int mine = Desk.Record.Seat, other = SeatPlan.First + (seats.Row(mine) + 5) % seats.Rows * seats.Across;
        Say($"seat {mine} {plane.Name}");
        Me.StepAboardAt(FootPlayer.SeatStandSpot(plane, other)!.Value);
        Expect(await Until(() => Me.Aboard && TransitService.Instance!.IsTransit(Me.DeckOn), 20), "aboard, its seats the server's to give");
        await Seconds(0.5);
        Expect(Me.DeckHint == "Sit down", $"at another row E only offers a seat ({Me.DeckHint})");
        Me.TryInteract();
        await Seconds(2);
        Expect(!Me.Sitting, "but not one of that row: A is told where theirs is");
        Me.StepAboardAt(FootPlayer.SeatStandSpot(plane, mine)!.Value);
        Expect(await Until(() => Me.DeckHint?.Contains(Desk.Record.SeatName, StringComparison.Ordinal) == true, 10), $"at the row E offers the seat on the pass ({Me.DeckHint})");
        Me.TryInteract();
        Expect(await Until(() => Me.Sitting, 10), "and A sits");
        var hip = plane.Ride.Seats[mine].Hip;
        var at = plane.Visual!.GlobalTransform.AffineInverse() * Me.GlobalPosition;
        Expect(Math.Abs(at.X - hip.X) < 0.25f && Math.Abs(at.Z - hip.Z) < 0.5f, F($"in seat {Desk.Record.SeatName}: {at} for {hip}"));
        await Picture("6_seat");
        Say("sits");
        if (!Solo)
        {
            Expect(await Heard("B", "saw", 90), "B saw it");
            // the server's own bot had its pass read at the same gate, and comes by the bridge
            Expect(await Until(() => FootPlayer.InTree.Any(p => FootPlayer.NetId(p.Name) is not > 0 && p.PoseKind == FootPlayer.PoseSit && p.DeckOn == Me.DeckOn), 300), "a bot sits in the cabin too");
        }
        Expect(Count(ItemId.Pistol) == 0 && Desk.Record.Held.Count == 1, "the pistol is still held, for who logs off now");
        GD.Print($"{Log} held at the end: pistol {number}");
    }

    /// <summary>The others who board go the same way (#3049): looked at from inside the bridge, both ways, and what they cost.</summary>
    private async Task ThroughTheBridge(Flight flight)
    {
        var bridge = _building.Bridges.All.FirstOrDefault(b => b.Plan.Stand == flight.Stand);
        if (bridge == null) { GD.Print($"{Log} stand {flight.Stand} has no bridge"); return; }
        People.TerminalPeople? Hall() => People.AirportPeople.Instance?.Standing.Values.FirstOrDefault(p => IsInstanceValid(p) && p.GetParent() == _building);
        if (!await Until(() => Hall() is { Ready: true }, 60) || Hall() is not { } people) { Expect(false, "the hall has its people"); return; }
        Expect(await Until(() => bridge.Order is { } o && o.Docked(Traffic.AirTraffic.Clock, bridge.Seconds), 300), "the bridge is at the aircraft");
        var way = Bridges.BridgeWay.Aboard(bridge.Plan, bridge.Pose);
        // beside the middle of the rotunda, out of their way
        var stands = _building.ToGlobal(way[^5]);
        Me!.DebugLaunch(stands + Vector3.Up * 0.3f, Vector3.Zero);
        var before = GetViewport().GetCamera3D();
        var camera = new Camera3D { Fov = 65, Near = 0.02f, Far = 4000 };
        AddChild(camera);
        camera.LookAtFromPosition(_building.ToGlobal(way[^5] + Vector3.Up * 1.75f), _building.ToGlobal(way[^4].Lerp(way[^3], 0.4f) + Vector3.Up * 1.1f));
        camera.MakeCurrent();
        Expect(await Until(() => people.InBridge >= 3, 400), $"others go through the bridge to the aircraft ({people.InBridge})");
        await Seconds(1.5);
        await Picture("5b_bridge_to_the_aircraft");
        GD.Print($"{Log} in the bridge: {people.InBridge} of {people.People} people drawn, step {people.StepMs:0.00} ms");
        camera.LookAtFromPosition(_building.ToGlobal(way[^3] + Vector3.Up * 1.75f), _building.ToGlobal(way[^4].Lerp(way[^5], 0.4f) + Vector3.Up * 1.1f));
        await Until(() => people.InBridge >= 3, 60);
        await Seconds(1);
        await Picture("5c_bridge_from_the_aircraft");
        if (_dir != null)
        {
            // what they all cost from in here, in turns with none
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            var clock = new System.Diagnostics.Stopwatch();
            var more = new List<double>();
            async Task<double> Turn(bool on)
            {
                people.Visible = on;
                people.ProcessMode = on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
                var l = new List<double>();
                for (int i = 0; i < 28; i++)
                {
                    clock.Restart();
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (i >= 4) l.Add(clock.Elapsed.TotalMilliseconds);
                }
                l.Sort();
                return l[12];
            }
            double with = 0, without = 0;
            for (int k = 0; k < 12; k++) more.Add((with = await Turn(true)) - (without = await Turn(false)));
            people.Visible = true;
            people.ProcessMode = ProcessModeEnum.Inherit;
            more.Sort();
            GD.Print(F($"{Log} the hall's and the bridge's people from in the bridge: frame {with:0.00} ms with, {without:0.00} without, {more[6]:+0.00;-0.00} in the middle of 12 turns; {people.InBridge} in the bridge"));
            Expect(more[6] < 3, "within the people's 3 ms");
        }
        camera.QueueFree();
        before?.MakeCurrent();
    }

    private async Task OthersArrive()
    {
        People.TerminalPeople? Hall() => People.AirportPeople.Instance?.Standing.Values.FirstOrDefault(p => IsInstanceValid(p) && p.GetParent() == _building);
        if (!await Until(() => Hall() is { Ready: true }, 60) || Hall() is not { } people) { Expect(false, "the hall has its people"); return; }
        int T() => (int)(AirportFlights.Now - People.CrowdPlan.When(AirportFlights.Now, people.Longitude).Day).TotalMilliseconds;
        // a bridge at an aircraft whose first passengers are about to come out
        Terminal.JetBridge? at = null;
        People.BridgeWalker first = default;
        bool Comes()
        {
            int t = T();
            foreach (var b in _building.Bridges.All)
            {
                if (b.Order is not { } o || !o.Docked(Traffic.AirTraffic.Clock, b.Seconds)) continue;
                foreach (var w in people.Crowd!.Walkers)
                    if (!w.Boards && w.Gate == b.Plan.Gate && w.At > t && w.At < t + 90_000 && !people.Crowd.Walkers.Any(o => !o.Boards && o.Flight == w.Flight && o.At < w.At)) { (at, first) = (b, w); return true; }
            }
            return false;
        }
        await Pace(8);
        bool came = await Until(Comes, 14400);
        await Pace(1);
        Expect(came, "a flight comes to a bridge with passengers");
        if (at is not { } bridge) return;
        int all = people.Crowd!.Walkers.Count(w => w.Flight == first.Flight);
        GD.Print($"{Log} {AirportFlights.Now:HH:mm:ss}: {first.Flight} with {all}, at gate {first.Gate}, first through in {(first.At - T()) / 1000} s");
        var way = Bridges.BridgeWay.Aboard(bridge.Plan, bridge.Pose);
        Me!.DebugLaunch(_building.ToGlobal(way[^6]) + Vector3.Up * 0.3f, Vector3.Zero);
        var before = GetViewport().GetCamera3D();
        var camera = new Camera3D { Fov = 65, Near = 0.02f, Far = 4000 };
        AddChild(camera);
        camera.LookAtFromPosition(_building.ToGlobal(way[^5] + Vector3.Up * 1.75f), _building.ToGlobal(way[^4] + Vector3.Up * 1.1f));
        camera.MakeCurrent();
        Expect(await Until(() => people.InBridge >= 4, 120), $"they come out through the bridge ({people.InBridge})");
        await Seconds(1.5);
        await Picture("8a_arrivals_in_the_bridge");
        // in the cabin: some gone, some seated yet, and the crew at the door
        Expect(await Until(() => bridge.Served is { } s && s.Craft.Body is { } b && IsInstanceValid(b) && b.IsNodeReady() && b.Visual != null, 30), "the aircraft has a body");
        if (bridge.Served?.Craft.Body is { Visual: { } visual } body && Avatar.Fleet.FleetCabin.Of(bridge.Served.Value.Craft.Dress.Type) is var cabin)
        {
            async Task Cabin(string name, Vector3 from, Vector3 look)
            {
                camera.LookAtFromPosition(visual.GlobalTransform * from, visual.GlobalTransform * look);
                await Until(() => People.AirportCabins.Instance?.Of(body.Name) is { Settled: true }, 20);
                await Seconds(1);
                await Picture(name);
            }
            float up = cabin.Floor + 1.65f;
            await Cabin("8b_cabin_as_they_leave", new Vector3(0, up, -cabin.Front + 2.6f), new Vector3(0, up - 0.6f, -cabin.Front + 9));
            var seated = People.AirportCabins.Instance?.Of(body.Name);
            int walk = people.InBridge;
            GD.Print($"{Log} {AirportFlights.Now:HH:mm:ss}: {seated?.Passengers} still seated, {seated?.Crew} crew, {walk} in the bridge");
            Expect(seated is { Passengers: > 0, Crew: >= 2 } && seated.Passengers + walk <= all && seated.Passengers < all, "some have left, the others are in their seats");
            var stands = cabin.Crew[0].At;
            await Cabin("8c_crew_at_the_door", new Vector3(-stands.X * 0.95f, up, stands.Z + 0.15f), stands + Vector3.Up * 1.1f);
            var last = cabin.Crew[^1].At;
            await Cabin("8d_crew_at_the_back", new Vector3(0, up, last.Z - 2.6f), new Vector3(0, last.Y + 0.9f, last.Z));
            await Pace(8);
            Expect(await Until(() => People.AirportCabins.Instance?.Of(body.Name) is { Passengers: 0 }, 900), "and then the cabin is empty");
            await Pace(1);
        }
        // the hall has them now, the same persons
        Expect(people.Crowd!.People.Any(p => p.Track.Id == first.Id && p.Look == first.Look), "who came through the bridge is in the hall");
        before?.MakeCurrent();
        camera.QueueFree();
    }

    private protected void Hold(ItemId id)
    {
        for (int i = 0; i < Pack.Capacity; i++)
            if (Pack[i].Id == id) { if (i != 0) Pack.Move(i, 0); Pack.Select(0); return; }
    }

    private static Vehicles.VehicleBody? PlaneOf(Flight f)
    {
        if (Traffic.AirTraffic.Instance is not { } air) return null;
        foreach (var field in air.Fields)
            foreach (var c in field.Craft.Values)
                if (c.Body is { } b && IsInstanceValid(b) && PassengerPlaces.FlightOf("v:" + b.Name) is var (_, its, _) && its.Id == f.Id) return b;
        return null;
    }

    // ---- B ----------------------------------------------------------------------------------------------------------------------

    private async Task Watch()
    {
        Expect(await Heard("A", "to security", 900), "A goes to security");
        var lane = Plan.Of(AnchorKind.Lane).First();
        await Put(lane.Level, lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), lane.D / 2 + 3)));
        Expect(await Until(() => Desk.LastHeard?.Sound == 0, 60), "B hears the arch");
        string? gate = (await HeardStarting("A", "gate", 600))?.Split(' ')[1];
        Expect(gate != null, "A goes to a gate");
        if (Plan.Anchors.Find(a => PassengerRules.ServiceOf(Plan, a) == CounterService.Gate && a.Ref == gate) is not { } reader) return;
        await Put(reader.Level, reader.Frame.Out(new Vector2(0.5f, reader.D / 2 + 1.1f)));
        Desk.Request(PassengerAsk.ReadPass);
        Expect(await Until(() => Desk.Word.Contains("no ticket", StringComparison.Ordinal), 10), $"without a ticket B is told so ({Desk.Word})");
        string? seat = await HeardStarting("A", "seat", 7200);
        Expect(seat != null && await Until(() => Desk.LastHeard?.Sound == 1, 5), "B heard A's pass being read");
        if (seat?.Split(' ') is not [_, var number, var name]) return;
        int its = int.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
        Vehicles.VehicleBody? plane = null;
        await Until(() => (plane = Vehicles.VehicleManager.Instance?.GetNodeOrNull<Vehicles.VehicleBody>(name)) != null, 30);
        Expect(plane != null, "B sees the aircraft");
        if (plane == null) return;
        Me!.StepAboardAt(FootPlayer.SeatStandSpot(plane, its)!.Value);
        Expect(await Until(() => Me.Aboard && TransitService.Instance!.IsTransit(Me.DeckOn), 20), "nothing stops B from going aboard");
        int granted = -2;
        TransitService.Instance!.AskSeat(Me.DeckOn, its, g => granted = g);
        Expect(await Until(() => granted != -2, 10) && granted == -1, $"A's seat is not B's to have ({granted})");
        TransitService.Instance.AskSeat(Me.DeckOn, 0, g => granted = g + 100);
        Expect(await Until(() => granted >= 99, 10) && granted == 99, "nor a pilot's");
        Expect(await Heard("A", "sits", 120), "A sits");
        FootPlayer? a = null;
        Expect(await Until(() => (a = FootPlayer.InTree.FirstOrDefault(p => p != Me && FootPlayer.NetId(p.Name) is > 0 && p.PoseKind == FootPlayer.PoseSit)) != null, 20), "B sees A seated");
        if (a != null)
        {
            var hip = plane.Ride.Seats[its].Hip;
            var at = Vector3.Zero;
            // (its pose is here before its place)
            Expect(await Until(() =>
            {
                at = plane.Visual!.GlobalTransform.AffineInverse() * a!.GlobalPosition;
                return Math.Abs(at.X - hip.X) < 0.3f && Math.Abs(at.Z - hip.Z) < 0.6f;
            }, 10), F($"in the seat on A's pass: {at} for {hip}"));
        }
        Say("saw");
    }

    // ---- C ----------------------------------------------------------------------------------------------------------------------

    private async Task ComeBack()
    {
        // (it may have come back while this game was still loading)
        string want = CmdArgs.Value("--passengergun") ?? "?";
        Expect(await Until(() => Count(ItemId.Pistol) == 1 && GunNumber == want, 90), $"back after logging off, A's pistol {want} is given back ({GunNumber})");
        Expect(await Until(() => Desk.Record.Held.Count == 0, 10), "and the server holds nothing more");
        await Seconds(8);
        Expect(Count(ItemId.Pistol) == 1, "it came once");
    }

    // ---- pictures ----------------------------------------------------------------------------------------------------------------

    /// <summary>Where what A holds is.</summary>
    private Vector3 InHand()
    {
        foreach (var n in Me!.GetNode("HeldItem").FindChildren("*", "MeshInstance3D", true, false))
            if (n is MeshInstance3D { Mesh: not null } m && m.IsVisibleInTree()) return m.GlobalTransform * m.GetAabb().GetCenter();
        return Me.GlobalPosition + Vector3.Up * 1.1f;
    }

    /// <param name="hand">Of what is held, from so far ahead, to the right and above; as played without it.</param>
    /// <param name="from">Or from a place of the world.</param>
    private protected async Task Picture(string name, (float Ahead, float Right, float Up)? hand = null, (Vector3 Eye, Vector3 At)? from = null)
    {
        if (_dir == null) return;
        Directory.CreateDirectory(_dir);
        Camera3D? camera = null;
        var before = GetViewport().GetCamera3D();
        await Seconds(0.6);
        if (hand != null || from != null)
        {
            camera = new Camera3D { Fov = 50, Near = 0.02f, Far = 4000 };
            AddChild(camera);
            if (from is { } wide) camera.LookAtFromPosition(wide.Eye, wide.At);
            else
            {
                var (ahead, at, off) = (-Me!.GlobalBasis.Z, InHand(), hand!.Value);
                camera.LookAtFromPosition(at + ahead * off.Ahead + ahead.Cross(Vector3.Up) * off.Right + Vector3.Up * off.Up, at);
            }
            camera.MakeCurrent();
            await Seconds(0.1);
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_dir, name + ".png"));
        GD.Print($"{Log} picture {name}");
        if (camera != null) { before?.MakeCurrent(); camera.QueueFree(); }
    }
}
