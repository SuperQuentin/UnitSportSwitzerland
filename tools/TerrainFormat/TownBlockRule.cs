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

    /// <summary>Whether a solid of this recorded kind and wall height, standing in this place, is read as a town block.</summary>
    public static bool Reads(BuildingKind kind, float wallM, SettlementClass place) => Minor(kind) && wallM >= MinWallM && Town(place);

    /// <summary>
    /// Whether a solid of this recorded kind and wall height, holding the entrances of <paramref name="others"/> other buildings,
    /// is read as a block of houses (#2672), wherever it stands.
    /// </summary>
    public static bool ReadsHouses(BuildingKind kind, float wallM, int others) => Minor(kind) && wallM >= MinWallM && others >= BlockEntrances;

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
    /// <paramref name="barns"/>); returns how many. Each one read is replaced by a copy with the new kind, everything else kept.
    /// The place is the settlement map of the tile as given (<see cref="SettlementMap.For"/>), computed before any change.
    /// <paramref name="entrances"/>: the tile's register entrances in the tile's frame (the address tile's, or the leaf's own in
    /// the leaf build), or null where none are known (an earth stand-in today): then no block of houses is found.
    /// <paramref name="onlyBuildings"/>: only the readings to <see cref="BuildingKind.Other"/> (the leaf build: a barn's reading
    /// reads the place, which the blocks' own readings move, so the game keeps reading those).
    /// </summary>
    public static int Apply(BuildingTile tile, IReadOnlyList<Entrance>? entrances, bool barns = true, bool onlyBuildings = false)
    {
        SettlementMap? map = null;
        int[]? others = null;
        int count = 0;
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var b = tile.Buildings[i];
            if (!Candidate(b)) continue;
            map ??= SettlementMap.For(tile, tile.Id);
            var (x, z, _) = SettlementMap.Footprint(b);
            var place = map.At(x, z);
            float wall = b.MaxY - b.MinY;
            if (!Town(place) && wall >= MinWallM && entrances is { Count: > 0 }) others ??= OtherEntrances(tile, entrances);
            var kind = Reads(b.Kind, wall, place) || others != null && ReadsHouses(b.Kind, wall, others[i]) ? BuildingKind.Other
                : barns && !onlyBuildings && ReadsBarn(b.Kind, wall, place, b.YearBuilt) ? BuildingKind.Agricultural
                : b.Kind;
            if (kind == b.Kind) continue;
            tile.Buildings[i] = new Building
            {
                Kind = kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift,
            };
            count++;
        }
        return count;
    }

    /// <summary>
    /// Where a leaf's anchor origin sits in its stand-in tile, metres east and south of the tile's north-west corner: the game's
    /// <c>LeafStandIn.Offset</c>, so the leaf build reads the same settlement map as the game's pass over the stand-in.
    /// </summary>
    public const float LeafOffsetM = 500f;

    /// <summary>
    /// The leaf build's pass (#2672): reads a leaf's solids (in its anchor frame) as <see cref="Apply"/> does with
    /// <c>onlyBuildings</c>, on the stand-in tile's frame, and puts the kinds read into <paramref name="leafBuildings"/> (copies,
    /// in place by index). <paramref name="leafEntrances"/>: the register's entrances in the leaf's anchor frame. Returns how many.
    /// </summary>
    public static int ApplyOnLeaf(List<Building> leafBuildings, IReadOnlyList<Entrance> leafEntrances)
    {
        if (leafBuildings.Count == 0) return 0;
        var shifted = new List<Building>(leafBuildings.Count);
        foreach (var b in leafBuildings)
        {
            var t = (float[])b.Triangles.Clone();
            for (int k = 0; k + 2 < t.Length; k += 3) { t[k] += LeafOffsetM; t[k + 2] += LeafOffsetM; }
            shifted.Add(new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = t });
        }
        var tile = new BuildingTile { Buildings = shifted };
        var doors = leafEntrances.Select(e => e with { X = e.X + LeafOffsetM, Z = e.Z + LeafOffsetM }).ToList();
        int count = Apply(tile, doors, onlyBuildings: true);
        for (int i = 0; count > 0 && i < leafBuildings.Count; i++)
        {
            var b = leafBuildings[i];
            if (shifted[i].Kind != b.Kind) leafBuildings[i] = new Building
            {
                Kind = shifted[i].Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift,
            };
        }
        return count;
    }

    /// <summary>
    /// For each solid, how many other buildings (distinct EGIDs, not its own) have an entrance on it: on its footprint, or within
    /// <see cref="EntranceReachM"/> of it when no solid covers the point (the nearest such solid takes it). A door numbered
    /// under another (<see cref="Secondary"/>) does not count.
    /// </summary>
    /// <summary>
    /// A door with a sub-number ("33.1", "Route de France 1.3"): the register numbers a property's secondary buildings (its
    /// garage, shed or silo) under the main house's number, a fifth of its entrances. Rows of such doors on one solid are garage
    /// boxes or works, not houses (#2672: a random ten of the first rule's blocks, six were a house's annexes or a row of boxes).
    /// </summary>
    public static bool Secondary(string number) => number.Contains('.');

    public static int[] OtherEntrances(BuildingTile tile, IReadOnlyList<Entrance> entrances)
    {
        int n = tile.Buildings.Count;
        var boxes = new (float X0, float Z0, float X1, float Z1)[n];
        for (int i = 0; i < n; i++) boxes[i] = Box(tile.Buildings[i]);
        var egids = new HashSet<uint>?[n];
        foreach (var e in entrances)
        {
            if (e.Egid == 0 || Secondary(e.Number)) continue;
            int owner = -1;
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
            if (owner < 0 || e.Egid == 0 || e.Egid == tile.Buildings[owner].Egid) continue;
            (egids[owner] ??= new()).Add(e.Egid);
        }
        var count = new int[n];
        for (int i = 0; i < n; i++) count[i] = egids[i]?.Count ?? 0;
        return count;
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
