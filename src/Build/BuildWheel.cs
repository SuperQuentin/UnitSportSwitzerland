using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Ui;

namespace UnitSport.Build;

/// <summary>
/// The hammer's build wheel (#2414): hold the emote wheel's action (B, the middle button, or E with nothing to act on; D-pad up on a pad, a tap of it still turns
/// the piece; the right stick up in VR) with the hammer in hand, aim at a piece with the mouse, the right stick or the
/// right hand, change the material with the wheel, Q / E, D-pad left / right or the left stick, let go to pick.
/// Esc / pad B cancels. Same ring as the emote wheel and the quick menu (<see cref="Radial"/>); what it decides
/// (counts, what is dimmed and why, what letting go picks) is <see cref="BuildWheelLogic"/>.
/// While it is open it holds <see cref="UiFocus"/> (no walking keys, no camera, no Use). Docs: <c>docs/notes/build/building.md</c>.
/// </summary>
public partial class BuildWheel : CanvasLayer
{
    private static readonly StringName NLookLeft = PlayerInput.LookLeft, NLookRight = PlayerInput.LookRight,
        NLookUp = PlayerInput.LookUp, NLookDown = PlayerInput.LookDown;

    // written as a cast: the flat-LV95 ratchet counts every easting member by pattern
    private const Key NextKey = (Key)'E';

    private readonly BuildTool _tool;
    private readonly ItemController? _items;
    private readonly PieceRow[] _rows = new PieceRow[BuildWheelLogic.Order.Length];
    private readonly Func<ItemId, int> _have;
    internal static readonly Func<ItemId, string> NameOf = id => ItemDefs.Get(id)?.Name ?? id.ToString();
    private Drawing _view = null!;
    private Vector2 _aim;
    private int _aimed = -1;
    private BuildMaterial _shown;
    private bool _takeShown;

    public BuildWheel(BuildTool tool, ItemController? items)
    {
        _tool = tool;
        _items = items;
        _have = id => _items?.Inventory.CountPlain(id) ?? 0;
    }

    public BuildWheel() : this(null!, null) { }

    public bool IsOpen => _view is { Visible: true };

    /// <summary>The sector aimed (an index into <see cref="BuildWheelLogic.Order"/>), −1 for none.</summary>
    public int Aimed => _aimed;

    /// <summary>The material the row under the ring shows now (what letting go would apply).</summary>
    public BuildMaterial Shown => _shown;

    /// <summary>The row shows "Take back" (#2434): letting go turns take-back mode on. <see cref="Shown"/> is then the material it was on before.</summary>
    public bool TakeBackShown => _takeShown;

    /// <summary>Probes: aims the ring as a stick would (−1..1; zero is nothing aimed).</summary>
    public void AimAt(Vector2 stick)
    {
        _aim = stick;
        Aim();
    }

    public override void _Ready()
    {
        Layer = 6;
        _view = new Drawing(this) { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_view);
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        if (IsOpen) Close(choose: false);
    }

    /// <summary>The hammer is in hand and the body may use it: on foot, on screen, not downed, in a menu or a fight.</summary>
    private bool Usable =>
        _items is { } it && it.UsablePlayer != null
        && BuildWheelLogic.StaysOpen(it.Inventory.HeldId == ItemId.Hammer, !it.Ui.IsOpen);

    public override void _UnhandledInput(InputEvent e)
    {
        // a pad's (and VR's) D-pad up is told from a tap by ItemController, which opens the wheel on a hold
        if (IsOpen || e is InputEventJoypadButton || e.IsEcho() || UiFocus.TextEntryActive || !e.IsActionPressed(PlayerInput.EmoteWheel)) return;
        if (Open()) GetViewport().SetInputAsHandled();
    }

    /// <summary>The action that opened it, whose release picks (B and the pad by default, the middle button, or E).</summary>
    private string _openedBy = PlayerInput.EmoteWheel;

