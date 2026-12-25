using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Core;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// <c>--rampcheck</c> (#2818): turnarounds played as they are seen, faster than the clock. What a frame of a full apron costs the main thread
/// and allocates, that nothing builds a mesh once a stand is shown, and that everybody is somewhere. No world.
/// </summary>
public static class RampCheck
{
    public static bool Requested => CmdArgs.Has("--rampcheck");
    /// <summary>The airport's share of a frame from the apron, ms (docs/plans/airports.md).</summary>
    private const double Limit = 1.0;

    public static int Run(Node host)
    {
        bool ok = true;
        var turns = new List<(RampTurn Turn, RampCrew Crew)>();
        foreach (var (code, bridge) in new[] { ("A320", true), ("E195", false), ("A333", true) })
        {
            var type = AircraftTypes.For(code)!;
            var gives = new RampStand(bridge, bridge);
            var yard = RampYard.Empty((AircraftCode)(int)type.Size, gives);
            var turn = RampTurn.Of(yard, yard.Layout(type, gives), RampStay.Of(type, 50));
            turns.Add((turn, RampCrew.Of(turn)));
        }
        // a busy pier: twenty aircraft in different minutes of their turnarounds, the camera between them
        const int stands = 20;
        var views = new List<(RampView View, double At)>();
        for (int i = 0; i < stands; i++)
        {
            var (turn, crew) = turns[i % turns.Count];
            var v = RampView.Create(turn, crew);
            v.Position = new Vector3(i % 10 * 55 - 250, 0, i / 10 * 150 - 75);
            host.AddChild(v);
            views.Add((v, i * 140));
        }
        var eye = new Vector3(20, 2, 0);
        const float step = 1 / 60f;
        double total = 0, worst = 0;
        long bytes = 0;
        int moved = 0, posed = 0, meshes = 0, frames = 0;
        // the first seconds make the figures and the skins
        for (int f = 0; f < 60 * 24; f++)
        {
            bool counts = f >= 60 * 14;
            if (f == 60 * 14) { meshes = RampModels.Built; RampView.Measures = true; }
            long before = GC.GetAllocatedBytesForCurrentThread();
            long from = Stopwatch.GetTimestamp();
            foreach (var (v, at) in views) v.Show(at + f * step, eye - v.Position, step);
            double ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            if (!counts) continue;
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            (total, worst, frames) = (total + ms, Math.Max(worst, ms), frames + 1);
            foreach (var (v, _) in views) (moved, posed) = (moved + v.Moved, posed + v.Posed);
        }
        RampView.Measures = false;
        double mean = total / frames;
        GD.Print(FormattableString.Invariant($"[rampcheck] of it {RampView.DriveMs / frames:F3} ms vehicles and {RampView.PoseMs / frames:F3} ms poses with {RampView.PoseBytes / frames} bytes; the rest places people"));
        int made = RampModels.Built - meshes;
        GD.Print(FormattableString.Invariant($"[rampcheck] {stands} stands: {mean:F3} ms a frame, worst {worst:F2}, {moved / (double)frames:F1} vehicles moved and {posed / (double)frames:F1} people posed a frame, {bytes / frames} bytes a frame, {made} new meshes"));
        if (mean > Limit) { ok = false; GD.Print($"[rampcheck] over the {Limit} ms an apron may cost"); }
        if (made > 0) { ok = false; GD.Print("[rampcheck] a mesh was made while the stands were shown"); }
        foreach (var (v, _) in views) v.QueueFree();
        if (!Services(host)) ok = false;
        GD.Print(ok ? "[rampcheck] RESULT: ok" : "[rampcheck] RESULT: FAILED");
        return ok ? 0 : 1;
    }

    /// <summary>The airport's own vehicles (part 2), all of them out near the eye at once: more than any airport ever shows.</summary>
    private static bool Services(Node host)
    {
        var runs = new List<ServiceRun>();
        foreach (var (kind, many) in new[] { (RampVehicle.Bus, 16), (RampVehicle.FireEngine, 3), (RampVehicle.FollowMe, 2), (RampVehicle.BirdCar, 1), (RampVehicle.Plough, 8) })
            for (int i = 0; i < many; i++)
            {
                var way = new RampWay(new RampPose(new Vector2(runs.Count * 7 - 100, -200), 0), [new(300, 0, 1), new(MathF.PI * 20, 0.05f, 1), new(300, 0, 1)], RampKit.Of(kind).Speed);
                var run = new ServiceRun { Vehicle = kind, Number = i };
                run.Legs.Add(new(0, way, kind == RampVehicle.Plough ? ServiceAct.Sweep : ServiceAct.Wait, kind == RampVehicle.FireEngine ? ServiceAct.Spray : ServiceAct.Wait));
                run.Legs.Add(new(way.Seconds + 60, new RampWay(way.End, [new(50, 0, 1)], 5), ServiceAct.Wait, ServiceAct.Wait));
                runs.Add(run);
            }
        var view = ServiceView.Create(runs);
        host.AddChild(view);
        const int frames = 60 * 20;
        view.Show(0, Vector3.Zero);
        int meshes = RampModels.Built, moved = 0;
        double total = 0, worst = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 1; f <= frames; f++)
        {
            long from = Stopwatch.GetTimestamp();
            view.Show(f / 60.0, Vector3.Zero);
            double ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            (total, worst, moved) = (total + ms, Math.Max(worst, ms), moved + view.Moved);
        }
        long bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
        int made = RampModels.Built - meshes;
        GD.Print(FormattableString.Invariant($"[rampcheck] {runs.Count} service vehicles: {total / frames:F3} ms a frame, worst {worst:F2}, {moved / (double)frames:F1} moved a frame, {bytes} bytes a frame, {made} new meshes"));
        view.QueueFree();
        return total / frames < 0.3 && made == 0;
    }
}
