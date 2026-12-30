using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The lifts (#912) on every peer: whole lines joined from the road tiles' ropeway pieces
/// (<see cref="RopewayJoin"/>), loaded in blocks of <see cref="Block"/> km round whoever asks (the
/// camera, a rider, a bot), each block with a 2 km margin so a line crossing its edge comes whole.
/// The carriers are <see cref="RopewayMotion"/> on the shared sim clock: nothing is sent, unless a lift is closed, slowed
/// or stopped (<c>RopewayService.Runs.cs</c>, #3383).
/// docs/notes/world/ski-lifts.md.
/// </summary>
public partial class RopewayService : Node
{
    public const string NodeName = "Ropeways";
    /// <summary>Tiles a block's side.</summary>
    private const int Block = 4;
    private const int Margin = 2;
    /// <summary>How near a bottom station a body boards, flat metres.</summary>
    public const float BoardReach = 8f;

    public static RopewayService? Instance { get; private set; }

    private Func<IChunkSource?> _source = () => null;
    private IWorldGround? _ground;
    private readonly ConcurrentDictionary<(int, int), IReadOnlyList<RopewayLine>> _blocks = new();
    /// <summary>The magic carpets of each block, apart: they have no stations, carriers or places, which everybody asks <see cref="Near"/> for.</summary>
    private readonly ConcurrentDictionary<(int, int), IReadOnlyList<RopewayLine>> _carpets = new();
    private readonly HashSet<(int, int)> _loading = new();
    private RopewayInfoIndex _info = KnownLifts.With(null);
    private bool _infoAsked;

    /// <param name="ground">The world's ground (#1684): its origin places the lines.</param>
    public static RopewayService Create(Node world, Func<IChunkSource?> source, IWorldGround ground)
    {
        var s = new RopewayService { Name = NodeName, _source = source, _ground = ground };
        world.AddChild(s);
        var ready = new Godot.Timer { Name = "Ready", WaitTime = 1, Autostart = true };
        ready.Timeout += s.KeepReady;
        s.AddChild(ready);
        return s;
    }

    /// <summary>
    /// Server: has the lifts round everybody who could board one loaded before they ask. A block loads when it is first asked for,
    /// and a client's camera sees to its own; here the first order or seat of a lift found no lift (#3383).
    /// </summary>
    private void KeepReady()
    {
        if (!Net.NetLink.Online(this) || !Multiplayer.IsServer() || _ground?.Origin is not { } origin) return;
        foreach (var p in Player.FootPlayer.InTree)
        {
            // not round who flies or drives by: a block reads 64 road tiles
            if (!IsInstanceValid(p) || !p.IsInsideTree() || p.RidingWith != 0
                || p.Ride is not (Player.RideKind.OnFoot or Player.RideKind.Skis or Player.RideKind.Snowboard)) continue;
            var (e, n) = origin.ToLv95(p.GlobalPosition);
            Near(e, n);
        }
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>The shared clock the carriers run on.</summary>
    public static double Sim => Net.ClockSync.SimNow;

    private static (int, int) BlockOf(double e, double n) =>
        ((int)Math.Floor(Math.Floor(e / 1000) / Block), (int)Math.Floor(Math.Floor(n / 1000) / Block));

    /// <summary>The lines round an LV95 point (its block), but its <see cref="CarpetsNear"/>; empty while it loads. Main thread.</summary>
    public IReadOnlyList<RopewayLine> Near(double e, double n)
    {
        // the lifts' OSM details (#915), once: the lines are built with them
        if (!_infoAsked && _source() is { } infoSource)
        {
            _infoAsked = true;
            Task.Run(async () =>
            {
                RopewayInfoIndex? map = null;
                try { map = await infoSource.LoadRopewayInfoAsync().ConfigureAwait(false); }
                catch (Exception ex) { GD.PushWarning($"[ropeways] ropeways.json: {ex.Message}"); }
                if (map == null) return;
                _info = KnownLifts.With(map);
                Callable.From(Rebuild).CallDeferred();
            });
        }
        var key = BlockOf(e, n);
        if (_blocks.TryGetValue(key, out var lines)) return lines;
        if (_source() is { } source && _loading.Add(key))
            Task.Run(async () =>
            {
                var found = Array.Empty<RopewayLine>() as IReadOnlyList<RopewayLine>;
                try { found = await Load(source, key, _info); }
                catch (Exception ex) { GD.PushWarning($"[ropeways] block {key}: {ex.Message}"); }
                _carpets[key] = [.. found.Where(l => l.Kind == RopewayKind.Carpet)];
                _blocks[key] = [.. found.Where(l => l.Kind != RopewayKind.Carpet)];
            });
        return Array.Empty<RopewayLine>();
    }

    /// <summary>The magic carpets round an LV95 point (its block); empty while it loads, or, with <paramref name="load"/> false, until somebody else loads it. Main thread.</summary>
    public IReadOnlyList<RopewayLine> CarpetsNear(double e, double n, bool load = true)
    {
        if (load) Near(e, n);
        return _carpets.TryGetValue(BlockOf(e, n), out var lines) ? lines : Array.Empty<RopewayLine>();
    }

    /// <summary>The magic carpet whose belt is within <paramref name="reach"/> m of a world point, flat.</summary>
    public RopewayLine? CarpetNear(Vector3 world, float reach, bool load)
    {
        if (_ground?.Origin is not { } origin) return null;
        var (e, n) = origin.ToLv95(world);
        foreach (var line in CarpetsNear(e, n, load))
            if (LiftCarpet.Distance(line, e, n) < reach) return line;
        return null;
    }

    /// <summary>
    /// Builds every block again: the OSM details arrived (a client gets them during sync, after the
    /// first lines were built), or a client's cache received them.
    /// </summary>
    public void Rebuild()
    {
        _blocks.Clear();
        _carpets.Clear();
        _loading.Clear();
        Rebuilt++;
    }

    /// <summary>Bumped by <see cref="Rebuild"/>: a layer drawing lines builds its own again.</summary>
    public int Rebuilt { get; private set; }

    private static async Task<IReadOnlyList<RopewayLine>> Load(IChunkSource source, (int E, int N) block, RopewayInfoIndex? info)
    {
        var pieces = new List<RopewayJoin.Piece>();
        for (int te = block.E * Block - Margin; te < (block.E + 1) * Block + Margin; te++)
            for (int tn = block.N * Block - Margin; tn < (block.N + 1) * Block + Margin; tn++)
            {
                var id = new TileId(te, tn);
                RoadTile? tile;
                try { tile = await source.LoadRoadsAsync(id).ConfigureAwait(false); }
                catch (Exception) { continue; }
                if (tile == null) continue;
                foreach (var seg in tile.Segments)
                {
                    if (!RoadFormat.IsAerial(seg.Class) || seg.PointCount < 2) continue;
                    var kind = seg.Class switch
                    {
                        RoadClass.Chairlift => RopewayKind.Chair,
                        RoadClass.SkiLift => RopewayKind.TBar,
                        RoadClass.RopeTow => RopewayKind.RopeTow,
                        _ => RopewayKind.Gondola,
                    };
                    var pts = new double[seg.PointCount * 3];
                    for (int i = 0; i < seg.PointCount; i++)
                    {
                        var (e, n) = seg.Lv95(id, i);
                        pts[i * 3] = e; pts[i * 3 + 1] = n; pts[i * 3 + 2] = seg.Points[i * 3 + 1];
                    }
                    pieces.Add(new RopewayJoin.Piece(kind, pts));
                }
            }
        return RopewayJoin.Join(pieces, info: info);
    }

    /// <summary>The bottom station within <see cref="BoardReach"/> m of a world point, if any (its block loaded).</summary>
    public RopewayLine? StationNear(Vector3 world)
    {
        if (_ground?.Origin is not { } origin) return null;
        var (e, n) = origin.ToLv95(world);
        RopewayLine? best = null;
        double bestD = BoardReach * BoardReach;
        foreach (var line in Near(e, n))
        {
            if (line.Goods || line.Cabin) continue;   // (a cabin is walked into: it must not hide a chairlift beside it)
            double d = (line.E[0] - e) * (line.E[0] - e) + (line.N[0] - n) * (line.N[0] - n);
            if (d < bestD) { bestD = d; best = line; }
        }
        return best;
    }

    /// <summary>How far from its wheel somebody may be who asks for a lift from outside the closed building over its bottom end, m.</summary>
    private const float ClosedReach = 25f;

    /// <summary>The nearest chair or drag lift whose bottom end is in a building nobody can enter, within <see cref="ClosedReach"/> m.</summary>
    public RopewayLine? ClosedNear(Vector3 world)
    {
        if (_ground?.Origin is not { } origin) return null;
        var (e, n) = origin.ToLv95(world);
        RopewayLine? best = null;
        double bestD = ClosedReach;
        foreach (var line in Near(e, n))
        {
            if (line.Goods || !line.Closed(false) || !LiftBoarding.Loads(line)) continue;
            double d = ToStation(line, false, e, n);
            if (d < bestD) (bestD, best) = (d, line);
        }
        return best;
    }

    /// <summary>The line with this <see cref="RopewayLine.Id"/> round an LV95 point, if loaded: a rider's lift.</summary>
    public RopewayLine? Find(int id, double e, double n)
    {
        foreach (var line in Near(e, n))
            if (line.Id == id) return line;
        return null;
    }

    /// <summary>What a prompt calls a lift: its name and kind, "the Médran gondola", or "the gondola".</summary>
    public static string Called(RopewayLine line) => $"the {LiftNames.Called(line.Name, KindName(line.Kind))}";

    /// <summary>A rope tow's or a T-bar's line, or a chair's: what to call it in a prompt.</summary>
    public static string KindName(RopewayKind k) => k switch
    {
        RopewayKind.Chair => "chairlift",
        RopewayKind.CableCar => "cable car",
        RopewayKind.TBar => "T-bar",
        RopewayKind.RopeTow => "rope tow",
        RopewayKind.Carpet => "magic carpet",
        _ => "gondola",
    };
}
