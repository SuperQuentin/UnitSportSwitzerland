using System.Numerics;

namespace UnitSport.Interiors;

/// <summary>One rule judged on a room (or on a piece of it): met or broken, and why the rule exists.</summary>
public sealed record HResult(string Id, bool Main, bool Met, string Reason, string Detail = "");

/// <summary>A room's rules, judged: <see cref="Met"/> of <see cref="Total"/> that apply.</summary>
public sealed class HReport
{
    public HKind Kind;
    public readonly List<HResult> Results = new();
    public int Met => Results.Count(r => r.Met);
    public int Total => Results.Count;
    public IEnumerable<HResult> Broken => Results.Where(r => !r.Met);
    /// <summary>The rules of a bed, a desk, a sofa or a stove that are broken: the ones an author is warned about.</summary>
    public IEnumerable<HResult> BrokenMain => Broken.Where(r => r.Main);

    public string Line(string room) =>
        $"feng shui: {room} {Met}/{Total}" + (Broken.Any() ? ", broken: " + string.Join("; ", Broken.Select(b => b.Id + (b.Detail.Length > 0 ? " (" + b.Detail + ")" : ""))) : "");
}

/// <summary>
/// A furnishing rule: its id, whether it is about a main piece (a bed, a desk, a sofa, a stove), whether it can be judged from a
/// piece and the room alone (<see cref="Pre"/>: the placer scores candidates by these) or needs what is placed round it, its
/// weight, the reason for it in one line, and the test (null: the rule does not apply here).
/// </summary>
public sealed record HRule(string Id, bool Main, bool Pre, float Weight, string Reason, HRole? Role, HKind[]? Kinds,
    Func<HRoom, IReadOnlyList<HPiece>, HPiece?, bool?> Test);

/// <summary>
/// The rules of a custom interior's furnishing (#2486), in one table. They come from the feng shui and Bagua tradition of
/// arranging rooms, taken as a design tradition (a bed that sees the door, a clear path, a balance of materials), not as a claim
/// about health or luck. The placer picks the candidate that meets most; <see cref="Score"/> reports a finished room.
/// </summary>
public static class HarmonyRules
{
    private static readonly HKind[] Living = [HKind.Living], Sleeping = [HKind.Bedroom], Dwelling = [HKind.Living, HKind.Bedroom, HKind.Office, HKind.Dining];
    private static readonly HKind[] Balanced = [HKind.Living, HKind.Bedroom, HKind.Office];

