using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The ground at a terminal where nothing is parked (#2633): its marked ways on foot, and for a goods yard also the terminal's own
/// front, whose data building may read as a warehouse with a lorry park before its doors. Pure; points of the airport's plane.
/// </summary>
public sealed class ClearGround(IReadOnlyList<SitePoint> outline, IReadOnlyList<IReadOnlyList<SitePoint>> ways)
{
    /// <summary>No yard's vehicle within this of a terminal; nothing at all within the second of the middle of a marked way, metres.</summary>
    public const double Yard = 30, Way = 1.5;

    /// <summary>Whether a vehicle would stand in the way, given its two ends and half its width.</summary>
    /// <param name="yard">It is of a goods yard's fleet, not of a car park's.</param>
    public bool Blocks(SitePoint tail, SitePoint nose, double half, bool yard)
    {
        int n = Math.Max(1, (int)Math.Ceiling(tail.DistanceTo(nose)));
        var side = SitePoint.Dir(tail.HeadingTo(nose) + 90) * half;
        for (int i = 0; i <= n; i++)
        {
            var p = tail + (nose - tail) * ((double)i / n);
            if (yard && (SiteGeometry.InRing(outline, p) || SiteGeometry.NearestOnRing(outline, p).Distance < Yard)) return true;
            foreach (var way in ways)
            {
                if (way.Count < 2 || SiteGeometry.NearestOnLine(way, p).Distance is var far && far >= half + Way) continue;
                // (a car's own sides: one that only points at a way along its row is not in it, #3076)
                if (yard || far < Way || SiteGeometry.NearestOnLine(way, p + side).Distance < Way || SiteGeometry.NearestOnLine(way, p - side).Distance < Way) return true;
            }
        }
        return false;
    }
}
