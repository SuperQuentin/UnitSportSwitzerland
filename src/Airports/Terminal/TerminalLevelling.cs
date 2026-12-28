using System;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// How high a terminal's floors stand (#2653), one rule for every airport. The street doors are wanted at the kerb's height and the
/// gates' floor at the apron's. Where the two are near each other, one floor serves both, half way between them; where they are
/// nearer to a storey apart and the building can have two, the upper floor is on the higher side and the lower one on the other.
/// What is still left over is halved between the two sides, and taken up by the ground before the doors (<see cref="TerminalApron"/>).
/// </summary>
public static class TerminalLevelling
{
    /// <summary>The upper floor over the lower one, metres.</summary>
    public const float MinStorey = 4.4f, MaxStorey = 6.5f;
    /// <summary>A mapped storey lower than this is none: its building's height is wrong.</summary>
    private const float LeastStorey = 2.5f;

    /// <summary>The ground floor (m above the airport's origin), the roof over it, and the storey the ground's step makes.</summary>
    public readonly record struct Levels(double Floor, float Roof, UphillSide Uphill, float Storey);

    public static Levels Of(AirportSite site, SiteTerminal t, SiteKerb? kerb, bool main)
    {
        double street = main && kerb != null ? kerb.Ground : double.NaN, apron = Apron(site, t, kerb);
        // (a height its mapped storeys could not stand up in is a part's, a canopy's or a mistake: the storeys are what somebody counted, #3177)
        double tall = !t.IsInferred(nameof(SiteTerminal.Levels)) && t.Height < t.Levels * LeastStorey ? t.Levels * MinStorey : t.Height;
        float Roof(double floor) => (float)Math.Round(Math.Clamp(t.Base + tall - floor, 5, 45), 2);
        if (!double.IsFinite(street) || !double.IsFinite(apron))
        {
            double floor = double.IsFinite(apron) ? apron : double.IsFinite(street) ? street : t.Base;
            return new(floor, Roof(floor), UphillSide.None, 0);
        }
        double step = apron - street, high = Math.Abs(step), low = Math.Min(apron, street);
        float storey = (float)Math.Round(Math.Clamp(high, MinStorey, MaxStorey), 2);
        if (Math.Abs(high - storey) < high)
        {
            double floor = Math.Round(low + (high - storey) / 2, 2);
            var outline = t.Outline.Outer.Select(p => new Vector2((float)p.X, (float)-p.Y)).ToList();
            var middle = kerb!.Line[kerb.Line.Count / 2];
            var input = new TerminalInput { Key = t.Id, Outline = outline, Kerb = new Vector2((float)middle.X, (float)-middle.Y) };
            if (TerminalPlanner.Stacks(input, Roof(floor), storey)) return new(floor, Roof(floor), step > 0 ? UphillSide.Apron : UphillSide.Street, storey);
        }
        double between = Math.Round((apron + street) / 2, 2);
        return new(between, Roof(between), UphillSide.None, 0);
    }

    /// <summary>
    /// The apron's height at a terminal: the middle one of its contact stands; without any, of the ground round its walls, away
    /// from the kerb when it has one.
    /// </summary>
    public static double Apron(AirportSite site, SiteTerminal t, SiteKerb? kerb)
    {
        double stands = SiteLevels.Median(site.Stands.Where(s => s.Kind == StandKind.Contact && s.Terminal == t.Id).Select(s => s.Ground));
        if (double.IsFinite(stands) || t.Round.Count == 0) return stands;
        var round = SiteLevels.Points(t.Outline.Outer).Zip(t.Round).ToList();
        if (kerb == null) return SiteLevels.Median(t.Round);
        var street = kerb.Line[kerb.Line.Count / 2];
        // the half of the wall that is farther from the kerb
        return SiteLevels.Median(round.OrderByDescending(r => r.First.Wall.DistanceTo(street)).Take(Math.Max(1, round.Count / 2)).Select(r => r.Second));
    }
}
