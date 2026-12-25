using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// The shops on a town's ground floors (#2261, street life S7): which buildings have shop units on the street, and what each
/// unit's front shows. Real OSM shops where they are mapped (<c>shops.tsv.gz</c>, written by <c>TerrainPreprocessor --shops</c>,
/// embedded like <see cref="Venues"/>' list, matched by containment), else a believable mix drawn from the building's key by
/// its place (old town, city centre, a village...), its street and its language region. A pure function of the tile and its
/// roads, so every peer agrees without a byte sent. Rules and numbers: <c>docs/notes/terrain/ground-floor-shops.md</c>.
/// </summary>
public static class StreetShops
{
    /// <summary>The embedded list's resource name (<c>UnitSportSwitzerland.csproj</c>).</summary>
    public const string ResourceName = "shops.tsv.gz";

    private static readonly Lazy<Index> Loaded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    private static Index? _override;

    /// <summary>Replaces the embedded list (a check's hand-made shops); null restores it. Set before the tiles it applies to are read.</summary>
    public static IReadOnlyList<StreetShopRecord>? Override
    {
        set => _override = value == null ? null : new Index(value.ToList());
    }

    private static Index Current => _override ?? Loaded.Value;

    /// <summary>
    /// <c>--no-streetshops</c>: the ground floors as before #2261 (no shop units added, no main-door fronts, no kinds, no mapped
    /// shops): the before half of a before/after shot from one build, and the survey's baseline. Set before tiles are read.
    /// </summary>
    public static bool Off { get; set; } = OffByArgs();

    private static bool OffByArgs()
    {
#if GODOT
        return CmdArgs.Has("--no-streetshops");
#else
        return false;
#endif
    }

    public static IReadOnlyList<StreetShopRecord> List => Current.Rows;

    // ---- which shops a solid holds -----------------------------------------------------------------------------------

    /// <summary>A mapped shop a solid holds: its kind and its point in the tile's frame.</summary>
    public readonly record struct Held(ShopFrontKind Kind, float X, float Z);

    private sealed class TileShops
    {
        public Held[][]? ByBuilding;
    }

    private static readonly ConditionalWeakTable<BuildingTile, TileShops> Cache = new();

    private static TileShops Of(BuildingTile tile) => Cache.GetValue(tile, t => new TileShops { ByBuilding = Match(t) });

    /// <summary>The mapped shops the solid holds, in list order (empty for most).</summary>
    public static IReadOnlyList<Held> HeldBy(BuildingTile tile, int index) =>
        Of(tile).ByBuilding is { } all && index >= 0 && index < all.Length ? all[index] : Array.Empty<Held>();

