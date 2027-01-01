using Godot;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>What a tracked part gives at one moment of the song.</summary>
public enum MotionState { Unseen, Fading, Tracked, Guessed, Held }

/// <summary>
/// The desk's live picture of a <see cref="MotionTrack"/>: the skeleton from the front, the mouth and brows, and the place
/// on the stage from above, each fading with its part. It samples the track at <see cref="Clock"/> while it is on screen
/// and allocates nothing per frame (arrays reused, a label's text set only when its state changes).
///
/// <para>Everything is drawn as the audience sees it. The figure is shown facing the viewer (its turn is in the plan's
/// arrow, not in the skeleton), in author space: +X right, +Y up, +Z towards the viewer. So a joint's x goes to the screen
/// unmirrored, x &lt; 0 on the left; that is the joints named L, the person's own RIGHT, as when you face somebody. On the
/// plan the audience is at the bottom: stage +X to the right, stage +Z (towards the audience) down.</para>
/// </summary>
public partial class MotionView : Control
{
    private const int Gap = 8, Pad = 10, Caption = 48, TrailPoints = 30, Curve = 12;
    private const float TrailStep = 0.1f, FullWeight = 0.999f;

    /// <summary>Bones: from, to, and whose side (-1 the person's right, 1 their left, 0 the trunk).</summary>
    private static readonly (int A, int B, int Side)[] Bones =
    {
        Bone(MotionJoint.Pelvis, MotionJoint.Neck, 0), Bone(MotionJoint.Neck, MotionJoint.Head, 0),
        Bone(MotionJoint.ShoulderL, MotionJoint.ShoulderR, 0), Bone(MotionJoint.HipL, MotionJoint.HipR, 0),
        Bone(MotionJoint.ShoulderL, MotionJoint.ElbowL, -1), Bone(MotionJoint.ElbowL, MotionJoint.WristL, -1),
        Bone(MotionJoint.HipL, MotionJoint.KneeL, -1), Bone(MotionJoint.KneeL, MotionJoint.AnkleL, -1), Bone(MotionJoint.AnkleL, MotionJoint.ToeL, -1),
        Bone(MotionJoint.ShoulderR, MotionJoint.ElbowR, 1), Bone(MotionJoint.ElbowR, MotionJoint.WristR, 1),
        Bone(MotionJoint.HipR, MotionJoint.KneeR, 1), Bone(MotionJoint.KneeR, MotionJoint.AnkleR, 1), Bone(MotionJoint.AnkleR, MotionJoint.ToeR, 1),
    };

    private static (int, int, int) Bone(MotionJoint a, MotionJoint b, int side) => ((int)a, (int)b, side);

    private static readonly string[] Names = { "Dance", "Lips", "Stage place" };

    /// <summary>The song's time as the listener hears it, s; below 0 when nothing plays. Asked each frame on screen.</summary>
    public Func<double>? Clock { get; set; }

    private MotionTrack? _track;
    private MotionUse _use;
    private double _t = double.NaN;
    private float _half = 3f;   // half the plan's side, m
    private readonly float[] _xyz = new float[MotionTrack.Joints * 3];
    private readonly Vector2[] _joints = new Vector2[MotionTrack.Joints];
    private readonly Vector2[] _head = new Vector2[33], _upper = new Vector2[Curve + 1], _lower = new Vector2[Curve + 1], _brow = new Vector2[3];
    private readonly Rect2[] _panes = new Rect2[3];
    private readonly Label[] _titles = new Label[3], _states = new Label[3], _empty = new Label[3];
    private readonly int[] _shown = { -1, -1, -1 };
    private Label _right = null!, _left = null!, _audience = null!;
    private readonly StyleBoxFlat _pane = UiTheme.Flat(new Color(1, 1, 1, 0.04f), 8, 0, 0, UiTheme.Hairline, 1);

    private readonly MotionState[] _now = new MotionState[3];

    /// <summary>The state of dance, lips and stage place at the moment drawn.</summary>
    public MotionState StateOf(int part) => _now[part];
    /// <summary>The words under a part's name (checks).</summary>
    public string StateText(int part) => _states[part].Text;

