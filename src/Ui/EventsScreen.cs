using System.Globalization;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Occasions.Festivals.Furcon;

namespace UnitSport.Ui;

/// <summary>
/// The Events page (#2342, playtest of 22 Dec 2026, note 3): the furry convention run by hand, for an admin on a server and for a player alone. Left the four events
/// it can start and end (the dance contest, the puppet show, the party, the fireworks) and the ballroom's music, right the day's programme and the occasions.
/// The pause menu opens it (keyboard, pad, VR laser), <c>/event</c> too. It decides nothing: every button is a request <see cref="FurconService.AskEvent"/>, the server checks the
/// sender and answers, and a question it asks back is the confirmation here. The page is a mirror of <see cref="FurconService.Events"/>, asked for once a second
/// while it is up; its controls stay, only their texts change. Docs: <c>docs/notes/occasions/festival-furcon.md</c> "The events page".
/// </summary>
public partial class EventsScreen : Screen
{
    /// <summary>The page may be offered: alone, or as a server's admin, never in a match. The server checks again.</summary>
    public static bool Allowed => Permissions.AdminTools;

    private const double AskEvery = 1.0;

    private sealed class Card
    {
        public Label Phase = null!, Line = null!;
        public Button Start = null!, End = null!, Go = null!;
    }

    private sealed class Row
    {
        public int Item;
        public Label Text = null!, Phase = null!;
    }

    private readonly Card[] _cards = new Card[StageEvents.Count];
    private readonly List<Row> _rows = [];
    private readonly List<(string Id, Label Phase, Button Toggle)> _occasions = [];
    private readonly List<int> _cds = [];
    private Label _head = null!, _off = null!, _status = null!, _round = null!, _song = null!, _queue = null!;
    private Button _next = null!, _normal = null!, _goContest = null!, _turn = null!, _skip = null!, _music = null!, _queueIt = null!;
    private OptionButton _pick = null!;
    private VBoxContainer _events = null!, _today = null!, _occasionRows = null!;
    private double _wait;
    private FurconService? _svc;

    public static EventsScreen Create() => new() { Name = "Events" };

    /// <summary>Opens the page over the world (<c>/event</c>). False when there is no world to open it over.</summary>
    public static bool Open()
    {
        if (GameShell.Instance is not { InWorld: true } shell || FurconService.Instance == null) return false;
        if (shell.Top is not EventsScreen) Callable.From(() => shell.Push(Create())).CallDeferred();
        return true;
    }

