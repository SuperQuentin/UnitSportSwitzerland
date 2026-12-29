using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using UnitSport.Net;

namespace UnitSport.World.Ropeways;

/// <summary>What can be asked of a lift (#3383).</summary>
public enum LiftOrder : byte { Open, Close, Stop, Slow }

/// <summary>
/// How the lifts run (#3383): every one on the shared clock (<see cref="LiftRun.Normal"/>, nothing sent) until the deciding
/// peer (the server, or offline) opens, closes, slows or stops it. A change is sent once, dated <see cref="Ahead"/> s
/// ahead, and the ones in force go to who joins.
/// </summary>
public partial class RopewayService
{
    /// <summary>A change begins this much later, s: it has reached every peer by then.</summary>
    public const double Ahead = 1.0;
    /// <summary>A lift stopped with somebody perhaps aboard starts again by itself after this, s.</summary>
    public const double StopFor = 30;
    private const float SlowRate = 0.5f;
    private const int RunBytes = 4 + 8 + 8 + 4 + 4 + 1;

    private readonly Dictionary<int, LiftRun> _runs = new();
    /// <summary>Deciding peer: what a lift does next by itself, and when (a closed one stops once empty, a stopped one starts again).</summary>
    private readonly Dictionary<int, (RopewayLine Line, double At, float Rate, bool Open)> _next = new();
    private readonly List<int> _due = new();

    private bool Deciding => !NetLink.Online(this) || Multiplayer.IsServer();

    /// <summary>How a lift runs now.</summary>
    public LiftRun RunOf(RopewayLine line) => _runs.TryGetValue(line.Id, out var run) ? run : LiftRun.Normal;

    /// <summary>A lift's own time now, what <see cref="RopewayMotion"/> takes.</summary>
    public static double TimeOf(RopewayLine line) => Instance is { } s ? s.RunOf(line).TimeAt(Sim) : Sim;

    /// <summary>Its rate now, 1 at normal speed, 0 stopped.</summary>
    public static float RateOf(RopewayLine line) => Instance is { } s ? s.RunOf(line).RateAt(Sim) : 1;

    /// <summary>Whether anybody may board it.</summary>
    public static bool IsOpen(RopewayLine line) => Instance?.RunOf(line).Open ?? true;

    /// <summary>
    /// Deciding peer: does <paramref name="order"/> to a lift. Closing never strands anybody: boarding ends now, and it stops
    /// when whoever is aboard has arrived. A stop lasts <see cref="StopFor"/> s, then the lift is as it was.
    /// </summary>
    public void Do(RopewayLine line, LiftOrder order)
    {
        if (!Deciding) return;
        var run = RunOf(line);
        double at = Sim + Ahead;
        _next.Remove(line.Id);
        switch (order)
        {
            case LiftOrder.Open: Set(line.Id, run.Then(at, 1, true)); break;
            case LiftOrder.Slow: Set(line.Id, run.Then(at, SlowRate, run.Open)); break;
            case LiftOrder.Stop:
                Set(line.Id, run.Then(at, 0, run.Open));
                _next[line.Id] = (line, at + StopFor, 1, run.Open);
                break;
            case LiftOrder.Close when run.Open || run.To > 0:
                RunEmpty(line, at);
                break;
        }
    }

    /// <summary>At normal speed with nobody boarding until whoever is aboard has arrived, then stopped.</summary>
    private void RunEmpty(RopewayLine line, double at)
    {
        var closing = RunOf(line).Then(at, 1, false);
        Set(line.Id, closing);
        double lift = closing.TimeAt(at + LiftRun.Ramp);
        _next[line.Id] = (line, at + LiftRun.Ramp + RopewayMotion.EmptyBy(line, lift) - lift, 0, false);
    }

    public override void _Process(double delta)
    {
        if (_next.Count == 0 || !Deciding) return;
        double sim = Sim;
        _due.Clear();
        foreach (var (id, next) in _next)
            if (next.At <= sim + Ahead) _due.Add(id);
        foreach (int id in _due)
        {
            var (line, due, rate, open) = _next[id];
            _next.Remove(id);
            double at = Math.Max(due, sim);
            // one that was closing when it was stopped goes on emptying
            if (!open && rate > 0) RunEmpty(line, at);
            else Set(id, RunOf(line).Then(at, rate, open));
        }
    }

