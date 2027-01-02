using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Terrain.Construction;
using UnitSport.Terrain.Format;

namespace UnitSport.Loot;

/// <summary>
/// What can be found in a piece of furniture, as pure data plus one roll function — no Godot, so
/// <see cref="LootProbe"/> can run thousands of rolls and print what the tables really give.
///
/// <para>
/// Three layers multiply together. An item's <b>tier</b> (common 60 / uncommon 28 / rare 10 /
/// very rare 2) weighs it within its pool. A <b>container</b> (fridge, workbench, car…) chooses
/// which pools it draws from, how often it is empty and how many rolls it gets. The
/// <b>building kind</b> scales whole categories: a factory has more scrap and fewer sandwiches, a
/// church has only the offering box.
/// </para>
/// </summary>
public static class LootTables
{
    private enum Tier { Common, Uncommon, Rare, VeryRare }

    private static float TierWeight(Tier t) => t switch
    {
        Tier.Common => 60f,
        Tier.Uncommon => 28f,
        Tier.Rare => 10f,
        _ => 2f,
    };

    private static readonly Dictionary<ItemId, Tier> Tiers = WithClothes(new()
    {
        [ItemId.Bread] = Tier.Common, [ItemId.CannedFood] = Tier.Common, [ItemId.Apple] = Tier.Common,
        [ItemId.Cheese] = Tier.Uncommon, [ItemId.Chocolate] = Tier.Uncommon, [ItemId.EnergyBar] = Tier.Uncommon,
        [ItemId.WaterBottle] = Tier.Common, [ItemId.MineralWater] = Tier.Uncommon,
        [ItemId.Bandage] = Tier.Uncommon, [ItemId.FirstAidKit] = Tier.Rare,
        [ItemId.ScrapMetal] = Tier.Common, [ItemId.Plastic] = Tier.Common, [ItemId.WoodPlanks] = Tier.Common,
        [ItemId.Cloth] = Tier.Common, [ItemId.Screws] = Tier.Common,
        [ItemId.Glass] = Tier.Uncommon, [ItemId.CopperWire] = Tier.Uncommon, [ItemId.Rubber] = Tier.Uncommon,
        [ItemId.DuctTape] = Tier.Uncommon, [ItemId.Rope] = Tier.Uncommon,
        [ItemId.Stone] = Tier.Common, [ItemId.Firewood] = Tier.Common,
        [ItemId.SandBag] = Tier.Uncommon, [ItemId.RockSalt] = Tier.Uncommon, [ItemId.Coal] = Tier.Rare,
        [ItemId.Electronics] = Tier.Uncommon,
        [ItemId.BikeChain] = Tier.Rare, [ItemId.Tyre] = Tier.Rare, [ItemId.CarBattery] = Tier.Rare,
        [ItemId.FuelCan] = Tier.Rare, [ItemId.EnginePart] = Tier.VeryRare,
        [ItemId.SmartBinoculars] = Tier.VeryRare,
        [ItemId.Telescope] = Tier.VeryRare,
        // only in the locked containers (gun lockers, safes): category Gear, so no category pool picks them up
        [ItemId.Shotgun] = Tier.Rare, [ItemId.Shells] = Tier.Common,
        // bags (#208): category Gear too, so only the pools that name them (Bags, Purses) give them
        [ItemId.BeltPouch] = Tier.Common, [ItemId.Handbag] = Tier.Uncommon,
        [ItemId.Backpack] = Tier.Rare, [ItemId.HikingPack] = Tier.VeryRare,
        // fishing (#493): Gear, so only the barn crate's FishingGear pool gives them
        [ItemId.FishingRod] = Tier.Rare, [ItemId.Spinner] = Tier.Uncommon,
        // #501: category Cosmetic, which no pool takes by category, so only the Toys pool gives it
        [ItemId.Blahaj] = Tier.Uncommon,
        // farming (#494): category Produce / Gear, so only the pools that name them (FarmKit, Roots) give them
        [ItemId.WheatSeed] = Tier.Uncommon, [ItemId.BarleySeed] = Tier.Uncommon, [ItemId.MaizeSeed] = Tier.Uncommon,
        [ItemId.SeedPotato] = Tier.Uncommon, [ItemId.VegetableSeeds] = Tier.Uncommon, [ItemId.Fertiliser] = Tier.Uncommon,
        [ItemId.Hoe] = Tier.Rare,
        [ItemId.Potato] = Tier.Common, [ItemId.Carrot] = Tier.Common, [ItemId.Flour] = Tier.Uncommon,
        // the barracks (#716): Water and Cosmetic/Gear, so only the pools that name them (Beer, Games, MessKit) give them
        [ItemId.BeerBottle] = Tier.Uncommon, [ItemId.PlayingCards] = Tier.Uncommon, [ItemId.PokerChips] = Tier.Rare,
        [ItemId.Gamelle] = Tier.Uncommon,
    });

    /// <summary>
    /// Every look in the wardrobe (#251): plain ones common, gothic and kawaii ones uncommon, the
    /// finishes rare. Category Clothing, which no pool takes by category, so only the pools that
    /// name them (<see cref="Clothes"/>, <see cref="Specials"/>) give them.
    /// </summary>
    private static Dictionary<ItemId, Tier> WithClothes(Dictionary<ItemId, Tier> tiers)
    {
        foreach (var g in Avatar.Garments.All)
            tiers[g.Item] = g.Style switch
            {
                Avatar.GarmentStyle.Basic or Avatar.GarmentStyle.Workwear => Tier.Common,
                Avatar.GarmentStyle.Special => Tier.Rare,
                _ => Tier.Uncommon,
            };
        return tiers;
    }

    // ---- pools ------------------------------------------------------------------------------

    private static ItemId[] Of(ItemCategory c) =>
        Tiers.Keys.Where(id => ItemDefs.Get(id)?.Category == c).ToArray();

