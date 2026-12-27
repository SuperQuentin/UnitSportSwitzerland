using System;
using Godot;
using UnitSport.Player;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>
/// A seated bus rider stays on its seat over a long ride (#2235): the place it publishes in the bus's frame, from which every
/// other peer draws it, does not walk off the seat however far the bus drives, as it did carried frame by frame.
/// </summary>
public class DeckCarryTests
{
    private readonly ITestOutputHelper _out;
    public DeckCarryTests(ITestOutputHelper output) => _out = output;

    // a seat of an articulated bus's rear half, in its section's frame (hip less the feet's drop)
    private static readonly Vector3 Seat = new(-0.55f, 0.42f, 2.3f);

    /// <summary>A bus's section frame along a 1.3 km drive through bends, starting hundreds of metres from the world's origin, at 60 fps.</summary>
    private static Transform3D Frame(int step)
    {
        double t = step / 60.0;
        double s = 10.0 * t; // 10 m/s
        double yaw = 0.6 * Math.Sin(s / 150.0);
        // the position integrated in doubles, as the server's dead reckoning gives it; the node holds it in floats
        double x = 420 + s * 0.8 + 90 * Math.Sin(s / 300.0), z = -310 - s * 0.6 + 40 * Math.Cos(s / 200.0);
        var basis = new Basis(Vector3.Up, (float)yaw).Orthonormalized();
        return new Transform3D(basis, new Vector3((float)x, 0.3f + 0.05f * (float)Math.Sin(s / 50.0), (float)z));
    }

    private static float Ride(Vector3? pinned)
    {
        const int steps = 130 * 60; // 1.3 km
        var first = Frame(0);
        var world = first * Seat;
        Transform3D? from = null;
        float worst = 0f;
        for (int k = 0; k < steps; k++)
        {
            var now = Frame(k);
            (world, var local) = DeckCarry.Place(from, now, world, pinned);
            from = now;
            worst = Mathf.Max(worst, local.DistanceTo(Seat));
        }
        return worst;
    }

    [Fact]
    public void A_seated_rider_publishes_its_seat_over_a_long_ride()
    {
        float worst = Ride(Seat);
        _out.WriteLine($"pinned: worst {worst:F5} m");
        Assert.True(worst < 0.001f, $"the seated rider's place walked {worst:F4} m off the seat");
    }

    [Fact]
    public void Carried_frame_by_frame_the_place_walks_off()
    {
        // why a seated rider is pinned: the walker's carry keeps each frame's rounding
        float worst = Ride(null);
        _out.WriteLine($"carried: worst {worst:F5} m");
        Assert.True(worst > 0.01f, $"carried frame by frame it stayed within {worst:F4} m (the pin may no longer be needed)");
    }
}
