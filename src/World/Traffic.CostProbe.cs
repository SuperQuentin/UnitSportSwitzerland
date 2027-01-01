using System.Diagnostics;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// <c>--carcount</c> (#2717): what the traffic costs a client, split, every 10 s. The car step's parts (steering, putting the
/// bodies down, the drawn car's levels and wheels), its sight rays, the culls; how many traffic ticks ran a drawn frame;
/// Godot's process and physics times, the physics bodies and pairs, the draws, objects and primitives; the cars per level.
/// </summary>
public partial class Traffic
{
    private long _costTick, _costCars, _costPlace, _costDrive, _costCull, _costRays;
    private int _costTicks, _costSamples;
    private double _costProcess, _costPhysics, _costActive, _costPairs, _costDraws, _costObjects, _costPrims;
    private double _costNext = 10.0;
    private long _costFrame0;
    private readonly int[] _costLevels = new int[5];
    // the worst tick of the window and its parts: before the car step (spawns, the measure, the streets), the car and train
    // steps, the culls, after (buses, walkers, riders, trams)
    private long _tStep, _tCull, _tRest, _worst, _worstPre, _worstStep, _worstCull, _worstRest;

    private static long CostNow() => Stopwatch.GetTimestamp();
    private static double CostMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>After a tick: its wall time, the monitors sampled, and every 10 s the line.</summary>
    private void CostTick(long from)
    {
        if (!CarCountOn || !Drawn) return;
        long now = CostNow(), took = now - from;
        _costTick += took;
        if (took > _worst && _tStep > 0 && _tCull > 0 && _tRest > 0)
            (_worst, _worstPre, _worstStep, _worstCull, _worstRest) = (took, _tStep - from, _tCull - _tStep, _tRest - _tCull, now - _tRest);
        _costTicks++;
        _costSamples++;
        _costProcess += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0;
        _costPhysics += Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0;
        _costActive += Performance.GetMonitor(Performance.Monitor.Physics3DActiveObjects);
        _costPairs += Performance.GetMonitor(Performance.Monitor.Physics3DCollisionPairs);
        _costDraws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        _costObjects += Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
        _costPrims += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        if (_costFrame0 == 0) _costFrame0 = Engine.GetFramesDrawn();
        if (GameClock.Now < _costNext) return;
        _costNext = GameClock.Now + 10.0;
        System.Array.Clear(_costLevels);
        foreach (var c in _cars)
            if (c.Drawn is { } d) _costLevels[Mathf.Clamp(d.Level + 1, 0, 4)]++;
        long frames = Engine.GetFramesDrawn() - _costFrame0;
        double n = System.Math.Max(1, _costTicks), s = System.Math.Max(1, _costSamples);
        double steer = CostMs(_costCars - _costPlace - _costDrive) / n;
        GD.Print($"[traffic-cost] {_cars.Count} cars (levels none {_costLevels[0]}, near {_costLevels[1]}, mid {_costLevels[2]}, far {_costLevels[3]}, speck {_costLevels[4]}), "
            + $"{_costTicks / (double)System.Math.Max(1L, frames):F2} ticks a frame over {frames} frames; a tick {CostMs(_costTick) / n:F2} ms: "
            + $"steering {steer:F2}, bodies put down {CostMs(_costPlace) / n:F2}, drawn car {CostMs(_costDrive) / n:F2}, culls {CostMs(_costCull) / n:F2}, "
            + $"{_costRays / n:F1} sight rays; Godot process {_costProcess / s:F1} ms, physics {_costPhysics / s:F1} ms, "
            + $"{_costActive / s:F0} active bodies, {_costPairs / s:F0} pairs, {_costDraws / s:F0} draws, {_costObjects / s:F0} objects, {_costPrims / s / 1e6:F2} M prims, "
            + $"{Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):F0} nodes; worst tick {CostMs(_worst):F1} ms "
            + $"(before the cars {CostMs(_worstPre):F1}, cars and trains {CostMs(_worstStep):F1}, culls {CostMs(_worstCull):F1}, after {CostMs(_worstRest):F1})");
        _worst = _worstPre = _worstStep = _worstCull = _worstRest = 0;
        _costTick = _costCars = _costPlace = _costDrive = _costCull = _costRays = 0;
        _costTicks = _costSamples = 0;
        _costProcess = _costPhysics = _costActive = _costPairs = _costDraws = _costObjects = _costPrims = 0;
        _costFrame0 = Engine.GetFramesDrawn();
    }
}
