using UnitSport.Styles;

namespace UnitSport.World;

/// <summary>Who sees the rising specks and cloud puffs of <c>ThermalCues</c> (#2731, <c>docs/notes/world/air-lift.md</c>).</summary>
public static class ThermalCueRule
{
    /// <summary>Always in PS1 and Cartoon; in the realistic styles only while the player flies.</summary>
    public static bool Shown(VisualStyle style, bool flying) =>
        flying || style is not (VisualStyle.RealisticLow or VisualStyle.RealisticHigh);
}
