using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.TestRegion;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Bus lanes at the test region's lights (#1107 phase 2, step D; <c>bus-lanes</c>): J23, a 2+2 artery arriving with a kerb bus
/// lane (OSM lanes=5, lanes:forward=3 counting it, its turn:lanes entry last) across a 10 m road in the Vaud tile; J24, a one-way
/// out with a contraflow bus lane in. Built from the design JSON's <c>busLeft</c>/<c>busRight</c> (overlay v6).
/// </summary>
public class TestRegionBusLaneTests(SignalTestRegionFixture region) : IClassFixture<SignalTestRegionFixture>
{
    private (RoadTile Tile, int Index, RoadSignal Signal, TileId Home) SignalOf(string id)
    {
        var j = region.Junction(id);
        var tile = region.Tile(j.E, j.N);
        var home = TileId.FromLv95(j.E, j.N);
        float x = (float)(j.E - home.MinE), z = (float)(home.MaxN - j.N);
        int index = Enumerable.Range(0, tile.Signals.Count).MinBy(i => MathF.Abs(tile.Signals[i].X - x) + MathF.Abs(tile.Signals[i].Z - z));
        Assert.True(MathF.Abs(tile.Signals[index].X - x) < 8 && MathF.Abs(tile.Signals[index].Z - z) < 8, $"{id}: no lights at its centre");
        return (tile, index, tile.Signals[index], home);
    }

    /// <summary>The plan arm whose outward heading points west (J23's artery from the west).</summary>
    private static int WestArm(SignalPlan plan) => Enumerable.Range(0, plan.Arms.Count).MinBy(k => Math.Cos(plan.Arms[k].Heading));

    private static float Ahead(SignalPlan plan, float s, float t) => ((s - t) % plan.Cycle + plan.Cycle) % plan.Cycle;

    private static List<float> Starts(SignalPlan plan, int g)
    {
        var v = plan.Groups[g].Intervals;
        return v.Where((iv, k) => iv.Aspect == SignalAspect.Green && !(k == 0 && iv.From < 1e-3f && v[^1].Aspect == SignalAspect.Green))
            .Select(iv => iv.From).ToList();
    }

    [Fact]
    public void J23s_kerb_bus_lane_gets_a_transit_group_per_move_leading_the_cars_turning_across_it()
    {
        var j = region.Junction("J23");
        Assert.Equal("VD", SignalTestRegion.CantonAt(j.E, j.N));
        var (_, _, signal, _) = SignalOf("J23");
        var plan = signal.Plan;
        Assert.Empty(plan.Validate());
        Assert.True(plan.TramTHead, "Romandy's T heads draw the buses' groups too");
        int west = WestArm(plan);
        var buses = Enumerable.Range(0, plan.Groups.Count).Where(g => plan.Groups[g] is { Kind: SignalGroupKind.Transit, Bus: true }).ToList();
        // one per move of the kerb lane, through and right apart, on the artery's arm alone, kerbside of the cars
        Assert.All(buses, g => Assert.Equal(west, plan.Groups[g].Arm));
        Assert.Equal([SignalMoves.Through, SignalMoves.Right], buses.Select(g => plan.Groups[g].Moves).Order());
        Assert.All(buses, g => Assert.True(plan.Groups[g] is { IsTram: false, TransitSide: 1 }));
        Assert.All(buses, g => Assert.Contains(plan.Groups[g].Intervals, iv => iv.Aspect == SignalAspect.Green));
        // the cars beside it turning right across it: a group that starts after the buses' by the riders' 3 s (the trams' lead)
        int car = plan.Groups.FindIndex(g => g.Kind == SignalGroupKind.Car && g.Arm == west && (g.Moves & SignalMoves.Right) != 0);
        Assert.True(car >= 0, "the artery's cars turning right");
        foreach (int g in buses)
            Assert.All(Starts(plan, car), s => Assert.Contains(Starts(plan, g), t => Ahead(plan, s, t) >= SignalPlan.BikeLead - 0.05f && Ahead(plan, s, t) < 6f));
    }

