using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World;

/// <summary>
/// <c>--buscheck[,out.png] [--seconds N] [--late N] [--busline fixture]</c> (#2064): runs the timetabled buses for an hour of
/// simulation (<c>--seconds</c>, default 3600; quick under <c>--fixed-fps 60</c>) with a camera over the line, and fails if a bus
/// arrives at a stop more than <see cref="LateFails"/> s late, leaves a stop before its time, misses a stop, or no bus served one.
/// On a fixture course (<c>--world fixture --chunks fixture:junction</c>) with no line loaded it runs a line built here
/// (<see cref="FixtureLine"/>; <c>--busline trolley</c> runs it with trolleybuses, #2071's two-section model). <c>--busline lanes</c>
/// (#1107, on the signal test region) runs four short lines through J23's bus lane and J24's contraflow lane, straight on and right,
/// and fails where the buses keep out of their bus lanes, take no bus path, or a car drives in one (<see cref="LaneLines"/>). Prints a <c>[buscheck]</c> line a minute and, for the two-client check, every stop's due time:
/// <c>[buses] due &lt;trip&gt; &lt;stop&gt; &lt;m along the line&gt;</c> (where each copy was when it was due to leave).
/// <c>--tramcheck[,out.png]</c> (#2070) is the same check on the timetabled trams of the loaded tram lines (no fixture line: a
/// real region's <c>transit_lines.json</c>, or <c>--transit-dir</c>'s). Docs: <c>docs/notes/world/traffic-buses.md</c>,
/// <c>traffic-trams-timetabled.md</c>.
/// </summary>
public partial class BusProbe : Node
{
    private readonly Traffic _traffic;
    private readonly Camera3D _camera;
    private readonly WorldOrigin _origin;
    private readonly string? _shot;
    private readonly double _seconds = CmdArgs.Double("--seconds") ?? 3600;
    /// <summary>The timetabled trams' check (<c>--tramcheck</c>, #2070), not the buses'.</summary>
    private readonly bool _trams = CmdArgs.FlagWithShot("--tramcheck").Requested;
    /// <summary>
    /// An arrival later than this at a stop fails the run (s; <c>--late N</c>). Measured in #2064 (90 s for a real bus line) and
    /// #2070 (90 s for Geneva's trams: worst 59 s over an hour, the timetable's whole minutes), see the notes.
    /// </summary>
    private readonly double LateFails = CmdArgs.Double("--late") ?? (CmdArgs.FlagWithShot("--tramcheck").Requested ? TramLateFails : 90);
    private const double TramLateFails = 90;
    private string Tag => _trams ? "tramcheck" : "buscheck";
    private string Word => _trams ? "tram" : "bus";
    private string Words => _trams ? "trams" : "buses";
    private double _t, _start = double.NaN, _lastRun;
    private int _arrived, _departed, _missed, _early, _due, _shotsTaken;
    private double _worstLate, _sumLate, _worstEarly;
    private string _worstAt = "";
    private readonly List<double> _lates = new();
    private Vector3 _over;
    private bool _placed;
    /// <summary>The bus-lane lines' run (#1107, <c>--busline lanes</c>): its junctions for the pictures, the pictures taken.</summary>
    private bool _lanes;
    private readonly List<(string Name, Vector3 At, bool Taken)> _laneShots = new();
    private int _laneFrames;

    public BusProbe(Traffic traffic, Camera3D camera, WorldOrigin origin, string? shot)
    {
        _traffic = traffic;
        _camera = camera;
        _origin = origin;
        _shot = shot;
        _traffic.RecordBusEvents = true;
        _traffic.RecordBusLanes = true;
    }

    // the picture at 1280x720 (the test profile's window is 640x360)
    public override void _Ready()
    {
        if (_shot is not null && DisplayServer.GetName() != "headless") DisplayServer.WindowSetSize(new Vector2I(1280, 720));
    }

    public static (bool Requested, string? Shot) ParseArgs() =>
        CmdArgs.FlagWithShot("--tramcheck") is { Requested: true } trams ? trams : CmdArgs.FlagWithShot("--buscheck");

    /// <summary>
    /// <c>--busline fixture|trolley</c> with no line loaded: the fixture's line (on <c>fixture:junction</c>), for the server's buses and the
    /// clients that draw them (#2062 P6: every peer the same lines, in the same order).
    /// </summary>
    public static void UseFixtureLineIfAsked()
    {
        if (Traffic.BusLines.Count > 0) return;
        string? asked = CmdArgs.Value("--busline");
        if (asked is "fixture" or "trolley" && FixtureLine(trolleybus: asked == "trolley") is { } fixture) Traffic.BusLines = [fixture];
    }

