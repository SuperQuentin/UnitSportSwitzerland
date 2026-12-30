using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;
using AircraftDress = UnitSport.Airports.Fleet.AircraftDress;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// <c>--jetbridge A|B|SOLO</c> (#424; online driven by <c>tools/jetbridgecheck.sh</c>), at an airport with flights and a terminal:
/// <list type="bullet">
/// <item><b>A</b> (and SOLO) comes in aboard an aircraft, waits for the bridge, walks out through it to the lounge, back in and to a seat,
/// then stands in a bridge while it goes away from its aircraft, and in the doorway of another as that is due: carried, never dropped.</item>
/// <item><b>B</b> stands on the apron and must see A in the bridge, on its floor, and in the cabin.</item>
/// <item>Both, and the server, write every bridge's place and every order an aircraft's bridge gets (<see cref="JetBridgeLog"/>), which the script compares.</item>
/// <item><c>--jetbridgeshots DIR</c> (windowed): a picture of each thing as it happens.</item>
/// <item><c>--jetbridgestands 31+33,9+10</c> (SOLO, #3346): the arrival's part once at 31 or 33, then once at 9 or 10, whichever has an aircraft to walk into
/// first, with the pictures of each in a folder of its stand; without the parts of a bridge that leaves.</item>
/// </list>
/// </summary>
public partial class JetBridgeProbe : ChatProbe
{
    public static string? Role => RoleArg("--jetbridge");

    public JetBridgeProbe(ItemController items) : base(items, "jetbridge", "JB") { }
    public JetBridgeProbe() : this(null!) { }

