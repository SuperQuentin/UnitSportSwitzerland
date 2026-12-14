using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using UnitSport.Core;

namespace UnitSport.Net;

/// <summary>
/// <c>--trafficnetproto N[,mode[,hz]] [--tpdelay s] [--seconds S]</c> (#2062, <c>tools/trafficnetproto.sh</c>): a measurement
/// prototype for traffic the server runs. The server drives <c>N</c> vehicles round circles (radius 10-200 m, the path both
/// sides know) in stop-and-go: pulling away at up to 2.2 m/s² easing into a cruise, a following car's wobble, braking at
/// 2.5-4 m/s² to a stand, waiting 4-20 s, lane changes of 3.2 m over 4 s. The motion is a table both sides build from the
/// vehicle's index (10 ms steps, 120 s, looped), so the client can compare what it draws with the truth. Modes:
/// <list type="bullet">
/// <item><b>sync</b>: one node per vehicle with its own <see cref="MultiplayerSynchronizer"/> (<see cref="TrafficNetProtoCar"/>),
/// as a replicated body is today, at <c>hz</c>.</item>
/// <item><b>batch</b>: <see cref="TrafficWire"/> states, every vehicle at <c>hz</c>.</item>
/// <item><b>tiers</b>: states at <see cref="TrafficInterest"/>'s rates: 10 Hz near, every third round far.</item>
/// <item><b>path</b>: dead reckoning along the path (<see cref="TrafficMotion"/>): a path record (reliable) carrying the next
/// <see cref="PathAheadM"/> m of the vehicle's line as geometry (<see cref="TrafficPath.Simplify"/>, no lane graph on the
/// client), renewed when the stretch the peer holds runs short; motion records (unreliable) when the peer's prediction would
/// drift past its tolerance, and keep-alives.</item>
/// </list>
/// Which tier a vehicle is in is set by its index, as if its distance from the client's body were: one in ten "touch"
/// (20 m: what can collide), three in ten "near" (100 m), the rest "far" (400 m). A client draws snapshot modes through
/// <see cref="TrafficTrack"/> (render time <c>--tpdelay</c> behind the server clock, 2 intervals by default; far tiers 3
/// intervals) and the path mode at the server clock's now, a correction eased over <see cref="TrafficMotion.Ease"/>. It
/// prints the bytes it received a second (ENet, and the payload by block) and the error against the truth per tier.
/// </summary>
public partial class TrafficNetProto : Node
{
    public const string NodeName = "TrafficNetProto";
    public static bool Requested => CmdArgs.Has("--trafficnetproto");

    /// <summary>The stretch a path record carries (m from 10 m behind the vehicle), and its tolerance (the lane's own simplification).</summary>
    public const float PathAheadM = 230f, PathBehindM = 10f, PathTolerance = 0.05f;

    /// <summary>A new stretch goes once the one the peer holds has less than this left (m, or s at the vehicle's speed).</summary>
    public const float PathRenewM = 60f, PathRenewS = 6f;

    /// <summary>The next stretch of a vehicle's circle as the server would cut it from its lane: points each metre, simplified.</summary>
    private static (float S0, Vector3[] Points) PathAhead(Profile p, float s)
    {
        float s0 = s - PathBehindM;
        int n = (int)(PathAheadM + PathBehindM) + 1;
        var line = new Vector3[n];
        for (int k = 0; k < n; k++) line[k] = p.Place(s0 + k, 0f).Pos;
        return (s0, TrafficPath.Simplify(line, PathTolerance));
    }

    private static float PathLength(Vector3[] points)
    {
        float l = 0f;
        for (int k = 1; k < points.Length; k++) l += points[k].DistanceTo(points[k - 1]);
        return l;
    }

    private enum Mode { Sync, Batch, Tiers, Path }

