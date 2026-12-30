using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World.Ropeways;

/// <summary>
/// <c>--liftnet A|B</c> with <c>--connect</c> (driven by <c>tools/liftnetcheck.sh</c>, #915, #3383): two players on one chair,
/// each seen by the other from its station to the top. On the fun course's chairlift (<see cref="FunCourse.ChairX"/>), or at
/// the real one <c>--at</c> stands at.
/// <list type="bullet">
/// <item>B stands before the gates and interacts: it goes through as they open, to the loading line, by itself.</item>
/// <item>A steps onto the loading line before the same chair and touches nothing.</item>
/// <item>Each watches the other's copy: the same chair, another seat, where that seat is by the shared clock (within
/// 0.5 m), drawn sitting, set down past the top.</item>
/// <item>On the way B, an admin (<c>--admin-password liftnet</c>), stops the lift and then closes it: on both peers it slows to a
/// stand with both riders still on it, reads closed, and all the same takes them to the top.</item>
/// </list>
/// With <c>--drag</c> the same on the T-bar, one on each side of the bar.
/// With <c>--carpet</c> the ski area's magic carpet instead (LiftNetProbe.Carpet.cs).
/// <c>--liftnet SOLO</c>, offline and windowed: one ride (<c>--drag</c>: on the T-bar) with a picture at each stage in
/// <c>test_output/liftboard_*.png</c>, then a closed lift that must pick nobody up.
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

    /// <summary>
    /// The lifts' clock as this frame began, as the frame began that the players were last placed in, and the longest this peer stood
    /// still between two frames since <see cref="_stood"/> was last set to 0, s. A player is placed by the clock once a frame and the clock
    /// runs on: on a machine that stands still for six seconds the copy is 25 m behind where the clock says it should be by now.
    /// </summary>
    private double _frameAt, _placedFrom, _stood;
    /// <summary>
    /// The clock may have run on this much since that frame began, s, for a sample to count: under 0.5 m of a chair's way; and for one of
    /// the height over the seat, which is held to 5 cm: a chair climbs about a quarter of its way.
    /// </summary>
    private const double Fresh = 0.1, FreshSeat = 0.03;
    private TaskCompletionSource? _placed;

    public override void _EnterTree()
    {
        ProcessPriority = int.MaxValue;   // after the players' own
        GetTree().ProcessFrame += FrameBegins;
    }

    public override void _ExitTree() => GetTree().ProcessFrame -= FrameBegins;

    private void FrameBegins()
    {
        double now = RopewayService.Sim;
        if (_frameAt > 0) _stood = System.Math.Max(_stood, now - _frameAt);
        _frameAt = now;
    }

    public override void _Process(double delta)
    {
        _placedFrom = _frameAt;
        var placed = _placed;
        _placed = null;
        placed?.SetResult();
    }

    /// <summary>
    /// Goes on once this frame's players are placed. The other waits go on before that, with the players where the last frame put them,
    /// and all the time between the two frames gone by.
    /// </summary>
    private Task Placed() => (_placed ??= new TaskCompletionSource()).Task;

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (_role == "SOLO") { await RunSolo(); await Finish(0); return; }
        if (!await Joined(150)) { await Finish(0); return; }
        if (OnBelt) { await RunCarpetPair(); await Finish(2.0); return; }
        if (!await PlaceOnCourse()) { await Finish(0); return; }
        await RunPair();
        await Finish(2.0);
    }

    /// <summary>
    /// On a fixture course with no <c>--at</c> (#1609: the check needs no real tiles): A beside the fun course's
    /// chairlift, B before its gates, once the ground there has loaded. Placed by course metres
    /// (<see cref="World.Fun.FunWorld.At"/>), so the same in the flat and the earth frame.
    /// </summary>
    private async Task<bool> PlaceOnCourse()
    {
        if (Core.SpawnPoint.ParseLv95("--at") != null || CoursePlace.Active == null) return true;
        // (the line goes north: its right is the course's x)
        var at = SkiLift is { } ski ? OnSkiArea(ski) : World.Fun.FunWorld.At((Drag ? FunCourse.LiftX : FunCourse.ChairX) + 4, (Drag ? FunCourse.SlopeY0 - 15 : FunCourse.ChairY0) + (_role == "A" ? -6 : 1), 0);
        Vector3 spot = default;
        float ground = 0;
        bool loaded = await Until(() => Me is { Origin: { } o, Terrain: { } t } && t.TryGetHeight(spot = o.ToWorld(at), out ground), 60);
        Expect(loaded, "the ground at the course's lift loaded");
        if (!loaded) return false;
        Me!.DebugLaunch(spot with { Y = ground + 0.5f }, Vector3.Zero);
        bool standing = await Until(() => Me is { } me && me.IsOnFloor(), 20);
        Expect(standing, $"{_role} stands by the course's lift ({Nearest()})");
        return standing;
    }

    /// <summary>With <c>--skilift "name"</c>, SOLO rides that one of the ski area (<see cref="FixtureLifts"/>).</summary>
    private static FixtureLifts.Kind? SkiLift { get; } = Core.CmdArgs.Value("--skilift") is { } name ? FixtureLifts.Main.First(k => k.Name == name) : null;

    /// <summary>To the right of its bottom end; in front of the wall of one in a closed building.</summary>
    private static Core.GlobalPos OnSkiArea(FixtureLifts.Kind kind)
    {
        double x = FixtureLifts.X(System.Array.IndexOf(FixtureLifts.Main, kind)) + (kind.Walled ? FixtureLifts.WalledWidth / 2 + 1.5 : 4), y = FixtureLifts.FootY + 1;
        var (e, n) = CoursePlace.Active!.Lv95(x, y);
        return Core.GlobalPos.FromLv95(e, n, FixtureLifts.Ground(x, y));
    }

    /// <summary>SOLO's player, whichever camera looks.</summary>
    private FootPlayer? _mine;

    protected override FootPlayer? Me => _mine ?? base.Me;

    private static bool Drag => Core.CmdArgs.Has("--drag");

    /// <summary>The lift at hand, once its line is loaded.</summary>
    private async Task<RopewayLine?> Lift()
    {
        RopewayLine? line = null;
        await Until(() => Me is { } me && (line = RopewayService.Instance?.Nearest(me.GlobalPosition, SkiLift == null ? 15 : 25)) != null, 90);
        Expect(line != null && LiftBoarding.Loads(line), $"a lift one is picked up by ({Nearest()})");
        return line;
    }

    /// <summary>A place at the bottom station: up the line and to its right, on the ground.</summary>
    private Vector3 At(RopewayLine line, float along, float across)
    {
        var (e, n, alt, de, dn) = line.At(0);
        var at = Me!.Origin!.ToWorld(e + de * along + dn * across, n + dn * along - de * across, alt);
        return at with { Y = Me.Terrain!.TryGetHeight(at, out float g) ? g + 0.1f : at.Y };
    }

    private async Task RunPair()
    {
        if (await Lift() is not { } line) return;
        string other = _role == "A" ? "B" : "A";
        if (_role == "B" && !await LogIn("liftnet")) return;
        Say("ready");
        if (!await Heard(other, "ready", 150)) { Expect(false, $"{other} was never ready"); return; }
        var at = LiftLoading.Of(line);
        double Now() => RopewayService.TimeOf(line);
        // B says which chair: the second one the gates open for from now (bars follow each other closely: the third)
        int chair;
        if (_role == "B")
        {
            int count = RopewayMotion.Count(line), places = LiftBoarding.Places(line);
            chair = (LiftBoarding.Served(line, at, Now()).Carrier - (Drag ? 3 : 2) + count) % count;
            // one with room for both: the lift's own people fill every other bar
            for (int i = 0; i < 4 && places - System.Numerics.BitOperations.PopCount(RopewayService.CrowdOn(line, chair)) < 2; i++) chair = (chair - 1 + count) % count;
            Say($"chair {chair}.");
        }
        else
        {
            string? said = await HeardStarting("B", "chair ", 30);
            Expect(said != null, "A heard which chair");
            if (said == null) return;
            chair = int.Parse(said.Split(' ', '.')[1], System.Globalization.CultureInfo.InvariantCulture);
        }
        _stood = 0;
        // what the lift's own people leave on it: asked now, before it is there (afterwards it is of its next trip)
        int free = LiftBoarding.Places(line) - System.Numerics.BitOperations.PopCount(RopewayService.CrowdOn(line, chair));
        int before = (chair + 1) % RopewayMotion.Count(line);
        if (_role == "B")
        {
            // while the gates are shut before it
            bool shut = await Until(() => LiftBoarding.Served(line, at, Now()).Carrier == before && LiftBoarding.Gates(line, at, Now(), true) <= 0, 30);
            Expect(shut && Me!.TryLift() && Me.LiftQueuing, "B asked at the station and goes by itself");
            Expect(Me!.LiftLine == 0, "B is on nothing before its chair comes");
        }
        else
        {
            await Until(() => LiftBoarding.Served(line, at, Now()) is var (c, wait) && c == chair && wait < 3.5, 40);
            Me!.DebugLaunch(At(line, at.Load, LiftBoarding.Across(line, 0)), Vector3.Zero);
        }
        bool aboard = await Until(() => Me!.LiftLine == line.Id, 15);
        Expect(aboard, _role == "A" ? "A was picked up with no key" : "B was picked up");
        if (!aboard) return;
        GD.Print($"{Log} on chair {Me!.LiftCarrier}, seat {Me.LiftSeat}, asked for chair {chair}");
        // the chairs count down past the station: one that missed its chair, or found it full, is on the next lower one with a place left, as
        // it should be. The lift's own people may fill that one too
        int later = (chair - Me.LiftCarrier + RopewayMotion.Count(line)) % RopewayMotion.Count(line);
        Expect(Me.LiftCarrier == chair, later <= 4 ? $"missed chair {chair} and took {Me.LiftCarrier}, {later} later; the lift's own people left {free} places on {chair}, "
                + (free < 2 ? "too few for both" : $"enough for both; this peer stood still for up to {_stood:F1} s, so run it again if that is long")
            : $"on the chair it waited for ({Me.LiftCarrier}, asked for {chair})");
        float health = Me.Health;
        if (!await Watch(line, at)) return;
        bool down = await Until(() => Me.Lift == null && !Me.LiftLeaving && Me.IsOnFloor(), 40);
        Expect(down && Me.Carrier == null && !Me.Ragdolled && Me.Health >= health, "set down at the top, on its feet and unhurt");
        Say("down");
        Expect(await Heard(other, "down", 40), $"{other} was set down too");
    }

    /// <summary>The other rider's copy, from its boarding to the top; false when they are not on one chair, so that there is nothing to watch.</summary>
    private async Task<bool> Watch(RopewayLine line, LiftLoading at)
    {
        Expect(await Until(() => Other()?.LiftLine == line.Id, 5), "the other's copy rides the lift");
        // on its seat: settled there within a second or two
        await Seconds(2);
        if (Other() is { LiftLine: not 0 } copy && copy.LiftCarrier != Me!.LiftCarrier)
        {
            // nothing of what follows can hold, and none of it is the seats' fault
            Expect(false, $"both on one {(Drag ? "bar" : "chair")}: they ride {Me.LiftCarrier} and {copy.LiftCarrier}, one of them missed its own");
            return false;
        }
        await Seated(line, at, 10);
        await StopAndClose(line);
        await Seated(line, at, int.MaxValue);
        // off at the top: on its own again, past the unloading line, near the ground
        Expect(await Until(() => Other() is { LiftLine: 0 }, 40), "the copy got off");
        await Seconds(6);
        if (Other() is not { } there || there.Origin is not { } origin) { Expect(false, "the copy is there at the top"); return true; }
        var (e, n, _, _, _) = line.At(line.Length);
        var top = origin.ToWorld(e, n, 0);
        float away = new Vector2(there.Position.X - top.X, there.Position.Z - top.Z).Length();
        float over = there.Terrain != null && there.Terrain.TryGetHeight(there.Position, out float g) ? there.Position.Y - g : 0;
        Expect(away < 15 && Mathf.Abs(over) < 1, $"the copy stands past the top ({away:F1} m from its end, {over:F2} m over the ground)");
        return true;
    }

    /// <summary>The other player's copy here.</summary>
    private static FootPlayer? Other() => FootPlayer.InTree.FirstOrDefault(p => IsInstanceValid(p) && !p.IsMultiplayerAuthority() && !p.Npc);

    /// <summary>B stops the lift, then closes it; both see it stand still with both riders on it, and closed.</summary>
    private async Task StopAndClose(RopewayLine line)
    {
        string other = _role == "A" ? "B" : "A";
        Say("watched");
        if (!await Heard(other, "watched", 30)) { Expect(false, $"{other} never watched"); return; }
        if (_role == "B") { Chat!.Send("/lift stop"); Say("stop ordered"); }
        else Expect(await Heard("B", "stop ordered", 30), "B stopped the lift");
        Expect(await Until(() => RopewayService.RateOf(line) <= 0, 15), $"the lift stopped on {_role}'s screen (rate {RopewayService.RateOf(line):F2})");
        if (Other() is not { } copy) { Expect(false, "the other's copy is there on the stopped lift"); return; }
        await Placed();
        _stood = 0;
        Vector3 me = Me!.GlobalPosition, them = copy.Position;
        await Seconds(1.5);
        await Placed();
        bool over = RopewayService.RateOf(line) > 0;
        double moved = Me.GlobalPosition.DistanceTo(me), theirs = copy.Position.DistanceTo(them);
        Expect(!over && moved < 0.05 && theirs < 0.05 && Me.LiftLine == line.Id && copy.LiftLine == line.Id,
            over ? $"the stop was over before this peer could look: it stood still for up to {_stood:F1} s, run it again"
                : $"both hang still on the stopped lift ({moved:F3} m, the copy {theirs:F3} m)");
        Say("stood still");
        if (!await Heard(other, "stood still", 20)) Expect(false, $"{other} never said it stood still");
        if (_role == "B") Chat!.Send("/lift close");
        // the stop lasts as long as any (LiftDesk.StopFor), closed or not
        Expect(await Until(() => !RopewayService.IsOpen(line) && RopewayService.RateOf(line) >= 1, LiftDesk.StopFor + LiftDesk.Ahead + LiftRun.Ramp + 10), "the lift reads closed, and runs on with its riders");
    }

    /// <summary>The other's copy on its seat, every half second, <paramref name="most"/> times or until the bar goes up before the top.</summary>
    private async Task Seated(RopewayLine line, LiftLoading at, int most)
    {
        int samples = 0, placed = 0, seated = 0, stale = 0, heights = 0;
        double worst = 0;
        float offSeat = 0;
        bool sameChair = true, otherSeat = true;
        await Placed();
        while (samples < most && Me!.LiftLine != 0 && Other() is { } copy && copy.LiftExpected() is { Aboard: true } want
            && RopewayMotion.Loop(line, Me.LiftCarrier, RopewayService.TimeOf(line)) < at.Unload - 10)
        {
            double ranOn = RopewayService.Sim - _placedFrom;
            if (ranOn > Fresh)
            {
                stale++;
                await Seconds(0.5);
                await Placed();
                continue;
            }
            samples++;
            double d = copy.Position.DistanceTo(want.At);
            if (line.Kind == RopewayKind.Chair && ranOn <= FreshSeat)
            {
                heights++;
                offSeat = Mathf.Max(offSeat, Mathf.Abs(OffSeat(copy, line)));
            }
            worst = System.Math.Max(worst, d);
            if (d < 0.5) placed++;
            if (copy.LiftSeated) seated++;
            sameChair &= copy.LiftCarrier == Me.LiftCarrier;
            otherSeat &= copy.LiftSeat != Me.LiftSeat;
            await Seconds(0.5);
            await Placed();
        }
        GD.Print($"{Log} {samples} samples aboard, {placed} in place, {seated} seated, worst {worst:F2} m; {stale} left out, the clock had run on");
        Expect(stale <= samples, $"this peer ran smoothly enough to tell ({stale} samples left out of {samples + stale})");
        Expect(samples >= 10, $"the other's copy was seen riding ({samples} samples)");
        Expect(placed == samples, $"the copy is on its seat every time (worst {worst:F2} m)");
        Expect(seated == samples, Drag ? "the copy is drawn on its bar" : "the copy is drawn sitting");
        if (line.Kind == RopewayKind.Chair) Expect(heights * 2 >= samples && offSeat < 0.05f, $"the copy sits on the chair that is drawn (worst {offSeat:F3} m over or under it, {heights} samples)");
        Expect(sameChair && otherSeat, $"both on one {(Drag ? "bar" : "chair")}, each on a place of its own");
    }

    /// <summary>How far a rider is from the chair as the layer draws it, up and down, m: not by the rider's own reckoning.</summary>
    private static float OffSeat(FootPlayer rider, RopewayLine line)
    {
        var (e, n, alt, _, _, _) = RopewayMotion.Place(line, rider.LiftCarrier, RopewayService.TimeOf(line));
        return rider.GlobalPosition.Y - (rider.Origin!.ToWorld(e, n, alt).Y - line.Hang - 0.5f);
    }

    // ---- alone, for the pictures ----

    /// <summary>A closed building over the bottom end: asked for through its wall, given up inside, back out where one stood.</summary>
    private async Task<bool> GiveUpInside(FootPlayer player)
    {
        // its walls come with its leaf
        bool asked = await Until(() => player.LiftInReach() != null, 60);
        var from = player.GlobalPosition;
        Expect(asked && !player.UnderRoof(from), "a lift in a closed building is asked for from outside its wall");
        if (!asked || !player.TryLift()) { Expect(false, "asked for it"); return false; }
        bool inside = await Until(() => player.LiftQueuing && player.UnderRoof(player.GlobalPosition), 20);
        Expect(inside, "taken in through the wall");
        await Seconds(1);
        player.TryLift();
        await Until(() => player.Carrier == null && player.IsOnFloor(), 10);
        float back = player.GlobalPosition.DistanceTo(from);
        Expect(player.Carrier == null && !player.UnderRoof(player.GlobalPosition) && back < 1.5f, $"given up inside, back outside where it asked ({back:F2} m)");
        await Seconds(0.5);
        return inside;
    }

    private async Task Picture(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (DisplayServer.GetName() == "headless") return;
        string path = $"test_output/liftboard_{(Drag ? "drag_" : OnBelt ? "belt_" : "")}{name}.png";
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"{Log} picture {path}");
    }

    private async Task RunSolo()
    {
        // an offline tool run starts in the free camera, high up
        double pressed = -3;
        bool there = await Until(() =>
        {
            Airports.Traffic.AirTrafficCheck.OnFoot(Me, Core.GameClock.Now, ref pressed);
            return Me is { Placed: true };
        }, 200);
        if (!there) { Expect(false, "a player on foot"); return; }
        var player = _mine = Me!;
        if (OnBelt) { await RunCarpetSolo(); return; }
        if (!await PlaceOnCourse() || await Lift() is not { } line) return;
        // skis are put on standing on the ground
        if (Core.CmdArgs.Has("--skis"))
        {
            bool on = await Until(() => player.SetRide(RideKind.Skis), 20);
            Expect(on && player.Ride == RideKind.Skis, "on skis");
            if (!on) return;
        }
        if (line.Closed(false) && !await GiveUpInside(player)) return;
        var at = LiftLoading.Of(line);
        var eye = new Camera3D { Fov = 50, Far = 2000 };
        GetParent().AddChild(eye);
        // beside the station, then beside the rider
        void Look(float side, float ahead, float up, bool rider)
        {
            var (e, n, _, de, dn) = line.At(0);
            var fwd = new Vector3(de, 0, -dn);
            var right = new Vector3(dn, 0, de);
            var on = rider ? player.GlobalPosition + Vector3.Up * 0.9f : At(line, 1.5f, 1.2f) + Vector3.Up * 0.8f;
            eye.LookAtFromPosition(on + right * side + fwd * ahead + Vector3.Up * up, on);
            eye.MakeCurrent();
        }
        double Now() => RopewayService.TimeOf(line);
        double T(double q) => line.Profile.TimeAt(q);
        Look(5.5f, 7, 3, false);
        await Until(() => LiftBoarding.Gates(line, at, Now(), true) <= 0, 20);
        await Seconds(0.2);
        await Picture("1_shut");
        Expect(player.TryLift(), "asked at the station");
        await Until(() => LiftBoarding.Gates(line, at, Now(), true) >= 1, 20);
        await Seconds(1.2);
        await Picture("2_open");
        bool aboard = await Until(() => player.LiftLine != 0, 60);
        Expect(aboard, "picked up");
        if (!aboard) return;
        await Picture("3_taken");
        await Seconds(1);
        Look(4, 2.5f, 1, true);
        await Picture("4_seated");
        double Aboard() => T(RopewayMotion.Loop(line, player.LiftCarrier, Now()));
        if (!Drag)
        {
            await Until(() => { Look(3, 2, 0.8f, true); return LiftBoarding.Bar(line, at, player.LiftCarrier, Now()) > 0.4f; }, 30);
            await Picture("5_bar_coming");
            await Until(() => { Look(1.6f, 2.2f, 0.5f, true); return LiftBoarding.Bar(line, at, player.LiftCarrier, Now()) >= 1; }, 30);
            await Seconds(0.3);
            float off = OffSeat(player, line);
            Expect(Mathf.Abs(off) < 0.03f, $"sits on the chair that is drawn ({off:F3} m over it)");
        }
        else await Seconds(2);
        Look(1.6f, 2.2f, 0.5f, true);
        await Picture("6_riding_front");
        Look(3.2f, 0.3f, 0.1f, true);
        await Picture("7_riding_side");
        Look(0.6f, -2.5f, 1.2f, true);
        await Picture("8_riding_behind");
        await Until(() => { Look(5, 4, 1.5f, true); return T(at.Unload) - Aboard() < 1; }, 300);
        await Picture("9_top");
        Expect(await Until(() => { Look(5, 4, 1.5f, true); return player.LiftLeaving; }, 20), "stood up at the unloading line");
        await Seconds(0.7);
        Look(2.5f, 3, 0.8f, true);
        await Picture("10_leaving");
        Expect(await Until(() => player.Carrier == null, 20), "let go at the end of the way off");
        await Seconds(1);
        Expect(player.IsOnFloor() && !player.Ragdolled, "on its feet at the top");
        if (line.Closed(true))
        {
            var (e, n, _, de, dn) = line.At(line.Length);
            Vector3 end = player.Origin!.ToWorld(e, n, 0), up = new(de, 0, -dn), right = new(dn, 0, de);
            // in its corners past the wheel, where the station's own roof does not reach
            Expect(player.UnderRoof(end + up * 18 + right * 12) && player.UnderRoof(end + up * 18 - right * 12), "the building stands over the top end");
            Expect(!player.UnderRoof(player.GlobalPosition),
                $"let go outside the closed building at the top ({new Vector2(player.GlobalPosition.X - end.X, player.GlobalPosition.Z - end.Z).Length():F1} m from its end)");
            // from beyond the rider, back at the building
            var away = ((player.GlobalPosition - end) with { Y = 0 }).Normalized();
            var on = player.GlobalPosition + Vector3.Up * 0.9f;
            eye.LookAtFromPosition(on + away * 9 + away.Cross(Vector3.Up) * 4 + Vector3.Up * 3, on);
            await Seconds(0.3);
            await Picture("11_outside");
            return;
        }
        if (Core.CmdArgs.Has("--skis")) Expect(player.Ride == RideKind.Skis, "still on skis at the top");

        // closed: the gates stay shut, and nobody is picked up from the loading line
        RopewayService.Instance!.Do(line, LiftOrder.Close);
        await Seconds(1.5);
        player.DebugLaunch(At(line, at.Load, LiftBoarding.Across(line, 0)), Vector3.Zero);
        bool taken = await Until(() => player.LiftLine != 0, 3 * line.Profile.Interval);
        Expect(!taken && !player.TryLift(), "a closed lift picks nobody up");
        Look(5.5f, 7, 3, false);
        await Picture("11_closed");
    }
}
