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

    /// <summary>A closed station's hall (R6) is placed as its plan is, and takes the ground over its floor and the map's building with it.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void AHallTakesItsBuildingAndTheGroundOverItsFloor(bool turned)
    {
        float[] walls = [-9, -14, 6, 8];
        // the lower end first or last in the data: the hall is at the bottom
        RopewayInfo Info(double e0, double n0, double e1, double n1) => new(e0, n0, e1, n1, "gondola", 0, 8, null, "");
        var lift = turned
            ? Info(2650300, 1130400, 2650000, 1130000) with { Ground0 = 1800, Ground1 = 1500, Closed1 = true, Hall1 = walls }
            : Info(2650000, 1130000, 2650300, 1130400) with { Ground0 = 1500, Ground1 = 1800, Closed0 = true, Hall0 = walls };
        var hall = Assert.Single(LiftLeaves.Of(lift));
        // the plan's own frame: a place 5 m right and 7 m up the line
        var line = new RopewayLine(RopewayKind.Gondola, [2650000, 2650300], [1130000, 1130400], [1504, 1804]);
        line.Apply(lift);
        var plan = LiftStationPlan.Of(line, false);
        Assert.Equal(new LiftRect(walls[0], walls[1], walls[2], walls[3]), plan.Hall!.Area);
        var (e, n, alt, _, _) = plan.InWorld(new LiftSpot(5, 7, 0, 0, 1));
        var key = CubeKey.FromEcef(GlobalPos.FromLv95(2650000, 1130000, 1500).ToEcef(), 14);
        var there = key.Anchor.ToLocal(GlobalPos.FromLv95(e, n, alt).ToEcef());
        var back = hall.In(key.Anchor, (float)there.X, (float)there.Y, (float)there.Z);
        Assert.Equal(5, back.Right, 0.1f);
        Assert.Equal(7, back.Up, 0.1f);
        Assert.Equal(0, back.Y, 0.1f);

        // ground 2 m over the station's everywhere
        int bits = CubeKey.LatticeBits(key.Level), side = (1 << bits) + 1;
        var tile = new CubeTile { Key = key, Bits = bits, Heights = new float[side * side], Quantum = 0.01f };
        var v = CubeGeometry.Vertices(key, bits, tile.Heights);
        for (int k = 0; k < tile.Heights.Length; k++) tile.Heights[k] = 2 - hall.In(key.Anchor, v[k * 3], v[k * 3 + 1], v[k * 3 + 2]).Y;
        var at = key.Anchor.ToLocal(GlobalPos.FromLv95(2650000, 1130000, 1500).ToEcef());
        var leaf = new CubeLeafContent
        {
            Key = key, Heights = tile, Buildings = new BuildingTile { Id = default, Buildings = [Box((float)at.X, (float)at.Z, 1), Box((float)at.X + 60, (float)at.Z, 2), Box((float)at.X + 40, (float)at.Z, 3, 38)] },
        };
        LiftLeaves.Dress(leaf, hall);

        v = CubeGeometry.Vertices(key, bits, leaf.Heights!.Heights);
        int inside = 0, far = 0;
        for (int k = 0; k < side * side; k++)
        {
            var q = hall.In(key.Anchor, v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
            if (hall.Hall.Contains(q.Right, q.Up, LiftLeaves.Flat / 1.5f)) { inside++; Assert.InRange(q.Y, -0.2f, -0.1f); Assert.True(leaf.Floored![k]); }
            else if (!hall.Hall.Contains(q.Right, q.Up, 16)) { far++; Assert.InRange(q.Y, 1.9f, 2.1f); }
        }
        Assert.True(inside > 20 && far > 1000, $"{inside} {far}");
        var left = leaf.Buildings.Buildings;
        Assert.Empty(left[0].Triangles);                 // the station's own
        Assert.Equal(10 * 9, left[1].Triangles.Length);   // its neighbour, whole (a box with no floor)
        Assert.False(left[1].Shaft);
        // a long one that reaches into it is cut along the hall's walls, and gets no door
        Assert.True(left[2].Shaft);
        var into = hall.From(key.Anchor);
        var t = left[2].Triangles;
        float area = 0;
        for (int k = 0; k < t.Length; k += 9)
        {
            Vector3 p = into * new Vector3(t[k], t[k + 1], t[k + 2]), q = into * new Vector3(t[k + 3], t[k + 4], t[k + 5]), r = into * new Vector3(t[k + 6], t[k + 7], t[k + 8]);
            area += (q - p).Cross(r - p).Length() / 2;
            foreach (var m in new[] { (p + q + r) / 3, (p + q) / 2, (q + r) / 2, (r + p) / 2 }) Assert.False(hall.Hall.Contains(m.X, m.Z, -0.01f) && m.Y < hall.All[0].Top - 0.01f, $"{m} left in the hall");
        }
        float whole = 76 * 76 + 4 * 76 * 5;
        Assert.InRange(area, whole - 15 * 22 - 200, whole - 60);
    }

    private static Building Box(float x, float z, uint egid, float r = 6)
    {
        const float h = 5;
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
