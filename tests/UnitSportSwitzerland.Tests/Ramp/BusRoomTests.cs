using System;
using Godot;
using UnitSport.Airports.Ramp;
using Xunit;

namespace UnitSport.Tests.Ramp;

/// <summary>The drawn passengers of an apron bus make room for the players (#3010).</summary>
public class BusRoomTests
{
    private const float Half = 1.12f;

    [Fact]
    public void NobodyStandsInAPlayerNorInTheWall()
    {
        for (float x = -Half; x <= Half; x += 0.07f)
            for (float px = -1.06f; px <= 1.06f; px += 0.053f)
                for (float py = -0.7f; py <= 0.7f; py += 0.07f)
                {
                    var player = new Vector2(px, py);
                    var at = BusRoom.Stand(new Vector2(x, 0), [player], Half);
                    LazyAssert.True(at.DistanceTo(player) > BusRoom.Apart - 0.001f && MathF.Abs(at.X) < Half + 0.001f, $"spot {x:0.00}, player {player}: {at}");
                    LazyAssert.True(at.DistanceTo(new Vector2(x, 0)) < 2 * BusRoom.Apart + 0.01f, $"spot {x:0.00}, player {player}: far off at {at}");
                }
    }

    [Fact]
    public void WithRoomTheyStayWhereTheyAre()
    {
        var spot = new Vector2(0.5f, 2);
        Assert.Equal(spot, BusRoom.Stand(spot, [], Half));
        Assert.Equal(spot, BusRoom.Stand(spot, [new Vector2(0.5f, 2.6f)], Half));
        Assert.Equal(spot, BusRoom.Walk(spot, Vector2.Up, [new Vector2(1.1f, 2)]));
    }

    [Fact]
    public void WhoWalksGoesRoundWithoutAJump()
    {
        foreach (float side in new[] { -0.4f, -0.1f, 0.02f, 0.3f })
        {
            var player = new Vector2(side, 5);
            Vector2? was = null;
            for (float gone = 0; gone < 10; gone += 0.02f)
            {
                var at = BusRoom.Walk(new Vector2(0, gone), new Vector2(0, 1), [player]);
                LazyAssert.True(at.DistanceTo(player) > BusRoom.Apart - 0.001f, $"{side}: in the player at {gone:0.00}");
                Assert.Equal(gone, at.Y, 3);
                if (was is { } w && MathF.Abs(gone - 5) < BusRoom.Apart - 0.05f) LazyAssert.True(at.DistanceTo(w) < 0.08f, $"{side}: a jump of {at.DistanceTo(w):0.00} m at {gone:0.00}");
                was = at;
            }
        }
    }
}
