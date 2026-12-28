using Godot;
using UnitSport.Interiors;
using N = UnitSport.Airports.Terminal.TerminalNorms;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// Plans a terminal from its outline, its stands and its street (phase 2 of docs/plans/airports.md): the largest rectangle
/// behind the street front is the processor, three bands from the street to the apron (public halls; controls, bags and
/// offices; the lounge); what the outline has beyond it is piers and wings. Every number comes from
/// <see cref="TerminalNorms"/> and the stands' passengers, then is stretched until the floor there is, is used. A pure
/// function: the same input gives the same plan.
/// </summary>
public static partial class TerminalPlanner
{
    /// <summary>The smallest processor three bands fit in, metres.</summary>
    public const float MinWidth = 24, MinDepth = 24;

    /// <summary>The plan, or null and why the building stays an ordinary one.</summary>
    public static TerminalPlan? Plan(TerminalInput input, out string why)
    {
        var plan = Made(input, false, out why);
        // the lounges took all the floor there was, and people wait here: once more with a toilet before them (#3171)
        return plan != null && Dry(plan) ? Made(input, true, out why) : plan;
    }

    /// <summary>Whether one side of a building past security has a hall people wait in and no toilet at all.</summary>
    internal static bool Dry(TerminalPlan plan) => plan.Zones
        .Where(z => z.Access is Access.Airside or Access.International && !Work.Control(z.Kind)).GroupBy(z => (z.Access, z.Land))
        .Any(side => side.Any(z => z.IsHall && z.Area > Work.Waiting) && !side.Any(z => z.Kind == ZoneKind.Toilets));

    private static TerminalPlan? Made(TerminalInput input, bool toilets, out string why)
    {
        string? alone = null;
        if (input.Second != null && Two(input, toilets, out alone) is { } two) { why = ""; return two; }
        // (a floor without a way up, a corridor without a way down: once more without it)
        Work Tried(bool flat, bool mixed) => new(input) { ToiletsFirst = toilets, Flat = flat, Mixed = mixed };
        var w = Tried(false, false);
        if (alone != null) w.Note($"no sector of {input.Second!.Country}: {alone}");
        why = w.Run() ?? "";
        if (why.Length == 0 && w.NoWayDown && !w.CutOff)
        {
            w = Tried(false, true);
            w.Note("no room for a way of their own for who lands");
            why = w.Run() ?? "";
        }
        if (why.Length == 0 && w.CutOff)
        {
            // no room for the ways up to a floor of the gates' own: they stay on the apron's
            w = Tried(true, true);
            w.Note("no room for the stairs to a floor over the apron: the gates stay on the ground");
            why = w.Run() ?? "";
        }
        return why.Length == 0 ? w.Finish() : null;
    }

    /// <summary>Whether a building has room for a plan, by its outline, its role and its street alone.</summary>
    public static bool Fits(TerminalInput input) => new Work(input).Room();

    /// <summary>Whether a building this high has the floor for a storey at this height, and headroom over it.</summary>
    public static bool Stacks(TerminalInput input, float height, float storey) =>
        input.Role == TerminalRole.Main && height >= storey + 4.2f && new Work(input).Wide();

    internal static bool Meet(Turn fa, Rect a, Turn fb, Rect b) => Work.Meets(fa, a, fb, b);

    /// <summary>A part of the outline beyond the processor.</summary>
    private sealed class Wing
    {
        public required Region Area;
        /// <summary>Its floor: <see cref="Area"/> and the narrow strips along it.</summary>
        public List<Region> Pieces => [Area, .. Strips];
        public readonly List<Region> Strips = [];
        public char Side;            // L R B F
        public Access? Access;
        public float Yaw;
    }

    private sealed partial class Work
    {
        private readonly TerminalInput _in;
        private Turn _frame;
        private bool _mirror;
        private Region _outline = null!;
        private List<Region> _towers = [];
        private float _storey;                        // the building's, from outside
        private readonly List<TerminalStand> _stands = [];
        private readonly List<string> _notes = [];
        private readonly List<TerminalLevel> _levels = [];
        private readonly List<TerminalZone> _zones = [];
        private readonly List<TerminalDoor> _doors = [];
        private readonly List<TerminalLink> _links = [];
        private readonly List<TerminalAnchor> _anchors = [];
        private readonly List<TerminalGate> _gates = [];
        private readonly List<TerminalStation> _stations = [];

