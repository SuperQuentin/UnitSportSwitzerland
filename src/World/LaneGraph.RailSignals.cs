using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

public sealed partial class LaneGraph
{
    /// <summary>
    /// A railway signal (#2063 phase 6, <c>RSIG</c>) on the rail graph, moved with it: where it stands in world space, the direction
    /// of the trains it faces, and its place on an edge (<see cref="Arc"/> m along the edge's drawing; <see cref="Forward"/>: the
    /// trains it faces run along the drawing). <see cref="Edge"/> is null where no loaded rail edge passes within a metre.
    /// </summary>
    public sealed class RailSignalSite(RoadTileSignal record)
    {
        public ulong Id { get; } = record.Id;
        public string Name { get; } = record.Name;
        public RailSignalKind Kind { get; } = record.Kind;
        public RailSignalRole Role { get; } = record.Role;
        public ulong StationId { get; } = record.StationId;
        public PlatformSide Side { get; } = record.Side;
        public float Offset { get; } = record.Offset;
        public bool Osm { get; } = record.Osm;
        public Vector3 At { get; set; }
        public Vector3 Dir { get; set; }
        public LaneEdge? Edge { get; set; }
        public float Arc { get; set; }
        public bool Forward { get; set; }

        /// <summary>Metres along the travel of a train on the edge one way (the arc it reaches the signal at).</summary>
        public float TravelArc => Edge is null ? 0f : Forward ? Arc : Edge.Length - Arc;
    }

    /// <summary>The fields of a tile's signal record a site keeps.</summary>
    public readonly record struct RoadTileSignal(ulong Id, string Name, RailSignalKind Kind, RailSignalRole Role, ulong StationId, PlatformSide Side, float Offset, bool Osm);

    /// <summary>
    /// A block (#2063 phase 6): the track from its entry signal to the next signal of the same direction over every legal branch
    /// (a station's tracks after its entry signal, the open line to the next block signal), as pieces of edges (metres along each
    /// edge's drawing). Its id is its entry signal's. Built with the graph; a block running off the loaded rails ends there.
    /// </summary>
    public sealed class RailBlock(RailSignalSite entry)
    {
        public RailSignalSite Entry { get; } = entry;
        public ulong Id => Entry.Id;
        public List<(LaneEdge Edge, float From, float To)> Pieces { get; } = new();
        /// <summary>The signals ending it (facing the same way).</summary>
        public List<RailSignalSite> Exits { get; } = new();
        public float Length { get; set; }
    }

    /// <summary>The loaded tiles' railway signals placed on the rail edges (#2063 phase 6); empty on an older tile or another graph.</summary>
    public List<RailSignalSite> RailSignals { get; } = new();