    public static readonly HRule[] Table =
    [
        // bed
        new("bed.head-wall", true, true, 3, "a headboard is backed by a solid wall, not a door or an open side", HRole.Bed, null,
            (r, a, p) => Backed(r, p!, 0.85f)),
        new("bed.no-window", true, true, 3, "no window over the head: light and draughts, and nothing to lean on", HRole.Bed, null,
            (r, a, p) => !BackCover(r, p!).Window),
        new("bed.sees-door", true, true, 2, "from the pillow the door is in view: the commanding position", HRole.Bed, null,
            (r, a, p) => Sees(r, Seat(p!)) ),
        new("bed.not-in-door-line", true, true, 3, "feet or side straight in the door's line is the 'coffin' position", HRole.Bed, null,
            (r, a, p) => r.Doors.Any() ? !InLine(r, p!.Rect) : null),
        new("bed.no-toilet-wall", false, true, 1, "not against a wall shared with a toilet", HRole.Bed, null,
            (r, a, p) => r.ToiletWalls.Count == 0 ? null : !OnToiletWall(r, p!)),
        new("bed.pair", false, false, 1, "a bedside table on both sides of a double bed, on one side of a single", HRole.Bed, null,
            (r, a, p) => Sides(a, p!) >= (p!.W >= 1.3f ? 2 : 1)),
        new("bed.no-mirror", false, false, 1, "no mirror or TV faces the bed", HRole.Bed, null,
            (r, a, p) => !a.Any(m => m.Role is HRole.Mirror or HRole.Tv && m.Front.Dot(Unit(p!.Centre - m.Centre)) > 0.7f && r.Los(m.Centre, p.Centre))),

        // desk
        new("desk.back-wall", true, true, 3, "a solid wall behind the sitter", HRole.Desk, null,
            (r, a, p) => { var (s, _) = Seat(p!); float d = r.Ray(s, p!.Front, out var hit); return d <= 1.15f && r.OpeningAt(hit + p.Front * -0.1f, 0.5f) == null; }),
        new("desk.sees-door", true, true, 2, "the sitter sees the door without turning", HRole.Desk, null,
            (r, a, p) => Sees(r, Seat(p!))),
        new("desk.not-in-door-line", true, true, 2, "not in the line between door and room", HRole.Desk, null,
            (r, a, p) => r.Doors.Any() ? !InLine(r, p!.Rect) && !InLine(r, new HRect(Seat(p).Pos.X - 0.2f, Seat(p).Pos.Y - 0.2f, Seat(p).Pos.X + 0.2f, Seat(p).Pos.Y + 0.2f)) : null),
        new("desk.far-view", true, true, 1, "not facing a wall at close range", HRole.Desk, null,
            (r, a, p) => r.Ray(Seat(p!).Pos, p!.Back, out _) >= 2.0f),

        // sofa
        new("sofa.back-wall", true, true, 3, "a solid wall behind the sofa, with no door in it", HRole.Sofa, null,
            (r, a, p) => { var c = BackCover(r, p!); return c.Solid >= 0.9f && !c.Door; }),
        new("sofa.sees-door", true, true, 2, "the sofa does not turn its back on the door", HRole.Sofa, null,
            (r, a, p) => Sees(r, Seat(p!))),
        new("sofa.focus", false, true, 1, "a TV or a bare wall to look at, opposite", HRole.Sofa, null,
            (r, a, p) => Focus(r, a, p!)),
        new("sofa.coffee", false, false, 1, "a coffee table centred before the sofa", HRole.Sofa, null,
            (r, a, p) => r.Area < 12 ? null : a.Any(t => t.Role == HRole.CoffeeTable && Along(p!, t) is var (u, v) && MathF.Abs(u) <= 0.3f && v > p!.D / 2 && v < p.D / 2 + 1.0f)),
        new("sofa.group", false, false, 1, "an armchair closes the conversation group", HRole.Sofa, null,
            (r, a, p) => r.Area < 16 ? null : a.Any(t => t.Role == HRole.Armchair && t.Centre.DistanceTo(p!.Centre) < 3f)),
        new("sofa.rug", false, false, 1, "a rug under the group", HRole.Sofa, null,
            (r, a, p) => r.Area < 12 ? null : a.Any(t => t.Role == HRole.Rug && t.Rect.Contains(p!.Centre + p.Front * (p.D / 2 + 0.55f)))),

        // dining
        new("dining.centred", false, true, 2, "the table centred in the free space", HRole.Table, [HKind.Dining],
            (r, a, p) => p!.Centre.DistanceTo(Free(r)) <= 0.9f),
        new("dining.pairs", false, false, 1, "chairs in pairs", HRole.Table, [HKind.Dining],
            (r, a, p) => a.Count(c => c.Role == HRole.Chair && c.Rect.Gap(p!.Rect) < 0.5f) is var n && n >= 2 && n % 2 == 0),
        new("dining.not-between-doors", false, true, 1, "the table is not in the line between two doors", HRole.Table, [HKind.Dining],
            (r, a, p) => r.Doors.Count() < 2 ? null : !DoorLines(r).Any(l => p!.Rect.Grow(0.1f).Crosses(l.A, l.B))),

        // kitchen
        new("kitchen.stove-gap", true, true, 3, "fire and water apart: 0.6 m or a counter between the stove and the sink or the fridge", HRole.Stove, null,
            (r, a, p) => WetOrCold(a).Any() ? WetOrCold(a).All(q => q.Rect.Gap(p!.Rect) >= 0.6f || a.Any(c => c.Role == HRole.Counter && c.Rect.Crosses(q.Centre, p.Centre))) : null),
        new("kitchen.stove-opposite", true, true, 2, "the stove does not face the sink or the fridge straight across", HRole.Stove, null,
            (r, a, p) => WetOrCold(a).Any() ? !WetOrCold(a).Any(q => Along(p!, q) is var (u, v) && v > 0.3f && v < 2.4f && MathF.Abs(u) < 0.6f && q.Front.Dot(p.Front) < -0.5f) : null),
        new("kitchen.stove-window", true, true, 2, "no window over the stove", HRole.Stove, null,
            (r, a, p) => !BackCover(r, p!).Window),
        new("kitchen.cook-door", false, true, 1, "the cook does not stand with their back to the door", HRole.Stove, null,
            (r, a, p) => Sees(r, Seat(p!), 115f)),

        // bathroom and WC
        new("bath.toilet-axis", false, true, 2, "the toilet is not in the door's line", HRole.Toilet, null,
            (r, a, p) => r.Doors.Any() ? !InLine(r, p!.Rect) : null),
        new("bath.toilet-hidden", false, true, 2, "the toilet is not the first thing seen from the door", HRole.Toilet, null,
            (r, a, p) => r.Main is not { } d ? null : !(p!.Centre.DistanceTo(d.Inside()) < 4f && GAngle(p.Centre - d.Inside(), d.In) <= 35f && r.Los(d.Inside(), p.Centre))),

        // mirrors
        new("mirror.side-wall", false, true, 2, "a hall mirror hangs on a side wall", HRole.Mirror, [HKind.Hall],
            (r, a, p) => r.Main is not { } d ? null : MathF.Abs(p!.Front.Dot(d.In)) < 0.4f),
        new("mirror.not-facing-door", false, true, 2, "a mirror never faces the front door", HRole.Mirror, null,
            (r, a, p) => r.Doors.Any(d => !d.Arch) ? !r.Doors.Any(d => !d.Arch && p!.Front.Dot(Unit(d.At - p.Centre)) > 0.8f && r.Los(p.Centre, d.Inside())) : null),
        new("mirror.not-facing-bed", false, true, 2, "a mirror never faces the bed", HRole.Mirror, null,
            (r, a, p) => a.Any(b => b.Role == HRole.Bed) ? !a.Any(b => b.Role == HRole.Bed && p!.Front.Dot(Unit(b.Centre - p.Centre)) > 0.7f && r.Los(p.Centre, b.Centre)) : null),

        // the room as a whole
        new("window.clear", false, true, 2, "nothing taller than the sill stands in front of a window", null, null,
            (r, a, p) => r.Windows.Any() ? !r.Windows.Any(w => a.Any(q => q.OnFloor && q.H > w.Sill - 0.02f && WindowFront(w, 0.35f).Overlaps(q.Rect))) : null),
        new("chi.path", false, true, 2, "the line door to door and door to window stays open", null, null,
            (r, a, p) => PathLines(r).Any() ? !PathLines(r).Any(l => a.Any(q => q.OnFloor && q.H > 0.95f && q.Role != HRole.Plant && q.Rect.Grow(0.15f).Crosses(l.A, l.B))) : null),
        new("chi.soften", false, false, 1, "where a door faces a window or door straight on, a rug or a plant breaks the line", null, null,
            (r, a, p) => StraightOn(r).ToList() is { Count: > 0 } s ? s.All(l => a.Any(q => q.Role == HRole.Rug && q.Rect.Contains((l.A + l.B) / 2) || q.Role == HRole.Plant && SegDist(l.A, l.B, q.Centre) is > 0.2f and < 1.3f)) : null),
        new("corner.plant", false, false, 1, "an empty corner holds a plant", null, [HKind.Living, HKind.Bedroom, HKind.Office, HKind.Dining, HKind.Hall],
            (r, a, p) => r.Area < 9 ? null : EmptyCorners(r, a).Any() ? a.Any(q => q.Role == HRole.Plant && Corners(r).Any(c => c.DistanceTo(q.Centre) < 0.9f)) : null),
        new("pair.lamps", false, false, 1, "lamps in pairs", null, Sleeping,
            (r, a, p) => a.Count(q => q.Role == HRole.Lamp && q.Lift > 0.3f) is var n && n == 0 ? null : n % 2 == 0),
        new("clutter.cap", false, false, 1, "no clutter: the pieces are capped by the floor area", null, null,
            (r, a, p) => Load(a) <= 3 + 0.6f * r.Area),
        new("decor.wall-clear", false, false, 2, "wall pieces never cover a window or a door, nor hang through tall furniture", null, null,
            (r, a, p) => a.Where(IsWallPiece).Where(q => q.Role != HRole.Curtain).All(q => WallClear(r, a, q))),

        // Bagua: a 3x3 grid laid from the main door (far left wealth, far centre fame, far right relationships, left family,
        // centre, right children, near left knowledge, near centre career, near right helpful people)
        new("bagua.wealth", false, false, 1, "far left of the door's view: a plant or an aquarium (wood, water)", null, Dwelling,
            (r, a, p) => Cell(r, 0, 2) ? a.Any(q => q.Role is HRole.Plant or HRole.Aquarium && In(r, q, 0, 2)) : null),
        new("bagua.relationships", false, false, 1, "far right: a pair, two lamps or two vases", null, Dwelling,
            (r, a, p) => Cell(r, 2, 2) ? a.Where(q => q.Role is HRole.Lamp or HRole.Vase or HRole.Candles or HRole.Bowl && In(r, q, 2, 2)).GroupBy(q => q.Role).Any(g => g.Count() >= 2) : null),
        new("bagua.knowledge", false, false, 1, "near left: books", null, Dwelling,
            (r, a, p) => Cell(r, 0, 0) ? a.Any(q => q.Role == HRole.Shelf && In(r, q, 0, 0)) : null),
        new("bagua.career", false, false, 1, "near centre: water colours", null, Dwelling,
            (r, a, p) => Cell(r, 1, 0) ? a.Any(q => (q.Element & HElement.Water) != 0 && In(r, q, 1, 0)) : null),
        new("bagua.fame", false, false, 1, "far centre: warm light", null, Dwelling,
            (r, a, p) => Cell(r, 1, 2) ? a.Any(q => q.Role is HRole.Lamp or HRole.Candles && In(r, q, 1, 2)) : null),
        new("bagua.open-centre", false, false, 1, "the centre of a living room stays open", null, Living,
            (r, a, p) => r.BaguaCentre(1, 1) is { } c ? !a.Any(q => q.OnFloor && q.H > 0.5f && q.Rect.Contains(c)) : null),
        new("elements.five", false, false, 1, "at least three of wood, fire, earth, metal and water among the pieces", null, Balanced,
            (r, a, p) => Count(a.Aggregate(HElement.None, (e, q) => e | q.Element)) >= 3),
        new("walk.reach", false, false, 3, "from every door one can walk to every other door and to each main piece", null, null,
            (r, a, p) => HarmonyWalk.Reaches(r, a)),
    ];

