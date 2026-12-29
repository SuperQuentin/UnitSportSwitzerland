using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Info;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Passenger;

/// <summary>An information desk's answers (#3296): worked out on a worker as somebody comes to it, and kept with the plan.</summary>
public partial class AirPassengers
{
    private sealed class DeskJobs { public readonly Dictionary<TerminalAnchor, Task<DeskTalk>> Of = []; }

    private static readonly ConditionalWeakTable<TerminalPlan, DeskJobs> s_desks = new();

    /// <summary>What a desk's clerk knows of the terminal, null while it is worked out.</summary>
    internal static DeskTalk? TalkOf(TerminalPlan plan, TerminalAnchor desk)
    {
        var jobs = s_desks.GetValue(plan, static _ => new DeskJobs()).Of;
        if (!jobs.TryGetValue(desk, out var job)) jobs[desk] = job = TerminalBuilding.Aside(() => new DeskTalk(plan, AirportTerminals.WalkOf(plan), desk));
        return job.IsCompletedSuccessfully ? job.Result : null;
    }

    /// <summary>The stops outside by the marked ways to them (<see cref="LandsideStore"/>), the nearest of each kind; empty while they are not known.</summary>
    internal static List<DeskOutside> OutsideOf(TerminalPlace place, TerminalPlan plan)
    {
        var l = new List<DeskOutside>();
        if (LandsideStore.Of(place, plan) is not { } ready) return l;
        foreach (var walk in ready.Plan.Walks.Walks)
        {
            DeskTopic? topic = ready.Plan.Walks.Places[walk.Place].Kind switch
            {
                AccessPlaceKind.Station => DeskTopic.Station, AccessPlaceKind.Tram => DeskTopic.Tram, AccessPlaceKind.Bus => DeskTopic.Bus, AccessPlaceKind.TaxiRank => DeskTopic.Taxi, _ => null,
            };
            if (topic is not { } t) continue;
            var way = ready.Way(walk);
            float metres = 0;
            for (int i = 1; i < way.Count; i++) metres += way[i].DistanceTo(way[i - 1]);
            int had = l.FindIndex(o => o.Topic == t);
            if (had < 0) l.Add(new(t, metres));
            else if (l[had].Metres > metres) l[had] = new(t, metres);
        }
        return l;
    }

    /// <summary>What is so for this passenger's own bag, "" when they have dropped none.</summary>
    internal string BagWord => Record.BagDropped ? "Your bag is checked in: it travels with you." : "";
}
