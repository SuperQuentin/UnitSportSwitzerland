namespace UnitSport.Tools.RoadGen.Export;

using UnitSport.Terrain.Format;

/// <summary>
/// The lane graph's other modes (#2101, schema 3): riders, walkers and trams, as the game's ride, walk and tram graphs build them
/// (<c>LaneGraph.BuildRides</c>, <c>BuildWalks</c>, <c>BuildTrams</c>), in the same lane shape as the cars' (<c>JsonWriter.CarGraph.cs</c>):
/// polylines in their travel direction, joined by <c>next</c>, with their stop lines and lights; the conflict pass meets them all.
/// <list type="bullet">
/// <item>Riders: each street piece's side on their right (its painted lane, its separated path, else the car lane 0.9 m in from
/// the edge, which they share with the cars), tracks and cycle paths, their own junction paths, and the cars' junction paths where
/// their own miss an exit. Their stop line is their bike lane's (an advanced stop line or a box lies ahead of the cars').</item>
/// <item>Walkers: sidewalk lines and paths, the lights' crossings (two-stage ones joined across their island), zebras read off
/// the paint, each crossing end tied to the nearest walkway; both directions of each piece.</item>
/// <item>Trams: the tracks, run the way <see cref="TramTracks.Directions"/> finds, cut where a core's tram paths take over; tram
/// stops off the signs; the stop line before a lit tram path; a tram in the street shares the car lanes it runs in.</item>
/// </list>
/// </summary>
public static partial class JsonWriter
{
    private sealed partial class Doc
    {
        private readonly Dictionary<int, int> _ridePathLane = new(), _tramPathLane = new();
        private readonly Dictionary<(int Seg, bool Fwd), int> _rideLane = new();

        // ---- riders ----

        /// <summary>A street riders may use (the game's <c>RideableStreet</c>): no motorway, expressway or ramp, no stairs, ford or tunnel.</summary>
        private static bool RideableStreet(RoadSegment s) =>
            s.Class is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane
            && (s.Flags & (RoadFlags.Stairs | RoadFlags.Ford | RoadFlags.Tunnel)) == 0;

        /// <summary>A way with no cars riders take: a track, or a path or square in the cycling networks.</summary>
        private static bool RideableWay(RoadSegment s) =>
            (s.Flags & (RoadFlags.Stairs | RoadFlags.Ford)) == 0
            && (s.Class == RoadClass.Track || s.Class is RoadClass.Path or RoadClass.Square && (s.Flags & (RoadFlags.Cycle | RoadFlags.MountainBike)) != 0);

        private void BuildRiderLanes()
        {
            var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
            foreach (var t in r.Tiles) foreach (var tr in t.Transitions) transitionOf[tr.Segment] = tr;
            for (int si = 0; si < _segments.Count; si++)
            {
                var (tile, seg) = _segments[si];
                bool street = RideableStreet(seg), way = !street && RideableWay(seg);
                if (seg.PointCount < 2 || !street && !way) continue;
                var line = Line(tile, seg.Points);
                var cum = Cumulative(line);
                if (cum[^1] < 1) continue;
                var normals = Normals(line);
                var at = seg.Attributes;
                transitionOf.TryGetValue(seg, out var tr);
                double total = cum[^1];
                foreach (bool fwd in (ReadOnlySpan<bool>)[true, false])
                {
                    var rs = fwd ? at.Right : at.Left;
                    string side = way ? "way" : rs.HasLane ? "bikeLane" : rs.HasTrack ? "sideTrack" : "roadside";
                    // a one-way street: riders with its cars, against them only on a lane or a path of their own (contraflow, #769)
                    if (side == "roadside" && (fwd ? at.OneWay < 0 : at.OneWay > 0)) continue;
                    double sign = fwd ? 1 : -1;
                    var samples = Samples(cum, dense: tr is not null);
                    double Offset(int i)
                    {
                        if (way) return sign * (seg.Width >= 2.5f ? 0.5 : 0);
                        if (tr is not null && StripLateral(tr, fwd, tr.Stations[^1] * samples[i] / total, side) is { } c) return c;
                        double half = seg.Width * 0.5, shift = rs.ShiftAt(samples[i] / total);
                        return sign * side switch
                        {
                            "bikeLane" => half + shift - rs.BikeDm / 20.0,
                            "sideTrack" => half + shift + RoadStreetSection.TrackCentre(rs),
                            _ => Math.Max(0.3, half - 0.9),
                        };
                    }
                    var lane = LaneFrom(line, cum, normals, samples, Offset, _ => true, fwd);
                    lane.Kind = side;
                    lane.Modes = ModeRider;
                    lane.Segment = si;
                    lane.Forward = fwd;
                    lane.SpeedKmh = 20;
                    lane.HalfWidth = 0.5f;
                    (lane.From, lane.To) = fwd ? (line[0], line[^1]) : (line[^1], line[0]);
                    int li = _lanes.Count;
                    _rideLane[(si, fwd)] = li;
                    _lanes.Add(lane);
                    // in the car lane: the cars there follow the rider, and it them
                }
            }

            // the riders' own junction paths (a bike lane's, a separated path's round the core)
            for (int pi = 0; pi < _paths.Count; pi++)
            {
                var (tile, p) = _paths[pi];
                if (p.Kind is not (JunctionPathKind.Bike or JunctionPathKind.Path) || p.PointCount < 2) continue;
                var pts = Line(tile, p.Points);
                var lane = new GLane
                {
                    Kind = "ridePath", Modes = ModeRider, Junction = true, Path = pi, Pts = pts, Cum = Cumulative(pts), Move = p.Move,
                    Signal = SignalIndex(tile, p.Signal), From = r.Plan(tile, p.From.X, p.From.Z), To = r.Plan(tile, p.To.X, p.To.Z),
                    HalfWidth = 0.5f, SpeedKmh = 18,
                };
                if (lane.Length < 0.5) continue;
                lane.Group = lane.Signal >= 0 ? p.Group : -1;
                lane.OpenTo = lane.Length;
                _ridePathLane[pi] = _lanes.Count;
                _lanes.Add(lane);
            }

            // in the car lane: the car lanes it runs in (the kerbside one, and one beside it on a narrow carriageway), the same way
            ShareAlong(Enumerable.Range(0, _lanes.Count).Where(i => _lanes[i].Kind == "roadside").ToList(), 0.5 + CarHalf);
            var riders = Enumerable.Range(0, _lanes.Count).Where(i => _lanes[i].Modes == ModeRider && !_lanes[i].Junction).ToList();
            static (double X, double Y) Dir(List<(double X, double Y)> p, bool atEnd)
            {
                var (a, b) = atEnd ? (p[^2], p[^1]) : (p[0], p[1]);
                double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy);
                return l < 1e-9 ? (0, 0) : (dx / l, dy / l);
            }
            static double Dot((double X, double Y) a, (double X, double Y) b) => a.X * b.X + a.Y * b.Y;
            int NearestRider(IEnumerable<int> set, (double X, double Y) at, (double X, double Y) dir, bool atEnd, double within)
            {
                int best = -1;
                double bestD = within;
                foreach (int i in set)
                {
                    var l = _lanes[i];
                    var end = atEnd ? l.Pts[^1] : l.Pts[0];
                    double d = Dist(end, at);
                    if (d < bestD && Dot(Dir(l.Pts, atEnd), dir) > 0.3) (best, bestD) = (i, d);
                }
                return best;
            }
            // own paths: from the rider lane ending at their start, onto the one starting at their end
            foreach (var (pi, li) in _ridePathLane.OrderBy(x => x.Key))
            {
                var p = _lanes[li];
                int from = NearestRider(riders, p.Pts[0], Dir(p.Pts, false), atEnd: true, 4);
                if (from >= 0) Join(from, li);
                int to = NearestRider(riders, p.Pts[^1], Dir(p.Pts, true), atEnd: false, 4);
                if (to >= 0) Join(li, to);
            }
            foreach (var (_, a) in _ridePathLane)
                foreach (var (_, b) in _ridePathLane)
                    if (a != b && Dist(_lanes[a].Pts[^1], _lanes[b].Pts[0]) < Snap) Join(a, b);
            // the cars' junction paths and links, where a rider's own paths miss that exit (a left with no left-turn bike lane): it
            // takes the car lane's way through (the game's #1192), then back onto its own side
            var carJunction = Enumerable.Range(0, _lanes.Count).Where(i => _lanes[i].Junction && (_lanes[i].Modes & ModeCar) != 0
                && _lanes[i].Prev.Any(p => _lanes[p].Segment >= 0 && RideableStreet(_segments[_lanes[p].Segment].Seg))).ToList();
            foreach (int ri in riders)
            {
                var rl = _lanes[ri];
                if (rl.Kind == "way") continue;
                var own = rl.Next.Where(n => _lanes[n].Junction).Select(n => _lanes[n].Pts[^1]).ToList();
                foreach (int ci in carJunction)
                {
                    var c = _lanes[ci];
                    if (Dist(c.Pts[0], rl.Pts[^1]) > 6 || Dot(Dir(c.Pts, false), Dir(rl.Pts, true)) < 0.3) continue;
                    if (own.Any(e => Dist(e, c.Pts[^1]) < 8)) continue;
                    Join(ri, ci);
                    c.Modes |= ModeRider;
                }
            }
            // a car path riders take leads on to the next one (two cores back to back) and onto a rider lane at its exit
            for (bool more = true; more;)
            {
                more = false;
                foreach (int ci in carJunction)
                    if ((_lanes[ci].Modes & ModeRider) != 0)
                        foreach (int n in _lanes[ci].Next)
                            if (_lanes[n].Junction && (_lanes[n].Modes & ModeRider) == 0) { _lanes[n].Modes |= ModeRider; more = true; }
            }
            for (int ci = 0; ci < _lanes.Count; ci++)
            {
                var c = _lanes[ci];
                if (!c.Junction || (c.Modes & ModeCar) == 0 || (c.Modes & ModeRider) == 0) continue;
                if (c.Next.Any(n => _lanes[n].Junction && (_lanes[n].Modes & ModeRider) != 0)) continue;
                int to = NearestRider(riders, c.Pts[^1], Dir(c.Pts, true), atEnd: false, 6);
                if (to >= 0) Join(ci, to);
            }
            // plain continuations: a rider lane on into the next piece's (lined up within 2.5 m), and a way into anything at its node
            foreach (int a in riders)
            {
                var la = _lanes[a];
                if (la.Next.Count > 0) continue;
                foreach (int b in riders)
                {
                    var lb = _lanes[b];
                    if (a == b || lb.Segment == la.Segment || Dist(la.To, lb.From) > Snap) continue;
                    if (Dot(Dir(la.Pts, true), Dir(lb.Pts, false)) < -0.3) continue;   // not back the way it came
                    if (la.Kind != "way" && lb.Kind != "way" && Dist(la.Pts[^1], lb.Pts[0]) > 2.5) continue;
                    Join(a, b);
                }
            }
        }

