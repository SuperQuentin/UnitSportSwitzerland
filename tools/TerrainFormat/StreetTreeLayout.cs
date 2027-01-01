namespace UnitSport.Terrain.Format;

/// <summary>What a street tree stands in at its foot.</summary>
public enum TreePit : byte
{
    /// <summary>Nothing: a garden, a park, a verge.</summary>
    None = 0,
    /// <summary>A cast-iron grate flush with the sidewalk in a frame (city centres, old towns).</summary>
    Grate = 1,
    /// <summary>A square of bare soil behind a low granite edging (residential streets).</summary>
    Soil = 2,
}

/// <summary>Where a street tree came from.</summary>
public enum StreetTreeSource : byte
{
    /// <summary>Planted by the class on a kerb the data leaves bare.</summary>
    Kerb = 0,
    /// <summary>An OSM tree (<see cref="StreetTreeFormat"/>).</summary>
    Osm = 1,
    /// <summary>A tree of the tile's own list (TLM's surveyed singles, planters): only its pit and trunk are added.</summary>
    Tile = 2,
    /// <summary>Planted down a median between two carriageways.</summary>
    Median = 3,
}

/// <summary>
/// One street tree (#2289): its foot (tile-local; <see cref="Y"/> NaN for an OSM tree off the sidewalk: the ground's, filled by
/// the caller), what it is, its pit, whether the plan draws it (a tile's own tree is drawn already) and the kerb's direction.
/// </summary>
public readonly record struct StreetTree(float X, float Y, float Z, StreetTreeSpecies Species, float Height, TreePit Pit, bool Draw,
    StreetTreeSource Source, float AlongX, float AlongZ)
{
    /// <summary>A tree in a pit on the sidewalk, or down a median, has a trunk that collides.</summary>
    public bool Collides => Pit != TreePit.None || Source == StreetTreeSource.Median;
}

/// <summary>
/// An OSM tree in a tile's frame (x east, z south). <see cref="Own"/> false: a neighbour leaf's tree inside a leaf's stand-in square
/// (#2879), planted by its own leaf; here it only keeps the kerb fill and the rows off its place, never drawn or collided twice.
/// </summary>
public readonly record struct OsmTree(float X, float Z, StreetTreeSpecies Species, float Height, bool Row, bool Own = true);

/// <summary>
/// A tile's street trees (#2289, street life S5 of #2250), on the kerb slots the street lights were taken from, after them, so a
/// tree never stands on a lamp, a door, a driveway, a stop, a crossing, a junction corner or a parking bay
/// (<see cref="KerbSlots"/>). Godot-free and a function of the tile's roads, buildings, doors, its own trees and the OSM list, so
/// every peer and the server plant the same trees.
/// <list type="number">
/// <item><b>Data first.</b> An OSM tree within <see cref="SameTree"/> of one of the tile's own (TLM's surveyed singles, the
/// forest scatter) is that tree; one in a building is dropped; one just on the drawn carriageway (the data's kerb and ours differ
/// by a metre or two) is moved onto the sidewalk, one deeper in the road dropped. A data tree on a sidewalk gets a pit and a
/// trunk; the rest stand on the ground as before.</item>
/// <item><b>Kerb fill.</b> Where a kerb line of a two-lane or wider street carries no data trees, trees by the class
/// (<see cref="SpacingFor"/>): planes and limes in city centres, smaller trees on residential streets, none in old towns,
/// suburbs or villages (front gardens and squares carry their own), on sidewalks at least <see cref="MinSidewalk"/> wide, kept
/// <see cref="LampClear"/> from every lamp.</item>
/// </list>
/// Sources and what is assumed: <c>docs/notes/world/street-trees.md</c>.
/// </summary>
public static class StreetTreeLayout
{
    /// <summary>An OSM tree this close to one of the tile's own trees is the same tree.</summary>
    public const float SameTree = 2.5f;

    /// <summary>An OSM tree at most this far onto the drawn carriageway is moved onto the sidewalk; deeper, dropped.</summary>
    public const float SnapIn = 2.5f;

    /// <summary>A kerb tree stands at least this far from a lamp's foot (its crown clear of the lamp's head).</summary>
    public const float LampClear = 3.4f;

    /// <summary>A tree pit's side (a grate or a soil square), and its centre's distance from the kerb.</summary>
    public const float PitSize = 1.4f, PitFromKerb = 0.9f;

    /// <summary>A sidewalk this wide takes a pit and still leaves 1.5 m to walk.</summary>
    public const float MinSidewalk = PitFromKerb + PitSize * 0.5f + 1.5f;