        // the processor and its lines
        private Rect _core;
        private float _z1, _z2;                       // street band | controls | lounge
        private float _bag, _sec, _claim, _public;    // x: bags | security | offices | reclaim, and check-in | arrivals
        private float? _cut;                          // where the border strip begins
        private float _sleeveL, _sleeveR;
        private const float Strip = 14;               // the border strip's width
        private const float PassInDepth = 11;
        private const float CustomsDepth = 7;
        private readonly List<Wing> _wings = [];
        private readonly List<Wing> _slivers = [];
        private float _pax;
        private int _top;                             // the level departures are on
        private bool Two => _top >= 1;
        private int _apron;                           // the level on the apron's ground
        /// <summary>No floor for the gates over the apron's (#3177).</summary>
        public bool Flat { get; init; }
        private bool _raised;
        /// <summary>That floor is there, and nobody gets to it.</summary>
        public bool CutOff { get; private set; }
        private bool Border => _cut != null;
        private bool ClaimFirst => _in.Country.Border == BorderRule.ClaimFirst;

        public Work(TerminalInput input) => _in = input;

        public string? Run()
        {
            if (Begin() is { } bad) return bad;
            if (_in.Role != TerminalRole.Satellite) Fit();
            return null;
        }

        public void Note(string what) => _notes.Add(what);

        /// <summary>The building's shape and its halls, with the ways between them; or why it can have none.</summary>
        public string? Begin()
        {
            if (_in.Outline.Count < 3) return "no outline";
            if (FrameUp() is { } bad) return bad;
            if (_in.Role == TerminalRole.Satellite) { Satellite(); return null; }
            if (FindCore() is { } none) return none;
            SplitWings();
            Size();
            Halls();
            Connect();
            return null;
        }

        /// <summary>What stands in the halls; <see cref="Begin"/> before it.</summary>
        private void Fit()
        {
            Lifts();
            Arms();
            LevelLinks();
            StaffDoors();
            Controls();
            Stations();
            Gates();
            Travelators();
            Rooms();
            Fittings();
        }

        public bool Room() => _in.Outline.Count >= 3 && FrameUp() == null && (_in.Role == TerminalRole.Satellite || FindCore() == null);

        public bool Wide() => _in.Outline.Count >= 3 && FrameUp() == null && FindCore() == null && _core.W >= MinStackW && _core.D >= MinStackD;

        private const float MinStackW = 50, MinStackD = 36;

        // ---- frame ----------------------------------------------------------------------------------------------------

        private string? FrameUp()
        {
            var outer = RoomShapes.Tidy(_in.Outline.ToList(), 0.05f);
            if (outer.Count < 3 || Math.Abs(RoomShapes.Area(outer)) < MinWidth * MinDepth * 0.8f) return "too small for a terminal";
            var region = new Region(outer, _in.Holes.Where(h => h.Count >= 3).Select(h => (IReadOnlyList<Vector2>)RoomShapes.Tidy(h.ToList(), 0.05f)).Where(h => h.Count >= 3 && Math.Abs(RoomShapes.Area(h)) > 4));
            var mid = (region.Min + region.Max) / 2;
            Vector2 street;
            if (_in.Landside is { } l && l.LengthSquared() > 1e-6f) street = l.Normalized();
            else if (_in.Kerb is { } k && !region.Contains(k)) street = (k - Nearest(region, k)).Normalized();
            else if (_in.Stands.Count > 0) street = (mid - _in.Stands.Aggregate(Vector2.Zero, (s, t) => s + t.Door) / _in.Stands.Count).Normalized();
            else street = new Vector2(0, -1);
            if (street.LengthSquared() < 0.5f) street = new Vector2(0, -1);
            // square to the facade the street runs along: the most metres of edge looking within 40° of it
            float best = 0;
            var dir = street;
            foreach (var (a, b) in region.Edges())
            {
                var n = Outward(a, b);
                if (n.Dot(street) < 0.766f) continue;
                float sum = 0;
                foreach (var (c, d) in region.Edges())
                    if (Outward(c, d).Dot(n) > 0.9994f) sum += (d - c).Length();
                sum *= 0.5f + 0.5f * n.Dot(street);
                if (sum > best) { best = sum; dir = n; }
            }
            _frame = _in.Turned ? Turn.None : new Turn(mid, Turn.Facing(-dir));
            _outline = region.Map(_frame.In);
            _towers = _in.Towers.Select(r => r.Map(_frame.In)).ToList();
            // the storeys it is mapped with, where they are high enough for one
            float height = Math.Max(4.2f, _in.RoofY - _in.BaseY);
            _storey = height / Math.Clamp(_in.Storeys ?? (int)(height / 6 + 0.5f), 1, Math.Max(1, (int)(height / 3.5f)));
            foreach (var s in _in.Stands) _stands.Add(s with { Door = _frame.In(s.Door) });
            _pax = Math.Max(60, _in.Through + _stands.Sum(s => N.Passengers(s.Seats)));
            // the border side is always to the right in here; a plan whose far stands are on the left is mirrored
            _mirror = MirrorFor();
            if (_mirror)
            {
                _outline = _outline.Map(Flip);
                _towers = _towers.Select(r => r.Map(Flip)).ToList();
                for (int i = 0; i < _stands.Count; i++) _stands[i] = _stands[i] with { Door = Flip(_stands[i].Door) };
            }
            return null;
        }