        /// <summary>A transition's strip a rider rides (its centre, m right of the drawing) at station <paramref name="s"/> (the game's <c>StripLateral</c>, going on).</summary>
        private static double? StripLateral(RoadTransition tr, bool forward, double s, string side)
        {
            var (first, last) = tr.Carriageway;
            int travel = forward ? 1 : -1;
            int lane = -1, path = -1, car = -1;
            double Centre(int k) { var (from, to) = tr.SpanAt(k, s); return (from + to) * 0.5; }
            bool Outer(int k, int than) => than < 0 || (forward ? Centre(k) > Centre(than) : Centre(k) < Centre(than));
            for (int k = 0; k < tr.Strips.Count; k++)
            {
                var x = tr.Strips[k];
                if (tr.WidthAt(k, s) < 0.5f) continue;
                switch (x.Kind)
                {
                    case StripKind.BikeLane when (x.Travel == travel || x.Travel == 0) && x.Moves != SignalMoves.Left:
                        if (Outer(k, lane)) lane = k;
                        break;
                    case StripKind.Path when first >= 0 && (forward ? k > last : k < first):
                        if (Outer(k, path)) path = k;
                        break;
                    // (#2181: a bus lane at the kerb is where a rider without a lane of its own rides, as Swiss bus lanes let them)
                    case StripKind.CarLane or StripKind.BusLane when x.Travel == travel:
                        if (Outer(k, car)) car = k;
                        break;
                }
            }
            if (side == "sideTrack" && path >= 0) return Centre(path);
            if (lane >= 0) return Centre(lane);
            if (path >= 0) return Centre(path);
            if (car >= 0)
            {
                var (from, to) = tr.SpanAt(car, s);
                return forward ? Math.Max((from + to) * 0.5, to - 0.9) : Math.Min((from + to) * 0.5, from + 0.9);
            }
            return null;
        }

        /// <summary>Two lanes running in each other over their whole lengths (a rider in the car lane): each lists the other.</summary>
        private void Share(int a, int b)
        {
            _lanes[a].Shares.Add((b, 0, _lanes[a].Length, 0, _lanes[b].Length));
            _lanes[b].Shares.Add((a, 0, _lanes[b].Length, 0, _lanes[a].Length));
        }

