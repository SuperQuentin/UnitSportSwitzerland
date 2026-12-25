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

    /// <summary>How many of a tree's leaf sprays cast its shadow, beside the camera and from 45 m on: most of a tree's cost is there.</summary>
    private static void TreeShadows(ShaderMaterial m)
    {
        m.SetShaderParameter("shadow_first", LightTrees ? 0.5f : 1f);
        m.SetShaderParameter("shadow_sprays", LightTrees ? 0.3f : 0.5f);
    }

    /// <summary>
    /// A material for one surface of a realistic tree (<see cref="ModelCatalog.Tree"/>): its bark, or its leaf cards, as the applied
    /// style's <see cref="MaterialRole.Tree"/> material with that surface's textures. Restyled like every other material.
    /// </summary>
    public static ShaderMaterial TreeSurface(TreeSpecies species, bool leaves)
    {
        var m = Material(MaterialRole.Tree);
        // an orchard tree bears the shrub's small leaves
        string cards = "cards_" + (species == TreeSpecies.Fruit ? TreeSpecies.Shrub : species).ToString().ToLowerInvariant();
        string bark = species <= TreeSpecies.Arolla ? "bark_pine" : "bark_oak";
        m.SetShaderParameter("species", (int)species);
        m.SetShaderParameter("leaves", leaves);
        m.SetShaderParameter("albedo_tex", GD.Load<Texture2D>(RealTrees + (leaves ? cards + ".webp" : bark + "_color.jpg")));
        m.SetShaderParameter("normal_tex", GD.Load<Texture2D>(RealTrees + (leaves ? cards + "_n.webp" : bark + "_normal.jpg")));
        return m;
    }
}