        private static Vector2 Flip(Vector2 p) => new(-p.X, p.Y);
        private static Vector2 Outward(Vector2 a, Vector2 b) { var d = (b - a).Normalized(); return new Vector2(d.Y, -d.X); }

        private static Vector2 Nearest(Region r, Vector2 q)
        {
            float best = float.MaxValue;
            var at = q;
            foreach (var (a, b) in r.Edges())
            {
                var ab = b - a;
                var p = a + ab * Math.Clamp((q - a).Dot(ab) / Math.Max(1e-6f, ab.LengthSquared()), 0, 1);
                if (p.DistanceTo(q) < best) { best = p.DistanceTo(q); at = p; }
            }
            return at;
        }

        private int InternationalCount()
        {
            if (_in.Country.Border == BorderRule.None) return 0;
            int n = _stands.Count(s => s.Contact), known = _stands.Count(s => s.International == true);
            if (known > 0) return known;
            // a dock beyond the border is reached through it, whatever this building's own gates are
            return n < 3 ? _in.Ways.Any(w => w.Abroad) ? 1 : 0 : Math.Max(1, (int)MathF.Round(n * _in.Country.InternationalShare));
        }

        private bool MirrorFor()
        {
            int n = InternationalCount();
            if (n == 0) return false;
            if (_stands.Any(s => s.International == true))
            {
                float intl = _stands.Where(s => s.International == true).Average(s => s.Door.X);
                var rest = _stands.Where(s => s.International != true).ToList();
                return rest.Count > 0 && intl < rest.Average(s => s.Door.X);
            }
            var byX = _stands.Where(s => s.Contact).OrderBy(s => s.Door.X).ToList();
            return byX.Take(n).Sum(s => s.Seats) > byX.TakeLast(n).Sum(s => s.Seats);
        }

        // ---- the processor --------------------------------------------------------------------------------------------

        /// <summary>The largest rectangle in the outline, near its street front (and the kerb): on a metre grid.</summary>
        private string? FindCore()
        {
            // on whole metres, so every line of the processor is one of the rooms' lattice too
            float x0 = MathF.Floor(_outline.Min.X), z0 = MathF.Floor(_outline.Min.Y);
            int w = (int)MathF.Ceiling(_outline.Max.X - x0), d = (int)MathF.Ceiling(_outline.Max.Y - z0);
            var inside = new bool[w, d];
            var front = new int[w, d + 1];   // floor in front of a row, summed from the street
            for (int i = 0; i < w; i++)
                for (int j = 0; j < d; j++)
                {
                    inside[i, j] = _outline.Contains(new Vector2(x0 + i + 0.5f, z0 + j + 0.5f));
                    front[i, j + 1] = front[i, j] + (inside[i, j] ? 1 : 0);
                }
            Vector2? kerb = _in.Kerb is { } k ? _mirror ? Flip(_frame.In(k)) : _frame.In(k) : null;
            var h = new int[w + 1];
            float best = 0;
            Rect core = default;
            var stack = new Stack<int>();
            for (int j = 0; j < d; j++)
            {
                for (int i = 0; i < w; i++) h[i] = inside[i, j] ? h[i] + 1 : 0;
                stack.Clear();
                for (int i = 0; i <= w; i++)
                {
                    while (stack.Count > 0 && h[stack.Peek()] >= h[i])
                    {
                        int top = h[stack.Pop()], left = stack.Count > 0 ? stack.Peek() + 1 : 0, wide = i - left;
                        if (top < MinDepth || wide < MinWidth) continue;
                        int j0 = j - top + 1;
                        float before = 0;
                        for (int a = left; a < i; a++) before += front[a, j0];
                        float score = top * wide * PlanMath.Exp(-before / wide / 15f);
                        if (kerb is { } q)
                        {
                            float off = Math.Max(0, Math.Max(x0 + left - q.X, q.X - (x0 + i)));
                            score *= PlanMath.Exp(-off / 80f);
                        }
                        if (score <= best) continue;
                        best = score;
                        core = new Rect(x0 + left, z0 + j0, x0 + i, z0 + j + 1);
                    }
                    stack.Push(i);
                }
            }
            if (best <= 0) return "no rectangle of 24 x 24 m behind the street front";
            _core = core;
            return null;
        }

