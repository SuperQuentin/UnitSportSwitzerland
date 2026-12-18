using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Ontario's house catalogue (#2226) in the model viewer: one building of each <see cref="OntarioStyle"/>, on a tile
/// whose rules profile is Ontario, through the game's own builder and building material, its front door on the south
/// side (porch, dormer and garage door where the style has them).
/// </summary>
public static class OntarioShowcase
{
    /// <summary>One sample per style: its use, year, storeys, plan, eave and ridge, and the roof's form.</summary>
    private readonly record struct Sample(string Name, OntarioStyle Want, BuildingKind Kind, ushort Year, byte Floors, float W, float D, float Eave, float Ridge, bool Hip);

    private static readonly Sample[] Samples =
    {
        new("Old North brick house", OntarioStyle.BrickVictorian, BuildingKind.House, 1895, 2, 9f, 13f, 6.4f, 10.2f, true),
        new("Worker cottage, buff brick", OntarioStyle.BuffCottage, BuildingKind.House, 1890, 1, 6.5f, 10f, 4.2f, 7.4f, false),
        new("Worker cottage, siding", OntarioStyle.SidingCottage, BuildingKind.House, 1895, 1, 6.5f, 10f, 4.2f, 7.4f, false),
        new("Red-brick gable-front", OntarioStyle.BrickGableFront, BuildingKind.House, 1900, 2, 6.2f, 11f, 6.0f, 9.0f, false),
        new("Postwar bungalow", OntarioStyle.PostwarBungalow, BuildingKind.House, 1955, 1, 10f, 8f, 3.2f, 5.4f, true),
        new("1970s ranch bungalow", OntarioStyle.RanchBungalow, BuildingKind.House, 1975, 1, 17f, 10f, 3.2f, 5.6f, true),
        new("Corner store", OntarioStyle.CornerStore, BuildingKind.Commercial, 1890, 2, 8f, 14f, 7.8f, 7.8f, false),
        new("Victorian commercial row", OntarioStyle.CommercialRow, BuildingKind.Commercial, 1885, 3, 19f, 24f, 13.5f, 13.5f, false),
        new("Office slab", OntarioStyle.OfficeSlab, BuildingKind.Commercial, 1972, 10, 32f, 18f, 39f, 39f, false),
        new("Glass tower", OntarioStyle.GlassTower, BuildingKind.Commercial, 2008, 18, 26f, 26f, 70f, 70f, false),
        new("Strip mall", OntarioStyle.StripMall, BuildingKind.Commercial, 1985, 1, 48f, 18f, 5f, 5f, false),
        new("Big-box store", OntarioStyle.BigBox, BuildingKind.Commercial, 1998, 1, 90f, 70f, 8.5f, 8.5f, false),
        new("Brick block", OntarioStyle.BrickBlock, BuildingKind.Apartment, 1925, 3, 24f, 14f, 11.5f, 11.5f, false),
        new("House since 1990", OntarioStyle.ModernHouse, BuildingKind.House, 2004, 2, 16f, 12f, 6.2f, 9.4f, true),
        new("Apartment tower", OntarioStyle.ApartmentTower, BuildingKind.Apartment, 1970, 14, 40f, 16f, 53f, 53f, false),
        new("Glass condo", OntarioStyle.GlassCondo, BuildingKind.Apartment, 2016, 28, 30f, 24f, 92f, 92f, false),
    };

    [Showcase("Terrain", "Ontario building")]
    private static IEnumerable<(string, Func<Node3D>)> Buildings() =>
        Samples.Select(s => (s.Name, (Func<Node3D>)(() => Build(s))));

