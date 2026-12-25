using System.Collections.Generic;
using Godot;

namespace UnitSport.Styles;

/// <summary>
/// The realistic styles' vines, hedges and masonry (#2885): the modules <c>tools/trees/plants.py</c> makes, their one leaf atlas and
/// the two materials (<c>shaders/real_plant.gdshader</c>, <c>shaders/real_masonry.gdshader</c>). Cartoon and PS1 have none of it: their
/// pieces stay the builders' (<c>Terrain/Village/VillagePieces</c>, <c>Terrain/Vineyard/VineyardPieces</c>).
/// <see cref="Prepare"/> loads it on the main thread; the tile workers then only read it.
/// </summary>
public static class RealPlants
{
    private const string Plants = "res://assets/realistic/plants/", Sets = "res://assets/realistic/materials/";

    /// <summary>One detail of the vine row's module: its mesh, how far from the camera it is drawn (m), and whether it casts a shadow.</summary>
    public sealed record VineLevel(ArrayMesh Mesh, float From, float To, bool Shadow);

    /// <summary>A model's arrays, for what is baked into a tile's mesh.</summary>
    public sealed record Piece(Vector3[] Vertices, Vector3[] Normals, float[] Tangents, Vector2[] Uvs, Vector2[] Uv2s, int[] Indices);

    private static VineLevel[]? _vines;
    private static bool _full;
    private static readonly ArrayMesh?[] Modules = new ArrayMesh?[3];

    /// <summary>The atlas material of what stands in a tile's mesh (hedges, a patch's greens).</summary>
    public static ShaderMaterial? Baked { get; private set; }

    /// <summary>Walls, steps and copings.</summary>
    public static ShaderMaterial? Masonry { get; private set; }

    /// <summary>1.2 m of a clipped hedge along +X, one metre high from its foot, and what closes its -X end.</summary>
    public static Piece? Hedge { get; private set; }
    public static Piece? HedgeEnd { get; private set; }

    /// <summary>Whether the applied style draws these. Any thread.</summary>
    public static bool On => Masonry != null && StyleKit.Applied is VisualStyle.RealisticLow or VisualStyle.RealisticHigh;

    /// <summary>The vine row's module by distance, or null in a style that draws Cartoon's.</summary>
    public static VineLevel[]? Vines => On ? _vines : null;

    /// <summary>Loads what the applied style needs, and sets it for the renderer: nothing in Cartoon and PS1. Main thread.</summary>
    public static void Prepare()
    {
        if (StyleKit.Applied is not (VisualStyle.RealisticLow or VisualStyle.RealisticHigh)) return;
        bool full = StyleKit.EffectsOn;
        if (Masonry != null && full == _full) return;
        _full = full;
        Hedge ??= Load("hedge") is { } h ? Arrays(h) : null;
        HedgeEnd ??= Load("hedge_end") is { } e ? Arrays(e) : null;
        string[] names = ["vine_near", "vine_mid", "vine_far"];
        for (int i = 0; i < names.Length; i++) Modules[i] ??= (ArrayMesh?)Load(names[i])?.Duplicate();
        if (Hedge == null || HedgeEnd == null || System.Array.IndexOf(Modules, null) >= 0) return;   // not imported: Cartoon's pieces

        // where one level hands over to the next, and the last one sinks into the ground's painted rows
        (float near, float mid, float far) = full ? (22f, 62f, 220f) : (14f, 45f, 120f);
        Vector2[] into = [new(-2, -1), new(near * 0.75f, near), new(mid * 0.8f, mid)];
        Vector2[] outOf = [new(near * 0.75f, near), new(mid * 0.8f, mid), new(far * 0.7f, far)];
        _vines = new VineLevel[3];
        for (int i = 0; i < 3; i++)
        {
            var m = Plant();
            m.SetShaderParameter("row_apart", 1.7f);
            m.SetShaderParameter("lod_in", into[i]);
            m.SetShaderParameter("lod_out", outOf[i]);
            // ten triangles a module cast the shadow of all but the near rows, and of those too on the Mobile renderer
            var shadeFrom = i == 2 ? into[full ? 1 : 0] : into[i];
            m.SetShaderParameter("shadow_in", shadeFrom);
            m.SetShaderParameter("sink", i == 2 ? 0.6f : 0f);
            Modules[i]!.SurfaceSetMaterial(0, m);
            _vines[i] = new VineLevel(Modules[i]!, Mathf.Max(0f, shadeFrom.X), outOf[i].Y, i == 2 || full && i == 0);
        }
        Baked ??= Plant();
        Masonry ??= Stone();
    }

    private static ShaderMaterial Plant()
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/real_plant.gdshader") };
        m.SetShaderParameter("plant_tex", GD.Load<Texture2D>(Plants + "plants.webp"));
        m.SetShaderParameter("plant_nrm", GD.Load<Texture2D>(Plants + "plants_n.webp"));
        // a tiled GPU rejects by depth before it shades only until the first draw that discards (StyleKit.Configure)
        if (StyleKit.OnMobileRenderer) m.RenderPriority = 2;
        return m;
    }

    private static ShaderMaterial Stone()
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/real_masonry.gdshader") };
        foreach (var (role, set) in (System.ReadOnlySpan<(string, string)>)[("stone", "rubble"), ("slab", "concrete"), ("earth", "soil")])
        {
            m.SetShaderParameter(role + "_ah", GD.Load<Texture2D>($"{Sets}{set}_ah.webp"));
            if (role != "earth") m.SetShaderParameter(role + "_nr", GD.Load<Texture2D>($"{Sets}{set}_nr.jpg"));
        }
        return m;
    }

    private static ArrayMesh? Load(string name) => ModelCatalog.Mesh("plant:" + name);

    private static Piece Arrays(ArrayMesh mesh)
    {
        using var a = mesh.SurfaceGetArrays(0);
        return new Piece(a[(int)Mesh.ArrayType.Vertex].AsVector3Array(), a[(int)Mesh.ArrayType.Normal].AsVector3Array(),
            a[(int)Mesh.ArrayType.Tangent].AsFloat32Array(), a[(int)Mesh.ArrayType.TexUV].AsVector2Array(),
            a[(int)Mesh.ArrayType.TexUV2].AsVector2Array(), a[(int)Mesh.ArrayType.Index].AsInt32Array());
    }
}
