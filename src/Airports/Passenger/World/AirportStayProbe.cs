using Godot;
using UnitSport.Airports.Guards;
using UnitSport.Airports.Rental;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// <c>--airportstay A|B|SOLO</c> (#2935 part 2b; online driven by <c>tools/airportstaycheck.sh</c>, the server with
/// <c>--passengerlands</c>): <b>A</b> rents a car, drives it, gives it back; is told off by the guards for a weapon, without a pass
/// and on the apron, follows one out; lands with a bag and takes it off the belt. <b>B</b> may not drive A's car, and sees the
/// guard and the bag. <c>--passengershots DIR</c>: pictures.
/// </summary>
public partial class AirportStayProbe : PassengerProbe
{
    public new static string? Role => RoleArg("--airportstay");
    private protected override string? RoleNow => Role;

    public AirportStayProbe(ItemController items) : base(items, "airportstay", "AS") { }
    public AirportStayProbe() : this(null!) { }

    private RentalDesks Rental => RentalDesks.Instance!;
    private AirportGuards Guards => AirportGuards.Instance!;

    private protected override async Task Play()
    {
        if (_role == "B") { await See(); return; }
        string only = CmdArgs.Value("--airportstayonly", notFlag: true) ?? "rent,guards,land";
        if (only.Contains("rent", StringComparison.Ordinal)) await Rent();
        if (only.Contains("guards", StringComparison.Ordinal)) await Guarded();
        if (only.Contains("land", StringComparison.Ordinal)) await Land();
        Say("done");
    }

    private Vector3 World(int level, Vector2 at, float up = 0) => _building.ToGlobal(AirportTerminals.At3(Plan, level, at) + Vector3.Up * up);

    // ---- a car ------------------------------------------------------------------------------------------------------------------

