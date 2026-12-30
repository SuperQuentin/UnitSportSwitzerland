using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace UnitSport.Core;

/// <summary>The world the game stands on (<see cref="GameSettings.Frame"/>): flat LV95 tiles or cube leaves.</summary>
public enum WorldFrame
{
    Flat,
    Earth,
}

/// <summary>How finely the inner LOD rings and their roads/buildings are drawn.</summary>
/// <summary>How much the client streams (#63): Low data keeps fine tiles to the nearest rings.</summary>
public enum DataPreset
{
    Standard = 0,
    Low = 1,
}

public enum DetailPreset
{
    Low = 0,
    Medium = 1,
    High = 2,
    /// <summary>
    /// Under Low: what a standalone headset's GPU affords (#1112), on every device since #1216 (lighter shaders, one
    /// shadow cascade, sparse far trees, the coarse horizon; <see cref="GameSettings.Lean"/>).
    /// </summary>
    VeryLow = 3,
}

/// <summary>How the game window occupies the screen.</summary>
public enum WindowMode
{
    Windowed = 0,
    Borderless = 1,
    Fullscreen = 2,
}

/// <summary>How the main view smooths its 3D edges (#768): none, FXAA, or MSAA with 2, 4 or 8 samples.</summary>
public enum AntiAliasing
{
    Off = 0,
    Fxaa = 1,
    Msaa2x = 2,
    Msaa4x = 3,
    Msaa8x = 4,
}

/// <summary>When the hotbar is drawn on foot (#1369): the current item is always in the corner chip.</summary>
public enum HotbarMode
{
    Always = 0,
    /// <summary>Shown for a few seconds after a slot change, a holster or draw, a use or the quick wheel, then faded out.</summary>
    Fade = 1,
    Hidden = 2,
}

/// <summary>What the on-screen performance overlay shows (F3 cycles it).</summary>
public enum PerfOverlayMode
{
    Off = 0,
    Fps = 1,
    Detailed = 2,
}

/// <summary>
/// Player-tunable rendering and streaming settings, persisted to <c>user://settings.json</c>.
///
/// <para>
/// One static instance, because the things it drives — the chunk manager's ring table, every
/// world material's fog uniforms, the cameras' far plane — are themselves singletons of the
/// running world, and each subscribes to <see cref="Changed"/> rather than being handed a copy
/// at construction. Command-line overrides (<c>--rings</c>, <c>--horizon</c>, <c>--fog</c>,
/// <c>--detail</c>) apply on top of the file for one session and are never written back, so a
/// verification run cannot quietly change what the player sees next time.
/// </para>
/// </summary>
/// <summary>
/// How vehicles and running are tuned. Game is the arcade layer on top of the physics; Sim is the
/// untouched real-world model, kept because a home trainer's watts only mean anything in it.
/// </summary>
public enum RideProfile
{
    Game,
    Sim,
}

public sealed class GameSettings : RealSettings
{
    private const string File = "user://settings.json";

    public static GameSettings Current { get; private set; } = new();

    /// <summary>Raised after any live change so the world can re-apply itself.</summary>
    public static event Action? Changed;

    /// <summary>Tile rings of real terrain around each anchor (Chebyshev radius in km).</summary>
    public int RenderDistanceRings { get; set; } = 15;
    public const int MinRings = 6, MaxRings = 40;
    /// <summary>
    /// The fewest rings this device may load: 3 on a standalone headset (#1112), where every tile is a
    /// draw call a Quest 2 replays in each of its screen bins; the horizon's merged blocks cover the rest.
    /// </summary>
    public static int MinRingsHere => Platform.IsStandaloneVr ? 3 : MinRings;

    /// <summary>How far the 100 m horizon lattice is drawn, in km. 0 turns it off.</summary>
    public int HorizonKm { get; set; } = 60;
    public const int MaxHorizonKm = 150;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DetailPreset Detail { get; set; } = DetailPreset.Medium;

    /// <summary>Distance fog in the world shaders. Off by default: the horizon is the point.</summary>
    public bool Fog { get; set; }

    /// <summary>Light shafts from the sun past ridges, trees and buildings (#1479, World/SunDisc): a screen pass, off by default on phones and standalone headsets.</summary>
    public bool SunRays { get; set; } = !Platform.IsMobile;

    /// <summary>The preset for this machine's graphics card; High, the defaults, where there is none (headless).</summary>
    public static GraphicsPreset SuggestedPreset()
    {
        if (DisplayServer.GetName() == "headless") return GraphicsPreset.High;
        if (Platform.IsMobile) return GraphicsPreset.Low;
        return GraphicsPresets.For(RenderingServer.GetVideoAdapterName(),
            RenderingServer.GetVideoAdapterType() == RenderingDevice.DeviceType.DiscreteGpu);
    }

    /// <summary>The suggested preset's options, unless one was chosen already. The style is never touched.</summary>
    private void GiveSuggestedPreset()
    {
        if (Real != GraphicsPresets.Defaults) return;
        var preset = SuggestedPreset();
        Real = GraphicsPresets.Options(preset)!;
        GD.Print($"[settings] realistic styles: {preset} for {RenderingServer.GetVideoAdapterName()}");
    }

    /// <summary>
    /// The menus' look (#1135, <see cref="Ui.Skins.MenuSkin"/>): "auto" (the day skin by day, the night skin by night)
    /// or a skin's id (a file in <c>assets/skins/</c> or <c>user://skins/</c>).
    /// </summary>
    public string MenuSkin { get; set; } = Ui.Skins.MenuSkin.SportId;
    public string MenuSkinDay { get; set; } = Ui.Skins.MenuSkin.DayDefault;
    public string MenuSkinNight { get; set; } = Ui.Skins.MenuSkin.NightDefault;

    // ---- the adventure's navigation (#1226, docs/notes/adventure/compass.md, guide.md, travel.md) ----
    /// <summary>The free-roam compass strip at the top of the screen.</summary>
    public bool AdventureCompass { get; set; } = true;

    /// <summary>Versteckis (#1268): the blind seeker hears the count, a tick a second.</summary>
    public bool VersteckisCounting { get; set; } = true;
    /// <summary>The guiding gust: 0 on demand (N), 1 always while a target is tracked, 2 arrow only, 3 off.</summary>
    public int GuideWind { get; set; }
    /// <summary>The guide as a high-contrast arrow on the ground instead of leaves (accessibility).</summary>
    public bool GuideHighContrast { get; set; }
    /// <summary>Offline: travel only through the unlocked network (no free jumps), as on a network server.</summary>
    public bool AdventureTravelNetwork { get; set; }
    // ---- playing together (#1266, docs/notes/adventure/together.md) ----
    /// <summary>The "Together ×n" chip beside the stamina ring while friends are near.</summary>
    public bool TogetherChip { get; set; } = true;
    /// <summary>The fondue panel's figure-eight guide (the faint lemniscate behind your stirring trace).</summary>
    public bool StirGuide { get; set; } = true;
    /// <summary>Hidden crevasses on glacier cover: a snow bridge may break under an unroped player.</summary>
    public bool Crevasses { get; set; } = true;
    // ---- alcohol (#1271, docs/notes/adventure/alcohol.md) ----
    /// <summary>Offline: <c>0</c> off, <c>1</c> mild, <c>2</c> real (the default). A server's <c>--alcohol</c> decides online.</summary>
    public int AlcoholMode { get; set; } = 2;
    /// <summary>Comfort: the view sway and edge blur while drunk (the input lag stays); VR never sways.</summary>
    public bool AlcoholViewEffects { get; set; } = true;

    /// <summary>No hover tilts, pops or ambient animation in the menus (#1135): plain fades only.</summary>
    public bool ReduceMotion { get; set; }

    /// <summary>The best concert pogo combo, kept between sessions (#2501): a new best plays a special move (<c>concert/sing-along</c>).</summary>
    public int PogoBest { get; set; }

    /// <summary>Keeps a new best pogo combo: written alone into the file (a command-line run's other values stay out), never in a test run (#1411).</summary>
    public static void SavePogoBest(int best)
    {
        Current.PogoBest = best;
        if (!TestRun) SaveOnly(nameof(PogoBest), System.Text.Json.Nodes.JsonValue.Create(best)!);
    }

    /// <summary>
    /// Generate the terrain there is no data for, blended into the real tiles beside it
    /// (<see cref="Terrain.FallbackChunkSource"/>). Off leaves void past the real region; offline on a
    /// copy with no terrain it generates anyway, the only ground there is (#1002).
    /// </summary>
    public bool GeneratedFill { get; set; } = true;