    private static readonly ItemId[] Food = Of(ItemCategory.Food);
    // no tank, barrel or wine rack holds beer (#716): the Beer pool names it where it belongs
    private static readonly ItemId[] Water = Of(ItemCategory.Water).Where(id => id != ItemId.BeerBottle).ToArray();
    private static readonly ItemId[] Medical = Of(ItemCategory.Medical);
    private static readonly ItemId[] Scrap = Of(ItemCategory.Scrap);
    private static readonly ItemId[] Minerals = Of(ItemCategory.Mineral);
    private static readonly ItemId[] Parts = Of(ItemCategory.Part);
    private static readonly ItemId[] VehicleParts = { ItemId.FuelCan, ItemId.CarBattery, ItemId.Tyre, ItemId.EnginePart };
    private static readonly ItemId[] KitchenScrap = { ItemId.Plastic, ItemId.Glass };
    private static readonly ItemId[] Cloth = { ItemId.Cloth };
    private static readonly ItemId[] Sweets = { ItemId.Chocolate };
    private static readonly ItemId[] Gadgets = { ItemId.Electronics };
    private static readonly ItemId[] Wire = { ItemId.CopperWire };
    private static readonly ItemId[] Hardware = { ItemId.Screws, ItemId.DuctTape, ItemId.CopperWire, ItemId.Rope };
    private static readonly ItemId[] Optics = { ItemId.SmartBinoculars, ItemId.Telescope };
    /// <summary>Soft toys (#501): a bin of them at an IKEA, the odd one in a child's room.</summary>
    private static readonly ItemId[] Toys = { ItemId.Blahaj };
    private static readonly ItemId[] Tins = { ItemId.CannedFood };
    private static readonly ItemId[] BarnStuff = { ItemId.Rope, ItemId.Firewood, ItemId.Apple };
    private static readonly ItemId[] Fuel = { ItemId.Firewood, ItemId.Coal };
    /// <summary>An old rod and a lure or two, put away in the barn (#493).</summary>
    private static readonly ItemId[] FishingGear = { ItemId.FishingRod, ItemId.Spinner };
    private static readonly ItemId[] Guns = { ItemId.Shotgun };
    private static readonly ItemId[] Ammo = { ItemId.Shells };
    private static readonly ItemId[] Pantry = { ItemId.CannedFood, ItemId.WaterBottle, ItemId.MineralWater };
    /// <summary>Every bag: a wardrobe, a hall's coat hooks, a child's room.</summary>
    private static readonly ItemId[] Bags = { ItemId.BeltPouch, ItemId.Handbag, ItemId.Backpack, ItemId.HikingPack };
    /// <summary>What a nightstand or a bedroom desk keeps: the small ones.</summary>
    private static readonly ItemId[] Purses = { ItemId.BeltPouch, ItemId.Handbag };
    private static readonly ItemId[] Plastic = { ItemId.Plastic };
    /// <summary>A cold one (#716): a fridge, the carnotzet's shelf, the mess room.</summary>
    private static readonly ItemId[] Beer = { ItemId.BeerBottle };
    /// <summary>A deck of cards and a bag of chips (#716): a soldier's locker, a nightstand, the toy box, the carnotzet.</summary>
    private static readonly ItemId[] Games = { ItemId.PlayingCards, ItemId.PokerChips };
    /// <summary>The army's mess tin (#716): a Swiss soldier keeps his kit at home, in his locker or the shelter's shelf.</summary>
    private static readonly ItemId[] MessKit = { ItemId.Gamelle };
    private static readonly ItemId[] Larder = { ItemId.Cheese, ItemId.Bread, ItemId.Apple };
    /// <summary>What a barn or a shed keeps for the next sowing (#494).</summary>
    private static readonly ItemId[] FarmKit =
    {
        ItemId.WheatSeed, ItemId.BarleySeed, ItemId.MaizeSeed, ItemId.SeedPotato, ItemId.VegetableSeeds, ItemId.Fertiliser, ItemId.Hoe,
    };
    /// <summary>Potatoes and carrots in a cellar, flour in a pantry (#494).</summary>
    private static readonly ItemId[] Roots = { ItemId.Potato, ItemId.Carrot, ItemId.Flour };
    /// <summary>Clothes to wear, plain, gothic and kawaii (#251): what a wardrobe mostly holds.</summary>
    private static readonly ItemId[] Clothes = Avatar.Garments.All.Where(g => !g.IsSpecial && g.Style is not (Avatar.GarmentStyle.Workwear or Avatar.GarmentStyle.Alpine or Avatar.GarmentStyle.Together)).Select(g => g.Item).ToArray();
    /// <summary>A building site's hard hats and hi-vis vests (#822): only its office's rail and lockers give them.</summary>
    private static readonly ItemId[] Workwear = Avatar.Garments.All.Where(g => g.Style == Avatar.GarmentStyle.Workwear).Select(g => g.Item).ToArray();
    /// <summary>The rare ones with a finish that moves: rainbow, disco ball, galaxy…</summary>
    private static readonly ItemId[] Specials = Avatar.Garments.All.Where(g => g.IsSpecial).Select(g => g.Item).ToArray();
    /// <summary>What comes out of the wash: tees, shorts, socks.</summary>
    private static readonly ItemId[] Laundry = Avatar.Garments.All
        .Where(g => !g.IsSpecial && g.Style is not (Avatar.GarmentStyle.Alpine or Avatar.GarmentStyle.Together) && g.Shape is Avatar.GarmentShape.TShirt or Avatar.GarmentShape.Marcel
            or Avatar.GarmentShape.Shorts or Avatar.GarmentShape.KneeSock or Avatar.GarmentShape.ThighHigh
            or Avatar.GarmentShape.StripedThighHigh or Avatar.GarmentShape.Polo)
        .Select(g => g.Item).ToArray();

    private readonly record struct Pool(ItemId[] Items, float Weight);

    private sealed record Container(float Empty, int MinRolls, int MaxRolls, Pool[] Pools,
        float FrancsChance = 0, int FrancsMin = 0, int FrancsMax = 0);

    private static Pool P(ItemId[] items, float weight) => new(items, weight);