    private readonly bool _server;
    private readonly int _count;
    private readonly Mode _mode;
    private readonly float _hz;
    private readonly double _delay;
    private readonly double _seconds = CmdArgs.Double("--seconds") ?? 20;
    private MultiplayerSpawner? _spawner;
    private readonly List<TrafficNetProtoCar> _cars = new();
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
        _mode = parts.Length > 1 ? parts[1] switch { "sync" => Mode.Sync, "tiers" => Mode.Tiers, "path" => Mode.Path, _ => Mode.Batch } : Mode.Batch;
        _hz = parts.Length > 2 ? float.Parse(parts[2], CultureInfo.InvariantCulture) : 10f;
        _delay = CmdArgs.Double("--tpdelay") ?? 2.0 / _hz;
        _profiles = new Profile[_count];
        for (int i = 0; i < _count; i++) _profiles[i] = Profile.Build(i);
    }

    private void Log(string what) => GD.Print($"[trafficnetproto {(_server ? "server" : "client")}] {what}");

    // ---- the truth ----------------------------------------------------------------------

    /// <summary>A vehicle's motion over <see cref="Length"/> s at 10 ms steps: distance along its circle, speed, acceleration, lateral.</summary>
    private sealed class Profile
    {
        public const double Step = 0.01, Length = 120;
        public readonly float[] S, V, A, Lat, LatRate;
        public readonly float Radius;
        public readonly Vector3 Centre;

        private Profile(int i)
        {
            Radius = 10f + i * 37 % 190;
            Centre = new Vector3(i % 12 * 400f - 2400f, 0f, i / 12 % 12 * 400f - 2400f);
            int n = (int)(Length / Step) + 1;
            S = new float[n]; V = new float[n]; A = new float[n]; Lat = new float[n]; LatRate = new float[n];
        }

        public static Profile Build(int i)
        {
            var p = new Profile(i);
            var rng = new Random(i * 7919 + 1);
            float cruise = Mathf.Min(8f + i * 13 % 22, Mathf.Sqrt(3f * p.Radius));
            double s = 0, v = rng.NextDouble() * cruise, lat = 0;
            int phase = 0;   // 0 drive, 1 brake, 2 stand
            double until = 8 + rng.NextDouble() * 17, brake = 2.5 + rng.NextDouble() * 1.5, wobble = 6 + i % 5;
            double laneAt = 5 + rng.NextDouble() * 20, laneFrom = 0, laneTo = 0, laneStart = -100;
            for (int k = 0; k < p.S.Length; k++)
            {
                double t = k * Step, a;
                if (phase == 0 && t >= until) phase = 1;
                if (phase == 0) a = 2.2 * (1 - Math.Pow(v / cruise, 4)) + 0.4 * Math.Sin(2 * Math.PI * t / wobble);
                else if (phase == 1)
                {
                    a = -brake;
                    if (v + a * Step <= 0) { phase = 2; until = t + 4 + rng.NextDouble() * 16; a = -v / Step; }
                }
                else
                {
                    a = 0;
                    if (t >= until) { phase = 0; until = t + 8 + rng.NextDouble() * 17; }
                }
                if (t >= laneAt && phase == 0) { laneFrom = lat; laneTo = lat > 1 ? 0 : 3.2; laneStart = t; laneAt = t + 20 + rng.NextDouble() * 20; }
                double u = Math.Clamp((t - laneStart) / 4.0, 0, 1);
                double newLat = laneFrom + (laneTo - laneFrom) * (1 - Math.Cos(Math.PI * u)) / 2;
                p.S[k] = (float)s; p.V[k] = (float)v; p.A[k] = (float)a; p.Lat[k] = (float)lat;
                p.LatRate[k] = (float)((newLat - lat) / Step);
                v = Math.Max(0, v + a * Step);
                s += v * Step;
                lat = newLat;
            }
            return p;
        }

        /// <summary>Distance, speed, acceleration, lateral and its rate at time <paramref name="t"/> (looped; the distance carries on).</summary>
        public (float S, float V, float A, float Lat, float LatRate) At(double t)
        {
            double loops = Math.Floor(t / Length);
            double x = (t - loops * Length) / Step;
            int k = Math.Min((int)x, S.Length - 2);
            float f = (float)(x - k);
            float s = Mathf.Lerp(S[k], S[k + 1], f) + (float)loops * S[^1];
            return (s, Mathf.Lerp(V[k], V[k + 1], f), A[k], Mathf.Lerp(Lat[k], Lat[k + 1], f), LatRate[k]);
        }

        /// <summary>Where a distance along the circle and a lateral offset (outward) put the vehicle, and its heading there.</summary>
        public (Vector3 Pos, float Yaw) Place(float s, float lat)
        {
            float th = s / Radius;
            var radial = new Vector3(Mathf.Cos(th), 0f, Mathf.Sin(th));
            var dir = new Vector3(-Mathf.Sin(th), 0f, Mathf.Cos(th));
            return (Centre + radial * (Radius + lat), Mathf.Atan2(-dir.X, -dir.Z));
        }
    }

    private readonly Profile[] _profiles;

    /// <summary>Where vehicle <paramref name="i"/> truly is at server time <paramref name="t"/>.</summary>
    private Vector3 Truth(int i, double t)
    {
        var p = _profiles[i];
        var m = p.At(t);
        return p.Place(m.S, m.Lat).Pos;
    }

    /// <summary>The tier a vehicle is in, as a distance from the client's body (m).</summary>
    private static float FromBody(int i) => (i % 10) switch { 0 => 20f, 1 or 2 or 3 => 100f, _ => 400f };

    private static int Tier(int i) => FromBody(i) <= TrafficMotion.TouchM ? 0 : FromBody(i) <= TrafficInterest.NearM ? 1 : 2;

    // ---- server -------------------------------------------------------------------------

    public override void _Ready()
    {
        Log($"{_count} vehicles, {_mode}, {_hz:F0} Hz, delay {_delay:F3} s");
        if (_mode != Mode.Sync) return;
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

    private double _sendTimer;
    private long _round;
    private readonly TrafficWire.State[] _pack = new TrafficWire.State[256];
    private readonly List<TrafficWire.Motion> _due = new();
    private TrafficWire.Motion[] _sent = Array.Empty<TrafficWire.Motion>();
    private double[] _sentAt = Array.Empty<double>(), _pathAt = Array.Empty<double>();
    private byte[] _epoch = Array.Empty<byte>();

    private TrafficWire.State StateOf(int i, double now)
    {
        var p = _profiles[i];
        var m = p.At(now);
        var (pos, yaw) = p.Place(m.S, m.Lat);
        return new TrafficWire.State((uint)i, pos, yaw, 0f, m.V, TrafficWire.Flags.None);
    }

    private void Send(byte[] packet, bool reliable)
    {
        foreach (int peer in Multiplayer.GetPeers())
            if (reliable) RpcId(peer, MethodName.Reliable, packet);
            else RpcId(peer, MethodName.Snap, packet);
    }

    private void ServerTick(double delta)
    {
        double now = ClockSync.ServerNow;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_mode == Mode.Sync)
        {
            foreach (var car in _cars)
            {
                var s = StateOf(car.Index, now);
                car.NetX = AX + s.Offset.X; car.NetY = AY + s.Offset.Y; car.NetZ = AZ + s.Offset.Z;
                car.NetVel = TrafficTrack.Forward(s.Yaw, 0f) * s.Speed; car.NetYaw = s.Yaw; car.NetTime = now;
            }
        }
        else if (_mode == Mode.Path) PathTick(now);
        else
        {
            _sendTimer -= delta;
            float hz = _mode == Mode.Tiers ? TrafficInterest.RoundsPerSecond : _hz;
            if (_sendTimer <= 0)
            {
                _sendTimer += 1.0 / hz;
                if (_sendTimer < 0) _sendTimer = 0;
                int n = 0;
                for (int i = 0; i < _count; i++)
                {
                    if (_mode == Mode.Tiers && !TrafficInterest.Due((uint)i, _round, FromBody(i))) continue;
                    _pack[n++] = StateOf(i, now);
                    if (n == TrafficWire.MaxStates) { SendStates(now, n); n = 0; }
                }
                if (n > 0) SendStates(now, n);
                _round++;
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

    private void SendStates(double now, int n)
    {
        var buf = new byte[TrafficWire.Size(TrafficWire.Block.States, n)];
        TrafficWire.WriteStates(buf, now, AX, AY, AZ, 0, _pack.AsSpan(0, n));
        Send(buf, reliable: false);
    }

    /// <summary>The path mode, every frame: a new path where one is due, a motion where the peer's prediction drifts.</summary>
    private void PathTick(double now)
    {
        if (Multiplayer.GetPeers().Length == 0) return;
        if (_sent.Length != _count)
        {
            _sent = new TrafficWire.Motion[_count];
            _sentAt = new double[_count];
            _pathAt = new double[_count];
            _epoch = new byte[_count];
            Array.Fill(_sentAt, double.NegativeInfinity);
            Array.Fill(_pathAt, double.NegativeInfinity);
        }
        var paths = new List<TrafficWire.Path>();
        _due.Clear();
        for (int i = 0; i < _count; i++)
        {
            var p = _profiles[i];
            var m = p.At(now);
            // a new stretch once what the peer holds runs short (_pathAt holds where the last one ends, a route distance)
            bool repath = m.S > _pathAt[i] - Math.Max(PathRenewM, PathRenewS * m.V);
            if (repath)
            {
                _epoch[i]++;
                var path = PathAhead(p, m.S);
                _pathAt[i] = path.S0 + PathLength(path.Points);
                paths.Add(new TrafficWire.Path((uint)i, _epoch[i], path.S0, path.Points));
            }
            // (the profile's lateral is outward from the circle, which is left of the way round: the wire's is right of the line)
            var here = new TrafficWire.Motion((uint)i, _epoch[i], TrafficWire.Flags.None, m.S, m.V, m.A, -m.Lat, -m.LatRate);
            if (!repath && !double.IsNegativeInfinity(_sentAt[i]) && !TrafficMotion.Due(_sent[i].At(_sentAt[i]), here.At(now), FromBody(i))) continue;
            _sent[i] = TrafficWire.Quantize(here);
            _sentAt[i] = now;
            _due.Add(here);
        }
        // paths in blocks under the MTU (a block of one path whatever its size)
        for (int from = 0; from < paths.Count;)
        {
            int to = from + 1, size = TrafficWire.HeaderBytes + TrafficWire.PathBytes(paths[from]);
            while (to < paths.Count && size + TrafficWire.PathBytes(paths[to]) <= TrafficWire.MaxPacket) size += TrafficWire.PathBytes(paths[to++]);
            var arr = paths.GetRange(from, to - from).ToArray();
            var buf = new byte[TrafficWire.PathsSize(arr)];
            TrafficWire.WritePaths(buf, now, AX, AY, AZ, 0, arr);
            Send(buf, reliable: true);
            from = to;
        }
        for (int from = 0; from < _due.Count; from += TrafficWire.MaxMotions)
        {
            int n = Math.Min(TrafficWire.MaxMotions, _due.Count - from);
            var buf = new byte[TrafficWire.Size(TrafficWire.Block.Motions, n)];
            TrafficWire.WriteMotions(buf, now, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_due).Slice(from, n));
            Send(buf, reliable: false);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
    private void Snap(byte[] packet) => Receive(packet);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Reliable(byte[] packet) => Receive(packet);

    // ---- client -------------------------------------------------------------------------

    private readonly Dictionary<int, TrafficTrack> _tracks = new();
    private readonly Dictionary<int, Reckoned> _reckoned = new();
    private readonly long[] _payload = new long[6];
    private long _received;
    private double _measureFrom = double.NaN, _firstState = double.NaN;
    private readonly List<float>[] _errors = { new(), new(), new() };
    private int _extrapolated, _samples;
    private bool _done;

    /// <summary>A path-mode vehicle on the client: the motion it predicts from, and the correction still being eased out.</summary>
    private sealed class Reckoned
    {
        public TrafficMotion.Motion Motion;
        public byte Epoch;
        public TrafficPath? Path, Before;
        public float OffS, OffLat;
        public double OffAt;
        public bool Has;
    }

    private void Receive(byte[] packet)
    {
        if (TrafficWire.ReadHeader(packet) is not { } h) return;
        if (!double.IsNaN(_measureFrom)) _payload[(int)h.Block] += packet.Length;
        if (h.Block == TrafficWire.Block.States)
            for (int k = 0; k < h.Count; k++)
            {
                var s = TrafficWire.ReadState(packet, k);
                Push((int)s.Id, h.Time, s.Offset, s.Yaw, s.Speed);
            }
        else if (h.Block == TrafficWire.Block.Paths)
            foreach (var p in TrafficWire.ReadPaths(packet, h.Count))
            {
                var r = Of((int)p.Id);
                (r.Before, r.Path) = (r.Path, new TrafficPath(p.S0, p.Epoch, p.Points));
            }
        else if (h.Block == TrafficWire.Block.Motions)
            for (int k = 0; k < h.Count; k++)
            {
                var m = TrafficWire.ReadMotion(packet, k);
                Reckon((int)m.Id, m, h.Time);
            }
    }

    private Reckoned Of(int id)
    {
        if (!_reckoned.TryGetValue(id, out var r)) _reckoned[id] = r = new Reckoned();
        return r;
    }

    private void Reckon(int id, TrafficWire.Motion m, double t)
    {
        var r = Of(id);
        var fresh = m.At(t);
        if (r.Has && t <= r.Motion.T) return;
        if (r.Has)
        {
            // ease from what is drawn now to the fresh prediction: the gap goes into the offset and decays
            double now = ClockSync.ServerNow;
            var (os, _, olat) = TrafficMotion.Predict(r.Motion, now);
            var (ns, _, nlat) = TrafficMotion.Predict(fresh, now);
            float decay = Decay(r, now);
            float dS = os + r.OffS * decay - ns, dLat = olat + r.OffLat * decay - nlat;
            if (Mathf.Abs(dS) > TrafficMotion.SnapMetres) dS = dLat = 0f;
            (r.OffS, r.OffLat, r.OffAt) = (dS, dLat, now);
        }
        (r.Motion, r.Epoch, r.Has) = (fresh, m.Epoch, true);
        if (double.IsNaN(_firstState)) _firstState = ClockSync.LocalNow;
        if (!double.IsNaN(_measureFrom)) _received++;
    }

    private static float Decay(Reckoned r, double now) => Mathf.Clamp(1f - (float)(now - r.OffAt) / TrafficMotion.Ease, 0f, 1f);

    private void Push(int id, double t, Vector3 p, float yaw, float speed)
    {
        if (!_tracks.TryGetValue(id, out var track)) _tracks[id] = track = new TrafficTrack();
        if (t <= track.Newest) return;
        track.Push(t, p, yaw, 0f, speed, jumped: false);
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
            var v = car.NetVel;
            Push(car.Index, car.NetTime, new Vector3((float)(car.NetX - AX), (float)(car.NetY - AY), (float)(car.NetZ - AZ)), car.NetYaw, v.Length());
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
        double serverNow = ClockSync.ServerNow;
        if (_mode == Mode.Path)
            foreach (var (id, r) in _reckoned)
            {
                if (!r.Has || r.Path is not { } path) continue;
                var (s, _, lat) = TrafficMotion.Predict(r.Motion, serverNow);
                float decay = Decay(r, serverNow);
                float along = s + r.OffS * decay;
                // the newest stretch that covers it (a motion may run ahead of its path's record on the other channel)
                if ((along < path.S0 || along > path.End) && r.Before is { } before && along >= before.S0 && along <= before.End) path = before;
                var at = path.At(along, lat + r.OffLat * decay).Pos;
                Sample(id, at, serverNow);
            }
        else
            foreach (var (id, track) in _tracks)
            {
                // far tiers get one more interval of delay: their states come every third round
                double tr = serverNow - _delay * (_mode == Mode.Tiers && Tier(id) == 2 ? 1.5 * TrafficInterest.Every(400f) / 2.0 : 1.0);
                if (!track.At(tr, out var at, out _, out _)) continue;
                if (tr > track.Newest) _extrapolated++;
                Sample(id, at, tr);
            }
        if (local - _measureFrom < _seconds) return;
        double secs = local - _measureFrom;
        double bytes = host?.PopStatistic(ENetConnection.HostStatistic.ReceivedData) ?? 0;
        double packets = host?.PopStatistic(ENetConnection.HostStatistic.ReceivedPackets) ?? 0;
        var tiers = new System.Text.StringBuilder();
        string[] names = { "touch", "near", "far" };
        for (int k = 0; k < 3; k++)
        {
            var e = _errors[k];
            if (e.Count == 0) continue;
            e.Sort();
            double mean = 0; foreach (float x in e) mean += x;
            mean /= e.Count;
            tiers.Append(string.Create(CultureInfo.InvariantCulture, $"; {names[k]} mean {mean:F3} p99 {e[(int)(e.Count * 0.99)]:F3} max {e[^1]:F3} m"));
        }
        _done = true;
        Log(string.Create(CultureInfo.InvariantCulture,
            $"RESULT: ok ({_count} vehicles, {_mode}, {_hz:F0} Hz, delay {_delay:F3} s: received {bytes / secs:F0} B/s in {packets / secs:F0} packets/s, "
            + $"payload {(_payload[1] + _payload[4] + _payload[5]) / secs:F0} B/s (states {_payload[1] / secs:F0}, paths {_payload[4] / secs:F0}, motions {_payload[5] / secs:F0}), "
            + $"{_received / secs:F0} records/s for {Math.Max(_tracks.Count, _reckoned.Count)} vehicles{tiers}; extrapolated {100.0 * _extrapolated / Math.Max(1, _samples):F1} % of {_samples} samples, rtt {ClockSync.Rtt * 1000:F1} ms)"));
        GetTree().Quit(0);
    }

    private void Sample(int id, Vector3 at, double t)
    {
        _samples++;
        var e = _errors[Tier(id)];
        if (e.Count < 2_000_000) e.Add(at.DistanceTo(Truth(id, t)));
    }
}
