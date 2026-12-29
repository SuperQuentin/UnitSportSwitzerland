using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// Where people can walk in a plan, in half-metre cells a level: through doors only, one-way doors one way only, round
/// what is solid, up and down the links the way they run. For routes and walking minutes (signs, crowds) and for the plan's
/// own check.
/// </summary>
public sealed partial class TerminalWalk
{
    public const float Cell = 0.5f;
    /// <summary>Half as wide as who walks here, metres: the players' body, and a hair.</summary>
    public const float Body = 0.34f;
    private readonly TerminalPlan _plan;
    private readonly int _w, _d, _n;
    private readonly Vector2 _o;
    private readonly short[] _zone;      // the hall or room a cell is in, -1 outside
    private readonly bool[] _solid;
    private readonly bool[] _soft;
    private readonly bool[] _scrape;    // so near a thing that a body there touches it: walked only when nothing else joins two places
    private readonly bool[] _wall;      // the same beside a wall, of a hall or of a room, out of the way through its doors: dear to walk, but one may stand there
    private readonly bool[] _tight;     // beside a wall or something solid: walked only when there is no other way
    private readonly List<(int Level, Vector2 A, Vector2 B, List<(float From, float To)> Gaps)> _walls = [];
    private readonly Dictionary<(int, int), List<TerminalDoor>> _doors = [];
    private readonly Dictionary<int, List<(int To, float Cost)>> _jump = [];

