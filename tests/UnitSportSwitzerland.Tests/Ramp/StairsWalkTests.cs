using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Avatar;
using Xunit;

namespace UnitSport.Tests.Ramp;

/// <summary>The way up an aircraft's stairs, and that nobody gets into them from the side (#3183).</summary>
public class StairsWalkTests
{
    private const float Radius = 0.32f, Tall = 1.8f, Cell = 0.05f;

    /// <summary>Whether somebody standing on the ground there touches a solid box.</summary>
    private static bool Hits(DeckBox[] boxes, float x, float z)
    {
        foreach (var b in boxes)
            for (float y = Radius; y <= Tall - Radius + 0.001f; y += 0.1f)
            {
                var p = b.Basis.Inverse() * (new Vector3(x, y, z) - b.Centre);
                var near = p.Clamp(-b.Size / 2, b.Size / 2);
                if (p.DistanceTo(near) < Radius - 0.02f) return true;
            }
        return false;
    }

    /// <summary>From outside, on the ground, there is no way in under the flight or the platform's cab, however high they are.</summary>
    [Theory]
    [InlineData(2.4f)]
    [InlineData(3.4f)]
    [InlineData(5.6f)]
    public void NobodyWalksIntoTheStairsFromTheGround(float high)
    {
        var boxes = AirstairsMeshBuilder.Deck(high, atDoor: true).Boxes;
        int w = (int)(3 / Cell), l = (int)(8 / Cell);
        var been = new HashSet<(int, int)> { (w, l) };
        var next = new Queue<(int X, int Z)>(been);
        while (next.TryDequeue(out var at))
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var to = (X: at.X + dx, Z: at.Z + dz);
                if (Math.Abs(to.X) > w || Math.Abs(to.Z) > l || been.Contains(to) || Hits(boxes, to.X * Cell, to.Z * Cell)) continue;
                been.Add(to);
                next.Enqueue(to);
            }
        // the truck: from the cab's front to where the bed ends behind, between its sides
        var inside = been.Where(c => Math.Abs(c.Item1 * Cell) < AirstairsLayout.HalfWidth && c.Item2 * Cell > -AirstairsLayout.Bumper && c.Item2 * Cell < -AirstairsLayout.ChassisRear).ToList();
        Assert.True(inside.Count == 0, $"{inside.Count} places inside, one at {inside.FirstOrDefault().Item1 * Cell:F2}, {inside.FirstOrDefault().Item2 * Cell:F2}");
        // round it one walks, under the aircraft's door too: that is where who missed the foot ended
        Assert.Contains((0, (int)MathF.Round(-5.4f / Cell)), been);
    }

    /// <summary>A walker who slides along the truck, and climbs only from the foot.</summary>
    private static (bool Up, Vector3 At) Walk(Vector3 at, float high, Func<Vector3, Vector3> goal)
    {
        const float foot = -AirstairsLayout.FootZ, side = AirstairsLayout.HalfWidth + Radius, front = -AirstairsLayout.Bumper - 0.1f - Radius;
        bool on = false;
        for (int k = 0; k < 4000; k++)
        {
            var way = (goal(at) - at) with { Y = 0 };
            if (way.Length() < 0.02f) return (false, at);
            var to = at + way.Normalized() * 0.03f;
            if (!on && at.Z >= foot && to.Z < foot && MathF.Abs(to.X) < 0.4f) on = true;
            if (on)
            {
                if (to.Z > foot) on = false;
                else { to.X = Math.Clamp(to.X, -0.4f, 0.4f); to.Y = AirstairsLayout.FloorAt(high, -to.Z); }
            }
            else
            {
                bool In(Vector3 p) => MathF.Abs(p.X) < side && p.Z > front && p.Z < foot;
                if (In(to)) to = !In(at with { X = to.X }) ? at with { X = to.X } : !In(at with { Z = to.Z }) ? at with { Z = to.Z } : at;
                to.Y = 0;
            }
            if (on && to.Z < -AirstairsLayout.LipZ - 0.5f) return (true, to);
            at = to;
        }
        return (false, at);
    }

    [Theory]
    [InlineData(2.4f)]
    [InlineData(5.6f)]
    public void FromEverywhereRoundThemOneGetsUp(float high)
    {
        for (float x = -4; x <= 4; x += 0.25f)
            for (float z = -7; z <= 9; z += 0.25f)
            {
                if (MathF.Abs(x) < 1.5f && z > -3.9f && z < 4.75f) continue;
                var (up, at) = Walk(new Vector3(x, 0, z), high, StairsWalk.Goal);
                Assert.True(up, $"from {x}, {z}: ended at {at}");
            }
    }

    /// <summary>The place the check's second rider was seen at, 1.5 m off the line: straight for the door it ends under the aircraft.</summary>
    [Fact]
    public void StraightForTheDoorOnePushedAsideEndsUnderTheAircraft()
    {
        var pushed = new Vector3(1.47f, 0, 3.2f);
        var (up, at) = Walk(pushed, 3.33f, p => new Vector3(0, 0, MathF.Max(-AirstairsLayout.LipZ - 1.2f, p.Z - 1.2f)));
        Assert.False(up);
        Assert.True(at.Z < -AirstairsLayout.LipZ && at.Y == 0, $"{at}");
        Assert.True(Walk(pushed, 3.33f, StairsWalk.Goal).Up);
    }
}
