using System;
using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The concert pogo (#1150): dancing at a concert, jump on the beat of the song as this player hears it (the PA's
/// distance delay and the sound card's latency taken off) and the dancer pogos. A hit puts the dancer into the Pogo emote
/// (<see cref="FootPlayer.DanceId"/>, replicated, so every peer sees the jump on the shared beat); two beats let go by
/// drop back to the normal dance. A singer (the Sing emote, #2501) scores the same without leaving it. While it runs the
/// jump press is the QTE's, not a jump (<see cref="FootPlayer.JumpTaken"/>). Nothing shows until the player taps in
/// rhythm, then a soft vignette in the top right corner pulses on the beat (<see cref="Cue"/>); a new best combo plays a
/// special move on every peer (<see cref="PogoBeat.TakeSpecial"/>), through <c>DanceId</c> alone. The score is this
/// screen's only: nothing on the wire. docs/notes/concert/sing-along.md.
/// </summary>
public partial class PogoQte : CanvasLayer
{
    private readonly Func<FootPlayer?> _local;
    private readonly Cue _view;
    private readonly PogoBeat _beat = new() { Stored = GameSettings.Current.PogoBest };
    private static int _pogoEmote = -1;
    private bool _ours, _held, _dirty;
    // the special move: waiting for the next bar, then playing until a bar
    private bool _pending;
    private int _pendingBar, _specialId, _resumeId, _endBar;
    private PogoSpecial _kind;
    private PogoSpecial? _lastKind;
    private uint _specials;

    /// <summary>The best combo is written to the player's settings. A check turns this off: it must not write the real ones.</summary>
    internal static bool KeepBest = true;

    public PogoQte(Func<FootPlayer?> local)
    {
        _local = local;
        Layer = 7;
        Name = "PogoQte";
        _view = new Cue { MouseFilter = Control.MouseFilterEnum.Ignore, Beat = _beat };
        _view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_view);
    }

    /// <summary>The judge, and whether the cue shows: for the probe.</summary>
    internal PogoBeat Judge => _beat;
    internal bool Showing => _view.Visible && _view.Level > 0.01f;
    internal Cue View => _view;

    /// <summary>The special move playing now (its <see cref="FootPlayer.DanceId"/>, 0 none) or waiting for its bar, for the probe.</summary>
    internal int SpecialId => _specialId;
    internal bool SpecialPending => _pending;

    /// <summary>The Pogo emote's <see cref="FootPlayer.DanceId"/>.</summary>
    public static int PogoDanceId
    {
        get
        {
            if (_pogoEmote < 0)
                for (int i = 0; i < Avatar.HumanMeshBuilder.EmoteCount; i++)
                    if (Avatar.HumanMeshBuilder.EmoteName(i) == "Pogo") { _pogoEmote = i; break; }
            return FootPlayer.EmoteDanceBase + _pogoEmote;
        }
    }

    public override void _Process(double delta)
    {
        var p = _local();
        if (p != null && _specialId != 0 && p.DanceId != _specialId) EndSpecial(p, restore: false);   // E, the wheel, a fall: theirs now
        bool dancing = p != null && p.CanEmote && (p.DanceId == 1 || p.SingingAlong || _specialId != 0 || _ours && p.DanceId == PogoDanceId);
        if (p != null && _ours && p.DanceId != PogoDanceId && _specialId == 0) _ours = false;   // E, the wheel, a fall: theirs now
        if (!dancing || ConcertRig.MusicNear(p!.GlobalPosition) is not { } m || !Heard(m, out double beats, out double spb))
        {
            if (p != null && (_ours && p.DanceId == PogoDanceId || _specialId != 0)) p.DanceId = 0;   // walked out of the show mid-pogo
            if (p != null) { p.JumpTaken = false; if (_specialId != 0) EndSpecial(p, restore: false); }
            _ours = _pending = false;
            _beat.Reset();
            FlushBest();
            _view.Step(0.0, delta, false);
            return;
        }
        p.JumpTaken = true;
        bool down = PlayerInput.Held(PlayerInput.Jump);
        if (down && !_held && _beat.Press(beats, spb) != PogoGrade.Miss)
        {
            // a hit pogoes a dancer; a singer, or a special move, goes on as it is
            if (p.DanceId == 1) { p.DanceId = PogoDanceId; _ours = true; }
            if (_beat.Stored != GameSettings.Current.PogoBest) _dirty = true;
            if (_beat.TakeSpecial() && _specialId == 0 && !_pending) BeginSpecial(m);
        }
        _held = down;
        if (_beat.Tick(beats, spb) && _ours)
        {
            _ours = false;
            if (_specialId == 0) p.DanceId = 1;
            else if (_resumeId == PogoDanceId) _resumeId = 1;
        }
        if (_beat.Combo == 0) FlushBest();
        if (_pending || _specialId != 0) StepSpecial(p, m);
        _view.Step(beats, delta, true);
    }

    /// <summary>The run is over: a new best is kept (once, not at every hit).</summary>
    private void FlushBest()
    {
        if (!_dirty) return;
        _dirty = false;
        if (KeepBest) GameSettings.SavePogoBest(_beat.Stored);
        else GameSettings.Current.PogoBest = _beat.Stored;
    }

    /// <summary>The bar of the song's own clock, as the figure is drawn on it (not as it is heard, late).</summary>
    private static bool DrawnBar(Items.RadioManager.Music m, out int bar) =>
        m.BeatAt(Net.ClockSync.ServerNow, out _, out _, out bar, out _);

    /// <summary>A new best: picks the special move and waits for the next bar to start it on (a break set needs one that is a fourth).</summary>
    private void BeginSpecial(Items.RadioManager.Music m)
    {
        if (!DrawnBar(m, out int bar)) return;
        _pendingBar = bar;
        _kind = PogoBeat.PickSpecial(_lastKind, ((bar + 1) & 3) == 0, _specials++ + (uint)bar);
        _lastKind = _kind;
        _pending = true;
    }

    private void StepSpecial(FootPlayer p, Items.RadioManager.Music m)
    {
        if (!DrawnBar(m, out int bar)) return;
        if (_pending)
        {
            if (bar <= _pendingBar) return;
            _pending = false;
            string name = _kind switch
            {
                PogoSpecial.SpinJump => "Spin jump", PogoSpecial.StarJump => "Star jump", PogoSpecial.KneeSlide => "Knee slide",
                _ => (_specials & 1) == 0 ? "Windmill" : "Headspin",
            };
            // back to what the dancer was doing: the dance, the pogo or the song
            _resumeId = _ours ? PogoDanceId : p.DanceId;
            _specialId = FootPlayer.EmoteDanceBase + Avatar.HumanMeshBuilder.EmoteIndex(name);
            _endBar = bar + (_kind switch { PogoSpecial.KneeSlide => 1, PogoSpecial.Break => 4, _ => 2 });
            p.DanceId = _specialId;
            p.SetHeldFace(FaceExpression.Starstruck);   // sparkles over the head, on every peer
        }
        else if (bar >= _endBar) EndSpecial(p, restore: true);
    }

    private void EndSpecial(FootPlayer p, bool restore)
    {
        if (restore) p.DanceId = _resumeId;
        _specialId = 0;
        if (p.HeldExpression == FaceExpression.Starstruck) p.SetHeldFace(FaceExpression.Neutral);
    }

    /// <summary>
    /// The beat count where this player's ears are in the song, and the beat's length: the song's
    /// clock less the loudest hang's delay and the output latency.
    /// </summary>
    internal static bool Heard(Items.RadioManager.Music m, out double beats, out double secondsPerBeat)
    {
        beats = secondsPerBeat = 0;
        double late = AudioServer.GetOutputLatency();
        if (m.Source.GetParent() is ConcertMusic music)
        {
            float db = float.NegativeInfinity;
            foreach (var s in music.Speakers)
                if (s.Heard.Db > db) { db = s.Heard.Db; late = s.Heard.Delay + AudioServer.GetOutputLatency(); }
        }
        double t = Net.ClockSync.ServerNow - late;
        if (!m.BeatAt(t, out float phase, out int beat, out _, out _) || !m.BeatAt(t - 0.25, out float phase0, out int beat0, out _, out _))
            return false;
        beats = beat + phase;
        double step = beats - (beat0 + phase0);
        if (step <= 0.01) return false;   // a song's first moment, or a seek
        secondsPerBeat = 0.25 / step;
        return true;
    }

    /// <summary>
    /// The rhythm cue (#2501): nothing until the player taps in rhythm (<see cref="PogoBeat.Cueing"/>), then a soft coloured
    /// vignette in the top right corner (a radial falloff from the corner: no edge), pulsing on each beat, its colour the last grade
    /// (gold Perfect, green Good, a muted red for a miss), a little stronger with the combo, gone about two seconds after the tapping
    /// stops. A small combo number from x4. No grade words, no hint. Under Reduce motion it holds still.
    /// </summary>
    internal sealed partial class Cue : Control
    {
        public PogoBeat Beat = null!;
        /// <summary>0..1 how much of the cue shows.</summary>
        public float Level { get; private set; }
        internal Color Tint => _tint;

        private const float FadeInSeconds = 0.35f, FadeOutSeconds = 2f, MissSeconds = 0.7f;
        private static readonly Color Gold = new(0.98f, 0.84f, 0.18f), Green = new(0.45f, 0.95f, 0.5f), Red = new(0.78f, 0.27f, 0.24f);
        private static readonly StringName UTint = "tint", UStrength = "strength", UPulse = "pulse", UAspect = "aspect";
        private static Shader? _shader;

        private ColorRect _glow = null!;
        private Label _combo = null!;
        private ShaderMaterial _material = null!;
        private Color _tint = Gold, _grade = Gold;
        private int _shownBeat = int.MinValue, _shownCombo = -1;
        private float _miss, _aspect = -1f;

        public override void _Ready()
        {
            Name = "Cue";
            _material = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code } };
            AddChild(_glow = new ColorRect { Name = "Glow", Color = Colors.White, MouseFilter = MouseFilterEnum.Ignore, Material = _material });
            _glow.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(_combo = new Label
            {
                Name = "Combo", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right, Visible = false,
                LabelSettings = new LabelSettings { Font = UiTheme.Bold, FontSize = UiTheme.FontHeading, OutlineSize = 4, OutlineColor = new Color(0, 0, 0, 0.55f) },
            });
            _combo.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
            _combo.OffsetLeft = -160f; _combo.OffsetRight = -26f; _combo.OffsetTop = 20f; _combo.OffsetBottom = 52f;
            Visible = false;
        }

        /// <summary>One frame: <paramref name="beats"/> as heard, <paramref name="live"/> at a show.</summary>
        public void Step(double beats, double dt, bool live)
        {
            bool on = live && Beat.Cueing;
            Level = Mathf.MoveToward(Level, on ? 1f : 0f, (float)dt / (on ? FadeInSeconds : FadeOutSeconds));
            if (Level <= 0.001f)
            {
                if (Visible) Visible = false;
                _miss = 0f;
                _shownBeat = Beat.LastBeat;   // an old grade is not new when the cue comes back
                return;
            }
            if (!Visible) Visible = true;
            if (Beat.LastBeat != _shownBeat)
            {
                _shownBeat = Beat.LastBeat;
                if (Beat.Last == PogoGrade.Miss) _miss = 1f;
                else if (Beat.Last != PogoGrade.None) { _grade = Beat.Last == PogoGrade.Perfect ? Gold : Green; _miss = 0f; }
            }
            _miss = Mathf.MoveToward(_miss, 0f, (float)dt / MissSeconds);
            var tint = _grade.Lerp(Red, _miss);
            if (tint != _tint) { _tint = tint; _material.SetShaderParameter(UTint, tint); }
            float aspect = Size.X / Mathf.Max(Size.Y, 1f);
            if (aspect != _aspect) { _aspect = aspect; _material.SetShaderParameter(UAspect, aspect); }
            // a beat's flash, one frame after the next: held still under Reduce motion
            float phase = (float)(beats - Math.Floor(beats));
            float pulse = GameSettings.Current.ReduceMotion ? 0.35f : Mathf.Exp(-phase * 5f);
            float combo = Mathf.Min(Beat.Combo, 16) / 16f;
            _material.SetShaderParameter(UStrength, Level * (0.6f + 0.4f * combo));
            _material.SetShaderParameter(UPulse, pulse);
            int n = Beat.Combo >= 4 ? Beat.Combo : 0;
            if (n != _shownCombo)
            {
                _shownCombo = n;
                _combo.Text = n > 0 ? $"x{n}" : "";
                _combo.Visible = n > 0;
            }
            if (_combo.Visible) _combo.Modulate = new Color(_tint, Level);
        }

        /// <summary>A radial falloff from the top right corner: no hard edge, low alpha, brighter on the beat.</summary>
        private const string Code = """
            shader_type canvas_item;
            uniform vec4 tint : source_color = vec4(0.98, 0.84, 0.18, 1.0);
            uniform float strength = 0.0;
            uniform float pulse = 0.0;
            uniform float aspect = 1.78;
            void fragment() {
                vec2 d = (UV - vec2(1.0, 0.0)) * vec2(aspect, 1.0);
                float r = length(d) / 0.62;
                float fall = clamp(1.0 - r, 0.0, 1.0);
                fall = fall * fall * (3.0 - 2.0 * fall);
                COLOR = vec4(tint.rgb, fall * strength * (0.22 + 0.28 * pulse));
            }
            """;
    }
}