    /// <summary>
    /// The tile a sample stands on: the building moved along x, a metre at a time, until the catalogue picks the style the
    /// sample shows (a cottage's brick or siding is the building's own hash), and how far it was moved.
    /// </summary>
    private static BuildingTile Tile(Sample s, out float shift)
    {
        BuildingTile tile = null!;
        for (shift = 0f; shift < 64f; shift += 1f)
        {
            tile = new BuildingTile
            {
                Id = new TileId(0, 0),
                Profile = RulesProfileId.Ontario,
                Buildings = new List<Building>
                {
                    new() { Kind = s.Kind, YearBuilt = s.Year, Floors = s.Floors, MinY = 0f, MaxY = s.Ridge, Triangles = Solid(shift, s.W, s.D, s.Eave, s.Ridge, s.Hip) },
                },
            };
            if (BuildingMeshBuilder.OntarioStyleOf(tile.Buildings[0], 0) == s.Want) return tile;
        }
        GD.PushWarning($"[ontario] the catalogue never picks {s.Want} for \"{s.Name}\"");
        shift = 0f;
        return tile;
    }

    private static Node3D Build(Sample s)
    {
        var tile = Tile(s, out float shift);
        // the front door on the south wall, off its middle on a wide front so a garage fits beside it
        float x = s.W > 14f && s.Kind == BuildingKind.House ? -s.W / 2 + 2.2f : 0f;
        bool raised = s.Kind == BuildingKind.House && s.Year < 1946;
        var door = new DoorSpot(0, new Vector3(shift + x, raised ? 0.34f : 0f, s.D / 2 + 0.03f), new Vector3(0, 0, 1), 1.0f, 2.1f)
        {
            Kind = s.Kind, Steps = raised ? 2 : 0, Rise = raised ? 0.17f : 0f,
        };
        var node = new Node3D();
        var material = StyleKit.Material(MaterialRole.Building);
        FogUniforms.Apply(material);
        node.AddChild(new MeshInstance3D
        {
            Mesh = ChunkNode.ToArrayMesh(BuildingMeshBuilder.Build(tile, new[] { door }, StyleKit.Detail)!, material),
            Position = new Vector3(-shift, 0f, 0f),
        });
        return node;
    }

    /// <summary>
    /// A box of w x d (x east, z south) to its eave, under a gable (ridge along x) or a hip roof, or flat when the ridge is
    /// the eave; wound clockwise seen from outside (Godot's front face), as the castle samples are.
    /// </summary>
    private static float[] Solid(float cx, float w, float d, float eave, float ridge, bool hip)
    {
        float x0 = cx - w / 2, x1 = cx + w / 2, z0 = -d / 2, z1 = d / 2, h = hip ? Math.Min(d / 2, w / 2 - 0.5f) : 0f;
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 e) => t.AddRange(new[] { a.X, a.Y, a.Z, e.X, e.Y, e.Z, b.X, b.Y, b.Z });
        void Quad(Vector3 a, Vector3 b, Vector3 e, Vector3 f) { Tri(a, b, e); Tri(a, e, f); }
        Quad(new(x0, 0, z1), new(x1, 0, z1), new(x1, eave, z1), new(x0, eave, z1)); // south
        Quad(new(x1, 0, z0), new(x0, 0, z0), new(x0, eave, z0), new(x1, eave, z0)); // north
        Quad(new(x0, 0, z0), new(x0, 0, z1), new(x0, eave, z1), new(x0, eave, z0)); // west
        Quad(new(x1, 0, z1), new(x1, 0, z0), new(x1, eave, z0), new(x1, eave, z1)); // east
        if (ridge <= eave + 0.01f)
        {
            Quad(new(x0, eave, z1), new(x1, eave, z1), new(x1, eave, z0), new(x0, eave, z0));
            return t.ToArray();
        }
        // the ends: hipped faces, or gable triangles in the walls' planes
        Tri(new(x0, eave, z0), new(x0, eave, z1), new(x0 + h, ridge, 0));
        Tri(new(x1, eave, z1), new(x1, eave, z0), new(x1 - h, ridge, 0));
        Quad(new(x0, eave, z1), new(x1, eave, z1), new(x1 - h, ridge, 0), new(x0 + h, ridge, 0));
        Quad(new(x1, eave, z0), new(x0, eave, z0), new(x0 + h, ridge, 0), new(x1 - h, ridge, 0));
        return t.ToArray();
    }
}
