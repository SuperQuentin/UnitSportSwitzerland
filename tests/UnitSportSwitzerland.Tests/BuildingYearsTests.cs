using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2775: the rebuild's years step (<see cref="BuildingYears"/>, <c>--building-years</c>) changes a tile in its ages alone:
/// the Swiss buildings take the register's exact year (GBAUJ) and its raw period (GBAUP) beside it, never a year made of a
/// period, and the French ones, those without an EGID or one the register no longer holds, and everything else of every
/// building stay byte for byte. The village looks read a period through <see cref="BuildingAges"/>.
/// </summary>
public class BuildingYearsTests
{
    private static Building B(BuildingKind kind, uint egid, ushort year, float lift, params float[] tri) => new()
    {
        Kind = kind, Egid = egid, YearBuilt = year, Floors = 3, MinY = 400f, MaxY = 412.5f, Triangles = tri, FloorLift = lift,
    };

    private static BuildingTile Tile() => new()
    {
        Id = new TileId(2499, 1115),
        Buildings =
        [
            B(BuildingKind.House, 1001, 0, 0f, 1, 400, 2, 3, 400, 4, 5, 412.5f, 6),      // a period only: no year, its period kept
            B(BuildingKind.Apartment, 1002, 1872, 0f, 7, 400, 8, 9, 400, 1, 2, 410, 3),   // exact year: unchanged
            B(BuildingKind.House, 0, 1, 0f, 3, 401, 4, 5, 401, 6, 7, 409, 8),             // French (no EGID, the marker)
            B(BuildingKind.Annex, 1004, 0, 0.5f, 9, 400, 1, 2, 400, 3, 4, 405, 5),        // not in the register: kept
            B(BuildingKind.Garage, 1005, 1990, 0f, 5, 400, 6, 7, 400, 8, 9, 403, 1),      // the register's exact year now 1968
        ],
    };

    private static readonly Dictionary<uint, RegisterAge> Register = new()
    {
        [1001] = RegisterAge.Of(null, 8011),
        [1002] = RegisterAge.Of(1872, 8011),
        [1005] = RegisterAge.Of(1968, 8014),
    };

    private static RegisterAge? Age(uint egid) => Register.TryGetValue(egid, out var a) ? a : null;

    private static byte[] Bytes(BuildingTile t)
    {
        using var m = new MemoryStream();
        BuildingCodec.Encode(t, m);
        return m.ToArray();
    }

    private static BuildingTile Read(byte[] bytes)
    {
        using var m = new MemoryStream(bytes);
        return BuildingCodec.Decode(m);
    }

    [Fact]
    public void A_tile_changes_in_its_years_and_periods_alone()
    {
        var before = Read(Bytes(Tile()));
        var tile = Read(Bytes(Tile()));
        var (years, periods) = BuildingYears.Apply(tile, Age);
        Assert.Equal((1, 3), (years, periods));
        // a period never becomes a year
        Assert.Equal(new ushort[] { 0, 1872, 1, 0, 1968 }, tile.Buildings.Select(b => b.YearBuilt));

        var after = Read(Bytes(tile));
        Assert.True(after.RegisterYears);
        Assert.Equal(new Dictionary<uint, ushort> { [1001] = 8011, [1002] = 8011, [1005] = 8014 }, after.Periods);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.Buildings.Count, after.Buildings.Count);
        for (int i = 0; i < before.Buildings.Count; i++)
        {
            var (x, y) = (before.Buildings[i], after.Buildings[i]);
            Assert.Equal((x.Kind, x.Egid, x.Floors, x.MinY, x.MaxY), (y.Kind, y.Egid, y.Floors, y.MinY, y.MaxY));
            Assert.Equal(x.Triangles, y.Triangles);
        }

