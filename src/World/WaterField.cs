using System.Globalization;
using Godot;
using UnitSport.Terrain;

namespace UnitSport.World;

/// <summary>
/// The water, for everything that needs it (#299): swimmers, boats, birds, audio, loot, vehicles.
/// Static, one per process, no node: it reads the loaded tiles' still water
/// (<see cref="IWorldGround.TryGetWater"/>) and adds the deterministic waves of
/// <see cref="WaveSpectrum"/> on the synchronized server clock, so every peer, headless ones
/// included, gets the same surface with nothing replicated but <see cref="SeaState"/>. The shader
/// draws the same function from the globals <see cref="PushGlobals"/> writes.
///
/// <para>
/// World positions go in and out in the current frame: the waves are computed from the LV95
/// position (modulo 9.6 km), so the floating origin moving changes nothing.
/// </para>
///
/// <para>
/// API contract for #301 (swimming) and #302 (boats): <see cref="TryLevelAt"/>,
/// <see cref="IsUnderwater"/>, <see cref="Height"/>, <see cref="Normal"/>, <see cref="Velocity"/>,
/// <see cref="SeaState"/>, <see cref="Now"/>. Where there is no water (or its tile is not loaded)
/// the queries say so (false, 0, up, zero).
/// </para>
/// </summary>
public static class WaterField
{
    /// <summary>The ground whose water is read: the flat tiles' or the earth world's leaves (#1513).</summary>
    private static IWorldGround? _ground;
    private static float _seaState;
    private static readonly float[] Amp = new float[WaveSpectrum.Count];

    /// <summary>Fired on the main thread when <see cref="SeaState"/> changes.</summary>
    public static event Action<float>? SeaStateChanged;

    static WaterField() => WaveSpectrum.Amplitudes(0f, Amp);

    /// <summary>
    /// 0 calm (a few centimetres of ripple) .. 0.35 chop .. 0.7 storm .. 1 gamey (a 1.5-2 m swell on
    /// a big lake). Server state: set by <c>/seastate</c> or <c>--sea-state</c> and replicated on join
    /// and on change (<c>Net/ChatManager</c>); later the wind (#304) drives it.
    /// </summary>
    public static float SeaState => _seaState;

    /// <summary>Sets the sea state here (the server's replication calls this on every peer).</summary>
    public static void SetSeaState(float state)
    {
        state = Math.Clamp(float.IsFinite(state) ? state : 0f, 0f, 1f);
        if (state == _seaState) return;
        _seaState = state;
        WaveSpectrum.Amplitudes(state, Amp);
        PushGlobals();
        SeaStateChanged?.Invoke(state);
    }

    /// <summary>
    /// The ground whose water is queried: the flat tiles' or the earth world's leaves (<c>--frame earth</c>, #1513); null
    /// when there is none (a flat test world, teardown).
    /// </summary>
    public static void Bind(IWorldGround? ground) => _ground = ground;

    /// <summary>
    /// The water of another terrain, while a scope lasts: a body in a server region of its own steps in
    /// that region's frame (#1456), so its water comes from the region's terrain, not the one bound.
    /// Null changes nothing. A region on leaves (<c>--frame earth</c>, #1513) passes its earth world's ground.
    /// </summary>
    public static Scope In(IWorldGround? ground) => new(ground);

    public readonly struct Scope : IDisposable
    {
        private readonly IWorldGround? _was;
        private readonly bool _set;

        public Scope(IWorldGround? ground)
        {
            _set = ground != null;
            _was = _ground;
            if (_set) _ground = ground;
        }

        public void Dispose()
        {
            if (_set) _ground = _was;
        }
    }

    /// <summary>The wave clock now: the synchronized server time modulo <see cref="WaveSpectrum.LoopS"/>.</summary>
    /// <summary>
    /// Wave phase, on the simulation clock (#579): the swell is a physical process and the boats
    /// and swimmers riding it are simulated, so at a quarter speed the waves have to crawl with
    /// them — a boat bobbing at full rate while it crawls forward is the inconsistency the three
    /// clocks exist to remove. Identical to the server clock at 1x speed.
    /// </summary>
    public static double Now => WaveSpectrum.WaveTime(Core.SimClock.SimAt(Net.ClockSync.ServerNow));

    /// <summary>The current amplitudes of the waves (read-only view, for probes).</summary>
    public static ReadOnlySpan<float> Amplitudes => Amp;

    // ---- the still water -------------------------------------------------------------------

