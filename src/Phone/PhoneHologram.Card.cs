using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Ui;

namespace UnitSport.Phone;

public sealed partial class PhoneHologram
{
    /// <summary>Travel was pressed on the picked place's card (or the pad's A, Enter): where, its name, the place-search place if it is one.</summary>
    public event Action<GlobalPos, string, Place?>? TravelAsked;

    private CanvasLayer? _ui;
    private PanelContainer _card = null!;
    private Label _cardTitle = null!, _cardDetail = null!, _keys = null!;
    private Button _travel = null!;
    private Control _strip = null!;
    private long _keysSpan = -1;
    private float _keysFactor;
    private bool _keysPad;
    private readonly System.Text.StringBuilder _sb = new();

    /// <summary>The picked place's card is up (desktop, pad and touch; VR has the phone's glass).</summary>
    public bool CardShown => _card is { Visible: true };
    /// <summary>The card's rectangle on the screen: a click there is the card's, not the relief's.</summary>
    public Rect2 CardRect => _card is { Visible: true } ? _card.GetGlobalRect() : default;

    /// <summary>The card and the key strip (desktop, pad and touch), built on first use.</summary>
    private void BuildUi()
    {
        if (_ui != null) return;
        _ui = new CanvasLayer { Name = "HologramUi", Layer = 6 };
        AddChild(_ui);
        var root = new Control { Name = "Root", MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _ui.AddChild(root);

        _card = new PanelContainer { Name = "Card", Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _card.AddThemeStyleboxOverride("panel", UiTheme.Flat(new Color(0.03f, 0.09f, 0.13f, 0.92f), 8, 12, 8, new Color(0.56f, 0.91f, 1f, 0.45f), 1));
        var row = UiKit.HBox(10);
        _card.AddChild(row);
        var text = UiKit.VBox(2);
        _cardTitle = UiKit.Text("", UiTheme.FontBody + 2, UiTheme.Text, bold: true);
        _cardDetail = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
        text.AddChild(_cardTitle);
        text.AddChild(_cardDetail);
        row.AddChild(text);
        _travel = UiKit.Button("Travel", primary: true, minWidth: 88);
        _travel.FocusMode = Control.FocusModeEnum.None;
        _travel.ButtonDown += () => UiMotion.Press(_travel);
        _travel.Pressed += TravelSelected;
        row.AddChild(_travel);
        var close = UiKit.Button("✕", minWidth: 30);
        close.FocusMode = Control.FocusModeEnum.None;
        close.TooltipText = "Close the card";
        close.Pressed += () => Select(null);
        row.AddChild(close);
        root.AddChild(_card);

        _strip = new PanelContainer { Name = "Keys", MouseFilter = Control.MouseFilterEnum.Ignore };
        _strip.AddThemeStyleboxOverride("panel", UiTheme.Flat(new Color(0.02f, 0.05f, 0.08f, 0.62f), 4, 10, 4));
        _strip.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _strip.GrowHorizontal = Control.GrowDirection.Both;
        _strip.GrowVertical = Control.GrowDirection.Begin;
        _strip.OffsetBottom = -14;
        _keys = UiKit.Text("", UiTheme.FontSmall, UiTheme.Text);
        _keys.MouseFilter = Control.MouseFilterEnum.Ignore;
        _strip.AddChild(_keys);
        root.AddChild(_strip);
        SelectionChanged += OnSelection;
    }

    /// <summary>The card and the strip shown with the hologram on a screen (not in VR, which says it on the glass).</summary>
    private void ShowUi(bool on)
    {
        if (on) BuildUi();
        if (_ui == null) return;
        _ui.Visible = on;
        if (on) UpdateKeys(force: true);
    }

    private void OnSelection(Pick? pick)
    {
        if (_ui == null || _vr) return;
        if (pick is not { } p)
        {
            if (_card.Visible) UiMotion.Close(_card, () => { if (_selected == null) _card.Visible = false; });
            return;
        }
        _cardTitle.Text = p.Title;
        _cardDetail.Text = p.Detail;
        _travel.Disabled = !Permissions.CanTeleport;
        _travel.TooltipText = Permissions.CanTeleport ? "Go there through the phone" : "This server does not allow travelling";
        bool was = _card.Visible;
        _card.Visible = true;
        _card.ResetSize();
        if (!was) UiMotion.Open(_card);
        else UiMotion.Pop(_card, 1.04f);
    }

    /// <summary>Travel to the selected place (the card's button, Enter, the pad's A on the card).</summary>
    public void TravelSelected()
    {
        if (_selected is not { } p || !Permissions.CanTeleport) return;
        TravelAsked?.Invoke(p.At, p.Title, p.Place);
    }

    /// <summary>Each frame while up on a screen: the card follows its place on the relief; the strip says the keys of the device in use.</summary>
    private void StepUi()
    {
        if (_ui is not { Visible: true }) return;
        UpdateKeys(force: false);
        if (!_card.Visible || GetViewport().GetCamera3D() is not { } cam) return;
        var at = _selRing.GlobalPosition;
        if (cam.IsPositionBehind(at)) return;
        var p = cam.UnprojectPosition(at);
        var size = _card.Size;
        var view = GetViewport().GetVisibleRect().Size;
        var want = new Vector2(Mathf.Clamp(p.X + 28f, 8f, view.X - size.X - 8f), Mathf.Clamp(p.Y - size.Y * 0.5f, 8f, view.Y - size.Y - 60f));
        if (!_card.Position.IsEqualApprox(want)) _card.Position = want;
    }

    /// <summary>The strip's keys, its vertical factor and the disc's span; text only when it changes.</summary>
    private void UpdateKeys(bool force)
    {
        // what the strip says changes with the device, the factor and the span (in tenths of a kilometre, or metres): text only then
        bool pad = InputHints.Pad;
        double across = 2 * ShownHalfM;
        long span = across >= 1000 ? (long)Math.Round(across / 100) : (long)Math.Round(across);
        if (!force && pad == _keysPad && span == _keysSpan && VerticalFactor == _keysFactor) return;
        _keysPad = pad;
        _keysSpan = span;
        _keysFactor = VerticalFactor;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        _sb.Clear();
        if (Platform.IsTouch) _sb.Append("drag  turn      pinch  zoom      tap  pick");
        else if (pad)
        {
            _sb.Append("R stick  turn, zoom      D-pad  move      A  pick, then travel      X  me      ");
            _sb.Append(InputHints.Label(PlayerInput.MapHologram)).Append("  flat map      B  back");
        }
        else
        {
            _sb.Append("drag  turn      wheel  zoom      click  pick      arrows  move      Home  me      ");
            _sb.Append(InputHints.Label(PlayerInput.MapHologram)).Append("  flat map      Esc  back");
        }
        _sb.Append("      ·      heights ×").Append(VerticalFactor.ToString("0.#", inv)).Append("      ");
        if (across >= 10_000) _sb.Append(inv, $"{across / 1000:0} km");
        else if (across >= 1000) _sb.Append(inv, $"{across / 1000:0.0} km");
        else _sb.Append(inv, $"{across:0} m");
        _sb.Append(" across");
        _keys.Text = _sb.ToString();
    }
}
