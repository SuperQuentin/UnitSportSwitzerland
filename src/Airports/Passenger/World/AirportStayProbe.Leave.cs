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
/// The second half of <c>tools/airportstaycheck.sh</c> (#3226): what stays right on the server when somebody drops out. <b>D</b> says it is knocked out and
/// is not, gets out of an aircraft on the apron, rents a car, parks it, and drops out with a bag on the belt. <b>F</b>, the same player come back, drops
/// out at the wheel. <b>E</b> watches both: the bag goes off the belt, the car stands there under its name and is not for E. <b>H</b>, the renter again after
/// the server has been stopped and started, drives it and gives it back; <b>G</b>, another, is not let before.
/// </summary>
public partial class AirportStayProbe
{
    /// <summary>What <c>--airportstaycar</c> names: the car the runs before were about.</summary>
    private static readonly string s_car = CmdArgs.Value("--airportstaycar", notFlag: true) ?? "?";

    private Task? Leaving() => _role switch
    {
        "D" => DropsOut(), "E" => Watches(), "F" => DropsOutDriving(), "G" => Locked(s_car, "after the restart"), "H" => GetsItBack(), _ => null,
    };

    private async Task DropsOut()
    {
        await NotKnockedOut();
        await GetsOutOnTheApron();
        await Outside();
        if (await Rent(keep: true) is not { } name) { Expect(false, "a car to leave behind"); return; }
        Say($"car {name}");
        await Land(leave: true);
        Expect(await Heard("E", "sees the bag", 90), "E sees the bag before D drops out");
    }

    /// <summary>A game that says so without a body that lies there has nothing back.</summary>
    private async Task NotKnockedOut()
    {
        Pack.Clear();
        Pack.Add(ItemId.Pistol, 1);
        // (right after joining: the server may not know yet who this is, and holds nothing of a stranger)
        bool taken = false;
        for (int i = 0; i < 4 && !taken; i++)
        {
            if (i > 0) await Outside();
            taken = await ThroughSecurity() && await Until(() => Count(ItemId.Pistol) == 0 && Desk.Record.Held.Count == 1, 15);
        }
        Expect(taken, "through security without the pistol");
        if (!taken) return;
        await Seconds(3);
        Desk.Request(PassengerAsk.Down);
        await Seconds(9);
        Expect(Count(ItemId.Pistol) == 0 && Desk.Record.Held.Count == 1, "who only says they are knocked out has no weapon back airside");
        await Outside();
        Expect(await Until(() => Count(ItemId.Pistol) == 1 && Desk.Record.Held.Count == 0, 30), "out in the street it is given back");
        Pack.Clear();
        await Until(() => !Guards.Standing.Any(), 60);
    }

    private async Task GetsOutOnTheApron()
    {
        if (Plan.Doors.Find(d => d is { To: TerminalDoor.Outside, Level: 0, Kind: DoorKind.Apron or DoorKind.Gate }) is not { } door) { GD.Print($"{Log} no door to the apron on the ground floor"); return; }
        if (!await LogIn("test")) return;
        await Seconds(GuardRules.Quiet);
        var last = Guards.LastTold;
        Me!.DebugLaunch(World(0, door.At + door.Out * 25, 1), Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 5);
        Expect(Me.SetRide(RideKind.Helicopter), "in a helicopter on the apron");
        await Seconds(2);
        Me.ExitVehicle();
        Expect(await Until(() => Me.Ride == RideKind.OnFoot && Desk.At.Place == PassengerPlace.Apron, 10), $"and out of it there ({Desk.At.Place})");
        await Seconds(40);
        Expect(Guards.LastTold == last && !Guards.Standing.Any(), $"no guard comes to a pilot ({Guards.LastTold})");
    }