        /// <summary>Riders' stop lines: each attached approach's, on the rider lane of its piece, at its bike lane's line (an advanced stop line ahead of the cars').</summary>
        private void RiderStops()
        {
            for (int ai = 0; ai < _approaches.Count; ai++)
            {
                var (seg, atEnd, back) = _approachAt[ai];
                if (seg < 0 || !_rideLane.TryGetValue((seg, atEnd), out int li)) continue;
                var a = _approaches[ai].Approach;
                var lane = _lanes[li];
                int best = -1;
                double bestD = double.MaxValue;
                foreach (var kind in (ReadOnlySpan<ApproachLaneKind>)[ApproachLaneKind.Bike, ApproachLaneKind.Car])
                {
                    for (int k = 0; k < a.Lanes.Count; k++)
                    {
                        if (a.Lanes[k].Kind != kind) continue;
                        double d = Math.Abs(a.LaneCentre + a.Lanes[k].Offset - lane.EndOffset);
                        if (d < bestD) (best, bestD) = (k, d);
                    }
                    if (best >= 0) break;
                }
                double at = lane.Length - back - (best >= 0 ? a.Lanes[best].StopBehind : 0);
                int on = li;
                while (at < 0 && _lanes[on].Prev.Count == 1 && !_lanes[_lanes[on].Prev[0]].Junction) { on = _lanes[on].Prev[0]; at += _lanes[on].Length; }
                while (at > _lanes[on].Length && _lanes[on].Next.Count == 1 && !_lanes[_lanes[on].Next[0]].Junction) { at -= _lanes[on].Length; on = _lanes[on].Next[0]; }
                if (_lanes[on].Stop is null) _lanes[on].Stop = (Math.Clamp(at, 0, _lanes[on].Length), ai, best);
            }
        }

        // ---- trams ----

        private void BuildTramLanes()
        {
            var tram = new List<int>();
            var lines = new List<(double E, double N)[]>();
            var doubles = new List<bool>();
            for (int si = 0; si < _segments.Count; si++)
            {
                var (tile, seg) = _segments[si];
                if (seg.PointCount < 2 || !IsTramTrack(seg)) continue;
                var line = Line(tile, seg.Points);
                if (Cumulative(line)[^1] < 0.5) continue;
                tram.Add(si);
                lines.Add(line.ToArray());
                doubles.Add((seg.Flags & RoadFlags.DoubleTrack) != 0);
            }
            var ways = TramTracks.Directions(lines, doubles);

            // the tram paths through the cores, and their ends (each core's), where the tracks are cut
            var cuts = new List<((double X, double Y) At, RoadJunction Cap)>();
            for (int pi = 0; pi < _paths.Count; pi++)
            {
                var (tile, p) = _paths[pi];
                if (p.Kind != JunctionPathKind.Tram || p.PointCount < 2) continue;
                var pts = Line(tile, p.Points);
                var lane = new GLane
                {
                    Kind = "tramPath", Modes = ModeTram, Junction = true, Path = pi, Pts = pts, Cum = Cumulative(pts), Move = p.Move,
                    Signal = SignalIndex(tile, p.Signal), From = r.Plan(tile, p.From.X, p.From.Z), To = r.Plan(tile, p.To.X, p.To.Z),
                    HalfWidth = ConflictPoints.TramBody, SpeedKmh = 25,
                };
                if (lane.Length < 0.5) continue;
                lane.Group = lane.Signal >= 0 ? p.Group : -1;
                lane.OpenTo = lane.Length;
                _tramPathLane[pi] = _lanes.Count;
                _lanes.Add(lane);
                cuts.Add((lane.From, p.Junction));
                cuts.Add((lane.To, p.Junction));
            }

            var rails = new List<int>();
            for (int k = 0; k < tram.Count; k++)
            {
                int si = tram[k];
                var seg = _segments[si].Seg;
                var line = lines[k].ToList();
                var lineCum = Cumulative(line);
                var normals = Normals(line);
                bool embedded = seg.Attributes.Has(RoadAttrFlags.Embedded);
                bool doubleTrack = (seg.Flags & RoadFlags.DoubleTrack) != 0;
                bool both = ways[k] == 0 || doubleTrack;
                // a double track: each direction on its right track (as a train), the tram paths' ends on that track's line
                double offset = doubleTrack ? RoadFormat.TrackOffset(seg.Flags) : 0;
                foreach (bool fwd in (ReadOnlySpan<bool>)[true, false])
                {
                    if (!both && (fwd ? ways[k] < 0 : ways[k] > 0)) continue;
                    // the direction's whole track (in its travel order), then cut where the tram paths begin or end on it
                    var whole = LaneFrom(line, lineCum, normals, lineCum.ToList(), _ => (fwd ? 1 : -1) * offset, _ => true, fwd);
                    var track = whole.Pts;
                    var cum = whole.Cum;
                    var arcs = new List<(double Arc, int Cut)> { (0, -1), (cum[^1], -1) };
                    for (int c = 0; c < cuts.Count; c++)
                    {
                        var (arc, d) = ProjectOn(track, cum, cuts[c].At);
                        if (d < 0.75) arcs.Add((arc, c));
                    }
                    arcs.Sort((a, b) => a.Arc != b.Arc ? a.Arc.CompareTo(b.Arc) : a.Cut.CompareTo(b.Cut));
                    for (int i = 0; i + 1 < arcs.Count; i++)
                    {
                        var (a0, c0) = arcs[i];
                        var (a1, c1) = arcs[i + 1];
                        if (a1 - a0 < 0.3) continue;
                        // the track between two ends of one core's paths lies under them
                        if (c0 >= 0 && c1 >= 0 && ReferenceEquals(cuts[c0].Cap, cuts[c1].Cap)) continue;
                        var piece = SubLine(track, cum, a0, a1);
                        var lane = new GLane
                        {
                            Kind = "rail", Modes = ModeTram, Segment = si, Forward = fwd, SpeedKmh = embedded ? 40 : 50, HalfWidth = ConflictPoints.TramBody,
                            Pts = piece, Cum = Cumulative(piece), From = piece[0], To = piece[^1],
                        };
                        lane.OpenTo = lane.Length;
                        rails.Add(_lanes.Count);
                        _lanes.Add(lane);
                    }
                }
            }
            // joins by position: a rail into the next rail or a tram path, a tram path onto the rail at its end
            var trams = rails.Concat(_tramPathLane.Values.OrderBy(x => x)).ToList();
            foreach (int a in trams)
                foreach (int b in trams)
                {
                    if (a == b) continue;
                    var (la, lb) = (_lanes[a], _lanes[b]);
                    if (Dist(la.Pts[^1], lb.Pts[0]) > 1.0) continue;
                    if (la.Segment >= 0 && la.Segment == lb.Segment && la.Forward != lb.Forward) continue;   // not back on its own track
                    var da = (la.Pts[^1].X - la.Pts[^2].X, la.Pts[^1].Y - la.Pts[^2].Y);
                    var db = (lb.Pts[1].X - lb.Pts[0].X, lb.Pts[1].Y - lb.Pts[0].Y);
                    double na = Math.Sqrt(da.Item1 * da.Item1 + da.Item2 * da.Item2), nb = Math.Sqrt(db.Item1 * db.Item1 + db.Item2 * db.Item2);
                    if (na < 1e-9 || nb < 1e-9 || (da.Item1 * db.Item1 + da.Item2 * db.Item2) / (na * nb) < 0.3) continue;
                    Join(a, b);
                }

            // a lit tram path's stop line: its approach's (the record with a tram lane facing the way the path starts), on the rail before it
            foreach (var (pi, li) in _tramPathLane.OrderBy(x => x.Key))
            {
                var path = _lanes[li];
                if (path.Signal < 0) continue;
                double sx = path.Pts[1].X - path.Pts[0].X, sy = path.Pts[1].Y - path.Pts[0].Y, sl = Math.Sqrt(sx * sx + sy * sy);
                if (sl < 1e-9) continue;
                (sx, sy) = (sx / sl, sy / sl);
                for (int ai = 0; ai < _approaches.Count; ai++)
                {
                    var (tile, a) = _approaches[ai];
                    if (SignalIndex(tile, a.Signal) != path.Signal || !a.Lanes.Any(l => l.Kind == ApproachLaneKind.Tram)) continue;
                    double ix = -Math.Cos(a.Heading), iy = -Math.Sin(a.Heading);
                    if (ix * sx + iy * sy < 0.7) continue;
                    var stop = r.Plan(tile, a.X, a.Z);
                    double back = (path.Pts[0].X - stop.X) * ix + (path.Pts[0].Y - stop.Y) * iy;
                    if (back < 0 || back >= 25) continue;
                    foreach (int p in path.Prev)
                    {
                        if (_lanes[p].Modes != ModeTram || _lanes[p].Junction) continue;
                        double at = _lanes[p].Length - back;
                        int on = p;
                        while (at < 0 && _lanes[on].Prev.Count == 1 && !_lanes[_lanes[on].Prev[0]].Junction) { on = _lanes[on].Prev[0]; at += _lanes[on].Length; }
                        if (_lanes[on].Stop is null) _lanes[on].Stop = (Math.Max(0, at), ai, -1);
                    }
                    break;
                }
            }

            // the tram stops: each sign, on the rail beside it whose trams it faces, with the sign on their right (the game's TramStopsOn)
            foreach (var t in r.Tiles)
                foreach (var p in t.PointProps)
                {
                    if (p.Type != PointPropType.TramStop) continue;
                    var at = r.Plan(t, p.X, p.Z);
                    // the trams it serves come toward its face: they run along -front (heading 0 faces north)
                    double runX = Math.Sin(p.Heading), runY = -Math.Cos(p.Heading);
                    int best = -1;
                    double bestArc = 0, near = 4.5;
                    foreach (int li in rails)
                    {
                        var l = _lanes[li];
                        var (arc, d) = ProjectOn(l.Pts, l.Cum, at);
                        if (d >= near) continue;
                        var (tx, ty) = DirAt(l, arc);
                        if (tx * runX + ty * runY < 0.7) continue;
                        if (ty * (at.X - PointOn(l, arc).X) - tx * (at.Y - PointOn(l, arc).Y) <= 0) continue;   // on the trams' right
                        (best, bestArc, near) = (li, arc, d);
                    }
                    if (best >= 0) _lanes[best].Halts.Add(Math.Round(bestArc, 2));
                }
            foreach (int li in rails) _lanes[li].Halts.Sort();

            // a tram in the street: the car lanes it runs in (within a tram's half width and a car's), the same way
            ShareAlong(rails.Where(li => _segments[_lanes[li].Segment].Seg.Attributes.Has(RoadAttrFlags.Embedded)), ConflictPoints.TramBody + CarHalf);
        }

