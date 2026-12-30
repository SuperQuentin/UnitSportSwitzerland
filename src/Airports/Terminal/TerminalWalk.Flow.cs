using Godot;

namespace UnitSport.Airports.Terminal;

// The ways a crowd walks (#2609): one search from a place gives the way there from everywhere, a byte a cell.
public sealed partial class TerminalWalk
{
    /// <summary>A point of a way: metres in the plan's frame, <see cref="Y"/> over the ground floor; <see cref="Ride"/> is what carries whoever goes on from here.</summary>
    public readonly record struct WayPoint(float X, float Y, float Z, LinkKind? Ride = null)
    {
        public Vector2 At => new(X, Z);
    }

    /// <summary>The way to one place from every cell, staff doors shut.</summary>
    public sealed class Flow
    {
        internal TerminalWalk Walk = null!;
        internal byte[] Step = [];        // 0-3 a neighbour, 4 and up a link's jump, 254 there, 255 no way

        public bool Reaches(int level, Vector2 p) => Walk.Near(level, p) is >= 0 and var k && Step[k] != 255;

        internal List<int> Cells(int level, Vector2 p)
        {
            var o = new List<int>();
            int k = Walk.Near(level, p);
            if (k < 0 || Step[k] == 255) return o;
            for (; ; k = Next(k))
            {
                o.Add(k);
                if (Step[k] == 254) return o;
            }
        }

        private int Next(int k) => Step[k] switch { 0 => k + 1, 1 => k - 1, 2 => k + Walk._w, 3 => k - Walk._w, var j => Walk._jump[k][j - 4].To };
    }

    /// <summary>By zone: the halls of who departs, four times as far for who lands; null where these have no way of their own.</summary>
    private bool[]? Lounges() => !_plan.Zones.Exists(z => z.Kind == ZoneKind.WayOut) ? null
        : [.. _plan.Zones.Select(z => z.Access is Access.Airside or Access.International && z.Kind is not (ZoneKind.WayOut or ZoneKind.PassportIn or ZoneKind.Landing or ZoneKind.Stairwell) && z.Level > _plan.ApronLevel)];

    /// <summary>The way to a place from everywhere. Every price is a whole number of half metres, so nothing depends on how a machine rounds.</summary>
    /// <param name="lands">For who lands: by the corridors made for them where there are any, not through the lounges.</param>
    public Flow Into(int level, Vector2 at, bool lands = false)
    {
        var waits = lands ? Lounges() : null;
        var from = new Dictionary<int, List<(int Cell, int Units, byte Step)>>();
        foreach (var (k, l) in _jump)
            for (int i = 0; i < l.Count; i++)
            {
                if (!from.TryGetValue(l[i].To, out var b)) from[l[i].To] = b = [];
                b.Add((k, Math.Max(1, (int)MathF.Ceiling(l[i].Cost / Cell)), (byte)(4 + i)));
            }
        foreach (var b in from.Values) b.Sort((x, y) => x.Cell.CompareTo(y.Cell));
        var price = new int[_zone.Length];
        Array.Fill(price, int.MaxValue);
        var step = new byte[_zone.Length];
        Array.Fill(step, (byte)255);
        const int ring = 1024;
        var due = new List<int>[ring];
        for (int i = 0; i < ring; i++) due[i] = [];
        int waiting = 0, goal = -1;
        if (Near(level, at) is >= 0 and var s) { goal = _zone[s]; price[s] = 0; step[s] = 254; due[0].Add(s); waiting = 1; }
        for (int now = 0; waiting > 0; now++)
        {
            var l = due[now % ring];
            for (int q = 0; q < l.Count; q++)
            {
                int to = l[q];
                waiting--;
                if (price[to] != now) continue;
                int enter = Rub(to), i = to % _n % _w, j = to % _n / _w;
                if (i > 0) Come(to - 1, 1, 0);
                if (i < _w - 1) Come(to + 1, 1, 1);
                if (j > 0) Come(to - _w, 1, 2);
                if (j < _d - 1) Come(to + _w, 1, 3);
                if (from.TryGetValue(to, out var links)) foreach (var (k, u, by) in links) Come(k, u, by);

                void Come(int k, int units, byte by)
                {
                    int cost = now + Math.Min(ring - 1, units + enter + (waits != null && by < 4 && _zone[k] >= 0 && waits[_zone[k]] ? 3 : 0));
                    if (_solid[k] || _zone[k] < 0 || price[k] <= cost || by < 4 && _zone[k] != _zone[to] && (!Aboard(_zone[to], goal) || !Passes(k, to, staff: false))) return;
                    (price[k], step[k]) = (cost, by);
                    due[cost % ring].Add(k);
                    waiting++;
                }
            }
            l.Clear();
        }
        return new Flow { Walk = this, Step = step };
    }

