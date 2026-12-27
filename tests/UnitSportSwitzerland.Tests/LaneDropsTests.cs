using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Lane drops planned from several threads at once, as test regions built side by side in one process do (#2703).</summary>
public class LaneDropsTests
{
    private const int Threads = 8, Plans = 400, Roads = 10;

    [Fact]
    public void PlansFromSeveralThreadsMatchOneThreads()
    {
        string alone = PlanOnce();
        // each road: two Randlinien and the lane line along its transition
        Assert.Equal(3 * Roads, alone.Split('\n').Length);

        using var start = new Barrier(Threads);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var threads = Enumerable.Range(0, Threads).Select(_ => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                for (int i = 0; i < Plans; i++)
                    if (PlanOnce() is var got && got != alone) { failures.Enqueue(got); return; }
            }
            catch (Exception e) { failures.Enqueue(e.ToString()); }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Assert.Empty(failures);
    }

    /// <summary>Two-lane motorways each running on with one lane, planned; the lines laid along their transitions.</summary>
    private static string PlanOnce()
    {
        var segments = new List<RoadSegment>();
        for (int i = 0; i < Roads; i++)
        {
            float z = 100 * i;
            segments.Add(Motorway(2, 10.5f, [0, 0, z, 400, 0, z]));
            segments.Add(Motorway(1, 6.8f, [400, 0, z, 1000, 0, z]));
        }
        var lines = new List<RoadPaint>();
        var drops = LaneDrops.Plan(segments, lines, [lines], new LaneDrops.Stats());
        return string.Join('\n', lines.Select(p => string.Create(CultureInfo.InvariantCulture,
            $"{drops.IndexOf(p.Transition!)} {p.Boundary} {p.Type} {p.Dash} {p.Offset} {p.From} {p.To}")));
    }

    private static RoadSegment Motorway(int lanes, float width, float[] points) => new()
    {
        Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = width, Points = points,
        Attributes = new RoadAttributes(OneWay: 1, LanesForward: (byte)lanes),
    };
}
