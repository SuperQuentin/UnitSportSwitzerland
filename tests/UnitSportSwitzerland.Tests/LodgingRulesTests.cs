using UnitSport.Interiors;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The layout of the convention's hotel and hostel (#2342, <see cref="LodgingRules"/>): over boxes, L, courtyard and stepped outlines of many
/// sizes, every room is reached without crossing a bedroom, every way is wide enough for two in fursuits, nothing overlaps, and what is too small
/// gives up rooms in order. The plan in the game (windows, furniture, the validator) is <c>--furconinside</c>.
/// </summary>
public class LodgingRulesTests
{
    private static LodgeStreetDoor Front(float x, float z) => new(0, x, z, 0, -1, 1.8f);

    /// <summary>The two real buildings' wings and doors, in their plan frames (<c>--furconinside --real</c>).</summary>
    private static readonly LodgeRect[] RealHotel = [new(-15.7f, -24.1f, 6.8f, 12.9f), new(18.3f, -25.6f, 29.8f, 11.9f), new(-24.7f, -23.1f, -15.7f, -5.1f), new(6.8f, -26.1f, 18.3f, -17.1f)];
    private static readonly LodgeRect[] RealHostel = [new(-16.7f, -10.9f, -6.2f, 21.4f), new(-5.2f, -16.9f, 14.3f, -7.4f)];

    public static IEnumerable<object[]> Shapes()
    {
        foreach (bool hostel in new[] { false, true })
        {
            foreach (var (w, d) in new[] { (50f, 32f), (90f, 20f), (60f, 16f), (40f, 22f), (30f, 14f), (24f, 18f), (32f, 22f), (14f, 45f), (12f, 34f) })
                yield return [hostel, $"box {w}x{d}", new LodgeRect[] { new(-w / 2, -d / 2, w / 2, d / 2) }, Front(w * 0.1f, -d / 2)];
            foreach (float t in new[] { 9f, 11f, 13f, 16f })
            {
                yield return [hostel, $"L {t}", new LodgeRect[] { new(-25, -20, 25, -20 + t), new(-25, -20 + t, -25 + t, 20) }, Front(6, -20)];
                yield return [hostel, $"court {t}", new LodgeRect[] { new(-28, -24, 28, -24 + t), new(-28, -24 + t, -28 + t, 24 - t), new(28 - t, -24 + t, 28, 24 - t), new(-28, 24 - t, 28, 24) }, Front(0, -24)];
                yield return [hostel, $"stepped {t}", new LodgeRect[] { new(-30, -15, 0, -15 + t), new(1, -11, 30, -11 + t) }, Front(-20, -15)];
            }
        }
        yield return [false, "the hotel", RealHotel, new LodgeStreetDoor(0, -17.5f, -25.7f, -0.5f, -0.86f, 1.8f)];
        yield return [true, "the hostel", RealHostel, new LodgeStreetDoor(0, -13.1f, -10.9f, 0, -1, 1.8f)];
    }

    private static LodgePlan Plan(bool hostel, LodgeRect[] wings, LodgeStreetDoor door, int seed = 7)
    {
        var p = LodgingRules.Build(hostel, wings, [door], hostel ? 3 : 6, hostel ? 4.18f : 3.46f, seed);
        Assert.NotNull(p);
        return p;
    }

    private static (float Line, float Lo, float Hi) Edge(LodgeRect r, LodgeWall w) => w switch
    {
        LodgeWall.Front => (r.Z0, r.X0, r.X1), LodgeWall.Back => (r.Z1, r.X0, r.X1), LodgeWall.Left => (r.X0, r.Z0, r.Z1), _ => (r.X1, r.Z0, r.Z1),
    };

    private static bool Sleeps(LodgeUse u) => u is LodgeUse.Bedroom or LodgeUse.Dorm;

