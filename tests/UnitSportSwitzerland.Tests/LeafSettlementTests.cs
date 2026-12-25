using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>
/// #2697 part 2: a leaf carries the flat world's settlement classes (<see cref="LeafSettlement"/>), and every stand-in made
/// from its buildings reads them, so a building on earth sits in the class it has on flat; a leaf without them reads its
/// own buildings as before.
/// </summary>
public class LeafSettlementTests(ITestOutputHelper o)
{
    // a town's edge near Gy (GE): a dense block to the west, open fields to the east
    private const double Lat = 46.2510, Lon = 6.2600;
    private const float Ground = 450f;

    private static float[] Box(double cx, double cz, float w, float d, float y0, float top)
    {
        float x0 = (float)cx - w / 2, x1 = (float)cx + w / 2, z0 = (float)cz - d / 2, z1 = (float)cz + d / 2;
        return
        [
            x0, top, z0, x1, top, z0, x1, top, z1,   x0, top, z0, x1, top, z1, x0, top, z1,
            x0, y0, z0, x1, y0, z0, x1, top, z0,     x0, y0, z0, x1, top, z0, x0, top, z0,
            x0, y0, z1, x1, y0, z1, x1, top, z1,     x0, y0, z1, x1, top, z1, x0, top, z1,
            x0, y0, z0, x0, y0, z1, x0, top, z1,     x0, y0, z0, x0, top, z1, x0, top, z0,
            x1, y0, z0, x1, y0, z1, x1, top, z1,     x1, y0, z0, x1, top, z1, x1, top, z0,
        ];
    }

    private static SettlementClass[] Pattern()
    {
        var cells = new SettlementClass[LeafSettlement.Cells];
        for (int i = 0; i < cells.Length; i++) cells[i] = (SettlementClass)(i % 8);
        return cells;
    }

    [Fact]
    public void The_section_round_trips_and_rides_with_the_leaf_s_buildings()
    {
        var cells = Pattern();
        Assert.Equal(cells, LeafSettlement.Decode(LeafSettlement.Encode(cells)));
        Assert.Equal(LeafStandIn.Offset, LeafSettlement.Offset);
        o.WriteLine($"a patterned section: {LeafSettlement.Encode(cells).Payload.Length} bytes");

        var key = LeafFrames.LeafAt(Lat, Lon);
        var house = new Building { Kind = BuildingKind.House, Floors = 2, MinY = 0f, MaxY = 9f, Triangles = Box(0, 0, 10, 8, 0f, 9f) };
        var content = new CubeLeafContent { Key = key, Buildings = new BuildingTile { Buildings = [house] }, Settlement = cells };
        var read = CubeLeafContent.From(new CubeLeaf { Key = key, Sections = content.Sections() });
        Assert.Equal(cells, read.Settlement);
        Assert.Equal(cells, read.Buildings!.Settlement);
        // the stand-in carries them, and its map is them
        var standIn = LeafStandIn.Buildings(read.Buildings, LeafStandIn.Id(key));
        var map = SettlementMap.For(standIn, standIn.Id);
        for (int r = 0; r < SettlementMap.Side; r++)
            for (int c = 0; c < SettlementMap.Side; c++)
                Assert.Equal(cells[r * SettlementMap.Side + c], map.Cell(r, c));
    }

    [Fact]
    public void A_leaf_without_the_section_reads_its_own_buildings()
    {
        var key = LeafFrames.LeafAt(Lat, Lon);
        var house = new Building { Kind = BuildingKind.House, Floors = 2, MinY = 0f, MaxY = 9f, Triangles = Box(0, 0, 10, 8, 0f, 9f) };
        var content = new CubeLeafContent { Key = key, Buildings = new BuildingTile { Buildings = [house] } };
        var read = CubeLeafContent.From(new CubeLeaf { Key = key, Sections = content.Sections() });
        Assert.Null(read.Settlement);
        var standIn = LeafStandIn.Buildings(read.Buildings!, LeafStandIn.Id(key));
        Assert.Null(standIn.Settlement);
        var own = SettlementMap.Of(new BuildingTile { Id = standIn.Id, Buildings = standIn.Buildings });
        Assert.Equal(own.Histogram(), SettlementMap.For(standIn, standIn.Id).Histogram());
    }

    /// <summary>A town's edge on an LV95 tile, and the leaf whose middle is at it.</summary>
    private static (BuildingTile Flat, CubeKey Leaf, double Cx, double Cz) TownEdge()
    {
        CubeKey leaf = default;
        TileId id = default;
        double cx = 0, cz = 0;
        bool found = false;
        for (int k = 0; k < 64 && !found; k++)
        {
            leaf = LeafFrames.LeafAt(Lat + (k / 8) * 0.004, Lon + (k % 8) * 0.006);
            var (me, mn, _) = SwissGeodesy.FromEcef(leaf.Anchor.ToEcef(0, 0, 0));
            id = TileId.FromLv95(me, mn);
            (cx, cz) = id.Local(me, mn);
            found = cx is >= 350 and <= 650 && cz is >= 350 and <= 650;
        }
        Assert.True(found, "a leaf in the middle of its km near Gy");
        var list = new List<Building>();
        uint egid = 1000;
        // a town block over the west of the km, up to 300 m from the leaf's middle (past the leaf's edge, so cut there)
        for (double x = 20; x < cx + 40; x += 22)
            for (double z = 20; z < 980; z += 22)
                list.Add(new Building
                {
                    Kind = BuildingKind.Apartment, Egid = egid++, YearBuilt = 1965, Floors = 5, MinY = Ground, MaxY = Ground + 16f,
                    Triangles = Box(x, z, 16, 16, Ground, Ground + 16f),
                });
        // a few farms in the fields to the east
        for (double x = cx + 120; x < 980; x += 120)
            for (double z = 100; z < 980; z += 200)
                list.Add(new Building
                {
                    Kind = BuildingKind.House, Egid = egid++, YearBuilt = 1850, Floors = 2, MinY = Ground, MaxY = Ground + 10f,
                    Triangles = Box(x, z, 14, 10, Ground, Ground + 10f),
                });
        return (new BuildingTile { Id = id, Buildings = list }, leaf, cx, cz);
    }

