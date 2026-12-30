using System.Diagnostics;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// <c>--airtrafficbusy [dir]</c> (#2645), windowed and offline: what the aircraft of a busy airport cost whoever looks at them, from a
/// gate inside its terminal, from the apron, and along the stands at a run. With <c>--airtraffic 0</c> the same places without them.
/// At each place also with and without in short turns of one game, where whatever else the machine does falls on both. The places are
/// chosen by the airport's network, never by who stands there, so that every launch looks at the same. Then a runway's stop bar, lit
/// and out. Pictures into <c>test_output/airtrafficbusy</c>. <c>--wakingup</c>: the airport's waking up only, a minute or two.
/// <c>--arrive air|road</c>: come from 42 km away instead (AirTrafficBusy.Arrive).
/// </summary>
public partial class AirTrafficBusy : Node
{
    public static bool Requested => CmdArgs.Has("--airtrafficbusy");

    /// <summary>What it may cost, ms: a frame from the apron, and any one frame.</summary>
    private const double Most = 1, MostOnce = 8;

    private readonly Func<FootPlayer?> _local;
    private readonly Func<IWorldGround?> _ground;
    private readonly Camera3D _camera = new() { Fov = 70f, Near = 0.1f, Far = 60_000f };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private string _dir = "";
    private Rid _view;
    private int _over, _overLoading;
    private bool _landed;
    private double _apron = double.NaN;

    public AirTrafficBusy(Func<FootPlayer?> local, Func<IWorldGround?> ground) => (Name, _local, _ground) = ("AirTrafficBusy", local, ground);

    private static void Log(FormattableString s) => GD.Print($"[airtrafficbusy] {FormattableString.Invariant(s)}");

    public override async void _Ready()
    {
        _dir = ProjectSettings.GlobalizePath(CmdArgs.Value("--airtrafficbusy", notFlag: true) ?? "res://test_output/airtrafficbusy");
        Directory.CreateDirectory(_dir);
        AddChild(_camera);
        // from the first frame on: an airport is awake before the player stands
        AirTraffic.CpuNow = Cpu;
        bool ok = false;
        try { ok = await Run(); }
        catch (Exception e) { GD.PushError($"[airtrafficbusy] {e}"); }
        Log($"memory: the graphics card's {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1e6:0} MB, of it buffers {Performance.GetMonitor(Performance.Monitor.RenderBufferMemUsed) / 1e6:0}");
        Log($"RESULT: {(ok ? "ok" : "FAILED")} ({_over} frames over {MostOnce:0} ms of its own, {_overLoading} more before the player was in the world{(double.IsNaN(_apron) ? "" : FormattableString.Invariant($", {_apron:0.00} ms a frame from the apron"))})");
        GetTree().Quit(ok ? 0 : 1);
    }

    private static AirTraffic? Air => AirTraffic.Instance;
    private AirTraffic.Field? _field;
    private AirportSite _site = null!;
    private EnuFrame _plane;

