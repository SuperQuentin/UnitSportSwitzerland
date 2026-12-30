using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Info;

/// <summary>
/// The hanging signs of a terminal, worked out from its walk graph (#2608): from every street door to the desks and every
/// gate, and from every gate to the belts and the street, the next sign is always in sight of the last, on the side its
/// arrow points to. A sign hangs only where a walker would otherwise lose the way. A pure function of the plan.
/// </summary>
public sealed class WayPlan
{
    /// <summary>How far a sign is hung from the last one, and read from, metres.</summary>
    public const float Reach = 25, Read = 30;
    /// <summary>The least room a sign hangs in: a word and its arrow, still large enough to read.</summary>
    private const float Narrowest = 0.95f;
    /// <summary>So far before a cabin's board no sign hangs, metres, where there is another place.</summary>
    private const float BoardFree = 9;
    /// <summary>From a sign at a cabin's corner to its doors, at most.</summary>
    private const float Corner = 5.5f;
    private const float DeskEvery = 8;
    /// <summary>From how far the sign over the door to the other country's part is enough, m.</summary>
    private const float BorderRead = 9;
    /// <summary>A traveller with a bag, metres a second.</summary>
    public const float Pace = 1.2f;
    public const float RowHeight = 0.34f, Under = 2.5f;
    private const float LowUnder = 2.2f;
    /// <summary>The most lines on one sign.</summary>
    public const int MaxRows = 5;

    public TerminalPlan Plan { get; }
    public TerminalWalk Walk { get; }
    /// <summary>What must stay readable behind the signs.</summary>
    public BoardSight Sight { get; }
    public List<WayTarget> Targets { get; } = [];
    public List<WaySign> Signs { get; } = [];
    /// <summary>What could not be signed, in words.</summary>
    public List<string> Notes { get; } = [];
    private readonly List<TerminalWalk.Way?> _ways = [];
    private readonly TerminalWalk.Way? _toilets, _toiletsLanding;
    // which of the gates' targets are another building's
    private readonly HashSet<int> _away = [];
    private readonly Queue<(int Sign, int Target)> _todo = [];
    private readonly HashSet<(int Link, bool Up, int Target)> _landed = [];

    public WayPlan(TerminalPlan plan)
    {
        Plan = plan;
        Walk = new TerminalWalk(plan, lifts: false, rides: false);
        FindTargets();
        // where only a lift goes, the signs lead to the lift
        if (!AllReached()) Walk = new TerminalWalk(plan, lifts: true, rides: false);
        Sight = new BoardSight(plan, Walk);
        foreach (var t in Targets) _ways.Add(Walk.Toward(t.Marks.Select(m => (m.Level, m.At)), lands: t.Kind is WayKind.Exit or WayKind.Reclaim));
        // (those on the way of who lands are for them alone: nobody else gets back up)
        var wc = plan.Zones.Where(z => z.Kind == ZoneKind.Toilets).SelectMany(z => plan.Doors.Where(d => d.To == z.Id && d.Kind == DoorKind.Room)).ToList();
        _toilets = Wc(wc.Where(d => !OnWayOut(d.From)));
        _toiletsLanding = wc.Exists(d => OnWayOut(d.From)) ? Wc(wc) : _toilets;

        foreach (var (level, at, side) in Starts())
            foreach (var t in Targets)
                if (Wanted(side, t, LandAt(level, at)) && float.IsFinite(_ways[t.Id]!.From(level, at))) Lead(null, level, at, t.Id);
        while (_todo.TryDequeue(out var next))
            Follow(Signs[next.Sign], next.Target);
        PairUp();
        foreach (var s in Signs)
        {
            s.Rows = RowsOf(s);
            s.AtBorder = SaidByBorder(s);
        }
        _ways.Clear();
    }

    private bool OnWayOut(int zone) => zone >= 0 && Plan.Zones[zone].Kind == ZoneKind.WayOut;

    private TerminalWalk.Way? Wc(IEnumerable<TerminalDoor> doors) => doors.Select(d => (d.Level, d.At - d.Out * 0.8f)).ToList() is { Count: > 0 } at ? Walk.Toward(at) : null;