    private async Task Rent()
    {
        Pack.Clear();
        var desk = Plan.Anchors.Find(a => a.Kind == AnchorKind.RentalDesk);
        Expect(desk != null, "the terminal has a rental desk");
        if (desk == null) return;
        await Put(desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 0.6f)));
        await Seconds(0.5);
        Expect(RentalDesks.InteractionFor(Me!)?.Text.Contains("Rent a car", StringComparison.Ordinal) == true, $"it offers cars ({RentalDesks.InteractionFor(Me!)?.Text})");
        var ui = Rental.GetNode<RentalUi>("RentalUi");
        for (int i = 0; i < 12 && Rental.OfferList is not { Count: > 0 }; i++)
        {
            // (the car park's tiles come a moment after the terminal)
            ui.Close();
            Me!.TryInteract();
            await Until(() => Rental.OfferList is { Count: > 0 }, 5);
        }
        Expect(ui.IsOpen && Rental.OfferList is { Count: > 0 }, $"its screen lists {Rental.OfferList?.Count ?? 0} cars: {string.Join(", ", Rental.OfferList?.Select(o => $"{o.Label} {o.Park} {o.Metres} m") ?? [])}");
        await Picture("r1_offers");
        if (!ui.PressFirst()) return;
        Expect(await Until(() => Rental.Record.Rents && CountOf(ItemId.CarKey) == 1, 10), $"rented: {Rental.Record.Label} in {Rental.Record.Park}, with its key");
        await Picture("r2_rented");
        ui.Close();
        string name = Rental.Record.Car;
        Hold(ItemId.CarKey);
        string where = RentalDesks.UseKey(Me!);
        Expect(where.Contains(" m to the ", StringComparison.Ordinal), $"the key says where: {where}");
        VehicleBody? Car() => VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(name);
        Expect(await Until(() => Car() != null, 20), $"the car stands there ({name})");
        if (Car() is not { } car) return;
        Me!.DebugLaunch(car.GlobalPosition + car.GlobalBasis.X * -2.2f + Vector3.Up * 0.6f, Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 5);
        await Seconds(1);
        await Picture("r3_key", hand: (0.32f, 0.1f, 0.1f));
        await Picture("r3b_key", hand: (0.05f, 0.32f, 0.06f));
        await Picture("r3c_key", hand: (0.05f, -0.3f, 0.12f));
        await Picture("r4_car", from: (car.GlobalPosition + car.GlobalBasis * new Vector3(-4.5f, 2.2f, -5.5f), car.GlobalPosition + Vector3.Up * 0.6f));
        if (!Solo)
        {
            Say($"car {name}");
            Expect(await Heard("B", "refused", 120), "B may not drive it");
        }
        // (E once at a time: the door opens, then in)
        for (int i = 0; i < 8 && Me.RideName != name; i++)
        {
            Me.DebugLaunch(car.GlobalPosition + car.GlobalBasis.X * (i % 4 < 2 ? -2 : 2) + car.GlobalBasis.Z * (i % 2 == 0 ? 0.8f : 0) + Vector3.Up * 0.6f, Vector3.Zero);
            await Until(() => Me.IsOnFloor(), 3);
            for (int k = 0; k < 2 && Me.RideName != name; k++) { Me.TryGetIn(); await Until(() => Me.RideName == name, 2); }
        }
        Expect(Me.RideName == name, $"A gets in ({Me.Ride}, {VehicleReach.Find(Me)?.Vehicle?.Name ?? "nothing in reach"})");
        Expect(RentalDesks.UseKey(Me).StartsWith("You are driving", StringComparison.Ordinal), "and the key knows");
        await Seconds(1);
        Me.ExitVehicle();
        Expect(await Until(() => Car() != null && Me.Ride == RideKind.OnFoot, 10), "parked, it is still the same car");
        await Put(desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 0.6f)));
        Rental.Request(RentalAsk.GiveBack);
        Expect(await Until(() => !Rental.Record.Rents && CountOf(ItemId.CarKey) == 0, 10), $"given back, the key too ({Rental.Word})");
        Say("gave back");
    }

    // ---- the guards -------------------------------------------------------------------------------------------------------------

    private async Task Guarded()
    {
        var lane = Plan.Of(AnchorKind.Lane).First();
        // a weapon in the hand before security
        Pack.Add(ItemId.Pistol, 1);
        Hold(ItemId.Pistol);
        await Put(lane.Level, lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), -lane.D / 2 - 4)));
        Expect(await Until(() => Guards.LastTold == GuardLine.Weapon, 150), $"a drawn pistol brings a guard ({Desk.At.Place})");
        Expect(Guards.Standing.Any(g => g.DistanceTo(Me!.GlobalPosition) < 4), "who stands there");
        await Picture("g1_weapon", from: Beside());
        if (_failures > 0) GD.Print($"{Log} holds {(ItemId)Me!.HeldItemId}, guards at {string.Join(", ", Guards.Standing.Select(g => _building.ToLocal(g)))}, stands at {_building.ToLocal(Me.GlobalPosition)}");
        Pack.Clear();
        Expect(await Until(() => Guards.LastTold == GuardLine.Thanks, 15), "put away: thanks");
        Expect(await Until(() => !Guards.Standing.Any(), 60), "and the guard goes");
        // past security without a pass (the quiet after a guard first)
        await Seconds(GuardRules.Quiet);
        Say("walks in");
        await Put(lane.Level, lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), 5)));
        Expect(await Until(() => Guards.LastTold == GuardLine.NoPass, 60), $"airside without a pass brings one ({Desk.At.Place})");
        await Picture("g2_no_pass", from: Beside());
        Expect(await Until(() => Guards.LastTold == GuardLine.Follow, 20), "who then shows the way out");
        await Picture("g3_follow", from: Beside());
        // after them, on one's own feet
        var steps = new Queue<Vector3>();
        var last = Vector3.Zero;
        Me!.WalkControls = () =>
        {
            // where the guard went, stairs and corners too
            var g = Guards.Standing.OrderBy(x => x.DistanceTo(Me.GlobalPosition)).FirstOrDefault(Me.GlobalPosition);
            if (g.DistanceTo(last) > 0.4f) steps.Enqueue(last = g);
            while (steps.Count > 1 && ((steps.Peek() - Me.GlobalPosition) with { Y = 0 }).Length() < 0.5f) steps.Dequeue();
            if (steps.Count == 0 || g.DistanceTo(Me.GlobalPosition) < 1.6f) return (Vector3.Zero, false);
            return (((steps.Peek() - Me.GlobalPosition) with { Y = 0 }).Normalized(), g.DistanceTo(Me.GlobalPosition) > 3);
        };
        bool outside = await Until(() => Guards.LastTold is GuardLine.Out or GuardLine.GiveUp, 400);
        Me.WalkControls = null;
        if (!outside) GD.Print($"{Log} stands at {_building.ToLocal(Me.GlobalPosition)}, the guard at {string.Join(", ", Guards.Standing.Select(g => _building.ToLocal(g)))}");
        Expect(outside && Guards.LastTold == GuardLine.Out && Desk.At.Place == PassengerPlace.Landside, $"followed to the landside ({Guards.LastTold}, {Desk.At.Place})");
        // on the apron, and never minding
        await Seconds(GuardRules.Quiet + 10);
        if (Plan.Doors.Find(d => d is { To: TerminalDoor.Outside, Kind: DoorKind.Apron or DoorKind.Gate } && d.Level == Plan.ApronLevel) is { } door)
        {
            Me.DebugLaunch(World(door.Level, door.At + door.Out * 14, 0.5f), Vector3.Zero);
            Expect(await Until(() => Guards.LastTold == GuardLine.Apron, 90), $"on the apron one comes out ({Desk.At.Place})");
            await Picture("g4_apron", from: Beside());
            Expect(await Until(() => Guards.LastTold == GuardLine.GiveUp, 120), "who stays is left alone in the end");
        }
        else GD.Print($"{Log} no door to the apron on the ground floor");
        await Outside();
    }

    /// <summary>The player and the guard from the side.</summary>
    private (Vector3, Vector3) Beside()
    {
        var me = Me!.GlobalPosition;
        var g = Guards.Standing.OrderBy(x => x.DistanceTo(me)).FirstOrDefault(me + Me.GlobalBasis.X);
        var mid = (me + g) / 2;
        var side = (g - me).Cross(Vector3.Up).Normalized();
        // (the side without a wall)
        bool Free(Vector3 s) => Me.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(mid + Vector3.Up * 1.3f, mid + s * 4 + Vector3.Up * 1.9f, 1)).Count == 0;
        if (!Free(side)) side = -side;
        return (mid + side * 3.6f + Vector3.Up * 1.9f, mid + Vector3.Up * 1.1f);
    }

    // ---- landing ----------------------------------------------------------------------------------------------------------------

    private async Task Land()
    {
        var belt = Plan.Anchors.Find(a => a.Kind == AnchorKind.Belt);
        Expect(belt != null, "the terminal has a belt");
        if (belt == null) return;
        Pack.Clear();
        Pack.Add(ItemId.HikingPack, 1);
        Pack.WearBag(Enumerable.Range(0, Pack.Capacity).First(i => Pack[i].Id == ItemId.HikingPack));
        Pack.Put(Inventory.HotbarSize + Inventory.BasePack, new ItemStack(ItemId.Camera, 1));
        var desk = Counter(CounterService.Tickets | CounterService.Bags);
        await Put(desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 0.6f)));
        var pick = PassengerRules.Offers(Flights.AirportFlights.Book(Desk.At.Airport)!, Flights.AirportFlights.Now, PassengerSheet.Lines, f => PassengerPlaces.SeatsOf(Desk.At.Airport, f)).Find(o => o.Refused == PassengerAnswer.Ok).Flight;
        Expect(pick != null, "a flight to have");
        if (pick == null) return;
        Desk.Request(PassengerAsk.Buy, Desk.At.Airport, pick.Id);
        Expect(await Until(() => Desk.Record.Travels, 10), "a ticket");
        Desk.Request(PassengerAsk.CheckIn);
        Expect(await Until(() => Desk.Record.HasPass, 10), "a pass");
        Desk.DropBag();
        Expect(await Until(() => Desk.Record.BagDropped && Pack.Bag.IsEmpty, 10), "the bag dropped");
        var lane = Plan.Of(AnchorKind.Lane).First();
        await Put(lane.Level, lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), 5)));
        Expect(await Until(() => Desk.Record.Step == PassengerStep.Arrived, 15), "landed");
        Expect(await Until(() => Desk.Next == PassengerNext.GoOut && Desk.Stop != ArrivalStop.None, 5), $"told the way: {Desk.NextText}");
        await Seconds(3.5);   // (what the bag drop said is read first)
        await Picture("a1_arrived");
        if (Plan.Anchors.Find(a => a.Kind == AnchorKind.PassportBooth && Plan.Zones[a.Zone].Kind == ZoneKind.PassportIn) is { } booth)
        {
            await Put(booth.Level, booth.Frame.Out(new Vector2(0, booth.D / 2 + 2)));
            Expect(await Until(() => Desk.Stop == ArrivalStop.Border, 5), $"at the border: {Desk.NextText}");
            await Picture("a2_border");
        }
        await Put(belt.Level, belt.Frame.Out(new Vector2(belt.W / 2 + 1, 0)));
        Expect(await Until(() => Desk.Stop == ArrivalStop.BagWaits, 10), $"in the reclaim hall: {Desk.NextText}");
        Say("at the belt");
        Expect(await Until(() => Desk.Stop == ArrivalStop.BagIsHere && Desk.BagsSeen == 1, 60), $"{Desk.NextText}");
        await Seconds(6);
        await Picture("a3_belt");
        await Picture("a3b_bag", from: BagView());
        if (!Solo) Expect(await Heard("B", "sees the bag", 60), "B sees it go round");
        Expect(AirPassengers.InteractionFor(Me!)?.Text.Contains("Take your bag", StringComparison.Ordinal) == true, "E takes it");
        Me!.TryInteract();
        Expect(await Until(() => !Pack.Bag.IsEmpty && CountOf(ItemId.Camera) == 1 && Desk.Record.Held.Count == 0 && Desk.BagsSeen == 0, 15), "it is on the back again, with the camera, and off the belt");
        Say("has the bag");
        Expect(await Until(() => Desk.Stop == ArrivalStop.Exit, 5), Desk.NextText);
        await Outside();
        Expect(await Until(() => !Desk.Record.Travels, 10), "out in the street the journey is over");
    }

    private (Vector3, Vector3) BagView()
    {
        var bag = _building.FindChildren("BeltBag*", "Node3D", true, false).OfType<Node3D>().First().GlobalPosition;
        var away = ((Me!.GlobalPosition - bag) with { Y = 0 }).Normalized();
        return (bag + away * 1.9f + Vector3.Up * 1.3f, bag + Vector3.Up * 0.15f);
    }

    // ---- B ----------------------------------------------------------------------------------------------------------------------

    private async Task See()
    {
        await Outside();
        string? name = (await HeardStarting("A", "car", 900))?.Split(' ')[1];
        VehicleBody? car = null;
        Expect(name != null && await Until(() => (car = VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(name)) != null, 60), $"B sees A's car ({name})");
        if (car != null)
        {
            Me!.DebugLaunch(car.GlobalPosition + car.GlobalBasis.X * -2.2f + car.GlobalBasis.Z * 0.8f + Vector3.Up * 0.6f, Vector3.Zero);
            await Until(() => Me.IsOnFloor(), 5);
            Expect(await Until(() => { Me.TryGetIn(); return Rental.Word.Contains("rented", StringComparison.Ordinal); }, 30) && Me.Ride == RideKind.OnFoot, $"and is not let drive it ({Rental.Word})");
        }
        Say("refused");
        Expect(await Heard("A", "walks in", 900), "A walks in without a pass");
        var lane = Plan.Of(AnchorKind.Lane).First();
        await Put(lane.Level, lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), -lane.D / 2 - 4)));
        Expect(await Until(() => Guards.Standing.Any(), 90), "B sees the guard who comes");
        Expect(Guards.LastTold == null, "who does not mean B");
        Expect(await Heard("A", "at the belt", 2400), "A is at the belt");
        Expect(await Until(() => Desk.BagsSeen == 1, 90), "B sees the bag on it");
        Say("sees the bag");
        Expect(await Heard("A", "has the bag", 90) && await Until(() => Desk.BagsSeen == 0, 10), "and gone when A has it");
        await Heard("A", "done", 120);
    }
}
