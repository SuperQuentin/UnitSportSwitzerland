using Godot;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// Setup › Singer's moves: a switch per part of the tracked performance of the song playing (<see cref="ConcertMotion"/>),
/// between it and the game's own moves, and the way to its tracking page (<c>.Track.cs</c>)
/// (docs/notes/concert/desk-tracking.md).
/// </summary>
public partial class ConcertDeskUi
{
    /// <summary>For the probe: what the switches show instead of the song playing (a song, its track or none) and the parts in use, which the tracking page shows too; nothing is asked of the server.</summary>
    internal sealed class TrackingPreview
    {
        public string Title = "";
        public float Duration;
        public MotionTrack? Track;
        public MotionUse Use;
    }

    internal static TrackingPreview? Preview { get; set; }

    private static readonly (MotionUse Part, string Id, string Name, string What)[] Parts =
    {
        (MotionUse.Dance, "dance", "Dance", "The lead's body: the moves of the video where they were seen, or the game's own dance."),
        (MotionUse.Lips, "lips", "Lips", "The lead's mouth: the lips of the video where they were seen, or the game's own lip sync."),
        (MotionUse.Stage, "stage", "Place on stage", "Where the lead stands and faces: as in the video where it was seen, or the game's own stage plan. A singer who hardly moves in the video holds their last spot in the gaps."),
        (MotionUse.Extend, "extend", "Fill the gaps", "With Dance tracked, the gaps are filled with more of the performer's own moves, from where the song sounds the same. They are made up, not seen. Off: the game's own dance."),
    };

    private const string HowTo = "To get one from a video of the real show, press See the tracking and add the video there.";
    /// <summary>How long a switch keeps what was asked while the server answers, s.</summary>
    private const double AskHold = 1.5;

    private Label _trackSong = null!, _trackNote = null!;
    private readonly Button[] _switches = new Button[4];
    private readonly Label[] _partInfo = new Label[4];
    private readonly double[] _askedAt = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };

    /// <summary>The section's parts, for the probe.</summary>
    internal Button Switch(int part) => _switches[part];
    internal string PartInfo(int part) => _partInfo[part].Text;
    internal string TrackingText => $"{_trackSong.Text} {_trackNote.Text}";

    private void BuildTracking(VBoxContainer col)
    {
        _trackSong = Clipped(UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim));
        col.AddChild(_trackSong);
        _trackNote = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        col.AddChild(_trackNote);

        for (int i = 0; i < Parts.Length; i++)
        {
            var (_, id, name, what) = Parts[i];
            int index = i;
            var b = _switches[i] = Action($"track_{id}", "Off", what, i == 3 ? "/concert cue extend on|off" : $"/concert cue {id} tracked|default", () => { }, toggle: true);
            b.Toggled += on => AskPart(index, on);
            _partInfo[i] = Setting(col, name, "", b).Hint;
        }
        var see = Action("see_tracking", "See the tracking", "This song's tracked performance: its videos, and what they gave.", null, () =>
        {
            if (_rig?.Music.Song is not { } song) return;
            SelectTab("songs");
            OpenTrack(song.Id);
        });
        Gate(see, Need.None, () => _rig?.Music.Song == null ? "No song is playing." : null);
        Setting(col, "Videos and picture", "Songs tab, the song's tracking page", see);
    }

    private void AskPart(int index, bool on)
    {
        var part = Parts[index].Part;
        _askedAt[index] = RealClock.Now;
        if (Preview is { } p) p.Use = on ? p.Use | part : p.Use & ~part;
        else if (Stadium >= 0) ConcertMotion.Ask(Stadium, part, on);
        RefreshTracking();
    }

    /// <summary>The section, four times a second: text only on change.</summary>
    private void RefreshTracking()
    {
        if (_rig == null) return;
        var music = _rig.Music;
        var song = music.Song;
        bool any = Preview != null || song != null;
        string title = Preview?.Title ?? song?.Title ?? "";
        float length = Preview?.Duration ?? song?.Duration ?? 0f;
        var track = Preview != null ? Preview.Track : song != null ? ConcertMotion.For(song) : null;
        var use = Preview?.Use ?? (Stadium >= 0 ? ConcertMotion.UseAt(Stadium) : MotionUse.None);

        Put(_trackSong, any ? $"{title}, playing now. On copies the real video, off uses the game's own moves."
            : music.GapTime >= 0 ? "Between songs" : "No song is playing");
        // a track that is not here is either not made or on its way: ConcertMotion does not say which
        _trackNote.Visible = track == null;
        Put(_trackNote, track != null ? ""
            : any ? $"No tracked performance on this machine for this song, so the game's own moves play. If the CD has one, it is being fetched and shows here by itself. {HowTo}"
            : $"The tracked performance of the song playing shows here. {HowTo}");

        // the track runs from the song's start and may end before it
        float share = track == null ? 0f : length > track.Duration ? track.Duration / length : 1f;
        for (int i = 0; i < Parts.Length; i++)
        {
            float seen = track == null ? 0f : share * (i switch { 0 => track.DanceShare, 1 => track.LipShare, 2 => track.StageShare, _ => track.GuessShare });
            var b = _switches[i];
            bool off = seen <= 0f, on = (use & Parts[i].Part) != 0;
            // the preview asks nobody; else a cue's: the operator's (offline this game is the server)
            string? why = off ? "The song has nothing for this." : Preview != null || _mayCue || !NetLink.Online(this) && !Guest ? null : Refusal(Need.Cue);
            if (b.Disabled != (why != null)) UiKit.Usable(b, why == null);
            if (RealClock.Now - _askedAt[i] > AskHold || off) Lit(b, on && !off);
            Put(b, b.ButtonPressed ? "On" : "Off");
            Put(_partInfo[i], i == 3 && track != null ? off ? "This track has none." : FormattableString.Invariant($"Made up for {seen * 100:F0}% more of the song")
                : track == null ? "Default only: no track for this song."
                : off ? "Default only: not seen in the video."
                : seen < 0.01f ? "Seen in under 1% of the song"
                : FormattableString.Invariant($"Seen in {seen * 100:F0}% of the song"));
        }
    }
}
