using Godot;

namespace UnitSport.World.Rail;

/// <summary>
/// A track as a polyline (#71): its points in world space, their running lengths, and the line speed at each point (from the
/// network's limit, else the class and the curve). The base of today's two networks' pieces.
/// </summary>
public class PolylinePiece : ITrackPiece
{
    public required Vector3[] Points { get; init; }
    public required float[] Cumulative { get; init; }
    /// <summary>The limit at each point (km/h).</summary>
    public required float[] Limits { get; init; }
    public required long Id { get; init; }
    public long TrackId { get; init; }
    public TrackKind Kind { get; init; }
    public int Running { get; init; }
    public required long StartKey { get; init; }
    public required long EndKey { get; init; }
    /// <summary>
    /// Metres right of the line, in the direction of travel, of the track the train runs on: an old tile's double-track axis
    /// (<c>RoadFormat.TrackOffset</c>, as the AI trains run); 0 on a tile with one line per track (#2076) and on a fixture.
    /// </summary>
    public float Lateral { get; init; }

    public float Length => Cumulative[^1];

    public (Vector3 Pos, Vector3 Dir) Sample(float s)
    {
        int n = Points.Length;
        if (s <= 0) return (Points[0], Dir(0));
        if (s >= Length) return (Points[n - 1], Dir(n - 2));
        int i = Index(s);
        float span = Cumulative[i + 1] - Cumulative[i];
        float t = span > 1e-5f ? (s - Cumulative[i]) / span : 0f;
        return (Points[i].Lerp(Points[i + 1], t), Dir(i));
    }

    public float LimitKmh(float s) => Limits[Mathf.Clamp(Index(s), 0, Limits.Length - 1)];

    private int Index(float s)
    {
        int lo = 0, hi = Points.Length - 1;
        while (lo < hi - 1)
        {
            int mid = (lo + hi) / 2;
            if (Cumulative[mid] <= s) lo = mid; else hi = mid;
        }
        return lo;
    }

    private Vector3 Dir(int i)
    {
        var d = Points[i + 1] - Points[i];
        return d.LengthSquared() > 1e-8f ? d.Normalized() : Vector3.Forward;
    }

    /// <summary>Moves it with the world origin (its points shared with nothing else: a fixture's).</summary>
    public void Shift(Func<Vector3, Vector3> move)
    {
        for (int i = 0; i < Points.Length; i++) Points[i] = move(Points[i]);
    }

    /// <summary>The running lengths of <paramref name="points"/>.</summary>
    public static float[] Lengths(Vector3[] points)
    {
        var cum = new float[points.Length];
        for (int i = 1; i < points.Length; i++) cum[i] = cum[i - 1] + points[i].DistanceTo(points[i - 1]);
        return cum;
    }

    /// <summary>
    /// The speed a train may take each point at (km/h): <paramref name="top"/> capped by the curve there (its heading change over
    /// 40 m, 1.0 m/s² sideways: a curve of 400 m is taken at 72 km/h), in 5 km/h steps. A piece with a known limit uses that instead.
    /// </summary>
    public static float[] CurveLimits(Vector3[] points, float[] cum, float top)
    {
        var lim = new float[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            int a = i, b = i;
            while (a > 0 && cum[i] - cum[a] < 20f) a--;
            while (b < points.Length - 1 && cum[b] - cum[i] < 20f) b++;
            float v = top / 3.6f;
            if (a < i && b > i)
            {
                var d0 = Flat(points[i] - points[a]);
                var d1 = Flat(points[b] - points[i]);
                float turn = d0.AngleTo(d1);
                float len = cum[b] - cum[a];
                if (turn > 1e-3f) v = Mathf.Min(v, Mathf.Sqrt(1.0f * len / turn));
            }
            lim[i] = Mathf.Max(15f, Mathf.Floor(v * 3.6f / 5f) * 5f);
        }
        return lim;
    }

    private static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
}

/// <summary>
/// A track network over pieces joined at node keys (#71): the legal moves off a piece's end are the pieces leaving that node
/// within 60° of straight on (the AI trains' rule, so never from one branch of a switch into the other), the straightest
/// first. Where more than one leaves it is a switch, its id from the node's key and its diverging speed from the branch's curve.
/// </summary>
public abstract class GraphTracks : ITrackNetwork
{
    protected readonly Dictionary<long, List<(PolylinePiece Piece, bool AtStart)>> Nodes = new();
    protected readonly Dictionary<long, PolylinePiece> ById = new();
    protected readonly List<PolylinePiece> Pieces = new();

    public abstract Core.OriginFrame Frame { get; }
    public event Action? Rebuilt;

    /// <summary>
    /// How many times it was rebuilt (#2135): every user of one shared network (the driven train, its copies, the parked trains)
    /// tells a rebuild by it, where only the first to call <see cref="LaneGraphTracks.Refresh"/> would have been told.
    /// </summary>
    public int Generation { get; private set; }

    protected void Raise()
    {
        Generation++;
        Rebuilt?.Invoke();
    }

    protected void Clear()
    {
        Nodes.Clear();
        ById.Clear();
        Pieces.Clear();
    }

    protected void AddPiece(PolylinePiece p)
    {
        if (p.Length < 0.5f || !ById.TryAdd(p.Id, p)) return;
        Pieces.Add(p);
        Link(p.StartKey, p, true);
        Link(p.EndKey, p, false);
    }

