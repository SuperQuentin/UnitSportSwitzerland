using Godot;
using UnitSport.Core;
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
        MaterialRole.Water => [("waves_tex", "res://assets/realistic/water/waves.png"), ("tex_bed", RealTex + "Gravel023_1K-JPG_Color.jpg")],
        MaterialRole.Interior or MaterialRole.Terminal => [("tex_plaster", RealTex + "Plaster001_1K-JPG_Color.jpg")],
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

    /// <summary>How far trees cast their shadow twig by twig, in metres whatever the zoom; beyond, by a coarser mesh.</summary>
    public static float TreeShadeNear => 26f * (GameSettings.Current.RealTreeShadows == EffectLevel.High ? 1f : 0.3f);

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
        m.SetShaderParameter("tree_lod", TreeLod);
        m.SetShaderParameter("tree_near", TreeNear);
        m.SetShaderParameter("tree_fade", TreeFade);
        return m;
    }
}