    /// <summary>The rules of a room, judged on its pieces.</summary>
    public static HReport Score(HRoom room, IReadOnlyList<HPiece> pieces)
    {
        var rep = new HReport { Kind = room.Kind };
        foreach (var rule in Table)
        {
            if (rule.Kinds != null && !rule.Kinds.Contains(room.Kind)) continue;
            if (rule.Role is { } role)
            {
                int n = 0;
                foreach (var p in pieces.Where(x => x.Role == role))
                {
                    n++;
                    if (rule.Test(room, pieces, p) is { } ok) rep.Results.Add(new HResult(rule.Id, rule.Main, ok, rule.Reason, n > 1 ? $"#{n}" : ""));
                }
            }
            else if (rule.Test(room, pieces, null) is { } ok) rep.Results.Add(new HResult(rule.Id, rule.Main, ok, rule.Reason));
        }
        return rep;
    }

    /// <summary>What a candidate for <paramref name="p"/> earns among <paramref name="placed"/>: the weights of the rules it meets less those it breaks.</summary>
    public static float Earn(HRoom room, IReadOnlyList<HPiece> placed, HPiece p)
    {
        var all = new List<HPiece>(placed.Count + 1);
        all.AddRange(placed);
        all.Add(p);
        float sum = 0;
        foreach (var rule in Table)
        {
            if (!rule.Pre || rule.Kinds != null && !rule.Kinds.Contains(room.Kind)) continue;
            if (rule.Role != null ? rule.Role != p.Role : p.H <= 0.85f || !p.OnFloor) continue;
            if (rule.Test(room, all, rule.Role != null ? p : null) is { } ok) sum += ok ? rule.Weight : -rule.Weight;
        }
        return sum;
    }

