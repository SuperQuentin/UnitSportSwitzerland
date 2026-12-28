using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The story's dialogue (#2564, <c>ui/style-guide</c>, <c>ui/ux-guidelines</c>, <c>docs/notes/adventure/story-dialogue.md</c>):
/// the giver dialogue's glass panel at the bottom centre, with the speaker's name, the line typed out with its babble voice
/// (<see cref="StorySpeech"/>), then up to three answers. It plays the talks and choices of the story runtime
/// (<see cref="StoryHooks.Talk"/>, <see cref="StoryHooks.Choice"/>).
///
/// <para>
/// <b>Leading</b> (the attempt's host): E / Space / Enter, a click on the panel, pad Y or A, a VR hand closing or its trigger go
/// on (first the rest of the line, then the next one); 1-3, or the focus with Enter / A, answer; Esc / B twice skips to the next
/// question or the end. The body stands still meanwhile. A talk waits for a free moment: no menu open, not typing, not at the
/// controls of a vehicle. <b>Watching</b> (a party member in the attempt): the same lines and the answer given, with nothing to
/// press and nothing taken from the player. <b>Captions</b> (<see cref="Caption"/>): a cutscene's subtitles, same look and voices.
/// </para>
/// </summary>
public sealed partial class StoryDialogue : CanvasLayer
{
    public static StoryDialogue? Instance { get; private set; }

    /// <summary>Carried this far from the speaker, the talk is left and starts again when the player is back, metres.</summary>
    private const float LeaveM = 12;
    /// <summary>The answers take a press only this long after they show: a press meant for the line does not pick one.</summary>
    private const double AnswerGuard = 0.25;
    private const double SkipSeconds = 2.5, LingerSeconds = 0.4, LingerAnswer = 2.5;
    private const float Width = 680;

    private enum Mode { Shut, Leads, Watches, Captions }

    private readonly Func<FootPlayer?> _me;
    private readonly Func<long, FootPlayer?> _body;
    private readonly int[] _option = new int[StoryScene.MaxOptions];
    private readonly Button[] _answers = new Button[StoryScene.MaxOptions];

    private PanelContainer _root = null!;
    private Label _name = null!, _echo = null!, _text = null!, _hint = null!;
    private Button _skip = null!;
    private Control _head = null!;
    private StorySpeech _speech = null!;

    private Mode _mode;
    private StoryCue? _pending, _cue;
    private SceneRun? _run;
    private StoryScene? _scene;
    private (string Mission, int Step) _watching;
    private int _offers;
    private bool _ready, _toldToGetOut, _focused;
    private double _answersAt, _skipUntil, _closeAt, _nextCheck;
    private string _said = "";

    public StoryDialogue(Func<FootPlayer?> me, Func<long, FootPlayer?> body)
    {
        _me = me;
        _body = body;
        Name = "StoryDialogue";
        Layer = 9;
    }

    public StoryDialogue() : this(() => null, _ => null) { }

    public Action<string>? Toast { get; set; }

    // ---- what checks and the hands read --------------------------------------------------------------------

    public bool IsOpen => _mode != Mode.Shut;
    /// <summary>This player leads the talk on now (its presses go on and answer).</summary>
    public bool Leads => _mode == Mode.Leads;
    public bool Watches => _mode == Mode.Watches;
    /// <summary>A line said on the way or on the phone (#2662): it closes by itself, and gives way to anything else.</summary>
    public bool Overhears => _mode == Mode.Captions && _overhears;
    private bool _overhears;
    /// <summary>The speaker's name, the line whole and the answers as they stand on the panel.</summary>
    public string SpeakerName => _name.Text;
    public string Line => _said;
    public IEnumerable<string> Answers => _answers.Where(b => b.Visible).Select(b => b.Text);
    /// <summary>The answer given just before, as shown over the line.</summary>
    public string Echo => _echo.Visible ? _echo.Text : "";
    /// <summary>The footer: what to press, or whose turn it is.</summary>
    public string Hint => _hint.Text;
    /// <summary>The line stands and its answers can be picked.</summary>
    public bool AnswersOpen => _ready && Leads && _run?.Asks == true && GameClock.Now >= _answersAt;
    public StorySpeech Speech => _speech;