    public MotionView()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        for (int i = 0; i < 3; i++)
        {
            _titles[i] = Label(Names[i], UiTheme.FontSmall, UiTheme.Text);
            _states[i] = Label("", UiTheme.FontSmall, UiTheme.TextDim);
            _states[i].ClipText = true;
            _states[i].TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            _empty[i] = Label(i switch { 0 => "The game's own moves", 1 => "The game's own lip sync", _ => "The game's own places" }, UiTheme.FontSmall, UiTheme.TextFaint);
            _empty[i].HorizontalAlignment = HorizontalAlignment.Center;
            _empty[i].AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
        _right = Label("their right", UiTheme.FontTiny, UiTheme.Story);
        _left = Label("their left", UiTheme.FontTiny, UiTheme.Text);
        _left.HorizontalAlignment = HorizontalAlignment.Right;
        _audience = Label("audience", UiTheme.FontTiny, UiTheme.TextDim);
        _audience.HorizontalAlignment = HorizontalAlignment.Center;
        Resized += Arrange;
    }

    private Label Label(string text, int size, Color color)
    {
        var l = UiKit.Text(text, size, color);
        l.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(l);
        return l;
    }

    /// <summary>The track to show (null: none) and the parts the show uses.</summary>
    public void Show(MotionTrack? track, MotionUse use)
    {
        if (!ReferenceEquals(track, _track))
        {
            _track = track;
            _titles[0].Text = track == null ? Names[0] : track.HandMic ? "Dance, hand microphone" : "Dance, headset";
            _half = Extent(track);
            _t = double.NaN;
        }
        if (use == _use) return;
        _use = use;
        _t = double.NaN;
    }

    /// <summary>Half the side of a square holding every place of the track, at least 3 m. Once per track.</summary>
    private static float Extent(MotionTrack? track)
    {
        float far = 2.6f;
        for (double t = 0; track != null && t < track.Duration; t += 0.2)
            if (track.SampleStage(t, out var s) > 0f) far = MathF.Max(far, MathF.Max(MathF.Abs(s.X), MathF.Abs(s.Z)));
        return MathF.Min(far, 40f) * 1.15f;
    }

    private void Arrange()
    {
        float w = Size.X - 2 * Gap, x = 0;
        for (int i = 0; i < 3; i++)
        {
            float pw = MathF.Floor(w * (i == 1 ? 0.28f : 0.36f));
            var r = _panes[i] = new Rect2(x, 0, pw, Size.Y);
            x += pw + Gap;
            Place(_titles[i], r.Position.X + Pad, 6, pw - 2 * Pad);
            Place(_states[i], r.Position.X + Pad, 24, pw - 2 * Pad);
            Place(_empty[i], r.Position.X + Pad, Size.Y / 2, pw - 2 * Pad);
        }
        float foot = Size.Y - 20;
        Place(_right, _panes[0].Position.X + Pad, foot, 90);
        Place(_left, _panes[0].End.X - Pad - 90, foot, 90);
        Place(_audience, _panes[2].Position.X + Pad, foot, _panes[2].Size.X - 2 * Pad);
        _t = double.NaN;
        QueueRedraw();
    }

    private static void Place(Control c, float x, float y, float w)
    {
        c.Position = new Vector2(x, y);
        c.Size = new Vector2(MathF.Max(w, 1), 0);
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        double t = _track != null && Clock is { } clock ? clock() : -1;
        if (t == _t) return;   // a held song, or none: the picture stands
        _t = t;
        QueueRedraw();
    }

    public override void _Draw()
    {
        for (int i = 0; i < 3; i++) DrawStyleBox(_pane, _panes[i]);
        if (Size.Y < Caption * 2) return;
        double t = double.IsNaN(_t) ? -1 : _t;
        LipShape lips = default;
        StageSpot spot = default;
        // made up moves are drawn fainter, and also while they are switched off, as the other parts are
        bool guessed = _track?.GuessedAt(t) == true;
        float body = _track?.SampleBody(t, _xyz, guessed || (_use & MotionUse.Extend) != 0) ?? 0f;
        float mouth = _track?.SampleLips(t, out lips) ?? 0f;
        float stage = _track?.SampleStage(t, out spot) ?? 0f;
        Say(0, body, guessed ? MotionUse.Dance | MotionUse.Extend : MotionUse.Dance, guessed);
        Say(1, mouth, MotionUse.Lips);
        bool held = stage <= 0f && _track?.HeldStage(t, out spot) == true;
        Say(2, held ? 1f : stage, MotionUse.Stage, held: held);
        DrawFloor();
        if (body > 0f) DrawBody(guessed ? body * 0.55f : body);
        if (mouth > 0f) DrawFace(lips, mouth);
        DrawPlan(t, spot, held ? 0.45f : stage);
    }

