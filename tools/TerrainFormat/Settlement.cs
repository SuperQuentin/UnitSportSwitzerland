namespace UnitSport.Terrain.Format;

/// <summary>
/// What kind of place a point is, at street level (#2252, S1 of the street life epic #2250): the one classification every
/// street-life phase reads (lamps by it now; walkers, parked cars, street trees, clutter and village dressing next). Ordered
/// roughly from empty to dense, but compare by value only through the helpers below.
/// </summary>
public enum SettlementClass : byte
{
    /// <summary>No settlement: fields, forest, rock; a lone farm or barn.</summary>
    OpenCountry = 0,
    /// <summary>A handful of houses and barns (a Weiler): no street of its own.</summary>
    Hamlet = 1,
    /// <summary>A village below the mountains: farmhouses, a church, newer houses round them.</summary>
    Village = 2,
    /// <summary>A village at altitude (<see cref="Settlement.MountainFromM"/> and up): chalets, granaries, steep lanes.</summary>
    MountainVillage = 3,
    /// <summary>Detached and semi-detached houses on their own plots, mostly built after 1945.</summary>
    Suburb = 4,
    /// <summary>Blocks of flats along streets: a town's residential quarters.</summary>
    CityResidential = 5,
    /// <summary>A town's or city's dense centre of shops, offices and flats, not medieval.</summary>
    CityCentre = 6,
    /// <summary>A historic core: closed rows of old, tall, narrow houses on lanes (a Altstadt, a vieille ville).</summary>
    OldTown = 7,
}

/// <summary>
/// The settlement classification (#2252): <see cref="Classify"/> turns what stands around a point into a
/// <see cref="SettlementClass"/>, and <see cref="SettlementMap"/> holds a tile's classes on a <see cref="SettlementMap.CellM"/>
/// grid. Only the tile's own buildings are read (their footprint, storeys, GWR year and use, and their altitude), so every
/// peer, the server and RoadGen get the same map from the same file whatever else is loaded. The thresholds were set on the
/// Geneva region's tiles (Vieille Ville, Servette, Carouge, Jussy, Gingins, the Chablais villages); the PR of #2252 lists
/// what each place came out as. Notes: <c>docs/notes/world/settlement-class.md</c>.
/// </summary>
public static class Settlement
{
    /// <summary>A village or hamlet whose buildings stand this high (m, their ground) is a mountain one.</summary>
    public const float MountainFromM = 1000f;

    /// <summary>A building built before this year (GWR's construction year, where known) is old: up to the First World War.</summary>
    public const int OldBefore = 1920;

    /// <summary>What a classification reads round a point (shares 0..1, counts scaled to a whole window).</summary>
    public readonly record struct Sample(
        float CoverLocal, float CoverWide, float CountWide, float Storeys, float OldShare, float WorkShare, float HouseShare,
        float FarmShare, float Altitude);

    /// <summary>
    /// The class of a place from its sample. The rules, in order: nearly nothing built is open country; a few buildings a
    /// hamlet; tall and dense is a centre (old where most known years are old); storeys and some density are flats; low,
    /// house-built density is a suburb in a large built-up area and a village otherwise (farms or old houses make a village
    /// anyway); a village or hamlet high up is a mountain one (a hamlet stays a hamlet).
    /// </summary>
    public static SettlementClass Classify(in Sample s)
    {
        if (s.CountWide < 4 || s.CoverWide < 0.01f && s.CoverLocal < 0.03f) return SettlementClass.OpenCountry;
        bool high = s.Altitude >= MountainFromM;
        if (s.CountWide < 14 && s.CoverLocal < 0.12f) return SettlementClass.Hamlet;

        bool dense = s.CoverWide >= 0.24f || s.CoverLocal >= 0.32f;
        if (s.Storeys >= 3.4f && dense)
            return s.OldShare >= 0.4f && s.CoverLocal >= 0.3f ? SettlementClass.OldTown : SettlementClass.CityCentre;
        // a small medieval town's core: closed rows of old three-storey houses
        if (s.OldShare >= 0.55f && s.Storeys >= 2.8f && s.CoverLocal >= 0.35f && !high) return SettlementClass.OldTown;
        if (s.WorkShare >= 0.4f && s.Storeys >= 3f && s.CoverWide >= 0.18f) return SettlementClass.CityCentre;
        if (s.Storeys >= 2.9f && s.CoverWide >= 0.12f && s.HouseShare < 0.6f) return SettlementClass.CityResidential;

        bool villageLike = s.FarmShare >= 0.1f || s.OldShare >= 0.35f || s.CountWide < 40;
        if (!villageLike && !high) return SettlementClass.Suburb;
        return high ? SettlementClass.MountainVillage : SettlementClass.Village;
    }

