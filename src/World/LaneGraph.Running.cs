using Godot;

namespace UnitSport.World;

public sealed partial class LaneGraph
{
    /// <summary>Along-edge sample step of <see cref="JudgeRunning"/> (m), as the build's <c>RailTracks.Step</c>.</summary>
    private const float RunningStep = 5f;
    /// <summary>A parallel line track this far to one side (m, centre to centre) is the partner, as the build's <c>RailTracks.NearMin/NearMax</c>.</summary>
    private const float PartnerMin = 2.5f, PartnerMax = 6.5f;
    /// <summary>Rounds of <see cref="JudgeRunning"/>: each resolves every conflict found, a change can leave one beside it.</summary>
    private const int RunningRounds = 8;

    /// <summary>
    /// #2191: the rail edges whose direction of running <see cref="JudgeRunning"/> changed: the edge, what it was, and why
    /// ("turned": its partner lies on the other side; "none": a piece between two lines run opposite ways).
    /// </summary>
    public List<(LaneEdge Edge, sbyte Was, string Why)> RunningChanged { get; } = new();

    /// <summary>The forced conflicts <see cref="JudgeRunning"/> left (#2191: 0 in Lausanne).</summary>
    public int RunningConflictsLeft { get; private set; }

    /// <summary>
    /// #2191: the rail edges' directions of running (<c>RATR</c>) made consistent where trains run on them. The build decides a
    /// direction per TLM line from the side its partner is on; at Lausanne a few pieces between switches came out so that a train
    /// run its way had only a line run the other way ahead (every legal move: a "forced" conflict, 8 in Lausanne's throats), and
    /// it ran on the right from there. Each conflict, a directed edge and the directed edges every legal move leads onto:
    /// <list type="bullet">
    /// <item>the one whose partner lies clearly on the wrong side (samples every <see cref="RunningStep"/> m with a line track,
    /// i.e. one with a direction, <see cref="PartnerMin"/>-<see cref="PartnerMax"/> m to one side only: at least 3, twice those
    /// on the right side) is turned;</item>
    /// <item>else the shorter loses its direction: a piece where one line runs into the other (a crossover, a line merging)
    /// that a train then takes only where it leads on to a line run its way (<c>Traffic.KeepsLeft</c>).</item>
    /// </list>
    /// Then every other directed edge whose partner lies clearly on the wrong side is turned, unless that makes a conflict.
    /// An edge with an open-line block signal keeps its direction (its blocks were built for it). Without
    /// <paramref name="fix"/> the changes are listed in <see cref="RunningChanged"/> and undone.
    /// </summary>
    public void JudgeRunning(bool fix)
    {
        RunningChanged.Clear();
        var cells = LineTrackCells();
        if (cells.Count == 0) return;
        var moves = new List<(LaneEdge Edge, bool Forward)>();
        var changed = new HashSet<LaneEdge>(ReferenceEqualityComparer.Instance);
        var conflicts = new List<(LaneEdge Edge, LaneEdge Next)>();

        bool Locked(LaneEdge e)
        {
            if (!SignalsOn.TryGetValue(e, out var on)) return false;
            foreach (var s in on) if (s.Role == Terrain.Format.RailSignalRole.Block) return true;
            return false;
        }
        bool Contradicted(LaneEdge e)
        {
            var (agree, disagree) = PartnerSides(e, cells);
            return disagree >= 3 && disagree >= 2 * agree;
        }
        void Set(LaneEdge e, sbyte to, string why)
        {
            RunningChanged.Add((e, e.Running, why));
            changed.Add(e);
            e.Running = to;
        }

        for (int round = 0; round < RunningRounds; round++)
        {
            Conflicts(moves, conflicts);
            if (conflicts.Count == 0) break;
            changed.Clear();
            foreach (var (e, next) in conflicts)
            {
                if (changed.Contains(e) || changed.Contains(next) || e.Running == 0 || next.Running == 0) continue;
                if (Contradicted(e) && !Locked(e)) Set(e, (sbyte)-e.Running, "turned");
                else if (Contradicted(next) && !Locked(next)) Set(next, (sbyte)-next.Running, "turned");
                else
                {
                    var shorter = e.Length <= next.Length ? e : next;
                    if (Locked(shorter)) shorter = ReferenceEquals(shorter, e) ? next : e;
                    if (!Locked(shorter)) Set(shorter, 0, "none");
                }
            }
        }
        // the rest: an edge its partner contradicts, turned where that leaves no train forced onto the other line
        foreach (var e in Edges)
        {
            if (e.Kind != MoverKind.Train || e.Running == 0 || Locked(e) || !Contradicted(e)) continue;
            var was = e.Running;
            e.Running = (sbyte)-was;
            Conflicts(moves, conflicts);   // the whole graph: a turn reaches every station track leading onto it
            e.Running = was;
            if (conflicts.Count > 0) continue;
            Set(e, (sbyte)-was, "turned");
        }
        Conflicts(moves, conflicts);
        RunningConflictsLeft = conflicts.Count;
        if (fix) return;
        for (int i = RunningChanged.Count - 1; i >= 0; i--) RunningChanged[i].Edge.Running = RunningChanged[i].Was;
    }

