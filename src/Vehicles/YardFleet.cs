using System.Linq;
using UnitSport.Player;

namespace UnitSport.Vehicles;

/// <summary>
/// What stands in an industrial yard beyond cars (#496 phase 3): the goods vehicles only, never a bus or a coach, which belong
/// to an operator's depot and not to a haulier's, and never a farm's (#3356): a farm tractor has a drawbar as a lorry has, and
/// its implements are trailers in the catalogue, so a works between blocks of flats once parked a mower.
/// <see cref="DormantSlots.ForSite"/> picks by index: a change here changes what stands in every yard, nothing saved or sent.
/// </summary>
public static class YardFleet
{
    /// <summary>The kinds that pull, and the rigid.</summary>
    public static readonly int[] Heavies = HeavyCatalog.All
        .Where(h => !h.Farm && (h.Takes != Coupling.None || h.Sections.Length == 1 && h.Label.Contains("rigid")))
        .Select(h => (int)h.Kind).ToArray();

    /// <summary>
    /// The trailers a yard holds, as <c>TrailerCatalog</c> codes with a load already in them. Each
    /// trailer appears empty, part and fully loaded, so a row of them is not all the same.
    /// </summary>
    public static readonly int[] Trailers = Enumerable.Range(0, TrailerCatalog.All.Count)
        .Where(i => !TrailerCatalog.All[i].Farm)
        .SelectMany(i => new[] { TrailerCatalog.Code(i, 0f), TrailerCatalog.Code(i, 0.55f), TrailerCatalog.Code(i, 1f) })
        .ToArray();

    /// <summary>Whether a puller of this kind takes the trailer of this code (<see cref="HeavySpec.Accepts"/>).</summary>
    public static bool Accepts(int kind, int code) =>
        HeavyCatalog.For((RideKind)kind) is { } puller && TrailerCatalog.For(code) is { } trailer && puller.Accepts(trailer);
}
