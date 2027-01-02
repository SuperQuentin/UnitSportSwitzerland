using Godot;

namespace UnitSport.Net;

/// <summary>
/// The version check on connect, at <c>World/Handshake</c> on the server and every client. A
/// client says which wire <see cref="Protocol"/> it speaks before anything else; the server
/// answers <c>Welcome</c> and only then spawns its player and sends it the world, or refuses it.
///
/// <para>
/// Godot numbers a node's RPCs by their names, so an RPC added to any node shifts the others and
/// two versions of the game call each other's methods by mistake. This node's three RPCs
/// (<c>Hello</c>, <c>Refuse</c>, <c>Welcome</c>) must therefore never change, whatever else does:
/// they are how two versions find out they differ. A client older than the check never says hello
/// and is kicked through <see cref="ChatManager.KickPeer"/>, whose message every version shows; a
/// server older than the check never welcomes, and the client leaves with a message.
/// </para>
/// </summary>
public partial class Handshake : Node
{
    public const string NodeName = "Handshake";

    /// <summary>
    /// Bumped by every change to what goes over the wire that an older peer would misread.
    /// 1: everything before the check. 2: positions in LV95, not world space (#185).
    /// 3: one packed NetPose array replaces the replicated BodyPose and TrainPose (#221).
    /// 4: built structures, World/Structures (#274).
    /// 5: gadgets as placed kinds 5-10, with a zipline/ladder payload (#275).
    /// 6: Battle Royale prefabs: Structures.AddPieces, match-owned gadgets (#276).
    /// 7: campfire and field workbench as placed kinds 3-4, the server-set lighting time (#272).
    /// 8: shops and PAUSA vending machines: ShopService buy/sell/vend, card payment (#273).
    /// 9: structures sent by distance, PlacedObjects AskBurn/Burnt, hang and climb pose kinds (#359).
    /// 10: World/ChurchRadios (Ask*/Set), CdInfo's source, MusicStyle.RatDance (#370).
    /// 11: ChatManager.WorldTime carries the world clock (hour0, epoch, day length); ClockSync.Pong
    /// the server's Unix offset (#452).
    /// 12: BattleRoyale RequestPing/Pinged, BrEntrant.Party (#469).
    /// 13: BattleRoyale ReportDowned/RequestRevive/Revived/OutNow/DownNews, BrEntrant.Downed (#475).
    /// 14: item events Horn/Fondue/Smoke, items Alphorn/FonduePot/SmokeCanister (#478).
    /// 15: BattleRoyale RequestRecall/Recalled/RecallNews, BrState.RecallPoints, ItemId.Dogtag (#480).
    /// 16: FootPlayer.NetPose may carry a VR player's two hands after the pose (14 or 17 floats, #439).
    /// 17: item events FishCast/FishEnd, items FishingRod..RoundGoby 194-222 (#493).
    /// 18: the world clock on the wire is (Env0, EnvEpoch, HourShift, MinutesPerDay), EnvEpoch in simulated seconds (#579).
    /// 19: World/Pallets (AskTake/AskDrop/Took/Dropped/Snapshot), RideKind.Forklift and the load in its pose (#583).
    /// 20: RideKind.Excavator and its arm in the pose (#611).
    /// 21: RideKind.WheelLoader, its frame, arm and bucket in the pose (#612).
    /// 22: RideKind.MiniExcavator, its blade in the pose's bucket float (#614).
    /// 23: RideKind.CompactRoller, its bend and its vibration in the pose (#614).
    /// 24: RideKind.Telehandler, its wheels, steering mode and boom in the pose (#614).
    /// 25: RideKind.WheelLoaderForks; the telehandler's and the fork loader's pallet in their pose's lift float (#615).
    /// 26: World/Sleepers (Challenge/Prove, Snapshot/Add/Remove, WakeAt) (#644).
    /// 27: ChatManager HandOver/HandedOver/ReceiveInventory, /transfer (#649).
    /// 28: the wheel loader's bucket carries a pallet, in its pose's lift float as the fork loader's (#615).
    /// 29: the site tipper (104) and mixer (105); a mixer's pose has -1 for its rpm with the engine off (#613).
    /// 30: RideKind.MiniDumper, its skip in the pose and the parked flags (#614).
    /// 31: a pallet in a tipper's body or a mini dumper's skip (#615): in their pose and parked flags,
    /// VehicleBody.BedLoad replicated, PalletService's AskBed / Bedded / BedLoaded.
    /// 32: farming (#494): FarmField Subscribe/Work/Cells, AssetKind.Fields 14, FarmStands and FarmSales
    /// nodes and RPCs, PassengerService auger offers, ShopService.RequestDeliver's door, PlacedKind.FarmStand
    /// 11, ShopType.FarmCoop 12, items 300-340, HeavyCatalog 102-103, TrailerCatalog 6-9 and the boat
    /// trailers it builds on (#463).
    /// 33: World/Arrival (Rules: the server's spawn point and teleport rule) (#799).
    /// 34: World/Cranes (AskOperate, Send, AskRelease; Operated, Posed, Released, Carry, Snapshot) (#618).
    /// 35: bots (#837): NPC spawn data carries a driver kind and a name, BrEntrant.Bot/BotKills, BrState.Bots.
    /// 36: seated on a stadium stand (#885): FootPlayer.PoseKind 6 (PoseSit), Anim.X the feet's drop, BodyPose the hip.
    /// </summary>
    /// 37: World/Concerts (AskHost, AskCue, Frame on channel 4; State, Framed) (#885).
    /// 38: an interior plan's entrance may be raised (EntrancePlan.Level, #827): an old peer would put its doorway on the ground floor.
    /// 39: ski slopes (#887): AssetKind.Pistes, World/Snow (weather and slope wear).
    /// 40: ski lifts part 2 (#915): AssetKind.Ropeways 16, FootPlayer LiftLine/LiftCarrier replicated.
    /// 41: the snowboard (#922): RideKind.Snowboard 202, its stance and switch in FootPlayer.TuningBits.
    /// 42: World/Concerts AskRig and RigSet: an imported MVR rig on a hosted set, gzipped (#941).
    /// 43: World/Concerts SongState: a venue's setlist moved by hand, /concert song (#994).
    /// 44: World/TrafficGenerators (AskSet, AskRemove; Set, Remove, Snapshot) (#971).
    /// 45: World/Arrival Rules carries the server's world, a test world picked in the menus (#999).
    /// 46: name tags (#1136): FootPlayer.DeviceKind replicated, World/Chat ReceiveTagNames (sorts after NotifyKicked).
    /// 47: the e-bike (#1159): RideKind.EBike 203 and its low-frame EBikeOpen 204, catalogue bicycles.
    /// 48: a CD's voice and music stems over AssetKind.Cd (TileId.N 1 and 2), the radios' and the concert's voice/music mix (#1153).
    /// 49: World/Accounts (Ask, Present, Welcome, Refuse): the account step after this check (#1123).
    /// 50: World/Adventure (#1223: RequestStart/Abandon/Track/Deliver; SectionSync, QuestNote, Granted, DeliverOk, Refused, Unsaved), World/Bank Credited.
    /// 51: World/Adventure/Places (#1224: RequestInteract; Stamped, Synced, FogFull, FogDelta), AssetKind.AtlasFacts 18.
    /// 52: World/CinemaBooths (#1238: AskSet; Set): a cinema's house lights and screen.
    /// 53: World/Arrival Rules carries the stamina and lift switches; FootPlayer.PoseKind 8 (PoseWallClimb) (#1225).
    /// 54: World/Adventure/Travel (#1226: RequestTravel/Buy/PinAdd/PinEdit/PinRemove; TellMode, TellUnlocked, TellRefused, Depart, PartyPinsState).
    /// 55: World/Adventure/Rewards (#1227: RequestOpen/Pick/SealStep/Offer/Guide/Photo/Fauna/Trial/TrialGate/TrialLeave/Board/
    /// Ghost/GhostPart; TellOpened/Picked/Seal/Refused/Offered/Photo/TrialStarted/TrialGate/TrialEnded/Board/Ghost, GuideLeg),
    /// PlacedKind.TravelFlag 12, ItemEventKind.Gust 11.
    /// 56: World/Invites Ended (kind, name, outcome): the sender of a direct invite learns accepted, declined or lapsed (#1253; 55 is main's).
    /// 57: World/Versteckis (#1268: RequestDisguise/Tag/Sniff/Decoy/Sprint/Moo/Objective; SetGames, Enter, Kit, PutAt, Release, Caught,
    /// Missed, Sniffed, Sounded), the <c>versteckis</c> invite kind, <c>InterestService.Withheld</c>, ItemId 460-467, ItemUse.Round.
    /// 58: World/CinemaBooths AskSet and Set carry the hall (#1279: a panel per hall; 57 is main's).
    /// 59: World/Adventure/Festivals (#1269 part 1: RequestRing/TestDate; TellFestivals, TellBoard, TellConverted, TellRang, TellRefused),
    /// the <c>festivals</c> section, <c>OccasionFacets.Games</c> (1 &lt;&lt; 6) on the occasions wire.
    /// 60: World/Together (#1266: Links, GateOpen, PotState, BreadLost, TellFeast, TellHaul, the Ask* requests), invite kinds rope and fondue.
    /// 61: World/CinemaBooths AskVideoRpc and SetVideo (#1298: a hall's video link and its start on the shared clock).
    /// 62: World/CinemaBooths AskVideoRpc and SetVideo carry the hall's relay switch; WatchRelay, RelayFrame, RelaySound,
    /// RelayStatus on channel 5 (#1298 phase 2: the hall's video through the server).
    /// 63: World/CinemaBooths AskLiveRpc, PushFrame, PushSound (#1298 phase 3: a player's screen, window or webcam on a hall).
    /// 64: World/CinemaBooths AskVideoRpc, AskLiveRpc and SetVideo carry the hall's 3D layout (#1298 phase 6).
    /// 65: World/CinemaBooths SetPool (#1298: the server's own films a showing hall draws from).
    /// 66: World/CinemaBooths AskDisplayRpc and SetDisplay (#1298: a hall's projector fit and ratio).
    /// 67: World/Errands (#1267: RequestAccept/Share/Join; Accepted, Shared, TookBack, Told), the <c>errands</c> section, ItemId 430-444.
    /// 68: World/Adventure/Festivals RequestFahneStart, RequestFahneRoutine, TellFahneStart, TellFahneResult (#1269 part 5: Fahnenschwingen).
    /// 69: World/Alcohol (#1271: ReportDrank, RequestSelfTest, RequestOffer; TellResult), World/Arrival Rules carries <c>--alcohol</c>, the <c>breath</c> invite kind, ItemId 486-488, ItemUse.Breath.
    /// 70: World/Schwing (#1269 Schwingen: RequestJoin/RequestLeave/Act/Tug; Begin, State, Thrown, Ended, TellQueue), the <c>schwing</c> invite kind, FootPlayer.SchwingPose, ItemId 500.
    /// 71: World/Adventure/Festivals alphorn game (#1269 part 4: RequestHornStart/Song; TellHornSeat, TellHornResult).
    /// 72: World/Adventure/Festivals/Stein RequestBegin, RequestThrow, TellBegin, TellNo, TellLanded (#1269 part 3: the stone put).
    /// 73: World/Adventure/Festivals Désalpe RequestDesalpeDress/Start/Vote, TellDesalpe, TellDesalpeSnap, TellDesalpeResult, TellDesalpeVoted (#1269 part 7).
    /// 74: World/WorldEvents (#1339: RequestHelp; PlanOut, MovedOut, StateOut, EndedOut, Told), the <c>errands</c> section's <c>events</c> count.
    /// 75: Interiors/Bowling lanes state carries each pair's house balls on the return (#1336).
    /// 76: World/Adventure/Festivals RequestMarket, TellMarket (#1348: the Christmas market's stalls and Samichlaus), ItemId 501-502.
    /// 77: World/Adventure/Festivals RequestEscalade, TellEscalade (#1351: the Escalade's Marmite, soup pot and Course), ItemId 503-504.
    /// 78: Interiors/CinemaBooths SetPool carries each film's place in the halls' rotation (#1367).
    /// 79: World/Adventure/Festivals RequestChalanda, TellChalanda (#1356: the Chalandamarz's procession and its stamped Treichel rings), ItemId 515.
    /// 80: World/Adventure/Festivals RequestSechse, TellSechse (#1358: the Sechseläuten's bet on the Böögg, the purse, the Cervelat), ItemId 510.
    /// 81: World/Adventure/Festivals RequestAugust1, TellAugust1, ShowOwn (#1355: the 1 August's stands, lampion walk and own fireworks), ItemId 520-521, ItemUse.Firework.
    /// 82: World/Adventure/Festivals RequestFasnacht, TellFasnacht, RequestGuggenStart, RequestGuggenSong, TellGuggenSeat, TellGuggenResult (#1357: the Fasnacht's Larven stall, Räppli, Morgestraich and Guggenmusik), ItemEventKind.Confetti 12, ItemUse.Confetti, Headwear 5-10, ItemId 505-509.
    /// 83: World/Adventure/Festivals RequestZibele, TellZibele (#1373: the Zibelemärit's onion stalls and confetti fight), ItemId 525-528.
    /// 84: FootPlayer.PoseKind 9 (PoseCrevasse, #1372: down a hidden glacier crevasse, Anim.W says stand, climb or fall), World/Arrival Rules carries the server's --crevasses switch.
    /// 85: World/Sword Act, Acted, Hit, Struck, DummySpawn/DummyHit (#1371: sword combat, server-checked blade hits), ItemId 600, ItemUse.Sword, the sword dance moves (7000+).
    /// 86: World/Adventure/Festivals RequestMontreux, TellMontreux (#1394: Montreux Jazz's listening mark and the encore's claps), ItemId 511, Genre.Jazz (the jazz night's event is built from the festival's year and day, nothing is sent).
    /// 87: Adventure/Together RequestStartAt (#1384: a fondue pot on a dining venue's table, the table's place sent).
    /// 88: World/Telescopes AskLook, AskLeave, Answered, Busy (#1440: one player at a time at a set-up telescope), PlacedKind.Telescope 13, ItemId 640.
    /// 89: creative flight's figure (#1219): FootPlayer.PoseKind 10 (PoseFly), Anim.X the lean, BodyPose the tilt.
    /// 90: World/Birthdays (#1423: Tell, RequestWish, RequestSlice, RequestShow, SetCelebrants, CakeState, Sliced, Told, WishTaken, Show), ItemIds 545-553,
    /// ItemUse.Open, ItemEventKind.BirthdayWish, PlacedKind.BirthdayCake 14, Headwear 21-26 (the birthday hats).
    /// 91: World/Chat SpeedFactorSet (#1485: an admin's /movespeed sent to the body's owner; named to sort after NotifyKicked).
    /// 92: World/Chat OrbitForced (#1480: an admin's /orbit, for the saucer the client flies; named to sort after NotifyKicked).
    /// 93: the wire in ECEF and local ENU (#1503, G2 A2): single positions as ECEF doubles (GlobalPos.Write's _x/_y/_z, RPCs'
    /// double x, y, z, FootPlayer.NetX/Y/Z, NetPlace), velocities, directions and rotations in the local east-up-south at the
    /// object and headings from true north (FootPlayer.NetVel/NetYaw, NetPlace.NetTurn/NetVel, VehicleBody.NetTilt, the
    /// heading and direction RPCs), point lists in the ENU at an ECEF origin (races, bird snapshots, trial ghosts GSH2).
    /// 94: saves in Earth positions (#1503, G2 A2b): the adventure's pins and travel sections (version 2) hold their place as
    /// "at": {x, y, z} ECEF in the section's JSON, which SectionSync carries as it is (93 flattened it to x, y, z at the edge).
    /// 95: World/ChunkStream RequestCubeAsset (#1655, G2 C7: a cube tile's asset by its key and section), AssetKind.LeafIndex 20 and Leaf 21.
    /// 96: G2 D2's flip (#1726): earth the default; the stores re-keyed off LV95 tiles (containers by cube cell, woken
    /// slots v3, the adventure's chests/collect/fog by Earth cells), so a client and a server agree on the new keys.
    /// 97: online between bodies (#1852, C3b of #1430; the next free number after D2's 96, taken again at merge if one came
    /// first): FootPlayer.NetBody and NetPlace.NetBody (a BodyId sent before the three doubles), GlobalPos.Write's _b off
    /// the Earth, World/FarMarkers Markers (every player out of a peer's interest, once a second), World/Chat SentToBody (an
    /// admin's /goto).
    /// 98 (#2105 B1): World/Transit's RPCs (RequestAll, Record, Gone, RequestSeat, SeatAnswer, RequestStand,
    /// RequestButton): the boarding contract's records, seats and door buttons.
    /// 99: FootPlayer.TrackLegs (#71: a driven train's legs, long[] on change) and RideKind.Train 206, its consist in TrailerCode.
    /// 100: a parked train (#2135): VehicleState "track" (the legs' ids, long[]) and "tarc" (the head's metres along them), a
    /// train's consist, leading end, reverser and doors in its Flags, and TrailerCode's 256 bit (driven from the far end).
    /// 101 (#2062 P3): World/TrafficNet Reliable and Unreliable (channel 6): the server's cars to the players near them, as
    /// spawns, paths (geometry in the region's anchor frame), motions along them and despawns (TrafficWire's blocks).
    /// 102 (#2127): World/ConcertService SongState carries the set the server holds (the CDs in order, their lengths,
    /// the song cue, the PA level), no longer a cue's index into each peer's own setlist.
    /// 103 (#2062 P6): TrafficWire Kind.Trolleybus and Flags.Doors; World/TrafficNet sends the server's timetabled buses (kind Bus
    /// or Trolleybus, the line's index in transit_lines.json as the look, the trip as the seed).
    /// 104 (#2062 P4, #2185): World/TrafficNet sends the server's trams (kind Tram: a timetabled one's line index in transit_lines.json
    /// as the look and its trip as the seed, a random one's look TrafficNet.NoLine and its livery as the seed; its build,
    /// Traffic.TramConsist, in the spawn's Section; its doors in the motions).
    /// 105 (#2168 B): FootPlayer.HeldFace (the face picked off the emote wheel's Faces pages, a FaceExpression, on change; it expires after its life).
    /// 106 (#2445): World/Story's RPCs (RequestStepDone, RequestResume, TellOn, Told, Called); the quests section's story flags
    /// and a helper's join (QuestsProgress.Flags, Joined), a story quest's checkpoint, step start and attempt choices; invite kind "story".
    /// 107 (#2483): World/Story's phasing RPCs (TellActors: a peer's own set of story actors; TellActorAt: a follower's walk).
    /// 108 (#2407): World/Ranges (a shooting range's lanes: asks, shots and each held lane's state); FootPlayer.PoseKind 11 (PoseProne).
    /// 109 (#2499): World/Ranges: AskStart and Unstarted (a programme), the programme's state in the held lane's message, phases 3 to 6.
    /// 110 (#2564): World/Story's dialogue RPCs (RequestScene, RequestPick; SceneAt, ScenePicked): a talk's line and answer to the server and on to the attempt's members.
    /// 111 (#2581): World/Flights Clock and Live (the flights' clock with its sky history; a live schedule pack and where the parked aircraft stand).
    /// 112 (#2345): World/NpcTalk's RPCs (RequestModel, RequestOpen, RequestAnswer, RequestLeave, Wrote, Turn, Said, Closed, Told, AskModel):
    /// conversations with errand givers, the server asking a player's own model for the NPC's line and sending the validated turn on.
    /// 113 (#2585): FootPlayer.CoasterSeat (the train and seat of a coaster's rider, on change).
    /// 114 (#2622): World/Story's cutscene RPCs (RequestCutReady; CutGo): a player has a cutscene loaded, and when it starts for everyone in the attempt.
    /// 115 (#2606): World/AirTraffic (AirportsAre: the airports and their stands; Here, Gone: aircraft and airlines; Move, Stand: where they are), its bodies veh_air_*.
    /// 116 (#2552): World/ConcertService State's mix is a Vector3 (voice, music, the crowd's emoji level), and CueKind.Emoji.
    /// 117 (#2639): World/Story's old photos (RequestRephoto; TellRephoto): a shot of the story's old photo to the server, and its verdict.
    /// 118 (#2637): World/AirTraffic's cards say the type and the airline's colours, no longer a size; bodies of RideKind 207-209, veh_air_*_<airline>.
    /// 119 (#2662): World/Story's Bantered (a line said on the way, to everyone in the attempt) and Lent (what the host carries for a step).
    /// 120 (#2746): World/TrafficNet's car spawns carry a TrafficCars look (the model's index and its paint's), kind Van is no longer sent;
    /// the motions' flags Left and Right are its indicators.
    /// 121 (#424): World/AirTraffic's cards say what the jet bridge at the aircraft's door was told last (a fifth column), and one is sent again when that changes.
    /// 122 (#2659): the prologue. Its missions, steps, actors and the boots' item go by id and index, which a 121 build would misread.
    /// 123 (#2642): World/AirRadio (Call: one exchange on an airport's frequency; Asked: a player who flies asks the controller).
    /// 124 (#2935): World/AirPassengers (Ask, Hand, Got; Mine, Said, Kept, Back, Heard): tickets, passes, seats and what security holds.
    /// 125: World/ConcertService State carries which parts of a CD's tracked performance the show uses (MotionUse), CueKind.Motion, a CD's
    /// motion entry in its dictionary and its file over AssetKind.Cd (TileId.N 3).
    /// 126 (#2935): World/RentalDesks (Ask; Mine, Said, Offered: rental cars), World/AirportGuards (Moved, Spoke: a guard and its words), AirPassengers.OnBelts
    /// (the passengers' bags on the reclaim belts) and Ask's TakeBag.
    /// 127 (#3006): World/AirCalls (Called: what calls an airport's fire engines or its airside guard out; Led: the way of an arrival that is led or saluted).
    /// 128 (#2935): a passenger's record says a flight under way and its arrival (Trip), and AirPassengers.Ask takes ToDestination and NoGround; World/AirTraffic flies on to
    /// the destination with whoever is aboard.
    /// 129 (#3006): World/AirCalls.Lent (a runway lent to the ploughs or the bird control, from when until when).
    /// 130 (#3109): two more PieceKinds, the corner stairs, which an older build would misread.
    /// 131 (#3163): four more vehicle kinds, 109 to 112 (the airport vehicles one drives), which an older build has none for; a crash tender's aim in a truck pose's bed bits.
    /// 132 (#3275): five more kinds of airport aircraft one boards, 210 to 214, which an older build has none for.
    /// 133 (#3383): World/Ropeways.Runs (how the lifts that are closed, stopped or slowed run, from when).
    /// 134 (#3264): World/ApronSecurity (Moved, Spoke: the airport's security car and what its driver or the tower says).
    /// 135 (#3383): World/Ropeways RulesAre (hours, wind, who may run a lift) and Asked (a player at a lift's controls); Runs' last byte says why it is closed.
    /// 136 (#3383): World/Ropeways ClaimSeat, GiveBackSeat and SeatGiven (a place on a chair or a bar), and a player's replicated LiftSeat.
    /// 137 (#3383): the lifts' way-up cable lies beside the map's line, not on it: an older build would see riders 1 to 4 m beside their carrier.
    /// 138 (#3383): closed stations have a hall to walk into and small cable cars are smaller: an older build would see people in walls and beside their cabin.
    /// 139 (#3383): World/Ropeways.Runs tells who joins every recent run of a lift, the oldest first, not only the last: who rides it follows from them.
    /// 140 (#3126): World/ConcertService.Tracks (the tracking jobs of CDs, for everyone at a desk).
    /// 141 (#3291): likes on gadgets: World/Placed AskUse, AskThumb, LikesAt, LikeTold, and likes in its Snapshot.
    /// 142 (#3292): ItemEventKind.ScanPulse (the smart binoculars' terrain scan), which an older build would not draw.
    /// 143 (#3293): sky balloons. World/Balloons (Ask, Order, Took, Answer), bodies publish BalloonState and BalloonConsent, ItemEventKind 14.
    /// 144 (#3294): the cardboard box (ItemId 680, PoseKind 12 under it, a passenger under another's box); an older build draws a standing figure for both
    /// 145 (#3301): the staff doors of shops and banks (World/InteriorManager RequestStaffDoor) and items 612 and 613.
    /// 146 (#3567): staff doors: World/InteriorManager RequestStaffPuzzle, StaffPuzzle and StaffRefused (the server sets each puzzle), the signed pass
    /// of a staff key or card in World/Loot Granted; a dropped one's spawn leaves its data out.
    public const int Protocol = 146;

