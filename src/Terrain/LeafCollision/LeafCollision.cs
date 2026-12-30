using System.Collections.Concurrent;
using Godot;
using UnitSport.Terrain.Construction;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// A leaf's collision, ready to cut into patches (#1511, G2 C2; G1 found a separate height field misses 2 cm, so
/// collision is the mesh's own triangles). A patch is a level-<see cref="PatchLevel"/> cube cell, 128 × 128 lattice
/// cells (~150 m), a sixteenth of a leaf: its ground triangles (the leaf's, split as the drawn mesh is, along
/// (i, j)–(i+1, j+1), front faces up; hole quads left out) clamped to the road blend (<see cref="LeafRoadBlend"/>,
/// clearance 0), plus every road and building face whose middle lies in it: the same builders the LV95 tiles' collision
/// uses (bridge decks, walls, railings, islands, signs, masts, car parks, signals, sidewalks and kerbs; buildings'
/// shells and footings; since #1510 the doors' garage links and stoops and the building sites' shells and offices, from
/// the leaf's stand-in tile, <see cref="LeafStand"/>). Faces are in the leaf's anchor frame (x east, y up, z south).
/// </summary>
public sealed class LeafCollision
{
    /// <summary>A patch's level: two below the leaf's, 128 of its 512 cells a side.</summary>
    public const int PatchLevel = CollisionPatches.PatchLevel;

    /// <summary>Patches a leaf side.</summary>
    public const int PerSide = 1 << (PatchLevel - LeafFrames.LeafLevel);

    private readonly int _n, _cells;
    private readonly float[] _vertices;
    private readonly HashSet<int>? _holes;
    /// <summary>The cells reaching into a building site's pit: their ground comes as faces, cut (#1653).</summary>
    private readonly HashSet<int>? _pitCells;
    private readonly List<Vector3>[] _faces;
    /// <summary>
    /// Per patch, the buildings' faces (shells, footings, garage links, stoops, the sites' shells and offices, #1704): a body
    /// of their own, as a flat tile's <c>BuildingBody</c>, so an open doorway lets a walker through them and not the ground.
    /// </summary>
    private readonly List<Vector3>[] _buildings;

    public CubeKey Leaf { get; }

    private LeafCollision(CubeKey leaf, int n, float[] vertices, HashSet<int>? holes, HashSet<int>? pitCells, List<Vector3>[] faces,
        List<Vector3>[] buildings, LeafRoadBlend.Bands? bands, LeafStand stand, float[] bare)
    {
        Leaf = leaf;
        (_n, _cells, _vertices, _holes, _pitCells, _faces, _buildings) = (n, n - 1, vertices, holes, pitCells, faces, buildings);
        (Bands, Stand, Bare) = (bands, stand, bare);
    }

    /// <summary>The road blend's bands (null: no road reaches the leaf): the drawn ground takes them at the visual clearance.</summary>
    public LeafRoadBlend.Bands? Bands { get; }

    /// <summary>The leaf as its stand-in tile: grid, records, sites and doors (#1510).</summary>
    public LeafStand Stand { get; }

    /// <summary>The lattice squares with no ground: the leaf's own holes and those its tunnel mouths open (#3515); the drawn mesh leaves out the same.</summary>
    public IReadOnlySet<int>? Holes => _holes;

    /// <summary>The lattice vertices before the blend (the town paving graded, #2673).</summary>
    public float[] Bare { get; }

    /// <summary>
    /// How far the paving grade moved each lattice vertex it moved (index to metres up; null: none moved, #2673): what was
    /// placed on the leaf's own heights (its trees) follows the graded ground by it.
    /// </summary>
    public Dictionary<int, float>? PavingLift { get; private init; }

    /// <summary>The lattice vertices as the patches hold them (blended), x y z a vertex, row-major from the south-west.</summary>
    public ReadOnlySpan<float> Vertices => _vertices;

    /// <summary>Vertices a side.</summary>
    public int Side => _n;

    /// <summary>
    /// <c>--nopavinggrade</c>: the town paving as the preprocessor laid it, ungraded (#2673): the way back, and the "before"
    /// of a pair of pictures. Every peer must agree on it, as on the ground. Set only by <c>--pavingdoorcheck</c>, which
    /// prepares the same leaves both ways in one run.
    /// </summary>
    public static bool NoPavingGrade { get; set; } = Core.CmdArgs.Has("--nopavinggrade");

