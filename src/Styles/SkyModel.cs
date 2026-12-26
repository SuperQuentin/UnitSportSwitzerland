using Godot;

namespace UnitSport.Styles;

/// <summary>
/// The realistic styles' air on the CPU (#2731): the same sums as <c>shaders/real_sky.gdshaderinc</c> (keep them alike), for
/// what is not a pixel of the sky: the sun's colour through the air, the sky's mean light, the haze's colour, and the eye's
/// exposure. Kilometres; colours linear, per unit of sunlight above the air.
/// </summary>
public static class SkyModel
{
    private const float Rg = 6371f, AirTop = 70f, HeightR = 8f, HeightM = 1.2f, BetaM = 0.003996f;
    private static readonly Vector3 BetaR = new(0.005802f, 0.013558f, 0.0331f);
    private static readonly Vector3 BetaO = new(0.000650f, 0.001881f, 0.000085f);

    private const float AirGain = 1.5f;
    private static readonly Vector3 Afterglow = new(0.0008f, 0.0018f, 0.0045f);

    /// <summary>The sunlight's balance above the air: a camera set for daylight sees a sunlit white wall as white.</summary>
    public static readonly Vector3 White = new(1.0f, 1.02f, 1.08f);

    /// <summary>The air along a ray to space, in vertical columns (Chapman's function, Schüler's fit).</summary>
    private static float Chapman(float x, float mu)
    {
        float c = Mathf.Sqrt(1.5707963f * x);
        if (mu >= 0f) return c / ((c - 1f) * mu + 1f);
        float x0 = Mathf.Sqrt(Mathf.Max(1f - mu * mu, 0f)) * x;
        return 2f * Mathf.Sqrt(1.5707963f * x0) * Mathf.Exp(Mathf.Min(x - x0, 60f)) - c / ((c - 1f) * -mu + 1f);
    }

    private static Vector3 Exp(Vector3 v) => new(Mathf.Exp(v.X), Mathf.Exp(v.Y), Mathf.Exp(v.Z));

    /// <summary>What is left of sunlight at <paramref name="h"/> km with the sun at <paramref name="mu"/> (its cosine from the zenith).</summary>
    public static Vector3 Through(float h, float mu, float haze)
    {
        h = Mathf.Max(h, 0f);
        float r = HeightR * Mathf.Exp(-h / HeightR) * Chapman((Rg + h) / HeightR, mu);
        float m = HeightM * Mathf.Exp(-h / HeightM) * Chapman((Rg + h) / HeightM, mu);
        const float q = Rg / (Rg + 25f);
        float o = 15f / Mathf.Sqrt(Mathf.Max(1f - q * q * (1f - mu * mu), 0.01f));
        var d = BetaR * r + Vector3.One * (BetaM / 0.9f * haze * m) + BetaO * o;
        return Exp(-d.Min(Vector3.One * 80f));
    }

    private static float Phase(float c, float g) =>
        (1f - g * g) / (12.566371f * Mathf.Pow(Mathf.Max(1f + g * g - 2f * g * c, 1e-4f), 1.5f));

    /// <summary>The clear sky's light in a direction above the horizon.</summary>
    public static Vector3 Air(Vector3 dir, Vector3 sun, float altitudeKm, float haze, int steps = 10) =>
        Air(dir, sun, altitudeKm, haze, steps, float.MaxValue, out _);

