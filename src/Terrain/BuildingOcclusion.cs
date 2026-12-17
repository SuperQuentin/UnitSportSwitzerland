using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// What occlusion culling needs from a tile's buildings (#553): the building mesh cut into cells
/// small enough for a building to hide one, and the buildings as occluders. Built on the tile's
/// worker, beside the building mesh.
///
/// <para>
/// A tile's buildings are one mesh a kilometre wide, and Godot culls whole instances: no building
/// ever hides a tile, so occluders alone hide nothing of the city. Cut into <see cref="Cells"/>
/// per side, a block behind a row of houses is its own instance, and gone when the row hides it.
/// </para>
/// </summary>
public static class BuildingOcclusion
{
    /// <summary>Cells per tile side: 125 m, about a city block and the streets round it.</summary>
    public const int Cells = 8;

    /// <summary>
    /// The mesh's triangles sorted into <see cref="Cells"/>² cells by centroid (x east, z south,
    /// tile-local). A building across a cell edge is split between two instances, which draw it
    /// whole together. Empty cells are null.
    /// </summary>
    public static BuildingMeshBuilder.MeshData?[] SplitByCell(BuildingMeshBuilder.MeshData data)
    {
        const float size = (float)(ChunkFormat.TileSizeM / Cells);
        var lists = new List<int>?[Cells * Cells];
        var v = data.Vertices;
        for (int t = 0; t + 2 < v.Length; t += 3)
        {
            var mid = (v[t] + v[t + 1] + v[t + 2]) / 3f;
            int cx = Math.Clamp((int)(mid.X / size), 0, Cells - 1), cz = Math.Clamp((int)(mid.Z / size), 0, Cells - 1);
            (lists[cz * Cells + cx] ??= new List<int>()).Add(t);
        }
        var cells = new BuildingMeshBuilder.MeshData?[Cells * Cells];
        for (int c = 0; c < cells.Length; c++)
        {
            if (lists[c] is not { } tris) continue;
            int n = tris.Count * 3;
            var verts = new Vector3[n];
            var colors = new Color[n];
            var uvs = new Vector2[n];
            var uv2s = new Vector2[n];
            var frames = new float[n * 4];
            int o = 0;
            foreach (int t in tris)
                for (int k = 0; k < 3; k++, o++)
                {
                    verts[o] = v[t + k];
                    colors[o] = data.Colors[t + k];
                    uvs[o] = data.Uvs[t + k];
                    uv2s[o] = data.Uv2s[t + k];
                    Array.Copy(data.Frames, (t + k) * 4, frames, o * 4, 4);
                }
            cells[c] = new BuildingMeshBuilder.MeshData(verts, colors, uvs, uv2s, frames);
        }
        return cells;
    }

    /// <summary>
    /// The tile's buildings as occluders, tile-local: for each one the box inside it that hides the most
    /// (<see cref="OccluderBox"/>; walls and a flat top). Never the box round an L, a U or a building of diagonal
    /// wings, which would hide whatever stands in its courtyard or before its walls. Null when no building qualifies.
    /// </summary>
    public static (Vector3[] Vertices, int[] Indices)? Occluders(BuildingTile tile)
    {
        var types = BuildingTypes.For(tile);
        var boxes = types.Boxes;
        var verts = new List<Vector3>();
        var idx = new List<int>();
        for (int i = 0; i < tile.Buildings.Count && i < boxes.Length; i++)
        {
            if (boxes[i] is not { } box) continue;
            var b = tile.Buildings[i];
            // a building site is an open shell (#608): it hides nothing behind it
            if (!BuildingMeshBuilder.Drawn(b)) continue;
            // nor is a ruin, drawn as its broken walls (#859)
            if (types.HasCastles && BuildingMeshBuilder.RebuiltRuin(tile, types, i)) continue;
            if (OccluderBox.Of(b, box) is not var (c, halfW, halfD, bottom, top)) continue;

            var u = box.AxisU * halfW;
            var vAxis = box.AxisV * halfD;
            Vector2[] corners = { c - u - vAxis, c + u - vAxis, c + u + vAxis, c - u + vAxis };
            int b0 = verts.Count;
            foreach (var p in corners) verts.Add(new Vector3(p.X, bottom, p.Y));
            foreach (var p in corners) verts.Add(new Vector3(p.X, top, p.Y));
            // four walls and the top: winding does not matter to an occluder
            for (int s = 0; s < 4; s++)
            {
                int a = b0 + s, n = b0 + (s + 1) % 4;
                idx.AddRange(new[] { a, n, n + 4, a, n + 4, a + 4 });
            }
            idx.AddRange(new[] { b0 + 4, b0 + 5, b0 + 6, b0 + 4, b0 + 6, b0 + 7 });
        }
        return verts.Count == 0 ? null : (verts.ToArray(), idx.ToArray());
    }
}
