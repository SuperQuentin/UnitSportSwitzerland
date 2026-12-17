using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Npc.Talk;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Adventure.Errands;

/// <summary>
/// The dialogue with an errand giver (#1267 part 3, <c>ui/style-guide</c>, <c>ui/ux-guidelines</c>): bottom centre, a HUD glass panel
/// while open. The giver's line and name on top, then at most three choices, the primary one first: the card (a postcard with its
/// stamp, route and reward; "&lt;" and "&gt;" switch between two) or, at a hand-over, "Hand over ...", then "What's on around here?"
/// (the cell's other cards, each with Track), "Chat" and the farewell in the giver's language. Chat (#2345) opens the conversation in
/// the same panel: the giver's line written out word by word, its question, three answers and a way back to the errands (docs/notes/npc/
/// conversations.md); the lines are plain labels, never markup. Keyboard: 1-4 (C chats), Enter, Esc (back, then close), Left / Right
/// between cards; pad: D-pad and A, B goes back and then leaves, LB / RB between cards; touch and VR: the buttons. Rebuilt on a
/// change only; the body standing 4 m away closes it.
/// </summary>
public sealed partial class ErrandDialog : CanvasLayer
{
    public static ErrandDialog? Instance { get; private set; }

    private const float LeaveM = 4;

    private readonly Func<FootPlayer?> _me;
    private PanelContainer _root = null!;
    private VBoxContainer _col = null!;
    private Label _status = null!;
    private Giver? _giver;
    private int _index;
    private bool _info, _focused;
    private double _nextCheck;
    private readonly List<Button> _choices = new();
    private string _statusText = "";
    private bool _chatReady;
    // chat (#2345)
    private bool _chat;
    private TalkView? _view;
    private Label? _lineLabel;
    private string _lineFull = "";
    private int[] _wordEnds = [];
    private float _revealed;
    private int _shownWords = -1;
    private bool _revealDone;
    private double _hmmAt;
    private int _hmmStep;

    public ErrandDialog(Func<FootPlayer?> me)
    {
        _me = me;
        Name = "ErrandDialog";
        Layer = 9;
    }

    public ErrandDialog() : this(() => null) { }

