namespace UnitSport.Terrain.Format;

/// <summary>
/// Which buildings are housing-estate blocks (#2675, S39): the tall slabs and towers of flats built in one go between 1946 and
/// 1995, Le Lignon, Onex Cité, Meyrin, the Avanchets, Lausanne's 1950s-70s blocks. They get an estate facade (balcony or
/// loggia bands, a canopy over each real door, a plinth) and estate grounds. The rule is keyed by the building, never by
/// the tile, and reads the same facts in both builds: the record's storeys, height, kind and year, the footprint's form,
/// and when the register's entrances are given (<see cref="AddressTile"/>) the doors on it, whose classes and years decide.
/// Over D:'s 626 Vaud and Geneva tiles it gives 464 blocks, 421 slabs and 43 towers (Dec 24); office slabs and
/// hospitals stay out.
/// </summary>
public static class EstateRule
{
    /// <summary>The fewest storeys an estate block has (the register's <c>GASTW</c>).</summary>
    public const int MinStoreys = 8;

    /// <summary>
    /// The least height, m (<see cref="Building.MaxY"/> over <see cref="Building.MinY"/>), of a solid whose register storeys
    /// are under <see cref="UnreliableStoreys"/>: a merged solid carries the storeys of whichever record named it, the
    /// Lignon snake's a shopping centre's 1.
    /// </summary>
    public const float MinHeightM = 24f;

    /// <summary>Under this many register storeys, the storeys say nothing and the height decides.</summary>
    public const int UnreliableStoreys = 3;

    /// <summary>The years estate blocks were built in, first and last.</summary>
    public const int FirstYear = 1946, LastYear = 1995;

    /// <summary>The least share of the doors on the footprint that are flats' (GKLAS 1122, 1130).</summary>
    public const float FlatsShare = 0.6f;

    /// <summary>
    /// Built in one go: the least share of the doors whose year lies within <see cref="OneGoYears"/> of their median. A row of
    /// town houses merged into one solid has doors of many years.
    /// </summary>
    public const float OneGoShare = 0.7f, OneGoYears = 5f;

    /// <summary>A slab is at most this thick, m, and at least this long, m.</summary>
    public const float SlabThickM = 26f, SlabLengthM = 50f;

    /// <summary>A tower's footprint is at most this, m², and its height at least this, m.</summary>
    public const float TowerAreaM2 = 1200f, TowerHeightM = 30f;

    /// <summary>
    /// The most courtyard a block encloses, as a share of its footprint: a city's perimeter block (a ring round a yard) is no
    /// estate block.
    /// </summary>
    public const float MaxCourtyard = 0.15f;

    /// <summary>
    /// With no door's class known (address files of version 1, D:'s today), a solid of another kind than flats is still read as
    /// flats when it holds at least this many doors of other buildings: the Lignon snake, filed under its shopping centre, holds
    /// 73. An office or a hospital has its own one or two.
    /// </summary>
    public const int MinOtherDoors = 4;

    /// <summary>The cell the footprint is measured in, m.</summary>
    public const float CellM = 2f;

    /// <summary>The form of a block.</summary>
    public enum Form : byte { None, Slab, Tower }

    /// <summary>
    /// What the rule reads about one building. <paramref name="Doors"/>: the register doors on its footprint (0 when none are
    /// known: a leaf without addresses); <paramref name="Classed"/> of them with a known class (none in version 1 files),
    /// <paramref name="Flats"/> of those flats'; <paramref name="Others"/> belonging to other buildings than the record's own;
    /// <paramref name="Dated"/> with a known year or period. <paramref name="Year"/>: the dated doors' median, else the
    /// record's (0 unknown); <paramref name="OneGo"/>: the share of dated doors within <see cref="OneGoYears"/> of it.
    /// </summary>
    public readonly record struct Facts(BuildingKind Kind, int Storeys, float HeightM, float AreaM2, float PerimeterM, float CourtyardM2,
        int Doors, int Classed, int Flats, int Others, int Dated, int Year, float OneGo)
    {
        /// <summary>Its mean thickness, m: twice the area over the perimeter (a slab's depth).</summary>
        public float ThickM => PerimeterM > 0f ? 2f * AreaM2 / PerimeterM : 0f;

        /// <summary>Its length along the middle, m: the area over the thickness (a curved slab's whole length).</summary>
        public float LengthM => ThickM > 0f ? AreaM2 / ThickM : 0f;
    }

