using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Stations and platforms (#2063 phase 5, <see cref="RailPlatforms"/>): an OSM side platform's edge, side, extent and offset; an
/// island between two tracks; generated side platforms beside a station OSM maps none at, away from each track's partner; a line
/// platform drawn away from its track; trams' stops left out of the stations (<see cref="RailStationStage.Keep"/>).
/// </summary>
public class RailPlatformsTests
{
    /// <summary>A straight track drawn east along y from x -200 to 200.</summary>
    private static RailSwitches.Track East(ulong id, double y, sbyte running = 0, RailFlags flags = RailFlags.None, string? number = null) =>
        new([new Vec2(-200, y), new Vec2(0, y), new Vec2(200, y)], _ => 400, RoadFlags.None, id, true,
            new RoadRail(RailRole.Main, running, flags, 2, 0, 230, 230, number, id));

    private static RailPlatforms.OsmPlatform Rect(double x0, double x1, double y0, double y1, bool covered = false, string @ref = "") =>
        new("platform", 7, [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1), new(x0, y0)], "", @ref, "", covered);

    private static (List<RailPlatforms.PlannedStation> Stations, List<RailPlatforms.PlannedPlatform> Platforms, RailPlatforms.Stats Stats) Plan(
        List<RailSwitches.Track> tracks, List<RailPlatforms.OsmPlatform> osm, double stationY = 12)
    {
        var stats = new RailPlatforms.Stats();
        var station = new RailPlatforms.Station("Gare", 8500001, RoadStation.IdOf(8500001, "Gare", 0, 0), new Vec2(0, stationY));
        var (s, p) = RailPlatforms.Plan(tracks, [station], osm, (q, h) => ((float)q.X, (float)h, (float)-q.Y), _ => true, stats);
        return (s, p, stats);
    }

    [Fact]
    public void An_OSM_side_platform_has_its_edge_side_extent_and_offset()
    {
        var (stations, platforms, stats) = Plan([East(1, 0, +1, RailFlags.PartnerRight, "1"), East(2, -3.8, -1, RailFlags.PartnerLeft, "2")],
            [Rect(-60, 60, 1.7, 6.7, covered: true, @ref: "1")]);
        var st = Assert.Single(stations).Station;
        Assert.Equal("Gare", st.Name);
        Assert.Equal(400, st.Y);
        var p = Assert.Single(platforms).Platform;
        Assert.True(p.Has(PlatformFlags.Osm) && p.Has(PlatformFlags.Covered) && !p.Has(PlatformFlags.Island) && !p.Has(PlatformFlags.Generated));
        Assert.Equal(st.StationId, p.StationId);
        Assert.Equal("Gare", p.StationName);
        Assert.Equal("1", p.Ref);
        Assert.Equal(0.55f, p.Height);
        var e = Assert.Single(p.Edges);
        Assert.Equal(1UL, e.TrackId);
        Assert.Equal(PlatformSide.Left, e.Side);   // north of a track drawn east
        Assert.Equal(140, e.From, 0.01);
        Assert.Equal(260, e.To, 0.01);
        Assert.Equal(1.7, e.Offset, 0.05);
        Assert.Equal("1", e.Ref);
        Assert.Equal(1, stats.Osm);
        Assert.Equal(0, stats.Generated);
        // the outline kept, at the track line's height
        Assert.Equal(15, p.Outline.Length);
        Assert.All(Enumerable.Range(0, 5), i => Assert.Equal(400, p.Outline[i * 3 + 1]));
    }

    [Fact]
    public void An_outline_drawn_too_close_to_its_track_is_moved_out_to_the_least_offset()
    {
        var (_, platforms, stats) = Plan([East(1, 0)], [Rect(-60, 60, 1.2, 6.2)]);
        var pp = Assert.Single(platforms);
        Assert.Equal(1.2, Assert.Single(pp.Measured), 0.05);
        Assert.Equal(RailPlatforms.StandardMinOffset, Assert.Single(pp.Platform.Edges).Offset, 0.001);
        Assert.Equal(1, stats.MovedOut);
    }

    [Fact]
    public void A_platform_between_two_tracks_is_an_island()
    {
        var (_, platforms, stats) = Plan([East(1, 0), East(3, 10)], [Rect(-80, 80, 1.7, 8.3)], stationY: 5);
        var p = Assert.Single(platforms).Platform;
        Assert.True(p.Has(PlatformFlags.Island));
        Assert.Equal(2, p.Edges.Length);
        Assert.Contains(p.Edges, e => e is { TrackId: 1, Side: PlatformSide.Left });
        Assert.Contains(p.Edges, e => e is { TrackId: 3, Side: PlatformSide.Right });
        Assert.All(p.Edges, e => Assert.Equal(1.7, e.Offset, 0.05));
        Assert.Equal(1, stats.Island);
    }

    [Fact]
    public void A_station_with_no_OSM_platform_gets_side_platforms_away_from_the_partners()
    {
        var (_, platforms, stats) = Plan([East(1, 0, +1, RailFlags.PartnerRight), East(2, -3.8, -1, RailFlags.PartnerLeft)], []);
        Assert.Equal(2, platforms.Count);
        Assert.All(platforms, pp => Assert.True(pp.Platform.Has(PlatformFlags.Generated) && !pp.Platform.Has(PlatformFlags.Covered)));
        var a = platforms.Single(pp => pp.Platform.Edges[0].TrackId == 1).Platform.Edges[0];
        var b = platforms.Single(pp => pp.Platform.Edges[0].TrackId == 2).Platform.Edges[0];
        Assert.Equal(PlatformSide.Left, a.Side);   // its partner on its right: the platform on the left, outside the pair
        Assert.Equal(PlatformSide.Right, b.Side);
        Assert.Equal(125, a.From, 0.01);   // 150 m centred on the stop's projection (200 m along)
        Assert.Equal(275, a.To, 0.01);
        Assert.Equal(1.70, a.Offset, 0.001);
        Assert.Equal(2, stats.Generated);
        Assert.Equal(0, stats.NoPlatform);
        // the outline 3.5 m wide beyond the offset, north of the track
        var o = platforms.Single(pp => pp.Platform.Edges[0].TrackId == 1).Platform.Outline;
        var ys = Enumerable.Range(0, o.Length / 3).Select(i => -o[i * 3 + 2]).ToList();
        Assert.Equal(1.70, ys.Min(), 0.01);
        Assert.Equal(5.20, ys.Max(), 0.01);
    }

    [Fact]
    public void A_station_with_no_track_running_one_way_gets_one_beside_the_nearest()
    {
        var (_, platforms, _) = Plan([East(1, 0), East(2, 30)], [], stationY: -8);
        var p = Assert.Single(platforms).Platform;
        Assert.Equal(1UL, p.Edges[0].TrackId);
        Assert.Equal(PlatformSide.Right, p.Edges[0].Side);   // the side the stop is on
    }

    [Fact]
    public void No_generated_platform_is_laid_over_a_track()
    {
        // a running track between its partner (3.8 m south) and a siding (4.5 m north): no room on either side
        var (_, platforms, stats) = Plan([East(1, 0, +1, RailFlags.PartnerRight), East(2, -3.8, -1, RailFlags.PartnerLeft), East(3, 4.5)], [], stationY: 20);
        Assert.DoesNotContain(platforms, pp => pp.Platform.Edges[0].TrackId == 1);
        var p = Assert.Single(platforms).Platform;
        Assert.Equal(2UL, p.Edges[0].TrackId);
        Assert.Equal(PlatformSide.Right, p.Edges[0].Side);
        Assert.Equal(1, stats.Crowded);
    }

    [Fact]
    public void A_line_platform_is_drawn_four_metres_wide_away_from_its_track()
    {
        var line = new RailPlatforms.OsmPlatform("platform", 9, [new(-50, -1.8), new(50, -1.8)], "0.35", "", "", false);
        var (_, platforms, _) = Plan([East(1, 0)], [line], stationY: -10);
        var p = Assert.Single(platforms).Platform;
        Assert.Equal(PlatformSide.Right, Assert.Single(p.Edges).Side);
        Assert.Equal(0.35f, p.Height);
        var ys = Enumerable.Range(0, p.Outline.Length / 3).Select(i => -p.Outline[i * 3 + 2]).ToList();
        Assert.Equal(-1.8, ys.Max(), 0.01);
        Assert.Equal(-5.8, ys.Min(), 0.01);
    }

    [Fact]
    public void Trams_stops_are_left_out_of_the_stations()
    {
        var heavy = new List<(double, double, double, double)> { (2537000, 1152000, 2538000, 1152000) };
        var (kept, trams) = RailStationStage.Keep(
        [
            new("Lausanne", "Haltestelle Bahn", 8501120, 2537500, 1152010),
            new("Flon tram", "Haltestelle Bahn", 8591818, 2537500, 1152400),
            new("Gare bus", "Haltestelle Bus", 8590000, 2537400, 1152005),
        ], heavy);
        var s = Assert.Single(kept);
        Assert.Equal("Lausanne", s.Name);
        Assert.Equal(1, trams);
    }
}
