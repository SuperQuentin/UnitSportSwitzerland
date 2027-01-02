using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The desk's Setup tab (#3126): a list of sections on the left, one page on the right. The show (host, new, give back),
/// the singer's moves (<c>.Tracking.cs</c>), the stage rig (MVR), lighting programs (Art-Net, sACN, OSC, the patch), video
/// out (NDI, the recordings) and timing (tempo, the beat window).
/// </summary>
public partial class ConcertDeskUi
{
    private static readonly (string Id, string Title)[] Sections =
    {
        ("show", "The show"), ("moves", "Singer's moves"), ("rig", "Stage rig"), ("prog", "Lighting programs"), ("video", "Video out"), ("time", "Timing"),
    };

    private static string _lastSection = "show";

    private BoxContainer _setupColumns = null!;
    private HFlowContainer _sectionList = null!;
    private readonly List<(Button Tab, VBoxContainer Page)> _sections = new();

    private (Label Title, Label Hint) _showRow, _runRow, _rigUse, _rigImport, _bpmRow;
    private (Label Title, Label Hint) _artnetRow, _sacnRow, _oscRow;
    private Label _openedNote = null!, _beatLine = null!, _xchange = null!;
    private Button _release = null!, _artnet = null!, _sacn = null!, _osc = null!, _ndi = null!, _xchangeOn = null!, _building = null!;
    private OptionButton _rigFiles = null!, _offers = null!;
    private Control _commitRow = null!, _pullRow = null!;
    private readonly List<string> _offerIds = new();
    private string? _offersSeen;
    private bool _noRig = true, _importedRig, _noOffers = true;

    private void BuildSetup(VBoxContainer page)
    {
        _setupColumns = new BoxContainer();
        _setupColumns.AddThemeConstantOverride("separation", 16);
        _setupColumns.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        page.AddChild(_setupColumns);
        _sectionList = new HFlowContainer { CustomMinimumSize = new Vector2(240, 0) };
        _sectionList.AddThemeConstantOverride("h_separation", 4);
        _sectionList.AddThemeConstantOverride("v_separation", 4);
        _setupColumns.AddChild(_sectionList);
        var pages = UiKit.VBox(0);
        pages.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _setupColumns.AddChild(pages);

        foreach (var (id, title) in Sections)
        {
            var b = Btn(_sectionList, "sec_" + id, title, title, null, () => { ShowSetup(id); Refresh(); }, toggle: true);
            AlignLeft(b);
            b.CustomMinimumSize = new Vector2(240, UiKit.Touch(44, 48));
            b.TooltipText = "";
            var p = UiKit.VBox(8);
            p.Visible = false;
            pages.AddChild(p);
            p.AddChild(UiKit.Text(title, UiTheme.FontBody + 3, bold: true));
            _sections.Add((b, p));
        }
        BuildShow(SectionPage("show"));
        BuildTracking(SectionPage("moves"));
        BuildRig(SectionPage("rig"));
        BuildPrograms(SectionPage("prog"));
        BuildVideo(SectionPage("video"));
        BuildTiming(SectionPage("time"));
        ShowSetup(_lastSection);
    }

    private VBoxContainer SectionPage(string id) => _sections[Array.FindIndex(Sections, s => s.Id == id)].Page;

    private void ShowSetup(string id)
    {
        if (Array.FindIndex(Sections, s => s.Id == id) < 0) return;
        _lastSection = id;
        for (int i = 0; i < _sections.Count; i++)
        {
            bool on = Sections[i].Id == id;
            _sections[i].Page.Visible = on;
            Lit(_sections[i].Tab, on);
        }
        if (id == "rig" && IsOpen) RefreshRigs();
    }

    private void NarrowSetup()
    {
        _setupColumns.Vertical = _narrow;
        _sectionList.CustomMinimumSize = new Vector2(_narrow ? 0 : 240, 0);
        foreach (var (tab, _) in _sections) tab.CustomMinimumSize = new Vector2(_narrow ? 0 : 240, UiKit.Touch(44, 48));
    }