    /// <summary>The dialogue is open (checks).</summary>
    public bool IsOpen => _root.Visible;
    public Giver? Giver => _giver;
    /// <summary>Who is talking (#2344): drawn as the dialogue opens, what a model is told of it (#2345); the lines are still <see cref="ErrandLines"/>.</summary>
    public Npc.NpcSheet? Sheet { get; private set; }
    /// <summary>The choices' texts now (checks, screenshots).</summary>
    public IEnumerable<string> Choices => _choices.Select(b => b.Text);
    public string Status => _status.Text;
    /// <summary>The conversation is showing (checks).</summary>
    public bool Chatting => _chat && _root.Visible;
    /// <summary>The turn on show, null while the giver is still thinking (checks).</summary>
    public TalkView? View => _view;
    /// <summary>The line's letters on screen now (checks).</summary>
    public string LineShown => _lineLabel == null ? "" : _lineLabel.Text[..Math.Min(_lineLabel.Text.Length, _lineLabel.VisibleCharacters < 0 ? int.MaxValue : _lineLabel.VisibleCharacters)];
    /// <summary>The line is all on screen and the answers can be picked (checks).</summary>
    public bool Answerable => _chat && _view != null && _revealDone;
    /// <summary>Opens the conversation (what the Chat choice does).</summary>
    public void StartChat() => EnterChat();
    /// <summary>Picks answer 0-2 as its key does (checks).</summary>
    public bool Answer(int i) => PickAnswer(i);

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (_focused) UiFocus.Set(this, false);
        Unhook();
        if (AdventureService.Instance is { } svc)
        {
            svc.SectionChanged -= OnSection;
            svc.Refused -= OnRefused;
        }
    }

    public override void _Ready()
    {
        _root = new PanelContainer { Theme = UiTheme.Get(), Visible = false, CustomMinimumSize = new Vector2(540, 0) };
        _root.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.82f, 12, 10));
        _root.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _root.GrowHorizontal = Control.GrowDirection.Both;
        _root.GrowVertical = Control.GrowDirection.Begin;
        _root.OffsetBottom = -96;
        AddChild(_root);
        _col = UiKit.VBox(6);
        _root.AddChild(_col);
        _status = UiKit.Text("", UiTheme.FontSmall, UiTheme.Amber, wrap: true);
        if (AdventureService.Instance is { } svc)
        {
            svc.SectionChanged += OnSection;
            svc.Refused += OnRefused;
        }
    }

    private void OnSection(string id)
    {
        if (_root.Visible && (id == ErrandsProgress.Section.Id || id == QuestsProgress.Section.Id)) Rebuild();
    }

    private void OnRefused(string why)
    {
        if (!_root.Visible) return;
        _statusText = why;
        _status.Text = why;
    }

    public void Open(Giver giver)
    {
        _giver = giver;
        Sheet = Npc.NpcPeople.Of(giver);
        _index = 0;
        _info = false;
        _chat = false;
        _view = null;
        _statusText = "";
        _root.Visible = true;
        if (!_focused)
        {
            _focused = true;
            UiFocus.Set(this, true);
            MouseCapture.Mode = Input.MouseModeEnum.Visible;
        }
        Rebuild();
        ErrandSounds.Play(this, ErrandSounds.Greeting);
        GD.Print($"[errands] talking to {giver.Id}: {Sheet.Name}, {Sheet.Age}, {Sheet.Job}");
    }

    public void Close()
    {
        if (!_root.Visible) return;
        if (_chat) LeaveChat(rebuild: false);
        _root.Visible = false;
        _giver = null;
        if (_focused)
        {
            _focused = false;
            UiFocus.Set(this, false);
            MouseCapture.Capture();
        }
    }

    public override void _Process(double delta)
    {
        if (_root.Visible && _chat) Reveal(delta);
        if (!_root.Visible || GameClock.Now < _nextCheck) return;
        _nextCheck = GameClock.Now + 0.25;
        if (_giver is { } g && _me() is { } me && IsInstanceValid(me))
        {
            var at = me.Global;
            if (at.HorizontalDistanceTo(g.Pos) > LeaveM) Close();
        }
    }

    public override void _Input(InputEvent e)
    {
        if (!_root.Visible) return;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            int n = k.Keycode switch { Key.Key1 => 1, Key.Key2 => 2, Key.Key3 => 3, Key.Key4 => 4, _ => 0 };
            if (_chat)
            {
                // the answers, 1-3, once the line is all there; 0 or Esc back to the errands
                if (n is >= 1 and <= 3) { PickAnswer(n - 1); Handled(); }
                else if (k.Keycode is Key.Key0 or Key.Escape or Key.Backspace) { LeaveChat(); Handled(); }
                return;
            }
            if (n > 0 && n <= _choices.Count) { _choices[n - 1].EmitSignal(BaseButton.SignalName.Pressed); Handled(); }
            else if (k.Keycode == Key.C && _chatReady) { EnterChat(); Handled(); }
            else if (k.Keycode == Key.Escape) { Close(); Handled(); }
            else if (k.Keycode == Key.Left) { Step(-1); Handled(); }
            else if (k.Keycode == Key.Right) { Step(1); Handled(); }
        }
        else if (e is InputEventJoypadButton { Pressed: true } j)
        {
            if (j.ButtonIndex == JoyButton.B) { if (_chat) LeaveChat(); else Close(); Handled(); }
            else if (_chat) return;
            else if (j.ButtonIndex == JoyButton.LeftShoulder) { Step(-1); Handled(); }
            else if (j.ButtonIndex == JoyButton.RightShoulder) { Step(1); Handled(); }
        }
    }

    private void Handled() => GetViewport().SetInputAsHandled();

    private void Step(int by)
    {
        if (_giver == null || ErrandService.Instance is not { } svc) return;
        int count = svc.CardsOf(_giver).Count;
        if (count < 2 || _info) return;
        _index = (_index + by + count) % count;
        Rebuild();
    }

    // ---- building the dialogue -------------------------------------------------------------------------

    private static string ItemName(ItemId id) => ItemDefs.Get(id)?.Name ?? Postkarte.Pretty(id);

    private void Rebuild()
    {
        foreach (var c in _col.GetChildren())
        {
            _col.RemoveChild(c);
            if (c != _status) c.QueueFree();
        }
        _choices.Clear();
        _lineLabel = null;
        if (_chat && _giver is { } talking) { BuildChat(talking); return; }
        if (_giver is not { } g || ErrandService.Instance is not { } svc || AdventureService.Instance?.Mine is not { } mine) return;
        var errands = mine.Get(ErrandsProgress.Section);
        int level = errands.Level(g.Canton);
        string player = GameSettings.Current.PlayerName;

        var head = UiKit.HBox(10);
        var name = UiKit.Text(GiverNames.For(g.Id, g.Kind, g.Canton), UiTheme.FontBody, UiTheme.Text, bold: true);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(name);
        head.AddChild(UiKit.Text($"{g.Canton} · {Reputation.Name(level)}", UiTheme.FontSmall, UiTheme.TextDim));
        _col.AddChild(head);
        _col.AddChild(UiKit.Text(ErrandLines.Greeting(g, level, player), UiTheme.FontSmall, UiTheme.TextDim, wrap: true));

        var cards = svc.CardsOf(g);
        _index = cards.Count == 0 ? 0 : Math.Clamp(_index, 0, cards.Count - 1);
        if (_info) BuildInfo(g, svc, mine);
        else if (ErrandGivers.HandOver(mine, g) is { } hand)
        {
            var text = UiKit.Text($"{svc.Source.Find(hand.QuestId)?.Quest.Title ?? "Your errand"}: {hand.Left} {ItemName(hand.Deliver.Item)} wanted here.",
                UiTheme.FontSmall, UiTheme.Text, wrap: true);
            _col.AddChild(text);
            Choice($"1  Hand over {hand.Left} {ItemName(hand.Deliver.Item)}", true, () => AdventureService.Instance?.AskDeliver(hand.QuestId, hand.Step));
        }
        else if (cards.Count == 0)
        {
            _col.AddChild(UiKit.Text("No errands today. Come back tomorrow, or ask around.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
        }
        else
        {
            var card = cards[_index];
            var state = ErrandService.StateOf(mine, card.Id);
            _col.AddChild(CardView(card, cards.Count > 1 ? $"{_index + 1} / {cards.Count}  (Left / Right)" : "", state));
            int taken = errands.Day == ErrandService.Today ? errands.Taken.Count : 0;
            bool open = state == ErrandCardState.Open;
            var take = Choice(open ? $"1  Take the card  ({taken} of {ErrandsProgress.DailyCards} taken today)" : $"1  {ErrandLines.StateText(state)}", open,
                () => svc.AskAccept(g.Id, card.Id));
            take.Disabled = !open;
        }

        Choice(_info ? "2  Back" : "2  What's on around here?", false, () => { _info = !_info; Rebuild(); });
        _chatReady = NpcTalk.Instance != null;
        if (_chatReady) Choice("3  Chat", false, EnterChat);
        Choice($"{_choices.Count + 1}  {GiverNames.Farewell(g.Canton, g.Id)}", false, Close);
        _status.Text = _statusText;
        _col.AddChild(_status);
        _col.AddChild(UiKit.Text(InputHints.Format(_chatReady ? "C chats  ·  {ui_cancel} leaves" : "{ui_cancel} leaves"), UiTheme.FontSmall, UiTheme.TextDim));
        // the primary choice first on the pad
        (_choices.FirstOrDefault(b => !b.Disabled) ?? _choices[0]).GrabFocus();
    }

    // ---- the conversation (#2345) ----------------------------------------------------------------------------

    private void EnterChat()
    {
        if (_giver is not { } g || NpcTalk.Instance is not { } talk) return;
        _chat = true;
        _view = null;
        _statusText = "";
        _lineFull = "";
        _revealDone = false;
        talk.TurnShown += OnTurn;
        talk.LineStreaming += OnStreaming;
        talk.Ended += OnEnded;
        talk.Refused += OnChatRefused;
        talk.OpenChat(g.Id);
        Rebuild();
    }

    private void Unhook()
    {
        if (NpcTalk.Instance is not { } talk) return;
        talk.TurnShown -= OnTurn;
        talk.LineStreaming -= OnStreaming;
        talk.Ended -= OnEnded;
        talk.Refused -= OnChatRefused;
    }

    /// <summary>Back to the errands; the giver keeps what it remembers.</summary>
    private void LeaveChat(bool rebuild = true)
    {
        if (!_chat) return;
        _chat = false;
        _view = null;
        Unhook();
        NpcTalk.Instance?.LeaveChat();
        if (rebuild) Rebuild();
    }

    private void OnTurn(TalkView v)
    {
        if (!_chat || _giver?.Id != v.NpcId) return;
        _view = v;
        _statusText = "";
        SetLine(v.Turn.Line, restart: _lineFull.Length == 0 || !v.Turn.Line.StartsWith(_lineFull, StringComparison.Ordinal));
        Rebuild();
    }

    /// <summary>Words of the line as a model on this PC writes them: shown as they come.</summary>
    private void OnStreaming(string npc, int turn, string text)
    {
        if (!_chat || _giver?.Id != npc || _view != null) return;
        SetLine(text, restart: false);
        if (_lineLabel != null) { _lineLabel.Text = text; _shownWords = -1; }
        else Rebuild();
    }

    private void OnEnded(string npc)
    {
        if (!_chat || _giver?.Id != npc) return;
        _chat = false;
        _view = null;
        Unhook();
        _statusText = "";
        Rebuild();
    }

    private void OnChatRefused(string why)
    {
        _statusText = why;
        _status.Text = why;
        // an answer that was not taken: the question stays, the player may pick again
        if (_chat && _view != null && !_revealDone) { _revealed = 999; }
    }

    private void SetLine(string line, bool restart)
    {
        _lineFull = line;
        var ends = new List<int>();
        for (int i = 0; i < line.Length; i++)
            if (line[i] != ' ' && (i + 1 == line.Length || line[i + 1] == ' ')) ends.Add(i + 1);
        _wordEnds = ends.ToArray();
        if (restart) { _revealed = 0; _revealDone = false; }
        _shownWords = -1;
    }

    private bool PickAnswer(int i)
    {
        if (!_chat || _view is not { } v || !_revealDone || i is < 0 or > 2 || NpcTalk.Instance is not { } talk) return false;
        // the next line comes: the giver "thinks" meanwhile
        _view = null;
        _lineFull = "";
        _revealDone = false;
        _statusText = "";
        Rebuild();
        talk.AnswerChat(i);
        return true;
    }

    private void BuildChat(Giver g)
    {
        var head = UiKit.HBox(10);
        var name = UiKit.Text(GiverNames.For(g.Id, g.Kind, g.Canton), UiTheme.FontBody, UiTheme.Text, bold: true);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(name);
        head.AddChild(UiKit.Text($"{Sheet?.Age} · {Sheet?.Job}", UiTheme.FontSmall, UiTheme.TextDim));
        _col.AddChild(head);
        if (_view is { } v)
        {
            _lineLabel = UiKit.Text(_lineFull, UiTheme.FontBody, UiTheme.Text, wrap: true);
            _col.AddChild(UiKit.Card(_lineLabel, 0.45f));
            // the question and the answers wait until the line is read
            _col.AddChild(UiKit.Text(v.Turn.Question, UiTheme.FontSmall, UiTheme.Amber, wrap: true));
            for (int i = 0; i < v.Turn.Options.Count; i++)
            {
                int pick = i;
                var b = Choice($"{i + 1}  {v.Turn.Options[i]}", i == 0, () => PickAnswer(pick));
                b.Disabled = !_revealDone;
            }
        }
        else
        {
            // nothing has arrived yet: a short "hmm" (the line is typed in as it comes when this PC's own model writes it)
            _lineLabel = UiKit.Text(_lineFull.Length > 0 ? _lineFull : Hmm(), UiTheme.FontBody, _lineFull.Length > 0 ? UiTheme.Text : UiTheme.TextDim, wrap: true);
            _col.AddChild(UiKit.Card(_lineLabel, 0.45f));
        }
        Choice("0  Back to the errands", false, () => LeaveChat());
        _status.Text = _statusText;
        _col.AddChild(_status);
        _col.AddChild(UiKit.Text(InputHints.Format(_view != null ? "1-3 answer  ·  {ui_cancel} back to the errands" : "{ui_cancel} back to the errands"), UiTheme.FontSmall, UiTheme.TextDim));
        _shownWords = -1;
        if (_view != null && _revealDone) (_choices.FirstOrDefault(b => !b.Disabled) ?? _choices[0]).GrabFocus();
        else _choices[^1].GrabFocus();
    }

    private string Hmm() => (_hmmStep % 3) switch { 0 => "Hmm.", 1 => "Hmm..", _ => "Hmm..." };

    /// <summary>Writes the line word by word; changes the label only when a new word appears. The answers open when it is all there.</summary>
    private void Reveal(double delta)
    {
        if (_view == null)
        {
            // "hmm" with its dots, changing a few times a second at most
            if (_lineFull.Length == 0 && _lineLabel != null && GameClock.Now >= _hmmAt)
            {
                _hmmAt = GameClock.Now + 0.45;
                _hmmStep++;
                _lineLabel.Text = Hmm();
            }
            return;
        }
        if (_lineLabel == null || _revealDone) return;
        _revealed += (float)delta * 18f;   // words a second
        int words = Math.Min(_wordEnds.Length, (int)_revealed);
        if (words != _shownWords)
        {
            _shownWords = words;
            _lineLabel.VisibleCharacters = words >= _wordEnds.Length ? -1 : words == 0 ? 0 : _wordEnds[words - 1];
        }
        if (words < _wordEnds.Length) return;
        _revealDone = true;
        foreach (var b in _choices) b.Disabled = false;
        if (_choices.Count > 0) _choices[0].GrabFocus();
    }

    private Button Choice(string text, bool primary, Action pressed)
    {
        var b = UiKit.Button(text, primary);
        b.Alignment = HorizontalAlignment.Left;
        b.Pressed += () => pressed();
        _col.AddChild(b);
        _choices.Add(b);
        return b;
    }

    /// <summary>A postcard: its title, route, cargo and reward, and a stamp in the corner once taken.</summary>
    private static Control CardView(Offer card, string pager, ErrandCardState state)
    {
        var box = UiKit.VBox(2);
        var top = UiKit.HBox(8);
        var title = UiKit.Text(card.Quest.Title, UiTheme.FontBody, UiTheme.Amber, bold: true);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        top.AddChild(title);
        if (pager.Length > 0) top.AddChild(UiKit.Text(pager, UiTheme.FontSmall, UiTheme.TextDim));
        if (state != ErrandCardState.Open) top.AddChild(UiKit.Text(ErrandLines.StateText(state).ToUpperInvariant(), UiTheme.FontSmall, UiTheme.Bad, bold: true));
        box.AddChild(top);
        box.AddChild(UiKit.Text(card.Quest.Blurb, UiTheme.FontSmall, UiTheme.Text, wrap: true));
        string carry = card.Cargo is { } c && card.CargoCount > 0 ? $"You carry {card.CargoCount} {ItemName(c)}.  " : "";
        // a relief card's train (#2394): when it leaves, relative only (the timetable's clock is not the sky's)
        if (card.Trip is { } trip) carry = $"The {Relief.Service(trip)} {Relief.LeavesIn(trip.DepartAt - World.Traffic.BusClock())}.  " + carry;
        box.AddChild(UiKit.Text(carry + ErrandLines.Reward(card), UiTheme.FontSmall, UiTheme.TextDim));
        return UiKit.Card(box, 0.45f);
    }

    private void BuildInfo(Giver g, ErrandService svc, PlayerProgress mine)
    {
        var (ce, cn) = g.Cell;
        var list = UiKit.VBox(3);
        int shown = 0;
        foreach (var card in svc.CardsIn(ce, cn))
        {
            var row = UiKit.HBox(8);
            var label = UiKit.Text($"{card.Quest.Title} — {card.Giver.Name}  ({ErrandLines.Reward(card)})", UiTheme.FontSmall, UiTheme.Text, wrap: true);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(label);
            var track = UiKit.Button("Track");
            var giver = card.Giver;
            track.Pressed += () =>
            {
                AdventureService.Instance?.TrackPlace(giver.Name, giver.E, giver.N, 12);
                _statusText = $"Tracking {giver.Name}.";
                _status.Text = _statusText;
            };
            row.AddChild(track);
            list.AddChild(row);
            shown++;
        }
        if (shown == 0) list.AddChild(UiKit.Text("Nothing on today in this part of the country.", UiTheme.FontSmall, UiTheme.TextDim));
        _col.AddChild(UiKit.Card(list, 0.45f));
    }
}