    [Fact]
    public void J23s_bus_lane_is_on_its_lane_record_at_the_kerb_with_its_paths_pole_and_stop_line()
    {
        var (tile, index, signal, _) = SignalOf("J23");
        var plan = signal.Plan;
        int west = WestArm(plan);
        // LANE: the cars L | TR, then the bus lane at the kerb (right of every car lane; a bike lane may lie outside it)
        var record = tile.Approaches.Single(a => a.Signal == index && a.SignalArm == west);
        Assert.Equal("L|TR", string.Join("|", record.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).Select(l => Section.MovesName(l.Moves))));
        var bus = Assert.Single(record.Lanes, l => l.Kind == ApproachLaneKind.Bus);
        Assert.Equal(SignalMoves.Through | SignalMoves.Right, bus.Moves);
        Assert.All(record.Lanes.Where(l => l.Kind == ApproachLaneKind.Car), l => Assert.True(l.Offset < bus.Offset - 2, $"car lane at {l.Offset:F2} not left of the bus lane at {bus.Offset:F2}"));
        Assert.Equal(bus, record.Lanes.Last(l => l.Kind != ApproachLaneKind.Bike));
        // JPTH: a bus path per move, each on its move's bus group
        var paths = tile.JunctionPaths.Where(p => p.Kind == JunctionPathKind.Bus && p.Signal == index).ToList();
        Assert.Equal([SignalMoves.Through, SignalMoves.Right], paths.Select(p => p.Move).Order());
        Assert.All(paths, p => Assert.True(plan.Groups[p.Group] is { Kind: SignalGroupKind.Transit, Bus: true } g && g.Arm == west && g.Moves == p.Move));
        // its heads on the arm's main pole, right of the lane (a kerb lane: no pole of its own). (The record's point is the cars'
        // line middle; its offsets are from the street's own first arriving lane: the bus lane lies its offset less the cars' middle
        // right of the point.)
        double inE = -Math.Cos(record.Heading), inN = -Math.Sin(record.Heading);
        double Lateral(double x, double z) => (x - record.X) * inN - (-(z - record.Z)) * inE;   // right of the arriving driver, m
        double Along(double x, double z) => (x - record.X) * inE + (-(z - record.Z)) * inN;
        var cars = record.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).Select(l => l.Offset).ToList();
        double busAt = bus.Offset - (cars.Min() + cars.Max()) * 0.5;
        var main = signal.Poles.Where(p => p.Arm == west && (p.Flags & SignalPoleFlags.Main) != 0).ToList();
        Assert.Contains(main, p => (p.Flags & SignalPoleFlags.Transit) != 0 && Lateral(p.X, p.Z) > busAt + 1.0);
        // its stop line: a bar of its own across the bus lane, level with the cars'
        var bars = tile.Paint.Where(p => p.Type == PaintType.StopLine).Where(p =>
        {
            double x = (p.Vertices[0] + p.Vertices[3]) / 2.0, z = (p.Vertices[2] + p.Vertices[5]) / 2.0;
            return Math.Abs(Along(x, z)) < 0.3 && Math.Abs(Lateral(x, z) - busAt) < 0.3;
        }).ToList();
        Assert.Single(bars);
        var bar = bars[0];
        double length = Math.Sqrt(Math.Pow(bar.Vertices[3] - bar.Vertices[0], 2) + Math.Pow(bar.Vertices[5] - bar.Vertices[2], 2));
        Assert.InRange(length, 2.5, 3.1);
    }

    [Fact]
    public void J24s_contraflow_bus_lane_gets_its_groups_on_a_pole_of_its_own_on_an_arm_with_no_car_approach()
    {
        var (tile, index, signal, _) = SignalOf("J24");
        var plan = signal.Plan;
        Assert.Empty(plan.Validate());
        int east = Enumerable.Range(0, plan.Arms.Count).MaxBy(k => Math.Cos(plan.Arms[k].Heading));
        Assert.False(plan.Arms[east].In, "the one-way out is no car approach");
        var buses = plan.Groups.Where(g => g is { Kind: SignalGroupKind.Transit, Bus: true }).ToList();
        Assert.NotEmpty(buses);
        Assert.All(buses, g => Assert.Equal(east, g.Arm));
        Assert.Contains(buses, g => g.Moves == SignalMoves.Through);
        Assert.DoesNotContain(tile.Approaches, a => a.Signal == index && a.SignalArm == east);
        Assert.Contains(signal.Poles, p => p.Arm == east && (p.Flags & SignalPoleFlags.Transit) != 0 && (p.Flags & SignalPoleFlags.Main) == 0);
        var paths = tile.JunctionPaths.Where(p => p.Kind == JunctionPathKind.Bus && p.Signal == index).ToList();
        Assert.Equal(buses.Count, paths.Count);
        Assert.All(paths, p => Assert.True(plan.Groups[p.Group] is { Bus: true } g && g.Arm == east && g.Moves == p.Move));
    }
}
