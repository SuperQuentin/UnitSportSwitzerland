using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --jointaudit OUT.csv --cubes DIR [--leaf TEXT] [--bench K]</c> (#3052): where two
/// neighbouring solids' walls stand back to back (<see cref="PartyWallSlots"/>), how wide the slot between them is. Each
/// leaf of the cube bundles in <c>--cubes</c> (only those whose key contains <c>--leaf</c>) has its raw building solids
/// read in the leaf's own frame. Writes one CSV row per pair of walls back to back, and prints the pairs and solids by
/// slot width, the walls the mesh draws dark, and a RESULT line. With <c>--bench K</c> it also builds the first K leaves'
/// building meshes (High detail, in the stand-in tile's frame as EarthWorld cuts them) with the slots and without
/// (<see cref="BuildingMeshBuilder.PartyWallSlotsOff"/>), best of three each: the cost. Real data only: in no tier.
/// </summary>
public static class JointAudit
{
    public static bool Requested => CmdArgs.Has("--jointaudit");

    public static int Run()
    {
        string outPath = CmdArgs.Value(CmdArgs.All, "--jointaudit") ?? "test_output/jointaudit.csv";
        string cubes = CmdArgs.Value(CmdArgs.All, "--cubes") ?? "";
        string leafWant = CmdArgs.Value(CmdArgs.All, "--leaf") ?? "";
        int bench = (int)(CmdArgs.Double("--bench") ?? 0);
        var ci = CultureInfo.InvariantCulture;
        if (CmdArgs.Value(CmdArgs.All, "--point") is { } point) return AtPoint(point, CmdArgs.Value(CmdArgs.All, "--chunks") ?? "terrain_chunks");
        var csv = new StringBuilder("leaf,a,b,egid_a,egid_b,kind_a,kind_b,high_a,high_b,nx,nz,gap_m,overlap_m,x,z\n");
        int leaves = 0, solids = 0, slotWalls = 0, benched = 0;
        var pairsByGap = new int[4];   // touching (< 3 cm), 3-10, 10-20, 20-30 cm
        var slotSolids = 0;
        double findMs = 0, withMs = 0, withoutMs = 0;
        long darkTris = 0;
        foreach (var f in Directory.GetFiles(cubes, "*.cubl").OrderBy(p => p))
            foreach (var (key, _) in CubeBundle.ReadAllEntries(f))
            {
                string name = key.ToString();
                if (leafWant.Length > 0 && !name.Contains(leafWant)) continue;
                var leaf = CubeBundle.ReadLeaf(f, key);
                if (leaf?.Sections.FirstOrDefault(x => x.Kind == LeafKind.Buildings) is not { } bs) continue;
                var raw = LeafBuildings.Decode(bs);
                raw.Profile = leaf.Profile;
                leaves++;
                solids += raw.Buildings.Count;
                long t0 = Stopwatch.GetTimestamp();
                var slots = PartyWallSlots.Of(raw.Buildings, out var pairs);
                findMs += Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                var seenPairs = new Dictionary<(int, int), float>();
                foreach (var (a, b, fa, _, gap, overlap) in pairs)
                {
                    seenPairs[(a, b)] = seenPairs.TryGetValue((a, b), out float g) ? MathF.Min(g, gap) : gap;
                    var ba = raw.Buildings[a];
                    var bb = raw.Buildings[b];
                    var mid = fa.N * fa.Offset + new Godot.Vector2(-fa.N.Y, fa.N.X) * ((fa.T0 + fa.T1) * 0.5f);
                    csv.Append(ci, $"{name},{a},{b},{ba.Egid},{bb.Egid},{ba.Kind},{bb.Kind},{ba.MaxY - ba.MinY:F1},{bb.MaxY - bb.MinY:F1},")
                        .Append(ci, $"{fa.N.X:F3},{fa.N.Y:F3},{gap:F3},{overlap:F2},{mid.X:F1},{mid.Y:F1}\n");
                }
                foreach (float g in seenPairs.Values)
                    pairsByGap[g < PartyWallSlots.MinGapM ? 0 : g < 0.1f ? 1 : g < 0.2f ? 2 : 3]++;
                foreach (var s in slots)
                    if (s != null) { slotSolids++; slotWalls += s.Count; }
                for (int i = 0; i < raw.Buildings.Count; i++)
                {
                    var b = raw.Buildings[i];
                    for (int t = 0; t < b.TriangleCount; t++)
                    {
                        var (pa, pc, pd) = b.Tri(t);
                        if (PartyWallSlots.In(slots[i], pa, pc, pd)) darkTris++;
                    }
                }
                if (benched < bench && slots.Any(s => s != null))
                {
                    benched++;
                    var tile = Leaves.LeafStandIn.Buildings(raw, Leaves.LeafStandIn.Id(key));
                    double on = double.MaxValue, off = double.MaxValue;
                    for (int r = 0; r < 3; r++)
                    {
                        BuildingMeshBuilder.PartyWallSlotsOff = false;
                        long s0 = Stopwatch.GetTimestamp();
                        BuildingMeshBuilder.Build(tile, null, Styles.MeshDetail.High);
                        on = Math.Min(on, Stopwatch.GetElapsedTime(s0).TotalMilliseconds);
                        BuildingMeshBuilder.PartyWallSlotsOff = true;
                        s0 = Stopwatch.GetTimestamp();
                        BuildingMeshBuilder.Build(tile, null, Styles.MeshDetail.High);
                        off = Math.Min(off, Stopwatch.GetElapsedTime(s0).TotalMilliseconds);
                    }
                    BuildingMeshBuilder.PartyWallSlotsOff = false;
                    withMs += on;
                    withoutMs += off;
                }
            }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, csv.ToString());
        Console.WriteLine(string.Create(ci, $"[jointaudit] {leaves} leaves, {solids} solids"));
        Console.WriteLine(string.Create(ci, $"[jointaudit] pairs of solids back to back by the slot: touching {pairsByGap[0]}, 3-10 cm {pairsByGap[1]}, 10-20 cm {pairsByGap[2]}, 20-30 cm {pairsByGap[3]}"));
        Console.WriteLine(string.Create(ci, $"[jointaudit] {slotSolids} solids with {slotWalls} walls in a slot, {darkTris} triangles drawn dark; finding them {findMs:F0} ms in all"));
        if (benched > 0)
            Console.WriteLine(string.Create(ci, $"[jointaudit] building mesh of {benched} leaves (High, best of 3): {withMs:F0} ms with the slots, {withoutMs:F0} ms without ({(withMs - withoutMs) / benched:F1} ms a leaf)"));
        Console.WriteLine($"[jointaudit] RESULT pass: {outPath}");
        return 0;
    }

    /// <summary>
    /// <c>--point E,N --chunks DIR</c>: on the flat tile round an LV95 point (the same swissBUILDINGS3D solids as the
    /// leaves, in LV95), every pair of walls back to back up to 1 m apart within 80 m, with where it is, its gap, and the
    /// lengths by which either wall runs past the other's ends.
    /// </summary>
    private static int AtPoint(string point, string chunks)
    {
        var ci = CultureInfo.InvariantCulture;
        var p = point.Split(',');
        double e = double.Parse(p[0], ci), n = double.Parse(p[1], ci);
        var id = TileId.FromLv95(e, n);
        var (px, pz) = id.Local(e, n);
        var tile = new LocalChunkSource(chunks).LoadBuildingsAsync(id).GetAwaiter().GetResult();
        if (tile == null) { Console.WriteLine("[jointaudit] RESULT FAIL: no buildings"); return 1; }
        var faces = tile.Buildings.Select(PartyWallSlots.Faces).ToArray();
        Console.WriteLine(string.Create(ci, $"[jointaudit] walls back to back round {e:F0},{n:F0} (tile {id}, {tile.Buildings.Count} solids)"));
        for (int a = 0; a < faces.Length; a++)
            for (int b = a + 1; b < faces.Length; b++)
                foreach (var fa in faces[a])
                    foreach (var fb in faces[b])
                    {
                        float dot = fa.N.Dot(fb.N);
                        if (MathF.Abs(dot) < 0.97f) continue;
                        float sg = MathF.Sign(dot), gap = MathF.Abs(fa.Offset - sg * fb.Offset);
                        if (gap > 1f) continue;
                        float b0 = sg > 0 ? fb.T0 : -fb.T1, b1 = sg > 0 ? fb.T1 : -fb.T0;
                        float lo = MathF.Max(fa.T0, b0), hi = MathF.Min(fa.T1, b1);
                        if (hi - lo < 0.5f || MathF.Min(fa.Y1, fb.Y1) - MathF.Max(fa.Y0, fb.Y0) < 1f) continue;
                        var tan = new Godot.Vector2(-fa.N.Y, fa.N.X);
                        var mid = fa.N * fa.Offset + tan * ((lo + hi) * 0.5f);
                        if (mid.DistanceTo(new Godot.Vector2((float)px, (float)pz)) > 80f) continue;
                        double me = e + (mid.X - px), mn = n - (mid.Y - pz);
                        Console.WriteLine(string.Create(ci,
                            $"[jointaudit]   {a}|{b} at {me:F1},{mn:F1} n {fa.N.X:F2},{fa.N.Y:F2} gap {gap:F2} m over {hi - lo:F1} m, heights {fa.Y0:F0}-{fa.Y1:F0} / {fb.Y0:F0}-{fb.Y1:F0}, ends past: {b0 - fa.T0:F2} {fa.T1 - b1:F2}, egid {tile.Buildings[a].Egid}|{tile.Buildings[b].Egid}"));
                    }
        Console.WriteLine("[jointaudit] RESULT pass");
        return 0;
    }
}