    /// <summary>A setting's row: a plain name and a line under it saying what it does, the controls at the right, a hairline above.</summary>
    private static (Label Title, Label Hint) Setting(VBoxContainer page, string title, string hint, params Control[] controls)
    {
        var row = UiKit.VBox(4);
        page.AddChild(row);
        row.AddChild(UiKit.Line());
        var line = UiKit.HBox(8);
        line.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));
        row.AddChild(line);
        var words = UiKit.VBox(0);
        words.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        words.Alignment = BoxContainer.AlignmentMode.Center;
        line.AddChild(words);
        var t = UiKit.Text(title, wrap: true);
        words.AddChild(t);
        var h = UiKit.Text(hint, UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        words.AddChild(h);
        foreach (var c in controls)
        {
            c.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            c.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(c);
        }
        return (t, h);
    }

    /// <summary>A setting's button, at least 96 px wide so a column of them lines up.</summary>
    private Button Action(string name, string text, string what, string? command, Action pressed, bool toggle = false)
    {
        var b = UiKit.Chip(name, text, Tip(what, command), UiTheme.FontBody, toggle);
        b.CustomMinimumSize = new Vector2(96, UiKit.Touch(44, 48));
        b.Pressed += pressed;
        return b;
    }

    private void BuildShow(VBoxContainer page)
    {
        var fresh = Action("new_show", "New random show", "Host a new random show here: a new artist, layout and rig.", "/concert host", () => Run("/concert host"));
        Gate(fresh, Need.Host, () => _held && !_mayCue ? "Somebody else runs this show." : null);
        _showRow = Setting(page, "", "", fresh);
        _release = Action("release", "Run this show", "Make this show yours to run, or give it back: it then plays itself again.", "/concert host <seed> | release",
            () => Run(_held ? "/concert release" : $"/concert host {_rig?.Event.Seed}"));
        Gate(_release, Need.None, () => _held ? _mayCue || _mayHost ? null : "Only who runs it, or an admin, gives it back." : Refusal(Need.Host));
        _runRow = Setting(page, "", "", _release);
        _openedNote = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextFaint, wrap: true);
        page.AddChild(_openedNote);
    }

    private void BuildRig(VBoxContainer page)
    {
        var own = Action("rig_off", "Use venue's rig", "Go back to the venue's own rig, leaving the imported one.", "/concert import off", () => Run("/concert import off"));
        Gate(own, Need.Cue, () => _importedRig ? null : "The venue's own rig is in use.");
        _rigUse = Setting(page, "", "An imported rig replaces it for this show", own);

        var folder = Action("rig_folder", "Open folder", "Open the rig folder on this machine (user://concert/mvr).", null, () =>
        {
            RefreshRigs();
            OS.ShellShowInFileManager(ConcertMvrTool.FolderPath);
        });
        _rigFiles = new OptionButton { Name = "rig_files", FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(200, UiKit.Touch(44, 48)), FitToLongestItem = false, ClipText = true };
        var import = Action("rig_import", "Import", "Use the picked .mvr file as this set's rig (the server checks it).", "/concert import <file> [venue]", () =>
        {
            if (_rigFiles.Selected >= 0 && !_noRig)
                Run($"/concert import {_rigFiles.GetItemText(_rigFiles.Selected)}{(_building.ButtonPressed ? " venue" : "")}");
        });
        Gate(import, Need.Cue, () => _noRig ? "No .mvr file in the rig folder yet." : null);
        _rigImport = Setting(page, "Import a rig file", "", folder, _rigFiles, import);

        _building = Action("rig_building", "Off", "Bring the file's building round the set, when it fits the venue.", null, () => { }, toggle: true);
        _building.Toggled += on => _building.Text = on ? "On" : "Off";
        Setting(page, "Bring the file's building too", "Only when it fits the venue", _building);
        Setting(page, "Export this rig", "For grandMA3, Vectorworks or Capture",
            Action("rig_export", "Export", "Write this rig, its GDTF files and the stage to the rig folder.", "/concert export", () => { Run("/concert export"); RefreshRigs(); }));

        _xchangeOn = Action("xchange", "Off", "Trade rigs live with grandMA3, Vectorworks, Capture on this network.", "/concert xchange on|off",
            () => Run(ConcertMvrTool.Station == null ? "/concert xchange on" : "/concert xchange off"), toggle: true);
        Setting(page, "Share live on this network", "Trade rigs with those programs (MVR-xchange)", _xchangeOn);
        var commit = Action("commit", "Commit rig", "Offer this set's rig to the other tools.", "/concert xchange commit", () => Run("/concert xchange commit"));
        Setting(page, "Offer this set's rig", "The other programs on this network can then take it", commit);
        _commitRow = (Control)commit.GetParent().GetParent();
        _offers = new OptionButton { Name = "offers", FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(240, UiKit.Touch(44, 48)), FitToLongestItem = false, ClipText = true };
        var pull = Action("pull", "Pull", "Take the picked offered rig as this set's rig.", "/concert xchange pull <id>", () =>
        {
            if (_offers.Selected >= 0 && _offers.Selected < _offerIds.Count) Run($"/concert xchange pull {_offerIds[_offers.Selected]}");
        });
        Gate(pull, Need.Cue, () => _noOffers ? "Nothing is offered yet." : null);
        _xchange = Setting(page, "Rigs offered", "", _offers, pull).Hint;
        _pullRow = (Control)pull.GetParent().GetParent();
        _commitRow.Visible = _pullRow.Visible = false;
    }

    private void BuildPrograms(VBoxContainer page)
    {
        page.AddChild(UiKit.Text("Let a lighting program on this network drive the show.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
        (_artnet, _artnetRow) = Input("artnet", "Art-Net", "DMX lights", "Listen for Art-Net DMX from a lighting program on this network and drive the rig with it.",
            () => ConcertService.Instance?.Input?.ArtNetOn == true);
        (_sacn, _sacnRow) = Input("sacn", "sACN", "DMX lights", "Listen for sACN (E1.31) DMX and drive the rig with it.", () => ConcertService.Instance?.Input?.SacnOn == true);
        (_osc, _oscRow) = Input("osc", "OSC", "Cues from Chataigne or TouchDesigner", "Listen for OSC cues (Chataigne, TouchDesigner) to run the show.",
            () => ConcertService.Instance?.Input?.OscOn == true);
        Setting(page, "Patch list", "Fixtures and channels for your controller",
            Action("patch", "Export", "Write the rig's DMX patch (fixtures and channels) for your controller.", "/concert patch", () => Run("/concert patch")));

        (Button, (Label, Label)) Input(string id, string title, string hint, string what, Func<bool> on)
        {
            var b = Action("in_" + id, "Off", what, $"/concert input {id} on|off", () => Run($"/concert input {id} {(on() ? "off" : "on")}"), toggle: true);
            return (b, Setting(page, title, hint, b));
        }
    }

    private void BuildVideo(VBoxContainer page)
    {
        _ndi = Action("ndi", "Off", "Send the program camera over NDI (OBS, vMix, Resolume see it); again to stop.", "/concert ndi on|off",
            () => Run(ConcertBroadcast.Instance?.NdiSending == true ? "/concert ndi off" : "/concert ndi on"), toggle: true);
        Setting(page, "Send to OBS, vMix or Resolume", "The camera on air, over NDI", _ndi);
        Setting(page, "Recordings", "MP4 files on this computer",
            Action("recordings", "Open folder", "Open the folder the recordings are in.", "/concert record folder", () => Run("/concert record folder")));
    }

    private void BuildTiming(VBoxContainer page)
    {
        var tap = Action("tap", "Tap", "Tap in time with the music: after four taps the show's tempo follows your tapping.", "/concert cue bpm <n>", Tap);
        Gate(tap, Need.Cue);
        _bpmRow = Setting(page, "", "", tap);
        Setting(page, "Beat window", "Shows the beat, the kick and the sections",
            Action("beat_debug", "Open", "A window with the beat, the kick and the sections, to check the show's timing.", "/concert debug", () => Run("/concert debug")));
        _beatLine = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextFaint);
        page.AddChild(_beatLine);
    }

    private void RefreshSetup()
    {
        var e = _rig!.Event;
        var svc = ConcertService.Instance;
        switch (_lastSection)
        {
            case "show":
                Put(_showRow.Title, $"{e.Artist} — {e.Tour}");
                Put(_showRow.Hint, $"{e.Genre}, {e.Layout}, set {e.Seed}");
                Put(_runRow.Title, _who.Text);
                Put(_runRow.Hint, _held ? "Give it back and it plays by itself again" : "It plays by itself until somebody runs it");
                Put(_release, _held ? "Give it back" : "Run this show");
                Put(_openedNote, _anywhere ? $"Opened from anywhere, on {e.Stadium.Name}'s show." : "At the console.");
                break;
            case "moves": RefreshTracking(); break;
            case "rig":
                var rig = svc?.RigFor(Stadium);
                _importedRig = rig != null;
                Put(_rigUse.Title, rig == null ? "In use: the venue's own rig" : $"In use: {rig.Source}");
                RefreshXchange();
                break;
            case "prog":
                var input = svc?.Input;
                Listening(_artnet, _artnetRow.Hint, "DMX lights", input?.ArtNetOn == true, input?.ArtNetPackets ?? 0);
                Listening(_sacn, _sacnRow.Hint, "DMX lights", input?.SacnOn == true, input?.SacnPackets ?? 0);
                Listening(_osc, _oscRow.Hint, "Cues from Chataigne or TouchDesigner", input?.OscOn == true, input?.OscPackets ?? 0);
                break;
            case "video":
                Switched(_ndi, ConcertBroadcast.Instance?.NdiSending == true);
                break;
            case "time":
                float? tapped = _rig.Desk.TappedBpm;
                float bpm = tapped ?? _rig.Music.Song?.Bpm ?? e.Bpm;
                Put(_bpmRow.Title, FormattableString.Invariant($"{bpm:F0} bpm"));
                Put(_bpmRow.Hint, tapped != null ? "Your own tempo" : $"From the {(_rig.Music.Song != null ? "song" : "show")}. Tap four times to set your own");
                Put(_beatLine, FormattableString.Invariant($"Now: {_rig.Desk.Section}, beat {_rig.Desk.Beat:F0}"));
                break;
        }
    }

    private void Switched(Button b, bool on)
    {
        Lit(b, on);
        Put(b, on ? "On" : "Off");
    }

    private void Listening(Button b, Label hint, string what, bool on, long packets)
    {
        Switched(b, on);
        Put(hint, on ? $"{what} · {packets} packets received" : what);
    }

    /// <summary>The station's offers in the picker, rebuilt only when they changed.</summary>
    private void RefreshXchange()
    {
        var x = ConcertMvrTool.Station;
        Switched(_xchangeOn, x != null);
        _commitRow.Visible = _pullRow.Visible = x != null;
        if (x == null) return;
        Put(_xchange, ConcertMvrTool.XchangeStatus(0));
        var offers = x.Offers();
        _noOffers = offers.Length == 0;
        string seen = _noOffers ? "" : $"{offers.Length}|{offers[^1].Commit.FileUuid}";
        if (seen == _offersSeen) return;
        _offersSeen = seen;
        _offers.Clear();
        _offerIds.Clear();
        if (_noOffers) _offers.AddItem("(nothing offered)");
        foreach (var o in offers)
        {
            _offers.AddItem(ConcertMvrTool.OfferLabel(o));
            _offerIds.Add(o.Commit.FileUuid);
        }
        _offers.Selected = _noOffers ? 0 : offers.Length - 1;
    }

    /// <summary>The rig folder's files in the picker, newest first.</summary>
    private void RefreshRigs()
    {
        _rigFiles.Clear();
        var files = ConcertMvrTool.Files();
        _noRig = files.Length == 0;
        foreach (var f in files) _rigFiles.AddItem(System.IO.Path.GetFileName(f));
        _rigFiles.Visible = !_noRig;
        if (!_noRig) _rigFiles.Selected = 0;
        Put(_rigImport.Hint, _noRig ? "No .mvr file in the rig folder yet" : "A .mvr file of the rig folder");
    }

    private readonly List<double> _taps = new();

    /// <summary>Tap tempo: the mean of the last taps' intervals, sent once there are four.</summary>
    private void Tap()
    {
        double now = RealClock.Now;
        if (_taps.Count > 0 && now - _taps[^1] > 2.0) _taps.Clear();
        _taps.Add(now);
        if (_taps.Count > 8) _taps.RemoveAt(0);
        if (_taps.Count < 4) return;
        double mean = (_taps[^1] - _taps[0]) / (_taps.Count - 1);
        Run(FormattableString.Invariant($"/concert cue bpm {60.0 / mean:F0}"));
    }
}
