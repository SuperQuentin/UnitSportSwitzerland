using Godot;
using UnitSport.Airports.Terminal;
using TermApron = UnitSport.Airports.Terminal.TerminalApron;
using TermLink = UnitSport.Airports.Terminal.LinkKind;

namespace UnitSport.Interiors;

/// <summary>
/// An airport terminal's building (#2579), from a <see cref="TerminalShape"/>: one section's halls, rooms, escalators and
/// glass (<see cref="TerminalSection"/>), and the outside of the whole building (<see cref="TerminalShell"/>). Points are
/// the plan's x and z, y over the ground floor. Pure arrays: any thread.
/// </summary>
public static partial class InteriorMeshBuilder
{
    /// <summary>
    /// A section: what the interior shader draws (and all of its collision, glass included), what is see-through, and the
    /// moving stairs' own faces to stand on, each with the way it carries people.
    /// </summary>
    public sealed record TerminalMesh(MeshData Inside, MeshData Glass, IReadOnlyList<(Vector3[] Faces, Vector3 Velocity)> Moving, IReadOnlyList<TerminalSteps> Steps);

    /// <summary>The steps of a moving stair or walkway: drawn a pitch short and slid by <see cref="Pitch"/> over and over, so nothing is rebuilt.</summary>
    public sealed record TerminalSteps(MeshData Mesh, Vector3 Pitch, float Speed)
    {
        /// <summary>Turned about <see cref="Pivot"/> by this much instead, radians: a carousel's ends. <see cref="Speed"/> is radians a second then.</summary>
        public float Turn { get; init; }
        public Vector3 Pivot { get; init; }
    }

    /// <summary>The outside of a terminal, and per section the dark panes behind its openings while the section is not built.</summary>
    /// <param name="Slab">The ground at the walls (<see cref="TermApron"/>), for the ground's own material: colours are linear.</param>
    public sealed record TerminalShellMesh(MeshData Outside, IReadOnlyDictionary<TerminalTile, MeshData> Blinds, MeshData Slab)
    {
        /// <summary>Where the slab's patterns are drawn from, as a leaf's (<see cref="Terrain.Earth.LeafPattern"/>); null where the place is not known.</summary>
        public (float[] Custom1, float[] Custom2)? SlabPattern { get; init; }
        /// <summary>What keeps the sun out of the halls without a window on it: the walls between them and the upper floors, for the shadow only.</summary>
        public MeshData Shade { get; init; } = new([], [], []);
    }

    private static readonly Color TermWall = C(0.90f, 0.91f, 0.91f).As(HallSurface.Wall), TermWallStaff = C(0.76f, 0.77f, 0.76f).As(HallSurface.Paint), TermCeiling = C(0.94f, 0.95f, 0.95f).As(HallSurface.Ceiling);
    private static readonly Color TermFrame = C(0.30f, 0.33f, 0.36f).As(HallSurface.Frame), TermMetal = C(0.62f, 0.64f, 0.66f).As(HallSurface.Metal), TermStep = C(0.24f, 0.25f, 0.27f).As(HallSurface.Metal), TermRubber = C(0.09f, 0.09f, 0.10f).As(HallSurface.Rubber);
    /// <summary>Lights itself (alpha between 0.2 and 0.5, the interior shader's).</summary>
    private static readonly Color LampGlow = new(1f, 0.97f, 0.90f, 0.35f);
    private static readonly Color TermYellow = C(0.95f, 0.76f, 0.16f).As(HallSurface.Paint);
    private static readonly Color TermStair = C(0.72f, 0.70f, 0.66f).As(HallSurface.FloorLand), TermNosing = C(0.50f, 0.48f, 0.45f).As(HallSurface.Rubber);
    private static ShaderMaterial? _terminalGlass;
    /// <summary>A terminal's panes, one material for all.</summary>
    public static ShaderMaterial TerminalGlass() => _terminalGlass ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/terminal_glass.gdshader") };

    private static readonly Color PaneTint = C(0.62f, 0.78f, 0.86f), BlindTint = C(0.20f, 0.30f, 0.37f);
    private static readonly Color ShellPanel = C(0.56f, 0.59f, 0.61f), ShellBand = C(0.38f, 0.42f, 0.46f), ShellRoof = C(0.50f, 0.51f, 0.52f);

    private static Color TermFloor(TerminalZone z) => z.Kind switch
    {
        // (in the realistic styles the pier's own floor goes on under the seats, as in the photos)
        ZoneKind.GateLounge or ZoneKind.BusGate when z.Patch => C(0.30f, 0.38f, 0.48f).As(HallSurface.FloorAir),
        ZoneKind.Lounge => C(0.44f, 0.36f, 0.32f).As(HallSurface.Carpet),
        ZoneKind.Observation => C(0.56f, 0.50f, 0.42f).As(HallSurface.FloorLand),
        ZoneKind.WayOut => C(0.58f, 0.61f, 0.64f).As(HallSurface.FloorAir),
        ZoneKind.Security or ZoneKind.PassportIn or ZoneKind.PassportOut or ZoneKind.Customs => C(0.58f, 0.61f, 0.64f).As(HallSurface.Vinyl),
        ZoneKind.Staff or ZoneKind.BaggageHall => C(0.56f, 0.56f, 0.55f).As(HallSurface.Concrete),
        // (the bags come out at the check-in halls' floor)
        ZoneKind.Reclaim => C(0.66f, 0.66f, 0.65f).As(HallSurface.FloorLand),
        _ => z.Access is Access.Airside or Access.International ? C(0.70f, 0.67f, 0.62f).As(HallSurface.FloorAir) : C(0.74f, 0.74f, 0.73f).As(HallSurface.FloorLand),
    };

    /// <summary>The joints in a floor: a darker line, and in the building's own floor a surface of its own, whose colour the realistic styles have from the airport.</summary>
    private static Color TermJoint(TerminalZone z)
    {
        var c = TermFloor(z).Dim(0.86f);
        return HallSurfaces.Of(c) switch { HallSurface.FloorLand => c.As(HallSurface.JointLand), HallSurface.FloorAir => c.As(HallSurface.JointAir), _ => c };
    }

    private static Vector3 V3(Vector2 p, float y) => new(p.X, y, p.Y);

    // ---- a section ------------------------------------------------------------------------------------------------------