    /// <summary>Whether a building is tall enough to be measured at all: cheap, from the record alone.</summary>
    public static bool Tall(int storeys, float heightM) => storeys >= MinStoreys || storeys < UnreliableStoreys && heightM >= MinHeightM;

    /// <summary>The block's form, or <see cref="Form.None"/>.</summary>
    public static Form FormOf(in Facts f)
    {
        if (f.AreaM2 <= 0f || f.CourtyardM2 > MaxCourtyard * f.AreaM2) return Form.None;
        if (f.AreaM2 <= TowerAreaM2 && f.HeightM >= TowerHeightM) return Form.Tower;   // a square tower is thin by area over perimeter too
        if (f.ThickM <= SlabThickM && f.LengthM >= SlabLengthM) return Form.Slab;
        return Form.None;
    }

    /// <summary>Whether these facts make an estate block, and its form.</summary>
    public static Form Of(in Facts f)
    {
        if (!Tall(f.Storeys, f.HeightM)) return Form.None;
        // the doors' classes when known; else the record, or a solid holding other buildings' doors
        bool flats = f.Classed > 0 ? f.Flats >= FlatsShare * f.Classed : f.Kind == BuildingKind.Apartment || f.Others >= MinOtherDoors;
        if (!flats) return Form.None;
        // an unknown year does not say otherwise
        if (f.Year != 0 && f.Year is < FirstYear or > LastYear) return Form.None;
        if (f.Dated >= 2 && f.OneGo < OneGoShare) return Form.None;
        return FormOf(f);
    }

    /// <summary>
    /// Measures a building (tile or leaf frame, x east, z south, m) and the register doors on its footprint (within one
    /// <see cref="CellM"/> of it), from <paramref name="entrances"/> when given. A door already counted for another building
    /// is the caller's to leave out.
    /// </summary>
    public static Facts Measure(Building b, IReadOnlyList<Entrance>? entrances = null)
    {
        var cells = Cells(b, out int x0, out int z0, out int w, out int h);
        int area = 0, edge = 0;
        for (int z = 0; z < h; z++)
        for (int x = 0; x < w; x++)
        {
            if (!cells[z * w + x]) continue;
            area++;
            if (x == 0 || !cells[z * w + x - 1]) edge++;
            if (x == w - 1 || !cells[z * w + x + 1]) edge++;
            if (z == 0 || !cells[(z - 1) * w + x]) edge++;
            if (z == h - 1 || !cells[(z + 1) * w + x]) edge++;
        }
        int yard = Courtyard(cells, w, h, area);
        int doors = 0, classed = 0, flats = 0, others = 0;
        List<(int From, int To)>? years = null;
        if (entrances != null)
            foreach (var e in entrances)
            {
                if (!Near(cells, x0, z0, w, h, e.X, e.Z)) continue;
                doors++;
                if (e.Egid != 0 && e.Egid != b.Egid) others++;
                if (e.Class != EntranceClass.Unknown) { classed++; if (e.Class is 1122 or 1130) flats++; }
                if (EntranceYear.Known(e.Year)) (years ??= new()).Add(EntranceYear.Range(e.Year));
            }
        int year = b.YearBuilt;
        float oneGo = 0f;
        if (years is { Count: > 0 })
        {
            // a door's year, or its period's: the period's middle, but "before 1919" counts as 1918 (its middle, 1709, is no year)
            static int Mid((int From, int To) r) => r.From < FirstYear - 400 ? r.To : (r.From + r.To) / 2;
            years.Sort((p, q) => Mid(p).CompareTo(Mid(q)));
            year = Mid(years[years.Count / 2]);
            // with the median: a door whose year or period reaches within OneGoYears of it
            int near = 0;
            foreach (var r in years) if (r.To >= year - OneGoYears && r.From <= year + OneGoYears) near++;
            oneGo = near / (float)years.Count;
        }
        // a staircase outline over-counts a slanted wall by about 1/0.8
        float cell2 = CellM * CellM;
        return new Facts(b.Kind, b.Floors, b.MaxY - b.MinY, area * cell2, edge * CellM * 0.8f, yard * cell2, doors, classed, flats, others,
            years?.Count ?? 0, year, oneGo);
    }

