using Godot;
using UnitSport.Adventure;
using UnitSport.Adventure.Navigation;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// Follows a place of the convention (#2342, the Journal's "Find your way"): the tracked place every compass, marker, watch and gust already
/// reads (<see cref="AdventureService.TrackPlace(string, GlobalPos, float, TrackMark)"/>), moved as the player gets nearer. Outdoors an
/// outdoor place is its spot, and a room is <b>the main street door of its building</b> (the building's point until that door is drawn);
/// inside the right building it is the room itself, and inside any other the nearest way out, so the marker never points at the world
/// 3 km above an interior. It ends on arrival with a line, when the plan has no such room, when the convention is over, and quietly when
/// the player tracks something else. This client only; looked at twice a second.
/// </summary>
public partial class FurconTrack : Node
{
    /// <summary>How near an outdoor place is reached, m; a spot inside a room (the bar, a stage's front) is <see cref="SpotM"/>.</summary>
    public const double ArriveM = 12;

    private const float SpotM = 2.5f;
    private const double LookEvery = 0.5, DoorReachM = 150;
    private const float DoorHeightM = 2.8f, RoomHeightM = 1.7f;

    public static FurconTrack? Instance { get; private set; }

    private readonly Func<FootPlayer?> _player;
    private double _since;
    private (string Label, GlobalPos At)? _told;
    private bool _wasInside;

    /// <summary>The place followed (<see cref="FurconPlace"/>), or null.</summary>
    public string? Place { get; private set; }

    public FurconTrack(Func<FootPlayer?> player)
    {
        _player = player;
        Name = "FurconTrack";
    }

    public FurconTrack() : this(() => null) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>The places the Journal offers: all but the dealers' numbered stalls and tables, which stand in their hall.</summary>
    public static readonly string[] Offered = FurconPlace.All.Except(FurconPlace.StallIds).Except(FurconPlace.TableIds).ToArray();

    /// <summary>The place's name as a label begins with it.</summary>
    public static string Title(string place)
    {
        string t = FurconPlace.Title(place);
        return char.ToUpperInvariant(t[0]) + t[1..];
    }

    private static BuildingType BuildingOf(string place) => Array.IndexOf(FurconPlace.InHotel, place) >= 0 ? BuildingType.ConHotel
        : Array.IndexOf(FurconPlace.InHostel, place) >= 0 ? BuildingType.ConHostel : BuildingType.None;

    private static string Named(BuildingType b) => b == BuildingType.ConHostel ? "hostel" : "hotel";

    /// <summary>Follows a place, instead of whatever was tracked.</summary>
    public void Follow(string place)
    {
        if (FurconService.Instance is not { } svc || svc.PlaceOf(place) == null) return;
        Place = place;
        _told = null;
        _wasInside = false;
        var b = BuildingOf(place);
        // inside a building the first look says what the marker shows
        if (_player() is not { } me || !InteriorManager.InInteriorSpace(me.GlobalPosition))
            svc.Toast?.Invoke(b == BuildingType.None ? $"Follow the amber marker to the {Plain(place)}." : $"Follow the amber marker to the {Named(b)}'s door, then to the {Plain(place)}.");
        Look();
    }

    /// <summary>A title that reads after "the".</summary>
    private static string Plain(string place)
    {
        string t = FurconPlace.Title(place);
        return t.StartsWith("the ", StringComparison.Ordinal) ? t[4..] : t;
    }

    /// <summary>Stops following (the Journal's button, arrival).</summary>
    public void Stop(string? why = null)
    {
        bool mine = Ours();
        Place = null;
        _told = null;
        if (mine) AdventureService.Instance?.UntrackPlace();
        if (why != null) FurconService.Instance?.Toast?.Invoke(why);
    }

    /// <summary>Whether what is tracked is still what this set.</summary>
    private bool Ours() => _told is { } t && AdventureService.Instance?.TrackedPlace is { } p && p.Label == t.Label;

    public override void _Process(double delta)
    {
        if (Place == null || (_since += delta) < LookEvery) return;
        Look();
    }

