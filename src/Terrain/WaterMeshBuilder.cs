using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Builds water surfaces from the tile's still water layer (<see cref="WaterLayer"/>, #299), plus
/// the mapped watercourses.
///
/// On a legacy tile the layer comes from the cover raster: swissALTI3D models lakes and rivers
/// as flat surfaces at water level, so the terrain height at a water cell *is* the water level
/// and a river keeps its downstream gradient. With a source layer (the fixture lake, #298's
/// lake beds) the level is its own and the terrain under it is the bed. Either way the surface
/// is its own mesh with no collision, displaced by the waves in the shader.
///
/// <para>
/// The raster alone only finds water wide enough to register on a 2 m lattice, which in
/// alpine terrain is almost none of it: every gully has a stream and not one of them is 2 m
/// across. <c>tlm_gewaesser_fliessgewaesser</c> maps them as lines — 465k watercourses, plus
/// the Valais <i>bisses</i> — and those are ribboned here so they share this surface's
/// material rather than being drawn as narrow blue roads.
/// </para>
/// </summary>
public static class WaterMeshBuilder
{
    /// <param name="Uvs">x: the wave scale (0..1) the shader multiplies the waves by, 0 on channels;
    /// y: the vertex spacing in metres (for reference; the shader fades the short waves by distance).</param>
    /// <param name="Flows">The current for the realistic styles (<see cref="WaterCurrents"/>, #2792): x and z in the mesh's
    /// frame, m/s; on a channel the metres along it and across it.</param>
    /// <param name="Bodies">The kind of water, for them too (<see cref="WaterCurrents.Body"/>).</param>
    public sealed record MeshData(Vector3[] Vertices, Vector2[] Uvs, int[] Indices, Vector2[]? Flows = null, Color[]? Bodies = null);

    /// <summary>
    /// Waves reach this high and this far sideways at most (the gamey sum plus its chop), so the
    /// mesh's bounds are grown by it: culling must not drop a crest raised above the still box.
    /// </summary>
    public const float WaveMargin = 3f;

