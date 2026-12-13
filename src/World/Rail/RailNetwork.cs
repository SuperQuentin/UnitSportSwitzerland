using Godot;

namespace UnitSport.World.Rail;

/// <summary>What a rail signal shows (#2063 phase 6): stop while a train is on its block's tracks, else clear.</summary>
public enum SignalAspect : byte { Clear, Stop }

/// <summary>
/// The rail network over the loaded tiles (#2063 phase 6, <c>docs/plans/rail-network.md</c> 6): what a driven train (#71), the
/// timetable (#76) and the AI trains route on. The tracks and their legal moves are the <see cref="ITrackNetwork"/> seam over the
/// traffic's rail <see cref="LaneGraph"/> (<see cref="LaneGraphTracks"/>: <c>RATR</c> running and limits, <c>RNOD</c> moves);
/// beside them the switches, stations, platforms, signals and blocks the same graph carries, all in its world space and moved
/// with it on an origin shift, and each signal's aspect from the AI trains' occupancy (per client until #2062 shares the trains).
/// </summary>
public sealed class RailNetwork : ITrackNetwork
{
    private readonly Func<LaneGraph?> _graph;
    private readonly Func<ulong, bool?> _stop;
    private readonly LaneGraphTracks _tracks;

    /// <param name="graph">The rail graph now (the traffic rebuilds it round the camera).</param>
    /// <param name="stop">A signal's state by its id: stop, clear, or unknown (null).</param>
    public RailNetwork(Func<LaneGraph?> graph, Func<ulong, bool?> stop)
    {
        _graph = graph;
        _stop = stop;
        _tracks = new LaneGraphTracks(graph);
    }

    /// <summary>The network of the drawn traffic (the game's), null before it exists.</summary>
    public static RailNetwork? Current => Traffic.Current?.RailNet;

    /// <summary>Takes the traffic's current rail graph if it changed; true when it did (and <see cref="Rebuilt"/> was raised).</summary>
    public bool Refresh() => _tracks.Refresh();

    public Core.OriginFrame Frame => _tracks.Frame;
    public TrackSpot? Nearest(Vector3 world, float within) => _tracks.Nearest(world, within);
    public void Next(TrackLeg leg, List<TrackMove> into) => _tracks.Next(leg, into);
    public bool Resolve(long id, out ITrackPiece piece) => _tracks.Resolve(id, out piece);

    public event Action? Rebuilt
    {
        add => _tracks.Rebuilt += value;
        remove => _tracks.Rebuilt -= value;
    }

    private static readonly List<LaneGraph.RailSignalSite> NoSignals = new();
    private static readonly List<LaneGraph.RailBlock> NoBlocks = new();
    private static readonly List<LaneGraph.StationSite> NoStations = new();
    private static readonly List<LaneGraph.PlatformSite> NoPlatforms = new();
    private static readonly Dictionary<long, LaneGraph.SwitchSite> NoSwitches = new();

    /// <summary>The signals on the loaded rails, each on its edge.</summary>
    public IReadOnlyList<LaneGraph.RailSignalSite> Signals => _graph()?.RailSignals ?? NoSignals;

    /// <summary>The blocks: one per signal, its tracks on to the next signal of its direction over every legal branch.</summary>
    public IReadOnlyList<LaneGraph.RailBlock> Blocks => _graph()?.RailBlocks ?? NoBlocks;

    public IReadOnlyList<LaneGraph.StationSite> Stations => _graph()?.Stations ?? NoStations;
    public IReadOnlyList<LaneGraph.PlatformSite> Platforms => _graph()?.Platforms ?? NoPlatforms;

    /// <summary>The recorded switches by their node's key (<c>RNOD</c>).</summary>
    public IReadOnlyDictionary<long, LaneGraph.SwitchSite> Switches => _graph()?.Switches ?? NoSwitches;

    /// <summary>What the signal with <paramref name="signalId"/> shows; clear for one not known here (not loaded, or no trains yet).</summary>
    public SignalAspect AspectOf(ulong signalId) => _stop(signalId) == true ? SignalAspect.Stop : SignalAspect.Clear;
}
