using Godot;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Gpx;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.Core.Probes;

/// <summary>
/// Probes that play the local player, offline or as one of several clients: one line each, beside the others of its kind
/// (<c>docs/notes/core/chat-probe.md</c>). The ones of a feature with a service of its own (festivals, farming, adventure)
/// still start beside that service in <see cref="ClientWorld"/>.
/// </summary>
internal static class PlayerProbes
{
    /// <summary>A probe gets a scratch inventory, never saved: every world tool does, the ones below are listed.</summary>
    public static bool WantScratchInventory =>
        WorldTools.Requested || Airports.Passenger.PassengerProbe.Role != null || Airports.Passenger.AirportStayProbe.Role != null || Airports.Passenger.ApronBusProbe.Role != null || Airports.Journey.AirportJourneyProbe.Requested || Items.InventoryUiProbe.Requested || Items.EconomyProbe.Password != null
            || Net.TransferProbe.Role != null || Items.SwissNetProbe.Role != null || Player.AuraNetProbe.Role != null || Items.BeatFieldProbe.Requested || Player.TractorCheck.Role != null
            || Loot.LootSyncProbe.Role != null || Loot.LockSyncProbe.Role != null || Interiors.LiftSyncProbe.Role != null || Interiors.StaffDoorProbe.Role != null || Interiors.HallCarProbe.Role != null || Loot.BankProbe.Role != null || Net.IdsNetProbe.Role != null
            || Player.AirfieldVehicleNetProbe.Role != null || World.StandAircraftNetProbe.Role != null || Airports.Ramp.ApronSecurityProbe.Role != null || Items.PlacedProbe.Role != null || Birds.BirdNetProbe.Role != null || Birds.PigeonNetProbe.Role != null || Player.UfoNetProbe.Role != null || Player.OrbitNetProbe.Role != null || World.Bodies.MoonNetProbe.Role != null || World.Moon.ColonyNetProbe.Role != null || Trainer.GroupRideNetProbe.Role != null || Player.ShuttleNetProbe.Role != null || Player.AirlinerNetProbe.Role != null || Player.StairsNetProbe.Role != null || Player.ExcavatorNetProbe.Role != null || Items.SitePalletNetProbe.Role != null || Loot.YardLootNetProbe.Role != null || Terrain.Construction.CraneNetProbe.Role != null || Items.BedNetProbe.Role != null || Player.HoldNetProbe.Role != null || Player.FreighterNetProbe.Role != null || Player.An124NetProbe.Role != null || Items.PhotoProbe.Requested || Items.UseAnimProbe.Role != null || Avatar.FursuitNetProbe.Role != null
            || Items.ShotgunProbe.Role != null || Items.PlantProbe.Role != null || Items.DropCheck.Requested || Items.TerrainScanCheck.Requested || Items.TerrainScanNetProbe.Role != null
            || Items.PvpProbe.Role != null || Bots.BotProbe.Role != null || Bots.BotIndoorProbe.Role != null || BattleRoyale.BrBotProbe.Requested || Bots.BotFilmProbe.Requested || Bots.ShuttleBotNetProbe.Requested || BattleRoyale.BrProbe.Role != null || Items.InteractCheck.Requested || Items.RadioPanelProbe.Requested
            || ShootingRange.RangeNetProbe.Role != null || ShootingRange.RangePlayShots.Role != null || Items.BonkCheck.Requested || Items.CardboardBoxCheck.Requested || Items.CardboardBoxNetProbe.Role != null || Items.BalloonCheck.Requested || Items.BalloonNetProbe.Role != null || Build.BuildProbe.Requested || Build.BuildNetProbe.Role != null || Build.GadgetProbe.Requested || Build.GadgetNetProbe.Role != null || Items.StrandNetProbe.Role != null || BattleRoyale.PrefabProbe.Requested || Crafting.CampfireProbe.Requested || Items.TelescopeProbe.Requested || Items.TelescopeNetProbe.Role != null || Crafting.CampfireNetProbe.Role != null || Loot.ShopProbe.Role != null || Player.SwimCheck.Requested || SpectatorSwitchCheck.Requested || Items.Fishing.FishProbe.Requested || Items.Fishing.FishNetProbe.Role != null || Player.SwimNetProbe.Role != null || Player.ClimbNetProbe.Role != null || Player.BoatNetProbe.Role != null || Player.SteamerNetProbe.Role != null || Vehicles.ParkingNetProbe.Mode() != null
            || World.ContainerNetProbe.Role != null || Adventure.AdventureCheck.Requested || Adventure.AdventureNetProbe.Role != null
            || Adventure.Alcohol.AlcoholCheck.Requested || Adventure.Alcohol.AlcoholNetProbe.Role != null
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
            || Player.TractorNetProbe.Role != null || Farming.FarmProbe.Requested || Farming.HandFarmCheck.Requested || Farming.FarmNetProbe.Role != null || Farming.SellNetProbe.Role != null || Farming.CoopNetProbe.Role != null;