    /// <summary>The still level and wave scale (0..1) at a point; false where there is no water.</summary>
    public static bool TryGetStill(Vector3 world, out float still, out float scale)
    {
        still = 0f;
        scale = 0f;
        // a man-made basin (a pool on a deck, #2342): flat, no waves; checked first, an empty list costs nothing
        for (int i = 0; i < Volumes.Count; i++)
            if (Volumes[i].TryLevel(world, out still)) return true;
        return _ground != null && _ground.TryGetWater(world, out still, out scale);
    }

    /// <summary>A bounded body of still water the terrain does not know (a pool): its flat level over a point, and whether it is warm (no cold effects in it).</summary>
    public interface IWaterVolume
    {
        bool TryLevel(Vector3 world, out float level);

        bool Warm { get; }
    }

    private static readonly List<IWaterVolume> Volumes = new();

    /// <summary>Adds a basin to the water every swimmer, wader and hull reads (<see cref="TryGetStill"/>); waves scale 0.</summary>
    public static void AddVolume(IWaterVolume v)
    {
        if (!Volumes.Contains(v)) Volumes.Add(v);
    }

    public static void RemoveVolume(IWaterVolume v) => Volumes.Remove(v);

    /// <summary>Whether the water at a point is a warm basin (a heated pool).</summary>
    public static bool IsWarm(Vector3 world)
    {
        for (int i = 0; i < Volumes.Count; i++)
            if (Volumes[i].TryLevel(world, out _)) return Volumes[i].Warm;
        return false;
    }

    // ---- the surface -----------------------------------------------------------------------

    /// <summary>
    /// The water surface's altitude above (x, z) now: the still level plus the waves. False where
    /// there is no water. This is what a hull floats on and a swimmer's head clears.
    /// </summary>
    public static bool TryLevelAt(Vector3 world, out float level) => TryLevelAt(world, Now, out level);

    /// <summary><see cref="TryLevelAt(Vector3, out float)"/> at a given wave time (<see cref="Now"/> is the present).</summary>
    public static bool TryLevelAt(Vector3 world, double t, out float level)
    {
        if (!TryGetStill(world, out level, out float scale)) return false;
        level += (float)HeightOver(world.X, world.Z, t, scale);
        return true;
    }

    /// <summary>
    /// One line about the water at a point, for <c>/water</c> and the probes: still level, wave
    /// scale, surface level at wave time <paramref name="t"/>, the time and the sea state. Invariant
    /// culture, enough digits to compare two peers to the millimetre.
    /// </summary>
    public static string Describe(Vector3 world, double t)
    {
        if (!TryGetStill(world, out float still, out float scale)) return $"no water (t {t.ToString("F4", CultureInfo.InvariantCulture)})";
        TryLevelAt(world, t, out float level);
        return string.Create(CultureInfo.InvariantCulture,
            $"level {level:F4} still {still:F4} scale {scale:F4} t {t:F4} sea {SeaState:F3}");
    }

    /// <summary>Whether a point is under the water surface (waves included).</summary>
    public static bool IsUnderwater(Vector3 world) => TryLevelAt(world, out float level) && world.Y < level;

    /// <summary>
    /// How far a point is under the surface, metres (negative above it); <see cref="float.NaN"/>
    /// where there is no water.
    /// </summary>
    public static float Submersion(Vector3 world) =>
        TryLevelAt(world, out float level) ? level - world.Y : float.NaN;

    /// <summary>The waves' height above the still level over world (x, z) at wave time t; 0 with no water.</summary>
    public static float Height(float x, float z, double t)
    {
        var p = new Vector3(x, 0, z);
        return TryGetStill(p, out _, out float scale) ? (float)HeightOver(x, z, t, scale) : 0f;
    }

    /// <summary>The surface normal over world (x, z) at wave time t (up with no water).</summary>
    public static Vector3 Normal(float x, float z, double t)
    {
        var p = new Vector3(x, 0, z);
        if (!TryGetStill(p, out _, out float scale) || !Pattern(p, out var at)) return Vector3.Up;
        var n = NormalOn(at.AX, at.AZ, at.AngA, t, scale);
        return at.WeightB > 0f ? n.Lerp(NormalOn(at.BX, at.BZ, at.AngB, t, scale), at.WeightB).Normalized() : n;
    }

