using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>The line over the hotbar for the sky balloon (#3293): who it would go to while it is held, how to cut it while it carries you.</summary>
public partial class BalloonHint : CanvasLayer
{
    private Label _label = null!;
    private double _next;
    private int _shown = -1;

    public override void _Ready()
    {
        Layer = 4;
        _label = new Label { Visible = false, HorizontalAlignment = HorizontalAlignment.Center };
        _label.AnchorLeft = 0f; _label.AnchorRight = 1f; _label.AnchorTop = 0.58f; _label.AnchorBottom = 0.58f;
        _label.AddThemeFontSizeOverride("font_size", 18);
        _label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        _label.AddThemeConstantOverride("outline_size", 5);
        AddChild(_label);
    }

    /// <summary>Every frame from the item controller (<paramref name="player"/>: the local one, or null).</summary>
    public void Step(FootPlayer? player, bool usable, ItemId held)
    {
        // 1 flying, 2 held with someone in front, 3 held alone, 0 nothing
        int want = 0;
        if (player is { BalloonState: not FootPlayer.BalloonNone }) want = 1;
        else if (player != null && usable && held == ItemId.SkyBalloon)
        {
            // who is in front is looked up a few times a second, not every frame
            if (Time.GetTicksMsec() / 1000.0 < _next) return;
            _next = Time.GetTicksMsec() / 1000.0 + 0.25;
            want = Balloons.Target(player).Body != null ? 2 : 3;
        }
        if (want == _shown) return;
        _shown = want;
        _label.Visible = want != 0;
        if (want != 0)
            _label.Text = InputHints.Format(want switch
            {
                1 => "{jump}: cut the line",
                2 => "{use_item}: tie the balloon to them",
                _ => "{use_item}: tie the balloon to yourself",
            });
    }
}