    /// <summary>
    /// The fixture's line (on <c>fixture:junction</c>): east along the main road from 60 m past the start, through the T at 700 m,
    /// left at the crossroads at 1400 m and north up its side road; five stops, a trip every 6 minutes, two lines' worth of
    /// times between the stops (70 s for 400 m, 20 s at each), 60 s past the hour first.
    /// </summary>
    public static BusLine? FixtureLine(bool trolleybus = false)
    {
        if (CoursePlace.Active is not { } place) return null;
        var pts = new List<(double X, double Y)> { (60, 0), (1384, 0) };
        // round the corner on the kerb's radius (16 m about 1384,16)
        for (int k = 1; k < 8; k++)
        {
            double a = -Math.PI / 2 + k * (Math.PI / 2) / 8;
            pts.Add((1384 + 16 * Math.Cos(a), 16 + 16 * Math.Sin(a)));
        }
        pts.Add((1400, 16));
        pts.Add((1400, 450));
        var route = pts.Select(p => place.Exact(p.X, p.Y) is var (e, n) ? GlobalPos.FromLv95(e, n, FixtureCourse.FlatHeight) : default).ToArray();
        var routeAt = new double[route.Length];
        for (int i = 1; i < route.Length; i++) routeAt[i] = routeAt[i - 1] + route[i - 1].HorizontalDistanceTo(route[i]);
        double length = routeAt[^1];
        double[] stops = [0, 420, 820, 1200, length - 40];
        double[] arrive = [0, 70, 160, 245, 355], depart = [0, 90, 180, 265, 355];
        var trips = new List<BusTrip>();
        for (int j = 0; j < 10; j++)
            trips.Add(new BusTrip(arrive.Select(a => a + 60 + j * 360).ToArray(), depart.Select(d => d + 60 + j * 360).ToArray()));
        return new BusLine("fixture", route, new BusTimetable(stops, trips), routeAt)
        {
            Id = "fixture-1", Number = "1", Colour = "#C8102E", TextColour = "#FFFFFF", Trolleybus = trolleybus,
            StopNames = ["Fixture, start", "Fixture, shops", "Fixture, the T", "Fixture, crossroads", "Fixture, north"], StopSides = [1, 1, 1, 1, 1],
        };
    }

    /// <summary>
    /// The bus-lane lines (#1107) on the signal test region (<c>signal-test-region</c>, flat at 500 m): through J23 (2914760,1323240) from
    /// the west on its kerb bus lane, on east and right (south); through J24 (2914240,1323760) from the east against the one-way on its
    /// contraflow lane, on west and right (north). Each 300 m, three stops (the middle one on the lane before the lights), a trip every
    /// 3 minutes. Null off that region (no road there).
    /// </summary>
    public static List<BusLine> LaneLines()
    {
        const double j23E = 2914760, j23N = 1323240, j24E = 2914240, j24N = 1323760, arm = 150, r = 12, h = 500;
        var lines = new List<BusLine>();
        void Add(string name, List<(double East, double North)> pts)
        {
            var route = pts.Select(p => GlobalPos.FromLv95(p.East, p.North, h)).ToArray();
            var at = new double[route.Length];
            for (int i = 1; i < route.Length; i++) at[i] = at[i - 1] + route[i - 1].HorizontalDistanceTo(route[i]);
            double length = at[^1];
            double[] stops = [0, 100, length - 15];
            double[] arrive = [0, 25, 65], depart = [0, 40, 65];
            var trips = new List<BusTrip>();
            for (int j = 0; j < 20; j++)
                trips.Add(new BusTrip(arrive.Select(a => a + 30 + j * 180 + lines.Count * 20).ToArray(), depart.Select(d => d + 30 + j * 180 + lines.Count * 20).ToArray()));
            lines.Add(new BusLine(name, route, new BusTimetable(stops, trips), at)
            {
                Id = $"lanes-{lines.Count + 1}", Number = $"{lines.Count + 1}", Colour = "#C8102E", TextColour = "#FFFFFF",
                StopNames = [$"{name}, start", $"{name}, before the lights", $"{name}, end"], StopSides = [1, 1, 1],
            });
        }
        // J23: west to east, west to south (a right turn for an eastbound bus)
        Add("J23 through", [(j23E - arm, j23N), (j23E + arm, j23N)]);
        var j23R = new List<(double, double)> { (j23E - arm, j23N), (j23E - r, j23N) };
        for (int k = 1; k < 8; k++) { double a = k * Math.PI / 2 / 8; j23R.Add((j23E - r + r * Math.Sin(a), j23N - r + r * Math.Cos(a))); }
        j23R.Add((j23E, j23N - r));
        j23R.Add((j23E, j23N - arm));
        Add("J23 right", j23R);
        // J24: east to west against the one-way (its contraflow bus lane), east to north (a right turn for a westbound bus)
        Add("J24 through", [(j24E + arm, j24N), (j24E - arm, j24N)]);
        var j24R = new List<(double, double)> { (j24E + arm, j24N), (j24E + r, j24N) };
        for (int k = 1; k < 8; k++) { double a = k * Math.PI / 2 / 8; j24R.Add((j24E + r - r * Math.Sin(a), j24N + r - r * Math.Cos(a))); }
        j24R.Add((j24E, j24N + r));
        j24R.Add((j24E, j24N + arm));
        Add("J24 right", j24R);
        return lines;
    }

