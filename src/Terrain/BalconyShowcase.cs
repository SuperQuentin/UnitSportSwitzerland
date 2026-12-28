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
    private readonly record struct Sample(string Name, Balconies.BalconyKind Want, TileId Tile, float Ground,
        BuildingKind Kind, ushort Year, byte Floors, float W, float D, float Eave, float Ridge, bool RidgeAlongZ);

    private static readonly TileId Zurich = new(2683, 1248), Grindelwald = new(2645, 1163), Ernen = new(2653, 1138), Maggia = new(2690, 1130);

    private static readonly Sample[] Samples =
    {
        new("Old town house, French balconies", Balconies.BalconyKind.French, Zurich, 410f, BuildingKind.Apartment, 1885, 4, 13f, 11f, 12.5f, 17f, false),
        new("Old house, flower boxes", Balconies.BalconyKind.Sill, Zurich, 410f, BuildingKind.House, 1905, 3, 10f, 9f, 9f, 13f, false),
        new("1930s block, small slabs", Balconies.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 1934, 4, 20f, 11f, 12f, 16f, false),
        new("1950s block, slabs with bars", Balconies.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 1956, 4, 24f, 11f, 12f, 16f, false),
        new("1960s block, balcony bands", Balconies.BalconyKind.Band, Zurich, 410f, BuildingKind.Apartment, 1966, 6, 32f, 12f, 17.5f, 17.5f, false),
        new("1970s block, loggias", Balconies.BalconyKind.Loggia, Zurich, 410f, BuildingKind.Apartment, 1974, 7, 30f, 13f, 20f, 20f, false),
        new("1990s block, slabs", Balconies.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 1994, 4, 22f, 12f, 12f, 15.5f, false),
        new("New block, glass railings", Balconies.BalconyKind.Slab, Zurich, 410f, BuildingKind.Apartment, 2016, 5, 26f, 14f, 15f, 15f, false),
        new("1970s house", Balconies.BalconyKind.Slab, Zurich, 410f, BuildingKind.House, 1976, 2, 12f, 10f, 6.2f, 9f, false),
        new("Bernese Oberland chalet", Balconies.BalconyKind.Chalet, Grindelwald, 1050f, BuildingKind.House, 1910, 3, 11f, 13f, 8.5f, 12.5f, true),
        new("Chalet block of flats", Balconies.BalconyKind.Chalet, Grindelwald, 1050f, BuildingKind.Apartment, 1985, 4, 16f, 14f, 11f, 15.5f, true),
        new("Valais chalet, stone roof", Balconies.BalconyKind.Chalet, Ernen, 1200f, BuildingKind.House, 1780, 3, 9f, 10f, 8f, 11f, true),
        new("Ticino stone house", Balconies.BalconyKind.French, Maggia, 650f, BuildingKind.House, 0, 3, 8f, 9f, 8f, 10.5f, true),
        new("Ticino stone house, flower boxes", Balconies.BalconyKind.Sill, Maggia, 650f, BuildingKind.House, 0, 2, 9f, 8f, 6f, 8.5f, false),
    };

    [Showcase("Terrain", "Balcony")]
    private static IEnumerable<(string, Func<Node3D>)> AllSamples() =>
        Samples.Select(s => (s.Name, (Func<Node3D>)(() => Build(s))));

    /// <summary>
    /// A mountain village's farm buildings (#2283): a Valais granary on its posts and stone mushrooms, a Valais and a Bernese barn
    /// (boards over a stone stable), a Ticino rustico. Each built as the game builds it, its look from its canton and altitude.
    /// </summary>
    [Showcase("Terrain", "Mountain village")]
    private static IEnumerable<(string, Func<Node3D>)> FarmBuildings()
    {
        yield return ("Valais granary (Mazot), stone roof", () => Farm(Ernen, 1200f, 5f, 5.6f, 4.6f, 6.6f, true));
        yield return ("Valais granary (Stadel), long", () => Farm(Ernen, 1200f, 7f, 5.5f, 5.2f, 7.4f, false));
        yield return ("Valais barn and stable", () => Farm(Ernen, 1200f, 12f, 9f, 7f, 10f, true));
        yield return ("Bernese barn", () => Farm(Grindelwald, 1050f, 14f, 11f, 6.5f, 10f, false));
        yield return ("Ticino rustico", () => Farm(Maggia, 650f, 6f, 7f, 5f, 7f, true));
    }

    /// <summary>
    /// The lowland barns (#2531, S27): a Vaud and a Geneva barn (grey-weathered boards over a stone stable), an Emmental barn
    /// under its great hipped-low roof, a Mittelland barn, each with its wagon door and the stone ramp up to it, and a
    /// Plateau village's old remise filed as a garage, read as a barn.
    /// </summary>
    [Showcase("Terrain", "Lowland barn")]
    private static IEnumerable<(string, Func<Node3D>)> LowlandBarns()
    {
        yield return ("Vaud barn (Coinsins)", () => Farm(Coinsins, 470f, 18f, 13f, 6f, 11.5f, false, door: true));
        yield return ("Geneva barn (Gy)", () => Farm(Gy, 470f, 22f, 12f, 6.5f, 11f, false, door: true));
        yield return ("Emmental barn (Trub)", () => Farm(Trub, 760f, 20f, 16f, 5f, 12.5f, true, door: true));
        yield return ("Mittelland shed", () => Farm(Trub, 760f, 9f, 6f, 3.2f, 5.5f, false, door: false));
        yield return ("Old remise filed as a garage", () => Farm(Coinsins, 470f, 8f, 6f, 4.2f, 6.4f, false, door: true, BuildingKind.Garage, 1850));
    }

    private static readonly TileId Gy = new(2508, 1122), Coinsins = new(2507, 1142), Trub = new(2633, 1199);

    private static Node3D Farm(TileId tileId, float ground, float w, float d, float eave, float ridge, bool alongZ,
        bool door = false, BuildingKind kind = BuildingKind.Agricultural, ushort year = 0)
    {
        var tile = new BuildingTile
        {
            Id = tileId,
            Buildings = new List<Building>
            {
                new()
                {
                    // a cadastre record's EGID: TownBlocks reads only those (#2672)
                    Kind = kind, Egid = 1, YearBuilt = year, Floors = 0, MinY = ground, MaxY = ground + ridge,
                    Triangles = Solid(0f, ground, w, d, eave, ridge, alongZ),
                },
            },
        };
        // as the game loads it: a village's barn filed as a garage is read as a barn (#2531)
        TownBlocks.Apply(tile);
        kind = tile.Buildings[0].Kind;
        // the wagon door on the south front (the viewer's side), as ComputeDoors hangs a barn's main door
        var doors = door
            ? new[]
            {
                new DoorSpot(0, new Vector3(0f, ground, d / 2 + 0.03f), new Vector3(0, 0, 1), 3.6f, 3.6f)
                    { Kind = kind, Hang = DoorBudget.HangFor(kind), Vehicle = DoorBudget.VehicleFor(kind) },
            }
            : Array.Empty<DoorSpot>();
        var material = StyleKit.Material(MaterialRole.Building);
        FogUniforms.Apply(material);
        var node = new Node3D();
        node.AddChild(new MeshInstance3D
        {
            Mesh = ChunkNode.ToArrayMesh(BuildingMeshBuilder.Build(tile, doors, StyleKit.Detail)!, material),
            Position = new Vector3(0f, -ground, 0f),
        });
        return node;
    }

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
    internal static float[] Solid(float cx, float y0, float w, float d, float eave, float ridge, bool alongZ)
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
