using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.World;

/// <summary>
/// <c>--trafficnetcheck server|a|b</c> (#2062 P3, <c>tools/trafficnetcheck.sh</c>): the server's traffic as its clients draw it.
/// Every <see cref="Every"/> s of the simulation clock:
/// <list type="bullet">
/// <item><b>server</b>: every car of every host's sim (<see cref="ServerTraffic"/>), where it truly is at its last step:
/// <c>truth T id x y z fx fy fz speed region lag</c> (ECEF, its forward in ECEF; lag: how far the sim's time is behind the
/// clock, catching up after a stall).</item>
/// <item><b>a</b>, <b>b</b>: every car its <see cref="TrafficView"/> draws within <see cref="Near"/> m of its body, where it is drawn
/// now: <c>drawn t id x y z</c>; at the end the bytes received, the most cars held, and the client's own cosmetic cars (0 while it
/// holds the server's). RESULT ok when it drew cars for <see cref="Samples"/> instants.</item>
/// </list>
/// The script pairs each drawn sample with the server's truth for the same car, moved on to the sample's time, and the two
/// clients' samples of the same car at the same instant.
/// </summary>
public partial class TrafficNetCheck : Node
{
    public static string? Role => CmdArgs.Value("--trafficnetcheck", notFlag: true);

    public const double Every = 0.5;
    public const float Near = 250f;
    /// <summary>Buses and trams are sampled this far (m): a timetabled one keeps to its line, so few pass within <see cref="Near"/> of a
    /// spot in a run; the dead reckoning does not care how far (within the trams' 1300 m of interest, #2062 P4).</summary>
    public const float TransitNear = 1200f;
    public const int Samples = 60;

    private readonly string _role;
    private readonly Func<FootPlayer?> _local;
    private double _next = double.NaN, _started = double.NaN, _t;
    private int _samples, _most, _drawn, _past;
    /// <summary>#2208: instants with cars drawn near, and those where the game's readers (Traffic.CarsNear, MovingBodiesNear, Describe) missed them.</summary>
    private int _readerAsks, _readerMisses;
    private readonly List<PhysicsBody3D> _bodies = new();
    /// <summary>What each car looked like when last logged: a server's traffic that emptied and came back counts its cars from 1 again (#2746).</summary>
    private readonly Dictionary<uint, ushort> _looks = new();
    private bool NewLook(uint id, ushort look)
    {
        if (_looks.TryGetValue(id, out ushort had) && had == look) return false;
        _looks[id] = look;
        return true;
    }
    private long _bytesAtStart;
    private bool _done;

    public TrafficNetCheck(string role, Func<FootPlayer?> local)
    {
        Name = "TrafficNetCheck";
        _role = role;
        _local = local;
    }

    private void Log(string s) => GD.Print($"[trafficnetcheck {_role}] {s}");