    // ---- what the rules look at ---------------------------------------------------------------------------------------------

    private static Vector2 Unit(Vector2 v) => v.LengthSquared() < 1e-9f ? Vector2.Zero : Vector2.Normalize(v);

    private static float GAngle(Vector2 a, Vector2 b) => HGeo.AngleBetween(a, b);

    private static float Load(IReadOnlyList<HPiece> a) => a.Sum(q => q.Role is HRole.Rug or HRole.Curtain ? 0f : q.OnFloor ? 1f : 0.4f);

    private static int Count(HElement e) => Enumerable.Range(0, 5).Count(i => ((int)e >> i & 1) == 1);

    private static float SegDist(Vector2 a, Vector2 b, Vector2 q) => HGeo.SegDistance(a, b, q);

    /// <summary>Where a person is when they use a piece, and the way they look: the pillow of a bed, the chair of a desk.</summary>
    public static (Vector2 Pos, Vector2 Look) Seat(HPiece p) => p.Role switch
    {
        HRole.Bed => (p.Centre + p.Back * (p.D / 2 - 0.5f), p.Front),
        HRole.Desk => (p.Centre + p.Front * (p.D / 2 + 0.45f), p.Back),
        HRole.Stove => (p.Centre + p.Front * (p.D / 2 + 0.5f), p.Back),
        _ => (p.Centre + p.Front * 0.05f, p.Front),
    };