    /// <summary>
    /// What preparing the leaves costs on their workers, and the paving grade's share of it (#2673): a line in the log every
    /// <see cref="CostEvery"/> leaves.
    /// </summary>
    private static class Cost
    {
        private static long _leaves, _all, _grade;
        public const int CostEvery = 50;

        public static void Add(long all, long grade)
        {
            long n = Interlocked.Increment(ref _leaves);
            long a = Interlocked.Add(ref _all, all), g = Interlocked.Add(ref _grade, grade);
            if (n % CostEvery != 0) return;
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            GD.Print($"[earth] leaves prepared: {n}, {a * ms / n:F0} ms a leaf on its worker, the paving grade {g * ms / n:F1} ms of it ({100.0 * g / Math.Max(1, a):F1} %, #2673: "
                + $"footprints {LeafPaving.FootprintTicks * ms / n:F1}, lattice {LeafPaving.LatticeTicks * ms / n:F1}, bands {LeafPaving.BandTicks * ms / n:F1}, grade {LeafPaving.GradeTicks * ms / n:F1} ms; "
                + $"the plan's own ground {LeafStand.PlanTicks * ms / n:F1} ms, {100.0 * (g + LeafStand.PlanTicks) / Math.Max(1, a):F1} % with it)");
        }
    }