        /// <summary>What lies beyond the processor: slivers join the halls beside them, the rest are wings.</summary>
        private void SplitWings()
        {
            var c = _core;
            void Take(List<Region> parts, char side, Func<Region, float> border)
            {
                foreach (var p in parts.SelectMany(p => Unlined(p, side)))
                {
                    float shared = border(p);
                    bool deep = p.Area >= 120 && (shared < 0.5f || p.Area / shared >= 6);
                    (deep ? _wings : _slivers).Add(new Wing { Area = p, Side = side, Yaw = deep ? MainYaw(p) : 0 });
                }
            }
            Take(_outline.ClipRect(new Rect(float.NegativeInfinity, float.NegativeInfinity, c.X0, float.PositiveInfinity)), 'L', p => EdgeOn(p, true, c.X0, c.Z0, c.Z1));
            Take(_outline.ClipRect(new Rect(c.X1, float.NegativeInfinity, float.PositiveInfinity, float.PositiveInfinity)), 'R', p => EdgeOn(p, true, c.X1, c.Z0, c.Z1));
            Take(_outline.ClipRect(new Rect(c.X0, c.Z1, c.X1, float.PositiveInfinity)), 'B', p => EdgeOn(p, false, c.Z1, c.X0, c.X1));
            Take(_outline.ClipRect(new Rect(c.X0, float.NegativeInfinity, c.X1, c.Z0)), 'F', p => EdgeOn(p, false, c.Z0, c.X0, c.X1));
        }

        /// <summary>A narrow strip that lines a wing rather than the processor is that wing's floor.</summary>
        private void Strips()
        {
            foreach (var s in _slivers.ToList())
            {
                var c = _core;
                float core = s.Side switch { 'L' => EdgeOn(s.Area, true, c.X0, c.Z0, c.Z1), 'R' => EdgeOn(s.Area, true, c.X1, c.Z0, c.Z1), 'B' => EdgeOn(s.Area, false, c.Z1, c.X0, c.X1), _ => EdgeOn(s.Area, false, c.Z0, c.X0, c.X1) };
                Wing? best = null;
                float most = Math.Max(core, 0.3f);
                foreach (var g in _wings)
                {
                    float shared = Region.Shared(s.Area, g.Area, out _, out _);
                    if (shared > most) (most, best) = (shared, g);
                }
                if (best == null) continue;
                best.Strips.Add(s.Area);
                _slivers.Remove(s);
            }
        }

        /// <summary>
        /// The parts one wing was cut into by the processor's lines are one hall again: small ones and the ones that run the same
        /// way join the neighbour they share most wall with.
        /// </summary>
        private void JoinWings()
        {
            for (bool again = true; again;)
            {
                again = false;
                foreach (var g in _wings.OrderBy(g => g.Area.Area))
                {
                    Wing? best = null;
                    float most = 2;
                    foreach (var o in _wings)
                    {
                        if (o == g || o.Access != g.Access) continue;
                        if (g.Area.Area >= 600 && Math.Abs(g.Yaw - o.Yaw) > 0.03f) continue;
                        float shared = g.Pieces.Sum(p => o.Pieces.Sum(q => Region.Shared(p, q, out _, out _)));
                        if (shared > most) (most, best) = (shared, o);
                    }
                    if (best == null) continue;
                    best.Strips.AddRange(g.Pieces);
                    _wings.Remove(g);
                    again = true;
                    break;
                }
            }
        }

        /// <summary>A part beyond the processor without the strips under 3 m that line its wall: those are cut off for the halls beside them.</summary>
        private List<Region> Unlined(Region r, char side)
        {
            var c = _core;
            bool vertical = side is 'L' or 'R';
            float at = side switch { 'L' => c.X0, 'R' => c.X1, 'B' => c.Z1, _ => c.Z0 };
            var (from, to) = vertical ? (c.Z0, c.Z1) : (c.X0, c.X1);
            if (r.Area < 60) return [r];
            var parts = new List<Region> { r };
            Vector2 along = vertical ? new Vector2(0, 1) : new Vector2(1, 0);
            float? shut = null;
            for (float t = from; t <= to; t += 1)
            {
                bool deep = t < to && Mouth(r, side, at, t, t + 1) >= 1;
                if (!deep && t < to) { shut ??= t; continue; }
                if (shut is not { } t0) continue;
                shut = null;
                // a stretch without a mouth: what lies along it is cut out when it is such a strip (a metre in, clear of the mouths' own corners)
                float t1 = t >= to ? to : t - 1;
                if (t0 > from) t0 += 1;
                if (t1 - t0 < 1) continue;
                parts = parts.SelectMany(p =>
                {
                    var rest = t1 >= to ? [] : p.ClipHalf(along, t1);
                    var upTo = t1 >= to ? [p] : p.ClipHalf(-along, -t1);
                    var band = t0 <= from ? upTo : upTo.SelectMany(q => q.ClipHalf(along, t0)).ToList();
                    if (!band.Any(Thin)) return [p];
                    var before = t0 <= from ? [] : upTo.SelectMany(q => q.ClipHalf(-along, -t0));
                    return before.Concat(band).Concat(rest).ToList();
                }).ToList();
            }
            return parts;

            bool Thin(Region q)
            {
                float far = side switch { 'L' => at - q.Min.X, 'R' => q.Max.X - at, 'B' => q.Max.Y - at, _ => at - q.Min.Y };
                return far < 3.5f;
            }
        }

