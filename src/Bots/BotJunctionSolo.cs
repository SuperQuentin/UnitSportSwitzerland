using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Bots;

/// <summary>
/// <c>--botjunctioncheck red|yield|allway --bots 1 --botsat P</c> (offline, <c>tools/botjunctioncheck.sh</c>, #2248): a bot at the
/// wheel obeys the junction it drives through, by the traffic's own junction step (<see cref="BotJunctions"/>). The nearest junction
/// of the kind to the bot (<see cref="Traffic.FindGuestSite"/>); the bot put in a car 70 m before its stop line and sent 50 m past it.
/// <list type="bullet">
/// <item><c>red</c>: it starts once its arm's car groups stay red for 18 s more; it must stand for the red short of the line and
/// never cross it on red (its guest's red runs), then go on the green.</item>
/// <item><c>yield</c>: the player stands 6 m beside the junction (someone the yield line gives way to, as the cars' rule counts it)
/// until the bot has stood for it at the line 4 s, then steps away; the bot must stand for it, then go.</item>
/// <item><c>allway</c>: it must come to a full stop at its stop line (HTA s. 136), then go in its turn.</item>
/// </list>
/// Every kind: past the junction within 120 s, never "stuck" or put back on its line. RESULT ok or FAILED.
/// </summary>
public partial class BotJunctionSolo : Node
{
    public static string? Kind => CmdArgs.Value("--botjunctioncheck");
    public static bool Requested => CmdArgs.Has("--botjunctioncheck");

    private readonly Func<FootPlayer?> _me;
    private readonly Action _onFoot;
    private int _failures;
    private const string Log = "[botjunction]";

    public BotJunctionSolo(Func<FootPlayer?> me, Action onFoot)
    {
        _me = me;
        _onFoot = onFoot;
        Name = "BotJunctionSolo";
    }