    /// <summary>
    /// A leaf's collision from its content (heights needed; roads, holes and buildings when it has them) and its
    /// neighbours' roads (for the blend at its edges; null: its own only).
    /// </summary>
    public static LeafCollision Prepare(CubeLeafContent leaf, Func<CubeKey, RoadTile?>? neighbourRoads, LeafFrames? frames = null,
        Stadiums.StadiumLeaves? stadiums = null, LeafPiers? piers = null, bool drawn = true, Func<CubeKey, CubeLeafContent?>? neighbours = null)
    {
        var heights = leaf.Heights ?? throw new ArgumentException($"leaf {leaf.Key} has no heights");
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        int n = (1 << heights.Bits) + 1;
        var bands = LeafRoadBlend.For(leaf.Key, leaf.Roads, neighbourRoads);
        // the town paving graded into the bare ground (#2673), so all that follows (collision, stand-in, drawn) starts from it
        var vertices0 = CubeGeometry.Vertices(leaf.Key, heights.Bits, heights.Heights);
        long graded = System.Diagnostics.Stopwatch.GetTimestamp();
        var bare = NoPavingGrade ? vertices0 : LeafPaving.Grade(leaf, vertices0, n, bands, neighbours);
        graded = System.Diagnostics.Stopwatch.GetTimestamp() - graded;
        // the roads blended, then the sites' pads graded over them (#1731): the ground as walked on, what the stand-in's grid
        // is made from (#1704); the drawn mesh does the same at its own clearance
        var stand = LeafStand.Make(leaf, bare, n, v => { if (bands != null) LeafRoadBlend.Apply(v, bands, 0, leaf.Floored); }, drawn,
            ReferenceEquals(bare, vertices0) ? null : vertices0, bands is null ? null : (x, z) => LeafRoadBlend.UnderRoad(bands, x, z));
        var vertices = stand.Walked;

        var faces = new List<Vector3>[PerSide * PerSide];
        var buildingFaces = new List<Vector3>[PerSide * PerSide];
        for (int p = 0; p < faces.Length; p++) (faces[p], buildingFaces[p]) = (new(), new());
        var all = new List<Vector3>();
        if (leaf.Roads is { } roads)
            // the decks both ways round (#1736): the flat world's road cells collide their backs (BackfaceCollision), a patch's
            // shape is one-sided, and a walker on a Steg fell through Nyon's
            all.AddRange([.. LeafStand.BothWindings(RoadMeshBuilder.BuildBridgeCollisionFaces(roads)), .. RoadWallBuilder.BuildCollisionFaces(roads),
                .. RailingBuilder.BuildCollisionFaces(roads), .. IslandBuilder.BuildCollisionFaces(roads),
                .. RoadSignBuilder.BuildCollisionFaces(roads), .. CatenaryBuilder.BuildCollisionFaces(roads),
                .. ParkingBuilder.BuildCollisionFaces(roads), .. StopBuilder.BuildCollisionFaces(roads), .. Rail.RailPlatformBuilder.BuildCollisionFaces(roads), .. SignalBuilder.BuildCollisionFaces(roads),
                .. RoadStreetBuilder.BuildCollisionFaces(roads)]);
        // the buildings' shells with their footings on the grid, and what C2 left to the doors: in the stand-in tile, moved back
        var tileFaces = new List<Vector3>(stand.ExtraFaces);
        if (stand.Buildings != null) tileFaces.AddRange(BuildingMeshBuilder.BuildCollisionFaces(stand.Buildings, stand.Grid));
        var shells = new List<Vector3>(tileFaces.Count);
        foreach (var p in tileFaces) shells.Add(LeafStand.ToAnchor(p));
        // the sites' slabs, stairs and walkways stay with the ground: underfoot at a raised door
        foreach (var p in stand.SiteFaces) all.Add(LeafStand.ToAnchor(p));
        // the stadiums' parts on this leaf (#1723), in its anchor frame: walked on and under like a site's shell, so with the
        // ground, both ways round as the flat world's road cells hold them
        if (stadiums?.Build(leaf.Key, mesh: false, collision: true) is { Faces.Length: > 0 } bowl)
            all.AddRange(LeafStand.BothWindings(bowl.Faces));
        // the piers and jetty decks on this leaf (#1736), from its stand-in's grid: walked on and stopping a boat, with the
        // ground as a tile's road cells hold them, both ways round
        if (piers?.Build(leaf.Key, stand.Grid, mesh: false, collision: true) is { Faces.Length: > 0 } decks)
        {
            var moved = new Vector3[decks.Faces.Length];
            for (int k = 0; k < moved.Length; k++) moved[k] = LeafStand.ToAnchor(decks.Faces[k]);
            all.AddRange(LeafStand.BothWindings(moved));
        }
        // the building sites' pits (#619): the cells reaching into one leave the lattice, their ground outside the pit
        // and the pit's lining come back as faces (#1653), as the drawn mesh is cut
        var holes = leaf.Holes is { Length: > 0 } h ? h.ToHashSet() : null;
        if (stand.Mouths is { Opened.Count: > 0 } mouths) (holes ??= new()).UnionWith(mouths.Opened);   // #3515
        HashSet<int>? pitCells = null;
        if (stand.Pits.Count > 0)
        {
            var (cells, pitFaces) = PitFaces(vertices, n, holes, stand.PitsInAnchor());
            pitCells = cells;
            all.AddRange(pitFaces);
        }
        if (stand.Mouths is { Drops.Count: > 0 } walls)
        {
            // the ground before walls taken down (#3515), the same way: those squares leave the lattice and come back cut
            var (cells, dropped) = DropCells(vertices, n, holes, pitCells, walls.DropsInAnchor((float)LeafStandIn.Offset));
            (pitCells ??= new()).UnionWith(cells);
            all.AddRange(PitTerrain.DropFaces(dropped, walls.DropsInAnchor((float)LeafStandIn.Offset)));
        }
        if (all.Count > 0 || shells.Count > 0)
        {
            var t = (frames ?? LeafFrames.Swiss).TransformOf(leaf.Key);
            int cells = n - 1, per = cells / PerSide;
            Split(all, faces);
            Split(shells, buildingFaces);

            void Split(List<Vector3> from, List<Vector3>[] into)
            {
                for (int k = 0; k + 2 < from.Count; k += 3)
                {
                    var mid = (from[k] + from[k + 1] + from[k + 2]) / 3f;
                    var (i, j, _) = t.LocalToLattice(mid.X, mid.Y, mid.Z);
                    int pi = Math.Clamp((int)Math.Floor(i / per), 0, PerSide - 1), pj = Math.Clamp((int)Math.Floor(j / per), 0, PerSide - 1);
                    var list = into[pi + pj * PerSide];
                    list.Add(from[k]);
                    list.Add(from[k + 1]);
                    list.Add(from[k + 2]);
                }
            }
        }
        Cost.Add(System.Diagnostics.Stopwatch.GetTimestamp() - started, graded);
        Dictionary<int, float>? lift = null;
        if (!ReferenceEquals(bare, vertices0))
            for (int k = 0; k < n * n; k++)
            {
                float dy = bare[k * 3 + 1] - vertices0[k * 3 + 1];
                if (dy != 0 && !float.IsNaN(dy)) (lift ??= new())[k] = dy;
            }
        return new LeafCollision(leaf.Key, n, vertices, holes, pitCells, faces, buildingFaces, bands, stand, bare) { PavingLift = lift };
    }

