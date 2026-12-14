using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The street trees (#2289) in the model viewer (<c>--models</c>): each species as a tile draws it (its tree kind in the tile's
/// tree MultiMesh, at the style's detail) standing in its pit, a grate or a soil square, on a strip of sidewalk.
/// </summary>
public static class StreetTreeShowcase
{
    [Showcase("World", "Street trees")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var species in Enum.GetValues<StreetTreeSpecies>())
            foreach (var pit in new[] { TreePit.Grate, TreePit.Soil })
            {
                if (species == StreetTreeSpecies.Conifer && pit == TreePit.Grate) continue;
                yield return ($"{species} in a {pit.ToString().ToLowerInvariant()} pit", () => Node(species, pit, MeshDetail.High));
            }
        yield return ("Lime, PS1 detail", () => Node(StreetTreeSpecies.Lime, TreePit.Grate, MeshDetail.Low));
        foreach (var pit in new[] { TreePit.Grate, TreePit.Soil })
            yield return ($"{pit} pit alone", () => Pit(pit));
    }

    private static Node3D Node(StreetTreeSpecies species, TreePit pit, MeshDetail detail)
    {
        var root = new Node3D { Name = $"{species}{pit}" };
        var material = StyleKit.Material(MaterialRole.Tree);
        FogUniforms.Apply(material);
        float height = StreetTreeLayout.UsualHeight(species);
        var buffers = ChunkNode.BuildTreeBuffers(new[] { new TreeInstance(0, 0, 0, height, StreetTreeLayout.KindOf(species)) });
        // the box the viewer frames: the tree's own crown and height, not a tile's
        float r = height * 0.4f;
        var meshes = ChunkNode.BuildTreeMeshes(buffers, material, new Aabb(new Vector3(-r, -0.5f, -r), new Vector3(2 * r, height + 1f, 2 * r)), detail);
        root.AddChild(new MultiMeshInstance3D { Multimesh = species == StreetTreeSpecies.Conifer ? meshes.Conifers : meshes.Broadleaves });
        root.AddChild(Pit(pit));
        return root;
    }

    private static Material? _prop;

    private static Node3D Pit(TreePit pit)
    {
        var tree = new StreetTree(0, 0, 0, StreetTreeSpecies.Lime, 14f, pit, true, StreetTreeSource.Kerb, 0, 1);
        var cells = StreetLights.Build([], [tree])!;
        int c = Array.FindIndex(cells.Lights, m => m != null);
        return new MeshInstance3D { Name = $"{pit}Pit", Mesh = StreetLights.CellMesh(cells.Lights[c], null, _prop ??= StreetLights.LampMaterial(), null) };
    }
}
