using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>A door of a terminal's plan where the buses' passengers go in and out.</summary>
/// <param name="Name">The gate's, as the signs have it.</param>
/// <param name="Terminal">The building's id.</param>
/// <param name="Facing">Out of the wall, degrees from north.</param>
/// <param name="Stands">The stands boarded from there.</param>
public sealed record BusDoor(string Name, string Terminal, SitePoint At, double Facing, IReadOnlyList<string> Stands);

/// <summary>The doors to the buses of an airport's terminals (#3010): the plans' own, so everybody who plans the buses has the same.</summary>
public static class BusDoors
{
    /// <param name="known">Terminals that are planned already; the others with a bus gate are planned here: up to seconds, for a worker.</param>
    public static List<BusDoor> Of(AirportSite site, IEnumerable<(TerminalPlace Place, TerminalPlan Plan)>? known = null)
    {
        var all = new List<BusDoor>();
        var gates = TerminalPlace.BusGates(site);
        if (gates.Count == 0) return all;
        var plans = (known ?? []).ToDictionary(k => k.Place.Terminal.Id, k => k.Plan, StringComparer.Ordinal);
        var with = gates.Values.Select(g => g.Terminal).ToHashSet(StringComparer.Ordinal);
        foreach (var place in TerminalPlace.Of(site))
        {
            string id = place.Terminal.Id;
            if (with.Contains(id) && (plans.GetValueOrDefault(id) ?? TerminalPlanner.Plan(place.Input, out _)) is { } plan) all.AddRange(Of(place, plan, gates));
        }
        return all;
    }

    private static IEnumerable<BusDoor> Of(TerminalPlace place, TerminalPlan plan, Dictionary<string, (string Terminal, string Gate)> gates)
    {
        SitePoint On(Vector2 at)
        {
            var p = plan.Frame.Out(at);
            var g = Ellipsoid.Wgs84.ToGeodetic(place.Frame.ToEcef(p.X, 0, p.Y));
            return place.Site.FromGeo(g.LatDeg, g.LonDeg);
        }
        foreach (var d in plan.Doors)
        {
            if (d.Kind != DoorKind.Apron || d.To != TerminalDoor.Outside || d.Ref == null) continue;
            var stands = gates.Where(g => g.Value.Terminal == place.Terminal.Id && g.Value.Gate == d.Ref).Select(g => g.Key).Order(StringComparer.Ordinal).ToList();
            if (stands.Count == 0) continue;
            var (at, before) = (On(d.At), On(d.At + d.Out * 10));
            yield return new BusDoor(d.Ref, place.Terminal.Id, at, Math.Atan2(before.X - at.X, before.Y - at.Y) * 180 / Math.PI, stands);
        }
    }
}

/// <summary>
/// One bus with a flight's people (#3010): when its doors are open and on which side, and how many are in it. By the clock alone, the bus's
/// own where somebody holds it up. <see cref="ServiceRun.Legs"/>: to the people, with them, home.
/// </summary>
/// <param name="People">Who it is for, not all of whom need come.</param>
/// <param name="First">The side of its doors where they get in: 1 its right, −1 its left.</param>
/// <param name="Second">And where they get out.</param>
public sealed record BusTrip(ServiceRun Run, BusVisit Visit, int People, int First, int Second)
{
    /// <summary>It has stood so long when its doors open, and they are shut so long before it leaves, s.</summary>
    public const double OpensAfter = 1.5, ShutBefore = 4;
    /// <summary>A leaf's way, s.</summary>
    public const double Leaf = 1.2;

    public ServiceLeg With => Run.Legs[1];
    public ServiceLeg Home => Run.Legs[2];
    /// <summary>Where people get in, and where they get out.</summary>
    public RampPose From => With.Way.Start;
    public RampPose To => With.Way.End;
    /// <summary>When its doors are open for those who get in.</summary>
    public (double From, double To) In => (Run.Legs[0].To + OpensAfter, With.From - ShutBefore);
    public (double From, double To) Out => (With.To + OpensAfter, Home.From - ShutBefore);

    /// <summary>The side that is open: 1 its right, −1 its left, 0 none.</summary>
    public int Open(double t) => t >= In.From && t < In.To ? First : t >= Out.From && t < Out.To ? Second : 0;

    /// <summary>How far the doors of a side are open, 0..1.</summary>
    public float Aside(int side, double t) => MathF.Max(side == First ? Leaves(In, t) : 0, side == Second ? Leaves(Out, t) : 0);
    private static float Leaves((double From, double To) open, double t) =>
        (float)Math.Clamp(Math.Min((t - open.From) / Leaf, (open.To - t) / Leaf + 1), 0, 1);

    /// <summary>How many are in it: they come one by one and go one by one.</summary>
    public int Aboard(double t)
    {
        if (t < In.From || t > Out.To) return 0;
        double part = t < In.To ? (t - In.From) / Math.Max(1, In.To - In.From) : t < Out.From ? 1 : 1 - (t - Out.From) / Math.Max(1, (Out.To - Out.From) * 0.7);
        return (int)Math.Round(People * Math.Clamp(part, 0, 1));
    }
}

/// <summary>What a flight's passenger is told of its buses.</summary>
public enum BusWord : byte
{
    /// <summary>None goes there: on foot.</summary>
    None,
    /// <summary>The next is not there yet.</summary>
    Comes,
    /// <summary>One stands with its doors open.</summary>
    Stands,
    /// <summary>The last has left.</summary>
    Gone,
}

/// <summary>The buses of one flight, in the order they leave.</summary>
public sealed class FlightBuses(IEnumerable<BusTrip> trips)
{
    public readonly List<BusTrip> Trips = [.. trips.OrderBy(t => t.With.From)];

    /// <summary>What to say now, and of which bus: the one that stands or comes, or the last.</summary>
    public (BusWord Word, BusTrip? Trip) Now(double t)
    {
        BusTrip? next = null;
        foreach (var b in Trips)
        {
            if (t >= b.In.To) continue;
            if (t >= b.In.From) return (BusWord.Stands, b);
            next ??= b;
        }
        return next != null ? (BusWord.Comes, next) : Trips.Count > 0 ? (BusWord.Gone, Trips[^1]) : (BusWord.None, null);
    }
}