    /// <summary>The signals on each rail edge.</summary>
    public Dictionary<LaneEdge, List<RailSignalSite>> SignalsOn { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The blocks, one per placed signal.</summary>
    public List<RailBlock> RailBlocks { get; } = new();

    /// <summary>The edges some block covers (signalled track; an older tile's have none).</summary>
    public HashSet<LaneEdge> SignalledEdges { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>A block is walked this far at most (m): a single track's runs station to station.</summary>
    public const float BlockMax = 6000f;

    /// <summary>A block's walk stops past this many edge pieces: one from the last signal of the data runs on over every branch of unsignalled track.</summary>
    public const int BlockMaxPieces = 200;

    private const float SignalOnEdge = 1.0f, SignalCell = 25f;

    private static void CollectRailSignals(LaneGraph g, IEnumerable<RoadTile> tiles, OriginFrame origin)
    {
        foreach (var tile in tiles)
        {
            if (tile.RailSignals.Count == 0) continue;
            var place = TilePlace.Of(origin, tile);
            foreach (var s in tile.RailSignals)
            {
                var at = place.World(s.X, s.Y, s.Z);
                var dir = place.World(s.X + s.DirX, s.Y, s.Z + s.DirZ) - at;
                dir.Y = 0;
                g.RailSignals.Add(new RailSignalSite(new RoadTileSignal(s.SignalId, s.Name, s.Kind, s.Role, s.StationId, s.Side, s.Offset,
                    (s.Flags & RailSignalFlags.Osm) != 0)) { At = at, Dir = dir.LengthSquared() > 1e-8f ? dir.Normalized() : Vector3.Forward });
            }
        }
        if (g.RailSignals.Count == 0) return;
        // each signal onto the nearest rail edge within a metre: a grid of the edges' pieces near a signal
        var cells = new Dictionary<(int, int), List<(LaneEdge Edge, int I)>>();
        (int, int) CellOf(Vector3 p) => (Mathf.FloorToInt(p.X / SignalCell), Mathf.FloorToInt(p.Z / SignalCell));
        var wanted = new HashSet<(int, int)>();
        foreach (var s in g.RailSignals)
        {
            var (sx, sz) = CellOf(s.At);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++) wanted.Add((sx + dx, sz + dz));
        }
        foreach (var e in g.Edges)
        {
            if (e.Class != RoadClass.Railway) continue;
            for (int i = 1; i < e.Points.Length; i++)
            {
                var (a, b) = (CellOf(e.Points[i - 1]), CellOf(e.Points[i]));
                for (int x = Math.Min(a.Item1, b.Item1); x <= Math.Max(a.Item1, b.Item1); x++)
                    for (int z = Math.Min(a.Item2, b.Item2); z <= Math.Max(a.Item2, b.Item2); z++)
                    {
                        if (!wanted.Contains((x, z))) continue;
                        if (!cells.TryGetValue((x, z), out var l)) cells[(x, z)] = l = new();
                        l.Add((e, i));
                    }
            }
        }
        foreach (var s in g.RailSignals)
        {
            var (cx, cz) = CellOf(s.At);
            float best = SignalOnEdge;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!cells.TryGetValue((cx + dx, cz + dz), out var l)) continue;
                    foreach (var (e, i) in l)
                    {
                        var a = e.Points[i - 1];
                        var ab = e.Points[i] - a;
                        var flat = new Vector3(ab.X, 0, ab.Z);
                        float l2 = flat.LengthSquared();
                        if (l2 < 1e-8f) continue;
                        float t = Mathf.Clamp(new Vector3(s.At.X - a.X, 0, s.At.Z - a.Z).Dot(flat) / l2, 0f, 1f);
                        var foot = a + ab * t;
                        float d = new Vector2(foot.X - s.At.X, foot.Z - s.At.Z).Length();
                        if (d >= best) continue;
                        best = d;
                        s.Edge = e;
                        s.Arc = e.Cumulative[i - 1] + t * (e.Cumulative[i] - e.Cumulative[i - 1]);
                        s.Forward = flat.Dot(s.Dir) >= 0;
                    }
                }
            if (s.Edge is null) continue;
            if (!g.SignalsOn.TryGetValue(s.Edge, out var on)) g.SignalsOn[s.Edge] = on = new();
            on.Add(s);
        }
        var moves = new List<(LaneEdge Edge, bool Forward)>();
        foreach (var s in g.RailSignals)
            if (s.Edge is not null) g.RailBlocks.Add(g.WalkBlock(s, moves));
        foreach (var b in g.RailBlocks)
            foreach (var (e, _, _) in b.Pieces) g.SignalledEdges.Add(e);
    }

    /// <summary>The block a signal guards: every legal branch from it on to the next signal facing the same way.</summary>
    private RailBlock WalkBlock(RailSignalSite entry, List<(LaneEdge Edge, bool Forward)> moves)
    {
        var block = new RailBlock(entry);
        var seen = new HashSet<(LaneEdge, bool)>();
        var stack = new Stack<(LaneEdge Edge, bool Forward, float From, float Dist)>();
        stack.Push((entry.Edge!, entry.Forward, entry.TravelArc, 0f));
        while (stack.Count > 0 && block.Pieces.Count < BlockMaxPieces)
        {
            var (edge, fwd, from, dist) = stack.Pop();
            if (!seen.Add((edge, fwd))) continue;
            // the next signal of this direction on this edge past where the walk entered it
            float to = edge.Length;
            RailSignalSite? exit = null;
            if (SignalsOn.TryGetValue(edge, out var on))
                foreach (var s in on)
                {
                    if (s.Forward != fwd || ReferenceEquals(s, entry)) continue;
                    float at = s.TravelArc;
                    if (at > from + 0.01f && at < to) (to, exit) = (at, s);
                }
            // pieces along the edge's drawing
            float a = fwd ? from : edge.Length - to, b = fwd ? to : edge.Length - from;
            block.Pieces.Add((edge, a, b));
            block.Length += to - from;
            if (exit is not null)
            {
                if (!block.Exits.Contains(exit)) block.Exits.Add(exit);
                continue;
            }
            float end = dist + (to - from);
            if (end >= BlockMax) continue;
            LegalMoves((edge, fwd), moves);
            foreach (var m in moves) stack.Push((m.Edge, m.Forward, 0f, end));
        }
        return block;
    }

    /// <summary>
    /// The legal moves off a rail leg's far end into <paramref name="into"/> (cleared first): at a recorded switch (#2063 phase 4)
    /// only those its kind allows from the leg the train arrives along (legs told apart by their chord 20 m out); elsewhere the
    /// ways carrying on within 60°. Returns the arriving leg's index at a recorded switch, -1 at one it could not match, -2 where
    /// there is none.
    /// </summary>
    public int LegalMoves((LaneEdge Edge, bool Forward) leg, List<(LaneEdge Edge, bool Forward)> into)
    {
        into.Clear();
        long key = leg.Forward ? leg.Edge.KeyEnd : leg.Edge.KeyStart;
        var (_, dir) = leg.Edge.Sample(leg.Forward ? leg.Edge.Length : 0f);
        if (!leg.Forward) dir = -dir;
        var site = Switches.GetValueOrDefault(key);
        var node = leg.Edge.Sample(leg.Forward ? leg.Edge.Length : 0f).Pos;
        int arriving = site?.LegOf(leg.Edge.Sample(leg.Forward ? Math.Max(0f, leg.Edge.Length - 20f) : Math.Min(leg.Edge.Length, 20f)).Pos - node) ?? -1;
        foreach (var o in Leaving(key))
        {
            if (o.Edge == leg.Edge) continue;
            var (_, t) = o.Edge.Sample(o.Forward ? 0f : o.Edge.Length);
            var outDir = o.Forward ? t : -t;
            if (site is not null && arriving >= 0)
            {
                var far = o.Edge.Sample(o.Forward ? Math.Min(o.Edge.Length, 20f) : Math.Max(0f, o.Edge.Length - 20f)).Pos;
                if (site.Allows(arriving, site.LegOf(far - node))) into.Add(o);
                continue;
            }
            if (outDir.Dot(dir) > 0.5f) into.Add(o);
        }
        return site is null ? -2 : arriving;
    }

    private void ShiftRailSignals(OriginShift shift)
    {
        foreach (var s in RailSignals)
        {
            s.At = shift.Point(s.At);
            s.Dir = shift.Direction(s.Dir).Normalized();
        }
    }
}
