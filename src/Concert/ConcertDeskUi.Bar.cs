using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The desk's music bar, on every tab (#3126): previous, Play / Stop, next, the song and the one after, where it is and a
/// scrubber, the PA's level for everyone, my own volume, and Mix (Voice and Band). What it shows is the rig's music
/// (<see cref="ConcertMusic"/>, the server's <see cref="HeldSet"/> once anyone moved it), never worked out here (#2126).
/// </summary>
public partial class ConcertDeskUi
{
    private BoxContainer _barBox = null!;
    private HBoxContainer _barKeys = null!;
    private Button _playStop = null!, _mix = null!;
    private Label _barSong = null!, _barThen = null!, _barTime = null!;
    private HSlider _seek = null!, _paFader = null!, _myVolume = null!, _voice = null!, _band = null!;
    private PanelContainer _mixPanel = null!;
    private bool _off, _playing, _stems, _seeking;
    private int _songs;

    private Control BuildBar()
    {
        var card = new PanelContainer { Name = "music_bar" };
        card.AddThemeStyleboxOverride("panel", UiKit.Box(new Color(1, 1, 1, 0.045f)));
        _barBox = new BoxContainer();
        _barBox.AddThemeConstantOverride("separation", 16);
        card.AddChild(_barBox);

        var keys = _barKeys = UiKit.HBox(8);
        keys.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        keys.Alignment = BoxContainer.AlignmentMode.Center;
        _barBox.AddChild(keys);
        var prev = UiKit.IconKey("prev", Icons.SkipBack, Tip("Back to the start of this song, or to the song before it in its first 5 seconds.", "/concert song prev"));
        prev.Pressed += () => Run("/concert song prev");
        keys.AddChild(prev);
        _playStop = UiKit.PlayKey("play_stop");
        _playStop.TooltipText = Tip("Stop the PA, or start it again: stopped, the lights make their songs up.", "/concert song stop|play");
        _playStop.Pressed += () => Run(_off ? "/concert song play" : "/concert song stop");
        keys.AddChild(_playStop);
        var next = UiKit.IconKey("next", Icons.SkipForward, Tip("The next song of the set, now.", "/concert song next"));
        next.Pressed += () => Run("/concert song next");
        keys.AddChild(next);
        Gate(prev, Need.Songs, NoSongs);
        Gate(_playStop, Need.Songs, NoSongs);
        Gate(next, Need.Songs, NoSongs);

        var middle = UiKit.VBox(0);
        middle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        middle.Alignment = BoxContainer.AlignmentMode.Center;
        _barBox.AddChild(middle);
        var words = UiKit.HBox(8);
        middle.AddChild(words);
        _barSong = Clipped(Heading(""));
        _barSong.Name = "bar_song";
        _barSong.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        words.AddChild(_barSong);
        _barThen = Clipped(UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim));
        _barThen.Name = "bar_then";
        _barThen.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _barThen.SizeFlagsStretchRatio = 1.5f;
        words.AddChild(_barThen);
        _barTime = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, align: HorizontalAlignment.Right);
        _barTime.Name = "bar_time";
        words.AddChild(_barTime);
        _seek = UiKit.Fader("seek", Tip("Move through the song, for everyone.", "/concert song seek <m:ss>"), 5);
        _seek.DragStarted += () => _seeking = true;
        _seek.DragEnded += _ => _seeking = false;
        OnFader(_seek, () => Run($"/concert song seek {Clock(Math.Min(_seek.Value, _seek.MaxValue - 1))}"));
        Gate(_seek, Need.Songs, () => _playing ? null : "Nothing is playing.");
        middle.AddChild(_seek);

        var volumes = UiKit.VBox(0);
        volumes.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _barBox.AddChild(volumes);
        _paFader = VolumeRow(volumes, "Everyone", "pa", Tip("The PA's level for everyone at the show.", "/concert song pa <0..1>"));
        OnFader(_paFader, () => Run(FormattableString.Invariant($"/concert song pa {_paFader.Value:F2}")));
        Gate(_paFader, Need.Songs);
        _myVolume = VolumeRow(volumes, "Only me", "my_volume", Tip("Your own concert volume: only you hear the change, and it is kept in your settings.", "/concert volume <0..1>"));
        _myVolume.SetValueNoSignal(GameSettings.Current.ConcertVolume);
        OnFader(_myVolume, () => ConcertSound.SetVolume(FormattableString.Invariant($"{_myVolume.Value:F2}")));

        _mix = UiKit.Chip("mix", "Mix", Tip("Mix the singer and the band, for everyone at the show.", "/concert cue voice|music <0..1>"), UiTheme.FontBody);
        _mix.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _mix.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _mix.CustomMinimumSize = new Vector2(64, UiKit.Touch(44, 48));
        _mix.Toggled += on => { _mixPanel.Visible = on; if (on) Callable.From(PlaceMix).CallDeferred(); };
        Gate(_mix, Need.Cue, () => !_playing ? "Nothing is playing." : !_stems ? "This song has no voice and band stems yet (/cd reanalyse)." : null);
        _barBox.AddChild(_mix);
        return card;
    }

    private static HSlider VolumeRow(Container into, string label, string name, string tip)
    {
        var line = UiKit.HBox(8);
        var l = UiKit.Text(label, UiTheme.FontSmall, UiTheme.TextDim);
        l.CustomMinimumSize = new Vector2(64, 0);
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        line.AddChild(l);
        var fader = UiKit.Fader(name, tip, 0.05);
        fader.CustomMinimumSize = new Vector2(144, UiKit.Touch(32, 44));
        line.AddChild(fader);
        into.AddChild(line);
        return fader;
    }

    private string? NoSongs() => _songs == 0 ? "The set is empty." : null;

    private void BuildMixPanel()
    {
        _mixPanel = new PanelContainer { Name = "mix_panel", Visible = false };
        var glass = UiTheme.GlassPanel(0.99f, 8, 16);
        glass.ShadowSize = 12;
        _mixPanel.AddThemeStyleboxOverride("panel", glass);
        var col = UiKit.VBox(8);
        _mixPanel.AddChild(col);
        col.AddChild(Heading("Mix for everyone"));
        _voice = VolumeRow(col, "Voice", "voice", Tip("The singer's level in the PA, down for karaoke.", "/concert cue voice <0..1>"));
        _band = VolumeRow(col, "Band", "music", Tip("The band's level in the PA, down to hear the singer alone.", "/concert cue music <0..1>"));
        OnFader(_voice, () => Run(FormattableString.Invariant($"/concert cue voice {_voice.Value:F2}")));
        OnFader(_band, () => Run(FormattableString.Invariant($"/concert cue music {_band.Value:F2}")));
        Gate(_voice, Need.Cue);
        Gate(_band, Need.Cue);
        _voice.CustomMinimumSize = _band.CustomMinimumSize = new Vector2(240, UiKit.Touch(32, 44));
        _root.AddChild(_mixPanel);
    }

    /// <summary>The mix over the bar's right end, where its button is.</summary>
    private void PlaceMix()
    {
        _mixPanel.ResetSize();
        var bar = _barBox.GetGlobalRect();
        _mixPanel.Position = new Vector2(bar.End.X - _mixPanel.Size.X, bar.Position.Y - _mixPanel.Size.Y - 16).Floor();
        _voice.GrabFocus();
    }

    private void NarrowBar()
    {
        _barBox.Vertical = _narrow;
        _mix.Reparent(_narrow ? _barKeys : _barBox, false);   // one column: beside the keys, a row saved
    }

    private void RefreshBar()
    {
        var music = _rig!.Music;
        var set = music.Setlist;
        _songs = set.Count;
        _off = music.Held is { Cue.Off: true };
        _playing = !_off && music.Song != null;
        _stems = music.Song?.Analysis is { Stems: true };
        int at = music.SongIndex;
        string song, then = "", time = "";
        if (set.Count == 0) { song = "No songs in the set"; then = "the lights make theirs up"; }
        else if (_off)
        {
            song = "The PA is stopped";
            then = music.Held is { } held && held.Cue.Index < set.Count ? $"Play starts {set[held.Cue.Index].Title}" : "";
        }
        else if (!music.ShowOn)
        {
            song = $"The PA plays {Hour(_rig.Event.StartHour)}-{Hour(_rig.Event.EndHour)}";
            then = "or any hour once somebody runs the show";
        }
        else if (music.Song is { } s)
        {
            song = s.Title;
            if (set.Count > 1 && at >= 0) then = $"then {set[(at + 1) % set.Count].Title}";
            time = $"{Clock(music.SongTime)} / {Clock(s.Duration)}";
        }
        else if (at >= 0 && music.GapTime >= 0)
        {
            song = "Between songs";
            then = $"{set[(at + 1) % set.Count].Title} in {Clock(Math.Ceiling(music.GapLeft))}";
        }
        else if (at >= 0)
        {
            song = set[at].Title;
            then = "on its way to this machine";
        }
        else song = "";
        Put(_barSong, song);
        _barSong.TooltipText = song;
        Put(_barThen, then);
        _barThen.TooltipText = then;
        Put(_barTime, time);

        var icon = _off ? Icons.Play : Icons.Stop;
        if (_playStop.Icon != icon) _playStop.Icon = icon;
        // it runs with the song, focused or not; the value first, so a shorter song never clamps it into a seek
        if (!_seeking)
        {
            double length = _playing ? music.Song!.Duration : 1;
            if (_seek.Value > length) _seek.SetValueNoSignal(0);
            _seek.MaxValue = length;
            _seek.SetValueNoSignal(_playing ? music.SongTime : 0);
        }
        SetFader(_paFader, music.PaLevel);
        SetFader(_myVolume, GameSettings.Current.ConcertVolume);
        SetFader(_voice, music.Mix.X);
        SetFader(_band, music.Mix.Y);
        if (_mixPanel.Visible && (!_mayCue || !_stems)) _mix.ButtonPressed = false;
    }
}
