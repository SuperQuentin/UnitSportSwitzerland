using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;

namespace UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Motorway entrances and exits (#2192): where a ramp leaves or joins a one-way motorway or expressway carriageway, the
/// carriageway gets its deceleration or acceleration lane and the painted gore, after ASTRA 11001 (2022) section 6.2 and
/// SN 640 261 as VSS 2000/348 quotes it (values and sources in <c>docs/notes/tools/motorway-ramps.md</c>).
///
/// <para>
/// Before this a ramp met the carriageway at a plain node: the junction trimmed both, the ramp ribbon started beside the
/// carriageway's shoulder and a grass wedge opened between them; nothing was painted. The centrelines and the network stay as
/// they are (traffic still drives them); what is added lies on whole lines in the block frame, as the railings do:
/// </para>
/// <list type="bullet">
/// <item>the added lane as flush <see cref="AreaPropType.Pavement"/> strips along the carriageway's right edge (its shoulder
/// becomes part of the lane, a new shoulder lies outside it), with the taper where it opens or closes;</item>
/// <item>the gore paved from the geometric nose G to the physical nose P (where the two ribbons stand a metre apart), its
/// Sperrfläche (SSV 6.20) chevrons pointing to G;</item>
/// <item>the carriageway's right Randlinie cut along the lane: a double line (SSV 6.04: broken on the side that may cross) along
/// it, the lane's own Randlinie outside it, the gore's outline joining the ramp's edge lines; across the junction cap the
/// carriageway's lines carry on.</item>
/// </list>
/// An exit (Ausfahrt): taper <see cref="ExitTaper"/>, lane <see cref="ExitParallel"/> to G, the gore. An entrance (Einfahrt):
/// the gore, a solid line <see cref="EntrySolid"/> past G, a double line to <see cref="EntryParallel"/>, the taper
/// <see cref="EntryTaper"/>. Lanes closer than <see cref="WeaveJoin"/> join into one weaving lane (Verflechtungsstreifen, a
/// Leitlinie along it). Left-hand ramps, ramps meeting a bridge or a tunnel, two-lane additions and strips that would run
/// over another road are left as they were, and counted.
/// </summary>
public static class RampPlanner
{
    // ---- the rules (ASTRA 11001 6.2, SN 640 261; docs/notes/tools/motorway-ramps.md) ----------------------------------------

    /// <summary>An exit's taper (L_D, SN 640 261 / 15002 Abb. 6.4's 75 m) and its full-width lane before the nose G, m.</summary>
    public const double ExitTaper = 75, ExitParallel = 100;
    /// <summary>An entrance past G: the acceleration area with a solid line (L_A 75 m), the full lane to 225 m (L_A + L_M), the taper (L_E 75 m).</summary>
    public const double EntrySolid = 75, EntryParallel = 225, EntryTaper = 75;
    /// <summary>Two added lanes this close (end of one taper to the start of the next) become one weaving lane, m.</summary>
    public const double WeaveJoin = 150;
    /// <summary>Gap of the double line between its two strokes (ASTRA 11001 Abb. 29), and each stroke's width (a Leitlinie's), m.</summary>
    public const float DoubleGap = 0.10f, DoubleStroke = 0.15f;
    /// <summary>The broken stroke of a double line beside an added lane, dash and gap, m (shorter than the main line's 6/12: ASTRA's figures draw it so; no value found).</summary>
    public const float DoubleDash = 3f, DoubleGapLength = 3f;
    /// <summary>G lies this many metres upstream (exit) or downstream (entrance) of the ramp's first metre per metre its edge line stands out from the carriageway's (about 1:20).</summary>
    public const double GoreRun = 20, GoreMin = 15, GoreMax = 90;
    /// <summary>The physical nose: where the ribbons' paved edges stand this far apart, at most <see cref="NoseMax"/> past the ramp's end, m.</summary>
    public const double NoseGap = 1.0, NoseMax = 150;
    /// <summary>Chevrons in the gore: one every this many metres, stroke width, m.</summary>
    public const double ChevronStep = 6, ChevronStroke = 0.4;
    /// <summary>How far apart a carriageway's pieces may end across a junction cap and still be one carriageway, m; and how far off line.</summary>
    public const double ChainGap = 75, ChainOffLine = 3.0, ChainTurnDeg = 15;
    /// <summary>
    /// A ramp's end this near (m) the joint between two carriageway pieces lets them chain although their lanes differ by the
    /// ramp's (#3341): the cap at the ramp's node lies between them.
    /// </summary>
    public const double RampNodeReach = 30;
    /// <summary>A ramp end attaches to a carriageway whose axis is at most this far beyond the two half widths, heading within this.</summary>
    public const double AttachReach = 4.0, AttachTurnDeg = 35;
    /// <summary>Stations along strips and lines, m; strips and hatch are cut into pieces this long (a record goes whole to the tile of its middle).</summary>
    public const double Step = 2.5, PieceLength = 25;
    /// <summary>
    /// How far a span reaches along its carriageway from any of its records, m: a weaving lane from an entrance's node to the next
    /// exit's (an entrance's 300 m lane, <see cref="WeaveJoin"/>, an exit's 175 m and the two gores to <see cref="GoreMax"/>),
    /// rounded up. A block writes (and so plans on) every motorway and ramp line this close to its tiles (TileRewriter, #1660),
    /// so each block a span's records fall in sees all of it.
    /// </summary>
    public const double SpanReach = 800;
    /// <summary>
    /// The shortest full lane a fork's added lane keeps when the roads around it are too short for the whole of it (#2269), m;
    /// shorter and the node keeps its fork gore.
    /// </summary>
    public const double ForkMinParallel = 30;

    /// <summary>An added lane's lengths, m: an exit's taper and full lane before G; an entrance's solid stretch, full lane and taper past G.</summary>
    internal readonly record struct Lengths(double ExitTaper, double ExitParallel, double EntrySolid, double EntryParallel, double EntryTaper);
    /// <summary>A ramp at a carriageway (SN 640 261, ASTRA 15002 Abb. 6.4).</summary>
    internal static readonly Lengths CarriagewayLane = new(ExitTaper, ExitParallel, EntrySolid, EntryParallel, EntryTaper);
    /// <summary>Two ramps or a ramp and a branch meeting at a fork whose lanes do not add up (#2269; sources in the note).</summary>
    internal static readonly Lengths ForkLane = new(ForkExitTaper, ForkExitParallel, ForkEntrySolid, ForkEntryParallel, ForkEntryTaper);
    /// <summary>
    /// A split: the road widens to two lanes 150 m before G after a 60 m taper (RAA 2008 AR 1; no Swiss rule is free). A merge:
    /// both lanes run on from G (ASTRA 11001 6.2.4: the two-lane profile from G), the solid line 100 m and the full lane to 400 m
    /// (ASTRA 11001 Abb. 35's 100 + 300 m), then a 60 m taper (RAA 2008 ER 1), all as far as the road after the merge allows.
    /// </summary>
    public const double ForkExitTaper = 60, ForkExitParallel = 150, ForkEntrySolid = 100, ForkEntryParallel = 400, ForkEntryTaper = 60;

    public sealed class Stats
    {
        public int Exits, Entrances, Weaves, LeftHand, Structure, TwoLane, Unattached, Blocked, NoRoom, CapsCrossed, Chevrons, Strips;
        /// <summary>Carriageway pieces carrying an added lane as their own (#2451), and the paint records moved onto them.</summary>
        public int LanePieces, PaintMoved, PathsMoved;
        /// <summary>Forks whose lanes do not add up (#2269): merges and splits given an added lane, and those too short for one.</summary>
        public int ForkMerges, ForkSplits, ForkShort;
        /// <summary>
        /// Carriageway pieces chained across a ramp's node although their lanes differ by the ramp's (#3341: OSM counts the added
        /// lane as the carriageway's own up to the node).
        /// </summary>
        public int ChainedAcrossRamps;
        public double LaneM;

        /// <summary>Another block's counts added in (#3341: the cube stage sums its blocks').</summary>
        public void Add(Stats o)
        {
            Exits += o.Exits; Entrances += o.Entrances; Weaves += o.Weaves; LeftHand += o.LeftHand; Structure += o.Structure;
            TwoLane += o.TwoLane; Unattached += o.Unattached; Blocked += o.Blocked; NoRoom += o.NoRoom; CapsCrossed += o.CapsCrossed;
            Chevrons += o.Chevrons; Strips += o.Strips; LanePieces += o.LanePieces; PaintMoved += o.PaintMoved; PathsMoved += o.PathsMoved;
            ForkMerges += o.ForkMerges; ForkSplits += o.ForkSplits; ForkShort += o.ForkShort; ChainedAcrossRamps += o.ChainedAcrossRamps;
            LaneM += o.LaneM;
        }

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    motorway ramps (#2192): {Exits:N0} exits and {Entrances:N0} entrances with their lanes ({LaneM / 1000:F2} km of added lane, {Strips:N0} strip pieces), {Weaves:N0} joined into weaving lanes, {Chevrons:N0} gore chevrons, {CapsCrossed:N0} caps crossed by the carriageway's lines, {LanePieces:N0} carriageway pieces carrying their added lane (#2451, {PaintMoved:N0} lines moved onto them, {PathsMoved:N0} junction paths onto their lanes); left as they were: left-hand {LeftHand:N0}, at a bridge or tunnel {Structure:N0}, three lanes or more {TwoLane:N0}, over another road {Blocked:N0}, no room on the carriageway {NoRoom:N0}; ramp ends meeting no carriageway {Unattached:N0}; carriageway pieces chained across a ramp's node where their lanes change by the ramp's (#3341) {ChainedAcrossRamps:N0}\n"
            + $"    merge and split lanes (#2269): {ForkMerges:N0} merges and {ForkSplits:N0} splits whose lanes do not add up given an added lane (counted with the entrances and exits above); too short for one {ForkShort:N0}\n");
    }

    // ---- a carriageway as one line through the caps ----------------------------------------------------------------------------

    internal sealed class Chain
    {
        public readonly List<(double X, double Y, double Z)> P = new();
        public readonly List<double> S = new();
        public readonly List<(double X, double Z)> N = new();   // right of travel, per vertex (bisector)
        /// <summary>Per edge: the piece it lies on (null across a cap) and that piece's drawing order against travel.</summary>
        public readonly List<RoadSegment?> EdgeSeg = new();
        public readonly List<RoadSegment> Pieces = new();
        /// <summary>Each of <see cref="Pieces"/>' first and last station along the chain (#2451).</summary>
        public readonly List<(double From, double To)> PieceRange = new();
        public RoadClass Class;
        public double Half, LaneRight, Lane, Shoulder, EdgeWidth;
        /// <summary>The through lanes: the fewest of its pieces' (#3341: a piece with the ramp's lane counted as its own has more).</summary>
        public int Lanes;
        /// <summary>
        /// The stretch of pieces carrying more lanes than <see cref="Lanes"/> next to station <paramref name="s"/> (within
        /// <paramref name="reach"/>), as from and to stations: OSM's added lane, mapped as the carriageway's own (#3341).
        /// </summary>
        public (double From, double To)? WiderRunAt(double s, double reach)
        {
            (double From, double To)? run = null, found = null;
            for (int k = 0; k < Pieces.Count; k++)
            {
                if (Layout(Pieces[k]).Lanes <= Lanes) continue;
                var (a, b) = PieceRange[k];
                run = run is { } r && a - r.To <= ChainGap ? (r.From, Math.Max(r.To, b)) : (a, b);
                if (s >= run.Value.From - reach && s <= run.Value.To + reach) found = run;
            }
            return found;
        }
        /// <summary>The block's freeway lines (#2488, <see cref="MarkingRules.Freeway"/>); null: the Swiss ones.</summary>
        public FreewayMarkings? Fw;
        /// <summary>The added lanes' lengths along this carriageway.</summary>
        public Lengths L = CarriagewayLane;
        public double Length => S[^1];

        /// <summary>A line through these points (consecutive duplicates dropped) with its stations and per-vertex right normals.</summary>
        public static Chain Of(IEnumerable<(double X, double Y, double Z)> points)
        {
            var c = new Chain();
            foreach (var q in points)
            {
                if (c.P.Count > 0 && Dist(c.P[^1], q) < 1e-3) continue;
                c.S.Add(c.P.Count == 0 ? 0 : c.S[^1] + Dist(c.P[^1], q));
                c.P.Add(q);
            }
            for (int q = 0; q < c.P.Count; q++)
            {
                var a = c.P[Math.Max(0, q - 1)];
                var b = c.P[Math.Min(c.P.Count - 1, q + 1)];
                double fx = b.X - a.X, fz = b.Z - a.Z, l = Math.Sqrt(fx * fx + fz * fz);
                c.N.Add(l < 1e-9 ? (0, 1) : (-fz / l, fx / l));
            }
            return c;
        }

        public (double X, double Y, double Z, double Nx, double Nz, double Fx, double Fz) At(double s)
        {
            s = Math.Clamp(s, 0, Length);
            int i = S.BinarySearch(s);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, P.Count - 2);
            double l = S[i + 1] - S[i], t = l < 1e-9 ? 0 : (s - S[i]) / l;
            var (a, b) = (P[i], P[i + 1]);
            double fx = b.X - a.X, fz = b.Z - a.Z, fl = Math.Sqrt(fx * fx + fz * fz);
            if (fl > 1e-9) { fx /= fl; fz /= fl; }
            double nx = N[i].X + (N[i + 1].X - N[i].X) * t, nz = N[i].Z + (N[i + 1].Z - N[i].Z) * t, nl = Math.Sqrt(nx * nx + nz * nz);
            if (nl > 1e-9) { nx /= nl; nz /= nl; }
            return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, nx, nz, fx, fz);
        }

        /// <summary>A point <paramref name="t"/> right of the axis at station <paramref name="s"/> (xyz, the axis' height).</summary>
        /// <summary>Whether station <paramref name="s"/> lies on the stretch across a junction's cap (no piece of the chain there, #2451).</summary>
        public bool InCap(double s)
        {
            if (s <= 0 || s >= Length) return false;
            int i = S.BinarySearch(s);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, EdgeSeg.Count - 1);
            return EdgeSeg[i] is null;
        }

        public (double X, double Y, double Z) Off(double s, double t)
        {
            var a = At(s);
            return (a.X + a.Nx * t, a.Y, a.Z + a.Nz * t);
        }

        /// <summary>Station and offset right of the axis of the nearest point, with the axis heading there.</summary>
        public (double S, double T, double Dist, double Fx, double Fz) Project(double x, double z)
        {
            (double S, double T, double Dist, double Fx, double Fz) best = (0, 0, double.MaxValue, 1, 0);
            for (int i = 0; i + 1 < P.Count; i++)
            {
                double ax = P[i].X, az = P[i].Z, dx = P[i + 1].X - ax, dz = P[i + 1].Z - az, l2 = dx * dx + dz * dz;
                if (l2 < 1e-12) continue;
                double u = Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
                double px = ax + dx * u, pz = az + dz * u, d = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                if (d >= best.Dist) continue;
                double l = Math.Sqrt(l2), fx = dx / l, fz = dz / l;
                best = (S[i] + l * u, (x - px) * -fz + (z - pz) * fx, d, fx, fz);
            }
            return best;
        }
    }

    private static bool IsCarriageway(RoadSegment s) =>
        s.Class is RoadClass.Motorway or RoadClass.Expressway && s.Attributes.OneWay != 0 && s.PointCount >= 2
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0 && s.Surface == RoadSurface.Paved;

    /// <summary>A segment's points in its travel order, plan (x, z) with heights.</summary>
    internal static List<(double X, double Y, double Z)> Travel(RoadSegment s)
    {
        var p = s.Points;
        var list = new List<(double, double, double)>(s.PointCount);
        for (int i = 0; i < s.PointCount; i++) list.Add((p[i * 3], p[i * 3 + 1], p[i * 3 + 2]));
        if (s.Attributes.OneWay < 0) list.Reverse();
        return list;
    }

    internal static (double X, double Z) Heading(List<(double X, double Y, double Z)> pts, bool atEnd)
    {
        int n = pts.Count;
        var (a, b) = atEnd ? (pts[Math.Max(0, n - 2)], pts[n - 1]) : (pts[0], pts[1]);
        // over the last (first) ~10 m
        if (atEnd) for (int k = n - 2; k >= 0; k--) { a = pts[k]; if (Dist(a, b) >= 10) break; }
        else for (int k = 1; k < n; k++) { b = pts[k]; if (Dist(a, b) >= 10) break; }
        double dx = b.X - a.X, dz = b.Z - a.Z, l = Math.Sqrt(dx * dx + dz * dz);
        return l < 1e-9 ? (1, 0) : (dx / l, dz / l);
    }

    internal static double Dist((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>A point's plan distance to the segment a-b.</summary>
    internal static double DistToSegment((double X, double Y, double Z) p, (double X, double Y, double Z) a, (double X, double Y, double Z) b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
        double u = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Z - a.Z) * dz) / l2, 0, 1);
        double x = a.X + u * dx - p.X, z = a.Z + u * dz - p.Z;
        return Math.Sqrt(x * x + z * z);
    }

    /// <summary>A one-way high-speed carriageway's lane block in its travel frame: the right lane's outer edge, the lane width.</summary>
    internal static (double Half, double LaneRight, double Lane, int Lanes) Layout(RoadSegment s)
    {
        float half = s.Width * 0.5f, lane = RoadCrossSection.LaneWidth(s.Class);
        int lanes = Math.Max(s.Attributes.LanesForward, s.Attributes.LanesBackward);
        if (lanes <= 0) lanes = RoadCrossSection.DefaultLanes(s.Class, true);
        float block = lanes * lane;
        if (block > s.Width + 0.01f) return (half, half, lane, lanes);
        float left = -half + Math.Min(RoadCrossSection.InnerMargin(s.Class), s.Width - block);
        return (half, left + block, lane, lanes);
    }

    private static List<Chain> Chains(List<RoadSegment> carriageways, List<RoadSegment> segments, Stats stats)
    {
        var pts = carriageways.Select(Travel).ToList();
        // the ramps' ends with their lanes (#3341): where one lies at a joint, the pieces may chain across a change of lanes
        var rampEnds = new List<((double X, double Y, double Z) P, int Lanes)>();
        foreach (var r in segments)
            if (r.Class == RoadClass.Ramp && r.Attributes.OneWay != 0 && r.PointCount >= 2 && r.Surface == RoadSurface.Paved)
            {
                var rp = Travel(r);
                int rl = Layout(r).Lanes;
                rampEnds.Add((rp[0], rl));
                rampEnds.Add((rp[^1], rl));
            }
        bool RampAt((double X, double Y, double Z) a, (double X, double Y, double Z) b, int lanes)
        {
            foreach (var (p, l) in rampEnds)
                if (l == lanes && DistToSegment(p, a, b) <= RampNodeReach) return true;
            return false;
        }
        int n = carriageways.Count;
        double cosTurn = Math.Cos(ChainTurnDeg * Math.PI / 180);
        // each piece's best successor: its travel start near this one's end, ahead, heading on, on line; mutual
        var next = new int[n];
        var prev = new int[n];
        Array.Fill(next, -1);
        Array.Fill(prev, -1);
        var bestDist = new double[n];
        for (int i = 0; i < n; i++)
        {
            var end = pts[i][^1];
            var (fx, fz) = Heading(pts[i], true);
            double best = double.MaxValue;
            for (int j = 0; j < n; j++)
            {
                if (j == i || carriageways[j].Class != carriageways[i].Class) continue;
                var st = pts[j][0];
                int li = Layout(carriageways[i]).Lanes, lj = Layout(carriageways[j]).Lanes;
                if (li == lj)
                {
                    if (Math.Abs(carriageways[j].Width - carriageways[i].Width) > 0.3) continue;
                }
                else
                {
                    // (#3341) OSM counts an exit's (entrance's) lane as the carriageway's own up to (from) the ramp's node: the
                    // pieces chain across it when they differ by exactly the ramp's lanes, a lane's width each
                    // a carriageway keeping one lane is a fork's branch (2 into 1 + 1: ForkPlanner's gore), not OSM's added lane
                    int diff = Math.Abs(li - lj);
                    if (Math.Min(li, lj) < 2) continue;
                    double laneW = RoadCrossSection.LaneWidth(carriageways[i].Class);
                    if (Math.Abs(Math.Abs(carriageways[j].Width - carriageways[i].Width) - diff * laneW) > 1.0) continue;
                    if (!RampAt(end, st, diff)) continue;
                }
                double dx = st.X - end.X, dz = st.Z - end.Z, along = dx * fx + dz * fz, off = Math.Abs(dx * -fz + dz * fx);
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d > ChainGap || along < -1 || off > ChainOffLine + d * 0.05) continue;
                var (gx, gz) = Heading(pts[j], false);
                if (gx * fx + gz * fz < cosTurn) continue;
                if (d < best) { best = d; next[i] = j; }
            }
            bestDist[i] = best;
        }
        for (int i = 0; i < n; i++)
            if (next[i] >= 0)
            {
                int j = next[i];
                if (prev[j] < 0 || bestDist[i] < bestDist[prev[j]]) prev[j] = i;
            }
        for (int i = 0; i < n; i++) if (next[i] >= 0 && prev[next[i]] != i) next[i] = -1;
        for (int i = 0; i < n; i++)
            if (next[i] >= 0 && Layout(carriageways[i]).Lanes != Layout(carriageways[next[i]]).Lanes) stats.ChainedAcrossRamps++;

        var chains = new List<Chain>();
        var seen = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (seen[i] || (prev[i] >= 0 && !IsCycleHead(i, prev))) continue;
            var pieces = new List<RoadSegment>();
            var lines = new List<List<(double X, double Y, double Z)>>();
            for (int k = i; k >= 0 && !seen[k]; k = next[k])
            {
                seen[k] = true;
                pieces.Add(carriageways[k]);
                lines.Add(pts[k]);
            }
            if (Through(pieces, lines, pieces.MinBy(p => Layout(p).Lanes)!) is { } c) chains.Add(c);
        }
        return chains;

        // a ring of pieces (a carriageway closing on itself) starts at its lowest index
        bool IsCycleHead(int i, int[] p)
        {
            int k = p[i], guard = 0;
            while (k >= 0 && k != i && guard++ < n) k = p[k];
            return k == i && i == Enumerable.Range(0, n).Where(x => OnCycle(x, i)).Min();
        }
        bool OnCycle(int x, int head)
        {
            int k = head, guard = 0;
            do { if (k == x) return true; k = next[k]; } while (k >= 0 && k != head && guard++ < n);
            return false;
        }
    }

    /// <summary>One line through these pieces in travel order (null when it has under two points), with <paramref name="layout"/>'s lanes.</summary>
    private static Chain? Through(IReadOnlyList<RoadSegment> pieces, IReadOnlyList<List<(double X, double Y, double Z)>> pts, RoadSegment layout)
    {
        var c = new Chain();
        var (half, laneRight, lane, lanes) = Layout(layout);
        c.Lanes = lanes;
        c.Class = layout.Class;
        c.Half = half;
        c.LaneRight = laneRight;
        c.Lane = lane;
        c.Shoulder = RoadCrossSection.Shoulder(layout.Class);
        c.EdgeWidth = PaintEmitter.HighSpeedEdge(layout.Class);
        for (int k = 0; k < pieces.Count; k++)
        {
            c.Pieces.Add(pieces[k]);
            var list = pts[k];
            double pieceFrom = 0;
            for (int q = 0; q < list.Count; q++)
            {
                if (c.P.Count > 0 && Dist(c.P[^1], list[q]) < 1e-3) { if (q == 0) pieceFrom = c.S[^1]; continue; }
                if (c.P.Count > 0) c.EdgeSeg.Add(q == 0 ? null : pieces[k]);   // the first edge into a piece crosses its cap
                c.S.Add(c.P.Count == 0 ? 0 : c.S[^1] + Dist(c.P[^1], list[q]));
                c.P.Add(list[q]);
                if (q == 0) pieceFrom = c.S[^1];
            }
            c.PieceRange.Add((pieceFrom, c.S[^1]));
        }
        if (c.P.Count < 2) return null;
        for (int q = 0; q < c.P.Count; q++)
        {
            var a = c.P[Math.Max(0, q - 1)];
            var b = c.P[Math.Min(c.P.Count - 1, q + 1)];
            double fx = b.X - a.X, fz = b.Z - a.Z, l = Math.Sqrt(fx * fx + fz * fz);
            c.N.Add(l < 1e-9 ? (0, 1) : (-fz / l, fx / l));
        }
        return c;
    }

    // ---- forks whose lanes do not add up (#2269) ---------------------------------------------------------------------------

    private static bool IsForkRoad(RoadSegment s) =>
        s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp && s.Attributes.OneWay != 0 && s.PointCount >= 2
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0 && s.Surface == RoadSurface.Paved;

    /// <summary>How far a fork's carriageway is followed past its two roads, each way, at most, m (an added lane's length and more).</summary>
    private const double ForkRun = 500;

    /// <summary>
    /// Where two one-way roads merge into one, or one splits into two, and the lanes do not add up (two 1-lane ramps becoming one
    /// lane, a 1-lane branch splitting in two): the roads do not meet at a point, as TLM draws them. The left road and the single
    /// one are one carriageway, and the right road joins it as an entrance (its lane running on beside the carriageway, then
    /// tapering) or leaves it as an exit (the carriageway widening to two lanes before the split), with
    /// <see cref="ForkLane"/> lengths. Ramp ends already attached to a carriageway (<paramref name="attached"/>) are left alone.
    /// </summary>
    private static IEnumerable<(Chain Chain, Attachment A)> ForkLanes(List<RoadSegment> segments, HashSet<(RoadSegment, bool)> attached, Stats stats)
    {
        var roads = segments.Where(IsForkRoad).ToList();
        var pts = roads.Select(Travel).ToList();
        int n = roads.Count;
        double cos = Math.Cos(ForkPlanner.ForkTurnDeg * Math.PI / 180), cosRun = Math.Cos(ChainTurnDeg * Math.PI / 180);
        var near = new List<int>(4);
        for (int u = 0; u < n; u++)
            foreach (bool split in new[] { true, false })
            {
                // a split: two roads start where u ends; a merge: two end where u starts (ForkPlanner's rule)
                var node = split ? pts[u][^1] : pts[u][0];
                var (fx, fz) = Heading(pts[u], split);
                near.Clear();
                for (int j = 0; j < n; j++)
                {
                    if (j == u) continue;
                    var q = split ? pts[j][0] : pts[j][^1];
                    double dx = q.X - node.X, dz = q.Z - node.Z, d = Math.Sqrt(dx * dx + dz * dz);
                    double along = (dx * fx + dz * fz) * (split ? 1 : -1), lat = Math.Abs(dx * -fz + dz * fx);
                    if (d > ForkPlanner.ForkReach || along < -2 || lat > (roads[u].Width + roads[j].Width) * 0.5 + ForkPlanner.ForkSide) continue;
                    var (gx, gz) = Heading(pts[j], !split);
                    if (gx * fx + gz * fz < cos) continue;
                    near.Add(j);
                }
                if (near.Count != 2) continue;
                double Side(int j)
                {
                    var p = ForkPlanner.AtFromNode(pts[j], split, ForkPlanner.SideProbe);
                    return (p.X - node.X) * -fz + (p.Z - node.Z) * fx;   // + right of travel
                }
                int l = Side(near[0]) <= Side(near[1]) ? near[0] : near[1], r = l == near[0] ? near[1] : near[0];
                if (Layout(roads[l]).Lanes + Layout(roads[r]).Lanes <= Layout(roads[u]).Lanes) continue;   // they add up: ForkPlanner's gore
                if (attached.Contains((roads[r], split))) continue;
                if (Layout(roads[r]).Lanes > 2) { stats.TwoLane++; continue; }

                // the carriageway: the left road and u, followed on each way
                var line = split ? new List<int> { u, l } : new List<int> { l, u };
                Follow(line, back: true);
                Follow(line, back: false);
                var chain = Through(line.Select(k => roads[k]).ToList(), line.Select(k => pts[k]).ToList(), roads[u]);
                if (chain is null) continue;
                chain.L = ForkLane;
                double sNode = chain.Project(node.X, node.Z).S;
                var a = Attach(chain, roads[r], pts[r], split, sNode);
                if (a is null || !Fit(chain, a)) { stats.ForkShort++; continue; }
                a.Fork = true;
                if (split) stats.ForkSplits++;
                else stats.ForkMerges++;
                yield return (chain, a);
            }

        // the one road running on from the line's first (last) piece, a few pieces up to ForkRun
        void Follow(List<int> line, bool back)
        {
            double run = 0;
            for (int guard = 0; guard < 8 && run < ForkRun; guard++)
            {
                int at = back ? line[0] : line[^1];
                var end = back ? pts[at][0] : pts[at][^1];
                var (hx, hz) = Heading(pts[at], !back);
                int best = -1;
                double bestD = double.MaxValue;
                for (int j = 0; j < n; j++)
                {
                    if (line.Contains(j)) continue;
                    var q = back ? pts[j][^1] : pts[j][0];
                    double dx = q.X - end.X, dz = q.Z - end.Z, d = Math.Sqrt(dx * dx + dz * dz);
                    double along = (dx * hx + dz * hz) * (back ? -1 : 1), off = Math.Abs(dx * -hz + dz * hx);
                    if (d > ChainGap || along < -1 || off > ChainOffLine + d * 0.05) continue;
                    var (gx, gz) = Heading(pts[j], back);
                    if (gx * hx + gz * hz < cosRun) continue;
                    if (d < bestD) { bestD = d; best = j; }
                }
                if (best < 0) return;
                if (back) line.Insert(0, best);
                else line.Add(best);
                for (int i = 1; i < pts[best].Count; i++) run += Dist(pts[best][i - 1], pts[best][i]);
            }
        }
    }

    /// <summary>
    /// Shortens a fork's full lane so the added lane stays on its carriageway's line; false when even
    /// <see cref="ForkMinParallel"/> does not fit.
    /// </summary>
    private static bool Fit(Chain c, Attachment a)
    {
        if (a.Exit)
        {
            double over = 1 - a.From;
            if (over <= 0) return true;
            if (a.FullTo - (a.Full + over) < ForkMinParallel) return false;
            a.Full += over;
            a.From += over;
            return true;
        }
        double past = a.To - (c.Length - 1);
        if (past <= 0) return true;
        if (a.FullTo - past - a.Full < c.L.EntrySolid + ForkMinParallel) return false;
        a.FullTo -= past;
        a.To -= past;
        return true;
    }

    // ---- attachments -------------------------------------------------------------------------------------------------------

    private sealed class Attachment
    {
        public required Chain Chain;
        public required RoadSegment Ramp;
        public bool Exit;
        /// <summary>A fork's added lane (#2269), not a ramp at a carriageway.</summary>
        public bool Fork;
        /// <summary>The ramp's first (exit) or last (entrance) metre on the chain, and the nose G.</summary>
        public double End, G;
        /// <summary>The gore's outer outline (the ramp's left edge line) as (s, t) from G to P, and the ramp's paved left edge from End to P.</summary>
        public readonly List<(double S, double T)> Outline = new(), PavedLeft = new();
        /// <summary>The ramp's right edge line and paved right edge where its ribbon starts (ends), as offsets on the chain.</summary>
        public double RampRightLine, RampRightEdge, RampLeftLine;
        /// <summary>
        /// The ramp's heading off the carriageway where its ribbon starts (ends): dt/ds on the chain. The gore's outline and the
        /// added lane's outer edge ease into it from G (<see cref="Ease"/>), so both follow the turn path, not a chord (#2480).
        /// </summary>
        public double Slope;
        /// <summary>The added lane: where its taper starts, where it is full, where it stops being full, where its taper ends.</summary>
        public double From, Full, FullTo, To;
    }

    /// <summary>
    /// An exit the planner built a deceleration lane for, in the segments' frame (x east, z south), for the motorway signs
    /// (#2196): <see cref="Edge"/> the carriageway's right paved edge where the lane's taper starts (SSV Art. 86 counts the
    /// signs' distances from there; 4.62 stands there), the traffic's way and its right there, the nose G and the physical nose P.
    /// </summary>
    public readonly record struct ExitLane((double X, double Y, double Z) Edge, double Fx, double Fz, double Nx, double Nz,
        (double X, double Z) G, (double X, double Z) P);

    /// <summary>
    /// The pavement a plan added beside the lines it was planned on (#2197 asked for it): what stands beside a carriageway (a
    /// railing, its clearance) starts from the added lane's outer edge, and beside a ramp from the paved gore's far side.
    /// </summary>
    public sealed class Widening
    {
        private readonly List<(Chain Chain, double From, double To, Func<double, double> Outer, double[] Breaks)> lanes = new();
        private readonly List<(RoadSegment Ramp, Chain Chain, double S0, double S1, double Half)> gores = new();
        private readonly Dictionary<RoadSegment, List<int>> lanesOf = new(ReferenceEqualityComparer.Instance);

        internal void AddLane(Chain c, double from, double to, Func<double, double> outer, IEnumerable<double> breaks)
        {
            lanes.Add((c, from, to, outer, breaks.Where(b => b > from && b < to).Distinct().ToArray()));
            foreach (var piece in c.Pieces)
            {
                if (!lanesOf.TryGetValue(piece, out var l)) lanesOf[piece] = l = new();
                l.Add(lanes.Count - 1);
            }
        }

        internal void AddGore(RoadSegment ramp, Chain c, double s0, double s1, double half) => gores.Add((ramp, c, s0, s1, half));

        public bool IsEmpty => lanes.Count == 0 && gores.Count == 0;

        /// <summary>
        /// The added lanes as the carriageway's own (#2451, the user: "it should be handled like a merge from 2 + 1 lanes into 3
        /// lanes"): every carriageway piece an added lane runs along becomes a transition (<c>TRNS</c>) whose strips are its
        /// shoulders, its through lanes where they were and the added lane between the right through lane and the shoulder, as
        /// wide as the pavement the lane adds (0 before its taper, the whole lane along it, out to the ramp's edge at a gore).
        /// The piece is replaced in <paramref name="segments"/> by its copy with a point at every station and
        /// <see cref="RoadAttrFlags.InTransition"/>, and every line along it in <paramref name="allPaint"/> moved onto the copy
        /// (the through lanes do not move, so their lines stay where they were). Traffic then drives the added lane: the game
        /// follows a transition's lanes.
        /// </summary>
        public List<RoadTransition> Transitions(List<RoadSegment> segments, IEnumerable<List<RoadPaint>> allPaint, Stats stats)
        {
            var result = new List<RoadTransition>();
            var replaced = new Dictionary<RoadSegment, RoadSegment>(ReferenceEqualityComparer.Instance);
            var done = new HashSet<RoadSegment>(ReferenceEqualityComparer.Instance);
            foreach (var (piece, ids) in lanesOf)
            {
                if (!done.Add(piece)) continue;
                var c = lanes[ids[0]].Chain;
                int k = c.Pieces.FindIndex(x => ReferenceEquals(x, piece));
                if (k < 0 || piece.Attributes.Has(RoadAttrFlags.InTransition)) continue;
                var (a, b) = c.PieceRange[k];
                double length = b - a;
                if (length < 1) continue;
                double Added(double s)
                {
                    double w = 0;
                    foreach (int id in ids)
                    {
                        var (_, from, to, outer, _) = lanes[id];
                        if (s >= from - 1e-6 && s <= to + 1e-6) w = Math.Max(w, outer(s) - c.Half);
                    }
                    return Math.Max(0, w);
                }
                // stations along the piece's travel: its ends and every break of its lanes' outlines (linear between)
                var travel = new List<double> { 0, length };
                foreach (int id in ids)
                {
                    var (_, from, to, _, breaks) = lanes[id];
                    foreach (double x in breaks.Append(from).Append(to))
                        if (x - a > 0.3 && b - x > 0.3) travel.Add(x - a);
                }
                travel.Sort();
                for (int i = travel.Count - 2; i > 0; i--) if (travel[i] - travel[i - 1] < 0.3) travel.RemoveAt(i);
                var widths = travel.Select(t => Added(a + t)).ToList();
                if (widths.All(w => w < 0.01)) continue;

                // the travel frame's strips, left to right: left shoulder, the through lanes, the added lane, right shoulder
                // (#3341) a piece that counts the added lane as its own has the chain's through lanes here, the planner's lane beside
                var (half, laneRight, lane, n) = Layout(piece).Lanes > c.Lanes ? (c.Half, c.LaneRight, c.Lane, c.Lanes) : Layout(piece);
                double leftShoulder = Math.Max(0, half + laneRight - n * lane), rightShoulder = Math.Max(0, half - laneRight);
                bool forward = piece.Attributes.OneWay >= 0;
                int m = travel.Count;
                var order = Enumerable.Range(0, m).Select(i => forward ? i : m - 1 - i).ToArray();   // drawing order -> travel index
                float[] Const(double v) => Enumerable.Repeat(RoadTransition.Cm(v), m).ToArray();
                float[] Along(Func<int, double> f) => order.Select(i => RoadTransition.Cm(f(i))).ToArray();
                var carriage = new List<RoadTransitionStrip>
                {
                    new() { Kind = StripKind.Hatch, Id = 1, Travel = 0, Widths = Const(leftShoulder) },
                };
                for (int l = 0; l < n; l++)
                    carriage.Add(new() { Kind = StripKind.CarLane, Id = 10 + l, Travel = (sbyte)(forward ? 1 : -1), Widths = Const(lane) });
                carriage.Add(new() { Kind = StripKind.CarLane, Id = 10 + n, Travel = (sbyte)(forward ? 1 : -1), Widths = Along(i => widths[i]) });
                carriage.Add(new() { Kind = StripKind.Hatch, Id = 2, Travel = 0, Widths = Const(rightShoulder) });
                if (!forward) carriage.Reverse();   // drawn against its travel: the drawing's left is the travel's right
                // the sides' bands outward, as the piece has them (verge, path, buffer, sidewalk)
                var left = Bands(piece.Attributes.Left, m, 100);
                var right = Bands(piece.Attributes.Right, m, 200);
                left.Reverse();
                var strips = new List<RoadTransitionStrip>(left);
                strips.AddRange(carriage);
                strips.AddRange(right);
                // the anchor: the carriageway's left edge as drawn; the through lanes keep the plain piece's offsets
                var centre = order.Select(i => RoadTransition.Cm(forward ? -half : -(half + widths[i]))).ToArray();
                var drawing = order.Select(i => (float)(forward ? travel[i] : length - travel[i])).ToArray();
                var copy = new RoadSegment
                {
                    Class = piece.Class, Surface = piece.Surface, Flags = piece.Flags, Width = piece.Width, Rail = piece.Rail,
                    Points = Rewrite.TileRewriter.WithPointsAt(piece.Points, drawing.Select(d => (double)d)),
                    Attributes = piece.Attributes with { Flags = piece.Attributes.Flags | RoadAttrFlags.InTransition },
                };
                // stations in the copy's own plan metres (a point added at each changes no length; the last its end exactly)
                double own = PlanLength(copy);
                drawing[0] = 0;
                drawing[^1] = (float)own;
                result.Add(new RoadTransition { Segment = copy, Stations = drawing, Centre = centre, Anchor = left.Count, Strips = strips });
                replaced[piece] = copy;
                stats.LanePieces++;
            }
            if (replaced.Count == 0) return result;
            for (int i = 0; i < segments.Count; i++)
                if (replaced.TryGetValue(segments[i], out var copy)) segments[i] = copy;
            foreach (var list in allPaint)
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Segment is { } on && replaced.TryGetValue(on, out var copy))
                    {
                        var p = list[i];
                        list[i] = new RoadPaint
                        {
                            Shape = p.Shape, Type = p.Type, Variant = p.Variant, Rgba = p.Rgba, Width = p.Width, Dash = p.Dash, Gap = p.Gap,
                            Vertices = p.Vertices, Segment = copy, Offset = p.Offset, From = p.From, To = p.To, Transition = p.Transition,
                            Boundary = p.Boundary, Indices = p.Indices,
                        };
                        stats.PaintMoved++;
                    }
            return result;
        }

        /// <summary>One side's bands outward from the kerb as transition strips of constant width (ids from <paramref name="id"/>).</summary>
        internal static List<RoadTransitionStrip> Bands(RoadSide side, int stations, int id)
        {
            var bands = new List<RoadTransitionStrip>();
            void Add(StripKind kind, double w) { if (w > 0.005) bands.Add(new() { Kind = kind, Id = id + bands.Count, Travel = 0, Widths = Enumerable.Repeat(RoadTransition.Cm(w), stations).ToArray() }); }
            Add(StripKind.Verge, side.VergeDm / 10.0);
            if (side.HasTrack) { Add(StripKind.Path, side.BikeDm / 10.0); Add(StripKind.Buffer, side.BufferDm / 10.0); }
            Add(StripKind.Sidewalk, side.SidewalkDm / 10.0);
            return bands;
        }

        internal static double PlanLength(RoadSegment s)
        {
            double l = 0;
            for (int i = 1; i < s.PointCount; i++)
            {
                double dx = s.Points[i * 3] - s.Points[i * 3 - 3], dz = s.Points[i * 3 + 2] - s.Points[i * 3 - 1];
                l += Math.Sqrt(dx * dx + dz * dz);
            }
            return l;
        }

        /// <summary>Whether this ramp got its added lane and gore here (a fork gore then leaves its node alone, #2244).</summary>
        internal bool Handles(RoadSegment ramp)
        {
            foreach (var g in gores) if (ReferenceEquals(g.Ramp, ramp)) return true;
            return false;
        }

        /// <summary>
        /// Metres of added pavement beyond <paramref name="seg"/>'s paved edge on one side (<paramref name="right"/> in its drawing
        /// order) at a point (x, z) on its line; 0 where nothing was added. A carriageway's travel right along an added lane (past
        /// an exit's nose out to the ramp's right edge); a ramp's travel left, toward the carriageway, up to the physical nose: all
        /// of it paved to the carriageway's own edge.
        /// </summary>
        public double Extra(RoadSegment seg, bool right, double x, double z)
        {
            sbyte oneWay = seg.Attributes.OneWay;
            if (oneWay == 0) return 0;
            bool travelRight = right == oneWay > 0;
            double extra = 0;
            if (travelRight && lanesOf.TryGetValue(seg, out var ids))
                foreach (int k in ids)
                {
                    var (c, from, to, outer, _) = lanes[k];
                    var pr = c.Project(x, z);
                    if (pr.S >= from && pr.S <= to) extra = Math.Max(extra, outer(pr.S) - c.Half);
                }
            if (!travelRight)
                foreach (var (ramp, c, s0, s1, half) in gores)
                {
                    if (!ReferenceEquals(ramp, seg)) continue;
                    // up to the physical nose the gore is paved from the ramp's left edge to the carriageway's (the strip, the wedge)
                    var pr = c.Project(x, z);
                    if (pr.S >= s0 && pr.S <= s1) extra = Math.Max(extra, (pr.T - half) - c.Half);
                }
            return Math.Max(0, extra);
        }
    }

    public static Widening Plan(List<RoadSegment> segments, List<RoadPaint> paint, List<RoadAreaProp> areas, IEnumerable<List<RoadPaint>> allPaint, Stats stats,
        List<ExitLane>? exits = null, MarkingRules? rules = null)
    {
        var widening = new Widening();
        var carriageways = segments.Where(IsCarriageway).ToList();
        var chains = Chains(carriageways, segments, stats);
        // a country's own freeway lines (#2488): its widths on the whole plan
        if (rules?.Freeway is { } fw)
            foreach (var c in chains) { c.Fw = fw; c.EdgeWidth = fw.Line; }
        var byChain = chains.ToDictionary(c => c, _ => new List<Attachment>());
        var attached = new HashSet<(RoadSegment, bool)>(new EndComparer());
        double cosAttach = Math.Cos(AttachTurnDeg * Math.PI / 180);

        foreach (var ramp in segments)
        {
            if (ramp.Class != RoadClass.Ramp || ramp.Attributes.OneWay == 0 || ramp.PointCount < 2 || ramp.Surface != RoadSurface.Paved) continue;
            var rp = Travel(ramp);
            foreach (bool exit in (ReadOnlySpan<bool>)[true, false])
            {
                var end = exit ? rp[0] : rp[^1];
                var (hx, hz) = Heading(rp, !exit);
                Chain? on = null;
                (double S, double T, double Dist, double Fx, double Fz) at = default;
                double rampHalf = ramp.Width * 0.5;
                foreach (var c in chains)
                {
                    var pr = c.Project(end.X, end.Z);
                    if (Math.Abs(pr.T) > c.Half + rampHalf + AttachReach || pr.S <= 0 || pr.S >= c.Length) continue;
                    if (pr.Fx * hx + pr.Fz * hz < cosAttach) continue;
                    if (on is null || Math.Abs(pr.T) < Math.Abs(at.T)) { on = c; at = pr; }
                }
                if (on is null) { if (NearAnyCarriageway(carriageways, end)) stats.Unattached++; continue; }
                if (at.T < 0) { stats.LeftHand++; continue; }
                if ((ramp.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) { stats.Structure++; continue; }
                if (Layout(ramp).Lanes > 2) { stats.TwoLane++; continue; }   // a two-lane ramp still opens with one added lane; more is a lane drop
                var a = Attach(on, ramp, rp, exit, at.S);
                if (a is null) { stats.NoRoom++; continue; }
                byChain[on].Add(a);
                attached.Add((ramp, exit));
            }
        }

        // forks and merges whose lanes do not add up (#2269): the right road leaves (joins) the left one's line with its lane
        foreach (var (chain, a) in ForkLanes(segments, attached, stats))
            byChain[chain] = [a];

        var index = new Clearance(segments);
        foreach (var (chain, list) in byChain)
        {
            if (list.Count == 0) continue;
            // an added lane that would run over another road (or off the carriageway's ends) is left out
            list.RemoveAll(a =>
            {
                if (a.From < 0 || a.To > chain.Length) { stats.NoRoom++; return true; }
                if (!index.Clear(chain, a, chain.Half + RampStripWidth(chain))) { stats.Blocked++; return true; }
                return false;
            });
            if (exits is not null)
                foreach (var a in list.Where(a => a.Exit && !a.Fork))
                {
                    var at = chain.At(a.From);
                    var g = chain.Off(a.G, OuterStroke(chain));
                    (double S, double T) p = a.PavedLeft.Count > 0 ? a.PavedLeft.MaxBy(q => q.S) : (a.End, chain.Half);
                    var nose = chain.Off(p.S, p.T);
                    exits.Add(new ExitLane(chain.Off(a.From, chain.Half), at.Fx, at.Fz, at.Nx, at.Nz, (g.X, g.Z), (nose.X, nose.Z)));
                }
            // in the ramps' own order along the carriageway: an exit's lane opens before an entrance just behind it ends
            list.Sort((x, y) => x.End.CompareTo(y.End));
            // spans: runs of attachments whose lanes join
            var spans = new List<List<Attachment>>();
            foreach (var a in list)
            {
                if (spans.Count > 0 && a.From <= spans[^1].Max(b => b.To) + WeaveJoin && Joinable(spans[^1][^1], a)) spans[^1].Add(a);
                else spans.Add([a]);
            }
            foreach (var span in spans) Emit(chain, span, paint, areas, allPaint, stats, widening);
        }
        return widening;
    }

    /// <summary>A ramp end, by reference (segments of equal value are still two roads).</summary>
    private sealed class EndComparer : IEqualityComparer<(RoadSegment Seg, bool Exit)>
    {
        public bool Equals((RoadSegment Seg, bool Exit) x, (RoadSegment Seg, bool Exit) y) => ReferenceEquals(x.Seg, y.Seg) && x.Exit == y.Exit;
        public int GetHashCode((RoadSegment Seg, bool Exit) e) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e.Seg) * 2 + (e.Exit ? 1 : 0);
    }

    /// <summary>A lane may run on from an entrance into a later exit (weaving); never from an exit into anything.</summary>
    private static bool Joinable(Attachment before, Attachment after) => !before.Exit && after.Exit;

    private static bool NearAnyCarriageway(List<RoadSegment> carriageways, (double X, double Y, double Z) p)
    {
        foreach (var c in carriageways)
            for (int i = 0; i < c.PointCount; i++)
                if (Math.Abs(c.Points[i * 3] - p.X) < 20 && Math.Abs(c.Points[i * 3 + 2] - p.Z) < 20) return true;
        return false;
    }

    /// <summary>The added lane's strip: from the carriageway's paved edge to the new shoulder's edge.</summary>
    private static double RampStripWidth(Chain c) => OuterEdge(c) - c.Half;

    /// <summary>Offsets right of the axis: the double line's strokes, the added lane's Randlinie, the new paved edge.</summary>
    private static double InnerStroke(Chain c) => c.LaneRight + DoubleStroke * 0.5;
    private static double OuterStroke(Chain c) => c.LaneRight + DoubleStroke + DoubleGap + DoubleStroke * 0.5;
    private static double AddedLaneRight(Chain c) => c.LaneRight + DoubleStroke * 2 + DoubleGap + c.Lane;
    private static double AddedEdgeLine(Chain c) => AddedLaneRight(c) + c.EdgeWidth * 0.5;
    private static double OuterEdge(Chain c) => AddedLaneRight(c) + c.EdgeWidth + c.Shoulder;
    private static double MainEdgeLine(Chain c) => c.LaneRight + c.EdgeWidth * 0.5;

    private static Attachment? Attach(Chain c, RoadSegment ramp, List<(double X, double Y, double Z)> rp, bool exit, double sNode)
    {
        var (rHalf, rLaneRight, rLane, rLanes) = Layout(ramp);
        double rLeftLane = rLaneRight - rLanes * rLane;
        double rEdge = PaintEmitter.HighSpeedEdge(ramp.Class);
        // the ramp's points from its end on the carriageway outward, with their right normals (travel frame of the ramp)
        var walk = exit ? rp : Enumerable.Reverse(rp).ToList();
        var a = new Attachment { Chain = c, Ramp = ramp, Exit = exit };
        double sign = exit ? 1 : -1;   // walking against the ramp's travel on an entrance: its right is our left
        (double X, double Z) RightN(int i)
        {
            var p0 = walk[Math.Max(0, i - 1)];
            var p1 = walk[Math.Min(walk.Count - 1, i + 1)];
            double fx = (p1.X - p0.X) * sign, fz = (p1.Z - p0.Z) * sign, l = Math.Sqrt(fx * fx + fz * fz);
            return l < 1e-9 ? (0, 0) : (-fz / l, fx / l);
        }
        (double S, double T) On(int i, double offset)
        {
            var n = RightN(i);
            var pr = c.Project(walk[i].X + n.X * offset, walk[i].Z + n.Z * offset);
            return (pr.S, pr.T);
        }

        var start = On(0, 0);
        a.End = start.S;
        if (walk.Count > 1)
        {
            var next = On(1, 0);
            double ds = next.S - start.S;
            a.Slope = Math.Abs(ds) > 1e-6 ? (next.T - start.T) / ds : 0;
        }
        a.RampLeftLine = On(0, rLeftLane - rEdge * 0.5).T;
        a.RampRightLine = On(0, rLaneRight + rEdge * 0.5).T;
        a.RampRightEdge = On(0, rHalf).T;
        if (a.RampRightEdge < c.Half + 0.5) return null;   // the ramp starts inside the carriageway: no gore to draw

        // G: the ramp's edge line comes off the double line's outer stroke on a 1:20 run
        double stand = Math.Max(0, a.RampLeftLine - OuterStroke(c));
        double gore = Math.Clamp(stand * GoreRun, GoreMin, GoreMax);
        a.G = a.End - sign * gore;

        // the outline from G to the ramp's first metre, then the ramp's left edge line to the physical nose
        a.Outline.Add((a.G, OuterStroke(c)));
        foreach (double s in Stations(Math.Min(a.G, a.End), Math.Max(a.G, a.End)))
            if (Math.Abs(s - a.G) > 1e-6) a.Outline.Add((s, Ease(s, a.G, OuterStroke(c), a.End, a.RampLeftLine, a.Slope)));
        double walked = 0;
        for (int i = 0; i < walk.Count; i++)
        {
            if (i > 0) walked += Dist(walk[i - 1], walk[i]);
            var line = On(i, rLeftLane - rEdge * 0.5);
            var edge = On(i, -rHalf);
            if (i > 0) a.Outline.Add(line);
            a.PavedLeft.Add(edge);
            if (edge.T - c.Half >= NoseGap || walked >= NoseMax || (exit ? line.S < a.End - 1 : line.S > a.End + 1)) break;
        }
        if (exit)
        {
            a.FullTo = a.G;
            a.Full = a.G - c.L.ExitParallel;
            a.From = a.Full - c.L.ExitTaper;
            a.To = a.End;
        }
        else
        {
            a.From = a.End;
            a.Full = a.G;
            a.FullTo = a.G + c.L.EntryParallel;
            a.To = a.FullTo + c.L.EntryTaper;
        }
        // (#3341) where OSM maps the added lane as the carriageway's own for longer, it is full that far
        if (c.WiderRunAt(a.End, RampNodeReach) is { } osm)
        {
            if (exit && osm.From < a.Full) { a.Full = osm.From; a.From = Math.Max(0, a.Full - c.L.ExitTaper); }
            if (!exit && osm.To > a.FullTo) { a.FullTo = osm.To; a.To = Math.Min(c.Length, a.FullTo + c.L.EntryTaper); }
        }
        return a;
    }

    // ---- clearance ---------------------------------------------------------------------------------------------------------

    /// <summary>Other at-grade roads' ribbons, to keep a strip off them.</summary>
    private sealed class Clearance
    {
        private const double Cell = 20;
        private readonly Dictionary<(int, int), List<(double Ax, double Az, double Bx, double Bz, double Half, RoadSegment Seg)>> _cells = new();

        public Clearance(List<RoadSegment> segments)
        {
            foreach (var s in segments)
            {
                if (s.Class > RoadClass.Lane && s.Class != RoadClass.Ramp) continue;
                if ((s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0 || s.PointCount < 2) continue;
                double half = s.Width * 0.5;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    var e = (s.Points[i * 3], s.Points[i * 3 + 2], s.Points[i * 3 + 3], s.Points[i * 3 + 5], half, s);
                    int c0 = (int)Math.Floor((Math.Min(e.Item1, e.Item3) - half) / Cell), c1 = (int)Math.Floor((Math.Max(e.Item1, e.Item3) + half) / Cell);
                    int r0 = (int)Math.Floor((Math.Min(e.Item2, e.Item4) - half) / Cell), r1 = (int)Math.Floor((Math.Max(e.Item2, e.Item4) + half) / Cell);
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++)
                            (_cells.TryGetValue((c, r), out var l) ? l : _cells[(c, r)] = new()).Add(e);
                }
            }
        }

        /// <summary>No other road's ribbon under the strip's outer half along the parallel lane and the tapers (the gore is the ramp's own).</summary>
        public bool Clear(Chain chain, Attachment a, double outer)
        {
            double lo = a.Exit ? a.From : a.G, hi = a.Exit ? a.G : a.To;
            for (double s = lo; s <= hi; s += Step * 2)
            {
                var p = chain.Off(s, (chain.Half + outer) * 0.5 + 0.5);
                if (!_cells.TryGetValue(((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Z / Cell)), out var list)) continue;
                foreach (var e in list)
                {
                    if (ReferenceEquals(e.Seg, a.Ramp) || chain.Pieces.Contains(e.Seg)) continue;
                    double dx = e.Bx - e.Ax, dz = e.Bz - e.Az, l2 = dx * dx + dz * dz;
                    double u = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - e.Ax) * dx + (p.Z - e.Az) * dz) / l2, 0, 1);
                    double qx = e.Ax + dx * u - p.X, qz = e.Az + dz * u - p.Z;
                    if (qx * qx + qz * qz < e.Half * e.Half)
                    {
                        // a ramp of the same interchange alongside is no obstacle where it is ours already (the other ramp's own gore)
                        if (e.Seg.Class == RoadClass.Ramp) continue;
                        return false;
                    }
                }
            }
            return true;
        }
    }

    // ---- what is written ---------------------------------------------------------------------------------------------------

    private static void Emit(Chain c, List<Attachment> span, List<RoadPaint> paint, List<RoadAreaProp> areas, IEnumerable<List<RoadPaint>> allPaint, Stats stats, Widening widening)
    {
        double from = span.Min(a => a.From), to = span.Max(a => a.To);
        bool weave = span.Count > 1;
        if (weave) stats.Weaves++;
        foreach (var a in span) { if (a.Exit) stats.Exits++; else stats.Entrances++; }

        // the strip's outer edge right of the axis at a station: tapers, full lane, and toward the ramps' own edges at the gores
        var first = span[0];
        var last = span[^1];
        double fullFrom = first.Exit ? first.Full : first.G, fullTo = last.Exit ? last.G : last.FullTo;
        double full = OuterEdge(c);
        double Outer(double s)
        {
            if (first.Exit && s < first.Full) return c.Half + (full - c.Half) * Math.Clamp((s - first.From) / (first.Full - first.From), 0, 1);
            if (!first.Exit && s < first.G) return Ease(s, first.G, full, first.End, first.RampRightEdge, first.Slope);
            if (!last.Exit && s > last.FullTo) return c.Half + (full - c.Half) * Math.Clamp((last.To - s) / (last.To - last.FullTo), 0, 1);
            if (last.Exit && s > last.G) return Ease(s, last.G, full, last.End, last.RampRightEdge, last.Slope);
            return full;
        }
        widening.AddLane(c, from, to, Outer, span.SelectMany(a => new[] { a.From, a.Full, a.FullTo, a.To, a.G, a.End }
            .Concat(Stations(Math.Min(a.G, a.End), Math.Max(a.G, a.End)))));
        foreach (var a in span)
            if (a.PavedLeft.Count > 0)
                widening.AddGore(a.Ramp, c, a.PavedLeft.Min(p => p.S), a.PavedLeft.Max(p => p.S), a.Ramp.Width * 0.5);
        // the added lane's Randlinie, on the same plan
        double EdgeLine(double s)
        {
            double line = AddedEdgeLine(c), main = MainEdgeLine(c);
            if (first.Exit && s < first.Full) return main + (line - main) * Math.Clamp((s - first.From) / (first.Full - first.From), 0, 1);
            if (!first.Exit && s < first.G) return Ease(s, first.G, line, first.End, first.RampRightLine, first.Slope);
            if (!last.Exit && s > last.FullTo) return main + (line - main) * Math.Clamp((last.To - s) / (last.To - last.FullTo), 0, 1);
            if (last.Exit && s > last.G) return Ease(s, last.G, line, last.End, last.RampRightLine, last.Slope);
            return line;
        }

        // 1. the lane itself is the carriageway's own (#2451): its pieces become transitions once every lane is planned
        // (Widening.Transitions), so traffic drives it; only across a junction's cap, which is no piece, is it laid over as a strip
        var stations = Stations(from, to).Where(x => c.InCap(x)).ToList();
        for (int k0 = 0; k0 + 1 < stations.Count; )
        {
            int k1 = k0;
            while (k1 + 1 < stations.Count && stations[k1 + 1] - stations[k1] <= Step * 1.01 && stations[k1 + 1] - stations[k0] <= PieceLength) k1++;
            if (k1 == k0) { k0++; continue; }
            var v = new List<float>();
            var idx = new List<ushort>();
            for (int k = k0; k <= k1; k++)
            {
                // (a little past the cap's ends, so the strip meets the pieces' own lane without a seam)
                double st = k == k0 && !c.InCap(stations[k] - Step) ? stations[k] - 0.5 : k == k1 && !c.InCap(stations[k] + Step) ? stations[k] + 0.5 : stations[k];
                double o = Math.Max(c.Half, Outer(st));
                Add(v, c.Off(st, c.Half - 0.05));
                Add(v, c.Off(st, o));
                if (k > k0)
                {
                    ushort i0 = (ushort)((k - k0 - 1) * 2), i1 = (ushort)(i0 + 1), i2 = (ushort)(i0 + 2), i3 = (ushort)(i0 + 3);
                    idx.AddRange([i0, i2, i3, i0, i3, i1]);
                }
            }
            areas.Add(new RoadAreaProp { Type = AreaPropType.Pavement, Flags = PropFlags.None, Height = 0f, Vertices = v.ToArray(), Indices = idx.ToArray() });
            stats.Strips++;
            k0 = k1;
        }
        stats.LaneM += fullTo - fullFrom;

        // 2. the gores: paved between the ribbons to the physical nose, chevrons from G to it
        foreach (var a in span) Gore(c, a, paint, areas, stats);

        // 3. the carriageway's right Randlinie: cut along the lane and the gores, drawn again as this layout wants it
        double cutFrom = span.Min(a => a.Exit ? a.From : a.PavedLeft.Min(p => p.S)), cutTo = span.Max(a => a.Exit ? a.PavedLeft.Max(p => p.S) : a.To);
        CutRightLine(c, cutFrom, cutTo, allPaint);
        float edgeW = (float)c.EdgeWidth;
        // before the span and after it to the cut's ends: the plain Randlinie
        Line(c, paint, cutFrom, from, _ => MainEdgeLine(c), edgeW, 0, 0);
        Line(c, paint, to, cutTo, _ => MainEdgeLine(c), edgeW, 0, 0);
        // along the gores: the Randlinie is the gore's inner outline
        // (a freeway's gore lines and the lines along its merge or diverge are wide where its rules say so: OTM Book 11 Figs 10, 13)
        float wideW = c.Fw?.Wide ?? edgeW;
        foreach (var a in span)
        {
            if (a.Exit) Line(c, paint, a.G, a.To, _ => MainEdgeLine(c), wideW, 0, 0);
            else Line(c, paint, a.From, a.G, _ => MainEdgeLine(c), wideW, 0, 0);
        }
        // between the through lane and the added one
        double lineFrom = first.Exit ? first.From : first.G + c.L.EntrySolid, lineTo = last.Exit ? last.G : last.FullTo;
        if (c.Fw is { } fw)
        {
            // one continuity line along the whole merge or diverge (OTM Book 11 s. 3.5 p. 50, 53: 20 cm, 3 m / 3 m), in the
            // middle of the band the Swiss double line takes, so the lanes keep their places
            Line(c, paint, first.Exit ? first.From : first.G, lineTo, _ => c.LaneRight + DoubleStroke + DoubleGap * 0.5, fw.Wide, fw.ContinuityDash, fw.ContinuityGap);
        }
        else
        {
            if (!first.Exit) Line(c, paint, first.G, first.G + c.L.EntrySolid, _ => MainEdgeLine(c), edgeW, 0, 0);   // the acceleration area: no lane change yet
            if (weave)
                Line(c, paint, lineFrom, lineTo, _ => c.LaneRight + DoubleStroke * 0.5 + DoubleGap * 0.5, DoubleStroke, PaintEmitter.HighSpeedDash, PaintEmitter.HighSpeedGap);   // a weaving lane: a Leitlinie
            else
            {
                // a double line: broken on the side that may cross it (an exit's through lane, an entrance's added lane)
                bool brokenInside = first.Exit;
                Line(c, paint, lineFrom, lineTo, _ => InnerStroke(c), DoubleStroke, brokenInside ? DoubleDash : 0, brokenInside ? DoubleGapLength : 0);
                Line(c, paint, lineFrom, lineTo, _ => OuterStroke(c), DoubleStroke, brokenInside ? 0 : DoubleDash, brokenInside ? 0 : DoubleGapLength);
            }
        }
        // the added lane's own Randlinie, from the ramp's right edge line round the strip (wide along a freeway's merge or diverge)
        Line(c, paint, from, to, EdgeLine, wideW, 0, 0);

        // 4. across the junction caps inside the span: the carriageway's other lines carry on
        CrossCaps(c, from, to, paint, stats);
    }

    private static void Gore(Chain c, Attachment a, List<RoadPaint> paint, List<RoadAreaProp> areas, Stats stats)
    {
        // the outline as a function of station, from G to P
        var outline = a.Outline.OrderBy(p => p.S).ToList();
        double OutlineAt(double s)
        {
            if (s <= outline[0].S) return outline[0].T;
            for (int i = 0; i + 1 < outline.Count; i++)
                if (s <= outline[i + 1].S) return Lerp(outline[i].T, outline[i + 1].T, (s - outline[i].S) / Math.Max(1e-9, outline[i + 1].S - outline[i].S));
            return outline[^1].T;
        }
        var paved = a.PavedLeft.OrderBy(p => p.S).ToList();
        double PavedAt(double s)
        {
            if (paved.Count == 0) return c.Half;
            if (s <= paved[0].S) return paved[0].T;
            for (int i = 0; i + 1 < paved.Count; i++)
                if (s <= paved[i + 1].S) return Lerp(paved[i].T, paved[i + 1].T, (s - paved[i].S) / Math.Max(1e-9, paved[i + 1].S - paved[i].S));
            return paved[^1].T;
        }
        double pS = a.Exit ? outline[^1].S : outline[0].S;   // the physical nose
        double lo = Math.Min(a.End, pS), hi = Math.Max(a.End, pS);

        // paved between the carriageway's edge and the ramp's, from the ramp's first metre to the nose
        if (hi - lo > 1)
        {
            var st = Stations(lo, hi);
            var v = new List<float>();
            var idx = new List<ushort>();
            for (int k = 0; k < st.Count; k++)
            {
                double t = Math.Max(c.Half, PavedAt(st[k]) + 0.05);
                Add(v, c.Off(st[k], c.Half - 0.05));
                Add(v, c.Off(st[k], t));
                if (k > 0)
                {
                    ushort i0 = (ushort)((k - 1) * 2), i1 = (ushort)(i0 + 1), i2 = (ushort)(i0 + 2), i3 = (ushort)(i0 + 3);
                    idx.AddRange([i0, i2, i3, i0, i3, i1]);
                }
            }
            areas.Add(new RoadAreaProp { Type = AreaPropType.Pavement, Flags = PropFlags.None, Height = 0f, Vertices = v.ToArray(), Indices = idx.ToArray() });
            stats.Strips++;
        }

        // the outline itself (the ramp's left edge line carried to G)
        Line(c, paint, Math.Min(a.G, a.End), Math.Max(a.G, a.End), OutlineAt, c.Fw?.Wide ?? (float)PaintEmitter.HighSpeedEdge(a.Ramp.Class), 0, 0);
        // a freeway gore left plain between its two lines (#2488: OTM Book 11 Figs 10-13 draw no chevrons)
        if (c.Fw is { GoreChevrons: false }) return;

        // chevrons: a V every ChevronStep between the nose and G, its point on the gore's middle, ALWAYS pointing against the
        // carriageway's travel (toward the traffic coming at it), its arms opening downstream: at an exit toward the nose, at an
        // entrance toward G (#2381, the user: "chevrons should ALWAYS point toward traffic"; s runs with travel)
        double inner = MainEdgeLine(c) + c.EdgeWidth * 0.5;
        double gLo = Math.Min(a.G, pS), gHi = Math.Max(a.G, pS), dir = a.Exit ? -1 : 1;   // toward G
        var cv = new List<float>();
        var ci = new List<ushort>();
        void Flush()
        {
            if (ci.Count == 0) return;
            paint.Add(new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.Hatch, Rgba = PaintEmitter.White, Vertices = cv.ToArray(), Indices = ci.ToArray() });
            cv.Clear();
            ci.Clear();
        }
        double pieceStart = double.NaN;
        for (double s = gLo + ChevronStep * 0.5; s < gHi - 0.5; s += ChevronStep)
        {
            double outer = OutlineAt(s) - PaintEmitter.HighSpeedEdge(a.Ramp.Class) * 0.5;
            double w = outer - inner;
            if (w < 1.0) continue;   // where the gore is still a sliver near G
            double mid = (inner + outer) * 0.5, back = Math.Min(w * 0.6, ChevronStep * 0.8), sEnd = s + back;
            double outerEnd = OutlineAt(sEnd) - PaintEmitter.HighSpeedEdge(a.Ramp.Class) * 0.5;
            if (outerEnd - inner < 0.6) continue;
            // the arms go on from the point, downstream, to each edge
            Stroke(c, cv, ci, (s, mid), (sEnd, inner + 0.1), ChevronStroke);
            Stroke(c, cv, ci, (s, mid), (sEnd, outerEnd - 0.1), ChevronStroke);
            stats.Chevrons++;
            if (double.IsNaN(pieceStart)) pieceStart = s;
            if (s - pieceStart >= PieceLength) { Flush(); pieceStart = double.NaN; }
        }
        Flush();
    }

    /// <summary>A stroke as a thin quad from (s, t) to (s, t), plan width <paramref name="width"/>.</summary>
    internal static void Stroke(Chain c, List<float> v, List<ushort> idx, (double S, double T) p0, (double S, double T) p1, double width)
    {
        var a = c.Off(p0.S, p0.T);
        var b = c.Off(p1.S, p1.T);
        double dx = b.X - a.X, dz = b.Z - a.Z, l = Math.Sqrt(dx * dx + dz * dz);
        if (l < 1e-6) return;
        double nx = -dz / l * width * 0.5, nz = dx / l * width * 0.5;
        ushort i = (ushort)(v.Count / 3);
        Add(v, (a.X + nx, a.Y, a.Z + nz));
        Add(v, (a.X - nx, a.Y, a.Z - nz));
        Add(v, (b.X - nx, b.Y, b.Z - nz));
        Add(v, (b.X + nx, b.Y, b.Z + nz));
        idx.AddRange([i, (ushort)(i + 1), (ushort)(i + 2), i, (ushort)(i + 2), (ushort)(i + 3)]);
    }

    /// <summary>A painted line along the chain from station <paramref name="s0"/> to <paramref name="s1"/>, offset by a function of the station.</summary>
    private static void Line(Chain c, List<RoadPaint> paint, double s0, double s1, Func<double, double> offset, float width, float dash, float gap,
        uint rgba = PaintEmitter.White)
    {
        s0 = Math.Max(0, s0);
        s1 = Math.Min(c.Length, s1);
        if (s1 - s0 < 0.5) return;
        var v = new List<float>();
        foreach (double s in Stations(s0, s1)) Add(v, c.Off(s, offset(s)));
        paint.Add(new RoadPaint
        {
            Shape = PaintShape.Polyline, Rgba = rgba, Width = width, Dash = dash, Gap = gap, Vertices = v.ToArray(),
            Type = rgba == PaintEmitter.White ? dash > 0 ? PaintType.WhiteDashed : PaintType.WhiteSolid : dash > 0 ? PaintType.YellowDashed : PaintType.YellowSolid,
        });
    }

    /// <summary>
    /// Removes the carriageway's right Randlinie between two chain stations from the paint already laid along its pieces (what is
    /// left of each is kept, on its piece).
    /// </summary>
    private static void CutRightLine(Chain c, double s0, double s1, IEnumerable<List<RoadPaint>> allPaint)
    {
        foreach (var list in allPaint)
            for (int k = list.Count - 1; k >= 0; k--)
            {
                var q = list[k];
                if (q.Segment is not { } seg || !c.Pieces.Contains(seg) || q.Dash != 0) continue;
                // the right edge of travel: offset sign follows the drawing direction
                double travelOffset = q.Offset * seg.Attributes.OneWay;
                if (Math.Abs(travelOffset - MainEdgeLine(c)) > 0.2) continue;
                var line = q.Vertices;
                int n = line.Length / 3;
                if (n < 2) continue;
                // the line's own metres (along its offset polyline, drawing order) where the chain's stations s0 and s1 fall
                var at = new List<(double Along, double S)>(n);
                double along = 0;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) along += Math.Sqrt(Sq(line[i * 3] - line[i * 3 - 3]) + Sq(line[i * 3 + 2] - line[i * 3 - 1]));
                    at.Add((along, c.Project(line[i * 3], line[i * 3 + 2]).S));
                }
                double lo = double.MaxValue, hi = double.MinValue;
                void Inside(double a) { lo = Math.Min(lo, a); hi = Math.Max(hi, a); }
                for (int i = 0; i < n; i++)
                {
                    if (at[i].S >= s0 && at[i].S <= s1) Inside(at[i].Along);
                    if (i == 0) continue;
                    var (a0, sa) = at[i - 1];
                    var (a1, sb) = at[i];
                    foreach (double target in (ReadOnlySpan<double>)[s0, s1])
                        if ((sa - target) * (sb - target) < 0) Inside(a0 + (a1 - a0) * (target - sa) / (sb - sa));
                }
                if (hi < lo) continue;
                // keep what lies outside the cut, on its piece (From/To are the line's own metres from the piece's start)
                list.RemoveAt(k);
                double f = q.From, t = float.IsPositiveInfinity(q.To) ? q.From + along : q.To;
                if (lo > 1) list.Insert(k, RoadPaint.AlongSegment(seg, q.Type, q.Rgba, q.Width, 0, 0, q.Offset, f, f + lo, q.Variant));
                if (t - (f + hi) > 1) list.Insert(k, RoadPaint.AlongSegment(seg, q.Type, q.Rgba, q.Width, 0, 0, q.Offset, f + hi, t, q.Variant));
            }
    }

    /// <summary>The carriageway's left Randlinie and Leitlinien across each junction cap between two stations (the gaps in its pieces).</summary>
    private static void CrossCaps(Chain c, double s0, double s1, List<RoadPaint> paint, Stats stats)
    {
        var (laneRight, lane, lanes) = (c.LaneRight, c.Lane, c.Lanes);   // the chain's through lanes (#3341: its pieces may differ)
        double laneLeft = laneRight - lanes * lane;
        float edgeW = (float)c.EdgeWidth;
        for (int e = 0; e < c.EdgeSeg.Count; e++)
        {
            if (c.EdgeSeg[e] is not null) continue;
            double a = c.S[e], b = c.S[e + 1];
            if (b < s0 || a > s1 || b - a < 0.5) continue;
            stats.CapsCrossed++;
            Line(c, paint, a, b, _ => laneLeft - c.EdgeWidth * 0.5, edgeW, 0, 0, c.Fw?.LeftEdgeRgba ?? PaintEmitter.White);
            for (int k = 1; k < lanes; k++)
            {
                double off = laneLeft + k * lane;
                if (c.Fw is { } fw) Line(c, paint, a, b, _ => off, fw.Line, fw.Dash, fw.Gap);
                else Line(c, paint, a, b, _ => off, PaintEmitter.LineWidth, PaintEmitter.HighSpeedDash, PaintEmitter.HighSpeedGap);
            }
        }
    }

    internal static List<double> Stations(double from, double to)
    {
        var list = new List<double>();
        if (to <= from) return list;
        int n = Math.Max(1, (int)Math.Ceiling((to - from) / Step));
        for (int i = 0; i <= n; i++) list.Add(from + (to - from) * i / n);
        return list;
    }

    internal static void Add(List<float> v, (double X, double Y, double Z) p)
    {
        v.Add((float)p.X);
        v.Add((float)p.Y);
        v.Add((float)p.Z);
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * Math.Clamp(double.IsFinite(t) ? t : 1, 0, 1);

    /// <summary>
    /// An offset at station <paramref name="s"/> on the way from (<paramref name="s0"/>, <paramref name="t0"/>), level with the
    /// carriageway at G, to (<paramref name="s1"/>, <paramref name="t1"/>) where the ramp's ribbon starts, arriving with its
    /// heading <paramref name="m1"/> (dt/ds): a cubic Hermite (#2480, the user: "the split gore outside doesn't follow the
    /// turn path like the inside one does"). Its end slope is held within 3 times the chord's, so the line never swings back
    /// toward the carriageway (Fritsch-Carlson).
    /// </summary>
    internal static double Ease(double s, double s0, double t0, double s1, double t1, double m1)
    {
        double l = s1 - s0;
        if (Math.Abs(l) < 1e-9 || !double.IsFinite(m1)) return Lerp(t0, t1, Math.Abs(l) < 1e-9 ? 1 : (s - s0) / l);
        double u = Math.Clamp((s - s0) / l, 0, 1), d = t1 - t0, m = m1 * l;   // m: dt/du at the end
        m = d >= 0 ? Math.Clamp(m, 0, 3 * d) : Math.Clamp(m, 3 * d, 0);
        double u2 = u * u, u3 = u2 * u;
        return t0 + d * (3 * u2 - 2 * u3) + m * (u3 - u2);
    }
    private static double Sq(double x) => x * x;
}