    private void Set(int id, LiftRun run)
    {
        _runs[id] = run;
        if (!NetLink.Online(this)) return;
        var bytes = new byte[RunBytes];
        Write(bytes, id, run);
        Rpc(MethodName.Runs, bytes);
    }

    /// <summary>Server: tells a newly connected peer how the lifts that were changed run.</summary>
    public void SendTo(long peerId)
    {
        if (!Multiplayer.IsServer() || _runs.Count == 0) return;
        var bytes = new byte[_runs.Count * RunBytes];
        int o = 0;
        foreach (var (id, run) in _runs)
        {
            Write(bytes.AsSpan(o, RunBytes), id, run);
            o += RunBytes;
        }
        RpcId(peerId, MethodName.Runs, bytes);
    }

    private static void Write(Span<byte> to, int id, in LiftRun run)
    {
        BinaryPrimitives.WriteInt32LittleEndian(to, id);
        BinaryPrimitives.WriteDoubleLittleEndian(to[4..], run.At);
        BinaryPrimitives.WriteDoubleLittleEndian(to[12..], run.Lift);
        BinaryPrimitives.WriteSingleLittleEndian(to[20..], run.From);
        BinaryPrimitives.WriteSingleLittleEndian(to[24..], run.To);
        to[28] = run.Open ? (byte)1 : (byte)0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Runs(byte[] bytes)
    {
        for (int o = 0; o + RunBytes <= bytes.Length; o += RunBytes)
        {
            var b = bytes.AsSpan(o, RunBytes);
            _runs[BinaryPrimitives.ReadInt32LittleEndian(b)] = new LiftRun(BinaryPrimitives.ReadDoubleLittleEndian(b[4..]),
                BinaryPrimitives.ReadDoubleLittleEndian(b[12..]), BinaryPrimitives.ReadSingleLittleEndian(b[20..]),
                BinaryPrimitives.ReadSingleLittleEndian(b[24..]), b[28] != 0);
        }
    }

    /// <summary>
    /// <c>/lift</c>: how the nearest lift's station within 100 m of <paramref name="world"/> runs, or, for who may change it,
    /// <c>open</c>, <c>close</c>, <c>stop</c> (it starts again by itself) or <c>slow</c>. Returns the chat reply.
    /// </summary>
    public string Command(string args, Vector3 world, bool mayChange, out bool changed)
    {
        changed = false;
        if (Nearest(world, 100) is not { } line) return "No lift within 100 m (or its line is still loading: ask again).";
        string word = args.Trim();
        if (word.Length > 0)
        {
            if (!mayChange) return "Running a lift is an admin command.";
            if (!Enum.TryParse<LiftOrder>(word, true, out var order) || !Enum.IsDefined(order) || char.IsDigit(word[0])) return "/lift [open | close | stop | slow]";
            Do(line, order);
            changed = true;
        }
        var run = RunOf(line);
        string does = run.To <= 0 ? "stopped" : run.To < 1 ? "running slowly" : "running";
        var p = line.Profile;
        string name = Called(line);
        return string.Create(CultureInfo.InvariantCulture,
            $"{char.ToUpperInvariant(name[0])}{name[1..]} is {(run.Open ? "open" : "closed")}, {does}: {line.Length:0} m, {p.LineSpeed:0.0} m/s, {p.RideTime / 60:0.0} min, one every {p.Interval:0} s.");
    }

    /// <summary>The line with a station within <paramref name="reach"/> m of a world point, either end, the nearest such (its block loaded).</summary>
    public RopewayLine? Nearest(Vector3 world, float reach)
    {
        if (_ground?.Origin is not { } origin) return null;
        var (e, n) = origin.ToLv95(world);
        RopewayLine? best = null;
        double bestD = reach;
        foreach (var line in Near(e, n))
            foreach (bool top in new[] { false, true })
            {
                var (le, ln, _, _, _) = line.At(top ? line.Length : 0);
                double d = Terrain.Format.GlobalPos.HorizontalDistance(le, ln, e, n);
                if (d < bestD) { bestD = d; best = line; }
            }
        return best;
    }
}
