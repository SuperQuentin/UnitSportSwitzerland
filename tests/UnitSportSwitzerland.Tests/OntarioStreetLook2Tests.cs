using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Ontario's street look in London (#2242, P6a-2 of #2183): the tile's street names and the blades naming them, the placed
/// furniture's pieces, the OTM's 0.6 m ladder bars, one-way crossovers, and boulevards in the street section.
/// </summary>
public class OntarioStreetLook2Tests
{
    [Fact]
    public void Street_names_round_trip_and_blades_point_into_them()
    {
        var tile = new RoadTile { Id = new TileId(2500, 1123), Segments = new() };
        tile.Names.AddRange(["Richmond St", "King St", "Rue de l'Église"]);
        var flags = OtmSigns.Named(PropFlags.Solid, 2);
        Assert.True((flags & PropFlags.Solid) != 0);
        Assert.Equal(2, OtmSigns.NameIndex(flags));
        Assert.Null(OtmSigns.NameIndex(PropFlags.Solid));
        var blade = new RoadPointProp(PointPropType.OtmSign, (byte)OtmSignKind.StreetName, flags, 1, 2, 3, 0f, 3f);
        tile.PointProps.Add(blade);
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        ms.Position = 0;
        var back = RoadCodec.Decode(ms);
        Assert.Equal(tile.Names, back.Names);
        Assert.Equal("Rue de l'Église", OtmSigns.NameOf(back, Assert.Single(back.PointProps)));
    }

    [Fact]
    public void A_tile_without_names_writes_no_name_section()
    {
        var tile = new RoadTile { Id = new TileId(2500, 1123), Segments = new() };
        using var a = new MemoryStream();
        RoadCodec.Encode(tile, a);
        Assert.DoesNotContain("STNM"u8.ToArray(), Windows(a.ToArray(), 4));
        a.Position = 0;
        Assert.Empty(RoadCodec.Decode(a).Names);
    }

    private static IEnumerable<byte[]> Windows(byte[] b, int n)
    {
        for (int i = 0; i + n <= b.Length; i++) yield return b[i..(i + n)];
    }

    [Fact]
    public void Furniture_pieces_carry_their_wire_bit()
    {
        byte v = (byte)(StreetPieces.WoodPoleLight | StreetPieces.Wired);
        Assert.Equal(StreetPieces.WoodPoleLight, StreetPieces.Piece(v));
        Assert.True(StreetPieces.IsWoodPole(v));
        Assert.True(StreetPieces.IsWired(v));
        Assert.False(StreetPieces.IsWoodPole(StreetPieces.Hydrant));
        Assert.False(StreetPieces.IsWired(StreetPieces.WoodPole));
    }

    [Fact]
    public void Ladder_bars_follow_the_marking_rules()
    {
        // SSV Art. 77: 0.5 / 0.5 m; OTM Book 15 s. 6.2.4.5 Fig. 12: 0.6 / 0.6 m
        Assert.Equal((0.5f, 0.5f), (MarkingRules.Swiss.CrossingBar, MarkingRules.Swiss.CrossingGap));
        Assert.Equal((0.6f, 0.6f), (MarkingRules.Ontario.CrossingBar, MarkingRules.Ontario.CrossingGap));
    }

    [Fact]
    public void A_one_way_crossover_gets_one_full_width_yield_line_and_two_signs()
    {
        // a 10 m one-way road running east (+x: the prop's road direction at heading 0)
        var pxo = new RoadPointProp(PointPropType.Pxo, PxoVariant.TypeD | PxoVariant.OneWayAlong, PropFlags.None, 100, 5, 200, 0f, 10f);
        Assert.True(PxoVariant.IsOneWay(pxo.Variant));
        Assert.True(PxoVariant.Carries(pxo.Variant, 1));
        Assert.False(PxoVariant.Carries(pxo.Variant, -1));
        var t = Assert.Single(PxoMarkings.YieldLines(pxo));
        // west of the crossing (the drivers arrive from there), across both halves of the road
        Assert.True(t.Vertices[0] < 100);
        Assert.True(Math.Sign(t.Vertices[2] - 200) != Math.Sign(t.Vertices[^1] - 200));
        Assert.Equal(2, PxoMarkings.Signs(pxo).Count);
        // two-way: both, as before
        Assert.Equal(2, PxoMarkings.YieldLines(pxo with { Variant = PxoVariant.TypeD }).Count);
    }

