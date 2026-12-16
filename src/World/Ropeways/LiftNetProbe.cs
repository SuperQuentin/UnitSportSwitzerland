using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World.Ropeways;

/// <summary>
/// <c>--liftnet A|B</c> with <c>--connect</c> (driven by <c>tools/liftnetcheck.sh</c>, #915): a lift
/// rider is drawn on its chair on another peer.
/// <list type="bullet">
/// <item>A stands at a chairlift's bottom station (<c>--at</c>; on a fixture course with no <c>--at</c>, the fun
/// course's chairlift, <see cref="FunCourse.ChairX"/>: #1609), boards it and rides for a while.</item>
/// <item>B, beside the station, watches A's copy: it must carry A's lift and carrier, stand where that
/// carrier puts a rider by the shared clock (within 0.5 m, not the interpolated stream's lag), and be
/// drawn sitting.</item>
/// </list>
/// </summary>
public partial class LiftNetProbe : Core.ChatProbe
{
    public static string? Role => RoleArg("--liftnet");

    /// <summary>For a failure's line: where A stands and the nearest bottom station loaded round it.</summary>
    private string Nearest()
    {
        if (Me is not { Terrain.Origin: { } origin } me || RopewayService.Instance is not { } lifts) return "no player or no lifts";
        var (e, n) = origin.ToLv95(me.GlobalPosition);
        var near = lifts.Near(e, n);
        double Dist(RopewayLine l) { var (le, ln) = l.Point(0); return System.Math.Sqrt((le - e) * (le - e) + (ln - n) * (ln - n)); }
        var best = near.OrderBy(Dist).FirstOrDefault();
        string where = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"at {e:F0}/{n:F0}, on the floor {me.IsOnFloor()}, {near.Count} lines near");
        foreach (var l in near)
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[liftnet {_role}]   line {l.Id} {l.Kind} '{l.Name}': {Lv95(l.Point(0))} -> {Lv95(l.Point(^1))}"));
        return best == null ? where : string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{where}, nearest bottom station {Lv95(best.Point(0))} ({Dist(best):F1} m, reach {RopewayService.BoardReach})");
    }

    private static string Lv95((double, double) p)
    {
        var (e, n) = p;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{e:F0}/{n:F0}");
    }

    public LiftNetProbe(ItemController items) : base(items, "liftnet", "LN") { }
    public LiftNetProbe() : this(null!) { }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) { await Finish(0); return; }
        if (!await PlaceOnCourse()) { await Finish(0); return; }
        if (_role == "A") await RunA(); else await RunB();
        await Finish(2.0);
    }

    /// <summary>
    /// On a fixture course with no <c>--at</c> (#1609: the check needs no real tiles): A on the fun course's chairlift
    /// bottom station, B 6 m east of it, once the ground there has loaded. Placed by course metres
    /// (<see cref="World.Fun.FunWorld.At"/>), so the same in the flat and the earth frame.
    /// </summary>
    private async Task<bool> PlaceOnCourse()
    {
        if (Core.SpawnPoint.ParseLv95("--at") != null || CoursePlace.Active == null) return true;
        var at = World.Fun.FunWorld.At(FunCourse.ChairX + (_role == "A" ? 0 : 6), FunCourse.ChairY0 - (_role == "A" ? 0 : 2), 0);
        Vector3 spot = default;
        float ground = 0;
        bool loaded = await Until(() => Me is { Origin: { } o, Terrain: { } t } && t.TryGetHeight(spot = o.ToWorld(at), out ground), 60);
        Expect(loaded, "the ground at the course's chairlift loaded");
        if (!loaded) return false;
        Me!.DebugLaunch(spot with { Y = ground + 0.5f }, Vector3.Zero);
        bool standing = await Until(() => Me is { } me && me.IsOnFloor(), 20);
        Expect(standing, $"{_role} stands by the course's chairlift ({Nearest()})");
        return standing;
    }

    private async Task RunA()
    {
        bool boarded = await Until(() => Me is { } me && me.TryLift(), 90);
        Expect(boarded, $"A boarded the lift at its station ({Nearest()})");
        if (!boarded) return;
        GD.Print($"{Log} on {Me?.Lift?.Kind} {Me?.LiftLine}, carrier {Me?.LiftCarrier}, leaving in {Me?.LiftWait:F1} s");
        Say("boarded");
        await Seconds(1);
        bool aboard = await Until(() => Me?.LiftExpected() is { Aboard: true }, 120);
        Expect(aboard, "A is aboard its carrier");
        if (aboard) await CheckAboard();
        await Seconds(28);
        Say("done");
        // after B has judged the copy on its chair: a body let off there stays behind while the carrier goes on
        if (aboard && await Heard("B", "sampled", 90)) await CheckLeave();
    }

    /// <summary>
    /// A move the game makes (a teleport, a playtest reset) gets a rider out of a chair half way, where interact never does:
    /// the carrier must not take the body back.
    /// </summary>
    private async Task CheckLeave()
    {
        var me = Me!;
        if (me.Lift == null) { Expect(false, "A still on the lift to be taken off it"); return; }
        var at = me.GlobalPosition;
        me.LeaveLift();
        await Seconds(1.5);
        double moved = Core.MathX.FlatDistance(me.GlobalPosition, at);
        Expect(me.Lift == null && me.LiftLine == 0 && me.Carrier == null, "taken off the lift by a forced move");
        Expect(moved < 1.0, $"not taken back by the carrier ({moved:F1} m from where it left the chair)");
    }

    /// <summary>
    /// What a rider feels aboard (#2342 playtest): no walking sounds, no change of vehicle out of the cabin, and a body on its
    /// carrier every rendered frame, not only every physics tick (the carrier is drawn per frame from the clock; a body that moves
    /// per tick steps back and forth against it, the view shaking as the cabin goes by). A screen that draws faster than the game
    /// steps its physics is made by slowing the ticks down: the headless loop runs at about the tick rate.
    /// </summary>
    private async Task CheckAboard()
    {
        var me = Me!;
        var feel = me.GetChildren().OfType<PlayerFeel>().FirstOrDefault();
        Expect(feel != null, "the rider has its feel");
        Expect(!me.SetRide(RideKind.RoadBike) && me.Ride == RideKind.OnFoot && me.Lift != null, "no road bike out of a carrier");
        Expect(me.TryLift() && me.Lift != null, "interact lets nobody off a chair half way");
        int steps = feel?.Steps ?? 0, frames = 0, off = 0;
        double worst = 0;
        ulong last = Time.GetTicksUsec();
        int ticks = Engine.PhysicsTicksPerSecond;
        Engine.PhysicsTicksPerSecond = 15;
        for (int i = 0; i < 12 * 60 && frames < 200; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ulong now = Time.GetTicksUsec();
            if (me.LiftExpected() is not { Aboard: true } want) continue;
            // the clock has moved on since the last frame drew the rider: that much travel is not a lag
            double slack = 2 * me.Lift!.Speed * (now - last) / 1e6 + 0.01;
            last = now;
            frames++;
            double d = me.GlobalPosition.DistanceTo(want.At);
            worst = System.Math.Max(worst, d);
            if (d > slack) off++;
        }
        Engine.PhysicsTicksPerSecond = ticks;
        int played = (feel?.Steps ?? 0) - steps;
        GD.Print($"{Log} aboard: {frames} frames, {off} with the rider off its carrier (worst {worst:F2} m), {played} footsteps (floor {me.IsOnFloor()}, speed {me.GroundSpeed:F1}, viewing {me.IsViewing}, sliding {me.IsSliding})");
        Expect(frames >= 100, $"enough frames aboard to judge ({frames})");
        Expect(off == 0, $"the rider is on its carrier every frame ({off} of {frames} off, worst {worst:F2} m)");
        Expect(played == 0, $"no footsteps aboard ({played})");
    }

    private async Task RunB()
    {
        if (!await Heard("A", "boarded", 150)) { Expect(false, "A never boarded"); return; }
        int samples = 0, onChair = 0, seated = 0;
        double worst = 0;
        for (int i = 0; i < 60 && !_heard.Contains("A: done"); i++)
        {
            await Seconds(0.5);
            var a = GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => !p.IsMultiplayerAuthority() && p.LiftLine != 0);
            if (a?.LiftExpected() is not { } want || !want.Aboard) continue;
            samples++;
            double d = a.Position.DistanceTo(want.At);
            worst = System.Math.Max(worst, d);
            if (d < 0.5) onChair++;
            if (a.LiftSeated) seated++;
        }
        GD.Print($"{Log} {samples} samples aboard, {onChair} on the chair, {seated} seated, worst {worst:F2} m");
        Expect(samples >= 10, $"B saw A riding ({samples} samples)");
        Expect(onChair == samples, $"A's copy on its chair every time (worst {worst:F2} m)");
        Expect(seated == samples, "A's copy drawn sitting");
        Say("sampled");
    }
}