    /// <summary>
    /// The world the game stands on (#1510, G2 C1): the cube leaves in true Earth positions, the default since G2 D2
    /// (#1726), or the flat LV95 tiles. <c>--frame earth|flat</c> on the command line only: flat is D2's hidden rollback
    /// until D3 deletes it, so it is never saved (a settings file from before the flip said <c>"frame": "Flat"</c>, the
    /// old default, and must not keep a player on it).
    /// </summary>
    [JsonIgnore]
    public WorldFrame Frame { get; set; } = WorldFrame.Earth;

    /// <summary>Tile builds allowed in flight at once; 0 picks by whether a server is involved.</summary>
    public int MaxConcurrentBuilds { get; set; }
    public const int MaxBuildsCap = 32;

    /// <summary>Main-thread milliseconds per frame spent turning built tiles into Godot meshes.</summary>
    public double CommitBudgetMs { get; set; } = 4;

    /// <summary>
    /// Viewport 3D scale, the biggest single fidelity/performance knob: the 3D is drawn at this
    /// fraction of the window's real pixels (<c>stretch/mode = "canvas_items"</c>), so 1 is native
    /// and above 1 supersamples; in PS1, a fraction of the UI canvas instead, so its low resolution
    /// holds on any screen (<see cref="DisplaySettings.EffectiveScale"/>). The UI lays out at a fixed
    /// <see cref="BaseWidth"/>x<see cref="BaseHeight"/> content scale and is untouched by it.
    /// </summary>
    public float RenderScale { get; set; } = 0.75f;
    public const int BaseWidth = 1152, BaseHeight = 648;
    public const float MinRenderScale = 0.25f, MaxRenderScale = 2f;

    public bool VSync { get; set; } = true;

    /// <summary>
    /// The main view's anti-aliasing in Cartoon and Realistic (#768); PS1 keeps its jagged
    /// low-resolution edges, which are its look (<see cref="DisplaySettings"/>). FXAA by default:
    /// MSAA shades a pixel for any triangle covering one of its samples, with the vertex colours
    /// extrapolated past the triangle (shaders have no centroid interpolation here), and the
    /// distant ground's sub-pixel triangles then sparkle along the horizon.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AntiAliasing AntiAliasing { get; set; } = AntiAliasing.Fxaa;

    /// <summary>
    /// The width of the concert screens' camera feed (IMAG, #996), 16:9: 256, 512 or 1024. Each is
    /// another render of the bowl; the size costs less than the render itself.
    /// </summary>
    public int ConcertScreenWidth { get; set; } = 512;

    /// <summary>The video mixer effects on the concert screens' camera picture (#2597): 0 off, 1 gentle only, 2 all (<c>Concert.ScreenFxLevel</c>).</summary>
    public int ConcertScreenFx { get; set; } = 2;

    /// <summary>
    /// How sharp a cinema hall's video is decoded on this machine (#1319, <see cref="Interiors.CinemaVideo.DecodeSize"/>):
    /// 480p, 720p or 1080p sources. Only what this machine decodes itself; through the server it stays the relay's.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Interiors.CinemaVideo.Quality CinemaVideo { get; set; } = Interiors.CinemaVideo.Quality.Medium;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PerfOverlayMode PerfOverlay { get; set; } = PerfOverlayMode.Off;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public WindowMode WindowMode { get; set; } = WindowMode.Windowed;

    // --- controls ---
    /// <summary>Right-stick look speed multiplier; 1 turns at <see cref="PlayerInput.StickTurnRate"/>.</summary>
    public float StickSensitivity { get; set; } = 1f;
    /// <summary>Data (#63, every platform): Standard, or Low data (fewer full tiles fetched).</summary>
    public DataPreset Data { get; set; } = DataPreset.Standard;
    /// <summary>Low data whenever the phone's data saver is on (Android; ignored elsewhere).</summary>
    public bool AutoLowData { get; set; } = true;
    /// <summary>Ask before joining a server over a metered connection (cellular, a hotspot).</summary>
    public bool WarnMetered { get; set; } = true;
    /// <summary>Cap on the downloaded-tile cache on disk, GB (oldest evicted first).</summary>
    public float CacheGb { get; set; } = 2f;

    /// <summary>Android's data saver, as last read (<see cref="DataWatch"/>); never saved.</summary>
    [JsonIgnore]
    public static bool DataSaverOn { get; set; }

    /// <summary>Whether the client streams as Low data now: chosen, or the data saver with auto on.</summary>
    [JsonIgnore]
    public bool LowDataActive => Data == DataPreset.Low || AutoLowData && DataSaverOn;

    /// <summary>The detail preset in use: the headset's own in VR (<see cref="VrDetail"/>), at most Low on low data.</summary>
    public DetailPreset EffectiveDetail
    {
        get
        {
            var preset = XR.XrSession.Active ? VrDetail : Detail;
            return LowDataActive && preset != DetailPreset.VeryLow ? DetailPreset.Low : preset;
        }
    }

    /// <summary>
    /// Very low in use (#1216): the cuts a Quest 2 needed (#1112), on any device that picks it. The lighter
    /// shader variants, one shadow cascade, the 200 m horizon lattice.
    /// </summary>
    public static bool Lean => Current.EffectiveDetail == DetailPreset.VeryLow;

    /// <summary>
    /// Low or Very low in use (#1216): the cheaper half, unseen at a glance. Two shadow cascades, decorations and
    /// parked cars drawn nearer, herds and birds posed less often.
    /// </summary>
    public static bool Cheap => Current.EffectiveDetail is DetailPreset.Low or DetailPreset.VeryLow;

    /// <summary>Low data's render distance cap, in rings: past it the horizon draws the land.</summary>
    public const int LowDataRings = 5;

    /// <summary>Touch look (#63): camera turn per pixel of drag, as a multiple of the mouse's.</summary>
    public float TouchLookSpeed { get; set; } = 1.5f;

    /// <summary>The phone's on-screen controls (#1043): size, 0.75..1.2 of their millimetres.</summary>
    public float TouchScale { get; set; } = 1f;
    /// <summary>How solid the on-screen controls are at rest, 0.2..1; a pressed one is always solid.</summary>
    public float TouchOpacity { get; set; } = 0.45f;
    /// <summary>The stick on the right, the buttons on the left.</summary>
    public bool TouchLeftHanded { get; set; }
    /// <summary>Pushing the stick past its ring runs; off, a Run button does.</summary>
    public bool TouchRunPastRing { get; set; } = true;
    /// <summary>A short tap on the world uses the item in hand, instead of a Use button.</summary>
    public bool TouchTapToUse { get; set; }
    /// <summary>Actions pinned from the More sheet, as "Mode:action" (two a mode at most).</summary>
    public List<string> TouchPins { get; set; } = new();
    /// <summary>
    /// The touch layout editor's moves, sizes and hidden controls (#1048), by
    /// <see cref="TouchLayout.ModeKey"/> or <see cref="TouchLayout.SharedKey"/>.
    /// </summary>
    public Dictionary<string, TouchOverride> TouchOverrides { get; set; } = new();

    public bool InvertY { get; set; }

    /// <summary>Free fly moves on the ground plane, Space / Shift for height, like Minecraft (#1002); off, forward follows the look.</summary>
    public bool LevelFlight { get; set; } = true;

    /// <summary>Creative flight (#1002) passes through the ground, walls and roofs instead of bumping into them.</summary>
    public bool CreativeNoclip { get; set; }

    /// <summary>Stick travel ignored around centre. Worn pads drift, so it is a setting.</summary>
    public float StickDeadzone { get; set; } = 0.18f;

    /// <summary>Controller rumble on landings, impacts and speed.</summary>
    public bool Vibration { get; set; } = true;

    /// <summary>Steering wheel, pedals and their bindings (<see cref="SteeringWheel"/>).</summary>
    public WheelSettings Wheel { get; set; } = new();

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RideProfile RideProfile { get; set; } = RideProfile.Game;
    /// <summary>
    /// The rider's weight in kit, kg (#1124): with the bike's, the mass the Simulation road bike's
    /// watts have to move, so a home-trainer rider's real weight sets their speed up a climb. The
    /// default keeps the reference rider (82 kg with the bike and bottles).
    /// </summary>
    public float RiderMass { get; set; } = 72.5f;
    /// <summary>
    /// The rider's critical power, W (#1124): what they hold for about an hour (FTP is ~95% of it).
    /// Above it the Simulation road bike's keys and pad drain a 20 kJ reserve; empty, the rider is held to it.
    /// </summary>
    public float RiderCriticalPower { get; set; } = 240f;
    /// <summary>Cars' tyres wear with the sliding they do and lose grip (off by default).</summary>
    public bool TyreWear { get; set; }
    /// <summary>Cars' brakes heat up and fade, and their pads wear (off by default).</summary>
    public bool BrakeWear { get; set; }
    /// <summary>
    /// E from outside a parked walkable vehicle (a bus, a coach, the steamer: anything with decks)
    /// boards it and puts you at its wheel (on, the default, #384). Off: E does nothing there; you walk
    /// aboard by a door, a gangway or a ladder and take the wheel from inside. Other vehicles keep E.
    /// </summary>
    public bool BoardWalkableFromOutside { get; set; } = true;
    /// <summary>
    /// How airliners fly (#414, #415): Arcade (protections on every type, wings level when the stick is
    /// let go, ready to taxi) or Light sim (engine start, autopilot, trim, fuel; conventional types can stall).
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Player.AirlinerHandling Airliner { get; set; } = Player.AirlinerHandling.Arcade;
    /// <summary>How trucks and buses are shifted (#70): automatic, sequential, with the clutch, H-pattern.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Player.HeavyShift HeavyGearbox { get; set; } = Player.HeavyShift.Automatic;
    /// <summary>How cars are shifted (#290): automatic, sequential (auto clutch), or manual with the clutch pedal.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Player.CarGearbox CarGearbox { get; set; } = Player.CarGearbox.Automatic;

