using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The three clocks stay three (#579). A raw wall-clock read in gameplay code is how environment
/// time, simulation speed and real time rot back into one: it looks harmless, it is invisible at 1x
/// speed, and it only shows up as "the sun did not slow down" long after the commit that did it.
///
/// <para>
/// So every <c>Time.GetTicksMsec</c>, <c>Time.GetTicksUsec</c>, <c>Time.GetUnixTimeFromSystem</c>,
/// <c>ClockSync.ServerNow</c> / <c>ServerUnixNow</c> (the server's real clock, #867),
/// <c>DateTime(Offset).Now/UtcNow</c> and <c>Environment.TickCount</c> under <c>src/</c> must be listed
/// below with a reason, and new
/// code has to justify itself here or use <c>Core.RealClock</c>, <c>Core.GameClock</c>,
/// <c>Net.ClockSync.SimNow</c> or <c>World.WorldClock</c>. Pure file-system logic, no Godot — see
/// docs/notes/core/three-clocks.md.
/// </para>
/// </summary>
public class ClockDisciplineTests
{
    private static readonly string[] WallClock =
    {
        "Time.GetTicksMsec", "Time.GetTicksUsec", "Time.GetUnixTimeFromSystem",
        // the server's real clock (#867): battle royale, the traffic lights and the lifts all ran on it
        // and ignored /speed. Simulated time is ClockSync.SimNow; SimClock.SimAt(ServerNow) is fine.
        "ClockSync.ServerNow", "ClockSync.ServerUnixNow",
        "DateTime.Now", "DateTime.UtcNow", "DateTimeOffset.Now", "DateTimeOffset.UtcNow", "Environment.TickCount",
    };

    /// <summary>Turning the server's clock into simulated time is what it is for, not a wall-clock read.</summary>
    private static readonly System.Text.RegularExpressions.Regex ToSimulated =
        new(@"SimAt\((Net\.)?ClockSync\.ServerNow\)", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex LineComment =
        new(@"//.*$", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>
    /// A file's code: line comments out (a doc comment naming <c>ServerNow</c> is not a read), and the
    /// conversions to simulated time out.
    /// </summary>
    private static string Source(string text) => ToSimulated.Replace(LineComment.Replace(text, ""), "SimAt()");

    /// <summary>
    /// Why each file is allowed to read the wall clock directly. Four kinds of reason appear:
    /// <b>clock</b> (it is the clock, or the fallback under it), <b>plumbing</b> (network liveness,
    /// rate limits, hardware, worker threads, file names — none of which bend with the world),
    /// <b>presentation</b> (an animation phase, a UI timeout, or music, which plays in real time: the
    /// player is not slowed even when their character is) and <b>calendar</b> (the real date on
    /// purpose: the season, the occasions, a restock a real day long).
    /// </summary>
    private static readonly Dictionary<string, string> Allowed = new()
    {
        ["src/Adventure/Alcohol/Bac.cs"] = "clock: blood alcohol runs on real time, so a player who logs off drunk comes back sober (#1271); pure, linked into tier 0",
        // ---- the clocks themselves ----
        ["src/Terrain/CubeHarness.cs"] = "clock: a performance harness (#1443 G1) measures real frame times, not game time",
        ["src/Core/RealClock.cs"] = "clock: it is the wall clock",
        ["src/Items/Likes.cs"] = "calendar: a like's limits are per real Swiss day (#3291), the server's date",
        ["src/ShootingRange/RangeSession.cs"] = "calendar: how long a gun was away from a range is real time, game closed and a clock set back included (UTC unix seconds, #2498)",
        ["src/Core/GameClock.cs"] = "clock: Pace holds the frames to real time while the world loads",
        ["src/Airports/Flights/AirportFlights.cs"] = "clock: real flights at their real times, one instant for every peer; the game clock is a setting (#2581)",
        ["src/Net/ClockSync.cs"] = "clock: LocalNow's fallback off --fixed-fps, and the server's Unix offset",
        ["src/Core/DebugMenu.cs"] = "clock: a speed change is scheduled at a server instant (SimClock.Schedule)",
        ["src/Core/SkyClock.cs"] = "calendar: with no world's clock (a tool, a test) the sky's moment is the real sky now; in a world it is WorldClock.Sky, the server's clocks (#1850)",
        ["src/Npc/Talk/TalkEngine.cs"] = "calendar: a news item expires at a UTC instant the news server states, so the default of TalkHost.UtcNow is the real date (a test passes its own); pure, linked into tier 0 (#2345)",
        ["src/Phone/PhoneController.cs"] = "calendar: the phone's lock screen shows today's date, as a phone does",
        ["src/Ui/Skins/MenuSkin.cs"] = "calendar: Auto picks the day or the night menu skin by the player's own clock on the title screen (#1135)",
        ["src/World/WorldClock.cs"] = "clock: Hour reads the sky at a server instant, through SimClock",
        ["src/Net/ChatManager.cs"] = "clock: /speed is scheduled at a server instant; plumbing: the rate limit on asking the server for player names",

        // ---- plumbing: real whatever the world is doing ----
        ["src/Net/Handshake.cs"] = "plumbing: the protocol handshake times out in real time",
        ["src/Net/Accounts/AccountGate.cs"] = "plumbing: the account step times out in real time, as the handshake before it (#1123)",
        ["src/Net/AdminApi.cs"] = "plumbing: the dashboard's admin token is trusted for a minute of real time (#1211); no Godot, so no RealClock",
        ["src/Net/Accounts/Account.cs"] = "plumbing: a Nakama session token runs out at a Unix time (#1123)",
        ["src/Net/ServerStats.cs"] = "plumbing: the stats sampling window",
        ["src/Airports/Rental/World/RentalDesks.cs"] = "calendar: a rental not driven for a real day ends, also over a server restart (#2935)",
        ["src/Airports/Traffic/AirTrafficBusy.cs"] = "clock: the measuring run schedules a speed change at a server instant (SimClock.Schedule, #2645)",
        ["src/Airports/Ramp/World/AirRampShots.cs"] = "plumbing: the picture run tells its log where it is every 30 real seconds (#2606)",
        ["src/Airports/Traffic/AirTrafficShots.cs"] = "plumbing: the picture run tells its log where it is every 30 real seconds (#2606)",
        ["src/Net/TrafficNetProto.cs"] = "plumbing: a measurement prototype (#2062) that times the replication itself, its states and the client's interpolation, on the server's real clock against the network's delay",
        ["src/Net/Swarm.cs"] = "plumbing: a load tool that measures frame times, so it wants the engine's own delta",
        ["src/Net/StatusFile.cs"] = "plumbing: Unix stamps a web page compares with its own clock",
        ["src/Net/LiveMapFile.cs"] = "plumbing: Unix stamps the live map page compares with its own clock",
        ["src/Core/HeapKeeper.cs"] = "plumbing: the .NET allocation rate per real second decides when loading went quiet (#2334)",
        ["src/Core/MemTrace.cs"] = "plumbing: the process's memory once a real second (#2334)",
        ["src/Core/SteeringWheel.Force.cs"] = "plumbing: force feedback goes to hardware on the wall clock",
        ["src/Items/RadioSpeaker.cs"] = "plumbing: the backoff before retrying a failed network stream, and where the CD should be playing now",
        ["src/Occasions/OccasionHunt.cs"] = "plumbing: a probe's wall-clock timeout on a tile load (#522)",
        ["src/Interiors/InteriorManager.cs"] = "plumbing: the re-ask interval on a door request that got no answer",
        ["src/Interiors/FloorPicker.cs"] = "plumbing: the guard against the click that opened the picker also choosing in it",
        ["src/Build/BuildTool.cs"] = "plumbing: the repeat rate of a held place key, which is input, not simulation",
        ["src/BattleRoyale/BrManager.cs"] = "plumbing: the flare and ping rate limits on what a client may ask for (#855)",
        ["src/Net/Invites/InviteService.cs"] = "plumbing: an invite expires in real time, whatever the world's speed",
        ["src/Net/ServerQuery.cs"] = "plumbing: server-list ping times",
        ["src/Net/QueryResponder.cs"] = "plumbing: the per-second rate limit on query answers",
        ["src/Net/LanDiscovery.cs"] = "plumbing: the LAN broadcast cadence and expiry",
        ["src/Net/ChunkStreamer.cs"] = "plumbing: chunk request timeouts",
        ["src/Net/ServerBook.cs"] = "plumbing: when a saved server was last played",
        ["src/Adventure/Story/StoryService.cs"] = "calendar: a story step's start and its time limit are stamped in the quests section's Unix seconds, like a quest's start and done dates (#2445)",
        ["src/Adventure/AdventureService.cs"] = "calendar: a quest's start and done dates, and a player's first and last visit, are real dates saved with its progress (#1223)",
        ["src/Adventure/Rewards/RewardService.cs"] = "presentation: seals' windows, a guide's legs and a trial's time are judged on the shared clock the player's client shows them on (#1227); calendar: a Luxurious chest's edition is the real year",
        ["src/Adventure/Errands/ErrandService.cs"] = "calendar: the Swiss day of the daily Postkarten, and so what a card is, is the real Europe/Zurich date (#1267)",
        ["src/Adventure/Together/TogetherService.Pots.cs"] = "presentation: the raclette cheese bubbles on the shared clock the server stamps the pot with; the scrape window is judged on it (#1266)",
        ["src/Adventure/Together/TogetherService.Progress.cs"] = "calendar: the day and the ISO week of the punch card and the weekly chest are real dates, Europe/Zurich (#1266)",
        ["src/Adventure/Rewards/GuideNode.cs"] = "presentation: a guide's leg is played from its start on the shared clock the server stamped it with (#1227)",
        ["src/Adventure/Rewards/TrialRunner.cs"] = "presentation: a trial's ghost and its 4 Hz samples run on the shared clock the server times the trial on (#1227)",
        ["src/Adventure/Rewards/RewardHud.cs"] = "presentation: a trial's clock on the HUD counts from the server's start stamp (#1227); calendar: the detector skips the Luxurious chests of this real year's edition already opened",
        ["src/Adventure/Rewards/RewardWorld.cs"] = "calendar: which Luxurious edition this player sees is the real year's (#1227)",
        ["src/Adventure/Versteckis/VersteckisManager.Round.cs"] = "calendar: the francs count for five Versteckis games a real UTC day, kept in the player's progress (#1268)",
        ["src/Adventure/Places/PlacesProgress.cs"] = "calendar: a stamp's day is the real date the place was found, saved with the Atlas (#1224)",
        ["src/Adventure/Navigation/AdventureTravel.cs"] = "calendar: a trip's time and a pin's are saved with the progress (the 10 s rule across a reconnect), and the travelcards' price changes on the December timetable date (#1226)",
        ["src/Vehicles/VehicleState.cs"] = "plumbing: SpawnedAt is a Unix stamp that outlives the server on disk (#452)",
        ["src/Bots/BotDirector.cs"] = "plumbing: a random seed",
        ["src/Playtest/PlaytestDirector.cs"] = "plumbing: the live listener's poll liveness, and a ledger entry's date",
        ["src/Playtest/Recording/PlaytestRecorder.cs"] = "plumbing: a session folder's date stamp",
        ["src/Core/PerfRecorder.cs"] = "plumbing: a perf log's file name and header date",
        ["src/Core/StallWatch.cs"] = "plumbing: the real time between two frames, the phases of a main-thread stall (#2137)",
        ["src/Core/ChatUi.cs"] = "plumbing: a chat line's optional HH:mm timestamp is the reader's local time of day",
        ["src/Gpx/GpxSession.cs"] = "plumbing: a recorded track's file name",
        ["src/Items/PhotoStore.cs"] = "plumbing: when a photo was taken, as metadata",
        ["src/Movie/MovieStudio.cs"] = "plumbing: an export's file name",
        ["src/Movie/ReplayRecorder.cs"] = "plumbing: a recording's name",
        ["src/Movie/SessionSpool.cs"] = "plumbing: a sound file's name",
        ["src/Movie/SoundImport.cs"] = "plumbing: an imported sound file's name",

        // ---- presentation: the player is not slowed even when their character is ----
        // music plays in real time, so a CD's position, its beat and everything dancing to it do too
        ["src/Items/RadioManager.cs"] = "presentation: a radio's CD position is server real time, as its audio plays",
        // an aura battle (#907) is a rhythm game two peers play on one beat: a player's press keeps the player's time
        ["src/Combat/AuraManager.cs"] = "presentation: an aura battle's beat, its downbeats and every press graded on them, shared by both battlers",
        ["src/Combat/AuraHud.cs"] = "presentation: the aura battle's beat ring and countdown, on the battle's shared beat",
        ["src/Player/PlayerAura.cs"] = "presentation: which move of the combo the shared beat is on, and the Griddy's beat",
        ["src/Combat/AuraManager.Bots.cs"] = "presentation: a bot battler's laugh on the aura battle's shared beat (#914)",
        ["src/Combat/AuraManager.Music.cs"] = "presentation: a radio's CD position, which an aura battle takes its beat from (#914)",
        // the stone put (#1269 part 3): the stamps of its presses are server time, checked against the arrival like an aura battle's
        ["src/Occasions/Festivals/SteinGame.cs"] = "presentation: the lift meter and the run-up drum, on the attempt's server time, and the stamps of the presses",
        ["src/Occasions/Festivals/SteinService.cs"] = "plumbing: the attempt's start and the arrival of its stamps are server time, as an aura battle's are",
        ["src/Combat/AuraWatchHud.cs"] = "presentation: the move a watched aura battle is on, on its shared beat (#914)",
        ["src/Items/RadioBody.cs"] = "presentation: a placed radio's CD position and groove",
        ["src/Concert/ConcertService.Songs.cs"] = "presentation: /concert song reads where the setlist is on the shared clock the music plays to",
        ["src/Concert/ConcertService.NewSongs.cs"] = "presentation: a new song joins the setlist where it is on the shared clock the music plays to",
        ["src/Concert/ConcertMotion.cs"] = "plumbing: when to ask the server again for a file that did not come, and which one was used last",
        ["src/Concert/ConcertService.Motion.cs"] = "presentation: /concert track reads which song the setlist is on, on the shared clock the music plays to",
        ["src/Concert/ConcertService.cs"] = "presentation: an operator's cue is stamped with the shared clock, so every peer's light show keeps the same beat",
        ["src/Occasions/Festivals/Fahnen/FahnenGame.cs"] = "presentation: the flag swinger's figures are judged against a drum that plays on the shared clock in real time, like the pogo's beat",
        ["src/Occasions/Festivals/MontreuxJazz/JazzGame.cs"] = "presentation: the call's closing ring and the stamp of a clap are on the show's shared real clock (the light desk's, not the simulated one /speed scales), like the pogo's beat",
        ["src/Occasions/Festivals/FestivalService.MontreuxJazz.cs"] = "clock: the set, its songs, the call and a clap's stamp are on the shared real clock the light desk plays the show on (beat = seconds x BPM / 60), not the simulated one /speed scales",
        ["src/Playtest/Scenarios/Adventure3Scenarios.cs"] = "plumbing: the Montreux Jazz scenario's stand-in claps on the show's shared real clock, as the games' server does",
        ["src/Occasions/Festivals/Chalanda/ChalandaGame.cs"] = "presentation: the march drum and the HUD's closing ring are on the shared server clock, and a press is stamped with it, like the pogo's beat",
        ["src/Occasions/Festivals/FestivalService.Chalanda.cs"] = "clock: the march beat is the server's real clock (120 BPM), a ring's stamp is graded against it and checked for plausibility, not the simulated clock /speed scales",
        ["src/Occasions/Festivals/FestivalService.Fahnen.cs"] = "clock: a routine's start, its stamps and its settlement are on the server's real clock (the drum's beat, 96 BPM), not the simulated one /speed scales",
        ["src/Concert/PogoQte.cs"] = "presentation: the pogo QTE judges a press against the beat of the music as heard, which plays on the shared clock in real time",
        ["src/Concert/ScreenFxShots.cs"] = "presentation: the picture probe starts a song at a moment of the shared clock the show plays it on",
        ["src/Concert/ConcertRecorder.cs"] = "plumbing: a recording's name",
        ["src/Concert/ConcertBeatDebug.cs"] = "presentation: the beat debug window scrolls its own history in real time",
        ["src/Concert/Mvr/Mdns.cs"] = "plumbing: mDNS answers at most once a second, real time on its receive thread",
        ["src/Concert/Mvr/MvrXchangeStation.cs"] = "plumbing: an MVR-xchange station retries a silent peer after 30 s of real time, on a socket task",
        ["src/Concert/ConcertPerformers.cs"] = "presentation: the lead's glances at a stage guest and the band's slow roam run on the shared show clock, the same on every peer",
        ["src/Concert/ConcertPerformers.Lead.cs"] = "presentation: between songs the lead walks on the shared show clock, the same on every peer",
        ["src/Concert/ConcertRig.cs"] ="presentation: a concert's light show runs in real time with the music it lights, the same frame on every peer",
        ["src/Items/RadioTap.cs"] = "presentation: the tap on a playing CD's samples",
        ["src/Items/BeatField.cs"] = "presentation: the beat of the music nearby",
        ["src/Items/HeldItemVisual.cs"] = "presentation: a held radio's sparkles on the beat",
        ["src/Interiors/ChurchRadios.cs"] = "presentation: a church's CD position, as its audio plays",
        ["src/Interiors/ChurchStage.cs"] = "presentation: the stage lights on the church's music",
        ["src/Player/FootPlayer.Face.cs"] = "presentation: the face on the beat",
        ["src/Player/FootPlayer.Back.cs"] = "presentation: the backpack radio's sparkles on the beat",
        ["src/Audio/Live/WebRadioSpeaker.cs"] = "presentation: where a live stream should be playing now",
        ["src/Audio/Live/StationTap.cs"] = "presentation: the tap on a live stream's samples",
        ["src/Interiors/CinemaBooths.cs"] = "presentation: which cat slide the cinema screens show now, on the shared clock (#1250)",
        ["src/Interiors/CinemaBooths.Video.cs"] = "presentation: a hall's video starts (T0) and plays on the shared clock, so every peer shows the same frame (#1298)",
        ["src/Interiors/CinemaBooths.Showings.cs"] = "presentation: a showing hall's film loops on the shared clock, the same frame on every peer (#1298)",
        ["src/Interiors/CinemaBooths.Live.cs"] = "presentation: a live share's frames and sound stamped with the hall's moment on the shared clock (#1298)",
        ["src/Interiors/CinemaBooths.Relay.cs"] = "presentation: the server's copy of a hall's video, sent ahead of the hall's moment on the shared clock (#1298)",
        ["src/Interiors/CinemaVideoSpeaker.cs"] = "presentation: the sample of a hall's video due now, on the shared clock (#1298)",
        ["src/Interiors/CinemaVideoShot.cs"] = "presentation: a shot's video plays on the clock as in a hall (#1298)",
        ["src/Audio/Tracker/TrackerSpeaker.cs"] = "presentation: where a venue's tracker playlist should be playing now, on the shared clock (#1244)",
        ["src/Interiors/Patrons/VenuePatrons.cs"] = "presentation: which venue guests sit where and how they move, the same on every client from the shared clock; the game hour through WorldClock.HourAt (#1244)",
        ["src/Interiors/VenueTerraces.cs"] = "presentation: --terracelog prints whether a terrace's guests are out at this moment of the shared clock (#1244)",
        ["src/Audio/Ambience.cs"] = "presentation: church bells strike on the machine's local hour (docs/notes/audio/audio.md)",
        ["src/Audio/Cd/CdLibrary.cs"] = "presentation: the library's burn progress readout",
        ["src/Audio/Surfaces.cs"] = "presentation: footstep surface sampling",
        ["src/Avatar/HumanMeshBuilder.Clothing.cs"] = "presentation: cloth sway phase",
        ["src/BattleRoyale/BrCrates.cs"] = "presentation: the crate light's pulse",
        ["src/BattleRoyale/BrHud.cs"] = "presentation: the ping bob and the zone edge's pulse",
        ["src/BattleRoyale/BrManager.Client.cs"] = "presentation: how long a kill-feed line stays up",
        ["src/BattleRoyale/BrManager.Recall.cs"] = "presentation: a recall's feed line",
        ["src/BattleRoyale/BrManager.Sounds.cs"] = "presentation: the cadence of the zone warning sounds",
        ["src/BattleRoyale/BrPlane.cs"] = "presentation: the plane's idle bank wobble",
        ["src/Items/CatalogueUi.cs"] = "presentation: panel timeouts and the arm-to-clear guard",
        ["src/Items/DroppedItems.cs"] = "presentation: the float animation on a dropped item",
        ["src/Items/Fishing/FishingRod.cs"] = "presentation: the hooked fish's wander, drawn not simulated",
        ["src/Items/Fishing/FishingVisuals.cs"] = "presentation: float and line animation",
        ["src/Items/InventoryUi.cs"] = "presentation: panel timeouts and the drag halo's pulse",
        ["src/Items/ItemController.cs"] = "presentation: the held item's idle breath sway",
        ["src/Trailer/Actor.cs"] = "presentation: a film actor's held radio starts its CD on the server's real clock, as a player's does (RadioUi)",
        ["src/Items/RadioUi.cs"] = "presentation: how long a status line stays on the radio's display, and a CD's start on the server's real clock",
        ["src/Items/RadioUi.Layout.cs"] = "presentation: the song's elapsed time on the panel, from the server's real clock as its start is",
        ["src/Items/SmartBinocularsHud.cs"] = "presentation: the HUD's sweep",
        ["src/Items/ThrowAim.cs"] = "presentation: the charge hum's pitch and the full-power flash",
        ["src/Loot/VendingUi.cs"] = "presentation: how long a message stays on the machine's LCD",
        ["src/Player/FootPlayer.cs"] = "presentation and plumbing: net state timestamps and interpolation, the emote blend, the dance crowd poll and the dance on the music's beat, camera shake",
        ["src/Player/PlayerFight.cs"] = "presentation: the camera shake's phase",
        ["src/Player/PlayerFeel.cs"] = "presentation: the chime bank stepping up when chimes come close together",
        ["src/World/Traffic.cs"] = "presentation: a car's age in the debug readout",

        // ---- calendar: the real date, on purpose ----
        ["src/World/Satellites.cs"] = "plumbing: the satellites' elements are fetched again once they are a real day old: the age of a file on disk, not anything in the game (#1444)",
        ["src/Core/Calendar.cs"] = "calendar: the one reader of today's date for the occasions, the farm, the birds, fishing, shops and tonight's concert; --date or a film's date pins it (#924)",
        ["src/Trainer/FtpWatch.cs"] = "calendar: the real date stamped on a detected FTP in rider.json (#902)",
        ["src/Occasions/OccasionAmbience.cs"] = "calendar: an occasion's ambience follows the real date",
        ["src/Loot/LootService.cs"] = "calendar: a building restocks once a real day (LootTables.RestockSeconds)",
        ["src/Loot/ShopService.cs"] = "calendar: a shop restocks once a real day",
    };

    /// <summary>The repo root, found by walking up to the directory holding project.godot.</summary>
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    /// <summary>
    /// A probe or check is a test harness, not gameplay, and the quick tier's rule is the opposite
    /// one: wait for threaded work on the wall clock, because threads do not speed up under
    /// <c>--fixed-fps</c> (docs/notes/general/fast-checks.md). They are exempt by name.
    /// </summary>
    // a check or a probe, or one of its partial files (MoonSitesCheck.Trailer.cs is MoonSitesCheck's, #1920): by the class's name
    private static bool IsHarness(string relative)
    {
        string name = Path.GetFileName(relative);
        int dot = name.IndexOf('.');
        string type = dot > 0 ? name[..dot] : name;
        return type.EndsWith("Probe", StringComparison.Ordinal) || type.EndsWith("Check", StringComparison.Ordinal);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void Every_wall_clock_read_in_gameplay_code_has_a_stated_reason()
    {
        var offenders = new List<string>();
        var files = GameSources.Files;
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            string relative = file.Path;
            if (IsHarness(relative) || Allowed.ContainsKey(relative)) continue;
            if (!WallClock.Any(c => file.Text.Contains(c, StringComparison.Ordinal))) continue;   // not even in a comment
            string text = Source(file.Text);
            foreach (string call in WallClock)
                if (text.Contains(call, StringComparison.Ordinal))
                {
                    offenders.Add($"{relative}: {call}");
                    break;
                }
        }

        Assert.True(offenders.Count == 0,
            "These files read the wall clock without saying why.\n"
            + "Pick the clock the thing belongs to — World.WorldClock (environment), Core.SimClock or\n"
            + "Core.GameClock (simulation), Core.RealClock (real) — or add the file to\n"
            + "ClockDisciplineTests.Allowed with a reason. See docs/notes/core/three-clocks.md.\n  "
            + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// The allow-list is a list of exceptions, so a stale entry is as bad as a missing one: it
    /// would quietly permit a future wall-clock read in a file that had stopped needing one.
    /// </summary>
    [Trait("Reads", "Repo")]
    [Fact]
    public void The_allow_list_has_no_stale_entries()
    {
        string root = Root();
        var stale = new List<string>();

        foreach (var (relative, reason) in Allowed)
        {
            string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                stale.Add($"{relative}: no such file (renamed or deleted?)");
                continue;
            }
            string text = Source(File.ReadAllText(path));
            if (!WallClock.Any(c => text.Contains(c, StringComparison.Ordinal)))
                stale.Add($"{relative}: no longer reads the wall clock — drop the entry (\"{reason}\")");
        }

        Assert.True(stale.Count == 0, "Stale ClockDisciplineTests.Allowed entries:\n  " + string.Join("\n  ", stale));
    }

    /// <summary>Every reason says which of the three kinds it is, so the list stays readable.</summary>
    [Fact]
    public void Every_reason_names_its_kind()
    {
        var bad = Allowed.Where(e => !e.Value.StartsWith("clock:", StringComparison.Ordinal)
                                  && !e.Value.StartsWith("plumbing:", StringComparison.Ordinal)
                                  && !e.Value.StartsWith("presentation", StringComparison.Ordinal)
                                  && !e.Value.StartsWith("calendar:", StringComparison.Ordinal))
                         .Select(e => $"{e.Key}: \"{e.Value}\"").ToList();
        Assert.True(bad.Count == 0,
            "A reason must start with \"clock:\", \"plumbing:\", \"presentation\" or \"calendar:\":\n  " + string.Join("\n  ", bad));
    }
}
