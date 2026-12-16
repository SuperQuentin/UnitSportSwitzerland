using System.Globalization;
using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.ShootingRange;

/// <summary>
/// The monitor beside a shooter at a held lane (#2407): the target with the numbered hits, the last shot, the total, the shots left and the best at the
/// distance (the controls are in the key list, <c>ClientWorld.Prompts</c>). A panel at the top right with the centre and the key list clear; in VR it is on the HUD panel (<c>XR/XrUi</c>) like every layer, and its target shows where the
/// gun points. Drawn again only when something on it changes, every string made then.
/// </summary>
public partial class RangeMonitor : Control
{
    private const float PanelWidth = 264, Pad = 16, FaceR = 112;

    private static readonly Color Paper = new(0.93f, 0.90f, 0.78f), Ink = new(0.07f, 0.07f, 0.08f), Line = new(0.45f, 0.43f, 0.36f), LineOnBlack = new(0.55f, 0.55f, 0.55f);

    private readonly StyleBoxFlat _glass = UiTheme.GlassPanel(0.86f, 10, 10);
    private readonly string[] _numbers = Enumerable.Range(1, RangeSeries.Shots).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
    private LaneState? _state;
    private RangeLayout? _layout;
    private string _title = "", _phase = "", _total = "", _of = "", _last = "", _left = "", _best = "", _gun = "", _sights = "", _group = "", _notice = "";
    private Vector2? _aim;

    /// <summary>What the monitor says now (checks).</summary>
    public string Text => string.Join(" | ", new[] { _title, _phase, _total + " " + _of, _last, _left, _best, _gun, _sights, _group, _notice }.Where(s => s.Trim().Length > 0));

    public RangeMonitor()
    {
        Name = "RangeMonitor";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
    }

    /// <summary>The gun's number, the clicks set, how far the group sits from the middle and the notice that the sights may have moved (#2498); drawn again only when one changed.</summary>
    public void Sights(string gun, string sights, string group, string notice)
    {
        if (gun == _gun && sights == _sights && group == _group && notice == _notice) return;
        (_gun, _sights, _group, _notice) = (gun, sights, group, notice);
        QueueRedraw();
    }

    public void Close()
    {
        (_gun, _sights, _group, _notice) = ("", "", "", "");
        _state = null;
        _aim = null;
        Visible = false;
    }

    public void Show(RangeLayout layout, LaneState state)
    {
        (_layout, _state) = (layout, state);
        int shots = state.Marks.Count, m = layout.Row.DistanceM;
        bool sighting = state.Phase == RangePhase.Sighting;
        _title = $"Lane {state.Key.Lane}, {m} m";
        _phase = state.Phase switch { RangePhase.Sighting => "Sighting shots, not counted", RangePhase.Series => "Series", _ => "Series finished" };
        _total = !sighting ? state.Total.ToString(CultureInfo.InvariantCulture) : shots > 0 ? state.Marks[^1].Rings.ToString(CultureInfo.InvariantCulture) : "-";
        _of = sighting ? "rings, last shot" : $"of {RangeSeries.Shots * 10}";
        _last = sighting ? "" : shots == 0 ? "Last shot: none yet" : state.Marks[^1].Rings == 0 ? "Last shot: miss" : $"Last shot: {state.Marks[^1].Rings}";
        _left = sighting ? "" : $"Shots left: {RangeSeries.Shots - shots}";
        int best = AdventureService.Instance?.Mine.Get(RangeService.Bests).Best.GetValueOrDefault(m.ToString(CultureInfo.InvariantCulture)) ?? 0;
        if (state.Phase == RangePhase.Done) best = Math.Max(best, state.Total);   // the store's own copy comes a moment later
        _best = best > 0 ? $"Your best at {m} m: {best}" : "";
        Visible = true;
        QueueRedraw();
    }

