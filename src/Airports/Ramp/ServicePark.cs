using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>Where the airport's own vehicles wait (#2818): rows on a quiet piece of apron, off the taxi lines, driven into from behind and out of ahead.</summary>
public static class ServicePark
{
    /// <summary>Up to <paramref name="want"/> places, the nearest to a point that a vehicle gets to and away from.</summary>
    /// <param name="headings">How the rows may stand, as headings to try.</param>
    /// <param name="taken">What waits or stops elsewhere.</param>
    /// <param name="work">Where they have to get to and come back from.</param>
    public static List<RampPose> Rows(ServiceRoads roads, RampSize size, Vector2 near, IEnumerable<float> headings, int want, IReadOnlyList<RampBox> taken, RampPose work, ServiceReach reach = ServiceReach.Apron)
    {
        const float step = 6, ahead = 14, behind = 18;
        var park = new List<RampPose>();
        var spots = new List<(int Far, Vector2 At)>();
        for (int y = -130; y <= 130; y++)
            for (int x = -130; x <= 130; x++)
                if (roads.Quiet(near + new Vector2(x, y) * step)) spots.Add((x * x + y * y, near + new Vector2(x, y) * step));
        spots.Sort((a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.At.X != b.At.X ? a.At.X.CompareTo(b.At.X) : a.At.Y.CompareTo(b.At.Y));
        var turns = headings.SelectMany(h => new[] { h, h + MathF.PI / 2, h + MathF.PI, h - MathF.PI / 2 }).Select(RampPose.Wrap).Distinct().ToList();
        float pitch = size.WidthMost + (size.WidthMost > 4 ? 2.2f : 1.4f);
        RampBox Stands(in RampPose p) => new(p, size.Rear, size.Front, size.WidthMost);
        RampBox Needs(in RampPose p) => new(p, size.Rear + behind, size.Front + ahead, size.WidthMost);
        bool Good(in RampPose p)
        {
            var (it, room) = (Stands(p), Needs(p));
            if (!roads.Quiet(p.At) || !roads.Quiet(p.Move(size.Front).At) || !roads.Paved(p.Move(size.Front + ahead).At) || !roads.Paved(p.Move(-size.Rear - behind).At) || roads.Hits(room, size.Height, 0.5f) != null) return false;
            foreach (var o in park) if (Needs(o).Touches(it, 0.5f) || room.Touches(Stands(o), 0.5f)) return false;
            foreach (var o in taken) if (o.Touches(room, 1)) return false;
            return true;
        }
        // a pocket nobody gets into is asked once: the next try is further off
        var shut = new List<Vector2>();
        for (int row = Math.Min(want, 6); row > 0; row /= 2)
            foreach (var (_, at) in spots)
            {
                if (park.Count >= want || shut.Count > 12) return park;
                if (shut.Exists(o => o.DistanceSquaredTo(at) < 40 * 40)) continue;
                bool lost = false;
                foreach (float h in turns)
                {
                    var first = new RampPose(at, h);
                    bool good = true;
                    for (int i = 0; i < row && good; i++) good = Good(first.Move(0, i * pitch));
                    if (!good) continue;
                    // each of them, for what stands beside a row may shut in its end
                    var reached = Enumerable.Range(0, row).Select(i => first.Move(0, i * pitch)).Where(p => roads.Way(size, p, work, 6, 8, reach) != null && roads.Way(size, work, p, 6, 14, reach) != null).ToList();
                    if (reached.Count == 0) { lost = true; continue; }
                    park.AddRange(reached.Take(want - park.Count));
                    lost = false;
                    break;
                }
                if (lost) shut.Add(at);
            }
        return park;
    }
}
