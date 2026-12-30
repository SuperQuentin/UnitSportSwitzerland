using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// Where one who travels to a cable car or a gondola arrives (#1226, #3383): in front of the way in, looking at it. This part is pure, from the
/// station's plan, for the data stage too, which says which of the places is free (<c>RopewayInfo.Land0</c>).
/// </summary>
public static partial class LiftLanding
{
    /// <summary>So far before the door, or behind the end of the queue, and so far to a side of that, m.</summary>
    public const float Before = 2f, Aside = 3f;

    /// <summary>
    /// The places to land at in the order they are tried, each looking at the way in: straight before it, nearer first, then to the sides, then further out, then round about. Their
    /// order is what the data's numbers mean: add new ones at the end. Empty at a station without a hall and without a queue.
    /// </summary>
    public static IReadOnlyList<LiftSpot> Places(LiftStationPlan plan)
    {
        if (WayIn(plan) is not { } way) return [];
        var places = new List<LiftSpot>();
        void Add(float before, float aside)
        {
            float length = MathF.Sqrt(before * before + aside * aside);
            // (looking back at the way in from there)
            places.Add(way.Moved(way.FaceRight * before + way.FaceUp * aside, way.FaceUp * before - way.FaceRight * aside) with
            {
                FaceRight = -(way.FaceRight * before + way.FaceUp * aside) / length, FaceUp = -(way.FaceUp * before - way.FaceRight * aside) / length,
            });
        }
        foreach (float before in new[] { Before, 4f, 6f }) Add(before, 0);
        foreach (float before in new[] { Before, 4f, 6f })
        {
            Add(before, Aside);
            Add(before, -Aside);
        }
        // beyond a ramp or a flight of steps
        foreach (float before in new[] { 8f, 10f, 12f, 15f, 18f, 22f, 26f, 30f, 35f, 40f })
        {
            Add(before, 0);
            Add(before, Aside);
            Add(before, -Aside);
        }
        // further off only where all that is taken
        foreach (float before in new[] { Before, 5f, 8f })
            foreach (float aside in new[] { 6f, 9f })
            {
                Add(before, aside);
                Add(before, -aside);
            }
        // and round about, for a station in the middle of a large building
        foreach (float far in new[] { 12f, 18f, 24f, 32f, 40f })
            foreach (var (before, aside) in new[] { (1f, 0f), (0.7f, 0.7f), (0.7f, -0.7f), (0f, 1f), (0f, -1f), (-0.7f, 0.7f), (-0.7f, -0.7f), (-1f, 0f) }) Add(before * far, aside * far);
        return places;
    }

    /// <summary>
    /// Where the travel sign may stand for one who lands there, in the order they are tried (it is turned to them, <see cref="Stop.SignWay"/>): a step nearer to the way in and
    /// beside the way, then beside and behind them. All within the reach of its board (<c>TravelNetwork.SignReachM</c>). New ones at the end here too.
    /// </summary>
    public static IReadOnlyList<LiftSpot> Signs(LiftSpot landing)
    {
        var signs = new List<LiftSpot>();
        foreach (var (ahead, aside) in new[] { (1f, 2.5f), (0f, 2.5f), (1f, 3.5f), (0f, 3.5f), (-1.5f, 2.5f), (1f, 5f), (-1f, 5f), (-3f, 2f), (-4f, 3.5f), (0f, 1.2f), (-2f, 1f), (0f, 6.5f), (-6f, 1.5f), (1f, 7.5f) })
            foreach (float side in new[] { aside, -aside })
                signs.Add(landing.Moved(landing.FaceRight * ahead + landing.FaceUp * side, landing.FaceUp * ahead - landing.FaceRight * side) with { FaceRight = -landing.FaceRight, FaceUp = -landing.FaceUp });
        return signs;
    }

    /// <summary>The way in, facing out: the hall's first door, or the end of the queue.</summary>
    public static LiftSpot? WayIn(LiftStationPlan plan)
    {
        if (plan.Hall is { Doors.Count: > 0 } hall) return hall.Doors[0].Sill;
        return plan.Queue is { } queue && queue.Back(queue.Length) is var end ? end with { FaceRight = -end.FaceRight, FaceUp = -end.FaceUp } : null;
    }
}
