using Godot;

namespace UnitSport.Styles;

/// <summary>The realistic styles' textures, by role (docs/notes/styles/realistic.md).</summary>
public static partial class StyleKit
{
    /// <summary>Whether the applied style is one of the two realistic ones.</summary>
    public static bool Realistic => Applied is VisualStyle.RealisticLow or VisualStyle.RealisticHigh;

    /// <summary>A material with a shader of its own, no role's: <c>/style reload</c> reaches it in a debug build.</summary>
    internal static ShaderMaterial Own(string path)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>(path) };
#if DEBUG
        m.Shader = LookLab.Override(path) ?? m.Shader;
        lock (Owned)
        {
            Owned.RemoveAll(o => !o.Material.TryGetTarget(out _));
            Owned.Add((new(m), path));
        }
#endif
        return m;
    }

#if DEBUG
    private static readonly System.Collections.Generic.List<(System.WeakReference<ShaderMaterial> Material, string Path)> Owned = [];

    /// <summary>The materials of <see cref="Own"/> with their shaders as reloaded, or as built.</summary>
    private static void ReconfigureOwned()
    {
        lock (Owned)
            foreach (var (weak, path) in Owned)
                if (weak.TryGetTarget(out var m) && GodotObject.IsInstanceValid(m))
                    m.Shader = LookLab.Override(path) ?? GD.Load<Shader>(path);
    }
#endif

    private const string RealTex = "res://assets/realistic/textures/";
    private const string RealTrees = "res://assets/realistic/trees/";

    /// <summary>The CC0 sets the realistic shaders sample, by role (assets/ASSETS.md).</summary>
    private static (string Uniform, string File)[] RealTextures(MaterialRole role) => role switch
    {
        MaterialRole.Road => [("tex_asphalt", RealTex + "Asphalt031_1K-JPG_Color.jpg"), ("tex_gravel", RealTex + "Gravel023_1K-JPG_Color.jpg")],
        MaterialRole.Building => [("tex_plaster", RealTex + "Plaster001_1K-JPG_Color.jpg"), ("tex_roof", RealTex + "RoofingTiles006_1K-JPG_Color.jpg")],
        MaterialRole.Water => [("waves_tex", "res://assets/realistic/water/waves.png"), ("tex_bed", RealTex + "Gravel023_1K-JPG_Color.jpg")],
        MaterialRole.Interior => [("tex_plaster", RealTex + "Plaster001_1K-JPG_Color.jpg")],
        MaterialRole.TreeFar =>
        [
            ("impostor_side_conifer", RealTrees + "conifer_side.png"), ("impostor_top_conifer", RealTrees + "conifer_top.png"),
            ("impostor_side_broadleaf", RealTrees + "broadleaf_side.png"), ("impostor_top_broadleaf", RealTrees + "broadleaf_top.png"),
        ],
        _ => [],
    };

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
