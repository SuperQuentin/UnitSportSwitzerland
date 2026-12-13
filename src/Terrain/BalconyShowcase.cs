using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Balconies and regional facades (#2255) in the model viewer: a building of each era's balconies on a Zurich tile, and a
/// Bernese chalet, a Valais chalet and a Ticino stone house on their own valleys' tiles (the canton and the altitude pick
/// the look), through the game's own builder and building material. Their sunny side faces +z (south).
/// </summary>
public static class BalconyShowcase
{
    /// <summary>One sample: the kind it wants, its tile and altitude, use, year, storeys, plan, eave and ridge, the ridge's way.</summary>
    private readonly record struct Sample(string Name, BuildingMeshBuilder.BalconyKind Want, TileId Tile, float Ground,
        BuildingKind Kind, ushort Year, byte Floors, float W, float D, float Eave, float Ridge, bool RidgeAlongZ);

    private static readonly TileId Zurich = new(2683, 1248), Grindelwald = new(2645, 1163), Ernen = new(2653, 1138), Maggia = new(2690, 1130);

    private static readonly Sample[] Samples =
    {
        new("Old town house, French balconies", BuildingMeshBuilder.BalconyKind.French, Zurich, 410f, BuildingKind.Apartment, 1885, 4, 13f, 11f, 12.5f, 17f, false),
        new("Old house, flower boxes", BuildingMeshBuilder.BalconyKind.Sill, Zurich, 410f, BuildingKind.House, 1905, 3, 10f, 9f, 9f, 13f, false),
        new("1930s block, small slabs", BuildingMeshBuilder.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 1934, 4, 20f, 11f, 12f, 16f, false),
        new("1950s block, slabs with bars", BuildingMeshBuilder.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 1956, 4, 24f, 11f, 12f, 16f, false),
        new("1960s block, balcony bands", BuildingMeshBuilder.BalconyKind.Band, Zurich, 410f, BuildingKind.Apartment, 1966, 6, 32f, 12f, 17.5f, 17.5f, false),
        new("1970s block, loggias", BuildingMeshBuilder.BalconyKind.Loggia, Zurich, 410f, BuildingKind.Apartment, 1974, 7, 30f, 13f, 20f, 20f, false),
        new("1990s block, slabs", BuildingMeshBuilder.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 1994, 4, 22f, 12f, 12f, 15.5f, false),
        new("New block, glass railings", BuildingMeshBuilder.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 2016, 5, 26f, 14f, 15f, 15f, false),
        new("1970s house", BuildingMeshBuilder.BalconyKind.Slab, Zurich, 410f, BuildingKind.House, 1976, 2, 12f, 10f, 6.2f, 9f, false),
        new("Bernese Oberland chalet", BuildingMeshBuilder.BalconyKind.Chalet, Grindelwald, 1050f, BuildingKind.House, 1910, 3, 11f, 13f, 8.5f, 12.5f, true),
        new("Chalet block of flats", BuildingMeshBuilder.BalconyKind.Chalet, Grindelwald, 1050f, BuildingKind.Apartment, 1985, 4, 16f, 14f, 11f, 15.5f, true),
        new("Valais chalet, stone roof", BuildingMeshBuilder.BalconyKind.Chalet, Ernen, 1200f, BuildingKind.House, 1780, 3, 9f, 10f, 8f, 11f, true),
        new("Ticino stone house", BuildingMeshBuilder.BalconyKind.French, Maggia, 650f, BuildingKind.House, 0, 3, 8f, 9f, 8f, 10.5f, true),
        new("Ticino stone house, flower boxes", BuildingMeshBuilder.BalconyKind.Sill, Maggia, 650f, BuildingKind.House, 0, 2, 9f, 8f, 6f, 8.5f, false),
    };

    [Showcase("Terrain", "Balcony")]
    private static IEnumerable<(string, Func<Node3D>)> Balconies() =>
        Samples.Select(s => (s.Name, (Func<Node3D>)(() => Build(s))));

    /// <summary>The tile a sample stands on: moved along x a metre at a time until its style is the kind the sample shows.</summary>
    private static BuildingTile Tile(Sample s, out float shift)
    {
        BuildingTile tile = null!;
        for (shift = 0f; shift < 96f; shift += 1f)
        {
            tile = new BuildingTile
            {
                Id = s.Tile,
                Buildings = new List<Building>
                {
                    new()
                    {
                        Kind = s.Kind, YearBuilt = s.Year, Floors = s.Floors, MinY = s.Ground, MaxY = s.Ground + s.Ridge,
                        Triangles = Solid(shift, s.Ground, s.W, s.D, s.Eave, s.Ridge, s.RidgeAlongZ),
                    },
                },
            };
            if (BuildingMeshBuilder.DressOf(tile, 0).Style.Kind == s.Want) return tile;
        }
        GD.PushWarning($"[balconies] no balcony style {s.Want} for \"{s.Name}\"");
        shift = 0f;
        return tile;
    }

    private static Node3D Build(Sample s)
    {
        var tile = Tile(s, out float shift);
        // the front door on the north side (the street), so the sunny south front has its balconies
        var door = new DoorSpot(0, new Vector3(shift, s.Ground, -s.D / 2 - 0.03f), new Vector3(0, 0, -1), 1.0f, 2.1f) { Kind = s.Kind };
        var node = new Node3D();
        var material = StyleKit.Material(MaterialRole.Building);
        FogUniforms.Apply(material);
        node.AddChild(new MeshInstance3D
        {
            Mesh = ChunkNode.ToArrayMesh(BuildingMeshBuilder.Build(tile, new[] { door }, StyleKit.Detail)!, material),
            Position = new Vector3(-shift, -s.Ground, 0f),
        });
        return node;
    }

    /// <summary>
    /// A box of w x d (x east, z south) from <paramref name="y0"/> to its eave, under a gable whose ridge runs along x (or
    /// along z: the gable faces south, a chalet's front), or flat when the ridge is the eave; wound clockwise seen from
    /// outside (Godot's front face).
    /// </summary>
    private static float[] Solid(float cx, float y0, float w, float d, float eave, float ridge, bool alongZ)
    {
        float x0 = cx - w / 2, x1 = cx + w / 2, z0 = -d / 2, z1 = d / 2, e = y0 + eave, r = y0 + ridge;
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange(new[] { a.X, a.Y, a.Z, c.X, c.Y, c.Z, b.X, b.Y, b.Z });
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 f) { Tri(a, b, c); Tri(a, c, f); }
        Quad(new(x0, y0, z1), new(x1, y0, z1), new(x1, e, z1), new(x0, e, z1)); // south
        Quad(new(x1, y0, z0), new(x0, y0, z0), new(x0, e, z0), new(x1, e, z0)); // north
        Quad(new(x0, y0, z0), new(x0, y0, z1), new(x0, e, z1), new(x0, e, z0)); // west
        Quad(new(x1, y0, z1), new(x1, y0, z0), new(x1, e, z0), new(x1, e, z1)); // east
        if (ridge <= eave + 0.01f)
        {
            Quad(new(x0, e, z1), new(x1, e, z1), new(x1, e, z0), new(x0, e, z0));
            return t.ToArray();
        }
        if (!alongZ)
        {
            Tri(new(x0, e, z0), new(x0, e, z1), new(x0, r, 0));
            Tri(new(x1, e, z1), new(x1, e, z0), new(x1, r, 0));
            Quad(new(x0, e, z1), new(x1, e, z1), new(x1, r, 0), new(x0, r, 0));
            Quad(new(x1, e, z0), new(x0, e, z0), new(x0, r, 0), new(x1, r, 0));
        }
        else
        {
            float xc = cx;
            Tri(new(x0, e, z1), new(x1, e, z1), new(xc, r, z1)); // the south gable
            Tri(new(x1, e, z0), new(x0, e, z0), new(xc, r, z0));
            Quad(new(x0, e, z0), new(x0, e, z1), new(xc, r, z1), new(xc, r, z0));
            Quad(new(x1, e, z1), new(x1, e, z0), new(xc, r, z0), new(xc, r, z1));
        }
        return t.ToArray();
    }
}
