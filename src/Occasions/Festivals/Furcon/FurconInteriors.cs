using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>Where a peer stands inside a convention building: its plan, the floor and room, and its place in the plan's frame.</summary>
public readonly record struct InsideAt(InteriorLayout Layout, int Floor, int RoomIndex, Vector3 Local)
{
    public RoomPlan Room => Layout.Floors[Floor].Rooms[RoomIndex];
}

/// <summary>
/// The bridge between the convention's rooms and its service (#2342, phase 2): a plan of the hotel or the hostel, once a peer has it
/// (<see cref="Planned"/>, from <see cref="InteriorManager"/> on the server, a client and offline alike), registers the places
/// <see cref="ConPlaces"/> reads in it with <see cref="FurconService.RegisterPlace"/> (the programme's rooms, the stage's front, the
/// dealers' stalls and tables); and <see cref="Where"/> says which room of such a plan a peer stands in. Until a plan exists the places
/// stand at their building's point (the service's defaults), which is where the walk to the building starts.
/// </summary>
public static class FurconInteriors
{
    private static FurconService? _for;
    private static readonly HashSet<string> Registered = new(StringComparer.Ordinal);
    private static readonly List<string> Ids = [];

    /// <summary>A plan is known on this peer: registers a convention building's places (once a plan, again after the service was rebuilt).</summary>
    public static void Planned(InteriorLayout l)
    {
        if (!InteriorGenerator.IsCon(l.Type) || FurconService.Instance is not { } svc) return;
        if (_for != svc) { _for = svc; Registered.Clear(); Ids.Clear(); }
        if (!Registered.Add(l.Key)) return;
        if (!BuildingKey.TryParse(l.Key, out var key)) return;
        foreach (var s in ConPlaces.Of(l))
        {
            svc.RegisterPlace(s.Place, At(l, key.Tile, s.Floor, s.X, s.Z), l.Key, s.Radius);
            Ids.Add(s.Place);
        }
        GD.Print($"[furcon] {l.Type} {l.Key}: {ConPlaces.Of(l).Count} places registered");
    }

    /// <summary>The world is going: forgets what was registered.</summary>
    public static void Clear()
    {
        if (_for != null && GodotObject.IsInstanceValid(_for))
            foreach (string id in Ids) _for.UnregisterPlace(id);
        _for = null;
        Registered.Clear();
        Ids.Clear();
    }

    /// <summary>A point of a plan (its frame, a floor) as a position: turned by the plan's yaw, round its centre, in the tile, at the floor's height.</summary>
    public static GlobalPos At(InteriorLayout l, TileId tile, int floor, float x, float z)
    {
        var v = new Basis(Vector3.Up, l.Yaw) * new Vector3(x, 0, z);
        return GlobalPos.OfTile(tile, l.CenterX + v.X, l.MinY + l.FloorY(floor), l.CenterZ + v.Z);
    }

    /// <summary>Checks: says where a peer stands in a synthetic plan, the interior manager not being asked (no built interior in a probe world).</summary>
    public static Func<long, InsideAt?>? Override { get; set; }

    /// <summary>The convention building room <paramref name="peer"/> stands in, or null (outdoors, elsewhere, no body).</summary>
    public static InsideAt? Where(long peer)
    {
        if (Override != null) return Override(peer);
        if (InteriorManager.Instance is not { } im) return null;
        string space = im.SpaceOf(peer);
        if (space.Length == 0 || im.Planned(space) is not { } l || !InteriorGenerator.IsCon(l.Type)) return null;
        if (im.PlayerLocal(peer, l) is not { } at) return null;
        int f = InteriorManager.FloorAt(l, at.Y);
        if (f < 0 || f >= l.Floors.Count) return null;
        int r = InteriorNav.RoomAt(l.Floors[f], new Vector2(at.X, at.Z));
        return r < 0 ? null : new InsideAt(l, f, r, at);
    }

    /// <summary>The nearest standing fan within <paramref name="reach"/> m (on the plan's floor) of a point, for the lounges' cooling.</summary>
    public static bool FanNear(InsideAt at, float reach = 4.5f)
    {
        foreach (var p in ConPlaces.Fans(at.Layout))
            if (p.Floor == at.Floor && new Vector2(p.X - at.Local.X, p.Z - at.Local.Z).LengthSquared() <= reach * reach) return true;
        return false;
    }

    /// <summary>Whether a point is within <paramref name="reach"/> m of the bar's counter (the counter's near face, so its half width and depth count).</summary>
    public static bool AtBar(InsideAt at, float reach) => AtCounter(at, RoomType.ConBar, FurnitureType.BarCounter, reach);

    /// <summary>Whether a point is within <paramref name="reach"/> m of a lobby's con desk (the dealers' stalls are the same piece, in their hall).</summary>
    public static bool AtDesk(InsideAt at, float reach) => AtCounter(at, RoomType.Lobby, FurnitureType.ConDesk, reach);

    private static bool AtCounter(InsideAt at, RoomType room, FurnitureType type, float reach)
    {
        if (at.Room.Type != room) return false;
        foreach (var p in at.Layout.Furniture)
        {
            if (p.Type != type || p.Floor != at.Floor || !at.Room.Holds(p.X, p.Z)) continue;
            // in the counter's own frame the front is +Z: how far the point is from the counter's rectangle
            var local = new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2).Inverse() * new Vector3(at.Local.X - p.X, 0, at.Local.Z - p.Z);
            float dx = Mathf.Max(Mathf.Abs(local.X) - p.W / 2, 0), dz = Mathf.Max(Mathf.Abs(local.Z) - p.D / 2, 0);
            if (dx * dx + dz * dz <= reach * reach) return true;
        }
        return false;
    }
}
