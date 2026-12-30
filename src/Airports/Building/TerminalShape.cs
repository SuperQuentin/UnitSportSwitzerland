using Godot;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

/// <summary>A cut in a wall piece, metres along it and over its floor: a door's opening, a window, or a room's back standing against it.</summary>
public readonly record struct WallCut(float U0, float U1, float Bottom, float Top, WallCutKind Kind, int Door = -1);

/// <summary><see cref="Blind"/>: glass from outside where a room stands against the wall; the inside knows nothing of it.</summary>
public enum WallCutKind { Window, Door, Blind }

/// <summary>At most about 12 m of a level's wall with what is cut in it: what a section's inside and the shell both build, so they line up.</summary>
/// <param name="Clear">The headroom of its hall there.</param>
/// <param name="Roofed">Whether the building's roof is on it, or an arm's.</param>
public sealed record WallPiece(TerminalWall Wall, float FromY, float TopY, IReadOnlyList<WallCut> Cuts, float Clear = 0, bool Roofed = false)
{
    public Vector2 Middle => (Wall.A + Wall.B) / 2;
    public Vector2 At(float u, float outward) => Wall.A + Wall.Along * u + Wall.Out * outward;
}

/// <summary>One section of a terminal: a level's floor in a 40 m square, built and dropped by itself.</summary>
public readonly record struct TerminalTile(int Level, int I, int J)
{
    public const float Size = 40;
    public Rect Square => new(I * Size, J * Size, (I + 1) * Size, (J + 1) * Size);
    public static TerminalTile Of(int level, Vector2 p) => new(level, (int)MathF.Floor(p.X / Size), (int)MathF.Floor(p.Y / Size));
}

/// <summary>
/// A plan made ready to be built (#2579): its walls in pieces with their openings, its sections, and how high everything
/// goes. Plain data, made once per terminal; every section and the shell read the same one, on any thread.
/// </summary>
public sealed class TerminalShape
{
    /// <summary>How far a wall's face stands in from its line: a room's own walls (<see cref="RoomShapes.WallInset"/>).</summary>
    public const float Inset = RoomShapes.WallInset;

    public TerminalPlan Plan { get; }
    /// <summary>Its jet bridges (#424), each with the door that slides aside to it; none where the plan stands by itself.</summary>
    public IReadOnlyList<UnitSport.Airports.Bridges.SiteBridges.Built> Bridges { get; init; } = [];
    /// <summary>Whether a door leads into a bridge, which has its leaves.</summary>
    public bool Bridged(int door)
    {
        foreach (var b in Bridges) if (b.Bridge.Door == door) return true;
        return false;
    }

    /// <summary>The stairs from its gates over the apron that have no bridge (#3177).</summary>
    public IReadOnlyList<UnitSport.Airports.Bridges.BridgePlan> Stairs { get; init; } = [];

    /// <summary>How the passengers of each stand's gate get there (#3102), by the stand's id; none where the plan stands by itself.</summary>
    public IReadOnlyDictionary<string, UnitSport.Airports.People.GateWay> Ways { get; init; } = new Dictionary<string, UnitSport.Airports.People.GateWay>();
    /// <summary>Whether one goes out onto the apron through a gate's door: it has leaves that slide aside, as the buses' doors have.</summary>
    public bool Opens(int door)
    {
        if (Plan.Doors[door] is { Kind: DoorKind.Apron, To: TerminalDoor.Outside }) return true;
        foreach (var g in Plan.Gates) if (g.Door == door && Ways.TryGetValue(g.Stand, out var way) && way.Way == UnitSport.Airports.People.ApronWay.Foot) return true;
        return false;
    }

    public IReadOnlyList<WallPiece> Walls { get; }
    public IReadOnlyList<TerminalTile> Tiles { get; }
    private readonly Dictionary<TerminalTile, List<WallPiece>> _wallsOf = [];
    private readonly Dictionary<TerminalTile, List<TerminalZone>> _roomsOf = [];

