using Godot;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Gpx;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.Core;

/// <summary>
/// Client bootstrap: loads the terrain manifest, sets up the chunk manager with the
/// PS1 terrain material, sky/fog environment, and a spectator camera over the valley.
/// </summary>
public partial class ClientWorld : Node3D, IOriginContainer
{
    private ChunkManager? _chunks;
    // the earth world (--frame earth, #1510): the leaves' ground instead of the flat tiles'
    private Terrain.Earth.EarthWorld? _earth;
    // the earth world's globe: its far leaves (#1646) are part of what a shot waits for (#1679)
    private World.Globe? _earthGlobe;

    /// <summary>The earth world has nothing more to draw for the view: its near leaves and the globe's far ones (#1679).</summary>
    private bool EarthIdle => _earth!.Idle && (_earthGlobe == null || !IsInstanceValid(_earthGlobe) || _earthGlobe.Idle);

    private string? EarthStatus => _earth == null ? null
        : _earth.Status + (_earthGlobe != null && IsInstanceValid(_earthGlobe) ? "; " + _earthGlobe.Status : "");

    /// <summary>The ground this world stands on: the earth world's leaves, or the flat world's tiles.</summary>
    private IWorldGround? Ground => _earth?.Ground ?? _chunks?.Ground;

    /// <summary>The ground the world asks, for the checks (<c>--bodytravelcheck</c>).</summary>
    internal IWorldGround? GroundForChecks => Ground;
    private Audio.Ambience? _ambience;
    private SpectatorCamera? _spectator;
    private FootPlayer? _player;
    /// <summary>The fixture course's start in LV95, on a fixture world (the playtest scenarios place things by course coordinates).</summary>
    private (double E, double N)? _fixtureStart;
    private bool _onFoot;
    private bool _networked;
    private World.Traffic? _traffic;
    private Node3D? _players;
    private GpxSession? _gpx;
    private PlaceSearchUi? _places;
    /// <summary>This machine's own terrain source and manifest, for /locate offline (#1277).</summary>
    private IChunkSource? _localSource;
    private Terrain.Format.TerrainManifest? _localManifest;
    private RideUi? _rides;
    private Vehicles.GarageUi? _garage;
    private Items.ItemController? _items;
    private Teleporter? _teleporter;
    private ChatManager? _chat;
    private ChatUi? _chatUi;
    private ChunkStreamer? _streamer;
    private NetworkChunkSource? _chunkSource;
    private CachingChunkSource? _cache;

    /// <summary>The chunk source the world's systems load a tile by name from: in the earth world it also answers the leaves' stand-in tiles (#1510).</summary>
    private IChunkSource? WorldSource => _earth is { } e && _cache != null ? _worldSource ??= e.Source(_cache) : _cache;

    private IChunkSource? _worldSource;

    /// <summary>
    /// What the world's tiles hold, loaded by the ground's names (#1684, #1704): the flat streamer's source, or the leaves'
    /// stand-ins over it under <c>--frame earth</c>. What the sites' yards, cranes, pallets and the Battle Royale's stops plan from.
    /// </summary>
    private IChunkSource? TileFiles => Ground?.Content ?? _chunks?.Source;
    private ClientTerrainSync? _terrainSync;
    private Handshake? _handshake;
    private Net.Accounts.AccountGate? _accountGate;
    private WorldOrigin? _worldOrigin;
    private ShaderMaterial[] _worldMaterials = Array.Empty<ShaderMaterial>();
    private WorldEnvironment? _worldEnvironment;
    private World.DayNight? _dayNight;
    private DirectionalLight3D? _sun;
    private ShaderMaterial? _treeMaterial;
    private NearTrees? _nearTrees;
    private PhotoLayer? _photos;
    private World.Snow.PisteLayer? _pistes;

    /// <summary>The session this world is built for: the title screen's choice, or the command line's.</summary>
    public WorldLaunch Launch { get; init; } = WorldLaunch.FromArgs();

    /// <summary>Set by <see cref="GameShell"/>: true while a menu owns the screen, so the world ignores the keys.</summary>
    public Func<bool>? MenuOpen { get; set; }

    /// <summary>Esc / Start with nothing else open: the shell shows the pause menu.</summary>
    public event Action? PauseRequested;
    /// <summary>F5: open the movie editor over the world (#779); a pad and VR use Pause > Movie studio.</summary>
    public event Action? MovieStudioRequested;

    /// <summary>The server dropped this client, or kicked it (the reason, for the menu to show).</summary>
    public event Action<string>? Disconnected;

    // ---- loading progress, read every frame by the shell's loading screen ----
    public LoadStage Stage { get; private set; } = LoadStage.ReadingMap;
    public float LoadFraction { get; private set; }
    public string LoadDetail { get; private set; } = "";
    public string? Failure { get; private set; }

    /// <summary>The server speaks another protocol (<see cref="Handshake"/>): its console may still be reached (#1088).</summary>
    public bool RefusedForVersion { get; private set; }
    private bool _bootDone, _connected, _disconnectReported;
    private double _loadClock, _terrainClock;
    private SpawnPoint? _spawn;
    private GameMode _mode = GameMode.Explore;

    /// <summary>Players on the server, for the pause menu's status line (null offline).</summary>
    public int? Players => _networked && _players != null ? _players.GetChildCount() : null;

    private static bool Has(string flag) => Array.IndexOf(OS.GetCmdlineUserArgs(), flag) >= 0;