    /// <summary>The wall behind a piece, along its back edge: the share of it that is solid, and whether a window or a door is in it.</summary>
    private static (float Solid, bool Window, bool Door) BackCover(HRoom r, HPiece p)
    {
        var b = p.Back;
        var (a0, a1) = BackEdge(p);
        return r.Cover(a0, a1, b * 0.14f);
    }

    private static bool Backed(HRoom r, HPiece p, float min) => BackCover(r, p).Solid >= min;

    private static (Vector2, Vector2) BackEdge(HPiece p)
    {
        var b = p.Back;
        return MathF.Abs(b.X) > 0.5f
            ? (new Vector2(p.X + b.X * p.HalfX, p.Z - p.HalfZ), new Vector2(p.X + b.X * p.HalfX, p.Z + p.HalfZ))
            : (new Vector2(p.X - p.HalfX, p.Z + b.Y * p.HalfZ), new Vector2(p.X + p.HalfX, p.Z + b.Y * p.HalfZ));
    }

    private static bool OnToiletWall(HRoom r, HPiece p)
    {
        var (a0, a1) = BackEdge(p);
        int hit = 0, n = 7;
        for (int i = 0; i < n; i++)
        {
            var q = a0 + (a1 - a0) * ((i + 0.5f) / n) + p.Back * 0.1f;
            if (r.ToiletWalls.Any(w => SegDist(w.A, w.B, q) < 0.25f)) hit++;
        }
        return hit >= 2;
    }

    /// <summary>Whether a person in <paramref name="seat"/> sees the main door: it lies within <paramref name="arc"/> degrees of where they look, and nothing is between.</summary>
    private static bool? Sees(HRoom r, (Vector2 Pos, Vector2 Look) seat, float arc = 100f)
    {
        if (!r.Doors.Any()) return null;
        var doors = r.Main is { } m ? new[] { m } : r.Doors.ToArray();
        return doors.Any(d => GAngle(d.Inside() - seat.Pos, seat.Look) <= arc && r.Los(seat.Pos, d.Inside()));
    }

