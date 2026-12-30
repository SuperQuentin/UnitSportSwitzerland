using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --barewallaudit OUT.csv --chunks D:/.../terrain_chunks [--tiles E,N;E,N...]</c> (#2777, S44): which
/// rule dresses each wall that stands bare below a solid's storeys where the ground drops. Every tile (or the listed ones) is
/// built as a near tile is (town blocks, floor lift, doors, <see cref="Styles.MeshDetail.High"/> over its ground). Per solid:
/// its storeys' height (the larger of its floors × 3.3 + 1 m and the median eave over the ground under its roofs, as #2777
/// measured), the line their foot stands on, that far under the median eave (<see cref="StoreyFoot.Line"/>), and per wall
/// triangle the ground under it: the wall from the ground up to the line is its bare foot. (The first audit took each
/// triangle's own top less the storeys: a gable's ridge or a taller part's roof counted as foot.) That foot's area is
/// tallied by what the mesh gives the wall: a window grid, a regional look, no storeys, a run too short, a garage, a blind
/// hall, a castle, the facade's own footing under its storeys' foot (v &lt; 0); and whether it stands against a neighbouring
/// solid (a party wall, right to stay blank). Writes a row per solid with a foot of 3 m or more and prints the totals and a RESULT line. Real data only.
/// </summary>
public static class BareWallAudit
{
    public static bool Requested => CmdArgs.Has("--barewallaudit");

    /// <summary>The reasons a wall triangle is dressed as it is, in the CSV's column order.</summary>
    private static readonly string[] Reasons =
        ["windows", "look", "no storeys", "too short", "garage", "blind hall", "castle", "party", "footing", "carried"];

    /// <summary>The reason of a wall's part under its facade's storeys' foot (facade v &lt; 0): a plinth or footing, #2777's fix.</summary>
    private const int Footing = 8;

    /// <summary>The part of a dressed base the shader draws as the building's storeys carried down (#2777), windows and all.</summary>
    private const int Carried = 9;

    private const float Storey = 3.3f, PartyReach = 0.5f, MinFootArea = 20f;

    public static int Run()
    {
        string outPath = CmdArgs.Value(CmdArgs.All, "--barewallaudit") ?? "test_output/barewalls.csv";
        string dir = CmdArgs.Value(CmdArgs.All, "--chunks") ?? "terrain_chunks";
        var src = new LocalChunkSource(dir);
        var ids = new List<TileId>();
        if (CmdArgs.Value(CmdArgs.All, "--tiles") is { } list)
            foreach (var t in list.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = t.Split(',');
                ids.Add(new TileId(int.Parse(p[0]), int.Parse(p[1])));
            }
        else
            foreach (var f in System.IO.Directory.EnumerateFiles(dir, "buildings_*.bldg"))
            {
                var p = System.IO.Path.GetFileNameWithoutExtension(f)["buildings_".Length..].Split('_');
                if (p.Length == 2 && int.TryParse(p[0], out int e) && int.TryParse(p[1], out int n)) ids.Add(new TileId(e, n));
            }
        ids.Sort((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));

        var inv = CultureInfo.InvariantCulture;
        var csv = new StringBuilder("tile,bi,egid,kind,floors,year,storeys_m,excess_m,foot_m2," + string.Join(',', Reasons.Select(r => r.Replace(' ', '_'))) + ",look_name,x,z,foot_x,foot_z,out_x,out_z,street_m\n");
        var total = new double[Reasons.Length];
        var buckets = new int[4];   // excess over 3, 6, 10, 20 m
        var bucketFoot = new double[4, Reasons.Length];
        int tiles = 0, solids = 0;
        // --semicheck: each tile built again without the dress, its solids' semi-basement walls (#2423) counted both ways
        bool semiCheck = CmdArgs.Has("--semicheck");
        int semiSolids = 0, semiLost = 0;
        var lost = new StringBuilder();
        // --coveredcheck (#3191): the openings the walked ground covers on walls that carry no ground line
        bool coveredCheck = CmdArgs.Has("--coveredcheck");
        var cover = new CoverCount();
        foreach (var id in ids)
        {
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            if (tile == null || tile.Buildings.Count == 0 || grid == null || grid.Stride != 1) continue;
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            TownBlocks.Apply(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
            var doors = BuildingFootprint.ComputeDoors(tile, roads, grid);
            var mesh = BuildingMeshBuilder.Build(tile, Styles.MeshDetail.High, doors, grid, roads: roads);
            if (mesh == null) continue;
            tiles++;
            if (semiCheck)
            {
                bool was = BuildingMeshBuilder.StoreyFootOff;
                BuildingMeshBuilder.StoreyFootOff = true;
                var plain = BuildingMeshBuilder.Build(tile, Styles.MeshDetail.High, doors, grid);
                BuildingMeshBuilder.StoreyFootOff = was;
                if (plain != null)
                    for (int bi = 0; bi < tile.Buildings.Count; bi++)
                    {
                        var sb = tile.Buildings[bi];
                        if (!BuildingMeshBuilder.Drawn(sb)) continue;
                        int off = SemiWalls(plain, bi, sb.TriangleCount), on = SemiWalls(mesh, bi, sb.TriangleCount);
                        if (off == 0) continue;
                        semiSolids++;
                        if (on >= off) continue;
                        semiLost++;
                        lost.Append(string.Create(inv, $"{id},{bi},{sb.Egid},{off},{on}\n"));
                    }
            }
            var walk = new FloorLift.Walk(grid, roads != null ? TerrainMeshBuilder.ComputeRoadBlend(roads) : null);
            if (coveredCheck)
            {
                // the same tile as before #3238: its ground line on the terrain, straight between each wall's corners
                bool wl = BuildingMeshBuilder.WalkedLineOff, sp = BuildingMeshBuilder.SpanOff;
                BuildingMeshBuilder.WalkedLineOff = BuildingMeshBuilder.SpanOff = true;
                var before = BuildingMeshBuilder.Build(tile, Styles.MeshDetail.High, doors, grid, roads: roads);
                BuildingMeshBuilder.WalkedLineOff = wl; BuildingMeshBuilder.SpanOff = sp;
                // each mesh is read at its own triangles (TriangleAt, LineAt): a wall cut into column pieces (#3382) lays them out apart
                CountCovered(id, tile, mesh, walk, new FloorLift.Walk(grid, null), cover, before);
            }
            var types = BuildingTypes.For(tile);
            var tops = TopIndex(tile);
            for (int bi = 0; bi < tile.Buildings.Count; bi++)
            {
                var b = tile.Buildings[bi];
                if (!BuildingMeshBuilder.Drawn(b) || mesh.TriangleAt(bi, 0) < 0) continue;
                var (storeys, line) = StoreysHeight(b, walk);
                if (float.IsNaN(line)) continue;
                var foot = new double[Reasons.Length];
                float excess = 0f;
                // where it stands, tile-local metres (east from the tile's west edge, south from its north edge), and its deepest
                // foot's wall: where, and which way out (the shots' camera stands there)
                var mid = Vector3.Zero;
                for (int t = 0; t < b.TriangleCount; t++) { var (p0, p1, p2) = b.Tri(t); mid += p0 + p1 + p2; }
                mid /= Math.Max(1, b.TriangleCount * 3);
                Vector3 deepAt = mid;
                Vector2 deepOut = Vector2.Zero;
                for (int t = 0; t < b.TriangleCount; t++)
                {
                    int k = mesh.TriangleAt(bi, t);
                    if (k < 0) continue;
                    Vector3 a = mesh.Vertices[k], c = mesh.Vertices[k + 1], d = mesh.Vertices[k + 2];
                    var normal = (c - a).Cross(d - a);
                    if (normal.Length() < 0.1f) continue;
                    var nh = new Vector2(normal.X, normal.Z);
                    if (nh.Length() < 0.9f * normal.Length()) continue;   // a roof or a sloped face
                    var centre = (a + c + d) / 3f;
                    float g = walk.Sample(centre.X, centre.Z);
                    if (float.IsNaN(g)) continue;
                    // the bare foot: the wall under the storeys' line (#2777 measured it from the eave, so not a gable's top
                    // less the storeys, nor a tall part's roof's)
                    float footTop = line;
                    if (footTop <= g + 0.5f) continue;
                    float area = BandArea(a, c, d, g, footTop);
                    if (area < 0.05f) continue;
                    if (footTop - g > excess)
                    {
                        excess = footTop - g;
                        deepAt = centre;
                        deepOut = nh.Normalized();
                        if (deepOut.Dot(new Vector2(centre.X - mid.X, centre.Z - mid.Z)) < 0f) deepOut = -deepOut;
                    }
                    int reason = Against(tile, tops, bi, centre, nh.Normalized()) ? 7 : ReasonOf(mesh, k, b);
                    // the facade's own foot: under it (v < 0) the wall is its plinth or footing, not storeys
                    float baseY = FacadeBase(mesh, k);
                    if (reason != 7 && reason != 6 && baseY > g)
                    {
                        float top = Mathf.Min(footTop, baseY);
                        float under = BandArea(a, c, d, g, top);
                        // a dressed base carries whole storeys down while 1.5 m of base is left (the shader's rule, at the centre)
                        var (carriedUnder, height) = CarriedHeight(mesh, k);
                        float carriedTop = top - carriedUnder, carriedTo = carriedTop - height;
                        float carried = height > 0f && carriedTop > g ? BandArea(a, c, d, Mathf.Max(g, carriedTo), carriedTop) : 0f;
                        foot[Carried] += carried;
                        foot[Footing] += under - carried;
                        area -= under;
                        if (area < 0.05f) continue;
                    }
                    foot[reason] += area;
                }
                double sum = foot.Sum();
                if (sum < MinFootArea) continue;
                solids++;
                for (int r = 0; r < Reasons.Length; r++) total[r] += foot[r];
                for (int q = 0; q < 4; q++)
                    if (excess > (q == 0 ? 3f : q == 1 ? 6f : q == 2 ? 10f : 20f))
                    {
                        buckets[q]++;
                        for (int r = 0; r < Reasons.Length; r++) bucketFoot[q, r] += foot[r];
                    }
                if (excess < 3f) continue;
                string look = LookName(tile, types, bi, b);
                csv.Append(string.Create(inv, $"{id},{bi},{b.Egid},{b.Kind},{b.Floors},{b.YearBuilt},{storeys:F1},{excess:F1},{sum:F0}"));
                foreach (var f in foot) csv.Append(string.Create(inv, $",{f:F0}"));
                csv.Append(',').Append(look).Append(string.Create(inv,
                    $",{mid.X:F0},{mid.Z:F0},{deepAt.X:F1},{deepAt.Z:F1},{deepOut.X:F3},{deepOut.Y:F3},{StreetDistance(roads, deepAt):F0}")).Append('\n');
            }
        }
        string outDir = System.IO.Path.GetDirectoryName(outPath) ?? ".";
        if (outDir.Length > 0) System.IO.Directory.CreateDirectory(outDir);
        System.IO.File.WriteAllText(outPath, csv.ToString());
        double all = total.Sum();
        GD.Print(string.Create(inv, $"[barewalls] {tiles} tiles: {solids} solids with {MinFootArea:F0} m² or more of wall below their storeys, {all:F0} m² in all"));
        for (int r = 0; r < Reasons.Length; r++)
            GD.Print(string.Create(inv, $"[barewalls]   {Reasons[r],-11} {total[r],10:F0} m² ({(all > 0 ? total[r] / all * 100 : 0):F1} %)"));
        for (int q = 0; q < 4; q++)
        {
            var sb = new StringBuilder(string.Create(inv, $"[barewalls] excess over {(q == 0 ? 3 : q == 1 ? 6 : q == 2 ? 10 : 20)} m: {buckets[q]} solids;"));
            double s = 0;
            for (int r = 0; r < Reasons.Length; r++) s += bucketFoot[q, r];
            for (int r = 0; r < Reasons.Length; r++)
                if (bucketFoot[q, r] > 0) sb.Append(string.Create(inv, $" {Reasons[r]} {bucketFoot[q, r] / Math.Max(1, s) * 100:F0} %"));
            GD.Print(sb.ToString());
        }
        GD.Print($"[barewalls] solids with 3 m or more: {outPath}");
        if (coveredCheck)
        {
            for (int c = 0; c < CoverKinds.Length; c++)
                GD.Print(string.Create(inv, $"[covered] {CoverKinds[c],-12} {cover.Openings[c],8} openings on {cover.Solids[c],6} solids: {cover.Buried[c],6} with the walked ground over their lower edge ({cover.BuriedSolids[c]} solids), {cover.Near[c],6} with it less than 0.8 m under it"));
            GD.Print(string.Create(inv, $"[covered] semi windows with under a third of their drawn height over the walked ground: {cover.Thirds} on {cover.ThirdSolids} solids"));
            GD.Print(string.Create(inv, $"[covered] semi windows drawn otherwise than before #3238: {cover.Changed} on {cover.ChangedSolids} solids, {cover.ChangedUncovered} of them not covered before; {cover.ChangedClearSolids} solids changed with none of their semi windows covered before"));
            GD.Print(string.Create(inv, $"[covered] of those: {cover.ClearLost} windows drawn before left out, {cover.ClearGained} drawn and not before"));
            GD.Print(string.Create(inv, $"[covered] semi windows left out whose own ground is clear of their old lower edge: {cover.LostClear} on {cover.LostClearSolids} solids; showing half their height or more over it: {cover.LostHalf}"));
            GD.Print(string.Create(inv, $"[covered] semi windows left out that their own ground lets stand (a third of them over the sill, 2 cm to spare): {cover.LostStands}"));
            GD.Print(string.Create(inv, $"[covered] wall triangles with no knot inside whose line was fitted to their window (#3382): {BuildingMeshBuilder.RefittedTriangles}"));
            GD.Print(string.Create(inv, $"[covered] grid windows of the two lowest storeys left out: {cover.GridLost} on {cover.GridLostSolids} solids, {cover.GridLostClear} of them 0.8 m clear of their own ground"));
            GD.Print(string.Create(inv, $"[covered] wall triangles with the ground line in column pieces (#3382): {BuildingMeshBuilder.PiecedTriangles}"));
            cover.ClearList.Sort((p, q) => q.Move.CompareTo(p.Move));
            GD.Print("[covered] clear solids changed most: tile,bi,egid,windows_changed,lost,gained,largest_move_m,x,z (tile-local)");
            foreach (var (_, line) in cover.ClearList.Take(12)) GD.Print("[covered]   " + line);
            string coverPath = System.IO.Path.Combine(outDir, "covered.csv");
            System.IO.File.WriteAllText(coverPath, "kind,tile,bi,egid,openings,buried,near,deepest_m,x,z\n" + cover.List);
            GD.Print($"[covered] solids with a buried opening: {coverPath}");
        }
        if (semiCheck)
        {
            GD.Print(string.Create(inv, $"[barewalls] semi-basements: {semiSolids} solids have them without the dress, {semiLost} lose some with it"));
            if (lost.Length > 0) GD.Print("[barewalls] tile,building,egid,semi walls without,with\n" + lost);
            GD.Print(semiLost == 0 ? "RESULT barewallaudit PASS" : $"RESULT barewallaudit FAIL ({semiLost} solids lose semi-basement windows)");
            return semiLost == 0 ? 0 : 1;
        }
        GD.Print("RESULT barewallaudit PASS");
        return 0;
    }

    /// <summary>
    /// Metres from a tile-local point to the nearest road or path centreline of the tile (999 with none): how far a player
    /// passing on it stands from the wall (the shots pick walls seen from a street).
    /// </summary>
    private static float StreetDistance(RoadTile? roads, Vector3 at)
    {
        float best = 999f;
        if (roads == null) return best;
        var p = new Vector2(at.X, at.Z);
        foreach (var seg in roads.Segments)
            for (int i = 0; i + 1 < seg.PointCount; i++)
            {
                var a = new Vector2(seg.Points[i * 3], seg.Points[i * 3 + 2]);
                var b = new Vector2(seg.Points[i * 3 + 3], seg.Points[i * 3 + 5]);
                var ab = b - a;
                float t = ab.LengthSquared() < 1e-6f ? 0f : Mathf.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0f, 1f);
                best = Mathf.Min(best, (a + ab * t - p).Length() - seg.Width * 0.5f);
            }
        return Mathf.Max(0f, best);
    }

    // the height a wall triangle's facade v counts from (v = (y - base) / storey), or -inf without a storey grid
    private static float FacadeBase(BuildingMeshBuilder.MeshData mesh, int k)
    {
        float storey = mesh.Frames[k * 4 + 2];
        var uv = mesh.Uvs[k];
        if (storey <= 0f || mesh.Uv2s[k].Y >= 4f || uv.Y == -1f && mesh.Uvs[k + 1].Y == -1f && mesh.Uvs[k + 2].Y == -1f) return float.NegativeInfinity;
        return mesh.Vertices[k].Y - uv.Y * storey;
    }

    // a triangle's storeys carried down at its centre (StoreyFoot.Carry, its corners' ground depth averaged): how far under the
    // floor they begin (a semi-basement wall's under its row of windows) and how many metres
    private static (float Under, float Height) CarriedHeight(BuildingMeshBuilder.MeshData mesh, int k)
    {
        float flag = mesh.Uv2s[k].Y;
        bool semi = flag > 0.025f && flag < 0.07f;
        if (!semi && flag != BuildingMeshBuilder.DressedFootFlag && flag != BuildingMeshBuilder.DressedStoneFlag) return default;
        float storey = mesh.Frames[k * 4 + 2];
        float drop = 0f;
        for (int i = 0; i < 3; i++)
        {
            float d = StoreyFoot.DropOf(mesh.Uv2s[k + i].X);
            if (float.IsNaN(d)) return default;
            drop += MathF.Max(d, 0f) / 3f;
        }
        return (0f, StoreyFoot.Carried(drop, storey, semi) * storey);   // a semi-basement row carried with them is one of them
    }

    private static readonly string[] CoverKinds = { "row house", "garage", "castle", "semi window" };

    private sealed class CoverCount
    {
        public readonly long[] Openings = new long[CoverKinds.Length], Buried = new long[CoverKinds.Length], Near = new long[CoverKinds.Length];
        public readonly int[] Solids = new int[CoverKinds.Length], BuriedSolids = new int[CoverKinds.Length];
        // semi-basement windows with less than a third of their full drawn height over the walked ground, and their solids
        public long Thirds;
        public int ThirdSolids;
        // #3238 against the mesh without it (the terrain's line, straight between the corners): semi-basement windows drawn
        // otherwise, and of them those the walked ground covered neither way before (sill under it, or under a third showing)
        public long Changed, ChangedUncovered;
        public int ChangedSolids, ChangedClearSolids;
        // of the solids changed with none of their windows covered before: windows drawn before and left out now, windows
        // drawn now and not before, and each solid's largest move of a window's lower edge (m), the largest listed
        public long ClearLost, ClearGained;
        // #3382 over all solids: semi windows drawn before and left out now whose own ground (the walked surface at both their
        // sides) lies under their old lower edge, and those whose ground would let half their full height or more show; the
        // grid's windows of the two lowest storeys (lower edge 0.32 of a storey over the floor) drawn before and left out now,
        // and of those the ones whose own ground stands 0.8 m under their lower edge
        public long LostClear, LostHalf, LostStands, GridLost, GridLostClear;
        public int LostClearSolids, GridLostSolids;
        public readonly List<(float Move, string Line)> ClearList = new();
        public readonly StringBuilder List = new();
    }

    /// <summary>
    /// The openings of a tile's walls with no ground line in the mesh (#3191): a row house's lowest windows (the grid's, its
    /// lower edge 0.32 of a storey over the floor), a garage wall's doors (from its floor), a castle's lowest windows (1.1 m
    /// over its wall's foot, the manor rows'), and a semi-basement's windows as the shader draws them after #2841 (1.5 m tall
    /// under the floor, shortened to stand 0.15 m over the terrain a metre out). Each is counted buried where the walked
    /// ground a metre out (the road and pavement blended in: what a player sees) stands over its lower edge at either side,
    /// near where it stands less than 0.8 m under it. A solid's own facade frame, one column every 3.2 m (a castle's 2.9).
    /// </summary>
    private static void CountCovered(TileId id, BuildingTile tile, BuildingMeshBuilder.MeshData mesh, FloorLift.Walk walk,
        FloorLift.Walk terrain, CoverCount count, BuildingMeshBuilder.MeshData? before = null)
    {
        var inv = CultureInfo.InvariantCulture;
        int kinds = CoverKinds.Length;
        var open = new int[kinds]; var buried = new int[kinds]; var near = new int[kinds]; var deepest = new float[kinds];
        int thirds = 0, changed = 0, changedUncovered = 0, coveredBefore = 0, lostW = 0, gainedW = 0, lostClear = 0, gridLost = 0;
        float moveMax = 0f; Vector3 moveAt = default;
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
        {
            var b = tile.Buildings[bi];
            if (!BuildingMeshBuilder.Drawn(b) || mesh.TriangleAt(bi, 0) < 0) continue;
            Array.Clear(open); Array.Clear(buried); Array.Clear(near); Array.Clear(deepest);
            thirds = 0; changed = 0; changedUncovered = 0; coveredBefore = 0; lostW = 0; gainedW = 0; moveMax = 0f; lostClear = 0; gridLost = 0;
            var mid = Vector3.Zero;
            for (int t = 0; t < b.TriangleCount; t++) { var (p0, p1, p2) = b.Tri(t); mid += p0 + p1 + p2; }
            mid /= Math.Max(1, b.TriangleCount * 3);
            for (int t = 0; t < b.TriangleCount; t++)
            {
                int k = mesh.TriangleAt(bi, t);
                if (k < 0) continue;
                var (a, c, d) = b.Tri(t);
                var normal = (c - a).Cross(d - a);
                if (normal.Length() < 0.1f) continue;
                var nh = new Vector2(normal.X, normal.Z);
                if (nh.Length() < 0.9f * normal.Length()) continue;   // a roof or a sloped face
                float flag = mesh.Uv2s[k].Y, storey = mesh.Frames[k * 4 + 2];
                int kind = flag > -0.5f && flag < -0.01f ? 0 : flag == BuildingMeshBuilder.GarageWallFlag ? 1
                    : flag >= BuildingMeshBuilder.CastleWallFlag ? 2 : flag > 0.025f && flag < 0.07f ? 3 : -1;
                // a wall carrying the ground line (#3382): plain, a dressed base, a semi-basement wall; its grid's lowest windows
                bool carries = (flag == 0f || flag == BuildingMeshBuilder.DressedFootFlag || kind == 3) && storey > 0f && before != null;
                if (!carries && (kind < 0 || kind != 2 && storey <= 0f)) continue;
                var tangent = new Vector2(mesh.Frames[k * 4], mesh.Frames[k * 4 + 1]);
                if (tangent.Length() < 0.5f) continue;
                tangent = tangent.Normalized();
                var vk = mesh.Vertices[k];
                float uk = mesh.Uvs[k].X;
                // the facade's foot: v = (y - base) / storey, a castle's v metres
                float baseY = kind == 2 ? vk.Y - mesh.Uvs[k].Y : vk.Y - mesh.Uvs[k].Y * storey;
                var outward = nh.Normalized();
                if (outward.Dot(new Vector2(a.X + c.X + d.X, a.Z + c.Z + d.Z) / 3f - new Vector2(mid.X, mid.Z)) < 0f) outward = -outward;
                // facade u per metre along the run: a run stretches its grid a little so whole columns fit (WallRun.Scale)
                float sc = 1f;
                {
                    // from the vertex the furthest along the run of all the triangle wrote (#3382: a piece may be narrow)
                    int kEnd = End(mesh, bi, t, k);
                    float far = 0.1f;
                    for (int j = k + 1; j < kEnd; j++)
                    {
                        float pj = new Vector2(mesh.Vertices[j].X - vk.X, mesh.Vertices[j].Z - vk.Z).Dot(tangent);
                        if (MathF.Abs(pj) > far) { far = MathF.Abs(pj); sc = (mesh.Uvs[j].X - uk) / pj; }
                    }
                    if (!(sc > 0.5f && sc < 2f)) sc = 1f;
                }
                float U(Vector3 p) => uk + new Vector2(p.X - vk.X, p.Z - vk.Z).Dot(tangent) * sc;
                float ua = U(a), uc = U(c), ud = U(d);
                float umin = MathF.Min(ua, MathF.Min(uc, ud)), umax = MathF.Max(ua, MathF.Max(uc, ud));
                // the wall's own line in plan, from the triangle's first to its last corner along the run: a run's tangent is
                // its edges' average, and from a top corner along it the ground was read up to 1.6 m inside a wall 5 degrees
                // off it, on the building's own floor (#3382; the builder reads it along the triangle the same way)
                var f0 = ua <= uc && ua <= ud ? a : uc <= ud ? c : d;
                var f1 = ua >= uc && ua >= ud ? a : uc >= ud ? c : d;
                var foot = new Foot(f0, f1, umin, umax, vk, uk, tangent, sc);
                float spacing = kind == 2 ? 2.9f : 3.2f;
                if (carries) CountGrid(id, b, bi, t, mesh, before!, walk, a, c, d, ua, uc, ud, umin, umax, baseY, storey, foot, outward, ref gridLost, count);
                if (kind < 0 || kind != 2 && storey <= 0f) continue;
                for (float u = (MathF.Floor(umin / spacing) + 0.5f) * spacing; u <= umax; u += spacing)
                {
                    if (u < umin) continue;
                    // the opening's sides, its lower edge, and the ground a metre out under each side
                    float half = kind == 1 ? 0.3f * spacing : 0.18f * spacing;
                    float lo = kind switch { 0 => baseY + 0.32f * storey, 1 => baseY, 2 => baseY + 1.1f, _ => float.NaN };
                    // the column belongs to the one triangle holding its test point: a quad's two both span its u (a garage's
                    // and a semi-basement's just over the floor, the row's foot)
                    if (!Holds(a, c, d, ua, uc, ud, u, kind is 1 or 3 ? baseY + 0.05f : lo)) continue;
                    float gMin = float.MaxValue, gMax = float.MinValue, tMax = float.MinValue;
                    bool off = false;
                    foreach (float side in stackalloc float[] { u - half, u + half })
                    {
                        // the wall is upright: its plan point is the facade's u along the run
                        var fp = foot.At(side);
                        float ax = fp.X + outward.X, az = fp.Y + outward.Y;
                        // the ground as drawn: the blended mesh's own triangles (bilinear is off by tenths on a road's cut)
                        float g = walk.Surface(ax, az), tg = terrain.Surface(ax, az);
                        if (float.IsNaN(g) || float.IsNaN(tg)) { off = true; break; }
                        gMin = MathF.Min(gMin, g); gMax = MathF.Max(gMax, g); tMax = MathF.Max(tMax, tg);
                    }
                    if (off) continue;
                    if (kind == 3)
                    {
                        // the shader's semi-basement window, from the ground line the mesh carries (StoreyFoot.Carry in UV2.x,
                        // interpolated over the triangle as the shader gets it): 0.25 m under the floor down to 1.75 (less in a
                        // low storey), shortened to 0.15 m over the ground at its higher side, left out where under a third of
                        // it shows; a row with storeys carried under it is an ordinary storey (#3198), not counted here
                        float full = MathF.Min(storey - 0.6f, 1.75f);
                        // the window's lower edge under the floor in one mesh: NaN left out, +inf a storey carried under it
                        float Bottom(BuildingMeshBuilder.MeshData m)
                        {
                            float bottom = full;
                            // the line as the piece of the triangle holding the window carries it (#3382: cut at a line's knots)
                            float dmin = MathF.Min(LineAt(m, bi, t, u, u - half, baseY + 0.05f), LineAt(m, bi, t, u, u + half, baseY + 0.05f));
                            if (!float.IsNaN(dmin))
                            {
                                if (StoreyFoot.Carried(dmin, storey, semi: true) > 0) return float.PositiveInfinity;
                                bottom = MathF.Min(full, dmin - 0.15f);
                            }
                            return bottom - 0.25f < StoreyFoot.SemiWindowShare * (full - 0.25f) ? float.NaN : bottom;
                        }
                        // what shows over the walked ground at the window's higher side, of the 1.5 m #2423 draws
                        float Shows(float bottom) => baseY - 0.25f - MathF.Max(baseY - bottom, gMax);
                        float now = Bottom(mesh);
                        if (before != null)
                        {
                            float was = Bottom(before);
                            bool drawnWas = float.IsFinite(was), drawnNow = float.IsFinite(now);
                            if (drawnWas && (gMax > baseY - was || Shows(was) < (full - 0.25f) / 3f)) coveredBefore++;
                            if (drawnWas != drawnNow || drawnWas && MathF.Abs(was - now) > 0.01f
                                || float.IsInfinity(was) != float.IsInfinity(now))
                            {
                                changed++;
                                // a row now carried as an ordinary storey (+inf) is drawn, not left out
                                bool leftOut = drawnWas && float.IsNaN(now);
                                if (leftOut && CmdArgs.Has("--coveredwhy"))
                                {
                                    // #3238: a window drawn before and left out now, with what its triangle carries in both meshes
                                    string D(BuildingMeshBuilder.MeshData m) => m.TriangleAt(bi, t) is var km and >= 0 ? string.Create(inv,
                                        $"{StoreyFoot.DropOf(m.Uv2s[km].X):F2}/{StoreyFoot.DropOf(m.Uv2s[km + 1].X):F2}/{StoreyFoot.DropOf(m.Uv2s[km + 2].X):F2}") : "-";
                                    GD.Print(string.Create(inv, $"[covered-lost] {id} bi {bi} t {t} u {u:F2} storey {storey:F2} uv {ua:F2}/{uc:F2}/{ud:F2} "
                                        + $"y {a.Y - baseY:F2}/{c.Y - baseY:F2}/{d.Y - baseY:F2} drops now {D(mesh)} before {D(before)} edge was {was:F2} "
                                        + $"ground drop {baseY - gMax:F2}..{baseY - gMin:F2} terrain drop {baseY - tMax:F2} now {(float.IsInfinity(now) ? "carried" : "left out")} at {a.X:F1},{a.Z:F1} "
                                        // #3382: the line at the window's two sides as each mesh carries it there, and where the window stands
                                        + $"line now {LineAt(mesh, bi, t, u, u - half, baseY + 0.05f):F2}/{LineAt(mesh, bi, t, u, u + half, baseY + 0.05f):F2} "
                                        + $"before {LineAt(before, bi, t, u, u - half, baseY + 0.05f):F2}/{LineAt(before, bi, t, u, u + half, baseY + 0.05f):F2} "
                                        + $"window at {foot.At(u).X:F1},{foot.At(u).Y:F1} out {outward.X:F2},{outward.Y:F2}"));
                                }
                                if (leftOut)
                                {
                                    lostW++;
                                    // #3382: its own ground clear of the old lower edge; half its full height or more over it; and
                                    // one its own ground lets stand by the rule (shortened to the sill over it, a third of it
                                    // showing, 2 cm to spare): a window under a third over its own ground is left out by design
                                    if (baseY - gMax >= was) { lostClear++; count.LostClear++; }
                                    if (baseY - gMax - StoreyFoot.SemiWindowSill - 0.25f >= 0.5f * (full - 0.25f)) count.LostHalf++;
                                    if (MathF.Min(full, baseY - gMax - StoreyFoot.SemiWindowSill) - 0.25f >= StoreyFoot.SemiWindowShare * (full - 0.25f) + 0.02f)
                                        count.LostStands++;
                                }
                                else if (!drawnWas && drawnNow) gainedW++;
                                else if (drawnWas && MathF.Abs(was - now) > moveMax) { moveMax = MathF.Abs(was - now); moveAt = a; }
                                bool coveredWas = drawnWas && (gMax > baseY - was || Shows(was) < (full - 0.25f) / 3f);
                                if (drawnWas && !coveredWas) changedUncovered++;
                                if (coveredWas && CmdArgs.Has("--coveredwhy"))
                                {
                                    // #3238: a window the walked ground covered before, now shortened over it or left out: where it
                                    // stands on its wall (tile-local) and the way the wall faces, for a picture of it
                                    float wx = foot.At(u).X, wz = foot.At(u).Y;
                                    GD.Print(string.Create(inv, $"[covered-fixed] {id} bi {bi} u {u:F2} at {wx:F1},{wz:F1} out {outward.X:F2},{outward.Y:F2} "
                                        + $"edge was {was:F2} now {(float.IsFinite(now) ? now.ToString("F2", inv) : float.IsNaN(now) ? "left out" : "carried")} ground drop {baseY - gMax:F2}"));
                                }
                            }
                        }
                        if (!float.IsFinite(now)) continue;
                        lo = baseY - now;
                        if (Shows(now) < (full - 0.25f) / 3f) thirds++;
                    }
                    open[kind]++;
                    if (gMax > lo) { buried[kind]++; deepest[kind] = MathF.Max(deepest[kind], gMax - lo); }
                    if (kind == 3 && gMax > lo && CmdArgs.Has("--coveredwhy"))
                    {
                        // #3238: what a window still buried carries, to see why its line was not raised
                        string D(BuildingMeshBuilder.MeshData? m) => m == null ? "-" : string.Create(inv,
                            $"{StoreyFoot.DropOf(m.Uv2s[k].X):F2}/{StoreyFoot.DropOf(m.Uv2s[k + 1].X):F2}/{StoreyFoot.DropOf(m.Uv2s[k + 2].X):F2}");
                        GD.Print(string.Create(inv, $"[covered-why] {id} bi {bi} t {t} u {u:F2} storey {storey:F2} sc {sc:F3} uv {ua:F2}/{uc:F2}/{ud:F2} "
                            + $"y {a.Y - baseY:F2}/{c.Y - baseY:F2}/{d.Y - baseY:F2} drops now {D(mesh)} before {D(before)} ground drop {baseY - gMax:F2} "
                            + $"terrain drop {baseY - tMax:F2} edge {baseY - lo:F2} flag {mesh.Uv2s[k].Y:F3} at {a.X:F1},{a.Z:F1}"));
                    }
                    else if (gMax + 0.8f > lo && kind != 3) near[kind]++;
                }
            }
            if (thirds > 0) { count.Thirds += thirds; count.ThirdSolids++; }
            if (lostClear > 0) count.LostClearSolids++;
            if (gridLost > 0) count.GridLostSolids++;
            if (changed > 0)
            {
                count.Changed += changed; count.ChangedUncovered += changedUncovered; count.ChangedSolids++;
                if (coveredBefore == 0)
                {
                    count.ChangedClearSolids++; count.ClearLost += lostW; count.ClearGained += gainedW;
                    count.ClearList.Add((moveMax + 10f * lostW, string.Create(inv,
                        $"{id},{bi},{b.Egid},{changed},{lostW},{gainedW},{moveMax:F2},{moveAt.X:F1},{moveAt.Z:F1}")));
                }
            }
            for (int q = 0; q < kinds; q++)
            {
                if (open[q] == 0) continue;
                count.Openings[q] += open[q]; count.Buried[q] += buried[q]; count.Near[q] += near[q]; count.Solids[q]++;
                if (buried[q] == 0) continue;
                count.BuriedSolids[q]++;
                count.List.Append(string.Create(inv, $"{CoverKinds[q].Replace(' ', '_')},{id},{bi},{b.Egid},{open[q]},{buried[q]},{near[q]},{deepest[q]:F2},{mid.X:F0},{mid.Z:F0}\n"));
            }
        }
    }

    // the vertex after the last one solid triangle t wrote (#3382: cut into pieces it wrote more than three)
    private static int End(BuildingMeshBuilder.MeshData m, int bi, int t, int k)
    {
        int e = m.TriangleEnd(bi, t);
        return e > k && e - k <= 600 && (e - k) % 3 == 0 ? e : k + 3;
    }

    /// <summary>
    /// The ground line's drop under the floor that mesh <paramref name="m"/> carries on solid triangle <paramref name="t"/>
    /// for a window in column <paramref name="u"/>, read at facade u <paramref name="at"/> and height <paramref name="y"/>
    /// (#3382): on the piece the triangle was cut into that holds the column, carried on linearly past it, as the shader
    /// carries the fragment's line on to the window's sides. NaN where the triangle carries no line.
    /// </summary>
    /// <summary>
    /// A wall triangle's foot in plan (#3382): the point at facade u on the line through its first and last corners along
    /// the run (<paramref name="P0"/> at <paramref name="U0"/>, <paramref name="P1"/> at <paramref name="U1"/>), on past them;
    /// a triangle with no length along the run goes from its first vertex along the run's tangent.
    /// </summary>
    private readonly record struct Foot(Vector3 P0, Vector3 P1, float U0, float U1, Vector3 Vk, float Uk, Vector2 Tangent, float Sc)
    {
        public Vector2 At(float u)
        {
            if (U1 - U0 < 1e-3f) return new Vector2(Vk.X + Tangent.X * (u - Uk) / Sc, Vk.Z + Tangent.Y * (u - Uk) / Sc);
            float f = (u - U0) / (U1 - U0);
            return new Vector2(P0.X + (P1.X - P0.X) * f, P0.Z + (P1.Z - P0.Z) * f);
        }
    }

    private static float LineAt(BuildingMeshBuilder.MeshData m, int bi, int t, float u, float at, float y)
    {
        int k0 = m.TriangleAt(bi, t);
        if (k0 < 0) return float.NaN;
        int k1 = End(m, bi, t, k0), best = k0;
        float bestOut = float.MaxValue;
        for (int j = k0; j + 2 < k1; j += 3)
        {
            if (!Bary(m.Vertices[j], m.Vertices[j + 1], m.Vertices[j + 2], m.Uvs[j].X, m.Uvs[j + 1].X, m.Uvs[j + 2].X, u, y, out float s, out float r)) continue;
            float outside = MathF.Max(0f, MathF.Max(-s, MathF.Max(-r, s + r - 1f)));
            if (outside < bestOut) { bestOut = outside; best = j; }
            if (outside <= 1e-4f) break;
        }
        float da = StoreyFoot.DropOf(m.Uv2s[best].X), dc = StoreyFoot.DropOf(m.Uv2s[best + 1].X), dd = StoreyFoot.DropOf(m.Uv2s[best + 2].X);
        if (float.IsNaN(da) || float.IsNaN(dc) || float.IsNaN(dd)) return float.NaN;
        Bary(m.Vertices[best], m.Vertices[best + 1], m.Vertices[best + 2], m.Uvs[best].X, m.Uvs[best + 1].X, m.Uvs[best + 2].X, at, y, out float s2, out float r2);
        return da + (dc - da) * s2 + (dd - da) * r2;
    }

    /// <summary>
    /// The grid's windows of the two lowest storeys on a wall triangle carrying the ground line (#3382), against the mesh
    /// before: the shader leaves one out where the line at its lower corner stands within 0.8 m of its lower edge (0.32 of a
    /// storey over the floor). Counts those drawn before and left out now, and of them the ones whose own ground (the walked
    /// surface a metre out at both sides) stands 0.8 m under that edge: a whole window left out for ground elsewhere.
    /// </summary>
    private static void CountGrid(TileId id, Building b, int bi, int t, BuildingMeshBuilder.MeshData mesh, BuildingMeshBuilder.MeshData before,
        FloorLift.Walk walk, Vector3 a, Vector3 c, Vector3 d, float ua, float uc, float ud, float umin, float umax, float baseY, float storey,
        Foot foot, Vector2 outward, ref int gridLost, CoverCount count)
    {
        const float Spacing = 3.2f, Half = 0.18f * Spacing, Clear = 0.8f, Low = 0.32f;
        for (int row = 0; row < 2; row++)
        {
            float lift = (row + Low) * storey, lo = baseY + lift;
            for (float u = (MathF.Floor(umin / Spacing) + 0.5f) * Spacing; u <= umax; u += Spacing)
            {
                if (u < umin || !Holds(a, c, d, ua, uc, ud, u, lo)) continue;
                bool Drawn(BuildingMeshBuilder.MeshData m)
                {
                    float dmin = MathF.Min(LineAt(m, bi, t, u, u - Half, lo), LineAt(m, bi, t, u, u + Half, lo));
                    return float.IsNaN(dmin) || dmin + lift >= Clear;
                }
                if (!Drawn(before) || Drawn(mesh)) continue;
                gridLost++; count.GridLost++;
                float gMax = float.MinValue;
                foreach (float side in stackalloc float[] { u - Half, u + Half })
                {
                    var fp = foot.At(side);
                    float g = walk.Surface(fp.X + outward.X, fp.Y + outward.Y);
                    if (!float.IsNaN(g)) gMax = MathF.Max(gMax, g);
                }
                if (gMax == float.MinValue || baseY - gMax + lift < Clear) continue;
                count.GridLostClear++;
                if (CmdArgs.Has("--coveredwhy"))
                    GD.Print(string.Create(CultureInfo.InvariantCulture, $"[grid-lost] {id} bi {bi} t {t} u {u:F2} row {row} ground drop {baseY - gMax:F2} at {foot.At(u).X:F1},{foot.At(u).Y:F1}"));
            }
        }
    }

    // whether triangle (a, c, d) holds facade u at height y, through its (u, y) coordinates
    private static bool Holds(Vector3 a, Vector3 c, Vector3 d, float ua, float uc, float ud, float u, float y) =>
        Bary(a, c, d, ua, uc, ud, u, y, out float s, out float r) && s >= 0f && r >= 0f && s + r <= 1f;

    // (u, y)'s weights on c and d in triangle (a, c, d), through its facade coordinates (outside it too: a value interpolated
    // over the triangle carries on linearly, as the shader's slope does); false where the triangle is flat in them
    private static bool Bary(Vector3 a, Vector3 c, Vector3 d, float ua, float uc, float ud, float u, float y, out float s, out float r)
    {
        s = r = 0f;
        float x1 = uc - ua, y1 = c.Y - a.Y, x2 = ud - ua, y2 = d.Y - a.Y;
        float det = x1 * y2 - x2 * y1;
        if (MathF.Abs(det) < 1e-5f) return false;
        float px = u - ua, py = y - a.Y;
        s = (px * y2 - x2 * py) / det;
        r = (x1 * py - px * y1) / det;
        return true;
    }

    // a solid's main wall triangles carrying a semi-basement's flag (#2423, with its blunt ends: 0.05 to 0.065)
    private static int SemiWalls(BuildingMeshBuilder.MeshData mesh, int building, int triangles)
    {
        int n = 0;
        for (int t = 0; t < triangles; t++)
        {
            int k = mesh.TriangleAt(building, t);
            if (k < 0) continue;
            float flag = mesh.Uv2s[k].Y;
            if (flag > 0.025f && flag < 0.07f) n++;
        }
        return n;
    }

    // the triangle's dress, as WallWhy reads it from the mesh: its window grid (v >= 0 somewhere), its flag, its look
    private static int ReasonOf(BuildingMeshBuilder.MeshData mesh, int k, Building b)
    {
        var uv2 = mesh.Uv2s[k];
        float storey = mesh.Frames[k * 4 + 2];
        bool windowed = mesh.Uvs[k].Y >= 0f || mesh.Uvs[k + 1].Y >= 0f || mesh.Uvs[k + 2].Y >= 0f;
        if (uv2.Y >= 4f) return 6;
        if (!windowed && storey <= 0f) return 2;
        if (uv2.Y == BuildingMeshBuilder.BlankWallFlag) return 3;
        if (uv2.Y == BuildingMeshBuilder.GarageWallFlag) return 4;
        if (uv2.Y == BuildingMeshBuilder.BlindGroundFlag) return 5;
        // a regional look rides in the wall colour's alpha (RegionalLooks.Alpha); a dressed look's stone in the dress
        return mesh.Colors[k].A < 0.999f ? 1 : 0;
    }

    /// <summary>
    /// The solid's storeys' height over the ground (its floors × 3.3 + 1 m, or its median eave over the ground under its roof
    /// faces, the floor left out) and the line their foot stands on (<see cref="StoreyFoot.Line"/>, the mesh's measure), NaN
    /// without a roof face.
    /// </summary>
    private static (float Height, float Line) StoreysHeight(Building b, FloorLift.Walk walk)
    {
        var eaves = new List<float>();
        var grounds = new List<float>();
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            var n = (c - a).Cross(d - a);
            if (n.Length() < 0.1f || Mathf.Abs(n.Y) < 0.3f * n.Length()) continue;   // a wall
            var centre = (a + c + d) / 3f;
            if (centre.Y < b.MinY + 1f) continue;   // the floor
            float g = walk.Sample(centre.X, centre.Z);
            if (float.IsNaN(g)) continue;
            eaves.Add(Mathf.Min(a.Y, Mathf.Min(c.Y, d.Y)));
            grounds.Add(g);
        }
        var es = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(eaves);
        var gs = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(grounds);
        float line = StoreyFoot.Line(b.Floors, es, gs);
        // Line sorted the eaves and left the eaves over the ground in grounds, sorted
        float over = gs.Length > 0 ? gs[gs.Length / 2] : 0f;
        return (Mathf.Max(b.Floors > 0 ? b.Floors * Storey + 1f : 0f, over), line);
    }

    // the area of a triangle's part between the heights lo and hi
    private static float BandArea(Vector3 a, Vector3 c, Vector3 d, float lo, float hi)
    {
        var poly = new List<Vector3> { a, c, d };
        poly = Clip(poly, lo, above: true);
        poly = Clip(poly, hi, above: false);
        if (poly.Count < 3) return 0f;
        var sum = Vector3.Zero;
        for (int i = 1; i + 1 < poly.Count; i++) sum += (poly[i] - poly[0]).Cross(poly[i + 1] - poly[0]);
        return sum.Length() * 0.5f;
    }

    private static List<Vector3> Clip(List<Vector3> poly, float y, bool above)
    {
        var res = new List<Vector3>(poly.Count + 2);
        for (int i = 0; i < poly.Count; i++)
        {
            var p = poly[i];
            var q = poly[(i + 1) % poly.Count];
            bool pin = above ? p.Y >= y : p.Y <= y, qin = above ? q.Y >= y : q.Y <= y;
            if (pin) res.Add(p);
            if (pin != qin) res.Add(p + (q - p) * ((y - p.Y) / (q.Y - p.Y)));
        }
        return res;
    }

    // the tile's solids' upward faces in 4 m cells: a point is under a solid when one of its faces covers it from above
    private const float Cell = 4f;

    private static Dictionary<(int, int), List<(int Building, int Tri)>> TopIndex(BuildingTile tile)
    {
        var index = new Dictionary<(int, int), List<(int, int)>>();
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
        {
            var b = tile.Buildings[bi];
            for (int t = 0; t < b.TriangleCount; t++)
            {
                var (a, c, d) = b.Tri(t);
                var n = (c - a).Cross(d - a);
                if (n.Length() < 0.01f || Mathf.Abs(n.Y) < 0.3f * n.Length()) continue;
                int x0 = (int)MathF.Floor(Mathf.Min(a.X, Mathf.Min(c.X, d.X)) / Cell), x1 = (int)MathF.Floor(Mathf.Max(a.X, Mathf.Max(c.X, d.X)) / Cell);
                int z0 = (int)MathF.Floor(Mathf.Min(a.Z, Mathf.Min(c.Z, d.Z)) / Cell), z1 = (int)MathF.Floor(Mathf.Max(a.Z, Mathf.Max(c.Z, d.Z)) / Cell);
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                    {
                        if (!index.TryGetValue((x, z), out var l)) index[(x, z)] = l = new List<(int, int)>(4);
                        l.Add((bi, t));
                    }
            }
        }
        return index;
    }

    // a wall triangle against another solid: just past it, on either side, another solid's top covers the point above it
    private static bool Against(BuildingTile tile, Dictionary<(int, int), List<(int Building, int Tri)>> tops, int self, Vector3 centre, Vector2 normal)
    {
        foreach (float side in (ReadOnlySpan<float>)[PartyReach, -PartyReach])
        {
            float x = centre.X + normal.X * side, z = centre.Z + normal.Y * side;
            if (!tops.TryGetValue(((int)MathF.Floor(x / Cell), (int)MathF.Floor(z / Cell)), out var l)) continue;
            foreach (var (bi, t) in l)
            {
                if (bi == self) continue;
                var (a, c, d) = tile.Buildings[bi].Tri(t);
                if (Inside(x, z, a, c, d) && Mathf.Max(a.Y, Mathf.Max(c.Y, d.Y)) > centre.Y) return true;
            }
        }
        return false;
    }

    private static bool Inside(float x, float z, Vector3 a, Vector3 b, Vector3 c)
    {
        float d1 = (x - b.X) * (a.Z - b.Z) - (a.X - b.X) * (z - b.Z);
        float d2 = (x - c.X) * (b.Z - c.Z) - (b.X - c.X) * (z - c.Z);
        float d3 = (x - a.X) * (c.Z - a.Z) - (c.X - a.X) * (z - a.Z);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }

    // the solid's regional look, as the mesh picks it (None for castles, parts, special types)
    private static string LookName(BuildingTile tile, Interiors.BuildingTypeMap types, int bi, Building b)
    {
        string canton = BuildingPlace.Canton(tile, bi);
        if (canton.Length == 0 || types.CastleOf(bi) >= 0 || types.PartOf(bi) != BuildingPart.None || types.TypeOf(bi) != BuildingType.None) return "";
        bool pitched = false;
        for (int t = 0; t < b.TriangleCount && !pitched; t++)
        {
            var (a, c, d) = b.Tri(t);
            var n = (c - a).Cross(d - a);
            pitched = n.Length() > 0.1f && n.Y > 0.3f * n.Length() && n.Y < 0.97f * n.Length();
        }
        var look = RegionalLooks.Pick(canton, BuildingPlace.Of(tile, bi).Altitude, RegionalLooks.PlaceOf(tile, b), b, pitched,
            BuildingPlace.Seed(tile, bi), out _, BuildingPlace.Engadin(tile, bi), tile, bi);
        return look == RegionalLook.None ? "" : look.ToString();
    }
}
