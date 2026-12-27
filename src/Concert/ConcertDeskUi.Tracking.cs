using Godot;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The desk's Tracking tab: what a video of the real show gave the song playing (<see cref="ConcertMotion"/>), a switch per
/// part between it and the game's own moves, and both playing live at the time the listener hears
/// (docs/notes/concert/desk-tracking.md).
/// </summary>
public partial class ConcertDeskUi
{
    /// <summary>What the tab shows instead of the song playing, for the probe: a song, its track (or none), the moment, and the parts in use (the switches move these, nothing is asked of the server).</summary>
    internal sealed class TrackingPreview
    {
        public string Title = "";
        public float Duration;
        public MotionTrack? Track;
        public double Time;
        public MotionUse Use;
    }

    internal static TrackingPreview? Preview { get; set; }

    private static readonly (MotionUse Part, string Id, string Name, string What)[] Parts =
    {
        (MotionUse.Dance, "dance", "Dance", "The lead's body: the moves of the video where they were seen, or the game's own dance."),
        (MotionUse.Lips, "lips", "Lips", "The lead's mouth: the lips of the video where they were seen, or the game's own lip sync."),
        (MotionUse.Stage, "stage", "Stage place", "Where the lead stands and faces: as in the video where it was seen, or the game's own stage plan. A singer who hardly moves in the video holds their last spot in the gaps."),
        (MotionUse.Extend, "extend", "Extend to gaps", "With Dance tracked, the gaps are filled with more of the performer's own moves, from where the song sounds the same. They are made up, not seen. Off: the game's own dance."),
    };

    private const string HowTo = "To get one from a video of the real show, type /concert track <link> in the chat, or tick \"Track the performance\" when you add a new song (Music tab).";
    /// <summary>How long a switch keeps what was asked while the server answers, s.</summary>
    private const double AskHold = 1.5;

