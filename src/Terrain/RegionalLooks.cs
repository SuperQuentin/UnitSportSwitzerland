using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A building's regional dress in the mountains (#2255, S3 of #2250): none (the Swiss render everywhere else), a timber
/// chalet on a masonry base (Bernese Oberland, Graubünden, the Vaud and Fribourg Alps; honey timber), an old Valais chalet
/// (timber burnt dark by the sun, stone-slab roof), or a Ticino stone house (rubble gneiss walls, stone-slab roof). #2283
/// (S11) adds the mountain villages' farm buildings: a Valais granary (Stadel, Mazot, Raccard: a log box lifted off the
/// ground on posts capped by round stone slabs, the "mushrooms" that keep the mice out), a barn (larch boards with air
/// between them over a rubble stable storey), and a Ticino rustico (a windowless stone barn or stall).
/// #2529 (S25) adds the lowland and valley villages' houses (<see cref="VillageHouses"/>): a Vaud and Geneva farmhouse (dwelling
/// and barn under one long roof, the barn's big door, its boarded upper storey), a Bernese farmhouse (whitewashed ground
/// storey, timber storeys with a band of windows, the barn behind under the same huge roof), a Valais valley stone house
/// (rubble, half lime-washed, small windows), and an old village house (thick walls, small windows, no bands). These ride
/// to the shader in the wall dress channel, not the alpha (<see cref="RegionalLooks.Dressed"/>).
/// </summary>
public enum RegionalLook : byte
{
    None = 0, Chalet = 1, DarkChalet = 2, TicinoStone = 3, Granary = 4, Barn = 5, Rustico = 6,
    VaudFarm = 7, BerneseFarm = 8, ValaisStone = 9, OldVillage = 10,
    // #2533 (S29): the Engadin house, and the Engadin house with its barn under the same roof (EngadinHouses)
    // #2572 (S33): a Valais valley house's timber storeys over its stone ground storey; 12-14 left free
    ValaisTimber = 11,
    Engadin = 15, EngadinFarm = 16,
}

