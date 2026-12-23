using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.PaintArena;

[Flags]
public enum ArenaFaces
{
    None = 0, PosX = 1, NegX = 2, PosY = 4, NegY = 8, PosZ = 16, NegZ = 32, All = 63,
}

/// <summary>The way a wedge rises: its high end is on that side (a ramp's low end is flat on the floor).</summary>
public enum ArenaRamp { None, PosX, NegX, PosZ, NegZ }

/// <summary>
/// One solid of the grey box arena: an axis-aligned box, or a wedge of it (<paramref name="Ramp"/>). Its dimensions are
/// multiples of the 0.25 m cell. <paramref name="Faces"/> are the faces that get a panel (a wedge: its high end only,
/// plus its slope), <paramref name="NoPaint"/> the built faces that cannot hold paint, <paramref name="Paintable"/> false
/// for a whole solid that cannot (spawn platforms, roofs). <paramref name="Tint"/> colours a team's own.
/// </summary>
public readonly record struct ArenaBox(
    Vector3 Center, Vector3 Size, ArenaRamp Ramp = ArenaRamp.None, ArenaFaces Faces = ArenaFaces.All,
    ArenaFaces NoPaint = ArenaFaces.None, bool Paintable = true, PaintTeam Tint = PaintTeam.None)
{
    private static int Mm(float m) => (int)MathF.Round(m * 1000f);
    public Vector3I MinMm => new(Mm(Center.X - Size.X / 2), Mm(Center.Y - Size.Y / 2), Mm(Center.Z - Size.Z / 2));
    public Vector3I MaxMm => new(Mm(Center.X + Size.X / 2), Mm(Center.Y + Size.Y / 2), Mm(Center.Z + Size.Z / 2));
    public Vector3 Min => Center - Size / 2;
    public Vector3 Max => Center + Size / 2;

    /// <summary>The faces a wedge builds: only the high end's.</summary>
    public ArenaFaces HighEnd => Ramp switch
    {
        ArenaRamp.PosX => ArenaFaces.PosX, ArenaRamp.NegX => ArenaFaces.NegX,
        ArenaRamp.PosZ => ArenaFaces.PosZ, ArenaRamp.NegZ => ArenaFaces.NegZ, _ => ArenaFaces.None,
    };

    /// <summary>Whether a point (millimetres) is inside the solid, strictly or, with <paramref name="closed"/>, on its skin too.</summary>
    public bool Contains(Vector3I p, bool closed = false)
    {
        var mn = MinMm; var mx = MaxMm;
        static bool In(int v, int lo, int hi, bool c) => c ? v >= lo && v <= hi : v > lo && v < hi;
        if (!In(p.X, mn.X, mx.X, closed) || !In(p.Y, mn.Y, mx.Y, closed) || !In(p.Z, mn.Z, mx.Z, closed)) return false;
        if (Ramp == ArenaRamp.None) return true;
        long along = Ramp switch
        {
            ArenaRamp.PosX => p.X - mn.X, ArenaRamp.NegX => mx.X - p.X, ArenaRamp.PosZ => p.Z - mn.Z, _ => mx.Z - p.Z,
        };
        long run = Ramp is ArenaRamp.PosX or ArenaRamp.NegX ? mx.X - mn.X : mx.Z - mn.Z;
        long h = mn.Y + along * (mx.Y - mn.Y) / run;
        return closed ? p.Y <= h : p.Y < h;
    }

    /// <summary>The solid turned half a circle about the arena's vertical axis.</summary>
    public ArenaBox Rotated() => this with
    {
        Center = new Vector3(-Center.X, Center.Y, -Center.Z),
        Ramp = Ramp switch
        {
            ArenaRamp.PosX => ArenaRamp.NegX, ArenaRamp.NegX => ArenaRamp.PosX,
            ArenaRamp.PosZ => ArenaRamp.NegZ, ArenaRamp.NegZ => ArenaRamp.PosZ, _ => ArenaRamp.None,
        },
        Faces = Turn(Faces), NoPaint = Turn(NoPaint),
        Tint = Tint == PaintTeam.A ? PaintTeam.B : Tint == PaintTeam.B ? PaintTeam.A : PaintTeam.None,
    };

    private static ArenaFaces Turn(ArenaFaces f)
    {
        var r = f & (ArenaFaces.PosY | ArenaFaces.NegY);
        if ((f & ArenaFaces.PosX) != 0) r |= ArenaFaces.NegX;
        if ((f & ArenaFaces.NegX) != 0) r |= ArenaFaces.PosX;
        if ((f & ArenaFaces.PosZ) != 0) r |= ArenaFaces.NegZ;
        if ((f & ArenaFaces.NegZ) != 0) r |= ArenaFaces.PosZ;
        return r;
    }
}

