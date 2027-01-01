using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// Entertainment venues (#1232): the bowling centres, cinemas, arcades, restaurants, cafés and bars
/// OpenStreetMap knows, from <c>venues.tsv.gz</c> (written by <c>TerrainPreprocessor --venues</c>,
/// embedded in the game assembly), and which solid each one is in.
///
/// <para>
/// Like <see cref="Castles"/> and <see cref="Landmarks"/>, a solid is a venue only when its real
/// footprint (<see cref="Building.Covers"/>) holds the venue's point, so the answer is unique and a
/// pure function of the tile: server and clients agree without a byte sent. The list is in the
/// assembly, so it is there before the first tile is planned and never arrives late. Rules, numbers
/// and how to regenerate: <c>docs/notes/terrain/entertainment-venues.md</c>.
/// </para>
/// </summary>
public static class Venues
{
    /// <summary>The embedded list's resource name (<c>UnitSportSwitzerland.csproj</c>).</summary>
    public const string ResourceName = "venues.tsv.gz";

    /// <summary>
    /// How far outside a tile a point may lie for that tile to look at it: a solid belongs to the tile
    /// holding its centre, and a mall's footprint can reach well into the next one.
    /// </summary>
    public const float Reach = 300f;

    private static readonly Lazy<Index> Loaded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Every venue, sorted by E then N: a world's own (<see cref="Override"/>: a test world's boulevard) when it has them,
    /// else the embedded list. Empty if the resource is missing or unreadable.
    /// </summary>
    public static IReadOnlyList<VenueRecord> List => Current.Rows;

    /// <summary>
    /// Replaces the embedded list (the checks' hand-made venues); null restores it. Set before the
    /// tiles it should apply to are read: <see cref="BuildingTypes.For"/> caches per tile object.
    /// </summary>
    public static IReadOnlyList<VenueRecord>? Override
    {
        set => _override = value == null ? null : new Index(value.ToList());
    }
    private static Index? _override;

    private static Index Current => _override ?? _withRegion ?? Loaded.Value;

    /// <summary>
    /// The embedded list and a region's own (#2229: <c>venues.tsv.gz</c> beside a region's leaves, every row by latitude and
    /// longitude), appended after the embedded rows so their indices stay. Matched on the leaves only (<see cref="Contained"/>).
    /// Set before the region's tiles are read, on every peer alike; null drops it.
    /// </summary>
    public static IReadOnlyList<VenueRecord>? Region
    {
        set => _withRegion = value is not { Count: > 0 } ? null : new Index(Loaded.Value.Rows.Concat(value.Where(r => r.Geo != null)).ToList());
    }
    private static Index? _withRegion;

    public static VenueRecord At(int venue) => Current.Rows[venue];

    /// <summary>
    /// Which venue wins a building that holds several (a mall with a cinema and five restaurants): the
    /// one that needs the building most. The big halls first, then the places with a room of their own.
    /// </summary>
    public static int Rank(VenueType kind) => kind switch
    {
        VenueType.Bowling => 10,
        VenueType.Cinema => 9,
        VenueType.Arcade => 8,
        VenueType.Nightclub => 7,
        VenueType.Pub => 6,
        VenueType.Bar => 5,
        VenueType.Restaurant => 4,
        VenueType.Biergarten => 3,
        VenueType.Cafe => 2,
        VenueType.FastFood => 1,
        _ => 0,
    };

    /// <summary>A venue that is a hall of its own (lanes, screens, rows of machines), not a room on a ground floor.</summary>
    public static bool IsHall(VenueType kind) => kind is VenueType.Bowling or VenueType.Cinema or VenueType.Arcade;

    /// <summary>
    /// Whether a hall venue takes its whole solid (#1235): a building up to <see cref="HallMaxHeight"/>
    /// that is nothing else, which loses its window grid outside (a blind hall with a glazed entrance,
    /// #1250) and plans as one box inside. A taller one, or a block of flats, keeps its facade above the
    /// ground floor (whose windows go) and the venue plans into its bottom storeys. Shared by the facade
    /// and the planner.
    /// </summary>
    public static bool Planned(VenueType t) => t is VenueType.Bowling or VenueType.Cinema or VenueType.Arcade;

    public static bool WholeBuilding(Building b) =>
        b.MaxY - b.MinY <= HallMaxHeight && b.Kind is not (BuildingKind.House or BuildingKind.Apartment);

    /// <summary>The tallest building a hall venue takes whole, m (#1250: a cinema or bowling centre of 15-20 m is still a box).</summary>
    public const float HallMaxHeight = 20f;

    /// <summary>The hall venue a solid is, if it is one, whatever the planner then made of it: the facade's and the door's question.</summary>
    public static VenueType HallOf(BuildingTypeMap map, int index) =>
        map.VenueOf(index) is int v and >= 0 && IsHall(At(v).Type) ? At(v).Type : VenueType.None;

    /// <summary>A place to eat or drink.</summary>
    public static bool IsDining(VenueType kind) => kind is VenueType.Restaurant or VenueType.Cafe or VenueType.FastFood
        or VenueType.Bar or VenueType.Pub or VenueType.Nightclub or VenueType.Biergarten;

    /// <summary>
    /// For each building of the tile, the index of the venue it is (see <see cref="At"/>), or -1.
    /// Null when the tile holds none. A building holding several takes the highest <see cref="Rank"/>
    /// (then the first in the list); the rest are not shown.
    /// </summary>
    public static int[]? Match(BuildingTile tile) => Match(tile, Contained(tile));

    /// <inheritdoc cref="Match(BuildingTile)"/>
    public static int[]? Match(BuildingTile tile, List<(int Venue, int Building)> contained)
    {
        var index = Current;
        int[]? venue = null;
        foreach (var (v, i) in contained)
        {
            venue ??= Enumerable.Repeat(-1, tile.Buildings.Count).ToArray();
            // Contained is in list order, so on a tie the first venue in the list keeps the building
            if (venue[i] < 0 || Rank(index.Rows[v].Type) > Rank(index.Rows[venue[i]].Type)) venue[i] = v;
        }
        return venue;
    }

    /// <summary>
    /// For each building of the tile, the dining venues (<see cref="IsDining"/>) its solid holds, in list
    /// order, all of them (#1242: each takes a ground-floor room); null when the tile holds none.
    /// </summary>
    public static int[][]? Dining(BuildingTile tile, List<(int Venue, int Building)> contained)
    {
        var index = Current;
        List<int>[]? lists = null;
        foreach (var (v, i) in contained)
        {
            if (!IsDining(index.Rows[v].Type)) continue;
            lists ??= new List<int>[tile.Buildings.Count];
            (lists[i] ??= new List<int>()).Add(v);
        }
        return lists?.Select(x => x?.ToArray() ?? Array.Empty<int>()).ToArray();
    }

    /// <summary>
    /// Every venue whose point a solid of the tile covers, with that solid's index, in list order:
    /// all of them, before a building's several venues are ranked down to one.
    /// </summary>
    public static List<(int Venue, int Building)> Contained(BuildingTile tile)
    {
        var index = Current;
        var id = tile.Id;
        var found = new List<(int, int)>();
        var near = new List<(int Venue, float X, float Z)>();
        // a leaf's stand-in (#2229, #3236): the rows on the leaf and round it, Swiss and a region's alike, in the stand-in's frame
        if (Terrain.Leaves.LeafStandIn.TryLeaf(id, out var leaf))
        {
            foreach (var key in leaf.Neighbours().Prepend(leaf))
            {
                if (!index.ByLeaf.TryGetValue(key, out var cell)) continue;
                foreach (int v in cell)
                {
                    var (x, _, z) = PlaceOf(index.Rows[v]).InTile(id);
                    if (x < -Reach || x > ChunkFormat.TileSizeM + Reach || z < -Reach || z > ChunkFormat.TileSizeM + Reach) continue;
                    near.Add((v, (float)x, (float)z));
                }
            }
            return Within(tile, near, found);
        }
        // the tile and the eight round it, in the tile's own frame (x east, z south; #1443)
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = 1; dz >= -1; dz--)
            {
                var t = id.Neighbour(dx, dz);
                if (!index.ByTile.TryGetValue((t.E, t.N), out var cell)) continue;
                foreach (int v in cell)
                {
                    var r = index.Rows[v];
                    var (x, z) = id.Local(r.E, r.N);
                    if (x < -Reach || x > ChunkFormat.TileSizeM + Reach || z < -Reach || z > ChunkFormat.TileSizeM + Reach) continue;
                    near.Add((v, (float)x, (float)z));
                }
            }
        return Within(tile, near, found);
    }

    /// <summary>Which solid of the tile covers each point near it (in the tile's frame), in list order.</summary>
    internal static List<(int Venue, int Building)> Within(BuildingTile tile, List<(int Venue, float X, float Z)> near, List<(int, int)> found)
    {
        if (near.Count == 0) return found;
        near.Sort((a, b) => a.Venue.CompareTo(b.Venue));

        // each solid's plan bounds, so only the few solids around a point run the triangle test
        int count = tile.Buildings.Count;
        var bounds = new (float X0, float Z0, float X1, float Z1)[count];
        for (int i = 0; i < count; i++)
        {
            var t = tile.Buildings[i].Triangles;
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                x0 = MathF.Min(x0, t[k]); x1 = MathF.Max(x1, t[k]);
                z0 = MathF.Min(z0, t[k + 2]); z1 = MathF.Max(z1, t[k + 2]);
            }
            bounds[i] = (x0, z0, x1, z1);
        }

        foreach (var (v, x, z) in near)
            for (int i = 0; i < count; i++)
            {
                var (x0, z0, x1, z1) = bounds[i];
                if (x < x0 || x > x1 || z < z0 || z > z1) continue;
                if (!tile.Buildings[i].Covers(x, z)) continue;
                found.Add((v, i));
                break;
            }
        return found;
    }

    /// <summary>What the sign says when OSM gives no name.</summary>
    public static string GenericName(VenueType kind, string cuisine = "") => kind switch
    {
        VenueType.Bowling => "Bowling",
        VenueType.Cinema => "Cinema",
        VenueType.Arcade => "Arcade",
        VenueType.Cafe => "Café",
        VenueType.FastFood => cuisine is "kebab" ? "Kebab" : cuisine is "burger" ? "Burger" : cuisine is "pizza" ? "Pizza" : "Take-away",
        VenueType.Bar => "Bar",
        VenueType.Pub => "Pub",
        VenueType.Nightclub => "Club",
        VenueType.Biergarten => "Biergarten",
        _ => cuisine is "pizza" or "italian" ? "Pizzeria" : "Restaurant",
    };

    /// <summary>The name a venue shows: OSM's, else <see cref="GenericName"/>.</summary>
    public static string NameOf(VenueRecord r) => r.Name.Length > 0 ? r.Name : GenericName(r.Type, r.Cuisine);

    // ---- where a venue is (#2403): a cube region's rows carry E = N = 0 and their place in Geo; read them only through these

    /// <summary>The venue on the Earth: its <see cref="VenueRecord.Geo"/> where it has one, else its LV95 E/N.</summary>
    public static Core.GlobalPos PlaceOf(VenueRecord v) =>
        v.Geo is { } g ? Core.GlobalPos.FromEcef(g.ToEcef()) : Core.GlobalPos.FromLv95(v.E, v.N, 0);

    /// <summary>The venue in LV95 notation (a region's row through <see cref="GeoPoint.ToLv95"/>): what teleports and lists take.</summary>
    public static (double E, double N) Lv95Of(VenueRecord v)
    {
        if (v.Geo is not { } g) return (v.E, v.N);
        // worked out once a row: the pots ask for a region's dining rows four times a second
        return Lv95Cache.GetValue(v, _ =>
        {
            var (e, n, _) = g.ToLv95();
            return new System.Runtime.CompilerServices.StrongBox<(double, double)>((e, n));
        }).Value;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VenueRecord,
        System.Runtime.CompilerServices.StrongBox<(double, double)>> Lv95Cache = new();

    /// <summary>The venue in a tile's own frame (x east, z south), an LV95 tile or a leaf's stand-in.</summary>
    public static (double X, double Z) LocalIn(VenueRecord v, TileId tile)
    {
        // a Swiss row on a flat tile stays the plain LV95 difference; on a leaf (#3236) it goes through the Earth
        if (v.Geo == null && !Terrain.Leaves.LeafStandIn.IsStandIn(tile)) return tile.Local(v.E, v.N);
        var (x, _, z) = PlaceOf(v).InTile(tile);
        return (x, z);
    }

    /// <summary>
    /// The tile whose buildings hold the venue: its leaf's stand-in on the Earth's leaves (<paramref name="leaves"/>) and for a
    /// region's row, which has no other; else its LV95 tile.
    /// </summary>
    public static TileId TileOf(VenueRecord v, bool leaves) =>
        leaves || v.Geo != null ? Terrain.Leaves.LeafStandIn.Id(LeafOf(v)) : TileId.FromLv95(v.E, v.N);

    /// <summary>The Earth leaf holding the venue's point.</summary>
    private static CubeKey LeafOf(VenueRecord v) => v.Geo is { } g
        ? CubeKey.FromLatLon(g.Lat, g.Lon, Core.CelestialBody.EarthLeafLevel)
        : CubeKey.FromEcef(PlaceOf(v).Ecef, Core.CelestialBody.EarthLeafLevel);

    private sealed class Index
    {
        public readonly List<VenueRecord> Rows;
        /// <summary>Venue indices by the kilometre tile holding their point (the Swiss rows).</summary>
        public readonly Dictionary<(int E, int N), int[]> ByTile;

        /// <summary>Every row by the Earth leaf holding its point: a region's (#2229) and the Swiss ones (#3236).</summary>
        public readonly Dictionary<CubeKey, int[]> ByLeaf;

        public Index(List<VenueRecord> rows)
        {
            Rows = rows;
            ByTile = Enumerable.Range(0, rows.Count).Where(i => rows[i].Geo == null)
                .GroupBy(i => { var t = TileId.FromLv95(rows[i].E, rows[i].N); return (t.E, t.N); })
                .ToDictionary(g => g.Key, g => g.ToArray());
            ByLeaf = Enumerable.Range(0, rows.Count)
                .GroupBy(i => LeafOf(rows[i]))
                .ToDictionary(g => g.Key, g => g.ToArray());
        }
    }

    private static Index Load()
    {
        // --no-venues: the world without them, to compare pictures and frame times (#3236); server and clients alike
#if GODOT
        if (Core.CmdArgs.Has("--no-venues")) return new Index(new List<VenueRecord>());
#endif
        try
        {
            using var s = typeof(Venues).Assembly.GetManifestResourceStream(ResourceName);
            if (s == null)
            {
                Godot.GD.PushWarning($"[venues] no embedded {ResourceName}: no venue is recognised");
                return new Index(new List<VenueRecord>());
            }
            return new Index(VenueFormat.Read(s));
        }
        catch (Exception e)
        {
            Godot.GD.PushWarning($"[venues] {ResourceName}: {e.Message}");
            return new Index(new List<VenueRecord>());
        }
    }
}
