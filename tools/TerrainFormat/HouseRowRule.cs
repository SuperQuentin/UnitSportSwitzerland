namespace UnitSport.Terrain.Format;

/// <summary>
/// Rows of houses drawn as one solid (#2711, S40; <c>docs/notes/terrain/house-rows.md</c>): swissBUILDINGS3D often draws the
/// houses of an old street as one solid, Coppet's Grand-Rue twelve of them, so the game dressed 100 m of twelve houses in one
/// colour and one window rhythm. The register still holds each house, with its own door. This rule reads which solids are
/// such rows and which houses stand in them; the mesh builder then gives each house its own stretch of the street wall
/// (colour, shutters, window rhythm), cut halfway between neighbouring doors on a gap between windows (<see cref="Stretches"/>).
/// The solid, its roof and its collision stay as they are. Godot-free, read the same on every peer from the same doors.
/// <para>
/// Not every solid holding other buildings' doors is a row of houses. Over the 626 Vaud and Geneva tiles, 3,521 solids hold
/// the plain-numbered doors of 3 or more other buildings: 659 old rows and 946 rows of houses of different years are split;
/// 1,764 blocks of flats of one design (one register building per stairwell, built within a few years, or an estate built
/// in phases) and 133 complexes (works, campuses) are not. The doors' building years and classes (address files from
/// version 2, #2724) tell them apart; without them only a solid whose own record is old is split (<see cref="Verdict.OldRecord"/>).
/// </para>
/// </summary>
public static class HouseRowRule
{
    /// <summary>What a solid holding other buildings' doors is.</summary>
    public enum Verdict : byte
    {
        /// <summary>Fewer than <see cref="RowHouses"/> other buildings' doors: one building.</summary>
        Whole,
        /// <summary>Most of its doors are not houses, shops or offices (a works, a campus): one building.</summary>
        Complex,
        /// <summary>Fewer than two of its houses' years are known: left whole.</summary>
        NoYears,
        /// <summary>Its houses were built within a few years: one design (a block of flats with a register building per stairwell).</summary>
        OneDesign,
        /// <summary>Its houses' middle year is before <see cref="OldBefore"/>: an old row, split.</summary>
        OldRow,
        /// <summary>Its houses were built at different times: split.</summary>
        MixedYears,
        /// <summary>No door's class is known (an address file before #2724), and its own record is old: split.</summary>
        OldRecord,
    }

    /// <summary>Other buildings whose doors a row holds at least: two doors can be a pair of semi-detached houses.</summary>
    public const int RowHouses = 3;

    /// <summary>A row whose houses' middle year is before this is old (the measured old rows: Coppet, Carouge, the old towns).</summary>
    public const int OldBefore = 1920;

    /// <summary>The share of a solid's other buildings that must be street buildings (dwellings, shops, offices, hotels).</summary>
    public const float StreetShare = 0.6f;

    /// <summary>The widest spread of years one design has, and that of an estate built in phases (one class, from 1960).</summary>
    public const int OneDesignYears = 5, PhasedYears = 12, PhasedFrom = 1960;

    /// <summary>Whether the verdict splits the street wall.</summary>
    public static bool Splits(Verdict v) => v is Verdict.OldRow or Verdict.MixedYears or Verdict.OldRecord;

    /// <summary>One house of a row: its register building, its year and class, and its doors (tile frame, x east, z south).</summary>
    public sealed record House(uint Egid, ushort Year, ushort Class, (float X, float Z)[] Doors);