/// <summary>A place to start: arena-local position (feet) and yaw as Godot's <c>Rotation.Y</c>.</summary>
public readonly record struct ArenaSpawn(Vector3 Position, float Yaw);

/// <summary>
/// An arena as data: its solids, the panels that cover every exposed face of them (no two overlap, a face hidden by
/// another solid has none), the spawns and the bounds. Pure: the server holds it too (docs/notes/combat/paint-arena.md).
/// </summary>
public sealed class ArenaLayout
{
    private const int CellMm = 250;

    private readonly PaintPanel[] _panels;
    private readonly int[] _owner;
    private readonly ArenaBox[] _boxes;

    public IReadOnlyList<PaintPanel> Panels => _panels;
    public IReadOnlyList<ArenaBox> Boxes => _boxes;
    /// <summary>The box each panel belongs to, by index in <see cref="Boxes"/>.</summary>
    public IReadOnlyList<int> PanelBox => _owner;
    public IReadOnlyList<ArenaSpawn> SpawnsA { get; }
    public IReadOnlyList<ArenaSpawn> SpawnsB { get; }
    public Aabb Bounds { get; }

    public ArenaLayout(IEnumerable<ArenaBox> boxes, IReadOnlyList<ArenaSpawn> spawnsA, IReadOnlyList<ArenaSpawn> spawnsB, Aabb bounds)
    {
        _boxes = [.. boxes];
        SpawnsA = spawnsA;
        SpawnsB = spawnsB;
        Bounds = bounds;
        var panels = new List<PaintPanel>();
        var owner = new List<int>();
        for (int b = 0; b < _boxes.Length; b++) BuildPanels(b, panels, owner);
        _panels = [.. panels];
        _owner = [.. owner];
    }

    // ---- panels from solids -------------------------------------------------------------------------------------

    private readonly record struct FaceDef(ArenaFaces Flag, int Axis, int Sign, int U, int V);

    // U x V = the outward normal, U and V along +axes
    private static readonly FaceDef[] Defs =
    [
        new(ArenaFaces.PosY, 1, 1, 2, 0), new(ArenaFaces.NegY, 1, -1, 0, 2),
        new(ArenaFaces.PosX, 0, 1, 1, 2), new(ArenaFaces.NegX, 0, -1, 2, 1),
        new(ArenaFaces.PosZ, 2, 1, 0, 1), new(ArenaFaces.NegZ, 2, -1, 1, 0),
    ];

