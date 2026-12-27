using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2837: a leaf's stand-in reads its town blocks and its blocks of houses as the LV95 tile does, by its addresses from its
/// own section or from the files beneath. Two solids on a Carouge tile the register files as annexes: one in the town, read
/// for its place, and one in the suburb with other houses' doors on its street wall, read for its doors (#2672).
/// </summary>
public class TownBlocksOnLeafTests
{
    private static readonly TileId Carouge = new(2499, 1115);
    private const float Ground = 376f;

    // the town's cells west of x = 500, the suburb's east of it
    private static SettlementClass[] Classes() => Enumerable.Range(0, LeafSettlement.Cells)
        .Select(i => i % SettlementMap.Side < SettlementMap.Side / 2 ? SettlementClass.CityCentre : SettlementClass.Suburb).ToArray();

    private static Building Solid(BuildingKind kind, uint egid, float x0, float z0, float x1, float z1, float height) => new()
    {
        Kind = kind, Egid = egid, YearBuilt = 1890, Floors = 4, MinY = Ground, MaxY = Ground + height,
        Triangles =
        [
            x0, Ground + height, z0, x1, Ground + height, z0, x0, Ground + height, z1,
            x1, Ground + height, z0, x1, Ground + height, z1, x0, Ground + height, z1,
        ],
    };

    private static BuildingTile Flat() => new()
    {
        Id = Carouge, Profile = RulesProfileId.Switzerland, Settlement = Classes(),
        Buildings =
        [
            Solid(BuildingKind.Annex, 280000001, 440, 500, 480, 520, 18f),   // the town block, no door on it
            Solid(BuildingKind.Annex, 280000002, 540, 500, 600, 520, 12f),   // the block of houses
            Solid(BuildingKind.Industrial, 280000003, 540, 560, 600, 590, 12f),   // a works with one other door: stays
        ],
    };

    private static AddressTile Doors() => new()
    {
        Id = Carouge, Streets = ["Rue Ancienne"],
        Entrances =
        [
            new(901, 0, "2", 550f, 500.6f), new(902, 0, "4", 570f, 499.4f), new(903, 0, "6", 590f, 500.6f),
            new(904, 0, "8", 570f, 561f),
        ],
    };

    private static (double X, double Y, double Z) InAnchor(CubeKey leaf, float x, float y, float z)
    {
        var (e, n) = Carouge.Global(x, z);
        return leaf.Anchor.ToLocal(SwissGeodesy.ToEcef(e, n, y));
    }

    /// <summary>The tile's solids and classes on their leaf's stand-in, as the leaf build and the game carry them.</summary>
    private static BuildingTile OnLeaf(BuildingTile flat, CubeKey leaf)
    {
        var list = flat.Buildings.Select(b =>
        {
            var t = new float[b.Triangles.Length];
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                var (x, y, z) = InAnchor(leaf, b.Triangles[k], b.Triangles[k + 1], b.Triangles[k + 2]);
                (t[k], t[k + 1], t[k + 2]) = ((float)x, (float)y, (float)z);
            }
            return new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = t };
        }).ToList();
        var map = SettlementMap.FromCells(flat.Id, flat.Settlement!);
        return LeafStandIn.Buildings(new BuildingTile
        {
            Buildings = list, Profile = RulesProfileId.Switzerland,
            Settlement = LeafSettlement.Sample(leaf, id => id == flat.Id ? map : null),
        }, LeafStandIn.Id(leaf));
    }

    [Fact]
    public void A_leaf_reads_the_same_blocks_as_its_tile_by_either_address_path()
    {
        TownBlocks.Off = false;
        var (ce, cn) = Carouge.Global(520, 530);
        var leaf = SourceOnLeaf.LeafOf(Lv95Source.Instance, ce, cn);
        var on = new SourceOnLeaf(LeafFrames.Swiss, leaf, Lv95Source.Instance);
        var fromFiles = AddressesOnLeaf.Of(on, [Doors()])!;
        // the leaf's own section: the same entrances in the anchor frame, written and read back
        var section = LeafAddresses.Decode(LeafAddresses.Encode(new AddressTile
        {
            Streets = fromFiles.Streets,
            Entrances = fromFiles.Entrances.Select(e => e with { X = e.X - (float)LeafStandIn.Offset, Z = e.Z - (float)LeafStandIn.Offset }).ToArray(),
        }));
        var fromSection = AddressesOnLeaf.OfSection(leaf, section);

        var flat = Flat();
        var flatOwners = TownBlockRule.DoorOwners(flat, Doors().Entrances);
        Assert.Equal(2, TownBlocks.Apply(flat, Doors()));
        Assert.Equal([BuildingKind.Other, BuildingKind.Other, BuildingKind.Industrial], flat.Buildings.Select(b => b.Kind));

        foreach (var addresses in new[] { fromFiles, fromSection })
        {
            var earth = OnLeaf(Flat(), leaf);
            Assert.Equal(flatOwners, TownBlockRule.DoorOwners(earth, addresses.Entrances));   // each door on the same solid
            Assert.Equal(2, TownBlocks.Apply(earth, addresses));
            Assert.Equal(flat.Buildings.Select(b => (b.Kind, b.Egid, b.YearBuilt, Settlement.StoreysOf(b))),
                earth.Buildings.Select(b => (b.Kind, b.Egid, b.YearBuilt, Settlement.StoreysOf(b))));
        }

        // without addresses, the leaf before #2837: the town block for its place, the block of houses not
        var bare = OnLeaf(Flat(), leaf);
        Assert.Equal(1, TownBlocks.Apply(bare));
        Assert.Equal([BuildingKind.Other, BuildingKind.Annex, BuildingKind.Industrial], bare.Buildings.Select(b => b.Kind));
    }

    [Fact]
    public void A_block_the_leaf_build_read_is_not_read_a_second_time()
    {
        // a rebuilt leaf: its block of houses written as a building by `--cube-buildings`, and its own address section
        TownBlocks.Off = false;
        var (ce, cn) = Carouge.Global(520, 530);
        var leaf = SourceOnLeaf.LeafOf(Lv95Source.Instance, ce, cn);
        var doors = AddressesOnLeaf.Of(new SourceOnLeaf(LeafFrames.Swiss, leaf, Lv95Source.Instance), [Doors()])!;
        var built = OnLeaf(Flat(), leaf);
        Assert.Equal(1, TownBlockRule.ApplyOnLeaf(built.Buildings, doors.Entrances));
        var block = built.Buildings[1];
        Assert.Equal(BuildingKind.Other, block.Kind);
        var owners = TownBlockRule.DoorOwners(built, doors.Entrances);

        Assert.Equal(1, TownBlocks.Apply(built, doors));   // the town block, which the leaf build leaves to the game
        Assert.Same(block, built.Buildings[1]);            // the very record: kind, year, floors, height and walls
        Assert.Equal(owners, TownBlockRule.DoorOwners(built, doors.Entrances));

        // the same whether the leaf build read it or the game does, and with or without the addresses
        var game = OnLeaf(Flat(), leaf);
        TownBlocks.Apply(game, doors);
        var bare = OnLeaf(Flat(), leaf);
        TownBlockRule.ApplyOnLeaf(bare.Buildings, doors.Entrances);
        TownBlocks.Apply(bare);
        foreach (var other in new[] { game, bare })
            Assert.Equal(built.Buildings.Select(b => (b.Kind, Settlement.StoreysOf(b))), other.Buildings.Select(b => (b.Kind, Settlement.StoreysOf(b))));
        Assert.Equal(0, TownBlocks.Apply(built, doors));
    }
}
