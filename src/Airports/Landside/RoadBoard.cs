using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Landside;

/// <summary>How large an airport's road sign is (#3386): for the piece that draws it and for the plan that finds room for it. Metres.</summary>
public static class RoadBoard
{
    /// <summary>Round the symbol and the words, and the symbol itself, in letters' height.</summary>
    public const float Pad = 0.7f, Symbol = 1.7f;
    private const float Wide = 0.56f;
    /// <summary>One post under a board up to this wide, else two.</summary>
    private const float OnePost = 2.4f;

    public static float Letter(RoadClass on) => on is RoadClass.Motorway or RoadClass.Expressway ? 0.46f : on is RoadClass.Major or RoadClass.Ramp ? 0.26f : 0.2f;

    /// <summary>A board's width, by how many letters it has.</summary>
    public static float Width(RoadClass on, int letters)
    {
        float em = Letter(on);
        return em * (Pad * 4 + Symbol * 2 + Math.Max(2, letters * Wide));
    }

    public static float Height(RoadClass on) => Letter(on) * (Symbol + 2 * Pad);

    /// <summary>The lowest board's lower edge over the ground.</summary>
    public static float Low(RoadClass on) => on is RoadClass.Motorway or RoadClass.Expressway ? 1.6f : 2.1f;

    /// <summary>How far its posts stand from its middle, 0 for a single one.</summary>
    public static float Legs(float width) => width > OnePost ? width * 0.32f : 0;
}