    /// <summary>The value after <c>--soundcheck</c> (its output directory), or null.</summary>
    private static string? SoundcheckDir
    {
        get
        {
            var args = OS.GetCmdlineUserArgs();
            int i = Array.IndexOf(args, "--soundcheck");
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }

    private static int Verdict(string tag, bool ok)
    {
        GD.Print(ok ? $"[{tag}] RESULT: ok" : $"[{tag}] RESULT: FAILED");
        return ok ? 0 : 1;
    }

    /// <summary>Self-checks that build no world: the first one requested runs, and the game quits with its exit code.</summary>
    private (Func<bool> Requested, Func<int> Run)[] QuickChecks => new (Func<bool>, Func<int>)[]
    {
        (() => SoundcheckDir != null, () => Audio.Soundcheck.Run(SoundcheckDir!)),
        (() => Has("--driftcheck"), Player.DriftCheck.Run),
        (() => Has("--tuningcheck"), Player.GarageProbe.Check),
        (() => Has("--meshcheck"), Avatar.MeshScratch.Check),
        (() => Has("--skincheck"), Avatar.HumanMeshBuilder.SkinCheck),
        (() => Has("--gripcheck"), Avatar.HumanMeshBuilder.GripCheck),
        (() => Avatar.ZFightCheck.Requested, () => Avatar.ZFightCheck.Run(this)),
        (() => Has("--outfitcheck"), Avatar.OutfitCheck.Run),
        (() => Has("--emotecheck"), Avatar.EmoteCheck.Run),
        (() => Has("--cockpitcheck"), Player.CockpitCheck.Run),
        (() => Has("--kartcheck"), Player.KartCheck.Run),
        (() => Has("--spincheck"), Player.DriftCheck.Spin),
        (() => Has("--setupcheck"), Player.CarSetups.Check),
        (() => Has("--motocheck"), Player.Motorbike.Check),
        (() => Has("--truckcheck"), Player.HeavyCheck.Run),
        (() => Has("--cargearcheck"), Player.CarGearboxCheck.Run),
        (() => Items.IconSheet.Requested, Items.IconSheet.Run),
        (() => Loot.LootChanceCheck.Requested, Loot.LootChanceCheck.Run),
        (() => Loot.ShopCheck.Requested, Loot.ShopCheck.Run),
        (() => Interiors.DoorCheck.Requested, Interiors.DoorCheck.Run),
        (() => Interiors.GarageLeafCheck.Requested, Interiors.GarageLeafCheck.Run),
        (() => Interiors.FlatCheck.Requested, Interiors.FlatCheck.Run),
        (() => Interiors.ShapedCheck.Requested, Interiors.ShapedCheck.Run),
        (() => Interiors.OutlineSurvey.Requested, Interiors.OutlineSurvey.Run),
        (() => Interiors.ShopSurvey.Requested, Interiors.ShopSurvey.Run),
        (() => Interiors.ShopFrontSurvey.Requested, Interiors.ShopFrontSurvey.Run),
        (() => Terrain.WallWhy.Requested, Terrain.WallWhy.Run),
        (() => World.LaneQuery.Requested, World.LaneQuery.Run),
        (() => World.BusMemoryCheck.Requested, () => World.BusMemoryCheck.Run(this)),
        (() => Terrain.Construction.ConstructionCheck.Requested, Terrain.Construction.ConstructionCheck.Run),
        (() => Terrain.Construction.PitSurvey.Requested, Terrain.Construction.PitSurvey.Run),
        (() => Terrain.Village.VillageSurvey.Requested, Terrain.Village.VillageSurvey.Run),
        (() => Terrain.GroundCheck.Requested, Terrain.GroundCheck.Run),
        (() => Terrain.Stadiums.StadiumCheck.Requested, Terrain.Stadiums.StadiumCheck.Run),
        (() => Concert.ConcertCheck.Requested, Concert.ConcertCheck.Run),
        (() => Items.InventoryCheck.Requested, Items.InventoryCheck.Run),
        (() => ChatCheck.Requested, () => ChatCheck.Run(this)),
        (() => StyleKit.ReportRequested, StyleKit.Report),
        (() => BattleRoyale.BrCheck.Requested, BattleRoyale.BrCheck.Run),
        (() => Occasions.OccasionProbe.Requested, Occasions.OccasionProbe.Run),
        (() => Player.WheelProbe.CheckRequested, () => Player.WheelProbe.Check(GetParent())),
        // the news packs synced from a loopback server into a scratch folder (#2347)
        (() => Npc.News.NewsCheck.Requested, Npc.News.NewsCheck.Run),
        // one request to the model the settings name; needs the real llama-server and model, so tools/npc-local-check.sh, never the quick tier (#2377)
        (() => Npc.Check.NpcModelCheck.Requested, Npc.Check.NpcModelCheck.Run),
        // the network rules' own self-checks: vision interest and remote interpolation
        (() => Has("--interestcheck"), () => Verdict("interestcheck", Interest.SelfCheck() & RemoteInterpolator.SelfCheck())),
        // --frame earth's line of sight on the real cube pyramid (#1513): Mont Blanc from La Dôle, valley floors hidden
        (() => Has("--earthsightcheck"), () => Verdict("earthsightcheck", EarthSight.RealCheck(World.Globe.DataSource))),
        // the CD beat analyser's self-test: synthetic clicks at known tempos
        (() => Has("--beatcheck"), () => Verdict("beatcheck", Audio.Cd.BeatAnalyzer.SelfCheck() & Audio.Cd.HardDance.SelfCheck() & Audio.Cd.VocalSeparator.SelfCheck() & Audio.Cd.SongMoodReader.SelfCheck())),
        // a copy of a CD library read: tempo, hard verdict and mood per section (#2501)
        (() => Has("--cdtable"), () => Verdict("cdtable", Audio.Cd.CdTable.Run(CmdArgs.Value("--cdtable")))),
        // a real song's vocal separated both ways, written to test_output/vocal (#1153)
        (() => Has("--vocalstem"), () => Verdict("vocalstem", Audio.Cd.CdBurner.VocalStemProbe(CmdArgs.Value("--vocalstem")))),
        // a song's words transcribed and scored into test_output/lyrics, or fixed sentences scored (#2552)
        (() => Has("--lyrictable"), () => Verdict("lyrictable", Audio.Cd.Lyrics.LyricTable.Run(CmdArgs.Value("--lyrictable")))),
        // a VR player's hands packed into the pose and back (#439)
        (() => Has("--vrposecheck"), () => Verdict("vrposecheck", Player.FootPlayer.VrPoseSelfCheck())),
#if PLAYTEST
        // the playtest suite's scenarios, MCP endpoint and ledger (#751)
        (() => Playtest.PlaytestCheck.Requested, Playtest.PlaytestCheck.Run),
        (() => Playtest.PlaytestCheck.ListRequested, Playtest.PlaytestCheck.List),
        // the playtest recorder's offline top view and report (#844)
        (() => Playtest.TopView.TopViewCli.Requested, Playtest.TopView.TopViewCli.Run),
        (() => Playtest.TopView.TopViewCli.ReportRequested, Playtest.TopView.TopViewCli.Report),
#endif
    };

    public override async void _Ready()
    {
        // which world this is (#999): every path, course and save below reads it
        WorldChoice.Active = Launch.World;
        if (WorldChoice.FunActive) World.Fun.FunWorld.Enter(CourseOnLeaves);
        Audio.SfxBus.Ensure();
        foreach (var (requested, run) in QuickChecks)
            if (requested())
            {
                // a check that throws fails and quits, rather than leaving the game running headless
                int code;
                try { code = run(); }
                catch (Exception ex)
                {
                    GD.PrintErr(ex.ToString());
                    GD.Print("RESULT: FAILED (the check threw)");
                    code = 1;
                }
                GetTree().Quit(code);
                return;
            }
        if (OriginCheck.Requested)
        {
            OriginCheck.Run(this);
            return;
        }
        // the wave shader against the C# wave field (#299): needs frames and a GPU, builds no world
        if (World.WaterParity.Requested)
        {
            AddChild(new World.WaterParity { Name = "WaterParity" });
            return;
        }
        if (ImpostorBake.Requested)
        {
            AddChild(new ImpostorBake());
            return;
        }
        // idempotent: the shell, which owns the window settings, has usually installed it already
        PlayerInput.Install(GetParent());
        if (Player.WheelProbe.ForceCheckRequested)
        {
            MouseCapture.Disabled = true;
            AddChild(new Player.WheelProbe { Name = "WheelProbe" });
            return;
        }

        // a hand-made street to show the door portals: no terrain, no server
        if (Interiors.PortalDemo.ParseArgs() is { Requested: true } portalDemo)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.PortalDemo(portalDemo.Shot) { Name = "PortalDemo" });
            return;
        }
        // venue terraces in front of a hand-made door (#1243)
        if (Interiors.TerraceProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.TerraceProbe { Name = "TerraceProbe" });
            return;
        }
        // the venues' tracker modules (#1244)
        if (Audio.Tracker.TrackerProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Audio.Tracker.TrackerProbe { Name = "TrackerProbe" });
            return;
        }
        // restaurants, cafés, bars and clubs in hand-made buildings (#1242)
        if (Interiors.DiningProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.DiningProbe { Name = "DiningProbe" });
            return;
        }
        // the four pinball tables built and played through their nodes (#1325)
        if (Interiors.Pinball.PinballProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Pinball.PinballProbe { Name = "PinballProbe" });
            return;
        }
        // the arcade's machines with a screen, their small games drawn into it (#1326)
        if (Interiors.Games.Cabinet.CabinetProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Games.Cabinet.CabinetProbe { Name = "CabinetProbe" });
            return;
        }
        // a claw machine played by a bot through its rig (#1326)
        if (Interiors.Games.Claw.ClawProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Games.Claw.ClawProbe { Name = "ClawProbe" });
            return;
        }
        // the arcade's coins, tickets and prize counter (#1326)
        if (Interiors.Games.PrizeProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Games.PrizeProbe { Name = "PrizeProbe" });
            return;
        }
        // an air hockey table played by two bots through its rig (#1326)
        if (Interiors.Games.AirHockey.AirHockeyProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Games.AirHockey.AirHockeyProbe { Name = "AirHockeyProbe" });
            return;
        }
        // a table football table played by two bots through its rig (#1324)
        if (Interiors.Games.Foosball.FoosballProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Games.Foosball.FoosballProbe { Name = "FoosballProbe" });
            return;
        }
        // a dartboard played by two bots through its rig (#1324)
        if (Interiors.Games.Darts.DartsProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Games.Darts.DartsProbe { Name = "DartsProbe" });
            return;
        }
        // a pool table played by two bots through its rig (#1324)
        if (Interiors.Games.Pool.PoolProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.Games.Pool.PoolProbe { Name = "PoolProbe" });
            return;
        }
        // arcades planned in hand-made buildings (#1240)
        if (Interiors.ArcadeProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.ArcadeProbe { Name = "ArcadeProbe" });
            return;
        }
        // the cinema projection POC's cost in a real hall (#1250), windowed
        if (Interiors.ProjectionPerfProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.ProjectionPerfProbe { Name = "ProjectionPerfProbe" });
            return;
        }
        // a video on a cinema hall's screen (#1298), windowed: shots of the picture, the projector light, the booth
        if (Interiors.CinemaVideoShot.ParseArgs() is { } videoShot)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.CinemaVideoShot(videoShot[0], videoShot[1]) { Name = "CinemaVideoShot" });
            return;
        }
        // what this machine can share in a cinema hall (#1298 phase 3), tried for real
        if (Interiors.CinemaCaptureCheck.ParseArgs() is { } captureDir)
        {
            AddChild(new Interiors.CinemaCaptureCheck(captureDir) { Name = "CinemaCaptureCheck" });
            return;
        }
        // what E's outline draws, interiors planned in hand-made buildings (#1286)
        if (Items.InteractOutlineCheck.Requested)
        {
            MouseCapture.Disabled = true;
            AddChild(new Items.InteractOutlineCheck { Name = "InteractOutlineCheck" });
            return;
        }
        // cinemas planned in hand-made buildings (#1238)
        if (Interiors.CinemaProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.CinemaProbe { Name = "CinemaProbe" });
            return;
        }
        // balls rolled into the pins, each deck in its own physics space (#1323)
        if (Interiors.BowlingRollProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.BowlingRollProbe { Name = "BowlingRollProbe" });
            return;
        }
        // bowling centres planned in hand-made buildings (#1235)
        if (Interiors.BowlingProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.BowlingProbe { Name = "BowlingProbe" });
            return;
        }
        // the venue list, its rules on a hand-made tile, and the real tiles when there are any (#1232)
        if (Interiors.VenueProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.VenueProbe { Name = "VenueProbe" });
            return;
        }
        // the convention's hotel and hostel planned in boxes on their landmark points (#2342): no terrain, no server
        if (Occasions.Festivals.Furcon.FurconInsideProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Occasions.Festivals.Furcon.FurconInsideProbe { Name = "FurconInsideProbe" });
            return;
        }
        // the convention's rooms as pictures (#2342): the same boxes, a camera in them
        if (Occasions.Festivals.Furcon.FurconShotsProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Occasions.Festivals.Furcon.FurconShotsProbe { Name = "FurconShotsProbe" });
            return;
        }
        // the nine IKEA stores and one store built in code (#501): no terrain, no server
        if (Interiors.IkeaProbe.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.IkeaProbe { Name = "IkeaProbe" });
            return;
        }
        // the street signs' plan on real tiles (#2462): no world, no server
        if (Terrain.StreetSignCheck.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Terrain.StreetSignCheck { Name = "StreetSignCheck" });
            return;
        }
        // what balconies and regional looks cost on real tiles (#2255): no world, no server
        if (Terrain.BalconyCheck.ParseArgs())
        {
            MouseCapture.Disabled = true;
            AddChild(new Terrain.BalconyCheck { Name = "BalconyCheck" });
            return;
        }
        // a house drawn on the web is the interior the game plans (#1186)
        if (Interiors.HouseLayoutCheck.Requested)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.HouseLayoutCheck { Name = "HouseLayoutCheck" });
            return;
        }
        // whether a block of flats' stairwells can be climbed, from their collision (#571)
        if (Interiors.StairWalkCheck.Requested)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.StairWalkCheck { Name = "StairWalkCheck" });
            return;
        }
        // an apartment block's inside, hand-made (#557): no terrain, no server
        if (Interiors.FlatTour.ParseArgs() is { Requested: true } flatTour)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.FlatTour(flatTour.Shot, Interiors.FlatTour.BlockArg()) { Name = "FlatTour" });
            return;
        }
        // the five industrial sites, hand-made (#497): no terrain, no server
        if (Interiors.SiteProbe.ParseArgs() is { Requested: true } siteCheck)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.SiteProbe(siteCheck.Shot) { Name = "SiteProbe" });
            return;
        }
        // ramp-first garage survey over real tiles (#694): reads the tile files itself, no terrain system
        if (Interiors.RampFirstProbe.ParseArgs() is { Requested: true } rampFirst)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.RampFirstProbe(rampFirst.Shot) { Name = "RampFirstProbe" });
            return;
        }
        // a hand-made church whose radio plays the chess type beat (#370): no terrain, no server
        if (Interiors.ChurchStageProbe.ParseArgs() is { Requested: true } churchStage)
        {
            MouseCapture.Disabled = true;
            AddChild(new Interiors.ChurchStageProbe(churchStage.Shot) { Name = "ChurchStageProbe" });
            return;
        }

        // a test world whose tiles are built on this machine (the traffic lights region, #999)
        if (WorldChoice.Active is { Prepared: false } testWorld)
        {
            Report(LoadStage.ReadingMap, 0.02f, WorldChoice.PreparingDetail);
            if (await Task.Run(testWorld.Prepare) is { } why)
            {
                Fail(why);
                return;
            }
            if (!IsInsideTree()) return;   // left during the build
        }

        // a test course built in code instead of the map: --chunks fixture:<course>, --world fixture,
        // or --systems without terrain (Terrain/Fixture, docs/notes/general/testing.md)
        IChunkSource source;
        bool fixture = Systems.FixtureCourse != null;
        if (fixture)
        {
            var (fE, fN) = SpawnPoint.ParseTarget(Launch);
            _fixtureStart = (fE, fN);
            // on its leaves under earth (below): what stands on it outside them is placed as they are (#1649)
            source = Terrain.Fixture.FixtureChunkSource.Create(Systems.FixtureCourse!, fE, fN,
                    earth: CourseOnLeaves)
                ?? throw new ArgumentException($"no fixture course '{Systems.FixtureCourse}' (known: {string.Join(", ", Terrain.Fixture.FixtureCourse.Names)})");
            GD.Print($"[world] fixture course {Systems.FixtureCourse}");
        }
        else source = new LocalChunkSource(TerrainPaths.FindChunkDir());
        // the region's points of interest (#1224): this client's own pois.bin, again once a server sent its own
        Adventure.Places.PoiCatalogueHost.Load(source, _fixtureStart);
        if (Adventure.Places.PoiCheck.Requested) AddChild(new Adventure.Places.PoiCheck(_fixtureStart) { Name = "PoiCheck" });
        if (World.Locate.LocateCheck.Requested) AddChild(new World.Locate.LocateCheck(SpawnPoint.ParseTarget(Launch)) { Name = "LocateCheck" });
        var manifest = await source.LoadManifestAsync();
        if (!IsInsideTree()) return;   // left during the load
        _localSource = source;
        _localManifest = manifest;
        Report(LoadStage.BuildingWorld, 0.06f);

        // Wherever there is no terrain data, it is generated (FallbackChunkSource) and blended
        // into the real tiles beside it: round a partial region, and everywhere on a fresh clone,
        // which has no terrain at all (the data is 5.3 GB and not in the repository). Real tiles
        // take over tile by tile as they become available (ChunkManager.MergeAvailableTiles).
        // The generator is anchored to the default spawn, not to wherever this run starts, so
        // every client and the server generate the same world. With no local terrain the origin
        // goes on the spawn point, so the ground is not tens of kilometres out in float precision.
        bool hasLocalTerrain = manifest.Tiles.Count > 0;
        var (startE, startN) = SpawnPoint.ParseTarget(Launch);
        // the generator derives its rivers on a worker as soon as it exists: not made when it is off
        var generated = Systems.On(Systems.Generated) && !fixture
            ? new ProceduralWorld(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N) : null;
        var origin = hasLocalTerrain
            ? new WorldOrigin(manifest.SuggestedOriginLv95.E, manifest.SuggestedOriginLv95.N)
            : new WorldOrigin(startE, startN);
        if (SpawnPoint.ParseOrigin() is var (pinE, pinN))
            origin = new WorldOrigin(pinE, pinN);
        // --frame earth (#1510): the world is the ENU frame at the start, re-anchored under the camera as it goes, turning
        // with the Earth (#1512, C3). Online too since the server stands on leaves (#1513): the wire carries Earth positions,
        // so this frame is the client's own and need not match the server's (its leaves are read from this copy's disk).
        // A fixture course stands on its own leaves (C1 PR 3), online too: each peer builds its own copy, the server as well (#1683)
        bool earth = GameSettings.Current.Frame == WorldFrame.Earth;
        // --origin pins it as on the flat world, so a shot queue's places mean the same in both (#1630's film)
        if (earth)
        {
            var (anchorE, anchorN) = SpawnPoint.ParseOrigin() ?? (startE, startN);
            origin = new WorldOrigin(FrameAxes.Enu(UnitSport.Terrain.Format.SwissGeodesy.ToEcef(anchorE, anchorN, 0)));
        }
        // round leaves fall away by themselves: the shaders only add refraction's lift (#1512)
        Curvature.RoundGeometry = earth;

        _worldOrigin = origin;
        GD.Print($"[world] {manifest.Tiles.Count} tiles, origin LV95 {origin.E}/{origin.N}");
        // the frame this world plays in, every run: a net check under --frame earth fails on a silent flat fallback (#1683)
        FrameReport.Say(earth);

        // The floating origin (#185): world space follows the camera, so float32 stays precise
        // however far it goes. Online too: positions on the wire are LV95, never world space.
        AddChild(new OriginShifter(origin, () => GetViewport().GetCamera3D()?.GlobalPosition, () => true) { Earth = earth });
        // a frame over a second is said in the log (#2137): a phone that froze while joining shows how long
        AddChild(new StallWatch());

        // Offline with no terrain data, the generated fill is the whole world: with the setting off
        // there would be no ground anywhere, and the body would hang where the fly camera left it.
        // A --generated on the command line is a run's own choice and stands.
        _fillForced = !hasLocalTerrain && !Launch.Networked && generated != null && !CmdArgs.Has("--generated");
        if (_fillForced && !GameSettings.Current.GeneratedFill)
            GD.Print("[world] generated terrain is off in the settings, but this copy has no terrain data: generating it anyway");

        if (!hasLocalTerrain && generated != null)
            GD.PushWarning(
                "[world] no terrain data found, showing generated terrain. Generate the real one "
                + "with tools/TerrainPreprocessor, or join a server and it will stream in. "
                + "See the README.");

        // the style chosen since the last world, if it changed at the title screen
        StyleKit.Restyle();
        GD.Print($"[style] {StyleKit.Applied}");
        var material = StyleKit.Material(MaterialRole.Terrain);
        var roadMaterial = StyleKit.Material(MaterialRole.Road);
        var buildingMaterial = StyleKit.Material(MaterialRole.Building);
        var treeMaterial = _treeMaterial = StyleKit.Material(MaterialRole.Tree);
        var waterMaterial = StyleKit.Material(MaterialRole.Water);
        // piers and jetties (#377): vertex-coloured props, never lit up at night
        var pierMaterial = StyleKit.Material(MaterialRole.Prop);
        pierMaterial.SetShaderParameter("flicker", 0f);
        // far trees as billboards, before the first tile builds them
        var treeFarMaterial = StyleKit.Material(MaterialRole.TreeFar);
        // the street lights (#2252): the prop material with lit lenses, and their pools of light
        var streetLampMaterial = StreetLights.LampMaterial();
        StyleKit.TreeFarMaterial = StyleKit.TreeLod ? treeFarMaterial : null;
        AddChild(new CameraGlobal { Origin = origin });

        // Fog is a setting now (off by default: the far horizon is the point). Every world
        // material carries the uniforms, so the toggle just re-pushes two floats to each.
        _worldMaterials = new[] { material, roadMaterial, buildingMaterial, treeMaterial, waterMaterial, treeFarMaterial, pierMaterial, streetLampMaterial };
        foreach (var m in _worldMaterials) FogUniforms.Apply(m);
        // a named handler, unsubscribed in _ExitTree: the event is static and outlives this world
        GameSettings.Changed += OnSettingsChanged;
        Permissions.Changed += OnPermissionsChanged;
        StyleCommand.RebuildRequested += OnRebuildRequested;
        StyleKit.Chosen += OnStyleChosen;

        // The streamer exists even offline. Its fetches short-circuit to null with no peer, so
        // single player is unaffected — but the on-disk cache is still consulted, which means
        // terrain pulled during an earlier multiplayer session stays usable offline.
        _streamer = ChunkStreamer.CreateClient();
        AddChild(_streamer);

        // (not under a fixture course: the cache would fill its gaps, and its horizon, with real data)
        IChunkSource streamedSource = fixture ? source : _chunkSource = new NetworkChunkSource(
            source, TerrainPaths.FindChunkDir(), _streamer, TerrainPaths.FindCacheDir());
        if (_chunkSource != null)
        {
            // Settings → Data (#63): the cap is the player's, and Clear reaches the live cache
            _chunkSource.MaxCacheBytes = CacheCapBytes;
            NetworkChunkSource.Active = _chunkSource;
        }

        // The generated fill answers for the tiles no real data exists for, above the network
        // source so a client never asks a server for one, and under the cache so a generated tile
        // is not generated twice. Built even when switched off, so the setting can turn it on.
        var fallback = generated == null ? null : new FallbackChunkSource(streamedSource, generated, startE, startN,
            FillOn) { Log = s => GD.Print(s), HorizonCacheDir = TerrainPaths.FindCacheDir() };

        // Outermost, so a tile decoded once is not decoded again when the rings drop it and pick
        // it back up — which a route that doubles back does constantly.
        // decoded tiles in RAM: a phone has a fraction of a desktop's to spare (#63)
        // The blend reads real neighbours through the cache, sharing what the loader decodes.
        long cacheBytes = Platform.IsMobile ? 96L * 1024 * 1024 : 256L * 1024 * 1024;
        _cache = fallback?.Cached(cacheBytes) ?? new CachingChunkSource(streamedSource, cacheBytes);

        // under earth the flat streamer draws nothing: no horizon, whose lattice is 40,401 generated tiles (#1699)
        // the doors known to have no doorway inside, before the first tile is built (#1766)
        if (Interiors.DoorWarden.Wanted) Interiors.DoorWarden.UseRecords();
        _chunks = new ChunkManager { Name = "Terrain", WithHorizon = !earth };
        // the auto build cap depends on whether tiles are coming over the wire
        _chunks.Streaming = () => _streamer?.ServerReachable == true;
        _chunks.Initialize(_cache, origin, manifest, material, roadMaterial, buildingMaterial, treeMaterial, waterMaterial);
        // occlusion culling with the buildings round the camera as occluders (#553)
        _chunks.ApplyOcclusion();
        _chunks.PierMaterial = pierMaterial;
        // the street lights (#2252); --streetlights off draws none (a before/after picture, a frame-time A/B), poles still collide
        if (CmdArgs.Value("--streetlights") != "off")
            _chunks.StreetLightMaterials = (streetLampMaterial, StreetLights.PoolMaterial());
        // the landings and jetties (#377) before the first tile builds: their piers ride in its build
        World.Landings.Use(await World.Landings.LoadAsync(_cache));
        if (fallback != null) _chunks.UseFallback(fallback, _cache.Invalidate);
        // the towns occasion props go in: places.json's, plus the generated villages that stand
        // on generated ground (re-read whenever real tiles replace some, below)
        var fillChunks = _chunks;
        Occasions.OccasionTowns.UseGenerated(generated, (e, n) => fillChunks.IsGenerated(UnitSport.Terrain.Format.TileId.FromLv95(e, n)));

        // Anything streamed in an earlier session is on disk but absent from the local
        // manifest, so without this it would be unreachable until a server was joined again.
        // A fixture course is all there is: nothing cached joins it.
        if (!fixture)
        {
            // a returning player's own server first (#1380): its index is known before the first frame
            if (Launch.Mode == GameMode.Multiplayer)
            {
                _serverKey = JoinCache.ServerKey(Launch.Endpoint, WorldChoice.ActiveId);
                _cachedIndexMerged = ClientTerrainSync.MergeServerIndex(_chunks, _serverKey);
            }
            if (!_cachedIndexMerged) ClientTerrainSync.MergeCachedIndex(_chunks, origin);
        }

        if (earth)
        {
            // the region's venues and mapped shops by latitude and longitude (#2229), before its first tile is planned
            Interiors.RegionLiving.Load(TerrainPaths.FindLeafDir());
            // the flat streamer stays built for what still holds it, but out of the tree: it loads and draws nothing
            _earth = new Terrain.Earth.EarthWorld(EarthLeaves(fixture, source, generated, startE, startN), origin)
                { Camera = () => GetViewport().GetCamera3D()?.GlobalPosition, Flat = _chunks };
            // what its tiles hold, by name (#1684): the leaves' stand-ins over the region's files
            _earth.Content = WorldSource;
            // the leaves' ground in the style kit's terrain material (#1634): fog and the settings reach it as the tiles'
            FogUniforms.Apply(_earth.GroundMaterial);
            _worldMaterials = [.. _worldMaterials, _earth.GroundMaterial];
            AddChild(_earth);
        }
        else AddChild(_chunks);
        // the water (#299): queries on these tiles, waves pushed to the shaders, the underwater look;
        // --sea-state for an offline world (online the server's replaces it on join)
        World.WaterField.Bind(Ground);
        if (World.SeaStateCommand.FromArgs(OS.GetCmdlineUserArgs(), out string seaError) is { } sea) World.WaterField.SetSeaState(sea);
        else if (seaError.Length > 0) GD.PushWarning($"[water] {seaError}");
        AddChild(new World.WaterSurface { Name = "WaterSurface" });
        ApplyNearTrees();
        ApplyPhotos();
        // the last minutes of everyone in view, for the movie studio (#638)
        AddChild(new Movie.ReplayRecorder());
        // tap Alt: the mouse is free to click what is on screen, the game going on (#654)
        AddChild(new CursorToggle(() => MenuOpen?.Invoke() == true));
        Audio.Surfaces.Origin = origin;
        var chunksForAudio = _chunks;
        if (Systems.On(Systems.Audio))
        {
            // the listener is the local body's head, not the camera (#375)
            AddChild(new Audio.Ears(() => Adventure.Story.StoryCutscenePlayer.Hears ? null : LocalPlayer));   // a cutscene is heard from its camera (#2622)
            AddChild(new Audio.ReverbZones(EarNode, () => LocalPlayer?.Indoors == true, chunksForAudio)
                { Name = "ReverbZones" });
            _ambience = new Audio.Ambience(chunksForAudio, EarNode)
                { Name = "Ambience", Origin = origin, Volume = Audio.SfxBus.SliderGain(GameSettings.Current.AmbienceVolume) };
            AddChild(_ambience);
            // the hammering, vibrator, grinder, beeper, radio and crane motor of a working building site (#617)
            AddChild(new Terrain.Construction.SiteSounds(chunksForAudio, EarNode));
        }
        await Breathe();
        if (!IsInsideTree()) return;
        Report(LoadStage.BuildingWorld, 0.10f);

        // Vehicles left standing in the world. Same node path as on the server, so parking and
        // claiming work over the network; offline it just holds the nodes.
        var vehicles = Vehicles.VehicleManager.Create(this, Ground, origin);
        // seats in vehicles other players drive (#158): same path as the server's
        Vehicles.PassengerService.Create(this);
        vehicles.PlayerPositions = () =>
        {
            var at = new List<Vector3>();
            if (LocalPlayer is { } lp) at.Add(lp.GlobalPosition);
            if (GetViewport().GetCamera3D() is { } cam) at.Add(cam.GlobalPosition);
            return at;
        };
        // Radios thrown into the world and the CD library they play from, same paths as the
        // server's; the clock the CDs run on (offline: this machine's own).
        var radios = Items.RadioManager.Create(this, origin);
        radios.PlayerPositions = vehicles.PlayerPositions;
        // items dropped and thrown on the ground (#206)
        Items.DroppedItems.Create(this, origin).PlayerPositions = vehicles.PlayerPositions;
        // the UFOs' tractor beams (#861): what each peer simulates, moved when a beam holds it
        Player.TractorBeams.Create(this);
        var chunksForDrops = _chunks;
        // on the water where there is some (#299): nothing is dropped onto a lake bed
        Items.DroppedItems.GroundHeight = p => Ground is { } gr && gr.TryGetSurface(p, out float y) ? y : null;
        Audio.Hearing.Ground = Items.DroppedItems.GroundHeight;
        // every body that may hold a radio that plays (#168): the remote players and this one
        radios.Players = () =>
        {
            var all = _players?.GetChildren().OfType<FootPlayer>().ToList() ?? new List<FootPlayer>();
            if (LocalPlayer is { } me && !all.Contains(me)) all.Add(me);
            return all;
        };
        Audio.Cd.CdLibrary.Create(this, server: false);
        Audio.Cd.CdUpload.Create(this, server: false);   // a player's own file, scanned on the server (#736)
        if (Audio.Cd.CdUploadProbe.Requested) AddChild(new Audio.Cd.CdUploadProbe());
        // the radio by the pastor rat in every church (#370)
        Interiors.ChurchRadios.Create(this);
        Interiors.CinemaBooths.Create(this);   // a cinema's lights and screen (#1238)
        Interiors.Pinball.PinballTables.Create(this);   // every venue's pinball machines, played and watched (#1325)
        Interiors.Games.TableGames.Create(this);   // pool, darts, table football, the arcade's games (#1324, #1326)
        Interiors.BowlingLanes.Create(this);   // every bowling centre's games, shown on its lanes (#1323)
        Net.ClockSync.Create(this);
        Airports.Flights.AirportFlights.Create(this, server: false);   // the airports' flights (#2581)
        // group rides on the home trainer (#1467): the open ones, the one joined, its standings
        Trainer.GroupRides.Create(this).Said += Toast;
        // live stations in cars (#179): offline this machine tunes them itself
        if (Systems.On(Systems.Audio))
        {
            var webRadio = Audio.Live.WebRadio.Create(this);
            webRadio.Players = radios.Players;
            webRadio.Listener = () => Audio.Ears.Of(this) ?? LocalPlayer?.GlobalPosition;
            if (Audio.Live.WebRadioCheck.Create(() => LocalPlayer, () => _players, networked: false) is { } webRadioOffline) AddChild(webRadioOffline);
        }
        // the Africa Twin at Riddes: placed here offline, by the server online
        AddChild(new World.AfricaTwinEgg(Ground!));
        // the cars already standing in the car parks (#499); the server promotes one when it is
        // touched, every peer works the fleet out for itself from the tile and nothing is sent
        if (Systems.On(Systems.Dormant) && _chunks.Origin is { } dormantOrigin)
            AddChild(new Vehicles.DormantVehicles(Ground!, dormantOrigin));
        // the paddle steamer at the Nyon landing (#303): likewise
        AddChild(new World.SteamerBerth(Ground));
        // the timetabled CGN steamers (#379): offline the game runs them, online the server
        AddChild(new World.Steamers.SteamerService(Ground));
        AddChild(new World.Steamers.SteamerSigns());
        // jetskis and speedboats along the harbour jetties (#383): likewise
        // A320s with airstairs, the AN-124 and the freighter at the airports' stands (#422), put back a while after they are taken
        if (Systems.On(Systems.Airports))
        {
            // (before the parked ones: where there are flights those have the stands, #2606)
            if (Airports.Traffic.AirTraffic.Requested)
                Airports.Traffic.AirTraffic.Create(this, Ground!, () => GetTree().GetNodesInGroup(Player.FootPlayer.Group).OfType<Player.FootPlayer>(), server: false);
            AddChild(new World.AirportStands(Ground!));
        }
        // the airports, round the camera, this player and the bots this copy runs: their terminals (#2579), and the airfields' paint, lights and signs (#2607)
        if (Systems.On(Systems.Airports) && _earth is { } airportEarth)
        {
            void Eyes(List<Vector3> eyes)
            {
                if (GetViewport()?.GetCamera3D() is { } camera) eyes.Add(camera.GlobalPosition);
                if (LocalPlayer is { } me && IsInstanceValid(me)) eyes.Add(me.GlobalPosition);
                if (Bots.BotDirector.Instance is { } bots) foreach (var b in bots.All) eyes.Add(b.Body.GlobalPosition);
            }
            AddChild(new Airports.Terminal.AirportTerminals(Ground!, origin, Eyes, solidOnly: false, changed: airportEarth.Redress));
            AddChild(new Airports.Airfield.AirfieldLook(Ground!, origin, airportEarth.Leaves.HeightsOf, Eyes, solidOnly: false));
        }
        if (Systems.On(Systems.Airports)) AddChild(new Airports.People.AirportPeople());   // their passengers and staff (#2609)
        if (Systems.On(Systems.Airports) && _earth != null) AddChild(new Airports.Landside.AirportLandside(Ground!, origin, drawn: true, _earth.Leaves.RoadsOf));   // their kerbs, walks and signs (#2633)
        // their boards, signs and speakers (#2608)
        if (Systems.On(Systems.Airports)) AddChild(new Airports.Info.AirportInfoNode());
        // the Moon colonies' airlocks online: the server owns their cycles (#2000), at World/ColonyDoors on every peer
        AddChild(new World.Moon.ColonyDoors());
        if (World.EggProbe.Mode() is { } eggMode) AddChild(new World.EggProbe(eggMode, () => LocalPlayer, _chunks, origin));

        // Guns on the plane and helicopter. World/Combat on both sides, like World/Vehicles.
        var combat = Combat.CombatManager.Create(this, Ground, origin, server: false);
        combat.LocalPlayer = () => _onFoot ? LocalPlayer : null;

        // Building interiors: E opens a front door, and you walk through it. Same node path as the
        // server's, which plans and stores them; offline this client does both.
        if (Systems.On(Systems.Interiors))
        {
            // a leaf's buildings load by their stand-in tile's name in the earth world (#1510)
            var interiors = Interiors.InteriorManager.Create(this, WorldSource!, origin);
            interiors.LocalPlayer = () => _onFoot ? LocalPlayer : null;
            // --enter: straight into a building once spawned, or at once for a shot run's free camera (#1244)
            if (Interiors.InteriorManager.EnterTarget is { } enter)
            {
                if (CmdArgs.Has("--shot-queue") || CmdArgs.Has("--shot"))
                    GetTree().CreateTimer(3.0).Timeout += () => interiors.Enter(enter, null);
                else
                {
                    // once the body stands in the world (the spawn settled, on foot): the camera alone after a minute
                    double waited = 0;
                    void Go()
                    {
                        if (_onFoot && LocalPlayer is { } me && !SpawnPending) interiors.Enter(enter, me);
                        else if ((waited += 0.5) < 60) GetTree().CreateTimer(0.5).Timeout += Go;
                        else interiors.Enter(enter, null);
                    }
                    GetTree().CreateTimer(0.5).Timeout += Go;
                }
            }
            // a facade door is drawn only if it opens (#1766): the buildings round the camera planned in the background
            if (Interiors.DoorWarden.Wanted)
                Interiors.DoorWarden.Create(this, WorldSource!).Rebuild = tile =>
                {
                    if (_earth != null && Terrain.Leaves.LeafStandIn.IsStandIn(tile)) _earth.RefreshDoors(tile);
                    else _chunks?.RebuildTile(tile);
                };
            var chunksForDoors = _chunks;
            interiors.BuildingBodies = (tile, at, into) =>
            {
                // an earth leaf's buildings are bodies of their own per collision patch (#1704)
                if (_earth != null && Terrain.Leaves.LeafStandIn.IsStandIn(tile)) _earth.BuildingBodiesNear(at, into);
                else if (chunksForDoors.BuildingBodyAt(tile) is { } body) into.Add(body);
            };
            interiors.OccupancySink = chunksForDoors.SetOccupancy;
            interiors.OpenDoorsSink = chunksForDoors.SetOpenDoors;
            interiors.OutsideShownChanged += shown =>
            {
                // indoors with the doors shut, the whole outside world is overhead and out of sight:
                // stop drawing it. An open door shows it again, through the doorway.
                if (_chunks != null) _chunks.Visible = shown;
                vehicles.Visible = shown;
            };
        }
        // bots offline as on a server: after the interiors, which see their bodies (#1330 phase B's (a))
        if (!Launch.Networked) SetUpOfflineBots(origin);
        // a check's farm co-op on a fixture world (#494, --farmcoop E,N): the server is given the same
        Farming.FarmMarket.StandInFromArgs(source, origin);

        var environment = StyleKit.NewEnvironment();
        _worldEnvironment = new WorldEnvironment { Environment = environment };
        AddChild(_worldEnvironment);

        // which occasions are running (Halloween, Christmas…): the calendar offline, the server's
        // word online. Before the clock, which reads its sun and sky from it.
        // Without the system, the server's RPC still finds its node and is dropped there (#1890): RPCs to a missing node
        // are refused one by one with native errors, and their flood held a lean client's reliable traffic up for minutes
        if (!Systems.On(Systems.Occasions)) AddChild(new Net.SwarmOccasions { Name = Occasions.OccasionManager.NodeName });
        if (Systems.On(Systems.Occasions))
        {
            Occasions.OccasionManager.Create(this);
            // their props, dressed onto each tile as its buildings load
            AddChild(new Occasions.OccasionDecor(Ground!, origin));
            // …the creatures in the air around the camera, and their sounds
            AddChild(new Occasions.OccasionCreatures(_chunks, origin, () => GetViewport().GetCamera3D()));
            AddChild(new Occasions.OccasionAmbience(_chunks, origin, EarNode));
            // …and snow falling round the camera, except indoors and above the cloud layer (#1637)
            AddChild(new Occasions.OccasionPrecip(origin, at => Ground is { } gr && gr.TryGetSurface(at, out float y) ? y : null));
            // the UFO sightings (#863): the server's plans played back here, their beams, their landings
            Occasions.UfoSightings.Create(this, Ground!, origin, dedicated: false);
            // the festivals' closing shows (#1269 part 2): the server's start and seed played from the shared clock
            Occasions.Festivals.Fireworks.Create(this, _chunks, origin);
            Occasions.Festivals.Sechselaeuten.BooggStage.Create(this, _chunks, origin);
            Occasions.Festivals.Furcon.FurconSite.Create(this, Ground!, origin);   // the convention's banner arch and logo flags (#2342)
            Combat.SchwingRing.Create(this, _chunks, origin);
            if (Occasions.SightingShots.Dir != null) AddChild(new Occasions.SightingShots(_chunks, origin, () => LocalPlayer));
        }
        // the ski slopes' snow (#887): the weather alone offline, plus the server's word online;
        // the slopes drawn on the terrain material near the camera
        if (Systems.On(Systems.Snow))
        {
            var snow = World.Snow.SnowService.Create(this, Ground!);
            if (_worldMaterials.Length > 0)
            {
                // on the leaves under earth (#1735): their own ground material, the roads' shared one
                _pistes = new World.Snow.PisteLayer(_chunks, origin, _earth?.GroundMaterial ?? _worldMaterials[0],
                    _worldMaterials.Length > 1 ? _worldMaterials[1] : null, snow, _earth);
                AddChild(_pistes);
            }
            AddChild(new World.Snow.SlopeMarkers(Ground!, snow));
        }
        // the ski lifts (#912): the lines from the road tiles, the carriers on the shared clock
        if (Systems.On(Systems.Lifts))
        {
            var lifts = World.Ropeways.RopewayService.Create(this, () => _chunks?.Source, Ground!);
            AddChild(new World.Ropeways.RopewayLayer(lifts, _chunks));
            AddChild(new World.Snow.SlopeHud(() => LocalPlayer, Ground!));
        }
        // a sign over every bank door (#213)
        if (Systems.On(Systems.Interiors)) AddChild(new Interiors.BankSigns(_chunks));
        if (Systems.On(Systems.Interiors)) AddChild(new Interiors.VenueSigns(Ground!));   // neon over every venue (#1232)
        if (Systems.On(Systems.Interiors)) AddChild(new Interiors.VenueFronts(_chunks));   // glazed fronts of shop units and venues (#1292)
        if (Systems.On(Systems.Interiors)) AddChild(new Interiors.ShopFronts(_chunks!.Ground));   // shop signs, awnings and goods on the fronts (#2261): the tiles VenueFronts dresses
        if (Systems.On(Systems.Interiors)) AddChild(new Terrain.StreetSigns(_chunks!.Ground));   // street names, house numbers, one-way signs (#2462)
        if (Systems.On(Systems.Interiors)) AddChild(new Interiors.VenueTerraces(Ground!, WorldSource!));   // tables out front (#1243)
        if (Systems.On(Systems.Interiors)) AddChild(new ShootingRange.RangePlacement(Ground!));   // the real shooting ranges' targets, butts and firing aprons (#2407)
        if (Systems.On(Systems.Interiors)) AddChild(new World.StreetDwellers(Ground!));   // people on benches, at stops and windows (#2318)
        // the IKEA totem out by the road (#501), the same tile hook as the door signs
        if (Systems.On(Systems.Interiors)) AddChild(new Interiors.IkeaPylon(_chunks));
        // tonight's concert in each stadium (#885)
        AddChild(new Concert.ConcertDirector(Ground!));

        // the clock: sun, light colour, sky and night for every shader and the environment.
        // Off (--systems without sky): no clock, the style's fixed sun and the background colour.
        var chunksForSky = _chunks;
        if (Systems.On(Systems.Sky))
        {
            _dayNight = new World.DayNight(environment)
            {
                GroundHeight = p => Ground is { } gr && gr.TryGetHeight(p, out float y) ? y : null,
                Origin = origin,
            };
            AddChild(_dayNight);
            // the real moon in the sky (#1440), drawn under the real sun only
            AddChild(new World.MoonDisc());
            // the real sun (#1479): a disc at its place, the sky no longer draws the light
            AddChild(new World.SunDisc());
            // the stars (#1444), the real sky's too
            AddChild(new World.StarField());
            if (World.StarWatch.Requested) AddChild(new World.StarWatch());
            AddChild(new World.SkyBodies());
            // the other bodies' globes, and the Earth's from them (#1848): the earth world only
            if (_earth != null) AddChild(new World.Bodies.BodyViews(origin, () => LocalPlayer));
            AddChild(new World.Satellites());
            // the Earth from far out (#1430 H4): the coarse cube levels, when a region is there
            // (not in the fun world, a world of its own: its synthwave floor and mountains are its horizon at any height, #1648)
            // the earth world's globe is its far view, drawn from the server's pyramid too once it comes (#1656), so it is
            // there even when this copy has none of its own
            // a world left behind took its server's pyramid with it
            World.Globe.DataSource?.DropRemote();
            if (World.Globe.DataSource is { } globe && (globe.Count > 0 || _earth != null) && !WorldChoice.FunActive)
            {
                var chunksForGlobe = _chunks;
                var g = _earth != null
                    // the earth world (#1510): the globe at every altitude, down to the region's leaves
                    ? new World.Globe { Name = "Globe", Pyramid = globe, Origin = origin, Earth = true, Leaves = _earth.Leaves }
                    : new World.Globe { Name = "Globe", Pyramid = globe, Origin = origin, RealTiles = () => chunksForGlobe?.AvailableTiles, FlatWorld = chunksForGlobe };
                // the globe steps aside where a leaf is drawn whole, and is the far view at every altitude (#1629): the
                // region's leaves furnished out to the flat world's rings, in the world's own materials
                if (_earth != null)
                {
                    var globeTerrain = StyleKit.Material(MaterialRole.Terrain);
                    // the globe is the last of the earth world: it never dissolves into anything (as the leaves, #1634)
                    globeTerrain.SetShaderParameter("gives_way", false);
                    // its tiles morph into their parent level's shape before they merge (#1656)
                    globeTerrain.SetShaderParameter("globe_morph", true);
                    FogUniforms.Apply(globeTerrain);
                    _worldMaterials = [.. _worldMaterials, globeTerrain];
                    g.TerrainMaterial = globeTerrain;
                    if (_chunks is { } flat)
                    {
                        var (_, building, tree, water, _) = flat.FurnishMaterials;
                        (g.BuildingMaterial, g.TreeMaterial, g.WaterMaterial) = (building, tree, water);
                        g.FarLeafM = (flat.Lod.Rings[^1].MaxDist + 0.5) * 1000;
                        g.FarBuildingsM = (flat.Lod.BuildingMaxDist + 0.5) * 1000;
                        g.FarTreeShare = flat.Lod.TreeDensity(3);
                    }
                    _earth.TileEntered += t => { if (t.IsLeaf) g.SetLeafDrawn(t.Leaf, true); };
                    _earth.TileUnloaded += t => { if (t.IsLeaf) g.SetLeafDrawn(t.Leaf, false); };
                    _earthGlobe = g;
                }
                AddChild(g);
                AddChild(new World.Atmosphere { Name = "Atmosphere", Origin = origin });
                if (World.AltitudeReadout.Requested) AddChild(new World.AltitudeReadout { Name = "AltitudeReadout", Origin = origin });
            }
        }
        ApplySun();
        // the fun world (#1396): its sky held at dusk, the synthwave backdrop, the air rings
        if (WorldChoice.FunActive)
        {
            if (_dayNight != null) _dayNight.HourOverride = World.Fun.FunWorld.DuskHour;
            AddChild(new World.Fun.FunBackdrop(origin, environment));
            AddChild(new World.Fun.FunRings(origin, () => LocalPlayer));
        }
        // its coaster (#2585), on the course itself too (a check's fixture:fun)
        if (Systems.On(Systems.Coasters) && Systems.FixtureCourse == "fun") AddChild(World.Coasters.CoasterRide.InFunWorld(origin, draw: true));

        // cars on the roads and trains on the railway, around wherever the view is
        if (!Systems.On(Systems.Trains)) GameSettings.Current.Trains = false;   // this run only: not committed
        if (Systems.On(Systems.Traffic) || Systems.On(Systems.Trains))
        {
            // (the modes of #1060, walkers, riders and trams, are the traffic system's too)
            if (!Systems.On(Systems.Traffic)) GameSettings.Current.TrafficCars = GameSettings.Current.TrafficWalkers = GameSettings.Current.TrafficRiders = GameSettings.Current.Trams = 0;
            var obstacles = new List<(Vector3 Pos, Vector3 Vel)>();
            _traffic = new World.Traffic(_chunks, origin)
            {
                Focus = () => GetViewport().GetCamera3D()?.GlobalPosition,
                // every player it can meet — the local one, remote racers, race NPCs — with how each moves:
                // the traffic makes way for a race going through it (#85)
                // from the tick's shared snapshot, into one reused list (#221)
                Obstacles = () =>
                {
                    obstacles.Clear();
                    // not one inside a building: its room lies under the map, at the road's own east and north (#2342)
                    foreach (var s in PlayerSnapshot.Of(GetTree()))
                        if (!Interiors.InteriorManager.InInteriorSpace(s.Pos)) obstacles.Add((s.Pos, s.Vel));
                    return obstacles;
                },
            };
            // the earth world (#1636): its graphs from the leaves round the view
            if (_earth != null) _traffic.LeafRoads = _earth.Leaves.RoadsOf;
            AddChild(_traffic);
            // where the rules let a driver turn right on its red, a HUD line says so (#2228)
            AddChild(new World.RedTurnHint(() => LocalPlayer));
            // the server's traffic, where a server sends it (#2062 P3): drawn here, the local cars giving way to it
            var view = new World.TrafficView(origin);
            AddChild(view);
            World.TrafficNet.Create(this, () => System.Linq.Enumerable.Empty<Player.FootPlayer>()).View = view;
        }
        // traffic endpoints (#971): the server's list (same node path as its), every client running them on its own cars; the
        // test world's cars come from them alone (its marker beside the tiles)
        var endpoints = World.TrafficGenerators.Create(this, server: false);
        if (_traffic != null)
        {
            _traffic.Generators = endpoints;
            endpoints.Changed += _traffic.EndpointsChanged;
            string chunkDir = TerrainPaths.FindChunkDir();
            _traffic.GeneratorsOnly = System.IO.File.Exists(System.IO.Path.Combine(chunkDir, "signal_test_region.txt"));
            // the world's own endpoints (#1134: the test region's generators and destinations on every lit junction), every peer
            // reading the same file
            _traffic.LoadWorldEndpoints(Terrain.Format.TrafficEndpointsFile.Read(System.IO.Path.Combine(chunkDir, Terrain.Format.TrafficEndpointsFile.FileName)));
            _traffic.GeneratorRate = (float)(CmdArgs.Double("--traffic-rate") ?? 1.0);
            // the timetabled buses' and trams' lines (#2064, #2070): transit_lines.json beside the tiles, every client reading the
            // same file (--transit-dir <dir>: another folder's, a probe's lines over tiles it must not write)
            var lines = World.BusLinesFromTransit.Load(TerrainPaths.FindTransitDirs(chunkDir));
            World.Traffic.BusLines = lines.Where(l => l.Mode == Terrain.Format.TransitMode.Bus).ToList();
            World.Traffic.TramLines = lines.Where(l => l.Mode == Terrain.Format.TransitMode.Tram).ToList();
            World.Traffic.TrainLines = lines.Where(l => l.Mode == Terrain.Format.TransitMode.Train).ToList();
        }
        if (Systems.On(Systems.Npcs) && World.NpcWatch.FromArgs() is { } npcWatch) AddChild(npcWatch);
        if (_traffic != null && World.TrafficProbe.ParseArgs() is { Requested: true } tcheck)
        {
            World.Traffic.NoteLeaders = true;   // (#2299) the contact line's note of the car ahead
            var tcam = new Camera3D { Name = "TrafficCam", Far = GameSettings.Current.CameraFar };
            AddChild(tcam);
            tcam.MakeCurrent();
            Ground?.AddAnchor(tcam);
            var (tE, tN) = SpawnPoint.ParseTarget(Launch);
            tcam.Position = origin.ToWorld(tE, tN, 600);
            AddChild(new World.TrafficProbe(_traffic, tcam, tcheck.Shot)
                { Origin = origin });
        }

        // the timetabled buses (#2064) or trams (#2070, --tramcheck): an hour of their line, its own camera
        if (_traffic != null && World.BusProbe.ParseArgs() is { Requested: true } bcheck)
        {
            var bcam = new Camera3D { Name = "BusCam", Far = GameSettings.Current.CameraFar };
            AddChild(bcam);
            bcam.MakeCurrent();
            Ground?.AddAnchor(bcam);
            var (bE, bN) = SpawnPoint.ParseTarget(Launch);
            bcam.Position = origin.ToWorld(bE, bN, 600);
            AddChild(new World.BusProbe(_traffic, bcam, origin, bcheck.Shot));
        }

        var chunks = _chunks;
        var cache = _cache;
        // The verification tools that start in place of a spawn, in the order they are tried: one list
        // says both whether one runs (placedByTool) and how it starts (at the end of _Ready).
        ToolRun[] tools =
        {
            new(() => World.TrafficProbe.ParseArgs().Requested, ToolAnchor.Own, null),   // started above, with its own camera
            new(() => World.BusProbe.ParseArgs().Requested, ToolAnchor.Own, null),   // started above, with its own camera
            // pure analysis: it loads the tiles it needs itself, so it neither waits for streaming
            // nor cares where the spectator is
            new(() => Gpx.Cinema.CinemaProbe.ParseArgs() != null, ToolAnchor.Own, _ => new Gpx.Cinema.CinemaProbe(
                Gpx.Cinema.CinemaProbe.ParseArgs()!, origin, streamedSource, manifest.Tiles.Select(t => t.Id).ToHashSet())),
            new(() => Vehicles.VehicleProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Vehicles.VehicleProbe(chunks, origin, Vehicles.VehicleProbe.ParseArgs().Shot)),
            new(() => Loot.GatherProbe.ParseArgs().Requested, ToolAnchor.Dropped,
                k => new Loot.GatherProbe(chunks, origin, k.Gathering, k.Items, Loot.GatherProbe.ParseArgs().Shot)),
            new(() => Birds.BirdProbe.ParseArgs().Requested, ToolAnchor.Dropped,
                k => new Birds.BirdProbe(Ground!, origin, k.Birds, k.Items, Birds.BirdProbe.ParseArgs().Shot)),
            // tables only: no terrain wanted, and quitting mid-stream races the tile workers
            new(() => Loot.LootProbe.ParseArgs() != null, ToolAnchor.Dropped, _ => new Loot.LootProbe(cache, chunks, Loot.LootProbe.ParseArgs()!.Value)),
            new(() => Interiors.InteriorProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Interiors.InteriorProbe(Ground!, origin, cache, Interiors.InteriorProbe.ParseArgs().Shot)),
            new(() => Interiors.DoorWatchProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Interiors.DoorWatchProbe(chunks, origin, Interiors.DoorWatchProbe.ParseArgs().Shot)),
            new(() => Interiors.GarageLinkProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Interiors.GarageLinkProbe(chunks, origin, Interiors.GarageLinkProbe.ParseArgs().Shot)),
            new(() => Birds.BirdStrikeProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                k => new Birds.BirdStrikeProbe(chunks, origin, k.Birds, Birds.BirdStrikeProbe.ParseArgs().Shot)),
            new(() => Combat.CombatProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Combat.CombatProbe(chunks, origin, Combat.CombatProbe.ParseArgs().Shot)),
            // the shuttle's mission at Geneva, filmed (#1497)
            new(() => ShuttleFilm.Requested, ToolAnchor.AtTarget, _ => new ShuttleFilm(chunks, origin)),
            new(() => FlightCheckProbe.ParseArgs() != null, ToolAnchor.AtTarget, _ =>
            {
                var f = FlightCheckProbe.ParseArgs()!.Value;
                return new FlightCheckProbe(chunks, origin, f.Kind, f.Shot, Ground);
            }),
            new(HitboxProbe.Requested, ToolAnchor.Own, _ => new HitboxProbe(chunks, origin)),
            // the earth world on real leaves (#1510): collision, streaming and the re-anchor
            new(Terrain.Earth.EarthCheck.Requested, ToolAnchor.AtTarget, _ => EarthCheckFor(origin)),
            // the doors round the start against their buildings, far from Switzerland too (#1799)
            new(() => Interiors.DoorFrameCheck.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Interiors.DoorFrameCheck(Ground!, origin, Interiors.DoorFrameCheck.ParseArgs().Shot)),
            // every drawn door opens: the warden left out those with no doorway inside (#1766)
            new(Interiors.DoorWardenCheck.Requested, ToolAnchor.AtTarget, _ => new Interiors.DoorWardenCheck(Ground!, origin)),
            // the fill far away (another face, Asia) against the globe round it (#1800)
            new(Terrain.Earth.FarFillCheck.Requested, ToolAnchor.AtTarget, _ => new Terrain.Earth.FarFillCheck(Ground!, origin,
                () => _earthGlobe != null && IsInstanceValid(_earthGlobe) ? _earthGlobe : null, () => _earth != null && EarthIdle, () => EarthStatus,
                () => _earth?.Leaves.Pyramid)),
            // G2 D's bar (#1710): no pop at a re-anchor; a long drive and a long flight across many
            new(ReanchorCheck.Requested, ToolAnchor.AtTarget, _ => ReanchorCheckFor(origin)),
            new(LongDriveCheck.Requested, ToolAnchor.AtTarget, _ => new LongDriveCheck(Ground!, origin, _earth == null ? null : _earth.Leaves.RoadsOf)),
            new(LongFlightCheck.Requested, ToolAnchor.AtTarget, _ => new LongFlightCheck(Ground, origin)),
            // the spectator's view across many turning re-anchors: level, no snap at the next look (#1800)
            new(SpectatorTurnCheck.Requested, ToolAnchor.AtTarget, _ => new SpectatorTurnCheck(_spectator!, origin)),
            // the player's own camera across the earth ground's re-anchor, on foot and in a car (#1763)
            new(ReanchorCamCheck.Requested, ToolAnchor.AtTarget, _ => new ReanchorCamCheck(Ground!, origin)),
            new(SyncProbe.Requested, ToolAnchor.AtTarget, _ => new SyncProbe(chunks, origin)),
            new(MantleProbe.Requested, ToolAnchor.AtTarget, _ => new MantleProbe(chunks, origin)),
            new(SlopeWalkProbe.Requested, ToolAnchor.AtTarget, _ => new SlopeWalkProbe(Ground!, _earth == null ? chunks : null, origin)),
            // the far horizon at its corners, across origin shifts (#1429)
            new(Terrain.HorizonCheck.Requested, ToolAnchor.AtTarget, _ => new Terrain.HorizonCheck(chunks, origin)),
            new(Terrain.SpaceBandCheck.Requested, ToolAnchor.AtTarget, _ => new Terrain.SpaceBandCheck(chunks, origin)),
            // the ground gameplay asks, against the streamer's own answers, and its cost (#1532)
            // the real shooting ranges' layout, models and placement on the fixture's tiles (#2407)
            new(ShootingRange.RangeCheck.Requested, ToolAnchor.AtTarget, _ =>
            {
                if (!ShootingRange.RangeRayCheck.Requested()) return new ShootingRange.RangeCheck(Ground!, origin);
                FreeSpectator();
                return new ShootingRange.RangeRayCheck(Ground!, origin, _spectator!,
                    () => _earth != null ? EarthIdle : chunks.SettledNear(_spectator!.GlobalPosition, 2) && chunks.CompleteNear(_spectator.GlobalPosition, 2),
                    p => _earth == null || _earth.IsReal(Terrain.Format.CubeKey.FromEcef(p, Terrain.Leaves.LeafFrames.LeafLevel)));
            }),
            new(Terrain.WorldGroundCheck.Requested, ToolAnchor.AtTarget, _ => new Terrain.WorldGroundCheck(Ground!, chunks, _earth, origin)),
            // a GPX course drawn and run where it belongs, across origin shifts (#1429)
            new(Gpx.GpxCheck.Requested, ToolAnchor.AtTarget, _ => new Gpx.GpxCheck(Ground!, origin)),
            // the replay mode itself, its route survey, road snap and export, on the world's ground (#1752)
            new(Gpx.ReplayCheck.Requested, ToolAnchor.AtTarget, _ => new Gpx.ReplayCheck(Ground!, origin, () => _gpx,
                path => { _gpx!.Load(path); EnterMode(GameMode.GpxReplay); })),
            new(VoidProbe.Requested, ToolAnchor.AtTarget, _ => new VoidProbe(Ground!, origin)),
            new(() => RoadPerfProbe.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                var roadPerf = RoadPerfProbe.ParseArgs()!.Value;
                return new RoadPerfProbe(roadPerf.Dir, roadPerf.Label);
            }),
            new(RoadStandProbe.Requested, ToolAnchor.AtTarget, _ => new RoadStandProbe(chunks, origin)),
            new(() => DriveProbe.ParseArgs().Requested, ToolAnchor.AtTarget, _ =>
            {
                var d = DriveProbe.ParseArgs();
                return new DriveProbe(chunks, origin, d.Shot, d.Car, d.Seconds, Ground);
            }),
            new(() => World.ArrivalProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new World.ArrivalProbe(chunks, origin, World.ArrivalProbe.ParseArgs().Prefix)),
            new(() => World.TreeCheck.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new World.TreeCheck(chunks, origin, World.TreeCheck.ParseArgs().Shot)),
            // the trees on the ground, drawn and as their tiles hold them, before and after a flight across re-anchors (#1776)
            new(() => World.TreeSeatCheck.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new World.TreeSeatCheck(Ground!, origin, World.TreeSeatCheck.ParseArgs().Shot)),
            new(() => TruckProbe.Requested, ToolAnchor.AtTarget, _ => new TruckProbe(chunks, origin)),
            // the pit of a building site driven, walked and dropped into (#619)
            new(() => Terrain.Construction.PitCheck.Requested, ToolAnchor.AtTarget, _ => new Terrain.Construction.PitCheck(chunks, origin, Ground, _earth)),
            // the fun course's ski slope and marina boats, on either frame (#1735)
            new(World.Snow.PisteCheck.Requested, ToolAnchor.AtTarget, _ => new World.Snow.PisteCheck(Ground!, origin, World.Snow.PisteCheck.ParseArgs().Shot)),
            new(() => Terrain.ParkingProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Terrain.ParkingProbe(chunks, origin, Terrain.ParkingProbe.ParseArgs().Shot, Ground)),
            new(() => Vehicles.WakeProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
                _ => new Vehicles.WakeProbe(chunks, origin, Vehicles.WakeProbe.ParseArgs().Shot, Ground)),
            // the anchor on the spawn, so the tile under the rider arrives with collision: without
            // it the probe drops through an empty world and measures gravity
            // creative flight with the boost held, frame times and what the earth world spent in the worst (#1773)
            new(() => CreativeFlyProbe.Requested, ToolAnchor.AtTarget, _ => new CreativeFlyProbe(Ground, origin, _earth)),
            new(() => RideProbe.ParseArgs() != null, ToolAnchor.AtTarget, _ =>
            {
                var r = RideProbe.ParseArgs()!.Value;
                return new RideProbe(chunks, origin, r.Kind, r.Seconds, r.Shot, Ground);
            }),
            new(() => TunnelProbe.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                var probe = TunnelProbe.ParseArgs()!;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                double e = double.Parse(probe[0], inv), n = double.Parse(probe[1], inv);
                // park the anchor on the portal so its chunk streams in with collision
                _spectator!.Position = origin.ToWorld(e, n, 1200);
                return new TunnelProbe(chunks, origin, e, n, double.Parse(probe[2], inv));
            }),
            new(() => Terrain.WaterProbe.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                var w = Terrain.WaterProbe.ParseArgs()!;
                // the anchor on the point, so its tile streams in with collision
                _spectator!.Position = origin.ToWorld(w[0], w[1], 1200);
                return new Terrain.WaterProbe(Ground!, origin, w[0], w[1], w[2], w.Length > 3 ? w[3] : 0);
            }),
            new(() => World.SkyShot.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                // the sun, the moon or the light's direction from a height (#1798)
                var s = World.SkyShot.ParseArgs()!;
                FreeSpectator();
                return new World.SkyShot(_spectator!, origin, s[0],
                    float.Parse(s[1], System.Globalization.CultureInfo.InvariantCulture), s[2]);
            }),
            new(() => World.TerminatorCheck.Requested, ToolAnchor.Own, _ =>
            {
                // the terminator, the sky and north from 400 and 20,000 km against NOAA (#1845)
                FreeSpectator();
                return new World.TerminatorCheck(_spectator!, origin, () => _earth == null || EarthIdle);
            }),
            new(() => FlightProbe.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                var fly = FlightProbe.ParseArgs()!;
                // --flyinput flies it by its own controls (#1796)
                if (!CmdArgs.Has("--flyinput")) FreeSpectator();
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                return new FlightProbe(_spectator!, chunks,
                    new Vector3(float.Parse(fly[0], inv), float.Parse(fly[1], inv), float.Parse(fly[2], inv)),
                    float.Parse(fly[3], inv), float.Parse(fly[4], inv), double.Parse(fly[5], inv))
                { Status = () => EarthStatus };
            }),
            // the globe's pops on a climb from the ground to orbit (#1656)
            new(() => World.GlobeClimb.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                var c = World.GlobeClimb.ParseArgs()!;
                FreeSpectator();
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                return new World.GlobeClimb(_spectator!, origin, double.Parse(c[0], inv), double.Parse(c[1], inv), double.Parse(c[2], inv))
                {
                    HoldS = c.Length > 3 ? double.Parse(c[3], inv) : World.GlobeClimb.DefaultHoldS,
                };
            }),
            new(() => StreetFlight.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                var (speed, seconds) = StreetFlight.ParseArgs()!.Value;
                FreeSpectator();
                return new StreetFlight(_spectator!, chunks, origin, speed, seconds);
            }),
