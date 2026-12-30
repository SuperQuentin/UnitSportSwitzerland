using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>A closed station's hall (#3383, R6): carriers get out of it, people get into it and to every carrier, and it is lit and shut elsewhere.</summary>
public class LiftHallTests
{
    /// <summary>Halls behind the end by so much, over the platform by so much to each side, and how the ground outside falls.</summary>
    public static TheoryData<string, int, bool, float, float, float> Halls()
    {
        var data = new TheoryData<string, int, bool, float, float, float>();
        foreach (var (type, seats) in new[] { ("gondola", 8), ("cable_car", 60), ("cable_car", 12), ("chair_lift", 2), ("chair_lift", 6) })
            foreach (bool top in new[] { false, true })
                foreach (var (wide, deep) in new[] { (0f, 0f), (4f, 9f) })
                    foreach (float slope in new[] { 0f, -0.25f })
                        data.Add(type, seats, top, wide, deep, slope);
        return data;
    }

    private static LiftStationPlan Plan(string type, int seats, bool top, float wide, float deep, float[]? doors = null)
    {
        RopewayLine Line(float[]? hall)
        {
            var kind = type == "chair_lift" ? RopewayKind.Chair : RopewayKind.Gondola;
            var line = new RopewayLine(kind, [2600000, 2600000, 2600000, 2600000], [1130000, 1130150, 1130450, 1130600], [1500, 1530, 1580, 1600]);
            line.Apply(new RopewayInfo(2600000, 1130000, 2600000, 1130600, type, 0, seats, type == "chair_lift" ? seats > 2 : null, "")
            {
                Ground0 = 1494, Ground1 = 1594, Closed0 = hall != null && !top ? true : null, Closed1 = hall != null && top ? true : null, Hall0 = hall, Hall1 = hall, Doors0 = doors, Doors1 = doors,
            });
            return line;
        }
        var need = LiftHall.Needs(new LiftStationPlan(Line(null), top));
        return new LiftStationPlan(Line([need.Right0 - wide, need.Up0 - (top ? 1 : deep), need.Right1 + wide, need.Up1 + (top ? deep : 1)]), top);
    }

    private static LiftRect Under(in LiftPart p) => LiftRect.Between(p.Box.Position.X, -p.Box.Position.Z, p.Box.End.X, -p.Box.End.Z);

    [Theory, MemberData(nameof(Halls))]
    public void CarriersPassAndPeopleReachThem(string type, int seats, bool top, float wide, float deep, float slope)
    {
        foreach (var doors in new[] { null, new float[] { 0, 0, 9 }, [2, 1, 6.5f, 1, 0, 4] }) Reached(Plan(type, seats, top, wide, deep, doors), type, seats, top, wide, deep, slope);
    }

