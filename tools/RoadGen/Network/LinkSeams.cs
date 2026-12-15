namespace UnitSport.Tools.RoadGen.Network;

using UnitSport.Terrain.Format;

/// <summary>
/// Stub links between motorway roads (#2300). swissTLM3D sometimes joins a ramp to the motorway it leaves or enters through a
/// few metres of <c>Verbindung</c> (<see cref="RoadClass.Link"/>, 3 m wide): at Perly the 1-lane ramp to Genève-La Praille hangs
/// off a 6 m one where the 2-lane branch splits, and on the A1a bridge another one joins a bridge ramp at ground level. Built as
/// a road of its own, the stub is a fourth arm of the fork: a minor road with a kerb arc and a sidewalk scrap, the ramp hung off
/// its far end apart from the fork, and on a bridge a ground piece that keeps the bridge ramp off the bridge's node (the two
/// decks overlap with their parapets crossing).
///
/// <para>
/// Such a stub is a seam in the data, not a road: a <see cref="RoadClass.Link"/> no longer than <see cref="MaxLength"/> whose
/// both ends meet only motorways, expressways and ramps (and at least one of them at each end) is dropped, and every such
/// road at its far end (the end with fewer of them) has its end moved onto the node at the other, so they meet the others
/// there, on their own layer.
/// </para>
/// </summary>
public static class LinkSeams
{
    /// <summary>The longest stub taken for a seam, m (Perly's run from 0.8 to 15.7; the one joining the A1 to its fork's branch is 13.6).</summary>
    public const double MaxLength = 16;
    /// <summary>Over at least this (m), and over <see cref="EasePerM"/> times the stub's length, a road's moved end eases back onto its own line.</summary>
    public const double EaseM = 30, EasePerM = 3;
    /// <summary>Ends this close meet (the network's snap).</summary>
    private const double Snap = 0.75;

    private static bool IsHighSpeed(RoadSegment s) => s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp;

    private static (double X, double Z) End(RoadSegment s, bool start)
    {
        int i = start ? 0 : (s.PointCount - 1) * 3;
        return (s.Points[i], s.Points[i + 2]);
    }

    private static double Dist((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static double Length(RoadSegment s)
    {
        double l = 0;
        for (int i = 1; i < s.PointCount; i++)
            l += Dist((s.Points[(i - 1) * 3], s.Points[(i - 1) * 3 + 2]), (s.Points[i * 3], s.Points[i * 3 + 2]));
        return l;
    }

    /// <summary>Drops the stubs and joins their geometry onto the roads at their far ends; returns how many stubs went.</summary>
    public static int Collapse(List<CrossSectionPlanner.Line> lines, CrossSectionPlanner.Stats stats)
    {
        int dropped = 0;
        for (int k = 0; k < lines.Count; k++)
        {
            var link = lines[k].Segment;
            if (link.Class != RoadClass.Link || link.PointCount < 2 || Length(link) > MaxLength) continue;
            var a = End(link, true);
            var b = End(link, false);
            // every line with an end at either end of the stub
            var atA = new List<(int Line, bool Start)>();
            var atB = new List<(int Line, bool Start)>();
            bool other = false;
            for (int j = 0; j < lines.Count && !other; j++)
            {
                if (j == k) continue;
                var s = lines[j].Segment;
                if (s.PointCount < 2) continue;
                foreach (bool start in (ReadOnlySpan<bool>)[true, false])
                {
                    var e = End(s, start);
                    bool nearA = Dist(e, a) <= Snap, nearB = Dist(e, b) <= Snap;
                    if (!nearA && !nearB) continue;
                    if (!IsHighSpeed(s)) { other = true; break; }
                    (nearA ? atA : atB).Add((j, start));
                }
            }
            if (other || atA.Count == 0 || atB.Count == 0) continue;
            // the far end: the one fewer roads meet at (the node of the fork is the other)
            bool farIsB = atB.Count <= atA.Count;
            var far = farIsB ? atB : atA;
            var near = farIsB ? atA : atB;
            // the node, at its height (a road ending there)
            var nodeRoad = lines[near[0].Line].Segment;
            int ni = near[0].Start ? 0 : (nodeRoad.PointCount - 1) * 3;
            float nx = nodeRoad.Points[ni], ny = nodeRoad.Points[ni + 1], nz = nodeRoad.Points[ni + 2];
            double ease = Math.Max(EaseM, EasePerM * Length(link));
            foreach (var (j, start) in far)
            {
                var s = lines[j].Segment;
                // the road's end moved onto the node, the move eased out along its first metres (as the motorway offset drags a
                // ramp, CrossSectionPlanner.TaperM): its heading barely turns; a bridge road keeps its own height
                var pts = Dragged(s.Points, start, nx, nz, ease);
                int fi = start ? 0 : pts.Length - 3;
                if ((s.Flags & RoadFlags.Bridge) == (nodeRoad.Flags & RoadFlags.Bridge)) pts[fi + 1] = ny;
                var old = lines[j];
                lines[j] = new CrossSectionPlanner.Line
                {
                    Tile = old.Tile, Key = old.Key, Write = old.Write,
                    Segment = new RoadSegment
                    {
                        Class = s.Class, Surface = s.Surface, Flags = s.Flags, Width = s.Width, Points = pts,
                        Attributes = s.Attributes, Rail = s.Rail,
                    },
                };
            }
            if (lines[k].Write) { stats.SeamLinks++; stats.SeamEnds += far.Count; }
            lines.RemoveAt(k);
            k--;
            dropped++;
        }
        return dropped;
    }

    /// <summary>
    /// The points with the end at <paramref name="start"/> (else the last) moved to (x, z), the move falling off linearly to nothing
    /// <paramref name="ease"/> m along the line (a point put in there where no point is: the rest stay where they were).
    /// </summary>
    internal static float[] Dragged(float[] points, bool start, float x, float z, double ease)
    {
        int n = points.Length / 3;
        var p = new List<(float X, float Y, float Z)>(n + 1);
        for (int i = 0; i < n; i++) p.Add((points[i * 3], points[i * 3 + 1], points[i * 3 + 2]));
        if (!start) p.Reverse();
        float dx = x - p[0].X, dz = z - p[0].Z;
        var o = new List<(float X, float Y, float Z)>(n + 1);
        double s = 0;
        bool done = false;
        for (int i = 0; i < p.Count; i++)
        {
            if (i > 0)
            {
                double l = Math.Sqrt((p[i].X - p[i - 1].X) * (p[i].X - p[i - 1].X) + (p[i].Z - p[i - 1].Z) * (p[i].Z - p[i - 1].Z));
                if (!done && s + l > ease && s < ease && l > 1e-6)
                {
                    // the point at ease, on the line: no move from there on
                    double t = (ease - s) / l;
                    o.Add(((float)(p[i - 1].X + (p[i].X - p[i - 1].X) * t), (float)(p[i - 1].Y + (p[i].Y - p[i - 1].Y) * t), (float)(p[i - 1].Z + (p[i].Z - p[i - 1].Z) * t)));
                }
                s += l;
            }
            double f = Math.Max(0, 1 - s / ease);
            if (f <= 0) done = true;
            o.Add(((float)(p[i].X + dx * f), p[i].Y, (float)(p[i].Z + dz * f)));
        }
        if (!start) o.Reverse();
        return o.SelectMany(q => new[] { q.X, q.Y, q.Z }).ToArray();
    }
}
