using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Builds mesh/collision arrays from a chunk grid. Everything here is pure C# arrays and
/// worker-thread safe; Godot resources (ArrayMesh, shapes) are created by the caller on
/// the main thread. Local origin is the tile's NW corner: +x east, +z south, y altitude.
/// </summary>
public static partial class TerrainMeshBuilder
{
    /// <param name="Normals">Per vertex, smoothed over a few metres of the drawn heights
    /// (<see cref="SmoothNormal"/>): what the terrain body lights steep ground by, where the facets
    /// are the height data's noise (#883). Straight up where there is nothing to smooth (cut walls,
    /// the far horizon): the body then keeps its facet light. Skirts copy their rim.</param>
    public sealed record MeshData(Vector3[] Vertices, Color[] Colors, Vector3[] Normals, int[] Indices);

    /// <summary>
    /// How far either side of a vertex its normal is smoothed: the 1-2 m facets of a cliff tilt
    /// every which way with the height data's noise, and a wall only reads as one at a few metres.
    /// At strides of 4 m and up, the vertex's own neighbours are already that far.
    /// </summary>
    private const float NormalReachM = 3f;

    /// <summary>
    /// Indexed grid mesh at the given stride with skirts on all four edges (skirts hide
    /// cracks at LOD-ring transitions; same-LOD tile seams are exact by construction).
    ///
    /// <para>
    /// <paramref name="blendedHeights"/>, when given, is a full-resolution height array to use
    /// instead of the grid's own. The tile build does not use it: it blends roads into an
    /// existing surface with <see cref="PatchSurface"/>, which only touches corridor cells.
    /// </para>
    /// </summary>
    public static MeshData BuildSurface(ChunkGrid grid, int stride, IReadOnlySet<int>? holes = null,
        byte[]? cover = null, float[]? blendedHeights = null,
        IReadOnlyList<RoadMeshBuilder.TunnelPortal>? portals = null) =>
        FinishSurface(BuildSurfaceCore(grid, stride, holes, cover, blendedHeights), grid, stride, holes, portals);

    /// <summary>
    /// The grid and its skirts, without the cut walls. Kept separately by the tile build so the
    /// road-blended version can be made by <see cref="PatchSurface"/> — moving the few vertices
    /// under road corridors — instead of rebuilding a million vertices a second time.
    /// </summary>
    /// <param name="detail">The visual style's mesh detail; only <see cref="Styles.MeshDetail.Low"/> exists so far.</param>
    public static MeshData BuildSurfaceCore(ChunkGrid grid, int stride, IReadOnlySet<int>? holes = null,
        byte[]? cover = null, float[]? blendedHeights = null, Styles.MeshDetail detail = Styles.MeshDetail.Low)
    {
        int last = ChunkFormat.GridSize - 1;      // 1000
        if (last % stride != 0)
            throw new ArgumentException($"Stride {stride} must divide {last}");
        // A decimated grid can serve any render coarser than itself, and nothing finer — asking
        // for stride 4 from a stride-10 tile would silently repeat every third vertex.
        if (stride % grid.Stride != 0)
            throw new ArgumentException(
                $"Cannot render {grid.Id} at stride {stride} from a stride-{grid.Stride} grid");
        int m = last / stride + 1;                // vertices per side
        float quad = (float)(stride * ChunkFormat.SpacingM);
        float skirtDepth = 2f * quad;

        var vertices = new Vector3[m * m + 4 * m];
        var colors = new Color[m * m + 4 * m];
        var normals = new Vector3[m * m + 4 * m];
        var indices = new int[(m - 1) * (m - 1) * 6 + 4 * (m - 1) * 6];

        for (int r = 0; r < m; r++)
            for (int c = 0; c < m; c++)
            {
                int fc = c * stride, fr = r * stride;
                float alt = blendedHeights != null
                    ? blendedHeights[fr * ChunkFormat.GridSize + fc]
                    : (float)grid.HeightMetersAt(fc, fr);
                vertices[r * m + c] = new Vector3(c * quad, alt, r * quad);

                colors[r * m + c] = (cover == null
                    ? CoverPalette.ColorFor(CoverClass.Open, alt, CoverPalette.Hash(fc, fr))
                    : BoundaryBlendedColor(cover, fc, fr, alt, stride, last))
                    .SrgbToLinear();
            }

        int ii = 0;
        for (int r = 0; r < m - 1; r++)
            for (int c = 0; c < m - 1; c++)
            {
                // tunnel portals (only meaningful at fine LODs — see IsHole)
                if (holes != null && stride <= MaxHoleStride && IsHole(holes, c, r, stride)) continue;

                int v00 = r * m + c;
                int v10 = v00 + 1;
                int v01 = v00 + m;
                int v11 = v01 + 1;
                // clockwise seen from above (Godot front face), along the one diagonal Jolt's
                // height field splits its cells by too: the ground drawn is the ground stood on (#883)
                indices[ii++] = v00; indices[ii++] = v10; indices[ii++] = v01;
                indices[ii++] = v10; indices[ii++] = v11; indices[ii++] = v01;
            }

        for (int r = 0; r < m; r++)
            for (int c = 0; c < m; c++)
                normals[r * m + c] = SmoothNormal(vertices, m, quad, c, r);

        // skirts: rim vertices duplicated and dropped, quads between rim and dropped rim
        int sv = m * m;
        ii = AddSkirt(vertices, colors, normals, indices, ii, ref sv, Enumerable.Range(0, m).Select(c => c).ToArray(), m, skirtDepth);                       // north row r=0
        ii = AddSkirt(vertices, colors, normals, indices, ii, ref sv, Enumerable.Range(0, m).Select(c => (m - 1) * m + c).ToArray(), m, skirtDepth);         // south row
        ii = AddSkirt(vertices, colors, normals, indices, ii, ref sv, Enumerable.Range(0, m).Select(r => r * m).ToArray(), m, skirtDepth);                   // west col
        ii = AddSkirt(vertices, colors, normals, indices, ii, ref sv, Enumerable.Range(0, m).Select(r => r * m + (m - 1)).ToArray(), m, skirtDepth);         // east col

        // carved quads leave unused slots at the tail; trim so they don't render as
        // degenerate triangles fanning out from vertex 0
        if (ii != indices.Length)
            Array.Resize(ref indices, ii);

        return new MeshData(vertices, colors, normals, indices);
    }

