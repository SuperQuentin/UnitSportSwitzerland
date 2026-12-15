using Godot;

namespace UnitSport.Player;

/// <summary>
/// A wet fursuit (#2342, the convention's heated pool): <see cref="Soaked"/> is set while the suit is soaked and replicates on change, so every peer
/// draws the fur darker and slicker (shader <c>fur_wet</c> in <c>shaders/body/avatar.gdshaderinc</c>, an instance uniform of this figure: the suit's
/// material is shared by every wearer of it). The convention's server decides (<c>FurconService</c>, from the pool's volume and the drying) and tells the owner, whose
/// body is the one that writes it (a server-run bot's body is set directly). The uniform is set once on change and again on a new figure, never per frame.
/// </summary>
public partial class FootPlayer
{
    /// <summary>The fursuit is soaked (it came out of the pool and has not dried).</summary>
    [Export] public bool Soaked { get; set; }

    private static readonly StringName FurWet = "fur_wet";
    private Node? _soakFigure;
    private bool _soakShown;

    /// <summary>Whether the figure's fur is drawn wet right now (checks).</summary>
    public bool SoakDrawn => _soakShown && _soakFigure == _walker;

    private void ApplySoak()
    {
        if (_walker == null || (_soakFigure == _walker && _soakShown == Soaked)) return;
        _walker.SetInstanceShaderParameter(FurWet, Soaked ? 1f : 0f);
        _soakFigure = _walker;
        _soakShown = Soaked;
    }
}
