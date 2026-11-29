using System.Collections.Generic;
using System.Globalization;
using Godot;
using UnitSport.Core;

namespace UnitSport.Net;

/// <summary>
/// <c>--trafficnetproto N[,sync|batch[,hz]] [--tpdelay s] [--seconds S]</c> (#2062 phase 1, <c>tools/trafficnetproto.sh</c>):
/// a measurement prototype for traffic the server runs. The server moves <c>N</c> vehicles round circles (radius 10-200 m,
/// a lateral pull of at most 4 m/s²) and replicates them to every client, one of two ways:
/// <list type="bullet">
/// <item><b>sync</b>: one node per vehicle with its own <see cref="MultiplayerSynchronizer"/> (<see cref="TrafficNetProtoCar"/>),
/// as a replicated body is today: three ECEF doubles, an ENU velocity, a true heading, the state's server time.</item>
/// <item><b>batch</b>: no node per vehicle; one unreliable RPC per peer per interval with every vehicle's state packed in
/// 20 bytes (id, kind, flags, the ENU offset from an ECEF anchor in floats, heading, speed), at most
/// <see cref="PerPacket"/> to a packet.</item>
/// </list>
/// A client interpolates each vehicle (Hermite between the two states round its render time, <c>--tpdelay</c> behind the
/// server clock, 2 intervals by default) and compares the picture with where the vehicle truly is (the motion is analytic,
/// the same on every peer), and prints what it received a second (ENet bytes and packets), the states a second and the
/// error. Nothing is drawn; the server's own cost a send is printed every 5 s.
/// </summary>
public partial class TrafficNetProto : Node
{
    public const string NodeName = "TrafficNetProto";
    public const int PerPacket = 60;
    public static bool Requested => CmdArgs.Has("--trafficnetproto");

    private readonly bool _server;
    private readonly int _count;
    private readonly bool _batch;
    private readonly float _hz;
    private readonly double _delay;
    private readonly double _seconds = CmdArgs.Double("--seconds") ?? 20;
    private MultiplayerSpawner? _spawner;
    private readonly List<TrafficNetProtoCar> _cars = new();
    private double _sendTimer;
    private long _sendTicks, _sendTicksUs;
    private double _reportAt;

    // a made-up ECEF anchor near Geneva: the doubles are the size real ones are
    private const double AX = 4_353_000.0, AY = 462_000.0, AZ = 4_621_000.0;

    public TrafficNetProto(bool server)
    {
        Name = NodeName;
        _server = server;
        string[] parts = (CmdArgs.Value("--trafficnetproto", notFlag: true) ?? "50").Split(',');
        _count = int.Parse(parts[0], CultureInfo.InvariantCulture);
        _batch = parts.Length > 1 && parts[1] == "batch";
        _hz = parts.Length > 2 ? float.Parse(parts[2], CultureInfo.InvariantCulture) : 10f;
        _delay = CmdArgs.Double("--tpdelay") ?? 2.0 / _hz;
    }

    private void Log(string what) => GD.Print($"[trafficnetproto {(_server ? "server" : "client")}] {what}");

    // ---- the truth ----------------------------------------------------------------------

    /// <summary>Where vehicle <paramref name="i"/> is at server time <paramref name="t"/> (m from the anchor) and its velocity.</summary>
    public static (Vector3 Pos, Vector3 Vel) Truth(int i, double t)
    {
        float r = 10f + i * 37 % 190;
        float s = Mathf.Min(5f + i * 13 % 26, Mathf.Sqrt(4f * r));
        var c = new Vector3(i % 12 * 400f - 2400f, 0f, i / 12 % 12 * 400f - 2400f);
        double th = i * 0.7 + s * t / r;
        float cs = (float)System.Math.Cos(th), sn = (float)System.Math.Sin(th);
        return (c + new Vector3(r * cs, 0f, r * sn), new Vector3(-s * sn, 0f, s * cs));
    }

    // ---- server -------------------------------------------------------------------------