    /// <summary>The carriageway a kerb fill needs: two lanes.</summary>
    public const float MinCarriageway = 7f;

    /// <summary>A kerb line with at least this many data trees on or at its sidewalk (or one every <see cref="DataEvery"/>) is the data's avenue.</summary>
    public const int DataTrees = 2;

    public const float DataEvery = 60f;

    /// <summary>The kerb fill's spacing by settlement class (0: none).</summary>
    public static float SpacingFor(SettlementClass c) => c switch
    {
        SettlementClass.CityCentre => 10f,
        SettlementClass.CityResidential => 12f,
        _ => 0f,
    };

    /// <summary>The pit a sidewalk tree gets by its class.</summary>
    public static TreePit PitFor(SettlementClass c) => c is SettlementClass.CityCentre or SettlementClass.OldTown ? TreePit.Grate : TreePit.Soil;

    /// <summary>A species' usual height in a street (m).</summary>
    public static float UsualHeight(StreetTreeSpecies s) => s switch
    {
        StreetTreeSpecies.Plane => 18f,
        StreetTreeSpecies.Lime => 14f,
        StreetTreeSpecies.Maple => 12f,
        StreetTreeSpecies.Chestnut => 14f,
        StreetTreeSpecies.Small => 7.5f,
        StreetTreeSpecies.Conifer => 14f,
        _ => 11f,
    };

    /// <summary>The tree kinds of a tile's tree list (<see cref="TreeInstance.Kind"/>; 0-3 are the pipeline's) a street tree is drawn as.</summary>
    public const byte KindPlane = 4, KindLime = 5, KindMaple = 6, KindChestnut = 7, KindSmall = 8, KindStreetBroadleaf = 9, KindStreetConifer = 10;

    /// <summary>How wide a tree is drawn, any kind: its crown's radius over its height.</summary>
    public static float Slenderness(byte kind) => kind switch
    {
        1 => 0.42f,   // shrub
        2 => 0.34f,   // fruit tree — small and dense
        3 => 0.40f,   // solitary broadleaf — wide, nothing crowding it
        // street trees (#2289): planes spread widest, limes dense and rounded, small trees compact
        KindPlane => 0.42f,
        KindLime => 0.36f,
        KindMaple => 0.38f,
        KindChestnut => 0.40f,
        KindSmall => 0.40f,
        KindStreetBroadleaf => 0.38f,
        _ => 0.26f,   // conifer
    };

    /// <summary>The tree kind a species is drawn as (a conifer looks as the forest's; its own kind says it is one, for a valley forest's tree need not be: <see cref="TreeKinds"/>).</summary>
    public static byte KindOf(StreetTreeSpecies s) => s switch
    {
        StreetTreeSpecies.Plane => KindPlane,
        StreetTreeSpecies.Lime => KindLime,
        StreetTreeSpecies.Maple => KindMaple,
        StreetTreeSpecies.Chestnut => KindChestnut,
        StreetTreeSpecies.Small => KindSmall,
        StreetTreeSpecies.Conifer => KindStreetConifer,
        _ => KindStreetBroadleaf,
    };

    /// <summary>
    /// The species a kerb fill plants on a street: one per street, as avenues are, from what continues across tile edges (its
    /// class and carriageway width): planes on a city centre's boulevard (12 m or more), limes on its other streets, maples on a
    /// wide residential street, small trees on the rest.
    /// </summary>
    public static StreetTreeSpecies FillSpecies(SettlementClass c, float carriageway) => c switch
    {
        SettlementClass.CityCentre => carriageway >= 12f ? StreetTreeSpecies.Plane : StreetTreeSpecies.Lime,
        _ => carriageway >= 9f ? StreetTreeSpecies.Maple : StreetTreeSpecies.Small,
    };

    /// <summary>The kerb fill's request: the class's spacing, both sides, a pit's room from the kerb, the lines <paramref name="lines"/> lets through.</summary>
    public static SlotRequest Request(Func<KerbSlots.KerbLine, bool> lines) => new(SlotKind.Tree, 10f)
    {
        SpacingFor = SpacingFor,
        Radius = PitSize * 0.5f + 0.1f,
        FromKerb = PitFromKerb,
        NeedsSidewalk = true,
        Walkway = 1.5f,
        JunctionClear = 6f,
        Slide = 2f,
        Sides = SlotSides.Both,
        Lines = lines,
        Roads = c => c is RoadClass.Major or RoadClass.Road or RoadClass.Minor,
    };

