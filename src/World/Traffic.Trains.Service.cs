using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.World.Rail;

namespace UnitSport.World;

/// <summary>A trip a driver can take where its train stands (#76 T3): the line (index into <see cref="Traffic.TrainLines"/>), the trip's key, what the cab shows.</summary>
public readonly record struct TrainServiceOffer(int Line, long Trip, string Number, string Destination, int Stop, string StopName, string Track, double DepartAt)
{
    /// <summary>A trip a relief card holds for this driver (#2394): listed first, past its departure too while the hold lasts.</summary>
    public bool Relief { get; init; }
}

/// <summary>
/// A taken trip's plan for its driver (#76 T3): the legs the line's mapped piece takes (each as its track piece's id and way, as
/// <see cref="LaneGraphTracks"/> names them), how far along the plan each starts, and per stop of the line its board's place
/// along the plan, how far its platform runs past the board, and the trip's times (simulation clock s). NaN where a stop is not
/// on this piece.
/// </summary>
public sealed class TrainServicePlan
{
    public required int Line;
    public required long Trip;
    public required string Number, Destination;
    public required (long Piece, bool Forward)[] Legs;
    public required float[] LegStart;
    public required float[] Board, Beyond;
    public required double[] Arrive, Depart;
    public required string[] Names, Tracks;
    /// <summary>The stop it was taken at: the first rated.</summary>
    public required int From;
    /// <summary>The last stop this piece holds: the trip ends there.</summary>
    public required int Last;

    /// <summary>
    /// The move off <paramref name="from"/> that keeps to the plan (<see cref="TrackPath.Follow"/>), searched from the leg it is
    /// on; -1 off the plan (the driver's own choice then).
    /// </summary>
    public int Follow(TrackLeg from, List<TrackMove> moves)
    {
        int k = LegOf(from.Piece.Id, from.Forward);
        if (k < 0 || k + 1 >= Legs.Length) return -1;
        var (next, fwd) = Legs[k + 1];
        for (int i = 0; i < moves.Count; i++)
            if (moves[i].Leg.Piece.Id == next && moves[i].Leg.Forward == fwd) return i;
        return -1;
    }

    /// <summary>The plan's leg with this piece run this way, or -1.</summary>
    public int LegOf(long piece, bool forward)
    {
        for (int k = 0; k < Legs.Length; k++)
            if (Legs[k].Piece == piece && Legs[k].Forward == forward) return k;
        return -1;
    }

    /// <summary>Where a place on a track piece is along the plan (m), or NaN off it.</summary>
    public float Along(long piece, bool forward, float arc)
    {
        int k = LegOf(piece, forward);
        return k < 0 ? float.NaN : LegStart[k] + arc;
    }
}

public partial class Traffic
{
    /// <summary>
    /// The trips leaving the platform under <paramref name="head"/> within <paramref name="window"/> s of <paramref name="now"/>
    /// (#76 T3): every mapped train line with a stop board within <paramref name="reach"/> m of the head, each trip's departure
    /// there that runs (the service hours, as the AI's) and that nobody has taken, soonest first.
    /// </summary>
    public void TrainServiceOffers(Vector3 head, double now, List<TrainServiceOffer> into, double window = 900, float reach = 60f)
    {
        into.Clear();
        foreach (var map in _trainSet.Maps)
        {
            var line = map.Line;
            var tt = line.Timetable;
            for (int s = 0; s < map.StopLane.Length; s++)
            {
                if (float.IsNaN(map.StopLane[s]) || map.LegAt(map.StopLane[s]) is not var (leg, arc)) continue;
                var (e, fwd) = map.Legs[leg];
                var at = e.Sample(fwd ? arc : e.Length - arc).Pos;
                if (MathX.Flat(at - head).Length() > reach) continue;
                // the last stop of the piece takes no service
                if (s >= System.Array.FindLastIndex(map.StopLane, l => !float.IsNaN(l))) continue;
                for (int trip = 0; trip < tt.Trips.Count; trip++)
                {
                    double first = tt.Trips[trip].Depart[s];
                    long repeat = (long)System.Math.Ceiling((now - first) / tt.Period);
                    var run = new BusRun(trip, repeat);
                    double dep = tt.DepartAt(run, s);
                    if (dep > now + window) continue;
                    if (!BusService.Runs(trip, BusSkyHourAt(tt.ArriveAt(run, 0)))) continue;
                    if (TrainService.IsTaken(map.Index, run.Key)) continue;
                    into.Add(new TrainServiceOffer(map.Index, run.Key, line.Number, line.Destination(trip), s,
                        s < line.StopNames.Length ? line.StopNames[s] : $"stop {s}", s < line.StopTracks.Length ? line.StopTracks[s] : "", dep));
                }
            }
        }
        // a trip a relief card holds for this peer (#2394): offered at the card's stop alone, first, until the hold lapses
        // (the departure may have passed: the train waits for its holder through the grace, the late start rated)
        foreach (var ((lineIndex, tripKey), hold) in TrainService.Reservations)
        {
            if (!TrainService.ReservedHere(lineIndex, tripKey)) continue;
            foreach (var map in _trainSet.Maps)
            {
                int s = hold.From;
                if (map.Index != lineIndex || s >= map.StopLane.Length || float.IsNaN(map.StopLane[s]) || map.LegAt(map.StopLane[s]) is not var (leg, arc)) continue;
                var (e, fwd) = map.Legs[leg];
                if (MathX.Flat(e.Sample(fwd ? arc : e.Length - arc).Pos - head).Length() > reach) continue;
                var line = map.Line;
                var run = new BusRun((int)(tripKey % 4096), tripKey / 4096);
                into.Add(new TrainServiceOffer(lineIndex, tripKey, line.Number, line.Destination(run.Trip), s,
                    s < line.StopNames.Length ? line.StopNames[s] : $"stop {s}", s < line.StopTracks.Length ? line.StopTracks[s] : "",
                    line.Timetable.DepartAt(run, s)) { Relief = true });
                break;
            }
        }
        into.Sort((a, b) => a.Relief != b.Relief ? (a.Relief ? -1 : 1) : a.DepartAt.CompareTo(b.DepartAt));
    }