    public override async void _Ready()
    {
        try { await Run(Kind ?? "red"); }
        catch (Exception e) { Expect(false, $"threw: {e}"); }
        GD.Print(_failures == 0 ? $"{Log} RESULT: ok" : $"{Log} RESULT: FAILED ({_failures})");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run(string kind)
    {
        // --botsat places bots by LV95: elsewhere (London's leaves) the check adds its own beside the player
        bool own = !CmdArgs.Has("--botsat");
        if (!own && !await Until(() => BotDirector.Instance?.All.FirstOrDefault() is { } b && b.Body.IsOnFloor(), 300)) { Expect(false, "a bot stands on the ground"); return; }
        _onFoot();
        if (!await Until(() => _me() is { } me && me.IsOnFloor(), 300)) { Expect(false, "the player stands on the ground"); return; }
        if (own)
        {
            var me = _me()!;
            if (BotDirector.Instance?.Add(me.Origin!.ToGlobal(me.GlobalPosition + new Vector3(4f, 2f, 0f)), 0f,
                    BotProfile.For(1, 0, BotDifficulty.Normal, new System.Collections.Generic.HashSet<string>())) is null)
            { Expect(false, "a bot added beside the player"); return; }
            if (!await Until(() => BotDirector.Instance!.All.FirstOrDefault() is { } b && b.Body.IsOnFloor(), 120)) { Expect(false, "the bot stands on the ground"); return; }
        }
        var bot = BotDirector.Instance!.All.First();
        var body = bot.Body;
        if (!await Until(() => Traffic.Current?.Roads is { Edges.Count: > 0 }, 120)) { Expect(false, "the traffic has its road graph"); return; }
        var traffic = Traffic.Current!;
        // the graph round the bot built (the traffic's graphs follow the camera, which is over the player)
        // the road straight for 70 m into it, or 40 m in a town of short blocks
        if ((traffic.FindGuestSite(kind, body.GlobalPosition) ?? traffic.FindGuestSite(kind, body.GlobalPosition, 40f)) is not { } site)
        { Expect(false, $"a {kind} junction near the bot ({traffic.LastSiteSearch})"); return; }
        GD.Print($"{Log} {site.What}; line at {site.Line}, start {site.Start}, goal {site.Goal}");
        bot.Brain = new HoldBrain();

        // the player out of the way, off the road beside the line (the yield: beside the junction, someone to give way to)
        var side = new Vector3(-site.Dir.Z, 0f, site.Dir.X);
        var stand = kind == "yield" ? site.Junction + side * 6f : site.Line + side * 12f - site.Dir * 20f;
        PutPlayer(stand, site.Line);
        // the lights: start when they will stay red long enough for it to get there
        if (kind == "red" && site.RedLeft is { } redLeft)
        {
            if (!await Until(() => redLeft() >= 15.0, 200)) { Expect(false, $"its group turned red with 15 s to run within 200 s (now red for {redLeft():F1} s more)"); return; }
            GD.Print($"{Log} red for {redLeft():F0} s more: go");
        }

        // in a car 70 m before the line, its nose along the road
        var car = (RideKind)8;
        if (Rideable.Create(car) is not { IsVehicle: true } ride || body.Origin is not { } origin) { Expect(false, "a car to drive"); return; }
        float yaw = Mathf.Atan2(-site.Dir.X, -site.Dir.Z);
        // the player moved there just now: the ground and its collision stream in first, then the bot stands at the start on foot
        float g = 0f;
        if (!await Until(() => body.Terrain?.TryGetSurface(site.Start, out g) == true, 120)) { Expect(false, "the ground at the start streamed in"); return; }
        var at = site.Start;
        at.Y = g + 0.6f;
        body.GlobalPosition = at;
        body.Velocity = Vector3.Zero;
        if (!await Until(() => { if (body.IsOnFloor()) return true; if (body.GlobalPosition.Y < g - 2f) { body.GlobalPosition = at; body.Velocity = Vector3.Zero; } return false; }, 120))
        { Expect(false, "the bot stands at the start"); return; }
        at = body.GlobalPosition + Vector3.Up * 0.6f;
        await Frames(5);
        body.TakeVehicle(new VehicleState(car, origin.ToGlobal(at), yaw, Vector3.Zero, ride.MaxHealth, EngineOn: true, Wrecked: false,
            Throttle: 0f, SpawnedAt: 0), 0);
        await Frames(10);
        Expect(BotDriving.Mounted(bot), $"the bot sits in a {car}");
        var brain = new ToBrain(site.Goal);
        bot.Brain = brain;
        // what the pilot asks of the car, for the trace
        RideInput lastInput = default;
        if (body.RideControls is { } controls) body.RideControls = () => lastInput = controls();

        // watch it to the junction and past
        bool stood = false, crossed = false, ranRed = false, onGraph = false;
        World.Traffic.Guest? lastGuest = null;
        int traceTick = 0, turnStops = 0;
        bool routeSeen = false;
        float standAlong = float.NaN, crossSpeed = 0f;
        double standFor = 0, t = 0;
        string whyAtStand = "";
        bool released = kind != "yield";
        while (t < 150 && !crossed && !brain.Done)
        {
            await Seconds(0.1);
            t += 0.1;
            if (!IsInstanceValid(body)) { Expect(false, "the bot's body is still there"); return; }
            var pos = body.GlobalPosition;
            float along = MathX.Flat(pos - site.Line).Dot(site.Dir);
            float v = body.RideSpeed;
            var guest = bot.Drive.Guest;
            if (guest != null) { lastGuest = guest; onGraph |= guest.OnGraph; }
            // its route, once planned: does it pass its line at all (a start on the wrong carriageway went round the block)
            if (!routeSeen && bot.Drive.Pilot is { } planned)
            {
                routeSeen = true;
                float least = float.MaxValue;
                foreach (var c in planned.Route.Centre) least = Math.Min(least, MathX.FlatLength(c - site.Line));
                GD.Print($"{Log} its route: {planned.Route.Centre.Count} points, {MathX.FlatLength(planned.Route.Centre[0] - pos):F1} m from it at the start, passing {least:F1} m from its line");
            }
            if (++traceTick % 10 == 0) GD.Print($"{Log} t {t:F0} s, {along:F0} m past its line, {v * 3.6f:F0} km/h, guest {(guest is null ? "none" : $"on graph {guest.OnGraph} why \"{guest.Why}\" {guest.Trace}")}; pilot {(bot.Drive.Pilot is { } pl ? $"throttle {lastInput.Throttle:F2} brake {lastInput.Brake:F2} handbrake {lastInput.Handbrake} cap {(pl.D.Cap > 1e6f ? "inf" : pl.D.Cap.ToString("F1"))} junction {(pl.JunctionCap > 1e6f ? "inf" : pl.JunctionCap.ToString("F1"))} seen \"{pl.Seen}\" near {pl.D.Near}/{pl.Route.Line.Points.Count} profile {pl.Profile[pl.D.Near]:F1} next {ProfileAhead(pl):F1} max {(pl.MaxSpeed > 1e6f ? "inf" : pl.MaxSpeed.ToString("F1"))} recovering {pl.D.Recovering} reversing {pl.D.Reversing:F1} finished {pl.Finished}" : "none")}");
            string why = guest?.Why ?? "";
            // a full stop at its stop line, the limit lifted in the same step (nobody else there): a wait for its turn
            if (guest is { TurnStops: > 0 } && turnStops == 0 && along > -25f && along < 1.5f) { turnStops = guest.TurnStops; why = "turn"; v = 0f; }
            if (v < 0.5f && along > -25f && along < 1.5f && why.Length > 0)
            {
                standFor += 0.1;
                if (!stood) { stood = true; standAlong = along; whyAtStand = why; GD.Print($"{Log} stands {(-along):F1} m before its line for \"{why}\" at {t:F1} s"); }
            }
            if (!released && standFor >= 4.0)
            {
                released = true;
                PutPlayer(site.Junction + side * 40f, site.Line);
                GD.Print($"{Log} the player steps away at {t:F1} s");
            }
            if (guest is { RedRuns: > 0 }) ranRed = true;
            if (along > 6f && !crossed) { crossed = true; crossSpeed = v; GD.Print($"{Log} past its line at {t:F1} s, {v * 3.6f:F0} km/h"); }
        }
        var gst = bot.Drive.Guest ?? lastGuest;
        GD.Print($"{Log} guest: {(gst is null ? "never made" : "made")}, on graph at some point {onGraph}, waits red {gst?.RedWaits} yield {gst?.YieldWaits} turn {gst?.TurnWaits} gap {gst?.GapWaits}, full stops {gst?.TurnStops} (the last {gst?.StoppedAt:F1} m short), red runs {gst?.RedRuns}, turns on red {gst?.RedTurns}; why now \"{gst?.Why}\"");
        string want = kind switch { "red" => "red", "yield" => "yield", _ => "turn" };
        Expect(onGraph, "the bot drove on the traffic's lane graph");
        Expect(stood && (whyAtStand == want || kind == "allway" && whyAtStand.Length > 0),
            stood ? $"it stood {(-standAlong):F1} m before its line for \"{whyAtStand}\" ({standFor:F1} s; wanted \"{want}\")" : $"it stood before its line for \"{want}\"");
        Expect(!stood || standAlong <= 1.0f, $"it stood short of its line ({standAlong:F1} m past it)");
        if (kind == "red") Expect(!ranRed, "it never crossed its line on red");
        Expect(crossed, crossed ? $"then went through the junction ({crossSpeed * 3.6f:F0} km/h at 6 m past its line)" : $"it went through the junction within 150 s (\"{brain.Status}\")");
        Expect(!brain.Failed, $"it never gave up its drive ({brain.Status})");
    }

