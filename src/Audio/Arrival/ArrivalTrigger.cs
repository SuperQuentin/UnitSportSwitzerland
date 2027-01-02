using System;
using System.Collections.Generic;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Audio.Arrival;

// Plain C#, no Godot: linked into the unit tests (ArrivalTests; docs/notes/audio/arrival-music.md).

/// <summary>Where the local body is, sampled about once a second.</summary>
/// <param name="Time">Seconds, any clock that only goes forward.</param>
/// <param name="Counts">On its own legs, skis or bicycle, outdoors. False in any vehicle, lift or seat.</param>
public readonly record struct ArrivalSample(double Time, GlobalPos At, bool Counts);

/// <summary>
/// When an arrival may be looked for (#3295): a real effort since the last one, at most once per
/// cooldown, nothing across a teleport, nothing earned while carried. Fed with samples; no Godot.
/// </summary>
public sealed class ArrivalTrigger
{
    public const double ClimbM = 150, DistanceM = 1500, CooldownS = 12 * 60;
    /// <summary>Carried this far (a car, a lift, a train), the effort before it no longer counts.</summary>
    public const double CarriedResetM = 500;
    /// <summary>Faster than this between two samples is a teleport, m/s (the places rules' jump on foot).</summary>
    private const double JumpSpeed = 40, JumpSlackM = 25, JumpHeightM = 120;
    /// <summary>Height noise under this is not a climb.</summary>
    private const double ClimbStepM = 2;

    public double Climbed { get; private set; }
    public double Covered { get; private set; }
    /// <summary>The way the body last went, a unit vector (east, north); north until it has moved.</summary>
    public (double East, double North) Heading { get; private set; } = (0, 1);

    private bool _has;
    private GlobalPos _at;
    private double _time, _low, _carried, _lastPlayed = double.NegativeInfinity;

    public bool Effort => Climbed >= ClimbM || Covered >= DistanceM;

    /// <summary>Takes a sample; true when the body counts now, has made its effort and the cooldown is over.</summary>
    public bool Step(in ArrivalSample s)
    {
        if (_has)
        {
            double dt = Math.Max(0.05, s.Time - _time);
            double d = _at.HorizontalDistanceTo(s.At);
            if (d > JumpSpeed * dt + JumpSlackM || (dt < 3 && Math.Abs(s.At.Alt - _at.Alt) > JumpHeightM)) Reset();
            else if (!s.Counts)
            {
                _carried += d;
                if (_carried > CarriedResetM) (Climbed, Covered) = (0, 0);
                _low = s.At.Alt;
            }
            else
            {
                if (d >= 0.5)
                {
                    Covered += d;
                    _carried = 0;
                }
                if (d >= 2)
                {
                    var (east, north, _) = _at.OffsetTo(s.At);
                    Heading = (east / d, north / d);
                }
                if (s.At.Alt - _low >= ClimbStepM) { Climbed += s.At.Alt - _low; _low = s.At.Alt; }
                else if (s.At.Alt < _low) _low = s.At.Alt;
            }
        }
        if (!_has) _low = s.At.Alt;
        (_has, _time, _at) = (true, s.Time, s.At);
        return s.Counts && Effort && s.Time - _lastPlayed >= CooldownS;
    }

    /// <summary>A teleport: the effort starts again from the next sample. The cooldown stays.</summary>
    public void Reset()
    {
        (Climbed, Covered, _carried) = (0, 0, 0);
        _has = false;
    }

    /// <summary>A piece started: the cooldown runs and the next one needs its own effort.</summary>
    public void Played(double time)
    {
        _lastPlayed = time;
        (Climbed, Covered) = (0, 0);
    }

    /// <summary>The checks' only: as if the last piece were long ago.</summary>
    public void ForgetCooldown() => _lastPlayed = double.NegativeInfinity;
}

/// <summary>Whether the view opens here, from a few heights of the loaded ground (#3295).</summary>
public static class ArrivalView
{
    private const double EyeM = 1.6;
    /// <summary>The fan ahead: seven directions over 100 degrees; five of them must be open.</summary>
    private static readonly double[] Fan = { -50, -33, -17, 0, 17, 33, 50 };
    public const int Needed = 5;
    private const double NearM = 150, MidM = 400, FarM = 800, NearDropM = 8, MidDropM = 25, BehindRiseM = 10;

