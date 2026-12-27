using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The streets that cross a lane to a terminal's kerb once that is laid lower (by a terminal's own ground or by <see cref="StreetGrades"/>, #3112). In a survey's data both
/// met at one junction, on the slope drawn under a deck. The lane takes the junction down, and a street that stays up ends at both its
/// sides, on banks that reach over the lane. Such a street is one deck across.
/// </summary>
public static class LaneDecks
{
    /// <summary>What a lane keeps free under a deck, its slab at its thickest and thinnest, and its surface over its line, metres.</summary>
    public const double Clear = 4.5, Thick = 0.9, Thin = 0.4, Lift = 0.15;
    private const double Same = 1, Joined = 0.5, Mouth = 1, Spare = 0.05;
    /// <summary>A road's bank: a metre down in so many.</summary>
    private const double BankRun = 1.5;

    /// <param name="Was">Its height at each point as the region has it, and as it is laid.</param>
    /// <param name="Other">A bridge or a tunnel.</param>
    public sealed record Street(IReadOnlyList<SitePoint> Line, IReadOnlyList<double> Was, IReadOnlyList<double> Now, double Half, bool Other = false);

    /// <param name="meetings">Where they meet, as the region has it.</param>
    public static List<SiteDeck> Of(IReadOnlyList<Street> streets, IReadOnlyList<StreetGrades.Meeting> meetings)
    {
        var lanes = streets.Where(s => s.Line.Count > 1 && !s.Other && s.Was.Zip(s.Now).Any(h => h.First - h.Second > Same))
            .Select(s => new SiteLane { Line = [.. s.Line], Up = [.. s.Now], Was = [.. s.Was], Half = s.Half }).ToList();
        var decks = new List<SiteDeck>();
        foreach (var m in meetings)
        {
            bool Here(SitePoint p, double up) => p.DistanceTo(m.At) < m.Reach + Mouth && Math.Abs(up - m.Up) < Same;
            var down = lanes.SelectMany(l => new[] { (l.Line[0], l.Was[0], l.Up[0], l.Half), (l.Line[^1], l.Was[^1], l.Up[^1], l.Half) })
                .Where(e => Here(e.Item1, e.Item2) && e.Item2 - e.Item3 > Same).ToList();
            if (down.Count == 0) continue;
            double lane = down.Max(e => e.Item3);
            // the mouths of streets that stay, each with the way out of it
            var stay = new List<(int S, bool First, SitePoint At, double Up, double Out)>();
            for (int s = 0; s < streets.Count; s++)
            {
                var (line, up) = (streets[s].Line, streets[s].Now);
                if (line.Count < 2) continue;
                if (Here(line[0], up[0]) && !down.Any(e => e.Item1.DistanceTo(line[0]) < Joined)) stay.Add((s, true, line[0], up[0], line[1].HeadingTo(line[0])));
                if (Here(line[^1], up[^1]) && !down.Any(e => e.Item1.DistanceTo(line[^1]) < Joined)) stay.Add((s, false, line[^1], up[^1], line[^2].HeadingTo(line[^1])));
            }
            // two that face each other over it are one street; the straightest first
            double Bend((int S, bool First, SitePoint At, double Up, double Out) a, (int S, bool First, SitePoint At, double Up, double Out) b) =>
                a.S == b.S ? double.MaxValue : Math.Max(SiteGeometry.AngleBetween(a.Out, a.At.HeadingTo(b.At)), SiteGeometry.AngleBetween(b.Out, b.At.HeadingTo(a.At)));
            while (stay.Count > 1)
            {
                var (a, b) = stay.SelectMany((p, i) => stay.Skip(i + 1).Select(q => (p, q))).MinBy(e => Bend(e.p, e.q));
                if (Bend(a, b) > 45) break;
                stay.Remove(a);
                stay.Remove(b);
                double room = Math.Min(a.Up, b.Up) + Lift - lane - Clear - Spare;
                if (room < 0) continue;
                var deck = new SiteDeck
                {
                    Line = [Round(a.At), Round((a.At + b.At) * 0.5), Round(b.At)], Up = [Math.Round(a.Up, 2), Math.Round((a.Up + b.Up) / 2, 2), Math.Round(b.Up, 2)],
                    Half = Math.Min(streets[a.S].Half, streets[b.S].Half), Slab = Math.Round(Math.Clamp(room, Thin, Thick), 2),
                };
                foreach (var e in new[] { a, b }) Along(e.S, e.First, deck.Pieces);
                decks.Add(deck);
            }
        }
        return decks;

        // from the lane on, as far as a bank from the street would reach it
        void Along(int s, bool first, List<SiteDeckPiece> pieces)
        {
            var seen = new HashSet<int>();
            while (seen.Add(s) && !streets[s].Other)
            {
                var (line, up) = (streets[s].Line, streets[s].Now);
                var (end, high) = first ? (line[^1], up[^1]) : (line[0], up[0]);
                pieces.Add(new() { From = Round(line[0]), To = Round(line[^1]), UpFrom = Math.Round(up[0], 2), UpTo = Math.Round(up[^1], 2) });
                if (!lanes.Any(l => l.Near(end) is var (far, low, _) && far < l.Half + StreetGrades.Beside + Math.Max(0, high - low) * BankRun)) return;
                var (next, atFirst) = (-1, false);
                for (int o = 0; o < streets.Count && next < 0; o++)
                {
                    if (o == s || streets[o].Line.Count < 2) continue;
                    if (streets[o].Line[0].DistanceTo(end) < Joined && Math.Abs(streets[o].Now[0] - high) < Same) (next, atFirst) = (o, true);
                    else if (streets[o].Line[^1].DistanceTo(end) < Joined && Math.Abs(streets[o].Now[^1] - high) < Same) (next, atFirst) = (o, false);
                }
                if (next < 0) return;
                (s, first) = (next, atFirst);
            }
        }
    }

