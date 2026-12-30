using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>A way on foot in a station's frame (#3383, R8): straight from point to point.</summary>
public sealed class LiftFootway
{
    private readonly LiftSpot[] _at;
    private readonly float[] _along;
    public float Length => _along[^1];
    public LiftSpot First => _at[0];
    public LiftSpot Last => _at[^1];
    public IReadOnlyList<LiftSpot> Points => _at;

    public LiftFootway(IReadOnlyList<LiftSpot> points)
    {
        _at = [.. points];
        _along = new float[_at.Length];
        for (int i = 1; i < _at.Length; i++) _along[i] = _along[i - 1] + LiftPeopleWays.Apart(_at[i - 1], _at[i]);
    }

    /// <summary>The place <paramref name="d"/> m along it, facing on, <paramref name="aside"/> m to the right of it.</summary>
    public LiftSpot At(float d, float aside = 0)
    {
        int i = 1;
        while (i < _at.Length - 1 && _along[i] < d) i++;
        LiftSpot a = _at[i - 1], b = _at[i];
        float far = Math.Max(_along[i] - _along[i - 1], 1e-4f), x = Math.Clamp((d - _along[i - 1]) / far, 0, 1);
        float fr = (b.Right - a.Right) / far, fu = (b.Up - a.Up) / far;
        return new LiftSpot(a.Right + (b.Right - a.Right) * x + fu * aside, a.Up + (b.Up - a.Up) * x - fr * aside, 0, fr, fu);
    }

    /// <summary>How far along it somebody at a place is.</summary>
    public float Nearest(in LiftSpot p)
    {
        float best = 0, least = float.MaxValue;
        for (int i = 1; i < _at.Length; i++)
        {
            LiftSpot a = _at[i - 1], b = _at[i];
            float far = _along[i] - _along[i - 1];
            if (far < 1e-4f) continue;
            float x = Math.Clamp(((p.Right - a.Right) * (b.Right - a.Right) + (p.Up - a.Up) * (b.Up - a.Up)) / (far * far), 0, 1);
            float off = LiftPeopleWays.Apart(p, a.Moved((b.Right - a.Right) * x, (b.Up - a.Up) * x));
            if (off < least) (least, best) = (off, _along[i - 1] + far * x);
        }
        return best;
    }
}

/// <summary>
/// Where a lift's people walk through a station (#3383, R8): round the control cabin, the queue's rails and the portal's columns, never over the
/// carriers' strip where there is another way, and in a hall through its doors. Pure; worked out once a station.
/// </summary>
public static class LiftPeopleWays
{
    /// <summary>Half a person, and the grid it is looked for on, m.</summary>
    public const float Body = 0.35f;
    private const float Step = 0.25f;
    /// <summary>Who comes in and who goes out keep to the right of a door.</summary>
    private const float KeepRight = 0.55f;

    public static float Apart(in LiftSpot a, in LiftSpot b) => MathF.Sqrt((a.Right - b.Right) * (a.Right - b.Right) + (a.Up - b.Up) * (a.Up - b.Up));

    /// <summary>Into a hall from <paramref name="off"/> m before the nearest of its doors to behind the queue; null where nobody gets there.</summary>
    public static LiftFootway? In(LiftStationPlan plan, float off)
    {
        if (plan.Hall is not { } hall || plan.Queue is not { } queue) return null;
        LiftFootway? best = null;
        var tail = queue.Back(queue.Length + Body + 2 * Step);
        foreach (var door in hall.Doors)
        {
            var (out_, sill, inside) = Through(plan, hall, door, off, -1);
            if (Find(plan, inside, tail) is not { } way) continue;
            var whole = new LiftFootway([out_, sill, .. way]);
            if (best == null || whole.Length < best.Length) best = whole;
        }
        return best;
    }

    /// <summary>From where one gets off out of the station and <paramref name="off"/> m on; null where there is no way.</summary>
    public static LiftFootway? Out(LiftStationPlan plan, in LiftSpot from, float off)
    {
        if (plan.WayOut is not { } leaves) return null;
        if (plan.Hall is not { } hall)
            return Find(plan, from, leaves) is { } open ? new LiftFootway([.. open, leaves.Moved(leaves.FaceRight * off, leaves.FaceUp * off)]) : null;
        LiftFootway? best = null;
        float least = float.MaxValue;
        foreach (var door in hall.Doors)
        {
            var (out_, sill, inside) = Through(plan, hall, door, off, 1);
            if (Find(plan, from, inside) is not { } way) continue;
            // through the door the signs show, when one gets there
            float cost = Apart(door.Sill, leaves);
            if (cost < least) (least, best) = (cost, new LiftFootway([.. way, sill, out_]));
        }
        return best;
    }

