using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.Items;

/// <summary>
/// One kind of item: a row of data plus how it looks in the hand. Behaviour lives in
/// <see cref="ItemController"/>, keyed on <see cref="Use"/>, so adding an item of an existing kind
/// is a line in <see cref="ItemDefs.All"/> and a mesh.
/// </summary>
public sealed record ItemDef(
    ItemId Id,
    string Name,
    string Blurb,
    ItemUse Use,
    int MaxStack,
    Color Tint,
    string Glyph,
    float Heal = 0f,
    ItemCategory Category = ItemCategory.Gear,
    /// <summary>Worth in Swiss francs, for trade later on.</summary>
    float Value = 0f,
    /// <summary>A bag's extra pack slots while it is worn (<see cref="ItemUse.Bag"/>).</summary>
    int PackSlots = 0,
    /// <summary>The body slot a <see cref="ItemUse.Wear"/> item goes in (hats: the head).</summary>
    WearSlot Slot = WearSlot.None,
    /// <summary>Stamina points eating it restores (#1225).</summary>
    float Stamina = 0f,
    /// <summary>A lasting stamina effect eating it gives (#1225): hot chocolate warms, fondue feeds.</summary>
    Player.StaminaBuff Buff = Player.StaminaBuff.None,
    /// <summary>How long <see cref="Buff"/> lasts, s.</summary>
    float BuffSeconds = 0f,
    /// <summary>A drink's amount, ml (#1266: what the alcohol plan, #1271, counts its ethanol from), 0 for none.</summary>
    float DrinkMl = 0f,
    /// <summary>A drink's alcohol by volume, 0..1 (#1266, for #1271).</summary>
    float Abv = 0f);

public static class ItemDefs
{
    /// <summary>Every item: the authored rows, then one per look in the wardrobe (<see cref="Garments.All"/>).</summary>
    public static readonly ItemDef[] All = Authored().Select(StaminaFood).Concat(Fishing.FishCatalog.All.Where(f => f.Item != ItemId.None).Select(Fish))
        .Concat(Garments.All.Select(Cloth)).Concat(Fass90.All.Where(v => v.Id != ItemId.Rifle).Select(Fass90Def)).ToArray();