    private static readonly Dictionary<FurnitureType, Container> Containers = new()
    {
        [FurnitureType.Fridge] = new(0.25f, 1, 3, new[] { P(Food, 60), P(Water, 40), P(Beer, 7) }),
        [FurnitureType.Counter] = new(0.40f, 0, 2, new[] { P(Food, 50), P(Water, 35), P(KitchenScrap, 15) }, 0.20f, 1, 5),
        [FurnitureType.Stove] = new(0.40f, 0, 2, new[] { P(Food, 60), P(Water, 20), P(KitchenScrap, 20) }, 0.20f, 1, 5),
        [FurnitureType.Shelf] = new(0.35f, 1, 2, new[] { P(Food, 25), P(Water, 10), P(Scrap, 35), P(Medical, 10), P(Minerals, 15), P(Parts, 5), P(Optics, 1) }, 0.10f, 1, 5),
        // mostly clothes to wear (#251), now and then a rare one with a finish
        [FurnitureType.Wardrobe] = new(0.40f, 1, 2, new[] { P(Clothes, 70), P(Specials, 1.6f), P(Cloth, 9), P(Medical, 6), P(Scrap, 4), P(Bags, 9) }, 0.25f, 5, 40),
        [FurnitureType.Nightstand] = new(0.45f, 0, 1, new[] { P(Medical, 38), P(Sweets, 28), P(Gadgets, 28), P(Purses, 6), P(Games, 8) }, 0.40f, 2, 20),
        [FurnitureType.Desk] = new(0.40f, 1, 2, new[] { P(Gadgets, 40), P(Wire, 30), P(Scrap, 30), P(Optics, 1.5f) }, 0.35f, 5, 50),
        [FurnitureType.Crate] = new(0.20f, 2, 4, new[] { P(Scrap, 45), P(Minerals, 30), P(Tins, 15), P(Parts, 10) }),
        [FurnitureType.Rack] = new(0.20f, 2, 4, new[] { P(Scrap, 45), P(Minerals, 30), P(Tins, 15), P(Parts, 10) }),
        // #3301: a shop's aisles and chilled shelves hold what its racks and a fridge did
        [FurnitureType.Gondola] = new(0.20f, 2, 4, new[] { P(Scrap, 45), P(Minerals, 30), P(Tins, 15), P(Parts, 10) }),
        [FurnitureType.ChilledCabinet] = new(0.25f, 1, 3, new[] { P(Food, 60), P(Water, 40), P(Beer, 7) }),
        [FurnitureType.Workbench] = new(0.15f, 2, 4, new[] { P(Hardware, 50), P(Parts, 25), P(Scrap, 25) }),
        [FurnitureType.Car] = new(0.30f, 1, 2, new[] { P(VehicleParts, 100) }, 0.15f, 1, 10),
        [FurnitureType.HayBale] = new(0.60f, 0, 1, new[] { P(BarnStuff, 100) }),
        [FurnitureType.ShopCounter] = new(0.10f, 1, 3, new[] { P(Food, 50), P(Water, 30), P(Sweets, 20) }, 0.90f, 20, 150),
        [FurnitureType.Altar] = new(0.50f, 0, 0, Array.Empty<Pool>(), 0.70f, 1, 15),
        // locked (IsLocked): cracked with the dial first, and stocked whatever the building's budget
        [FurnitureType.GunLocker] = new(0.15f, 1, 2, new[] { P(Guns, 40), P(Ammo, 60) }),
        [FurnitureType.Safe] = new(0.10f, 1, 2, new[] { P(Gadgets, 35), P(Ammo, 20), P(Medical, 15), P(Optics, 8), P(Guns, 6) }, 0.90f, 50, 400),
        // a bank vault's: mostly money, sometimes a lot (#213); cracked with the dial, then Simon
        [FurnitureType.VaultSafe] = new(0.05f, 0, 2, new[] { P(Gadgets, 40), P(Optics, 15), P(Guns, 10), P(Ammo, 15), P(Medical, 20) }, 1.0f, 150, 2500),
        // #213: cellars, music rooms, playrooms
        [FurnitureType.WashingMachine] = new(0.55f, 0, 1, new[] { P(Laundry, 45), P(Cloth, 35), P(Sweets, 10), P(Gadgets, 10) }, 0.25f, 1, 20),   // forgotten in a pocket
        [FurnitureType.Dryer] = new(0.55f, 0, 1, new[] { P(Laundry, 60), P(Cloth, 40) }, 0.15f, 1, 10),
        [FurnitureType.WineRack] = new(0.45f, 1, 1, new[] { P(KitchenScrap, 55), P(Water, 30), P(Food, 15) }),
        [FurnitureType.Barrel] = new(0.60f, 0, 1, new[] { P(Water, 60), P(Scrap, 40) }),
        [FurnitureType.WaterTank] = new(0.40f, 1, 2, new[] { P(Water, 100) }),
        [FurnitureType.BlahajBin] = new(0.10f, 1, 3, new[] { P(Toys, 100) }),
        [FurnitureType.ToyBox] = new(0.40f, 1, 2, new[] { P(Sweets, 50), P(Gadgets, 25), P(Plastic, 25), P(Games, 10) }, 0.30f, 1, 15),   // the piggy bank
        [FurnitureType.Bookcase] = new(0.50f, 0, 1, new[] { P(Medical, 20), P(Gadgets, 30), P(Optics, 3), P(Cloth, 20) }, 0.30f, 5, 60),   // notes slipped in a book
        [FurnitureType.Amplifier] = new(0.60f, 0, 1, new[] { P(Gadgets, 50), P(Wire, 50) }),
        [FurnitureType.Piano] = new(0.70f, 0, 1, new[] { P(Sweets, 50), P(Gadgets, 50) }, 0.25f, 5, 40),
        // #497 industrial sites: what a works, a warehouse and a workshop actually hold
        [FurnitureType.PalletRack] = new(0.15f, 2, 5, new[] { P(Scrap, 35), P(Minerals, 20), P(Parts, 20), P(Tins, 15), P(Hardware, 10) }),
        [FurnitureType.Pallet] = new(0.25f, 1, 3, new[] { P(Scrap, 40), P(Minerals, 30), P(Tins, 20), P(Parts, 10) }),
        [FurnitureType.BarrelStack] = new(0.35f, 1, 2, new[] { P(Water, 40), P(Fuel, 30), P(Scrap, 30) }),
        [FurnitureType.SackStack] = new(0.40f, 1, 2, new[] { P(Minerals, 60), P(Pantry, 25), P(Scrap, 15) }),
        [FurnitureType.OilDrum] = new(0.45f, 0, 2, new[] { P(Fuel, 45), P(Scrap, 35), P(VehicleParts, 20) }),
        [FurnitureType.JerryCan] = new(0.30f, 1, 1, new[] { P(VehicleParts, 100) }),
        [FurnitureType.TyreStack] = new(0.30f, 1, 2, new[] { P(VehicleParts, 100) }),
        [FurnitureType.ToolChest] = new(0.15f, 2, 4, new[] { P(Hardware, 45), P(Parts, 25), P(VehicleParts, 20), P(Scrap, 10) }),
        [FurnitureType.Machine] = new(0.45f, 1, 2, new[] { P(Scrap, 50), P(Parts, 35), P(Wire, 15) }),
        [FurnitureType.Compressor] = new(0.50f, 0, 2, new[] { P(Hardware, 40), P(Parts, 35), P(Scrap, 25) }),
        // somebody's locker: their spare clothes, their snack, the odd note
        // the hard hats and hi-vis vests on their pegs (#822): a works' rail and a site office's
        [FurnitureType.HardHatRack] = new(0.30f, 1, 2, new[] { P(Workwear, 100) }),
        [FurnitureType.Locker] = new(0.35f, 1, 2, new[] { P(Cloth, 35), P(Sweets, 25), P(Gadgets, 20), P(Medical, 10), P(Purses, 10), P(Games, 8), P(MessKit, 4) }, 0.30f, 2, 25),
        [FurnitureType.TruckProp] = new(0.30f, 1, 2, new[] { P(VehicleParts, 100) }, 0.15f, 1, 10),
        // the till of a goods office or a sales desk
        [FurnitureType.DeskCounter] = new(0.30f, 1, 2, new[] { P(Gadgets, 40), P(Wire, 25), P(Hardware, 25), P(Optics, 2) }, 0.60f, 10, 90),
        // #557: a tenant's storage compartment in the basement, and the lobby's letterboxes
        [FurnitureType.StorageCage] = new(0.30f, 1, 3, new[] { P(Pantry, 30), P(Scrap, 20), P(Minerals, 15), P(Parts, 10), P(Cloth, 10), P(Hardware, 10), P(FishingGear, 3) }),
        [FurnitureType.Mailboxes] = new(0.55f, 0, 1, new[] { P(Gadgets, 45), P(Sweets, 35), P(Purses, 20) }, 0.25f, 5, 60),
    };

