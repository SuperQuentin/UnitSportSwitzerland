using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// <c>--trafficcheck --at E,N --tracks [--seconds N]</c> (#2063): trains on their own track, on the left. A train is put on the
/// rail nearest the point (and again whenever none is left near it); every frame each unit's bogies (its wheels) are measured against the tracks the
/// renderer draws from the same rail edges (an edge's line, or two tracks <see cref="RoadFormat.TrackOffset"/> either side
/// where it still carries <see cref="RoadFlags.DoubleTrack"/>): its sideways distance to the nearest one. Each lead unit with a
/// parallel track 2.5-6.5 m to exactly one side, on a track with a direction of running, is on the left if that track is on its
/// right (Swiss double track runs on the left; station tracks, sidings and metros have no direction). Bogies past the end of a
/// drawn track (a train at the end of the loaded rails) are skipped and counted. Passes when units were measured, the worst is within 5 cm of a drawn track, and no lead was on the right.
/// </summary>
public partial class TrafficProbe
{
    private readonly bool _tracks = CmdArgs.Has("--tracks"), _points = CmdArgs.Has("--points");
    /// <summary>The trains are measured within this of the point (m; <c>--within</c>, default 1,500): a scratch region's rewritten part.</summary>
    private readonly float _within = CmdArgs.Float("--within") ?? 1500f;
    private int _unitSamples, _onLeft, _onRight, _spawnedTrains, _pastEnd, _offRail, _throatRight;
    private float _worstOff;
    private readonly HashSet<string> _rightSpots = new();
    private int _besideLine;
    private float _besideAcross;
    private string _worstAt = "";
    private double _nextSpawn;
    // the drawn tracks near the point, world space: rebuilt when the rail graph is, or the origin moves (#185)
    private LaneGraph? _measuredOn;
    private int _measuredEpoch = -1;
    private readonly List<Vector3[]> _drawn = new();
    private readonly List<LaneEdge> _drawnOf = new();
    // the drawn segments by 10 m cell: (line, index of its second point)
    private readonly Dictionary<(int, int), List<(int Line, int I)>> _cells = new();
    private int _nearestLine;
    // the point in LV95, read once: world space moves with the origin
    private (double E, double N, float Y)? _atLv95;
    private double _nextSample;

    private const float Cell = 10f;

    private const float TrackTolerance = 0.05f;