    /// <summary>A part's state in words, set only when it changed.</summary>
    private void Say(int i, float weight, MotionUse part, bool guessed = false, bool held = false)
    {
        var s = _now[i] = held ? MotionState.Held : guessed && weight > 0f ? MotionState.Guessed : weight >= FullWeight ? MotionState.Tracked : weight > 0f ? MotionState.Fading : MotionState.Unseen;
        bool on = (_use & part) == part;
        int key = _track == null ? 100 : (int)s * 2 + (on ? 1 : 0);
        if (key == _shown[i]) return;
        _shown[i] = key;
        _states[i].Text = (_track, s, on) switch
        {
            (null, _, _) => "Default (no track)",
            (_, MotionState.Tracked, true) => "Tracked",
            (_, MotionState.Tracked, false) => "Tracked, switched off",
            (_, MotionState.Held, true) => "Held (they hardly move)",
            (_, MotionState.Held, false) => "Held, switched off",
            (_, MotionState.Guessed, true) => "Extended (made up)",
            (_, MotionState.Guessed, false) => "Made up, switched off",
            (_, MotionState.Fading, true) => "Fading",
            (_, MotionState.Fading, false) => "Fading, switched off",
            _ => "Default (not seen here)",
        };
        _states[i].AddThemeColorOverride("font_color", s switch { MotionState.Tracked when on => UiTheme.Good, MotionState.Guessed or MotionState.Held when on => UiTheme.Story, MotionState.Fading => UiTheme.Warn, _ => UiTheme.TextDim });
        _empty[i].Visible = s == MotionState.Unseen;
    }

    // ---- the skeleton ----------------------------------------------------------------------------------

    private void BodyFrame(out Vector2 foot, out float scale)
    {
        var r = _panes[0];
        float h = r.Size.Y - Caption - 30;
        scale = MathF.Min(h / 2.2f, (r.Size.X - 2 * Pad) / 1.9f);   // px per m: arms up, arms out
        foot = new Vector2(r.GetCenter().X, r.End.Y - 28);
    }

    private void DrawFloor()
    {
        BodyFrame(out var foot, out float scale);
        DrawLine(foot - new Vector2(0.8f * scale, 0), foot + new Vector2(0.8f * scale, 0), UiTheme.TextFaint, 1f);
    }

    private void DrawBody(float weight)
    {
        BodyFrame(out var foot, out float scale);
        for (int j = 0; j < MotionTrack.Joints; j++) _joints[j] = foot + new Vector2(_xyz[j * 3], -_xyz[j * 3 + 1]) * scale;   // x unmirrored: see the class
        float width = MathF.Max(2f, 0.035f * scale);
        foreach (var (a, b, side) in Bones)
        {
            var c = new Color(side < 0 ? UiTheme.Story : side > 0 ? UiTheme.Text : UiTheme.TextDim, weight);
            DrawLine(_joints[a], _joints[b], c, width, true);
            DrawCircle(_joints[b], width * 0.75f, c);
        }
        // a hand: a full disc for a fist, a ring that grows as it opens
        var (left, right) = _track!.SampleHands(_t, guess: true);
        DrawHand(_joints[(int)MotionJoint.WristL], left, UiTheme.Story);
        DrawHand(_joints[(int)MotionJoint.WristR], right, UiTheme.Text);
        void DrawHand(Vector2 at, float open, Color colour)
        {
            if (open < 0f) return;
            float r = (0.035f + 0.05f * open) * scale;
            if (open < 0.5f) DrawCircle(at, r, new Color(colour, weight));
            else DrawArc(at, r, 0f, MathF.Tau, 16, new Color(colour, weight), width * 0.6f, true);
        }
        DrawCircle(_joints[(int)MotionJoint.Head], 0.11f * scale, new Color(UiTheme.TextDim, weight));
    }

    // ---- the mouth and brows ---------------------------------------------------------------------------

