using Godot;

namespace UnitSport.Styles;

/// <summary>The realistic styles' textures, by role (docs/notes/styles/realistic.md).</summary>
public static partial class StyleKit
{
    private const string RealTex = "res://assets/realistic/textures/";
    private const string RealSets = "res://assets/realistic/materials/";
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
        MaterialRole.Road => Sets("asphalt asphalt_dark concrete setts_arc slabs gravel dirt rubble"),
        MaterialRole.Building => Sets("render render_old ashlar stone_pale rubble logs boards brick siding tiles_flat tiles_roman slates shingles bitumen gravel concrete"),
        MaterialRole.Interior => [("tex_plaster", RealTex + "Plaster001_1K-JPG_Color.jpg")],
        MaterialRole.TreeFar =>
        [
            ("impostor_side_conifer", RealTrees + "conifer_side.png"), ("impostor_top_conifer", RealTrees + "conifer_top.png"),
            ("impostor_side_broadleaf", RealTrees + "broadleaf_side.png"), ("impostor_top_broadleaf", RealTrees + "broadleaf_top.png"),
        ],
        _ => [],
    };

    /// <summary>The packed sets named (tools/realistic/materials.txt), as the uniforms <c>name_ah</c> and <c>name_nr</c>.</summary>
    private static (string Uniform, string File)[] Sets(string names) => SetRows.GetOrAdd(names, static n =>
        [.. n.Split(' ').SelectMany(s => new[] { (s + "_ah", RealSets + s + "_ah.webp"), (s + "_nr", RealSets + s + "_nr.jpg") })]);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string, string)[]> SetRows = new();

    /// <summary>
    /// A material for one surface of a catalogue tree (<see cref="ModelCatalog"/>): its bark, or
    /// its leaf cards, as the applied style's <see cref="MaterialRole.Tree"/> material with that
    /// surface's textures. Restyled like every other material.
    /// </summary>
    public static ShaderMaterial TreeSurface(string id, bool leaves)
    {
        var m = Material(MaterialRole.Tree);
        bool conifer = id == ModelCatalog.TreeConifer;
        string bark = conifer ? "pine" : "oak";
        m.SetShaderParameter("leaves", leaves);
        // the instance colours vary around the kind's mean (ChunkNode.Pack)
        if (conifer) m.SetShaderParameter("tint_ref", new Color(0.165f, 0.285f, 0.145f));
        if (leaves)
        {
            m.SetShaderParameter("albedo_tex", GD.Load<Texture2D>(RealTrees + (conifer ? "leaves_pine.png" : "leaves_ash.png")));
        }
        else
        {
            m.SetShaderParameter("albedo_tex", GD.Load<Texture2D>(RealTrees + $"bark_{bark}_color.jpg"));
            m.SetShaderParameter("normal_tex", GD.Load<Texture2D>(RealTrees + $"bark_{bark}_normal.jpg"));
            m.SetShaderParameter("use_normal_map", true);
            // the unit tree is squashed sideways: the bark tiles round the trunk, not along it
            m.SetShaderParameter("uv_scale", conifer ? new Vector2(1f, 1f) : new Vector2(0.5f, 5f));
        }
        return m;
    }
}
