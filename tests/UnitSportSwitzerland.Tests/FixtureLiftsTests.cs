using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ski area (#3435, src/Terrain/Fixture/FixtureLifts.cs): every type of lift there is, each one whole and usable.</summary>
[Collection(FixtureWorld.Collection)]
public class FixtureLiftsTests
{
    private const double StartE = 2583250, StartN = 1113250;
    private static readonly FixtureLifts.Kind[] All = [.. FixtureLifts.Nursery, .. FixtureLifts.Main];

    [Fact]
    public void Every_type_of_lift_in_Switzerland_has_one()
    {
        // drag_lift: OpenStreetMap's word for one whose kind nobody noted
        var types = KnownLifts.All.Select(l => l.Type).Where(t => t != "drag_lift").Distinct();
        Assert.Empty(types.Except(All.Select(k => k.Type)));
    }

    [Fact]
    public void Every_way_a_lift_is_boarded_has_one()
    {
        Assert.Contains(All, k => k.Class == RoadClass.Chairlift && k.Detachable == false);
        Assert.Contains(All, k => k.Class == RoadClass.Chairlift && k.Detachable == true && k.Bubble);
        Assert.Contains(All, k => k.Type == "cable_car" && !k.Island && k.Only == null && k.Hall == null);
        Assert.Contains(All, k => k.Type == "cable_car" && k.Island);
        Assert.Contains(All, k => k.Type == "cable_car" && k.Only != null);
        Assert.Contains(All, k => k.Type == "cable_car" && k.Hall != null);
        Assert.Contains(All, k => k.Type == "cable_car" && k.Seats <= RopewayLine.SmallSeats && k.Hall != null);
        Assert.Contains(All, k => k.Type == "gondola" && k.Hall != null);
        Assert.Contains(All, k => k.Type == "chair_lift" && k.Hall != null);
        Assert.Contains(All, k => k.Passage > 0);
        Assert.Contains(All, k => k.TopHall != null);
        Assert.Contains(All, k => k.Middle);
        Assert.Contains(All, k => k.Class == RoadClass.Chairlift && k.Walled);
    }

    /// <summary>The lines as the game joins them from the tiles.</summary>
    private static async Task<(FixtureChunkSource Source, List<RopewayLine> Lines)> Lines()
    {
        var source = FixtureChunkSource.Create("lifts", StartE, StartN)!;
        var pieces = new List<RopewayJoin.Piece>();
        foreach (var id in source.Tiles)
            foreach (var seg in (await source.LoadRoadsAsync(id))!.Segments.Where(s => RoadFormat.IsAerial(s.Class)))
            {
                var pts = new double[seg.PointCount * 3];
                for (int i = 0; i < seg.PointCount; i++)
                {
                    var (e, n) = seg.Lv95(id, i);
                    (pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]) = (e, n, seg.Points[i * 3 + 1]);
                }
                pieces.Add(new RopewayJoin.Piece(seg.Class switch
                {
                    RoadClass.Chairlift => RopewayKind.Chair, RoadClass.SkiLift => RopewayKind.TBar, RoadClass.RopeTow => RopewayKind.RopeTow, _ => RopewayKind.Gondola,
                }, pts));
            }
        return (source, RopewayJoin.Join(pieces, info: KnownLifts.With(await source.LoadRopewayInfoAsync())));
    }

    [Fact]
    public async Task Each_is_one_line_with_its_own_details()
    {
        var (_, lines) = await Lines();
        Assert.Equal(All.Select(k => k.Name).Order(), lines.Select(l => l.Name).Order());
        foreach (var kind in All)
        {
            var line = lines.Single(l => l.Name == kind.Name);
            Assert.Equal(kind.Seats, line.Seats);
            Assert.Equal(kind.Type == "cable_car", line.Shuttle);
            Assert.False(line.Goods);
            Assert.True(line.Grounded(false) && line.Grounded(true), kind.Name);
            Assert.Equal(kind.Hall != null || kind.Walled, line.Closed(false));
            Assert.Equal(kind.TopHall != null || kind.Walled, line.Closed(true));
            Assert.Equal((kind.Island, kind.Only), (line.Island, line.Only));
            Assert.Equal(kind.Type == "cable_car" && kind.Seats <= RopewayLine.SmallSeats, line.Small);
            foreach (bool top in new[] { false, true })
            {
                if (top ? kind.TopHall == null : kind.Hall == null) continue;
                var plan = LiftStationPlan.Of(line, top);
                var (hall, need) = (plan.Hall!.Area, LiftHall.Needs(plan));
                Assert.True(hall.Right0 <= need.Right0 && hall.Up0 <= need.Up0 && hall.Right1 >= need.Right1 && hall.Up1 >= need.Up1, $"{kind.Name}: {hall} for {need}");
            }
            if (kind.Detachable is { } grip) Assert.Equal(grip, line.Detachable);
        }
    }

    [Fact]
    public async Task Every_building_stands_on_the_ground_there()
    {
        var source = FixtureChunkSource.Create("lifts", StartE, StartN)!;
        int seen = 0;
        foreach (var id in source.Tiles)
            foreach (var b in (await source.LoadBuildingsAsync(id))?.Buildings ?? [])
            {
                double x = 0, z = 0;
                for (int k = 0; k < b.Triangles.Length; k += 3) (x, z) = (x + b.Triangles[k], z + b.Triangles[k + 2]);
                int points = b.Triangles.Length / 3;
                double e = id.MinE + x / points, n = id.MaxN - z / points;
                Assert.Equal(source.GroundAt(e, n), b.MinY, 0.5);
                seen++;
            }
        // a hall is a room the station brings itself; what stands there as a building is the rest beside a passage and the walled ones
        Assert.Equal(All.Sum(k => (k.Passage > 0 ? 2 : 0) + (k.Walled ? 2 : 0)), seen);
    }

    [Fact]
    public async Task No_carrier_touches_the_ground_and_no_station_its_neighbour()
    {
        var (source, lines) = await Lines();
        foreach (var line in lines)
            for (float s = 0; s <= line.Length; s += 5)
            {
                var (e, n, _, _, _) = line.At(s);
                Assert.True(line.Rail(s) - line.Hang > source.GroundAt(e, n), $"{line.Name} at {s:F0} m: {line.Rail(s) - line.Hang - source.GroundAt(e, n):F2} m over the ground");
            }
        foreach (bool top in new[] { false, true })
        {
            var across = lines.Where(l => !top || l.Length > 300).Select(l => (l.Name, At: l.Point(0).E, LiftStationPlan.Of(l, top).Bounds)).OrderBy(l => l.At).ToList();
            foreach (var (a, b) in across.Zip(across.Skip(1)))
                Assert.True(a.At + a.Bounds.Right1 + 2 < b.At + b.Bounds.Right0, $"{a.Name} / {b.Name}, {(top ? "top" : "bottom")}");
        }
    }
}
