using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Rail;

/// <summary>
/// The track seam over today's rail <see cref="LaneGraph"/> (#71): one piece per rail edge (its points shared with the edge, so
/// it moves with the origin as the edge does), limits from the class and the curve (no line speeds until #2063 phase 3), the
/// preferred running from <see cref="LaneEdge.Running"/> (#2076), moves by the 60° straight-on rule until #2063's <c>RNOD</c>.
/// Follows whatever graph <paramref name="source"/> returns: when the traffic rebuilds its rails round a new tile,
/// <see cref="Refresh"/> takes the new one and raises <see cref="ITrackNetwork.Rebuilt"/>.
/// </summary>
public sealed class LaneGraphTracks : GraphTracks
{
    private readonly Func<LaneGraph?> _source;
    private LaneGraph? _graph;

    public LaneGraphTracks(Func<LaneGraph?> source)
    {
        _source = source;
        Refresh();
    }

    public override Core.OriginFrame Frame => _graph?.Frame ?? NoFrame;
    private static readonly Core.OriginFrame NoFrame = new(0, 0, 0);

    /// <summary>Whether any rail is loaded.</summary>
    public bool Loaded => _graph is { Edges.Count: > 0 };

    /// <summary>Takes the traffic's current rail graph if it changed; true when it did (and <see cref="ITrackNetwork.Rebuilt"/> was raised).</summary>
    public bool Refresh()
    {
        var g = _source();
        if (ReferenceEquals(g, _graph)) return false;
        _graph = g;
        Clear();
        if (g is not null)
            foreach (var e in g.Edges)
            {
                if ((e.Flags & (RoadFlags.Disused | RoadFlags.Funicular)) != 0) continue;
                var kind = (e.Flags & RoadFlags.RackRailway) != 0 ? TrackKind.Rack
                    : (e.Flags & RoadFlags.Tramway) != 0 ? TrackKind.Tram
                    : (e.Flags & RoadFlags.NarrowGauge) != 0 ? TrackKind.Metre : TrackKind.Standard;
                float top = kind switch { TrackKind.Rack => 25f, TrackKind.Tram => 50f, TrackKind.Metre => 80f, _ => 140f };
                AddPiece(new PolylinePiece
                {
                    Points = e.Points, Cumulative = e.Cumulative, Limits = PolylinePiece.CurveLimits(e.Points, e.Cumulative, top),
                    // the middle "key": the length in cm tells apart two tracks between the same two switches
                    Id = TrackIds.Piece(e.KeyStart, e.KeyEnd, (long)Mathf.Round(e.Length * 100f)),
                    Kind = kind, Running = e.Running, StartKey = e.KeyStart, EndKey = e.KeyEnd,
                    Lateral = RoadFormat.TrackOffset(e.Flags),
                });
            }
        Raise();
        return true;
    }

    /// <summary>The switch's own id where the tile has its record (#2063 phase 4, the same in every tile and rebuild), else the key's hash.</summary>
    protected override long SwitchAt(long nodeKey) =>
        _graph is { } g && g.Switches.TryGetValue(nodeKey, out var site) ? (long)site.Id : base.SwitchAt(nodeKey);

    /// <summary>
    /// At a node with a switch record (#2063 phase 4): the leg the train arrives along and each leg it may leave by, kept only where
    /// the record <see cref="LaneGraph.SwitchSite.Allows"/> it (a turnout trunk to straight or diverging and back, a diamond's straight
    /// pairs, a slip's far side); a facing turnout's straight leg first, its diverging leg at the record's speed; a trailing move or a
    /// diamond is plain, the switch named so the blades can show the way it is set.
    /// </summary>
    protected override bool Refine(long nodeKey, Vector3 arriving, List<TrackMove> moves)
    {
        if (_graph is not { } g || !g.Switches.TryGetValue(nodeKey, out var site)) return false;
        int from = site.LegOf(-arriving);
        if (from < 0) return false;   // the record and the geometry disagree: the geometry decides
        long id = (long)site.Id;
        for (int i = moves.Count - 1; i >= 0; i--)
        {
            var (_, d) = TrackPath.Sample(moves[i].Leg, Mathf.Min(5f, moves[i].Leg.Piece.Length));
            int to = site.LegOf(d);
            if (to < 0 || !site.Allows(from, to)) { moves.RemoveAt(i); continue; }
            var role = site.Legs[to].Role;
            moves[i] = moves[i] with
            {
                SwitchId = id,
                Role = moves.Count == 1 ? SwitchRole.Plain
                    : role == Terrain.Format.SwitchLegRole.Diverging ? SwitchRole.Diverging : SwitchRole.Straight,
                DivergingKmh = role == Terrain.Format.SwitchLegRole.Diverging ? site.DivergingKmh : 0f,
            };
        }
        if (moves.Count == 1) moves[0] = moves[0] with { Role = SwitchRole.Plain, DivergingKmh = 0f };
        // the straight route first
        moves.Sort((a, b) => (a.Role == SwitchRole.Diverging).CompareTo(b.Role == SwitchRole.Diverging));
        return true;
    }
}
