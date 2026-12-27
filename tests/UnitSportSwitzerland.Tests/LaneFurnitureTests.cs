using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// (#3009) The network stage's last step: a solid point prop whose foot stands on the final carriageway (a transition's widened
/// lanes, a plain piece, a junction core) moves out across the nearest kerb. Signs and poles that belong to a place across the
/// road keep their station; what repeats along the street may slide along it and, as the last resort, is dropped; what means
/// something is never dropped. Props on one spot move together.
/// </summary>
public sealed class LaneFurnitureTests
{
    private static RoadTransitionStrip S(StripKind kind, int id, float a, float b) => new() { Kind = kind, Id = id, Widths = [a, a, b, b] };

    // a 100 m street drawn east along z 0, 14 m wide with 12 cm kerbs; its piece's right (south, +z) gets a 3.5 m pocket from 40 m on (none before 39 m),
    // so the right kerb runs at 7 m and then at 10.5 m
    private static TileRewriter.CarriagewayIndex Street()
    {
        var segment = new RoadSegment
        {
            Class = RoadClass.Major, Width = 14f, Points = [0, 0, 0, 100, 0, 0],
            Attributes = new RoadAttributes { Left = new RoadSide { KerbCm = 12 }, Right = new RoadSide { KerbCm = 12 } },
        };
        var transition = new RoadTransition
        {
            Segment = segment, Stations = [0, 39, 40, 100], Centre = [0, 0, 0, 0], Anchor = 2,
            Strips = [S(StripKind.CarLane, 2, 3.5f, 3.5f), S(StripKind.CarLane, 1, 3.5f, 3.5f), S(StripKind.CarLane, 3, 3.5f, 3.5f),
                S(StripKind.CarLane, 4, 3.5f, 3.5f), S(StripKind.CarLane, 120, 0f, 3.5f)],
        };
        return new TileRewriter.CarriagewayIndex([segment], transitions: [transition]);
    }

    private static RoadPointProp Light(float x, float z) =>
        new(PointPropType.StreetFurniture, StreetPieces.LightSingle, PropFlags.Solid, x, 0.12f, z, 0, 9.1f);

    private static RoadPointProp Stop(float x, float z) => new(PointPropType.OtmSign, (byte)OtmSignKind.StopHereOnRed, PropFlags.Solid, x, 0.12f, z, 0, 2.5f);

    private static bool Nothing(double x, double z, double r, LaneFurniture.Role role) => false;

    [Fact]
    public void A_light_in_the_pocket_moves_out_past_its_kerb()
    {
        var road = Street();
        // placed 0.75 m behind the street's old kerb (7 m): 2.6 m into the pocket
        var props = new List<RoadPointProp> { Light(80, 7.75f) };
        var stats = new LaneFurniture.Stats();
        LaneFurniture.Clear([props], road, Nothing, stats);
        var p = Assert.Single(props);
        Assert.True(p.Z >= 10.5f + LaneFurniture.KerbClear, $"z {p.Z}");
        Assert.True(p.Z <= 10.5f + LaneFurniture.KerbClear + 0.5f, $"z {p.Z}");
        Assert.Equal(80f, p.X, 3);
        Assert.Equal(0.12f, p.Y, 3);   // on the sidewalk: the road's height and the kerb's
        Assert.Equal(1, stats.Moved);
    }

    [Fact]
    public void What_stands_clear_stays_where_it_is()
    {
        var road = Street();
        var props = new List<RoadPointProp> { Light(20, 7.75f), Light(80, 11.25f), Light(80, -7.75f) };
        var before = props.ToList();
        LaneFurniture.Clear([props], road, Nothing, new LaneFurniture.Stats());
        Assert.Equal(before, props);
    }

    [Fact]
    public void A_sign_of_a_place_keeps_its_station_and_is_kept_where_nothing_is_free()
    {
        var road = Street();
        var props = new List<RoadPointProp> { Stop(80, 7.75f) };
        var stats = new LaneFurniture.Stats();
        // everything behind the kerb is taken: the sign still goes out, to the first spot past the kerb, and is listed
        LaneFurniture.Clear([props], road, (x, z, r, role) => true, stats);
        var p = Assert.Single(props);
        Assert.Equal(80f, p.X, 3);
        Assert.True(p.Z >= 10.5f, $"z {p.Z}");
        Assert.Single(stats.KeptAt);
    }

