using System;
using System.Collections.Generic;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The buildings a leaf's canopy keeps off (#2696, tools/TerrainPreprocessor/LeafNeighbourBuildings.cs): a building held by
/// the next leaf (a leaf owns one by its centre) covers this leaf's ground in this leaf's anchor frame. London's downtown
/// block at Dundas and Clarence: held by F4/L14/2782_1947, its 9-storey tower's surface-model peak in 2782_1948.
/// </summary>
public class LeafNeighbourBuildingsTests
{
    private static readonly CubeKey Leaf = new(4, 14, 2782, 1948), Next = new(4, 14, 2782, 1947);

    /// <summary>A flat-roofed box in <paramref name="key"/>'s anchor frame, centred over an ECEF point, half-width h metres.</summary>
    private static Building Box(CubeKey key, EcefPos at, float h, float height = 30f)
    {
        var (cx, cy, cz) = key.Anchor.ToLocal(at);
        float x0 = (float)cx - h, x1 = (float)cx + h, z0 = (float)cz - h, z1 = (float)cz + h, y = (float)cy + height;
        return new Building
        {
            Kind = BuildingKind.Commercial, Floors = 9, MinY = (float)cy, MaxY = y,
            Triangles = [x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z0, x1, y, z1, x0, y, z1],
        };
    }

    [Fact]
    public void ABuildingHeldNextDoorCoversThisLeafsGround()
    {
        // the tower stands on this leaf's ground; the block it belongs to (and so the building record) is held next door
        var p = Leaf.Anchor.ToEcef(0, 0, 0);
        var tower = Box(Next, p, 15f);
        var tiles = new Dictionary<CubeKey, BuildingTile> { [Next] = new BuildingTile { Buildings = [tower] } };

        var round = LeafNeighbourBuildings.Around(Leaf, k => tiles.GetValueOrDefault(k));

        Assert.NotNull(round);
        var b = Assert.Single(round!.Buildings);
        Assert.True(b.Covers(0f, 0f), "the tower held by the next leaf covers this leaf's ground under it");
        Assert.True(b.Covers(12f, -12f));
        Assert.False(b.Covers(20f, 0f), "15 m half-width: 20 m east is off it");
        Assert.InRange(b.MaxY - b.MinY, 29.9f, 30.1f);
        Assert.Equal(9, b.Floors);
    }

    [Fact]
    public void TheLeafsOwnBuildingsPassAsTheyAre()
    {
        var own = Box(Leaf, Leaf.Anchor.ToEcef(50, 0, -50), 5f);
        var tiles = new Dictionary<CubeKey, BuildingTile> { [Leaf] = new BuildingTile { Buildings = [own] } };

        var round = LeafNeighbourBuildings.Around(Leaf, k => tiles.GetValueOrDefault(k));

        Assert.Same(own, Assert.Single(round!.Buildings));
    }

    [Fact]
    public void NoBuildingsRoundIsNull() =>
        Assert.Null(LeafNeighbourBuildings.Around(Leaf, _ => null));

    [Fact]
    public void EveryNeighbourIsRead()
    {
        var read = new HashSet<CubeKey>();
        LeafNeighbourBuildings.Around(Leaf, k => { read.Add(k); return null; });
        Assert.Equal(9, read.Count);
        Assert.Contains(Leaf, read);
        foreach (var n in Leaf.Neighbours()) Assert.Contains(n, read);
    }
}