    /// <summary>What a probe needs in its hands before the item bar is built.</summary>
    public static void Stock(Items.Inventory inventory)
    {
        if (Crafting.CampfireProbe.Requested || Crafting.CampfireNetProbe.Role != null) Crafting.CampfireProbe.Stock(inventory);
        if (Items.PlantProbe.Role != null) inventory.Put(Items.Inventory.HotbarSize - 1, new Items.ItemStack(Items.ItemId.SwissFlag, 1));   // on the hotbar for --hold
        if (Items.ShotgunProbe.Role != null) { inventory.Put(Items.Inventory.HotbarSize - 1, new Items.ItemStack(Items.ItemId.Shotgun, 1)); inventory.Add(Items.ItemId.Shells, 25); }   // on the hotbar for --hold
        if (Items.PvpProbe.Role != null) Items.PvpProbe.Stock(inventory);
        if (Bots.BotProbe.Role != null) Bots.BotProbe.Stock(inventory);
        if (Build.BuildProbe.Requested || Build.BuildNetProbe.Role != null) Build.BuildProbe.Stock(inventory);
    }

    /// <summary>The probes that need the player and nothing of the items.</summary>
    public static void StartWithPlayer(ProbeContext w)
    {
        if (Player.GarageProbe.ParseArgs() is { } garageRole) w.Add(new Player.GarageProbe(garageRole, w.Player));
        // a forklift forks a hall pallet and sets it down in the yard; the other client watches (#583)
        if (Items.PalletNetProbe.ParseArgs() is { } palletRole) w.Add(new Items.PalletNetProbe(palletRole, w.Player));
        if (Player.HeavyNetProbe.ParseArgs() is { } heavyRole) w.Add(new Player.HeavyNetProbe(heavyRole, w.Player));
        if (Player.CrashNetProbe.ParseArgs() is { } crashRole) w.Add(new Player.CrashNetProbe(crashRole, w.Player));
        if (Player.PassengerProbe.ParseArgs() is { } passengerRole) w.Add(new Player.PassengerProbe(passengerRole, w.Player));
        if (Player.DeckProbe.ParseArgs() is { } deckRole) w.Add(new Player.DeckProbe(deckRole, w.Player));
        if (Player.ExitProbe.Requested) w.Add(new Player.ExitProbe(w.Player));
        if (Audio.EarsProbe.Requested) w.Add(new Audio.EarsProbe(w.Player));
        if (Items.RadioPanelProbe.Requested) w.Add(new Items.RadioPanelProbe(w.Player));
        if (Player.EmoteWheelProbe.Requested) w.Add(new Player.EmoteWheelProbe(w.Player));
        if (Concert.PogoProbe.Requested) w.Add(new Concert.PogoProbe(w.Player));
        if (Concert.SingProbe.Requested) w.Add(new Concert.SingProbe(w.Player));
        if (Player.SitProbe.Requested) w.Add(new Player.SitProbe(w.Player));
        if (Player.ChairProbe.Requested) w.Add(new Player.ChairProbe(w.Player));
        if (Concert.ConcertDeskProbe.Requested) w.Add(new Concert.ConcertDeskProbe(w.Player));
        if (Concert.ConcertRecordProbe.Requested) w.Add(new Concert.ConcertRecordProbe(w.Player));
        if (Concert.ConcertHardProbe.Requested) w.Add(new Concert.ConcertHardProbe(w.Player));
        if (Concert.ConcertEmojiProbe.Requested) w.Add(new Concert.ConcertEmojiProbe(w.Player));
        if (Concert.ConcertDanceProbe.Requested) w.Add(new Concert.ConcertDanceProbe(w.Player));
        if (Concert.MotionShots.Requested) w.Add(new Concert.MotionShots(w.Player));
        if (Concert.ConcertStageProbe.Requested) w.Add(new Concert.ConcertStageProbe(w.Player));
        if (Concert.StageDuetProbe.Requested) w.Add(new Concert.StageDuetProbe(w.Player));
        if (Concert.ScreenFxShots.Requested) w.Add(new Concert.ScreenFxShots());
        if (Concert.ConcertCamProbe.Requested) w.Add(new Concert.ConcertCamProbe(w.Player, () => w.World.GetNodeOrNull<ChatManager>(ChatManager.NodeName)));
        if (Phone.PhoneProbe.Requested) w.Add(new Phone.PhoneProbe(w.Player));
        if (Trainer.TrainingProbe.Requested) w.Add(new Trainer.TrainingProbe(w.Player, w.Chunks, w.Origin));
        if (SpectatorSwitchCheck.Requested) w.Add(new SpectatorSwitchCheck(w.Player, () => w.Spectator));
        if (EnterSpectatorCheck.Requested) w.Add(new EnterSpectatorCheck(w.Player, () => w.Spectator));
        if (NearBaseCheck.Requested) w.Add(new NearBaseCheck(() => w.Spectator));
        if (SpaceLandingCheck.Requested && w.Ground is { } landGround) w.Add(new SpaceLandingCheck(w.Player, () => w.Spectator, w.ToggleMode, landGround));
        if (Phone.PhoneVrProbe.Requested) w.Add(new Phone.PhoneVrProbe(w.Player));
        if (Items.SparkleProbe.Requested) w.Add(new Items.SparkleProbe(w.Player));
        if (Items.RadioFocusProbe.Requested) w.Add(new Items.RadioFocusProbe(w.Player));
        if (Items.BeatFieldProbe.Requested) w.Add(new Items.BeatFieldProbe(w.Player));
        if (World.WaterCheck.Requested) w.Add(new World.WaterCheck(w.Player));
        if (World.SignalNetProbe.Requested) w.Add(new World.SignalNetProbe(server: false));
    }

