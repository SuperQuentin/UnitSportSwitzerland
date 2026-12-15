using Godot;
using UnitSport.Interiors.Patrons;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.World;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2318: where the street's stationary people go (<see cref="StreetDwellerPlan"/>) and when (<see cref="PatronSchedule"/>).</summary>
public class StreetDwellerTests
{
    private static readonly TileId Tile = new(2600, 1200);

    private static StreetLife Life(SettlementClass c, List<ClutterItem>? clutter = null, RoadTile? roads = null) =>
        new(clutter, SettlementMap.Uniform(Tile, c), roads);

    private static ClutterItem Bench(float x, float z) => new(ClutterKind.Bench, new Vector3(x, 400, z), new Vector3(0, 0, -1), 0);

    /// <summary>A shop door in a wall along x at z = 500, opening south (+z).</summary>
    private static FrontDoor Shop(float x, bool shop = true) => new(new Vector3(x, 400.1f, 500), new Vector3(0, 0, 1), 1.2f, shop);

    private static List<DwellerSpot> Plan(StreetLife life, params FrontDoor[] doors) =>
        StreetDwellerPlan.Plan(life, doors, _ => 400f, _ => 6f);

    [Fact]
    public void ABenchSeatsTwoFacingItsStreetAtSeatHeight()
    {
        var spots = Plan(Life(SettlementClass.CityCentre, [Bench(100, 200)]));
        Assert.Equal(2, spots.Count);
        foreach (var s in spots)
        {
            Assert.Equal(DwellerKind.Bench, s.Kind);
            Assert.True(s.Seated);
            Assert.Equal(400 + StreetDwellerPlan.BenchHip, s.At.Y, 3);
            // the bench faces -z: a figure looking down its −Z has yaw 0
            Assert.Equal(0f, s.Yaw, 3);
            Assert.InRange(MathF.Abs(s.At.X - 100), 0.4f, 0.5f);
        }
        Assert.Equal(spots[0].Group, spots[1].Group);
    }

    [Fact]
    public void AShopDoorGetsAWindowShopperEitherSideFacingItsWall()
    {
        var spots = Plan(Life(SettlementClass.CityCentre), Shop(100)).Where(s => s.Kind == DwellerKind.Window).ToList();
        Assert.Equal(2, spots.Count);
        foreach (var s in spots)
        {
            Assert.Equal(500 + StreetDwellerPlan.WindowOut, s.At.Z, 3);
            Assert.Equal(0f, s.Yaw, 3);   // looking north (−z), at the wall
        }
        Assert.DoesNotContain(Plan(Life(SettlementClass.CityCentre), Shop(100, shop: false)), s => s.Kind == DwellerKind.Window);
    }

    [Fact]
    public void ChattingPairsStandOnlyInTownsWhereTheSidewalkIsWide()
    {
        var doors = Enumerable.Range(0, 60).Select(i => Shop(100 + i * 12, shop: false)).ToArray();
        var centre = Plan(Life(SettlementClass.CityCentre), doors).Where(s => s.Kind == DwellerKind.Chat).ToList();
        Assert.InRange(centre.Count / 2, 6, 30);   // about a third of the doors
        foreach (var pair in centre.GroupBy(s => s.Group))
        {
            Assert.Equal(2, pair.Count());
            var a = pair.First();
            var b = pair.Last();
            Assert.Equal(2 * StreetDwellerPlan.ChatHalf, a.At.DistanceTo(b.At), 3);
        }
        Assert.DoesNotContain(Plan(Life(SettlementClass.Village), doors), s => s.Kind == DwellerKind.Chat);
        var narrow = StreetDwellerPlan.Plan(Life(SettlementClass.CityCentre), doors, _ => 400f, _ => 1.5f);
        Assert.DoesNotContain(narrow, s => s.Kind == DwellerKind.Chat);
    }

    [Fact]
    public void AStopsShelterSeatsWaitersOnItsBenchAndItsTotemHasTwoStanding()
    {
        var roads = new RoadTile { Id = Tile, Segments = [] };
        roads.PointProps.Add(new RoadPointProp(PointPropType.StopFurniture, (byte)StopPiece.ShelterGlass, PropFlags.Solid, 100, 400, 200, 0, 2.6f));
        roads.PointProps.Add(new RoadPointProp(PointPropType.BusStop, 0, PropFlags.Solid, 106, 400, 200, 0, 2.8f));
        var spots = Plan(Life(SettlementClass.CityResidential, roads: roads));
        var seats = spots.Where(s => s.Kind == DwellerKind.StopSeat).ToList();
        Assert.Equal(2, seats.Count);   // a 1.8 m bench
        Assert.All(seats, s => Assert.Equal(400 + StreetDwellerPlan.StopHip, s.At.Y, 3));
        Assert.Equal(2, spots.Count(s => s.Kind == DwellerKind.StopStand));
    }

