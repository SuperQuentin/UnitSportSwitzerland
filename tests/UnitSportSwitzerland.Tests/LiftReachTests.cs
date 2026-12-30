using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// On foot at every real cabin lift (#3383): from outside to where one steps into or out of each cabin and back, round what a body meets
/// (<see cref="LiftPart.Solid"/>), as wide as a player is and with the steps one takes.
/// </summary>
public class LiftReachTests
{
    /// <summary>Half the room a player needs (0.7 m free), the highest step a capsule of 0.32 m climbs on 66° of floor (0.19 m; the strip counts 0.2 here and is 0.17), and the grid it is looked for on, m.</summary>
    private const float Body = 0.35f, StepUp = 0.21f, Cell = 0.1f, Around = 6f;

    /// <summary>
    /// Known, to be put right: the only way in crosses the track nearer to the door (the control cabin or the wall shuts the way behind
    /// the cabins), so nobody gets in while a cabin stands there; and two control cabins with a post before their door.
    /// </summary>
    private static readonly HashSet<string> Known =
    [
        "cable_car top 2674715 1181722", "cable_car top 2671246 1194091", "cable_car top 2714239 1140934", "cable_car top 2723154 1124073",
        "cable_car top 2693935 1112414", "cable_car top 2616181 1149015", "cable_car top 2607932 1170285", "cable_car bottom 2607931 1170290",
    ];

    /// <summary>Never over the carriers' strip, where a cabin may stand.</summary>
    [Fact]
    public void A_player_gets_to_every_cabin_and_away()
    {
        var wrong = new List<string>();
        var known = new HashSet<string>();
        int ends = 0;
        foreach (var l in KnownLifts.All.Where(l => l.Type is "gondola" or "cable_car" or "mixed_lift"))
        {
            float g0 = l.Ground0 ?? 1000, g1 = l.Ground1 ?? 1100;
            var line = new RopewayLine(RopewayKind.Gondola, [l.E0, l.E1], [l.N0, l.N1], [g0 + 6, g1 + 6]);
            line.Apply(l);
            foreach (bool top in new[] { false, true })
            {
                ends++;
                var bad = Shut(LiftStationPlan.Of(line, top));
                if (bad.Count == 0) continue;
                string at = $"{l.Type} {(top ? "top" : "bottom")} {(top ? l.E1 : l.E0):0} {(top ? l.N1 : l.N0):0}";
                if (Known.Contains(at)) known.Add(at);
                else wrong.Add($"{l.Name ?? "(no name)"} {at} {(line.Hall(top) != null ? "hall" : "open")}: {string.Join("; ", bad)}");
            }
        }
        Assert.True(ends > 800);
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {ends} ends:\n{string.Join("\n", wrong)}");
        // (one put right goes from the list)
        Assert.True(known.Count == Known.Count, $"reached now: {string.Join(", ", Known.Except(known))}");
    }