#if TRAILER
            // the trailer (#706): stages and films its shots, moving the spectator camera from place to place
            new(() => Trailer.TrailerDirector.Requested, ToolAnchor.Own, _ =>
            {
                FreeSpectator();
                return new Trailer.TrailerDirector(_spectator!, chunks, origin) { RunCommand = line => _chat?.Send(line) };
            }),
#endif
            new(() => ShotRunner.ParseArgs() != null, ToolAnchor.Own, _ =>
            {
                var shot = ShotRunner.ParseArgs()!;
                FreeSpectator();
                // InvariantCulture: this project is developed on a fr-CH machine where the
                // default decimal separator would reject "1500.5"
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                return new ShotRunner(_spectator!,
                    new Vector3(float.Parse(shot[0], inv), float.Parse(shot[1], inv), float.Parse(shot[2], inv)),
                    float.Parse(shot[3], inv), float.Parse(shot[4], inv), double.Parse(shot[5], inv), shot[6])
                {
                    Origin = _worldOrigin,
                    // settled on the tiles, not a fixed time (#924), as the trailer director stages
                    TilesComplete = at => _earth != null ? EarthIdle : (chunks.SettledNear(at, 3) && chunks.CompleteNear(at, 3)),
                    TilesStatus = () => EarthStatus,
                };
            }),
            // --oldphoto (#2639): a queue of one, from an old photo's stand
            new(() => ShotRunner.ParseQueueArg() != null || OldPhotoShot.Requested != null, ToolAnchor.Own, _ =>
            {
                FreeSpectator();
                var runner = ShotRunner.ForQueue(_spectator!, ShotRunner.ParseQueueArg() ?? OldPhotoShot.Queue(OldPhotoShot.Requested!, _worldOrigin!), _worldOrigin);
                runner.GroundHeight = at => Ground is { } gr && gr.TryGetSurface(at, out float h) ? h : null;
                runner.TilesComplete = at => _earth != null ? EarthIdle : (chunks.SettledNear(at, 3) && chunks.CompleteNear(at, 3));
                runner.TilesStatus = () => EarthStatus;
                runner.RunCommand = line => _chat?.Send(line);
                runner.SpawnPuppet = spec => { if (_worldOrigin != null) Movie.FilmPuppet.Spawn(this, _worldOrigin, spec); };
                return runner;
            }),
        };
        // Start somewhere with something to look at, not at the world origin: after a
        // large import that is usually empty space. "--at E,N" overrides it (LV95 metres).
        // --shot and --probe place the camera themselves, and a spawn drop would fight
        // them for the height.
        bool placedByTool = tools.Any(t => t.Requested());
        // --wheelwatch spawns normally, but must not grab the pointer either
        MouseCapture.Disabled |= Player.WheelProbe.WatchRole != null;
        // a check running in a window must leave the pointer to whoever is using the machine
        MouseCapture.Disabled |= placedByTool;

        _spectator = new SpectatorCamera { Name = "SpectatorCamera" };
        AddChild(_spectator);
        Ground?.AddAnchor(_spectator);

        if (!placedByTool)
        {
            var (spawnE, spawnN) = SpawnPoint.ParseTarget(Launch);
            AddChild(_spawn = new SpawnPoint(_spectator, Ground!, origin, spawnE, spawnN) { StillLoading = EarthLoading, AwaitsGround = EarthAwaits });
        }

        // The teleporter resolves what to move at the moment of the jump — fly camera, local
        // player, or the networked player — rather than capturing one target at startup.
        _teleporter = new Teleporter(Ground!, origin)
        {
            ActiveTarget = () => _onFoot && LocalPlayer is { } player ? player : _spectator,
            Networked = () => _networked,
            StillLoading = EarthLoading,
            AwaitsGround = EarthAwaits,
        };
        _teleporter.Refused += Toast;
        AddChild(_teleporter);

        // home-trainer trainings (#901): the hardware link, and the session the phone's Training app starts
        var trainer = new Trainer.TrainerLink { Name = Trainer.TrainerLink.NodeName };
        trainer.Said += Toast;
        AddChild(trainer);
        var training = new Trainer.TrainingSession(_chunks, origin, () => LocalPlayer);
        training.Said += Toast;
        AddChild(training);

        // M opens the teleport search over any town that has terrain
        _places = PlaceSearchUi.Create(_teleporter);
        AddChild(_places);
        // a region published beside the leaves reached through the place search (#2236)
        if (RegionTravelCheck.Requested && _worldOrigin is { } travelOrigin) AddChild(new RegionTravelCheck(this, travelOrigin));

        // R picks what you travel as. Same rule as the teleporter: the player node is resolved
        // at the moment of the press, because in multiplayer it is spawned by the server and
        // replaced on a reconnect — holding one from startup would move a node nobody controls.
        _rides = RideUi.Create();
        _rides.ActivePlayer = () => _onFoot ? LocalPlayer : null;
        AddChild(_rides);

        // T in a stopped car at a garage: the tuning menu (GarageUi.GarageNear says where garages are):
        // in front of one, or parked inside it
        Vehicles.GarageUi.GarageNear = pos =>
            Interiors.DoorIndex.Nearest(pos, 8f, Terrain.Format.BuildingKind.Garage) != null
            || Interiors.InteriorManager.Instance?.LayoutAt(pos)?.DressedKind() == Terrain.Format.BuildingKind.Garage;
        _garage = Vehicles.GarageUi.Create();
        _garage.ActivePlayer = () => _onFoot ? LocalPlayer : null;
        AddChild(_garage);
        if (Player.GarageProbe.ParseArgs() is { } garageRole) AddChild(new Player.GarageProbe(garageRole, () => LocalPlayer));
        // a forklift forks a hall pallet and sets it down in the yard; the other client watches (#583)
        if (Items.PalletNetProbe.ParseArgs() is { } palletRole) AddChild(new Items.PalletNetProbe(palletRole, () => LocalPlayer));
        if (Player.HeavyNetProbe.ParseArgs() is { } heavyRole) AddChild(new Player.HeavyNetProbe(heavyRole, () => LocalPlayer));
        if (Player.CrashNetProbe.ParseArgs() is { } crashRole) AddChild(new Player.CrashNetProbe(crashRole, () => LocalPlayer));
        if (Player.PassengerProbe.ParseArgs() is { } passengerRole) AddChild(new Player.PassengerProbe(passengerRole, () => LocalPlayer));
        if (Player.DeckProbe.ParseArgs() is { } deckRole) AddChild(new Player.DeckProbe(deckRole, () => LocalPlayer));
        if (Player.ExitProbe.Requested) AddChild(new Player.ExitProbe(() => LocalPlayer));
        if (Audio.EarsProbe.Requested) AddChild(new Audio.EarsProbe(() => LocalPlayer));
        if (Items.RadioPanelProbe.Requested) AddChild(new Items.RadioPanelProbe(() => LocalPlayer));
        if (Player.EmoteWheelProbe.Requested) AddChild(new Player.EmoteWheelProbe(() => LocalPlayer));
        if (Concert.PogoProbe.Requested) AddChild(new Concert.PogoProbe(() => LocalPlayer));
        if (Concert.SingProbe.Requested) AddChild(new Concert.SingProbe(() => LocalPlayer));
        if (Player.SitProbe.Requested) AddChild(new Player.SitProbe(() => LocalPlayer));
        if (Player.ChairProbe.Requested) AddChild(new Player.ChairProbe(() => LocalPlayer));
        if (Concert.ConcertDeskProbe.Requested) AddChild(new Concert.ConcertDeskProbe(() => LocalPlayer));
        if (Concert.ConcertHardProbe.Requested) AddChild(new Concert.ConcertHardProbe(() => LocalPlayer));
        if (Concert.ConcertEmojiProbe.Requested) AddChild(new Concert.ConcertEmojiProbe(() => LocalPlayer));
        if (Concert.ConcertDanceProbe.Requested) AddChild(new Concert.ConcertDanceProbe(() => LocalPlayer));
        if (Concert.ConcertStageProbe.Requested) AddChild(new Concert.ConcertStageProbe(() => LocalPlayer));
        if (Concert.ConcertCamProbe.Requested) AddChild(new Concert.ConcertCamProbe(() => LocalPlayer, () => GetNodeOrNull<ChatManager>(ChatManager.NodeName)));
        if (Phone.PhoneProbe.Requested) AddChild(new Phone.PhoneProbe(() => LocalPlayer));
        if (Trainer.TrainingProbe.Requested && _chunks != null && _worldOrigin != null) AddChild(new Trainer.TrainingProbe(() => LocalPlayer, _chunks, _worldOrigin));
        if (SpectatorSwitchCheck.Requested) AddChild(new SpectatorSwitchCheck(() => LocalPlayer, () => _spectator));
        if (EnterSpectatorCheck.Requested) AddChild(new EnterSpectatorCheck(() => LocalPlayer, () => _spectator));
        if (NearBaseCheck.Requested) AddChild(new NearBaseCheck(() => _spectator));
        if (SpaceLandingCheck.Requested && Ground is { } landGround) AddChild(new SpaceLandingCheck(() => LocalPlayer, () => _spectator, ToggleMode, landGround));
        if (Phone.PhoneVrProbe.Requested) AddChild(new Phone.PhoneVrProbe(() => LocalPlayer));
        if (Items.SparkleProbe.Requested) AddChild(new Items.SparkleProbe(() => LocalPlayer));
        if (Items.RadioFocusProbe.Requested) AddChild(new Items.RadioFocusProbe(() => LocalPlayer));
        if (Items.BeatFieldProbe.Requested) AddChild(new Items.BeatFieldProbe(() => LocalPlayer));
        if (World.WaterCheck.Requested) AddChild(new World.WaterCheck(() => LocalPlayer));
        if (World.SignalNetProbe.Requested) AddChild(new World.SignalNetProbe(server: false));
        // boarding the vehicles the server runs on lines (#2105); offline this world is the server and its players are its own
        World.TransitService.Create(this, () => GetTree().GetNodesInGroup(Player.FootPlayer.Group).OfType<Player.FootPlayer>());
        // who drives which timetabled train trip (#76 T3): the same path on the server and every client
        World.TrainService.Create(this, () => GetTree().GetNodesInGroup(Player.FootPlayer.Group).OfType<Player.FootPlayer>());
        if (Player.TrainServiceCheck.Requested) AddChild(new Player.TrainServiceCheck(() => LocalPlayer, () => Stage == LoadStage.Ready));
        if (Player.TrainServiceNetCheck.Role?.Split(',')[0] == "B") AddChild(new Player.TrainServiceNetCheck(() => GetTree().GetNodesInGroup(Player.FootPlayer.Group).OfType<Player.FootPlayer>()));
        if (World.TransitCheck.Role is { } transitRole and not "server") AddChild(new World.TransitCheck(transitRole, () => LocalPlayer));
        if (World.BoardCheck.Role is { } boardRole and not "server") AddChild(new World.BoardCheck(boardRole, () => _onFoot ? LocalPlayer : null));
        if (World.TrafficNetCheck.Role is { } trafficRole and not "server") AddChild(new World.TrafficNetCheck(trafficRole, () => LocalPlayer));
        if (Net.TrafficNetProto.Requested) AddChild(new Net.TrafficNetProto(server: false));
        if (_earth != null && Terrain.Earth.FillAgreeProbe.Point is var (fillE, fillN)) AddChild(new Terrain.Earth.FillAgreeProbe(_earth, server: false, fillE, fillN));
        if (_earth != null && Terrain.Earth.DressCheck.Stop is var (dressE, dressN)) AddChild(new Terrain.Earth.DressCheck(_earth, server: false, dressE, dressN));
        if (Player.BoatCheck.Role is { } boatRole) AddChild(new Player.BoatCheck(boatRole, () => LocalPlayer));
        if (Player.BoatTrailerCheck.Role is { } trailerRole) AddChild(new Player.BoatTrailerCheck(trailerRole, () => LocalPlayer));
        if (Player.TractorCheck.Role is { } tractorRole) AddChild(new Player.TractorCheck(tractorRole, () => LocalPlayer));
        if (Player.SteamerCheck.Role is { } steamerRole) AddChild(new Player.SteamerCheck(steamerRole, () => LocalPlayer));
        if (World.Steamers.SteamerLineCheck.Requested) AddChild(new World.Steamers.SteamerLineCheck(() => LocalPlayer));
        if (World.RailSwitchShots.Arg is { Requested: true } switchShots) AddChild(new World.RailSwitchShots(switchShots.Dir));
        if (World.TunnelShots.Arg is { Requested: true } tunnelShots) AddChild(new World.TunnelShots(tunnelShots.Dir, () => _chunks));   // #2193
        if (Player.SwimCheck.Requested) AddChild(new Player.SwimCheck(() => LocalPlayer));
        if (Player.ClimbCheck.Requested) AddChild(new Player.ClimbCheck(() => LocalPlayer));   // #1225
        if (Items.Fishing.FishProbe.Requested) AddChild(new Items.Fishing.FishProbe(() => LocalPlayer));
        if (Player.CabinCheck.Requested) AddChild(new Player.CabinCheck(() => LocalPlayer));
        if (Player.ShuttleAboardCheck.Requested) AddChild(new Player.ShuttleAboardCheck(() => LocalPlayer));
        if (Player.FreighterCheck.Requested) AddChild(new Player.FreighterCheck(() => LocalPlayer));
        if (Player.An124Check.Requested) AddChild(new Player.An124Check(() => LocalPlayer));
        if (Player.HoldCheck.Requested) AddChild(new Player.HoldCheck(() => LocalPlayer));
        if (Player.AirstairsCheck.Requested) AddChild(new Player.AirstairsCheck(() => LocalPlayer));
        if (World.AirportCheck.Requested) AddChild(new World.AirportCheck(() => LocalPlayer));
        if (Airports.Traffic.AirTrafficShots.Requested) AddChild(new Airports.Traffic.AirTrafficShots(() => LocalPlayer));
        if (Airports.Traffic.AirTrafficCheck.Role is { } airRole and not "server") AddChild(new Airports.Traffic.AirTrafficCheck(airRole, () => LocalPlayer));
        if (Airports.Airfield.AirfieldCheck.Requested) AddChild(new Airports.Airfield.AirfieldCheck(() => LocalPlayer, () => Ground));
        if (World.AirportSitesCheck.Requested) AddChild(new World.AirportSitesCheck());   // #2580

        // The inventory is this machine's, not the player node's: it outlives a respawn or a
        // reconnect, and the player it acts on is resolved per frame like the picker's. One save per
        // server (Launch.Networked), the shared offline one otherwise (#1100). A check gets a
        // scratch one, the starter kit never saved: the player's own save is neither changed by it
        // nor fills up and fails it with "No room" (#932). Every verification tool (placedByTool)
        // does; the probes started further down are listed.
        var inventory = placedByTool || Items.InventoryUiProbe.Requested || Items.EconomyProbe.Password != null
            || Net.TransferProbe.Role != null || Items.SwissNetProbe.Role != null || Player.AuraNetProbe.Role != null || Items.BeatFieldProbe.Requested || Player.TractorCheck.Role != null
            || Loot.LootSyncProbe.Role != null || Loot.LockSyncProbe.Role != null || Interiors.LiftSyncProbe.Role != null || Interiors.RoomDoorProbe.Requested || Interiors.HallCarProbe.Role != null || Loot.BankProbe.Role != null || Net.IdsNetProbe.Role != null
            || Items.PlacedProbe.Role != null || Birds.BirdNetProbe.Role != null || Birds.PigeonNetProbe.Role != null || Player.UfoNetProbe.Role != null || Player.OrbitNetProbe.Role != null || World.Bodies.MoonNetProbe.Role != null || World.Moon.ColonyNetProbe.Role != null || Trainer.GroupRideNetProbe.Role != null || Player.ShuttleNetProbe.Role != null || Player.AirlinerNetProbe.Role != null || Player.StairsNetProbe.Role != null || Player.ExcavatorNetProbe.Role != null || Items.SitePalletNetProbe.Role != null || Loot.YardLootNetProbe.Role != null || Terrain.Construction.CraneNetProbe.Role != null || Items.BedNetProbe.Role != null || Player.HoldNetProbe.Role != null || Player.FreighterNetProbe.Role != null || Player.An124NetProbe.Role != null || Items.PhotoProbe.Requested || Items.UseAnimProbe.Role != null || Avatar.FursuitNetProbe.Role != null
            || Items.ShotgunProbe.Role != null || Items.PlantProbe.Role != null || Items.DropCheck.Requested
            || Items.PvpProbe.Role != null || Bots.BotProbe.Role != null || Bots.BotIndoorProbe.Role != null || BattleRoyale.BrBotProbe.Requested || Bots.BotFilmProbe.Requested || Bots.ShuttleBotNetProbe.Requested || BattleRoyale.BrProbe.Role != null || Items.InteractCheck.Requested || Items.RadioPanelProbe.Requested
            || ShootingRange.RangeNetProbe.Role != null || ShootingRange.RangePlayShots.Role != null || Items.BonkCheck.Requested || Build.BuildProbe.Requested || Build.BuildNetProbe.Role != null || Build.GadgetProbe.Requested || Build.GadgetNetProbe.Role != null || BattleRoyale.PrefabProbe.Requested || Crafting.CampfireProbe.Requested || Items.TelescopeProbe.Requested || Items.TelescopeNetProbe.Role != null || Crafting.CampfireNetProbe.Role != null || Loot.ShopProbe.Role != null || Player.SwimCheck.Requested || SpectatorSwitchCheck.Requested || Items.Fishing.FishProbe.Requested || Items.Fishing.FishNetProbe.Role != null || Player.SwimNetProbe.Role != null || Player.ClimbNetProbe.Role != null || Player.BoatNetProbe.Role != null || Player.SteamerNetProbe.Role != null || Vehicles.ParkingNetProbe.Mode() != null
            || World.ContainerNetProbe.Role != null || Adventure.AdventureCheck.Requested || Adventure.AdventureNetProbe.Role != null
            || Adventure.Alcohol.AlcoholCheck.Requested || Adventure.Alcohol.AlcoholNetProbe.Role != null || Occasions.Festivals.Furcon.FurconNetProbe.Role != null || Occasions.Festivals.Furcon.FurconOutsideNetProbe.Role != null || Occasions.Festivals.Furcon.FurconStageProbe.Requested || Occasions.Festivals.Furcon.FurconStageNetProbe.Role != null || Occasions.Festivals.Furcon.FurconHostNetProbe.Role != null || Occasions.Festivals.Furcon.FurconDealersProbe.Requested || Occasions.Festivals.Furcon.FurconDealersNetProbe.Role != null || Interiors.InteractAimProbe.Requested || Occasions.Festivals.Furcon.FurconBarProbe.Requested || Occasions.Festivals.Furcon.FurconSongProbe.Requested || Occasions.Festivals.Furcon.FurconDanceProbe.Requested || Occasions.Festivals.Furcon.FurconBotsProbe.Requested || Occasions.Festivals.Furcon.FurconBotsNetProbe.Role != null || Occasions.Festivals.Furcon.FurconDeskProbe.Requested
            || Occasions.Festivals.Furcon.FurconDashboardProbe.Requested || Occasions.Festivals.Furcon.FurconDashboardNetProbe.Role != null
            || Occasions.Birthdays.BirthdayCheck.Requested || Occasions.Birthdays.BirthdayNetProbe.Role != null
            || Occasions.Festivals.Chalanda.ChalandaCheck.Requested || Occasions.Festivals.Chalanda.ChalandaNetProbe.Role != null
            || Occasions.Festivals.Escalade.EscaladeCheck.Requested || Occasions.Festivals.Escalade.EscaladeNetProbe.Role != null
            || Occasions.Festivals.Zibelemaerit.ZibeleCheck.Requested || Occasions.Festivals.Zibelemaerit.ZibeleNetProbe.Role != null
            || Occasions.Festivals.MontreuxJazz.JazzCheck.Requested || Occasions.Festivals.MontreuxJazz.JazzNetProbe.Role != null
            || Occasions.Festivals.Fasnacht.FasnachtCheck.Requested || Occasions.Festivals.Fasnacht.FasnachtNetProbe.Role != null
            || Occasions.Festivals.Sechselaeuten.SechselaeutenCheck.Requested || Occasions.Festivals.Sechselaeuten.SechselaeutenNetProbe.Role != null
            || Occasions.Festivals.August1.August1Check.Requested || Occasions.Festivals.August1.August1NetProbe.Role != null
            || Occasions.Festivals.Christmas.ChristmasCheck.Requested || Occasions.Festivals.Christmas.ChristmasNetProbe.Role != null
            || Adventure.Rewards.RewardCheck.Requested || Adventure.Rewards.RewardNetProbe.Role != null || World.Locate.LocateNetProbe.Role != null
            || Interiors.SiteOfficeNetProbe.Role != null || Interiors.SiteUpperNetProbe.Role != null || Interiors.CinemaNetProbe.Role != null || Interiors.BowlingNetProbe.Role != null || Interiors.Pinball.PinballNetProbe.Role != null || Interiors.Games.Pool.PoolNetProbe.Role != null || Interiors.Games.TableNetProbe.Role != null
            || Player.TractorNetProbe.Role != null || Farming.FarmProbe.Requested || Farming.HandFarmCheck.Requested || Farming.FarmNetProbe.Role != null || Farming.SellNetProbe.Role != null || Farming.CoopNetProbe.Role != null
            ? Items.Inventory.Scratch() : Items.Inventory.Load(Launch.Networked ? Launch.Endpoint : null);
        if (Crafting.CampfireProbe.Requested || Crafting.CampfireNetProbe.Role != null) Crafting.CampfireProbe.Stock(inventory);
        if (Items.PlantProbe.Role != null) inventory.Put(Items.Inventory.HotbarSize - 1, new Items.ItemStack(Items.ItemId.SwissFlag, 1));   // on the hotbar for --hold
        if (Items.ShotgunProbe.Role != null) { inventory.Put(Items.Inventory.HotbarSize - 1, new Items.ItemStack(Items.ItemId.Shotgun, 1)); inventory.Add(Items.ItemId.Shells, 25); }   // on the hotbar for --hold
        if (Items.PvpProbe.Role != null) Items.PvpProbe.Stock(inventory);
        if (Bots.BotProbe.Role != null) Bots.BotProbe.Stock(inventory);
        if (Build.BuildProbe.Requested || Build.BuildNetProbe.Role != null) Build.BuildProbe.Stock(inventory);
        // the account claimed cash goes to: the server's online, this machine's offline. Made
        // before the items, whose panel shows the balance from its first frame.
        Items.Bank.Create(this, inventory);
        var items = new Items.ItemController(inventory, origin)
        {
            ActivePlayer = () => _onFoot && !Occasions.Festivals.Fahnen.FahnenGame.Swinging && !Occasions.Festivals.Desalpe.DesalpeGame.TakesUse && !Occasions.Festivals.Sechselaeuten.SechseGame.TakesUse && !Occasions.Festivals.Furcon.FurconInside.TakesUse && !Occasions.Festivals.Furcon.FurconDen.TakesUse ? LocalPlayer : null,
        };
        AddChild(items);
        _items = items;
        AddChild(new Player.EmoteWheel(() => _onFoot ? LocalPlayer : null) { Name = "EmoteWheel" });
        // the concert pogo (#1150): dancing at a show, jump on the beat
        AddChild(new Concert.PogoQte(() => _onFoot ? LocalPlayer : null));
        // the Älplerfest's flag swingers (#1269 part 5): figures drawn on the beat at the festival's flag ground
        AddChild(new Occasions.Festivals.Fahnen.FahnenGame(() => _onFoot ? LocalPlayer : null));
        // the quick menu (#840): hold F2 / pad Back for activities, invites, inventory, vehicles, map...
        var emotes = GetNodeOrNull<Player.EmoteWheel>("EmoteWheel");
        AddChild(new Ui.QuickMenu(() => MenuOpen?.Invoke() == true, () => _onFoot && LocalPlayer is { Ride: Player.RideKind.OnFoot, RidingWith: 0 },
            () => emotes));
        AddChild(new Ui.InviteToasts());
        // the phone (#889): Up on foot, or the quick menu's Phone
        AddChild(new Phone.PhoneController(() => _onFoot ? LocalPlayer : null, () => MenuOpen?.Invoke() == true || _places is { IsOpen: true } || ShootingRange.RangeSession.Held,
            () => _places, () => GetNodeOrNull<Net.ChatManager>(Net.ChatManager.NodeName)));
        if (Items.InventoryUiProbe.Requested) AddChild(new Items.InventoryUiProbe(items));
        if (Loot.LootSyncProbe.Role != null) AddChild(new Loot.LootSyncProbe(items, origin));
        if (Interiors.SiteOfficeNetProbe.Role != null) AddChild(new Interiors.SiteOfficeNetProbe(items, origin));
        if (Interiors.CinemaNetProbe.Role != null) AddChild(new Interiors.CinemaNetProbe(items, origin));
        if (Interiors.Pinball.PinballNetProbe.Role != null) AddChild(new Interiors.Pinball.PinballNetProbe(items, origin));
        if (Interiors.Games.Pool.PoolNetProbe.Role != null) AddChild(new Interiors.Games.Pool.PoolNetProbe(items, origin));
        if (Interiors.Games.TableNetProbe.Role != null) AddChild(new Interiors.Games.TableNetProbe(items, origin));
        if (Interiors.BowlingNetProbe.Role != null) AddChild(new Interiors.BowlingNetProbe(items, origin));
        if (Interiors.SiteUpperNetProbe.Role != null) AddChild(new Interiors.SiteUpperNetProbe(items, origin));
        if (Loot.LockSyncProbe.Role != null) AddChild(new Loot.LockSyncProbe(items, origin));
        if (Interiors.RoomDoorProbe.Requested) AddChild(new Interiors.RoomDoorProbe(items, () => _onFoot ? LocalPlayer : null, () => { if (!_onFoot) ToggleMode(); }));
        if (Interiors.LiftSyncProbe.Role != null) AddChild(new Interiors.LiftSyncProbe(items, origin));
        if (Interiors.HallCarProbe.Role != null) AddChild(new Interiors.HallCarProbe(items, origin));
        if (Loot.BankProbe.Role != null) AddChild(new Loot.BankProbe(items, origin));
        if (Net.IdsNetProbe.Role != null) AddChild(new Net.IdsNetProbe(items));
        if (Loot.ShopProbe.Role != null) AddChild(new Loot.ShopProbe(items, origin));
        if (Player.WheelProbe.WatchRole != null) AddChild(new Player.WheelProbe { Name = "WheelProbe" });
        if (Items.PlacedProbe.Role != null) AddChild(new Items.PlacedProbe(items));
        if (Birds.BirdNetProbe.Role != null) AddChild(new Birds.BirdNetProbe(items));
        if (Birds.PigeonNetProbe.Role != null) AddChild(new Birds.PigeonNetProbe(items));
        if (Player.UfoNetProbe.Role != null) AddChild(new Player.UfoNetProbe(items));
        if (Player.OrbitNetProbe.Role != null) AddChild(new Player.OrbitNetProbe(items));
        if (World.Bodies.MoonNetProbe.Role != null) AddChild(new World.Bodies.MoonNetProbe(items));
        if (World.Moon.ColonyNetProbe.Role != null) AddChild(new World.Moon.ColonyNetProbe(items));
        if (Trainer.GroupRideNetProbe.Role != null && _chunks != null && _worldOrigin != null)
            AddChild(new Trainer.GroupRideNetProbe(items, () => LocalPlayer, _chunks, _worldOrigin));
        if (Player.ShuttleNetProbe.Role != null) AddChild(new Player.ShuttleNetProbe(items));
        if (Player.AirlinerNetProbe.Role != null) AddChild(new Player.AirlinerNetProbe(items));
        if (Player.StairsNetProbe.Role != null) AddChild(new Player.StairsNetProbe(items));
        if (Player.TractorNetProbe.Role != null) AddChild(new Player.TractorNetProbe(items));
        if (Player.ExcavatorNetProbe.Role != null) AddChild(new Player.ExcavatorNetProbe(items));
        if (Items.SitePalletNetProbe.Role != null) AddChild(new Items.SitePalletNetProbe(items));
        if (Terrain.Construction.CraneNetProbe.Role != null) AddChild(new Terrain.Construction.CraneNetProbe(items));
        if (World.Locate.LocateNetProbe.Role != null) AddChild(new World.Locate.LocateNetProbe(items));
        if (Loot.YardLootNetProbe.Role != null) AddChild(new Loot.YardLootNetProbe(items));
        if (Items.BedNetProbe.Role != null) AddChild(new Items.BedNetProbe(items));
        if (Player.FreighterNetProbe.Role != null) AddChild(new Player.FreighterNetProbe(items));
        if (Player.An124NetProbe.Role != null) AddChild(new Player.An124NetProbe(items));
        if (Player.HoldNetProbe.Role != null) AddChild(new Player.HoldNetProbe(items));
        if (Items.UseAnimProbe.Role != null) AddChild(new Items.UseAnimProbe(items));
        if (Avatar.FursuitNetProbe.Role != null) AddChild(new Avatar.FursuitNetProbe(items));
        if (Items.PhotoProbe.Requested) AddChild(new Items.PhotoProbe(items));
        if (Items.ShotgunProbe.Role != null) AddChild(new Items.ShotgunProbe(items));
        if (Items.PlantProbe.Role != null) AddChild(new Items.PlantProbe(items));
        if (Items.PvpProbe.Role != null) AddChild(new Items.PvpProbe(items));
        if (Bots.BotProbe.Role != null) AddChild(new Bots.BotProbe(items));
        if (Bots.BotIndoorProbe.Role != null) AddChild(new Bots.BotIndoorProbe(items));
        if (Bots.BotIndoorSolo.Requested) AddChild(new Bots.BotIndoorSolo(() => _onFoot ? LocalPlayer : null, () => { if (!_onFoot) ToggleMode(); }));
        if (Bots.BotJunctionSolo.Requested) AddChild(new Bots.BotJunctionSolo(() => _onFoot ? LocalPlayer : null, () => { if (!_onFoot) ToggleMode(); }));
        if (Bots.ShuttleBotCheck.Requested) AddChild(new Bots.ShuttleBotCheck(() => _onFoot ? LocalPlayer : null, () => { if (!_onFoot) ToggleMode(); }, () => { if (_onFoot) ToggleMode(); }));
        if (Build.BuildProbe.Requested) AddChild(new Build.BuildProbe(items));
        if (Build.BuildNetProbe.Role != null) AddChild(new Build.BuildNetProbe(items));
        if (Build.GadgetProbe.Requested) { Build.GadgetProbe.Stock(items.Inventory); AddChild(new Build.GadgetProbe(items)); }
        if (Build.GadgetNetProbe.Role != null) AddChild(new Build.GadgetNetProbe(items));
        // waking a dormant car over the network (#499), checked on the remote peer
        if (Vehicles.ParkingNetProbe.Mode() is { } parkingNet && _chunks.Origin is { } parkingOrigin)
            AddChild(new Vehicles.ParkingNetProbe(parkingNet, _chunks, Ground!, parkingOrigin));
        if (World.ContainerNetProbe.Role is { } containerNet && _chunks.Origin is { } containerOrigin)
            AddChild(new World.ContainerNetProbe(containerNet, _chunks, containerOrigin));
        if (BattleRoyale.PrefabProbe.Requested) AddChild(new BattleRoyale.PrefabProbe());
        if (BattleRoyale.BrProbe.Role != null) AddChild(new BattleRoyale.BrProbe(items));
        if (BattleRoyale.BrBotProbe.Requested) AddChild(new BattleRoyale.BrBotProbe(items));
        if (Bots.BotFilmProbe.Requested) AddChild(new Bots.BotFilmProbe(items));
        if (Bots.ShuttleBotNetProbe.Requested) AddChild(new Bots.ShuttleBotNetProbe(items));
        if (Crafting.CampfireProbe.Requested) AddChild(new Crafting.CampfireProbe(items));
        if (Items.TelescopeProbe.Requested) AddChild(new Items.TelescopeProbe(items));
        if (World.SkyProbe.Requested) AddChild(new World.SkyProbe());
        if (World.LocalTimeProbe.Requested) AddChild(new World.LocalTimeProbe());   // #1801
        if (Items.TelescopeNetProbe.Role != null) AddChild(new Items.TelescopeNetProbe(items));
        if (ShootingRange.RangeNetProbe.Role != null) AddChild(new ShootingRange.RangeNetProbe(items));   // #2407
        if (ShootingRange.RangePlayShots.Role != null) AddChild(new ShootingRange.RangePlayShots(items));
        if (Crafting.CampfireNetProbe.Role != null) AddChild(new Crafting.CampfireNetProbe(items));
        if (Player.SwimNetProbe.Role != null) AddChild(new Player.SwimNetProbe(items));
        if (Player.ClimbNetProbe.Role != null) AddChild(new Player.ClimbNetProbe(items));   // #1225
        if (Player.EmoteNetProbe.Role != null) AddChild(new Player.EmoteNetProbe(items));
        if (Player.MoveSpeedNetProbe.Role != null) AddChild(new Player.MoveSpeedNetProbe(items));   // #1485
        if (Player.NameTagNetProbe.Role != null) AddChild(new Player.NameTagNetProbe(items));
        if (Player.EBikeNetProbe.Role != null) AddChild(new Player.EBikeNetProbe(items));
        if (Player.TrainNetProbe.Role != null) AddChild(new Player.TrainNetProbe(items));
        if (Occasions.SightingNetProbe.Role != null) AddChild(new Occasions.SightingNetProbe(items));
        if (Concert.ConcertNetProbe.Role != null) AddChild(new Concert.ConcertNetProbe(items));
        if (Concert.SingNetProbe.Role != null) AddChild(new Concert.SingNetProbe(items));
        if (Concert.ConcertSongProbe.Role != null || Concert.ConcertSongProbe.Requested) AddChild(new Concert.ConcertSongProbe(items, () => LocalPlayer));   // #2126
        if (Audio.Cd.Lyrics.LyricNetProbe.Role != null) AddChild(new Audio.Cd.Lyrics.LyricNetProbe(items));   // #2552
        if (Phone.PhoneNetProbe.Role != null) AddChild(new Phone.PhoneNetProbe(items));
        if (Player.FightNetProbe.Role != null) AddChild(new Player.FightNetProbe(items));
        if (Combat.SchwingNetProbe.Role != null) AddChild(new Combat.SchwingNetProbe(items));
        if (Combat.SwordNetProbe.Role != null) AddChild(new Combat.SwordNetProbe(items));   // #1371
        if (Combat.SwordDebug.On) AddChild(new Combat.SwordDebug { Name = "SwordDebug" });
        if (Combat.SwordClipProbe.Scenario != null) AddChild(new Combat.SwordClipProbe(items));
        if (Player.AuraNetProbe.Role != null) AddChild(new Player.AuraNetProbe(items));
        if (Net.InviteProbe.Role != null) AddChild(new Net.InviteProbe(items));
        if (Items.SwissNetProbe.Role != null) AddChild(new Items.SwissNetProbe(items));
        if (Items.Fishing.FishNetProbe.Role != null) AddChild(new Items.Fishing.FishNetProbe(items));
        if (World.ClockNetProbe.Role != null) AddChild(new World.ClockNetProbe(items));
        if (Airports.Flights.FlightsBoardLog.Requested) AddChild(new Airports.Flights.FlightsBoardLog { Name = "FlightsBoardLog" });   // #2581
        if (Airports.Info.InfoBoardLog.Requested) AddChild(new Airports.Info.InfoBoardLog { Name = "InfoBoardLog" });   // #2608
        if (Airports.Flights.FlightsNetProbe.Role != null) AddChild(new Airports.Flights.FlightsNetProbe(items));
        if (World.LocalTimeNetProbe.Role != null) AddChild(new World.LocalTimeNetProbe(items));   // #1801
        if (World.Ropeways.LiftNetProbe.Role != null) AddChild(new World.Ropeways.LiftNetProbe(items));
        if (World.Coasters.CoasterProbe.Requested) AddChild(new World.Coasters.CoasterProbe(items));   // #2585
        if (Airports.Terminal.TerminalNetProbe.Role != null) AddChild(new Airports.Terminal.TerminalNetProbe(items));
        if (Airports.Landside.LandsideNetProbe.Role != null) AddChild(new Airports.Landside.LandsideNetProbe(items));
        if (SpeedNetProbe.Role != null) AddChild(new SpeedNetProbe(items));
        if (AutoUpdateNetProbe.Role != null) AddChild(new AutoUpdateNetProbe(items));
        if (Net.SleeperProbe.Role != null) AddChild(new Net.SleeperProbe(items));
        if (Net.ArrivalProbe.Role != null) AddChild(new Net.ArrivalProbe(items));
        if (Net.TransferProbe.Role != null) AddChild(new Net.TransferProbe(items));
        if (Player.BoatNetProbe.Role != null) AddChild(new Player.BoatNetProbe(items));
        if (Player.SteamerNetProbe.Role != null) AddChild(new Player.SteamerNetProbe(items));
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "solo") > Array.IndexOf(OS.GetCmdlineUserArgs(), "--dropcheck")
            && Items.DropCheck.Requested && Items.DropCheck.Create(() => LocalPlayer, () => _players, items) is { } soloDrop)
            AddChild(soloDrop);
        Vehicles.VehicleManager.Refused += Toast;
        Movie.MovieSession.Said += Toast;
        Trainer.FtpWatch.Said += Toast;
        Vehicles.PassengerService.Said += Toast;
        Terrain.Construction.CraneService.Said += Toast;

        // Chat exists from boot, not only once connected: offline it runs its commands itself
        // (/city, /spawn ...), and StartNetworking just keeps using it. World/Chat is also the
        // path the server's node routes RPCs to, so the name cannot change between the two.
        _chat = ChatManager.CreateClient();
        _chat.Teleporter = _teleporter;
        if (Interiors.InteriorManager.Instance is { } insides) _chat.HookBeside(insides);
        _chat.PutInOrbit = km => LocalPlayer?.PutInOrbit(km) ?? "No player to put in orbit.";
        _chat.GoTo = GoToBody;
        _chat.Inventory = inventory;
        _chat.GiveOrDrop = items.Give;
        _chat.PlaceSearch = _places;
        _chat.Here = () => _teleporter?.ActiveTarget() is { } body && _worldOrigin != null ? _worldOrigin.ToGlobal(body.GlobalPosition) : null;
        AddChild(_chat);
        // /locate offline (#1277): this machine owns the world and searches its own tiles, indexed on first use
        if (_localSource != null && _localManifest != null && _worldOrigin != null)
            AddChild(new World.Locate.LocateService(_localSource, _localManifest, () => _places?.Index, _worldOrigin,
                () => LocalPlayer is { } me ? [me.Global] : [])
            {
                OnDemand = true,
                // under earth a parking entrance is the leaf's own building's (#1772)
                Leaves = GameSettings.Current.Frame == WorldFrame.Earth ? leaf => _earth?.StandOf(leaf) : null,
            });
        _chatUi = ChatUi.Create(_chat, new ChatCompleter
        {
            Places = (query, limit) => _places!.Search(query, limit).Select(p => p.Name),
            Occasions = () => Occasions.OccasionManager.Instance?.Known.Select(e => e.Id) ?? [],
            Players = () => _chat.PlayerNames,
            Bots = () => _players?.GetChildren().OfType<FootPlayer>().Where(p => p.Bot && p.BotName.Length > 0).Select(p => p.BotName).Distinct() ?? [],
            PlayersWanted = _chat.RequestPlayerNames,
        });
        AddChild(_chatUi);
        // what players near you say, in a bubble over their head (#862): online the server names the speaker, offline it is you
        AddChild(new Ui.Bubbles.ChatBubbles(_chat, peer => peer == ChatManager.OfflineSelf ? LocalPlayer
            : _players?.GetNodeOrNull<FootPlayer>(peer.ToString())));
        // the item catalogue types its commands into the chat, so the server checks them (#262)
        items.RunCommand = _chat.Send;
        _chat.CatalogueRequested += () => items.Catalogue.Open();