    /// <summary>
    /// The way from one place to another by a flow both lie on: along it from the first until it meets the second's way, and back
    /// along that one. Where that one may not be walked backwards (a one-way door, an escalator) there is no such way: null.
    /// </summary>
    public List<WayPoint>? Between(Flow flow, int fromLevel, Vector2 from, int toLevel, Vector2 to)
    {
        var a = flow.Cells(fromLevel, from);
        var b = flow.Cells(toLevel, to);
        if (a.Count == 0 || b.Count == 0) return null;
        int i = a.Count - 1, j = b.Count - 1;
        while (i > 0 && j > 0 && a[i - 1] == b[j - 1]) { i--; j--; }
        var cells = a.GetRange(0, i + 1);
        for (int k = j - 1; k >= 0; k--)
        {
            int back = b[k + 1], next = b[k];
            if (!Adjacent(back, next) || _zone[back] != _zone[next] && !Passes(back, next, staff: false)) return null;
            cells.Add(next);
        }
        return Drawn(cells);
    }

    private bool Adjacent(int a, int b) => a / _n == b / _n && (Math.Abs(a - b) == 1 || Math.Abs(a - b) == _w);

    /// <summary>The kinds of controls a flow leads through from a place, in order: the zones entered.</summary>
    public List<int> Zones(Flow flow, int level, Vector2 from)
    {
        var o = new List<int>();
        foreach (int k in flow.Cells(level, from)) if (o.Count == 0 || o[^1] != _zone[k]) o.Add(_zone[k]);
        return o;
    }

    /// <summary>Cells made into straight stretches a body has room on, and rides.</summary>
    private List<WayPoint> Drawn(List<int> cells)
    {
        var o = new List<WayPoint>();
        for (int i = 0; i < cells.Count;)
        {
            int k = cells[i], level = k / _n;
            float y = _plan.Levels[level].Y;
            o.Add(new WayPoint(Middle(k).X, y, Middle(k).Y));
            if (i + 1 >= cells.Count) break;
            if (!Adjacent(k, cells[i + 1])) { Ride(o, k, cells[i + 1]); i++; continue; }
            // as far as one goes straight
            int last = i + 1, to = i + 1;
            while (last + 1 < cells.Count && Adjacent(cells[last], cells[last + 1])) last++;
            // in strides that double, then halve: a hall is hundreds of cells long
            int stride = 1;
            for (; to + stride <= last && Clear(level, Middle(k), Middle(cells[to + stride])); stride *= 2) to += stride;
            for (; stride > 0; stride /= 2) if (to + stride <= last && Clear(level, Middle(k), Middle(cells[to + stride]))) to += stride;
            i = to;
        }
        return o;
    }

    private void Ride(List<WayPoint> o, int from, int to)
    {
        int a = from / _n, b = to / _n;
        TerminalLink? link = null;
        float best = 4;
        foreach (var l in _plan.Links)
            foreach (bool up in new[] { true, false })
            {
                var (la, lb) = up ? (l.LowerLevel, l.UpperLevel) : (l.UpperLevel, l.LowerLevel);
                if (la != a || lb != b || !(up ? l.CarriesUp : l.CarriesDown)) continue;
                var (pa, pb) = up ? (l.Lower, l.Upper) : (l.Upper, l.Lower);
                float off = pa.DistanceTo(Middle(from)) + pb.DistanceTo(Middle(to));
                if (off < best) (best, link) = (off, l);
            }
        if (link == null) return;
        bool climbs = link.LowerLevel == a;
        float low = _plan.Levels[link.LowerLevel].Y, flat = link.Kind == LinkKind.Travelator ? 0 : TerminalNorms.EscalatorFlat;
        WayPoint P(float z, float y, float x = 0) { var p = link.Frame.Out(new Vector2(x, z)); return new WayPoint(p.X, y, p.Y, link.Kind); }
        WayPoint[] way = link.Turned != 0 ? [.. link.Climb().Select(c => P(c.Z, low + c.Y, c.X))]
            : [P(0, low), P(flat, low), P(link.Run - flat, low + link.Rise), P(link.Run, low + link.Rise)];
        if (!climbs) Array.Reverse(way);
        way[^1] = way[^1] with { Ride = null };
        o.AddRange(way);
    }

    /// <summary>Closes a part of a floor to every way from now on: what a crowd passes in line only.</summary>
    public void Shut(int level, Turn frame, Rect r) => Paint(level, frame, r, k => _solid[k] = true);