    /// <param name="ground">The ground's height relative to the feet at (east, north) metres from them; null: not loaded.</param>
    /// <param name="heading">The way the body goes, a unit vector (east, north).</param>
    /// <param name="blocked">Whether a trunk or a wall stands close before the eyes in a direction (east, north).</param>
    public static bool Opens(Func<double, double, double?> ground, (double East, double North) heading,
        Func<double, double, bool>? blocked = null)
    {
        // a crest, not the middle of a slope: what lies behind is not clearly above the eyes
        if (ground(-heading.East * NearM, -heading.North * NearM) is not { } behind || behind > EyeM + BehindRiseM) return false;
        double bearing = Math.Atan2(heading.East, heading.North);
        int open = 0;
        foreach (double turn in Fan)
        {
            double a = bearing + turn * Math.PI / 180, e = Math.Sin(a), n = Math.Cos(a);
            if (ground(e * NearM, n * NearM) is { } near && near <= EyeM - NearDropM
                && ground(e * MidM, n * MidM) is { } mid && mid <= EyeM - MidDropM
                && (ground(e * FarM, n * FarM) ?? 0) <= EyeM
                && blocked?.Invoke(e, n) != true)
                open++;
        }
        return open >= Needed;
    }
}

/// <summary>The catalogue's part: which place is here, and what the title says.</summary>
public static class ArrivalPlaces
{
    public const float SearchM = 150;
    /// <summary>A pass or summit this near, this much higher and within 60 degrees ahead: the walk is not there yet.</summary>
    public const float ApproachM = 1500;
    private const double HigherM = 20, AheadCos = 0.5;

    /// <summary>Still on the way up to a pass or a summit: an open view below it is not the arrival.</summary>
    public static bool StillBelow(IReadOnlyList<Poi> near, GlobalPos at, (double East, double North) heading)
    {
        foreach (var p in near)
        {
            if (p.Kind is not (PoiKind.Pass or PoiKind.Peak or PoiKind.SummitCross) || p.Elevation - at.Alt <= HigherM) continue;
            var (east, north, _) = at.OffsetTo(p.Pos);
            double d = Math.Sqrt(east * east + north * north);
            if (d <= ApproachM && east * heading.East + north * heading.North >= AheadCos * d) return true;
        }
        return false;
    }

    /// <summary>A place that is an arrival by itself, whatever the ground around: a pass, a viewpoint, a summit, a lookout tower.</summary>
    public static bool IsArrival(Poi p, GlobalPos at)
    {
        double d = at.HorizontalDistanceTo(p.Pos), dz = Math.Abs(at.Alt - p.Elevation);
        return p.Kind switch
        {
            PoiKind.Pass => d <= 80 && dz <= 30,
            PoiKind.Peak or PoiKind.SummitCross or PoiKind.LookoutTower => d <= 40 && dz <= 25,
            _ => p.Is(PoiFlags.Viewpoint) && d <= 60 && dz <= 30,
        };
    }

    /// <summary>
    /// The named place the title speaks of, within 150 m and 40 m of height: the nearest pass, summit or lookout
    /// tower, else the nearest viewpoint (a summit's name over that of the cable car station beside it).
    /// </summary>
    public static Poi? Nearest(IReadOnlyList<Poi> near, GlobalPos at)
    {
        Poi? best = null;
        double bestD = SearchM * SearchM;
        bool bestPlace = false;
        foreach (var p in near)
        {
            if (p.Name.Length == 0 || Math.Abs(at.Alt - p.Elevation) > 40) continue;
            bool place = p.Kind is PoiKind.Pass or PoiKind.Peak or PoiKind.SummitCross or PoiKind.LookoutTower;
            if (!place && !p.Is(PoiFlags.Viewpoint)) continue;
            double d = at.HorizontalDistanceSquaredTo(p.Pos);
            if (d > SearchM * SearchM || bestPlace && !place) continue;
            if (place && !bestPlace || d <= bestD) (best, bestD, bestPlace) = (p, d, place);
        }
        return best;
    }

    /// <summary>The title's two lines: the place's name (or nothing) and the height.</summary>
    public static (string Name, string Height) Title(Poi? place, double alt)
    {
        double height = place is { Elevation: > 0 } ? place.Elevation : alt;
        return (place?.Name ?? "", AtlasFacts.Num((int)Math.Round(height)) + " m");
    }
}