    private static void Reached(LiftStationPlan plan, string type, int seats, bool top, float wide, float deep, float slope)
    {
        var hall = Assert.IsType<LiftHall>(plan.Hall);
        float Ground(float r, float u) => Math.Min(0, slope * Math.Max(0, Math.Abs(r) - 8));
        var parts = LiftStationParts.Build(plan, Ground, covered: true);
        string at = $"{string.Join(" ", hall.Doors.Select(d => d.Passage))} {type} {seats} top={top} {wide} {deep} {slope}";

        // the carriers' whole way through the hall and out of its wall
        foreach (var p in parts)
            if (p.Box.End.Y >= plan.Floor + 0.1f && p.Box.Position.Y <= plan.Cable - 0.1f)
                Assert.False(LiftStationParts.Swept(plan, Under(p)), $"{p.Shape} {p.Surface} {p.Box} in the way: {at}");
        // everything is in it but its roof, its doors' and the ways to them
        Assert.True(hall.Inside.Contains(plan.Booth.Area.Right0, plan.Booth.Area.Up0) && hall.Inside.Contains(plan.Booth.Area.Right1, plan.Booth.Area.Up1), at);
        if (plan.Queue is { } queue) Assert.True(!queue.Area.Overlaps(plan.Booth.Area) && hall.Inside.Contains(queue.Area.Right0, queue.Area.Up0) && hall.Inside.Contains(queue.Area.Right1, queue.Area.Up1), at);

        // on foot from outside every door to every place one gets on or off
        var walls = parts.Where(p => p.Solid && p.Box.End.Y > plan.Floor + 0.4f && p.Box.Position.Y < plan.Floor + 1.8f).Select(p => Under(p)).ToList();
        Assert.NotEmpty(hall.Doors);
        const float step = 0.2f, body = 0.3f;
        var first = hall.Doors[0].Sill;
        var from = first.Moved(first.FaceRight * 1f, first.FaceUp * 1f);
        var seen = new HashSet<(int, int)>();
        var open = new Queue<(int, int)>();
        (int, int) Cell(float r, float u) => ((int)MathF.Round((r - from.Right) / step), (int)MathF.Round((u - from.Up) / step));
        open.Enqueue((0, 0));
        seen.Add((0, 0));
        // not round through the carriers' way out: the search ends at the line's side of the hall
        while (open.TryDequeue(out var c))
            foreach (var (i, k) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var next = (c.Item1 + i, c.Item2 + k);
                float r = from.Right + next.Item1 * step, u = from.Up + next.Item2 * step;
                if (!hall.Area.Contains(r, u, 1.5f) && !hall.Doors.Any(d => LiftHall.Way(d).Contains(r, u, 1.5f)) || (top ? u < hall.Area.Up0 : u > hall.Area.Up1) || walls.Exists(w => w.Contains(r, u, body)) || !seen.Add(next)) continue;
                open.Enqueue(next);
            }
        foreach (var berth in plan.Loading.Concat(plan.Unloading)) Assert.True(seen.Contains(Cell(berth.Stand.Right, berth.Stand.Up)), $"no way to {berth.Stand}: {at}");
        foreach (var door in hall.Doors.Where(d => d.Passage > 0))
        {
            var mid = door.Sill.Moved(-door.Sill.FaceRight * door.Passage / 2, -door.Sill.FaceUp * door.Passage / 2);
            Assert.Equal(plan.Floor, plan.Height([], mid, Ground), 0.01f);
        }
        foreach (var door in hall.Doors) Assert.True(seen.Contains(Cell(door.Sill.Right - door.Sill.FaceRight, door.Sill.Up - door.Sill.FaceUp)), $"door {door}: {at}");
        Assert.True(seen.Contains(Cell(plan.Booth.Door.Right, plan.Booth.Door.Up)), $"no way to the control cabin: {at}");
    }

    /// <summary>Where people get on or off, a post stands at least 1.2 m from the cabin's side: the portal's and the hall's own columns.</summary>
    private static void PostsLeaveRoom(LiftStationPlan plan, string what)
    {
        var hall = plan.Hall!;
        var berths = plan.Loading.Concat(plan.Unloading).ToList();
        foreach (float track in berths.Select(b => b.Carrier.Right).Distinct())
            foreach (bool right in new[] { false, true })
            {
                if (!berths.Exists(b => b.Carrier.Right == track && b.Stand.Right > track == right && Math.Abs(b.Stand.Right - track) > plan.HalfWidth * 0.8f)) continue;
                var posts = new List<float> { right ? hall.Inside.Right1 - LiftHall.ColumnDeep : hall.Inside.Right0 + LiftHall.ColumnDeep };
                if (plan.Line.Shuttle) posts.AddRange(new[] { plan.Portal.X0 + LiftStationPlan.PostHalf, plan.Portal.X1 - LiftStationPlan.PostHalf });
                foreach (float post in posts.Where(p => p > track == right))
                    Assert.True(Math.Abs(post - track) - plan.HalfWidth >= LiftStationPlan.FreeBeside - 0.01f, $"{what}: {Math.Abs(post - track) - plan.HalfWidth:0.00} m beside the cabin");
            }
    }

