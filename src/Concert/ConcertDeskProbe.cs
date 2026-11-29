using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertdeskcheck</c> (#885), offline on the real tiles at Stade de Genève with a forced show
/// (<c>--chunks &lt;main&gt;/terrain_chunks --at 2498751,1114890 --concert 11</c>): the player is put at
/// the front-of-house console, E opens the light desk's screen (the key's own path), its buttons host
/// the set, hold the peak, fire the confetti and pull the master down, each checked on the service
/// and the rig; the MVR-xchange row pulls a rig from a loopback station (#960); Esc closes it.
/// Windowed, it saves <c>test_output/concert/desk_*.png</c>.
/// </summary>
public partial class ConcertDeskProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertdeskcheck");

    private readonly Func<FootPlayer?> _local;
    private int _failed;

    public ConcertDeskProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertDeskProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Check(bool ok, FormattableString what)
    {
        GD.Print($"[concertdesk] {(ok ? "ok" : "FAIL")}: {FormattableString.Invariant(what)}");
        if (!ok) _failed++;
    }

    private void Check(bool ok, string what) => Check(ok, (FormattableString)$"{what}");

    private async Task Press(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static Button? ButtonNamed(Node root, string text)
    {
        foreach (var n in root.FindChildren("*", "Button", true, false))
            if (n is Button b && b.Text == text) return b;
        return null;
    }

    private async Task Click(string text, double wait = 0.6)
    {
        var b = ConcertDeskUi.Instance is { } ui ? ButtonNamed(ui, text) : null;
        Check(b != null, $"the desk has a '{text}' button");
        b?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(wait);
    }

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1200 && (me == null || !me.IsOnFloor()); i++)
        {
            me = _local();
            if (me == null && i % 50 == 25) await Press(PlayerInput.ToggleMode);
            await Wait(0.1);
        }
        ConcertRig? rig = null;
        for (int i = 0; i < 600 && rig == null; i++)
        {
            rig = ConcertRig.Live.Values.FirstOrDefault();
            await Wait(0.1);
        }
        if (me == null || rig?.Plan is not { } plan) { Finish("no player or no concert"); return; }

        // beside the console, on the floor in front of the riser
        var desk = rig.ToGlobal(plan.Desk);
        me.GlobalPosition = desk + rig.GlobalBasis * new Vector3(0, 0.5f, 0) + (rig.ToGlobal(new Vector3(plan.Origin.X, 0, plan.Origin.Y)) - desk).Normalized() * -2.2f;
        me.Velocity = Vector3.Zero;
        await Wait(2.0);
        Check(ConcertDeskUi.At(me) == rig, $"at the console ({me.GlobalPosition.DistanceTo(desk):F1} m from it)");

        await Press(PlayerInput.InteractMount);
        await Wait(0.5);
        Check(ConcertDeskUi.Instance?.IsOpen == true, $"E opens the light desk");
        Shot("desk_open.png");

        await Click("Host this set");
        var svc = ConcertService.Instance;
        Check(svc?.SeedFor(0) == rig.Event.Seed, $"'Host this set' hosts set {rig.Event.Seed} ({svc?.SeedFor(0)})");
        // hosting builds the rig again: the screen follows the new one
        await Wait(1.0);
        rig = ConcertRig.Live.Values.First();
        Check(ConcertDeskUi.Instance?.IsOpen == true, $"the screen stays open on the set's new rig");
        await Click("Peak");
        Check(svc?.CuesOf(0) is { Held: (int)ShowSection.Peak } && rig.Desk.Section == ShowSection.Peak, $"'Peak' holds the peak ({rig.Desk.Section})");
        await Click("Confetti", 0.1);
        Check(rig.Patch.Fixtures.Where(f => f.Type.Kind == FixtureKind.Confetti).Any(f => rig.Patch.Get01(f, Attr.Fire) > 0.5f), $"'Confetti' fires the cannons");
        Shot("desk_peak.png");
        var slider = ConcertDeskUi.Instance!.FindChild("master", true, false) as HSlider;
        if (slider != null)
        {
            slider.Value = 0.4;
            slider.EmitSignal(Slider.SignalName.DragEnded, true);
            await Wait(0.6);
        }
        Check(MathF.Abs(rig.Desk.Master - 0.4f) < 0.01f, $"the master fader pulls the rig down ({rig.Desk.Master:F2})");
        await Xchange(svc);
        await Cameras();
        await Tabs();

        await Press("ui_cancel");
        await Wait(0.4);
        Check(ConcertDeskUi.Instance?.IsOpen == false, $"Esc closes it");
        await Anywhere(me);
        Finish(null);
    }

    /// <summary>
    /// The camera switcher (#2060): Cut puts a rig on air, Operate takes one (the desk closes), the card says who has it;
    /// the thumbnail asks the program viewport to render only while the tab is in front.
    /// </summary>
    private async Task Cameras()
    {
        var rig = ConcertRig.Live.Values.First();   // the Pull above built the set's rig again
        var ui = ConcertDeskUi.Instance!;
        ui.SelectTab("cameras");
        await Wait(0.6);
        Check(ConcertCameras.ProgramWanted > 0, $"the Cameras tab asks for the program render ({ConcertCameras.ProgramWanted})");
        var cut = ui.FindChild("cut_3", true, false) as Button;
        Check(cut != null, "the camera grid has a Cut button for camera 3");
        cut?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(2.5);
        Check(rig.Cameras.OnAir == 2, $"'Cut' on camera 3 puts it on air ({rig.Cameras.OnAir + 1})");
        Shot("desk_cameras_cut.png");
        ui.SelectTab("show");
        await Wait(0.3);
        Check(ConcertCameras.ProgramWanted == 0, $"leaving the Cameras tab stops the program render ({ConcertCameras.ProgramWanted})");
        ui.SelectTab("cameras");
        await Wait(0.4);
        (ui.FindChild("op_5", true, false) as Button)?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(2.0);
        Check(!ui.IsOpen, "'Operate' closes the desk for the viewfinder");
        Check(rig.Cameras.Rigs[4].Operator != 0, $"and takes camera 5 ({rig.Cameras.Rigs[4].Operator})");
        ConcertService.RunLocal("/concert camera leave");
        await Wait(0.8);
        Check(rig.Cameras.Rigs[4].Operator == 0, "'/concert camera leave' frees it");
        await Press(PlayerInput.InteractMount);
        await Wait(0.5);
        Check(ui.IsOpen, "E opens the desk again");
    }

    /// <summary>Every tab at the window sizes asked: the panel inside the window, an info bubble, a shot of each.</summary>
    private async Task Tabs()
    {
        var ui = ConcertDeskUi.Instance!;
        bool windowed = DisplayServer.GetName() != "headless";
        foreach (var size in windowed ? new[] { new Vector2I(1280, 720), new Vector2I(2560, 1440) } : new[] { new Vector2I(0, 0) })
        {
            if (windowed)
            {
                DisplayServer.WindowSetSize(size);
                await Wait(1.0);
            }
            foreach (var (id, _) in ConcertDeskUi.TabList)
            {
                ui.SelectTab(id);
                await Wait(0.7);
                var r = ui.PanelRect;
                var v = ui.ViewSize;
                Check(r.Position.X >= 0 && r.Position.Y >= 0 && r.End.X <= v.X + 0.5f && r.End.Y <= v.Y + 0.5f, $"{id} at {size.X}x{size.Y}: the panel fits the window ({r.Position} {r.Size} in {v}), scrolls: {ui.Scrolls}");
                if (id == "show")
                {
                    var marker = ButtonNamed(ui, "i");
                    marker?.EmitSignal(BaseButton.SignalName.MouseEntered);
                    await Wait(0.3);
                    Check(ui.BubbleText?.Contains("/concert") == true, $"an info marker's bubble names its command ({ui.BubbleText})");
                    Shot($"desk_{id}_{size.X}_bubble.png");
                    marker?.EmitSignal(BaseButton.SignalName.MouseExited);
                }
                Shot($"desk_{id}_{size.X}.png");
            }
        }
    }

    /// <summary>Open from anywhere (#2060): <c>/concert desk</c> far from the console opens it and walking away does not close it.</summary>
    private async Task Anywhere(FootPlayer me)
    {
        var rig = ConcertRig.Live.Values.First();
        var ui = ConcertDeskUi.Instance!;
        if (ui.IsOpen) { await Press("ui_cancel"); await Wait(0.4); }
        var desk = rig.ToGlobal(rig.Plan!.Desk);
        me.GlobalPosition += new Vector3(40, 0, 0);
        me.Velocity = Vector3.Zero;
        await Wait(1.0);
        Check(ConcertDeskUi.At(me) == null && me.GlobalPosition.DistanceTo(desk) > ConcertDeskUi.WalkAway, "the player stands far from the console");
        Check(ConcertDeskUi.CanOpenAnywhere, "a concert is up to open from anywhere (the quick menu's wedge)");
        string reply = ConcertService.RunLocal("/concert desk") ?? "(null)";
        await Wait(1.5);
        Check(ui.IsOpen, $"'/concert desk' opens it far from the console ({reply})");
        Shot("desk_anywhere.png");
        await Wait(1.0);
        Check(ui.IsOpen, "and it stays open: no walk-away close");
        await Press("ui_cancel");
        await Wait(0.4);
        Check(!ui.IsOpen, "Esc closes it");
    }

    /// <summary>
    /// The MVR-xchange row (#960), on loopback: a station of the probe's offers set 21's rig, the
    /// screen lists it, Pull imports it on the hosted set, Xchange off leaves.
    /// </summary>
    private async Task Xchange(ConcertService? svc)
    {
        ConcertDeskUi.Instance!.SelectTab("network");
        ConcertMvrTool.Xchange(new[] { "on", "DeskCheck", "local" }, null);   // the button's "on" would open the LAN
        var desk = new Mvr.MvrXchangeStation("DeskCheck", "Probe console", Mvr.MvrXchange.NewUuid()) { SaveFolder = OS.GetUserDataDir() + "/concert/xchange_probe" };
        desk.Start(System.Net.IPAddress.Loopback, 0, discovery: false);
        try
        {
            var mvr = Mvr.MvrFile.Write(Mvr.RigData.FromPatch(new StagePlan(ConcertPlanner.Plan(Terrain.Stadiums.StadiumCatalog.Geneva, 21)).Patch, "desk"), "desk");
            int n = Mvr.MvrFile.Read(mvr, "d.mvr", out _)?.Rig.Fixtures.Count ?? -1;
            desk.CommitFile(mvr, "Console rig.mvr", "set 21 from the console");
            ConcertMvrTool.Xchange(new[] { "join", $"127.0.0.1:{desk.Port}" }, null);
            for (int i = 0; i < 50 && ConcertMvrTool.Station?.Offers().Length != 1; i++) await Wait(0.1);
            await Wait(0.8);   // the screen's twice-a-second refresh
            var picker = ConcertDeskUi.Instance!.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>()
                .FirstOrDefault(o => o.ItemCount > 0 && o.GetItemText(0).StartsWith("Console rig.mvr", StringComparison.Ordinal));
            Check(picker != null, $"the Xchange row lists the console's file ({ConcertMvrTool.Station?.Offers().Length} offered)");
            Check(ButtonNamed(ConcertDeskUi.Instance!, "Xchange off") != null, $"and its button says it is on");
            Shot("desk_xchange.png");
            await Click("Pull", 2.0);
            Check(svc?.RigFor(0)?.Fixtures.Count == n, $"'Pull' imports it on the hosted set ({svc?.RigFor(0)?.Fixtures.Count} of {n} fixtures)");
            await Click("Xchange off");
            Check(ConcertMvrTool.Station == null, $"'Xchange off' turns the station off");
        }
        finally
        {
            desk.Stop();
            ConcertMvrTool.Xchange(new[] { "off" }, null);
        }
    }

    private void Finish(string? error)
    {
        if (error != null) { GD.Print($"[concertdesk] RESULT: FAIL {error}"); GetTree().Quit(1); return; }
        GD.Print(_failed == 0 ? "[concertdesk] RESULT: ok" : $"[concertdesk] RESULT: FAIL {_failed} checks");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private void Shot(string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[concertdesk] screenshot {path}");
    }
}