    /// <summary>
    /// The verdict of solid <paramref name="b"/> from the doors on it (<see cref="TownBlockRule.DoorOwners"/>): its other
    /// buildings, by their years and classes. <paramref name="doors"/> are the entrances owned by this solid.
    /// </summary>
    public static Verdict Read(Building b, IReadOnlyList<Entrance> doors)
    {
        // one entry per other building: its year and class (the same on all its doors)
        var others = new Dictionary<uint, (ushort Year, ushort Class)>();
        foreach (var e in doors)
            if (e.Egid != 0 && e.Egid != b.Egid && !TownBlockRule.Secondary(e.Number)) others.TryAdd(e.Egid, (e.Year, e.Class));
        if (others.Count < RowHouses) return Verdict.Whole;

        bool anyClass = false;
        foreach (var o in others.Values) anyClass |= o.Class != EntranceClass.Unknown;
        if (!anyClass) return b.YearBuilt is > 0 and < OldBefore && !NeverRow(b.Kind) ? Verdict.OldRecord : Verdict.Whole;

        var street = new List<(ushort Year, ushort Class)>();
        foreach (var o in others.Values)
            if (o.Class == EntranceClass.Unknown || EntranceClass.StreetBuilding(o.Class)) street.Add(o);
        if (street.Count < RowHouses || street.Count < StreetShare * others.Count) return Verdict.Complex;

        // the smallest spread the years can have (a period is its whole range), and the middle of the middles
        int latestStart = int.MinValue, earliestEnd = int.MaxValue, known = 0;
        var middles = new List<int>();
        var classes = new HashSet<ushort>();
        foreach (var (year, cls) in street)
        {
            classes.Add(cls);
            if (!EntranceYear.Known(year)) continue;
            var (from, to) = EntranceYear.Range(year);
            latestStart = Math.Max(latestStart, from);
            earliestEnd = Math.Min(earliestEnd, to);
            middles.Add((from + to) / 2);
            known++;
        }
        if (known < 2) return Verdict.NoYears;
        middles.Sort();
        int median = middles[middles.Count / 2];
        int spread = Math.Max(0, latestStart - earliestEnd);
        if (median < OldBefore) return Verdict.OldRow;
        if (spread <= OneDesignYears) return Verdict.OneDesign;
        // a slab most of whose many stairwells were built within a few years, the rest the register's strays: Le Lignon's 64
        // (1963-1971) read 1961-1970 and 1971-1980 for 51, before 1919 for 8, 1946-1960 for 3, 1996-2000 for 2. Not in a
        // shorter row: there the odd house is a real one (1896 beside a 1966 block), its own stretch (JoinDesigns)
        if (known >= CoreHouses && CoreCount(street) >= CoreShare * known) return Verdict.OneDesign;
        if (median >= PhasedFrom && classes.Count == 1 && spread <= PhasedYears) return Verdict.OneDesign;
        return Verdict.MixedYears;
    }

    /// <summary>Kinds whose own old record never makes a row on its own (a works, a school, a shop hall): 13 of the fallback's 292.</summary>
    /// <summary>
    /// The share of a solid's dated houses that, inside one <see cref="PhasedYears"/> window and each dated to
    /// <see cref="DesignPeriodYears"/> or better, make it one design, once it has <see cref="CoreHouses"/> dated houses.
    /// </summary>
    public const float CoreShare = 0.75f;

    /// <summary>The dated houses a solid needs before its odd years are taken for the register's strays (<see cref="CoreShare"/>).</summary>
    public const int CoreHouses = 12;

    // the most houses dated to DesignPeriodYears or better whose years lie in one window of PhasedYears, the windows starting
    // at each such house's first year; a wide period ("before 1919", "1919-1945") meets any window and counts for none
    private static int CoreCount(List<(ushort Year, ushort Class)> houses)
    {
        int best = 0;
        foreach (var (y, _) in houses)
        {
            if (!Narrow(y)) continue;
            int from = EntranceYear.Range(y).From, to = from + PhasedYears, n = 0;
            foreach (var (z, _) in houses)
                if (Narrow(z) && EntranceYear.Range(z) is var (z0, z1) && z0 <= to && z1 >= from) n++;
            best = Math.Max(best, n);
        }
        return best;
    }

    private static bool Narrow(ushort year) =>
        EntranceYear.Known(year) && EntranceYear.Range(year) is var (a, b) && b - a <= DesignPeriodYears;

    private static bool NeverRow(BuildingKind kind) =>
        kind is BuildingKind.Industrial or BuildingKind.Civic or BuildingKind.Commercial or BuildingKind.Sacral;

