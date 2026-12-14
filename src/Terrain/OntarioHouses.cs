using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// How an Ontario building is dressed (#2226, P6b of #2183; docs/notes/terrain/ontario-houses.md). The value rides in
/// the wall colour's alpha as <c>value / 16</c> (<see cref="Alpha"/>): the building shader reads it for the facade
/// (brick or siding, sash or casement windows, a shopfront, a cornice, ribbon windows, a curtain wall) and never draws
/// shutters on it. 0 is no dress: alpha 1, the Swiss facade exactly as before.
/// </summary>
public enum OntarioStyle : byte
{
    None = 0,
    /// <summary>Old North: 2-2½ storeys of red brick, sash windows, a deep porch on columns, dormers on a pitched roof.</summary>
    BrickVictorian = 1,
    /// <summary>Old East Village: a 1½-storey worker cottage in buff "London yellow" brick, a front porch.</summary>
    BuffCottage = 2,
    /// <summary>The same cottage in clapboard siding.</summary>
    SidingCottage = 3,
    /// <summary>A narrow 2-storey red-brick gable-front, a porch.</summary>
    BrickGableFront = 4,
    /// <summary>The postwar east end: a small hipped bungalow in siding, a picture window.</summary>
    PostwarBungalow = 5,
    /// <summary>The 1970s suburb: a brick ranch bungalow or 1½-storey with an attached double garage facing the street.</summary>
    RanchBungalow = 6,
    /// <summary>A buff-brick corner store: a shopfront below, a flat above.</summary>
    CornerStore = 7,
    /// <summary>Downtown: a 3-4-storey Victorian brick commercial row, shopfronts, tall sash windows, a cornice.</summary>
    CommercialRow = 8,
    /// <summary>A 1960s-80s office slab: ribbon windows between concrete spandrels.</summary>
    OfficeSlab = 9,
    /// <summary>A glass tower: a curtain wall of mullions and spandrel glass.</summary>
    GlassTower = 10,
    /// <summary>A strip mall: storefronts all along, a sign band over them.</summary>
    StripMall = 11,
    /// <summary>A big-box store: a blank wall, a sign band, a glazed entrance.</summary>
    BigBox = 12,
    /// <summary>A low brick block (flats, a school, a church hall): brick, sash windows.</summary>
    BrickBlock = 13,
    /// <summary>A house since 1990: siding and brick, casement windows, an attached garage.</summary>
    ModernHouse = 14,
    /// <summary>A 1960s-70s apartment tower: concrete, punched windows, balcony bands.</summary>
    ApartmentTower = 15,
}

/// <summary>
/// Ontario's house catalogue (<see cref="HouseCatalogue.Ontario"/>, the rules profile's <c>Houses</c> column): a style per
/// building from its use, size, storeys, roof and year (<see cref="Pick"/>), and that style's wall and roof colours.
/// Plain maths, no Godot nodes: the mesh builder asks it, the tests too.
/// </summary>
public static class OntarioHouses
{
    /// <summary>The facts a style is picked by: the building's own record, its plan box's size and whether its roof is pitched.</summary>
    public readonly record struct Facts(BuildingKind Kind, ushort Year, int Floors, float FootprintM2, float Height, bool Pitched, uint Seed);

    /// <summary>The wall colour's alpha that carries a style to the shader (<see cref="OntarioStyle.None"/>: 1, nothing).</summary>
    public static float Alpha(OntarioStyle style) => style == OntarioStyle.None ? 1f : (int)style / 16f;

    /// <summary>The style an Ontario building is drawn in.</summary>
    public static OntarioStyle Pick(Facts f)
    {
        float r = Hash(f.Seed, 1);
        int floors = Math.Max(1, f.Floors);
        switch (f.Kind)
        {
            case BuildingKind.House:
                if (f.Year == 0)
                    // no year (a footprint the build had no lot round): read it off its size alone
                    return f.FootprintM2 < 95 ? (r < 0.5f ? OntarioStyle.SidingCottage : OntarioStyle.BuffCottage)
                        : floors >= 2 && f.FootprintM2 >= 110 ? OntarioStyle.BrickVictorian : OntarioStyle.PostwarBungalow;
                if (f.Year < 1946)
                {
                    // the Victorian and interwar city: the size and storeys pick the type
                    if (floors >= 2 && f.FootprintM2 >= 105) return OntarioStyle.BrickVictorian;
                    if (floors >= 2) return OntarioStyle.BrickGableFront;
                    return r < 0.55f ? OntarioStyle.BuffCottage : OntarioStyle.SidingCottage;
                }
                if (f.Year < 1966) return OntarioStyle.PostwarBungalow;
                if (f.Year < 1990) return OntarioStyle.RanchBungalow;
                return OntarioStyle.ModernHouse;
            case BuildingKind.Apartment:
                return floors > 6 ? OntarioStyle.ApartmentTower : OntarioStyle.BrickBlock;
            case BuildingKind.Commercial:
                if (floors <= 2 && f.FootprintM2 >= 4000) return OntarioStyle.BigBox;
                if (floors <= 2 && f.FootprintM2 >= 600) return OntarioStyle.StripMall;
                if (floors >= 8) return f.Year >= 1990 || (f.Year == 0 && r < 0.4f) ? OntarioStyle.GlassTower : OntarioStyle.OfficeSlab;
                if (floors >= 5) return OntarioStyle.OfficeSlab;
                if (floors <= 2 && f.FootprintM2 < 220) return OntarioStyle.CornerStore;
                return OntarioStyle.CommercialRow;
            case BuildingKind.Civic or BuildingKind.Sacral or BuildingKind.Other:
                return floors >= 8 ? OntarioStyle.OfficeSlab : OntarioStyle.BrickBlock;
            default:
                // works, barns, sheds, garages and sites keep their plain dress: no windows to restyle
                return OntarioStyle.None;
        }
    }

