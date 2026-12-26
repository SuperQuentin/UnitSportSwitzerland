using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Every building is drawn whole by one occlusion cell, the one under its plan's centre (#2839), and
/// its full mesh and its stand-in ask the same lookup.
/// </summary>
public class BuildingCellOwnersTests
{
    private const int Cells = 8;
    private const float Tile = 1000f;

    /// <summary>A box building: floor, flat roof and four walls, as a tile's triangle soup.</summary>
    private static Building Box(float x0, float z0, float x1, float z1, float h = 10f)
    {
        var t = new List<float>();
        void Tri(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz) =>
            t.AddRange(new[] { ax, ay, az, bx, by, bz, cx, cy, cz });
        void Quad(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, float dx, float dy, float dz)
        {
            Tri(ax, ay, az, bx, by, bz, cx, cy, cz);
            Tri(ax, ay, az, cx, cy, cz, dx, dy, dz);
        }
        Quad(x0, h, z0, x1, h, z0, x1, h, z1, x0, h, z1);
        Quad(x0, 0, z0, x0, 0, z1, x1, 0, z1, x1, 0, z0);
        Quad(x0, 0, z0, x1, 0, z0, x1, h, z0, x0, h, z0);
        Quad(x1, 0, z0, x1, 0, z1, x1, h, z1, x1, h, z0);
        Quad(x1, 0, z1, x0, 0, z1, x0, h, z1, x1, h, z1);
        Quad(x0, 0, z1, x0, 0, z0, x0, h, z0, x0, h, z1);
        return new Building { Triangles = t.ToArray(), MaxY = h };
    }

    private static BuildingCellOwners Owners(params Building[] b) =>
        new(new BuildingTile { Buildings = b.ToList() }, Cells, Tile);

    /// <summary>The cells a building's own triangles are sent to.</summary>
    private static HashSet<int> CellsOf(BuildingCellOwners owners, Building b)
    {
        var cells = new HashSet<int>();
        var t = b.Triangles;
        for (int i = 0; i + 8 < t.Length; i += 9)
            cells.Add(owners.CellFor((t[i] + t[i + 3] + t[i + 6]) / 3f, (t[i + 2] + t[i + 5] + t[i + 8]) / 3f));
        return cells;
    }

    [Fact]
    public void ABuildingAcrossACellLineIsInOneCellTheOneUnderItsCentre()
    {
        // 115..145 m east: across the 125 m line, its centre (130) east of it
        var tower = Box(115, 40, 145, 60);
        var owners = Owners(tower);
        Assert.Equal(new HashSet<int> { 0 * Cells + 1 }, CellsOf(owners, tower));
        Assert.Equal(1, owners.CellOfBuilding(0));
    }

    [Fact]
    public void TwoHousesSharingAWallAcrossACellLineKeepTheirOwnCells()
    {
        var west = Box(105, 10, 125, 30);
        var east = Box(125, 10, 150, 30);
        var owners = Owners(west, east);
        Assert.Equal(0, owners.CellFor(115, 20));
        Assert.Equal(1, owners.CellFor(140, 20));
        // the smaller house keeps the shared wall: it is whole in its cell, the other's roof and outer walls in its own
        Assert.Equal(new HashSet<int> { 0 }, CellsOf(owners, west));
        Assert.Equal(new HashSet<int> { 0, 1 }, CellsOf(owners, east));
        Assert.Equal(0, owners.CellFor(125, 20));
    }

    [Fact]
    public void APorchGoesWithItsBuildingAndAStrayTriangleKeepsItsOwnCell()
    {
        var owners = Owners(Box(115, 40, 145, 60));
        // a porch 3 m off the west wall, which is west of the 125 m line
        Assert.Equal(1, owners.CellFor(112, 50));
        // nothing within the reach: the triangle's own cell
        Assert.Equal(0, owners.CellFor(100, 50));
        Assert.Equal(Cells * Cells - 1, owners.CellFor(990, 990));
    }

    [Fact]
    public void APointOutsideTheTileIsClampedToAnEdgeCell()
    {
        var owners = Owners(Box(990, 990, 1010, 1010));
        Assert.Equal(Cells * Cells - 1, owners.CellOfBuilding(0));
        Assert.Equal(Cells * Cells - 1, owners.CellFor(1005, 1005));
    }

    /// <summary>A building that is only its flat roof, made of these plan rectangles (an L from two): its plan box
    /// is all of them, its roof only where they are.</summary>
    private static Building Roof(params (float X0, float Z0, float X1, float Z1)[] parts)
    {
        var t = new List<float>();
        foreach (var (x0, z0, x1, z1) in parts)
            t.AddRange(new[] { x0, 10f, z0, x1, 10f, z0, x1, 10f, z1, x0, 10f, z0, x1, 10f, z1, x0, 10f, z1 });
        return new Building { Triangles = t.ToArray(), MaxY = 10f };
    }

    [Fact]
    public void APointInTwoOverlappingBoxesGoesToTheRoofOverItWhateverTheBuildingsOrder()
    {
        // a large L (box 60..180 x 0..120, centre in cell 0) whose arm's roof is over (150, 15), and a small L
        // (box 140..170 x 10..40, centre in cell 1) whose box holds the point but whose roof does not
        var large = Roof((60, 0, 180, 20), (60, 20, 80, 120));
        var small = Roof((140, 30, 170, 40), (160, 10, 170, 30));
        foreach (var owners in new[] { Owners(large, small), Owners(small, large) })
        {
            Assert.Equal(2, owners.HoldersAt(150, 15));
            Assert.Equal(0, owners.CellFor(150, 15));
            Assert.Equal(owners.CellForRoofAlways(150, 15), owners.CellFor(150, 15));
        }
    }

    [Fact]
    public void APointInOneBoxUnderNoRoofOfItStillGoesToThatBuilding()
    {
        // (100, 60) is inside the L's plan box but under neither arm: the roof test would fail, and with one
        // box holding it the answer is that building either way
        var owners = Owners(Roof((60, 0, 180, 20), (60, 20, 80, 120)));
        Assert.Equal(1, owners.HoldersAt(100, 60));
        Assert.False(owners.RoofCovers(0, 100, 60));
        Assert.Equal(0, owners.OwnerAt(100, 60));
        Assert.Equal(owners.OwnerAtRoofAlways(100, 60), owners.OwnerAt(100, 60));
    }
}
