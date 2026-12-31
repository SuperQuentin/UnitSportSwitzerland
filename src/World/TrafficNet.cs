using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// The server's traffic sent to its players (#2062 P3, <c>docs/plans/server-traffic.md</c> section 2.5), at
/// <c>World/TrafficNet</c> on the server and every client. Cars, timetabled buses (P6) and trams (P4); trains, walkers and riders are still to come.
/// <list type="bullet">
/// <item><b>Server</b>: every <see cref="Round"/> s, for each player, the cars of its region's host (<see cref="ServerTraffic"/>)
/// within <see cref="TrafficInterest.Range"/> of its body (hysteresis): a new one gets its <b>spawn</b> (kind, look) and its
/// <b>path</b> (the line of its route ahead as geometry, <see cref="TrafficPath.Simplify"/>, in the anchor frame of the region:
/// no lane graph on the client); a path running short is sent again (a new epoch); a <b>motion</b> (distance along the route,
/// speed, acceleration, offset from the line) goes when the peer's own prediction would drift past its tolerance
/// (<see cref="TrafficMotion.Due"/>: 5 cm within 40 m of its body); one gone or out of range gets a <b>despawn</b>. Spawns,
/// paths and despawns go reliably, motions unreliably (<see cref="TrafficWire"/>).</item>
/// <item><b>Client</b>: hands what it gets to its <see cref="TrafficView"/>, which draws the cars dead reckoned at the simulation
/// clock's now; its own cosmetic cars stop while the server sends traffic.</item>
/// </list>
/// Times are the simulation clock (<c>ClockSync.SimNow</c>): it rides <c>/speed</c> with the cars.
/// </summary>
public partial class TrafficNet : Node
{
    public const string NodeName = "TrafficNet";
    public static TrafficNet? Instance { get; private set; }

    /// <summary>The send round (s): every motion that is due goes in the next one.</summary>
    public const double Round = 0.05;

    /// <summary>A path covers this much behind the car and as much of its chosen route ahead as there is, up to <see cref="PathAhead"/> (m).</summary>
    public const float PathBehind = 10f, PathAhead = 250f, PathTolerance = 0.05f;

    /// <summary>A new path goes once the one the peer holds has less than max(this, <see cref="RenewSeconds"/> at its speed) ahead (m).</summary>
    public const float RenewMetres = 40f, RenewSeconds = 5f;

    /// <summary>A new path goes at once when the one the peer holds puts the car this far from where it is (m): a lane change or a turn round moved its route under it.</summary>
    public const float OffPath = 0.25f;

    private readonly Func<IEnumerable<FootPlayer>> _players;
    private double _roundIn;

    /// <summary>What a peer holds of one car.</summary>
    private sealed class Held
    {
        public byte Epoch;
        public float PathEnd;
        /// <summary>The path the peer holds, as it holds it (anchor frame): where it would put the car.</summary>
        public TrafficPath? Path;
        public TrafficWire.Motion Sent;
        public double SentAt = double.NegativeInfinity;
        public bool Seen;
    }

    private readonly Dictionary<long, Dictionary<uint, Held>> _peers = new();
    private readonly List<Vector3> _line = new();

    /// <summary>The client: the view it draws into (null before its world made one).</summary>
    public TrafficView? View { get; set; }

    public static TrafficNet Create(Node world, Func<IEnumerable<FootPlayer>> players)
    {
        var n = new TrafficNet(players) { Name = NodeName };
        world.AddChild(n);
        return n;
    }

    private TrafficNet(Func<IEnumerable<FootPlayer>> players) => _players = players;

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    private bool Online => Multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer && Multiplayer.MultiplayerPeer?.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    // ---- the server ----

    public override void _PhysicsProcess(double delta)
    {
        if (!Online || !Multiplayer.IsServer() || ServerTraffic.Instance is not { } traffic) return;
        _roundIn -= delta;
        if (_roundIn > 0) return;
        _roundIn += Round;
        if (_roundIn < 0) _roundIn = 0;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        double now = ClockSync.SimNow;
        var regions = Net.Regions.ServerRegions.Instance;
        foreach (var player in _players())
        {
            if (!IsInstanceValid(player) || player.Npc) continue;
            long peer = player.GetMultiplayerAuthority();
            if (peer == 1) continue;
            var region = player.Region ?? regions?.Main;
            if (region == null || !traffic.Hosts.TryGetValue(region.Id, out var host) || host.Sim is not { } sim) continue;
            SendTo(peer, player, host, sim, now);
        }
        // peers gone: forget them
        foreach (var gone in _peers.Keys.Where(p => !Multiplayer.GetPeers().Contains((int)p)).ToList()) _peers.Remove(gone);
        Net.ServerStats.Ran("traffic net", t0);
    }