    private async Task<bool> Run()
    {
        double pressed = 0;
        if (!await Until(() => { AirTrafficCheck.OnFoot(_local(), _clock.Elapsed.TotalSeconds, ref pressed); return _local() is { Placed: true }; }, 400)) { Log($"no player"); return false; }
        var me = _local()!;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        _view = GetViewport().GetViewportRid();
        GetTree().PhysicsFrame += () => Lap(0);
        GetTree().ProcessFrame += () => Lap(1);
        RenderingServer.FramePreDraw += () => Lap(2);
        RenderingServer.ViewportSetMeasureRenderTime(_view, true);

        var sites = await AirportSites.LoadAsync(_ground()?.Content);
        if (sites.Count == 0) { Log($"no airport"); return false; }
        _site = sites.MinBy(s => new EnuFrame(new Geodetic(s.Origin.Lat, s.Origin.Lon, 0)).ToLocal(me.Global.Ecef) is var (x, _, z) ? x * x + z * z : 0)!;
        _plane = new EnuFrame(new Geodetic(_site.Origin.Lat, _site.Origin.Lon, double.IsFinite(_site.Origin.H) ? _site.Origin.H : 0));
        var made = await Task.Run(() => SiteFacilities.Of(_site, null));
        if (made == null) { Log($"{_site.Code}: no stands"); return false; }
        if (CmdArgs.Value("--arrive") is { } by) return await Arrive(me, by);
        // the contact stand with the most others round it
        var stands = _site.Stands.Where(s => made.Usable.Contains(s.Id)).ToList();
        var heart = stands.Where(s => s.Kind == StandKind.Contact).DefaultIfEmpty(stands[0]).MaxBy(s => stands.Count(o => o.At.DistanceTo(s.At) < 250))!;
        Go(me, heart.At, 40);
        _camera.MakeCurrent();
        bool stood = await Until(() => AirportTerminals.Instance is { Standing.Count: > 0 }, 240);
        if (Air != null)
        {
            if (!await Until(() => (_field = Air?.Fields.FirstOrDefault(f => f.Code == _site.Code)) is { Epoch: > 0, Craft.Count: > 0 }, 240)) { Log($"no aircraft"); return false; }
            Air.Eye = () => Air?.OriginNow?.ToGlobal(_camera.GlobalPosition);
        }
        Log($"{_site.Code}, stand {heart.Id}, {(Air == null ? "no air traffic" : $"{_field!.Craft.Count} aircraft at {AirTraffic.At(AirTraffic.Clock):HH:mm} UTC")}, terminals {(stood ? AirportTerminals.Instance!.Standing.Count : 0)}, up after {_clock.Elapsed.TotalSeconds:0} s");
        // the first bodies and stairs come within seconds of the aircraft
        if (CmdArgs.Has("--wakingup")) await Seconds(30);
        if (Air != null) Log($"waking up: the longest frame of its own so far {_ownWorst:0.0} ms ({_ownWhat}); {_over} over {MostOnce:0} ms");
        if (CmdArgs.Has("--wakingup")) return _over == 0;

        // everything on the ramp planned (#2818): what is measured is all of it at work
        if (Ramp.AirRamp.Instance is { } ramp)
        {
            bool planned = await Until(() => ramp.Settled, 420);
            Log($"the ramp {(planned ? "is planned" : "IS NOT PLANNED")}: {ramp.Counts}");
            if (!planned) return false;
        }

        // the gate nearest to that stand
        var (building, gate) = stood ? NearGate(World(heart.At)) : (null, null);
        if (building != null && gate != null)
        {
            var door = building.Shape.Plan.Doors[gate.Door];
            float floor = building.Shape.Plan.Levels[door.Level].Y;
            Vector3 P(Vector2 at, float up) => building.ToGlobal(new Vector3(at.X, floor + up, at.Y));
            var side = door.Out.Orthogonal();
            me.PlaceAt(P(door.At - door.Out * 4f, 0.2f), 0f);
            await Until(() => building.Ready(building.ToLocal(me.GlobalPosition), 60), 60);
            await Look("terminal", P(door.At - door.Out * 3.5f + side * 3f, 1.7f), P(door.At + door.Out * 60f, 0f), 60);
        }
        else Log($"no terminal with a gate stands here: from the apron alone");

        Go(me, heart.At, 40);
        var eye = World(Ahead(heart, 75)) + Vector3.Up * 1.7f;
        _apron = await Look("apron", eye, World(heart.At) + Vector3.Up * 4f, 180);
        if (Ramp.AirRamp.Instance is { } busy) Log($"the ramp from the apron: {busy.Counts}");
        await Along(me, heart, stands);
        if (Air != null && !CmdArgs.Has("--nostopbar")) await Bar(me);
        if (Avatar.Fleet.FleetModels.Held() is { Count: > 0 } held) Log($"models made ahead: {held.Count} of type and airline, {held.Mb:0.0} MB");
        if (Air is { } own) Log($"a collection fell into its work {own.Collected.Times} times, {own.Collected.Ms:0} ms in all, the longest {own.Collected.Longest:0.0} ms: not counted as its own; it allocated {own.Allocated / 1024.0 / Math.Max(1, _frames):0.0} kB a frame itself, the main thread {GC.GetAllocatedBytesForCurrentThread() / 1024.0 / Math.Max(1, _frames):0} kB");
        Log($"over {MostOnce:0} ms by the wall with less work of its own: {_waited} of {_frames} frames; half a millisecond of nothing in each frame was: {_idleOver} of {_idles}, the longest {_idleWorst:0.0} ms");
        if (Air is { } air && _field is { } f) Log($"worker: {air.StepMs(f).Step:0.00} ms a step of {0.5 * Math.Max(1, SimClock.Scale):0.0} s, worst {air.StepMs(f).Worst:0.0} ms; {f.Craft.Count} aircraft");
        return _over == 0 && !(_apron > Most);
    }

    // ---- places ------------------------------------------------------------------------------------------

