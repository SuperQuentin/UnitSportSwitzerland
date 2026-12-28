using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What a service vehicle may drive on besides aprons: taxiways anyway (it keeps off them where it can), a runway only when it is free.</summary>
public enum ServiceReach : byte { Apron, Runway }

/// <summary>
/// The whole airport as its own vehicles drive it (#2818): buses, fire engines, the follow-me car, ploughs. A grid over aprons, taxiways and
/// runways without the buildings and the aircraft on their stands, the shortest way over it, and that way as a vehicle can drive it. In the
/// airport's plane: a <see cref="RampPose"/>'s X is east, Y north, its heading clockwise from north. Whole numbers and
/// <see cref="PlanMath"/> decide, so every peer finds the same ways. One thread at a time.
/// </summary>
public sealed class ServiceRoads
{
    public const float Cell = 4;
    private const byte None = 0, Apron = 1, Taxiway = 2, Near = 3, Runway = 4;
    /// <summary>A taxiway so near a runway's middle belongs to it: whoever has no leave to enter stays out, m.</summary>
    private const double Strip = 75;
    /// <summary>Kept from walls and from aircraft on their stands by a vehicle's middle, m.</summary>
    private const double FromWall = 3.5, FromAircraft = 3;
    /// <summary>Half the foot of a floodlight mast, m.</summary>
    public const float Mast = 0.6f;
    /// <summary>What drives keeps so far right of the middle of its way: two that meet pass each other, m.</summary>
    private const float KeepRight = 2.3f;

    public AirportSite Site { get; }
    private readonly double _x0, _y0;
    private readonly int _w, _h;
    private readonly byte[] _kind, _room;
    private readonly bool[] _shut, _line;
    /// <summary>Of a cell that is shut by aircraft on stands and by nothing else, which.</summary>
    private readonly Dictionary<int, List<int>> _by = new();
    /// <summary>The stand that who asks now goes to: it and those that cannot be used together with it are taken as empty.</summary>
    private string? _but;
    private struct Step { public int Cost, From, Seen; }
    private readonly Step[] _steps;
    /// <summary>Which piece of open ground a cell belongs to, without and with the runways: between two pieces there is no way.</summary>
    private readonly int[][] _piece = [[], []];
    private int _round;

    /// <summary>Something solid: of a stand's aircraft (<see cref="Stand"/> its index) or of a building (−1).</summary>
    private readonly record struct Solid(RampBox Box, int Stand, float Low)
    {
        public readonly float Reach = Box.Reach;
    }
    private readonly List<Solid> _solids = [];
    private readonly Dictionary<(int, int), List<int>> _near = new();
    /// <summary>No solid is nearer to any place in a cell, m; not above <see cref="ClearMost"/>.</summary>
    private readonly float[] _clear;
    private const float ClearMost = 16;
    private const float Hash = 32;

    public ServiceRoads(AirportSite site, IEnumerable<SitePoint>? also = null)
    {
        Site = site;
        var all = site.Aprons.SelectMany(a => a.Area.Outer).Concat(site.Taxi.Nodes.Select(n => n.At)).Concat(site.Runways.SelectMany(r => new[] { r.A.At, r.B.At })).Concat(site.Stands.Select(s => s.At)).Concat(also ?? []).DefaultIfEmpty(default).ToList();
        _x0 = Math.Floor(all.Min(p => p.X)) - 60;
        _y0 = Math.Floor(all.Min(p => p.Y)) - 60;
        _w = (int)((all.Max(p => p.X) + 60 - _x0) / Cell) + 1;
        _h = (int)((all.Max(p => p.Y) + 60 - _y0) / Cell) + 1;
        int n = _w * _h;
        (_kind, _room, _shut, _line, _steps) = (new byte[n], new byte[n], new bool[n], new bool[n], new Step[n]);
        _clear = new float[n];
        Array.Fill(_clear, ClearMost);
        Pave();
        Build();
        Clearances();
    }

    /// <summary>The same roads with all that stands there now, for another worker; what was found is not copied.</summary>
    public ServiceRoads Copy() => new(this);

    private ServiceRoads(ServiceRoads o)
    {
        (Site, _x0, _y0, _w, _h) = (o.Site, o._x0, o._y0, o._w, o._h);
        // what is paved and which piece it is of stays as it is
        (_kind, _line, _piece[0], _piece[1]) = (o._kind, o._line, o._piece[0], o._piece[1]);
        (_room, _shut, _clear, _steps) = ((byte[])o._room.Clone(), (bool[])o._shut.Clone(), (float[])o._clear.Clone(), new Step[o._steps.Length]);
        _solids = [.. o._solids];
        _near = o._near.ToDictionary(n => n.Key, n => n.Value.ToList());
        _by = o._by.ToDictionary(b => b.Key, b => b.Value.ToList());
    }

    // ---- the ground -----------------------------------------------------------------------------------

    private int X(double x) => (int)Math.Floor((x - _x0) / Cell);
    private int Y(double y) => (int)Math.Floor((y - _y0) / Cell);
    private int Index(Vector2 p)
    {
        int x = X(p.X), y = Y(p.Y);
        return x < 0 || y < 0 || x >= _w || y >= _h ? -1 : y * _w + x;
    }
    private Vector2 Middle(int i) => new((float)(_x0 + (i % _w + 0.5) * Cell), (float)(_y0 + (i / _w + 0.5) * Cell));
    private static Vector2 V(SitePoint p) => new((float)Math.Round(p.X, 3), (float)Math.Round(p.Y, 3));
    /// <summary>A place of the airport's network as a pose: metres, degrees from north.</summary>
    public static RampPose Pose(SitePoint at, double heading) => new(V(at), RampPose.Wrap((float)Math.Round(heading * Math.PI / 180, 5)));

