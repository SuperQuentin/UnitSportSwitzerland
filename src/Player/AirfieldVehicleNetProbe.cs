using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Vehicles;
using UnitSport.XR;

namespace UnitSport.Player;

/// <summary>
/// <c>--airfieldvehiclenet A|B</c> with <c>--connect</c> (<c>tools/airfieldvehiclenetcheck.sh</c>, #3163): a crash tender's water and a plough's blade as another player
/// has them; and with S, W, L, R, P and Q (<c>tools/airfieldsparenetcheck.sh</c>) what becomes of an airport's spare one that is driven away. A sprays, B sees the water come down where A has it; A gets out, and B's parked one is dry. A lowers a plough's blade and parks it, and B's keeps it down.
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
        await (_role switch { "A" => RunA(Me!), "S" => RunS(Me!), "W" => RunW(Me!), "R" => RunR(Me!), "L" => RunL(), "P" => RunP(Me!), "Q" => RunQ(Me!), _ => RunB(Me!) });
        await Finish(2.0);
    }

    private FootPlayer? Other(FootPlayer me) => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => p != me && !p.Npc);
    private static VehicleBody? Parked(RideKind kind) => VehicleManager.Instance?.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Kind == kind && !v.IsQueuedForDeletion());
    private static string F(float v) => v.ToString("F2", CultureInfo.InvariantCulture);

    private static System.Collections.Generic.List<VehicleBody> Airfield() => VehicleManager.Instance is not { } all ? [] :
        [.. all.GetChildren().OfType<VehicleBody>().Where(v => !v.IsQueuedForDeletion() && (int)v.Kind is >= 109 and <= 112)];
    private static bool AtItsPlace(VehicleBody v) => v.Name.ToString().StartsWith(AirRamp.SparePrefix, System.StringComparison.Ordinal);
    private static string Names() => string.Join(", ", Airfield().Select(v => $"{(int)v.Kind} {v.Name}"));

    /// <summary>Takes the airport's crash tender, sits in it away from its place, leaves it there and leaves the game.</summary>
    private async Task RunS(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        bool ready = false;
        for (int i = 0; i < 40 && !ready; i++) { Say("hello"); ready = await Heard("W", "ready", 3); }
        if (!ready) { Fail("W never got ready"); return; }
        if (!await Until(() => Airfield().Count(AtItsPlace) == 4, 90)) { Fail($"no four spare vehicles: {Names()}"); return; }
        var tender = Parked(HeavyCatalog.FireEngine)!;
        var place = tender.GlobalPosition;
        me.PlaceAt(place + tender.GlobalBasis * new Vector3(-3.2f, 0.5f, -2), me.Rotation.Y);
        await Seconds(2);
        bool took = false;
        VehicleManager.Instance!.Claim(tender, state => { me.TakeVehicle(state, 0); took = true; });
        if (!await Until(() => took && me.Heavy != null, 10)) { Fail("S does not get the tender"); return; }
        me.Heavy!.ShiftOverride = HeavyShift.Automatic;
        me.RideControls = () => new RideInput(1, 0, 0, false);
        bool away = await Until(() => me.GlobalPosition.DistanceTo(place) > 70, 40);
        me.RideControls = () => new RideInput(0, 1, 0, false);
        Expect(away && await Until(() => me.GroundSpeed < 0.3f, 20), $"S drives it {me.GlobalPosition.DistanceTo(place):F0} m away");
        me.WaterControls = () => (true, 0.5f, 35);
        if (!await Until(() => me.WaterFalls != null, 3)) { Fail("S does not spray"); return; }
        await Seconds(1);
        var falls = me.ToLocal(me.WaterFalls!.Value);
        Say($"sits {F(falls.X)} {F(falls.Z)}");
        if (!await Heard("W", "none", 60)) { Fail("W never looked while S sat in it"); return; }
        me.WaterControls = null;
        me.RideControls = null;
        me.ExitVehicle();
        if (!await Until(() => me.Ride == RideKind.OnFoot && Parked(HeavyCatalog.FireEngine) != null, 10)) { Fail("the tender is not parked"); return; }
        Say("left");
        if (!await Heard("W", "single", 60)) { Fail("W never looked at the one that was left"); return; }

        if (Parked(HeavyCatalog.PloughLorry) is not { } plough) { Fail("no plough"); return; }
        me.PlaceAt(plough.GlobalPosition + plough.GlobalBasis * new Vector3(0, 0.5f, -9), me.Rotation.Y);
        await Seconds(2);
        took = false;
        VehicleManager.Instance!.Claim(plough, state => { me.TakeVehicle(state, 0); took = true; });
        if (!await Until(() => took && me.Heavy != null, 10)) { Fail("S does not get the plough"); return; }
        await Seconds(1);
        XrPad.Press(PlayerInput.Destination, true);
        await Seconds(0.1);
        XrPad.Press(PlayerInput.Destination, false);
        Expect(await Until(() => me.Heavy is { Tipped: true }, 3), "S lowers the plough's blade");
        Say("blade");
        if (!await Heard("W", "bladed", 40)) { Fail("W never saw the blade"); return; }
        me.ExitVehicle();
        Expect(await Until(() => me.Ride == RideKind.OnFoot && Parked(HeavyCatalog.PloughLorry) != null, 10), "S leaves the plough");
    }

    /// <summary>Watches: no second tender while S sits in it, nor once it is left; and S gone, the one left is still there.</summary>
    private async Task RunW(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        if (!await Heard("S", "hello", 200)) { Fail("S never came"); return; }
        if (!await Until(() => Airfield().Count(AtItsPlace) == 4, 90)) { Fail($"no four spare vehicles: {Names()}"); return; }
        var tender = Parked(HeavyCatalog.FireEngine)!;
        // out of the way and of sight of the place, or that alone would keep it empty
        me.PlaceAt(tender.GlobalPosition + tender.GlobalBasis * new Vector3(60, 0.5f, 0), me.Rotation.Y);
        Say("ready");
        if (await HeardStarting("S", "sits", 120) is not { } line) { Fail("S never sat in it"); return; }
        var parts = line.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        int k = System.Array.IndexOf(parts, "sits");
        var want = new Vector2(float.Parse(parts[k + 1], CultureInfo.InvariantCulture), float.Parse(parts[k + 2], CultureInfo.InvariantCulture));
        Expect(await Until(() => Other(me) is { WaterFalls: { } w } s && s.ToLocal(w) is var l && new Vector2(l.X, l.Z).DistanceTo(want) < 1.5f
            && s.Visual is HeavyRig { Fitting: WaterMonitor { Sprays: true } }, 10), $"W sees S's water come down at {want}");
        await Seconds(12);   // its place would fill again after 4 s
        Expect(Airfield().Count == 3 && Parked(HeavyCatalog.FireEngine) == null, $"no second tender while S sits in the first: {Names()}");
        Say("none");
        if (!await Heard("S", "left", 60)) { Fail("S never left it"); return; }
        await Seconds(12);
        Expect(Airfield().Count == 4 && Parked(HeavyCatalog.FireEngine) is { } left && !AtItsPlace(left), $"no second tender beside the one left: {Names()}");
        Say("single");
        if (!await Heard("S", "blade", 60)) { Fail("S never lowered the blade"); return; }
        Expect(await Until(() => Other(me) is { Visual: HeavyRig { Fitting: PloughFitting { Down: > 0.95f } } }, 10), "W sees S's blade down");
        Say("bladed");
        if (!await Until(() => Other(me) == null, 60)) { Fail("S is still in the game"); return; }
        await Seconds(12);
        Expect(Airfield().Count == 4 && Parked(HeavyCatalog.FireEngine) is { } still && !AtItsPlace(still), $"S gone, the one it left stands there with W near: {Names()}");
        Say("alone");   // (the script lets L come now)
        if (!await Heard("L", "seen", 300)) Fail("L never came");
    }

    /// <summary>Comes last, with one of the four driven away and left: it has the same four.</summary>
    private async Task RunL()
    {
        await Until(() => Airfield().Count == 4, 60);
        await Seconds(3);
        Expect(Airfield().Count == 4 && Airfield().Select(v => v.Kind).Distinct().Count() == 4 && Parked(HeavyCatalog.FireEngine) is { } left && !AtItsPlace(left),
            $"who comes late has the same four: {Names()}");
        Say("seen");
    }

    // ---- who gives way to a driven one: the ramp's lorries on every peer, an aircraft on the server -------------------

    private static bool Beside(FootPlayer me)
    {
        if (AirRamp.Instance is not { } ramp || (ramp.Find(AirRamp.Sight.Bridge) ?? ramp.Find(AirRamp.Sight.Remote)) is not { } at) return false;
        me.PlaceAt(at.At + at.Ahead * 45 + Vector3.Up * 0.5f, me.Rotation.Y);
        return true;
    }

    /// <summary>At the wheel of a crash tender in the way of one of the ramp's lorries, then behind an aircraft that is to be pushed back.</summary>
    private async Task RunP(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        bool ready = false;
        for (int i = 0; i < 60 && !ready; i++) { Say("hello"); ready = await Heard("Q", "ready", 3); }
        if (!ready) { Fail("Q never got ready"); return; }
        if (!await Until(() => Beside(me), 240)) { Fail("no aircraft is served"); return; }
        await Until(() => me.IsOnFloor(), 10);
        if (!me.SetRide(HeavyCatalog.FireEngine)) { Fail("P does not get a tender"); return; }
        (Vector3 At, Vector3 Ahead, float Reach, string What)? drives = null;
        if (!await Until(() => (drives = AirRamp.Instance!.Find(AirRamp.Sight.Driving)) != null, 400)) { Fail("no lorry drives there"); return; }
        me.PlaceAt(drives!.Value.At + Vector3.Up * 0.2f, me.Rotation.Y);
        Expect(await Until(() => AirRamp.Instance!.Counts.Held > 0, 12), $"P has the lorry wait: {drives.Value.What}");
        Say("stands");
        bool seen = await Heard("Q", "held", 60);
        me.SetRide(RideKind.OnFoot);
        me.PlaceAt(me.GlobalPosition + new Vector3(0, 0.5f, 160), me.Rotation.Y);
        Say("gone");
        if (!seen || !await Heard("Q", "drives", 60)) { Fail("Q never saw it wait and go on"); return; }

        // the next one to leave: behind its tail, until a minute and a half after its time
        if (AirTraffic.Instance is not { } air || VehicleManager.Instance?.Origin is not { } origin) { Fail("no traffic"); return; }
        var f = air.Fields.First(x => x.Craft.Count > 0);
        double now = AirTraffic.Clock;
        var next = f.Craft.Values.Where(c => c.Track.Any && c.Track.StoodSince(now) != null).Select(c => (C: c, D: AirTrafficCheck.Leaves(f, c, now)))
            .Where(x => x.D is { } d && d.Blocks > AirTraffic.At(now).AddMinutes(0.5)).OrderBy(x => x.D!.Blocks).FirstOrDefault();
        if (next.C == null) { Fail("no aircraft is to leave"); return; }
        var stood = air.PlaceNow(f, next.C, now);
        float h = next.C.Track.At(now).Heading;
        var ahead = origin.Frame.WorldOfEnu(stood, new Vector3(Mathf.Sin(h), 0, -Mathf.Cos(h)));
        GD.Print($"{Log} behind {next.C.Card.Callsign}, which leaves at {next.D!.Blocks:HH:mm}");
        await Until(() => me.IsOnFloor(), 10);
        if (!me.SetRide(HeavyCatalog.FireEngine)) { Fail("P gets no second tender"); return; }
        me.PlaceAt(stood - ahead * (next.C.Dress.Type.Length * 0.6f + 14) + Vector3.Up * 0.3f, me.Rotation.Y);
        float Went() => air.PlaceNow(f, next.C, AirTraffic.Clock).DistanceTo(stood);
        await Until(() => Went() > 3 || AirTraffic.At(AirTraffic.Clock) > next.D.Blocks.AddMinutes(1.5), 1500);
        float then = Went();
        var tender = me.GlobalPosition;
        me.SetRide(RideKind.OnFoot);
        me.PlaceAt(me.GlobalPosition + origin.Frame.WorldOfEnu(stood, new Vector3(Mathf.Cos(h), 0, Mathf.Sin(h))) * 120 + Vector3.Up * 0.5f, me.Rotation.Y);
        double free = AirTraffic.Clock;
        bool left = await Until(() => Went() > 5, 400);
        Expect(then < 3 && left, $"the aircraft stands {then:F1} m from its place while the tender is behind it, and {(left ? $"goes {AirTraffic.Clock - free:F0} s after" : "never goes after")}");
        Expect(tender.DistanceTo(stood) > next.C.Dress.Type.Length * 0.5f, "the tender was not pushed away");
    }

    private async Task RunQ(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        if (!await Heard("P", "hello", 200)) { Fail("P never came"); return; }
        await Until(() => Beside(me), 120);
        Say("ready");
        if (!await Heard("P", "stands", 900)) { Fail("P never stood in the way"); return; }
        if (Other(me) is not { } p) { Fail("no P"); return; }
        me.PlaceAt(p.GlobalPosition + p.GlobalBasis * new Vector3(22, 0.5f, 0), me.Rotation.Y);
        Expect(await Until(() => AirRamp.Instance!.Counts.Held > 0, 30), "Q has the lorry wait for P's tender too");
        Say("held");
        if (!await Heard("P", "gone", 40)) { Fail("P never went"); return; }
        Expect(await Until(() => AirRamp.Instance!.Counts.Held == 0, 30), "and go on once it is gone");
        Say("drives");
    }

    /// <summary>After the server's restart: each of the four once, at its place; and the place of one that is gone for good fills again.</summary>
    private async Task RunR(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        await Until(() => Airfield().Count(AtItsPlace) == 4, 90);
        await Seconds(12);
        Expect(Airfield().Count == 4 && Airfield().All(AtItsPlace) && Airfield().Select(v => v.Kind).Distinct().Count() == 4, $"after the restart each stands once, at its place: {Names()}");

        if (Parked(HeavyCatalog.FollowMeCar) is not { } car) return;
        var place = car.GlobalPosition;
        me.PlaceAt(place + car.GlobalBasis * new Vector3(0, 0.5f, -5), me.Rotation.Y);
        await Seconds(2);
        bool took = false;
        VehicleManager.Instance!.Claim(car, state => { me.TakeVehicle(state, 0); took = true; });
        if (!await Until(() => took && me.Heavy != null, 10)) { Fail("R does not get the follow-me car"); return; }
        await Seconds(1);
        me.SetRide(RideKind.OnFoot);   // put away, not parked
        if (!await Until(() => Airfield().Count == 3, 10)) { Fail($"the car is not gone: {Names()}"); return; }
        me.PlaceAt(place + new Vector3(60, 0.5f, 0), me.Rotation.Y);
        Expect(await Until(() => Airfield().Count == 4 && Airfield().All(AtItsPlace), 40), $"its place fills again, between the others: {Names()}");
    }

    private async Task RunA(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        bool ready = false;
        for (int i = 0; i < 40 && !ready; i++) { Say("hello"); ready = await Heard("B", "ready", 3); }
        if (!ready) { Fail("B never got ready"); return; }

        // an ordinary lorry left beside them: what the server's containers do keep (the script looks at their store at the end)
        me.SetRide((RideKind)104);
        await Seconds(1);
        me.ExitVehicle();
        if (!await Until(() => me.Ride == RideKind.OnFoot && Parked((RideKind)104) != null, 10)) { Fail("the tipper is not parked"); return; }
        me.PlaceAt(me.GlobalPosition + new Vector3(-16, 0.5f, 0), me.Rotation.Y);
        await Seconds(1);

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