    /// <summary>VR: where the gun points, m right and up of the target's middle; null takes the cross away.</summary>
    public void Aim(Vector2? at)
    {
        if (at == null && _aim == null) return;
        _aim = at;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_state == null || _layout == null) return;
        float height = 24 + 20 + 10 + FaceR * 2 + 28 + (_last.Length > 0 ? 22 : 0) + (_best.Length > 0 ? 18 : 0) + (_sights.Length > 0 ? 18 : 0) + (_group.Length > 0 ? 18 : 0) + (_gun.Length > 0 ? 18 : 0) + (_notice.Length > 0 ? 40 : 0) + 14;
        var box = new Rect2(Size.X - PanelWidth - 16, 56, PanelWidth, height);
        DrawStyleBox(_glass, box);
        float x = box.Position.X + Pad, y = box.Position.Y + 24, w = PanelWidth - 2 * Pad;
        DrawString(UiTheme.Bold, new Vector2(x, y), _title, HorizontalAlignment.Left, w, UiTheme.FontBody, UiTheme.Text);
        DrawString(UiTheme.Font, new Vector2(x, y += 20), _phase, HorizontalAlignment.Left, w, UiTheme.FontSmall, _state.Phase == RangePhase.Series ? UiTheme.Amber : UiTheme.TextDim);
        var c = new Vector2(box.Position.X + PanelWidth / 2, y + 10 + FaceR);
        DrawFace(c);
        y = c.Y + FaceR + 28;
        DrawString(UiTheme.Bold, new Vector2(x, y), _total, HorizontalAlignment.Left, -1, UiTheme.FontHeading, UiTheme.Text);
        float tw = UiTheme.Bold.GetStringSize(_total, HorizontalAlignment.Left, -1, UiTheme.FontHeading).X;
        DrawString(UiTheme.Font, new Vector2(x + tw + 8, y), _of, HorizontalAlignment.Left, w, UiTheme.FontSmall, UiTheme.TextDim);
        if (_last.Length > 0)
        {
            DrawString(UiTheme.Font, new Vector2(x, y += 22), _last, HorizontalAlignment.Left, w, UiTheme.FontSmall, UiTheme.Text);
            DrawString(UiTheme.Font, new Vector2(x, y), _left, HorizontalAlignment.Right, w, UiTheme.FontSmall, UiTheme.Text);
        }
        if (_best.Length > 0) DrawString(UiTheme.Font, new Vector2(x, y += 18), _best, HorizontalAlignment.Left, w, UiTheme.FontSmall, UiTheme.TextDim);
        if (_sights.Length > 0) DrawString(UiTheme.Font, new Vector2(x, y += 18), _sights, HorizontalAlignment.Left, w, UiTheme.FontSmall, UiTheme.Text);
        if (_group.Length > 0) DrawString(UiTheme.Font, new Vector2(x, y += 18), _group, HorizontalAlignment.Left, w, UiTheme.FontSmall, UiTheme.Text);
        if (_notice.Length > 0)
        {
            DrawMultilineString(UiTheme.Font, new Vector2(x, y += 20), _notice, HorizontalAlignment.Left, w, UiTheme.FontSmall, 2, UiTheme.Amber);
            y += 20;
        }
        if (_gun.Length > 0) DrawString(UiTheme.Font, new Vector2(x, y += 18), _gun, HorizontalAlignment.Left, w, UiTheme.FontTiny, UiTheme.TextDim);
    }

    private void DrawFace(Vector2 c)
    {
        var face = _layout!.Face;
        float scale = FaceR * 0.96f / (float)face.RingRadii[9];
        DrawRect(new Rect2(c - new Vector2(FaceR, FaceR), new Vector2(FaceR, FaceR) * 2), Paper);
        DrawCircle(c, (float)face.BlackRadius * scale, Ink, antialiased: true);
        for (int i = 0; i < 10; i++)
            DrawArc(c, (float)face.RingRadii[i] * scale, 0, Mathf.Tau, 48, face.RingRadii[i] <= face.BlackRadius ? LineOnBlack : Line, 1f, true);
        for (int i = 0; i < _state!.Marks.Count; i++)
        {
            var m = _state.Marks[i];
            if (!m.OnCard) continue;
            bool last = i == _state.Marks.Count - 1;
            var at = c + (new Vector2(m.Right, -m.Up) * scale).LimitLength(FaceR - 10);
            // the last one is bigger and ringed, not only another colour
            DrawCircle(at, last ? 9 : 7.5f, last ? UiTheme.Text : UiTheme.Amber, antialiased: true);
            DrawArc(at, last ? 10 : 8, 0, Mathf.Tau, 20, Ink, last ? 2f : 1f, true);
            DrawString(UiTheme.Bold, at + new Vector2(-9, 4), _numbers[i], HorizontalAlignment.Center, 18, UiTheme.FontTiny, Ink);
        }
        if (_aim is not { } aim) return;
        var p = c + (new Vector2(aim.X, -aim.Y) * scale).LimitLength(FaceR);
        DrawLine(p + new Vector2(-14, 0), p + new Vector2(14, 0), UiTheme.Bad, 2);
        DrawLine(p + new Vector2(0, -14), p + new Vector2(0, 14), UiTheme.Bad, 2);
    }
}

/// <summary>
/// What the shooter looks through (#2407): a dark tube, a foresight ring a little wider than the black, to hold the black in the middle of, a fine dot, and
/// the breath left under it. The picture itself is the world through a narrow field of view, so it wanders with the hold.
/// </summary>
public partial class RangeSight : Control
{
    private static readonly Color Tube = new(0.02f, 0.02f, 0.025f), Ring = new(0.05f, 0.05f, 0.06f, 0.95f), Rim = new(1, 1, 1, 0.55f), Dot = new(1f, 0.35f, 0.1f);
    private float _ring, _breath = -1;
    private bool _held;

    public RangeSight()
    {
        Name = "RangeSight";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
    }

    public void Show(bool on, float fovDeg, TargetFace face, float distance, float breath, bool held)
    {
        if (Visible != on) Visible = on;
        if (!on) return;
        // the foresight's hole a third wider than the black, in this picture's pixels
        float ring = (float)face.BlackRadius * 1.33f / distance / Mathf.Tan(Mathf.DegToRad(fovDeg) / 2) * Size.Y / 2;
        breath = Mathf.Round(breath * 100) / 100;
        if (Mathf.IsEqualApprox(ring, _ring) && breath == _breath && held == _held) return;
        (_ring, _breath, _held) = (ring, breath, held);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size / 2;
        float tube = Size.Y * 0.46f, wide = Size.Length() / 2 - tube + 20;
        DrawArc(c, tube + wide / 2, 0, Mathf.Tau, 96, Tube, wide, true);
        DrawArc(c, _ring + 3, 0, Mathf.Tau, 64, Ring, 6, true);
        DrawArc(c, _ring + 7, 0, Mathf.Tau, 64, Rim, 1.5f, true);
        DrawCircle(c, 2.5f, Dot, antialiased: true);
        var bar = new Rect2(c.X - 70, c.Y + tube - 56, 140, 8);
        DrawRect(bar.Grow(3), new Color(UiTheme.Glass, 0.85f));
        DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * _breath, bar.Size.Y)), _held ? UiTheme.Amber : _breath < 0.25f ? UiTheme.Bad : UiTheme.TextDim);
        DrawString(UiTheme.Font, new Vector2(bar.Position.X, bar.Position.Y - 8), "Breath", HorizontalAlignment.Center, bar.Size.X, UiTheme.FontSmall, UiTheme.Text);
    }
}
