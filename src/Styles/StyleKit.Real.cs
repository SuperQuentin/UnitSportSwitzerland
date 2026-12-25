using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Styles;

/// <summary>The realistic styles' textures, by role (docs/notes/styles/realistic.md).</summary>
public static partial class StyleKit
{
    private const string RealTex = "res://assets/realistic/textures/";
    private const string RealTrees = "res://assets/realistic/trees/";

    /// <summary>The CC0 sets the realistic shaders sample, by role (assets/ASSETS.md).</summary>
    private static (string Uniform, string File)[] RealTextures(MaterialRole role) => role switch
    {
        MaterialRole.Terrain =>
        [
            ("tex_grass", RealTex + "Grass004_1K-JPG_Color.jpg"), ("nrm_grass", RealTex + "Grass004_1K-JPG_NormalGL.jpg"),
            ("tex_forest", RealTex + "Ground078_1K-JPG_Color.jpg"), ("nrm_forest", RealTex + "Ground078_1K-JPG_NormalGL.jpg"),
            ("tex_gravel", RealTex + "Gravel023_1K-JPG_Color.jpg"), ("nrm_gravel", RealTex + "Gravel023_1K-JPG_NormalGL.jpg"),
            ("tex_rock", RealTex + "Rock058_1K-JPG_Color.jpg"), ("tex_snow", RealTex + "Snow006_1K-JPG_Color.jpg"),
        ],
        MaterialRole.Road => [("tex_asphalt", RealTex + "Asphalt031_1K-JPG_Color.jpg"), ("tex_gravel", RealTex + "Gravel023_1K-JPG_Color.jpg")],
        MaterialRole.Building => [("tex_plaster", RealTex + "Plaster001_1K-JPG_Color.jpg"), ("tex_roof", RealTex + "RoofingTiles006_1K-JPG_Color.jpg")],
        MaterialRole.Interior => [("tex_plaster", RealTex + "Plaster001_1K-JPG_Color.jpg")],
        MaterialRole.TreeFar =>
        [
            ("impostor_colour", RealTrees + "impostors.webp"), ("impostor_shape", RealTrees + "impostors_n.webp"),
        ],
        _ => [],
    };

    /// <summary>Where a pair of a realistic tree's meshes hands over (<see cref="TreeMid"/>).</summary>
    private static void TreeLevels(ShaderMaterial m)
    {
        m.SetShaderParameter("mid_near", TreeMid);
        m.SetShaderParameter("mid_fade", TreeMidFade);
    }

    /// <summary>Where a realistic tree's full model hands over to its middle one (a quarter of the triangles), in metres, and over how many.</summary>
    public static float TreeMid => LightTrees ? 16f : 28f;
    public static float TreeMidFade => LightTrees ? 3f : 5f;

    /// <summary>How far trees cast their shadow twig by twig, in metres; beyond, by a coarser mesh.</summary>
    public static float TreeShadeNear => LightTrees ? 28f : 40f;

    /// <summary>
    /// A material for one surface of a realistic tree (<see cref="ModelCatalog.Tree"/>): its bark, or its leaf cards, as the applied
    /// style's <see cref="MaterialRole.Tree"/> material with that surface's textures. Restyled like every other material.
    /// </summary>
    /// <param name="level">0 a tree alone, 1 the full mesh of a pair, 2 the middle one (<see cref="TreeMid"/>).</param>
    public static ShaderMaterial TreeSurface(TreeSpecies species, bool leaves, int level = 0)
    {
        var m = Material(MaterialRole.Tree);
        // an orchard tree bears the shrub's small leaves
        string cards = "cards_" + (species == TreeSpecies.Fruit ? TreeSpecies.Shrub : species).ToString().ToLowerInvariant();
        string bark = species <= TreeSpecies.Arolla ? "bark_pine" : "bark_oak";
        m.SetShaderParameter("species", (int)species);
        m.SetShaderParameter("leaves", leaves);
        m.SetShaderParameter("tree_level", level);
        m.SetShaderParameter("albedo_tex", GD.Load<Texture2D>(RealTrees + (leaves ? cards + ".webp" : bark + "_color.jpg")));
        m.SetShaderParameter("normal_tex", GD.Load<Texture2D>(RealTrees + (leaves ? cards + "_n.webp" : bark + "_normal.jpg")));
        return m;
    }

    /// <summary>
    /// The material of a tree's shadow caster (<c>shaders/real_tree_shade</c>). Not restyled: a restyle makes the near trees anew
    /// (<c>ClientWorld.ApplyNearTrees</c>).
    /// </summary>
    public static ShaderMaterial TreeShade(TreeSpecies species, bool fine)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/real_tree_shade.gdshader") };
        m.SetShaderParameter("species", (int)species);
        m.SetShaderParameter("tree_level", fine ? 1 : 2);
        m.SetShaderParameter("shade_near", TreeShadeNear);
        m.SetShaderParameter("shade_share", LightTrees ? 0.6f : 1f);   // its light has no sky bounce to brighten a closed wood's floor: more sun flecks
        m.SetShaderParameter("tree_lod", TreeLod);
        m.SetShaderParameter("tree_near", TreeNear);
        m.SetShaderParameter("tree_fade", TreeFade);
        return m;
    }
}
