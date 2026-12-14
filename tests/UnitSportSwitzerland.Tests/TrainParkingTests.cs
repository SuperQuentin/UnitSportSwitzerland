using Godot;
using UnitSport.Player;
using UnitSport.World.Rail;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// A parked train (#2135): its place on the track as ids and one number survives the wire and resolves to the same head; the
/// route turned round for the far cab puts the head at the old rear facing the other way; a consist driven from its other end
/// mirrors every car; the flags and the replicated code read back.
/// </summary>
public class TrainParkingTests
{
    private static FixtureTracks Course() => new(Vector3.Zero, new UnitSport.Core.OriginFrame(0, 0, 0));

    /// <summary>A FLIRT's route, its head <paramref name="s"/> m into the first straight, its length behind known.</summary>
    private static TrackPath Driven(FixtureTracks t, float s, float length)
    {
        var path = new TrackPath(t, new TrackSpot(new TrackLeg(t.Named["a1"], true), s));
        path.Ensure(400f, length + 30f);
        return path;
    }

    [Fact]
    public void The_legs_and_the_head_s_place_resolve_to_the_same_head()
    {
        var t = Course();
        float length = RollingStock.Length(RollingStock.Consists[RollingStock.Flirt]);
        // past the first switch onto the loop, so the head is on a later leg than the first
        var path = Driven(t, 250f, length);
        path.SetChoice(RouteChoice.Left);
        path.Ensure(400f, length + 30f);
        path.Advance(120f);
        path.Trim(30f, length + 30f);
        var ids = new List<long>();
        path.WriteIds(ids);
        float along = path.Along;

        var back = TrackPath.FromIds(Course(), ids.ToArray())!;
        back.PlaceAt(along);
        Assert.Equal(path.Legs.Count, back.Legs.Count);
        Assert.Equal(path.Leg, back.Leg);
        Assert.Equal(path.Arc, back.Arc, 3);
        for (float b = 0f; b <= length; b += 10f)
            Assert.True(path.At(b).Pos.DistanceTo(back.At(b).Pos) < 0.01f, $"{b} m behind the head");
        Assert.Equal(along, back.Along, 3);
    }

    [Fact]
    public void Placing_the_head_clamps_to_the_legs_known()
    {
        var t = Course();
        var path = Driven(t, 100f, 80f);
        path.PlaceAt(-5f);
        Assert.Equal(0, path.Leg);
        Assert.Equal(0f, path.Arc);
        path.PlaceAt(1e6f);
        Assert.Equal(path.Legs.Count - 1, path.Leg);
        Assert.Equal(path.Legs[^1].Piece.Length, path.Arc, 3);
    }

    [Fact]
    public void Turned_round_the_head_is_at_the_old_rear_facing_back()
    {
        var t = Course();
        const float length = 75f;
        var path = Driven(t, 400f, length);   // on a2, beside the loop
        var rear = path.At(length);
        var turned = path.Reversed(length);
        var (head, dir, _) = turned.At(0f);
        Assert.True(head.DistanceTo(rear.Pos) < 0.01f);
        Assert.True(dir.Dot(rear.Dir) < -0.99f, "it faces the other way");
        // the old head is its rear now
        Assert.True(turned.At(length).Pos.DistanceTo(path.At(0f).Pos) < 0.01f);
        // and every car's place is the same track: the point b behind the new head is length - b behind the old
        for (float b = 0f; b <= length; b += 5f)
            Assert.True(turned.At(b).Pos.DistanceTo(path.At(length - b).Pos) < 0.01f, $"{b} m");
        // twice is the start again
        var again = turned.Reversed(length);
        Assert.True(again.At(0f).Pos.DistanceTo(path.At(0f).Pos) < 0.01f);
        Assert.Equal(RouteChoice.Straight, turned.Choice);
        // the ids say the legs the other way: the lowest bit flipped, the order reversed
        var a = new List<long>();
        var b2 = new List<long>();
        path.WriteIds(a);
        turned.WriteIds(b2);
        a.Reverse();
        Assert.Equal(a.Select(id => id ^ 1L), b2);
    }

