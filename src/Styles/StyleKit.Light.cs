using Godot;
using UnitSport.Core;

namespace UnitSport.Styles;

/// <summary>The styles' light: environment, sky, sun and shadows, through the day (docs/notes/styles/style-kit.md).</summary>
public static partial class StyleKit
{
    /// <summary>
    /// A new environment for the applied style; <see cref="DriveEnvironment"/> sets its colours
    /// every frame. PS1: a flat sky colour and no tonemapping, ambient light for the avatars and
    /// vehicles (the world shaders are unshaded). Cartoon: a gradient sky, a filmic tonemap and
    /// the aerial haze that is half the look, ridges going blue and then pale with distance.
    /// </summary>
    public static Godot.Environment NewEnvironment()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.72f, 0.78f, 0.86f),
        };
        if (StyleFinish == Finish.Realistic)
        {
            NewRealistic(env);
        }
        if (StyleFinish == Finish.Cartoon)
        {
            // "--nosky": the flat background colour, to measure what the sky costs a headset (#1112)
            if (!Core.CmdArgs.Has("--nosky")) env.BackgroundMode = Godot.Environment.BGMode.Sky;
            env.Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial { SunAngleMax = 20f, SkyCurve = 0.12f } };
            env.TonemapMode = Godot.Environment.ToneMapper.Filmic;
            env.TonemapExposure = 1.05f;
            env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
            env.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
            env.FogEnabled = true;
            env.FogMode = Godot.Environment.FogModeEnum.Exponential;
            env.FogDensity = 0.00011f;
            env.FogAerialPerspective = 0.35f;
            env.FogSkyAffect = 0f;
        }
        return env;
    }

    /// <summary>How bright the northern lights are drawn in the applied style (#2945): by its own night sky and tonemap.</summary>
    public static float AuroraGain => StyleFinish == Finish.Realistic ? 1.0f : 0.8f;

    /// <summary>Their light on the land (linear, <c>World/Aurora/AuroraSky</c>), in steps: written by <c>World/DayNight</c> before it drives an environment.</summary>
    public static Vector3 AuroraGlow { get; set; }

    /// <summary>
    /// Every frame, from <c>World/DayNight</c>: the sun (null when the style has none) for the
    /// hour, and the environment's colours when <paramref name="paletteMoved"/> (the palette,
    /// night or <see cref="Dusk"/> changed, or the environment is new: #221 writes nothing
    /// unchanged). <paramref name="shade"/> is the direction the shaders light from (the sun, or
    /// the moon at night), <paramref name="tint"/> and <paramref name="sky"/> the palette's light
    /// and sky colours as seen (sRGB).
    /// </summary>
    public static void DriveEnvironment(Godot.Environment env, DirectionalLight3D? sun, Vector3 shade,
        Color tint, Color sky, float night, float sunElevationDeg, bool paletteMoved)
    {
        if (StyleFinish == Finish.Realistic)
        {
            DriveRealistic(env, sun, shade, tint, sky, night, paletteMoved);
            return;
        }
        if (sun != null)
        {
            // it shines along -shade, as the shaders light; the light's own -Z is where it shines
            var down = -shade.Normalized();
            sun.Basis = Basis.LookingAt(down, Mathf.Abs(down.Y) > 0.999f ? Vector3.Forward : Vector3.Up);
            sun.LightColor = tint;
            sun.LightEnergy = Mathf.Lerp(1.0f, 0.3f, night);
        }
        if (!paletteMoved) return;
        if (StyleFinish == Finish.Cartoon && env.Sky?.SkyMaterial is ProceduralSkyMaterial gradient)
        {
            // a clear day sky, sliding into the palette's own at dusk and night
            float dusk = Dusk(sunElevationDeg);
            gradient.SkyTopColor = new Color(0.24f, 0.47f, 0.85f).Lerp(sky.Darkened(0.2f), dusk);
            gradient.SkyHorizonColor = new Color(0.72f, 0.84f, 0.95f).Lerp(sky.Lightened(0.2f), dusk);
            gradient.GroundHorizonColor = gradient.SkyHorizonColor;
            gradient.GroundBottomColor = gradient.SkyHorizonColor.Darkened(0.3f);
            env.FogLightColor = new Color(0.68f, 0.79f, 0.93f).Lerp(sky.Lightened(0.15f), dusk);
            // BotW's shade is bright and cool: the shadow side is the sky's blue, not black
            // At golden hour (#2336) the shade warms toward the palette's peach sky: a fixed blue under the low sun's warm
            // light added up to lilac, red and blue with no green between. The same above 20°.
            env.AmbientLightColor = new Color(0.50f, 0.60f, 0.92f).Lerp(sky, 0.2f + DuskWarmth * dusk * Mathf.Clamp((sunElevationDeg + 2f) / 4f, 0f, 1f));
            env.AmbientLightEnergy = Mathf.Lerp(0.8f, 0.4f, night);
            if (AuroraGlow != Vector3.Zero)
            {
                var a = env.AmbientLightColor.SrgbToLinear();
                env.AmbientLightColor = new Color(a.R + AuroraGlow.X * 0.25f, a.G + AuroraGlow.Y * 0.25f, a.B + AuroraGlow.Z * 0.25f).LinearToSrgb();
            }
            // the buildings' shade takes part of this hue out (shaders/common/style.gdshaderinc, #2460); its grey alone
            // takes nothing out, the shade of before S22 for --no-facadecolours
            var ambient = env.AmbientLightColor.SrgbToLinear() * env.AmbientLightEnergy;
            var lit = new Vector3(ambient.R, ambient.G, ambient.B);
            if (Terrain.FacadeColours.Off) lit = Vector3.One * lit.Dot(new Vector3(0.2126f, 0.7152f, 0.0722f));
            RenderingServer.GlobalShaderParameterSet(WorldAmbient, lit);
            env.BackgroundColor = sky;
            return;
        }
        env.BackgroundColor = sky;
        env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        env.AmbientLightColor = sky.Lerp(new Color(tint.R, tint.G, tint.B), 0.5f);
        env.AmbientLightEnergy = Mathf.Lerp(1.0f, 0.55f, night);
    }

    /// <summary>
    /// The style's light at a clear midday, whatever the hour where the camera is (#1845): the ambient (colour by
    /// energy) and the sun's colour by energy that <see cref="DriveEnvironment"/> gives with the sun 60° up. The globe
    /// lights the whole Earth's day side by it: from space it is the sun's, not the camera's evening's (its night
    /// ambient dimmed the day side, and a night under the camera left the sun's colour at its first value).
    /// </summary>
    public static (Vector3 Ambient, Vector3 Sun) Daylight(Godot.Environment env)
    {
        if (StyleFinish == Finish.Realistic) return RealisticMidday;
        var (tint, sky) = World.DayNight.Midday;
        Color ambient;
        float energy;
        if (StyleFinish == Finish.Cartoon && env.Sky?.SkyMaterial is ProceduralSkyMaterial)
            (ambient, energy) = (new Color(0.50f, 0.60f, 0.92f).Lerp(sky, 0.2f), 0.8f);
        else
            (ambient, energy) = (sky.Lerp(new Color(tint.R, tint.G, tint.B), 0.5f), 1.0f);
        return (new Vector3(ambient.R, ambient.G, ambient.B) * energy, new Vector3(tint.R, tint.G, tint.B));
    }

    /// <summary>How much more of the palette's sky Cartoon's shade takes at golden hour (#2336): by <see cref="Dusk"/>, gone
    /// again as the sun sets (from 2° to -2° up), so the blue hour and the night keep their cool shade.</summary>
    private const float DuskWarmth = 0.45f;

    /// <summary>
    /// How far a style's own clear day sky has slid into the palette's: 0 with the sun above 20°,
    /// 1 below 2°. Flat most of the day, so <c>DayNight</c> keys its environment writes on it.
    /// </summary>
    public static float Dusk(float sunElevationDeg) => Mathf.Clamp(1f - (sunElevationDeg - 2f) / 18f, 0f, 1f);

    /// <summary>
    /// The sun's shadow cascades by the Detail preset (#1216): 4, 2 on Low, 1 over the near ground on Very low (where
    /// a shadow reads, a Quest's since #1112); <c>--shadows off|1|2|4</c> to measure their cost.
    /// </summary>
    private static int ShadowSplits => Core.CmdArgs.Value("--shadows") switch
    {
        "off" or "0" => 0, "1" => 1, "2" => 2, "4" => 4,
        _ => GameSettings.Lean ? 1 : GameSettings.Cheap ? 2 : 4,
    };

    /// <summary>
    /// The applied style's sun, or null when it has none (PS1: the shaders light themselves from
    /// <c>world_sun_dir</c>). <c>World/DayNight</c> points and colours it every frame.
    /// </summary>
    public static DirectionalLight3D? NewSun() => !HasSun ? null
        : StyleFinish == Finish.Realistic ? NewRealisticSun()
        : new DirectionalLight3D
        {
            Name = "Sun",
            ShadowEnabled = ShadowSplits > 0,
            // about the 3D trees' reach (the billboards beyond cast none), in cascades of 10, 40,
            // 140 and 400 m: the default 40 m first one left a sawtooth on every near shadow
            DirectionalShadowMode = ShadowSplits switch
            {
                1 => DirectionalLight3D.ShadowMode.Orthogonal,
                2 => DirectionalLight3D.ShadowMode.Parallel2Splits,
                _ => DirectionalLight3D.ShadowMode.Parallel4Splits,
            },
            DirectionalShadowMaxDistance = Core.CmdArgs.Float("--shadowdist") ?? (ShadowSplits == 1 ? 120f : 400f),
            DirectionalShadowSplit1 = 0.025f,
            DirectionalShadowSplit2 = 0.1f,
            DirectionalShadowSplit3 = 0.35f,
            // filtered, not hard: the sun moves with the clock, and a hard edge's stair-steps crawled
            // across the shadow map's texels, flickering along every shadow (#809). Cartoon
            // 2, its cel band still drawing a crisp edge (no hatching at the default filter quality).
            // In texels, so a bigger atlas makes it sharper and shimmer again.
            ShadowBlur = 2f,
            // the cel light reads attenuation as a hard band: any acne becomes stripes on the crowns
            ShadowBias = 0.2f,
            ShadowNormalBias = 4f,
            // an angular size (PCSS) washed the shadows out entirely in the prototype
            LightAngularDistance = 0f,
        };
}