    [Theory, MemberData(nameof(Shapes))]
    public void EveryRoomIsReachedAndNoBedroomIsCrossed(bool hostel, string name, LodgeRect[] wings, LodgeStreetDoor door)
    {
        var p = Plan(hostel, wings, door);
        foreach (var (fl, f) in p.Floors.Select((x, i) => (x, i)))
        {
            var seen = new HashSet<int>();
            var queue = new Queue<int>();
            void Reach(int r) { if (seen.Add(r)) queue.Enqueue(r); }
            if (f == 0) Reach(p.Entries.First(e => e.Slot == 0).Room);
            else Reach(fl.Rooms.FindIndex(r => r.Use == LodgeUse.Stair));
            while (queue.Count > 0)
            {
                int r = queue.Dequeue();
                if (!LodgingRules.Circulation(fl.Rooms[r].Use)) continue;   // a room is never the way to another
                foreach (var d in fl.Doors.Where(d => !d.Hatch && (d.A == r || d.B == r))) Reach(d.A == r ? d.B : d.A);
            }
            for (int r = 0; r < fl.Rooms.Count; r++)
            {
                var u = fl.Rooms[r].Use;
                if (u != LodgeUse.Washroom) Assert.True(seen.Contains(r), $"{name} floor {f}: {u} {fl.Rooms[r].R} is not reached by the corridors");
                if (!Sleeps(u)) continue;
                Assert.True(fl.Rooms[r].R.Area >= 20, $"{name} floor {f}: a {u} of {fl.Rooms[r].R.Area:F0} m2");
                var ways = fl.Doors.Where(d => d.A == r || d.B == r).ToList();
                Assert.Single(ways);
                Assert.Equal(LodgeUse.Corridor, fl.Rooms[ways[0].A == r ? ways[0].B : ways[0].A].Use);
                Assert.True(LodgingRules.Circulation(LodgeUse.Corridor));
                Assert.True(Enum.GetValues<LodgeWall>().Any(w => LodgingRules.FacadeFree(p.Wings, fl.Rooms[r].R, w, 1.5f) != null), $"{name} floor {f}: a {u} without a window");
            }
            if (hostel && f == 0) Assert.DoesNotContain(fl.Rooms, r => Sleeps(r.Use));
        }
    }

    [Theory, MemberData(nameof(Shapes))]
    public void TwoPeoplePassEverywhere(bool hostel, string name, LodgeRect[] wings, LodgeStreetDoor door)
    {
        var p = Plan(hostel, wings, door);
        foreach (var fl in p.Floors)
        {
            foreach (var r in fl.Rooms)
            {
                float least = Math.Min(r.R.W, r.R.D);
                Assert.True(least >= (r.Use switch { LodgeUse.Storage => 1.0f, LodgeUse.Corridor or LodgeUse.Passage => 2.4f, LodgeUse.Washroom => 2.0f, LodgeUse.Office or LodgeUse.Kitchen or LodgeUse.Showers => 3.2f, LodgeUse.Stair => 4.0f, _ => 4.5f }) - 0.01f, $"{name}: a {r.Use} {r.R.W:F2} x {r.R.D:F2} m");
            }
            foreach (var d in fl.Doors)
            {
                var (a, b) = (fl.Rooms[d.A], fl.Rooms[d.B]);
                bool open = LodgingRules.IsPublic(a.Use) && LodgingRules.IsPublic(b.Use) || b.Use == LodgeUse.Stair;
                Assert.True(d.Width >= (open || d.Hatch ? 1.8f : 1.0f) - 0.001f, $"{name}: a {d.Width} m way from {a.Use} to {b.Use}");
                // the cut is in both rooms' walls
                var (la, a0, a1) = Edge(a.R, d.Wall);
                var (lb, b0, b1) = Edge(b.R, (LodgeWall)(((int)d.Wall + 2) % 4));
                Assert.Equal(la, lb, 0.02f);
                Assert.True(d.Center - d.Width / 2 >= Math.Max(a0, b0) && d.Center + d.Width / 2 <= Math.Min(a1, b1), $"{name}: the way from {a.Use} to {b.Use} is past a wall's end");
            }
        }
        foreach (var s in p.Stairs)
        {
            Assert.True(Math.Min(s.A1 - s.A0, s.B1 - s.B0) - 0.03f >= 1.8f, $"{name}: flights {s.A1 - s.A0:F2} and {s.B1 - s.B0:F2} m wide");
            Assert.True(Math.Abs(s.End - s.Turn) >= 1.8f, $"{name}: a half landing {Math.Abs(s.End - s.Turn):F2} m deep");
            float half = (hostel ? 4.18f : 3.46f) / 2;
            Assert.True(half / MathF.Round(Math.Abs(s.Turn - s.Foot) / LodgingRules.Tread) <= 0.1801f, $"{name}: steep");
            float foot = s.AlongX ? Math.Min(Math.Abs(s.Foot - s.Well.X0), Math.Abs(s.Foot - s.Well.X1)) : Math.Min(Math.Abs(s.Foot - s.Well.Z0), Math.Abs(s.Foot - s.Well.Z1));
            Assert.True(foot - LodgingRules.Finish - 0.06f >= 1.8f - 0.001f, $"{name}: {foot:F2} m before the stair");
        }
        Assert.NotEmpty(p.Stairs);
    }