    /// <summary>
    /// The normal at grid vertex (c, r), from the height differences across ±<see cref="NormalReachM"/>
    /// on three rows (columns) through it: a box of slopes, so one noisy sample does not tilt it.
    /// Clamped at the tile's edges, one-sided there.
    /// </summary>
    private static Vector3 SmoothNormal(Vector3[] vertices, int m, float quad, int c, int r)
    {
        int k = Math.Max(1, (int)MathF.Ceiling(NormalReachM / quad));
        int c0 = Math.Max(c - k, 0), c1 = Math.Min(c + k, m - 1);
        int r0 = Math.Max(r - k, 0), r1 = Math.Min(r + k, m - 1);
        float dx = 0, dz = 0;
        ReadOnlySpan<int> rows = [r0, r, r1], cols = [c0, c, c1];
        foreach (int rr in rows) dx += vertices[rr * m + c1].Y - vertices[rr * m + c0].Y;
        foreach (int cc in cols) dz += vertices[r1 * m + cc].Y - vertices[r0 * m + cc].Y;
        dx /= 3f * (c1 - c0) * quad;
        dz /= 3f * (r1 - r0) * quad;
        return new Vector3(-dx, 1f, -dz).Normalized();
    }

    /// <summary>
    /// A surface core with building sites' pits dug into it (#619): every triangle reaching into a
    /// pit clipped to outside it, and the pit lined with walls, floor and ramp
    /// (<see cref="Construction.PitTerrain"/>). After <see cref="PatchSurface"/>, which moves the grid's
    /// own vertices only, and before <see cref="FinishSurface"/>.
    /// </summary>
    public static MeshData CutPits(MeshData core, int stride, IReadOnlyList<Construction.PitCut> pits)
    {
        if (pits.Count == 0) return core;
        int m = (ChunkFormat.GridSize - 1) / stride + 1;
        var (v, c, n, i) = Construction.PitTerrain.Cut(core.Vertices, core.Colors, core.Normals, core.Indices, m,
            (float)(stride * ChunkFormat.SpacingM), pits);
        return new MeshData(v, c, n, i);
    }

    /// <summary>Adds the walls lining any carved tunnel opening to a surface core.</summary>
    public static MeshData FinishSurface(MeshData core, ChunkGrid grid, int stride,
        IReadOnlySet<int>? holes, IReadOnlyList<RoadMeshBuilder.TunnelPortal>? portals)
    {
        if (holes is not { Count: > 0 } || stride > MaxHoleStride) return core;
        int m = (ChunkFormat.GridSize - 1) / stride + 1;
        return AppendCutWalls(core, grid, holes, stride, m, (float)(stride * ChunkFormat.SpacingM), portals);
    }

