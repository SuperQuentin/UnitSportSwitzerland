using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Timetabled trains (#76 T2): the trips of each train line's repeated hour on the shared simulation clock, as the buses' and the
/// timetabled trams' (<see cref="StepLines"/>, a third <see cref="LineSet"/>). A line is mapped onto the rail graph from platform
/// to platform (<see cref="MapTrainLines"/>: each stop's platform track by its station and track number, the cheapest legal way
/// between, a track run the other way or far from the line's route dear), its head standing at each platform's stop board
/// (<see cref="TrainTimetable.BoardAt"/>). A timetabled train is a train <see cref="Vehicle"/> (signals, blocks, curves, as the random
/// ones) on its planned legs (<see cref="NextRail"/>), its speed the lower of its track's line speed and its timetable's
/// (<see cref="TransitLimit"/>: dwell, pace, brake to the board). Random passenger trains keep off the lines' tracks (freight only
/// there). Docs: <c>docs/notes/world/traffic-trains-timetabled.md</c>.
/// </summary>
public partial class Traffic
{
    /// <summary>The lines the timetabled trains run (set by the loader: the <c>Train</c> lines of <c>transit_lines.json</c>); none: no timetabled train.</summary>
    public static IReadOnlyList<BusLine> TrainLines { get; set; } = [];

    private readonly LineSet _trainSet = new() { Tram = false, Train = true };

    /// <summary>The rail edges some line's trains run on: a random train put there is a goods train.</summary>
    private readonly HashSet<LaneEdge> _trainLineEdges = new();

    /// <summary>The train whose next legs are asked for now (<see cref="NextRail"/>: a timetabled one's are its line's).</summary>
    private Vehicle? _railFor;

    /// <summary>A timetabled train spawns this far from every focus (m), out of sight, and is dropped past <see cref="TimedTrainDespawn"/>.</summary>
    private const float TimedTrainSpawnMin = 1500f, TimedTrainSpawnMax = 3000f, TimedTrainDespawn = 3500f;

    /// <summary>Not within this of another train (m) where it spawns.</summary>
    private const float TimedTrainClear = 400f;

    public int TimedTrainCount => _trainSet.Vehicles.Count;
    public int TimedTrainsSpawned => _trainSet.Spawned;
    public int TimedTrainsDropped => _trainSet.Dropped;
    public int TimedTrainsStuck => _trainSet.Stuck;
    public int TimedTrainSnaps => _trainSet.Snaps;

    /// <summary>The mapped pieces of the train lines, for the probe: line, piece, stops mapped of all, legs, metres, why it stopped.</summary>
    public IEnumerable<(string Line, int Piece, int Stops, int Of, int Legs, float Metres, string? Stopped)> TrainPieces =>
        _trainSet.Maps.Select(m => (m.Line.Name, m.Piece, m.StopLane.Count(s => !float.IsNaN(s)), m.StopLane.Length, m.Legs.Count, m.LaneEnd, m.Stopped));

    private void NoteTrainLineEdges(List<BusMap> maps)
    {
        _trainLineEdges.Clear();
        foreach (var m in maps)
            foreach (var (e, _) in m.Legs) _trainLineEdges.Add(e);
    }

    /// <summary>A train's next leg: a timetabled one's its line's planned leg first, else by the running lines (#2063 phase 6).</summary>
    private (LaneEdge, bool)? NextRail((LaneEdge Edge, bool Forward) leg) =>
        _railFor is { Bus: { } ride } && TrainPlannedAfter(ride, leg) is { } planned ? planned : NextTrainTrack(_rails!, leg);

    /// <summary>The stop board of a mapped train line nearest <paramref name="near"/> (the F9 view's shot, #76 T2), or null.</summary>
    public Vector3? TrainBoardNear(Vector3 near)
    {
        Vector3? best = null;
        foreach (var map in _trainSet.Maps)
            foreach (float lane in map.StopLane)
            {
                if (float.IsNaN(lane) || map.LegAt(lane) is not var (leg, arc)) continue;
                var (e, fwd) = map.Legs[leg];
                var at = e.Sample(fwd ? arc : e.Length - arc).Pos;
                if (best is null || MathX.Flat(at - near).LengthSquared() < MathX.Flat(best.Value - near).LengthSquared()) best = at;
            }
        return best;
    }

    /// <summary>The planned leg after <paramref name="leg"/> on a timetabled train's map, searched from its own leg on.</summary>
    private static (LaneEdge, bool)? TrainPlannedAfter(BusRide ride, (LaneEdge Edge, bool Forward) leg)
    {
        var legs = ride.Map.Legs;
        for (int k = Math.Max(0, ride.Leg - 4); k + 1 < legs.Count; k++)
            if (legs[k] == leg) return legs[k + 1];
        return null;
    }

    // ---- mapping a line onto the rail graph --------------------------------------------------

    /// <summary>A track within this of the line's route (m) is on its way; one beyond costs <see cref="TrainOffCorridor"/> times its length.</summary>
    private const float TrainCorridor = 25f, TrainOffCorridor = 3f;

    /// <summary>
    /// A track run the other way (<see cref="LaneEdge.Running"/>) costs this many times its length and <see cref="TrainWrongWayOnce"/>
    /// m more: taken only where the way needs it.
    /// </summary>
    private const float TrainWrongWay = 10f, TrainWrongWayOnce = 1000f;

    /// <summary>A stop's platform edge within this of its timetable point (m) where no edge has its track number.</summary>
    private const float StopPlatformReach = 40f;

    /// <summary>A platform edge's track within this of the edge's line (m): an edge stands about 1.7 m off its track's centre.</summary>
    private const float PlatformTrackReach = 4.5f;

    private const float RailCell = 20f;

    /// <summary>
    /// Every train line onto <paramref name="rails"/> (on the thread pool: reads the graph, writes nothing of the traffic's), in
    /// pieces: a piece runs from a stop whose platform track the graph holds to the last stop after it reached the same way; a stop
    /// without one (its station or track not loaded) or with no way to it ends the piece. The table between lane and line metres
    /// is each stop's board against its timetable distance.
    /// </summary>
    private static List<BusMap> MapTrainLines(LaneGraph rails, List<(BusLine Line, int Index, List<Vector3> Pts, List<float> At)> routes, List<Vector3[]> stopPoints)
    {
        var result = new List<BusMap>();
        // the standard-gauge tracks by cell, sampled every 5 m
        var grid = new Dictionary<long, List<LaneEdge>>();
        foreach (var e in rails.Edges)
        {
            if (e.Class != RoadClass.Railway || (e.Flags & (RoadFlags.NarrowGauge | RoadFlags.RackRailway)) != 0) continue;
            var seen = new HashSet<long>();
            for (float s = 0f; ; s += 5f)
            {
                var (p, _) = e.Sample(Math.Min(s, e.Length));
                long c = RailCellOf(p.X, p.Z);
                if (seen.Add(c)) (grid.TryGetValue(c, out var l) ? l : grid[c] = new()).Add(e);
                if (s >= e.Length) break;
            }
        }
        var stations = new Dictionary<int, ulong>();
        foreach (var s in rails.Stations) stations.TryAdd(s.Number, s.Id);
        var platforms = rails.Platforms.GroupBy(p => p.StationId).ToDictionary(g => g.Key, g => g.ToList());
        for (int r = 0; r < routes.Count; r++)
        {
            var (line, index, pts, at) = routes[r];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var places = Player.RollingStock.Layout(Player.RollingStock.Consists[TrainTimetable.ConsistOf(line.Number)]);
            float length = places[^1].Front + places[^1].Length;
            var corridor = RouteCells(pts);
            var near = new Dictionary<(LaneEdge, bool), bool>();
            bool Along(LaneEdge e)
            {
                if (!near.TryGetValue((e, true), out bool inside)) near[(e, true)] = inside = InCorridor(e, corridor);
                return inside;
            }
            float Cost(LaneEdge e, bool forward, float metres)
            {
                float m = metres;
                // a track run the other way: dear by the metre and as an event (a short crossover piece is still a wrong-line run)
                if (e.Running != 0 && e.Running > 0 != forward) m = m * TrainWrongWay + TrainWrongWayOnce;
                return Along(e) ? m : m * TrainOffCorridor;
            }
            var tt = line.Timetable;
            BusMap? map = null;
            int piece = 0;
            (LaneEdge Edge, bool Forward) lastLeg = default;
            float lastArc = 0f;
            void Close(string? why, Vector3 where)
            {
                if (map is null) return;
                map.Stopped = why;
                map.StoppedAt = where;
                // on along the route both ways, as far as the rails go or up to the stops it does not reach: a line runs through
                // the loaded rails even where one of its stops is all they hold
                ExtendPiece(rails, map, tt, Cost, Along);
                map.Ms = watch.Elapsed.TotalMilliseconds;
                if (map.StopLane.Any(s => !float.IsNaN(s)) && map.TableLane[^1] - map.TableLane[0] >= TrainPieceLeast) result.Add(map);
                else piece--;
                map = null;
            }
            for (int n = 0; n < tt.StopAt.Length; n++)
            {
                var stopAt = n < stopPoints[r].Length ? stopPoints[r][n] : RoutePoint(pts, at, (float)tt.StopAt[n]).At;
                var tracks = StopTracks(grid, stations, platforms, line, n, stopAt, RoutePoint(pts, at, (float)tt.StopAt[n]).Dir);
                string name = n < line.StopNames.Length ? line.StopNames[n] : $"stop {n}";
                if (tracks.Count == 0)
                {
                    Close($"no platform track for {name}", stopAt);
                    continue;
                }
                if (map is not null)
                {
                    // the first of its platform tracks a way reaches
                    List<(LaneEdge, bool)>? way = null;
                    ((LaneEdge Edge, bool Forward) Leg, float From, float To) reached = default;
                    float reachedBoard = 0f;
                    foreach (var c in tracks)
                    {
                        float b = TrainTimetable.BoardAt(c.From, c.To, length);
                        way = TrainWay(rails, lastLeg, lastArc, c.Leg, b, Cost, (float)(4 * (tt.StopAt[n] - tt.StopAt[n - 1]) + 3000));
                        if (way is not null) { (reached, reachedBoard) = (c, b); break; }
                    }
                    if (way is null)
                    {
                        var t0 = tracks[0];
                        Close($"no way to {name} ({tracks.Count} platform tracks; the first: {TrackWhy(rails, t0.Leg.Edge)})", stopAt);
                    }
                    else
                    {
                        for (int k = 1; k < way.Count; k++)
                        {
                            map.LegStart.Add(map.LaneEnd);
                            map.Legs.Add(way[k]);
                        }
                        float lane = map.LegStart[^1] + reachedBoard;
                        map.StopLane[n] = lane;
                        map.PlatformBeyond[n] = reached.To - reachedBoard;
                        map.TableLane.Add(lane);
                        map.TableLine.Add((float)tt.StopAt[n]);
                        (lastLeg, lastArc) = (reached.Leg, reachedBoard);
                        continue;
                    }
                }
                var t = tracks[0];
                float board = TrainTimetable.BoardAt(t.From, t.To, length);
                // a new piece from here
                map = new BusMap { Line = line, Index = index, Piece = piece++ };
                map.StopLane = Enumerable.Repeat(float.NaN, tt.StopAt.Length).ToArray();
                map.PlatformBeyond = Enumerable.Repeat(float.NaN, tt.StopAt.Length).ToArray();
                map.Legs.Add(t.Leg);
                map.LegStart.Add(0f);
                map.StopLane[n] = board;
                map.PlatformBeyond[n] = t.To - board;
                map.TableLane.Add(board);
                map.TableLine.Add((float)tt.StopAt[n]);
                (lastLeg, lastArc) = (t.Leg, board);
            }
            Close(null, default);
        }
        return result;
    }

    /// <summary>A track as the diagnosis names it: length, running, number, the moves on at each end.</summary>
    private static string TrackWhy(LaneGraph rails, LaneEdge e)
    {
        var moves = new List<(LaneEdge Edge, bool Forward)>();
        int fwd = rails.LegalMoves((e, true), moves), _ = fwd;
        int onF = moves.Count;
        rails.LegalMoves((e, false), moves);
        return FormattableString.Invariant($"{e.Length:F0} m, running {e.Running}, number {e.Rail?.TrackRef ?? "-"}, {e.Flags}, {onF} moves on at its end, {moves.Count} at its start, {rails.Leaving(e.KeyEnd).Count()}/{rails.Leaving(e.KeyStart).Count()} edges there");
    }

    /// <summary>A piece shorter than this along its legs (m) is not kept.</summary>
    private const float TrainPieceLeast = 800f;

    /// <summary>A piece is extended at most this far past its last stop and before its first (m).</summary>
    private const float TrainPieceReach = 6000f;

    /// <summary>
    /// A piece extended along its line's route (#76 T2): forward from its last stop's board and back from its first, by the legal
    /// moves, the cheapest per metre that stays in the route's corridor (<paramref name="cost"/> under <see cref="TrainOffCorridor"/>
    /// times its length: a track run the other way only where no other follows the route), up to the stop before or after (30 m
    /// short) or <see cref="TrainPieceReach"/>; its table carried on a metre of line per metre of lane.
    /// </summary>
    private static void ExtendPiece(LaneGraph rails, BusMap map, BusTimetable tt, Func<LaneEdge, bool, float, float> cost, Func<LaneEdge, bool> along)
    {
        int first = Array.FindIndex(map.StopLane, s => !float.IsNaN(s)), last = Array.FindLastIndex(map.StopLane, s => !float.IsNaN(s));
        if (first < 0) return;
        var moves = new List<(LaneEdge Edge, bool Forward)>();
        float PerMetre((LaneEdge Edge, bool Forward) o) => o.Edge.Class != RoadClass.Railway || o.Edge.Length < 1e-3f || !along(o.Edge) ? float.MaxValue
            : cost(o.Edge, o.Forward, o.Edge.Length) / o.Edge.Length;
        static bool Keeps(float perMetre) => perMetre < float.MaxValue;

        // forward
        float lastLane = map.StopLane[last], lastLine = (float)tt.StopAt[last];
        float ahead = last + 1 < tt.StopAt.Length ? Math.Min(TrainPieceReach, (float)(tt.StopAt[last + 1] - lastLine) - 30f)
            : EndsAtLastStop(map.Line) ? 0f : TrainPieceReach;
        while (map.LaneEnd - lastLane < ahead && map.Legs.Count < 4000)
        {
            rails.LegalMoves(map.Legs[^1], moves);
            (LaneEdge, bool)? pick = null;
            float best = float.MaxValue;
            foreach (var o in moves)
            {
                float c = PerMetre(o);
                if (Keeps(c) && c < best && !map.Legs.Contains(o)) (pick, best) = (o, c);
            }
            if (pick is not { } p) break;
            map.LegStart.Add(map.LaneEnd);
            map.Legs.Add(p);
        }
        float forward = Math.Clamp(map.LaneEnd - lastLane, 0f, Math.Max(0f, ahead));
        if (forward > 1f)
        {
            map.TableLane.Add(lastLane + forward);
            map.TableLine.Add(lastLine + forward);
        }

        // back
        float firstLine = (float)tt.StopAt[first];
        float behind = first > 0 ? Math.Min(TrainPieceReach, firstLine - (float)tt.StopAt[first - 1] - 30f) : TrainPieceReach;
        float added = 0f;
        var before = new List<(LaneEdge Edge, bool Forward)>();
        while (added + map.StopLane[first] < behind && before.Count < 2000)
        {
            (LaneEdge Edge, bool Forward) head = before.Count > 0 ? before[^1] : map.Legs[0];
            long key = head.Forward ? head.Edge.KeyStart : head.Edge.KeyEnd;
            (LaneEdge, bool)? pick = null;
            float best = float.MaxValue;
            foreach (var o in rails.Entering(key))
            {
                if (ReferenceEquals(o.Edge, head.Edge)) continue;
                rails.LegalMoves(o, moves);
                if (!moves.Contains(head)) continue;
                float c = PerMetre(o);
                if (Keeps(c) && c < best && !before.Contains(o) && !map.Legs.Contains(o)) (pick, best) = (o, c);
            }
            if (pick is not { } p) break;
            before.Add(p);
            added += p.Item1.Length;
        }
        if (before.Count == 0) return;
        before.Reverse();
        map.Legs.InsertRange(0, before);
        map.LegStart.Clear();
        float at = 0f;
        foreach (var (e, _) in map.Legs) { map.LegStart.Add(at); at += e.Length; }
        for (int i = 0; i < map.StopLane.Length; i++) map.StopLane[i] += added;
        for (int i = 0; i < map.TableLane.Count; i++) map.TableLane[i] += added;
        float firstLane = map.StopLane[first];
        float back = Math.Clamp(firstLane, 0f, Math.Max(0f, behind));
        if (back > 1f)
        {
            map.TableLane.Insert(0, firstLane - back);
            map.TableLine.Insert(0, firstLine - back);
        }
    }

    private static long RailCellOf(float x, float z) => ((long)Mathf.FloorToInt(x / RailCell) << 32) ^ (uint)Mathf.FloorToInt(z / RailCell);

    /// <summary>
    /// A stop's platform tracks (#76 T2), best first: its station's platform edges with its track number nearest its timetable point
    /// first, then the station's other edges within <see cref="StopPlatformReach"/>, nearest first; for each the track under the
    /// edge (its own number first), the way the line runs along it, and the edge's span on it in metres of travel. The mapping
    /// takes the first one its way reaches (OSM's number can sit on a track the line never runs: Pully's 503). Empty where the graph
    /// holds none.
    /// </summary>
    private static List<((LaneEdge Edge, bool Forward) Leg, float From, float To)> StopTracks(Dictionary<long, List<LaneEdge>> grid,
        Dictionary<int, ulong> stations, Dictionary<ulong, List<LaneGraph.PlatformSite>> platforms, BusLine line, int n, Vector3 stopAt, Vector3 dir)
    {
        var result = new List<((LaneEdge Edge, bool Forward) Leg, float From, float To)>();
        int number = n < line.StopStations.Length ? line.StopStations[n] : 0;
        string trackNo = n < line.StopTracks.Length ? line.StopTracks[n] : "";
        if (number == 0 || !stations.TryGetValue(number, out ulong id) || !platforms.TryGetValue(id, out var sites)) return result;
        var edges = new List<(Vector3[] Line, bool Numbered, float D)>();
        foreach (var site in sites)
            foreach (var (edgeLine, refs) in site.Edges)
            {
                bool numbered = TrainTimetable.HoldsTrack(refs, trackNo);
                float d = PolylineDistance(edgeLine, stopAt);
                if (numbered || d <= StopPlatformReach) edges.Add((edgeLine, numbered, d));
            }
        foreach (var (best, _, _) in edges.OrderBy(x => x.Numbered ? 0 : 1).ThenBy(x => x.D))
        {
            // the track under the edge's middle: its number first, then the nearest
            var mid = best[best.Length / 2];
            LaneEdge? track = null;
            float trackScore = float.MaxValue;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(RailCellOf(mid.X + dx * RailCell, mid.Z + dz * RailCell), out var cell)) continue;
                    foreach (var e in cell)
                    {
                        var (d, _) = OnEdge(e, mid);
                        if (d > PlatformTrackReach) continue;
                        float score = d + (e.Rail?.TrackRef is { } tr && TrainTimetable.HoldsTrack(tr, trackNo) ? 0f : 2f);
                        if (score < trackScore) (track, trackScore) = (e, score);
                    }
                }
            if (track is null || result.Any(r => ReferenceEquals(r.Leg.Edge, track))) continue;
            var (_, a0) = OnEdge(track, best[0]);
            var (_, a1) = OnEdge(track, best[^1]);
            var (_, tangent) = track.Sample(Math.Clamp((a0 + a1) * 0.5f, 0f, track.Length));
            bool forward = tangent.Dot(dir) >= 0f;
            float lo = Math.Min(a0, a1), hi = Math.Max(a0, a1);
            result.Add(forward ? ((track, true), lo, hi) : ((track, false), track.Length - hi, track.Length - lo));
        }
        return result;
    }

    /// <summary>
    /// The cheapest legal way (<see cref="LaneGraph.LegalMoves"/>: no set of points taken backwards, a recorded switch's moves only)
    /// from <paramref name="from"/> at <paramref name="fromArc"/> m of travel to <paramref name="to"/> at <paramref name="toArc"/>,
    /// costed by <paramref name="cost"/>; null past <paramref name="most"/>.
    /// </summary>
    private static List<(LaneEdge, bool)>? TrainWay(LaneGraph rails, (LaneEdge Edge, bool Forward) from, float fromArc, (LaneEdge Edge, bool Forward) to, float toArc,
        Func<LaneEdge, bool, float, float> cost, float most)
    {
        if (from == to && toArc >= fromArc) return [from];
        var best = new Dictionary<(LaneEdge, bool), float>();
        var back = new Dictionary<(LaneEdge, bool), (LaneEdge, bool)>();
        var queue = new PriorityQueue<(LaneEdge, bool), float>();
        var moves = new List<(LaneEdge Edge, bool Forward)>();
        float start = cost(from.Edge, from.Forward, from.Edge.Length - fromArc);
        best[from] = start;
        queue.Enqueue(from, start);
        int pops = 0;
        while (queue.TryDequeue(out var u, out float c) && pops++ < 40000)
        {
            if (c > best[u]) continue;
            if (u == to && u != from) return Back(u);
            if (c > most) break;
            rails.LegalMoves(u, moves);
            foreach (var v in moves)
            {
                if (v.Edge.Class != RoadClass.Railway) continue;
                float nc = c + cost(v.Edge, v.Forward, v == to ? toArc : v.Edge.Length);
                if (best.TryGetValue(v, out float old) && old <= nc) continue;
                best[v] = nc;
                back[v] = u;
                queue.Enqueue(v, nc);
            }
        }
        return null;

        List<(LaneEdge, bool)> Back((LaneEdge, bool) end)
        {
            var way = new List<(LaneEdge, bool)> { end };
            while (back.TryGetValue(way[^1], out var p) && way.Count < 4000)
            {
                way.Add(p);
                if (p == from) break;
            }
            way.Reverse();
            return way;
        }
    }

    /// <summary>The route's points by <see cref="TrainCorridor"/> cell.</summary>
    private static HashSet<long> RouteCells(List<Vector3> pts)
    {
        var cells = new HashSet<long>();
        foreach (var p in pts) cells.Add(((long)Mathf.FloorToInt(p.X / TrainCorridor) << 32) ^ (uint)Mathf.FloorToInt(p.Z / TrainCorridor));
        return cells;
    }

    /// <summary>Whether a track lies along the route: its quarter points each in or beside a cell the route crosses (within about <see cref="TrainCorridor"/> m).</summary>
    private static bool InCorridor(LaneEdge e, HashSet<long> cells)
    {
        for (int q = 1; q <= 3; q++)
        {
            var (p, _) = e.Sample(e.Length * q / 4f);
            int cx = Mathf.FloorToInt(p.X / TrainCorridor), cz = Mathf.FloorToInt(p.Z / TrainCorridor);
            bool found = false;
            for (int dx = -1; dx <= 1 && !found; dx++)
                for (int dz = -1; dz <= 1 && !found; dz++)
                    found = cells.Contains(((long)(cx + dx) << 32) ^ (uint)(cz + dz));
            if (!found) return false;
        }
        return true;
    }

    /// <summary>Flat distance from <paramref name="p"/> to an edge's line and the arc there (m along its points).</summary>
    private static (float Dist, float Arc) OnEdge(LaneEdge e, Vector3 p)
    {
        float best = float.MaxValue, arc = 0f;
        for (int i = 0; i + 1 < e.Points.Length; i++)
        {
            var a = e.Points[i];
            var ab = MathX.Flat(e.Points[i + 1] - a);
            float l2 = ab.LengthSquared();
            float t = l2 < 1e-8f ? 0f : Mathf.Clamp(MathX.Flat(p - a).Dot(ab) / l2, 0f, 1f);
            float d = MathX.Flat(p - (a + ab * t)).Length();
            if (d < best) (best, arc) = (d, e.Cumulative[i] + (e.Cumulative[i + 1] - e.Cumulative[i]) * t);
        }
        return (best, arc);
    }

    private static float PolylineDistance(Vector3[] line, Vector3 p)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var ab = MathX.Flat(line[i + 1] - line[i]);
            float l2 = ab.LengthSquared();
            float t = l2 < 1e-8f ? 0f : Mathf.Clamp(MathX.Flat(p - line[i]).Dot(ab) / l2, 0f, 1f);
            best = Math.Min(best, MathX.Flat(p - (line[i] + ab * t)).Length());
        }
        return line.Length == 1 ? MathX.Flat(p - line[0]).Length() : best;
    }

    /// <summary>Where <paramref name="along"/> line metres are on a route read every few metres, and its way there.</summary>
    private static (Vector3 At, Vector3 Dir) RoutePoint(List<Vector3> pts, List<float> at, float along)
    {
        int i = at.BinarySearch(along);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 1, pts.Count - 1);
        float span = at[i] - at[i - 1];
        float t = span > 1e-4f ? Mathf.Clamp((along - at[i - 1]) / span, 0f, 1f) : 0f;
        var dir = MathX.Flat(pts[i] - pts[i - 1]);
        return (pts[i - 1].Lerp(pts[i], t), dir.LengthSquared() > 1e-8f ? dir.Normalized() : Vector3.Forward);
    }

    /// <summary>
    /// Whether a train line's trips all end at its pattern's last stop (their headsigns name it): a real terminus. Otherwise T1 cut
    /// the pattern at the region's last stop and the trains run on past it (#76 T2).
    /// </summary>
    private static bool EndsAtLastStop(BusLine line) =>
        line.StopNames.Length > 0 && line.Headsigns.Length > 0 && line.Headsigns.All(h => h == line.StopNames[^1]);

    // ---- spawning ------------------------------------------------------------------------

    /// <summary>
    /// A train trip running now, out of sight where its schedule puts it (#76 T2, the trams' <see cref="SpawnTimedTram"/>): its head
    /// at the line metres <see cref="BusTimetable.Where"/> gives, its consist the line's (<see cref="TrainTimetable.ConsistOf"/>),
    /// laid back along its line's legs, only onto a block nobody holds and never too fast to stop short of the signal ahead; its
    /// displays set once.
    /// </summary>
    private void SpawnTimedTrain(BusMap map, BusRun run, long key, double now, Vector3 focus)
    {
        var place = map.Line.Timetable.Where(run, now);
        float front = map.LaneOf(place.Distance);
        if (float.IsNaN(front) || map.LegAt(front) is not var (leg, arc)) return;
        if (map.Stopped is not null && map.TableLane[^1] - front < 60f) return;
        var (edge, forward) = map.Legs[leg];
        var (spot, _) = edge.Sample(forward ? arc : edge.Length - arc);
        float d = FromFoci(spot, focus);
        if (d < TimedTrainSpawnMin || d > TimedTrainSpawnMax) return;
        foreach (var (pos, _) in _obstacles)
            if (MathX.Flat(pos - spot).Length() < TimedTrainSpawnMin) return;
        foreach (var t in _trains)
            if (MathX.Flat(t.Head - spot).Length() < TimedTrainClear) return;
        if (!SpawnTrainOn(edge, forward ? arc : edge.Length - arc, forward, TrainTimetable.ConsistOf(map.Line.Number))) return;
        var train = _trains[^1];
        train.Came = "timetable";
        var ride = new BusRide { Train = true, Map = map, Run = run, Key = key };
        train.Bus = ride;
        if (!LayBus(train, map, place.Distance, place))
        {
            _trains.Remove(train);
            foreach (var u in train.Units) _byBody.Remove(u.GetInstanceId());
            train.Free();
            return;
        }
        float speed = (float)place.Speed;
        // never too fast to stand short of the next signal (it may be red): a train spawns moving only where it can still stop
        if (_rails is { } g)
        {
            _railFor = train;
            var (sig, dist, _) = NextSignal(g, train);
            _railFor = null;
            if (sig is not null) speed = Mathf.Min(speed, Mathf.Sqrt(2f * 0.5f * Mathf.Max(0f, dist - 60f)));
        }
        train.Speed = speed;
        // its displays, once for the trip: the line's number and the trip's destination (none undrawn, #2062 P1)
        if (train.Rigs is { } rigs)
        {
            string text = $"{map.Line.Number}  {map.Line.Destination(run.Trip)}";
            foreach (var rig in rigs) rig?.SetDestination(text);
        }
        _trainSet.Vehicles.Add(train);
        _trainSet.Live.Add(key);
        _trainSet.Spawned++;
    }

    /// <summary>
    /// The speed a timetabled train's tracks allow it (#76 T2): its track's line speed (<c>RATR</c>'s <see cref="RoadRail.MaxKmh"/>;
    /// none recorded: no limit) and each track ahead's within reach, braked to at 0.5 m/s².
    /// </summary>
    private static float TrainLineSpeed(Vehicle train)
    {
        var route = train.Route;
        float limit = float.MaxValue, along = -route.Arc;
        for (int i = route.Leg; i < route.Legs.Count && along < 2000f; i++)
        {
            var e = route.Legs[i].Edge;
            if (e.Rail is { MaxKmh: > 0 } rail)
            {
                float v = rail.MaxKmh / 3.6f;
                limit = Mathf.Min(limit, i == route.Leg ? v : Mathf.Sqrt(v * v + 2f * 0.5f * Mathf.Max(0f, along)));
            }
            along += e.Length;
        }
        return limit;
    }
}