    /// <summary>
    /// A place with fewer of the register's dwellings than this within <see cref="PlaceRadiusM"/> is a village, however dense
    /// its core (#3141): <see cref="Classify"/> reads only what stands round a point, so a compact core of three-storey houses
    /// (Saillon, Riddes, St-Cergue) met the city rules. Chosen on B4's flat maps (the PR of #3141): St-Cergue, Saillon,
    /// Riddes, Chamoson, Ovronnaz, Cully, Epesses and Coppet have 400 to 2,000 dwellings round their cores and lose every city
    /// cell; Lutry's core has 3,469 (Pully's quarters next to it keep theirs); of the towns only Nyon (105 of 2,291 city cells)
    /// and Meyrin (45 of 679) lose some, at their edges, and Geneva, Carouge, Lancy, Onex, Lausanne and Renens none.
    /// </summary>
    public const int TownFromDwellings = 3500;

    /// <summary>How far round a point the place's dwellings are counted (#3141), metres.</summary>
    public const float PlaceRadiusM = 1000f;

    /// <summary>
    /// The class given the size of the place (#3141): a city class (<see cref="SettlementClass.CityCentre"/>,
    /// <see cref="SettlementClass.CityResidential"/>) where fewer than <paramref name="townFrom"/> dwellings stand within
    /// <see cref="PlaceRadiusM"/> is a village, a mountain one from <see cref="MountainFromM"/>. An old town stays (a small
    /// place's medieval core is one), and every other class stays as it is.
    /// </summary>
    public static SettlementClass OfPlaceSize(SettlementClass c, int dwellings, float altitude, int townFrom = TownFromDwellings) =>
        c is SettlementClass.CityCentre or SettlementClass.CityResidential && dwellings < townFrom
            ? altitude >= MountainFromM ? SettlementClass.MountainVillage : SettlementClass.Village
            : c;

    /// <summary>Whether the class is a town's (lamps on poles along kerbs, walkers by day and night).</summary>
    public static bool IsTown(SettlementClass c) => c is SettlementClass.Suburb or SettlementClass.CityResidential
        or SettlementClass.CityCentre or SettlementClass.OldTown;

    /// <summary>Whether the class is a village's (village roads, often without a sidewalk).</summary>
    public static bool IsVillage(SettlementClass c) => c is SettlementClass.Hamlet or SettlementClass.Village or SettlementClass.MountainVillage;

    /// <summary>A storey's height (m), to guess storeys from a solid's height where GWR gives none.</summary>
    internal const float StoreyM = 3.1f;

    /// <summary>A building's storeys: GWR's where it gives them, else its height over <see cref="StoreyM"/> less the roof's share.</summary>
    public static float StoreysOf(Building b) => b.Floors > 0 ? b.Floors : MathF.Max(1f, (b.MaxY - b.MinY) * 0.8f / StoreyM);
}

/// <summary>
/// A tile's settlement classes (#2252) on a <see cref="CellM"/> grid (row 0 north, column 0 west, the tile's local x east and
/// z south), computed from its own buildings by <see cref="Of"/>. Each cell is classified from two windows round it: a
/// local one (<see cref="LocalCells"/>, a street's frontage) and a wide one (<see cref="WideCells"/>, the quarter), both cut at
/// the tile's edge and taken as shares of the part inside it, so a uniform town reads the same on both sides of a seam.
/// A cell with nothing built within its local window is open country whatever the quarter is (a park, a lake shore).
/// </summary>
public sealed class SettlementMap
{
    /// <summary>The grid's cell, metres.</summary>
    public const float CellM = 25f;

    /// <summary>Cells per tile side (a 1 km tile).</summary>
    public const int Side = 40;

    /// <summary>The local window: this many cells either side (5 x 5 cells, 125 m).</summary>
    public const int LocalCells = 2;

    /// <summary>The wide window: this many cells either side (13 x 13 cells, 325 m).</summary>
    public const int WideCells = 6;

    private readonly SettlementClass[] _cells;

    public TileId Tile { get; }

    private SettlementMap(TileId tile, SettlementClass[] cells) { Tile = tile; _cells = cells; }

    /// <summary>A map of one class everywhere (a tile with no buildings: open country).</summary>
    public static SettlementMap Uniform(TileId tile, SettlementClass c)
    {
        var cells = new SettlementClass[Side * Side];
        Array.Fill(cells, c);
        return new SettlementMap(tile, cells);
    }