    private void Link(long key, PolylinePiece p, bool atStart)
    {
        if (!Nodes.TryGetValue(key, out var list)) Nodes[key] = list = new();
        list.Add((p, atStart));
    }

    public bool Resolve(long id, out ITrackPiece piece)
    {
        bool found = ById.TryGetValue(id, out var p);
        piece = p!;
        return found;
    }

    public TrackSpot? Nearest(Vector3 world, float within)
    {
        PolylinePiece? best = null;
        float bestD = within * within, bestS = 0f;
        foreach (var p in Pieces)
            for (int i = 0; i + 1 < p.Points.Length; i++)
            {
                var a = p.Points[i];
                var ab = p.Points[i + 1] - a;
                float t = ab.LengthSquared() > 1e-8f ? Mathf.Clamp((world - a).Dot(ab) / ab.LengthSquared(), 0f, 1f) : 0f;
                float d = (a + ab * t).DistanceSquaredTo(world);
                if (d < bestD) { bestD = d; best = p; bestS = p.Cumulative[i] + t * (p.Cumulative[i + 1] - p.Cumulative[i]); }
            }
        return best is null ? null : new TrackSpot(new TrackLeg(best, true), bestS);
    }

    public void Next(TrackLeg leg, List<TrackMove> into)
    {
        into.Clear();
        var piece = (PolylinePiece)leg.Piece;
        long key = leg.Forward ? piece.EndKey : piece.StartKey;
        if (!Nodes.TryGetValue(key, out var here)) return;
        var (_, dir) = TrackPath.Sample(leg, leg.Piece.Length);
        dir = Flat(dir);
        foreach (var (p, atStart) in here)
        {
            if (ReferenceEquals(p, piece)) continue;
            var next = new TrackLeg(p, atStart);
            var (_, d) = TrackPath.Sample(next, Mathf.Min(5f, p.Length));
            float dot = dir.Dot(Flat(d));
            if (dot > 0.5f && Allowed(key, leg, next)) into.Add(new TrackMove(next, SwitchRole.Plain, 0, dot));
        }
        // a node with a switch record (#2063 phase 4): the roles and the diverging speed from the record, not the curve's guess
        if (Refine(key, dir, into)) return;
        if (into.Count < 2)
        {
            if (into.Count == 1) into[0] = into[0] with { DivergingKmh = 0f };
            return;
        }
        // a facing switch: the straightest is its straight route, the rest diverge at the speed their curve allows
        into.Sort((a, b) => b.DivergingKmh.CompareTo(a.DivergingKmh));
        long sw = SwitchAt(key);
        for (int i = 0; i < into.Count; i++)
            into[i] = i == 0
                ? into[i] with { Role = SwitchRole.Straight, SwitchId = sw, DivergingKmh = 0f }
                : into[i] with { Role = SwitchRole.Diverging, SwitchId = sw, DivergingKmh = DivergingSpeed(dir, into[i].Leg) };
    }

    /// <summary>
    /// The id of the switch at <paramref name="nodeKey"/>: a hash of the key here; a network with switch records (#2063 phase 4,
    /// <c>LaneGraph.Switches[key].Id</c>) answers its record's id, so the blades and the driven train name a switch alike.
    /// </summary>
    protected virtual long SwitchAt(long nodeKey) => TrackIds.Switch(nodeKey);

    /// <summary>
    /// Whether a train arriving along <paramref name="from"/> may leave the node at <paramref name="nodeKey"/> along <paramref name="to"/>
    /// beyond the straight-on rule: a network with switch records (#2063 phase 4) answers from the switch's legs (never straight to
    /// diverging, a diamond's own pairs); true here.
    /// </summary>
    protected virtual bool Allowed(long nodeKey, TrackLeg from, TrackLeg to) => true;

    /// <summary>
    /// A network with switch records sets the legal moves' roles, id and speed off a recorded node (#2135): a facing turnout's
    /// straight leg first, its diverging leg at the record's speed, trailing and diamond moves plain (still named); returns true.
    /// False: no record here, the geometry decides (the straightest first, the speed from the branch's curve).
    /// </summary>
    protected virtual bool Refine(long nodeKey, Vector3 arriving, List<TrackMove> moves) => false;

    /// <summary>
    /// A branch's speed from its curve over its first 25 m against the line it leaves (the radius of the arc that turns that
    /// much in that length), at the SBB turnout table's ~0.5 m/s² sideways (R 190 m: 30 km/h, 500 m: 60, 1,200 m: 90), in 10s.
    /// </summary>
    public static float DivergingSpeed(Vector3 dir, TrackLeg branch)
    {
        float len = Mathf.Min(25f, branch.Piece.Length);
        var (_, end) = TrackPath.Sample(branch, len);
        float turn = Flat(dir).AngleTo(Flat(end));
        if (turn < 1e-3f) return 0f;
        float r = len / turn;
        float kmh = Mathf.Sqrt(0.5f * r) * 3.6f;
        return Mathf.Clamp(Mathf.Floor(kmh / 10f) * 10f, 20f, 160f);
    }

    private static Vector3 Flat(Vector3 v)
    {
        var f = new Vector3(v.X, 0, v.Z);
        return f.LengthSquared() > 1e-8f ? f.Normalized() : Vector3.Forward;
    }
}
