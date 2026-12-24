using System.IO.Compression;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using UnitSport.Tests;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2707: a leaf's addresses from the region's LV95 files, in its stand-in tile's frame.</summary>
public class AddressesOnLeafTests
{
    private static SourceOnLeaf On(CubeKey leaf) => new(LeafFrames.Swiss, leaf, Lv95Source.Instance);

    private static AddressTile Tile(TileId id, string[] streets, params (uint Egid, ushort Street, string Number, double E, double N)[] at) => new()
    {
        Id = id, Streets = streets,
        Entrances = at.Select(a =>
        {
            var (x, z) = id.Local(a.E, a.N);
            return new Entrance(a.Egid, a.Street, a.Number, (float)x, (float)z);
        }).ToArray(),
    };

    [Fact]
    public void An_entrance_lands_where_the_leafs_records_put_its_place()
    {
        double e = 2_507_835, n = 1_128_637;   // Hermance
        var on = On(SourceOnLeaf.LeafOf(Lv95Source.Instance, e, n));
        var id = TileId.FromLv95(e, n);
        Assert.Contains(id, AddressesOnLeaf.Tiles(on));
        var leaf = AddressesOnLeaf.Of(on, [Tile(id, ["Rue du Couchant", "Rue Centrale"], (77, 1, "12a", e, n))])!;
        Assert.Equal(LeafStandIn.Id(on.Leaf), leaf.Id);
        var got = Assert.Single(leaf.Entrances);
        Assert.Equal((77u, "12a", "Rue Centrale"), (got.Egid, got.Number, leaf.StreetOf(got)));
        var (x, _, z) = on.Local(e, n, 0);
        Assert.Equal(x + LeafStandIn.Offset, got.X, 2);
        Assert.Equal(z + LeafStandIn.Offset, got.Z, 2);
        Assert.InRange(got.X, 0f, 1000f);
        Assert.InRange(got.Z, 0f, 1000f);
    }

    [Fact]
    public void Streets_of_several_tiles_are_named_once_and_far_entrances_left_out()
    {
        var on = On(SourceOnLeaf.LeafOf(Lv95Source.Instance, 2_500_000, 1_116_000));
        var (minE, minN, maxE, maxN) = on.Box();
        double midE = (minE + maxE) / 2, midN = (minN + maxN) / 2;
        // two files that both know the street under another index; one entrance past the leaf in the margin, one beyond it
        var a = Tile(TileId.FromLv95(midE, midN), ["Rue Ancienne"], (1, 0, "1", midE, midN), (2, 0, "3", maxE + 50, midN));
        var b = Tile(TileId.FromLv95(midE, midN), ["Autre rue", "Rue Ancienne"], (3, 1, "5", midE + 20, midN),
            (4, 0, "9", maxE + AddressesOnLeaf.MarginM + 5, midN));
        var leaf = AddressesOnLeaf.Of(on, [a, b])!;
        Assert.Equal(["Rue Ancienne"], leaf.Streets);
        Assert.Equal([1u, 2u, 3u], leaf.Entrances.Select(x => x.Egid));
    }

    [Fact]
    public void A_leafs_own_section_is_only_shifted_into_the_stand_in_tile()
    {
        var key = SourceOnLeaf.LeafOf(Lv95Source.Instance, 2_500_000, 1_116_000);
        var section = LeafAddresses.Decode(LeafAddresses.Encode(CubeLeafSamples.Addresses()));
        var tile = AddressesOnLeaf.OfSection(key, section);
        Assert.Equal(LeafStandIn.Id(key), tile.Id);
        Assert.Equal(section.Streets, tile.Streets);
        Assert.Equal(section.Entrances.Select(e => e with { X = e.X + 500, Z = e.Z + 500 }), tile.Entrances);
        Assert.Equal(-118.4f, section.Entrances[0].X);   // the leaf's content is shared: never changed in place
    }

    [Fact]
    public void Building_years_and_classes_reach_the_leaf_from_the_files_and_from_the_section()
    {
        double e = 2_507_835, n = 1_128_637;
        var on = On(SourceOnLeaf.LeafOf(Lv95Source.Instance, e, n));
        var file = Tile(TileId.FromLv95(e, n), ["Rue Centrale"], (77, 0, "12a", e, n));
        file.Entrances[0] = file.Entrances[0] with { Year = 1987, Class = 1110 };
        var got = Assert.Single(AddressesOnLeaf.Of(on, [file])!.Entrances);
        Assert.Equal(((ushort)1987, (ushort)1110), (got.Year, got.Class));

        var sample = CubeLeafSamples.Addresses();
        var own = AddressesOnLeaf.OfSection(on.Leaf, LeafAddresses.Decode(LeafAddresses.Encode(sample)));
        Assert.Equal(sample.Entrances.Select(x => (x.Year, x.Class)), own.Entrances.Select(x => (x.Year, x.Class)));
    }

    [Fact]
    public void A_section_in_the_first_address_layout_reads_with_year_and_class_unknown()
    {
        var body = new MemoryStream();
        using (var w = new BinaryWriter(new BrotliStream(body, CompressionLevel.Fastest)))
        {
            w.Write(1); w.Write("Rue Centrale");
            w.Write(2);
            foreach (uint egid in new[] { 5u, 6u }) { w.Write(egid); w.Write((ushort)0); w.Write("12a"); w.Write(1.5f); w.Write(-2.5f); }
        }
        var old = new LeafSection(LeafKind.Addresses, 1, 0, body.ToArray());
        Assert.Equal([new Entrance(5, 0, "12a", 1.5f, -2.5f), new Entrance(6, 0, "12a", 1.5f, -2.5f)], LeafAddresses.Decode(old).Entrances);
    }

    [Fact]
    public void The_margin_reaches_the_houses_that_name_a_street_leaving_the_leaf() =>
        Assert.True(AddressesOnLeaf.MarginM >= Math.Sqrt(StreetSignPlan.ArmReach * StreetSignPlan.ArmReach + StreetSignPlan.ArmSide * StreetSignPlan.ArmSide));

    [Fact]
    public void Every_tile_the_reach_touches_is_read()
    {
        var on = On(SourceOnLeaf.LeafOf(Lv95Source.Instance, 2_500_000, 1_116_000));
        var (minE, minN, maxE, maxN) = on.Box();
        const double m = AddressesOnLeaf.MarginM;
        var tiles = AddressesOnLeaf.Tiles(on);
        Assert.Equal(tiles.Count, tiles.Distinct().Count());
        for (double e = minE - m; e <= maxE + m; e += 50)
            for (double n = minN - m; n <= maxN + m; n += 50) Assert.Contains(TileId.FromLv95(e, n), tiles);
    }

    [Fact]
    public void A_leaf_abroad_asks_for_no_file_and_has_no_addresses()
    {
        var london = On(LeafFrames.LeafAt(42.98, -81.25));
        Assert.Empty(AddressesOnLeaf.Tiles(london));
        Assert.Null(AddressesOnLeaf.Of(london, []));
    }
}