    private static SitePoint Ahead(SiteStand s, double by) => new(s.At.X - Math.Sin(s.Heading * Math.PI / 180) * by, s.At.Y - Math.Cos(s.Heading * Math.PI / 180) * by);

    /// <summary>A place of the airport's plane on this world's ground.</summary>
    private Vector3 World(SitePoint p)
    {
        var at = VehicleManager.Instance!.Origin!.ToWorld(GlobalPos.FromEcef(_plane.ToEcef(p.X, 0, -p.Y)));
        if (_ground()?.TryGetHeight(at, out float h) == true) at.Y = h;
        return at;
    }

    /// <summary>The player behind a stand, clear of its aircraft.</summary>
    private void Go(FootPlayer me, SitePoint at, double beside) => me.PlaceAt(World(new SitePoint(at.X + beside, at.Y)) + Vector3.Up, 0f);

    private static (TerminalBuilding?, TerminalGate?) NearGate(Vector3 to)
    {
        (TerminalBuilding?, TerminalGate?) best = default;
        float least = float.PositiveInfinity;
        foreach (var b in AirportTerminals.Instance!.Standing.Values)
            foreach (var g in b.Shape.Plan.Gates)
            {
                var d = b.Shape.Plan.Doors[g.Door];
                float far = b.ToGlobal(new Vector3(d.At.X, 0, d.At.Y)).DistanceTo(to);
                if (g.Contact && far < least) (best, least) = ((b, g), far);
            }
        return best;
    }

    // ---- frames -------------------------------------------------------------------------------------------

    /// <summary>The main thread's own work so far, ms: on a busy PC a frame's time says what the others did.</summary>
    private static double Cpu() => CpuClock.Us(CpuClock.Now()) / 1000;

    /// <summary>The same half a millisecond of nothing in each frame: how often this machine makes that a long one, whoever does it.</summary>
    private void Idle()
    {
        double c0 = Cpu();
        long t0 = Stopwatch.GetTimestamp();
        while (Cpu() - c0 < 0.6) { }
        double wall = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        _idles++;
        if (wall > MostOnce) _idleOver++;
        _idleWorst = Math.Max(_idleWorst, wall);
    }

    private int _idles, _idleOver, _frames, _waited;
    private double _idleWorst;

    private double _spent, _worked, _paused, _ownWorst;
    private string _ownWhat = "";
    private int _ticks;
    private (int Craft, int Bodies, int Whole) _had;

    /// <summary>This feature's own time on the main thread since the last frame; what it had to do in a long one.</summary>
    private double Own()
    {
        if (Air is not { } air) return 0;
        double wall = air.SpentMs - _spent, own = air.WorkedMs - _worked, paused = GC.GetTotalPauseDuration().TotalMilliseconds;
        (_spent, _worked) = (air.SpentMs, air.WorkedMs);
        _frames++;
        if (wall > MostOnce && own <= MostOnce) _waited++;
        (int Craft, int Bodies, int Whole) has = default;
        if (_field != null) foreach (var c in _field.Craft.Values) { has.Craft++; if (c.Body != null) has.Bodies++; if (c.Drawn?.Rig != null) has.Whole++; }
        if (own > _ownWorst || wall > MostOnce / 2)
        {
            string what = FormattableString.Invariant($"aircraft {_had.Craft} -> {has.Craft}, bodies {_had.Bodies} -> {has.Bodies}, whole models {_had.Whole} -> {has.Whole}, {air.Longest}{air.Ticks - _ticks} ticks; by the wall {wall:0.0} ms, collecting {paused - _paused:0.0} ms");
            if (own > _ownWorst) (_ownWorst, _ownWhat) = (own, what);
            if (wall > MostOnce / 2) Log($"  a frame of {own:0.0} ms of its own at {_clock.Elapsed.TotalSeconds:0.0} s: {what}");
        }
        // behind the loading screen a long frame is nobody's: said, not counted
        _landed |= _local() is { Placed: true };
        if (own > MostOnce) { if (_landed) _over++; else _overLoading++; }
        air.Longest = "";
        _ticks = air.Ticks;
        _paused = paused;
        _had = has;
        return own;
    }

    public override void _Process(double delta)
    {
        _own = Own();
        Idle();
    }
    private double _own;

