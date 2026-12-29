using System.Diagnostics;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Journey;

/// <summary>
/// <c>--airportjourney</c> (#3025, <c>tools/airportjourney.sh</c>), offline at an airport with flights: the whole way from the road to the seat
/// in one piece, in a car and on foot, led by nothing but the signs. Each part is a try of its own: one that fails says why, the player is
/// set at its end and the next begins. Prints a table (<see cref="JourneySheet"/>). <c>--passengershots DIR</c> (windowed): a picture of each part.
/// The road is in <c>AirportJourneyProbe.Road.cs</c>, the terminal and the aircraft in <c>AirportJourneyProbe.Hall.cs</c>, the flight and the
/// way out in <c>AirportJourneyProbe.Flight.cs</c>. <c>--journeyback</c> (with <c>--passengerlands</c>): the way out alone, from a gate to the street; <c>--journeyroad</c>: from the road to the door alone; <c>--journeyhouse</c>: its parking houses.
/// </summary>
public partial class AirportJourneyProbe : Passenger.PassengerProbe
{
    public static bool Requested => CmdArgs.Has("--airportjourney");
    private protected override string? RoleNow => "SOLO";

    public AirportJourneyProbe(ItemController items) : base(items, "airportjourney", "AJ") { }
    public AirportJourneyProbe() : this(null!) { }

    private readonly List<JourneyPart> _parts = [];
    private readonly Stopwatch _frame = Stopwatch.StartNew();
    private JourneyPart? _measured;
    private TerminalPlace _place = null!;
    private double _tried;

    private AirportSite Site => _place.Site;

    public override void _Process(double delta)
    {
        base._Process(delta);
        _measured?.Frames.Add(_frame.Elapsed.TotalMilliseconds);
        _frame.Restart();
    }

    public override async void _Ready()
    {
        _role = "SOLO";
        try
        {
            if (await Begin()) await (CmdArgs.Has("--journeyhouse") ? Houses() : CmdArgs.Has("--journeyback") ? OnlyBack() : Go());
        }
        // (one that breaks ends here, not when the run's time is up)
        catch (Exception e) { Expect(false, $"the check itself: {e}"); }
        foreach (string line in JourneySheet.Table(_parts)) GD.Print($"{Log} {line}");
        await Finish(0);
    }