    private static int Get(Vector3I v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
    private static Vector3I Set(Vector3I v, int axis, int value) =>
        axis == 0 ? new(value, v.Y, v.Z) : axis == 1 ? new(v.X, value, v.Z) : new(v.X, v.Y, value);
    private static Vector3 Unit(int axis) => axis == 0 ? Vector3.Right : axis == 1 ? Vector3.Up : Vector3.Back;
    private static Vector3 Metres(Vector3I mm) => new(mm.X / 1000f, mm.Y / 1000f, mm.Z / 1000f);

    private static int Cells(int mm, ArenaBox b)
    {
        if (mm <= 0 || mm % CellMm != 0) throw new ArgumentException($"box {b}: a size is not whole cells");
        return mm / CellMm;
    }

    private void BuildPanels(int bi, List<PaintPanel> panels, List<int> owner)
    {
        var b = _boxes[bi];
        var mn = b.MinMm; var mx = b.MaxMm;
        if (b.Ramp != ArenaRamp.None) Slope(bi, b, mn, mx, panels, owner);
        foreach (var d in Defs)
        {
            var wanted = b.Ramp == ArenaRamp.None ? b.Faces : b.Faces & b.HighEnd;
            if ((wanted & d.Flag) == 0) continue;
            int plane = d.Sign > 0 ? Get(mx, d.Axis) : Get(mn, d.Axis);
            int u0 = Get(mn, d.U), v0 = Get(mn, d.V);
            int cu = Cells(Get(mx, d.U) - u0, b), cv = Cells(Get(mx, d.V) - v0, b);
            var open = new bool[cu * cv];
            for (int j = 0; j < cv; j++)
                for (int i = 0; i < cu; i++)
                {
                    var p = Set(Set(Set(Vector3I.Zero, d.Axis, plane), d.U, u0 + (2 * i + 1) * (CellMm / 2)), d.V, v0 + (2 * j + 1) * (CellMm / 2));
                    open[j * cu + i] = !Hidden(bi, d, p);
                }
            bool paintable = b.Paintable && (b.NoPaint & d.Flag) == 0;
            bool[] used = new bool[open.Length];
            for (int j = 0; j < cv; j++)
                for (int i = 0; i < cu; i++)
                {
                    if (!open[j * cu + i] || used[j * cu + i]) continue;
                    int w = 1;
                    while (i + w < cu && open[j * cu + i + w] && !used[j * cu + i + w]) w++;
                    int h = 1;
                    for (; j + h < cv; h++)
                    {
                        bool row = true;
                        for (int k = 0; k < w && row; k++) row = open[(j + h) * cu + i + k] && !used[(j + h) * cu + i + k];
                        if (!row) break;
                    }
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) used[(j + y) * cu + i + x] = true;
                    var origin = Set(Set(Set(Vector3I.Zero, d.Axis, plane), d.U, u0 + i * CellMm), d.V, v0 + j * CellMm);
                    panels.Add(new PaintPanel(Metres(origin), Unit(d.U), Unit(d.V), w * PaintGrid.Cell, h * PaintGrid.Cell,
                        paintable, paintable && d.Flag == ArenaFaces.PosY));
                    owner.Add(bi);
                }
        }
    }

    /// <summary>Whether the cell of box <paramref name="bi"/>'s face at <paramref name="p"/> is covered: inside another solid, or already drawn by an earlier one.</summary>
    private bool Hidden(int bi, FaceDef d, Vector3I p)
    {
        var out10 = Set(p, d.Axis, Get(p, d.Axis) + d.Sign * 10);
        for (int k = 0; k < _boxes.Length; k++)
        {
            if (k == bi) continue;
            var o = _boxes[k];
            if (o.Contains(out10)) return true;
            // the same face of an earlier solid in the same plane: it already has this cell
            if (k < bi && o.Ramp == ArenaRamp.None && (o.Faces & d.Flag) != 0)
            {
                var omn = o.MinMm; var omx = o.MaxMm;
                int plane = d.Sign > 0 ? Get(omx, d.Axis) : Get(omn, d.Axis);
                if (plane == Get(p, d.Axis)
                    && Get(p, d.U) > Get(omn, d.U) && Get(p, d.U) < Get(omx, d.U)
                    && Get(p, d.V) > Get(omn, d.V) && Get(p, d.V) < Get(omx, d.V)) return true;
            }
        }
        return false;
    }

