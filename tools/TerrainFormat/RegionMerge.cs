namespace UnitSport.Terrain.Format;

/// <summary>
/// The region-wide files of two builds as one (#2680): the chunk folder's, made for LV95 tiles, and the leaf folder's beside
/// it. A download makes the second alone, so a copy may hold either or both, over different ground. What the first already has,
/// by its own name, stays as it is.
/// </summary>
public static class RegionMerge
{
    /// <summary><c>pois.bin</c> as bytes: the one there is unchanged, two as one file.</summary>
    public static byte[]? Pois(byte[]? first, byte[]? second)
    {
        if (first == null || second == null) return first ?? second;
        var into = PoiFile.Decode(first);
        var other = PoiFile.Decode(second);
        var have = into.Pois.Select(p => (p.Kind, p.Hash)).ToHashSet();
        var added = other.Pois.Where(p => have.Add((p.Kind, p.Hash))).ToList();
        if (added.Count == 0) return first;
        into.Pois.AddRange(added);
        // completion is counted against a canton's totals: what was added counts too, a canton new to the first comes whole
        for (int i = 0; i < into.Cantons.Count; i++)
        {
            var c = into.Cantons[i];
            into.Cantons[i] = c with
            {
                Tier1 = c.Tier1 + added.Count(p => p.Canton == c.Code && p.Tier == 1),
                Tier2 = c.Tier2 + added.Count(p => p.Canton == c.Code && p.Tier == 2),
                LandCells = Math.Max(c.LandCells, other.Cantons.FirstOrDefault(o => o.Code == c.Code)?.LandCells ?? 0),
            };
        }
        var codes = into.Cantons.Select(c => c.Code).ToHashSet();
        into.Cantons.AddRange(other.Cantons.Where(c => codes.Add(c.Code)));
        return PoiFile.Encode(into);
    }

    public static LandingIndex? Landings(LandingIndex? first, LandingIndex? second)
    {
        if (first == null || second == null) return first ?? second;
        var names = first.Landings.Select(l => (l.Name, At(l.E, l.N))).ToHashSet();
        first.Landings.AddRange(second.Landings.Where(l => names.Add((l.Name, At(l.E, l.N)))));
        var jetties = first.Jetties.Select(j => j.Id).ToHashSet();
        first.Jetties.AddRange(second.Jetties.Where(j => jetties.Add(j.Id)));
        return first;
    }

    public static AirportIndex? Airports(AirportIndex? first, AirportIndex? second)
    {
        if (first == null || second == null) return first ?? second;
        var have = first.Airports.Select(Key).ToHashSet();
        first.Airports.AddRange(second.Airports.Where(a => have.Add(Key(a))));
        return first;

        static string Key(Airport a) => a.Code.Length > 0 ? a.Code : a.Name;
    }

    public static RopewayInfoIndex? Ropeways(RopewayInfoIndex? first, RopewayInfoIndex? second)
    {
        if (first == null || second == null) return first ?? second;
        var have = first.Ropeways.Select(r => (At(r.E0, r.N0), At(r.E1, r.N1))).ToHashSet();
        first.Ropeways.AddRange(second.Ropeways.Where(r => have.Add((At(r.E0, r.N0), At(r.E1, r.N1)))));
        return first;
    }

    /// <summary>A place to 50 m: the two builds put the same thing within centimetres of each other.</summary>
    private static (long, long) At(double e, double n) => ((long)Math.Round(e / 50), (long)Math.Round(n / 50));
}
