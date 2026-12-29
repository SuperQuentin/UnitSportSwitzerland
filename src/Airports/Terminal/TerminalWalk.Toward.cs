using Godot;

namespace UnitSport.Airports.Terminal;

// The same walk looked at from its end (#2608): one search gives the way to a place from everywhere, which is what a sign says.
public sealed partial class TerminalWalk
{
    private const int Far = int.MaxValue;
    private Dictionary<int, List<(int From, int Units, byte Index)>>? _into;

    /// <summary>The way on foot to one place (or the nearest of several) from every cell: three bytes a cell, so a terminal's gates can all be kept.</summary>
    public sealed class Way
    {
        internal TerminalWalk Walk = null!;
        internal ushort[] Units = [];     // half metres to go; ushort.MaxValue: no way
        internal byte[] Step = [];        // 0-3 a neighbour, 4 and up a link, 255 there

        /// <summary>Metres to go from a point, infinite when there is no way.</summary>
        public float From(int level, Vector2 p) => Walk.Near(level, p) is >= 0 and var k ? Metres(k) : float.PositiveInfinity;
        internal float Metres(int k) => Units[k] == ushort.MaxValue ? float.PositiveInfinity : Units[k] * Cell;

        internal int Next(int k) => Step[k] switch
        {
            0 => k + 1, 1 => k - 1, 2 => k + Walk._w, 3 => k - Walk._w, 255 => -1, var j => Walk._jump[k][j - 4].To,
        };

        /// <summary>The way from a point, every half metre, up to a length; a change of floor is two points on two levels.</summary>
        public List<(int Level, Vector2 At)> Path(int level, Vector2 p, float metres = float.PositiveInfinity)
        {
            var o = new List<(int, Vector2)>();
            int k = Walk.Near(level, p);
            if (k < 0 || Units[k] == ushort.MaxValue) return o;
            for (int n = 0; k >= 0 && n * Cell <= metres; k = Next(k), n++) o.Add((k / Walk._n, Walk.Middle(k)));
            return o;
        }
    }

    /// <summary>The way to the nearest of some places from everywhere, staff doors shut: the same prices as <see cref="From"/>.</summary>
    /// <param name="lands">For who lands: by the corridors made for them where there are any (<see cref="ZoneKind.WayOut"/>), not through the lounges.</param>
    public Way Toward(IEnumerable<(int Level, Vector2 At)> places, bool lands = false)
    {
        if (_into == null)
        {
            var into = new Dictionary<int, List<(int, int, byte)>>();
            foreach (var (from, l) in _jump)
                for (int i = 0; i < l.Count; i++)
                {
                    if (!into.TryGetValue(l[i].To, out var b)) into[l[i].To] = b = [];
                    b.Add((from, Math.Max(1, (int)MathF.Ceiling(l[i].Cost / Cell)), (byte)(4 + i)));
                }
            _into = into;
        }
        var price = new int[_zone.Length];
        Array.Fill(price, Far);
        var units = new ushort[_zone.Length];
        Array.Fill(units, ushort.MaxValue);
        var step = new byte[_zone.Length];
        // every price is a whole number of half metres, so the queue is a ring of lists (Dial's)
        const int ring = 1024;
        var waits = lands ? Lounges() : null;
        var queue = new List<int>[ring];
        for (int i = 0; i < ring; i++) queue[i] = [];
        int waiting = 0;
        // (the landings among the places' zones: into any other goes nobody)
        HashSet<int>? goals = null;
        foreach (var (level, at) in places)
            if (Near(level, at) is >= 0 and var s && price[s] != 0) { if (_plan.Zones[_zone[s]].Kind == ZoneKind.Landing) (goals ??= []).Add(_zone[s]); price[s] = 0; units[s] = 0; step[s] = 255; queue[0].Add(s); waiting++; }
        for (int now = 0; waiting > 0; now++)
        {
            var due = queue[now % ring];
            for (int q = 0; q < due.Count; q++)
            {
                int to = due[q];
                waiting--;
                if (price[to] != now) continue;
                int enter = _soft[to] ? 30 : Rub(to), i = to % _n % _w, j = to % _n / _w;
                // (who comes from the left goes right to get here)
                if (i > 0) Come(to - 1, 1, 0);
                if (i < _w - 1) Come(to + 1, 1, 1);
                if (j > 0) Come(to - _w, 1, 2);
                if (j < _d - 1) Come(to + _w, 1, 3);
                if (_into.TryGetValue(to, out var links)) foreach (var (from, u, index) in links) Come(from, u, index);

                void Come(int k, int metres, byte by)
                {
                    int cost = now + Math.Min(ring - 1, metres + enter + (waits != null && by < 4 && _zone[k] >= 0 && waits[_zone[k]] ? 3 : 0));
                    if (_solid[k] || _zone[k] < 0 || price[k] <= cost || by < 4 && _zone[k] != _zone[to] && (!Aboard(_zone[to], goals != null && goals.Contains(_zone[to]) ? _zone[to] : -1) || !Passes(k, to, staff: false))) return;
                    price[k] = cost;
                    units[k] = (ushort)Math.Min(ushort.MaxValue - 1, units[to] + metres);
                    step[k] = by;
                    queue[cost % ring].Add(k);
                    waiting++;
                }
            }
            due.Clear();
        }
        return new Way { Walk = this, Units = units, Step = step };
    }