    [Theory, MemberData(nameof(Halls))]
    public void Its_posts_leave_room_beside_the_cabins(string type, int seats, bool top, float wide, float deep, float slope)
    {
        _ = slope;
        PostsLeaveRoom(Plan(type, seats, top, wide, deep), type);
        var one = new RopewayLine(RopewayKind.Gondola, [2600000, 2600000], [1130000, 1130900], [1500, 1700]);
        foreach (int track in new[] { 0, 1 })
        {
            one.Apply(new RopewayInfo(2600000, 1130000, 2600000, 1130900, "cable_car", 0, 60, null, "") { Ground0 = 1494, Ground1 = 1694, Closed0 = true, Closed1 = true, Only = track, Hall0 = [-22, -16, 14, 12], Hall1 = [-22, -12, 14, 16] });
            PostsLeaveRoom(new LiftStationPlan(one, top), $"one track, {track}");
        }
    }

    /// <summary>One who travels to a lift lands outside, on the side people go in at, looking at the way in (#1226).</summary>
    [Fact]
    public void ATravellerLandsInFrontOfTheWayIn()
    {
        var all = KnownLifts.All.Where(l => l.Type is "gondola" or "cable_car" or "mixed_lift").ToList();
        var halls = KnownLifts.All.SelectMany(l => new[] { false, true }.Where(top => (top ? l.Hall1 : l.Hall0) != null).Select(top => (l.Name, Plan: new LiftStationPlan(LiftLeaves.Line(l)!, top)))).ToList();
        var wrong = new List<string>();
        int before = 0;
        foreach (var l in all)
            foreach (bool top in new[] { false, true })
            {
                string at = $"{l.Name} {(top ? "top" : "bottom")} {(top ? l.E1 : l.E0):0} {(top ? l.N1 : l.N0):0}";
                var (e, n) = top ? (l.E1, l.N1) : (l.E0, l.N0);
                if (LiftLanding.End(KnownLifts.All, e, n, top) is not { } end || !ReferenceEquals(end.Lift, l) || end.Top != top) { wrong.Add($"{at}: another lift's"); continue; }
                if (LiftLanding.Of(e, n, top) is not { } land) { wrong.Add($"{at}: no landing"); continue; }
                foreach (var (name, hall) in halls)
                {
                    var p = hall.FromWorld(land.E, land.N);
                    if (Math.Abs(p.Right) + Math.Abs(p.Up) < 200 && (hall.Hall!.Area.Contains(p.Right, p.Up, 0.35f) || hall.Hall.Doors.Any(d => d.Passage > 0 && LiftHall.Way(d).Contains(p.Right, p.Up, 0.35f)))) wrong.Add($"{at}: in the hall of {name}");
                }
                var plan = new LiftStationPlan(LiftLeaves.Line(l)!, top);
                if (plan.Hall is not { } own) continue;
                before++;
                // outside, on the door's side, looking at the door
                var sill = own.Doors[0].Sill;
                var from = plan.FromWorld(land.E, land.N);
                var to = plan.FromWorld(land.E + land.FaceE, land.N + land.FaceN);
                float out_ = (from.Right - sill.Right) * sill.FaceRight + (from.Up - sill.Up) * sill.FaceUp, away = float.Hypot(from.Right - sill.Right, from.Up - sill.Up);
                float left = float.Hypot(from.Right + (to.Right - from.Right) * away - sill.Right, from.Up + (to.Up - from.Up) * away - sill.Up);
                if (out_ < LiftLanding.Before - 0.01f || left > 0.05f) wrong.Add($"{at}: not before its door");
            }
        Assert.True(wrong.Count == 0, $"{wrong.Count}:\n{string.Join("\n", wrong)}");
        // (a travel point where no lift ends keeps its own place)
        Assert.Null(LiftLanding.Of(2600000, 1200000, false));
    }

