using System;
using System.Linq;
using UnitSport.World.Snow;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// Whether it is winter at an airport (#3006): the game's weather decides, never the date alone. The snow days of <see cref="SnowWeather"/> are the ski
/// slopes', cold all year round, so they count only in the winter half of the year where the airport lies. An admin's weather counts at any time, and so
/// does the snow an occasion lays over the world.
/// </summary>
/// <param name="Day">The day's weather, and the hour of its day (<see cref="SnowClock"/>).</param>
/// <param name="Counts">Whether that weather is this airport's.</param>
/// <param name="Lies">Snow on the ground from an occasion, 0 to 1; and falling.</param>
/// <param name="Altitude">Of the airport, m above the sea.</param>
public readonly record struct AirfieldWinter(DayWeather Day, double Hour, bool Counts, float Lies, float Falls, float Altitude)
{
    /// <summary>The colder months, where there are any: November to March in the north, May to September in the south.</summary>
    public static bool Season(int month, double lat) => lat > 25 ? month is >= 11 or <= 3 : lat < -25 && month is >= 5 and <= 9;

    /// <summary>Whether an admin has said anything of snow or cold.</summary>
    public static bool Said(WeatherOverride? o, long day) => o != null && (o.Sticky || o.Day == day) && (o.NewSnowCm != null || o.DaySnowCm != null || o.TMax2000 != null);

    /// <summary>Snow that an admin asks for falls as snow at every airport, whatever the slopes' day has for a temperature; one that is asked for with it counts.</summary>
    public static DayWeather Cold(in DayWeather d, WeatherOverride? o, float altitude)
    {
        if (!Said(o, d.Day) || o!.TMax2000 != null || !(o.NewSnowCm > 0 || o.DaySnowCm > 0)) return d;
        float over = Math.Max(0, d.TMax2000 - DayWeather.Lapse * (altitude - 2000) + 1);
        return d with { TMax2000 = d.TMax2000 - over, TMin2000 = d.TMin2000 - over };
    }

    /// <summary>How long an aircraft is sprayed that leaves now, s; 0: not at all.</summary>
    public double Deicing(bool wide)
    {
        double s = Counts ? WinterNeeds.Deicing(Day, Hour, Altitude, wide) : 0;
        // under an occasion's snow it freezes, whatever the slopes' weather says
        if (Falls > 0.05f) return wide ? 660 : 420;
        return Lies > 0.3f && Hour is < 11 or > 23 ? Math.Max(s, wide ? 420 : 270) : s;
    }

    /// <summary>So long after the snow asked for them the ploughs still go, hours.</summary>
    private const double Fresh = 1;

    /// <summary>The snow the runways are to be cleared of now, another number for each time; 0: none.</summary>
    public long Snow()
    {
        double hour = Hour;
        if (Falls > 0.05f) return Day.Day * 100 + 50 + (long)(hour / 1.5);
        if (!Counts) return 0;
        var all = WinterNeeds.Ploughings(Day, Altitude);
        int i = all.FindLastIndex(h => h <= hour);
        return i < 0 || hour - all[i] > Fresh ? 0 : Day.Day * 100 + 1 + i;
    }

    /// <summary>De-icing takes at most so much of the time on the stand, so that it leaves when it would have; less than <see cref="Least"/> is none.</summary>
    private const double Share = 0.35, Least = 240;

    /// <summary>A stay with its de-icing.</summary>
    public RampStay On(RampStay s)
    {
        if (s.Off is not { } off) return s;
        double ice = Deicing(s.Wide);
        if (s.In) ice = Math.Min(ice, Math.Floor(off * Share / 30) * 30);
        return s with { Ice = ice < Least ? 0 : ice };
    }
}