    public override void _Ready()
    {
        Log($"{_count} vehicles, {(_batch ? "batch" : "sync")}, {_hz:F0} Hz, delay {_delay:F3} s");
        if (_batch) return;
        _spawner = new MultiplayerSpawner
        {
            Name = "Spawner", SpawnPath = new NodePath(".."),
            SpawnFunction = Callable.From((Variant data) =>
            {
                var car = TrafficNetProtoCar.Create(data.AsInt32(), _hz);
                _cars.Add(car);
                return (Node)car;
            }),
        };
        AddChild(_spawner);
        if (_server) for (int i = 0; i < _count; i++) _spawner.Spawn(i);
    }

    public override void _Process(double delta)
    {
        if (_server) ServerTick(delta);
        else ClientTick();
    }

    private void ServerTick(double delta)
    {
        double now = ClockSync.ServerNow;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!_batch)
        {
            foreach (var car in _cars)
            {
                var (p, v) = Truth(car.Index, now);
                car.NetX = AX + p.X; car.NetY = AY + p.Y; car.NetZ = AZ + p.Z;
                car.NetVel = v; car.NetYaw = Mathf.Atan2(v.X, v.Z); car.NetTime = now;
            }
        }
        else
        {
            _sendTimer -= delta;
            if (_sendTimer <= 0)
            {
                _sendTimer += 1.0 / _hz;
                if (_sendTimer < 0) _sendTimer = 0;
                for (int from = 0; from < _count; from += PerPacket)
                {
                    byte[] packet = Pack(now, from, System.Math.Min(_count, from + PerPacket));
                    foreach (int peer in Multiplayer.GetPeers()) RpcId(peer, MethodName.Snap, packet);
                }
            }
        }
        _sendTicks++;
        _sendTicksUs += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1_000_000 / System.Diagnostics.Stopwatch.Frequency;
        if (now >= _reportAt)
        {
            _reportAt = now + 5;
            if (_sendTicks > 0) Log(string.Create(CultureInfo.InvariantCulture,
                $"server cost {_sendTicksUs / (double)_sendTicks:F1} us a frame over {_sendTicks} frames, peers {Multiplayer.GetPeers().Length}"));
            _sendTicks = _sendTicksUs = 0;
        }
    }

    private static byte[] Pack(double now, int from, int to)
    {
        var buf = new byte[8 + 24 + 2 + (to - from) * 20];
        var w = new System.IO.BinaryWriter(new System.IO.MemoryStream(buf));
        w.Write(now); w.Write(AX); w.Write(AY); w.Write(AZ); w.Write((ushort)(to - from));
        for (int i = from; i < to; i++)
        {
            var (p, v) = Truth(i, now);
            w.Write((ushort)i); w.Write((byte)0); w.Write((byte)0);
            w.Write(p.X); w.Write(p.Y); w.Write(p.Z);
            w.Write((short)Mathf.RoundToInt(Mathf.Atan2(v.X, v.Z) / Mathf.Pi * 32767f));
            w.Write((ushort)Mathf.RoundToInt(v.Length() * 100f));
        }
        return buf;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
    private void Snap(byte[] packet)
    {
        if (!double.IsNaN(_measureFrom)) _payload += packet.Length;
        var r = new System.IO.BinaryReader(new System.IO.MemoryStream(packet));
        double t = r.ReadDouble();
        r.ReadDouble(); r.ReadDouble(); r.ReadDouble();
        int n = r.ReadUInt16();
        for (int k = 0; k < n; k++)
        {
            int id = r.ReadUInt16(); r.ReadByte(); r.ReadByte();
            var p = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float yaw = r.ReadInt16() / 32767f * Mathf.Pi, speed = r.ReadUInt16() / 100f;
            Push(id, t, p, new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)) * speed);
        }
    }

    // ---- client -------------------------------------------------------------------------

    private struct State { public double T; public Vector3 P, V; }
    private readonly Dictionary<int, (State A, State B)> _states = new();
    private long _received, _payload;
    private double _measureFrom = double.NaN, _firstState = double.NaN;
    private readonly List<float> _errors = new();
    private int _extrapolated, _samples;
    private bool _done;

    private void Push(int id, double t, Vector3 p, Vector3 v)
    {
        var s = new State { T = t, P = p, V = v };
        if (_states.TryGetValue(id, out var pair))
        {
            if (t <= pair.B.T) return;
            _states[id] = (pair.B, s);
        }
        else _states[id] = (s, s);
        if (double.IsNaN(_firstState)) _firstState = ClockSync.LocalNow;
        if (!double.IsNaN(_measureFrom)) _received++;
    }

    private readonly Dictionary<int, double> _lastSync = new();

    private void ClientTick()
    {
        if (_done) return;
        foreach (var car in _cars)
        {
            if (!IsInstanceValid(car) || car.NetTime == 0) continue;
            if (_lastSync.TryGetValue(car.Index, out double last) && last == car.NetTime) continue;
            _lastSync[car.Index] = car.NetTime;
            Push(car.Index, car.NetTime, new Vector3((float)(car.NetX - AX), (float)(car.NetY - AY), (float)(car.NetZ - AZ)), car.NetVel);
        }
        // (with no vehicles, the baseline: from the clock's sync)
        if (_count == 0 && double.IsNaN(_firstState) && ClockSync.Synced) _firstState = ClockSync.LocalNow;
        if (double.IsNaN(_firstState) || !ClockSync.Synced) return;
        double local = ClockSync.LocalNow;
        var host = (Multiplayer.MultiplayerPeer as ENetMultiplayerPeer)?.Host;
        if (double.IsNaN(_measureFrom))
        {
            // the spawns and the clock settle: the first sync comes while the client still loads (an RTT of seconds), and the
            // offset refines from there, so the picture is judged only once a fast ping has set it
            if (local - _firstState < 3 || ClockSync.Rtt > 0.05) return;
            _measureFrom = local;
            host?.PopStatistic(ENetConnection.HostStatistic.ReceivedData);
            host?.PopStatistic(ENetConnection.HostStatistic.ReceivedPackets);
            return;
        }
        double tr = ClockSync.ServerNow - _delay;
        foreach (var (id, (a, b)) in _states)
        {
            Vector3 at;
            if (tr >= b.T || a.T == b.T) { at = b.P + b.V * (float)System.Math.Min(tr - b.T, 0.25); if (tr > b.T) _extrapolated++; }
            else if (tr <= a.T) at = a.P;
            else
            {
                float h = (float)(b.T - a.T), u = (float)((tr - a.T) / (b.T - a.T));
                float u2 = u * u, u3 = u2 * u;
                at = (2 * u3 - 3 * u2 + 1) * a.P + (u3 - 2 * u2 + u) * h * a.V + (-2 * u3 + 3 * u2) * b.P + (u3 - u2) * h * b.V;
            }
            _samples++;
            if (_errors.Count < 2_000_000) _errors.Add((at - Truth(id, tr).Pos).Length());
        }
        if (local - _measureFrom < _seconds) return;
        double secs = local - _measureFrom;
        double bytes = host?.PopStatistic(ENetConnection.HostStatistic.ReceivedData) ?? 0;
        double packets = host?.PopStatistic(ENetConnection.HostStatistic.ReceivedPackets) ?? 0;
        _errors.Sort();
        float mean = 0; foreach (float e in _errors) mean += e;
        mean /= System.Math.Max(1, _errors.Count);
        float p99 = _errors.Count > 0 ? _errors[(int)(_errors.Count * 0.99f)] : 0, max = _errors.Count > 0 ? _errors[^1] : 0;
        _done = true;
        Log(string.Create(CultureInfo.InvariantCulture,
            $"RESULT: ok ({_count} vehicles, {(_batch ? "batch" : "sync")}, {_hz:F0} Hz, delay {_delay:F3} s: received {bytes / secs:F0} B/s in {packets / secs:F0} packets/s, "
            + $"payload {_payload / secs:F0} B/s, {_received / secs:F0} states/s for {_states.Count} vehicles, error mean {mean:F3} m p99 {p99:F3} m max {max:F3} m, extrapolated {100.0 * _extrapolated / System.Math.Max(1, _samples):F1} % of {_samples} samples, rtt {ClockSync.Rtt * 1000:F1} ms)"));
        GetTree().Quit(0);
    }
}
