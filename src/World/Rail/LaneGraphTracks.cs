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

    /// <summary>The track piece id a rail edge gets here (#76 T3: a service's plan names its legs by it).</summary>
    public static long PieceId(LaneEdge e) => TrackIds.Piece(e.KeyStart, e.KeyEnd, (long)Mathf.Round(e.Length * 100f));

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
                    Id = PieceId(e),
                    Kind = kind, Running = e.Running, StartKey = e.KeyStart, EndKey = e.KeyEnd,
                    Lateral = RoadFormat.TrackOffset(e.Flags),
                });
            }
        Raise();
        return true;
    }

    /// <summary>The switch record's id where the tiles have one (#2063 phase 4, <c>RNOD</c>), so the blades and the driven train agree.</summary>
    protected override long SwitchAt(long nodeKey) =>
        _graph?.Switches.TryGetValue(nodeKey, out var s) == true ? (long)s.Id : base.SwitchAt(nodeKey);

    /// <summary>At a recorded switch only its legal moves (<see cref="LaneGraph.SwitchSite.Allows"/>), legs matched by their chord 20 m out.</summary>
    protected override bool Allowed(long nodeKey, TrackLeg from, TrackLeg to)
    {
        if (_graph?.Switches.TryGetValue(nodeKey, out var site) != true) return true;
        var node = TrackPath.Sample(from, from.Piece.Length).Pos;
        int arriving = site!.LegOf(TrackPath.Sample(from, Mathf.Max(0f, from.Piece.Length - 20f)).Pos - node);
        int leaving = site.LegOf(TrackPath.Sample(to, Mathf.Min(20f, to.Piece.Length)).Pos - node);
        return arriving < 0 || site.Allows(arriving, leaving);
    }

    /// <summary>
    /// The legal moves off a recorded switch (#2135): each leaving leg's role from the record (the leg its chord 20 m out lies
    /// along), a facing turnout's straight leg first and its diverging leg at the record's <c>DivergingKmh</c>; a single move
    /// (trailing, a diamond's pair) plain, the switch still named for the blades.
    /// </summary>
    protected override bool Refine(long nodeKey, Vector3 arriving, List<TrackMove> moves)
    {
        if (_graph?.Switches.TryGetValue(nodeKey, out var site) != true || moves.Count == 0) return false;
        long id = (long)site!.Id;
        for (int i = 0; i < moves.Count; i++)
        {
            var to = moves[i].Leg;
            var node = TrackPath.Sample(to, 0f).Pos;
            int leg = site.LegOf(TrackPath.Sample(to, Mathf.Min(20f, to.Piece.Length)).Pos - node);
            bool diverging = moves.Count > 1 && leg >= 0 && site.Legs[leg].Role == Terrain.Format.SwitchLegRole.Diverging;
            moves[i] = moves[i] with
            {
                SwitchId = id,
                Role = moves.Count == 1 ? SwitchRole.Plain : diverging ? SwitchRole.Diverging : SwitchRole.Straight,
                DivergingKmh = diverging ? site.DivergingKmh : 0f,
            };
        }
        // the straight route first
        moves.Sort((a, b) => (a.Role == SwitchRole.Diverging).CompareTo(b.Role == SwitchRole.Diverging));
        return true;
    }
}