    [Fact]
    public void A_light_slides_along_the_street_where_its_spot_is_taken_and_goes_as_the_last_resort()
    {
        var road = Street();
        var props = new List<RoadPointProp> { Light(80, 7.75f) };
        // a building behind the kerb from x 76 to 84
        LaneFurniture.Clear([props], road, (x, z, r, role) => x > 76 - r && x < 84 + r && z > 10, new LaneFurniture.Stats());
        var p = Assert.Single(props);
        Assert.True(p.X <= 76 || p.X >= 84, $"x {p.X}");
        Assert.True(p.Z >= 10.5f, $"z {p.Z}");

        var gone = new List<RoadPointProp> { Light(80, 7.75f) };
        var stats = new LaneFurniture.Stats();
        LaneFurniture.Clear([gone], road, (x, z, r, role) => true, stats);
        Assert.Empty(gone);
        Assert.Equal(1, stats.Dropped);
    }

    [Fact]
    public void Two_blades_on_one_pole_move_together()
    {
        var road = Street();
        var blade = (byte)OtmSignKind.StreetName;
        var props = new List<RoadPointProp>
        {
            new(PointPropType.OtmSign, blade, PropFlags.Solid, 80, 0.12f, 7.75f, 0, 3.1f),
            new(PointPropType.OtmSign, blade, PropFlags.None, 80, 0.12f, 7.75f, 1.57f, 3.35f),
        };
        LaneFurniture.Clear([props], road, Nothing, new LaneFurniture.Stats());
        Assert.Equal(2, props.Count);
        Assert.Equal(props[0].X, props[1].X);
        Assert.Equal(props[0].Z, props[1].Z);
        Assert.True(props[0].Z >= 10.5f);
    }

    [Fact]
    public void A_crossover_marking_stays_on_the_road()
    {
        var road = Street();
        var props = new List<RoadPointProp> { new(PointPropType.Pxo, 0, PropFlags.None, 80, 0, 7.75f, 0, 14) };
        var before = props.ToList();
        LaneFurniture.Clear([props], road, Nothing, new LaneFurniture.Stats());
        Assert.Equal(before, props);
    }

    [Fact]
    public void A_signal_pole_moves_sideways_with_its_heads_and_one_under_an_arm_stays()
    {
        var road = Street();
        var pole = new SignalPole(80, 0.12f, 7.75f, 0, 0, 0, SignalPoleFlags.Main);
        var armed = new SignalPole(60, 0.12f, 7.75f, 0, 0, 1, SignalPoleFlags.Main);
        var signal = new RoadSignal { Stops = [], Plan = new SignalPlan(), Poles = [pole, armed] };
        signal.Overheads.Add(new SignalOverhead { X = 60, Y = 0.12f, Z = 7.75f });
        var head = new RoadPointProp(PointPropType.OtmSign, (byte)OtmSignKind.NoRightTurnOnRed, PropFlags.OnSignalPole, 80, 2.6f, 7.75f, 0, 0.6f);
        var props = new List<RoadPointProp> { head };
        var stats = new LaneFurniture.Stats();
        LaneFurniture.ClearPoles([[signal]], [props], road, Nothing, stats);
        var moved = signal.Poles[0];
        Assert.Equal(80f, moved.X, 3);
        Assert.True(moved.Z >= 10.5f, $"z {moved.Z}");
        Assert.Equal(moved.Z, props[0].Z, 3);
        Assert.Equal(2.6f, props[0].Y, 3);
        Assert.Equal(armed, signal.Poles[1]);
        Assert.Single(stats.KeptAt);
    }