    private static ItemDef[] Authored() => new[]
    {
        new(ItemId.Binoculars, "Binoculars", "Hold {aim_item} to look through them. 8x.",
            ItemUse.Optic, 1, new Color(0.30f, 0.38f, 0.26f), "BN", 0, ItemCategory.Gear, 60f),
        new(ItemId.SmartBinoculars, "Smart binoculars", "Hold them at a building's door, or inside: they read out what its containers can hold and the chance of finding each item. Use them outdoors to scan the ground ahead: easy, steep, too steep, deep water, hidden crevasses.",
            ItemUse.Readout, 1, new Color(0.20f, 0.42f, 0.50f), "SB", 0, ItemCategory.Gear, 250f),
        new(ItemId.Camera, "Camera", "A Polaroid. Hold {aim_item} to frame, {use_item} to take a photo: it prints, develops, and goes in your pack.",
            ItemUse.Photo, 1, new Color(0.18f, 0.18f, 0.20f), "CM", 0, ItemCategory.Gear, 160f),
        new(ItemId.Gps, "GPS", "Shows your LV95 coordinates, altitude and heading while held.",
            ItemUse.Readout, 1, new Color(0.95f, 0.78f, 0.12f), "GP", 0, ItemCategory.Gear, 120f),
        new(ItemId.SwissFlag, "Swiss flag", "{use_item} plants it where you look; {use_item} on a planted flag picks it back up.",
            ItemUse.Place, 5, new Color(0.85f, 0.08f, 0.10f), "FL"),
        new(ItemId.EnergyBar, "Energy bar", "{use_item} to eat. Restores 35 health.",
            ItemUse.Consume, 10, new Color(0.95f, 0.50f, 0.10f), "EB", Heal: 35f, ItemCategory.Food, 3f),
        new(ItemId.WaterBottle, "Water bottle", "{use_item} to drink. Restores 15 health.",
            ItemUse.Consume, 5, new Color(0.25f, 0.55f, 0.95f), "WB", Heal: 15f, ItemCategory.Water, 2f),

        Eat(ItemId.Bread, "Bread", 5, "#c8914a", "BR", 20, ItemCategory.Food, 3),
        Eat(ItemId.CannedFood, "Canned food", 10, "#9aa3ab", "CN", 30, ItemCategory.Food, 4),
        Eat(ItemId.Apple, "Apple", 10, "#c8282a", "AP", 10, ItemCategory.Food, 1),
        Eat(ItemId.Cheese, "Gruyère", 5, "#f0d060", "GR", 35, ItemCategory.Food, 8),
        Eat(ItemId.Chocolate, "Chocolate", 10, "#5a3220", "CH", 15, ItemCategory.Food, 3),
        Eat(ItemId.MineralWater, "Mineral water", 5, "#6ec8e8", "MW", 25, ItemCategory.Water, 3),
        new(ItemId.Francs, "Swiss francs", "Money. Never takes a slot: it is counted as cash, and deposited to your account at a bank counter.",
            ItemUse.Material, 9999, new Color(0.80f, 0.70f, 0.35f), "CHF", 0, ItemCategory.Money, 1f),
        Eat(ItemId.Bandage, "Bandage", 10, "#f2eee6", "BD", 25, ItemCategory.Medical, 5),
        Eat(ItemId.FirstAidKit, "First-aid kit", 3, "#d02828", "+", 75, ItemCategory.Medical, 30),

        Mat(ItemId.ScrapMetal, "Scrap metal", 50, "#7c8088", "SM", ItemCategory.Scrap, 1),
        Mat(ItemId.Plastic, "Plastic", 50, "#e0e4e8", "PL", ItemCategory.Scrap, 0.5f),
        Mat(ItemId.WoodPlanks, "Wood planks", 30, "#a0703c", "WP", ItemCategory.Scrap, 1),
        Mat(ItemId.Cloth, "Cloth", 30, "#8a6aa8", "CL", ItemCategory.Scrap, 1),
        Mat(ItemId.Glass, "Glass", 30, "#a8d8d0", "GL", ItemCategory.Scrap, 1),
        Mat(ItemId.CopperWire, "Copper wire", 30, "#c87838", "CW", ItemCategory.Scrap, 4),
        Mat(ItemId.Screws, "Screws & bolts", 99, "#58606a", "SB", ItemCategory.Scrap, 0.2f),
        Mat(ItemId.Rubber, "Rubber", 30, "#262628", "RB", ItemCategory.Scrap, 2),
        Mat(ItemId.DuctTape, "Duct tape", 10, "#8c9098", "DT", ItemCategory.Scrap, 3),
        Mat(ItemId.Rope, "Rope", 10, "#c8b078", "RP", ItemCategory.Scrap, 4),

        Mat(ItemId.Stone, "Stone", 50, "#8a8a82", "ST", ItemCategory.Mineral, 0.2f),
        Mat(ItemId.SandBag, "Gravel bag", 20, "#c8b48a", "GB", ItemCategory.Mineral, 1),
        Mat(ItemId.Firewood, "Firewood", 30, "#6e4a28", "FW", ItemCategory.Mineral, 1),
        Mat(ItemId.RockSalt, "Rock salt", 20, "#e8e0e8", "SA", ItemCategory.Mineral, 2),
        Mat(ItemId.Coal, "Coal", 30, "#1c1c1e", "CO", ItemCategory.Mineral, 2),

        Mat(ItemId.BikeChain, "Bike chain", 5, "#4a4e54", "BC", ItemCategory.Part, 15),
        Mat(ItemId.Tyre, "Tyre", 4, "#202022", "TY", ItemCategory.Part, 20),
        Mat(ItemId.CarBattery, "Car battery", 2, "#2a4a8a", "BA", ItemCategory.Part, 40),
        Mat(ItemId.Electronics, "Electronics", 20, "#2a7a3a", "EL", ItemCategory.Scrap, 6),
        Mat(ItemId.FuelCan, "Fuel can", 3, "#c82a1e", "FC", ItemCategory.Part, 25),
        Mat(ItemId.EnginePart, "Engine part", 3, "#6a5a4a", "EP", ItemCategory.Part, 60),

        new(ItemId.Shotgun, "Shotgun", "{aim_item} to shoulder it, {use_item} to fire one shell. Game birds only, and only in season. {bird_journal} opens the field journal.",
            ItemUse.Shoot, 1, new Color(0.40f, 0.27f, 0.16f), "SG", 0, ItemCategory.Gear, 400f),
        new(ItemId.Shells, "Shotgun shells", "Ammunition for the shotgun.",
            ItemUse.Material, 50, new Color(0.70f, 0.16f, 0.12f), "SH", 0, ItemCategory.Gear, 1f),

        // occasions (#18): treats found in loot and the hunt while one runs, and the hats
        Eat(ItemId.Candy, "Candy", 20, "#e8702a", "SW", 5, ItemCategory.Food, 1),
        Eat(ItemId.Pumpkin, "Pumpkin", 5, "#e07818", "PU", 20, ItemCategory.Food, 3),
        Eat(ItemId.CaramelApple, "Caramel apple", 5, "#b8581e", "CP", 15, ItemCategory.Food, 4),
        Eat(ItemId.Biberli, "Biberli", 10, "#8a5a2a", "BI", 15, ItemCategory.Food, 2),
        Eat(ItemId.Mandarin, "Mandarin", 10, "#f08a18", "MA", 8, ItemCategory.Food, 1),
        Eat(ItemId.Grittibaenz, "Grittibänz", 5, "#d8a060", "GZ", 25, ItemCategory.Food, 4),
        Eat(ItemId.Gluehwein, "Glühwein", 5, "#8a1a2a", "GW", 20, ItemCategory.Water, 4),
        Hat(ItemId.WitchHat, "Witch hat", "#3a2250", "WH"),
        Hat(ItemId.PumpkinHead, "Pumpkin head", "#e07818", "PH"),
        Hat(ItemId.SantaHat, "Santa hat", "#c81e24", "SH"),
        Hat(ItemId.ReindeerAntlers, "Reindeer antlers", "#7a5230", "RA"),

        new(ItemId.Photo, "Photo", "A Polaroid you took. {use_item} to look at it; {aim_item} + {use_item} sticks it on a wall or the ground, {use_item} on it again takes it back.",
            ItemUse.Print, 1, new Color(0.96f, 0.95f, 0.90f), "PH"),
        // radio (#104): thrown into the world, plays burned CDs for whoever stands near
        new(ItemId.Radio, "Radio", "Tap {use_item} to switch it on or off, hold {use_item} to open it; put away, it rides on your back and keeps playing. {aim_item} + {use_item} throws it, not far: it is heavy (and it hurts whoever it hits). Lying in the world: point at it, tap {interact_mount} on / off, hold {interact_mount} to open it, {use_item} takes it in hand.",
            ItemUse.Throw, 1, new Color(0.16f, 0.17f, 0.19f), "RD", 0, ItemCategory.Gear, 80f),

        // weapons (#178): they hurt players only while the server allows it (/pvp, a Battle Royale match)
        new(ItemId.Pistol, "Pistol", "{aim_item} to raise it, {use_item} to fire. 9 mm.",
            ItemUse.Shoot, 1, new Color(0.18f, 0.18f, 0.20f), "PI", 0, ItemCategory.Gear, 300f),
        // the olive Fass 90, the army's rifle (#2489); its other colours and the precision version are Fass90's rows (Fass90Def)
        Fass90Def(Fass90.Of(ItemId.Rifle)!.Value),
        new(ItemId.HuntingRifle, "Hunting rifle", "{aim_item} looks through the scope, {use_item} fires, one shot at a time.",
            ItemUse.Shoot, 1, new Color(0.42f, 0.28f, 0.16f), "HR", 0, ItemCategory.Gear, 1200f),
        new(ItemId.Knife, "Army knife", "{use_item} to stab whoever stands in front of you.",
            ItemUse.Melee, 1, new Color(0.80f, 0.10f, 0.12f), "KN", 0, ItemCategory.Gear, 40f),
        // the sword (#1371): its controls are on while it is in the hand (Combat/SwordRules)
        new(ItemId.Sword, "Sword", "{use_item} swings, again in the rhythm for a five-blow combo; hold {use_item} after a swing for a charged blow. {sword_dodge} dodges (you cannot be hit for a moment), {sword_lock} locks onto a target. Blows and dodges cost stamina.",
            ItemUse.Sword, 1, new Color(0.72f, 0.76f, 0.84f), "SW", 0, ItemCategory.Gear, 600f),
        new(ItemId.Ammo9mm, "9 mm rounds", "Ammunition for the pistol.",
            ItemUse.Material, 90, new Color(0.80f, 0.66f, 0.30f), "9M", 0, ItemCategory.Gear, 0.5f),
        new(ItemId.Ammo75, "Rifle rounds", "Ammunition for the Fass 90 and the hunting rifle.",
            ItemUse.Material, 90, new Color(0.70f, 0.52f, 0.22f), "75", 0, ItemCategory.Gear, 1f),
        new(ItemId.ArmorVest, "Armour vest", "{use_item} to put it on: it takes half of every hit until it has soaked up 50.",
            ItemUse.Armor, 1, new Color(0.30f, 0.34f, 0.24f), "AV", 0, ItemCategory.Gear, 200f),
        new(ItemId.FlareGun, "Flare gun", "{use_item} fires its one flare into the sky: in a Battle Royale, a supply drop comes down where you stand. Everyone sees the flare.",
            ItemUse.Signal, 1, new Color(0.95f, 0.45f, 0.10f), "FG", 0, ItemCategory.Gear, 60f),
        // Swiss match items (#478, Items/SwissItems)
        new(ItemId.Alphorn, "Alphorn", "{use_item} and hold: a long call heard far away. For a few seconds you see who is near you, hidden or not; everyone who hears it sees where you are.",
            ItemUse.Horn, 1, new Color(0.55f, 0.36f, 0.18f), "AH", 0, ItemCategory.Gear, 120f),
        new(ItemId.FonduePot, "Fondue pot", "{use_item} and hold: everyone standing round it, you included, gets 40 health. Whoever they are.",
            ItemUse.Share, 2, new Color(0.80f, 0.15f, 0.12f), "FO", 0, ItemCategory.Food, 40f),
        new(ItemId.SmokeCanister, "Smoke canister", "{use_item} throws it ahead: a cloud for 12 seconds that hides whoever is inside from the radar.",
            ItemUse.Smoke, 3, new Color(0.62f, 0.64f, 0.62f), "SM", 0, ItemCategory.Gear, 25f),
        new(ItemId.Dogtag, "Dogtag", "A fallen team-mate's tag. {use_item} at a Postauto stop (yellow on the map) before zone 4: they are dropped back in.",
            ItemUse.Recall, 3, new Color(0.75f, 0.76f, 0.78f), "DT", 0, ItemCategory.Gear, 0f),
        // bags (#208): found in houses, worn in the bag slot, one row of the pack per 9 slots
        Bag(ItemId.BeltPouch, "Belt pouch", "#6a5a3a", "BP", 9, 15),
        Bag(ItemId.Handbag, "Handbag", "#8a2a3a", "HB", 18, 40),
        Bag(ItemId.Backpack, "Backpack", "#2a5a8a", "BK", 27, 70),
        Bag(ItemId.HikingPack, "Hiking backpack", "#c8602a", "HK", 36, 150),

        // building (#274): pieces cost materials straight from the pack
        new(ItemId.Hammer, "Hammer", "{use_item} builds the piece shown where you look, from wood, stone, metal or sandbags in your pack. The hammer stays in your hand until you put it away. A piece faces from where you stand. Hold {emote_wheel}, the middle mouse button, or {interact_mount} when there is nothing to use, for the build wheel: aim at a piece, change the material with the wheel, Q / E (Q alone when E holds it open) or the D-pad left / right, let go to pick, Esc cancels. The mouse wheel or {build_turn} turns the piece (a tap of D-pad up on a pad); zoom is on = and - meanwhile. {aim_item} + wheel (D-pad right on a pad) picks the piece and {aim_item} + {build_turn} (D-pad left on a pad) the material; the travel menu waits until the hammer is put away. Take back, the wheel's fifth choice, is a mode: no ghost, the piece you look at is outlined with what comes back (and what falls with it), {use_item} takes it back, and putting the hammer away ends it. {aim_item} + {use_item} takes your own piece back the same way without the mode.",
            ItemUse.Build, 1, new Color(0.45f, 0.30f, 0.18f), "HM", 0, ItemCategory.Gear, 12f),
        new(ItemId.TrafficTool, "Traffic tool", "An admin's (#971). Held, the traffic generators show; {use_item} on a road places one, on a placed one opens it: whether it makes cars and how many, whether it is a destination, where its cars go, which way it faces.",
            ItemUse.TrafficTool, 1, new Color(0.95f, 0.5f, 0.1f), "TG", 0, ItemCategory.Gear, 0f),

        // the Adventure rewards (#1227, Adventure/Rewards): the chests' crystal and the three gadgets it makes
        new(ItemId.Bergkristall, "Bergkristall", "Rock crystal from the mountains' chests. At a workbench it makes the adventure gadgets.",
            ItemUse.Material, 99, new Color(0.80f, 0.90f, 0.98f), "RC", 0, ItemCategory.Mineral, 8f),
        new(ItemId.TreasureDetector, "Treasure detector", "Held, it beeps faster the nearer an unopened chest or an unpicked edelweiss is, within 250 m. {use_item}: one strong ping that points the way for 3 seconds.",
            ItemUse.Detector, 1, new Color(0.25f, 0.55f, 0.45f), "TD", 0, ItemCategory.Gear, 150f),
        new(ItemId.TravelFlag, "Travel flag", "{use_item} plants it where you look: a waypoint of your own. {use_item} on a planted one picks it back up.",
            ItemUse.Place, 3, new Color(0.98f, 0.80f, 0.10f), "TF", 0, ItemCategory.Gear, 60f),
        new(ItemId.BottledGust, "Bottled gust", "{use_item} throws it ahead: where it lands, an updraft for 20 seconds that lifts a paraglider or a wingsuit.",
            ItemUse.Gust, 5, new Color(0.70f, 0.88f, 1.0f), "BG", 0, ItemCategory.Gear, 40f),

        // gadgets (#275): set down with Use, taken back with Aim + Use
        new(ItemId.SkyBalloon, "Sky balloon", "{use_item} ties it to the player in front of you, or to yourself with nobody there: up to a kilometre high, then it pops. {jump} cuts the line on the way up and opens the parachute on the way down.",
            ItemUse.Balloon, 3, new Color(0.90f, 0.36f, 0.14f), "BL", 0, ItemCategory.Gear, 40f),
        Gadget(ItemId.Zipline, "Zipline", "{use_item} at the top sets its start, {use_item} again at the bottom (downhill, 8 to 150 m) strings the cable. {interact_mount} at the top post rides it; {jump} lets go.", "#8a8e94", "ZL", 30),
        Gadget(ItemId.RopeLadder, "Rope ladder", "{use_item} on the top of a wall or a ledge hangs it down, up to 8 m. {interact_mount} at its foot climbs it: forward up, back down, {jump} lets go.", "#c8b078", "LD", 15),
        Gadget(ItemId.Trampoline, "Tyre trampoline", "{use_item} sets it on the ground. Land on it, or walk onto it: about 12 m up.", "#26282c", "TR", 70),
        Gadget(ItemId.LaunchPad, "Launch pad", "{use_item} sets it on the ground. {interact_mount} on it fires you about 80 m up, into a wingsuit glide.", "#2a7a8a", "LP", 90),
        Gadget(ItemId.CamoNet, "Camo net", "{use_item} spreads it on four poles: under it you are hard to spot from above and afar.", "#4a5a30", "CN", 12),
        Gadget(ItemId.HayHideout, "Hay bale hideout", "{use_item} sets it down: a hollow bale to crouch in, with a slit to look out of.", "#d8c060", "HY", 14),

        // fire and placeables (#272): cooked at a fire, worth more than what went in
        Eat(ItemId.Fondue, "Fondue", 3, "#f0c850", "FO", 90, ItemCategory.Food, 30),
        Eat(ItemId.HotChocolate, "Hot chocolate", 5, "#7a4628", "HC", 30, ItemCategory.Water, 8),
        Eat(ItemId.ToastedBread, "Toasted bread", 5, "#a8642a", "TB", 30, ItemCategory.Food, 4),
        new(ItemId.Campfire, "Campfire", "{use_item} lays it where you look and lights it: it burns 20 minutes, a fire to cook at. Out, anyone may clear the ashes; yours, {use_item} with an empty hand puts it out.",
            ItemUse.Place, 3, new Color(0.85f, 0.42f, 0.12f), "CF", 0, ItemCategory.Gear, 7f),
        new(ItemId.Torch, "Torch", "A light in your hand: it burns while you hold it, and everyone sees it.",
            ItemUse.Readout, 5, new Color(0.95f, 0.55f, 0.15f), "TO", 0, ItemCategory.Gear, 6f),
        new(ItemId.Telescope, "Telescope", "A refractor on its tripod. {use_item} sets it up where you look; {interact_mount} at it looks through: the wheel zooms up to 20,000 mm and {use_item} locks on the moon or a planet. {use_item} on it with an empty hand packs it up.",
            ItemUse.Place, 1, new Color(0.9f, 0.9f, 0.86f), "TS", 0, ItemCategory.Gear, 380f),
        // #1326: the arcade's coins, tickets and prizes; plush is Material so {aim_item} + {use_item} throws it (as the Blåhaj)
        new(ItemId.ArcadeCoin, "Batzen coin", "An arcade's token: the change machine gives one for each franc, a machine takes one a game.",
            ItemUse.Material, 200, new Color(0.85f, 0.70f, 0.30f), "BZ", 0, ItemCategory.Gear, 1f),
        new(ItemId.PrizeTicket, "Prize ticket", "Paid by the arcade's games. Swap them at the prize counter for a prize.",
            ItemUse.Material, 999, new Color(0.95f, 0.45f, 0.55f), "TK", 0, ItemCategory.Gear, 0.01f),
        new(ItemId.PlushCow, "Plush cow", "A spotted cow with a bell, 30 cm. {aim_item} + {use_item} throws it.",
            ItemUse.Material, 3, new Color(0.95f, 0.95f, 0.92f), "PC", 0, ItemCategory.Cosmetic, 15f),
        new(ItemId.PlushMarmot, "Plush marmot", "A round marmot, 25 cm. {aim_item} + {use_item} throws it.",
            ItemUse.Material, 3, new Color(0.65f, 0.48f, 0.30f), "PM", 0, ItemCategory.Cosmetic, 15f),
        new(ItemId.PlushBernese, "Plush Bernese", "A Bernese mountain dog, 40 cm: the counter's top shelf. {aim_item} + {use_item} throws it.",
            ItemUse.Material, 3, new Color(0.20f, 0.18f, 0.18f), "PB", 0, ItemCategory.Cosmetic, 30f),
        new(ItemId.Keyring, "Arcade keyring", "A little pixel heart on a ring. Proof you were there.",
            ItemUse.Material, 10, new Color(0.90f, 0.25f, 0.35f), "KR", 0, ItemCategory.Cosmetic, 2f),
        new(ItemId.BouncyBall, "Bouncy ball", "A glittery rubber ball. {aim_item} + {use_item} throws it.",
            ItemUse.Material, 10, new Color(0.40f, 0.70f, 0.95f), "BB", 0, ItemCategory.Cosmetic, 1f),
        Eat(ItemId.SweetsBag, "Bag of sweets", 5, "#f27a9a", "SW", 15, ItemCategory.Food, 2),
        new(ItemId.FieldWorkbench, "Field workbench", "{use_item} sets it up where you look: a workbench to craft at, anywhere. {use_item} on it with an empty hand packs it up again.",
            ItemUse.Place, 1, new Color(0.62f, 0.44f, 0.24f), "WB", 0, ItemCategory.Gear, 15f),

        // shops (#273): only a PAUSA vending machine holds these four; the knife is sold in shops
        Eat(ItemId.IceTea, "Ice tea", 6, "#d89a3a", "IT", 12, ItemCategory.Water, 3),
        Eat(ItemId.Crisps, "Crisps", 10, "#f2c23a", "CR", 10, ItemCategory.Food, 3),
        Eat(ItemId.GummyBears, "Gummy bears", 10, "#e8483a", "GB", 8, ItemCategory.Food, 2),
        Eat(ItemId.IsotonicDrink, "Isotonic drink", 6, "#3ab0e8", "ID", 20, ItemCategory.Water, 4),
        new(ItemId.SwissArmyKnife, "Swiss army knife", "A tool, not a weapon: kept anywhere in your pack, every tree you chop gives one more log.",
            ItemUse.Material, 1, new Color(0.80f, 0.10f, 0.12f), "SK", 0, ItemCategory.Gear, 45f),

        // fishing (#493, Items/Fishing): the rod and its bait; the fish themselves are the Fish rows
        new(ItemId.FishingRod, "Fishing rod", "Hold {use_item} to swing back, let go to cast at water. When the float dips, {use_item} strikes. Then hold {use_item} to reel, and let go when the line strains. {aim_item} winds the line in. It takes the bait in your pack: a spinner first, else dough.",
            ItemUse.Fish, 1, new Color(0.36f, 0.25f, 0.14f), "RD", 0, ItemCategory.Gear, 35f),
        new(ItemId.DoughBait, "Dough bait", "Bread kneaded into bait. In your pack, the rod uses it: carp, roach, whitefish and trout take it, and eat it.",
            ItemUse.Material, 20, new Color(0.93f, 0.85f, 0.62f), "DB", 0, ItemCategory.Gear, 1f),
        new(ItemId.Spinner, "Spinner", "A spinning lure. In your pack, the rod uses it before dough: pike, perch, trout and zander chase it. Lost only when the line snaps.",
            ItemUse.Material, 5, new Color(0.85f, 0.80f, 0.30f), "SP", 0, ItemCategory.Gear, 6f),
        Eat(ItemId.PerchFillets, "Filets de perche", 5, "#e8c070", "PF", 60, ItemCategory.Food, 12),
        Eat(ItemId.GrilledFish, "Grilled fish", 5, "#b87838", "GF", 50, ItemCategory.Food, 22),
        Eat(ItemId.FishSoup, "Fish soup", 3, "#d8a050", "FS", 45, ItemCategory.Food, 16),
        // #501: the plush shark, out of a bin at any of the nine IKEA stores. Material, so
        // {aim_item} + {use_item} throws it (ItemDefs.Throwable) — which is the whole point of one.
        new(ItemId.Blahaj, "Blåhaj", "A plush shark, 100 cm. {aim_item} + {use_item} throws it. Stacks of three, because nobody buys one.",
            ItemUse.Material, 3, new Color(0.49f, 0.78f, 0.94f), "BH", 0, ItemCategory.Cosmetic, 25f),
        // farming (#494, docs/notes/farming/produce-economy.md): seeds are sown by hand, harvests are
        // sacks (grain 50 kg, potatoes / beet / carrots 10 kg, peas 50 kg) and a 250 kg round bale of hay;
        // Value is the producer price of one, which the farm co-op pays for a load
        Seed(ItemId.WheatSeed, "Wheat seed", "#d8c070", "WS", 14),
        Seed(ItemId.BarleySeed, "Barley seed", "#c8b060", "BS", 12),
        Seed(ItemId.MaizeSeed, "Maize seed", "#e8c830", "MS", 12),
        Seed(ItemId.SeedPotato, "Seed potatoes", "#b89868", "SP", 12),
        Seed(ItemId.RapeSeed, "Rapeseed seed", "#b8c030", "RS", 14),
        Seed(ItemId.SunflowerSeed, "Sunflower seed", "#e8a818", "SS", 13),
        Seed(ItemId.SugarBeetSeed, "Sugar beet seed", "#d8d0c0", "BT", 6),
        Seed(ItemId.VegetableSeeds, "Vegetable seeds", "#e07830", "VS", 10),
        Seed(ItemId.PeaSeed, "Pea seed", "#70b040", "PS", 14),
        Crop(ItemId.Wheat, "Wheat", "A 50 kg sack of wheat.", 10, "#d8b858", "WH", 25),
        Crop(ItemId.Barley, "Barley", "A 50 kg sack of barley.", 10, "#c8aa50", "BA", 22),
        Crop(ItemId.Maize, "Maize", "A 50 kg sack of maize.", 10, "#e8c020", "MZ", 22),
        Crop(ItemId.Potato, "Potatoes", "A 10 kg sack of potatoes.", 10, "#b08c58", "PO", 5),
        Crop(ItemId.Rapeseed, "Rapeseed", "A 50 kg sack of rapeseed.", 10, "#2a2a22", "RA", 42),
        Crop(ItemId.SunflowerSeeds, "Sunflower seeds", "A 50 kg sack of sunflower seeds.", 10, "#4a4034", "SU", 38),
        Crop(ItemId.SugarBeet, "Sugar beet", "A 10 kg sack of sugar beet.", 10, "#d8cdb8", "SB", 3),
        Crop(ItemId.Carrot, "Carrots", "A 10 kg sack of carrots.", 10, "#e87a1c", "CA", 6),
        Crop(ItemId.HayBale, "Hay bale", "A 250 kg round bale of hay.", 3, "#c8b448", "HB", 40),
        Crop(ItemId.Peas, "Peas", "A 50 kg sack of dried peas.", 10, "#88b848", "PE", 28),
        // milled at a workbench (a wheat sack = 4 flour): still produce, so the co-op buys them
        Crop(ItemId.Flour, "Flour", "A bag of flour. Bread at a fire, with water.", 20, "#f0ead8", "FL", 7),
        Crop(ItemId.RapeseedOil, "Rapeseed oil", "A bottle of rapeseed oil, for frying.", 10, "#e0c838", "OI", 7),
        Crop(ItemId.Sugar, "Sugar", "A bag of sugar.", 20, "#f4f4f0", "SG", 3),
        Crop(ItemId.MaizeMeal, "Maize meal", "Coarse maize meal, for polenta.", 20, "#e8c850", "MM", 8),
        // cooked at a fire (Recipes): worth more than what went in
        Eat(ItemId.BakedPotato, "Baked potato", 5, "#c89858", "BP", 25, ItemCategory.Food, 6),
        Eat(ItemId.Roesti, "Rösti", 5, "#d8a838", "RO", 60, ItemCategory.Food, 20),
        Eat(ItemId.Polenta, "Polenta", 5, "#e8c030", "PL", 45, ItemCategory.Food, 11),
        Eat(ItemId.Popcorn, "Popcorn", 10, "#f4ecc8", "PC", 15, ItemCategory.Food, 8),
        Eat(ItemId.VegetableSoup, "Vegetable soup", 5, "#c87838", "VS", 55, ItemCategory.Food, 14),
        Eat(ItemId.Raclette, "Raclette", 3, "#f0d070", "RC", 75, ItemCategory.Food, 22),
        // Adventure errands (#1267): cargo (no value, never sold) and the cantons' specialties
        Cargo(ItemId.MailSack, "Mail sack", "PostBus mail, for a village stop. Hand it over there; the errand takes it back if it expires.", "#c8a050", "MS"),
        Cargo(ItemId.FerryCrate, "Ferry crate", "A crate for another landing on the lake. Hand it over there.", "#8a6a40", "FC"),
        Cargo(ItemId.SupplyPack, "Supply pack", "Provisions for a mountain hut. Hand it over there.", "#6a8a48", "SP"),
        Cargo(ItemId.StakeBundle, "Measuring stakes", "A bundle of stakes for the glacier people. They drill them into the ice and come back to see how much is left standing in the air.", "#c8a878", "ST"),
        Cargo(ItemId.Postcard, "Postcard", "A blank postcard, stamped. Nothing to do with it but keep it.", "#e8e0c8", "PO"),
        Eat(ItemId.RacletteCheese, "Raclette cheese", 5, "#f0d878", "RK", 30, ItemCategory.Food, 14),
        Eat(ItemId.BaslerLaeckerli, "Basler Läckerli", 10, "#b8783c", "LK", 18, ItemCategory.Food, 10),
        Eat(ItemId.EngadinerNusstorte, "Engadiner Nusstorte", 5, "#c89048", "NT", 35, ItemCategory.Food, 18),
        Eat(ItemId.Marroni, "Marroni", 10, "#8a4a28", "MA", 20, ItemCategory.Food, 8),
        Eat(ItemId.ZugerKirschtorte, "Zuger Kirschtorte", 5, "#e8b8b0", "ZK", 32, ItemCategory.Food, 16),
        Eat(ItemId.Appenzeller, "Appenzeller", 5, "#e8c060", "AZ", 30, ItemCategory.Food, 13),
        Eat(ItemId.TeteDeMoine, "Tête de Moine", 5, "#f0e098", "TM", 28, ItemCategory.Food, 15),
        Eat(ItemId.StGallerBratwurst, "St. Galler Bratwurst", 5, "#e0b890", "BW", 40, ItemCategory.Food, 9),
        Eat(ItemId.SaucissonVaudois, "Saucisson vaudois", 5, "#a85040", "SV", 38, ItemCategory.Food, 12),
        Eat(ItemId.ZuercherTirggel, "Zürcher Tirggel", 10, "#c88850", "TG", 15, ItemCategory.Food, 8),
        Eat(ItemId.Sbrinz, "Sbrinz", 5, "#f0d070", "SB", 30, ItemCategory.Food, 17),
        new(ItemId.Hoe, "Hoe", "{use_item} tills the ground ahead: stubble or grass turns to ploughed soil, ready to sow by hand.",
            ItemUse.Farm, 1, new Color("#8a6a40"), "HO", 0, ItemCategory.Gear, 25f),
        new(ItemId.Fertiliser, "Fertiliser", "{use_item} on a sown field cell: the crop there ripens sooner.",
            ItemUse.Farm, 20, new Color("#c8c8b0"), "FE", 0, ItemCategory.Produce, 12f),
        new(ItemId.FarmStand, "Farm stand", "{use_item} sets it up where you look, by a road: a self-service stand with an honesty box. {interact_mount} at it stocks it with produce and takes the cash; passers-by and other players buy from it. Packed up empty with {use_item} and an empty hand.",
            ItemUse.Place, 1, new Color("#8a5a30"), "FS", 0, ItemCategory.Gear, 30f),
        // the barracks (#716, docs/notes/items/barracks-items.md): a night in the army. Cards and chips do nothing
        // but look right in the hand (and fly when thrown); the beer is a drink like the others
        new(ItemId.PlayingCards, "Playing cards", "A Jass deck: held, a fanned hand of five. A night in the barracks needs one.",
            ItemUse.Material, 4, new Color("#ece6d6"), "PC", 0, ItemCategory.Cosmetic, 4f),
        new(ItemId.PokerChips, "Poker chips", "A stack of chips in red, blue, green and white. Worth nothing but the bragging.",
            ItemUse.Material, 50, new Color("#c82a2a"), "PK", 0, ItemCategory.Cosmetic, 12f),
        Eat(ItemId.BeerBottle, "Beer", 6, "#7a4a1a", "BE", 10, ItemCategory.Water, 3) with { DrinkMl = 330f, Abv = 0.05f },
        // playing together (#1266): the shared pot's wine and kirsch; their alcohol is the alcohol plan's (#1271)
        Eat(ItemId.WhiteWine, "Fendant", 4, "#e8d878", "WW", 5, ItemCategory.Water, 9) with
            { Blurb = "A Valais white. {use_item} to drink a glass. At a shared pot, the fondue's wine: everyone at the table climbs warmer.", DrinkMl = 100f, Abv = 0.12f },
        Eat(ItemId.Kirsch, "Kirsch", 4, "#f2f0ea", "KI", 2, ItemCategory.Water, 14) with
            { Blurb = "Cherry spirit. {use_item} to drink a shot. At a shared pot, a dash in the fondue: everyone at the table gets their breath back faster.", DrinkMl = 20f, Abv = 0.40f },
        // alcohol (#1271): the driver's beer and the two breathalyzers
        // the Christmas markets (#1348): the stalls' mulled wine (2 dl, 10 %, through AlcoholService.ServeDrink when drunk) and the ornaments stall's bauble
        Eat(ItemId.GluehweinMug, "Glühwein (mug)", 3, "#8a1a2a", "GM", 20, ItemCategory.Water, 5) with
            { Blurb = "{use_item} to drink. Mulled red wine, 2 dl at 10 %: warm for 4 minutes (climbing costs a quarter less). Bought at the Christmas market.", DrinkMl = 200f, Abv = 0.10f, Buff = Player.StaminaBuff.Warm, BuffSeconds = 240f },
        // the Escalade (#1351): chocolate from the smashed Marmite and the pot's soup
        Eat(ItemId.MarmiteChocolate, "Marmite chocolate", 10, "#4a2a18", "MC", 30, ItemCategory.Food, 3) with
            { Blurb = "{use_item} to eat. A shard of the Marmite's chocolate shell, smashed at the Escalade." },
        Eat(ItemId.SoupeEscalade, "Soupe de l'Escalade", 5, "#d89a4a", "SE", 45, ItemCategory.Food, 4) with
            { Blurb = "{use_item} to eat. The Escalade's vegetable soup, a bowl from the pot: warm for 3 minutes.", Buff = Player.StaminaBuff.Warm, BuffSeconds = 180f },
        // the Fasnacht (#1357): the Räppli to throw and the Larven (masks) from the stall
        new(ItemId.Raeppli, "Räppli", "{use_item} throws a handful of confetti. Everyone near sees it; thrown at the Fasnacht it also counts towards the party's score.",
            ItemUse.Confetti, 99, new Color("#e8a020"), "RP", 0, ItemCategory.Cosmetic, 1f),
        Hat(ItemId.LarveWaggis, "Larve: Waggis", "#e8d8b0", "LW"),
        Hat(ItemId.LarveDante, "Larve: Alti Dante", "#d8b8a0", "LD"),
        Hat(ItemId.LarveHarlekin, "Larve: Harlekin", "#e8e0e0", "LH"),
        Hat(ItemId.LarveTeufel, "Larve: Teufel", "#c82020", "LT"),
        // the Sechseläuten (#1358): a Cervelat grilled on the Böögg's embers
        Eat(ItemId.BooggCervelat, "Grilled Cervelat", 14, "#b0502e", "CV", 40, ItemCategory.Food, 3) with
            { Blurb = "{use_item} to eat. A Cervelat grilled on the embers of the Böögg's pyre, the Zürich way: warm for 2 minutes.", Buff = Player.StaminaBuff.Warm, BuffSeconds = 120f },
        // the Zibelemärit (#1373): the market's onion braid, tart and soup, and the confetti egg (thrown like the Räppli)
        new(ItemId.Zwiebelzopf, "Zwiebelzopf", "A braid of onions from the Zibelemärit. Worth nothing but the look in the hand.",
            ItemUse.Material, 10, new Color("#c8923c"), "ZZ", 0, ItemCategory.Cosmetic, 6f),
        Eat(ItemId.Zibelechueche, "Zibelechueche", 6, "#d8b068", "ZC", 40, ItemCategory.Food, 4) with
            { Blurb = "{use_item} to eat. Bern's onion tart, a slice from the Zibelemärit." },
        Eat(ItemId.Mehlsuppe, "Mehlsuppe", 5, "#c8a070", "MS", 40, ItemCategory.Food, 3) with
            { Blurb = "{use_item} to eat. The Zibelemärit's flour soup from the kettle: warm for 3 minutes.", Buff = Player.StaminaBuff.Warm, BuffSeconds = 180f },
        new(ItemId.Konfettiei, "Confetti egg", "{use_item} throws it as a burst of confetti. Everyone near sees it; thrown at the Zibelemärit it counts towards the party's score.",
            ItemUse.Confetti, 30, new Color("#f0e0b0"), "KE", 0, ItemCategory.Cosmetic, 1f),
        // player birthdays (#1423, docs/notes/occasions/birthdays.md): the party hat, the yearly collectibles, the gift, the cake, the rockets
        Hat(ItemId.PartyHat, "Party hat", "#ec5c9e", "PH") with
            { Blurb = "A paper party hat from a birthday gift. {use_item} puts it on; on your birthday you wear one anyway, while nothing else is on your head." },
        Hat(ItemId.BirthdayCrown, "Birthday crown", "#eeb833", "BC") with { Blurb = Collectible("A gold paper crown"), Value = 25 },
        Hat(ItemId.CandleHat, "Candle hat", "#3f8ceb", "CH") with { Blurb = Collectible("A party hat with one big candle on top, lit"), Value = 25 },
        Hat(ItemId.CakeHat, "Cake hat", "#d29462", "KH") with { Blurb = Collectible("A little two-tier cake with three candles, to wear"), Value = 25 },
        Hat(ItemId.PropellerCap, "Propeller cap", "#fad138", "PC") with { Blurb = Collectible("A beanie in four colours with a propeller"), Value = 25 },
        Hat(ItemId.BalloonHat, "Balloon hat", "#ec5c9e", "BH") with { Blurb = Collectible("A headband with three balloons"), Value = 25 },
        new(ItemId.BirthdayGift, "Birthday gift", "Happy birthday! {use_item} opens it.",
            ItemUse.Open, 1, new Color("#e6609e"), "GI", 0, ItemCategory.Cosmetic, 0f),
        new(ItemId.BirthdayCake, "Birthday cake", "{use_item} sets it down where the ghost shows: a table is best. Everyone near takes a slice with {interact_mount}, for a burst of stamina.",
            ItemUse.Place, 1, new Color("#d29462"), "CK", 0, ItemCategory.Food, 0f),
        new(ItemId.BirthdayRocket, "Birthday rocket", "{use_item} lights a minute of fireworks of your own where you stand, on your birthday. Everyone near sees it.",
            ItemUse.Firework, 3, new Color("#3f8ceb"), "BR", 0, ItemCategory.Gear, 0f),
        new(ItemId.BoardingPass, "Boarding pass", "{use_item} reads it: the flight, the gate and your seat. Lost it? Any check-in desk or kiosk prints another.",
            ItemUse.Read, 1, new Color("#e8ecf0"), "BP", 0, ItemCategory.Gear, 0f),
        new(ItemId.CarKey, "Rental car key", "{use_item} says where your rental car stands, and the compass leads there. Lost it? Any airport's rental desk has another.",
            ItemUse.Read, 1, new Color("#3a3d44"), "RK", 0, ItemCategory.Gear, 0f),
        // staff doors (#3301): in the front room of a shop or bank, now and then
        new(ItemId.StaffKey, "Staff key", "The key to one business's staff door. Carry it and {interact_mount} at that door opens it.",
            ItemUse.Material, 1, new Color("#b33a30"), "SK", 0, ItemCategory.Gear, 0f),
        new(ItemId.StaffCard, "Staff card", "The card for one business's card readers. Carry it and {interact_mount} at its staff door opens it.",
            ItemUse.Material, 1, new Color("#1f735f"), "SC", 0, ItemCategory.Gear, 0f),
        // Montreux Jazz (#1394): the festival wristband, given on the first song heard
        new(ItemId.JazzPass, "Jazz pass", "The Montreux Jazz wristband, given for the first song you heard at the lake stage. Worth nothing but the look in the hand.",
            ItemUse.Material, 1, new Color("#e0a030"), "JP", 0, ItemCategory.Cosmetic, 2f),
        // the Chalandamarz (#1356): the first march's hand bell (the procession's tart is the existing Engadiner Nusstorte)
        new(ItemId.ChalandaTreichel, "Chalanda Treichel", "A child's hand Treichel from the Chalandamarz procession. Worth nothing but the sound.",
            ItemUse.Material, 5, new Color("#c99a3a"), "CT", 0, ItemCategory.Cosmetic, 8f),
        // the 1 August (#1355): the lampion is a held light like the torch; the box of fireworks is lit with Use, at night
        new(ItemId.Lampion, "Lampion", "A paper lantern on a stick: a soft light in your hand that everyone sees. Take one at the 1 August lampion stand; the lampion walk needs it.",
            ItemUse.Readout, 1, new Color("#d8402a"), "LA", 0, ItemCategory.Gear, 5f),
        new(ItemId.FireworkBox, "Box of fireworks", "{use_item} lights it where you stand: a 40 s volley of your own, at night during the 1 August. Bought at the 1 August fireworks stand for Batzen.",
            ItemUse.Firework, 1, new Color("#c0302a"), "FW", 0, ItemCategory.Gear, 9f),
        new(ItemId.ChristmasBauble, "Christmas bauble", "A glass bauble from the market. Worth nothing but the look in the hand.",
            ItemUse.Material, 10, new Color("#c81e24"), "XB", 0, ItemCategory.Cosmetic, 12f),
        Eat(ItemId.BeerAlcoholFree, "Alcohol-free beer", 6, "#b8a050", "BA", 8, ItemCategory.Water, 3) with
            { Blurb = "{use_item} to drink. 0.5 %: the Swiss driver's choice.", DrinkMl = 330f, Abv = 0.005f },
        new(ItemId.Breathalyzer, "Breathalyzer", "An electronic one. {use_item} blows into it for 5 s and its screen reads your per mille and mg/L; wait 15 min after a drink. {interact_mount} at a player offers them a test.",
            ItemUse.Breath, 1, new Color("#38485a"), "BR", 0, ItemCategory.Gear, 120f),
        new(ItemId.BreathTestSingle, "Breath test", "Single use. {use_item} blows into the crystal tube for 5 s: green under 0.5 per mille, amber over. Then it is used up.",
            ItemUse.Breath, 4, new Color("#c8d8c0"), "BT", 0, ItemCategory.Gear, 4f),
        new(ItemId.Gamelle, "Gamelle", "The army's three-part mess tin in olive aluminium: pot, dish and lid on a wire bail.",
            ItemUse.Material, 2, new Color("#707a58"), "GA", 0, ItemCategory.Gear, 14f),
        // the cardboard box (#3294)
        new(ItemId.CardboardBox, "Cardboard box", "{use_item} gets under it, {use_item} again or {jump} comes out. Slow, hands full of nothing, and only your shoes show. Stand still and nobody looks twice.",
            ItemUse.Box, 1, new Color("#ad824f"), "CB", 0, ItemCategory.Gear, 6f),
        // the travel network (#1226): the travelcards; the server keeps who holds one (TravelBook), the card is its picture
        new(ItemId.GaCard, "GA travelcard", "The Generalabonnement: trains, buses and ships free, cable cars half price, and travel from anywhere: the map, the Journal, the phone.",
            ItemUse.Material, 1, new Color("#c8102e"), "GA", 0, ItemCategory.Gear, 0f),
        new(ItemId.HalfFare, "Half-fare travelcard", "Every fare of the travel network halved, cable cars included.",
            ItemUse.Material, 1, new Color("#c8102e"), "HT", 0, ItemCategory.Gear, 0f),
        // Versteckis (#1268): the round kit, lent for a game only (the pack is put aside, as in a Battle Royale)
        new(ItemId.VsTag, "Gfunde! (tag)", "{use_item} tags the prop the crosshair is on, within 2.5 m. A miss costs 4 s.",
            ItemUse.Round, 1, new Color("#e8b020"), "TG", 0, ItemCategory.Gear, 0f),
        new(ItemId.VsSniff, "Schnüffle (sniff)", "{use_item}: for 3 s every hider within 30 m gives off a puff of pollen, a few metres off. 3 charges, one back a minute.",
            ItemUse.Round, 1, new Color("#e8d850"), "SN", 0, ItemCategory.Gear, 0f),
        new(ItemId.VsDecoy, "Lockvogel (decoy)", "{use_item} leaves a still copy of your prop at your feet for 60 s. Once a round.",
            ItemUse.Round, 1, new Color("#8a6a40"), "LV", 0, ItemCategory.Gear, 0f),
        new(ItemId.VsSprint, "Gump (sprint)", "{use_item} or {sprint}: a 2 s burst, heard within 25 m. Back in 30 s.",
            ItemUse.Round, 1, new Color("#c86a30"), "GU", 0, ItemCategory.Gear, 0f),
        new(ItemId.VsMoo, "Muuh (voice)", "{use_item} makes your prop's sound, heard within 60 m: a point, five a round.",
            ItemUse.Round, 1, new Color("#5a3a20"), "MU", 0, ItemCategory.Gear, 0f),
        new(ItemId.VsDisguise, "Disguise", "{use_item} picks the prop you become; Aim + {use_item} copies the one you look at.",
            ItemUse.Round, 1, new Color("#3f7a3a"), "DG", 0, ItemCategory.Gear, 0f),
    };