    /// <summary>
    /// Signs hung back to back (<see cref="Pair"/>), as far as nobody loses the way by it: a pair near a place where someone
    /// would is taken apart again.
    /// </summary>
    private void PairUp()
    {
        var before = Signs.ConvertAll(s => s.At);
        Pair();
        var lost = Lost();
        for (int k = 0; k < 12 && lost.Count > 0; k++)
        {
            foreach (var trip in lost)
            {
                var moved = Signs.Where(s => s.Behind >= 0 && s.Level == trip.Level && (s.At != before[s.Id] || Signs[s.Behind].At != before[s.Behind])).ToList();
                if (moved.Count > 0) Part(moved.MinBy(s => s.At.DistanceTo(trip.At))!);
            }
            lost = Lost();
        }
        if (lost.Count > 0) foreach (var s in Signs) if (s.Behind >= 0) Part(s);
        // (two that hang in one place were the two sides of a panel from the start: nothing moves)
        foreach (var a in Signs)
            foreach (var b in Signs)
                if (a.Id < b.Id && a.Behind < 0 && b.Behind < 0 && a.Level == b.Level && a.At.DistanceTo(b.At) < 0.05f && a.Faces.Dot(b.Faces) < -0.9f) (a.Behind, b.Behind) = (b.Id, a.Id);

        void Part(WaySign s)
        {
            var other = Signs[s.Behind];
            (s.At, other.At) = (before[s.Id], before[other.Id]);
            s.Behind = other.Behind = -1;
        }

        List<(int Level, Vector2 At)> Lost()
        {
            var l = new List<(int, Vector2)>();
            foreach (var (level, at, from) in Starts())
                foreach (var t in Targets)
                    if (Wanted(from, t, LandAt(level, at)) && WayReader.Find(this, level, at, t.Id) is { Found: false } trip) l.Add((trip.EndLevel, trip.End));
            return l;
        }
    }

    /// <summary>
    /// Two signs that look opposite ways and hang close become the two sides of one panel: apart, the back of one would hide
    /// the other. A link's sign stays over its link.
    /// </summary>
    private void Pair()
    {
        const float along = 3f, aside = 1.6f;
        foreach (var a in Signs)
        {
            if (a.Behind >= 0) continue;
            WaySign? with = null;
            foreach (var b in Signs)
            {
                if (b.Id <= a.Id || b.Behind >= 0 || b.Level != a.Level || Math.Abs(b.Y - a.Y) > 0.01f || a.Link >= 0 && b.Link >= 0 || a.Faces.Dot(b.Faces) > -0.94f) continue;
                var d = b.At - a.At;
                if (Math.Abs(d.Dot(a.Faces)) > along || Math.Abs(d.Dot(new Vector2(a.Faces.Y, -a.Faces.X))) > aside || !Walk.Sees(a.Level, a.At, b.At)) continue;
                if (with == null || d.Length() < with.At.DistanceTo(a.At)) with = b;
            }
            if (with == null) continue;
            (a.Behind, with.Behind) = (with.Id, a.Id);
            if (with.Link >= 0) a.At = with.At;
            else with.At = a.At;
        }
    }

    /// <summary>Where people set out: the street's doors (a satellite's way in), every gate for who lands there, and before every desk, once the bag is gone (#3025).</summary>
    public IEnumerable<(int Level, Vector2 At, WayKind From)> Starts()
    {
        foreach (var d in Plan.Doors)
            if (IsStreet(d)) yield return (d.Level, d.At - d.Out * 1.2f, WayKind.Exit);
        foreach (var g in Plan.Gates)
            if (g.Door >= 0) yield return (Plan.Doors[g.Door].Level, Plan.Doors[g.Door].At - Plan.Doors[g.Door].Out * 1.2f, WayKind.Gate);
        // out of customs: where one looks for the car one has booked (#3231)
        foreach (var d in Plan.Doors)
            if (d.To >= 0 && Plan.Zones[d.From].Access == Access.Arrived && Plan.Zones[d.To].Access == Access.Landside) yield return (d.Level, d.At + d.Out * 1.2f, WayKind.Reclaim);
        // (one for some metres of a row: the next desk sees the same sign)
        var desks = new List<(int Level, Vector2 At, Vector2 Out)>();
        foreach (var a in Plan.Anchors)
        {
            if (a.Kind is not (AnchorKind.Desk or AnchorKind.BagDrop)) continue;
            var at = a.Frame.Out(new Vector2(0, a.D / 2 + 1));
            if (!Walk.Open(a.Level, at) || desks.Exists(d => d.Level == a.Level && d.At.DistanceTo(at) < DeskEvery && d.Out.Dot(a.Frame.AxisZ) > 0.9f)) continue;
            desks.Add((a.Level, at, a.Frame.AxisZ));
            yield return (a.Level, at, WayKind.CheckIn);
        }
    }

    /// <summary>Whose part of a terminal of two countries a place is in, null for the airport's own.</summary>
    public string? LandAt(int level, Vector2 at) => Plan.Second != null && Plan.ZoneAt(level, at, patches: false) is >= 0 and var z ? Plan.Zones[z].Land : null;

    /// <param name="land">Whose part one sets out in: who lands goes out in the country they land in, who comes finds the desks of both; a country's desks are for its own gates.</param>
    public static bool Wanted(WayKind from, WayTarget t, string? land = null) => from switch
    {
        WayKind.Gate => t.Kind is WayKind.Exit or WayKind.Reclaim && t.Land == land,
        WayKind.CheckIn => t.Kind == WayKind.Gate && t.Land == land,
        WayKind.Reclaim => t.Kind == WayKind.Rental && t.Land == land,
        _ => t.Kind is WayKind.Gate or WayKind.CheckIn,
    };

