using Godot;
using UnitSport.Net;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Core;

/// <summary>
/// Dedicated server: no meshes, no rendering — terrain height data is streamed around
/// every connected player for (future) validation, and the MultiplayerSpawner owns the
/// lifecycle of player nodes. Transforms are client-authoritative and relayed by ENet.
/// Ground with no terrain data is generated here exactly as on the clients.
/// </summary>
public partial class ServerWorld : Node3D, IOriginContainer
{
    private InterestService? _interest;
    private Vehicles.PassengerService? _passengers;
    private ChunkManager? _chunks;
    /// <summary>
    /// The leaves under <c>--frame earth</c> (#1513, G2 C4): the main region's ground. No flat <see cref="_chunks"/> is
    /// built then (#1684): every service asks <see cref="Ground"/>.
    /// </summary>
    private Terrain.Earth.EarthWorld? _earth;
    /// <summary>What the server's own frame stands on and asks: the leaves under <c>--frame earth</c>, else the flat tiles.</summary>
    private IWorldGround? Ground => _earth?.Ground ?? _chunks?.Ground;
    private Node3D? _players;
    private MultiplayerSpawner? _spawner;
    private Vehicles.VehicleManager? _vehicles;
    private Items.RadioManager? _radios;
    private Interiors.ChurchRadios? _churchRadios;
    private Interiors.CinemaBooths? _cinemaBooths;
    private Items.DroppedItems? _dropped;
    private EntityInterest? _entityInterest;
    private PlayerRegistry? _registry;
    private ChatManager? _chat;
    private ChunkStreamer? _streamer;
    private Interiors.InteriorManager? _interiors;
    private WorldOrigin? _origin;
    private Items.PlacedObjects? _placed;
    private Occasions.Birthdays.BirthdayService? _birthdays;
    private World.TrafficGenerators? _trafficEndpoints;
    private Farming.FarmStands? _farmStands;
    private Net.Sleepers? _sleepers;
    private Net.PlayerIds? _ids;
    private Adventure.AdventureService? _adventure;
    private Net.Arrival? _arrival;
    private Items.PalletService? _pallets;
    private Terrain.Construction.CraneService? _cranes;
    private Concert.ConcertService? _concerts;
    private Build.Structures? _structures;
    private Occasions.OccasionManager? _occasions;
    private World.Snow.SnowService? _snow;
    private World.Ropeways.RopewayService? _lifts;
    private World.RaceNpcs? _npcs;
    private BattleRoyale.BrManager? _br;
    private Adventure.Versteckis.VersteckisManager? _vs;
    private Combat.FightManager? _fight;
    private Combat.SchwingManager? _schwing;
    private Combat.AuraManager? _aura;
    private InviteService? _invites;
    private Parties? _parties;
    private BattleRoyale.BrCrates? _brCrates;
    private Handshake? _handshake;
    private Net.Accounts.AccountGate? _accountGate;

