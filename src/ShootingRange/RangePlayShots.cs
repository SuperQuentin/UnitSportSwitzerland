using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>
/// <c>--rangeplay A|B --rangeshots &lt;folder&gt; --rangerows &lt;id:lane,...&gt; --connect ... --view first</c> (#2407): the pictures of somebody shooting at real ranges, on real tiles, in Cartoon and PS1.
/// A takes each lane in turn: the prompt, the sight picture, the monitor after a series with a careful shooter's scatter. B, beside it, the shooter and the marked target as another player sees them.
/// </summary>
public partial class RangePlayShots : ChatProbe
{
    public static string? Role => RoleArg("--rangeplay");

    private static readonly string[] Looks = ["cartoon", "ps1"];
    private readonly string _folder = CmdArgs.Value("--rangeshots") ?? "test_output/rangeshots3";
    private RangeSession _session = null!;
    private RangeService _service = null!;

    public RangePlayShots(ItemController items) : base(items, "rangeplay", "RP") { }
    public RangePlayShots() : this(null!) { }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(400, () => RangeSession.Instance != null)) return;
        GD.Print($"{Log} in the game");
        (_session, _service) = (RangeSession.Instance!, RangeService.Instance!);
        try
        {
            if (_role == "S") await Sights(Me!);
            else if (_role == "P") await Programmes(Me!);
            else foreach (var part in (CmdArgs.Value("--rangerows") ?? "").Split(','))
                if (part.Split(':') is [var row, var lane]) await (_role == "A" ? Shooter(Me!, row, int.Parse(lane)) : Watcher(Me!, row, int.Parse(lane)));
        }
        catch (Exception e) { Expect(false, $"threw: {e}"); }
        await Finish(5);
    }

    /// <summary>The layout and pad of a lane once its target stands and the ground under the pad is there.</summary>
    private async Task<(RangeLayout Layout, Transform3D Pad)?> Built(FootPlayer me, string id, int lane)
    {
        ShootingRangeRecord? row = null;
        await Until(() => (row = RangePlacement.Source(me.Global.Ecef, 500).FirstOrDefault(r => r.Id.Contains(id))) != null && RangePlacement.FaceOf(row.Id, lane) != null, 120);
        if (row == null) { Expect(false, $"{id} is near"); return null; }
        var l = _service.LayoutOf(row);
        return (l, _session.PadOf(l, l.Lanes[lane - 1]));
    }

    private async Task Stand(FootPlayer me, Vector3 at, Vector3 look)
    {
        me.GlobalPosition = at;
        me.Velocity = Vector3.Zero;
        await Seconds(0.5);   // the floor it stood on before the move still counts for a step
        await Until(() => me.IsOnFloor(), 4);
        var to = look - me.EyePosition;
        me.LookYaw = Mathf.Atan2(-to.X, -to.Z);
        me.LookPitch = Mathf.Asin(to.Y / to.Length());
        await Seconds(1.5);
    }

    private async Task Pictures(string name)
    {
        foreach (string look in Looks)
        {
            StyleCommand.Run("/style " + look);
            await Seconds(3);
            string path = System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), _folder, $"{name}_{look}.png");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            Expect(GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok, $"picture {path}");
        }
    }

    private async Task Shooter(FootPlayer me, string id, int lane)
    {
        if (await Built(me, id, lane) is not { } r) return;
        string name = $"{r.Layout.Row.DistanceM}m";
        var pad = r.Pad;
        await Stand(me, pad.Origin + pad.Basis.Z * 1.2f + Vector3.Up * 0.3f, pad.Origin - pad.Basis.Z * 1.2f);
        Expect(await Until(() => _session.Offered is { } o && o.Lane == lane && o.Row.Contains(id), 5), $"{name}: lane {lane} offered ({_session.Offered})");
        await Pictures(name + "_take");
        Expect(me.TryInteract() && await Until(() => _session.State?.Key.Lane == lane, 40), $"{name}: taken");
        if (_session.State == null) return;
        await Pictures(name + "_lane");
        _session.ForceAim = _session.ForceBreath = true;
        await Seconds(1);
        foreach (string look in Looks)
        {
            StyleCommand.Run("/style " + look);
            await Seconds(3);
            _session.Point(0, 0);
            await Seconds(0.1);
            string path = System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), _folder, $"{name}_sight_{look}.png");
            GetViewport().GetTexture().GetImage().SavePng(path);
        }
        _session.Next();
        await Until(() => _session.State is { Phase: RangePhase.Series }, 3);
        _session.Rested = true;
        var rng = new Random(lane);
        float step = (float)RangeAim.Ring(r.Layout.Face);
        for (int i = 0; i < RangeSeries.Shots; i++)
        {
            var before = _session.State;
            double a = rng.NextDouble() * Math.Tau, d = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * 1.1;
            _session.Point((float)(Math.Cos(a) * d) * step, (float)(Math.Sin(a) * d) * step);
            await Until(() => _session.Fire(), 5);
            Expect(await Until(() => !ReferenceEquals(_session.State, before), 5), $"{name}: shot {i + 1} met lane {_session.LastTrace.Target}");
        }
        await Pictures(name + "_sight_after");
        (_session.Rested, _session.ForceAim, _session.ForceBreath) = (false, false, false);
        Expect(_session.State is { Phase: RangePhase.Done }, $"{name}: {_session.MonitorText}");
        await Pictures(name + "_monitor");
        _session.ForceAim = true;   // B pictures the shooter aiming
        Say($"shot {lane}/{name}");
        Expect(await Heard("B", $"pictured {lane}/{name}", 400), $"{name}: B has its pictures");
        _session.ForceAim = false;
        me.TryInteract();
        await Until(() => _session.State == null, 3);
        await Seconds(1);
    }

    /// <summary>
    /// <c>--rangeplay S</c> on the fixture ranges (<c>tools/rangesights.sh</c>, #2498): the sights, Cartoon and PS1. The key list and the monitor on taking the lane; the monitor after five sighting shots
    /// with a known error (4 right, 3 low) where the group sits off centre; the same after clicking it out.
    /// </summary>
    private async Task Sights(FootPlayer me)
    {
        var row = RangePlacement.Source(me.Global.Ecef, 400).First(r => r.Id == RangeFixture.Row100);
        var l = _service.LayoutOf(row);
        var pad = _session.PadOf(l, l.Lanes[2]);
        await Until(() => RangePlacement.FaceOf(row.Id, 3) != null, 60);
        await Stand(me, pad.Origin + pad.Basis.Z * 0.6f + Vector3.Up * 0.3f, pad.Origin - pad.Basis.Z * 2f);
        Expect(await Until(() => _session.Offered?.Lane == 3, 5), "lane 3 offered");
        _session.Rested = true;
        Expect(me.TryInteract() && await Until(() => _session.State?.Key.Lane == 3, 20), "taken");
        if (_session.State == null) return;
        await Seconds(1);
        await Pictures("hints");
        var rng = new Random(3);
        float step = (float)RangeAim.Ring(l.Face);
        async Task Group(string name)
        {
            _session.ForceAim = true;
            for (int i = 0; i < 5; i++)
            {
                var before = _session.State;
                _session.Point((float)(rng.NextDouble() - 0.5) * step * 1.2f, (float)(rng.NextDouble() - 0.5) * step * 1.2f);
                await Until(() => _session.Fire(), 8);
                await Until(() => !ReferenceEquals(_session.State, before), 5);
            }
            _session.ForceAim = false;
            await Seconds(0.5);
            await Pictures(name);
        }
        _session.ForcedError = (4, -3);
        await Group("off_centre");
        Expect(_session.ClickSights(-4, 3), "clicked");
        await Group("centred");
        Input.ParseInputEvent(new InputEventJoypadMotion { Axis = JoyAxis.RightX, AxisValue = 0.9f });   // a pad's touch: the prompts name its buttons
        await Seconds(0.5);
        await Pictures("hints_pad");
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, Pressed = false });
        await Seconds(0.3);
        Say("done");
        _session.ForceAim = false;
        me.TryInteract();
    }

    private void Grab(string name, string look)
    {
        string path = System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), _folder, $"{name}_{look}.png");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        Expect(GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok, $"picture {path}");
    }

    /// <summary>The held lane's card as somebody standing before it sees it, its neighbours beside it.</summary>
    private async Task CardPictures(string name, float away)
    {
        if (_session.State is not { } s || RangePlacement.FaceOf(s.Key.Row, s.Key.Lane) is not { } face) return;
        var was = GetViewport().GetCamera3D();
        var at = face.Centre + face.Frame.Basis.Z * away + face.Frame.Basis.X * away * 0.35f + Vector3.Up * 0.1f;
        var eye = new Camera3D { Fov = 50, Far = 4000 };
        AddChild(eye);
        eye.LookAtFromPosition(at, face.Centre, Vector3.Up);
        eye.MakeCurrent();
        await Pictures(name);
        was.MakeCurrent();
        eye.QueueFree();
        await Seconds(0.5);
    }

    /// <summary>The shots a string takes, round the middle with a shooter's scatter.</summary>
    private async Task Volley(Random rng, int shots, float spread)
    {
        _session.ForceAim = true;
        for (int i = 0; i < shots; i++)
        {
            var before = _session.State;
            double a = rng.NextDouble() * Math.Tau, d = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * spread;
            bool shot = false;
            await Until(() =>
            {
                _session.Point((float)(Math.Cos(a) * d), (float)(Math.Sin(a) * d));
                return shot || (shot = _session.Fire());
            }, 5);
            await Until(() => !ReferenceEquals(_session.State, before), 5);
        }
    }

    /// <summary>A command and the running clock of the next string, in one look, then its shots.</summary>
    private async Task Called(string name, string look, Random rng, int shots, float spread)
    {
        StyleCommand.Run("/style " + look);
        _session.ForceAim = false;
        await Seconds(3);
        _session.Next();
        await Until(() => _session.State is { Phase: RangePhase.Command }, 5);
        await Seconds(0.6);
        Grab(name + "_command", look);
        if (_session.State!.Run!.Programme.Pistol)
        {
            await Until(() => _session.State is { Phase: RangePhase.Attention }, 8);
            await Seconds(0.5);
            Grab(name + "_attention", look);
        }
        await Until(() => _session.State is { Phase: RangePhase.Fire }, 12);
        await Seconds(0.5);
        Grab(name + "_fire", look);
        await Volley(rng, 1, spread);
        await Until(() => _session.State!.Run!.Elapsed > 10.4, 15);
        _session.Point(0, 0);
        await Seconds(0.1);
        Grab(name + "_clock", look);
        await Until(() => _session.State!.Run!.Now.Seconds - _session.State.Run.Elapsed < 3.6, 40);
        Grab(name + "_last_seconds", look);
        await Volley(rng, shots - 1, spread);
        await Until(() => _session.State is { Phase: RangePhase.Ready or RangePhase.Done }, 8);
        _session.ForceAim = false;
    }

    /// <summary>
    /// The pistol held standing, not rested (#2499): the sight picture just before a shot, and a quarter second after it, the muzzle still up and the hold unsettled (<c>RangeAim.Standing</c>).
    /// One shot of the string; the gun's zero is held centred.
    /// </summary>
    private async Task Recovery(string look)
    {
        StyleCommand.Run("/style " + look);
        (_session.Rested, _session.ForcedError, _session.ForceAim) = (false, (0, 0), true);
        await Seconds(3);
        _session.Point(0, 0);
        await Seconds(0.1);
        Grab("pistol_settled", look);
        var before = _session.State;
        Expect(await Until(() => _session.Fire(), 5), "a standing shot");
        await Seconds(0.25);
        Grab("pistol_recovering", look);
        await Until(() => !ReferenceEquals(_session.State, before), 5);
        await Seconds(2);
        (_session.Rested, _session.ForcedError) = (true, null);
    }

    /// <summary>
    /// <c>--rangeplay P</c> on the fixture ranges (<c>ROLE=P tools/rangesights.sh</c>, #2499): the programmes, Cartoon and PS1. The three cards on the lane and on the monitor, the sight picture, the commands
    /// and the clock of a rapid string, the result sheet.
    /// </summary>
    private async Task Programmes(FootPlayer me)
    {
        async Task Take(string id, int lane)
        {
            var row = RangePlacement.Source(me.Global.Ecef, 400).First(r => r.Id == id);
            var l = _service.LayoutOf(row);
            await Until(() => RangePlacement.FaceOf(id, lane) != null, 60);
            var pad = _session.PadOf(l, l.Lanes[lane - 1]);
            await Stand(me, pad.Origin + pad.Basis.Z * 0.6f + Vector3.Up * 0.3f, pad.Origin - pad.Basis.Z * 2f);
            Expect(await Until(() => _session.Offered is { } o && o == new LaneKey(id, lane), 8), $"lane {lane} of {id} offered");
            _session.Rested = true;
            Expect(me.TryInteract() && await Until(() => _session.State?.Key.Lane == lane, 20), "taken");
            await Seconds(1);
        }
        var rng = new Random(11);
        await Take(RangeFixture.Row300, 2);
        _session.ChooseProgramme();
        await Pictures("choose");
        _session.Next();
        Expect(await Until(() => _session.State is { Run: not null, Phase: RangePhase.Sighting }, 5), "the compulsory programme, sighting shots");
        await Volley(rng, 2, 0.12f);
        _session.ForceAim = false;
        await Pictures("a5_sighting");
        _session.Next();
        await Until(() => _session.State is { Phase: RangePhase.Fire }, 8);
        await Volley(rng, 5, 0.12f);
        _session.ForceAim = false;
        await CardPictures("a5_card", 3.2f);
        await Pictures("a5_monitor");
        _session.Next();
        await Until(() => _session.State is { Phase: RangePhase.Sighting }, 5);
        _session.ForceAim = true;
        _session.Point(0, 0);
        await Pictures("b4_sight");
        _session.Next();
        await Until(() => _session.State is { Phase: RangePhase.Fire }, 8);
        await Volley(rng, 5, 0.16f);
        _session.ForceAim = false;
        await CardPictures("b4_card", 3.2f);
        await Pictures("b4_monitor");
        _session.Next();   // straight to the first command of stage 3: shot out, then the second string in the other look
        await Until(() => _session.State is { Phase: RangePhase.Command }, 5);
        await Seconds(0.6);
        Grab("rifle_command", "ps1");
        await Until(() => _session.State is { Phase: RangePhase.Fire }, 8);
        await Volley(rng, 2, 0.16f);
        await Called("rifle", "cartoon", rng, 3, 0.16f);
        await Called("rifle", "ps1", rng, 5, 0.12f);
        Expect(_session.State is { Phase: RangePhase.Done }, "finished: " + _session.SheetText);
        await Pictures("result");
        me.TryInteract();
        await Until(() => _session.State == null, 3);
        await Seconds(1);

        await Take(RangeFixture.Row25, 2);
        _session.ChooseProgramme();
        _session.Next();
        await Until(() => _session.State is { Phase: RangePhase.Fire }, 8);
        _session.ForceAim = true;
        _session.Point(0, 0);
        await Pictures("rapid_sight");
        await Volley(rng, 3, 0.08f);
        await Recovery("cartoon");
        await Recovery("ps1");
        _session.ForceAim = false;
        await CardPictures("rapid_card", 2f);
        await Pictures("rapid_monitor");
        await Called("pistol", "cartoon", rng, 5, 0.06f);
        Say("done");
        me.TryInteract();
    }

    private async Task Watcher(FootPlayer me, string id, int lane)
    {
        if (await Built(me, id, lane) is not { } r) return;
        string name = $"{r.Layout.Row.DistanceM}m";
        var pad = r.Pad;
        await Stand(me, pad.Origin + pad.Basis.Z * 6f + Vector3.Up * 0.3f, pad.Origin);
        if (!await Heard("A", $"shot {lane}/{name}", 400)) { Expect(false, $"{name}: A never finished"); return; }
        await Stand(me, pad.Origin + pad.Basis.X * 2.6f + pad.Basis.Z * 2.2f + Vector3.Up * 0.3f, pad.Origin + pad.Basis.Z * 0.3f + Vector3.Up * 0.4f);
        await Pictures(name + "_other_shooter");
        if (RangePlacement.FaceOf(r.Layout.Row.Id, lane) is { } face)
        {
            await Stand(me, face.Centre + face.Frame.Basis.Z * 3f + face.Frame.Basis.X * 0.6f + Vector3.Up * 0.5f, face.Centre);
            await Pictures(name + "_other_target");
            Expect(_service.Lanes.TryGetValue(new LaneKey(r.Layout.Row.Id, lane), out var s) && _session.MarksShown(s.Key) == s.Marks.Count(m => m.OnCard), $"{name}: the marks are on the target");
        }
        Say($"pictured {lane}/{name}");
    }
}