    /// <summary>The probes of lines, vehicles and airports, started once the transit and train services exist.</summary>
    public static void StartWithServices(ProbeContext w)
    {
        if (Player.TrainServiceCheck.Requested) w.Add(new Player.TrainServiceCheck(w.Player, () => w.World.Stage == LoadStage.Ready));
        if (Player.TrainServiceNetCheck.Role?.Split(',')[0] == "B") w.Add(new Player.TrainServiceNetCheck(() => w.World.GetTree().GetNodesInGroup(Player.FootPlayer.Group).OfType<Player.FootPlayer>()));
        if (World.TransitCheck.Role is { } transitRole and not "server") w.Add(new World.TransitCheck(transitRole, w.Player));
        if (World.BoardCheck.Role is { } boardRole and not "server") w.Add(new World.BoardCheck(boardRole, () => w.OnFoot() ? w.Player() : null));
        if (World.TrafficNetCheck.Role is { } trafficRole and not "server") w.Add(new World.TrafficNetCheck(trafficRole, w.Player));
        if (Net.TrafficNetProto.Requested) w.Add(new Net.TrafficNetProto(server: false));
        if (w.Earth != null && Terrain.Earth.FillAgreeProbe.Point is var (fillE, fillN)) w.Add(new Terrain.Earth.FillAgreeProbe(w.Earth, server: false, fillE, fillN));
        if (w.Earth != null && Terrain.Earth.DressCheck.Stop is var (dressE, dressN)) w.Add(new Terrain.Earth.DressCheck(w.Earth, server: false, dressE, dressN));
        if (Player.BoatCheck.Role is { } boatRole) w.Add(new Player.BoatCheck(boatRole, w.Player));
        if (Player.BoatTrailerCheck.Role is { } trailerRole) w.Add(new Player.BoatTrailerCheck(trailerRole, w.Player));
        if (Player.TractorCheck.Role is { } tractorRole) w.Add(new Player.TractorCheck(tractorRole, w.Player));
        if (Player.SteamerCheck.Role is { } steamerRole) w.Add(new Player.SteamerCheck(steamerRole, w.Player));
        if (World.Steamers.SteamerLineCheck.Requested) w.Add(new World.Steamers.SteamerLineCheck(w.Player));
        if (World.RailSwitchShots.Arg is { Requested: true } switchShots) w.Add(new World.RailSwitchShots(switchShots.Dir));
        if (World.TunnelShots.Arg is { Requested: true } tunnelShots) w.Add(new World.TunnelShots(tunnelShots.Dir, () => w.Chunks));   // #2193
        if (Player.SwimCheck.Requested) w.Add(new Player.SwimCheck(w.Player));
        if (Player.ClimbCheck.Requested) w.Add(new Player.ClimbCheck(w.Player));   // #1225
        if (Items.Fishing.FishProbe.Requested) w.Add(new Items.Fishing.FishProbe(w.Player));
        if (Player.CabinCheck.Requested) w.Add(new Player.CabinCheck(w.Player));
        if (Player.ShuttleAboardCheck.Requested) w.Add(new Player.ShuttleAboardCheck(w.Player));
        if (Player.FreighterCheck.Requested) w.Add(new Player.FreighterCheck(w.Player));
        if (Player.An124Check.Requested) w.Add(new Player.An124Check(w.Player));
        if (Player.HoldCheck.Requested) w.Add(new Player.HoldCheck(w.Player));
        if (Player.AirstairsCheck.Requested) w.Add(new Player.AirstairsCheck(w.Player));
        if (World.AirportCheck.Requested) w.Add(new World.AirportCheck(w.Player));
        if (Airports.Traffic.AirTrafficShots.Requested) w.Add(new Airports.Traffic.AirTrafficShots(w.Player));
        if (Airports.Ramp.AirRampShots.Requested) w.Add(new Airports.Ramp.AirRampShots(w.Player));
        if (Airports.Traffic.AirTrafficBusy.Requested) w.Add(new Airports.Traffic.AirTrafficBusy(w.Player, () => w.Ground));
        if (Airports.Traffic.AirTrafficCheck.Role is { } airRole and not "server") w.Add(new Airports.Traffic.AirTrafficCheck(airRole, w.Player));
        if (Airports.Radio.AirRadioCheck.Role is { } radioRole and not "server") w.Add(new Airports.Radio.AirRadioCheck(radioRole, w.Player));
        if (Airports.Airfield.AirfieldCheck.Requested) w.Add(new Airports.Airfield.AirfieldCheck(w.Player, () => w.Ground));
        if (World.AirportSitesCheck.Requested) w.Add(new World.AirportSitesCheck());   // #2580
        if (World.MapNoticeCheck.Requested) w.Add(new World.MapNoticeCheck());   // #3187
    }

