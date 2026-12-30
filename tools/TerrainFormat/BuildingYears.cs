namespace UnitSport.Terrain.Format;

/// <summary>What the register says of one building's age (#2775): its exact year (GBAUJ, 0 none) and its raw period (GBAUP code 8011-8023, 0 none).</summary>
public readonly record struct RegisterAge(ushort Year, ushort Period)
{
    public static RegisterAge Of(int? gbauj, int? gbaup) => new(Clamp(gbauj), Clamp(gbaup));

    private static ushort Clamp(int? v) => (ushort)Math.Clamp(v ?? 0, 0, ushort.MaxValue);
}

/// <summary>
/// The register's ages put into built buildings again (#2775): a <c>.bldg</c> tile's Swiss buildings get, by EGID, the
/// exact year the extractor reads (GBAUJ, as <see cref="Building.YearBuilt"/>) and the raw period beside it
/// (<see cref="BuildingTile.Periods"/>), and nothing else changes. A period never becomes a year here: the register
/// fills some communes with one and files some old houses by a renovation, so the game decides what it may say
/// (<c>BuildingAges</c>). A rebuild takes them without re-extracting the buildings, which would drop the
/// French ones merged into the border tiles (<c>FranceStage</c>). A building with no EGID, a French one (no EGID, its
/// year the French marker) or an EGID the register no longer holds keeps its year.
/// </summary>
public static class BuildingYears
{
    /// <summary>
    /// Each building's year and period from <paramref name="ageOf"/> (null: the EGID is not in the register), in place by
    /// index; returns how many years and how many periods changed. The tile is marked as carrying both.
    /// </summary>
    public static (int Years, int Periods) Apply(BuildingTile tile, Func<uint, RegisterAge?> ageOf)
    {
        int years = 0, periods = 0;
        var old = tile.Periods;
        var now = new Dictionary<uint, ushort>();
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var b = tile.Buildings[i];
            if (b.Egid == 0) continue;
            if (ageOf(b.Egid) is not { } age)
            {
                if (old != null && old.TryGetValue(b.Egid, out var kept)) now[b.Egid] = kept;
                continue;
            }
            if (age.Period != 0) now[b.Egid] = age.Period;
            if (age.Year == b.YearBuilt) continue;
            tile.Buildings[i] = new Building
            {
                Kind = b.Kind, Egid = b.Egid, YearBuilt = age.Year, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift, Shaft = b.Shaft, Dwellings = b.Dwellings, Lining = b.Lining,
            };
            years++;
        }
        foreach (var (egid, p) in now)
            if (old == null || !old.TryGetValue(egid, out var was) || was != p) periods++;
        if (old != null) periods += old.Keys.Count(e => !now.ContainsKey(e));
        tile.Periods = now;
        tile.RegisterYears = true;
        return (years, periods);
    }

    /// <summary>The periods of <paramref name="buildings"/> from <paramref name="periodOf"/> (0: none), by EGID.</summary>
    public static Dictionary<uint, ushort> PeriodsOf(IEnumerable<Building> buildings, Func<uint, ushort> periodOf)
    {
        var periods = new Dictionary<uint, ushort>();
        foreach (var b in buildings)
            if (b.Egid != 0 && periodOf(b.Egid) is var p and not 0) periods[b.Egid] = p;
        return periods;
    }
}
