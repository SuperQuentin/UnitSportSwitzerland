using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Large buildings' looks by use and size (#2970), on records of Zurich and Geneva; ordinary houses keep theirs.</summary>
public class LargeBuildingsTests
{
    [Theory]
    [InlineData(BuildingKind.Commercial, 1964, 7, 40, 28537, 28537, LargeLook.Offices)]       // beside the A51
    [InlineData(BuildingKind.Commercial, 2010, 9, 31, 14130, 14130, LargeLook.GlassOffices)]
    [InlineData(BuildingKind.Commercial, 2014, 1, 24, 12202, 12202, LargeLook.Hall)]
    [InlineData(BuildingKind.Other, 2001, 0, 22, 17589, 17589, LargeLook.Hall)]
    [InlineData(BuildingKind.Commercial, 1966, 1, 74, 9000, 9000, LargeLook.Offices)]        // Le Lignon's slab filed as a 1-storey shop (#3071)
    [InlineData(BuildingKind.Commercial, 2005, 2, 40, 5000, 5000, LargeLook.GlassOffices)]   // 11 storeys by its height
    [InlineData(BuildingKind.Commercial, 2010, 1, 25, 12000, 12000, LargeLook.Hall)]         // a tall hall stays one up to 25 m
    [InlineData(BuildingKind.Other, 1970, 0, 45, 3000, 3000, LargeLook.Hall)]                // no storeys on record: a silo or works
    [InlineData(BuildingKind.Other, 2006, 1, 29, 8600, 8600, LargeLook.Hall)]                // a plant's one tall storey stays a hall
    [InlineData(BuildingKind.Commercial, 1890, 5, 20, 1500, 1500, LargeLook.None)]            // a grand hotel's stone front
    [InlineData(BuildingKind.Commercial, 1980, 5, 20, 1500, 200, LargeLook.None)]             // a pitched roof
    [InlineData(BuildingKind.Commercial, 1980, 4, 14, 600, 600, LargeLook.None)]              // a shop in a village
    [InlineData(BuildingKind.Apartment, 1970, 9, 27, 5000, 5000, LargeLook.None)]             // flats are flats
    [InlineData(BuildingKind.House, 1970, 2, 8, 1200, 1200, LargeLook.None)]
    [InlineData(BuildingKind.Civic, 1970, 4, 16, 3000, 3000, LargeLook.None)]                 // a school
    public void ByUseAndSize(BuildingKind kind, int year, int floors, float height, float plan, float flat, LargeLook want) =>
        Assert.Equal(want, LargeBuildings.Of(kind, year, floors, height, plan, flat));

    [Theory]
    [InlineData(BuildingKind.Commercial, 2000, true)]
    [InlineData(BuildingKind.Apartment, 400, true)]
    [InlineData(BuildingKind.Apartment, 60, false)]    // a dormer or a terrace
    [InlineData(BuildingKind.House, 400, false)]
    [InlineData(BuildingKind.Industrial, 9000, false)] // grey already
    public void LargeFlatRoofsAreGravel(BuildingKind kind, float flat, bool want) => Assert.Equal(want, LargeBuildings.Gravel(kind, flat));

    [Fact]
    public void An_estate_wins_over_the_shop_record_that_names_it()
    {
        // Le Lignon's snake under its 1-storey shop record (EGID 2043167, 74 m): an estate by its address section is flats,
        // near and far, so neither a hall's blank walls nor #3071's office ribbons cover #2783's bands
        var lignon = new Building { Kind = BuildingKind.Commercial, Floors = 1, YearBuilt = 1968, MinY = 0f, MaxY = 74f, Estate = EstateRule.Form.Slab, Triangles = [] };
        Assert.Equal(BuildingKind.Apartment, LargeBuildings.DressedAs(lignon, lignon.Kind, estates: true, rendered: false));
        Assert.Equal(LargeLook.None, LargeBuildings.Of(LargeBuildings.DressedAs(lignon, lignon.Kind, true, false), 1968, 1, 74, 9000, 9000));
        // a leaf without addresses (no estate): the record's shop, offices by its height
        lignon.Estate = EstateRule.Form.None;
        Assert.Equal(LargeLook.Offices, LargeBuildings.Of(LargeBuildings.DressedAs(lignon, lignon.Kind, true, false), 1968, 1, 74, 9000, 9000));
        // a works TownWorks renders is a shop; one it does not keeps its kind
        var works = new Building { Kind = BuildingKind.Other, Triangles = [] };
        Assert.Equal(BuildingKind.Commercial, LargeBuildings.DressedAs(works, works.Kind, true, rendered: true));
        Assert.Equal(BuildingKind.Other, LargeBuildings.DressedAs(works, works.Kind, true, rendered: false));
    }
}