    private bool Solo => _role == "SOLO";
    private readonly string? _dir = CmdArgs.Value("--jetbridgeshots", notFlag: true);
    /// <summary>The stands asked for, one group after another; empty: any.</summary>
    private static readonly string[][] Asked = [.. (CmdArgs.Value("--jetbridgestands", notFlag: true) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(g => g.Split('+'))];
    private string[]? _stands;
    private string? _own;
    private TerminalBuilding _building = null!;
    private double _pressed, _wait;
    private JetBridgeLog? _lines;

    /// <summary>The whole simulation faster between the parts that matter (offline by itself, online by A's <c>/speed</c>): an arrival is minutes away.</summary>
    private async Task Pace(double speed)
    {
        if (Math.Abs(SimClock.Scale - speed) < 1e-6) return;
        if (Solo) SimClock.Schedule(speed, ClockSync.ServerNow);
        else if (await LogIn("test")) Chat!.Send(F($"/speed {speed}"));
        Expect(await Until(() => Math.Abs(SimClock.Scale - speed) < 1e-6, 20 * Math.Max(1, speed)), F($"the simulation at x{speed}"));
    }

    private static readonly double Fast = CmdArgs.Double("--checkspeed") ?? 8;

    private static string F(FormattableString s) => FormattableString.Invariant(s);

    public override async void _Ready()
    {
        _role = Role ?? "SOLO";
        ProcessPhysicsPriority = 20;
        if (Solo ? !await Until(() => { AirTrafficCheck.OnFoot(Me, _wait, ref _pressed); return Me is { Placed: true } me && me.IsOnFloor(); }, 200) : !await Joined(600))   // (three games loading on a busy machine)
        {
            if (Solo) Expect(false, "a player on the ground");
            await Finish(0);
            return;
        }
        bool known = await Until(() => AirportTerminals.Known.Count > 0 && AirTraffic.Instance is { Fields.Count: > 0 }, 120);
        Expect(known, "there is an airport with flights and a terminal");
        if (!known) { await Finish(0); return; }
        if (_role != "SOLO" || Asked.Length == 0)
        {
            if (await Choose()) { if (_role == "B") await Watch(); else await Go(); }
        }
        else foreach (var group in Asked)
        {
            _stands = group;
            if (await Choose()) await Go();
        }
        await Finish(5);
    }

    /// <summary>The terminal nearest to here that has bridges, and at one of them an aircraft to walk into soon.</summary>
    private async Task<bool> Choose()
    {
        _building = null!;
        foreach (var place in AirportTerminals.Known.OrderBy(p => Me!.Origin!.ToWorld(GlobalPos.FromEcef(p.Frame.Origin)).DistanceTo(Me.GlobalPosition)).ToList())
        {
            if (_stands != null && !place.Input.Stands.Any(s => _stands.Contains(s.Ref))) continue;
            TerminalBuilding? there = null;
            Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(0, 3, place.Outline.Min.Y - 12))), Vector3.Zero);
            if (!await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out there) == true, 200)) continue;
            if (there!.Shape.Bridges.Count == 0) { GD.Print($"{Log} {place.Key} has no bridge"); continue; }
            await Until(() => AirportFlights.Book(there.Shape.Bridges[0].Place.Site.Code) != null, 60);
            if (!Walked(there)) { GD.Print($"{Log} {place.Key}: no aircraft to walk into is due at {(_stands == null ? $"its {there.Shape.Bridges.Count} bridges" : string.Join(" or ", _stands))}"); continue; }
            _building = there;
            break;
        }
        Expect(_building != null, _stands == null ? "a terminal with jet bridges stands" : $"a terminal with a jet bridge at {string.Join(" or ", _stands)} stands, with an aircraft to walk into due there");
        if (_building == null) return false;
        await Until(() => _building.Bridges.All.Count == _building.Shape.Bridges.Count, 30);
        GD.Print($"{Log} {_building.Name}: {_building.Bridges.All.Count} bridges, at stands {string.Join(' ', _building.Bridges.All.Select(b => b.Plan.Stand))}; {AirTraffic.At(AirTraffic.Clock):HH:mm:ss} UTC");
        return true;
    }

    public override void _PhysicsProcess(double delta)
    {
        _wait += delta;
        if (_building == null || AirTraffic.Instance == null) return;
        if (Me?.Origin is { } origin) (_lines ??= new JetBridgeLog(Log)).Step([_building], origin);
    }

    // ---- A ---------------------------------------------------------------------------------------------------------------------

    private string Code => _building.Shape.Bridges[0].Place.Site.Code;
    private bool Walked(TerminalBuilding there)
    {
        var at = AirTraffic.At(AirTraffic.Clock);
        return AirportFlights.Book(there.Shape.Bridges[0].Place.Site.Code)?.Between(at.AddMinutes(-2), at.AddMinutes(_stands == null ? 45 : 120)).Any(f => f is { Direction: FlightDirection.Arrival, Cancelled: false }
            && Wanted(f.Stand) && there.Shape.Bridges.Any(b => b.Bridge.Stand == f.Stand) && AircraftDress.Of(f).Type.Walkable) == true;
    }
    private bool Wanted(string? stand) => _stands == null || _stands.Contains(stand);
    private JetBridge? BridgeAt(string? stand) => _building.Bridges.All.FirstOrDefault(b => b.Plan.Stand == stand);
    private static bool Docked(JetBridge b) => b.Order is { } o && o.Docked(AirTraffic.Clock, b.Seconds);

    private async Task Go()
    {
        var air = AirTraffic.Instance!;
        var day = AirTraffic.At(AirTraffic.Clock);
        GD.Print($"{Log} due at its bridges: {string.Join(", ", AirportFlights.Book(Code)?.Between(day.AddHours(-1), day.AddHours(12)).Where(f => BridgeAt(f.Stand) != null).Select(f => F($"{f.Callsign} {(f.Direction == FlightDirection.Arrival ? "in" : "out")} {f.Blocks:HH:mm} stand {f.Stand} {f.Aircraft.Code}")) ?? [])}");
        await Pace(Fast);
        // an arrival at a stand with a bridge that is not down yet
        (Flight F, JetBridge B, AirTraffic.Craft C)? next = null;
        await Until(() =>
        {
            var at = AirTraffic.At(AirTraffic.Clock);
            var field = air.Fields.First(f => f.Code == Code);
            foreach (var f in AirportFlights.Book(Code)?.Between(at.AddMinutes(-2), at.AddMinutes(25)).Where(f => f is { Direction: FlightDirection.Arrival, Cancelled: false }).OrderBy(f => f.Blocks) ?? Enumerable.Empty<Flight>())
                if (Wanted(f.Stand) && BridgeAt(f.Stand) is { Order: null } b && field.Craft.Values.FirstOrDefault(c => c.Card.Callsign == f.Callsign && c.Dress.Type.Walkable && c.Bridge == null) is { } craft) { next = (f, b, craft); return true; }
            return false;
        }, _stands == null ? 1500 : 7200);
        Expect(next != null, "a flight comes in to a stand with a bridge");
        if (next is not var (flight, bridge, craft)) return;
        GD.Print($"{Log} {flight.Callsign} is due on stand {flight.Stand} at {flight.Blocks:HH:mm:ss}, now {AirTraffic.At(AirTraffic.Clock):HH:mm:ss}");
        Say($"rides {flight.Stand}");
        _own = _stands == null ? null : flight.Stand;
        await Pace(1);
        var outside = BridgeParts.At(bridge.Plan.Rotunda + new Vector2(-bridge.Plan.Parked.Along.Y, bridge.Plan.Parked.Along.X) * 14, bridge.Plan.Ground + 1);
        Me!.DebugLaunch(_building.ToGlobal(outside), Vector3.Zero);
        await Picture("1_waiting", () => Side(bridge, 24, 9), () => Middle(bridge), 1);
        await Pace(Fast);
        bool body = await Until(() => craft.Body is { Posed: true } && craft.Position.DistanceTo(Me.GlobalPosition) < 130, 1500);
        await Pace(1);
        Expect(body, "the aircraft rolls in, one to walk into");
        if (!body) return;
        var plane = craft.Body!;
        Me.StepAboardAt(FootPlayer.SeatStandSpot(plane, 20)!.Value);
        Expect(await Until(() => Me.Aboard, 20), "A is aboard as it taxis in");
        Expect(await Until(() => bridge.Moving, 900), "the bridge is told to come once the brakes are set");
        double told = AirTraffic.Clock;
        GD.Print(F($"{Log} the bridge moves at {AirTraffic.At(told):HH:mm:ss}, {bridge.Seconds:F1} s to the door"));
        await Until(() => AirTraffic.Clock > told + bridge.Seconds * 0.5, 60);
        await Picture("2_moving", () => Side(bridge, 26, 7), () => Middle(bridge), 0);
        Expect((plane.DoorsOpen & 1) == 0 || Docked(bridge), "the front door stays shut until the bridge is there");
        Expect(await Until(() => Docked(bridge) && (plane.DoorsOpen & 1) != 0, 90), "docked, and the front door opens");
        await Seconds(1.5);
        Fits(bridge, plane);
        await Picture("3_docked", () => Side(bridge, 24, 6), () => Middle(bridge), 0.5);
        await Picture("3b_docked_apron", () => Side(bridge, 34, 2.2f, 0.4f), () => Middle(bridge), 0.5);
        await Picture("4_docked_near", () => Side(bridge, 9, 4.5f, 0.2f), () => At(bridge, new Vector3(0, 1, 2.6f)), 0.5);
        if (_stands != null && _dir != null) await Passengers(bridge);
        Expect(VehicleManager.Instance!.GetNodeOrNull($"{AirTraffic.StairsPrefix}{plane.Name.ToString()[VehicleBody.RailPrefix.Length..]}_0") == null, "no stairs at the door the bridge serves");

        var lounge = _building.Shape.Plan.Doors[bridge.Plan.Door];
        var inside = AirportTerminals.At3(_building.Shape.Plan, lounge.Level, lounge.At - lounge.Out * 4);
        // out
        Vector3 Cabin(float x, float z) => plane.Visual!.GlobalTransform * new Vector3(x, craft.Dress.Type.Sill + 0.1f, z);
        float doorZ = -(float)craft.Frame.Door.Ahead;
        List<Func<Vector3>> way = [() => Cabin(0, doorZ + 1.6f), () => Cabin(0, doorZ), () => Cabin(-1.3f, doorZ)];
        foreach (var p in Enumerable.Reverse(BridgeWay.Points(bridge.Plan, bridge.Pose))) way.Add(() => _building.ToGlobal(p));
        way.Add(() => _building.ToGlobal(inside));
        Say("walks out");
        Expect(await Walk(way, "from the cabin through the bridge to the lounge"), "A is out in the lounge after the landing");
        Expect(!Me.Aboard, "and no longer aboard");
        await Seconds(2);
        if (_building.Bridges.Landings.FirstOrDefault(l => l.Door == bridge.Plan.Door) is { } landing)
        {
            await Doors(landing);
            Me.DebugLaunch(_building.ToGlobal(inside + Vector3.Up * 0.1f), Vector3.Zero);
            await Until(() => Me.IsOnFloor(), 5);
        }
        // in again, to a seat
        const int seat = 40;
        var row = plane.Visual!.GlobalTransform.AffineInverse() * FootPlayer.SeatStandSpot(plane, seat)!.Value;
        way.Reverse();
        way.Add(() => Cabin(0, row.Z));
        Say("walks in");
        await Picture("7_inside", () => At(bridge, new Vector3(0, 1.65f, -1.2f)), () => At(bridge, new Vector3(0, 1.3f, 6)), 0.2);
        await Picture("8_tunnel", () => _building.ToGlobal(BridgeParts.At(bridge.Plan.Rotunda, bridge.Plan.RotundaY + 1.65f)), () => At(bridge, new Vector3(0, 1.2f, 0)), 0.2);
        Expect(await Walk(way, "from the lounge through the bridge to a row"), "A is back in the cabin");
        Expect(Me.Aboard, "aboard");
        bool sits = Me.TrySitAboard(plane, seat);
        Expect(sits && await Until(() => Me.Sitting, 5), "and in a seat");
        Say("sits");
        await Seconds(4);
        Me.StandUpFromSeat();
        await Seconds(1);
        if (_stands == null) await Leaving(air);
    }

    /// <summary>Those of the flight on their way out through the bridge: from its rotunda, and from the lounge at the gate's door.</summary>
    private async Task Passengers(JetBridge b)
    {
        People.TerminalPeople? hall = null;
        int most = 0;
        // (they are drawn for the eye that looks: the picture's camera, while they are waited for)
        async Task Look(string name, Func<Vector3> from, Func<Vector3> to, int atLeast)
        {
            _camera ??= Eye();
            var before = GetViewport().GetCamera3D();
            bool seen = await Until(() =>
            {
                _camera.LookAtFromPosition(from(), to());
                _camera.MakeCurrent();
                hall ??= People.AirportPeople.Instance?.Standing.Values.FirstOrDefault(p => IsInstanceValid(p) && p.GetParent() == _building);
                most = Math.Max(most, hall?.InBridge ?? 0);
                return hall?.InBridge >= atLeast;
            }, 240);
            if (before != null && IsInstanceValid(before)) before.MakeCurrent();
            Expect(seen, $"passengers of the flight in the bridge at stand {b.Plan.Stand} ({hall?.InBridge ?? 0} at once, at most {most})");
            await Picture(name, from, to, 0);
        }
        var door = _building.Shape.Plan.Doors[b.Plan.Door];
        await Look("5_passengers", () => _building.ToGlobal(BridgeParts.At(b.Plan.Rotunda, b.Plan.RotundaY + 1.75f)), () => At(b, new Vector3(0, 1.1f, 0)), 3);
        await Look("6_gate", () => _building.ToGlobal(AirportTerminals.At3(_building.Shape.Plan, door.Level, door.At - door.Out * 7 + new Vector2(-door.Out.Y, door.Out.X) * 2) + Vector3.Up * 1.9f),
            () => _building.ToGlobal(AirportTerminals.At3(_building.Shape.Plan, door.Level, door.At) + Vector3.Up * 1.2f), 2);
        // out through the glass beside the gate at the bridge and its aircraft, from either side
        foreach (var (name, side) in new[] { ("6b_lounge_left", -1f), ("6c_lounge_right", 1f) })
            await Picture(name, () => _building.ToGlobal(AirportTerminals.At3(_building.Shape.Plan, door.Level, door.At - door.Out * 5 + new Vector2(-door.Out.Y, door.Out.X) * side * 9) + Vector3.Up * 1.7f), () => Middle(b), 0.5);
    }

    /// <summary>
    /// The two doors of the landing the bridge ends on (#3327), as its flight has them and then in each of their three states: into the lounge only while they board,
    /// down the stairs at any hour, and never back up from there.
    /// </summary>
    private async Task Doors(TerminalLanding l)
    {
        var plan = _building.Shape.Plan;
        var zone = plan.LandingAt(l.Door)!;
        var (gate, stairs) = (plan.WayTo(l.Door), plan.Doors.Find(d => d.From == zone.Id && d.To >= 0 && d.To != zone.Id)!);
        Expect(await Until(() => l.Open is { Gate: < 0.05f, Stairs: > 0.95f }, 10), F($"passengers get off: the landing's door to the stairs is open and the gate's shut ({l.Said})"));
        var trip = AirportTerminals.TripToGate(plan, plan.Doors[l.Door].At, plan.Gates.FindIndex(g => g.Door == l.Door));
        float floor = plan.Levels[zone.Level].Y;
        int foot = trip?.Ashore.FindIndex(p => p.Y < floor - 2.5f && plan.Levels.Exists(v => Math.Abs(v.Y - p.Y) < 0.05f)) ?? -1;
        Expect(foot > 0, "there is a way down from the landing");
        if (foot <= 0) return;
        var down = trip!.Ashore.Take(foot + 2).ToList();
        List<Func<Vector3>> There(IEnumerable<Vector3> points) => [.. points.Select(p => (Func<Vector3>)(() => _building.ToGlobal(p)))];
        float Past(TerminalDoor d) => _building.ToLocal(Me!.GlobalPosition) is var q ? (new Vector2(q.X, q.Z) - d.At).Dot(d.Out) : 0;
        foreach (var (what, told) in new[] { ("as they get off", new People.LandingDoors(false, true)), ("as they board", new People.LandingDoors(true, false)), ("with no flight", default) })
        {
            l.Told = told;
            Me!.DebugLaunch(_building.ToGlobal(l.Middle + Vector3.Up * 0.1f), Vector3.Zero);
            await Seconds(2.5);
            await Walk(There([AirportTerminals.At3(plan, gate.Level, gate.At + gate.Out), AirportTerminals.At3(plan, gate.Level, gate.At - gate.Out * 2.5f)]), $"from the landing to the lounge {what}");
            Expect(Past(gate) < 0 == told.Gate, F($"{what} one {(told.Gate ? "gets" : "does not get")} between the landing and the lounge ({Past(gate):F2} m past the door)"));
            Me.DebugLaunch(_building.ToGlobal(l.Middle + Vector3.Up * 0.1f), Vector3.Zero);
            await Seconds(1.5);
            Expect(await Walk(There(down.Skip(1).Prepend(AirportTerminals.At3(plan, stairs.Level, stairs.At - stairs.Out))), $"down the landing's stairs {what}"), $"{what} one gets down from the landing");
            await Walk(There(Enumerable.Reverse(down)), $"back up them {what}");
            Expect(Past(stairs) > 0 || _building.ToLocal(Me.GlobalPosition).Y < floor - 1, F($"{what} nobody gets up from the stairs onto the landing ({Past(stairs):F2} m before the door)"));
        }
        l.Told = null;
    }

    /// <summary>
    /// In a bridge as it leaves its aircraft: in the doorway itself, from where it is led back into the cab and goes with it; then in the
    /// last tunnel of another one, where one leaves within the hour (a small airport has none).
    /// </summary>
    private async Task Leaving(AirTraffic air)
    {
        foreach (bool doorway in new[] { true, false })
        {
            JetBridge? at = null;
            var soon = AirTraffic.At(AirTraffic.Clock);
            if (!doorway && !_building.Bridges.All.Any(b => Docked(b) && b.Leaves() is { } t && t > soon.AddMinutes(5) && t < soon.AddMinutes(60)))
            {
                GD.Print($"{Log} no other bridge leaves within the hour: the ride in the tunnel is left to the unit test");
                Say("carried");
                return;
            }
            await Pace(Fast);
            bool any = await Until(() => (at = _building.Bridges.All.Where(b => Docked(b) && b.Leaves() is { } t && (t - AirTraffic.At(AirTraffic.Clock)).TotalSeconds > b.Seconds + AirportTraffic.BridgeBefore + 12)
                .OrderBy(b => b.Leaves()).FirstOrDefault()) != null, 900);
            Expect(any, "a docked bridge whose aircraft leaves");
            if (at == null) return;
            var b = at;
            // (out of the way until then: a bot goes through it meanwhile)
            if (b.Leaves() is { } leaves && (leaves - AirTraffic.At(AirTraffic.Clock)).TotalSeconds > b.Seconds + AirportTraffic.BridgeBefore + 60)
            {
                await Pace(Fast);
                await Until(() => (leaves - AirTraffic.At(AirTraffic.Clock)).TotalSeconds < b.Seconds + AirportTraffic.BridgeBefore + 45, 1500);
                await Pace(1);
            }
            await Pace(1);
            GD.Print($"{Log} into the {(doorway ? "doorway" : "tunnel")} at stand {b.Plan.Stand}, which leaves at {b.Leaves():HH:mm:ss}, now {AirTraffic.At(AirTraffic.Clock):HH:mm:ss}");
            var spot = doorway ? new Vector3(0.1f, 0.05f, BridgeSize.Front + 0.02f) : new Vector3(0.3f, 0.05f, -4.5f);
            Vector3 There() => doorway ? At(b, spot) : _building.ToGlobal(BridgeParts.TunnelEnd(b.Plan, b.Pose) * spot);
            // through the bridge's solids once they are there
            Me!.DebugLaunch(_building.ToGlobal(BridgeParts.At(b.Plan.Rotunda, b.Plan.RotundaY + 0.2f)), Vector3.Zero);
            await Until(() => b.IsSolid, 20);
            Me.DebugLaunch(There() + Vector3.Up * 0.1f, Vector3.Zero);
            await Until(() => Me.IsOnFloor(), 5);
            Expect(BridgeParts.Where(b.Plan, b.Pose, _building.ToLocal(Me.GlobalPosition)) != BridgePart.None, "A stands in the bridge");
            Say($"stands {b.Plan.Stand}");
            Expect(await Until(() => b.Order is not { Out: true }, 600), "the bridge is called back");
            double back = AirTraffic.Clock;
            GD.Print(F($"{Log} called back at {AirTraffic.At(back):HH:mm:ss}, {(b.Leaves() is { } t ? (t - AirTraffic.At(back)).TotalSeconds : 0):F0} s before it leaves"));
            int lost = 0, falling = 0, steps = 0;
            float most = 0;
            // in the part it stands in, not over the ground: a machine that stops for seconds finds the bridge metres further on
            Vector3 InPart() => (doorway ? BridgeParts.Cab(b.Plan, b.Pose) : BridgeParts.TunnelEnd(b.Plan, b.Pose)).AffineInverse() * _building.ToLocal(Me!.GlobalPosition);
            var was = InPart();
            bool pictured = false;
            while (AirTraffic.Clock < back + b.Seconds + 1)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                steps++;
                var q = _building.ToLocal(Me.GlobalPosition);
                if (BridgeParts.Where(b.Plan, b.Pose, q) == BridgePart.None && lost++ < 4) GD.Print(F($"{Log} out of the bridge at {q} after {AirTraffic.Clock - back:F1} s"));
                if (!Me.IsOnFloor()) falling++;
                var stands = InPart();
                most = Math.Max(most, stands.DistanceTo(was));
                was = stands;
                if (!pictured && AirTraffic.Clock > back + b.Seconds * 0.6) { pictured = true; if (doorway) await Picture("9_leaving", () => Side(b, 22, 7), () => Middle(b), 0); }
            }
            Expect(lost == 0 && falling < steps / 20 && most < 0.25f, F($"A was carried by the bridge in its {(doorway ? "doorway" : "tunnel")}: {steps} steps, {lost} out of it, {falling} off the floor, at most {most * 100:F1} cm against it in one"));
            Say("carried");
        }
    }

    /// <summary>The flap over the sill, as built here: the aircraft's own deck asked, not the numbers the bridge went by.</summary>
    private void Fits(JetBridge b, VehicleBody plane)
    {
        if (AirstairsDock.LocalSill(plane.Ride.Decks[0], 0) is not { } sill) { Expect(false, "the aircraft has a sill"); return; }
        var edge = (_building.GlobalTransform * BridgeParts.Cab(b.Plan, b.Pose)).AffineInverse() * (plane.Visual!.GlobalTransform.Orthonormalized() * sill.Edge);
        float tip = BridgeSize.Front + BridgeSize.Flap;
        Expect(Math.Abs(edge.X) < 0.08f && Math.Abs(edge.Y + BridgeSize.AboveSill) < 0.05f && Math.Abs(tip - edge.Z - BridgeSize.FlapOver) < 0.08f,
            F($"the flap lies on the sill: {edge.X * 100:F1} cm aside, the floor {-edge.Y * 100:F1} cm over it, its tip {(tip - edge.Z) * 100:F1} cm inside"));
    }

    /// <summary>On one's own feet from point to point; false when stuck. Counts what a bad floor does: falls and drops.</summary>
    private async Task<bool> Walk(List<Func<Vector3>> points, string what)
    {
        int leg = 0, off = 0, steps = 0;
        double best = double.MaxValue, bestAt = GameClock.Now, from = GameClock.Now;
        float drop = 0, y = Me!.GlobalPosition.Y;
        bool stuck = false;
        Me.WalkControls = () =>
        {
            if (stuck || leg >= points.Count) return (Vector3.Zero, true);
            var to = points[leg]() - Me.GlobalPosition;
            float d = new Vector2(to.X, to.Z).Length();
            steps++;
            if (!Me.IsOnFloor()) off++;
            drop = Math.Max(drop, y - Me.GlobalPosition.Y);
            y = Me.GlobalPosition.Y;
            if (d < 0.3f) { leg++; (best, bestAt) = (double.MaxValue, GameClock.Now); return (Vector3.Zero, true); }
            if (d < best - 0.1) (best, bestAt) = (d, GameClock.Now);
            else if (GameClock.Now - bestAt > 5) stuck = true;
            return ((to with { Y = 0 }).Normalized(), true);
        };
        await Until(() => stuck || leg >= points.Count, 180);
        Me.WalkControls = null;
        var q = _building.ToLocal(Me.GlobalPosition);
        GD.Print(F($"{Log} walked {what}: {(stuck ? $"STUCK at {q} before point {leg} of {points.Count} ({_building.ToLocal(points[leg]())})" : "all the way")} in {GameClock.Now - from:F0} s, {off} of {steps} steps off the floor, the deepest {drop * 100:F0} cm"));
        return !stuck && leg >= points.Count && drop < 0.3f && off < Math.Max(8, steps / 12);
    }

    // ---- B ---------------------------------------------------------------------------------------------------------------------

    private async Task Watch()
    {
        string? rides = await HeardStarting("A", "rides", 1500);
        Expect(rides != null, "A says where it comes in");
        if (rides == null || BridgeAt(rides.Split(' ')[1]) is not { } b) return;
        var plan = b.Plan;
        Me!.DebugLaunch(_building.ToGlobal(BridgeParts.At(plan.Rotunda + new Vector2(-plan.Parked.Along.Y, plan.Parked.Along.X) * 15, plan.Ground + 1)), Vector3.Zero);
        int inBridge = 0, badly = 0, aboard = 0, seated = 0, carried = 0, lost = 0;
        string? stands = null;
        await Until(() =>
        {
            stands = _heard.LastOrDefault(l => l.Contains("JB A stands", StringComparison.Ordinal))?.Split(' ')[^1];
            foreach (var p in FootPlayer.InTree)
            {
                if (p == Me || p.Npc || p.IsMultiplayerAuthority() || FootPlayer.NetId(p.Name) is not > 0) continue;
                if (p.Aboard) { aboard++; if (p.PoseKind == FootPlayer.PoseSit) seated++; continue; }
                var q = _building.ToLocal(p.GlobalPosition);
                foreach (var x in _building.Bridges.All)
                {
                    if (new Vector2(q.X, q.Z).DistanceTo(x.Plan.Rotunda) > x.Plan.Longest + 3) continue;
                    var part = BridgeParts.Where(x.Plan, x.Pose, q);
                    if (part != BridgePart.None)
                    {
                        inBridge++;
                        if (x.Moving) carried++;
                        if (!p.IsVisibleInTree()) badly++;
                    }
                    else if (x.Plan.Stand == stands && x.Moving) lost++;
                }
            }
            return _heard.Any(l => l.Contains("JB A finished", StringComparison.Ordinal)) || _heard.Count(l => l.Contains("JB A carried", StringComparison.Ordinal)) >= 2;
        }, 3000);
        Expect(inBridge > 200 && badly == 0, $"B saw A in the bridges ({inBridge} frames, {badly} hidden)");
        Expect(aboard > 100 && seated > 30, $"B saw A aboard ({aboard} frames) and seated ({seated})");
        Expect(carried > 200 && lost < carried / 50, $"B saw A carried by a moving bridge ({carried} frames, {lost} out of it)");
    }

    // ---- pictures ----------------------------------------------------------------------------------------------------------------

    private Camera3D? _camera;

    private Vector3 At(JetBridge b, Vector3 inCab) => _building.GlobalTransform * BridgeParts.Cab(b.Plan, b.Pose) * inCab;
    private Vector3 Middle(JetBridge b) => _building.ToGlobal(BridgeParts.At(b.Plan.Rotunda.Lerp(BridgeParts.CabAt(b.Plan, b.Pose), 0.6f), b.Plan.RotundaY + 0.6f));

    /// <summary>From the apron beside a bridge, on the side away from its aircraft's tail.</summary>
    private Vector3 Side(JetBridge b, float far, float up, float along = 0.6f)
    {
        var a = b.Pose.Along;
        var side = new Vector2(-a.Y, a.X);
        var usual = new BridgePose(b.Plan.Usual.At.CabYaw, 0, 0, 0).Along;
        if (side.Dot(usual) > 0) side = -side;
        var from = b.Plan.Rotunda.Lerp(BridgeParts.CabAt(b.Plan, b.Pose), along + 0.5f) + side * far;
        return _building.ToGlobal(BridgeParts.At(from, b.Plan.Ground + up));
    }

    private Camera3D Eye()
    {
        var c = new Camera3D { Fov = 62, Near = 0.08f, Far = 30000 };
        AddChild(c);
        return c;
    }

    private async Task Picture(string name, Func<Vector3> from, Func<Vector3> to, double settle)
    {
        if (_dir == null) return;
        string dir = _own == null ? _dir : Path.Combine(_dir, _own);
        Directory.CreateDirectory(dir);
        _camera ??= Eye();
        var before = GetViewport().GetCamera3D();
        foreach (var c in GetTree().Root.FindChildren("*", "CanvasLayer", true, false)) ((CanvasLayer)c).Visible = false;
        double until = GameClock.Now + settle;
        do
        {
            _camera.LookAtFromPosition(from(), to());
            _camera.MakeCurrent();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        while (GameClock.Now < until);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
        GD.Print($"{Log} picture {_own} {name}");
        if (before != null && IsInstanceValid(before)) before.MakeCurrent();
    }
}