    private static ItemDef Seed(ItemId id, string name, string tint, string glyph, float value) =>
        new(id, name, "{use_item} sows the ploughed field cell ahead: one bag covers about 800 m².",
            ItemUse.Farm, 20, new Color(tint), glyph, 0, ItemCategory.Produce, value);

    private static ItemDef Crop(ItemId id, string name, string blurb, int stack, string tint, string glyph, float value) =>
        new(id, name, blurb + " Sell it at a farm co-op, or make something of it.",
            ItemUse.Material, stack, new Color(tint), glyph, 0, ItemCategory.Produce, value);

    /// <summary>A fish's worth in CHF, roughly the Léman fishers' prices per kg times a typical catch (docs/notes/items/fishing.md).</summary>
    // a method, not a table: All (above) is built before any later static field is set
    private static (float Value, string Tint, int Stack) FishLook(ItemId id) => id switch
    {
        ItemId.BrownTrout => (8, "#8a7a4a", 5),
        ItemId.LakeTrout => (16, "#9aa0a0", 2),
        ItemId.RainbowTrout => (5, "#b0a0c0", 5),
        ItemId.BrookTrout => (5, "#6a6a4a", 5),
        ItemId.ArcticChar => (12, "#c86a4a", 5),
        ItemId.Namaycush => (14, "#707a68", 2),
        ItemId.Grayling => (9, "#8a90a0", 5),
        ItemId.Whitefish => (7, "#c8d0d8", 5),
        ItemId.Perch => (4, "#8aa040", 10),
        ItemId.Pike => (14, "#6a8a40", 2),
        ItemId.Zander => (15, "#a0a088", 2),
        ItemId.Wels => (20, "#4a4a48", 1),
        ItemId.Burbot => (7, "#7a6a40", 5),
        ItemId.LargemouthBass => (6, "#6a8a50", 5),
        ItemId.Carp => (6, "#b89a40", 2),
        ItemId.Tench => (4, "#6a7a30", 5),
        ItemId.Roach => (1, "#c0c8d0", 10),
        ItemId.Rudd => (1, "#c8b070", 10),
        ItemId.Bream => (3, "#a8a890", 5),
        ItemId.Chub => (2, "#9aa0a8", 5),
        ItemId.Barbel => (4, "#a08a60", 5),
        ItemId.Agone => (3, "#d0d8e0", 10),
        ItemId.RoundGoby => (1, "#6a6050", 10),
        _ => throw new ArgumentException($"no look for fish {id}"),
    };

