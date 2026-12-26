using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The lifts the main story sends people to (#2659), known without a map's help: <c>ropeways.json</c> comes with the ski slopes,
/// which a map need not have, and without it the cable car to Bettmeralp was a nameless gondola. A map's own file goes first.
/// The same on every peer: it changes how a line runs.
/// </summary>
public static class KnownLifts
{
    public static readonly RopewayInfo[] All =
    [
        new(2649120, 1135760, 2647654, 1137394, "cable_car", 0, 125, null, "Betten - Bettmeralp"),
        new(2649099, 1135753, 2648434, 1136161, "cable_car", 0, 48, null, "Betten Talstation - Betten Dorf"),
        new(2648416, 1136188, 2647641, 1137387, "cable_car", 0, 50, null, "Betten Dorf - Bettmeralp"),
        new(2648129, 1138069, 2649096, 1140089, "gondola", 8.5f, 8, null, "Bettmeralp - Bettmerhorn"),
    ];

    /// <summary>The map's lifts, and those of <see cref="All"/> it does not have.</summary>
    public static RopewayInfoIndex With(RopewayInfoIndex? map)
    {
        var all = new List<RopewayInfo>(map?.Ropeways ?? []);
        // whose two ends the map has are its own, whatever it calls them; side by side ones are told apart by their own ends
        all.AddRange(All.Where(k => map?.Match(k.E0, k.N0, k.E1, k.N1, 15) == null));
        return new RopewayInfoIndex { Ropeways = all };
    }
}