    /// <summary>The cells whose middle lies in a ring.</summary>
    private void Fill(IReadOnlyList<SitePoint> ring, Action<int> set)
    {
        if (ring.Count < 3) return;
        var cuts = new List<double>();
        for (int y = Math.Max(0, Y(ring.Min(p => p.Y))); y <= Math.Min(_h - 1, Y(ring.Max(p => p.Y))); y++)
        {
            double at = _y0 + (y + 0.5) * Cell;
            cuts.Clear();
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                if (a.Y > at != b.Y > at) cuts.Add(a.X + (at - a.Y) / (b.Y - a.Y) * (b.X - a.X));
            }
            cuts.Sort();
            for (int k = 0; k + 1 < cuts.Count; k += 2)
                for (int x = Math.Max(0, (int)Math.Ceiling((cuts[k] - _x0) / Cell - 0.5)); x < _w && _x0 + (x + 0.5) * Cell <= cuts[k + 1]; x++) set(y * _w + x);
        }
    }

    /// <summary>The cells whose middle is nearer to a line than <paramref name="half"/>.</summary>
    private void Along(SitePoint a, SitePoint b, double half, Action<int> set)
    {
        for (int y = Math.Max(0, Y(Math.Min(a.Y, b.Y) - half)); y <= Math.Min(_h - 1, Y(Math.Max(a.Y, b.Y) + half)); y++)
            for (int x = Math.Max(0, X(Math.Min(a.X, b.X) - half)); x <= Math.Min(_w - 1, X(Math.Max(a.X, b.X) + half)); x++)
            {
                var p = new SitePoint(_x0 + (x + 0.5) * Cell, _y0 + (y + 0.5) * Cell);
                if (SiteGeometry.Project(p, a, b).At.DistanceTo(p) <= half) set(y * _w + x);
            }
    }

    private void Pave()
    {
        foreach (var e in Site.Taxi.Edges)
        {
            if (e.Kind == TaxiEdgeKind.Runway) continue;
            var line = new List<SitePoint> { Site.Taxi.Nodes[e.A].At };
            line.AddRange(e.Via);
            line.Add(Site.Taxi.Nodes[e.B].At);
            for (int i = 0; i + 1 < line.Count; i++)
            {
                Along(line[i], line[i + 1], Math.Max(Cell, e.Width / 2 - 1), c => _kind[c] = Taxiway);
                if (e.Kind != TaxiEdgeKind.LeadIn) Along(line[i], line[i + 1], 6, c => _line[c] = true);
            }
        }
        foreach (var r in Site.Runways)
        {
            Along(r.A.At, r.B.At, Strip, c => { if (_kind[c] == Taxiway) _kind[c] = Near; });
            Along(r.A.At, r.B.At, Math.Max(Cell, r.Width / 2 - 1), c => _kind[c] = Runway);
        }
        foreach (var a in Site.Aprons)
        {
            var holes = new HashSet<int>();
            foreach (var h in a.Area.Holes) Fill(h, c => holes.Add(c));
            Fill(a.Area.Outer, c => { if (_kind[c] != Runway && !holes.Contains(c)) _kind[c] = Apron; });
        }
        // where an aircraft stands it is paved, though an apron's outline often ends before
        foreach (var s in Site.Stands)
        {
            var t = RampYard.Largest(s.Size);
            var ahead = SitePoint.Dir(s.Heading);
            Along(s.At + ahead * 12, s.At - ahead * (t.Length + 6), t.Span / 2 + 6, c => { if (_kind[c] is None or Taxiway) _kind[c] = Apron; });
        }
    }

    private void Build()
    {
        foreach (var outline in Site.Terminals.Select(t => t.Outline).Concat(Site.Buildings.Select(b => b.Outline)))
        {
            var ring = outline.Outer;
            Fill(ring, c => _shut[c] = true);
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                if (a.DistanceTo(b) < 0.05) continue;
                Along(a, b, FromWall, c => _shut[c] = true);
                var (p, q) = (V(a), V(b));
                Add(new Solid(new RampBox((p + q) / 2, (q - p).Normalized(), p.DistanceTo(q) / 2, 0.1f), -1, 0));
            }
        }
        foreach (var m in Airfield.AirfieldLights.MastsOf(Site))
        {
            var foot = new RampBox(Pose(m.At, m.Heading), Mast, Mast, 2 * Mast);
            Add(new Solid(foot, -1, 0));
            // wide of them, or a line passes where a bus cannot turn
            Within(foot, 5.5f, c => _shut[c] = true);
        }
        for (int n = 0; n < Site.Stands.Count; n++)
        {
            int i = n;
            var s = Site.Stands[i];
            var t = RampYard.Largest(s.Size);
            var p = Pose(s.At, s.Heading).Move(-t.Wheelbase);
            foreach (var b in RampBody.Of(t).Boxes)
            {
                var box = new RampBox(p.Move(b.Box.At.Y, b.Box.At.X).At, p.Ahead, b.Box.Half, b.Box.Across);
                Add(new Solid(box, i, b.Low));
                Within(box, (float)FromAircraft, c =>
                {
                    if (_shut[c] && !_by.ContainsKey(c)) return;   // a wall
                    _shut[c] = true;
                    if (!_by.TryGetValue(c, out var l)) _by[c] = l = [];
                    if (!l.Contains(i)) l.Add(i);
                });
            }
        }
    }

    /// <summary>
    /// Whether something that is kept (<see cref="Keep"/>) here would cut ground that hangs together now into pieces with no way between them. A corner of
    /// a few cells that is left over does not count.
    /// </summary>
    public bool Cuts(RampBox box)
    {
        const int corner = 5;
        var prices = Prices(ServiceReach.Apron, false);
        var gone = new HashSet<int>();
        Within(box, (float)FromWall, c => { if (prices[c] > 0) gone.Add(c); });
        var rim = new HashSet<int>();
        void Round(int i, Action<int> with)
        {
            var (y, x) = Math.DivRem(i, _w);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (x + dx >= 0 && y + dy >= 0 && x + dx < _w && y + dy < _h && i + dy * _w + dx is var j && prices[j] > 0 && !gone.Contains(j)) with(j);
        }
        foreach (int c in gone) Round(c, j => rim.Add(j));
        int large = 0;
        var seen = new HashSet<int>();
        var next = new Queue<int>();
        while (rim.Count > 0)
        {
            int first = rim.Min(), before = seen.Count;
            rim.Remove(first);
            seen.Add(first);
            next.Clear();
            next.Enqueue(first);
            // the nearest first: most of the rim is met at once
            while (rim.Count > 0 && next.TryDequeue(out int i)) Round(i, j => { if (seen.Add(j)) { rim.Remove(j); next.Enqueue(j); } });
            if ((next.Count > 0 || seen.Count - before > corner) && ++large > 1) return true;
        }
        return false;
    }

    private void Within(RampBox box, float grow, Action<int> set)
    {
        float reach = box.Reach + grow;
        var wide = new RampBox(box.At, box.Along, box.Half + grow, box.Across + grow);
        for (int y = Math.Max(0, Y(box.At.Y - reach)); y <= Math.Min(_h - 1, Y(box.At.Y + reach)); y++)
            for (int x = Math.Max(0, X(box.At.X - reach)); x <= Math.Min(_w - 1, X(box.At.X + reach)); x++)
                if (wide.Has(Middle(y * _w + x))) set(y * _w + x);
    }

    private void Add(Solid s)
    {
        int k = _solids.Count;
        _solids.Add(s);
        float reach = s.Box.Half + s.Box.Across, corner = Cell * 0.7072f + 0.01f, wide = s.Box.Reach + ClearMost + corner;
        for (int y = Math.Max(0, Y(s.Box.At.Y - wide)); y <= Math.Min(_h - 1, Y(s.Box.At.Y + wide)); y++)
            for (int x = Math.Max(0, X(s.Box.At.X - wide)); x <= Math.Min(_w - 1, X(s.Box.At.X + wide)); x++)
            {
                int i = y * _w + x;
                var d = Middle(i) - s.Box.At;
                float along = MathF.Max(0, MathF.Abs(d.Dot(s.Box.Along)) - s.Box.Half), across = MathF.Max(0, MathF.Abs(d.X * s.Box.Along.Y - d.Y * s.Box.Along.X) - s.Box.Across);
                _clear[i] = MathF.Min(_clear[i], MathF.Sqrt(along * along + across * across) - corner);
            }
        // along a long wall only the squares it touches
        for (int y = (int)MathF.Floor((s.Box.At.Y - reach) / Hash); y <= (int)MathF.Floor((s.Box.At.Y + reach) / Hash); y++)
            for (int x = (int)MathF.Floor((s.Box.At.X - reach) / Hash); x <= (int)MathF.Floor((s.Box.At.X + reach) / Hash); x++)
            {
                if (!s.Box.Touches(new RampBox(new Vector2((x + 0.5f) * Hash, (y + 0.5f) * Hash), Vector2.Down, Hash / 2, Hash / 2), 0.5f)) continue;
                if (!_near.TryGetValue((x, y), out var l)) _near[(x, y)] = l = [];
                l.Add(k);
            }
    }

    private void Clearances()
    {
        // 0 in what is shut, then 1, 2, 3 cells away from it
        for (int i = 0; i < _room.Length; i++) _room[i] = (byte)(_kind[i] == None || _shut[i] ? 0 : 4);
        for (byte d = 1; d < 4; d++)
            for (int i = 0; i < _room.Length; i++)
            {
                if (_room[i] != 4) continue;
                int x = i % _w, y = i / _w;
                if (x == 0 || y == 0 || x == _w - 1 || y == _h - 1 || _room[i - 1] == d - 1 || _room[i + 1] == d - 1 || _room[i - _w] == d - 1 || _room[i + _w] == d - 1) _room[i] = d;
            }
        Array.Clear(_prices);
        _turns.Clear();
        _lines.Clear();
        _enclosed.Clear();
        _but = null;
        _broad = false;
        foreach (var reach in new[] { ServiceReach.Apron, ServiceReach.Runway }) _piece[(int)reach] = Pieces(reach);
    }

    private int[] Pieces(ServiceReach reach)
    {
        var piece = new int[_kind.Length];
        var prices = Prices(reach, false);
        var next = new Stack<int>();
        int n = 0;
        for (int first = 0; first < piece.Length; first++)
        {
            if (piece[first] != 0 || prices[first] == 0) continue;
            piece[first] = ++n;
            next.Push(first);
            while (next.TryPop(out int i))
            {
                int x = i % _w, y = i / _w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (x + dx < 0 || y + dy < 0 || x + dx >= _w || y + dy >= _h) continue;
                        int j = i + dy * _w + dx;
                        if (piece[j] == 0 && prices[j] > 0) { piece[j] = n; next.Push(j); }
                    }
            }
        }
        return piece;
    }

    /// <summary>Opens a way over the grass to a place that has none mapped (a fire station's forecourt), as far as the next pavement.</summary>
    /// <param name="half">How wide the forecourt is to either side.</param>
    public void Join(RampPose from, float half, float most = 160)
    {
        if (Joins(from, half, most)) Clearances();
    }

    /// <summary>The same for many at once, which costs as much as for one.</summary>
    public void Join(IReadOnlyList<RampPose> from, float half, float most = 160)
    {
        bool any = false;
        foreach (var f in from) any |= Joins(f, half, most);
        if (any) Clearances();
    }

    private bool Joins(RampPose from, float half, float most)
    {
        // straight out first, then to the nearest pavement
        var at = from.Move(24).At;
        int best = -1;
        float near = most * most;
        for (int y = Math.Max(0, Y(at.Y - most)); y <= Math.Min(_h - 1, Y(at.Y + most)); y++)
            for (int x = Math.Max(0, X(at.X - most)), i = y * _w + x; x <= Math.Min(_w - 1, X(at.X + most)); x++, i++)
                if (_kind[i] is Apron or Taxiway && !_shut[i] && Middle(i).DistanceSquaredTo(at) is var d && d < near) (best, near) = (i, d);
        if (best < 0) return false;
        void Open(Vector2 a, Vector2 b, float wide) => Along(new SitePoint(a.X, a.Y), new SitePoint(b.X, b.Y), wide, c => { if (_kind[c] == None) _kind[c] = Apron; });
        for (float x = -half; x <= half + 0.1f; x += MathF.Max(1, half / 3)) Open(from.Move(0, x).At, from.Move(24, x).At, 5);
        Open(at, Middle(best), 9);
        return true;
    }

    /// <summary>What a vehicle would stand in or pass through; null: nothing. <paramref name="but"/>: a stand whose aircraft is looked at by who asks.</summary>
    public string? Hits(in RampBox box, float height, float gap = 0.25f, string? but = null)
    {
        float round = box.Reach, reach = round + gap;
        if (Index(box.At) is >= 0 and var at && _clear[at] > reach + 0.01f) return null;
        var empty = but == null ? null : EmptyWith(but);
        for (int y = (int)MathF.Floor((box.At.Y - reach) / Hash); y <= (int)MathF.Floor((box.At.Y + reach) / Hash); y++)
            for (int x = (int)MathF.Floor((box.At.X - reach) / Hash); x <= (int)MathF.Floor((box.At.X + reach) / Hash); x++)
            {
                if (!_near.TryGetValue((x, y), out var l)) continue;
                foreach (int k in l)
                {
                    var s = _solids[k];
                    float both = s.Reach + round + gap;
                    if ((box.At - s.Box.At).LengthSquared() > both * both || s.Low > height + 0.4f || s.Stand >= 0 && empty?.Contains(s.Stand) == true || !s.Box.Touches(box, gap)) continue;
                    return s.Stand < 0 ? "a building" : $"the aircraft on {Site.Stands[s.Stand].Id}";
                }
            }
        return null;
    }

    /// <summary>Whether it is paved here, a cell's error allowed; without leave a runway and what is near it is not.</summary>
    public bool Paved(Vector2 p, ServiceReach reach = ServiceReach.Apron)
    {
        int i = Index(p);
        if (i < 0) return false;
        bool Good(int c) => _kind[c] != None && (reach == ServiceReach.Runway || _kind[c] < Near);
        if (Good(i)) return true;
        int x = i % _w, y = i / _w;
        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                if (x + dx >= 0 && y + dy >= 0 && x + dx < _w && y + dy < _h && Good(i + dy * _w + dx)) return true;
        return false;
    }

    /// <summary>The runways whose strip a place lies in, paved or not.</summary>
    public IEnumerable<string> Strips(Vector2 p)
    {
        foreach (var r in Site.Runways)
        {
            var at = new SitePoint(p.X, p.Y);
            if (SiteGeometry.Project(at, r.A.At, r.B.At).At.DistanceTo(at) < Strip) yield return r.Id;
        }
    }

    /// <summary>A building that is not in the network, planned by rule.</summary>
    public void Block(RampBox box) => Block([box]);

    /// <summary>What stands there for good: nobody drives through it.</summary>
    public void Block(IReadOnlyList<RampBox> boxes)
    {
        foreach (var b in boxes) Add(new Solid(b, -1, 0));
        Keep(boxes);
    }

    /// <summary>The ways go round these from now on; who asks for one sees for himself that it is clear of them (they may be where it begins).</summary>
    public void Keep(IReadOnlyList<RampBox> boxes) => Shut(boxes);

    /// <summary>What <see cref="Undo"/> puts back: cells as they were, and what was found out before.</summary>
    private sealed record Trial(int Solids, float[] Clear, List<(int Cell, byte Room, bool Shut)> Cells, List<(int Cell, List<int> By)> By,
        Dictionary<(int, int, ServiceReach, bool, bool, string?), Found?> Lines, Dictionary<(ServiceReach, string?), List<System.Collections.BitArray>> Enclosed,
        Dictionary<(RampVehicle, RampPose, RampPose, ServiceReach, string?), List<RampArc>?> Turns);
    private readonly Stack<Trial> _trials = new();

    /// <summary><see cref="Block(IReadOnlyList{RampBox})"/> that <see cref="Undo"/> takes back.</summary>
    public void Try(IReadOnlyList<RampBox> boxes)
    {
        var (clear, lines, enclosed, turns, solids) = ((float[])_clear.Clone(), _lines, _enclosed, _turns, _solids.Count);
        (_lines, _enclosed, _turns) = (new(lines), enclosed.ToDictionary(e => e.Key, e => e.Value.ToList()), new(turns));
        foreach (var b in boxes) Add(new Solid(b, -1, 0));
        var (cells, by) = Shut(boxes);
        _trials.Push(new Trial(solids, clear, cells, by, lines, enclosed, turns));
    }

    /// <summary>Takes back what was tried last; false: there is nothing.</summary>
    public bool Undo()
    {
        if (!_trials.TryPop(out var t)) return false;
        foreach (var l in _near.Values) l.RemoveAll(k => k >= t.Solids);
        _solids.RemoveRange(t.Solids, _solids.Count - t.Solids);
        t.Clear.CopyTo(_clear, 0);
        Close();
        foreach (var (c, room, shut) in t.Cells) (_room[c], _shut[c]) = (room, shut);
        foreach (var (c, who) in t.By) _by[c] = who;
        if (t.By.Count > 0) _opened.Clear();
        Reprice(t.Cells);
        (_lines, _enclosed, _turns) = (t.Lines, t.Enclosed, t.Turns);
        return true;
    }

    /// <summary>
    /// Shuts the cells round boxes and counts anew only what is near them. Nothing gets cheaper, so what was found before and does not pass by is still
    /// the best, and where there was no way there is none: only the rest is forgotten.
    /// </summary>
    /// <returns>The cells that are others now, as they were.</returns>
    private (List<(int Cell, byte Room, bool Shut)> Cells, List<(int Cell, List<int> By)> By) Shut(IReadOnlyList<RampBox> boxes)
    {
        Close();
        var had = new Dictionary<int, (byte Room, bool Shut)>();
        var by = new List<(int Cell, List<int> By)>();
        var shut = new HashSet<int>();
        foreach (var b in boxes)
            Within(b, (float)FromWall, c =>
            {
                if (_by.Remove(c, out var who)) by.Add((c, who));
                if (_shut[c]) return;
                shut.Add(c);
                had[c] = (_room[c], false);
                (_shut[c], _room[c]) = (true, 0);
            });
        foreach (int c in shut)
        {
            var (y, x) = Math.DivRem(c, _w);
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = Math.Abs(dy) - 3; dx <= 3 - Math.Abs(dy); dx++)
                {
                    if (x + dx < 0 || y + dy < 0 || x + dx >= _w || y + dy >= _h) continue;
                    int i = c + dy * _w + dx, far = Math.Abs(dx) + Math.Abs(dy);
                    if (_room[i] <= far) continue;
                    had.TryAdd(i, (_room[i], _shut[i]));
                    _room[i] = (byte)far;
                }
        }
        if (by.Count > 0) _opened.Clear();
        var cells = had.Select(h => (h.Key, h.Value.Room, h.Value.Shut)).ToList();
        Reprice(cells);
        foreach (var key in _lines.Where(l => l.Value is { } f && Array.Exists(f.Cells, had.ContainsKey)).Select(l => l.Key).ToList()) _lines.Remove(key);
        // the longest vehicle, its nose or its tail
        const float reach = 14;
        var near = boxes.Select(b => new RampBox(b.At, b.Along, b.Half + reach, b.Across + reach)).ToList();
        foreach (var key in _turns.Where(t => t.Value != null && Passes(t.Key.Item2, t.Value)).Select(t => t.Key).ToList()) _turns.Remove(key);
        return (cells, by);

        bool Passes(RampPose p, List<RampArc> arcs)
        {
            foreach (var a in arcs)
            {
                int n = Math.Max(1, (int)(a.Length / 4));
                for (int i = 0; i <= n; i++) if (p.Drive(a.Length * a.Gear * i / n, a.Bend).At is var at) foreach (var b in near) if (b.Has(at)) return true;
                p = p.Drive(a.Length * a.Gear, a.Bend);
            }
            return false;
        }
    }

    /// <summary>No price is for one stand's visitors any more.</summary>
    private void Close()
    {
        for (int k = 0; k < _prices.Length; k++)
            if (_prices[k] is { But: { } but } had) { foreach (int i in Opened(but)) had.Of[i] = 0; _prices[k] = (had.Of, null); }
        _but = null;
    }

    private void Reprice(List<(int Cell, byte Room, bool Shut)> cells)
    {
        bool broad = _broad;
        for (int k = 0; k < _prices.Length; k++)
        {
            if (_prices[k] is not { } had) continue;
            _broad = (k & 4) != 0;
            foreach (var (i, _, _) in cells) had.Of[i] = _shut[i] ? (byte)0 : Price(i, (ServiceReach)(k & 1), (k & 2) != 0);
        }
        _broad = broad;
    }

    /// <summary>On an apron, away from the taxi lines: where something may wait.</summary>
    public bool Quiet(Vector2 p) => Index(p) is >= 0 and var i && _kind[i] == Apron && !_line[i] && !_shut[i];

    // ---- the way --------------------------------------------------------------------------------------

    private readonly Dictionary<string, HashSet<int>> _with = new(StringComparer.Ordinal);
    private HashSet<int> EmptyWith(string stand)
    {
        if (_with.TryGetValue(stand, out var had)) return had;
        var set = new HashSet<int>();
        var me = Site.Stands.FirstOrDefault(s => s.Id == stand);
        for (int i = 0; i < Site.Stands.Count; i++)
        {
            var o = Site.Stands[i];
            // the network does not say it of all: two whose aircraft would stand in each other are not used together either
            if (o == me || me?.Excludes?.Contains(o.Id) == true || o.Excludes?.Contains(stand) == true || me != null && o.At.DistanceTo(me.At) < 90 && Overlap(me, o)) set.Add(i);
        }
        return _with[stand] = set;
    }

    private static bool Overlap(SiteStand a, SiteStand b)
    {
        static List<RampBox> Boxes(SiteStand s)
        {
            var t = RampYard.Largest(s.Size);
            var p = Pose(s.At, s.Heading).Move(-t.Wheelbase);
            return [.. RampBody.Of(t).Boxes.Select(b => new RampBox(p.Move(b.Box.At.Y, b.Box.At.X).At, p.Ahead, b.Box.Half, b.Box.Across))];
        }
        var other = Boxes(b);
        return Boxes(a).Any(x => other.Any(y => x.Touches(y, 0)));
    }

    /// <summary>For one as broad as a plough: further from everything where it can.</summary>
    private bool _broad;

    /// <summary>What every cell costs, 0: closed; by reach, hurry and breadth, with the cells that are open for the stand of <see cref="_but"/>.</summary>
    private readonly (byte[] Of, string? But)?[] _prices = new (byte[], string?)?[8];
    private readonly Dictionary<string, int[]> _opened = new(StringComparer.Ordinal);

    private byte[] Prices(ServiceReach reach, bool hurry)
    {
        int k = (int)reach + (hurry ? 2 : 0) + (_broad ? 4 : 0);
        if (_prices[k] is not { } had)
        {
            // what is shut may have changed too
            _opened.Clear();
            var all = new byte[_kind.Length];
            for (int i = 0; i < all.Length; i++) if (!_shut[i]) all[i] = Price(i, reach, hurry);
            had = (all, null);
        }
        if (had.But != _but)
        {
            if (had.But != null) foreach (int i in Opened(had.But)) had.Of[i] = 0;
            if (_but != null) foreach (int i in Opened(_but)) had.Of[i] = Price(i, reach, hurry);
        }
        _prices[k] = (had.Of, _but);
        return had.Of;
    }

    /// <summary>The cells shut by nothing but the aircraft on stands that are empty with a stand.</summary>
    private int[] Opened(string but)
    {
        if (_opened.TryGetValue(but, out var had)) return had;
        var empty = EmptyWith(but);
        return _opened[but] = [.. _by.Where(b => b.Value.All(empty.Contains)).Select(b => b.Key)];
    }

    /// <summary>What a cell costs if it is not shut; 0: closed.</summary>
    private byte Price(int i, ServiceReach reach, bool hurry)
    {
        int k = _kind[i] switch { Apron => 10, Taxiway => hurry ? 10 : 26, Near or Runway => reach == ServiceReach.Runway ? hurry ? 10 : 30 : 0, _ => 0 };
        if (k == 0) return 0;
        if (_line[i] && !hurry) k += 8;
        return (byte)(k + _room[i] switch { 1 => _broad ? 160 : 24, 2 => _broad ? 50 : 10, 3 => _broad ? 10 : 3, _ => 0 });
    }

    private int Open(Vector2 p, ServiceReach reach)
    {
        int x0 = X(p.X), y0 = Y(p.Y), best = -1;
        float near = float.MaxValue;
        var prices = Prices(reach, false);
        for (int y = Math.Max(0, y0 - 6); y <= Math.Min(_h - 1, y0 + 6); y++)
            for (int x = Math.Max(0, x0 - 6); x <= Math.Min(_w - 1, x0 + 6); x++)
                if (prices[y * _w + x] > 0 && Middle(y * _w + x).DistanceSquaredTo(p) is var d && d < near) (best, near) = (y * _w + x, d);
        return best;
    }

    /// <summary>A line with the cells it goes over.</summary>
    private sealed record Found(Vector2[] Line, int[] Cells);
    private Dictionary<(int, int, ServiceReach, bool, bool, string?), Found?> _lines = new();

    /// <summary>The cheapest way over the grid, its corners cut; null: none.</summary>
    public List<Vector2>? Line(Vector2 from, Vector2 to, ServiceReach reach = ServiceReach.Apron, bool hurry = false)
    {
        int a = Open(from, reach), b = Open(to, reach);
        if (a < 0 || b < 0 || _piece[(int)reach][a] is not 0 and var pa && _piece[(int)reach][b] is not 0 and var pb && pa != pb && _but == null) return null;
        // (what is open does not hang on the hurry or the breadth)
        if (_enclosed.TryGetValue((reach, _but), out var closed)) foreach (var ground in closed) if (ground[a] != ground[b]) return null;
        var key = (a, b, reach, hurry, _broad, _but);
        if (!_lines.TryGetValue(key, out var line)) _lines[key] = line = Cheapest(a, b, reach, hurry);
        return line == null ? null : [.. line.Line];
    }

    /// <summary>Pieces of ground that a search went all over without finding its goal: nothing leads into one or out of it.</summary>
    private Dictionary<(ServiceReach, string?), List<System.Collections.BitArray>> _enclosed = new();

    private Found? Cheapest(int a, int b, ServiceReach reach, bool hurry)
    {
        _round++;
        var steps = _steps;
        int bx = b % _w, by = b / _w;
        int Left(int x, int y) { int dx = Math.Abs(x - bx), dy = Math.Abs(y - by); return 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy); }
        var prices = Prices(reach, hurry);
        _open.Clear();
        steps[a] = new() { Cost = 0, From = -1, Seen = _round };
        _open.Add(Left(a % _w, a / _w), a);
        bool found = false;
        while (_open.Take(out int f, out int i))
        {
            if (i == b) { found = true; break; }
            var (y, x) = Math.DivRem(i, _w);
            int gone = steps[i].Cost;
            if (f > gone + Left(x, y)) continue;
            int x0 = x == 0 ? 0 : -1, x1 = x == _w - 1 ? 0 : 1, y1 = y == _h - 1 ? 0 : 1;
            for (int dy = y == 0 ? 0 : -1; dy <= y1; dy++)
                for (int dx = x0, row = i + dy * _w; dx <= x1; dx++)
                {
                    int j = row + dx, price = prices[j];
                    if (price == 0 || j == i) continue;
                    int cost = gone + (dx != 0 && dy != 0 ? price * 14 / 10 : price);
                    ref var step = ref steps[j];
                    if (step.Seen == _round && step.Cost <= cost) continue;
                    (step.Cost, step.From, step.Seen) = (cost, i, _round);
                    _open.Add(cost + Left(x + dx, y + dy), j);
                }
        }
        if (!found)
        {
            var ground = new System.Collections.BitArray(steps.Length);
            for (int i = 0; i < steps.Length; i++) if (steps[i].Seen == _round) ground[i] = true;
            if (!_enclosed.TryGetValue((reach, _but), out var all)) _enclosed[(reach, _but)] = all = [];
            all.Add(ground);
            return null;
        }
        var cells = new List<int>();
        for (int i = b; i >= 0; i = steps[i].From) cells.Add(i);
        cells.Reverse();
        // straight on as long as that costs no more
        var line = new List<Vector2> { Middle(a) };
        var over = new HashSet<int>(cells);
        for (int i = 0; i < cells.Count - 1;)
        {
            int good = i + 1;
            for (int step = 2; i + step < cells.Count; step += Math.Max(1, step / 3))
            {
                if (!Straight(cells[i], cells[i + step], steps[cells[i + step]].Cost - steps[cells[i]].Cost, prices)) { if (step > 40) break; continue; }
                good = i + step;
            }
            // cut, it goes over others
            for (float d = Cell / 2, far = line[^1].DistanceTo(Middle(cells[good])); good > i + 1 && d < far; d += Cell / 2) over.Add(Index(line[^1].Lerp(Middle(cells[good]), d / far)));
            i = good;
            line.Add(Middle(cells[i]));
        }
        return new Found([.. line], [.. over]);
    }

    private bool Straight(int a, int b, int cost, byte[] prices)
    {
        var (p, q) = (Middle(a), Middle(b));
        float far = p.DistanceTo(q);
        int n = Math.Max(1, (int)(far / 2)), sum = 0;
        for (int i = 1; i <= n; i++)
        {
            int price = prices[Index(p.Lerp(q, i / (float)n))];
            if (price == 0) return false;
            sum += price;
        }
        return sum * (far / n) / Cell <= cost * 1.06f + 12;
    }

    private Dictionary<(RampVehicle, RampPose, RampPose, ServiceReach, string?), List<RampArc>?> _turns = new();

    /// <summary>Why the last way was not found.</summary>
    public string Why { get; private set; } = "";

    /// <summary>
    /// A drive from one place to another, forwards: straight out of the first for <paramref name="lead"/> metres, over the ground, straight into
    /// the second for <paramref name="end"/>. Null (and <see cref="Why"/>) where none fits the vehicle.
    /// </summary>
    /// <param name="but">A stand it goes to or leaves: its aircraft is checked by <paramref name="also"/>.</param>
    /// <param name="also">Whether a place on the way is free of what else stands there.</param>
    public RampWay? Way(RampSize size, RampPose from, RampPose to, float lead, float end, ServiceReach reach = ServiceReach.Apron, bool hurry = false, float speed = 0, string? but = null, Func<RampBox, bool>? also = null)
    {
        _but = but;
        _broad = size.WidthMost > 4;
        var (a, b) = (from.Move(lead), to.Move(-end));
        bool Free(RampPose p) => Clear(p, p.Ahead);
        bool Clear(RampPose p, Vector2 ahead)
        {
            var box = new RampBox(p.At, ahead, size.Rear, size.Front, size.WidthMost);
            return Paved(p.At, reach) && Hits(box, size.Height, 0.3f, but) == null && (also == null || also(box));
        }
        // the same turn is asked for on the way to many places; where somebody looks at more than the ground, only for this way
        var mine = new Dictionary<(RampPose, RampPose), List<RampArc>?>();
        List<RampArc>? Turned(RampPose p, RampPose q)
        {
            if (also != null) return mine.TryGetValue((p, q), out var again) ? again : mine[(p, q)] = Turn(size, p, q, Clear, reach);
            var key = (size.Kind, p, q, reach, but);
            return _turns.TryGetValue(key, out var had) ? had : _turns[key] = Turn(size, p, q, Clear, reach);
        }
        if (!Free(a)) { Why = "shut in where it starts"; return null; }
        if (!Free(b)) { Why = "shut in where it gets to"; return null; }
        if (Line(a.At, b.At, reach, hurry) is not { } line) { Why = "no ground leads there"; return null; }
        // the cells' middles nearest to both ends say nothing
        if (line.Count > 2) { line.RemoveAt(0); line.RemoveAt(line.Count - 1); } else line.Clear();
        line.Insert(0, a.At);
        line.Add(b.At);
        RampWay? Whole(IEnumerable<RampArc> arcs)
        {
            var way = new RampWay(from, RampRouter.Joined([new(lead, 0, 1), .. arcs, new(end, 0, 1)]), speed > 0 ? speed : size.Speed, hurry);
            if (Blocked(way, size, lead, end, reach, but, also) is not { } hit) return way;
            Why = hit;
            return null;
        }
        foreach (float right in new[] { KeepRight, 0f })
        {
            var way = Aside(line, right);
            float all = 0;
            for (int i = 1; i < way.Count; i++) all += way[i].DistanceTo(way[i - 1]);
            if (Drive(size, a, b, way) is { } plain && Whole(plain) is { } easy) return easy;
            if (all < 110)
            {
                if (Turned(a, b) is { } near && Whole(near) is { } w) return w;
                Why = "no room to turn";
                continue;
            }
            // turned round where it starts and where it gets to; between them along the line
            if (End(true) is not { } head) { Why = "no room to turn as it leaves"; return null; }
            if (End(false) is not { } tail) { Why = "no room to turn as it comes"; return null; }
            if (Drive(size, head.At, tail.At, Part(way, head.Far, all - tail.Far)) is not { } middle) { Why = "too tight"; continue; }
            if (Whole([.. head.Arcs, .. middle, .. tail.Arcs]) is { } found) return found;

            (List<RampArc> Arcs, RampPose At, float Far)? End(bool first)
            {
                int tries = 0;
                for (float d = 36; d <= 110 && d < all / 2 - 5 && tries < 3; d += 12)
                {
                    if (PoseOn(way, first ? d : all - d) is not { } p || !Free(p)) continue;
                    tries++;
                    if ((first ? Turned(a, p) : Turned(p, b)) is { } arcs) return (arcs, p, d);
                }
                return null;
            }
        }
        return null;
    }

    private static RampPose? PoseOn(List<Vector2> way, float at)
    {
        for (int i = 1; i < way.Count; i++)
        {
            float l = way[i].DistanceTo(way[i - 1]);
            if (at > l && i < way.Count - 1) { at -= l; continue; }
            if (l < 0.01f) return null;
            var d = (way[i] - way[i - 1]) / l;
            return new RampPose(way[i - 1] + d * MathF.Min(at, l), PlanMath.Atan2(d.X, d.Y));
        }
        return null;
    }

    private static List<Vector2> Part(List<Vector2> way, float from, float to)
    {
        var r = new List<Vector2> { PoseOn(way, from)!.Value.At };
        float at = 0;
        for (int i = 1; i < way.Count - 1; i++)
        {
            at += way[i].DistanceTo(way[i - 1]);
            if (at > from + 0.5f && at < to - 0.5f) r.Add(way[i]);
        }
        r.Add(PoseOn(way, to)!.Value.At);
        return r;
    }

    // what the searches use again and again
    private const int TurnHalf = 42;
    private readonly int[] _far = new int[(2 * TurnHalf + 1) * (2 * TurnHalf + 1)];
    private readonly List<int>[] _rim = [.. Enumerable.Range(0, 16).Select(_ => new List<int>())];
    private readonly RampQueue _open = new();

    /// <summary>
    /// A short way by arcs from pose to pose where there is room, forwards only: a search over places and headings, ended by the shortest
    /// bend-straight-bend that is free.
    /// </summary>
    private List<RampArc>? Turn(RampSize size, RampPose from, RampPose to, Func<RampPose, Vector2, bool> free, ServiceReach reach, int most = 900)
    {
        const float step = 3;
        // how far it is round what stands there, from the goal
        const int half = TurnHalf;
        const int wide = 2 * half + 1;
        int gx = X(to.At.X), gy = Y(to.At.Y);
        var far = _far;
        Array.Fill(far, int.MaxValue);
        var prices = Prices(reach, true);
        int In(Vector2 p)
        {
            int x = X(p.X) - gx + half, y = Y(p.Y) - gy + half;
            return x < 0 || y < 0 || x >= wide || y >= wide ? -1 : y * wide + x;
        }
        // a bucket queue: no step is longer than 14
        foreach (var b in _rim) b.Clear();
        int waiting = 0;
        // the goal's own cell and those round it, for a place close to a wall lies in a cell that is shut
        for (int y = half - 2; y <= half + 2; y++) for (int x = half - 2; x <= half + 2; x++) { far[y * wide + x] = 0; _rim[0].Add(y * wide + x); waiting++; }
        for (int f = 0; waiting > 0; f++)
        {
            var now = _rim[f % _rim.Length];
            waiting -= now.Count;
            foreach (int i in now)
            {
                if (f > far[i]) continue;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = i % wide + dx, y = i / wide + dy, cx = gx - half + x, cy = gy - half + y;
                        if (x < 0 || y < 0 || x >= wide || y >= wide || cx < 0 || cy < 0 || cx >= _w || cy >= _h || prices[cy * _w + cx] == 0) continue;
                        int cost = f + (dx != 0 && dy != 0 ? 14 : 10);
                        if (cost >= far[y * wide + x]) continue;
                        far[y * wide + x] = cost;
                        _rim[cost % _rim.Length].Add(y * wide + x);
                        waiting++;
                    }
            }
            now.Clear();
        }
        // metres still to go by it; a cell beside a shut one counts as its neighbour
        float Round(Vector2 p)
        {
            int i = In(p), least = int.MaxValue;
            if (i < 0) return float.MaxValue;
            if (far[i] != int.MaxValue) return far[i] * Cell / 10;
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { int x = i % wide + dx, y = i / wide + dy; if (x >= 0 && y >= 0 && x < wide && y < wide) least = Math.Min(least, far[y * wide + x]); }
            return least == int.MaxValue ? float.MaxValue : least * Cell / 10;
        }
        if (Round(from.At) == float.MaxValue) return null;
        bool Passes(in RampPose p, Vector2 ahead, in RampArc a)
        {
            int k = Math.Max(1, (int)MathF.Ceiling(a.Length / 1.5f));
            for (int i = 1; i <= k; i++) if (!free(p.Drive(a.Length * i / k, a.Bend, ahead, out var there), there)) return false;
            return true;
        }
        var nodes = new List<(RampPose Pose, float Cost, int From, RampArc Arc)> { (from, 0, -1, default) };
        // (a place of 2 m and a heading of 15 degrees in one number)
        var best = new Dictionary<long, float>(1024);
        _open.Clear();
        _open.Add(0, 0);
        ReadOnlySpan<float> bends = [0, 1 / size.Turn, -1 / size.Turn, 0.4f / size.Turn, -0.4f / size.Turn];
        for (int seen = 0; seen < most && _open.Take(out _, out int at); seen++)
        {
            var n = nodes[at];
            var ahead = n.Pose.Ahead;
            if (seen % 4 == 0 && RampRouter.Onto(n.Pose, to, size.Turn) is { } on)
            {
                var p = n.Pose;
                bool good = true;
                foreach (var a in on) { if (a.Length > 0.001f) { good = Passes(p, p.Ahead, a); if (!good) break; p = p.Drive(a.Length, a.Bend); } }
                if (good)
                {
                    var arcs = new List<RampArc>();
                    for (int i = at; i > 0; i = nodes[i].From) arcs.Insert(0, nodes[i].Arc);
                    arcs.AddRange(on);
                    return RampRouter.Joined(arcs);
                }
            }
            foreach (float bend in bends)
            {
                var arc = new RampArc(step, bend, 1);
                var p = n.Pose.Drive(step, bend, ahead, out var there);
                float cost = n.Cost + step + (bend != n.Arc.Bend ? 1 : 0);
                long key = ((long)(int)MathF.Floor(p.At.X / 2) << 32 | (uint)(int)MathF.Floor(p.At.Y / 2)) * 24 + (int)MathF.Floor((p.Heading / MathF.Tau + 1) * 24 + 0.5f) % 24;
                if (best.TryGetValue(key, out float had) && had <= cost + 0.1f || !free(n.Pose.Drive(step / 2, bend, ahead, out var half1), half1) || !free(p, there)) continue;
                best[key] = cost;
                nodes.Add((p, cost, at, arc));
                float round = Round(p.At);
                if (round == float.MaxValue) continue;
                float left = MathF.Max(RampRouter.Shortest(p, to, size.Turn, out _, out _, out _), round);
                _open.Add((int)((cost + left * 1.5f) * 10), nodes.Count - 1);
            }
        }
        return null;
    }

    /// <summary>A line so far to the right of another.</summary>
    private static List<Vector2> Aside(List<Vector2> line, float right)
    {
        var way = new List<Vector2>(line.Count);
        for (int i = 0; i < line.Count; i++)
        {
            if (i == 0 || i == line.Count - 1) { way.Add(line[i]); continue; }
            var (u, v) = ((line[i] - line[i - 1]).Normalized(), (line[i + 1] - line[i]).Normalized());
            var side = new Vector2(u.Y + v.Y, -u.X - v.X);
            float l = side.Length();
            way.Add(l < 0.3f ? line[i] : line[i] + side / l * (right * MathF.Min(1.6f, 2 / l)));
        }
        return way;
    }

    /// <summary>The same line as a vehicle drives it, all of it; null: it is too tight.</summary>
    public static RampWay? Follow(RampSize size, List<Vector2> line)
    {
        if (line.Count < 2) return null;
        RampPose To(Vector2 a, Vector2 b, Vector2 at) => new(at, PlanMath.Atan2(b.X - a.X, b.Y - a.Y));
        return Drive(size, To(line[0], line[1], line[0]), To(line[^2], line[^1], line[^1]), line) is { } arcs ? new RampWay(To(line[0], line[1], line[0]), arcs, size.Speed) : null;
    }

    /// <summary>Along a line as somebody drives it who looks a little ahead: arcs no tighter than the vehicle turns.</summary>
    private static List<RampArc>? Drive(RampSize size, RampPose from, RampPose goal, List<Vector2> way)
    {
        const float step = 2;
        float look = MathF.Max(9, size.Turn * 1.2f), most = 1 / size.Turn;
        var arcs = new List<RampArc>();
        void Go(RampArc arc)
        {
            if (arc.Length < 0.001f) return;
            if (arcs.Count > 0 && arcs[^1].Bend == arc.Bend) arcs[^1] = arcs[^1] with { Length = arcs[^1].Length + arc.Length };
            else arcs.Add(arc);
        }
        var p = from;
        float all = 0;
        for (int i = 1; i < way.Count; i++) all += way[i].DistanceTo(way[i - 1]);
        int leg = 1;
        for (float gone = 0; gone < all * 1.5f + 120; gone += step)
        {
            // the point of the line that is so far ahead of the nearest one
            float best = float.MaxValue, share = 0;
            for (int i = leg; i < Math.Min(way.Count, leg + 4); i++)
            {
                var d = way[i] - way[i - 1];
                float t = d.LengthSquared() < 1e-6f ? 1 : Math.Clamp((p.At - way[i - 1]).Dot(d) / d.LengthSquared(), 0, 1), far = p.At.DistanceSquaredTo(way[i - 1] + d * t);
                if (far < best - 0.01f) (best, share, leg) = (far, t, i);
            }
            float rest = way[leg].DistanceTo(way[leg - 1]) * (1 - share);
            for (int i = leg + 1; i < way.Count; i++) rest += way[i].DistanceTo(way[i - 1]);
            if (rest < 30 + size.Turn * 3 && RampRouter.Onto(p, goal, size.Turn) is { } on)
            {
                float length = on.Sum(a => a.Length);
                // straight onto the goal, once that is no detour
                if (length < rest * 1.08f + 3 || rest < size.Turn * 1.5f && length < rest + size.Turn * 2)
                {
                    foreach (var a in on) Go(a);
                    return arcs;
                }
            }
            if (rest < 2) return null;
            float ahead = look;
            int k = leg;
            var at = way[k - 1].Lerp(way[k], share);
            while (k < way.Count && at.DistanceTo(way[k]) < ahead) { ahead -= at.DistanceTo(way[k]); at = way[k]; k++; }
            if (k < way.Count) at += (way[k] - at).Normalized() * ahead;
            var to_ = at - p.At;
            float off = RampPose.Wrap(PlanMath.Atan2(to_.X, to_.Y) - p.Heading);
            float bend = MathF.Abs(off) > MathF.PI / 2 ? MathF.Sign(off) * most : 2 * PlanMath.Sin(off) / MathF.Max(4, to_.Length());
            // whole four-hundredths: what is all but straight is straight
            bend = Math.Clamp(MathF.Round(bend * 400) / 400, -most, most);
            Go(new(step, bend, 1));
            p = p.Drive(step, bend);
        }
        return null;
    }

    private string? Blocked(RampWay way, RampSize size, float lead, float end, ServiceReach reach, string? but, Func<RampBox, bool>? also)
    {
        for (float s = 0; s <= way.Length; s += 1.5f)
        {
            var p = way.At(s);
            var box = new RampBox(p, size.Rear, size.Front, size.WidthMost);
            if (Hits(box, size.Height, 0.25f, but) is { } hit) return hit;
            if (also != null && !also(box)) return "what stands there";
            if (s > lead && s < way.Length - end && !Paved(p.At, reach)) return FormattableString.Invariant($"off the pavement at {p.At.X:0} {p.At.Y:0}");
        }
        return null;
    }
}
