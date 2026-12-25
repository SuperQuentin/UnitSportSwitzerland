namespace UnitSport.Terrain.Format;

/// <summary>
/// The register's year put into built buildings again (#2775): a <c>.bldg</c> tile's Swiss buildings get the year
/// <c>BuildingExtractor</c> reads today, the GWR's exact year or else the last year of its period
/// (<see cref="EntranceYear.LastYear"/>), by EGID, and nothing else changes. A rebuild takes the years without
/// re-extracting the buildings, which would drop the French ones merged into the border tiles (<c>FranceStage</c>;
/// putting them back merges French roads into rewritten road tiles too). A building with no EGID, a French one
/// (no EGID, its year the French marker) or an EGID the register no longer holds keeps its year.
/// </summary>
public static class BuildingYears
{
    /// <summary>The year a building gets from the register, as the extractor stores it (0: unknown).</summary>
    public static ushort Stored(int? gbauj, int? gbaup) =>
        (ushort)Math.Clamp(EntranceYear.LastYear(gbauj, gbaup) ?? 0, 0, ushort.MaxValue);

    /// <summary>
    /// Each building's year from <paramref name="yearOf"/> (null: the EGID is not in the register), in place by index;
    /// returns how many changed.
    /// </summary>
    public static int Apply(BuildingTile tile, Func<uint, ushort?> yearOf)
    {
        int changed = 0;
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var b = tile.Buildings[i];
            if (b.Egid == 0 || yearOf(b.Egid) is not { } year || year == b.YearBuilt) continue;
            tile.Buildings[i] = new Building
            {
                Kind = b.Kind, Egid = b.Egid, YearBuilt = year, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift,
            };
            changed++;
        }
        tile.RegisterYears = true;
        return changed;
    }
}