    /// <summary>Before a door, in it and behind it, to the right of who goes out (<paramref name="way"/> 1) or comes in (-1), as far as no rail or post stands there.</summary>
    private static (LiftSpot Out, LiftSpot Sill, LiftSpot Inside) Through(LiftStationPlan plan, LiftHall hall, in LiftDoor door, float off, int way)
    {
        var s = door.Sill;
        float most = way * Math.Min(KeepRight, door.Width / 2 - Body), inside = door.Passage + LiftHall.Thick + Body + Step;
        var solid = Solid(plan);
        var room = hall.Inside.Grown(-Body + 0.01f);
        foreach (float part in (ReadOnlySpan<float>)[1f, 0.5f, 0f, -0.5f, -1f, 0f])
        {
            float right = most * part;
            var sill = s.Moved(s.FaceUp * right, -s.FaceRight * right);
            var stands = sill.Moved(-s.FaceRight * inside, -s.FaceUp * inside);
            bool free = room.Contains(stands.Right, stands.Up);
            foreach (var r in solid) free &= !r.Contains(stands.Right, stands.Up);
            if (free) return (sill.Moved(s.FaceRight * off, s.FaceUp * off), sill, stands);
        }
        // (nothing free behind it: its middle, and no way will be found from there)
        return (s.Moved(s.FaceRight * off, s.FaceUp * off), s, s.Moved(-s.FaceRight * inside, -s.FaceUp * inside));
    }

    /// <summary>What nobody walks through in a station, each grown by half a person.</summary>
    public static List<LiftRect> Solid(LiftStationPlan plan)
    {
        var solid = new List<LiftRect> { plan.Booth.Area.Grown(Body) };
        if (plan.Queue is { } queue) solid.Add(queue.Area.Grown(Body));
        if (plan.Line.Shuttle)
        {
            var (x0, x1, back, front) = plan.Portal;
            foreach (float x in (ReadOnlySpan<float>)[x0, x1])
                foreach (float up in (ReadOnlySpan<float>)[back, front]) solid.Add(new LiftRect(x, up, x, up).Grown(0.45f + Body));
        }
        return solid;
    }

    /// <summary>The way from one place to another in a station, corner by corner; null when there is none.</summary>
    public static List<LiftSpot>? Find(LiftStationPlan plan, LiftSpot from, LiftSpot to)
    {
        var solid = Solid(plan);
        var room = plan.Hall is { } hall ? hall.Inside.Grown(-Body) : plan.Bounds.Over(new LiftRect(to.Right, to.Up, to.Right, to.Up)).Over(new LiftRect(from.Right, from.Up, from.Right, from.Up)).Grown(4);
        var strips = plan.Hall?.Strips(plan) ?? (plan.Lane is { } lane ? [lane] : []);
        for (int i = 0; i < strips.Count; i++) strips[i] = strips[i].Grown(0.2f);

        // what a metre costs there; the ends themselves may be beside a rail or the strip
        float Cost(float r, float u)
        {
            bool end = Math.Abs(r - from.Right) + Math.Abs(u - from.Up) < 0.6f || Math.Abs(r - to.Right) + Math.Abs(u - to.Up) < 0.6f;
            if (end) return 1;
            if (!room.Contains(r, u)) return float.PositiveInfinity;
            foreach (var s in solid) if (s.Contains(r, u)) return float.PositiveInfinity;
            foreach (var s in strips) if (s.Contains(r, u)) return 30;
            return 1;
        }
        LiftSpot Spot((int I, int K) c) => new(from.Right + c.I * Step, from.Up + c.K * Step, 0, 0, 1);

        var goal = ((int)MathF.Round((to.Right - from.Right) / Step), (int)MathF.Round((to.Up - from.Up) / Step));
        var far = new Dictionary<(int, int), float> { [(0, 0)] = 0 };
        var back = new Dictionary<(int, int), (int, int)>();
        var open = new PriorityQueue<(int I, int K), float>([((0, 0), 0f)]);
        while (open.TryDequeue(out var c, out _) && c != goal)
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++)
                {
                    if (i == 0 && k == 0) continue;
                    var next = (c.I + i, c.K + k);
                    var at = Spot(next);
                    float cost = far[c] + Cost(at.Right, at.Up) * Step * (i != 0 && k != 0 ? 1.4142f : 1);
                    if (float.IsInfinity(cost) || far.TryGetValue(next, out float had) && had <= cost + 1e-4f) continue;
                    (far[next], back[next]) = (cost, c);
                    open.Enqueue(next, cost + Apart(at, to));
                }
        if (!far.ContainsKey(goal)) return null;

        var cells = new List<LiftSpot> { to };
        var costs = new List<float> { far[goal] };
        for (var c = goal; back.TryGetValue(c, out var b); c = b)
        {
            cells.Add(Spot(b));
            costs.Add(far[b]);
        }
        cells[^1] = from;
        cells.Reverse();
        costs.Reverse();
        // straight on as far as that is no worse
        var way = new List<LiftSpot> { from };
        for (int at = 0; at < cells.Count - 1;)
        {
            int next = cells.Count - 1;
            while (next > at + 1 && !Straight(cells[at], cells[next], costs[next] - costs[at])) next--;
            way.Add(cells[at = next]);
        }
        if (way.Count == 1) way.Add(to);
        return way;

        bool Straight(in LiftSpot a, in LiftSpot b, float worth)
        {
            float length = Apart(a, b), sum = 0;
            int n = Math.Max(1, (int)MathF.Ceiling(length / 0.1f));
            for (int i = 0; i <= n; i++) sum += Cost(a.Right + (b.Right - a.Right) * i / n, a.Up + (b.Up - a.Up) * i / n);
            return sum / (n + 1) * length <= worth + 0.3f;
        }
    }
}