    private void PutPlayer(Vector3 at, Vector3 lookAt)
    {
        if (_me() is not { } me) return;
        if (me.Terrain?.TryGetSurface(at, out float g) == true) at.Y = g + 0.1f;
        var look = MathX.Flat(lookAt - at);
        float yaw = look.LengthSquared() > 0.01f ? Mathf.Atan2(-look.X, -look.Z) : 0f;
        me.LeaveInterior(at, yaw);
        me.Velocity = Vector3.Zero;
    }

    /// <summary>Stands still (on foot, the handbrake in a car) until the check sends it.</summary>
    private sealed class HoldBrain : IBotBrain
    {
        public double Think(Bot bot, double now) { bot.Intent.Wish = Vector3.Zero; return 0.2; }
        public string Status => "holding";
    }

    /// <summary>Drives to the goal (<see cref="BotDriving.Towards"/>), and stops there.</summary>
    private sealed class ToBrain(Vector3 goal) : IBotBrain
    {
        public bool Done, Failed;
        private string _status = "driving";
        public string Status => _status;

        public double Think(Bot bot, double now)
        {
            if (Done) return 0.5;
            var p = BotDriving.Towards(bot, goal, now);
            if (p is BotDriving.Progress.Arrived or BotDriving.Progress.Failed)
            {
                Failed = p == BotDriving.Progress.Failed;
                _status = $"{p}: {bot.Drive.Why}";
                GD.Print($"[botjunction] the drive ends: {_status}");
                if (BotDriving.GetOut(bot)) Done = true;
            }
            return 0.15;
        }
    }

    private void Expect(bool ok, string what)
    {
        GD.Print($"{Log} {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        double waited = 0;
        while (!condition())
        {
            if (waited >= seconds) return false;
            await Seconds(0.2);
            waited += 0.2;
        }
        return true;
    }

    private async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    /// <summary>The slowest the pilot's profile asks for over its next 15 points (the trace: a 0 there holds the car still).</summary>
    private static float ProfileAhead(AutoPilot pilot)
    {
        float least = float.MaxValue;
        for (int i = pilot.D.Near; i < Math.Min(pilot.Profile.Length, pilot.D.Near + 15); i++) least = Math.Min(least, pilot.Profile[i]);
        return least;
    }
}