    /// <summary>
    /// A copy of <paramref name="core"/> with every vertex under a road corridor moved to its
    /// blended height (and recoloured, since the palette bands by altitude), and the skirts
    /// re-dropped from the moved rim. Byte-for-byte what <see cref="BuildSurfaceCore"/> gives
    /// with the blended height map, at the cost of the corridor cells rather than the tile.
    /// </summary>
    public static MeshData PatchSurface(MeshData core, ChunkGrid grid, int stride, byte[]? cover,
        RoadBlend blend, double clearance)
    {
        int n = ChunkFormat.GridSize, last = n - 1;
        int m = last / stride + 1;
        float skirtDepth = 2f * (float)(stride * ChunkFormat.SpacingM);
        float quad = (float)(stride * ChunkFormat.SpacingM);
        var vertices = (Vector3[])core.Vertices.Clone();
        var colors = (Color[])core.Colors.Clone();
        var normals = (Vector3[])core.Normals.Clone();
        var moved = new List<int>();

        for (int k = 0; k < blend.Cells.Length; k++)
        {
            int cell = blend.Cells[k];
            int fr = cell / n, fc = cell - fr * n;
            if (fc % stride != 0 || fr % stride != 0) continue;

            float alt = BlendedHeight((float)grid.HeightMetersAt(fc, fr), blend, k, clearance);
            int vi = fr / stride * m + fc / stride;
            vertices[vi].Y = alt;
            moved.Add(vi);
            colors[vi] = (cover == null
                ? CoverPalette.ColorFor(CoverClass.Open, alt, CoverPalette.Hash(fc, fr))
                : BoundaryBlendedColor(cover, fc, fr, alt, stride, last)).SrgbToLinear();
        }

        // every normal whose box of slopes reaches a moved vertex
        int reach = Math.Max(1, (int)MathF.Ceiling(NormalReachM / quad));
        var stale = new bool[m * m];
        foreach (int vi in moved)
        {
            int r = vi / m, c = vi - r * m;
            for (int rr = Math.Max(r - reach, 0); rr <= Math.Min(r + reach, m - 1); rr++)
                for (int cc = Math.Max(c - reach, 0); cc <= Math.Min(c + reach, m - 1); cc++)
                    stale[rr * m + cc] = true;
        }
        for (int i = 0; i < stale.Length; i++)
            if (stale[i]) normals[i] = SmoothNormal(vertices, m, quad, i % m, i / m);

        // skirts, in the order BuildSurfaceCore laid them out: north, south, west, east
        int sv = m * m;
        for (int side = 0; side < 4; side++)
            for (int i = 0; i < m; i++, sv++)
            {
                int rim = side switch
                {
                    0 => i,
                    1 => (m - 1) * m + i,
                    2 => i * m,
                    _ => i * m + m - 1,
                };
                vertices[sv] = vertices[rim] with { Y = vertices[rim].Y - skirtDepth };
                colors[sv] = colors[rim];
                normals[sv] = normals[rim];
            }

        return new MeshData(vertices, colors, normals, core.Indices);
    }

    /// <summary>Tiles per side of one horizon block (10 x 10 km).</summary>
    public const int HorizonBlockTiles = 10;

    /// <summary>
    /// One 10 x 10 km block of the far horizon, from the region-wide 100 m lattice, in the same
    /// local frame as a tile (origin at the block's NW corner). 101 x 101 vertices, coloured by
    /// the altitude bands alone — at 30 km nobody can tell a vineyard from a meadow, and the
    /// cover raster is a per-tile file this layer exists to avoid reading. Tiles the region
    /// does not hold leave their quads out; blocks share edge vertices exactly, so there are
    /// no cracks between them and no skirts are needed. <paramref name="step"/> takes every
    /// step-th sample (2: 200 m, 51 x 51 vertices, a standalone headset's, #1112); every block of a
    /// layer takes the same one, so their edges still match.
    /// </summary>
    public static MeshData? BuildHorizonBlock(HorizonIndex horizon, int blockE, int blockN, int step = 1)
    {
        const int perTile = HorizonFormat.SamplesPerSide - 1;             // 10 quads a tile
        const int full = HorizonBlockTiles * perTile + 1;                 // 101
        int m = (full - 1) / step + 1;
        float quad = HorizonFormat.SpacingM * step;

        var vertices = new Vector3[m * m];
        var colors = new Color[m * m];
        var present = new bool[m * m];
        int any = 0;
        // the block's north-west tile: the others are its neighbours in the tile axes (x east, z south)
        var northWest = new TileId(blockE, blockN + HorizonBlockTiles - 1);

        for (int r = 0; r < m; r++)
            for (int c = 0; c < m; c++)
            {
                // the block's last column/row belongs to its last tile's east/south edge, not to
                // the neighbouring block's first tile, so the two blocks read the same sample
                int fc = c * step, fr = r * step;
                int tc = Math.Min(fc / perTile, HorizonBlockTiles - 1);
                int tr = Math.Min(fr / perTile, HorizonBlockTiles - 1);
                int ic = fc - tc * perTile, ir = fr - tr * perTile;
                var id = northWest.Neighbour(tc, tr);
                if (!horizon.TryGet(id, out var samples)) continue;

                // a lake's bed is in the heights since #298: draw its water over it, water-coloured
                horizon.TryGetWater(id, out var levels);
                int si = ir * HorizonFormat.SamplesPerSide + ic;
                float alt = (float)ChunkFormat.Dequantize(HorizonIndex.Surface(samples[si], levels, si, out bool wet));
                vertices[r * m + c] = new Vector3(c * quad, alt, r * quad);
                colors[r * m + c] = CoverPalette.ColorFor(wet ? CoverClass.Water : CoverClass.Open, alt,
                    CoverPalette.Hash(blockE * 100 + fc, blockN * 100 + fr)).SrgbToLinear();
                present[r * m + c] = true;
                any++;
            }

        if (any == 0) return null;

        var indices = new int[(m - 1) * (m - 1) * 6];
        int ii = 0;
        for (int r = 0; r < m - 1; r++)
            for (int c = 0; c < m - 1; c++)
            {
                int v00 = r * m + c, v10 = v00 + 1, v01 = v00 + m, v11 = v01 + 1;
                if (!present[v00] || !present[v10] || !present[v01] || !present[v11]) continue;
                indices[ii++] = v00; indices[ii++] = v10; indices[ii++] = v01;
                indices[ii++] = v10; indices[ii++] = v11; indices[ii++] = v01;
            }
        if (ii == 0) return null;
        if (ii != indices.Length) Array.Resize(ref indices, ii);

        // 100 m facets are relief, not noise: lit as they are
        var normals = new Vector3[vertices.Length];
        Array.Fill(normals, Vector3.Up);
        return new MeshData(vertices, colors, normals, indices);
    }

