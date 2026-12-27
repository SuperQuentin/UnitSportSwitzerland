using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// What LargeBuildings decides, on a building's mesh (#2970; docs/notes/terrain/large-buildings.md).
public static partial class BuildingMeshBuilder
{
    /// <summary>A gravelled flat roof (sRGB).</summary>
    public static readonly Color GravelRoof = new(0.53f, 0.52f, 0.49f);

    /// <summary>A building's roof seen from above, square metres: all of it and its flat faces.</summary>
    public static (float Plan, float Flat) RoofAreas(Building b)
    {
        float plan = 0f, flat = 0f;
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            float area = 0.5f * Mathf.Abs((c.X - a.X) * (d.Z - a.Z) - (c.Z - a.Z) * (d.X - a.X));
            if (area < 0.005f || (a.Y + c.Y + d.Y) / 3f < b.MinY + 1f) continue;
            plan += area;
            if (FlatRoof(a, c, d, b.MinY)) flat += area;
        }
        return (plan, flat);
    }

    /// <summary>The facade the shader draws on it (the catalogue of <see cref="OntarioHouses"/> has both).</summary>
    private static OntarioStyle StyleOf(LargeLook look) => look switch
    {
        LargeLook.Offices => OntarioStyle.OfficeSlab,
        LargeLook.GlassOffices => OntarioStyle.GlassTower,
        _ => OntarioStyle.None,
    };
}
