namespace UnitSport.Tools.RoadGen.Export;

using UnitSport.Terrain.Format;

/// <summary>
/// The export's car lane graph (#2085, schema 2): what a traffic simulation drives on, worked out once here so a reader does not
/// redo the game's joins (<c>LaneGraph.Build</c>, <c>Attach</c>, <c>JoinTrimmedEnds</c>) and lane rules (<c>KeepRight</c>,
/// <c>LaneEdge.LaneAt</c>, <c>LaneApproach.Lateral</c>) from offsets.
///
/// <para>
/// A <b>lane</b> is a polyline in its travel direction: a road piece's lane (one per car lane and direction; a transition's car
/// strips with a pocket's taper, an approach's lanes on a plain piece), a junction path (<c>JPTH</c>), or a <b>link</b> (a straight
/// join across a junction without paths: two trimmed road ends pointing at each other, the game's <c>JoinTrimmedEnds</c>). Each
/// carries where it is a car's own lane (<c>open</c>: a pocket opens part-way, a merging lane closes), its speed limit, its
/// neighbours to change lanes to, the lanes it leads into, the stop line on it, and, on a junction lane, every other junction lane
/// it meets and who gives way there.
/// </para>
///
/// <para>
/// Who gives way: at lights the game's own rule (<see cref="ConflictPoints.Yields"/>, #1046: a turn from a shared lane across
/// oncoming cars); without lights the give-way line (<see cref="RoadAttrFlags.YieldAtStart"/>/<c>End</c>, #121), then a left turn
/// to the others, then the one from the right first. Every other meeting is "keep clear": no rule, but no two cars in it at once.
/// </para>
/// </summary>
public static partial class JsonWriter
{
    private sealed partial class Doc
    {
        /// <summary>A lane narrower than this is not open (no car in it), m: <c>LaneEdge.OpenLane</c>.</summary>
        private const double OpenLane = 1.5;
        /// <summary>A widening lane is a car's own from this width: narrower, it lies between its parent and its place (<c>LaneEdge.OwnLane</c>).</summary>
        private const float OwnLane = 2.5f;
        /// <summary>Two ends this close (m) are one node (the game's 0.5 m snap cells and their neighbours).</summary>
        private const double Snap = 0.6;
        /// <summary>A road lane eases onto (and off) the junction path it joins over this many metres (the game's <c>PathLeadIn</c>).</summary>
        private const double LeadIn = 40;
        /// <summary>An approach's stop line is matched to a road end this close (m, <c>LaneGraph.StopReach</c>).</summary>
        private const double StopReach = 15;
        /// <summary>Trimmed road ends this close are joined by a link (m, <c>JoinTrimmedEnds</c>'s reach).</summary>
        private const double LinkReach = 18;
        /// <summary>Lanes of two pieces meeting at a node are one lane when their offsets are this close (m): further, a lane starts or ends there.</summary>
        private const double LineUp = 1.2;
        /// <summary>Two cars meet where their lines come closer than twice this (m): a car's half width and 5 cm.</summary>
        private const float CarHalf = 0.95f;
        /// <summary>A bus's half width and a little (#2181: a 2.55 m city bus).</summary>
        private const float BusHalf = 1.33f;
        /// <summary>An approach lane change into a pocket that opens at once takes this long, m (<c>LaneApproach.Change</c>).</summary>
        private const float Change = 12f;

        private const int ModeCar = 1, ModeRider = 2, ModeWalker = 4, ModeTram = 8, ModeBus = 16;

        /// <summary>A lane's first mode: whose body and rules it meets the others with (a bus's lane and path meet as a car's, #2181).</summary>
        private static int Primary(GLane l) =>
            (l.Modes & (ModeCar | ModeBus)) != 0 ? ModeCar : (l.Modes & ModeTram) != 0 ? ModeTram : (l.Modes & ModeRider) != 0 ? ModeRider : ModeWalker;

        /// <summary>Half a mover's body and a little (m): two lines closer than both halves meet. A walkers' crossing: its zebra's band (the game's ZebraHalf).</summary>
        private static float Half(int mode) => mode switch { ModeCar => CarHalf, ModeTram => ConflictPoints.TramBody, ModeRider => 0.5f, _ => 1.5f };

        private static ConflictMover MoverOf(int mode) => mode switch
        {
            ModeCar => ConflictMover.Car, ModeTram => ConflictMover.Tram, ModeRider => ConflictMover.Bike, _ => ConflictMover.Walker,
        };

        private sealed class GLane
        {
            /// <summary>cars: road, path, link; riders: bikeLane, sideTrack, roadside, way, ridePath; walkers: walkway, crossing, tie; trams: rail, tramPath.</summary>
            public string Kind = "road";
            /// <summary>Who moves on it (<see cref="ModeCar"/> and the others' bits): a car path riders in the car lane take is both.</summary>
            public int Modes = ModeCar;
            /// <summary>Through a junction (or across a road): its movers hold the zones it meets while on them.</summary>
            public bool Junction;
            /// <summary>A walkers' crossing: lit, zebra, tramYield (an unlit stage over a tram reservation), island; "" else.</summary>
            public string Crossing = "";
            /// <summary>A walkers' lane's other direction (-1 none).</summary>
            public int Reverse = -1;
            /// <summary>Tram stops along it (m): a tram stands with its front there.</summary>
            public readonly List<double> Halts = new();
            /// <summary>Other lanes it runs in (a rider in the car lane, a tram in the street): [from, to] along it and along the other.</summary>
            public readonly List<(int Lane, double From, double To, double OtherFrom, double OtherTo)> Shares = new();
            public int Segment = -1, Path = -1, Index;
            public bool Forward = true;
            public List<(double X, double Y)> Pts = new();
            public double[] Cum = [];
            public double OpenFrom, OpenTo;
            public double SpeedKmh;
            public int Left = -1, Right = -1;
            public readonly List<int> Next = new(), Prev = new();
            public (double At, int Approach, int Lane)? Stop;
            public int Signal = -1, Group = -1;
            public SignalMoves Move;
            public bool GiveWay;
            /// <summary>The control of the road end it leaves (#2231, <c>JCTL</c>): stops, first to arrive, turns on red, timed bans.</summary>
            public RoadEndControl? Control;
            /// <summary>A road lane's offset right of its travel from the centreline at its start and end (joins match on them).</summary>
            public double StartOffset, EndOffset;
            /// <summary>A plain road lane: eased onto the path it joins and off the one it comes from.</summary>
            public bool Bendable;
            public float HalfWidth = 1.5f;
            public (double X, double Y) From, To;   // the nodes a junction lane runs between (its road ends)
            public readonly List<(int Other, double At, double Out, double OtherAt, double OtherOut, bool Yields)> Conflicts = new();
            public readonly List<(string Mover, int Group, double At, double Out)> Crossers = new();
            public double Length => Cum.Length == 0 ? 0 : Cum[^1];
        }

        private readonly List<GLane> _lanes = new();
        /// <summary>Per car segment and direction: its lanes, rightmost first.</summary>
        private readonly Dictionary<(int Seg, bool Fwd), List<int>> _laneSet = new();
        private readonly Dictionary<int, int> _pathLane = new();
        /// <summary>Each approach's road end (segment index, at its end) or none.</summary>
        private (int Seg, bool AtEnd, double Back)[] _approachAt = [];
        /// <summary>Each junction path's road end at either side: segment and end, or the path it carries on from/into (-1 none).</summary>
        private (int Seg, bool AtEnd, int Path)[] _pathFrom = [], _pathTo = [];

        // ---- geometry ----

        private static double[] Cumulative(List<(double X, double Y)> pts)
        {
            var cum = new double[pts.Count];
            for (int i = 1; i < pts.Count; i++)
                cum[i] = cum[i - 1] + Math.Sqrt((pts[i].X - pts[i - 1].X) * (pts[i].X - pts[i - 1].X) + (pts[i].Y - pts[i - 1].Y) * (pts[i].Y - pts[i - 1].Y));
            return cum;
        }

        /// <summary>The line's point and its right normal (of the drawing) at <paramref name="s"/> m along it.</summary>
        private static (double X, double Y, double Nx, double Ny) At(List<(double X, double Y)> line, double[] cum, List<(double X, double Y)> normals, double s)
        {
            int n = line.Count;
            if (s <= 0) return (line[0].X, line[0].Y, normals[0].X, normals[0].Y);
            if (s >= cum[^1]) return (line[n - 1].X, line[n - 1].Y, normals[n - 1].X, normals[n - 1].Y);
            int i = Array.BinarySearch(cum, s);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, n - 2);
            double span = cum[i + 1] - cum[i], t = span > 1e-9 ? (s - cum[i]) / span : 0;
            double nx = normals[i].X + (normals[i + 1].X - normals[i].X) * t, ny = normals[i].Y + (normals[i + 1].Y - normals[i].Y) * t;
            double len = Math.Sqrt(nx * nx + ny * ny);
            if (len > 1e-9) { nx /= len; ny /= len; }
            return (line[i].X + (line[i + 1].X - line[i].X) * t, line[i].Y + (line[i + 1].Y - line[i].Y) * t, nx, ny);
        }

