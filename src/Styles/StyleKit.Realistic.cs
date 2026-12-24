using Godot;
using UnitSport.Core;

namespace UnitSport.Styles;

/// <summary>
/// The realistic styles' light and air (#2731, docs/notes/styles/realistic.md): one physical day. The sun's colour, the sky, the
/// haze and the ambient all come from <see cref="SkyModel"/> and <c>shaders/real_sky</c> by the sun's height, the camera's
/// altitude and the day's cloud; the palette of the other styles only gives the night.
/// </summary>
public static partial class StyleKit
{
    /// <summary>Sunlight above the air, in light energy: with <see cref="Exposure"/> a sunlit white wall is just under white.</summary>
    private const float SunPower = 2.4f, Exposure = 0.9f;

    /// <summary>The haze of a fair summer day (aerosols: 1 an alpine day, 3 a murky valley), and what a covered sky adds.</summary>
    private const float FairHaze = 2f, CoverHaze = 2f;

    /// <summary>The fog's strength per metre on the ground of the haze above. Set once: <c>CameraGlobal</c> thins it by altitude.</summary>
    private const float HazePerMetre = 0.000028f;

    private static readonly StringName WorldSkySun = "world_sky_sun", PSunPower = "sun_power", PExposure = "exposure", PHaze = "haze",
        PAltitude = "altitude", PCover = "cover", PCloudAmbient = "cloud_ambient", PGrade = "grade", PNightTop = "night_top",
        PNightLow = "night_low", PNoise = "cloud_noise", PEnergy = "energy";

    private static ShaderMaterial? _realSky;

    /// <summary>What the sky was last worked out for, and what came of it.</summary>
    private static (Vector3 Sun, float Altitude, float Cover, Color Grade, bool Earth) _skyFor;
    private static Vector3 _skySun = Vector3.Up, _ambient, _hazeColour;
    private static float _adapt = 1f;
    private static int _skyStamp;

    /// <summary>Whether the applied style's sky draws the sun itself, behind its clouds (else <c>World/SunDisc</c> does).</summary>
    public static bool SkyDrawsSun => StyleFinish == Finish.Realistic;

    /// <summary>The share of the direct sun the day's cloud lets through; 1 in the styles whose sky has no clouds.</summary>
    public static float SunShare => StyleFinish == Finish.Realistic ? SkyModel.SunShare(_skyFor.Cover) : 1f;

    private static Vector3 Linear(Color c) { var l = c.SrgbToLinear(); return new Vector3(l.R, l.G, l.B); }

    /// <summary>A linear light as a colour and an energy, as the engine's lights take it.</summary>
    private static (Color Colour, float Energy) Split(Vector3 light)
    {
        float m = Mathf.Max(light.X, Mathf.Max(light.Y, light.Z));
        return m <= 1e-6f ? (Colors.Black, 0f) : (new Color(light.X / m, light.Y / m, light.Z / m).LinearToSrgb(), m);
    }

    private static void NewRealistic(Godot.Environment env)
    {
        // one material for the world's environment and its copies (portals): the sky is one
        _realSky ??= new ShaderMaterial();
        // full steps on Forward+, the same sky in fewer on Mobile
        _realSky.Shader = SkyShader();
        _realSky.SetShaderParameter(PNoise, GD.Load<Texture3D>("res://assets/realistic/sky/cloud_noise.png"));
        _realSky.SetShaderParameter(PSunPower, SunPower);
        _realSky.SetShaderParameter(PEnergy, 1f);
        _skyFor = default;
        env.BackgroundMode = Godot.Environment.BGMode.Sky;
        // incremental: the light map of the sky is filtered over some frames each time the sun has moved a little
        env.Sky = new Sky { SkyMaterial = _realSky, ProcessMode = Sky.ProcessModeEnum.Incremental };
        env.TonemapMode = Godot.Environment.ToneMapper.Agx;
        env.TonemapExposure = Exposure;
        env.AmbientLightSource = Godot.Environment.AmbientSource.Sky;
        env.AmbientLightSkyContribution = 1f;
        env.ReflectedLightSource = Godot.Environment.ReflectionSource.Sky;
        env.FogEnabled = true;
        env.FogMode = Godot.Environment.FogModeEnum.Exponential;
        env.FogDensity = HazePerMetre;
        env.FogAerialPerspective = 0.5f;
        env.FogSkyAffect = 0f;
        env.GlowEnabled = true;
        env.GlowIntensity = 0.25f;
        env.GlowHdrThreshold = 1.6f;
        ApplyEffects(env, null);
    }

