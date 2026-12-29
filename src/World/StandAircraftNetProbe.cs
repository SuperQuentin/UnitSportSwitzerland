using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.World;

/// <summary>
/// <c>--standaircraft T|R</c> with <c>--connect</c> (<c>tools/standaircraftnetcheck.sh</c>, #3281): T takes an A320 from its stand; the stand stays empty while T sits in it
/// and while it is left elsewhere; T leaves a lorry on the empty stand. After the server's restart R finds the lorry there and no aircraft in it, and one once the lorry is gone.
/// </summary>
public partial class StandAircraftNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--standaircraft");

    public StandAircraftNetProbe(ItemController items) : base(items, "standnet", "SA") { }
    public StandAircraftNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    /// <summary>An ordinary lorry: the containers keep it.</summary>
    private const RideKind Lorry = (RideKind)104;
    /// <summary>Long enough for a stand to be filled again (<c>--standrespawn 4</c>, looked at every 3 s).</summary>
    private const double Refill = 16;

    private static System.Collections.Generic.List<VehicleBody> Of(RideKind kind) => VehicleManager.Instance is not { } all ? [] :
        [.. all.GetChildren().OfType<VehicleBody>().Where(v => v.Kind == kind && !v.IsQueuedForDeletion()).OrderBy(v => v.Name.ToString(), System.StringComparer.Ordinal)];
    private static VehicleBody? Named(string name) => Of(RideKind.A320).FirstOrDefault(v => v.Name == name);
    private static string Names() => string.Join(", ", Of(RideKind.A320).Select(v => v.Name));

    public override async void _Ready()
    {
        _role = Role ?? "T";
        if (!await Joined(200)) { await Finish(0); return; }
        await (_role == "R" ? RunR(Me!) : RunT(Me!));
        await Finish(2.0);
    }

    private async Task<bool> Take(FootPlayer me, VehicleBody body)
    {
        me.PlaceAt(body.GlobalPosition + body.GlobalBasis * new Vector3(-4, 0.5f, 0), me.Rotation.Y);
        await Seconds(2);
        bool took = false;
        VehicleManager.Instance!.Claim(body, state => { me.TakeVehicle(state, 0); took = true; });
        return await Until(() => took && me.Ride != RideKind.OnFoot, 10);
    }

    private async Task RunT(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        if (!await Until(() => Of(RideKind.A320).Count == 6, 120)) { Fail($"no six aircraft at their stands: {Names()}"); return; }
        await Seconds(6);   // their stairs
        var plane = Of(RideKind.A320)[0];
        string name = plane.Name;
        var stand = plane.GlobalPosition;
        if (!await Take(me, plane)) { Fail("T does not get the aircraft"); return; }
        me.PlaceAt(stand + new Vector3(700, 0.3f, 150), me.Rotation.Y);
        await Seconds(Refill);
        Expect(Of(RideKind.A320).Count == 5 && Named(name) == null, $"nothing new on the stand while T sits in its aircraft, {me.GlobalPosition.DistanceTo(stand):F0} m away: {Names()}");
        me.ExitVehicle();
        if (!await Until(() => me.Ride == RideKind.OnFoot && Of(RideKind.A320).Count == 6, 15)) { Fail($"the aircraft is not parked: {Names()}"); return; }
        await Seconds(Refill);
        Expect(Of(RideKind.A320).Count == 6 && Named(name) is { } left && left.GlobalPosition.DistanceTo(stand) > 400, $"nor beside the one left elsewhere: {Names()}");

        me.PlaceAt(stand + new Vector3(0, 0.5f, 0), me.Rotation.Y);
        await Until(() => me.IsOnFloor(), 10);
        me.SetRide(Lorry);
        await Seconds(1.5);
        me.ExitVehicle();
        Expect(await Until(() => Of(Lorry).Count == 1, 10) && Of(Lorry)[0].GlobalPosition.DistanceTo(stand) < 15, "T leaves a lorry on the empty stand");
        await Seconds(12);   // (the containers write it down every five)
    }

    private async Task RunR(FootPlayer me)
    {
        if (!await LogIn("test")) return;
        if (!await Until(() => Of(Lorry).Count == 1 && Of(RideKind.A320).Count >= 5, 120)) { Fail($"no lorry and aircraft after the restart: {Of(Lorry).Count}, {Names()}"); return; }
        // (this client was started in January, the server in July)
        Expect(Calendar.Today.Month == 1 && Airports.Flights.AirportFlights.Day.Month == 7 && !Airports.Ramp.AirfieldSky.Season(46.9),
            $"it is summer at the airport, as on the server: {Airports.Flights.AirportFlights.Day:yyyy-MM-dd} there, {Calendar.Today:yyyy-MM-dd} here");
        await Seconds(Refill);
        var lorry = Of(Lorry)[0];
        var at = lorry.GlobalPosition;
        Expect(Of(RideKind.A320).Count == 5 && Of(RideKind.A320).All(v => v.GlobalPosition.DistanceTo(at) > 20), $"after the restart no aircraft is put into the lorry on its stand: {Names()}");
        if (!await Take(me, lorry)) { Fail("R does not get the lorry"); return; }
        me.SetRide(RideKind.OnFoot);   // put away, not parked
        me.PlaceAt(at + new Vector3(700, 0.5f, 150), me.Rotation.Y);
        Expect(await Until(() => Of(RideKind.A320).Count == 6, 60), $"once it is gone the stand fills: {Names()}");
        await Seconds(Refill);
        Expect(Of(RideKind.A320).Count == 6 && Of(RideKind.A320).Select(v => v.Name.ToString()).Distinct().Count() == 6, $"and once only: {Names()}");
    }
}