    /// <summary>
    /// The rows of a tile: for each of its solids, the houses in it when <see cref="Read"/> splits it, else null.
    /// <paramref name="entrances"/>: the tile's register entrances in its frame (null: none known, no row). A house is a
    /// street building's register record (or one whose class is unknown) with a door on the solid, the solid's own record
    /// included when it is one; sorted by EGID so every peer cuts the same stretches. <paramref name="estates"/>: leave a
    /// housing estate's block whole (<see cref="EstateRule"/>; false only with the estates off, <c>--no-estates</c>).
    /// </summary>
    public static House[]?[] Rows(BuildingTile tile, IReadOnlyList<Entrance>? entrances, bool estates = true)
    {
        var rows = new House[]?[tile.Buildings.Count];
        if (entrances is not { Count: > 0 }) return rows;
        var owners = TownBlockRule.DoorOwners(tile, entrances);
        var doors = new List<Entrance>?[tile.Buildings.Count];
        for (int k = 0; k < entrances.Count; k++)
            if (owners[k] >= 0) (doors[owners[k]] ??= new()).Add(entrances[k]);
        for (int i = 0; i < rows.Length; i++)
        {
            if (doors[i] is not { Count: >= RowHouses } own || !Splits(Read(tile.Buildings[i], own))) continue;
            // a housing estate's block (#2675) is one design whatever its stairwells' years: estates and rows never dress
            // one wall. Marked at load (Building.Estate) or, before that, read here from the same doors
            if (estates && (tile.Buildings[i].Estate != EstateRule.Form.None || EstateRule.Of(tile.Buildings[i], own) != EstateRule.Form.None)) continue;
            var houses = new SortedDictionary<uint, House>();
            foreach (var e in own)
            {
                if (TownBlockRule.Secondary(e.Number) || !TownBlockRule.StreetDoor(e)) continue;
                houses[e.Egid] = houses.TryGetValue(e.Egid, out var h)
                    ? h with { Doors = [.. h.Doors, (e.X, e.Z)] }
                    : new House(e.Egid, e.Year, e.Class, [(e.X, e.Z)]);
            }
            if (houses.Count >= RowHouses) rows[i] = [.. houses.Values];
        }
        return rows;
    }

    /// <summary>How far off a wall run a door still is on it, m: the register's point lies within a metre or so of the facade.</summary>
    public const float DoorReachM = 3f;

