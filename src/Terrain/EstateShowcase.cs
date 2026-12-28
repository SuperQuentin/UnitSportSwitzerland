using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Housing-estate blocks (#2675) in the model viewer: a long slab and a tower, each with its balcony bands and with its
/// loggias. They go through the game's own builder and building material on Le Lignon's tile, with a door's canopy on the south
/// front (the viewer's side). The dress lives in the building shader, which follows the eye's ray, so turn the camera to see the
/// parapets stand out from the wall.
/// </summary>
public static class EstateShowcase
{
    private static readonly TileId Lignon = new(2496, 1117);
    private const float Ground = 410f;

    [Showcase("Terrain", "Housing estate")]
    private static IEnumerable<(string, Func<Node3D>)> Blocks()
    {
        yield return ("Slab, balcony bands (1960s)", () => Block(FacadeDress.EstateBand, EstateRule.Form.Slab, 60f, 13f, 10, 1966));
        yield return ("Slab, loggias (1970s)", () => Block(FacadeDress.EstateLoggia, EstateRule.Form.Slab, 60f, 13f, 10, 1972));
        yield return ("Tower, balcony bands", () => Block(FacadeDress.EstateBand, EstateRule.Form.Tower, 22f, 20f, 14, 1968));
        yield return ("Tower, loggias", () => Block(FacadeDress.EstateLoggia, EstateRule.Form.Tower, 22f, 20f, 14, 1975));
    }

    private static Node3D Block(FacadeDress want, EstateRule.Form form, float w, float d, int floors, ushort year,
        EstateEntrance.Shape? entrance = null)
    {
        float height = floors * 2.8f;
        var solid = BalconyShowcase.Solid(0f, Ground, w, d, height, height, false);
        Building Make(uint egid) => new()
        {
            Kind = BuildingKind.Apartment, Egid = egid, YearBuilt = year, Floors = (byte)floors, MinY = Ground, MaxY = Ground + height,
            Triangles = solid,
        };
        // the first register number whose dress is the one this sample shows (EstateDress keys it on the EGID)
        uint egid = 1;
        while (BuildingMeshBuilder.EstateDress(Make(egid)) != want) egid++;
        var b = Make(egid);
        var tile = new BuildingTile { Id = Lignon, Buildings = new List<Building> { b } };
        TownBlocks.Apply(tile);
        // set by hand: the viewer has no register doors for EstateRule to read the block from
        tile.Buildings[0].Estate = form;
        var kind = tile.Buildings[0].Kind;
        var at = new Vector3(entrance == null ? -w / 4 : 0f, Ground, d / 2 + 0.03f);
        var doors = new[]
        {
            new DoorSpot(0, at, new Vector3(0, 0, 1), entrance?.DoorWidth ?? 1.2f, entrance?.DoorHeight ?? 2.3f)
                { Kind = kind, Hang = DoorBudget.HangFor(kind), Vehicle = DoorBudget.VehicleFor(kind), Entrance = entrance },
        };
        var material = StyleKit.Material(MaterialRole.Building);
        FogUniforms.Apply(material);
        var node = new Node3D();
        node.AddChild(new MeshInstance3D
        {
            Mesh = ChunkNode.ToArrayMesh(BuildingMeshBuilder.Build(tile, doors, StyleKit.Detail)!, material),
            Position = new Vector3(0f, -Ground, 0f),
        });
        if (entrance is { } shape)
        {
            var dressing = EstateEntrance.Node(shape);
            dressing.Position = at - new Vector3(0f, Ground, 0f);
            node.AddChild(dressing);
            var plates = StyleKit.Material(MaterialRole.Prop);
            plates.SetShaderParameter("flicker", 0f);
            FogUniforms.Apply(plates);
            var number = StreetSignPlan.NumberClear(StreetSignBuilder.DoorOf(doors[0]), "24", [], []);
            if (StreetSignBuilder.Build([], [number], [], PlateStyle.Of("GE"), plates, ShopSignAtlas.Material(node)) is { } signs)
            {
                signs.Position = new Vector3(0f, -Ground, 0f);
                node.AddChild(signs);
            }
        }
        return node;
    }

    /// <summary>One entrance (#3145) at the middle of a two-storey piece of an estate's wall, with its door, canopy and plinth.</summary>
    public static Node3D Entrance(EstateEntrance.Shape shape) =>
        Block(FacadeDress.EstateBand, EstateRule.Form.Slab, 8f, 3f, 2, 1966, shape);
}