    /// <param name="lifts">Whether the lifts are ridden; their shafts stand there either way.</param>
    /// <param name="soft">Things a way may be cut through, dear, to find what has to go.</param>
    /// <param name="rides">Whether the moving walkways are ridden: signs lead beside them.</param>
    public TerminalWalk(TerminalPlan plan, bool lifts = true, Func<TerminalAnchor, bool>? soft = null, bool rides = true)
    {
        _plan = plan;
        _o = plan.Outline.Min - new Vector2(1, 1);
        var size = plan.Outline.Max - _o + new Vector2(1, 1);
        (_w, _d) = ((int)MathF.Ceiling(size.X / Cell), (int)MathF.Ceiling(size.Y / Cell));
        _n = _w * _d;
        _zone = new short[_n * plan.Levels.Count];
        _solid = new bool[_zone.Length];
        _soft = new bool[_zone.Length];
        Array.Fill(_zone, (short)-1);
        foreach (var z in plan.Zones.Where(z => z.IsHall))
            foreach (var p in z.Pieces) Paint(z.Level, p.Min, p.Max, p.Contains, z.Id);
        foreach (var z in plan.Zones.Where(z => !z.IsHall && !z.Patch))
        {
            Paint(z.Level, z.Frame, z.Room!.Value, k => _zone[k] = (short)z.Id);
            if (z.Walkway is { } w) Paint(z.Level, w.Min, w.Max, w.Contains, z.Id);
        }
        foreach (var a in plan.Anchors)
            foreach (var r in TerminalFootprint.Walked(a, Cell)) Paint(a.Level, a.Frame, r, k => { if (soft?.Invoke(a) ?? false) _soft[k] = true; else _solid[k] = true; });
        _scrape = new bool[_zone.Length];
        foreach (var a in plan.Anchors)
            foreach (var r in TerminalFootprint.Solids(a)) Paint(a.Level, a.Frame, new Rect(r.X0 - Body, r.Z0 - Body, r.X1 + Body, r.Z1 + Body), k => _scrape[k] = true);
        foreach (var d in plan.Doors)
        {
            if (d.To < 0) continue;
            foreach (var key in new[] { (d.From, d.To), (d.To, d.From) })
            {
                if (!_doors.TryGetValue(key, out var l)) _doors[key] = l = [];
                l.Add(d);
            }
        }
        foreach (var l in plan.Links)
        {
            var body = new Rect(-l.Width / 2, 0, l.Width / 2, l.Run);
            Paint(l.LowerLevel, l.Frame, body, k => _solid[k] = true);
            if (l.Hole) Paint(l.UpperLevel, l.Frame, body, k => _solid[k] = true);
            if (l.Kind == LinkKind.Travelator) continue;
            // round it with room for a body, but for where one gets on or off: a lift's door, an escalator's foot below and its head above
            bool lift = l.FromFront;
            Round(l.LowerLevel, lift ? -Body : 0, l.Run + Body, l.Run - 0.3f, l.Run + Body);
            if (l.Hole) Round(l.UpperLevel, -Body, l.Run + (lift ? Body : 0), -Body, 0.3f);

            void Round(int level, float from, float to, float back0, float back1)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    float a = side * (l.Width / 2 - 0.3f), b = side * (l.Width / 2 + Body);
                    Paint(level, l.Frame, new Rect(Math.Min(a, b), from, Math.Max(a, b), to), k => _scrape[k] = true);
                }
                if (!lift) Paint(level, l.Frame, new Rect(-l.Width / 2, back0, l.Width / 2, back1), k => _scrape[k] = true);
            }
        }
        foreach (var l in plan.Links)
        {
            if (l.Kind == LinkKind.Lift && !lifts || l.Kind == LinkKind.Travelator && !rides) continue;
            int a = Near(l.LowerLevel, l.Lower), b = Near(l.UpperLevel, l.Upper);
            if (a < 0 || b < 0) continue;
            float cost = l.Kind switch { LinkKind.Lift => 20, LinkKind.Travelator => l.Run * 0.7f, _ => l.Run + l.Rise };
            // (down to the way of who lands, and nobody comes up out of it)
            if (l.CarriesUp && !(_zone[a] >= 0 && plan.Zones[_zone[a]].Kind == ZoneKind.WayOut) && plan.Zones[l.UpperZone].Kind != ZoneKind.Stairwell) Jump(a, b, cost);
            if (l.CarriesDown) Jump(b, a, cost);
        }
        _wall = new bool[_zone.Length];
        Walls();
        // half a metre between two things is no way for anybody
        bool Shut(int k) => _zone[k] < 0 || _solid[k];
        var slits = new List<int>();
        for (int k = 0; k < _zone.Length; k++)
            if (!Shut(k) && k % _n % _w is > 0 and var i && i < _w - 1 && k % _n / _w is > 0 and var j && j < _d - 1 && (Shut(k - 1) && Shut(k + 1) || Shut(k - _w) && Shut(k + _w))) slits.Add(k);
        foreach (int k in slits) _solid[k] = true;
        _tight = new bool[_zone.Length];
        for (int k = 0; k < _zone.Length; k++)
        {
            if (_zone[k] < 0 || _solid[k]) continue;
            int i = k % _n % _w, j = k % _n / _w;
            for (int b = -1; b <= 1 && !_tight[k]; b++)
                for (int a = -1; a <= 1 && !_tight[k]; a++)
                {
                    if (a == 0 && b == 0) continue;
                    if (i + a < 0 || j + b < 0 || i + a >= _w || j + b >= _d) { _tight[k] = true; continue; }
                    int q = k + b * _w + a;
                    _tight[k] = _zone[q] < 0 || _solid[q] || _zone[q] != _zone[k] && !Passes(k, q, staff: true, beside: true);
                }
        }
    }

    /// <summary>
    /// The cells whose middle is so near a wall that a body there touches it: a cell counts as floor by its middle, which may be a
    /// few centimetres off a corner. A wall is its line and as thick as the game builds it; a door is a gap in it.
    /// </summary>
    private void Walls()
    {
        const float room = Body + Interiors.RoomShapes.WallInset;
        foreach (var level in _plan.Levels)
            foreach (var w in TerminalWall.Of(_plan, level.Index)) Beside(level.Index, w.A, w.B);
        foreach (var z in _plan.Zones)
        {
            if (z.IsHall || z.Patch || z.Room is not { } r) continue;
            Vector2[] c = [z.Frame.Out(new(r.X0, r.Z0)), z.Frame.Out(new(r.X1, r.Z0)), z.Frame.Out(new(r.X1, r.Z1)), z.Frame.Out(new(r.X0, r.Z1))];
            for (int i = 0; i < 4; i++) Beside(z.Level, c[i], c[(i + 1) % 4]);
        }

        void Beside(int level, Vector2 a, Vector2 b)
        {
            float length = a.DistanceTo(b);
            if (length < 0.02f) return;
            var along = (b - a) / length;
            // the doors in it, metres along it
            var gaps = new List<(float From, float To)>();
            foreach (var d in _plan.Doors)
                if (d.Level == level && Math.Abs(d.Out.Dot(along)) < 0.3f && Math.Abs((d.At - a).Cross(along)) < 0.12f && (d.At - a).Dot(along) is var u && u > -d.Width / 2 && u < length + d.Width / 2)
                    gaps.Add((u - d.Width / 2, u + d.Width / 2));
            _walls.Add((level, a, b, gaps));
            var (lo, hi) = (a.Min(b) - new Vector2(room, room) - _o, a.Max(b) + new Vector2(room, room) - _o);
            for (int j = Math.Max(0, (int)(lo.Y / Cell)); j <= Math.Min(_d - 1, (int)(hi.Y / Cell)); j++)
                for (int i = Math.Max(0, (int)(lo.X / Cell)); i <= Math.Min(_w - 1, (int)(hi.X / Cell)); i++)
                {
                    int k = level * _n + j * _w + i;
                    if (Touches(Middle(k), a, along, length, gaps)) _wall[k] = true;
                }
        }
    }

    /// <summary>Whether a body at a point touches a wall from <paramref name="a"/> on.</summary>
    private static bool Touches(Vector2 p, Vector2 a, Vector2 along, float length, List<(float From, float To)> gaps)
    {
        const float room = Body + Interiors.RoomShapes.WallInset;
        p -= a;
        float at = p.Dot(along), off = p.Cross(along), near = Math.Clamp(at, 0, length);
        // in a doorway the nearest of the wall is a jamb
        foreach (var (from, to) in gaps)
            if (near > from && near < to) near = from > 0 && (to >= length || near - from < to - near) ? from : to < length ? to : float.PositiveInfinity;
        return (at - near) * (at - near) + off * off < room * room;
    }

    /// <summary>Whether a body at this very point touches a wall; <see cref="ByWall"/> goes by its cell.</summary>
    public bool AtWall(int level, Vector2 p)
    {
        foreach (var w in _walls)
            if (w.Level == level && w.A.DistanceTo(w.B) is var length && Touches(p, w.A, (w.B - w.A) / length, length, w.Gaps)) return true;
        return false;
    }

    /// <summary>Whether a wall, of a hall or of a room, stands between two points of a floor; a door in it is a gap.</summary>
    public bool Walled(int level, Vector2 a, Vector2 b)
    {
        var way = b - a;
        foreach (var w in _walls)
        {
            if (w.Level != level) continue;
            var along = w.B - w.A;
            float cross = way.Cross(along);
            if (Math.Abs(cross) < 1e-5f) continue;
            float t = (w.A - a).Cross(along) / cross, u = (w.A - a).Cross(way) / cross;
            if (t is < 0 or > 1 || u is < 0 or > 1) continue;
            float at = u * along.Length();
            bool door = false;
            foreach (var (from, to) in w.Gaps) door |= at > from && at < to;
            if (!door) return true;
        }
        return false;
    }

    private void Jump(int a, int b, float cost)
    {
        if (!_jump.TryGetValue(a, out var l)) _jump[a] = l = [];
        l.Add((b, cost));
    }

    private void Paint(int level, Vector2 min, Vector2 max, Func<Vector2, bool> holds, int zone)
    {
        int i0 = Math.Max(0, (int)((min.X - _o.X) / Cell)), i1 = Math.Min(_w - 1, (int)((max.X - _o.X) / Cell));
        int j0 = Math.Max(0, (int)((min.Y - _o.Y) / Cell)), j1 = Math.Min(_d - 1, (int)((max.Y - _o.Y) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (holds(Middle(j * _w + i))) _zone[level * _n + j * _w + i] = (short)zone;
    }

    private void Paint(int level, Turn f, Rect r, Action<int> put)
    {
        Span<Vector2> c = [f.Out(new(r.X0, r.Z0)), f.Out(new(r.X1, r.Z0)), f.Out(new(r.X1, r.Z1)), f.Out(new(r.X0, r.Z1))];
        Vector2 min = c[0], max = c[0];
        foreach (var p in c) { min = min.Min(p); max = max.Max(p); }
        int i0 = Math.Max(0, (int)((min.X - _o.X) / Cell)), i1 = Math.Min(_w - 1, (int)((max.X - _o.X) / Cell));
        int j0 = Math.Max(0, (int)((min.Y - _o.Y) / Cell)), j1 = Math.Min(_d - 1, (int)((max.Y - _o.Y) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (r.Holds(f.In(Middle(j * _w + i)))) put(level * _n + j * _w + i);
    }

    /// <summary>
    /// What a cell costs beside its length, in cells: a wall or a thing brushed past, and far more where one squeezes between the two. A squeeze that cost about
    /// as much as the way round was taken by one and not by the next, and the planner cleared the wrong one (#3346).
    /// </summary>
    private int Rub(int k) => _scrape[k] && _wall[k] ? 40 : _scrape[k] || _wall[k] ? 12 : _tight[k] ? 2 : 0;

    private Vector2 Middle(int k)
    {
        k %= _n;
        return _o + new Vector2((k % _w + 0.5f) * Cell, (k / _w + 0.5f) * Cell);
    }

    /// <summary>The free cell nearest a point, within 1.5 m; -1 when there is none.</summary>
    private int Near(int level, Vector2 p)
    {
        int pi = (int)((p.X - _o.X) / Cell), pj = (int)((p.Y - _o.Y) / Cell), best = -1;
        float bestD = float.MaxValue;
        for (int j = Math.Max(0, pj - 3); j <= Math.Min(_d - 1, pj + 3); j++)
            for (int i = Math.Max(0, pi - 3); i <= Math.Min(_w - 1, pi + 3); i++)
            {
                int k = level * _n + j * _w + i;
                if (_zone[k] < 0 || _solid[k]) continue;
                float d = Middle(k).DistanceTo(p);
                if (d < bestD) { bestD = d; best = k; }
            }
        return best;
    }

    /// <summary>The way walked from one place: metres to every cell reached, and back along it.</summary>
    public sealed class Field
    {
        internal TerminalWalk Walk = null!;
        internal float[] Dist = [];
        internal int[] Prev = [];

        /// <summary>Metres walked to a point, infinite when it is not reached.</summary>
        public float To(int level, Vector2 p)
        {
            int k = Walk.Near(level, p);
            return k < 0 ? float.PositiveInfinity : Dist[k];
        }

        public bool Reaches(int zone)
        {
            for (int k = 0; k < Dist.Length; k++)
                if (Walk._zone[k] == zone && float.IsFinite(Dist[k])) return true;
            return false;
        }

        /// <summary>The way there, a point where it turns or changes floor.</summary>
        public List<(int Level, Vector2 At)> Path(int level, Vector2 p)
        {
            var o = new List<(int, Vector2)>();
            int k = Walk.Near(level, p);
            if (k < 0 || !float.IsFinite(Dist[k])) return o;
            for (; k >= 0; k = Prev[k])
            {
                var at = (k / Walk._n, Walk.Middle(k));
                // straight on: the middle point goes
                if (o.Count >= 2 && o[^1].Item1 == at.Item1 && o[^2].Item1 == at.Item1 && Math.Abs((o[^1].Item2 - o[^2].Item2).Cross(at.Item2 - o[^1].Item2)) < 1e-4f) o[^1] = at;
                else o.Add(at);
            }
            o.Reverse();
            return o;
        }
    }

    /// <summary>Everything reached from a point. Staff doors are shut unless <paramref name="staff"/>; <paramref name="shut"/> zones are walls.</summary>
    public Field From(int level, Vector2 p, bool staff = false, Func<TerminalZone, bool>? shut = null)
    {
        var dist = new float[_zone.Length];
        var price = new float[_zone.Length];    // the metres, dearer along walls: a body is wider than a line
        var prev = new int[_zone.Length];
        Array.Fill(dist, float.PositiveInfinity);
        Array.Fill(price, float.PositiveInfinity);
        Array.Fill(prev, -1);
        var closed = _plan.Zones.Select(z => shut?.Invoke(z) ?? false).ToArray();
        var queue = new PriorityQueue<int, float>();
        int s = Near(level, p);
        if (s >= 0) { dist[s] = price[s] = 0; queue.Enqueue(s, 0); }
        while (queue.TryDequeue(out int k, out float at))
        {
            if (at > price[k]) continue;
            int i = k % _n % _w, j = k % _n / _w;
            for (int m = 0; m < 4; m++)
            {
                int a = i + (m == 0 ? 1 : m == 1 ? -1 : 0), b = j + (m == 2 ? 1 : m == 3 ? -1 : 0);
                if (a < 0 || b < 0 || a >= _w || b >= _d) continue;
                Go(k / _n * _n + b * _w + a, Cell);
            }
            if (_jump.TryGetValue(k, out var jumps)) foreach (var (to, c) in jumps) Go(to, c);

            void Go(int to, float metres)
            {
                float cost = metres + (_soft[to] ? 15 : Rub(to) * Cell);
                if (_solid[to] || _zone[to] < 0 || closed[_zone[to]] || price[to] <= at + cost) return;
                if (to / _n == k / _n && _zone[to] != _zone[k] && (!Passes(k, to, staff) || Through(_zone[k], _zone[to], _zone[s]))) return;
                price[to] = at + cost;
                dist[to] = dist[k] + metres;
                prev[to] = k;
                queue.Enqueue(to, at + cost);
            }
        }
        return new Field { Walk = this, Dist = dist, Prev = prev };
    }

    /// <summary>
    /// Whether a step is one through a jet bridge's landing (#3327) that nobody makes: from the lounge over it and down its stairs. Who comes from the lounge goes to the
    /// aircraft, and only who comes from there goes down.
    /// </summary>
    /// <param name="own">The zone the way begins in.</param>
    private bool Through(int from, int to, int own) => from >= 0 && to >= 0 && from != own && _plan.Zones[from].Kind == ZoneKind.Landing && _plan.Zones[to].Kind == ZoneKind.Stairwell;

    /// <summary>The same seen from where a way ends: into a landing goes only who boards there.</summary>
    private bool Aboard(int to, int goal) => to < 0 || to == goal || _plan.Zones[to].Kind != ZoneKind.Landing;

    private bool Passes(int k, int to, bool staff, bool beside = false)
    {
        if (!_doors.TryGetValue((_zone[k], _zone[to]), out var doors)) return false;
        // beside: whether the cell over there is itself in the doorway, so a way through it keeps off the jambs
        var mid = beside ? Middle(to) : (Middle(k) + Middle(to)) / 2;
        foreach (var d in doors)
        {
            if (d.OneWay && !beside && d.From != _zone[k] || d.Kind == DoorKind.Staff && !staff) continue;
            var r = mid - d.At;
            if (Math.Abs(r.Dot(d.Out)) <= (beside ? 0.9f : 0.6f) && Math.Abs(r.Dot(new Vector2(-d.Out.Y, d.Out.X))) <= d.Width / 2 + 0.1f) return true;
        }
        return false;
    }
}
