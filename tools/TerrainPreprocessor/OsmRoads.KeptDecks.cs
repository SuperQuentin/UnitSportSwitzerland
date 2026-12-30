using System.Collections.Concurrent;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A deck the DTM keeps (#3309): Ontario's HRDEM keeps the road decks over some railways and motorways (Sarnia Rd, the 401),
/// so the line under them drapes up onto the deck and the track climbs 9 m in 25 m. Where a line passes under an OSM bridge
/// and the ground there lies less than <see cref="KeptGap"/> under the deck, the line gets a lowered window: straight
/// between its own ground outside the deck. The game's road blend then cuts the ground down to it, with its cut slopes,
/// as it does under any line laid below the ground (<c>TerrainMeshBuilder.ComputeRoadBlend</c>). The Swiss way needs none of
/// this: swissALTI3D is bare earth, so a line under a bridge already drapes on the true ground.
/// </summary>
public static partial class OsmRoads
{
    /// <summary>A deck whose ground lies less than this under it was kept by the DTM (an open span has metres of gap).</summary>
    public const double KeptGap = 1.5;

    /// <summary>The window runs at least this far past the deck's edge either side, along the lower line.</summary>
    public const double KeptMargin = 5;

    /// <summary>
    /// And on to where the lower line's ground bottoms out within this many metres past the deck's edge: HRDEM keeps more than
    /// the deck (at Sarnia Rd the track's own level is 40-70 m out, the ground under 1 m below the deck 36 m out).
    /// </summary>
    public const double KeptReach = 100;

    /// <summary>A window's end is the nearest point whose ground lies within this of the lowest along its reach.</summary>
    public const double KeptBottom = 0.3;

    /// <summary>The lowered line must clear the deck by this much, or it is a low structure (a culvert), and is left alone.</summary>
    public const double KeptMinClearance = 3;

    /// <summary>The lowered line's grade across the window must stay under this, or it is left alone.</summary>
    public const double KeptMaxGrade = 0.03;

    /// <summary>The crossings logged once a run (a line is cut into every frame that reaches it).</summary>
    private static readonly ConcurrentDictionary<(long Lower, long Deck), bool> KeptLogged = new();

    /// <summary>A part's line on a frame's plane: its points and, for a structure, its heights.</summary>
    private sealed record Planar(Part P, double[] X, double[] Y, double[] Z, double[] Along, bool Structure);

    /// <summary>
    /// The lowered windows of each line that passes under a kept deck, by its index in <paramref name="lines"/>: metres along
    /// it and the ground at each end, merged where two decks' windows meet (the 401's two carriageways).
    /// </summary>
    private static Dictionary<int, List<RoadExtractor.Notch>> KeptDecks<TTile>(List<Planar> lines, IRoadSpace<TTile> space, bool quiet = false)
        where TTile : struct, IEquatable<TTile>
    {
        var result = new Dictionary<int, List<RoadExtractor.Notch>>();
        var decks = new List<(Planar L, double MinX, double MinY, double MaxX, double MaxY)>();
        foreach (var l in lines)
            if (l.Structure && (l.P.Flags & RoadFlags.Bridge) != 0 && l.X.Length >= 2)
                decks.Add((l, l.X.Min(), l.Y.Min(), l.X.Max(), l.Y.Max()));
        if (decks.Count == 0) return result;
        for (int k = 0; k < lines.Count; k++)
        {
            var low = lines[k];
            if (low.Structure || low.X.Length < 2) continue;
            double minX = low.X.Min(), minY = low.Y.Min(), maxX = low.X.Max(), maxY = low.Y.Max();
            List<RoadExtractor.Notch>? found = null;
            foreach (var (deck, dx0, dy0, dx1, dy1) in decks)
            {
                if (dx0 > maxX || dx1 < minX || dy0 > maxY || dy1 < minY) continue;
                if (deck.P.Attr.Layer <= low.P.Attr.Layer) continue;   // over it in OSM, or no crossing at all
                if (Touches(low.P, deck.P)) continue;   // the deck's own approach, or a line that joins it
                if (Crossing(low, deck) is not { } c) continue;
                if (space.Ground.Sample(c.X, c.Y) is not { } g || c.DeckZ - g > KeptGap) continue;   // the DTM has the gap: nothing to do
                double half = (deck.P.Width * 0.5) / Math.Max(c.Sin, 0.3) + KeptMargin;
                if (Bottom(low, c.Along, half, -1, space) is not { } a || Bottom(low, c.Along, half, 1, space) is not { } b) continue;
                var (from, ga) = a;
                var (to, gb) = b;
                if (to - from < 1) continue;
                double line = ga + (gb - ga) * (c.Along - from) / (to - from) + EndLift;
                double clearance = c.DeckZ - line, grade = Math.Abs(gb - ga) / (to - from);
                bool ok = clearance >= KeptMinClearance && grade < KeptMaxGrade;
                if (!quiet && KeptLogged.TryAdd((low.P.Id, deck.P.Id), true))
                {
                    string verdict = ok ? "lowered" : clearance < KeptMinClearance ? "too low, left alone" : "too steep, left alone";
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"  kept deck: {low.P.Uuid} ({low.P.Cls}) under {deck.P.Uuid} at {c.Lat:F5},{c.Lon:F5}: deck {c.DeckZ:F2}, ground {g:F2}, window {to - from:F0} m from {ga:F2} to {gb:F2}, clearance {clearance:F2} m, grade {grade * 100:F1} %: {verdict}"));
                }
                if (ok) (found ??= new()).Add(new RoadExtractor.Notch(from, to, ga, gb));
            }
            if (found != null) result[k] = Merge(found);
        }
        return result;
    }

    /// <summary>Whether two parts share a node (an approach meets its deck; a crossing under it shares none).</summary>
    private static bool Touches(Part a, Part b)
    {
        foreach (long r in a.Refs)
            if (Array.IndexOf(b.Refs, r) >= 0) return true;
        return false;
    }

    /// <summary>
    /// A window's end on one side (<paramref name="dir"/> -1 back, 1 on): from <paramref name="half"/> metres from the crossing
    /// out to <see cref="KeptReach"/> more, every 2 m, the nearest point whose ground lies within <see cref="KeptBottom"/> of the
    /// lowest; its metres along the line and its ground. Null where the ground is unknown there.
    /// </summary>
    private static (double Along, double Ground)? Bottom<TTile>(Planar low, double along, double half, int dir, IRoadSpace<TTile> space)
        where TTile : struct, IEquatable<TTile>
    {
        double end = low.Along[^1];
        var samples = new List<(double M, double G)>();
        for (double d = half; d <= half + KeptReach; d += 2)
        {
            double m = Math.Clamp(along + dir * d, 0, end);
            var (x, y) = At(low, m);
            if (space.Ground.Sample(x, y) is { } g) samples.Add((m, g));
            if (m <= 0 || m >= end) break;
        }
        if (samples.Count == 0) return null;
        double lowest = samples.Min(s => s.G);
        foreach (var s in samples)
            if (s.G <= lowest + KeptBottom) return (s.M, s.G);
        return null;
    }

    /// <summary>Windows that overlap become one, from the first's start to the last's end, on the ground there.</summary>
    private static List<RoadExtractor.Notch> Merge(List<RoadExtractor.Notch> notches)
    {
        notches.Sort((a, b) => a.From.CompareTo(b.From));
        var merged = new List<RoadExtractor.Notch> { notches[0] };
        for (int i = 1; i < notches.Count; i++)
        {
            var last = merged[^1];
            if (notches[i].From > last.To) { merged.Add(notches[i]); continue; }
            var end = notches[i].To > last.To ? notches[i] : last;
            merged[^1] = last with { To = end.To, ZTo = end.ZTo };
        }
        return merged;
    }

    /// <summary>Where <paramref name="low"/> crosses under <paramref name="deck"/> in plan, the first time: metres along the lower line, the deck's height there.</summary>
    private static (double X, double Y, double Along, double DeckZ, double Sin, double Lat, double Lon)? Crossing(Planar low, Planar deck)
    {
        for (int i = 0; i + 1 < low.X.Length; i++)
        {
            double px = low.X[i], py = low.Y[i], rx = low.X[i + 1] - px, ry = low.Y[i + 1] - py;
            for (int j = 0; j + 1 < deck.X.Length; j++)
            {
                double qx = deck.X[j], qy = deck.Y[j], sx = deck.X[j + 1] - qx, sy = deck.Y[j + 1] - qy;
                double den = rx * sy - ry * sx;
                if (Math.Abs(den) < 1e-9) continue;
                double t = ((qx - px) * sy - (qy - py) * sx) / den, u = ((qx - px) * ry - (qy - py) * rx) / den;
                if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                double lr = Math.Sqrt(rx * rx + ry * ry), ls = Math.Sqrt(sx * sx + sy * sy);
                double sin = Math.Abs(den) / Math.Max(lr * ls, 1e-9);
                double lat = low.P.Lat[i] + (low.P.Lat[i + 1] - low.P.Lat[i]) * t, lon = low.P.Lon[i] + (low.P.Lon[i + 1] - low.P.Lon[i]) * t;
                return (px + rx * t, py + ry * t, low.Along[i] + lr * t, deck.Z[j] + (deck.Z[j + 1] - deck.Z[j]) * u, sin, lat, lon);
            }
        }
        return null;
    }

    /// <summary>The point <paramref name="m"/> metres along a line.</summary>
    private static (double X, double Y) At(Planar l, double m)
    {
        int i = Array.BinarySearch(l.Along, m);
        if (i >= 0) return (l.X[i], l.Y[i]);
        i = Math.Clamp(~i, 1, l.X.Length - 1);
        double f = (m - l.Along[i - 1]) / Math.Max(l.Along[i] - l.Along[i - 1], 1e-9);
        return (l.X[i - 1] + (l.X[i] - l.X[i - 1]) * f, l.Y[i - 1] + (l.Y[i] - l.Y[i - 1]) * f);
    }
}
