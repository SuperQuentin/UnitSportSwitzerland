using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What the lifts stand on near an eye (#3383, R3): each line's two stations (<see cref="LiftStationParts"/>), its pylons
/// (<see cref="LiftPylon"/>), the cables hanging between them and the turning bull wheels, solid where a body may meet them.
/// Pieces are worked out and meshed on a thread of their own, and one a frame is put in place; past <see cref="NearM"/> the tiles' own baked cable is drawn (<c>world_lifts_near</c>). On a
/// server only what its bots can touch, undrawn. Its children hold world positions and are moved with the origin.
/// </summary>
public partial class LiftWorks : Node3D, IOriginContainer
{
    /// <summary>Drawn within the first of an eye and let go past the second, m.</summary>
    public const float NearM = 1200, DropM = 1450;
    /// <summary>What is thinner than a hand is not drawn further than this, m.</summary>
    private const float DetailM = 260;
    /// <summary>Bodies alone (a server): what is within this of a bot, m.</summary>
    private const float SolidM = 200;
    /// <summary>The terrain under a piece moved by more than this since it was built: it is built again, m.</summary>
    private const float Moved = 0.25f;
    /// <summary>The main thread's part of building stops for this frame past this, ms.</summary>
    private const double FrameMs = 1;
    /// <summary>Pieces under way at once: one waits for its thread or the next frame while another is put in place.</summary>
    private const int AtOnce = 4;
    private static readonly StringName NearGlobal = "world_lifts_near";

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly Action<List<Vector3>> _eyes;
    private readonly bool _solidOnly;
    private readonly ShaderMaterial? _material, _rope;
    private readonly Dictionary<long, Works> _works = new();
    private readonly List<Vector3> _at = new();
    private readonly List<long> _gone = new();
    private readonly HashSet<long> _want = new();
    private double _wait;
    private int _version;
    /// <summary><c>--no-liftworks blink</c>: there every other half second, so that one <c>--perflog</c> has both, whatever else the machine does.</summary>
    private static readonly bool Blink = CmdArgs.Value("--no-liftworks") == "blink";
    private int _clocked, _buildFrames, _built;
    private double _clockedMs, _clockedWorst, _buildMs, _buildWorst;
    /// <summary>Something may be left to begin; otherwise nothing is asked again before the next poll.</summary>
    private bool _building;
    /// <summary>Polled: what is left to build is put in order in the next frame, the poll being a frame's work of its own.</summary>
    private bool _order;
    /// <summary>In the order of their <see cref="Job.Key"/>.</summary>
    private readonly List<Job> _jobs = new();
    /// <summary>What is missing or stale, as of the last poll, in the order to build it in (<see cref="LiftBuildQueue"/>).</summary>
    private readonly List<(double Key, Works Of, Piece? Piece)> _next = new();
    /// <summary>A station somebody is at may be left to begin.</summary>
    private bool _urgent;
    private volatile bool _left;

    /// <summary>One thread, below the game's priority: a line's own lazy values are then never worked out twice at once.</summary>
    private static readonly Lazy<BuildScheduler> Worker = new(() => new BuildScheduler(1));

    /// <summary>A piece on its way (or, without one, the line's cable): what the main thread does of it, a small step at a time, and what it waits for.</summary>
    private sealed class Job
    {
        public required Works Of;
        public required Piece? Piece;
        /// <summary>Its place in the queue (<see cref="LiftBuildQueue.Key"/>).</summary>
        public double Key;
        /// <summary>The world's frame it is made in: moved, it is begun again.</summary>
        public required OriginFrame Frame;
        public required IEnumerator<Task?> Steps;
        public Task? Wait;
        public int Step;
        /// <summary>What the last step did, for the blinking run.</summary>
        public string Did = "";
        /// <summary>What to put in place, once done; null: nothing stands here.</summary>
        public Node3D? Node;
        public MeshInstance3D? Wheel;
        /// <summary>The terrain under it when it was asked, above its own height, m.</summary>
        public float Ground;
    }

    /// <summary>This client's.</summary>
    public static LiftWorks? Instance { get; private set; }

    /// <summary>One piece: a station (0 the bottom's, 1 the top's) or a pylon (2 and on), and the terrain it was built for.</summary>
    private sealed class Piece
    {
        public required int Index;
        /// <summary>Metres up the line, and where that is on the map.</summary>
        public required float S;
        public required (double E, double N) Map;
        public Node3D? Node;
        /// <summary>The terrain under it when it was built, above its own height, m.</summary>
        public float Ground;
        public bool Stale = true;
        /// <summary>From the nearest eye at the last poll, m, and whether no station is nearer to one of them.</summary>
        public double Away;
        public bool Nearest;
        /// <summary>Its terrain was not loaded when it was last asked: not again before the next poll.</summary>
        public bool NoGround;
    }

    private sealed class Works
    {
        public required RopewayLine Line;
        public required Piece[] Pieces;
        /// <summary>The <see cref="RopewayService.Rebuilt"/> its line was read at.</summary>
        public required int Read;
        public MeshInstance3D? Cable;
        public bool NoCable, CableStale = true;
        public readonly List<Node3D> Wheels = new();
        public double Nearest;
    }

    /// <param name="eyes">Adds where the camera and the bodies are that need them, in this frame.</param>
    public LiftWorks(RopewayService service, IWorldGround ground, Action<List<Vector3>> eyes, bool solidOnly)
    {
        Name = "LiftWorks";
        (_service, _ground, _eyes, _solidOnly) = (service, ground, eyes, solidOnly);
        if (service != null) Warm();
        if (solidOnly) return;
        _material = StyleKit.Material(MaterialRole.Ropeway);
        _ = Inside;
        _rope = StyleKit.Material(MaterialRole.RopewayCable);
        _ = Glass.Value;
        if (service != null) Aside(() => { WarmMeshes(_material); return true; });
    }

    /// <summary>What the first lift near would run for the first time is compiled ahead, off the main thread.</summary>
    private static void Warm() => Aside(() =>
    {
        // (a sort of the queue's own entries is compiled only by running one, long enough to take all its ways)
        var queue = new List<(double Key, Works Of, Piece? Piece)>();
        for (int i = 0; i < 64; i++) queue.Add((i * 37 % 64, null!, null));
        InOrder(queue);
        foreach (var (key, _, _) in queue) _ = LiftBuildQueue.Urgent(key);
        return JitWarmup.Compile(typeof(LiftWorks), typeof(LiftBuildQueue), typeof(LiftGround), typeof(LiftMesh), typeof(LiftStationPlace), typeof(LiftStationPlan), typeof(RopewayLine));
    });

    private static void InOrder(List<(double Key, Works Of, Piece? Piece)> queue) => queue.Sort(static (a, b) => a.Key.CompareTo(b.Key));

    public LiftWorks() : this(null!, null!, _ => { }, true) { }

    public override void _EnterTree()
    {
        if (_solidOnly) return;
        Instance = this;
        RenderingServer.GlobalShaderParameterSet(NearGlobal, NearM);
    }

    public override void _ExitTree()
    {
        // no thread may make a Godot object once the engine goes
        _left = true;
        RenderGate.WhileOpen(() =>
        {
            foreach (var job in _jobs)
                try { job.Wait?.Wait(3000); } catch (AggregateException) { }
        });
        for (int i = _jobs.Count - 1; i >= 0; i--) Drop(i);
        if (Instance != this) return;
        Instance = null;
        RenderingServer.GlobalShaderParameterSet(NearGlobal, 0f);
    }

    /// <summary>A line's station as it stands, null while it does not.</summary>
    public Node3D? Station(long line, bool top) => _works.TryGetValue(line, out var w) ? w.Pieces[top ? 1 : 0].Node : null;

    /// <summary>For the checks: every piece near is built.</summary>
    public bool Whole => _works.Count > 0 && _works.Values.All(w => w.Pieces.All(p => !p.Stale || w.Line.Goods && p.Index < 2));

    public override void _Process(double delta)
    {
        if (_ground?.Origin is not { } origin) return;
        if (Blink)
        {
            Visible = RealClock.Now * 2 % 2 < 1;
            if (!Visible) return;
            long from = CpuClock.Now();
            Work(delta, origin);
            Clocked(CpuClock.Us(CpuClock.Now() - from) / 1000);
            return;
        }
        Work(delta, origin);
    }

    /// <summary>For the blinking run: what this script took of the main thread's own time a frame (a clock on the wall counts a busy machine's pauses), said every 1,000 frames it was there; those it built in apart.</summary>
    private void Clocked(double ms)
    {
        if (_building || _order || _jobs.Count > 0) { _buildFrames++; _buildMs += ms; _buildWorst = Math.Max(_buildWorst, ms); return; }
        (_clocked, _clockedMs, _clockedWorst) = (_clocked + 1, _clockedMs + ms, Math.Max(_clockedWorst, ms));
        if (_clocked < 1000) return;
        GD.Print(FormattableString.Invariant($"[liftworks] {_works.Count} lines: {_clockedMs / _clocked:0.0000} ms a frame, worst {_clockedWorst:0.000}; {_built} pieces put in place, {_buildFrames} frames building or looking, {_buildMs:0.0} ms in all, worst {_buildWorst:0.0}"));
        (_clocked, _clockedMs, _clockedWorst) = (0, 0, 0);
    }

    private long _lap;

    /// <summary>For the blinking run: names what just took more than 2 ms of the main thread's own time.</summary>
    private void Lap(string what, Job? job = null)
    {
        if (!Blink) return;
        double ms = CpuClock.Us(CpuClock.Now() - _lap) / 1000;
        if (ms > 2) GD.Print(FormattableString.Invariant($"[liftworks] slow: {ms:0.0} ms, {what} {(job == null ? "" : job.Piece is { } p ? $"of piece {p.Index}, step {job.Step}, {job.Did}" : "of a cable")}"));
        _lap = CpuClock.Now();
    }

    private void Work(double delta, WorldOrigin origin)
    {
        if (Blink) _lap = CpuClock.Now();
        if ((_wait -= delta) <= 0)
        {
            _wait = 0.5;
            Poll(origin);
            Lap("poll");
            _order = true;
        }
        else if (_order)
        {
            _order = false;
            Order(origin);
            Lap("order");
            _building = true;
        }
        else if (_building || _jobs.Count > 0) Build(origin);   // (looking round is a frame's work of its own)
        foreach (var (_, w) in _works)
        {
            if (w.Wheels.Count == 0 || w.Nearest > 400) continue;
            // the rope's own way: a detachable carrier is slow in the station, the wheel is not
            double turn = RopewayService.TimeOf(w.Line) * w.Line.Speed / Math.Max(0.3, w.Line.Side / 2) % Math.Tau;
            foreach (var wheel in w.Wheels) wheel.Rotation = new Vector3(0, (float)turn, 0);
        }
    }

    private void Poll(WorldOrigin origin)
    {
        _at.Clear();
        _eyes(_at);
        _want.Clear();
        float near = _solidOnly ? SolidM : NearM, drop = _solidOnly ? SolidM * 1.5f : DropM;
        foreach (var eye in _at)
        {
            var (e, n) = origin.ToLv95(eye);
            foreach (var line in _service.Near(e, n))
            {
                double d = Distance(line, e, n);
                bool stands = _works.TryGetValue(line.Key, out var w);
                if (d > (stands ? drop : near)) continue;
                if (!stands) _works[line.Key] = w = Plan(line, _service.Rebuilt);
                else if (LiftBuildQueue.Of(true, true, w!.Read != _service.Rebuilt) == LiftBuildQueue.Fate.Swap) _works[line.Key] = w = Swap(w, line);
                w!.Nearest = _want.Add(line.Key) ? d : Math.Min(w.Nearest, d);
            }
        }
        _gone.Clear();
        foreach (var (key, w) in _works) if (!_want.Contains(key) && LiftBuildQueue.Of(false, Known(w, origin, drop), false) == LiftBuildQueue.Fate.Go) _gone.Add(key);
        foreach (long key in _gone)
        {
            Free(_works[key]);
            _works.Remove(key);
        }
        if (_ground.Version != _version)
        {
            _version = _ground.Version;
            foreach (var (_, w) in _works)
                foreach (var p in w.Pieces)
                    if (p.Node != null && !p.Stale && HasMoved(p)) p.Stale = true;
        }
    }

    /// <summary>Whether the lines round every eye it is near to are read: if not, it may still be one of them.</summary>
    private bool Known(Works w, WorldOrigin origin, float drop)
    {
        foreach (var eye in _at)
        {
            var (e, n) = origin.ToLv95(eye);
            if (!_service.Read(e, n) && Distance(w.Line, e, n) <= drop) return false;
        }
        return true;
    }

    /// <summary>The lines were read again: the new one's works, with what stood for the old one until its own is built.</summary>
    private Works Swap(Works old, RopewayLine line)
    {
        var w = Plan(line, _service.Rebuilt);
        var kept = LiftBuildQueue.Kept([.. old.Pieces.Select(p => p.S)], [.. w.Pieces.Select(p => p.S)]);
        for (int i = 0; i < kept.Length; i++)
        {
            // (a goods rope has no stations: none would come in their place)
            if (kept[i] < 0 || i < 2 && line.Goods) continue;
            var was = old.Pieces[kept[i]];
            (w.Pieces[i].Node, w.Pieces[i].Ground, was.Node) = (was.Node, was.Ground, null);
        }
        (w.Cable, old.Cable) = (old.Cable, null);
        foreach (var wheel in old.Wheels)
            if (!old.Pieces.Any(p => p.Node?.IsAncestorOf(wheel) == true)) w.Wheels.Add(wheel);
        Free(old);
        return w;
    }

    /// <summary>Puts what is missing or stale in the order to build it in, and what is under way too.</summary>
    private void Order(WorldOrigin origin)
    {
        _next.Clear();
        _urgent = false;
        bool any = false;
        foreach (var (_, w) in _works)
            foreach (var p in w.Pieces)
            {
                any |= p.Stale;
                (p.Away, p.Nearest, p.NoGround) = (double.MaxValue, false, false);
            }
        if (any)
            foreach (var eye in _at)
            {
                var (e, n) = origin.ToLv95(eye);
                Piece? nearest = null;
                double least = double.MaxValue;
                foreach (var (_, w) in _works)
                    foreach (var p in w.Pieces)
                    {
                        var (pe, pn) = p.Map;
                        double d = GlobalPos.HorizontalDistance(pe, pn, e, n);
                        p.Away = Math.Min(p.Away, d);
                        if (p.Index < 2 && !w.Line.Goods && d < least) (nearest, least) = (p, d);
                    }
                if (nearest != null) nearest.Nearest = true;
            }
        foreach (var (_, w) in _works)
        {
            if (w.CableStale && !w.NoCable && !_solidOnly) _next.Add((LiftBuildQueue.Key(false, w.Cable != null, false, w.Nearest), w, null));
            foreach (var p in w.Pieces)
                if (p.Stale && !(p.Index < 2 && w.Line.Goods)) _next.Add((KeyOf(p), w, p));
        }
        InOrder(_next);
        _urgent = _next.Count > 0 && LiftBuildQueue.Urgent(_next[0].Key);
        foreach (var job in _jobs) job.Key = job.Piece is { } p ? KeyOf(p) : LiftBuildQueue.Key(false, false, false, job.Of.Nearest);
        _jobs.Sort(static (a, b) => a.Key.CompareTo(b.Key));
    }

    private static double KeyOf(Piece p) => LiftBuildQueue.Key(p.Index < 2, p.Node != null, p.Nearest, p.Away);

    /// <summary>From a point to the line on the map, m.</summary>
    private static double Distance(RopewayLine line, double e, double n)
    {
        double best = double.MaxValue;
        var (e0, n0, _, _, _) = line.At(0);
        foreach (float s in line.Arc)
        {
            var (e1, n1, _, _, _) = line.At(s);
            double ax = e0 - e, ay = n0 - n, dx = e1 - e0, dy = n1 - n0;
            (e0, n0) = (e1, n1);
            double t = Math.Clamp(-(ax * dx + ay * dy) / Math.Max(1e-9, dx * dx + dy * dy), 0, 1);
            double x = ax + dx * t, y = ay + dy * t;
            best = Math.Min(best, x * x + y * y);
        }
        return Math.Sqrt(best);
    }

    private static Works Plan(RopewayLine line, int read)
    {
        Piece At(int index, float s)
        {
            var (e, n, _, _, _) = line.At(s);
            return new() { Index = index, S = s, Map = (e, n) };
        }
        var pieces = new List<Piece> { At(0, 0), At(1, line.Length) };
        var supports = line.Supports;
        for (int i = 2; i < supports.Count - 2; i++) pieces.Add(At(i, supports[i].S));
        return new Works { Line = line, Pieces = [.. pieces], Read = read };
    }

    private static void Free(Works w)
    {
        w.Cable?.QueueFree();
        foreach (var p in w.Pieces) p.Node?.QueueFree();
    }

    // ---- building --------------------------------------------------------------------------------

    /// <summary>Begins what is missing or stale and takes what is under way further, for <see cref="FrameMs"/> or until a piece stands.</summary>
    private void Build(WorldOrigin origin)
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        bool Over() => System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds > FrameMs;
        // whoever stands by a station that is not there waits for nothing else
        bool began = false;
        while (_urgent && !(began && Over())) began |= _urgent = Begin(origin, true);
        while (_building && _jobs.Count < AtOnce && !(began && Over())) began |= _building = Begin(origin, false);
        Lap("begin");
        // (its first steps are the next frame's then, when nothing or little is left to begin)
        if (began && Over()) return;
        bool stepped = false, urgent = _jobs.Count > 0 && LiftBuildQueue.Urgent(_jobs[0].Key);
        for (int i = 0; i < _jobs.Count; i++)
        {
            var job = _jobs[i];
            if (!job.Frame.SameFrame(origin.Frame) || !_works.TryGetValue(job.Of.Line.Key, out var w) || w != job.Of)
            {
                Drop(i--);
                _building = true;
                continue;
            }
            if (urgent && !LiftBuildQueue.Urgent(job.Key)) return;   // nor for a thread kept busy with something else
            bool more = true;
            while (more && job.Wait is not { IsCompleted: false })
            {
                // (one step in any case: a busy machine may take that long to get here)
                if (stepped && Over()) return;
                stepped = true;
                try { more = job.Steps.MoveNext(); }
                catch (Exception e)
                {
                    GD.PushError($"[liftworks] a piece of line {job.Of.Line.Key} was not built: {e}");
                    if (job.Piece != null) job.Piece.Stale = false;   // not again every frame
                    else job.Of.NoCable = true;
                    Drop(i);
                    return;
                }
                job.Wait = more ? job.Steps.Current : null;
                job.Step++;
                Lap("make", job);
            }
            if (more) continue;
            Place(job);
            Lap("place", job);
            Drop(i);
            _building = true;
            return;
        }
    }

    /// <summary>Begins the first in the queue that is still missing or stale, has its terrain and is not under way; false when there is none.</summary>
    /// <param name="urgent">Only a station somebody is at.</param>
    private bool Begin(WorldOrigin origin, bool urgent)
    {
        foreach (var (key, w, p) in _next)
        {
            if (urgent && !LiftBuildQueue.Urgent(key)) return false;
            if (p == null)
            {
                if (!w.CableStale || w.NoCable || UnderWay(w, null)) continue;
                Begin(w, null, key, origin, job => Cable(job));
                return true;
            }
            if (!p.Stale || p.NoGround || UnderWay(w, p)) continue;
            var (e, n, alt, de, dn) = w.Line.At(p.S);
            var at = origin.ToWorld(e, n, alt);
            if (!_ground.TryGetHeight(at, out float ground)) { p.NoGround = true; continue; }
            if (p.Index < 2) Begin(w, p, key, origin, job => Station(job, p.Index == 1, origin));
            else Begin(w, p, key, origin, job => Pylon(job, at, ground, origin.ToWorld(e + de * 10, n + dn * 10, alt)));
            return true;
        }
        return false;
    }

    private bool UnderWay(Works w, Piece? p)
    {
        foreach (var job in _jobs) if (job.Of == w && job.Piece == p) return true;
        return false;
    }

    private void Begin(Works w, Piece? p, double key, WorldOrigin origin, Func<Job, IEnumerator<Task?>> steps)
    {
        var job = new Job { Of = w, Piece = p, Key = key, Frame = origin.Frame, Steps = null! };
        job.Steps = steps(job);
        int at = _jobs.Count;
        while (at > 0 && _jobs[at - 1].Key > key) at--;
        _jobs.Insert(at, job);
    }

    /// <summary>What was made takes the place of what stood there.</summary>
    private void Place(Job job)
    {
        var (w, node) = (job.Of, job.Node);
        job.Node = null;
        _built++;
        if (node != null) AddChild(node);
        if (job.Piece is not { } p)
        {
            w.Cable?.QueueFree();
            (w.Cable, w.CableStale) = ((MeshInstance3D?)node, false);
            return;
        }
        if (p.Node is { } old)
        {
            w.Wheels.RemoveAll(old.IsAncestorOf);
            old.QueueFree();
        }
        if (job.Wheel != null) w.Wheels.Add(job.Wheel);
        (p.Node, p.Ground) = (node, job.Ground);
        p.Stale = node != null && HasMoved(p);   // while it was made
    }

    private bool HasMoved(Piece p) => _ground.TryGetHeight(p.Node!.GlobalPosition, out float h) && Math.Abs(h - p.Node.GlobalPosition.Y - p.Ground) > Moved;

    /// <summary>Lets go of a job, and of what it made and did not put in place.</summary>
    private void Drop(int i)
    {
        var job = _jobs[i];
        _jobs.RemoveAt(i);
        job.Steps.Dispose();
        job.Node?.Free();
        if (job.Wait is Task<Drawn> made) made.ContinueWith(static t => t.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static readonly Lazy<bool> Warmed = new(() =>
    {
        LiftMesh.Warm();
        return true;
    });

    /// <summary>One small piece's meshes are put on a node, on a worker: the game's first took 4 to 5 ms of a frame (#3383).</summary>
    private static void WarmMeshes(Material material)
    {
        using var small = Drawn.Of([.. new[] { LiftSurface.Concrete, LiftSurface.Glass, LiftSurface.Grating }.Select(surface =>
            new LiftPart(LiftShape.Box, Transform3D.Identity, new Vector3(1, 0.03f, 1), surface, Colors.White, false))], 0);
        var node = new Node3D { Name = "Warm", Transform = Transform3D.Identity };
        foreach (var mesh in Meshes(small, material, NearM)) node.AddChild(mesh);
        node.Free();
    }

    /// <summary>Off the main thread.</summary>
    private static Task<T> Aside<T>(Func<T> work) => Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, Worker.Value);

    private IEnumerator<Task?> Station(Job job, bool top, WorldOrigin origin)
    {
        var line = job.Of.Line;
        var planned = Aside(() => LiftStationPlan.Of(line, top));
        yield return planned;
        var plan = planned.Result;
        var frame = plan.Frame(origin, _ground);
        float Height(float right, float up) => _ground.TryGetHeight(frame * new Vector3(right, 0, -up), out float h) ? h - frame.Origin.Y : 0;
        job.Ground = Height(0, 0);
        var ground = new LiftGround();
        List<LiftPart> parts;
        while (true)
        {
            var built = Aside(() => LiftStationParts.Build(plan, ground.At, covered: line.Closed(top)));
            yield return built;
            parts = built.Result;
            if (ground.Asked.Count == 0) break;
            job.Did = "ground";
            while (ground.Answer(Height)) yield return null;
        }
        float wheel = _solidOnly ? 0 : plan.WheelRadius;
        foreach (var step in Assemble(job, $"Station_{line.Key}_{(top ? "top" : "bottom")}", () => parts, frame, wheel)) yield return step;
        if (job.Wheel != null) job.Wheel.Position = plan.Wheel.Local();
    }

    private IEnumerator<Task?> Pylon(Job job, Vector3 at, float ground, Vector3 on)
    {
        float drop = at.Y - ground;
        if (drop < LiftPylon.Least) yield break;
        var up = (on - at) with { Y = 0 };
        up = up.LengthSquared() < 1e-6f ? Vector3.Forward : up.Normalized();
        job.Ground = -drop;
        var line = job.Of.Line;
        foreach (var step in Assemble(job, "Pylon", () => LiftPylon.Build(line, drop), new Transform3D(new Basis(up.Cross(Vector3.Up), Vector3.Up, -up), at), 0)) yield return step;
    }

    /// <summary>A node of these parts: the large ones and, near by, the thin ones, and a body for the solid ones.</summary>
    /// <param name="wheel">A turning bull wheel's radius, m; 0: none.</param>
    private IEnumerable<Task?> Assemble(Job job, string name, Func<List<LiftPart>> parts, Transform3D at, float wheel)
    {
        var made = Aside(() =>
        {
            _ = Warmed.Value;
            var all = parts();
            return _solidOnly || _left ? new Drawn(all) : Drawn.Of(all, wheel);
        });
        yield return made;
        var drawn = made.Result;
        job.Did = "a mesh";
        Lap("result", job);
        var node = job.Node = new Node3D { Name = name, Transform = at };
        Lap("node", job);
        foreach (var mesh in Meshes(drawn, _material!, NearM))
        {
            Lap("mesh node", job);
            node.AddChild(mesh);
            yield return null;
        }
        job.Did = "the wheel";
        ZoomRanges.TrackTree(node);   // a zoomed view sees them further
        if (drawn.Wheel != null) node.AddChild(job.Wheel = new MeshInstance3D { Name = "Wheel", Mesh = drawn.Wheel, MaterialOverride = _material });
        yield return null;
        var body = new StaticBody3D { Name = "Solid" };
        node.AddChild(body);
        foreach (var part in drawn.Parts)
        {
            if (!part.Solid) continue;
            job.Did = "a solid part";
            LiftMesh.Solid(part, body);
            yield return null;
        }
    }

    /// <summary>The one place that says what the inside of a hall is drawn with (its parts' <see cref="LiftFinish"/>): the Ropeway role until a shader lights such rooms (#3350).</summary>
    private static Material Inside => StyleKit.Material(MaterialRole.Ropeway);

    /// <summary>A piece's parts and their meshes.</summary>
    private sealed record Drawn(List<LiftPart> Parts) : IDisposable
    {
        public ArrayMesh? Mesh, Room, Panes, Lamps, Detail, Wheel;

        /// <summary>Any thread.</summary>
        public static Drawn Of(List<LiftPart> parts, float wheel)
        {
            static bool Thin(LiftPart p) => p.Surface is not (LiftSurface.Glass or LiftSurface.Lamp) && (p.Shape == LiftShape.Tube ? Math.Max(p.Size.X, p.Size.Z) < 0.045f : p.Size[(int)p.Size.MinAxisIndex()] < 0.06f && p.Surface is LiftSurface.Grating or LiftSurface.Rubber);
            return new Drawn(parts)
            {
                Mesh = LiftMesh.Build(parts.Where(p => p.Finish == LiftFinish.None && !Thin(p) && p.Surface is not (LiftSurface.Glass or LiftSurface.Lamp))),
                Room = LiftMesh.Build(parts.Where(p => p.Finish != LiftFinish.None)),
                Panes = LiftMesh.Build(parts.Where(p => p.Surface == LiftSurface.Glass)),
                Lamps = LiftMesh.Build(parts.Where(p => p.Surface == LiftSurface.Lamp)),
                Detail = LiftMesh.Build(parts.Where(p => p.Finish == LiftFinish.None && Thin(p))),
                Wheel = wheel > 0 ? LiftMesh.Build(LiftStationParts.Wheel(wheel)) : null,
            };
        }

        public void Dispose()
        {
            using var gate = RenderGate.Hold();
            Mesh?.Dispose();
            Room?.Dispose();
            Panes?.Dispose();
            Lamps?.Dispose();
            Detail?.Dispose();
            Wheel?.Dispose();
        }
    }

    private static readonly Lazy<StandardMaterial3D> Glass = new(() => StyleKit.Glass(new StandardMaterial3D
    {
        AlbedoColor = new Color(0.10f, 0.14f, 0.17f, 0.35f), Roughness = 0.08f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
    }));

    /// <summary>A hall's lamps are on day and night: their own colour whatever light falls on them (the Ropeway role shows a lamp dark by day). They light nothing.</summary>
    private static readonly Lazy<StandardMaterial3D> Lit = new(() => new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
    });

    private static IEnumerable<MeshInstance3D> Meshes(Drawn drawn, Material material, float far)
    {
        if (drawn.Mesh is { } mesh) yield return new MeshInstance3D { Name = "Mesh", Mesh = mesh, MaterialOverride = material, VisibilityRangeEnd = far };
        if (drawn.Room is { } room) yield return new MeshInstance3D { Name = "Inside", Mesh = room, MaterialOverride = Inside, VisibilityRangeEnd = far };
        // panes one sees through near by, and as dark as they are from further off
        if (drawn.Panes is { } panes)
        {
            yield return new MeshInstance3D { Name = "Glass", Mesh = panes, MaterialOverride = Glass.Value, VisibilityRangeEnd = DetailM, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            if (far > 0) yield return new MeshInstance3D { Name = "GlassFar", Mesh = panes, MaterialOverride = material, VisibilityRangeBegin = DetailM, VisibilityRangeEnd = far, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        }
        if (drawn.Lamps is { } lamps)
            yield return new MeshInstance3D { Name = "Lamps", Mesh = lamps, MaterialOverride = Lit.Value, VisibilityRangeEnd = DetailM, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        if (drawn.Detail is { } thin)
            yield return new MeshInstance3D { Name = "Detail", Mesh = thin, MaterialOverride = material, VisibilityRangeEnd = DetailM, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    private static void Draw(Node3D node, List<LiftPart> parts, Material material)
    {
        foreach (var mesh in Meshes(Drawn.Of(parts, 0), material, 0)) node.AddChild(mesh);
        ZoomRanges.TrackTree(node);
    }

    // ---- the cables -----------------------------------------------------------------------------

    private IEnumerator<Task?> Cable(Job job)
    {
        var (line, frame) = (job.Of.Line, job.Frame);
        var (e0, n0, alt0, _, _) = line.At(0);
        var first = frame.ToWorld(e0, n0, alt0);
        var made = Aside(() => new Drawn([])
        {
            Mesh = _left ? null : CableMesh(line, (s, side) =>
            {
                var (e, n, _, de, dn) = line.At(s);
                return frame.ToWorld(e - dn * side, n + de * side, line.Rail(s)) - first;   // where the grips run
            }),
        });
        yield return made;
        job.Node = new MeshInstance3D { Name = $"Cable_{line.Key}", Mesh = made.Result.Mesh, MaterialOverride = _rope, Position = first, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>
    /// A line's cables as strips the shader turns to the eye: the way up, the way down and round the wheels. A cable car's: two track
    /// cables a side and the rope that hauls between them.
    /// </summary>
    /// <param name="at">A place at metres up the line and metres to the left.</param>
    internal static ArrayMesh CableMesh(RopewayLine line, Func<float, float, Vector3> at)
    {
        var (v, along, uv, idx) = (new List<Vector3>(), new List<Vector3>(), new List<Vector2>(), new List<int>());
        void Strip(List<Vector3> p, float radius)
        {
            int start = v.Count;
            for (int i = 0; i < p.Count; i++)
            {
                var way = (p[Math.Min(i + 1, p.Count - 1)] - p[Math.Max(i - 1, 0)]).Normalized();
                foreach (float side in new[] { -1f, 1f })
                {
                    v.Add(p[i]);
                    along.Add(way);
                    uv.Add(new Vector2(side, radius));
                }
                if (i > 0) idx.AddRange([start + 2 * i - 2, start + 2 * i - 1, start + 2 * i, start + 2 * i - 1, start + 2 * i + 1, start + 2 * i]);
            }
        }
        var stops = new List<float>();
        var supports = line.Supports;
        for (int i = 1; i < supports.Count; i++)
        {
            float a = supports[i - 1].S, b = supports[i].S;
            int n = Math.Clamp((int)MathF.Ceiling((b - a) / 12), 1, 24);
            for (int k = 0; k < n; k++) stops.Add(Mathf.Lerp(a, b, k / (float)n));
        }
        // finer where the way bends out of a station
        for (float s = 2; s < 30 && s < line.Length / 2; s += 2) stops.AddRange([s, line.Length - s]);
        stops.Add(line.Length);
        stops.Sort();
        List<Vector3> Way(float side, float down) => stops.ConvertAll(s => at(s, side) - new Vector3(0, down, 0));
        if (line.Shuttle)
            foreach (float side in new[] { 0f, line.Side })
            {
                Strip(Way(side - 0.35f, 0), 0.028f);
                Strip(Way(side + 0.35f, 0), 0.028f);
                Strip(Way(side, 0.35f), 0.015f);
            }
        else if (line.Goods) Strip(Way(0, 0), 0.012f);
        else
        {
            float radius = line.Kind switch { RopewayKind.Gondola => 0.026f, RopewayKind.Chair => 0.022f, _ => 0.009f };
            Strip(Way(0, 0), radius);
            Strip(Way(line.Side, 0), radius);
            foreach (bool top in new[] { false, true })
            {
                float s = top ? line.Length : 0;
                Vector3 a = at(s, 0), b = at(s, line.Side), mid = (a + b) / 2, half = a - mid;
                var on = (top ? at(s, 0) - at(s - 1, 0) : at(0, 0) - at(1, 0)) with { Y = 0 };
                on = on.Normalized() * half.Length();
                var round = new List<Vector3>();
                for (int k = 0; k <= 16; k++) round.Add(mid + half * Mathf.Cos(Mathf.Pi * k / 16) + on * Mathf.Sin(Mathf.Pi * k / 16));
                Strip(round, radius);
            }
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = along.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        using var gate = RenderGate.Hold();   // the mesh store's calls alone (#2274)
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    // ---- the model viewer -------------------------------------------------------------------------

    /// <summary>A line up an even slope, for the viewer.</summary>
    private static RopewayLine Sample(RopewayKind kind, int seats, bool? detachable = null)
    {
        var line = new RopewayLine(kind == RopewayKind.CableCar ? RopewayKind.Gondola : kind, [2600000, 2600000, 2600000, 2600000], [1130000, 1130120, 1130280, 1130400], [1500, 1516, 1534, 1550]);
        string osm = kind switch
        {
            RopewayKind.CableCar => "cable_car", RopewayKind.Gondola => "gondola", RopewayKind.Chair => "chair_lift", RopewayKind.TBar => "t-bar", _ => "rope_tow",
        };
        line.Apply(new Terrain.Format.RopewayInfo(2600000, 1130000, 2600000, 1130400, osm, 0, seats, detachable, "") { Ground0 = 1495, Ground1 = 1545 });
        return line;
    }

    [Showcase("World", "Lift stations")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var (name, kind, seats, detachable) in new (string, RopewayKind, int, bool?)[]
        {
            ("chairlift, 2 seats", RopewayKind.Chair, 2, false), ("chairlift, 6 seats, detachable", RopewayKind.Chair, 6, true),
            ("gondola", RopewayKind.Gondola, 8, null), ("cable car", RopewayKind.CableCar, 80, null), ("T-bar", RopewayKind.TBar, 2, null), ("rope tow", RopewayKind.RopeTow, 1, null),
        })
        {
            foreach (bool top in new[] { false, true })
                yield return ($"{name}, {(top ? "top" : "bottom")} station", () =>
                {
                    var plan = LiftStationPlan.Of(Sample(kind, seats, detachable), top);
                    var node = new Node3D();
                    var material = StyleKit.Material(MaterialRole.Ropeway);
                    Draw(node, LiftStationParts.Build(plan, (_, _) => 0), material);
                    if (plan.WheelRadius > 0) node.AddChild(new MeshInstance3D { Mesh = LiftMesh.Build(LiftStationParts.Wheel(plan.WheelRadius)), MaterialOverride = material, Position = plan.Wheel.Local() });
                    return node;
                });
            yield return ($"{name}, pylon", () =>
            {
                var node = new Node3D();
                Draw(node, LiftPylon.Build(Sample(kind, seats, detachable), 12), StyleKit.Material(MaterialRole.Ropeway));
                foreach (var part in node.GetChildren()) ((Node3D)part).Position += Vector3.Up * 12;
                return node;
            });
        }
        // the closed ones (R6), one design a kind of lift
        foreach (var (name, kind, seats) in new[] { ("gondola", RopewayKind.Gondola, 8), ("cable car", RopewayKind.CableCar, 80), ("small cable car", RopewayKind.CableCar, 12), ("chairlift", RopewayKind.Chair, 4) })
            foreach (bool top in new[] { false, true })
                yield return ($"{name}, {(top ? "top" : "bottom")} station in a hall", () =>
                {
                    var line = Sample(kind, seats, kind == RopewayKind.Chair ? true : null);
                    var need = LiftHall.Needs(LiftStationPlan.Of(line, top));
                    float[] walls = [need.Right0 - 2, need.Up0 - (top ? 1 : 5), need.Right1 + 2, need.Up1 + (top ? 5 : 1)];
                    string osm = kind switch { RopewayKind.CableCar => "cable_car", RopewayKind.Gondola => "gondola", _ => "chair_lift" };
                    line.Apply(new Terrain.Format.RopewayInfo(2600000, 1130000, 2600000, 1130400, osm, 0, seats, kind == RopewayKind.Chair ? true : null, "")
                    {
                        Ground0 = 1495, Ground1 = 1545, Closed0 = true, Closed1 = true, Hall0 = walls, Hall1 = walls,
                    });
                    var node = new Node3D();
                    Draw(node, LiftStationParts.Build(LiftStationPlan.Of(line, top), (_, _) => 0, covered: true), StyleKit.Material(MaterialRole.Ropeway));
                    return node;
                });
        // the cable cars short of room: one platform between the tracks, one cabin alone
        foreach (var (name, island, only) in new (string, bool, int?)[] { ("cable car, one platform between", true, null), ("cable car, one cabin served", false, 0) })
            yield return ($"{name}, bottom station", () =>
            {
                var line = Sample(RopewayKind.CableCar, 80);
                line.Apply(new Terrain.Format.RopewayInfo(2600000, 1130000, 2600000, 1130400, "cable_car", 0, 80, null, "") { Ground0 = 1495, Ground1 = 1545, Island = island, Only = only });
                var node = new Node3D();
                Draw(node, LiftStationParts.Build(LiftStationPlan.Of(line, false), (_, _) => 0), StyleKit.Material(MaterialRole.Ropeway));
                return node;
            });
    }
}
