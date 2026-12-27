using System.Linq;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The Music tab's "New song" (#3000): a YouTube link or an audio file of this computer goes into the server's library, at the end of the set
/// and to the video tracker when ticked. It sends <c>/concert song new</c>; a file is uploaded and virus-scanned as from the phone's CD app
/// (<see cref="CdUpload"/>). The bar shows the burner's, the upload's and the tracker's own lines (<see cref="CdLibrary.BurnStatus"/>).
/// </summary>
public partial class ConcertDeskUi
{
    private LineEdit _newLink = null!, _newVideos = null!;
    private CheckBox _newToSet = null!, _newTrack = null!;
    private Button _newAdd = null!;
    private Label _newStatus = null!;
    private ProgressBar _newBar = null!;
    private FileDialog? _songPicker;
    private CdLibrary? _followed;

    /// <summary>What the "New song" line says (checks).</summary>
    internal string NewSongStatus => _newStatus.Text;

    private void BuildNewSong(VBoxContainer col)
    {
        Section(col, "New song for the server");
        var from = UiKit.HBox(8);
        from.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        col.AddChild(from);
        _newLink = Field(from, "new_link", "YouTube link, or pick a file");
        _newLink.TextSubmitted += _ => AddNewSong();
        // no keyboard in the hands of a pad or a VR player: the link comes from the clipboard
        Btn(from, "Paste", "Put the link you copied in the field.", null, () => _newLink.Text = FirstLine(DisplayServer.ClipboardGet()), marker: false).Name = "new_paste";
        Btn(from, "File…", $"A song of this computer ({string.Join(" ", CdUpload.Extensions)}, up to {CdUpload.MaxBytes / (1024 * 1024)} MB). The server checks it for viruses first.", null, PickSong, marker: false).Name = "new_file";

        var how = Flow(col);
        _newToSet = Tick(how, "new_to_set", "Add to the set", "Once it is burnt it plays at the end of this show's set. Off: it only goes into the server's library, for any show or radio.", true);
        _newTrack = Tick(how, "new_track", "Track the performance", "The server also reads the singer's dance, lips and place from the video. It takes a few minutes; then switch them on in the Tracking tab.", false);
        _newTrack.Toggled += on => _newVideos.Editable = on;
        _newAdd = Btn(how, "Add song", "Send it to the server, which burns it into its library. Several can wait in line.", "/concert song new <link> [set] [track [links]]", AddNewSong);
        _newAdd.Name = "new_add";

        _newVideos = Field(col, "new_videos", "Other videos to track, such as a live clip (optional: else the song's own video)");
        _newVideos.Editable = false;

        var state = UiKit.HBox(10);
        col.AddChild(state);
        _newBar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0, ShowPercentage = false, Visible = false, CustomMinimumSize = new Vector2(140, 6), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        _newBar.AddThemeStyleboxOverride("background", UiTheme.Flat(new Color(1, 1, 1, 0.08f), 3, 0, 0));
        _newBar.AddThemeStyleboxOverride("fill", UiTheme.Flat(UiTheme.Amber, 3, 0, 0));
        state.AddChild(_newBar);
        _newStatus = Text(state, "", UiTheme.FontSmall, UiTheme.TextDim);
        _newStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _newStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        NewSongIdle();
    }

    private static LineEdit Field(Container to, string name, string placeholder)
    {
        var f = new LineEdit { Name = name, PlaceholderText = placeholder, MaxLength = 1000, ClearButtonEnabled = true, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(240, 36), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        to.AddChild(f);
        return f;
    }

    private CheckBox Tick(Container to, string name, string text, string what, bool on)
    {
        var pair = UiKit.HBox(3);
        var b = new CheckBox { Name = name, Text = text, ButtonPressed = on, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 36) };
        b.FocusEntered += () => { if (InputHints.Pad || XR.XrSession.Active) ShowBubble(b, what); };
        b.FocusExited += () => HideBubble(b, force: true);
        pair.AddChild(b);
        pair.AddChild(Marker(what));
        to.AddChild(pair);
        return b;
    }