    private void DrawFace(LipShape l, float weight)
    {
        var r = _panes[1];
        float h = r.Size.Y - Caption - 2 * Pad;
        float u = MathF.Min(h / 2.5f, (r.Size.X - 2 * Pad) / 2f);   // half the face's width
        var c = new Vector2(r.GetCenter().X, Caption + Pad + h / 2);
        var line = new Color(UiTheme.TextDim, weight);
        var ink = new Color(UiTheme.Text, weight);
        for (int i = 0; i < _head.Length; i++)
        {
            float a = i * MathF.Tau / (_head.Length - 1);
            _head[i] = c + new Vector2(MathF.Cos(a) * 0.95f, MathF.Sin(a) * 1.2f) * u;
        }
        DrawPolyline(_head, line, 2f, true);
        for (int side = -1; side <= 1; side += 2)
        {
            DrawCircle(c + new Vector2(0.36f * side, -0.25f) * u, 0.07f * u, ink);
            // raised brows go up and arch; lowered ones come down at the nose
            float y = -0.5f - 0.14f * l.Brow, arch = 0.06f + 0.05f * MathF.Max(0f, l.Brow), frown = 0.12f * MathF.Max(0f, -l.Brow);
            _brow[0] = c + new Vector2(0.18f * side, y + frown) * u;
            _brow[1] = c + new Vector2(0.38f * side, y - arch) * u;
            _brow[2] = c + new Vector2(0.58f * side, y) * u;
            DrawPolyline(_brow, ink, MathF.Max(2f, 0.05f * u), true);
        }
        // the lips: a line each, corner to corner
        var m = c + new Vector2(0, 0.55f * u);
        float half = 0.36f * (1f + 0.35f * l.Wide - 0.5f * l.Round) * u;
        float open = 0.36f * l.Open * u, corner = 0.14f * l.Smile * u;
        for (int i = 0; i <= Curve; i++)
        {
            float s = i / (float)Curve * 2f - 1f, bow = 1f - s * s;
            var at = m + new Vector2(s * half, -corner * s * s);
            _upper[i] = at - new Vector2(0, 0.4f * open * bow);
            _lower[i] = at + new Vector2(0, 0.6f * open * bow);
        }
        // the opening as strips between the two lips: a polygon would not triangulate when nearly shut
        if (open > 1f)
            for (int i = 1; i < Curve; i++) DrawLine(_upper[i], _lower[i], new Color(UiTheme.Bad, 0.35f * weight), 2f * half / Curve);
        var red = new Color(UiTheme.Bad, weight);
        float thick = MathF.Max(1.5f, (0.09f - 0.05f * l.Press) * u);
        DrawPolyline(_upper, red, thick, true);
        DrawPolyline(_lower, red, thick, true);
    }

    // ---- the place on the stage, from above --------------------------------------------------------------

    private void DrawPlan(double t, StageSpot spot, float weight)
    {
        var r = _panes[2];
        float side = MathF.Min(r.Size.X - 2 * Pad, r.Size.Y - Caption - 28);
        var c = new Vector2(r.GetCenter().X, r.End.Y - 26 - side / 2);   // its front edge on the word "audience"
        float scale = side / (2f * _half);
        DrawRect(new Rect2(c - new Vector2(side, side) / 2, side, side), UiTheme.Hairline, false, 1f);
        DrawLine(c + new Vector2(-side / 2, side / 2), c + new Vector2(side / 2, side / 2), UiTheme.TextDim, 2f);   // the audience's edge
        if (_track == null || weight <= 0f) return;
        DrawLine(c - new Vector2(side / 2, 0), c + new Vector2(side / 2, 0), UiTheme.Hairline, 1f);
        DrawLine(c - new Vector2(0, side / 2), c + new Vector2(0, side / 2), UiTheme.Hairline, 1f);

        // the last 3 s, read from the track itself: right after a jump in the song too
        Vector2 last = On(spot);
        for (int k = 1; k <= TrailPoints; k++)
        {
            float w = _track.SampleStage(t - k * TrailStep, out var old);
            if (w <= 0f) break;
            var p = On(old);
            DrawLine(last, p, new Color(UiTheme.Story, 0.6f * weight * w * (1f - k / (TrailPoints + 1f))), 2f, true);
            last = p;
        }
        var at = On(spot);
        var ink = new Color(UiTheme.Story, weight);
        var face = new Vector2(MathF.Sin(spot.Yaw), MathF.Cos(spot.Yaw));   // yaw 0 faces the audience (down), positive turns to +X (right)
        var across = new Vector2(-face.Y, face.X);
        var tip = at + face * 24f;
        DrawCircle(at, 6f, ink);
        DrawLine(at, tip, ink, 3f, true);
        DrawLine(tip, tip - face * 8f + across * 6f, ink, 3f, true);
        DrawLine(tip, tip - face * 8f - across * 6f, ink, 3f, true);

        Vector2 On(StageSpot s) => c + new Vector2(s.X, s.Z) * scale;
    }
}