    /// <summary>A map from its cells, row by row from the north-west (<see cref="Side"/>� of them): tests and tools.</summary>
    public static SettlementMap FromCells(TileId tile, SettlementClass[] cells)
    {
        if (cells.Length != Side * Side) throw new ArgumentException($"{Side * Side} cells, got {cells.Length}");
        return new SettlementMap(tile, (SettlementClass[])cells.Clone());
    }

    /// <summary>
    /// This map with its holes filled: a cell not <paramref name="kept"/> takes the most common kept class of its 8
    /// neighbours when at least <paramref name="least"/> of them are kept (ties: the higher class), <paramref name="passes"/>
    /// times. The street lights read it (#2252): slab blocks in wide lawns leave 25 m cells of a city classed as hamlet or
    /// open country, and a street through them went dark for a block.
    /// </summary>
    public SettlementMap Filled(Func<SettlementClass, bool> kept, int least = 4, int passes = 2)
    {
        var cur = (SettlementClass[])_cells.Clone();
        Span<int> votes = stackalloc int[8];
        for (int pass = 0; pass < passes; pass++)
        {
            var next = (SettlementClass[])cur.Clone();
            bool changed = false;
            for (int r = 0; r < Side; r++)
                for (int c = 0; c < Side; c++)
                {
                    if (kept(cur[r * Side + c])) continue;
                    votes.Clear();
                    int n = 0;
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            if ((dr == 0 && dc == 0) || rr < 0 || cc < 0 || rr >= Side || cc >= Side) continue;
                            var k = cur[rr * Side + cc];
                            if (!kept(k)) continue;
                            votes[(int)k]++;
                            n++;
                        }
                    if (n < least) continue;
                    int best = 0;
                    for (int k = 1; k < 8; k++) if (votes[k] >= votes[best]) best = k;
                    next[r * Side + c] = (SettlementClass)best;
                    changed = true;
                }
            cur = next;
            if (!changed) break;
        }
        return new SettlementMap(Tile, cur);
    }

    /// <summary>The class of a cell (row north to south, column west to east).</summary>
    public SettlementClass Cell(int row, int col) => _cells[Math.Clamp(row, 0, Side - 1) * Side + Math.Clamp(col, 0, Side - 1)];

    /// <summary>The class at a tile-local point (x east, z south, metres from the north-west corner).</summary>
    public SettlementClass At(float x, float z) => Cell((int)MathF.Floor(z / CellM), (int)MathF.Floor(x / CellM));

    /// <summary>How many cells of each class (indexed by the class).</summary>
    public int[] Histogram()
    {
        var h = new int[8];
        foreach (var c in _cells) h[(int)c]++;
        return h;
    }

    /// <summary>The map as rows of letters (O open, h hamlet, v village, m mountain village, s suburb, r residential, c centre, A old town).</summary>
    public string Ascii()
    {
        const string letters = "Ohvmsrc#";
        var sb = new System.Text.StringBuilder(Side * (Side + 1));
        for (int r = 0; r < Side; r++)
        {
            for (int c = 0; c < Side; c++) sb.Append(letters[(int)_cells[r * Side + c]]);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// The map of a tile from its buildings (null or empty: open country everywhere). Each solid counts once, at its
    /// footprint's middle, with its footprint's area (its upward faces seen from above), its storeys
    /// (<see cref="Settlement.StoreysOf"/>), its GWR year and use, and its lowest point as the ground's altitude. Annexes and
    /// garages add to the cover but not to the counts. Deterministic: a function of the tile's bytes alone.
    /// </summary>
    public static SettlementMap Of(BuildingTile? tile, TileId id = default)
    {
        // a leaf's classes sampled from the flat world (#2697): its town's edge and its altitude as there
        if (tile?.Settlement is { Length: Side * Side } given) return FromCells(tile.Id, given);
        if (tile == null || tile.Buildings.Count == 0) return Uniform(tile?.Id ?? id, SettlementClass.OpenCountry);
        var sums = new Sums(tile);
        var cells = new SettlementClass[Side * Side];
        for (int r = 0; r < Side; r++)
            for (int c = 0; c < Side; c++)
                cells[r * Side + c] = sums.Empty(r, c) ? SettlementClass.OpenCountry : Settlement.Classify(sums.Sample(r, c));
        return new SettlementMap(tile.Id, cells);
    }

    /// <summary>
    /// This map given the size of the place round each cell (#3141, <see cref="Settlement.OfPlaceSize"/>): its city cells
    /// where <paramref name="dwellingsAt"/> (row, column: the register's dwellings within <see cref="Settlement.PlaceRadiusM"/>
    /// of the cell's middle) is under <paramref name="townFrom"/> become villages, at the altitude of
    /// <paramref name="tile"/>'s buildings round the cell. The leaf build applies it to the classes it bakes into the leaves;
    /// the flat game's own map (<see cref="Of"/>) is left as it is. <paramref name="changed"/>: how many cells it changed.
    /// </summary>
    public SettlementMap OfPlaceSize(BuildingTile tile, Func<int, int, int> dwellingsAt, out int changed, int townFrom = Settlement.TownFromDwellings)
    {
        changed = 0;
        SettlementClass[]? cells = null;
        Sums? sums = null;
        for (int r = 0; r < Side; r++)
            for (int c = 0; c < Side; c++)
            {
                var k = _cells[r * Side + c];
                if (k is not (SettlementClass.CityCentre or SettlementClass.CityResidential)) continue;
                int d = dwellingsAt(r, c);
                if (d >= townFrom) continue;
                sums ??= new Sums(tile);
                (cells ??= (SettlementClass[])_cells.Clone())[r * Side + c] = Settlement.OfPlaceSize(k, d, sums.Sample(r, c).Altitude, townFrom);
                changed++;
            }
        return cells == null ? this : new SettlementMap(Tile, cells);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BuildingTile, SettlementMap> Cache = new();

    /// <summary>
    /// The map of a tile's buildings, computed once per decoded tile (kept while the tile is): every reader of one tile
    /// (street lights, walkers, parked cars) shares it. No buildings: open country under <paramref name="id"/>.
    /// </summary>
    public static SettlementMap For(BuildingTile? tile, TileId id = default) =>
        tile == null ? Uniform(id, SettlementClass.OpenCountry) : Cache.GetValue(tile, t => Of(t, id));

    /// <summary>
    /// Sets a tile's map (the model viewer's few buildings, which alone would read as open country, shown as a town's):
    /// every later <see cref="For"/> of that tile returns it.
    /// </summary>
    public static void Pin(BuildingTile tile, SettlementMap map) => Cache.AddOrUpdate(tile, map);

    /// <summary>The sample of the cell holding a tile-local point, as <see cref="Of"/> classifies it (checks and tuning).</summary>
    public static Settlement.Sample SampleAt(BuildingTile tile, float x, float z) =>
        new Sums(tile).Sample(Math.Clamp((int)(z / CellM), 0, Side - 1), Math.Clamp((int)(x / CellM), 0, Side - 1));

    /// <summary>
    /// A tile's buildings summed per cell, as summed-area tables. Each solid counts once, at its footprint's middle, with its
    /// footprint's area; annexes, garages and solids under 25 m² add to the cover only.
    /// </summary>
    private sealed class Sums
    {
        private readonly double[] _cover, _count, _storeys, _storeyArea, _known, _old, _work, _house, _farm, _alt, _altN;

        public Sums(BuildingTile tile)
        {
            const int n = Side * Side;
            double[] cover = new double[n], count = new double[n], storeys = new double[n], storeyArea = new double[n],
                known = new double[n], old = new double[n], work = new double[n], house = new double[n], farm = new double[n],
                alt = new double[n], altN = new double[n];
            foreach (var b in tile.Buildings)
            {
                var (cx, cz, area) = Footprint(b);
                if (area < 4) continue;
                int i = Math.Clamp((int)(cz / CellM), 0, Side - 1) * Side + Math.Clamp((int)(cx / CellM), 0, Side - 1);
                cover[i] += area;
                if (b.Kind is BuildingKind.Annex or BuildingKind.Garage || area < 25) continue;
                count[i] += 1;
                storeys[i] += Settlement.StoreysOf(b) * area;
                storeyArea[i] += area;
                if (b.YearBuilt > 1 && b.Kind != BuildingKind.Agricultural)
                {
                    known[i] += area;
                    if (b.YearBuilt < Settlement.OldBefore) old[i] += area;
                }
                if (b.Kind is BuildingKind.Commercial or BuildingKind.Civic or BuildingKind.Industrial) work[i] += area;
                if (b.Kind == BuildingKind.House) house[i] += area;
                if (b.Kind == BuildingKind.Agricultural) farm[i] += area;
                alt[i] += b.MinY;
                altN[i] += 1;
            }
            (_cover, _count, _storeys, _storeyArea, _known, _old, _work, _house, _farm, _alt, _altN) =
                (Sat(cover), Sat(count), Sat(storeys), Sat(storeyArea), Sat(known), Sat(old), Sat(work), Sat(house), Sat(farm), Sat(alt), Sat(altN));
        }

        /// <summary>Nothing built within the cell's local window: open country whatever the quarter is (a park, a shore).</summary>
        public bool Empty(int r, int c)
        {
            var (r0, c0, r1, c1) = Window(r, c, LocalCells);
            return Box(_cover, r0, c0, r1, c1) < 1;
        }

        public Settlement.Sample Sample(int r, int c)
        {
            var (lr0, lc0, lr1, lc1) = Window(r, c, LocalCells);
            var (wr0, wc0, wr1, wc1) = Window(r, c, WideCells);
            double localArea = (lr1 - lr0 + 1) * (lc1 - lc0 + 1) * (double)(CellM * CellM);
            double wideCells = (wr1 - wr0 + 1) * (wc1 - wc0 + 1), wideArea = wideCells * CellM * CellM;
            double fullWide = (2 * WideCells + 1) * (2 * WideCells + 1);
            double W(double[] t) => Box(t, wr0, wc0, wr1, wc1);
            double L(double[] t) => Box(t, lr0, lc0, lr1, lc1);
            double sa = W(_storeyArea), kn = W(_known), lk = L(_known), an = W(_altN);
            return new Settlement.Sample(
                CoverLocal: (float)(L(_cover) / localArea),
                CoverWide: (float)(W(_cover) / wideArea),
                CountWide: (float)(W(_count) * fullWide / wideCells),
                Storeys: sa > 0 ? (float)(W(_storeys) / sa) : 1f,
                // the street's own years where it knows enough of them (400 m² of known footprint), else the quarter's
                OldShare: (float)(lk > 400 ? L(_old) / lk : kn > 0 ? W(_old) / kn : 0),
                WorkShare: sa > 0 ? (float)(W(_work) / sa) : 0f,
                HouseShare: sa > 0 ? (float)(W(_house) / sa) : 0f,
                FarmShare: sa > 0 ? (float)(W(_farm) / sa) : 0f,
                Altitude: an > 0 ? (float)(W(_alt) / an) : 0f);
        }
    }

    /// <summary>A solid's footprint: the middle and area of its upward faces seen from above (tile-local x, z).</summary>
    public static (float X, float Z, float Area) Footprint(Building b)
    {
        var t = b.Triangles;
        double sx = 0, sz = 0, sa = 0;
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            float ax = t[i], ay = t[i + 1], az = t[i + 2], bx = t[i + 3], by = t[i + 4], bz = t[i + 5], cx = t[i + 6], cy = t[i + 7], cz = t[i + 8];
            // the plan area, signed by the face's facing: an upward face (roof) counts, walls and floors do not
            double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
            double ny = uz * vx - ux * vz;   // y of u x v with z south: upward faces are positive in Godot's winding either way, so take |.| of upward normals
            double nx = uy * vz - uz * vy, nz = ux * vy - uy * vx;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6 || Math.Abs(ny) / len < 0.2) continue;   // a wall
            // roofs and floors both project onto the footprint: count only the faces above the solid's middle height
            if ((ay + by + cy) / 3 < (b.MinY + b.MaxY) * 0.5f && b.MaxY - b.MinY > 1) continue;
            double area = Math.Abs(ny) * 0.5;
            sa += area;
            sx += area * (ax + bx + cx) / 3;
            sz += area * (az + bz + cz) / 3;
        }
        return sa > 0 ? ((float)(sx / sa), (float)(sz / sa), (float)sa) : (0f, 0f, 0f);
    }

    private static (int R0, int C0, int R1, int C1) Window(int r, int c, int k) =>
        (Math.Max(0, r - k), Math.Max(0, c - k), Math.Min(Side - 1, r + k), Math.Min(Side - 1, c + k));

    /// <summary>A summed-area table of a cell grid, one row and column of zeros before it.</summary>
    private static double[] Sat(double[] v)
    {
        const int s = Side + 1;
        var t = new double[s * s];
        for (int r = 0; r < Side; r++)
            for (int c = 0; c < Side; c++)
                t[(r + 1) * s + c + 1] = v[r * Side + c] + t[r * s + c + 1] + t[(r + 1) * s + c] - t[r * s + c];
        return t;
    }

    private static double Box(double[] t, int r0, int c0, int r1, int c1)
    {
        const int s = Side + 1;
        return t[(r1 + 1) * s + c1 + 1] - t[r0 * s + c1 + 1] - t[(r1 + 1) * s + c0] + t[r0 * s + c0];
    }
}