    [Fact]
    public void Overhead_signs_only_for_level_1_and_type_B()
    {
        Assert.True(PxoVariant.HasOverhead(PxoVariant.TypeA | PxoVariant.Beacons));
        Assert.True(PxoVariant.HasOverhead(PxoVariant.TypeB | PxoVariant.Beacons));
        Assert.False(PxoVariant.HasOverhead(PxoVariant.TypeC | PxoVariant.Beacons));
        Assert.False(PxoVariant.HasOverhead(PxoVariant.TypeD));
        Assert.Equal((0.60f, 0.75f), OtmSigns.Plate((byte)OtmSignKind.PxoNoPassing));
    }

    [Fact]
    public void A_boulevard_is_grass_at_the_sidewalk_height_before_the_sidewalk()
    {
        var side = new RoadSide(SidewalkDm: 15, KerbCm: 12, VergeDm: 20);
        var p = RoadStreetSection.For(side)!;
        Assert.Equal(3.5f, p.Width, 3);
        Assert.Contains(StreetSurface.Verge, p.Surface);
        Assert.Equal(StreetSurface.Sidewalk, p.Surface[^1]);
        // no sidewalk or no kerb: no boulevard drawn (as before)
        Assert.DoesNotContain(StreetSurface.Verge, RoadStreetSection.For(side with { KerbCm = 0 })!.Surface);
    }

    /// <summary>
    /// #2440: a name-blade pole at the corner of a narrow street and a wide cross street stands clear of both carriageways; the
    /// old fixed 1.6 m out along the narrow street left it in the wide one's lanes.
    /// </summary>
    [Theory]
    [InlineData(90)]
    [InlineData(60)]
    [InlineData(120)]
    public void A_name_blade_stands_clear_of_a_wide_cross_street(double angleDeg)
    {
        // street a (7 m) leaves the junction at the origin northward (-z); street b (20 m) leaves it at angleDeg from a
        double r = angleDeg * Math.PI / 180;
        (double X, double Z) ua = (0, -1), ub = (Math.Sin(r), -Math.Cos(r));
        const double halfA = 3.5, halfB = 10, furnitureOut = 0.6;
        var c = TileRewriter.NameBladeCorner(0, 0, ua.X, ua.Z, 0, 0, ub.X, ub.Z, halfA, halfB);
        Assert.NotNull(c);
        var (x, z, _, _) = c.Value;
        // off a's line past its half, off b's line past its half
        Assert.True(Math.Abs(ua.X * z - ua.Z * x) >= halfA + furnitureOut, $"{x:0.0},{z:0.0} in street a");
        Assert.True(Math.Abs(ub.X * z - ub.Z * x) >= halfB + furnitureOut, $"{x:0.0},{z:0.0} in street b");
        // on b's side of a (b leaves eastward), and out along a, not back across the junction
        Assert.True(x > 0 && z < 0, $"{x:0.0},{z:0.0}");
        // straight on: no corner
        Assert.Null(TileRewriter.NameBladeCorner(0, 0, 0, -1, 0, 0, 0, 1, halfA, halfB));
    }

