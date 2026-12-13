using System;
using Godot;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.World;

/// <summary>
/// The HUD line "Right turn on red: stop, then yield" (#2228) while the local player drives a car up to a red light where the rules
/// let it turn right after stopping (Ontario's HTA s. 144(19); never in Switzerland). No key: the turn is the same steering on every
/// device (keyboard, pad, the VR wheel). Floating text in the menus' style (docs/notes/ui/style-guide.md) over the lower middle; a
/// CanvasLayer, so it shows on the monitor and on the headset's panel alike (as <c>XrNotice</c>). Read four times a second.
/// </summary>
public partial class RedTurnHint : CanvasLayer
{
    public const string Text = "Right turn on red: stop, then yield to people crossing and to traffic";

    private readonly Func<FootPlayer?> _player;
    private Label _label = null!;
    private double _since;

    public RedTurnHint(Func<FootPlayer?> player) => _player = player;

    /// <summary>Whether the line shows (the checks).</summary>
    public bool Showing => _label.Visible;

    public override void _Ready()
    {
        Name = "RedTurnHint";
        Layer = 5;
        _label = UiKit.Text(Text, UiTheme.FontHeading, UiTheme.Text, bold: true);
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        _label.MouseFilter = Control.MouseFilterEnum.Ignore;
        _label.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _label.GrowHorizontal = Control.GrowDirection.Both;
        _label.OffsetTop = -190;
        _label.OffsetBottom = -160;
        _label.AddThemeConstantOverride("outline_size", 4);
        _label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.55f));
        _label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.45f));
        _label.AddThemeConstantOverride("shadow_offset_y", 2);
        _label.Visible = false;
        AddChild(_label);
    }

    public override void _Process(double delta)
    {
        _since += delta;
        if (_since < 0.25) return;
        _since = 0;
        bool show = false;
        if (_player() is { } p && IsInstanceValid(p) && CarCatalog.IsCar(p.Ride) && Traffic.Current is { } traffic)
        {
            var forward = -p.GlobalTransform.Basis.Z;
            var v = p.WorldVelocity;
            if (v.LengthSquared() > 1f) forward = v;
            forward.Y = 0;
            show = forward.LengthSquared() > 1e-6f && traffic.RightOnRedAhead(p.GlobalPosition, forward.Normalized());
        }
        if (show != _label.Visible) _label.Visible = show;
    }
}