        /// <summary>Metres of a region's edge on a line (x = at when <paramref name="vertical"/>, else z), between two marks.</summary>
        private static float EdgeOn(Region r, bool vertical, float at, float from, float to) => EdgeOn(r, vertical, at, from, to, out _);

        private static float EdgeOn(Region r, bool vertical, float at, float from, float to, out float middle)
        {
            float sum = 0, moment = 0;
            foreach (var (a, b) in r.Edges())
            {
                var (pa, pb, ta, tb) = vertical ? (a.X, b.X, a.Y, b.Y) : (a.Y, b.Y, a.X, b.X);
                if (Math.Abs(pa - at) > 0.02f || Math.Abs(pb - at) > 0.02f) continue;
                float lo = Math.Max(from, Math.Min(ta, tb)), hi = Math.Min(to, Math.Max(ta, tb));
                if (hi <= lo) continue;
                sum += hi - lo;
                moment += (hi - lo) * (hi + lo) / 2;
            }
            middle = sum > 0 ? moment / sum : 0;
            return sum;
        }

        /// <summary>Metres of a line a region lies behind, 3 m deep at least: a mouth people walk through, not a sliver along a wall.</summary>
        private static float Mouth(Region r, char side, float at, float from, float to)
        {
            bool vertical = side is 'L' or 'R';
            float into = side is 'L' or 'F' ? -1 : 1, sum = 0;
            for (float t = from + 0.25f; t < to; t += 0.5f)
            {
                bool deep = true;
                foreach (float d in new[] { 0.2f, 1.5f, 3f })
                    deep &= r.Contains(vertical ? new Vector2(at + into * d, t) : new Vector2(t, at + into * d));
                if (deep) sum += 0.5f;
            }
            return sum;
        }

        /// <summary>The way a wing runs: the edge direction with the smallest box round it, along its long side; 0 when it is nearly square to the processor.</summary>
        private static float MainYaw(Region r)
        {
            float best = float.MaxValue, yaw = 0;
            foreach (var (a, b) in r.Edges())
            {
                if (a.DistanceTo(b) < 4) continue;
                var f = new Turn(Vector2.Zero, Turn.Facing((b - a).Normalized()));
                float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                foreach (var p in r.Outer)
                {
                    var q = f.In(p);
                    (x0, x1, z0, z1) = (Math.Min(x0, q.X), Math.Max(x1, q.X), Math.Min(z0, q.Y), Math.Max(z1, q.Y));
                }
                float area = (x1 - x0) * (z1 - z0) * (1 + 0.0001f * a.DistanceTo(b) / 1000);
                if (area >= best - 0.5f) continue;
                best = area;
                yaw = f.Yaw;
            }
            // into (-45°, 45°]: quarter turns are the same lattice
            const float quarter = MathF.PI / 2;
            yaw -= quarter * MathF.Round(yaw / quarter);
            return Math.Abs(yaw) < 0.045f ? 0 : yaw;
        }

        // ---- sizes ----------------------------------------------------------------------------------------------------

        /// <summary>
        /// The one hall's headroom: as many of the building's storeys as go into 12 m. What is over it are storeys nobody gets to,
        /// with windows of their own (<see cref="TerminalPlan.Storey"/>).
        /// </summary>
        private float Hall(float height)
        {
            float under = Math.Min(height, 12 + N.Slab);
            return Math.Max(_storey, _storey * MathF.Floor(under / _storey + 0.01f)) - N.Slab;
        }

        /// <summary>Contact gates that are worth a floor of their own, the least floor it can have, and the headroom of a dock's upper one, slab and all.</summary>
        private const int RaiseGates = 3;
        private const float RaiseFloor = 1000, DockHall = 4.0f;

        /// <summary>
        /// Whether the contact gates stand a storey over the apron (#3177), as at any airport whose building has the height: passengers walk to an
        /// aircraft's door nearly level, over the buses, the bags and those who land. Not where most walk out to stairs: those gates are on the ground. <paramref name="apron"/>: the apron's own floor.
        /// </summary>
        private bool Raises(float apron, float headroom) => !Flat && (_in.Raised ?? _in.Levels is not 1 && _outline.Area >= RaiseFloor && Bridges >= Math.Max(RaiseGates, _stands.Count(s => s.Walked)))
            && _in.RoofY - _in.BaseY >= apron + TerminalLevelling.MinStorey + headroom;

        private int Bridges => _stands.Count(s => s.Contact && !s.Walked);