    /// <summary>The light the first <paramref name="reach"/> km of air add along a direction, and what they let <paramref name="through"/>.</summary>
    public static Vector3 Air(Vector3 dir, Vector3 sun, float altitudeKm, float haze, int steps, float reach, out Vector3 through)
    {
        float r0 = Rg + Mathf.Max(altitudeKm, 0.02f);
        float b = r0 * dir.Y;
        float len = -b + Mathf.Sqrt(Mathf.Max(b * b + (Rg + AirTop - r0) * (Rg + AirTop + r0), 0f));
        len = Mathf.Min(len, reach);
        float c = dir.Dot(sun);
        float pr = 0.0596831f * (1f + c * c);
        float pm = Mathf.Lerp(Phase(c, 0.76f), Phase(c, 0.2f), 0.35f);
        Vector3 depth = Vector3.Zero, sum = Vector3.Zero;
        float before = 0f;
        for (int i = 0; i < steps; i++)
        {
            float f = (i + 1f) / steps, to = len * f * f, dt = to - before, t = before + dt * 0.5f;
            before = to;
            float r = Mathf.Sqrt(r0 * r0 + 2f * r0 * dir.Y * t + t * t), h = Mathf.Max(r - Rg, 0f);
            float mu = (r0 * sun.Y + t * c) / r;
            var sr = BetaR * Mathf.Exp(-h / HeightR);
            float sm = BetaM * Mathf.Exp(-h / HeightM) * haze;
            var ext = sr + Vector3.One * (sm / 0.9f) + BetaO * Mathf.Max(0f, 1f - Mathf.Abs(h - 25f) / 15f);
            var lit = Through(h, mu, haze);
            var again = 0.159f * (0.55f * lit
                + 0.25f * Mathf.SmoothStep(-0.12f, 0.12f, mu) * Through(h + 6f, Mathf.Max(mu, -0.05f) * 0.8f + 0.12f, haze)
                + Afterglow * Mathf.SmoothStep(-0.21f, -0.02f, mu));
            var s = lit * (sr * pr + Vector3.One * (sm * pm)) + again * (sr + Vector3.One * sm);
            sum += Exp(-depth) * s * (Vector3.One - Exp(-ext * dt)) / ext.Max(Vector3.One * 1e-7f);
            depth += ext * dt;
        }
        through = Exp(-depth);
        return sum * Mathf.Pi * AirGain * White;
    }

    /// <summary>The clear sky's mean light on level ground (what an ambient of one colour would be).</summary>
    public static Vector3 Ambient(Vector3 sun, float altitudeKm, float haze)
    {
        var sum = Vector3.Zero;
        for (int ring = 0; ring < 3; ring++)
        {
            float s = Mathf.Sqrt((ring + 0.5f) / 3f), up = Mathf.Sqrt(1f - s * s);
            for (int k = 0; k < 6; k++)
            {
                float a = Mathf.Tau * (k + 0.5f * (ring % 2)) / 6f;
                sum += Air(new Vector3(s * Mathf.Cos(a), up, s * Mathf.Sin(a)), sun, altitudeKm, haze, 8);
            }
        }
        return sum / 18f;
    }

    public static float Luminance(Vector3 v) => v.Dot(new Vector3(0.2126f, 0.7152f, 0.0722f));

    // real_sky.gdshaderinc's uniforms: the sky as it is drawn, and as it lights the scene
    private const float Vivid = 1.35f;
    private static readonly Vector3 Deep = new(0.53f, 1.15f, 0.50f), DeepTone = new(1.0f, 1.14f, 1.62f),
        DeepLow = new(0.78f, 1.03f, 1.20f), MilkLight = new(0.62f, 0.76f, 0.95f);
    private static readonly Vector2 DeepHigh = new(0.52f, 0.25f), Milk = new(0.06f, 0.2f), Lights = new(0.25f, 1.85f), LightsDeck = new(0.6f, 1.1f);

