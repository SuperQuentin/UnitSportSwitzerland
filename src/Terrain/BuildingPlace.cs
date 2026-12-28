using System.Runtime.CompilerServices;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Terrain;

/// <summary>
/// Where a building stands in Switzerland, whatever tile carries it (#2697): its footprint's centre in LV95, the LHN95
/// altitude of its foot, the 1 km LV95 tile that centre lies in (its home), and the canton and Engadin of that home.
/// An LV95 tile's buildings are in its own frame (x east and z south of its north-west corner, y the altitude); a leaf's
/// stand-in tile (<see cref="LeafStandIn"/>) holds them in the leaf's anchor frame, shifted by <see cref="LeafStandIn.Offset"/>,
/// under a name no LV95 tile has, so nothing keyed by the tile's id can say where they are. Every rule that asks where a
/// building is (its regional look, its canton's colours, the mountain altitudes) reads it here, so a building is dressed
/// the same in the flat world and on the Earth, in whichever leaf it falls.
/// </summary>
public static class BuildingPlace
{
    /// <summary>
    /// One building's place: LV95 east and north (m), LHN95 altitude of its foot (m), its home tile, and the seed of its
    /// regional choices (timber or stone, render colour) from its Earth id (<see cref="BuildingId"/>): the same in any frame.
    /// </summary>
    public readonly record struct Place(double E, double N, float Altitude, TileId Home, uint Seed);

    private sealed class Entry(Place[] places, Dictionary<Building, int> index, int[] leaders)
    {
        public readonly Place[] Places = places;
        public readonly Dictionary<Building, int> Index = index;
        public readonly int[] Leaders = leaders;
    }

    private static readonly ConditionalWeakTable<BuildingTile, Entry> Cache = new();

    private static readonly Lazy<Map.CountryData?> Country = new(() =>
    {
        try { return Map.CountryData.LoadEmbedded(); }
        catch (Exception) { return null; }
    });

    /// <summary>The place of a tile's building (by its index), computed once per tile.</summary>
    public static Place Of(BuildingTile tile, int index) => Cache.GetValue(tile, Compute).Places[index];

    /// <summary>The place of a building of the tile (found by reference; a building not in it is placed on its own).</summary>
    public static Place Of(BuildingTile tile, Building b)
    {
        var all = Cache.GetValue(tile, Compute);
        return all.Index.TryGetValue(b, out int i) ? all.Places[i] : Locate(tile.Id, b);
    }

    /// <summary>The canton of the building's home tile ("" off the Swiss grid, on another rules profile or with no country data).</summary>
    public static string Canton(BuildingTile tile, int index) =>
        tile.Profile != RulesProfileId.Switzerland ? "" : CantonNear(Of(tile, index), tile.Buildings[index].Egid != 0);

    /// <summary>
    /// How far a registered building looks for a canton when its own kilometre has none (m): the canton grid knows a
    /// kilometre by its centre, so a border or shore village's kilometre can fall outside (a lake's, France's) while its
    /// houses are Swiss.
    /// </summary>
    public const float BorderReach = 300f;

    private static readonly (float E, float N)[] Around = Directions();

    private static (float, float)[] Directions()
    {
        var list = new List<(float, float)>();
        for (float d = 100f; d <= BorderReach; d += 100f)
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                list.Add(((float)(d * Math.Cos(a)), (float)(d * Math.Sin(a))));
            }
        return list.ToArray();
    }

    /// <summary>
    /// The canton of a place: its home kilometre's, or, for a building in the federal register (an EGID: never a French
    /// one), the nearest within <see cref="BorderReach"/> where the grid misses its kilometre (#2697).
    /// </summary>
    private static string CantonNear(Place place, bool registered)
    {
        if (Country.Value is not { } country) return "";
        var (e, n, _, home, _) = place;
        if (country.CantonAt(home) is { } own) return own.Code;
        if (!registered) return "";
        foreach (var (de, dn) in Around)
            if (country.CantonAt(Home(e + de, n + dn)) is { } near) return near.Code;
        return "";
    }

    /// <summary>
    /// The canton of a whole tile ("" as <see cref="Canton"/>): an LV95 tile's own; a leaf's stand-in's, the canton most of
    /// its buildings are in, or that of the LV95 tile its leaf's middle lies in (a lake's or a border's middle has none).
    /// For what is the tile's, not one building's (street sign plates).
    /// </summary>
    public static string TileCanton(BuildingTile tile)
    {
        if (tile.Profile != RulesProfileId.Switzerland) return "";
        if (!LeafStandIn.TryLeaf(tile.Id, out var leaf)) return Country.Value?.CantonAt(tile.Id)?.Code ?? "";
        var counts = new Dictionary<string, int>();
        for (int i = 0; i < tile.Buildings.Count; i++)
            if (Canton(tile, i) is { Length: > 0 } c) counts[c] = counts.GetValueOrDefault(c) + 1;
        if (counts.Count > 0) return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).First().Key;
        var (me, mn, _) = SwissGeodesy.FromEcef(leaf.Anchor.ToEcef(0, 0, 0));
        return Country.Value?.CantonAt(Home(me, mn))?.Code ?? "";
    }

    /// <summary>
    /// The solid whose seed and settlement class the building wears (#3161): itself, or the largest of the touching wings
    /// of its EGID (<see cref="Leaders"/>).
    /// </summary>
    public static Building LeaderOf(BuildingTile tile, Building b)
    {
        var all = Cache.GetValue(tile, Compute);
        return all.Index.TryGetValue(b, out int i) ? tile.Buildings[all.Leaders[i]] : b;
    }

    /// <summary><c>--no-wings</c>: every solid its own seed and place, as before #3161; read on first use (the unit tests set it).</summary>
    private static bool? _wingsOff;