        private int Floors() => _in.Levels is { } given ? Math.Clamp(given, 1, 2) : Math.Max(4.2f, _in.RoofY - _in.BaseY) >= 9.5f && _outline.Area >= 12000 && _core.W >= 60 && _core.D >= 45 ? 2 : 1;

        private void Size()
        {
            float height = Math.Max(4.2f, _in.RoofY - _in.BaseY), w = _core.W, d = _core.D;
            int levels = Floors();
            bool sloped = _in.Uphill != UphillSide.None && w >= MinStackW && d >= MinStackD;
            if (sloped) levels = 2;
            else if (levels == 2 && (height < 8.6f || w < MinStackW || d < MinStackD)) { levels = 1; _notes.Add("two levels mapped, but the building is too low or too narrow for them"); }
            _top = levels - 1;
            if (levels == 1) _levels.Add(new TerminalLevel(0, 0, Hall(height)));
            else
            {
                float y1 = sloped ? _in.Storey : Math.Clamp(Deck() ?? height * 0.42f, TerminalLevelling.MinStorey, TerminalLevelling.MaxStorey);
                if (y1 > height - 4.2f) y1 = Math.Clamp(height * 0.42f, TerminalLevelling.MinStorey, TerminalLevelling.MaxStorey);
                _levels.Add(new TerminalLevel(0, 0, y1 - N.Slab));
                if (_in.Uphill == UphillSide.Apron) _apron = 1;
                if (_apron == 1 && Raises(y1, 4.2f))
                {
                    // street, apron, and the departures over both
                    _levels.Add(new TerminalLevel(1, y1, TerminalLevelling.MinStorey - N.Slab));
                    y1 += TerminalLevelling.MinStorey;
                    (_top, _raised) = (2, true);
                }
                _levels.Add(new TerminalLevel(_top, y1, Math.Min(14, height - y1 - N.Slab)));
            }

            // ---- depth: what each band needs, stretched to the depth there is; a wing already gives its band floor
            float wings = 0;
            foreach (var g in _wings)
            {
                float touch3 = g.Side switch
                {
                    'B' => EdgeOn(g.Area, false, _core.Z1, _core.X0, _core.X1),
                    'L' => EdgeOn(g.Area, true, _core.X0, _core.Z0, _core.Z1),
                    'R' => EdgeOn(g.Area, true, _core.X1, _core.Z0, _core.Z1),
                    _ => 0,
                };
                if (touch3 > 0) wings += g.Area.Area;
            }
            float seats = _stands.Sum(s => s.Seats) * N.LoadFactor;
            float street = _pax * (N.CheckInArea + (Two ? 0 : N.ArrivalsArea));
            float control = _pax * (N.SecurityArea + N.StaffArea + (Two ? 0.4f : N.ReclaimArea + N.BaggageArea));
            float lounge = Math.Max(400, seats * N.LoungeArea + _pax * N.RetailArea);
            float k = (w * d + wings) / (street + control + lounge);
            float b1 = k * street / w, b2 = k * control / w, b3 = Math.Max(0.3f * d, (k * lounge - wings) / w);
            float min1 = Math.Clamp(d * 0.26f, 8, 18), min2 = Math.Clamp(d * 0.26f, 8, 22), min3 = Math.Clamp(d * 0.28f, 8, 26);
            // no control room is deeper than its queue and lanes can use
            b2 = Math.Clamp(b2, min2, Math.Min(38, d * 0.42f));
            b1 = Math.Clamp(b1, min1, Math.Min(44, d * 0.4f));
            b3 = Math.Max(b3, min3);
            float over = b1 + b2 + b3 - d;
            if (over > 0)
            {
                float s1 = b1 - min1, s2 = b2 - min2, s3 = b3 - min3, s = Math.Max(1e-3f, s1 + s2 + s3);
                b1 -= over * s1 / s;
                b2 -= over * s2 / s;
            }
            _z1 = MathF.Round(_core.Z0 + b1);
            _z2 = MathF.Round(_core.Z0 + b1 + b2);

            CutStreetWings();
            LabelWings();
            FindCut();
            LabelWings();
            Strips();
            JoinWings();

            // ---- width: the controls band, from the bags behind the desks to the reclaim hall
            float cx0 = _core.X0 + _sleeveL, cx1 = _core.X1 - _sleeveR, cw = cx1 - cx0, depth2 = _z2 - _z1;
            float laneArea = N.LanePitch * depth2;
            float need = Math.Max(1, MathF.Ceiling(_pax / N.PerLane)) * laneArea;
            float bags = Math.Max(_pax * N.BaggageArea * k, 0), secs = Math.Max(need, _pax * N.SecurityArea * k), offices = _pax * N.StaffArea * k;
            float claims = Two ? 0.35f * (bags + secs + offices) : _pax * N.ReclaimArea * k;
            float sum = bags + secs + offices + claims;
            float wb = Math.Clamp(cw * bags / sum, 6, 0.4f * cw), ws = Math.Clamp(cw * secs / sum, Math.Min(6, cw * 0.25f), 0.34f * cw), wc = Math.Clamp(cw * claims / sum, Math.Min(10, cw * 0.38f), 0.46f * cw);
            float reclaim = cx1 - wc;
            if (_cut is { } c)
            {
                // the common way out before the border, the way in from abroad beyond it
                reclaim = Math.Min(reclaim, c - 9);
            }
            reclaim = MathF.Round(Math.Max(reclaim, cx0 + 0.42f * cw));
            _claim = reclaim;
            float left = reclaim - cx0;
            float wo = Math.Max(4, left - wb - ws);
            if (wb + ws + wo > left) { float s = left / (wb + ws + wo); wb *= s; ws *= s; wo = left - wb - ws; }
            // what the offices have over their need goes to the lanes and the bags
            float extra = Math.Max(0, wo - Math.Max(5, cw * offices / sum));
            wb += extra * 0.5f;
            ws += extra * 0.3f;
            _bag = MathF.Round(cx0 + wb);
            _sec = MathF.Round(Math.Max(cx0 + wb + ws, _bag + 5));
            if (_claim - _sec < 3) _sec = _claim;   // no offices: security meets the reclaim hall
            _public = _sec == _claim ? _claim : MathF.Round((_sec + _claim) / 2);
        }

