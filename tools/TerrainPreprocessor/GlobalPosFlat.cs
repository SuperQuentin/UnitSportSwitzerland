namespace UnitSport.Core;

/// <summary>
/// The one thing the lifts' lines (<c>src/World/Ropeways/Ropeway.cs</c>, compiled into this tool too, #3383) ask of the game's
/// <c>GlobalPos</c>, which needs Godot.
/// </summary>
internal static class GlobalPos
{
    /// <summary>Metres between two LV95 places on the map.</summary>
    public static double HorizontalDistance(double e0, double n0, double e1, double n1) =>
        Math.Sqrt((e1 - e0) * (e1 - e0) + (n1 - n0) * (n1 - n0));
}
