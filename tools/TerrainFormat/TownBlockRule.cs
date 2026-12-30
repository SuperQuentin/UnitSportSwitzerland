namespace UnitSport.Terrain.Format;

/// <summary>
/// Solids whose matched GWR record is a minor one (an annex, a garage, a works or a barn) but which are houses (#2385, #2531,
/// #2672; <c>docs/notes/terrain/town-blocks.md</c>). One rule for the game, which runs it on each tile as it loads
/// (<c>UnitSport.Terrain.TownBlocks</c>), and for the leaf build, which writes what it reads as a building into each leaf's
/// records (<c>CubeBuildingStage</c>). Godot-free.
/// <list type="bullet">
/// <item>A <b>town block</b> (#2385): in a town (<see cref="Town"/>), such a solid at least <see cref="MinWallM"/> high is
/// <see cref="BuildingKind.Other"/>.</item>
/// <item>A <b>block of houses</b> (#2672): anywhere else, such a solid at least <see cref="MinWallM"/> high that holds the
/// entrances of <see cref="BlockEntrances"/> other buildings is <see cref="BuildingKind.Other"/>. swissBUILDINGS3D drew the
/// row of houses as one solid, and the GWR record matched to it is a minor one inside it: Coppet's Grand-Rue, twelve houses
/// under an annex's record, a 77 m wall with no window. A shed, a barn or a works holds no other building's door.</item>
/// <item>A <b>home under a minor record</b> (#3305): anywhere else, such a solid at least <see cref="MinWallM"/> high, no barn,
/// with the door of a residential building on its own footprint is <see cref="BuildingKind.Other"/>. Where the tile knows the
/// register's dwellings under each roof (<see cref="BuildingTile.RegisterDwellings"/>), several of them read any of the four
/// kinds as one, a converted barn too, and a solid with none stays what it is whatever door is on it.</item>
/// <item>A <b>barn filed as a garage</b> (#2531): outside towns and suburbs, a "garage" at least <see cref="BarnWallM"/> high
/// (or an old remise from <see cref="RemiseWallM"/>) is <see cref="BuildingKind.Agricultural"/>.</item>
/// </list>
/// Only a kind the cadastre gave a GWR record is read again (an EGID): a generated house has none, nor does a tank or a
/// greenhouse only swissBUILDINGS3D files. <see cref="BuildingKind.Other"/> is no minor kind, so a solid read as a building
/// passes the rule again unchanged: the leaves carry it, and the game's pass over them keeps it.
/// </summary>
public static class TownBlockRule
{
    /// <summary>
    /// The least wall a re-read solid has, m (its <see cref="Building.MaxY"/> over <see cref="Building.MinY"/>, the base
    /// 0.8 m under the ground included): two storeys and a roof. Lutry's and Nyon's garage rows stand at 6 m and keep theirs.
    /// </summary>
    public const float MinWallM = 7f;

    /// <summary>
    /// The least wall a village's "garage" has to be read as a barn (#2531, S27), m, base included: a garage, even a double
    /// one under a pitched roof, stands under 5.5 m with its base (0.8 m under the ground); Gy's barns filed as 1242 stand at
    /// 6.5 to 10 m. One built before <see cref="RemiseBefore"/> is an old remise from <see cref="RemiseWallM"/> (Coinsins' of
    /// 1850 at 6.0 m): nobody built a car garage then.
    /// </summary>
    public const float BarnWallM = 5.5f, RemiseWallM = 4f;

    /// <summary>A "garage" built before this year is a remise, a cart shed or a small barn (#2531).</summary>
    public const int RemiseBefore = 1920;

    /// <summary>
    /// Other buildings' entrances a block of houses holds at least (#2672). Over the 626 Vaud and Geneva tiles, 915 minor solids
    /// outside towns hold two or more, about 48 km of blank street wall; one, a farmhouse's door in its barn's solid or a
    /// neighbour's at the corner, is left as it is.
    /// </summary>
    public const int BlockEntrances = 2;