    public static TerminalMesh TerminalSection(TerminalShape shape, TerminalTile tile)
    {
        var plan = shape.Plan;
        var (s, glass) = (new Scratch(), new Scratch());
        var moving = new List<(Vector3[], Vector3)>();
        var steps = new List<TerminalSteps>();
        float y0 = shape.Y(tile.Level);
        var rooms = plan.Zones.Where(z => z.Level == tile.Level && !z.IsHall && !z.Patch).ToList();
        var below = plan.Links.Where(l => l.Hole && l.UpperLevel == tile.Level).Select(l => (l.Frame, TerminalShape.Shaft(l))).ToList();
        var above = plan.Links.Where(l => l.Hole && l.LowerLevel == tile.Level).Select(l => (l.Frame, TerminalShape.Shaft(l))).ToList();
        foreach (var z in plan.Zones)
        {
            if (z.Level != tile.Level || !z.IsHall) continue;
            List<Region> Here(IEnumerable<Region> floor) => floor.Where(p => p.Max.X > tile.Square.X0 && p.Min.X < tile.Square.X1 && p.Max.Y > tile.Square.Z0 && p.Min.Y < tile.Square.Z1).SelectMany(p => p.ClipRect(tile.Square)).ToList();
            var mine = Here(z.Pieces);
            if (mine.Count == 0) continue;
            var cut = rooms.Where(r => r.Parent == z.Id).Select(r => (r.Frame, r.Room!.Value)).ToList();
            var patches = plan.Zones.Where(p => p.Patch && p.Parent == z.Id).ToList();
            foreach (var part in TerminalShape.Without(mine, cut.Concat(below).Concat(patches.Select(p => (p.Frame, p.Room!.Value))))) Flat(part, y0, TermFloor(z), true);
            foreach (var p in patches)
                foreach (var part in TerminalShape.Without(mine.SelectMany(m => m.ClipRect(p.Room!.Value, p.Frame)).ToList(), cut.Concat(below))) Flat(part, y0, TermFloor(p), true);
            // no ceiling is seen over a room as high as its hall; over a lower one the hall's goes on
            var (body, ceiling) = (z.Arms.Count == 0 ? mine : Here(z.Body), z.Access == Access.Staff ? TermWallStaff : TermCeiling);
            foreach (var part in TerminalShape.Without(body, above)) Flat(part, y0 + z.Clear, ceiling, false);
            // an arm is one storey high: its own ceiling, and the hall's wall over its mouth
            foreach (var part in Here(z.Arms.Select(a => a.Floor))) Flat(part, y0 + TerminalArm.Clear, ceiling, false);
            foreach (var a in z.Arms)
                if (tile.Square.Holds((a.A + a.B) / 2))
                    s.Quad(V3(a.A, y0 + TerminalArm.Clear), V3(a.B, y0 + TerminalArm.Clear), V3(a.B, y0 + z.Clear), V3(a.A, y0 + z.Clear), z.Access == Access.Staff ? TermWallStaff : TermWall, true);
            Lamps(z, mine);
            if (z.Access != Access.Staff) Scale(z, mine, body, cut.Concat(below).Concat(patches.Select(p => (p.Frame, p.Room!.Value))).ToList());
        }
        foreach (var w in shape.WallsOf(tile)) HallWall(s, glass, shape, w);
        foreach (var z in shape.RoomsOf(tile)) if (HeadRoom(z)) HeadRoom(s, glass, plan, z, y0, below); else TerminalRoom(s, plan, z, y0);
        // (the signs hang from Airports.Info, #2608, as wide as their words)
        foreach (var a in plan.Anchors)
            if ((a.Kind != AnchorKind.Sign || a.Ref == "barrier") && a.Level == tile.Level && TerminalTile.Of(tile.Level, a.At) == tile) TerminalFitting(s, glass, steps, a, y0, plan.ClearAt(a.Zone, a.At));
        foreach (var l in plan.Links)
        {
            if (l.LowerLevel == tile.Level && TerminalTile.Of(tile.Level, l.Frame.Out(new Vector2(0, l.Run / 2))) == tile) Link(s, glass, moving, steps, y0, plan.Levels[l.UpperLevel].Clear, l);
            if (l.Hole && l.UpperLevel == tile.Level && TerminalTile.Of(tile.Level, l.Frame.Out(new Vector2(0, l.Run / 2))) == tile) Shaft(s, glass, shape, l);
        }
        return new TerminalMesh(new MeshData(s.V.ToArray(), s.C.ToArray(), s.Col.ToArray()), new MeshData(glass.V.ToArray(), glass.C.ToArray(), []), moving, steps);

        // what gives a big hall its scale: joints in the floor every 4 m, and under a high ceiling a beam every 10
        void Scale(TerminalZone z, List<Region> mine, List<Region> body, List<(Turn, Rect)> off)
        {
            var q = tile.Square;
            foreach (bool along in new[] { false, true })
                for (float x = MathF.Ceiling((along ? q.X0 : q.Z0) / 4) * 4; x < (along ? q.X1 : q.Z1); x += 4)
                {
                    var line = along ? new Rect(x - 0.03f, q.Z0, x + 0.03f, q.Z1) : new Rect(q.X0, x - 0.03f, q.X1, x + 0.03f);
                    foreach (var part in TerminalShape.Without(mine.SelectMany(m => m.ClipRect(line)).ToList(), off.Where(o => TerminalPlanner.Meet(o.Item1, o.Item2, Turn.None, line))))
                    {
                        var t = part.Triangles();
                        for (int i = 0; i + 2 < t.Count; i += 3) s.Tri(V3(t[i], y0 + 0.006f), V3(t[i + 1], y0 + 0.006f), V3(t[i + 2], y0 + 0.006f), TermJoint(z), false);
                    }
                }
            if (z.Clear < 5) return;
            const float w = 0.3f, deep = 0.45f;
            for (float x = MathF.Ceiling(q.X0 / 10) * 10; x < q.X1; x += 10)
            {
                var line = new Rect(x - w / 2 + 2.5f, q.Z0, x + w / 2 + 2.5f, q.Z1);
                if (line.X1 > q.X1) continue;
                foreach (var part in TerminalShape.Without(body.SelectMany(m => m.ClipRect(line)).ToList(), above.Where(o => TerminalPlanner.Meet(o.Frame, o.Item2, Turn.None, line))))
                {
                    float hi = y0 + z.Clear, lo = hi - deep;
                    Flat(part, lo, TermCeiling.Dim(0.93f), false);
                    foreach (var (a, b) in part.Edges()) s.Quad(V3(a, lo), V3(b, lo), V3(b, hi), V3(a, hi), TermCeiling.Dim(0.88f), false);
                }
            }
        }

        // the lamps in the ceiling, in rows over the whole hall: the light they give is TerminalLights'
        void Lamps(TerminalZone z, List<Region> mine)
        {
            const float pitch = 5, w = 2.4f, d = 0.24f;
            var q = tile.Square;
            for (float x = MathF.Ceiling(q.X0 / pitch) * pitch; x < q.X1; x += pitch)
                for (float p = MathF.Ceiling(q.Z0 / pitch) * pitch; p < q.Z1; p += pitch)
                {
                    Vector2[] c = [new(x - w / 2, p - d / 2), new(x + w / 2, p - d / 2), new(x + w / 2, p + d / 2), new(x - w / 2, p + d / 2)];
                    if (c.Any(k => !z.Holds(k) || above.Any(h => h.Item2.Grow(0.1f).Holds(h.Frame.In(k))))) continue;
                    float over = z.ClearAt(c[0]), y = y0 + over - 0.03f;
                    if (z.Arms.Count > 0 && c.Any(k => z.ClearAt(k) != over)) continue;
                    s.Quad(V3(c[0], y), V3(c[1], y), V3(c[2], y), V3(c[3], y), LampGlow, false);
                }
        }

        void Flat(Region part, float y, Color col, bool up)
        {
            var t = part.Triangles();
            for (int i = 0; i + 2 < t.Count; i += 3) s.Tri(V3(t[i], y), V3(t[i + 1], y), V3(t[i + 2], y), col, true);
        }
    }

