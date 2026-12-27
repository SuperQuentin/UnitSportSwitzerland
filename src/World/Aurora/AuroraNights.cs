using UnitSport.Core;

namespace UnitSport.World.Aurora;

/// <summary>Which storm stands over a place tonight (#2945): the night's own (<see cref="AuroraRules"/>) or the admin's, on the server as on every screen.</summary>
public static class AuroraNights
{
    /// <summary>The same for every peer, as the snow's weather seed.</summary>
    public const int Seed = 2945;

    private static long _day = Calendar.Today.DayNumber;
    private static double _lastHour = double.NaN;

    /// <summary>Seconds of the world's own calendar, days counted: online the server's clock, offline this game's hours as they come round.</summary>
    private static double Env()
    {
        if (WorldClock.Active) return WorldClock.EnvNow + WorldClock.HourShift;
        double hour = WorldClock.CurrentHour;
        if (hour < _lastHour - 12) _day++;
        _lastHour = hour;
        return (_day * 24.0 + hour) * 3600.0;
    }

    /// <summary>The admin's strength for today (<c>/weather aurora</c>), or null: the night's own storm.</summary>
    public static float? Asked() =>
        Snow.SnowService.Instance is { Override: { Aurora: { } a } ov } snow && (ov.Sticky || ov.Day == snow.Day) ? a : null;

    /// <summary>The number of the night at a longitude (<see cref="AuroraRules.NightOf"/>).</summary>
    public static long Night(double lonDeg) => AuroraRules.NightOf(Env(), lonDeg);

    public static AuroraRules.Storm Tonight(long night) => Asked() is { } a ? AuroraRules.Asked(a) : AuroraRules.Of(night, Seed);

    /// <summary>Whether somebody standing at a place on the Earth sees them now: dark, no closed cloud, and a storm that reaches far enough.</summary>
    public static bool SeenAt(GlobalPos at)
    {
        if (at.Body != BodyId.Earth || WorldChoice.FunActive || SunPath.Model != SunModel.Real && Asked() == null) return false;
        if (AuroraRules.Through(Snow.SnowService.Instance?.Today.Cloud ?? 0f) < 0.3f) return false;
        SunPath.Toward(SkyBody.Sun, SunPath.Today(), WorldClock.CurrentHour, at, out float sun, out _);
        if (sun > -4f) return false;
        var place = at.Geodetic;
        return AuroraRules.Seen(Tonight(Night(place.LonDeg)), AuroraRules.MagneticLatitude(place.LatDeg, place.LonDeg));
    }
}