/// <summary>
/// The whole song in a small timeline: a row per part where it was seen, its share of the song at the row's end, and the
/// playhead. The rows are worked out once per track and drawn once; only the playhead, a node of its own, moves. With
/// <see cref="CanPick"/> a click, a drag or left / right picks the moment.
/// </summary>
public partial class MotionStrip : Control
{
    private const int Names = 52, Shares = 44, RowH = 14, RowGap = 4, RowsH = 3 * (RowH + RowGap) - RowGap, TimesH = 18;
    private const double Step = 5;
    private static readonly string[] Rows = { "Dance", "Lips", "Place" };

    /// <summary>As <see cref="MotionView.Clock"/>.</summary>
    public Func<double>? Clock { get; set; }

    /// <summary>The moment picked, s.</summary>
    public event Action<double>? Picked;

    private bool _canPick;

    /// <summary>Whether a moment can be picked here; else the strip only shows.</summary>
    public bool CanPick
    {
        get => _canPick;
        set
        {
            if (value == _canPick) return;
            _canPick = value;
            MouseFilter = value ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
            FocusMode = value ? FocusModeEnum.All : FocusModeEnum.None;
            TooltipText = value ? "Pick the moment: click, or left and right." : "";
            QueueRedraw();
        }
    }

    private MotionTrack? _track;
    private float _length;
    private readonly Label[] _shares = new Label[Rows.Length];
    private readonly Label _from, _to, _note;

    /// <summary>A line between the two times, such as that this is a preview.</summary>
    public string Note
    {
        set
        {
            if (_note.Text != value) _note.Text = value;
        }
    }
    private readonly List<(float From, float To)>[] _runs = { new(), new(), new(), new() };   // the last: moves made up, in the dance row
    private readonly ColorRect _head = new() { Color = UiTheme.Amber, MouseFilter = MouseFilterEnum.Ignore, Visible = false };

    /// <summary>The spans a part was seen in, s (checks).</summary>
    public IReadOnlyList<(float From, float To)> Runs(int part) => _runs[part];
    /// <summary>A row's share as written (checks).</summary>
    public string ShareText(int part) => _shares[part].Text;
    /// <summary>Where the playhead stands, 0..1 of the song; -1 hidden (checks).</summary>
    public float Playhead => _head.Visible ? (_head.Position.X + 1 - Names) / Span : -1f;

    private float Span => Size.X - Names - Shares;