    // --- world ---
    /// <summary>Real minutes for a whole day; 0 stops the clock at <see cref="StartHour"/>.</summary>
    public float DayLengthMinutes { get; set; } = 24f;
    public float StartHour { get; set; } = 10f;

    /// <summary>Which clock the airports' flights follow (#2581): the real one, or the sky's hour. A server's holds for its players.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Airports.Flights.FlightClockMode FlightClock { get; set; } = Airports.Flights.FlightClockMode.Real;

    /// <summary>Lifts keep opening hours, and wind slows or closes them (#3383): offline, and on a server hosted from the menu.</summary>
    public bool LiftHours { get; set; }
    public bool LiftWeather { get; set; }

    /// <summary>Cars around the player in daytime (about half at night); 0 turns traffic off.</summary>
    public int TrafficCars { get; set; } = 35;
    public bool Trains { get; set; } = true;

    /// <summary>
    /// The traffic modes beyond cars and trains (#1060, tracking #1058): walkers (#1033) and riders (#1056) around the player in
    /// daytime (fewer at night), trams on the street tracks (#1057); a mode's row shows in the settings once it lands (
    /// <see cref="World.Traffic.WalkersReady"/>, <see cref="World.Traffic.RidersReady"/>, <see cref="World.Traffic.TramsReady"/>);
    /// <c>--walkers N</c>, <c>--bikes N</c>, <c>--trams N</c> for one run.
    /// <para>
    /// Walkers (#2253, street life S2): people on by default since they are skinned figures; the number is a city centre's at
    /// its busiest hour, the place and the hour thin it (<see cref="World.WalkerPlaces"/>): a village has a handful, open
    /// country none. A file saved while they were off by default (0) is given the default once (<see cref="WalkersPeople"/>).
    /// </para>
    /// </summary>
    public int TrafficWalkers { get; set; } = DefaultWalkers;

    /// <summary>The walkers' default (#2253): measured in a dense centre (the PR's frame times).</summary>
    public const int DefaultWalkers = 120;

    /// <summary>
    /// Marks a file saved since walkers became people (#2253): one without it that says 0 walkers had them off by the old
    /// default, not by choice, and is read as <see cref="DefaultWalkers"/> once; a 0 chosen since is kept.
    /// </summary>
    public bool WalkersPeople { get; set; } = true;
    /// <summary>Riders (#1056): 30 by day, like a town's cyclists around the cars' 35.</summary>
    public int TrafficRiders { get; set; } = 30;
    public int Trams { get; set; }

    /// <summary>
    /// Per occasion id: follow the calendar, hide its look, or force it (<see cref="Occasions.OccasionManager"/>).
    /// Absent means Auto.
    /// </summary>
    public Dictionary<string, UnitSport.Occasions.OccasionPreference> OccasionPreferences { get; set; } = new();

    // --- feel ---
    /// <summary>Everything the game plays, 0..1 — the Master bus (see <see cref="Audio.SfxBus.ApplyVolumes"/>).</summary>
    public float MasterVolume { get; set; } = 0.5f;
    /// <summary>Sound effects volume, 0..1 — the Sfx bus. Sliders are perceptual, not linear.</summary>
    public float SfxVolume { get; set; } = 0.5f;
    /// <summary>Ambience volume, 0..1.</summary>
    public float AmbienceVolume { get; set; } = 0.7f;
    /// <summary>Music volume, 0..1 — the Music bus: radios, car stereos, live stations (#261).</summary>
    public float MusicVolume { get; set; } = 0.7f;
    /// <summary>My concert volume, 0..1 — the Concert bus (the PA, under Music), this player's own (#2127, the desk's Music tab).</summary>
    public float ConcertVolume { get; set; } = 1f;

    /// <summary>Which sound chip the engines are rendered as (<see cref="Audio.EngineSynth"/>).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Audio.EngineVoice EngineVoice { get; set; } = Audio.EngineVoice.Ps1;

    /// <summary>How the world looks (<see cref="Styles.StyleKit"/>). Client-only, never replicated.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Styles.VisualStyle VisualStyle { get; set; } = Styles.StyleKit.Default;

    /// <summary>Realistic+ picked but not yet kept, and the style to go back to (#2940, <see cref="Styles.TrialRun"/>); null: nothing on trial.</summary>
    public Styles.StyleTrial? StyleTrial { get; set; }

    /// <summary>
    /// The file has been through the move to Cartoon as the default (#849). Before it, every file
    /// saved PS1 whether the player chose it or not, so a file without this flag that says PS1
    /// is read as Cartoon once; a PS1 picked since is kept.
    /// </summary>
    public bool CartoonDefault { get; set; } = true;

    /// <summary>Camera shake strength, 0 (off) .. 1.</summary>
    public float ScreenShake { get; set; } = 1f;

    /// <summary>The sword's impact frame (#1371): a brief flash with speed lines on a finisher's or a full charge's hit. Off for photosensitivity.</summary>
    public bool ImpactFrames { get; set; } = true;

    /// <summary>Radial streaks at the screen edge at speed.</summary>
    public bool SpeedLines { get; set; } = true;

    /// <summary>The gliders' variometer: a beep that rises with the climb, a low tone in sink (#1225, <see cref="Audio.Variometer"/>).</summary>
    public bool Variometer { get; set; } = true;

    /// <summary>
    /// Radios, stereos and speakers muffled by what stands between them and the ears, found by rays
    /// (<see cref="Audio.Hearing"/>). Off: heard as in the open, no rays cast (#1281).
    /// </summary>
    public bool SoundOcclusion { get; set; } = true;

    /// <summary>First person: a small window shows your own faces, emotes and dances (#2495, <see cref="Player.FaceMirror"/>).</summary>
    public bool FaceMirror { get; set; } = true;

    /// <summary>A comic speech bubble over a player who talks in the chat near you (#862, <see cref="Ui.Bubbles.ChatBubbles"/>).</summary>
    public bool ChatBubbles { get; set; } = true;

    /// <summary>Chat text scale, 0.8 to 1.6; lines already on screen keep the size they were drawn at.</summary>
    public float ChatFontScale { get; set; } = 1f;

    /// <summary>How opaque the open chat panel's glass is, 0.2 (see-through) to 1 (solid).</summary>
    public float ChatOpacity { get; set; } = 0.72f;

    /// <summary>A dim time before each scrollback line, so a conversation can be followed later.</summary>
    public bool ChatTimestamps { get; set; } = true;

    /// <summary>Show "X joined" / "X left" in the chat; the rest of the world's news stays either way.</summary>
    public bool ChatShowJoins { get; set; } = true;

    /// <summary>Paint <c>@YourName</c> in amber in the chat.</summary>
    public bool ChatMentions { get; set; } = true;

    /// <summary>
    /// Players whose chat and speech bubbles are hidden on this screen (<c>/ignore</c>, saved with the
    /// settings). A local preference: the server is never told, and nobody else's view changes.
    /// </summary>
    public List<string> ChatIgnore { get; set; } = new();

    /// <summary>Over-the-shoulder view on foot and a chase view mounted; V / R3 toggles it in game.</summary>
    public bool ThirdPerson { get; set; } = true;

    /// <summary>The hotbar on foot (#1369). Touch controls keep it always, their taps need it.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public HotbarMode Hotbar { get; set; } = HotbarMode.Fade;

    /// <summary>The item in hand is put away after a few idle seconds (#1369, <see cref="Items.ItemController.AutoHolsterSeconds"/>).</summary>
    public bool AutoHolster { get; set; } = true;

    /// <summary>A gun's sights drift lightly and a gun new to the player is out of adjustment; off is every gun always centred, the clicks neither used nor changed and kept for when it is on again (#2498, "Sight drift: light / off").</summary>
    public bool SightDrift { get; set; } = true;