    /// <summary>
    /// The water surface of a tile from its still water layer (#299), plus the mapped
    /// watercourses. A quad wherever all four corners of a lattice square are wet, and the
    /// triangle over the wet three where only one is dry (a diagonal shore, #572), its vertices on
    /// the layer's samples (so a vertex and <see cref="ChunkManager.TryGetWaterLevel"/> agree
    /// exactly) at the still level, with the wave scale in UV.x for the shader's displacement.
    /// LOD: every 2 m sample where the terrain is drawn at stride 1 or 2 (the rings round the
    /// camera, where the waves are looked at), every second one (4 m) further out, and on the far
    /// tiles (terrain stride 10 and more, the coarse rings) a flat surface as coarse as the ground,
    /// no waves (wave scale 0): the source layer's lakes would otherwise be pits from afar.
    /// </summary>
    /// <param name="detail">The visual style's mesh detail; only <see cref="Styles.MeshDetail.Low"/> exists so far.</param>
    /// <param name="channelsOnly">The watercourses alone, the layer only telling where water is already mapped (a leaf's
    /// still water is built and clipped apart, #1632).</param>
    public static MeshData? Build(WaterLayer? layer, RoadTile? roads, int terrainStride,
        Styles.MeshDetail detail = Styles.MeshDetail.Low, bool channelsOnly = false)
    {
        bool far = terrainStride >= ChunkFormat.CoarseStride;
        int step = terrainStride <= 2 ? 1 : far ? Math.Max(1, terrainStride / WaterLayer.Stride) : 2;
        if ((WaterLayer.Size - 1) % step != 0) step = 2;
        const int m = WaterLayer.Size;
        const float quad = WaterLayer.Stride;

        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();

        if (layer != null && !channelsOnly)
        {
            // vertex index per lattice position, -1 until first used
            var lookup = new int[m * m];
            Array.Fill(lookup, -1);

            int VertexAt(int c, int r)
            {
                int key = r * m + c;
                if (lookup[key] >= 0) return lookup[key];
                lookup[key] = vertices.Count;
                vertices.Add(new Vector3(c * quad, layer.LevelAt(c, r), r * quad));
                uvs.Add(new Vector2(far ? 0f : layer.ScaleAt(c, r), step * quad));
                return lookup[key];
            }

            void Triangle(int a, int b, int d)
            {
                indices.Add(a); indices.Add(b); indices.Add(d);
            }

            for (int r = 0; r + step < m; r += step)
                for (int c = 0; c + step < m; c += step)
                {
                    // only wet corners carry a vertex, so the surface stops at the bank
                    bool w00 = layer.IsWet(c, r), w10 = layer.IsWet(c + step, r);
                    bool w01 = layer.IsWet(c, r + step), w11 = layer.IsWet(c + step, r + step);
                    int wet = (w00 ? 1 : 0) + (w10 ? 1 : 0) + (w01 ? 1 : 0) + (w11 ? 1 : 0);
                    if (wet < 3) continue;

                    if (wet == 4)
                    {
                        int v00 = VertexAt(c, r), v10 = VertexAt(c + step, r);
                        int v01 = VertexAt(c, r + step), v11 = VertexAt(c + step, r + step);
                        Triangle(v00, v10, v01);
                        Triangle(v10, v11, v01);
                        continue;
                    }

                    // three wet corners: the triangle over them, so a shore running across the
                    // lattice is a straight diagonal instead of a staircase of whole squares
                    // (#572); wound as the quad's two triangles are
                    if (!w00) Triangle(VertexAt(c + step, r), VertexAt(c + step, r + step), VertexAt(c, r + step));
                    else if (!w11) Triangle(VertexAt(c, r), VertexAt(c + step, r), VertexAt(c, r + step));
                    else if (!w10) Triangle(VertexAt(c, r), VertexAt(c + step, r + step), VertexAt(c, r + step));
                    else Triangle(VertexAt(c, r), VertexAt(c + step, r), VertexAt(c + step, r + step));
                }
        }

        var (flows, bodies) = WaterCurrents.Tell(vertices, roads);
        int still = vertices.Count;
        var along = new List<(Vector2 Flow, Color Body)>();
        if (roads != null)
            foreach (var seg in roads.Segments)
                if (RoadFormat.IsWatercourse(seg.Class))
                    AppendChannel(seg, layer, vertices, uvs, indices, along);
        if (indices.Count == 0) return null;
        if (along.Count > 0)
        {
            Array.Resize(ref flows, vertices.Count);
            Array.Resize(ref bodies, vertices.Count);
            for (int i = 0; i < along.Count; i++) (flows[still + i], bodies[still + i]) = along[i];
        }
        return new MeshData(vertices.ToArray(), uvs.ToArray(), indices.ToArray(), flows, bodies);
    }

    /// <summary>
    /// How far either side of a channel vertex to look for already-mapped water, in water samples (2 m).
    /// </summary>
    private const int WaterProbeSamples = 2;

    /// <summary>
    /// Fraction of a channel's vertices that must sit in mapped water before the whole line is
    /// treated as a river the raster already draws.
    /// </summary>
    private const float MappedRiverShare = 0.35f;

