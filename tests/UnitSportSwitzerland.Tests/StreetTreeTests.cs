using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2289 (street life S5): the street trees on S1's kerb slots (docs/notes/world/street-trees.md).</summary>
public class StreetTreeTests
{
    private static readonly TileId Tile = new(2600, 1200);

    /// <summary>A straight street along x from 100 to 900 m at z = 500, <paramref name="width"/> wide, sidewalks <paramref name="walkDm"/> each.</summary>
    private static RoadTile Street(float width, byte walkDm)
    {
        var attrs = new RoadAttributes(Flags: RoadAttrFlags.Urban, WidthCm: (ushort)(width * 100), LanesForward: 1, LanesBackward: 1,
            Left: new RoadSide(SidewalkDm: walkDm), Right: new RoadSide(SidewalkDm: walkDm));
        var seg = new RoadSegment
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = width,
            Points = [100, 400, 500, 500, 400, 500, 900, 400, 500], Attributes = attrs,
        };
        return new RoadTile { Id = Tile, Segments = [seg], Flags = RoadTileFlags.Network };
    }

    /// <summary>Lamps first, as the game plans them, then the trees.</summary>
    private static (List<StreetTree> Trees, List<KerbSlot> Lamps, KerbSlots Slots) Plan(RoadTile roads, SettlementClass cls,
        IReadOnlyList<TreeInstance>? own = null, IReadOnlyList<OsmTree>? osm = null)
    {
        var map = SettlementMap.Uniform(Tile, cls);
        var slots = KerbSlots.FromTile(roads, map);
        var lamps = new List<KerbSlot>();
        foreach (bool wide in new[] { true, false }) lamps.AddRange(slots.Take(StreetLamps.Request(wide, slots)));
        return (StreetTreeLayout.Plan(slots, own, osm, null, map, roads), lamps, slots);
    }

    [Fact]
    public void ACityCentreStreetGetsLimesInGratesClearOfTheLamps()
    {
        var (trees, lamps, _) = Plan(Street(10, 35), SettlementClass.CityCentre);
        var kerb = trees.Where(t => t.Source == StreetTreeSource.Kerb).ToList();
        Assert.NotEmpty(lamps);
        foreach (var side in kerb.GroupBy(t => t.Z > 500))
        {
            var row = side.OrderBy(t => t.X).ToList();
            Assert.InRange(row.Count, 60, 80);   // 800 m at 10 m, round the lamps and short of the ends
            for (int i = 1; i < row.Count; i++) Assert.True(row[i].X - row[i - 1].X >= 7.9f, $"gap {row[i].X - row[i - 1].X}");   // 10 m, slid up to 2 m round a lamp
        }
        foreach (var t in kerb)
        {
            Assert.Equal(StreetTreeSpecies.Lime, t.Species);   // 10 m: no boulevard
            Assert.Equal(TreePit.Grate, t.Pit);
            Assert.True(t.Collides && t.Draw);
            // in the pit's place: 0.9 m in from the kerb (5 m from the axis)
            Assert.InRange(MathF.Abs(t.Z - 500), 5.8f, 6.0f);
            foreach (var l in lamps)
                Assert.True(MathF.Sqrt((l.X - t.X) * (l.X - t.X) + (l.Z - t.Z) * (l.Z - t.Z)) >= StreetTreeLayout.LampClear - 1e-3f);
        }
    }

    [Fact]
    public void ABoulevardGetsPlanesAndAResidentialStreetSmallTreesInSoil()
    {
        Assert.All(Plan(Street(14, 40), SettlementClass.CityCentre).Trees, t => Assert.Equal(StreetTreeSpecies.Plane, t.Species));
        var res = Plan(Street(7.5f, 35), SettlementClass.CityResidential).Trees;
        Assert.NotEmpty(res);
        Assert.All(res, t => { Assert.Equal(StreetTreeSpecies.Small, t.Species); Assert.Equal(TreePit.Soil, t.Pit); });
    }

    [Fact]
    public void NoKerbTreesInOldTownsVillagesNarrowSidewalksOrNarrowStreets()
    {
        foreach (var cls in new[] { SettlementClass.OldTown, SettlementClass.Suburb, SettlementClass.Village, SettlementClass.MountainVillage })
            Assert.Empty(Plan(Street(10, 35), cls).Trees);
        Assert.Empty(Plan(Street(10, 20), SettlementClass.CityCentre).Trees);   // a 2 m sidewalk has no room for a pit
        Assert.Empty(Plan(Street(6, 35), SettlementClass.CityCentre).Trees);    // one lane
    }

    [Fact]
    public void AMappedAvenueIsKeptAndNotFilled()
    {
        // OSM's trees every 12 m on the right sidewalk, one of them on the tile's own tree
        var osm = Enumerable.Range(0, 60).Select(i => new OsmTree(150 + i * 12, 506f, StreetTreeSpecies.Plane, 0, false)).ToList();
        var own = new List<TreeInstance> { new(150.5f, 400, 506.5f, 12, 3) };
        var (trees, _, _) = Plan(Street(10, 35), SettlementClass.CityCentre, own, osm);
        var right = trees.Where(t => t.Z > 500).ToList();
        Assert.DoesNotContain(right, t => t.Source == StreetTreeSource.Kerb);
        Assert.Equal(59, right.Count(t => t.Source == StreetTreeSource.Osm));   // the one on the surveyed tree is that tree
        var tile = Assert.Single(right, t => t.Source == StreetTreeSource.Tile);
        Assert.False(tile.Draw);   // drawn by the tile already: only its pit and trunk
        Assert.All(right, t => { Assert.Equal(TreePit.Grate, t.Pit); Assert.False(float.IsNaN(t.Y)); });
        // the other side, with no data, is filled
        Assert.Contains(trees, t => t.Z < 500 && t.Source == StreetTreeSource.Kerb);
    }

    [Fact]
    public void ANeighbourLeafsAvenueIsNotPlantedButKeepsTheKerbFillOff()
    {
        // #2879: the same avenue as OSM's, but every tree a neighbour leaf's: none planted here, and its side still not filled
        var osm = Enumerable.Range(0, 60).Select(i => new OsmTree(150 + i * 12, 506f, StreetTreeSpecies.Plane, 0, false, Own: false)).ToList();
        var trees = Plan(Street(10, 35), SettlementClass.CityCentre, null, osm).Trees;
        Assert.DoesNotContain(trees, t => t.Source == StreetTreeSource.Osm);
        Assert.DoesNotContain(trees, t => t.Z > 500);
        Assert.Contains(trees, t => t.Z < 500 && t.Source == StreetTreeSource.Kerb);
    }

    [Fact]
    public void OnTheEarthEveryStreetTreeIsDrawnByOneLeafOnly()
    {
        // #2879: trees every ~40 m over 3 km around Saillon, where a tree hung 100 m up on a neighbour leaf's filled ground.
        // Every leaf that sees one (its own and its neighbours, 1000 m squares) hands it out; exactly one leaf may draw it.
        var rows = new List<StreetTreeRecord>();
        for (int i = 0; i < 75; i++)
            for (int j = 0; j < 75; j++)
            {
                var geo = new GeoPoint(46.16 + i * 0.00036, 7.17 + j * 0.00052, 500);
                rows.Add(new StreetTreeRecord(geo, StreetTreeSpecies.Lime, rows.Count + 1, false));   // the height names the tree
            }
        var leaves = rows.Select(r => CubeKey.FromLatLon(r.Geo.Lat, r.Geo.Lon, CelestialBody.EarthLeafLevel)).Distinct().ToList();
        var seen = leaves.SelectMany(l => l.Neighbours().Prepend(l)).Distinct().ToList();
        var drawn = new int[rows.Count + 1];
        int notOwn = 0;
        foreach (var leaf in seen)
            foreach (var t in StreetTrees.InTile(rows, LeafStandIn.Id(leaf)))
            {
                if (t.Own) drawn[(int)t.Height]++;
                else notOwn++;
            }
        Assert.True(leaves.Count >= 9, $"{leaves.Count} leaves");
        Assert.True(notOwn > rows.Count / 2, $"{notOwn} neighbour copies: the squares do reach into the neighbours");
        for (int k = 1; k <= rows.Count; k++) Assert.True(drawn[k] == 1, $"tree {k} drawn by {drawn[k]} leaves");
    }

    [Fact]
    public void AnOsmTreeJustOnTheCarriagewayIsMovedOntoTheSidewalkAndOneDeeperDropped()
    {
        var osm = new List<OsmTree>
        {
            new(300, 504f, StreetTreeSpecies.Lime, 0, false),   // 1 m onto our 10 m carriageway
            new(400, 501f, StreetTreeSpecies.Lime, 0, false),   // in the middle of the road
            new(500, 530f, StreetTreeSpecies.Lime, 0, false),   // in a garden behind the sidewalk
        };
        var trees = Plan(Street(10, 35), SettlementClass.CityResidential, null, osm).Trees.Where(t => t.Source == StreetTreeSource.Osm).ToList();
        Assert.Equal(2, trees.Count);
        var moved = Assert.Single(trees, t => t.X == 300);
        Assert.InRange(moved.Z, 505.8f, 506.0f);
        Assert.Equal(TreePit.Soil, moved.Pit);
        var garden = Assert.Single(trees, t => t.X == 500);
        Assert.Equal(TreePit.None, garden.Pit);
        Assert.True(float.IsNaN(garden.Y));   // on the ground, which the caller reads
    }

    [Fact]
    public void NearestTellsTheSidewalkFromTheCarriageway()
    {
        var slots = KerbSlots.FromTile(Street(10, 35), SettlementMap.Uniform(Tile, SettlementClass.CityCentre));
        var walk = slots.Nearest(400, 507, 10)!.Value;
        Assert.True(walk.OnSidewalk);
        Assert.InRange(walk.Across, 1.9f, 2.1f);
        var road = slots.Nearest(400, 503, 10)!.Value;
        Assert.False(road.OnSidewalk);
        Assert.InRange(road.Across, -2.1f, -1.9f);
        Assert.Null(slots.Nearest(400, 560, 10));
    }

    [Fact]
    public void TheListRoundTripsAndOsmTagsName()
    {
        Assert.Equal(StreetTreeSpecies.Plane, StreetTreeFormat.SpeciesOf(k => k == "genus" ? "Platanus" : null));
        Assert.Equal(StreetTreeSpecies.Lime, StreetTreeFormat.SpeciesOf(k => k == "species:de" ? "Winter-Linde" : null));
        Assert.Equal(StreetTreeSpecies.Small, StreetTreeFormat.SpeciesOf(k => k == "species" ? "Prunus avium" : null));
        Assert.Equal(StreetTreeSpecies.Conifer, StreetTreeFormat.SpeciesOf(k => k == "leaf_type" ? "needleleaved" : null));
        Assert.Equal(StreetTreeSpecies.Broadleaf, StreetTreeFormat.SpeciesOf(_ => null));
        Assert.Equal(12.5f, StreetTreeFormat.HeightOf("12,5 m"));
        Assert.Equal(0f, StreetTreeFormat.HeightOf("300"));

        var rows = new List<StreetTreeRecord>
        {
            new(new GeoPoint(46.2044, 6.1432, 420), StreetTreeSpecies.Plane, 18, false),
            new(new GeoPoint(46.52, 6.63, 500), StreetTreeSpecies.Broadleaf, 0, true),
        };
        using var ms = new MemoryStream();
        StreetTreeFormat.Write(ms, "test", rows);
        ms.Position = 0;
        var back = StreetTreeFormat.Read(ms);
        Assert.Equal(2, back.Count);
        Assert.Equal(StreetTreeSpecies.Plane, back[0].Species);
        Assert.Equal(18f, back[0].Height);
        Assert.True(back[1].Row);
        Assert.Equal(46.2044, back[0].Geo.Lat, 6);
    }

    /// <summary>Two one-way 7 m carriageways along x, <paramref name="gap"/> metres of ground between their kerbs, 3.5 m outer sidewalks.</summary>
    private static RoadTile DualCarriageway(float gap, bool tram = false)
    {
        RoadSegment Carriageway(float z, bool rightWalk) => new()
        {
            Class = RoadClass.Major, Surface = RoadSurface.Paved, Width = 7,
            Points = [100, 400, z, 500, 400, z, 900, 400, z],
            Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, WidthCm: 700, LanesForward: 2, LanesBackward: 0,
                Left: new RoadSide(SidewalkDm: rightWalk ? (byte)0 : (byte)35), Right: new RoadSide(SidewalkDm: rightWalk ? (byte)35 : (byte)0)),
        };
        float north = 500 - gap / 2 - 3.5f, south = 500 + gap / 2 + 3.5f;
        var segs = new List<RoadSegment> { Carriageway(north, false), Carriageway(south, true) };
        if (tram) segs.Add(new RoadSegment { Class = RoadClass.Railway, Surface = RoadSurface.Paved, Width = 3, Points = [100, 400, 500, 900, 400, 500] });
        return new RoadTile { Id = Tile, Segments = segs, Flags = RoadTileFlags.Network };
    }

    [Fact]
    public void AMedianBetweenTwoCarriagewaysIsPlantedOnceDownItsMiddle()
    {
        var (trees, _, _) = Plan(DualCarriageway(6), SettlementClass.CityCentre);
        var median = trees.Where(t => t.Source == StreetTreeSource.Median).ToList();
        Assert.InRange(median.Count, 50, 68);   // 800 m at 12 m, once (not from both kerbs)
        Assert.All(median, t => { Assert.InRange(t.Z, 499.5f, 500.5f); Assert.True(t.Collides); Assert.Equal(TreePit.None, t.Pit); });
        // too narrow, too wide, or a tram down the middle: none
        Assert.DoesNotContain(Plan(DualCarriageway(2), SettlementClass.CityCentre).Trees, t => t.Source == StreetTreeSource.Median);
        Assert.DoesNotContain(Plan(DualCarriageway(20), SettlementClass.CityCentre).Trees, t => t.Source == StreetTreeSource.Median);
        Assert.DoesNotContain(Plan(DualCarriageway(6, tram: true), SettlementClass.CityCentre).Trees, t => t.Source == StreetTreeSource.Median);
    }

    [Fact]
    public void EverySpeciesDrawsAsABroadleafKindOrTheConifer()
    {
        foreach (var s in Enum.GetValues<StreetTreeSpecies>())
        {
            byte k = StreetTreeLayout.KindOf(s);
            Assert.True(s == StreetTreeSpecies.Conifer ? k == StreetTreeLayout.KindStreetConifer : k is >= 4 and <= 9, $"{s}: {k}");
        }
    }
}