    private static readonly (int, int)[] Ways = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>The places of a station nobody gets to from outside.</summary>
    private static List<string> Shut(LiftStationPlan plan)
    {
        float Ground(float r, float u) => 0;
        var parts = LiftStationParts.Build(plan, Ground, covered: plan.Hall != null);
        var walks = plan.Walks(Ground);
        var area = (plan.Hall?.Area ?? plan.Bounds).Over(plan.Booth.Area);
        if (plan.Queue is { } queue) area = area.Over(queue.Area);
        if (plan.Hall is { } h) foreach (var d in h.Doors) area = area.Over(LiftHall.Way(d));
        area = area.Grown(Around);
        int w = (int)(area.Width / Cell) + 1, n = (int)(area.Depth / Cell) + 1;
        var floor = new float[w, n];
        var shut = new bool[w, n];
        var strips = plan.Hall?.Strips(plan) ?? (plan.Lane is { } lane ? [lane] : []);
        for (int i = 0; i < w; i++)
            for (int k = 0; k < n; k++)
            {
                float r = area.Right0 + i * Cell, u = area.Up0 + k * Cell;
                floor[i, k] = plan.Height(walks, new LiftSpot(r, u, 0, 0, 1), Ground);
                // (a platform between two tracks is in the strip's rectangle, not in the strip)
                bool island = plan.Hall == null && plan.Line.Shuttle && plan.Line.Island && plan.Bounds.Contains(r, u);
                if (island) floor[i, k] = plan.Floor;
                shut[i, k] = !island && strips.Exists(s => s.Contains(r, u));
            }
        foreach (var p in parts)
        {
            if (!p.Solid || p.Box.Size.X > 60) continue;
            float y0 = p.Box.Position.Y, y1 = p.Box.End.Y, r0 = p.Box.Position.X, r1 = p.Box.End.X, u0 = -p.Box.End.Z, u1 = -p.Box.Position.Z;
            for (int i = Math.Max(0, (int)((r0 - Body - area.Right0) / Cell)); i < w && area.Right0 + i * Cell <= r1 + Body; i++)
                for (int k = Math.Max(0, (int)((u0 - Body - area.Up0) / Cell)); k < n && area.Up0 + k * Cell <= u1 + Body; k++)
                {
                    float r = area.Right0 + i * Cell, u = area.Up0 + k * Cell, dr = Math.Max(0, Math.Max(r0 - r, r - r1)), du = Math.Max(0, Math.Max(u0 - u, u - u1));
                    if (dr * dr + du * du < Body * Body - 1e-4f && y1 > floor[i, k] + StepUp && y0 < floor[i, k] + 1.75f) shut[i, k] = true;
                }
        }
        // not in through the carriers' opening: the wall on the line's side is shut but for a door in it
        if (plan.Hall is { } house)
            for (int i = 0; i < w; i++)
                for (int k = 0; k < n; k++)
                {
                    float r = area.Right0 + i * Cell, u = area.Up0 + k * Cell, face = plan.Top ? house.Area.Up0 : house.Area.Up1;
                    if (Math.Abs(u - face) < 0.3f && r > house.Area.Right0 && r < house.Area.Right1
                        && !house.Doors.Any(d => d.Sill.FaceUp == -plan.Past && Math.Abs(r - d.Sill.Right) < d.Width / 2)) shut[i, k] = true;
                }
        // from all round it: on flat ground that is one place
        var seen = new bool[w, n];
        var open = new Queue<(int, int)>();
        void See(int i, int k)
        {
            if (seen[i, k] || shut[i, k]) return;
            seen[i, k] = true;
            open.Enqueue((i, k));
        }
        See(0, 0);
        while (open.TryDequeue(out var c))
            foreach (var (di, dk) in Ways)
            {
                int i = c.Item1 + di, k = c.Item2 + dk;
                if (i >= 0 && k >= 0 && i < w && k < n && Math.Abs(floor[i, k] - floor[c.Item1, c.Item2]) <= StepUp) See(i, k);
            }
        bool Reached(LiftSpot s)
        {
            // (the stand itself may be a hand nearer to the cabin than a body's middle)
            int i0 = (int)MathF.Round((s.Right - area.Right0) / Cell), k0 = (int)MathF.Round((s.Up - area.Up0) / Cell);
            for (int i = i0 - 1; i <= i0 + 1; i++)
                for (int k = k0 - 1; k <= k0 + 1; k++)
                    if (i >= 0 && k >= 0 && i < w && k < n && seen[i, k]) return true;
            return false;
        }
        var bad = new List<string>();
        foreach (var b in plan.Loading) if (!Reached(b.Stand)) bad.Add($"on, track {(b.SecondTrack ? 1 : 0)} at {b.Stand.Right:0.0}, {b.Stand.Up:0.0}");
        foreach (var b in plan.Unloading) if (!plan.Loading.Contains(b) && !Reached(b.Stand)) bad.Add($"off at {b.Stand.Right:0.0}, {b.Stand.Up:0.0}");
        if (plan.Hall is { } hall) foreach (var d in hall.Doors) if (!Reached(d.Sill)) bad.Add($"door at {d.Sill.Right:0.0}, {d.Sill.Up:0.0}, {d.Width:0.0} m wide");
        if (!Reached(plan.Booth.Door)) bad.Add("control cabin's door");
        return bad;
    }
}