    [Fact]
    public void A_consist_from_its_other_end_mirrors_every_car()
    {
        foreach (var spec in RollingStock.Consists)
        {
            var places = RollingStock.Layout(spec);
            var turned = RollingStock.Layout(RollingStock.Reversed(spec));
            float total = RollingStock.Length(spec);
            int n = places.Length;
            Assert.Equal(n, turned.Length);
            for (int j = 0; j < n; j++)
            {
                var was = places[n - 1 - j];
                Assert.Equal(was.Vehicle, turned[j].Vehicle);
                Assert.Equal(!was.Flipped, turned[j].Flipped);
                Assert.Equal(total - was.Mid, turned[j].Mid, 3);
                Assert.Equal(was.Half, turned[j].Half, 3);
            }
            // a shared joint is drawn once either way: as many bogies
            Assert.Equal(places.Count(p => p.BogieFront) + places.Count(p => p.BogieRear),
                turned.Count(p => p.BogieFront) + turned.Count(p => p.BogieRear));
            Assert.Equal(spec.Slots, RollingStock.Reversed(RollingStock.Reversed(spec)).Slots);
            Assert.Same(RollingStock.Spec(System.Array.IndexOf(RollingStock.Consists, spec), false), spec);
        }
    }

    [Fact]
    public void Units_have_a_cab_at_both_ends_and_a_goods_train_at_its_engine_only()
    {
        foreach (int c in new[] { RollingStock.Flirt, RollingStock.InterCity, RollingStock.MetreGauge })
        {
            Assert.True(RollingStock.CabAtFront(RollingStock.Consists[c]), RollingStock.Consists[c].Name);
            Assert.True(RollingStock.CabAtRear(RollingStock.Consists[c]), RollingStock.Consists[c].Name);
            Assert.True(RollingStock.CabAtFront(RollingStock.Spec(c, true)));
        }
        var goods = RollingStock.Consists[RollingStock.Freight];
        Assert.True(RollingStock.CabAtFront(goods));
        Assert.False(RollingStock.CabAtRear(goods));
    }

    [Fact]
    public void The_flags_and_the_code_read_back()
    {
        foreach (int consist in new[] { 0, 3, 200 })
            foreach (bool reversed in new[] { false, true })
                foreach (int reverser in new[] { -1, 0, 1 })
                    foreach (bool doors in new[] { false, true })
                        Assert.Equal((consist, reversed, reverser, doors),
                            TrainParking.Unpack(TrainParking.Pack(consist, reversed, reverser, doors)));
        Assert.Equal(1, TrainParking.Unpack(TrainParking.Pack(0, false, 5, false)).Reverser);
        Assert.Equal(1, TrainParking.Unpack(3 << 9).Reverser);
        Assert.Equal((2, true), TrainParking.FromCode(TrainParking.Code(2, true)));
        Assert.Equal((0, false), TrainParking.FromCode(TrainParking.Code(0, false)));
        Assert.Equal(1, TrainParking.Code(0, false));   // the driven train's consist + 1 as before
        Assert.Equal((0, false), TrainParking.FromCode(0));
    }

    [Fact]
    public void Getting_in_takes_the_nearer_cab_where_there_is_one()
    {
        var lead = new Vector3(0, 0, 0);
        var far = new Vector3(0, 0, 70);
        Assert.False(TrainParking.AtFarCab(new Vector3(2, 0, 3), lead, far));
        Assert.True(TrainParking.AtFarCab(new Vector3(2, 0, 66), lead, far));
        Assert.False(TrainParking.AtFarCab(new Vector3(2, 0, 66), lead, null));
        Assert.True(TrainParking.Reaches(new Vector3(2.5f, 0.2f, 1f), lead));
        Assert.False(TrainParking.Reaches(new Vector3(5f, 0f, 0f), lead));
        Assert.False(TrainParking.Reaches(new Vector3(1f, 4f, 0f), lead));
    }
}
