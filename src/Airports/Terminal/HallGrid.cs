using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// One hall's floor in half-metre cells of the hall's own frame, while rooms and machines are placed in it: what is floor,
/// what is taken, what must stay free. A room goes where it leans on walls, faces open floor and leaves every door
/// reachable by a way <see cref="Way"/> metres wide.
/// </summary>
internal sealed class HallGrid
{
    public const float Cell = 0.5f;
    /// <summary>The narrowest way a room may leave, metres.</summary>
    public const float Way = 3f;

    private const byte Outside = 1, Exterior = 2, Block = 4, Keep = 8;

    public readonly TerminalZone Hall;
    public readonly Turn Frame;
    private readonly int _w, _d;
    private readonly float _x0, _z0;
    private readonly byte[] _c;
    private readonly int[] _taken, _solid, _ext;   // summed areas: anything / walls and rooms / the building's outside
    private readonly bool[] _way;                  // cells a way of full width passes over
    private bool _dirty = true, _wayDirty = true;
    private bool _sound;                           // every point is joined as it stands
    /// <summary>Points that must stay joined to each other: in front of doors, at the feet of escalators (frame coordinates).</summary>
    public readonly List<Vector2> Joined = [];

    public HallGrid(TerminalZone hall, Region outline)
    {
        Hall = hall;
        Frame = hall.Frame;
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        foreach (var piece in hall.Pieces)
            foreach (var p in piece.Outer)
            {
                var q = Frame.In(p);
                (x0, z0, x1, z1) = (Math.Min(x0, q.X), Math.Min(z0, q.Y), Math.Max(x1, q.X), Math.Max(z1, q.Y));
            }
        // the lattice of the frame, so two halls over each other share their cells
        _x0 = MathF.Floor(x0 / Cell - 2) * Cell;
        _z0 = MathF.Floor(z0 / Cell - 2) * Cell;
        _w = (int)MathF.Ceiling((x1 - _x0) / Cell) + 2;
        _d = (int)MathF.Ceiling((z1 - _z0) / Cell) + 2;
        _c = new byte[_w * _d];
        // a cell is floor when its corners are: a room on it never cuts a wall
        var hits = new byte[_c.Length];
        foreach (var (dx, dz) in new[] { (0f, 0f), (-0.24f, -0.24f), (0.24f, -0.24f), (-0.24f, 0.24f), (0.24f, 0.24f) })
        {
            var inside = new bool[_c.Length];
            foreach (var piece in hall.Pieces) Raster(piece, dx, dz, inside);
            for (int k = 0; k < hits.Length; k++) if (inside[k]) hits[k]++;
        }
        var building = new bool[_c.Length];
        Raster(outline, 0, 0, building);
        for (int k = 0; k < _c.Length; k++)
            if (hits[k] < 5) _c[k] = building[k] ? Outside : (byte)(Outside | Exterior);
        _way = new bool[_c.Length];
        _taken = new int[(_w + 1) * (_d + 1)];
        _solid = new int[_taken.Length];
        _ext = new int[_taken.Length];
    }