    private static BuildingTile OnLeaf(BuildingTile flat, CubeKey leaf, SettlementClass[]? cells)
    {
        var anchor = leaf.Anchor;
        var list = new List<Building>();
        foreach (var b in flat.Buildings)
        {
            var t = new float[b.Triangles.Length];
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                var (e, n) = flat.Id.Global(b.Triangles[k], b.Triangles[k + 2]);
                var (x, y, z) = anchor.ToLocal(SwissGeodesy.ToEcef(e, n, b.Triangles[k + 1]));
                (t[k], t[k + 1], t[k + 2]) = ((float)x, (float)y, (float)z);
            }
            // the leaf holds the buildings within 500 m of its middle, as a leaf build keeps what its square owns
            var (fx, fz, _) = SettlementMap.Footprint(new Building { Triangles = t, MinY = -1e9f, MaxY = 1e9f });
            if (Math.Abs(fx) > 480 || Math.Abs(fz) > 480) continue;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int k = 1; k < t.Length; k += 3) { lo = Math.Min(lo, t[k]); hi = Math.Max(hi, t[k]); }
            list.Add(new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = lo, MaxY = hi, Triangles = t });
        }
        var tile = new BuildingTile { Buildings = list, Profile = RulesProfileId.Switzerland, Settlement = cells };
        return LeafStandIn.Buildings(tile, LeafStandIn.Id(leaf));
    }

    [Fact]
    public void Outside_the_flat_tiles_a_cell_keeps_the_leaf_s_own_class()
    {
        var (flat, leaf, _, _) = TownEdge();
        var standIn = OnLeaf(flat, leaf, null);
        // the leaf's buildings in its anchor frame, as the leaf build holds them
        var anchored = standIn.Buildings.Select(b =>
        {
            var t = (float[])b.Triangles.Clone();
            for (int k = 0; k + 2 < t.Length; k += 3) { t[k] -= (float)LeafSettlement.Offset; t[k + 2] -= (float)LeafSettlement.Offset; }
            return new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = t };
        }).ToList();
        var own = LeafSettlement.Own(anchored);
        var ownGame = SettlementMap.For(standIn, standIn.Id);
        Assert.Equal(ownGame.Histogram(), own.Histogram());
        // no flat tile anywhere: the leaf's own map, cell for cell
        var cells = LeafSettlement.Sample(leaf, _ => null, own);
        for (int r = 0; r < SettlementMap.Side; r++)
            for (int c = 0; c < SettlementMap.Side; c++)
                Assert.Equal(own.Cell(r, c), cells[r * SettlementMap.Side + c]);
        // a real leaf's section, measured
        var flatMap = SettlementMap.For(flat, flat.Id);
        o.WriteLine($"the town edge's section: {LeafSettlement.Encode(LeafSettlement.Sample(leaf, id => id == flat.Id ? flatMap : null, own)).Payload.Length} bytes");
    }

    [Fact]
    public void A_building_reads_its_flat_class_on_its_leaf_with_the_section()
    {
        var (flat, leaf, _, _) = TownEdge();
        var flatMap = SettlementMap.For(flat, flat.Id);
        var cells = LeafSettlement.Sample(leaf, id => id == flat.Id ? flatMap : null);
        var withCells = OnLeaf(flat, leaf, cells);
        var without = OnLeaf(flat, leaf, null);
        var byEgid = flat.Buildings.ToDictionary(b => b.Egid);
        int same = 0, sameBefore = 0, n = withCells.Buildings.Count;
        for (int i = 0; i < n; i++)
        {
            var want = RegionalLooks.PlaceOf(flat, byEgid[withCells.Buildings[i].Egid]);
            if (RegionalLooks.PlaceOf(withCells, withCells.Buildings[i]) == want) same++;
            if (RegionalLooks.PlaceOf(without, without.Buildings[i]) == want) sameBefore++;
        }
        o.WriteLine($"{n} buildings on the leaf: flat class kept {sameBefore} without the section, {same} with it");
        Assert.True(n > 100);
        // each cell is read at its middle off the flat map, whose cells it overlaps by half or more: a building's class is
        // the flat one but where a class border runs between its footprint's middle and the leaf cell's
        Assert.True(same >= n * 0.95, $"{same} of {n}");
        Assert.True(same > sameBefore, $"with {same}, without {sameBefore}");
    }
}