    private bool IsStreet(TerminalDoor d) => d.To < 0 && (Plan.Role == TerminalRole.Satellite ? d.Ref == "link" : d.Kind == DoorKind.Entrance);

    private bool AllReached()
    {
        var way = Walk.Toward(Targets.Where(t => t.Kind == WayKind.Exit).SelectMany(t => t.Marks).Select(m => (m.Level, m.At)));
        if (Starts().Any(s => !float.IsFinite(way.From(s.Level, s.At)))) return false;
        // (a rental up a lift alone does not send everybody else to the lift)
        var streets = Starts().Where(s => s.From == WayKind.Exit).ToList();
        if (streets.Count == 0) return true;
        var from = Walk.From(streets[0].Level, streets[0].At);
        return Targets.Where(t => t.Kind != WayKind.Rental).All(t => t.Marks.Any(m => float.IsFinite(from.To(m.Level, m.At))));
    }

    private void FindTargets()
    {
        void Add(WayKind kind, string? name, Access side, IEnumerable<(int, Vector2, Vector2?)> marks, string? land = null)
        {
            var m = marks.ToList();
            if (m.Count > 0) Targets.Add(new WayTarget(Targets.Count, kind, name, side, m) { Land = land });
        }
        // (a terminal of two countries has all of this twice)
        foreach (string? land in Plan.Second is { } second ? new[] { null, second.Country } : [null])
        {
            Add(WayKind.CheckIn, null, Access.Landside, Plan.Anchors.Where(a => In(a.Zone) && a.Kind == AnchorKind.Board && a.Ref?.StartsWith("desks", StringComparison.Ordinal) == true)
                .Select(a => (a.Level, a.At + a.Frame.AxisZ * 2.5f, (Vector2?)null)), land);
            Add(WayKind.Reclaim, null, Access.Arrived, Plan.Anchors.Where(a => In(a.Zone) && a.Kind == AnchorKind.Board && a.Ref?.StartsWith("belt", StringComparison.Ordinal) == true)
                .Select(a => (a.Level, Beside(a), (Vector2?)null)), land);
            Add(WayKind.Exit, null, Access.Landside, Plan.Doors.Where(d => IsStreet(d) && In(d.From)).Select(d => (d.Level, d.At - d.Out * 0.8f, (Vector2?)-d.Out)), land);
            // the car rentals' fronts, as one place
            Add(WayKind.Rental, null, Access.Landside, Plan.Zones.Where(z => z.Kind == ZoneKind.CarRental && z.Access == Access.Landside && z.Land == land)
                .SelectMany(z => Plan.Doors.Where(d => d.To == z.Id).Select(d => (d.Level, d.At - d.Out * 0.8f, (Vector2?)-d.Out))), land);
            bool In(int zone) => Plan.Zones[zone].Land == land;
        }
        // (two doors with one number are one gate to whoever looks for it)
        foreach (var g in Plan.Gates.Where(g => g.Door >= 0).GroupBy(g => g.Ref).OrderBy(g => g.Key, GateOrder))
            Add(WayKind.Gate, g.Key, g.First().Side, g.Select(Plan.WayTo).Select(d => (d.Level, d.At - d.Out * 0.8f, (Vector2?)-d.Out)), Plan.Zones[g.First().Zone].Land);
        // the gates of another building are at the cabin that goes there
        if (Plan.Role == TerminalRole.Satellite) return;
        foreach (var s in Plan.Stations.Where(s => s.Way.Gates.Length > 0).OrderBy(s => s.Way.Gates, GateOrder))
        {
            _away.Add(Targets.Count(t => t.Kind == WayKind.Gate));
            var d = Plan.Doors[s.Door];
            Add(WayKind.Gate, s.Way.Gates, Access.Airside, [(d.Level, d.At - d.Out * 0.8f, -d.Out)]);
        }
    }

    /// <summary>A free place beside something solid that a board hangs over: round it in widening rings.</summary>
    private Vector2 Beside(TerminalAnchor a)
    {
        for (float r = 0; r < 12; r += 0.5f)
            foreach (var d in new[] { a.Frame.AxisZ, -a.Frame.AxisZ, a.Frame.AxisX, -a.Frame.AxisX })
                if (Walk.Open(a.Level, a.At + d * r)) return a.At + d * r;
        return a.At;
    }

    /// <summary>Gates as people count them: the letters, then the number, then what follows it.</summary>
    public static readonly IComparer<string> GateOrder = Comparer<string>.Create((a, b) =>
    {
        var (x, y) = (Key(a), Key(b));
        int c = string.CompareOrdinal(x.Head, y.Head);
        return c != 0 ? c : x.Number != y.Number ? x.Number.CompareTo(y.Number) : string.CompareOrdinal(a, b);
        static (string Head, int Number) Key(string s)
        {
            int i = 0, n = 0;
            while (i < s.Length && !char.IsAsciiDigit(s[i])) i++;
            string head = s[..i];
            for (; i < s.Length && char.IsAsciiDigit(s[i]) && n < 100000; i++) n = n * 10 + s[i] - '0';
            return (head, n);
        }
    });

