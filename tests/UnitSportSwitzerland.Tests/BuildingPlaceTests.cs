using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2697: a building is dressed the same in the flat world and on the Earth. The same village, laid out on its LV95 tile
/// and carried onto the leaf it stands in (as the leaf build carries it), reads the same canton, Engadin, altitude, home
/// tile and seed (<see cref="BuildingPlace"/>), and so, in the same settlement class, the same look.
/// </summary>
public class BuildingPlaceTests
{
    // a village of Gy's (GE), at its altitude
    private const double Lat = 46.2510, Lon = 6.2600;
    private const float Ground = 450f;

    private static float[] Box(double cx, double cz, float w, float d, float y0, float top)
    {
        float x0 = (float)cx - w / 2, x1 = (float)cx + w / 2, z0 = (float)cz - d / 2, z1 = (float)cz + d / 2;
        // a flat roof and four walls: enough for the footprint, the extent and the kinds the rules read
        return
        [
            x0, top, z0, x1, top, z0, x1, top, z1,   x0, top, z0, x1, top, z1, x0, top, z1,
            x0, y0, z0, x1, y0, z0, x1, top, z0,     x0, y0, z0, x1, top, z0, x0, top, z0,
            x0, y0, z1, x1, y0, z1, x1, top, z1,     x0, y0, z1, x1, top, z1, x0, top, z1,
            x0, y0, z0, x0, y0, z1, x0, top, z1,     x0, y0, z0, x0, top, z1, x0, top, z0,
            x1, y0, z0, x1, y0, z1, x1, top, z1,     x1, y0, z0, x1, top, z1, x1, top, z0,
        ];
    }

    /// <summary>The village on its LV95 tile, and the leaf it stands in.</summary>
    private static (BuildingTile Flat, CubeKey Leaf) Village()
    {
        // a leaf near Gy whose middle lies 300 m or more from every km line, and the LV95 tile holding it: the village round
        // that middle, and every neighbourhood window round its houses (162 m), lie on both the tile and the leaf
        CubeKey leaf = default;
        TileId id = default;
        double cx = 0, cz = 0;
        bool found = false;
        for (int k = 0; k < 64 && !found; k++)
        {
            leaf = LeafFrames.LeafAt(Lat + (k / 8) * 0.004, Lon + (k % 8) * 0.006);
            var (me, mn, _) = SwissGeodesy.FromEcef(leaf.Anchor.ToEcef(0, 0, 0));
            id = new TileId((int)Math.Floor(me / 1000), (int)Math.Floor(mn / 1000));
            (cx, cz) = (me - id.MinE, id.MaxN - mn);
            found = cx is >= 300 and <= 700 && cz is >= 300 and <= 700;
        }
        Assert.True(found, "a leaf in the middle of its km near Gy");
        var list = new List<Building>();
        int n = 0;
        for (int i = -3; i <= 3; i++)
            for (int j = -3; j <= 3; j++)
            {
                n++;
                // farmhouses, old houses, barns and newer houses by turns, 34 m apart
                var (w, d, h, year, kind, floors) = (n % 4) switch
                {
                    // 29 m: OldLongest is 30, and LV95's scale stretches a footprint by ~1e-5 on its leaf
                    0 => (29f, 14f, 11f, (ushort)1850, BuildingKind.House, (byte)2),
                    1 => (12f, 10f, 10f, (ushort)1880, BuildingKind.House, (byte)2),
                    2 => (22f, 14f, 9f, (ushort)0, BuildingKind.Agricultural, (byte)0),
                    _ => (11f, 9f, 8f, (ushort)1985, BuildingKind.House, (byte)2),
                };
                list.Add(new Building
                {
                    Kind = kind, Egid = (uint)(1000 + n), YearBuilt = year, Floors = floors, MinY = Ground, MaxY = Ground + h,
                    Triangles = Box(cx + i * 34, cz + j * 34, w, d, Ground, Ground + h),
                });
            }
        return (new BuildingTile { Id = id, Buildings = list }, leaf);
    }

