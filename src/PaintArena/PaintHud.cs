using System;
using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.PaintArena;

/// <summary>What the HUD shows this frame; it redraws only what differs from the last.</summary>
public readonly record struct PaintHudState(
    float Tank, float Health, float Protected, float SplatLeft, int PercentA, int PercentB, bool TimerOn, float TimeLeft, string? Result, bool Diving, float Charge = 0f);

/// <summary>
/// The paint arena's HUD (#2408): a cross-hair with the tank's arc beside it (the level also shows on the figure's back), a hit marker,
/// the player's own health as a red edge, the two teams' ground percentages (a prototype readout, not the plan's hidden score), the splat's
/// countdown, the optional timer and its result, and a short strip of controls named through <see cref="InputHints"/>. Text and the
/// edge's shader change only when the value does.
/// </summary>
public partial class PaintHud : Control
{
    private PaintHudState _last;
    private bool _haveLast;
    private float _hit, _hitKill, _hurt;
    private Label _score = null!, _timer = null!, _banner = null!, _strip = null!, _result = null!, _hint = null!;
    private float _hintLeft;
    private ColorRect _edge = null!;
    private ShaderMaterial _edgeMat = null!;
    private float _edgeAmount = -1f;

    // ---- the match's own parts (#2408 step 15): a clock with four seats a side, the countdown, the controls for a moment, who splatted whom ----
    private Label _clock = null!, _count = null!, _feed = null!;
    private readonly PaintSeat[] _seatsMine = new PaintSeat[PaintMatchHud.Seats], _seatsTheirs = new PaintSeat[PaintMatchHud.Seats];
    private int _seatSig = -1, _clockStep = int.MinValue, _countShown = -1, _lastCue;
    private bool _clockDanger, _goShown;
    private float _clockPop, _feedLeft;
    private PaintTeam _team = PaintTeam.A;
    private bool _matchHud;
    private Func<PaintMatchState?>? _game;
    private Func<int, bool>? _alive;

    /// <summary>What a check reads of the HUD: the clock, the countdown figure, the score line (empty in a match), the controls strip and its text.</summary>
    public string ClockText => _clock.Text;
    public string CountText => _count.Visible ? _count.Text : "";
    public string ScoreText => _score.Text;
    public int CountsSeen { get; private set; }
    public string ControlsLine => _strip.Text;
    public string StripText => _strip.Visible ? _strip.Text : "";
    public string FeedText => _feed.Visible ? _feed.Text : "";
    public int SeatsShown => _seatSig;

    /// <summary>Raised for the match's cues: 1 a countdown beep, 2 go, 3 the last seconds' tick (the player plays the sound).</summary>
    public Action<int>? Cue;