    // every point prop type decided: a new type fails here until someone says what it may do on the carriageway
    private static readonly Dictionary<PointPropType, (byte Variant, LaneFurniture.Role Role)[]> Decided = new()
    {
        [PointPropType.None] = [(0, LaneFurniture.Role.Keeps)],
        [PointPropType.YieldSign] = [(0, LaneFurniture.Role.Keeps)],
        [PointPropType.RoundaboutSign] = [(0, LaneFurniture.Role.Keeps)],
        [PointPropType.MainRoadSign] = [(0, LaneFurniture.Role.Keeps)],
        [PointPropType.ParkingSign] = [(0, LaneFurniture.Role.Repeats)],
        [PointPropType.TicketBarrier] = [(0, LaneFurniture.Role.Stays)],
        [PointPropType.TicketKiosk] = [(0, LaneFurniture.Role.Repeats)],
        [PointPropType.CartShelter] = [(0, LaneFurniture.Role.Repeats)],
        [PointPropType.CantonSign] = [(0, LaneFurniture.Role.Keeps)],
        [PointPropType.TramStop] = [(0, LaneFurniture.Role.Stays)],
        [PointPropType.BusStop] = [(0, LaneFurniture.Role.Keeps)],
        [PointPropType.StopFurniture] = [((byte)StopPiece.Bin, LaneFurniture.Role.Repeats), ((byte)StopPiece.Bench, LaneFurniture.Role.Keeps),
            ((byte)StopPiece.ShelterGlass, LaneFurniture.Role.Keeps), ((byte)StopPiece.BusPole, LaneFurniture.Role.Keeps)],
        [PointPropType.OtmSign] = [((byte)OtmSignKind.Stop, LaneFurniture.Role.Keeps), ((byte)OtmSignKind.StreetName, LaneFurniture.Role.Keeps),
            ((byte)OtmSignKind.StopHereOnRed, LaneFurniture.Role.Keeps), ((byte)OtmSignKind.DoNotEnter, LaneFurniture.Role.Keeps),
            ((byte)OtmSignKind.Guide400, LaneFurniture.Role.Keeps), (OtmSigns.SpeedBase + 6, LaneFurniture.Role.Repeats)],
        [PointPropType.Pxo] = [(0, LaneFurniture.Role.Stays)],
        [PointPropType.StreetFurniture] = [(StreetPieces.WoodPole, LaneFurniture.Role.Repeats), (StreetPieces.WoodPole | StreetPieces.Wired, LaneFurniture.Role.Repeats),
            (StreetPieces.WoodPoleLight, LaneFurniture.Role.Repeats), (StreetPieces.LightSingle, LaneFurniture.Role.Repeats),
            (StreetPieces.LightTwin, LaneFurniture.Role.Repeats), (StreetPieces.Hydrant, LaneFurniture.Role.Repeats),
            (StreetPieces.Bollard, LaneFurniture.Role.Repeats), (StreetPieces.BusStopPole, LaneFurniture.Role.Keeps), (99, LaneFurniture.Role.Keeps)],
    };

    [Fact]
    public void Every_point_prop_type_is_decided_and_what_nobody_named_keeps_its_station()
    {
        foreach (var type in Enum.GetValues<PointPropType>())
        {
            Assert.True(Decided.ContainsKey(type), $"{type}: decide what it may do on the carriageway (LaneFurniture.RoleOf) and add it here");
            foreach (var (variant, role) in Decided[type])
                Assert.True(role == LaneFurniture.RoleOf(new RoadPointProp(type, variant, PropFlags.Solid, 0, 0, 0, 0, 1)), $"{type}:{variant} should be {role}");
        }
        // anything mounted on a signal pole follows its pole
        Assert.Equal(LaneFurniture.Role.Stays, LaneFurniture.RoleOf(new RoadPointProp(PointPropType.OtmSign, 0, PropFlags.OnSignalPole, 0, 0, 0, 0, 1)));
        // a kind nobody named is never dropped: with everything taken it is kept, past the kerb
        var road = Street();
        var props = new List<RoadPointProp> { new((PointPropType)200, 0, PropFlags.Solid, 80, 0.12f, 7.75f, 0, 2) };
        var stats = new LaneFurniture.Stats();
        LaneFurniture.Clear([props], road, (x, z, r, role) => true, stats);
        Assert.Single(props);
        Assert.Equal(0, stats.Dropped);
    }

    [Fact]
    public void Props_on_one_spot_keep_their_heights_above_the_foot_when_they_move()
    {
        var road = Street();
        // a sign at the foot and its plaque 1.9 m up on the same post
        var props = new List<RoadPointProp>
        {
            new(PointPropType.OtmSign, (byte)OtmSignKind.Stop, PropFlags.Solid, 80, 0f, 7.75f, 0, 2.5f),
            new(PointPropType.OtmSign, (byte)OtmSignKind.StopAllWay, PropFlags.Solid, 80, 1.9f, 7.75f, 0, 0.4f),
        };
        LaneFurniture.Clear([props], road, Nothing, new LaneFurniture.Stats());
        Assert.True(props[0].Z >= 10.5f, $"z {props[0].Z}");
        Assert.Equal(props[0].Z, props[1].Z, 3);
        Assert.Equal(0.12f, props[0].Y, 3);           // the foot onto the sidewalk: the road's height and the kerb's
        Assert.Equal(1.9f + 0.12f, props[1].Y, 3);    // the plaque by the same
    }

