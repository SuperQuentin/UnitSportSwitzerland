using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// the leaf side of the mouths' works: planned on its walked ground, drawn with its roads, solid with its ground
public sealed partial class MouthWorks
{
    private static readonly Color WallColor = new(0.55f, 0.53f, 0.50f), KerbColor = new(0.62f, 0.61f, 0.58f);   // as the retaining walls

    /// <summary>The mouths' works of a stand-in tile, or null where it has no mouth.</summary>
    /// <param name="grid">The ground as walked on, roads blended in.</param>
    /// <param name="samples">For the check: every edge point looked at.</param>
    public static MouthWorks? Plan(RoadTile tile, ChunkGrid grid, List<Sample>? samples = null)
    {
        var portals = RoadMeshBuilder.ComputeTunnelPortals(tile, grid).FindAll(p => RoadGoesOn(tile, p.Inward));
        if (portals.Count == 0) return null;
        float Ground(float x, float z)
        {
            var (e, n) = tile.Id.Global(x, z);
            return (float)grid.SampleHeight(e, n);
        }
        return Plan(tile, portals, Ground, (p, r) => TerrainMeshBuilder.HighestNear(grid, p, r), samples);
    }

    // ---- drawn and solid -----------------------------------------------------------------------

    /// <summary>The faces, the walls and the railings into a road mesh under construction.</summary>
    public void Append(ChunkGrid? grid, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        foreach (var r in Rails) RailingBuilder.AppendRail(r, vertices, colors, uvs, uv2s, indices);
        Color wall = WallColor.SrgbToLinear(), kerb = KerbColor.SrgbToLinear();
        Solid((a, b, c, d, top) =>
        {
            int i0 = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            for (int k = 0; k < 4; k++) colors.Add(top ? kerb : wall);
            indices.AddRange([i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3]);
        });
        if (grid != null)
            foreach (var (p, top) in Faces) TerrainMeshBuilder.AppendPortalFace(p, grid, top, vertices, colors, indices);
        while (uvs.Count < vertices.Count) uvs.Add(Vector2.Zero);
        while (uv2s.Count < vertices.Count) uv2s.Add(Vector2.Zero);
    }

    /// <summary>What stops a body, a face each way round left to the caller: the railings, the walls, and the faces with their tops.</summary>
    public List<Vector3> Collision(ChunkGrid grid)
    {
        var faces = new List<Vector3>();
        foreach (var r in Rails) RailingBuilder.AppendRailCollision(r, faces);
        Solid((a, b, c, d, _) => faces.AddRange([a, b, c, a, c, d]));
        var v = new List<Vector3>();
        var ix = new List<int>();
        foreach (var (p, top) in Faces) TerrainMeshBuilder.AppendPortalFace(p, grid, top, v, new List<Color>(), ix);
        foreach (int i in ix) faces.Add(v[i]);
        return faces;
    }

    private void Solid(Action<Vector3, Vector3, Vector3, Vector3, bool> quad)
    {
        static Vector3 At(Vector2 p, float y) => new(p.X, y, p.Y);
        foreach (var w in Walls)
        {
            for (int i = 0; i + 1 < w.Length; i++)
            {
                WallPoint a = w[i], b = w[i + 1];
                quad(At(a.Outer, a.Bottom), At(b.Outer, b.Bottom), At(b.Outer, b.Top), At(a.Outer, a.Top), false);
                quad(At(a.Inner, a.Bottom), At(b.Inner, b.Bottom), At(b.Inner, b.Top), At(a.Inner, a.Top), false);
                quad(At(a.Inner, a.Top), At(b.Inner, b.Top), At(b.Outer, b.Top), At(a.Outer, a.Top), true);
                quad(At(a.Inner, a.Bottom), At(b.Inner, b.Bottom), At(b.Outer, b.Bottom), At(a.Outer, a.Bottom), false);   // over a bore's mouth
            }
            foreach (var e in new[] { w[0], w[^1] })
                quad(At(e.Inner, e.Bottom), At(e.Outer, e.Bottom), At(e.Outer, e.Top), At(e.Inner, e.Top), false);
        }
    }
}
