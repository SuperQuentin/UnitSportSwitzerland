using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// The aircraft that stay parked for anyone to take beside an airport's flights (#422, #2606): each at its own place, unless it is in the
/// way of a stand with a jet bridge there (#424). Then it goes to another stand where it fits, is in no bridge's way and in that of as few
/// other stands as can be, the nearest of those; where there is none it stays away. The same answer on every peer.
/// </summary>
/// <param name="stay">The parked aircraft of <c>airports.json</c> that stay.</param>
/// <param name="bridges">The stands with a bridge (<see cref="Bridges.SiteBridges"/>).</param>
public sealed class ParkedAircraft(AirportSite site, IReadOnlyList<AirportStand> stay, IReadOnlySet<string> bridges)
{
    /// <summary>Kept free round one, m.</summary>
    private const double Clearance = 0.5;

    /// <summary>The ones that stand elsewhere than their file says, by their id.</summary>
    public IReadOnlyDictionary<string, AirportStand> Moved => _moved;
    /// <summary>The ones with no place.</summary>
    public IReadOnlyList<AirportStand> Away => _away;

    /// <summary>Where all that have one stand, once settled.</summary>
    internal IReadOnlyList<Footprint> Places { get; private set; } = [];

    private readonly Dictionary<string, AirportStand> _moved = new(StringComparer.Ordinal);
    private readonly List<AirportStand> _away = [];

    /// <summary>Gives each its place.</summary>
    /// <param name="lost">The stands no flight can use with an aircraft standing there.</param>
    /// <returns>The stands lost to all of them.</returns>
    internal HashSet<string> Settle(Func<Footprint, List<string>> lost)
    {
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var standing = new List<Footprint>();
        var move = new List<(AirportStand Stand, SitePoint At)>();
        foreach (var s in stay)
        {
            var place = s.Place;
            var at = site.FromGeo(place.LatDeg, place.LonDeg);
            var there = At(s.Use, at.X, at.Y, s.TrueHeading);
            var l = lost(there);
            if (l.Exists(bridges.Contains)) { move.Add((s, at)); continue; }
            standing.Add(there);
            gone.UnionWith(l);
        }
        foreach (var (s, own) in move)
        {
            var size = AirportPlanner.SizeOf(s.Use);
            (int Lost, double Far, SiteStand Stand, double X, double Y, Footprint There, List<string> Gone)? best = null;
            foreach (var stand in site.Stands)
            {
                var (x, y) = AirportPlanner.Origin(stand.At.X, stand.At.Y, stand.Heading, size);
                var there = At(s.Use, x, y, stand.Heading);
                if (standing.Exists(o => o.Touches(there)) || !Fits(x, y, stand.Heading, size)) continue;
                var l = lost(there);
                if (l.Exists(bridges.Contains)) continue;
                int more = l.Count(id => !gone.Contains(id));
                double far = own.DistanceTo(new SitePoint(x, y));
                if (best is not { } b || (more, far).CompareTo((b.Lost, b.Far)) < 0) best = (more, far, stand, x, y, there, l);
            }
            if (best is not { } to) { _away.Add(s); continue; }
            standing.Add(to.There);
            gone.UnionWith(to.Gone);
            _moved[s.Id] = Placed(s, to.Stand, new SitePoint(to.X, to.Y));
        }
        Places = standing;
        return gone;
    }

    private static Footprint At(StandUse use, double x, double y, double heading)
    {
        var size = AirportPlanner.SizeOf(use);
        return new Footprint(size.Span, size.Nose, size.Tail, x, y, heading * Math.PI / 180, Clearance, 0);
    }

    /// <summary>All of it on an apron, and none of it in a building.</summary>
    private bool Fits(double x, double y, double heading, AirportPlanner.Size size)
    {
        double reach = size.Span + size.Nose + size.Tail;
        bool Near(SiteArea a) => a.Outer.Count >= 3 && a.Outer.Min(p => p.X) < x + reach && a.Outer.Max(p => p.X) > x - reach
            && a.Outer.Min(p => p.Y) < y + reach && a.Outer.Max(p => p.Y) > y - reach;
        var aprons = site.Aprons.Select(a => a.Area).Where(Near).ToList();
        if (aprons.Count == 0) return false;
        var walls = site.Buildings.Select(b => b.Outline).Concat(site.Terminals.Select(t => t.Outline)).Where(Near).ToList();
        bool inside = false;
        double share = AirportPlanner.PavedFraction(x, y, heading, size, (px, py) =>
        {
            var p = new SitePoint(px, py);
            inside |= walls.Exists(w => SiteGeometry.Contains(w, p));
            return aprons.Exists(a => SiteGeometry.Contains(a, p));
        });
        return !inside && share >= AirportPlanner.PavedShare;
    }

    /// <summary>The same aircraft on another stand, as the file would say it.</summary>
    private AirportStand Placed(AirportStand s, SiteStand to, SitePoint at)
    {
        var g = site.ToGeo(at);
        var (e, n, _) = SwissGeodesy.FromWgs84(new Geodetic(g.Lat, g.Lon, g.H));
        return new AirportStand { Id = s.Id, Ref = to.Ref, Use = s.Use, E = e, N = n, Heading = to.Heading + SwissGeodesy.GridConvergenceDeg(e, n), Ground = double.NaN };
    }
}
