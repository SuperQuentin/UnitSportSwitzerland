using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World.Ropeways;

/// <summary>
/// <c>--liftrun C|W|L</c> with <c>--connect</c> (driven by <c>tools/liftruncheck.sh</c>, #3383): one player runs a lift
/// and the others see it, on the fun course's chairlift.
/// <list type="bullet">
/// <item>C stands in the control cabin, opens its panel as E does, and closes the lift once W is on its way up.</item>
/// <item>W, aboard, is still taken to the top; then the lift stands still, nobody may board, and it says who closed it.</item>
/// <item>L joins only when the lift stands: it must see the same, with every chair where the others have it.</item>
/// <item>C opens it again, and both see the chairs move.</item>
/// <item>P, alone, offline and in a window (<c>tools/liftrunshots.sh</c>): pictures of the gates, a board and the control
/// panel into <c>test_output/liftrun_shots</c>.</item>
/// </list>
/// </summary>
public partial class LiftRunProbe : Core.ChatProbe
{
    public static string? Role => RoleArg("--liftrun");

    public LiftRunProbe(ItemController items) : base(items, "liftrun", "LR") { }
    public LiftRunProbe() : this(null!) { }

    private RopewayLine? _line;

    public override async void _Ready()
    {
        _role = Role ?? "C";
        if (_role == "P") { await PictureRound(); return; }
        bool here = await Joined(150);
        if (!here || !await Place()) { await Finish(0); return; }
        switch (_role)
        {
            case "W": await Ride(); break;
            case "L": await Late(); break;
            default: await Run(); break;
        }
        await Finish(1.0);
    }

    private double _pressed;

    /// <summary>
    /// The fun course's chairlift, or with <c>--liftnames "Gondola;Cable car"</c> those of the Ski area
    /// (<see cref="FixtureLifts"/>), one after the other in one run.
    /// </summary>
    private async Task PictureRound()
    {
        bool here = await Until(OnFoot, 150);
        Expect(here, "a player on the ground");
        if (here)
            foreach (string? name in Core.CmdArgs.Value("--liftnames")?.Split(';') ?? new string?[] { null })
                if (await Place(name)) await Pictures(name == null ? "" : name.ToLowerInvariant().Replace(' ', '_') + "_");
        await Finish(here ? 1.0 : 0);
    }

    /// <summary>An offline tool run starts in the free camera: on foot as the key does it, until there is a body that stands.</summary>
    private bool OnFoot()
    {
        Airports.Traffic.AirTrafficCheck.OnFoot(Me, Core.GameClock.Now, ref _pressed);
        return Me is { } me && me.IsOnFloor();
    }

    /// <summary>At the course's chairlift, once its ground and its line are loaded; C then goes into the control cabin.</summary>
    private async Task<bool> Place(string? name = null)
    {
        int kind = name == null ? -1 : Array.FindIndex(FixtureLifts.Main, k => k.Name == name);
        if (name != null && kind < 0) { Fail($"no lift '{name}' in the Ski area"); return false; }
        var at = kind >= 0 ? Fun.FunWorld.At(FixtureLifts.X(kind), FixtureLifts.FootY - 8, 0)
            : Fun.FunWorld.At(FunCourse.ChairX + (_role == "L" ? 5 : 0), FunCourse.ChairY0 - (_role == "L" ? 4 : 0), 0);
        Vector3 spot = default;
        float ground = 0;
        bool loaded = await Until(() => Me is { Origin: { } o, Terrain: { } t } && t.TryGetHeight(spot = o.ToWorld(at), out ground), 60);
        Expect(loaded, $"the ground at the course's {name ?? "chairlift"} loaded");
        if (!loaded) return false;
        Me!.DebugLaunch(spot with { Y = ground + 0.5f }, Vector3.Zero);
        bool found = await Until(() => (_line = RopewayService.Instance?.Nearest(Me!.GlobalPosition, 40)) != null && (name == null || _line.Name == name), 60);
        Expect(found, $"the {name ?? "chairlift"}'s line loaded");
        if (!found) return false;
        if (_role is "C" or "P")
        {
            var plan = LiftStationPlan.Of(_line!, false);
            var frame = plan.Frame(Me.Origin!, Me.Terrain);
            // the cabin's middle: its desk may be solid
            var (right, up) = plan.Booth.Area.Centre;
            Me.DebugLaunch(frame.World(new LiftSpot(right, up, plan.BoothFloor(frame.Terrain(Me.Terrain!)) + 0.4f, 0, 1)).Origin, Vector3.Zero);
        }
        bool standing = await Until(() => Me is { } me && me.IsOnFloor(), 20);
        Expect(standing, $"{_role} stands at the station");
        return standing;
    }

