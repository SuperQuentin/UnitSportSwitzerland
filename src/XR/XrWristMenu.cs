using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.XR;

/// <summary>
/// The wrist menu (#437): the full list behind the radial menu over the watch (<see cref="XrWristRing"/>,
/// its <i>More…</i> wedge, #1097), opened on the UI panel, for what has no button on the controllers: the travel picker,
/// the inventory, the map, the bird journal, the controls, the fly camera, dropping the held item,
/// recentring. Point and pull the trigger to pick; B, the menu button or a pick closes it.
///
/// <para>
/// Each entry presses the action it stands for (<see cref="XrPad.Tap"/>), so the screens it opens
/// are the ones the keys open, and nothing learns a second way in.
/// </para>
/// </summary>
public partial class XrWristMenu : CanvasLayer, Core.IYieldsToActivity
{
    /// <summary>An activity takes the player over (#2562).</summary>
    void Core.IYieldsToActivity.Yield(bool instantly) => Close();

    /// <summary>The actions the menu presses: a prompt for one with no controller input names the wrist.</summary>
    private static readonly string[] Actions =
    {
        PlayerInput.RideMenu, PlayerInput.Inventory, PlayerInput.Teleport, PlayerInput.BirdJournal,
        PlayerInput.DropItem, PlayerInput.ToggleMode, PlayerInput.Spectator, PlayerInput.Help,
    };

    /// <summary>True when the wrist menu has an entry for <paramref name="action"/>.</summary>
    public static bool Reaches(string action) => Array.IndexOf(Actions, action) >= 0;

    private readonly XrRig _rig;
    private PanelContainer _panel = null!;
    private VBoxContainer _entries = null!;
    public bool IsOpen => _panel.Visible;

    public XrWristMenu(XrRig rig) => _rig = rig;

    public override void _Ready()
    {
        Name = "XrWristMenu";
        Layer = 40;
        ProcessMode = ProcessModeEnum.Always;

        var centre = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(centre);
        _panel = new PanelContainer { Visible = false, Theme = UiTheme.Get(), CustomMinimumSize = new Vector2(380, 0) };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.92f, 12, 18));
        centre.AddChild(_panel);
        _entries = UiKit.VBox(2);
        _panel.AddChild(_entries);
        // --xrwrist opens it from boot, for a screenshot without a headset (--xrsim)
        if (CmdArgs.Has("--xrwrist")) OpenWhenInWorld();
    }

    private void OpenWhenInWorld()
    {
        if (!_rig.InWorld)
        {
            GetTree().CreateTimer(1.0).Timeout += OpenWhenInWorld;
            return;
        }
        // "--xrwrist <entry>[,<entry>…]" also picks those, 2 s apart, as pulls on them would
        var picks = (CmdArgs.Value("--xrwrist", notFlag: true) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        PickNext(picks, 0);
    }

    private void PickNext(string[] picks, int i)
    {
        Open(XrSession.Anchor?.GetParent() as FootPlayer);
        if (i >= picks.Length) return;
        foreach (var child in _entries.GetChildren())
            if (child is Button b && b.Text == picks[i])
            {
                GD.Print($"[xr] wrist: picked {picks[i]}");
                b.EmitSignal(BaseButton.SignalName.Pressed);
            }
        if (i + 1 < picks.Length) GetTree().CreateTimer(2.0).Timeout += () => PickNext(picks, i + 1);
    }

    /// <summary>Opens the list on the UI panel, with the entries <paramref name="player"/> can use now.</summary>
    public void Open(FootPlayer? player)
    {
        foreach (var child in _entries.GetChildren())
        {
            _entries.RemoveChild(child);
            child.QueueFree();
        }
        _entries.AddChild(UiKit.Text("Wrist", UiTheme.FontHeading, UiTheme.Text, bold: true));
        bool onFoot = player is { Ride: RideKind.OnFoot, RidingWith: 0 };
        if (onFoot) Entry("Travel: mounts and vehicles", PlayerInput.RideMenu);
        // #840: activities and invites have no button of their own in VR
        if (Permissions.Online)
        {
            int waiting = Net.InviteService.Client?.IncomingCount ?? 0;
            Entry(waiting > 0 ? $"Invites ({waiting})" : "Invites", null, () => Ui.ActivitiesScreen.Open(Ui.ActivitiesScreen.Tab.Invites));
            Entry("Activities: Battle Royale, races", null, () => Ui.ActivitiesScreen.Open(Ui.ActivitiesScreen.Tab.BattleRoyale));
        }
        // a paint match (#2408): the controllers are the marker's, so its clock and the score line are here
        if (PaintArena.PaintManager.InArena) Entry("Paint match: clock and score", null, () => _rig.Notice.Show(PaintArena.PaintManager.Instance?.WristLine() ?? ""));
        Entry("Inventory", PlayerInput.Inventory);
        Entry("Map and place search", PlayerInput.Teleport);
        if (onFoot) Entry("Map in your hand", null, () => _rig.ToggleHandMap());
        // the phone (#920): into the holding hand, as from the front pocket
        if (onFoot) Entry("Phone", PlayerInput.Phone);
        Entry("Journal: quests, birds, fish", PlayerInput.BirdJournal);
        // the guiding gust (#1226): the palm held up is the fast way
        if (Adventure.Navigation.GuidingWind.Can) Entry("Guide: the wind toward your target", PlayerInput.Guide);
        if (onFoot) Entry("Drop the item in hand", PlayerInput.DropItem);
        Entry(player == null ? "Walk" : player.Creative ? "Survival mode" : "Creative mode", PlayerInput.ToggleMode);
        if (player != null) Entry("Spectator camera", PlayerInput.Spectator);
        Entry("Controls", PlayerInput.Help);
        Entry("Recentre the view", null, () => _rig.Recentre());
        Entry("Close", null, null);

        _panel.Visible = true;
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        UiFocus.Set(this, true);
    }

    private void Entry(string text, string? action, Action? run = null)
    {
        var b = UiKit.MenuButton(text, 18);
        b.Pressed += () =>
        {
            Close();
            // after the menu let the pointer go, so the screen the action opens takes it
            if (action != null) Callable.From(() => XrPad.Tap(action)).CallDeferred();
            run?.Invoke();
        };
        _entries.AddChild(b);
    }

    public void Close()
    {
        if (!IsOpen) return;
        _panel.Visible = false;
        UiFocus.Set(this, false);
        MouseCapture.Capture();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!IsOpen || !e.IsPressed() || e.IsEcho()) return;
        if (e.IsActionPressed("ui_cancel") || e.IsActionPressed(PlayerInput.Menu))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _ExitTree() => UiFocus.Set(this, false);
}