    /// <summary>
    /// The cover raster is one hard class per vertex, so a forest/meadow boundary used to be a
    /// dead stop from one triangle to the next — worse at coarse LOD strides, where a single
    /// 20-40 m quad can straddle the whole boundary. Only vertices actually adjacent to a
    /// different class pay for this (checked in the four cardinal directions at THIS stride's
    /// own step, so the blend width scales with quad size rather than always being a fixed 2 m);
    /// a uniform interior costs nothing extra. Averaging colours rather than picking a side is
    /// what keeps a three-way corner (e.g. forest/meadow/rock) from favouring whichever
    /// neighbour happened to be sampled.
    /// </summary>
    private static Color BoundaryBlendedColor(byte[] cover, int fc, int fr, float alt, int stride, int last)
    {
        byte center = cover[fr * ChunkFormat.GridSize + fc];
        Color sum = CoverPalette.ColorFor((CoverClass)center, alt, CoverPalette.Hash(fc, fr));
        int count = 1;

        ReadOnlySpan<(int Dc, int Dr)> neighbors = [(stride, 0), (-stride, 0), (0, stride), (0, -stride)];
        foreach (var (dc, dr) in neighbors)
        {
            int nc = fc + dc, nr = fr + dr;
            if ((uint)nc > (uint)last || (uint)nr > (uint)last) continue;

            byte ncls = cover[nr * ChunkFormat.GridSize + nc];
            if (ncls == center) continue;

            sum += CoverPalette.ColorFor((CoverClass)ncls, alt, CoverPalette.Hash(nc, nr));
            count++;
        }

        return count == 1 ? sum : sum / count;
    }

    private static readonly Color CutWallColor = new Color(0.34f, 0.31f, 0.28f);
    private static readonly Color PortalColor = new Color(0.50f, 0.49f, 0.47f);

    /// <summary>
    /// Matches <c>TunnelCarver.SideMargin</c> (tools/TerrainPreprocessor, a separate
    /// project so the constant can't be shared directly) — the extra radius the offline
    /// carve stamps around a tunnel's half-width when deciding which quads to remove. Reused
    /// here so the portal wall's outer ring lands on the same disc the hole mask was actually
    /// carved to, instead of an independently guessed rectangle. Keep the two in sync.
    /// </summary>
    private const float PortalSideMargin = RoadMeshBuilder.PortalSideMargin;

    /// <summary>
    /// Closes each tunnel <paramref name="portals"/> end with an arched portal block (the same
    /// profile the bore itself is extruded from, see <see cref="RoadMeshBuilder.BoreProfile"/>),
    /// see <see cref="AppendPortalWall"/>. It used to line every edge of the carved opening with
    /// a flat wall too, when the carve was a trench.
    ///
    /// The walls are derived from the hole mask and the same height grid the surface uses,
    /// which is the whole point: geometry built separately from the road centreline could
    /// never line up with a hole quantised to the lattice.
    /// </summary>
    private static MeshData AppendCutWalls(MeshData mesh, ChunkGrid grid,
        IReadOnlySet<int> holes, int stride, int m, float quad,
        IReadOnlyList<RoadMeshBuilder.TunnelPortal>? portals)
    {
        grid.RequireFull(nameof(AppendCutWalls));
        // floor of the cut: below the lowest ground it touches, so the bore and road hide it
        float floor = float.MaxValue;
        foreach (int cell in holes)
        {
            int c = Math.Min(cell % HoleFormat.QuadsPerSide, ChunkFormat.GridSize - 1);
            int r = Math.Min(cell / HoleFormat.QuadsPerSide, ChunkFormat.GridSize - 1);
            floor = Mathf.Min(floor, (float)grid.HeightMetersAt(c, r));
        }
        if (floor == float.MaxValue) return mesh;
        floor -= 9f;

        var verts = new List<Vector3>(mesh.Vertices);
        var cols = new List<Color>(mesh.Colors);
        var idx = new List<int>(mesh.Indices);
        var norms = new List<Vector3>(mesh.Normals);
        var linear = CutWallColor.SrgbToLinear();

        // No flat walls along the hole's edges any more (#119): the hole is a short punch through
        // the mouth (TunnelCarver), roofed and flanked by the portal block below; lining its inner
        // edge stood a wall across the bore just inside the mouth, from the ground over the crown
        // down to the cut's floor.
        if (portals != null)
            foreach (var portal in portals)
                AppendPortalWall(portal, grid, floor, verts, cols, idx, norms);

        // the portal blocks carry their faces' own normals (#2515): an Up normal on the vertical face left the shadow's
        // normal bias (Godot offsets along the interpolated vertex normal) nothing to push, and the face drew shadow acne
        return new MeshData(verts.ToArray(), cols.ToArray(), norms.ToArray(), idx.ToArray());
    }

