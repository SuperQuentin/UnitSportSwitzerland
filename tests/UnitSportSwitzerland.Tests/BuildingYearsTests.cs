using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2775: the rebuild's years-only step (<see cref="BuildingYears"/>, <c>--building-years</c>) changes a tile in its years
/// alone: the Swiss buildings take the register's year (the exact year, else its period's last year), and the French ones,
/// those without an EGID or one the register no longer holds, and everything else of every building stay byte for byte.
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
            B(BuildingKind.House, 1001, 0, 0f, 1, 400, 2, 3, 400, 4, 5, 412.5f, 6),      // no exact year, a period: gets 1918
            B(BuildingKind.Apartment, 1002, 1872, 0f, 7, 400, 8, 9, 400, 1, 2, 410, 3),   // exact year: unchanged
            B(BuildingKind.House, 0, 1, 0f, 3, 401, 4, 5, 401, 6, 7, 409, 8),             // French (no EGID, the marker)
            B(BuildingKind.Annex, 1004, 0, 0.5f, 9, 400, 1, 2, 400, 3, 4, 405, 5),        // not in the register: kept
            B(BuildingKind.Garage, 1005, 1990, 0f, 5, 400, 6, 7, 400, 8, 9, 403, 1),      // the register says 8014's end now
        ],
    };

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
    public void A_tile_changes_in_its_years_alone()
    {
        // the register as the step reads it: EGID -> the stored year
        var register = new Dictionary<uint, ushort>
        {
            [1001] = BuildingYears.Stored(null, 8011),
            [1002] = BuildingYears.Stored(1872, 8011),
            [1005] = BuildingYears.Stored(0, 8014),
        };
        Assert.Equal(1918, register[1001]);
        Assert.Equal(1872, register[1002]);
        Assert.Equal(1970, register[1005]);
        Assert.Equal(0, BuildingYears.Stored(null, null));

        var before = Read(Bytes(Tile()));
        var tile = Read(Bytes(Tile()));
        int changed = BuildingYears.Apply(tile, egid => register.TryGetValue(egid, out var y) ? y : null);
        Assert.Equal(2, changed);
        Assert.Equal(new ushort[] { 1918, 1872, 1, 0, 1970 }, tile.Buildings.Select(b => b.YearBuilt));

        // every other field the same, read back from the written bytes
        var after = Read(Bytes(tile));
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.Buildings.Count, after.Buildings.Count);
        for (int i = 0; i < before.Buildings.Count; i++)
        {
            var (x, y) = (before.Buildings[i], after.Buildings[i]);
            Assert.Equal((x.Kind, x.Egid, x.Floors, x.MinY, x.MaxY), (y.Kind, y.Egid, y.Floors, y.MinY, y.MaxY));
            Assert.Equal(x.Triangles, y.Triangles);
        }

        // the bytes differ from the old ones in the years' bytes and the flags word only: the same length, and a tile with
        // its old years put back is the old tile, marked, byte for byte
        Assert.False(before.RegisterYears);
        Assert.True(after.RegisterYears);
        var oldBytes = Bytes(before);
        Assert.Equal(oldBytes.Length, Bytes(tile).Length);
        BuildingYears.Apply(tile, egid => before.Buildings.First(b => b.Egid == egid).YearBuilt);
        before.RegisterYears = true;
        Assert.Equal(Bytes(before), Bytes(tile));

        // a second run changes nothing more
        var again = Read(Bytes(after));
        Assert.Equal(0, BuildingYears.Apply(again, egid => register.TryGetValue(egid, out var y) ? y : null));
    }

    /// <summary>
    /// A file from before #2775 (flags word 0, as every one was written) reads as not carrying the register's years, so the
    /// age gate leaves its houses as they were; a new file is marked, in the flat file and in a leaf's section alike, and
    /// an older reader, which skips the word, reads the same buildings.
    /// </summary>
    [Fact]
    public void Only_a_file_with_the_register_years_says_so()
    {
        var old = Tile();
        var oldBytes = Bytes(old);
        Assert.Equal(0u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(oldBytes.AsSpan(20)));
        Assert.False(Read(oldBytes).RegisterYears);

        var marked = Tile();
        marked.RegisterYears = true;
        var newBytes = Bytes(marked);
        Assert.Equal(BuildingFormat.RegisterYearsFlag, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(newBytes.AsSpan(20)));
        Assert.True(Read(newBytes).RegisterYears);
        // besides the word, the same bytes: an older reader gets the same tile
        newBytes[20] = 0;
        Assert.Equal(oldBytes, newBytes);

        Assert.True(LeafBuildings.Decode(LeafBuildings.Encode(marked)).RegisterYears);
        Assert.False(LeafBuildings.Decode(LeafBuildings.Encode(old)).RegisterYears);
    }
}