    /// <summary>Measures and judges a building in one call (<see cref="Measure"/> only when it is <see cref="Tall"/>).</summary>
    public static Form Of(Building b, IReadOnlyList<Entrance>? entrances = null) =>
        Tall(b.Floors, b.MaxY - b.MinY) && b.Kind is not (BuildingKind.Sacral or BuildingKind.UnderConstruction)
            ? Of(Measure(b, entrances)) : Form.None;

    /// <summary>Whether any of these buildings is tall enough to be an estate block, so its tile's doors are worth loading.</summary>
    public static bool Wants(IEnumerable<Building> buildings)
    {
        foreach (var b in buildings) if (Tall(b.Floors, b.MaxY - b.MinY)) return true;
        return false;
    }

    /// <summary>
    /// Marks each building's <see cref="Building.Estate"/> from its record and the doors in <paramref name="entrances"/>
    /// (null: none known, the record alone decides), and hands each block its <see cref="Building.EntrancePoints"/>; returns how
    /// many are estate blocks. <paramref name="mains"/>: every other building gets the entrances of its own too (#3267), from those
    /// no block took.
    /// </summary>
    public static int Mark(IList<Building> buildings, IReadOnlyList<Entrance>? entrances, bool mains = false)
    {
        int n = 0;
        foreach (var b in buildings)
        {
            b.Estate = Of(b, entrances);
            b.EntrancePoints = [];
            if (b.Estate != Form.None) n++;
        }
        if (entrances is not { Count: > 0 }) return n;
        var taken = new bool[entrances.Count];
        if (n > 0) GiveEntrances(buildings, entrances, taken);
        if (mains) GiveMains(buildings, entrances, taken);
        return n;
    }

    /// <summary>How far a building's own entrance may lie from the solid's box, m: as far as from the wall it is in (<c>FacadeRuns.EntranceReach</c>).</summary>
    private const float MainReachM = 4f;