    [Fact]
    public void What_stands_on_raised_ground_over_the_road_stays_and_a_pole_in_the_median_by_design_too()
    {
        // a sidewalk corner and a refuge island drawn over the pocket: their props stand on ground; a flush mini disc is no ground
        static RoadAreaProp Patch(AreaPropType type, byte variant, float x0, float z0, float x1, float z1) => new()
        {
            Type = type, Variant = variant, Flags = PropFlags.Solid, Height = 0.12f,
            Vertices = [x0, 0.12f, z0, x1, 0.12f, z0, x1, 0.12f, z1, x0, 0.12f, z1], Indices = [0, 1, 2, 0, 2, 3],
        };
        var segment = new RoadSegment
        {
            Class = RoadClass.Major, Width = 14f, Points = [0, 0, 0, 100, 0, 0],
            Attributes = new RoadAttributes { Left = new RoadSide { KerbCm = 12 }, Right = new RoadSide { KerbCm = 12 } },
        };
        var road = new TileRewriter.CarriagewayIndex([segment], ground:
            [Patch(AreaPropType.Sidewalk, 0, 78, 4, 82, 8), Patch(AreaPropType.Island, 2, 48, -1, 52, 1), Patch(AreaPropType.Island, 1, 18, -1, 22, 1)]);
        var props = new List<RoadPointProp> { Light(80, 6f), Light(50, 0f), Light(20, 0f) };
        LaneFurniture.Clear([props], road, Nothing, new LaneFurniture.Stats());
        Assert.Equal(Light(80, 6f), props[0]);
        Assert.Equal(Light(50, 0f), props[1]);
        Assert.NotEqual(Light(20, 0f), props[2]);   // the mini disc is driven over: the light goes

        var second = new SignalPole(30, 0.12f, 0f, 0, 0, 0, SignalPoleFlags.Second);
        var signal = new RoadSignal { Stops = [], Plan = new SignalPlan(), Poles = [second] };
        LaneFurniture.ClearPoles([[signal]], [props], road, Nothing, new LaneFurniture.Stats());
        Assert.Equal(second, signal.Poles[0]);
    }

    [Fact]
    public void A_bike_lane_is_inside_the_width_so_a_pole_behind_the_kerb_stays()
    {
        // a 6 m street with 1.25 m bike lanes painted inside it (BikeKind.Lane): its kerb is at 3 m, as SegmentSections builds it
        var bikes = new RoadSide { KerbCm = 12, Bike = BikeKind.Lane, BikeDm = 12 };
        var segment = new RoadSegment
        {
            Class = RoadClass.Road, Width = 6f, Points = [0, 0, 0, 100, 0, 0],
            Attributes = new RoadAttributes { Left = bikes, Right = bikes },
        };
        var road = new TileRewriter.CarriagewayIndex([segment]);
        var props = new List<RoadPointProp> { Light(50, 3.5f), Light(50, 2.5f) };
        LaneFurniture.Clear([props], road, Nothing, new LaneFurniture.Stats());
        Assert.Equal(Light(50, 3.5f), props[0]);
        Assert.True(props[1].Z >= 3f + LaneFurniture.KerbClear, $"z {props[1].Z}");   // in the bike lane: out past the kerb
    }

    [Fact]
    public void Back_to_back_plates_move_together_the_one_that_is_not_solid_too()
    {
        // the ramps' ONE WAY pair: 12 cm apart on one post, only the first solid
        var road = Street();
        var props = new List<RoadPointProp>
        {
            new(PointPropType.OtmSign, (byte)OtmSignKind.OneWayRight, PropFlags.Solid, 80, 0.12f, 7.69f, 0, 2.5f),
            new(PointPropType.OtmSign, (byte)OtmSignKind.OneWayLeft, PropFlags.None, 80, 0.12f, 7.81f, (float)Math.PI, 2.5f),
        };
        LaneFurniture.Clear([props], road, Nothing, new LaneFurniture.Stats());
        Assert.True(props[0].Z >= 10.5f, $"z {props[0].Z}");
        Assert.Equal(props[0].Z + 0.12f, props[1].Z, 3);   // still back to back
        Assert.Equal(props[0].X, props[1].X, 3);
    }

    [Fact]
    public void What_keeps_its_meaning_with_a_road_close_behind_its_kerb_goes_past_that_road_rather_than_stay_in_the_lane()
    {
        // a 7 m street with a 7 m service road 0.8 m behind its south kerb: nothing within the usual 3 m past the kerb is clear
        var kerb = new RoadSide { KerbCm = 12 };
        RoadSegment Piece(float z) => new()
        {
            Class = RoadClass.Road, Width = 7f, Points = [0, 0, z, 100, 0, z],
            Attributes = new RoadAttributes { Left = kerb, Right = kerb },
        };
        var road = new TileRewriter.CarriagewayIndex([Piece(0), Piece(7.8f)]);
        var props = new List<RoadPointProp> { Stop(50, 3f) };
        var stats = new LaneFurniture.Stats();
        LaneFurniture.Clear([props], road, Nothing, stats);
        Assert.True(road.Find(props[0].X, props[0].Z).Depth <= 0, $"z {props[0].Z}");
        Assert.True(props[0].Z > 11.3f || props[0].Z < -3.5f, $"z {props[0].Z}");   // past the service road (or across the street), off both
        Assert.Single(stats.KeptAt);   // listed: it found no free spot
    }
}