    /// <summary>
    /// The street trees on <paramref name="slots"/> (the lamps already taken): <paramref name="tileTrees"/> the tile's own list,
    /// <paramref name="osm"/> the OSM trees in the tile's frame, <paramref name="inBuilding"/> (x, z) whether a solid stands there.
    /// </summary>
    public static List<StreetTree> Plan(KerbSlots slots, IReadOnlyList<TreeInstance>? tileTrees, IReadOnlyList<OsmTree>? osm,
        Func<float, float, bool>? inBuilding, SettlementMap? map, RoadTile? roads = null)
    {
        var trees = new List<StreetTree>();
        var perLine = new int[slots.Lines.Count];
        var own = new TreeHash(tileTrees);

        // the lamps' crowns clear: every lamp keeps trees off a wider circle than its pole's
        foreach (var s in slots.Taken)
            if (s.Kind == SlotKind.Lamp) slots.Block(s.X, s.Z, LampClear - (PitSize * 0.5f + 0.1f));

        // the tile's own trees on a sidewalk: a pit and a trunk; every one near a kerb kept clear of the fill
        if (tileTrees != null)
            foreach (var t in tileTrees)
            {
                if (slots.Nearest(t.X, t.Z, 8f) is not { } at) continue;
                if (at.Across > -1f && at.Across <= at.Point.WalkTo + 1f) perLine[at.Line]++;
                slots.Block(t.X, t.Z, 2.5f);
                if (at.OnSidewalk && !slots.OnDrawnRoad(t.X, t.Z))
                    trees.Add(new StreetTree(t.X, t.Y, t.Z, StreetTreeSpecies.Broadleaf, t.Height, PitFor(ClassAt(map, t.X, t.Z)), false,
                        StreetTreeSource.Tile, -at.AZ, at.AX));
            }

        // OSM's trees, the same tree once
        if (osm != null)
            foreach (var o in osm)
            {
                if (o.X < 0 || o.X >= ChunkFormat.TileSizeM || o.Z < 0 || o.Z >= ChunkFormat.TileSizeM) continue;
                if (own.Near(o.X, o.Z, SameTree)) continue;
                if (inBuilding?.Invoke(o.X, o.Z) == true) continue;
                float x = o.X, z = o.Z, y = float.NaN;
                var pit = TreePit.None;
                float alongX = 0, alongZ = 0;
                if (slots.Nearest(x, z, 10f) is { } at)
                {
                    if (at.Across < 0)
                    {
                        // on our carriageway: a sidewalk tree the data puts a metre or two off; deeper in, a tree we cannot place
                        if (at.Across < -SnapIn || !at.HasSidewalk || at.Point.WalkTo - at.Point.WalkFrom < PitFromKerb + PitSize * 0.5f + 0.5f) continue;
                        (x, z) = at.At(at.Point.WalkFrom + PitFromKerb);
                    }
                    var place = at.Across < 0 ? at with { Across = at.Point.WalkFrom + PitFromKerb } : at;
                    if (place.OnSidewalk)
                    {
                        y = place.SidewalkY;
                        pit = PitFor(ClassAt(map, x, z));
                    }
                    if (place.Across > -1f && place.Across <= place.Point.WalkTo + 1f) perLine[at.Line]++;
                    alongX = -at.AZ; alongZ = at.AX;
                    slots.Block(x, z, 2.5f);
                }
                if (!o.Own) continue;   // its own leaf plants it (#2879)
                if (slots.OnDrawnRoad(x, z)) continue;   // where the road as drawn runs (#3335): not snapped, not planted
                float h = o.Height > 0 ? o.Height : UsualHeight(o.Species) * Vary(x, z);
                trees.Add(new StreetTree(x, y, z, o.Species, h, pit, true, StreetTreeSource.Osm, alongX, alongZ));
            }

        // the kerb fill where the data has no avenue
        var widths = slots.Chains.Select(c => c.Width).ToArray();
        var lines = slots.Lines;
        var index = new Dictionary<KerbSlots.KerbLine, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < lines.Count; i++) index[lines[i]] = i;
        var req = Request(line =>
        {
            int n = perLine[index[line]];
            return widths[line.Chain] >= MinCarriageway && n < DataTrees && n * DataEvery < line.Length;
        });
        foreach (var s in slots.Take(req))
        {
            var species = FillSpecies(s.Class, widths[ChainOf(slots, s)]);
            trees.Add(new StreetTree(s.X, s.Y, s.Z, species, UsualHeight(species) * Vary(s.X, s.Z), PitFor(s.Class), true,
                StreetTreeSource.Kerb, s.AlongX, s.AlongZ));
        }
        Medians(slots, roads, own, inBuilding, map, perLine, trees);
        return trees;
    }

    /// <summary>A median between two carriageways this wide (kerb to kerb) is planted, every <see cref="MedianSpacing"/>.</summary>
    public const float MedianMin = 2.5f, MedianMax = 12f, MedianSpacing = 12f;

    /// <summary>
    /// The planted medians: where a kerb line of a city street faces another carriageway's kerb <see cref="MedianMin"/> to
    /// <see cref="MedianMax"/> away across ground no road, rail or building crosses, a row of trees down the strip's middle (on
    /// the lower of the two kerb lines' chains only, so a median is planted once). No pit (grass or a planted bed), but the
    /// trunk collides: a car leaving the road meets it.
    /// </summary>
    private static void Medians(KerbSlots slots, RoadTile? roads, TreeHash own, Func<float, float, bool>? inBuilding, SettlementMap? map,
        int[] perLine, List<StreetTree> trees)
    {
        var lines = slots.Lines;
        var centrelines = roads != null ? new SegmentHash(roads) : null;
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            if (line.Class is not (RoadClass.Major or RoadClass.Road) || line.Length < MedianSpacing * 2 || perLine[li] > 0) continue;
            for (float st = MedianSpacing * 0.5f; st < line.Length - 2f; st += MedianSpacing)
            {
                // the kerb here and the way out from it
                if (!KerbAt(slots, li, st, out var kx, out var kz, out var ax, out var az, out var y)) continue;
                var cls = map?.At(kx, kz) ?? SettlementClass.OpenCountry;
                if (SpacingFor(cls) <= 0) continue;
                // the facing kerb: the first point out where another chain's kerb line is underfoot
                float width = 0;
                int other = -1;
                for (float d = 1f; d <= MedianMax + 0.5f; d += 1f)
                {
                    if (slots.Nearest(kx + ax * d, kz + az * d, 0.6f) is { } at && lines[at.Line].Chain != line.Chain)
                    {
                        if (at.AX * ax + at.AZ * az > -0.8f) break;   // a cross street's kerb, not a facing carriageway
                        width = d;
                        other = at.Line;
                        break;
                    }
                }
                if (other < 0 || width < MedianMin || lines[other].Chain < line.Chain) continue;
                float mx = kx + ax * width * 0.5f, mz = kz + az * width * 0.5f;
                if (slots.NearJunction(mx, mz, 6f) || !slots.IsClear(mx, mz, 1.5f) || own.Near(mx, mz, 4f)) continue;
                if (inBuilding?.Invoke(mx, mz) == true) continue;
                if (centrelines != null && centrelines.Crosses(kx + ax * 0.3f, kz + az * 0.3f, kx + ax * (width - 0.3f), kz + az * (width - 0.3f))) continue;
                var species = FillSpecies(cls, slots.Chains[line.Chain].Width + width);
                trees.Add(new StreetTree(mx, y, mz, species, UsualHeight(species) * Vary(mx, mz), TreePit.None, true,
                    StreetTreeSource.Median, -az, ax));
                slots.Block(mx, mz, 1.5f);
            }
        }
    }

    private static bool KerbAt(KerbSlots slots, int line, float station, out float x, out float z, out float ax, out float az, out float y)
    {
        var l = slots.Lines[line];
        var st = l.Stations;
        int i = Array.BinarySearch(st, station);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, st.Length - 2);
        float seg = st[i + 1] - st[i], t = seg > 1e-5f ? Math.Clamp((station - st[i]) / seg, 0, 1) : 0;
        var a = l.Points[i];
        var b = l.Points[i + 1];
        float L(float u, float v) => u + (v - u) * t;
        ax = L(a.AX, b.AX); az = L(a.AZ, b.AZ);
        float n = MathF.Sqrt(ax * ax + az * az);
        x = z = y = 0;
        if (n < 1e-4f) return false;
        ax /= n; az /= n;
        float kerb = L(a.Kerb, b.Kerb);
        x = L(a.CX, b.CX) + ax * kerb;
        z = L(a.CZ, b.CZ) + az * kerb;
        // a median's ground: its sidewalk's top where it has one, else the street's edge
        y = L(a.CY, b.CY) + (MathF.Min(a.WalkTo, b.WalkTo) > 0.3f ? MathF.Min(a.WalkHeight, b.WalkHeight) : 0f);
        return true;
    }

    /// <summary>A road tile's centrelines (every class: streets, paths, rails, trams) hashed for "does one cross this stretch".</summary>
    private sealed class SegmentHash
    {
        private readonly Dictionary<long, List<(float AX, float AZ, float BX, float BZ)>> _cells = new();
        private const float Cell = 16f;

        public SegmentHash(RoadTile roads)
        {
            foreach (var seg in roads.Segments)
            {
                var p = seg.Points;
                for (int i = 0; i + 5 < p.Length; i += 3)
                {
                    float ax = p[i], az = p[i + 2], bx = p[i + 3], bz = p[i + 5];
                    int c0 = (int)MathF.Floor(MathF.Min(ax, bx) / Cell), c1 = (int)MathF.Floor(MathF.Max(ax, bx) / Cell);
                    int r0 = (int)MathF.Floor(MathF.Min(az, bz) / Cell), r1 = (int)MathF.Floor(MathF.Max(az, bz) / Cell);
                    if ((c1 - c0 + 1) * (r1 - r0 + 1) > 64) continue;
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++)
                        {
                            long key = ((long)r << 32) ^ (uint)c;
                            if (!_cells.TryGetValue(key, out var l)) _cells[key] = l = new();
                            l.Add((ax, az, bx, bz));
                        }
                }
            }
        }

        /// <summary>Whether a centreline crosses the stretch (x0, z0)-(x1, z1).</summary>
        public bool Crosses(float x0, float z0, float x1, float z1)
        {
            int c0 = (int)MathF.Floor(MathF.Min(x0, x1) / Cell), c1 = (int)MathF.Floor(MathF.Max(x0, x1) / Cell);
            int r0 = (int)MathF.Floor(MathF.Min(z0, z1) / Cell), r1 = (int)MathF.Floor(MathF.Max(z0, z1) / Cell);
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                    if (_cells.TryGetValue(((long)r << 32) ^ (uint)c, out var l))
                        foreach (var (ax, az, bx, bz) in l)
                            if (Intersect(x0, z0, x1, z1, ax, az, bx, bz)) return true;
            return false;
        }

        private static bool Intersect(float px, float pz, float qx, float qz, float ax, float az, float bx, float bz)
        {
            static float Cross(float ox, float oz, float ux, float uz, float vx, float vz) => (ux - ox) * (vz - oz) - (uz - oz) * (vx - ox);
            float d1 = Cross(ax, az, bx, bz, px, pz), d2 = Cross(ax, az, bx, bz, qx, qz);
            float d3 = Cross(px, pz, qx, qz, ax, az), d4 = Cross(px, pz, qx, qz, bx, bz);
            return (d1 > 0) != (d2 > 0) && (d3 > 0) != (d4 > 0);
        }
    }

    private static int ChainOf(KerbSlots slots, in KerbSlot s) =>
        slots.Nearest(s.KerbX, s.KerbZ, 0.5f) is { } at ? slots.Lines[at.Line].Chain : 0;

    private static SettlementClass ClassAt(SettlementMap? map, float x, float z) => map?.At(x, z) ?? SettlementClass.CityResidential;

    /// <summary>A tree's height factor, 0.85-1.15, from its place (the same on every peer).</summary>
    public static float Vary(float x, float z)
    {
        uint h = (uint)((int)MathF.Floor(x * 4f) * 73856093) ^ (uint)((int)MathF.Floor(z * 4f) * 19349663);
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return 0.85f + (h & 0xffff) / 65535f * 0.3f;
    }

    /// <summary>The tile's own trees hashed by 8 m cells for "is one this close".</summary>
    private sealed class TreeHash
    {
        private readonly Dictionary<long, List<(float X, float Z)>> _cells = new();

        public TreeHash(IReadOnlyList<TreeInstance>? trees)
        {
            if (trees == null) return;
            foreach (var t in trees)
            {
                long key = Key((int)MathF.Floor(t.X / 8f), (int)MathF.Floor(t.Z / 8f));
                if (!_cells.TryGetValue(key, out var l)) _cells[key] = l = new List<(float, float)>(2);
                l.Add((t.X, t.Z));
            }
        }

        public bool Near(float x, float z, float r)
        {
            int cx = (int)MathF.Floor(x / 8f), cz = (int)MathF.Floor(z / 8f);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (_cells.TryGetValue(Key(cx + dx, cz + dz), out var l))
                        foreach (var (tx, tz) in l)
                            if ((tx - x) * (tx - x) + (tz - z) * (tz - z) < r * r) return true;
            return false;
        }

        private static long Key(int c, int r) => ((long)r << 32) ^ (uint)c;
    }
}