    /// <summary>
    /// One face of a wall, holed by its cuts, with the reveals round each opening: <paramref name="map"/> takes metres
    /// along it, a height and metres back into the wall.
    /// </summary>
    private static void Face(Scratch s, Func<float, float, float, Vector3> map, float len, float y0, float top, IEnumerable<(float U0, float U1, float B, float T, bool Reveal)> cuts,
        Color col, Color frame, float depth, bool collide = true, bool shade = true)
    {
        void Panel(float a, float b, float ya, float yb)
        {
            if (b - a < 1e-3f || yb - ya < 1e-3f) return;
            var (p, q, r, t) = (map(a, ya, 0), map(b, ya, 0), map(b, yb, 0), map(a, yb, 0));
            if (shade && collide) s.WallQuad(p, q, r, t, col, y0, 3);
            else s.Quad(p, q, r, t, col, collide);
        }
        float at = 0;
        foreach (var (u0, u1, b, t, reveal) in cuts.OrderBy(c => c.U0))
        {
            if (u0 < at - 0.01f) continue;
            float lo = y0 + b, hi = Math.Min(top, y0 + t);
            Panel(at, u0, y0, top);
            Panel(u0, u1, y0, lo);
            Panel(u0, u1, hi, top);
            if (reveal && depth > 0)
            {
                s.Quad(map(u0, lo, 0), map(u0, hi, 0), map(u0, hi, depth), map(u0, lo, depth), frame, collide);
                s.Quad(map(u1, lo, 0), map(u1, hi, 0), map(u1, hi, depth), map(u1, lo, depth), frame, collide);
                if (hi < top - 0.01f) s.Quad(map(u0, hi, 0), map(u1, hi, 0), map(u1, hi, depth), map(u0, hi, depth), frame, collide);
                if (b > 0.01f) s.Quad(map(u0, lo, 0), map(u1, lo, 0), map(u1, lo, depth), map(u0, lo, depth), frame, collide);
                else
                {
                    // (drawn a centimetre over the floor, or the two would flicker; walked on where the floor is)
                    Vector3[] sill = [map(u0, lo + 0.002f, 0), map(u1, lo + 0.002f, 0), map(u1, lo + 0.002f, depth), map(u0, lo + 0.002f, depth)];
                    if (collide) s.Col.AddRange([sill[0], sill[1], sill[2], sill[0], sill[2], sill[3]]);
                    var over = Vector3.Up * 0.009f;
                    s.Quad(sill[0] + over, sill[1] + over, sill[2] + over, sill[3] + over, TermMetal, false);
                }
            }
            at = u1;
        }
        Panel(at, len, y0, top);
    }

    private static void HallWall(Scratch s, Scratch glass, TerminalShape shape, WallPiece w)
    {
        const float t = TerminalShape.Inset;
        var plan = shape.Plan;
        var zone = plan.Zones[w.Wall.Zone];
        float len = w.Wall.Length, y0 = w.FromY;
        if (w.Wall.Other == TerminalWall.Drop)
        {
            // a mezzanine's edge: glass to lean on, open where the stairs come up
            float at = 0;
            foreach (var c in w.Cuts) { Guard(at, c.U0); at = c.U1; }
            Guard(at, len);
            void Guard(float a, float b)
            {
                if (b - a < 0.1f) return;
                Balustrade(s, glass, V3(w.At(a, -0.08f), y0), V3(w.At(b, -0.08f), y0));
                s.Quad(V3(w.At(a, 0), y0 - 0.6f), V3(w.At(b, 0), y0 - 0.6f), V3(w.At(b, 0), y0), V3(w.At(a, 0), y0), TermFrame, false);
            }
            return;
        }
        Side(zone, 1);
        if (w.Wall.Other >= 0) Side(plan.Zones[w.Wall.Other], -1);

        void Side(TerminalZone z, int face)
        {
            // the hall's own face, up to its ceiling, or to a mezzanine that begins over the wall
            var across = w.Middle + w.Wall.Out * (0.4f * face);
            float top = y0 + (z.Arms.Count == 0 ? z.Clear : z.ClearAt(w.Middle - w.Wall.Out * (0.3f * face)));
            if (w.Wall.Other >= 0 && shape.Above(z.Level, across) is var over && over < top) top = over;
            Vector3 Map(float u, float y, float d) => V3(w.At(u, (d - t) * face), y);
            var cuts = w.Cuts.Where(c => c.Kind != WallCutKind.Blind).Select(c => (c.U0, c.U1, c.Bottom, c.Top, true)).ToList();
            foreach (var (a, b, clear) in shape.Backs(w, z.Id, w.Wall.Out * face))
                if (!cuts.Any(c => c.U0 < b && a < c.U1)) cuts.Add((a, b, 0, clear, false));
            Face(s, Map, len, y0, top, cuts, z.Access == Access.Staff ? TermWallStaff : TermWall, TermFrame, t + Seam);
            if (w.Wall.Other >= 0) return;
            foreach (var c in w.Cuts)
            {
                float lo = y0 + c.Bottom, hi = Math.Min(top, y0 + c.Top);
                if (c.Kind == WallCutKind.Blind) continue;
                bool shut = c.Kind == WallCutKind.Door && plan.Doors[c.Door].Kind == DoorKind.Gate && !shape.Bridged(c.Door) && !shape.Opens(c.Door);
                if (c.Kind == WallCutKind.Door && !shut) continue;
                Pane(s, glass, Map, c.U0, c.U1, lo, hi, t, shut);
            }
        }
    }