    private static Shader SkyShader()
    {
        string path = EffectsOn && GameSettings.Current.RealClouds == EffectLevel.High ? "res://shaders/real_sky.gdshader" : "res://shaders/real_sky_low.gdshader";
#if DEBUG
        if (LookLab.Override(path) is { } edited) return edited;
#endif
        return GD.Load<Shader>(path);
    }

    /// <summary>
    /// Realistic+'s costly effects as the settings have them, on an environment and its sun already in use. Nothing in the
    /// other styles, nor off Forward+ (<see cref="EffectsOn"/>).
    /// </summary>
    public static void ApplyEffects(Godot.Environment? env, DirectionalLight3D? sun)
    {
        bool real = StyleFinish == Finish.Realistic;
        ApplyShadowAtlas(real && EffectsOn);
        if (!real) return;
        var s = GameSettings.Current;
        if (sun != null) RealisticShadows(sun);
        if (env == null) return;
        if (_realSky != null && _realSky.Shader != SkyShader()) _realSky.Shader = SkyShader();
        bool on = EffectsOn;
        env.SsaoEnabled = on && s.RealAmbient != EffectLevel.Off;
        env.SsaoRadius = 1.2f;
        env.SsaoIntensity = 1.6f;
        env.SsilEnabled = on && s.RealAmbient == EffectLevel.High;
        env.SsilRadius = 4f;
        env.SsilIntensity = 0.8f;
        env.SsrEnabled = on && s.RealReflections;
        env.VolumetricFogEnabled = on && s.RealAirLight;
        env.VolumetricFogDensity = 0.0004f;
        env.VolumetricFogLength = 200f;
        // a floating-origin shift re-voxelises every cascade in one frame (core/floating-origin)
        env.SdfgiEnabled = on && (Sdfgi || s.RealBounce != EffectLevel.Off);
        env.SdfgiUseOcclusion = true;
        env.SdfgiCascades = 6;
        env.SdfgiMinCellSize = 0.4f;
        if (on) RenderingServer.GISetUseHalfResolution(s.RealBounce != EffectLevel.High);
    }

    private static bool _bigAtlas;

    /// <summary>A finer shadow map and a better filter while Realistic+ runs; the project's own again after.</summary>
    private static void ApplyShadowAtlas(bool on)
    {
        var level = GameSettings.Current.RealShadows;
        on &= level != EffectLevel.Off;
        if (!on && !_bigAtlas) return;
        _bigAtlas = on;
        const string size = "rendering/lights_and_shadows/directional_shadow/size",
            filter = "rendering/lights_and_shadows/directional_shadow/soft_shadow_filter_quality";
        RenderingServer.DirectionalShadowAtlasSetSize(on ? (level == EffectLevel.High ? 8192 : 4096)
            : ProjectSettings.GetSettingWithOverride(size).AsInt32(), !on || level != EffectLevel.High);
        RenderingServer.DirectionalSoftShadowFilterSetQuality(on
            ? level == EffectLevel.High ? RenderingServer.ShadowQuality.SoftHigh : RenderingServer.ShadowQuality.SoftMedium
            : (RenderingServer.ShadowQuality)ProjectSettings.GetSettingWithOverride(filter).AsInt32());
    }

    private static DirectionalLight3D NewRealisticSun()
    {
        var sun = new DirectionalLight3D { Name = "Sun" };
        RealisticShadows(sun);
        return sun;
    }