    private bool Stopped => RopewayService.RateOf(_line!) <= 0 && !RopewayService.IsOpen(_line!);

    /// <summary>Where every chair stands, in one number two peers can compare: the first one's metres round.</summary>
    private string Where() => RopewayMotion.Loop(_line!, 0, RopewayService.TimeOf(_line!)).ToString("F2", CultureInfo.InvariantCulture);

    /// <summary>Closed by hand, standing still for 3 s, with no way to board it and nobody on it.</summary>
    private async Task SeesItStand()
    {
        string where = Where();
        await Seconds(3);
        Expect(Where() == where, $"the chairs stand still ({where}, 3 s later {Where()})");
        Expect(RopewayService.WhyClosed(_line!) == LiftWhy.Hand, $"it says it was closed by hand ({RopewayService.WhyClosed(_line!)})");
        Expect(!Me!.TryLift(), "nobody boards a closed lift");
        int riders = GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().Count(p => p.LiftLine == _line!.Id);
        Expect(riders == 0, $"nobody is left on it ({riders})");
        Say($"stands {where}");
    }

    private async Task Run()
    {
        if (!await Heard("W", "aboard", 200)) { Fail("W never got aboard"); return; }
        Expect(LiftControls.InteractionFor(Me!) != null, "the prompt offers the controls in the cabin");
        Expect(Me!.TryInteract(), "E in the control cabin is the cabin's");
        var panel = LiftPanel.Of(RopewayService.Instance!);
        Expect(panel.IsOpen, "the panel opened");
        panel.Press(LiftOrder.Close);
        Expect(await Until(() => !RopewayService.IsOpen(_line!), 10), "the server closed the lift");
        Expect(RopewayService.RateOf(_line!) > 0, "it still runs with a rider aboard");
        panel.Close();
        // the ride and the emptying are only waited for: faster, with --checkspeed
        if (!await SpeedUp("lift")) return;
        double most = _line!.Profile.Period + 60;
        if (!await Until(() => Stopped, most)) { Fail("the closed lift never stopped"); return; }
        if (!await SpeedBack()) return;
        GD.Print($"{Log} stopped at {Where()}");
        string mine = $"stands {Where()}";
        foreach (string other in new[] { "W", "L" })
        {
            string? said = await HeardStarting(other, "stands", 260);
            Expect(said == null || said.EndsWith(mine[7..], StringComparison.Ordinal), $"{other} has every chair where C has it ({said} against {mine})");
            Expect(said != null, $"{other} saw the lift stand");
        }
        Expect(Me!.TryInteract(), "E again at the controls");
        panel.Press(LiftOrder.Open);
        Expect(await Until(() => RopewayService.IsOpen(_line!) && RopewayService.RateOf(_line!) >= 1, 15), "it is open and at full speed again");
        panel.Close();
        Say("opened");
        await Seconds(4);
    }

