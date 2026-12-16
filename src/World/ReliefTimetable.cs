using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Adventure.Errands;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// The train lines as the relief driver cards read them (#2394, <c>docs/notes/adventure/relief-driver.md</c>): the same lines,
/// in the same order, as the traffic's <see cref="Traffic.TrainLines"/> (a line is its index on every peer). A client with the
/// traffic reads its list; a dedicated server, which maps no train line, reads <c>transit_lines.json</c> once itself, the
/// way every client does. Its trips leave on the timetable's own clock (<see cref="Traffic.BusClock"/>), in service by the
/// cab's rule (<see cref="BusService.Runs"/> at the trip's start), and a trip driven or held by a card is never offered.
/// </summary>
public sealed class ReliefTimetable : IReliefTimetable
{
    private static IReadOnlyList<BusLine>? _loaded;
    private static string? _loadedFor;

    /// <summary>The train lines: the traffic's when it has them, else read once per map from the files beside the tiles.</summary>
    public static IReadOnlyList<BusLine> Lines
    {
        get
        {
            if (Traffic.TrainLines.Count > 0) return Traffic.TrainLines;
            // another world in the same process reads its own (a line is an index into its map's file)
            string dir = TerrainPaths.FindChunkDir();
            if (_loaded != null && _loadedFor == dir) return _loaded;
            var lines = BusLinesFromTransit.Load(TerrainPaths.FindTransitDirs(dir));
            _loaded = lines.Where(l => l.Mode == Terrain.Format.TransitMode.Train).ToList();
            _loadedFor = dir;
            GD.Print($"[errands] relief cards read {_loaded.Count} train lines");
            return _loaded;
        }
    }

    private readonly List<double> _arrive = new();

    public void Leaving(GlobalPos at, double reachM, double from, double to, List<ReliefTrip> into)
    {
        var lines = Lines;
        double reach2 = reachM * reachM;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var tt = line.Timetable;
            // the last stop takes no service
            for (int s = 0; s + 1 < line.StopPoints.Length; s++)
            {
                if (line.StopPoints[s].HorizontalDistanceSquaredTo(at) > reach2) continue;
                for (int trip = 0; trip < tt.Trips.Count; trip++)
                {
                    double first = tt.Trips[trip].Depart[s];
                    // every run of the trip in the window (a short period puts more than one in it)
                    for (var run = new BusRun(trip, (long)System.Math.Ceiling((from - first) / tt.Period)); ; run = run with { Repeat = run.Repeat + 1 })
                    {
                        double dep = tt.DepartAt(run, s);
                        if (dep > to || !(tt.Period > 0)) break;
                        if (dep < from) continue;
                        if (!BusService.Runs(trip, Traffic.BusSkyHourAt(tt.ArriveAt(run, 0)))) continue;
                        if (TrainService.IsTaken(i, run.Key)) continue;
                        if (Make(i, line, run, s, -1) is { } t) into.Add(t);
                    }
                }
            }
        }
    }

    public ReliefTrip? Trip(int line, long trip, int from, int until)
    {
        var lines = Lines;
        if (line < 0 || line >= lines.Count) return null;
        var l = lines[line];
        var run = BusRun.FromKey(trip);
        if (run.Trip >= l.Timetable.Trips.Count || from < 0 || until <= from || until >= l.StopPoints.Length) return null;
        return Make(line, l, run, from, until);
    }

    /// <summary>The card's trip from stop <paramref name="s"/>, handed back at <paramref name="until"/> (-1: by the card's rule).</summary>
    private ReliefTrip? Make(int index, BusLine line, BusRun run, int s, int until)
    {
        var tt = line.Timetable;
        int n = line.StopPoints.Length;
        if (s >= n - 1) return null;
        double dep = tt.DepartAt(run, s);
        if (until < 0)
        {
            _arrive.Clear();
            for (int k = 0; k < n; k++) _arrive.Add(tt.ArriveAt(run, k));
            until = Relief.UntilOf(s, dep, _arrive);
        }
        string Name(int k) => k < line.StopNames.Length ? line.StopNames[k] : $"stop {k}";
        var lv = line.StopPoints[s].Lv95;
        return new ReliefTrip(index, run.Key, line.Number, line.Destination(run.Trip), s, Name(s), s < line.StopTracks.Length ? line.StopTracks[s] : "",
            until, Name(until), dep, tt.ArriveAt(run, until), lv.E, lv.N);
    }
}