    public override void _Process(double delta)
    {
        _t += delta;
        if (!_placed)
        {
            // (--busline trolley: the same line run by trolleybuses, #2071's two-section articulated model)
            string fixtureLine = CmdArgs.Value("--busline") ?? "fixture";
            if (!_trams && Traffic.BusLines.Count == 0 && fixtureLine is "fixture" or "trolley"
                && FixtureLine(trolleybus: fixtureLine == "trolley") is { } fixture)
                Traffic.BusLines = [fixture];
            if (!_trams && fixtureLine == "lanes")
            {
                Traffic.BusLines = LaneLines();
                _lanes = true;
                _laneShots.Add(("j23", _origin.ToWorld(GlobalPos.FromLv95(2914760, 1323240, 500)), false));
                _laneShots.Add(("j24", _origin.ToWorld(GlobalPos.FromLv95(2914240, 1323760, 500)), false));
            }
            var lines = _trams ? Traffic.TramLines : Traffic.BusLines;
            if (lines.Count == 0) { Finish($"FAILED — no {Word} line to run ({(_trams ? "a region's tram lines, or --transit-dir" : "a fixture course, or a loaded line")})"); return; }
            // over the middle of the first line, high: the vehicles spawn round it, 300-1500 m out
            var line = lines[0];
            var mid = line.Route[line.Route.Length / 2];
            _over = _origin.ToWorld(mid);
            _camera.GlobalPosition = _over + Vector3.Up * 120f;
            // (#1107) the lines are short: the view 500-900 m west of them, so their trips spawn (300-1500 m out) along all of them
            if (_lanes) _camera.GlobalPosition = _origin.ToWorld(GlobalPos.FromLv95(2914000, 1323300, 500)) + Vector3.Up * 120f;
            _placed = true;
            foreach (var l in lines)
                GD.Print($"[{Tag}] line {l.Name}: {l.Timetable.StopAt.Length} stops over {l.Timetable.Length:F0} m, {l.Timetable.Trips.Count} trips an hour");
            GD.Print($"[{Tag}] {lines.Count} lines; fails on a stop {LateFails:F0} s late, a leave before time, a missed stop; {_seconds:F0} s of simulation");
        }
        double now = Traffic.BusClock();
        if (double.IsNaN(_start) && _traffic.Roads is not null) _start = now;
        if (double.IsNaN(_start)) return;

        foreach (var ev in _traffic.BusEvents)
        {
            if (ev.Tram != _trams) continue;   // (the other mode's: not this check's)
            string at = $"{ev.Line} trip {ev.Trip} stop {ev.Stop}";
            switch (ev.Kind)
            {
                case Traffic.BusEventKind.Arrived:
                    _arrived++;
                    _lates.Add(ev.Late);
                    _sumLate += ev.Late;
                    if (ev.Late > _worstLate) (_worstLate, _worstAt) = (ev.Late, at);
                    break;
                case Traffic.BusEventKind.Departed:
                    _departed++;
                    if (ev.Late < -0.05) { _early++; _worstEarly = Math.Min(_worstEarly, ev.Late); GD.Print($"[{Tag}] {at} left {-ev.Late:F1} s early"); }
                    break;
                case Traffic.BusEventKind.Missed:
                    _missed++;
                    GD.Print($"[{Tag}] {at} missed (front {ev.At:F0} m along the line)");
                    break;
                case Traffic.BusEventKind.Due:
                    _due++;
                    GD.Print($"[{(_trams ? "trams" : "buses")}] due {ev.Trip} {ev.Stop} {ev.At:F1}");
                    break;
            }
        }
        _traffic.BusEvents.Clear();

        // a vehicle to look at, standing at its stop for the picture: a bus from behind and above, a tram from ahead on its
        // right (its cab's sign, its side's, the stop) (only for a picture: a camera chasing them over the line rebuilds the
        // graphs round it)
        if (_shot is not null && _traffic.WatchBus(_camera.GlobalPosition, _trams) is var (pos, dir, standing, stop) && _t > 5)
        {
            var side = new Vector3(-dir.Z, 0f, dir.X);
            var eye = _trams ? pos + dir * 11f + side * 6f + Vector3.Up * 2.8f : pos - dir * 14f + side * 9f + Vector3.Up * 7f;
            var look = _trams ? pos + Vector3.Up * 1.8f - dir * 5f : pos + dir * 4f;
            _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(look - eye, Vector3.Up, Vector3.Forward), eye);
            // (still a few frames on one standing vehicle: the frame read is the one drawn from here)
            _standingFrames = standing ? _standingFrames + 1 : 0;
            if (_shot is not null && _standingFrames > 20 && _shotsTaken == 0 && now - _start > 30)
            {
                _shotsTaken++;
                if (GetViewport().GetTexture().GetImage().SavePng(_shot) == Error.Ok) GD.Print($"[{Tag}] wrote {_shot} (a {Word} at its stop: {stop})");
            }
        }

        // (#1107) a bus in its bus lane at J23 and at J24, from behind and above, once each
        if (_lanes && _shot is not null && now - _start > 20)
            for (int i = 0; i < _laneShots.Count; i++)
            {
                var (name, at, taken) = _laneShots[i];
                if (taken) continue;
                if (_traffic.BusNear(at, 45f) is not var (busAt, busDir, inLane) || !inLane) { _laneFrames = 0; continue; }
                var side = new Vector3(-busDir.Z, 0f, busDir.X);
                var eye = busAt - busDir * 22f - side * 10f + Vector3.Up * 12f;
                _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(busAt + busDir * 6f - eye, Vector3.Up, Vector3.Forward), eye);
                if (++_laneFrames < 12) break;
                string file = System.IO.Path.ChangeExtension(_shot, null) + "_" + name + ".png";
                if (GetViewport().GetTexture().GetImage().SavePng(file) == Error.Ok) GD.Print($"[{Tag}] wrote {file} (a bus in the bus lane at {name})");
                _laneShots[i] = (name, at, true);
                _laneFrames = 0;
                // back out west, where the trips spawn
                _camera.GlobalPosition = _origin.ToWorld(GlobalPos.FromLv95(2914000, 1323300, 500)) + Vector3.Up * 120f;
                break;
            }

        double run = now - _start;
        int count = _trams ? _traffic.TimedTramCount : _traffic.BusCount;
        int spawned = _trams ? _traffic.TimedTramsSpawned : _traffic.BusesSpawned, dropped = _trams ? _traffic.TimedTramsDropped : _traffic.BusesDropped;
        int stuck = _trams ? _traffic.TimedTramsStuck : _traffic.BusesStuck, snaps = _trams ? _traffic.TimedTramSnaps : _traffic.BusSnaps;
        if ((int)(run / 60) != (int)(_lastRun / 60))
            GD.Print($"[{Tag}] t={run:F0}s {Words} {count} (spawned {spawned}, dropped {dropped}, stuck {stuck}, put back on time {snaps}), "
                + $"arrivals {_arrived} (worst {_worstLate:F1} s late), departures {_departed}, early {_early}, missed {_missed}, cars {_traffic.CarCount}");
        // the debug panel's bus lines when a view is on (#2064: --debugview departures prints its board here, the panel scrolls)
        if ((int)(run / 60) != (int)(_lastRun / 60) && _traffic.BusReadout(_camera.GlobalPosition) is { Length: > 0 } readout)
            GD.Print($"[{Tag}] readout: {readout.Replace('\n', '|')}");
        _lastRun = run;
        if (run < _seconds) return;

        _lates.Sort();
        double At(double q) => _lates.Count == 0 ? 0 : _lates[Math.Min(_lates.Count - 1, (int)(_lates.Count * q))];
        double p95 = At(0.95);
        GD.Print($"[{Tag}] arrivals {_arrived}: mean {(_arrived == 0 ? 0 : _sumLate / _arrived):F1} s late, p95 {p95:F1} s, worst {_worstLate:F1} s ({_worstAt}); "
            + $"earliest arrival {(_lates.Count == 0 ? 0 : _lates[0]):F1} s; departures {_departed} ({_early} early, worst {_worstEarly:F1} s); missed {_missed}; "
            + $"{Words} spawned {spawned}, dropped {dropped} ({stuck} stuck), put back on time {snaps}; due samples {_due}");
        // the lateness distribution (#2070: N is picked from it)
        double[] edges = [-60, -30, -10, 0, 10, 20, 30, 45, 60, 90];
        var buckets = new int[edges.Length + 1];
        foreach (double l in _lates)
        {
            int b = 0;
            while (b < edges.Length && l >= edges[b]) b++;
            buckets[b]++;
        }
        var parts = new List<string>();
        for (int b = 0; b <= edges.Length; b++)
            parts.Add($"{(b == 0 ? $"<{edges[0]:F0}" : b == edges.Length ? $">={edges[^1]:F0}" : $"{edges[b - 1]:F0}..{edges[b]:F0}")}: {buckets[b]}");
        GD.Print($"[{Tag}] lateness (s): p10 {At(0.10):F1}, p50 {At(0.50):F1}, p90 {At(0.90):F1}, p95 {p95:F1}, p99 {At(0.99):F1}; {string.Join(", ", parts)}");
        string? failure = _arrived == 0 ? $"no {Word} arrived at a stop"
            : _worstLate > LateFails ? $"a {Word} arrived {_worstLate:F0} s late ({_worstAt}; fails over {LateFails:F0} s)"
            : _early > 0 ? $"{_early} {Words} left a stop early"
            : _missed > 0 ? $"{_missed} stops missed"
            : stuck > 0 ? $"{stuck} {Words} dropped stuck"
            : null;
        // (#1107) who drove the bus lanes
        var t = _traffic;
        float share = t.BusOnLaneRoad > 0f ? t.BusInLane / t.BusOnLaneRoad : 0f;
        GD.Print($"[{Tag}] bus lanes: buses {t.BusInLane:F0} of {t.BusOnLaneRoad:F0} s on roads with a bus lane their way in it ({share:P0}); "
            + $"bus paths taken {t.BusPathsTaken}, the cars' paths {t.BusCarPathsTaken}; at red {t.BusRedStops} ({t.BusGroupStops} on a bus group), red runs {t.BusRedRuns}; "
            + $"(and {t.BusLaneDropped:F0} s where the junction plan dropped it); cars {t.CarOnBusLaneRoad:F0} s on roads with one, in it {t.CarInBusLane:F1} s ({t.CarBusLaneEntries} times), in a lane the plan dropped {t.CarInDroppedLane:F1} s, easing out of one {t.CarEasingOut:F1} s; trolleybus poles lowered {t.PolesLowered}, raised {t.PolesRaised}");
        if (failure is null && _lanes)
            failure = t.BusOnLaneRoad <= 0f ? "no bus drove a road with a bus lane"
                : share < LaneShare ? $"the buses kept to their bus lanes {share:P0} of the time (fails under {LaneShare:P0})"
                : t.BusPathsTaken == 0 ? "no bus took a bus path"
                : t.BusRedRuns > 0 ? $"{t.BusRedRuns} buses ran a red"
                : t.CarInBusLane > CarLaneMost ? $"cars drove {t.CarInBusLane:F1} s in a bus lane ({t.CarBusLaneEntries} times; fails over {CarLaneMost:F0} s)"
                : null;
        Finish(failure is null ? $"ok ({_arrived} arrivals, worst {_worstLate:F1} s late, none early, none missed)" : "FAILED — " + failure);
    }

    private int _standingFrames;

    /// <summary>
    /// <c>--busline lanes</c> (#1107): the buses keep in their bus lanes at least this share of their time on a road with one their way
    /// (they leave it only for a turn the lane does not take, or easing off a path); cars may be in one this long in all (s).
    /// </summary>
    private const float LaneShare = 0.8f, CarLaneMost = 2f;

    private void Finish(string result)
    {
        GD.Print($"[{Tag}] RESULT: {result}");
        GetTree().Quit(result.StartsWith("ok") ? 0 : 1);
        SetProcess(false);
    }
}