        /// <summary>
        /// A side wing beside every band is two: its street end, where no aircraft stands, belongs to the public halls it touches.
        /// </summary>
        private void CutStreetWings()
        {
            foreach (var g in _wings.Where(g => g.Side is 'L' or 'R').ToList())
            {
                float x = g.Side == 'L' ? _core.X0 : _core.X1;
                if (Mouth(g.Area, g.Side, x, _core.Z0, _z1) < 6 || Mouth(g.Area, g.Side, x, _z2, _core.Z1) < 3) continue;
                var street = g.Area.ClipHalf(new Vector2(0, -1), -_z2);
                var rest = g.Area.ClipHalf(new Vector2(0, 1), _z2);
                if (street.Count == 0 || rest.Count == 0 || street.Sum(r => r.Area) < 150) continue;
                bool stands = _stands.Any(s => s.Contact && street.Any(r => r.EdgeDistance(s.Door) < 25 && r.EdgeDistance(s.Door) <= rest.Min(q => q.EdgeDistance(s.Door))));
                if (stands) continue;
                _wings.Remove(g);
                foreach (var part in street.Concat(rest))
                    (part.Area < 60 ? _slivers : _wings).Add(new Wing { Area = part, Side = g.Side, Yaw = part.Area < 60 ? 0 : MainYaw(part) });
            }
        }

        /// <summary>Who a wing is for: airside when it meets the lounge or carries stands, else the street's or the staff's.</summary>
        private void LabelWings()
        {
            foreach (var g in _wings) g.Access = null;
            _sleeveL = _sleeveR = 0;
            float right = _cut is { } c ? c + Strip : float.MaxValue;
            for (bool again = true; again;)
            {
                again = false;
                foreach (var g in _wings)
                {
                    if (g.Access != null) continue;
                    if (g.Side == 'B')
                    {
                        // (what it touches of the border strip between is wall)
                        float home = Mouth(g.Area, 'B', _core.Z1, _core.X0, _cut ?? _core.X1), abroad = Border ? Mouth(g.Area, 'B', _core.Z1, right, _core.X1) : 0;
                        if (Math.Max(home, abroad) >= 3) g.Access = abroad > home ? Access.International : Access.Airside;
                    }
                    else if (g.Side is 'L' or 'R')
                    {
                        bool l = g.Side == 'L';
                        float x = l ? _core.X0 : _core.X1;
                        if (Mouth(g.Area, g.Side, x, _z2, _core.Z1) >= 3) g.Access = !l && Border ? Access.International : Access.Airside;
                    }
                    // a wing off a wing
                    if (g.Access == null)
                        foreach (var o in _wings)
                            if (o.Access is Access.Airside or Access.International && Region.Shared(g.Area, o.Area, out _, out _) >= 3) { g.Access = o.Access; break; }
                    if (g.Access == null) continue;
                    again = true;
                }
                if (again) continue;
                // stands on a wing that only meets the street's or the controls' band: a passage from the lounge along that side
                foreach (var g in _wings)
                {
                    if (g.Access != null || g.Side is not ('L' or 'R')) continue;
                    if (!_stands.Any(s => s.Contact && (g.Area.Contains(s.Door) || g.Area.EdgeDistance(s.Door) < 12))) continue;
                    if (_core.W < 60) { _notes.Add("a wing with stands meets only the street side, and the building is too narrow for a passage to it"); break; }
                    if (g.Side == 'L') _sleeveL = 8; else _sleeveR = 8;
                    g.Access = g.Side == 'R' && Border ? Access.International : Access.Airside;
                    again = true;
                    break;
                }
            }
            foreach (var g in _wings)
            {
                if (g.Access != null) continue;
                bool public_ = g.Side == 'F' && Mouth(g.Area, 'F', _core.Z0, _core.X0, _core.X1) >= 3
                    || g.Side is 'L' or 'R' && Mouth(g.Area, g.Side, g.Side == 'L' ? _core.X0 : _core.X1, _core.Z0, _z1) >= 3;
                g.Access = public_ ? Access.Landside : Access.Staff;
            }
            // a staff wing beside a public or airside one with no way of its own takes the neighbour's side
            foreach (var g in _wings)
                if (g.Access == Access.Staff && EdgeOn(g.Area, true, g.Side == 'L' ? _core.X0 : _core.X1, _z1, _z2) < 3)
                    foreach (var o in _wings)
                        if (o != g && o.Access != Access.Staff && Region.Shared(g.Area, o.Area, out _, out _) >= 3) { g.Access = o.Access; break; }
        }