    private void Look()
    {
        _since = 0;
        if (Place is not { } place) return;
        if (_told != null && !Ours()) { Stop(); return; }   // another place was tracked, or this one let go
        if (FurconService.Instance is not { Running: not null, Site: { } site } svc) { Stop($"{FurconBrand.Name} is over: nothing to follow any more."); return; }
        if (_player() is not { Origin: { } origin } me || !IsInstanceValid(me) || svc.PlaceOf(place) is not { } spot) return;
        var building = BuildingOf(place);

        if (InteriorManager.InInteriorSpace(me.GlobalPosition))
        {
            if (InteriorManager.Instance is not { Current: { } l } im) return;
            var frame = InteriorManager.PlacementFor(l, origin);
            var local = frame.AffineInverse() * me.GlobalPosition;
            if (building == BuildingType.None || l.Type != building)
            {
                // the wrong building: out by its nearest door
                var doors = l.AllEntrances();
                var best = im.InsideDoorAt(l, doors[0]);
                foreach (var e in doors)
                    if (im.InsideDoorAt(l, e) is var d && d.DistanceSquaredTo(me.GlobalPosition) < best.DistanceSquaredTo(me.GlobalPosition)) best = d;
                if (_told == null) svc.Toast?.Invoke($"The {Plain(place)} is not in this building: the marker shows the way out.");
                Point($"Way out to the {Plain(place)}", origin.ToGlobal(best), RoomHeightM);
                return;
            }
            ConSpot? room = null;
            foreach (var s in ConPlaces.Of(l)) if (s.Place == place) { room = s; break; }
            if (room is not { } r) { Stop($"You are in the {Named(building)}, but it has no {Plain(place)}. Tracking stopped."); return; }
            if (Reached(l, local, r)) { Stop($"You are at the {Plain(place)}."); return; }
            if (!_wasInside) svc.Toast?.Invoke($"The marker shows the {Plain(place)} now.");
            _wasInside = true;
            Point(Title(place), origin.ToGlobal(frame * new Vector3(r.X, l.FloorY(r.Floor), r.Z)), RoomHeightM);
            return;
        }

        _wasInside = false;
        if (building == BuildingType.None)
        {
            if (me.Global.HorizontalDistanceTo(spot.At) <= ArriveM) { Stop($"You are at the {Plain(place)}."); return; }
            Point(Title(place), spot.At, 0, ground: true);
            return;
        }
        var house = building == BuildingType.ConHostel ? FurconPlaces.HostelOf(site.Pos) : site.Pos;
        if (StreetDoor(building, house, origin) is { } door) Point($"{Title(place)} · {Named(building)} door", door, DoorHeightM);
        else Point($"{Title(place)} · {Named(building)}", house, 0, ground: true);
    }

    /// <summary>In the room (a room's place reaches its walls), or beside the spot inside one.</summary>
    private static bool Reached(InteriorLayout l, Vector3 local, ConSpot r)
    {
        if (InteriorManager.FloorAt(l, local.Y) != r.Floor) return false;
        var at = new Vector2(local.X, local.Z);
        var to = new Vector2(r.X, r.Z);
        if (r.Radius <= 0) return at.DistanceTo(to) <= SpotM;
        int room = InteriorNav.RoomAt(l.Floors[r.Floor], to);
        return room >= 0 && InteriorNav.RoomAt(l.Floors[r.Floor], at) == room;
    }

    /// <summary>The main street door of the convention's hotel or hostel, its sill; null while its tile is not drawn.</summary>
    public static GlobalPos? StreetDoor(BuildingType building, GlobalPos near, WorldOrigin origin)
    {
        DoorIndex.Entry? best = null;
        foreach (var doors in DoorIndex.ByTile)
            foreach (var d in doors)
                if (d.Landmark == building && (best is not { } b || d.Key.Slot < b.Key.Slot) && origin.ToGlobal(d.World).HorizontalDistanceTo(near) < DoorReachM)
                    best = d;
        return best is { } e ? origin.ToGlobal(e.World) : null;
    }

    /// <summary>Tracks a point when it is another one than now.</summary>
    private void Point(string label, GlobalPos at, float heightM, bool ground = false)
    {
        if (_told is { } t && t.Label == label && t.At.HorizontalDistanceTo(at) < 0.5) return;
        _told = (label, at);
        AdventureService.Instance?.TrackPlace(label, at, 0, new TrackMark(ground ? null : (float)at.Alt, heightM, Tall: true, OwnEnd: true));
    }
}