    /// <summary>The on-foot camera over the left shoulder instead of the right; <c>swap_shoulder</c> flips it in game (#460).</summary>
    public bool LeftShoulder { get; set; }

    /// <summary>
    /// Draw the pigeon tail first, the way it flew before the fix: the bird keeps the half turn
    /// <see cref="Player.Pigeon.BuildVisual"/> used to give a mesh that already faced the right way.
    /// Off by default. Client-only and never replicated, like <see cref="VisualStyle"/>: it decides
    /// how the birds on this screen are drawn — your own and everyone else's — never how they fly.
    /// </summary>
    public bool TailFirstPigeon { get; set; }

    /// <summary>
    /// Ride a snowboard goofy, right foot forward (#922); off is regular. The owner's choice, sent to
    /// the other peers in <c>FootPlayer.TuningBits</c> so they draw the rider facing the same way.
    /// </summary>
    public bool Goofy { get; set; }

    // --- network ---
    /// <summary>List the dedicated servers found on the LAN over mDNS in the main menu (<see cref="Net.LanDiscovery"/>).</summary>
    public bool LanDiscovery { get; set; } = true;

    /// <summary>
    /// Minutes of everyone's movement the replay buffer keeps for the movie studio (#638), 0 = off.
    /// About 1.4 MB a minute per player in view.
    /// </summary>
    public int ReplayMinutes { get; set; } = 5;

    /// <summary>
    /// The language model behind the talking NPCs (#2344, docs/notes/npc/model-connection.md): <c>server</c> (the game server's own),
    /// <c>off</c> (the written lines), <c>local</c> (a llama-server this game starts, the two paths below) or an http(s) URL of an
    /// OpenAI-compatible server, for tests. <c>--npc-model</c> sets it for one run.
    /// </summary>
    public string NpcModel { get; set; } = "server";
    /// <summary>The model's name in the requests: llama.cpp ignores it, Ollama and vLLM pick by it.</summary>
    public string NpcModelName { get; set; } = "gemma-4-e4b-it";
    /// <summary><c>local</c>: the player's own llama-server program. Empty = the copy shipped in <c>bin/llama</c>, if any (#2377).</summary>
    public string NpcLlamaServer { get; set; } = "";
    /// <summary><c>local</c>: the model it loads, a .gguf file.</summary>
    public string NpcModelFile { get; set; } = "";

    /// <summary>The server last joined from the menu, so the field is not reset to localhost every launch.</summary>
    public string LastHost { get; set; } = "127.0.0.1";

    /// <summary>
    /// The name asked for when joining a server, set the first time the Multiplayer screen opens.
    /// Empty until then; <c>--name</c> overrides it for one run without saving.
    /// </summary>
    public string PlayerName { get; set; } = "";

    /// <summary>
    /// The first-run welcome (#1131, <see cref="Ui.WelcomeScreen"/>) was finished or skipped. True by default, so a
    /// settings file from before the welcome never shows it; <see cref="Load"/> sets it false when there is no file
    /// yet (a fresh install), and the welcome saves false as it opens, so quitting half-way shows it again.
    /// </summary>
    public bool FirstRunDone { get; set; } = true;

    /// <summary>
    /// The first-run tutorial (#517, <see cref="Tutorial"/>) was finished or skipped. Off until
    /// then; Settings › Gameplay turns it off again to replay it.
    /// </summary>
    public bool TutorialDone { get; set; }

    /// <summary>The newest build whose "What's new" (#1413) the player has seen; empty on a first install.</summary>
    public string LastSeenVersion { get; set; } = "";

    /// <summary>
    /// The rides whose mini tutorial (#517, <see cref="VehicleIntroCard"/>) was done, by
    /// <see cref="VehicleIntroKind"/> name. Cleared with <see cref="TutorialDone"/> by "Play again".
    /// </summary>
    public List<string> VehicleIntrosSeen { get; set; } = new();

    /// <summary>
    /// The player's birthday (#1423, <see cref="Occasions.Birthdays.MyBirthday"/>), from the Account page: day and month (0 = not
    /// entered) and the year, 0 when not given (it only shows the age in the chat). Signed in, the account's copy wins
    /// (<c>Nakama</c> storage <c>profile/birthday</c>); this is the offline copy.
    /// </summary>
    public int BirthdayDay { get; set; }
    public int BirthdayMonth { get; set; }
    public int BirthdayYear { get; set; }

    /// <summary>Other players may see it is this player's birthday (#1423): the chat line, the wishes. Off by default.</summary>
    public bool BirthdayPublic { get; set; }

    /// <summary>A party hat on the birthday when the head slot is empty (#1423). On by default; off takes it off.</summary>
    public bool BirthdayHat { get; set; } = true;

    /// <summary>The year the last birthday gift was given (#1423): one a year, whatever the date is changed to.</summary>
    public int BirthdayGiftYear { get; set; }

    /// <summary>
    /// The player's figure (#394): <see cref="Avatar.Appearance.Pack"/>ed, 0 until one is chosen in
    /// the Character menu (#806; till then the figure comes from the player's network id).
    /// Saved alone with <see cref="SaveOnly"/>; <c>ClientWorld.PublishAppearance</c> puts it on the player.
    /// </summary>
    public int AppearanceBits { get; set; }

    /// <summary>
    /// The fursuit worn over the figure (#2178): <c>Fursuit.Encode</c>, empty = none. Saved alone with <see cref="SaveOnly"/> from the Character
    /// menu's Fursuit page; <c>ClientWorld.PublishAppearance</c> puts it on the player. <c>--fursuit &lt;preset|code&gt;</c> sets it for one run.
    /// </summary>
    public string FursuitCode { get; set; } = "";

    /// <summary>
    /// The file's layout (#1503, G2 A2b): 2 keeps places as Earth positions (<see cref="GlobalPosJson"/>); a file
    /// without it had LV95 <c>lastLandingE</c>/<c>N</c> and <c>hostSpawnE</c>/<c>N</c>, which <see cref="EarthSaves.Settings"/>
    /// converts on the first load.
    /// </summary>
    public int Version { get; set; } = EarthSaves.Current;

    /// <summary>
    /// Where the player landed last (#515), on the ground, so the map screen opens on it instead of
    /// sending everyone back to Riddes every session. None until a world has been entered.
    /// </summary>
    public GlobalPos? LastLanding { get; set; }

    /// <summary>
    /// Hosting from the menu (#799): where players start on this machine's server, on the ground (none:
    /// Riddes), and whether they may teleport. Remembered for the next game hosted.
    /// </summary>
    public GlobalPos? HostSpawn { get; set; }
    public bool HostTeleport { get; set; } = true;

    /// <summary>The world last picked on Play solo and in the Host dialog (#999, a <see cref="WorldChoice"/> id).</summary>
    public string SoloWorld { get; set; } = WorldChoice.OpenId;
    public string HostWorld { get; set; } = WorldChoice.OpenId;

    /// <summary>GPX files replayed recently, newest first (the Play solo track picker lists them).</summary>
    public List<string> RecentGpx { get; set; } = new();

    /// <summary>
    /// Play in a VR headset (#186, OpenXR, a Quest over Link). OpenXR only starts with the engine,
    /// so turning this on or off relaunches the game (<see cref="XR.XrSession.Relaunch"/>), and a
    /// launch from the title with it on relaunches itself into VR.
    /// </summary>
    public bool VrMode { get; set; }

    /// <summary>What the monitor shows while in VR (<see cref="XR.XrMonitor"/>); F8 cycles it.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public XR.MonitorView VrMonitor { get; set; } = XR.MonitorView.FirstPerson;