    /// <summary>
    /// Ribbons one watercourse. Heights come straight from the segment, which the preprocessor
    /// already draped, so the channel follows its gorge instead of being flattened to a pond.
    ///
    /// <para>
    /// A dry gully (<see cref="RoadClass.DryChannel"/>) is skipped rather than drawn: TLM maps
    /// 186k of them and they carry water only in spate, so rendering them as water would put
    /// blue ribbons down every scree chute in the Alps.
    /// </para>
    ///
    /// <para>
    /// The line data contains <i>every</i> watercourse, the Rhône included — as a centreline like
    /// any other. Drawn naively that lays a 2.5 m creek down the middle of a 50 m river, and
    /// wherever the raster's river happens to thin out, the great river of the Valais appears to
    /// shrink to a ditch. So the raster wins: it maps everything wide enough to register on the
    /// 2 m lattice, and these lines exist only to supply what it is too coarse to see.
    /// </para>
    /// </summary>
    private static void AppendChannel(RoadSegment seg, WaterLayer? layer,
        List<Vector3> vertices, List<Vector2> uvs, List<int> indices, List<(Vector2 Flow, Color Body)> along)
    {
        if (seg.Class == RoadClass.DryChannel) return;

        int n = seg.PointCount;
        if (n < 2) return;

        var inMappedWater = new bool[n];
        int mapped = 0;
        for (int i = 0; i < n; i++)
        {
            inMappedWater[i] = layer != null && NearMappedWater(layer, seg.Points[i * 3], seg.Points[i * 3 + 2]);
            if (inMappedWater[i]) mapped++;
        }

        // mostly inside a mapped river: this is that river, and the raster is already drawing it
        if (mapped >= n * MappedRiverShare) return;

        float half = Math.Max(seg.Width, 0.5f) * 0.5f;

        // emit each run of vertices that is outside mapped water, so a tributary stops cleanly
        // at the bank of the river it joins instead of running out into the middle of it
        int start = 0;
        while (start < n)
        {
            while (start < n && inMappedWater[start]) start++;
            int end = start;
            while (end < n && !inMappedWater[end]) end++;

            if (end - start >= 2) AppendRun(seg, start, end, half, vertices, uvs, indices, along);
            start = end;
        }
    }

    private static void AppendRun(RoadSegment seg, int from, int to, float half,
        List<Vector3> vertices, List<Vector2> uvs, List<int> indices, List<(Vector2 Flow, Color Body)> along)
    {
        int n = seg.PointCount;
        int baseIndex = vertices.Count;
        WaterCurrents.Channel(seg.Points, from, to, half, along);

        for (int i = from; i < to; i++)
        {
            var p = Point(seg, i);

            Vector3 forward;
            if (i == 0) forward = Point(seg, 1) - Point(seg, 0);
            else if (i == n - 1) forward = Point(seg, n - 1) - Point(seg, n - 2);
            else forward = Point(seg, i + 1) - Point(seg, i - 1);

            forward.Y = 0;
            if (forward.LengthSquared() < 1e-8f) forward = Vector3.Forward;
            forward = forward.Normalized();
            var lateral = new Vector3(-forward.Z, 0, forward.X) * half;

            vertices.Add(p - lateral);
            vertices.Add(p + lateral);
            // a stream is a ribbon draped down its gorge: no waves
            uvs.Add(Vector2.Zero);
            uvs.Add(Vector2.Zero);
        }

        for (int i = 0; i < to - from - 1; i++)
        {
            int a = baseIndex + i * 2;
            indices.Add(a); indices.Add(a + 1); indices.Add(a + 2);
            indices.Add(a + 1); indices.Add(a + 3); indices.Add(a + 2);
        }
    }

    /// <summary>
    /// True when the water layer has water at or near this tile-local position. The probe is
    /// widened by a few metres so a channel running just along a river bank counts as inside it —
    /// a centreline is rarely exactly where the raster's edge falls.
    /// </summary>
    private static bool NearMappedWater(WaterLayer layer, float localX, float localZ)
    {
        int col = (int)MathF.Round(localX / WaterLayer.Stride);
        int row = (int)MathF.Round(localZ / WaterLayer.Stride);

        for (int dr = -WaterProbeSamples; dr <= WaterProbeSamples; dr++)
        for (int dc = -WaterProbeSamples; dc <= WaterProbeSamples; dc++)
        {
            int r = row + dr, c = col + dc;
            if ((uint)r >= WaterLayer.Size || (uint)c >= WaterLayer.Size) continue;
            if (layer.IsWet(c, r)) return true;
        }
        return false;
    }

    private static Vector3 Point(RoadSegment seg, int i) =>
        new(seg.Points[i * 3], seg.Points[i * 3 + 1], seg.Points[i * 3 + 2]);
}