    /// <summary>Whether a rectangle stands in the line a person walks in by: 0.8 m wide, 2.8 m long, from every door and arch.</summary>
    public static bool InLine(HRoom r, HRect rect)
    {
        foreach (var d in r.Doors)
            for (float t = 0.1f; t <= 2.8f; t += 0.15f)
                foreach (float s in new[] { -0.4f, 0f, 0.4f })
                {
                    var q = d.At + d.In * t + d.Along * s;
                    if (rect.Contains(q) && r.Contains(q)) return true;
                }
        return false;
    }

    /// <summary>A piece's frame for another: how far across (u) and how far in front (v) of it that piece's middle is.</summary>
    private static (float U, float V) Along(HPiece p, HPiece q)
    {
        var d = q.Centre - p.Centre;
        var f = p.Front;
        return (d.X * -f.Y + d.Y * f.X, d.Dot(f));
    }

    private static int Sides(IReadOnlyList<HPiece> a, HPiece bed)
    {
        // a bedside table is flush with the bed's head, off one of its long sides
        int n = 0;
        var f = bed.Front;
        foreach (int sign in new[] { -1, 1 })
            if (a.Any(q => q.Role == HRole.Nightstand && Along(bed, q) is var (u, v) && u * sign > bed.W / 2 && u * sign < bed.W / 2 + 0.8f && v < 0)) n++;
        return n;
    }

    private static bool Focus(HRoom r, IReadOnlyList<HPiece> a, HPiece sofa)
    {
        if (a.Any(t => t.Role == HRole.Tv && Along(sofa, t) is var (u, v) && v > 1.5f && v < 6.5f && MathF.Abs(u) < v * 0.6f && t.Front.Dot(sofa.Front) < -0.7f)) return true;
        float d = r.Ray(sofa.Centre, sofa.Front, out var hit);
        if (d < 1.8f || d > 6.5f) return false;
        var side = new Vector2(-sofa.Front.Y, sofa.Front.X) * 0.7f;
        var c = r.Cover(hit - side - sofa.Front * 0.05f, hit + side - sofa.Front * 0.05f, sofa.Front * -0.1f);
        return c.Solid >= 0.85f && !c.Door;
    }

    private static IEnumerable<HPiece> WetOrCold(IReadOnlyList<HPiece> a) => a.Where(q => q.Role is HRole.Fridge or HRole.Sink);

    private static HRect WindowFront(HOpening w, float reach)
    {
        var p0 = w.At - w.Along * (w.Width / 2);
        var p1 = w.At + w.Along * (w.Width / 2) + w.In * reach;
        return new HRect(MathF.Min(p0.X, p1.X), MathF.Min(p0.Y, p1.Y), MathF.Max(p0.X, p1.X), MathF.Max(p0.Y, p1.Y));
    }

    /// <summary>Segments from a door (a step inside) to every other door, and from the main door to every window of the room.</summary>
    public static IEnumerable<(Vector2 A, Vector2 B)> PathLines(HRoom r)
    {
        var doors = r.Doors.ToList();
        for (int i = 0; i < doors.Count; i++)
        {
            for (int j = i + 1; j < doors.Count; j++) yield return (doors[i].Inside(0.3f), doors[j].Inside(0.3f));
            if (doors[i] == r.Main) foreach (var w in r.Windows) yield return (doors[i].Inside(0.3f), w.Inside(0.3f));   // what the main door sees
        }
    }

    private static IEnumerable<(Vector2 A, Vector2 B)> DoorLines(HRoom r)
    {
        var doors = r.Doors.ToList();
        for (int i = 0; i < doors.Count; i++)
            for (int j = i + 1; j < doors.Count; j++) yield return (doors[i].Inside(0.3f), doors[j].Inside(0.3f));
    }

