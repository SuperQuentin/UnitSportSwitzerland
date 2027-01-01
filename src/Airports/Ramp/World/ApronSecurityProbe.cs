using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// <c>--apronsecurity A|B</c> with <c>--connect</c> (<c>tools/apronsecuritynetcheck.sh</c>, #3264): A drives on a taxiway of the test airport without right, is told off,
/// goes behind the security car and leaves; comes back and does not follow; then takes one of the airport's own vehicles, which nobody minds until it is on a runway.
/// B stands by and has the car where A has it.
/// </summary>
public partial class ApronSecurityProbe : ChatProbe
{
    public static string? Role => RoleArg("--apronsecurity");

    public ApronSecurityProbe(ItemController items) : base(items, "apronsec", "AS", "apronsecurity_") { }
    public ApronSecurityProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    private static AirTraffic.Field? Field => AirTraffic.Instance?.Fields.FirstOrDefault();
    private static (Vector2 At, SecurityAct Act)? Car => ApronSecurity.Instance?.Cars.Select(c => ((Vector2, SecurityAct)?)(c.At, c.Act)).FirstOrDefault();
    private static string F(float v) => v.ToString("F1", CultureInfo.InvariantCulture);
    private static string Now => Car is { } c ? $"{c.Act} at {F(c.At.X)},{F(c.At.Y)}, last word {ApronSecurity.Instance!.LastTold}" : "no car";

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(200)) { await Finish(0); return; }
        await (_role == "A" ? RunA(Me!) : RunB(Me!));
        await Finish(2.0);
    }

    private static bool Told(SecurityLine l) => ApronSecurity.Instance!.LastTold == l;
    private static void Put(FootPlayer me, Vector2 at) { if (AirCalls.Instance!.Place(Field!.Code, at) is { } p) me.PlaceAt(p + Vector3.Up * 0.6f, me.Rotation.Y); }

    /// <summary>Into a vehicle, or out of one, as soon as the feet are on the ground: refused before (a slow machine is still falling after a second).</summary>
    private async Task Ride(FootPlayer me, RideKind kind) => Expect(await Until(() => me.SetRide(kind), 30), $"A gets {(kind == RideKind.OnFoot ? "out" : $"into {kind}")}");

    /// <summary>With a window (<c>WINDOWED=1</c>): the car and the player from the car's side, <paramref name="far"/> metres off.</summary>
    private async Task Picture(FootPlayer me, string name, float far, float side = 0.8f)
    {
        if (DisplayServer.GetName() == "headless" || ApronSecurity.Instance?.Cars.Select(c => c.Rig).FirstOrDefault() is not { } rig || !rig.Visible) return;
        var had = GetViewport().GetCamera3D();
        var camera = new Camera3D { Fov = 45, Far = 9000 };
        AddChild(camera);
        var ahead = -rig.GlobalBasis.Z;
        var mid = me.GlobalPosition.DistanceTo(rig.GlobalPosition) < 30 ? (rig.GlobalPosition + me.GlobalPosition) / 2 : rig.GlobalPosition;
        camera.GlobalPosition = mid + (rig.GlobalBasis.X * side + ahead * (1 - side)).Normalized() * far + Vector3.Up * far * 0.28f;
        camera.LookAt(mid + Vector3.Up * 1.2f);
        camera.MakeCurrent();
        await Seconds(0.6);
        GD.Print($"{Log} wrote {Shot(name)}: {Now}");
        if (IsInstanceValid(had)) had!.MakeCurrent();
        camera.QueueFree();
    }

    private async Task RunA(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        bool ready = false;
        for (int i = 0; i < 60 && !ready; i++) { Say("hello"); ready = await Heard("B", "ready", 3); }
        if (!ready) { Fail("B never got ready"); return; }
        if (!await Until(() => Field != null && Car != null, 180)) { Fail("no security car in its place"); return; }
        if (AirfieldMaps() is not { } site) { Fail("no site"); return; }
        var g = site.Taxi;
        var home = Car!.Value.At;
        // a taxiway some way from the car, off the runways
        var spot = g.Edges.Select(e => (g.Nodes[e.A].At + g.Nodes[e.B].At) * 0.5).Select(p => new Vector2((float)p.X, (float)p.Y))
            .Where(p => SecurityRules.RunwayAt(site, p) == null && p.DistanceTo(home) > 120).OrderBy(p => p.DistanceTo(home)).First();
        var away = new Vector2(spot.X, spot.Y) + (spot - home).Normalized() * 2500;
        GD.Print($"{Log} the car's place {home}, the taxiway {spot}");

        var car = CarCatalog.All[0].Kind;
        Put(me, spot);
        await Seconds(1);
        await Ride(me, car);
        Expect(await Until(() => Told(SecurityLine.Apron), 90), $"A is told off: {Now}");
        await Picture(me, "told", 17);
        await Picture(me, "near", 7.5f, 0.55f);
        Expect(await Until(() => Told(SecurityLine.Follow), 15), $"and shown the way: {Now}");
        Say($"car {F(Car!.Value.At.X)} {F(Car.Value.At.Y)}");
        if (!await Heard("B", "same", 30)) { Fail("B never saw it"); return; }
        // behind it where it drove, a hop at a time: never before it, there it stops for them
        var led = Car!.Value.At;
        var trail = new List<Vector2> { led };
        for (int i = 0; i < 200 && Car is { Act: SecurityAct.Leads } c && !Told(SecurityLine.Out); i++)
        {
            if (c.At.DistanceTo(trail[^1]) > 2) trail.Add(c.At);
            int behind = trail.FindLastIndex(t => t.DistanceTo(c.At) > 13);
            if (behind >= 0 && AirCalls.Instance!.Place(Field!.Code, c.At) is { } p && me.GlobalPosition.DistanceTo(p) > 22) Put(me, trail[behind]);
            await Seconds(0.7);
            if (i == 14) await Picture(me, "leads", 20, 0.65f);
        }
        Expect(Told(SecurityLine.Out) && Car!.Value.At.DistanceTo(led) > 20, $"A is led {Car!.Value.At.DistanceTo(led):F0} m to the way out: {Now}");
        Put(me, away);
        Expect(await Until(() => Car is { Act: SecurityAct.Leaves or SecurityAct.Home }, 30), $"the car leaves once A is gone: {Now}");
        Expect(await Until(() => Car is { Act: SecurityAct.Home } c && c.At.DistanceTo(home) < 1, 240), $"and is home again: {Now}");
        await Seconds(47);

        Put(me, spot);
        Expect(await Until(() => Told(SecurityLine.Again), 90), $"A is known the second time: {Now}");
        Expect(await Until(() => Told(SecurityLine.GiveUpAgain), 200), $"and who does not follow is left alone in the end: {Now}");
        Expect(me.Ride == car && me.GlobalPosition.DistanceTo(AirCalls.Instance!.Place(Field!.Code, spot)!.Value) < 8, "A sits where A stopped: nobody moved them");

        // one of the airport's own
        await Ride(me, RideKind.OnFoot);
        await Seconds(1);
        Put(me, spot + new Vector2(6, 0));
        await Seconds(1);
        await Ride(me, HeavyCatalog.FollowMeCar);
        int told = ApronSecurity.Instance!.Told;
        await Seconds(75);   // longer than the quiet after the last time
        Expect(ApronSecurity.Instance.Told == told, $"nobody minds the follow-me car on a taxiway: {Now}");
        // nor a pilot, whose aircraft the server's copy of them has not got (#3226)
        Put(me, away);
        await Ride(me, RideKind.OnFoot);
        await Seconds(1);
        Put(me, spot);
        await Seconds(1);
        await Ride(me, RideKind.A320);
        await Seconds(25);
        Expect(me.Ride == RideKind.A320 && ApronSecurity.Instance.Told == told && Car is { Act: SecurityAct.Home }, $"nor a pilot in an airliner: {Now}");
        await Ride(me, RideKind.OnFoot);
        await Seconds(1);
        Put(me, spot);
        await Ride(me, HeavyCatalog.FollowMeCar);
        var r = site.Runways[0];
        var mid = (r.A.At + r.B.At) * 0.5;
        Put(me, new Vector2((float)mid.X, (float)mid.Y));
        Expect(await Until(() => Told(SecurityLine.Tower), 40), $"the tower minds it on a runway: {Now}");
        Put(me, away);
        Expect(await Until(() => Told(SecurityLine.TowerOff), 20), $"and is content once it is off: {Now}");
        Say("done");
    }

    private static Terrain.Format.Airports.AirportSite? AirfieldMaps() => AirRamp.Instance?.SiteOf(Field!.Code);

    private async Task RunB(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        if (!await Heard("A", "hello", 200)) { Fail("A never came"); return; }
        Say("ready");
        if (await HeardStarting("A", "car", 500) is not { } line) { Fail("A never had the car there"); return; }
        var parts = line.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        int k = System.Array.IndexOf(parts, "car");
        var want = new Vector2(Float(parts[k + 1]), Float(parts[k + 2]));
        Expect(Car is { Act: not SecurityAct.Home } c && c.At.DistanceTo(want) < 25, $"B has the car out where A has it, at {want}: {Now}");
        Expect(ApronSecurity.Instance!.Told == 0, "and is not told off for what A does");
        Say("same");
        Expect(await Heard("A", "done", 900), "A is done");
    }
}