    private const string EdgeShader = @"
shader_type canvas_item;
uniform float amount = 0.0;
uniform vec3 tint = vec3(0.86, 0.04, 0.1);
void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float e = smoothstep(0.5, 1.15, length(p * vec2(0.85, 1.0)));
	COLOR = vec4(tint, e * amount);
}";

    public override void _Ready()
    {
        Name = "PaintHud";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiTheme.Get();
        _edgeMat = new ShaderMaterial { Shader = new Shader { Code = EdgeShader } };
        _edge = new ColorRect { Name = "Edge", Color = Colors.White, Material = _edgeMat, MouseFilter = MouseFilterEnum.Ignore };
        _edge.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_edge);

        _score = UiKit.Text("", UiTheme.FontHeading, null, true, HorizontalAlignment.Center);
        _timer = UiKit.Text("", UiTheme.FontBody, UiTheme.TextDim, false, HorizontalAlignment.Center);
        _banner = UiKit.Text("", UiTheme.FontTitle, null, true, HorizontalAlignment.Center);
        _result = UiKit.Text("", UiTheme.FontHeading, UiTheme.Amber, true, HorizontalAlignment.Center);
        _strip = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, false, HorizontalAlignment.Center);
        _hint = UiKit.Text("", UiTheme.FontBody, UiTheme.Amber, true, HorizontalAlignment.Center);
        foreach (var l in new[] { _score, _timer, _banner, _result, _strip, _hint })
        {
            l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.55f));
            l.AddThemeConstantOverride("outline_size", 4);
            l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.45f));
            l.AddThemeConstantOverride("shadow_offset_x", 1);
            l.AddThemeConstantOverride("shadow_offset_y", 2);
            l.SetAnchorsPreset(LayoutPreset.TopWide);
            AddChild(l);
        }
        _clock = UiKit.Text("", UiTheme.FontHeading, null, true, HorizontalAlignment.Center);
        _count = UiKit.Text("", UiTheme.FontTitle, UiTheme.Amber, true, HorizontalAlignment.Center);
        _feed = UiKit.Text("", UiTheme.FontSmall, null, true, HorizontalAlignment.Center);
        foreach (var l in new[] { _clock, _count, _feed })
        {
            l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.6f));
            l.AddThemeConstantOverride("outline_size", 5);
            AddChild(l);
            l.Visible = false;
        }
        _clock.AnchorLeft = 0f; _clock.AnchorRight = 1f; _clock.AnchorTop = _clock.AnchorBottom = 0f; _clock.OffsetTop = 8f; _clock.OffsetBottom = 44f;
        _clock.PivotOffset = new Vector2(0f, 18f);
        _feed.AnchorLeft = 0f; _feed.AnchorRight = 1f; _feed.AnchorTop = _feed.AnchorBottom = 0f; _feed.OffsetTop = 60f; _feed.OffsetBottom = 84f;
        _count.AnchorLeft = 0f; _count.AnchorRight = 1f; _count.AnchorTop = _count.AnchorBottom = 0.3f; _count.OffsetTop = -60f; _count.OffsetBottom = 60f;
        _count.AddThemeFontSizeOverride("font_size", 96);
        // the splat's banner on a dark band, so it reads over any team's colour
        var band = new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0.5f), ContentMarginTop = 6f, ContentMarginBottom = 6f };
        _banner.AddThemeStyleboxOverride("normal", band);
        _edgeMat.SetShaderParameter("tint", new Vector3(0.86f, 0.04f, 0.1f));
        _score.Position = new Vector2(0, 14);
        _timer.Position = new Vector2(0, 46);
        _banner.SetAnchorsPreset(LayoutPreset.CenterTop);
        _banner.AnchorLeft = 0f; _banner.AnchorRight = 1f; _banner.AnchorTop = _banner.AnchorBottom = 0.34f;
        _result.AnchorLeft = 0f; _result.AnchorRight = 1f; _result.AnchorTop = _result.AnchorBottom = 0.42f;
        _strip.AnchorLeft = 0f; _strip.AnchorRight = 1f; _strip.AnchorTop = _strip.AnchorBottom = 1f;
        _strip.OffsetTop = -34f; _strip.OffsetBottom = -10f;
        _score.OffsetBottom = 44f; _timer.OffsetBottom = 70f;
        _banner.Visible = _result.Visible = _hint.Visible = false;
        _hint.AnchorLeft = 0f; _hint.AnchorRight = 1f; _hint.AnchorTop = _hint.AnchorBottom = 0.62f;
        PlayerInput.DeviceChanged += ControlsText;
        ControlsText();
    }

    public override void _ExitTree() => PlayerInput.DeviceChanged -= ControlsText;

    /// <summary>The controls strip: what to press, named for the device in hand (one short line).</summary>
    private void ControlsText()
    {
        bool pad = InputHints.Pad;
        string fire = pad ? InputHints.Label(PlayerInput.TriggerRight) : InputHints.Label(PlayerInput.UseItem);
        string charge = InputHints.Label(PlayerInput.AimItem);
        string dive = pad ? $"{InputHints.Label(PlayerInput.TriggerLeft)} / {InputHints.Label(PlayerInput.CrouchSlide)}" : InputHints.Label(PlayerInput.CrouchSlide);
        if (InputHints.Vr)
        {
            // the controllers' own table (step 16): the triggers fire and dive, B charges, whatever the pad's bindings say
            fire = XR.XrProfile.Name(XR.XrControl.RightTrigger) ?? "Right trigger";
            dive = XR.XrProfile.Name(XR.XrControl.LeftTrigger) ?? "Left trigger";
            charge = XR.XrProfile.Name(XR.XrControl.B) ?? "B";
        }
        _strip.Text = $"[{fire}] shoot   [{charge}] hold to charge, let go to fire   [{dive}] hold to dive in your paint   [{InputHints.Label(PlayerInput.Jump)}] jump"
            + (_matchHud ? "" : $"   [{InputHints.Label(PlayerInput.PaintReset)}] reset   [{InputHints.Label(PlayerInput.PaintTimer)}] timer");
    }

    /// <summary>
    /// This HUD is a networked match's (#2408 step 15): the clock with the four seats of each side replaces the sandbox's readouts, the controls strip loses the reset and the timer
    /// (a match has neither) and shows for the first seconds only, clear of the rest, and the splat's edge takes the colour of the team that hit.
    /// </summary>
    public void UseMatch(PaintTeam team, Func<PaintMatchState?> game, Func<int, bool> alive)
    {
        _matchHud = true;
        _team = team;
        _game = game;
        _alive = alive;
        if (IsNodeReady()) ApplyMatch(); else Connect(Node.SignalName.Ready, Callable.From(ApplyMatch), (uint)ConnectFlags.OneShot);   // made before it is in the tree: its parts are built on entering it
    }

    private void ApplyMatch()
    {
        _clock.Visible = true;
        // above the bottom edge, where a hotbar or a prompt would sit in free roam
        _strip.OffsetTop = -96f; _strip.OffsetBottom = -72f;
        SetTeam(_team);
        ControlsText();
    }

    /// <summary>The team this body plays for: the splat's edge is the other's colour (the one that hit).</summary>
    public void SetTeam(PaintTeam team)
    {
        _team = team;
        if (!IsNodeReady()) { Connect(Node.SignalName.Ready, Callable.From(ApplyTeam), (uint)ConnectFlags.OneShot); return; }
        ApplyTeam();
    }

    private void ApplyTeam()
    {
        var team = _team;
        var c = PaintMeshes.TeamColour(team == PaintTeam.A ? PaintTeam.B : PaintTeam.A);
        _edgeMat.SetShaderParameter("tint", new Vector3(c.R, c.G, c.B));
    }

    /// <summary>"X splatted Y" for a few seconds under the clock.</summary>
    public void Feed(string line)
    {
        _feed.Text = line;
        _feed.Visible = true;
        _feedLeft = 4f;
    }

    private void MatchTick(double now)
    {
        if (_game?.Invoke() is not { } g) return;
        int step = (int)Math.Floor(now * 4.0);
        if (step == _clockStep) return;
        _clockStep = step;
        var c = PaintMatchHud.Clock(g, now);
        if (_clock.Text != c.Text) _clock.Text = c.Text;
        if (c.Danger != _clockDanger)
        {
            _clockDanger = c.Danger;
            _clock.AddThemeColorOverride("font_color", c.Danger ? new Color(1f, 0.3f, 0.25f) : Colors.White);
        }
        if (c.LastSecond != _lastCue)
        {
            _lastCue = c.LastSecond;
            if (c.LastSecond > 0) { _clockPop = 0.3f; Cue?.Invoke(3); }
        }
        // the countdown figure, then "Go!" for a second
        string? big = g.Phase == PaintPhase.Countdown ? c.Count.ToString(CultureInfo.InvariantCulture) : c.Go ? "Go!" : null;
        int shown = g.Phase == PaintPhase.Countdown ? c.Count : c.Go ? 0 : -1;
        if (shown != _countShown)
        {
            _countShown = shown;
            _count.Visible = big != null;
            _count.Text = big ?? "";
            if (shown > 0) CountsSeen++;
            if (shown > 0) Cue?.Invoke(1); else if (shown == 0) Cue?.Invoke(2);
        }
        // the controls, from the countdown to ten seconds in
        bool strip = g.Phase == PaintPhase.Countdown || (g.Phase == PaintPhase.Playing && now - g.PlayingAt < 10.0);
        if (_strip.Visible != strip) _strip.Visible = strip;
        // the seats
        int sig = 0;
        if (g.Phase is PaintPhase.Countdown or PaintPhase.Playing)
        {
            PaintMatchHud.SeatsOf(g, _team, _alive!, _seatsMine);
            PaintMatchHud.SeatsOf(g, _team == PaintTeam.A ? PaintTeam.B : PaintTeam.A, _alive!, _seatsTheirs);
            for (int i = 0; i < PaintMatchHud.Seats; i++) sig = sig * 9 + (int)_seatsMine[i] * 3 + (int)_seatsTheirs[i];
        }
        else sig = -2;
        if (sig != _seatSig) { _seatSig = sig; QueueRedraw(); }
    }

    /// <summary>A shot hit a target (<paramref name="kill"/>: it burst).</summary>
    public void Hit(bool kill)
    {
        _hit = kill ? 0.3f : 0.16f;
        _hitKill = kill ? 1f : 0f;
        QueueRedraw();
    }

    /// <summary>A short line under the cross-hair (a refused dive), for a second and a half.</summary>
    public void Hint(string text)
    {
        _hint.Text = text;
        _hint.Visible = true;
        _hintLeft = 1.5f;
    }

    /// <summary>The player was hit: a red flash on the edges on top of the health's.</summary>
    public void Hurt() => _hurt = 0.35f;

    public void Show(in PaintHudState s)
    {
        // under a CanvasLayer the anchors have no parent rectangle to fill: the viewport is the size
        if (_matchHud) MatchTick(ClockSync.SimNow);
        var view = GetViewportRect().Size;
        if (Size != view) { Position = Vector2.Zero; Size = view; QueueRedraw(); }
        bool changed = !_haveLast || MathF.Abs(s.Tank - _last.Tank) > 0.4f || MathF.Abs(s.Charge - _last.Charge) > 0.008f || s.Diving != _last.Diving || s.SplatLeft > 0f != _last.SplatLeft > 0f;
        if (!_haveLast || s.PercentA != _last.PercentA || s.PercentB != _last.PercentB)
            _score.Text = s.PercentA < 0 ? "" : $"{s.PercentA.ToString(CultureInfo.InvariantCulture)}%  A     B  {s.PercentB.ToString(CultureInfo.InvariantCulture)}%";   // a match keeps the score hidden until the reveal
        if (!_haveLast || s.TimerOn != _last.TimerOn || (int)MathF.Ceiling(s.TimeLeft) != (int)MathF.Ceiling(_last.TimeLeft))
        {
            int t = Math.Max(0, (int)MathF.Ceiling(s.TimeLeft));
            _timer.Text = s.TimerOn ? $"{(t / 60).ToString(CultureInfo.InvariantCulture)}:{(t % 60).ToString("00", CultureInfo.InvariantCulture)}" : "";
        }
        int count = (int)MathF.Ceiling(s.SplatLeft);
        if (!_haveLast || count != (int)MathF.Ceiling(_last.SplatLeft))
        {
            _banner.Visible = s.SplatLeft > 0f;
            _banner.Text = s.SplatLeft > 0f ? $"Splat!  back in {count.ToString(CultureInfo.InvariantCulture)}" : "";
        }
        if (!_haveLast || s.Result != _last.Result)
        {
            _result.Visible = s.Result != null;
            _result.Text = s.Result ?? "";
        }
        _last = s;
        _haveLast = true;
        if (changed) QueueRedraw();
        // the red edge: the health's gap plus the flash of a fresh hit, set only when it moves by 2 %
        float want = Mathf.Clamp((1f - s.Health / PaintTuning.HealthMax) * 1.2f, 0f, 1f);
        if (_hurt > 0f) want = Mathf.Max(want, _hurt / 0.35f * 0.7f);
        want = MathF.Round(want * 50f) / 50f;
        if (want != _edgeAmount) { _edgeAmount = want; _edgeMat.SetShaderParameter("amount", want); }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_hurt > 0f) _hurt = MathF.Max(0f, _hurt - dt);
        if (_feedLeft > 0f && (_feedLeft -= dt) <= 0f) _feed.Visible = false;
        if (_clockPop > 0f)
        {
            _clockPop = MathF.Max(0f, _clockPop - dt);
            _clock.Scale = Vector2.One * (1f + 0.5f * _clockPop / 0.3f);
        }
        if (_hintLeft > 0f && (_hintLeft -= dt) <= 0f) _hint.Visible = false;
        if (_hit > 0f)
        {
            _hit = MathF.Max(0f, _hit - dt);
            QueueRedraw();
        }
    }

    /// <summary>Four figures a side of the clock, own team on the left: the team's shape in its colour, grey while splatted, an outline for an empty seat.</summary>
    private void DrawSeats()
    {
        float cx = Size.X * 0.5f;
        for (int side = 0; side < 2; side++)
        {
            var seats = side == 0 ? _seatsMine : _seatsTheirs;
            var team = side == 0 ? _team : (_team == PaintTeam.A ? PaintTeam.B : PaintTeam.A);
            var colour = PaintMeshes.TeamColour(team);
            for (int i = 0; i < seats.Length; i++)
            {
                float x = cx + (side == 0 ? -1f : 1f) * (70f + i * 26f), y = 26f;
                var at = new Vector2(x, y);
                var fill = seats[i] == PaintSeat.Up ? colour : new Color(0.45f, 0.45f, 0.48f, 0.7f);
                var edge = new Color(1f, 1f, 1f, seats[i] == PaintSeat.Empty ? 0.4f : 0.9f);
                if (team == PaintTeam.A) DrawTriangle(at, 10f, fill, edge, seats[i] != PaintSeat.Empty);
                else
                {
                    if (seats[i] != PaintSeat.Empty) DrawCircle(at, 9f, fill);
                    DrawArc(at, 9f, 0f, Mathf.Tau, 20, edge, 2f, true);
                }
            }
        }
    }

    private static readonly Vector2[] Tri = new Vector2[3], Outline = new Vector2[4];
    private void DrawTriangle(Vector2 at, float r, Color fill, Color edge, bool solid)
    {
        Tri[0] = at + new Vector2(0f, -r); Tri[1] = at + new Vector2(r * 0.95f, r * 0.8f); Tri[2] = at + new Vector2(-r * 0.95f, r * 0.8f);
        if (solid) DrawColoredPolygon(Tri, fill);
        Outline[0] = Tri[0]; Outline[1] = Tri[1]; Outline[2] = Tri[2]; Outline[3] = Tri[0];
        DrawPolyline(Outline, edge, 2f, true);
    }

    public override void _Draw()
    {
        var c = Size * 0.5f;
        var ink = new Color(1f, 1f, 1f, 0.92f);
        var shadow = new Color(0f, 0f, 0f, 0.45f);
        // the cross-hair: four ticks and a dot
        foreach (var d in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down })
        {
            DrawLine(c + d * 7f + new Vector2(1, 1), c + d * 14f + new Vector2(1, 1), shadow, 3f);
            DrawLine(c + d * 7f, c + d * 14f, ink, 2f);
        }
        DrawCircle(c, 2f, ink);
        if (_seatSig >= 0) DrawSeats();
        if (!_haveLast) return;
        // the charge: a ring round the cross-hair that fills clockwise from the top, white to team colour to a bright pulse at full
        if (_last.Charge > 0.004f)
        {
            float k = Mathf.Clamp(_last.Charge, 0f, 1f);
            var ring = k >= 0.999f ? new Color(1f, 0.95f, 0.5f) : k < PaintTuning.ChargeMin ? new Color(1f, 1f, 1f, 0.6f) : PaintMeshes.TeamColour(_team).Lerp(Colors.White, 0.25f);
            DrawArc(c, 21f, -Mathf.Pi / 2f, Mathf.Tau * k - Mathf.Pi / 2f, Math.Max(3, (int)(40 * k)), new Color(0, 0, 0, 0.5f), 7f, true);
            DrawArc(c, 21f, -Mathf.Pi / 2f, Mathf.Tau * k - Mathf.Pi / 2f, Math.Max(3, (int)(40 * k)), ring, 4.5f, true);
            // the minimum useful charge: a tick on the ring
            float am = Mathf.Tau * PaintTuning.ChargeMin - Mathf.Pi / 2f;
            DrawLine(c + new Vector2(MathF.Cos(am), MathF.Sin(am)) * 16f, c + new Vector2(MathF.Cos(am), MathF.Sin(am)) * 27f, new Color(1, 1, 1, 0.8f), 2f);
        }
        // the tank, an arc beside it on the right: dark gutter, team-coloured fill, red when nearly empty
        float frac = Mathf.Clamp(_last.Tank / PaintTuning.TankMax, 0f, 1f);
        float a0 = Mathf.DegToRad(-52f), a1 = Mathf.DegToRad(52f);
        DrawArc(c, 30f, a0, a1, 24, new Color(0, 0, 0, 0.5f), 7f, true);
        if (frac > 0.003f)
        {
            var fill = frac < 0.2f ? new Color(1f, 0.25f, 0.2f) : PaintMeshes.TeamColour(_team);
            DrawArc(c, 30f, a1 - (a1 - a0) * frac, a1, Math.Max(2, (int)(24 * frac)), fill, 4f, true);
        }
        // a hit: four diagonals, bigger and orange when it burst the target
        if (_hit > 0f)
        {
            float k = 9f + (1f - _hit / 0.3f) * 6f;
            var col = _hitKill > 0f ? new Color(1f, 0.55f, 0.1f) : Colors.White;
            foreach (var d in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
                DrawLine(c + d * k, c + d * (k + 9f), col, 3f);
        }
    }
}