    /// <summary>How far over station tracks <see cref="KeepsToLine"/> looks for the line a way leads on to (m).</summary>
    public const float KeepLeftLook = 1500f;
    /// <summary>How many station-track edges <see cref="KeepsToLine"/> visits before it gives up (#2191: 64 ran out in Lausanne's throat).</summary>
    public const int KeepLeftEdges = 512;
    private readonly List<(LaneEdge Edge, bool Forward)> _aheadMoves = new();
    private readonly Stack<(LaneEdge Edge, bool Forward, float Dist)> _aheadStack = new();
    private readonly HashSet<(LaneEdge, bool)> _aheadSeen = new();

    /// <summary>
    /// Whether a train taking <paramref name="option"/> keeps to its own line (#2063 phase 6, #2191): 1 for a running line run its
    /// way, or a station track (no direction) from which some legal way, over station tracks only, reaches such a line, a buffer
    /// stop or the loaded data's edge; 0 when the look ran out first (<see cref="KeepLeftLook"/> m or <see cref="KeepLeftEdges"/>
    /// edges): not known; -1 when every way on runs into a line run the other way, the nearest of which is <paramref name="wrong"/>.
    /// Not thread-safe: the AI trains' and <see cref="JudgeRunning"/>'s, on the graph's thread.
    /// </summary>
    public int KeepsToLine((LaneEdge Edge, bool Forward) option, out LaneEdge? wrong)
    {
        wrong = null;
        if (option.Edge.Running != 0)
        {
            if (option.Edge.Running > 0 == option.Forward) return 1;
            wrong = option.Edge;
            return -1;
        }
        bool cut = false;
        float nearest = float.MaxValue;
        _aheadStack.Clear();
        _aheadSeen.Clear();
        _aheadStack.Push((option.Edge, option.Forward, option.Edge.Length));
        while (_aheadStack.Count > 0)
        {
            var (e, f, d) = _aheadStack.Pop();
            if (!_aheadSeen.Add((e, f))) continue;
            if (d >= KeepLeftLook || _aheadSeen.Count > KeepLeftEdges)
            {
                cut = true;   // this way is not settled; another may still be
                continue;
            }
            LegalMoves((e, f), _aheadMoves);
            if (_aheadMoves.Count == 0) return 1;   // a buffer stop or the data's edge: no wrong line ahead
            foreach (var (ne, nf) in _aheadMoves)
                if (ne.Running == 0) _aheadStack.Push((ne, nf, d + ne.Length));
                else if (ne.Running > 0 == nf) return 1;
                else if (d < nearest) (nearest, wrong) = (d, ne);
        }
        if (cut) { wrong = null; return 0; }
        return -1;
    }

