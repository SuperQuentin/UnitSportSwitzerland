using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Vehicles;
using UnitSport.XR;

namespace UnitSport.Player;

/// <summary>
/// <c>--airfieldvehiclenet A|B</c> with <c>--connect</c> (<c>tools/airfieldvehiclenetcheck.sh</c>, #3163): a crash tender's water and a plough's blade as another player
/// has them. A sprays, B sees the water come down where A has it; A gets out, and B's parked one is dry. A lowers a plough's blade and parks it, and B's keeps it down.
/// </summary>
public partial class AirfieldVehicleNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--airfieldvehiclenet");

    public AirfieldVehicleNetProbe(ItemController items) : base(items, "airfieldnet", "AF") { }
    public AirfieldVehicleNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) { await Finish(0); return; }
        if (_role == "A") await RunA(Me!); else await RunB(Me!);
        await Finish(2.0);
    }

    private FootPlayer? Other(FootPlayer me) => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => p != me && !p.Npc);
    private static VehicleBody? Parked(RideKind kind) => VehicleManager.Instance?.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Kind == kind && !v.IsQueuedForDeletion());
    private static string F(float v) => v.ToString("F2", CultureInfo.InvariantCulture);

    private async Task RunA(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        bool ready = false;
        for (int i = 0; i < 40 && !ready; i++) { Say("hello"); ready = await Heard("B", "ready", 3); }
        if (!ready) { Fail("B never got ready"); return; }

        Expect(me.SetRide(HeavyCatalog.FireEngine) && me.Heavy != null, "A takes a crash tender");
        await Seconds(1.5);
        me.WaterControls = () => (true, 0.5f, 35);
        if (!await Until(() => me.WaterFalls != null, 3)) { Fail("A does not spray"); return; }
        await Seconds(1);
        var at = me.ToLocal(me.WaterFalls!.Value);
        Say($"sprays {F(at.X)} {F(at.Z)}");
        if (!await Heard("B", "wet", 30)) { Fail("B never saw the water"); return; }
        me.ExitVehicle();
        if (!await Until(() => me.Ride == RideKind.OnFoot && Parked(HeavyCatalog.FireEngine) != null, 10)) { Fail("the tender is not parked"); return; }
        me.WaterControls = null;
        Say("parked");
        if (!await Heard("B", "dry", 30)) { Fail("B never compared the parked one"); return; }

        me.PlaceAt(me.GlobalPosition + new Vector3(16, 0.5f, 0), me.Rotation.Y);
        await Seconds(1);
        Expect(me.SetRide(HeavyCatalog.PloughLorry) && me.Heavy != null, "A takes a plough");
        await Seconds(1.5);
        XrPad.Press(PlayerInput.Destination, true);
        await Seconds(0.1);
        XrPad.Press(PlayerInput.Destination, false);
        Expect(await Until(() => me.Heavy is { Tipped: true }, 3), "A's blade goes down");
        Say("blade");
        if (!await Heard("B", "bladed", 30)) { Fail("B never saw the blade"); return; }
        me.ExitVehicle();
        if (!await Until(() => me.Ride == RideKind.OnFoot && Parked(HeavyCatalog.PloughLorry) != null, 10)) { Fail("the plough is not parked"); return; }
        Say("left");
        if (!await Heard("B", "kept", 30)) Fail("B never compared the parked plough");
    }

    private async Task RunB(FootPlayer me)
    {
        if (!await Heard("A", "hello", 120)) { Fail("A never came"); return; }
        Say("ready");
        if (await HeardStarting("A", "sprays", 90) is not { } line) { Fail("A never sprayed"); return; }
        var parts = line.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        int k = System.Array.IndexOf(parts, "sprays");
        float P(int i) => float.Parse(parts[k + i], CultureInfo.InvariantCulture);
        var want = new Vector2(P(1), P(2));
        bool seen = await Until(() => Other(me) is { WaterFalls: { } w } a && a.ToLocal(w) is var l && new Vector2(l.X, l.Z).DistanceTo(want) < 1.5f, 10);
        Expect(seen && Other(me) is { Visual: HeavyRig { Fitting: WaterMonitor { Sprays: true } } }, $"B sees A's water come down at {want}: {(Other(me) is { WaterFalls: { } f } o ? o.ToLocal(f) : "none")}");
        Say("wet");
        if (!await Heard("A", "parked", 30)) { Fail("A never parked"); return; }
        Expect(await Until(() => Parked(HeavyCatalog.FireEngine) is { Ride: Truck { Tipped: false } }, 10), "the parked tender is dry");
        Say("dry");
        if (!await Heard("A", "blade", 60)) { Fail("A never lowered the blade"); return; }
        Expect(await Until(() => Other(me) is { Visual: HeavyRig { Fitting: PloughFitting { Down: > 0.95f } } }, 10), "B sees A's blade down");
        Say("bladed");
        if (!await Heard("A", "left", 30)) { Fail("A never left the plough"); return; }
        Expect(await Until(() => Parked(HeavyCatalog.PloughLorry) is { Ride: Truck { Tipped: true } }, 10), "the parked plough keeps it down");
        Say("kept");
    }
}