    /// <summary>
    /// How far off a solid's footprint an entrance still counts as its own, m, when no solid covers it (#2672): the register's
    /// point is the door, on the facade line, which the solid's outline passes up to a metre or so either way.
    /// </summary>
    public const float EntranceReachM = 1.5f;

    /// <summary>
    /// The most footprint a works has for each residential door on it to be read as a home, m² (#3305). 25 of the region's works
    /// have more, up to 7,356 m²; half of them hold two dwellings or fewer.
    /// </summary>
    public const float HomeWorksM2 = 600f;

    /// <summary>The dwellings under a roof that make a minor solid a home by themselves (#3305): one is a caretaker's or a farmer's.</summary>
    public const int SeveralDwellings = 2;

    /// <summary>
    /// The most footprint a barn (or a village's "garage", which is one) has for each dwelling under its roof to be read as a
    /// home, m² (#3305): over it, the farmhouse joined to the barn has the dwellings, and most of the wall is the barn's.
    /// </summary>
    public const float HomeBarnM2 = 200f;

    /// <summary>Whether a solid of this recorded kind and wall height, standing in this place, is read as a town block.</summary>
    public static bool Reads(BuildingKind kind, float wallM, SettlementClass place) => Minor(kind) && wallM >= MinWallM && Town(place);

    /// <summary>
    /// Whether a solid of this recorded kind and wall height, holding the entrances of <paramref name="others"/> other buildings,
    /// is read as a block of houses (#2672), wherever it stands.
    /// </summary>
    public static bool ReadsHouses(BuildingKind kind, float wallM, int others) => Minor(kind) && wallM >= MinWallM && others >= BlockEntrances;

    /// <summary>
    /// Whether a solid of this recorded kind and wall height, with <paramref name="homes"/> residential doors on its footprint, is
    /// read as a home (#3305), wherever it stands. A barn is not: its farmhouse's door is often on it. Ask <see cref="ReadsBarn"/>
    /// first, for a village's "garage" that is one. A works hall of more than <see cref="HomeWorksM2"/> a door stays a works: the
    /// door is a caretaker's or a house's built against it.
    /// </summary>
    public static bool ReadsHome(BuildingKind kind, float wallM, float areaM2, int homes) =>
        Minor(kind) && kind != BuildingKind.Agricultural && wallM >= MinWallM && homes > 0
        && (kind != BuildingKind.Industrial || areaM2 <= HomeWorksM2 * homes);

    /// <summary>
    /// Whether a solid of this recorded kind and wall height, with <paramref name="dwellings"/> of the register under its roof, is
    /// read as a home by them alone (#3305): several, and no more footprint for each than <see cref="HomeWorksM2"/>, a barn's or a
    /// garage's than <see cref="HomeBarnM2"/>. Before <see cref="ReadsBarn"/>: a garage's record under a block of 25 flats is no barn.
    /// </summary>
    public static bool ReadsDwellings(BuildingKind kind, float wallM, float areaM2, int dwellings) =>
        Minor(kind) && wallM >= MinWallM && dwellings >= SeveralDwellings
        && areaM2 <= (kind is BuildingKind.Agricultural or BuildingKind.Garage ? HomeBarnM2 : HomeWorksM2) * dwellings;

    /// <summary>
    /// Whether a solid filed as a garage, standing outside a town, is read as a barn (#2531, S27). In villages the GWR record
    /// matched to a whole barn or farm wing is often a garage inside it (GKLAS 1242, 36-51 m², in a 10 m solid of 700 m² at
    /// Gy), or an old remise filed as one (Coinsins', 1730 and 1850): it wore the garage's red band, roller door and shop.
    /// A town's is <see cref="Reads"/>' block; a low one stays a garage.
    /// </summary>
    public static bool ReadsBarn(BuildingKind kind, float wallM, SettlementClass place, int year = 0) =>
        kind == BuildingKind.Garage && !Town(place) && place != SettlementClass.Suburb
        && (wallM >= BarnWallM || year is > 0 and < RemiseBefore && wallM >= RemiseWallM);

