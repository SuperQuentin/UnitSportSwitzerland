using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Airports.Radio;

/// <summary>
/// The radio's subtitles (#2642): the frequency small above, who speaks and the words below it, over the lower part of the screen as
/// the airport's announcements are (<c>AirportCaption</c>). A canvas layer, so the headset's panel has it too.
/// </summary>
public partial class RadioCaption : CanvasLayer
{
    private const double TunedSeconds = 4, StandSeconds = 0.6;
    private static readonly Color PilotColour = new(0.68f, 0.86f, 1f);

    /// <summary>As wide as this where there is room, never narrower than that beside the key hints: it goes to the left first.</summary>
    private const float Wide = 680, Narrow = 440, Gap = 22;

    private VBoxContainer _box = null!;
    private Label _where = null!, _words = null!;
    private (float Left, float Screen) _fits;
    private double _until = -1;

    /// <summary>The words now, empty for none.</summary>
    public string Said { get; private set; } = "";

    public override void _Ready()
    {
        Name = "RadioCaption";
        Layer = 5;
        var box = _box = UiKit.VBox(2);
        box.Theme = UiTheme.Get();
        box.MouseFilter = Control.MouseFilterEnum.Ignore;
        // its foot at one height, as tall as its lines; Fit gives the sides
        box.AnchorTop = box.AnchorBottom = 1;
        box.OffsetTop = box.OffsetBottom = -150;
        box.GrowVertical = Control.GrowDirection.Begin;
        Label Line(int size, Color colour)
        {
            var l = UiKit.Text("", size, colour, align: HorizontalAlignment.Center, wrap: true);
            l.MouseFilter = Control.MouseFilterEnum.Ignore;
            l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
            l.AddThemeConstantOverride("outline_size", 6);
            box.AddChild(l);
            return l;
        }
        _where = Line(UiTheme.FontSmall, UiTheme.Text);
        _words = Line(UiTheme.FontSpeech, UiTheme.Text);
        AddChild(box);
        Visible = false;
    }

    /// <summary>One transmission: it stands until the next, or until <see cref="Quiet"/>.</summary>
    public void Say(string where, string who, string words, bool pilot)
    {
        Said = $"{who}: {words}";
        _until = double.PositiveInfinity;
        _where.Text = where;
        _words.Text = RadioWords.Unbroken(Said);
        // who speaks is in the words; the colour helps the eye
        _words.AddThemeColorOverride("font_color", pilot ? PilotColour : UiTheme.Text);
        Show(true);
    }

    /// <summary>The frequency alone, for a few seconds; behind a call it says nothing new.</summary>
    public void Tuned(string text)
    {
        if (Said.Length > 0) return;
        _where.Text = RadioWords.Unbroken(text);
        _until = RealClock.Now + TunedSeconds;
        Show(false);
    }

    /// <summary>The call is over: its last words go in a moment.</summary>
    public void Quiet()
    {
        if (Said.Length > 0) _until = RealClock.Now + StandSeconds;
    }

    public void Clear()
    {
        (Said, _until) = ("", -1);
        Visible = false;
    }

    private void Show(bool words)
    {
        _words.Visible = words;
        Fit();
        Visible = Adventure.Story.StoryDialogue.Covers == 0;
    }

    public override void _Process(double delta)
    {
        if (_until >= 0 && RealClock.Now > _until) Clear();
        if (Visible) Fit();
    }

    /// <summary>
    /// Clear of the key hints at the right, however long they are now: in the middle of the screen while it is wide enough there, else in the
    /// middle of what is left of them. Never wider than the screen (a phone upright, a small window).
    /// </summary>
    private void Fit()
    {
        float screen = GetViewport().GetVisibleRect().Size.X, hints = PromptBar.Left;
        if (_fits == (hints, screen)) return;
        _fits = (hints, screen);
        float right = Math.Min(screen - 24, hints - Gap), middle = screen / 2, wide = Math.Min(Wide, 2 * (right - middle));
        if (wide < Narrow)
        {
            wide = Math.Min(Wide, right - 24);
            middle = right - wide / 2;
        }
        // both sides, never a least width and ResetSize: lines not yet wrapped at the new width made it 2,500 high, and the words stood above the screen
        _box.OffsetLeft = middle - wide / 2;
        _box.OffsetRight = middle + wide / 2;
    }

    /// <summary>Whether the words run under the key hints, or off the screen (a check's).</summary>
    public bool Covered => Visible && (!GetViewport().GetVisibleRect().Encloses(_box.GetGlobalRect()) || _box.GetGlobalRect().End.X > PromptBar.Left);
}