    internal static string FirstLine(string text) => text.Trim().Split('\n')[0].Trim();

    private void NewSongIdle() => Say("Songs added here stay on the server for everyone.", UiTheme.TextFaint);

    private void Say(string text, Color color, float bar = -1f)
    {
        Put(_newStatus, text);
        _newStatus.AddThemeColorOverride("font_color", color);
        _newBar.Visible = bar >= 0f;
        if (bar >= 0f) _newBar.Value = bar;
    }

    private void PickSong()
    {
        if (_songPicker == null)
        {
            _songPicker = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Title = "A song for the server",
                Filters = new[] { string.Join(", ", CdUpload.Extensions.Select(e => "*" + e)) + " ; Audio" },
            };
            _songPicker.FileSelected += path => _newLink.Text = path;
            AddChild(_songPicker);
        }
        _songPicker.PopupCentered(new Vector2I(760, 520));
    }

    /// <summary>Checks what is in the fields, then asks the server; the fields keep their text when it cannot be asked.</summary>
    private void AddNewSong()
    {
        string source = FirstLine(_newLink.Text).Trim('"');
        if (source.Length == 0) { Say("Paste a YouTube link or pick a file first.", UiTheme.Warn); return; }
        if (CdLibrary.Instance is not { } cds) { Say("There are no CDs here.", UiTheme.Warn); return; }
        bool file = CdUploadRules.AudioFile(source) && File.Exists(source);
        bool upload = file && !cds.OwnsFiles;
        var videos = _newTrack.ButtonPressed ? _newVideos.Text.Split(new[] { ' ', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(SongLink.Short).ToArray() : Array.Empty<string>();
        var ask = new NewSong(upload ? NewSong.Upload : file ? source : SongLink.Short(source), _newToSet.ButtonPressed, _newTrack.ButtonPressed, videos);
        if (ask.Fault(cds.OwnsFiles ? File.Exists : null) is { } fault) { Say(fault, UiTheme.Warn); return; }
        if (upload && CdUpload.Instance is not { Sending: false }) { Say("A file is still on its way to the server; wait for it.", UiTheme.Warn); return; }
        string line = "/concert song new " + ask.Words();
        FollowLibrary();
        if (cds.OwnsFiles)
        {
            // this game is the server: a file's path may be longer than a chat line
            string reply = ConcertService.Instance?.LocalCommand(line["/concert ".Length..]) ?? "Concerts are not running.";
            Say(reply, reply.StartsWith("New song", StringComparison.Ordinal) ? UiTheme.Text : UiTheme.Warn);
            if (!reply.StartsWith("New song", StringComparison.Ordinal)) return;
        }
        else
        {
            if (line.Length > ChatManager.MaxMessageLength) { Say("Too many video links for one song.", UiTheme.Warn); return; }
            Say("Asking the server… it answers in the chat.", UiTheme.TextDim);
            Run(line);
            if (upload) CdUpload.Instance?.Send(source);
        }
        _newLink.Text = "";
        _newVideos.Text = "";
    }

    /// <summary>The library of the world played now, whose lines the bar shows.</summary>
    private void FollowLibrary()
    {
        if (_followed == CdLibrary.Instance) return;
        Unfollow();
        _followed = CdLibrary.Instance;
        if (_followed != null) _followed.BurnStatus += OnSongStatus;
    }

    private void Unfollow()
    {
        if (_followed != null && IsInstanceValid(_followed)) _followed.BurnStatus -= OnSongStatus;
        _followed = null;
    }

    private void OnSongStatus(string line)
    {
        var (kind, share) = BurnProgress.Of(line);
        switch (kind)
        {
            case BurnProgress.Kind.Working or BurnProgress.Kind.Tracking: Say(line, UiTheme.Text, share); break;
            case BurnProgress.Kind.Done or BurnProgress.Kind.Tracked: Say(line, UiTheme.Good); break;
            default: Say(line, UiTheme.Warn); break;
        }
    }
}