    /// <summary>
    /// The forced conflicts (#2191): a directed rail edge from
    /// which every legal way, run its way and over station tracks, leads onto a line run the other way (<see cref="KeepsToLine"/>):
    /// (the edge, the nearest such line).
    /// </summary>
    private void Conflicts(List<(LaneEdge Edge, bool Forward)> moves, List<(LaneEdge Edge, LaneEdge Next)> into)
    {
        into.Clear();
        void Check(LaneEdge e)
        {
            if (e.Kind != MoverKind.Train || e.Running == 0) return;
            LegalMoves((e, e.Running > 0), moves);
            if (moves.Count == 0) return;
            LaneEdge? nearest = null;
            foreach (var m in moves)
            {
                if (KeepsToLine(m, out var wrong) >= 0) return;   // a way on that keeps to its line, or one not known
                nearest ??= wrong;
            }
            into.Add((e, nearest!));
        }
        foreach (var e in Edges) Check(e);
    }

    /// <summary>The rail edges with a direction of running (line tracks) by 10 m cell: (edge, index of a segment's second point).</summary>
    private Dictionary<(int, int), List<(LaneEdge Edge, int I)>> LineTrackCells()
    {
        var cells = new Dictionary<(int, int), List<(LaneEdge Edge, int I)>>();
        foreach (var e in Edges)
        {
            if (e.Kind != MoverKind.Train || e.Running == 0) continue;
            var p = e.Points;
            for (int i = 1; i < p.Length; i++)
                for (int x = Cell10(MathF.Min(p[i - 1].X, p[i].X)); x <= Cell10(MathF.Max(p[i - 1].X, p[i].X)); x++)
                    for (int z = Cell10(MathF.Min(p[i - 1].Z, p[i].Z)); z <= Cell10(MathF.Max(p[i - 1].Z, p[i].Z)); z++)
                    {
                        if (!cells.TryGetValue((x, z), out var list)) cells[(x, z)] = list = new();
                        list.Add((e, i));
                    }
        }
        return cells;
    }

    private static int Cell10(float v) => (int)MathF.Floor(v / 10f);

    /// <summary>
    /// An edge's samples every <see cref="RunningStep"/> m with a line track in the partner band on one side only: on the right
    /// of its direction of running (it keeps left: agree) or on the left (disagree). Station tracks are not partners: one beside a
    /// line says nothing about which line it is.
    /// </summary>
    private static (int Agree, int Disagree) PartnerSides(LaneEdge e, Dictionary<(int, int), List<(LaneEdge Edge, int I)>> cells)
    {
        int agree = 0, disagree = 0;
        for (float s = Mathf.Min(RunningStep * 0.5f, e.Length * 0.5f); s < e.Length; s += RunningStep)
        {
            var (pos, tan) = e.Sample(s);
            var dir = new Vector2(tan.X, tan.Z) * e.Running;
            if (dir.LengthSquared() < 1e-6f) continue;
            dir = dir.Normalized();
            var at = new Vector2(pos.X, pos.Z);
            bool left = false, right = false;
            for (int x = Cell10(at.X - PartnerMax); x <= Cell10(at.X + PartnerMax); x++)
                for (int z = Cell10(at.Y - PartnerMax); z <= Cell10(at.Y + PartnerMax); z++)
                {
                    if (!cells.TryGetValue((x, z), out var list)) continue;
                    foreach (var (o, i) in list)
                    {
                        if (ReferenceEquals(o, e) || o.Running == 0) continue;
                        var a = new Vector2(o.Points[i - 1].X, o.Points[i - 1].Z);
                        var ab = new Vector2(o.Points[i].X, o.Points[i].Z) - a;
                        float len = ab.Length();
                        if (len < 1e-3f || MathF.Abs(ab.Dot(dir)) < 0.96f * len) continue;
                        float t = (at - a).Dot(ab) / (len * len);
                        if (t < 0f || t > 1f) continue;   // beside the segment, not past its end
                        var off = a + ab * t - at;
                        float across = dir.X * off.Y - dir.Y * off.X;   // > 0: right of the travel (x east, y south)
                        float d = MathF.Abs(across);
                        if (d < PartnerMin || d > PartnerMax) continue;
                        if (across > 0) right = true; else left = true;
                    }
                }
            if (left == right) continue;
            if (right) agree++; else disagree++;
        }
        return (agree, disagree);
    }
}