    /// <summary>
    /// The same furniture holds different things in different rooms: a shelf in a garage is
    /// tools and parts, in a living room sweets and gadgets, in a cellar the emergency supplies
    /// every Swiss household keeps. The room comes from the plan (<see cref="InteriorLayout.RoomOf"/>),
    /// so this needs nothing stored; a type/room pair not listed falls back to <see cref="Containers"/>.
    /// </summary>
    private static readonly Dictionary<(FurnitureType, RoomType), Container> RoomContainers = new()
    {
        // #501: a bin on the IKEA shop floor is full of Blåhajs and nothing else — that is what it
        // is. Rarely empty, and several at a time, because a bin holds dozens.
        [(FurnitureType.BlahajBin, RoomType.IkeaMarket)] = new(0.05f, 2, 4, new[] { P(Toys, 100) }),
        [(FurnitureType.Shelf, RoomType.Garage)] = new(0.25f, 1, 3, new[] { P(Hardware, 40), P(Parts, 25), P(Scrap, 30), P(Minerals, 5), P(FarmKit, 4) }),
        [(FurnitureType.Shelf, RoomType.Workshop)] = new(0.25f, 1, 3, new[] { P(Hardware, 40), P(Parts, 25), P(Scrap, 30), P(Minerals, 5) }),
        [(FurnitureType.Shelf, RoomType.Storage)] = new(0.30f, 1, 3, new[] { P(Pantry, 40), P(Scrap, 20), P(Hardware, 10), P(Medical, 10), P(Minerals, 15), P(Parts, 5), P(Optics, 1) }),
        [(FurnitureType.Shelf, RoomType.Living)] = new(0.40f, 1, 2, new[] { P(Sweets, 25), P(Gadgets, 30), P(Medical, 15), P(Cloth, 10), P(Food, 10), P(Fuel, 12), P(Parts, 4), P(Optics, 1) }, 0.15f, 1, 10),   // logs and coal for the stove
        [(FurnitureType.Shelf, RoomType.Dining)] = new(0.40f, 1, 2, new[] { P(Food, 35), P(Water, 25), P(Sweets, 20), P(KitchenScrap, 20) }, 0.10f, 1, 5),
        [(FurnitureType.Shelf, RoomType.Office)] = new(0.35f, 1, 2, new[] { P(Gadgets, 45), P(Wire, 20), P(Scrap, 25), P(Optics, 2) }, 0.15f, 5, 25),
        // a hall shelf: shoes and coats, the winter road salt and firewood by the door, a bike part
        [(FurnitureType.Shelf, RoomType.Hall)] = new(0.50f, 1, 1, new[] { P(Cloth, 22), P(Medical, 14), P(Sweets, 9), P(Minerals, 32), P(Parts, 13), P(Bags, 10) }, 0.20f, 1, 5),
        [(FurnitureType.Shelf, RoomType.Lobby)] = new(0.50f, 1, 1, new[] { P(Cloth, 22), P(Medical, 14), P(Sweets, 9), P(Minerals, 32), P(Parts, 13), P(Bags, 10) }, 0.20f, 1, 5),
        [(FurnitureType.Desk, RoomType.Bedroom)] = new(0.45f, 1, 1, new[] { P(Sweets, 36), P(Gadgets, 36), P(Cloth, 18), P(Purses, 10) }, 0.30f, 2, 20),
        [(FurnitureType.Desk, RoomType.Classroom)] = new(0.55f, 0, 1, new[] { P(Sweets, 35), P(Gadgets, 25), P(Scrap, 40) }, 0.10f, 1, 5),
        [(FurnitureType.Crate, RoomType.Storage)] = new(0.25f, 1, 3, new[] { P(Pantry, 35), P(Scrap, 25), P(Minerals, 30), P(Parts, 10) }),
        [(FurnitureType.Crate, RoomType.Barn)] = new(0.30f, 1, 3, new[] { P(BarnStuff, 55), P(Minerals, 30), P(Tins, 15), P(FishingGear, 10), P(FarmKit, 22) }),
        [(FurnitureType.Shelf, RoomType.Barn)] = new(0.30f, 1, 2, new[] { P(FarmKit, 35), P(Hardware, 20), P(Fuel, 10), P(Minerals, 20), P(Scrap, 15) }),
        // #213: the shelter's shelf is the two weeks of supplies a household keeps; the cellar's
        // the overflow; the carnotzet's cheese for the raclette; the laundry's powder and pegs
        [(FurnitureType.Shelf, RoomType.Shelter)] = new(0.25f, 1, 3, new[] { P(Pantry, 55), P(Medical, 25), P(Fuel, 5), P(Hardware, 10), P(Optics, 1), P(MessKit, 4) }),
        [(FurnitureType.Crate, RoomType.Shelter)] = new(0.20f, 1, 3, new[] { P(Tins, 50), P(Medical, 25), P(Hardware, 25) }),
        [(FurnitureType.Shelf, RoomType.Cellar)] = new(0.30f, 1, 3, new[] { P(Pantry, 45), P(Scrap, 20), P(Hardware, 10), P(Minerals, 20), P(Parts, 5), P(Roots, 15) }),
        [(FurnitureType.Crate, RoomType.Cellar)] = new(0.25f, 1, 3, new[] { P(Pantry, 35), P(Scrap, 25), P(Minerals, 30), P(Parts, 10) }),
        [(FurnitureType.Shelf, RoomType.Carnotzet)] = new(0.35f, 1, 2, new[] { P(Larder, 55), P(Water, 35), P(Fuel, 10), P(Beer, 20), P(Games, 15) }, 0.10f, 1, 10),
        [(FurnitureType.Shelf, RoomType.Laundry)] = new(0.40f, 1, 2, new[] { P(Cloth, 45), P(Hardware, 25), P(KitchenScrap, 30) }),
        [(FurnitureType.Shelf, RoomType.Pantry)] = new(0.35f, 1, 2, new[] { P(Pantry, 50), P(Food, 40), P(Sweets, 10), P(Roots, 15) }),
        [(FurnitureType.Shelf, RoomType.HomeCinema)] = new(0.40f, 1, 2, new[] { P(Gadgets, 50), P(Sweets, 40), P(Wire, 10) }, 0.10f, 1, 10),
        [(FurnitureType.Shelf, RoomType.Playroom)] = new(0.40f, 1, 2, new[] { P(Sweets, 45), P(Gadgets, 30), P(Plastic, 25) }),
        [(FurnitureType.Desk, RoomType.Playroom)] = new(0.50f, 0, 1, new[] { P(Sweets, 60), P(Plastic, 40) }, 0.20f, 1, 10),
        [(FurnitureType.Desk, RoomType.Study)] = new(0.35f, 1, 2, new[] { P(Gadgets, 40), P(Wire, 20), P(Optics, 3), P(Medical, 10) }, 0.40f, 5, 60),
        [(FurnitureType.Fridge, RoomType.Pantry)] = new(0.20f, 1, 3, new[] { P(Food, 70), P(Water, 30) }),   // the freezer
        [(FurnitureType.Crate, RoomType.Vault)] = new(0.30f, 0, 0, Array.Empty<Pool>(), 1.0f, 20, 200),       // coin rolls
        [(FurnitureType.Workbench, RoomType.Garage)] = new(0.15f, 2, 4, new[] { P(Hardware, 40), P(Parts, 25), P(VehicleParts, 15), P(Scrap, 20) }),
        // #497: the same piece holds different stock in different parts of a site
        [(FurnitureType.PalletRack, RoomType.ProductionHall)] = new(0.15f, 2, 5, new[] { P(Parts, 40), P(Scrap, 30), P(Minerals, 15), P(Hardware, 15) }),
        [(FurnitureType.Rack, RoomType.PartsStore)] = new(0.15f, 2, 4, new[] { P(Parts, 40), P(VehicleParts, 25), P(Hardware, 25), P(Scrap, 10) }),
        [(FurnitureType.Shelf, RoomType.PartsStore)] = new(0.20f, 1, 3, new[] { P(Parts, 40), P(VehicleParts, 25), P(Hardware, 30), P(Optics, 1) }),
        [(FurnitureType.Crate, RoomType.PartsStore)] = new(0.20f, 2, 4, new[] { P(Parts, 45), P(VehicleParts, 25), P(Scrap, 30) }),
        [(FurnitureType.Workbench, RoomType.ServiceBay)] = new(0.15f, 2, 4, new[] { P(Hardware, 35), P(VehicleParts, 35), P(Parts, 20), P(Scrap, 10) }),
        [(FurnitureType.Workbench, RoomType.TruckBay)] = new(0.15f, 2, 4, new[] { P(Hardware, 35), P(VehicleParts, 35), P(Parts, 20), P(Scrap, 10) }),
        [(FurnitureType.Rack, RoomType.ServiceBay)] = new(0.20f, 2, 4, new[] { P(VehicleParts, 40), P(Hardware, 30), P(Parts, 30) }),
        [(FurnitureType.Rack, RoomType.TruckBay)] = new(0.20f, 2, 4, new[] { P(VehicleParts, 40), P(Hardware, 30), P(Parts, 30) }),
        // the mess room: the shift's food and drink, and the kettle
        [(FurnitureType.Counter, RoomType.BreakRoom)] = new(0.35f, 0, 2, new[] { P(Food, 40), P(Water, 30), P(Sweets, 15), P(KitchenScrap, 15) }, 0.25f, 1, 10),
        [(FurnitureType.Fridge, RoomType.BreakRoom)] = new(0.25f, 1, 3, new[] { P(Food, 55), P(Water, 35), P(Sweets, 10), P(Beer, 8) }),
        [(FurnitureType.Shelf, RoomType.BreakRoom)] = new(0.35f, 1, 2, new[] { P(Food, 35), P(Water, 25), P(Sweets, 25), P(KitchenScrap, 15), P(Games, 8) }),
        // a car for sale is clean and empty; one in a bay is being worked on
        [(FurnitureType.Car, RoomType.Showroom)] = new(0.75f, 0, 1, new[] { P(VehicleParts, 100) }, 0.05f, 1, 10),
        [(FurnitureType.Car, RoomType.ServiceBay)] = new(0.20f, 1, 3, new[] { P(VehicleParts, 100) }, 0.20f, 1, 15),
        [(FurnitureType.Desk, RoomType.Dispatch)] = new(0.35f, 1, 2, new[] { P(Gadgets, 40), P(Wire, 25), P(Scrap, 25), P(Optics, 2) }, 0.45f, 5, 60),
        // #822: a building site's office container: the foreman's desk (the petty cash, the radio's
        // spare batteries), the crew's tools locked away, their work clothes, the first-aid kit
        [(FurnitureType.Desk, RoomType.SiteOffice)] = new(0.35f, 1, 2, new[] { P(Gadgets, 35), P(Hardware, 30), P(Wire, 15), P(Medical, 10), P(Optics, 2) }, 0.40f, 5, 40),
        [(FurnitureType.Locker, RoomType.SiteOffice)] = new(0.25f, 1, 3, new[] { P(Hardware, 50), P(Workwear, 20), P(Cloth, 20), P(Medical, 15), P(Minerals, 5) }),
        [(FurnitureType.ToolChest, RoomType.SiteOffice)] = new(0.15f, 2, 4, new[] { P(Hardware, 60), P(Parts, 15), P(Scrap, 20), P(Minerals, 5) }),
        // its mess container is the changing room: spare clothes, a snack, a tool left in a pocket
        [(FurnitureType.Locker, RoomType.BreakRoom)] = new(0.30f, 1, 2, new[] { P(Cloth, 35), P(Workwear, 20), P(Sweets, 20), P(Hardware, 20), P(Medical, 10), P(Games, 6), P(Purses, 4) }, 0.25f, 2, 20),
        // #827: up the stair, the site manager's desk keeps the cash box and the good radio; the
        // drawing office's desk and shelf the pens, the laser measure, the plan rolls' tape
        [(FurnitureType.Desk, RoomType.SiteManager)] = new(0.30f, 1, 2, new[] { P(Gadgets, 40), P(Wire, 15), P(Hardware, 15), P(Medical, 10), P(Optics, 3) }, 0.55f, 10, 80),
        [(FurnitureType.Locker, RoomType.SiteManager)] = new(0.30f, 1, 2, new[] { P(Cloth, 30), P(Workwear, 25), P(Hardware, 20), P(Medical, 15), P(Purses, 5) }, 0.20f, 2, 20),
        [(FurnitureType.Shelf, RoomType.SiteManager)] = new(0.40f, 1, 2, new[] { P(Gadgets, 30), P(Wire, 30), P(Hardware, 25), P(Optics, 3) }),
        [(FurnitureType.Desk, RoomType.DrawingOffice)] = new(0.35f, 1, 2, new[] { P(Gadgets, 40), P(Wire, 25), P(Hardware, 20), P(Optics, 4) }, 0.25f, 2, 20),
        [(FurnitureType.Shelf, RoomType.DrawingOffice)] = new(0.40f, 1, 2, new[] { P(Gadgets, 30), P(Wire, 25), P(Hardware, 30), P(Scrap, 15) }),
        [(FurnitureType.Desk, RoomType.ControlRoom)] = new(0.35f, 1, 2, new[] { P(Gadgets, 45), P(Wire, 30), P(Scrap, 25), P(Optics, 3) }, 0.35f, 5, 50),
    };