    private async Task<bool> Begin()
    {
        double from = GameClock.Now;
        bool up = await Until(() => { AirTrafficCheck.OnFoot(Me, GameClock.Now - from, ref _tried); return Me is { Placed: true } me && me.IsOnFloor(); }, 200);
        Expect(up, "a player on the ground");
        if (!up) return false;
        string? only = CmdArgs.Value("--journeyterminal");
        // the terminal the road signs lead to: that of the longest kerb on the ground
        TerminalPlace? Main() => AirportTerminals.Known.Where(p => p.Input.Role == TerminalRole.Main && (only == null || p.Terminal.Id == only))
            .OrderByDescending(p => p.Site.Landside.Kerbs.Where(k => k.Terminal == p.Terminal.Id && k.Layer == 0 && k.Line.Count > 1).Select(k => SiteGeometry.Length(k.Line)).DefaultIfEmpty(0).Max()).FirstOrDefault();
        bool known = await Until(() => Main() != null && AirPassengers.Instance != null, 120);
        Expect(known, "there is an airport with a terminal");
        if (!known) return false;
        _place = Main()!;
        // (it is planned as somebody comes near; the way in starts far from it)
        Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(_place.Frame.ToEcef(0, 3, _place.Outline.Min.Y - 12))), Vector3.Zero);
        TerminalBuilding? there = null;
        bool stands = await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(_place.Key, out there) == true, 200);
        Expect(stands, $"{_place.Key} stands");
        if (!stands) return false;
        _building = there!;
        bool ready = await Until(() => LandsideStore.Of(_place, Plan) != null && Ways != null && AirportFlights.Book(Site.Code) != null, 200);
        Expect(ready, "its street side, its signs and its flights are known");
        return ready;
    }

    /// <summary>The terminal's signs, null until they hang.</summary>
    private WayPlan? Ways => AirportInfoNode.Instance?.Infos.GetValueOrDefault(_place.Key) is { Ready: true } info ? info.Ways : null;

    /// <summary>A bag on the back with a camera in it.</summary>
    private void Packed()
    {
        Pack.Clear();
        Pack.Add(ItemId.HikingPack, 1);
        Pack.WearBag(Enumerable.Range(0, Pack.Capacity).First(i => Pack[i].Id == ItemId.HikingPack));
        Pack.Put(Inventory.HotbarSize + Inventory.BasePack, new ItemStack(ItemId.Camera, 1));
    }

    private async Task Go()
    {
        Packed();
        if (await ToTheRoad())
        {
            await Part("drive in by the signs", DriveIn, AtTheKerb);
            await Part("park", ParkTheCar, OnFootInThePark);
        }
        else await OnFootInThePark();
        await Part("fingerposts to the door", ToTheDoor, InTheHall);
        if (CmdArgs.Has("--journeyroad")) return;
        await Part("signs to the desks", ToTheDesk, AtTheDesk);
        await Part("ticket, check-in, bag", AtTheCounter, ByRequest);
        if (_flight == null) { Expect(false, "no flight to go on for"); return; }
        PlanTheWay();
        await Part("signs to security", ThroughTheArch, () => SetOn(_airside));
        if (_abroad > _airside) await Part("passports", p => Along(p, _airside, _abroad, "j6b_passports"), () => SetOn(_abroad));
        await Part("signs to the gate", ToTheGate, AtTheReader);
        await Part("pass and bridge", Aboard, IntoTheCabin);
        await Part("to the seat", ToTheSeat, IntoTheSeat);
        await Part("take-off", TakeOff, null);
        await Part("the flight's button", TheButton, null);
        if (_there) await WayOut();
    }

    /// <param name="end">Sets the player at the part's end when it failed; null for the last.</param>
    private async Task Part(string name, Func<JourneyPart, Task<string?>> go, Func<Task>? end)
    {
        var part = new JourneyPart(name);
        _parts.Add(part);
        GD.Print($"{Log} -- {name}");
        try { part.Why = await go(part); }
        catch (Exception e) { part.Why = $"the check itself: {e}"; }
        _measured = null;
        if (Me is { } me) (me.WalkControls, me.RideControls) = (null, null);
        Expect(part.Why == null, part.Why == null ? F($"{name}: {part.Metres:0} m in {part.Seconds:0} s") : $"{name}: {part.Why}");
        if (part.Why == null) { if (!part.Kept) Expect(false, F($"{name}: the signs say {part.Promised} min for {part.Metres:0} m")); return; }
        await Picture($"failed_{_parts.Count}");
        if (end != null) await end();
    }

    // ---- getting on --------------------------------------------------------------------------------------------------------------

    /// <summary>The time and the frames of something the player does; a picture taken meanwhile is not counted among the frames.</summary>
    private async Task Timed(JourneyPart part, Func<Task> what)
    {
        double from = GameClock.Now;
        _frame.Restart();
        _measured = part;
        await what();
        _measured = null;
        part.Seconds += GameClock.Now - from;
    }

    private async Task Look(JourneyPart part, string picture)
    {
        _measured = null;
        await Picture(picture);
        _frame.Restart();
        _measured = part;
    }

    private Vector3 _looked;

    /// <summary>The view goes where the feet go, as somebody who looks for the next sign.</summary>
    private void LookAhead()
    {
        var way = (Me!.GlobalPosition - _looked) with { Y = 0 };
        if (way.LengthSquared() < 0.25f) return;
        _looked = Me.GlobalPosition;
        if (way.LengthSquared() < 4) Me.LookYaw = Mathf.LerpAngle(Me.LookYaw, Mathf.Atan2(-way.X, -way.Z), 0.5f);
    }

    /// <summary>On foot from point to point; null when there, else where it stopped and at what.</summary>
    private async Task<string?> OnFoot(JourneyPart part, List<Func<Vector3>> points, string? picture)
    {
        int leg = 0;
        double best = double.MaxValue, bestAt = GameClock.Now;
        bool stuck = false;
        var was = Me!.GlobalPosition;
        double gone = 0;
        Me.WalkControls = () =>
        {
            float moved = ((Me.GlobalPosition - was) with { Y = 0 }).Length();
            if (moved < 2) gone += moved;   // (an origin shift is no step)
            was = Me.GlobalPosition;
            LookAhead();
            if (stuck || leg >= points.Count) return (Vector3.Zero, false);
            var to = (points[leg]() - Me.GlobalPosition) with { Y = 0 };
            if (to.Length() < 0.4f) { leg++; (best, bestAt) = (double.MaxValue, GameClock.Now); return (Vector3.Zero, false); }
            if (to.Length() < best - 0.15) (best, bestAt) = (to.Length(), GameClock.Now);
            else if (GameClock.Now - bestAt > 6) stuck = true;
            return (to.Normalized(), false);
        };
        await Timed(part, async () =>
        {
            await Until(() => stuck || leg >= Math.Max(1, points.Count / 2), 900);
            if (picture != null && !stuck) await Look(part, picture);
            await Until(() => stuck || leg >= points.Count, 900);
        });
        Me.WalkControls = null;
        part.Metres += gone;
        return leg >= points.Count ? null : F($"stuck at {Me.Global.Geodetic} after {gone:0} m, {best:0.0} m before point {leg + 1} of {points.Count}, against {Against()}");
    }

    private string Against()
    {
        var on = Enumerable.Range(0, Me!.GetSlideCollisionCount()).Select(i => Me.GetSlideCollision(i)).Where(c => MathF.Abs(c.GetNormal().Y) < 0.7f)
            .Select(c => c.GetCollider() is Node n ? $"{n.GetParent()?.Name}/{n.Name}" : "?").Distinct().ToList();
        return on.Count == 0 ? "nothing it touches" : string.Join(", ", on);
    }
}