    private static Vector3 NormalOn(double px, double pz, double angle, double t, float scale)
    {
        RestPoint(ref px, ref pz, t, scale);
        WaveSpectrum.Normal(px, pz, t, scale, Amp, out double nx, out double ny, out double nz);
        return Turned(nx, ny, nz, angle);
    }

    /// <summary>The velocity of the water at the surface over world (x, z) at wave time t (zero with no water).</summary>
    public static Vector3 Velocity(float x, float z, double t)
    {
        var p = new Vector3(x, 0, z);
        if (!TryGetStill(p, out _, out float scale) || !Pattern(p, out var at)) return Vector3.Zero;
        var v = VelocityOn(at.AX, at.AZ, at.AngA, t, scale);
        return at.WeightB > 0f ? v.Lerp(VelocityOn(at.BX, at.BZ, at.AngB, t, scale), at.WeightB) : v;
    }

    private static Vector3 VelocityOn(double px, double pz, double angle, double t, float scale)
    {
        RestPoint(ref px, ref pz, t, scale);
        WaveSpectrum.Velocity(px, pz, t, scale, Amp, out double vx, out double vy, out double vz);
        return Turned(vx, vy, vz, angle);
    }

    /// <summary>
    /// The displacement of the surface point at rest over world (x, z), with a given wave scale:
    /// exactly what the water shader adds to a vertex there (the parity probe compares the two).
    /// </summary>
    public static Vector3 Displacement(Vector3 restWorld, double t, float scale)
    {
        if (!Pattern(restWorld, out var at)) return Vector3.Zero;
        WaveSpectrum.Displace(at.AX, at.AZ, t, scale, Amp, out double dx, out double dy, out double dz);
        var d = Turned(dx, dy, dz, at.AngA);
        if (at.WeightB <= 0f) return d;
        WaveSpectrum.Displace(at.BX, at.BZ, t, scale, Amp, out dx, out dy, out dz);
        return d.Lerp(Turned(dx, dy, dz, at.AngB), at.WeightB);
    }

    private static double HeightOver(float x, float z, double t, float scale)
    {
        if (scale <= 0f || !Pattern(new Vector3(x, 0, z), out var at)) return 0;
        double h = WaveSpectrum.HeightAt(at.AX, at.AZ, t, scale, Amp);
        return at.WeightB > 0f ? h + (WaveSpectrum.HeightAt(at.BX, at.BZ, t, scale, Amp) - h) * at.WeightB : h;
    }

    /// <summary>Moves a displaced point back to the rest point the waves carried there.</summary>
    private static void RestPoint(ref double px, ref double pz, double t, float scale)
    {
        double x = px, z = pz;
        for (int i = 0; i < 4; i++)
        {
            WaveSpectrum.Displace(px, pz, t, scale, Amp, out double dx, out _, out double dz);
            px = x - dx;
            pz = z - dz;
        }
    }

    /// <summary>The world position (current frame) of an LV95 point, at altitude 0; false with no tiles bound.</summary>
    public static bool TryWorld(double lv95E, double lv95N, out Vector3 world)
    {
        world = Vector3.Zero;
        if (_ground?.Origin is not { } origin) return false;
        world = origin.ToWorld(lv95E, lv95N, 0);
        return true;
    }

    /// <summary>The LV95 position of a world point; false with no tiles bound.</summary>
    public static bool TryLv95(Vector3 world, out double lv95E, out double lv95N)
    {
        lv95E = lv95N = 0;
        if (_ground?.Origin is not { } origin) return false;
        (lv95E, lv95N) = origin.ToLv95(world);
        return true;
    }

