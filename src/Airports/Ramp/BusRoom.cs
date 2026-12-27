using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// The drawn passengers of a bus make room for the players (#3010): they are nothing solid, and without this one looks out from inside of who stands there.
/// Each peer does it by where it sees the players, nothing is sent.
/// </summary>
public static class BusRoom
{
    /// <summary>From a player's middle to a passenger's, at least, metres: over a hand's breadth from the eye to a shoulder.</summary>
    public const float Apart = 0.55f;

    /// <summary>Where who stands at a spot of a bus stands now.</summary>
    /// <param name="who">The players, in the same plane: X across the bus, Y along it.</param>
    /// <param name="half">So far from the middle line there is room to stand.</param>
    public static Vector2 Stand(Vector2 spot, IReadOnlyList<Vector2> who, float half)
    {
        // twice: a step aside for one may be a step toward another
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < who.Count; i++)
            {
                var (w, d) = (who[i], spot - who[i]);
                float r = d.Length();
                if (r >= Apart) continue;
                spot = w + (r < 0.01f ? new Vector2(0, 1) : d / r) * Apart;
                if (MathF.Abs(spot.X) <= half) continue;
                // the wall behind: along it
                float x = Math.Clamp(spot.X, -half, half), across = x - w.X;
                spot = new Vector2(x, w.Y + (d.Y < 0 ? -1 : 1) * MathF.Sqrt(MathF.Max(0, Apart * Apart - across * across)));
            }
        return spot;
    }

    /// <summary>Where who walks along a line is now: round the players that stand in it.</summary>
    /// <param name="dir">The way they go, of length one.</param>
    public static Vector2 Walk(Vector2 here, Vector2 dir, IReadOnlyList<Vector2> who)
    {
        var right = new Vector2(dir.Y, -dir.X);
        for (int i = 0; i < who.Count; i++)
        {
            var d = here - who[i];
            float along = d.Dot(dir), side = d.Dot(right);
            if (along * along + side * side >= Apart * Apart) continue;
            here += right * ((side < 0 ? -1 : 1) * MathF.Sqrt(Apart * Apart - along * along) - side);
        }
        return here;
    }
}
