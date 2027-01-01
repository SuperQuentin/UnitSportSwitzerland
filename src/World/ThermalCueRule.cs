namespace UnitSport.World;

/// <summary>Who sees the rising specks and cloud puffs of <c>ThermalCues</c> (#2731, #2671, <c>docs/notes/world/air-lift.md</c>).</summary>
public static class ThermalCueRule
{
    /// <summary>
    /// Only a pilot, in every style: they are cues for gliding. From the ground they read as nothing real: cream discs that
    /// gather in a clear midday sky as the thermals build (#2671: one street picture in four), and a pale angular puff.
    /// </summary>
    public static bool Shown(bool flying) => flying;
}
