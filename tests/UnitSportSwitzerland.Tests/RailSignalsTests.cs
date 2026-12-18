using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Rail signals (#2063 phase 6, <see cref="RailSignals"/>): a single-track station with a passing loop gets an exit signal on each
/// platform track before its switch and one entry signal per side outside the throat; a double track's block signals on the
/// along-line grid, the same across a tile seam; OSM's combined signal takes a generated one's place, its facing only.
/// </summary>
public class RailSignalsTests
{
    private static RailSwitches.Track Track(ulong id, Vec2[] plan, double? lineM, sbyte running = 0, RailFlags flags = RailFlags.None) =>
        new(plan, _ => 400, RoadFlags.None, id, true, new RoadRail(RailRole.Main, running, flags, 1, 0, 230, 230, null, id), lineM);

    /// <summary>A single line west and east of a 400 m passing loop (switches at x -200 and 200), a platform on each loop track.</summary>
    private static (List<RailSwitches.Track> Tracks, List<RailSignals.Edge> Edges, List<Vec2> Switches) Loop() =>
    (
        [
            Track(1, [new(-3000, 0), new(-200, 0)], 0),
            Track(2, [new(-200, 0), new(200, 0)], 2800),
            Track(3, [new(-200, 0), new(-150, 4.5), new(150, 4.5), new(200, 0)], 0),
            Track(4, [new(200, 0), new(3000, 0)], 3200),
        ],
        [new(5, 2, new(-100, 0), new(100, 0), "1"), new(5, 3, new(-100, 4.5), new(100, 4.5), "2")],
        [new(-200, 0), new(200, 0)]
    );

    private static (List<RailSignals.Planned> Planned, RailSignals.Stats Stats) Plan(List<RailSwitches.Track> tracks, List<RailSignals.Edge> edges,
        List<Vec2> switches, List<RailSignals.OsmSignal>? osm = null)
    {
        var stats = new RailSignals.Stats();
        var planned = RailSignals.Plan(tracks, switches, edges, osm ?? [], (q, h) => ((float)q.X, (float)h, (float)-q.Y), _ => true, stats);
        return (planned, stats);
    }

    [Fact]
    public void A_passing_loop_has_exits_before_its_switches_and_an_entry_outside_each_throat()
    {
        var (tracks, edges, switches) = Loop();
        var (planned, stats) = Plan(tracks, edges, switches);
        var exits = planned.Where(p => p.Signal.Role == RailSignalRole.Exit).ToList();
        var entries = planned.Where(p => p.Signal.Role == RailSignalRole.Entry).OrderBy(p => p.At.X).ToList();
        Assert.Equal(4, exits.Count);   // two platform tracks, both ways
        Assert.All(exits, e => Assert.Equal(180, Math.Abs(e.At.X), 1.0));
        Assert.All(exits, e => Assert.Equal(Math.Sign(e.At.X), Math.Sign(e.Signal.DirX)));   // facing away from the platform, toward the switch
        Assert.Equal(2, entries.Count);
        Assert.Equal(-250, entries[0].At.X, 0.5);
        Assert.Equal(1UL, entries[0].Signal.TrackId);
        Assert.True(entries[0].Signal.DirX > 0.99);   // trains coming in from the west
        Assert.Equal(250, entries[1].At.X, 0.5);
        Assert.True(entries[1].Signal.DirX < -0.99);
        Assert.All(planned, p => Assert.Equal(5UL, p.Signal.StationId));
        Assert.DoesNotContain(planned, p => p.Signal.Role == RailSignalRole.Block);   // a single track: no blocks between
        Assert.Equal(4, stats.EdgeDirections);
        Assert.Equal(4, stats.EdgeWithEntry);
        Assert.Equal(4, stats.EdgeWithExit);
        Assert.Equal(PlatformSide.Left, entries[0].Signal.Side);
        Assert.All(planned, p => Assert.Equal(RailSignalFlags.Generated, p.Signal.Flags));
    }

    [Fact]
    public void A_double_track_has_block_signals_on_the_line_grid_facing_each_tracks_running()
    {
        var (planned, stats) = Plan(
            [Track(1, [new(0, 0), new(6000, 0)], 0, +1, RailFlags.PartnerRight), Track(2, [new(0, -3.8), new(6000, -3.8)], 0, -1, RailFlags.PartnerLeft)], [], []);
        Assert.Equal(8, stats.Block);
        var north = planned.Where(p => p.Signal.TrackId == 1).Select(p => p.At.X).Order().ToList();
        Assert.Equal([750.0, 2250.0, 3750.0, 5250.0], north.Select(x => Math.Round(x)).ToList());
        Assert.All(planned.Where(p => p.Signal.TrackId == 1), p => Assert.Equal(1, Math.Sign(p.Signal.DirX)));
        Assert.All(planned.Where(p => p.Signal.TrackId == 2), p => Assert.Equal(-1, Math.Sign(p.Signal.DirX)));
        // the mast outside the double track: left of the train on both
        Assert.All(planned, p => Assert.Equal(PlatformSide.Left, p.Signal.Side));
        Assert.All(planned, p => Assert.Equal(RailSignalKind.Block, p.Signal.Kind));
    }

    [Fact]
    public void Block_signals_and_their_ids_are_the_same_across_a_tile_seam()
    {
        var whole = Plan([Track(1, [new(0, 0), new(6000, 0)], 0, +1)], [], []).Planned;
        var split = Plan([Track(1, [new(0, 0), new(3000, 0)], 0, +1), Track(1, [new(3000, 0), new(6000, 0)], 3000, +1)], [], []).Planned;
        Assert.Equal(whole.Select(p => p.Signal.SignalId).Order(), split.Select(p => p.Signal.SignalId).Order());
        Assert.Equal(whole.Select(p => Math.Round(p.At.X)).Order(), split.Select(p => Math.Round(p.At.X)).Order());
    }

    [Fact]
    public void An_OSM_combined_signal_takes_the_generated_ones_place_with_its_ref_only_facing_the_same_way()
    {
        var (tracks, edges, switches) = Loop();
        var (planned, stats) = Plan(tracks, edges, switches,
            [new(new Vec2(-240, 0.5), +1, "combined,speed_limit", "A1", 99), new(new Vec2(250, 0.4), +1, "combined", "X", 98)]);
        var entry = planned.Single(p => p.Signal.Role == RailSignalRole.Entry && p.Signal.DirX > 0);
        Assert.Equal(-240, entry.At.X, 0.5);
        Assert.Equal(RailSignalKind.Combined, entry.Signal.Kind);
        Assert.Equal("A1", entry.Signal.Name);
        Assert.Equal(99, entry.Signal.OsmId);
        Assert.Equal(RailSignalFlags.Osm, entry.Signal.Flags);
        // the east entry faces west: OSM's signal there faces east and is not taken
        var east = planned.Single(p => p.Signal.Role == RailSignalRole.Entry && p.Signal.DirX < 0);
        Assert.Equal(0, east.Signal.OsmId);
        Assert.Equal(1, stats.OsmMatched);
        Assert.Equal(2, stats.OsmCandidates);
    }
}