    // --- the headset's picture (#244): what a streamed headset (Air Link) needs ---
    /// <summary>
    /// Headset MSAA samples: 0, 2, 4 or 8. Aliased edges shimmer, and shimmer is what the Link
    /// video encoder turns into blocks.
    /// </summary>
    public int VrMsaa { get; set; } = 4;
    /// <summary>The headset's 3D resolution, relative to the eye size the runtime asks for.</summary>
    public float VrRenderScale { get; set; } = 1f;
    /// <summary>
    /// A standalone headset's dynamic resolution never goes under this share of its eye buffers'
    /// width and height (#1112, XR/XrDynamicResolution).
    /// </summary>
    public float VrResolutionFloor { get; set; } = 0.75f;
    public const float MinVrResolutionFloor = 0.5f;
    public const float MinVrRenderScale = 0.5f, MaxVrRenderScale = 1.5f;
    /// <summary>Foveated rendering: coarser shading towards the edge of each eye (variable rate shading).</summary>
    public bool VrFoveation { get; set; } = true;
    /// <summary>
    /// A standalone headset's Application SpaceWarp (#1112): the game renders every other frame and the headset makes
    /// the one between from the motion it is given, so a frame has twice the time (XR/XrSession.ApplySpaceWarp).
    /// Off, and only <c>--spacewarp on</c>: on a Quest 2 a black patch flashed in the left eye, and the made frames felt
    /// less smooth than the headset's own reprojection of a slower game.
    /// </summary>
    public bool VrSpaceWarp { get; set; }
    /// <summary>
    /// The headset's refresh rate, Hz: 60, 72, 80, 90 or 120 (the nearest the runtime offers). Physics
    /// ticks at it in VR, so every frame moves the view once. 72 by default: a Quest 2 over Air
    /// Link holds 72 far more often than 90, and each frame gets more of the stream's bitrate (#1036);
    /// on its own GPU (#1112) 72 is its budget too, and 60 the fallback for a scene it cannot hold.
    /// </summary>
    public int VrRefreshHz { get; set; } = 72;
    /// <summary>The rates Settings offers: 60 only on a standalone headset (Link offers none under 72).</summary>
    public static readonly int[] VrRefreshRates = Platform.IsStandaloneVr ? new[] { 60, 72, 80, 90, 120 } : new[] { 72, 80, 90, 120 };
    /// <summary>
    /// The terrain's detail preset in the headset, in place of <see cref="Detail"/>. Low by default:
    /// a headset is held back by triangles (it draws the scene for each eye), and Medium has
    /// three times Low's around the player (#1036).
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DetailPreset VrDetail { get; set; } = DetailPreset.Low;
    /// <summary>The cinema's video in the headset (#1319): the screen fills much more of the view there.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Interiors.CinemaVideo.Quality VrCinemaVideo { get; set; } = Interiors.CinemaVideo.Quality.High;
    /// <summary>
    /// The playing hall's screen as a compositor layer of its own in the headset (#1319, <c>InteriorNode.CinemaLayer</c>):
    /// sampled at the headset's resolution, never resampled into the eye picture first.
    /// </summary>
    public bool VrCinemaLayer { get; set; } = true;

    // --- VR comfort (#439) ---
    /// <summary>The right stick's turn on foot: a snap of 15, 30 or 45 degrees, or 0 for a smooth turn.</summary>
    public int VrSnapDegrees { get; set; } = 30;
    /// <summary>On foot the left stick aims a teleport arc instead of walking.</summary>
    public bool VrTeleport { get; set; }
    /// <summary>How much the view narrows while the world moves under you: 0 off, 1 full.</summary>
    public float VrVignette { get; set; } = 1f;
    /// <summary>The hands swapped: the right controller moves and the left one uses and turns.</summary>
    public bool VrLeftHanded { get; set; }

    // --- cockpit: first person at the wheel of a car (#69) ---
    /// <summary>Your own arms and legs at the wheel. V cycles chase → cockpit with them → cockpit without.</summary>
    public bool CockpitBody { get; set; } = true;
    /// <summary>Working rear-view and door mirrors: each a small extra render of the world.</summary>
    public bool CockpitMirrors { get; set; } = true;
    /// <summary>Speed, gear and rpm on the HUD in the cockpit too; off, the dashboard shows them.</summary>
    public bool CockpitHud { get; set; }
    /// <summary>Vertical field of view from the driver's seat, degrees.</summary>
    public float CockpitFov { get; set; } = 70f;
    /// <summary>The eye moved up (+) or down, and forward (+) or back, from where the seat puts it, m.</summary>
    public float SeatHeight { get; set; }
    public float SeatForward { get; set; }
    /// <summary>The head sways with the car's accelerations: back under power, forward braking, out in a bend.</summary>
    public bool CockpitHeadMotion { get; set; } = true;

    /// <summary>Window size when windowed; 0 leaves whatever size the window already has.</summary>
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    /// <summary>Camera far plane that keeps the whole horizon in view, with room to spare.</summary>
    [JsonIgnore]
    public float CameraFar => Math.Max(20_000f, (HorizonKm + 10) * 1000f);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Reads the file (if any), then the command line. Call once at boot.</summary>
    public static void Load()
    {
        // a test run (#1411): the fixed profile, never the machine's file, then the check's own flags
        if (TestRun)
        {
            var test = TestProfile();
            test.Clamp();
            test.ApplyCommandLine(CmdArgs.All);
            // the engine's own --resolution WxH (before "--") sizes the test window: a 1600x900 shot run (#2238);
            // without it the profile's 640x360 holds
            if (EngineResolution() is var (w, h)) { test.WindowWidth = w; test.WindowHeight = h; test.Clamp(); }
            if (WantsGeneratedWorld(CmdArgs.All)) test.GeneratedFill = true;
            Current = test;
            GD.Print($"[settings] test profile: rings={test.RenderDistanceRings} horizon={test.HorizonKm}km detail={test.Detail} "
                + $"scale={test.RenderScale} aa={test.AntiAliasing} window={test.WindowWidth}x{test.WindowHeight}");
            return;
        }
        // a phone's first launch starts from its own defaults (#63); a saved file keeps what it says
        var loaded = Godot.FileAccess.FileExists(File) ? new GameSettings() : FirstRunDefaults();
        // a fresh install: the welcome (#1131) runs before the title
        if (!Godot.FileAccess.FileExists(File)) loaded.FirstRunDone = false;
        try
        {
            // a file that does not read is kept aside (#2679), and this run starts from the defaults
            if (Godot.FileAccess.FileExists(File)) JsonStore.Read(File, text =>
            {
                var root = System.Text.Json.Nodes.JsonNode.Parse(text) as System.Text.Json.Nodes.JsonObject ?? throw new JsonException("not an object");
                // a file from before G2 A2b (LV95 places): converted in place, the file itself (not this run's flags) written back (#1503)
                if (EarthSaves.Settings(root))
                {
                    try { JsonStore.Save(File, root, JsonOptions); }
                    catch (Exception e) { GD.PushWarning($"[settings] could not write {File}: {e.Message}"); }
                }
                loaded = root.Deserialize<GameSettings>(JsonOptions) ?? loaded;
                // before #261 the radios' volume lived in radio.cfg: carried over once
                if (!text.Contains("\"musicVolume\"", StringComparison.OrdinalIgnoreCase) && OldRadioVolume() is float old)
                    loaded.MusicVolume = old;
                if (!text.Contains("\"cartoonDefault\"", StringComparison.OrdinalIgnoreCase) && loaded.VisualStyle == Styles.VisualStyle.Ps1)
                    loaded.VisualStyle = Styles.StyleKit.Default;
                if (!text.Contains("\"walkersPeople\"", StringComparison.OrdinalIgnoreCase) && loaded.TrafficWalkers == 0)
                    loaded.TrafficWalkers = Platform.IsStandaloneVr ? StandaloneWalkers : Platform.IsMobile ? MobileWalkers : DefaultWalkers;
                loaded.CarryShadows(text);
                if (loaded.WantsPreset(text)) loaded.GiveSuggestedPreset();
                if (Platform.IsStandaloneVr) loaded.MigrateStandalone();
                else if (Platform.IsMobile) loaded.MigratePhone();
            });
            else if (OldRadioVolume() is float old) loaded.MusicVolume = old;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[settings] could not read {File}: {e.Message}");
        }

        loaded.Clamp();
        loaded.ApplyCommandLine(CmdArgs.All);
        // a probe that asked for the generated world gets it whatever the player's saved toggle
        // says (#666: a machine with "Generated terrain" off never loaded a near tile)
        if (WantsGeneratedWorld(CmdArgs.All)) loaded.GeneratedFill = true;
        Current = loaded;
        GD.Print($"[settings] rings={loaded.RenderDistanceRings} horizon={loaded.HorizonKm}km "
            + $"detail={loaded.Detail} fog={loaded.Fog} builds={loaded.MaxConcurrentBuilds} "
            + $"commit={loaded.CommitBudgetMs}ms scale={loaded.RenderScale} aa={loaded.AntiAliasing} vsync={loaded.VSync} "
            + $"window={loaded.WindowMode} perf={loaded.PerfOverlay}");
    }