    private void Slope(int bi, ArenaBox b, Vector3I mn, Vector3I mx, List<PaintPanel> panels, List<int> owner)
    {
        // run axis and direction h; the width runs along p = h x up
        (int runAxis, int hs) = b.Ramp switch
        {
            ArenaRamp.PosX => (0, 1), ArenaRamp.NegX => (0, -1), ArenaRamp.PosZ => (2, 1), _ => (2, -1),
        };
        int widthAxis = runAxis == 0 ? 2 : 0;
        int ps = runAxis == 0 ? hs : -hs;   // p = +z for +x, -z for -x, -x for +z, +x for -z
        // p = h x up: +x -> +z, -x -> -z, +z -> -x, -z -> +x
        ps = runAxis == 0 ? hs : -hs;
        int run = Get(mx, runAxis) - Get(mn, runAxis), width = Get(mx, widthAxis) - Get(mn, widthAxis), rise = mx.Y - mn.Y;
        Cells(run, b); Cells(width, b);
        var origin = new Vector3I(0, mn.Y, 0);
        origin = Set(origin, runAxis, hs > 0 ? Get(mn, runAxis) : Get(mx, runAxis));
        origin = Set(origin, widthAxis, ps > 0 ? Get(mn, widthAxis) : Get(mx, widthAxis));
        var h = Unit(runAxis) * hs;
        var u = Unit(widthAxis) * ps;
        var v = (h * (run / 1000f) + Vector3.Up * (rise / 1000f)).Normalized();
        bool paintable = b.Paintable && (b.NoPaint & ArenaFaces.PosY) == 0;
        panels.Add(new PaintPanel(Metres(origin), u, v, width / 1000f, run / 1000f, paintable, paintable, 0, 0, rise / 1000f));
        owner.Add(bi);
    }

    // ---- rays ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The first face of any solid the segment <paramref name="from"/> to <paramref name="to"/> crosses (arena-local, pure float
    /// maths: the server uses it for shots). A segment starting inside a solid does not hit that solid.
    /// <paramref name="panel"/> is the panel under the hit, -1 where the face has none.
    /// </summary>
    public bool Raycast(Vector3 from, Vector3 to, out Vector3 hit, out Vector3 normal, out int panel)
    {
        hit = to; normal = Vector3.Zero; panel = -1;
        var dir = to - from;
        float best = float.MaxValue;
        Span<Vector3> n = stackalloc Vector3[7];
        Span<float> d = stackalloc float[7];
        foreach (var box in _boxes)
        {
            int count = Planes(box, n, d);
            float t0 = 0f, t1 = 1f;
            Vector3 enter = Vector3.Zero;
            bool miss = false;
            for (int i = 0; i < count && !miss; i++)
            {
                float denom = n[i].Dot(dir), dist = d[i] - n[i].Dot(from);
                if (denom == 0f) { miss = dist < 0f; continue; }
                float t = dist / denom;
                if (denom < 0f) { if (t > t0) { t0 = t; enter = n[i]; } }
                else if (t < t1) t1 = t;
                miss = t0 > t1;
            }
            if (miss || enter == Vector3.Zero || t0 >= best) continue;
            best = t0;
            normal = enter;
        }
        if (best == float.MaxValue) return false;
        hit = from + dir * best;
        panel = PanelAt(hit, normal);
        return true;
    }

    /// <summary>The panel a point on a face belongs to (its normal within 25 degrees of <paramref name="normal"/>), or -1.</summary>
    public int PanelAt(Vector3 point, Vector3 normal)
    {
        for (int p = 0; p < _panels.Length; p++)
        {
            ref readonly var pp = ref _panels[p];
            if (pp.Normal.Normalized().Dot(normal) < 0.9f) continue;
            if (MathF.Abs(pp.Project(point, out float u, out float v)) > 0.02f) continue;
            if (u >= -0.01f && v >= -0.01f && u <= pp.SizeU + 0.01f && v <= pp.SizeV + 0.01f) return p;
        }
        return -1;
    }