    /// <summary>The panel's top over the bottom of the screen while it is open, else 0: the floating chat lines and messages stay above it.</summary>
    public static float Covers => Instance is { IsOpen: true } d ? d._covers : 0;
    private float _covers;

    // ---- life -------------------------------------------------------------------------------------------------

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        AddChild(_speech = new StorySpeech(HostBody));
        _root = UiKit.TalkPanel(Width);
        _root.GuiInput += OnPanelInput;
        AddChild(_root);
        var col = UiKit.VBox(8);
        col.MouseFilter = Control.MouseFilterEnum.Pass;
        _root.AddChild(col);

        var head = _head = UiKit.HBox(8);
        head.MouseFilter = Control.MouseFilterEnum.Pass;
        _name = UiKit.Text("", UiTheme.FontBody, UiTheme.Story, bold: true);
        _name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_name);
        _skip = UiKit.Button("Skip");
        _skip.FocusMode = Control.FocusModeEnum.None;   // the pad's way is B; the focus is the answers'
        _skip.Pressed += Skip;
        head.AddChild(_skip);
        col.AddChild(head);

        _echo = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        col.AddChild(_echo);
        _text = UiKit.Text("", UiTheme.FontSpeech, UiTheme.Text, wrap: true);
        _text.VisibleCharactersBehavior = TextServer.VisibleCharactersBehavior.CharsAfterShaping;   // typing never re-wraps the lines
        _text.CustomMinimumSize = new Vector2(0, 56);   // two lines: the panel does not jump between a short and a long one
        col.AddChild(_text);
        for (int i = 0; i < _answers.Length; i++)
        {
            int row = i;
            var b = _answers[i] = UiKit.Answer("");
            b.Visible = false;
            b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            b.Pressed += () => PickRow(row);
            col.AddChild(b);
        }
        _hint = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, align: HorizontalAlignment.Right);
        col.AddChild(_hint);

        StoryHooks.Talk = Play;
        StoryHooks.Choice = Play;
        if (StoryService.Instance is { } story)
        {
            story.SceneMoved += OnMoved;
            story.SceneAnswered += OnAnswered;
            story.Overheard += Overhear;
        }
        PlayerInput.DeviceChanged += Hints;
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        Shut();
        if (StoryHooks.Talk == Play) StoryHooks.Talk = null;
        if (StoryHooks.Choice == Play) StoryHooks.Choice = null;
        if (StoryService.Instance is { } story)
        {
            story.SceneMoved -= OnMoved;
            story.SceneAnswered -= OnAnswered;
            story.Overheard -= Overhear;
        }
        PlayerInput.DeviceChanged -= Hints;
    }

    // ---- leading ---------------------------------------------------------------------------------------------

    /// <summary>The story's talk or choice, this player its host: opened at the next free moment (<see cref="Free"/>).</summary>
    public void Play(StoryCue cue)
    {
        if (StoryScenes.Of(cue.Step) == null)
        {
            GD.Print($"[story] no scene is written for step {cue.StepIndex + 1} of {cue.Mission.Id}: done");
            cue.Done();
            return;
        }
        _pending = cue;
        _toldToGetOut = false;
    }

    private bool Free(StoryCue cue)
    {
        if (Permissions.InMatch || _me() is not { } me || !IsInstanceValid(me) || me.KnockedOut || me.Downed) return false;
        if (me.Ride != RideKind.OnFoot)
        {
            // a talk takes the controls: never from someone driving or flying (a passenger's hands are free)
            if (!_toldToGetOut) Toast?.Invoke(cue.Step is TalkStep t ? $"Get off to talk to {StoryRules.CastName(t.Cast, StoryService.Instance!.MyFlag)}." : "Get off to decide.");
            _toldToGetOut = true;
            return false;
        }
        return !UiFocus.TextEntryActive && GameShell.Instance?.Top == null;
    }

    private void Open(StoryCue cue)
    {
        var story = StoryService.Instance!;
        _cue = cue;
        _scene = StoryScenes.Of(cue.Step)!;
        _run = new SceneRun(_scene, story.MyFlag);
        story.AskScene(cue, StoryService.SceneOpen);
        if (_run.Over)
        {
            Done();
            return;
        }
        Show(Mode.Leads);
        _focused = true;
        UiFocus.Set(this, true);
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        ShowBeat(_run.Beat);
    }

    /// <summary>Goes on: the rest of the line first, then the next one or the end. False when there is nothing to go on to (an answer is wanted, not leading).</summary>
    public bool Advance()
    {
        if (!Leads) return false;
        if (!_speech.Finished)
        {
            _speech.Finish();
            return true;
        }
        if (_run!.Asks) return false;
        _run.Next();
        Moved();
        return true;
    }

    /// <summary>Gives the answer on row <paramref name="row"/> (0-2) of the panel; false when it does not stand there yet.</summary>
    public bool PickRow(int row)
    {
        if (!AnswersOpen || row < 0 || row >= _answers.Length || !_answers[row].Visible) return false;
        int beat = _run!.Beat, option = _option[row];
        var answer = _run.Now!.Options[option];
        if (!_run.Pick(option)) return false;
        SetEcho($"You: {Worded(answer.Text)}");
        if (_cue!.Step is ChoiceStep choice)
        {
            Done(choice.Options[option]);
            return true;
        }
        StoryService.Instance?.AskPick(_cue, beat, option);
        // refused at once (offline): the cue is dropped and the panel closes by itself
        if (_cue is { Live: true }) Moved(keepEcho: true);
        return true;
    }

    /// <summary>The first press asks, a second within <see cref="SkipSeconds"/> passes over the lines to the next question or the end.</summary>
    public void Skip()
    {
        if (!Leads || _run!.Asks && _speech.Finished) return;
        if (GameClock.Now > _skipUntil)
        {
            _skipUntil = GameClock.Now + SkipSeconds;
            Hints();
            return;
        }
        _skipUntil = 0;
        _run.SkipLines();
        Moved();
        if (Leads) _speech.Finish();
    }

    private void Moved(bool keepEcho = false)
    {
        if (_run!.Over)
        {
            Done();
            return;
        }
        if (!keepEcho) SetEcho("");
        StoryService.Instance?.AskScene(_cue!, _run.Beat);
        if (Leads) ShowBeat(_run.Beat);
    }

    private void Done(string option = "")
    {
        var cue = _cue;
        Shut();
        cue?.Done(option);
    }

    // ---- watching a host's scene ---------------------------------------------------------------------------------

    private void OnMoved(string mission, int step, int beat, int offers)
    {
        if (Overhears) Shut();
        if (_mode is Mode.Leads or Mode.Captions) return;
        if (beat < 0)
        {
            // the host is done: what was said last stays a moment
            if (Watches && _watching == (mission, step)) _closeAt = GameClock.Now + (_echo.Visible ? LingerAnswer : LingerSeconds);
            return;
        }
        if (!Watch(mission, step) || beat >= _scene!.Beats.Length) return;
        _offers = offers;
        // the answer stays over the line it led to, not longer
        if (_echo.Visible && !_echoNew) SetEcho("");
        _echoNew = false;
        ShowBeat(beat);
    }

    private bool _echoNew;

    private void OnAnswered(string mission, int step, int beat, int option)
    {
        if (Overhears) Shut();
        if (_mode is Mode.Leads or Mode.Captions || !Watch(mission, step)) return;
        if (beat < 0 || beat >= _scene!.Beats.Length || option < 0 || option >= _scene.Beats[beat].Options.Length) return;
        SetEcho($"{HostName}: {Worded(_scene.Beats[beat].Options[option].Text)}");
        _echoNew = true;
        // answered while the line was still typing here: it stands whole, and its answers do not come back
        _speech.Finish();
        _text.VisibleCharacters = _speech.Shown;
        _ready = true;
        foreach (var b in _answers) b.Visible = false;
        Hints();
    }

    /// <summary>The panel shows this mission's step of the host's; false when it has no scene.</summary>
    private bool Watch(string mission, int step)
    {
        _closeAt = 0;
        if (Watches && _watching == (mission, step)) return true;
        if (AdventureService.Instance?.Quests.Resolve(mission) is not { } def || step < 0 || step >= def.Steps.Length
            || StoryScenes.Of(def.Steps[step]) is not { } scene) return false;
        _scene = scene;
        _watching = (mission, step);
        SetEcho("");
        _echoNew = false;
        Show(Mode.Watches);
        return true;
    }

    // ---- captions (a cutscene's subtitles) --------------------------------------------------------------------------

    /// <summary>
    /// Shows one line as a subtitle, with its voice (step 4's cutscenes): no hint, nothing to press, nothing taken from the player.
    /// Returns how long it takes to say. The next call replaces it; <see cref="EndCaptions"/> closes the panel. Not while a talk is led.
    /// </summary>
    public float Caption(string speaker, string text)
    {
        if (Leads) return 0;
        _overhears = false;
        Subtitle(speaker, text, flat: false);
        return _speech.Seconds;
    }

    private void Subtitle(string speaker, string text, bool flat)
    {
        _scene = new StoryScene("caption", [new StoryBeat(speaker, text)]);
        SetEcho("");
        if (_mode != Mode.Captions) Show(Mode.Captions);
        _closeAt = 0;
        ShowBeat(0, flat);
    }

    /// <summary>A line said on the way (#2662): shown and heard while the player goes on; dropped when something else is said or played.</summary>
    private void Overhear(BanterLine line) => Overhear(line.Speaker, line.Text, flat: false);

    /// <summary>A call answered (#2662): the caller's line, heard without a place. False when something else is said or played: nothing was heard.</summary>
    public bool OnThePhone(StoryCall call) => Overhear(call.Cast, call.Line, flat: true);

    private bool Overhear(string speaker, string text, bool flat)
    {
        if (IsOpen && !Overhears || StoryCutscenePlayer.Instance is { Active: true } || Permissions.InMatch) return false;
        Subtitle(speaker, text, flat);
        _overhears = true;
        _closeAt = GameClock.Now + CutTiming.SecondsOf(new CutLine(speaker, text));
        return true;
    }

    public void EndCaptions()
    {
        if (_mode == Mode.Captions) Shut();
    }

    // ---- the panel ------------------------------------------------------------------------------------------------

    private void Show(Mode mode)
    {
        _mode = mode;
        _closeAt = _skipUntil = 0;
        _name.Text = _text.Text = _said = "";
        SetEcho("");
        // never wider than the screen (a phone upright, a small window)
        _root.CustomMinimumSize = new Vector2(Mathf.Min(Width, _root.GetViewportRect().Size.X - 32), 0);
        _root.MouseFilter = mode == Mode.Leads ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        _skip.Visible = mode == Mode.Leads;
        _root.Visible = true;
        UiMotion.Open(_root);
        _root.Visible = true;   // a close it cut short has just hidden it
    }

    private void Shut()
    {
        _run = null;
        _cue = null;
        _scene = null;
        if (_mode == Mode.Shut) return;
        _mode = Mode.Shut;
        _speech.Release();
        foreach (var b in _answers) b.Visible = false;
        if (_focused)
        {
            _focused = false;
            UiFocus.Set(this, false);
            // the press that ended the talk is still down: it must not jump, strike or crouch
            PlayerInput.HoldOff();
            // a menu opened over the talk keeps the mouse
            if (GameShell.Instance?.Top == null) MouseCapture.Capture();
        }
        if (IsInsideTree()) UiMotion.Close(_root, () => _root.Visible = false);
        else _root.Visible = false;
    }

    private void ShowBeat(int beat, bool flat = false)
    {
        var b = _scene!.Beats[beat];
        _said = Worded(b.Text);
        _name.Text = b.Speaker == StoryScene.You ? HostName : StoryCast.Get(b.Speaker)?.Shown(StoryService.Instance is { } told ? told.MyFlag : null) ?? "";
        _head.Visible = _name.Text.Length > 0 || Leads && b.Options.Length == 0;   // a bare choice has no name and nothing to skip
        _text.Text = _said;
        _text.VisibleCharacters = 0;
        _ready = false;
        foreach (var a in _answers) a.Visible = false;
        _speech.Say(b.Speaker, _said, flat);
        _beat = b;
        Hints();
    }

    private StoryBeat? _beat;

    /// <summary>The line stands: its answers show (a watcher sees them greyed), the first one focused for the pad.</summary>
    private void LineStands()
    {
        _ready = true;
        _answersAt = GameClock.Now + AnswerGuard;
        int row = 0;
        for (int i = 0; i < _beat!.Options.Length && row < _answers.Length; i++)
        {
            if (Leads ? !_run!.Offers(i) : (_offers >> i & 1) == 0) continue;
            var a = _answers[row];
            _option[row] = i;
            a.Text = $"{row + 1}  {Worded(_beat.Options[i].Text)}";
            a.Disabled = !Leads;
            a.MouseFilter = Leads ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
            a.FocusMode = Leads ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
            a.Visible = true;
            row++;
        }
        if (row > 0 && Leads) _answers[0].GrabFocus();
        Hints();
    }

    /// <summary>The footer: what to press now on the device in hand, or whose turn it is. On a change only.</summary>
    private void Hints()
    {
        if (_mode == Mode.Shut) return;
        bool asks = _ready && (Leads ? _run?.Asks == true : _answers[0].Visible);
        bool armed = Leads && GameClock.Now <= _skipUntil;
        _skip.Text = armed ? "Skip?" : "Skip";
        _skip.Disabled = asks;
        _hint.Text = _mode switch
        {
            Mode.Captions => "",
            Mode.Watches => asks ? $"{HostName} decides" : $"{HostName} leads this talk",
            _ when armed => InputHints.Touch ? "Tap Skip again to skip" : $"{BackLabel} again to skip",
            _ when asks => InputHints.Touch ? "Tap an answer" : InputHints.Pad ? $"[{InputHints.Button(JoyButton.A)}] Answer" : $"[1-{_answers.Count(b => b.Visible)}] Answer",
            _ when InputHints.Touch => "Tap to go on",
            _ => $"{InputHints.Prompt(PlayerInput.InteractMount, "Go on")}    {BackLabel} Skip",
        };
        _hint.Visible = _hint.Text.Length > 0;
    }

    private static string BackLabel => $"[{(InputHints.Pad ? InputHints.Button(JoyButton.B) : InputHints.Keyboard(Key.Escape))}]";

    private void SetEcho(string text)
    {
        _echo.Text = text;
        _echo.Visible = text.Length > 0;
    }

    /// <summary>The attempt's host when that is someone else: as the scene's messages say (the section with it comes later), or, for a cutscene's captions, the section's.</summary>
    private (long Peer, string Name)? OtherHost => _mode switch
    {
        Mode.Watches => StoryService.Instance?.SceneHost,
        Mode.Captions when AdventureService.Instance?.Mine.Get(QuestsProgress.Section).Joined is { } j => (j.Host, j.HostName),
        _ => null,
    };

    private string HostName => OtherHost is { } host
        ? host.Name.Length > 0 ? host.Name : "Your friend"
        : GameSettings.Current.PlayerName is { Length: > 0 } me ? me : "You";

    private string Worded(string text) => text.Contains(StoryScene.PlayerName) ? text.Replace(StoryScene.PlayerName, HostName) : text;

    /// <summary>A cutscene's own figure of the player (#2622): the voice of a caption's "you" comes from it, not from the body hidden meanwhile.</summary>
    public Func<Node3D?>? StageYou { get; set; }

    private Node3D? HostBody() => _mode == Mode.Captions && StageYou?.Invoke() is { } figure ? figure : OtherHost is { } host ? _body(host.Peer) : _me();

    // ---- each frame -------------------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (_pending is { } next && (_mode != Mode.Captions || _overhears))
        {
            if (!next.Live) _pending = null;
            else if (!Leads && Free(next))
            {
                _pending = null;
                if (IsOpen) Shut();
                Open(next);
            }
        }
        if (_mode == Mode.Shut) return;
        if (Leads && _cue is not { Live: true })
        {
            Shut();   // the story moved on without it: a failure, a refusal, the mission ended
            return;
        }
        if (Leads) KeepControls();
        double now = GameClock.Now;
        if (_text.VisibleCharacters != _speech.Shown) _text.VisibleCharacters = _speech.Shown;
        if (!_ready && _speech.Finished && _beat != null) LineStands();
        if (_skipUntil > 0 && now > _skipUntil)
        {
            _skipUntil = 0;
            Hints();
        }
        if (_closeAt > 0 && now > _closeAt)
        {
            Shut();
            return;
        }
        _covers = _root.GetViewportRect().Size.Y - _root.Position.Y;
        if (now < _nextCheck) return;
        _nextCheck = now + 0.25;
        if (Leads && Carried()) Leave();
    }

    /// <summary>
    /// A menu or the chat closed over the talk captured the mouse and took the focus: both are the talk's again, or a pad and
    /// the VR laser (off while the mouse is captured) could not answer.
    /// </summary>
    private void KeepControls()
    {
        if (!UiFocus.HeldOnlyBy(this) || GameShell.Instance?.Top != null) return;
        if (MouseCapture.Mode == Input.MouseModeEnum.Captured) MouseCapture.Mode = Input.MouseModeEnum.Visible;
        if (_ready && _answers[0].Visible && GetViewport().GuiGetFocusOwner() == null) _answers[0].GrabFocus();
    }

    /// <summary>The player was taken away from the talk: a match began, knocked out, or moved far from the one it talks to.</summary>
    private bool Carried()
    {
        if (Permissions.InMatch || _me() is not { } me || !IsInstanceValid(me) || me.KnockedOut || me.Downed) return true;
        return _cue!.Step is TalkStep talk && StoryService.Instance?.ShownMissionCast(talk.Cast) is { Follows: false } with
            && me.Global.HorizontalDistanceTo(with.At) > LeaveM;
    }

    private void Leave()
    {
        var cue = _cue!;
        StoryService.Instance?.AskScene(cue, StoryService.SceneShut);
        Shut();
        cue.Retry();
    }

    // ---- input: only while leading ----------------------------------------------------------------------------------

    private void OnPanelInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Advance();
    }

    public override void _Input(InputEvent e)
    {
        // a chat or a menu opened over the talk has its own keys
        if (!Leads || !UiFocus.HeldOnlyBy(this) || GameShell.Instance?.Top != null) return;
        int n = e is InputEventKey { Pressed: true, Echo: false } k
            ? k.Keycode switch { Key.Key1 or Key.Kp1 => 1, Key.Key2 or Key.Kp2 => 2, Key.Key3 or Key.Kp3 => 3, _ => 0 } : 0;
        bool asks = _run!.Asks && _speech.Finished;
        if (n > 0) PickRow(n - 1);
        else if (e.IsActionPressed("ui_cancel"))
        {
            // nothing to skip at a question: Esc is the pause menu's there (the question is still there after it)
            if (asks && e.IsActionPressed(PlayerInput.Menu)) return;
            Skip();
        }
        else if (asks)
        {
            // the answers' own keys pass (the focus moves and presses them); the interact key does not reach the world behind
            if (!e.IsActionPressed(PlayerInput.InteractMount)) return;
        }
        else if (e.IsActionPressed(PlayerInput.InteractMount) || e.IsActionPressed("ui_accept")
                 || XR.XrSession.Active && e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder }) Advance();
        else return;
        GetViewport().SetInputAsHandled();
    }

    /// <summary>
    /// What the answers left over (this node is asked before the world): the keys of a mode or a ride do not take the player out of
    /// the talk. Here and not in <see cref="_Input"/>, for the pad's D-pad down is creative mode's and the answers' both.
    /// </summary>
    public override void _UnhandledInput(InputEvent e)
    {
        if (!Leads || !UiFocus.HeldOnlyBy(this) || GameShell.Instance?.Top != null) return;
        if (e.IsAction(PlayerInput.ToggleMode) || e.IsAction(PlayerInput.Spectator) || e.IsAction(PlayerInput.RideMenu)) GetViewport().SetInputAsHandled();
    }
}