    /// <summary>Whether a body has room at a point and does not brush anything.</summary>
    public bool Free(int level, Vector2 p) => CellAt(level, p) is >= 0 and var k && _zone[k] >= 0 && !_solid[k] && !_scrape[k];

    /// <summary>Whether who stands there touches a wall: a queue keeps off it where it can.</summary>
    public bool ByWall(int level, Vector2 p) => CellAt(level, p) is >= 0 and var k && _wall[k];

    /// <summary>Who makes room for another may step from one point to the other: floor there, no wall between, and none so near that an arm goes into it.</summary>
    public bool Aside(int level, Vector2 from, Vector2 to) => Free(level, to) && !AtWall(level, to) && !Walled(level, from, to);

    private int CellAt(int level, Vector2 p)
    {
        float i = (p.X - _o.X) / Cell, j = (p.Y - _o.Y) / Cell;
        return i < 0 || j < 0 || i >= _w || j >= _d ? -1 : level * _n + (int)j * _w + (int)i;
    }

    /// <summary>Whether a body walks straight from one point of a floor to another, through no wall, thing or shut door, and round no corner so near that it goes into it.</summary>
    public bool Clear(int level, Vector2 a, Vector2 b)
    {
        float len = a.DistanceTo(b);
        int n = Math.Max(1, (int)MathF.Ceiling(len / 0.2f)), last = -1;
        bool near = false;
        var side = len > 0.01f ? new Vector2(b.Y - a.Y, a.X - b.X) / len * 0.2f : Vector2.Zero;
        for (int i = 0; i <= n; i++)
        {
            var p = a + (b - a) * ((float)i / n);
            if (!Free(level, p)) return false;
            // its shoulders too
            if (CellAt(level, p + side) is var l && (l < 0 || _zone[l] < 0 || _solid[l]) || CellAt(level, p - side) is var r && (r < 0 || _zone[r] < 0 || _solid[r])) return false;
            int k = CellAt(level, p);
            if (last >= 0 && _zone[k] != _zone[last] && !Passes(last, k, staff: false)) return false;
            near |= _tight[k] || _wall[k] || last >= 0 && _zone[k] != _zone[last];
            last = k;
        }
        // the cells are half a metre: what they let by may still cut a corner or a jamb
        return !near || !Brushes(level, a, b);
    }

    /// <summary>Whether a straight way goes into a wall. Where it starts or ends beside one (at a counter, on a seat) it comes no nearer than that.</summary>
    private bool Brushes(int level, Vector2 a, Vector2 b)
    {
        var (lo, hi) = (a.Min(b) - new Vector2(Body, Body), a.Max(b) + new Vector2(Body, Body));
        foreach (var w in _walls)
        {
            if (w.Level != level || Math.Max(w.A.X, w.B.X) < lo.X || Math.Min(w.A.X, w.B.X) > hi.X || Math.Max(w.A.Y, w.B.Y) < lo.Y || Math.Min(w.A.Y, w.B.Y) > hi.Y) continue;
            float length = w.A.DistanceTo(w.B), from = 0;
            var along = (w.B - w.A) / length;
            // the wall between its doors, piece by piece
            while (from < length)
            {
                float to = length, on = length;
                foreach (var (g, h) in w.Gaps)
                {
                    if (g <= from && h > from) { to = from; on = h; break; }
                    if (g > from && g < to) (to, on) = (g, h);
                }
                if (to > from && Into(w.A + along * from, w.A + along * to)) return true;
                from = on;
            }
        }
        return false;

        bool Into(Vector2 c, Vector2 d)
        {
            float ends = Math.Min(Off(a, c, d), Off(b, c, d)), way = Math.Min(ends, Math.Min(Off(c, a, b), Off(d, a, b)));
            if ((b - a).Cross(c - a) * (b - a).Cross(d - a) < 0 && (d - c).Cross(a - c) * (d - c).Cross(b - c) < 0) return true;
            return way < Math.Min(Body, ends) - 0.01f;
        }

        static float Off(Vector2 p, Vector2 c, Vector2 d)
        {
            var on = d - c;
            float l = on.LengthSquared();
            return p.DistanceTo(l < 1e-6f ? c : c + on * Math.Clamp((p - c).Dot(on) / l, 0, 1));
        }
    }

    /// <summary>The hall or room a point is in by the walk's cells, -1 outside.</summary>
    public int ZoneIn(int level, Vector2 p) => CellAt(level, p) is >= 0 and var k ? _zone[k] : -1;
}