    [Theory, MemberData(nameof(Shapes))]
    public void NothingOverlapsAndEveryWingIsFilled(bool hostel, string name, LodgeRect[] wings, LodgeStreetDoor door)
    {
        var p = Plan(hostel, wings, door);
        for (int f = 0; f < p.Floors.Count; f++)
        {
            var here = p.Floors.Take(f + 1).SelectMany((fl, g) => fl.Rooms.Where(r => g + r.Span > f)).ToList();
            for (int i = 0; i < here.Count; i++)
            {
                Assert.Contains(p.Wings, w => here[i].R.X0 >= w.X0 - 0.01f && here[i].R.X1 <= w.X1 + 0.01f && here[i].R.Z0 >= w.Z0 - 0.01f && here[i].R.Z1 <= w.Z1 + 0.01f);
                for (int j = i + 1; j < here.Count; j++) Assert.False(here[i].R.Overlaps(here[j].R), $"{name} floor {f}: {here[i]} and {here[j]}");
            }
            Assert.Equal(p.Wings.Sum(w => w.Area), here.Sum(r => r.R.Area), 1.0f);
        }
    }

    [Theory, MemberData(nameof(Shapes))]
    public void TheRoomsNeverDroppedAreThere(bool hostel, string name, LodgeRect[] wings, LodgeStreetDoor door)
    {
        var p = Plan(hostel, wings, door);
        var g = p.Floors[0].Rooms.Select(r => r.Use).ToList();
        foreach (var u in new[] { LodgeUse.Lobby, LodgeUse.Dining, LodgeUse.Kitchen, LodgeUse.Washroom, LodgeUse.Stair })
            Assert.True(g.Contains(u), $"{name}: no {u}");
        Assert.Equal(LodgeUse.Lobby, p.Floors[0].Rooms[p.Entries.First(e => e.Slot == 0).Room].Use);
        Assert.Contains(p.Floors[0].Doors, d => d.Hatch);
        // in order: the den never goes while a conference room stays
        var dropped = p.Dropped.Where(u => u != LodgeUse.Ballroom).ToList();
        Assert.Equal(LodgingRules.DropOrder.Where(dropped.Contains), dropped);
        if (dropped.Contains(LodgeUse.Den)) Assert.DoesNotContain(LodgeUse.Conference, g);
    }

    [Fact]
    public void TheRealBuildingsHoldEverything()
    {
        var hotel = Plan(false, RealHotel, new LodgeStreetDoor(0, -17.5f, -25.7f, -0.5f, -0.86f, 1.8f));
        Assert.Empty(hotel.Dropped);
        var den = hotel.Floors[0].Rooms.First(r => r.Use == LodgeUse.Den);
        Assert.InRange(den.R.Area, 110, 190);
        Assert.Equal(2, hotel.Floors[0].Rooms.First(r => r.Use == LodgeUse.Ballroom).Span);
        var hostel = Plan(true, RealHostel, new LodgeStreetDoor(0, -13.1f, -10.9f, 0, -1, 1.8f));
        Assert.Empty(hostel.Dropped);
        Assert.InRange(hostel.Floors[0].Rooms.First(r => r.Use == LodgeUse.Dining).R.Area, 75, 115);
        Assert.Contains(hostel.Floors[0].Rooms, r => r.Use == LodgeUse.Conference && r.R.Area >= 36);
    }