    /// <summary>Whether the style's front door gets a porch on columns.</summary>
    public static bool HasPorch(OntarioStyle s) => s is OntarioStyle.BrickVictorian or OntarioStyle.BuffCottage
        or OntarioStyle.SidingCottage or OntarioStyle.BrickGableFront;

    /// <summary>Whether a pitched roof of this style carries a gabled dormer over the front.</summary>
    public static bool HasDormer(OntarioStyle s) => s is OntarioStyle.BrickVictorian or OntarioStyle.BuffCottage
        or OntarioStyle.SidingCottage;

    /// <summary>Whether the style has an attached double garage on its front.</summary>
    public static bool HasGarage(OntarioStyle s) => s is OntarioStyle.RanchBungalow or OntarioStyle.ModernHouse;

    // sRGB, as BuildingMeshBuilder's own wall and roof colours are given
    private static readonly Color[] RedBrick = { new(0.60f, 0.28f, 0.21f), new(0.54f, 0.25f, 0.20f), new(0.65f, 0.34f, 0.25f) };
    private static readonly Color[] BuffBrick = { new(0.86f, 0.76f, 0.53f), new(0.81f, 0.71f, 0.50f), new(0.88f, 0.80f, 0.60f) };
    private static readonly Color[] Siding =
    {
        new(0.91f, 0.91f, 0.88f), new(0.78f, 0.80f, 0.80f), new(0.66f, 0.74f, 0.80f), new(0.85f, 0.80f, 0.68f),
        new(0.68f, 0.73f, 0.62f), new(0.90f, 0.85f, 0.63f), new(0.55f, 0.62f, 0.68f),
    };
    private static readonly Color[] RanchBrick = { new(0.62f, 0.40f, 0.31f), new(0.73f, 0.60f, 0.47f), new(0.52f, 0.35f, 0.27f), new(0.70f, 0.50f, 0.40f) };
    private static readonly Color[] Shingles = { new(0.24f, 0.24f, 0.25f), new(0.36f, 0.36f, 0.36f), new(0.33f, 0.27f, 0.23f), new(0.19f, 0.19f, 0.20f), new(0.42f, 0.38f, 0.33f) };

    /// <summary>The style's wall colour, sRGB (a building's pick among its palette by its seed).</summary>
    public static Color Wall(OntarioStyle s, uint seed)
    {
        float r = Hash(seed, 2);
        Color Of(Color[] palette) => palette[(int)(r * palette.Length) % palette.Length];
        return s switch
        {
            OntarioStyle.BrickVictorian or OntarioStyle.BrickGableFront => Of(RedBrick),
            OntarioStyle.CommercialRow => r < 0.25f ? Of(BuffBrick) : Of(RedBrick),
            OntarioStyle.BuffCottage or OntarioStyle.CornerStore => Of(BuffBrick),
            OntarioStyle.SidingCottage or OntarioStyle.PostwarBungalow => Of(Siding),
            OntarioStyle.RanchBungalow => Of(RanchBrick),
            OntarioStyle.ModernHouse => r < 0.5f ? Of(Siding) : Of(RanchBrick),
            OntarioStyle.BrickBlock => r < 0.7f ? Of(RedBrick) : Of(BuffBrick),
            OntarioStyle.OfficeSlab or OntarioStyle.ApartmentTower => new Color(0.76f, 0.74f, 0.69f), // precast concrete
            OntarioStyle.GlassTower => new Color(0.34f, 0.46f, 0.52f),
            OntarioStyle.StripMall => new Color(0.83f, 0.77f, 0.65f), // stucco over block
            OntarioStyle.BigBox => new Color(0.80f, 0.78f, 0.73f),
            _ => new Color(0.75f, 0.73f, 0.69f),
        };
    }

    /// <summary>The style's roof colour, sRGB: asphalt shingles on a pitched roof, a grey membrane on a flat one.</summary>
    public static Color Roof(OntarioStyle s, bool pitched, uint seed) => pitched
        ? Shingles[(int)(Hash(seed, 3) * Shingles.Length) % Shingles.Length]
        : s == OntarioStyle.GlassTower ? new Color(0.40f, 0.42f, 0.44f) : new Color(0.52f, 0.52f, 0.51f);

    /// <summary>A building's seed from its place in its tile: the same building, the same pick, on every machine.</summary>
    public static uint Seed(int index, float x, float z) =>
        (uint)index * 2654435761u ^ (uint)(int)MathF.Floor(x * 4f) * 40503u ^ (uint)(int)MathF.Floor(z * 4f) * 9973u;

    /// <summary>0..1 from a seed and a salt.</summary>
    public static float Hash(uint seed, uint salt)
    {
        uint h = seed * 747796405u + salt * 2891336453u;
        h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u;
        h = (h >> 22) ^ h;
        return (h & 0xFFFFFF) / 16777216f;
    }
}