    // the samples of one tick, printed at once: a print per car blocks the main thread for ms on
    // Windows, and with ~50 cars every half second it starved the server's frames (#2185)
    private readonly System.Text.StringBuilder _batch = new();
    private void Line(string s) => _batch.Append("[trafficnetcheck ").Append(_role).Append("] ").Append(s).Append('\n');
    private void Flush()
    {
        if (_batch.Length == 0) return;
        _batch.Length--;   // GD.Print ends the last line
        GD.Print(_batch.ToString());
        _batch.Clear();
    }
    private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);

    private void Finish(bool ok, string why)
    {
        if (_done) return;
        _done = true;
        Log($"RESULT: {(ok ? "ok" : "FAILED")} ({why})");
        GetTree().Quit(ok ? 0 : 1);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_role != "server" || ServerTraffic.Instance is not { } traffic) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var (id, host) in traffic.Hosts)
        {
            if (host.Sim is not { } sim) continue;
            Doors(sim);
            Parked(host, sim);
            if (sim.CarCount + sim.BusCount + sim.TramCount == 0) continue;
            double at = sim.SteppedAt;
            if (double.IsNaN(_next)) _next = Math.Ceiling(at / Every) * Every;
            if (at < _next) continue;
            var origin = host.Region.Origin;
            for (int i = 0; i < sim.CarCount; i++)
            {
                var car = sim.CarAt(i);
                // what it is and from when (#2746): on change, for the script to hold the clients' against
                if (NewLook(car.Id, car.Look)) Line($"look {car.Id} {car.Look} {F(at)}");
                var p = origin.ToGlobal(car.Head).Ecef;
                var q = origin.ToGlobal(car.Head + car.Forward).Ecef;
                Line($"truth {F(at)} {car.Id} {F(p.X)} {F(p.Y)} {F(p.Z)} {F(q.X - p.X)} {F(q.Y - p.Y)} {F(q.Z - p.Z)} {F(car.Speed)} r{id} {F(sim.ClockBehind)}");
            }
            for (int i = 0; i < sim.TramCount; i++)
            {
                var car = sim.TramAt(i).Car;
                var p = origin.ToGlobal(car.Head).Ecef;
                var q = origin.ToGlobal(car.Head + car.Forward).Ecef;
                Line($"truth {F(at)} {car.Id} {F(p.X)} {F(p.Y)} {F(p.Z)} {F(q.X - p.X)} {F(q.Y - p.Y)} {F(q.Z - p.Z)} {F(car.Speed)} r{id} {F(sim.ClockBehind)} tram");
            }
            for (int i = 0; i < sim.BusCount; i++)
            {
                var car = sim.BusAt(i).Car;
                var p = origin.ToGlobal(car.Head).Ecef;
                var q = origin.ToGlobal(car.Head + car.Forward).Ecef;
                Line($"truth {F(at)} {car.Id} {F(p.X)} {F(p.Y)} {F(p.Z)} {F(q.X - p.X)} {F(q.Y - p.Y)} {F(q.Z - p.Z)} {F(car.Speed)} r{id} {F(sim.ClockBehind)} bus");
            }
        }
        // #2717: the unreliable motion packets sent to each peer, held against what the peer got (a lost one is seen as a gap that stays)
        if (TrafficNet.Instance is { } tn && Math.Floor(_netAt) != Math.Floor(ClockSync.SimNow))
        {
            _netAt = ClockSync.SimNow;
            foreach (var (peer, n) in tn.UnreliableOut) Line($"sent {F(_netAt)} {peer} {n}");
        }
        // past the newest step: a slow server's step can jump the clock over several instants
        double newest = traffic.Hosts.Values.Select(h => h.Sim?.SteppedAt ?? double.MinValue).DefaultIfEmpty(double.MinValue).Max();
        if (!double.IsNaN(_next) && newest >= _next) _next = Math.Floor(newest / Every) * Every + Every;
        Flush();
        Net.ServerStats.Ran("check probe", t0);
    }

    // ---- the buses' doors (#2062 P6): every opening and shutting, where it happens and where it is drawn ----

    private readonly Dictionary<uint, bool> _doors = new();
    private int _doorEvents;
    // #2351: a bus or tram drawn near; on a real region (--seconds) its doors are asked for only then
    private bool _transitNear;

    /// <summary>The server: each bus's doors as its sim has them, at its step's time.</summary>
    // ---- the server's cars never drive through a parked car (#2062 P5) ----

    private Vector3 _parkAt, _parkAlong;
    private double _parkSince = double.NaN, _parkSeen = double.NaN, _parkLog;
    private float _parkClosest = float.MaxValue;
    private bool _parkDone;
    private readonly List<Vector3> _parkLine = new();
    private readonly HashSet<uint> _parkTooClose = new();
    /// <summary>
    /// A car's nose within this of the parked car's middle along it and across it (m) is in its body: the parked car's 4.5 m by 1.8 m,
    /// across widened by half the passing car's width. A car pulling round it passes closer than a radius would allow.
    /// </summary>
    private const float ParkAlong = 2.25f, ParkAcross = 1.8f;

    /// <summary>
    /// Once both clients are in: a car placed 80 m ahead of a server car near a player, on its lane, nose the traffic's way. From
    /// when it is one of the sim's obstacles (ServerTraffic.ParkedNear), no server car's nose comes inside its footprint
    /// (<see cref="ParkAlong"/> by <see cref="ParkAcross"/> round its middle: each stands short of it or pulls round it), and within 25 s one has come within 15 m. A car already within 50 m
    /// as it became an obstacle is not judged: it could not stop for a car that appeared in front of it.
    /// </summary>
    private void Parked(ServerTraffic.Host host, Traffic sim)
    {
        if (_parkDone || CmdArgs.Has("--noknock") || Vehicles.VehicleManager.Instance is not { } vehicles) return;
        if (double.IsNaN(_parkSince))
        {
            if (host.Bodies.Count < 2) return;
            for (int i = 0; i < sim.CarCount; i++)
            {
                var car = sim.CarAt(i);
                if (car.Speed < 6f || car.Holding) continue;
                // near a player: only those near are obstacles
                bool near = false;
                foreach (var f in host.World) near |= f.DistanceTo(car.Head) < 150f;
                if (!near) continue;
                if (sim.CarPath(i, 0f, 100f, 1f, _parkLine, out int head) < 85f || _parkLine.Count < head + 82) continue;
                _parkAt = _parkLine[head + 80];
                // along its lane, nose the way the traffic goes (a body's Rotation.Y turns -Z, its nose)
                var lane = _parkLine[head + 81] - _parkAt;
                _parkAlong = (lane with { Y = 0 }).Normalized();
                float parkYaw = vehicles.Origin.Frame.GridYawOf(_parkAt, Mathf.Atan2(-lane.X, -lane.Z));
                _parkSince = sim.SteppedAt;
                // kind 8: the catalog's first car
                vehicles.Place(new Vehicles.VehicleState((RideKind)8, host.Region.Origin.ToGlobal(_parkAt), parkYaw, Vector3.Zero, 100f, false, false, 0f,
                    Vehicles.VehicleState.Now), "park_check");
                Log($"park: a car placed 80 m ahead of car {car.Id} at {car.Speed:F1} m/s, on its lane");
                // for the pairing: the cars round it stop and pull out, which no dead reckoning foresees (tools/trafficnetcheck.py)
                var e = host.Region.Origin.ToGlobal(_parkAt).Ecef;
                Log($"parked at {F(sim.SteppedAt)} {F(e.X)} {F(e.Y)} {F(e.Z)}");
                return;
            }
            return;
        }
        var parked = vehicles.GetNodeOrNull<Vehicles.VehicleBody>("park_check");
        if (double.IsNaN(_parkSeen))
        {
            if (parked == null || !host.Parked.Contains(parked))
            {
                if (sim.SteppedAt - _parkSince > 15) { _parkDone = true; Log($"park: FAILED, the parked car {(parked == null ? "never came" : "never became an obstacle")}"); }
                return;
            }
            _parkSeen = sim.SteppedAt;
            for (int i = 0; i < sim.CarCount; i++)
                if (sim.CarAt(i) is var c && c.Head.DistanceTo(_parkAt) < 50f) _parkTooClose.Add(c.Id);
            Log($"park: an obstacle after {_parkSeen - _parkSince:F1} s; {_parkTooClose.Count} cars already within 50 m not judged");
            return;
        }
        for (int i = 0; i < sim.CarCount; i++)
        {
            var car = sim.CarAt(i);
            if (_parkTooClose.Contains(car.Id)) continue;
            float d = car.Head.DistanceTo(_parkAt);
            if (d < _parkClosest) _parkClosest = d;
            var rel = (car.Head - _parkAt) with { Y = 0 };
            float along = rel.Dot(_parkAlong), across = rel.Dot(new Vector3(-_parkAlong.Z, 0f, _parkAlong.X));
            if (Mathf.Abs(along) < ParkAlong && Mathf.Abs(across) < ParkAcross)
            {
                _parkDone = true;
                Log($"park: FAILED, car {car.Id} at {car.Speed:F1} m/s drove into the parked car ({along:F1} m along it, {across:F1} m across)");
                return;
            }
            if (d < 15f && sim.SteppedAt >= _parkLog)
            {
                _parkLog = sim.SteppedAt + 1;
                Log($"park: car {car.Id} {car.Speed:F1} m/s {d:F1} m from it");
            }
        }
        if (sim.SteppedAt - _parkSeen > 25)
        {
            _parkDone = true;
            Log(_parkClosest < 15f
                ? $"park: ok, the cars came within {_parkClosest:F1} m of the parked car's middle and none into it"
                : $"park: FAILED, no car came within 15 m of the parked car (closest {_parkClosest:F1} m)");
        }
    }

    private void Doors(Traffic sim)
    {
        for (int i = 0; i < sim.BusCount; i++)
        {
            var bus = sim.BusAt(i);
            if (_doors.TryGetValue(bus.Car.Id, out bool was) ? was == bus.Doors : !bus.Doors) { _doors[bus.Car.Id] = bus.Doors; continue; }
            _doors[bus.Car.Id] = bus.Doors;
            // (lag: how far the sim's time is behind the clock, catching up: the clock's now is when it was decided and sent)
            Log($"doors {F(sim.SteppedAt)} {bus.Car.Id} {(bus.Doors ? 1 : 0)} lag {F(sim.ClockBehind)} line {bus.Line} trip {bus.Trip} minute {F(sim.SteppedAt % 3600 / 60)}");
        }
        // the timetabled trams' too (#2062 P4)
        for (int i = 0; i < sim.TramCount; i++)
        {
            var tram = sim.TramAt(i);
            if (tram.Line < 0) continue;
            if (_doors.TryGetValue(tram.Car.Id, out bool was) ? was == tram.Doors : !tram.Doors) { _doors[tram.Car.Id] = tram.Doors; continue; }
            _doors[tram.Car.Id] = tram.Doors;
            Log($"doors {F(sim.SteppedAt)} {tram.Car.Id} {(tram.Doors ? 1 : 0)} lag {F(sim.ClockBehind)} tram line {tram.Line} trip {tram.Trip} minute {F(sim.SteppedAt % 3600 / 60)}");
        }
    }

    /// <summary>A client: each held bus's doors as it draws them, now.</summary>
    private void Doors(TrafficView view, double now)
    {
        foreach (uint id in view.Ids)
        {
            bool open = view.DoorsOpen(id);
            if (_doors.TryGetValue(id, out bool was) ? was == open : !open) { _doors[id] = open; continue; }
            _doors[id] = open;
            _doorEvents++;
            Log($"doors {F(now)} {id} {(open ? 1 : 0)}");
        }
    }

    /// <summary>
    /// With buses (<c>--busline</c>) or trams (<c>--seconds</c> on a world with tram lines, #2062 P4): the clients run this long (s of the
    /// simulation clock) for a trip to pass its stops.
    /// </summary>
    private static readonly double BusSeconds = CmdArgs.Double("--seconds") ?? (CmdArgs.Has("--busline") ? 420 : 0);

    /// <summary>
    /// #2208: what the game asks the traffic (a race pilot's <see cref="Traffic.CarsNear"/>, the trainer's
    /// <see cref="Traffic.MovingBodiesNear"/>, a crash log's <see cref="Traffic.Describe"/>) answers with the server's cars.
    /// </summary>
    private void Readers(Vector3 at)
    {
        if (Traffic.Current is not { } traffic) return;
        _readerAsks++;
        int cars = 0;
        foreach (var _ in traffic.CarsNear(at, Near)) cars++;
        traffic.MovingBodiesNear(at, Near, _bodies);
        // the bodies are the client's own walkers and riders too: a crash log names a car's
        string? what = null;
        foreach (var b in _bodies)
            if ((what = traffic.Describe(b.GetInstanceId())) != null) break;
        if (cars == 0 || _bodies.Count == 0 || what == null) _readerMisses++;
        if (_readerAsks == 20) Log($"readers sample: {cars} cars near, {_bodies.Count} bodies, first: {what}");
    }

    private double _netAt = double.NaN, _longest;

    public override void _Process(double delta)
    {
        if (_role == "server" || _done) return;
        _t += delta;
        if (_knock is { } knock) { Knock(knock); return; }
        if (_t > 200 + BusSeconds) { Finish(false, $"timed out: {_samples} instants with cars drawn, {_most} cars at most"); return; }
        if (TrafficNet.Instance is not { View: { } view } net || _local() is not { } me || ClockSync.Rtt > 0.25) return;
        double now = ClockSync.SimNow;
        _longest = Math.Max(_longest, delta);
        // #2717: once a second, the motion packets this client got and its longest frame since (a stall loses unreliable packets)
        if (Math.Floor(_netAt) != Math.Floor(now))
        {
            _netAt = now;
            Line($"got {F(now)} {Multiplayer.GetUniqueId()} {net.UnreliableIn} {_longest * 1000:F0}");
            _longest = 0;
        }
        _most = Math.Max(_most, view.Count);
        Doors(view, now);
        if (double.IsNaN(_next))
        {
            if (view.Count == 0) return;
            // the cars are in: a few seconds for the first paths and motions to settle
            _next = Math.Ceiling((now + 3) / Every) * Every;
            return;
        }
        if (now < _next) return;
        _next += Every;
        if (double.IsNaN(_started)) { _started = now; _bytesAtStart = net.BytesIn; }
        int drawn = 0;
        var body = me.GlobalPosition;
        foreach (uint id in view.Ids)
        {
            if (view.DrawnAt(id, now) is not { } at || at.DistanceTo(body) > (view.Transit(id) ? TransitNear : Near)) continue;
            _drawn++;
            _transitNear |= view.Transit(id);
            // held at the end of a path whose next one is late (a starved PC's reliable channel): counted, not compared
            if (view.PastPath(id, now)) { _past++; continue; }
            var p = view.Origin.ToGlobal(at).Ecef;
            Line($"drawn {F(now)} {id} {F(p.X)} {F(p.Y)} {F(p.Z)}");
            if (view.LookOf(id) is { } look && NewLook(id, look)) Line($"look {id} {look} {F(now)}");
            drawn++;
        }
        Flush();
        if (drawn > 0) Readers(body);
        if (drawn > 0) _samples++;
        if (_samples < Samples || BusSeconds > 0 && now - _started < BusSeconds) return;
        double secs = now - _started;
        int local = Traffic.Current?.CarCount ?? 0;
        Log($"bytes {net.BytesIn - _bytesAtStart} over {F(secs)} s = {(net.BytesIn - _bytesAtStart) / secs:F0} B/s, {_most} cars held at most, local cosmetic cars {local}; {_past} of {_drawn} samples past their path's end (the next path late)");
        // the fixture's bus line passes the clients' stop; on a real region no bus or tram may come near (Lausanne, #2351)
        bool doorsAsked = BusSeconds > 0 && (CmdArgs.Has("--busline") || _transitNear);
        if (doorsAsked) Log($"{_doorEvents} door openings and shuttings drawn");
        else if (BusSeconds > 0) Log("no bus or tram drawn near: the doors skipped");
        Log($"readers: {_readerMisses} of {_readerAsks} instants with cars drawn near missed by Traffic.CarsNear / MovingBodiesNear / Describe");
        bool readers = _readerAsks > 0 && _readerMisses <= _readerAsks / 50;
        bool ok = local == 0 && readers && (!doorsAsked || _doorEvents > 0);
        string why = $"{_samples} instants with cars drawn, local cars {local}, {_doorEvents} door events, readers missed {_readerMisses}/{_readerAsks}";
        // a then stands in a server car's way (#2062 P5): it must be knocked over, as by any vehicle
        if (_role == "a" && ok && BusSeconds == 0 && !CmdArgs.Has("--noknock"))
        {
            _knock = (why, _t);
            me.Announced += (what, _) => _knocked |= what == "RUN OVER!";
            Log("knock: stepping in front of a server car");
            return;
        }
        Finish(ok, why);
    }

    // ---- a knocked over by a server car (#2062 P5) ----

    private (string Why, double Since)? _knock;
    private bool _knocked;
    private double _stepAt = double.NegativeInfinity;
    private int _steps;

    /// <summary>
    /// Every 3 s until knocked: half a second ahead of a server car moving faster than 8 m/s (too close for it to stop for a's body,
    /// which it minds as the server sees it), as its path takes it. Knocked within 90 s, or failed.
    /// </summary>
    private void Knock((string Why, double Since) knock)
    {
        if (_knocked)
        {
            Log($"knock: knocked over after {_steps} steps");
            Finish(true, knock.Why + $", knocked over by a server car after {_steps} steps");
            return;
        }
        if (_t - knock.Since > 90) { Finish(false, knock.Why + $", never knocked over in {_steps} steps"); return; }
        if (_t - _stepAt < 3 || _local() is not { } me || Traffic.Current is not { } traffic) return;
        foreach (var c in traffic.CarsNear(me.GlobalPosition, 300f))
        {
            if (c.Holding || c.Vel.Length() < 8f) continue;
            _stepAt = _t;
            _steps++;
            me.GlobalPosition = c.Path[0] + Vector3.Up * 0.3f;
            me.Velocity = Vector3.Zero;
            Log($"knock: step {_steps} at {F(ClockSync.SimNow)} in front of a car at {c.Vel.Length():F1} m/s");
            return;
        }
    }
}