    /// <summary>
    /// The set of [Rpc] signatures this <see cref="Protocol"/> is of, as "protocol:hash" (#2677): RpcFingerprintTests
    /// fails when they change without a bump, and says what to write here.
    /// </summary>
    public const string RpcFingerprint = "146:acd351e3bde5b262";

    /// <summary>How long either side waits for the other's half of the check.</summary>
    public const double WaitSeconds = 10;

    private bool _server;
    private ChatManager? _chat;
    private readonly Dictionary<long, double> _waiting = new();
    private double _clientWaited = -1;

    /// <summary>Server: a peer speaks this protocol; it may have its player and the world.</summary>
    public event Action<long>? Accepted;

    /// <summary>Client: the server speaks this protocol.</summary>
    public event Action? Welcomed;

    /// <summary>Client: the server refused, or never answered; the reason, for the player.</summary>
    public event Action<string>? Refused;

    /// <summary>Server: a client of a newer protocol was refused: a newer release is out (#1088, <see cref="ServerAutoUpdate"/>).</summary>
    public event Action? NewerPeerRefused;

    /// <summary>Server: added to the refusal a newer client reads, e.g. that this server updates itself (#1088).</summary>
    public Func<string?>? NewerHint { get; set; }

    public static Handshake CreateServer(ChatManager chat) => new() { Name = NodeName, _server = true, _chat = chat };

