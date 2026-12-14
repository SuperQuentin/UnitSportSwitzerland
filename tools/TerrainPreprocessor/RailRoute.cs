namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A train line's route on swissTLM3D's railway axes (#76 T1): the axes as a graph joined where their ends meet, a stop snapped
/// onto the nearest axis, and the shortest way between two snapped points that a train can run: through a node only onto an
/// axis leaving within <see cref="MaxTurnDeg"/> of the way it came (no V move through a switch's two legs), and leaving a stop
/// the way it arrived (no reversal at a stop). Pure, LV95 metres; the route is a corridor for the runtime's rail graph, not a
/// track (the axis is a double track's centre line).
/// </summary>
public sealed class RailRoute
{
    /// <summary>A train never turns sharper than this from one axis onto the next at a node (degrees).</summary>
    public const double MaxTurnDeg = 45;

    /// <summary>How far along an axis its direction at an end is read (m): a switch's vertices are noisy.</summary>
    private const double TangentM = 10;

    /// <summary>Axis ends closer than this are one node (m).</summary>
    private const double JoinM = 0.05;

    private const double CellM = 100;

    private readonly List<(double[] E, double[] N, double[] Z, double[] S)> _axes = new();
    private readonly Dictionary<(long, long), List<(int Axis, bool AtStart)>> _nodes = new();
    private readonly Dictionary<(long, long), List<(int Axis, int Seg)>> _cells = new();

    public int AxisCount => _axes.Count;

    /// <summary>Adds an axis (at least two points); its ends join every other end within <see cref="JoinM"/>.</summary>
    public void Add(double[] e, double[] n, double[] z)
    {
        if (e.Length < 2) return;
        var s = new double[e.Length];
        for (int i = 1; i < e.Length; i++) s[i] = s[i - 1] + Math.Sqrt((e[i] - e[i - 1]) * (e[i] - e[i - 1]) + (n[i] - n[i - 1]) * (n[i] - n[i - 1]));
        if (s[^1] < 1e-6) return;
        int a = _axes.Count;
        _axes.Add((e, n, z, s));
        Node(e[0], n[0]).Add((a, true));
        Node(e[^1], n[^1]).Add((a, false));
        for (int i = 1; i < e.Length; i++)
        {
            long x0 = Cell(Math.Min(e[i - 1], e[i])), x1 = Cell(Math.Max(e[i - 1], e[i]));
            long y0 = Cell(Math.Min(n[i - 1], n[i])), y1 = Cell(Math.Max(n[i - 1], n[i]));
            for (long x = x0; x <= x1; x++)
                for (long y = y0; y <= y1; y++)
                {
                    if (!_cells.TryGetValue((x, y), out var list)) _cells[(x, y)] = list = new();
                    list.Add((a, i));
                }
        }
    }

    private static long Cell(double v) => (long)Math.Floor(v / CellM);

    private List<(int Axis, bool AtStart)> Node(double e, double n)
    {
        var key = ((long)Math.Round(e / JoinM), (long)Math.Round(n / JoinM));
        if (!_nodes.TryGetValue(key, out var list)) _nodes[key] = list = new();
        return list;
    }

    private List<(int Axis, bool AtStart)> NodeAt(int axis, bool atEnd)
    {
        var (e, n, _, _) = _axes[axis];
        int i = atEnd ? e.Length - 1 : 0;
        return _nodes[((long)Math.Round(e[i] / JoinM), (long)Math.Round(n[i] / JoinM))];
    }

    /// <summary>A point on an axis: its index and the distance along it from its first point (m).</summary>
    public readonly record struct Place(int Axis, double At);

    /// <summary>The nearest axis point within <paramref name="reach"/> m of (e, n), and how far it is; null when none is.</summary>
    public (Place Place, double Off)? Snap(double e, double n, double reach)
    {
        (Place, double)? best = null;
        double bestD = reach;
        for (long x = Cell(e - reach); x <= Cell(e + reach); x++)
            for (long y = Cell(n - reach); y <= Cell(n + reach); y++)
            {
                if (!_cells.TryGetValue((x, y), out var list)) continue;
                foreach (var (a, i) in list)
                {
                    var (ae, an, _, s) = _axes[a];
                    double dx = ae[i] - ae[i - 1], dy = an[i] - an[i - 1], l2 = dx * dx + dy * dy;
                    double t = l2 < 1e-12 ? 0 : Math.Clamp(((e - ae[i - 1]) * dx + (n - an[i - 1]) * dy) / l2, 0, 1);
                    double px = ae[i - 1] + dx * t - e, py = an[i - 1] + dy * t - n;
                    double d = Math.Sqrt(px * px + py * py);
                    if (d < bestD) (bestD, best) = (d, (new Place(a, s[i - 1] + (s[i] - s[i - 1]) * t), d));
                }
            }
        return best;
    }

    /// <summary>The point and the unit direction (of increasing distance) at a place.</summary>
    public (double E, double N, double Z, double De, double Dn) At(Place p)
    {
        var (e, n, z, s) = _axes[p.Axis];
        int i = 1;
        while (i < s.Length - 1 && s[i] < p.At) i++;
        double span = s[i] - s[i - 1];
        double t = span > 1e-9 ? Math.Clamp((p.At - s[i - 1]) / span, 0, 1) : 0;
        double de = (e[i] - e[i - 1]) / Math.Max(span, 1e-9), dn = (n[i] - n[i - 1]) / Math.Max(span, 1e-9);
        return (e[i - 1] + (e[i] - e[i - 1]) * t, n[i - 1] + (n[i] - n[i - 1]) * t, z[i - 1] + (z[i] - z[i - 1]) * t, de, dn);
    }

    /// <summary>The unit direction of travel along an axis, read <see cref="TangentM"/> m in from an end: leaving its start (forward) or arriving at its end.</summary>
    private (double E, double N) EndTangent(int axis, bool atEnd)
    {
        double len = _axes[axis].S[^1];
        double d = Math.Min(TangentM, len);
        var a = At(new Place(axis, atEnd ? len - d : 0));
        var b = At(new Place(axis, atEnd ? len : d));
        double de = b.E - a.E, dn = b.N - a.N, l = Math.Sqrt(de * de + dn * dn);
        return l < 1e-9 ? (0, 0) : (de / l, dn / l);
    }

    /// <summary>
    /// The shortest way a train runs from <paramref name="from"/> to <paramref name="to"/> as points (E, N, Z), first to last;
    /// leaving <paramref name="from"/> within 90 degrees of <paramref name="heading"/> when given (the way it arrived). Null when
    /// there is none within <paramref name="maxM"/> m.
    /// </summary>
    public List<(double E, double N, double Z)>? Path(Place from, Place to, (double E, double N)? heading, double maxM)
    {
        double cos = Math.Cos(MaxTurnDeg * Math.PI / 180);
        var (_, _, _, fde, fdn) = At(from);
        bool OkStart(bool forward) => heading is not { } h || (forward ? 1 : -1) * (fde * h.E + fdn * h.N) >= 0;

        double best = double.MaxValue;
        (int Axis, bool Fwd)? bestLast = null;
        bool direct = false;
        // the same axis, in a direction allowed
        if (from.Axis == to.Axis)
        {
            bool fwd = to.At >= from.At;
            if (OkStart(fwd)) { best = Math.Abs(to.At - from.At); direct = true; }
        }
        var dist = new Dictionary<(int, bool), double>();
        var prev = new Dictionary<(int, bool), (int, bool)?>();
        var queue = new PriorityQueue<(int Axis, bool Fwd), double>();
        double len0 = _axes[from.Axis].S[^1];
        foreach (bool fwd in new[] { true, false })
        {
            if (!OkStart(fwd)) continue;
            double c = fwd ? len0 - from.At : from.At;   // to the axis's far end that way
            dist[(from.Axis, fwd)] = c;
            prev[(from.Axis, fwd)] = null;
            queue.Enqueue((from.Axis, fwd), c);
        }
        while (queue.TryDequeue(out var st, out double c))
        {
            if (c > dist[st] + 1e-9 || c >= best || c > maxM) continue;
            // arriving: forward at the axis's end, backward at its start
            var tangentIn = st.Fwd ? EndTangent(st.Axis, true) : Negate(EndTangent(st.Axis, false));
            foreach (var (b, atStart) in NodeAt(st.Axis, st.Fwd))
            {
                if (b == st.Axis) continue;
                bool fwd = atStart;
                var tangentOut = fwd ? EndTangent(b, false) : Negate(EndTangent(b, true));
                if (tangentIn.E * tangentOut.E + tangentIn.N * tangentOut.N < cos) continue;
                double lenB = _axes[b].S[^1];
                if (b == to.Axis)
                {
                    double total = c + (fwd ? to.At : lenB - to.At);
                    if (total < best) { best = total; bestLast = st; direct = false; }
                }
                double nc = c + lenB;
                if (dist.TryGetValue((b, fwd), out double old) && old <= nc) continue;
                dist[(b, fwd)] = nc;
                prev[(b, fwd)] = st;
                queue.Enqueue((b, fwd), nc);
            }
        }
        if (best == double.MaxValue) return null;
        var points = new List<(double E, double N, double Z)>();
        if (direct)
        {
            Piece(points, from.Axis, from.At, to.At);
            return points;
        }
        // the chain of axes back from the last one before the target's
        var chain = new List<(int Axis, bool Fwd)>();
        for ((int, bool)? s = bestLast; s is { } x; s = prev[x]) chain.Add(x);
        chain.Reverse();
        for (int k = 0; k < chain.Count; k++)
        {
            var (a, fwd) = chain[k];
            double len = _axes[a].S[^1];
            double s0 = k == 0 ? from.At : fwd ? 0 : len;
            Piece(points, a, s0, fwd ? len : 0);
        }
        // the target's axis, entered at the end the last one met
        var (la, lf) = chain[^1];
        var entry = NodeAt(la, lf).First(x => x.Axis == to.Axis);
        double lenT = _axes[to.Axis].S[^1];
        Piece(points, to.Axis, entry.AtStart ? 0 : lenT, to.At);
        return points;
    }

    private static (double E, double N) Negate((double E, double N) v) => (-v.E, -v.N);

    /// <summary>Appends the axis's points from <paramref name="s0"/> to <paramref name="s1"/> (either way), both ends included, no repeat of the last point.</summary>
    private void Piece(List<(double E, double N, double Z)> into, int axis, double s0, double s1)
    {
        var (e, n, z, s) = _axes[axis];
        void Put((double E, double N, double Z) p)
        {
            if (into.Count > 0 && Math.Abs(into[^1].E - p.E) < 1e-6 && Math.Abs(into[^1].N - p.N) < 1e-6) return;
            into.Add(p);
        }
        var a = At(new Place(axis, s0));
        Put((a.E, a.N, a.Z));
        if (s1 >= s0)
        {
            for (int i = 0; i < s.Length; i++) if (s[i] > s0 && s[i] < s1) Put((e[i], n[i], z[i]));
        }
        else
        {
            for (int i = s.Length - 1; i >= 0; i--) if (s[i] < s0 && s[i] > s1) Put((e[i], n[i], z[i]));
        }
        var b = At(new Place(axis, s1));
        Put((b.E, b.N, b.Z));
    }

    /// <summary>
    /// <paramref name="points"/> resampled every <paramref name="stepM"/> m along it, with each kept point's distance along the
    /// original line (so a distance measured on the original stays valid); the last point always kept.
    /// </summary>
    public static List<(double E, double N, double Z, double D)> Resample(List<(double E, double N, double Z)> points, double stepM)
    {
        var result = new List<(double E, double N, double Z, double D)>();
        if (points.Count == 0) return result;
        result.Add((points[0].E, points[0].N, points[0].Z, 0));
        double d = 0, next = stepM;
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            double l = Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N));
            while (next <= d + l && l > 1e-9)
            {
                double t = (next - d) / l;
                result.Add((a.E + (b.E - a.E) * t, a.N + (b.N - a.N) * t, a.Z + (b.Z - a.Z) * t, next));
                next += stepM;
            }
            d += l;
        }
        if (d - result[^1].D > 1e-6) result.Add((points[^1].E, points[^1].N, points[^1].Z, d));
        return result;
    }

    /// <summary>The length of a polyline in plan (m).</summary>
    public static double Length(List<(double E, double N, double Z)> points)
    {
        double d = 0;
        for (int i = 1; i < points.Count; i++)
            d += Math.Sqrt((points[i].E - points[i - 1].E) * (points[i].E - points[i - 1].E) + (points[i].N - points[i - 1].N) * (points[i].N - points[i - 1].N));
        return d;
    }
}
