using System;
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
    private const float SunPower = 2.4f, Exposure = 0.7f;

    /// <summary>The haze of a fair summer day (aerosols: 1 an alpine day, 3 a murky valley), and what a covered sky adds.</summary>
    private const float FairHaze = 0.8f, CoverHaze = 2.4f;

    /// <summary>
    /// The share of the scattered light a ridge gets in front of it, on a fair day and under cloud. One scattering with
    /// <c>AIR_GAIN</c> is right for the sky's light, but drew a wooded shore 10 km off near white; the photo's is a dark blue-green.
    /// </summary>
    private const float FairVeil = 0.45f, CoverVeil = 0.7f;

    private static readonly StringName WorldSkySun = "world_sky_sun", PSunPower = "sun_power", PExposure = "exposure", PHaze = "haze",
        PAltitude = "altitude", PCover = "cover", PCloudAmbient = "cloud_ambient", PGrade = "grade", PNightTop = "night_top",
        PNightLow = "night_low", PNoise = "cloud_noise", PEnergy = "energy";

    private const float DayContrast = 1.08f, DaySaturation = 1.05f;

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

    /// <summary>Under a closed deck the realistic sky hides the stars, the planets and the moon. The other styles have no clouds.</summary>
    public static bool SkyClosed => StyleFinish == Finish.Realistic && _skyFor is { Earth: true, Cover: > 0.8f, Altitude: < 2.5f };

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
        env.TonemapMode = Godot.Environment.ToneMapper.Aces;
        env.TonemapExposure = Exposure;
        env.TonemapWhite = 8f;   // at 1 (the default) anything as bright as a sunlit wall was clipped
        // a camera's own curve: the photos' darks are deeper than the tonemapper's. No more than this: 1.14 turned shade near black and blue
        env.AdjustmentEnabled = true;
        env.AdjustmentContrast = DayContrast;
        env.AdjustmentSaturation = DaySaturation;
        env.AmbientLightSource = Godot.Environment.AmbientSource.Sky;
        env.AmbientLightSkyContribution = 1f;
        env.ReflectedLightSource = Godot.Environment.ReflectionSource.Sky;
        env.FogEnabled = true;
        env.FogMode = Godot.Environment.FogModeEnum.Exponential;
        env.FogDensity = HazePerKm(0f, FairHaze) / 1000f;
        env.FogAerialPerspective = 0f;   // it takes the sky from the light map, which is whiter and stronger than the sky seen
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
        ApplyFiltering();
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
        env.VolumetricFogDensity = 0.0001f;   // its far end veils all that is behind: 0.0004 was as much as 4 km of haze
        env.VolumetricFogLength = 200f;
        env.VolumetricFogSkyAffect = 0f;   // the sky has its own air: the moon in this fog turned a whole clear night lilac
        // a floating-origin shift re-voxelises every cascade in one frame (core/floating-origin)
        env.SdfgiEnabled = on && Sdfgi;
        env.SdfgiReadSkyLight = true;
        env.SdfgiUseOcclusion = false;
        env.SdfgiCascades = 6;
        env.SdfgiMinCellSize = 0.4f;
        if (on && Sdfgi) RenderingServer.GISetUseHalfResolution(true);
        ApplyRealOptions();
    }

    /// <summary>The world's exposure under trees (<c>World/CanopyEye</c>); written when it moves by a quarter percent.</summary>
    public static void ExposeForCanopy(Godot.Environment env, float gain)
    {
        if (StyleFinish == Finish.Realistic && Mathf.Abs(env.TonemapExposure - Exposure * gain) > 0.0025f * Exposure) env.TonemapExposure = Exposure * gain;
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
            ? GameSettings.Current.RealSoftShadows switch
            {
                EffectLevel.High => RenderingServer.ShadowQuality.SoftHigh,
                EffectLevel.Low => RenderingServer.ShadowQuality.SoftMedium,
                _ => RenderingServer.ShadowQuality.Hard,
            }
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
        // cascades of about 10, 40, 160 m and the rest: closer in when the shadows end before. With two (Detail Low), 40 m and
        // the rest up to 250: one zone from 10 to 700 m lost an airliner's shadow at 49 m (#3475)
        bool two = splits == 2;
        int range = GameSettings.Current.RealShadowRangeM;
        float far = Core.CmdArgs.Float("--shadowdist") ?? (splits == 1 ? 120f : two ? Mathf.Min(range, 250) : plus ? range : Mathf.Min(range, 400));
        sun.DirectionalShadowMaxDistance = far;
        sun.DirectionalShadowSplit1 = two ? Mathf.Min(40f / far, 0.3f) : 10f / far;
        sun.DirectionalShadowSplit2 = Mathf.Min(40f / far, 0.3f);
        sun.DirectionalShadowSplit3 = Mathf.Min(160f / far, 0.6f);
        sun.DirectionalShadowBlendSplits = plus && level == EffectLevel.High && !two;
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
        var direct = SkyModel.Through(km, sun.Y, haze) * SunPower;
        _ambient = SkyModel.Clouded(_ambient, direct, sun.Y, cover);
        // a deck's own brightness is metered with the ground's light: half the picture
        _adapt = SkyModel.Adapt(SkyModel.Metered(direct * SkyModel.SunShare(cover), sun.Y, _ambient)
            + 0.15f * SkyModel.Luminance(direct) * (1f - SkyModel.SunShare(cover)));
        // under a deck the far air is the deck's grey
        _hazeColour = (Haze(sun, km, haze) * (SunPower * Mathf.Lerp(FairVeil, CoverVeil, cover))).Lerp(_ambient * 0.8f, Mathf.SmoothStep(0.55f, 0.95f, cover)) * _adapt;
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

    private const float HazeKm = 20f;

    private static float Ratio(float to, float from) => Mathf.Clamp(to / Mathf.Max(from, 1e-3f), 0.2f, 3f);

    /// <summary>
    /// What is lost per km of level air at a camera height, in green light: 0.017 on a fair day (a dark ridge can be made out
    /// some 200 km off, as from the Jura to the Alps), 0.028 under cloud.
    /// </summary>
    private static float HazePerKm(float km, float haze) => 0.0136f * Mathf.Exp(-km / 8f) + 0.00444f * haze * Mathf.Exp(-km / 1.2f);

    /// <summary>
    /// The colour a ridge fades to: the light <see cref="HazeKm"/> of level air add in front of it, over what the fog hides at that
    /// distance. Bluer than the horizon, since blue is scattered first.
    /// Across the sun and away from it, not into it: the fog has one colour for every direction.
    /// </summary>
    private static Vector3 Haze(Vector3 sun, float km, float haze)
    {
        var away = new Vector3(-sun.X, 0f, -sun.Z);
        away = away.LengthSquared() > 1e-6f ? away.Normalized() : Vector3.Forward;
        var one = SkyModel.Air(away, sun, km, haze, 8, HazeKm, out _);
        var side = SkyModel.Air(new Vector3(away.Z, 0f, -away.X), sun, km, haze, 8, HazeKm, out _);
        return (one + side) * (0.5f / Mathf.Max(1f - Mathf.Exp(-HazePerKm(km, haze) * HazeKm), 0.01f));
    }

    private static void DriveRealistic(Godot.Environment env, DirectionalLight3D? sun, Vector3 shade, Color tint, Color sky, float night, bool moved)
    {
        bool earth = _skyFor.Earth;
        var grade = new Vector3(_skyFor.Grade.R, _skyFor.Grade.G, _skyFor.Grade.B);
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
                    * (SunPower * SkyModel.SunShare(_skyFor.Cover) * _adapt * day) * grade;
            else light = (Linear(World.DayNight.Midnight.Tint) + AuroraGlow * 0.08f) * grade * (5f * Mathf.SmoothStep(-2f, -8f, up) * Mathf.Lerp(1f, 0.3f, _skyFor.Cover));   // under the northern lights (#2945) the land takes their colour
            sun.Basis = Basis.LookingAt(-toward, Mathf.Abs(toward.Y) > 0.999f ? Vector3.Forward : Vector3.Up);
            (sun.LightColor, sun.LightEnergy) = Split(light);
        }
        if (!moved) return;
        // the palette's midnight sky, faint under the scattered light (which is all but gone then). Never the hour's own
        // sky: at sunset that is a bright pink, which drowned the real one
        // and a trace of the northern lights (#2945): the sky between them stays dark
        var dark = Linear(World.DayNight.Midnight.Sky) * night + AuroraGlow * 0.0006f;
        if (_realSky is { } m)
        {
            m.SetShaderParameter(PNightTop, dark * 9f);
            m.SetShaderParameter(PNightLow, dark * 14f);
        }
        FillWaterSky(dark, grade, earth);
        env.AmbientLightSource = earth ? Godot.Environment.AmbientSource.Sky : Godot.Environment.AmbientSource.Color;
        env.AmbientLightColor = sky;
        env.AmbientLightEnergy = 1f;
        // by night the eye sees less colour, and the day's curve would crush what little there is to black
        env.AdjustmentContrast = Mathf.Lerp(DayContrast, 1f, night);
        env.AdjustmentSaturation = Mathf.Lerp(DaySaturation, 0.92f, night);
        var haze = (_hazeColour + dark) * grade * (earth ? 1f : 0f);
        (env.FogLightColor, env.FogLightEnergy) = Split(haze);
        // the ground's own air: CameraGlobal thins it over 3 km
        float ground = Mathf.Min(_skyFor.Altitude, 3f);
        CameraGlobal.SetHaze(env, !earth ? 0f : HazePerKm(ground, FairHaze + CoverHaze * _skyFor.Cover) / 1000f, _skyFor.Altitude * 1000.0);
    }

    // the sky real water mirrors: across, from under the sun to behind one's back; up, the square root of the direction's height
    private const int WaterSkyW = 8, WaterSkyH = 8;
    private static readonly byte[] _waterSkyBytes = new byte[WaterSkyW * WaterSkyH * 16];
    private static ImageTexture? _waterSky;

    /// <summary>real_water's <c>sky_drawn</c>, one texture for all its materials, filled again as the sky changes.</summary>
    private static ImageTexture WaterSky => _waterSky ??= ImageTexture.CreateFromImage(
        Image.CreateFromData(WaterSkyW, WaterSkyH, false, Image.Format.Rgbaf, _waterSkyBytes));

    private static void FillWaterSky(Vector3 dark, Vector3 grade, bool earth)
    {
        var cells = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(_waterSkyBytes.AsSpan());
        var flat = new Vector3(_skyFor.Sun.X, 0f, _skyFor.Sun.Z);
        flat = flat.LengthSquared() > 1e-8f ? flat.Normalized() : Vector3.Forward;
        var side = new Vector3(flat.Z, 0f, -flat.X);
        float haze = FairHaze + CoverHaze * _skyFor.Cover, there = earth ? SkyModel.Low(_skyFor.Altitude) : 0f;
        // a closing deck hides the clear sky, and its light map is close to what one sees
        there *= 1f - Mathf.SmoothStep(0.55f, 0.95f, _skyFor.Cover);
        for (int j = 0, at = 0; j < WaterSkyH; j++)
            for (int i = 0; i < WaterSkyW; i++, at += 4)
            {
                float v = (j + 0.5f) / WaterSkyH, up = v * v, out_ = Mathf.Sqrt(1f - up * up);
                float c = 1f - 2f * (i + 0.5f) / WaterSkyW, s = Mathf.Sqrt(1f - c * c);
                var dir = (flat * c + side * s) * out_ + Vector3.Up * up;
                var (seen, map) = there <= 0f ? default : SkyModel.Sky(dir, _skyFor.Sun, _skyFor.Altitude, haze, _skyFor.Cover, SunPower, _adapt,
                    dark * Mathf.Lerp(9f, 14f, Mathf.Pow(1f - up, 4f)));
                var (colour, share) = there <= 0f ? default : SkyModel.WaterSky(seen * grade, map * grade);
                (cells[at], cells[at + 1], cells[at + 2], cells[at + 3]) = (colour.X, colour.Y, colour.Z, share * there);
            }
        using var image = Image.CreateFromData(WaterSkyW, WaterSkyH, false, Image.Format.Rgbaf, _waterSkyBytes);
        WaterSky.Update(image);
    }

    private static (Vector3, Vector3)? _midday;

    /// <summary><see cref="Daylight"/> for the realistic styles: the ambient and the sun 60° up on a clear day.</summary>
    private static (Vector3 Ambient, Vector3 Sun) RealisticMidday => _midday ??= Midday();

    private static (Vector3, Vector3) Midday()
    {
        var high = new Vector3(0f, 0.866f, 0.5f);
        var ambient = SkyModel.Ambient(high, 0.5f, FairHaze) * SunPower;
        var sun = SkyModel.Through(0.5f, high.Y, FairHaze) * SkyModel.White * SunPower;
        float adapt = SkyModel.Adapt(SkyModel.Metered(sun, high.Y, ambient));
        return (ambient * adapt, sun * adapt);
    }
}