    private async Task Pictures(string prefix)
    {
        string dir = ProjectSettings.GlobalizePath("res://test_output/liftrun_shots");
        System.IO.Directory.CreateDirectory(dir);
        // kept: with its camera off no player is found by the camera
        var me = Me!;
        var own = GetViewport().GetCamera3D();
        var plan = LiftStationPlan.Of(_line!, false);
        var frame = plan.Frame(me.Origin!, me.Terrain);
        var ground = frame.Terrain(me.Terrain!);
        var walks = plan.Walks(ground);
        var camera = new Camera3D { Fov = 60, Near = 0.1f, Far = 5000 };
        AddChild(camera);
        // gates and boards are looked for once a second, and gates swing
        await Seconds(3);
        if (plan.PassGates.Count > 0)
        {
            var gate = plan.PassGates[plan.PassGates.Count / 2];
            await Look("gates", gate, gate.Moved(-gate.FaceRight * 5 + gate.FaceUp * 2, -gate.FaceUp * 5 - gate.FaceRight * 2), 1.9f, 0.9f);
        }
        for (int i = 0; i < plan.Boards.Count; i++)
        {
            var board = plan.Boards[i];
            await Look($"board{i}", board, board.Moved(board.FaceRight * 6 + board.FaceUp * 2, board.FaceUp * 6 - board.FaceRight * 2), 1.7f, 2.2f);
        }
        if (plan.Queue is { } queue)
        {
            var middle = queue.Back(queue.Length / 2);
            // (their skins are built on a worker, their still poses one a frame)
            await Seconds(3);
            await Look("queue", middle, queue.Back(queue.Length / 2 + 2, queue.Width / 2 + 7), 2.4f, 0.9f);
            await Look("queue_close", queue.Back(queue.RowGap), queue.Back(-3, 1.2f), 1.7f, 1.0f);
            // a player's eye 3 m behind the last one, and from where all are still figures
            var people = GetTree().Root.FindChildren(nameof(LiftPeople), "", true, false).OfType<LiftPeople>().FirstOrDefault();
            GD.Print($"{Log} people {people?.People}, with bones {people?.Skinned}, step {people?.StepMs:F2} ms");
            GD.Print($"{Log} {people?.Status()}");
            Expect(RopewayService.CrowdOf(_line).Riders == 0 || people?.People > 0, "people are drawn at the station");
            float last = people?.LastIn(plan) ?? 0;
            GD.Print($"{Log} the last waits {last:F1} m behind the front of {queue.Length:F1}");
            await Look("queue_eye", queue.Back(Math.Max(last - 3, 0)), queue.Back(last + 3, 0.4f), 1.65f, 1.4f);
            await Look("queue_50m", middle, queue.Back(queue.Length / 2 + 40, 30), 2.2f, 0.9f);
            GD.Print($"{Log} from 50 m: people {people?.People}, with bones {people?.Skinned}");
            if (LiftBoarding.Loads(_line!)) await Riders(people);
            if (_line!.Cabin && RopewayService.CrowdOf(_line).Riders > 0) await Cabins(people);
            if (people != null) await Cost(people, queue);
            if (CmdArgs.Has("--liftfilm")) await Film(queue);
        }
        {
            var by = plan.Booth.Door;
            await Look("attendant", by, by.Moved(-by.FaceRight * 4 + by.FaceUp * 3, -by.FaceUp * 4 - by.FaceRight * 3), 1.7f, 1.0f);
        }
        own?.MakeCurrent();
        camera.QueueFree();
        Expect(me.TryInteract(), "E in the control cabin is the cabin's");
        var panel = LiftPanel.Of(RopewayService.Instance!);
        Expect(panel.IsOpen, "the panel opened");
        await Seconds(1);
        await Save("panel_open");
        panel.Press(LiftOrder.Close);
        await Seconds(2);
        await Save("panel_closing");
        panel.Close();

        // what the people cost where most of them are seen: their node's step, and the drawing with and without them by turns
        async Task Cost(LiftPeople people, LiftQueue queue)
        {
            var stand = queue.Back(queue.RowGap);
            float floor = plan.Height(walks, stand, ground);
            var by = queue.Back(-3, 4);
            camera.GlobalPosition = frame * (by with { Y = Math.Max(floor, plan.Height(walks, by, ground)) + 2.2f }).Local();
            camera.LookAt(frame * (queue.Back(queue.Length / 2) with { Y = floor + 0.9f }).Local(), Vector3.Up);
            camera.MakeCurrent();
            await Seconds(6);
            var view = GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(view, true);
            var own = new List<double>();
            var wall = new List<double>();
            var sum = new double[2, 3];
            for (int turn = 0; turn < 8; turn++)
            {
                int without = turn % 2;
                people.Visible = without == 0;
                people.ProcessMode = without == 0 ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
                await Seconds(1);
                for (int f = 0; f < 200; f++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    sum[without, 0] += RenderingServer.ViewportGetMeasuredRenderTimeCpu(view);
                    sum[without, 1] += RenderingServer.ViewportGetMeasuredRenderTimeGpu(view);
                    sum[without, 2]++;
                    if (without == 0) { own.Add(people.OwnMs); wall.Add(people.StepMs); }
                }
            }
            people.Visible = true;
            people.ProcessMode = ProcessModeEnum.Inherit;
            await Seconds(0.5);
            GD.Print($"{Log} {people.Status()}");
            own.Sort();
            wall.Sort();
            double Drawn(int k) => sum[0, k] / sum[0, 2] - sum[1, k] / sum[1, 2];
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log} cost of {people.People} people, {people.Skinned} with bones: own {own.Average():F2} ms a frame, 95 % {own[own.Count * 95 / 100]:F2}, worst {own[^1]:F2} (wall {wall.Average():F2}, {wall[wall.Count * 95 / 100]:F2}, {wall[^1]:F2}); drawing them +{Drawn(0):F2} ms of the CPU, +{Drawn(1):F2} ms of the GPU"));
        }