    /// <summary>The probes that use the items.</summary>
    public static void StartWithItems(ProbeContext w)
    {
        if (Items.TerrainScanCheck.Requested) w.Add(new Items.TerrainScanCheck(w.Items, w.Player));
        if (Items.TerrainScanNetProbe.Role != null) w.Add(new Items.TerrainScanNetProbe(w.Items));
        if (Items.InventoryUiProbe.Requested) w.Add(new Items.InventoryUiProbe(w.Items));
        if (Loot.LootSyncProbe.Role != null) w.Add(new Loot.LootSyncProbe(w.Items, w.Origin));
        if (Interiors.SiteOfficeNetProbe.Role != null) w.Add(new Interiors.SiteOfficeNetProbe(w.Items, w.Origin));
        if (Interiors.CinemaNetProbe.Role != null) w.Add(new Interiors.CinemaNetProbe(w.Items, w.Origin));
        if (Interiors.Pinball.PinballNetProbe.Role != null) w.Add(new Interiors.Pinball.PinballNetProbe(w.Items, w.Origin));
        if (Interiors.Games.Pool.PoolNetProbe.Role != null) w.Add(new Interiors.Games.Pool.PoolNetProbe(w.Items, w.Origin));
        if (Interiors.Games.TableNetProbe.Role != null) w.Add(new Interiors.Games.TableNetProbe(w.Items, w.Origin));
        if (Interiors.BowlingNetProbe.Role != null) w.Add(new Interiors.BowlingNetProbe(w.Items, w.Origin));
        if (Interiors.SiteUpperNetProbe.Role != null) w.Add(new Interiors.SiteUpperNetProbe(w.Items, w.Origin));
        if (Loot.LockSyncProbe.Role != null) w.Add(new Loot.LockSyncProbe(w.Items, w.Origin));
        if (Interiors.LiftSyncProbe.Role != null) w.Add(new Interiors.LiftSyncProbe(w.Items, w.Origin));
        if (Interiors.StaffDoorProbe.Role != null) w.Add(new Interiors.StaffDoorProbe(w.Items, w.Origin, w.ToggleMode));
        if (Interiors.HallCarProbe.Role != null) w.Add(new Interiors.HallCarProbe(w.Items, w.Origin));
        if (Loot.BankProbe.Role != null) w.Add(new Loot.BankProbe(w.Items, w.Origin));
        if (Net.IdsNetProbe.Role != null) w.Add(new Net.IdsNetProbe(w.Items));
        if (Loot.ShopProbe.Role != null) w.Add(new Loot.ShopProbe(w.Items, w.Origin));
        if (Player.WheelProbe.WatchRole != null) w.Add(new Player.WheelProbe { Name = "WheelProbe" });
        if (Items.PlacedProbe.Role != null) w.Add(new Items.PlacedProbe(w.Items));
        if (Birds.BirdNetProbe.Role != null) w.Add(new Birds.BirdNetProbe(w.Items));
        if (Birds.PigeonNetProbe.Role != null) w.Add(new Birds.PigeonNetProbe(w.Items));
        if (Player.UfoNetProbe.Role != null) w.Add(new Player.UfoNetProbe(w.Items));
        if (Player.OrbitNetProbe.Role != null) w.Add(new Player.OrbitNetProbe(w.Items));
        if (World.Bodies.MoonNetProbe.Role != null) w.Add(new World.Bodies.MoonNetProbe(w.Items));
        if (World.Moon.ColonyNetProbe.Role != null) w.Add(new World.Moon.ColonyNetProbe(w.Items));
        if (Trainer.GroupRideNetProbe.Role != null)
            w.Add(new Trainer.GroupRideNetProbe(w.Items, w.Player, w.Chunks, w.Origin));
        if (Player.ShuttleNetProbe.Role != null) w.Add(new Player.ShuttleNetProbe(w.Items));
        if (Player.AirlinerNetProbe.Role != null) w.Add(new Player.AirlinerNetProbe(w.Items));
        if (Player.StairsNetProbe.Role != null) w.Add(new Player.StairsNetProbe(w.Items));
        if (Player.TractorNetProbe.Role != null) w.Add(new Player.TractorNetProbe(w.Items));
        if (Airports.Ramp.ApronSecurityProbe.Role != null) w.Add(new Airports.Ramp.ApronSecurityProbe(w.Items));
        if (World.StandAircraftNetProbe.Role != null) w.Add(new World.StandAircraftNetProbe(w.Items));
        if (Player.AirfieldVehicleNetProbe.Role != null) w.Add(new Player.AirfieldVehicleNetProbe(w.Items));
        if (Player.ExcavatorNetProbe.Role != null) w.Add(new Player.ExcavatorNetProbe(w.Items));
        if (Items.SitePalletNetProbe.Role != null) w.Add(new Items.SitePalletNetProbe(w.Items));
        if (Terrain.Construction.CraneNetProbe.Role != null) w.Add(new Terrain.Construction.CraneNetProbe(w.Items));
        if (World.Locate.LocateNetProbe.Role != null) w.Add(new World.Locate.LocateNetProbe(w.Items));
        if (Loot.YardLootNetProbe.Role != null) w.Add(new Loot.YardLootNetProbe(w.Items));
        if (Items.BedNetProbe.Role != null) w.Add(new Items.BedNetProbe(w.Items));
        if (Player.FreighterNetProbe.Role != null) w.Add(new Player.FreighterNetProbe(w.Items));
        if (Player.An124NetProbe.Role != null) w.Add(new Player.An124NetProbe(w.Items));
        if (Player.HoldNetProbe.Role != null) w.Add(new Player.HoldNetProbe(w.Items));
        if (Items.UseAnimProbe.Role != null) w.Add(new Items.UseAnimProbe(w.Items));
        if (Avatar.FursuitNetProbe.Role != null) w.Add(new Avatar.FursuitNetProbe(w.Items));
        if (Items.PhotoProbe.Requested) w.Add(new Items.PhotoProbe(w.Items));
        if (Items.ShotgunProbe.Role != null) w.Add(new Items.ShotgunProbe(w.Items));
        if (Items.PlantProbe.Role != null) w.Add(new Items.PlantProbe(w.Items));
        if (Items.PvpProbe.Role != null) w.Add(new Items.PvpProbe(w.Items));
        if (Bots.BotProbe.Role != null) w.Add(new Bots.BotProbe(w.Items));
        if (Bots.BotIndoorProbe.Role != null) w.Add(new Bots.BotIndoorProbe(w.Items));
        if (Bots.BotIndoorSolo.Requested) w.Add(new Bots.BotIndoorSolo(() => w.OnFoot() ? w.Player() : null, () => { if (!w.OnFoot()) w.ToggleMode(); }));
        if (Bots.BotJunctionSolo.Requested) w.Add(new Bots.BotJunctionSolo(() => w.OnFoot() ? w.Player() : null, () => { if (!w.OnFoot()) w.ToggleMode(); }));
        if (Bots.ShuttleBotCheck.Requested) w.Add(new Bots.ShuttleBotCheck(() => w.OnFoot() ? w.Player() : null, () => { if (!w.OnFoot()) w.ToggleMode(); }, () => { if (w.OnFoot()) w.ToggleMode(); }));
        if (Build.BuildProbe.Requested) w.Add(new Build.BuildProbe(w.Items));
        if (Build.BuildNetProbe.Role != null) w.Add(new Build.BuildNetProbe(w.Items));
        if (Build.GadgetProbe.Requested) { Build.GadgetProbe.Stock(w.Items.Inventory); w.Add(new Build.GadgetProbe(w.Items)); }
        if (Build.GadgetNetProbe.Role != null) w.Add(new Build.GadgetNetProbe(w.Items));
        if (Items.BalloonCheck.Requested) w.Add(new Items.BalloonCheck(w.Items));
        if (Items.BalloonNetProbe.Role != null) w.Add(new Items.BalloonNetProbe(w.Items));
        if (Items.StrandNetProbe.Role != null) w.Add(new Items.StrandNetProbe(w.Items));
        if (Items.CardboardBoxCheck.Requested) { Items.CardboardBoxCheck.Stock(w.Items.Inventory); w.Add(new Items.CardboardBoxCheck(w.Items)); }
        if (Items.CardboardBoxNetProbe.Role != null) w.Add(new Items.CardboardBoxNetProbe(w.Items));
        // waking a dormant car over the network (#499), checked on the remote peer
        if (Vehicles.ParkingNetProbe.Mode() is { } parkingNet && w.Chunks.Origin is { } parkingOrigin)
            w.Add(new Vehicles.ParkingNetProbe(parkingNet, w.Chunks, w.Ground!, parkingOrigin));
        if (World.ContainerNetProbe.Role is { } containerNet && w.Chunks.Origin is { } containerOrigin)
            w.Add(new World.ContainerNetProbe(containerNet, w.Chunks, containerOrigin));
        if (BattleRoyale.PrefabProbe.Requested) w.Add(new BattleRoyale.PrefabProbe());
        if (BattleRoyale.BrProbe.Role != null) w.Add(new BattleRoyale.BrProbe(w.Items));
        if (BattleRoyale.BrBotProbe.Requested) w.Add(new BattleRoyale.BrBotProbe(w.Items));
        if (Bots.BotFilmProbe.Requested) w.Add(new Bots.BotFilmProbe(w.Items));
        if (Bots.ShuttleBotNetProbe.Requested) w.Add(new Bots.ShuttleBotNetProbe(w.Items));
        if (Crafting.CampfireProbe.Requested) w.Add(new Crafting.CampfireProbe(w.Items));
        if (Items.TelescopeProbe.Requested) w.Add(new Items.TelescopeProbe(w.Items));
        if (World.SkyProbe.Requested) w.Add(new World.SkyProbe());
        if (World.LocalTimeProbe.Requested) w.Add(new World.LocalTimeProbe());   // #1801
        if (Items.TelescopeNetProbe.Role != null) w.Add(new Items.TelescopeNetProbe(w.Items));
        if (ShootingRange.RangeNetProbe.Role != null) w.Add(new ShootingRange.RangeNetProbe(w.Items));   // #2407
        if (ShootingRange.RangePlayShots.Role != null) w.Add(new ShootingRange.RangePlayShots(w.Items));
        if (Crafting.CampfireNetProbe.Role != null) w.Add(new Crafting.CampfireNetProbe(w.Items));
        if (Player.SwimNetProbe.Role != null) w.Add(new Player.SwimNetProbe(w.Items));
        if (Player.ClimbNetProbe.Role != null) w.Add(new Player.ClimbNetProbe(w.Items));   // #1225
        if (Player.EmoteNetProbe.Role != null) w.Add(new Player.EmoteNetProbe(w.Items));
        if (Player.MoveSpeedNetProbe.Role != null) w.Add(new Player.MoveSpeedNetProbe(w.Items));   // #1485
        if (Player.NameTagNetProbe.Role != null) w.Add(new Player.NameTagNetProbe(w.Items));
        if (Player.EBikeNetProbe.Role != null) w.Add(new Player.EBikeNetProbe(w.Items));
        if (Player.TrainNetProbe.Role != null) w.Add(new Player.TrainNetProbe(w.Items));
        if (Occasions.SightingNetProbe.Role != null) w.Add(new Occasions.SightingNetProbe(w.Items));
        if (Concert.ConcertNetProbe.Role != null) w.Add(new Concert.ConcertNetProbe(w.Items));
        if (Concert.ConcertMotionNetProbe.Role != null) w.Add(new Concert.ConcertMotionNetProbe(w.Items));
        if (Concert.SingNetProbe.Role != null) w.Add(new Concert.SingNetProbe(w.Items));
        if (Concert.ConcertSongProbe.Role != null || Concert.ConcertSongProbe.Requested) w.Add(new Concert.ConcertSongProbe(w.Items, w.Player));   // #2126
        if (Audio.Cd.Lyrics.LyricNetProbe.Role != null) w.Add(new Audio.Cd.Lyrics.LyricNetProbe(w.Items));   // #2552
        if (Phone.PhoneNetProbe.Role != null) w.Add(new Phone.PhoneNetProbe(w.Items));
        if (Player.FightNetProbe.Role != null) w.Add(new Player.FightNetProbe(w.Items));
        if (Combat.SchwingNetProbe.Role != null) w.Add(new Combat.SchwingNetProbe(w.Items));
        if (Combat.SwordNetProbe.Role != null) w.Add(new Combat.SwordNetProbe(w.Items));   // #1371
        if (Combat.SwordDebug.On) w.Add(new Combat.SwordDebug { Name = "SwordDebug" });
        if (Combat.SwordClipProbe.Scenario != null) w.Add(new Combat.SwordClipProbe(w.Items));
        if (Player.AuraNetProbe.Role != null) w.Add(new Player.AuraNetProbe(w.Items));
        if (Net.InviteProbe.Role != null) w.Add(new Net.InviteProbe(w.Items));
        if (Items.SwissNetProbe.Role != null) w.Add(new Items.SwissNetProbe(w.Items));
        if (Items.Fishing.FishNetProbe.Role != null) w.Add(new Items.Fishing.FishNetProbe(w.Items));
        if (World.ClockNetProbe.Role != null) w.Add(new World.ClockNetProbe(w.Items));
        if (Airports.Flights.FlightsBoardLog.Requested) w.Add(new Airports.Flights.FlightsBoardLog { Name = "FlightsBoardLog" });   // #2581
        if (Airports.Info.InfoBoardLog.Requested) w.Add(new Airports.Info.InfoBoardLog { Name = "InfoBoardLog" });   // #2608
        if (Airports.Flights.FlightsNetProbe.Role != null) w.Add(new Airports.Flights.FlightsNetProbe(w.Items));
        if (World.LocalTimeNetProbe.Role != null) w.Add(new World.LocalTimeNetProbe(w.Items));   // #1801
        if (World.Ropeways.LiftNetProbe.Role != null) w.Add(new World.Ropeways.LiftNetProbe(w.Items));
        if (World.Ropeways.LiftSolidProbe.Requested) w.Add(new World.Ropeways.LiftSolidProbe(w.Items));   // #3383
        if (World.Ropeways.CabinNetProbe.Role != null) w.Add(new World.Ropeways.CabinNetProbe(w.Items));   // #2341
        if (World.Ropeways.LiftRunProbe.Role != null) w.Add(new World.Ropeways.LiftRunProbe(w.Items));
        if (World.Coasters.CoasterProbe.Requested) w.Add(new World.Coasters.CoasterProbe(w.Items));   // #2585
        if (Airports.Terminal.JetBridgeProbe.Role is not (null or "SERVER")) w.Add(new Airports.Terminal.JetBridgeProbe(w.Items));
        if (Airports.Passenger.PassengerProbe.Role != null) w.Add(new Airports.Passenger.PassengerProbe(w.Items));   // #2935
        if (Airports.Terminal.ShuttleProbe.Role != null) w.Add(new Airports.Terminal.ShuttleProbe(w.Items));
        if (Airports.Passenger.ApronBusProbe.Role != null) w.Add(new Airports.Passenger.ApronBusProbe(w.Items));   // #3010
        if (Airports.Passenger.AirportStayProbe.Role != null) w.Add(new Airports.Passenger.AirportStayProbe(w.Items));
        if (Airports.Journey.AirportJourneyProbe.Requested) w.Add(new Airports.Journey.AirportJourneyProbe(w.Items));   // #3025
        if (Airports.Terminal.TerminalNetProbe.Role != null) w.Add(new Airports.Terminal.TerminalNetProbe(w.Items));
        if (Airports.Landside.LandsideNetProbe.Role != null) w.Add(new Airports.Landside.LandsideNetProbe(w.Items));
        if (SpeedNetProbe.Role != null) w.Add(new SpeedNetProbe(w.Items));
        if (AutoUpdateNetProbe.Role != null) w.Add(new AutoUpdateNetProbe(w.Items));
        if (Net.SleeperProbe.Role != null) w.Add(new Net.SleeperProbe(w.Items));
        if (Net.ArrivalProbe.Role != null) w.Add(new Net.ArrivalProbe(w.Items));
        if (Net.TransferProbe.Role != null) w.Add(new Net.TransferProbe(w.Items));
        if (Player.BoatNetProbe.Role != null) w.Add(new Player.BoatNetProbe(w.Items));
        if (Player.SteamerNetProbe.Role != null) w.Add(new Player.SteamerNetProbe(w.Items));
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "solo") > Array.IndexOf(OS.GetCmdlineUserArgs(), "--dropcheck")
            && Items.DropCheck.Requested && Items.DropCheck.Create(w.Player, w.Players, w.Items) is { } soloDrop)
            w.Add(soloDrop);
    }
}
