using Godot;
using UnitSport.Terrain.Format;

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
        MaterialRole.Interior => [("tex_plaster", RealTex + "Plaster001_1K-JPG_Color.jpg")],
        MaterialRole.TreeFar =>
        [
            ("impostor_colour", RealTrees + "impostors.webp"), ("impostor_shape", RealTrees + "impostors_n.webp"),
        ],
        _ => [],
    };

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