    /// <summary>A stretch of glass in an outside wall, with its posts and rails, solid; a shut door's has a leaf's frame and push bars.</summary>
    private static void Pane(Scratch s, Scratch glass, Func<float, float, float, Vector3> map, float u0, float u1, float lo, float hi, float d, bool door, float stand = 0.05f)
    {
        glass.Quad(map(u0, lo, d), map(u1, lo, d), map(u1, hi, d), map(u0, hi, d), PaneTint, false);
        void Solid(Vector3 a, Vector3 b, Vector3 c, Vector3 e) { s.Col.Add(a); s.Col.Add(b); s.Col.Add(c); s.Col.Add(a); s.Col.Add(c); s.Col.Add(e); }
        Solid(map(u0, lo, d), map(u1, lo, d), map(u1, hi, d), map(u0, hi, d));
        // posts every 3 m and a rail over head height, drawn 6 cm wide and 10 deep into the hall
        void Bar(float a, float b, float ya, float yb)
        {
            float back = -stand;
            // a side that lies on the opening's own is drawn as far as it stands out of the wall
            float da = a <= u0 ? 0 : d, db = b >= u1 ? 0 : d, dl = ya <= lo ? 0 : d, dh = yb >= hi ? 0 : d;
            s.Quad(map(a, ya, back), map(b, ya, back), map(b, yb, back), map(a, yb, back), TermFrame, false);
            s.Quad(map(a, ya, back), map(a, yb, back), map(a, yb, da), map(a, ya, da), TermFrame.Dim(0.85f), false);
            s.Quad(map(b, ya, back), map(b, yb, back), map(b, yb, db), map(b, ya, db), TermFrame.Dim(0.85f), false);
            s.Quad(map(a, ya, back), map(b, ya, back), map(b, ya, dl), map(a, ya, dl), TermFrame.Dim(0.7f), false);
            s.Quad(map(a, yb, back), map(b, yb, back), map(b, yb, dh), map(a, yb, dh), TermFrame.Dim(1.1f), false);
        }
        int n = door ? 2 : Math.Max(1, (int)MathF.Round((u1 - u0) / 3));
        for (int i = 0; i <= n; i++)
        {
            float u = Mathf.Lerp(u0, u1, (float)i / n), hw = door && i == 1 ? 0.06f : 0.035f;
            Bar(Math.Max(u0, u - hw), Math.Min(u1, u + hw), lo, hi);
        }
        if (door) { Bar(u0, u1, lo, lo + 0.12f); Bar(u0, u1, lo + 1.0f, lo + 1.06f); }
        else for (float y = lo + 2.4f; y < hi - 0.8f; y += 2.6f) Bar(u0, u1, y - 0.03f, y + 0.03f);
    }

    /// <summary>A glass guard 1.1 m high between two points, its handrail and feet.</summary>
    private static void Balustrade(Scratch s, Scratch glass, Vector3 a, Vector3 b)
    {
        var up = Vector3.Up * 1.1f;
        glass.Quad(a, b, b + up, a + up, PaneTint, false);
        s.Col.AddRange([a, b, b + up, a, b + up, a + up]);
        Rod(s, a + up, b + up, 0.035f, TermMetal);
        // (its underside a centimetre over the floor it stands on)
        Rod(s, a + Vector3.Up * 0.056f, b + Vector3.Up * 0.056f, 0.045f, TermFrame);
    }

    /// <summary>A square bar between two points, only drawn.</summary>
    private static void Rod(Scratch s, Vector3 a, Vector3 b, float r, Color col)
    {
        var along = (b - a).Normalized();
        var side = (Math.Abs(along.Y) > 0.95f ? Vector3.Right : along.Cross(Vector3.Up).Normalized()) * r;
        var up = side.Cross(along).Normalized() * r;
        Vector3[] c = [side + up, up - side, -side - up, side - up];
        for (int i = 0; i < 4; i++) s.Quad(a + c[i], b + c[i], b + c[(i + 1) % 4], a + c[(i + 1) % 4], col.Dim(i == 0 ? 1f : 0.85f), false);
        s.Quad(a + c[0], a + c[1], a + c[2], a + c[3], col, false);
        s.Quad(b + c[0], b + c[1], b + c[2], b + c[3], col, false);
    }

    /// <summary>A room standing in its hall: the interiors' own, turned into place, and the skin the hall sees of it, with a lid when the hall is higher.</summary>
    private static void TerminalRoom(Scratch s, TerminalPlan plan, TerminalZone z, float y0)
    {
        var (l, toilets) = InteriorGenerator.TerminalRoom(plan, z);
        var r = z.Room!.Value;
        var d = Build(l);
        Vector3 To(Vector3 p) => V3(z.Frame.Out(new Vector2(p.X, p.Z)), p.Y + y0);
        // the hall a set of toilets was planned against is not a room of ours: only what is over the strip
        bool Ours(Vector3 a, Vector3 b, Vector3 c)
        {
            if (!toilets) return true;
            var m = (a + b + c) / 3;
            return r.Grow(0.005f).Holds(new Vector2(m.X, m.Z));
        }
        for (int i = 0; i + 2 < d.Vertices.Length; i += 3)
        {
            if (!Ours(d.Vertices[i], d.Vertices[i + 1], d.Vertices[i + 2])) continue;
            for (int k = 0; k < 3; k++) { s.V.Add(To(d.Vertices[i + k])); s.C.Add(HallSurfaces.Bare(d.Colors[i + k])); }
        }
        for (int i = 0; i + 2 < d.Collision.Length; i += 3)
            if (Ours(d.Collision[i], d.Collision[i + 1], d.Collision[i + 2]))
                for (int k = 0; k < 3; k++) s.Col.Add(To(d.Collision[i + k]));

        float hall = plan.ClearAt(z.Parent, z.Middle), lid = Math.Min(hall, z.Clear + 0.45f);
        var skin = z.Kind switch
        {
            ZoneKind.Food => C(0.52f, 0.30f, 0.22f), ZoneKind.Shop => C(0.32f, 0.38f, 0.46f), ZoneKind.DutyFree => C(0.62f, 0.50f, 0.24f),
            ZoneKind.Toilets => C(0.36f, 0.52f, 0.56f), ZoneKind.KidsArea => C(0.44f, 0.62f, 0.36f), ZoneKind.Lounge => C(0.36f, 0.26f, 0.42f),
            ZoneKind.Staff => TermWallStaff, _ => C(0.66f, 0.62f, 0.56f),
        };
        if (z.Kind != ZoneKind.Staff) skin = skin.As(HallSurface.Cladding);
        var rooms = toilets ? l.Floors[0].Rooms.Skip(1) : l.Floors[0].Rooms;
        for (int side = 0; side < 4; side++)
        {
            bool across = side is 0 or 2;
            float from = across ? r.X0 : r.Z0, len = across ? r.W : r.D, line = side switch { 0 => r.Z0, 1 => r.X1, 2 => r.Z1, _ => r.X0 };
            // a side in the building's own wall has that wall for a back: a second face in its plane would fight with it
            float outward = side is 0 or 3 ? -0.15f : 0.15f;
            if (new[] { 0.2f, 0.5f, 0.8f }.All(k => !plan.Outline.Contains(z.Frame.Out(across ? new Vector2(from + len * k, line + outward) : new Vector2(line + outward, from + len * k))))) continue;
            var cuts = new List<(float, float, float, float, bool)>();
            foreach (var q in rooms)
            {
                float own = side switch { 0 => q.Z0, 1 => q.X1, 2 => q.Z1, _ => q.X0 };
                if (Math.Abs(own - line) > 0.05f) continue;
                foreach (var o in q.Openings)
                    if ((int)o.Side == side && (o.Other <= 0 || !toilets) && o.Kind != OpeningKind.Window) cuts.Add((o.Center - o.Width / 2 - from, o.Center + o.Width / 2 - from, o.Bottom, o.Top, false));
            }
            float sign = side is 0 or 3 ? -1 : 1;
            Face(s, (u, y, back) => V3(z.Frame.Out(across ? new Vector2(from + u, line - sign * back) : new Vector2(line - sign * back, from + u)), y), len, y0, y0 + lid, cuts, skin, skin, 0);
        }
        if (lid < hall - 0.05f)
            s.Quad(V3(z.Frame.Out(new(r.X0, r.Z0)), y0 + lid), V3(z.Frame.Out(new(r.X1, r.Z0)), y0 + lid), V3(z.Frame.Out(new(r.X1, r.Z1)), y0 + lid), V3(z.Frame.Out(new(r.X0, r.Z1)), y0 + lid), skin.Dim(0.8f));
    }