    /// <summary>Raw fish: eaten raw it barely feeds; cooked at a fire it is a meal (Crafting.Recipes).</summary>
    private static ItemDef Fish(Fishing.FishSpecies f)
    {
        var (value, tint, stack) = FishLook(f.Item);
        string dish = Fishing.FishCatalog.DishOf(f.Item) switch
        {
            (Fishing.Dish.PerchFillets, var n) => $"{n} make filets de perche",
            (Fishing.Dish.FishSoup, var n) => $"{n} make a fish soup",
            _ => "grill it",
        };
        string glyph = string.Concat(f.Name.Split(' ').Take(2).Select(w => char.ToUpperInvariant(w[0])));
        return new(f.Item, f.Name, $"{f.German} / {f.French}, {f.Latin}. {f.Fact} At a fire, {dish}; groceries buy it. {{use_item}} eats it raw (+8).",
            ItemUse.Consume, stack, new Color(tint), glyph, 8, ItemCategory.Food, value);
    }

    private static ItemDef Gadget(ItemId id, string name, string blurb, string tint, string glyph, float value) =>
        new(id, name, blurb + " {aim_item} + {use_item} on your own takes it back.", ItemUse.Gadget, 1, new Color(tint), glyph, 0, ItemCategory.Gear, value);

    private static ItemDef Bag(ItemId id, string name, string tint, string glyph, int slots, float value) =>
        new(id, name, $"Wear it in the bag slot for {slots} more pack slots. {{use_item}} or a click on the bag slot puts it on.",
            ItemUse.Bag, 1, new Color(tint), glyph, 0, ItemCategory.Gear, value, slots);

