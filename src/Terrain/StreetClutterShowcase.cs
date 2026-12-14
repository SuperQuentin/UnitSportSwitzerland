using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain;

/// <summary>The sidewalk clutter's pieces in the model viewer (#2297), one by one, built as the game builds them.</summary>
public static class StreetClutterShowcase
{
    /// <summary>One piece under the style kit's prop material (vertex colours, both faces), as a tile's clutter cell draws it.</summary>
    public static ArrayMesh Mesh(ClutterKind kind, int variant = 0)
    {
        var g = new VillagePieces.Geo { Collision = false };
        StreetClutter.Emit(g, new ClutterItem(kind, Vector3.Zero, Vector3.Back, variant));
        if (g.Indices.Count == 0) return new ArrayMesh();
        var material = UnitSport.Styles.StyleKit.Material(UnitSport.Styles.MaterialRole.Prop);
        material.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(material);
        return ChunkNode.ToPropMesh(new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray()), material);
    }

    /// <summary>Every piece, each variant that looks different.</summary>
    [Showcase("World", "Sidewalk clutter")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Pieces()
    {
        Node3D M(ClutterKind k, int v = 0) => new MeshInstance3D { Mesh = Mesh(k, v) };
        yield return ("Bench", () => M(ClutterKind.Bench));
        yield return ("Litter bin (green)", () => M(ClutterKind.CityBin));
        yield return ("Litter bin (grey)", () => M(ClutterKind.CityBin, 1));
        yield return ("Robidog", () => M(ClutterKind.Robidog));
        yield return ("Bike rack (empty)", () => M(ClutterKind.BikeRack, 0));
        // three bikes (v % 4 == 3) on different spots and paints
        yield return ("Bike rack (three bikes)", () => M(ClutterKind.BikeRack, 3 | (0 << 2) | (1 << 4) | (2 << 6) | (1 << 8) | (2 << 11) | (3 << 14)));
        yield return ("Bollard (steel)", () => M(ClutterKind.Bollard));
        yield return ("Bollard (concrete)", () => M(ClutterKind.Bollard, 3));
        yield return ("Planter (trough)", () => M(ClutterKind.Planter));
        yield return ("Planter (round)", () => M(ClutterKind.Planter, 1));
        yield return ("Poster column", () => M(ClutterKind.PosterColumn, 1234));
        yield return ("Advertising pillar", () => M(ClutterKind.AdPillar, 5));
        yield return ("Utility cabinet", () => M(ClutterKind.Cabinet));
        yield return ("Post box", () => M(ClutterKind.PostBox));
    }
}
