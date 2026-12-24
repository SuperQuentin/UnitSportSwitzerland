using System.Text;
using Godot;
using UnitSport.Adventure;
using UnitSport.Core;

namespace UnitSport.Ui;

/// <summary>
/// The tracked quest on the HUD (#1223 §5.2): on the right edge below the invite cards, its title, the
/// current step with its count, and how far its target is. The texts are set only when they change, the
/// distance 4 times a second, rounded (<c>perf-no-per-frame-allocations</c>). It fades out while a page
/// is open, in a Battle Royale round, and at speed (driving fast, flying), and shows nothing when no
/// quest is tracked. With none tracked it shows the story (#2445, in its glacier blue): the mission a party member hosts and
/// this player helps with, or the next point ("Next: Das Hüttenbuch · Ernen", its hour window). A story mission's player
/// outside its area reads "Back to the mission area" in the warning colour.
/// </summary>
public partial class QuestTracker : CanvasLayer
{
    private const float Width = 300f;
    /// <summary>Faster than this (m/s) the player is under pressure: the tracker steps aside.</summary>
    private const float BusySpeed = 22f;

    private readonly Func<FootPlayerView?> _me;
    private AdventureService? _service;
    private Adventure.Story.StoryService? _story;
    private PanelContainer _panel = null!;
    private Label _title = null!, _step = null!, _far = null!;
    private readonly StringBuilder _sb = new();
    private string _farShown = "";
    private double _farIn;
    private bool _has;

    /// <summary>What the tracker needs of the local body: where it is and how fast it goes.</summary>
    public readonly record struct FootPlayerView(GlobalPos At, float Speed);

    public QuestTracker(Func<FootPlayerView?> me) => _me = me;
    public QuestTracker() : this(() => null) { }

    /// <summary>The lines shown (checks): empty when nothing is tracked.</summary>
    public string Shown => _has ? $"{_title.Text} | {_step.Text} | {_far.Text}" : "";

    public override void _Ready()
    {
        Name = "QuestTracker";
        Layer = 5;
        var root = new Control { Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        _panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0) };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.6f, 10, 10));
        // the right edge, below the invite cards' band (InviteToasts at a third of the way down) and
        // above the corner's key hints: its bottom at 62 % of the height, growing upward
        _panel.AnchorLeft = _panel.AnchorRight = 1f;
        _panel.AnchorTop = _panel.AnchorBottom = 0.62f;
        _panel.GrowVertical = Control.GrowDirection.Begin;
        _panel.OffsetLeft = -Width - 16f;
        _panel.OffsetRight = -16f;
        root.AddChild(_panel);
        var col = UiKit.VBox(2);
        col.MouseFilter = Control.MouseFilterEnum.Ignore;
        _panel.AddChild(col);
        _title = UiKit.Text("", UiTheme.FontBody, UiTheme.Amber, bold: true);
        _title.ClipText = true;
        _step = UiKit.Text("", UiTheme.FontSmall, UiTheme.Text, wrap: true);
        _far = UiKit.Text("", UiTheme.FontTiny, UiTheme.TextDim);
        col.AddChild(_title);
        col.AddChild(_step);
        col.AddChild(_far);
        Bind(AdventureService.Instance);
    }

    public override void _ExitTree()
    {
        Bind(null);
        BindStory(null);
    }

    private void BindStory(Adventure.Story.StoryService? story)
    {
        if (_story == story) return;
        if (_story != null) _story.Changed -= Refresh;
        _story = story;
        if (_story != null) _story.Changed += Refresh;
        Refresh();
    }

    private void Bind(AdventureService? service)
    {
        if (_service != null) _service.SectionChanged -= OnSection;
        _service = service;
        if (_service != null) _service.SectionChanged += OnSection;
        Refresh();
    }

    private void OnSection(string id)
    {
        if (id == QuestsProgress.Section.Id) Refresh();
    }

    /// <summary>The title and the step line, on a change of the quests section.</summary>
    private void Refresh()
    {
        _has = false;
        if (_service == null) return;
        var q = _service.Mine.Get(QuestsProgress.Section);
        if (q.Tracked is not { } id || !q.Active.TryGetValue(id, out var state) || _service.Quests.Resolve(id) is not { } def
            || _service.Quests.Paused(def) || _service.Quests.Current(id, state) is not { } step)
        {
            RefreshStory(q);
            return;
        }
        _has = true;
        _title.Text = def.Title;
        _title.AddThemeColorOverride("font_color", def.Story != null ? UiTheme.Story : UiTheme.Amber);
        bool outside = def.Story != null && state.Outside;
        _step.Text = outside ? "Back to the mission area, or it ends" : step.Count > 1 ? $"{step.LineFor(Adventure.Story.StoryService.Knows)}  {state.Count}/{step.Count}" : step.LineFor(Adventure.Story.StoryService.Knows);
        _step.AddThemeColorOverride("font_color", outside ? UiTheme.Warn : UiTheme.Text);
        _farIn = 0;
    }

    /// <summary>No quest tracked: the story's mission this player helps with, or its next point (#2445).</summary>
    private void RefreshStory(QuestsProgress q)
    {
        if (q.Joined is { } joined && _service!.Quests.Resolve(joined.Mission) is { } jd && joined.Step < jd.Steps.Length)
        {
            var js = jd.Steps[joined.Step];
            _title.Text = joined.HostName.Length > 0 ? $"Helping {joined.HostName}: {jd.Title}" : $"Helping: {jd.Title}";
            _step.Text = js.Count > 1 ? $"{js.LineFor(Adventure.Story.StoryService.Knows)}  {joined.Count}/{js.Count}" : js.LineFor(Adventure.Story.StoryService.Knows);
        }
        else if (_story?.Next is { } next)
        {
            _title.Text = next.Line;
            _step.Text = next.Mission.Blurb;
        }
        else return;
        _has = true;
        _title.AddThemeColorOverride("font_color", UiTheme.Story);
        _step.AddThemeColorOverride("font_color", UiTheme.Text);
        _farIn = 0;
    }

    public override void _Process(double delta)
    {
        // the story's service comes after the tracker (ClientWorld.AddStory): bound once it is there
        if (_story != Adventure.Story.StoryService.Instance) BindStory(Adventure.Story.StoryService.Instance);
        var me = _me();
        bool busy = Permissions.InMatch || GameShell.Instance?.MenuOpen == true || Adventure.Story.StoryDialogue.Instance is { IsOpen: true, Overhears: false } || Phone.PhoneController.PictureUp || me is { Speed: > BusySpeed };
        float want = _has && !busy ? 1f : 0f;
        var m = _panel.Modulate;
        if (!Mathf.IsEqualApprox(m.A, want))
            _panel.Modulate = new Color(1, 1, 1, Mathf.MoveToward(m.A, want, (float)delta * (want > 0 ? 5f : 3f)));
        if (!_has || (_farIn -= delta) > 0) return;
        _farIn = 0.25;
        _sb.Clear();
        if (_service?.TrackedTarget is { } t && me is { } at)
        {
            double d = at.At.HorizontalDistanceTo(GlobalPos.FromLv95(t.E, t.N, 0));
            if (d <= t.RadiusM) _sb.Append("Here");
            else if (d < 1000) _sb.Append((int)(Math.Round(d / 10) * 10)).Append(" m");
            else _sb.Append((d / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(" km");
        }
        if (_sb.Equals(_farShown.AsSpan())) return;
        _farShown = _sb.ToString();
        _far.Text = _farShown;
    }
}