    /// <summary>
    /// A taken trip's plan (#76 T3): the mapped piece of line <paramref name="line"/> holding its stop <paramref name="from"/>,
    /// its legs as track pieces, its boards and the trip's times; null where no piece holds it here.
    /// </summary>
    public TrainServicePlan? TrainServicePlanOf(int line, long trip, int from)
    {
        foreach (var map in _trainSet.Maps)
        {
            if (map.Index != line || from >= map.StopLane.Length || float.IsNaN(map.StopLane[from])) continue;
            var l = map.Line;
            var tt = l.Timetable;
            var run = new BusRun((int)(trip % 4096), trip / 4096);
            int n = map.StopLane.Length;
            var legs = new (long, bool)[map.Legs.Count];
            for (int k = 0; k < legs.Length; k++)
            {
                var (e, fwd) = map.Legs[k];
                legs[k] = (LaneGraphTracks.PieceId(e), fwd);
            }
            var arrive = new double[n];
            var depart = new double[n];
            for (int s = 0; s < n; s++) (arrive[s], depart[s]) = (tt.ArriveAt(run, s), tt.DepartAt(run, s));
            return new TrainServicePlan
            {
                Line = line, Trip = trip, Number = l.Number, Destination = l.Destination(run.Trip),
                Legs = legs, LegStart = map.LegStart.ToArray(), Board = (float[])map.StopLane.Clone(),
                Beyond = map.PlatformBeyond.Length == n ? (float[])map.PlatformBeyond.Clone() : System.Linq.Enumerable.Repeat(15f, n).ToArray(),
                Arrive = arrive, Depart = depart,
                Names = System.Linq.Enumerable.Range(0, n).Select(s => s < l.StopNames.Length ? l.StopNames[s] : $"stop {s}").ToArray(),
                Tracks = System.Linq.Enumerable.Range(0, n).Select(s => s < l.StopTracks.Length ? l.StopTracks[s] : "").ToArray(),
                From = from, Last = System.Array.FindLastIndex(map.StopLane, s => !float.IsNaN(s)),
            };
        }
        return null;
    }

    /// <summary>
    /// Every mapped stop board here (#76 T3, the service check): where it is, the way the line runs there, the line's index, the
    /// stop, and how many mapped stops the piece holds from it on.
    /// </summary>
    public IEnumerable<(Vector3 At, Vector3 Dir, int Line, int Stop, int StopsOn, long Piece, bool Forward, float Arc)> TrainServiceBoards()
    {
        foreach (var map in _trainSet.Maps)
        {
            int last = System.Array.FindLastIndex(map.StopLane, l => !float.IsNaN(l));
            for (int s = 0; s < map.StopLane.Length; s++)
            {
                if (float.IsNaN(map.StopLane[s]) || map.LegAt(map.StopLane[s]) is not var (leg, arc)) continue;
                var (e, fwd) = map.Legs[leg];
                var (at, dir) = e.Sample(fwd ? arc : e.Length - arc);
                int on = 0;
                for (int k = s; k <= last; k++) if (!float.IsNaN(map.StopLane[k])) on++;
                yield return (at, fwd ? dir : -dir, map.Index, s, on, LaneGraphTracks.PieceId(e), fwd, arc);
            }
        }
    }

    /// <summary>Whether the traffic's train lines are mapped here (#76 T3: the service check waits for it).</summary>
    public bool TrainLinesMapped => _trainSet.Maps.Count > 0;

    /// <summary>AI trains dropped because a driver took their trip.</summary>
    public int TrainsTakenAway => _trainSet.TakenAway;

    /// <summary>Whether an AI train runs trip <paramref name="trip"/> of line <paramref name="line"/> here.</summary>
    public bool AiRuns(int line, long trip)
    {
        foreach (var v in _trainSet.Vehicles)
            if (v.Bus is { } ride && ride.Map.Index == line && ride.Run.Key == trip) return true;
        return false;
    }

    /// <summary>The AI copy of a taken trip goes at once (#76 T3), wherever it is: its driver's train is the trip now.</summary>
    private static bool TakenByADriver(BusMap map, BusRun run) => map.Line.Mode == TransitMode.Train && TrainService.IsTaken(map.Index, run.Key);
}
