using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

public enum LargeLook : byte { None = 0, Offices, GlassOffices, Hall }

/// <summary>
/// Large buildings by use and size (#2970; docs/notes/terrain/large-buildings.md): an airport's or a business park's offices are no
/// block of flats, a hall has no rows of flats' windows, and no large flat roof is laid with tiles. Plain maths; the mesh builder asks it.
/// </summary>
public static class LargeBuildings
{
    /// <summary>A building is large from this plan area, square metres; its roof flat from this share of it.</summary>
    public const float Area = 1000f, Flat = 0.8f;
    /// <summary>A flat roof is gravel from this area, square metres: a house's dormer or terrace keeps the roof's colour.</summary>
    public const float GravelArea = 250f;
    /// <summary>Storeys higher than this are a hall's, metres; and offices without a register entry are at least so high.</summary>
    private const float HallStorey = 6f, OfficeHeight = 12f;
    /// <summary>
    /// A shop's or an office's 1- or 2-storey record is a hall only up to this height, metres (#3071): taller, the record and the solid
    /// disagree (Le Lignon's 74 m slab filed as a 1-storey shop), so its storeys are counted from the height, a usable 78 % of it at
    /// 2.9 m a storey, as <c>BuildingMeshBuilder.Storeys</c> counts them. An unnamed use (works, a plant, a silo, a hangar) keeps the hall
    /// however tall.
    /// </summary>
    public const float HallMaxHeight = 25f;
    /// <summary>Before this year a shop or an office was built with single windows in a wall.</summary>
    private const int RibbonsFrom = 1950;

    /// <summary>
    /// The kind a building is dressed by here, near and far alike: a housing estate (#2675, by the register's entrances on the solid)
    /// is flats whatever its naming record says, so Le Lignon's snake under a 1-storey shop record keeps #2783's bands and never
    /// gets a hall's walls or an office's ribbons (#3071); a works or town block <see cref="TownWorks"/> renders is the shop it
    /// stands in for (#3036); every other keeps its kind.
    /// </summary>
    public static BuildingKind DressedAs(Building b, BuildingKind kind, bool estates, bool rendered) =>
        estates && b.Estate != EstateRule.Form.None ? BuildingKind.Apartment
        : rendered && kind is BuildingKind.Industrial or BuildingKind.Other ? BuildingKind.Commercial : kind;

    /// <summary>How a building of the register's shops, offices and unnamed uses is dressed; None for every other.</summary>
    /// <param name="plan">Its roof seen from above, square metres, and the flat part of it.</param>
    public static LargeLook Of(BuildingKind kind, int year, int floors, float height, float plan, float flat)
    {
        if (kind is not (BuildingKind.Commercial or BuildingKind.Other) || plan < Area || flat < Flat * plan) return LargeLook.None;
        if (year is > 0 and < RibbonsFrom) return LargeLook.None;
        if (kind == BuildingKind.Commercial && floors is 1 or 2 && height > HallMaxHeight) floors = StoreysOf(height);
        if (floors is 1 or 2) return height / floors > HallStorey ? LargeLook.Hall : LargeLook.None;
        if (floors == 0 && kind == BuildingKind.Other) return LargeLook.Hall;
        if (floors == 0 && height < OfficeHeight) return LargeLook.None;
        return floors >= 8 && year >= 2000 ? LargeLook.GlassOffices : LargeLook.Offices;
    }

    /// <summary>The storeys a wall of <paramref name="height"/> metres holds: a usable 78 % of it at 2.9 m a storey.</summary>
    public static int StoreysOf(float height) => System.Math.Max(1, (int)System.MathF.Round(0.78f * height / 2.9f));

    /// <summary>Whether the flat faces of a roof are gravel: the kinds whose roof is tiled when nothing else is known, large enough.</summary>
    public static bool Gravel(BuildingKind kind, float flat) =>
        flat >= GravelArea && kind is (BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Other);
}
