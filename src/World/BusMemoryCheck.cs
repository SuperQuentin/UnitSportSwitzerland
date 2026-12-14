using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// <c>--busmemcheck [N]</c> (#2272): what one timetabled bus costs in memory, with no world. It builds N drawn buses as
/// <see cref="Traffic"/> spawns them (<see cref="Traffic.ModelUnits"/>, signs set, the next-stops screen shown), then N
/// next-stops screens alone, and frees each set. After each step it logs the process's working set, the managed heap after a
/// full collection, Godot's own static memory and its object and node counts. The per-bus deltas show which part costs.
/// </summary>
public static class BusMemoryCheck
{
    private const string Tag = "busmem";

    public static bool Requested => CmdArgs.Has("--busmemcheck");

    private readonly record struct Sample(long Working, long Managed, ulong Static, double Objects, double Nodes, double Resources)
    {
        public static Sample Now()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return new Sample(System.Environment.WorkingSet, GC.GetTotalMemory(true), OS.GetStaticMemoryUsage(),
                Performance.GetMonitor(Performance.Monitor.ObjectCount), Performance.GetMonitor(Performance.Monitor.ObjectNodeCount),
                Performance.GetMonitor(Performance.Monitor.ObjectResourceCount));
        }
    }

    private static void Log(string what, Sample s, Sample from, int n)
    {
        static double Mb(double b) => b / (1024.0 * 1024.0);
        GD.Print(FormattableString.Invariant(
            $"[{Tag}] {what}: working set {Mb(s.Working):F0} MB ({Mb(s.Working - from.Working) / n:+0.00;-0.00} MB each), managed {Mb(s.Managed):F0} MB ({Mb(s.Managed - from.Managed) / n:+0.00;-0.00} each), Godot static {Mb(s.Static):F0} MB ({Mb((double)s.Static - from.Static) / n:+0.00;-0.00} each), objects {s.Objects:F0} ({(s.Objects - from.Objects) / n:+0;-0} each), nodes {s.Nodes:F0} ({(s.Nodes - from.Nodes) / n:+0;-0} each), resources {s.Resources:F0} ({(s.Resources - from.Resources) / n:+0;-0} each)"));
    }

    public static int Run(Node host)
    {
        int n = CmdArgs.Value("--busmemcheck", notFlag: true) is { } arg && int.TryParse(arg, out int k) && k > 0 ? k : 40;
        var view = Stops.NextStopsView.Sample();
        var kind = Avatar.Transit.TransitVehicleKind.Bus12;

        // the caches warm first: one bus of each livery built and freed (its meshes stay, as in the game after the first spawn)
        for (int livery = 0; livery < 2; livery++)
            if (Build(host, kind, livery, view) is { } warm) Free(warm);
        var start = Sample.Now();
        Log("start (caches warm)", start, start, 1);

        var buses = new List<Node3D[]>();
        for (int i = 0; i < n; i++)
            if (Build(host, kind, i % 2, view) is { } units) buses.Add(units);
        if (buses.Count < n)
        {
            GD.Print($"[{Tag}] RESULT: FAILED ({buses.Count} of {n} buses built)");
            return 1;
        }
        var built = Sample.Now();
        Log($"{n} buses", built, start, n);
        foreach (var b in buses) Free(b);
        var freed = Sample.Now();
        Log($"{n} buses freed", freed, start, n);

        var screens = new List<Stops.NextStopsDisplay>();
        for (int i = 0; i < n; i++)
        {
            var d = new Stops.NextStopsDisplay();
            host.AddChild(d);
            d.Show(view);
            screens.Add(d);
        }
        var shown = Sample.Now();
        Log($"{n} next-stops screens alone", shown, freed, n);
        foreach (var d in screens) d.Free();
        var gone = Sample.Now();
        Log($"{n} screens freed", gone, freed, n);

        // --busmemlines <dir>: what a region's transit_lines.json holds once read as lines (London: 2 MB of JSON)
        if (CmdArgs.Value("--busmemlines") is { } dir)
        {
            var before = Sample.Now();
            var lines = BusLinesFromTransit.Load(dir);
            var read = Sample.Now();
            int trips = 0, points = 0;
            foreach (var l in lines) { trips += l.Timetable.Trips.Count; points += l.Route.Length; }
            Log($"{lines.Count} lines read ({trips} trips, {points} route points)", read, before, Math.Max(1, lines.Count));
            GC.KeepAlive(lines);
        }

        GD.Print($"[{Tag}] RESULT: ok ({n} buses)");
        return 0;
    }

    /// <summary>A drawn bus as <see cref="Traffic"/> spawns one: its units in the tree, its signs set, its screen showing a trip.</summary>
    private static Node3D[]? Build(Node host, Avatar.Transit.TransitVehicleKind kind, int livery, Stops.NextStopsView view)
    {
        var units = Traffic.ModelUnits(kind, 600f, "Bus", out var model, livery);
        if (units is null || model is null) return null;
        foreach (var u in units) host.AddChild(u);
        model.SetDestination(view.Line.Number, view.Line.Colour, view.Line.TextColour, view.Destination);
        model.Display?.Show(view);
        return units;
    }

    /// <summary><c>--busmemlog</c> (#2272, temporary): the game logs its memory at each bus mapping installed and each bus spawned.</summary>
    public static readonly bool LogOn = CmdArgs.Has("--busmemlog");

    /// <summary>One <c>--busmemlog</c> line: no collection (it runs in the game), the working set, its peak, Godot's memory and counts.</summary>
    public static void Note(string what)
    {
        if (!LogOn) return;
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        GD.Print(FormattableString.Invariant(
            $"[{Tag}] {Time.GetTicksMsec() / 1000.0:F1}s {what}: working set {System.Environment.WorkingSet >> 20} MB (peak {p.PeakWorkingSet64 >> 20}), managed {GC.GetTotalMemory(false) >> 20} MB, Godot static {OS.GetStaticMemoryUsage() >> 20} MB, objects {Performance.GetMonitor(Performance.Monitor.ObjectCount):F0}, nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):F0}, resources {Performance.GetMonitor(Performance.Monitor.ObjectResourceCount):F0}"));
    }

    private static void Free(Node3D[] units)
    {
        foreach (var u in units) u.Free();
    }
}
