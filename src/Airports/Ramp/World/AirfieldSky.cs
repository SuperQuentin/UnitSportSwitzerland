using System;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Occasions;
using UnitSport.World;
using UnitSport.World.Snow;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The world's weather and sun at an airport (#3006), as every peer and the server have them: <see cref="SnowService"/>'s day, an admin's <c>/weather</c>,
/// an occasion's snow. The world's clock may run at another pace than the flights': a moment of theirs is turned into an hour of its.
/// </summary>
public static class AirfieldSky
{
    /// <summary>The flights' moments are looked at in steps of so much of the world's time, s: two peers' clocks are never quite the same.</summary>
    private const double Step = 600;

    /// <summary>For the checks: <c>--airfieldoften</c>, every few aircraft are saluted or come in with something wrong, and the birds are looked for all the time.</summary>
    public static readonly bool Often = CmdArgs.Has("--airfieldoften");

    /// <param name="t">Seconds on the flights' clock, not far from now.</param>
    public static AirfieldWinter At(AirTraffic.Field f, double t)
    {
        if (SnowService.Instance is not { } snow) return default;
        double at = (snow.Day * 24 + snow.Hour) * 3600 + (t - AirTraffic.Clock) * WorldClock.DayFactor;
        var (day, hour) = SnowClock.Split(Math.Floor(at / Step + 0.5) * Step);
        var weather = day == snow.Day ? snow.Today : SnowWeather.ForDay(day, SnowService.Seed, snow.Override);
        var occasion = OccasionManager.Instance?.Atmosphere?.Atmosphere;
        return new(AirfieldWinter.Cold(weather, snow.Override, (float)f.Wire.H), hour, Season(f.Wire.Lat) || AirfieldWinter.Said(snow.Override, day), occasion?.Snow ?? 0, occasion?.Snowfall ?? 0, (float)f.Wire.H);
    }

    /// <summary>Whether it is the colder half of the year there, by the server's date.</summary>
    public static bool Season(double lat) => AirfieldWinter.Season(AirportFlights.Day.Month, lat);

    /// <summary>Whether the sun is up there.</summary>
    public static bool Daylight(AirTraffic.Field f)
    {
        double hour = WorldClock.CurrentHour;
        return DayNight.RealSun ? SunPath.ElevationAt(AirportFlights.Day, hour, f.At) > 0 : hour is > SunPath.Sunrise and < SunPath.Sunset;
    }
}