    // ── following one target ──

    /// <summary>What a walker does next: the way to a place on this floor, then over a link when the next floor is meant.</summary>
    private void Follow(WaySign s, int target)
    {
        if (s.Link >= 0)
        {
            if (!_landed.Add((s.Link, s.Up, target))) return;
            var l = Plan.Links[s.Link];
            Lead(null, s.Up ? l.UpperLevel : l.LowerLevel, s.Up ? l.Upper : l.Lower, target);
        }
        else Lead(s, s.Level, s.At, target);
    }

    /// <summary>Makes sure that who stands at a point sees the next sign (or the place itself), and hangs one if not.</summary>
    private void Lead(WaySign? from, int level, Vector2 at, int target)
    {
        var way = _ways[target]!;
        var path = way.Path(level, at, 3 * Read);
        if (path.Count == 0) { Notes.Add($"no way from {at} on level {level} to {Name(target)}"); return; }
        float left = way.From(level, at);
        var arrow = from?.Names[target];
        // the place itself
        if (SeesMark(from, arrow, level, at, Targets[target])) return;
        // a sign that says so already
        if (WayReader.Next(this, from, level, at, target, null) is { } seen && way.From(seen.Level, seen.At) < left - 1) return;

        int end = 0;
        while (end + 1 < path.Count && path[end + 1].Level == level && path[end + 1].At.DistanceTo(path[end].At) < 1.1f) end++;
        int link = end + 1 < path.Count ? LinkAt(path[end], path[end + 1]) : -1;
        WaySign? best = null;
        float bestLeft = float.MaxValue;
        // the sign at the stairs, when they are in sight
        if (link >= 0)
        {
            bool up = path[end + 1].Level == Plan.Links[link].UpperLevel;
            var gate = Signs.Find(s => s.Link == link && s.Up == up) ?? AtLink(link, up);
            if (CanLead(from, arrow, level, at, gate) || at.DistanceTo(gate.At) < 2.5f) { if (gate.Id == Signs.Count) Signs.Add(gate); Name(gate, target, path[end..]); return; }
        }
        // a sign that hangs there for others, the furthest along the way
        foreach (var s in Signs)
        {
            if (s.Link >= 0 || s.Level != level || !CanLead(from, arrow, level, at, s) || !NearPath(path, end, s.At) || !Fits(s, target, path, way)) continue;
            float d = way.From(s.Level, s.At);
            if (d < left - 4 && d < bestLeft) { bestLeft = d; best = s; }
        }
        // or the back of one
        WaySign? back = null;
        foreach (var s in Signs)
        {
            if (s.Link >= 0 || s.Level != level || s == from || at.DistanceTo(s.At) is <= 3 or > Reach || s.Faces.Dot(at - s.At) > 0 || !NearPath(path, end, s.At)) continue;
            float d = way.From(s.Level, s.At);
            if (d >= left - 4 || d >= bestLeft - 6 || Signs.Exists(o => o != s && o.Level == level && o.At.DistanceTo(s.At) < 0.7f)) continue;
            var other = new WaySign { Id = Signs.Count, Level = level, At = s.At, Faces = -s.Faces, Y = s.Y, Room = s.Room, Clear = s.Clear };
            if (!CanLead(from, arrow, level, at, other) || !Fits(other, target, path, way) || Onward(way.Path(level, s.At, 8)) < 4) continue;
            (bestLeft, back) = (d, other);
        }
        if (back != null) best = back;
        // who comes along a cabin's front reads its board too late: a sign out from its corner, clear of the board
        if (link < 0 && left < Read && Flag(from, arrow, level, at, target) is { } flag) best = flag;
        // a new one, unless that one is nearly as good; first where it hangs well, then where it hangs at all
        for (int pass = 0; pass < 4 && best == null | pass == 0 && best?.Id != Signs.Count; pass++)
        {
            bool tight = pass > 0, last = pass > 1;
            for (int j = Math.Min(end, (int)(2.5f * Reach / TerminalWalk.Cell)); j >= (last ? 2 : 3); j--)
            {
                var p = path[j].At;
                float d = p.DistanceTo(at);
                if (d < (last ? 1.01f : 1.5f) || d > Reach) continue;
                if (best != null && bestLeft <= left - j * TerminalWalk.Cell + 12) break;
                var zone = Walk.ZoneOf(level, p);
                if (zone < 0 || !tight && !Plan.Zones[zone].IsHall) continue;
                var faces = Square(zone, at - p);
                if (!InCone(from, arrow, at, p) || !Walk.Sees(level, at, p) || !Hangs(level, p, faces, tight, out var room, out var centre) && !(last && room >= Narrowest)) continue;
                if (!Walk.Sees(level, at, centre) || !InCone(from, arrow, at, centre) || Dir(at - centre).Dot(faces) < WayReader.Aside) continue;
                if (!tight && Onward(way.Path(level, centre, 8)) is < 4) continue;
                if (pass < 3 && BeforeCabin(level, centre, 0.7f, null)) continue;
                float clear = Plan.ClearAt(zone, centre), y = Under;
                // where it hangs at all: under the ceiling when it hides a board lower down, and before one only as the last way
                if (last && Hides(level, centre, faces, room, y))
                {
                    if (clear - 2 * RowHeight is var up && up > y && !Hides(level, centre, faces, room, up)) y = up;
                    else if (pass < 3) continue;
                }
                var hung = new WaySign { Id = Signs.Count, Level = level, At = centre, Faces = faces, Y = y, Room = room, Clear = clear };
                if (pass < 3 && Backward(ArrowOn(hung, way.Path(level, centre, Read)))) continue;
                best = hung;
                break;
            }
        }
        if (best != null && best.Id == Signs.Count) Signs.Add(best);
        if (best == null) { Notes.Add($"no sign can lead from {at} on level {level} to {Name(target)}, {left:0} m to go"); return; }
        var on = way.Path(level, best.At, Read);
        Name(best, target, on);
    }