    /// <summary>
    /// A dedicated server's settings (#2478): the code defaults and this run's command line (<c>--time</c>, <c>--traffic</c>,
    /// <c>--frame</c> ...), never the machine's <c>settings.json</c> (a player's choices, not the server's) nor the test profile
    /// (its rendering knobs mean nothing headless, and its zero walkers would change what a server's traffic runs).
    /// Before it, a server never read its command line: <c>--time 12</c> started the clock at 10:00, 24 min a day.
    /// </summary>
    public static void LoadServer()
    {
        var server = new GameSettings();
        server.Clamp();
        server.ApplyCommandLine(CmdArgs.All);
        Current = server;
        GD.Print($"[settings] server: from the command line only, start {server.StartHour.ToString("0.##", CultureInfo.InvariantCulture)} h, "
            + $"{server.DayLengthMinutes.ToString("0.#", CultureInfo.InvariantCulture)} min a day, frame={server.Frame}, traffic={server.TrafficCars}");
    }

    /// <summary>
    /// A test run (#1411): its user:// holds test_window.cfg (tools/lib/guard.sh), so it never reads or
    /// writes settings.json and plays on <see cref="TestProfile"/>, the same on every machine.
    /// </summary>
    public static bool TestRun => MouseCapture.TestWindow;

    /// <summary>
    /// The size an engine <c>--resolution WxH</c> opened the window at (#2238), null without one. The engine consumes the
    /// flag (it never reaches <see cref="OS.GetCmdlineArgs"/>), so it shows as a first window other than the project's size.
    /// </summary>
    private static (int W, int H)? EngineResolution()
    {
        if (DisplayServer.GetName() == "headless") return null;
        int Setting(string key, int fallback) => ProjectSettings.HasSetting(key) ? ProjectSettings.GetSetting(key).AsInt32() : fallback;
        int w = Setting("display/window/size/window_width_override", 0), h = Setting("display/window/size/window_height_override", 0);
        var project = (w > 0 ? w : Setting("display/window/size/viewport_width", 1152), h > 0 ? h : Setting("display/window/size/viewport_height", 648));
        var opened = DisplayServer.WindowGetSize();
        return opened.X > 0 && opened.Y > 0 && (opened.X, opened.Y) != project ? (opened.X, opened.Y) : null;
    }

    /// <summary>
    /// What every check runs on (#1411): the code defaults, fixed with the repo, at the least a world needs
    /// to stand up, so a full run leaves the machine to the person at it. Detail Low, not VeryLow: the
    /// near terrain's LOD rings stay as a player's. A check that needs more asks on its command line
    /// (--rings, --horizon, --detail, --render-scale, --aa, --mirrors ...), which <see cref="ApplyCommandLine"/> lays on top.
    /// </summary>
    public static GameSettings TestProfile() => new()
    {
        RenderDistanceRings = MinRings,
        HorizonKm = 0,
        Detail = DetailPreset.Low,
        RenderScale = 0.5f,
        AntiAliasing = AntiAliasing.Off,
        ConcertScreenWidth = 256,
        CockpitMirrors = false,
        WindowWidth = 640,
        WindowHeight = 360,
        FirstRunDone = false,   // as a fresh user:// before: the welcome stays a probe's own choice
        // a probe holds an item and waits on the other peer for longer than the 8 s holster (#1369): the
        // flag's ghost read None and A's torch went dark on B; PhoneProbe turns it on to check the holster itself
        AutoHolster = false,
        // walkers only where a check asks for them (--walkers N, #2253: on by default for players)
        TrafficWalkers = 0,
        // no check waits on, or is changed by, a model that happens to run on the machine (#2344)
        NpcModel = "off",
    };

    /// <summary>The walkers' default on a phone and on a standalone headset (#2253): a centre's handful.</summary>
    public const int MobileWalkers = 20, StandaloneWalkers = 12;

    /// <summary>
    /// A test run's process below normal priority (#1411), headless or windowed, server or client: the
    /// person at the machine is served first; its ffmpeg and yt-dlp children inherit the class.
    /// </summary>
    public static void LowerTestPriority()
    {
        if (!TestRun) return;
        try
        {
            System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            GD.Print("[settings] test run: below normal priority");
        }
        catch (Exception e) { GD.Print($"[settings] could not lower the test run's priority: {e.Message}"); }
    }

    /// <summary>
    /// The main thread above the game's own workers (#2474): a loading client's chunk, mesh and furnishing
    /// workers filled every core, and the thread that runs the frame, the network and the GC's own collections
    /// got under 50 ms of CPU in stalls of seconds (34 s of them on a London connect). Raised within the
    /// process's class, so a test run's below-normal class (#1411) still yields to the person at the machine.
    /// Ignored where the OS does not let a process raise its own threads (Linux without the capability).
    /// <c>--mainthread normal</c> leaves it at normal, for an A/B against a raised client in the same minute.
    /// </summary>
    public static void RaiseMainThread()
    {
        if (CmdArgs.Value("--mainthread", notFlag: true) == "normal") { GD.Print("[settings] main thread left at normal (--mainthread normal)"); return; }
        try { System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.AboveNormal; GD.Print("[settings] main thread above normal"); }
        catch (Exception e) { GD.Print($"[settings] could not raise the main thread: {e.Message}"); }
    }

    private static long _printedPeakMb;

    /// <summary>
    /// A test run's peak resident memory (#1702): the OS's own peak working set of this process (Windows, Linux
    /// and macOS alike), printed as it quits and, with <paramref name="whenGrown"/>, whenever it grew 64 MB since
    /// the last line (a two-client script kills its server: it never quits). <c>tools/lib/guard.sh</c> reads the
    /// log's last line so <c>tools/test.sh</c> admits the check's next run by what it really took.
    /// </summary>
    public static void PrintTestPeakMemory(bool whenGrown = false)
    {
        if (!TestRun) return;
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            long mb = self.PeakWorkingSet64 / (1024 * 1024);
            if (whenGrown && mb < _printedPeakMb + 64) return;
            _printedPeakMb = mb;
            GD.Print($"[mem] peak {mb} MB");
            // (#2813) what .NET spent compiling the game's code this launch, of all the CPU it took
            if (!whenGrown) GD.Print($"[jit] {System.Runtime.JitInfo.GetCompiledMethodCount()} methods in {System.Runtime.JitInfo.GetCompilationTime().TotalSeconds:0.0} s, "
                + $"{self.TotalProcessorTime.TotalSeconds:0.0} s of CPU in all");
        }
        catch (Exception) { }
    }

    /// <summary>
    /// What a phone starts with (#63), and what Settings → Performance → "Use phone defaults" puts
    /// back: about a third of the desktop's world in view, a low LOD table, a shorter horizon, a
    /// lower 3D resolution, less traffic and no cockpit mirrors (each one another camera).
    /// </summary>
    public void UsePhoneDefaults()
    {
        RenderDistanceRings = 8;
        HorizonKm = 25;
        Detail = DetailPreset.VeryLow;     // measured on a Mi 8 (#2171): Low's 12 M triangles held it at 8 fps
        RenderScale = PhoneRenderScale;
        PhoneDefaults = LatestPhoneDefaults;
        TrafficCars = 10;
        TrafficRiders = 8;
        TrafficWalkers = MobileWalkers;
        CockpitMirrors = false;
        CommitBudgetMs = 3;
        MaxConcurrentBuilds = 0; // auto, which ChunkManager caps on a phone
        CacheGb = 0.5f;
        if (Platform.IsStandaloneVr) UseStandaloneVrDefaults();
    }

    /// <summary>
    /// Which of a phone's defaults a saved file has had (#2171): a file saved before a default changed is given the
    /// new value once, for that setting alone and only while it still holds the old default, and keeps every other
    /// choice. 1: Very low detail (was Low) and a 0.5 render scale (was 0.6).
    /// </summary>
    public int PhoneDefaults { get; set; }
    private const int LatestPhoneDefaults = 1;
    private const float PhoneRenderScale = 0.5f;

    /// <summary>Brings a phone's saved settings up to <see cref="LatestPhoneDefaults"/>, written to the file at once.</summary>
    private void MigratePhone()
    {
        if (PhoneDefaults >= LatestPhoneDefaults) return;
        if (Detail == DetailPreset.Low) { Detail = DetailPreset.VeryLow; SaveOnly(nameof(Detail), JsonSerializer.SerializeToNode(Detail, JsonOptions)!); }
        if (Math.Abs(RenderScale - 0.6f) < 0.001f) { RenderScale = PhoneRenderScale; SaveOnly(nameof(RenderScale), RenderScale); }
        PhoneDefaults = LatestPhoneDefaults;
        SaveOnly(nameof(PhoneDefaults), PhoneDefaults);
        GD.Print($"[settings] phone defaults brought to {LatestPhoneDefaults}: detail {Detail}, render scale {RenderScale}");
    }

    /// <summary>
    /// A standalone headset's first launch (#1112, docs/notes/xr/quest-standalone.md), measured on a Quest 2:
    /// its GPU sorts every triangle into screen bins and replays every draw in each, so fewer tiles
    /// (each a draw) and fewer triangles count more than pixels; traffic is its CPU's physics.
    /// </summary>
    private void UseStandaloneVrDefaults()
    {
        StandaloneDefaults = LatestStandaloneDefaults;
        VrDetail = DetailPreset.VeryLow;   // Low's 1.5 M triangles near the player held it to 10 fps
        RenderDistanceRings = 3;           // the horizon's merged blocks beyond
        VrMsaa = 2;                        // 4x halves the screen bins' size: ~10 ms more
        TrafficCars = 6;
        TrafficRiders = 4;
        TrafficWalkers = StandaloneWalkers;
        ReplayMinutes = 1;                 // the replay holds what it saw that long (Movie/WorldRecorder): memory
    }

