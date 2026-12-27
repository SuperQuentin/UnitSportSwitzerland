using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A town block's facade relief by era (#2459) in the model viewer: 19th-century, interwar and 1960s blocks under flat
/// roofs (cornice, string course, surrounds, quoins, or the plain slab edge), a historic one under a pitched roof (its
/// eaves, no cornice) and a row of three attached historic blocks (no cornice along the party walls). Built through the
/// game's own builder and building material, on a tile pinned to the town class (a few buildings alone read as open
/// country). The street front faces -z (north).
/// </summary>
public static class TownBlockShowcase
{
    private readonly record struct Block(BuildingKind Kind, ushort Year, byte Floors, float W, float D, float Eave, float Ridge);

    private static readonly TileId Lausanne = new(2537, 1152);

    [Showcase("Terrain", "Town block")]
    private static IEnumerable<(string, Func<Node3D>)> Samples()
    {
        yield return ("1890s block, flat roof", () => Street(SettlementClass.CityCentre, new Block(BuildingKind.Apartment, 1890, 5, 18f, 13f, 16.5f, 16.5f)));
        yield return ("1930s block, flat roof", () => Street(SettlementClass.CityCentre, new Block(BuildingKind.Apartment, 1934, 5, 20f, 12f, 15.5f, 15.5f)));
        yield return ("1960s block, flat roof", () => Street(SettlementClass.CityResidential, new Block(BuildingKind.Apartment, 1966, 6, 24f, 12f, 17.5f, 17.5f)));
        yield return ("1900s block, pitched roof", () => Street(SettlementClass.CityCentre, new Block(BuildingKind.Apartment, 1902, 4, 16f, 12f, 13f, 17f)));
        yield return ("Old town row, three 1880s blocks", () => Street(SettlementClass.OldTown,
            new Block(BuildingKind.Apartment, 1880, 4, 11f, 12f, 13f, 13f),
            new Block(BuildingKind.Commercial, 1885, 5, 13f, 12f, 16f, 16f),
            new Block(BuildingKind.Apartment, 0, 4, 10f, 12f, 13.5f, 13.5f)));
    }

    /// <summary>The blocks side by side along x (touching: a terraced row), each with a door on the street (-z).</summary>
    private static Node3D Street(SettlementClass place, params Block[] blocks)
    {
        const float ground = 500f, middle = 500f; // in the tile's middle, so nothing reads the tile's edge
        float width = 0f;
        foreach (var b in blocks) width += b.W;
        var buildings = new List<Building>();
        var doors = new List<DoorSpot>();
        float x = middle - width / 2f;
        for (int i = 0; i < blocks.Length; i++)
        {
            var b = blocks[i];
            float cx = x + b.W / 2f;
            buildings.Add(new Building
            {
                Kind = b.Kind, YearBuilt = b.Year, Floors = b.Floors, MinY = ground, MaxY = ground + b.Ridge,
                Triangles = Offset(BalconyShowcase.Solid(cx, ground, b.W, b.D, b.Eave, b.Ridge, false), middle),
            });
            doors.Add(new DoorSpot(i, new Vector3(cx, ground, middle - b.D / 2 - 0.03f), new Vector3(0, 0, -1), 1.1f, 2.3f) { Kind = b.Kind });
            x += b.W;
        }
        var tile = new BuildingTile { Id = Lausanne, Buildings = buildings };
        SettlementMap.Pin(tile, SettlementMap.Uniform(Lausanne, place));
        var material = StyleKit.Material(MaterialRole.Building);
        FogUniforms.Apply(material);
        var node = new Node3D();
        node.AddChild(new MeshInstance3D
        {
            Mesh = ChunkNode.ToArrayMesh(BuildingMeshBuilder.Build(tile, doors.ToArray(), StyleKit.Detail)!, material),
            Position = new Vector3(-middle, -ground, -middle),
        });
        return node;
    }

    // the solid moved from z = 0 to the tile's middle (Solid centres its depth on z = 0)
    private static float[] Offset(float[] t, float dz)
    {
        for (int i = 2; i < t.Length; i += 3) t[i] += dz;
        return t;
    }
}