    /// <summary>The food that feeds the stamina meter (#1225, <c>docs/notes/player/stamina.md</c>).</summary>
    private static ItemDef StaminaFood(ItemDef d) => d.Id switch
    {
        ItemId.EnergyBar => d with { Stamina = 50f, Blurb = "{use_item} to eat. Restores 35 health and 50 stamina." },
        ItemId.Chocolate => d with { Stamina = 30f, Blurb = d.Blurb + " And 30 stamina." },
        ItemId.HotChocolate => d with { Buff = Player.StaminaBuff.Warm, BuffSeconds = 240f, Blurb = d.Blurb + " Warm for 4 min: climbing costs a quarter less." },
        ItemId.Fondue => d with { Buff = Player.StaminaBuff.Fed, BuffSeconds = 300f, Blurb = d.Blurb + " Fed for 5 min: +25 max stamina, full at once." },
        _ => d,
    };

    private static ItemDef Eat(ItemId id, string name, int stack, string tint, string glyph, float heal,
        ItemCategory category, float value) =>
        new(id, name, $"{{use_item}} to {(category == ItemCategory.Water ? "drink" : category == ItemCategory.Medical ? "apply" : "eat")}. Restores {heal:F0} health.",
            ItemUse.Consume, stack, new Color(tint), glyph, heal, category, value);

    /// <summary>Errand cargo (#1267): carried for a hand-over, worth nothing, never bought by a shop.</summary>
    private static ItemDef Cargo(ItemId id, string name, string blurb, string tint, string glyph) =>
        new(id, name, blurb, ItemUse.Material, 20, new Color(tint), glyph, 0, ItemCategory.Gear, 0f);

    /// <summary>The five birthday collectibles (#1423): the gift of a year holds <c>BirthdayRules.CollectibleIndex(year, 5)</c>.</summary>
    public static readonly ItemId[] BirthdayCollectibles = [ItemId.BirthdayCrown, ItemId.CandleHat, ItemId.CakeHat, ItemId.PropellerCap, ItemId.BalloonHat];

    private static string Collectible(string what) =>
        $"{what}: a birthday collectible, one a year in the birthday gift, a new one each year. {{use_item}} puts it on.";

    /// <summary>A Fass 90 (#2489): a rifle or a precision rifle in a colour, worth what its family's gun is.</summary>
    private static ItemDef Fass90Def(FassVariant v) =>
        new(v.Id, v.Name, v.Blurb, ItemUse.Shoot, 1, new Color(v.Furniture), v.Precision ? "FP" : "FA", 0, ItemCategory.Gear, v.Precision ? 1200f : 900f);

    private static ItemDef Hat(ItemId id, string name, string tint, string glyph) =>
        new(id, name, "{use_item} puts it on your head, in place of what was there. Others see you wearing it.",
            ItemUse.Wear, 1, new Color(tint), glyph, 0, ItemCategory.Cosmetic, 10, Slot: WearSlot.Head);

