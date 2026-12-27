using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2775: the rebuild's years step (<see cref="BuildingYears"/>, <c>--building-years</c>) changes a tile in its ages alone:
/// the Swiss buildings take the register's exact year (GBAUJ) and its raw period (GBAUP) beside it, never a year made of a
/// period, and the French ones, those without an EGID or one the register no longer holds, and everything else of every
/// building stay byte for byte. The village looks read the exact year only, so they stay as on main.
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

    /// <summary>
    /// Gy's old core (GE), the 18 houses of the street-level shot: the register gives none of them an exact year, only the
    /// commune's blanket periods (1961-70, 1971-80, 1991-95, 1996-2000). After the years step each keeps year 0 and so the
    /// look it has on main, farmhouse and village house alike, low and tall; the periods ride beside it.
    /// </summary>
    [Fact]
    public void Gy_s_core_keeps_the_looks_it_has_on_main()
    {
        var register = new Dictionary<uint, RegisterAge>();
        foreach (uint e in new uint[] { 1018120, 1018121, 1018122, 1018123, 1018124, 1018126, 1018127, 1018128 }) register[e] = RegisterAge.Of(null, 8015);
        register[1018129] = RegisterAge.Of(null, 8014);
        foreach (uint e in new uint[] { 2040268, 2040269, 2749302, 2749303, 2749304, 2749305, 2749307, 2749309 }) register[e] = RegisterAge.Of(null, 8018);
        register[2749308] = RegisterAge.Of(null, 8019);
        Assert.Equal(18, register.Count);

        // each house in two shapes: a long farmhouse and a small village house, of 1 to 3 storeys as the register counts them
        var houses = new List<Building>();
        byte floors = 1;
        foreach (var egid in register.Keys)
        {
            houses.Add(Box(egid, 0, floors, 13f, 28f, 15f));
            houses.Add(Box(egid, 0, floors, 9f, 11f, 9f));
            floors = (byte)(floors % 3 + 1);
        }
        var tile = new BuildingTile { Id = new TileId(2508, 1122), Buildings = houses };
        static RegionalLook Look(Building b)
        {
            var (_, length, width) = VillageHouses.Extent(b);
            return VillageHouses.Of(LowlandRegion.Romand, b, true, length, width);
        }
        var onMain = tile.Buildings.Select(Look).ToList();
        Assert.Contains(RegionalLook.VaudFarm, onMain);
        Assert.Contains(RegionalLook.OldVillage, onMain);

        var after = Read(Bytes(tile));
        Assert.Equal((0, 18), BuildingYears.Apply(after, egid => register.TryGetValue(egid, out var a) ? a : null));
        after = Read(Bytes(after));
        Assert.All(after.Buildings, b => Assert.Equal(0, b.YearBuilt));
        Assert.Equal(onMain, after.Buildings.Select(Look));
        Assert.Equal(8015, after.Periods![1018120]);
    }
}