    public override void _Ready()
    {
        _svc = FurconService.Instance;
        var dim = new ColorRect { Color = new Color(0.01f, 0.012f, 0.02f, 0.45f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var view = GetViewportRect().Size;
        var (body, _) = Framed("Events", Permissions.Online ? "Run the convention for everyone on this server" : "Run the convention by hand",
            new Vector2(Mathf.Min(view.X - 48, 1080), Mathf.Min(view.Y - 48, 640)));

        var top = UiKit.HBox(8);
        body.AddChild(top);
        _head = Line(UiTheme.Text);
        _head.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        top.AddChild(_head);
        _next = Act(top, "Next", "Skip to the next event", () => Ask(EventAct.Next), "Ends what is on in the ballroom and starts the programme's next event there");
        _normal = Act(top, "Normal", "Back to the programme", () => Ask(EventAct.Normal), "Ends what was started by hand and brings back what was ended by hand");

        var columns = UiKit.HBox(24);
        columns.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(columns);
        var (left, leftRows) = UiKit.ScrollPage(8);
        left.SizeFlagsStretchRatio = 1.15f;
        columns.AddChild(left);
        var (right, rightRows) = UiKit.ScrollPage(4);
        columns.AddChild(right);

        _off = UiKit.Text("The convention is not on. Start it under Occasions.", UiTheme.FontBody, UiTheme.TextDim, wrap: true);
        leftRows.AddChild(_off);
        _events = UiKit.VBox(8);
        leftRows.AddChild(_events);
        for (int i = 0; i < _cards.Length; i++) _cards[i] = BuildCard((StageEvent)i);
        BuildMusic();

        rightRows.AddChild(UiKit.Section("Programme today"));
        _today = UiKit.VBox(4);
        rightRows.AddChild(_today);
        rightRows.AddChild(UiKit.Spacer(8));
        rightRows.AddChild(UiKit.Section("Occasions"));
        _occasionRows = UiKit.VBox(4);
        rightRows.AddChild(_occasionRows);
        var auto = Act(rightRows, "Auto", "Follow the calendar", () => Ask(EventAct.OccasionAuto), "Every occasion back to its own dates");
        auto.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;

        body.AddChild(UiKit.Line());
        _status = Line(UiTheme.TextDim);
        body.AddChild(_status);

        if (_svc != null)
        {
            _svc.EventsChanged += Refresh;
            _svc.ContestChanged += RefreshRound;
            _svc.SongChanged += RefreshSong;
            _svc.EventAnswered += Answered;
        }
        Permissions.Changed += OnPermissions;
        Refresh();
        _svc?.AskBoard();
    }

    public override void _ExitTree()
    {
        Permissions.Changed -= OnPermissions;
        if (_svc == null || !IsInstanceValid(_svc)) return;
        _svc.EventsChanged -= Refresh;
        _svc.ContestChanged -= RefreshRound;
        _svc.SongChanged -= RefreshSong;
        _svc.EventAnswered -= Answered;
    }

    /// <summary>The rights are gone (revoked, a match begins): the page goes with them, and a question it had open.</summary>
    private void OnPermissions()
    {
        if (!Allowed && Shell.Top == this) Callable.From(() => { if (IsInstanceValid(this) && Shell.Top == this) Shell.CloseAll(); }).CallDeferred();
    }

    public override void OnShown() => _next.CallDeferred(Control.MethodName.GrabFocus);

    public override void _Process(double delta)
    {
        if (!Visible || (_wait += delta) < AskEvery) return;
        _wait = 0;
        if (_svc != null && IsInstanceValid(_svc)) _svc.AskBoard();
    }

    // ---- building -------------------------------------------------------------------------------------

    /// <summary>One line that never pushes its row wider: cut with an ellipsis, whole in its tooltip.</summary>
    private static Label Line(Color color, int size = UiTheme.FontSmall)
    {
        var l = UiKit.Text("", size, color);
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.MouseFilter = MouseFilterEnum.Pass;
        return l;
    }

    private static Button Act(Container into, string name, string text, Action pressed, string? tip = null)
    {
        var b = UiKit.Button(text);
        b.Name = name;
        b.TooltipText = tip ?? "";
        b.Pressed += pressed;
        into.AddChild(b);
        return b;
    }

    private Card BuildCard(StageEvent e)
    {
        string word = StageEvents.Words[(int)e];
        var box = UiKit.VBox(4);
        var head = UiKit.HBox(8);
        box.AddChild(head);
        var title = UiKit.Text(StageEvents.Title(e), UiTheme.FontBody, UiTheme.Text, bold: true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        var card = new Card { Phase = UiKit.Text("", UiTheme.FontSmall) };
        head.AddChild(card.Phase);
        card.Line = Line(UiTheme.TextDim);
        box.AddChild(card.Line);
        var buttons = UiKit.HBox(8);
        box.AddChild(buttons);
        card.Start = Act(buttons, "Start_" + word, "Start now", () => Ask(EventAct.Start, (int)e));
        card.End = Act(buttons, "End_" + word, "End", () => Ask(EventAct.End, (int)e));
        card.Go = Act(buttons, "Go_" + word, "Go there", () => Go(e == StageEvent.Fireworks ? FurconPlace.StationSquare : FurconPlace.Ballroom),
            "Teleport to the square in front of the hotel");
        if (e == StageEvent.Contest)
        {
            _round = Line(UiTheme.TextDim);
            box.AddChild(_round);
            var turns = UiKit.HBox(8);
            box.AddChild(turns);
            _goContest = Act(turns, "ContestGo", "Close sign-ups, dance", () => Ask(EventAct.ContestGo), "The round starts with who is on the list");
            _turn = Act(turns, "ContestTurn", "Next dancer", () => Ask(EventAct.ContestTurn), "Ends this turn; its cheers count");
        }
        _events.AddChild(UiKit.Card(box, margin: 12));
        return card;
    }

    private void BuildMusic()
    {
        var box = UiKit.VBox(4);
        box.AddChild(UiKit.Text("Ballroom music", UiTheme.FontBody, UiTheme.Text, bold: true));
        _song = Line(UiTheme.TextDim);
        box.AddChild(_song);
        _queue = Line(UiTheme.TextDim);
        box.AddChild(_queue);
        var play = UiKit.HBox(8);
        box.AddChild(play);
        _skip = Act(play, "SongSkip", "Skip song", () => Ask(EventAct.SongSkip));
        _music = Act(play, "SongStop", "Stop music", () => Ask(_svc?.Events?.MusicStopped == true ? EventAct.SongPlay : EventAct.SongStop));
        _music.CustomMinimumSize = new Vector2(120, 38);   // "Stop music" and "Play music" in one width
        var add = UiKit.HBox(8);
        box.AddChild(add);
        _pick = new OptionButton { Name = "SongPick", FocusMode = FocusModeEnum.All, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, FitToLongestItem = false, CustomMinimumSize = new Vector2(0, 38) };
        add.AddChild(_pick);
        _queueIt = Act(add, "SongQueue", "Queue song", () => { if (_pick.Selected >= 0 && _pick.Selected < _cds.Count) Ask(EventAct.SongQueue, _cds[_pick.Selected]); });
        _events.AddChild(UiKit.Card(box, margin: 12));
    }

    private void BuildToday(EventRow[] rows)
    {
        Empty(_today);
        _rows.Clear();
        foreach (var r in rows)
        {
            var item = FurconProgramme.Items[r.Item];
            var row = UiKit.HBox(8);
            var texts = UiKit.VBox(0);
            texts.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var name = Line(UiTheme.Text);
            Set(name, $"{item.Hours}  {item.Title}");
            texts.AddChild(name);
            var line = new Row { Item = r.Item, Text = name, Phase = Line(UiTheme.TextDim, UiTheme.FontTiny) };
            texts.AddChild(line.Phase);
            row.AddChild(texts);
            Act(row, "GoRow_" + _rows.Count, "Go there", () => Go(item.Place));
            _today.AddChild(row);
            _rows.Add(line);
        }
        if (rows.Length == 0) _today.AddChild(UiKit.Text("Nothing: the convention is not on.", UiTheme.FontSmall, UiTheme.TextDim));
    }

    private void BuildOccasions(OccasionRow[] rows)
    {
        Empty(_occasionRows);
        _occasions.Clear();
        foreach (var o in rows)
        {
            var row = UiKit.HBox(8);
            var texts = UiKit.VBox(0);
            texts.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var name = Line(UiTheme.Text);
            Set(name, o.Title);
            texts.AddChild(name);
            var phase = Line(UiTheme.TextDim, UiTheme.FontTiny);
            texts.AddChild(phase);
            row.AddChild(texts);
            string id = o.Id;
            var toggle = Act(row, "Occasion_" + id, "Start", () => { });
            toggle.CustomMinimumSize = new Vector2(92, 38);
            toggle.Pressed += () => Ask(IsOn(id) ? EventAct.OccasionStop : EventAct.OccasionStart, 0, id);
            _occasionRows.AddChild(row);
            _occasions.Add((id, phase, toggle));
        }
    }

    private bool IsOn(string id)
    {
        foreach (var o in _svc?.Events?.Occasions ?? [])
            if (o.Id == id) return o.Running;
        return false;
    }

    private static void Empty(Container c)
    {
        foreach (var child in c.GetChildren())
        {
            c.RemoveChild(child);
            child.QueueFree();
        }
    }

    // ---- asking ---------------------------------------------------------------------------------------

    private void Ask(EventAct act, int arg = 0, string id = "")
    {
        Say("…", UiTheme.TextDim);
        _svc?.AskEvent(act, arg, id);
    }

    private void Answered(EventReply reply, EventAct act, int arg, string id)
    {
        if (reply.Status != EventStatus.Ask)
        {
            Say(reply.Text, reply.Status == EventStatus.Done ? UiTheme.Good : UiTheme.Warn);
            return;
        }
        Say("", UiTheme.TextDim);
        if (Modal.Current != null) return;
        var (title, yes, no) = act switch
        {
            EventAct.Start => ("Start it anyway?", "Start it", "Keep what is on"),
            EventAct.Next => ("Skip to the next event?", "Skip", "Keep what is on"),
            EventAct.Normal => ("Back to the programme?", "Go back", "Keep what is on"),
            EventAct.OccasionStop => ("Stop this occasion?", "Stop it", "Keep it"),
            EventAct.OccasionAuto => ("Follow the calendar?", "Follow it", "Cancel"),
            _ => ("End this event?", "End it", "Keep it going"),
        };
        Modal.Confirm(this, title, reply.Text, yes, () => { Say("…", UiTheme.TextDim); _svc?.AskEvent(act, arg, id, confirmed: true); }, danger: true, cancelText: no);
    }

    private void Say(string text, Color color)
    {
        Set(_status, text);
        Tint(_status, color);
    }

    /// <summary>The admin's own teleport (<c>/go</c>): a room is reached from the square before the hotel or the hostel's terrace, a place outdoors at its spot.</summary>
    private void Go(string place)
    {
        string to = Array.IndexOf(FurconPlace.InHotel, place) >= 0 ? FurconPlace.StationSquare : Array.IndexOf(FurconPlace.InHostel, place) >= 0 ? FurconPlace.Terrace : place;
        if (_svc?.PlaceOf(to) is not { } spot) { Say("The convention is held nowhere in this region.", UiTheme.Warn); return; }
        var chat = Shell.World?.GetNodeOrNull<ChatManager>(ChatManager.NodeName);
        var (e, n, _) = spot.At.Lv95;
        Shell.CloseAll();
        chat?.Send(string.Create(CultureInfo.InvariantCulture, $"/go @{e:0},{n:0}"));
    }

    // ---- showing --------------------------------------------------------------------------------------

    private static void Set(Label l, string text)
    {
        if (l.Text == text) return;
        l.Text = text;
        if (l.ClipText) l.TooltipText = text;
    }

    private static void Tint(Label l, Color c)
    {
        string v = UiKit.Variation(c) ?? "";
        if (l.ThemeTypeVariation != v) l.ThemeTypeVariation = v;
    }

    private static void Can(Button b, bool can)
    {
        if (b.Disabled == can) b.Disabled = !can;
    }

    private static string People(int people, int bots) =>
        $"{people} {(people == 1 ? "visitor" : "visitors")}{(bots > 0 ? $", {bots} {(bots == 1 ? "bot" : "bots")}" : "")}";

    private static (string Text, Color Color) Words(EventPhase phase, bool forced) => phase switch
    {
        EventPhase.Running => (forced ? "On, by hand" : "On", UiTheme.Good),
        EventPhase.Upcoming => ("Upcoming", UiTheme.TextDim),
        EventPhase.Over => ("Over", UiTheme.TextFaint),
        EventPhase.Ended => ("Ended by hand", UiTheme.Warn),
        _ => ("Waiting", UiTheme.Warn),   // its hours, the ballroom held by another event
    };

    private void Refresh()
    {
        var board = _svc?.Events;
        bool on = board is { Day: > 0 };
        if (_off.Visible == on) _off.Visible = !on;
        if (_events.Visible != on) _events.Visible = on;
        Can(_next, on);
        Can(_normal, on && board!.Changed);
        if (board == null) { Set(_head, "Asking the server…"); return; }
        Set(_head, !on ? "No convention today"
            : $"{FurconBrand.Name}, day {board.Day}, {ProgrammeItem.Clock(board.Hour)}: "
              + (board.Left > 0 ? $"by hand for {(board.Left + 59) / 60} min more" : board.Changed ? "changed by hand" : "as planned"));
        if (on && board.NextItem >= 0 && board.NextItem < FurconProgramme.Items.Length) _next.TooltipText = $"Next in the ballroom: {FurconProgramme.Items[board.NextItem].Title}";

        for (int i = 0; i < _cards.Length && i < board.Cards.Length; i++)
        {
            var (card, b) = (_cards[i], board.Cards[i]);
            var (text, color) = Words(b.Phase, b.Forced);
            Set(card.Phase, text);
            Tint(card.Phase, color);
            string when = b.Item < 0 ? $"day {FurconProgramme.Days}, {ProgrammeItem.Clock(PartyRules.FireworksHour)}, over the hotel"
                : $"day {FurconProgramme.Items[b.Item].Day}, {FurconProgramme.Items[b.Item].Hours}, {FurconProgramme.Items[b.Item].Where}";
            Set(card.Line, $"{when}: {People(b.People, b.Bots)}");
            Can(card.Start, b.Phase != EventPhase.Running);
            Can(card.End, b.Phase == EventPhase.Running);
        }
        if (!board.Rows.Select(r => r.Item).SequenceEqual(_rows.Select(r => r.Item)) || _today.GetChildCount() == 0) BuildToday(board.Rows);
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = board.Rows[i];
            var (text, color) = Words(r.Phase, false);
            Set(_rows[i].Phase, $"{text}, {FurconProgramme.Items[r.Item].Where}: {People(r.People, r.Bots)}");
            Tint(_rows[i].Phase, color);
        }
        if (!board.Occasions.Select(o => o.Id).SequenceEqual(_occasions.Select(o => o.Id))) BuildOccasions(board.Occasions);
        for (int i = 0; i < _occasions.Count; i++)
        {
            var o = board.Occasions[i];
            Set(_occasions[i].Phase, (o.Running ? "On" : "Off") + (o.Started ? ", started by hand" : o.Stopped ? ", stopped by hand" : ""));
            Tint(_occasions[i].Phase, o.Running ? UiTheme.Good : UiTheme.TextDim);
            string label = o.Running ? "Stop" : "Start";
            if (_occasions[i].Toggle.Text != label) _occasions[i].Toggle.Text = label;
        }
        RefreshRound();
        RefreshSong();
    }

    private void RefreshRound()
    {
        if (_svc == null) return;
        var c = _svc.Contest;
        Set(_round, c.Phase switch
        {
            ContestPhase.SignUp => $"Sign-ups are open: {c.Peers.Length} on the list",
            ContestPhase.Turn => $"Dancing: {c.DancerName}, {c.Turn + 1} of {c.Peers.Length}, {ContestRules.Cheers(c.DancerCheers)} cheers",
            ContestPhase.Results => "The results are up",
            _ => "No round: the first to sign up opens one",
        });
        Can(_goContest, c.Phase == ContestPhase.SignUp);
        Can(_turn, c.Phase == ContestPhase.Turn);
    }

    private void RefreshSong()
    {
        if (_svc == null) return;
        var library = CdLibrary.Instance;
        bool stopped = _svc.Events?.MusicStopped == true, playing = _svc.SongId >= 0;
        Set(_song, playing ? $"Playing: {library?.Find(_svc.SongId)?.Title ?? "a song"}" : stopped ? "Stopped by hand" : "Silent: it plays at a party and during a contest turn");
        var queue = _svc.Events?.Queue ?? [];
        Set(_queue, queue.Length == 0 ? "Nothing queued" : "Queued: " + string.Join(", ", queue.Select(id => library?.Find(id)?.Title ?? "a song")));
        Can(_skip, playing);
        Can(_music, playing || stopped);
        string label = stopped ? "Play music" : "Stop music";
        if (_music.Text != label) _music.Text = label;
        if (library == null) return;
        int fit = library.All.Values.Count(cd => cd.Duration >= StageMusic.Shortest);
        if (fit != _cds.Count)
        {
            _cds.Clear();
            _pick.Clear();
            foreach (var cd in library.All.Values.Where(cd => cd.Duration >= StageMusic.Shortest).OrderBy(cd => cd.Title, StringComparer.OrdinalIgnoreCase))
            {
                _cds.Add(cd.Id);
                _pick.AddItem(cd.Title);
            }
        }
        Can(_queueIt, _cds.Count > 0);
        if (_pick.Disabled != (_cds.Count == 0)) _pick.Disabled = _cds.Count == 0;
    }

    // ---- for the checks --------------------------------------------------------------------------------

    internal string Head => _head.Text;
    internal string Status => _status.Text;
    internal string PhaseOf(StageEvent e) => _cards[(int)e].Phase.Text;
    internal string LineOf(StageEvent e) => _cards[(int)e].Line.Text;
    internal Button? Find(string name) => FindChild(name, true, false) as Button;
}