        /// <summary>
        /// The car lanes each of <paramref name="movers"/> runs in, the same way within <paramref name="reach"/> of its line (a street tram's,
        /// a rider's in the car lane): each a stretch both lanes list (their movers are in each other's way).
        /// </summary>
        private void ShareAlong(IEnumerable<int> movers, double reach, bool neighbours = false)
        {
            const double Step = 2;
            var carGrid = new SegGrid(16);
            for (int ci = 0; ci < _lanes.Count; ci++)
                if (_lanes[ci].Modes is ModeCar or ModeBus && !_lanes[ci].Junction)   // (#2181: a rider at the kerb rides in the bus lane)
                    for (int i = 0; i + 1 < _lanes[ci].Pts.Count; i++) carGrid.Add(_lanes[ci].Pts[i], _lanes[ci].Pts[i + 1], ci * 10000 + i);
            foreach (int li in movers)
            {
                var l = _lanes[li];
                // every car lane it runs in the same way, each its own stretch (a tram over an approach widening into its pockets runs
                // in all its lanes: with the nearest only, cars on the next lane drove through it)
                var open = new SortedDictionary<int, (double From, double OFrom, double Last, double LastOther)>();
                void Flush(int ci)
                {
                    var (from, oFrom, last, lastOther) = open[ci];
                    if (last - from > 1)
                    {
                        // out to the samples either side that missed: the lanes part somewhere between (a bike lane leaving the car
                        // lane between two samples had the two overlapping past the stretch's end)
                        double ol = _lanes[ci].Length;
                        if (from > 0) from = Math.Max(0, from - Step);
                        if (oFrom > 0) oFrom = Math.Max(0, oFrom - Step);
                        last = Math.Min(l.Length, last + Step);
                        lastOther = Math.Min(ol, lastOther + Step);
                        _lanes[li].Shares.Add((ci, from, last, oFrom, lastOther));
                        _lanes[ci].Shares.Add((li, oFrom, lastOther, from, last));
                    }
                    open.Remove(ci);
                }
                for (double s = 0; s <= l.Length + 1e-9; s += Step)
                {
                    var q = PointOn(l, s);
                    var (tx, ty) = DirAt(l, s);
                    var hits = new SortedDictionary<int, (double Arc, double D)>();
                    carGrid.Visit(q, q, reach + BusHalf - CarHalf, (a, b, owner) =>
                    {
                        int ci = owner / 10000, i = owner % 10000;
                        // (car lanes with each other: only the lanes beside it, each pair once)
                        if (neighbours && (ci <= li || l.Left != ci && l.Right != ci)) return;
                        // not past either end of the car lane (a rail running on into the junction met the car lane's last point
                        // from 4 m beyond it, and the stretch mapped the tram 4 m short of the car standing beside it)
                        var ab = Sub(b, a);
                        double tt = ((q.X - a.X) * ab.X + (q.Y - a.Y) * ab.Y) / Math.Max(1e-12, ab.X * ab.X + ab.Y * ab.Y);
                        if ((i == 0 && tt < 0) || (i + 2 == _lanes[ci].Pts.Count && tt > 1)) return;
                        var p = ClosestOnSegment(q, a, b);
                        double d = Dist(p, q);
                        var (cx, cy) = Unit(ab);
                        // (a bus lane's movers are a bus's width: #2181)
                        if (d > reach + (_lanes[ci].Modes == ModeBus ? BusHalf - CarHalf : 0) || tx * cx + ty * cy < 0.7) return;
                        if (!hits.TryGetValue(ci, out var h) || d < h.D) hits[ci] = (_lanes[ci].Cum[i] + Dist(a, p), d);
                    });
                    foreach (int ci in open.Keys.ToList()) if (!hits.ContainsKey(ci)) Flush(ci);
                    foreach (var (ci, h) in hits)
                    {
                        if (!open.TryGetValue(ci, out var o)) open[ci] = (s, h.Arc, s, h.Arc);
                        else open[ci] = (o.From, o.OFrom, s, h.Arc);
                    }
                }
                foreach (int ci in open.Keys.ToList()) Flush(ci);
            }
        }