    /// <summary>
    /// One mouth's face for an Earth leaf (<see cref="MouthWorks"/>, #3343), which draws it with its roads: up to <paramref name="top"/>
    /// (the road over it, or the ground), down to a metre and a half under its road.
    /// </summary>
    internal static void AppendPortalFace(RoadMeshBuilder.TunnelPortal portal, ChunkGrid grid, float top, List<Vector3> verts, List<Color> cols, List<int> idx) =>
        AppendPortalWall(portal, grid, portal.Mouth.Y - 1.5f, verts, cols, idx, new List<Vector3>(), top);

    /// <summary>The highest ground within <paramref name="radius"/> of a point.</summary>
    internal static float HighestNear(ChunkGrid grid, Vector3 at, float radius) => SampleMaxHeightNear(grid, at, radius);

    /// <summary>
    /// Closes one tunnel mouth with the same arch profile the bore itself is extruded from
    /// (<see cref="RoadMeshBuilder.BoreProfile"/>), so the inner ring here is bit-identical
    /// to the bore's own end ring — no seam at the arch. The outer ring is sized to the same
    /// disc <see cref="PortalSideMargin"/> the offline carve used, and its height is sampled
    /// straight from the grid within that disc, so the face never stands lower than the
    /// ground actually around it and its footprint always matches the real carved hole
    /// instead of an independently guessed shape.
    /// </summary>
    private static void AppendPortalWall(RoadMeshBuilder.TunnelPortal portal, ChunkGrid grid,
        float floor, List<Vector3> verts, List<Color> cols, List<int> idx, List<Vector3> norms, float? top = null)
    {
        var forward = (portal.Inward - portal.Mouth) with { Y = 0 };
        if (forward.LengthSquared() < 1e-8f) return;
        forward = forward.Normalized();
        var side = new Vector3(-forward.Z, 0, forward.X);

        float outerRadius = portal.HalfWidth + PortalSideMargin;
        float outerTopAbs = top ?? SampleMaxHeightNear(grid, portal.Mouth, outerRadius) + 0.4f;
        outerTopAbs = Mathf.Max(outerTopAbs, portal.Mouth.Y + portal.Height * 1.02f);
        float faceTopRel = outerTopAbs - portal.Mouth.Y;
        float faceBottomRel = floor - portal.Mouth.Y;

        // a motorway tube's own profile (#2193), in fractions of half width and height as the plain arch's
        var ring = portal.Ring is { } own
            ? Array.ConvertAll(own, q => (q.X / portal.HalfWidth, q.Y / portal.Height))
            : RoadMeshBuilder.BoreProfile;
        int baseIndex = verts.Count;
        var linear = (portal.Ring != null ? NationalPortalColor : PortalColor).SrgbToLinear();

        // Pair each arch vertex with a point on the enclosing disc-derived rectangle, found
        // by pushing outward from the arch centre until that bound is met — same approach
        // AppendHeadwall used to use against a guessed rectangle, now against a real one.
        for (int k = 0; k < ring.Length; k++)
        {
            var (px, py) = ring[k];
            var inner = portal.Mouth + side * (px * portal.HalfWidth) + new Vector3(0, py * portal.Height, 0);

            float dx = px, dy = py - 0.25f;
            if (Mathf.Abs(dx) < 1e-4f && Mathf.Abs(dy) < 1e-4f) dy = 1f;
            float scale = Mathf.Min(
                Mathf.Abs(dx) < 1e-4f ? float.MaxValue : outerRadius / (Mathf.Abs(dx) * portal.HalfWidth),
                dy > 0
                    ? faceTopRel / (dy * portal.Height)
                    : Mathf.Abs(faceBottomRel) / (Mathf.Abs(dy) * portal.Height));
            var outer = portal.Mouth + side * (dx * portal.HalfWidth * scale)
                        + new Vector3(0, 0.25f * portal.Height + dy * portal.Height * scale, 0);

            verts.Add(inner); verts.Add(outer);
            cols.Add(linear); cols.Add(linear);
            norms.Add(-forward); norms.Add(-forward);   // the face looks out along the approach
        }

        for (int k = 0; k < ring.Length - 1; k++)
        {
            int a = baseIndex + k * 2;
            idx.Add(a); idx.Add(a + 1); idx.Add(a + 2);
            idx.Add(a + 1); idx.Add(a + 3); idx.Add(a + 2);
        }

        // The portal block's top (#119): a concrete slab from the face back over the hole the mouth
        // punched (TunnelCarver: 0.5 m out to 1.5 m in), so no gap shows down onto the bore. Its
        // sides go down to the arch's springing, below which the cut walls line the hole.
        float topY = portal.Mouth.Y + faceTopRel;
        var slabColor = PortalTopColor.SrgbToLinear();
        var f0 = portal.Mouth;
        var f1 = portal.Mouth + forward * PortalDepth;
        var l0 = f0 - side * outerRadius; var r0 = f0 + side * outerRadius;
        var l1 = f1 - side * outerRadius; var r1 = f1 + side * outerRadius;
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, Vector3 normal)
        {
            int i0 = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            for (int k = 0; k < 4; k++) { cols.Add(col); norms.Add(normal); }
            idx.Add(i0); idx.Add(i0 + 1); idx.Add(i0 + 2);
            idx.Add(i0); idx.Add(i0 + 2); idx.Add(i0 + 3);
        }
        var springing = new Vector3(0, portal.Mouth.Y + 0.35f * portal.Height, 0);
        Quad(l0 with { Y = topY }, r0 with { Y = topY }, r1 with { Y = topY }, l1 with { Y = topY }, slabColor, Vector3.Up);
        Quad(l0 with { Y = springing.Y }, l0 with { Y = topY }, l1 with { Y = topY }, l1 with { Y = springing.Y }, linear, -side);
        Quad(r0 with { Y = springing.Y }, r0 with { Y = topY }, r1 with { Y = topY }, r1 with { Y = springing.Y }, linear, side);