    /// <summary>The half-spaces <c>n.p &lt;= d</c> whose intersection is the solid.</summary>
    private static int Planes(ArenaBox b, Span<Vector3> n, Span<float> d)
    {
        var mn = b.Min; var mx = b.Max;
        n[0] = Vector3.Left; d[0] = -mn.X;
        n[1] = Vector3.Right; d[1] = mx.X;
        n[2] = Vector3.Down; d[2] = -mn.Y;
        n[3] = Vector3.Up; d[3] = mx.Y;
        n[4] = Vector3.Forward; d[4] = -mn.Z;   // -z
        n[5] = Vector3.Back; d[5] = mx.Z;
        if (b.Ramp == ArenaRamp.None) return 6;
        float run = b.Ramp is ArenaRamp.PosX or ArenaRamp.NegX ? b.Size.X : b.Size.Z, rise = b.Size.Y;
        var h = b.Ramp switch { ArenaRamp.PosX => Vector3.Right, ArenaRamp.NegX => Vector3.Left, ArenaRamp.PosZ => Vector3.Back, _ => Vector3.Forward };
        var slope = (Vector3.Up * run - h * rise).Normalized();
        var low = b.Center - h * (run / 2f) + Vector3.Down * (rise / 2f);
        n[6] = slope; d[6] = slope.Dot(low);
        return 7;
    }

    // ---- the first arena ----------------------------------------------------------------------------------------

    /// <summary>Boxes of a layout that is exactly symmetric under a half turn: each is added with its rotated twin.</summary>
    private static void Pair(List<ArenaBox> list, ArenaBox b)
    {
        list.Add(b);
        list.Add(b.Rotated());
    }

    /// <summary>
    /// "Dorfplatz", 48 x 32 m, grey boxes. Exactly the same under a turn of 180 degrees about the middle: a raised middle
    /// (1.25 m) round a fountain with a ramp each side; in two opposite corners a high lane (3 m) climbed by painting its
    /// end wall and by a ramp at the other end; in the other two a covered lane under an arcade roof; crates and carts
    /// against long sight lines; 4 m outer walls; raised spawn platforms (1.5 m, a drop and no way back, cannot be painted).
    /// </summary>
    /// <summary>The layout a match names (<see cref="PaintMatchState.Layout"/>), or null for one this build does not know.</summary>
    public static ArenaLayout? ById(string id) => id == "dorfplatz" ? _dorfplatz.Value : null;

    // built once (it is immutable): the first build is about 0.8 s, which froze the server and every client for that long at the countdown (#2408)
    private static readonly System.Lazy<ArenaLayout> _dorfplatz = new(Dorfplatz);

    /// <summary>Builds the named layouts on a worker thread, so the first match finds them ready: a server at start, a client when it learns the arena is on.</summary>
    public static void Prebuild() => System.Threading.Tasks.Task.Run(() => PaintNav.Of(_dorfplatz.Value));   // and the bots' waypoints (#2590)

