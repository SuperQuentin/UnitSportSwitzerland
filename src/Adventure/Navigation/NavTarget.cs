using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;

namespace UnitSport.Adventure.Navigation;

/// <summary>How a tracked place is marked (#2342); the default is what every place had: at the ground, 2.5 m up, let go within 15 m.</summary>
/// <param name="Alt">Its altitude when it is not on the ground (a room of an interior, a door's sill); null reads the ground.</param>
/// <param name="HeightM">The marker's height over it; 0 = the usual one.</param>
/// <param name="Tall">A beacon: the farther the place, the higher the diamond stands over it, on a line down to the spot (<see cref="NavMath.BeaconHeight"/>).</param>
/// <param name="OwnEnd">Who tracks it ends it: coming near does not (a door is not yet the room behind it).</param>
public readonly record struct TrackMark(float? Alt = null, float HeightM = 0, bool Tall = false, bool OwnEnd = false);

/// <summary>
/// The tracked target as navigation draws it (#1226, navigation plan 3), client side: the service's
/// <see cref="AdventureService.TrackedTarget"/> (a quest's step, or a place, a pin, a party member tracked with
/// <see cref="AdventureService.TrackPlace"/>, the newest choice winning), plus its altitude: a catalogue POI's own
/// (a summit's), else the ground there when the tile is loaded. Re-read on <c>TrackedChanged</c>, never polled; the
/// compass, the marker and the gust read <see cref="Current"/>.
/// </summary>
public static class NavTarget
{
    /// <summary>The ground height at a point (LV95), set by the client world.</summary>
    public static Func<double, double, float?>? GroundAt { get; set; }

    /// <summary>The ground height under a <see cref="GlobalPos"/>, or null when unknown (see <see cref="GroundAt"/>).</summary>
    public static float? GroundUnder(GlobalPos at) => GroundAt?.Invoke(at.Lv95.E, at.Lv95.N);

    private static (string Label, double E, double N, float RadiusM)? _cached;
    private static float? _alt;
    private static TrackMark _mark;

    /// <summary>How it is marked (#2342).</summary>
    public static TrackMark Mark
    {
        get
        {
            Refresh();
            return _mark;
        }
    }
    private static readonly List<Poi> Near = new();
    private static int _version;

    /// <summary>Bumped whenever the target changes (consumers rebuild their text then).</summary>
    public static int Version => Refresh();

    /// <summary>What is tracked now, or null.</summary>
    public static (string Label, double E, double N, float RadiusM)? Current
    {
        get
        {
            Refresh();
            return _cached;
        }
    }

    /// <summary>The target's altitude, metres, or null when not known yet (its tile not loaded).</summary>
    public static float? Alt
    {
        get
        {
            Refresh();
            if (_alt == null && _cached is { } t) _alt = GroundAt?.Invoke(t.E, t.N);
            return _alt;
        }
    }

    private static int Refresh()
    {
        var now = AdventureService.Instance?.TrackedTarget;
        var mark = AdventureService.Instance?.TrackedMark ?? default;
        if (now == _cached && mark == _mark) return _version;
        _cached = now;
        _mark = mark;
        _alt = mark.Alt;
        _version++;
        if (_alt != null) return _version;
        if (now is { } t && PlacesService.Instance is { } places)
        {
            // a catalogue POI there: its own altitude (a summit, not the ground beside it)
            places.Catalogue.Near(t.E, t.N, 5, Near);
            foreach (var p in Near)
                if (p.Elevation > 0) { _alt = p.Elevation; break; }
        }
        return _version;
    }
}
