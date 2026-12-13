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
        public PlaceSampler Places = null!;
    }

    private static readonly ConditionalWeakTable<BuildingTile, TileShops> Cache = new();

    private static TileShops Of(BuildingTile tile) => Cache.GetValue(tile, t => new TileShops { ByBuilding = Match(t), Places = new PlaceSampler(t) });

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
    public static ShopFrontKind FrontOfPlayShop(Loot.ShopType t, Place place, string seed) => t switch
    {
        Loot.ShopType.Grocery => Fnv.Unit(seed + "|grocer") switch { < 0.25 => ShopFrontKind.Bakery, < 0.35 => ShopFrontKind.Butcher, _ => ShopFrontKind.Grocery },
        Loot.ShopType.Kiosk => place == Place.MountainVillage ? ShopFrontKind.Souvenir : ShopFrontKind.Kiosk,
        Loot.ShopType.Pharmacy => Fnv.Unit(seed + "|drug") < 0.3 ? ShopFrontKind.Drugstore : ShopFrontKind.Pharmacy,
        Loot.ShopType.Boutique => ShopFrontKind.Boutique,
        Loot.ShopType.Electronics => ShopFrontKind.Electronics,
        Loot.ShopType.Sport or Loot.ShopType.GunShop => place == Place.MountainVillage ? ShopFrontKind.SportRental : ShopFrontKind.Sport,
        Loot.ShopType.Hardware => ShopFrontKind.Hardware,
        _ => ShopFrontKind.None,
    };

    // ---- the place: a stand-in for #2260's settlement class ------------------------------------------------------------

    /// <summary>
    /// What kind of place a spot is, as far as shops go. A stand-in for street life S1's <c>SettlementClass</c> (#2260, the same
    /// rules over the same windows) until that lands: only <see cref="PlaceAt"/> reads it.
    /// </summary>
    public enum Place : byte { OpenCountry, Hamlet, Village, MountainVillage, Suburb, CityResidential, CityCentre, OldTown }

    /// <summary>The place at a point of the tile (tile-local metres).</summary>
    public static Place PlaceAt(BuildingTile tile, float x, float z) => Of(tile).Places.At(x, z);

    /// <summary>The tile's buildings as weights for the place windows (#2260's sample, computed per query here).</summary>
    private sealed class PlaceSampler
    {
        private readonly (float X, float Z, float Area, float Storeys, int Year, BuildingKind Kind, float Roof)[] _b;
        private readonly Dictionary<(int, int), Place> _cells = new();

        public PlaceSampler(BuildingTile tile)
        {
            _b = new (float, float, float, float, int, BuildingKind, float)[tile.Buildings.Count];
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var b = tile.Buildings[i];
                var t = b.Triangles;
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue, area = 0;
                for (int k = 0; k + 8 < t.Length; k += 9)
                {
                    for (int j = 0; j < 9; j += 3)
                    {
                        x0 = MathF.Min(x0, t[k + j]); x1 = MathF.Max(x1, t[k + j]);
                        z0 = MathF.Min(z0, t[k + j + 2]); z1 = MathF.Max(z1, t[k + j + 2]);
                    }
                    // the roof's plan area: the faces that lie flat enough seen from above, the floor's left out
                    if (!IsRoof(t, k) || MathF.Min(t[k + 1], MathF.Min(t[k + 4], t[k + 7])) < b.MinY + 1.5f) continue;
                    float ax = t[k + 3] - t[k], az = t[k + 5] - t[k + 2], bx = t[k + 6] - t[k], bz = t[k + 8] - t[k + 2];
                    area += MathF.Abs(ax * bz - az * bx) / 2;
                }
                if (x0 > x1) continue;
                float storeys = b.Floors > 0 ? b.Floors : MathF.Max(1f, (b.MaxY - b.MinY) * 0.8f / 3.1f);
                _b[i] = ((x0 + x1) / 2, (z0 + z1) / 2, area, storeys, b.YearBuilt, b.Kind, b.MaxY);
            }
        }

        private static bool IsRoof(float[] t, int k)
        {
            var a = new Vector3(t[k], t[k + 1], t[k + 2]);
            var n = (new Vector3(t[k + 3], t[k + 4], t[k + 5]) - a).Cross(new Vector3(t[k + 6], t[k + 7], t[k + 8]) - a);
            float len = n.Length();
            return len > 1e-6f && MathF.Abs(n.Y / len) >= BuildingTriangles.RoofNormalY;
        }

        /// <summary>The class of the 25 m cell holding the point (#2260's grid), cached per cell.</summary>
        public Place At(float x, float z)
        {
            var key = ((int)MathF.Floor(x / 25f), (int)MathF.Floor(z / 25f));
            lock (_cells)
                if (_cells.TryGetValue(key, out var p)) return p;
            var place = Classify((key.Item1 + 0.5f) * 25f, (key.Item2 + 0.5f) * 25f);
            lock (_cells) _cells[key] = place;
            return place;
        }

        private Place Classify(float cx, float cz)
        {
            const float local = 62.5f, wide = 162.5f;
            float Clip(float half)
            {
                float w = Math.Min(cx + half, (float)ChunkFormat.TileSizeM) - Math.Max(cx - half, 0);
                float h = Math.Min(cz + half, (float)ChunkFormat.TileSizeM) - Math.Max(cz - half, 0);
                return Math.Max(1f, w * h);
            }
            float roofLocal = 0, roofWide = 0, storeyArea = 0, known = 0, old = 0, work = 0, house = 0, farm = 0, alt = 0, used = 0;
            int count = 0;
            foreach (var (x, z, area, storeys, year, kind, roof) in _b)
            {
                if (area <= 0) continue;
                float dx = Math.Abs(x - cx), dz = Math.Abs(z - cz);
                if (dx <= local && dz <= local) roofLocal += area;
                if (dx > wide || dz > wide) continue;
                roofWide += area;
                count++;
                if (kind is BuildingKind.Annex or BuildingKind.Garage || area < 25) continue;
                used += area;
                storeyArea += storeys * area;
                alt += roof * area;
                if (year > 0) { known += area; if (year < 1920) old += area; }
                if (kind is BuildingKind.Commercial or BuildingKind.Civic or BuildingKind.Industrial) work += area;
                else if (kind == BuildingKind.House) house += area;
                else if (kind == BuildingKind.Agricultural) farm += area;
            }
            float coverLocal = roofLocal / Clip(local), coverWide = roofWide / Clip(wide);
            float meanStoreys = used > 0 ? storeyArea / used : 0, oldShare = known > 0 ? old / known : 0;
            float workShare = used > 0 ? work / used : 0, houseShare = used > 0 ? house / used : 0, farmShare = used > 0 ? farm / used : 0;
            float altitude = used > 0 ? alt / used : 0;
            if (count < 4 || coverWide < 0.01f && coverLocal < 0.03f || roofLocal < 1) return Place.OpenCountry;
            bool high = altitude >= 1000f;
            if (count < 14 && coverLocal < 0.12f) return Place.Hamlet;
            bool dense = coverWide >= 0.24f || coverLocal >= 0.32f;
            if (meanStoreys >= 3.4f && dense) return oldShare >= 0.4f && coverLocal >= 0.3f ? Place.OldTown : Place.CityCentre;
            if (oldShare >= 0.55f && meanStoreys >= 2.8f && coverLocal >= 0.35f && !high) return Place.OldTown;
            if (workShare >= 0.4f && meanStoreys >= 3f && coverWide >= 0.18f) return Place.CityCentre;
            if (meanStoreys >= 2.9f && coverWide >= 0.12f && houseShare < 0.6f) return Place.CityResidential;
            bool villageLike = farmShare >= 0.1f || oldShare >= 0.35f || count < 40;
            if (!villageLike && !high) return Place.Suburb;
            return high ? Place.MountainVillage : Place.Village;
        }
    }

    // ---- which buildings have shops on the ground floor ------------------------------------------------------------------

    /// <summary>The street in front of a door: how far its centreline is, m, and its class (null: none within reach).</summary>
    public readonly record struct Street(float Distance, RoadClass Class);

    /// <summary>A main street: a through road a town's shops line.</summary>
    public static bool IsMain(RoadClass c) => c is RoadClass.Major or RoadClass.Road or RoadClass.Square;

    /// <summary>How near its street's centreline a front door stands to face it, m: a 4 m sidewalk and half a wide street.</summary>
    public const float FacingM = 14f;

    /// <summary>
    /// The share of street-facing blocks of flats whose ground floor is shops, by place and street (#2261): nearly every one
    /// in an old town or a centre, some on a residential quarter's main street, a few elsewhere.
    /// </summary>
    public static float ShopShare(Place place, bool main) => place switch
    {
        Place.OldTown => main ? 0.95f : 0.8f,
        Place.CityCentre => main ? 0.9f : 0.6f,
        Place.CityResidential => main ? 0.45f : 0.08f,
        Place.Suburb => main ? 0.2f : 0f,
        Place.Village or Place.MountainVillage => main ? 0.3f : 0.05f,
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
        if (place is Place.OpenCountry or Place.Hamlet) return Why == null ? false : Tell(key, $"flats, {place}: no shops", false);
        if (HeldBy(tile, index).Any(h => h.Kind != ShopFrontKind.None)) return Why == null ? true : Tell(key, $"flats, {place}: holds a mapped shop", true);
        if (street is not { } s) return Why == null ? false : Tell(key, $"flats, {place}: no street within 40 m of the door", false);
        if (s.Distance > FacingM || s.Class is RoadClass.Track or RoadClass.Path or RoadClass.Link)
            return Why == null ? false : Tell(key, $"flats, {place}: street {s.Class} {s.Distance:F1} m from the door (over {FacingM} m or not a street)", false);
        float share = ShopShare(place, IsMain(s.Class)), roll = (float)Fnv.Unit(key + "|groundshops");
        return Why == null ? roll < share : Tell(key, $"flats, {place}, {s.Class} {s.Distance:F1} m: share {share:F2}, roll {roll:F2}", roll < share);
    }

    /// <summary>Why each building's ground floor got shops or not, by footprint key, while the survey asks (<c>--why</c>); null otherwise.</summary>
    internal static System.Collections.Concurrent.ConcurrentDictionary<string, string>? Why;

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
        if (place is Place.OpenCountry) return false;
        bool held = HeldBy(tile, index).Any(h => h.Kind != ShopFrontKind.None);
        if (!held && (!shopOrBank || place == Place.Hamlet)) return false;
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
    public static IReadOnlyList<(ShopFrontKind Kind, int Weight)> MixFor(Place place) => place switch
    {
        Place.OldTown or Place.CityCentre => TownMix,
        Place.MountainVillage => MountainMix,
        Place.Village or Place.Hamlet => VillageMix,
        _ => QuarterMix,
    };

    /// <summary>An unmapped unit's kind, drawn from its place's mix by <paramref name="seed"/> (its door's key).</summary>
    public static ShopFrontKind Draw(Place place, string seed)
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

    /// <summary>
    /// What each of a building's shop doors shows, in the order given: the mapped shops first, each to the free door nearest
    /// its point, then a draw from the place's mix for the rest. A village's units never repeat a kind the building already
    /// shows when another is left to draw (one bakery, one post).
    /// </summary>
    public static ShopFrontKind[] Assign(BuildingTile tile, int index, IReadOnlyList<Vector2> doors, IReadOnlyList<string> seeds)
    {
        var kinds = new ShopFrontKind[doors.Count];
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
        }
        for (int i = 0; i < doors.Count; i++)
        {
            if (kinds[i] != ShopFrontKind.None) continue;
            var place = PlaceAt(tile, doors[i].X, doors[i].Y);
            var k = Draw(place, seeds[i]);
            for (int tries = 1; tries < 4 && k != ShopFrontKind.Vacant && kinds.Contains(k); tries++) k = Draw(place, seeds[i] + "|" + tries);
            kinds[i] = k;
        }
        for (int i = 0; i < doors.Count; i++) kinds[i] = Localise(kinds[i], PlaceAt(tile, doors[i].X, doors[i].Y));
        return kinds;
    }

    /// <summary>A kind as its place shows it: a village's grocery is its Dorfladen.</summary>
    public static ShopFrontKind Localise(ShopFrontKind k, Place place) =>
        k == ShopFrontKind.Grocery && place is Place.Village or Place.MountainVillage or Place.Hamlet ? ShopFrontKind.VillageShop : k;

    // ---- how a front looks -----------------------------------------------------------------------------------------------

    /// <summary>The language a front speaks.</summary>
    public enum Language : byte { German, French, Italian }

    /// <summary>
    /// The language region of an LV95 point, the rule the venues' radio uses (<c>VenueMusic.RegionOf</c>): Romandie west of about
    /// E 2'570'000, Ticino and the Italian valleys south of N 1'170'000 east of E 2'680'000, German elsewhere.
    /// </summary>
    public static Language LanguageOf(double e, double n) =>
        e < 2_570_000 ? Language.French : n < 1_170_000 && e > 2_680_000 ? Language.Italian : Language.German;

    /// <summary>The word over a front, in the region's language (<see cref="LanguageOf"/>): generic, never a brand.</summary>
    public static string Word(ShopFrontKind k, Language language)
    {
        int l = (int)language;
        string[] w = k switch
        {
            ShopFrontKind.Bakery => ["Bäckerei", "Boulangerie", "Panetteria"],
            ShopFrontKind.Butcher => ["Metzgerei", "Boucherie", "Macelleria"],
            ShopFrontKind.VillageShop => ["Dorfladen", "Épicerie", "Alimentari"],
            ShopFrontKind.Grocery => ["Lebensmittel", "Alimentation", "Alimentari"],
            ShopFrontKind.Kiosk => ["Kiosk", "Kiosque", "Chiosco"],
            ShopFrontKind.Pharmacy => ["Apotheke", "Pharmacie", "Farmacia"],
            ShopFrontKind.Drugstore => ["Drogerie", "Droguerie", "Drogheria"],
            ShopFrontKind.Optician => ["Optik", "Opticien", "Ottica"],
            ShopFrontKind.Hairdresser => ["Coiffeur", "Coiffure", "Parrucchiere"],
            ShopFrontKind.Florist => ["Blumen", "Fleuriste", "Fiori"],
            ShopFrontKind.Bank => ["Bank", "Banque", "Banca"],
            ShopFrontKind.Post => ["Post", "Poste", "Posta"],
            ShopFrontKind.Boutique => ["Mode", "Mode", "Moda"],
            ShopFrontKind.Shoes => ["Schuhe", "Chaussures", "Scarpe"],
            ShopFrontKind.Books => ["Bücher", "Librairie", "Libreria"],
            ShopFrontKind.Jeweller => ["Uhren Schmuck", "Bijouterie", "Gioielleria"],
            ShopFrontKind.Electronics => ["Elektro", "Électronique", "Elettronica"],
            ShopFrontKind.Sport => ["Sport", "Sport", "Sport"],
            ShopFrontKind.Bicycle => ["Velo", "Cycles", "Bici"],
            ShopFrontKind.Souvenir => ["Souvenirs", "Souvenirs", "Souvenir"],
            ShopFrontKind.Hardware => ["Eisenwaren", "Quincaillerie", "Ferramenta"],
            ShopFrontKind.Travel => ["Reisen", "Voyages", "Viaggi"],
            ShopFrontKind.Laundry => ["Reinigung", "Pressing", "Lavanderia"],
            ShopFrontKind.Deli => ["Feinkost", "Épicerie fine", "Gastronomia"],
            ShopFrontKind.Toys => ["Spielwaren", "Jouets", "Giocattoli"],
            ShopFrontKind.Vacant => ["Zu vermieten", "À louer", "Affittasi"],
            ShopFrontKind.SportRental => ["Sport Verleih", "Location Sport", "Noleggio Sport"],
            ShopFrontKind.Beauty => ["Kosmetik", "Beauté", "Estetica"],
            ShopFrontKind.Interior => ["Wohnen", "Déco", "Arredamento"],
            _ => ["", "", ""],
        };
        return w[l];
    }

    /// <summary>Every word a front can show, for the sign atlas: each kind in each language, villages' too.</summary>
    public static IEnumerable<string> AllWords()
    {
        var seen = new HashSet<string>();
        foreach (var k in Enum.GetValues<ShopFrontKind>())
            foreach (var r in Enum.GetValues<Language>())
            {
                var w = Word(k, r);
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
            if (s == null)
            {
                GD.PushWarning($"[shops] no embedded {ResourceName}: no mapped shop is recognised");
                return new Index(new List<StreetShopRecord>());
            }
            return new Index(StreetShopFormat.Read(s));
        }
        catch (Exception e)
        {
            GD.PushWarning($"[shops] {ResourceName}: {e.Message}");
            return new Index(new List<StreetShopRecord>());
        }
    }
}
