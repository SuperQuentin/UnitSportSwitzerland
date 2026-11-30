using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// Timetabled trams (#2070): the trips of each tram line's repeated hour on the shared simulation clock, as the buses' (#2064).
/// A timetabled tram is a tram <see cref="Vehicle"/> on the tram graph (<see cref="StepTram"/>: its line's speeds, its curves,
/// its tram signals, what stands on its track ahead) whose legs are its line's (<see cref="BusMap"/>, the line mapped onto the
/// tram graph as a bus line is onto the roads) and whose stops and speed come from its timetable (<see cref="TransitLimit"/>,
/// <see cref="BusPacing"/>): it waits at a stop when early, shortens its dwell when late, paces to its next stop's time. Spawned
/// out of sight where the schedule puts its trip, put back on time when far behind and unseen, dropped after its stand at the
/// terminus: the buses' code (<see cref="StepLines"/>), with the trams' <see cref="LineSet"/>. Random trams still spawn, but only
/// on the tracks no line runs on. Docs: <c>docs/notes/world/traffic-trams-timetabled.md</c>.
/// </summary>
public partial class Traffic
{
    /// <summary>The lines the timetabled trams run (set by the loader: the <c>Tram</c> lines of <c>transit_lines.json</c>); none: no timetabled tram.</summary>
    public static IReadOnlyList<BusLine> TramLines { get; set; } = [];

    /// <summary>The tram graph's edges some line's trams run on (#2070): random trams do not spawn there.</summary>
    private readonly HashSet<LaneEdge> _tramLineEdges = new();

    private Func<LaneEdge, float>? _tramSpawnWeight;

    /// <summary>A random tram spawns on a track of its own (<see cref="TramWeight"/>) that no timetabled line runs on.</summary>
    private Func<LaneEdge, float> TramSpawnWeightFn => _tramSpawnWeight ??= e => _tramLineEdges.Contains(e) ? 0f : TramWeight(e);

    private void NoteTramLineEdges(List<BusMap> maps)
    {
        _tramLineEdges.Clear();
        foreach (var m in maps)
            foreach (var (e, _) in m.Legs) _tramLineEdges.Add(e);
    }

    /// <summary>
    /// A tram trip running now, out of sight where its schedule puts it (#2070, the buses' <see cref="SpawnBus"/>): its nose at the
    /// line metres <see cref="BusTimetable.Where"/> gives, its sections laid back along its line's legs, its signs set once. Not
    /// within <see cref="TramSpawnClear"/> m behind or ahead of a tram going its way.
    /// </summary>
    private void SpawnTimedTram(BusMap map, BusRun run, long key, double now, Vector3 focus)
    {
        var place = map.Line.Timetable.Where(run, now);
        float front = map.LaneOf(place.Distance);
        if (float.IsNaN(front) || map.LegAt(front) is not var (leg, arc)) return;
        // not in the last metres of a piece that ends short of the terminus: it would leave the line at once
        if (map.Stopped is not null && map.TableLane[^1] - front < 60f) return;
        var (edge, forward) = map.Legs[leg];
        var (spot, dir) = edge.Sample(forward ? arc : edge.Length - arc);
        if (!forward) dir = -dir;
        float d = MathX.Flat(spot - focus).Length();
        if (d < BusSpawnMin || d > BusSpawnMax) return;
        foreach (var (pos, _) in _obstacles)
            if (MathX.Flat(pos - spot).Length() < BusSpawnMin) return;
        foreach (var t in _trams)
            if (MathX.Flat(t.Head - spot).Length() < TramSpawnClear && t.Route.At(0).Dir.Dot(dir) > 0f) return;
        // one consist and livery a line, both ways (its id's characters summed: the same on every peer)
        int look = map.Line.Id.Length > 0 ? map.Line.Id.Sum(c => c) : map.Index;
        // #2071's models: a Tango where the old consist was the long one, a Flexity (Cityrunner) for the short (both run every
        // Geneva line, the data names neither); the old box sections where the factory gives no layout
        var kind = (look & 1) == 0 ? Avatar.Transit.TransitVehicleKind.TramTango : Avatar.Transit.TransitVehicleKind.TramFlexity;
        var spec = TransitSpec(kind);
        var lengths = spec?.SectionLengths ?? ((look & 1) == 0 ? TramLong : TramShort);
        var tram = AddTram(edge, forward, forward ? arc : edge.Length - arc, lengths, spec?.Gangway ?? TramGangway, TramStreet, look,
            spec is null ? null : kind);
        var ride = new BusRide { Tram = true, Map = map, Run = run, Key = key };
        tram.Bus = ride;
        tram.Planned = map.Legs;
        if (!LayBus(tram, map, place.Distance, place))
        {
            _trams.Remove(tram);
            foreach (var u in tram.Units) _byBody.Remove(u.GetInstanceId());
            tram.Free();
            return;
        }
        tram.Speed = (float)place.Speed;
        // its signs, once for the trip: the line's number and the trip's destination on the head, the number at the rear (none
        // undrawn, #2062 P1)
        if (tram.Model is { } model) model.SetDestination(map.Line.Number, map.Line.Colour, map.Line.TextColour, map.Line.Destination(run.Trip));
        else if (Drawn) TrafficBusMeshBuilder.TramSigns(tram.Units[0], lengths[0], tram.Units[^1], lengths[^1], map.Line.Number, map.Line.Destination(run.Trip));
        _tramSet.Vehicles.Add(tram);
        _tramSet.Live.Add(key);
        _tramSet.Spawned++;
    }
}
