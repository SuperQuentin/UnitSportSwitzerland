namespace UnitSport.Player;

/// <summary>
/// The walk's limits on a slope, as numbers. Plain C# with no Godot in it, so the unit tests and
/// the terrain scanner (#3292, <c>Items.TerrainScan</c>) read the very numbers the walker obeys.
/// </summary>
public static class WalkRules
{
    /// <summary>Ground steeper than this, averaged over ±<see cref="SteepReachM"/>, cannot be stood on: it carries you down (#883).</summary>
    public const float StandMaxDeg = 52f;
    /// <summary>How far each side of the feet the slope is averaged (m).</summary>
    public const float SteepReachM = 2f;
    /// <summary>A facet steeper than this is a wall to the walker (<c>FloorMaxAngle</c>).</summary>
    public const float FacetFloorDeg = 66f;
    /// <summary>The share of the pace left at the slowest climb.</summary>
    public const float MaxClimbSlowdown = 0.45f;
    /// <summary>How fast the climb's slowdown grows with the uphill part of the ground's normal.</summary>
    public const float ClimbGain = 1.6f;

    /// <summary>The share of the pace left walking uphill; <paramref name="climb"/> = the sine of the slope along the move.</summary>
    public static float ClimbPace(float climb) =>
        1f + (MaxClimbSlowdown - 1f) * Math.Clamp(climb * ClimbGain, 0f, 1f);

    /// <summary>The slope from which walking straight up is at its slowest (38.7° with these numbers).</summary>
    public static readonly double SlowestClimbDeg = Math.Asin(1.0 / ClimbGain) * 180.0 / Math.PI;
}