    /// <summary>The cells whose middle, moved a little, a region holds: its edges crossed row by row.</summary>
    private void Raster(Region r, float dx, float dz, bool[] inside)
    {
        var rows = new List<float>[_d];
        foreach (var (p, q) in r.Edges())
        {
            var (a, b) = (Frame.In(p), Frame.In(q));
            if (a.Y == b.Y) continue;
            if (a.Y > b.Y) (a, b) = (b, a);
            int j0 = Math.Max(0, (int)MathF.Floor((a.Y - dz - _z0) / Cell - 0.5f)), j1 = Math.Min(_d - 1, (int)MathF.Ceiling((b.Y - dz - _z0) / Cell - 0.5f));
            for (int j = j0; j <= j1; j++)
            {
                float z = _z0 + (j + 0.5f) * Cell + dz;
                if (z < a.Y || z >= b.Y) continue;
                (rows[j] ??= []).Add(a.X + (b.X - a.X) * (z - a.Y) / (b.Y - a.Y));
            }
        }
        for (int j = 0; j < _d; j++)
        {
            if (rows[j] is not { } xs) continue;
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int i0 = Math.Max(0, (int)MathF.Ceiling((xs[k] - dx - _x0) / Cell - 0.5f)), i1 = Math.Min(_w - 1, (int)MathF.Floor((xs[k + 1] - dx - _x0) / Cell - 0.5f));
                for (int i = i0; i <= i1; i++) inside[j * _w + i] = true;
            }
        }
    }

    private Vector2 At(int i, int j) => new(_x0 + (i + 0.5f) * Cell, _z0 + (j + 0.5f) * Cell);
    private int I(float x) => (int)MathF.Floor((x - _x0) / Cell + 1e-3f);
    private int J(float z) => (int)MathF.Floor((z - _z0) / Cell + 1e-3f);
    private (int I0, int J0, int I1, int J1) Cells(Rect r) =>
        (I(r.X0), J(r.Z0), (int)MathF.Ceiling((r.X1 - _x0) / Cell - 1e-3f), (int)MathF.Ceiling((r.Z1 - _z0) / Cell - 1e-3f));

    /// <summary>Floor nobody may build on: before a door, a gate's lounge.</summary>
    public void Reserve(Rect r) => Mark(r, Keep);
    /// <summary>Floor taken by something solid.</summary>
    public void Take(Rect r) => Mark(r, Block);

    /// <summary>The same for a rectangle in another frame (a lounge along an angled facade).</summary>
    public void Mark(Rect r, Turn frame, bool solid)
    {
        foreach (int k in Under(r, frame)) _c[k] |= solid ? Block : Keep;
        _dirty = true;
    }

    /// <summary>Keeps floor free for a while: the cells that were not kept before, for <see cref="Release"/>.</summary>
    public List<int> Hold(Rect r, Turn frame)
    {
        var held = Under(r, frame).Where(k => (_c[k] & Keep) == 0).Distinct().ToList();
        foreach (int k in held) _c[k] |= Keep;
        _dirty = true;
        return held;
    }

    public void Release(List<int> held)
    {
        foreach (int k in held) _c[k] &= unchecked((byte)~Keep);
        _dirty = true;
    }

    /// <summary>Whether a turned rectangle is floor nothing stands on or is kept for.</summary>
    public bool Empty(Rect r, Turn frame)
    {
        foreach (int k in Under(r, frame)) if (_c[k] != 0) return false;
        return true;
    }

    /// <summary>Whether nothing solid stands on a turned rectangle (it may be kept free, or run past the wall).</summary>
    public bool Unbuilt(Rect r, Turn frame, bool kept = true)
    {
        int bits = kept ? Block : Block | Keep;
        foreach (int k in Under(r, frame)) if ((_c[k] & bits) != 0) return false;
        return true;
    }

    /// <summary>The cells whose middle a turned rectangle holds.</summary>
    private IEnumerable<int> Under(Rect r, Turn frame)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        foreach (var c in new Vector2[] { new(r.X0, r.Z0), new(r.X1, r.Z0), new(r.X1, r.Z1), new(r.X0, r.Z1) })
        {
            var q = Frame.In(frame.Out(c));
            (x0, z0, x1, z1) = (Math.Min(x0, q.X), Math.Min(z0, q.Y), Math.Max(x1, q.X), Math.Max(z1, q.Y));
        }
        int i0 = Math.Max(0, I(x0)), i1 = Math.Min(_w - 1, I(x1)), j0 = Math.Max(0, J(z0)), j1 = Math.Min(_d - 1, J(z1));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (r.Holds(frame.In(Frame.Out(At(i, j))))) yield return j * _w + i;
    }

    private void Mark(Rect r, byte bit)
    {
        var (i0, j0, i1, j1) = Cells(r);
        for (int j = Math.Max(0, j0); j < Math.Min(_d, j1); j++)
            for (int i = Math.Max(0, i0); i < Math.Min(_w, i1); i++) _c[j * _w + i] |= bit;
        _dirty = true;
    }

    private void Sum()
    {
        if (!_dirty) return;
        _dirty = false;
        _wayDirty = true;
        int s = _w + 1;
        for (int j = 0; j < _d; j++)
            for (int i = 0; i < _w; i++)
            {
                byte c = _c[j * _w + i];
                int k = (j + 1) * s + i + 1;
                _taken[k] = (c != 0 ? 1 : 0) + _taken[k - 1] + _taken[k - s] - _taken[k - s - 1];
                _solid[k] = ((c & (Outside | Block)) != 0 ? 1 : 0) + _solid[k - 1] + _solid[k - s] - _solid[k - s - 1];
                _ext[k] = ((c & Exterior) != 0 ? 1 : 0) + _ext[k - 1] + _ext[k - s] - _ext[k - s - 1];
            }
    }

    private int Count(int[] sum, int i0, int j0, int i1, int j1)
    {
        i0 = Math.Clamp(i0, 0, _w); i1 = Math.Clamp(i1, 0, _w); j0 = Math.Clamp(j0, 0, _d); j1 = Math.Clamp(j1, 0, _d);
        if (i1 <= i0 || j1 <= j0) return 0;
        int s = _w + 1;
        return sum[j1 * s + i1] - sum[j0 * s + i1] - sum[j1 * s + i0] + sum[j0 * s + i0];
    }

    public bool Free(Rect r)
    {
        Sum();
        var (i0, j0, i1, j1) = Cells(r);
        return i0 >= 0 && j0 >= 0 && i1 <= _w && j1 <= _d && Count(_taken, i0, j0, i1, j1) == 0;
    }

    /// <summary>Whether something solid is on it; what is outside the hall is not.</summary>
    public bool Holds(Rect r)
    {
        var (i0, j0, i1, j1) = Cells(r);
        for (int j = Math.Max(0, j0); j < Math.Min(_d, j1); j++)
            for (int i = Math.Max(0, i0); i < Math.Min(_w, i1); i++)
                if ((_c[j * _w + i] & Block) != 0) return true;
        return false;
    }

    /// <summary>Whether it is floor with nothing solid on it (it may be kept free).</summary>
    public bool Open(Rect r)
    {
        Sum();
        var (i0, j0, i1, j1) = Cells(r);
        return i0 >= 0 && j0 >= 0 && i1 <= _w && j1 <= _d && Count(_solid, i0, j0, i1, j1) == 0;
    }

    /// <summary>
    /// The best place for a room <paramref name="w"/> across its front and <paramref name="d"/> deep, or null: its frame (at
    /// its middle, front +z). <paramref name="near"/> pulls it, <paramref name="glass"/> is what standing in front of the
    /// outside glass costs. It keeps away from <paramref name="apart"/>, and is never nearer to one than <paramref name="least"/>.
    /// </summary>
    public Turn? Place(float w, float d, Vector2? near, float pull, float glass, IReadOnlyList<Vector2>? apart = null, float lean = 1, float least = 0)
    {
        // the best sixteen in order: hundreds of thousands of places come by, most of them a hair better than the one beside
        var best = new (float Score, Rect R, int Quarter, Vector2 Mid)[16];
        int count = 0;
        Scan(w, d, near, pull, glass, apart, lean, (score, r, q) =>
        {
            if (count == 16 && score <= best[15].Score) return;
            // near copies of one place teach nothing: keep the better
            var mid = r.Center;
            if (least > 0 && apart != null) foreach (var a in apart) if (mid.DistanceTo(a) < least) return;
            int same = 0;
            while (same < count && !(best[same].Quarter == q && best[same].Mid.DistanceTo(mid) < 3)) same++;
            if (same < count && best[same].Score >= score) return;
            // it takes the copy's place, or a new one (the last one's when all are taken), and moves up past the lesser ones
            int at = same < count ? same : count < 16 ? count++ : 15;
            for (; at > 0 && score > best[at - 1].Score; at--) best[at] = best[at - 1];
            best[at] = (score, r, q, mid);
        });
        bool[]? main = null;
        for (int n = 0; n < count; n++)
        {
            var (_, r, q, _) = best[n];
            if (!Joins(r) || !Passable(r)) continue;
            // and its own front is on the floor everything else is on
            main ??= Main();
            var front = r.Center + q switch { 0 => new Vector2(0, r.D / 2 + 1.6f), 1 => new(r.W / 2 + 1.6f, 0), 2 => new(0, -r.D / 2 - 1.6f), _ => new(-r.W / 2 - 1.6f, 0) };
            if (main.Length > 0 && (Near(_way, front) is var k && (k < 0 || !main[k]) || !Leads(r, front))) continue;
            return new Turn(Frame.Out(r.Center), Frame.Yaw + q * MathF.PI / 2);
        }
        return null;
    }

    /// <summary>Whether one still gets from the points to join to a room's front once the room stands there: not to a pocket it closes itself.</summary>
    private bool Leads(Rect r, Vector2 front)
    {
        var (i0, j0, i1, j1) = Cells(r.Grow(Way / 2 - Cell));
        if (Harmless((i0, j0, i1, j1))) return true;
        var pass = (bool[])_way.Clone();
        for (int j = Math.Max(0, j0); j < Math.Min(_d, j1); j++)
            for (int i = Math.Max(0, i0); i < Math.Min(_w, i1); i++) pass[j * _w + i] = false;
        int at = Near(pass, front);
        if (at < 0) return false;
        var seen = new bool[pass.Length];
        Flood(pass, seen, at);
        for (int k = 0; k < Joined.Count; k++)
            if (!_tight.Contains(k) && Near(pass, Joined[k]) is >= 0 and var p) return seen[p];
        return true;
    }

    /// <summary>The wide floor the points to join are on; empty when there is nothing to join.</summary>
    private bool[] Main()
    {
        Ways();
        for (int k = 0; k < Joined.Count; k++)
        {
            if (_tight.Contains(k) || Near(_way, Joined[k]) is not (>= 0 and var at)) continue;
            var seen = new bool[_way.Length];
            Flood(_way, seen, at);
            return seen;
        }
        return [];
    }

    /// <summary>
    /// Up to <paramref name="n"/> places for a small thing at once, the best first; <paramref name="put"/> takes each one's
    /// floor before the next is looked at.
    /// </summary>
    public void Scatter(float w, float d, int n, float glass, Action<Turn> put)
    {
        var all = new List<(float Score, Rect R, int Quarter)>();
        Scan(w, d, null, 0, glass, null, 1, (score, r, q) => all.Add((score, r, q)));
        var order = Enumerable.Range(0, all.Count).OrderByDescending(i => all[i].Score).ThenBy(i => i);
        foreach (int i in order)
        {
            if (n == 0) return;
            var (_, r, q) = all[i];
            // only where it plainly parts nothing: a small thing is not worth walking the hall for
            if (!Empty(r, Frame)) continue;
            Ways();
            if (!Harmless(Cells(r.Grow(Way / 2 - Cell)))) continue;
            put(new Turn(Frame.Out(r.Center), Frame.Yaw + q * MathF.PI / 2));
            n--;
        }
    }

    private void Scan(float w, float d, Vector2? near, float pull, float glass, IReadOnlyList<Vector2>? apart, float lean, Action<float, Rect, int> found)
    {
        Sum();
        float reach = MathF.Sqrt((_w * _w + _d * _d) * Cell * Cell);
        for (int q = 0; q < 4; q++)
        {
            // front +z, +x, -z, -x
            bool turned = q % 2 == 1;
            float rw = turned ? d : w, rd = turned ? w : d;
            int cw = (int)MathF.Round(rw / Cell), cd = (int)MathF.Round(rd / Cell), cf = (int)(Way / Cell);
            for (int j = q == 2 ? cf : 0; j + cd + (q == 0 ? cf : 0) <= _d; j++)
                for (int i = q == 3 ? cf : 0; i + cw + (q == 1 ? cf : 0) <= _w; i++)
                {
                    // nothing holds a taken column: on to the first place past it
                    if (Count(_taken, i + cw - 1, j, i + cw, j + cd) != 0) { i += cw - 1; continue; }
                    if (Count(_taken, i, j, i + cw, j + cd) != 0) continue;
                    // open floor before the front
                    int fr = q switch
                    {
                        0 => Count(_solid, i, j + cd, i + cw, j + cd + cf),
                        1 => Count(_solid, i + cw, j, i + cw + cf, j + cd),
                        2 => Count(_solid, i, j - cf, i + cw, j),
                        _ => Count(_solid, i - cf, j, i, j + cd),
                    };
                    if (fr != 0) continue;
                    float score = 0;
                    // leaning on walls and other rooms: the back counts most
                    if (Count(_solid, i - 4, j - 4, i + cw + 4, j + cd + 4) != 0)
                    {
                        float up = Count(_solid, i, j - 1, i + cw, j) / (float)cw, down = Count(_solid, i, j + cd, i + cw, j + cd + 1) / (float)cw;
                        float left = Count(_solid, i - 1, j, i, j + cd) / (float)cd, right = Count(_solid, i + cw, j, i + cw + 1, j + cd) / (float)cd;
                        float back = q switch { 0 => up, 1 => left, 2 => down, _ => right };
                        score = lean * (back * 2 + (up + down + left + right - back) * 0.7f);
                        // a strip too narrow to walk behind it is lost floor
                        int gap = q switch
                        {
                            0 => Count(_solid, i, j - 4, i + cw, j - 1), 1 => Count(_solid, i - 4, j, i - 1, j + cd),
                            2 => Count(_solid, i, j + cd + 1, i + cw, j + cd + 4), _ => Count(_solid, i + cw + 1, j, i + cw + 4, j + cd),
                        };
                        if (back < 0.2f && gap > 0) score -= 1.2f * lean;
                        float ext = Count(_ext, i - 2, j - 2, i + cw + 2, j + cd + 2) / (float)(2 * (cw + cd));
                        score -= glass * Math.Min(1, ext);
                    }
                    var mid = new Vector2(_x0 + (i + cw / 2f) * Cell, _z0 + (j + cd / 2f) * Cell);
                    if (near is { } n) score -= pull * mid.DistanceTo(n) / reach;
                    if (apart != null) foreach (var a in apart) score -= 3f * Math.Max(0, 1 - mid.DistanceTo(a) / 60f);
                    found(score, new Rect(_x0 + i * Cell, _z0 + j * Cell, _x0 + (i + cw) * Cell, _z0 + (j + cd) * Cell), q);
                }
        }
    }

    /// <summary>
    /// The middle of the hall's barest floor (#3374): where a thing of <paramref name="w"/> by <paramref name="d"/> stands farthest from every wall, room and
    /// thing, its frame along the hall, or null when all of it has something within <paramref name="least"/> metres.
    /// </summary>
    /// <param name="kept">Floor kept free (a gate's lounge) counts as something.</param>
    public Turn? Amid(float w, float d, float least, bool kept)
    {
        int bits = kept ? Outside | Block | Keep : Outside | Block;
        // how far each cell is from the nearest that is not bare: there and back over the lattice, whose rim is outside
        var far = new float[_c.Length];
        for (int k = 0; k < far.Length; k++) far[k] = (_c[k] & bits) != 0 ? 0 : float.MaxValue;
        const float across = 1.41421356f * Cell;
        for (int j = 1; j < _d - 1; j++)
            for (int i = 1; i < _w - 1; i++)
                if (j * _w + i is var k && far[k] > 0) far[k] = Math.Min(far[k], Math.Min(Math.Min(far[k - 1], far[k - _w]) + Cell, Math.Min(far[k - _w - 1], far[k - _w + 1]) + across));
        for (int j = _d - 2; j > 0; j--)
            for (int i = _w - 2; i > 0; i--)
                if (j * _w + i is var k && far[k] > 0) far[k] = Math.Min(far[k], Math.Min(Math.Min(far[k + 1], far[k + _w]) + Cell, Math.Min(far[k + _w + 1], far[k + _w - 1]) + across));
        Sum();
        float best = least;
        Vector2? at = null;
        for (int k = 0; k < far.Length; k++)
        {
            if (far[k] < best || at != null && far[k] <= best) continue;
            // a corner between four cells: whole cells under what is a whole number of metres wide
            var p = new Vector2(_x0 + k % _w * Cell, _z0 + k / _w * Cell);
            var r = new Rect(p.X - w / 2, p.Y - d / 2, p.X + w / 2, p.Y + d / 2);
            if (!Free(r) || !Joins(r)) continue;
            (best, at) = (far[k], p);
        }
        return at is { } m ? new Turn(Frame.Out(m), Frame.Yaw) : null;
    }

    /// <summary>Whether every point of <see cref="Joined"/> still reaches the others with this rectangle taken too.</summary>
    public bool Joins(params Rect[] extra)
    {
        if (Joined.Count < 2) return true;
        Ways();
        var ex = extra.Select(e => Cells(e.Grow(Way / 2 - Cell))).ToArray();
        if (_sound && (ex.Length == 0 || ex.Length == 1 && Harmless(ex[0]))) return true;
        var pass = (bool[])_way.Clone();
        foreach (var (i0, j0, i1, j1) in ex)
            for (int j = Math.Max(0, j0); j < Math.Min(_d, j1); j++)
                for (int i = Math.Max(0, i0); i < Math.Min(_w, i1); i++) pass[j * _w + i] = false;
        var points = Joined.Select(p => Near(pass, p)).ToArray();
        // a point with no wide floor near it now had none before either (a narrow end): it does not decide
        int first = -1;
        for (int k = 0; k < points.Length && first < 0; k++) if (points[k] >= 0 && !_tight.Contains(k)) first = k;
        if (first < 0) return false;
        var seen = new bool[pass.Length];
        Flood(pass, seen, points[first]);
        for (int k = 0; k < points.Length; k++)
            if (!_tight.Contains(k) && (points[k] < 0 || !seen[points[k]])) return false;
        if (ex.Length == 0) _sound = true;
        return true;
    }

    /// <summary>
    /// Whether the points in narrow ends (<see cref="Settle"/>) are still come to with a rectangle taken: no room closes a narrow pier, nor leaves a
    /// slit beside itself for a way. (What is joined by wide floor is <see cref="Joins"/>'s.)
    /// </summary>
    private bool Passable(Rect r)
    {
        if (_tight.Count == 0) return true;
        Sum();
        var (i0, j0, i1, j1) = Cells(r.Grow(Cell));
        var narrow = new bool[_c.Length];
        for (int j = 0; j < _d; j++)
            for (int i = 0; i < _w; i++) narrow[j * _w + i] = (_c[j * _w + i] & (Outside | Block)) == 0 && Count(_solid, i - 1, j - 1, i + 2, j + 2) == 0;
        var left = (bool[])narrow.Clone();
        for (int j = Math.Max(0, j0); j < Math.Min(_d, j1); j++)
            for (int i = Math.Max(0, i0); i < Math.Min(_w, i1); i++) left[j * _w + i] = false;
        // joined now, joined then
        int from = Enumerable.Range(0, Joined.Count).FirstOrDefault(k => !_tight.Contains(k) && Near(narrow, Joined[k]) >= 0, _tight.Min());
        int now = Near(narrow, Joined[from]), then = Near(left, Joined[from]);
        if (now < 0) return true;
        if (then < 0) return false;
        var (before, after) = (new bool[_c.Length], new bool[_c.Length]);
        Flood(narrow, before, now);
        Flood(left, after, then);
        foreach (int k in _tight)
            if (Near(narrow, Joined[k]) is >= 0 and var a && before[a] && !(Near(left, Joined[k]) is >= 0 and var b && after[b])) return false;
        return true;
    }

    /// <summary>The open cell nearest a point, within 4 m, or -1.</summary>
    private int Near(bool[]? pass, Vector2 p)
    {
        int pi = I(p.X), pj = J(p.Y), best = -1, bestD = 65;
        for (int j = Math.Max(0, pj - 8); j <= Math.Min(_d - 1, pj + 8); j++)
            for (int i = Math.Max(0, pi - 8); i <= Math.Min(_w - 1, pi + 8); i++)
            {
                int dd = (i - pi) * (i - pi) + (j - pj) * (j - pj);
                int k = j * _w + i;
                if ((pass?[k] ?? (_c[k] & (Outside | Block)) == 0) && dd < bestD) { bestD = dd; best = j * _w + i; }
            }
        return best;
    }

    private void Flood(bool[] pass, bool[] seen, int from)
    {
        // (the lattice has two empty cells all round, so a neighbour is always in it)
        var stack = new Stack<int>();
        seen[from] = true;
        stack.Push(from);
        Span<int> steps = [1, -1, _w, -_w];
        while (stack.TryPop(out int c))
            foreach (int s in steps)
            {
                int k = c + s;
                if (k < 0 || k >= pass.Length || !pass[k] || seen[k]) continue;
                seen[k] = true;
                stack.Push(k);
            }
    }

    /// <summary>Forgets the points no <see cref="Way"/> reaches in the hall as it stands (a narrow corner's door): the most points joined to each other stay.</summary>
    public void Settle()
    {
        _tight.Clear();
        _sound = false;
        Ways();
        var points = Joined.Select(p => Near(_way, p)).ToArray();
        var left = Enumerable.Range(0, points.Length).Where(k => points[k] >= 0).ToList();
        List<int> most = [];
        while (left.Count > most.Count)
        {
            var seen = new bool[_way.Length];
            Flood(_way, seen, points[left[0]]);
            var met = left.Where(k => seen[points[k]]).ToList();
            left.RemoveAll(met.Contains);
            if (met.Count > most.Count) most = met;
        }
        for (int k = 0; k < points.Length; k++) if (!most.Contains(k)) _tight.Add(k);
        _sound = true;
    }

    private readonly HashSet<int> _tight = [];

    /// <summary>
    /// Where the way in from a point first comes to wide floor (a room could stand there), walked over floor; null when it
    /// never does. <paramref name="exits"/> are ways on to other halls, <paramref name="met"/> the first of them come to.
    /// <paramref name="keep"/> keeps the way walked free.
    /// </summary>
    public Vector2? Mouth(Vector2 from, IReadOnlyList<Vector2> exits, out int met, bool keep = false)
    {
        const int clear = 6;
        met = -1;
        Sum();
        int start = Near(null, Frame.In(from));
        if (start < 0) return null;
        var before = new int[_c.Length];   // the cell each was come to from, one up; 0 = not yet
        var queue = new Queue<int>();
        before[start] = start + 1;
        queue.Enqueue(start);
        while (queue.TryDequeue(out int c))
        {
            int i = c % _w, j = c / _w;
            if (Count(_solid, i - clear, j - clear, i + clear + 1, j + clear + 1) == 0)
            {
                for (int k = c; keep; k = before[k] - 1)
                {
                    for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++) if (k + a * _w + b is var n && n >= 0 && n < _c.Length) _c[n] |= Keep;
                    if (before[k] == k + 1) break;
                }
                _dirty |= keep;
                return Frame.Out(At(i, j));
            }
            for (int e = 0; e < exits.Count && met < 0; e++) if (Frame.Out(At(i, j)).DistanceTo(exits[e]) < 1.5f) met = e;
            foreach (int k in new[] { c + 1, c - 1, c + _w, c - _w })
                if (k >= 0 && k < before.Length && before[k] == 0 && (_c[k] & (Outside | Block)) == 0) { before[k] = c + 1; queue.Enqueue(k); }
        }
        return null;
    }

    private void Ways()
    {
        Sum();
        if (!_wayDirty) return;
        _wayDirty = false;
        int r = (int)(Way / Cell / 2);
        for (int j = 0; j < _d; j++)
            for (int i = 0; i < _w; i++)
                _way[j * _w + i] = (_c[j * _w + i] & (Outside | Block)) == 0 && Count(_solid, i - r + 1, j - r + 1, i + r, j + r) == 0;
    }

    /// <summary>
    /// Whether taking a rectangle cannot part anything: no point to join is by it, and the open cells round it are one
    /// stretch, so every way through it has a way round.
    /// </summary>
    private bool Harmless((int I0, int J0, int I1, int J1) e)
    {
        foreach (var p in Joined)
        {
            int pi = I(p.X), pj = J(p.Y);
            if (pi >= e.I0 - 10 && pi <= e.I1 + 10 && pj >= e.J0 - 10 && pj <= e.J1 + 10) return false;
        }
        int runs = 0;
        bool Open(int i, int j) => i >= 0 && j >= 0 && i < _w && j < _d && _way[j * _w + i];
        bool first = Open(e.I0 - 1, e.J0 - 1), last = first;
        void Step(int i, int j) { bool o = Open(i, j); if (o && !last) runs++; last = o; }
        for (int i = e.I0; i <= e.I1; i++) Step(i, e.J0 - 1);
        for (int j = e.J0; j <= e.J1; j++) Step(e.I1, j);
        for (int i = e.I1 - 1; i >= e.I0 - 1; i--) Step(i, e.J1);
        for (int j = e.J1 - 1; j >= e.J0 - 1; j--) Step(e.I0 - 1, j);
        return runs <= 1;
    }

    /// <summary>Floor cells, and of them the ones with nothing built on.</summary>
    public (float Floor, float Built) Areas()
    {
        int floor = 0, built = 0;
        foreach (byte c in _c)
        {
            if ((c & Outside) != 0) continue;
            floor++;
            if ((c & Block) != 0) built++;
        }
        return (floor * Cell * Cell, built * Cell * Cell);
    }

    public Rect Bounds => new(_x0, _z0, _x0 + _w * Cell, _z0 + _d * Cell);
}
