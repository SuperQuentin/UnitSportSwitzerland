using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Cinema;

/// <summary>
/// A camera move <see cref="ShotCamera"/> can fly: the keys, where on their clock it starts, its damping and its handheld drift.
/// A trailer's shot and a story cutscene's shot are both one (#2622).
/// </summary>
public interface ICameraMove
{
    IReadOnlyList<Key> Keys { get; }
    /// <summary>Key time at the move's first frame.</summary>
    double KeysFrom { get; }
    /// <summary>The camera's damping, s (0: none).</summary>
    float Smooth { get; }
    /// <summary>A handheld drift, degrees.</summary>
    float Shake { get; }
}

/// <summary>A place in LV95 and a height: above the ground (<paramref name="Agl"/>) or above the sea.</summary>
public readonly record struct Spot(double E, double N, float H = 0f, bool Agl = true)
{
    /// <summary>The same place, <paramref name="h"/> above the sea.</summary>
    public static Spot Alt(double e, double n, float h) => new(e, n, h, Agl: false);

    /// <summary>Where it is on the Earth: at its own height above the sea, or at <paramref name="ground"/> while it counts from the ground.</summary>
    public Core.GlobalPos Global(double ground) => Core.GlobalPos.FromLv95(E, N, Agl ? ground : H);

    /// <summary>
    /// <paramref name="metres"/> along a bearing on the LV95 grid (0 north, 90 east), same height: a script writing its
    /// places, in grid numbers like its spots (the trailer turns its bearings to true north at load, #1504).
    /// </summary>
    public Spot Toward(float bearing, float metres) =>
        this with { E = E + metres * Math.Sin(Mathf.DegToRad(bearing)), N = N + metres * Math.Cos(Mathf.DegToRad(bearing)) };

    public Spot Up(float h) => this with { H = h };

    /// <summary>The LV95 grid's meridian convergence here, degrees (#1504): a bearing from grid north less this is from true north.</summary>
    public float ConvergenceDeg => (float)Terrain.Format.SwissGeodesy.GridConvergenceDeg(E, N);

    /// <summary><see cref="Toward"/> along a bearing from true north: the local turn its LV95 numbers still need (until G2 D).</summary>
    public Spot TowardTrue(float trueBearing, float metres) => Toward(trueBearing + ConvergenceDeg, metres);

    // ---- abroad, by latitude and longitude (#2294) ------------------------------------------------

    /// <summary>
    /// A place by latitude and longitude (WGS84 degrees: OSM, a map, a survey) in LV95 notation, rigorously, as
    /// <c>--at lat,lon</c> takes it (#2195): a film abroad on cube leaves (London, Ontario). Far from Bern the LV95
    /// grid's metres are not the ground's (1.7 of them a metre at London) and its north turns away from true north:
    /// write such a film's offsets with <see cref="Ahead"/> and its bearings from true north (<c>Trailer.Shot.TrueNorth</c>).
    /// </summary>
    public static Spot Geo(double lat, double lon, float h = 0f, bool agl = true)
    {
        var (e, n, _) = Terrain.Format.SwissGeodesy.FromWgs84(new Terrain.Format.Geodetic(lat, lon, 0));
        return new Spot(e, n, h, agl);
    }

    /// <summary>Its latitude and longitude, WGS84 degrees (the inverse of <see cref="Geo"/>).</summary>
    public (double Lat, double Lon) LatLon
    {
        get
        {
            var g = Terrain.Format.SwissGeodesy.ToWgs84(E, N, 0);
            return (g.LatDeg, g.LonDeg);
        }
    }

    /// <summary>
    /// <paramref name="metres"/> on the ground along a bearing from true north (0 north, 90 east), same height:
    /// <see cref="Toward"/> for a film written in latitudes and longitudes, true anywhere on the Earth (to ~0.3 %).
    /// </summary>
    public Spot Ahead(float trueBearing, float metres)
    {
        const double R = 6_371_000;
        var g = Terrain.Format.SwissGeodesy.ToWgs84(E, N, 0);
        double b = Mathf.DegToRad(trueBearing), lat = g.LatDeg * Math.PI / 180;
        double dLat = metres * Math.Cos(b) / R, dLon = metres * Math.Sin(b) / (R * Math.Cos(lat));
        var (e, n, _) = Terrain.Format.SwissGeodesy.FromWgs84(
            new Terrain.Format.Geodetic(g.LatDeg + dLat * 180 / Math.PI, g.LonDeg + dLon * 180 / Math.PI, g.H));
        return this with { E = e, N = n };
    }
}