    /// <summary>The kinds that blank a wall: no storeys, or a garage's stripe.</summary>
    public static bool Minor(BuildingKind kind) =>
        kind is BuildingKind.Annex or BuildingKind.Garage or BuildingKind.Industrial or BuildingKind.Agricultural;

    /// <summary>The places whose street walls always have windows and doors.</summary>
    public static bool Town(SettlementClass place) =>
        place is SettlementClass.CityResidential or SettlementClass.CityCentre or SettlementClass.OldTown;

    /// <summary>
    /// Whether <see cref="Apply"/> could read anything in the tile again: a minor kind with a GWR record, at least a remise
    /// high. A tile without one needs no entrances loaded (most tiles of a city).
    /// </summary>
    public static bool Candidates(BuildingTile tile) => Candidates(tile.Buildings);

    /// <summary>Whether any of these solids is one <see cref="Apply"/> could read again.</summary>
    public static bool Candidates(IEnumerable<Building> buildings)
    {
        foreach (var b in buildings)
            if (Candidate(b)) return true;
        return false;
    }

    private static bool Candidate(Building b) => Minor(b.Kind) && b.Egid != 0 && b.MaxY - b.MinY >= Math.Min(MinWallM, RemiseWallM);

    /// <summary>
    /// Reads the tile's solids again (<see cref="Reads"/>, <see cref="ReadsHouses"/>, <see cref="ReadsBarn"/> when
    /// <paramref name="barns"/>, <see cref="ReadsDwellings"/> and <see cref="ReadsHome"/>); returns how many. Each one read is replaced by a copy with the new kind, everything else kept.
    /// The place is the settlement map of the tile as given (<see cref="SettlementMap.For"/>), computed before any change.
    /// <paramref name="entrances"/>: the tile's register entrances in the tile's frame (the address tile's, or the leaf's own
    /// section's, #2837), or null where none are known (a leaf without that section): then no block of houses is found, and a home only by its dwellings.
    /// </summary>
    public static int Apply(BuildingTile tile, IReadOnlyList<Entrance>? entrances, bool barns = true)
    {
        SettlementMap? map = null;
        int[]? others = null, homes = null;
        int count = 0;
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var b = tile.Buildings[i];
            if (!Candidate(b)) continue;
            map ??= SettlementMap.For(tile, tile.Id);
            var (x, z, area) = SettlementMap.Footprint(b);
            var place = map.At(x, z);
            float wall = b.MaxY - b.MinY;
            if (!Town(place) && wall >= MinWallM && others == null && entrances is { Count: > 0 })
            {
                var near = InReach(tile, entrances);
                var owners = DoorOwners(tile, near);
                (others, homes) = (OtherEntrances(tile, near, owners), HomeDoors(tile, near, owners));
            }
            var kind = Reads(b.Kind, wall, place) || others != null && ReadsHouses(b.Kind, wall, others[i]) ? BuildingKind.Other
                : tile.RegisterDwellings && ReadsDwellings(b.Kind, wall, area, b.Dwellings) ? BuildingKind.Other
                : barns && ReadsBarn(b.Kind, wall, place, b.YearBuilt) ? BuildingKind.Agricultural
                : homes != null && (!tile.RegisterDwellings || b.Dwellings > 0) && ReadsHome(b.Kind, wall, area, homes[i]) ? BuildingKind.Other
                : b.Kind;
            if (kind == b.Kind) continue;
            tile.Buildings[i] = new Building
            {
                Kind = kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift, Shaft = b.Shaft, Dwellings = b.Dwellings, Lining = b.Lining,
            };
            count++;
        }
        return count;
    }

    /// <summary>
    /// The entrances that can be a door of a solid <see cref="Apply"/> might read as a block of houses: within
    /// <see cref="EntranceReachM"/> of its box (#2837). A leaf holds up to a thousand, nearly all at other buildings, and which
    /// solid a door belongs to is asked of every building near it; a door left out here has no such solid as its owner.
    /// </summary>
    private static List<Entrance> InReach(BuildingTile tile, IReadOnlyList<Entrance> entrances)
    {
        var boxes = new List<(float X0, float Z0, float X1, float Z1)>();
        foreach (var b in tile.Buildings)
            if (Candidate(b) && b.MaxY - b.MinY >= MinWallM) boxes.Add(Box(b));
        var near = new List<Entrance>();
        foreach (var e in entrances)
            foreach (var box in boxes)
                if (In(box, e.X, e.Z, EntranceReachM)) { near.Add(e); break; }
        return near;
    }

    /// <summary>
    /// The leaf build's pass (#2672): the blocks of houses among a leaf's solids (<see cref="ReadsHouses"/>, two or more other
    /// buildings' doors on a minor record), their kind set to <see cref="BuildingKind.Other"/> in <paramref name="leafBuildings"/>
    /// (copies, in place by index). <paramref name="leafEntrances"/>: the register's entrances in the leaf's anchor frame. No
    /// settlement map is read: the town rule and the barns read the place, which the game's pass over the stand-in decides
    /// with the map it has, as a flat tile's pass does. Other is not a minor kind, so that pass keeps these. Returns how many.
    /// </summary>
    public static int ApplyOnLeaf(List<Building> leafBuildings, IReadOnlyList<Entrance> leafEntrances)
    {
        if (leafEntrances.Count == 0 || !Candidates(leafBuildings)) return 0;
        var others = OtherEntrances(new BuildingTile { Buildings = leafBuildings }, leafEntrances);
        int count = 0;
        for (int i = 0; i < leafBuildings.Count; i++)
        {
            var b = leafBuildings[i];
            if (!Candidate(b) || !ReadsHouses(b.Kind, b.MaxY - b.MinY, others[i])) continue;
            leafBuildings[i] = new Building
            {
                Kind = BuildingKind.Other, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift, Shaft = b.Shaft, Dwellings = b.Dwellings, Lining = b.Lining,
            };
            count++;
        }
        return count;
    }

    /// <summary>
    /// A door with a sub-number ("33.1", "Route de France 1.3"): the register numbers a property's secondary buildings (its
    /// garage, shed or silo) under the main house's number, a fifth of its entrances. Rows of such doors on one solid are garage
    /// boxes or works, not houses (#2672: a random ten of the first rule's blocks, six were a house's annexes or a row of boxes).
    /// </summary>
    public static bool Secondary(string number) => number.Contains('.');

    /// <summary>
    /// A door counts where its building is one people live, shop or work in along a street, or where the register's class is
    /// not known (files before #2724): a works complex holding other works' doors (Lancy, Morges) is not a block of houses.
    /// </summary>
    public static bool StreetDoor(in Entrance e) => e.Class == EntranceClass.Unknown || EntranceClass.StreetBuilding(e.Class);

    /// <summary>
    /// For each solid, how many other buildings (distinct EGIDs, not its own) have an entrance on it: on its footprint, or within
    /// <see cref="EntranceReachM"/> of it when no solid covers the point (the nearest such solid takes it). A door numbered
    /// under another (<see cref="Secondary"/>) does not count.
    /// </summary>
    public static int[] OtherEntrances(BuildingTile tile, IReadOnlyList<Entrance> entrances) =>
        OtherEntrances(tile, entrances, DoorOwners(tile, entrances));

    /// <summary>
    /// For each solid, how many doors of residential buildings (<see cref="EntranceClass.Residential"/>) stand on its own
    /// footprint (#3305). A door beside it, within <see cref="EntranceReachM"/>, is as often the neighbour's and does not count.
    /// </summary>
    public static int[] HomeDoors(BuildingTile tile, IReadOnlyList<Entrance> entrances) =>
        HomeDoors(tile, entrances, DoorOwners(tile, entrances));

    private static int[] HomeDoors(BuildingTile tile, IReadOnlyList<Entrance> entrances, int[] owners)
    {
        var count = new int[tile.Buildings.Count];
        for (int k = 0; k < entrances.Count; k++)
            if (owners[k] is >= 0 and var i && EntranceClass.Residential(entrances[k].Class) && tile.Buildings[i].Covers(entrances[k].X, entrances[k].Z))
                count[i]++;
        return count;
    }

    private static int[] OtherEntrances(BuildingTile tile, IReadOnlyList<Entrance> entrances, int[] owners)
    {
        var egids = new HashSet<uint>?[tile.Buildings.Count];
        for (int k = 0; k < entrances.Count; k++)
        {
            int owner = owners[k];
            var e = entrances[k];
            if (owner < 0 || !StreetDoor(e) || e.Egid == tile.Buildings[owner].Egid) continue;
            (egids[owner] ??= new()).Add(e.Egid);
        }
        var count = new int[tile.Buildings.Count];
        for (int i = 0; i < count.Length; i++) count[i] = egids[i]?.Count ?? 0;
        return count;
    }

    /// <summary>
    /// The solid each entrance is a door of (its index in the tile, -1 for none): the solid covering its point, else the
    /// nearest within <see cref="EntranceReachM"/>. An entrance with no EGID or a sub-number (<see cref="Secondary"/>) has
    /// none. Shared by the blocks of houses and the house rows (#2711), so both read the same doors.
    /// </summary>
    public static int[] DoorOwners(BuildingTile tile, IReadOnlyList<Entrance> entrances)
    {
        int n = tile.Buildings.Count;
        var boxes = new (float X0, float Z0, float X1, float Z1)[n];
        for (int i = 0; i < n; i++) boxes[i] = Box(tile.Buildings[i]);
        var owners = new int[entrances.Count];
        for (int k = 0; k < entrances.Count; k++)
        {
            var e = entrances[k];
            int owner = -1;
            if (e.Egid != 0 && !Secondary(e.Number))
            {
                for (int i = 0; i < n && owner < 0; i++)
                    if (In(boxes[i], e.X, e.Z, 0f) && tile.Buildings[i].Covers(e.X, e.Z)) owner = i;
                if (owner < 0)
                {
                    float best = float.MaxValue;
                    for (int i = 0; i < n; i++)
                    {
                        if (!In(boxes[i], e.X, e.Z, EntranceReachM)) continue;
                        var b = tile.Buildings[i];
                        // the reach tried on the four sides, then the corners: the nearest step that lands on the footprint
                        for (float r = 0.5f; r <= EntranceReachM + 1e-3f && r < best; r += 0.5f)
                            if (b.Covers(e.X + r, e.Z) || b.Covers(e.X - r, e.Z) || b.Covers(e.X, e.Z + r) || b.Covers(e.X, e.Z - r))
                            { best = r; owner = i; }
                    }
                }
            }
            owners[k] = owner;
        }
        return owners;
    }

    private static (float, float, float, float) Box(Building b)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        var t = b.Triangles;
        for (int k = 0; k + 2 < t.Length; k += 3)
        {
            x0 = Math.Min(x0, t[k]); x1 = Math.Max(x1, t[k]);
            z0 = Math.Min(z0, t[k + 2]); z1 = Math.Max(z1, t[k + 2]);
        }
        return (x0, z0, x1, z1);
    }

    private static bool In((float X0, float Z0, float X1, float Z1) box, float x, float z, float pad) =>
        x >= box.X0 - pad && x <= box.X1 + pad && z >= box.Z0 - pad && z <= box.Z1 + pad;
}