        // ---- walkers ----

        private sealed class WalkProto
        {
            public List<(double X, double Y)> P = new();
            public string Kind = "walkway";   // walkway (sidewalk or path), crossing, island, tie
            public int Seg = -1;
            public string Crossing = "";      // lit, zebra, tramYield
            public int Signal = -1, Group = -1;
            public bool Dead;
            public readonly List<double> Splits = new();
        }

        private const double CrossingReach = 6, CornerReach = 30, PathReach = 10, IslandReach = 4.5, StubLength = 40;

        private void BuildWalkerLanes()
        {
            var protos = new List<WalkProto>();
            var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
            foreach (var t in r.Tiles) foreach (var tr in t.Transitions) transitionOf[tr.Segment] = tr;
            // ---- sidewalks (a side's middle, past its path and grass) and paths
            for (int si = 0; si < _segments.Count; si++)
            {
                var (tile, seg) = _segments[si];
                if (seg.PointCount < 2) continue;
                bool car = IsCarClass(seg.Class), path = seg.Class is RoadClass.Path or RoadClass.Track;
                if (!car && !path) continue;
                var at = seg.Attributes;
                if (car && at.Left.SidewalkDm == 0 && at.Right.SidewalkDm == 0 && !at.Left.HasTrack && !at.Right.HasTrack) continue;
                var line = Line(tile, seg.Points);
                var cum = Cumulative(line);
                if (cum[^1] < 1) continue;
                if (path) { protos.Add(new WalkProto { P = line, Seg = si }); continue; }
                var normals = Normals(line);
                // a transition's piece (an approach widened for its pockets): each side's sidewalk strip (else its path) where it lies,
                // not the plain section's (on the widened carriageway walkers stood among the cars)
                if (transitionOf.TryGetValue(seg, out var tr))
                {
                    double total = cum[^1], stations = tr.Stations[^1];
                    foreach (double sign in (ReadOnlySpan<double>)[1, -1])
                    {
                        int strip = -1;
                        foreach (var kind in (ReadOnlySpan<StripKind>)[StripKind.Sidewalk, StripKind.Path])
                        {
                            for (int k = 0; k < tr.Strips.Count; k++)
                            {
                                if (tr.Strips[k].Kind != kind || tr.Strips[k].Widths.Max() < 0.5f) continue;
                                double mid = (tr.SpanAt(k, stations / 2).From + tr.SpanAt(k, stations / 2).To) / 2;
                                if (mid * sign <= 0) continue;
                                // the outermost of its side
                                if (strip < 0 || mid * sign > (tr.SpanAt(strip, stations / 2).From + tr.SpanAt(strip, stations / 2).To) / 2 * sign) strip = k;
                            }
                            if (strip >= 0) break;
                        }
                        if (strip < 0) continue;
                        var pts = new List<(double X, double Y)>(line.Count);
                        for (int i = 0; i < line.Count; i++)
                        {
                            var (from, to) = tr.SpanAt(strip, total > 0 ? stations * cum[i] / total : 0);
                            double off = (from + to) / 2;
                            pts.Add((line[i].X + normals[i].X * off, line[i].Y + normals[i].Y * off));
                        }
                        protos.Add(new WalkProto { P = pts, Seg = si });
                    }
                    continue;
                }
                foreach (var (side, sign) in new (RoadSide, double)[] { (at.Right, 1), (at.Left, -1) })
                {
                    double before, width;
                    if (side.SidewalkDm > 0) (before, width) = (side.KerbCm == 0 ? 0 : side.HasTrack ? (side.VergeDm + side.BikeDm + side.BufferDm) / 10.0 : side.VergeDm / 10.0, side.SidewalkDm / 10.0);   // #2242: past a boulevard
                    else if (side.HasTrack) (before, width) = (side.VergeDm / 10.0, side.BikeDm / 10.0);
                    else continue;
                    var pts = new List<(double X, double Y)>(line.Count);
                    for (int i = 0; i < line.Count; i++)
                    {
                        double off = seg.Width * 0.5 + side.ShiftAt(cum[i] / cum[^1]) + before + width * 0.5;
                        pts.Add((line[i].X + normals[i].X * sign * off, line[i].Y + normals[i].Y * sign * off));
                    }
                    protos.Add(new WalkProto { P = pts, Seg = si });
                }
            }
            int walkways = protos.Count;

            // ---- the lights' crossings: their walker lines (an unlit middle stage over a tram reservation has no group)
            var litLines = new List<((double X, double Y) A, (double X, double Y) B)>();
            for (int k = 0; k < r.Signals.Count; k++)
            {
                var (tile, s) = r.Signals[k];
                foreach (var cl in s.ConflictLines)
                {
                    if (cl.Mover != ConflictMover.Walker || cl.Points.Length < 6) continue;
                    var pts = Line(tile, cl.Points);
                    bool tramYield = cl.Group == RoadConflictLine.NoGroup;
                    protos.Add(new WalkProto { P = pts, Kind = "crossing", Crossing = tramYield ? "tramYield" : "lit", Signal = k, Group = tramYield ? -1 : cl.Group });
                    litLines.Add((pts[0], pts[^1]));
                }
            }
            // ---- zebras without lights, off the paint: yellow bars about 3 m along the road and half a metre across, side by side
            foreach (var t in r.Tiles)
                foreach (var paint in t.Paint)
                {
                    if (paint.Type != PaintType.YellowSolid || paint.Shape != PaintShape.Triangles || paint.Vertices.Length < 36 || paint.Vertices.Length % 12 != 0) continue;
                    if (Zebra(paint, t) is not var (a, b)) continue;
                    var mid = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                    if (litLines.Any(l => DistToSegment(mid, l.A, l.B) < 3)) continue;
                    protos.Add(new WalkProto { P = [a, b], Kind = "crossing", Crossing = "zebra" });
                }

            // ---- what a tie may not cross: the carriageways (the car lanes' pieces' centrelines and the cars' junction lanes)
            var roadGrid = new SegGrid(16);
            for (int si = 0; si < _segments.Count; si++)
            {
                var (tile, seg) = _segments[si];
                if (seg.PointCount < 2 || !IsCarRoad(seg)) continue;
                var line = Line(tile, seg.Points);
                for (int i = 0; i + 1 < line.Count; i++) roadGrid.Add(line[i], line[i + 1], si);
            }
            foreach (var l in _lanes)
                if (l.Junction && (l.Modes & ModeCar) != 0)
                    for (int i = 0; i + 1 < l.Pts.Count; i++) roadGrid.Add(l.Pts[i], l.Pts[i + 1], -2);
            bool CrossesRoad((double X, double Y) a, (double X, double Y) b, int except = int.MinValue)
            {
                bool hit = false;
                roadGrid.Visit(a, b, 0, (p, q, owner) => { if (!hit && owner != except && SegmentsCross(a, b, p, q, 0.2)) hit = true; });
                return hit;
            }
            var walkGrid = new SegGrid(16);
            void AddWalk(int k) { for (int i = 0; i + 1 < protos[k].P.Count; i++) walkGrid.Add(protos[k].P[i], protos[k].P[i + 1], k * 100000 + i); }
            for (int k = 0; k < walkways; k++) AddWalk(k);
            (int Proto, double Arc, (double X, double Y) At, double Dist)? NearestWalkway((double X, double Y) p, double within, Func<int, bool> ok, Func<(double X, double Y), bool>? clear = null)
            {
                (int, double, (double X, double Y), double)? best = null;
                double bestD = within;
                walkGrid.Visit(p, p, within, (a, b, owner) =>
                {
                    int k = owner / 100000, i = owner % 100000;
                    if (!ok(k)) return;
                    var q = ClosestOnSegment(p, a, b);
                    double d = Dist(p, q);
                    if (d >= bestD || clear is not null && !clear(q)) return;
                    bestD = d;
                    best = (k, ArcAt(protos[k].P, i) + Dist(a, q), q, d);
                });
                return best;
            }
            var links = new List<WalkProto>();
            void Tie(int proto, double arc, (double X, double Y) at, (double X, double Y) to)
            {
                protos[proto].Splits.Add(arc);
                if (Dist(at, to) > 0.05) links.Add(new WalkProto { P = [at, to], Kind = "tie" });
            }

            // ---- two-stage crossings: halves of one junction's crossing meeting across their island, in a line
            int crossings0 = walkways;
            var islandOf = new Dictionary<(int, bool), (int, bool)>();
            var ends = new List<(int Proto, bool AtEnd)>();
            for (int k = crossings0; k < protos.Count; k++) { ends.Add((k, false)); ends.Add((k, true)); }
            for (int i = 0; i < ends.Count; i++)
                for (int j = i + 1; j < ends.Count; j++)
                {
                    var (pa, ea) = ends[i];
                    var (pb, eb) = ends[j];
                    var (ca, cb) = (protos[pa], protos[pb]);
                    if (pa == pb || ca.Signal < 0 || ca.Signal != cb.Signal || ca.Group == cb.Group && ca.Crossing == cb.Crossing) continue;
                    var a = ea ? ca.P[^1] : ca.P[0];
                    var b = eb ? cb.P[^1] : cb.P[0];
                    if (Dist(a, b) > IslandReach || islandOf.ContainsKey((pa, ea)) || islandOf.ContainsKey((pb, eb))) continue;
                    var da = Unit(ea ? Sub(ca.P[^1], ca.P[^2]) : Sub(ca.P[0], ca.P[1]));
                    var db = Unit(eb ? Sub(cb.P[^2], cb.P[^1]) : Sub(cb.P[1], cb.P[0]));
                    if (da.X * db.X + da.Y * db.Y < 0.8) continue;
                    islandOf[(pa, ea)] = (pb, eb);
                    islandOf[(pb, eb)] = (pa, ea);
                }

            // ---- a lit crossing with no walkway at a kerb (a junction out of town): a walkway on the verge out along the arm
            var centreOf = new Dictionary<int, (double X, double Y)>();
            foreach (var g in Enumerable.Range(crossings0, protos.Count - crossings0).Where(k => protos[k].Signal >= 0).GroupBy(k => protos[k].Signal))
            {
                double x = 0, y = 0;
                int n = 0;
                foreach (int k in g) { var c = protos[k]; x += (c.P[0].X + c.P[^1].X) / 2; y += (c.P[0].Y + c.P[^1].Y) / 2; n++; }
                centreOf[g.Key] = (x / n, y / n);
            }
            int stubs0 = protos.Count;
            for (int k = crossings0; k < stubs0; k++)
            {
                var c = protos[k];
                if (c.Signal < 0 || !centreOf.TryGetValue(c.Signal, out var centre)) continue;
                var across = Unit(Sub(c.P[^1], c.P[0]));
                var away = (-across.Y, across.X);
                var mid = ((c.P[0].X + c.P[^1].X) / 2, (c.P[0].Y + c.P[^1].Y) / 2);
                if ((mid.Item1 - centre.X) * away.Item1 + (mid.Item2 - centre.Y) * away.Item2 < 0) away = (-away.Item1, -away.Item2);
                foreach (bool atEnd in (ReadOnlySpan<bool>)[false, true])
                {
                    if (islandOf.ContainsKey((k, atEnd))) continue;
                    var end = atEnd ? c.P[^1] : c.P[0];
                    if (NearestWalkway(end, CrossingReach, _ => true) is not null) continue;
                    var start = (end.X + (atEnd ? across.X : -across.X), end.Y + (atEnd ? across.Y : -across.Y));
                    double length = StubLength;
                    while (length > 5 && CrossesRoad(start, (start.Item1 + away.Item1 * length, start.Item2 + away.Item2 * length))) length -= 5;
                    if (length <= 5) continue;
                    protos.Add(new WalkProto { P = [start, (start.Item1 + away.Item1 * length, start.Item2 + away.Item2 * length)] });
                    AddWalk(protos.Count - 1);
                }
            }
            bool IsWalkway(int k) => k < crossings0 || k >= stubs0;

            // ---- each crossing end cut back to where the line passes nearest a walkway (not over a road), and tied there
            var crossingTies = new List<(int Crossing, bool AtEnd, int Proto, double Arc, (double X, double Y) At)>();
            for (int k = crossings0; k < stubs0; k++)
            {
                var c = protos[k];
                var found = new List<(bool AtEnd, double Cut, int Proto, double Arc, (double X, double Y) At)>();
                double length = Cumulative(c.P)[^1];
                foreach (bool atEnd in (ReadOnlySpan<bool>)[false, true])
                {
                    if (islandOf.ContainsKey((k, atEnd))) continue;
                    (double Cut, int Proto, double Arc, (double X, double Y) At, double Dist)? best = null;
                    for (double back = 0; back <= Math.Min(CrossingReach, length * 0.4); back += 0.5)
                    {
                        var at = PointAlong(c.P, atEnd ? length - back : back);
                        if (NearestWalkway(at, CrossingReach, IsWalkway, q => !CrossesRoad(at, q)) is not { } hit) continue;
                        if (best is null || hit.Dist < best.Value.Dist - 0.25) best = (back, hit.Proto, hit.Arc, hit.At, hit.Dist);
                    }
                    if (best is { } h) found.Add((atEnd, h.Cut, h.Proto, h.Arc, h.At));
                }
                int wanted = 2 - (islandOf.ContainsKey((k, false)) ? 1 : 0) - (islandOf.ContainsKey((k, true)) ? 1 : 0);
                if (found.Count < wanted) { c.Dead = true; continue; }
                foreach (var f in found) if (f.AtEnd && f.Cut > 0.01) c.P = SubLine(c.P, Cumulative(c.P), 0, length - f.Cut);
                foreach (var f in found) if (!f.AtEnd && f.Cut > 0.01) c.P = SubLine(c.P, Cumulative(c.P), f.Cut, Cumulative(c.P)[^1]);
                foreach (var f in found) crossingTies.Add((k, f.AtEnd, f.Proto, f.Arc, f.At));
            }
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (var ((p, _), (q, _)) in islandOf)
                    if (protos[p].Dead && !protos[q].Dead) { protos[q].Dead = true; changed = true; }
            }
            foreach (var (c, atEnd, proto, arc, at) in crossingTies.OrderBy(x => x.Crossing).ThenBy(x => x.AtEnd))
                if (!protos[c].Dead) Tie(proto, arc, at, atEnd ? protos[c].P[^1] : protos[c].P[0]);
            var islands = new List<WalkProto>();
            var islandDone = new HashSet<(int, bool)>();
            foreach (var ((p, ep), (q, eq)) in islandOf.OrderBy(x => x.Key.Item1).ThenBy(x => x.Key.Item2))
                if (!protos[p].Dead && !islandDone.Contains((q, eq)) && islandDone.Add((p, ep)))
                    islands.Add(new WalkProto { P = [ep ? protos[p].P[^1] : protos[p].P[0], eq ? protos[q].P[^1] : protos[q].P[0]], Kind = "island", Crossing = "island" });