    [Fact]
    public void SameSeedSamePlan()
    {
        foreach (var s in Shapes())
        {
            var (a, b) = (Plan((bool)s[0], (LodgeRect[])s[2], (LodgeStreetDoor)s[3]), Plan((bool)s[0], (LodgeRect[])s[2], (LodgeStreetDoor)s[3]));
            for (int f = 0; f < a.Floors.Count; f++)
            {
                Assert.Equal(a.Floors[f].Rooms, b.Floors[f].Rooms);
                Assert.Equal(a.Floors[f].Doors, b.Floors[f].Doors);
            }
        }
    }

    [Fact]
    public void TooSmallIsNoPlan() => Assert.Null(LodgingRules.Build(false, [new(-5, -4, 5, 4)], [Front(0, -4)], 3, 3f, 1));

    // ---- the den -------------------------------------------------------------------------------------------

    [Fact]
    public void DenDesksHaveRoomInFrontAndBehind()
    {
        for (float len = 5; len < 24; len += 0.7f)
            for (float depth = 4; depth < 18; depth += 0.45f)
            {
                var doors = new[] { new LodgeDen.Door(len / 2, 1.8f), new LodgeDen.Door(len / 3, 1.8f, true) };
                var places = LodgeDen.Lay(len, depth, doors);
                Assert.True(places.Count <= LodgeDen.Need);
                LodgeRect Desk(LodgeDen.Place p) => new(p.A - 1, p.B - 0.45f, p.A + 1, p.B + 0.45f);
                // the seller's side, and what a customer row needs
                LodgeRect Behind(LodgeDen.Place p, float by) => p.Out ? new(p.A - 1, p.B - 0.45f - by, p.A + 1, p.B - 0.45f) : new(p.A - 1, p.B + 0.45f, p.A + 1, p.B + 0.45f + by);
                LodgeRect Front(LodgeDen.Place p, float by) => p.Out ? new(p.A - 1, p.B + 0.45f, p.A + 1, p.B + 0.45f + by) : new(p.A - 1, p.B - 0.45f - by, p.A + 1, p.B - 0.45f);
                foreach (var p in places)
                {
                    string at = $"{len:F1} x {depth:F1}: {p}";
                    foreach (var r in new[] { Desk(p), Behind(p, 1.0f), Front(p, 2.0f) })
                        Assert.True(r.X0 >= -0.01f && r.X1 <= len + 0.01f && r.Z0 >= -0.01f && r.Z1 <= depth + 0.01f, at);
                    foreach (var q in places.Where(q => q != p))
                    {
                        Assert.False(Desk(p).Overlaps(Desk(q)), at);
                        Assert.False(Behind(p, 1.0f).Overlaps(Desk(q)), at);
                        Assert.False(Front(p, 2.0f).Overlaps(Desk(q)), at);
                        Assert.False(q.Out != p.Out && Front(p, 2.6f).Overlaps(Desk(q)), at);   // facing rows
                        Assert.False(q.B == p.B && Math.Abs(q.A - p.A) < 2.6f - 0.01f, at);      // the way in
                    }
                    foreach (var d in doors.Where(d => p.Out ? !d.Far && p.B < 2 : d.Far && p.B > depth - 2))
                        Assert.True(Math.Abs(p.A - d.At) >= 1 + 0.9f + 1.5f - 0.01f, at);
                }
            }
    }

    [Fact]
    public void DenSurplusIsNotPlaced()
    {
        Assert.Equal(LodgeDen.Need, LodgeDen.Count(40, 20));
        Assert.InRange(LodgeDen.Count(8, 4.6f), 1, LodgeDen.Need - 1);
        Assert.Equal(0, LodgeDen.Count(3, 3));
        Assert.True(LodgeDen.Count(15.2f, 10) >= 11);
    }
}