    public TerminalShape(TerminalPlan plan)
    {
        Plan = plan;
        var walls = new List<WallPiece>();
        var tiles = new SortedSet<TerminalTile>(Comparer<TerminalTile>.Create((a, b) => (a.Level, a.I, a.J).CompareTo((b.Level, b.I, b.J))));
        foreach (var level in plan.Levels)
        {
            foreach (var w in TerminalWall.Of(plan, level.Index)) Cut(w, level, walls);
            foreach (var z in plan.Zones)
                if (z.Level == level.Index && z.IsHall)
                    foreach (var p in z.Pieces)
                        for (var a = TerminalTile.Of(level.Index, p.Min); a.Square.X0 < p.Max.X; a = a with { I = a.I + 1 })
                            for (var b = a; b.Square.Z0 < p.Max.Y; b = b with { J = b.J + 1 })
                                if (p.ClipRect(b.Square).Count > 0) tiles.Add(b);
        }
        Walls = walls;
        foreach (var w in walls) Of(_wallsOf, Nearest(w.Wall.Level, w.Middle)).Add(w);
        foreach (var z in plan.Zones) if (!z.IsHall && !z.Patch) Of(_roomsOf, Nearest(z.Level, z.Middle)).Add(z);
        Tiles = tiles.ToList();

        TerminalTile Nearest(int level, Vector2 p)
        {
            var t = TerminalTile.Of(level, p);
            if (tiles.Contains(t)) return t;
            tiles.Add(t);
            return t;
        }
        static List<T> Of<T>(Dictionary<TerminalTile, List<T>> d, TerminalTile t) => d.TryGetValue(t, out var l) ? l : d[t] = [];
    }

    public IReadOnlyList<WallPiece> WallsOf(TerminalTile t) => _wallsOf.TryGetValue(t, out var l) ? l : [];
    public IReadOnlyList<TerminalZone> RoomsOf(TerminalTile t) => _roomsOf.TryGetValue(t, out var l) ? l : [];
    public float Y(int level) => Plan.Levels[level].Y;

    /// <summary>The roof over the building's body, and those of its arms with their height; the mouths, each with the hall it opens into.</summary>
    public (Region Body, IReadOnlyList<(Region Floor, float Y)> Arms) Roofs()
    {
        var body = Plan.Outline;
        var arms = new List<(Region, float)>();
        foreach (var (z, a) in Mouths)
            if (body.Split(a.A, a.B) is { } parts) { body = parts.Right; arms.Add((parts.Left, Y(z.Level) + TerminalArm.Roof)); }
        return (body, arms);
    }

    public IEnumerable<(TerminalZone Hall, TerminalArm Arm)> Mouths => Plan.Zones.SelectMany(z => z.Arms.Select(a => (z, a)));

    /// <summary>The storeys of a wall over what is under it, from its lower to its upper edge: as high as the building's own, none where that is not the height of a window.</summary>
    public IReadOnlyList<(float From, float To)> Storeys(float from, float to)
    {
        if (to - from < 2.8f) return [];
        int n = Math.Max(1, (int)((to - from) / Plan.Storey + 0.5f));
        return [.. Enumerable.Range(0, n).Select(i => (from + (to - from) * i / n, from + (to - from) * (i + 1) / n))];
    }

    /// <summary>The floor over a point of a level, or the roof.</summary>
    public float Above(int level, Vector2 p)
    {
        float best = Plan.Height, y = Y(level);
        foreach (var l in Plan.Levels)
            if (l.Y > y + 0.1f && l.Y < best && (!l.Mezzanine || Plan.Zones.Any(z => z.Level == l.Index && z.IsHall && z.Holds(p)))) best = l.Y;
        return best;
    }

    /// <summary>Whether a zone's outside walls are glass: where passengers wait and look out, not where the bags and the staff are.</summary>
    public static bool Glazed(TerminalZone z) => z.Kind is not (ZoneKind.Staff or ZoneKind.BaggageHall or ZoneKind.Security or ZoneKind.Customs or ZoneKind.PassportIn or ZoneKind.PassportOut);