    /// <summary>
    /// Where a door lies along a wall run from (<paramref name="ax"/>, <paramref name="az"/>) to (<paramref name="bx"/>,
    /// <paramref name="bz"/>): its distance from the start, m, or null when it is more than <see cref="DoorReachM"/> off the
    /// run or past its ends.
    /// </summary>
    public static float? Along(float ax, float az, float bx, float bz, float x, float z)
    {
        float dx = bx - ax, dz = bz - az, len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 1e-3f) return null;
        float u = ((x - ax) * dx + (z - az) * dz) / len;
        float off = MathF.Abs((x - ax) * dz - (z - az) * dx) / len;
        return off <= DoorReachM && u >= -DoorReachM && u <= len + DoorReachM ? Math.Clamp(u, 0f, len) : null;
    }

    /// <summary>The widest period a house's year may be for <see cref="SameDesign"/>: the register's ten-year periods, not 1919-1945.</summary>
    public const int DesignPeriodYears = 10;

    /// <summary>
    /// Whether two neighbouring houses of a row are one design and share a stretch (<see cref="JoinDesigns"/>): the same known
    /// class, both from <see cref="OldBefore"/> on, each year a year or a period of at most <see cref="DesignPeriodYears"/>, and
    /// built within <see cref="OneDesignYears"/> of each other. A 1960s block of five stairwells in a row of other years is one
    /// facade, not five (two of the ten random mixed rows of the full v2 set, #2711). Old houses never join: their rows split.
    /// </summary>
    public static bool SameDesign(House a, House b)
    {
        if (a.Class == EntranceClass.Unknown || a.Class != b.Class || !EntranceYear.Known(a.Year) || !EntranceYear.Known(b.Year)) return false;
        var (a0, a1) = EntranceYear.Range(a.Year);
        var (b0, b1) = EntranceYear.Range(b.Year);
        if (a0 < OldBefore || b0 < OldBefore || a1 - a0 > DesignPeriodYears || b1 - b0 > DesignPeriodYears) return false;
        return Math.Max(0, Math.Max(a0, b0) - Math.Min(a1, b1)) <= OneDesignYears;
    }

    /// <summary>
    /// <paramref name="stretches"/> with each run of neighbouring houses of one design (<see cref="SameDesign"/>, compared with
    /// the run's first house) joined into one stretch, in the first house's look.
    /// </summary>
    public static List<Stretch> JoinDesigns(List<Stretch> stretches, IReadOnlyList<House> houses)
    {
        var joined = new List<Stretch>(stretches.Count);
        foreach (var s in stretches)
        {
            if (joined.Count > 0 && joined[^1] is var last && last.House >= 0 && s.House >= 0
                && SameDesign(houses[last.House], houses[s.House]))
                joined[^1] = last with { U1 = s.U1 };
            else joined.Add(s);
        }
        return joined;
    }

    /// <summary>How far a cut between two houses keeps from either one's doors, m: half a door and its frame, and a hand.</summary>
    public const float DoorClear = 0.7f;

    /// <summary>One house's stretch of a wall run: from <see cref="U0"/> to <see cref="U1"/> m along it, and the house (an index in its row).</summary>
    public readonly record struct Stretch(float U0, float U1, int House);

    /// <summary>
    /// A wall run of <paramref name="length"/> m cut into its houses' stretches: <paramref name="doors"/> are each door's place
    /// along the run and its house; a house with several doors on the run stands at their middle. The cut between two
    /// neighbouring houses lies halfway between them, moved to the nearest gap between windows (a multiple of
    /// <paramref name="column"/>, the run's window column) that keeps <see cref="DoorClear"/> from both houses' doors, else
    /// left halfway; no cut keeps a door its own house's (a door through a joint, or in its neighbour's colours). A house left
    /// with no column of its own, or no room between its doors and its neighbour's, joins its neighbour.
    /// Stretches cover the run from 0 to its length in order; a run with no door is one stretch of house -1.
    /// </summary>
    public static List<Stretch> Stretches(float length, IReadOnlyList<(float U, int House)> doors, float column)
    {
        var result = new List<Stretch>();
        // each house once, at the middle of its doors on this run, with its first and last door
        var at = new SortedDictionary<int, (float Sum, int N, float Lo, float Hi)>();
        foreach (var (u, house) in doors)
            at[house] = at.TryGetValue(house, out var a) ? (a.Sum + u, a.N + 1, Math.Min(a.Lo, u), Math.Max(a.Hi, u)) : (u, 1, u, u);
        var houses = new List<(float U, int House, float Lo, float Hi)>();
        foreach (var (house, (sum, n, lo, hi)) in at) houses.Add((sum / n, house, lo, hi));
        houses.Sort((p, q) => p.U != q.U ? p.U.CompareTo(q.U) : p.House.CompareTo(q.House));
        if (houses.Count == 0) { result.Add(new Stretch(0f, length, -1)); return result; }
        if (column <= 0f) column = length;

        // the first door of each house and all after it: a cut keeps clear of every later house's doors too
        var firstAfter = new float[houses.Count + 1];
        firstAfter[houses.Count] = float.MaxValue;
        for (int k = houses.Count - 1; k >= 0; k--) firstAfter[k] = Math.Min(firstAfter[k + 1], houses[k].Lo);
        float start = 0f, reach = houses[0].Hi;   // the last door of the stretch so far
        int owner = houses[0].House;
        for (int k = 1; k < houses.Count; k++)
        {
            float lo = reach + DoorClear, hi = firstAfter[k] - DoorClear, mid = (houses[k - 1].U + houses[k].U) / 2f;
            if (lo > hi)
            {
                reach = Math.Max(reach, houses[k].Hi);   // no room between their doors: one stretch
                continue;
            }
            float cut = Math.Clamp(mid, lo, hi), snapped = MathF.Round(cut / column) * column;
            if (snapped < lo) snapped += column;
            else if (snapped > hi) snapped -= column;
            if (snapped >= lo && snapped <= hi) cut = snapped;
            // a cut must leave a column on each side; otherwise the next house joins this one's stretch
            if (cut - start < column - 1e-3f || length - cut < column - 1e-3f)
            {
                reach = Math.Max(reach, houses[k].Hi);
                continue;
            }
            result.Add(new Stretch(start, cut, owner));
            start = cut;
            reach = houses[k].Hi;
            owner = houses[k].House;
        }
        result.Add(new Stretch(start, length, owner));
        return result;
    }
}