            // ---- stray ends (a sidewalk stopping at a corner or a seam, a path ending beside a street): tied to the nearest walkway it
            // reaches without crossing a carriageway, not its own street's other side
            var walkList = Enumerable.Range(0, protos.Count).Where(IsWalkway).ToList();
            var endCells = new Dictionary<(long, long), int>();
            (long, long) CellOf((double X, double Y) p) => ((long)Math.Round(p.X * 2), (long)Math.Round(p.Y * 2));
            foreach (int w in walkList)
                foreach (var p in new[] { protos[w].P[0], protos[w].P[^1] })
                    endCells[CellOf(p)] = endCells.GetValueOrDefault(CellOf(p)) + 1;
            int Meeting((double X, double Y) p)
            {
                var (x, y) = CellOf(p);
                int n = 0;
                for (long dx = -1; dx <= 1; dx++) for (long dy = -1; dy <= 1; dy++) n += endCells.GetValueOrDefault((x + dx, y + dy));
                return n;
            }
            var tied = new HashSet<((long, long), (long, long))>();
            foreach (int w in walkList)
                foreach (bool atEnd in (ReadOnlySpan<bool>)[false, true])
                {
                    var end = atEnd ? protos[w].P[^1] : protos[w].P[0];
                    if (Meeting(end) > 1) continue;
                    bool sidewalk = protos[w].Seg >= 0 && IsCarClass(_segments[protos[w].Seg].Seg.Class);
                    var hit = NearestWalkway(end, sidewalk ? CornerReach : PathReach,
                        k => IsWalkway(k) && k != w && (protos[w].Seg < 0 || protos[k].Seg != protos[w].Seg),
                        q => !CrossesRoad(end, q));
                    if (hit is not { } h) continue;
                    var key = CellOf(h.At).CompareTo(CellOf(end)) < 0 ? (CellOf(h.At), CellOf(end)) : (CellOf(end), CellOf(h.At));
                    if (tied.Add(key)) Tie(h.Proto, h.Arc, h.At, end);
                }