    private readonly List<TrafficWire.Spawn> _spawns = new();
    private readonly List<TrafficWire.Path> _paths = new();
    private readonly List<TrafficWire.Motion> _motions = new();
    private readonly List<uint> _despawns = new();
    private readonly List<TrafficWire.Motion> _sureMotions = new();

    private void SendTo(long peer, FootPlayer player, ServerTraffic.Host host, Traffic sim, double now)
    {
        if (!_peers.TryGetValue(peer, out var held)) _peers[peer] = held = new();
        foreach (var h in held.Values) h.Seen = false;
        _spawns.Clear(); _paths.Clear(); _motions.Clear(); _despawns.Clear(); _sureMotions.Clear();
        var origin = host.Region.Origin;
        var body = player.Global;
        var anchor = host.Region.Anchor.ToEcef();
        var toAnchor = origin.Frame.ToAnchor(anchor);
        // the cars' state is at the sim's last step: motions are stamped with that time, not this round's
        double stamp = sim.SteppedAt;
        _spawned = 0;
        for (int i = 0; i < sim.CarCount; i++)
        {
            var car = sim.CarAt(i);
            var spawn = new TrafficWire.Spawn(car.Id, TrafficWire.Kind.Car, car.Look, 0, 0, 0, Avatar.TrafficCars.Models[Avatar.TrafficCars.ModelOf(car.Look)].Length);
            Offer(held, spawn, car, 0, PathBehind, sim, Mover.Car, i, origin, body, toAnchor, stamp);
        }
        // the timetabled buses (#2062 P6): their line (an index into the lines every peer loads), trip, doors
        for (int i = 0; i < sim.BusCount; i++)
        {
            var bus = sim.BusAt(i);
            if (bus.Line < 0) continue;
            var spawn = new TrafficWire.Spawn(bus.Car.Id, bus.Trolleybus ? TrafficWire.Kind.Trolleybus : TrafficWire.Kind.Bus,
                (ushort)bus.Line, (uint)bus.Trip, 0, 0, bus.Length);
            // its path behind covers its whole body (an 18 m bus's rear section rides it)
            float behind = PathBehind + bus.Length;
            Offer(held, spawn, bus.Car, bus.Doors ? TrafficWire.Flags.Doors : 0, behind, sim, Mover.Bus, i, origin, body, toAnchor, stamp);
        }
        // the trams (#2062 P4): a timetabled one's line and trip, a random one's livery; its build in the spawn's section
        for (int i = 0; i < sim.TramCount; i++)
        {
            var tram = sim.TramAt(i);
            var spawn = new TrafficWire.Spawn(tram.Car.Id, TrafficWire.Kind.Tram, tram.Line < 0 ? NoLine : (ushort)tram.Line,
                tram.Line < 0 ? tram.Livery : (uint)tram.Trip, 0, (byte)tram.Consist, tram.Length);
            Offer(held, spawn, tram.Car, tram.Doors ? TrafficWire.Flags.Doors : 0, PathBehind + tram.Length, sim, Mover.Tram, i, origin,
                body, toAnchor, stamp);
        }
        foreach (var (id, h) in held.ToList())
            if (!h.Seen) { _despawns.Add(id); held.Remove(id); }
        Flush(peer, now, stamp, anchor);
    }

    private int _spawned;

    /// <summary>A tram's look when it runs no line (a random tram, #2062 P4): its seed is then its livery.</summary>
    public const ushort NoLine = ushort.MaxValue;

    private enum Mover { Car, Bus, Tram }
    private static readonly bool DiagOn = System.Environment.GetEnvironmentVariable("TRAFFICNET_DIAG") == "1";