    /// <summary>A sign out from the corner of the cabin to a target, for who comes along its front; null when it is not seen from there.</summary>
    private WaySign? Flag(WaySign? from, WayArrow? arrow, int level, Vector2 at, int target)
    {
        // (the gates of a dock from the terminal, and out of a dock everything that is not in it)
        int n = Plan.Stations.FindIndex(s => Plan.Doors[s.Door] is var d && d.Level == level && Targets[target].Marks.Exists(m => m.Level == level && m.At.DistanceTo(d.At) < 1.5f));
        if (n < 0 || Plan.Anchors.FirstOrDefault(a => a.Kind == AnchorKind.Board && a.Ref == $"cabin {n + 1}") is not { } board) return null;
        int side = board.Frame.In(at).X < 0 ? -1 : 1;
        var faces = board.Frame.AxisX * side;
        // over the board's upper edge, where the hall is high enough; else at the corner further on, behind the board for who comes
        float over = board.Y + TerminalFootprint.BoardHeight(board.W) + 0.05f;
        foreach (var (corner, y) in new[] { (side, Under), (side, over), (-side, Under), (-side, over) })
            if (FlagAt(from, arrow, level, at, board, board.Frame.Out(new Vector2(corner * (board.W / 2 + 0.8f), 1.3f)), faces, y) is { } flag) return flag;
        // under a low ceiling: beside the cabin, as far back from its front as who comes still reads it
        foreach (float back in new[] { 1.4f, 1, 0.6f, 0.2f })
            if (FlagAt(from, arrow, level, at, board, board.Frame.Out(new Vector2(side * (TerminalNorms.Station / 2 + 0.7f), -back)), faces, Under) is { } flag) return flag;
        return null;
    }

    private WaySign? FlagAt(WaySign? from, WayArrow? arrow, int level, Vector2 at, TerminalAnchor board, Vector2 p, Vector2 faces, float y)
    {
        if (at.DistanceTo(p) is < 1.5f or > Reach || Dir(at - p).Dot(faces) < WayReader.Aside || !InCone(from, arrow, at, p) || !Walk.Sees(level, at, p)) return null;
        int zone = Walk.ZoneOf(level, p);
        if (zone < 0 || BeforeCabin(level, p, 0.75f, board) || Plan.ClearAt(zone, p) < y + 2 * RowHeight || Hides(level, p, faces, 2.2f, y) || Signs.Exists(s => s.Level == level && s.At.DistanceTo(p) < 1.5f)) return null;
        return new WaySign { Id = Signs.Count, Level = level, At = p, Faces = faces, Y = y, Room = 2.2f, Clear = Plan.ClearAt(zone, p) };
    }

    private string Name(int target) => $"{Targets[target].Kind} {Targets[target].Ref}".TrimEnd();

    private void Name(WaySign s, int target, List<(int Level, Vector2 At)> on)
    {
        if (s.Names.TryAdd(target, s.Link >= 0 ? s.Up ? WayArrow.Up : WayArrow.Down : ArrowOn(s, on))) _todo.Enqueue((s.Id, target));
    }