    /// <summary>
    /// Which of a standalone headset's defaults a saved file has had (#1112): a file saved before a default changed
    /// is given the new value once, for that setting alone, and keeps every other choice. 1: a minute of replay
    /// (the recorder's memory) and SpaceWarp off (it flashed black in one eye).
    /// </summary>
    public int StandaloneDefaults { get; set; }
    private const int LatestStandaloneDefaults = 1;

    /// <summary>Brings a headset's saved settings up to <see cref="LatestStandaloneDefaults"/>, written to the file at once.</summary>
    private void MigrateStandalone()
    {
        if (StandaloneDefaults >= LatestStandaloneDefaults) return;
        if (StandaloneDefaults < 1)
        {
            ReplayMinutes = 1;
            VrSpaceWarp = false;
            SaveOnly(nameof(ReplayMinutes), ReplayMinutes);
            SaveOnly(nameof(VrSpaceWarp), VrSpaceWarp);
        }
        StandaloneDefaults = LatestStandaloneDefaults;
        SaveOnly(nameof(StandaloneDefaults), StandaloneDefaults);
        GD.Print($"[settings] standalone defaults brought to {LatestStandaloneDefaults}: replay {ReplayMinutes} min, SpaceWarp off");
    }

    /// <summary>Writes the touch layout alone, as the editor's Done does (a command-line run's other values stay out).</summary>
    public static void SaveTouchOverrides() =>
        SaveOnly(nameof(TouchOverrides), JsonSerializer.SerializeToNode(Current.TouchOverrides, JsonOptions)!);

    public void Save()
    {
        if (TestRun) return;   // the fixed profile stays fixed (#1411)
        try
        {
            JsonStore.Save(File, this, JsonOptions);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[settings] could not write {File}: {e.Message}");
        }
    }

    /// <summary>The radio panel's volume as it was kept before the Music bus (#261), if that file is there.</summary>
    private static float? OldRadioVolume()
    {
        var cfg = new ConfigFile();
        return cfg.Load("user://radio.cfg") == Error.Ok ? Math.Clamp(cfg.GetValue("radio", "volume", 0.7f).AsSingle(), 0f, 1f) : null;
    }

    /// <summary>What a device without a settings file starts from: the phone's own defaults on a phone (#63).</summary>
    private static GameSettings FirstRunDefaults()
    {
        var s = new GameSettings();
        if (Platform.IsMobile) s.UsePhoneDefaults();
        s.GiveSuggestedPreset();
        return s;
    }