        /// <summary>
        /// Where the border strip crosses the lounge: the share of passengers beyond it nearest the wanted one, both sides
        /// wide enough, not in the middle of a pier's mouth (which would then be cut in two along it).
        /// </summary>
        private void FindCut()
        {
            int n = InternationalCount();
            if (n == 0) return;
            float x0 = _core.X0, x1 = _core.X1, w = x1 - x0;
            if (w < 68) { _notes.Add("too narrow for a border strip: flights abroad use the common gates"); return; }
            bool known = _stands.Any(s => s.International == true);
            var served = _stands.Where(s => s.Contact).Select(s => (X: Address(s.Door), s.Seats, s.International)).ToList();
            float total = Math.Max(1, served.Sum(s => s.Seats)), wanted = known ? 0 : served.OrderByDescending(s => s.X).Take(n).Sum(s => s.Seats) / total;
            var mouths = new List<(float A, float B)>();
            foreach (var g in _wings.Where(g => g.Side == 'B'))
                foreach (var (a, b) in g.Area.Edges())
                    if (Math.Abs(a.Y - _core.Z1) < 0.02f && Math.Abs(b.Y - _core.Z1) < 0.02f && Math.Abs(a.X - b.X) > 3) mouths.Add((Math.Min(a.X, b.X), Math.Max(a.X, b.X)));
            float best = float.MaxValue;
            float lo = MathF.Ceiling(x0 + Math.Max(0.42f * w + 9, 24)), hi = x1 - Strip - 14;
            for (float c = lo; c <= hi; c += 1)
            {
                float beyond = c + Strip;
                float cost = known
                    ? served.Sum(s => s.International == true != s.X > beyond ? s.Seats : 0) / total
                    : Math.Abs(served.Where(s => s.X > beyond).Sum(s => s.Seats) / total - wanted);
                foreach (var (a, b) in mouths)
                    if (a < beyond && b > c) cost += Math.Max(c - a, b - beyond) < 6 ? 3 : 0.35f;
                cost += Math.Abs(x1 - beyond - w * _in.Country.InternationalShare) / w * 0.2f;
                if (cost >= best) continue;
                best = cost;
                _cut = c;
            }
            if (_cut is not { } cut) return;
            // a pier across the line is cut along it, when it runs that way and both halves have a mouth; else it is all one side's
            foreach (var g in _wings.Where(g => g.Side == 'B').ToList())
            {
                float x = cut + Strip;
                if (g.Area.Min.X > x - 0.5f || g.Area.Max.X < x + 0.5f) continue;
                if (Math.Abs(g.Yaw) > 0.05f || EdgeOn(g.Area, false, _core.Z1, x0, cut) < 8 || EdgeOn(g.Area, false, _core.Z1, x, x1) < 8) continue;
                _wings.Remove(g);
                foreach (var part in g.Area.ClipHalf(new Vector2(1, 0), x).Concat(g.Area.ClipHalf(new Vector2(-1, 0), -x)))
                    (part.Area < 60 ? _slivers : _wings).Add(new Wing { Area = part, Side = 'B', Yaw = g.Yaw });
            }

            float Address(Vector2 p)
            {
                foreach (var g in _wings)
                    if (g.Area.Contains(p) || g.Area.EdgeDistance(p) < 15)
                    {
                        if (g.Side == 'L') return x0;
                        if (g.Side == 'R') return x1;
                        if (g.Side == 'B') { EdgeOn(g.Area, false, _core.Z1, x0, x1, out float mid); return mid; }
                    }
                return p.X;
            }
        }
    }
}
