using UnitSport.Terrain.Format;
using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Walkers on a village lane's tarmac and the cars that meet them (#2620, <see cref="LaneWalkway"/>): where the walkways go, and
/// a car meeting a walker either way passes it with room (the walker standing aside at the edge when the car is near), on every
/// lane width a village has, waiting only while a car comes the other way, never for good.
/// </summary>
public class LaneWalkwayTests
{
    [Fact]
    public void OnlyAVillagesLocalStreetsGetLaneWalkways()
    {
        Assert.True(LaneWalkway.Walked(SettlementClass.Village));
        Assert.True(LaneWalkway.Walked(SettlementClass.MountainVillage));
        Assert.True(LaneWalkway.Walked(SettlementClass.Hamlet));
        Assert.False(LaneWalkway.Walked(SettlementClass.Suburb));
        Assert.False(LaneWalkway.Walked(SettlementClass.CityResidential));
        Assert.False(LaneWalkway.Walked(SettlementClass.OpenCountry));
        Assert.True(LaneWalkway.Street(RoadClass.Lane));
        Assert.True(LaneWalkway.Street(RoadClass.Minor));
        Assert.False(LaneWalkway.Street(RoadClass.Major));
        Assert.False(LaneWalkway.Street(RoadClass.Motorway));
    }

    [Fact]
    public void TheWalkwayRunsAlongTheTarmacsEdgeOnItAndANarrowLaneIsWalkedItself()
    {
        Assert.Equal(3f - LaneWalkway.In, LaneWalkway.Offset(3f), 3);
        // a 2 m lane: both walkways on the lane itself, never past its middle's 0.3 m
        Assert.Equal(1f - LaneWalkway.In, LaneWalkway.Offset(1f), 3);
        Assert.True(LaneWalkway.Offset(0.5f) >= 0.3f);
        // standing aside, a walker's side reaches the tarmac's edge and no further (a wall may stand there)
        Assert.True(LaneWalkway.In - LaneWalkway.AsideShift >= 0.2f);
    }

    [Fact]
    public void AStretchInsideAFootprintIsLeftOutAndShortRunsDropped()
    {
        bool[] clear = [true, true, true, false, false, true, true, true, true, true, false, true];
        float[] along = [0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22];
        var runs = LaneWalkway.ClearRuns(clear, along);
        Assert.Equal([(0, 2), (5, 9)], runs);
    }

    /// <summary>
    /// A car (head at x, its body 4.5 m behind) driving along a <paramref name="width"/> m lane towards a walker on its right
    /// walkway, as <c>Traffic</c> steps both at 60 Hz: the walker stands aside within <see cref="LaneWalkway.AsideLook"/> m, the car
    /// moves over only while it rolls (0.8 m/s) and slows by <see cref="LaneWalkway.Approach"/>, or waits short of it where the
    /// room is not there. <paramref name="oncomingFor"/>: seconds a car coming the other way keeps the centreline closed.
    /// Returns the least room between the bodies side by side, and the seconds the car took to get 10 m past the walker.
    /// </summary>
    private static (float Room, float Seconds, float Fastest) Pass(float width, bool sameWay, float oncomingFor = 0f, bool twoWay = true)
    {
        const float dt = 1f / 60f, carLength = 4.5f, walkerHalf = 0.2f;
        float half = width * 0.5f, keep = twoWay ? Math.Min(width * 0.25f, 1.6f) : 0f;
        float hi = NarrowPass.MostRight(width);
        float xc = 0f, v = 13.9f, pull = 0f;
        float xw = 80f, ww = sameWay ? 1.35f : -1.35f;
        float walkerMid = LaneWalkway.Offset(half), lateral = 0f;
        float room = float.MaxValue, fastest = 0f;
        for (int step = 0; step < 60 * 120; step++)
        {
            float t = step * dt;
            float along = xw - xc;
            bool aside = along > -6f && along < LaneWalkway.AsideLook;
            lateral = MoveToward(lateral, aside ? LaneWalkway.AsideShift : 0f, (aside ? 1.2f : 0.6f) * dt);
            float walker = walkerMid + lateral;
            if (!aside) xw += ww * dt;
            float target = 13.9f, wantPull = 0f, mine = keep + pull;
            if (along > -5f && along < LaneWalkway.PassLook)
            {
                bool oncoming = twoWay && t < oncomingFor;
                float lo = oncoming ? Math.Min(keep, NarrowPass.HalfBody) : -hi;
                var (ok, centre) = LaneWalkway.Pass(walker, true, walkerHalf, aside, lo, hi);
                if (ok)
                {
                    wantPull = Math.Min(wantPull, centre - keep);
                    if (along > -1f) target = Math.Min(target, LaneWalkway.Approach(along, aside));
                    if (mine > centre + 0.1f && along > 0f && along < 10f) target = Math.Min(target, 1.2f);
                }
                else if (along > 0f) target = Math.Min(target, MathF.Sqrt(2f * 4f * Math.Max(0f, along - 2.3f - walkerHalf - LaneWalkway.WaitBack)));
            }
            v = MoveToward(v, target, (target > v ? 2.2f : 6f) * dt);
            pull = MoveToward(pull, wantPull, 0.8f * Math.Clamp(v / 3f, 0f, 1f) * dt);
            xc += v * dt;
            // side by side: the walker between the car's head and its tail
            if (xw <= xc && xw >= xc - carLength)
            {
                room = Math.Min(room, walker - walkerHalf - (keep + pull + NarrowPass.HalfBody));
                fastest = Math.Max(fastest, v);
            }
            if (xc - carLength > xw + 10f) return (room, t, fastest);
        }
        return (room, float.MaxValue, fastest);
    }

    [Theory]
    [InlineData(2.5f)]
    [InlineData(3f)]
    [InlineData(4f)]
    [InlineData(5f)]
    [InlineData(6f)]
    [InlineData(7f)]
    public void ACarPassesAWalkerEitherWayWithRoomOnEveryLaneWidth(float width)
    {
        foreach (bool sameWay in new[] { true, false })
        {
            var (room, seconds, fastest) = Pass(width, sameWay);
            Assert.True(seconds < 30f, $"{width} m, same way {sameWay}: the car took {seconds:F0} s");
            Assert.True(room >= LaneWalkway.AsideGap - 0.05f, $"{width} m, same way {sameWay}: {room:F2} m between them");
            Assert.True(fastest <= LaneWalkway.PassSpeed + 0.2f, $"{width} m, same way {sameWay}: passed at {fastest * 3.6f:F0} km/h");
        }
    }

    [Fact]
    public void ACarComingTheOtherWayHoldsItBehindTheWalkerOnlyUntilItHasGone()
    {
        var (room, seconds, _) = Pass(3f, sameWay: true, oncomingFor: 12f);
        Assert.True(seconds > 12f, $"it passed in {seconds:F1} s while the other car came");
        Assert.True(seconds < 40f, $"it waited {seconds:F0} s");
        Assert.True(room >= LaneWalkway.AsideGap - 0.05f, $"{room:F2} m between them");
    }

    [Fact]
    public void OnAOneWayLaneTheCarUsesItsWholeWidth()
    {
        var (room, seconds, _) = Pass(3f, sameWay: false, twoWay: false);
        Assert.True(seconds < 30f && room >= LaneWalkway.AsideGap - 0.05f, $"{seconds:F0} s, {room:F2} m");
    }

    private static float MoveToward(float from, float to, float delta) =>
        Math.Abs(to - from) <= delta ? to : from + Math.Sign(to - from) * delta;
}
