namespace UnitSport.World.Aurora;

/// <summary>
/// When and where the northern lights stand (#2945), pure and the same on every peer: a night's storm is a hash of the
/// night's number, as the ski weather is of its day. A storm is told by one number, the magnetic latitude its oval
/// reaches down to (<see cref="Storm.Edge"/>): the lights fill the sky under it, stand low toward the pole up to
/// <see cref="Reach"/> degrees outside it (there only their red tops clear the horizon), and are not seen beyond. So the
/// further north the more nights, and the weak nights of Switzerland are red and low by geometry alone. On purpose more
/// often than in reality (the owner: "one in 3 nights or so in Switzerland latitudes"). docs/notes/world/northern-lights.md.
/// </summary>
public static class AuroraRules
{
    /// <summary>The north geomagnetic pole of the dipole field (IGRF, 2025), degrees.</summary>
    public const double PoleLat = 80.8, PoleLon = -72.8;

    /// <summary>How far outside the oval its tops still clear the horizon enough to be noticed, degrees of magnetic latitude.</summary>
    public const float Reach = 9.5f;

    /// <summary>The oval's edge by how strong the night is: the share of nights at least this strong, and how far down it comes.</summary>
    private static readonly (float Share, float Edge)[] Nights =
    [
        (0f, 40f), (0.05f, 46f), (0.13f, 50f), (0.22f, 53.5f), (0.36f, 57.2f), (0.55f, 61.6f), (0.85f, 68f), (1f, 71f),
    ];

    /// <summary>A night's storm: the oval's edge (degrees of magnetic latitude, either pole) and its light, 0 (none) to 1.</summary>
    public readonly record struct Storm(float Edge, float Power)
    {
        public static readonly Storm None = new(90f, 0f);
    }

    /// <summary>Degrees from the magnetic equator, positive north.</summary>
    public static double MagneticLatitude(double latDeg, double lonDeg)
    {
        double lat = double.DegreesToRadians(latDeg), pole = double.DegreesToRadians(PoleLat);
        double s = Math.Sin(lat) * Math.Sin(pole) + Math.Cos(lat) * Math.Cos(pole) * Math.Cos(double.DegreesToRadians(lonDeg - PoleLon));
        return double.RadiansToDegrees(Math.Asin(Math.Clamp(s, -1, 1)));
    }

    /// <summary>
    /// The number of the night at a longitude: it changes at the place's own noon, when nobody there can see the lights go
    /// over from one storm to the next. <paramref name="envSeconds"/> is the world clock's (Swiss time, counting days).
    /// </summary>
    public static long NightOf(double envSeconds, double lonDeg) =>
        (long)Math.Floor(envSeconds / 86400.0 + (lonDeg - 15.0) / 360.0 - 0.5);

    /// <summary>The storm of a night.</summary>
    public static Storm Of(long night, int seed)
    {
        float share = Hash(night, seed);
        return new Storm(EdgeAt(share), 1f);
    }

    /// <summary>The admin's storm (<c>/weather aurora</c>): 0 none, a little (red and low over Switzerland) to 1 (overhead there).</summary>
    public static Storm Asked(float strength) =>
        strength <= 0f ? Storm.None : new Storm(57f - 13f * Math.Clamp(strength, 0f, 1f), 1f);

    internal static float EdgeAt(float share)
    {
        for (int i = 1; i < Nights.Length; i++)
        {
            if (share > Nights[i].Share) continue;
            var (a, b) = (Nights[i - 1], Nights[i]);
            return a.Edge + (b.Edge - a.Edge) * (share - a.Share) / (b.Share - a.Share);
        }
        return Nights[^1].Edge;
    }

    /// <summary>Whether a storm can be seen from a magnetic latitude at all, on a clear dark night.</summary>
    public static bool Seen(in Storm storm, double magneticLat) => storm.Power > 0f && Math.Abs(magneticLat) > storm.Edge - Reach;

    /// <summary>0 with the lights low on the horizon or none, 1 under them: how much they light the land.</summary>
    public static float Overhead(in Storm storm, double magneticLat)
    {
        float t = Math.Clamp(((float)Math.Abs(magneticLat) - storm.Edge + 5f) / 6f, 0f, 1f);
        return storm.Power * t * t * (3f - 2f * t);
    }

    /// <summary>
    /// The lights' breathing through a night, 0.55 to 1: quiet spells and outbursts some ten minutes long. Never less, so a
    /// night that has them always shows them. <paramref name="seconds"/> is the shared clock's, played time.
    /// </summary>
    public static float Breath(double seconds, long night)
    {
        double x = seconds / 70.0;
        long i = (long)Math.Floor(x);
        float t = (float)(x - i);
        t = t * t * (3f - 2f * t);
        float a = Hash(i, (int)night ^ 0x5bd1), b = Hash(i + 1, (int)night ^ 0x5bd1);
        return 0.55f + 0.45f * (a + (b - a) * t);
    }

    /// <summary>What the day's cloud leaves of them: nothing under a closed deck.</summary>
    public static float Through(float cloud)
    {
        float t = Math.Clamp((cloud - 0.5f) / 0.35f, 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    /// <summary>SplitMix64 of a number and a seed, 0 to 1 (as <c>SnowWeather</c>: stable across .NET versions).</summary>
    private static float Hash(long n, int seed)
    {
        ulong z = (ulong)n * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)seed * 0xD1B54A32D192ED03UL;
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 40) / (float)(1 << 24);
    }
}