    /// <summary>
    /// Writes one setting into the file without the rest of this run's values (a command-line
    /// <c>--view</c> or <c>--traffic</c> must not become the saved choice): the radio panel's
    /// volume slider, saved as it is dragged; the tutorial's done flag.
    /// </summary>
    public static void SaveOnly(string key, System.Text.Json.Nodes.JsonNode? value)
    {
        try
        {
            System.Text.Json.Nodes.JsonObject? root = null;
            JsonStore.Read(File, json => root = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject ?? throw new JsonException("not an object"));
            // no file yet: seed it with this device's first-run values, or a phone's first SaveOnly
            // (the welcome, the tutorial) would write the desktop defaults over its own (#2171)
            root ??= System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(FirstRunDefaults(), JsonOptions)) as System.Text.Json.Nodes.JsonObject;
            if (root == null) return;
            string name = JsonOptions.PropertyNamingPolicy?.ConvertName(key) ?? key;
            foreach (var existing in root.Select(kv => kv.Key).Where(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)).ToList())
                root.Remove(existing);
            root[name] = value;
            JsonStore.Save(File, root, JsonOptions);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[settings] could not write {File}: {e.Message}");
        }
    }

    /// <summary>Something not saved changed what the settings mean (the data saver): tell the world.</summary>
    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>Applies a change made in the UI: clamps, notifies the world, persists.</summary>
    public void Commit()
    {
        Clamp();
        Changed?.Invoke();
        Save();
    }

    private void Clamp()
    {
        RenderDistanceRings = Math.Clamp(RenderDistanceRings, MinRingsHere, MaxRings);
        HorizonKm = Math.Clamp(HorizonKm, 0, MaxHorizonKm);
        ClampReal();
        MaxConcurrentBuilds = Math.Clamp(MaxConcurrentBuilds, 0, MaxBuildsCap);
        CommitBudgetMs = Math.Clamp(CommitBudgetMs, 1, 16);
        CacheGb = Math.Clamp(CacheGb, 0.1f, 20f);
        RenderScale = Math.Clamp(RenderScale, MinRenderScale, MaxRenderScale);
        ConcertScreenFx = Math.Clamp(ConcertScreenFx, 0, 2);
        ConcertScreenWidth = ConcertScreenWidth switch { <= 384 => 256, <= 768 => 512, _ => 1024 };
        VrMsaa = VrMsaa switch { <= 0 => 0, <= 2 => 2, <= 4 => 4, _ => 8 };
        VrRenderScale = Math.Clamp(VrRenderScale, MinVrRenderScale, MaxVrRenderScale);
        VrResolutionFloor = Math.Clamp(VrResolutionFloor, MinVrResolutionFloor, 1f);
        if (Array.IndexOf(VrRefreshRates, VrRefreshHz) < 0) VrRefreshHz = 72;
        StickSensitivity = Math.Clamp(StickSensitivity, 0.2f, 3f);
        TouchLookSpeed = Math.Clamp(TouchLookSpeed, 0.3f, 4f);
        TouchScale = Math.Clamp(TouchScale, 0.75f, TouchLayout.MaxScale);
        TouchOpacity = Math.Clamp(TouchOpacity, 0.2f, 1f);
        TouchPins ??= new();
        TouchOverrides ??= new();
        ChatFontScale = Math.Clamp(ChatFontScale, 0.8f, 1.6f);
        ChatOpacity = Math.Clamp(ChatOpacity, 0.2f, 1f);
        ChatIgnore ??= new();
        MasterVolume = Math.Clamp(MasterVolume, 0f, 1f);
        SfxVolume = Math.Clamp(SfxVolume, 0f, 1f);
        AmbienceVolume = Math.Clamp(AmbienceVolume, 0f, 1f);
        MusicVolume = Math.Clamp(MusicVolume, 0f, 1f);
        ConcertVolume = float.IsFinite(ConcertVolume) ? Math.Clamp(ConcertVolume, 0f, 1f) : 1f;
        DayLengthMinutes = Math.Clamp(DayLengthMinutes, 0f, 240f);
        StartHour = Math.Clamp(StartHour, 0f, 23.99f);
        TrafficCars = Math.Clamp(TrafficCars, 0, 150);
        TrafficWalkers = Math.Clamp(TrafficWalkers, 0, 300);
        TrafficRiders = Math.Clamp(TrafficRiders, 0, 150);
        Trams = Math.Clamp(Trams, 0, 20);
        ScreenShake = Math.Clamp(ScreenShake, 0f, 1f);
        ReplayMinutes = Math.Clamp(ReplayMinutes, 0, 15);
        StickDeadzone = Math.Clamp(StickDeadzone, 0.05f, 0.5f);
        if (VrSnapDegrees is not (0 or 15 or 30 or 45)) VrSnapDegrees = 30;
        VrVignette = Math.Clamp(VrVignette, 0f, 1f);
        CockpitFov = Math.Clamp(CockpitFov, 50f, 100f);
        SeatHeight = Math.Clamp(SeatHeight, -0.1f, 0.1f);
        SeatForward = Math.Clamp(SeatForward, -0.15f, 0.15f);
        WindowWidth = Math.Clamp(WindowWidth, 0, 7680);
        WindowHeight = Math.Clamp(WindowHeight, 0, 4320);
        OccasionPreferences ??= new();
        RecentGpx ??= new();
        PlayerName ??= "";
        NpcModel ??= "server";
        NpcModelName ??= "";
        NpcLlamaServer ??= "";
        NpcModelFile ??= "";
        VehicleIntrosSeen ??= new();
        Wheel ??= new();
        Wheel.Clamp();
    }

    /// <summary>
    /// "--rings N", "--horizon km", "--fog on|off", "--detail low|medium|high",
    /// "--generated on|off", "--generated-roads raw|on", "--style ps1|cartoon|real-|real+" — for
    /// screenshotting one configuration against another without touching the saved file.
    /// </summary>
    private static bool WantsGeneratedWorld(string[] args)
    {
        if (args.Contains("--generated")) return false;   // explicit: ApplyCommandLine has the last word
        return args.Contains("--generated-world") || args.Contains("--shot") || args.Contains("--shot-queue")
            || (Systems.Narrowed && Systems.On(Systems.Generated));
    }

    private void ApplyCommandLine(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i++)
        {
            string v = args[i + 1];
            switch (args[i])
            {
                case "--rings" when int.TryParse(v, out int r): RenderDistanceRings = r; break;
                case "--horizon" when int.TryParse(v, out int h): HorizonKm = h; break;
                case "--grass" when double.TryParse(v, CultureInfo.InvariantCulture, out double grass): GrassDensity = grass; break;
                // the realistic styles' options of a preset for this run (#2791), whatever the card
                case "--graphics" when Enum.TryParse<GraphicsPreset>(v, true, out var gp) && GraphicsPresets.Options(gp) is { } real: Real = real; break;
                case "--fog": Fog = v != "off" && v != "0" && v != "false"; break;
                case "--frame" when Enum.TryParse<WorldFrame>(v, true, out var wf): Frame = wf; break;
                case "--generated": GeneratedFill = v != "off" && v != "0" && v != "false"; break;
                // raw: generated roads without the road network stage (#559), to compare; not saved
                case "--generated-roads": Terrain.FallbackChunkSource.RewriteRoads = v != "raw" && v != "off"; break;
                case "--detail" when Enum.TryParse<DetailPreset>(v, true, out var d): Detail = d; break;
                case "--data" when Enum.TryParse<DataPreset>(v, true, out var dp): Data = dp; break;
                case "--builds" when int.TryParse(v, out int b): MaxConcurrentBuilds = b; break;
                // #880: this run's figure, an alien preset by name (zorp, zib…) or packed bits, for a screenshot; not saved
                case "--appearance" when Avatar.Aliens.Named(v) is { } alien: AppearanceBits = alien.Looks.Pack(); break;
                case "--appearance" when int.TryParse(v, out int bits): AppearanceBits = bits; break;
                // #2178: this run's fursuit, a preset by name (fox, wolf, "toonie dragon") or a share code, or none; not saved
                case "--fursuit" when v is "none" or "off": FursuitCode = ""; break;
                case "--fursuit" when Avatar.Fursuits.Named(v) is { } suit: FursuitCode = suit.Encode(); break;
                case "--commit" when double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double c):
                    CommitBudgetMs = c; break;
                case "--profile" when Enum.TryParse<RideProfile>(v, true, out var rp): RideProfile = rp; break;
                case "--rider-kg" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float kg):
                    RiderMass = Mathf.Clamp(kg, 30f, 200f); break;
                case "--rider-cp" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float cp):
                    RiderCriticalPower = Mathf.Clamp(cp, 50f, 600f); break;
                case "--tyrewear": TyreWear = v is "on" or "1" or "true"; break;
                case "--brakewear": BrakeWear = v is "on" or "1" or "true"; break;
                case "--boardwalkable": BoardWalkableFromOutside = v is "on" or "1" or "true"; break;
                case "--airliner" when Enum.TryParse<Player.AirlinerHandling>(v, true, out var ah): Airliner = ah; break;
                case "--gearbox":
                    HeavyGearbox = v.ToLowerInvariant() switch
                    {
                        "seq" => Player.HeavyShift.Sequential, "seqclutch" => Player.HeavyShift.SequentialClutch,
                        "hsplit" => Player.HeavyShift.HPatternSplitter, "h" => Player.HeavyShift.HPattern,
                        _ => Player.HeavyShift.Automatic,
                    };
                    break;
                case "--cargearbox":
                    CarGearbox = v.ToLowerInvariant() switch
                    {
                        "seq" => Player.CarGearbox.Sequential, "manual" or "h" => Player.CarGearbox.Manual,
                        _ => Player.CarGearbox.Automatic,
                    };
                    break;
                case "--wheel": Wheel.Enabled = v is "on" or "1" or "true"; break;
                case "--wheelrange" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float deg):
                    Wheel.RangeDeg = deg; break;
                case "--voice":
                    EngineVoice = v.ToLowerInvariant() switch
                    {
                        "ps1" => Audio.EngineVoice.Ps1, "nes" => Audio.EngineVoice.Nes,
                        "sid" => Audio.EngineVoice.Sid, "genesis" => Audio.EngineVoice.Genesis,
                        _ => Audio.EngineVoice.Realistic,
                    };
                    break;
                case "--style":
                    Styles.StyleKit.TryParse(v, out var style);
                    VisualStyle = style;
                    break;
                // a fixed time of day, for screenshots: --time 21.5 is half past nine at night
                case "--time" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float hour):
                    StartHour = hour; DayLengthMinutes = 0; break;
                // after --time, the clock goes on from that hour (#2962, a hosted game: Net/HostedClock)
                case "--daylength" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float day):
                    DayLengthMinutes = day; break;
                case "--flightclock":
                    FlightClock = v.Equals("game", StringComparison.OrdinalIgnoreCase) ? Airports.Flights.FlightClockMode.Game : Airports.Flights.FlightClockMode.Real; break;
                // --traffic 0 is no traffic: the riders (#1056, 30 by default) too, unless --bikes asks for some;
                // a cyclist on the lake fixture's slipway kept --boattrailercheck's pickup out of the water
                case "--traffic" when int.TryParse(v, out int cars):
                    TrafficCars = cars;
                    if (cars == 0 && Array.IndexOf(args, "--bikes") < 0) TrafficRiders = 0;
                    break;
                // the traffic modes (#1060): walkers, riders, trams for this run
                case "--walkers" when int.TryParse(v, out int walkers): TrafficWalkers = walkers; break;
                // (--bikes: --riders already counts a --drivecheck's racers)
                case "--bikes" when int.TryParse(v, out int riders): TrafficRiders = riders; break;
                case "--trams" when int.TryParse(v, out int trams): Trams = trams; break;
                // first | third, or in a car's cockpit with (body) or without (bare) your own figure
                case "--view":
                    ThirdPerson = v is not ("first" or "1st" or "body" or "bare");
                    if (v is "body" or "bare") CockpitBody = v == "body";
                    break;
                // left | right: the on-foot camera's shoulder (#460)
                case "--shoulder": LeftShoulder = v is "left" or "l"; break;
                case "--tailfirstpigeon": TailFirstPigeon = v is "on" or "1" or "true"; break;
                // regular | goofy: the snowboard's stance (#922)
                case "--stance": Goofy = v is "goofy" or "g"; break;
                case "--mirrors": CockpitMirrors = v is "on" or "1" or "true"; break;
                // what the monitor shows in VR (#186): off | first | eyes | third
                case "--vrmonitor":
                    VrMonitor = v switch { "off" => XR.MonitorView.Off, "eyes" => XR.MonitorView.BothEyes,
                        "third" => XR.MonitorView.ThirdPerson, _ => XR.MonitorView.FirstPerson };
                    break;
                // the headset's refresh rate and terrain detail (#1036), for frame-time checks
                case "--vrhz" when int.TryParse(v, out int hz): VrRefreshHz = hz; break;
                case "--vrdetail" when Enum.TryParse<DetailPreset>(v, true, out var vd): VrDetail = vd; break;
                // the headset's picture, for frame-time checks on a Quest (#1112)
                case "--vrmsaa" when int.TryParse(v, out int ms): VrMsaa = ms; break;
                case "--vrscale" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float vs):
                    VrRenderScale = Math.Clamp(vs, MinVrRenderScale, MaxVrRenderScale); break;
                case "--vrfoveation": VrFoveation = v is "on" or "1" or "true"; break;
                case "--spacewarp": VrSpaceWarp = v is "on" or "1" or "true"; break;
                case "--replayminutes" when int.TryParse(v, out int replay): ReplayMinutes = replay; break;
                case "--vrfloor" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float vf):
                    VrResolutionFloor = Math.Clamp(vf, MinVrResolutionFloor, 1f); break;
                case "--npc-model": NpcModel = v; break;
                case "--npc-llama-server": NpcLlamaServer = v; break;
                case "--npc-model-file": NpcModelFile = v; break;
                case "--vsync": VSync = v is "on" or "1" or "true"; break;
                // a film's render profile sets the picture itself (#924, tools/trailer.sh RENDER), never the player's file
                case "--render-scale" when float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float rs):
                    RenderScale = Math.Clamp(rs, MinRenderScale, MaxRenderScale); break;
                case "--aa" when Enum.TryParse<AntiAliasing>(v, true, out var aa): AntiAliasing = aa; break;
                case "--perf":
                    PerfOverlay = v switch { "full" or "detailed" => PerfOverlayMode.Detailed,
                        "fps" => PerfOverlayMode.Fps, _ => PerfOverlayMode.Off };
                    break;
            }
        }
        Clamp();
    }
}