    private Label _trackSong = null!, _trackNote = null!, _trackMoment = null!;
    private MotionView _motion = null!;
    private MotionStrip _strip = null!;
    private readonly CheckButton[] _switches = new CheckButton[4];
    private readonly Label[] _partInfo = new Label[4];
    private readonly double[] _askedAt = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };

    /// <summary>The tab's parts, for the probe.</summary>
    internal MotionView Motion => _motion;
    internal MotionStrip Strip => _strip;
    internal CheckButton Switch(int part) => _switches[part];
    internal string PartInfo(int part) => _partInfo[part].Text;
    internal string TrackingText => $"{_trackSong.Text} {_trackNote.Text} {_trackMoment.Text}";

    private void BuildTracking(VBoxContainer col)
    {
        _trackSong = Text(col, "", UiTheme.FontBody, UiTheme.Text);
        _trackSong.ClipText = true;
        _trackSong.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _trackNote = Text(col, "", UiTheme.FontSmall, UiTheme.TextDim);
        _trackNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        // the switches beside the picture they change; under it when the window is narrow
        var main = Flow(col);
        var parts = UiKit.VBox(5);
        parts.CustomMinimumSize = new Vector2(300, 0);
        main.AddChild(parts);
        for (int i = 0; i < Parts.Length; i++)
        {
            var (part, id, name, what) = Parts[i];
            int index = i;
            var box = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            box.AddThemeStyleboxOverride("panel", UiTheme.Flat(new Color(1, 1, 1, 0.05f), 8, 10, 4));
            parts.AddChild(box);
            var rows = UiKit.VBox(0);
            box.AddChild(rows);
            var line = UiKit.HBox(8);
            rows.AddChild(line);
            var label = UiKit.Text(name, UiTheme.FontBody, UiTheme.Text, bold: true);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(label);
            var b = _switches[i] = new CheckButton { Name = $"track_{id}", Text = "Default", FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(140, 36) };
            b.Toggled += on => AskPart(index, on);
            string info = Info(what, null);
            b.FocusEntered += () => { if (InputHints.Pad || XR.XrSession.Active) ShowBubble(b, info); };
            b.FocusExited += () => HideBubble(b, force: true);
            line.AddChild(b);
            line.AddChild(Marker(info));
            _partInfo[i] = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
            _partInfo[i].AutowrapMode = TextServer.AutowrapMode.WordSmart;
            rows.AddChild(_partInfo[i]);
        }
        _motion = new MotionView { Name = "motion_view", Clock = TrackingTime, CustomMinimumSize = new Vector2(560, 268), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        main.AddChild(_motion);

        _trackMoment = Text(col, "", UiTheme.FontSmall, UiTheme.TextDim);
        _strip = new MotionStrip { Name = "motion_strip", Clock = TrackingTime, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        col.AddChild(_strip);
    }

    /// <summary>The song's time as this listener hears it, s; -1 between songs. Every frame while the tab shows.</summary>
    private double TrackingTime() =>
        Preview is { } p ? p.Time : _rig != null && IsInstanceValid(_rig) && _rig.IsInsideTree() && _rig.Music.Song != null ? _rig.HeardSongTime() : -1;

    private int TrackingStadium => _rig == null ? -1 : Array.IndexOf(Terrain.Stadiums.StadiumCatalog.All, _rig.Event.Stadium);

    private void AskPart(int index, bool on)
    {
        var part = Parts[index].Part;
        _askedAt[index] = RealClock.Now;
        if (Preview is { } p) p.Use = on ? p.Use | part : p.Use & ~part;
        else if (TrackingStadium >= 0) ConcertMotion.Ask(TrackingStadium, part, on);
        RefreshTracking();
    }

    /// <summary>The Tracking tab, four times a second: text only on change; the picture and the playhead run by themselves.</summary>
    private void RefreshTracking()
    {
        if (_rig == null) return;
        var music = _rig.Music;
        var song = music.Song;
        bool any = Preview != null || song != null;
        string title = Preview?.Title ?? song?.Title ?? "";
        float length = Preview?.Duration ?? song?.Duration ?? 0f;
        var track = Preview != null ? Preview.Track : song != null ? ConcertMotion.For(song) : null;
        var use = Preview?.Use ?? (TrackingStadium >= 0 ? ConcertMotion.UseAt(TrackingStadium) : MotionUse.None);

        Put(_trackSong, any ? $"♪ {title}" : music.GapTime >= 0 ? "Between songs" : "No song is playing");
        // a track that is not here is either not made or on its way: ConcertMotion does not say which
        Put(_trackNote, track != null ? "Each part plays where the video showed it. The gaps play the game's own, or more of their moves with Extend."
            : any ? $"No tracked performance on this machine for this song, so the game's own moves play. If the CD has one, it is being fetched and shows here by itself. {HowTo}"
            : $"The tracked performance of the song playing shows here. {HowTo}");

        // the track runs from the song's start and may end before it
        float share = track == null ? 0f : length > track.Duration ? track.Duration / length : 1f;
        for (int i = 0; i < Parts.Length; i++)
        {
            float seen = track == null ? 0f : share * (i switch { 0 => track.DanceShare, 1 => track.LipShare, 2 => track.StageShare, _ => track.GuessShare });
            var b = _switches[i];
            bool off = seen <= 0f, on = (use & Parts[i].Part) != 0;
            if (b.Disabled != off) b.Disabled = off;
            if (RealClock.Now - _askedAt[i] > AskHold || b.Disabled) b.SetPressedNoSignal(on && !off);
            string word = i == 3 ? b.ButtonPressed ? "On" : "Off" : b.ButtonPressed ? "Tracked" : "Default";
            if (b.Text != word) b.Text = word;
            Put(_partInfo[i], i == 3 && track != null ? off ? "This track has none." : FormattableString.Invariant($"Made up for {seen * 100:F0}% more of the song")
                : track == null ? "Default only: no track for this song."
                : off ? "Default only: not seen in the video."
                : seen < 0.01f ? "Seen in under 1% of the song"
                : FormattableString.Invariant($"Seen in {seen * 100:F0}% of the song"));
        }
        // the picture takes the height a tall window leaves under the rest of the page
        var size = new Vector2(560, Mathf.Clamp(_panel.Size.Y - 350, 268, 420));
        if (_motion.CustomMinimumSize != size) _motion.CustomMinimumSize = size;
        _motion.Show(track, use);
        _strip.Show(track, length);

        double t = TrackingTime();
        int shot = track?.ShotAt(t) ?? -1;
        Put(_trackMoment, track == null ? "The whole song"
            : $"The whole song  ·  {(t < 0 ? "-:--" : Clock(t))} of {Clock(length)}  ·  {(shot < 0 ? "no shot here" : $"shot {shot + 1}")}  ·  {track.Cameras} camera{(track.Cameras == 1 ? "" : "s")}");
    }

    private static void Put(Label l, string text) { if (l.Text != text) l.Text = text; }
}
