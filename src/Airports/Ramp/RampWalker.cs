using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// Where one can go on foot round an aircraft (#2818): squares of half a metre, free of the aircraft where it is lower than a man and of
/// the vehicles at the time. Whole numbers decide, so every peer walks the same way.
/// </summary>
public sealed class RampWalker
{
    private const float Cell = 0.5f, Tall = 1.8f, Wide = 0.3f;
    private readonly RampTurn _turn;
    private readonly int _x0, _y0, _w, _h;
    private readonly bool[] _fixed, _shut;
    private readonly int[] _cost, _from;
    private readonly List<RampBox> _boxes = [];

    public RampWalker(RampTurn turn)
    {
        _turn = turn;
        var s = turn.Layout.Body.Shape;
        float side = 26, front = s.NoseZ + 30, back = s.TailZ - 12;
        side = MathF.Max(side, turn.Layout.Type.Span / 2 + 6);
        (_x0, _y0) = ((int)MathF.Floor(-side / Cell), (int)MathF.Floor(back / Cell));
        (_w, _h) = (-2 * _x0, (int)MathF.Ceiling(front / Cell) - _y0);
        (_fixed, _shut, _cost, _from) = (new bool[_w * _h], new bool[_w * _h], new int[_w * _h], new int[_w * _h]);
        foreach (var b in turn.Layout.Body.Boxes) if (b.Low < Tall) Shut(b.Box, _fixed);
    }

    private Vector2 Middle(int i) => new((i % _w + _x0 + 0.5f) * Cell, (i / _w + _y0 + 0.5f) * Cell);
    private int At(Vector2 p)
    {
        int x = (int)MathF.Floor(p.X / Cell) - _x0, y = (int)MathF.Floor(p.Y / Cell) - _y0;
        return x < 0 || y < 0 || x >= _w || y >= _h ? -1 : y * _w + x;
    }

    private void Shut(in RampBox b, bool[] what)
    {
        var wide = new RampBox(b.At, b.Along, b.Half + Wide, b.Across + Wide);
        float r = wide.Reach;
        int x0 = Math.Max(0, (int)MathF.Floor((b.At.X - r) / Cell) - _x0), x1 = Math.Min(_w - 1, (int)MathF.Floor((b.At.X + r) / Cell) - _x0);
        for (int y = Math.Max(0, (int)MathF.Floor((b.At.Y - r) / Cell) - _y0); y <= Math.Min(_h - 1, (int)MathF.Floor((b.At.Y + r) / Cell) - _y0); y++)
            for (int x = x0; x <= x1; x++) if (wide.Has(Middle(y * _w + x))) what[y * _w + x] = true;
    }

    /// <summary>Whether somebody has room there, beside the aircraft and all that ever stands round it.</summary>
    public bool Room(Vector2 p, bool stops)
    {
        var b = new RampBox(new RampPose(p, 0), 0.25f, 0.25f, 0.5f);
        if (_turn.Layout.Body.Hit(b, Tall, 0.05f, 0) != null) return false;
        if (stops) foreach (var s in _turn.Layout.Stops) foreach (var o in s.Boxes()) if (o.Touches(b, 0.05f)) return false;
        return true;
    }

    /// <summary>The first place with room from one on in a direction, 6 m at most.</summary>
    public Vector2 Beside(Vector2 at, Vector2 away, bool stops = true)
    {
        for (float d = 0; d < 6; d += 0.25f) if (Room(at + away * d, stops)) return at + away * d;
        return stops ? Beside(at, away, false) : at;
    }

    private void Vehicles(double t, double until)
    {
        _fixed.CopyTo(_shut, 0);
        foreach (var c in _turn.Cars)
        {
            _boxes.Clear();
            c.Boxes(t, _boxes);
            if (c.LegAt(until) != c.LegAt(t)) c.Boxes(until, _boxes);
            foreach (var b in _boxes) Shut(b, _shut);
        }
    }

