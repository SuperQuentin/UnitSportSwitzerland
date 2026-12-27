using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>No building site's yard over the ground aircraft use (#3033).</summary>
public class AirsideYardTests
{
    /// <summary>One stand of size C, its nose north at the origin, and a taxiway of size C from west to east 100 m south of it.</summary>
    private static AirportSite Site(CubeKey leaf)
    {
        var g = Ellipsoid.Wgs84.ToGeodetic(leaf.Anchor.ToEcef(0, 0, 0));
        var site = new AirportSite { Code = "TEST", Origin = new GeoPoint(g.LatDeg, g.LonDeg, 0) };
        site.Stands.Add(new SiteStand { Id = "1", At = new SitePoint(0, 0), Size = AircraftCode.C });
        site.Taxi.Nodes.AddRange([new TaxiNode { At = new SitePoint(-200, -100) }, new TaxiNode { At = new SitePoint(200, -100) }]);
        site.Taxi.Edges.Add(new TaxiEdge { A = 0, B = 1, Code = AircraftCode.C });
        return site;
    }

    // a leaf's frame has x east and z south
    private static Building House(float east, float north, BuildingKind kind, float size = 20)
    {
        float x = east, z = -north, h = size / 2;
        return new Building
        {
            Kind = kind, MinY = 0, MaxY = 12, Egid = 7, YearBuilt = 2025, Floors = 3,
            Triangles = [x - h, 12, z - h, x + h, 12, z - h, x + h, 12, z + h, x - h, 12, z - h, x + h, 12, z + h, x - h, 12, z + h],
        };
    }

    private static readonly CubeKey Leaf = CubeKey.FromEcef(Ellipsoid.Wgs84.ToEcef(47.46 * Math.PI / 180, 8.55 * Math.PI / 180, 430), 14);

    [Theory]
    [InlineData(50, 0, true)]      // 40 m from the stand's middle line to its wall: an aircraft reaches 18, a yard 30
    [InlineData(70, 0, false)]     // 60 m
    [InlineData(150, -60, true)]   // 30 m from the taxiway's middle
    [InlineData(150, -30, false)]  // 60 m
    [InlineData(0, 100, false)]    // ahead of the nose, 90 m
    public void AYardReachesAircraftOrNot(float east, float north, bool reaches)
    {
        var site = Site(Leaf);
        var plan = new List<SitePoint>();
        var t = House(east, north, BuildingKind.UnderConstruction).Triangles;
        for (int i = 0; i + 2 < t.Length; i += 3) plan.Add(new SitePoint(t[i], -t[i + 2]));
        Assert.Equal(reaches, AirsideYards.Reaches(site, plan));
    }

    [Fact]
    public void OnlyTheBuildingSitesBesideAircraftAreFinished()
    {
        string dir = Directory.CreateTempSubdirectory("airside-yards-").FullName;
        try
        {
            var bundle = Leaf;
            while (bundle.Level > 9) bundle = bundle.Parent;
            string path = Path.Combine(dir, CubeBundle.LeafFileName(bundle));
            var other = Leaf with { X = Leaf.X + 1 };
            LeafSection Section(params Building[] b) => LeafBuildings.Encode(new BuildingTile { Buildings = [.. b] });
            CubeBundle.UpdateLeaves(path, bundle, new Dictionary<CubeKey, List<LeafSection>>
            {
                [Leaf] = [Section(House(50, 0, BuildingKind.UnderConstruction), House(120, 120, BuildingKind.UnderConstruction), House(-50, 0, BuildingKind.House)),
                    LeafTrees.Encode([new TreeInstance()])],
                [other] = [Section(House(0, 0, BuildingKind.UnderConstruction))],
            }, [LeafKind.Buildings, LeafKind.Trees]);
            var before = CubeBundle.ReadAllEntries(path).ToDictionary(e => e.Key, e => e.Bytes);

            Assert.Equal(1, AirsideYards.Finish(dir, Site(Leaf)));

            var after = CubeBundle.ReadAllEntries(path).ToDictionary(e => e.Key, e => e.Bytes);
            Assert.Equal(before[other], after[other]);
            Assert.Equal(CubeLeafCodec.ReadSection(before[Leaf], LeafKind.Trees)!.Payload, CubeLeafCodec.ReadSection(after[Leaf], LeafKind.Trees)!.Payload);
            var now = LeafBuildings.Decode(CubeLeafCodec.ReadSection(after[Leaf], LeafKind.Buildings)!).Buildings;
            Assert.Equal([BuildingKind.Other, BuildingKind.UnderConstruction, BuildingKind.House], now.Select(b => b.Kind));
            Assert.Equal((7u, (ushort)2025, (byte)3), (now[0].Egid, now[0].YearBuilt, now[0].Floors));
            Assert.Equal(0, AirsideYards.Finish(dir, Site(Leaf)));
            Assert.Equal(after[Leaf], CubeBundle.ReadAllEntries(path).First(e => e.Key == Leaf).Bytes);
        }
        finally { Directory.Delete(dir, true); }
    }
}