    /// <summary>
    /// A traveller lands within reach of the station's sign, which faces them; whoever stands at the cable's end is still near enough to unlock it.
    /// </summary>
    [Fact]
    public void The_travel_sign_stands_beside_the_way_in()
    {
        var wrong = new List<string>();
        double far = 0;
        foreach (var l in KnownLifts.All.Where(l => l.Type is "gondola" or "cable_car" or "mixed_lift"))
            foreach (bool top in new[] { false, true })
            {
                var (e, n) = top ? (l.E1, l.N1) : (l.E0, l.N0);
                if (LiftLanding.Of(e, n, top) is not { } stop) continue;
                string at = $"{l.Name} {(top ? "top" : "bottom")} {e:0} {n:0}";
                double off = double.Hypot(stop.SignE - stop.E, stop.SignN - stop.N), end = double.Hypot(stop.SignE - e, stop.SignN - n);
                far = Math.Max(far, end);
                if (off is < 1 or > 8) wrong.Add($"{at}: {off:0.0} m from the landing");
                if (end > 55) wrong.Add($"{at}: {end:0} m from the cable's end");
                // the client and the server ask for the same place every time
                if (!ReferenceEquals(stop, LiftLanding.Of(e, n, top))) wrong.Add($"{at}: found twice");
            }
        Assert.True(wrong.Count == 0, $"{wrong.Count}, the farthest {far:0.0} m from its cable's end:\n{string.Join("\n", wrong)}");
    }

    [Theory, MemberData(nameof(Halls))]
    public void ItsRoomIsClosedButForItsOpenings(string type, int seats, bool top, float wide, float deep, float slope)
    {
        var plan = Plan(type, seats, top, wide, deep);
        var hall = plan.Hall!;
        var parts = LiftStationParts.Build(plan, (r, _) => slope * Math.Abs(r), covered: true);
        foreach (var wall in Enum.GetValues<LiftWall>())
        {
            var (a, b, face, way) = hall.Of(wall, plan.Past);
            bool side = wall is LiftWall.Right or LiftWall.Left;
            float d = face - way * 0.09f;
            for (float s = a + 0.5f; s < b - 0.5f; s += 0.37f)
                for (float y = plan.Floor + 0.3f; y < hall.Ceiling; y += 0.41f)
                {
                    bool through = hall.Openings.Any(o => o.Wall == wall && o.Kind != LiftOpens.Window && s >= o.From && s <= o.To && y >= o.Y0 && y <= o.Y1);
                    var p = side ? new Vector3(d, y, -s) : new Vector3(s, y, -d);
                    bool shut = parts.Any(q => q.Solid && q.Shape == LiftShape.Box && q.Box.Grow(q.Surface == LiftSurface.Glass ? 0.05f : 0.001f).HasPoint(p));
                    Assert.True(through != shut, $"{wall} at {s:0.0}, {y:0.0} m: open {through}, shut {shut}; {type} top={top}");
                }
        }
        // no two openings in one place, and the lamps hang in the room over nobody's way
        foreach (var o in hall.Openings)
        {
            Assert.True(o.From < o.To && o.Y0 < o.Y1 && o.Y1 < hall.Ceiling + 0.01f, $"{o}");
            Assert.DoesNotContain(hall.Openings, q => q != o && q.Wall == o.Wall && q.From < o.To && q.To > o.From && q.Y0 < o.Y1 && q.Y1 > o.Y0);
        }
        // what lights the room: each opening on the wall's inner face, looking in; few of them
        Assert.InRange(hall.Windows.Count, 4, 12);
        Assert.Equal(hall.Openings.Count(o => o.Kind != LiftOpens.Window), hall.Windows.Count(w => w.Open));
        foreach (var w in hall.Windows)
        {
            var step = w.Middle.Moved(w.Middle.FaceRight * 0.05f, w.Middle.FaceUp * 0.05f);
            Assert.True(hall.Inside.Contains(step.Right, step.Up) && !hall.Inside.Contains(2 * w.Middle.Right - step.Right, 2 * w.Middle.Up - step.Up), $"{w}");
        }
        // nothing of the outside is in the room's mesh, and everything of the room is
        foreach (var p in parts)
        {
            var c = p.Box.GetCenter();
            if (p.Finish != LiftFinish.None) Assert.True(hall.Area.Grown(-0.1f).Contains(c.X, -c.Z) && c.Y < hall.Ceiling + 0.3f, $"{p}");
            else if (p.Surface is not (LiftSurface.None or LiftSurface.Glass or LiftSurface.Lamp)) Assert.True(!hall.Inside.Contains(c.X, -c.Z) || c.Y > hall.Ceiling, $"{p}");
        }
        Assert.NotEmpty(hall.Lamps);
        Assert.All(hall.Lamps, l => Assert.True(hall.Inside.Contains(l.Right, l.Up) && l.Y > plan.Cable + 1f && l.Y < hall.Ceiling));
        Assert.All(new[] { LiftRoom.Floor, LiftRoom.Wall, LiftRoom.Ceiling }, room => Assert.Contains(parts, p => p.Room == room));
    }