    // ---- between floors ---------------------------------------------------------------------------------------------------

    private static void Link(Scratch s, Scratch glass, List<(Vector3[], Vector3)> moving, List<TerminalSteps> steps, float y0, float headroom, TerminalLink l)
    {
        if (l.Turned != 0) { TurnedStairs(s, glass, y0, l); return; }
        float w = l.Width, run = l.Run, rise = l.Rise, flat = TerminalNorms.EscalatorFlat;
        Vector3 P(float x, float y, float z) => V3(l.Frame.Out(new Vector2(x, z)), y0 + y);
        // (drawn `into` higher than it is solid: up into what lies on it, whose underside its top would share)
        void Box(float x0, float ya, float z0, float x1, float yb, float z1, Color c, bool solid, float into = 0)
        {
            var basis = new Basis(P(1, 0, 0) - P(0, 0, 0), Vector3.Up, P(0, 0, 1) - P(0, 0, 0));
            var o = P(0, 0, 0);
            var t = new Scratch();
            t.Box(new Vector3(x0, ya, z0), new Vector3(x1, yb + into, z1), c, false);
            foreach (var v in t.V) s.V.Add(o + basis * v);
            s.C.AddRange(t.C);
            if (solid) t.Box(new Vector3(x0, ya, z0), new Vector3(x1, yb, z1), c, true);
            foreach (var v in t.Col) s.Col.Add(o + basis * v);
        }
        if (l.Kind == TermLink.Lift) { LiftShaft(); return; }
        float Line(float z) => Math.Clamp((z - flat) / (run - 2 * flat), 0, 1) * rise;
        bool stairs = l.Kind == TermLink.Stairs, level = l.Kind == TermLink.Travelator;
        float skirt = stairs ? 0.08f : 0.22f, half = w / 2 - skirt;
        int n = level ? (int)MathF.Round((run - 2 * flat) / 0.4f) : Math.Max(2, (int)MathF.Ceiling(rise / (stairs ? 0.17f : 0.21f)));
        float going = (run - 2 * flat) / n, riser = rise / n;
        // the treads, drawn; what is stood on is the slope under them. A moving stair's are their own mesh: one more below the
        // foot, one fewer at the head, which slides up by one pitch and starts again
        var t0 = stairs ? s : new Scratch();
        for (int i = stairs ? 0 : -1; i < (stairs ? n : n - 1); i++)
        {
            float za = flat + going * i, zb = za + going, ya = riser * i, yb = ya + riser;
            if (level) { ya = yb = 0.02f; }
            var tread = stairs ? TermStair : TermStep;
            t0.Quad(P(-half, yb, za), P(half, yb, za), P(half, yb, zb), P(-half, yb, zb), level && i % 2 != 0 ? tread.Dim(1.25f) : tread, false);
            // a marked front edge, on the riser where the climber sees it, and yellow sides a foot stays off
            if (!level)
            {
                float nose = yb - riser * 0.28f;
                t0.Quad(P(-half, ya, za), P(half, ya, za), P(half, nose, za), P(-half, nose, za), tread.Dim(0.7f), false);
                t0.Quad(P(-half, nose, za), P(half, nose, za), P(half, yb, za), P(-half, yb, za), stairs ? TermNosing : tread.Dim(1.5f), false);
            }
            if (!stairs)
                foreach (int side in new[] { -1, 1 })
                    t0.Quad(P(side * half, yb + 0.012f, za), P(side * (half - 0.06f), yb + 0.012f, za), P(side * (half - 0.06f), yb + 0.012f, zb), P(side * half, yb + 0.012f, zb), TermYellow, false);
        }
        if (!stairs)
        {
            // (a pallet's two shades are two pitches, else the belt would flicker instead of roll)
            int by = level ? 2 : 1;
            var pitch = (P(0, riser, going) - P(0, 0, 0)) * by * (l.Kind == TermLink.EscalatorDown ? -1 : 1);
            steps.Add(new TerminalSteps(new MeshData(t0.V.ToArray(), t0.C.ToArray(), []), pitch, level ? TerminalMotion.TravelatorSpeed : TerminalMotion.EscalatorSpeed));
        }
        // the landings; a moving stair's upper one reaches over the step that goes under it
        float head = run - flat - (stairs ? 0 : going * (level ? 2 : 1)), foot = level ? flat + going : flat;
        if (!stairs && !level) s.Quad(P(-half, rise - riser, head), P(half, rise - riser, head), P(half, rise + 0.03f, head), P(-half, rise + 0.03f, head), TermStep.Dim(0.7f), false);
        foreach (var (a, b, y) in new[] { (0f, foot, level ? 0.045f : 0.022f), (head, run, rise + (stairs ? 0.022f : level ? 0.045f : 0.035f)) }) s.Quad(P(-half, y, a), P(half, y, a), P(half, y, b), P(-half, y, b), stairs ? TermStair : TermMetal, false);
        var stand = new List<Vector3>();
        (float Z, float Y)[] path = level ? [(-0.05f, 0), (run + 0.05f, 0)] : [(-0.05f, 0), (flat, 0.0f), (run - flat, rise), (run + 0.05f, rise)];
        for (int i = 0; i + 1 < path.Length; i++)
        {
            var (a, b) = (path[i], path[i + 1]);
            Vector3 p = P(-half, a.Y + 0.01f, a.Z), q = P(half, a.Y + 0.01f, a.Z), r = P(half, b.Y + 0.01f, b.Z), t = P(-half, b.Y + 0.01f, b.Z);
            stand.AddRange([p, q, r, p, r, t]);
        }
        if (stairs) s.Col.AddRange(stand);
        else
        {
            var along = (P(0, rise, run - flat) - P(0, 0, flat)).Normalized();
            moving.Add((stand.ToArray(), along * (level ? TerminalMotion.TravelatorSpeed : l.Kind == TermLink.EscalatorDown ? -TerminalMotion.EscalatorSpeed : TerminalMotion.EscalatorSpeed)));
        }
        // the sides, from the floor or the underside up, and the rail along them
        const float under = 0.55f, rail = 0.95f;
        foreach (int side in new[] { -1, 1 })
        {
            float xi = side * half, xo = side * w / 2;
            for (int i = 0; i + 1 < path.Length; i++)
            {
                float za = Math.Clamp(path[i].Z, 0, run), zb = Math.Clamp(path[i + 1].Z, 0, run), ya = path[i].Y, yb = path[i + 1].Y;
                foreach (float x in new[] { xi, xo })
                    s.Quad(P(x, Math.Max(0, ya - under), za), P(x, Math.Max(0, yb - under), zb), P(x, yb + 0.2f, zb), P(x, ya + 0.2f, za), stairs ? TermWall : TermMetal, false);
                s.Quad(P(xi, ya + 0.2f, za), P(xo, ya + 0.2f, za), P(xo, yb + 0.2f, zb), P(xi, yb + 0.2f, zb), TermMetal, false);
                float xm = (xi + xo) / 2;
                glass.Quad(P(xm, ya + 0.2f, za), P(xm, yb + 0.2f, zb), P(xm, yb + rail, zb), P(xm, ya + rail, za), PaneTint, false);
                Rod(s, P(xm, ya + rail, za), P(xm, yb + rail, zb), 0.045f, stairs ? TermMetal : TermRubber);
                // solid down to the floor: nobody walks under a flight
                s.Col.AddRange([P(xo, 0, za), P(xo, 0, zb), P(xo, yb + rail + 0.1f, zb), P(xo, 0, za), P(xo, yb + rail + 0.1f, zb), P(xo, ya + rail + 0.1f, za)]);
            }
        }
        // its belly, and what closes the space under its head
        for (int i = 0; i + 1 < path.Length; i++)
        {
            var (a, b) = (path[i], path[i + 1]);
            if (b.Y - under <= 0) continue;
            s.Quad(P(-w / 2, Math.Max(0, a.Y - under), a.Z), P(w / 2, Math.Max(0, a.Y - under), a.Z), P(w / 2, b.Y - under, Math.Min(run, b.Z)), P(-w / 2, b.Y - under, Math.Min(run, b.Z)), TermMetal.Dim(0.8f), false);
        }
        if (level) return;
        s.Col.AddRange([P(-w / 2, 0, run), P(w / 2, 0, run), P(w / 2, rise - 0.02f, run), P(-w / 2, 0, run), P(w / 2, rise - 0.02f, run), P(-w / 2, rise - 0.02f, run)]);
        s.Quad(P(-w / 2, rise - under, run - 0.02f), P(w / 2, rise - under, run - 0.02f), P(w / 2, rise, run - 0.02f), P(-w / 2, rise, run - 0.02f), TermFrame, false);

        void LiftShaft()
        {
            // a glass shaft with steel corners; its cabin and the doors toward z = 0 on both floors move (TerminalLift)
            float top = rise + Math.Min(2.9f, headroom);
            foreach (var (x, z) in new[] { (-w / 2, 0f), (w / 2 - 0.12f, 0f), (-w / 2, run - 0.12f), (w / 2 - 0.12f, run - 0.12f) }) Box(x, 0, z, x + 0.12f, top, z + 0.12f, TermFrame, true, 0.02f);
            foreach (float y in new[] { 0f, rise })
            {
                foreach (int side in new[] { -1, 1 })
                {
                    float xa = side * LiftDoor, xb = side * (w / 2 - 0.12f);
                    Box(Math.Min(xa, xb), y, 0.02f, Math.Max(xa, xb), y + 2.15f, 0.06f, TermMetal, true, 0.02f);
                }
                Box(-w / 2, y + 2.15f, 0, w / 2, y + 2.4f, 0.12f, TermFrame, true);
            }
            if (rise > 2.6f) Box(-w / 2 + 0.12f, 2.4f, 0.02f, w / 2 - 0.12f, rise, 0.06f, TermMetal, true);
            foreach (var (a, b) in new[] { (P(-w / 2 + 0.05f, 0, 0), P(-w / 2 + 0.05f, 0, run)), (P(w / 2 - 0.05f, 0, 0), P(w / 2 - 0.05f, 0, run)), (P(-w / 2, 0, run - 0.05f), P(w / 2, 0, run - 0.05f)) })
            {
                var up = Vector3.Up * top;
                glass.Quad(a, b, b + up, a + up, PaneTint, false);
                s.Col.AddRange([a, b, b + up, a, b + up, a + up]);
            }
            Box(-w / 2, top, 0, w / 2, top + 0.1f, run, TermFrame, true);
        }
    }