    /// <summary>The lines that run straight on from a door to a window or a door facing it.</summary>
    public static IEnumerable<(Vector2 A, Vector2 B)> StraightOn(HRoom r)
    {
        foreach (var (a, b) in PathLines(r))
        {
            var d = r.Doors.First(x => x.Inside(0.3f) == a);
            var o = r.Openings.First(x => x.Inside(0.3f) == b);
            if (d.In.Dot(o.In) < -0.9f && MathF.Abs((o.At - d.At).Dot(d.Along)) <= 0.7f) yield return (a, b);
        }
    }

    private static Vector2[] Corners(HRoom r) =>
        [new(r.X0 + 0.25f, r.Z0 + 0.25f), new(r.X1 - 0.25f, r.Z0 + 0.25f), new(r.X1 - 0.25f, r.Z1 - 0.25f), new(r.X0 + 0.25f, r.Z1 - 0.25f)];

    /// <summary>Corners of the room, inside its polygon and clear of doors and furniture: where a plant belongs.</summary>
    public static IEnumerable<Vector2> EmptyCorners(HRoom r, IReadOnlyList<HPiece> a) =>
        Corners(r).Where(c => r.Contains(c) && r.EdgeDistance(c) < 0.45f
            && !a.Any(q => q.OnFloor && q.Role != HRole.Plant && q.Rect.Grow(0.2f).Contains(c))
            && !r.Doors.Any(d => d.Inside(0.4f).DistanceTo(c) < 1.2f) && !r.Windows.Any(w => w.At.DistanceTo(c) < w.Width / 2 + 0.2f));

    private static bool Cell(HRoom r, int col, int row) => r.BaguaCentre(col, row) != null;

    private static bool In(HRoom r, HPiece q, int col, int row) => r.Bagua(q.Centre) is { } c && c.Col == col && c.Row == row;

    private static Vector2 Free(HRoom r) => r.FreeCentre();

    /// <summary>Whether a wall piece hangs clear of every opening and of any piece that stands under it.</summary>
    public static bool WallClear(HRoom r, IReadOnlyList<HPiece> a, HPiece q)
    {
        var rect = q.Rect.Grow(0.04f);
        foreach (var o in r.Openings)
        {
            if (o.Width <= 0) continue;
            var span = new HRect(MathF.Min(o.At.X - (o.Along * (o.Width / 2 + 0.08f)).X, o.At.X + (o.Along * (o.Width / 2 + 0.08f)).X) - 0.1f,
                MathF.Min(o.At.Y - (o.Along * (o.Width / 2 + 0.08f)).Y, o.At.Y + (o.Along * (o.Width / 2 + 0.08f)).Y) - 0.1f,
                MathF.Max(o.At.X - (o.Along * (o.Width / 2 + 0.08f)).X, o.At.X + (o.Along * (o.Width / 2 + 0.08f)).X) + 0.1f,
                MathF.Max(o.At.Y - (o.Along * (o.Width / 2 + 0.08f)).Y, o.At.Y + (o.Along * (o.Width / 2 + 0.08f)).Y) + 0.1f);
            if (span.Overlaps(rect) && q.Lift < o.Top + 0.05f && q.Lift + q.H > o.Sill - 0.05f) return false;
        }
        foreach (var t in a)
        {
            if (t == q) continue;
            if (t.OnFloor && t.Rect.Overlaps(rect) && q.Lift < t.H + t.Lift + 0.15f) return false;
            // two things on the wall never share a spot: a painting, a clock, a mirror, a shelf, a curtain
            if (IsWallPiece(t) && t.Rect.Overlaps(rect) && q.Lift < t.Lift + t.H + 0.05f && t.Lift < q.Lift + q.H + 0.05f) return false;
        }
        return true;
    }

    /// <summary>A piece that hangs on a wall: a painting, a clock, a mirror, a shelf above the floor, a curtain.</summary>
    public static bool IsWallPiece(HPiece q) =>
        !q.OnFloor && q.Role switch { HRole.Painting or HRole.Clock or HRole.Mirror or HRole.Curtain => true, HRole.Shelf => q.Lift > 0.5f, _ => false }
        || q.Role == HRole.Mirror;
}
