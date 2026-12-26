using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Bridges;

// Plain C# (linked into the unit tests).

/// <summary>
/// An airport's jet bridges by the stand they serve (#424): what its traffic controller asks. Worked out from the network alone, as
/// every peer's terminals are, so nobody is sent one.
/// </summary>
public sealed class SiteBridges
{
    /// <summary>A bridge with the terminal it belongs to.</summary>
    public sealed record Built(TerminalPlace Place, TerminalPlan Plan, BridgePlan Bridge, SiteStand Stand)
    {
        /// <summary>Its place at the door of an aircraft on its stand; null when it cannot be.</summary>
        public BridgeDock? Dock(AirFrame frame) => BridgeMotion.Dock(Bridge, BridgeRule.SillOn(Place, Plan, Stand, frame), 1);

        /// <summary>A place on the Earth in the building's frame.</summary>
        public Vector3 In(EcefPos ecef)
        {
            var (x, y, z) = Place.Frame.ToLocal(ecef);
            var at = Plan.Frame.In(new Vector2((float)x, (float)z));
            return new Vector3(at.X, (float)y, at.Y);
        }

        /// <summary>And back.</summary>
        public EcefPos Out(Vector3 q)
        {
            var at = Plan.Frame.Out(new Vector2(q.X, q.Z));
            return Place.Frame.ToEcef(at.X, q.Y, at.Y);
        }

        /// <summary>A place on its plan in the site's plane.</summary>
        public SitePoint OnSite(Vector2 q)
        {
            var g = Ellipsoid.Wgs84.ToGeodetic(Out(new Vector3(q.X, 0, q.Y)));
            return Place.Site.FromGeo(g.LatDeg, g.LonDeg);
        }
    }

    public IReadOnlyDictionary<string, Built> ByStand { get; }

    /// <summary>Where they stand, waiting and at an aircraft's door, as a row of posts in the site's plane: what an aircraft off its usual way keeps clear of.</summary>
    public IReadOnlyList<Obstacle> Posts { get; }

    private SiteBridges(Dictionary<string, Built> all)
    {
        ByStand = all;
        var posts = new List<Obstacle>();
        foreach (var b in all.Values)
            foreach (var pose in new[] { b.Bridge.Parked, b.Bridge.Usual.At })
                for (float s = 0; s <= pose.Length; s += 1.5f)
                {
                    var p = b.OnSite(b.Bridge.Rotunda + pose.Along * s);
                    posts.Add(new Obstacle(p.X, p.Y, BridgeSize.Drum, true));
                }
        Posts = posts;
    }

    /// <summary>Plans every terminal of the airport that has a stand with a bridge: seconds for a large one, for a worker.</summary>
    public static SiteBridges Of(AirportSite site)
    {
        var all = new Dictionary<string, Built>(StringComparer.Ordinal);
        if (site.JetBridges.Count == 0) return new SiteBridges(all);
        foreach (var place in TerminalPlace.Of(site))
        {
            bool any = false;
            foreach (var s in place.Input.Stands) any |= s.Contact && site.JetBridges.Exists(b => b.Stand == s.Ref);
            if (!any || TerminalPlanner.Plan(place.Input, out _) is not { } plan) continue;
            foreach (var b in Of(place, plan)) all.TryAdd(b.Stand.Id, b);
        }
        return new SiteBridges(all);
    }

    /// <summary>One terminal's.</summary>
    public static List<Built> Of(TerminalPlace place, TerminalPlan plan)
    {
        var all = new List<Built>();
        foreach (var b in BridgeRule.Of(place, plan))
            if (place.Site.Stands.Find(s => s.Id == b.Stand) is { } stand) all.Add(new Built(place, plan, b, stand));
        return all;
    }

    /// <summary>How long the bridge of a stand takes to an aircraft's door, s; null when there is none, or it cannot reach it.</summary>
    public float? Seconds(string stand, AirFrame frame) =>
        ByStand.TryGetValue(stand, out var b) && b.Dock(frame) != null ? BridgeMotion.Seconds(b.Bridge) : null;
}