    public static Handshake CreateClient() => new() { Name = NodeName };

    private static double Now => Time.GetTicksMsec() / 1000.0;

    /// <summary>Server: a peer connected; it has <see cref="WaitSeconds"/> to say hello.</summary>
    public void PeerConnected(long peer) => _waiting[peer] = Now;

    /// <summary>Server: a peer left, accepted or not.</summary>
    public void PeerLeft(long peer) => _waiting.Remove(peer);

    /// <summary>Server: a peer that will never say hello and must not be kicked for it: a remote console (<see cref="ConsoleLink"/>).</summary>
    public void Exempt(long peer) => _waiting.Remove(peer);

    /// <summary>Client: connected; says which protocol this build speaks.</summary>
    public void Begin()
    {
        _clientWaited = 0;
        // --fakeprotocol N: a client of another version, for the checks of a refusal (#1088)
        RpcId(1, MethodName.Hello, Core.CmdArgs.Int("--fakeprotocol") ?? Protocol);
    }

    public override void _Process(double delta)
    {
        if (_server)
        {
            foreach (var (peer, since) in _waiting.ToList())
                if (Now - since > WaitSeconds)
                {
                    _waiting.Remove(peer);
                    GD.Print($"[net] peer {peer} never said which protocol it speaks: an older version, kicked");
                    _chat?.KickPeer(peer, "this server runs a newer version of the game. Update yours to play here.");
                }
            return;
        }
        if (_clientWaited < 0) return;
        if (_clientWaited == 0) _clientWaited = Now;   // first frame as a client: start the clock
        if (Now - _clientWaited < WaitSeconds) return;
        _clientWaited = -1;
        Refused?.Invoke("The server did not answer the version check: it runs an older version of the game.");
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Hello(int protocol)
    {
        if (!_server) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (!_waiting.Remove(peer)) return;
        if (protocol != Protocol)
        {
            string newer = protocol < Protocol ? "a newer" : "an older";
            GD.Print($"[net] peer {peer} speaks protocol {protocol}, this server {Protocol}: refused");
            string reason = $"This server runs {newer} version of the game (protocol {Protocol}, yours {protocol}).";
            if (protocol > Protocol && NewerHint?.Invoke() is { } hint) reason += " " + hint;
            RpcId(peer, MethodName.Refuse, reason);
            if (protocol > Protocol) NewerPeerRefused?.Invoke();
            var tree = GetTree();
            tree.CreateTimer(0.3).Timeout += () =>
            {
                if (tree.Root.Multiplayer.MultiplayerPeer is ENetMultiplayerPeer enet) enet.DisconnectPeer((int)peer);
            };
            return;
        }
        RpcId(peer, MethodName.Welcome, Protocol);
        Accepted?.Invoke(peer);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Welcome(int protocol)
    {
        if (_server || _clientWaited < 0) return;
        _clientWaited = -1;
        Welcomed?.Invoke();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Refuse(string reason)
    {
        if (_server) return;
        _clientWaited = -1;
        Refused?.Invoke(reason);
    }
}