/// <summary>
/// A point a camera key stands at or looks at: a world <see cref="Spot"/>, a point in an actor's
/// travel frame (right, up, back: metres, back = behind it), or for a look only, a compass
/// direction from the eye.
/// </summary>
public sealed record Pt
{
    public Spot? World { get; private init; }
    public int Actor { get; private init; } = -1;
    public Vector3 Offset { get; private init; }
    public float Bearing { get; private init; } = float.NaN;
    public float Pitch { get; private init; }

    public static implicit operator Pt(Spot s) => new() { World = s };
    public static Pt At(double e, double n, float agl) => new() { World = new Spot(e, n, agl) };
    public static Pt Alt(double e, double n, float alt) => new() { World = Spot.Alt(e, n, alt) };
    /// <summary>A place by latitude and longitude, <paramref name="agl"/> m above the ground (<see cref="Spot.Geo"/>, #2294).</summary>
    public static Pt Geo(double lat, double lon, float agl) => new() { World = Spot.Geo(lat, lon, agl) };

    /// <summary>In actor <paramref name="actor"/>'s frame: metres to its right, above its feet, behind it.</summary>
    public static Pt On(int actor, float right = 0f, float up = 1f, float back = 0f) =>
        new() { Actor = actor, Offset = new Vector3(right, up, back) };

    /// <summary>In the frame of someone known by name (a story cutscene's cast: <c>edith</c>, <c>you</c>): metres to their right, above their feet, behind them.</summary>
    public static Pt On(string who, float right = 0f, float up = 1f, float back = 0f) =>
        new() { Who = who, Offset = new Vector3(right, up, back) };

    public string? Who { get; private init; }

    /// <summary>
    /// On the shot's road <paramref name="route"/>, <paramref name="arc"/> m along it (counted like
    /// <c>Trailer.Cast.Arc</c>), <paramref name="right"/> m to the right of its way, <paramref name="up"/> m
    /// over the ground: a camera at a bend the cars will reach.
    /// </summary>
    public static Pt Road(string route, float arc, float right = 0f, float up = 1.5f) =>
        new() { Route = route, Offset = new Vector3(right, up, arc) };

    public string? Route { get; private init; }

    /// <summary>
    /// From actor <paramref name="actor"/>'s own seat: its ride's first-person eye
    /// (<c>Rideable.FirstPersonEye</c>), or <paramref name="ahead"/> m ahead of it along the way
    /// its body faces: the driver's view through the windscreen.
    /// </summary>
    public static Pt Cockpit(int actor, float ahead = 0f, float up = 0f) => new() { Actor = actor, Seat = true, Offset = new Vector3(0f, up, ahead) };

    public bool Seat { get; private init; }

    /// <summary>A look along a compass bearing (0 north, 90 east), pitched up (+) or down (−), degrees.</summary>
    public static Pt Dir(float bearing, float pitch = 0f) => new() { Bearing = bearing, Pitch = pitch };

    public bool IsDirection => !float.IsNaN(Bearing);

    /// <summary>A direction's bearing less <paramref name="degrees"/> (a script's grid bearing turned to true north, #1504); others as they are.</summary>
    public Pt TurnedBy(float degrees) => IsDirection ? this with { Bearing = Bearing - degrees } : this;

    /// <summary>A point of the shot's set (<c>Trailer.Shot.Set</c>), in its own metres (the dormitory's: see <c>DormSet</c>); of a story cutscene's stage: metres right, up, back.</summary>
    public static Pt Set(float x, float y, float z) => new() { InSet = new Vector3(x, y, z) };

    public Vector3? InSet { get; private init; }
}

/// <summary>
/// A camera key: where the eye is and what it looks at, <paramref name="T"/> seconds into the shot
/// (or into its <see cref="ICameraMove.KeysFrom"/> path), through a lens of <paramref name="Lens"/> mm
/// (full frame), rolled <paramref name="Roll"/> degrees.
/// </summary>
public sealed record Key(double T, Pt Eye, Pt Look, float Lens = 35f, float Roll = 0f);
