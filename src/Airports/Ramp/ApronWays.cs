using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>How the passengers of each of a terminal's gates get to their aircraft (#3102): through its bridge, over the apron on foot, or by bus.</summary>
public static class ApronWays
{
    /// <summary>One walks no further than this from the gate's door to the stand's stop, m.</summary>
    private const float Far = 135;
    /// <summary>Down the aisle and the stairs, ms.</summary>
    private const int Stairs = 40_000;

    /// <param name="bridged">The doors that lead into a bridge.</param>
    /// <returns>By the stand's id.</returns>
    public static Dictionary<string, GateWay> Of(TerminalPlace place, TerminalPlan plan, IReadOnlySet<int> bridged)
    {
        var all = new Dictionary<string, GateWay>(StringComparer.Ordinal);
        var terminals = ApronBuses.Terminals(place.Site);
        foreach (var g in plan.Gates)
        {
            var way = GateWay.Bridged;
            if (!bridged.Contains(g.Door) && place.Site.Stands.Find(s => s.Id == g.Stand) is { } stand)
            {
                if (ApronBuses.NeedsBus(place.Site, terminals, stand)) way = new(ApronWay.Bus, CabinTimes.Walk);
                else if (OnApron(plan, g.Door) && Off(place, plan, plan.Doors[g.Door].At, stand) is < Far and var far)
                    way = new(ApronWay.Foot, Math.Max(CabinTimes.Walk, Stairs + (int)(far / BridgeCrowd.Speed * 1000)));
            }
            all[g.Stand] = way;
        }
        return all;
    }

    /// <summary>Whether a door leads out onto the apron itself: a gate of the floor that is on its ground, or so near that the ground comes up to it.</summary>
    public static bool OnApron(TerminalPlan plan, int door)
    {
        var d = plan.Doors[door];
        if (d.To != TerminalDoor.Outside || d.Kind is not (DoorKind.Gate or DoorKind.Apron)) return false;
        return MathF.Abs(plan.Levels[d.Level].Y - Ground(plan, door)) < TerminalApron.OnFoot;
    }

    /// <summary>The apron before a door, over the ground floor, m.</summary>
    internal static float Ground(TerminalPlan plan, int door)
    {
        float ground = plan.Uphill == UphillSide.Apron ? plan.Levels[^1].Y : 0, best = 20;
        foreach (var r in plan.Rim) if (r.At.DistanceTo(plan.Doors[door].At) is var off && off < best) (best, ground) = (off, r.Y);
        return ground;
    }

    private static float Off(TerminalPlace place, TerminalPlan plan, Vector2 at, SiteStand stand)
    {
        var p = plan.Frame.Out(at);
        var g = Ellipsoid.Wgs84.ToGeodetic(place.Frame.ToEcef(p.X, 0, p.Y));
        return (float)place.Site.FromGeo(g.LatDeg, g.LonDeg).DistanceTo(stand.At);
    }
}
