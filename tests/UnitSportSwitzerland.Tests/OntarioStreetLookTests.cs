using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Ontario's street look (#2223, P6a of #2183): far-side signals survive the road file, the marking rules (OTM Book 11) leave
/// Swiss paint alone and change Ontario's, and the Swiss junction signs map onto Ontario's (OTM Book 5).
/// </summary>
public class OntarioStreetLookTests
{
    private const SignalMoves T = SignalMoves.Through, L = SignalMoves.Left, R = SignalMoves.Right;

    [Fact]
    public void Far_side_signals_round_trip_through_the_road_file()
    {
        var plan = SignalPlan.Build(
        [
            new SignalArm(0, true, true), new SignalArm(Math.PI / 2, true, true),
            new SignalArm(Math.PI, true, true), new SignalArm(-Math.PI / 2, true, true),
        ], 1, pedestrianAmber: false);
        plan.FarSide = true;
        plan.PoleColour = SignalPoleColour.Galvanised;
        var signal = new RoadSignal { Stops = new float[12], Plan = plan };
        signal.Poles.Add(new SignalPole(1, 2, 3, 0.5f, 1.2f, 0, SignalPoleFlags.Main | SignalPoleFlags.Pedestrian));
        signal.Overheads.Add(new SignalOverhead
        {
            Kind = OverheadKind.MastArm, Arm = 0, X = 1, Y = 2, Z = 3, EndX = 11, EndY = 2, EndZ = 3, Bottom = 7, Heading = 0.5f,
            Heads = [new(3.2f, T | R), new(6.5f, T), new(9.6f, L)],
        });
        var tile = new RoadTile { Id = new TileId(2500, 1123), Segments = new() };
        tile.Signals.Add(signal);
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        ms.Position = 0;
        var back = Assert.Single(RoadCodec.Decode(ms).Signals);
        Assert.True(back.Plan.FarSide);
        Assert.Equal(SignalPoleColour.Galvanised, back.Plan.PoleColour);
        Assert.False(back.Plan.PedestrianAmber);
        var o = Assert.Single(back.Overheads);
        Assert.Equal(OverheadKind.MastArm, o.Kind);
        Assert.Equal(signal.Overheads[0].Heads, o.Heads);
    }

    [Fact]
    public void Swiss_plans_read_back_near_side()
    {
        var plan = SignalPlan.Build([new SignalArm(0, true, true), new SignalArm(Math.PI, true, true), new SignalArm(Math.PI / 2, true, true)], 1, true);
        var tile = new RoadTile { Id = new TileId(2500, 1123), Segments = new() };
        tile.Signals.Add(new RoadSignal { Stops = new float[12], Plan = plan });
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        ms.Position = 0;
        Assert.False(Assert.Single(RoadCodec.Decode(ms).Signals).Plan.FarSide);
    }

    [Fact]
    public void Marking_rules_follow_the_profile()
    {
        Assert.Same(MarkingRules.Swiss, MarkingRules.Of(RulesProfile.Switzerland.Markings));
        Assert.Same(MarkingRules.Ontario, MarkingRules.Of(RulesProfile.Ontario.Markings));
        Assert.Same(MarkingRules.Swiss, MarkingRules.For(null));
        // OTM Book 11: 10 cm lines, a double yellow 10 cm apart, 3/9 m dashes outside towns
        var on = MarkingRules.Ontario;
        Assert.Equal(0.10f, on.LineWidth);
        Assert.Equal(PaintType.YellowSolid, on.CentreType(true));
        Assert.Equal(PaintType.YellowDashed, on.CentreType(false));
        Assert.Equal([-0.10f, 0.10f], on.CentreOffsets(true));
        Assert.Equal([0f], on.CentreOffsets(false));
        Assert.Equal((3f, 9f), on.Broken(urban: false));
        Assert.Equal((3f, 6f), on.Broken(urban: true));
        // the Swiss: one white centre line
        Assert.Equal(PaintType.WhiteSolid, MarkingRules.Swiss.CentreType(true));
        Assert.Equal([0f], MarkingRules.Swiss.CentreOffsets(true));
    }

    [Fact]
    public void Swiss_finish_changes_nothing_and_Ontario_recolours_ladders_and_stops()
    {
        RoadPaint Zebra() => new()
        {
            Shape = PaintShape.Triangles, Type = PaintType.YellowSolid, Rgba = PaintEmitter.Yellow,
            // two bars: (a0,l0) (a1,l0) (a1,l1) (a0,l1)
            Vertices = [0, 0, 0, 0, 0, 3, 0.5f, 0, 3, 0.5f, 0, 0, 1, 0, 0, 1, 0, 3, 1.5f, 0, 3, 1.5f, 0, 0],
            Indices = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7],
        };
        RoadPaint Teeth() => new() { Shape = PaintShape.Polyline, Type = PaintType.SharkTooth, Rgba = PaintEmitter.White, Width = 0.5f, Vertices = [0, 0, 0, 4, 0, 0] };
        RoadPaint Bike() => new() { Shape = PaintShape.Polyline, Type = PaintType.YellowSolid, Rgba = PaintEmitter.Yellow, Width = 0.15f, Vertices = [0, 0, 0, 0, 0, 10] };

        var swiss = new List<RoadPaint> { Zebra(), Teeth(), Bike() };
        var before = swiss.ToList();
        MarkingRules.Swiss.Finish(swiss);
        Assert.Equal(before, swiss);   // the same objects, nothing added

        var ontario = new List<RoadPaint> { Zebra(), Teeth(), Bike() };
        MarkingRules.Ontario.Finish(ontario);
        Assert.All(ontario, p => Assert.NotEqual(PaintEmitter.Yellow, p.Rgba));
        Assert.Equal(PaintType.StopLine, ontario[1].Type);   // the STOP's bar for the give-way teeth
        Assert.Equal(0.45f, ontario[1].Width);
        // the ladder's two transverse lines, through every bar's corners
        var sides = ontario.Skip(3).ToList();
        Assert.Equal(2, sides.Count);
        Assert.All(sides, s => Assert.Equal(12, s.Vertices.Length));
    }

    [Fact]
    public void Swiss_junction_signs_map_onto_Ontario_signs()
    {
        Assert.Equal((PointPropType.YieldSign, (byte)0), OtmSigns.Translate(PointPropType.YieldSign, 0, SignSet.SwissSsv));
        Assert.Equal((PointPropType.OtmSign, (byte)OtmSignKind.Stop), OtmSigns.Translate(PointPropType.YieldSign, 1, SignSet.OntarioOtm));
        Assert.Null(OtmSigns.Translate(PointPropType.MainRoadSign, 0, SignSet.OntarioOtm));
        Assert.Equal((PointPropType.ParkingSign, (byte)0), OtmSigns.Translate(PointPropType.ParkingSign, 0, SignSet.OntarioOtm));
    }

    [Fact]
    public void Speed_signs_carry_their_speed()
    {
        Assert.Equal(50, OtmSigns.SpeedOf(OtmSigns.Speed(50)));
        Assert.Equal(80, OtmSigns.SpeedOf(OtmSigns.Speed(78)));
        Assert.Null(OtmSigns.SpeedOf((byte)OtmSignKind.Stop));
        Assert.Null(OtmSigns.KindOf(OtmSigns.Speed(50)));
        Assert.Equal(OtmSigns.LowerEdge + OtmSigns.StopSide + OtmSigns.AllWayGap + OtmSigns.AllWayHeight,
            OtmSigns.Height((byte)OtmSignKind.StopAllWay), 4);
    }
}
