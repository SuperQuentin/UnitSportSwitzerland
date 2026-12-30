using System.Diagnostics;
using System.Globalization;
using Godot;
using UnitSport.Core;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// <c>--terminalcheck [outline.txt | random:SEED]</c> (#2579, <c>--world flat</c>): a terminal built in place on flat
/// ground, its sections following the walker, and a body of a person's size walked through its collision along the plan's
/// own way: from the street to a gate, and from a gate back to the street. <c>--terminalshots DIR</c> takes pictures
/// instead: outside, the halls, security, a gate, the reclaim. <c>--terminalfloor ICAO</c> gives it that airport's floors (<see cref="Interiors.HallFloor"/>). <c>--terminalperf</c> (windowed) measures the same places, with
/// and without the terminal, a flight along the way to the last gate, and memory. Prints a RESULT line.
/// </summary>
public partial class TerminalWalkCheck : Node3D
{
    public static bool Requested => CmdArgs.Has("--terminalcheck") || CmdArgs.Has("--terminalshots") || CmdArgs.Has("--terminalperf");

    private const float Speed = 6;
    private TerminalPlan _plan = null!;
    private TerminalBuilding _building = null!;
    private CharacterBody3D _walker = null!;
    private Camera3D? _camera;
    private readonly Queue<(string Name, List<Vector3> Way, bool Back)> _ways = new();
    private (string Name, List<Vector3> Way, bool Back)? _on;
    private int _at, _failures;
    private double _stuck, _time, _carried;
    private float _best;
    private readonly List<(string Name, Vector3 From, Vector3 To)> _shots = [];
    private string _dir = "";
    private int _settle;