    private bool Fits(WaySign s, int target, List<(int, Vector2)> path, TerminalWalk.Way way)
    {
        if (s.Names.ContainsKey(target)) return true;
        var kind = Targets[target].Kind;
        var arrow = ArrowOn(s, way.Path(s.Level, s.At, Read));
        if (Backward(arrow)) return false;
        var lines = s.Names.Select(n => (Targets[n.Key].Kind, Targets[n.Key].Kind == WayKind.Gate ? null : Targets[n.Key].Land, n.Value)).ToHashSet();
        lines.Add((kind, kind == WayKind.Gate ? null : Targets[target].Land, arrow));
        return lines.Count <= MaxRows && s.Y + lines.Count * RowHeight <= s.Clear && (lines.Count <= 2 || s.Link >= 0 || !Hides(s.Level, s.At, s.Faces, s.Room, s.Y, lines.Count));
    }

    /// <summary>How far on the way is seen from its start, metres; all of a short one counts as far.</summary>
    private float Onward(List<(int Level, Vector2 At)> on)
    {
        if (on.Count < 12) return 99;
        float far = 0;
        for (int i = 1; i < on.Count; i++)
        {
            if (on[i].Level != on[0].Level) return 99;
            if (Walk.Sees(on[0].Level, on[0].At, on[i].At)) far = Math.Max(far, on[i].At.DistanceTo(on[0].At));
        }
        return far;
    }

    /// <summary>A sign that sends people back where they came from hangs in the wrong place.</summary>
    private static bool Backward(WayArrow a) => a is WayArrow.Back or WayArrow.BackLeft or WayArrow.BackRight;

    /// <summary>The arrow for a way that starts under a sign: towards the furthest of it that is seen from there.</summary>
    private WayArrow ArrowOn(WaySign s, List<(int Level, Vector2 At)> on)
    {
        var to = s.At + s.Reads;
        for (int i = 1; i < on.Count && on[i].Level == s.Level && on[i].At.DistanceTo(on[i - 1].At) < 1.1f && on[i].At.DistanceTo(s.At) < 14; i++)
            if (on[i].At.DistanceTo(s.At) >= 1 && Walk.Sees(s.Level, s.At, on[i].At)) to = on[i].At;
        return Arrow(s.Reads, to - s.At);
    }

    public static WayArrow Arrow(Vector2 reads, Vector2 to)
    {
        var right = new Vector2(-reads.Y, reads.X);
        float turn = PlanMath.Atan2(to.Dot(right), to.Dot(reads));
        return (WayArrow)(((int)MathF.Round(turn / (MathF.PI / 4)) + 8) % 8);
    }

    /// <summary>The way an arrow points in the plan.</summary>
    public static Vector2 Points(Vector2 reads, WayArrow arrow)
    {
        float a = (int)arrow * MathF.PI / 4;
        return arrow >= WayArrow.Up ? reads : reads * PlanMath.Cos(a) + new Vector2(-reads.Y, reads.X) * PlanMath.Sin(a);
    }

    internal static Vector2 Dir(Vector2 v) => v.Length() is > 1e-4f and var l ? v / l : new Vector2(0, 1);

    /// <summary>Whether a point lies where an arrow sends its reader; anywhere for who has read none yet.</summary>
    internal static bool InCone(WaySign? from, WayArrow? arrow, Vector2 at, Vector2 p) => from == null || arrow is not { } a || Dir(p - at).Dot(Points(from.Reads, a)) >= WayReader.Cone;

    private bool CanLead(WaySign? from, WayArrow? arrow, int level, Vector2 at, WaySign s) => s != from && s.Level == level && at.DistanceTo(s.At) is > 1 and <= Reach
        && WayReader.Faces(s.At, s.Faces, at, s.Link >= 0) && InCone(from, arrow, at, s.At) && (Walk.Sees(level, at, s.At) || ThroughGlass(level, at, s));

    /// <summary>From a jet bridge's landing the board over its own stairs is read through the glass between the two (#3327), which a walk's view takes for a wall.</summary>
    internal bool ThroughGlass(int level, Vector2 at, WaySign s)
    {
        if (s.Link < 0 || s.Up || s.Level != level || at.DistanceTo(s.At) > Glass) return false;
        int stairs = Plan.Links[s.Link].UpperZone, zone = Walk.ZoneOf(level, at);
        return zone >= 0 && Plan.Zones[zone].Kind == ZoneKind.Landing && Plan.Zones[stairs].Kind == ZoneKind.Stairwell && Plan.Doors.Exists(d => d.From == zone && d.To == stairs);
    }

    /// <summary>The farthest that is told of a board through those panes, metres.</summary>
    private const float Glass = 9;

    internal bool SeesMark(WaySign? from, WayArrow? arrow, int level, Vector2 at, WayTarget t) => t.Marks.Any(m => m.Level == level && (m.At.DistanceTo(at) < 2 || m.At.DistanceTo(at) <= Read
        && (m.Faces is not { } f || WayReader.Faces(m.At, f, at, true)) && InCone(from, arrow, at, m.At) && Walk.Sees(level, at, m.At)
        // sent round the corner of a cabin one stands at, one is at its doors
        || from != null && m.At.DistanceTo(at) < Corner && Plan.Stations.Exists(s => Plan.Doors[s.Door].At.DistanceTo(m.At) < 1.5f) && InCone(from, arrow, at, m.At)));