    public static ArenaLayout Dorfplatz()
    {
        var b = new List<ArenaBox>
        {
            // the floor: only its top is a panel, and what stands on it covers it
            new(new Vector3(0, -0.5f, 0), new Vector3(48, 1, 32), Faces: ArenaFaces.PosY),
            // outer walls: the inner face is the only one
            new(new Vector3(0, 2, -16.5f), new Vector3(50, 4, 1), Faces: ArenaFaces.PosZ),
            new(new Vector3(0, 2, 16.5f), new Vector3(50, 4, 1), Faces: ArenaFaces.NegZ),
            new(new Vector3(-24.5f, 2, 0), new Vector3(1, 4, 32), Faces: ArenaFaces.PosX),
            new(new Vector3(24.5f, 2, 0), new Vector3(1, 4, 32), Faces: ArenaFaces.NegX),
            // the raised middle and its fountain
            new(new Vector3(0, 0.625f, 0), new Vector3(14, 1.25f, 12)),
            new(new Vector3(0, 1.875f, 0), new Vector3(3, 1.25f, 3)),
        };
        // spawn platforms: the drop is the open side, they cannot be painted
        Pair(b, new ArenaBox(new Vector3(-21, 0.75f, 0), new Vector3(6, 1.5f, 12), Paintable: false, Tint: PaintTeam.A));
        // the ramps up to the middle
        Pair(b, new ArenaBox(new Vector3(-9.5f, 0.625f, 0), new Vector3(5, 1.25f, 6), ArenaRamp.PosX));
        // high lane: a 3 m block whose west end wall is climbed once painted, and whose long side is not paintable
        Pair(b, new ArenaBox(new Vector3(-13, 1.5f, -14), new Vector3(18, 3, 4), NoPaint: ArenaFaces.PosZ));
        Pair(b, new ArenaBox(new Vector3(-1, 1.5f, -14), new Vector3(6, 3, 4), ArenaRamp.NegX));
        // covered lane: an arcade roof on four columns
        Pair(b, new ArenaBox(new Vector3(10, 2.625f, -14), new Vector3(16, 0.25f, 4), Paintable: false));
        foreach (float x in new[] { 3.5f, 8.5f, 13.5f, 17.5f })
            Pair(b, new ArenaBox(new Vector3(x, 1.25f, -12.5f), new Vector3(1, 2.5f, 1), Paintable: false));
        // cover on the raised middle: a low wall (1 m, a marmot or a crouched player hides behind it, one shoots over it) off
        // the fountain beside each ramp's arrival, and a market stall (2 m) across the other diagonal that breaks the long view
        Pair(b, new ArenaBox(new Vector3(-4.5f, 1.75f, 3.625f), new Vector3(3, 1f, 0.75f)));
        Pair(b, new ArenaBox(new Vector3(-4.5f, 2.25f, -3.375f), new Vector3(2.5f, 2f, 1.25f)));
        // stalls and hedges, 2 m high, that cut the long straight views at eye height; every one has a twin across the middle
        foreach (var (cx, cz, sx, sz) in new[]
        {
            (-2f, -9f, 1f, 4f), (-9f, 6f, 1f, 4f), (-14f, -4f, 1f, 4f), (-14f, 3f, 2f, 3f),
            (-13f, -9f, 1f, 4f), (-6f, 9f, 1f, 4f), (-20f, 9f, 4f, 1f), (-10f, -10f, 3f, 2f),
        })
            Pair(b, new ArenaBox(new Vector3(cx, 1f, cz), new Vector3(sx, 2f, sz)));
        // crates and carts against sight lines
        Pair(b, new ArenaBox(new Vector3(-13, 1, 9), new Vector3(2, 2, 2)));
        Pair(b, new ArenaBox(new Vector3(-5.5f, 0.625f, -9.75f), new Vector3(3, 1.25f, 1.5f)));
        Pair(b, new ArenaBox(new Vector3(-15.5f, 0.75f, -8.5f), new Vector3(1.5f, 1.5f, 1.5f)));
        Pair(b, new ArenaBox(new Vector3(-3, 0.625f, 9), new Vector3(3, 1.25f, 1.5f)));
        Pair(b, new ArenaBox(new Vector3(10, 1, 7), new Vector3(2, 2, 2)));

        var a = new List<ArenaSpawn>();
        var bb = new List<ArenaSpawn>();
        foreach (var (x, z) in new[] { (-22f, -3f), (-22f, 3f), (-20f, -1.5f), (-20f, 1.5f) })
        {
            a.Add(new ArenaSpawn(new Vector3(x, 1.5f, z), -MathF.PI / 2));
            bb.Add(new ArenaSpawn(new Vector3(-x, 1.5f, -z), MathF.PI / 2));
        }
        return new ArenaLayout(b, a, bb, new Aabb(new Vector3(-24, 0, -16), new Vector3(48, 4, 32)));
    }
}
