using System.Linq;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The Songs tab's "New song" (#3000): a YouTube link or an audio file of this computer goes into the server's library, at the end of the set
/// and to the video tracker when ticked. It sends <c>/concert song new</c>; a file is uploaded and virus-scanned as from the phone's CD app
/// (<see cref="CdUpload"/>). The bar shows the burner's, the upload's and the tracker's own lines (<see cref="CdLibrary.BurnStatus"/>).
/// </summary>
public partial class ConcertDeskUi
{
    private LineEdit _newLink = null!, _newVideos = null!;
    private Button _newToggle = null!, _newToSet = null!, _newTrack = null!;
    private Control _newState = null!;
    private Label _newStatus = null!;
    private ProgressBar _newBar = null!;
    private FileDialog? _songPicker;
    private CdLibrary? _followed;

    /// <summary>What the "New song" line says (checks).</summary>
    internal string NewSongStatus => _newStatus.Text;

    /// <summary>"New song" in <paramref name="head"/>; its form and the burner's line under the head, in <paramref name="col"/>.</summary>
    private void BuildNewSong(Container head, VBoxContainer col)
    {
        _newToggle = Btn(head, "new_song", "New song", "Add a song to the server from a YouTube link or an audio file.", "/concert song new <link> [set] [track [links]]", () => { }, toggle: true);
        _newToggle.Icon = Icons.Plus;
        _newToggle.SizeFlagsHorizontal = Control.SizeFlags.Fill;

        var form = UiKit.VBox(8);
        var card = UiKit.Card(form, 0.6f, 8);
        card.Visible = false;
        col.AddChild(card);
        _newToggle.Toggled += on => card.Visible = on;

        var from = UiKit.HBox(8);
        form.AddChild(from);
        _newLink = Field(from, "new_link", "Paste a YouTube link");
        _newLink.TextSubmitted += _ => AddNewSong();
        // no keyboard in the hands of a pad or a VR player: the link comes from the clipboard
        Btn(from, "new_paste", "Paste", "Put the link you copied in the field.", null, () => _newLink.Text = FirstLine(DisplayServer.ClipboardGet()))
            .SizeFlagsHorizontal = Control.SizeFlags.Fill;
        Btn(from, "new_file", "File…", $"A song of this computer ({string.Join(" ", CdUpload.Extensions)}, up to {CdUpload.MaxBytes / (1024 * 1024)} MB). The server checks it for viruses first.", null, PickSong)
            .SizeFlagsHorizontal = Control.SizeFlags.Fill;

        var how = new HFlowContainer();
        how.AddThemeConstantOverride("h_separation", 8);
        how.AddThemeConstantOverride("v_separation", 8);
        form.AddChild(how);
        _newTrack = Btn(how, "new_track", "Track dance and lips", "The server also reads the singer's dance, lips and place from the video. It takes a few minutes; then switch them on in Setup, Singer's moves.", null, () => { }, toggle: true);
        _newTrack.Icon = Icons.Dance;
        _newTrack.Toggled += on => _newVideos.Visible = on;
        _newToSet = Btn(how, "new_to_set", "Add to the set", "Once it is burnt it plays at the end of this show's set. Off: it only goes into the server's library, for any show or radio.", null, () => { }, toggle: true);
        _newToSet.ButtonPressed = true;
        Gate(_newToSet, Need.Songs);
        var add = UiKit.Button("Add", primary: true);
        add.Name = "new_add";
        add.TooltipText = Tip("Send it to the server, which burns it into its library. Several can wait in line.", "/concert song new <link> [set] [track [links]]");
        add.CustomMinimumSize = new Vector2(64, UiKit.Touch(44, 48));
        add.Pressed += AddNewSong;
        how.AddChild(add);
        foreach (var b in new[] { _newTrack, _newToSet }) b.SizeFlagsHorizontal = Control.SizeFlags.Fill;

        _newVideos = Field(form, "new_videos", "Other videos to track, such as a live clip (optional)");
        _newVideos.Visible = false;
        form.AddChild(UiKit.Text("Songs added here stay on the server for everyone.", UiTheme.FontSmall, UiTheme.TextFaint, wrap: true));

        var state = UiKit.HBox(8);
        _newState = state;
        state.Visible = false;
        col.AddChild(state);
        _newBar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0, ShowPercentage = false, Visible = false, CustomMinimumSize = new Vector2(96, 8), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        _newBar.AddThemeStyleboxOverride("background", UiTheme.Flat(new Color(1, 1, 1, 0.08f), 3, 0, 0));
        _newBar.AddThemeStyleboxOverride("fill", UiTheme.Flat(UiTheme.Amber, 3, 0, 0));
        state.AddChild(_newBar);
        _newStatus = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        _newStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        state.AddChild(_newStatus);
    }

    private static LineEdit Field(Container to, string name, string placeholder)
    {
        var f = new LineEdit { Name = name, PlaceholderText = placeholder, MaxLength = 1000, ClearButtonEnabled = true, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(96, UiKit.Touch(44, 48)), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        to.AddChild(f);
        return f;
    }

    internal static string FirstLine(string text) => text.Trim().Split('\n')[0].Trim();

    private void Say(string text, Color color, float bar = -1f)
    {
        _newState.Visible = true;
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
        var ask = new NewSong(upload ? NewSong.Upload : file ? source : SongLink.Short(source), _newToSet.ButtonPressed && !_newToSet.Disabled, _newTrack.ButtonPressed, videos);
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
