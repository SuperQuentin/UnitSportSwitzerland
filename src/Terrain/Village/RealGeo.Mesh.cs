using Godot;
using UnitSport.Styles;

namespace UnitSport.Terrain.Village;

// the part that needs the engine: the loaded models and materials, and the mesh (the unit tests compile only the other one)
public sealed partial class RealGeo
{
    /// <summary>An empty one with the applied style's models.</summary>
    public static RealGeo New() => new() { Hedge = RealPlants.Hedge, HedgeEnd = RealPlants.HedgeEnd };

    /// <summary>The surfaces, onto a cell's prop mesh or a mesh of their own (a tile worker: only the mesh store's calls are gated).</summary>
    public ArrayMesh? Onto(ArrayMesh? mesh)
    {
        mesh = Add(mesh, _stone, RealPlants.Masonry);
        return Add(mesh, _plants, RealPlants.Baked);
    }

    private static ArrayMesh? Add(ArrayMesh? mesh, Surface s, Material? material)
    {
        if (s.I.Count == 0 || material == null) return mesh;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = s.V.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = s.Normals.ToArray();
        if (s.T.Count > 0) arrays[(int)Mesh.ArrayType.Tangent] = s.T.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = s.C.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = s.U.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = s.U2.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = s.I.ToArray();
        using var gate = Core.RenderGate.Hold();
        mesh ??= new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        return mesh;
    }
}