    public static bool IsLootable(FurnitureType type) => Containers.ContainsKey(type);

    /// <summary>Opened with the dial (<see cref="LockPickUi"/>) before anything in it can be searched.</summary>
    public static bool IsLocked(FurnitureType type) => type is FurnitureType.GunLocker or FurnitureType.Safe or FurnitureType.VaultSafe;

    /// <summary>A bank vault's safe: after the dial, a Simon panel (<see cref="SimonSequence"/>) too.</summary>
    public static bool NeedsSimon(FurnitureType type) => type == FurnitureType.VaultSafe;

    private static Container? ContainerFor(FurnitureType type, RoomType? room) =>
        room is { } r && RoomContainers.TryGetValue((type, r), out var rc) ? rc
        : Containers.TryGetValue(type, out var c) ? c : null;

    // ---- building kinds -----------------------------------------------------------------------

    /// <summary>How strongly a kind of building stocks a category; 0 removes it.</summary>
    private static float KindFactor(BuildingKind kind, ItemCategory c) => kind switch
    {
        BuildingKind.Commercial => c == ItemCategory.Food ? 1.5f : 1f,
        BuildingKind.Industrial => c switch
        {
            ItemCategory.Scrap or ItemCategory.Part => 2f,
            ItemCategory.Food => 0.3f,
            _ => 1f,
        },
        BuildingKind.Agricultural => c switch
        {
            ItemCategory.Food => 1.3f,
            ItemCategory.Mineral => 2f,
            _ => 1f,
        },
        BuildingKind.Annex or BuildingKind.Garage => c switch
        {
            ItemCategory.Food => 0f,
            ItemCategory.Water => 0.5f,
            ItemCategory.Scrap or ItemCategory.Mineral or ItemCategory.Part => 1.5f,
            _ => 1f,
        },
        BuildingKind.Civic => c == ItemCategory.Medical ? 3f : 1f,
        BuildingKind.Sacral => 0f,
        // a building site's loot is its office's (#822): the containers' furniture gives tools and
        // work clothes (RoomContainers, SiteOffice and BreakRoom), and the crew's lunch in the mess
        BuildingKind.UnderConstruction => c switch
        {
            ItemCategory.Mineral => 2f,
            ItemCategory.Scrap => 1.5f,
            ItemCategory.Food => 0.8f,
            _ => 1f,
        },
        _ => 1f,
    };

    private static float RollFactor(BuildingKind kind) => kind == BuildingKind.Apartment ? 0.8f : 1f;

    private static float FrancsFactor(BuildingKind kind) => kind switch
    {
        BuildingKind.Commercial => 1.5f,
        BuildingKind.UnderConstruction or BuildingKind.Annex or BuildingKind.Garage => 0.3f,
        _ => 1f,
    };

    // ---- rolling ------------------------------------------------------------------------------

    /// <summary>
    /// The contents of one piece of furniture. Deterministic in <paramref name="rng"/>, so the
    /// server can always recompute what a container holds instead of storing it. Identical items
    /// are merged into one stack, so a container never lists "Bread 1, Bread 2".
    /// </summary>
    public static List<ItemStack> Roll(BuildingKind kind, FurnitureType type, Random rng, float abundance = 1f, RoomType? room = null)
    {
        var result = new List<ItemStack>();
        if (ContainerFor(type, room) is not { } c) return result;
        if (rng.NextDouble() >= (1 - c.Empty) * abundance) return result;

        var found = Picks(c, Candidates(kind, c), RollFactor(kind), rng);

        if (c.FrancsChance > 0 && rng.NextDouble() < c.FrancsChance * FrancsFactor(kind))
        {
            float scale = kind == BuildingKind.Commercial ? 1.5f : 1f;
            found[ItemId.Francs] = (int)MathF.Round(rng.Next(c.FrancsMin, c.FrancsMax + 1) * scale);
        }

        // A running occasion's treats (#18): one extra roll, drawn last, so with no occasion the
        // stream — and every container's contents — is exactly what it always was, and a take
        // mask saved before the occasion still lines up with the stacks before this one.
        if (Seasonal?.Invoke(type) is { Items.Length: > 0 } treats && rng.NextDouble() < treats.Chance)
        {
            var id = treats.Items[rng.Next(treats.Items.Length)];
            found[id] = found.GetValueOrDefault(id) + rng.Next(1, 4);
        }

        foreach (var (id, count) in found)
            result.Add(new ItemStack(id, Math.Min(count, ItemDefs.Get(id)!.MaxStack)));
        return result;
    }