    private static bool NearPath(List<(int Level, Vector2 At)> path, int end, Vector2 p)
    {
        for (int i = 0; i <= end; i++) if (path[i].At.DistanceTo(p) < 8) return true;
        return false;
    }

    private int LinkAt((int Level, Vector2 At) a, (int Level, Vector2 At) b)
    {
        for (int i = 0; i < Plan.Links.Count; i++)
        {
            var l = Plan.Links[i];
            if (l.LowerLevel == a.Level && l.UpperLevel == b.Level && l.CarriesUp && l.Lower.DistanceTo(a.At) < 2.2f && l.Upper.DistanceTo(b.At) < 2.2f
                || l.UpperLevel == a.Level && l.LowerLevel == b.Level && l.CarriesDown && l.Upper.DistanceTo(a.At) < 2.2f && l.Lower.DistanceTo(b.At) < 2.2f) return i;
        }
        return -1;
    }

    /// <summary>The sign over a link's entry; it hangs once somebody is sent there.</summary>
    private WaySign AtLink(int link, bool up)
    {
        var l = Plan.Links[link];
        // who rides reads it walking in: along the run on the way up, against it down; a lift has its doors at one side
        bool lift = l.FromFront;
        var into = up || lift ? l.Frame.AxisZ : -l.Frame.AxisZ;
        var at = l.Frame.Out(new Vector2(l.Lane(!up), up || lift ? -0.1f : l.Run + 0.1f));
        int level = up ? l.LowerLevel : l.UpperLevel;
        float room = Math.Max(2.4f, l.Width), clear = Plan.ClearAt(up ? l.LowerZone : l.UpperZone, at);
        // (a jet bridge's stairwell is low: two lines go a hand lower there)
        float under = !up && Plan.Zones[l.UpperZone].Kind == ZoneKind.Stairwell ? Math.Clamp(clear - 2 * RowHeight - 0.02f, LowUnder, Under) : Under, y = under;
        // it has to be there: as much higher as frees a board behind it
        bool free = false;
        for (float over = under; over + 2 * RowHeight <= clear; over += 0.2f)
            if (!Hides(level, at, -into, room, over)) { y = over; free = true; break; }
        // under a low ceiling with one line, which leaves room above the board for no second
        for (float over = under; !free && over + RowHeight <= clear; over += 0.2f)
            if (!Hides(level, at, -into, room, over, 1)) { y = over; free = true; }
        return new WaySign { Id = Signs.Count, Level = level, At = at, Faces = -into, Y = y, Room = room, Clear = clear, Link = link, Up = up };
    }

    /// <summary>The way a sign looks, square with its hall.</summary>
    private Vector2 Square(int zone, Vector2 to)
    {
        var f = Plan.Zones[zone].Frame;
        float x = to.Dot(f.AxisX), z = to.Dot(f.AxisZ);
        return Math.Abs(x) > Math.Abs(z) ? f.AxisX * Math.Sign(x) : f.AxisZ * (z < 0 ? -1 : 1);
    }

    /// <summary>Whether a sign can hang at a point: free air across, no other sign or board in it; moved off a wall when it is near one.</summary>
    private bool Hangs(int level, Vector2 p, Vector2 faces, bool tight, out float room, out Vector2 centre)
    {
        var across = new Vector2(-faces.Y, faces.X);
        int zone = Walk.ZoneOf(level, p);
        float Free(int sign)
        {
            float d = 0;
            while (d < 5 && Walk.ZoneOf(level, p + across * (sign * (d + 0.25f))) == zone) d += 0.25f;
            return d;
        }
        float a = Free(-1), b = Free(1);
        room = Math.Min(a + b - 0.4f, 5);
        float half = Math.Min(tight ? 0.8f : 2.2f, (a + b) / 2);
        centre = p + across * (Math.Max(0, half - a) - Math.Max(0, half - b));
        if (tight) room = Math.Min(room, 2 * Math.Min(a, b) + 0.4f);
        if (room < (tight ? Narrowest : 2.2f) || Plan.ClearAt(zone, centre) < Under + 2 * RowHeight) return false;
        // moved off a wall it may hang in a slit behind a room, where nobody gets to
        var under = centre;
        if (centre != p && !_ways.Exists(w => w != null && float.IsFinite(w.From(level, under)))) return false;
        foreach (var s in Signs)
            if (s.Level == level && s.At.DistanceTo(centre) < (tight ? 1.5f : s.Link >= 0 ? 3 : 5) && !(s.Faces.Dot(faces) < -0.9f && Math.Abs((s.At - centre).Dot(faces)) < 0.6f && Math.Abs((s.At - centre).Dot(across)) < 0.6f)) return false;
        if (BeforeCabin(level, centre, 2, null) || Hides(level, centre, faces, room, Under)) return false;
        foreach (var o in Plan.Anchors)
            if (o.Kind == AnchorKind.Board && o.Level == level && Math.Abs((o.At - centre).Dot(faces)) < (tight ? 0.4f : 1.2f) && Math.Abs((o.At - centre).Dot(across)) < o.W / 2 + (tight ? 1.2f : 2.2f)) return false;
        return true;
    }