    public override void _Ready()
    {
        string what = CmdArgs.Value("--terminalcheck", notFlag: true) ?? "tests/UnitSportSwitzerland.Tests/fixtures/airports/yxu.txt";
        var input = what.StartsWith("random:", StringComparison.Ordinal)
            ? TerminalSamples.Random(int.Parse(what[7..], CultureInfo.InvariantCulture))
            : TerminalSamples.Read(ProjectSettings.GlobalizePath("res://" + what));
        var clock = Stopwatch.StartNew();
        if (TerminalPlanner.Plan(input, out string why) is not { } plan) { GD.Print($"[terminal] RESULT: FAILED (no plan: {why})"); GetTree().Quit(1); return; }
        _plan = plan;
        long planned = clock.ElapsedMilliseconds;
        var (shape, shell) = TerminalBuilding.Prepare(plan);
        GD.Print($"[terminal] {plan.Key}: planned in {planned} ms, shell in {clock.ElapsedMilliseconds - planned} ms, {shape.Tiles.Count} sections, {shell.Outside.Vertices.Length / 3} triangles outside");
        if (CmdArgs.Has("--terminalperf")) _before = Memory();
        _building = TerminalBuilding.Create(shape, shell);
        _building.Floor = Interiors.HallFloor.Of(CmdArgs.Value("--terminalfloor", notFlag: true));
        _building.Position = new Vector3(0, 0.03f, 0);
        AddChild(_building);
        if (CmdArgs.Value("--terminalshots", notFlag: true) is { } dir) { Shots(dir); return; }
        if (CmdArgs.Has("--terminalperf")) { Shots(""); Measure(); return; }
        Surfaces(shape, shell);
        _walker = new CharacterBody3D { Name = "Walker", FloorSnapLength = 0.35f, FloorMaxAngle = Mathf.DegToRad(50) };
        _walker.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.3f, Height = 1.75f }, Position = new Vector3(0, 0.9f, 0) });
        AddChild(_walker);
        _building.Eyes = l => l.Add(_walker.GlobalPosition);
        Ways();
    }

    private Vector3 At(int level, Vector2 p, float up = 0) => _building.Position + new Vector3(p.X, _plan.Levels[level].Y + up, p.Y);

    /// <summary>
    /// What every face says it is made of (#3467): inside one of <see cref="Interiors.HallSurface"/>, nothing, or light and glass; outside nothing,
    /// where the figures' material would read it as a finish. A shade made with <c>Color * float</c> is what this finds.
    /// </summary>
    private void Surfaces(TerminalShape shape, Interiors.InteriorMeshBuilder.TerminalShellMesh shell)
    {
        var seen = new HashSet<Interiors.HallSurface>();
        var stray = new Dictionary<string, int>();
        void Count(string what, float alpha) { string k = FormattableString.Invariant($"{what} alpha {alpha:F3}"); stray[k] = stray.GetValueOrDefault(k) + 1; }
        void Inside(string what, IEnumerable<Color> colours)
        {
            foreach (var c in colours)
            {
                if (c.A < 0.5f) continue;
                var s = Interiors.HallSurfaces.Of(c);
                if (s == Interiors.HallSurface.None && c.A != 1) Count(what, c.A);
                seen.Add(s);
            }
        }
        void Outside(string what, IEnumerable<Color> colours) { foreach (var c in colours) if (c.A != 1) Count(what, c.A); }
        foreach (var tile in shape.Tiles)
        {
            var mesh = Interiors.InteriorMeshBuilder.TerminalSection(shape, tile);
            Inside("section", mesh.Inside.Colors);
            foreach (var step in mesh.Steps) Inside("steps", step.Mesh.Colors);
        }
        var (cabin, _, leaf) = Interiors.InteriorMeshBuilder.TerminalLift(2.4f, 2.4f);
        Inside("lift", cabin.Colors.Concat(leaf.Colors));
        Outside("shell", shell.Outside.Colors);
        foreach (var part in new[] { Interiors.InteriorMeshBuilder.BridgeTunnel(0, 2, 12), Interiors.InteriorMeshBuilder.BridgeRoom(), Interiors.InteriorMeshBuilder.BridgeCab(), Interiors.InteriorMeshBuilder.BridgeShutter(), Interiors.InteriorMeshBuilder.BridgeFlap() })
        {
            Outside("bridge outside", part.Outside.Colors);
            Inside("bridge inside", part.Inside.Colors);
        }
        foreach (var (k, n) in stray) GD.Print($"[terminal] {k}: {n} corners say no surface");
        if (stray.Count > 0) _failures++;
        GD.Print($"[terminal] surfaces: {string.Join(", ", seen.Order())}{(stray.Count == 0 ? "" : " (FAILED)")}");
    }

    private void Ways()
    {
        // on foot: the lifts' cabins are not driven here
        var plan = _plan;
        var walk = new TerminalWalk(plan, lifts: false);
        static Vector2 In(TerminalDoor d) => d.At - d.Out * 1.1f;
        // (a satellite has no street: its passengers come up from under the apron)
        var street = plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Ref == "link").ToList();
        // the first and the last gate of each side of the border, there and back
        foreach (var side in plan.Gates.GroupBy(g => g.Side))
            foreach (var g in new[] { side.First(), side.Last() }.Distinct())
            {
                var gate = plan.Doors[g.Door];
                foreach (bool back in new[] { false, true })
                {
                    List<(int Level, Vector2 At)>? way = null;
                    foreach (var e in street)
                    {
                        var from = back ? walk.From(gate.Level, In(gate)) : walk.From(e.Level, In(e));
                        var p = back ? from.Path(e.Level, In(e)) : from.Path(gate.Level, In(gate));
                        if (p.Count > 1 && (way == null || p.Count < way.Count)) way = p;
                    }
                    string name = back ? $"gate {g.Ref} to the street" : $"street to gate {g.Ref}";
                    if (way == null) { Fail($"{name}: no way in the plan"); continue; }
                    _ways.Enqueue((name, AirportTerminals.Points(plan, way).ConvertAll(p => _building.Position + p), back));
                }
            }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_walker == null) return;
        if (_on == null)
        {
            if (!_ways.TryDequeue(out var next)) { if (!Ride(delta)) Done(); return; }
            _on = next;
            (_at, _stuck, _time, _carried, _best) = (1, 0, 0, 0, float.MaxValue);
            // no flight here: a bridge's landing has its doors as passengers get off, or as they board (#3327)
            foreach (var l in _building.Bridges.Landings) { l.Told = new People.LandingDoors(!next.Back, next.Back); l.Lets(_walker, next.Back); }
            _walker.GlobalPosition = next.Way[0] + Vector3.Up * 0.05f;
            _walker.Velocity = Vector3.Zero;
        }
        // the sections round the walker first
        if (!_building.Ready(_building.ToLocal(_walker.GlobalPosition), 40)) return;
        var way = _on.Value.Way;
        _time += delta;
        var to = way[_at] - _walker.GlobalPosition;
        float flat = new Vector2(to.X, to.Z).Length();
        if (flat < 0.35f && Math.Abs(to.Y) < 0.8f)
        {
            _best = float.MaxValue;
            _stuck = 0;
            if (++_at < way.Count) return;
            float length = 0;
            for (int i = 1; i < way.Count; i++) length += way[i].DistanceTo(way[i - 1]);
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"[terminal] ok   {_on.Value.Name}: {length:F0} m in {_time:F0} s{(_carried > 1 ? $", carried {_carried:F0} m by escalators" : "")}"));
            _on = null;
            return;
        }
        _stuck += delta;
        if (flat < _best - 0.1f) (_best, _stuck) = (flat, 0);
        if (_stuck > 3)
        {
            var p = _building.ToLocal(_walker.GlobalPosition);
            var hit = _walker.GetSlideCollisionCount() > 0 ? (_walker.GetSlideCollision(0).GetCollider() as Node)?.GetPath().ToString() : "nothing";
            Fail(string.Create(CultureInfo.InvariantCulture, $"{_on.Value.Name}: stuck at {p.X:F1}, {p.Y:F1}, {p.Z:F1}, {flat:F1} m from point {_at} of {way.Count} ({way[_at].X:F1}, {way[_at].Y:F1}, {way[_at].Z:F1}), against {hit}"));
            _on = null;
            return;
        }
        var go = flat > 1e-3f ? new Vector2(to.X, to.Z) / flat * Math.Min(Speed, flat / (float)delta) : Vector2.Zero;
        _walker.Velocity = new Vector3(go.X, _walker.IsOnFloor() ? -0.5f : _walker.Velocity.Y - 9.81f * (float)delta, go.Y);
        _walker.MoveAndSlide();
        _carried += _walker.GetPlatformVelocity().Length() * delta;
        if (_walker.GlobalPosition.Y < -3) { Fail($"{_on.Value.Name}: fell through the floor"); _on = null; }
    }

    private double _ride = -1;
    private bool _in;

    /// <summary>Up the first lift: in when its doors open, out on the other floor. False when it is over.</summary>
    private bool Ride(double delta)
    {
        if (_building.Lifts.Count == 0 || _ride > 90) return false;
        var lift = _building.Lifts[0];
        var link = _plan.Links.First(l => l.Kind == LinkKind.Lift);
        var walker = _walker.GlobalPosition;
        if (_ride < 0) { _ride = 0; _walker.GlobalPosition = At(link.LowerLevel, link.Frame.Out(new Vector2(0, -0.9f)), 0.05f); _walker.Velocity = Vector3.Zero; return true; }
        if (!_building.Ready(_building.ToLocal(walker), 30)) return true;
        _ride += delta;
        var at = link.Frame.In(new Vector2(walker.X, walker.Z) - new Vector2(_building.Position.X, _building.Position.Z));
        float over = walker.Y - _building.Position.Y - _plan.Levels[link.LowerLevel].Y;
        bool top = lift.Y > link.Rise - 0.01f;
        float want = !_in ? lift.Open > 0.9f && lift.Y < 0.01f || at.Y > 0.1f ? 1.3f : -0.9f : top && lift.Open > 0.9f || over > link.Rise - 0.1f && at.Y < 0.9f ? -1.5f : 1.3f;
        if (!_in && at.Y > 1.2f) _in = true;
        float go = Math.Clamp((want - at.Y) * 4, -1.6f, 1.6f);
        var v = link.Frame.AxisZ * go;
        _walker.Velocity = new Vector3(v.X, _walker.IsOnFloor() ? -0.5f : _walker.Velocity.Y - 9.81f * (float)delta, v.Y);
        _walker.MoveAndSlide();
        if (_in && over > link.Rise - 0.15f && at.Y < -1.2f) { GD.Print(string.Create(CultureInfo.InvariantCulture, $"[terminal] ok   up a lift, {link.Rise:F1} m in {_ride:F0} s")); return false; }
        if (_ride > 90) Fail(string.Create(CultureInfo.InvariantCulture, $"the lift: the walker is {over:F1} m up, {at.Y:F1} m in, the cabin at {lift.Y:F1}, open {lift.Open:F1}"));
        return true;
    }

    private void Fail(string what) { _failures++; GD.Print($"[terminal] FAIL {what}"); }

    private void Done()
    {
        GD.Print($"[terminal] RESULT: {(_failures == 0 ? "ok" : $"FAILED ({_failures})")}");
        SetPhysicsProcess(false);
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    // ---- pictures ------------------------------------------------------------------------------------------------------------

    private void Shots(string dir)
    {
        _dir = dir;
        if (dir != "") Directory.CreateDirectory(dir);
        _camera = new Camera3D { Fov = 70, Far = 4000, Current = true };
        AddChild(_camera);
        void Look(string name, int level, Vector2 from, Vector2 to, float eye = 1.7f, float aim = 1.7f) => _shots.Add((name, At(level, from, eye), At(level, to, aim)));
        var door = _plan.Doors.First(d => d.Kind == DoorKind.Entrance || d.Ref == "link");
        var c = (_plan.Outline.Min + _plan.Outline.Max) / 2;
        Look("street", 0, door.At + door.Out * 60 + new Vector2(25, 0), door.At, 14, 3);
        Look("above", 0, c + door.Out * 150 + new Vector2(90, 0), c, 110, 0);
        Look("apron", 0, c - door.Out * 150 + new Vector2(-60, 0), c, 18, 4);
        Look("entrance", door.Level, door.At - door.Out * 2.5f, door.At - door.Out * 30);
        foreach (var kind in new[] { ZoneKind.CheckIn, ZoneKind.Security, ZoneKind.Circulation, ZoneKind.Reclaim, ZoneKind.ArrivalsHall, ZoneKind.Pier, ZoneKind.PassportOut, ZoneKind.Observation, ZoneKind.BaggageHall })
            if (_plan.Zones.FirstOrDefault(z => z.Kind == kind && z.IsHall) is { } z)
            {
                var b = z.Pieces.MaxBy(p => p.Area)!;
                var (lo, hi) = (b.Min + (b.Max - b.Min) * 0.12f, b.Min + (b.Max - b.Min) * 0.8f);
                // (a piece's box is not all inside it)
                for (float t = 0; t < 0.9f && !Clear(z.Level, lo, z.Id); t += 0.05f) lo = b.Min + (b.Max - b.Min) * (0.12f + t);
                Look(kind.ToString().ToLowerInvariant(), z.Level, lo, hi, 2.2f, 1.6f);
            }
        if (_plan.Links.FirstOrDefault(l => l.Kind == LinkKind.EscalatorUp) is { } e) Look("escalator", e.LowerLevel, e.Frame.Out(new Vector2(3, -7)), e.Frame.Out(new Vector2(0, e.Run / 2)), 1.8f, 2.4f);
        if (_plan.Links.FirstOrDefault(l => l.Kind == LinkKind.Lift) is { } lf) Look("lift", lf.LowerLevel, lf.Frame.Out(new Vector2(2, -5)), lf.Frame.Out(new Vector2(0, 1)), 1.8f, 1.8f);
        if (_plan.Links.FirstOrDefault(l => l.Kind == LinkKind.Travelator) is { } tr) Look("travelator", tr.LowerLevel, tr.Frame.Out(new Vector2(-2.5f, -5)), tr.Frame.Out(new Vector2(1, 14)), 2.4f, 1f);
        foreach (var kind in new[] { ZoneKind.Shop, ZoneKind.Food, ZoneKind.Toilets })
            if (_plan.Zones.FirstOrDefault(z => z.Kind == kind && !z.IsHall && z.Level <= 1) is { } z && _plan.Doors.FirstOrDefault(d => d.From == z.Id || d.To == z.Id) is { } d)
            {
                var o = z.Frame.Out(z.Room!.Value.Center);
                Look(kind.ToString().ToLowerInvariant(), z.Level, d.At + (d.At - o).Normalized() * 6, o);
            }
        foreach (var g in new[] { _plan.Gates[0], _plan.Gates[^1] }.Distinct())
        {
            var d = _plan.Doors[g.Door];
            float back = 9, off = 3;
            while (back > 3 && !Clear(d.Level, d.At - d.Out * back + new Vector2(-d.Out.Y, d.Out.X) * off, -1)) (back, off) = (back - 1, off * 0.85f);
            Look($"gate{g.Ref}", d.Level, d.At - d.Out * back + new Vector2(-d.Out.Y, d.Out.X) * off, d.At + d.Out * 5);
        }
        _camera.GlobalPosition = _shots[0].From;

        // open floor for a metre round, of one hall or of any
        bool Clear(int level, Vector2 at, int hall)
        {
            for (int i = 0; i < 8; i++)
            {
                var p = at + Vector2.Right.Rotated(i * MathF.Tau / 8);
                int zone = _plan.ZoneAt(level, p, patches: false);
                if (zone < 0 || !_plan.Zones[zone].IsHall || hall >= 0 && zone != hall) return false;
            }
            return true;
        }
    }

    // ---- what it costs -------------------------------------------------------------------------------------------------------

    private (double Native, double Video, double Managed) _before;

    private static (double Native, double Video, double Managed) Memory() =>
        (OS.GetStaticMemoryUsage() / 1e6, Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1e6, GC.GetTotalMemory(true) / 1e6);

    /// <summary>The graphics pipelines made so far, whatever for.</summary>
    private static double Pipelines() => Performance.GetMonitor(Performance.Monitor.PipelineCompilationsCanvas) + Performance.GetMonitor(Performance.Monitor.PipelineCompilationsMesh)
        + Performance.GetMonitor(Performance.Monitor.PipelineCompilationsSurface) + Performance.GetMonitor(Performance.Monitor.PipelineCompilationsDraw) + Performance.GetMonitor(Performance.Monitor.PipelineCompilationsSpecialization);

    private async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    private async void Measure()
    {
        AddChild(new StallWatch());   // says what a frame over a second waited for
        if (CmdArgs.Value("--terminalperf", notFlag: true) == "run") _shots.RemoveRange(1, _shots.Count - 1);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var view = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        async Task<(double Frame, double Gpu, double Draws)> Sample(int n)
        {
            await Frames(20);
            var ms = new List<double>();
            double gpu = 0, draws = 0;
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                clock.Restart();
                await Frames(1);
                ms.Add(clock.Elapsed.TotalMilliseconds);
                gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(view) / n;
                draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame) / n;
            }
            ms.Sort();
            return (ms[n / 2], gpu, draws);
        }
        foreach (var (name, from, to) in _shots)
        {
            _camera!.LookAtFromPosition(from, to);
            for (int i = 0; i < 2000 && !_building.Ready(_building.ToLocal(from), 160); i++) await Frames(1);
            var with = await Sample(150);
            _building.Visible = false;
            var without = await Sample(80);
            _building.Visible = true;
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"[terminal] {name,-14} frame {with.Frame:F2} ms ({without.Frame:F2} without it), GPU {with.Gpu:F2} ({without.Gpu:F2}), {with.Draws:F0} draws ({without.Draws:F0})"));
        }
        // along the way to the last gate at a run: sections come and go
        var plan = _plan;
        var entrance = plan.Doors.First(d => d.Kind == DoorKind.Entrance || d.Ref == "link");
        // twice at least: what only the first run has is paid once (a pipeline made, a section never yet seen)
        for (int pass = 1; pass <= (CmdArgs.Int("--terminalpasses") ?? 2); pass++)
        if (AirportTerminals.TripToGate(plan, entrance.At, plan.Gates.Count - 1) is { } trip)
        {
            var ms = new List<double>();
            // what the slowest frames had to do: pieces of sections, or a collection of garbage
            var slow = new List<(double Ms, int Frame, int Pieces, int Collections, double Made)>();
            _building.WorstPiece = 0;
            var clock = Stopwatch.StartNew();
            for (int i = 1; i < trip.In.Count; i++)
            {
                var (a, b) = (_building.ToGlobal(trip.In[i - 1]) + Vector3.Up * 1.7f, _building.ToGlobal(trip.In[i]) + Vector3.Up * 1.7f);
                float length = a.DistanceTo(b);
                for (float s = 0; s < length;)
                {
                    var (pieces, collections, made) = (_building.Pieces, GC.CollectionCount(0), Pipelines());
                    var (cpu, paused) = (StallWatch.ThreadCpuUs(), GC.GetTotalPauseDuration());
                    clock.Restart();
                    _camera!.GlobalPosition = a.Lerp(b, s / length);
                    var ahead = (b - a) with { Y = 0 };
                    if (ahead.Length() > 0.1f) _camera.LookAt(_camera.GlobalPosition + ahead);
                    await Frames(1);
                    double t = clock.Elapsed.TotalMilliseconds;
                    ms.Add(t);
                    // a long frame's own line: whether the main thread worked or waited, and how much of it was the building's
                    if (t > 250) GD.Print(string.Create(CultureInfo.InvariantCulture, $"[terminal] a frame of {t:F0} ms at {ms.Count} of run {pass}: the building's step {_building.StepMs:F1} ms, {_building.Pieces - pieces} pieces; the main thread on the CPU {(StallWatch.ThreadCpuUs() - cpu) / 1000.0:F0} ms, stopped for garbage {(GC.GetTotalPauseDuration() - paused).TotalMilliseconds:F0} ms"));
                    if (t > 8) slow.Add((t, ms.Count, _building.Pieces - pieces, GC.CollectionCount(0) - collections, Pipelines() - made));
                    s += (float)Math.Min(t / 1000, 0.1) * 6;
                }
            }
            ms.Sort();
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"[terminal] run {pass} to gate {trip.Gate}: {ms.Count} frames, median {ms[ms.Count / 2]:F2} ms, 99 % under {ms[ms.Count * 99 / 100]:F1} ms, worst {ms[^1]:F1} ms; the longest piece of a section {_building.WorstPiece:F1} ms"));
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"[terminal] {slow.Count} frames over 8 ms, {slow.Count(s => s.Pieces > 0)} of them with a piece of a section, {slow.Count(s => s.Collections > 0)} with a garbage collection; the slowest: {string.Join(", ", slow.OrderByDescending(s => s.Ms).Take(8).Select(s => FormattableString.Invariant($"{s.Ms:F0} ms (frame {s.Frame}, {s.Pieces} pieces, {s.Collections} collections, {s.Made:F0} pipelines)")))}"));
        }
        var after = Memory();
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[terminal] memory for {plan.Outline.Area:F0} m2: native +{after.Native - _before.Native:F0} MB, video +{after.Video - _before.Video:F0} MB, managed +{after.Managed - _before.Managed:F0} MB"));
        GD.Print("[terminal] RESULT: ok");
        GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        if (_dir == "" || _camera == null) return;
        if (_shots.Count == 0) { GD.Print("[terminal] RESULT: ok"); SetProcess(false); GetTree().Quit(); return; }
        var (name, from, to) = _shots[0];
        if (_camera.GlobalPosition != from || _settle == 0) { _camera.LookAtFromPosition(from, to); _settle = 1; return; }
        if (!_building.Ready(_building.ToLocal(from), 120)) { _settle = 1; return; }
        if (++_settle < 8) return;
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_dir, $"{_plan.Key}-{name}.png"));
        _shots.RemoveAt(0);
        _settle = 0;
    }
}