    /// <summary>For each building of a tile, the mapped shops its solid covers; null when it holds none. The Swiss tiles only.</summary>
    private static Held[][]? Match(BuildingTile tile)
    {
        var index = Current;
        if (index.Rows.Count == 0) return null;
        var id = tile.Id;
        // the rows near the tile, in its own frame (x east, z south), through their Earth positions: a flat tile's
        // kilometre and the eight round it, or a leaf's stand-in and its neighbours (#2229's way)
        var cells = new List<int[]>();
        if (Terrain.Leaves.LeafStandIn.TryLeaf(id, out var leaf))
        {
            foreach (var key in leaf.Neighbours().Prepend(leaf))
                if (index.ByLeaf.TryGetValue(key, out var cell)) cells.Add(cell);
        }
        else
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = 1; dz >= -1; dz--)
                    if (index.ByTile.TryGetValue(id.Neighbour(dx, dz), out var cell)) cells.Add(cell);
        }
        var near = new List<(int Venue, float X, float Z)>();
        var at = new Dictionary<int, (float X, float Z)>();
        foreach (var cell in cells)
            foreach (int v in cell)
            {
                var (x, _, z) = index.Places[v].InTile(id);
                if (x < -Venues.Reach || x > ChunkFormat.TileSizeM + Venues.Reach || z < -Venues.Reach || z > ChunkFormat.TileSizeM + Venues.Reach) continue;
                near.Add((v, (float)x, (float)z));
                at[v] = ((float)x, (float)z);
            }
        var found = Venues.Within(tile, near, new List<(int, int)>());
        if (found.Count == 0) return null;
        var lists = new List<Held>?[tile.Buildings.Count];
        foreach (var (v, b) in found)
            (lists[b] ??= new List<Held>()).Add(new Held(index.Rows[v].Kind, at[v].X, at[v].Z));
        return lists.Select(l => l?.ToArray() ?? Array.Empty<Held>()).ToArray();
    }

    /// <summary>The play shop (<see cref="Loot.ShopType"/>) the first mapped shop of a solid makes it, for <see cref="BuildingFootprint.ShopOf"/>.</summary>
    public static Loot.ShopType[]? PlayShops(BuildingTile tile)
    {
        if (Off || Of(tile).ByBuilding is not { } all) return null;
        Loot.ShopType[]? shops = null;
        for (int i = 0; i < all.Length; i++)
            foreach (var h in all[i])
            {
                var t = PlayShopOf(h.Kind);
                if (t == Loot.ShopType.None) continue;
                (shops ??= new Loot.ShopType[all.Length])[i] = t;
                break;
            }
        return shops;
    }

    /// <summary>What a front's kind sells in play, or None for a kind no play shop stands for (a bank, a hairdresser).</summary>
    public static Loot.ShopType PlayShopOf(ShopFrontKind k) => k switch
    {
        ShopFrontKind.Bakery or ShopFrontKind.Butcher or ShopFrontKind.Grocery or ShopFrontKind.Deli or ShopFrontKind.VillageShop => Loot.ShopType.Grocery,
        ShopFrontKind.Kiosk or ShopFrontKind.Books or ShopFrontKind.Souvenir or ShopFrontKind.Toys => Loot.ShopType.Kiosk,
        ShopFrontKind.Pharmacy or ShopFrontKind.Drugstore or ShopFrontKind.Optician => Loot.ShopType.Pharmacy,
        ShopFrontKind.Boutique or ShopFrontKind.Shoes or ShopFrontKind.Jeweller => Loot.ShopType.Boutique,
        ShopFrontKind.Electronics => Loot.ShopType.Electronics,
        ShopFrontKind.Sport or ShopFrontKind.Bicycle or ShopFrontKind.SportRental => Loot.ShopType.Sport,
        ShopFrontKind.Hardware or ShopFrontKind.Interior => Loot.ShopType.Hardware,
        _ => Loot.ShopType.None,
    };

    /// <summary>The front a play shop's building shows when nothing is mapped in it (a Commercial shop, #273).</summary>
    public static ShopFrontKind FrontOfPlayShop(Loot.ShopType t, SettlementClass place, string seed) => t switch
    {
        Loot.ShopType.Grocery => Fnv.Unit(seed + "|grocer") switch { < 0.25 => ShopFrontKind.Bakery, < 0.35 => ShopFrontKind.Butcher, _ => ShopFrontKind.Grocery },
        Loot.ShopType.Kiosk => place == SettlementClass.MountainVillage ? ShopFrontKind.Souvenir : ShopFrontKind.Kiosk,
        Loot.ShopType.Pharmacy => Fnv.Unit(seed + "|drug") < 0.3 ? ShopFrontKind.Drugstore : ShopFrontKind.Pharmacy,
        Loot.ShopType.Boutique => ShopFrontKind.Boutique,
        Loot.ShopType.Electronics => ShopFrontKind.Electronics,
        Loot.ShopType.Sport or Loot.ShopType.GunShop => place == SettlementClass.MountainVillage ? ShopFrontKind.SportRental : ShopFrontKind.Sport,
        Loot.ShopType.Hardware => ShopFrontKind.Hardware,
        _ => ShopFrontKind.None,
    };

    // ---- the place: S1's settlement class (#2252) ----------------------------------------------------------------------

    /// <summary>
    /// What kind of place a point of the tile is (tile-local metres): S1's <see cref="SettlementClass"/> (#2252) of its 25 m cell,
    /// from the tile's own buildings (<see cref="SettlementMap.For"/>, computed once per decoded tile and shared with the street
    /// lights and the rest of street life).
    /// </summary>
    public static SettlementClass PlaceAt(BuildingTile tile, float x, float z) => SettlementMap.For(tile, tile.Id).At(x, z);

    // ---- which buildings have shops on the ground floor ------------------------------------------------------------------

    /// <summary>The street in front of a door: how far its centreline is, m, and its class (null: none within reach).</summary>
    public readonly record struct Street(float Distance, RoadClass Class);

    /// <summary>A main street: a through road a town's shops line.</summary>
    public static bool IsMain(RoadClass c) => c is RoadClass.Major or RoadClass.Road or RoadClass.Square;

    /// <summary>How near its street's centreline a front door stands to face it, m: a 4 m sidewalk and half a wide street.</summary>
    public const float FacingM = 14f;

    /// <summary>
    /// The share of street-facing blocks of flats whose ground floor is shops, by place and street (#2261): nearly every one
    /// in an old town or a centre, some on a residential quarter's main street, a few elsewhere. An old town's or a centre's side
    /// street has nearly as many as its main one (#2573: Carouge's lanes, a shop, café or workshop in almost every house).
    /// </summary>
    public static float ShopShare(SettlementClass place, bool main) => place switch
    {
        SettlementClass.OldTown => main ? 0.95f : 0.9f,
        SettlementClass.CityCentre => main ? 0.9f : 0.8f,
        SettlementClass.CityResidential => main ? 0.45f : 0.08f,
        SettlementClass.Suburb => main ? 0.2f : 0f,
        SettlementClass.Village or SettlementClass.MountainVillage => main ? 0.3f : 0.05f,
        _ => 0f,
    };

    /// <summary>
    /// Whether a block of flats plans its ground floor as shop units (<see cref="BuildingType.MixedUse"/>): it holds a mapped
    /// shop, or it faces a street in a place whose share says so (by the building's key). Never in open country or a hamlet.
    /// </summary>
    public static bool GroundShops(BuildingTile tile, int index, Vector2 door, Street? street, string key)
    {
        if (Off) return false;
        var place = PlaceAt(tile, door.X, door.Y);
        if (place is SettlementClass.OpenCountry or SettlementClass.Hamlet) return Why == null ? false : Tell(key, $"flats, {place}: no shops", false);
        if (HeldBy(tile, index).Any(h => h.Kind != ShopFrontKind.None)) return Why == null ? true : Tell(key, $"flats, {place}: holds a mapped shop", true);
        if (street is not { } s) return Why == null ? false : Tell(key, $"flats, {place}: no street within 40 m of the door", false);
        if (s.Distance > FacingM || s.Class is RoadClass.Track or RoadClass.Path or RoadClass.Link)
            return Why == null ? false : Tell(key, $"flats, {place}: street {s.Class} {s.Distance:F1} m from the door (over {FacingM} m or not a street)", false);
        float share = ShopShare(place, IsMain(s.Class)), roll = (float)Fnv.Unit(key + "|groundshops");
        return Why == null ? roll < share : Tell(key, $"flats, {place}, {s.Class} {s.Distance:F1} m: share {share:F2}, roll {roll:F2}", roll < share);
    }

    /// <summary>
    /// Whether a town house (a house or a small building of no kind, not a block of flats) has a shop on its ground floor
    /// (#2386): an old town's and a centre's narrow houses are mostly GWR houses of three to five storeys, and S7's flats-only
    /// rule left Nyon's Grand-Rue, Carouge and Lutry bare. In an old town or a centre only, two storeys or more, its main
    /// door facing a street, by the same share and the same dice as a block of flats (<see cref="ShopShare"/>).
    /// </summary>
    public static bool TownHouseShop(BuildingTile tile, Vector2 door, Street? street, string key, int storeys)
    {
        if (Off) return false;
        var place = PlaceAt(tile, door.X, door.Y);
        if (place is not (SettlementClass.OldTown or SettlementClass.CityCentre)) return false;
        if (storeys < 2) return Why == null ? false : Tell(key, $"town house, {place}: one storey, no shop", false);
        if (street is not { } s || s.Distance > FacingM || s.Class is RoadClass.Track or RoadClass.Path or RoadClass.Link)
            return Why == null ? false : Tell(key, $"town house, {place}: no street within {FacingM} m of the door", false);
        float share = ShopShare(place, IsMain(s.Class)), roll = (float)Fnv.Unit(key + "|groundshops");
        return Why == null ? roll < share : Tell(key, $"town house, {place}, {s.Class} {s.Distance:F1} m: share {share:F2}, roll {roll:F2}", roll < share);
    }

    /// <summary>Why each building's ground floor got shops or not, by footprint key, while the survey asks (<c>--why</c>); null otherwise.</summary>
    internal static System.Collections.Concurrent.ConcurrentDictionary<string, string>? Why;

    /// <summary>Adds a note to a building's reason while the survey asks (<c>--why</c>).</summary>
    internal static void Note(string key, string note)
    {
        if (Why != null) Why.AddOrUpdate(key, "(no rule) " + note, (_, r) => r + "; " + note);
    }

    internal static bool Tell(string key, string reason, bool result)
    {
        if (Why != null) Why[key] = (result ? "shops: " : "none: ") + reason;
        return result;
    }

    /// <summary>
    /// Whether a building that is no block of flats (a shop building, a bank, a house holding a mapped shop) gets a glazed front
    /// round its main door: in a town or a village, on a street, when it is a shop, a bank, or holds a mapped one.
    /// </summary>
    public static bool MainFront(BuildingTile tile, int index, Vector2 door, Street? street, bool shopOrBank)
    {
        if (Off) return false;
        var place = PlaceAt(tile, door.X, door.Y);
        if (place is SettlementClass.OpenCountry) return false;
        bool held = HeldBy(tile, index).Any(h => h.Kind != ShopFrontKind.None);
        if (!held && (!shopOrBank || place == SettlementClass.Hamlet)) return false;
        return street is { } s && s.Distance <= FacingM && s.Class is not (RoadClass.Track or RoadClass.Path or RoadClass.Link);
    }

    // ---- what a unit is ------------------------------------------------------------------------------------------------

    private static readonly (ShopFrontKind Kind, int Weight)[] TownMix =
    {
        (ShopFrontKind.Boutique, 14), (ShopFrontKind.Bakery, 8), (ShopFrontKind.Pharmacy, 6), (ShopFrontKind.Hairdresser, 8),
        (ShopFrontKind.Kiosk, 5), (ShopFrontKind.Bank, 4), (ShopFrontKind.Optician, 4), (ShopFrontKind.Shoes, 5),
        (ShopFrontKind.Jeweller, 4), (ShopFrontKind.Books, 3), (ShopFrontKind.Electronics, 4), (ShopFrontKind.Florist, 3),
        (ShopFrontKind.Drugstore, 3), (ShopFrontKind.Grocery, 5), (ShopFrontKind.Deli, 3), (ShopFrontKind.Travel, 2),
        (ShopFrontKind.Beauty, 3), (ShopFrontKind.Butcher, 2), (ShopFrontKind.Toys, 1), (ShopFrontKind.Interior, 2),
        (ShopFrontKind.Laundry, 1), (ShopFrontKind.Sport, 2), (ShopFrontKind.Vacant, 4),
    };

    private static readonly (ShopFrontKind Kind, int Weight)[] QuarterMix =
    {
        (ShopFrontKind.Bakery, 10), (ShopFrontKind.Hairdresser, 10), (ShopFrontKind.Kiosk, 8), (ShopFrontKind.Grocery, 10),
        (ShopFrontKind.Pharmacy, 6), (ShopFrontKind.Laundry, 4), (ShopFrontKind.Beauty, 4), (ShopFrontKind.Butcher, 3),
        (ShopFrontKind.Florist, 3), (ShopFrontKind.Bicycle, 2), (ShopFrontKind.Travel, 2), (ShopFrontKind.Boutique, 3),
        (ShopFrontKind.Bank, 2), (ShopFrontKind.Vacant, 6),
    };

    private static readonly (ShopFrontKind Kind, int Weight)[] VillageMix =
    {
        (ShopFrontKind.Grocery, 26), (ShopFrontKind.Bakery, 18), (ShopFrontKind.Post, 12), (ShopFrontKind.Butcher, 8),
        (ShopFrontKind.Hairdresser, 10), (ShopFrontKind.Bank, 6), (ShopFrontKind.Kiosk, 4), (ShopFrontKind.Florist, 4),
        (ShopFrontKind.Hardware, 3), (ShopFrontKind.Vacant, 5),
    };

    private static readonly (ShopFrontKind Kind, int Weight)[] MountainMix =
    {
        (ShopFrontKind.SportRental, 22), (ShopFrontKind.Souvenir, 18), (ShopFrontKind.Grocery, 18), (ShopFrontKind.Bakery, 10),
        (ShopFrontKind.Post, 7), (ShopFrontKind.Sport, 8), (ShopFrontKind.Deli, 5), (ShopFrontKind.Pharmacy, 3),
        (ShopFrontKind.Hairdresser, 3), (ShopFrontKind.Vacant, 4),
    };

    /// <summary>The weighted mix a place draws its unmapped units from.</summary>
    public static IReadOnlyList<(ShopFrontKind Kind, int Weight)> MixFor(SettlementClass place) => place switch
    {
        SettlementClass.OldTown or SettlementClass.CityCentre => TownMix,
        SettlementClass.MountainVillage => MountainMix,
        SettlementClass.Village or SettlementClass.Hamlet => VillageMix,
        _ => QuarterMix,
    };

    /// <summary>An unmapped unit's kind, drawn from its place's mix by <paramref name="seed"/> (its door's key).</summary>
    public static ShopFrontKind Draw(SettlementClass place, string seed)
    {
        var mix = MixFor(place);
        int total = mix.Sum(m => m.Weight);
        double r = Fnv.Unit(seed + "|front") * total;
        foreach (var (k, w) in mix)
        {
            if (r < w) return k;
            r -= w;
        }
        return mix[^1].Kind;
    }

    /// <summary>The unmapped units of a city block of <see cref="OfficeStoreys"/> or more that are offices or practices (#2715).</summary>
    public const float OfficeShare = 0.35f;

    /// <summary>The storeys from which a block has offices below: Geneva's 19th century blocks, not Carouge's houses of three and four.</summary>
    public const int OfficeStoreys = 5;

    /// <summary>
    /// Whether an unmapped unit is an office (#2715): a city's real ground floors mix shops, entrances and offices, and the map names
    /// a shop or a venue in about half of them. The share keeps the shops nobody mapped about as many as before the units' plain doors
    /// got their fronts. An old town's units stay shops.
    /// </summary>
    public static bool IsOffice(SettlementClass place, int storeys, string seed) =>
        place is SettlementClass.CityCentre or SettlementClass.CityResidential
        && storeys >= OfficeStoreys && Fnv.Unit(seed + "|office") < OfficeShare;

    /// <summary>
    /// Of the shops the map does not name that a street's units could show, the share it does (#2715): all on a main street, one in
    /// four on a residential quarter's side street (<see cref="IsQuiet"/>), half on a city centre's; an old town's lanes keep theirs.
    /// </summary>
    public static float UnnamedShare(SettlementClass place, RoadClass street) =>
        IsQuiet(place, street) ? 0.25f : place == SettlementClass.CityCentre && !IsMain(street) ? 0.5f : 1f;

    /// <summary>A residential quarter's or a suburb's side street (#2715): flats, with a shop here and there.</summary>
    public static bool IsQuiet(SettlementClass place, RoadClass street) =>
        place is SettlementClass.CityResidential or SettlementClass.Suburb && !IsMain(street);

    /// <summary>
    /// What each of a building's shop doors shows, in the order given: the mapped shops first, each to the free door nearest
    /// its point, then a draw from the place's mix for the rest. A village's units never repeat a kind the building already
    /// shows when another is left to draw (one bakery, one post). Under a city block of <paramref name="storeys"/> some of the
    /// rest are offices (<see cref="IsOffice"/>; 0: none).
    /// </summary>
    public static ShopFrontKind[] Assign(BuildingTile tile, int index, IReadOnlyList<Vector2> doors, IReadOnlyList<string> seeds, int storeys = 0) =>
        Assign(tile, index, doors, seeds, storeys, out _);

    /// <summary>As <see cref="Assign(BuildingTile, int, IReadOnlyList{Vector2}, IReadOnlyList{string}, int)"/>, saying which doors show a mapped shop.</summary>
    public static ShopFrontKind[] Assign(BuildingTile tile, int index, IReadOnlyList<Vector2> doors, IReadOnlyList<string> seeds, int storeys, out bool[] mapped)
    {
        var kinds = new ShopFrontKind[doors.Count];
        mapped = new bool[doors.Count];
        if (Off) return kinds;
        foreach (var h in HeldBy(tile, index))
        {
            if (h.Kind == ShopFrontKind.None) continue;
            int best = -1;
            for (int i = 0; i < doors.Count; i++)
                if (kinds[i] == ShopFrontKind.None && (best < 0
                        || doors[i].DistanceSquaredTo(new Vector2(h.X, h.Z)) < doors[best].DistanceSquaredTo(new Vector2(h.X, h.Z))))
                    best = i;
            if (best < 0) break;
            kinds[best] = h.Kind;
            mapped[best] = true;
        }
        var all = Of(tile).ByBuilding;
        for (int i = 0; i < doors.Count; i++)
        {
            if (kinds[i] != ShopFrontKind.None) continue;
            var place = PlaceAt(tile, doors[i].X, doors[i].Y);
            if (IsOffice(place, storeys, seeds[i])) { kinds[i] = ShopFrontKind.Office; continue; }
            var k = Draw(place, seeds[i]);
            // not what the building shows already, nor what the map names close by (#2715)
            for (int tries = 1; tries < 8 && k != ShopFrontKind.Vacant && (kinds.Contains(k) || MappedNear(all, k, doors[i])); tries++) k = Draw(place, seeds[i] + "|" + tries);
            kinds[i] = k;
        }
        for (int i = 0; i < doors.Count; i++) kinds[i] = Localise(kinds[i], PlaceAt(tile, doors[i].X, doors[i].Y));
        return kinds;
    }

    /// <summary>How far apart two shops' signs may show the same word, m (#2715): what one sees along a street from one spot.</summary>
    public const float RepeatM = 60f;

    private static bool MappedNear(Held[][]? all, ShopFrontKind k, Vector2 at)
    {
        if (all == null) return false;
        foreach (var held in all)
            foreach (var h in held)
                if (h.Kind == k && at.DistanceSquaredTo(new Vector2(h.X, h.Z)) < RepeatM * RepeatM) return true;
        return false;
    }

    /// <summary>
    /// Which of its trade's words (<see cref="Word"/>'s variant) each front of a tile shows (#2715), so two shops of a trade within
    /// <see cref="RepeatM"/> do not show the same word. A building's fronts of a kind are one shop: they share the word, and the
    /// distance to another shop is between their nearest fronts. In door order each shop takes the first word not shown close by, or
    /// the one shown farthest off; then a shop still beside its own word chooses again, the later ones known. The same on every peer.
    /// </summary>
    public static int[] SignVariants(IReadOnlyList<(Vector2 At, int Building, ShopFrontKind Kind)> fronts)
    {
        var picked = new int[fronts.Count];
        foreach (var kind in Enumerable.Range(0, fronts.Count).GroupBy(i => fronts[i].Kind))
        {
            int words = Variants(kind.Key);
            if (words < 2) continue;
            var shops = kind.GroupBy(i => fronts[i].Building).Select(g => g.ToArray()).ToArray();
            var word = new int[shops.Length];
            var near = new float[words];
            for (int sweep = 0; sweep < 3; sweep++)
            {
                bool changed = false;
                for (int s = 0; s < shops.Length; s++)
                {
                    Array.Fill(near, float.MaxValue);
                    for (int o = 0; o < (sweep == 0 ? s : shops.Length); o++)
                    {
                        if (o == s) continue;
                        foreach (int i in shops[s])
                            foreach (int j in shops[o])
                                near[word[o]] = Math.Min(near[word[o]], fronts[j].At.DistanceSquaredTo(fronts[i].At));
                    }
                    int own = sweep == 0 ? 0 : word[s];
                    for (int v = 0; v < words && near[own] < RepeatM * RepeatM; v++)
                        if (near[v] > near[own]) own = v;
                    changed |= own != word[s];
                    word[s] = own;
                }
                if (sweep > 0 && !changed) break;
            }
            for (int s = 0; s < shops.Length; s++)
                foreach (int i in shops[s]) picked[i] = word[s];
        }
        return picked;
    }

    /// <summary>A kind as its place shows it: a village's grocery is its Dorfladen.</summary>
    public static ShopFrontKind Localise(ShopFrontKind k, SettlementClass place) =>
        k == ShopFrontKind.Grocery && place is SettlementClass.Village or SettlementClass.MountainVillage or SettlementClass.Hamlet ? ShopFrontKind.VillageShop : k;

    // ---- how a front looks -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The word over a front, in the place's language (its rules profile's <see cref="SpeechRule"/>): generic, never a brand.
    /// English is Canadian usage (#2367): a corner store is a Variety, a jeweller's a Jeweller, an empty unit For Lease.
    /// </summary>
    public static string Word(ShopFrontKind k, StreetLanguage language, int variant = 0)
    {
        int l = (int)language;
        if (variant > 0 && variant < Variants(k)) return variant == 1 ? Second(k)[l] : More(k)[variant - 2][l];
        string[] w = k switch
        {
            ShopFrontKind.Bakery => ["Bäckerei", "Boulangerie", "Panetteria", "Bakery"],
            ShopFrontKind.Butcher => ["Metzgerei", "Boucherie", "Macelleria", "Butcher"],
            ShopFrontKind.VillageShop => ["Dorfladen", "Épicerie", "Alimentari", "General Store"],
            ShopFrontKind.Grocery => ["Lebensmittel", "Alimentation", "Alimentari", "Grocery"],
            ShopFrontKind.Kiosk => ["Kiosk", "Kiosque", "Chiosco", "Variety"],
            ShopFrontKind.Pharmacy => ["Apotheke", "Pharmacie", "Farmacia", "Pharmacy"],
            ShopFrontKind.Drugstore => ["Drogerie", "Droguerie", "Drogheria", "Drug Store"],
            ShopFrontKind.Optician => ["Optik", "Opticien", "Ottica", "Optical"],
            ShopFrontKind.Hairdresser => ["Coiffeur", "Coiffure", "Parrucchiere", "Hair Salon"],
            ShopFrontKind.Florist => ["Blumen", "Fleuriste", "Fiori", "Flowers"],
            ShopFrontKind.Bank => ["Bank", "Banque", "Banca", "Bank"],
            ShopFrontKind.Post => ["Post", "Poste", "Posta", "Post Office"],
            ShopFrontKind.Boutique => ["Mode", "Mode", "Moda", "Fashion"],
            ShopFrontKind.Shoes => ["Schuhe", "Chaussures", "Scarpe", "Shoes"],
            ShopFrontKind.Books => ["Bücher", "Librairie", "Libreria", "Books"],
            ShopFrontKind.Jeweller => ["Uhren Schmuck", "Bijouterie", "Gioielleria", "Jeweller"],
            ShopFrontKind.Electronics => ["Elektro", "Électronique", "Elettronica", "Electronics"],
            ShopFrontKind.Sport => ["Sport", "Sport", "Sport", "Sports"],
            ShopFrontKind.Bicycle => ["Velo", "Cycles", "Bici", "Bikes"],
            ShopFrontKind.Souvenir => ["Souvenirs", "Souvenirs", "Souvenir", "Gifts"],
            ShopFrontKind.Hardware => ["Eisenwaren", "Quincaillerie", "Ferramenta", "Hardware"],
            ShopFrontKind.Travel => ["Reisen", "Voyages", "Viaggi", "Travel"],
            ShopFrontKind.Laundry => ["Reinigung", "Pressing", "Lavanderia", "Dry Cleaning"],
            ShopFrontKind.Deli => ["Feinkost", "Épicerie fine", "Gastronomia", "Deli"],
            ShopFrontKind.Toys => ["Spielwaren", "Jouets", "Giocattoli", "Toys"],
            ShopFrontKind.Vacant => ["Zu vermieten", "À louer", "Affittasi", "For Lease"],
            ShopFrontKind.SportRental => ["Sport Verleih", "Location Sport", "Noleggio Sport", "Sport Rentals"],
            ShopFrontKind.Beauty => ["Kosmetik", "Beauté", "Estetica", "Beauty"],
            ShopFrontKind.Office => ["Büro", "Bureaux", "Uffici", "Offices"],
            ShopFrontKind.Interior => ["Wohnen", "Déco", "Arredamento", "Home Decor"],
            _ => ["", "", "", ""],
        };
        return w[l];
    }

    /// <summary>
    /// A trade's second word (#2715), for a shop near another of its trade; none for what is always called the same (a post office,
    /// a village's one shop).
    /// </summary>
    private static string[] Second(ShopFrontKind k) => k switch
    {
        ShopFrontKind.Bakery => ["Konditorei", "Pâtisserie", "Pasticceria", "Pastries"],
        ShopFrontKind.Butcher => ["Fleisch Wurst", "Charcuterie", "Salumeria", "Meats"],
        ShopFrontKind.Grocery => ["Quartierladen", "Primeurs", "Frutta Verdura", "Fresh Market"],
        ShopFrontKind.Kiosk => ["Tabak Presse", "Tabac Journaux", "Tabacchi", "Convenience"],
        ShopFrontKind.Drugstore => ["Parfümerie", "Parfumerie", "Profumeria", "Cosmetics"],
        ShopFrontKind.Optician => ["Brillen", "Lunettes", "Occhiali", "Eyewear"],
        ShopFrontKind.Hairdresser => ["Haarstudio", "Salon de coiffure", "Acconciature", "Barber"],
        ShopFrontKind.Florist => ["Blumenladen", "Fleurs", "Fioreria", "Florist"],
        ShopFrontKind.Boutique => ["Bekleidung", "Prêt-à-porter", "Abbigliamento", "Clothing"],
        ShopFrontKind.Shoes => ["Schuhhaus", "Cordonnerie", "Calzature", "Footwear"],
        ShopFrontKind.Books => ["Papeterie", "Papeterie", "Cartoleria", "Stationery"],
        ShopFrontKind.Jeweller => ["Goldschmied", "Horlogerie", "Orologeria", "Watches"],
        ShopFrontKind.Electronics => ["Handy Computer", "Téléphonie", "Telefonia", "Phones"],
        ShopFrontKind.Sport => ["Sportartikel", "Articles de sport", "Articoli sportivi", "Sporting Goods"],
        ShopFrontKind.Bicycle => ["Fahrräder", "Vélos", "Biciclette", "Cycle Shop"],
        ShopFrontKind.Souvenir => ["Geschenke", "Cadeaux", "Regali", "Keepsakes"],
        ShopFrontKind.Hardware => ["Haushalt", "Bricolage", "Casalinghi", "Tools"],
        ShopFrontKind.Travel => ["Reisebüro", "Agence de voyages", "Agenzia viaggi", "Travel Agency"],
        ShopFrontKind.Laundry => ["Textilpflege", "Nettoyage à sec", "Tintoria", "Laundry"],
        ShopFrontKind.Deli => ["Käse Wein", "Fromagerie", "Formaggi Vini", "Cheese Wine"],
        ShopFrontKind.Toys => ["Spiele", "Jeux", "Giochi", "Games"],
        ShopFrontKind.Vacant => ["Ladenlokal frei", "Local à louer", "Locale sfitto", "Space for Rent"],
        ShopFrontKind.SportRental => ["Skiverleih", "Location de skis", "Noleggio sci", "Ski Rental"],
        ShopFrontKind.Beauty => ["Nagelstudio", "Onglerie", "Centro estetico", "Nails"],
        ShopFrontKind.Office => ["Praxis", "Cabinet", "Studio", "Practice"],
        ShopFrontKind.Interior => ["Möbel", "Meubles", "Mobili", "Furniture"],
        ShopFrontKind.Pharmacy => ["Apotheke Drogerie", "Pharmacie Droguerie", "Farmacia Drogheria", "Dispensary"],
        ShopFrontKind.Bank => ["Sparkasse", "Caisse d'épargne", "Cassa di risparmio", "Savings Bank"],
        _ => [],
    };

    /// <summary>Further words of the trades that stand thickest in a street (#2715): offices above all, each its profession.</summary>
    private static string[][] More(ShopFrontKind k) => k switch
    {
        ShopFrontKind.Office =>
        [
            ["Treuhand", "Fiduciaire", "Fiduciaria", "Accountants"], ["Versicherungen", "Assurances", "Assicurazioni", "Insurance"],
            ["Architekten", "Architectes", "Architetti", "Architects"], ["Zahnarzt", "Dentiste", "Dentista", "Dentist"],
            ["Physiotherapie", "Physiothérapie", "Fisioterapia", "Physiotherapy"], ["Anwälte", "Avocats", "Avvocati", "Law Office"],
            ["Immobilien", "Immobilier", "Immobiliare", "Real Estate"],
        ],
        ShopFrontKind.Bakery => [["Backstube", "Pains et gâteaux", "Forno", "Bread and Cakes"]],
        ShopFrontKind.Boutique => [["Damenmode", "Boutique", "Boutique", "Apparel"], ["Herrenmode", "Tailleur", "Sartoria", "Tailor"]],
        ShopFrontKind.Hairdresser => [["Damen Herren", "Barbier", "Barbiere", "Hairdresser"]],
        ShopFrontKind.Kiosk => [["Zeitungen", "Presse", "Giornali", "Newsstand"]],
        ShopFrontKind.Grocery => [["Früchte Gemüse", "Fruits et légumes", "Ortofrutta", "Produce"]],
        ShopFrontKind.Shoes => [["Schuhmode", "Souliers", "Pelletteria", "Shoe Store"]],
        ShopFrontKind.Jeweller => [["Juwelier", "Joaillerie", "Orafo", "Jewellery"]],
        _ => [],
    };

    /// <summary>How many words a trade has.</summary>
    public static int Variants(ShopFrontKind k) => Second(k).Length == 0 ? 1 : 2 + More(k).Length;

    /// <summary>Every word a front can show, for the sign atlas: each kind's in each language, villages' too.</summary>
    public static IEnumerable<string> AllWords()
    {
        var seen = new HashSet<string>();
        foreach (var k in Enum.GetValues<ShopFrontKind>())
            foreach (var r in Enum.GetValues<StreetLanguage>())
                for (int v = 0; v < Variants(k); v++)
                {
                    var w = Word(k, r, v);
                    if (w.Length > 0 && seen.Add(w)) yield return w;
                }
    }

    /// <summary>
    /// A front's fascia paint and its letters' colour: a kind's usual colours, generic (a grocery's orange, a village shop's red
    /// and yellow, a pharmacy's green, a post's yellow), never a chain's logo.
    /// </summary>
    public static (Color Fascia, Color Ink) Colors(ShopFrontKind k) => k switch
    {
        ShopFrontKind.Bakery => (new(0.42f, 0.24f, 0.12f), new(0.98f, 0.90f, 0.70f)),
        ShopFrontKind.Butcher => (new(0.50f, 0.08f, 0.08f), new(0.98f, 0.96f, 0.92f)),
        ShopFrontKind.VillageShop => (new(0.78f, 0.10f, 0.10f), new(1.00f, 0.84f, 0.10f)),
        ShopFrontKind.Grocery => (new(0.95f, 0.45f, 0.06f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Kiosk => (new(0.90f, 0.62f, 0.10f), new(0.12f, 0.10f, 0.08f)),
        ShopFrontKind.Pharmacy => (new(0.06f, 0.48f, 0.22f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Drugstore => (new(0.10f, 0.42f, 0.50f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Optician => (new(0.14f, 0.16f, 0.20f), new(0.85f, 0.90f, 0.96f)),
        ShopFrontKind.Hairdresser => (new(0.12f, 0.12f, 0.12f), new(0.96f, 0.86f, 0.62f)),
        ShopFrontKind.Florist => (new(0.20f, 0.40f, 0.20f), new(0.98f, 0.90f, 0.94f)),
        ShopFrontKind.Bank => (new(0.10f, 0.20f, 0.36f), new(0.98f, 0.84f, 0.38f)),
        ShopFrontKind.Post => (new(1.00f, 0.80f, 0.00f), new(0.08f, 0.08f, 0.08f)),
        ShopFrontKind.Boutique => (new(0.86f, 0.84f, 0.80f), new(0.12f, 0.12f, 0.14f)),
        ShopFrontKind.Shoes => (new(0.30f, 0.20f, 0.16f), new(0.96f, 0.90f, 0.80f)),
        ShopFrontKind.Books => (new(0.14f, 0.24f, 0.18f), new(0.96f, 0.92f, 0.78f)),
        ShopFrontKind.Jeweller => (new(0.10f, 0.10f, 0.12f), new(0.90f, 0.76f, 0.40f)),
        ShopFrontKind.Electronics => (new(0.08f, 0.30f, 0.50f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Sport or ShopFrontKind.SportRental => (new(0.10f, 0.30f, 0.62f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Bicycle => (new(0.20f, 0.44f, 0.20f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Souvenir => (new(0.70f, 0.10f, 0.12f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Hardware => (new(0.80f, 0.36f, 0.08f), new(1.00f, 1.00f, 1.00f)),
        ShopFrontKind.Travel => (new(0.10f, 0.42f, 0.62f), new(1.00f, 0.96f, 0.80f)),
        ShopFrontKind.Laundry => (new(0.70f, 0.82f, 0.90f), new(0.10f, 0.20f, 0.36f)),
        ShopFrontKind.Deli => (new(0.30f, 0.12f, 0.18f), new(0.94f, 0.84f, 0.60f)),
        ShopFrontKind.Toys => (new(0.96f, 0.80f, 0.20f), new(0.70f, 0.10f, 0.12f)),
        ShopFrontKind.Vacant => (new(0.84f, 0.82f, 0.78f), new(0.70f, 0.10f, 0.10f)),
        ShopFrontKind.Beauty => (new(0.86f, 0.70f, 0.74f), new(0.30f, 0.10f, 0.18f)),
        ShopFrontKind.Office => (new(0.46f, 0.49f, 0.52f), new(0.96f, 0.97f, 0.98f)),
        ShopFrontKind.Interior => (new(0.40f, 0.38f, 0.34f), new(0.96f, 0.94f, 0.90f)),
        _ => (new(0.20f, 0.20f, 0.22f), new(0.96f, 0.96f, 0.96f)),
    };

    /// <summary>The kinds with a striped awning over their glass (a market stall's look): food, flowers, a village shop.</summary>
    public static bool HasAwning(ShopFrontKind k, string seed) => k switch
    {
        ShopFrontKind.Bakery or ShopFrontKind.Butcher or ShopFrontKind.Grocery or ShopFrontKind.Florist or ShopFrontKind.Deli
            or ShopFrontKind.Souvenir or ShopFrontKind.VillageShop => Fnv.Unit(seed + "|awning") < 0.7,
        ShopFrontKind.Boutique or ShopFrontKind.Shoes or ShopFrontKind.Kiosk or ShopFrontKind.Books or ShopFrontKind.SportRental
            => Fnv.Unit(seed + "|awning") < 0.3,
        _ => false,
    };

    /// <summary>What stands on the sidewalk in front: crates of fruit, buckets of flowers, a newspaper stand, souvenirs, skis.</summary>
    public enum Goods : byte { None, FruitCrates, Flowers, Newspapers, Postcards, Rack }

    public static Goods GoodsOf(ShopFrontKind k, string seed)
    {
        double r = Fnv.Unit(seed + "|goods");
        return k switch
        {
            ShopFrontKind.Grocery or ShopFrontKind.VillageShop when r < 0.6 => Goods.FruitCrates,
            ShopFrontKind.Florist when r < 0.85 => Goods.Flowers,
            ShopFrontKind.Kiosk or ShopFrontKind.Books when r < 0.7 => Goods.Newspapers,
            ShopFrontKind.Souvenir when r < 0.7 => Goods.Postcards,
            ShopFrontKind.SportRental or ShopFrontKind.Bicycle or ShopFrontKind.Boutique when r < 0.4 => Goods.Rack,
            _ => Goods.None,
        };
    }

    // ---- the list ----------------------------------------------------------------------------------------------------------

    private sealed class Index
    {
        public readonly List<StreetShopRecord> Rows;
        /// <summary>Each row's place on the Earth.</summary>
        public readonly GlobalPos[] Places;
        /// <summary>The rows by the flat world's tile under them (<see cref="GlobalPos.Tile"/>).</summary>
        public readonly Dictionary<TileId, int[]> ByTile;
        /// <summary>The rows by the Earth leaf holding them.</summary>
        public readonly Dictionary<CubeKey, int[]> ByLeaf;

        public Index(List<StreetShopRecord> rows)
        {
            Rows = rows;
            Places = rows.Select(r => GlobalPos.FromEcef(r.Geo.ToEcef())).ToArray();
            ByTile = Enumerable.Range(0, rows.Count).GroupBy(i => Places[i].Tile).ToDictionary(g => g.Key, g => g.ToArray());
            ByLeaf = Enumerable.Range(0, rows.Count)
                .GroupBy(i => CubeKey.FromLatLon(rows[i].Geo.Lat, rows[i].Geo.Lon, CelestialBody.EarthLeafLevel))
                .ToDictionary(g => g.Key, g => g.ToArray());
        }
    }

    private static Index Load()
    {
        try
        {
            using var s = typeof(StreetShops).Assembly.GetManifestResourceStream(ResourceName);
            // only the game's assembly embeds the list: the unit tests compile this file without it (no GD there: no engine)
            if (s == null) return new Index(new List<StreetShopRecord>());
            return new Index(StreetShopFormat.Read(s));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[shops] {ResourceName}: {e.Message}");
            return new Index(new List<StreetShopRecord>());
        }
    }
}