    private void Tracks()
    {
        if (Origin is null) return;
        if (!_placed)
        {
            var c = _camera.GlobalPosition;
            var (e0, n0) = Origin.ToLv95(c);
            _atLv95 = (e0, n0, c.Y);
            _placed = true;
        }
        var (ae, an, ay) = _atLv95!.Value;
        var w = Origin.ToWorld(ae, an, 0);
        _at = new Vector3(w.X, ay, w.Z);
        if (_traffic.Rails is not { } rails || rails.Edges.Count == 0) return;
        if (!ReferenceEquals(rails, _measuredOn) || Origin.Epoch != _measuredEpoch) DrawnTracks(rails);

        // a train on the rail at the point, and another whenever none is near it
        if (_trainLines && _spawnedTrains == 0)
        {
            // the timetable's trains (#76 T2): none put on the rail by the probe, the camera over the point
            _spawnedTrains = -1;
            var eye = _at + new Vector3(60f, 80f, 60f);
            _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(_at - eye, Vector3.Up, Vector3.Forward), eye);
        }
        if (!_trainLines && _t >= _nextSpawn && !_traffic.TrainFronts.Any(f => Flat(f.Pos - _at) < 600f) && _traffic.SpawnTrainAt(_at))
        {
            _spawnedTrains++;
            _nextSpawn = _t + 5;
            if (_spawnedTrains == 1)
            {
                var eye = _at + new Vector3(30f, 40f, 30f);
                _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(_at - eye, Vector3.Up, Vector3.Forward), eye);
            }
        }

        bool sample = _t >= _nextSample;   // five times a second: the measures are not cheap in a station
        if (sample) _nextSample = _t + 0.2;
        if (_signals) SignalsSample(sample);   // #2063 phase 6
        if (_trainLines) TrainLinesSample();   // #76 T2
        foreach (var (u, edge, who) in sample ? _traffic.TrainBogies : [])
        {
            if (Flat(u - _at) > _within) continue;
            if (edge.Class != RoadClass.Railway) { _offRail++; continue; }   // a train's route on a road edge: counted, looked at apart
            float off = Nearest(u, out bool pastEnd);
            if (pastEnd) { _pastEnd++; continue; }   // a train at the end of the loaded rails: its units bunched there
            _unitSamples++;
            // where, read now: the origin may move before the end (#185)
            if (off > _worstOff)
            {
                _worstOff = off;
                _worstAt = FormattableString.Invariant(
                    $"{WhereLv95(u)}, world {u.X:F1},{u.Z:F1}, its train ({who}) on a {edge.Class} edge {edge.Flags} running {edge.Running} {edge.Length:F0} m, {OwnOff(u, edge):F3} m off it, the nearest drawn track from a {_drawnOf[_nearestLine].Flags} edge {_drawnOf[_nearestLine].Length:F0} m{(ReferenceEquals(_drawnOf[_nearestLine], edge) ? " (its own)" : "")}");
            }
        }
        foreach (var (pos, dir, running, throat) in sample ? _traffic.TrainFronts : [])
        {
            // the rule is a running line's: a track with a direction of running (a station track, a siding, a metro have none)
            if (running == 0 || Flat(pos - _at) > _within) continue;
            var right = new Vector3(-dir.Z, 0, dir.X).Normalized();
            bool l = Beside(pos, dir, -right), r = Beside(pos, dir, right);
            if (l == r) continue;
            if (r) _onLeft++;
            else if (throat) _throatRight++;   // #76 T2: across the other line in a station throat, to or from a platform track
            else
            {
                _onRight++;
                // #2191: every spot once per train and edge, with how the train got there
                if (Origin is { } o && _rightSpots.Count < 60)
                {
                    var (e, n) = o.ToLv95(pos);
                    string why = _traffic.TrainWhy(pos);
                    string key = why[..Math.Min(why.Length, why.IndexOf(" came", StringComparison.Ordinal) is var b and > 0 ? b : why.Length)] + "@" + why[(why.LastIndexOf('*') + 1)..];
                    if (_rightSpots.Add(key))
                    {
                        var by = _drawnOf[_besideLine];
                        GD.Print(FormattableString.Invariant(
                            $"[trafficcheck] a lead unit on the right at {e:F0},{n:F0}: {why}; the track on its left {_besideAcross:F1} m off, from a {by.Class} {by.Kind} edge {by.Length:F0} m running {by.Running}"));
                    }
                }
            }
        }

        if (_t < _seconds) return;
        // --points (#2063 phase 4): trains went through recorded switches by their rules, and every arrival matched a leg
        bool pointsOk = !_points || (_traffic.SwitchMoves > 0 && _traffic.SwitchUnmatched == 0);
        bool signalsOk = !_signals || SignalsReport();
        bool linesOk = !_trainLines || TrainLinesReport();
        // (#2251) the rail graph holds railways alone: it once took every car junction path of the wide square
        int notRail = _traffic.Rails?.Edges.Count(e => e.Class != RoadClass.Railway) ?? 0;
        bool ok = _unitSamples > 0 && _worstOff <= TrackTolerance && _onRight == 0 && _onLeft > 0 && pointsOk && signalsOk && linesOk && notRail == 0;
        GD.Print(FormattableString.Invariant($"[trafficcheck] rail graph: {_traffic.Rails?.Edges.Count ?? 0} edges, {notRail} of them not a railway (#2251)"));
        GD.Print(FormattableString.Invariant(
            $"[trafficcheck] switches (#2063 phase 4): {_traffic.Rails?.Switches.Count ?? 0} in the rail graph, {_traffic.SwitchMoves} legs grown through one by its rules, {_traffic.SwitchUnmatched} arrivals no leg of it matched"));
        GD.Print(FormattableString.Invariant(
            $"[trafficcheck] tracks (#2063): {_spawnedTrains} trains put on the rail, {_unitSamples} bogie samples, worst {_worstOff:F3} m off a drawn track (at {_worstAt}); {_pastEnd} past a track's end skipped, {_offRail} of trains whose route edge is not a railway; lead units on a running line beside a second track: on the left {_onLeft}, on the right {_onRight}; crossing the other line in a station throat {_throatRight}"));
        GD.Print(FormattableString.Invariant(
            $"[trafficcheck] route choices (#2191): {_traffic.KeepLeftGaveUp} keep-left looks out of reach, {_traffic.WrongWayChoices} choices with only the wrong line left"));
        if (_traffic.Rails is { } dump && CmdArgs.Value("--dumprails") is { } dumpPath && Origin is { } dumpOrigin)
        {
            // #2191 diagnosis: every rail edge within --within m, LV95, for a plot
            var sb = new System.Text.StringBuilder("edge,len,running,kind,flags,switchStart,switchEnd,e,n\n");
            for (int k = 0; k < dump.Edges.Count; k++)
            {
                var de = dump.Edges[k];
                if (de.Kind != MoverKind.Train || !de.Points.Any(p => Flat(p - _at) < _within)) continue;
                bool s0 = dump.Switches.ContainsKey(de.KeyStart), s1 = dump.Switches.ContainsKey(de.KeyEnd);
                foreach (var p in de.Points)
                {
                    var (pe, pn) = dumpOrigin.ToLv95(p);
                    sb.Append(FormattableString.Invariant($"{k},{de.Length:F1},{de.Running},{de.Class},{de.Flags},{s0},{s1},{pe:F2},{pn:F2}\n"));
                }
            }
            System.IO.File.WriteAllText(dumpPath, sb.ToString());
        }
        if (_traffic.Rails is { } rg)
        {
            var whys = new Dictionary<string, (int N, float M)>();
            foreach (var (e, was, why) in rg.RunningChanged)
            {
                var c = whys.GetValueOrDefault(why);
                whys[why] = (c.N + 1, c.M + e.Length);
                var mid = e.Sample(e.Length * 0.5f).Pos;
                if (Flat(mid - _at) < 2500f)
                    GD.Print(FormattableString.Invariant($"[trafficcheck]   running {was} -> {e.Running} ({why}) at {WhereLv95(mid)}: edge {e.Length:F0} m"));
            }
            GD.Print(FormattableString.Invariant(
                $"[trafficcheck] running (#2191): edges changed: {string.Join(", ", whys.Select(w => $"{w.Key} {w.Value.N} ({w.Value.M:F0} m)"))}; {rg.RunningConflictsLeft} forced conflicts left"));
        }
        foreach (var line in _traffic.TrainChoiceLog) GD.Print("[trafficcheck]   wrong-line choice at " + line);
        GD.Print(ok ? "[trafficcheck] RESULT: ok (trains on their drawn track, on the left)"
            : FormattableString.Invariant($"[trafficcheck] RESULT: FAILED (worst {_worstOff:F3} m, on the right {_onRight}, on the left {_onLeft}, samples {_unitSamples}{(pointsOk ? "" : ", switches")}{(signalsOk ? "" : ", signals")})"));
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    /// <summary>The tracks the renderer draws from the rail edges within 2 km of the point.</summary>
    private void DrawnTracks(LaneGraph rails)
    {
        _measuredOn = rails;
        _measuredEpoch = Origin!.Epoch;
        _drawn.Clear();
        _drawnOf.Clear();
        _cells.Clear();
        foreach (var e in rails.Edges)
        {
            if (e.Points.Length < 2 || !e.Points.Any(p => Flat(p - _at) < 2000f)) continue;
            float o = RoadFormat.TrackOffset(e.Flags);
            if (o <= 0) { _drawn.Add(e.Points); _drawnOf.Add(e); continue; }
            _drawn.Add(Shifted(e.Points, o));
            _drawn.Add(Shifted(e.Points, -o));
            _drawnOf.Add(e);
            _drawnOf.Add(e);
        }
        for (int k = 0; k < _drawn.Count; k++)
        {
            var line = _drawn[k];
            for (int i = 1; i < line.Length; i++)
            {
                var (a, b) = (line[i - 1], line[i]);
                for (int x = CellOf(Math.Min(a.X, b.X)); x <= CellOf(Math.Max(a.X, b.X)); x++)
                    for (int z = CellOf(Math.Min(a.Z, b.Z)); z <= CellOf(Math.Max(a.Z, b.Z)); z++)
                    {
                        if (!_cells.TryGetValue((x, z), out var list)) _cells[(x, z)] = list = new();
                        list.Add((k, i));
                    }
            }
        }
    }

    private static int CellOf(float v) => (int)MathF.Floor(v / Cell);

    /// <summary>The drawn segments in the cells within <paramref name="reach"/> m of a point, each once per cell.</summary>
    private IEnumerable<(int Line, int I)> Around(Vector3 p, float reach)
    {
        int r = (int)MathF.Ceiling(reach / Cell);
        int cx = CellOf(p.X), cz = CellOf(p.Z);
        for (int x = cx - r; x <= cx + r; x++)
            for (int z = cz - r; z <= cz + r; z++)
                if (_cells.TryGetValue((x, z), out var list))
                    foreach (var s in list) yield return s;
    }

    private static Vector3[] Shifted(Vector3[] p, float by)
    {
        var result = new Vector3[p.Length];
        for (int i = 0; i < p.Length; i++)
        {
            var d = p[Math.Min(p.Length - 1, i + 1)] - p[Math.Max(0, i - 1)];
            d.Y = 0;
            var right = new Vector3(-d.Z, 0, d.X).Normalized();
            result[i] = p[i] + right * by;
        }
        return result;
    }

    /// <summary>Plan-view distance from a bogie to the nearest drawn track; <paramref name="pastEnd"/> when that is past a track's end.</summary>
    private float Nearest(Vector3 u, out bool pastEnd)
    {
        float best = float.MaxValue;
        pastEnd = false;
        foreach (var (k, i) in Around(u, 20f))
        {
            var line = _drawn[k];
            float d = PlanDistance(u, line[i - 1], line[i], out float t);
            if (d >= best) continue;
            best = d;
            _nearestLine = k;
            pastEnd = (i == 1 && t <= 0f) || (i == line.Length - 1 && t >= 1f);
        }
        // nothing drawn within 20 m: past the measured tracks (the 2 km round the point), like a line's end
        if (best == float.MaxValue) { pastEnd = true; return best; }
        pastEnd &= best > TrackTolerance;
        return best;
    }

    /// <summary>A drawn track parallel to <paramref name="dir"/> and run the other way, 2.5-6.5 m out on <paramref name="side"/>.</summary>
    private bool Beside(Vector3 pos, Vector3 dir, Vector3 side)
    {
        var flat = new Vector3(dir.X, 0, dir.Z).Normalized();
        foreach (var (k, i) in Around(pos + side * 4.5f, 10f))
            {
                // #2191: the side is told by the line run the other way; a station track or siding (no direction) or a track
                // run the same way (a turnout joining the line, a four-track line's twin) says nothing of it
                int running = _drawnOf[k].Running;
                if (running == 0) continue;
                var line = _drawn[k];
                var v = line[i] - line[i - 1];
                v.Y = 0;
                float len = v.Length();
                if (len < 1e-4f || v.Dot(flat) * running > -0.96f * len) continue;
                var mid = pos + side * 4.5f;
                if (PlanDistance(mid, line[i - 1], line[i]) > 2f) continue;
                float across = (line[i - 1] + v * Math.Clamp((pos - line[i - 1]).Dot(v) / (len * len), 0f, 1f) - pos).Dot(side);
                if (across is >= 2.5f and <= 6.5f)
                {
                    (_besideLine, _besideAcross) = (k, across);
                    return true;
                }
            }
        return false;
    }

    private static float OwnOff(Vector3 u, LaneEdge e)
    {
        float best = float.MaxValue;
        for (int i = 1; i < e.Points.Length; i++) best = Math.Min(best, PlanDistance(u, e.Points[i - 1], e.Points[i]));
        return best;
    }

    private static float PlanDistance(Vector3 p, Vector3 a, Vector3 b) => PlanDistance(p, a, b, out _);

    private static float PlanDistance(Vector3 p, Vector3 a, Vector3 b, out float t)
    {
        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
        var ap = new Vector2(p.X - a.X, p.Z - a.Z);
        float l2 = ab.LengthSquared();
        t = l2 < 1e-8f ? 0 : Math.Clamp(ap.Dot(ab) / l2, 0, 1);
        return (ap - ab * t).Length();
    }

    private string WhereLv95(Vector3 p)
    {
        if (Origin is not { } o) return p.ToString();
        var (e, n) = o.ToLv95(p);
        return FormattableString.Invariant($"{e:F0},{n:F0}");
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
}