    /// <summary>The way from one place to another at a time, its corners; straight there when there is none.</summary>
    public List<Vector2> Find(Vector2 a, Vector2 b, double t)
    {
        double until = t + a.DistanceTo(b) / RampMan.Pace;
        Vehicles(t, until);
        int start = At(a), goal = At(b);
        if (start < 0 || goal < 0) return [b];
        // where one stands close to something one gets out of it, and into it
        Array.Fill(_cost, int.MaxValue);
        var open = new PriorityQueue<int, (int, int)>();
        int gx = goal % _w, gy = goal / _w;
        int Far(int i) { int dx = Math.Abs(i % _w - gx), dy = Math.Abs(i / _w - gy); return 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy); }
        (_cost[start], _from[start]) = (0, -1);
        open.Enqueue(start, (Far(start), start));
        while (open.TryDequeue(out int i, out var p))
        {
            if (i == goal) break;
            if (p.Item1 > _cost[i] + Far(i)) continue;
            int x = i % _w, y = i / _w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy, n = ny * _w + nx;
                    if ((dx | dy) == 0 || nx < 0 || ny < 0 || nx >= _w || ny >= _h) continue;
                    int cost = _cost[i] + (dx == 0 || dy == 0 ? 10 : 14);
                    if (_shut[n]) { if (Middle(n).DistanceSquaredTo(a) > 1 && Middle(n).DistanceSquaredTo(b) > 1) continue; cost += 400; }
                    if (cost >= _cost[n]) continue;
                    (_cost[n], _from[n]) = (cost, i);
                    open.Enqueue(n, (cost + Far(n), n));
                }
        }
        if (_cost[goal] == int.MaxValue) return [b];
        var cells = new List<Vector2> { b };
        for (int i = _from[goal]; i > 0 && i != start; i = _from[i]) cells.Insert(0, Middle(i));
        cells.Insert(0, a);
        // straight past the corners that need not be
        var way = new List<Vector2>();
        for (int at = 0; at < cells.Count - 1;)
        {
            int next = at + 1;
            for (int k = cells.Count - 1; k > next; k--) if (Sees(cells[at], cells[k])) { next = k; break; }
            way.Add(cells[next]);
            at = next;
        }
        return way;
    }

    /// <summary>The same from somewhere that may be off the squares: straight to where they begin, and on from there.</summary>
    public List<Vector2> From(Vector2 a, Vector2 b, double t)
    {
        if (At(a) >= 0 || At(b) < 0) return Find(a, b, t);
        // (to the centimetre)
        var (off, on) = (0f, 1f);
        for (int i = 0; i < 14; i++) { float m = (off + on) / 2; if (At(a.Lerp(b, m)) >= 0) on = m; else off = m; }
        var edge = a.Lerp(b, on);
        var way = Find(edge, b, t);
        way.Insert(0, edge);
        return way;
    }

    private bool Sees(Vector2 a, Vector2 b)
    {
        int n = Math.Max(1, (int)MathF.Ceiling(a.DistanceTo(b) / 0.2f));
        for (int k = 0; k <= n; k++) if (At(a.Lerp(b, k / (float)n)) is var i && (i < 0 || _shut[i])) return false;
        return true;
    }

    /// <summary>Whether a vehicle comes by on a walk.</summary>
    public bool Meets(Vector2 from, IReadOnlyList<Vector2> way, double t)
    {
        foreach (var to in way)
        {
            float far = from.DistanceTo(to);
            for (float d = 0; d < far; d += 0.7f)
            {
                double at = t + d / RampMan.Pace;
                var me = new RampBox(new RampPose(from.Lerp(to, d / far), 0), 0.25f, 0.25f, 0.5f);
                foreach (var c in _turn.Cars)
                {
                    if (c.LegAt(at) is not { } leg || at > leg.To) continue;
                    _boxes.Clear();
                    c.Boxes(at, _boxes);
                    foreach (var b in _boxes) if (b.Touches(me, 0.2f)) return true;
                }
            }
            t += far / RampMan.Pace;
            from = to;
        }
        return false;
    }
}