    /// <summary>
    /// Opens the wheel on the piece and material in hand, held by <paramref name="by"/>. False when the hammer is not in a
    /// hand that may use it.
    /// </summary>
    public bool Open(string by = PlayerInput.EmoteWheel)
    {
        if (IsOpen || UiFocus.TextEntryActive || !Usable) return false;
        _openedBy = by;
        _aim = Vector2.Zero;
        _aimed = -1;
        _shown = _tool.Material;
        _takeShown = _tool.TakeBack;   // the mode is on: the wheel opens on it
        _items!.Inventory.SetHolstered(false);   // a holstered hammer would end the mode as soon as it was chosen
        Refresh();
        _view.Visible = true;
        _view.QueueRedraw();
        SetProcess(true);
        _items!.Inventory.Changed += OnPack;
        // in VR the right hand aims, from where it is now (#437)
        if (XR.XrSession.Active) XR.XrSession.ZeroHandAim();
        UiFocus.Set(this, true);
        return true;
    }

    private void OnPack()
    {
        if (!IsOpen) return;
        Refresh();
        _view.QueueRedraw();
    }

    private void Refresh()
    {
        for (int i = 0; i < _rows.Length; i++) _rows[i] = BuildWheelLogic.Row(BuildWheelLogic.Order[i], _shown, _have, NameOf);
    }

    /// <summary>A middle click let go sooner than this, with nothing aimed or changed, was a ping and not a pick.</summary>
    private const double ClickSeconds = 0.25;
    private double _clickedAt = -1;
    /// <summary>Quick middle clicks passed on as a ping (for probes).</summary>
    public int ClickPings { get; private set; }