    /// <summary>
    /// The clear sky in a direction as the eye sees it and as the engine's light map holds it (real_sky's <c>real_sky()</c> with and
    /// without the disc, clouds and glare left out), for sunlight of <paramref name="power"/> and an eye's <paramref name="exposure"/>.
    /// </summary>
    public static (Vector3 Seen, Vector3 Map) Sky(Vector3 dir, Vector3 sun, float altitudeKm, float haze, float cover, float power, float exposure, Vector3 night)
    {
        var c = Air(dir, sun, altitudeKm, haze, 10) * power + night / Mathf.Max(exposure, 1e-3f);
        float l = Mathf.Max(Luminance(c), 1e-5f), deck = Mathf.SmoothStep(0.55f, 0.95f, cover);
        var grey = Vector3.One * l;
        var li = Lights.Lerp(LightsDeck, deck);
        var map = grey.Lerp(c, li.X) * li.Y;
        var plain = grey.Lerp(c, Vivid).Max(Vector3.Zero);
        // its deepen()
        float by = Mathf.SmoothStep(0.08f, 0.45f, sun.Y) * (1f - deck) * Low(altitudeKm);
        float blue = Mathf.SmoothStep(0.9f, 2.6f, c.Z / Mathf.Max(c.X, 1e-5f)), up = Mathf.SmoothStep(1f, 2f, altitudeKm);
        var hue = DeepLow.Lerp(c.Max(Vector3.Zero) / l, blue);
        float much = Deep.X * (1f - DeepHigh.X * blue * up) * Mathf.Pow(l * exposure / 0.4f, Deep.Z + DeepHigh.Y * blue * up) * 0.4f / Mathf.Max(exposure, 1e-3f);
        float veil = Milk.X * (1f - 0.75f * up) + Milk.Y * Mathf.SmoothStep(0.05f, 0.5f, cover);
        var clear = DeepTone * new Vector3(Mathf.Pow(hue.X, Deep.Y), Mathf.Pow(hue.Y, Deep.Y), Mathf.Pow(hue.Z, Deep.Y)) * much;
        var seen = plain.Lerp(clear * (1f - 0.3f * veil) + MilkLight * (veil / Mathf.Max(exposure, 1e-3f)), by);
        return (seen * exposure, map * exposure);
    }

    /// <summary>1 down in the air, 0 from where the sky is seen as from space.</summary>
    public static float Low(float altitudeKm) => 1f - Mathf.SmoothStep(8f, 20f, altitudeKm);

    /// <summary>
    /// What water puts in place of the engine's reflection, in a direction: a colour and its share. The light map is whiter and stronger
    /// than the sky one sees; what is kept of it carries its clouds and the glow round a low sun.
    /// </summary>
    public static (Vector3 Colour, float Share) WaterSky(Vector3 seen, Vector3 map)
    {
        float keep = Mathf.Clamp(0.9f * Mathf.Min(seen.X / Mathf.Max(map.X, 1e-5f), Mathf.Min(seen.Y / Mathf.Max(map.Y, 1e-5f), seen.Z / Mathf.Max(map.Z, 1e-5f))), 0f, 0.95f);
        return ((seen - map * keep) / (1f - keep), 1f - keep);
    }

    /// <summary>The light on the scene at which the exposure is 1: a clear day with the sun high.</summary>
    public const float FullLight = 2.1f;

    /// <summary>
    /// The light a camera meters: the sky's, and the sun's on the ground and on what stands on it (a low sun still lights walls in full).
    /// </summary>
    public static float Metered(Vector3 sunlight, float sunUp, Vector3 ambient) =>
        Luminance(sunlight) * (0.35f * Mathf.SmoothStep(-0.014f, 0.005f, sunUp) + 0.65f * Mathf.Max(sunUp, 0f)) + Luminance(ambient);

    /// <summary>
    /// The eye's and the camera's exposure for a metered light: most of the fall is made up for, so a grey day
    /// is darker than a clear one and dusk darker still, but both can be seen.
    /// </summary>
    public static float Adapt(float light) => Mathf.Clamp(Mathf.Pow(FullLight / Mathf.Max(light, 1e-5f), 0.56f), 0.6f, 32f);

    /// <summary>The light under a day's cloud: the clear sky's, turning to a deck's even grey.</summary>
    public static Vector3 Clouded(Vector3 ambient, Vector3 sunlight, float sunUp, float cover)
    {
        float deck = Mathf.SmoothStep(0.55f, 0.95f, cover);
        float grey = 0.15f * Luminance(sunlight) * Mathf.Max(sunUp, 0f) + 0.6f * Luminance(ambient);
        return ambient.Lerp(new Vector3(0.96f, 1.0f, 1.07f) * grey, deck);
    }

    /// <summary>The share of the direct sun a day's cloud lets through: all of it between fair-weather clouds, almost none under a full deck.</summary>
    public static float SunShare(float cover) => 1f - 0.97f * Mathf.SmoothStep(0.55f, 0.95f, cover);
}
