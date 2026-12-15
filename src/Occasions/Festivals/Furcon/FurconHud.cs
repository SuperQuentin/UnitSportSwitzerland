using Godot;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The convention's "now / next" line (#2342): top left, two short lines of floating text (no box, outlined, <c>ui/style-guide</c> 6) while
/// the local player is within the site's radius and the convention runs: what is on now and where, then the next item and its time.
/// Hidden anywhere else (nothing on screen unless in use). Looked at twice a second; the text is rebuilt only when the programme or
/// being on site changes (<c>perf-no-per-frame-allocations</c>), and fades in over 0.2 s when it does. The Journal's Festival tab has
/// the whole day.
/// </summary>
public partial class FurconHud : CanvasLayer
{
    public const string NodeName = "FurconHud";

    private const double LookEvery = 0.5;

    public static FurconHud? Instance { get; private set; }

    private readonly Func<FootPlayer?> _player;
    private Label _now = null!, _next = null!;
    private Control _root = null!;
    private double _since = LookEvery;
    private FurconState? _shown;
    private bool _inside;
    private float _fade = 1f;

    /// <summary>What the two lines say now, "" when hidden (checks).</summary>
    public string Text => _root.Visible ? $"{_now.Text}\n{_next.Text}" : "";

    public FurconHud(Func<FootPlayer?> player)
    {
        _player = player;
        Name = NodeName;
        Layer = 5;
    }

    public FurconHud() : this(() => null) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        _root = new VBoxContainer { Position = new Vector2(24, 132), Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
        _root.AddThemeConstantOverride("separation", 2);
        _now = Floating(UiTheme.FontBody, UiTheme.Text);
        _next = Floating(UiTheme.FontSmall, UiTheme.TextDim);
        _root.AddChild(_now);
        _root.AddChild(_next);
        AddChild(_root);
    }

    private static Label Floating(int size, Color color)
    {
        var l = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        l.AddThemeConstantOverride("outline_size", 4);
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.55f));
        l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.45f));
        l.AddThemeConstantOverride("shadow_offset_x", 1);
        l.AddThemeConstantOverride("shadow_offset_y", 2);
        l.AddThemeConstantOverride("shadow_outline_size", 6);
        return l;
    }

    public override void _Process(double delta)
    {
        if (_fade < 1f)
        {
            _fade = Math.Min(1f, _fade + (float)delta / 0.2f);
            _root.Modulate = new Color(1, 1, 1, _fade);
        }
        _since += delta;
        if (_since < LookEvery) return;
        _since = 0;
        Look();
    }

    private void Look()
    {
        var svc = FurconService.Instance;
        var state = svc?.State;
        bool inside = svc != null && state is { On: true } && svc.Site is { } site && _player() is { } me && IsInstanceValid(me)
            && site.DistanceTo(me.Global) <= site.RadiusM;
        if (!inside)
        {
            _root.Visible = false;
            _inside = false;
            return;
        }
        if (_inside && ReferenceEquals(state, _shown)) return;
        _inside = true;
        _shown = state;
        _now.Text = state!.Headline is { } h
            ? $"{FurconBrand.Name} · now: {h.Title}, {FurconPlace.Title(h.Place)}"
            : $"{FurconBrand.Name} · nothing on right now";
        _next.Text = state.Next is { } n
            ? (n.Day == state.Day ? $"next {ProgrammeItem.Clock(n.From)}: {n.Title}" : $"tomorrow {ProgrammeItem.Clock(n.From)}: {n.Title}")
            : "that was the last item: see you next year";
        _root.Visible = true;
        _fade = 0f;
        _root.Modulate = new Color(1, 1, 1, 0);
    }
}