            // ---- cut at the ties, each piece both ways (a walker goes either way)
            void Emit(List<(double X, double Y)> pts, WalkProto from)
            {
                if (pts.Count < 2 || Cumulative(pts)[^1] < 0.05) return;
                int first = _lanes.Count;
                foreach (bool fwd in (ReadOnlySpan<bool>)[true, false])
                {
                    var p = fwd ? pts : Enumerable.Reverse(pts).ToList();
                    var lane = new GLane
                    {
                        Kind = from.Kind, Modes = ModeWalker, Junction = from.Kind == "crossing", Crossing = from.Crossing, Pts = p, Cum = Cumulative(p),
                        Signal = from.Signal, Group = from.Group, Segment = from.Seg, Forward = fwd, SpeedKmh = 5, HalfWidth = 0.45f,
                        From = p[0], To = p[^1],
                    };
                    lane.OpenTo = lane.Length;
                    _lanes.Add(lane);
                }
                _lanes[first].Reverse = first + 1;
                _lanes[first + 1].Reverse = first;
            }
            int walk0 = _lanes.Count;
            foreach (var w in protos)
            {
                if (w.Dead) continue;
                if (w.Splits.Count == 0) { Emit(w.P, w); continue; }
                var cum = Cumulative(w.P);
                var cutsAt = w.Splits.Where(s => s > 0.3 && s < cum[^1] - 0.3).Distinct().OrderBy(s => s).ToList();
                double a = 0;
                foreach (double s in cutsAt)
                {
                    if (s - a < 0.3) continue;
                    Emit(SubLine(w.P, cum, a, s), w);
                    a = s;
                }
                Emit(SubLine(w.P, cum, a, cum[^1]), w);
            }
            foreach (var l in links) Emit(l.P, l);
            foreach (var l in islands) Emit(l.P, l);