    public MotionStrip()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(0, RowsH + TimesH);
        for (int i = 0; i < Rows.Length; i++)
        {
            Text(Rows[i], HorizontalAlignment.Left);
            _shares[i] = Text("", HorizontalAlignment.Right);
        }
        _from = Text("0:00", HorizontalAlignment.Left);
        _to = Text("", HorizontalAlignment.Right);
        _note = Text("", HorizontalAlignment.Center);
        _note.ClipText = true;
        AddChild(_head);
        Resized += Arrange;
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
    }

    private Label Text(string text, HorizontalAlignment align)
    {
        var l = UiKit.Text(text, UiTheme.FontTiny, UiTheme.TextDim, align: align);
        AddChild(l);
        return l;
    }

    /// <summary>The words centred on their rows: a label is taller than a row, and knows its height only with the desk's theme.</summary>
    private void Arrange()
    {
        for (int i = 0; i < Rows.Length; i++)
        {
            var name = GetChild<Label>(i * 2);
            float h = name.GetCombinedMinimumSize().Y, y = i * (RowH + RowGap) + (RowH - h) / 2;
            name.Position = new Vector2(0, y);
            name.Size = new Vector2(Names, h);
            _shares[i].Position = new Vector2(Size.X - Shares, y);
            _shares[i].Size = new Vector2(Shares, h);
        }
        _from.Position = new Vector2(Names, RowsH + 2);
        _to.Position = new Vector2(Size.X - Shares - 48, RowsH + 2);
        _to.Size = new Vector2(48, _to.Size.Y);
        _note.Position = new Vector2(Names + 36, RowsH + 2);
        _note.Size = new Vector2(MathF.Max(1f, Span - 84), _note.GetCombinedMinimumSize().Y);
        QueueRedraw();
    }

    /// <summary>The track to show over a song of <paramref name="length"/> s; worked out only when they change.</summary>
    public void Show(MotionTrack? track, float length)
    {
        length = MathF.Max(length, track?.Duration ?? 0f);
        if (ReferenceEquals(track, _track) && length == _length) return;
        (_track, _length) = (track, length);
        foreach (var r in _runs) r.Clear();
        if (track != null) Build(track);
        // the track runs from the song's start and may end before it
        float of = track == null || length <= 0f ? 0f : track.Duration / length;
        for (int i = 0; i < Rows.Length; i++)
            _shares[i].Text = track == null ? "" : FormattableString.Invariant($"{of * (i switch { 0 => track.DanceShare, 1 => track.LipShare, _ => track.StageShare }) * 100:F0}%");
        _to.Text = FormattableString.Invariant($"{(int)length / 60}:{(int)length % 60:00}");
        QueueRedraw();
    }

    private void Build(MotionTrack track)
    {
        Span<float> xyz = stackalloc float[MotionTrack.Joints * 3];
        Span<int> from = stackalloc int[] { -1, -1, -1, -1 };
        for (int i = 0; i <= track.Frames; i++)
        {
            double t = (i + 0.5) / track.Rate;   // the middle of a frame: never the one beside it by rounding
            for (int p = 0; p < 4; p++)
            {
                bool seen = i < track.Frames && (p switch { 0 => track.SampleBody(t, xyz), 1 => track.SampleLips(t, out _), 2 => track.SampleStage(t, out _), _ => track.GuessedAt(t) ? 1f : 0f }) > 0f;
                if (seen && from[p] < 0) from[p] = i;
                if (seen || from[p] < 0) continue;
                _runs[p].Add((from[p] / (float)track.Rate, i / (float)track.Rate));
                from[p] = -1;
            }
        }
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        double t = _length > 0f && Clock is { } clock ? clock() : -1;
        bool on = t >= 0 && t <= _length;
        if (_head.Visible != on) _head.Visible = on;
        if (!on) return;
        var at = new Vector2(Names + Span * (float)(t / _length) - 1, 0);
        if (_head.Position != at) _head.Position = at;
        var size = new Vector2(2, RowsH);
        if (_head.Size != size) _head.Size = size;
    }

    /// <summary>Picks a moment of the song, when it can be.</summary>
    public void Pick(double t)
    {
        if (_canPick && _length > 0f) Picked?.Invoke(Math.Clamp(t, 0, _length));
    }

    public override void _GuiInput(InputEvent e)
    {
        if (!_canPick || Span <= 0f) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press) Pick((press.Position.X - Names) / Span * _length);
        else if (e is InputEventMouseMotion drag && (drag.ButtonMask & MouseButtonMask.Left) != 0) Pick((drag.Position.X - Names) / Span * _length);
        else if (e.IsActionPressed("ui_left", true)) Pick((Clock?.Invoke() ?? 0) - Step);
        else if (e.IsActionPressed("ui_right", true)) Pick((Clock?.Invoke() ?? 0) + Step);
        else return;
        AcceptEvent();
    }

    public override void _Draw()
    {
        float w = Span;
        for (int i = 0; i < Rows.Length; i++) DrawRect(new Rect2(Names, i * (RowH + RowGap), w, RowH), new Color(1, 1, 1, 0.05f));
        if (HasFocus()) DrawRect(new Rect2(Names - 2, -2, w + 4, RowsH + 4), UiTheme.Amber, false, 2f);
        if (_length <= 0f) return;
        float k = w / _length;
        for (int p = 0; p < 4; p++)
            foreach (var (a, b) in _runs[p]) DrawRect(new Rect2(Names + a * k, p % 3 * (RowH + RowGap), MathF.Max(1f, (b - a) * k), RowH), new Color(UiTheme.Story, p == 3 ? 0.3f : 0.75f));
    }
}