    /// <summary>
    /// The picks of a container found non-empty: MinRolls..MaxRolls (times <paramref name="rollFactor"/>,
    /// rounded up at random by its fraction) weighted draws from <paramref name="candidates"/>, each a
    /// quantity of its item. Shared by <see cref="Roll"/> and <see cref="YardRoll"/>, which draw the
    /// same way; <see cref="PicksChance"/> is its closed form.
    /// </summary>
    private static Dictionary<ItemId, int> Picks(Container c, List<(ItemId Id, float W)> candidates, float rollFactor, Random rng)
    {
        var found = new Dictionary<ItemId, int>();
        float total = candidates.Sum(x => x.W);
        if (total > 0)
        {
            float rolls = rng.Next(c.MinRolls, c.MaxRolls + 1) * rollFactor;
            int n = (int)rolls + (rng.NextDouble() < rolls - (int)rolls ? 1 : 0);
            for (int i = 0; i < n; i++)
            {
                double pick = rng.NextDouble() * total;
                var id = candidates[^1].Id;
                foreach (var (cid, w) in candidates)
                {
                    pick -= w;
                    if (pick < 0) { id = cid; break; }
                }
                found[id] = found.GetValueOrDefault(id) + Quantity(id, rng);
            }
        }
        return found;
    }

    /// <summary>
    /// Every item a container can give with its weight, the kind applied (an item in two pools
    /// appears twice); with no kind (<see cref="YardRoll"/>) every category counts 1. One place for
    /// <see cref="Roll"/> and <see cref="Chance"/>, so they cannot drift.
    /// </summary>
    private static List<(ItemId Id, float W)> Candidates(BuildingKind? kind, Container c)
    {
        var candidates = new List<(ItemId Id, float W)>();
        foreach (var pool in c.Pools)
        {
            float tierSum = pool.Items.Sum(id => TierWeight(Tiers[id]));
            foreach (var id in pool.Items)
            {
                var cat = ItemDefs.Get(id)!.Category;
                float w = pool.Weight * TierWeight(Tiers[id]) / tierSum * (kind is { } k ? KindFactor(k, cat) : 1f);
                if (w > 0) candidates.Add((id, w));
            }
        }
        return candidates;
    }

    // ---- exact chances (smart binoculars) -------------------------------------------------------

