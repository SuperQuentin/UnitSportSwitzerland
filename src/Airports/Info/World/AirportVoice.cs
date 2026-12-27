using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Audio;
using UnitSport.Ui;

namespace UnitSport.Airports.Info;

/// <summary>
/// The loudspeakers round the player (#2608): what the hall they stand in is being told, from its nearest speakers, and the
/// words on the screen while they are spoken. Everybody works out the same queue, so who walks in late hears the rest.
/// </summary>
public partial class AirportVoice : Node3D
{
    private const int Speakers = 3;
    private const double Look = 0.2, Ahead = 25;
    private const float HearM = 32;

    private readonly AudioStreamPlayer3D[] _players = new AudioStreamPlayer3D[Speakers];
    private readonly Vector3[] _nearest = new Vector3[Speakers];
    // (by the plan: a newer network's terminal has the name of the one it replaces)
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TerminalPlan, Announcer> _announcers = [];
    private readonly Dictionary<string, Task<(float[] Sound, bool Spoken)>> _made = [];
    private AirportCaption _caption = null!;
    private Announcement? _on;
    private double _next;
    private int _line = -1;

    /// <summary>What is being said here now, and the caption's words: for the checks.</summary>
    public Announcement? On => _on;
    public string Caption => _caption.Said;
    public int Played { get; private set; }
    /// <summary>How many of them were the voice, not babble.</summary>
    public int Spoken { get; private set; }

    public override void _Ready()
    {
        Name = "Voice";
        SfxBus.Ensure();
        for (int i = 0; i < Speakers; i++)
            AddChild(_players[i] = new AudioStreamPlayer3D { Name = $"Speaker{i}", Bus = SfxBus.Name, UnitSize = 7, MaxDistance = 45, VolumeDb = -5, TopLevel = true });
        AddChild(_caption = new AirportCaption());
    }

    private Announcer Of(TerminalInfo info)
    {
        if (!_announcers.TryGetValue(info.Plan, out var a)) _announcers.Add(info.Plan, a = new Announcer(info.Setting.Languages, info.Place, AirportSounds.Table));
        return a;
    }

    /// <param name="info">The terminal the listener is in, null in none.</param>
    public void Listen(TerminalInfo? info, Vector3 ears)
    {
        double clock = Core.GameClock.Now;
        if (clock < _next) return;
        _next = clock + Look;
        if (info?.AreaAt(ears) is not { } hall || AirportFlights.Book(info.Setting.Code) is not { } book) { Hush(); return; }
        var now = AirportFlights.Now;
        var voice = Of(info);
        Announcement? say = null;
        foreach (var a in voice.Round(book, now, AirportFlights.Mode))
        {
            if (a.Area != hall.Area) continue;
            double since = (now - a.Start).TotalSeconds;
            if (since >= a.Seconds || since < -Ahead) continue;
            // made before it is due
            if (!_made.ContainsKey(a.Id)) _made[a.Id] = TerminalBuilding.Aside(() => AirportSounds.Render(a.Lines));
            if (since >= 0) say = a;
        }
        if (say == null) { Hush(); return; }
        double into = (now - say.Start).TotalSeconds;
        Place(info, hall.Level, ears);
        if (_on?.Id != say.Id)
        {
            if (!_made.TryGetValue(say.Id, out var made) || !made.IsCompletedSuccessfully || say.Seconds - into < 1) { ShowLine(say, into); return; }
            _on = say;
            Played++;
            if (made.Result.Spoken) Spoken++;
            var stream = Dsp.Encode(made.Result.Sound);
            foreach (var p in _players) { p.Stream = stream; p.Play((float)into); }
            foreach (string old in _made.Keys.Where(k => _made.Count > 8 && k != say.Id && _made[k].IsCompleted).ToList()) _made.Remove(old);
        }
        ShowLine(say, into);
    }

    private void ShowLine(Announcement a, double into)
    {
        var (line, _) = Announcer.At(a, into);
        // (between two languages the first stands on)
        if (line < 0 && into > Announcer.Chime) return;
        if (line == _line && _on?.Id == a.Id) return;
        _line = line;
        _caption.Show(line < 0 ? "" : a.Lines[line].Text);
    }

    private void Hush()
    {
        _line = -1;
        _caption.Show("");
        if (_on == null) return;
        _on = null;
        foreach (var p in _players) p.Stop();
    }

    /// <summary>The players at the hall's speakers nearest the ears.</summary>
    private void Place(TerminalInfo info, int level, Vector3 ears)
    {
        Span<float> best = stackalloc float[Speakers];
        best.Fill(HearM * HearM);
        int found = 0;
        var p = info.ToLocal(ears);
        foreach (var a in info.Plan.Anchors)
        {
            if (a.Kind != AnchorKind.Speaker || a.Level != level) continue;
            var at = new Vector3(a.At.X, info.Plan.Levels[level].Y + a.Y, a.At.Y);
            float d = at.DistanceSquaredTo(p);
            for (int i = 0; i < Speakers; i++)
            {
                if (d >= best[i]) continue;
                for (int k = Speakers - 1; k > i; k--) (best[k], _nearest[k]) = (best[k - 1], _nearest[k - 1]);
                (best[i], _nearest[i]) = (d, at);
                found++;
                break;
            }
        }
        for (int i = 0; i < Speakers; i++)
            if (i < found) _players[i].GlobalPosition = info.ToGlobal(_nearest[i]);
            // a room without speakers of its own hears the hall's over its head
            else if (found == 0) _players[i].GlobalPosition = ears + Vector3.Up * (4 + 8 * i);
    }
}

/// <summary>
/// What the speakers say, in letters: a line of floating text over the lower part of the screen (the style guide's text over
/// the world), out of the way of an open talk. A canvas layer, so the headset's panel has it too.
/// </summary>
public partial class AirportCaption : CanvasLayer
{
    private Label _text = null!;
    /// <summary>The words now, empty for none.</summary>
    public string Said { get; private set; } = "";

    public override void _Ready()
    {
        Name = "AirportCaption";
        Layer = 5;
        _text = UiKit.Text("", UiTheme.FontSpeech, UiTheme.Text, align: HorizontalAlignment.Center, wrap: true);
        _text.Theme = UiTheme.Get();
        _text.MouseFilter = Control.MouseFilterEnum.Ignore;
        _text.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        _text.AddThemeConstantOverride("outline_size", 6);
        _text.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _text.GrowHorizontal = Control.GrowDirection.Both;
        _text.GrowVertical = Control.GrowDirection.Begin;
        _text.OffsetBottom = -180;   // over the prompt and the word above it (InventoryUi, #2935): boarding called at the gate shows all three
        AddChild(_text);
        Visible = false;
    }

    public void Show(string words)
    {
        bool room = Adventure.Story.StoryDialogue.Covers == 0;
        if (Said == words && Visible == (words.Length > 0 && room)) return;
        Said = words;
        Visible = words.Length > 0 && room;
        if (!Visible) return;
        // never wider than the screen (a phone upright, a small window)
        _text.CustomMinimumSize = new Vector2(Math.Min(760, GetViewport().GetVisibleRect().Size.X - 48), 0);
        _text.Text = words;
    }
}