    /// <summary>Half a lift's doorway, metres.</summary>
    public const float LiftDoor = 0.6f;

    /// <summary>A lift's cabin, its floor at 0 in the link's frame: glass walls, a lit ceiling, open toward z = 0; and one leaf of its doors, closed at x 0..<see cref="LiftDoor"/>.</summary>
    public static (MeshData Cabin, MeshData Glass, MeshData Leaf) TerminalLift(float w, float run)
    {
        var (s, glass, leaf) = (new Scratch(), new Scratch(), new Scratch());
        float x = w / 2 - 0.16f, z0 = 0.16f, z1 = run - 0.16f, h = 2.3f;
        s.Collider(new Vector3(-x, -0.12f, z0), new Vector3(x, 0.012f, z1));
        s.Box(new Vector3(-x, -0.12f, z0), new Vector3(x, 0.02f, z1), TermStep.Dim(1.4f), false);
        s.Box(new Vector3(-x, h, z0), new Vector3(x, h + 0.08f, z1), TermMetal, true);
        s.Quad(new(-x + 0.3f, h - 0.01f, z0 + 0.3f), new(x - 0.3f, h - 0.01f, z0 + 0.3f), new(x - 0.3f, h - 0.01f, z1 - 0.3f), new(-x + 0.3f, h - 0.01f, z1 - 0.3f), LampGlow, false);
        foreach (var (a, b) in new[] { (new Vector3(-x, 0, z0), new Vector3(-x, 0, z1)), (new Vector3(x, 0, z0), new Vector3(x, 0, z1)), (new Vector3(-x, 0, z1), new Vector3(x, 0, z1)) })
        {
            glass.Quad(a + Vector3.Up * 0.02f, b + Vector3.Up * 0.02f, b + Vector3.Up * h, a + Vector3.Up * h, PaneTint, false);
            s.Col.AddRange([a, b, b + Vector3.Up * h, a, b + Vector3.Up * h, a + Vector3.Up * h]);
            // (they end inside the front panels, not in their faces)
            var from = a.Z < z1 ? a + Vector3.Back * 0.02f : a;
            Rod(s, from + Vector3.Up * 0.95f, b + Vector3.Up * 0.95f, 0.025f, TermMetal);
            Rod(s, from + Vector3.Up * 0.05f, b + Vector3.Up * 0.05f, 0.05f, TermFrame);
        }
        foreach (int side in new[] { -1, 1 })
        {
            float a = side * LiftDoor, b = side * x;
            var (lo, hi) = (new Vector3(Math.Min(a, b), 0, z0), new Vector3(Math.Max(a, b), h, z0 + 0.04f));
            s.Collider(lo, hi);
            // (drawn just past the side panes' planes, and up into the roof)
            var past = new Vector3(side * 0.012f, 0, 0);
            s.Laid(new Vector3(lo.X, 0.02f, z0) + (side < 0 ? past : default), new Vector3(hi.X, h + 0.02f, hi.Z) + (side > 0 ? past : default), TermMetal);
        }
        // solid 4 cm thick, drawn 2, and up into the lintel: a landing's slide into the panels beside it, whose faces theirs would share
        leaf.Collider(new Vector3(0.005f, 0, -0.02f), new Vector3(LiftDoor, 2.15f, 0.02f));
        leaf.Box(new Vector3(0.005f, 0, -0.01f), new Vector3(LiftDoor, 2.17f, 0.01f), TermMetal.Dim(1.12f), false);
        static MeshData Data(Scratch t) => new(t.V.ToArray(), t.C.ToArray(), t.Col.ToArray());
        return (Data(s), Data(glass), Data(leaf));
    }