    /// <summary>
    /// The street entrances of the buildings that are no estate block (#3267), where their main door stands: those of a building's own
    /// record (the solid that covers it, else the nearest, within <see cref="MainReachM"/> of its box), and for a solid with none of its own
    /// (houses merged under one record) those it covers. In the order of their places, so the register's order moves no door.
    /// </summary>
    private static void GiveMains(IList<Building> buildings, IReadOnlyList<Entrance> entrances, bool[] taken)
    {
        var box = new (float X0, float Z0, float X1, float Z1)[buildings.Count];
        var byEgid = new Dictionary<uint, List<int>>();
        for (int i = 0; i < buildings.Count; i++)
        {
            var b = buildings[i];
            var q = (X0: float.MaxValue, Z0: float.MaxValue, X1: float.MinValue, Z1: float.MinValue);
            if (b.Estate == Form.None)
                for (int k = 0; k + 2 < b.Triangles.Length; k += 3)
                    q = (Math.Min(q.X0, b.Triangles[k]), Math.Min(q.Z0, b.Triangles[k + 2]), Math.Max(q.X1, b.Triangles[k]), Math.Max(q.Z1, b.Triangles[k + 2]));
            box[i] = q;
            if (b.Egid == 0 || b.Estate != Form.None) continue;
            if (!byEgid.TryGetValue(b.Egid, out var same)) byEgid[b.Egid] = same = new();
            same.Add(i);
        }
        var own = new Dictionary<int, List<(float X, float Z)>>();
        var others = new Dictionary<int, List<(float X, float Z)>>();
        for (int k = 0; k < entrances.Count; k++)
        {
            var e = entrances[k];
            if (taken[k] || e.Egid == 0 || TownBlockRule.Secondary(e.Number) || !TownBlockRule.StreetDoor(e)) continue;
            int owner = -1;
            if (byEgid.TryGetValue(e.Egid, out var same))
            {
                float near = MainReachM;
                foreach (int i in same)
                {
                    float off = Off(box[i], e.X, e.Z);
                    if (off >= near) continue;
                    if (off <= 0f && buildings[i].Covers(e.X, e.Z)) { owner = i; break; }
                    (owner, near) = (i, Math.Max(off, 1e-3f));
                }
            }
            bool its = owner >= 0;
            for (int i = 0; i < buildings.Count && owner < 0; i++)
                if (Off(box[i], e.X, e.Z) <= 0f && buildings[i].Covers(e.X, e.Z)) owner = i;
            if (owner < 0) continue;
            var to = its ? own : others;
            if (!to.TryGetValue(owner, out var list)) to[owner] = list = new();
            if (!list.Contains((e.X, e.Z))) list.Add((e.X, e.Z));
        }
        foreach (var (i, list) in others) own.TryAdd(i, list);
        foreach (var (i, list) in own)
        {
            list.Sort();
            buildings[i].EntrancePoints = list.SelectMany(p => new[] { p.X, p.Z }).ToArray();
        }

        static float Off((float X0, float Z0, float X1, float Z1) q, float x, float z) =>
            Math.Max(Math.Max(q.X0 - x, x - q.X1), Math.Max(q.Z0 - z, z - q.Z1));
    }

    /// <summary>
    /// The street entrances of each estate block: those its footprint covers, else those within a cell of it that no other
    /// building covers. One a street and number; none of a property's secondary buildings (<see cref="TownBlockRule.Secondary"/>).
    /// </summary>
    private static void GiveEntrances(IList<Building> buildings, IReadOnlyList<Entrance> entrances, bool[] taken)
    {
        var cells = new Dictionary<int, (bool[] In, int X0, int Z0, int W, int H)>();
        for (int i = 0; i < buildings.Count; i++)
            if (buildings[i].Estate != Form.None) cells[i] = (Cells(buildings[i], out int x0, out int z0, out int w, out int h), x0, z0, w, h);
        var points = new Dictionary<int, List<float>>();
        var seen = new HashSet<(int, ushort, string)>();
        for (int k = 0; k < entrances.Count; k++)
        {
            var e = entrances[k];
            if (e.Egid == 0 || TownBlockRule.Secondary(e.Number) || !TownBlockRule.StreetDoor(e)) continue;
            int owner = -1;
            bool covered = false;
            foreach (var (i, c) in cells)
            {
                if (!Near(c.In, c.X0, c.Z0, c.W, c.H, e.X, e.Z)) continue;
                covered = buildings[i].Covers(e.X, e.Z);
                if (covered || owner < 0) owner = i;
                if (covered) break;
            }
            if (owner < 0 || !covered && CoveredByOther(owner, e.X, e.Z)) continue;
            taken[k] = true;
            if (!seen.Add((owner, e.Street, e.Number))) continue;
            if (!points.TryGetValue(owner, out var list)) points[owner] = list = new();
            list.Add(e.X); list.Add(e.Z);
        }
        foreach (var (i, list) in points) buildings[i].EntrancePoints = list.ToArray();

        bool CoveredByOther(int owner, float x, float z)
        {
            for (int i = 0; i < buildings.Count; i++) if (i != owner && buildings[i].Covers(x, z)) return true;
            return false;
        }
    }

    /// <summary>
    /// A block's entrances as one word, for what is stored about its doors: "" with none, else their number and a hash (FNV-1a) of where they
    /// stand, to 10 cm. A rebuilt tile that gains, loses or moves one has other doors behind the same names.
    /// </summary>
    public static string EntrancePrint(Building b)
    {
        if (b.EntrancePoints.Length == 0) return "";
        uint h = 2166136261;
        foreach (float p in b.EntrancePoints)
        {
            int dm = (int)MathF.Round(p * 10f);
            for (int k = 0; k < 4; k++) { h ^= (byte)(dm >> (8 * k)); h *= 16777619; }
        }
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{b.EntrancePoints.Length / 2}:{h:x8}");
    }