    // one search's floor: steps + 1 by cell, all 0 between two searches, and the cells walked in order (its queue)
    [ThreadStatic] private static int[]? _steps;
    [ThreadStatic] private static List<int>? _walked;

    /// <summary>Metres on foot between two points of one floor without taking a link, infinite when it is further than a limit.</summary>
    public float Between(int level, Vector2 a, Vector2 b, float most)
    {
        int s = Near(level, a), e = Near(level, b);
        if (s < 0 || e < 0) return float.PositiveInfinity;
        if (_steps == null || _steps.Length < _n) _steps = new int[_n];
        var (seen, queue, floor) = (_steps, _walked ??= [], level * _n);
        seen[s - floor] = 1;
        queue.Add(s);
        float found = float.PositiveInfinity;
        for (int q = 0; q < queue.Count; q++)
        {
            int k = queue[q], n = seen[k - floor] - 1, i = k % _n % _w, j = k % _n / _w;
            if (k == e) { found = n * Cell; break; }
            if (n * Cell >= most) continue;
            for (int m = 0; m < 4; m++)
            {
                int x = i + (m == 0 ? 1 : m == 1 ? -1 : 0), y = j + (m == 2 ? 1 : m == 3 ? -1 : 0);
                if (x < 0 || y < 0 || x >= _w || y >= _d) continue;
                int to = floor + y * _w + x;
                if (_solid[to] || _zone[to] < 0 || seen[to - floor] != 0 || _zone[to] != _zone[k] && !Passes(k, to, staff: false)) continue;
                seen[to - floor] = n + 2;
                queue.Add(to);
            }
        }
        foreach (int k in queue) seen[k - floor] = 0;
        queue.Clear();
        return found;
    }

    /// <summary>The hall or room a point is in by the walk's cells, -1 outside.</summary>
    public int ZoneOf(int level, Vector2 p)
    {
        int i = (int)MathF.Floor((p.X - _o.X) / Cell), j = (int)MathF.Floor((p.Y - _o.Y) / Cell);
        return i < 0 || j < 0 || i >= _w || j >= _d ? -1 : _zone[level * _n + j * _w + i];
    }

    /// <summary>Whether a body can stand at a point.</summary>
    public bool Open(int level, Vector2 p)
    {
        int i = (int)MathF.Floor((p.X - _o.X) / Cell), j = (int)MathF.Floor((p.Y - _o.Y) / Cell);
        return i >= 0 && j >= 0 && i < _w && j < _d && level * _n + j * _w + i is var k && _zone[k] >= 0 && !_solid[k];
    }

    /// <summary>
    /// Whether what hangs over people's heads at one point is seen from another on the same floor: over the furniture, through wide
    /// openings, controls and open shop fronts, not through walls or doors.
    /// </summary>
    public bool Sees(int level, Vector2 from, Vector2 to)
    {
        float len = from.DistanceTo(to);
        int n = Math.Max(1, (int)(len / 0.25f)), zone = ZoneOf(level, from);
        if (zone < 0) return false;
        var last = from;
        for (int i = 1; i <= n; i++)
        {
            var p = from.Lerp(to, (float)i / n);
            int z = ZoneOf(level, p);
            if (z < 0) return false;
            if (z != zone)
            {
                if (!_doors.TryGetValue((zone, z), out var doors)) return false;
                var mid = (last + p) / 2;
                bool through = false;
                foreach (var d in doors)
                    through |= (d.Kind is DoorKind.Opening or DoorKind.OneWay or DoorKind.Landing || d.Kind == DoorKind.Room && d.Width >= 2.5f) && Math.Abs((mid - d.At).Dot(d.Out)) <= 0.9f
                        && Math.Abs((mid - d.At).Dot(new Vector2(-d.Out.Y, d.Out.X))) <= d.Width / 2 + 0.1f;
                if (!through) return false;
                zone = z;
            }
            last = p;
        }
        return true;
    }
}
