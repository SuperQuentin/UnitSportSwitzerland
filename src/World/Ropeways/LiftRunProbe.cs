using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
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
        if (!await Joined(150) || !await Place()) { await Finish(0); return; }
        switch (_role)
        {
            case "W": await Ride(); break;
            case "L": await Late(); break;
            default: await Run(); break;
        }
        await Finish(1.0);
    }

    /// <summary>At the course's chairlift, once its ground and its line are loaded; C then goes into the control cabin.</summary>
    private async Task<bool> Place()
    {
        var at = Fun.FunWorld.At(FunCourse.ChairX + (_role == "L" ? 5 : 0), FunCourse.ChairY0 - (_role == "L" ? 4 : 0), 0);
        Vector3 spot = default;
        float ground = 0;
        bool loaded = await Until(() => Me is { Origin: { } o, Terrain: { } t } && t.TryGetHeight(spot = o.ToWorld(at), out ground), 60);
        Expect(loaded, "the ground at the course's chairlift loaded");
        if (!loaded) return false;
        Me!.DebugLaunch(spot with { Y = ground + 0.5f }, Vector3.Zero);
        bool found = await Until(() => (_line = RopewayService.Instance?.Nearest(Me!.GlobalPosition, 40)) != null, 60);
        Expect(found, "the chairlift's line loaded");
        if (!found) return false;
        if (_role == "C")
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
