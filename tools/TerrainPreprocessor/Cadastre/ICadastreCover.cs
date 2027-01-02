using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Land cover polygons from the official cadastral survey, already mapped to <see cref="CoverClass"/>
/// (#3565, docs/plans/terrain-engines.md).
/// </summary>
public interface ICadastreCover
{
    /// <summary>The areas whose bounds touch the LV95 box.</summary>
    IEnumerable<CadastreArea> AreasIn(double minE, double minN, double maxE, double maxN);
}

/// <summary>One polygon in LV95: <paramref name="Rings"/> is the outer ring first, then its holes.</summary>
public sealed record CadastreArea(CoverClass Class, IReadOnlyList<(double E, double N)[]> Rings);
