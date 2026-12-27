using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.World.Coasters;

/// <summary>
/// The coaster ridden by a test (#2585), on <c>--chunks fixture:fun</c>:
/// <list type="bullet">
/// <item><c>--coastercheck</c>, alone: up the ramp on foot, aboard as E does it, held in while the bars are shut, carried through
/// the elements, out again on the platform. With a window it saves the views to <c>test_output/coaster_*.png</c>.</item>
/// <item><c>--coasternet A|B</c> (<c>tools/coasternetcheck.sh</c>): two on the platform take seats in the same moment. Each must end
/// in a seat of its own, and see the other in theirs all the way round and out on the platform after.</item>
/// </list>
/// </summary>
public partial class CoasterProbe : Core.ChatProbe
{
    public static string? Role => RoleArg("--coasternet");
    public static bool Requested => Core.CmdArgs.Has("--coastercheck") || Role != null;

    public CoasterProbe(ItemController items) : base(items, "coaster", "CO", "coaster_") { }
    public CoasterProbe() : this(null!) { }

    private static CoasterRide? Ride => CoasterRide.Instance;

    public override async void _Ready()
    {
        _role = Role ?? "";
        if (_role.Length > 0) { if (!await Joined(150)) { await Finish(0); return; } }
        else
        {
            // alone the world starts in the fly camera: walk
            for (int i = 0; i < 40 && Me == null; i++)
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
                await Until(() => Me != null, 4);
            }
            if (!await Until(() => Me != null && Me.IsOnFloor(), 60)) { Fail("no player on the ground"); return; }
        }
        if (!await Until(() => Ride != null, 30)) { Fail("no coaster in this world"); return; }
        if (_role.Length > 0) await RunNet(); else await RunAlone();
        await Finish(_role.Length > 0 ? 3 : 0);
    }

    private async Task<bool> Stand(Vector3 at)
    {
        await Until(() => Me is { Terrain: { } t } && t.TryGetHeight(at, out _), 60);
        Me!.DebugLaunch(at + Vector3.Up * 0.3f, Vector3.Zero);
        return await UntilHeld(() => Me is { } me && me.IsOnFloor(), 0.3, 15);
    }

    // ---- alone ---------------------------------------------------------------------------------------

    private static bool Draws => DisplayServer.GetName() != "headless";

    private async Task Look(string name)
    {
        if (!Draws) return;
        for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GD.Print($"{Log} shot {Shot(name)}");
    }

    /// <summary>The view from <paramref name="from"/> to <paramref name="to"/>, in the layout's metres.</summary>
    private async Task LookFrom(string name, Vector3 from, Vector3 to, float fov = 60)
    {
        if (!Draws) return;
        var before = GetViewport().GetCamera3D();
        var camera = new Camera3D { Fov = fov, Far = 4000 };
        AddChild(camera);
        camera.LookAtFromPosition(Ride!.GlobalTransform * from, Ride.GlobalTransform * to, Vector3.Up);
        camera.Current = true;
        await Look(name);
        if (before != null && IsInstanceValid(before)) before.Current = true;
        camera.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Seconds after the departure at which the train's middle passes <paramref name="s"/>.</summary>
    private static double TimeAt(double s)
    {
        var run = Ride!.Timetable.Run;
        for (double t = 0; t < run.Duration; t += 0.02)
            if (Ride.Track.Wrap(run.At(t).S - s) < 2) return t;
        return 0;
    }

    /// <summary>Sets the clock on so that <paramref name="train"/> is <paramref name="phase"/> s into its lap (its stop first).</summary>
    private static void SetPhase(int train, double phase)
    {
        var table = Ride!.Timetable;
        double on = (phase - table.Phase(train, CoasterRide.Now)) % table.Cycle;
        CoasterRide.Shift += on < 0 ? on + table.Cycle : on;
    }

    private async Task RunAlone()
    {
        var ride = Ride!;
        SetPhase(0, ride.Timetable.Dwell + 20);
        Expect(await Stand(ride.RampFoot), "stands at the foot of the ramp");
        await Look("0_ramp");
        var me = Me!;
        Vector3 Way(Vector3 to) => ((to - me.GlobalPosition) with { Y = 0 }).Normalized();
        bool Near(Vector3 to) => ((to - me.GlobalPosition) with { Y = 0 }).Length() < 0.5f;
        var landing = ride.Landing;
        Expect(await WalkUntil(me, Way(landing), () => Near(landing), 15, 0.1), "walks up the ramp to the landing");
        var spot = ride.PlatformSpot(0.6f);
        Expect(await WalkUntil(me, Way(spot), () => Near(spot), 10, 0.1), "walks onto the platform");
        Expect(me.CoasterInReach() == ride, $"on the platform at {ride.GlobalTransform.AffineInverse() * me.GlobalPosition}");
        Expect(me.CoasterInteraction()?.Text.Contains("next train in") == true, $"the prompt while no train stands there: {me.CoasterInteraction()?.Text}");
        Expect(me.TryCoaster() && me.CoasterSeat == 0, "no seat without a train");

        SetPhase(0, 3);
        await Until(() => ride.Boarding() == 0, 5);
        if (Draws) await Seconds(0.5);   // the hint bar catches up
        await Look("1_platform");
        Expect(me.CoasterInteraction()?.Text.StartsWith("Ride") == true, $"the prompt beside the train: {me.CoasterInteraction()?.Text}");
        Expect(me.TryCoaster() && me.Coaster == ride, "takes a seat");
        await Seconds(0.3);
        if (me.CoasterSeat == 0) return;
        Expect(me.CoasterSeated || !ride.Drawn, "drawn in the seat");
        await Look("2_seat");

        int seat = me.CoasterSeat;
        SetPhase(0, ride.Timetable.Dwell - 2);
        await Seconds(0.3);
        me.TryCoaster();
        Expect(me.CoasterSeat == seat, "the bars shut: no getting out");
        me.DebugThirdPerson(false);
        foreach (var (name, s) in new (string, double)[] { ("launch", 45), ("top", BlueFire.TopAt - 8), ("drop", BlueFire.TopAt + 22), ("loop", BlueFire.LoopAt), ("block", 455), ("corkscrew", BlueFire.CorkscrewAt), ("corkscrew2", BlueFire.SecondCorkscrewAt), ("roll", BlueFire.RollAt) })
        {
            SetPhase(0, ride.Timetable.Dwell + TimeAt(s));
            await Seconds(0.15);
            var expected = me.CoasterExpected();
            float off = expected is { } e ? me.GlobalPosition.DistanceTo(e) : 99;
            // the body is stepped in physics frames: at 28 m/s one is half a metre
            Expect(me.CoasterSeat == seat && off < 1.2f && !me.Ragdolled, $"in its seat at the {name} ({off:F2} m off, {ride.Velocity(seat).Length() * 3.6f:F0} km/h, {ride.Felt(seat)})");
            if (!Draws) continue;
            // held there while the pictures are taken
            double held = CoasterRide.Now;
            void Hold() => CoasterRide.Shift += held - CoasterRide.Now;
            GetTree().ProcessFrame += Hold;
            await Look($"3_{name}_first");
            me.DebugThirdPerson(true);
            await Look($"3_{name}_third");
            me.DebugThirdPerson(false);
            GetTree().ProcessFrame -= Hold;
        }
        SetPhase(0, ride.Timetable.Dwell + TimeAt(BlueFire.LoopAt));
        await LookFrom("4_whole", new Vector3(60, 45, 190), new Vector3(-110, 12, 60), 55);
        SetPhase(0, ride.Timetable.Dwell + TimeAt(BlueFire.LoopAt));
        var loop = ride.Track.At(BlueFire.LoopAt);
        await LookFrom("4_loop", loop.At with { Y = 9 } + loop.Right * 38 + loop.Forward * 20, loop.At with { Y = 17 }, 60);

        SetPhase(0, 2.2);
        await Until(() => ride.Boarding() == 0, 5);
        await Seconds(0.2);
        Expect(me.TryCoaster() && me.CoasterSeat == 0, "gets out in the station");
        Expect(await UntilHeld(() => me.IsOnFloor() && ride.OnPlatform(me.GlobalPosition), 0.5, 5), $"stands on the platform after at {ride.GlobalTransform.AffineInverse() * me.GlobalPosition}");
        Expect(!me.CoasterSeated, "no figure left in the seat");
        await Look("5_out");
        // a respawn out of the seat leaves it
        Expect(me.TryCoaster() && me.CoasterSeat != 0, "takes a seat again");
        me.Respawn(ride.RampFoot + Vector3.Up * 0.3f);
        await Seconds(0.3);
        Expect(me.CoasterSeat == 0 && me.GlobalPosition.DistanceTo(ride.RampFoot) < 3, "a respawn takes the body out of the seat");
        CoasterRide.Shift = 0;
    }

    // ---- two clients ---------------------------------------------------------------------------------

    private FootPlayer? Other => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => !p.IsMultiplayerAuthority() && !p.Npc);

    private async Task RunNet()
    {
        var ride = Ride!;
        string other = _role == "A" ? "B" : "A";
        // side by side at one seat, so both are nearest to it
        Expect(await Stand(ride.PlatformSpot(_role == "A" ? -0.25f : 0.25f)), $"stands on the platform ({ride.OnPlatform(Me!.GlobalPosition)})");
        Say("ready");
        if (!await Heard(other, "ready", 120)) { Expect(false, $"{other} was never ready"); return; }
        var me = Me!;
        // a stop with time left to settle who sits where
        bool Open() => ride.Boarding() is var t and >= 0 && ride.Timetable.Phase(t, CoasterRide.Now) < 8;
        Expect(await Until(Open, 200), "a train came in");
        Expect(me.TryCoaster() && me.CoasterSeat != 0, $"{_role} takes a seat ({me.CoasterSeat})");
        if (me.CoasterSeat == 0) return;
        int train = CoasterRide.TrainOf(me.CoasterSeat);
        await Until(() => ride.Boarding() < 0, 60);
        await Seconds(2);
        GD.Print($"{Log} seat {me.CoasterSeat}, the other's {Other?.CoasterSeat}");
        Expect(Other is { } o && o.CoasterSeat != 0 && o.CoasterSeat != me.CoasterSeat && CoasterRide.TrainOf(o.CoasterSeat) == train, "each in a seat of its own in the same train");
        // boarded at normal speed (a hitch at x3 is a missed train), the lap at the faster one
        if (_role == "A" && !await SpeedUp("coaster")) return;
        int samples = 0, there = 0, seated = 0, fast = 0, hitches = 0;
        float worst = 0;
        // the body was placed during this frame or the one before, the clock runs on: a hitch between the two is not a rider out of place
        double thisFrame = CoasterRide.Now, lastFrame = thisFrame;
        void Frame() => (lastFrame, thisFrame) = (thisFrame, CoasterRide.Now);
        GetTree().ProcessFrame += Frame;
        while (ride.Boarding() != train)
        {
            await Seconds(0.1);
            if (ride.Boarding() == train || Other is not { } b) continue;
            // too long a frame says nothing about the place
            if (CoasterRide.Now - lastFrame > 0.4) { hitches++; continue; }
            samples++;
            if (b.CoasterExpected() is not { } want) continue;
            float off = b.GlobalPosition.DistanceTo(want);
            off = Mathf.Max(0, off - ride.Velocity(b.CoasterSeat).Length() * (float)(CoasterRide.Now - lastFrame));
            worst = Mathf.Max(worst, off);
            if (off < 1.5f) there++;
            if (b.CoasterSeated) seated++;
            if (ride.Velocity(b.CoasterSeat).Length() > 15) fast++;
        }
        GetTree().ProcessFrame -= Frame;
        Expect(samples > 60 && there == samples && seated == samples, $"{other} in its seat all the way: {samples} samples, {there} in place, {seated} drawn seated, worst {worst:F2} m, {hitches} hitches left out");
        Expect(fast > 10, $"{other} seen at speed in {fast} samples");
        Say("round");
        await Heard(other, "round", 30);
        Expect(me.TryCoaster() && me.CoasterSeat == 0, $"{_role} gets out");
        Expect(await Until(() => Other is { } b && b.CoasterSeat == 0 && !b.CoasterSeated && ride.OnPlatform(b.GlobalPosition), 15), $"{other} seen standing on the platform after");
        Say("out");
        await Heard(other, "out", 20);
    }
}
