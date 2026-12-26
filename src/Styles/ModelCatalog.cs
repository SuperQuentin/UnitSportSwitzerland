using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Styles;

/// <summary>
/// Imported models by semantic id, per visual style (docs/notes/styles/assets.md): a style that
/// has a model for an id gets it, a style that has none borrows its parent's through the same
/// fallback chain as the materials, and where no style down the chain has one the caller builds
/// its own procedural mesh. Gameplay never reads these meshes: an imported model is fitted to
/// the canonical dimensions (the unit tree, a car's catalogue size), never the other way round.
/// </summary>
public static class ModelCatalog
{
    /// <summary>The model of a tree of <see cref="TreeKinds"/> (0 to <see cref="TreeKinds.Count"/>): <c>tree:spruce_1</c>, unit size.</summary>
    public static string TreeId(int tree) => "tree:" + TreeKinds.Name(tree);

    private static readonly Dictionary<VisualStyle, Dictionary<string, string>> Models = new()
    {
        [VisualStyle.Ps1] = new(),
        [VisualStyle.Cartoon] = new(),
        // grown by tools/trees
        [VisualStyle.RealisticLow] = Enumerable.Range(0, TreeKinds.Count)
            .ToDictionary(TreeId, tree => $"res://assets/realistic/trees/{TreeKinds.Name(tree)}.glb")
            // the vine row's levels and the hedge (RealPlants, tools/trees/plants.py)
            .Concat(new[] { "vine_near", "vine_mid", "vine_far", "hedge", "hedge_end" }
                .Select(name => KeyValuePair.Create("plant:" + name, $"res://assets/realistic/plants/{name}.glb"))).ToDictionary(),
        [VisualStyle.RealisticHigh] = new(),
    };

    /// <summary>Every id any style has, for <c>--style-report</c>.</summary>
    public static IEnumerable<string> Ids
    {
        get
        {
            var ids = new SortedSet<string>();
            foreach (var models in Models.Values) ids.UnionWith(models.Keys);
            return ids;
        }
    }

    /// <summary>Which style's model an id resolves to in <paramref name="style"/>, and its path; null when none has one.</summary>
    public static (VisualStyle From, string Path)? Resolve(VisualStyle style, string id)
    {
        for (VisualStyle? s = style; s is { } at; s = StyleKit.Parent(at))
            if (Models[at].TryGetValue(id, out var path))
                return (at, path);
        return null;
    }

    /// <summary>The paths the catalogue lists, for <c>--style-report</c>'s existence check.</summary>
    public static IEnumerable<(VisualStyle Style, string Id, string Path)> All()
    {
        foreach (var (style, models) in Models)
            foreach (var (id, path) in models)
                yield return (style, id, path);
    }

    /// <summary>
    /// A tree of <see cref="TreeKinds"/> with its bark and leaf materials (<see cref="StyleKit.TreeSurface"/>), the caller's own;
    /// null where the applied style has none and the builders' trees serve. Main thread.
    /// </summary>
    /// <param name="level">0 a tree alone, 1 the full mesh of a pair, 2 the model's middle one (<see cref="StyleKit.TreeMid"/>), 3 what casts the shadow of both, 4 the same twig by twig (<see cref="StyleKit.TreeShadeNear"/>).</param>
    public static ArrayMesh? Tree(int tree, int level = 0)
    {
        if (Mesh(TreeId(tree), level switch { 2 => "_mid", 3 => "_shade", 4 => "_dapple", _ => "" }) is not { } model) return null;
        var mesh = (ArrayMesh)model.Duplicate();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            mesh.SurfaceSetMaterial(s, level >= 3 ? StyleKit.TreeShade((TreeSpecies)(tree / TreeKinds.Shapes), fine: level == 4) : StyleKit.TreeSurface((TreeSpecies)(tree / TreeKinds.Shapes), IsLeaves(mesh, s), level));
        return mesh;
    }

    /// <summary>Whether a tree model's surface is its leaf cards, by its name or its material's.</summary>
    private static bool IsLeaves(ArrayMesh mesh, int surface)
    {
        string name = mesh.SurfaceGetName(surface);
        if (name.Length > 0) return name.Contains("leaves", System.StringComparison.OrdinalIgnoreCase);
        return mesh.SurfaceGetMaterial(surface) is { } m ? m.ResourceName.Contains("leaves") : surface == 1;
    }

    private static readonly Dictionary<string, ArrayMesh> Loaded = new();

    /// <summary>
    /// The mesh of the model <paramref name="id"/> resolves to in the applied style, or null when
    /// no style down the chain has one. Loaded once and shared: callers set surface materials on
    /// a copy (<see cref="Resource.Duplicate"/>), never on this. Main thread.
    /// </summary>
    /// <param name="part">Which of the file's meshes, by the end of its node's name; the first one when empty.</param>
    public static ArrayMesh? Mesh(string id, string part = "")
    {
        if (Resolve(StyleKit.Applied, id) is not { } found) return null;
        if (Loaded.TryGetValue(found.Path + part, out var cached)) return cached;
        var scene = GD.Load<PackedScene>(found.Path).Instantiate();
        ArrayMesh? mesh = null;
        foreach (var node in scene.FindChildren("*", "MeshInstance3D", true, false))
            if (((MeshInstance3D)node).Mesh is ArrayMesh m && node.Name.ToString().EndsWith(part)) { mesh = m; break; }
        if (mesh == null && part.Length == 0 && scene is MeshInstance3D { Mesh: ArrayMesh root }) mesh = root;
        scene.Free();
        if (mesh == null)
        {
            GD.PushError($"[models] {found.Path} holds no mesh{(part.Length > 0 ? $" *{part}" : "")}");
            return null;
        }
        Loaded[found.Path + part] = mesh;
        return mesh;
    }
}