    [Fact]
    public void AMountainVillageHasOnlyItsBenchesAndStopsAndOpenCountryOnlyItsStops()
    {
        var roads = new RoadTile { Id = Tile, Segments = [] };
        roads.PointProps.Add(new RoadPointProp(PointPropType.BusStop, 0, PropFlags.Solid, 300, 400, 300, 0, 2.8f));
        var doors = Enumerable.Range(0, 30).Select(i => Shop(100 + i * 12)).ToArray();
        var mountain = Plan(Life(SettlementClass.MountainVillage, [Bench(100, 200)], roads), doors);
        Assert.All(mountain, s => Assert.True(s.Kind is DwellerKind.Bench or DwellerKind.StopStand, $"{s.Kind} in a mountain village"));
        Assert.All(mountain, s => Assert.InRange(s.Scale, 0.01f, 0.3f));
        var open = Plan(Life(SettlementClass.OpenCountry, [Bench(100, 200)], roads), doors);
        Assert.All(open, s => Assert.Equal(DwellerKind.StopStand, s.Kind));
    }

    [Fact]
    public void DensityFollowsTheClass()
    {
        foreach (var k in Enum.GetValues<DwellerKind>())
        {
            float cc = StreetDwellerPlan.ClassScale(k, SettlementClass.CityCentre);
            Assert.Equal(1f, cc);
            Assert.True(StreetDwellerPlan.ClassScale(k, SettlementClass.CityResidential) < cc);
            Assert.True(StreetDwellerPlan.ClassScale(k, SettlementClass.Village) <= StreetDwellerPlan.ClassScale(k, SettlementClass.CityResidential));
        }
    }

    [Theory]
    [InlineData(PatronVenue.StreetBench)]
    [InlineData(PatronVenue.StreetStop)]
    [InlineData(PatronVenue.StreetWindow)]
    [InlineData(PatronVenue.StreetChat)]
    public void NobodyStaysOnTheStreetAtThreeInTheMorning(PatronVenue v)
    {
        Assert.Equal(0f, PatronSchedule.Busy(v, 3.0));
        Assert.True(PatronSchedule.Busy(v, 12.5) > 0.5f, "busy at lunch");
    }

    [Fact]
    public void StopsFillAtTheCommutesAndBenchesAtLunch()
    {
        Assert.True(PatronSchedule.Busy(PatronVenue.StreetStop, 7.5) > PatronSchedule.Busy(PatronVenue.StreetStop, 10));
        Assert.True(PatronSchedule.Busy(PatronVenue.StreetStop, 17.5) > PatronSchedule.Busy(PatronVenue.StreetStop, 14.5));
        Assert.True(PatronSchedule.Busy(PatronVenue.StreetBench, 12.5) > PatronSchedule.Busy(PatronVenue.StreetBench, 9));
        Assert.Equal(0f, PatronSchedule.Busy(PatronVenue.StreetWindow, 21));   // the shops shut
    }

    [Fact]
    public void ThePlanIsDeterministicAndKeepsStandingSpotsApart()
    {
        var doors = Enumerable.Range(0, 40).Select(i => Shop(100 + i * 6, shop: i % 2 == 0)).ToArray();
        var life = Life(SettlementClass.CityCentre, [Bench(130, 503), Bench(190, 503)]);
        var a = Plan(life, doors);
        var b = Plan(life, doors);
        Assert.Equal(a, b);
        var standing = a.Where(s => !s.Seated).ToList();
        for (int i = 0; i < standing.Count; i++)
            for (int j = i + 1; j < standing.Count; j++)
                if (standing[i].Group != standing[j].Group)
                    Assert.True(new Vector2(standing[i].At.X - standing[j].At.X, standing[i].At.Z - standing[j].At.Z).Length() >= 0.69f,
                        $"{standing[i].Kind} and {standing[j].Kind} on top of each other");
    }
}