/// <summary>
/// Which buildings wear a <see cref="RegionalLook"/>, and how it is carried to the shader: the wall colour's alpha holds
/// <c>(255 - look) / 255</c> (248..254: above every Ontario code, which the shader reads as <c>floor(a * 16 + 0.5) &lt; 16</c>,
/// and below 255, every plain Swiss wall), a stone-slab roof <c>254 / 255</c> in its roof colour's alpha.
/// docs/notes/terrain/regional-facades.md.
/// </summary>
public static class RegionalLooks
{
    /// <summary>
    /// <c>--no-mountain</c> (#2283): S11 off, the mountain villages as S3 and S10 left them (no granaries, barns or rustici, no
    /// mountain dressing), for before/after shots and frame times.
    /// </summary>
    public static bool MountainOff { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-mountain");

    /// <summary>The cantons whose mountain villages are timber chalets.</summary>
    private static readonly HashSet<string> ChaletCantons = new(StringComparer.OrdinalIgnoreCase)
        { "BE", "GR", "VD", "FR", "UR", "OW", "NW", "SZ", "GL", "SG", "AI", "AR", "LU" };

    /// <summary>A chalet village from this altitude up (Grindelwald 1034 m, Saanen 1010 m, Lauterbrunnen 800 m), metres.</summary>
    public const float ChaletFrom = 780f;

    /// <summary>Ticino's stone villages from this altitude up (the valleys' villages, not Lugano or Locarno), metres.</summary>
    public const float StoneFrom = 380f;

    /// <summary>
    /// Whether a building stands in a mountain village, and which look the village wears: its canton, its altitude and S1's
    /// settlement class at it (#2252, <see cref="PlaceOf"/>, #2285). The one function here that asks where a building is:
    /// <list type="bullet">
    /// <item>a city centre or an old town never (Sion's, Brig's or a resort's core are plastered);</item>
    /// <item>Ticino: stone from <see cref="StoneFrom"/>, but not in a suburb or a residential quarter (the villas on Lugano's
    /// hills);</item>
    /// <item>Valais: dark chalets from <see cref="ChaletFrom"/> (the Rhône's floor is below 700 m: everything above it is the
    /// side valleys);</item>
    /// <item>the chalet cantons: S1's mountain villages, or anything from its <see cref="Settlement.MountainFromM"/>. Below
    /// that, the Jorat, the low Jura and the Emmental's hills are Plateau and Jura villages, not chalet ones (the old 780 m
    /// rule dressed Chalet-à-Gobet in chalets).</item>
    /// </list>
    /// </summary>
    public static RegionalLook MountainVillage(string canton, float altitude, SettlementClass place)
    {
        if (place is SettlementClass.CityCentre or SettlementClass.OldTown) return RegionalLook.None;
        if (canton.Equals("TI", StringComparison.OrdinalIgnoreCase))
            return altitude >= StoneFrom && place is not (SettlementClass.Suburb or SettlementClass.CityResidential) ? RegionalLook.TicinoStone : RegionalLook.None;
        if (canton.Equals("VS", StringComparison.OrdinalIgnoreCase)) return altitude >= ChaletFrom ? RegionalLook.DarkChalet : RegionalLook.None;
        return ChaletCantons.Contains(canton) && (place == SettlementClass.MountainVillage || altitude >= Settlement.MountainFromM)
            ? RegionalLook.Chalet : RegionalLook.None;
    }

    /// <summary>
    /// A building's look wherever it stands: a mountain village's (<see cref="MountainVillage"/>, <see cref="Of"/>), else a
    /// lowland or valley village's (<see cref="VillageHouses"/>, #2529). The one entry the mesh builder, the far stand-in and
    /// the balconies ask.
    /// </summary>
    public static RegionalLook Pick(string canton, float altitude, SettlementClass place, Building b, bool pitched, uint seed, out RegionalLook village,
        bool engadin = false, BuildingTile? tile = null, int index = -1)
    {
        var look = PickBuilt(canton, altitude, place, b, pitched, seed, out village, engadin, tile, index);
        // an old look on a building of no exact year: its period may say it is newer (#2775)
        if (look == RegionalLook.None || b.YearBuilt != 0 || tile?.Periods == null || index < 0) return look;
        ushort year = BuildingAges.YearOf(tile, index, look, place);
        return year == 0 ? look : PickBuilt(canton, altitude, place, BuildingAges.Built(b, year), pitched, seed, out village, engadin, tile, index);
    }

    /// <summary><see cref="Pick"/> by the building's own year alone (none: old).</summary>
    private static RegionalLook PickBuilt(string canton, float altitude, SettlementClass place, Building b, bool pitched, uint seed, out RegionalLook village,
        bool engadin, BuildingTile? tile, int index)
    {
        village = canton.Length == 0 ? RegionalLook.None : MountainVillage(canton, altitude, place);
        // the Engadin (#2533): its masonry houses, never a log chalet; a farm building on its own keeps S11's barn
        if (engadin && canton.Equals("GR", StringComparison.OrdinalIgnoreCase) && !EngadinHouses.Off)
        {
            var (_, elong, ewide) = VillageHouses.Extent(b);
            var e = EngadinHouses.Of(place, b, pitched, elong, ewide, seed);
            if (e != RegionalLook.None) { village = RegionalLook.None; return e; }
            if (village == RegionalLook.None || !Farm(b)) { village = RegionalLook.None; return RegionalLook.None; }
            return Of(village, b, pitched, seed);
        }
        if (village != RegionalLook.None) return Of(village, b, pitched, seed);
        var region = VillageHouses.Region(canton, altitude, place);
        if (region == LowlandRegion.None || !pitched) return RegionalLook.None;
        // a Valais valley village's barns and granaries (#2572): its raccards and granges, larch over a stone storey as up
        // the side valleys, in a dense core too (Saillon's, classed a town's)
        if (region == LowlandRegion.ValaisValley && VillageHouses.ValaisFarm(b))
            return PlanArea(b) <= GranaryArea ? RegionalLook.Granary : RegionalLook.Barn;
        var (_, length, width) = VillageHouses.Extent(b);
        // a farmhouse stands apart from a terrace (#2569): the tile's neighbours, where the caller has them
        int sides = tile != null ? VillageHouses.SharedSides(tile, index) : 0;
        return VillageHouses.Of(region, b, pitched, length, width, place == SettlementClass.CityResidential, sides,
            place is SettlementClass.CityResidential or SettlementClass.CityCentre, seed);
    }

    /// <summary>The first dress code of a look carried in the wall dress channel (CUSTOM0.w, as S21's town dress, #2459).</summary>
    public const int DressBase = 100;

    /// <summary>
    /// Whether a look rides in the wall dress channel (<see cref="VillageHouses.Frame"/>: dress <see cref="DressBase"/> + the
    /// look) rather than the wall colour's alpha: S25's and every later look. The alpha has room for seven looks (bytes 248-254,
    /// the S3 and S11 ones); the dress channel for any number.
    /// </summary>
    public static bool Dressed(RegionalLook look) => look >= RegionalLook.VaudFarm;

    /// <summary>
    /// S1's settlement class at a building's footprint middle (the tile's map, computed once per tile); a wing of a building in
    /// several solids reads it at its largest wing's (<see cref="BuildingPlace.LeaderOf"/>, #3161).
    /// </summary>
    public static SettlementClass PlaceOf(BuildingTile tile, Building b)
    {
        var (x, z, _) = SettlementMap.Footprint(BuildingPlace.LeaderOf(tile, b));
        return SettlementMap.For(tile, tile.Id).At(x, z);
    }

    /// <summary>
    /// A building's look: its place's (<see cref="MountainVillage"/>), if it is a kind that wears it and its seed does
    /// not make it one of the village's plastered houses (<see cref="Plastered"/>). A chalet is a house, a small block of
    /// flats or a hotel of up to four storeys under a pitched roof; a Ticino stone house a house, barn or annex from before
    /// 1950 (or of no known year: the old ones have none) under a pitched roof.
    /// </summary>
    public static RegionalLook Of(RegionalLook place, Building b, bool pitched, uint seed)
    {
        if (place == RegionalLook.None || !pitched) return RegionalLook.None;
        // the farm buildings (#2283): a barn, a Valais granary, a Ticino rustico; built before 1980 or of no known year
        // (a new farm shed is a steel hall), and no taller than a barn
        if (!MountainOff && Farm(b) && (b.YearBuilt == 0 || b.YearBuilt < 1980) && b.MaxY - b.MinY is >= 2.5f and < 14f)
            return place switch
            {
                RegionalLook.TicinoStone => RegionalLook.Rustico,
                RegionalLook.DarkChalet when PlanArea(b) <= GranaryArea => RegionalLook.Granary,
                _ => RegionalLook.Barn,
            };
        if (place == RegionalLook.TicinoStone)
            return (b.Kind is BuildingKind.House or BuildingKind.Other || MountainOff && Farm(b))
                && (b.YearBuilt == 0 || b.YearBuilt < 1950) && b.MaxY - b.MinY < 16f ? place : RegionalLook.None;
        return b.Kind is BuildingKind.House or BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Agricultural
            && !Big(b) && b.MaxY - b.MinY >= 4f && !Plastered(b, seed) ? place : RegionalLook.None;
    }

    /// <summary>A farm building: a barn, stable or granary (GWR 1271/1276-1278) or a minor building with no dwelling (1274).</summary>
    public static bool Farm(Building b) => b.Kind is BuildingKind.Agricultural or BuildingKind.Annex;

    /// <summary>
    /// <c>--no-lowland-barns</c> (#2531, S27): the farm buildings below the mountains as before, the kind's flat timber or the
    /// garage's band (with <see cref="TownBlocks"/>' village barns off too), for before/after shots.
    /// </summary>
    public static bool LowlandOff { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-lowland-barns");

    /// <summary>
    /// A farm building below the mountains (#2531, S27): a barn, shed or stable of a Plateau, Jura or Emmental village or
    /// farm, where <see cref="MountainVillage"/> gives no look. It wears <see cref="RegionalLook.Barn"/>'s boards over a stone
    /// stable storey (the shader's barn), under a tiled roof (<see cref="LowlandRoof"/>) and in its region's timber
    /// (<see cref="LowlandWall"/>). Built before 1980 or of no known year (a new farm shed is a steel hall), pitched, and no
    /// taller than a barn; never in a town (a town block filed as a barn is <see cref="TownBlocks"/>' building).
    /// </summary>
    public static bool LowlandBarn(SettlementClass place, Building b, bool pitched) =>
        !LowlandOff && pitched && Farm(b) && !TownBlocks.Town(place)
        && (b.YearBuilt == 0 || b.YearBuilt < 1980) && b.MaxY - b.MinY is >= 2.5f and < 16f;

    /// <summary>The cantons whose lowland barns are the Bernese and central kind: warm brown boards (the rest weather grey).</summary>
    private static readonly HashSet<string> BrownBarnCantons = new(StringComparer.OrdinalIgnoreCase)
        { "BE", "LU", "SO", "AG", "ZG", "OW", "NW", "UR", "SZ", "ZH", "TG", "SG", "AR", "AI", "GL", "SH", "BL", "BS" };

    /// <summary>
    /// A lowland barn's boards (sRGB): the Emmental's and the Mittelland's warm brown, or the Vaud, Geneva, Fribourg and Jura
    /// barns' boards weathered silver-grey over their stone ground storey.
    /// </summary>
    public static Color LowlandWall(string canton, uint seed) => BrownBarnCantons.Contains(canton)
        ? ((seed & 1) == 0 ? new Color(0.50f, 0.35f, 0.21f) : new Color(0.44f, 0.31f, 0.19f))
        : ((seed & 1) == 0 ? new Color(0.55f, 0.49f, 0.42f) : new Color(0.49f, 0.43f, 0.36f));

    /// <summary>A lowland barn's roof (sRGB): old red-brown clay tiles, darker than a house's.</summary>
    public static Color LowlandRoof(uint seed) =>
        (seed & 2) == 0 ? new Color(0.55f, 0.30f, 0.22f) : new Color(0.48f, 0.27f, 0.21f);

    /// <summary>A lowland barn's eaves: a long, low roof far past its walls over the threshing floor's door.</summary>
    public static readonly RoofOverhangs.Reach LowlandReach = new(1.0f, 0.8f);

    /// <summary>
    /// A Valais farm building this small or smaller in plan is a granary (Stadel, Mazot, Raccard: 4 x 4 m to 6 x 8 m); a
    /// bigger one is a barn and stable. Square metres.
    /// </summary>
    public const float GranaryArea = 50f;

    /// <summary>The building's area in plan: its roofs seen from above (the surveyed solid has no eaves), square metres.</summary>
    public static float PlanArea(Building b)
    {
        float area = 0f;
        var t = b.Triangles;
        for (int i = 0; i < b.ShellCount * 9; i += 9)
        {
            float ux = t[i + 3] - t[i], uy = t[i + 4] - t[i + 1], uz = t[i + 5] - t[i + 2];
            float vx = t[i + 6] - t[i], vy = t[i + 7] - t[i + 1], vz = t[i + 8] - t[i + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            // a roof either way round (surveyed roofs wind both ways), never the floor at the solid's foot
            if (len < 1e-6f || MathF.Abs(ny / len) < BuildingTriangles.RoofNormalY
                || MathF.Min(t[i + 1], MathF.Min(t[i + 4], t[i + 7])) < b.MinY + 0.5f) continue;
            area += 0.5f * MathF.Abs(ny);
        }
        return area;
    }

    /// <summary>Above four storeys (or 15.5 m with no storey count): a block, plastered even in a chalet village.</summary>
    public static bool Big(Building b) => b.Floors == 0 ? b.MaxY - b.MinY >= 15.5f : b.Floors > 4;

    /// <summary>
    /// A chalet village's plastered houses: not every house is timber (old stone houses, newer villas). About a quarter,
    /// more of those built since 1970 and more down toward the valley floor (within 250 m of <see cref="ChaletFrom"/>).
    /// </summary>
    public static bool Plastered(Building b, uint seed)
    {
        float share = 0.25f + (b.YearBuilt >= 1970 ? 0.15f : 0f) + (b.MinY < ChaletFrom + 250f ? 0.1f : 0f);
        return ((seed * 2654435761u) >> 8) / 16777216f < share;
    }

    /// <summary>
    /// The look a building's balconies take: its own, or in a chalet village a plastered block's timber balconies (the
    /// village's big blocks of flats and hotels: plaster walls, wooden balconies).
    /// </summary>
    public static RegionalLook BalconyLook(RegionalLook place, RegionalLook look, Building b, bool pitched) =>
        look != RegionalLook.None && !Dressed(look) ? look
        : Dressed(look) ? RegionalLook.None
        : place is RegionalLook.Chalet or RegionalLook.DarkChalet && pitched && Big(b)
          && b.Kind is BuildingKind.Apartment or BuildingKind.Commercial ? place : RegionalLook.None;

    /// <summary>Whether a look's roof is laid in stone slabs (Ticino's piode, old Valais chalets').</summary>
    public static bool StoneRoof(RegionalLook look, ushort year) =>
        look is RegionalLook.TicinoStone or RegionalLook.Rustico
        || look is RegionalLook.DarkChalet or RegionalLook.Granary or RegionalLook.Barn or RegionalLook.ValaisStone or RegionalLook.ValaisTimber && (year == 0 || year < 1960);

    /// <summary>
    /// A Valais valley wall colour whose luminance (linear) is under this is bare rubble, over it a lime wash: the shader's
    /// <c>lowland_wall</c> reads the one from the other (#2572).
    /// </summary>
    public const float ValaisWashFrom = 0.27f;

    /// <summary>The wall alpha that carries a look to the shader (1 for none).</summary>
    public static float Alpha(RegionalLook look) => look == RegionalLook.None || Dressed(look) ? 1f : (255 - (int)look) / 255f;

    /// <summary>The roof alpha of a stone-slab roof (1 for tiles).</summary>
    public const float StoneRoofAlpha = 254f / 255f;

    /// <summary>
    /// A look's wall colour (sRGB): a chalet's timber, honey or burnt dark (the shader whitewashes or lays stone on its
    /// masonry ground storey), a Ticino house's grey gneiss. The far stand-in takes it whole.
    /// </summary>
    public static Color Wall(RegionalLook look, uint seed) => look switch
    {
        RegionalLook.Chalet => (seed & 1) == 0 ? new Color(0.58f, 0.39f, 0.22f) : new Color(0.50f, 0.33f, 0.18f),
        RegionalLook.DarkChalet => (seed & 1) == 0 ? new Color(0.34f, 0.22f, 0.13f) : new Color(0.29f, 0.19f, 0.12f),
        RegionalLook.Granary => (seed & 1) == 0 ? new Color(0.30f, 0.19f, 0.11f) : new Color(0.26f, 0.17f, 0.10f),
        RegionalLook.Barn => (seed & 1) == 0 ? new Color(0.42f, 0.30f, 0.19f) : new Color(0.36f, 0.25f, 0.16f),
        RegionalLook.TicinoStone or RegionalLook.Rustico => (seed % 3) switch
        {
            0 => new Color(0.63f, 0.61f, 0.57f),
            1 => new Color(0.58f, 0.57f, 0.55f),
            _ => new Color(0.66f, 0.62f, 0.55f),
        },
        // S25 (#2529): a Vaud farmhouse's lime render, cream to ochre; a Bernese one's honey timber (the shader whitewashes
        // its ground storey); a Valais house's rubble, warmer than Ticino's gneiss; an old village house's lime render
        RegionalLook.VaudFarm => (seed % 3) switch
        {
            0 => new Color(0.87f, 0.81f, 0.67f),
            1 => new Color(0.84f, 0.77f, 0.62f),
            _ => new Color(0.89f, 0.85f, 0.75f),
        },
        RegionalLook.BerneseFarm => (seed & 1) == 0 ? new Color(0.56f, 0.38f, 0.22f) : new Color(0.49f, 0.33f, 0.19f),
        // a Valais valley house's lime wash, house by house (#2572): off-white, sand, pale grey, warm; or none left, its
        // rubble bare (the shader tells that one by its darkness: ValaisWashFrom). Not the timber pick's seed % 3.
        RegionalLook.ValaisStone or RegionalLook.ValaisTimber => (seed / 3 % 5) switch
        {
            0 => new Color(0.80f, 0.77f, 0.71f),
            1 => new Color(0.78f, 0.72f, 0.61f),
            2 => new Color(0.74f, 0.74f, 0.72f),
            3 => new Color(0.81f, 0.74f, 0.63f),
            _ => new Color(0.50f, 0.46f, 0.41f),
        },
        RegionalLook.OldVillage => (seed % 4) switch
        {
            0 => new Color(0.88f, 0.85f, 0.78f),
            1 => new Color(0.85f, 0.80f, 0.71f),
            2 => new Color(0.81f, 0.79f, 0.75f),
            _ => new Color(0.87f, 0.82f, 0.70f),
        },
        // S29 (#2533): an Engadin house's lime render, white or a warm ochre, some greyed by age
        RegionalLook.Engadin or RegionalLook.EngadinFarm => (seed % 5) switch
        {
            0 => new Color(0.91f, 0.89f, 0.84f),
            1 => new Color(0.88f, 0.86f, 0.80f),
            2 => new Color(0.89f, 0.78f, 0.57f),
            3 => new Color(0.84f, 0.80f, 0.70f),
            _ => new Color(0.92f, 0.90f, 0.86f),
        },
        _ => Colors.White,
    };

    /// <summary>A look's roof colour (sRGB): grey stone slabs, or a chalet's dark brown tiles and shingles.</summary>
    public static Color Roof(RegionalLook look, ushort year) => StoneRoof(look, year)
        ? new Color(0.47f, 0.46f, 0.44f)
        : look switch
        {
            // old hand-made tiles, weathered: a farmhouse's and an old village house's; a Valais house's newer roof
            RegionalLook.VaudFarm or RegionalLook.OldVillage => new Color(0.53f, 0.31f, 0.23f),
            RegionalLook.BerneseFarm => new Color(0.46f, 0.28f, 0.21f),
            RegionalLook.ValaisStone or RegionalLook.ValaisTimber => new Color(0.42f, 0.34f, 0.30f),
            // an Engadin roof: grey slate and sheet over the old larch shingles
            RegionalLook.Engadin or RegionalLook.EngadinFarm => new Color(0.40f, 0.40f, 0.40f),
            _ => new Color(0.38f, 0.31f, 0.27f),
        };

    /// <summary>
    /// A chalet's eaves: far past the walls, the gable's verges most of all (Bernese chalets carry 1.5 m and more over the
    /// gable front); a Ticino house's roof sits close on its walls.
    /// </summary>
    public static RoofOverhangs.Reach? Reach(RegionalLook look) => look switch
    {
        RegionalLook.Chalet or RegionalLook.DarkChalet => new RoofOverhangs.Reach(1.1f, 1.3f),
        // a granary's roof hangs wide and low over its small box, a barn's over its hay doors
        RegionalLook.Granary => new RoofOverhangs.Reach(0.8f, 0.7f),
        RegionalLook.Barn => new RoofOverhangs.Reach(0.9f, 0.9f),
        RegionalLook.TicinoStone or RegionalLook.Rustico => new RoofOverhangs.Reach(0.35f, 0.25f),
        // S25: a Vaud farmhouse's wide eave over its barn door (the avant-toit), a Bernese one's roof reaching far over
        // every wall, a Valais stone house's close roof, an old village house's modest eaves
        RegionalLook.VaudFarm => new RoofOverhangs.Reach(1.2f, 0.6f),
        RegionalLook.BerneseFarm => new RoofOverhangs.Reach(1.5f, 1.2f),
        RegionalLook.ValaisStone => new RoofOverhangs.Reach(0.4f, 0.3f),
        // S33: timber storeys under a roof reaching farther, to keep the rain off the logs
        RegionalLook.ValaisTimber => new RoofOverhangs.Reach(0.8f, 0.7f),
        // S29: an Engadin roof sits low and close over its thick walls
        RegionalLook.Engadin or RegionalLook.EngadinFarm => new RoofOverhangs.Reach(0.5f, 0.35f),
        RegionalLook.OldVillage => new RoofOverhangs.Reach(0.6f, 0.4f),
        _ => null,
    };
}