    private void Cut(TerminalWall w, TerminalLevel level, List<WallPiece> into)
    {
        float len = w.Length;
        var d = w.Along;
        var zone = Plan.Zones[w.Zone];
        var cuts = new List<WallCut>();
        for (int i = 0; i < Plan.Doors.Count; i++)
        {
            var door = Plan.Doors[i];
            if (door.Level != level.Index || Math.Abs(door.Out.Dot(w.Out)) < 0.95f || Math.Abs((door.At - w.A).Dot(w.Out)) > 0.12f) continue;
            float u = (door.At - w.A).Dot(d);
            float a = u - door.Width / 2, b = u + door.Width / 2;
            // (an opening may go on past the end of this wall, into the next one of the same two halls)
            bool on = door.Kind == DoorKind.Opening && door.Ref == null && door.To >= 0 && (door.From, door.To) is var (from, to) && (from == w.Zone && to == w.Other || from == w.Other && to == w.Zone);
            if ((u < 0 || u > len) && !on) continue;
            a = on && a < -0.05f ? 0 : Math.Max(0.1f, a);
            b = on && b > len + 0.05f ? len : Math.Min(len - 0.1f, b);
            // a wide way between two halls goes up to a beam under the lower ceiling
            float top = door.Kind == DoorKind.Opening && door.Ref == null ? Math.Max(door.Height, Math.Min(zone.Clear, w.Other >= 0 ? Plan.Zones[w.Other].Clear : zone.Clear) - 0.5f) : door.Height;
            if (b - a > 0.5f) cuts.Add(new WallCut(a, b, 0, w.Other == TerminalWall.Drop ? zone.Clear : top, WallCutKind.Door, i));
        }
        cuts.Sort((x, y) => x.U0.CompareTo(y.U0));
        for (int i = cuts.Count - 1; i > 0; i--) if (cuts[i].U0 < cuts[i - 1].U1 + 0.02f) cuts.RemoveAt(i);

        // broken into pieces of 12 m or so, never through a door
        int n = Math.Max(1, (int)MathF.Round(len / 12));
        var stops = new List<float> { 0 };
        for (int i = 1; i < n; i++)
        {
            float at = len * i / n;
            foreach (var c in cuts) if (at > c.U0 - 0.4f && at < c.U1 + 0.4f) at = c.U1 + 0.4f;
            if (at > stops[^1] + 1 && at < len - 1 && !cuts.Any(c => at > c.U0 - 0.3f && at < c.U1 + 0.3f)) stops.Add(at);
        }
        stops.Add(len);
        // and at an arm's mouth, where the roof goes down
        foreach (var arm in zone.Arms)
            foreach (var m in new[] { arm.A, arm.B })
                if (Math.Abs((m - w.A).Dot(w.Out)) < 0.03f && (m - w.A).Dot(d) is var at && at > 0.05f && at < len - 0.05f && !cuts.Any(c => at > c.U0 - 0.05f && at < c.U1 + 0.05f))
                {
                    stops.RemoveAll(s => s > 0 && s < len && Math.Abs(s - at) < 1);
                    stops.Add(at);
                }
        stops.Sort();
        for (int i = 0; i + 1 < stops.Count; i++)
        {
            var (u0, u1) = (stops[i], stops[i + 1]);
            var part = w with { A = w.A + d * u0, B = w.A + d * u1 };
            var mine = cuts.Where(c => c.U0 >= u0 - 0.01f && c.U1 <= u1 + 0.01f).Select(c => c with { U0 = c.U0 - u0, U1 = c.U1 - u0 }).ToList();
            float l = u1 - u0;
            var inside = part.A + (part.B - part.A) / 2 - w.Out * 0.3f;
            bool arm = zone.Arms.Exists(a => a.Floor.Contains(inside));
            float clear = arm ? Math.Min(zone.Clear, TerminalArm.Clear) : zone.Clear;
            if (w.Other == TerminalWall.Outside && Glazed(zone) && !Plan.AtTower((part.A + part.B) / 2, w.Out))
            {
                // glass in what the doors leave, sill to a beam under the ceiling
                float top = Math.Min(clear - 0.45f, 9), from = 0;
                // but a room built against the wall has a panel behind it, not its back in the window: blind glass from outside
                var backs = Backs(new WallPiece(part, 0, 0, []), w.Zone, w.Out, 0.5f).Select(b => (U0: b.U0 - 0.1f, U1: b.U1 + 0.1f)).OrderBy(b => b.U0).ToList();
                foreach (var (d0, d1) in mine.Select(c => (c.U0, c.U1)).Append((l, l)).ToList())
                {
                    foreach (var b in backs)
                    {
                        if (b.U1 <= from || b.U0 >= d0) continue;
                        Pane(from, b.U0, WallCutKind.Window);
                        Pane(Math.Max(from, b.U0), Math.Min(b.U1, d0), WallCutKind.Blind);
                        from = Math.Min(b.U1, d0);
                    }
                    Pane(from, d0, WallCutKind.Window);
                    from = Math.Max(from, d1);
                }
                void Pane(float a, float b, WallCutKind kind) { if (b - a > 1.1f && top > 1.6f) mine.Add(new WallCut(a + 0.15f, b - 0.15f, 0.3f, top, kind)); }
                mine.Sort((x, y) => x.U0.CompareTo(y.U0));
            }
            float over = Above(level.Index, inside);
            into.Add(new WallPiece(part, level.Y, arm ? level.Y + TerminalArm.Roof : over, mine, clear, arm || over >= Plan.Height - 0.01f));
        }
    }