    /// <summary>The village carried onto its leaf: every vertex through LV95 and the Earth into the leaf's anchor frame.</summary>
    private static BuildingTile OnLeaf(BuildingTile flat, CubeKey leaf)
    {
        var anchor = leaf.Anchor;
        var list = flat.Buildings.Select(b =>
        {
            var t = new float[b.Triangles.Length];
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                var (e, n) = flat.Id.Global(b.Triangles[k], b.Triangles[k + 2]);
                var (x, y, z) = anchor.ToLocal(SwissGeodesy.ToEcef(e, n, b.Triangles[k + 1]));
                (t[k], t[k + 1], t[k + 2]) = ((float)x, (float)y, (float)z);
            }
            float lo = float.MaxValue, hi = float.MinValue;
            for (int k = 1; k < t.Length; k += 3) { lo = Math.Min(lo, t[k]); hi = Math.Max(hi, t[k]); }
            return new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = lo, MaxY = hi, Triangles = t };
        }).ToList();
        return LeafStandIn.Buildings(new BuildingTile { Buildings = list, Profile = RulesProfileId.Switzerland }, LeafStandIn.Id(leaf));
    }

    private static RegionalLook LookOf(BuildingTile tile, int i, SettlementClass place)
    {
        var b = tile.Buildings[i];
        string canton = BuildingPlace.Canton(tile, i);
        return canton.Length == 0 ? RegionalLook.None
            : RegionalLooks.Pick(canton, BuildingPlace.Of(tile, i).Altitude, place, b, true, BuildingPlace.Seed(tile, i),
                out _, BuildingPlace.Engadin(tile, i), tile, i);
    }

    [Fact]
    public void A_building_reads_the_same_place_on_its_tile_and_on_its_leaf()
    {
        var (flat, leaf) = Village();
        var earth = OnLeaf(flat, leaf);
        Assert.True(LeafStandIn.IsStandIn(earth.Id));
        for (int i = 0; i < flat.Buildings.Count; i++)
        {
            var f = BuildingPlace.Of(flat, i);
            var e = BuildingPlace.Of(earth, i);
            Assert.Equal("GE", BuildingPlace.Canton(flat, i));
            Assert.Equal(BuildingPlace.Canton(flat, i), BuildingPlace.Canton(earth, i));
            Assert.Equal(f.Home, e.Home);
            Assert.InRange(e.Altitude - f.Altitude, -0.05f, 0.05f);
            Assert.InRange(e.E - f.E, -0.05, 0.05);
            Assert.InRange(e.N - f.N, -0.05, 0.05);
            Assert.Equal(f.Seed, e.Seed);
        }
        Assert.Equal("GE", BuildingMeshBuilderCanton(earth));
    }

    // what the street signs' plates read (BuildingMeshBuilder.CantonOf goes through it)
    private static string BuildingMeshBuilderCanton(BuildingTile tile) => BuildingPlace.TileCanton(tile);

    [Fact]
    public void The_village_keeps_its_looks_on_its_leaf()
    {
        var (flat, leaf) = Village();
        var earth = OnLeaf(flat, leaf);
        int looks = 0;
        for (int i = 0; i < flat.Buildings.Count; i++)
        {
            // the flat settlement class on both: the leaf's own map is the second part of #2697
            var place = RegionalLooks.PlaceOf(flat, flat.Buildings[i]);
            var look = LookOf(flat, i, place);
            Assert.Equal(look, LookOf(earth, i, place));
            if (look != RegionalLook.None) looks++;
        }
        // a village of farmhouses and old houses: most wear a regional look, on both
        Assert.True(looks >= flat.Buildings.Count / 3, $"{looks} regional looks of {flat.Buildings.Count}");
    }

    /// <summary>One building at an LV95 place and altitude, on its tile and carried onto its leaf.</summary>
    private static (BuildingTile Flat, BuildingTile Earth) One(double e, double n, float altitude)
    {
        var id = TileId.FromLv95(e, n);
        double x = e - id.MinE, z = id.MaxN - n;
        var flat = new BuildingTile
        {
            Id = id,
            Buildings = [new Building { Kind = BuildingKind.House, YearBuilt = 1850, Floors = 2, MinY = altitude, MaxY = altitude + 10, Triangles = Box(x, z, 14, 11, altitude, altitude + 10) }],
        };
        var g = SwissGeodesy.ToWgs84(e, n, altitude);
        return (flat, OnLeaf(flat, LeafFrames.LeafAt(g.LatDeg, g.LonDeg)));
    }

    [Theory]
    // Guarda (GR, Lower Engadin, 1650 m), Trub (BE, Emmental, 900 m), Saillon (VS, 500 m), Hermance (GE, 375 m):
    // no B4 leaves for the first two on this PC, so their canton, Engadin and altitude are proved here
    [InlineData(2807242, 1184072, 1650f, "GR", true)]
    [InlineData(2631030, 1200508, 900f, "BE", false)]
    [InlineData(2580411, 1113466, 500f, "VS", false)]
    [InlineData(2507835, 1128637, 375f, "GE", false)]
    public void A_leaf_building_knows_its_canton_engadin_and_altitude(double e, double n, float altitude, string canton, bool engadin)
    {
        var (flat, earth) = One(e, n, altitude);
        Assert.Equal(canton, BuildingPlace.Canton(flat, 0));
        Assert.Equal(canton, BuildingPlace.Canton(earth, 0));
        Assert.Equal(engadin, BuildingPlace.Engadin(flat, 0));
        Assert.Equal(engadin, BuildingPlace.Engadin(earth, 0));
        Assert.InRange(BuildingPlace.Of(earth, 0).Altitude - altitude, -0.05f, 0.05f);
        // the leaf's own y is the ellipsoidal height, ~50 m over the altitude: what the rules read before #2697
        Assert.True(earth.Buildings[0].MinY - altitude > 40f);
        Assert.Equal(canton, BuildingPlace.TileCanton(earth));
    }

    [Fact]
    public void Neighbours_draw_different_seeds_and_the_village_keeps_its_mix()
    {
        var (flat, _) = Village();
        var seeds = Enumerable.Range(0, flat.Buildings.Count).Select(i => BuildingPlace.Seed(flat, i)).ToList();
        Assert.Equal(seeds.Count, seeds.Distinct().Count());
        // the low bits the rules read (a seed % 3: Valais timber; a seed / 3 % 5: the lime wash) spread over every value
        Assert.Equal(3, seeds.Select(s => s % 3).Distinct().Count());
        Assert.Equal(5, seeds.Select(s => s / 3 % 5).Distinct().Count());
    }

    [Fact]
    public void A_registered_house_by_the_border_takes_the_canton_next_door_and_a_french_one_none()
    {
        var country = UnitSport.Map.CountryData.LoadEmbedded()!;
        // a kilometre round Geneva the canton grid misses (its centre in France or the lake) beside one of Geneva's
        TileId? miss = null;
        for (int e = 2485; e <= 2515 && miss == null; e++)
            for (int n = 1105; n <= 1140 && miss == null; n++)
                if (country.CantonAt(new TileId(e, n)) == null && country.CantonAt(new TileId(e - 1, n))?.Code == "GE")
                    miss = new TileId(e, n);
        Assert.NotNull(miss);
        var (m0e, m0n) = miss!.Value.Global(0, 1000);
        // 80 m into the missed kilometre from Geneva's, and in its middle
        double edgeE = m0e + 80, edgeN = m0n + 500, midE = m0e + 500, midN = m0n + 500;
        Building House(uint egid, double e, double n)
        {
            var (x, z) = (e - m0e, 1000 - (n - m0n));
            return new Building { Kind = BuildingKind.House, Egid = egid, YearBuilt = 1900, Floors = 2, MinY = 380, MaxY = 390, Triangles = Box(x, z, 10, 9, 380, 390) };
        }
        var tile = new BuildingTile { Id = miss.Value, Buildings = [House(4242, edgeE, edgeN), House(0, edgeE, edgeN + 30), House(4243, midE, midN)] };
        Assert.Equal("GE", BuildingPlace.Canton(tile, 0));
        // no EGID: a French house (or a shed the register does not hold) keeps no canton across the line
        Assert.Equal("", BuildingPlace.Canton(tile, 1));
        // registered but 500 m from Geneva's kilometre: past the reach
        Assert.Equal("", BuildingPlace.Canton(tile, 2));
    }

    [Fact]
    public void A_leafs_tile_canton_is_its_houses_where_its_middle_is_lake()
    {
        // Hermance's houses on their leaf: the leaf's middle may lie in the lake or in France, the plates still read GE
        var (_, earth) = One(2507835, 1128637, 375f);
        Assert.Equal("GE", BuildingPlace.TileCanton(earth));
    }

    // #3161: the wings of one building in several solids wear one look

    private static Building Wing(uint egid, double cx, double cz, float w, float d, float top, ushort year) =>
        new() { Kind = BuildingKind.Apartment, Egid = egid, YearBuilt = year, Floors = 5, MinY = 400, MaxY = top, Triangles = Box(cx, cz, w, d, 400, top) };

    private static BuildingTile Tile(params Building[] list) => new() { Id = new TileId(2507, 1137), Buildings = list.ToList(), Profile = RulesProfileId.Switzerland };

    [Fact]
    public void Touching_wings_of_one_egid_take_the_largest_wings_seed_and_place()
    {
        // a 40 m block and a 20 m wing against its east wall, and a detached annex 3 m off the block's west wall
        var block = Wing(813285, 500, 500, 40, 20, 426, 0);
        var wing = Wing(813285, 530, 500, 20, 20, 421, 1900);
        var annex = Wing(813285, 476.5, 500, 4, 6, 404, 0);
        var tile = Tile(wing, annex, block);
        Assert.Equal(BuildingPlace.Seed(tile, 2), BuildingPlace.Seed(tile, 0));
        Assert.Same(block, BuildingPlace.LeaderOf(tile, wing));
        Assert.Equal(RegionalLooks.PlaceOf(tile, block), RegionalLooks.PlaceOf(tile, wing));
        // the annex stands apart: its own seed
        Assert.Same(annex, BuildingPlace.LeaderOf(tile, annex));
        Assert.NotEqual(BuildingPlace.Seed(tile, 2), BuildingPlace.Seed(tile, 1));
    }

    [Fact]
    public void A_wing_of_another_era_or_another_egid_keeps_its_own_look()
    {
        var block = Wing(1, 500, 500, 40, 20, 426, 1910);
        var newer = Wing(1, 530, 500, 20, 20, 421, 1990);
        var neighbour = Wing(2, 500, 520, 40, 20, 426, 1910);
        var tile = Tile(block, newer, neighbour);
        Assert.Same(newer, BuildingPlace.LeaderOf(tile, newer));
        Assert.Same(neighbour, BuildingPlace.LeaderOf(tile, neighbour));
        Assert.Equal(3, new[] { 0, 1, 2 }.Select(i => BuildingPlace.Seed(tile, i)).Distinct().Count());
    }

    [Fact]
    public void The_leader_does_not_depend_on_the_order_the_solids_come_in()
    {
        // three touching wings, two of them the same size: the place breaks the tie
        Building[] Make() => [Wing(7, 500, 500, 20, 20, 420, 0), Wing(7, 520, 500, 20, 20, 420, 0), Wing(7, 510, 515, 10, 10, 410, 0)];
        var a = Make();
        var b = Make();
        var forward = Tile(a);
        var backward = Tile(b.Reverse().ToArray());
        for (int i = 0; i < 3; i++)
        {
            int ib = backward.Buildings.IndexOf(b[i]);
            Assert.Equal(BuildingPlace.Seed(forward, i), BuildingPlace.Seed(backward, ib));
            Assert.Equal(Array.IndexOf(a, BuildingPlace.LeaderOf(forward, a[i])), Array.IndexOf(b, BuildingPlace.LeaderOf(backward, b[i])));
        }
        // the westernmost of the two big ones leads
        Assert.Same(a[0], BuildingPlace.LeaderOf(forward, a[2]));
    }
}