    /// <summary>The opening a flight comes up through: the slab's edge, and glass on the three sides nobody steps off at.</summary>
    private static void Shaft(Scratch s, Scratch glass, TerminalShape shape, TerminalLink l)
    {
        float y = shape.Y(l.UpperLevel), slab = TerminalNorms.Slab;
        var r = TerminalShape.Shaft(l);
        Vector3 P(float x, float z, float h) => V3(l.Frame.Out(new Vector2(x, z)), y + h);
        Vector2[] c = [new(r.X0, r.Z1), new(r.X0, r.Z0), new(r.X1, r.Z0), new(r.X1, r.Z1)];
        for (int i = 0; i < 4; i++)
        {
            var (a, b) = (c[i], c[(i + 1) % 4]);
            // (a lift's own shaft fills the hole: the slab's edge stays a centimetre behind its posts)
            var away = l.Kind == TermLink.Lift ? new Vector2(b.Y - a.Y, a.X - b.X).Normalized() * 0.012f : Vector2.Zero;
            s.Quad(P(a.X + away.X, a.Y + away.Y, -slab), P(b.X + away.X, b.Y + away.Y, -slab), P(b.X + away.X, b.Y + away.Y, 0), P(a.X + away.X, a.Y + away.Y, 0), TermWall, true);
            if (l.Kind == TermLink.Lift) continue;
            // (turned stairs are stepped off where they are stepped on, over their upper flight: up to the post between the two, not into it)
            if (l.Turned != 0 && i == 1) { if (l.Turned < 0) b = new Vector2(-0.05f, b.Y); else a = new Vector2(0.05f, a.Y); }
            if (i < 3 || l.Turned != 0) Balustrade(s, glass, P(a.X, a.Y, 0), P(b.X, b.Y, 0));
        }
    }

    /// <summary>The slab and the wall's foot at the ground outside (#2653). In the apron's own grey: where the ground comes up through it is not a line.</summary>
    private static void Apron(Scratch s, Scratch slab, TermApron apron)
    {
        // the ground's own colour, as EarthWorld gives it to its points
        var paving = Terrain.CoverPalette.ColorFor(TerminalGround.Paving, 0, 0.5f).SrgbToLinear();
        foreach (var (a, b, c, d, foot) in apron.Faces())
            if (foot) s.Quad(a, b, c, d, ShellBand, true);
            else slab.Quad(a, b, c, d, paving, true);
    }

    // ---- the outside -------------------------------------------------------------------------------------------------------

    /// <summary>The walls between the zones with their openings, and the upper floors: a low sun came through the glass of one hall onto the people of the next.</summary>
    private static MeshData Shade(TerminalShape shape)
    {
        var s = new Scratch();
        foreach (var w in shape.Walls)
        {
            // (a wall between two zones is there from both sides)
            if (w.Wall.Other < w.Wall.Zone) continue;
            float top = w.FromY + w.Clear, u = 0;
            void Wall(float a, float b, float lo, float hi)
            {
                if (b - a > 0.02f && hi - lo > 0.02f) s.Quad(V3(w.At(a, 0), lo), V3(w.At(b, 0), lo), V3(w.At(b, 0), hi), V3(w.At(a, 0), hi), ShellPanel, false);
            }
            foreach (var c in w.Cuts.Where(c => c.Kind != WallCutKind.Blind).OrderBy(c => c.U0))
            {
                Wall(u, c.U0, w.FromY, top);
                Wall(Math.Max(u, c.U0), c.U1, w.FromY, w.FromY + c.Bottom);
                Wall(Math.Max(u, c.U0), c.U1, w.FromY + c.Top, top);
                u = Math.Max(u, c.U1);
            }
            Wall(u, w.Wall.Length, w.FromY, top);
        }
        foreach (var z in shape.Plan.Zones)
        {
            if (!z.IsHall || z.Level == 0) continue;
            float y = shape.Y(z.Level) - 0.1f;
            foreach (var r in z.Pieces) s.Quad(new(r.Min.X, y, r.Min.Y), new(r.Max.X, y, r.Min.Y), new(r.Max.X, y, r.Max.Y), new(r.Min.X, y, r.Max.Y), ShellRoof, false);
        }
        return new MeshData(s.V.ToArray(), s.C.ToArray(), []);
    }

