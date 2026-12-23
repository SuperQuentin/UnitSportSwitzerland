using Godot;
using UnitSport.Audio;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Occasions.Festivals.Fasnacht;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The player's side of asking the ballroom's DJ for a song (#2342, playtest note 5): E at the booth during a party opens the song list (<see cref="SidePicker"/>, the
/// bar's), E on a song asks; the DJ then hands over his headphones (<see cref="FurconPhones"/>, a second): the song asked for is heard in them, by this player only, the
/// room's plays on behind them, quiet and dull (<see cref="RadioSpeaker.Under"/>), and a record turns at the right of the view with a paw for every beat that comes round to the needle. Use or jump on each, about ten seconds; the server grades (<see cref="FurconService.ServeSongTaps"/>).
/// Also the ballroom's line "now playing ..., asked for by ...", and the beat the DJ nods to. Nothing is built per frame; the record is drawn only while it turns.
/// </summary>
public partial class FurconDj : CanvasLayer
{
    public enum Phase { Idle, Choosing, Asking, Playing, Sent }

    /// <summary>How far from the booth's front E reaches, m, and how far one may step while playing.</summary>
    private const float Reach = 1.8f, Stay = 2.3f;

    /// <summary>How loud the headphones are (a room's party is far louder), and how long they take to close over the ears and to open again, s.</summary>
    private const float Loud = 0.6f, Closing = 0.45f;

    public static FurconDj? Instance { get; private set; }

    private readonly Func<FootPlayer?> _player;
    private readonly SidePicker _menu = new();
    private readonly HandsTaken _hands = new();
    private readonly View _view;
    private readonly AudioStreamPlayer _tick = new() { Name = "Tick", VolumeDb = -8 };
    private Label _now = null!;
    private RadioSpeaker? _phones;
    private readonly List<CdInfo> _songs = [];
    private PickRow[] _rows = [];
    private SongAudition _audition = new(1, 120);
    private bool[] _taken = [];
    private readonly List<double> _taps = [];
    private double _t0, _since, _waitTill, _phaseAt, _gradeAt = double.NegativeInfinity;
    private int _cd = -1, _sel, _count, _hits;
    private bool _useWas, _stale = true;
    private float _worn;
    private string _title = "", _grade = "", _hits_ = "", _hint = "", _nowText = "";
    private Color _gradeColour = UiTheme.Text;

    public Phase State { get; private set; }

    /// <summary>What the checks read.</summary>
    public SidePicker Menu => _menu;
    public SongAudition Audition => _audition;
    public double SongTime => GameClock.Now - _t0;
    public int Hits => _hits;
    public RadioSpeaker? Phones => _phones;

    /// <summary>How far the headphones are over the ears, 0..1: the song in them comes up as the room goes under.</summary>
    public float Worn => _worn;
    public string NowText => _now.Visible ? _now.Text : "";
    public CdInfo? Picked => _sel >= 0 && _sel < _songs.Count ? _songs[_sel] : null;
    public Rect2 Panel => _view.GetGlobalRect();

    public FurconDj(Func<FootPlayer?> player)
    {
        _player = player;
        Name = "FurconDj";
        Layer = 5;
        _view = new View { Name = "Record", Game = this, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    }

    public FurconDj() : this(() => null) { }

    public override void _EnterTree()
    {
        Instance = this;
        FurconHost.Beat = Beat;
    }

    public override void _ExitTree()
    {
        if (Instance != this) return;
        Instance = null;
        FurconHost.Beat = null;
        if (_phones != null && IsInstanceValid(_phones)) _phones.QueueFree();
        if (FurconStage.Instance?.Speaker is { } room && IsInstanceValid(room)) room.Under = 0;
    }

    public override void _Ready()
    {
        AddChild(_menu);
        _menu.Moved += () => { _sel = _menu.Selected; InteriorManager.Instance?.RefreshPrompt(); };
        _menu.Accepted += Ask;
        _menu.Left += () => Go(Phase.Idle);
        AddChild(_view);
        _tick.Bus = SfxBus.Name;
        AddChild(_tick);
        // one line under the clock, where the contest's line stands when there is one
        _now = new Label { Name = "NowPlaying", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, Theme = UiTheme.Get(), HorizontalAlignment = HorizontalAlignment.Center };
        _now.AddThemeFontSizeOverride("font_size", UiTheme.FontBody);
        _now.AddThemeConstantOverride("outline_size", 6);
        _now.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.7f));
        _now.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _now.Position = new Vector2(-400, 64);
        _now.Size = new Vector2(800, 32);
        AddChild(_now);
        PlayerInput.DeviceChanged += Hint;
        TreeExiting += () => PlayerInput.DeviceChanged -= Hint;
        if (FurconService.Instance is not { } svc) return;
        svc.AuditionGiven += Begin;
        svc.DjAnswered += OnAnswer;
        svc.RequestsChanged += () => _stale = true;
        svc.SongChanged += OnSong;
    }

    // ---- the booth ------------------------------------------------------------------------------------

    private static int BoothAt(FootPlayer p, float reach)
    {
        if (!p.Indoors || InteriorManager.Instance is not { Current: { Type: BuildingType.ConHotel } layout, CurrentNode: { } node }) return -1;
        return Loot.LootService.NearestOf(p, layout, node, t => t == FurnitureType.DjBooth, reach, facing: reach <= Reach);
    }

    /// <summary>The DJ takes songs now: a party, and neither the contest nor the puppets.</summary>
    private static bool Open(FurconService svc) => svc.State.On && PartyRules.PartyOn(svc.State.Now) && svc.Contest.Phase == ContestPhase.Closed
        && !svc.State.Now.Any(i => i.Activity is FurconActivity.DanceContest or FurconActivity.PuppetShow);

    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (Instance is not { State: Phase.Idle or Phase.Choosing } dj || FurconService.Instance is not { } svc || !Open(svc) || BoothAt(p, Reach) is not (>= 0 and var i)) return null;
        string text = dj.State == Phase.Choosing && dj.Picked is { } cd ? $"Ask for {SongRules.Short(cd.Title, 40)}" : "Ask the DJ for a song";
        return new Interaction(InputHints.Prompt(PlayerInput.InteractMount, text), Outline.Piece(InteriorManager.Instance!.CurrentNode!, i));
    }

    public static bool TryUse(FootPlayer p)
    {
        if (Instance is not { } dj || FurconService.Instance is not { } svc || !Open(svc) || BoothAt(p, Reach) < 0) return false;
        if (dj.State == Phase.Idle) dj.Talk();
        else if (dj.State == Phase.Choosing) dj.Ask();
        return true;
    }

    /// <summary>Checks: the list told anew, as when a song comes on.</summary>
    internal void Retell() => _stale = true;

    private void Talk()
    {
        List();
        string hello = _songs.Count == 0 ? "Hey! Only the house beat today, sorry." : Wait > 0 ? "You again! Have a look, it is nearly your turn." : "Hey! What do you want to hear? Show me you feel it.";
        FurconHost.Dj?.Say(hello);
        _menu.Open("The DJ's songs", hello, _rows, _sel, "ask for it");
        _sel = _menu.Selected;
        ShowWait();
        Go(Phase.Choosing);
    }

    private double Wait => Math.Max(0, _waitTill - FurconService.WaitNow());

    private void ShowWait()
    {
        int s = (int)Math.Ceiling(Wait);
        _menu.Status(s > 0 ? $"Ask again in {s} s" : "Tap along with the song and it plays next", s > 0 ? UiTheme.Warn : UiTheme.Good);
    }

    /// <summary>The songs as they stand: by title, with what is on or waiting marked. The pick stays on its song, wherever that is now.</summary>
    private void List()
    {
        var svc = FurconService.Instance!;
        int picked = Picked?.Id ?? -1;
        _songs.Clear();
        if (CdLibrary.Instance is { } lib) _songs.AddRange(lib.All.Values.Where(FurconService.Askable).OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase));
        _sel = Math.Max(0, _songs.FindIndex(c => c.Id == picked));
        _rows = [.. _songs.Select(c => new PickRow(c.Title,
            c.Id == svc.SongId ? "on now" : svc.AskedBy(c.Id) != null ? "waiting" : FormattableString.Invariant($"{(int)c.Duration / 60}:{(int)c.Duration % 60:00}"),
            FormattableString.Invariant($"{c.Bpm:F0} beats a minute, {Feel(c.Style)}") + (svc.AskedBy(c.Id) is { } who ? $", asked for by {who}" : "")))];
        _stale = false;
    }

    private static string Feel(MusicStyle s) => s switch { MusicStyle.HipHop => "hip hop", MusicStyle.RatDance => "rat dance", _ => s.ToString().ToLowerInvariant() };

    private void Ask()
    {
        if (State != Phase.Choosing || Picked is not { } cd) return;
        Go(Phase.Asking);
        FurconService.Instance?.AskSong(cd.Id);
    }

    private void Go(Phase phase)
    {
        State = phase;
        _phaseAt = GameClock.Now;
        InteriorManager.Instance?.RefreshPrompt();   // E does something else now
    }

    private void OnAnswer(long peer, bool yes, string line, double wait)
    {
        if (FurconService.Instance is not { } svc || peer != svc.LocalPeerId) return;
        _waitTill = FurconService.WaitNow() + wait;
        if (State == Phase.Asking && !yes)
        {
            // not now: he says why, the list stays
            Go(Phase.Choosing);
            _menu.Says(line);
            ShowWait();
            return;
        }
        End();
    }

    private void OnSong()
    {
        _stale = true;
        if (FurconService.Instance is { } svc && svc.AskedBy(svc.SongId) is { } who) FurconHost.Dj?.Say($"This one is for {who}!", HostMove.Yes);
    }

    private float? Beat()
    {
        if (FurconService.Instance is not { SongId: >= 0 } svc || !RadioBody.BeatOf(svc.SongId, svc.SongStart, ClockSync.ServerNow, out float phase, out _, out _, out _)) return null;
        return phase;
    }

    // ---- the record -----------------------------------------------------------------------------------

    private void Begin(int cdId, int seed)
    {
        if (State != Phase.Asking || CdLibrary.Instance?.Find(cdId) is not { } cd || _player() is not { } me) return;
        _menu.Close();
        _cd = cdId;
        _audition = new SongAudition(seed, cd.Bpm);
        _taken = new bool[_audition.Due.Length];
        _taps.Clear();
        _hits = 0;
        _count = -1;
        _useWas = true;   // a press that began before is no tap
        _title = SongRules.Short(cd.Title, 34);
        _grade = "";
        Hits_();
        Hint();
        // the first count comes once the headphones are on
        _t0 = GameClock.Now + SongRules.Handover;
        Go(Phase.Playing);
        // in the headphones: the song asked for, from a bar in full swing, at its own loudness wherever the head turns
        if (_phones == null || !IsInstanceValid(_phones))
        {
            _phones = new RadioSpeaker { Name = "DjHeadphones", Position = new Vector3(0, 1.6f, 0), Reach = 200f, Volume = 0f };
            me.AddChild(_phones);
            _phones.AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled;
        }
        _phones.CdId = cd.Id;
        _phones.Length = cd.Duration;
        _phones.StartedAt = ClockSync.ServerNow - SongAudition.From(cd.Duration, cd.Bpm, cd.BeatOffset, cd.Analysis?.Downbeat ?? 0, _audition.Seconds) + SongRules.Handover;
        _phones.On = true;
        _view.Visible = true;
    }

    private void Hits_() => _hits_ = $"{_hits} of {_taken.Length} paws";

    private void Hint() => _hint = InputHints.Prompt(PlayerInput.UseItem, "or ") + InputHints.Prompt(PlayerInput.Jump, "as each paw meets the needle   ")
        + InputHints.Prompt(InputHints.Pad ? "ui_cancel" : PlayerInput.Menu, "give up");

    /// <summary>A tap on the record (real input, and the checks): graded here for the word on the screen; the server grades again.</summary>
    public void Tap()
    {
        if (State != Phase.Playing) return;
        double t = SongTime;
        if (t < 0 || _taps.Count > 0 && t - _taps[^1] < SongRules.FastestTap + 0.01) return;
        _taps.Add(t);
        int i = SongRules.Nearest(_audition, _taken, t);
        var g = i < 0 ? GuggenGrade.Miss : GuggenRules.GradeOff(t - _audition.Due[i], _audition.Step);
        if (g != GuggenGrade.Miss) { _taken[i] = true; _hits++; Hits_(); }
        _gradeAt = GameClock.Now;
        (_grade, _gradeColour) = g switch { GuggenGrade.Perfect => ("PERFECT", UiTheme.Amber), GuggenGrade.Good => ("GOOD", UiTheme.Good), _ => ("OFF", UiTheme.Bad) };
        if (g != GuggenGrade.Miss) Click(1.8f, -4f);
    }

    private void Click(float pitch, float db)
    {
        var (stream, p, jitter) = SfxSynth.TickBank.Pick(Random.Shared);
        _tick.Stream = stream;
        _tick.PitchScale = p * pitch;
        _tick.VolumeDb = db + jitter;
        _tick.Play();
    }

    private void Leave()
    {
        FurconService.Instance?.SendSongTaps("");
        End();
    }

    /// <summary>Over the ears or off them, eased both ways: the one song up as the other goes under. The room's own song and level are never touched.</summary>
    private void Close(float dt)
    {
        float want = State == Phase.Sent || State == Phase.Playing && SongTime > -Closing ? 1 : 0;
        if (_worn == want && want == 0) return;
        _worn = Mathf.MoveToward(_worn, want, dt / Closing);
        if (FurconStage.Instance?.Speaker is { } room && IsInstanceValid(room)) room.Under = _worn;
        if (_phones == null || !IsInstanceValid(_phones)) return;
        _phones.Volume = Loud * _worn;
        if (_worn == 0) _phones.On = false;
    }

    /// <summary>The headphones off, whatever it was.</summary>
    private void End()
    {
        _menu.Close();
        _view.Visible = false;
        if (_worn == 0 && _phones != null && IsInstanceValid(_phones)) _phones.On = false;   // else as they come off (Close)
        if (State == Phase.Playing && _player() is { } me && IsInstanceValid(me)) me.JumpTaken = false;
        Go(Phase.Idle);
    }

    public override void _Input(InputEvent e)
    {
        // Esc / B gives the headphones back, and opens no pause menu
        if (State != Phase.Playing || UiFocus.TextEntryActive || MouseCapture.Mode == Input.MouseModeEnum.Visible || !e.IsPressed() || e.IsEcho()) return;
        if (!e.IsActionPressed("ui_cancel") && !e.IsActionPressed(PlayerInput.Menu)) return;
        Leave();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        var me = _player();
        _hands.Step(me, State != Phase.Idle);
        if (State == Phase.Playing)
        {
            if (me == null || !IsInstanceValid(me)) { Leave(); return; }
            Play(me);
        }
        Close((float)delta);
        _since += delta;
        if (_since < 0.25) return;
        _since = 0;
        Look(me);
    }

    private void Play(FootPlayer me)
    {
        me.JumpTaken = true;   // jump is a tap now
        double t = SongTime;
        int count = (int)Math.Floor(t / _audition.Step);
        if (count != _count)
        {
            _count = count;
            if (count is >= 0 and < SongAudition.LeadBeats) Click(count == 0 ? 1.4f : 1f, -6f);
        }
        bool free = !UiFocus.TextEntryActive && MouseCapture.Mode != Input.MouseModeEnum.Visible;
        bool use = free && (PlayerInput.Held(PlayerInput.UseItem) || PlayerInput.Held(PlayerInput.Jump) || PlayerInput.Strength(PlayerInput.TriggerRight) > 0.5f);
        if (use && !_useWas) Tap();
        _useWas = use;
        _view.QueueRedraw();
        if (t <= _audition.Seconds + 0.1) return;
        me.JumpTaken = false;
        Go(Phase.Sent);
        // never a tap at all is not walking off, it is a no: one tap off the beat says so
        FurconService.Instance?.SendSongTaps(_taps.Count > 0 ? GuggenWire.Encode(_taps) : "0");
    }

    private void Look(FootPlayer? me)
    {
        var svc = FurconService.Instance;
        bool here = svc != null && me != null && IsInstanceValid(me);
        switch (State)
        {
            case Phase.Choosing when !here || !Open(svc!) || BoothAt(me!, Stay) < 0: End(); break;
            case Phase.Choosing:
                if (_stale) { List(); _menu.Refresh(_rows, _sel); InteriorManager.Instance?.RefreshPrompt(); }
                ShowWait();
                break;
            case Phase.Playing when !here || me!.Down != 0 || BoothAt(me!, Stay) < 0: Leave(); break;
            case Phase.Asking or Phase.Sent when GameClock.Now - _phaseAt > 6: End(); break;   // no answer
        }
        string text = here && svc!.State.On && svc.Contest.Phase == ContestPhase.Closed && FurconStage.Instance?.InRoom(me!) == true && svc.AskedBy(svc.SongId) is { } who
            && CdLibrary.Instance?.Find(svc.SongId) is { } cd ? $"Now playing: {SongRules.Short(cd.Title, 50)}, asked for by {who}" : "";
        if (text == _nowText) return;
        _nowText = _now.Text = text;
        _now.Visible = text.Length > 0;
    }

    // ---- drawing --------------------------------------------------------------------------------------

    /// <summary>The record at the right edge, where the list was: paws on its groove come round clockwise to the needle at the top.</summary>
    private sealed partial class View : Control
    {
        public FurconDj Game = null!;

        private const float W = 340, H = 440, R = 122, Groove = 92;

        /// <summary>How far a paw turns in one count: eight counts to a round.</summary>
        private const float Turn = Mathf.Tau / 8;

        private static readonly Color Vinyl = new(0.09f, 0.09f, 0.12f), Line = new(1, 1, 1, 0.07f);
        private static readonly string[] Counts = ["4", "3", "2", "1"];

        public View()
        {
            SetAnchorsPreset(LayoutPreset.CenterRight);
            OffsetLeft = -W - 24;
            OffsetRight = -24;
            OffsetTop = -H / 2 - 65;   // where the list was
            OffsetBottom = H / 2 - 65;
        }

        public override void _Draw()
        {
            var g = Game;
            DrawStyleBox(_box ??= UiTheme.GlassPanel(0.82f, 12, 16), new Rect2(Vector2.Zero, new Vector2(W, H)));
            Text(g._title, 32, UiTheme.FontHeading, UiTheme.Text, true);
            Text("In the DJ's headphones: only you hear it", 54, UiTheme.FontSmall, UiTheme.TextDim, false);
            var c = new Vector2(W / 2, 212);
            double beat = g.SongTime / g._audition.Step;
            float pulse = MathF.Exp(-5f * (float)(beat - Math.Floor(beat)));
            DrawCircle(c, R, Vinyl);
            for (int i = 0; i < 4; i++) DrawArc(c, R - 8 - i * 17, 0, Mathf.Tau, 48, Line, 1);
            DrawArc(c, Groove, 0, Mathf.Tau, 64, new Color(1, 1, 1, 0.16f), 2);
            DrawCircle(c, 38, FurconBrand.Rose);
            // the label's mark turns with the record
            float spin = (float)(beat * Turn);
            DrawCircle(c + new Vector2(MathF.Sin(spin), -MathF.Cos(spin)) * 24, 6, FurconBrand.Teal);
            // the needle's place, at the top of the groove
            var needle = c + new Vector2(0, -Groove);
            DrawArc(needle, 21 + 4 * pulse, 0, Mathf.Tau, 32, UiTheme.Amber, 3);
            DrawLine(needle + new Vector2(0, -46), needle + new Vector2(0, -25), UiTheme.Amber, 4);
            var due = g._audition.Due;
            for (int i = 0; i < due.Length; i++)
            {
                double ahead = due[i] / g._audition.Step - beat;
                if (ahead > 6 || ahead < -1.2) continue;
                float a = (float)-ahead * Turn;
                var at = c + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * Groove;
                float fade = ahead > 5 ? (float)(6 - ahead) : ahead < 0 ? (float)Math.Max(0, 1 + ahead / 1.2) : 1f;
                Paw(at, a, new Color(g._taken[i] ? UiTheme.Good : ahead < -0.35 ? UiTheme.Bad : UiTheme.Text, fade));
            }
            if (beat < 0) Text("Put them on, then tap along", 360, UiTheme.FontBody, UiTheme.Amber, true);
            else if (beat < SongAudition.LeadBeats) Text(Counts[Math.Clamp((int)beat, 0, 3)], 226, UiTheme.FontTitle, UiTheme.Text, true);
            float age = (float)(GameClock.Now - g._gradeAt);
            if (g._grade.Length > 0 && age < 0.5f) Text(g._grade, 360, UiTheme.FontHeading, new Color(g._gradeColour, 1 - age * 1.6f), true);
            Text(g._hits_, 386, UiTheme.FontBody, UiTheme.TextDim, false);
            DrawMultilineString(UiTheme.Font, new Vector2(16, 408), g._hint, HorizontalAlignment.Center, W - 32, UiTheme.FontSmall, 2, UiTheme.TextDim);
        }

        private StyleBox? _box;

        private void Paw(Vector2 at, float turn, Color colour)
        {
            var x = new Vector2(MathF.Cos(turn), MathF.Sin(turn));
            var y = new Vector2(-x.Y, x.X);
            DrawCircle(at + y * 3, 9, colour);
            DrawCircle(at - x * 10 - y * 4, 4, colour);
            DrawCircle(at - x * 4 - y * 10, 4.2f, colour);
            DrawCircle(at + x * 4 - y * 10, 4.2f, colour);
            DrawCircle(at + x * 10 - y * 4, 4, colour);
        }

        private void Text(string s, float y, int size, Color colour, bool bold) =>
            DrawString(bold ? UiTheme.Bold : UiTheme.Font, new Vector2(12, y), s, HorizontalAlignment.Center, W - 24, size, colour);
    }
}