    /// <summary>What a leaf loses lies where the hall stands, for a lift with a bend and one drawn as its two cables too: from the data alone.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(12f)]
    public void The_cut_for_a_hall_lies_where_the_hall_stands(float gap)
    {
        double[] e = [2600000, 2600040, 2600500, 2600600], n = [1130000, 1130100, 1130500, 1131000];
        var info = new RopewayInfo(e[0], n[0], e[^1], n[^1], "cable_car", 0, 80, null, "")
        {
            Ground0 = 1500, Ground1 = 1800, Closed0 = true, Closed1 = true, Hall0 = [-18, -15, 10, 12], Hall1 = [-18, -12, 10, 15],
            Next = [e[1], n[1], e[2], n[2]], Gap = gap > 0 ? gap : null,
        };
        var line = new RopewayLine(RopewayKind.Gondola, e, n, [1504, 1550, 1700, 1804]) { TwinGap = gap };
        line.Apply(info);
        var places = LiftLeaves.Of(info).ToList();
        Assert.Equal(2, places.Count);
        foreach (bool top in new[] { false, true })
            foreach (var (right, up) in new[] { (0f, 0f), (-18f, -15f), (10f, 12f) })
            {
                var at = LiftStationPlan.Of(line, top).InWorld(new LiftSpot(right, up, 0, 0, 1));
                var place = places[top ? 1 : 0];
                var (x, _, z) = place.Frame.ToLocal(UnitSport.Core.GlobalPos.FromLv95(at.E, at.N, at.Alt).ToEcef());
                var seen = place.In(place.Frame, (float)x, 0, (float)z);
                Assert.Equal(right, seen.Right, 0.05f);
                Assert.Equal(up, seen.Up, 0.05f);
            }
    }
    /// <summary>A building two lifts share: neither hall holds most of it, both together do (Betten Dorf, Bettmeralp).</summary>
    [Fact]
    public void A_station_two_lifts_share_counts_for_both_halls_together()
    {
        RopewayInfo Lift(double e) => new(e, 1130000, e, 1131000, "cable_car", 0, 80, null, "")
        {
            Ground0 = 1500, Ground1 = 1800, Closed0 = true, Hall0 = [-15, -15, 10, 12], Next = [e, 1130100, e, 1130900],
        };
        var places = new[] { 2600000d, 2600026 }.Select(e => LiftLeaves.Of(Lift(e)).Single()).ToArray();
        // a floor as wide as both, in the first one's axes
        var on = places[0];
        var corners = new List<float>();
        foreach (var (e, n) in new[] { (2599985d, 1129985d), (2600036, 1129985), (2600036, 1130012), (2599985, 1129985), (2600036, 1130012), (2599985, 1130012) })
        {
            var q = on.Frame.ToLocal(UnitSport.Core.GlobalPos.FromLv95(e, n, 1500).ToEcef());
            corners.AddRange([(float)q.X, (float)q.Y, (float)q.Z]);
        }
        // small faces, so that each lies in one place
        var small = new List<float>();
        for (int i = 0; i < 40; i++)
            for (int k = 0; k < 40; k++)
                foreach (var (a, b) in new[] { (0f, 0f), (1f, 0f), (1f, 1f), (0f, 0f), (1f, 1f), (0f, 1f) })
                    for (int c = 0; c < 3; c++)
                        small.Add(corners[c] + (corners[3 + c] - corners[c]) * (i + a) / 40 + (corners[15 + c] - corners[c]) * (k + b) / 40);
        float[] solid = [.. small];
        Assert.InRange(LiftLeaves.Within(solid, on.Frame, [places[0]]), 0.4f, 0.55f);
        Assert.InRange(LiftLeaves.Within(solid, on.Frame, [places[1]]), 0.4f, 0.55f);
        Assert.InRange(LiftLeaves.Within(solid, on.Frame, places), 0.9f, 1f);
    }

}