    /// <summary>The whole building from outside: panels and glass openings as the sections have them, the roof, a canopy over each street door.</summary>
    public static TerminalShellMesh TerminalShell(TerminalShape shape)
    {
        var plan = shape.Plan;
        var s = new Scratch();
        var blinds = new Dictionary<TerminalTile, Scratch>();
        const float parapet = 0.9f, low = 0.35f;
        foreach (var tile in shape.Tiles)
            foreach (var w in shape.WallsOf(tile))
            {
                if (w.Wall.Other != TerminalWall.Outside) continue;
                float len = w.Wall.Length;
                Vector3 Map(float u, float y, float d) => V3(w.At(u, -d), y);
                // the hall's own storey, then what the building has over it
                float under = Math.Min(w.TopY, w.FromY + w.Clear + TerminalNorms.Slab);
                bool tower = plan.AtTower(w.Middle, w.Wall.Out);
                var storeys = w.TopY < plan.Height - 0.01f || tower ? [] : shape.Storeys(under, w.TopY);
                Face(s, Map, len, w.FromY, storeys.Count > 0 ? under : w.TopY, w.Cuts.Select(c => (c.U0, c.U1, c.Bottom, c.Top, true)), ShellPanel, ShellBand, TerminalShape.Inset * 0.5f, shade: false);
                foreach (var (from, to) in storeys) Storey(Map, len, from, to, from + 0.7f);
                foreach (var c in w.Cuts) if (c.Kind == WallCutKind.Blind) Dark(Map, c.U0, c.U1, w.FromY + c.Bottom, w.FromY + c.Top);
                // a band at the floor line and along the roof
                if (w.FromY > 0.1f) Band(Map, len, w.FromY - 0.05f, w.FromY + 0.35f);
                if (w.Roofed) Edge(Map, len, w.TopY, w.TopY < plan.Height - 0.01f ? low : parapet);
                foreach (var c in w.Cuts)
                {
                    if (c.Kind == WallCutKind.Blind) continue;
                    if (!blinds.TryGetValue(tile, out var b)) blinds[tile] = b = new Scratch();
                    float lo = w.FromY + c.Bottom, hi = Math.Min(w.TopY, w.FromY + c.Top), d = TerminalShape.Inset * 0.5f;
                    b.Quad(Map(c.U0, lo, d), Map(c.U1, lo, d), Map(c.U1, hi, d), Map(c.U0, hi, d), BlindTint, false);
                    if (c.Kind == WallCutKind.Door && plan.Doors[c.Door].Kind == DoorKind.Entrance) Canopy(w, c, hi);
                }
            }
        var slab = new Scratch();
        Apron(s, slab, new TermApron(plan));
        var (body, arms) = shape.Roofs();
        Roof(body, plan.Height);
        foreach (var (floor, y) in arms) Roof(floor, y);
        // over an arm's roof the body's wall goes on: the rest of the hall's own glass, and the storeys over it
        foreach (var (hall, arm) in shape.Mouths)
        {
            float y0 = shape.Y(hall.Level), from = y0 + TerminalArm.Roof, len = arm.A.DistanceTo(arm.B);
            // (along it with the outside to the same hand as along the walls, or its faces are seen from the hall only)
            var d = (arm.A - arm.B) / len;
            var o = new Vector2(d.Y, -d.X);
            Vector3 Map(float u, float y, float back) => V3(arm.B + d * u - o * back, y);
            float under = Math.Min(plan.Height, y0 + hall.Clear + TerminalNorms.Slab), glass = y0 + Math.Min(hall.Clear - 0.45f, 9);
            var storeys = shape.Storeys(under, plan.Height);
            if (storeys.Count == 0) under = plan.Height;
            Storey(Map, len, from, under, from + 0.5f, glass);
            foreach (var (a, b) in storeys) Storey(Map, len, a, b, a + 0.7f);
            Edge(Map, len, plan.Height, parapet);
        }
        // (the figures' material reads the alpha as a finish)
        return new TerminalShellMesh(new MeshData(s.V.ToArray(), HallSurfaces.Bare(s.C), s.Col.ToArray()),
            blinds.ToDictionary(b => b.Key, b => new MeshData(b.Value.V.ToArray(), b.Value.C.ToArray(), [])),
            new MeshData(slab.V.ToArray(), slab.C.ToArray(), slab.Col.ToArray())) { Shade = Shade(shape) };

        void Roof(Region r, float y)
        {
            var t = r.Triangles();
            for (int i = 0; i + 2 < t.Count; i += 3) s.Tri(V3(t[i], y), V3(t[i + 1], y), V3(t[i + 2], y), ShellRoof, true);
        }

        void Band(Func<float, float, float, Vector3> map, float len, float lo, float hi) =>
            s.Quad(map(0, lo, -0.03f), map(len, lo, -0.03f), map(len, hi, -0.03f), map(0, hi, -0.03f), ShellBand, false);

        // the parapet: its two faces, its top and the band under it
        void Edge(Func<float, float, float, Vector3> map, float len, float y, float high)
        {
            float top = y + high;
            s.Quad(map(0, y, 0), map(len, y, 0), map(len, top, 0), map(0, top, 0), ShellPanel, true);
            s.Quad(map(len, y, 0.2f), map(0, y, 0.2f), map(0, top, 0.2f), map(len, top, 0.2f), ShellPanel * 0.8f, false);
            s.Quad(map(0, top, 0), map(len, top, 0), map(len, top, 0.2f), map(0, top, 0.2f), ShellBand, false);
            Band(map, len, top - 0.35f, top);
        }

        // a stretch of wall nobody gets to the inside of, with a band of glass as long as it is and posts every 3 m
        void Storey(Func<float, float, float, Vector3> map, float len, float from, float to, float sill, float? head = null)
        {
            float top = Math.Min(head ?? to - 0.5f, to - 0.3f);
            bool glass = len > 1.4f && top - sill > 0.9f;
            Face(s, map, len, from, to, glass ? [(0.15f, len - 0.15f, sill - from, top - from, true)] : [], ShellPanel, ShellBand, TerminalShape.Inset * 0.5f, shade: false);
            if (glass) Dark(map, 0.15f, len - 0.15f, sill, top);
        }

        void Dark(Func<float, float, float, Vector3> map, float u0, float u1, float lo, float hi)
        {
            const float back = TerminalShape.Inset * 0.5f, post = 0.05f;
            s.Quad(map(u0, lo, back), map(u1, lo, back), map(u1, hi, back), map(u0, hi, back), BlindTint, true);
            int n = Math.Max(1, (int)MathF.Round((u1 - u0) / 3));
            for (int i = 1; i < n; i++)
            {
                float u = Mathf.Lerp(u0, u1, (float)i / n);
                s.Quad(map(u - post, lo, 0.005f), map(u + post, lo, 0.005f), map(u + post, hi, 0.005f), map(u - post, hi, 0.005f), ShellBand, false);
            }
        }

        void Canopy(WallPiece w, WallCut c, float y)
        {
            float a = c.U0 - 2, b = c.U1 + 2, lo = y + 0.35f, hi = lo + 0.25f;
            Vector3 P(float u, float d, float h) => V3(w.At(u, d), h);
            (float U, float D)[] e = [(a, 0), (b, 0), (b, 3), (a, 3)];
            foreach (float h in new[] { lo, hi }) s.Quad(P(a, 0, h), P(b, 0, h), P(b, 3, h), P(a, 3, h), h == hi ? ShellRoof : ShellPanel, true);
            for (int i = 1; i < 4; i++) s.Quad(P(e[i].U, e[i].D, lo), P(e[(i + 1) % 4].U, e[(i + 1) % 4].D, lo), P(e[(i + 1) % 4].U, e[(i + 1) % 4].D, hi), P(e[i].U, e[i].D, hi), ShellBand, true);
        }
    }
}