    /// <summary>Every item some container's pools can give, plus francs: what a target can be.</summary>
    public static IReadOnlyList<ItemId> Targets() => _targets ??= Containers.Values.Concat(RoomContainers.Values)
        .SelectMany(c => c.Pools.SelectMany(p => p.Items)).Append(ItemId.Francs)
        .Distinct().OrderBy(id => ItemDefs.Get(id)!.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    private static ItemId[]? _targets;

    /// <summary>
    /// The exact probability that one container of this type, in a building of this kind, holds at
    /// least one of <paramref name="item"/> when restocked: a pure function of the tables, the
    /// same arithmetic as <see cref="Roll"/> worked out instead of sampled. Never depends on a
    /// building's actual rolled contents or on what was taken, so it reveals nothing.
    /// <paramref name="now"/> is reserved: the occasions' treats follow the occasions running now.
    /// </summary>
    public static double Chance(BuildingKind kind, FurnitureType type, float abundance, ItemId item, DateTime? now = null, RoomType? room = null)
    {
        if (item == ItemId.Francs) return ChanceFrancs(kind, type, abundance, room);
        if (ContainerFor(type, room) is not { } c) return 0;

        // everything below happens only in a container that was not empty, so work conditionally
        double any = PicksChance(c, Candidates(kind, c), RollFactor(kind), item);

        double seasonal = 0;   // the occasions' extra roll, drawn after the empty check, like Roll
        if (Seasonal?.Invoke(type) is { Items.Length: > 0 } treats)
            seasonal = Math.Clamp(treats.Chance, 0f, 1f) * treats.Items.Count(i => i == item) / treats.Items.Length;
        return NonEmpty(c, abundance) * (1 - (1 - any) * (1 - seasonal));
    }

    /// <summary>
    /// The closed form of <see cref="Picks"/>: the probability that a container found non-empty
    /// draws <paramref name="item"/> at least once.
    /// </summary>
    private static double PicksChance(Container c, List<(ItemId Id, float W)> cand, float rollFactor, ItemId item)
    {
        double total = cand.Sum(x => (double)x.W);
        double pk = total > 0 ? cand.Where(x => x.Id == item).Sum(x => (double)x.W) / total : 0;
        if (pk <= 0) return 0;
        double any = 0;
        // each of MinRolls..MaxRolls equally likely; a fractional count rounds up with that probability
        int span = c.MaxRolls - c.MinRolls + 1;
        for (int r = c.MinRolls; r <= c.MaxRolls; r++)
        {
            float rolls = r * rollFactor;
            int lo = (int)rolls;
            double up = rolls - lo;
            any += ((1 - up) * (1 - Math.Pow(1 - pk, lo)) + up * (1 - Math.Pow(1 - pk, lo + 1))) / span;
        }
        return any;
    }

    // ---- a building site's yard (#627) ----------------------------------------------------------
    //
    // The skips and the materials stand outside any interior (Terrain/Construction/SiteLoot), so
    // they are no furniture type and draw from tables of their own: no building kind scales them,
    // no francs, no occasion's treats. Materials in the yard (stone, timber, rebar as scrap), rubble
    // in the skips. Worth a look, not a house: a typical yard (rebar, four pallets, two formwork
    // stacks, the rings, two skips) gives about 10 items worth a few francs, a house about 14 and
    // its cash. The tools and hard hats are the site office's (#822): an interior's furniture.

    private static readonly ItemId[] Rubble = { ItemId.Stone, ItemId.ScrapMetal, ItemId.WoodPlanks, ItemId.Plastic, ItemId.Glass };
    private static readonly ItemId[] Offcuts = { ItemId.CopperWire, ItemId.Rubber, ItemId.Screws };
    private static readonly ItemId[] RebarScrap = { ItemId.ScrapMetal };
    private static readonly ItemId[] Strap = { ItemId.Rope };
    private static readonly ItemId[] Timber = { ItemId.WoodPlanks };
    private static readonly ItemId[] Fixings = { ItemId.Screws };
    private static readonly ItemId[] Masonry = { ItemId.Stone };
    private static readonly ItemId[] Gravel = { ItemId.SandBag };

    private static readonly Dictionary<SiteStockKind, Container> YardContainers = new()
    {
        [SiteStockKind.Skip] = new(0.45f, 1, 2, new[] { P(Rubble, 85), P(Offcuts, 15) }),
        [SiteStockKind.Rebar] = new(0.50f, 1, 2, new[] { P(RebarScrap, 85), P(Strap, 15) }),
        [SiteStockKind.Formwork] = new(0.55f, 1, 1, new[] { P(Timber, 80), P(Fixings, 20) }),
        [SiteStockKind.Rings] = new(0.65f, 1, 1, new[] { P(Masonry, 70), P(Gravel, 30) }),
        [SiteStockKind.Bricks] = new(0.55f, 1, 1, new[] { P(Masonry, 100) }),
        [SiteStockKind.Cement] = new(0.55f, 1, 1, new[] { P(Gravel, 75), P(Masonry, 25) }),
    };

    /// <summary>
    /// What a yard container holds (#627), deterministic in <paramref name="rng"/> like
    /// <see cref="Roll"/>: the empty check, then <see cref="Picks"/>, nothing else.
    /// </summary>
    public static List<ItemStack> YardRoll(SiteStockKind kind, Random rng)
    {
        var result = new List<ItemStack>();
        if (!YardContainers.TryGetValue(kind, out var c) || rng.NextDouble() >= 1 - c.Empty) return result;
        foreach (var (id, count) in Picks(c, Candidates(null, c), 1f, rng))
            result.Add(new ItemStack(id, Math.Min(count, ItemDefs.Get(id)!.MaxStack)));
        return result;
    }

    /// <summary>The exact probability that a yard container holds at least one <paramref name="item"/> when restocked: the closed form of <see cref="YardRoll"/>.</summary>
    public static double YardChance(SiteStockKind kind, ItemId item) =>
        YardContainers.TryGetValue(kind, out var c) ? NonEmpty(c, 1f) * PicksChance(c, Candidates(null, c), 1f, item) : 0;

    /// <summary>
    /// What yard container <paramref name="index"/> of a site holds this period, before anyone has
    /// taken anything: seeded as a piece of furniture is. In a Battle Royale match's region it rolls
    /// the match's table instead (<see cref="YardMatch"/>), as the site's building would, with the
    /// match epoch <see cref="Epoch"/> gives.
    /// </summary>
    public static List<ItemStack> YardContents(string buildingKey, int index, SiteStockKind kind, long epoch) =>
        YardMatch.MatchTableOf(buildingKey, kind, MatchEpoch) is { } table
            ? MatchLoot.Roll(table, RngFor(buildingKey, index, epoch))
            : YardRoll(kind, RngFor(buildingKey, index, epoch));

    /// <summary>Probability a container gives francs (they are cash, not an item: <see cref="Roll"/> stacks them as <see cref="ItemId.Francs"/>).</summary>
    public static double ChanceFrancs(BuildingKind kind, FurnitureType type, float abundance, RoomType? room = null) =>
        ContainerFor(type, room) is { } c && c.FrancsChance > 0
            ? NonEmpty(c, abundance) * Math.Min(1.0, c.FrancsChance * FrancsFactor(kind))
            : 0;

    private static double NonEmpty(Container c, float abundance) => Math.Clamp((1 - c.Empty) * (double)abundance, 0, 1);

    /// <summary>One line of a building's chance breakdown: a furniture type, how many, and the chance per piece.</summary>
    /// <summary><see cref="Each"/> is the mean per piece (pieces in different rooms differ); <see cref="Group"/> = at least one of the <see cref="Count"/> pieces yields it.</summary>
    public readonly record struct ContainerChance(FurnitureType Type, int Count, double Each, double Group);

    /// <summary>The building's chance of the item in at least one container, and its container types best first (by the chance that some piece of the type has it).</summary>
    public readonly record struct BuildingOdds(double Any, IReadOnlyList<ContainerChance> Containers)
    {
        public ContainerChance? Best => Containers.Count > 0 ? Containers[0] : null;
    }

    /// <summary>P(at least one container in the building yields <paramref name="item"/>) = 1 − Π(1 − pᵢ), with the per-type breakdown.</summary>
    public static BuildingOdds BuildingChance(InteriorLayout layout, ItemId item, DateTime? now = null)
    {
        double none = 1;
        var groups = new Dictionary<FurnitureType, (int Count, double Sum, double None)>();
        for (int i = 0; i < layout.Furniture.Count; i++)
        {
            var f = layout.Furniture[i];
            // a shop's counter is its till and its shop: E opens the shop, never a search (#273)
            if (!IsLootable(f.Type) || (f.Type == FurnitureType.ShopCounter && layout.Shop != ShopType.None)) continue;
            double p = Chance(layout.Kind, f.Type, AbundanceFor(layout, f.Type), item, now, layout.RoomOf(f)?.Type);
            none *= 1 - p;
            var g = groups.GetValueOrDefault(f.Type, (0, 0, 1));
            groups[f.Type] = (g.Count + 1, g.Sum + p, g.None * (1 - p));
        }
        var list = groups
            .Select(kv => new ContainerChance(kv.Key, kv.Value.Count, kv.Value.Sum / kv.Value.Count, 1 - kv.Value.None))
            .Where(x => x.Each > 0).OrderByDescending(x => x.Group).ToList();
        return new BuildingOdds(1 - none, list);
    }

    /// <summary>
    /// What a scanner shows for one building: every item it can give with the chance that at
    /// least one container has it, best first, francs included. Pure arithmetic, like <see cref="BuildingChance"/>.
    /// </summary>
    public static List<(ItemId Item, double Chance)> BuildingTable(InteriorLayout layout, DateTime? now = null)
    {
        var rows = new List<(ItemId, double)>();
        foreach (var item in Targets())
        {
            double any = BuildingChance(layout, item, now).Any;
            if (any > 0.0005) rows.Add((item, any));
        }
        rows.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        return rows;
    }

    /// <summary>
    /// The running occasions' extra roll for a kind of furniture — a chance and what it draws from
    /// — or null. Set by <see cref="Occasions.OccasionManager"/>; stays null (no extra roll) with
    /// no occasion running, which keeps this class free of Godot for <see cref="LootProbe"/>.
    /// </summary>
    public static Func<FurnitureType, (float Chance, ItemId[] Items)?>? Seasonal { get; set; }

    private static int Quantity(ItemId id, Random rng)
    {
        if (id == ItemId.Shells) return rng.Next(4, 13);   // a box, not a single shell
        int q = Tiers[id] switch
        {
            Tier.Common => rng.Next(1, 4),
            Tier.Uncommon => rng.Next(1, 3),
            _ => 1,
        };
        return q;
    }

    /// <summary>
    /// How many containers' worth of loot a building holds, whatever its furniture count. A house
    /// has six wardrobes and six nightstands, a school a desk in every classroom: stocking each
    /// piece fully would make a school worth fifty houses. The budget grows with floors, so a
    /// block of flats is still richer than a cottage.
    /// </summary>
    public static float Abundance(InteriorLayout layout)
    {
        int lootable = layout.Furniture.Count(f => IsLootable(f.Type) && !IsLocked(f.Type));
        if (lootable == 0) return 1f;
        // storeys above ground: a cellar spreads the same household's things over more furniture (#213)
        // an industrial site (#497) is not one household's things spread thin: a warehouse hall with
        // 120 racking bays really does hold stock in most of them, so it gets a flat rate per
        // container instead of a building's budget divided by however many bays its hall fits
        if (BuildingTypes.IsSite(layout.Type)) return SiteAbundance(layout.Type);
        float budget = (6f + 3f * Math.Max(1, layout.Floors.Count - layout.Below)) * BudgetFactor(layout.Kind);
        return Math.Min(1f, budget / lootable);
    }

    /// <summary>
    /// The share of a site's containers that hold something. A warehouse is the fullest; a
    /// dealership's showroom is for selling cars, not for keeping things in.
    /// </summary>
    private static float SiteAbundance(BuildingType site) => site switch
    {
        BuildingType.Warehouse => 0.22f,
        BuildingType.Factory => 0.18f,
        BuildingType.Depot => 0.20f,
        BuildingType.Mechanic => 0.26f,
        _ => 0.12f,   // dealership
    };

    /// <summary>A shop or a works keeps more stock than a home; a shed or a garage less.</summary>
    private static float BudgetFactor(BuildingKind kind) => kind switch
    {
        BuildingKind.Commercial => 1.3f,
        BuildingKind.Industrial => 1.2f,
        BuildingKind.Annex or BuildingKind.Garage => 0.7f,
        _ => 1f,
    };

    /// <summary>A locked container is always fully stocked: cracking it is the price, and it does not count against the building's budget.</summary>
    public static float AbundanceFor(InteriorLayout layout, FurnitureType type) => IsLocked(type) ? 1f : Abundance(layout);

    /// <summary>
    /// The dial combination of a locked container this restock period: 3 numbers (gun locker) or
    /// 4 (safe) on a 0–99 dial, each at least 15 from the one before. Derived like its contents,
    /// so the server checks a claimed combination without storing one.
    /// </summary>
    public static int[] Combination(string buildingKey, int furnitureIndex, long epoch, FurnitureType type)
    {
        var rng = new Random(InteriorGenerator.StableHash($"{buildingKey}|{furnitureIndex}|{epoch}|lock"));
        var combo = new int[type == FurnitureType.GunLocker ? 3 : 4];
        for (int i = 0; i < combo.Length; i++)
        {
            int v;
            do v = rng.Next(0, 100);
            while (i > 0 && DialDistance(v, combo[i - 1]) < 15);
            combo[i] = v;
        }
        return combo;
    }

    /// <summary>
    /// The Simon panel's sequence of a vault safe this period (#213): pads 0-3, as long as what is
    /// inside is worth — 4 presses for an almost empty one, one more per 450 CHF, at most 14. Derived
    /// like the combination and the contents, so the server checks it without storing anything,
    /// and a richer safe is a longer memory test.
    /// </summary>
    public static int[] SimonSequence(InteriorLayout layout, int furnitureIndex, long epoch)
    {
        int length = SimonLength(Value(ContentsOf(layout, furnitureIndex, epoch)));
        var rng = new Random(InteriorGenerator.StableHash($"{layout.Key}|{furnitureIndex}|{epoch}|simon"));
        var seq = new int[length];
        for (int i = 0; i < length; i++) seq[i] = rng.Next(0, 4);
        return seq;
    }

    public static int SimonLength(int value) => Math.Clamp(4 + value / 450, 4, 14);

    /// <summary>Rough worth of some stacks in francs: the cash, and 25 a piece for anything else (a shotgun more).</summary>
    public static int Value(IEnumerable<ItemStack> stacks) => stacks.Sum(s => s.Id switch
    {
        ItemId.Francs => s.Count,
        ItemId.Shotgun or ItemId.SmartBinoculars or ItemId.Telescope => 300 * s.Count,
        _ => 25 * s.Count,
    });

    /// <summary>Distance between two dial numbers, the short way round.</summary>

    public static float DialDistance(float a, float b)
    {
        float d = Math.Abs(a - b) % 100f;
        return Math.Min(d, 100f - d);
    }

    // ---- restocking -------------------------------------------------------------------------

    public const long RestockSeconds = 24 * 3600;

    /// <summary>
    /// A Battle Royale match's say over a building (#194): its own epoch for the buildings in the
    /// match region, null everywhere else. Those buildings restock for every match and roll
    /// <see cref="MatchLoot"/> instead of their free-roam table. Set on the server and the clients
    /// by <c>BattleRoyale.BrManager</c>.
    /// </summary>
    public static Func<string, long?>? MatchEpoch { get; set; }

    /// <summary>Added to every epoch, for testing a restock without waiting a day (<c>--lootepoch +N</c>).</summary>
    public static long EpochOffset { get; set; }

    /// <summary>
    /// Which restock period a building is in. Offset per building by its own hash, so a whole
    /// town does not refill at the same instant and a player cannot wait at midnight for it.
    /// </summary>
    public static long Epoch(string buildingKey, long unixSeconds)
    {
        if (MatchEpoch?.Invoke(buildingKey) is long match) return match;
        long stagger = (uint)InteriorGenerator.StableHash(buildingKey) % RestockSeconds;
        return (unixSeconds + stagger) / RestockSeconds + EpochOffset;
    }

    /// <summary>The seed for one piece of furniture in one restock period.</summary>
    public static Random RngFor(string buildingKey, int furnitureIndex, long epoch) =>
        new(InteriorGenerator.StableHash($"{buildingKey}|{furnitureIndex}|{epoch}"));

    /// <summary>What a piece of furniture holds this period, before anyone has taken anything.</summary>
    public static List<ItemStack> ContentsOf(InteriorLayout layout, int furnitureIndex, long epoch)
    {
        if (furnitureIndex < 0 || furnitureIndex >= layout.Furniture.Count) return new();
        var f = layout.Furniture[furnitureIndex];
        if (MatchEpoch?.Invoke(layout.Key) != null)
            return MatchLoot.Roll(MatchLoot.ForFurniture(f.Type), RngFor(layout.Key, furnitureIndex, epoch));
        var stacks = Roll(layout.Kind, f.Type, RngFor(layout.Key, furnitureIndex, epoch), AbundanceFor(layout, f.Type), layout.RoomOf(f)?.Type);
        if (StaffItem(layout, furnitureIndex) is { } item) stacks.Add(item);
        return stacks;
    }

    /// <summary>
    /// The staff key or card a front room's drawer holds (#3301); null for almost every piece. Two businesses in three have
    /// left one out, in the same piece every period. It has no data here: the server signs it as it hands it out (#3567).
    /// </summary>
    public static ItemStack? StaffItem(InteriorLayout layout, int furnitureIndex) =>
        StaffItemDoor(layout, furnitureIndex) is { } d ? new ItemStack(d.Lock == DoorLock.Card ? ItemId.StaffCard : ItemId.StaffKey, 1) : null;

    /// <summary>A door of the business whose staff item <see cref="StaffItem"/> says is in this piece, or null.</summary>
    public static InnerDoorPlan? StaffItemDoor(InteriorLayout layout, int furnitureIndex)
    {
        foreach (var d in layout.InnerDoors)
        {
            if (d.Lock == DoorLock.None || d.Floor != layout.Below) continue;
            if (Core.Fnv.Unit($"{layout.Key}|staffitem|{d.Unit}") >= 0.65 || KeyPlace(layout, d.Unit) != furnitureIndex) continue;
            return d;
        }
        return null;
    }

    /// <summary>Where a business keeps its staff item: a desk of its front room, else any other piece one searches; -1 for none.</summary>
    public static int KeyPlace(InteriorLayout layout, int unit)
    {
        int best = -1;
        for (int i = 0; i < layout.Furniture.Count; i++)
        {
            var f = layout.Furniture[i];
            if (f.Floor != layout.Below || !IsLootable(f.Type) || IsLocked(f.Type) || f.Type == FurnitureType.ShopCounter) continue;
            if (layout.RoomOf(f) is not { Type: RoomType.Shop or RoomType.BankHall } r || r.Type == RoomType.Shop && unit >= 0 && r.Unit != unit) continue;
            if (f.Type == FurnitureType.Desk) return i;
            if (best < 0) best = i;
        }
        return best;
    }

    /// <summary>A name for the prompt: "Search the fridge".</summary>
    public static string Describe(FurnitureType t) => t switch
    {
        FurnitureType.GunLocker => "gun locker",
        FurnitureType.ShopCounter => "shop counter",
        FurnitureType.HayBale => "hay bale",
        FurnitureType.Car => "car",
        FurnitureType.Altar => "offering box",
        FurnitureType.VaultSafe => "vault safe",
        FurnitureType.WashingMachine => "washing machine",
        FurnitureType.WineRack => "wine rack",
        FurnitureType.WaterTank => "water tank",
        FurnitureType.ToyBox => "toy box",
        FurnitureType.BlahajBin => "bin of Blåhajs",
        FurnitureType.HardHatRack => "hard-hat rail",
        FurnitureType.ToolChest => "tool chest",
        _ => t.ToString().ToLowerInvariant(),
    };
}
