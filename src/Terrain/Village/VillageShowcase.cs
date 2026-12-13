using Godot;
using UnitSport.Core;

namespace UnitSport.Terrain.Village;

/// <summary>The village dressing's pieces in the model viewer (#2267), one by one.</summary>
public static class VillageShowcase
{
    // ---- the model viewer --------------------------------------------------------------------------------------------------

    /// <summary>One piece by itself, as a mesh with the shared vertex-colour material.</summary>
    public static ArrayMesh Mesh(DressItem it, string? canton = "VD")
    {
        var g = new VillagePieces.Geo { Collision = false };
        VillagePieces.Emit(g, it with { At = Vector2.Zero, Y = 0, Yaw = 0 }, canton);
        var mesh = new ArrayMesh();
        if (g.Indices.Count == 0) return mesh;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = g.Vertices.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Color] = g.Colors.Select(c => c with { A = 1f }).ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = g.Indices.ToArray();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>Every piece, each variant that looks different.</summary>
    [Showcase("Village")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Pieces()
    {
        Node3D M(DressItem it, string? canton = "VD") => new MeshInstance3D { Mesh = Mesh(it, canton) };
        DressItem I(DressKind k, float len = 0, int variant = 0) => new(k, Vector2.Zero, 0, 0, len, variant);
        yield return ("Hedge", () => M(I(DressKind.Hedge, 2.5f)));
        yield return ("Picket fence (white)", () => M(I(DressKind.PicketFence, 2.5f)));
        yield return ("Picket fence (wood)", () => M(I(DressKind.PicketFence, 2.5f, 1)));
        yield return ("Rail fence", () => M(I(DressKind.RailFence, 2.5f)));
        yield return ("Dry-stone wall (Jura)", () => M(I(DressKind.StoneWall, 2.5f)));
        yield return ("Rubble wall (Valais)", () => M(I(DressKind.StoneWall, 2.5f, 1)));
        yield return ("Low wall with railings", () => M(I(DressKind.WallFence, 2.5f)));
        yield return ("Gate posts (picket)", () => M(I(DressKind.GatePosts, VillagePlan.Gate, (int)DressKind.PicketFence)));
        yield return ("Vegetable patch", () => M(I(DressKind.VegetablePatch, 0, 3)));
        yield return ("Fruit tree (apple)", () => M(I(DressKind.FruitTree)));
        yield return ("Fruit tree (pear)", () => M(I(DressKind.FruitTree, 0, 1)));
        yield return ("Laundry line", () => M(I(DressKind.LaundryLine, 4f, 2)));
        yield return ("Woodpile", () => M(I(DressKind.Woodpile, 3f)));
        yield return ("Woodpile (roofed)", () => M(I(DressKind.Woodpile, 3f, 1)));
        yield return ("Bench", () => M(I(DressKind.Bench, 1.6f)));
        yield return ("Swiss flag", () => M(I(DressKind.Flag)));
        yield return ("Vaud flag", () => M(I(DressKind.Flag, 0, VillagePlan.FlagCanton), "VD"));
        yield return ("Valais flag", () => M(I(DressKind.Flag, 0, VillagePlan.FlagCanton), "VS"));
        yield return ("Hay bales (wrapped)", () => M(I(DressKind.HayBales, 5)));
        yield return ("Hay bales (straw)", () => M(I(DressKind.HayBales, 4, 1)));
        yield return ("Fountain", () => M(I(DressKind.Fountain)));
        yield return ("Linden", () => M(I(DressKind.Linden)));
    }
}
