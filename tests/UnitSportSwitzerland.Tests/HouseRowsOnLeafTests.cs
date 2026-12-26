using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2711 on the Earth world (#2708): a leaf's stand-in tile reads its rows of houses as the LV95 tile does. Coppet's
/// Grand-Rue row is carried onto its leaf as the leaf build carries it (every vertex through LV95 and the Earth into the
/// anchor frame) and its doors as the leaf's address section holds them; the same houses stand in the same solid, in the
/// same order, and the street wall is cut at the same places.
/// </summary>
public class HouseRowsOnLeafTests
{
    private static readonly TileId Coppet = new(2504, 1130);
    private const float Ground = 376f, Top = 390f;

    // the row's footprint on its tile: 80 m of street wall along z = 100, 20 m deep
    private const float X0 = 100, Z0 = 100, X1 = 180, Z1 = 120;

    private static readonly ushort Before1919 = EntranceYear.Of(null, 8011);
    private static ushort Y(int year) => EntranceYear.Of(year, null);

    private static BuildingTile Flat() => new()
    {
        Id = Coppet, Profile = RulesProfileId.Switzerland,
        Buildings =
        [
            new Building
            {
                Kind = BuildingKind.Annex, Egid = 280016782, MinY = Ground, MaxY = Top,
                Triangles = [X0, Top, Z0, X1, Top, Z0, X0, Top, Z1, X1, Top, Z0, X1, Top, Z1, X0, Top, Z1],
            },
        ],
    };

    // Grand-Rue 16-22: before 1919, 1910, 1930, 1961, houses and flats, a door each along the street wall
    private static AddressTile Doors() => new()
    {
        Id = Coppet, Streets = ["Grand-Rue"],
        Entrances =
        [
            new(808401, 0, "16", 110f, Z0 + 0.6f, Before1919, 1110), new(808402, 0, "18", 130f, Z0 + 0.6f, Y(1910), 1110),
            new(808403, 0, "20", 150f, Z0 + 0.6f, Y(1930), 1122), new(808404, 0, "22", 170f, Z0 + 0.6f, Y(1961), 1110),
        ],
    };

    private static (double X, double Y, double Z) InAnchor(CubeKey leaf, float x, float y, float z)
    {
        var (e, n) = Coppet.Global(x, z);
        return leaf.Anchor.ToLocal(SwissGeodesy.ToEcef(e, n, y));
    }

    /// <summary>The row on its leaf's stand-in tile, as <see cref="BuildingPlaceTests"/> carries a village.</summary>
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
            return new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, MinY = b.MinY, MaxY = b.MaxY, Triangles = t };
        }).ToList();
        return LeafStandIn.Buildings(new BuildingTile { Buildings = list, Profile = RulesProfileId.Switzerland }, LeafStandIn.Id(leaf));
    }

    // the street wall's cuts on a tile: the doors' places along the wall from (ax, az) to (bx, bz), each house at the mean
    private static List<HouseRowRule.Stretch> Cuts(HouseRowRule.House[] houses, (float X, float Z) a, (float X, float Z) b)
    {
        float length = MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
        var doors = new List<(float U, int House)>();
        for (int h = 0; h < houses.Length; h++)
            foreach (var (x, z) in houses[h].Doors)
                if (HouseRowRule.Along(a.X, a.Z, b.X, b.Z, x, z) is { } u) doors.Add((u, h));
        return HouseRowRule.Stretches(length, doors, 3.2f);
    }

    [Fact]
    public void A_leaf_reads_the_same_row_of_houses_as_its_tile()
    {
        var flat = Flat();
        var (ce, cn) = Coppet.Global((X0 + X1) / 2, (Z0 + Z1) / 2);
        var leaf = SourceOnLeaf.LeafOf(Lv95Source.Instance, ce, cn);
        var earth = OnLeaf(flat, leaf);
        // the leaf's doors as #2708's two paths give them: read from the files beneath, and from the leaf's own section
        // (anchor frame, which the stand-in shifts by LeafStandIn.Offset)
        var on = new SourceOnLeaf(LeafFrames.Swiss, leaf, Lv95Source.Instance);
        var fromFiles = AddressesOnLeaf.Of(on, [Doors()])!;
        var section = new AddressTile
        {
            Streets = fromFiles.Streets,
            Entrances = fromFiles.Entrances.Select(e => e with { X = e.X - (float)LeafStandIn.Offset, Z = e.Z - (float)LeafStandIn.Offset }).ToArray(),
        };
        var fromSection = AddressesOnLeaf.OfSection(leaf, section);

        var tileRow = Assert.Single(HouseRowRule.Rows(flat, Doors().Entrances))!;
        float off = (float)LeafStandIn.Offset;
        var (ax, _, az) = InAnchor(leaf, X0, Top, Z0);
        var (bx, _, bz) = InAnchor(leaf, X1, Top, Z0);
        var tileCuts = Cuts(tileRow, (X0, Z0), (X1, Z0));
        Assert.True(tileCuts.Count > 1, "the tile's row is split");
        foreach (var entrances in new[] { fromFiles.Entrances, fromSection.Entrances })
        {
            var leafRow = Assert.Single(HouseRowRule.Rows(earth, entrances))!;
            Assert.Equal(tileRow.Select(h => (h.Egid, h.Year, h.Class)), leafRow.Select(h => (h.Egid, h.Year, h.Class)));
            var leafCuts = Cuts(leafRow, ((float)ax + off, (float)az + off), ((float)bx + off, (float)bz + off));
            Assert.Equal(tileCuts.Count, leafCuts.Count);
            for (int k = 0; k < tileCuts.Count; k++)
            {
                Assert.Equal(tileCuts[k].House, leafCuts[k].House);
                Assert.Equal(tileCuts[k].U0, leafCuts[k].U0, 1);
                Assert.Equal(tileCuts[k].U1, leafCuts[k].U1, 1);
            }
        }
    }
}
