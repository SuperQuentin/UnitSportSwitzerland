using System;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The cabins one walks into (#2341): room to stand, a way in from the platform, and time to use it.</summary>
public class CabinShapeTests
{
    /// <summary>A walker aboard and one at the door, half as wide as this (PlayerDecks' and FootPlayer's), and how tall.</summary>
    private const float Aboard = 0.2f, Walker = 0.32f, Tall = 1.8f;

    private static RopewayLine Line(RopewayKind kind, int seats = 0)
    {
        var line = new RopewayLine(kind, [0, 0], [0, 1500], [1000, 1500]);
        if (seats > 0) line.Apply(new RopewayInfo(0, 0, 0, 1500, kind == RopewayKind.CableCar ? "cable_car" : "gondola", 0, seats, null, ""));
        return line;
    }

    /// <summary>Whether somebody standing here would be in something solid, with the door open or shut.</summary>
    private static bool Blocked(VehicleDeck deck, float x, float z, float half, bool open) => deck.Boxes.Any(b =>
        (b.Part == DeckPart.Solid || b.Part == (open ? DeckPart.DoorStep : DeckPart.DoorShut))
        && Mathf.Abs(x - b.Centre.X) < b.Size.X / 2 + half && Mathf.Abs(z - b.Centre.Z) < b.Size.Z / 2 + half
        && b.Centre.Y + b.Size.Y / 2 > 0.02f && b.Centre.Y - b.Size.Y / 2 < Tall);

    private static bool Floored(VehicleDeck deck, float x, float z) => deck.Boxes.Any(b => b.Part is DeckPart.Solid or DeckPart.DoorStep
        && Mathf.Abs(x - b.Centre.X) <= b.Size.X / 2 && Mathf.Abs(z - b.Centre.Z) <= b.Size.Z / 2 && Mathf.Abs(b.Centre.Y + b.Size.Y / 2) < 0.001f);

    [Theory]
    [InlineData(RopewayKind.Gondola, 4, 0)]
    [InlineData(RopewayKind.Gondola, 8, 0)]
    [InlineData(RopewayKind.Gondola, 15, 0)]
    [InlineData(RopewayKind.CableCar, 60, 0)]
    [InlineData(RopewayKind.CableCar, 60, 1)]
    [InlineData(RopewayKind.CableCar, 12, 0)]
    [InlineData(RopewayKind.CableCar, 12, 1)]
    public void One_walks_in_from_the_platform_through_the_open_door_only(RopewayKind kind, int seats, int carrier)
    {
        var shape = CabinShape.Of(Line(kind, seats), carrier);
        var deck = shape.Deck();
        float edge = shape.HalfWidth + CabinShape.Gap;
        for (float x = 0; x <= edge + CabinShape.Sill; x += 0.02f)
        {
            // on the way one is as wide as a walker up to the sill, and thinner aboard
            float half = x > shape.HalfWidth ? Walker : Aboard;
            Assert.False(Blocked(deck, x * shape.DoorSide, 0, half, open: true), $"in the way at {x:0.00} m");
            Assert.True(Floored(deck, x * shape.DoorSide, 0), $"no floor at {x:0.00} m");
        }
        Assert.True(Blocked(deck, (shape.HalfWidth - 0.03f) * shape.DoorSide, 0, Aboard, open: false));
        Assert.True(Blocked(deck, -(shape.HalfWidth - 0.03f) * shape.DoorSide, 0, Aboard, open: true));
        Assert.True(2 * shape.DoorHalf > 2 * Walker + 0.1f);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(15, true)]
    [InlineData(16, false)]
    [InlineData(0, false)]
    public void A_cable_car_for_few_has_a_small_cabin_and_its_two_pass_each_other(int seats, bool small)
    {
        var line = Line(RopewayKind.CableCar, seats);
        Assert.Equal(small, line.Small);
        var shape = CabinShape.Of(line, 0);
        Assert.Equal(small ? 2f : 4f, 2 * shape.HalfWidth);
        Assert.True(line.Side - 2 * shape.HalfWidth > 2f, $"{line.Side - 2 * shape.HalfWidth:0.0} m between them");
        // its station is made for it: the platform ends just past the cabin's side
        Assert.Equal(LiftStationPlan.Of(line, false).HalfWidth, shape.HalfWidth + CabinShape.Gap, 2);
        Assert.True(LiftStationPlan.Of(line, false).Reach > shape.HalfLength);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public void A_cable_cars_doors_are_on_the_outside_of_its_two_tracks(int seats)
    {
        var line = Line(RopewayKind.CableCar, seats);
        Assert.Equal(1, CabinShape.Of(line, 0).DoorSide);
        Assert.Equal(-1, CabinShape.Of(line, 1).DoorSide);
        // boarded from between them instead: both open to the middle, with room for people between the two
        line.Island = true;
        Assert.Equal(-1, CabinShape.Of(line, 0).DoorSide);
        Assert.Equal(1, CabinShape.Of(line, 1).DoorSide);
        Assert.True(line.Side - 2 * (CabinShape.Of(line, 0).HalfWidth + CabinShape.Gap) > 3.5f);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(15)]
    public void Gondolas_do_not_touch_in_the_station(int seats)
    {
        var line = Line(RopewayKind.Gondola, seats);
        double apart = line.Profile.StationSpeed * line.Profile.Interval;
        Assert.True(2 * CabinShape.Of(line, 0).HalfLength < apart, $"{apart:0.0} m apart");
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(28)]
    public void Gondolas_do_not_touch_on_the_turn(int seats)
    {
        var line = Line(RopewayKind.Gondola, seats);
        var p = line.Profile;
        var shape = CabinShape.Of(line, 0);
        // with the ski racks on both ends
        double halfW = shape.HalfWidth + 0.03, halfL = shape.HalfLength + 0.09;
        double least = double.MaxValue;
        foreach (double from in new[] { p.TimeAt(p.Length - 6), p.TimeAt(p.Round - p.Turn - 6) })
            for (double t = 0; t < (p.Turn + 12) / p.StationSpeed; t += 0.1)
                least = Math.Min(least, Apart(Pose(from + t), Pose(from + t + p.Interval)));
        Assert.True(least > 0.05, $"{least:0.00} m between two cabins");

        // the first carrier starts its round at time 0
        (double E, double N, double FE, double FN) Pose(double phase)
        {
            var at = RopewayMotion.Place(line, 0, phase);
            return (at.E, at.N, at.DirE, at.DirN);
        }
        // the widest gap along any side of either: two boxes are apart when one side parts them
        double Apart((double E, double N, double FE, double FN) a, (double E, double N, double FE, double FN) b)
        {
            double gap = double.MinValue;
            foreach (var (x, y) in new[] { (a.FE, a.FN), (a.FN, -a.FE), (b.FE, b.FN), (b.FN, -b.FE) })
            {
                double Reach((double E, double N, double FE, double FN) c) => halfL * Math.Abs(c.FE * x + c.FN * y) + halfW * Math.Abs(c.FN * x - c.FE * y);
                gap = Math.Max(gap, Math.Abs((b.E - a.E) * x + (b.N - a.N) * y) - Reach(a) - Reach(b));
            }
            return gap;
        }
    }

    [Theory]
    [InlineData(RopewayKind.Gondola, 12)]
    [InlineData(RopewayKind.CableCar, 15)]
    public void The_doors_stay_open_long_enough_to_walk_in(RopewayKind kind, double least)
    {
        var line = Line(kind);
        var p = line.Profile;
        double open = 0, longest = 0;
        for (double t = 0; t < 2 * p.Period; t += 0.1)
        {
            bool may = RopewayMotion.Doors(line, 0, t) > CabinShape.Passable;
            if (may) Assert.True(RopewayMotion.Speed(line, 0, t) < 0.6, "the doors are open while it goes fast");
            open = may ? open + 0.1 : 0;
            longest = Math.Max(longest, open);
        }
        Assert.True(longest > least, $"{longest:0} s");
    }

    [Fact]
    public void A_cabin_nobody_can_reach_keeps_its_doors_shut()
    {
        var line = Line(RopewayKind.CableCar);
        // (set from the built-in station data)
        typeof(RopewayLine).GetProperty(nameof(RopewayLine.Only))!.SetValue(line, 1);
        float first = 0, second = 0;
        for (double t = 0; t < 2 * line.Profile.Period; t += 0.5)
        {
            first = Math.Max(first, RopewayMotion.Doors(line, 0, t));
            second = Math.Max(second, RopewayMotion.Doors(line, 1, t));
        }
        Assert.Equal(0, first);
        Assert.Equal(1, second);
    }

    [Fact]
    public void A_place_beside_the_line_is_within_its_reach_and_one_far_off_is_not()
    {
        var line = Line(RopewayKind.Gondola);
        Assert.True(line.PassesWithin(40, 700, 50));
        Assert.False(line.PassesWithin(400, 700, 50));
        Assert.False(line.PassesWithin(0, -200, 50));
    }
}
