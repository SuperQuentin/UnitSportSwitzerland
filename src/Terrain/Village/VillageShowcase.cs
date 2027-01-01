using Godot;
using UnitSport.Core;

namespace UnitSport.Terrain.Village;

/// <summary>The village dressing's pieces in the model viewer (#2267), one by one.</summary>
public static class VillageShowcase
{
    // ---- the model viewer --------------------------------------------------------------------------------------------------

    /// <summary>
    /// One piece by itself, built as the game builds it: the tile's prop mesh under the style kit's prop material (vertex colours,
    /// both faces, its own shading), not the viewer's default material, which drew every piece a flat grey cutout.
    /// </summary>
    public static ArrayMesh Mesh(DressItem it, string? canton = "VD")
    {
        UnitSport.Styles.RealPlants.Prepare();
        var real = UnitSport.Styles.RealPlants.On ? RealGeo.New() : null;
        // a fruit tree or a linden is one of the tile's trees in the realistic styles ("Trees" shows those)
        var g = new VillagePieces.Geo { Collision = false, Real = VillagePieces.RealTree(it) == null ? real : null };
        VillagePieces.Emit(g, it with { At = Vector2.Zero, Y = 0, Yaw = 0 }, canton);
        if (g.Indices.Count == 0) return real?.Onto(null) ?? new ArrayMesh();
        var material = UnitSport.Styles.StyleKit.Material(UnitSport.Styles.MaterialRole.Prop);
        material.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(material);
        var mesh = ChunkNode.ToPropMesh(new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray()), material);
        return real?.Onto(mesh) ?? mesh;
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
        yield return ("Fruit tree (plum)", () => M(I(DressKind.FruitTree, 0, 3)));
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
        // the overhead layer (#2278)
        yield return ("Facade flag (Swiss)", () => M(I(DressKind.FacadeFlag)));
        yield return ("Facade flag (Bern)", () => M(I(DressKind.FacadeFlag, 0, VillagePlan.FlagCanton), "BE"));
        yield return ("Facade flag (commune, per fess)", () => M(I(DressKind.FacadeFlag, 0, VillagePlan.FlagCommune | 7 << 8)));
        yield return ("Facade flag (commune, quartered)", () => M(I(DressKind.FacadeFlag, 0, VillagePlan.FlagCommune | (2 << 6 | 15) << 8)));
        yield return ("Flagpole (Swiss)", () => M(I(DressKind.Flagpole)));
        yield return ("Flagpole (Geneva)", () => M(I(DressKind.Flagpole, 0, VillagePlan.FlagCanton), "GE"));
        // a mountain village's (#2283)
        yield return ("Woodpile (mountain, along the wall)", () => M(I(DressKind.Woodpile, 6f, VillagePlan.WoodTall)));
        yield return ("Steps up a footpath", () => M(I(DressKind.Steps, 4f, VillagePlan.StepsVariant(1.2f, 1.2f)), "VS"));
        yield return ("Retaining wall up a lane", () => M(I(DressKind.RetainingWall, 4f, VillagePlan.WallVariant(1.8f, 0.6f)), "VS"));
        // the plot edges along the streets (#2461)
        yield return ("Gravel drive", () => M(I(DressKind.Drive, 2f, VillagePlan.DriveVariant(VillagePlan.DriveWidth, 0.15f, false))));
        yield return ("Asphalt drive", () => M(I(DressKind.Drive, 2f, VillagePlan.DriveVariant(VillagePlan.DriveWidth, 0f, true))));
        yield return ("Estate slab path", () => M(I(DressKind.Drive, 2f, VillagePlan.DriveVariant(VillagePlan.EstatePathWidth, 0f, false) | VillagePlan.DriveSlabs)));
        yield return ("Garden path", () => M(I(DressKind.Drive, 2f, VillagePlan.DriveVariant(VillagePlan.PathWidth, 0f, false))));
        yield return ("Letterbox (anthracite)", () => M(I(DressKind.Letterbox)));
        yield return ("Letterbox (red)", () => M(I(DressKind.Letterbox, 0, 3)));
        yield return ("Gate posts (hedge)", () => M(I(DressKind.GatePosts, VillagePlan.YardGate, (int)DressKind.Hedge)));
    }
}