    private async Task DropsOutDriving()
    {
        Expect(await Until(() => Rental.Record.Rents, 20), "come back, the car is still theirs");
        string name = Rental.Record.Car;
        await Outside();
        if (!await GetIn(name)) return;
        Say($"wheel {name}");
        Expect(await Heard("E", "sees it gone", 60), "E sees it taken");
        await Seconds(2);
        Expect(Me!.RideName == name, "D drops out at the wheel");
    }

    private async Task GetsItBack()
    {
        Expect(await Until(() => Rental.Record.Rents && Rental.Record.Car == s_car, 20), $"after the restart the car is still theirs ({Rental.Record.Car} for {s_car})");
        await Outside();
        if (!await GetIn(s_car)) return;
        await Seconds(1);
        Me!.ExitVehicle();
        Expect(await Until(() => Standing(s_car) != null && Me.Ride == RideKind.OnFoot, 10), "parked");
        if (Plan.Anchors.Find(a => a.Kind == AnchorKind.RentalDesk) is not { } desk) return;
        await Put(desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 0.6f)));
        Rental.Request(RentalAsk.GiveBack);
        Expect(await Until(() => !Rental.Record.Rents, 10), $"and given back ({Rental.Word})");
    }

    private async Task Watches()
    {
        await Outside();
        string? name = (await HeardStarting("D", "car", 900))?.Split(' ')[1];
        Expect(name != null, $"D has a car ({name})");
        Expect(await Until(() => Desk.BagsSeen == 1, 600), "D's bag goes round");
        Say("sees the bag");
        Expect(await Until(Alone, 90), "D is gone");
        Expect(await Until(() => Desk.BagsSeen == 0, 15), "and the bag with them");
        if (name == null) return;
        await Locked(name, "its renter gone");
        // F is started once D's game has ended
        Expect(await HeardStarting("F", "wheel", 400) != null && await Until(() => Standing(name) == null, 30), "D is back and takes it");
        Say("sees it gone");
        Expect(await Until(Alone, 90), "D is gone again");
        await Locked(name, "its driver gone");
    }

    private static VehicleBody? Standing(string name) => VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(name) is { } car && !car.IsQueuedForDeletion() ? car : null;

    private bool Alone() => !FootPlayer.InTree.Any(p => p != Me && !p.Bot && !p.Npc && FootPlayer.NetId(p.Name) is > 1);

    /// <summary>The car stands there under its name, and is somebody else's.</summary>
    private async Task Locked(string name, string when)
    {
        await Outside();
        Expect(await Until(() => Standing(name) != null, 60), $"{when}, the car stands there under its name ({name})");
        if (Standing(name) is not { } car) return;
        await Beside(car, -2.2f, 0.8f);
        Rental.Forget();
        Expect(await Until(() => { Me!.TryGetIn(); return Rental.Word.Contains("rented", StringComparison.Ordinal); }, 30) && Me!.Ride == RideKind.OnFoot, $"and is not {_role}'s to drive ({Rental.Word})");
    }

    private async Task Beside(VehicleBody car, float x, float z)
    {
        Me!.DebugLaunch(car.GlobalPosition + car.GlobalBasis.X * x + car.GlobalBasis.Z * z + Vector3.Up * 0.6f, Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 5);
    }

    /// <summary>In at the driver's door, as a player does.</summary>
    private async Task<bool> GetIn(string name)
    {
        Expect(await Until(() => Standing(name) != null, 60), $"the car stands there ({name})");
        // (E once at a time: the door opens, then in)
        for (int i = 0; i < 8 && Me!.RideName != name && Standing(name) is { } car; i++)
        {
            await Beside(car, i % 4 < 2 ? -2 : 2, i % 2 == 0 ? 0.8f : 0);
            for (int k = 0; k < 2 && Me.RideName != name; k++) { Me.TryGetIn(); await Until(() => Me.RideName == name, 2); }
        }
        Expect(Me!.RideName == name, $"{_role} gets in ({Me.Ride}, {VehicleReach.Find(Me)?.Vehicle?.Name ?? "nothing in reach"})");
        return Me.RideName == name;
    }
}
