using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.World;

/// <summary>
/// The server traffic's lane graphs (#2062 P2): the car roads, the railway and the tram tracks (P4) round a region's foci, built off the main
/// thread from the leaves' road sections (<c>EarthLeaves.RoadsOf</c>), in the region's own frame (graphs are world points in
/// one frame). What is shared between regions is what costs and is frame-free: the leaves' roads as stand-in tiles
/// (<see cref="TilePlace.OnAnchor"/>), read once whichever region asks. Regions are clusters 2-6 km apart, so their graphs
/// rarely overlap; a graph shared across frames would need a frame of its own outside the region's physics space.
/// The squares are a client's (<see cref="Traffic.LeavesAround"/>: 5 x 5 km of roads, 7 x 7 km of rails), one per focus,
/// their union for a region with several. A fill leaf gives roads only once it is made (generated ground: a later phase).
/// </summary>
public sealed class ServerTrafficGraphs
{
    private readonly Func<CubeKey, RoadTile?> _roadsOf;
    private readonly ConcurrentDictionary<CubeKey, RoadTile> _tiles = new();

    /// <summary>Stand-in tiles kept at most (a leaf's roads are a few hundred KB): past it the cache starts again.</summary>
    public const int Kept = 3000;

    public ServerTrafficGraphs(Func<CubeKey, RoadTile?> roadsOf) => _roadsOf = roadsOf;

    /// <summary>How many leaves' roads are held, for the check.</summary>
    public int Held => _tiles.Count;

    /// <summary>
    /// Reads again the leaves whose roads a terminal's street brought down (#2970, <see cref="Airports.Terminal.TerminalGround.RoadsMoved"/>);
    /// true when some were held, so graphs were built from them.
    /// </summary>
    public bool Reread()
    {
        var (moved, leaves) = Airports.Terminal.TerminalGround.RoadsMoved;
        if (moved == _roadsMoved) return false;
        _roadsMoved = moved;
        bool held = false;
        foreach (var k in leaves) held |= _tiles.TryRemove(k, out _);
        return held;
    }

    private int _roadsMoved;

    /// <param name="Around">The foci it was built round (a focus this far from all of them asks for a new build).</param>
    /// <param name="Trams">The tram tracks (#2062 P4), over the same leaves as the rails.</param>
    public sealed record Built(LaneGraph Roads, LaneGraph Rails, LaneGraph Trams, int Leaves, int NearLeaves, double ReadMs, double BuildMs,
        IReadOnlyList<GlobalPos> Around);

    private static bool IsRail(RoadSegment s) =>
        s.Class == RoadClass.Railway && (s.Flags & (RoadFlags.Disused | RoadFlags.Tramway)) == 0;

    /// <summary>Builds the graphs round <paramref name="foci"/> in <paramref name="frame"/>, on a worker.</summary>
    public Task<Built> BuildAsync(OriginFrame frame, IReadOnlyList<GlobalPos> foci) => Task.Run(() =>
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var wide = new List<CubeKey>();
        var near = new HashSet<CubeKey>();
        var seen = new HashSet<CubeKey>();
        foreach (var f in foci)
        {
            var (w, n) = Traffic.LeavesAround(f);
            foreach (var k in w) if (seen.Add(k)) wide.Add(k);
            near.UnionWith(n);
        }
        var tiles = new List<RoadTile>();
        var nearTiles = new List<RoadTile>();
        foreach (var key in wide)
        {
            if (StandIn(key) is not { } t) continue;
            tiles.Add(t);
            if (near.Contains(key)) nearTiles.Add(t);
        }
        double readMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var roads = LaneGraph.Build(nearTiles, frame, Traffic.IsCarRoad);
        roads.AssignCounts(frame);
        roads.JoinTrimmedEnds();
        var rails = LaneGraph.Build(tiles, frame, IsRail, MoverKind.Train);
        // the tram tracks, as a client builds them over its wide tiles (#2062 P4): empty, and cheap, where a region has none
        var trams = LaneGraph.BuildTrams(tiles, frame);
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        return new Built(roads, rails, trams, tiles.Count, nearTiles.Count, readMs, ms - readMs, foci.ToArray());
    });

    /// <summary>A leaf's roads as its stand-in tile, kept once read; null where it has none (asked again next build: a fill leaf may come).</summary>
    private RoadTile? StandIn(CubeKey key)
    {
        if (_tiles.TryGetValue(key, out var kept)) return kept;
        if (_roadsOf(key) is not { Segments.Count: > 0 } roads) return null;
        var tile = TilePlace.OnAnchor(roads, key);
        if (_tiles.Count >= Kept) _tiles.Clear();
        _tiles[key] = tile;
        return tile;
    }
}