#if GODOT
    public static bool WingsOff { get => _wingsOff ??= Core.CmdArgs.Has("--no-wings"); set => _wingsOff = value; }
#else
    public static bool WingsOff { get => _wingsOff ?? false; set => _wingsOff = value; }
#endif

    /// <summary>How close two solids of one EGID stand to count as wings of one building (m, plan view).</summary>
    public const float WingGapM = 1f;

    /// <summary>
    /// The leader of each solid (#3161): swissBUILDINGS3D can cut one building into several solids that all carry its EGID
    /// (a block in two wings, a tower over its podium), each seeded from its own place, so the wings of one facade drew
    /// different renders. Solids sharing a nonzero EGID that touch or stand within <see cref="WingGapM"/> of each other, and
    /// whose records agree in era (<see cref="SameEra"/>), are one group; each takes the seed and the settlement class of
    /// its group's largest solid (footprint area to the square metre, then the place to the decimetre: the same whatever
    /// order the tile's solids come in). Kind, storeys and estate stay each solid's own (#3105): a garage stays a garage.
    /// A building whose wings fall in two tiles is left as it is (9 of B4's 87,465 EGIDs).
    /// </summary>
    internal static int[] Leaders(BuildingTile tile, Place[] places)
    {
        var list = tile.Buildings;
        var leaders = new int[list.Count];
        for (int i = 0; i < leaders.Length; i++) leaders[i] = i;
        if (WingsOff) return leaders;
        Dictionary<uint, List<int>>? byEgid = null;
        var seen = new Dictionary<uint, int>();
        for (int i = 0; i < list.Count; i++)
        {
            uint egid = list[i].Egid;
            if (egid == 0) continue;
            if (!seen.TryGetValue(egid, out int first)) { seen[egid] = i; continue; }
            byEgid ??= new Dictionary<uint, List<int>>();
            if (!byEgid.TryGetValue(egid, out var group)) byEgid[egid] = group = new List<int> { first };
            group.Add(i);
        }
        if (byEgid == null) return leaders;
        foreach (var group in byEgid.Values)
        {
            // largest first, then by place: the order the tile's solids were loaded in plays no part
            group.Sort((a, b) =>
            {
                int c = Rank(list[b]).CompareTo(Rank(list[a]));
                if (c != 0) return c;
                c = Math.Round(places[a].E, 1).CompareTo(Math.Round(places[b].E, 1));
                return c != 0 ? c : Math.Round(places[a].N, 1).CompareTo(Math.Round(places[b].N, 1));
            });
            // wings reached from the largest through touching solids of the same era
            var plans = group.ToDictionary(k => k, k => Plan.Of(list[k]));
            var joined = new HashSet<int> { group[0] };
            var queue = new Queue<int>();
            queue.Enqueue(group[0]);
            while (queue.Count > 0)
            {
                int at = queue.Dequeue();
                foreach (int k in group)
                    if (!joined.Contains(k) && SameEra(list[group[0]], list[k]) && plans[at].Within(plans[k], WingGapM))
                    {
                        joined.Add(k);
                        queue.Enqueue(k);
                    }
            }
            foreach (int k in joined) leaders[k] = group[0];
        }
        return leaders;
    }

    private static long Rank(Building b) => (long)Math.Round(SettlementMap.Footprint(b).Area);

    /// <summary>
    /// Whether two solids' records agree in era (<see cref="FacadeColours.EraOf"/> by their years): a wing of 1910 beside one
    /// of 1990 keeps its own look; a record with no year agrees with any.
    /// </summary>
    internal static bool SameEra(Building a, Building b) =>
        a.YearBuilt == 0 || b.YearBuilt == 0 || FacadeColours.EraOf(a.YearBuilt, SettlementClass.Village, 0) == FacadeColours.EraOf(b.YearBuilt, SettlementClass.Village, 0);

    /// <summary>A solid's plan view: its box and its wall edges (x, z), for the gap between two solids.</summary>
    private sealed class Plan
    {
        private float _x0 = float.MaxValue, _z0 = float.MaxValue, _x1 = float.MinValue, _z1 = float.MinValue;
        private readonly List<(float X0, float Z0, float X1, float Z1)> _edges = new();

        public static Plan Of(Building b)
        {
            var p = new Plan();
            var t = b.Triangles;
            for (int k = 0; k + 8 < t.Length; k += 9)
                for (int e = 0; e < 3; e++)
                {
                    int u = k + e * 3, v = k + (e + 1) % 3 * 3;
                    float ax = t[u], az = t[u + 2], bx = t[v], bz = t[v + 2];
                    p._x0 = Math.Min(p._x0, ax); p._x1 = Math.Max(p._x1, ax);
                    p._z0 = Math.Min(p._z0, az); p._z1 = Math.Max(p._z1, az);
                    if ((ax - bx) * (ax - bx) + (az - bz) * (az - bz) > 1e-4f) p._edges.Add((ax, az, bx, bz));
                }
            return p;
        }

        /// <summary>Whether the two plans come within <paramref name="gap"/> of each other: a corner of one near an edge of the other.</summary>
        public bool Within(Plan o, float gap)
        {
            if (_x0 > o._x1 + gap || o._x0 > _x1 + gap || _z0 > o._z1 + gap || o._z0 > _z1 + gap) return false;
            return Near(this, o, gap) || Near(o, this, gap);
        }

        private static bool Near(Plan a, Plan b, float gap)
        {
            float g2 = gap * gap;
            foreach (var (ax, az, _, _) in a._edges)
            {
                if (ax < b._x0 - gap || ax > b._x1 + gap || az < b._z0 - gap || az > b._z1 + gap) continue;
                foreach (var (x0, z0, x1, z1) in b._edges)
                {
                    float dx = x1 - x0, dz = z1 - z0, l2 = dx * dx + dz * dz;
                    float s = Math.Clamp(((ax - x0) * dx + (az - z0) * dz) / l2, 0f, 1f);
                    float ex = x0 + s * dx - ax, ez = z0 + s * dz - az;
                    if (ex * ex + ez * ez <= g2) return true;
                }
            }
            return false;
        }
    }

    /// <summary>The seed of a building's regional choices (<see cref="Place.Seed"/>).</summary>
    public static uint Seed(BuildingTile tile, int index) => Of(tile, index).Seed;

    /// <summary>Whether the building's home tile is in the Engadin (<see cref="EngadinHouses.At"/>).</summary>
    public static bool Engadin(BuildingTile tile, int index) => EngadinHouses.At(Of(tile, index).Home);

    private static Entry Compute(BuildingTile tile)
    {
        var places = new Place[tile.Buildings.Count];
        var index = new Dictionary<Building, int>(places.Length, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < places.Length; i++)
        {
            places[i] = Locate(tile.Id, tile.Buildings[i]);
            index.TryAdd(tile.Buildings[i], i);
        }
        var leaders = Leaders(tile, places);
        for (int i = 0; i < places.Length; i++)
            if (leaders[i] != i) places[i] = places[i] with { Seed = places[leaders[i]].Seed };
        return new Entry(places, index, leaders);
    }

    /// <summary>A building's place from its tile's frame.</summary>
    public static Place Locate(TileId id, Building b)
    {
        var (x, z, _) = SettlementMap.Footprint(b);
        if (LeafStandIn.TryLeaf(id, out var leaf))
        {
            var (e, n, h) = SwissGeodesy.FromEcef(leaf.Anchor.ToEcef(x - LeafStandIn.Offset, b.MinY, z - LeafStandIn.Offset));
            // the Earth id as the leaf names it: its triangles less the stand-in's shift (BuildingId.OnLeaf)
            var centre = BuildingId.FootprintCentre(b.Triangles);
            var bid = centre is var (cx, cy, cz) ? BuildingId.Of(leaf.Anchor.ToEcef(cx - LeafStandIn.Offset, cy, cz - LeafStandIn.Offset)) : (BuildingId?)null;
            return new(e, n, (float)h, Home(e, n), SeedOf(bid, e, n));
        }
        var (ge, gn) = id.Global(x, z);
        return new(ge, gn, b.MinY, Home(ge, gn), SeedOf(BuildingId.OnLv95Tile(id, b), ge, gn));
    }

    /// <summary>A well-mixed seed from an Earth id (its place to 1e-5 degrees), or from the LV95 place for a solid with none.</summary>
    private static uint SeedOf(BuildingId? id, double e, double n)
    {
        ulong k = id is { } b ? ((ulong)(uint)b.LatE5 << 32) | (uint)b.LonE5 : ((ulong)(uint)(int)Math.Floor(e) << 32) | (uint)(int)Math.Floor(n);
        // splitmix64's finaliser: the low bits (a seed % 3, a seed / 3 % 5) as random as the high
        k ^= k >> 30; k *= 0xbf58476d1ce4e5b9UL;
        k ^= k >> 27; k *= 0x94d049bb133111ebUL;
        k ^= k >> 31;
        return (uint)k ^ (uint)(k >> 32);
    }

    private static TileId Home(double e, double n) => TileId.FromLv95(e, n);
}