    /// <summary>A hall's rooms at a level with a wall on this wall's line: the stretches where the hall's own face would lie in the room's.</summary>
    public IEnumerable<(float U0, float U1, float Clear)> Backs(WallPiece w, int zone, Vector2 outward, float near = 0.03f)
    {
        foreach (var z in Plan.Zones)
        {
            if (z.Parent != zone || z.Patch || z.Room is not { } r) continue;
            Vector2[] c = [z.Frame.Out(new(r.X0, r.Z0)), z.Frame.Out(new(r.X1, r.Z0)), z.Frame.Out(new(r.X1, r.Z1)), z.Frame.Out(new(r.X0, r.Z1))];
            for (int i = 0; i < 4; i++)
            {
                var (p, q) = (c[i], c[(i + 1) % 4]);
                if (Math.Abs((p - w.Wall.A).Dot(outward)) > near || Math.Abs((q - w.Wall.A).Dot(outward)) > near) continue;
                float a = (p - w.Wall.A).Dot(w.Wall.Along), b = (q - w.Wall.A).Dot(w.Wall.Along);
                if (a > b) (a, b) = (b, a);
                (a, b) = (Math.Max(0, a), Math.Min(w.Wall.Length, b));
                if (b - a > 0.05f) yield return (a, b, z.Clear);
            }
        }
    }

    /// <summary>What is left of floor once turned rectangles are cut out of it.</summary>
    public static List<Region> Without(List<Region> floor, IEnumerable<(Turn Frame, Rect R)> holes)
    {
        foreach (var (f, r) in holes)
        {
            var next = new List<Region>();
            foreach (var p in floor)
            {
                if (p.ClipRect(r, f).Sum(x => x.Area) < 0.02f) { next.Add(p); continue; }
                const float far = float.PositiveInfinity;
                next.AddRange(p.ClipRect(new Rect(-far, -far, r.X0, far), f));
                next.AddRange(p.ClipRect(new Rect(r.X1, -far, far, far), f));
                next.AddRange(p.ClipRect(new Rect(r.X0, -far, r.X1, r.Z0), f));
                next.AddRange(p.ClipRect(new Rect(r.X0, r.Z1, r.X1, far), f));
            }
            floor = next;
        }
        return floor;
    }

    /// <summary>The opening an escalator, a stair or a lift comes up through in the floor above.</summary>
    public static Rect Shaft(TerminalLink l) => new(-l.Width / 2, 0, l.Width / 2, l.Kind == LinkKind.Lift ? l.Run : l.Run - 0.05f);
}
