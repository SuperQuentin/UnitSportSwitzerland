using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World;

/// <summary>
/// <c>--buscheck[,out.png] [--seconds N] [--late N] [--busline fixture]</c> (#2064): runs the timetabled buses for an hour of
/// simulation (<c>--seconds</c>, default 3600; quick under <c>--fixed-fps 60</c>) with a camera over the line, and fails if a bus
/// arrives at a stop more than <see cref="LateFails"/> s late, leaves a stop before its time, misses a stop, or no bus served one.
/// On a fixture course (<c>--world fixture --chunks fixture:junction</c>) with no line loaded it runs a line built here
/// (<see cref="FixtureLine"/>; <c>--busline trolley</c> runs it with trolleybuses, #2071's two-section model). Prints a <c>[buscheck]</c> line a minute and, for the two-client check, every stop's due time:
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

    public BusProbe(Traffic traffic, Camera3D camera, WorldOrigin origin, string? shot)
    {
        _traffic = traffic;
        _camera = camera;
        _origin = origin;
        _shot = shot;
        _traffic.RecordBusEvents = true;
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
            var lines = _trams ? Traffic.TramLines : Traffic.BusLines;
            if (lines.Count == 0) { Finish($"FAILED — no {Word} line to run ({(_trams ? "a region's tram lines, or --transit-dir" : "a fixture course, or a loaded line")})"); return; }
            // over the middle of the first line, high: the vehicles spawn round it, 300-1500 m out
            var line = lines[0];
            var mid = line.Route[line.Route.Length / 2];
            _over = _origin.ToWorld(mid);
            _camera.GlobalPosition = _over + Vector3.Up * 120f;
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
        Finish(failure is null ? $"ok ({_arrived} arrivals, worst {_worstLate:F1} s late, none early, none missed)" : "FAILED — " + failure);
    }

    private int _standingFrames;

    private void Finish(string result)
    {
        GD.Print($"[{Tag}] RESULT: {result}");
        GetTree().Quit(result.StartsWith("ok") ? 0 : 1);
        SetProcess(false);
    }
}
