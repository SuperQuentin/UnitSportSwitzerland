using System.Linq;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The tracking page of a song of the set (#3126), in place of the library: what its job is at, one button (Start tracking,
/// Stop, Track again), Remove tracking apart, and two views, <b>Moves</b> (<see cref="MotionView"/> and a timeline; a song
/// that is not playing is previewed here, for this player only and without sound) and <b>Videos</b> (a draft list per song,
/// sent by the button). The words and the rules are <see cref="TrackPage"/>'s (docs/notes/concert/desk-tracking.md).
/// </summary>
public partial class ConcertDeskUi
{
    private const int PercentWidth = 56;

    private VBoxContainer _track = null!, _trackTop = null!, _trackBody = null!, _movesView = null!, _videosView = null!, _videoRows = null!;
    private HBoxContainer _trackViews = null!;
    private ScrollContainer _trackScroll = null!;
    private Label _tpSong = null!, _tpState = null!, _tpLine = null!, _tpReply = null!, _tpFetch = null!, _videosHead = null!, _videosNote = null!;
    private ProgressBar _tpBar = null!;
    private Button _tpBack = null!, _tpMain = null!, _tpRemove = null!, _tpMoves = null!, _tpVideos = null!, _tpPlay = null!, _tpPaste = null!, _tpAdd = null!;
    private LineEdit _tpLink = null!;
    private MotionView _motion = null!;
    private MotionStrip _strip = null!;
    private Modal? _confirm;

    /// <summary>The song whose page is open (0: none), and which of its two views.</summary>
    private int _trackCd;
    private bool _onMoves, _trackedSeen;
    /// <summary>The player's list for a song, while it differs from the server's; kept while the desk is open.</summary>
    private readonly Dictionary<int, List<string>> _drafts = new();
    private IReadOnlyList<TrackVideo>? _serverList;
    private readonly List<string> _serverUrls = new();
    private string? _trackWhy, _trackLock, _addRefusal;
    private int _videosKey;
    /// <summary>The silent preview of a song that is not playing: where it stood at <see cref="_previewAt"/>, and whether it runs.</summary>
    private double _previewFrom, _previewAt;
    private bool _previewOn;
    private float _trackLength;

    /// <summary>For <c>--concertdeskcheck</c>: a CD or a job shown in place of the real one.</summary>
    internal Func<CdInfo, CdInfo>? FakeCd;
    internal Func<int, TrackJob?>? FakeJob;
    internal int TrackOpen => _trackCd;
    internal MotionView Motion => _motion;
    internal MotionStrip Strip => _strip;

    private TrackJob? JobOf(int cd) => FakeJob != null ? FakeJob(cd) : ConcertService.Instance?.TrackOf(cd);

    private CdInfo? CdOf(int cd) => CdLibrary.Instance?.Find(cd) is { } found ? FakeCd?.Invoke(found) ?? found : null;

    /// <summary>A server's chat line is bounded; this game on its own takes the whole list.</summary>
    private int MaxLine => NetLink.Online(this) ? ChatManager.MaxMessageLength : int.MaxValue;

    private void BuildTrack(VBoxContainer column)
    {
        _track = UiKit.VBox(8);
        _track.Name = "track_page";
        _track.Visible = false;
        _track.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        column.AddChild(_track);

        var head = UiKit.HBox(8);
        _track.AddChild(head);
        _tpBack = UiKit.IconButton(Icons.Back, InputHints.Format("Back to the library ({ui_cancel})", InputDevice.KeyboardMouse), UiKit.Touch(44, 48));
        _tpBack.Name = "track_back";
        _tpBack.Pressed += () => CloseTrack(focus: true);
        head.AddChild(_tpBack);
        var names = UiKit.VBox(0);
        names.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(names);
        _tpSong = Clipped(Heading(""));
        names.AddChild(_tpSong);
        names.AddChild(Clipped(UiKit.Text("Dance and lips from real videos", UiTheme.FontSmall, UiTheme.TextDim)));

        // the status, its button and the views' switch stay in sight and only the view under them scrolls (one column: all of it, NarrowTrack)
        _trackTop = UiKit.VBox(8);
        _track.AddChild(_trackTop);
        var card = new PanelContainer();
        card.AddThemeStyleboxOverride("panel", UiKit.Box(new Color(1, 1, 1, 0.045f)));
        _trackTop.AddChild(card);
        var inside = UiKit.VBox(8);
        card.AddChild(UiKit.Margin(inside, 4, 8, 4, 8));
        var line = new HFlowContainer();
        line.AddThemeConstantOverride("h_separation", 8);
        line.AddThemeConstantOverride("v_separation", 8);
        inside.AddChild(line);
        var words = UiKit.VBox(0);
        words.CustomMinimumSize = new Vector2(200, 0);
        words.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        line.AddChild(words);
        _tpState = UiKit.Text("", UiTheme.FontBody + 3, bold: true);
        _tpState.Name = "track_state";
        words.AddChild(_tpState);
        _tpLine = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        _tpLine.Name = "track_line";
        words.AddChild(_tpLine);
        _tpMain = UiKit.Button("", primary: true, minWidth: 120);
        _tpMain.Name = "track_main";
        _tpMain.CustomMinimumSize = new Vector2(120, UiKit.Touch(44, 48));
        _tpMain.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _tpMain.TooltipText = Tip("Track this song from its videos, or stop that.", "/concert track [stop] #<cd> <links>");
        _tpMain.Pressed += PressMain;
        line.AddChild(_tpMain);
        _tpRemove = Btn(line, "track_remove", "Remove tracking", "Take the tracked performance off this song: the game's own moves play.", "/concert track off #<cd>", AskRemove);
        _tpRemove.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _tpRemove.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _tpBar = new ProgressBar { Name = "track_bar", MinValue = 0, MaxValue = 100, Step = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8), MouseFilter = Control.MouseFilterEnum.Ignore };
        _tpBar.AddThemeStyleboxOverride("background", UiTheme.Flat(new Color(1, 1, 1, 0.08f), 3, 0, 0));
        _tpBar.AddThemeStyleboxOverride("fill", UiTheme.Flat(UiTheme.Amber, 3, 0, 0));
        inside.AddChild(_tpBar);
        _tpReply = UiKit.Text("", UiTheme.FontSmall, UiTheme.Warn, wrap: true);
        inside.AddChild(_tpReply);
        Gate(_tpMain, Need.None, () => _trackWhy);
        Gate(_tpRemove, Need.None, () => _maySongs ? null : "Only who runs the show or an admin removes a tracked performance.");

        _trackViews = UiKit.HBox(8);
        _trackTop.AddChild(_trackViews);
        _tpMoves = Btn(_trackViews, "track_moves", "Moves", "What the videos gave, live.", null, () => ShowView(moves: true), toggle: true);
        _tpVideos = Btn(_trackViews, "track_videos", "Videos", "The videos the song is tracked from.", null, () => ShowView(moves: false), toggle: true);

        (_trackScroll, var body) = List(_track, "track_scroll");
        body.AddThemeConstantOverride("separation", 8);
        _trackBody = body;
        _movesView = UiKit.VBox(8);
        body.AddChild(_movesView);
        _tpFetch = UiKit.Text("The moves are being fetched from the server; they show here by themselves.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        _movesView.AddChild(_tpFetch);
        _motion = new MotionView { Name = "motion_view", Clock = PageTime, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _movesView.AddChild(_motion);
        var timeline = UiKit.HBox(8);
        _movesView.AddChild(timeline);
        _tpPlay = UiKit.IconKey("track_play", Icons.Play, "Preview the moves: only you see it, without sound. Nothing changes on the stage.");
        _tpPlay.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        _tpPlay.Pressed += TogglePreview;
        timeline.AddChild(_tpPlay);
        _strip = new MotionStrip { Name = "motion_strip", Clock = PageTime, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        timeline.AddChild(_strip);
        _strip.Picked += t =>
        {
            (_previewFrom, _previewAt) = (t, RealClock.Now);
            _statusAt = 0;
        };

        _videosView = UiKit.VBox(8);
        body.AddChild(_videosView);
        _videosHead = Heading("");
        _videosView.AddChild(_videosHead);
        _videoRows = UiKit.VBox(4);
        _videosView.AddChild(_videoRows);
        var add = UiKit.HBox(8);
        _videosView.AddChild(add);
        _tpLink = Field(add, "track_link", "Paste a YouTube link");
        _tpLink.TextSubmitted += _ => AddVideo();
        _tpPaste = Btn(add, "track_paste", "Paste", "Put the link you copied in the field.", null, () => _tpLink.Text = FirstLine(DisplayServer.ClipboardGet()));
        _tpAdd = Btn(add, "track_add", "Add video", "Add it to this song's list; Start tracking sends the list.", null, AddVideo);
        _tpPaste.SizeFlagsHorizontal = _tpAdd.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        Gate(_tpPaste, Need.None, () => _trackLock);
        Gate(_tpAdd, Need.None, () => _trackLock);
        _videosNote = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        _videosNote.Name = "track_note";
        _videosView.AddChild(_videosNote);
    }

    /// <summary>One column is short (the music bar stacks under it): the status scrolls with the view.</summary>
    private void NarrowTrack()
    {
        _trackTop.Reparent(_narrow ? _trackBody : _track, false);
        _trackTop.GetParent().MoveChild(_trackTop, _narrow ? 0 : 1);
    }

    private void ToggleTrack(int cd)
    {
        if (_trackCd == cd) CloseTrack(focus: true);
        else OpenTrack(cd);
    }

    /// <summary>A song's tracking page in place of the library: on Moves for a tracked song, on Videos otherwise.</summary>
    private void OpenTrack(int cd)
    {
        if (CdOf(cd) is not { } info) return;
        _trackCd = cd;
        _previewOn = false;
        _previewFrom = 0;
        _onMoves = _trackedSeen = info.Motion != null;
        _serverList = null;
        _serverUrls.Clear();
        _videosKey = 0;
        _trackScroll.ScrollVertical = 0;
        _addRefusal = null;
        _tpLink.Text = "";
        _tpReply.Text = "";
        _library.Visible = false;
        _track.Visible = true;
        if (_narrow) ShowSide(set: false);
        OpenSong(cd);
        Refresh();
        Callable.From(() =>
        {
            if (IsInstanceValid(this) && _trackCd == cd) (_tpMain.Disabled ? _tpBack : _tpMain).GrabFocus();
        }).CallDeferred();
    }

    /// <summary>Back to the library; with <paramref name="focus"/> the focus goes to the song's Tracking button in the set.</summary>
    private void CloseTrack(bool focus)
    {
        if (_trackCd == 0) return;
        int cd = _trackCd;
        bool held = _track.GetViewport()?.GuiGetFocusOwner() is { } f && _track.IsAncestorOf(f);
        _trackCd = 0;
        _previewOn = false;
        _track.Visible = false;
        _library.Visible = true;
        foreach (var r in _setList) r.Track.SetPressedNoSignal(false);
        var row = _setList.FirstOrDefault(r => r.Cd == cd);
        if (focus && row != null)
        {
            if (_narrow) ShowSide(set: true);
            OpenSong(cd);
            row.Track.GrabFocus();
        }
        else if (held) Callable.From(FocusPage).CallDeferred();
    }

    /// <summary>The desk opens or closes: no page, no drafts, no question left open.</summary>
    private void ResetTrack()
    {
        if (_confirm != null && IsInstanceValid(_confirm) && Modal.Current == _confirm) _confirm.CloseModal();
        _confirm = null;
        CloseTrack(focus: false);
        _drafts.Clear();
    }

    private void ShowView(bool moves)
    {
        _onMoves = moves;
        _trackScroll.ScrollVertical = 0;
        Refresh();
    }

    private bool PagePlaying => _rig != null && IsInstanceValid(_rig) && _rig.IsInsideTree() && _rig.Music.Song?.Id == _trackCd;

    /// <summary>The moment the picture shows: the song as heard when it plays, else the silent preview's. Every frame while shown.</summary>
    private double PageTime()
    {
        if (_trackCd == 0) return -1;
        if (PagePlaying) return _rig!.HeardSongTime();
        return _previewOn ? Math.Min(_trackLength, _previewFrom + RealClock.Now - _previewAt) : _previewFrom;
    }

    private void TogglePreview()
    {
        double at = PageTime();
        _previewOn = !_previewOn;
        (_previewFrom, _previewAt) = (at >= _trackLength ? 0 : at, RealClock.Now);
        _statusAt = 0;
    }

    /// <summary>The list shown: the player's, else the server's.</summary>
    private IReadOnlyList<string> Videos => _drafts.TryGetValue(_trackCd, out var draft) ? draft : _serverUrls;

    private void PressMain()
    {
        if (_trackCd == 0) return;
        if (TrackPage.Running(JobOf(_trackCd))) Send(FormattableString.Invariant($"/concert track stop #{_trackCd}"));
        else Send(TrackPage.Command(_trackCd, Videos));
    }

    private void AskRemove()
    {
        int cd = _trackCd;
        _confirm = Modal.Confirm(_root, "Remove tracking?", $"\"{_tpSong.Text}\" goes back to the game's own moves. To get them back it has to be tracked again.",
            "Remove", () => Send(FormattableString.Invariant($"/concert track off #{cd}")), danger: true, cancelText: "Keep");
    }

    /// <summary>Alone, the whole line goes to this game's server, however long, and its answer shows on the page.</summary>
    private void Send(string command)
    {
        if (Captured == null && !NetLink.Online(this) && ConcertService.Instance is { } svc)
        {
            string reply = svc.LocalCommand(command["/concert ".Length..]);
            _tpReply.Text = reply;
            _statusAt = 0;
        }
        else Run(command);
    }

    private void AddVideo()
    {
        if (_trackCd == 0 || _trackLock != null) return;
        var list = Videos.ToList();
        _addRefusal = TrackPage.AddRefusal(_tpLink.Text, _trackCd, list, MaxLine, out string url);
        if (_addRefusal == null)
        {
            list.Add(url);
            _drafts[_trackCd] = list;
            _tpLink.Text = "";
        }
        Refresh();
    }

    private void RemoveVideo(int index)
    {
        var list = Videos.ToList();
        if (index >= list.Count) return;
        list.RemoveAt(index);
        _drafts[_trackCd] = list;
        _addRefusal = null;
        Refresh();
        // to the next one's button, else the field
        Callable.From(() =>
        {
            if (!IsInstanceValid(this) || _trackCd == 0) return;
            (_videoRows.FindChild($"video_remove_{Math.Min(index, list.Count - 1)}", true, false) as Control ?? _tpLink).GrabFocus();
        }).CallDeferred();
    }

    /// <summary>The percent, or "waiting", on the rows of the set while their songs are tracked.</summary>
    private void RefreshRowTracks()
    {
        for (int i = 0; i < _setList.Count; i++)
        {
            var r = _setList[i];
            var job = JobOf(r.Cd);
            int shown = job?.State switch { TrackState.Waiting => -1, TrackState.Tracking => job.Value.Percent, _ => -2 };
            if (shown == r.Shown) continue;
            bool moved = shown == -2 != (r.Shown == -2);
            r.Shown = shown;
            r.Percent.Text = TrackPage.Row(job);
            if (!moved) continue;
            r.Percent.Visible = shown != -2;
            r.Details.OffsetLeft = -SongBadges.RowDetails - 8 - (shown == -2 ? 0 : PercentWidth + 8);
            Paint(i, i == _playingRow);
        }
    }

    /// <summary>The open page, four times a second: text only on change, the list of videos only when it changed.</summary>
    private void RefreshTrack()
    {
        if (_trackCd == 0) return;
        SetRow? row = null;
        foreach (var r in _setList)
            if (r.Cd == _trackCd) row = r;
        // out of the set or the library: nothing left to track
        if (row == null || CdOf(_trackCd) is not { } cd)
        {
            CloseTrack(focus: false);
            return;
        }
        row.Track.SetPressedNoSignal(true);
        var job = JobOf(_trackCd);
        bool tracked = cd.Motion != null, running = TrackPage.Running(job);
        _trackLength = cd.Duration;

        if (!ReferenceEquals(cd.Videos, _serverList))
        {
            _serverList = cd.Videos;
            _serverUrls.Clear();
            if (cd.Videos != null)
                foreach (var v in cd.Videos) _serverUrls.Add(v.Url);
        }
        // a run that ended with the player's list made it the server's: follow the server again
        if (_drafts.TryGetValue(_trackCd, out var draft) && TrackPage.Same(draft, cd.Videos)) _drafts.Remove(_trackCd);
        var videos = Videos;

        Put(_tpSong, cd.Title);
        _tpSong.TooltipText = cd.Title;
        Put(_tpState, TrackPage.Title(job, tracked));
        _trackWhy = TrackPage.Refusal(job, tracked, videos, cd.Videos, _maySongs, _trackCd, MaxLine);
        // why the button is grey is said on the page too, not only in its tooltip
        string line = TrackPage.Line(job, tracked, cd.Videos);
        Put(_tpLine, running || _trackWhy == null ? line : $"{line} {_trackWhy}");
        var key = TrackPage.Main(job, tracked);
        Put(_tpMain, TrackPage.Label(key));
        var look = key == TrackKey.Stop ? Plain : Primary;
        if (_tpMain.ThemeTypeVariation != look) _tpMain.ThemeTypeVariation = look;
        _tpRemove.Visible = tracked;
        _tpBar.Visible = job?.State == TrackState.Tracking;
        if (_tpBar.Visible) _tpBar.Value = job!.Value.Percent;
        if (job != null) _tpReply.Text = "";
        _tpReply.Visible = _tpReply.Text.Length > 0;

        if (tracked != _trackedSeen) _onMoves = (_trackedSeen = tracked) && _onMoves;
        _trackViews.Visible = tracked;
        bool moves = tracked && _onMoves;
        _tpMoves.SetPressedNoSignal(moves);
        _tpVideos.SetPressedNoSignal(!moves);
        Put(_tpVideos, videos.Count == 0 ? "Videos" : $"Videos · {videos.Count}");
        _movesView.Visible = moves;
        _videosView.Visible = !moves;
        if (moves) RefreshMoves(cd);

        _trackLock = running ? "Stop it to change the videos." : null;
        if (_tpLink.Editable == running)
        {
            _tpLink.Editable = !running;
            _tpLink.FocusMode = running ? Control.FocusModeEnum.None : Control.FocusModeEnum.All;
        }
        RefreshVideos(cd, videos, running, tracked);
        Put(_videosNote, _addRefusal ?? "Each video fills in what the others do not show: another camera, a live version. "
            + (running ? "Stop it to change the videos." : "It takes a few minutes a video."));
        var tint = _addRefusal != null ? Warned : Quiet;
        if (_videosNote.ThemeTypeVariation != tint) _videosNote.ThemeTypeVariation = tint;
    }

    private static readonly StringName Plain = "", Primary = UnitSport.Ui.Skins.SkinTheme.Primary!, Warned = UiKit.Variation(UiTheme.Warn)!, Quiet = UiKit.Variation(UiTheme.TextDim)!;

    private void RefreshMoves(CdInfo cd)
    {
        var track = ConcertMotion.For(cd);
        var use = Preview?.Use ?? (Stadium >= 0 ? ConcertMotion.UseAt(Stadium) : MotionUse.None);
        _tpFetch.Visible = track == null;
        _motion.Visible = track != null;
        // the picture takes what the timeline under it leaves of a short window
        var size = new Vector2(0, Mathf.Clamp(_trackScroll.Size.Y - _strip.CustomMinimumSize.Y - 8, 150, 268));
        if (_motion.CustomMinimumSize != size) _motion.CustomMinimumSize = size;
        _motion.Show(track, use);
        _strip.Show(track, cd.Duration);
        bool playing = PagePlaying;
        _strip.CanPick = !playing;
        _tpPlay.Visible = !playing;
        if (playing)
        {
            _previewOn = false;
            _strip.Note = "";
            return;
        }
        double t = PageTime();
        if (_previewOn && t >= cd.Duration) (_previewOn, _previewFrom) = (false, cd.Duration);
        var icon = _previewOn ? Icons.Pause : Icons.Play;
        if (_tpPlay.Icon != icon) _tpPlay.Icon = icon;
        _strip.Note = $"{Clock(t)} · preview, no sound";
    }

    private void RefreshVideos(CdInfo cd, IReadOnlyList<string> videos, bool running, bool tracked)
    {
        var hash = new HashCode();
        hash.Add(cd.Id);
        hash.Add(running);
        hash.Add(tracked);
        for (int i = 0; i < videos.Count; i++)
        {
            hash.Add(videos[i]);
            hash.Add(Heard(cd, videos[i]));
        }
        int key = hash.ToHashCode();
        if (key == _videosKey) return;
        _videosKey = key;
        Put(_videosHead, $"Videos · {videos.Count} of {CdLimits.TrackInputs}");
        foreach (var child in _videoRows.GetChildren()) { _videoRows.RemoveChild(child); child.QueueFree(); }
        for (int i = 0; i < videos.Count; i++)
        {
            string url = videos[i];
            var heard = Heard(cd, url);
            var box = new PanelContainer();
            box.AddThemeStyleboxOverride("panel", UiKit.Box(new Color(1, 1, 1, 0.045f)));
            var line = UiKit.HBox(8);
            box.AddChild(line);
            line.AddChild(new TextureRect { Texture = Icons.Camera, Modulate = UiTheme.TextDim, StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = Control.MouseFilterEnum.Ignore });
            var words = UiKit.VBox(0);
            words.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            words.Alignment = BoxContainer.AlignmentMode.Center;
            line.AddChild(words);
            string shortUrl = url.StartsWith("https://", StringComparison.Ordinal) ? url["https://".Length..] : url;
            bool titled = heard?.Title is { Length: > 0 };
            var title = Clipped(UiKit.Text(titled ? heard!.Title : shortUrl));
            title.TooltipText = url;
            words.AddChild(title);
            // used or not is said of the videos the performance was made from
            bool left = !running && tracked && heard is { Used: false };
            string under = running ? titled ? shortUrl : ""
                : heard == null ? "Not tracked yet"
                : left ? heard.Why.Length > 0 ? $"Not used: {heard.Why}" : "Not used"
                : tracked ? "Used" : titled ? shortUrl : "";
            if (under.Length > 0)
            {
                var sub = Clipped(UiKit.Text(under, UiTheme.FontSmall, left ? UiTheme.Warn : UiTheme.TextDim));
                sub.TooltipText = under;
                words.AddChild(sub);
            }
            int index = i;
            var remove = UiKit.IconButton(Icons.Close, running ? "Stop it to change the videos." : "Take this video off the list.", UiKit.Touch(44, 48));
            remove.Name = $"video_remove_{i}";
            UiKit.Usable(remove, !running);
            remove.Pressed += () => RemoveVideo(index);
            line.AddChild(remove);
            _videoRows.AddChild(box);
        }
        if (videos.Count == 0)
            _videoRows.AddChild(UiKit.Text("No videos yet: paste the link of one of this song.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
    }

    /// <summary>What the last run made of a video, or null: it was not in it.</summary>
    private static TrackVideo? Heard(CdInfo cd, string url)
    {
        if (cd.Videos != null)
            foreach (var v in cd.Videos)
                if (v.Url == url) return v;
        return null;
    }
}
