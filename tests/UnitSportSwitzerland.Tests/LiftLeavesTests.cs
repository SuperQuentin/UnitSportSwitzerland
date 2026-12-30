using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The data's own solid of an open station goes from the leaf (#3383), and with it what a building's outline gives: its doors.</summary>
public class LiftLeavesTests
{
    [Fact]
    public void AStationsSolidGoesWithItsPlanAndItsNeighbourStays()
    {
        var lift = KnownLifts.All.First(l => l.Closed0 != true && l.Down0 == null && l.Down1 == null);
        const double alt = 1500;
        var end = GlobalPos.FromLv95(lift.E0, lift.N0, alt).ToEcef();
        var key = CubeKey.FromEcef(end, 14);
        var at = key.Anchor.ToLocal(end);
        // the station, 12 m wide, and a building of the same size 60 m off, both in the register
        var leaf = new CubeLeafContent
        {
            Key = key, Buildings = new BuildingTile { Id = default, Buildings = [Box((float)at.X, (float)at.Z, 1), Box((float)at.X + 60, (float)at.Z, 2)] },
        };
        Assert.All(leaf.Buildings.Buildings, b => Assert.NotNull(PlanBox.Of(b)));

        LiftLeaves.Dress(leaf);

        var left = leaf.Buildings.Buildings;
        Assert.Equal(2, left.Count);   // its place in the list stays: doors and interiors are kept by it
        Assert.Empty(left[0].Triangles);
        Assert.Null(PlanBox.Of(left[0]));   // no plan box, so no footprint and no door (BuildingFootprint.Compute)
        Assert.NotNull(PlanBox.Of(left[1]));
    }

    private static Building Box(float x, float z, uint egid)
    {
        const float r = 6, h = 5;
        Vector2[] c = [new(x - r, z - r), new(x + r, z - r), new(x + r, z + r), new(x - r, z + r)];
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 d) { foreach (var p in new[] { a, b, d }) t.AddRange([p.X, p.Y, p.Z]); }
        Vector3 P(int i, float y) => new(c[i % 4].X, y, c[i % 4].Y);
        for (int i = 0; i < 4; i++)
        {
            Tri(P(i, 0), P(i + 1, 0), P(i + 1, h));
            Tri(P(i, 0), P(i + 1, h), P(i, h));
        }
        Tri(P(0, h), P(1, h), P(2, h));
        Tri(P(0, h), P(2, h), P(3, h));
        return new Building { Kind = BuildingKind.Civic, Egid = egid, MinY = 0, MaxY = h, Triangles = [.. t] };
    }
}