    public override async void _Ready()
    {
        if (ServerStats.Requested) AddChild(new ServerStats { Name = "ServerStats" });
        // --frame, --time ... came from the command line alone (GameSettings.LoadServer, #2478): a server never reads the
        // machine's settings file (a client's choice)
        // --test-world (#999, a game hosted from the menu on a test world): its tiles, course and saves
        if ((WorldChoice.Active = WorldChoice.FromArgs()) is { } testWorld)
        {
            if (await System.Threading.Tasks.Task.Run(testWorld.Prepare) is { } why)
            {
                GD.PushError($"[server] {why}");
                GetTree().Quit(1);
                return;
            }
            GD.Print($"[server] test world {testWorld.Id}: {testWorld.Title}");
            // on its leaves under earth, as the clients' (#1683)
            if (WorldChoice.FunActive) World.Fun.FunWorld.Enter(onLeaves: GameSettings.Current.Frame == WorldFrame.Earth);
        }
        // the account step of a join (#1123): checked before anything is loaded, so a typo never serves a world
        if (ParseAccounts() is not { } accounts) { GetTree().Quit(1); return; }
        string chunkDir = TerrainPaths.FindChunkDir();
        // a test course built in code instead of the map (#221, Core/Systems): the same as the clients', on its leaves
        // under earth as theirs are (#1683): every record laid where the leaves are
        IChunkSource local = Systems.FixtureCourse is { } course
            ? Terrain.Fixture.FixtureChunkSource.Create(course, SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N,
                    earth: GameSettings.Current.Frame == WorldFrame.Earth)
                ?? throw new ArgumentException($"no fixture course '{course}'")
            : new LocalChunkSource(chunkDir);
        var manifest = await local.LoadManifestAsync();
        var args = OS.GetCmdlineUserArgs();
        bool generatedWorld = Array.IndexOf(args, "--generated-world") >= 0;

        // Unlike a client, a server cannot shrug this off: it is the authority on where the
        // world is and the only source of terrain for clients that lack it. Starting anyway
        // would hand every client an origin of 0/0 and a world with nothing in it — unless it
        // is asked to serve a generated world, which is then all there is (and says so). Under --frame earth built leaves
        // are terrain enough (#1655): they are what it serves, and the wire carries Earth positions, not its origin.
        // The frame is the settings' (GameSettings.LoadServer, #2478): the last --frame on the command line, as the world is built
        // They may all be in regions beside the leaf folder's own (regions/<name>, #2236)
        bool earthLeaves = GameSettings.Current.Frame == WorldFrame.Earth
            && TerrainPaths.FindRegionDirs().Any(d => Directory.Exists(d) && Directory.EnumerateFiles(d, "*.cubl").Any());
        if (manifest.Tiles.Count == 0 && !generatedWorld && !earthLeaves)
        {
            GD.PushError(
                $"[server] no terrain data in {chunkDir}. A server has nothing to serve and no "
                + "world origin to hand out. Generate the chunks first (see the README), point at "
                + "an existing set with --chunks <dir>, UNITSPORT_CHUNKS or the terrain_location.json "
                + "MapSetup writes, or run a generated world with --generated-world.");
            GetTree().Quit(1);
            return;
        }

        var origin = manifest.Tiles.Count > 0
            ? new WorldOrigin(manifest.SuggestedOriginLv95.E, manifest.SuggestedOriginLv95.N)
            : new WorldOrigin(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N);
        // "--origin E,N" puts the server's own world space anywhere, to test that nothing depends on
        // it (#185): what it measures and relays is LV95, whatever its origin
        if (SpawnPoint.ParseOrigin() is var (pinE, pinN))
            origin = new WorldOrigin(pinE, pinN);
        // --frame earth (#1513, G2 C4): the server's world is the ENU frame on the manifest origin at height 0, standing on
        // the region's leaves, or a fixture course's own (#1683); its far regions are ENU frames too (ServerRegions.Enu)
        bool earth = GameSettings.Current.Frame == WorldFrame.Earth;
        if (earth) origin = new WorldOrigin(FrameAxes.Enu(origin.ToGlobal(Vector3.Zero).Ecef));   // the flat origin's point at height 0
        _origin = origin;
        GD.Print($"[server] {manifest.Tiles.Count} tiles, origin LV95 {origin.E}/{origin.N}"
            + (manifest.Tiles.Count == 0 ? " (generated world)" : "") + (earth ? ", frame earth (ENU, on leaves)" : ""));
        // the frame this world plays in, every run: a net check under --frame earth fails on a silent flat fallback (#1683)
        FrameReport.Say(earth);

        // The same generated fill as every client's, anchored at the same point, so height
        // queries, interiors and loot work on generated ground and agree with what players see.
        // "--generated off" turns it off, as on a client.
        var fallback = !Systems.On(Systems.Generated) || local is Terrain.Fixture.FixtureChunkSource ? null
            : new FallbackChunkSource(local,
            new ProceduralWorld(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N),
            SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N,
            enabled: generatedWorld || !GeneratedOff(args)) { Log = s => GD.Print(s) };
        // The server holds 5 KB coarse grids (ChunkManager, BuildMeshes off), plus whatever an
        // interior plan reads lazily: 32 MB is thousands of tiles, and a fixed ceiling.
        const long cacheBytes = 32L * 1024 * 1024;
        var source = fallback?.Cached(cacheBytes) ?? new CachingChunkSource(local, cacheBytes);
        // the region's points of interest (#1224): what the server serves as AssetKind.Pois is the same file
        Adventure.Places.PoiCatalogueHost.Load(source);

        // A headless server draws nothing, so nothing capped its loop: it spun as fast as a core
        // allows. 60 matches the physics tick and every client's send rate is well under it.
        Engine.MaxFps = 60;

        // the bots' collision pieces (#837) commit within 2 ms a frame, not a client's 4: a server frame
        // carries every player's relays, and the build of a spread field landing at once is many pieces
        const double commitBudgetMs = 2;
        // the landings (#377): where the steamer lies; the piers are the clients' (no collision here)
        World.Landings.Use(await World.Landings.LoadAsync(source));
        // --frame earth: the region's leaves and the generated fill round them (#1682), the clients' own: the same generator
        // anchored at the same point, the same pyramid; its domain round the default spawn and every body the server holds
        // (EarthWorld's foci). --generated-world with no leaves: the generated world is all there is. "--generated off"
        // leaves it out. A fixture course: its own leaves, built here as on every client (#1683). Nothing drawn, and no flat
        // streamer at all (#1684): every service below asks the leaves' ground.
        var leaves = !earth ? null
            : local is Terrain.Fixture.FixtureChunkSource fixtureSource ? FixtureLeaves(fixtureSource)
            : Terrain.Earth.GameLeaves.Region(fallback?.World, SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N,
                () => generatedWorld || !GeneratedOff(args));
        if (leaves != null)
        {
            // the region's venues and mapped shops (#2229), as every client loads them
            Interiors.RegionLiving.Load(TerrainPaths.FindLeafDir());
            _earth = new Terrain.Earth.EarthWorld(leaves, origin) { BuildMeshes = false, CommitBudgetMs = commitBudgetMs };
            // what its tiles hold by name: the leaves' stand-ins over the region's files (interiors, the dressing services)
            _earth.Content = _earth.Source(source);
            AddChild(_earth);
        }
        else
        {
            // Collision only around server-run bots (#837), within a few hundred metres of each: players'
            // proxies are plain anchors and keep coarse, collision-less tiles (net/lean-dedicated-server).
            // The fill follows the players (#937): each client fills round its own start, which can be anywhere
            _chunks = new ChunkManager { Name = "Terrain", BuildMeshes = false, BuildCollision = true, CollisionByRadius = true,
                FillFollowsAnchors = true, CommitBudgetMs = commitBudgetMs };
            _chunks.Initialize(source, origin, manifest, null);
            if (fallback != null) _chunks.UseFallback(fallback, source.Invalidate);
            AddChild(_chunks);
        }
        // solid trunks around the bots, the same pool the clients keep round their own body (#837), on either ground (#2670)
        AddChild(new World.TreeColliders(Ground!, origin));
        // what the world's tiles hold, by name (#1684): the flat streamer's source, or the leaves' stand-ins over it
        var content = Ground!.Content ?? source;
        // the water (#299): the server answers water queries too, and owns the sea state
        World.WaterField.Bind(Ground);
        if (World.SeaStateCommand.FromArgs(args, out string seaError) is { } sea) World.WaterField.SetSeaState(sea);
        else if (seaError.Length > 0) GD.PushWarning($"[water] {seaError}");
        GD.Print($"[server] sea state {World.SeaStateCommand.Describe(World.WaterField.SeaState)}");

        _players = new Node3D { Name = "Players" };
        _players.AddToGroup(OriginShifter.ContainerGroup);
        AddChild(_players);
        // the server's local frames (#1456): this world is the main region; a cluster of bodies far from it
        // gets a frame and a physics space of its own, with its own collision round its bots
        // (under --frame earth each is an ENU frame on its own EarthWorld over the same leaves, #1513)
        var main = _earth != null
            ? new Net.Regions.ServerRegion(Net.Regions.RegionPlanner.Main, origin, _earth, _earth.Ground, GetWorld3D(), null)
            : new Net.Regions.ServerRegion(Net.Regions.RegionPlanner.Main, origin, _chunks!, GetWorld3D(), null);
        AddChild(new Net.Regions.ServerRegions(main, _players)
        {
            MakeGround = frame =>
            {
                if (leaves != null)
                {
                    var e = new Terrain.Earth.EarthWorld(leaves, frame) { BuildMeshes = false, CommitBudgetMs = commitBudgetMs };
                    e.Content = e.Source(source);
                    return (e, e.Ground);
                }
                var c = new ChunkManager { Name = "Terrain", BuildMeshes = false, BuildCollision = true, CollisionByRadius = true,
                    FillFollowsAnchors = true, CommitBudgetMs = commitBudgetMs };
                c.Initialize(source, frame, manifest, null);
                if (fallback != null) c.UseFallback(fallback, source.Invalidate);
                return (c, c.Ground);
            },
            MakeExtras = (terrain, ground, frame) =>
            {
                var trunks = new World.TreeColliders(ground, frame);
                // the airports (#2579, #2607), solid round the region's bots
                var extras = new List<Node> { trunks };
                if (terrain is Terrain.Earth.EarthWorld e && Systems.On(Systems.Airports)) extras.Add(AirportSolids(null, e, frame));
                if (_lifts != null) extras.Add(new World.Ropeways.LiftWorks(_lifts, ground, BotsIn(frame), solidOnly: true));   // #3383
                return [.. extras];
            },
            // a region on another body (#1852, under --frame earth): collision generated from that body's heights
            MakeBodyGround = _earth != null ? World.Bodies.ServerBodies.Ground : null,
        });
        // the airports, solid round this world's bots: players' proxies touch nothing here
        if (Systems.On(Systems.Airports) && _earth is { } airportEarth) AddChild(AirportSolids(Ground, airportEarth, origin));
        if (Systems.On(Systems.Airports) && _earth != null) AddChild(new Airports.Landside.AirportLandside(Ground, origin, drawn: false));   // the ways its bots walk to them (#2633)
        // the server's traffic round its regions' players and bots (#2062 P2; opt-in until it is sent, P3): on leaves only
        // without --servertraffic, rules only: the junctions' rules round its bots at the wheel, nothing sent (#2248)
        if (_earth is { } trafficEarth)
        {
            var players = _players;
            AddChild(new World.ServerTraffic(trafficEarth.Leaves.RoadsOf, () => players.GetChildren().OfType<Player.FootPlayer>()));
            // and sent to the players near it (#2062 P3)
            if (World.ServerTraffic.Requested) World.TrafficNet.Create(this, () => players.GetChildren().OfType<Player.FootPlayer>());
        }
        // who may see whom: decided here for everyone, before any player node exists (each
        // player's synchronizer looks it up in _Ready). Line of sight from the 100 m horizon lattice.
        // Under --frame earth (#1513): the ray between Earth positions over the loaded leaves, the cube pyramid beyond.
        if (_earth != null) _interest = CreateEarthInterest(_earth);
        else
        {
            var horizon = await source.LoadHorizonAsync();
            _interest = InterestService.CreateServer(this, _players,
                horizon != null ? InterestService.HorizonGround(horizon) : null);
        }

        _spawner = PlayerReplication.CreateSpawner(origin);
        AddChild(_spawner);
        // race NPCs: spawned here for everyone, simulated on the client that asked (issue #39)
        AddChild(_npcs = World.RaceNpcs.CreateServer(_spawner, _players));
        // bots (#837): bodies the server runs itself, through the same spawner
        AddChild(Bots.BotDirector.CreateServer(_spawner, _players));
        // on the leaves a bot's route is the leaves' roads (#2239: London's), as a race's below
        if (_earth is { } botEarth)
            Bots.BotDriving.LeafRoads = key =>
            {
                botEarth.Leaves.Reach(key);
                return botEarth.Leaves.Get(key)?.Roads;
            };

        // vehicles standing in the world; the server spawns and removes them for everyone
        _vehicles = Vehicles.VehicleManager.Create(this, null, origin);
        // who sits in whose vehicle (#158): handed out here
        _passengers = Vehicles.PassengerService.Create(this);
        _passengers.Players = _players;
        // in this world's frame wherever a body's region is (#1456): what the lonely checks compare with their entities
        _vehicles.PlayerPositions = () => _players!.GetChildren().OfType<Player.FootPlayer>().Select(p => origin.ToWorld(p.Global));
        // radios thrown into the world, and the CDs they play; the clock everyone plays them by
        _radios = Items.RadioManager.Create(this, origin);
        _radios.PlayerPositions = _vehicles.PlayerPositions;
        // items dropped and thrown on the ground (#206), the same spawn-and-claim pattern
        _dropped = Items.DroppedItems.Create(this, origin);
        // the UFOs' tractor beams (#861): what each peer simulates, moved when a beam holds it
        Player.TractorBeams.Create(this);
        _dropped.PlayerPositions = _vehicles.PlayerPositions;
        // which peer has which of those (#689): only what it could see from where it stands; before
        // anything is spawned, every entity's synchronizers ask it
        _entityInterest = EntityInterest.CreateServer(this, _players, _interest, _vehicles, _dropped, _radios);
        Audio.Cd.CdLibrary.Create(this, server: true);
        Audio.Cd.CdUpload.Create(this, server: true);   // a player's own file, scanned on the server (#736)
        // the radio by the pastor rat in every church (#370)
        _churchRadios = Interiors.ChurchRadios.Create(this);
        _cinemaBooths = Interiors.CinemaBooths.Create(this);   // a cinema's lights and screen (#1238)
        Interiors.Pinball.PinballTables.Create(this);   // every venue's pinball games: the score and the turn (#1325)
        Interiors.Games.TableGames.Create(this);   // pool, darts, table football, the arcade's games (#1324, #1326)
        Interiors.BowlingLanes.Create(this);   // every bowling centre's games (#1323)
        Net.ClockSync.Create(this);
        _flights = Airports.Flights.AirportFlights.Create(this, server: true);   // the airports' flights (#2581): their clock and the live packs
        // group rides on the home trainer (#1467): who rides which course, and how far along
        Trainer.GroupRides.Create(this, peer => _chat?.NameOfPeer(peer) ?? $"Player {peer}");
        // the time of day, one for everyone (#452): sent to each joiner and on every /time
        World.WorldClock.StartServer();
        // the fun world's sky is held at dusk (#1396): its clock stopped there
        if (WorldChoice.FunActive) World.WorldClock.Start(World.Fun.FunWorld.DuskHour, 0);
        // the traffic lights' group states on the server clock, for tools/signalnetcheck.sh (#353)
        if (Airports.Flights.FlightsBoardLog.Requested) AddChild(new Airports.Flights.FlightsBoardLog { Name = "FlightsBoardLog" });   // #2581
        if (Airports.Info.InfoBoardLog.Requested) AddChild(new Airports.Info.InfoBoardLog { Name = "InfoBoardLog" });   // #2608
        if (World.SignalNetProbe.Requested) AddChild(new World.SignalNetProbe(server: true));
        // boarding the vehicles the server runs on lines (#2105): World/Transit, the same path on every client
        {
            var transitPlayers = _players;
            World.TransitService.Create(this, () => transitPlayers.GetChildren().OfType<Player.FootPlayer>());
            World.TrainService.Create(this, () => transitPlayers.GetChildren().OfType<Player.FootPlayer>());
        }
        if (World.TransitCheck.Role == "server") AddChild(new World.TransitCheck("server", () => null));
        if (World.BoardCheck.Role == "server") AddChild(new World.BoardCheck("server", () => null));
        if (Airports.Radio.AirRadioCheck.Role == "server") AddChild(new Airports.Radio.AirRadioCheck("server", () => null));
        if (Airports.Traffic.AirTrafficCheck.Role == "server") AddChild(new Airports.Traffic.AirTrafficCheck("server", () => null));
        if (Airports.Terminal.JetBridgeProbe.Role == "SERVER") AddChild(new Airports.Terminal.JetBridgeServerLog());
        if (World.TrafficNetCheck.Role == "server") AddChild(new World.TrafficNetCheck("server", () => null));
        // a replicated-traffic bandwidth prototype (#2062 phase 1, tools/trafficnetproto.sh)
        if (Net.TrafficNetProto.Requested) AddChild(new Net.TrafficNetProto(server: true));
        // the fill's heights against a client's (#1682, tools/fillagreenetcheck.sh)
        if (_earth != null && Terrain.Earth.FillAgreeProbe.Point is var (fillE, fillN)) AddChild(new Terrain.Earth.FillAgreeProbe(_earth, server: true, fillE, fillN));
        if (_earth != null && Terrain.Earth.DressCheck.Stop is var (dressE, dressN)) AddChild(new Terrain.Earth.DressCheck(_earth, server: true, dressE, dressN));
        // two bots far apart on one server, each in a frame of its own (#1456, tools/regioncheck.sh)
        if (Bots.RegionCheck.Requested) AddChild(new Bots.RegionCheck());
        // live stations in cars: tuned here once each, relayed to whoever listens (#179)
        Audio.Live.WebRadio.Create(this);
        // From here to the UFOs, the services placed from the tiles ask the world's ground, flat or leaves (#1684).
        // an Africa Twin in front of one building at Riddes, put back each time its tile loads
        AddChild(new World.AfricaTwinEgg(Ground!));
        // the cars already standing in the car parks (#499); the server promotes one when it is
        // touched, every peer works the fleet out for itself from the tile and nothing is sent
        if (Systems.On(Systems.Dormant)) AddChild(new Vehicles.DormantVehicles(Ground!, origin) { PavingLift = PavingLift(), Changes = () => _earth?.Leaves.Changes });
        // vehicles and items far from everyone go to sleep in their tile's container and come back
        // when someone does, and after a restart (#689); after the dormant fleets, whose woken
        // slots it keeps awake
        World.ObjectContainers.CreateServer(this, _vehicles, _dropped, _radios, _players);
        // the paddle steamer at the Nyon landing (#303), put back each time its tile loads
        AddChild(new World.SteamerBerth(Ground!));
        // the timetabled CGN steamers (#379), sailing their boat lines with a bot captain while players are near
        AddChild(new World.Steamers.SteamerService(Ground!));
        // jetskis and speedboats along the harbour jetties (#383), put back a while after they are taken
        // A320s with airstairs, the AN-124 and the freighter at the airports' stands (#422), put back a while after they are taken
        if (Systems.On(Systems.Airports))
        {
            // the airports' flights in the world (#2606), before the parked ones: where there are flights those have the stands
            var airPlayers = _players;
            if (Airports.Traffic.AirTraffic.Requested)
            {
                IEnumerable<Player.FootPlayer> OnFoot() => airPlayers.GetChildren().OfType<Player.FootPlayer>();
                _airTraffic = Airports.Traffic.AirTraffic.Create(this, Ground!, OnFoot, server: true);
                _airCalls = Airports.Ramp.AirCalls.Create(this, _airTraffic, server: true);
                // who drives on the airfield without right (#3264)
                Airports.Ramp.ApronSecurity.Create(this, _airTraffic, Ground!, OnFoot, server: true);
                // what serves them on their stands (#2818): here only for the bots, whose bodies this server moves,
                // and the spare vehicles for whoever wants to drive one (#3163), near any player
                AddChild(new Airports.Ramp.AirRamp(Ground!, eyes => { if (Bots.BotDirector.Instance is { } bots) foreach (var b in bots.All) eyes.Add(b.Body.GlobalPosition); }, OnFoot));
            }
            if (_airTraffic is { } airTraffic) Airports.Radio.AirRadio.Create(this, airTraffic, () => null, server: true);   // and its radio (#2642)
            AddChild(new World.AirportStands(Ground!));
        }
        // the Moon colonies' airlocks online: the server owns their cycles (#2000), at World/ColonyDoors on every peer
        AddChild(new World.Moon.ColonyDoors());

        // gunfire: clients send their rounds here to be relayed; the server flies none of them
        Combat.CombatManager.Create(this, null, origin, server: true);

        // building interiors: planned here on first entry, stored under user://interiors, and
        // handed to everyone who walks in afterwards
        _interiors = Interiors.InteriorManager.Create(this, content, origin);
        _interiors.Players = _players;
        // a check's farm co-op on a fixture world (#494, --farmcoop E,N): the clients are given the same
        Farming.FarmMarket.StandInFromArgs(local, origin);

        // loot in those interiors: the server rolls it and remembers what was taken
        Loot.LootService.Create(this).Source = () => content;
        // shops and vending machines (#273): the server keeps what was sold and charges the card
        Loot.ShopService.Create(this);
        // farm fields (#494): the server keeps the worked cells (user://farm) and checks the work
        if (Systems.On(Systems.Farming))
        {
            Farming.FarmField.Create(this, source, origin, null, dedicated: true);
            // the herds on those fields (#863): the server's, so a tractor beam lifts the same cow for everyone
            Farming.Herds.Create(this, Ground!, origin, dedicated: true);
        }

        // occasions run on the server's calendar and are replicated, so every player shares one
        _occasions = Occasions.OccasionManager.Create(this);
        // the ski slopes' weather and the wear real skiers put on them (#887)
        if (Systems.On(Systems.Snow)) _snow = World.Snow.SnowService.Create(this, Ground!);
        // the ski lifts (#912): the same lines, for bots that ride them
        if (Systems.On(Systems.Lifts))
        {
            _lifts = World.Ropeways.RopewayService.Create(this, () => source, Ground!);
            AddChild(new World.Ropeways.LiftCabins(_lifts, Ground!, draw: false));
            AddChild(new World.Ropeways.LiftWorks(_lifts, Ground!, BotsIn(origin), solidOnly: true));   // their stations, solid round the bots (#3383)
        }
        // the fun world's coaster (#2585): the same trains on the same clock, for the bots that ride them, and what it stands on
        if (Systems.On(Systems.Coasters) && Systems.FixtureCourse == "fun") AddChild(World.Coasters.CoasterRide.InFunWorld(origin, draw: false));
        // the UFO sightings (#863): planned here, played back by every peer from the shared clock
        Occasions.UfoSightings.Create(this, Ground!, origin, dedicated: true);

        // The server owns the place index too, so /city and /tpall resolve against the same
        // data the client's Tab search uses and a client cannot ask to be moved anywhere else.
        var places = LoadPlaces();

        _registry = new PlayerRegistry(PlayerRegistry.ParseAdminPassword(), PlayerRegistry.ParseHostToken());
        _chat = ChatManager.CreateServer(_registry, _players, origin, places);
        AddChild(_chat);
        // who a peer is apart from its name (#1359): saved data is keyed by these ids, names looked up when shown
        var playerList = _registry;
        var ids = _ids = Net.PlayerIds.Server = Net.PlayerIdsCache.Create(persist: !Items.Bank.Scratch);
        ids.AccountOf = peer => _accountGate?.Of(peer)?.UserId;
        ids.KeyOf = peer => _sleepers?.KeyOf(peer);
        ids.NameOf = peer => _chat?.NameOfPeer(peer) is { Length: > 0 } n && n != $"Rider{peer}" ? n : null;
        ids.Online = () => playerList.Players.Select(p => p.PeerId);
        _chat.NameAssigned += ids.Refresh;
        _registry.Ids = ids;
        ids.Identified += (peer, id, name) => GD.Print($"[ids] peer {peer} is {name} ({id})");
        // /locate (#1277): every list the server holds, and an index of its buildings built now on workers
        // (from the tiles themselves, not the 32 MB cache the rest shares) or read back from user://cache
        AddChild(new World.Locate.LocateService(local, manifest, () => places, origin,
            () => _players?.GetChildren().OfType<Player.FootPlayer>().Select(p => p.Global) ?? [])
        {
            // under earth a parking entrance is the leaf's own building's (#1772)
            Leaves = GameSettings.Current.Frame == WorldFrame.Earth ? leaf => _earth?.StandOf(leaf) : null,
        });
#if PLAYTEST
        // the playtest recorder (#844): the authoritative positions, for the top view's server-vs-client lines
        if (Playtest.Recording.PlaytestRecorder.Requested)
            AddChild(new Playtest.Recording.PlaytestRecorder(server: true, () => origin, ground: new Playtest.TopView.GroundSpec(null,
                Systems.FixtureCourse is { } fixtureCourse ? Systems.FixturePrefix + fixtureCourse : chunkDir, SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N)));
#endif

        // nothing goes to a peer before it has said which protocol it speaks (World/Handshake)
        _handshake = Handshake.CreateServer(_chat);
        AddChild(_handshake);
        // then the account step (#1123, World/Accounts): off admits at once, optional or required ask for an account
        _accountGate = Net.Accounts.AccountGate.CreateServer(accounts.Mode, accounts.Url);
        _handshake.Accepted += _accountGate.Check;
        _accountGate.Admitted += OnPeerAccepted;
        AddChild(_accountGate);
        GD.Print($"[server] accounts {accounts.Mode.ToString().ToLowerInvariant()}{(accounts.Mode == Net.Accounts.ServerAccounts.Off ? "" : " on " + accounts.Url)}");
        // joining for the chat and commands only, from a client of any version (#1088)
        AddChild(ConsoleLink.CreateServer(_chat, _handshake, QueryResponder.ParseServerName()));
        // a deployed server installs a newer release by itself, once nobody plays (#1088)
        if (ServerAutoUpdate.Create(_chat, _handshake) is { } autoUpdate) AddChild(autoUpdate);

        // invites (#840): World/Invites, one system every activity asks through; parties ride on it
        var invites = _invites = InviteService.CreateServer(_chat);
        AddChild(invites);
        _chat.Invites = invites;
        _parties = Parties.CreateServer(_chat, invites);
        AddChild(_parties);
        _chat.Parties = _parties;

        // car races between players: World/Race, like World/Chat, so the RPCs find it
        // the tiles by name (#1737): ski races read the earth leaves through their stand-ins; road races still name LV95 tiles
        var race = World.RaceManager.CreateServer(_chat, _players, content);
        // on leaves a race's road is the leaves' (#1742)
        if (_earth is { } raceEarth)
            race.LeafRoads = key =>
            {
                // the fill reaches the race's start as it reaches a body's (the ground's own reach may come after)
                raceEarth.Leaves.Reach(key);
                return raceEarth.Leaves.Get(key)?.Roads;
            };
        // racers see each other however far apart the field spreads (Net/InterestService)
        // and everyone aboard one vehicle sees everyone else aboard it, wherever it goes
        var passengers = _passengers;
        AddChild(race);
        _chat.Race = race;

        // fist fights between players (#495): World/Fight, the server owns every match
        _fight = Combat.FightManager.CreateServer(_chat, _players);
        AddChild(_fight);
        _chat.Fight = _fight;

        // aura battles (#907): World/Aura, the server owns every match and grades every press
        _aura = Combat.AuraManager.CreateServer(_chat, _players);
        _aura.Fights = _fight;
        _fight.Aura = _aura;
        AddChild(_aura);
        _chat.Aura = _aura;

        // Schwingen (#1269): World/Schwing, the server owns every bout and the ring's queue
        _schwing = Combat.SchwingManager.CreateServer(_chat, _players);
        _schwing.Fights = _fight;
        _schwing.Auras = _aura;
        _fight.Schwing = _schwing;
        _aura.Schwing = _schwing;
        AddChild(_schwing);
        _chat.Schwing = _schwing;

        // Battle Royale (#177): World/BattleRoyale; everyone in a running match sees everyone else in it
        _brCrates = BattleRoyale.BrCrates.Create(this, origin, server: true);
        // the fun world's PvP block (#1396): who stands in it, and its weapon crates
        if (WorldChoice.FunActive)
        {
            var players = _players;
            World.Fun.FunWorld.Players = peer => players.GetNodeOrNull<Player.FootPlayer>(Net.PlayerReplication.NodeName(peer)) is { } p ? p.Global : null;
            AddChild(new World.Fun.FunCrates(_brCrates));
        }
        var br = _br = BattleRoyale.BrManager.CreateServer(_chat, _players, places?.Places ?? new(), manifest.Tiles,
            (SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N), _earth != null ? content : source, _brCrates);
        br.Origin = origin;
        // on leaves the match square's roads are the leaves' (#1704): the flat world holds none under earth
        if (_earth is { } brEarth)
        {
            br.TilesOf = BattleRoyale.BrLoot.LeafTiles;
            br.LeafRoads = key => brEarth.Leaves.Get(key)?.Roads;
        }
        AddChild(br);
        _chat.BattleRoyale = br;
        // one "in a round" registry (#1268, Core/Rounds): the Battle Royale first, so it keeps its own answers
        Rounds.Register(new Rounds.Mode("br", "a Battle Royale match", br.InRound, br.Playing)
        {
            NoTeleport = "No teleporting out of a Battle Royale. /br leave to give up.",
        });
        // Versteckis (#1268): World/Versteckis, hide-and-seek as village props; its Rounds mode after the Battle Royale's
        var vs = _vs = Adventure.Versteckis.VersteckisManager.CreateServer(_chat, _players, origin, () => source, places?.Places ?? new());
        vs.GroundWorld = p => Ground is { } g && g.TryGetHeight(p, out float h) ? h : null;
        AddChild(vs);
        _chat.Versteckis = vs;
        if (_interest != null)
        {
            _interest.Together = (a, b) => race.SameRace(a, b) || passengers.Together(a, b) || br.Together(a, b) || vs.Together(a, b);
            // in a game's Hide every hider is despawned on its seeker (#1268)
            _interest.Withheld = vs.Withheld;
        }

        // deposited cash, kept per player name on this server
        var bank = Items.Bank.Create(this, null, server: true);
        bank.NameOf = _chat.NameOfPeer;
        // money moves only at a bank's teller desk (#213)
        bank.InBank = peer => Loot.LootService.Instance?.InBank(peer) ?? Task.FromResult(false);

        // players as airline passengers (#2935): what they hold, and what security holds of theirs
        if (Systems.On(Systems.Airports))
        {
            var flying = _players!;
            Airports.Passenger.AirPassengers.Create(this, server: true, alone: false, () => flying.GetChildren().OfType<Player.FootPlayer>());
            Airports.Rental.RentalDesks.Create(this, server: true, alone: false, () => flying.GetChildren().OfType<Player.FootPlayer>());
            Airports.Guards.AirportGuards.Create(this, server: true, alone: false, () => flying.GetChildren().OfType<Player.FootPlayer>());
        }

        // held-item events (a shot, a flash) are relayed through here; placed objects (planted
        // flags, stuck photos) are owned, checked and saved here
        Items.ItemEvents.Create(this, origin, server: true);
        // sky balloons (#3293): who may be taken up is decided here
        var balloons = Items.Balloons.Create(this, server: true, networked: true);
        balloons.BodyOf = peer => _players?.GetNodeOrNull<Player.FootPlayer>(Net.PlayerReplication.NodeName(peer));
        balloons.IndoorsOf = peer => (_interiors?.SpaceOf(peer) ?? "") != "";
        balloons.RacingOf = peer => race.RaceOf(peer) != 0;
        Combat.SwordService.Create(this, origin, server: true);   // #1371
        ShootingRange.RangeService.Create(this, server: true);   // who holds a lane, the series, the scores (#2407)

        // the birds everybody shares (#143): simulated here around every player, sent to those near
        var birds = new Birds.BirdLife(Ground!, origin, null)
        {
            Headless = true,
            // fills the birds' reused list: no allocation per frame (GC pauses at 16 players)
            Observers = list =>
            {
                for (int i = 0; i < _players!.GetChildCount(); i++)
                    if (_players.GetChild(i) is Player.FootPlayer { Npc: false } p)
                    {
                        float look = origin.Frame.WorldYaw(p.NetGlobal, p.NetLook * Mathf.Tau / Player.FootPlayer.LookSteps);
                        list.Add(new Birds.BirdLife.Observer(origin.ToWorld(p.Global), origin.Frame.WorldOfGrid(p.Global, p.GlobalVelocity), p.Ride is Player.RideKind.Plane or Player.RideKind.Helicopter
                            or Player.RideKind.Paraglider or Player.RideKind.Parachute or Player.RideKind.Wingsuit, p.GetMultiplayerAuthority(),
                            new Vector3(-Mathf.Sin(look), 0, -Mathf.Cos(look)), p.Ride == Player.RideKind.OnFoot && !p.RidingAlong));
                    }
            },
        };
        // a check's raft of coots (#3290): "dx,dz" metres from the first player
        if (CmdArgs.Value("--cootraft")?.Split(',') is [var dx, var dz])
            birds.TestRaft = new Vector3(float.Parse(dx, System.Globalization.CultureInfo.InvariantCulture), 0, float.Parse(dz, System.Globalization.CultureInfo.InvariantCulture));
        AddChild(birds);
        Birds.BirdNet.Create(this, birds, server: true);
        // stuck Polaroids' images: uploaded by their owner, kept here, served to the others
        Items.PhotoTransfer.Create(this, server: true);
        _placed = Items.PlacedObjects.Create(this, origin, server: true, pavingLift: PavingLiftOfPlace());
        _placed.NameOf = _chat.NameOfPeer;
        // the town an absent owner's likes are told with (#3291): the nearest within 5 km
        _placed.PlaceNameOf = at =>
        {
            Place? best = null;
            double near = 5000;
            foreach (var p in places?.Places ?? new())
                if (p.Kind == PlaceKind.Town && at.HorizontalDistanceTo(Phone.PhoneScreens.GlobalOf(p)) is var d && d < near)
                    (best, near) = (p, d);
            return best?.Name ?? "";
        };
        // one player at a time at each set-up telescope (#1440)
        Items.Telescopes.Create(this, server: true);
        // every player out of a peer's interest, once a second: the telescope's labels (#1852)
        if (_interest != null && _players != null) FarMarkers.CreateServer(this, _interest, _players);
        // player birthdays (#1423): who celebrates today, the wishes, the cakes' slices, the birthday fireworks
        _birthdays = Occasions.Birthdays.BirthdayService.Create(this, origin, server: true, networked: true);
        _birthdays.BodyOf = peer => _players?.GetNodeOrNull<Player.FootPlayer>(Net.PlayerReplication.NodeName(peer));
        _birthdays.NameOf = peer => _players?.GetNodeOrNull<Player.FootPlayer>(Net.PlayerReplication.NodeName(peer)) is { Bot: true } bot
            ? bot.BotName.Length > 0 ? bot.BotName : "Bot" : _chat.NameOfPeer(peer);
        _birthdays.Chat = _chat;
        // traffic endpoints (#971): admins set them, every client runs them on its own traffic
        _trafficEndpoints = World.TrafficGenerators.Create(this, server: true);
        _trafficEndpoints.IsAdmin = _chat.IsAdminPeer;
        if (_lifts != null) _lifts.IsAdmin = _chat.IsAdminPeer;
        // where a new player starts, and whether players may teleport (#799): the server's call
        _arrival = Net.Arrival.CreateServer(this);
        _chat.Arrival = _arrival;
        // players who left, asleep where they were (#644)
        _sleepers = Net.Sleepers.Create(this, origin, server: true);
        _sleepers.GroundAt = (e, n) => Ground is { } g && g.TryGetHeight(origin.ToWorld(e, n, 0), out float h) ? h : null;
        _sleepers.Proven += (peer, _) => ids.Refresh(peer);
        // the Adventure layer (#1223): progress per proven identity (an account on --accounts required), quests;
        // off for a player in a Battle Royale round
        if (Systems.On(Systems.Adventure))
        {
            var adventure = _adventure = Adventure.AdventureService.Create(this, server: true, networked: true);
            adventure.InMatch = Rounds.InRound;
            adventure.Provides("versteckis");
            adventure.NameOf = _chat.NameOfPeer;
            adventure.PositionOf = peer => _players!.GetNodeOrNull<Player.FootPlayer>(peer.ToString()) is { } body ? body.NetGlobal : null;
            var gate = _accountGate;
            if (accounts.Mode == Net.Accounts.ServerAccounts.Required)
                adventure.AccountKey = peer => gate?.Of(peer) is { } account ? "acct:" + account.UserId : null;
            _sleepers.Proven += adventure.PeerProven;
            // places (#1224): discovery, fog and viewpoints for every adventuring peer, from its proxy's published state
            Player.FootPlayer? PlayerOf(long peer) => _players?.GetNodeOrNull<Player.FootPlayer>(peer.ToString());
            Func<double, double, float?> ground = (e, n) => Ground is { } g && g.TryGetHeight(origin.ToWorld(e, n, 0), out float h) ? h : null;
            Adventure.Places.PlacesService.Create(adventure, server: true, networked: true).BodyOf = peer =>
                PlayerOf(peer) is { } body ? Adventure.Places.PlacesBodies.Of(body, body.NetGlobal, PlayerOf, ground) : null;
            // rewards (#1227): chests, edelweiss, seals, guides, trials and photos, checked against this server's own placement
            var rewards = Adventure.Rewards.RewardService.Create(adventure, server: true, networked: true, () => source,
                (SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N));
            var parties = _parties;
            rewards.PartyOf = peer => parties?.Of(peer)?.Members;
            var dropped = _dropped;
            rewards.Occupied = (e, n, radius, except) =>
            {
                // a pressure plate's weight: another player's body, or something dropped on it
                for (int i = 0; i < _players!.GetChildCount(); i++)
                    if (_players.GetChild(i) is Player.FootPlayer p && p.GetMultiplayerAuthority() != except)
                    {
                        var g = p.NetGlobal;
                        if (g.HorizontalDistanceSquaredTo(GlobalPos.FromLv95(e, n, 0)) <= radius * radius) return true;
                    }
                if (dropped != null)
                    foreach (var item in dropped.Items)
                    {
                        var (ie, inn) = dropped.Origin.ToLv95(item.GlobalPosition);
                        if ((ie - e) * (ie - e) + (inn - n) * (inn - n) <= radius * radius) return true;
                    }
                return false;
            };
            // navigation (#1226): the travel network (unlocks, trips, fares, the travelcards) and the pins, shared with the party
            var travel = Adventure.Navigation.AdventureTravel.Create(adventure, server: true, networked: true);
            travel.IsAdmin = _chat.IsAdminPeer;
            travel.Racing = peer => race.RaceOf(peer) != 0;
            travel.GroundAt = ground;
            // festivals (#1269): which festival runs and on which day, held where, Batzen and the party board
            var festivals = Occasions.Festivals.FestivalService.Create(adventure, server: true, networked: true);
            festivals.InRegion = InRegion;
            festivals.PartyOf = rewards.PartyOf;
            festivals.Start = () => SpawnPoint.ParseTarget();
            Occasions.Festivals.SteinService.Create(festivals, adventure, server: true, networked: true);   // Steinstossen (#1269 part 3)
            // climbs higher than the stamina rules allow, logged (#1225): no correction
            AddChild(new Net.StaminaWatch(_players!, _chat.NameOfPeer));
            AddTogether(adventure);   // #1266, ServerWorld.Together.cs
            AddAlcohol(adventure);    // #1271, ServerWorld.Alcohol.cs
            AddErrands(adventure);   // #1267, ServerWorld.Errands.cs
            AddStory(adventure);     // #2445, ServerWorld.Story.cs
        }
        // pallets a forklift has moved (#583): which of the plan's have gone, and where they were put
        _pallets = Items.PalletService.Create(this, origin, server: true);
        _pallets.Source = () => content;
        // cranes players work (#618): who works which, and where one was let go
        _cranes = Terrain.Construction.CraneService.Create(this, server: true);
        _cranes.Source = () => content;
        // concerts (#885): who hosts which stadium's set, its cues, the operator's DMX relayed
        _concerts = Concert.ConcertService.Create(this, server: true);
        _concerts.Chat = _chat;
        _chat.Concerts = _concerts;
        _chat.NameAssigned += bank.SendBalance;
        // selling farm produce (#494): load prices, specialty buyers, contracts; farm stands' crates and cash
        if (Systems.On(Systems.Farming))
        {
            Farming.FarmSales.Create(this, origin, server: true).NameOf = _chat.NameOfPeer;
            _farmStands = Farming.FarmStands.Create(this, origin, server: true);
            _farmStands.NameOf = _chat.NameOfPeer;
            _farmStands.Source = () => content;
        }
        // built structures (#274): checked, kept and saved here; match ones cleared after the match
        if (Systems.On(Systems.Build))
        {
            _structures = Build.Structures.Create(this, origin, server: true, pavingLift: PavingLiftOfPlace());
            _structures.NameOf = _chat.NameOfPeer;
            _structures.InMatch = Rounds.Playing;
            _structures.MatchRunning = () => br.State.Running;
            _structures.GroundAt = p => Ground is { } g && g.TryGetHeight(p, out float h) ? h : null;
            // a match piece that comes down leaves a pile of some of its materials (#276)
            var crates = _brCrates;
            _structures.Rubble = (at, stacks) =>
            {
                if (crates == null) return;
                var (e, n) = origin.ToLv95(at);
                var pile = new BattleRoyale.Crate { Style = BattleRoyale.CrateStyle.Pile, E = e, N = n, Alt = BattleRoyale.BrCrates.Ground, Label = "the rubble" };
                pile.SetStacks(stacks);
                crates.Spawn(new[] { pile });
            };
            br.Structures = _structures;
        }
        br.Placed = _placed;

        // a vehicle out of nothing is an admin's, or the one a race put you on (Core/Permissions)
        // (a wreck cannot be driven and burns out: no loophole, and race NPCs' wrecks park through
        // the ordinary client simulating them); never in a Battle Royale match, admin or not (#425)
        _vehicles.MayPark = (peer, state) => state.Wrecked || (_chat.IsAdminPeer(peer) && !Rounds.Playing(peer)) || race.TakeIssued(peer);

        // The operator's own command line. This is how the first admin gets granted.
        AddChild(new ServerConsole(_chat));
        // the website's dashboard (#1211): the server's log, its commands, players, restart, startup arguments
        if (AdminHttp.Create(_chat, _accountGate) is { } adminHttp) AddChild(adminHttp);

        // Serves generated terrain files to clients that lack them. Reads raw bytes straight
        // off disk, so it costs the server no decoding work.
        _streamer = ChunkStreamer.CreateServer(chunkDir);
        // --frame earth (#1655): the leaves on this server's disk, streamed by key to clients that lack them
        if (_earth != null) _streamer.Leaves = _earth.Store;
        // and the globe's pyramid on its disk (#1656), streamed by key to clients for every level they draw and the fill stands on
        if (_earth != null && World.GlobeData.HasLocal) _streamer.Pyramid = World.GlobeData.Earth;
        // and every other body's pyramid on its disk (#1849), by the body's number: clients beyond the shipped base stream it
        if (_earth != null)
            foreach (var body in CelestialBody.All)
                if (World.Bodies.BodyData.HasGlobe(body) && World.Bodies.BodyData.LocalDir(body) != null && World.Bodies.BodyData.For(body) is { } chain)
                    _streamer.ServeBody((int)body.Id, chain);
        _streamer.CdDirectory = Audio.Cd.CdLibrary.Directory;
        // no manifest.json to serve, but the clients still need the origin to adopt
        if (manifest.Tiles.Count == 0)
            _streamer.ManifestOverride = System.Text.Encoding.UTF8.GetBytes(new TerrainManifest
            {
                SuggestedOriginLv95 = new Lv95Point { E = origin.E, N = origin.N },
            }.ToJson());
        // the landings this server uses (#377), whatever its chunk directory holds
        if (World.Landings.Current is { } landings && (landings.Landings.Count > 0 || landings.Jetties.Count > 0))
            _streamer.LandingsOverride = System.Text.Encoding.UTF8.GetBytes(landings.ToJson());
        // the other regions' places with the chunk folder's (#2236)
        _streamer.PlacesOverride = _placesOverride;
        // the airports' networks of every region here (#2580): the terminals its bots walk through
        var siteSource = Ground?.Content;
        _streamer.AirportSites = Task.Run(async () =>
        {
            var sites = await World.AirportSites.LoadAsync(siteSource);
            if (sites.Count == 0) return null;
            byte[] pack = Terrain.Format.Airports.AirportSitePack.ToBytes(sites);
            GD.Print($"[airports] {sites.Count} networks for the clients, {pack.Length / 1024} KB");
            return (byte[]?)pack;
        });
        if (ParseStreamBandwidth() is { } megabytesPerSecond)
        {
            _streamer.BytesPerSecondPerPeer = (int)(megabytesPerSecond * 1024 * 1024);
            // fr-CH machine: an uninvariant format renders 0.75 as "0,75"
            GD.Print("[server] terrain streaming capped at "
                + megabytesPerSecond.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                + " MB/s per client");
        }
        // a static HTTP mirror of the chunk directory (#651): clients take the bulk files from it
        _streamer.TilesUrl = CmdArgs.Value("--tiles-url", notFlag: true)
            ?? (System.Environment.GetEnvironmentVariable("UNITSPORT_TILES_URL") is { Length: > 0 } envUrl ? envUrl : null);
        if (_streamer.TilesUrl is { } tilesUrl) GD.Print($"[server] clients fetch tiles from {tilesUrl}, the game link as fallback");
        AddChild(_streamer);
        _chat.Streamer = _streamer;

        var net = new NetworkManager { Name = "Net" };
        AddChild(net);
        int port = ParsePort();
        if (!net.StartServer(port, NetworkManager.ParseBindArg()))
        {
            GetTree().Quit(1);
            return;
        }

        Multiplayer.PeerConnected += OnPeerConnected;
        Multiplayer.PeerDisconnected += OnPeerDisconnected;
        // the heap compacted only while nobody is connected: a pause would stall every client (#2334)
        HeapKeeper.NobodyWatching = () => Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Length == 0;

        string name = QueryResponder.ParseServerName();
        string version = (string)ProjectSettings.GetSetting("application/config/version", "");
        // a test world says which (#999): joining clients load it
        string world = WorldChoice.Active?.Id ?? (manifest.Tiles.Count > 0 ? "real" : "generated");
        var registry = _registry;
        // status queries on port + 1: LAN lists find this server, saved lists show it is up
        // and how full it is (Net/QueryResponder, docs/notes/net/server-query.md)
        if (QueryResponder.ParsePort(port) is { } queryPort)
            AddChild(new QueryResponder(queryPort, () => new ServerStatus(
                name, port, registry?.InWorld.Count() ?? 0, NetworkManager.MaxClients, version, world) { Wire = Handshake.Protocol },
                QueryResponder.ParseBind()));
        // the same, as a file the web page beside a deployed server reads (#740, docs/notes/net/status-page.md)
        if (StatusFile.ParsePath() is { } statusPath)
            AddChild(new StatusFile(statusPath, () => new StatusFileData(
                name, version, world, port, registry?.InWorld.Count() ?? 0, NetworkManager.MaxClients,
                registry is null ? [] : registry.InWorld.Select(p => p.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray())));
        // where everyone is, as a file the live map beside a deployed server reads (#896, docs/notes/net/live-map.md)
        if (LiveMapFile.ParsePath() is { } mapPath)
            AddChild(new LiveMapFile(mapPath, LiveMapPlayers));
        _parentPid = HostedServer.ParseParentPid();
    }

    private readonly List<LiveMapPlayer> _mapPlayers = new();

    /// <summary>Every player and bot with a body, where it is now (race NPCs left out: they are scenery).</summary>
    private IReadOnlyList<LiveMapPlayer> LiveMapPlayers()
    {
        _mapPlayers.Clear();
        if (_players == null) return _mapPlayers;
        for (int i = 0; i < _players.GetChildCount(); i++)
        {
            if (_players.GetChild(i) is not Player.FootPlayer p || p.Npc && !p.Bot || p.Stowed) continue;
            var at = p.Global;
            string name = p.Bot ? (p.BotName.Length > 0 ? p.BotName : "Bot") : _chat?.NameOfPeer(p.GetMultiplayerAuthority()) ?? p.Name;
            _mapPlayers.Add(new LiveMapPlayer(name, Math.Round(at.Lv95.E, 1), Math.Round(at.Lv95.N, 1), Math.Round(at.Alt, 1),
                RideLabel(p.RideKindId), p.Bot));
        }
        return _mapPlayers;
    }

    private static readonly Dictionary<int, string> RideLabels = new();

    /// <summary>What a ride is called ("on foot", "Honda Africa Twin"), built once per kind: catalogue rides are numbers.</summary>
    private static string RideLabel(int kind)
    {
        if (RideLabels.TryGetValue(kind, out var label)) return label;
        var k = (Player.RideKind)kind;
        label = k == Player.RideKind.OnFoot ? "on foot" : Player.Rideable.Create(k)?.Label ?? k.ToString();
        return RideLabels[kind] = label;
    }

    /// <summary>The client that started this server from its menu, if any: the server goes when it does.</summary>
    private int? _parentPid;
    private double _sinceStopCheck;
    private double _sinceParentCheck;

    /// <summary>
    /// Reads "--stream-bandwidth &lt;MB/s&gt;", the per-client terrain streaming cap.
    /// <para>
    /// The 3 MB/s default is sized for a LAN. Over the internet it is 24 Mbit/s <i>per
    /// client</i>, which will saturate most home uplinks with two players on it, so a server
    /// exposed through Tailscale or a forwarded port usually wants this set.
    /// </para>
    /// </summary>
    private static double? ParseStreamBandwidth()
    {
        var args = OS.GetCmdlineUserArgs();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--stream-bandwidth"
                && double.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, inv, out double v)
                && v > 0)
                return v;
        return null;
    }

    /// <summary>"--generated off": no generated fill (a server does not read the client's settings file).</summary>
    private static bool GeneratedOff(string[] args)
    {
        int i = Array.IndexOf(args, "--generated");
        return i >= 0 && i + 1 < args.Length && args[i + 1] is "off" or "0" or "false";
    }

    private static int ParsePort()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--port" && int.TryParse(args[i + 1], out int p))
                return p;
        return NetworkManager.DefaultPort;
    }

    private double _sinceStatus;
    // one line per player every 5 s: ~6 ms per line on Windows, ~100 ms frames at 16 players (#221)
    private static readonly bool PlayerStatus = OS.GetCmdlineUserArgs().Contains("--player-status");

    private double _sinceClockSave;

    public override void _ExitTree()
    {
        HeapKeeper.NobodyWatching = null;
        World.WorldClock.Save();
        // the modes registered by this world go with it (#1268)
        Rounds.Clear();
    }

    public override void _Process(double delta)
    {
        // the hour, now and then, so a restart (or a crash) carries on near where the sky was
        if ((_sinceClockSave += delta) >= 60)
        {
            _sinceClockSave = 0;
            World.WorldClock.Save();
        }
        // hosted from a menu: its player left (#2679). A normal quit, so every system saves on its way out of the tree
        if ((_sinceStopCheck += delta) >= 0.1)
        {
            _sinceStopCheck = 0;
            if (HostedServer.StopAsked)
            {
                GD.Print("[server] the client that hosted this server asked it to stop; saving");
                GetTree().Quit(0);
                return;
            }
        }
        if (_parentPid is { } parent && (_sinceParentCheck += delta) >= 1)
        {
            _sinceParentCheck = 0;
            if (!HostedServer.Alive(parent))
            {
                GD.Print($"[server] the client that hosted this server (pid {parent}) is gone; stopping");
                GetTree().Quit(0);
                return;
            }
        }
        if (_players == null || !PlayerStatus) return;
        _sinceStatus += delta;
        if (_sinceStatus < 5) return;
        _sinceStatus = 0;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var child in _players.GetChildren())
            if (child is Player.FootPlayer p)
            {
                // the ground this server holds under them: what any server-side check would use
                var at = _origin!.ToWorld(p.Global);
                // under --frame earth the world's Y is the ENU frame's, not an altitude: the ground point's own altitude
                string ground = Ground is { } g && g.TryGetHeight(at, out float h)
                    ? $"ground {(_earth != null ? _origin.ToGlobal(new Vector3(at.X, h, at.Z)).Alt : h):F1} m" + (_earth == null && _chunks!.IsGenerated(_origin.TileAt(at)) ? " (generated)" : "")
                    : "ground not loaded";
                GD.Print($"[server] player {p.Name} at {p.Global}, {ground}");
            }
        ServerStats.Ran("player status", t0);
    }

    private void OnPeerConnected(long id)
    {
        GD.Print($"[server] peer {id} connected");
        _handshake?.PeerConnected(id);
    }

    /// <summary>The peer speaks this server's protocol (<see cref="Handshake"/>): its player, and the world's state.</summary>
    /// <summary>
    /// <c>--accounts off|optional|required</c> (default off) and <c>--nakama-url</c>, the account server players
    /// sign in to (#1123, docs/notes/net/accounts.md); null after saying what is wrong.
    /// </summary>
    private static (Net.Accounts.ServerAccounts Mode, string Url)? ParseAccounts()
    {
        string? arg = CmdArgs.Value("--accounts");
        if (arg != null && Net.Accounts.AccountRules.Parse(arg) == null)
        {
            GD.PushError($"[server] --accounts {arg}: use off, optional or required");
            return null;
        }
        var mode = Net.Accounts.AccountRules.Parse(arg) ?? Net.Accounts.ServerAccounts.Off;
        string url = Net.Accounts.AccountRules.NormalizeUrl(CmdArgs.Value("--nakama-url"));
        if (mode != Net.Accounts.ServerAccounts.Off && url.Length == 0)
        {
            GD.PushError($"[server] --accounts {arg} needs --nakama-url <the account server, e.g. http://127.0.0.1:7350>");
            return null;
        }
        return (mode, url);
    }

    private void OnPeerAccepted(long id)
    {
        GD.Print($"[server] peer {id} speaks protocol {Handshake.Protocol}");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // The rules first (#1380): the joining client's loading screen waits for them, and nothing
        // below is needed to read them. Still before Sleepers.WakeAt, which is sent further down on
        // the same ordered channel (net/arrival).
        _arrival?.SendTo(id);
        long rulesMs = clock.ElapsedMilliseconds;
        _registry?.Add(id);

        var node = _spawner!.Spawn(id);
        if (node is Node3D player)
            Ground!.AddAnchor(player, collision: false);   // a proxy: height queries only, no collision (#837)
        _interiors?.SendTableTo(id);
        _churchRadios?.SendTo(id);
        _cinemaBooths?.SendTo(id);
        _passengers?.SendTo(id);
        _occasions?.SendTo(id);
        _snow?.SendTo(id);
        _lifts?.SendTo(id);
        Farming.Herds.Instance?.SendTo(id);
        Occasions.UfoSightings.Instance?.SendTo(id);
        _placed?.SendTo(id);
        _birthdays?.SendTo(id);
        _trafficEndpoints?.SendTo(id);
        _farmStands?.SendTo(id);
        _sleepers?.SendTo(id);
        _adventure?.PeerJoined(id);
        _pallets?.SendTo(id);
        _cranes?.SendTo(id);
        _concerts?.SendTo(id);
        // the dormant slots woken anywhere (#689): a far one's car is not sent, its bay must be empty
        Vehicles.DormantVehicles.Instance?.SendTo(id);
        _structures?.SendTo(id);
        _br?.SendTo(id);
        _vs?.SendTo(id);
        _brCrates?.SendTo(id);
        _invites?.SendTo(id);
        _chat?.SendWorldTimeTo(id);
        _chat?.SendWorldSpeedTo(id);
        _chat?.SendSeaStateTo(id);
        _flights?.SendTo(id);
        _airTraffic?.SendTo(id);
        _airCalls?.SendTo(id);
        GD.Print($"[server] peer {id} accepted: rules sent at {rulesMs} ms, player spawned and state sent at {clock.ElapsedMilliseconds} ms");
    }

    private Airports.Flights.AirportFlights? _flights;
    private Airports.Traffic.AirTraffic? _airTraffic;
    private Airports.Ramp.AirCalls? _airCalls;

    private void OnPeerDisconnected(long id)
    {
        GD.Print($"[server] peer {id} disconnected");
        _handshake?.PeerLeft(id);
        _accountGate?.PeerLeft(id);
        // before the registry forgets its name and the body is freed: it lies down where it was (#644)
        _sleepers?.PeerLeft(id, _players!.GetNodeOrNull<Player.FootPlayer>(id.ToString()), _chat?.NameOfPeer(id) ?? "");
        _adventure?.PeerLeft(id);
        _ids?.Left(id);
        Adventure.Places.PlacesService.Instance?.PeerLeft(id);
        Adventure.Rewards.RewardService.Instance?.PeerLeft(id);
        Adventure.Navigation.AdventureTravel.Instance?.PeerLeft(id);
        // before the vehicles: a host's passengers go on in its vehicle, which it no longer simulates; and before the chat
        // forgets who was an admin: the vehicle may be one only an admin can conjure (#2677)
        _passengers?.PeerLeft(id);
        _chat?.ReportDisconnect(id);
        _birthdays?.PeerLeft(id);
        _br?.PeerLeft(id);
        _vs?.PeerLeft(id);
        _fight?.PeerLeft(id);
        _aura?.PeerLeft(id);
        _schwing?.PeerLeft(id);
        _invites?.PeerLeft(id);
        _parties?.PeerLeft(id);
        _cranes?.PeerLeft(id);
        _concerts?.PeerLeft(id);
        _vehicles?.ForgetOwner(id);
        _radios?.ForgetOwner(id);
        _dropped?.ForgetOwner(id);
        _interiors?.ForgetPeer(id);
        _streamer?.ForgetPeer(id);
        _interest?.ForgetPeer(id);
        _entityInterest?.ForgetPeer(id);
        _npcs?.PeerLeft(id);   // its race NPCs go to someone near them, or retire

        if (_players!.GetNodeOrNull<Node3D>(id.ToString()) is { } player)
        {
            Ground!.RemoveAnchor(player);
            player.QueueFree();
        }
    }

    /// <summary>
    /// The interest of an earth server (#1513, G2 C4): the ground's ellipsoidal height from the main earth world's loaded
    /// leaves (round every body, shadows included), else the pyramid on its disk (<see cref="World.GlobeData.Earth"/>);
    /// line of sight by <see cref="EarthSight.Clear"/>, heights above ground in LHN95 as <see cref="GlobalPos.Alt"/>.
    /// With no pyramid, sight is free (as a flat server with no horizon file).
    /// </summary>
    /// <summary>
    /// A fixture course's leaves under <c>--frame earth</c>, built here as every client builds its own copy (#1683,
    /// <c>FixtureLeaves</c>): nothing of the course crosses the wire.
    /// </summary>
    private static Terrain.Leaves.EarthLeaves FixtureLeaves(Terrain.Fixture.FixtureChunkSource course)
    {
        var built = Terrain.Fixture.FixtureLeaves.At(course);
        GD.Print($"[earth] fixture course {course.Course.Name} on {built.Leaves.Count} leaves");
        var leaves = Terrain.Leaves.EarthLeaves.Fixture(built.Leaves.Contains, built.Build);
        leaves.Log = s => GD.Print(s);
        return leaves;
    }

    private InterestService CreateEarthInterest(Terrain.Earth.EarthWorld earth)
    {
        // a fixture course is all the ground there is: the real pyramid's mountains round it would hide it from itself
        var pyramid = !earth.Leaves.IsFixture && World.Globe.DataSource is { Count: > 0 } source ? new PyramidGround(source) : null;
        GD.Print($"[interest] earth: line of sight over the leaves and {(pyramid != null ? $"the pyramid in {pyramid.Dir} ({pyramid.Count} tiles, level {pyramid.Level})" : "no pyramid")}");
        double? Ellipsoidal(EcefPos p) => earth.EllipsoidalHeightAt(p, out double h) ? h : pyramid?.HeightAt(p);
        var interest = InterestService.CreateServer(this, _players!, at =>
        {
            var g = at.Geodetic;
            return Ellipsoidal(at.Ecef) is { } h
                ? (float)GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(g with { H = h })).Alt : null;
        });
        if (pyramid != null) interest.Sight = (a, b) => EarthSight.Clear(a.Ecef, b.Ecef, Ellipsoidal);
        // on another body (#1852): a target's height above that body's ground
        interest.BodyGround = World.Bodies.ServerBodies.HeightUnder;
        return interest;
    }

    /// <summary>What a bot can walk into at an airport: the terminals (#2579), the airfield's masts, towers and fire stations (#2607).</summary>
    private Node AirportSolids(IWorldGround? ground, Terrain.Earth.EarthWorld? earth, WorldOrigin frame)
    {
        // a plain node: what stands under it keeps its place in the world when the origin moves
        var all = new Node { Name = "AirportSolids" };
        all.AddChild(new Airports.Terminal.AirportTerminals(ground, frame, BotsIn(frame), solidOnly: true, changed: earth != null ? earth.Redress : null));
        if (earth != null) all.AddChild(new Airports.Airfield.AirfieldLook(ground, frame, earth.Leaves.HeightsOf, earth.Leaves.Changes, BotsIn(frame), solidOnly: true));
        return all;
    }

    /// <summary>Adds where the bots of one of this server's frames are, in that frame (#2579, #2607: what an airport is solid round).</summary>
    private Action<List<Vector3>> BotsIn(WorldOrigin frame) => eyes =>
    {
        if (Bots.BotDirector.Instance is not { } bots) return;
        foreach (var b in bots.All) if (b.Body.Origin == frame) eyes.Add(b.Body.GlobalPosition);
    };

    /// <summary>
    /// Whether a place (LV95 notation) stands on the region's own data, not the generated fill: a real leaf under
    /// <c>--frame earth</c> (#1684), else a real LV95 tile.
    /// </summary>
    private bool InRegion(double e, double n) => _earth != null
        ? _earth.Leaves.InRegion(GlobalPos.FromLv95(e, n, 0).ToEcef())
        : _chunks != null && _chunks.AvailableTiles.Contains(Terrain.Format.TileId.FromLv95(e, n));

    /// <summary>The merged place index served in place of the chunk folder's file (#2236); null when the file is the whole index.</summary>
    private byte[]? _placesOverride;

    /// <summary>
    /// Reads places.json from the chunk directory, with the places of every other region published beside the leaves
    /// (#2236: London's, so /city london works and every client's search lists it). Absent is not fatal — chat still
    /// works, only /city and /tpall report that the index was never built.
    /// </summary>
    private PlaceIndex? LoadPlaces()
    {
        var index = PlaceIndex.Gather(TerrainPaths.FindChunkDir(), TerrainPaths.FindRegionDirs(), out int added,
            (path, e) => GD.PushWarning($"[server] {path} could not be read: {e.Message}"));
        if (index is null)
        {
            GD.PushWarning($"[server] {PlaceIndex.FileName} not found; /city and /tpall disabled");
            return null;
        }

        if (added > 0) _placesOverride = System.Text.Encoding.UTF8.GetBytes(index.ToJson());
        GD.Print($"[server] {index.Places.Count} places available to /city{(added > 0 ? $" ({added} from the other regions beside the leaves)" : "")}");
        return index;
    }

    /// <summary>The parked cars on the graded town paving (#2673): under the earth frame, the leaves' grade; null in the flat world.</summary>
    private Func<GlobalPos, (float Ground, float Lift)?>? PavingLift() =>
        GameSettings.Current.Frame == WorldFrame.Earth ? place => _earth?.PavingAt(place) : null;

    /// <summary>
    /// What the town paving's grade (#2673) moved the ground under a place, for the saves made before it; null in the flat
    /// world and with <c>--nopavinggrade</c>, so a save loaded there is neither moved nor marked graded.
    /// </summary>
    private Func<GlobalPos, float?>? PavingLiftOfPlace() =>
        GameSettings.Current.Frame == WorldFrame.Earth && !Terrain.Leaves.LeafCollision.NoPavingGrade ? place =>
            (place.Body == BodyId.Earth ? _earth?.PavingLiftAt(place) : null) : null;
}