    private static SitePoint Round(SitePoint p) => new(Math.Round(p.X, 2), Math.Round(p.Y, 2));

    /// <summary>
    /// A rail beside a street, x y z and its top a point. A leaf's shapes hold from their front alone, and a rail's front is on the left of
    /// the way its points run (x east, z south): both sides' rails have the street there.
    /// </summary>
    /// <param name="points">The street's middle, x y z a point.</param>
    /// <param name="off">How far to its right the rail stands, to its left where negative.</param>
    public static float[] Rail(float[] points, float off, float lift, float top)
    {
        int n = points.Length / 3;
        var rail = new float[n * 4];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - 1) * 3, b = Math.Min(n - 1, i + 1) * 3, to = (off > 0 ? i : n - 1 - i) * 4;
            float x = points[b] - points[a], z = points[b + 2] - points[a + 2], by = off / Math.Max(1e-6f, MathF.Sqrt(x * x + z * z));
            (rail[to], rail[to + 1], rail[to + 2], rail[to + 3]) = (points[i * 3] - z * by, points[i * 3 + 1] + lift, points[i * 3 + 2] + x * by, top);
        }
        return rail;
    }
}

/// <summary>A street carried over a lane laid lower (<see cref="LaneDecks"/>).</summary>
public sealed class SiteDeck
{
    /// <summary>The part between its two ends, over the lane, which no road of the region draws, with its height over the airport's plane, m.</summary>
    public List<SitePoint> Line { get; set; } = new();
    public List<double> Up { get; set; } = new();
    public double Half { get; set; }
    /// <summary>How thick it may be, m.</summary>
    public double Slab { get; set; }
    /// <summary>The region's own pieces of it.</summary>
    public List<SiteDeckPiece> Pieces { get; set; } = new();
}

public sealed class SiteDeckPiece
{
    public SitePoint From { get; set; }
    public SitePoint To { get; set; }
    public double UpFrom { get; set; }
    public double UpTo { get; set; }
}