#if PLAYTEST
        // the playtest recorder (#844, docs/notes/general/playtest-recorder.md): offline or online, before the director that reports to it
        if (Playtest.Recording.PlaytestRecorder.Requested)
            AddChild(new Playtest.Recording.PlaytestRecorder(server: false, () => _chunks?.Origin, () => LocalPlayer, _chat,
                new Playtest.TopView.GroundSpec(_cache, Systems.FixtureCourse is { } course ? Systems.FixturePrefix + course : TerrainPaths.FindChunkDir(),
                    _fixtureStart?.E ?? SpawnPoint.DefaultLv95E, _fixtureStart?.N ?? SpawnPoint.DefaultLv95N)));
        // the playtest suite (#751, docs/notes/general/playtest.md): Debug builds with --playtest, offline
        if (Playtest.PlaytestDirector.Requested && !Launch.Networked)
            AddChild(new Playtest.PlaytestDirector(() => LocalPlayer, _chat.Send, _fixtureStart));
#endif

        // bottom right: the controls that apply here (F1, every control, is the shell's)
        var prompts = PromptBar.Create();
        prompts.Source = Prompts;
        AddChild(prompts);
        // a phone's controls (#63): an on-screen pad labelled from the same prompts
        if (TouchControls.Wanted)
        {
            var touch = TouchControls.Create();
            touch.Source = Prompts;
            touch.State = TouchNow;
            AddChild(touch);
            if (TouchCheck.Requested) AddChild(new TouchCheck(() => LocalPlayer, touch));
        }

        // Scavenging: what the furniture in those interiors holds. Same node path as the server's,
        // which decides who gets what; offline this client does both.
        // held-item events (shots, flashes) and placed objects (flags, photos): same node paths
        // as the server's, which relays the first and owns the second; offline this client does both
        Items.ItemEvents.Create(this, origin, server: false);
        Combat.SwordService.Create(this, origin, server: false);   // the sword's moves, hits and training dummies (#1371)
        ShootingRange.RangeService.Create(this, server: false);   // the shooting ranges' lanes (#2407), same path as the server's
        AddChild(new ShootingRange.RangeSession(() => _onFoot ? LocalPlayer : null, origin, Ground!));
        // the images of stuck Polaroids, fetched from the server by hash (before the list draws them)
        Items.PhotoTransfer.Create(this, server: false);
        Items.PlacedObjects.Create(this, origin, server: false, networked: Launch.Networked);
        // who looks through which set-up telescope (#1440), same path as the server's
        Items.Telescopes.Create(this, server: false);
        // the players out of this client's interest, from the server once a second (#1852), same path as the server's
        Net.FarMarkers.CreateClient(this);
        // player birthdays (#1423): the gift, the wishes, the cake's slices, the birthday fireworks; offline this client plays the server
        var birthdays = Occasions.Birthdays.BirthdayService.Create(this, origin, server: false, networked: Launch.Networked);
        birthdays.Me = () => _onFoot ? LocalPlayer : null;
        birthdays.BodyOf = peer => peer == Multiplayer.GetUniqueId() || !Launch.Networked && peer == 1
            ? LocalPlayer : _players?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(peer));
        birthdays.NameOf = _ => GameSettings.Current.PlayerName;
        birthdays.Toast = Toast;
        birthdays.Give = stack => items.Give(stack);
        if (Occasions.Birthdays.BirthdayCheck.Requested) AddChild(new Occasions.Birthdays.BirthdayCheck(items, () => LocalPlayer));
        if (Occasions.Birthdays.BirthdayNetProbe.Role != null) AddChild(new Occasions.Birthdays.BirthdayNetProbe(items));
        // players who left, asleep where they were, and waking at our own (#644)
        Net.Sleepers.Create(this, origin, server: false).Teleporter = _teleporter;
        // the Adventure layer (#1223): the server keeps this player's progress and quests, offline this client
        // does; the Journal's Quests tab, the tracked quest on the HUD and the quest toasts
        if (Systems.On(Systems.Adventure))
        {
            if (Adventure.Story.StoryCheck.Requested) Adventure.Story.StoryCheck.Wipe();   // before the service loads it
            var adventure = Adventure.AdventureService.Create(this, server: false, networked: Launch.Networked);
            adventure.GiveItems = items.Give;
            adventure.Pack = inventory;
            adventure.NameOf = _ => GameSettings.Current.PlayerName;
            adventure.PositionOf = _ => LocalPlayer is { } me ? me.Global : null;
            AddChild(new Ui.QuestTracker(() => LocalPlayer is { } me ? new Ui.QuestTracker.FootPlayerView(me.Global, me.WorldVelocity.Length()) : null));
            AddChild(new Ui.QuestToasts());
            if (Adventure.AdventureCheck.Requested) AddChild(new Adventure.AdventureCheck(items, () => LocalPlayer));
            if (Adventure.AdventureNetProbe.Role != null) AddChild(new Adventure.AdventureNetProbe(items));
            // places (#1224): stamps, fog, viewpoints; offline this client finds its own places
            Func<double, double, float?> ground = (e, n) => Ground is { } gr && _worldOrigin is { } o && gr.TryGetHeight(o.ToWorld(e, n, 0), out float h) ? h : null;
            var places = Adventure.Places.PlacesService.Create(adventure, server: false, networked: Launch.Networked);
            places.BodyOf = _ => LocalPlayer is { } me ? Adventure.Places.PlacesBodies.Of(me, me.Global, _ => null, ground) : null;
            AddChild(new Adventure.Places.StampToast());
            AddChild(new Adventure.Places.PoiMarkers(() => _onFoot ? LocalPlayer : null, () => _worldOrigin,
                p => Ground is { } gr && gr.TryGetHeight(p, out float h) ? h : null));
            Adventure.Places.AtlasPage.Register();
            Adventure.Places.AdventureMap.Me = () => LocalPlayer is { } me
                ? (me.Global, _worldOrigin is { } o ? o.TrueYaw(me.GlobalPosition, me.GlobalRotation.Y) : me.GlobalRotation.Y) : null;
            Adventure.Places.AdventureMap.PlaceSearch = () => _places?.SetOpen(true);
            if (Adventure.Places.PlacesCheck.Requested) AddChild(new Adventure.Places.PlacesCheck(items, () => LocalPlayer));
            if (Adventure.Places.PlacesNetProbe.Role != null) AddChild(new Adventure.Places.PlacesNetProbe(items));
            // rewards (#1227): chests, edelweiss and cairns, seals, guides, trials, photo spots; offline this client checks its own claims
            var start = _fixtureStart ?? (SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N);
            var rewards = Adventure.Rewards.RewardService.Create(adventure, server: false, networked: Launch.Networked, () => _chunks?.Source, start);
            rewards.Occupied = (e, n, radius, except) => Adventure.Rewards.RewardWorld.DroppedOn(e, n, radius);
            Func<Vector3, float?> groundAt = p => Ground is { } gr && gr.TryGetHeight(p, out float h) ? h : null;
            AddChild(new Adventure.Rewards.RewardWorld(() => _onFoot ? LocalPlayer : null, () => _worldOrigin, groundAt));
            AddChild(new Adventure.Rewards.GuideNode(() => _worldOrigin, groundAt));
            AddChild(new Adventure.Rewards.TrialRunner(() => LocalPlayer, () => _worldOrigin, () => Ground));
            AddChild(new Adventure.Rewards.ChestRevealUi());
            AddChild(new Adventure.Rewards.RewardHud(() => LocalPlayer));
            Adventure.Rewards.CollectionPage.Register();
            Adventure.Rewards.FaunaPage.Register();
            if (Adventure.Rewards.RewardCheck.Requested) AddChild(new Adventure.Rewards.RewardCheck(items, () => LocalPlayer));
            if (Adventure.Rewards.RewardNetProbe.Role != null) AddChild(new Adventure.Rewards.RewardNetProbe(items));
            if (Adventure.Rewards.RewardStats.Requested) AddChild(new Adventure.Rewards.RewardStats());
            // festivals (#1269): the running list from the server (offline: this client's own), the Journal's Festival tab
            var festivals = Occasions.Festivals.FestivalService.Create(adventure, server: false, networked: Launch.Networked);
            festivals.InRegion = (e, n) => _chunks != null && _chunks.AvailableTiles.Contains(Terrain.Format.TileId.FromLv95(e, n));
            festivals.Start = () => _fixtureStart ?? (SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N);
            Occasions.Festivals.FestivalPage.Register();
            // the furry convention (#2342): the programme's clock and the place registry, the HUD's now / next line
            var furcon = Occasions.Festivals.Furcon.FurconService.Create(festivals, adventure, server: false, networked: Launch.Networked);
            furcon.BodyOf = peer => peer == Multiplayer.GetUniqueId() || !Launch.Networked && peer == Adventure.AdventureService.LocalPeer
                ? LocalPlayer : _players?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(peer));
            furcon.Toast = Toast;
            AddChild(new Occasions.Festivals.Furcon.FurconHud(() => LocalPlayer));
            AddChild(new Occasions.Festivals.Furcon.FurconTrack(() => _onFoot ? LocalPlayer : null));
            AddChild(new Occasions.Festivals.Furcon.FurconInside(() => _onFoot ? LocalPlayer : null));
            AddChild(new Occasions.Festivals.Furcon.FurconDj(() => _onFoot ? LocalPlayer : null));   // a song from the ballroom's DJ (#2342)
            AddChild(new Occasions.Festivals.Furcon.FurconDen(() => _onFoot ? LocalPlayer : null, items));   // the dealers' stalls and player tables (#2342, phase 5)
            AddChild(new Occasions.Festivals.Furcon.FurconStageHud(() => LocalPlayer));   // the ballroom's contest line, results card and the puppets' subtitle (#2342, phase 4)
            if (Occasions.Festivals.Furcon.FurconCheck.Requested) AddChild(new Occasions.Festivals.Furcon.FurconCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Furcon.FurconOutsideProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconOutsideProbe(items, () => LocalPlayer));
            if (Occasions.Festivals.Furcon.FurconNetProbe.Role != null) AddChild(new Occasions.Festivals.Furcon.FurconNetProbe(items));
            if (Occasions.Festivals.Furcon.FurconOutsideNetProbe.Role != null) AddChild(new Occasions.Festivals.Furcon.FurconOutsideNetProbe(items));
            if (Occasions.Festivals.Furcon.FurconStageProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconStageProbe(items, () => LocalPlayer));
            if (Occasions.Festivals.Furcon.FurconHostNetProbe.Role != null) AddChild(new Occasions.Festivals.Furcon.FurconHostNetProbe(items));
            if (Occasions.Festivals.Furcon.FurconStageNetProbe.Role != null) AddChild(new Occasions.Festivals.Furcon.FurconStageNetProbe(items));
            if (Occasions.Festivals.Furcon.FurconDashboardProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconDashboardProbe(items, () => LocalPlayer));   // the events page (#2342)
            if (Occasions.Festivals.Furcon.FurconDashboardNetProbe.Role != null) AddChild(new Occasions.Festivals.Furcon.FurconDashboardNetProbe(items));
            if (Occasions.Festivals.Furcon.FurconDealersProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconDealersProbe(items, () => LocalPlayer));
            if (Occasions.Festivals.Furcon.FurconBarProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconBarProbe(items, () => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Furcon.FurconSongProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconSongProbe(items, () => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Furcon.FurconDanceProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconDanceProbe(items, () => _onFoot ? LocalPlayer : null));
            if (Interiors.InteractAimProbe.Requested) AddChild(new Interiors.InteractAimProbe(items, () => _onFoot ? LocalPlayer : null));   // what E picks indoors: walls, aim (#2342 notes 5, 6)
            if (Occasions.Festivals.Furcon.FurconDealersNetProbe.Role != null) AddChild(new Occasions.Festivals.Furcon.FurconDealersNetProbe(items));
            if (Occasions.Festivals.Furcon.FurconBotsProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconBotsProbe(items, () => LocalPlayer));
            if (Interiors.DoorSeenProbe.Requested && _worldOrigin is { } seenOrigin) AddChild(new Interiors.DoorSeenProbe(items, () => _onFoot ? LocalPlayer : null, seenOrigin));
            if (Occasions.Festivals.Furcon.FurconTrackProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconTrackProbe(items, () => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Furcon.FurconDeskProbe.Requested) AddChild(new Occasions.Festivals.Furcon.FurconDeskProbe(items, () => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Furcon.FurconBotsNetProbe.Role != null) AddChild(new Occasions.Festivals.Furcon.FurconBotsNetProbe(items));
            // Steinstossen (#1269 part 3): the attempt's wire, the stone, its arc and its stakes
            Occasions.Festivals.SteinService.Create(festivals, adventure, server: false, networked: Launch.Networked);
            if (_worldOrigin is { } steinOrigin)
                Occasions.Festivals.SteinGame.Create(this, () => LocalPlayer, steinOrigin, p => Ground is { } gr && gr.TryGetHeight(p, out float h) ? h : null);
            if (Occasions.Festivals.SteinCheck.Requested) AddChild(new Occasions.Festivals.SteinCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.SteinNetProbe.Role != null) AddChild(new Occasions.Festivals.SteinNetProbe(items));
            AddChild(new Occasions.Festivals.Horn.HornGame(() => LocalPlayer, () => _worldOrigin, () => _chunks));
            // the Désalpe's herd and its game (#1269 part 7): dress the cows, drive them down, vote at the fair
            AddChild(new Occasions.Festivals.Desalpe.DesalpeHerd(() => _worldOrigin, () => Ground));
            AddChild(new Occasions.Festivals.Desalpe.DesalpeGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Desalpe.DesalpeCheck.Requested) AddChild(new Occasions.Festivals.Desalpe.DesalpeCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Desalpe.DesalpeNetProbe.Role != null) AddChild(new Occasions.Festivals.Desalpe.DesalpeNetProbe(items));
            // the Christmas market (#1348): E at a stall tastes or buys, E at the Samichlaus takes his bag
            AddChild(new Occasions.Festivals.Christmas.ChristmasGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Christmas.ChristmasCheck.Requested) AddChild(new Occasions.Festivals.Christmas.ChristmasCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Christmas.ChristmasNetProbe.Role != null) AddChild(new Occasions.Festivals.Christmas.ChristmasNetProbe(items));
            // Montreux Jazz (#1394): E at the stage-front rail marks the listener, jump on the beat claps the band back for the bis
            AddChild(new Occasions.Festivals.MontreuxJazz.JazzGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.MontreuxJazz.JazzCheck.Requested) AddChild(new Occasions.Festivals.MontreuxJazz.JazzCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.MontreuxJazz.JazzNetProbe.Role != null) AddChild(new Occasions.Festivals.MontreuxJazz.JazzNetProbe(items));
            // the Zibelemärit (#1373): E at a stall tastes or buys; confetti eggs and Räppli thrown on the square count
            AddChild(new Occasions.Festivals.Zibelemaerit.ZibeleGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Zibelemaerit.ZibeleCheck.Requested) AddChild(new Occasions.Festivals.Zibelemaerit.ZibeleCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Zibelemaerit.ZibeleNetProbe.Role != null) AddChild(new Occasions.Festivals.Zibelemaerit.ZibeleNetProbe(items));
            // the Escalade (#1351): E at the marmite smashes it, at the pot ladles the soupe, at the start line begins the Course
            AddChild(new Occasions.Festivals.Escalade.EscaladeGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Escalade.EscaladeCheck.Requested) AddChild(new Occasions.Festivals.Escalade.EscaladeCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Escalade.EscaladeNetProbe.Role != null) AddChild(new Occasions.Festivals.Escalade.EscaladeNetProbe(items));
            // the Fasnacht (#1357): E at the Larven stall, the Morgestraich lantern or the Guggenmusik stage; Räppli with the item's Use
            AddChild(new Occasions.Festivals.Fasnacht.FasnachtGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Fasnacht.FasnachtCheck.Requested) AddChild(new Occasions.Festivals.Fasnacht.FasnachtCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Fasnacht.FasnachtNetProbe.Role != null) AddChild(new Occasions.Festivals.Fasnacht.FasnachtNetProbe(items));
            // the Sechseläuten (#1358): E at the pyre bets (Use steps the minute) or grills, at the Weibel takes the purse
            AddChild(new Occasions.Festivals.Sechselaeuten.SechseGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Sechselaeuten.SechselaeutenCheck.Requested) AddChild(new Occasions.Festivals.Sechselaeuten.SechselaeutenCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Sechselaeuten.SechselaeutenNetProbe.Role != null) AddChild(new Occasions.Festivals.Sechselaeuten.SechselaeutenNetProbe(items));
            // the Chalandamarz (#1356): E at the stand begins the procession, E on the march beat rings the Treichel
            AddChild(new Occasions.Festivals.Chalanda.ChalandaGame(() => _onFoot ? LocalPlayer : null));
            if (Occasions.Festivals.Chalanda.ChalandaCheck.Requested) AddChild(new Occasions.Festivals.Chalanda.ChalandaCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Chalanda.ChalandaNetProbe.Role != null) AddChild(new Occasions.Festivals.Chalanda.ChalandaNetProbe(items));
            // the 1 August (#1355): the lampion stand, the fireworks stand and the walk's post on E, the Höhenfeuer on the summits, a box of fireworks on the use key
            AddChild(new Occasions.Festivals.August1.August1Game(() => _onFoot ? LocalPlayer : null));
            AddChild(new Occasions.Festivals.August1.Hoehenfeuer(() => _worldOrigin, () => GetViewport().GetCamera3D()));
            if (Occasions.Festivals.August1.August1Check.Requested) AddChild(new Occasions.Festivals.August1.August1Check(items, () => LocalPlayer));
            if (Occasions.Festivals.August1.August1NetProbe.Role != null) AddChild(new Occasions.Festivals.August1.August1NetProbe(items));
            if (Occasions.Festivals.Horn.HornCheck.Requested) AddChild(new Occasions.Festivals.Horn.HornCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Horn.HornNetProbe.Role != null) AddChild(new Occasions.Festivals.Horn.HornNetProbe(items));
            if (Occasions.Festivals.FestivalCheck.Requested) AddChild(new Occasions.Festivals.FestivalCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.FireworksCheck.Requested) AddChild(new Occasions.Festivals.FireworksCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.Fahnen.FahnenCheck.Requested) AddChild(new Occasions.Festivals.Fahnen.FahnenCheck(items, () => LocalPlayer));
            if (Occasions.Festivals.FestivalNetProbe.Role != null) AddChild(new Occasions.Festivals.FestivalNetProbe(items));
            if (Occasions.Festivals.Fahnen.FahnenNetProbe.Role != null) AddChild(new Occasions.Festivals.Fahnen.FahnenNetProbe(items));
            AddNavigation(adventure, items, ground);
            AddTogether(adventure, items);   // #1266, ClientWorld.Together.cs
            AddAlcohol(adventure, items);    // #1271, ClientWorld.Alcohol.cs
            AddErrands(adventure, items);   // #1267, ClientWorld.Errands.cs
            AddStory(adventure, items);     // #2445, ClientWorld.Story.cs
        }
        // Versteckis (#1268): World/Versteckis on every client (RPCs route by path): the games, the disguises of the bodies
        // met, its own game's HUD, decor and round kit; offline it draws only what a check gives it
        var versteckis = Adventure.Versteckis.VersteckisManager.CreateClient(origin);
        versteckis.LocalPlayer = () => _onFoot ? LocalPlayer : null;
        versteckis.Inventory = () => _items?.Inventory;
        versteckis.Teleport = (e, n, label) => _teleporter?.TeleportTo(e, n, label) == true;
        versteckis.AddAnchor = node => Ground?.AddAnchor(node);
        versteckis.RemoveAnchor = node => Ground?.RemoveAnchor(node);
        versteckis.Source = () => _chunks?.Source;
        versteckis.GroundAt = p => Ground is { } gr && gr.TryGetSurface(p, out float h) ? h : null;
        AddChild(versteckis);
        if (Adventure.Versteckis.VersteckisCheck.Requested && _items != null) AddChild(new Adventure.Versteckis.VersteckisCheck(_items, () => LocalPlayer));
        if (Adventure.Versteckis.VersteckisNetProbe.Role != null && _items != null) AddChild(new Adventure.Versteckis.VersteckisNetProbe(_items));
        if (Adventure.Versteckis.VersteckisBotProbe.Requested && _items != null) AddChild(new Adventure.Versteckis.VersteckisBotProbe(_items));
        // online the server says where we start (#799): the loading screen holds until it has
        if (Launch.Networked)
        {
            var arrival = Net.Arrival.CreateClient(this);
            arrival.Told += OnServerSpawn;
            arrival.OtherWorld += OnOtherWorld;
            _awaitingServerSpawn = SpawnPoint.ParseLv95("--at") == null;
        }
        // pallets a forklift has moved (#583): the server keeps them for the session, offline this client does
        Items.PalletService.Create(this, origin, server: false).Source = () => TileFiles;
        // cranes players work (#618): the server says who works which, offline this client does
        Terrain.Construction.CraneService.Create(this, server: false).Source = () => TileFiles;
        // concerts (#885): the hosted sets and their cues from the server, the operator's show input
        Concert.ConcertService.Create(this, server: false).Local = () => LocalPlayer;
        // built structures (#274): the server owns them, offline this client does
        if (Systems.On(Systems.Build))
        {
            var structures = Build.Structures.Create(this, origin, server: false, networked: Launch.Networked);
            structures.GroundAt = p => Ground is { } gr && gr.TryGetHeight(p, out float h) ? h : null;
        }

        if (Systems.On(Systems.Loot))
        {
            var loot = Loot.LootService.Create(this);
            loot.Items = items;
            // a building site's skips and materials (#627) are worked out from the tiles
            loot.Source = () => TileFiles;
        }
        // shops and PAUSA vending machines (#273): same node path as the server's, which keeps the sold counts
        if (Systems.On(Systems.Loot)) Loot.ShopService.Create(this).Items = items;
        if (Interiors.Games.TableGames.Instance is { } tableGames) tableGames.Items = items;   // the arcade's coins and tickets (#1326)
        // selling farm produce (#494): World/FarmSales and World/FarmStands, same paths as the server's; offline this client plays it
        if (Systems.On(Systems.Farming))
        {
            Farming.FarmSales.Create(this, origin, server: false, items);
            var stands = Farming.FarmStands.Create(this, origin, server: false);
            stands.Items = items;
            stands.Source = () => TileFiles;
            // the specialty buyers' offices and signs, beside their access roads
            Farming.FarmBuyerYards.Create(this, origin, () => _chunks?.Source, p => Ground is { } gr && gr.TryGetHeight(p, out float h) ? h : null);
            if (Farming.SellCheck.Requested) AddChild(new Farming.SellCheck(items, origin));
            if (Farming.BuyerCheck.Requested) AddChild(new Farming.BuyerCheck(origin));
            if (Farming.SellNetProbe.Role != null) AddChild(new Farming.SellNetProbe(items));
            if (Farming.CoopNetProbe.Role != null) AddChild(new Farming.CoopNetProbe(items));
        }
        // the radio's panel: CDs to play, burn a new one, pick it up (opened from FootPlayer.TryInteract)
        _radioUi = Items.RadioUi.Create(() => LocalPlayer, items.Inventory);
        // a concert's light desk (#885), opened at its front-of-house console
        AddChild(Concert.ConcertDeskUi.Create(() => LocalPlayer, () => GetNodeOrNull<ChatManager>(ChatManager.NodeName)));
        // its cameras on this screen (program view) and out over NDI
        AddChild(new Concert.ConcertBroadcast());
        AddChild(new Concert.ConcertBeatDebug());
        _radioUi.Give = items.Give;
        AddChild(_radioUi);
        if (Items.CarCdCheck.Create(() => LocalPlayer, () => _players, items.Inventory, networked: false) is { } carCdShots) AddChild(carCdShots);
        if (Items.InteractCheck.Create(() => LocalPlayer, items.Inventory) is { } interactCheck) AddChild(interactCheck);
        if (Items.RadioSongCheck.Create(() => LocalPlayer, () => _players, items.Inventory) is { } radioSongCheck) AddChild(radioSongCheck);   // #2126
        // ...and from the land itself: stone, water, firewood (hold G / pad X outdoors)
        // (null only with loot or birds off, when no probe that needs them runs)
        Loot.Gathering gathering = null!;
        if (Systems.On(Systems.Loot)) AddChild(gathering = new Loot.Gathering(_chunks, origin, items));
        // farm fields (#494): the worked cells near the camera, drawn, and the hoe / seeds / harvest by hand.
        // World/Farm, same path as the server's, which owns the cells; offline this client does
        if (Systems.On(Systems.Farming))
        {
            Farming.FarmField.Create(this, _chunks?.Source, origin, _chunks, dedicated: false, earth: _earth?.Ground);
            // the herds on the pastures (#863): worked out here from the fields, drawn, beamed up by the server
            Farming.Herds.Create(this, Ground!, origin, dedicated: false);
            AddChild(new Farming.HandFarming(items, origin));
            if (Farming.FarmProbe.Requested) AddChild(new Farming.FarmProbe(items, origin));
            if (Farming.HandFarmCheck.Requested) AddChild(new Farming.HandFarmCheck(items, origin));
            if (Farming.FarmNetProbe.Role != null) AddChild(new Farming.FarmNetProbe(items, origin));
        }
        // birds around the player, from the real land cover; the shotgun hunts them (J: journal)
        Birds.BirdLife birds = null!;
        if (Systems.On(Systems.Birds))
        {
            AddChild(birds = new Birds.BirdLife(Ground!, origin, items));
            // online the birds are the server's (World/BirdNet: same path as there); offline this client runs them
            Birds.BirdNet.Create(this, birds, server: false);
        }
        // without birds the server's snapshots still land on a BirdNet, one with no life that drops them, as a swarm bot's
        // (#1890: 8 a second, 32 at x4, each a refused RPC and a native error; they held a net check's reliable traffic up)
        else AddChild(new Birds.BirdNet { Name = Birds.BirdNet.NodeName });
        // the rising air made visible (#1225): specks in the thermals near the camera, a cumulus over strong ones
        if (_chunks != null && DisplayServer.GetName() != "headless") AddChild(new World.ThermalCues(_chunks, origin));

        // occasions: the treat / gift hunt (taken with the gather hold) and the seasonal hat
        if (Systems.On(Systems.Occasions))
        {
            AddChild(new Occasions.OccasionHunt());
            AddChild(new Occasions.OccasionHats(() => LocalPlayer, items.Inventory));
        }

        // solid trunks around whatever asks for collision
        var trees = new World.TreeColliders(_chunks, origin);
        AddChild(trees);

        // Everything that kept what it read from tiles forgets it when the world under them
        // changes: real terrain arriving where generated ground was, or a rebase. The player is
        // put down again only if the ground under them is what went — this fires on every merge,
        // and snapping someone mid-jump to the ground over a change 20 km away would be a bug.
        Ground!.TerrainReplaced += affected =>
        {
            Audio.Surfaces.Forget();
            _ambience?.ForgetTiles();
            gathering?.Forget();
            _traffic?.Forget();
            trees.Forget();
            Occasions.OccasionTowns.Reload();
            if (LocalPlayer is { } player
                && (affected == null || affected(Ground!.TileAt(player.GlobalPosition))))
                player.RequestReplacement();
        };

        // says so when the ground in view is generated rather than surveyed
        AddChild(new GeneratedTerrainNote(_chunks, origin, _earth is { } earthWorld
            // a fixture course's leaves are all there is: never the fill's
            ? at =>
            {
                if (earthWorld.Leaves.IsFixture) return false;
                var g = origin.ToGlobal(at).Geodetic;
                return !earthWorld.IsReal(Terrain.Leaves.LeafFrames.LeafAt(g.LatDeg, g.LonDeg));
            }
            : null));
        // "--inventory" opens the panel once the player exists, for screenshotting it
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--inventory") >= 0)
            GetTree().CreateTimer(1.5).Timeout += () => items.Ui.Open();

        // F4 records a session's performance to user://perf_logs; F3 shows the live numbers
        var recorder = new PerfRecorder(_chunks, origin,
            () => (_gpx?.Active == true ? "replay" : _onFoot ? "foot" : "fly") + (_networked ? "+net" : ""));
        AddChild(recorder);
        AddChild(new PerfOverlay(_chunks, _cache, recorder));

        // F9 or /debug: overlays, terrain layers and view modes, alone or as an admin (#339)
        var debug = new DebugMenu(_chunks, origin, () => _nearTrees, Toast,
            scale => _chat?.Send($"/speed {scale.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}"),
            _earth, () => _earthGlobe != null && IsInstanceValid(_earthGlobe) ? _earthGlobe : null);
        AddChild(debug);
        _chat.DebugRequested += debug.Open;
        _chat.DebugToolsRequested += debug.ApplyTools;
        if (DebugMenuCheck.Requested) AddChild(new DebugMenuCheck(items, debug, _chunks, _earth));

        // G opens a GPX track for playback; the session owns its own camera and HUD
        // on the world's ground in either frame (#1752): the leaves and their stand-ins under --frame earth
        var replayWorld = _earth != null
            ? new ReplayWorld { Ground = Ground!, Idle = () => EarthIdle, IdleStatus = () => EarthStatus }
            : ReplayWorld.OnFlat(_chunks);
        _gpx = GpxSession.Create(replayWorld, origin, _spectator);
        _gpx.ExitRequested += () => EnterMode(GameMode.Explore);
        AddChild(_gpx);

        // the ride picker is otherwise only reachable by pressing E: "--ridemenu" opens it, for screenshotting it
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--ridemenu") >= 0)
            Callable.From(() => _rides.Open()).CallDeferred();

        await Breathe();
        if (!IsInsideTree()) return;

        // Decide the starting mode before the verification tools run, so a --shot of a
        // --gpx race sees the same world state a player would. ShotRunner then takes the
        // camera back for itself.
        StartLaunch(placedByTool);

        var kit = new ToolKit(items, gathering, birds);
        foreach (var tool in tools)
        {
            if (tool.Start == null || !tool.Requested()) continue;
            if (tool.Anchor == ToolAnchor.AtTarget)
            {
                var (e, n) = SpawnPoint.ParseTarget(Launch);
                _spectator.Position = origin.ToWorld(e, n, 1200);
            }
            else if (tool.Anchor == ToolAnchor.Dropped) Ground?.RemoveAnchor(_spectator);
            AddChild(tool.Start(kit));
            return;
        }
    }

    /// <summary>Where a verification tool wants the streaming anchor: on the <c>--at</c> spot, gone, or left to the tool.</summary>
    private enum ToolAnchor { AtTarget, Dropped, Own }

    /// <summary>A verification tool: whether the command line asks for it, and how it starts (null: started elsewhere).</summary>
    private readonly record struct ToolRun(Func<bool> Requested, ToolAnchor Anchor, Func<ToolKit, Node>? Start);

    /// <summary>What some tools need that only exists once the items are built.</summary>
    private readonly record struct ToolKit(Items.ItemController Items, Loot.Gathering Gathering, Birds.BirdLife Birds);

    /// <summary>A tool that drives the spectator camera itself: no fly controls, the pointer free.</summary>
    private void FreeSpectator()
    {
        _spectator!.SetProcess(false);
        _spectator.SetProcessUnhandledInput(false);
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
    }

    /// <summary>
    /// Starts the session this world was built for: joins the server, loads the GPX tracks, or
    /// just explores. A tool that places the camera itself (<paramref name="placedByTool"/>) is
    /// left to do so.
    /// </summary>
    private void StartLaunch(bool placedByTool)
    {
        _bootDone = true;
        _loadClock = 0;
        Npc.News.NewsClient.Start();   // the day's news for NPCs (#2347): cache now, sync in the background
        switch (Launch.Mode)
        {
            case GameMode.Multiplayer:
                // on the phone, not before the local player's largest methods are compiled (#2137, TrackLoading)
                if (JitWarmup.HoldsJoin)
                {
                    _joinAfterWarmup = true;
                    GD.Print("[world] joining once the player's code is compiled ahead (Mono)");
                }
                else StartNetworking(Launch.Endpoint);
                if (!Launch.FromCommandLine) Callable.From(() => EnterMode(GameMode.Multiplayer)).CallDeferred();
                break;
            case GameMode.GpxReplay:
                // each track joins the race as another ghost
                foreach (string path in Launch.GpxPaths)
                    Callable.From(() => _gpx!.Load(path)).CallDeferred();
                Callable.From(() => EnterMode(GameMode.GpxReplay)).CallDeferred();
                break;
            default:
                if (!placedByTool) Callable.From(() => EnterMode(GameMode.Explore)).CallDeferred();
                break;
        }
    }

    /// <summary>
    /// One frame for the loading screen to draw, between the heavy steps of building the world.
    /// Not for command-line runs, whose tools expect everything built in one go as before.
    /// </summary>
    private async Task Breathe()
    {
        if (Launch.FromCommandLine) return;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Report(LoadStage stage, float fraction, string detail = "")
    {
        if (Stage is LoadStage.Ready or LoadStage.Failed) return;
        Stage = stage;
        LoadFraction = Mathf.Max(LoadFraction, fraction);
        LoadDetail = detail;
    }

    /// <summary>
    /// Works out how far the session is from playable: connected, terrain synced, our player
    /// spawned, the spawn on the ground, the tile under the camera drawn (any detail; with its
    /// collision when a body stands there), and the far horizon drawn around it, so you never
    /// land in a void. A world that cannot finish the terrain in 25 s goes ahead anyway: the
    /// tiles around you stream in while you play.
    /// </summary>
    private void TrackLoading(double delta)
    {
        // --seat puts its own screen up from the first moment there is a world (a command-line run
        // has no loading screen), and keeps it until the seat is taken, Ready or not
        if (_bootDone && !_seatAsked && Launch.Mode == GameMode.Explore && SeatStart.Requested is { } seatKind)
        {
            _seatAsked = true;
            _seatStart = new SeatStart(this, seatKind);
        }
        if (_seatStart is { Done: false } seating && Stage is LoadStage.Ready or LoadStage.Failed) seating.Step(delta);
        if (!_bootDone || Stage is LoadStage.Ready or LoadStage.Failed || _chunks == null) return;
        _loadClock += delta;

        if (Launch.Mode == GameMode.Multiplayer)
        {
            if (_joinAfterWarmup)
            {
                // compiled on a background thread since boot (JitWarmup): joined first, the server's spawn of this
                // player froze a phone for 20 s and its synchronizers for 155 s more, and ENet dropped it (#2137)
                if (JitWarmup.HoldsJoin && _loadClock < JoinWarmupMaxS)
                {
                    Report(LoadStage.Connecting, 0.12f, "Getting ready to join");
                    return;
                }
                _joinAfterWarmup = false;
                _loadClock = 0;
                StartNetworking(Launch.Endpoint);
            }
            if (!_connected)
            {
                Report(LoadStage.Connecting, 0.12f, Launch.Endpoint);
                // ENet's own give-up takes half a minute; nobody wants to stare at that
                if (_loadClock > 15) Fail($"No answer from {Launch.Endpoint}. Is the server running, and its port open?");
                return;
            }
            if (_terrainSync is { IndexFinished: false })
            {
                Report(LoadStage.SyncingTerrain, 0.2f, LoadDetail);
                return;
            }
            if (SpawnPending)
            {
                Report(LoadStage.PlacingYou, 0.25f);
                if (_awaitingServerSpawn && _loadClock > 45) Fail("The server never said where to start.");
                return;
            }
            if (LocalPlayer == null || !_onFoot)
            {
                Report(LoadStage.WaitingForPlayer, 0.28f);
                // an earth world's first fill leaves can take most of a minute (#1682): not while they still load
                if (_loadClock > 45 && (_loadClock > SpawnPoint.LoadingWaitS || !EarthLoading())) Fail("The server never spawned your player.");
                return;
            }
        }

        if (SpawnPending)
        {
            Report(LoadStage.PlacingYou, 0.32f);
            return;
        }

        // Explore from the menus starts on foot, on open ground (#517), behind this screen; so does
        // a --seat run, which then takes its seat here too, so nothing is played before it is in
        if ((Launch is { Mode: GameMode.Explore, FromCommandLine: false } || _seatStart != null) && !_groundStarted)
        {
            _groundStarted = true;
            if (!_onFoot && _player == null)
            {
                AddChild(_player = new FootPlayer { Name = "Player", Terrain = Ground });
                EnterFootMode(_player);
                _groundStart = new GroundStart(Ground!, _player);
                if (_worldOrigin != null) _seatStart?.Attach(_player, _chunks, _worldOrigin);
            }
        }
        if (_groundStart is { Done: false } ground && !ground.Step(delta))
        {
            Report(LoadStage.PlacingYou, 0.34f);
            return;
        }
        if (_seatStart is { Done: false } seated && !seated.Step(delta))
        {
            Report(LoadStage.PlacingYou, 0.35f);
            return;
        }

        var eye = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        var (done, total) = _chunks.PlayableNear(eye, 0);
        _terrainClock += delta;
        bool timedOut = _terrainClock > 25;
        if (!timedOut && (total > 0 ? done < total : _terrainClock <= 6))
        {
            Report(LoadStage.BuildingTerrain, total > 0 ? 0.35f + 0.25f * done / total : 0.35f,
                total > 0 ? $"{done} / {total} tiles around you" : "");
            return;
        }

        // The horizon is not needed to spawn (#1380): once the ring-0 tile is playable and the body is
        // grounded (the gates above), a joining player goes in and the lattice finishes behind the
        // screen. Its blocks stream nearest first, and the safety timeout above still applies.
        // Command-line solo runs keep waiting for it: their shots and probes expect it drawn.
        var horizon = _chunks.Horizon?.Progress();
        bool nearReady = total > 0 && done >= total;
        bool horizonBehind = Launch.Mode == GameMode.Multiplayer || !Launch.FromCommandLine;
        // the earth world has no flat horizon (#1699): its far ground is the globe's
        if (_earth != null) { }
        else if (horizonBehind)
        {
            // only when nothing near is ready and the horizon is still unknown is there nothing to show yet
            if (!timedOut && horizon == null && !nearReady)
            {
                Report(LoadStage.DrawingHorizon, 0.6f);
                return;
            }
        }
        else
        {
            // The horizon's lattice is generated at boot (or read from its cache) while the steps
            // above run; its blocks then stream nearest first.
            if (!timedOut && horizon == null)
            {
                Report(LoadStage.DrawingHorizon, 0.6f);
                return;
            }
            if (!timedOut && horizon is { Done: var hd, Total: var ht } && hd < ht)
            {
                Report(LoadStage.DrawingHorizon, 0.6f + 0.4f * hd / ht, $"{hd} / {ht} blocks of horizon");
                return;
            }
        }

        // what loading left, compacted while the loading screen is still up (#2334)
        HeapKeeper.AtWorldReady();
        Stage = LoadStage.Ready;
        LoadFraction = 1;
        GD.Print($"[world] ready after {_loadClock:F1} s ({done}/{total} tiles near, "
            + $"horizon {(horizon is { } hp ? $"{hp.Done}/{hp.Total}" : "loading")})");
    }

    /// <summary>A menu closed over this world: hand the pointer back to the mode that wants it.</summary>
    public void ResumeControl()
    {
        if (_mode is GameMode.Explore or GameMode.Multiplayer) MouseCapture.Capture();
    }

    /// <summary>An earth world still loading leaves round its foci (the spawn's among them).</summary>
    private bool EarthLoading() => _earth is { Idle: false };

    /// <summary>Whether the earth world's leaf under a point is still to come (#2365).</summary>
    private bool EarthAwaits(Vector3 at) => _earth?.AwaitsGround(at) == true;

    private static long CacheCapBytes => (long)(GameSettings.Current.CacheGb * 1024 * 1024 * 1024);

    /// <summary>The generated fill is on regardless of its setting: offline with no terrain data, it is the only ground.</summary>
    private bool _fillForced;
    private bool FillOn => GameSettings.Current.GeneratedFill || _fillForced;

    /// <summary>
    /// A fixture course (the fun world among them) is played on its own leaves under <c>--frame earth</c>, offline and
    /// online (the server stands on its own copy, #1683). What stands on it is laid as the leaves are (#1649, #1648).
    /// </summary>
    private bool CourseOnLeaves => GameSettings.Current.Frame == WorldFrame.Earth;

    /// <summary>
    /// <c>--earthcheck</c>: on a fixture course along its longest reach from the start, 300 m into the leaves' margin
    /// (on <c>straight</c> past the 3 km re-anchor), at 60 m/s; on a region north-east for 4.5 km.
    /// </summary>
    private Terrain.Earth.EarthCheck EarthCheckFor(WorldOrigin origin)
    {
        if (_earth?.Leaves.IsFixture != true || Systems.FixtureCourse is not { } name || Terrain.Fixture.FixtureCourse.Create(name) is not { } course)
            return new Terrain.Earth.EarthCheck(Ground!, origin) { Earth = _earth, Source = WorldSource };
        var (minX, minY, maxX, maxY) = course.Bounds(0);
        // course metres east and north; the world's x east, -z north
        var (reach, dir) = new[] { (maxX, Vector3.Right), (-minX, Vector3.Left), (maxY, Vector3.Forward), (-minY, Vector3.Back) }.MaxBy(r => r.Item1);
        return new Terrain.Earth.EarthCheck(Ground!, origin) { Earth = _earth, Source = WorldSource, ExpectTown = false, Direction = dir, TravelM = (float)reach + 300f, LegM = (float)reach + 300f, Speed = 60f };
    }

    /// <summary>
    /// <c>--reanchorcheck</c> (#1710): on a fixture course along its longest reach from the start (legs that long, 200 m
    /// short of its end); on a region north-east, in 3 km legs.
    /// </summary>
    private ReanchorCheck ReanchorCheckFor(WorldOrigin origin)
    {
        if (_earth?.Leaves.IsFixture != true || Systems.FixtureCourse is not { } name || Terrain.Fixture.FixtureCourse.Create(name) is not { } course)
            return new ReanchorCheck(Ground!, origin);
        var (minX, minY, maxX, maxY) = course.Bounds(0);
        var (reach, dir) = new[] { (maxX, Vector3.Right), (-minX, Vector3.Left), (maxY, Vector3.Forward), (-minY, Vector3.Back) }.MaxBy(r => r.Item1);
        return new ReanchorCheck(Ground!, origin) { Direction = dir, LegM = Mathf.Max(500f, (float)reach - 200f) };
    }

    /// <summary>
    /// The earth world's leaves (#1510, G2 C1 PR 3): a fixture course's alone, or the region's and, with the generator,
    /// the fill round them (its domain round the start, as the flat world's), blended into them.
    /// </summary>
    private Terrain.Leaves.EarthLeaves EarthLeaves(bool fixture, IChunkSource source, ProceduralWorld? generated, double startE, double startN)
    {
        Terrain.Leaves.EarthLeaves leaves;
        if (fixture && source is Terrain.Fixture.FixtureChunkSource course)
        {
            var built = Terrain.Fixture.FixtureLeaves.At(course);
            leaves = Terrain.Leaves.EarthLeaves.Fixture(built.Leaves.Contains, built.Build);
            GD.Print($"[earth] fixture course {course.Course.Name} on {built.Leaves.Count} leaves");
        }
        // the region's and the fill, as the server builds them (#1682): --no-fill-roads leaves RoadGen's stage out
        else return Terrain.Earth.GameLeaves.Region(generated, startE, startN, () => FillOn);
        leaves.Log = s => GD.Print(s);
        return leaves;
    }

    private void OnSettingsChanged()
    {
        if (_chunkSource != null) _chunkSource.MaxCacheBytes = CacheCapBytes;
        foreach (var m in _worldMaterials) FogUniforms.Apply(m);
        // before the terrain takes the settings: its rings and mesh detail are the style's
        if (StyleKit.Restyle()) ApplyStyle();
        _chunks?.ApplySettings(GameSettings.Current);
        _chunks?.SetFallbackEnabled(FillOn);
        if (_ambience != null) _ambience.Volume = Audio.SfxBus.SliderGain(GameSettings.Current.AmbienceVolume);
        SetCameraFar(GameSettings.Current.CameraFar);
        PublishAppearance();
    }

    private double _appearanceIn;

    /// <summary>
    /// The figure chosen in the Character menu (#394, #806) onto this peer's own player, which
    /// replicates it (<see cref="FootPlayer.AppearanceBits"/>). Right away on a settings change,
    /// and every 0.25 s for a player that just spawned or respawned (or a probe's in-memory set).
    /// </summary>
    private void PublishAppearance()
    {
        if (LocalPlayer is not { } p || !IsInstanceValid(p) || !p.IsMultiplayerAuthority()) return;
        int chosen = GameSettings.Current.AppearanceBits;
        if (p.AppearanceBits != chosen) p.AppearanceBits = chosen;
        // the suit (#2178): a code that does not decode is no suit, whatever the file says
        string want = GameSettings.Current.FursuitCode ?? "";
        if (p.FursuitCode != want) p.FursuitCode = Avatar.Fursuit.Decode(want) != null ? want : "";
    }

    /// <summary>
    /// The rest of the world after <see cref="StyleKit.Restyle"/> moved every material over: the
    /// style's environment and sun. The terrain's rings and mesh detail follow in
    /// <see cref="ChunkManager.ApplySettings"/>, which rebuilds the tiles in place when the detail
    /// changed. The network session, the player and physics are untouched.
    /// </summary>
    private void ApplyStyle()
    {
        GD.Print($"[style] {StyleKit.Applied}");
        if (_worldEnvironment != null)
        {
            var environment = StyleKit.NewEnvironment();
            _worldEnvironment.Environment = environment;
            _dayNight?.SetEnvironment(environment);
            World.Fun.FunBackdrop.Instance?.Restyle(environment);
        }
        ApplySun();
        ApplyNearTrees();
        ApplyPhotos();
        _pistes?.Apply();
    }

    /// <summary>
    /// The SWISSIMAGE drape (<see cref="PhotoLayer"/>) while the style has one: on the tiles'
    /// terrain material, from the local terrain folder's photos.
    /// </summary>
    private void ApplyPhotos()
    {
        bool want = StyleKit.HasPhotos && _chunks != null && _worldOrigin != null && _worldMaterials.Length > 0;
        if (want == (_photos != null)) return;
        _photos?.QueueFree();
        _photos = null;
        if (!want) return;
        _photos = new PhotoLayer(_chunks!, _worldOrigin!, _worldMaterials[0], TerrainPaths.FindChunkDir());
        AddChild(_photos);
    }

    /// <summary>
    /// The 3D trees near the camera, culled per tree, while the style's trees are too heavy to
    /// leave per tile (<see cref="MeshDetail.High"/>). The tiles hand their trees over as they
    /// rebuild at the new detail (<see cref="ChunkManager.RebuildVisuals"/>).
    /// </summary>
    /// <summary>What the audio systems listen from: the body's ears (#375), else the camera.</summary>
    private Node3D? EarNode() => Audio.Ears.Ready ? Audio.Ears.Instance : GetViewport().GetCamera3D();

    private void ApplyNearTrees()
    {
        // every restyle: each style has its own trees and range
        _nearTrees?.QueueFree();
        _nearTrees = null;
        if (StyleKit.Detail != MeshDetail.High || !StyleKit.TreeLod || _chunks == null || _treeMaterial == null) return;
        var (cone, crown) = ChunkNode.HighDetailTrees(_treeMaterial);
        _nearTrees = new NearTrees(CatalogueTree(ModelCatalog.TreeConifer) ?? cone,
            CatalogueTree(ModelCatalog.TreeBroadleaf) ?? crown, StyleKit.TreeReach);
        // under the terrain, an origin container: the floating origin moves it with the tiles
        // the earth world's leaves draw theirs there (#1510): the flat streamer is out of the tree
        ((Node?)_earth ?? _chunks!).AddChild(_nearTrees);
        // the debug menu may have hidden the trees before this style made its own
        _nearTrees.Visible = (_chunks.HiddenLayers & TileLayers.Trees) == 0;
    }

    /// <summary>
    /// The applied style's model for a tree (<see cref="ModelCatalog"/>), with its bark and leaf
    /// materials; null where the style has none and the builders' trees serve.
    /// </summary>
    private static Mesh? CatalogueTree(string id)
    {
        if (ModelCatalog.Mesh(id) is not { } model) return null;
        var mesh = (ArrayMesh)model.Duplicate();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            mesh.SurfaceSetMaterial(s, StyleKit.TreeSurface(id, ImpostorBake.IsLeaves(mesh, s)));
        return mesh;
    }

    /// <summary>The style's sun, or none: made here, pointed by <see cref="World.DayNight"/>.</summary>
    private void ApplySun()
    {
        _sun?.QueueFree();
        _sun = StyleKit.NewSun();
        if (_sun != null) AddChild(_sun);
        if (_dayNight != null) _dayNight.Sun = _sun;
    }

    private void OnRebuildRequested() => _chunks?.RebuildVisuals();

    /// <summary><c>/style</c> picked a style for this session.</summary>
    private void OnStyleChosen()
    {
        if (!StyleKit.Restyle()) return;
        ApplyStyle();
        _chunks?.ApplySettings(GameSettings.Current);
    }

    private void Toast(string message) => _items?.Ui.Toast(message);

    /// <summary>
    /// The adventure's navigation (#1226): the travel network and pins (the server's, offline this client's), the
    /// compass, the target marker, the guiding gust, the travel signs, the departure board, the map's pins and points.
    /// </summary>
    private void AddNavigation(Adventure.AdventureService adventure, Items.ItemController items, Func<double, double, float?> ground)
    {
        var travel = Adventure.Navigation.AdventureTravel.Create(adventure, server: false, networked: Launch.Networked);
        travel.GroundAt = ground;
        travel.UnlockedPoint += poi => Adventure.Places.StampToast.Instance?.Post("Travel point unlocked",
            $"{poi.Name} · {Adventure.Navigation.TravelNetwork.LineName(Adventure.Navigation.TravelNetwork.KindOf(poi.Kind))}");
        travel.Refused += why => Toast(why);
        Adventure.Navigation.NavTarget.GroundAt = ground;
        Adventure.Navigation.AdventureCompass.Me = () => _onFoot && LocalPlayer is { } me ? me.Global : null;
        Adventure.Navigation.AdventureCompass.PeerAt = peer => _players?.GetNodeOrNull<FootPlayer>(peer.ToString()) is { } body ? body.Global : null;
        Adventure.Navigation.TargetMarker.Origin = () => _worldOrigin;
        Avatar.AircraftCockpit.Origin = () => _worldOrigin;
        Adventure.Navigation.GuidingWind.Body = () => _onFoot ? LocalPlayer : null;
        Adventure.Navigation.GuidingWind.Hint = Toast;
        Adventure.Navigation.DepartureBoard.BodyState = () => LocalPlayer is { } me
            ? (me.Down != 0 || me.KnockedOut, me.RidingWith != 0 || !Adventure.Navigation.TravelNetwork.MayTravelAs(me.RideKindId)) : (false, false);
        AddChild(new Adventure.Navigation.AdventureCompass());
        AddChild(new Adventure.Navigation.TargetMarker());
        AddChild(new Adventure.Navigation.GuidingWind());
        AddChild(new Adventure.Navigation.TravelCurtain());
        AddChild(new Adventure.Navigation.TravelSigns(() => _onFoot ? LocalPlayer : null, () => _worldOrigin,
            p => Ground is { } gr && gr.TryGetHeight(p, out float h) ? h : null));
        Adventure.Navigation.DepartureBoard.Register();
        Adventure.Navigation.NavMapOverlay.Register();
        // the point the chat's Map button shows (#1277)
        World.Locate.LocateMapPin.Register();
        if (Adventure.Navigation.NavCheck.Requested) AddChild(new Adventure.Navigation.NavCheck(items, () => LocalPlayer));
        if (Adventure.Navigation.TravelCheck.Requested) AddChild(new Adventure.Navigation.TravelCheck(items, () => LocalPlayer));
        if (Adventure.Navigation.NavNetProbe.Role != null) AddChild(new Adventure.Navigation.NavNetProbe(items));
    }

    /// <summary>Boarding a Battle Royale on the fly camera (#425): back into the body, where it stands; out of creative mode.</summary>
    private void OnPermissionsChanged()
    {
        if (Permissions.InMatch && !_onFoot && _chunks != null && LocalPlayer is { } body) EnterFootMode(body, inPlace: true);
        // nor in creative mode (#1002)
        if ((Permissions.InMatch || _networked && !Permissions.CanTeleport) && LocalPlayer is { Creative: true } flyer)
        {
            flyer.Creative = false;
            Toast("Survival mode.");
        }
    }

    /// <summary>
    /// Leaving to the title frees this world: everything static it subscribed to lets go here,
    /// or the next world's events would call into freed nodes (<c>docs/notes/ui/teardown.md</c>).
    /// </summary>
    public override void _ExitTree()
    {
        World.WaterField.Bind(null);
        World.WaterField.SetSeaState(0f);
        GameSettings.Changed -= OnSettingsChanged;
        if (NetworkChunkSource.Active == _chunkSource) NetworkChunkSource.Active = null;
        Permissions.Changed -= OnPermissionsChanged;
        StyleCommand.RebuildRequested -= OnRebuildRequested;
        StyleKit.Chosen -= OnStyleChosen;
        NearTrees.Forget();
        Terrain.Vineyard.NearVines.Forget();
        Vehicles.VehicleManager.Refused -= Toast;
        Trainer.FtpWatch.Said -= Toast;
        Movie.MovieSession.Said -= Toast;
        Vehicles.PassengerService.Said -= Toast;
        Terrain.Construction.CraneService.Said -= Toast;
        if (_networked)
        {
            Multiplayer.ConnectedToServer -= OnConnected;
            Multiplayer.ConnectionFailed -= OnConnectionFailed;
            Multiplayer.ServerDisconnected -= OnServerDisconnected;
        }
    }

    /// <summary>Switches mode, tearing down whatever the previous one owned.</summary>
    private void EnterMode(GameMode mode)
    {
        if (_chunks == null || _spectator == null || _gpx == null) return;

        // leaving replay always disposes the race; nothing else holds state to drop
        if (_gpx.Active && mode != GameMode.GpxReplay)
        {
            _gpx.SetReturnCamera(_onFoot && LocalPlayer != null ? LocalPlayer.Camera : _spectator);
            _gpx.End();
            ParkExploreAnchor(false);
        }

        switch (mode)
        {
            case GameMode.Explore:
                if (_onFoot && LocalPlayer != null) LocalPlayer.Camera.Current = true;
                else _spectator.Current = true;
                // behind the loading screen the pointer stays free for its Cancel button
                if (MenuOpen?.Invoke() != true) MouseCapture.Capture();
                break;

            case GameMode.GpxReplay:
                _gpx.SetReturnCamera(_onFoot && LocalPlayer != null ? LocalPlayer.Camera : _spectator);
                ParkExploreAnchor(true);
                _gpx.Begin();
                break;

            case GameMode.Multiplayer:
                if (!_networked && !_joinAfterWarmup) StartNetworking(Launch.Endpoint);
                if (MenuOpen?.Invoke() != true) MouseCapture.Capture();
                break;
        }

        _mode = mode;
        GD.Print($"[world] mode: {mode}");
    }

    /// <summary>Whether replay has taken the exploring anchor off the streamer.</summary>
    private bool _exploreAnchorParked;

    /// <summary>
    /// Takes the exploring camera off the streamer while a replay owns the screen.
    ///
    /// <para>
    /// The spectator is registered as a streaming anchor at boot and stays wherever it was left
    /// — the Riddes spawn, usually. A GPX track can be a hundred kilometres away, and every
    /// anchor pulls its own nine-ring box, so leaving it registered meant streaming <b>722</b>
    /// tiles for a run that needs 361, with the other 361 permanently off camera. Worse for the
    /// video exporter, which waits for the world to settle before every frame and was therefore
    /// waiting on terrain nobody would ever see.
    /// </para>
    /// </summary>
    private void ParkExploreAnchor(bool parked)
    {
        if (_chunks == null || _spectator == null || parked == _exploreAnchorParked) return;
        _exploreAnchorParked = parked;

        // exactly one of the two is registered at a time — see EnterFoot/LeaveFoot
        Node3D anchor = _onFoot && LocalPlayer != null ? LocalPlayer : _spectator;
        if (parked) Ground?.RemoveAnchor(anchor);
        else Ground?.AddAnchor(anchor);
    }

    /// <summary>
    /// Offline, the server's bot system (bots run offline too): a <c>Players</c> container for the bots' bodies (the
    /// player stays outside it, as offline always), this world's <see cref="PlayerReplication"/> spawner and a
    /// <see cref="Bots.BotDirector"/>. Every bot mode then runs here as on a dedicated server, on the client's own
    /// ground and collision (a body is a collision anchor) and the interiors' bot collision. Torn down if a network game
    /// starts in this world (<see cref="TearDownOfflineBots"/>): the server runs its own.
    /// </summary>
    private void SetUpOfflineBots(WorldOrigin origin)
    {
        if (_players != null) return;
        _players = new Node3D { Name = "Players" };
        _players.AddToGroup(OriginShifter.ContainerGroup);
        AddChild(_players);
        _offlineSpawner = PlayerReplication.CreateSpawner(origin);
        AddChild(_offlineSpawner);
        AddChild(Bots.BotDirector.CreateOffline(_offlineSpawner, _players, () => _onFoot ? LocalPlayer : null));
        Bots.BotDriving.LeafRoads = _earth != null ? _earth.Leaves.RoadsOf : null;
        if (Interiors.InteriorManager.Instance is { } interiors) interiors.Players = _players;
    }

    private MultiplayerSpawner? _offlineSpawner;

    /// <summary>The offline bots go before a network game starts in this world: its server runs the bots.</summary>
    private void TearDownOfflineBots()
    {
        if (_offlineSpawner == null) return;
        if (GetNodeOrNull(Bots.BotDirector.NodeName) is { } director) { RemoveChild(director); director.QueueFree(); }
        RemoveChild(_offlineSpawner);
        _offlineSpawner.QueueFree();
        _offlineSpawner = null;
        if (_players != null) { RemoveChild(_players); _players.QueueFree(); _players = null; }
        if (Interiors.InteriorManager.Instance is { } interiors) interiors.Players = null;
    }

    private void StartNetworking(string host)
    {
        if (_networked) return;
        if (!Systems.On(Systems.Network)) { Fail("The network is off for this run (--systems)."); return; }
        TearDownOfflineBots();
        _networked = true;

        // The chat node (World/Chat, made at boot) is already where the server's RPCs route.
        if (Items.EconomyProbe.Password != null && _items != null && _chat != null)
            AddChild(new Items.EconomyProbe(_chat, _items.Inventory));

        // World/Invites and World/Parties on both sides (#840): what others ask of this player
        AddChild(InviteService.CreateClient());
        AddChild(Parties.CreateClient());

        // World/Race on both sides; the client side puts this player on the grid and times the run
        var race = World.RaceManager.CreateClient(_worldOrigin!);
        race.LocalPlayer = () => LocalPlayer;
        AddChild(race);

        // World/Fight on both sides (#495): the challenge, the match state, and its screen
        AddChild(Combat.FightManager.CreateClient());
        AddChild(new Combat.FightHud());
        AddChild(new Combat.SwordHud());   // #1371
        AddChild(new Combat.SwordImpact());
        AddChild(Combat.AuraManager.CreateClient());
        AddChild(new Combat.AuraHud());
        AddChild(new Combat.AuraPlanner());
        AddChild(new Combat.AuraWatchHud());
        // Schwingen (#1269): the bout, its screen, and the Älplerfest's sawdust ring
        AddChild(Combat.SchwingManager.CreateClient());
        AddChild(new Combat.SchwingHud());

        // World/BattleRoyale (#177): the match HUD, the zone, the drop and the way back
        var br = BattleRoyale.BrManager.CreateClient(_worldOrigin!);
        br.LocalPlayer = () => _onFoot ? LocalPlayer : null;
        br.Inventory = () => _items?.Inventory;
        br.Teleport = (e, n, label) => _teleporter?.TeleportTo(e, n, label) == true;
        br.AddAnchor = node => Ground?.AddAnchor(node);
        br.RemoveAnchor = node => Ground?.RemoveAnchor(node);
        br.Source = () => TileFiles;
        // the match's crates (#194): drawn on this client's own ground
        var crates = BattleRoyale.BrCrates.Create(this, _worldOrigin!, server: false);
        crates.GroundAt = at => Ground is { } gr && gr.TryGetSurface(at, out float h) ? h : null;
        br.Places = () => (IEnumerable<Terrain.Format.Place>?)_places?.All ?? Array.Empty<Terrain.Format.Place>();
        AddChild(br);
        if (CarSwitchCheck.Create(() => LocalPlayer, () => _players) is { } switchCheck) AddChild(switchCheck);
        if (RadioSyncCheck.Create(() => LocalPlayer, () => _players, _items?.Inventory) is { } radioCheck) AddChild(radioCheck);
        if (_items != null && Items.CarCdCheck.Create(() => LocalPlayer, () => _players, _items.Inventory, networked: true) is { } carCdCheck) AddChild(carCdCheck);
        if (Items.DropCheck.Create(() => LocalPlayer, () => _players, _items) is { } dropCheck) AddChild(dropCheck);
        if (_items != null && Items.BonkCheck.Create(() => LocalPlayer, () => _players, _items.Inventory) is { } bonkCheck) AddChild(bonkCheck);
        if (Audio.Live.WebRadioCheck.Create(() => LocalPlayer, () => _players, networked: true) is { } webRadioCheck) AddChild(webRadioCheck);

        _chat!.Kicked += OnKicked;

        // Merges the server's tile list so tiles this client never shipped with become streamable.
        _terrainSync = new ClientTerrainSync(_streamer!, _chunks!) { ServerKey = _serverKey, CachedIndexMerged = _cachedIndexMerged };
        // the earth world's leaves this copy lacks come from the server (#1655): its index, then each leaf by key through
        // the tile cache; what was drawn, blended or collided before it came is read again
        if (_earth is { } earthWorld && _chunkSource is { } leafCache && !earthWorld.Leaves.IsFixture)
        {
            _terrainSync.WantsLeaves = true;
            _terrainSync.LeafIndexReceived += index =>
                Callable.From(() =>
                {
                    if (!IsInstanceValid(earthWorld)) return;
                    var changed = earthWorld.Store.UseRemote(index, leafCache.FetchLeaf);
                    GD.Print($"[earth] the server's leaves: {earthWorld.Store.RemoteCount} this copy lacks, {changed.Count} changed");
                    earthWorld.Refresh(changed);
                    if (changed.Count > 0) GetNodeOrNull<World.Globe>("Globe")?.RefreshLeaves();
                }).CallDeferred();
        }
        // and its globe's pyramid (#1656): every level the globe draws, by quadtree request through the tile cache; the fill
        // stands on the server's own pyramid (or on the generator, as the server's, when it has none), so it waits for it
        if (_earth is { } pyramidWorld && _chunkSource is { } pyramidCache && !pyramidWorld.Leaves.IsFixture && World.GlobeData.Earth is { } chain)
        {
            _terrainSync.WantsPyramid = true;
            pyramidWorld.Leaves.AwaitPyramid();
            _terrainSync.PyramidIndexSettled += index =>
                Callable.From(() =>
                {
                    if (!IsInstanceValid(pyramidWorld)) return;
                    var changed = index != null ? chain.UseRemote(index, pyramidCache.FetchPyramid) : [];
                    var fill = index != null ? chain.ServerBase() : null;
                    pyramidWorld.Leaves.UsePyramid(fill);
                    GD.Print($"[earth] the server's pyramid: {(index != null ? $"{index.Count} tiles, {changed.Count} changed" : "none")}; the fill on "
                        + (fill != null ? $"it (to level {fill.FinestLevel})" : "the generator's own relief"));
                    pyramidWorld.Reread("the fill's base settled");
                    if (GetNodeOrNull<World.Globe>("Globe") is { } globe)
                    {
                        if (changed.Count > 0) globe.RefreshPyramid(changed);
                        globe.RefreshLeaves();
                    }
                }).CallDeferred();
        }
        // and the other bodies' pyramids (#1849): each body's index, then its tiles by key through the tile cache, the body's
        // number in the request; its globe and the ground on it read again what changed
        if (_earth != null && _chunkSource is { } bodyCache)
        {
            var wanted = new List<int>();
            foreach (var body in CelestialBody.All)
                if (World.Bodies.BodyData.HasGlobe(body)) wanted.Add((int)body.Id);
            _terrainSync.WantsBodies = wanted;
            _terrainSync.BodyPyramidIndexSettled += (body, index) =>
            {
                if (index == null) return;
                Callable.From(() =>
                {
                    var celestial = CelestialBody.Of((BodyId)body);
                    if (World.Bodies.BodyData.For(celestial) is not { } chain) return;
                    var changed = chain.UseRemote(index, (k, e, s) => bodyCache.FetchPyramid(k, e, s, body));
                    GD.Print($"[bodies] the server's pyramid for {celestial.Name}: {index.Count} tiles, {changed.Count} changed");
                    if (GetNodeOrNull<World.Bodies.BodyViews>("BodyViews")?.GlobeOf(celestial.Id) is { } globe)
                    {
                        globe.RefreshPyramid(changed);
                        globe.Ground?.Refresh();
                    }
                    if (World.Bodies.BodyFetchProbe.Wants(celestial)) AddChild(new World.Bodies.BodyFetchProbe(celestial, chain));
                }).CallDeferred();
            };
        }
        // the sync runs its continuations on the thread pool, and the chat log is UI
        _terrainSync.Status += line =>
            Callable.From(() =>
            {
                _chatUi?.Append(line, ChatKind.System);
                LoadDetail = line;
            }).CallDeferred();

        // The town index arrives after this UI was built, so it has to be told to re-read.
        _terrainSync.PlacesReceived += () =>
            Callable.From(() =>
            {
                _places?.ReloadIndex();
                _ambience?.ReloadPlaces();
                Occasions.OccasionTowns.Reload();
            }).CallDeferred();

        // The points of interest (#1224): the server's, from the cache dir the sync wrote it to
        _terrainSync.PoisReceived += () =>
            Callable.From(() => Adventure.Places.PoiCatalogueHost.Load(_chunks?.Source, _fixtureStart)).CallDeferred();

        // The landings (#377): the server's, and the tiles holding a pier build it again
        _terrainSync.LandingsReceived += index =>
            Callable.From(() =>
            {
                var before = World.Landings.Current;
                if (before.ToJson() == index.ToJson()) return;   // the same as this client's own
                World.Landings.Use(index);
                static bool Holds(Terrain.Format.LandingIndex l, Terrain.Format.TileId id) => l.RibbonsOf(id).Any() || l.BollardsOf(id).Any();
                _chunks?.RebuildPiers(id => Holds(before, id) || Holds(index, id));
                // on the leaves (#1736): those holding a deck before or now are read again, their furnishing and collision
                if (_earth != null)
                    _earth.RefreshFurniture(Terrain.Leaves.LeafPiers.Leaves(before).Union(Terrain.Leaves.LeafPiers.Leaves(index)).ToList());
            }).CallDeferred();

        // Same for the horizon: a client that shipped without one gets it during sync.
        _terrainSync.HorizonReceived += () =>
            Callable.From(() => _chunks?.Horizon?.Reload()).CallDeferred();
        AddChild(_terrainSync);

        // the version check comes first: nothing else is sent before the server welcomes us
        _handshake = Handshake.CreateClient();
        _handshake.Welcomed += () => GD.Print($"[world] the server speaks protocol {Handshake.Protocol}");
        _handshake.Refused += reason =>
        {
            RefusedForVersion = true;
            GD.PushWarning($"[net] {reason}");
            Multiplayer.MultiplayerPeer?.Close();
            ReportDisconnect(reason);
        };
        AddChild(_handshake);
        // then the account step (#1123, World/Accounts): this player joins for real only once the server admits it
        _accountGate = Net.Accounts.AccountGate.CreateClient();
        _accountGate.Welcomed += _ => OnWelcomed();
        _accountGate.Refused += reason =>
        {
            GD.PushWarning($"[net] {reason}");
            Multiplayer.MultiplayerPeer?.Close();
            ReportDisconnect(reason);
        };
        AddChild(_accountGate);
        if (Net.Accounts.AccountProbe.Expect != null) AddChild(new Net.Accounts.AccountProbe(_accountGate));

        // before any player arrives: each one's synchronizer asks it whom to send to
        InterestService.CreateClient(this);
        _players = new Node3D { Name = "Players" };
        _players.AddToGroup(OriginShifter.ContainerGroup);
        _players.ChildEnteredTree += node =>
        {
            if (node.Name == Multiplayer.GetUniqueId().ToString() && node is FootPlayer player)
                Callable.From(() => EnterFootWhenGrounded(player)).CallDeferred();
        };
        AddChild(_players);
        AddChild(PlayerReplication.CreateSpawner(_worldOrigin!));
        AddChild(World.RaceNpcs.CreateClient());   // World/Npcs: the path its RPC routes by
        if (NetSmoothProbe.ParseArgs() is { } smooth) AddChild(new NetSmoothProbe(_players, smooth.Seconds, smooth.Label, smooth.MinSpeed));
        if (WallOffProbe.ParseArgs() is { } wallOff) AddChild(new WallOffProbe(_players, _chunks!, _worldOrigin!, wallOff));
        var net = new NetworkManager { Name = "Net" };
        AddChild(net);
        // Handles bare hosts, host:port, and bracketed IPv6 — a plain colon split breaks on
        // the IPv6 address Tailscale hands out alongside the 100.x one.
        var (address, port) = NetworkManager.ParseEndpoint(host);
        net.StartClient(address, port);

        // named handlers: the multiplayer API is the tree's and outlives this world
        Multiplayer.ConnectedToServer += OnConnected;
        Multiplayer.ConnectionFailed += OnConnectionFailed;
        Multiplayer.ServerDisconnected += OnServerDisconnected;
        _mode = GameMode.Multiplayer;
    }

    private void OnConnected()
    {
        _connected = true;
        GD.Print($"[world] connected, peer id {Multiplayer.GetUniqueId()}");
        _handshake?.Begin();
    }

    /// <summary>The server speaks this client's protocol (<see cref="Handshake"/>) and admitted its account (<see cref="Net.Accounts.AccountGate"/>): join for real.</summary>
    private void OnWelcomed()
    {
        // The server assigns the final name — it deduplicates and sanitises — so this is
        // a request, not a claim.
        string requested = Launch.PlayerName;
        _chat?.AnnounceName(requested.Length > 0 ? requested : $"Rider{Multiplayer.GetUniqueId()}");
        // after the name, on the same ordered channel: the chat line about a birthday names the player (#1423)
        Occasions.Birthdays.BirthdayService.Instance?.SendMine();
        // hosted from the menu: the player who started the server runs it
        if (Launch.HostToken is { } token) _chat?.ClaimHost(token);

        // Fire and forget: the world is already playable on local tiles while this runs.
        _ = _terrainSync?.SyncAsync();
    }

    private void OnConnectionFailed()
    {
        GD.PushError("[world] connection failed");
        // a dead ENet peer makes every IsServer() on it an error, every frame: go offline instead
        Multiplayer.MultiplayerPeer = new OfflineMultiplayerPeer();
        Net.NetLink.Invalidate();
        Fail($"Could not connect to {Launch.Endpoint}. Is the server running, and its port open?");
    }

    private void OnServerDisconnected()
    {
        _chatUi?.Append("Disconnected from the server.", ChatKind.Error);
        Permissions.Reset();
        ReportDisconnect("The server closed the connection.");
    }

    private void OnKicked(string reason)
    {
        GD.Print($"[net] kicked: {reason}");
        ReportDisconnect($"Kicked from the server: {reason}");
    }

    /// <summary>
    /// Online, the world the server plays (#999), when it is not the one this client loaded: the
    /// shell leaves and joins again in that world (<see cref="GameShell"/>), behind the loading screen.
    /// </summary>
    public WorldChoice? ServerPlays { get; private set; }

    private void OnOtherWorld(string id)
    {
        GD.Print($"[net] the server plays world '{id}', this client loaded '{WorldChoice.ActiveId}'");
        if (WorldChoice.Find(id) is not { } world)
        {
            Fail("This server plays a test world this version of the game does not have.");
            return;
        }
        ServerPlays = world;
        Fail($"This server plays {world.Title}.");
    }

    private void ReportDisconnect(string reason)
    {
        if (_disconnectReported) return;
        _disconnectReported = true;
        if (Stage != LoadStage.Ready) Fail(reason);
        else Disconnected?.Invoke(reason);
    }

    private void Fail(string reason)
    {
        if (Stage is LoadStage.Failed) return;
        Failure = reason;
        Stage = LoadStage.Failed;
        // a command-line run has no loading screen to report to: say it in the log
        if (Launch.FromCommandLine) GD.PushError($"[world] {reason}");
    }

    /// <summary>The movie studio (#638): the player it freezes while open, and the terrain it streams round its camera.</summary>
    public FootPlayer? StudioPlayer => LocalPlayer;
    public ChunkManager? Chunks => _chunks;

    /// <summary>My own networked player node, once the server has spawned it.</summary>
    // not while the link is down: GetUniqueId on a dead peer logs an error, and this runs every frame (#211)
    /// <summary>
    /// This peer's own player among the spawned ones (named by its peer id), kept once found (#1910): asked many times a
    /// frame through <see cref="LocalPlayer"/>, the lookup by a path made from a string was ~6 % of a client's main thread.
    /// Dropped when it is freed, moved out of the players, or another id is ours.
    /// </summary>
    private FootPlayer? GetLocalNetPlayer()
    {
        // asked many times a frame: answered once a frame (a player freed meanwhile is gone at the frame's end)
        long tick = Net.NetLink.Tick;
        if (tick >= 0 && tick == _localNetTick) return _localNet is { } same && IsInstanceValid(same) ? same : null;
        _localNetTick = tick;
        if (!Net.NetLink.Ready(this) || _players == null) return _localNet = null;
        int id = Net.NetLink.UniqueId(this);
        if (_localNet is { } held && IsInstanceValid(held) && held.GetParent() == _players && _localNetId == id) return held;
        _localNet = _players.GetNodeOrNull<FootPlayer>(id.ToString());
        _localNetId = id;
        return _localNet;
    }

    private FootPlayer? _localNet;
    private int _localNetId;
    private long _localNetTick = -1;

    public override void _UnhandledInput(InputEvent @event)
    {
        // Actions rather than keys, so Start, Y and the D-pad do what Esc, E and T do. Echo is
        // refused: a held key must not re-open the menu it just closed.
        if (!@event.IsPressed() || @event.IsEcho()) return;

        // ChatUi handles Enter, slash and Esc from _UnhandledKeyInput, which runs first; if
        // it is typing, nothing here should fire.
        if (_chatUi is { IsTyping: true }) return;

        // a menu owns the keys while open, Esc included: the shell (a sibling, asked after this) closes it
        if (MenuOpen?.Invoke() == true) return;

        // Esc / Start with nothing else open: the pause menu
        if (@event.IsActionPressed(PlayerInput.Menu))
        {
            GetViewport().SetInputAsHandled();
            PauseRequested?.Invoke();
            return;
        }

        // the replay buffer's last minutes into the movie editor (#638, #779): anywhere, whatever you are doing
        if (@event.IsActionPressed(PlayerInput.SaveClip))
        {
            GetViewport().SetInputAsHandled();
            // Shift+F5: Record / Stop, the whole session from now on (#775); F5: the editor (#779)
            if (@event is InputEventKey { ShiftPressed: true }) Movie.MovieSession.ToggleRecording();
            else MovieStudioRequested?.Invoke();
            return;
        }

        // while the search box has focus, keys belong to it
        if (@event.IsActionPressed(PlayerInput.Teleport))
        {
            // in a Battle Royale match M is the match map, and there is no teleporting anyway
            if (BattleRoyale.BrManager.Instance?.ToggleMap() == true) return;
            // adventuring (#1224): the adventure map; its side panel still reaches the town search
            // on another body (#2039) M is the place search, on that body's map: the adventure map is the Earth's
            if (Adventure.Places.AdventureMap.Available && _places is not { IsOpen: true } && _worldOrigin is not { Body: not BodyId.Earth })
            {
                GetViewport().SetInputAsHandled();
                Adventure.Places.AdventureMap.Toggle();
                return;
            }
            _places?.Toggle();
            return;
        }
        if (_places is { IsOpen: true }) return;

        // the Journal (#1223): quests, birds, fish and what the Adventure plans add; J opens and closes it
        if (@event.IsActionPressed(PlayerInput.BirdJournal) && !UiFocus.TextEntryActive)
        {
            GetViewport().SetInputAsHandled();
            Ui.AdventureLog.Toggle();
            return;
        }

        // the guiding gust (#1226): N on foot and mounted; in a bus, a tipper, a mixer or the mini dumper N stays theirs
        if (@event.IsActionPressed(PlayerInput.Guide) && !@event.IsEcho() && !UiFocus.TextEntryActive && _onFoot
            && LocalPlayer is { } guided && guided.RideKindId is not (>= Player.HeavyCatalog.First and <= Player.HeavyCatalog.Last or (int)Player.RideKind.MiniDumper)
            && Adventure.Navigation.GuidingWind.Instance is { } wind)
        {
            GetViewport().SetInputAsHandled();
            wind.Summon();
            return;
        }

        // the Character menu (#1127): P on foot; mounted, P is the radio's previous station
        if (@event.IsActionPressed(PlayerInput.CharacterMenu) && !UiFocus.TextEntryActive
            && _onFoot && LocalPlayer is { Ride: Player.RideKind.OnFoot, RidingWith: 0 })
        {
            GetViewport().SetInputAsHandled();
            Ui.CharacterScreen.Open();
            return;
        }

        // replay owns the screen and its own keys (R there snaps to roads)
        if (_gpx is { Active: true }) return;

        // RideUi consumes E / R / Y itself while open (from _UnhandledInput, which runs first on
        // its deeper node), so reaching here means it is closed. E acts on what is in front of
        // you: in a vehicle it gets out, beside a parked one it gets in. The picker is R's.
        if (@event.IsActionPressed(PlayerInput.RideMenu))
        {
            // in a vehicle with a stereo R is the radio's (RadioPanel, same key): never both panels
            if (LocalPlayer is { StereoOwner: not null }) return;
            _rides?.Open();
            return;
        }
        if (@event.IsActionPressed(PlayerInput.InteractMount))
        {
            if (_onFoot && LocalPlayer is { } lp && lp.TryInteract()) return;
            // A pad has no spare face button for the picker, so Y still opens it when there is
            // nothing to act on. A keyboard player is told where it went instead of being
            // surprised by a menu one step too far from a car.
            if (@event is InputEventJoypadButton) _rides?.Open();
            else if (_onFoot) _items?.Ui.Toast(InputHints.Format("Nothing to interact with here. {ride_menu} opens the travel menu."));
            return;
        }
        if (_rides is { IsOpen: true }) return;

        // Shift+T: the spectator fly camera and back (#1002), told from T by exact matching
        if (@event.IsActionPressed(PlayerInput.Spectator, exactMatch: true))
        {
            ToggleMode();
            return;
        }

        // T is also the fly camera: at a garage, in a stopped car, it tunes instead
        if (@event.IsActionPressed(PlayerInput.Tune) && _garage?.TryOpen() == true) return;

        // a pad's D-pad down: a tap is T, a hold the spectator camera (_Process), as Back's hold is the quick menu
        if (@event is InputEventJoypadButton && @event.IsAction(PlayerInput.ToggleMode))
        {
            if (@event.IsPressed()) _modePadAt = GameClock.Now;
            else if (_modePadAt >= 0)
            {
                _modePadAt = -1;
                ModeKey();
            }
            return;
        }

        if (@event.IsActionPressed(PlayerInput.ToggleMode, exactMatch: true)) ModeKey();
    }

    /// <summary>Pad D-pad down held this long is the spectator camera; a shorter press is T.</summary>
    private const double ModePadHold = 0.4;
    /// <summary>When the pad's D-pad down went down (game clock), while telling a tap from a hold; −1 when not.</summary>
    private double _modePadAt = -1;

    /// <summary>
    /// T (#1002): creative mode on the body; on the fly camera (the start, a probe, Shift+T) back
    /// into the body.
    /// </summary>
    private void ModeKey()
    {
        if (!_onFoot) ToggleMode();
        else ToggleCreative();
    }

    /// <summary>
    /// Creative mode on the body (#1002): no damage, a double jump to fly. Refused where the fly camera
    /// is: in a Battle Royale match, and on a server without teleporting, since flying carries you.
    /// </summary>
    public void ToggleCreative()
    {
        if (LocalPlayer is not { } player) return;
        if (!player.Creative)
        {
            if (Permissions.InMatch) { Toast("No creative mode in a Battle Royale match."); return; }
            if (_networked && !Permissions.CanTeleport) { Toast("This server does not allow creative mode."); return; }
        }
        player.Creative = !player.Creative;
        Toast(player.Creative
            ? InputHints.Format("Creative mode: nothing hurts you. {jump} twice to fly, {jump} / {sprint} up and down.")
            : "Survival mode.");
        GD.Print($"[world] creative {(player.Creative ? "on" : "off")}");
    }

    private FootPlayer? LocalPlayer => _networked ? GetLocalNetPlayer() : _player;

    /// <summary>
    /// The first-run tutorial (#517) over this world, once: the shell calls it when the loading
    /// screen is gone, Settings when it is played again. Not in a replay.
    /// </summary>
    public void StartTutorial()
    {
        if (Tutorial.Current != null || Launch.Mode == GameMode.GpxReplay) return;
        AddChild(new Tutorial(
            walker: () => _onFoot ? LocalPlayer : null,
            flying: () => !_onFoot && _spectator is { Current: true },
            mapOpen: () => _places is { IsOpen: true },
            covered: () => Covered || _vehicleIntros is { Showing: true }));
    }

    private VehicleIntroCard? _vehicleIntros;

    /// <summary>
    /// The rides' mini tutorials (#517), each shown the first time the player drives that kind:
    /// the shell starts them with the world, in every session from the menus.
    /// </summary>
    public void StartVehicleIntros()
    {
        if (_vehicleIntros != null || Launch.Mode == GameMode.GpxReplay) return;
        AddChild(_vehicleIntros = new VehicleIntroCard(() => Viewer, () => Covered));
    }

    /// <summary>Whoever owns the camera on screen: the local player, or a body a probe made itself; null in the fly camera.</summary>
    private FootPlayer? Viewer =>
        (_onFoot ? LocalPlayer : null) ?? (XR.XrSession.Anchor ?? GetViewport().GetCamera3D())?.GetParent() as FootPlayer;

    /// <summary>Something owns the screen: a menu, the travel menu, the map, a replay.</summary>
    private bool Covered => MenuOpen?.Invoke() == true || _rides is { IsOpen: true } || _places is { IsOpen: true }
        || _gpx is { Active: true };

    /// <summary>
    /// The hints for the prompt bar: what the buttons do in the situation the player is in now.
    /// Short on purpose — the loot, door and gather prompts are already centred on screen, and
    /// the whole list is one F1 away.
    /// </summary>
    internal IEnumerable<(string Action, string Text)> Prompts()
    {
        if (MenuOpen?.Invoke() == true || _gpx is { Active: true } || _rides is { IsOpen: true }) yield break;
        // stepped up to bowl (#1353): its own steps label the phone's keys
        if (Interiors.BowlingAim.Current is { } bowling)
        {
            foreach (var row in bowling.Prompts()) yield return row;
            yield break;
        }
        if (Interiors.Pinball.PinballPlay.Current is { } pinball)
        {
            foreach (var row in pinball.Prompts()) yield return row;
            yield break;
        }
        if (Interiors.Games.TableGamePlay.Current is { } game)
        {
            foreach (var row in game.Prompts()) yield return row;
            yield break;
        }
        // what E acts on, where the screen says it in a floating line (a door, a counter, a rack, loot):
        // a phone needs it as a row too, for its button (#1353)
        if (TouchControls.Shown && Interiors.InteriorManager.Instance?.Floating is { } floating)
            yield return (PlayerInput.InteractMount, floating);

        var shown = XR.XrSession.Anchor ?? GetViewport().GetCamera3D();
        var viewer = Viewer;
        if (viewer == null && shown == _spectator)
        {
            yield return (PlayerInput.ToggleMode, "Walk");
            yield return (PlayerInput.FlyUp, "Up");
            yield return (PlayerInput.FlyDown, "Down");
            // the speed (#1796): the readout under these rows says what it is (#1798)
            yield return (PlayerInput.SpectatorFaster, "Faster");
            yield return (PlayerInput.SpectatorSlower, "Slower");
            // the target cue in the earth world (#1850): a tap the next body, a hold turns to it
            if (Player.SpectatorTargets.Instance is { } targets) yield return (PlayerInput.SpectatorTarget, targets.Target == null ? "Target" : "Next target");
            yield return (PlayerInput.Teleport, "Map");
        }
        else if (viewer is { } p && IsInstanceValid(p))
        {
            // a ski lift (#912): its station, the wait, the ride
            if (p.Lift is { } lift)
            {
                bool drag = lift.Kind is World.Ropeways.RopewayKind.TBar or World.Ropeways.RopewayKind.RopeTow;
                string name = World.Ropeways.RopewayService.Called(lift);
                if (p.LiftWait > 0) yield return (PlayerInput.InteractMount, $"Waiting for {name}: {p.LiftWait:0} s");
                else if (drag) yield return (PlayerInput.InteractMount, $"Let go of {name}");
            }
            else if (p.LiftStationInteraction() is { } take)
                yield return (PlayerInput.InteractMount, take.Text);
            // a coaster (#2585): its train on the platform, getting out of it again
            else if (p.CoasterInteraction() is { } coaster)
                yield return (PlayerInput.InteractMount, coaster.Text);
            // a bus door's button in reach, inside or out (#162)
            if (p.DoorButtonInteraction() is { } button)
                yield return (PlayerInput.InteractMount, button.Text);
            if (p.RidingAlong && p.StereoOwner != null) yield return (PlayerInput.RadioPanel, "Radio");
            // at a crane's controls (#618): the hook, the view, and letting go; the levers are in F1
            if (p.CraneWorking)
            {
                var (take, setAt) = p.HookAction();
                if (take != null) yield return (PlayerInput.Couple, "Hook it on");
                else if (setAt != null) yield return (PlayerInput.Couple, "Set it down");
                yield return (PlayerInput.CameraToggle, p.CraneHookView ? "Your own view" : "Hook camera");
                yield return (PlayerInput.InteractMount, "Let go of the crane");
            }
            // walking about in a vehicle, or sat in one somebody else hosts (#158, #162)
            else if (p.Aboard)
            {
                // seated aboard a timetabled bus or tram (#2105 B2): the stop button by the seat, E stands up
                if (p.Sitting)
                {
                    if (p.StopButtonLive) yield return (PlayerInput.RequestStop, "Request the stop");
                    yield return (PlayerInput.InteractMount, "Stand up");
                }
                else if (p.DeckHint is { } deckHint) yield return (PlayerInput.InteractMount, deckHint);
                // floating aboard the shuttle (#1493): the stick pushes off toward the look, Jump / Crouch up and down
                foreach (var floatHint in p.FloatHints()) yield return floatHint;
                yield return (PlayerInput.CameraToggle, "Camera");
                yield return (PlayerInput.Inventory, "Inventory");
            }
            else if (p.Host is { } carrier)
            {
                yield return (PlayerInput.InteractMount, p.HostWalkable ? "Stand up" : "Get out");
                if (carrier.SeatIndex != 0) yield return (PlayerInput.TakeWheel, "Take the wheel");
                yield return (PlayerInput.CameraToggle, "Camera");
            }
            else if (p.Vehicle is { IsVehicle: true } vehicle)
            {
                // the phone has no readout key to read it from (#1043): say it, first
                if (p.SeatIndex == 0 && vehicle is IEngined && !p.EngineOn) yield return (PlayerInput.EngineToggle, "Start engine");
                if (p.SeatIndex > 0) yield return (PlayerInput.TakeWheel, "Take the wheel");
                // the engine and "get out" are on the vehicle readout in the same corner
                yield return (PlayerInput.CameraToggle, "Camera");
                if (p.StereoOwner != null) yield return (PlayerInput.RadioPanel, "Radio");
                if (vehicle is not Flyer && vehicle.CanHop)
                {
                    yield return (PlayerInput.Trick, "Trick (in the air)");
                    if (Rideable.Arcade) yield return (PlayerInput.Boost, "Boost");
                }
            }
            else if (p.Vehicle is { } gear)
            {
                if (p.IsOnFloor()) yield return (PlayerInput.RideMenu, $"Take off the {gear.Label.ToLowerInvariant()}");
                // skis (#899) and the board (#922): a stride is a press, so say so when going slow; a skid stops a fast run
                if (gear is SnowRide && p.IsOnFloor())
                {
                    bool board = gear is Snowboard;
                    if (p.RideSpeed < 4f) yield return (PlayerInput.MoveForward, board ? "Tap to push" : "Tap to skate");
                    // skis (#933): the hockey stop only above 5 m/s (Skis.PivotSpeed); slower, brake is the snowplough
                    else if (!board && p.RideSpeed < 6f) yield return (PlayerInput.Brake, "Brake: snowplough");
                    else yield return (PlayerInput.Brake, board ? "Brake: skid to a stop" : "Brake + turn: skid to a stop");
                    yield return (PlayerInput.TuckBoost, board ? "Hold: straight-line" : "Hold: schuss");
                }
                if (gear is not Flyer && gear.CanHop) yield return (PlayerInput.Trick, "Trick (in the air)");
            }
            else if (p.Fighting)
            {
                // a fist fight (#495): the moves; the specials are on the fight HUD
                yield return (PlayerInput.FightPunch, "Punch");
                yield return (PlayerInput.FightKick, "Kick");
                yield return (PlayerInput.FightBlock, "Block (hold)");
            }
            else if (p.SwordDrawn && p.Ride == RideKind.OnFoot)
            {
                // the sword (#1371): the attack, its charge, the dodge and the lock
                yield return (PlayerInput.UseItem, "Swing (again in rhythm: combo; hold after a swing: charged)");
                yield return (PlayerInput.SwordDodge, "Dodge");
                yield return (PlayerInput.SwordLock, p.SwordLocked ? "Let go of the lock" : "Lock on");
            }
            else if (p.InAura)
            {
                // an aura battle (#907): the one timed key; the planner shows its own
                if (Combat.AuraManager.Client?.Current is { MyTurn: true, Phase: Combat.AuraPhase.Perform or Combat.AuraPhase.Countdown })
                    yield return (PlayerInput.AuraNext, "Next move (on the beat)");
                // the rival performs (#914): the same key keeps a straight face, but only when tempted
                else if (Combat.AuraManager.Client?.Current is { MyTurn: false, Phase: Combat.AuraPhase.Perform })
                    yield return (PlayerInput.AuraNext, "Keep a straight face (only when tempted)");
            }
            else if (p.AtRange && ShootingRange.RangeSession.Instance is { State: { } lane } range)
            {
                // at a held lane of a shooting range (#2407)
                if (lane.Phase != ShootingRange.RangePhase.Done)
                {
                    yield return (PlayerInput.AimItem, "Hold to aim");
                    yield return (PlayerInput.UseItem, "Shoot, while aiming");
                    yield return (PlayerInput.Sprint, "Hold your breath");
                    // the sights (#2498), with the setting on: one row per axis showing both keys; a phone's buttons are one each, so four rows there
                    if (GameSettings.Current.SightDrift && TouchControls.Shown)
                    {
                        yield return (PlayerInput.SightLeft, "Hits left");
                        yield return (PlayerInput.SightRight, "Hits right");
                        yield return (PlayerInput.SightUp, "Hits up");
                        yield return (PlayerInput.SightDown, "Hits down");
                    }
                    else if (GameSettings.Current.SightDrift)
                    {
                        yield return (PlayerInput.SightLeft + "/" + PlayerInput.SightRight, "Move hits left / right");
                        yield return (PlayerInput.SightDown + "/" + PlayerInput.SightUp, "Move hits down / up");
                    }
                }
                // the go, and the programmes (#2499)
                if (range.NextText is { Length: > 0 } next) yield return (PlayerInput.Jump, next);
                if (range.OffersProgramme) yield return (PlayerInput.RangeProgramme, "Swiss programme: choose");
                yield return (PlayerInput.InteractMount, "Leave the lane");
            }
            else if (Items.ItemController.Instance is { Inventory.HeldId: Items.ItemId.FishingRod } rodHand && rodHand.UsablePlayer != null)
            {
                // the rod (#493): every step names its own control on every device
                switch (rodHand.Rod.State)
                {
                    case Items.Fishing.FishingRod.Phase.Idle:
                        yield return (PlayerInput.UseItem, "Hold to wind up a cast");
                        break;
                    case Items.Fishing.FishingRod.Phase.Charging:
                        yield return (PlayerInput.UseItem, "Let go to cast");
                        yield return (PlayerInput.AimItem, "Cancel");
                        break;
                    case Items.Fishing.FishingRod.Phase.Waiting:
                    case Items.Fishing.FishingRod.Phase.Bite:
                        yield return (PlayerInput.UseItem, "Strike when the float dips");
                        yield return (PlayerInput.AimItem, "Wind in");
                        break;
                    case Items.Fishing.FishingRod.Phase.Fighting:
                        yield return (PlayerInput.UseItem, "Hold to reel; let go when it runs");
                        break;
                }
            }
            else if (Items.ItemController.Instance is { Inventory.HeldId: Items.ItemId.Radio, Throw.Active: false, UsablePlayer: not null })
            {
                // the radio in hand (#725): tap it on or off, hold for its panel, aim to throw it
                yield return (PlayerInput.UseItem, Items.RadioTap.Prompt);
                yield return (PlayerInput.AimItem, "Aim a throw");
            }
            else if (Items.ItemController.Instance?.Throw.Active == true)
            {
                yield return (PlayerInput.UseItem, Items.ItemController.Instance.Throw.Charging ? "Let go to throw" : "Hold to wind up a throw");
                yield return (PlayerInput.AimItem, "Release: put it away");
            }
            else if (Items.Highlight.Pointed is Items.DroppedItem pointed)
                yield return (PlayerInput.InteractMount, $"Pick up {pointed.Label}");
            else if (Items.Highlight.Pointed is Items.RadioBody)
            {
                if (Items.ItemController.Instance?.Inventory.Held.IsEmpty == true) yield return (PlayerInput.UseItem, "Take the radio");
                yield return (PlayerInput.InteractMount, Items.RadioTap.Prompt);
            }
            else if (p.FighterInteraction() is { } fight)
                // another player looked at (#495): E challenges, or takes their challenge; an aura
                // challenge from them comes first (#914)
                yield return (PlayerInput.InteractMount, fight.Text);
            else if (p.Indoors)
            {
                // seated in a cinema (#1279): E stands up (the seat itself is offered by InteriorManager.Interacting);
                // at a restaurant's table (#1385) E is the fondue, so standing up is the jump
                if (p.Sitting) yield return (Interiors.PotTables.Near(p.GlobalPosition) != null ? PlayerInput.Jump : PlayerInput.InteractMount, "Stand up");
                // music to dance to in here (#370, #2342): E's last choice, so away from the door and from anything E acts on first
                else if (Interiors.ChurchRadios.At(p) == null && Interiors.InteriorManager.Instance is not { Offers: true } && Interiors.InteriorManager.Instance?.AtExit(p) != true
                    && p.CanToggleDance)
                    yield return (PlayerInput.InteractMount, p.DanceId == 0 ? "Dance" : "Stop dancing");
                yield return (PlayerInput.Inventory, "Inventory");
            }
            else
            {
                // a concert's light desk (#885), at its console
                if (p.LightDeskInteraction() is { } desk) yield return (PlayerInput.InteractMount, desk.Text);
                // a stand's seat (#885), before the dance: E sits there first
                else if (p.Sitting) yield return (Interiors.PotTables.Near(p.GlobalPosition) != null ? PlayerInput.Jump : PlayerInput.InteractMount, "Stand up");
                else if (p.SeatInteraction() is { } seat) yield return (PlayerInput.InteractMount, seat.Text);
                else if (Interiors.InteriorManager.Instance?.OutsideDoorInReach(p) == null
                    && p.CanToggleDance)
                    yield return (PlayerInput.InteractMount, p.DanceId == 0 ? "Dance" : "Stop dancing");
                // tied to a friend (#1266): hold to haul a hanging partner up, tap to let go
                else if (Adventure.Together.TogetherService.Instance?.InteractPrompt(p) is { } together)
                    yield return (PlayerInput.InteractMount, together);
                if (Vehicles.VehicleReach.Current is { } at)
                {
                    yield return (PlayerInput.InteractMount, at.Action);
                    if (at is { HasDoor: true, DoorOpen: true }) yield return (PlayerInput.CarDoor, "Close the door");
                }
                if (!Permissions.InMatch) yield return (PlayerInput.RideMenu, "Travel");
                yield return (PlayerInput.Inventory, "Inventory");
                yield return (PlayerInput.Teleport, "Map");
                if (!Permissions.InMatch)
                {
                    // a pad's spectator is a hold of the same button
                    bool pad = InputHints.Pad && !InputHints.Vr;
                    yield return (PlayerInput.ToggleMode, (p.Creative ? "Survival" : "Creative") + (pad ? ", hold: spectator" : ""));
                    if (!pad) yield return (PlayerInput.Spectator, "Spectator");
                }
            }
        }
        // the quick menu (#840): activities, invites and the rest, from anywhere
        yield return (PlayerInput.QuickMenu, "Quick menu");
        yield return (PlayerInput.Help, "All controls");
    }

    /// <summary>
    /// What the phone's controls lay out for (#1043, docs/notes/core/touch-controls.md): the same
    /// branches as <see cref="Prompts"/>, as a mode and its flags.
    /// </summary>
    private TouchState TouchNow()
    {
        if (Interiors.BowlingAim.Current != null) return new TouchState(TouchMode.Bowl, TouchFlags.None);
        if (Interiors.Pinball.PinballPlay.Current != null) return new TouchState(TouchMode.Pinball, TouchFlags.None);
        // at a pool table, a dartboard, a game (#1324): the stick aims, the Bowl button strikes or throws
        if (Interiors.Games.TableGamePlay.Current != null) return new TouchState(TouchMode.Bowl, TouchFlags.None);
        if (Viewer is not { } p || !IsInstanceValid(p))
        {
            var shown = XR.XrSession.Anchor ?? GetViewport().GetCamera3D();
            return new TouchState(shown == _spectator ? TouchMode.Spectator : TouchMode.Passenger, TouchFlags.None);
        }
        if (p.Lift != null || p.Host != null || p.CoasterSeat != 0) return new TouchState(TouchMode.Passenger, TouchFlags.None);
        if (p.CraneWorking) return new TouchState(TouchMode.Crane, TouchFlags.None);
        var flags = TouchFlags.None;
        if (!p.Aboard && p.Vehicle is { } ride)
        {
            string name = ride.GetType().Name;
            if (ride.IsVehicle && p.SeatIndex > 0) return new TouchState(TouchMode.Passenger, flags, name);
            if (Combat.CombatManager.Instance?.Armed == true) flags |= TouchFlags.Armed;
            switch (ride)
            {
                case Airliner: return new TouchState(TouchMode.Fly, flags | TouchFlags.Airliner, name);
                case Player.Plane: return new TouchState(TouchMode.Fly, flags, name);
                case Ufo: return new TouchState(TouchMode.Hover, flags | TouchFlags.Ufo, name);
                case Helicopter: return new TouchState(TouchMode.Hover, flags, name);
                case Pigeon: return new TouchState(TouchMode.Glide, flags | TouchFlags.Pigeon, name);
                case Wingsuit: return new TouchState(TouchMode.Glide, flags | TouchFlags.Wingsuit, name);
                case Flyer: return new TouchState(TouchMode.Glide, flags, name);
                case SnowRide: return new TouchState(TouchMode.Snow, flags, name);
                case Bicycle or Motorbike: return new TouchState(TouchMode.Ride, flags, name);
                case Excavator { Digging: true } or WheelLoader { Working: true } or Telehandler { Working: true }:
                    return new TouchState(TouchMode.Dig, flags, name);
                case Excavator or WheelLoader or Telehandler: flags |= TouchFlags.WorkMode; break;
                case Car car when car.Gearbox != CarGearbox.Automatic:
                    flags |= TouchFlags.Gears;
                    if (car.Gearbox == CarGearbox.Manual) flags |= TouchFlags.Clutch;
                    break;
                case Truck truck when truck.EffectiveMode != HeavyShift.Automatic:
                    flags |= TouchFlags.Gears;
                    if (truck.EffectiveMode != HeavyShift.Sequential) flags |= TouchFlags.Clutch;
                    break;
            }
            return new TouchState(ride.IsVehicle ? TouchMode.Drive : TouchMode.Ride, flags, name);
        }
        if (p.Fighting) return new TouchState(TouchMode.Fight, flags);
        if (p.InAura) return new TouchState(TouchMode.Aura, flags);
        if (Items.ItemController.Instance is { UsablePlayer: not null } items && !items.Inventory.Held.IsEmpty)
            flags |= TouchFlags.ItemInHand;
        return new TouchState(p.CreativeFlying ? TouchMode.CreativeFly : TouchMode.Foot, flags);
    }

    private Items.RadioUi? _radioUi;
    private double _sinceStatus;

    public override void _Process(double delta)
    {
        // the loader queues what is in front of the live camera first, whichever camera that is
        if (_chunks != null && GetViewport().GetCamera3D() is { } cam)
            _chunks.SetView(cam);
        TrackLoading(delta);
        if (_modePadAt >= 0 && GameClock.Now - _modePadAt >= ModePadHold)
        {
            _modePadAt = -1;
            ToggleMode();
        }
        if ((_appearanceIn -= delta) <= 0) { _appearanceIn = 0.25; PublishAppearance(); }
        if (GameClock.Fixed) GameClock.Pace(Stage != LoadStage.Ready || _chunks is { Settled: false });
        if (_pendingFoot != null && !SpawnPending && GroundUnderCamera)
        {
            var player = _pendingFoot;
            _pendingFoot = null;
            if (IsInstanceValid(player) && player.IsInsideTree()) EnterFootMode(player);
        }

        if (!_networked || _players == null) return;
        _sinceStatus += delta;
        if (_sinceStatus < 5) return;
        _sinceStatus = 0;
        foreach (var child in _players.GetChildren())
            if (child is FootPlayer p)
                GD.Print($"[status] player {p.Name} at {p.GlobalPosition:F1}");
    }

    /// <summary>Every camera in the tree, whichever mode owns it: the horizon must not be clipped.</summary>
    private void SetCameraFar(float far)
    {
        foreach (var node in FindChildren("*", "Camera3D", recursive: true, owned: false))
            if (node is Camera3D cam) cam.Far = far;
    }

    /// <summary>
    /// <c>/goto &lt;body&gt; &lt;lat&gt; &lt;lon&gt; [km]</c> (#1850, <see cref="BodyGoto"/>): the fly camera there, under
    /// <c>--frame earth</c>. On foot it takes the fly camera first; the anchor is relabelled to the body (nothing moves), then
    /// the world shifted to the place's tangent frame and the camera put over it, looking along the horizon. T steps in where
    /// the body has ground. The line to show.
    /// </summary>
    public string GoToBody(string args)
    {
        if (!BodyGoto.TryParse(args, out var body, out double lat, out double lon, out double height, out string error)) return error;
        if (GameSettings.Current.Frame != WorldFrame.Earth || _worldOrigin is not { } origin || OriginShifter.Instance is not { } shifter)
            return "/goto needs the earth world (--frame earth).";
        if (_spectator == null) return "No camera to move here.";
        if (_onFoot) ToggleMode();
        if (_onFoot) return "Take the fly camera first (Shift+T).";
        BodyHandover.To(origin, shifter, body.Id, BodyHandover.At(body.Id, lat, lon));
        _spectator.GlobalPosition = new Vector3(0, (float)height, 0);
        _spectator.Rotation = new Vector3(0, _spectator.Rotation.Y, 0);
        GD.Print(System.FormattableString.Invariant($"[goto] {body.Name} at {lat:F2}, {lon:F2}, {height / 1000:F1} km over its reference"));
        return System.FormattableString.Invariant($"Off to {body.Name}: {lat:F2}°, {lon:F2}°, {height / 1000:F0} km up.")
            + (body.Landable ? " Fly down, T steps in." : "");
    }

    /// <summary>Switches between the free spectator camera and the on-foot player (T key).</summary>
    public void ToggleMode()
    {
        if (_chunks == null || _spectator == null) return;
        // the keys of the switch (Shift of Shift+T) must not sink the camera or sprint the body (#1002)
        PlayerInput.HoldOff();

        // Replay owns the camera and has deliberately taken the exploring anchor off the
        // streamer; swapping underneath it would both steal the view and put a second
        // nine-ring box back on the loader.
        if (_gpx is { Active: true }) return;

        // flying out of a house would leave the camera in the void under the terrain
        if (_onFoot && LocalPlayer is { Indoors: true }) return;

        // a Battle Royale is played on equal terms (#425): no scouting from the sky, and walking back
        // from the camera must not drop the body where it flew
        if (Permissions.InMatch)
        {
            if (_onFoot) Toast("No fly camera in a Battle Royale match.");
            else if (LocalPlayer is { } body) EnterFootMode(body, inPlace: true);
            return;
        }

        if (!_onFoot)
        {
            // a body one cannot stand on (#1854): a giant, or the Sun's space between the planets; the camera stays
            if (_worldOrigin is { } origin && !CelestialBody.Of(origin.Body).Landable)
            {
                Toast(origin.Body == BodyId.Sun ? "No ground out here: fly to a planet or a moon to step out."
                    : $"{CelestialBody.Of(origin.Body).Name} is gas all the way down: no ground to stand on. Its moons have.");
                return;
            }
            FootPlayer? player = LocalPlayer;
            // a server without teleporting (#799): the fly camera looks around, it does not carry you
            if (player != null && _networked && !Permissions.CanTeleport)
            {
                EnterFootMode(player, inPlace: true);
                player.RequestReplacement();
                Toast("This server does not allow teleporting: back where you were.");
                return;
            }
            if (player == null)
            {
                if (_networked) return; // our player hasn't been spawned by the server yet
                _player = player = new FootPlayer { Name = "Player", Terrain = Ground };
                AddChild(player);
            }
            // not before the ground under the camera is in: a toggle while the world still streams (a check pressing it
            // 2.5 s in, the earth world's leaves slower than the tiles) would drop the body from the 4.8 km preload height
            EnterFootWhenGrounded(player);
        }
        else
        {
            var player = LocalPlayer;
            if (player == null) return;
            _spectator.GlobalPosition = player.GlobalPosition + new Vector3(0, 2, 0);
            _spectator.Current = true;
            Ground?.RemoveAnchor(player);
            Ground?.AddAnchor(_spectator);
            // the ground under the body streams out as the camera flies off: left running, it
            // falls, thuds and plays its sounds at the old spot. Frozen and hidden until we return.
            SetBodyParked(player, true);
            _onFoot = false;
            GD.Print($"[world] spectator at {_spectator.GlobalPosition}");
        }
    }

    /// <summary>The spawn point has not found the ground under the spawn yet.</summary>
    private bool _groundStarted;
    private GroundStart? _groundStart;
    /// <summary><c>--seat</c>: the ride taken behind its own screen, after <see cref="_groundStart"/>.</summary>
    private SeatStart? _seatStart;
    private bool _seatAsked;

    /// <summary>
    /// Any spawn point still settling, not only <see cref="_spawn"/>: a teleport replaces it with
    /// its own (a returning player's sleeper wakes one round trip after the server's start point),
    /// and the gate must hold through that one too, or the body steps off the fly camera at 4.8 km.
    /// </summary>
    /// <summary>A join held for <see cref="JitWarmup"/> (#2137): connects once it says so.</summary>
    private bool _joinAfterWarmup;

    /// <summary>The longest a join waits for <see cref="JitWarmup"/>, seconds: past it, it joins anyway.</summary>
    private const double JoinWarmupMaxS = 300;

    private bool SpawnPending
    {
        get
        {
            if (_awaitingServerSpawn) return true;
            // the live ones, not this world's children: walking those every frame cost a tenth of the main thread (#2137)
            var live = SpawnPoint.Live;
            for (int i = 0; i < live.Count; i++)
                if (!live[i].IsQueuedForDeletion() && live[i].GetParent() == this) return true;
            return false;
        }
    }

    /// <summary>
    /// The ground under the fly camera is known. A spawn point that gave up (no tile after 15 s, a
    /// slow first join) leaves the camera at its preload altitude: the body waits for the ground then.
    /// </summary>
    /// On another body (#1850) it is that body's near ground (<see cref="World.Bodies.BodyGround"/>) under the camera.
    private bool GroundUnderCamera => _spectator != null
        && (Ground is { } gr && gr.TryGetSurface(_spectator.GlobalPosition, out _)
            || World.Bodies.BodyGround.Active?.Covers(_spectator.GlobalPosition) == true);

    /// <summary>Online, before the server's <c>Net/Arrival</c> has said where this player starts (#799).</summary>
    private bool _awaitingServerSpawn;

    /// <summary>The server this join goes to, as the cache keys it (#1380); null offline.</summary>
    private string? _serverKey;

    /// <summary>An earlier visit's index of that server was merged at boot.</summary>
    private bool _cachedIndexMerged;

    /// <summary>
    /// The server's start point (#799): the fly camera goes there, and the body follows it down once
    /// the ground is known (<see cref="EnterFootWhenGrounded"/>). Only the first word counts; a
    /// <c>--at</c> on the command line, which every probe uses, keeps its own spot.
    /// </summary>
    private void OnServerSpawn(double e, double n)
    {
        if (!_awaitingServerSpawn || _spectator == null || _chunks == null || _worldOrigin == null) return;
        _awaitingServerSpawn = false;
        GD.Print($"[world] the server starts us at {e:F0}/{n:F0}");
        if (_onFoot) { _teleporter?.TeleportTo(e, n); return; }
        if (_spawn != null && IsInstanceValid(_spawn)) _spawn.QueueFree();
        OriginShifter.Instance?.ShiftTo(e, n);
        AddChild(_spawn = new SpawnPoint(_spectator, Ground!, _worldOrigin, e, n));
    }

    private FootPlayer? _pendingFoot;

    /// <summary>
    /// Our networked player arrived. Joining straight after the world is built (the title screen's
    /// way), it can arrive before the spawn point has found the ground, and stepping onto foot then
    /// would put it at the camera's starting height, kilometres up: wait for the spawn first.
    /// </summary>
    private void EnterFootWhenGrounded(FootPlayer player)
    {
        if (SpawnPending || !GroundUnderCamera)
        {
            // offline, a body a toggle just made is parked meanwhile, or it would fall from where it was made
            if (!_networked) SetBodyParked(player, true);
            _pendingFoot = player;
            return;
        }
        EnterFootMode(player);
    }

    /// <param name="inPlace">Back into the body where it stands, instead of dropping it under the fly camera.</param>
    private void EnterFootMode(FootPlayer player, bool inPlace = false)
    {
        SetBodyParked(player, false);
        if (!inPlace)
        {
            var pos = _spectator!.GlobalPosition;
            // the first floor, stair, roof or ground under the camera with room to stand (#1244): in a building that
            // is its floor, not the street 3 km over it; the terrain's height when no collision is there yet
            // under a building's floor (flown through it into the void): onto its lowest floor there
            var at = (player.StandingSpotBelow(pos) ?? (Interiors.InteriorManager.Instance?.LowestFloorAbove(pos) is { } floor
                    ? player.StandingSpotBelow(floor) : null)) is { } spot
                ? spot
                : new Vector3(pos.X, (Ground!.TryGetSurface(pos, out float h) ? h : pos.Y) + 1f, pos.Z);
            // upright, at rest and facing where the camera looked (#1811): the body parked far away kept the basis
            // thousands of turning re-anchors gave it (tilted by the Earth's curve between there and here), and its
            // eased view state from before the flight
            var look = -_spectator.GlobalBasis.Z;
            player.StepInFromSpectator(at, look.IsFinite() && MathX.FlatLength(look) > 1e-3f ? Mathf.Atan2(-look.X, -look.Z) : player.Rotation.Y);
            Interiors.InteriorManager.Instance?.SetBodySpace(player, player.GlobalPosition);
        }
        player.Camera.Current = true;
        _chunks!.RemoveAnchor(_spectator!);
        Ground?.AddAnchor(player);
        _onFoot = true;
        player.CarRadioTuned -= OnCarRadioTuned;
        player.CarRadioTuned += OnCarRadioTuned;
        GD.Print($"[world] on foot at {player.GlobalPosition}");
    }

    /// <summary>The body left behind by the fly camera: no physics, no sounds, not drawn.</summary>
    private static void SetBodyParked(FootPlayer player, bool parked)
    {
        player.ProcessMode = parked ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
        player.Visible = !parked;
    }

    private void OnCarRadioTuned(string station) => _items?.Ui.Toast($"Radio: {station}");
}