    private sealed class Frames
    {
        public readonly List<double> Ms = [], Own = [], Gpu = [], Cpu = [];
        public bool Any => Ms.Count > 0;
        private readonly int _gc = GC.CollectionCount(2);
        public string Line()
        {
            Ms.Sort(); Own.Sort(); Gpu.Sort(); Cpu.Sort();
            static double P(List<double> l, double p) => l[Math.Min(l.Count - 1, (int)(l.Count * p))];
            return FormattableString.Invariant($"{Ms.Count} frames: mean {Ms.Average():0.00} ms, median {P(Ms, 0.5):0.00}, 95 % {P(Ms, 0.95):0.00}, 99 % {P(Ms, 0.99):0.00}, worst {Ms[^1]:0.0}; gpu median {P(Gpu, 0.5):0.00}, render cpu {P(Cpu, 0.5):0.00}; its own mean {Own.Average():0.000}, 99 % {P(Own, 0.99):0.00}, worst {Own[^1]:0.0}; {GC.CollectionCount(2) - _gc} full collections");
        }
    }

    private async Task Frame(Frames into)
    {
        long t0 = Stopwatch.GetTimestamp();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        into.Ms.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        into.Own.Add(_own);
        into.Gpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(_view));
        into.Cpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(_view));
    }

    /// <summary>From one place: a picture, 40 s of frames while it looks round, and the turns. What the aircraft cost a frame, ms.</summary>
    private async Task<double> Look(string name, Vector3 eye, Vector3 to, float round)
    {
        _camera.LookAtFromPosition(eye, to);
        await Seconds(25);
        await Picture(name);
        _camera.LookAtFromPosition(eye, to);
        var frames = new Frames();
        var straight = _camera.Basis;
        for (double t0 = _clock.Elapsed.TotalSeconds, t = 0; t < 40; t = _clock.Elapsed.TotalSeconds - t0)
        {
            _camera.Basis = new Basis(Vector3.Up, Mathf.DegToRad(round) * Mathf.Sin((float)t / 40 * Mathf.Tau)) * straight;
            await Frame(frames);
        }
        Log($"{name}: {frames.Line()}");
        _camera.Basis = straight;
        // (what the jet bridges cost, apart: they are the terminal's, not the aircraft's)
        if (AirportTerminals.Instance?.Standing.Values.Sum(b => b.Bridges.All.Count) is > 0 and var bridges) await Turns($"{name}, {bridges} jet bridges", ShowBridges);
        if (Air == null) return double.NaN;
        double all = await Turns(name, Show);
        if (Ramp.AirRamp.Instance != null)
        {
            // its own part of that
            _ramp = true;
            await Turns($"{name}, the ramp alone", Show);
            if (CmdArgs.Has("--rampparts")) foreach (string part in new[] { "people", "plain ones", "plain ones' shadows", "stands" })
            {
                _share = part;
                await Turns($"{name}, the ramp's {part} alone", Show);
            }
            (_ramp, _share) = (false, null);
        }
        return all;
    }

    /// <summary>
    /// The main thread's work since the last lap goes to the physics tick or the frame that began there. A frame that takes long has more ticks:
    /// told apart, what they cost at one tick a frame does not grow with how slow the rest is.
    /// </summary>
    private void Lap(int part)
    {
        double now = Cpu();
        _partMs[_part] += now - _lap;
        _laps[part]++;
        (_lap, _part) = (now, part);
    }

    private double _lap;
    private int _part;
    private readonly double[] _partMs = new double[3];
    private readonly int[] _laps = new int[3];

    /// <summary>The main thread's work so far in turns: of a physics tick, a frame's scripts and its drawing, ms each.</summary>
    private Vector3 Parts()
    {
        double Of(int i) => _partMs[i] / Math.Max(1, _laps[i]);
        return new Vector3((float)Of(0), (float)Of(1), (float)Of(2));
    }

    private static void ShowBridges(bool on)
    {
        foreach (var b in AirportTerminals.Instance!.Standing.Values) (b.Bridges.Visible, b.Bridges.ProcessMode) = (on, on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled);
    }

    /// <summary>With the aircraft (or what else is shown and taken away) and without, 24 frames each, in turns.</summary>
    private async Task<double> Turns(string name, Action<bool> show)
    {
        const int turns = 24, frames = 24;
        var by = new List<double>();
        var gpu = new List<double>();
        var work = new List<Vector3>();
        Vector3 lastWork = default;
        double[] draws = new double[2], triangles = new double[2], middle = new double[2];
        var ms = new List<double>();
        var g = new List<double>();
        double lastMs = 0, lastGpu = 0;
        for (int turn = 0; turn < turns * 2; turn++)
        {
            int without = turn % 2;
            show(without == 0);
            for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ms.Clear(); g.Clear();
            Array.Clear(_partMs);
            Array.Clear(_laps);
            for (int i = 0; i < frames; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ms.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                g.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(_view));
            }
            var worked = Parts();
            if (without == 1) work.Add(lastWork - worked);
            lastWork = worked;
            draws[without] += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame) / turns;
            triangles[without] += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / turns;
            ms.Sort(); g.Sort();
            middle[without] += ms[frames / 2] / turns;
            if (without == 1) { by.Add(lastMs - ms[frames / 2]); gpu.Add(lastGpu - g[frames / 2]); }
            (lastMs, lastGpu) = (ms[frames / 2], g[frames / 2]);
        }
        show(true);
        by.Sort(); gpu.Sort();
        double Mid(Func<Vector3, float> of, double p) => work.Select(of).Order().ElementAt((int)(turns * p));
        static float All(Vector3 w) => w.X + w.Y + w.Z;
        double cost = Mid(All, 0.5);
        Log($"{name}, in turns, the main thread's work: {cost:0.00} ms for a frame with one physics tick (quarters {Mid(All, 0.25):0.00} to {Mid(All, 0.75):0.00}): the tick {Mid(w => w.X, 0.5):0.00}, scripts {Mid(w => w.Y, 0.5):0.00}, drawing {Mid(w => w.Z, 0.5):0.00}");
        Log($"{name}, in turns: with {middle[0]:0.00} ms, without {middle[1]:0.00}; by the wall {by[turns / 2]:0.00} ms a frame (quarters {by[turns / 4]:0.00} to {by[turns * 3 / 4]:0.00}), gpu {gpu[turns / 2]:0.00}; {draws[0] - draws[1]:0} draw calls of {draws[0]:0}, {(triangles[0] - triangles[1]) / 1000:0}k triangles of {triangles[0] / 1000:0}k; bodies {_had.Bodies}, whole {_had.Whole}");
        return cost;
    }

    private bool _ramp;
    private string? _share;

    /// <summary>All of it away, and back: drawn aircraft, those to walk into, their stairs, and the work.</summary>
    private void Show(bool on)
    {
        if (_share != null) { Ramp.AirRamp.Instance?.Without(_share, !on); return; }
        Ramp.AirRamp.Instance?.Away(!on);
        if (_ramp) return;
        var mode = on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        Air!.ProcessMode = mode;
        foreach (var c in _field!.Craft.Values)
        {
            if (!on && c.Drawn is { } d) (d.Seen, c.RestsOn) = (false, -1);
            if (c.Body is { } b && IsInstanceValid(b)) (b.Visible, b.ProcessMode) = (on, mode);
        }
        foreach (var n in VehicleManager.Instance!.GetChildren())
            if (n is VehicleBody v && v.Name.ToString().StartsWith(AirTraffic.StairsPrefix, StringComparison.Ordinal)) (v.Visible, v.ProcessMode) = (on, mode);
    }

    /// <summary>Past the stands at a run: aircraft come near and go, the whole models and those to walk into with them.</summary>
    private async Task Along(FootPlayer me, SiteStand heart, List<SiteStand> stands)
    {
        // from stand to stand, the nearest next, 45 m out from each
        var way = new List<SitePoint> { Ahead(heart, 62) };
        var left = stands.Where(s => s != heart).ToList();
        while (left.Count > 0 && way.Count < 14)
        {
            var next = left.MinBy(s => Ahead(s, 62).DistanceTo(way[^1]))!;
            left.Remove(next);
            if (Ahead(next, 62).DistanceTo(way[^1]) > 20) way.Add(Ahead(next, 62));
        }
        var frames = new Frames();
        double gone = 0;
        for (int i = 1; i < way.Count; i++)
        {
            double len = way[i].DistanceTo(way[i - 1]), at = 0;
            while (at < len)
            {
                double k = at / len;
                var here = World(new SitePoint(way[i - 1].X + (way[i].X - way[i - 1].X) * k, way[i - 1].Y + (way[i].Y - way[i - 1].Y) * k));
                me.GlobalPosition = here + Vector3.Up * 0.1f;
                var to = World(way[i]) - here;
                if (to.Length() > 1) _camera.LookAtFromPosition(here + Vector3.Up * 1.7f, here + Vector3.Up * 1.7f + new Vector3(to.X, 0, to.Z).Normalized().Rotated(Vector3.Up, 0.5f));
                long t0 = Stopwatch.GetTimestamp();
                await Frame(frames);
                double step = Math.Min(Stopwatch.GetElapsedTime(t0).TotalSeconds, 0.1) * 8;
                at += step;
                gone += step;
            }
        }
        Log($"along {way.Count} stands, {gone:0} m at 8 m/s: {frames.Line()}");
    }

    // ---- a stop bar ---------------------------------------------------------------------------------------

    /// <summary>At the bar the next aircraft comes to: lit while it waits, out when it may pass.</summary>
    private async Task Bar(FootPlayer me)
    {
        if (AirfieldLook.Instance?.For(_site.Code)?.Made.Plan.StopBars is not { Count: > 0 } bars) { Log($"no stop bars here"); return; }
        double Wheelbase(AirTraffic.Craft c) => c.Frame.Wheelbase;
        int Before(AirTraffic.Craft c, AircraftSample s) => (s.Look & TrafficLook.Airborne) != 0 || (s.Look & TrafficLook.Engines) == 0 ? -1
            : AirfieldMap.BarAhead(bars, new SitePoint(s.X + Math.Sin(s.Heading) * Wheelbase(c), s.Y + Math.Cos(s.Heading) * Wheelbase(c)), s.Heading);
        Speed(8);
        int bar = -1;
        // which one is used now
        await Until(() => _field!.Craft.Values.Any(c => c.Track.Any && (bar = Before(c, c.Track.At(AirTraffic.Clock))) >= 0), 600);
        if (bar < 0) { Log($"nobody came to a stop bar"); return; }
        Speed(1);
        var b = bars[bar];
        var u = SitePoint.Dir(b.Heading);
        SitePoint Off(double along, double left) => new(b.At.X + u.X * along - u.Y * left, b.At.Y + u.Y * along + u.X * left);
        me.PlaceAt(World(Off(-12, 48)) + Vector3.Up, 0f);
        await Seconds(15);
        void Aim() => _camera.LookAtFromPosition(World(Off(-16, 34)) + Vector3.Up * 5f, World(Off(-2, 0)) + Vector3.Up * 1.2f);
        Aim();
        _camera.Fov = 50f;
        bool lit = false, gone = false;
        AirTraffic.Craft? on = null;
        for (double t0 = _clock.Elapsed.TotalSeconds; _clock.Elapsed.TotalSeconds < t0 + 900 && !gone;)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Aim();
            double now = AirTraffic.Clock;
            on = _field!.Craft.Values.FirstOrDefault(c => c.Track.Any && Before(c, c.Track.At(now)) == bar);
            if (on == null) { Speed(6); lit = false; continue; }
            Speed(1);
            var s = on.Track.At(now);
            bool may = (s.Look & TrafficLook.Leave) != 0;
            double to = Math.Sqrt((s.X - b.At.X) * (s.X - b.At.X) + (s.Y - b.At.Y) * (s.Y - b.At.Y));
            if (!may && !lit && to < 45) { await Seconds(0.6); await Picture("stopbar-lit"); lit = true; Log($"{on.Card.Callsign} before the bar for {b.Runway}, {s.Speed:0.0} m/s: lit"); }
            if (may && to < 42) { await Seconds(0.6); await Picture("stopbar-out"); gone = true; Log($"{on.Card.Callsign} may pass: out{(lit ? "" : " (never held there)")}"); }
        }
        _camera.Fov = 70f;
        Speed(1);
    }

    private static void Speed(double x)
    {
        if (Math.Abs(SimClock.Scale - x) > 1e-6 && !SimClock.HasPending) SimClock.Schedule(x, ClockSync.ServerNow);
    }

    // ---- waiting ------------------------------------------------------------------------------------------

    private async Task Picture(string name)
    {
        foreach (var layer in GetTree().Root.FindChildren("*", nameof(CanvasLayer), true, false).OfType<CanvasLayer>()) layer.Visible = false;
        for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{_dir}/{name}.png");
        await Seconds(1);
    }

    private async Task Seconds(double s)
    {
        for (double t0 = _clock.Elapsed.TotalSeconds; _clock.Elapsed.TotalSeconds < t0 + s;) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task<bool> Until(Func<bool> done, double most)
    {
        for (double t0 = _clock.Elapsed.TotalSeconds; _clock.Elapsed.TotalSeconds < t0 + most;)
        {
            if (done()) return true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return done();
    }
}