    public override void _Input(InputEvent e)
    {
        if (!IsOpen)
        {
            // the middle button with the hammer in hand (#3092): here, before the body's shoulder swap and the match's ping
            if (e.IsActionPressed(PlayerInput.BuildWheel) && !e.IsEcho()
                && (MouseCapture.Mode == Input.MouseModeEnum.Captured || _tool.AlwaysShow) && Open(PlayerInput.BuildWheel))
            {
                _clickedAt = e.IsAction(PlayerInput.Ping) ? GameClock.Now : -1;
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        switch (e)
        {
            // opened with E (#3092): E only holds it open, so neither it nor its echo steps the material
            case InputEventKey or InputEventMouseButton
                when _openedBy == PlayerInput.InteractMount && e.IsPressed() && e.IsAction(PlayerInput.InteractMount):
                break;
            case InputEventMouseMotion m:
                // the pointer stays captured; its motion pushes a virtual stick, as the emote wheel's
                _aim = (_aim + m.Relative / 90f).LimitLength(1.2f);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }:
                Step(-1);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }:
                Step(1);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }:
                Close(choose: true);
                break;
            case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Q }:
                Step(-1);
                break;
            case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: NextKey }:
                Step(1);
                break;
            default:
                // only what opened it lets it go
                if (e.IsActionReleased(_openedBy))
                {
                    if (_openedBy == PlayerInput.BuildWheel) ReleaseClick();
                    else Close(choose: true);
                }
                else if (e.IsActionPressed("ui_left") && !e.IsEcho()) Step(-1);
                else if (e.IsActionPressed("ui_right") && !e.IsEcho()) Step(1);
                else if (e.IsActionPressed(PlayerInput.Menu) || e.IsActionPressed("ui_cancel")) Close(choose: false);
                else if (e.IsActionPressed(PlayerInput.UseItem) || e.IsActionPressed(PlayerInput.AimItem)) { }   // while open, Use builds nothing
                else return;
                break;
        }
        GetViewport().SetInputAsHandled();
    }

    private void Step(int by)
    {
        int choice = BuildWheelLogic.StepChoice(BuildWheelLogic.Choice(_shown, _takeShown), by);
        _takeShown = choice == BuildWheelLogic.TakeBackChoice;
        if (!_takeShown) _shown = (BuildMaterial)choice;
        Refresh();
        _view.QueueRedraw();
    }

    private void ReleaseClick()
    {
        var before = (_tool.Kind, _tool.Material, _tool.TakeBack);
        bool quick = _clickedAt >= 0 && GameClock.Now - _clickedAt < ClickSeconds && _aimed < 0;
        Close(choose: true);
        if (!quick || before != (_tool.Kind, _tool.Material, _tool.TakeBack)) return;
        ClickPings++;
        BattleRoyale.BrManager.Instance?.PingCrosshair();
    }

    public void Close(bool choose)
    {
        _clickedAt = -1;
        if (!IsOpen) return;
        _view.Visible = false;
        SetProcess(false);
        if (_items != null) _items.Inventory.Changed -= OnPack;
        UiFocus.Set(this, false);
        var pick = BuildWheelLogic.Decide(choose && Usable, _takeShown, _tool.TakeBack, _aimed, _tool.Kind, _tool.Material, _shown);
        if (pick.Kind != _tool.Kind || pick.Material != _tool.Material || pick.TakeBack != _tool.TakeBack)
        {
            _tool.Pick(pick.Kind, pick.Material, pick.TakeBack);
            _items?.PlaySound(Audio.SfxSynth.Tick, 1.4f);
        }
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        if (!Usable) { Close(choose: false); return; }
        // the right stick aims directly; it has no captured-pointer drift to accumulate
        var stick = Input.GetVector(NLookLeft, NLookRight, NLookUp, NLookDown);
        if (stick.Length() > 0.5f) _aim = stick;
        // in VR the right hand points at a sector, as a stick would (#437)
        else if (XR.XrSession.Active) _aim = XR.XrSession.HandAim.LimitLength(1.2f);
        Aim();
    }

    private void Aim()
    {
        int before = _aimed;
        _aimed = Radial.Aimed(_aim, _rows.Length);
        if (_aimed != before) _view.QueueRedraw();
    }

    // ---- drawing ----------------------------------------------------------------------------------

    /// <summary>
    /// The ring with a picture, a name and a count in each sector, the aimed piece and its cost in the middle, the four
    /// materials under it with the chosen one framed, and the hints. Laid out in a 580-unit-tall box, shrunk to fit a
    /// short screen (a phone); redrawn only when something changes.
    /// </summary>
    private partial class Drawing : Control
    {
        private const float Inner = 90f, Outer = 232f, Total = 580f, ChipW = 104f, ChipH = 32f, ChipGap = 8f, HotbarRoom = 84f, Gutter = 16f;
        // "Take back" sits apart from the four materials: a wider gap, a wider chip and an icon (#2434)
        private const float TakeGap = 30f, TakeW = 132f, RowW = 4 * ChipW + 3 * ChipGap + TakeGap + TakeW;
        private readonly BuildWheel _w;

        public Drawing(BuildWheel w) => _w = w;
        public Drawing() : this(null!) { }

        public override void _Notification(int what)
        {
            if (what == NotificationResized) QueueRedraw();
        }

        public override void _Draw()
        {
            // above the hotbar (the bottom 84 units), shrunk to fit a short screen: a phone
            float room = Size.Y - HotbarRoom - 2f * Gutter, s = Mathf.Clamp(Mathf.Min(room / Total, (Size.X - 2f * Gutter) / RowW), 0.45f, 1f);
            DrawSetTransform(new Vector2(Size.X * 0.5f, Gutter + Mathf.Max(0f, room - Total * s) * 0.5f), 0f, new Vector2(s, s));
            var centre = new Vector2(0f, Outer + 6f);
            var rows = _w._rows;
            int n = rows.Length, aimed = _w._aimed, current = Array.IndexOf(BuildWheelLogic.Order, _w._tool.Kind);
            bool take = _w._takeShown;   // the eight sectors are dimmed: nothing is picked while "Take back" is shown
            int lit = !take && aimed >= 0 && rows[aimed].Pickable ? aimed : -1;

            Radial.Draw(this, centre, Inner, Outer, n, lit,
                i => BuildGrid.Name(BuildWheelLogic.Order[i]),
                i => take || rows[i].Dimmed ? UiTheme.TextFaint : i == lit ? UiTheme.Amber : UiTheme.Text,
                i => take ? "" : rows[i].Dimmed ? rows[i].Short : $"×{rows[i].Count}",
                labelDrop: 24f);

            float step = Mathf.Tau / n;
            if (!take && aimed >= 0 && lit < 0)   // aimed at one the material does not make: a faint shade, no amber
            {
                float a0 = (aimed - 0.5f) * step - Mathf.Pi * 0.5f;
                Radial.DrawSector(this, centre, Inner, Outer, a0, a0 + step, new Color(1f, 1f, 1f, 0.07f));
            }
            for (int i = 0; i < n; i++)
            {
                float a = i * step - Mathf.Pi * 0.5f;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                var colour = take || rows[i].Dimmed ? new Color(UiTheme.TextFaint, 0.7f) : i == lit ? UiTheme.Amber : UiTheme.Text;
                PieceIcons.Draw(this, BuildWheelLogic.Order[i], centre + dir * (Inner + Outer) * 0.5f + new Vector2(0f, -16f), 17f, colour);
                // the piece in hand: a band on the sector's outer rim (a shape, not only a colour)
                if (i == current && !take) Radial.DrawSector(this, centre, Outer - 7f, Outer + 1f, a - step * 0.3f, a + step * 0.3f, UiTheme.Amber);
            }

            if (take) DrawTakeBackMiddle(centre);
            else DrawMiddle(centre, aimed >= 0 ? aimed : current, aimed < 0);
            DrawMaterials(centre.Y + Outer + 22f);
        }

        private void DrawMiddle(Vector2 centre, int idx, bool isCurrent)
        {
            var row = _w._rows[idx];
            var kind = BuildWheelLogic.Order[idx];
            var lines = BuildWheelLogic.Costs(kind, _w._shown, _w._have);
            bool show = row.Status != PieceStatus.NotAllowed;
            float height = 22f + (isCurrent ? 14f : 0f) + (row.Dimmed ? 30f : 0f) + (show ? lines.Count * 17f : 0f);
            float y = centre.Y - height * 0.5f + 16f;
            var nameColour = isCurrent ? UiTheme.Text : row.Pickable ? UiTheme.Amber : UiTheme.TextDim;
            DrawString(UiTheme.Bold, new Vector2(-Inner, y), BuildGrid.Name(kind), HorizontalAlignment.Center, Inner * 2f, UiTheme.FontBody, nameColour);
            y += 6f;
            if (isCurrent)
            {
                y += 14f;
                DrawString(UiTheme.Font, new Vector2(-Inner, y - 2f), "current piece", HorizontalAlignment.Center, Inner * 2f, UiTheme.FontTiny, UiTheme.TextFaint);
            }
            if (row.Dimmed)
            {
                DrawMultilineString(UiTheme.Font, new Vector2(-Inner + 16f, y + 14f), row.Why, HorizontalAlignment.Center, Inner * 2f - 32f,
                    UiTheme.FontTiny, 2, UiTheme.Warn);
                y += 30f;
            }
            if (!show) return;
            foreach (var line in lines)
                DrawString(UiTheme.Font, new Vector2(-Inner, (y += 17f)), $"{NameOf(line.Id)}  {line.Have} / {line.Need}",
                    HorizontalAlignment.Center, Inner * 2f, UiTheme.FontSmall, line.Enough ? UiTheme.Text : UiTheme.Bad);
        }

        /// <summary>The middle while "Take back" is shown: what letting go does, in a few words.</summary>
        private void DrawTakeBackMiddle(Vector2 centre)
        {
            float y = centre.Y - 46f;
            DrawString(UiTheme.Bold, new Vector2(-Inner, y), "Take back", HorizontalAlignment.Center, Inner * 2f, UiTheme.FontBody + 2, UiTheme.Bad);
            DrawMultilineString(UiTheme.Font, new Vector2(-Inner + 12f, y + 22f), "Use takes the piece you look at back. Full refund, your own pieces.",
                HorizontalAlignment.Center, Inner * 2f - 24f, UiTheme.FontSmall, 5, UiTheme.Text);
        }

        /// <summary>A small arrow turning back, the take-back chip's icon.</summary>
        private void DrawBackIcon(Vector2 at, Color colour)
        {
            DrawArc(at, 7f, -Mathf.Pi * 0.85f, Mathf.Pi * 0.5f, 14, colour, 2.5f);
            var tip = at + new Vector2(-7f, -2f);
            DrawColoredPolygon(new[] { tip + new Vector2(-5f, 1f), tip + new Vector2(5f, 1f), tip + new Vector2(0f, -8f) }, colour);
        }

        private void DrawMaterials(float top)
        {
            int count = BuildGrid.Materials.Length;
            bool takeOn = _w._takeShown;
            float x0 = -RowW * 0.5f;
            for (int i = 0; i < count; i++)
            {
                var rect = new Rect2(x0 + i * (ChipW + ChipGap), top, ChipW, ChipH);
                bool on = !takeOn && i == (int)_w._shown;
                DrawRect(rect, new Color(UiTheme.Glass, 0.95f));
                if (on) DrawRect(rect, new Color(UiTheme.Amber, 0.18f));
                DrawRect(rect, on ? UiTheme.Amber : UiTheme.Hairline, false, on ? 2f : 1.5f);
                // the chosen one also has a pointer above it: not only a colour
                if (on)
                {
                    var tip = new Vector2(rect.Position.X + ChipW * 0.5f, top - 3f);
                    DrawColoredPolygon(new[] { tip, tip + new Vector2(-6f, -7f), tip + new Vector2(6f, -7f) }, UiTheme.Amber);
                }
                DrawString(on ? UiTheme.Bold : UiTheme.Font, new Vector2(rect.Position.X, top + 21f), BuildGrid.Materials[i].Name,
                    HorizontalAlignment.Center, ChipW, UiTheme.FontSmall, on ? UiTheme.Amber : UiTheme.TextDim);
            }
            // the fifth choice: apart from the four, wider, with an icon, in the red of its outline
            var take = new Rect2(x0 + count * (ChipW + ChipGap) - ChipGap + TakeGap, top, TakeW, ChipH);
            var tc = takeOn ? UiTheme.Bad : UiTheme.TextDim;
            DrawRect(take, new Color(UiTheme.Glass, 0.95f));
            if (takeOn) DrawRect(take, new Color(UiTheme.Bad, 0.20f));
            DrawRect(take, takeOn ? UiTheme.Bad : UiTheme.Hairline, false, takeOn ? 2f : 1.5f);
            if (takeOn)
            {
                var tip = new Vector2(take.Position.X + TakeW * 0.5f, top - 3f);
                DrawColoredPolygon(new[] { tip, tip + new Vector2(-6f, -7f), tip + new Vector2(6f, -7f) }, UiTheme.Bad);
            }
            DrawBackIcon(new Vector2(take.Position.X + 22f, top + 17f), tc);
            DrawString(takeOn ? UiTheme.Bold : UiTheme.Font, new Vector2(take.Position.X + 20f, top + 21f), "Take back",
                HorizontalAlignment.Center, TakeW - 20f, UiTheme.FontSmall, tc);
            float y = top + ChipH + 22f;
            string keys = _w._openedBy == PlayerInput.InteractMount ? InputHints.Keyboard(Key.Q)   // E is holding it open
                : $"{InputHints.Keyboard(Key.Q)} / {InputHints.Keyboard(NextKey)}";
            string hint = InputHints.Pad ? InputHints.Format("{ui_left} {ui_right} : material or take back")
                : $"Wheel or {keys} : material or take back";
            // a phone has no cancel control to name: letting go with nothing aimed changes nothing
            string letGo = takeOn ? "Let go: take back mode" : "Let go: pick";
            string help = PlayerInput.HintDevice == InputDevice.Touch ? letGo
                : letGo + "  ·  " + InputHints.Format("{ui_cancel}") + ": cancel";
            DrawRect(new Rect2(-190f, y - 17f, 380f, 42f), new Color(UiTheme.Glass, 0.92f));
            DrawString(UiTheme.Font, new Vector2(-190f, y), hint, HorizontalAlignment.Center, 380f, UiTheme.FontSmall, UiTheme.TextDim);
            DrawString(UiTheme.Font, new Vector2(-190f, y + 18f), help, HorizontalAlignment.Center, 380f, UiTheme.FontTiny, UiTheme.TextFaint);
        }

        private static string NameOf(ItemId id) => BuildWheel.NameOf(id);
    }
}
