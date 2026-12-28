namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Kerbside parking (#2258, Street life S4 of #2250): the stage's half. <see cref="KerbStreet"/> gives a street the parking strips
/// <see cref="KerbParkingPlanner"/> decides, as an explicit section (#2113); once the explicit streets are written
/// (<see cref="WriteExplicitStreets"/>) <see cref="CutKerbBays"/> cuts every parking strip of every explicit piece, rule-made or a
/// design's, into bays: parallel, 45° or square by the strip's depth, white, blue or private by the place, none at a crosswalk,
/// a bus or tram stop or the piece's ends; paints their lines (<c>PNT2</c>) and writes them into <c>PARK</c> after the tile's lot
/// bays (<see cref="KerbBaysLast"/>), so the car-park fleet (<c>DormantSlots.ForParking</c>) fills them and the lots' slot
/// ordinals never move. Rules and values: docs/notes/tools/kerbside-parking.md.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>
    /// What kerbside parking did, for the region report: what lands in the tiles each block writes (#2510). A street across a block's
    /// edge is planned and cut into bays by every block it reaches (#1660), each keeping its own tiles' part: counted where it lands,
    /// each bay once.
    /// </summary>
    public sealed class KerbStats
    {
        public int Streets, Both, Osm, Angled, Perpendicular, Pieces, Bays, Blue, White, Private, Gaps, Lines, Corrals, ZebrasUnplanned;
        public double Km, StripKm;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    kerbside parking (#2258): {Streets:N0} streets ({Km:F2} km) given strips ({Both:N0} both sides, {Osm:N0} from OSM, {Angled:N0} with 45° bays, {Perpendicular:N0} square), "
            + $"{StripKm:F2} km of strip on {Pieces:N0} pieces cut into {Bays:N0} bays (white {White:N0}, blue {Blue:N0}, private {Private:N0}; {Corrals:N0} bike corrals), {Gaps:N0} gaps at crosswalks and stops, {Lines:N0} lines; {ZebrasUnplanned:N0} zebras drawn off the planned crosswalks the gaps keep clear of (#2514)");
    }

    /// <summary>The street with its parking strips (<see cref="KerbParkingPlanner"/>), or null where it gets none.</summary>
    private static RoadSegment? KerbStreet(RoadSegment segment, Import.OsmOverlayReader.Row? row, StreetPlanner streets, TileId tile, int self,
        KerbStats? stats, Func<TileId, bool>? keeps = null)
    {
        if (Plane.Rules(tile).Markings != MarkingSet.SwissSsv) return null;   // bays marked to the SSV (Art. 79): Swiss streets only so far
        if (!KerbParkingPlanner.Candidate(segment, row)) return null;
        if (streets.Room(segment, tile, self) is not { } room) return null;
        float width = segment.Attributes.WidthCm > 0 ? segment.Attributes.WidthCm / 100f : segment.Width;
        var kerb = KerbParkingPlanner.Plan(segment, width, room, row?.ParkingLeft, row?.ParkingRight,
            (Plane.West(tile) + segment.Points[0], Plane.North(tile) - segment.Points[2]));
        if (KerbDump)
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[kerbdump] {tile.E}_{tile.N} {Plane.West(tile) + segment.Points[segment.Points.Length / 6 * 3]:F0} {Plane.North(tile) - segment.Points[segment.Points.Length / 6 * 3 + 2]:F0} d={room.Density:F2} t={room.Town:F2} fl={KerbParkingPlanner.Fronted(room, room.Left):F2} fr={KerbParkingPlanner.Fronted(room, room.Right):F2} len={room.Along[^1]:F0} -> {kerb?.Left}/{kerb?.Right}"));
        if (kerb is null) return null;
        var x = kerb.Section;
        // counted by the block whose tiles hold its middle (#2510)
        int mid = segment.PointCount / 2;
        if (stats is not null && Lands(keeps, tile, new Vec2(Plane.West(tile) + segment.Points[mid * 3], Plane.North(tile) - segment.Points[mid * 3 + 2])))
        {
            stats.Streets++;
            stats.Km += room.Along[^1] / 1000;
            if (kerb.Left != KerbParkingPlanner.Layout.None && kerb.Right != KerbParkingPlanner.Layout.None) stats.Both++;
            if (kerb.FromOsm) stats.Osm++;
            if (kerb.Left == KerbParkingPlanner.Layout.Angled || kerb.Right == KerbParkingPlanner.Layout.Angled) stats.Angled++;
            if (kerb.Left == KerbParkingPlanner.Layout.Perpendicular || kerb.Right == KerbParkingPlanner.Layout.Perpendicular) stats.Perpendicular++;
        }
        var a = segment.Attributes;
        return new RoadSegment
        {
            Class = segment.Class, Surface = segment.Surface, Flags = segment.Flags, Width = x.CarriagewayWidth, Points = segment.Points,
            Rail = segment.Rail,
            Attributes = a with
            {
                Flags = a.Flags | RoadAttrFlags.Urban,
                LanesForward = (byte)x.LanesForward, LanesBackward = (byte)x.LanesBackward,
                WidthCm = (ushort)Math.Round(x.CarriagewayWidth * 100), Left = x.Side(right: false), Right = x.Side(right: true), Explicit = x,
            },
        };
    }

    /// <summary>A crosswalk keeps the bays this far clear of its bars, each way (VRV Art. 18 al. 2: no parking 5 m before one).</summary>
    public const double KerbZebraClear = 5.0;

    /// <summary>A bus or tram stop keeps this much kerb clear each side of its sign (VRV Art. 18 al. 2: 10 m; the bus's length).</summary>
    public const double KerbStopClear = 15.0;

    /// <summary>
    /// A bus stop's sign stands up to this far along the kerb from the stop's kerb point (<see cref="EmitStops"/> slides it off a taken
    /// spot): the kerb is kept clear from the kerb point, which every block finds alike, this much further (#2514).
    /// </summary>
    public const double KerbStopSlide = 6.0;

    /// <summary>A strip's ends keep this clear (the kerb extension's taper, a dropped kerb).</summary>
    public const double KerbEndClear = 1.0;

    /// <summary>Bay lines, m (SSV Art. 79: parking markings 10-12 cm).</summary>
    public const float KerbLineWidth = 0.10f;

    /// <summary>
    /// A town's kerbside bays are blue zone (a residential quarter's, the most of them in Swiss cities), white and metered in its
    /// centre: <see cref="UrbanField.Town"/> from <see cref="CentreTownAt"/> and the street's density from <see cref="MeteredAt"/>.
    /// A village's few bays are white.
    /// </summary>
    public const double MeteredAt = 0.95, CentreTownAt = 0.93;

    /// <summary><c>KERB_DUMP=1</c>: one line per measured candidate street (density, town, frontage, choice), for tuning the rule.</summary>
    private static readonly bool KerbDump = Environment.GetEnvironmentVariable("KERB_DUMP") == "1";

    /// <summary>One street side in this many is private (yellow, reserved for a house or a business).</summary>
    public const int PrivateOneIn = 12;

    /// <summary>What a pitch along the kerb is for each layout: a parallel bay's length, a 45° bay's 2.5 m over sin 45°, a square bay's width.</summary>
    public static double KerbPitch(KerbParkingPlanner.Layout l) => l switch
    {
        KerbParkingPlanner.Layout.Angled => ParkingBay.StandardWidth / Math.Sin(Math.PI / 4),
        KerbParkingPlanner.Layout.Perpendicular => ParkingBay.StandardWidth,
        _ => ParkingBay.KerbLength,
    };

    /// <summary>
    /// The bays along a free stretch [<paramref name="from"/>, <paramref name="to"/>] (m along a piece) at <paramref name="pitch"/>: as
    /// many as fit, centred in it. The middles, along.
    /// </summary>
    public static List<double> KerbRun(double from, double to, double pitch)
    {
        var list = new List<double>();
        int n = (int)Math.Floor((to - from) / pitch + 1e-9);
        if (n <= 0) return list;
        double start = from + (to - from - n * pitch) * 0.5;
        for (int i = 0; i < n; i++) list.Add(start + (i + 0.5) * pitch);
        return list;
    }

    /// <summary>
    /// The free stretches of a piece <paramref name="length"/> long once its ends and <paramref name="gaps"/> (along, merged or not) are
    /// taken out.
    /// </summary>
    public static List<(double From, double To)> KerbFree(double length, IEnumerable<(double From, double To)> gaps, double endClear = KerbEndClear)
    {
        var cuts = gaps.Where(g => g.To > endClear && g.From < length - endClear).OrderBy(g => g.From).ToList();
        var free = new List<(double, double)>();
        double at = endClear;
        foreach (var (f, t) in cuts)
        {
            if (f > at) free.Add((at, f));
            at = Math.Max(at, t);
        }
        if (length - endClear > at) free.Add((at, length - endClear));
        return free;
    }

    /// <summary>
    /// What keeps the kerb clear of bays, in the plane (#2514): a site and its reach each way along the kerb; and the stops, which draw
    /// riders to a bike corral. Every block that cuts a strip must find the same sites round it, whatever it writes, or a stretch
    /// across a block's edge is cut and centred two ways (#1660's rule): so the sites come from what every block plans alike (the
    /// junctions' planned crosswalks, the stops' kerb points), never from the paint and signs the block writes.
    /// </summary>
    internal sealed record KerbClear(List<(Vec2 At, double Reach)> Sites, List<Vec2> Stops);

    /// <summary>
    /// The crosswalks of every junction the block planned (its own and those beyond whose arms run into it, <see cref="Band"/>):
    /// their bars' middle and half diagonal (<see cref="EmitCrossing"/> lays them from the arm's mouth along and across it), plus
    /// <see cref="KerbZebraClear"/>.
    /// </summary>
    private static IEnumerable<(Vec2 At, double Reach)> PlannedCrosswalks(IEnumerable<JunctionPlan> plans)
    {
        foreach (var jp in plans)
        {
            if (jp.Core is not { } core) continue;
            foreach (var ex in jp.Exterior)
            {
                if (ex.Arm.Axis is not { } axis || core.Mouths.FirstOrDefault(m => m.Arm == ex.Arm.Arm) is not { } mouth) continue;
                var mid = axis.PointAt(mouth.Station);
                var u = axis.DirAt(mouth.Station);
                var right = axis.RightAt(mouth.Station);
                foreach (var b in ex.Bars)
                {
                    if (b.Kind != BarKind.Crosswalk) continue;
                    double half = 0.5 * Math.Sqrt(Sq(b.To - b.From) + Sq(b.Right - b.Left));
                    var at = mid + u * ((b.From + b.To) * 0.5) + right * ((b.Left + b.Right) * 0.5);
                    if (KerbDump)
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"[kerbsite] {at.X:F1} {at.Y:F1} r={half:F1} node={jp.Node} c={jp.Centre.X:F0},{jp.Centre.Y:F0} beyond={jp.Beyond} lights={jp.Lights} mouth={mouth.Station:F2}"));
                    yield return (at, half + KerbZebraClear);
                }
            }
        }
    }

    /// <summary>The yellow bars of the zebras in <paramref name="paint"/>: their middle and how far their corners reach from it.</summary>
    private static IEnumerable<(Vec2 At, double Radius)> PaintedZebras(Dictionary<TileId, List<RoadPaint>> paint)
    {
        foreach (var (key, marks) in paint)
            foreach (var m in marks)
            {
                if (m.Type != PaintType.YellowSolid || m.Shape != PaintShape.Triangles || m.Vertices.Length < 36) continue;
                double sx = 0, sz = 0, far = 0;
                int n = m.Vertices.Length / 3;
                for (int i = 0; i < n; i++) { sx += m.Vertices[i * 3]; sz += m.Vertices[i * 3 + 2]; }
                (sx, sz) = (sx / n, sz / n);
                for (int i = 0; i < n; i++) far = Math.Max(far, Math.Sqrt(Sq(m.Vertices[i * 3] - sx) + Sq(m.Vertices[i * 3 + 2] - sz)));
                yield return (new Vec2(Plane.West(key) + sx, Plane.North(key) - sz), far);
            }
    }

    /// <summary>
    /// The kerb's clear sites round the explicit <paramref name="pieces"/> (#2514): the planned crosswalks and those the
    /// data alone would lay at every junction (<see cref="JunctionCrossingSites"/>), every bus stop's kerb point (<see cref="Kerb"/>) with <see cref="KerbStopClear"/> and <see cref="KerbStopSlide"/>,
    /// every tram stop's sign (<paramref name="tramFeet"/>, wherever it stands). <paramref name="stats"/> counts the zebras the block
    /// painted where it writes that no planned crosswalk covers: the gaps miss those.
    /// </summary>
    private static KerbClear KerbClearSites(List<(TileId Key, RoadTransition T, RoadSegment Piece, ExplicitSection X)> pieces,
        List<JunctionPlan> plans, PriorityResult priority, CrossingNodes? crossings, Dictionary<TileId, List<RoadPaint>> paint,
        List<BusStop> busStops, RoadGenResult result, List<Vec2> tramFeet, KerbStats stats, Func<TileId, bool>? keeps = null)
    {
        var sites = new List<(Vec2 At, double Reach)>();
        var stops = new List<Vec2>();
        if (pieces.Count == 0) return new KerbClear(sites, stops);
        // the pieces' box, for which stops are worth finding a kerb for
        double w = double.MaxValue, e = double.MinValue, s = double.MaxValue, n = double.MinValue;
        foreach (var (key, _, piece, _) in pieces)
            for (int i = 0; i < piece.PointCount; i++)
            {
                double pe = Plane.West(key) + piece.Points[i * 3], pn = Plane.North(key) - piece.Points[i * 3 + 2];
                (w, e, s, n) = (Math.Min(w, pe), Math.Max(e, pe), Math.Min(s, pn), Math.Max(n, pn));
            }
        const double margin = 60;
        bool Near(Vec2 p) => p.X >= w - margin && p.X <= e + margin && p.Y >= s - margin && p.Y <= n + margin;
        var zebras = PaintedZebras(paint).ToList();
        sites.AddRange(PlannedCrosswalks(plans).Where(c => Near(c.At)));
        sites.AddRange(JunctionCrossingSites(priority, result.Network, crossings).Where(c => Near(c.At))
            .Select(c => (c.At, c.Reach + KerbZebraClear)));
        foreach (var (at, radius) in zebras)
            if (Lands(keeps, Plane.TileAt(at.X, at.Y), at) && !sites.Any(c => c.At.DistanceTo(at) < c.Reach - KerbZebraClear + 1.0))
            {
                stats.ZebrasUnplanned++;
                if (KerbDump) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[kerbzebra] {at.X:F1} {at.Y:F1} r={radius:F1}"));
            }
        foreach (var stop in busStops)
        {
            if (!Near(stop.At) || Kerb(stop, result) is not { } k) continue;
            sites.Add((k.Kerb, KerbStopClear + KerbStopSlide));
            stops.Add(k.Kerb);
        }
        foreach (var foot in tramFeet)
        {
            if (!Near(foot)) continue;
            sites.Add((foot, KerbStopClear));
            stops.Add(foot);
        }
        return new KerbClear(sites, stops);
    }

    /// <summary>
    /// Whether what stands at <paramref name="at"/> (the plane), filed under <paramref name="key"/>, lands in a tile the block writes:
    /// <see cref="TileCut"/>'s rule, a lines-frame record by the tile under it, a real tile's in that tile (#2510). Null keeps all.
    /// </summary>
    private static bool Lands(Func<TileId, bool>? keeps, TileId key, Vec2 at) =>
        keeps is null || keeps(key == BlockFrame.Lines ? Plane.TileAt(at.X, at.Y) : key);

    /// <summary>
    /// Cuts every parking strip of the written explicit pieces into bays (see the class): bays into <paramref name="bays"/> under the
    /// piece's key (the block's frame for its lines), lines into <paramref name="paint"/>. <paramref name="stats"/> counts only what
    /// lands in a tile <paramref name="keeps"/> holds (#2510): the rest is another block's, which cuts the same bays and keeps them.
    /// </summary>
    private static void CutKerbBays(List<(TileId Key, RoadTransition T, RoadSegment Piece, ExplicitSection X)> pieces,
        KerbClear kerbClear, Dictionary<TileId, List<RoadPaint>> paint, UrbanField field,
        Dictionary<TileId, List<ParkingBay>> bays, KerbStats stats, CorralSites? corrals = null, Func<TileId, bool>? keeps = null)
    {
        if (pieces.Count == 0) return;
        var clear = kerbClear.Sites;
        var stops = kerbClear.Stops;   // the stops, which draw riders to a corral (#2374)

        foreach (var (key, rt, piece, x) in pieces)
        {
            double length = rt.Stations[^1];
            if (length < ParkingBay.StandardWidth * 2) continue;
            // the piece's line in the plane, for where a clear point falls along it
            var line = new List<Vec2>(piece.PointCount);
            for (int i = 0; i < piece.PointCount; i++) line.Add(new Vec2(Plane.West(key) + piece.Points[i * 3], Plane.North(key) - piece.Points[i * 3 + 2]));
            float half = x.CarriagewayWidth * 0.5f;
            var gaps = new List<(double From, double To)>();
            foreach (var (at, reach) in clear)
            {
                var (along, off) = Along(line, at);
                if (Math.Abs(off) > half + 6 || along < -reach || along > length + reach) continue;
                gaps.Add((along - reach, along + reach));
            }
            var free = KerbFree(length, gaps);
            var mid = line[line.Count / 2];
            bool pieceLands = Lands(keeps, key, mid);
            if (pieceLands) stats.Gaps += gaps.Count;
            if (KerbDump && pieceLands)
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[kerbgaps] {mid.X:F1} {mid.Y:F1} len={length:F1} first={line[0].X:F1},{line[0].Y:F1} gaps={string.Join(";", gaps.Select(g => $"{g.From:F1}-{g.To:F1}"))}"));
            double density = field.Density(mid.X, mid.Y), town = field.Town(mid.X, mid.Y);

            for (int k = x.FirstCarriageway; k <= x.LastCarriageway; k++)
            {
                if (x.Strips[k].Kind != StripKind.Parking) continue;
                bool rightSide = false;
                for (int j = x.FirstCarriageway; j < k; j++) rightSide |= x.Strips[j].Kind == StripKind.CarLane;
                var layout = KerbParkingPlanner.OfDepth(x.Strips[k].Width);
                // the traffic beside it: a one-way street's, else keep right (the right side's along the drawing)
                int travel = x.OneWay != 0 ? x.OneWay : rightSide ? 1 : -1;
                var zone = (int)(KerbHash(line[0], rightSide) % PrivateOneIn) == 0 ? ParkingZone.Private
                    : town < UrbanField.TownAt || town >= CentreTownAt && density >= MeteredAt ? ParkingZone.White : ParkingZone.Blue;
                var (o0, o1) = rt.SpanAt(k, 0);
                // the strip's edge on the lane's side and on the kerb's
                double laneEdge = rightSide ? o0 : o1, kerbEdge = rightSide ? o1 : o0, middle = (o0 + o1) * 0.5;
                double pitch = KerbPitch(layout);
                if (pieceLands)
                {
                    stats.Pieces++;
                    stats.StripKm += length / 1000;
                }
                uint rgba = zone switch { ParkingZone.Blue => PaintEmitter.Blue, ParkingZone.Private => PaintEmitter.Yellow, _ => PaintEmitter.White };
                var type = zone == ParkingZone.Private ? PaintType.YellowSolid : PaintType.WhiteSolid;
                var flags = ParkingBayFlags.Kerbside | layout switch
                {
                    KerbParkingPlanner.Layout.Parallel => ParkingBayFlags.Parallel,
                    KerbParkingPlanner.Layout.Angled => ParkingBayFlags.Angled,
                    _ => ParkingBayFlags.None,
                };
                // an angled bay's divider leans with the traffic: its lane end further along than its kerb end
                double lean = layout == KerbParkingPlanner.Layout.Angled ? Math.Abs(kerbEdge - laneEdge) * travel : 0;

                foreach (var (from, to) in free)
                {
                    var run = KerbRun(from, to - Math.Abs(lean), pitch);
                    if (run.Count == 0) continue;
                    double runFrom = run[0] - pitch * 0.5, runTo = run[^1] + pitch * 0.5;
                    if (travel < 0) (runFrom, runTo) = (runFrom + Math.Abs(lean), runTo + Math.Abs(lean));
                    var corralAt = new List<double>();
                    var corralBay = new bool[run.Count];
                    for (int bi = 0; bi < run.Count; bi++)
                    {
                        double s0 = run[bi];
                        double s = s0 + (travel < 0 ? Math.Abs(lean) : 0) + lean * 0.5;
                        var (bx, by, bz) = PointAt(piece, s, middle);
                        // a bike corral at a run's end (#2374): racks, no car, its own yellow marking
                        bool corral = IsCorral(corrals, new Vec2(Plane.West(key) + bx, Plane.North(key) - bz), bi, run.Count, stops);
                        var (fx, fz) = Forward(piece, s);
                        // the way a parked car faces: with the traffic; a 45° one nose in toward its kerb; a square one into the kerb
                        double tx = fx * travel, tz = fz * travel;
                        double rx = -fz, rz = fx;   // right of the drawing (x east, z south)
                        double kx = rightSide ? rx : -rx, kz = rightSide ? rz : -rz;   // toward the strip's kerb
                        (double hx, double hz) = layout switch
                        {
                            KerbParkingPlanner.Layout.Angled => ((tx + kx) * Math.Sqrt(0.5), (tz + kz) * Math.Sqrt(0.5)),
                            KerbParkingPlanner.Layout.Perpendicular => (kx, kz),
                            _ => (tx, tz),
                        };
                        Get(bays, key).Add(new ParkingBay(bx, by, bz, (float)Math.Atan2(-hx, -hz),
                            corral ? ParkingBayKind.Bicycle : ParkingBayKind.Car, corral ? flags | ParkingBayFlags.Blocked : flags, zone));
                        if (corral) { corralAt.Add(s0); corralBay[bi] = true; }
                        if (Lands(keeps, key, new Vec2(Plane.West(key) + bx, Plane.North(key) - bz)))
                        {
                            stats.Bays++;
                            if (corral) stats.Corrals++;
                            switch (zone)
                            {
                                case ParkingZone.Blue: stats.Blue++; break;
                                case ParkingZone.Private: stats.Private++; break;
                                default: stats.White++; break;
                            }
                        }
                    }
                    // the lines: the edge along the lane over the run, a divider across the strip at every bay's end
                    var list = Get(paint, key);
                    void Mark(params (double S, double O)[] pts)
                    {
                        var v = new float[pts.Length * 3];
                        for (int i = 0; i < pts.Length; i++)
                        {
                            var (px, py, pz) = PointAt(piece, pts[i].S, pts[i].O);
                            (v[i * 3], v[i * 3 + 1], v[i * 3 + 2]) = (px, py, pz);
                        }
                        list.Add(new RoadPaint { Shape = PaintShape.Polyline, Type = type, Rgba = rgba, Width = KerbLineWidth, Vertices = v, Indices = [] });
                        if (Lands(keeps, key, new Vec2(Plane.West(key) + v[0], Plane.North(key) - v[2]))) stats.Lines++;
                    }
                    // a corral's bay keeps only its own yellow outline (#3243): the zone's lines stop at it. Corrals stand only at a
                    // run's ends, so the edge line is shortened, never cut in two
                    int first = 0, last = run.Count - 1;
                    while (first <= last && corralBay[first]) first++;
                    while (last >= first && corralBay[last]) last--;
                    if (first <= last)
                    {
                        double edgeFrom = runFrom + first * pitch, edgeTo = runTo - (run.Count - 1 - last) * pitch;
                        var edge = new List<(double, double)>();
                        for (double s = edgeFrom; s < edgeTo; s += 4.0) edge.Add((s, laneEdge));
                        edge.Add((edgeTo, laneEdge));
                        Mark([.. edge]);
                    }
                    for (int i = 0; i <= run.Count; i++)
                    {
                        if (i > 0 && corralBay[i - 1] || i < run.Count && corralBay[i]) continue;
                        double s = run[0] - pitch * 0.5 + i * pitch + (travel < 0 ? Math.Abs(lean) : 0);
                        Mark((s, laneEdge), (s + lean, kerbEdge));
                    }
                    // a corral's marking (SSV Art. 79 al. 4a, 5): a yellow outline on the bay's own lines, which take no other colour there,
                    // and the "Fahrrad" symbol (5.31) in its middle, along the bay's long side
                    foreach (double s0 in corralAt)
                    {
                        double bayFrom = s0 - pitch * 0.5 + (travel < 0 ? Math.Abs(lean) : 0), across = kerbEdge - laneEdge;
                        double dir = Math.Sign(across), oL = laneEdge, oK = kerbEdge;
                        double LeanAt(double o) => lean * (o - laneEdge) / across;
                        double a0 = bayFrom, a1 = bayFrom + pitch;
                        var ring = new (double S, double O)[]
                        {
                            (a0 + LeanAt(oL), oL), (a1 + LeanAt(oL), oL), (a1 + LeanAt(oK), oK), (a0 + LeanAt(oK), oK), (a0 + LeanAt(oL), oL),
                        };
                        var v = new float[ring.Length * 3];
                        for (int i = 0; i < ring.Length; i++)
                        {
                            var (px, py, pz) = PointAt(piece, ring[i].S, ring[i].O);
                            (v[i * 3], v[i * 3 + 1], v[i * 3 + 2]) = (px, py, pz);
                        }
                        list.Add(new RoadPaint { Shape = PaintShape.Polyline, Type = PaintType.YellowSolid, Rgba = PaintEmitter.Yellow, Width = KerbLineWidth, Vertices = v, Indices = [] });
                        double sm = s0 + (travel < 0 ? Math.Abs(lean) : 0) + lean * 0.5, sym = Network.BikePlanner.SymbolSize * 0.5;
                        // a parallel bay's long side is along the kerb, a 45° or square one's across it (its depth)
                        var (p0, p1) = layout == KerbParkingPlanner.Layout.Parallel
                            ? (PointAt(piece, sm + sym * travel, middle), PointAt(piece, sm - sym * travel, middle))
                            : (PointAt(piece, sm - LeanAt(middle) + LeanAt(middle - dir * sym), middle - dir * sym),
                               PointAt(piece, sm - LeanAt(middle) + LeanAt(middle + dir * sym), middle + dir * sym));
                        list.Add(new RoadPaint
                        {
                            Shape = PaintShape.Polyline, Type = PaintType.BikeSymbol, Rgba = PaintEmitter.Yellow, Width = Network.BikePlanner.SymbolSize,
                            Vertices = [p0.X, p0.Y, p0.Z, p1.X, p1.Y, p1.Z], Indices = [],
                        });
                        if (Lands(keeps, key, new Vec2(Plane.West(key) + p0.X, Plane.North(key) - p0.Z))) stats.Lines += 2;
                    }
                }
            }
        }

        static double Sq(double v) => v * v;
    }

    /// <summary>Lot bays first, in their planner's order, then the kerbside ones by place (#2258): the lots' slot ordinals never move.</summary>
    public static void KerbBaysLast(RoadTile tile)
    {
        if (!tile.Parking.Any(b => (b.Flags & ParkingBayFlags.Kerbside) != 0)) return;
        var lots = tile.Parking.Where(b => (b.Flags & ParkingBayFlags.Kerbside) == 0).ToList();
        var kerb = tile.Parking.Where(b => (b.Flags & ParkingBayFlags.Kerbside) != 0)
            .OrderBy(b => MathF.Round(b.Z * 10)).ThenBy(b => MathF.Round(b.X * 10)).ThenBy(b => b.Heading).ToList();
        tile.Parking.Clear();
        tile.Parking.AddRange(lots);
        tile.Parking.AddRange(kerb);
    }

    /// <summary>A street side's own number, from its first point: the private ones are a fixed one in <see cref="PrivateOneIn"/>.</summary>
    private static uint KerbHash(Vec2 p, bool right)
    {
        uint h = 2166136261;
        foreach (long v in (ReadOnlySpan<long>)[(long)Math.Round(p.X * 10), (long)Math.Round(p.Y * 10), right ? 1 : 0])
            for (int b = 0; b < 8; b++) { h ^= (byte)(v >> (b * 8)); h *= 16777619; }
        return h;
    }

    /// <summary>A plane point's station along a line and its offset right of it (m); past an end, below 0 or beyond the length.</summary>
    private static (double Along, double Off) Along(List<Vec2> line, Vec2 p)
    {
        double best = double.MaxValue, along = 0, off = 0, gone = 0;
        int last = line.Count - 2;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = line[i]; var b = line[i + 1];
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) { gone += len; continue; }
            double raw = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (len * len), t = Math.Clamp(raw, 0, 1);
            double qx = a.X + dx * t - p.X, qy = a.Y + dy * t - p.Y, d = qx * qx + qy * qy;
            if (d < best)
            {
                best = d;
                // (#2514) past an end, how far past it: a point far out on the end's line was "along 0" and cut a gap at the end
                along = gone + (i == 0 && raw < 0 || i == last && raw > 1 ? raw : t) * len;
                // right of the drawing in the plane (y north): (dy, -dx)
                off = ((p.X - a.X) * dy - (p.Y - a.Y) * dx) / len;
            }
            gone += len;
        }
        return (along, off);
    }

    /// <summary>A piece's direction <paramref name="s"/> m along it (x east, z south).</summary>
    private static (double X, double Z) Forward(RoadSegment piece, double s)
    {
        var p = piece.Points;
        double travelled = 0, fx = 0, fz = -1;
        for (int i = 0; i + 1 < piece.PointCount; i++)
        {
            double dx = p[i * 3 + 3] - p[i * 3], dz = p[i * 3 + 5] - p[i * 3 + 2], seg = Math.Sqrt(dx * dx + dz * dz);
            if (seg < 1e-9) continue;
            (fx, fz) = (dx / seg, dz / seg);
            if (travelled + seg >= s) break;
            travelled += seg;
        }
        return (fx, fz);
    }
}