    /// <summary>A look from the wardrobe as an item: one to a slot, worn in its body slot.</summary>
    private static ItemDef Cloth(Garment g)
    {
        string look = g.Style switch
        {
            GarmentStyle.Gothic => " Gothic.",
            GarmentStyle.Kawaii => " Kawaii.",
            GarmentStyle.Special => $" Rare: a {Garments.FinishName(g.Finish)} finish that moves.",
            _ when g.Finish == Finish.Camo => " The army's TAZ 90 camouflage.",
            _ when g.Finish == Finish.Pvc => " Gothic. Glossy PVC.",
            GarmentStyle.Workwear => " Building-site workwear.",
            GarmentStyle.Alien => " From another world.",
            GarmentStyle.Alpine => " The Alpine set, from the mountains' chests.",
            GarmentStyle.Together => " Earned playing together: never found, never made.",
            _ => "",
        };
        string covers = g.CoversBottom ? " One piece: it takes the bottom slot too." : "";
        string glyph = string.Concat(g.Name.Split(' ', '-').Where(w => w.Length > 0).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        float value = g.Style switch { GarmentStyle.Special => 300f, GarmentStyle.Basic => 20f, _ => 45f };
        // a finish's tint is what it looks like at a glance, not its plain base colour
        var tint = g.Finish switch
        {
            Finish.Rainbow => new Color("ff4fa8"), Finish.Disco => new Color("d8dce8"), Finish.Galaxy => new Color("5a2a9a"),
            Finish.Holo => new Color("a8f0f8"), Finish.Glitch => new Color("30f0c8"), Finish.Lava => new Color("f05a10"),
            Finish.Neon => new Color("30f0ff"), _ => g.A,
        };
        return new(g.Item, g.Name, $"{{use_item}} puts it on ({Garments.SlotName(g.Slot)}), in place of what was there.{look}{covers}",
            ItemUse.Wear, 1, tint, glyph, 0, ItemCategory.Clothing, value, Slot: g.Slot);
    }

    private static ItemDef Mat(ItemId id, string name, int stack, string tint, string glyph,
        ItemCategory category, float value) =>
        new(id, name, category == ItemCategory.Part
                ? "A vehicle part. Keep it for building or trading."
                : "A material. Keep it for building or trading.",
            ItemUse.Material, stack, new Color(tint), glyph, 0, category, value);

    private static readonly Dictionary<ItemId, ItemDef> ById = All.ToDictionary(d => d.Id);

    public static ItemDef? Get(ItemId id) => ById.GetValueOrDefault(id);

    /// <summary>
    /// Aim + Use throws it (<see cref="ThrowAim"/>): anything whose Aim means nothing else. Optics,
    /// cameras and guns aim, a print aims where it sticks, a flag where it is planted, and a GPS or
    /// money is not something to lob at a hillside.
    /// </summary>
    public static bool Throwable(ItemDef? def) =>
        def != null && def.Id != ItemId.Francs && def.Use is ItemUse.Throw or ItemUse.Consume or ItemUse.Material or ItemUse.Wear;

    // ------------------------------------------------------------------------------------
    // meshes
    // ------------------------------------------------------------------------------------

    private static readonly Dictionary<ItemId, ArrayMesh> HandMeshes = new();
    private static ArrayMesh? _foreEnd;

    /// <summary>The shotgun's slide handle, origin where it sits at rest (the viewmodel and the hand slide it along Z to pump).</summary>
    [Showcase("Parts", "Shotgun fore-end")]
    public static ArrayMesh ShotgunForeEnd()
    {
        if (_foreEnd != null) return _foreEnd;
        var s = new MeshScratch();
        s.Box(new Vector3(0, -0.01f, 0.24f), new Vector3(0.04f, 0.035f, 0.26f), new Color(0.40f, 0.26f, 0.15f));
        return _foreEnd = s.Build();
    }

    private static ArrayMesh? _plantedFlag;
    private static StandardMaterial3D? _material;

    /// <summary>The same shaded vertex-colour material the figures use, so an item is lit like the hand holding it.</summary>
    public static StandardMaterial3D Material => _material ??= HumanMeshBuilder.Material();

    /// <summary>
    /// The material a held item needs instead of the shared vertex-colour <see cref="Material"/>, or
    /// null for that one: items drawn from a texture, which may depend on the stack's
    /// <see cref="ItemStack.Data"/> (a photo shows its own print).
    /// </summary>
    public static Material? HandMaterial(ItemId id, string? data) =>
        id == ItemId.Photo ? PhotoVisuals.Material(data) : null;

    /// <summary>Where an item with a grip of its own sits in the item hand's bone frame (<c>FootPlayer.ItemBoneLocal</c>); null for those held at the wrist's socket.</summary>
    public static Transform3D? InHand(ItemId id) => id switch
    {
        ItemId.BoardingPass => Airports.Passenger.PassMesh.InHand,
        ItemId.CarKey => Airports.Rental.CarKeyMesh.InHand,
        ItemId.StaffKey => StaffItemMesh.KeyInHand,
        ItemId.StaffCard => StaffItemMesh.CardInHand,
        ItemId.SkyBalloon => Airports.Rental.CarKeyMesh.InHand,   // a packet pinched like it (#3293)
        ItemId.CardboardBox => CardboardBoxMesh.InHand,
        _ => null,
    };

    /// <summary>
    /// The item as held: origin at the grip, pointing forward (−Z once built, like every
    /// <see cref="MeshScratch"/> mesh). Real sizes — a 0.12 m camera, not a prop.
    /// </summary>
    public static ArrayMesh? HandMesh(ItemId id)
    {
        if (id == ItemId.None) return null;
        if (HandMeshes.TryGetValue(id, out var cached)) return cached;

        // a textured card (its material: HandMaterial), not a vertex-coloured MeshScratch
        if (id == ItemId.Photo) return HandMeshes[id] = PhotoVisuals.HeldCard;

        var s = new MeshScratch();
        switch (id)
        {
            case ItemId.Binoculars:
            {
                var body = new Color(0.22f, 0.28f, 0.19f);
                var glass = new Color(0.10f, 0.12f, 0.16f);
                foreach (float x in new[] { -0.034f, 0.034f })
                {
                    s.Tube(new Vector3(x, 0.02f, -0.05f), new Vector3(x, 0.02f, 0.07f), 0.024f, 0.028f, body, 8);
                    s.Tube(new Vector3(x, 0.02f, 0.07f), new Vector3(x, 0.02f, 0.078f), 0.026f, glass, 8);
                }
                s.Box(new Vector3(0, 0.03f, 0.0f), new Vector3(0.05f, 0.018f, 0.05f), body);
                break;
            }
            case ItemId.SmartBinoculars:
            {
                var body = new Color(0.14f, 0.20f, 0.24f);
                var glass = new Color(0.10f, 0.12f, 0.16f);
                foreach (float x in new[] { -0.034f, 0.034f })
                {
                    s.Tube(new Vector3(x, 0.02f, -0.05f), new Vector3(x, 0.02f, 0.07f), 0.024f, 0.028f, body, 8);
                    s.Tube(new Vector3(x, 0.02f, 0.07f), new Vector3(x, 0.02f, 0.078f), 0.026f, glass, 8);
                }
                s.Box(new Vector3(0, 0.03f, 0.0f), new Vector3(0.05f, 0.018f, 0.05f), body);
                s.Box(new Vector3(0, 0.043f, -0.01f), new Vector3(0.04f, 0.006f, 0.03f), new Color(0.25f, 0.95f, 1.0f));   // the small screen
                break;
            }
            case ItemId.Camera:
            {
                var body = new Color(0.12f, 0.12f, 0.13f);
                s.Box(new Vector3(0, 0.04f, 0), new Vector3(0.13f, 0.085f, 0.06f), body);
                s.Box(new Vector3(-0.04f, 0.09f, -0.005f), new Vector3(0.03f, 0.015f, 0.03f), new Color(0.6f, 0.6f, 0.62f));
                s.Tube(new Vector3(0.01f, 0.04f, 0.03f), new Vector3(0.01f, 0.04f, 0.085f), 0.028f, 0.026f, new Color(0.30f, 0.30f, 0.32f), 10);
                s.Tube(new Vector3(0.01f, 0.04f, 0.085f), new Vector3(0.01f, 0.04f, 0.09f), 0.022f, new Color(0.15f, 0.25f, 0.35f), 10);
                break;
            }
            case ItemId.Gps:
            {
                // the screen faces +Z, toward the holder's camera (in first person a texture quad is drawn on top)
                var body = new Color(0.95f, 0.78f, 0.12f);
                s.Box(new Vector3(0, 0.07f, 0), new Vector3(0.085f, 0.15f, 0.028f), body);
                s.Box(new Vector3(0, 0.075f, 0.0145f), new Vector3(0.074f, 0.063f, 0.002f), new Color(0.35f, 0.55f, 0.40f));
                foreach (float x in new[] { -0.02f, 0.02f })
                    s.Box(new Vector3(x, 0.022f, 0.0145f), new Vector3(0.022f, 0.012f, 0.002f), new Color(0.15f, 0.15f, 0.15f));
                s.Tube(new Vector3(0.03f, 0.145f, 0), new Vector3(0.03f, 0.19f, 0), 0.007f, new Color(0.1f, 0.1f, 0.1f));
                break;
            }
            case ItemId.SwissFlag:
                AppendFlag(s, pole: 0.95f, cloth: 0.26f, bottom: -0.35f);
                break;
            case ItemId.TrafficTool:
                // a little traffic cone on a grip: orange, a white band, a dark foot
                s.Box(new Vector3(0, -0.02f, 0), new Vector3(0.03f, 0.1f, 0.03f), new Color(0.15f, 0.15f, 0.17f));
                s.Box(new Vector3(0, 0.04f, 0), new Vector3(0.09f, 0.015f, 0.09f), new Color(0.15f, 0.15f, 0.17f));
                s.Tube(new Vector3(0, 0.045f, 0), new Vector3(0, 0.11f, 0), 0.04f, 0.026f, new Color(0.95f, 0.45f, 0.08f), 10);
                s.Tube(new Vector3(0, 0.11f, 0), new Vector3(0, 0.135f, 0), 0.026f, 0.019f, new Color(0.95f, 0.95f, 0.92f), 10);
                s.Tube(new Vector3(0, 0.135f, 0), new Vector3(0, 0.19f, 0), 0.019f, 0.006f, new Color(0.95f, 0.45f, 0.08f), 10);
                break;
            case ItemId.EnergyBar:
                s.Box(new Vector3(0, 0.02f, 0.02f), new Vector3(0.035f, 0.018f, 0.13f), new Color(0.95f, 0.50f, 0.10f));
                s.Box(new Vector3(0, 0.02f, 0.02f), new Vector3(0.036f, 0.019f, 0.03f), new Color(0.35f, 0.15f, 0.08f));
                break;
            case ItemId.WaterBottle:
                s.Tube(new Vector3(0, -0.04f, 0), new Vector3(0, 0.15f, 0), 0.035f, new Color(0.30f, 0.60f, 0.95f), 10);
                s.Tube(new Vector3(0, 0.15f, 0), new Vector3(0, 0.19f, 0), 0.035f, 0.015f, new Color(0.30f, 0.60f, 0.95f), 10);
                s.Tube(new Vector3(0, 0.19f, 0), new Vector3(0, 0.21f, 0), 0.016f, new Color(0.9f, 0.9f, 0.92f), 8);
                break;
            case ItemId.Shotgun:
            {
                var wood = new Color(0.40f, 0.26f, 0.15f);
                var steel = new Color(0.22f, 0.23f, 0.25f);
                s.Box(new Vector3(0, -0.03f, -0.22f), new Vector3(0.04f, 0.09f, 0.34f), wood);      // stock
                s.Box(new Vector3(0, 0.01f, 0.02f), new Vector3(0.045f, 0.06f, 0.16f), steel);     // action
                // the fore-end is its own mesh (ShotgunForeEnd): it slides back and forth to pump
                foreach (float x in new[] { -0.011f, 0.011f })
                    s.Tube(new Vector3(x, 0.03f, 0.08f), new Vector3(x, 0.03f, 0.72f), 0.011f, steel, 6);
                s.Box(new Vector3(0, 0.048f, 0.40f), new Vector3(0.012f, 0.006f, 0.64f), new Color(0.55f, 0.56f, 0.6f));   // rib between the barrels
                s.Box(new Vector3(0, 0.056f, 0.70f), new Vector3(0.009f, 0.012f, 0.012f), new Color(1f, 0.85f, 0.25f));   // front bead
                break;
            }
            case ItemId.Pistol:
            {
                var steel = new Color(0.16f, 0.16f, 0.18f);
                s.Box(new Vector3(0, -0.045f, -0.01f), new Vector3(0.03f, 0.09f, 0.035f), new Color(0.10f, 0.10f, 0.11f));  // grip
                s.Box(new Vector3(0, 0.02f, 0.05f), new Vector3(0.03f, 0.035f, 0.18f), steel);                              // slide
                s.Box(new Vector3(0, 0.042f, 0.13f), new Vector3(0.006f, 0.008f, 0.006f), new Color(1f, 0.85f, 0.25f));     // front sight
                break;
            }
            case ItemId.HuntingRifle:
            {
                var wood = new Color(0.42f, 0.28f, 0.16f);
                var steel = new Color(0.20f, 0.21f, 0.23f);
                s.Box(new Vector3(0, -0.03f, -0.20f), new Vector3(0.04f, 0.09f, 0.34f), wood);
                s.Box(new Vector3(0, 0.0f, 0.18f), new Vector3(0.045f, 0.05f, 0.42f), wood);
                s.Tube(new Vector3(0, 0.03f, 0.05f), new Vector3(0, 0.03f, 0.80f), 0.010f, steel, 6);
                s.Tube(new Vector3(0, 0.085f, -0.02f), new Vector3(0, 0.085f, 0.26f), 0.018f, new Color(0.08f, 0.08f, 0.09f), 8);   // scope
                break;
            }
            case ItemId.Knife:
            {
                s.Box(new Vector3(0, 0.0f, 0.0f), new Vector3(0.022f, 0.028f, 0.10f), new Color(0.80f, 0.10f, 0.12f));   // the red handle
                s.Box(new Vector3(0, 0.003f, 0.10f), new Vector3(0.006f, 0.022f, 0.10f), new Color(0.80f, 0.82f, 0.86f)); // blade
                break;
            }
            case ItemId.Sword:
            {
                // a bright arming sword: leather grip, round pommel, crossguard, a long flat blade with a diamond point
                var leather = new Color(0.30f, 0.18f, 0.12f);
                var gold = new Color(0.86f, 0.68f, 0.22f);
                var steel = new Color(0.80f, 0.83f, 0.88f);
                s.Tube(new Vector3(0, 0, -0.17f), new Vector3(0, 0, 0.05f), Avatar.HandGrip.Sword.HandleRadius, leather, 12);   // the handle: two fists long, as thick as the fist's ring (HandGrip)
                s.Box(new Vector3(0, 0, -0.185f), new Vector3(0.04f, 0.04f, 0.04f), gold);                       // pommel
                s.Box(new Vector3(0, 0, 0.062f), new Vector3(0.20f, 0.026f, 0.03f), gold);                       // crossguard
                s.Box(new Vector3(0, 0, 0.45f), new Vector3(0.010f, 0.046f, 0.80f), steel);                      // blade
                s.Box(new Vector3(0, 0, 0.45f), new Vector3(0.0125f, 0.010f, 0.76f), new Color(0.62f, 0.66f, 0.72f));   // fuller
                s.Box(new Vector3(0, 0, 0.87f), new Vector3(0.0092f, 0.033f, 0.033f), steel, new Basis(Vector3.Right, Mathf.Pi / 4f));   // point
                break;
            }
            case ItemId.Alphorn:
            {
                // carried on the shoulder: a long wooden tube, the bell low in front
                var wood = new Color(0.55f, 0.36f, 0.18f);
                s.Tube(new Vector3(0, 0.06f, -0.05f), new Vector3(0, -0.25f, 0.9f), 0.02f, 0.035f, wood, 8);
                s.Tube(new Vector3(0, -0.25f, 0.9f), new Vector3(0, -0.36f, 1.12f), 0.035f, 0.11f, wood, 10);
                s.Tube(new Vector3(0, -0.24f, 0.88f), new Vector3(0, -0.26f, 0.92f), 0.04f, new Color(0.25f, 0.15f, 0.08f), 8);   // a band
                break;
            }
            case ItemId.FishingRod:
            {
                // a 2.3 m rod held up ahead: cork grip, a reel under it, the blank tapering to a light tip
                var cork = new Color(0.72f, 0.56f, 0.36f);
                var blank = new Color(0.20f, 0.24f, 0.20f);
                s.Tube(new Vector3(0, -0.05f, -0.28f), new Vector3(0, 0.02f, 0.12f), 0.016f, 0.014f, cork, 8);
                s.Tube(new Vector3(0, 0.02f, 0.12f), Fishing.FishingVisuals.RodTip, 0.010f, 0.003f, blank, 6);
                s.Tube(new Vector3(0, -0.06f, -0.02f), new Vector3(0, -0.06f, 0.05f), 0.035f, new Color(0.70f, 0.70f, 0.72f), 10);   // the reel
                s.Box(new Vector3(0, -0.035f, 0.015f), new Vector3(0.01f, 0.03f, 0.012f), new Color(0.55f, 0.55f, 0.58f));
                s.Box(new Vector3(0.045f, -0.06f, 0.015f), new Vector3(0.012f, 0.05f, 0.008f), new Color(0.15f, 0.15f, 0.15f));   // the crank
                break;
            }
            case ItemId.FonduePot:
            {
                var red = new Color(0.80f, 0.15f, 0.12f);
                s.Tube(new Vector3(0, -0.06f, 0.08f), new Vector3(0, 0.04f, 0.08f), 0.09f, 0.11f, red, 12);   // the caquelon
                s.Tube(new Vector3(0, 0.035f, 0.08f), new Vector3(0, 0.045f, 0.08f), 0.10f, new Color(0.98f, 0.86f, 0.45f), 12);   // cheese
                s.Box(new Vector3(0, 0.0f, -0.05f), new Vector3(0.025f, 0.02f, 0.14f), red);   // the handle
                break;
            }
            case ItemId.Bergkristall:
            {
                // a cluster of six-sided points, clear and a little blue
                var clear = new Color(0.82f, 0.92f, 1.0f);
                s.Tube(new Vector3(0, -0.02f, 0), new Vector3(0, 0.07f, 0.01f), 0.016f, 0.003f, clear, 6);
                s.Tube(new Vector3(0.012f, -0.02f, 0), new Vector3(0.04f, 0.04f, 0.0f), 0.011f, 0.002f, clear, 6);
                s.Tube(new Vector3(-0.012f, -0.02f, 0.004f), new Vector3(-0.035f, 0.035f, 0.012f), 0.01f, 0.002f, new Color(0.9f, 0.95f, 1f), 6);
                s.Box(new Vector3(0, -0.025f, 0), new Vector3(0.05f, 0.012f, 0.04f), new Color(0.45f, 0.43f, 0.40f));
                break;
            }
            case ItemId.TreasureDetector:
            {
                // a dowsing-rod-like probe: a handle, a box with its dial, a ring coil at the end
                var green = new Color(0.25f, 0.55f, 0.45f);
                var black = new Color(0.08f, 0.08f, 0.09f);
                s.Tube(new Vector3(0, -0.04f, -0.06f), new Vector3(0, 0.0f, 0.06f), 0.014f, black, 8);
                s.Box(new Vector3(0, 0.025f, 0.02f), new Vector3(0.06f, 0.035f, 0.08f), green);
                s.Box(new Vector3(0, 0.0485f, 0.02f), new Vector3(0.035f, 0.012f, 0.03f), new Color(0.6f, 0.95f, 0.6f));
                s.Tube(new Vector3(0, 0.01f, 0.06f), new Vector3(0, -0.12f, 0.36f), 0.008f, new Color(0.7f, 0.72f, 0.75f), 6);
                s.Ring(new Vector3(0, -0.13f, 0.4f), Vector3.Up, 0.045f, 0.06f, 0.012f, black, 14);
                break;
            }
            case ItemId.BottledGust:
            {
                // a corked glass bottle, a swirl of wind inside
                var glass = new Color(0.70f, 0.88f, 1.0f);
                s.Tube(new Vector3(0, -0.06f, 0.02f), new Vector3(0, 0.05f, 0.02f), 0.032f, glass, 10);
                s.Tube(new Vector3(0, 0.05f, 0.02f), new Vector3(0, 0.09f, 0.02f), 0.032f, 0.012f, glass, 10);
                s.Tube(new Vector3(0, 0.09f, 0.02f), new Vector3(0, 0.11f, 0.02f), 0.013f, new Color(0.62f, 0.45f, 0.28f), 8);
                s.Ring(new Vector3(0, 0.0f, 0.02f), Vector3.Up, 0.012f, 0.022f, 0.004f, new Color(0.95f, 0.98f, 1f), 10);
                break;
            }
            case ItemId.TravelFlag:
            {
                // held furled: the pole and the rolled yellow pennant
                s.Tube(new Vector3(0, -0.2f, 0), new Vector3(0, 0.55f, 0), 0.01f, new Color(0.75f, 0.72f, 0.68f));
                s.Tube(new Vector3(0, 0.25f, 0), new Vector3(0, 0.5f, 0), 0.025f, new Color(0.98f, 0.80f, 0.10f), 6);
                break;
            }
            case ItemId.SmokeCanister:
            {
                var grey = new Color(0.62f, 0.64f, 0.62f);
                s.Tube(new Vector3(0, -0.06f, 0.02f), new Vector3(0, 0.08f, 0.02f), 0.035f, grey, 10);
                s.Tube(new Vector3(0, 0.08f, 0.02f), new Vector3(0, 0.10f, 0.02f), 0.02f, new Color(0.2f, 0.2f, 0.2f), 8);   // the cap
                s.Box(new Vector3(0.035f, 0.05f, 0.02f), new Vector3(0.008f, 0.06f, 0.015f), new Color(0.85f, 0.75f, 0.2f));   // the lever
                break;
            }
            case ItemId.FlareGun:
            {
                var orange = new Color(0.95f, 0.45f, 0.10f);
                s.Box(new Vector3(0, -0.045f, -0.01f), new Vector3(0.03f, 0.09f, 0.035f), orange);
                s.Tube(new Vector3(0, 0.02f, -0.03f), new Vector3(0, 0.02f, 0.16f), 0.022f, orange, 8);
                s.Tube(new Vector3(0, 0.02f, 0.16f), new Vector3(0, 0.02f, 0.17f), 0.018f, new Color(0.15f, 0.15f, 0.15f), 8);
                break;
            }
            case ItemId.ArmorVest:
            {
                var cloth = new Color(0.30f, 0.34f, 0.24f);
                s.Box(new Vector3(0, 0.12f, 0), new Vector3(0.36f, 0.42f, 0.06f), cloth);
                s.Box(new Vector3(0, 0.20f, 0.035f), new Vector3(0.22f, 0.12f, 0.02f), new Color(0.22f, 0.25f, 0.18f));  // plate pocket
                break;
            }
            case ItemId.WitchHat or ItemId.PumpkinHead or ItemId.SantaHat or ItemId.ReindeerAntlers
                or ItemId.LarveWaggis or ItemId.LarveDante or ItemId.LarveHarlekin or ItemId.LarveTeufel
                or ItemId.PartyHat or ItemId.BirthdayCrown or ItemId.CandleHat or ItemId.CakeHat or ItemId.PropellerCap or ItemId.BalloonHat:
                // the real hat, the one a figure wears
                HumanMeshBuilder.AppendHat(s, UnitSport.Occasions.OccasionHats.ForItem(id), new Vector3(0, -0.02f, 0), Vector3.Up * 0.2f);
                break;
            case ItemId.Hammer:
                s.Box(new Vector3(0, 0.0f, 0.0f), new Vector3(0.03f, 0.03f, 0.30f), new Color(0.55f, 0.36f, 0.20f));    // handle
                s.Box(new Vector3(0, 0.0f, 0.16f), new Vector3(0.11f, 0.035f, 0.04f), new Color(0.40f, 0.42f, 0.45f));  // head
                s.Box(new Vector3(-0.07f, 0.0f, 0.16f), new Vector3(0.04f, 0.025f, 0.03f), new Color(0.40f, 0.42f, 0.45f)); // claw
                break;

            case ItemId.Torch:
            {
                // upright like the GPS: a stick, a wrap of cloth soaked in pitch, a flame on top
                s.Tube(new Vector3(0, -0.12f, 0), new Vector3(0, 0.30f, 0), 0.016f, 0.022f, new Color(0.45f, 0.29f, 0.15f), 6);
                s.Tube(new Vector3(0, 0.22f, 0), new Vector3(0, 0.33f, 0), 0.034f, new Color(0.30f, 0.22f, 0.16f), 8);
                s.Box(new Vector3(0, 0.38f, 0), new Vector3(0.06f, 0.09f, 0.06f), new Color(1f, 0.55f, 0.12f));
                s.Box(new Vector3(0, 0.43f, 0), new Vector3(0.035f, 0.07f, 0.035f), new Color(1f, 0.88f, 0.35f));
                break;
            }
            case ItemId.PlayingCards:
                BarracksMeshes.AppendCards(s);
                break;
            case ItemId.PokerChips:
                BarracksMeshes.AppendChips(s);
                break;
            case ItemId.BeerBottle:
            case ItemId.BeerAlcoholFree:
                BarracksMeshes.AppendBeer(s);
                break;
            case ItemId.GluehweinMug:
                s.Tube(new Vector3(0, -0.08f, 0), new Vector3(0, 0.07f, 0), 0.05f, 0.058f, new Color(0.92f, 0.9f, 0.84f), 10);
                s.Tube(new Vector3(0, 0.07f, 0), new Vector3(0, 0.086f, 0), 0.046f, 0.046f, new Color(0.55f, 0.1f, 0.16f), 10);   // the wine, a skin proud of the rim
                s.Box(new Vector3(0.075f, 0, 0), new Vector3(0.03f, 0.08f, 0.02f), new Color(0.92f, 0.9f, 0.84f));
                break;
            case ItemId.MarmiteChocolate:
                s.Box(new Vector3(-0.03f, 0, 0), new Vector3(0.16f, 0.05f, 0.11f), new Color(0.29f, 0.16f, 0.09f), new Basis(Vector3.Up, 0.3f));
                s.Box(new Vector3(0.05f, 0.03f, 0.03f), new Vector3(0.1f, 0.05f, 0.09f), new Color(0.36f, 0.2f, 0.11f), new Basis(Vector3.Up, -0.5f));
                break;
            case ItemId.SoupeEscalade:
                s.Tube(new Vector3(0, -0.05f, 0), new Vector3(0, 0.03f, 0), 0.05f, 0.09f, new Color(0.92f, 0.9f, 0.84f), 10);
                s.Tube(new Vector3(0, 0.03f, 0), new Vector3(0, 0.045f, 0), 0.08f, 0.08f, new Color(0.85f, 0.6f, 0.28f), 10);
                break;
            case ItemId.Zwiebelzopf:
                // a plait: onions up a rope, each a little higher and turned
                s.Tube(new Vector3(0, -0.14f, 0), new Vector3(0, 0.16f, 0), 0.012f, 0.012f, new Color(0.45f, 0.32f, 0.18f), 5);
                for (int k = 0; k < 5; k++)
                {
                    float y = -0.1f + k * 0.06f, a = k * 1.1f;
                    s.Tube(new Vector3(MathF.Cos(a) * 0.035f, y, MathF.Sin(a) * 0.035f), new Vector3(MathF.Cos(a) * 0.035f, y + 0.07f, MathF.Sin(a) * 0.035f), 0.04f, 0.03f, new Color(0.78f, 0.55f, 0.22f), 7);
                }
                break;
            case ItemId.Zibelechueche:
                s.Tube(new Vector3(0, -0.02f, 0), new Vector3(0, 0.0f, 0), 0.1f, 0.1f, new Color(0.7f, 0.5f, 0.25f), 12);
                s.Tube(new Vector3(0, 0.0f, 0), new Vector3(0, 0.012f, 0), 0.085f, 0.085f, new Color(0.92f, 0.82f, 0.5f), 12);
                break;
            case ItemId.Mehlsuppe:
                s.Tube(new Vector3(0, -0.05f, 0), new Vector3(0, 0.03f, 0), 0.05f, 0.09f, new Color(0.92f, 0.9f, 0.84f), 10);
                s.Tube(new Vector3(0, 0.03f, 0), new Vector3(0, 0.045f, 0), 0.08f, 0.08f, new Color(0.72f, 0.52f, 0.32f), 10);
                break;
            case ItemId.Konfettiei:
                s.Tube(new Vector3(0, -0.04f, 0), new Vector3(0, 0.05f, 0), 0.045f, 0.05f, new Color(0.94f, 0.88f, 0.7f), 8);
                s.Box(new Vector3(0, 0.0f, 0.04f), new Vector3(0.05f, 0.012f, 0.012f), new Color(0.85f, 0.2f, 0.2f));
                s.Box(new Vector3(0, 0.025f, 0.04f), new Vector3(0.04f, 0.012f, 0.012f), new Color(0.2f, 0.4f, 0.85f));
                break;
            case ItemId.BooggCervelat:
                s.Tube(new Vector3(-0.1f, 0, 0), new Vector3(0.1f, 0, 0), 0.032f, 0.032f, new Color(0.69f, 0.31f, 0.18f), 8);
                s.Box(new Vector3(0.0f, 0.032f, 0.0f), new Vector3(0.12f, 0.006f, 0.02f), new Color(0.3f, 0.12f, 0.07f));   // the char of the grill
                s.Tube(new Vector3(0.1f, 0, 0), new Vector3(0.2f, 0.03f, 0), 0.008f, 0.008f, new Color(0.45f, 0.32f, 0.2f), 5);   // the stick
                break;
            case ItemId.BoardingPass:
                Airports.Passenger.PassMesh.Append(s);
                break;
            case ItemId.CarKey:
                Airports.Rental.CarKeyMesh.Append(s);
                break;
            case ItemId.StaffKey:
                StaffItemMesh.AppendKey(s);
                break;
            case ItemId.StaffCard:
                StaffItemMesh.AppendCard(s);
                break;
            case ItemId.JazzPass:
                // a wristband: an amber loop with a dark clasp and a stripe of the festival's blue
                s.Tube(new Vector3(0, -0.03f, 0), new Vector3(0, 0.03f, 0), 0.07f, 0.07f, new Color(0.88f, 0.63f, 0.19f), 14);
                s.Tube(new Vector3(0, -0.01f, 0), new Vector3(0, 0.01f, 0), 0.082f, 0.082f, new Color(0.12f, 0.2f, 0.7f), 14);
                s.Box(new Vector3(0, 0.0f, 0.10f), new Vector3(0.05f, 0.05f, 0.012f), new Color(0.12f, 0.12f, 0.14f));
                break;
            case ItemId.ChalandaTreichel:
                s.Tube(new Vector3(0, -0.07f, 0), new Vector3(0, 0.05f, 0), 0.075f, 0.04f, new Color(0.79f, 0.6f, 0.23f), 10);
                s.Tube(new Vector3(0, 0.04f, 0), new Vector3(0, 0.1f, 0), 0.012f, 0.012f, new Color(0.23f, 0.14f, 0.09f), 5);
                s.Box(new Vector3(0, 0.1f, 0), new Vector3(0.1f, 0.03f, 0.05f), new Color(0.78f, 0.12f, 0.16f));
                break;
            case ItemId.Lampion:
            {
                // a stick with a paper lantern hung from a crossbar: ribbed red paper, a glowing candle inside
                s.Tube(new Vector3(0, -0.14f, 0), new Vector3(0, 0.30f, 0), 0.012f, 0.012f, new Color(0.45f, 0.29f, 0.15f), 6);
                s.Box(new Vector3(0, 0.30f, 0), new Vector3(0.14f, 0.015f, 0.015f), new Color(0.45f, 0.29f, 0.15f));
                s.Tube(new Vector3(0.05f, 0.18f, 0), new Vector3(0.05f, 0.30f, 0), 0.003f, 0.003f, new Color(0.2f, 0.2f, 0.2f), 3);
                s.Tube(new Vector3(0.05f, 0.08f, 0), new Vector3(0.05f, 0.19f, 0), 0.045f, 0.06f, new Color(0.85f, 0.25f, 0.16f), 10);
                s.Box(new Vector3(0.05f, 0.135f, 0), new Vector3(0.05f, 0.07f, 0.05f), new Color(1f, 0.78f, 0.35f));
                s.Tube(new Vector3(0.05f, 0.07f, 0), new Vector3(0.05f, 0.085f, 0), 0.03f, 0.03f, new Color(0.3f, 0.2f, 0.12f), 8);
                break;
            }
            case ItemId.BirthdayGift:
                Occasions.Birthdays.BirthdayMeshes.AppendGift(s);
                break;
            case ItemId.BirthdayCake:
                Occasions.Birthdays.BirthdayMeshes.AppendHeldCake(s);
                break;
            case ItemId.BirthdayRocket:
                Occasions.Birthdays.BirthdayMeshes.AppendRocket(s);
                break;
            case ItemId.SkyBalloon:
                BalloonRig.AppendHeld(s);
                break;
            case ItemId.FireworkBox:
                s.Box(new Vector3(0, 0, 0), new Vector3(0.22f, 0.12f, 0.14f), new Color(0.75f, 0.17f, 0.15f));
                s.Box(new Vector3(0, 0.061f, 0), new Vector3(0.23f, 0.012f, 0.15f), new Color(0.95f, 0.9f, 0.8f));
                s.Box(new Vector3(0, 0.0f, 0.071f), new Vector3(0.1f, 0.06f, 0.006f), new Color(0.95f, 0.8f, 0.2f));
                s.Tube(new Vector3(-0.06f, 0.06f, 0), new Vector3(-0.06f, 0.15f, 0), 0.012f, 0.01f, new Color(0.9f, 0.85f, 0.7f), 6);
                break;
            case ItemId.ChristmasBauble:
                s.Tube(new Vector3(0, -0.06f, 0), new Vector3(0, 0.06f, 0), 0.055f, 0.055f, new Color(0.78f, 0.12f, 0.14f), 10);
                s.Box(new Vector3(0, 0.075f, 0), new Vector3(0.04f, 0.03f, 0.04f), new Color(0.85f, 0.7f, 0.25f));
                break;
            case ItemId.Breathalyzer:
                Adventure.Alcohol.AlcoholMeshes.AppendDevice(s);
                break;
            case ItemId.BreathTestSingle:
                Adventure.Alcohol.AlcoholMeshes.AppendTube(s, Adventure.Alcohol.TubeColour.Clear);
                break;
            case ItemId.CardboardBox:
                CardboardBoxMesh.AppendHeld(s);
                break;
            case ItemId.Gamelle:
                BarracksMeshes.AppendGamelle(s);
                break;
            case ItemId.Radio:
                // the grip is the handle: the box hangs from the hand at its real 0.46 m
                AppendRadio(s, new Vector3(0, -0.16f, 0));
                break;
            default:
                // the Fass 90 in its colours (#2489), else no bespoke mesh: a thin card of the item's icon, one box per run of same-coloured pixels
                if (Fass90.Of(id) is { } fass) Fass90Mesh.Append(s, fass);
                else AppendIconCard(s, id);
                break;
        }

        var mesh = s.Build();
        HandMeshes[id] = mesh;
        return mesh;
    }

    /// <summary>
    /// The boombox, shifted by <paramref name="offset"/>: a copy of <see cref="RadioBody.Mesh"/>'s
    /// boxes (which is centred and cached for the thing lying in the world), so the held one can
    /// hang from its handle instead.
    /// </summary>
    public static void AppendRadio(MeshScratch s, Vector3 offset)
    {
        const float w = 0.46f, h = 0.22f, d = 0.16f;
        var shell = new Color(0.16f, 0.17f, 0.19f);
        var grille = new Color(0.08f, 0.08f, 0.09f);
        var chrome = new Color(0.72f, 0.74f, 0.76f);
        var red = new Color(0.80f, 0.12f, 0.10f);
        Vector3 P(float x, float y, float z) => new Vector3(x, y, z) + offset;
        s.Box(P(0, 0, 0), new Vector3(w, h, d), shell);
        foreach (float x in new[] { -0.14f, 0.14f })
        {
            s.Box(P(x, -0.01f, d * 0.5f + 0.004f), new Vector3(0.13f, 0.13f, 0.008f), grille);
            s.Ring(P(x, -0.01f, d * 0.5f + 0.009f), Vector3.Back, 0.03f, 0.06f, 0.004f, chrome, 12);
        }
        s.Box(P(0, -0.03f, d * 0.5f + 0.004f), new Vector3(0.11f, 0.06f, 0.008f), grille);
        for (int i = 0; i < 4; i++)
            s.Box(P(-0.045f + i * 0.03f, 0.06f, d * 0.5f + 0.006f), new Vector3(0.02f, 0.015f, 0.012f), i == 3 ? red : chrome);
        s.Tube(P(-0.15f, h * 0.5f, 0), P(-0.15f, h * 0.5f + 0.05f, 0), 0.008f, chrome);
        s.Tube(P(0.15f, h * 0.5f, 0), P(0.15f, h * 0.5f + 0.05f, 0), 0.008f, chrome);
        s.Tube(P(-0.15f, h * 0.5f + 0.05f, 0), P(0.15f, h * 0.5f + 0.05f, 0), 0.008f, chrome);
        s.Tube(P(0.20f, h * 0.5f, -0.04f), P(0.28f, h * 0.5f + 0.30f, -0.06f), 0.004f, chrome);
    }

    /// <summary>
    /// The icon as a 10 cm card facing the holder. The hand material is vertex-coloured (it ignores
    /// textures), so the pixels are baked into the mesh as boxes, merged per horizontal run.
    /// </summary>
    private static void AppendIconCard(MeshScratch s, ItemId id)
    {
        var img = ItemIcons.GetImage(id);
        if (img == null) return;
        const float px = 0.0065f, depth = 0.006f;
        int n = ItemIcons.Size;
        for (int y = 0; y < n; y++)
        {
            int x = 0;
            while (x < n)
            {
                var c = img.GetPixel(x, y);
                if (c.A < 0.5f) { x++; continue; }
                int x1 = x;
                while (x1 + 1 < n && img.GetPixel(x1 + 1, y) == c) x1++;
                float cx = ((x + x1 + 1) * 0.5f - n * 0.5f) * px;
                float cy = 0.06f + (n * 0.5f - y - 0.5f) * px;
                s.Box(new Vector3(cx, cy, 0.02f), new Vector3((x1 - x + 1) * px, px, depth), c);
                x = x1 + 1;
            }
        }
    }

    /// <summary>A flag planted in the ground: origin at the foot of the pole.</summary>
    [Showcase("Items", "Planted flag")]
    public static ArrayMesh PlantedFlagMesh()
    {
        if (_plantedFlag != null) return _plantedFlag;
        var s = new MeshScratch();
        AppendFlag(s, pole: 1.9f, cloth: 0.55f, bottom: 0f);
        return _plantedFlag = s.Build();
    }

    /// <summary>A planted travel flag (#1227): a waymark's yellow pennant with the red-white-red mountain band; origin at the foot of the pole.</summary>
    [Showcase("Items", "Travel flag, planted")]
    public static ArrayMesh PlantedTravelFlagMesh()
    {
        if (_plantedTravelFlag != null) return _plantedTravelFlag;
        var s = new MeshScratch();
        s.Tube(new Vector3(0, 0, 0), new Vector3(0, 1.9f, 0), 0.011f, new Color(0.75f, 0.72f, 0.68f));
        var yellow = new Color(0.98f, 0.80f, 0.10f);
        s.Box(new Vector3(-0.3f, 1.6f, 0), new Vector3(0.58f, 0.4f, 0.006f), yellow);
        foreach (var (y, c) in new[] { (1.66f, new Color(0.85f, 0.08f, 0.10f)), (1.6f, new Color(0.97f, 0.97f, 0.97f)), (1.54f, new Color(0.85f, 0.08f, 0.10f)) })
            s.Box(new Vector3(-0.3f, y, 0), new Vector3(0.4f, 0.06f, 0.03f), c);
        return _plantedTravelFlag = s.Build();
    }

    private static ArrayMesh? _plantedTravelFlag;

    /// <summary>
    /// A pole with a square red cloth and a white cross — square, because the Swiss flag is one
    /// of the two square national flags, and a rectangle would be a different country's.
    /// </summary>
    private static void AppendFlag(MeshScratch s, float pole, float cloth, float bottom)
    {
        var red = new Color(0.85f, 0.08f, 0.10f);
        var white = new Color(0.97f, 0.97f, 0.97f);
        s.Tube(new Vector3(0, bottom, 0), new Vector3(0, bottom + pole, 0), 0.011f, new Color(0.75f, 0.72f, 0.68f));

        // the cloth hangs to the right of the pole, seen from the front
        float top = bottom + pole - 0.02f;
        var centre = new Vector3(-(cloth * 0.5f + 0.012f), top - cloth * 0.5f, 0);
        s.Box(centre, new Vector3(cloth, cloth, 0.006f), red);

        // the cross stands ~1.2 cm proud of each face: at 2 mm it z-fought with the cloth and
        // flickered away at distance (24-bit depth resolves ~4 mm at 60 m)
        const float CrossDepth = 0.03f;
        // official proportions: on a flag 32 units square the cross spans 20, its arms 6 wide
        float arm = cloth * 6f / 32f, span = cloth * 20f / 32f;
        s.Box(centre, new Vector3(span, arm, CrossDepth), white);
        s.Box(centre, new Vector3(arm, span, CrossDepth), white);
    }

    /// <summary>Every item with a held mesh, as held, in the model viewer (--models): new items show by themselves.</summary>
    [Showcase("Items")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseHeld() =>
        Enum.GetValues<ItemId>().Where(id => id != ItemId.None).Select(id => (id.ToString(), (Func<Node3D>)(() =>
        {
            var node = ModelViewer.Shaded(HandMesh(id)!);
            if (HandMaterial(id, null) is { } material) node.MaterialOverride = material;
            if (id == ItemId.Shotgun) node.AddChild(ModelViewer.Shaded(ShotgunForeEnd()));
            // a held mesh hangs from the grip at its origin (a mess tin hangs below it): lift it onto the viewer's floor,
            // under a parent so the viewer's box and camera include the lift
            var lifted = new Node3D();
            lifted.AddChild(node);
            node.Position = new Vector3(0, Mathf.Max(0f, -node.GetAabb().Position.Y), 0);
            return lifted;
        })));
}
