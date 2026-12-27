using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>--groundcheck [--chunks dir] [--ground-tiles E,N;E,N]</c> (#1417): where buildings meet the
/// ground, measured on real tiles through the code the chunk build runs. Real data only (no tier):
/// <c>godot --headless --path . -- --groundcheck --chunks D:/.../terrain_chunks --systems ui</c>.
///
/// <para>
/// Walls: every bottom edge on the solid's base, cut into the footing pieces, against the ground the
/// ring draws (the stride-1 grid decimated to the ring's stride): the gap histogram, the pieces and
/// buildings left with no footing over a gap, and the footings whose foot ends over drawn ground
/// (a slot under a footing). Doors: the sill against the ground 0.8 m in front at both jambs
/// (buried over 10 cm, floating over 15 cm after the stoop). Each at the ring strides 1/2/4/10, so
/// the LOD mismatch shows. Output also goes to <c>test_output/ground/groundcheck.txt</c>.
/// The road-to-facade strip slope histogram of the issue is not measured: it needs the road
/// surface the terrain pass changes, which the later terrain issue owns.
/// </para>
/// </summary>
public static class GroundCheck
{
    public static bool Requested => CmdArgs.Has("--groundcheck");

    private static readonly int[] Strides = [1, 2, 4, 10];
    private static readonly string[] Bins = ["<0.05", "0.05-1", "1-3", "3-10", ">10"];

    private static readonly (string Name, int E, int N)[] Default =
        [("Sion", 2597, 1119), ("Lausanne", 2538, 1152), ("Zermatt", 2623, 1095)];

    private static int Bin(float gap) => gap < 0.05f ? 0 : gap < 1f ? 1 : gap < 3f ? 2 : gap < 10f ? 3 : 4;

    public static int Run()
    {
        // numbers print the same on every locale (a French one writes 0,05)
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        string dir = CmdArgs.Value(CmdArgs.All, "--chunks") ?? "terrain_chunks";
        var tiles = new List<(string Name, TileId Id)>();
        if (CmdArgs.Value(CmdArgs.All, "--ground-tiles", 1, true) is { } list)
            foreach (var part in list.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var en = part.Split(',');
                if (en.Length == 2 && int.TryParse(en[0], out int e) && int.TryParse(en[1], out int n)) tiles.Add(($"{e}_{n}", new TileId(e, n)));
            }
        else tiles.AddRange(Default.Select(t => (t.Name, new TileId(t.E, t.N))));

        var src = new LocalChunkSource(dir);
        var o = new StringBuilder();
        void Say(string s) { o.AppendLine(s); GD.Print($"[groundcheck] {s}"); }
        int measured = 0;
        foreach (var (name, id) in tiles)
        {
            var bt = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            var full = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            if (bt == null || full == null) { Say($"{name} ({id}): no tile in {dir}"); continue; }
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            measured++;
            Say($"== {name} tile {id.E},{id.N}: {bt.Buildings.Count} buildings");
            // the doors as the build gets them: the stride-1 grid for rings 0-2 (strides 1, 2, 4), none at the coarse ring
            HouseRows.Read(bt, src.LoadAddressesAsync(id).GetAwaiter().GetResult());
            TownBlocks.Apply(bt, src.LoadAddressesAsync(id).GetAwaiter().GetResult());   // town blocks and blocks of houses under a minor record (#2385, #2672)
            FloorLift.Apply(bt, full, roads);   // as the game's chain does (#2271); --no-floorlift for the before
            var doorsFine = BuildingFootprint.ComputeDoors(bt, roads, full);
            var doorsCoarse = BuildingFootprint.ComputeDoors(bt, roads, null);
            StreetFronts(bt, doorsFine, full, roads, Say);
            Floors(bt, full, roads, Say);
            if (CmdArgs.Value(CmdArgs.All, "--ground-at") is { } atArg)
            {
                Dump(bt, doorsFine, full, roads, atArg, Say);
                CoverNear(bt, full, roads, src.LoadCoverAsync(id).GetAwaiter().GetResult(), atArg, Say);
            }
            foreach (int s in Strides)
            {
                var drawn = s == 1 ? full : full.Decimate(s);
                Walls(bt, full, drawn, s, Say);
                Doors(bt, s >= ChunkFormat.CoarseStride ? doorsCoarse : doorsFine, drawn, s, Say);
            }
        }
        string outDir = System.IO.Path.Combine("test_output", "ground");
        try { System.IO.Directory.CreateDirectory(outDir); System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "groundcheck.txt"), o.ToString()); }
        catch (Exception e) { GD.PushWarning($"[groundcheck] cannot write the report: {e.Message}"); }
        GD.Print($"[groundcheck] RESULT: {(measured > 0 ? "ok" : "FAILED (no tile measured)")}, {measured} tile(s)");
        return measured > 0 ? 0 : 1;
    }

    private static void Walls(BuildingTile bt, ChunkGrid full, ChunkGrid drawn, int stride, Action<string> say)
    {
        float Ground(ChunkGrid g, Vector3 p) { var (e, n) = bt.Id.Global(p.X, p.Z); return (float)g.SampleMeshHeight(e, n); }
        var footings = BuildingMeshBuilder.FootingsForRing(bt, full, stride);
        var byBuilding = footings.GroupBy(f => f.Building).ToDictionary(g => g.Key, g => g.ToList());
        var hist = new int[5];
        var bare = new int[5];
        int pieces = 0, uncovered = 0, bareBuildings = 0, slots = 0, buildingsWithGap = 0, offPieces = 0, offBare = 0;
        float worstSlot = 0, worstDiff = 0, worstBare = 0;
        double worstAtE = 0, worstAtN = 0;
        for (int bi = 0; bi < bt.Buildings.Count; bi++)
        {
            var b = bt.Buildings[bi];
            if (!BuildingMeshBuilder.Drawn(b)) continue;
            bool anyGap = false, anyFooting = byBuilding.ContainsKey(bi);
            foreach (var (p, q, onBase) in BuildingMeshBuilder.BottomEdges(b))
            {
                float len = new Vector2(q.X - p.X, q.Z - p.Z).Length();
                int count = Mathf.Max(1, Mathf.CeilToInt(len / BuildingMeshBuilder.FootingStep));
                for (int i = 0; i < count; i++)
                {
                    var e0 = p.Lerp(q, (float)i / count);
                    var e1 = p.Lerp(q, (float)(i + 1) / count);
                    float gap = Mathf.Max(e0.Y - Ground(drawn, e0), e1.Y - Ground(drawn, e1));
                    bool covered = byBuilding.TryGetValue(bi, out var mine) && mine.Any(f => Near(f, e0, e1));
                    if (!onBase)
                    {
                        // a wall that starts above its base: only the clear cases (under a storey, over the ground)
                        if (gap > 0.05f && gap <= BuildingMeshBuilder.FootingMax) { offPieces++; if (!covered) offBare++; }
                        continue;
                    }
                    worstDiff = Mathf.Max(worstDiff, Mathf.Abs(Ground(full, e0) - Ground(drawn, e0)));
                    pieces++;
                    int bin = Bin(gap);
                    hist[bin]++;
                    if (gap < 0.05f) continue;
                    anyGap = true;
                    if (!covered)
                    {
                        uncovered++;
                        bare[bin]++;
                        if (gap > worstBare) { worstBare = gap; (worstAtE, worstAtN) = bt.Id.Global(e0.X, e0.Z); }
                    }
                }
            }
            if (anyGap) { buildingsWithGap++; if (!anyFooting) bareBuildings++; }
        }
        // a slot under a footing: the foot ends above the ground the ring draws (ends and middle)
        foreach (var f in footings)
        {
            float worst = 0;
            foreach (float u in new[] { 0f, 0.5f, 1f })
            {
                var at = f.A.Lerp(f.B, u);
                float foot = Mathf.Lerp(f.GroundA, f.GroundB, u) - f.Below;
                worst = Mathf.Max(worst, foot - Ground(drawn, at));
            }
            if (worst > 0.05f) slots++;
            worstSlot = Mathf.Max(worstSlot, worst);
        }
        say($"  walls stride {stride}: {pieces} base pieces; gap {string.Join(" ", Bins.Select((n, i) => $"{n}={hist[i]}"))}; "
            + $"over a gap with NO footing {uncovered} pieces ({string.Join(" ", Bins.Skip(1).Select((n, i) => $"{n}={bare[i + 1]}"))}, worst {worstBare:F1} m"
            + (worstBare > 0 ? $" at --at {worstAtE:F0},{worstAtN:F0}" : "") + $"); {bareBuildings}/{buildingsWithGap} gapped buildings have NO footing at all; "
            + $"{footings.Count} footings, {slots} end above drawn ground (worst {worstSlot:F2} m); drawn vs stride-1 ground at the base worst {worstDiff:F2} m; "
            + $"off-base wall bottoms over a gap (<=3 m): {offPieces} pieces, {offBare} with NO footing");
    }

    private static bool Near(BuildingMeshBuilder.Footing f, Vector3 a, Vector3 b) =>
        (f.A.DistanceTo(a) < 0.02f && f.B.DistanceTo(b) < 0.02f) || (f.A.DistanceTo(b) < 0.02f && f.B.DistanceTo(a) < 0.02f);

    /// <summary>
    /// Street fronts (#2271): every drawn door with a road's blend within <see cref="StreetReachM"/> in front, its sill
    /// against the surface walked 0.8 m in front (the collision floor: the stride-1 ground with the road blend at
    /// clearance 0, the road's and sidewalk's own height where they lie) and against the raw ground there. Binned by how
    /// far the walk stands over the sill; "blend" counts the doors buried only by the blend (the raw ground is under the
    /// sill), "seat" those whose raw ground already buries them (a base seated under the street).
    /// </summary>
    private static void StreetFronts(BuildingTile bt, DoorSpot[] doors, ChunkGrid full, RoadTile? roads, Action<string> say)
    {
        if (roads == null) { say("  street fronts: no road tile"); return; }
        var blend = TerrainMeshBuilder.ComputeRoadBlend(roads);
        var walk = TerrainMeshBuilder.BuildCollisionMap(full, null, blend);
        var touched = new HashSet<int>(blend.Cells);
        int size = full.Size;
        float Walk(Vector3 p)
        {
            float u = Mathf.Clamp(p.X, 0, size - 1.001f), v = Mathf.Clamp(p.Z, 0, size - 1.001f);
            int c = (int)u, r = (int)v; float fu = u - c, fv = v - r;
            float a = Mathf.Lerp(walk[r * size + c], walk[r * size + c + 1], fu), b = Mathf.Lerp(walk[(r + 1) * size + c], walk[(r + 1) * size + c + 1], fu);
            return Mathf.Lerp(a, b, fv);
        }
        float Raw(Vector3 p) { var (e, n) = bt.Id.Global(p.X, p.Z); return (float)full.SampleMeshHeight(e, n); }
        bool Street(DoorSpot d)
        {
            for (float t = 0.5f; t <= StreetReachM; t += 0.5f)
            {
                var q = d.Position + d.Outward * t;
                int c = Mathf.RoundToInt(q.X), r = Mathf.RoundToInt(q.Z);
                if (c >= 0 && r >= 0 && c < size && r < size && touched.Contains(r * size + c)) return true;
            }
            return false;
        }
        string[] bins = ["<0.1", "0.1-0.9", "0.9-2.6", ">2.6"];
        int Bin(float over) => over < 0.1f ? 0 : over < 0.9f ? 1 : over < 2.6f ? 2 : 3;
        var all = new int[4]; var fronts = new int[4];
        int byBlend = 0, bySeat = 0, total = 0;
        var worst = new List<(float Over, string What)>();
        foreach (var d in doors)
        {
            if (d.Width <= 0 || d.Vehicle || !BuildingMeshBuilder.Drawn(bt.Buildings[d.Index]) || !Street(d)) continue;
            total++;
            var along = new Vector3(-d.Outward.Z, 0, d.Outward.X);
            float hw = Mathf.Min(d.Width / 2, 1.5f);
            var front = d.Position + d.Outward * 0.8f;
            float w = Mathf.Max(Walk(front), Mathf.Max(Walk(front - along * hw), Walk(front + along * hw)));
            float raw = Mathf.Max(Raw(front), Mathf.Max(Raw(front - along * hw), Raw(front + along * hw)));
            float over = w - d.Position.Y;
            int bin = Bin(over);
            all[bin]++;
            if (d.Span > 0) fronts[bin]++;
            if (bin > 0)
            {
                if (raw - d.Position.Y < 0.1f) byBlend++; else bySeat++;
                var at = bt.Id.Global(d.Position.X, d.Position.Z);
                worst.Add((over, $"--at {at.E:F0},{at.N:F0} #{d.Index} slot {d.Slot}{(d.Span > 0 ? " front" : "")} sill {d.Position.Y:F2} walk {w:F2} raw {raw:F2}"));
            }
        }
        string Hist(int[] h) => string.Join(" ", h.Select((c, i) => $"{bins[i]}:{c}"));
        say($"  street fronts: {total} street doors, walk over sill {Hist(all)}; glazed fronts {Hist(fronts)}; buried by the blend {byBlend}, by the seat {bySeat}"
            + (worst.Count > 0 ? "; worst: " + string.Join(" | ", worst.OrderByDescending(w => w.Over).Take(5).Select(w => $"{w.Over:F2} m {w.What}")) : ""));
    }

    /// <summary>
    /// <c>--ground-at E,N</c>: the buildings within 30 m of a point (in this tile), each with its base, top and storeys,
    /// and every door's sill against the raw ground, the walk (collision, blend at clearance 0) and the drawn ground
    /// (blend at the visual clearance) 0.8 m in front; then the same three at the point itself.
    /// </summary>
    /// <summary>
    /// The cover within 25 m of the <c>--ground-at</c> point, as the tile has it and as the game draws it (village yards, #2388),
    /// each class with how many of its lattice points lie on ground steeper than 15 % and 30 %.
    /// </summary>
    private static void CoverNear(BuildingTile bt, ChunkGrid full, RoadTile? roads, byte[]? cover, string atArg, Action<string> say)
    {
        var en = atArg.Split(',');
        if (cover is null || en.Length != 2 || !double.TryParse(en[0], out double ae) || !double.TryParse(en[1], out double an)) return;
        var (lx, lz) = bt.Id.Local(ae, an);
        var drawn = VillageGround.Apply(cover, bt, bt.Id, full) ?? cover;
        int n = ChunkFormat.GridSize;
        float step = (float)ChunkFormat.SpacingM;
        var h = TerrainMeshBuilder.DequantizedHeights(full);
        // the drawn ground: the road blend's cuts and banks included
        if (CmdArgs.Has("--ground-drawn") && roads != null)
            TerrainMeshBuilder.ApplyRoadBlend(h, TerrainMeshBuilder.ComputeRoadBlend(roads), TerrainMeshBuilder.VisualBlendClearance);
        var raw = new SortedDictionary<string, int[]>();
        var seen = new SortedDictionary<string, int[]>();
        for (int r = 1; r < n - 1; r++)
            for (int c = 1; c < n - 1; c++)
            {
                float dx = c * step - (float)lx, dz = r * step - (float)lz;
                if (dx * dx + dz * dz > 25f * 25f) continue;
                int i = r * n + c;
                float gx = (h[i + 1] - h[i - 1]) / (2 * step), gz = (h[i + n] - h[i - n]) / (2 * step);
                float slope = MathF.Sqrt(gx * gx + gz * gz);
                void Add(SortedDictionary<string, int[]> d, byte k)
                {
                    string name = ((CoverClass)k).ToString();
                    if (!d.TryGetValue(name, out var v)) d[name] = v = new int[3];
                    v[0]++;
                    if (slope > 0.15f) v[1]++;
                    if (slope > 0.30f) v[2]++;
                }
                Add(raw, cover[i]);
                Add(seen, drawn[i]);
            }
        string Line(SortedDictionary<string, int[]> d) => string.Join(", ", d.Select(kv => $"{kv.Key} {kv.Value[0]} (>15% {kv.Value[1]}, >30% {kv.Value[2]})"));
        say($"  cover within 25 m, tile: {Line(raw)}");
        say($"  cover within 25 m, drawn: {Line(seen)}");
    }

    private static void Dump(BuildingTile bt, DoorSpot[] doors, ChunkGrid full, RoadTile? roads, string atArg, Action<string> say)
    {
        var en = atArg.Split(',');
        if (en.Length != 2 || !double.TryParse(en[0], out double ae) || !double.TryParse(en[1], out double an)) return;
        if (TileId.FromLv95(ae, an) != bt.Id) return;
        var (lx, lz) = bt.Id.Local(ae, an);
        var point = new Vector3((float)lx, 0, (float)lz);
        var blend = roads != null ? TerrainMeshBuilder.ComputeRoadBlend(roads) : null;
        var walk = TerrainMeshBuilder.BuildCollisionMap(full, null, blend);
        var seen = TerrainMeshBuilder.DequantizedHeights(full);
        if (blend != null) TerrainMeshBuilder.ApplyRoadBlend(seen, blend, TerrainMeshBuilder.VisualBlendClearance);
        int size = full.Size;
        float At(float[] map, Vector3 p)
        {
            float u = Mathf.Clamp(p.X, 0, size - 1.001f), v = Mathf.Clamp(p.Z, 0, size - 1.001f);
            int c = (int)u, r = (int)v; float fu = u - c, fv = v - r;
            return Mathf.Lerp(Mathf.Lerp(map[r * size + c], map[r * size + c + 1], fu), Mathf.Lerp(map[(r + 1) * size + c], map[(r + 1) * size + c + 1], fu), fv);
        }
        float Raw(Vector3 p) { var (e, n) = bt.Id.Global(p.X, p.Z); return (float)full.SampleMeshHeight(e, n); }
        say($"  at {ae:F0},{an:F0}: raw {Raw(point):F2} walk {At(walk, point):F2} drawn {At(seen, point):F2}");
        // a camera put there inside a solid sees its doors and fittings from behind with its walls culled (#2532): the nearest
        // spot 1.5 m clear of every solid
        bool Clear(float x, float z)
        {
            for (int k = 0; k < 9; k++)
            {
                float ox = k == 8 ? 0 : MathF.Cos(k * MathF.PI / 4) * 1.5f, oz = k == 8 ? 0 : MathF.Sin(k * MathF.PI / 4) * 1.5f;
                foreach (var b in bt.Buildings) if (b.Covers(x + ox, z + oz)) return false;
            }
            return true;
        }
        if (!Clear(point.X, point.Z))
            for (int ring = 1; ring <= 20; ring++)
            {
                bool found = false;
                for (int k = 0; k < ring * 8 && !found; k++)
                {
                    float a = k * MathF.Tau / (ring * 8), x = point.X + MathF.Cos(a) * ring, z = point.Z + MathF.Sin(a) * ring;
                    if (!Clear(x, z)) continue;
                    var (ce, cn) = bt.Id.Global(x, z);
                    say($"  the point is in or by a solid; the nearest clear spot is --at {ce:F0},{cn:F0}, {ring} m away");
                    found = true;
                }
                if (found) break;
            }
        // the game keeps only the doors that open onto a planned room (DoorWarden): mark the rest
        var opens = DoorWarden.Openable(bt, doors).Select(d => (d.Index, d.Slot)).ToHashSet();
        bool Near(Building b)
        {
            var t = b.Triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
                if (new Vector2(t[i] - point.X, t[i + 2] - point.Z).Length() < 30f) return true;
            return false;
        }
        for (int bi = 0; bi < bt.Buildings.Count; bi++)
        {
            var b = bt.Buildings[bi];
            var own = doors.Where(d => d.Index == bi).ToList();
            if (!Near(b) && !own.Any(d => (d.Position with { Y = 0 }).DistanceTo(point) < 30f)) continue;
            var (storeyH, storeys) = InteriorGenerator.Storeys(b);
            // the ground along the solid's outline: its lowest and highest, against the base
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i + 2 < b.Triangles.Length; i += 3)
            {
                if (MathF.Abs(b.Triangles[i + 1] - b.MinY) > 0.05f) continue;
                var v = new Vector3(b.Triangles[i], 0, b.Triangles[i + 2]);
                float w = At(walk, v); lo = Mathf.Min(lo, w); hi = Mathf.Max(hi, w);
            }
            say($"  #{bi} {b.Kind} base {b.MinY:F2} top {b.MaxY:F2}, {storeys} storeys of {storeyH:F2} m; walk at its base corners {lo:F2}..{hi:F2}; {own.Count} doors{(b.Covers(point.X, point.Z) ? "; the point is inside it" : "")}");
            foreach (var d in own)
            {
                var f = d.Position + d.Outward * 0.8f;
                say($"    slot {d.Slot}{(d.Unit ? " unit" : "")}{(d.Span > 0 ? " front" : "")}{(opens.Contains((d.Index, d.Slot)) ? "" : " DROPPED")} at {d.Position.X - point.X:F0},{d.Position.Z - point.Z:F0}: sill {d.Position.Y:F2} (base+{d.Position.Y - b.MinY:F2}) h {d.Height:F2} steps {d.Steps}"
                    + $" | front raw {Raw(f):F2} walk {At(walk, f):F2} drawn {At(seen, f):F2}"
                    + $" | --at {bt.Id.Global(d.Position.X, d.Position.Z).Item1:F0},{bt.Id.Global(d.Position.X, d.Position.Z).Item2:F0} outward {d.Outward.X:F2},{d.Outward.Z:F2} wall {Mathf.RadToDeg(Mathf.Atan2(-d.Outward.X, -d.Outward.Z)):F0}");
            }
        }
    }

    /// <summary>
    /// Ground floors against the street (#2271): for every building with storeys on a street, the median walked ground
    /// along its street-facing base over its ground floor (<see cref="Building.FloorY"/>), binned; over 0.9 m the
    /// ground-floor windows (their sill about 0.9 m up) are under the pavement.
    /// </summary>
    private static void Floors(BuildingTile bt, ChunkGrid full, RoadTile? roads, Action<string> say)
    {
        var walk = new FloorLift.Walk(full, roads != null ? TerrainMeshBuilder.ComputeRoadBlend(roads) : null);
        string[] bins = ["<0.3", "0.3-0.9", "0.9-2.6", ">2.6"];
        var h = new int[4];
        int lifted = 0;
        float liftSum = 0;
        foreach (var b in bt.Buildings)
        {
            if (!BuildingMeshBuilder.Drawn(b) || BuildingMeshBuilder.Storeys(b).Count <= 0) continue;
            float w = FloorLift.StreetWalk(b, walk, out bool street);
            if (!street || float.IsNaN(w)) continue;
            float over = w - b.FloorY;
            h[over < 0.3f ? 0 : over < 0.9f ? 1 : over < 2.6f ? 2 : 3]++;
            if (b.FloorLift > 0.01f) { lifted++; liftSum += b.FloorLift; }
        }
        say($"  ground floors on a street: street over the floor {string.Join(" ", h.Select((c, i) => $"{bins[i]}:{c}"))}; lifted {lifted}"
            + (lifted > 0 ? $", by {liftSum / lifted:F2} m on average" : ""));
    }

    /// <summary>A door is a street door when the road blend reaches this close in front of it, m.</summary>
    private const float StreetReachM = 6f;

    private static void Doors(BuildingTile bt, DoorSpot[] doors, ChunkGrid drawn, int stride, Action<string> say)
    {
        float Ground(Vector3 p) { var (e, n) = bt.Id.Global(p.X, p.Z); return (float)drawn.SampleMeshHeight(e, n); }
        int total = 0, buried = 0, floating = 0, stoops = 0, level = 0;
        var worst = new List<(float Off, string What)>();
        foreach (var d in doors)
        {
            if (d.Width <= 0 || !BuildingMeshBuilder.Drawn(bt.Buildings[d.Index])) continue;
            total++;
            var along = new Vector3(-d.Outward.Z, 0, d.Outward.X);
            float hw = Mathf.Min(d.Width / 2, 1.5f);
            var front = d.Position + d.Outward * 0.8f;
            float gl = Ground(front - along * hw), gr = Ground(front + along * hw), gm = Ground(front);
            float high = Mathf.Max(gm, Mathf.Max(gl, gr)), low = Mathf.Min(gm, Mathf.Min(gl, gr));
            float sill = d.Position.Y;
            // a stoop's steps close the drop by their rise each
            float drop = sill - low - d.Steps * d.Rise;
            if (d.Steps > 0) stoops++;
            var doorAt = bt.Id.Global(d.Position.X, d.Position.Z);
            string where = $"--at {doorAt.E:F0},{doorAt.N:F0} slot {d.Slot} sill {sill:F2} front {low:F2}..{high:F2} steps {d.Steps}";
            if (high - sill > 0.1f) { buried++; worst.Add((high - sill, "buried " + where)); }
            else if (drop > 0.15f) { floating++; worst.Add((drop, "floating " + where)); }
            else level++;
        }
        say($"  doors stride {stride}: {total} doors; buried>10cm {buried}, floating>15cm {floating}, with a stoop {stoops}, level {level}"
            + (worst.Count > 0 ? "; worst: " + string.Join(" | ", worst.OrderByDescending(w => w.Off).Take(3).Select(w => $"{w.Off:F2} m {w.What}")) : ""));
    }
}