    /// <summary>
    /// <c>/water [E N]</c>: the water at an LV95 point, or at <paramref name="here"/> (world) without
    /// one, now. Both sides answer it the same way, so two peers' lines compare directly.
    /// </summary>
    public static string Command(string args, Vector3? here)
    {
        var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Vector3 at;
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double e)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
        {
            if (!TryWorld(e, n, out at)) return "No terrain here.";
        }
        else if (parts.Length == 0 && here is { } h) at = h;
        else return "Usage: /water [E N]  (LV95; without them, where you are)";
        TryLv95(at, out double pe, out double pn);
        return string.Create(CultureInfo.InvariantCulture, $"water at {pe:F2},{pn:F2}: ") + Describe(at, Now);
    }

    /// <summary>Pattern coordinates (LV95 modulo 9.6 km, see <see cref="WaveSpectrum"/>) of a world point.</summary>
    private static bool Pattern(Vector3 world, out Place at)
    {
        at = default;
        if (_ground?.Origin is not { } origin) return false;
        if (_ground.PatternsOnFaces)
        {
            at = OnFaces(origin.Frame, world);
            return true;
        }
        var (e, n) = origin.ToLv95(world);
        double px = WaveSpectrum.PatternX(e), pz = WaveSpectrum.PatternZ(n);
        at = new Place(px, pz, px, pz, 0f, 0, 0);
        return true;
    }

    /// <summary>
    /// A point's pattern place: face A's pattern point, face B's and B's weight (B = A off a face edge), and the
    /// angle each face's pattern X axis makes in the world's horizontal (0 in the flat world: pattern axes are world
    /// axes there).
    /// </summary>
    private readonly record struct Place(double AX, double AZ, double BX, double BZ, float WeightB, double AngA, double AngB);

    /// <summary>
    /// The round world's pattern place (#1512): as the shader reads it from a leaf's baked points
    /// (<see cref="Terrain.Earth.LeafPattern"/>), here from the point's place on the Earth, so a hull floats on the
    /// waves drawn under it in any frame.
    /// </summary>
    private static Place OnFaces(Core.OriginFrame frame, Vector3 world)
    {
        var n = Terrain.Earth.PatternSpace.NormalOf(frame.ToGlobal(world).Ecef);
        var pair = Terrain.Earth.PatternSpace.PairAt(n);
        var axes = frame.EcefAxes;
        var (ax, az) = Terrain.Earth.PatternSpace.OnFace(pair.A, n);
        double angA = Terrain.Earth.PatternSpace.AngleIn(Terrain.Earth.PatternSpace.AxisX(pair.A, n), axes.X, axes.Z);
        if (pair.Single) return new Place(Terrain.Earth.PatternSpace.Wrap(ax), Terrain.Earth.PatternSpace.Wrap(az), 0, 0, 0f, angA, angA);
        var (bx, bz) = Terrain.Earth.PatternSpace.OnFace(pair.B, n);
        double angB = Terrain.Earth.PatternSpace.AngleIn(Terrain.Earth.PatternSpace.AxisX(pair.B, n), axes.X, axes.Z);
        return new Place(Terrain.Earth.PatternSpace.Wrap(ax), Terrain.Earth.PatternSpace.Wrap(az),
            Terrain.Earth.PatternSpace.Wrap(bx), Terrain.Earth.PatternSpace.Wrap(bz), Terrain.Earth.PatternSpace.WeightB(pair, n), angA, angB);
    }

    /// <summary>A pattern-space vector (x along pattern X, z along pattern Z) in the world's axes.</summary>
    private static Vector3 Turned(double x, double y, double z, double angle)
    {
        if (angle == 0) return new Vector3((float)x, (float)y, (float)z);
        var (tx, tz) = Terrain.Earth.PatternSpace.Turn(x, z, angle);
        return new Vector3((float)tx, (float)y, (float)tz);
    }

    // ---- the shader ------------------------------------------------------------------------

    private static readonly StringName[] WaveGlobals =
        { "water_wave_0", "water_wave_1", "water_wave_2", "water_wave_3", "water_wave_4", "water_wave_5" };
    private static readonly StringName AmpA = "water_amp_a", AmpB = "water_amp_b", TimeGlobal = "water_time";

    /// <summary>
    /// Writes the wave constants and the amplitudes of the current sea state to the shader globals
    /// (<c>shaders/common/waves.gdshaderinc</c>). At boot and on every sea-state change; the time is
    /// pushed each frame by <see cref="PushTime"/>.
    /// </summary>
    public static void PushGlobals()
    {
        for (int i = 0; i < WaveSpectrum.Count; i++)
        {
            var w = WaveSpectrum.Waves[i];
            RenderingServer.GlobalShaderParameterSet(WaveGlobals[i],
                new Vector4((float)w.Kx, (float)w.Kz, (float)w.Omega, w.Phase));
        }
        RenderingServer.GlobalShaderParameterSet(AmpA, new Vector4(Amp[0], Amp[1], Amp[2], Amp[3]));
        RenderingServer.GlobalShaderParameterSet(AmpB, new Vector4(Amp[4], Amp[5], WaveSpectrum.Chop, 0f));
    }

    /// <summary>The wave clock to the shader; once a frame (<c>World/WaterSurface</c>).</summary>
    public static void PushTime(double t) => RenderingServer.GlobalShaderParameterSet(TimeGlobal, (float)t);
}