        // a second run changes nothing more
        Assert.Equal((0, 0), BuildingYears.Apply(Read(Bytes(after)), Age));
    }

    /// <summary>
    /// A file from before #2775 (flags word 0, as every one was written) reads with no periods; a new one carries both
    /// flags and the periods after the records, in the flat file and in a leaf's section alike, and an older reader, which
    /// skips the word and stops at the last record, reads the same buildings.
    /// </summary>
    [Fact]
    public void Old_files_read_as_before_and_new_ones_carry_the_periods()
    {
        var old = Tile();
        var oldBytes = Bytes(old);
        Assert.Equal(0u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(oldBytes.AsSpan(20)));
        var oldRead = Read(oldBytes);
        Assert.False(oldRead.RegisterYears);
        Assert.Null(oldRead.Periods);

        var marked = Tile();
        BuildingYears.Apply(marked, Age);
        var newBytes = Bytes(marked);
        Assert.Equal(BuildingFormat.RegisterYearsFlag | BuildingFormat.PeriodsFlag,
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(newBytes.AsSpan(20)));
        Assert.Equal(oldBytes.Length + 4 + 3 * 6, newBytes.Length);

        // what an older reader sees: the word skipped, the records, the block after them never read
        var oldView = Bytes(new BuildingTile { Id = marked.Id, Buildings = marked.Buildings });
        var prefix = newBytes[..oldView.Length];
        prefix[20] = 0;
        Assert.Equal(oldView, prefix);

        var leaf = LeafBuildings.Decode(LeafBuildings.Encode(marked));
        Assert.True(leaf.RegisterYears);
        Assert.Equal(marked.Periods, leaf.Periods);
        Assert.Null(LeafBuildings.Decode(LeafBuildings.Encode(old)).Periods);
    }

    /// <summary>
    /// #3305: the dwellings are a block by solid after the periods, with or without them. A file without the flag knows none, an
    /// older reader sees the same bytes up to the block, and the years' refresh and a tile's copy keep them.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public void The_dwellings_follow_the_records_by_solid(bool periods)
    {
        var plain = Tile();
        if (periods) BuildingYears.Apply(plain, Age);
        Assert.False(Read(Bytes(plain)).RegisterDwellings);

        ushort Of(int i) => (ushort)(i == 0 ? 70 : i == 1 ? 0 : 300 + i);
        var tile = plain.With([.. plain.Buildings.Select((b, i) => new Building
        {
            Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, Dwellings = Of(i),
        })]);
        tile.RegisterDwellings = true;
        var (was, now) = (Bytes(plain), Bytes(tile));
        Assert.Equal(was.Length + 2 * tile.Buildings.Count, now.Length);
        Assert.Equal(was[20] | BuildingFormat.DwellingsFlag, now[20]);
        var prefix = now[..was.Length];
        prefix[20] = was[20];
        Assert.Equal(was, prefix);

        foreach (var back in (BuildingTile[])[Read(now), LeafBuildings.Decode(LeafBuildings.Encode(tile))])
        {
            Assert.True(back.RegisterDwellings);
            Assert.Equal(plain.Periods, back.Periods);
            Assert.Equal(tile.Buildings.Select((_, i) => Of(i)), back.Buildings.Select(b => b.Dwellings));
            Assert.Equal(tile.Buildings.Select(b => b.Egid), back.Buildings.Select(b => b.Egid));
        }

        var refreshed = Read(now);
        BuildingYears.Apply(refreshed, Age);
        Assert.True(refreshed.RegisterDwellings);
        Assert.Equal(tile.Buildings.Select(b => b.Dwellings), refreshed.Buildings.Select(b => b.Dwellings));
    }

    private static Building Box(uint egid, ushort year, byte floors, float h, float w, float d)
    {
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange(new[] { a.X, a.Y, a.Z, c.X, c.Y, c.Z, b.X, b.Y, b.Z });
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 f) { Tri(a, b, c); Tri(a, c, f); }
        float y0 = 500f, eave = 500f + 0.6f * h, top = 500f + h;
        Quad(new(0, y0, d), new(w, y0, d), new(w, eave, d), new(0, eave, d));
        Quad(new(w, y0, 0), new(0, y0, 0), new(0, eave, 0), new(w, eave, 0));
        Quad(new(0, y0, 0), new(0, y0, d), new(0, eave, d), new(0, eave, 0));
        Quad(new(w, y0, d), new(w, y0, 0), new(w, eave, 0), new(w, eave, d));
        Quad(new(0, eave, d), new(w, eave, d), new(w, top, d / 2), new(0, top, d / 2));
        Quad(new(w, eave, 0), new(0, eave, 0), new(0, top, d / 2), new(w, top, d / 2));
        return new Building { Kind = BuildingKind.House, Egid = egid, YearBuilt = year, Floors = floors, MinY = y0, MaxY = top, Triangles = t.ToArray() };
    }

    /// <summary>A house of the register: its EGID, exact year, period (0: none), shape and place on the tile (m).</summary>
    private readonly record struct House(uint Egid, ushort Year, ushort Period, bool Farm, float X, float Z, byte Floors = 2);

    /// <summary>The houses on Gy's tile, with their periods or, as in a file from before #2775, without.</summary>
    private static BuildingTile Village(bool periods, params House[] houses)
    {
        var list = new List<Building>();
        foreach (var h in houses)
        {
            var b = h.Farm ? Box(h.Egid, h.Year, h.Floors, 13f, 28f, 15f) : Box(h.Egid, h.Year, h.Floors, 9f, 11f, 9f);
            for (int k = 0; k + 2 < b.Triangles.Length; k += 3) { b.Triangles[k] += h.X; b.Triangles[k + 2] += h.Z; }
            list.Add(b);
        }
        return new BuildingTile
        {
            Id = new TileId(2508, 1122), Buildings = list, RegisterYears = periods,
            Periods = periods ? houses.Where(h => h.Period != 0).ToDictionary(h => h.Egid, h => h.Period) : null,
        };
    }

    private static RegionalLook[] Looks(BuildingTile tile, string canton = "GE", SettlementClass place = SettlementClass.Village) => tile.Buildings.Select((b, i) =>
        RegionalLooks.Pick(canton, 450f, place, b, true, 2u, out _, false, tile, i)).ToArray();

    /// <summary>
    /// Gy's (GE) 18 houses of the street-level shot, once taken for its old core: swisstopo's maps of 1938 and 1965 show open
    /// field where they all stand (Zeitreise Siegfried and national maps), those of 1975 and 1985 and the aerial photo of 1980
    /// the ones filed 1961-80, the maps of 1992 and 1999 the rest: an estate of the 1970s to 1990s, as their periods say. So
    /// they wear no old look; without periods in the file they keep the one they had.
    /// </summary>
    [Fact]
    public void Gy_s_estate_turns_plain_once_the_file_has_its_periods()
    {
        var register = new List<(uint Egid, ushort Period)>();
        foreach (uint e in new uint[] { 1018120, 1018121, 1018122, 1018123, 1018124, 1018126, 1018127, 1018128 }) register.Add((e, 8015));
        register.Add((1018129, 8014));
        foreach (uint e in new uint[] { 2040268, 2040269, 2749302, 2749303, 2749304, 2749305, 2749307, 2749309 }) register.Add((e, 8018));
        register.Add((2749308, 8019));
        Assert.Equal(18, register.Count);
        // farmhouse shapes and small houses by turns, 45 m apart
        var houses = register.Select((r, i) => new House(r.Egid, 0, r.Period, i % 2 == 0, 100 + 45 * (i % 5), 100 + 45 * (i / 5))).ToArray();

        var before = Looks(Village(false, houses));
        Assert.Contains(RegionalLook.VaudFarm, before);
        Assert.Contains(RegionalLook.OldVillage, before);
        Assert.DoesNotContain(RegionalLook.None, before);
        // the periods ride through the file, never as a year
        var after = Read(Bytes(Village(true, houses)));
        Assert.All(after.Buildings, b => Assert.Equal(0, b.YearBuilt));
        Assert.All(Looks(after), l => Assert.Equal(RegionalLook.None, l));
    }

    /// <summary>What a period may and may not say (<see cref="BuildingAges.YearOf"/>).</summary>
    [Fact]
    public void A_period_makes_a_house_newer_only_where_nothing_says_otherwise()
    {
        RegionalLook First(params House[] h) => Looks(Village(true, h))[0];
        var late = new House(1, 0, 8015, false, 300, 300);
        Assert.Equal(RegionalLook.None, First(late));
        // 1919-45 (#3184): a village went on building old until the war; a town did not, and an exact year of then is a year
        Assert.Equal(RegionalLook.OldVillage, First(late with { Period = 8012 }));
        Assert.Equal(RegionalLook.ValaisStone, Looks(Village(true, late with { Period = 8012 }), "VS", SettlementClass.MountainVillage)[0]);
        Assert.NotEqual(RegionalLook.None, Looks(Village(true, late with { Period = 8012 }), "GE", SettlementClass.Hamlet)[0]);
        Assert.NotEqual(RegionalLook.None, Looks(Village(true, late with { Period = 0 }), "GE", SettlementClass.Suburb)[0]);
        Assert.Equal(RegionalLook.None, Looks(Village(true, late with { Period = 8012 }), "GE", SettlementClass.Suburb)[0]);
        Assert.Equal(RegionalLook.None, First(late with { Year = 1932, Period = 8012 }));
        Assert.Equal(RegionalLook.None, First(late with { Period = 8013 }));
        Assert.Equal(RegionalLook.OldVillage, First(late with { Period = 8011 }));
        Assert.Equal(RegionalLook.OldVillage, First(late with { Period = 0 }));
        // an exact year wins over the period, both ways
        Assert.Equal(RegionalLook.OldVillage, First(late with { Year = 1850 }));
        Assert.Equal(RegionalLook.None, First(late with { Year = 1990, Period = 8011 }));
        // a house from before 1919 within 60 m, by its year or its period: an old core (Saillon's, filed by renovation)
        Assert.Equal(RegionalLook.OldVillage, First(late, new(2, 1850, 0, false, 340, 300)));
        Assert.Equal(RegionalLook.OldVillage, First(late, new(2, 0, 8011, false, 340, 300)));
        Assert.Equal(RegionalLook.None, First(late, new(2, 0, 8011, false, 380, 300)));
        // a farmhouse's form: only from 1961 on, among modern neighbours
        var farm = late with { Farm = true };
        var modern = new House(2, 1985, 0, false, 340, 300);
        Assert.Equal(RegionalLook.VaudFarm, First(farm));
        Assert.Equal(RegionalLook.None, First(farm, modern));
        Assert.Equal(RegionalLook.VaudFarm, First(farm with { Period = 8013 }, modern));
        Assert.Equal(RegionalLook.VaudFarm, First(farm, modern, new(3, 1935, 0, false, 300, 345)));
    }

    /// <summary>
    /// A whole core joined in one solid (Saillon's, filed by one shop as 1946-60) keeps its stone; a commune's fill makes
    /// nothing newer; a stand-in and its far twin know the periods their leaf has.
    /// </summary>
    [Fact]
    public void A_joined_core_and_a_filled_commune_stay_old_and_a_leaf_s_stand_in_keeps_the_periods()
    {
        var parts = Enumerable.Range(0, 12).Select(i => new House(7, 0, 8013, false, 12f * i, 0)).ToArray();
        var solids = Village(false, parts).Buildings;
        // each roof its own ridge height, so each has its two planes
        var t = solids.SelectMany((b, i) => b.Triangles.Select((v, k) => k % 3 == 1 ? v + 1.2f * i : v)).ToArray();
        var core = new Building { Kind = BuildingKind.Commercial, Egid = 7, Floors = 3, MinY = 500, MaxY = 517, Triangles = t };
        Assert.True(VillageHouses.RoofPlanes(core) >= VillageHouses.JoinedCorePlanes);
        var tile = new BuildingTile { Id = new TileId(2580, 1113), Buildings = [core], Periods = new() { [7] = 8013 } };
        Assert.Equal(RegionalLook.ValaisStone, Looks(tile, "VS")[0]);
        // a house filed by its renovation keeps its stone within 60 m of the core (Saillon's street), not further off
        RegionalLook Beside(float x)
        {
            var house = Village(false, new House(8, 0, 8017, false, x, 0)).Buildings[0];
            return Looks(new BuildingTile { Id = tile.Id, Buildings = [house, core], Periods = new() { [7] = 8013, [8] = 8017 } }, "VS")[0];
        }
        Assert.NotEqual(RegionalLook.None, Beside(180f));
        Assert.Equal(RegionalLook.None, Beside(260f));

        Assert.True(BuildingAges.IsFill(8023, 2572000, 1102000));    // Bovernier
        Assert.False(BuildingAges.IsFill(8015, 2572000, 1102000));
        Assert.False(BuildingAges.IsFill(8015, 2508630, 1122842));   // Gy

        var leaf = UnitSport.Terrain.Leaves.LeafStandIn.Buildings(tile, tile.Id);
        Assert.Equal(tile.Periods, leaf.Periods);
    }
}