    /// <summary>The lattice cells that reach before a wall whose ground is taken down (<see cref="GroundDrop"/>), and their triangles, front faces up.</summary>
    public static (HashSet<int> Cells, List<Vector3> Faces) DropCells(float[] v, int n, HashSet<int>? holes, HashSet<int>? gone, IReadOnlyList<GroundDrop> drops)
    {
        int bits = System.Numerics.BitOperations.Log2((uint)(n - 1));
        var boxes = drops.SelectMany(d => d.Boxes).ToArray();
        var whole = boxes.Aggregate((p, q) => p.Merge(q)).Grow(4);
        var cells = new HashSet<int>();
        var faces = new List<Vector3>();
        Vector3 V(int k) => new(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
        for (int j = 0; j + 1 < n; j++)
            for (int i = 0; i + 1 < n; i++)
            {
                int key = i + (j << bits), a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                if (v[a * 3] < whole.Position.X || v[a * 3] > whole.End.X || v[a * 3 + 2] < whole.Position.Y || v[a * 3 + 2] > whole.End.Y) continue;
                if (!PitTerrain.Meets(V(a), V(b), V(d), boxes) && !PitTerrain.Meets(V(a), V(d), V(c), boxes)) continue;
                if (holes?.Contains(key) == true || gone?.Contains(key) == true) continue;
                if (float.IsNaN(v[a * 3 + 1] + v[b * 3 + 1] + v[c * 3 + 1] + v[d * 3 + 1])) continue;
                cells.Add(key);
                faces.AddRange([V(a), V(d), V(b), V(a), V(c), V(d)]);
            }
        return (cells, faces);
    }

    /// <summary>
    /// The lattice cells (i + (j &lt;&lt; bits), as the holes) whose box meets a pit's, and their triangles with the pits cut out
    /// and lined (<see cref="PitTerrain.CutFaces"/>), front faces up, in the anchor frame.
    /// </summary>
    public static (HashSet<int> Cells, List<Vector3> Faces) PitFaces(float[] v, int n, HashSet<int>? holes, IReadOnlyList<PitCut> pits)
    {
        int bits = System.Numerics.BitOperations.Log2((uint)(n - 1));
        var bounds = pits.Select(p => PitTerrain.Bounds(p.Rect)).ToArray();
        var cells = new HashSet<int>();
        var soup = new List<Vector3>();
        for (int j = 0; j + 1 < n; j++)
            for (int i = 0; i + 1 < n; i++)
            {
                int key = i + (j << bits);
                if (holes?.Contains(key) == true) continue;
                int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                float x0 = Math.Min(Math.Min(v[a * 3], v[b * 3]), Math.Min(v[c * 3], v[d * 3]));
                float x1 = Math.Max(Math.Max(v[a * 3], v[b * 3]), Math.Max(v[c * 3], v[d * 3]));
                float z0 = Math.Min(Math.Min(v[a * 3 + 2], v[b * 3 + 2]), Math.Min(v[c * 3 + 2], v[d * 3 + 2]));
                float z1 = Math.Max(Math.Max(v[a * 3 + 2], v[b * 3 + 2]), Math.Max(v[c * 3 + 2], v[d * 3 + 2]));
                bool near = false;
                foreach (var (bx0, bz0, bx1, bz1) in bounds)
                    if (x1 > bx0 && x0 < bx1 && z1 > bz0 && z0 < bz1) { near = true; break; }
                if (!near) continue;
                if (float.IsNaN(v[a * 3 + 1]) || float.IsNaN(v[b * 3 + 1]) || float.IsNaN(v[c * 3 + 1]) || float.IsNaN(v[d * 3 + 1])) continue;
                cells.Add(key);
                soup.Add(V(a)); soup.Add(V(d)); soup.Add(V(b));
                soup.Add(V(a)); soup.Add(V(c)); soup.Add(V(d));
            }
        return (cells, PitTerrain.CutFaces(soup, pits));

        Vector3 V(int k) => new(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
    }

    /// <summary>Which patch of its leaf a patch key is (0..<see cref="PerSide"/> − 1 along u and v).</summary>
    public static (CubeKey Leaf, int I, int J) Split(CubeKey patch)
    {
        if (patch.Level != PatchLevel) throw new ArgumentException($"{patch} is not a level-{PatchLevel} patch");
        return (patch.AncestorAt(LeafFrames.LeafLevel), patch.X & (PerSide - 1), patch.Y & (PerSide - 1));
    }

    /// <summary>The patches of a leaf.</summary>
    public static IEnumerable<CubeKey> PatchesOf(CubeKey leaf)
    {
        for (int j = 0; j < PerSide; j++)
            for (int i = 0; i < PerSide; i++)
                yield return new CubeKey(leaf.Face, PatchLevel, leaf.X * PerSide + i, leaf.Y * PerSide + j);
    }

    /// <summary>
    /// A patch's triangles (three vertices each, front faces up), in the leaf's anchor frame; the ground's alone without
    /// <paramref name="features"/> (a ray test against the mesh); without <paramref name="buildings"/>, all but the
    /// buildings' (<see cref="Buildings"/>: their own body).
    /// </summary>
    public Vector3[] Patch(CubeKey patch, bool features = true, bool buildings = true)
    {
        var (leaf, pi, pj) = Split(patch);
        if (leaf != Leaf) throw new ArgumentException($"{patch} is not in {Leaf}");
        int per = _cells / PerSide, i0 = pi * per, j0 = pj * per;
        var extra = features ? _faces[pi + pj * PerSide] : [];
        var shells = features && buildings ? _buildings[pi + pj * PerSide] : [];
        var faces = new List<Vector3>(per * per * 6 + extra.Count + shells.Count);
        var v = _vertices;
        for (int j = j0; j < j0 + per; j++)
            for (int i = i0; i < i0 + per; i++)
            {
                if (_holes?.Contains(i + (j << Bits)) == true || _pitCells?.Contains(i + (j << Bits)) == true) continue;
                int a = j * _n + i, b = a + 1, c = a + _n, d = c + 1;
                if (float.IsNaN(v[a * 3 + 1]) || float.IsNaN(v[b * 3 + 1]) || float.IsNaN(v[c * 3 + 1]) || float.IsNaN(v[d * 3 + 1])) continue;
                // clockwise seen from above, as the drawn mesh: Godot's front faces, and a trimesh collides with those only
                faces.Add(V(a)); faces.Add(V(d)); faces.Add(V(b));
                faces.Add(V(a)); faces.Add(V(c)); faces.Add(V(d));
            }
        faces.AddRange(extra);
        faces.AddRange(shells);
        return faces.ToArray();

        Vector3 V(int k) => new(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
    }

    /// <summary>A patch's buildings' faces (anchor frame), for a body of their own (#1704).</summary>
    public Vector3[] Buildings(CubeKey patch)
    {
        var (leaf, pi, pj) = Split(patch);
        if (leaf != Leaf) throw new ArgumentException($"{patch} is not in {Leaf}");
        return _buildings[pi + pj * PerSide].ToArray();
    }

    /// <summary>
    /// How many of a patch's vertices (<see cref="Patch"/>, features on, buildings off) are its roads' and the sites' pits':
    /// the last ones. The buildings are a body of their own (<see cref="Buildings"/>, #1704).
    /// </summary>
    public int FeatureVertices(CubeKey patch)
    {
        var (_, pi, pj) = Split(patch);
        return _faces[pi + pj * PerSide].Count;
    }

    private int Bits => System.Numerics.BitOperations.Log2((uint)_cells);
}

/// <summary>
/// The patch builder over leaves (#1511): a patch's leaf prepared once (<see cref="LeafCollision.Prepare"/>, its
/// neighbours' roads for the blend at its edges) and kept for the last <see cref="KeptLeaves"/> leaves, then cut. The
/// leaves come from whoever holds them (C1's earth streamer; a region's <c>.cubl</c> in the harness).
/// A leaf whose heights someone answers from (the earth world's loaded leaves) is <see cref="Pin"/>ned: it is never
/// dropped nor prepared again while pinned, so its patches and its height query stand on the same vertices (#1626: a
/// leaf prepared again from a later view of the fill, its neighbours' roads or the fill's domain grown, stood 27 m off).
/// </summary>
public sealed class LeafCollisionSource(Func<CubeKey, CubeLeafContent?> leaves, LeafFrames? frames = null)
{
    /// <summary>The stadiums on these leaves (#1723): their bowls' faces join each leaf's ground; null without any.</summary>
    public Stadiums.StadiumLeaves? Stadiums { get; init; }

    /// <summary>The piers and jetty decks on the leaves (#1736), built into each leaf's collision; null: none.</summary>
    public LeafPiers? Piers { get; init; }

    /// <summary>Whether the leaves are drawn as well as collided (<see cref="LeafStand.Make"/>); a dedicated server's are not.</summary>
    public bool Drawn { get; set; } = true;

    public const int KeptLeaves = 32;

    private readonly ConcurrentDictionary<CubeKey, Lazy<LeafCollision?>> _prepared = new();
    private readonly ConcurrentDictionary<CubeKey, LeafCollision> _pinned = new();

    /// <summary>A patch's faces; null when its leaf has no ground.</summary>
    public Vector3[]? Build(CubeKey patch) => Build(patch, out _);

    /// <summary>
    /// A patch's faces and the leaf's preparation they were cut from (null with them). Its buildings are not in them: they
    /// are a body of their own (<see cref="LeafCollision.Buildings"/>, #1704).
    /// </summary>
    public Vector3[]? Build(CubeKey patch, out LeafCollision? from)
    {
        var (leaf, _, _) = LeafCollision.Split(patch);
        from = Prepared(leaf);
        return from?.Patch(patch, buildings: false);
    }

    /// <summary>A leaf prepared, kept; a leaf that gave nothing (a streamed one not come yet, #1655) is asked again next time.</summary>
    public LeafCollision? Prepared(CubeKey leaf)
    {
        if (_pinned.TryGetValue(leaf, out var pinned)) return pinned;
        // the unpinned ones past the kept: dropped together (a pinned leaf is held by its own entry)
        if (_prepared.Count - _pinned.Count > KeptLeaves) Trim();
        var lazy = _prepared.GetOrAdd(leaf, k => new Lazy<LeafCollision?>(() =>
            leaves(k) is { Heights: not null } content ? LeafCollision.Prepare(content, n => leaves(n)?.Roads, frames, Stadiums, Piers, Drawn, leaves) : null));
        var value = lazy.Value;
        if (value == null) _prepared.TryRemove(new KeyValuePair<CubeKey, Lazy<LeafCollision?>>(leaf, lazy));
        return value;
    }

    /// <summary>
    /// A leaf's preparation held as it is until <see cref="Unpin"/> (or <see cref="Forget"/>): every later
    /// <see cref="Prepared"/> and patch of that leaf is cut from it.
    /// </summary>
    public void Pin(LeafCollision prepared) => _pinned[prepared.Leaf] = prepared;

    /// <summary>Every preparation but the pinned ones dropped: the next ask of such a leaf prepares it again.</summary>
    public void Trim()
    {
        foreach (var k in _prepared.Keys)
            if (!_pinned.ContainsKey(k)) _prepared.TryRemove(k, out _);
    }

    /// <summary>A leaf no longer held as pinned (its preparation may be dropped and made again).</summary>
    public void Unpin(CubeKey leaf) => _pinned.TryRemove(leaf, out _);

    /// <summary>The leaf's pinned preparation, null when it is not pinned.</summary>
    public LeafCollision? PinnedOf(CubeKey leaf) => _pinned.GetValueOrDefault(leaf);

    /// <summary>Every prepared leaf dropped, the pinned ones too (#1655: the server's leaves changed what they were prepared from).</summary>
    public void Forget()
    {
        _pinned.Clear();
        _prepared.Clear();
    }

    /// <summary>These leaves' preparations dropped, pinned or not: prepared again on the next ask.</summary>
    public void Forget(IEnumerable<CubeKey> leaves)
    {
        foreach (var k in leaves)
        {
            _pinned.TryRemove(k, out _);
            _prepared.TryRemove(k, out _);
        }
    }
}