        /// <summary>The unit direction out of a line's end (along it at its last point, against it at its first).</summary>
        private static (double X, double Y) OutOf(List<(double X, double Y)> line, bool atEnd)
        {
            var (a, b) = atEnd ? (line[^2], line[^1]) : (line[1], line[0]);
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            return len < 1e-9 ? (0, 0) : (dx / len, dy / len);
        }

        private static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        private List<(double X, double Y)> Line(RoadTile tile, float[] xyz)
        {
            var line = new List<(double X, double Y)>(xyz.Length / 3);
            for (int i = 0; i + 2 < xyz.Length; i += 3) line.Add(r.Plan(tile, xyz[i], xyz[i + 2]));
            return line;
        }

        /// <summary>A plan line as the xyz floats <see cref="ConflictPoints"/> walks (x east, y 0, z north: distances as on the plan).</summary>
        private static float[] Xyz(List<(double X, double Y)> pts)
        {
            var f = new float[pts.Count * 3];
            for (int i = 0; i < pts.Count; i++) { f[i * 3] = (float)pts[i].X; f[i * 3 + 2] = (float)pts[i].Y; }
            return f;
        }

        // ---- the legal limits (SSV Art. 4a and 22 VRV: 50 in a locality, 80 outside, 100 on an expressway, 120 on a motorway) ----

        private static double LimitKmh(RoadSegment s) => s.Class switch
        {
            RoadClass.Motorway => 120,
            RoadClass.Expressway => 100,
            RoadClass.Ramp => 80,
            _ => (s.Attributes.Flags & RoadAttrFlags.Urban) != 0 ? 50 : 80,
        };

        // ---- building it ----