    private static void RealisticShadows(DirectionalLight3D sun)
    {
        bool plus = EffectsOn;
        var level = GameSettings.Current.RealShadows;
        int splits = ShadowSplits;
        sun.ShadowEnabled = splits > 0 && !(plus && level == EffectLevel.Off);
        sun.DirectionalShadowMode = splits switch
        {
            1 => DirectionalLight3D.ShadowMode.Orthogonal,
            2 => DirectionalLight3D.ShadowMode.Parallel2Splits,
            _ => DirectionalLight3D.ShadowMode.Parallel4Splits,
        };
        // cascades of about 10, 40, 160 m and the rest; High reaches the far end of a square or a slope
        float far = Core.CmdArgs.Float("--shadowdist") ?? (splits == 1 ? 120f : plus && level == EffectLevel.High ? 700f : 400f);
        sun.DirectionalShadowMaxDistance = far;
        sun.DirectionalShadowSplit1 = 10f / far;
        sun.DirectionalShadowSplit2 = 40f / far;
        sun.DirectionalShadowSplit3 = 160f / far;
        sun.DirectionalShadowBlendSplits = plus && level == EffectLevel.High;
        sun.ShadowBlur = 1.5f;
        sun.ShadowBias = 0.1f;
        sun.ShadowNormalBias = 2f;
        sun.LightAngularDistance = 0f;
    }

    /// <summary>
    /// Each frame before <see cref="DriveEnvironment"/>: where the true sun is (at night too), the camera's altitude in metres, the
    /// day's cloud (0..1), and the palette's sky before and after an occasion's re-colouring. The sky's sums are done again only
    /// when one of them has moved enough to show; the returned number changes then, and 0 is a style with no such sky.
    /// </summary>
    public static int TrackSky(Vector3 sun, float altitude, float cover, Color plain, Color graded, bool earth)
    {
        if (StyleFinish != Finish.Realistic) return 0;
        sun = sun.Normalized();
        _skySun = sun;
        // drawn from every frame; the light map below only by steps
        RenderingServer.GlobalShaderParameterSet(WorldSkySun, sun);
        var was = _skyFor;
        // a low sun's light changes fast: a tenth of a degree, else a third of one
        float step = Mathf.Abs(sun.Y) < 0.15f ? 0.0018f : 0.006f;
        float km = Mathf.Max(altitude, 0f) / 1000f;
        var a = Linear(plain);
        var b = Linear(graded);
        var grade = plain == graded ? Colors.White
            : new Color(Ratio(b.X, a.X), Ratio(b.Y, a.Y), Ratio(b.Z, a.Z));
        if (_skyStamp != 0 && was.Earth == earth && was.Sun.DistanceTo(sun) < step && Mathf.Abs(was.Altitude - km) < 0.05f + 0.05f * km
            && Mathf.Abs(was.Cover - cover) < 0.01f && was.Grade.IsEqualApprox(grade)) return _skyStamp;
        _skyFor = (sun, km, cover, grade, earth);
        float haze = FairHaze + CoverHaze * cover;
        _ambient = SkyModel.Ambient(sun, km, haze) * SunPower;
        float direct = SkyModel.Luminance(SkyModel.Through(km, sun.Y, haze)) * Mathf.Max(sun.Y, 0f) * SunPower * SkyModel.SunShare(cover);
        _adapt = SkyModel.Adapt(direct + SkyModel.Luminance(_ambient));
        _hazeColour = Haze(sun, km, haze) * SunPower * _adapt;
        if (_realSky is { } m)
        {
            m.SetShaderParameter(PExposure, _adapt);
            m.SetShaderParameter(PHaze, haze);
            m.SetShaderParameter(PAltitude, km);
            m.SetShaderParameter(PCover, GameSettings.Current.RealClouds == EffectLevel.Off && EffectsOn ? 0f : cover);
            m.SetShaderParameter(PCloudAmbient, _ambient);
            m.SetShaderParameter(PGrade, new Vector3(grade.R, grade.G, grade.B));
        }
        return ++_skyStamp;
    }

    private static float Ratio(float to, float from) => Mathf.Clamp(to / Mathf.Max(from, 1e-3f), 0.2f, 3f);

