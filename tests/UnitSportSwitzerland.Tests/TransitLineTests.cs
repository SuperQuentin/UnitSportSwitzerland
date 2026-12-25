using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Timetabled buses, data side (#2064): the GTFS hour (the day's services, the hour's trips, one pattern per direction,
/// offsets), the OSM route chained and moved onto the road lines, the stops placed along it, the shared model's file and
/// timetable maths.
/// </summary>
public class TransitLineTests
{
    private static Gtfs.LineFeed Feed()
    {
        var feed = new Gtfs.LineFeed { Agency = "Transports Publics Genevois", ShortName = "8" };
        feed.Services["W"] = new Gtfs.Service("W", [true, true, true, true, true, false, false], 20251214, 20261212);
        feed.Services["S"] = new Gtfs.Service("S", [false, false, false, false, false, true, false], 20251214, 20261212);
        feed.Exceptions[("W", 20260310)] = true;
        feed.Exceptions[("W", 20260406)] = false;   // Easter Monday
        feed.Stops["a1"] = new Gtfs.Stop("a1", "A", 46.2, 6.1, "Parentch:1:sloid:1");
        feed.Stops["a2"] = new Gtfs.Stop("a2", "A", 46.2, 6.1, "Parentch:1:sloid:1");
        feed.Stops["b"] = new Gtfs.Stop("b", "B", 46.2, 6.1, "");
        feed.Stops["c"] = new Gtfs.Stop("c", "C", 46.2, 6.1, "");
        return feed;
    }

    private static void Trip(Gtfs.LineFeed feed, string id, string service, string dir, int start, params (string Stop, int Arrive, int Depart)[] calls)
    {
        feed.Trips.Add(new Gtfs.Trip(id, "r", service, feed.Stops[calls[^1].Stop].Name, dir));
        feed.Times[id] = calls.Select((c, i) => new Gtfs.StopTime(i + 1, start + c.Arrive, start + c.Depart, c.Stop)).ToList();
    }

    [Fact]
    public void Hour_KeepsTheTripsLeavingInIt_OnADayTheyRun()
    {
        var feed = Feed();
        for (int m = 1; m < 60; m += 15) Trip(feed, $"w{m}", "W", "0", 10 * 3600 + m * 60, ("a1", 0, 0), ("b", 120, 150), ("c", 300, 300));
        Trip(feed, "sat", "S", "0", 10 * 3600 + 5 * 60, ("a1", 0, 0), ("b", 120, 150), ("c", 300, 300));
        Trip(feed, "early", "W", "0", 9 * 3600 + 59 * 60, ("a1", 0, 0), ("b", 120, 150), ("c", 300, 300));
        var hour = Gtfs.Hour(feed, 20260310, 10);
        var p = Assert.Single(hour.Patterns);
        Assert.Equal([60, 960, 1860, 2760], p.Trips.Select(t => t.StartS));
        Assert.Equal([0, 120, 300], p.Trips[0].ArriveS);
        Assert.Equal([0, 150, 300], p.Trips[0].DepartS);
        Assert.Equal("C", p.Headsign);
        // a removed day runs nothing; a Saturday only the Saturday service
        Assert.Empty(Gtfs.Hour(feed, 20260406, 10).Patterns);
        Assert.Equal("sat", Assert.Single(Assert.Single(Gtfs.Hour(feed, 20260314, 10).Patterns).Trips).Id);
    }

    [Fact]
    public void Hour_OnePatternPerDirection_PlatformsOfOnePlaceAreOneStop()
    {
        var feed = Feed();
        // the same stop place at two platforms: one pattern; the platform most trips use
        Trip(feed, "x1", "W", "0", 36000, ("a1", 0, 0), ("b", 60, 60), ("c", 120, 120));
        Trip(feed, "x2", "W", "0", 36600, ("a2", 0, 0), ("b", 60, 60), ("c", 120, 120));
        Trip(feed, "x3", "W", "0", 37200, ("a2", 0, 0), ("b", 60, 60), ("c", 120, 120));
        // a short turn is another pattern, left out
        Trip(feed, "short", "W", "0", 37800, ("a1", 0, 0), ("b", 60, 60));
        Trip(feed, "back", "W", "1", 36300, ("c", 0, 0), ("b", 60, 60), ("a1", 120, 120));
        var hour = Gtfs.Hour(feed, 20260310, 10);
        Assert.Equal(2, hour.Patterns.Count);
        Assert.Equal(["0", "1"], hour.Patterns.Select(p => p.Direction));
        Assert.Equal(3, hour.Patterns[0].Trips.Count);
        Assert.Equal("a2", hour.Patterns[0].Stops[0].Id);
        Assert.Equal("ch:1:sloid:1", hour.Patterns[0].Stops[0].Place);
        Assert.Equal(1, hour.TripsOtherPattern);
    }

    [Fact]
    public void Seconds_PassMidnight_AndCsvKeepsQuotedCommas()
    {
        Assert.Equal(25 * 3600 + 120, Gtfs.Seconds("25:02:00"));
        Assert.Equal(["Genève, Plainpalais", "x\"y", ""], Gtfs.Split("\"Genève, Plainpalais\",\"x\"\"y\","));
    }

    [Fact]
    public void Chain_TurnsWaysAndRoundsARingToItsExit()
    {
        var pos = new Dictionary<long, (double E, double N)> { [1] = (0, 0), [2] = (10, 0), [3] = (20, 0), [4] = (25, 5), [5] = (30, 0), [6] = (25, -5), [7] = (40, 0), [8] = (60, 0), [9] = (70, 0) };
        (double, double)? P(long id) => pos.TryGetValue(id, out var p) ? p : null;
        // the first way drawn backwards, the second too, a ring, then a gap to a way of its own
        Assert.Equal([1, 2, 3, 4, 5, 7, 8, 9], BusRoute.Chain([[2, 1], [3, 2], [3, 4, 5, 6, 3], [5, 7], [8, 9]], P));
    }

    [Fact]
    public void OntoRoads_MovesThePathOntoTheParallelLine_NotTheCrossOne()
    {
        // a street along x at y = 0 and a cross street along y at x = 100; the OSM path drawn 2.5 m north of the street
        var street = new BusRoute.RoadLine([0, 200], [0, 0], [400, 410], 4);
        var cross = new BusRoute.RoadLine([100, 100], [-100, 100], [500, 500], 4);
        var mapped = BusRoute.OntoRoads([0, 200], [2.5, 2.5], [street, cross]);
        Assert.All(mapped, p => { Assert.True(p.OnRoad); Assert.Equal(0, p.N, 6); });
        Assert.Equal(405, mapped.First(p => Math.Abs(p.E - 100) < 1e-6).Z, 6);
        // a path nowhere near a road keeps its own points, no height
        var off = BusRoute.OntoRoads([0, 50], [40, 40], [street]);
        Assert.All(off, p => { Assert.False(p.OnRoad); Assert.True(double.IsNaN(p.Z)); });
    }

    [Fact]
    public void PlaceStops_InOrder_OnTheRightPassOfALoop()
    {
        // out east along y = 0 to x = 100, round a loop and back west along y = 10
        double[] e = [0, 100, 110, 100, 0], n = [0, 0, 5, 10, 10];
        // stop 0 right of the way out (south), stop 1 on the way back (north of it is its right going west), stop 2 never reached
        var placed = BusRoute.PlaceStops(e, n, [(30, -3), (30, 13), (500, 500)]);
        Assert.Equal(30, placed[0]!.Value.DistanceM, 6);
        Assert.Equal(1, placed[0]!.Value.Side);
        double back = 100 + 2 * Math.Sqrt(125) + 70;
        Assert.Equal(back, placed[1]!.Value.DistanceM, 6);
        Assert.Equal(1, placed[1]!.Value.Side);
        Assert.Null(placed[2]);
        // a platform left of the way
        Assert.Equal(-1, BusRoute.PlaceStops(e, n, [(30, 4)])[0]!.Value.Side);
    }

    [Fact]
    public void Cut_RunsFromTheFirstStopToTheLast()
    {
        var route = new List<BusRoute.Point> { new(0, 0, 400, true), new(100, 0, 410, true), new(200, 0, 420, true) };
        var cut = BusRoute.Cut(route, 50, 150);
        Assert.Equal([50.0, 100, 150], cut.Select(p => p.E));
        Assert.Equal(405, cut[0].Z, 6);
    }

    [Fact]
    public void Model_RoundTrips_AndTheScheduleIsWhereTheTimetableSays()
    {
        var line = new TransitLineBuilder("t-8", "8", "A - C").Pattern("C", new Geodetic(46.2, 6.14, 400), (0, 0), (300, 0), (300, 400))
            .Stop("A", 0).Stop("B", 300, -1).Stop("C", 700).Every(0, 60, 900, 90).Build();
        var back = TransitLineFile.FromJson(new TransitLineFile { Lines = { line } }.ToJson()).Lines[0];
        Assert.Equal(4, back.Trips.Count);
        Assert.Equal(-1, back.Patterns[0].Stops[1].Side);
        Assert.Equal(700, back.Patterns[0].LengthM, 2);
        Assert.True(back.Patterns[0].Route[1].Pos.DistanceTo(line.Patterns[0].Route[1].Pos) < 0.001);
        // the point 300 m along: the corner, heading north there
        var (at, fwd) = back.Patterns[0].PointAt(350);
        Assert.Equal(50, at.DistanceTo(back.Patterns[0].Route[1].Pos), 3);
        Assert.Equal(1, fwd.Length, 6);

        var trip = back.Trips[1];   // :16
        Assert.Equal(960, trip.StartS);
        Assert.Equal(16, trip.StartMinute);
        Assert.Equal(100, TransitSchedule.SinceStart(back, trip, 7 * 3600 + 1060), 6);    // 07:17:40, run 100 s in
        Assert.Equal(0, TransitSchedule.ScheduledDistance(back.Patterns[0], trip, -5));
        Assert.Equal(150, TransitSchedule.ScheduledDistance(back.Patterns[0], trip, 45), 6);   // halfway to B
        Assert.Equal(300, TransitSchedule.ScheduledDistance(back.Patterns[0], trip, 100), 6);  // dwelling at B
        Assert.Equal(700, TransitSchedule.ScheduledDistance(back.Patterns[0], trip, 9999));
        Assert.Equal(1, TransitSchedule.NextStop(trip, 100));
    }

    [Fact]
    public void Link_GivesEveryStopItsLinesAndBusyness_AndEveryLineColours()
    {
        var o = new Geodetic(46.2, 6.14, 400);
        var a = new TransitLineBuilder("t-8", "8").Pattern("C", o, (0, 0), (500, 0)).Stop("A", 0, id: "pA").Stop("C", 500, id: "pC").Every(0, 0, 600, 60).Build();
        var b = new TransitLineBuilder("t-12", "12").Pattern("A", o, (500, 0), (0, 0)).Stop("C", 0, id: "pC").Stop("A", 500, id: "pA").Every(0, 0, 900, 60).Build();
        b.Colour = "#FFD700";
        b.TextColour = "";
        TransitLineFile.Link([a, b]);
        // C is left 6 times an hour by t-12 (every 10 min it is t-8's terminus): 4 departures
        Assert.Equal(["8", "12"], a.Patterns[0].Stops[1].Lines.Select(l => l.Number));
        Assert.Equal(6, a.Patterns[0].Stops[0].DeparturesPerHour);
        Assert.Equal(4, a.Patterns[0].Stops[1].DeparturesPerHour);
        Assert.Equal("#000000", b.TextColour);   // black on gold
        Assert.Equal(a.Colour, TransitColours.Fallback("8"));
        Assert.Equal("#FFFFFF", TransitColours.TextOn("#0069B4"));
        Assert.Equal("#AABBCC", TransitColours.Normalise("abc"));
        Assert.Equal("#E2001A", TransitColours.Normalise("e2001a"));
        Assert.Equal("", TransitColours.Normalise("red"));
    }

    [Fact]
    public void Spans_MarkBridgedAndOffRoadStretches()
    {
        // a road along x to 100, an OSM gap from 100 to 150 (a straight jump), then a way with no road beside it
        var road = new BusRoute.RoadLine([0, 160], [0, 0], [400, 400], 3);
        var mapped = BusRoute.OntoRoads([0, 100, 150, 150], [0, 0, 0, 80], [road], [false, true, false]);
        var cum = BusRoute.Cumulative(mapped.Select(p => p.E).ToList(), mapped.Select(p => p.N).ToList());
        var spans = BusRoute.Spans(mapped, cum);
        Assert.Equal([TransitMatch.Matched, TransitMatch.Bridged, TransitMatch.OffRoad], spans.Select(s => s.Match));
        Assert.Equal(0, spans[0].FromM);
        Assert.Equal(cum[^1], spans[^1].ToM, 6);
        // the chain reports the gap's joint
        var gaps = new HashSet<long>();
        var pos = new Dictionary<long, (double E, double N)> { [1] = (0, 0), [2] = (100, 0), [3] = (150, 0), [4] = (150, 80) };
        BusRoute.Chain([[1, 2], [3, 4]], id => pos[id], gaps);
        Assert.Equal([2L], gaps);
    }

    [Fact]
    public void Hour_TripsCarryTheirHeadsign_ElseTheLastStop()
    {
        var feed = Feed();
        Trip(feed, "named", "W", "0", 36000, ("a1", 0, 0), ("b", 60, 60), ("c", 120, 120));
        feed.Trips.Add(new Gtfs.Trip("bare", "r", "W", "", "0"));
        feed.Times["bare"] = [new(1, 36600, 36600, "a1"), new(2, 36660, 36660, "b"), new(3, 36720, 36720, "c")];
        var trips = Assert.Single(Gtfs.Hour(feed, 20260310, 10).Patterns).Trips;
        Assert.All(trips, t => Assert.Equal("C", t.Headsign));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void LinesFile_ModesAndTheTypicalDay()
    {
        string path = Path.Combine(Path.GetTempPath(), $"transit_lines_{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "# comment\n881:8   # line 8\n\nTransports Publics Genevois:12\n");
        try
        {
            Assert.Equal([new Gtfs.LineKey("881", "8"), new Gtfs.LineKey("Transports Publics Genevois", "12")], Gtfs.ReadList(path));
        }
        finally { File.Delete(path); }
        Assert.Throws<FormatException>(() => Gtfs.LineKey.Parse("8"));
        Assert.Equal(TransitMode.Bus, Gtfs.ModeOf("700")!.Value.Mode);
        Assert.Equal("bus", Gtfs.ModeOf("3")!.Value.OsmRoute);
        Assert.Equal(TransitMode.Train, Gtfs.ModeOf("109")!.Value.Mode);   // an S-Bahn (#76)
        Assert.Null(Gtfs.ModeOf("1400"));   // a funicular
        // the 2026 timetable starts on Sunday 14 December 2025: five weeks on, the Tuesday after
        Assert.Equal(20260120, Gtfs.TypicalDate(20251214));
        Assert.Equal(0, Gtfs.TypicalDate(0));
        // the repo's own list parses
        Assert.Contains(new Gtfs.LineKey("881", "8"), Gtfs.ReadList(Path.Combine(RepoRoot(), "docs", "data", "transit_lines.txt")));
    }

    [Fact]
    public void KeepStops_DropsAStopAndItsTimes_AndMovesTheStartWhenTheFirstGoes()
    {
        var a = new Gtfs.Stop("a", "A", 0, 0, ""); var b = new Gtfs.Stop("b", "B", 0, 0, ""); var c = new Gtfs.Stop("c", "C", 0, 0, "");
        var p = new Gtfs.HourPattern("0", "C", [a, b, c], [new Gtfs.HourTrip("t", 3540, [0, 60, 120], [0, 70, 120], "C")]);
        var (kept, stops, placed) = Gtfs.KeepStops(p, ["A", "B", "C"], new List<int?> { null, 1, 2 });
        Assert.Equal(["B", "C"], kept.Stops.Select(s => s.Name));
        Assert.Equal(["B", "C"], stops);
        Assert.Equal([1, 2], placed.Select(x => x!.Value));
        // it left B at :59:00 + 70 s, past the hour: 10 s into the next
        Assert.Equal(10, kept.Trips[0].StartS);
        Assert.Equal([0, 50], kept.Trips[0].ArriveS);
        Assert.Equal([0, 50], kept.Trips[0].DepartS);
    }

    [Fact]
    public void Trams_TakeTheTrackRunTheirWay_AndADoubleTrackSplitsIntoItsTwo()
    {
        // two single tracks 3 m apart, the southern one run eastward (+1), the northern westward (-1)
        var south = new BusRoute.RoadLine([0, 200], [-1.5, -1.5], [400, 400], 1.2, +1);
        var north = new BusRoute.RoadLine([0, 200], [1.5, 1.5], [400, 400], 1.2, -1);
        // an OSM way drawn on the centreline, eastward: the eastward track, though both are as near
        var east = BusRoute.OntoRoads([0, 200], [0.2, 0.2], [north, south]);
        Assert.All(east, p => Assert.Equal(-1.5, p.N, 6));
        // westward: the other one
        var west = BusRoute.OntoRoads([200, 0], [-0.2, -0.2], [south, north]);
        Assert.All(west, p => Assert.Equal(1.5, p.N, 6));
        // a road (no way) takes either direction
        Assert.All(BusRoute.OntoRoads([200, 0], [0, 0], [new BusRoute.RoadLine([0, 200], [0, 0], [400, 400], 3)]), p => Assert.True(p.OnRoad));

        // a double track's line moved right of its drawing: a straight line, and a right-angle corner mitred
        var (e, n) = BusRoute.Shift([0, 100], [0, 0], 2.2);
        Assert.Equal([-2.2, -2.2], n);
        var (ce, cn) = BusRoute.Shift([0, 100, 100], [0, 0, 100], 2);
        Assert.Equal(102, ce[1], 6);   // the corner: 2 m right of both legs
        Assert.Equal(-2, cn[1], 6);

        Assert.Equal(TransitMode.Tram, Gtfs.ModeOf("900")!.Value.Mode);
        Assert.Equal("tram", Gtfs.ModeOf("0")!.Value.OsmRoute);
    }

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "project.godot"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("project.godot");
    }

    [Fact]
    public void Slug_IsTheOperatorsCapitals()
    {
        Assert.Equal("tpg", Gtfs.Slug("Transports Publics Genevois"));
        // one capitalised word: its letters
        Assert.Equal("postauto", Gtfs.Slug("PostAuto"));
    }
}