    /// <summary>The footprint as cells of <see cref="CellM"/>: a cell is in when its centre lies in one of the solid's triangles, seen from above.</summary>
    private static bool[] Cells(Building b, out int x0, out int z0, out int w, out int h)
    {
        var t = b.Triangles;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int k = 0; k + 2 < t.Length; k += 3)
        {
            minX = Math.Min(minX, t[k]); maxX = Math.Max(maxX, t[k]);
            minZ = Math.Min(minZ, t[k + 2]); maxZ = Math.Max(maxZ, t[k + 2]);
        }
        if (t.Length < 9) { x0 = z0 = 0; w = h = 1; return new bool[1]; }
        x0 = (int)MathF.Floor(minX / CellM) - 1; z0 = (int)MathF.Floor(minZ / CellM) - 1;
        w = (int)MathF.Floor(maxX / CellM) - x0 + 2; h = (int)MathF.Floor(maxZ / CellM) - z0 + 2;
        var cells = new bool[w * h];
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            float ax = t[k], az = t[k + 2], bx = t[k + 3], bz = t[k + 5], cx = t[k + 6], cz = t[k + 8];
            float den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
            if (MathF.Abs(den) < 1e-6f) continue;   // a wall, seen edge-on from above
            int i0 = (int)MathF.Floor(Math.Min(ax, Math.Min(bx, cx)) / CellM) - x0, i1 = (int)MathF.Floor(Math.Max(ax, Math.Max(bx, cx)) / CellM) - x0;
            int j0 = (int)MathF.Floor(Math.Min(az, Math.Min(bz, cz)) / CellM) - z0, j1 = (int)MathF.Floor(Math.Max(az, Math.Max(bz, cz)) / CellM) - z0;
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                if (cells[j * w + i]) continue;
                float px = (i + x0 + 0.5f) * CellM, pz = (j + z0 + 0.5f) * CellM;
                float l1 = ((bz - cz) * (px - cx) + (cx - bx) * (pz - cz)) / den, l2 = ((cz - az) * (px - cx) + (ax - cx) * (pz - cz)) / den;
                if (l1 >= 0f && l2 >= 0f && l1 + l2 <= 1f) cells[j * w + i] = true;
            }
        }
        return cells;
    }

    /// <summary>The cells the footprint encloses: neither in it nor reachable from the grid's border.</summary>
    private static int Courtyard(bool[] cells, int w, int h, int area)
    {
        var outside = new bool[cells.Length];
        var stack = new Stack<int>();
        stack.Push(0); outside[0] = true;   // the grid has an empty ring round the footprint
        int reached = 1;
        while (stack.Count > 0)
        {
            int c = stack.Pop(), x = c % w, z = c / w;
            Visit(x - 1, z); Visit(x + 1, z); Visit(x, z - 1); Visit(x, z + 1);
        }
        return cells.Length - area - reached;

        void Visit(int x, int z)
        {
            if (x < 0 || z < 0 || x >= w || z >= h) return;
            int c = z * w + x;
            if (cells[c] || outside[c]) return;
            outside[c] = true; reached++; stack.Push(c);
        }
    }

    /// <summary>Whether a point lies on the footprint or within one cell of it.</summary>
    private static bool Near(bool[] cells, int x0, int z0, int w, int h, float px, float pz)
    {
        int i = (int)MathF.Floor(px / CellM) - x0, j = (int)MathF.Floor(pz / CellM) - z0;
        for (int dj = -1; dj <= 1; dj++)
        for (int di = -1; di <= 1; di++)
        {
            int x = i + di, z = j + dj;
            if (x >= 0 && z >= 0 && x < w && z < h && cells[z * w + x]) return true;
        }
        return false;
    }
}
