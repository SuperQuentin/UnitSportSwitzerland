namespace UnitSport.Terrain.Format;

/// <summary>How a lift's cable hangs (#3383): the game's lines and the tool that surveys them ask the same rule.</summary>
public static class RopewayCable
{
    /// <summary>
    /// A hanging cable's lowest point is span² / (8 · this) below the straight line between its supports, m: pulled as hard as
    /// ropeways are. A long span hangs no deeper than <see cref="MostSag"/> of its length.
    /// </summary>
    private const float Tension = 2200f, MostSag = 0.03f;

    /// <summary>How far below the straight line between two supports the cable is, a part <paramref name="t"/> (0..1) of the span along, m.</summary>
    public static float Sag(float span, float t) => Math.Min(span * span / (8 * Tension), MostSag * span) * 4 * t * (1 - t);

    /// <summary>Where <see cref="RopewayInfo.Mast0"/> stands, m from the line's end: where a carrier's rail has joined the cable.</summary>
    public const float MastAt = 28f;

    /// <summary>How far from the end the cable is level, and over how far a carrier's rail bends to it after its platform, m.</summary>
    public const float GondolaPlatform = 8f, ChairPlatform = 5f, RailBend = 20f, Beyond = 1.5f, CableCarLevel = 3f;
}