    /// <summary>
    /// The light a stretch of air adds in front of a ridge: the low sky's, bluer the shorter the stretch (blue light is scattered
    /// first), which is what turns a ridge at 20 km blue-grey. The fog's other half is the sky's own colour behind it.
    /// </summary>
    private static Vector3 Haze(Vector3 sun, float km, float haze)
    {
        var away = new Vector3(-sun.X, 0f, -sun.Z);
        away = away.LengthSquared() > 1e-6f ? away.Normalized() : Vector3.Forward;
        var one = SkyModel.Air((away + Vector3.Up * 0.12f).Normalized(), sun, km, haze);
        var side = SkyModel.Air(new Vector3(away.Z, 0.12f, -away.X).Normalized(), sun, km, haze);
        return (one + side) * 0.5f * new Vector3(0.62f, 0.86f, 1.12f);
    }

    private static void DriveRealistic(Godot.Environment env, DirectionalLight3D? sun, Vector3 shade, Color tint, Color sky, float night, bool moved)
    {
        bool earth = _skyFor.Earth;
        float up = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(_skySun.Y, -1f, 1f)));
        if (sun != null)
        {
            // the sun until its last edge is down, then nothing, then the moon's shading as the night comes
            float day = earth ? Mathf.SmoothStep(-0.8f, 0.3f, up) : 1f;
            var toward = earth && day > 0f ? _skySun : shade.Normalized();
            Vector3 light;
            if (!earth) light = Linear(tint) * Mathf.Lerp(SunPower, 0.3f, night);
            else if (day > 0f)
                light = SkyModel.Through(_skyFor.Altitude, _skySun.Y, FairHaze + CoverHaze * _skyFor.Cover) * SkyModel.White
                    * (SunPower * SkyModel.SunShare(_skyFor.Cover) * _adapt * day) * new Vector3(_skyFor.Grade.R, _skyFor.Grade.G, _skyFor.Grade.B);
            else light = Linear(tint) * (0.35f * Mathf.SmoothStep(-2f, -8f, up) * Mathf.Lerp(1f, 0.3f, _skyFor.Cover));
            sun.Basis = Basis.LookingAt(-toward, Mathf.Abs(toward.Y) > 0.999f ? Vector3.Forward : Vector3.Up);
            (sun.LightColor, sun.LightEnergy) = Split(light);
        }
        if (!moved) return;
        // the palette's night sky, faint under the scattered light (which is all but gone then)
        var dark = Linear(sky) * night;
        if (_realSky is { } m)
        {
            m.SetShaderParameter(PNightTop, dark * 0.7f);
            m.SetShaderParameter(PNightLow, dark * 1.4f);
        }
        env.AmbientLightSource = earth ? Godot.Environment.AmbientSource.Sky : Godot.Environment.AmbientSource.Color;
        env.AmbientLightColor = sky;
        env.AmbientLightEnergy = 1f;
        var haze = (_hazeColour * new Vector3(_skyFor.Grade.R, _skyFor.Grade.G, _skyFor.Grade.B) + dark) * (earth ? 1f : 0f);
        (env.FogLightColor, env.FogLightEnergy) = Split(haze);
    }

    private static (Vector3, Vector3)? _midday;

    /// <summary><see cref="Daylight"/> for the realistic styles: the ambient and the sun 60° up on a clear day.</summary>
    private static (Vector3 Ambient, Vector3 Sun) RealisticMidday => _midday ??= Midday();

    private static (Vector3, Vector3) Midday()
    {
        var high = new Vector3(0f, 0.866f, 0.5f);
        var ambient = SkyModel.Ambient(high, 0.5f, FairHaze) * SunPower;
        var sun = SkyModel.Through(0.5f, high.Y, FairHaze) * SkyModel.White * SunPower;
        float adapt = SkyModel.Adapt(SkyModel.Luminance(ambient) + SkyModel.Luminance(sun) * high.Y);
        return (ambient * adapt, sun * adapt);
    }
}
