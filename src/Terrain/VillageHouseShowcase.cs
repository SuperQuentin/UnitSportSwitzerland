using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The lowland and valley villages' houses (#2529, S25) in the model viewer: a Vaud farmhouse (Gy, GE), a Bernese farmhouse
/// under its half-hipped roof (Trub, BE), a Valais valley stone house (Riddes, VS), and an old village house beside a 1970s
/// one that keeps the town facade (a Zurich village). Built through the game's own builder and building material, on a tile
/// of that canton pinned to the village class. The long walls face -z (north) and +z (south).
/// </summary>
public static class VillageHouseShowcase
{
    private readonly record struct House(BuildingKind Kind, ushort Year, byte Floors, float W, float D, float Eave, float Ridge,
        float HalfHip = 0f, float Hip = 0f);

    [Showcase("Terrain", "Village house")]
    private static IEnumerable<(string, Func<Node3D>)> Samples()
    {
        yield return ("Vaud farmhouse, 1850 (Gy, GE)", () => Village(new TileId(2510, 1120), 450f,
            new House(BuildingKind.House, 1850, 2, 30f, 14f, 7f, 13f)));
        yield return ("Bernese farmhouse, 1780 (Trub, BE)", () => Village(new TileId(2632, 1199), 760f,
            new House(BuildingKind.House, 1780, 2, 28f, 17f, 5.2f, 15f, HalfHip: 0.55f, Hip: 4f)));
        yield return ("Valais stone house, 1890 (Riddes, VS)", () => Village(new TileId(2583, 1113), 480f,
            new House(BuildingKind.House, 1890, 3, 10f, 9f, 9f, 12f)));
        yield return ("Old village house, 1880, beside a 1975 house (ZH)", () => Village(new TileId(2690, 1250), 450f,
            new House(BuildingKind.House, 1880, 2, 11f, 10f, 6.5f, 10.5f),
            new House(BuildingKind.House, 1975, 2, 11f, 10f, 6.5f, 9.5f)));
        // #2533 (S29): the Engadin house, Guarda's tile: thick render, sgraffito, deep splayed windows, a shallow roof
        yield return ("Engadin house and barn, 1650, beside an Engadin house, 1720 (Guarda, GR)", () => Village(new TileId(2807, 1184), 1650f,
            new House(BuildingKind.House, 1650, 3, 24f, 13f, 9.5f, 12.5f),
            new House(BuildingKind.House, 1720, 4, 12f, 11f, 11f, 13f)));
        yield return ("Engadin houses, 1990 and 2010 (Guarda, GR): half follow the village's rules", () => Village(new TileId(2807, 1184), 1650f,
            new House(BuildingKind.House, 1990, 2, 11f, 10f, 6.5f, 8.5f),
            new House(BuildingKind.House, 2010, 3, 12f, 10f, 9f, 11f),
            new House(BuildingKind.House, 1995, 2, 10f, 9f, 6.5f, 8.5f)));
    }

    /// <summary>The houses side by side along x, 6 m apart, each with a door on its south wall near its east end.</summary>
    private static Node3D Village(TileId id, float ground, params House[] houses)
    {
        const float middle = 500f;
        float width = -6f;
        foreach (var h in houses) width += h.W + 6f;
        var buildings = new List<Building>();
        var doors = new List<DoorSpot>();
        float x = middle - width / 2f;
        for (int i = 0; i < houses.Length; i++)
        {
            var h = houses[i];
            float cx = x + h.W / 2f;
            buildings.Add(new Building
            {
                Kind = h.Kind, YearBuilt = h.Year, Floors = h.Floors, MinY = ground, MaxY = ground + h.Ridge,
                Triangles = Solid(cx, ground, middle, h),
            });
            doors.Add(new DoorSpot(i, new Vector3(x + h.W - 3f, ground, middle + h.D / 2 + 0.03f), new Vector3(0, 0, 1), 1.1f, 2.2f) { Kind = h.Kind });
            x += h.W + 6f;
        }
        var tile = new BuildingTile { Id = id, Buildings = buildings };
        SettlementMap.Pin(tile, SettlementMap.Uniform(id, SettlementClass.Village));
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

    /// <summary>
    /// A house of w x d round (cx, zc), its ridge along x: a gable, or with <see cref="House.HalfHip"/> a half-hip (the gable
    /// wall up that share of the roof's height, then a hip <see cref="House.Hip"/> metres deep), the Bernese farmhouse's roof.
    /// Wound as <see cref="BalconyShowcase.Solid"/>.
    /// </summary>
    private static float[] Solid(float cx, float y0, float zc, House h)
    {
        float x0 = cx - h.W / 2, x1 = cx + h.W / 2, z0 = zc - h.D / 2, z1 = zc + h.D / 2, e = y0 + h.Eave, r = y0 + h.Ridge;
        float hip = h.HalfHip > 0f ? h.Hip : 0f;
        float e2 = h.HalfHip > 0f ? e + h.HalfHip * (r - e) : r;
        float w2 = h.D / 2 * (r - e2) / (r - e);
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange(new[] { a.X, a.Y, a.Z, c.X, c.Y, c.Z, b.X, b.Y, b.Z });
        void Poly(params Vector3[] p) { for (int k = 1; k + 1 < p.Length; k++) Tri(p[0], p[k], p[k + 1]); }
        Poly(new(x0, y0, z1), new(x1, y0, z1), new(x1, e, z1), new(x0, e, z1)); // south
        Poly(new(x1, y0, z0), new(x0, y0, z0), new(x0, e, z0), new(x1, e, z0)); // north
        Poly(new(x0, y0, z0), new(x0, y0, z1), new(x0, e, z1), new(x0, e, z0)); // west
        Poly(new(x1, y0, z1), new(x1, y0, z0), new(x1, e, z0), new(x1, e, z1)); // east
        if (hip <= 0f)
        {
            Tri(new(x0, e, z0), new(x0, e, z1), new(x0, r, zc));
            Tri(new(x1, e, z1), new(x1, e, z0), new(x1, r, zc));
            Poly(new(x0, e, z1), new(x1, e, z1), new(x1, r, zc), new(x0, r, zc));
            Poly(new(x1, e, z0), new(x0, e, z0), new(x0, r, zc), new(x1, r, zc));
            return t.ToArray();
        }
        // the gable walls up to the half-hip, then the hips
        Poly(new(x0, e, z0), new(x0, e, z1), new(x0, e2, zc + w2), new(x0, e2, zc - w2));
        Poly(new(x1, e, z1), new(x1, e, z0), new(x1, e2, zc - w2), new(x1, e2, zc + w2));
        Tri(new(x0, e2, zc - w2), new(x0, e2, zc + w2), new(x0 + hip, r, zc));
        Tri(new(x1, e2, zc + w2), new(x1, e2, zc - w2), new(x1 - hip, r, zc));
        Poly(new(x0, e, z1), new(x1, e, z1), new(x1, e2, zc + w2), new(x1 - hip, r, zc), new(x0 + hip, r, zc), new(x0, e2, zc + w2));
        Poly(new(x1, e, z0), new(x0, e, z0), new(x0, e2, zc - w2), new(x0 + hip, r, zc), new(x1 - hip, r, zc), new(x1, e2, zc - w2));
        return t.ToArray();
    }
}
