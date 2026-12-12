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
            if (sim.CarCount + sim.BusCount + sim.TramCount == 0) continue;
            double at = sim.SteppedAt;
            if (double.IsNaN(_next)) _next = Math.Ceiling(at / Every) * Every;
            if (at < _next) continue;
            var origin = host.Region.Origin;
            for (int i = 0; i < sim.CarCount; i++)
            {
                var car = sim.CarAt(i);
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
        // past the newest step: a slow server's step can jump the clock over several instants
        double newest = traffic.Hosts.Values.Select(h => h.Sim?.SteppedAt ?? double.MinValue).DefaultIfEmpty(double.MinValue).Max();
        if (!double.IsNaN(_next) && newest >= _next) _next = Math.Floor(newest / Every) * Every + Every;
        Flush();
        Net.ServerStats.Ran("check probe", t0);
    }

    // ---- the buses' doors (#2062 P6): every opening and shutting, where it happens and where it is drawn ----

    private readonly Dictionary<uint, bool> _doors = new();
    private int _doorEvents;

    /// <summary>The server: each bus's doors as its sim has them, at its step's time.</summary>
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

    public override void _Process(double delta)
    {
        if (_role == "server" || _done) return;
        _t += delta;
        if (_t > 200 + BusSeconds) { Finish(false, $"timed out: {_samples} instants with cars drawn, {_most} cars at most"); return; }
        if (TrafficNet.Instance is not { View: { } view } net || _local() is not { } me || ClockSync.Rtt > 0.25) return;
        double now = ClockSync.SimNow;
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
            // held at the end of a path whose next one is late (a starved PC's reliable channel): counted, not compared
            if (view.PastPath(id, now)) { _past++; continue; }
            var p = view.Origin.ToGlobal(at).Ecef;
            Line($"drawn {F(now)} {id} {F(p.X)} {F(p.Y)} {F(p.Z)}");
            drawn++;
        }
        Flush();
        if (drawn > 0) Readers(body);
        if (drawn > 0) _samples++;
        if (_samples < Samples || BusSeconds > 0 && now - _started < BusSeconds) return;
        double secs = now - _started;
        int local = Traffic.Current?.CarCount ?? 0;
        Log($"bytes {net.BytesIn - _bytesAtStart} over {F(secs)} s = {(net.BytesIn - _bytesAtStart) / secs:F0} B/s, {_most} cars held at most, local cosmetic cars {local}; {_past} of {_drawn} samples past their path's end (the next path late)");
        if (BusSeconds > 0) Log($"{_doorEvents} door openings and shuttings drawn");
        Log($"readers: {_readerMisses} of {_readerAsks} instants with cars drawn near missed by Traffic.CarsNear / MovingBodiesNear / Describe");
        bool readers = _readerAsks > 0 && _readerMisses <= _readerAsks / 50;
        Finish(local == 0 && readers && (BusSeconds == 0 || _doorEvents > 0),
            $"{_samples} instants with cars drawn, local cars {local}, {_doorEvents} door events, readers missed {_readerMisses}/{_readerAsks}");
    }
}