    /// <summary>Whether a sign of so many lines there, as wide as it can be, would hide a board from its readers.</summary>
    private bool Hides(int level, Vector2 at, Vector2 faces, float room, float y, int lines = 2) => Sight.Hidden(level, at, faces, room, y, y + lines * RowHeight) > BoardSight.Least;

    /// <summary>Whether a point is before the board over a cabin's doors, or so far beside: it says where one goes, nothing hangs in its way.</summary>
    private bool BeforeCabin(int level, Vector2 p, float beside, TerminalAnchor? but)
    {
        foreach (var o in Plan.Anchors)
            if (o != but && o.Kind == AnchorKind.Board && o.Level == level && o.Ref?.StartsWith("cabin", StringComparison.Ordinal) == true && o.Frame.In(p) is var q && q.Y is > 0 and < BoardFree && Math.Abs(q.X) < o.W / 2 + beside) return true;
        return false;
    }

    // ── what it says ──

    /// <summary>The other country, where a sign shows the way to that country's part (its gates have their names).</summary>
    private string? Other(WaySign s, int target) =>
        Plan.Second is { } two && Targets[target] is { Kind: not WayKind.Gate } t && LandAt(s.Level, s.At) != t.Land ? t.Land ?? two.Home : null;

    /// <summary>Whether all a sign says is on the sign over the border's door too, which one reads from there: "Secteur France" three times in 6 m.
    /// The back of another sign says it all the same: blank, it would hide the door's.</summary>
    private bool SaidByBorder(WaySign s) => s.Link < 0 && s.Behind < 0 && s.Rows.Count > 0 && s.Rows.TrueForAll(r => r.Sector != null && !r.Toilets && r.Sector == s.Rows[0].Sector)
        && Plan.Anchors.Exists(a => a.Kind == AnchorKind.Sign && a.Level == s.Level && a.Ref == $"land {s.Rows[0].Sector}" && a.Frame.AxisZ.Dot(s.Faces) > 0.7f
            && a.At.DistanceTo(s.At) < BorderRead && (a.At - s.At).Dot(s.Reads) > -1 && Walk.Sees(s.Level, s.At, a.At + a.Frame.AxisZ * 0.3f));

    private List<WayRow> RowsOf(WaySign s)
    {
        var rows = new List<WayRow>();
        var gates = Targets.Where(t => t.Kind == WayKind.Gate).ToList();
        WayArrow? wc = null;
        var toilets = OnWayOut(Walk.ZoneOf(s.Level, s.At)) ? _toiletsLanding : _toilets;
        if (s.Link < 0 && toilets != null && toilets.From(s.Level, s.At) < 60) wc = ArrowOn(s, toilets.Path(s.Level, s.At, Read));
        foreach (var group in s.Names.GroupBy(n => (Targets[n.Key].Kind, Sector: Other(s, n.Key), n.Value)).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Value).ThenBy(g => g.Key.Sector, StringComparer.Ordinal))
        {
            float far = group.Max(n => _ways[n.Key]!.From(s.Level, s.At));
            string? names = null;
            bool all = false;
            if (group.Key.Kind == WayKind.Gate)
            {
                all = gates.Count > 2 && group.Count() == gates.Count;
                names = Runs(gates.Select(g => g.Ref!).ToList(), group.Select(n => gates.FindIndex(g => g.Id == n.Key)).OrderBy(i => i).ToList(), _away);
            }
            bool here = wc == group.Key.Value;
            if (here) wc = null;
            rows.Add(new WayRow(group.Key.Kind, group.Key.Value, names, Math.Max(1, (int)MathF.Ceiling(far / Pace / 60)), all, here) { Sector = group.Key.Sector });
        }
        return rows;
    }

    /// <summary>Gates in few words: neighbours in the terminal's own order become "A1–A4".</summary>
    /// <param name="away">Those that are already a building's gates in few words.</param>
    public static string Runs(List<string> order, List<int> picked, IReadOnlySet<int>? away = null)
    {
        var parts = new List<string>();
        for (int i = 0; i < picked.Count;)
        {
            int j = i;
            while (away?.Contains(picked[i]) != true && j + 1 < picked.Count && picked[j + 1] == picked[j] + 1 && away?.Contains(picked[j + 1]) != true) j++;
            if (j - i >= 2) parts.Add($"{order[picked[i]]}–{order[picked[j]]}");
            else for (int k = i; k <= j; k++) parts.Add(order[picked[k]]);
            i = j + 1;
        }
        return string.Join(", ", parts);
    }
}