    /// <summary>
    /// The user's Ontario heads (#2242): an approach's two heads over the road from #2246's <see cref="SignalPlan.HeadsOf"/>, the left
    /// arrow a 4th section under the left head's ball lit only amber or green, no car head on a pole; a BRT approach's own 3-section
    /// left-arrow head and its transit pair.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ontario_heads_two_per_approach_with_a_fourth_arrow_section(bool brt)
    {
        const double D = 0.06;
        List<SignalArm> arms = brt
            ?
            [
                new(D, true, false, LeftPocket: true, Pedestrians: true, CrossingM: 10, ThroughLanes: 2, BusMoves: SignalMoves.Through, BusSide: -1),
                new(-D, false, true, Pedestrians: true, CrossingM: 10),
                new(Math.PI / 2, true, true, Pedestrians: true, CrossingM: 10, ThroughLanes: 1),
                new(Math.PI + D, true, false, LeftPocket: true, Pedestrians: true, CrossingM: 10, ThroughLanes: 2, BusMoves: SignalMoves.Through, BusSide: -1),
                new(Math.PI - D, false, true, Pedestrians: true, CrossingM: 10),
                new(-Math.PI / 2, true, true, Pedestrians: true, CrossingM: 10, ThroughLanes: 1),
            ]
            : Enumerable.Range(0, 4).Select(i => new SignalArm(i * Math.PI / 2, true, true, LeftPocket: true, Pedestrians: true,
                SpeedKmh: 60, CrossingM: 14, ThroughLanes: 2)).ToList();
        var plan = SignalPlan.Build(arms, seed: 5, timing: SignalTiming.Ontario);
        plan.FarSide = true;
        var shared = plan.HeadsOf(0);
        List<OverheadHead> heads = [new(3f, NaHeadKind.RightHead), new(6f, NaHeadKind.LeftHead)];
        if (brt) heads.AddRange([new(9f, NaHeadKind.OwnLeft), new(11.6f, NaHeadKind.Transit), new(12.4f, NaHeadKind.Transit)]);
        var tile = new RoadTile
        {
            Id = new TileId(2500, 1117),
            Segments = [],
            Signals = [new RoadSignal { X = 500, Y = 400, Z = 500, Stops = new float[3 * arms.Count], Plan = plan,
                Poles = [new SignalPole(505, 400, 512, 0f, (float)(Math.PI / 2), 0, SignalPoleFlags.Main | SignalPoleFlags.Pedestrian)],
                Overheads = { new SignalOverhead { Kind = OverheadKind.MastArm, Arm = 0, X = 505, Y = 400, Z = 512, EndX = 518, EndY = 400, EndZ = 512,
                    Bottom = 405, Heads = heads } } }],
        };
        var lenses = UnitSport.Terrain.SignalBuilder.BuildLamps(tile)!.Lenses;
        // the two ball heads: three lenses each, round
        var balls = lenses.Where(l => l.Group == shared.Ball).ToList();
        Assert.Equal(6, balls.Count);
        Assert.All(balls, l => Assert.Equal(UnitSport.Terrain.SignalBuilder.Shape.Circle, l.Shape));
        // no car head on the pole: every car lens hangs on the arm, 5 m up
        Assert.All(lenses.Where(l => l.Shape != UnitSport.Terrain.SignalBuilder.Shape.Square), l => Assert.True(l.Transform.Origin.Y > 405));
        if (!brt)
        {
            // the left arrow: one section, amber and green only, under the left head's ball (+X is the driver's left here)
            Assert.True(shared.LeftArrow >= 0);
            var arrow = lenses.Where(l => l.Group == shared.LeftArrow).ToList();
            Assert.Equal([UnitSport.Terrain.SignalBuilder.Role.Amber, UnitSport.Terrain.SignalBuilder.Role.Green], arrow.Select(l => l.Role).ToArray());
            Assert.All(arrow, l => Assert.Equal(UnitSport.Terrain.SignalBuilder.Shape.LeftArrow, l.Shape));
            float lowestBall = balls.Where(l => l.Transform.Origin.X > 510).Min(l => l.Transform.Origin.Y);
            Assert.All(arrow, l => Assert.True(l.Transform.Origin.Y < lowestBall && l.Transform.Origin.X > 510));
            return;
        }
        // BRT: a full left-arrow head of its own (red, amber, green arrows), no shared arrow; the bus lane's pair on its transit group
        Assert.True(shared.OwnLeft >= 0);
        Assert.Equal(-1, shared.LeftArrow);
        var own = lenses.Where(l => l.Group == shared.OwnLeft).ToList();
        Assert.Equal(3, own.Count);
        Assert.All(own, l => Assert.Equal(UnitSport.Terrain.SignalBuilder.Shape.LeftArrow, l.Shape));
        Assert.Equal(6, lenses.Count(l => l.Group == shared.Transit[0]));
    }
}