        // the crowd at the gates and the loading line, on the way, and off at the top
        async Task Riders(LiftPeople? people)
        {
            var line = _line!;
            var crowd = RopewayService.CrowdOf(line);
            var at = LiftLoading.Of(line);
            var riders = new List<LiftRider>();
            // a carrier with somebody is just about to take them
            await Until(() => { long next = crowd.Trip(RopewayService.TimeOf(line) + 1.8) ; return next > crowd.Trip(RopewayService.TimeOf(line) + 1.6) && crowd.RidersOf(next, RopewayService.HoursOf(line)) > 0; }, 60);
            await Look("riders_load", new LiftSpot(0, at.Load, 0, 0, 1), new LiftSpot(3.5f, at.Load + 6, 0, 0, -1), 1.9f, 1.0f);
            foreach (var (name, since, side, ahead) in new[] { ("riders_near", 9.0, 3.2f, 3.5f), ("riders_way", 40.0, 3f, 4f), ("riders_behind", 40.0, -2f, -5f), ("riders_far", 60.0, 60f, 20f) })
            {
                if (!await Until(() => { crowd.Aboard(RopewayService.HoursOf(line), riders); return riders.Exists(r => Math.Abs(r.Since - since) < 4); }, 60)) { Fail($"nobody rides {since} s after the start"); continue; }
                var seen = riders.Find(r => Math.Abs(r.Since - since) < 4);
                // beside it as it goes, long enough for skins and still poses
                double until = Core.GameClock.Now + 2.5;
                while (Core.GameClock.Now < until)
                {
                    double time = RopewayService.TimeOf(line);
                    float s = RopewayMotion.Loop(line, seen.Carrier, time);
                    var (e, n, _, de, dn) = line.At(s);
                    var on = me.Origin!.ToWorld(e, n, line.Rail(s));
                    if (LiftBoarding.IsDrag(line)) on.Y = me.Terrain!.TryGetHeight(on, out float g) ? g + 1 : on.Y - 5;
                    else on.Y -= line.Hang;
                    camera.GlobalPosition = on + new Vector3(dn, 0, de) * side + new Vector3(de, 0, -dn) * ahead + Vector3.Up * 0.8f;
                    camera.LookAt(on + Vector3.Up * 0.2f, Vector3.Up);
                    camera.MakeCurrent();
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                await Save(name);
            }
            GD.Print($"{Log} beside a chair: people {people?.People}, with bones {people?.Skinned}, step {people?.StepMs:F2} ms");
            var end = LiftStationPlan.Of(line, true);
            var over = end.Frame(me.Origin!, me.Terrain);
            var below = over.Terrain(me.Terrain!);
            if (end.Exit is not { } exit) return;
            var look = exit.Start.Moved(exit.Start.FaceRight * 4, exit.Start.FaceUp * 4);
            var stood = look.Moved(exit.Start.FaceUp * 7 + exit.Start.FaceRight * 7, -exit.Start.FaceRight * 7 + exit.Start.FaceUp * 7);
            camera.GlobalPosition = over * (stood with { Y = below(stood.Right, stood.Up) + 2.2f }).Local();
            camera.LookAt(over * (look with { Y = below(look.Right, look.Up) + 1f }).Local(), Vector3.Up);
            await Seconds(12);
            await Save("riders_off");
            GD.Print($"{Log} at the top: people {people?.People}, with bones {people?.Skinned}");
        }

        // the crowd getting into a cabin, on its way and out at the top
        async Task Cabins(LiftPeople? people)
        {
            var line = _line!;
            var crowd = RopewayService.CrowdOf(line);
            var inside = new List<LiftInside>();
            var berth = plan.Loading[0].Stand;
            float away = -berth.FaceRight;
            bool Now(Predicate<LiftInside> which)
            {
                crowd.Inside(RopewayService.HoursOf(line), inside);
                return inside.Exists(which);
            }
            float Down(int carrier) => RopewayMotion.Loop(line, carrier, RopewayService.TimeOf(line));
            bool AtFoot(int carrier) => Down(carrier) is var q && (q < line.Length / 2 || q > line.Length * 1.5f);
            await Look("platform", berth, berth.Moved(away * 1.9f, 6f), 1.9f, 0.9f);
            // a cable car's two tracks with who gets in on either side, from up the line
            if (line.Shuttle && line.Only == null)
                foreach (int track in new[] { 0, 1 })
                {
                    if (await Until(() => Now(r => r.Carrier == track && r.Speed > 0 && AtFoot(r.Carrier)), 900))
                        await Look($"both_tracks_{track}", new LiftSpot(-line.Side / 2, 0, 0, 0, 1), new LiftSpot(-line.Side / 2, 11, 0, 0, -1), 4.5f, 0.8f);
                    else Fail($"nobody gets into cabin {track}");
                }
            if (await Until(() => Now(r => r.Speed > 0 && AtFoot(r.Carrier) && Math.Abs(r.X) > 0.5f), 400)) await Save("cabin_in");
            else Fail("nobody gets into a cabin");
            await Look("doorway", berth.Moved(-away * 1.2f, 0), berth.Moved(away * 2.2f, 0.4f), 1.7f, 0.9f);
            foreach (var (name, side, up) in new[] { ("cabin_ride", 2.6f, 1.6f), ("cabin_ride_end", 0.6f, 1.7f) })
            {
                if (!await Until(() => Now(r => Down(r.Carrier) > 90 && Down(r.Carrier) < line.Length - 150), 400)) { Fail("nobody rides a cabin"); break; }
                int carrier = inside.Find(r => Down(r.Carrier) > 90 && Down(r.Carrier) < line.Length - 150).Carrier;
                var shape = CabinShape.Of(line, carrier);
                double until = Core.GameClock.Now + 2.5;
                while (Core.GameClock.Now < until)
                {
                    var (e, n, alt, de, dn, _) = RopewayMotion.Place(line, carrier, RopewayService.TimeOf(line));
                    var on = me.Origin!.ToWorld(e, n, alt - line.Hang);
                    // from beside its door, and over it from before its end
                    camera.GlobalPosition = on + new Vector3(dn, 0, de) * shape.DoorSide * (shape.HalfWidth + side) + new Vector3(de, 0, -dn) * (side < 1 ? shape.HalfLength + 2 : 0.8f) + Vector3.Up * up;
                    camera.LookAt(on + Vector3.Up * 0.9f, Vector3.Up);
                    camera.MakeCurrent();
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                await Save(name);
            }
            var end = LiftStationPlan.Of(line, true);
            var over = end.Frame(me.Origin!, me.Terrain);
            var off = end.Unloading[0].Stand;
            var stood = off.Moved(-off.FaceRight * 1.9f, -5f);
            camera.GlobalPosition = over * (stood with { Y = end.Floor + 2f }).Local();
            camera.LookAt(over * (off.Moved(0, 1.5f) with { Y = end.Floor + 1f }).Local(), Vector3.Up);
            await Seconds(3);
            if (!await Until(() => Now(r => r.Speed > 0 && Down(r.Carrier) > line.Length - 12 && Down(r.Carrier) < line.Length + 12), 400)) Fail("nobody gets off at the top");
            await Seconds(2);
            await Save("cabin_off");
            GD.Print($"{Log} at the top: people {people?.People}, with bones {people?.Skinned}");
        }

        async Task Look(string name, LiftSpot at, LiftSpot stand, float eye, float mid)
        {
            // what is in a hall is seen from in it
            if (plan.Hall is { } hall && hall.Inside.Contains(at.Right, at.Up))
            {
                var room = hall.Inside.Grown(-0.6f);
                stand = stand with { Right = Math.Clamp(stand.Right, room.Right0, room.Right1), Up = Math.Clamp(stand.Up, room.Up0, room.Up1) };
            }
            float floor = plan.Height(walks, at, ground);
            camera.GlobalPosition = frame * (stand with { Y = Math.Max(floor, plan.Height(walks, stand, ground)) + eye }).Local();
            camera.LookAt(frame * (at with { Y = floor + mid }).Local(), Vector3.Up);
            camera.MakeCurrent();
            await Seconds(1.5);
            await Save(name);
        }

        // the queue moving up, from the side, 6 and 12 m from its middle. At 30 frames a second: a pose made every other frame shows there first
        async Task Film(LiftQueue queue)
        {
            var middle = queue.Back(queue.Length / 2);
            int before = Engine.MaxFps;
            Engine.MaxFps = 30;
            foreach (int far in (int[])[6, 12])
            {
                await Look($"film_{far}m", middle, queue.Back(queue.Length / 2, far), 1.7f, 0.9f);
                if (DisplayServer.GetName() == "headless") continue;
                if (!await Until(() => !ClipRecorder.Busy, 120)) { Fail("the last clip never got written"); break; }
                string name = $"{prefix}queue_{far}m";
                Expect(ClipRecorder.Film(GetTree(), name) is null, $"filming {name}");
                await Seconds(14);
                ClipRecorder.Cut();
            }
            await Until(() => !ClipRecorder.Busy, 120);
            Engine.MaxFps = before;
        }

        async Task Save(string name)
        {
            if (DisplayServer.GetName() == "headless") return;   // (nothing is drawn: the counts are what it is run for)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var saved = GetViewport().GetTexture().GetImage().SavePng($"{dir}/{prefix}{name}.png");
            Expect(saved == Error.Ok, $"picture {prefix}{name}");
        }
    }

    private async Task Ride()
    {
        bool boarded = await Until(() => Me is { } me && (me.LiftLine != 0 || me.TryLift()), 60);
        Expect(boarded, "W boarded the lift");
        if (!boarded || !await Until(() => Me!.LiftExpected() is { Aboard: true }, 90)) { Fail("W never left the station"); return; }
        Say("aboard");
        Expect(await Until(() => !RopewayService.IsOpen(_line!), 60), "W sees it closed");
        float top = _line!.Alt[^1] - _line.Alt[0];
        float from = Me!.GlobalPosition.Y;
        Expect(await Until(() => Me!.LiftLine == 0, _line.Profile.RideTime + 90), "W was taken to the end of the ride");
        Expect(Me!.GlobalPosition.Y - from > top * 0.5f, $"W got off at the top ({Me.GlobalPosition.Y - from:F0} m up of {top:F0})");
        if (!await Until(() => Stopped, _line.Profile.Period + 60)) { Fail("W never saw it stop"); return; }
        await Seconds(1);
        await SeesItStand();
        await SeesItOpen();
    }

    private async Task Late()
    {
        Expect(await Until(() => Stopped, 15), "who joins late sees it closed and stopped");
        await SeesItStand();
        await SeesItOpen();
    }

    private async Task SeesItOpen()
    {
        if (!await Until(() => RopewayService.IsOpen(_line!), 260)) { Fail("it never opened again"); return; }
        string where = Where();
        await Seconds(LiftRun.Ramp + 2);
        Expect(Where() != where, "open again, the chairs move");
    }
}