        if (portal.Ring is { } tube)
            AppendNationalPortal(portal, tube, grid, forward, side, outerRadius, topY, floor, verts, cols, idx, norms);
    }

    /// <summary>A motorway portal's concrete (#2193): lighter than the cut walls, as the tube's collar and wing walls.</summary>
    private static readonly Color NationalPortalColor = new Color(0.66f, 0.65f, 0.62f);
    private static readonly Color CollarRimColor = new Color(0.74f, 0.73f, 0.70f);

    /// <summary>
    /// How far a motorway tube's concrete collar stands out of the portal face, m, and how thick it is. Guardrails stop
    /// on the collar's front: <c>RoadRailing.PortalCollar</c> (#2197) is CollarOut, so change both together.
    /// </summary>
    private const float CollarOut = 1.2f, CollarThick = 0.5f;

    /// <summary>A wing wall's length along the approach, m, and its splay away from the road, radians.</summary>
    private const float WingLength = 10f, WingSplay = 0.35f;

    /// <summary>
    /// A motorway tube's portal (#2193, <c>docs/notes/tools/motorway-tunnels.md</c>): a concrete collar
    /// <see cref="CollarOut"/> out of the face round the tube's wall and vault (its inside the tube's own surface,
    /// its outside and front rim concrete), and a wing wall from each side of the face, splayed out along the
    /// approach and stepping down with the ground it holds back (the raw grid, so the wall stands where the cut
    /// is), never under 0.8 m over the road.
    /// </summary>
    private static void AppendNationalPortal(RoadMeshBuilder.TunnelPortal portal, Vector2[] tube, ChunkGrid grid,
        Vector3 forward, Vector3 side, float outerRadius, float topY, float floor,
        List<Vector3> verts, List<Color> cols, List<int> idx, List<Vector3> norms)
    {
        var concrete = NationalPortalColor.SrgbToLinear();
        var rim = CollarRimColor.SrgbToLinear();
        var tubeWall = new Color(0.93f, 0.93f, 0.90f).SrgbToLinear();
        // drawn both ways round, so its normal is the side it is mostly seen from (hint): the quad's own, turned to it
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, Vector3 hint)
        {
            var normal = (b - a).Cross(d - a);
            if (normal.LengthSquared() < 1e-10f) normal = (c - b).Cross(d - b);
            normal = normal.LengthSquared() < 1e-10f ? hint.Normalized() : normal.Normalized();
            if (normal.Dot(hint) < 0) normal = -normal;
            int i0 = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            for (int k = 0; k < 4; k++) { cols.Add(col); norms.Add(normal); }
            idx.Add(i0); idx.Add(i0 + 1); idx.Add(i0 + 2);
            idx.Add(i0); idx.Add(i0 + 2); idx.Add(i0 + 3);
            // both ways round: the terrain material culls back faces, and a collar is seen from in and out
            idx.Add(i0); idx.Add(i0 + 2); idx.Add(i0 + 1);
            idx.Add(i0); idx.Add(i0 + 3); idx.Add(i0 + 2);
        }
        Vector3 At(Vector2 q, float outward) => portal.Mouth + side * q.X + Vector3.Up * q.Y - forward * outward;

        // the collar, from wall foot to wall foot (ring points 2 .. n-3: past the kerbs and walkways)
        var centre = new Vector2(0, tube[tube.Length / 2].Y * 0.4f);
        int first = 2, last = tube.Length - 3;
        for (int k = first; k < last; k++)
        {
            Vector2 a = tube[k], b = tube[k + 1];
            Vector2 Out(Vector2 q)
            {
                var d = q - centre;
                return q + (d.LengthSquared() > 1e-6f ? d.Normalized() : Vector2.Up) * CollarThick;
            }
            Vector2 ao = Out(a), bo = Out(b);
            var mid = (a + b) * 0.5f - centre;
            var inward = -(side * mid.X + Vector3.Up * mid.Y);
            // inside: the tube carried on out of the face
            Quad(At(a, 0f), At(b, 0f), At(b, CollarOut), At(a, CollarOut), tubeWall, inward);
            // outside, and the front rim
            Quad(At(ao, 0f), At(bo, 0f), At(bo, CollarOut), At(ao, CollarOut), concrete, -inward);
            Quad(At(a, CollarOut), At(b, CollarOut), At(bo, CollarOut), At(ao, CollarOut), rim, -forward);
        }
        // the collar's feet on the walkways
        foreach (int k in new[] { first, last })
        {
            var a = tube[k];
            var d = a - centre;
            var ao = a + (d.LengthSquared() > 1e-6f ? d.Normalized() : Vector2.Up) * CollarThick;
            Quad(At(a, 0f), At(ao, 0f), At(ao, CollarOut), At(a, CollarOut), rim, Vector3.Up);
        }

        // the wing walls: from the face's sides, splayed out along the approach
        float road = portal.Mouth.Y;
        const int steps = 5;
        const float thick = 0.45f;
        foreach (int w in new[] { -1, 1 })
        {
            var outward = (-forward * Mathf.Cos(WingSplay) + side * (w * Mathf.Sin(WingSplay))).Normalized();
            var start = portal.Mouth + side * (w * (outerRadius - thick));
            var normal = new Vector3(-outward.Z, 0, outward.X) * w;   // toward the road
            if (normal.Dot(side * -w) < 0) normal = -normal;
            Vector3 prev = default;
            float prevTop = 0;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                var foot = start + outward * (WingLength * t);
                float ground = SampleMaxHeightNear(grid, foot with { Y = road }, 2f);
                // the ground's line from the face on (the face covers its own height): a wing in a low median
                // between twin tubes would otherwise rise as a post from the face's top
                float top = Mathf.Clamp(ground + 0.3f, road + 0.8f, topY);
                if (i > 0)
                {
                    var b0 = prev with { Y = floor };
                    var b1 = foot with { Y = floor };
                    var t0 = prev with { Y = prevTop };
                    var t1 = foot with { Y = top };
                    var back = -normal * thick;
                    Quad(b0, b1, t1, t0, concrete, normal);                  // the face toward the road
                    Quad(b0 + back, b1 + back, t1 + back, t0 + back, concrete, -normal);
                    Quad(t0, t1, t1 + back, t0 + back, rim, Vector3.Up);     // the coping
                }
                prev = foot;
                prevTop = top;
            }
            // the wall's end
            var e0 = prev with { Y = floor };
            Quad(e0, e0 - normal * thick, (prev - normal * thick) with { Y = prevTop }, prev with { Y = prevTop }, rim, outward);
        }
    }

    /// <summary>How far back over the bore the portal block's slab reaches (covers the punched hole).</summary>
    private const float PortalDepth = RoadMeshBuilder.PortalDepth;
    private static readonly Color PortalTopColor = new Color(0.60f, 0.60f, 0.57f);   // as the tunnel-roof cover

    private static float SampleMaxHeightNear(ChunkGrid grid, Vector3 local, float radius)
    {
        float spacing = (float)ChunkFormat.SpacingM;
        int c0 = Mathf.RoundToInt(local.X / spacing), r0 = Mathf.RoundToInt(local.Z / spacing);
        int cells = Mathf.CeilToInt(radius / spacing);
        int last = ChunkFormat.GridSize - 1;
        float max = float.MinValue;
        for (int dr = -cells; dr <= cells; dr++)
            for (int dc = -cells; dc <= cells; dc++)
            {
                if (dc * dc + dr * dr > cells * cells) continue;
                int c = c0 + dc, r = r0 + dr;
                if ((uint)c > (uint)last || (uint)r > (uint)last) continue;
                max = Mathf.Max(max, (float)grid.HeightMetersAt(c, r));
            }
        return max == float.MinValue ? local.Y : max;
    }

    /// <summary>
    /// Shared near-field threshold for both tunnel holes and the visual road/path corridor
    /// blend in <see cref="BuildSurface"/>: coarser than this and a portal-sized hole would be
    /// inflated to the size of a whole LOD quad (40 m at stride 20), tearing a gash in the
    /// mountain — and a road corridor (a few metres wide) would fall between vertices spaced
    /// tens of metres apart, blending nothing for real cost. Both are only visible up close
    /// anyway, so distant rings simply stay solid/unblended.
    /// </summary>
    public const int MaxHoleStride = 4;

    /// <summary>
    /// A rendered quad is dropped only when *every* full-res cell it covers is carved.
    /// Using "any" instead would grow the opening by up to one LOD quad on each side.
    /// </summary>
    private static bool IsHole(IReadOnlySet<int> holes, int c, int r, int stride)
    {
        int c0 = c * stride, r0 = r * stride;
        for (int rr = r0; rr < r0 + stride; rr++)
            for (int cc = c0; cc < c0 + stride; cc++)
                if (!holes.Contains(rr * HoleFormat.QuadsPerSide + cc))
                    return false;
        return true;
    }

    private static int AddSkirt(Vector3[] vertices, Color[] colors, Vector3[] normals, int[] indices, int ii, ref int sv,
        int[] rim, int m, float skirtDepth)
    {
        int first = sv;
        for (int i = 0; i < m; i++)
        {
            var v = vertices[rim[i]];
            colors[sv] = colors[rim[i]];
            normals[sv] = normals[rim[i]];
            vertices[sv++] = new Vector3(v.X, v.Y - skirtDepth, v.Z);
        }
        for (int i = 0; i < m - 1; i++)
        {
            // rendered with cull_disabled, so winding doesn't matter here
            indices[ii++] = rim[i]; indices[ii++] = rim[i + 1]; indices[ii++] = first + i;
            indices[ii++] = rim[i + 1]; indices[ii++] = first + i + 1; indices[ii++] = first + i;
        }
        return ii;
    }

    /// <summary>Full-resolution heights, straight off the grid, with no road blending.</summary>
    internal static float[] DequantizedHeights(ChunkGrid grid)
    {
        grid.RequireFull(nameof(DequantizedHeights));
        var map = new float[ChunkFormat.GridSize * ChunkFormat.GridSize];
        for (int i = 0; i < map.Length; i++)
            map[i] = (float)ChunkFormat.Dequantize(grid.Heights[i]);
        return map;
    }

    /// <summary>
    /// Full-resolution vertex height (column, row) as the surface draws it with
    /// <paramref name="blend"/> applied at <paramref name="clearance"/>: what geometry that has to
    /// meet the terrain edge to edge stands on, and what a road probe checks a body against.
    /// </summary>
    public static Func<int, int, float> GroundHeights(ChunkGrid grid, RoadBlend? blend, double clearance)
    {
        grid.RequireFull(nameof(GroundHeights));
        Dictionary<int, int>? at = null;
        if (blend != null)
        {
            at = new Dictionary<int, int>(blend.Cells.Length);
            for (int k = 0; k < blend.Cells.Length; k++) at[blend.Cells[k]] = k;
        }
        return (c, r) =>
        {
            float h = (float)grid.HeightMetersAt(c, r);
            return at != null && at.TryGetValue(r * ChunkFormat.GridSize + c, out int k) ? BlendedHeight(h, blend!, k, clearance) : h;
        };
    }

    /// <summary>
    /// Absolute heights for HeightMapShape3D: index r*1001+c, x=east=col, z=south=row, with
    /// <paramref name="blend"/> (if any) pulling the floor onto at-grade roads. Carved cells
    /// become NaN, which Jolt treats as a hole in the heightfield — that is what lets a player
    /// actually drive into a tunnel instead of hitting the hillside.
    /// </summary>
    public static float[] BuildCollisionMap(ChunkGrid grid, IReadOnlySet<int>? holes = null,
        RoadBlend? blend = null)
    {
        var map = DequantizedHeights(grid);
        if (blend != null) ApplyRoadBlend(map, blend, 0.0);
        StampHoles(map, holes);
        return map;
    }

    private static void StampHoles(float[] map, IReadOnlySet<int>? holes)
    {
        if (holes == null) return;
        int n = ChunkFormat.GridSize;
        foreach (int cell in holes)
        {
            int c = cell % HoleFormat.QuadsPerSide;
            int r = cell / HoleFormat.QuadsPerSide;
            // a quad is bounded by 4 vertices; NaN on its top-left removes it
            map[r * n + c] = float.NaN;
        }
    }
}
