using System;
using System.Collections.Generic;
using System.Linq;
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

    private readonly Lazy<IReadOnlyList<Ramp.BusDoor>> _busDoors;

    /// <summary>The doors its terminals have to the buses (#3010). The first who asks plans the terminals that have such a door and no bridge: for a worker.</summary>
    public IReadOnlyList<Ramp.BusDoor> BusDoors => _busDoors.Value;

    /// <summary>The stairs of the gates no bridge reaches (<see cref="BridgeRule.Stairs"/>).</summary>
    public IReadOnlyList<Built> Stairs { get; }

    private SiteBridges(Dictionary<string, Built> all, AirportSite site, List<Built>? stairs = null)
    {
        (ByStand, Stairs) = (all, stairs ?? []);
        _busDoors = new(() => Ramp.BusDoors.Of(site, all.Values.Select(b => (b.Place, b.Plan)).DistinctBy(b => b.Plan)));
        var posts = new List<Obstacle>();
        foreach (var b in all.Values)
            foreach (var pose in new[] { b.Bridge.Parked, b.Bridge.Usual.At })
                for (float s = 0; s <= pose.Length; s += 1.5f)
                {
                    var p = b.OnSite(b.Bridge.Rotunda + pose.Along * s);
                    posts.Add(new Obstacle(p.X, p.Y, BridgeSize.Drum, true));
                }
        foreach (var b in Stairs)
            for (float s = 0; s <= b.Bridge.Run; s += 1.5f)
            {
                var p = b.OnSite(b.Bridge.Rotunda - b.Bridge.LinkOut * s);
                posts.Add(new Obstacle(p.X, p.Y, BridgeSize.Walk + 0.2f, true));
            }
        Posts = posts;
    }

    /// <summary>Plans every terminal of the airport that has a stand with a bridge: seconds for a large one, for a worker.</summary>
    public static SiteBridges Of(AirportSite site)
    {
        var all = new Dictionary<string, Built>(StringComparer.Ordinal);
        if (site.JetBridges.Count == 0) return new SiteBridges(all, site);
        var stairs = new List<Built>();
        foreach (var place in TerminalPlace.Of(site))
        {
            bool any = false;
            foreach (var s in place.Input.Stands) any |= s.Contact && site.JetBridges.Exists(b => b.Stand == s.Ref);
            if (!any || TerminalPlanner.Plan(place.Input, out _) is not { } plan) continue;
            var its = Of(place, plan);
            foreach (var b in its) all.TryAdd(b.Stand.Id, b);
            foreach (var s in BridgeRule.Stairs(place, plan, its.Select(b => b.Bridge)))
                if (site.Stands.Find(o => o.Id == s.Stand) is { } stand) stairs.Add(new Built(place, plan, s, stand));
        }
        return new SiteBridges(all, site, stairs);
    }

    /// <summary>
    /// What the bridges take up on the apron, in the airport's plane: the rotunda's column, and where a cab with its wheels under it goes between its
    /// waiting place and the door of the stand's usual aircraft; and the gates' stairs.
    /// </summary>
    public List<(SitePoint At, double Heading, float Half, float Across)> Standing()
    {
        var all = new List<(SitePoint, double, float, float)>();
        foreach (var b in Stairs)
            foreach (var s in BridgeRule.Foot(b.Bridge))
            {
                SitePoint from = b.OnSite(s.Middle - s.Along * s.Half), to = b.OnSite(s.Middle + s.Along * s.Half);
                var d = to - from;
                all.Add((from + d * 0.5, Math.Atan2(d.X, d.Y) * 180 / Math.PI, s.Half, s.Across));
            }
        foreach (var b in ByStand.Values)
        {
            Vector2 Cab(in BridgePose p) => b.Bridge.Rotunda + p.Along * p.Length;
            all.Add((b.OnSite(b.Bridge.Rotunda), 0, 1.2f, 1.2f));
            SitePoint from = b.OnSite(Cab(b.Bridge.Parked)), to = b.OnSite(Cab(b.Bridge.Usual.At));
            var d = to - from;
            double far = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            all.Add((from + d * 0.5, far < 0.1 ? 0 : Math.Atan2(d.X, d.Y) * 180 / Math.PI, (float)(far / 2) + 2.2f, 2.2f));
        }
        return all;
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

    /// <summary>
    /// Whether stairs have room at an aircraft's front door (#3154): a bridge that cannot reach it waits by the building, at a wide stand with a small
    /// aircraft often just there.
    /// </summary>
    public bool RoomForStairs(string stand, AirFrame frame)
    {
        if (!ByStand.TryGetValue(stand, out var b)) return true;
        double h = b.Stand.Heading * Math.PI / 180, sin = Math.Sin(h), cos = Math.Cos(h);
        var (ahead, left, _) = frame.Door;
        for (float s = 0; s <= b.Bridge.Parked.Length + 0.5f; s += 0.5f)
        {
            var p = b.OnSite(b.Bridge.Rotunda + b.Bridge.Parked.Along * Math.Min(s, b.Bridge.Parked.Length));
            double dx = p.X - b.Stand.At.X, dy = p.Y - b.Stand.At.Y;
            double along = dx * sin + dy * cos + frame.Wheelbase - ahead, aside = dy * sin - dx * cos - left;
            if (Math.Abs(along) < StairsHalf + BridgeSize.Drum && aside > -BridgeSize.Drum && aside < StairsLong + BridgeSize.Drum) return false;
        }
        return true;
    }

    /// <summary>What the airport's stairs take up from a door out, and to either side of it, m (<see cref="Ramp.RampLayout.StairsRoom"/>).</summary>
    private const double StairsLong = 9.6, StairsHalf = 1.35;
}