    /// <summary>
    /// One vehicle for one peer this round: in range (its kind's) or not; a spawn and a path the first time; a new path when the held one
    /// runs short or puts it off where it is; a motion when the peer's prediction drifts, or its flags change.
    /// </summary>
    private void Offer(Dictionary<uint, Held> held, in TrafficWire.Spawn spawn, in Traffic.NetCar car, TrafficWire.Flags extra, float behind,
        Traffic sim, Mover mover, int index, WorldOrigin origin, GlobalPos body, OriginShift toAnchor, double stamp)
    {
        float d = (float)origin.ToGlobal(car.Head).HorizontalDistanceTo(body);
        held.TryGetValue(car.Id, out var h);
        if (!TrafficInterest.Wanted(spawn.Kind, d, h != null)) return;
        if (h == null)
        {
            if (_spawned >= TrafficInterest.SpawnsPerRound) return;
            _spawned++;
            held[car.Id] = h = new Held();
            _spawns.Add(spawn);
        }
        h.Seen = true;
        bool repath = h.Path is not { } theirs || car.Odo > h.PathEnd - Mathf.Max(RenewMetres, RenewSeconds * car.Speed)
            || theirs.At(car.Odo, car.Lateral).Pos.DistanceTo(toAnchor.Point(car.Head)) > OffPath;
        if (repath)
        {
            int head;
            float ahead = mover switch
            {
                Mover.Bus => sim.BusPath(index, behind, PathAhead, 1f, _line, out head),
                Mover.Tram => sim.TramPath(index, behind, PathAhead, 1f, _line, out head),
                _ => sim.CarPath(index, behind, PathAhead, 1f, _line, out head),
            };
            // the line behind the head exactly `behind` m long by its geometry: the path's start is then behind m before the odometer
            TrafficPath.TrimBehind(_line, head, behind);
            for (int k = 0; k < _line.Count; k++) _line[k] = toAnchor.Point(_line[k]);
            var points = TrafficPath.Simplify(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_line), PathTolerance);
            h.Epoch++;
            h.PathEnd = car.Odo + ahead;
            var path = new TrafficWire.Path(car.Id, h.Epoch, car.Odo - behind, points);
            h.Path = new TrafficPath(path.S0, path.Epoch, points);
            _paths.Add(path);
        }
        var flags = (car.Holding ? TrafficWire.Flags.Holding : 0) | (car.Yielding ? TrafficWire.Flags.Yielding : 0)
            | (car.Indicating < 0 ? TrafficWire.Flags.Left : car.Indicating > 0 ? TrafficWire.Flags.Right : 0) | extra;
        var motion = new TrafficWire.Motion(car.Id, h.Epoch, flags, car.Odo, car.Speed, AccelOf(car, stamp), car.Lateral, 0f);
        bool changed = flags != h.Sent.Flags;
        if (DiagOn && h.Path != null && !double.IsInfinity(h.SentAt))
        {
            var (ps, pv, plat) = TrafficMotion.Predict(h.Sent.At(h.SentAt), stamp);
            float headErr = h.Path.At(car.Odo, car.Lateral).Pos.DistanceTo(toAnchor.Point(car.Head));
            float err = ps >= h.Path.S0 && ps <= h.Path.End ? h.Path.At(ps, plat).Pos.DistanceTo(toAnchor.Point(car.Head)) : -1f;
            var (ap, af) = h.Path.At(car.Odo, car.Lateral);
            var dv = toAnchor.Point(car.Head) - ap;
            var rt = new Vector3(-af.Z, 0f, af.X).Normalized();
            float dAlong = dv.Dot(af.Normalized()), dSide = dv.Dot(rt), dUp = dv.Y;
            if (err > 1f || headErr > 1f)
                GD.Print(System.FormattableString.Invariant($"[trafficnet diag] {stamp:F2} car {car.Id} d {d:F0} along {dAlong:F2} side {dSide:F2} up {dUp:F2} lat {car.Lateral:F2} hold {car.Holding} yield {car.Yielding} odo {car.Odo:F2} pred {ps:F2} v {car.Speed:F2} pv {pv:F2} sentV {h.Sent.Speed:F2} sentA {h.Sent.Accel:F2} sentAt {h.SentAt:F2} err {err:F2} headErr {headErr:F2} repath {repath} ep {h.Epoch} s0 {h.Path.S0:F1} end {h.Path.End:F1}"));
        }
        if (!repath && !changed && !TrafficMotion.Due(h.Sent.At(h.SentAt), motion.At(stamp), d)) return;
        h.Sent = TrafficWire.Quantize(motion);
        h.SentAt = stamp;
        // a change of state (a bus's doors) and a new path's first motion go reliably: a lost one left the doors as they were, or
        // the car on its old path past that path's end, until a keep-alive
        (changed || repath ? _sureMotions : _motions).Add(motion);
    }

    private readonly Dictionary<uint, (float Speed, double At, float Accel)> _accel = new();

    private double _accelPruned;

    /// <summary>A car's acceleration, from its speed at the sim step it was last looked at (smoothed a little); the same for every peer in a step.</summary>
    private float AccelOf(Traffic.NetCar car, double now)
    {
        if (now - _accelPruned > 5)
        {
            _accelPruned = now;
            foreach (var id in _accel.Where(e => now - e.Value.At > 5).Select(e => e.Key).ToList()) _accel.Remove(id);
        }
        if (_accel.TryGetValue(car.Id, out var was))
        {
            if (now - was.At < 0.02) return was.Accel;
            float a = (float)((car.Speed - was.Speed) / (now - was.At));
            a = Mathf.Lerp(was.Accel, a, 0.6f);
            _accel[car.Id] = (car.Speed, now, a);
            return a;
        }
        _accel[car.Id] = (car.Speed, now, 0f);
        return 0f;
    }

    private void Flush(long peer, double now, double stamp, EcefPos anchor)
    {
        // reliable first: what a car is and its line, before any motion along it
        for (int from = 0; from < _spawns.Count; from += TrafficWire.MaxSpawns)
        {
            int n = Math.Min(TrafficWire.MaxSpawns, _spawns.Count - from);
            var buf = new byte[TrafficWire.Size(TrafficWire.Block.Spawns, n)];
            TrafficWire.WriteSpawns(buf, now, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_spawns).Slice(from, n));
            RpcId(peer, MethodName.Reliable, buf);
        }
        for (int from = 0; from < _paths.Count;)
        {
            int to = from + 1, size = TrafficWire.HeaderBytes + TrafficWire.PathBytes(_paths[from]);
            while (to < _paths.Count && size + TrafficWire.PathBytes(_paths[to]) <= TrafficWire.MaxPacket) size += TrafficWire.PathBytes(_paths[to++]);
            var arr = _paths.GetRange(from, to - from).ToArray();
            var buf = new byte[TrafficWire.PathsSize(arr)];
            TrafficWire.WritePaths(buf, now, anchor.X, anchor.Y, anchor.Z, 0, arr);
            RpcId(peer, MethodName.Reliable, buf);
            from = to;
        }
        for (int from = 0; from < _despawns.Count; from += TrafficWire.MaxDespawns)
        {
            int n = Math.Min(TrafficWire.MaxDespawns, _despawns.Count - from);
            var buf = new byte[TrafficWire.Size(TrafficWire.Block.Despawns, n)];
            TrafficWire.WriteDespawns(buf, now, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_despawns).Slice(from, n));
            RpcId(peer, MethodName.Reliable, buf);
        }
        for (int from = 0; from < _sureMotions.Count; from += TrafficWire.MaxMotions)
        {
            int n = Math.Min(TrafficWire.MaxMotions, _sureMotions.Count - from);
            var buf = new byte[TrafficWire.Size(TrafficWire.Block.Motions, n)];
            TrafficWire.WriteMotions(buf, stamp, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_sureMotions).Slice(from, n));
            RpcId(peer, MethodName.Reliable, buf);
        }
        for (int from = 0; from < _motions.Count; from += TrafficWire.MaxMotions)
        {
            int n = Math.Min(TrafficWire.MaxMotions, _motions.Count - from);
            var buf = new byte[TrafficWire.Size(TrafficWire.Block.Motions, n)];
            TrafficWire.WriteMotions(buf, stamp, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_motions).Slice(from, n));
            RpcId(peer, MethodName.Unreliable, buf);
            UnreliableOut[peer] = UnreliableOut.GetValueOrDefault(peer) + 1;
        }
    }

    // ---- the client ----

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Reliable(byte[] packet) { BytesIn += packet.Length; View?.Receive(packet); }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = 6)]
    private void Unreliable(byte[] packet) { BytesIn += packet.Length; UnreliableIn++; View?.Receive(packet); }

    /// <summary>The client: the traffic payload received so far (bytes, without the RPC and ENet headers).</summary>
    public long BytesIn { get; private set; }

    /// <summary>The client: the unreliable motion packets received so far (#2717: the net check holds them against the server's count to show a lost one).</summary>
    public int UnreliableIn { get; private set; }

    /// <summary>The server: the unreliable motion packets sent to each peer so far.</summary>
    public readonly Dictionary<long, int> UnreliableOut = new();
}