            // ---- joins: every walker lane on into those starting where it ends (not back along itself)
            var starts = new Dictionary<(long, long), List<int>>();
            for (int i = walk0; i < _lanes.Count; i++)
            {
                var c = CellOf(_lanes[i].Pts[0]);
                if (!starts.TryGetValue(c, out var list)) starts[c] = list = new();
                list.Add(i);
            }
            for (int i = walk0; i < _lanes.Count; i++)
            {
                var (x, y) = CellOf(_lanes[i].Pts[^1]);
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (starts.TryGetValue((x + dx, y + dy), out var list))
                            foreach (int j in list)
                                if (j != i && j != _lanes[i].Reverse && Dist(_lanes[i].Pts[^1], _lanes[j].Pts[0]) < 0.6) Join(i, j);
            }
        }

        private static bool IsCarClass(RoadClass c) =>
            c is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane;

        /// <summary>A zebra's line across the road (plan): through its bars' middles, half a bar and a step past the outer ones (the game's <c>Zebra</c>).</summary>
        private ((double X, double Y) A, (double X, double Y) B)? Zebra(RoadPaint paint, RoadTile tile)
        {
            var v = paint.Vertices;
            int bars = v.Length / 12;
            (double X, double Y) At(int k) => r.Plan(tile, v[k * 3], v[k * 3 + 2]);
            var centres = new (double X, double Y)[bars];
            (double X, double Y) across = (0, 0);
            for (int b = 0; b < bars; b++)
            {
                var (p0, p1, p2, p3) = (At(b * 4), At(b * 4 + 1), At(b * 4 + 2), At(b * 4 + 3));
                double along = Dist(p0, p1), wide = Dist(p1, p2);
                if (along < 2 || along > 4 || wide < 0.3 || wide > 0.7) return null;
                centres[b] = ((p0.X + p1.X + p2.X + p3.X) / 4, (p0.Y + p1.Y + p2.Y + p3.Y) / 4);
                if (b == 0) across = Unit(Sub(p2, p1));
            }
            double lo = double.MaxValue, hi = double.MinValue;
            int ilo = 0, ihi = 0;
            for (int b = 0; b < bars; b++)
            {
                double d = (centres[b].X - centres[0].X) * across.X + (centres[b].Y - centres[0].Y) * across.Y;
                if (d < lo) (lo, ilo) = (d, b);
                if (d > hi) (hi, ihi) = (d, b);
            }
            if (hi - lo < 2) return null;
            return ((centres[ilo].X - across.X * 0.6, centres[ilo].Y - across.Y * 0.6), (centres[ihi].X + across.X * 0.6, centres[ihi].Y + across.Y * 0.6));
        }

        // ---- plan geometry ----

        private static (double X, double Y) Sub((double X, double Y) a, (double X, double Y) b) => (a.X - b.X, a.Y - b.Y);

        private static (double X, double Y) Unit((double X, double Y) a)
        {
            double l = Math.Sqrt(a.X * a.X + a.Y * a.Y);
            return l < 1e-12 ? (0, 0) : (a.X / l, a.Y / l);
        }

        private static (double X, double Y) ClosestOnSegment((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
            return (a.X + dx * t, a.Y + dy * t);
        }

        private static double DistToSegment((double X, double Y) p, (double X, double Y) a, (double X, double Y) b) => Dist(p, ClosestOnSegment(p, a, b));

        /// <summary>Whether segments a-b and p-q cross, each shortened by <paramref name="margin"/> at its ends.</summary>
        private static bool SegmentsCross((double X, double Y) a, (double X, double Y) b, (double X, double Y) p, (double X, double Y) q, double margin)
        {
            static double Cross((double X, double Y) u, (double X, double Y) v) => u.X * v.Y - u.Y * v.X;
            var r1 = Sub(b, a);
            var s1 = Sub(q, p);
            double den = Cross(r1, s1);
            if (Math.Abs(den) < 1e-12) return false;
            double t = Cross(Sub(p, a), s1) / den, u = Cross(Sub(p, a), r1) / den;
            double la = Math.Sqrt(r1.X * r1.X + r1.Y * r1.Y), lp = Math.Sqrt(s1.X * s1.X + s1.Y * s1.Y);
            double ma = la > 1e-9 ? margin / la : 0, mp = lp > 1e-9 ? margin / lp : 0;
            return t > ma && t < 1 - ma && u > -mp && u < 1 + mp;
        }

        private static double ArcAt(List<(double X, double Y)> p, int i)
        {
            double s = 0;
            for (int k = 1; k <= i; k++) s += Dist(p[k - 1], p[k]);
            return s;
        }

        private static (double X, double Y) PointAlong(List<(double X, double Y)> p, double s)
        {
            for (int i = 1; i < p.Count; i++)
            {
                double l = Dist(p[i - 1], p[i]);
                if (s <= l || i == p.Count - 1)
                {
                    double t = l > 1e-9 ? Math.Clamp(s / l, 0, 1) : 0;
                    return (p[i - 1].X + (p[i].X - p[i - 1].X) * t, p[i - 1].Y + (p[i].Y - p[i - 1].Y) * t);
                }
                s -= l;
            }
            return p[^1];
        }

        /// <summary>The part of a polyline from arc <paramref name="a"/> to <paramref name="b"/> (m).</summary>
        private static List<(double X, double Y)> SubLine(List<(double X, double Y)> p, double[] cum, double a, double b)
        {
            var list = new List<(double X, double Y)> { PointAlong(p, a) };
            for (int i = 1; i + 1 < p.Count; i++) if (cum[i] > a + 1e-6 && cum[i] < b - 1e-6) list.Add(p[i]);
            list.Add(PointAlong(p, b));
            return list;
        }

        /// <summary>The arc of a polyline nearest a point, and the distance to it.</summary>
        private static (double Arc, double Dist) ProjectOn(List<(double X, double Y)> p, double[] cum, (double X, double Y) at)
        {
            double best = double.MaxValue, arc = 0;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                var q = ClosestOnSegment(at, p[i], p[i + 1]);
                double d = Dist(q, at);
                if (d < best) (best, arc) = (d, cum[i] + Dist(p[i], q));
            }
            return (arc, best);
        }

        private static (double X, double Y) PointOn(GLane l, double s) => PointAlong(l.Pts, s);

        private static (double X, double Y) DirAt(GLane l, double s)
        {
            int i = Array.BinarySearch(l.Cum, s);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, l.Pts.Count - 2);
            return Unit(Sub(l.Pts[i + 1], l.Pts[i]));
        }

        /// <summary>Segments binned on a grid (the game's <c>SegmentGrid</c>), each with an owner id.</summary>
        private sealed class SegGrid(double cell)
        {
            private readonly Dictionary<(long, long), List<((double X, double Y) A, (double X, double Y) B, int Owner)>> _cells = new();

            public void Add((double X, double Y) a, (double X, double Y) b, int owner)
            {
                foreach (var key in Keys(a, b, 0))
                {
                    if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new();
                    list.Add((a, b, owner));
                }
            }

            /// <summary>Every segment in the cells within <paramref name="pad"/> of a-b's box (in the order added; one may come twice).</summary>
            public void Visit((double X, double Y) a, (double X, double Y) b, double pad, Action<(double X, double Y), (double X, double Y), int> visit)
            {
                var seen = new HashSet<((double, double), (double, double), int)>();
                foreach (var key in Keys(a, b, pad))
                    if (_cells.TryGetValue(key, out var list))
                        foreach (var (p, q, owner) in list)
                            if (seen.Add(((p.X, p.Y), (q.X, q.Y), owner))) visit(p, q, owner);
            }

            private IEnumerable<(long, long)> Keys((double X, double Y) a, (double X, double Y) b, double pad)
            {
                long x0 = (long)Math.Floor((Math.Min(a.X, b.X) - pad) / cell), x1 = (long)Math.Floor((Math.Max(a.X, b.X) + pad) / cell);
                long y0 = (long)Math.Floor((Math.Min(a.Y, b.Y) - pad) / cell), y1 = (long)Math.Floor((Math.Max(a.Y, b.Y) + pad) / cell);
                for (long x = x0; x <= x1; x++) for (long y = y0; y <= y1; y++) yield return (x, y);
            }
        }
    }
}