        private void BuildCarGraph()
        {
            var lines = new List<(double X, double Y)>?[_segments.Count];
            var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
            foreach (var t in r.Tiles) foreach (var tr in t.Transitions) transitionOf[tr.Segment] = tr;
            var car = new List<int>();
            for (int i = 0; i < _segments.Count; i++)
            {
                var (tile, seg) = _segments[i];
                if (seg.PointCount < 2 || !IsCarRoad(seg)) continue;
                var line = Line(tile, seg.Points);
                if (Cumulative(line)[^1] < 1) continue;
                lines[i] = line;
                car.Add(i);
            }

            Attach(car, lines);

            // road lanes, per piece and direction
            foreach (int si in car)
            {
                var seg = _segments[si].Seg;
                foreach (bool fwd in (ReadOnlySpan<bool>)[true, false])
                {
                    if (fwd ? seg.Attributes.OneWay < 0 : seg.Attributes.OneWay > 0) continue;
                    var made = transitionOf.TryGetValue(seg, out var tr) ? TransitionLanes(si, lines[si]!, tr, fwd) : null;
                    if (made is null or { Count: 0 }) made = ApproachLanes(si, lines[si]!, fwd) ?? PlainLanes(si, lines[si]!, fwd);
                    var set = new List<int>();
                    foreach (var lane in made)
                    {
                        lane.Segment = si;
                        lane.Forward = fwd;
                        lane.SpeedKmh = LimitKmh(seg);
                        lane.Index = set.Count;
                        set.Add(_lanes.Count);
                        _lanes.Add(lane);
                    }
                    for (int k = 0; k < set.Count; k++)
                    {
                        if (k > 0) _lanes[set[k]].Right = set[k - 1];
                        if (k + 1 < set.Count) _lanes[set[k]].Left = set[k + 1];
                    }
                    _laneSet[(si, fwd)] = set;
                }
            }

            // every road end and path end, for the joins by position
            var ends = new List<(int Seg, bool AtEnd, (double X, double Y) P)>();
            foreach (int si in car) { var l = lines[si]!; ends.Add((si, false, l[0])); ends.Add((si, true, l[^1])); }
            var allEnds = new List<(int Seg, bool AtEnd, (double X, double Y) P)>();
            for (int si = 0; si < _segments.Count; si++)
            {
                var (tile, seg) = _segments[si];
                if (seg.PointCount < 2) continue;
                allEnds.Add((si, false, r.Plan(tile, seg.Points[0], seg.Points[2])));
                allEnds.Add((si, true, r.Plan(tile, seg.Points[^3], seg.Points[^1])));
            }

            // junction paths: lanes of their own, and their joins (any kind, for the document's junctionPaths)
            _pathFrom = new (int, bool, int)[_paths.Count];
            _pathTo = new (int, bool, int)[_paths.Count];
            var pathEnds = new List<(int Path, (double X, double Y) From, (double X, double Y) To)>();
            for (int pi = 0; pi < _paths.Count; pi++)
            {
                var (tile, p) = _paths[pi];
                var from = r.Plan(tile, p.From.X, p.From.Z);
                var to = r.Plan(tile, p.To.X, p.To.Z);
                pathEnds.Add((pi, from, to));
            }
            for (int pi = 0; pi < _paths.Count; pi++)
            {
                var (_, from, to) = pathEnds[pi];
                _pathFrom[pi] = NearestEnd(allEnds, from, _paths[pi].Path.Kind);
                _pathTo[pi] = NearestEnd(allEnds, to, _paths[pi].Path.Kind);
                if (_pathFrom[pi].Seg < 0) _pathFrom[pi].Path = pathEnds.FindIndex(q => q.Path != pi && _paths[q.Path].Path.Kind == _paths[pi].Path.Kind && Dist(q.To, from) < Snap);
                if (_pathTo[pi].Seg < 0) _pathTo[pi].Path = pathEnds.FindIndex(q => q.Path != pi && _paths[q.Path].Path.Kind == _paths[pi].Path.Kind && Dist(q.From, to) < Snap);
            }
            foreach (int pi in CarPaths())
            {
                var (tile, p) = _paths[pi];
                var pts = Line(tile, p.Points);
                var lane = new GLane
                {
                    Kind = "path", Modes = p.Kind == JunctionPathKind.Bus ? ModeBus : ModeCar, Junction = true, Path = pi, Pts = pts, Cum = Cumulative(pts), OpenFrom = 0, Signal = SignalIndex(tile, p.Signal),
                    Group = p.Signal >= 0 && SignalIndex(tile, p.Signal) >= 0 ? p.Group : -1, Move = p.Move, From = pathEnds[pi].From, To = pathEnds[pi].To,
                    HalfWidth = Math.Max(p.Width, p.ToWidth) * 0.5f,
                };
                lane.OpenTo = lane.Length;
                if (lane.Signal >= 0 && lane.Group >= 0 && r.Signals[lane.Signal].Signal.Plan is var plan && lane.Group < plan.Groups.Count)
                    lane.SpeedKmh = plan.Arms[plan.Groups[lane.Group].Arm].SpeedKmh;
                _pathLane[pi] = _lanes.Count;
                _lanes.Add(lane);
            }

            // joins: road lanes into and out of each car path, and path to path (two cores back to back)
            foreach (int pi in CarPaths())
            {
                var lane = _pathLane[pi];
                var p = _paths[pi].Path;
                if (_pathFrom[pi] is { Seg: >= 0 } f && _laneSet.TryGetValue((f.Seg, f.AtEnd), out var into))
                {
                    int best = NearestLane(into, l => l.EndOffset, p.From.Offset, atEnd: true);
                    if (best >= 0) Join(best, lane);
                    _lanes[lane].GiveWay = _lanes[lane].Signal < 0 && YieldsAt(f.Seg, f.AtEnd);
                    _lanes[lane].Control = ControlAt(f.Seg, f.AtEnd);
                }
                else if (_pathFrom[pi].Path >= 0)
                    // two cores back to back: every car path ending where this one starts, on its lane (by position)
                    foreach (int qi in CarPaths())
                        if (qi != pi && Dist(pathEnds[qi].To, pathEnds[pi].From) < Snap && Dist(_lanes[_pathLane[qi]].Pts[^1], _lanes[lane].Pts[0]) < Snap)
                            Join(_pathLane[qi], lane);
                if (_pathTo[pi] is { Seg: >= 0 } t && _laneSet.TryGetValue((t.Seg, !t.AtEnd), out var outOf))
                {
                    int best = NearestLane(outOf, l => l.StartOffset, -p.To.Offset, atEnd: false);
                    if (best >= 0) Join(lane, best);
                }
            }

            // plain continuations (a split line, a tile seam): every lane in to the nearest lane out, and back
            var pathNode = new HashSet<int>();
            foreach (int pi in CarPaths())
                foreach (var e in new[] { _pathFrom[pi], _pathTo[pi] })
                    if (e.Seg >= 0) pathNode.Add(e.Seg * 2 + (e.AtEnd ? 1 : 0));
            var lonely = new List<(int Seg, bool AtEnd, (double X, double Y) P)>();
            for (int a = 0; a < ends.Count; a++)
            {
                var ea = ends[a];
                if (pathNode.Contains(ea.Seg * 2 + (ea.AtEnd ? 1 : 0))) continue;
                var others = new List<int>();
                for (int b = 0; b < ends.Count; b++)
                    if (b != a && ends[b].Seg != ea.Seg && Dist(ends[b].P, ea.P) < Snap) others.Add(b);
                bool nearPath = pathEnds.Any(q => _paths[q.Path].Path.Kind == JunctionPathKind.Car && (Dist(q.From, ea.P) < Snap || Dist(q.To, ea.P) < Snap));
                if (others.Count == 0) { if (!nearPath) lonely.Add(ea); continue; }
                // the lanes arriving here (driven toward this end) into those leaving from the other ends
                if (!_laneSet.TryGetValue((ea.Seg, ea.AtEnd), out var arriving)) continue;
                foreach (int b in others)
                {
                    var eb = ends[b];
                    if (!_laneSet.TryGetValue((eb.Seg, !eb.AtEnd), out var leaving)) continue;
                    var oa = OutOf(lines[ea.Seg]!, ea.AtEnd);
                    var ob = OutOf(lines[eb.Seg]!, eb.AtEnd);
                    if (oa.X * -ob.X + oa.Y * -ob.Y < 0.5) continue;   // carrying on, not turning back or off
                    // lane to lane where they line up; a lane further than that ends or starts here (its cars change lanes before
                    // or after, as on a road widening at a seam), unless nothing lined up at all
                    bool any = false;
                    foreach (int l in arriving)
                    {
                        if (_lanes[l].OpenTo < _lanes[l].Length - 0.5) continue;   // closed by its end (a merging lane): its cars change out first
                        int k = NearestLane(leaving, x => x.StartOffset, _lanes[l].EndOffset, atEnd: false);
                        if (k >= 0 && Math.Abs(_lanes[k].StartOffset - _lanes[l].EndOffset) < LineUp) { Join(l, k); any = true; }
                    }
                    foreach (int l in leaving)
                    {
                        if (_lanes[l].OpenFrom > 0.5) continue;   // opening after its start: its cars change in
                        int k = NearestLane(arriving, x => x.EndOffset, _lanes[l].StartOffset, atEnd: true);
                        if (k >= 0 && Math.Abs(_lanes[k].EndOffset - _lanes[l].StartOffset) < LineUp) { Join(k, l); any = true; }
                    }
                    if (!any) Join(arriving[0], leaving[0]);
                }
            }

            // links across a junction without paths (none planned there): trimmed ends pointing at each other, lane k to lane k
            for (int a = 0; a < lonely.Count; a++)
                for (int b = 0; b < lonely.Count; b++)
                {
                    if (a == b || lonely[a].Seg == lonely[b].Seg) continue;
                    var (ea, eb) = (lonely[a], lonely[b]);
                    double d = Dist(ea.P, eb.P);
                    if (d < 1 || d > LinkReach) continue;
                    var dir = ((eb.P.X - ea.P.X) / d, (eb.P.Y - ea.P.Y) / d);
                    var oa = OutOf(lines[ea.Seg]!, ea.AtEnd);
                    var ob = OutOf(lines[eb.Seg]!, eb.AtEnd);
                    if (oa.X * dir.Item1 + oa.Y * dir.Item2 < 0.3 || -(ob.X * dir.Item1 + ob.Y * dir.Item2) < 0.3) continue;
                    if (!_laneSet.TryGetValue((ea.Seg, ea.AtEnd), out var arriving) || !_laneSet.TryGetValue((eb.Seg, !eb.AtEnd), out var leaving)) continue;
                    // its move: through within 35 degrees, else left or right (no trig: the same bits everywhere)
                    double cross = oa.X * -ob.Y - oa.Y * -ob.X, dot = oa.X * -ob.X + oa.Y * -ob.Y;
                    var move = dot > 0.819 ? SignalMoves.Through : cross > 0 ? SignalMoves.Left : SignalMoves.Right;
                    for (int k = 0; k < arriving.Count; k++)
                    {
                        var from = _lanes[arriving[k]];
                        var to = _lanes[leaving[Math.Min(k, leaving.Count - 1)]];
                        var pts = new List<(double X, double Y)> { from.Pts[^1], to.Pts[0] };
                        var link = new GLane
                        {
                            Kind = "link", Junction = true, Pts = pts, Cum = Cumulative(pts), Move = move, From = ea.P, To = eb.P,
                            GiveWay = YieldsAt(ea.Seg, ea.AtEnd), Control = ControlAt(ea.Seg, ea.AtEnd), HalfWidth = 1.5f,
                        };
                        link.OpenTo = link.Length;
                        int li = _lanes.Count;
                        _lanes.Add(link);
                        Join(arriving[k], li);
                        Join(li, leaving[Math.Min(k, leaving.Count - 1)]);
                    }
                }

            // a junction lane without lights is as fast as the slower road it joins; then each plain road lane eased onto its paths
            foreach (var l in _lanes)
                if (l.Junction && l.SpeedKmh <= 0)
                {
                    double v = 0;
                    foreach (int p in l.Prev) v = v == 0 ? _lanes[p].SpeedKmh : Math.Min(v, _lanes[p].SpeedKmh);
                    foreach (int n in l.Next) v = v == 0 ? _lanes[n].SpeedKmh : Math.Min(v, _lanes[n].SpeedKmh);
                    l.SpeedKmh = v > 0 ? v : 50;
                }
            foreach (var l in _lanes) if (l.Bendable) Bend(l, lines[l.Segment]!);

            // a car path left with no lane in (or out) after the joins, and a road lane ending (or starting) at it with nothing after (or
            // before) it, the same way: joined (an imported junction's path named a piece of no car lanes beside the one whose lane
            // ended 0.9 m from its start; Geneva Rive had 10 car groups no car could reach)
            const double Loose = 2.5;
            static (double X, double Y) Heading(List<(double X, double Y)> pts, bool atEnd)
            {
                var (a, b) = atEnd ? (pts[^2], pts[^1]) : (pts[0], pts[1]);
                double d = Math.Max(1e-9, Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)));
                return ((b.X - a.X) / d, (b.Y - a.Y) / d);
            }
            for (int i = 0; i < _lanes.Count; i++)
            {
                var path = _lanes[i];
                if (path.Kind != "path" || path.Pts.Count < 2) continue;
                if (path.Prev.Count == 0)
                {
                    var h = Heading(path.Pts, false);
                    int best = -1;
                    double bd = Loose;
                    for (int j = 0; j < _lanes.Count; j++)
                    {
                        var r = _lanes[j];
                        if (r.Junction || r.Modes != ModeCar || r.Next.Count > 0 || r.Pts.Count < 2) continue;
                        double d = Dist(r.Pts[^1], path.Pts[0]);
                        var hr = Heading(r.Pts, true);
                        if (d < bd && hr.X * h.X + hr.Y * h.Y > 0.7) (bd, best) = (d, j);
                    }
                    if (best >= 0) Join(best, i);
                }
                if (path.Next.Count == 0)
                {
                    var h = Heading(path.Pts, true);
                    int best = -1;
                    double bd = Loose;
                    for (int j = 0; j < _lanes.Count; j++)
                    {
                        var r = _lanes[j];
                        if (r.Junction || r.Modes != ModeCar || r.Prev.Count > 0 || r.Pts.Count < 2) continue;
                        double d = Dist(path.Pts[^1], r.Pts[0]);
                        var hr = Heading(r.Pts, false);
                        if (d < bd && hr.X * h.X + hr.Y * h.Y > 0.7) (bd, best) = (d, j);
                    }
                    if (best >= 0) Join(i, best);
                }
            }

            // two car paths between the same lanes (an imported two-lane road whose lanes the graph joins into one at both ends): one
            // is enough (cars on the twins drove side by side 1.65 m apart); the later is left unjoined
            var twins = new HashSet<string>();
            for (int i = 0; i < _lanes.Count; i++)
            {
                var l = _lanes[i];
                if (l.Kind != "path" || l.Prev.Count == 0 || l.Next.Count == 0) continue;
                string key = string.Join(",", l.Prev.OrderBy(x => x)) + "|" + string.Join(",", l.Next.OrderBy(x => x));
                if (twins.Add(key)) continue;
                foreach (int p in l.Prev) _lanes[p].Next.Remove(i);
                foreach (int n in l.Next) _lanes[n].Prev.Remove(i);
                l.Prev.Clear();
                l.Next.Clear();
            }

            // two lanes the same way closer than a car is wide (an imported road narrower than its lanes: two lanes in 3.3 m): one space,
            // its cars in single file (side by side they overlapped)
            ShareAlong(Enumerable.Range(0, _lanes.Count).Where(i => _lanes[i].Modes == ModeCar && !_lanes[i].Junction).ToList(), 2 * CarHalf, neighbours: true);

            // the other modes (#2101): riders, trams, walkers, then everyone's stop lines and where they meet
            BuildRiderLanes();
            BuildTramLanes();
            BuildWalkerLanes();
            Stops();
            RiderStops();
            Conflicts();
        }

        private IEnumerable<int> CarPaths()
        {
            for (int pi = 0; pi < _paths.Count; pi++)
            {
                var p = _paths[pi].Path;
                if (p.Kind is JunctionPathKind.Car or JunctionPathKind.Bus && p.PointCount >= 2) yield return pi;
            }
        }

        private void Join(int from, int to)
        {
            if (_lanes[from].Next.Contains(to)) return;
            _lanes[from].Next.Add(to);
            _lanes[to].Prev.Add(from);
        }

        /// <summary>
        /// A lane's road-end control (#2231; <c>docs/notes/tools/junction-control.md</c>): written only where there is one, so a
        /// region without any keeps its bytes.
        /// </summary>
        private void WriteControl(RoadEndControl c)
        {
            static string Camel(string s) => char.ToLowerInvariant(s[0]) + s[1..];
            w.WriteStartObject("control");
            w.WriteString("junction", Camel(c.Junction.ToString()));
            w.WriteString("source", Camel(c.Source.ToString()));
            w.WriteString("arm", Camel(c.Arm.ToString()));
            if (c.StopBack > 0) Num("stopBack", c.StopBack);
            if ((c.Flags & ArmFlags.RightOnRed) != 0) w.WriteBoolean("rightOnRed", true);
            if ((c.Flags & ArmFlags.LeftOnRed) != 0) w.WriteBoolean("leftOnRed", true);
            if ((c.Flags & ArmFlags.NoTurnOnRedSign) != 0) w.WriteBoolean("noTurnOnRedSign", true);
            if (c.Bans is { Count: > 0 } bans)
            {
                w.WriteStartArray("bans");
                foreach (var ban in bans)
                {
                    w.WriteStartObject();
                    w.WriteNumber("moves", (int)ban.Moves);
                    w.WriteStartArray("windows");
                    foreach (var win in ban.Windows)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("days", win.Days);
                        w.WriteNumber("from", win.From);
                        w.WriteNumber("to", win.To);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }

        private RoadEndControl? ControlAt(int seg, bool atEnd) =>
            atEnd ? _segments[seg].Seg.Attributes.EndControl : _segments[seg].Seg.Attributes.StartControl;

        private bool YieldsAt(int seg, bool atEnd) =>
            (_segments[seg].Seg.Attributes.Flags & (atEnd ? RoadAttrFlags.YieldAtEnd : RoadAttrFlags.YieldAtStart)) != 0;

        /// <summary>The segment end (of a road a path of this kind joins) nearest a point, within <see cref="Snap"/>.</summary>
        private (int Seg, bool AtEnd, int Path) NearestEnd(List<(int Seg, bool AtEnd, (double X, double Y) P)> ends, (double X, double Y) at, JunctionPathKind kind)
        {
            int best = -1;
            bool bestEnd = false;
            double bestD = Snap;
            foreach (var e in ends)
            {
                var seg = _segments[e.Seg].Seg;
                bool fits = kind switch
                {
                    JunctionPathKind.Car or JunctionPathKind.Bus => IsCarRoad(seg),
                    JunctionPathKind.Tram => IsTramTrack(seg),
                    _ => IsRide(seg),
                };
                double d = Dist(e.P, at);
                if (fits && d < bestD) (best, bestEnd, bestD) = (e.Seg, e.AtEnd, d);
            }
            return (best, bestEnd, -1);
        }

        /// <summary>Of a set of lanes, the one whose offset is nearest <paramref name="offset"/>, preferring the open ones at that end.</summary>
        private int NearestLane(List<int> set, Func<GLane, double> offsetOf, double offset, bool atEnd)
        {
            int best = -1;
            double bestD = double.MaxValue;
            foreach (bool openOnly in (ReadOnlySpan<bool>)[true, false])
            {
                foreach (int i in set)
                {
                    var l = _lanes[i];
                    bool open = atEnd ? l.OpenTo >= l.Length - 0.5 : l.OpenFrom <= 0.5;
                    if (openOnly && !open) continue;
                    double d = Math.Abs(offsetOf(l) - offset);
                    if (d < bestD) (best, bestD) = (i, d);
                }
                if (best >= 0) break;
            }
            return best;
        }

        // ---- lanes on a road piece ----

        /// <summary>The arcs a piece's lanes are sampled at: its points, every 2 m near its ends (and all along when <paramref name="dense"/>), and <paramref name="extra"/>.</summary>
        private static List<double> Samples(double[] cum, bool dense, IEnumerable<double>? extra = null)
        {
            double total = cum[^1];
            var list = new List<double>(cum);
            for (double s = 2; s < total; s += 2)
                if (dense || s < LeadIn || s > total - LeadIn) list.Add(s);
            if (extra is not null) foreach (double e in extra) if (e > 0 && e < total) list.Add(e);
            list.Sort();
            // the ends exactly, nothing within 5 cm of the sample before (or of the end)
            var kept = new List<double> { 0 };
            foreach (double s in list)
                if (s - kept[^1] > 0.05 && total - s > 0.05) kept.Add(s);
            kept.Add(total);
            return kept;
        }

        /// <summary>
        /// A lane from its offset (m right of the drawing) at each sample: its points in travel order, its arcs, its start and end
        /// offsets right of its travel, and where it is open (<paramref name="open"/> per sample).
        /// </summary>
        private static GLane LaneFrom(List<(double X, double Y)> line, double[] cum, List<(double X, double Y)> normals, List<double> samples,
            Func<int, double> offsetAt, Func<int, bool> open, bool fwd)
        {
            var pts = new List<(double X, double Y)>(samples.Count);
            var opens = new bool[samples.Count];
            for (int i = 0; i < samples.Count; i++)
            {
                var (x, y, nx, ny) = At(line, cum, normals, samples[i]);
                double o = offsetAt(i);
                pts.Add((x + nx * o, y + ny * o));
                opens[i] = open(i);
            }
            if (!fwd) { pts.Reverse(); Array.Reverse(opens); }
            var lane = new GLane { Pts = pts, Cum = Cumulative(pts) };
            double sign = fwd ? 1 : -1;
            lane.StartOffset = sign * offsetAt(fwd ? 0 : samples.Count - 1);
            lane.EndOffset = sign * offsetAt(fwd ? samples.Count - 1 : 0);
            int first = Array.IndexOf(opens, true), last = Array.LastIndexOf(opens, true);
            (lane.OpenFrom, lane.OpenTo) = first < 0 ? (lane.Length, lane.Length) : (lane.Cum[first], lane.Cum[last]);
            return lane;
        }

        /// <summary>A plain piece's lanes one way (<c>KeepRight</c>'s lines: the rightmost lane and those beside it on the carriageway).</summary>
        private List<GLane> PlainLanes(int si, List<(double X, double Y)> line, bool fwd)
        {
            var seg = _segments[si].Seg;
            var at = seg.Attributes;
            var offsets = new List<double>();
            if (at.OneWay != 0)
            {
                int n = Math.Max(1, (int)Math.Max(at.LanesForward, at.LanesBackward));
                float right = RoadCrossSection.RightLaneOffset(seg.Class, seg.Width, n), lw = RoadCrossSection.LaneWidth(seg.Class);
                // (#2292, as LaneGraph.Build) a one-way with a bus lane: its car lanes share what the edges' bike and bus lanes leave
                bool beside = at.Left.HasBusLane || at.Right.HasBusLane;
                if (beside) (right, lw) = RoadCrossSection.OneWayBesideBus(at, seg.Width, n);
                for (int k = 0; k < n; k++)
                    if (k == 0 || beside || right - lw * (k + 0.5f) >= -seg.Width * 0.5f - 0.05f) offsets.Add(right - lw * k);
            }
            else if ((seg.Flags & RoadFlags.Divided) != 0 || seg.Class == RoadClass.Ramp) offsets.Add(0);
            else
            {
                int back = Math.Max(1, (int)at.LanesBackward), fw = Math.Max(1, (int)at.LanesForward);
                bool shared = seg.Width < 4.5f;
                // (#2292, as LaneGraph.Build since #1107) clear of the edges' bike and bus lanes
                float leftBike = at.Left.EdgeLanes, rightBike = at.Right.EdgeLanes;
                float right = shared ? 0.3f : fwd ? RoadCrossSection.TwoWayLaneOffset(seg.Width, rightBike, leftBike, fw, back)
                    : RoadCrossSection.TwoWayLaneOffset(seg.Width, leftBike, rightBike, back, fw);
                // one lane each way narrower than a car (a Kernfahrbahn's shared core, a narrow road): two cars meeting keep a car's
                // half width and a little off the centre (onto the bike lane's edge or the verge, as drivers do: on an imported road
                // 3 m wide, two cars meeting 1.5 m apart overlapped)
                if (fw == 1 && back == 1 || shared)
                    right = Math.Max(right, CarHalf);
                float lw = shared ? 0f : RoadCrossSection.TwoWayLaneWidth(seg.Width, leftBike, rightBike, back, fw);
                int n = shared ? 1 : fwd ? fw : back;
                for (int k = 0; k < n; k++) offsets.Add(right - lw * k);
            }
            var cum = Cumulative(line);
            var normals = Normals(line);
            var samples = Samples(cum, dense: false);
            double sign = fwd ? 1 : -1;
            var list = new List<GLane>();
            foreach (double o in offsets)
            {
                var lane = LaneFrom(line, cum, normals, samples, _ => sign * o, _ => true, fwd);
                lane.Bendable = true;
                list.Add(lane);
            }
            // (#2292) its bus lane this way (LaneEdge.BusLane: a bus keeps to its centre), joining the mouth's busLane strip; in its place
            // from the right, as a transition's lanes are
            float bus = (seg.Flags & RoadFlags.Divided) != 0 && at.OneWay == 0 ? float.NaN : RoadCrossSection.BusCentre(at, seg.Width, fwd ? 1 : -1);
            if (float.IsFinite(bus))
            {
                var lane = LaneFrom(line, cum, normals, samples, _ => sign * bus, _ => true, fwd);
                (lane.Kind, lane.Modes, lane.Bendable) = ("busLane", ModeBus, true);
                int at2 = 0;
                while (at2 < offsets.Count && offsets[at2] > bus) at2++;
                list.Insert(at2, lane);
            }
            return list;
        }

        /// <summary>
        /// A transition's car strips one way (<c>LaneEdge.LaneAt</c>: an opening lane rides from its parent over to its place as it widens),
        /// and its bus lanes (#2181: kind <c>busLane</c>, buses only; an opening one rides from the car lane beside it).
        /// </summary>
        private static List<GLane> TransitionLanes(int si, List<(double X, double Y)> line, RoadTransition tr, bool fwd)
        {
            var cum = Cumulative(line);
            var normals = Normals(line);
            double total = cum[^1], stations = tr.Stations[^1];
            double ArcOf(double s) => stations > 1e-6 ? s / stations * total : 0;
            double StationOf(double arc) => total > 1e-9 ? stations * arc / total : 0;
            var samples = Samples(cum, dense: true, tr.Stations.Select(s => ArcOf(s)));
            int travel = fwd ? 1 : -1;
            float Mid(int k, double s) { var (a, b) = tr.SpanAt(k, s); return (a + b) * 0.5f; }
            var strips = new List<int>();
            for (int k = 0; k < tr.Strips.Count; k++)
                if (tr.Strips[k].Kind is StripKind.CarLane or StripKind.BusLane && tr.Strips[k].Travel == travel && tr.Strips[k].Widths.Max() >= OpenLane) strips.Add(k);
            var made = new List<(GLane Lane, double Mean)>();
            foreach (int k in strips)
            {
                double Offset(int i)
                {
                    double s = StationOf(samples[i]);
                    float w = tr.WidthAt(k, s), full = Math.Min(tr.Strips[k].Widths.Max(), OwnLane);
                    float centre = Mid(k, s);
                    if (full > 1e-3f && w < full - 0.01f)
                    {
                        int parent = -1;
                        foreach (int q in strips)
                            // (a car lane never opens off a bus lane; a bus lane opens off the car lane beside it)
                            if (q != k && tr.WidthAt(q, s) >= OpenLane && tr.Strips[q].Kind == StripKind.CarLane && (parent < 0 || Math.Abs(q - k) < Math.Abs(parent - k))) parent = q;
                        if (parent >= 0) centre = Mid(parent, s) + (centre - Mid(parent, s)) * (w / full);
                    }
                    return centre;
                }
                var lane = LaneFrom(line, cum, normals, samples, Offset, i => tr.WidthAt(k, StationOf(samples[i])) >= OpenLane, fwd);
                if (tr.Strips[k].Kind == StripKind.BusLane) (lane.Kind, lane.Modes) = ("busLane", ModeBus);
                double mean = 0;
                for (int i = 0; i < samples.Count; i++) mean += Offset(i);
                made.Add((lane, travel * mean / samples.Count));
            }
            // rightmost first: the largest offset right of the travel
            return made.OrderByDescending(m => m.Mean).Select(m => m.Lane).ToList();
        }

        /// <summary>
        /// A plain piece ending at an approach with more than one car lane (#353: no transition gives the lanes): each approach lane as
        /// <c>LaneApproach.Lateral</c> puts it before the stop line, from the piece's usual line onto the original lane's centre over
        /// the 15 m before its lanes start. Null where the piece's end has no such approach.
        /// </summary>
        private List<GLane>? ApproachLanes(int si, List<(double X, double Y)> line, bool fwd)
        {
            int ai = Array.FindIndex(_approachAt, a => a.Seg == si && a.AtEnd == fwd);
            if (ai < 0) return null;
            var a = _approaches[ai].Approach;
            var lanes = a.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).ToArray();
            if (lanes.Length < 2) return null;
            // each lane's parent and the furthest reach (LaneApproach.Make)
            var parent = new int[lanes.Length];
            float reach = 0f;
            for (int i = 0; i < lanes.Length; i++)
            {
                parent[i] = -1;
                reach = Math.Max(reach, lanes[i].TaperFrom);
                float best = lanes[i].TaperFrom + 0.5f;
                foreach (int step in (ReadOnlySpan<int>)[-1, 1])
                    for (int k = i + step; k >= 0 && k < lanes.Length; k += step)
                    {
                        if (lanes[k].TaperFrom > best) { best = lanes[k].TaperFrom; parent[i] = k; }
                        break;
                    }
            }
            static float Ramp(float d, float from, float full) =>
                from <= full + 0.01f ? (d <= full ? 1f : 0f) : Math.Clamp((from - d) / (from - full), 0f, 1f);
            // a root lane (one no other lane branches it from) starts on the piece's own lane nearest it (the game's HasLane, #1172:
            // a road whose lanes run on before the record goes straight to them); of two roots on one plain lane the nearer keeps it
            // and the other opens over its taper, as a pocket does
            var plainLanes = PlainLanes(si, line, fwd);
            var plain = plainLanes.Where(l => l.Modes != ModeBus).Select(l => l.EndOffset).ToArray();   // right of travel
            var home = new double[lanes.Length];
            var opens = new bool[lanes.Length];
            for (int i = 0; i < lanes.Length; i++)
            {
                double at = a.LaneCentre + lanes[i].Offset;
                home[i] = plain.MinBy(o => Math.Abs(o - at));
            }
            for (int i = 0; i < lanes.Length; i++)
                for (int k = 0; k < lanes.Length; k++)
                    if (k != i && parent[i] < 0 && parent[k] < 0 && home[k] == home[i]
                        && Math.Abs(a.LaneCentre + lanes[k].Offset - home[k]) < Math.Abs(a.LaneCentre + lanes[i].Offset - home[i]) - 1e-6) opens[i] = true;
            double Absolute(int i, float d)
            {
                var l = lanes[i];
                float from = l.TaperFrom, full = l.FullFrom;
                double at = a.LaneCentre + l.Offset;
                int p = parent[i];
                if (p < 0) return home[i] + (at - home[i]) * Ramp(d, from, full);
                if (from - full < Change * 0.5f) { from = full + Change * 0.3f; full = Math.Max(0f, full - Change * 0.7f); }
                double lp = Absolute(p, d);
                return lp + (at - lp) * Ramp(d, from, full);
            }
            var cum = Cumulative(line);
            var normals = Normals(line);
            double total = cum[^1], stopArc = total - _approachAt[ai].Back;
            var samples = Samples(cum, dense: true);
            double sign = fwd ? 1 : -1;
            var list = new List<(GLane Lane, double Offset)>();
            for (int i = 0; i < lanes.Length; i++)
            {
                int ii = i;
                // d: metres before the stop line along the travel
                float DOf(int k) => (float)Math.Max(0, fwd ? stopArc - samples[k] : samples[k] - (total - stopArc));
                double Offset(int k) => sign * Absolute(ii, DOf(k));
                bool Open(int k) => (parent[ii] < 0 && !opens[ii]) || Ramp(DOf(k), lanes[ii].TaperFrom, lanes[ii].FullFrom) >= 0.5f;
                list.Add((LaneFrom(line, cum, normals, samples, Offset, Open, fwd), a.LaneCentre + lanes[i].Offset));
            }
            // (#2292) the piece's bus lane runs on beside the approach's car lanes (a Bus approach lane is its own, at the same place)
            foreach (var bus in plainLanes)
                if (bus.Modes == ModeBus) list.Add((bus, bus.EndOffset));
            return list.OrderByDescending(x => x.Offset).Select(x => x.Lane).ToList();
        }

        /// <summary>
        /// A plain lane eased over its last (and first) <see cref="LeadIn"/> m onto the lane of the junction path it joins (the game's
        /// <c>PathLeadIn</c>): the path starts where its lane is at the mouth, which a plain piece's usual line may miss by a metre.
        /// </summary>
        private void Bend(GLane l, List<(double X, double Y)> line)
        {
            var cum = Cumulative(line);
            var normals = Normals(line);
            double Target(List<int> joined, bool atEnd)
            {
                double sum = 0;
                int n = 0;
                foreach (int j in joined)
                {
                    var o = _lanes[j];
                    if (o.Kind != "path") continue;
                    var p = _paths[o.Path].Path;
                    sum += atEnd ? p.From.Offset : -p.To.Offset;
                    n++;
                }
                return n == 0 ? double.NaN : sum / n;
            }
            double endTo = Target(l.Next, true), startTo = Target(l.Prev, false);
            if (double.IsNaN(endTo) && double.IsNaN(startTo)) return;
            double total = cum[^1], lead = Math.Min(LeadIn, total * (double.IsNaN(endTo) || double.IsNaN(startTo) ? 1 : 0.5));
            double sign = l.Forward ? 1 : -1;
            double usual = l.EndOffset;   // a plain lane keeps one offset
            // (a two-way piece's lane keeps a car's half width off the centre even where its paths lie nearer it: an imported road 3 m
            // wide eased both ways onto paths 1.5 m apart, and two cars meeting overlapped)
            var at = _segments[l.Segment].Seg.Attributes;
            bool twoWay = at.OneWay == 0 && (_segments[l.Segment].Seg.Flags & RoadFlags.Divided) == 0 && _segments[l.Segment].Seg.Class != RoadClass.Ramp;
            var travel = Cumulative(l.Pts);
            var pts = new List<(double X, double Y)>(l.Pts.Count);
            for (int i = 0; i < l.Pts.Count; i++)
            {
                // the matching arc along the drawing: lane points lie on the piece's samples in travel order
                double along = travel[i] / Math.Max(1e-9, travel[^1]) * total;
                double o = usual;
                if (!double.IsNaN(endTo) && along > total - lead) o += (endTo - usual) * Math.Clamp((along - (total - lead)) / Math.Max(1e-6, lead - 10), 0, 1);
                if (!double.IsNaN(startTo) && along < lead) o += (startTo - usual) * Math.Clamp((lead - along) / Math.Max(1e-6, lead - 10), 0, 1);
                if (twoWay) o = Math.Max(o, CarHalf);
                double s = l.Forward ? along : total - along;
                var (x, y, nx, ny) = At(line, cum, normals, s);
                pts.Add((x + nx * sign * o, y + ny * sign * o));
            }
            l.Pts = pts;
            l.Cum = Cumulative(pts);
            if (!double.IsNaN(endTo)) l.EndOffset = endTo;
            if (!double.IsNaN(startTo)) l.StartOffset = startTo;
            l.OpenTo = l.Length;
        }

        // ---- approaches and stop lines ----

        /// <summary>
        /// Each approach tied to the road end it stops (the game's <c>LaneGraph.Attach</c>): the end nearest its stop point, of a car
        /// piece driven toward it along the arm (the nearest approach wins an end); how far before that end its stop line lies.
        /// </summary>
        private void Attach(List<int> car, List<(double X, double Y)>?[] lines)
        {
            _approachAt = new (int, bool, double)[_approaches.Count];
            var taken = new Dictionary<(int, bool), (int Approach, double D)>();
            for (int ai = 0; ai < _approaches.Count; ai++)
            {
                _approachAt[ai] = (-1, false, 0);
                var (tile, a) = _approaches[ai];
                var stop = r.Plan(tile, a.X, a.Z);
                double ox = Math.Cos(a.Heading), oy = Math.Sin(a.Heading);
                int best = -1;
                bool bestEnd = false;
                double bestD = StopReach, bestBack = 0;
                foreach (int si in car)
                {
                    var seg = _segments[si].Seg;
                    var line = lines[si]!;
                    foreach (bool atEnd in (ReadOnlySpan<bool>)[true, false])
                    {
                        if (atEnd ? seg.Attributes.OneWay < 0 : seg.Attributes.OneWay > 0) continue;
                        var end = atEnd ? line[^1] : line[0];
                        double d = Dist(end, stop);
                        if (d >= bestD) continue;
                        var dir = OutOf(line, atEnd);   // driving into the junction along the arm: against its way out
                        if (dir.X * -ox + dir.Y * -oy < 0.7) continue;
                        (best, bestEnd, bestD) = (si, atEnd, d);
                        bestBack = (end.X - stop.X) * dir.X + (end.Y - stop.Y) * dir.Y;
                    }
                }
                if (best < 0) continue;
                if (taken.TryGetValue((best, bestEnd), out var had))
                {
                    if (had.D <= bestD) continue;
                    _approachAt[had.Approach] = (-1, false, 0);
                }
                taken[(best, bestEnd)] = (ai, bestD);
                _approachAt[ai] = (best, bestEnd, bestBack);
            }
        }

        /// <summary>Each attached approach's stop line on its piece's lanes (each lane its nearest approach lane's), carried back onto the lane before where it falls short.</summary>
        private void Stops()
        {
            for (int ai = 0; ai < _approaches.Count; ai++)
            {
                var (seg, atEnd, back) = _approachAt[ai];
                if (seg < 0 || !_laneSet.TryGetValue((seg, atEnd), out var set)) continue;
                var a = _approaches[ai].Approach;
                foreach (int li in set)
                {
                    var lane = _lanes[li];
                    int al = -1;
                    double bestD = double.MaxValue;
                    for (int k = 0; k < a.Lanes.Count; k++)
                    {
                        if (a.Lanes[k].Kind != (lane.Modes == ModeBus ? ApproachLaneKind.Bus : ApproachLaneKind.Car)) continue;
                        double d = Math.Abs(a.LaneCentre + a.Lanes[k].Offset - lane.EndOffset);
                        if (d < bestD) (al, bestD) = (k, d);
                    }
                    double at = lane.Length - back - (al >= 0 ? a.Lanes[al].StopBehind : 0);
                    int on = li;
                    // short of this piece: on the one lane before it (a short transition piece before the mouth); past its end (the
                    // approach was nearest the end of the piece before a short mouth piece): on the one road lane after it
                    while (at < 0 && _lanes[on].Prev.Count == 1 && _lanes[_lanes[on].Prev[0]].Kind == lane.Kind)
                    {
                        on = _lanes[on].Prev[0];
                        at += _lanes[on].Length;
                    }
                    while (at > _lanes[on].Length && _lanes[on].Next.Count == 1 && _lanes[_lanes[on].Next[0]].Kind == lane.Kind)
                    {
                        at -= _lanes[on].Length;
                        on = _lanes[on].Next[0];
                    }
                    if (_lanes[on].Stop is null) _lanes[on].Stop = (Math.Clamp(at, 0, _lanes[on].Length), ai, al);
                }
            }
        }

        // ---- conflicts: who gives way where junction lanes meet ----

        private void Conflicts()
        {
            // the lanes that meet others: every junction lane (cars', riders', crossings, trams') and, for the crossings over them, the
            // road lanes of cars and riders
            var meet = new List<int>();
            for (int i = 0; i < _lanes.Count; i++)
                if (_lanes[i].Pts.Count >= 2 && (_lanes[i].Junction || (_lanes[i].Modes & (ModeCar | ModeRider | ModeBus)) != 0 || _lanes[i].Kind == "rail")) meet.Add(i);
            var boxes = meet.Select(i =>
            {
                var p = _lanes[i].Pts;
                return (MinX: p.Min(q => q.X) - 4, MaxX: p.Max(q => q.X) + 4, MinY: p.Min(q => q.Y) - 4, MaxY: p.Max(q => q.Y) + 4);
            }).ToArray();
            var xyz = meet.Select(i => Xyz(_lanes[i].Pts)).ToArray();
            var conflicts = new Dictionary<int, SignalPlan.Conflict[,]>();
            SignalPlan.Conflict[,] ConflictsOf(int signal)
            {
                if (!conflicts.TryGetValue(signal, out var c)) conflicts[signal] = c = r.Signals[signal].Signal.Plan.Conflicts();
                return c;
            }
            // the boxes on a grid, so a lane meets only what lies near it; pairs in index order (deterministic)
            const double Cell = 64;
            var grid = new Dictionary<(long, long), List<int>>();
            for (int k = 0; k < meet.Count; k++)
                for (long cx = (long)Math.Floor(boxes[k].MinX / Cell); cx <= (long)Math.Floor(boxes[k].MaxX / Cell); cx++)
                    for (long cy = (long)Math.Floor(boxes[k].MinY / Cell); cy <= (long)Math.Floor(boxes[k].MaxY / Cell); cy++)
                    {
                        if (!grid.TryGetValue((cx, cy), out var list)) grid[(cx, cy)] = list = new();
                        list.Add(k);
                    }
            var pairs = new SortedSet<(int, int)>();
            foreach (var list in grid.Values)
                for (int x = 0; x < list.Count; x++)
                    for (int y = x + 1; y < list.Count; y++)
                    {
                        var (a, b) = (_lanes[meet[list[x]]], _lanes[meet[list[y]]]);
                        // (a crossing over a road lane, lit or not: the band reaches onto the lanes before and past the junction paths)
                        bool zebra = !a.Junction && b.Crossing is "zebra" or "lit" or "tramYield" || !b.Junction && a.Crossing is "zebra" or "lit" or "tramYield";
                        // (a tram's own track between the junctions and a car's or rider's lane over it: a level crossing)
                        bool rail = a.Kind == "rail" && (b.Modes & (ModeCar | ModeRider | ModeBus)) != 0 || b.Kind == "rail" && (a.Modes & (ModeCar | ModeRider | ModeBus)) != 0;
                        if (a.Junction && b.Junction || zebra || rail) pairs.Add((Math.Min(list[x], list[y]), Math.Max(list[x], list[y])));
                    }
            foreach (var (ia, ib) in pairs)
            {
                var (ba, bb) = (boxes[ia], boxes[ib]);
                if (ba.MaxX < bb.MinX || bb.MaxX < ba.MinX || ba.MaxY < bb.MinY || bb.MaxY < ba.MinY) continue;
                var (a, b) = (_lanes[meet[ia]], _lanes[meet[ib]]);
                int ma = Primary(a), mb = Primary(b);
                if (ma == ModeWalker && mb == ModeWalker) continue;   // walkers pass each other
                // bodies: a car's half width and 5 cm (a narrow arm's two directions, 1.99 m apart, pass; a path's band at a wide mouth
                // made opposing lanes 3 m apart meet), a rider's, a walker's, a tram's
                // (#2181: a bus's path and lane meet as a car's, its body a bus's width)
                float ha = (a.Modes & ModeBus) != 0 ? BusHalf : Half(ma), hb = (b.Modes & ModeBus) != 0 ? BusHalf : Half(mb);
                var wa = new ConflictWay(xyz[ia], a.Group, MoverOf(ma), a.Move, ha);
                var wb = new ConflictWay(xyz[ib], b.Group, MoverOf(mb), b.Move, hb);
                if (ConflictPoints.Meet(wa, ha, wb, hb) is not var (aAt, aOut, _)) continue;
                if (ConflictPoints.Meet(wb, hb, wa, ha) is not var (bAt, bOut, _)) continue;
                // a rail and a road lane running along it (a street tram's: their shared stretch) do not cross; a junction path
                // running onto it does (a car turning onto the tracks drove along a tram standing at their end)
                if ((a.Kind == "rail" || b.Kind == "rail") && ((aOut - aAt > 15 || bOut - bAt > 15) && !a.Junction && !b.Junction || a.Shares.Any(x => x.Lane == meet[ib]))) continue;
                // two paths off one lane: its movers follow one another in it, then part (no zone: one on the other path within its
                // first metres is the one ahead, the reader's rule)
                if (a.Junction && b.Junction && ma == mb && Dist(a.From, b.From) < Snap
                    && a.Prev.Where(p => (_lanes[p].Modes & ma) != 0).Intersect(b.Prev.Where(p => (_lanes[p].Modes & mb) != 0)).Any()) continue;   // (by their own mode's lanes: riders joining two car paths made them one)
                var (aYields, bYields) = Rule(a, b, ma, mb, wa, wb, ConflictsOf, meet[ia] < meet[ib]);
                // a car's and a rider's path into one street, the rider in the car lane past it: the rider merges, and gives way (a bike
                // lane ending into the car lane; a zone both took in turn, held by every rider of a stream through the bike lane's
                // longer green, kept a right turn's cars waiting through every 4 s green of theirs)
                if (a.Junction && b.Junction && ma != mb && (ma | mb) == (ModeCar | ModeRider) && a.Next.Any(x => b.Next.Any(y => x == y
                    || _lanes[x].Shares.Any(sh => sh.Lane == y && sh.From < 1 && sh.OtherFrom < 1))))
                    (aYields, bYields) = (ma == ModeRider, mb == ModeRider);
                a.Conflicts.Add((meet[ib], aAt, aOut, bAt, bOut, aYields));
                b.Conflicts.Add((meet[ia], bAt, bOut, aAt, aOut, bYields));
            }
            foreach (var l in _lanes) l.Conflicts.Sort((x, y) => x.At != y.At ? x.At.CompareTo(y.At) : x.Other.CompareTo(y.Other));
            Crossers();
        }

        /// <summary>
        /// Who gives way where two lanes meet (never both). At one junction's lights the game's rule for cars (<see cref="ConflictPoints.Yields"/>:
        /// a turn from a shared lane across oncoming cars, riders, walkers or trams), a rider's left turn across oncoming cars the
        /// same; trams and walkers never at lights. Without lights: cars and riders to a zebra's walkers and to trams (SVG Art. 33
        /// and 38), walkers to trams (and on an unlit stage over a tram reservation), else between cars and riders the give-way line,
        /// left turns, right before left (<see cref="Priority"/>).
        /// </summary>
        private (bool A, bool B) Rule(GLane a, GLane b, int ma, int mb, ConflictWay wa, ConflictWay wb, Func<int, SignalPlan.Conflict[,]> conflictsOf, bool aFirst)
        {
            bool aLit = a.Signal >= 0 && a.Group >= 0, bLit = b.Signal >= 0 && b.Group >= 0;
            if (aLit && bLit)
            {
                if (a.Signal != b.Signal) return (false, false);
                var plan = r.Signals[a.Signal].Signal.Plan;
                var conf = conflictsOf(a.Signal);
                bool LeftAcross(GLane me, GLane other) =>
                    me.Group < conf.GetLength(0) && other.Group < conf.GetLength(0) && conf[me.Group, other.Group] == SignalPlan.Conflict.Permissive
                    && me.Move == SignalMoves.Left && other.Move != SignalMoves.Left;
                // (a rider turning over a crosswalk green at the same time gives way to its walkers, as a car does: a stream of riders on
                // a car path held J14's crosswalk through the walkers' 4 s green, cycle after cycle)
                bool Together(GLane me, GLane other) =>
                    me.Group < conf.GetLength(0) && other.Group < conf.GetLength(0) && conf[me.Group, other.Group] == SignalPlan.Conflict.Permissive;
                bool ay = ma == ModeCar ? ConflictPoints.Yields(plan, conf, wa, wb)
                    : ma == ModeRider && (mb == ModeCar && LeftAcross(a, b) || mb == ModeWalker && Together(a, b));
                bool by = !ay && (mb == ModeCar ? ConflictPoints.Yields(plan, conf, wb, wa)
                    : mb == ModeRider && (ma == ModeCar && LeftAcross(b, a) || ma == ModeWalker && Together(b, a)));
                return (ay, by);
            }
            // one lit, one not: an unlit stage over a tram reservation (its walkers wait for the trams), else nobody's rule
            if (aLit || bLit)
            {
                if (ma == ModeWalker && a.Crossing == "tramYield" && mb == ModeTram) return (true, false);
                if (mb == ModeWalker && b.Crossing == "tramYield" && ma == ModeTram) return (false, true);
                return (false, false);
            }
            // without lights: the walkers on a zebra first, trams over everything
            if (ma == ModeWalker || mb == ModeWalker)
            {
                var (walker, other) = ma == ModeWalker ? (a, mb) : (b, ma);
                bool walkerYields = other == ModeTram || walker.Crossing == "tramYield";
                return ma == ModeWalker ? (walkerYields, !walkerYields) : (!walkerYields, walkerYields);
            }
            if (ma == ModeTram || mb == ModeTram) return ma == ModeTram && mb == ModeTram ? Priority(a, b, aFirst) : (ma != ModeTram, mb != ModeTram);
            return Priority(a, b, aFirst);
        }

        /// <summary>
        /// Who gives way between two unlit junction lanes that meet: the one from a give-way line to the other; between equals a left
        /// turn to the others, then the one with the other coming from its right (Swiss right before left, SVG Art. 36); a tie goes to
        /// <paramref name="aFirst"/>'s lane. Never both.
        /// </summary>
        private static (bool A, bool B) Priority(GLane a, GLane b, bool aFirst)
        {
            if (a.GiveWay != b.GiveWay) return (a.GiveWay, b.GiveWay);
            bool aLeft = a.Move == SignalMoves.Left, bLeft = b.Move == SignalMoves.Left;
            if (aLeft != bLeft) return (aLeft, bLeft);
            // from its right: the other's start on the right of this one's first heading
            double Side(GLane me, GLane other)
            {
                var (p0, p1) = (me.Pts[0], me.Pts[Math.Min(1, me.Pts.Count - 1)]);
                double dx = p1.X - p0.X, dy = p1.Y - p0.Y;
                return dx * (other.Pts[0].Y - p0.Y) - dy * (other.Pts[0].X - p0.X);   // > 0: on the left
            }
            double sa = Side(a, b), sb = Side(b, a);
            if (sa < -0.5 && sb >= -0.5) return (true, false);
            if (sb < -0.5 && sa >= -0.5) return (false, true);
            return aFirst ? (false, true) : (true, false);
        }

        /// <summary>A lit car path's points where it gives way to riders, trams and walkers (<see cref="ConflictPoints.For"/>; the car ones are its conflicts).</summary>
        private void Crossers()
        {
            for (int k = 0; k < r.Signals.Count; k++)
            {
                var (tile, s) = r.Signals[k];
                var ways = new List<ConflictWay>();
                var carLane = new List<int>();
                foreach (int pi in Enumerable.Range(0, _paths.Count))
                {
                    var (pt, p) = _paths[pi];
                    if (SignalIndex(pt, p.Signal) != k || p.PointCount < 2) continue;
                    var mover = p.Kind switch { JunctionPathKind.Car => ConflictMover.Car, JunctionPathKind.Tram => ConflictMover.Tram, JunctionPathKind.Bus => ConflictMover.Bus, _ => ConflictMover.Bike };
                    ways.Add(new ConflictWay(Xyz(Line(pt, p.Points)), p.Group, mover, p.Move, p.Width * 0.5f));
                    carLane.Add(p.Kind == JunctionPathKind.Car && _pathLane.TryGetValue(pi, out int li) ? li : -1);
                }
                foreach (var line in s.ConflictLines)
                    if (line.Mover == ConflictMover.Walker)
                    {
                        ways.Add(new ConflictWay(Xyz(Line(tile, line.Points)), line.Group, ConflictMover.Walker, SignalMoves.None, 1.5f));
                        carLane.Add(-1);
                    }
                if (!carLane.Any(c => c >= 0)) continue;
                var conflicts = s.Plan.Conflicts();
                for (int i = 0; i < ways.Count; i++)
                {
                    if (carLane[i] < 0) continue;
                    foreach (var y in ConflictPoints.For(s.Plan, conflicts, ways, i))
                        if (ways[y.Other].Mover != ConflictMover.Car)
                            _lanes[carLane[i]].Crossers.Add((Name(ways[y.Other].Mover), ways[y.Other].Group, y.At, y.Out));
                }
            }
        }

        // ---- writing it ----

        private void LaneGraph()
        {
            w.WriteStartObject("laneGraph");
            w.WriteStartObject("modes");
            w.WriteNumber("car", ModeCar);
            w.WriteNumber("rider", ModeRider);
            w.WriteNumber("walker", ModeWalker);
            w.WriteNumber("tram", ModeTram);
            w.WriteNumber("bus", ModeBus);
            w.WriteEndObject();
            w.WriteStartArray("lanes");
            foreach (var l in _lanes)
            {
                w.WriteStartObject();
                w.WriteString("kind", l.Kind);
                w.WriteNumber("modes", l.Modes);
                w.WriteBoolean("junction", l.Junction);
                if (l.Crossing.Length > 0) w.WriteString("crossing", l.Crossing);
                if (l.Reverse >= 0) w.WriteNumber("reverse", l.Reverse);
                w.WriteNumber("segment", l.Segment);
                w.WriteNumber("path", l.Path);
                w.WriteBoolean("forward", l.Forward);
                w.WriteNumber("index", l.Index);
                Num("length", l.Length);
                w.WriteStartArray("open");
                Num(l.OpenFrom);
                Num(l.OpenTo);
                w.WriteEndArray();
                Num("speedKmh", l.SpeedKmh, 1);
                w.WriteNumber("left", l.Left);
                w.WriteNumber("right", l.Right);
                w.WriteStartArray("next");
                foreach (int n in l.Next) w.WriteNumberValue(n);
                w.WriteEndArray();
                if (l.Stop is var (at, ap, al))
                {
                    w.WriteStartObject("stop");
                    Num("at", at);
                    w.WriteNumber("approach", ap);
                    w.WriteNumber("lane", al);
                    w.WriteNumber("signal", SignalIndex(_approaches[ap].Tile, _approaches[ap].Approach.Signal));
                    w.WriteEndObject();
                }
                else w.WriteNull("stop");
                w.WriteNumber("signal", l.Signal);
                w.WriteNumber("group", l.Group);
                w.WriteNumber("move", (int)l.Move);
                w.WriteBoolean("giveWay", l.GiveWay);
                if (l.Control is { } jc) WriteControl(jc);
                w.WriteStartArray("conflicts");
                foreach (var c in l.Conflicts)
                {
                    w.WriteStartObject();
                    w.WriteNumber("lane", c.Other);
                    Num("at", c.At);
                    Num("out", c.Out);
                    Num("otherAt", c.OtherAt);
                    Num("otherOut", c.OtherOut);
                    w.WriteBoolean("yields", c.Yields);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("crossers");
                foreach (var (mover, group, cAt, cOut) in l.Crossers)
                {
                    w.WriteStartObject();
                    w.WriteString("mover", mover);
                    w.WriteNumber("group", group);
                    Num("at", cAt);
                    Num("out", cOut);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (l.Halts.Count > 0)
                {
                    w.WriteStartArray("halts");
                    foreach (double h in l.Halts) Num(h);
                    w.WriteEndArray();
                }
                if (l.Shares.Count > 0)
                {
                    w.WriteStartArray("shares");
                    foreach (var (lane, from, to, oFrom, oTo) in l.Shares)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("lane", lane);
                        w.WriteStartArray("along");
                        Num(from);
                        Num(to);
                        w.WriteEndArray();
                        w.WriteStartArray("other");
                        Num(oFrom);
                        Num(oTo);
                        w.WriteEndArray();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                PlanPoints("points", l.Pts);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        /// <summary>A path end's or approach's road end: <c>segment</c> and <c>end</c> ("start", "end"; null without), and the path it carries on from or into.</summary>
        private void Joined(int seg, bool atEnd, int path)
        {
            w.WriteNumber("segment", seg);
            if (seg >= 0) w.WriteString("end", atEnd ? "end" : "start");
            else w.WriteNull("end");
            w.WriteNumber("path", path);
        }
    }
}
