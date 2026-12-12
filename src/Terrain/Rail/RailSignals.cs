using Godot;

namespace UnitSport.Terrain.Rail;

/// <summary>A Swiss signal head (#2087), as #2063's <c>RSIG</c> kinds map onto them.</summary>
public enum RailSignalKind : byte
{
    /// <summary>Type L main signal (Hauptsignal): red, the greens and the oranges of aspects 0-6.</summary>
    MainL,
    /// <summary>Type L distant signal (Vorsignal): two orange over two green.</summary>
    DistantL,
    /// <summary>Type L main signal with its distant signal under it on one mast (the next main signal's warning).</summary>
    CombinedL,
    /// <summary>Type N combined signal: one compact light (red, orange, green) in a white ring, a speed number under it.</summary>
    CombinedN,
    /// <summary>A dwarf signal (Zwergsignal) beside the rail: three white lamps, for shunting.</summary>
    Dwarf,
}

/// <summary>
/// What a signal shows (#2087). The main aspects are the FDV's: 0 stop, 1 proceed, 2 40 km/h, 3 60, 5 90, 6 a short
/// run at 40; the distant ones warn of the next main signal. A type N head shows them as one light and its number;
/// a dwarf shows stop, proceed or caution.
/// </summary>
public enum RailAspect : byte
{
    Stop, Clear, Speed40, Speed60, Speed90, Short40,
    /// <summary>A distant signal's warning: the next main signal shows stop.</summary>
    Warning,
    /// <summary>A distant signal: the next main signal shows 40.</summary>
    Expect40,
    /// <summary>A dwarf signal: shunt with caution (the line may be occupied).</summary>
    Caution,
    /// <summary>All lamps dark (a signal out of use, or not yet wired).</summary>
    Dark,
}

/// <summary>
/// The Swiss rail signals (#2087): each head's screen, visors and mast as one shared mesh, and its lamps as lenses whose
/// colour is the aspect (<see cref="RailSignal"/>). Frame: the signal stands at the origin, its face looking +z (towards
/// the trains it speaks to), the track on its -x side by default. Heads after the FDV (R 300.2) and photos: type L
/// screens black with a white rim, lamps 21 cm behind visors, the main head's lowest lamp ~4.6 m over the rail on a
/// 6 m mast with a ladder; type N a compact light in a white ring (combined) with the speed number under it; the dwarf
/// 60 cm tall. Notes: <c>docs/notes/terrain/rail-furniture.md</c>.
/// </summary>
public static class RailSignals
{
    public enum Lamp : byte { Red, Green, Orange, White }

    /// <summary>One lens of a head: where it is (model frame), its size and its colour when lit.</summary>
    public readonly record struct Lens(Vector3 At, float Diameter, Lamp Colour, Vector2 Bar = default);

    /// <summary>A head's lenses and its lamps lit per aspect (a bit per lens).</summary>
    public sealed record Head(Lens[] Lenses, Func<RailAspect, int> Lit);

    public const float MastHeight = 6.0f, LensMain = 0.21f, LensSmall = 0.15f;

    /// <summary>How far a tile's signal is drawn, m (a 6 m mast; its lamps read from a train's cab well before).</summary>
    public const float TileRange = 800f;

    /// <summary>
    /// The head a <c>RSIG</c> record's kind is drawn as (#2087): type L throughout (#2063 names no type N); a block signal is a
    /// main signal with the next one's distant under it, as on Swiss open lines.
    /// </summary>
    public static RailSignalKind HeadOf(Format.RailSignalKind kind) => kind switch
    {
        Format.RailSignalKind.Main => RailSignalKind.MainL,
        Format.RailSignalKind.Distant => RailSignalKind.DistantL,
        _ => RailSignalKind.CombinedL,
    };

    /// <summary>
    /// A tile's signal record as a spot of the tile's furniture: its mast <see cref="Format.RailSignal.Offset"/> m to its side of
    /// the track (left or right of the trains it faces), its lamps looking back at them. Null for a record with no direction.
    /// </summary>
    public static StopBuilder.Spot? SpotOf(Format.RailSignal s)
    {
        var dir = new Vector3(s.DirX, 0f, s.DirZ);
        if (dir.LengthSquared() < 1e-6f) return null;
        dir = dir.Normalized();
        float side = s.Side == Format.PlatformSide.Left ? 1f : -1f;
        var foot = new Vector3(s.X, s.Y, s.Z) + Vector3.Up.Cross(dir) * side * s.Offset;
        return new StopBuilder.Spot(foot, -dir, Format.StopPiece.BusPole, StopBuilder.SpotKind.Signal, Head: HeadOf(s.Kind), Id: s.SignalId);
    }

    /// <summary>What a head shows with no trains known (no rail network here): a main signal stop, a distant one its warning.</summary>
    public static RailAspect AspectAtRest(RailSignalKind head) => head == RailSignalKind.DistantL ? RailAspect.Warning : RailAspect.Stop;

    /// <summary>
    /// A head's aspect from its block (<see cref="World.Rail.RailNetwork.AspectOf"/>: stop while a train holds it): a main or
    /// combined head stop or clear, a distant one its warning or clear; at rest with no network.
    /// </summary>
    public static RailAspect AspectOf(RailSignalKind head, World.Rail.SignalAspect? block) => block switch
    {
        null => AspectAtRest(head),
        World.Rail.SignalAspect.Stop => AspectAtRest(head),
        _ => RailAspect.Clear,
    };

    private static readonly Color RedOn = new(1.0f, 0.08f, 0.04f), GreenOn = new(0.20f, 1.0f, 0.55f),
        OrangeOn = new(1.0f, 0.55f, 0.03f), WhiteOn = new(1f, 0.97f, 0.88f);

    /// <summary>A lamp's colour lit or dark.</summary>
    public static Color Colour(Lamp lamp, bool lit)
    {
        var on = lamp switch { Lamp.Red => RedOn, Lamp.Green => GreenOn, Lamp.Orange => OrangeOn, _ => WhiteOn };
        return lit ? on : new Color(on.R * 0.10f + 0.02f, on.G * 0.10f + 0.02f, on.B * 0.10f + 0.02f);
    }

    // ---- type L main: a 2-by-3 screen ----------------------------------------------------------

    // lamps left column top to bottom: green, orange, green; right: red, green, orange
    private const float MainScreenW = 0.78f, MainScreenH = 1.18f, MainPitch = 0.34f, MainColumn = 0.18f;

    private static Lens[] MainLenses(float y) =>
    [
        new(new(-MainColumn, y + MainPitch, 0), LensMain, Lamp.Green),     // 0 G1
        new(new(-MainColumn, y, 0), LensMain, Lamp.Orange),                // 1 O1
        new(new(-MainColumn, y - MainPitch, 0), LensMain, Lamp.Green),     // 2 G3
        new(new(MainColumn, y + MainPitch, 0), LensMain, Lamp.Red),        // 3 R
        new(new(MainColumn, y, 0), LensMain, Lamp.Green),                  // 4 G2
        new(new(MainColumn, y - MainPitch, 0), LensMain, Lamp.Orange),     // 5 O2
    ];

    private static int MainLit(RailAspect a) => a switch
    {
        RailAspect.Stop => 1 << 3,
        RailAspect.Clear => 1 << 0,
        RailAspect.Speed40 => 1 << 0 | 1 << 1,
        RailAspect.Speed60 => 1 << 0 | 1 << 4,
        RailAspect.Speed90 => 1 << 0 | 1 << 4 | 1 << 2,
        RailAspect.Short40 => 1 << 1 | 1 << 5,
        _ => 0,
    };

    // ---- type L distant: two orange over two green --------------------------------------------

    private const float DistantSide = 0.72f, DistantPitch = 0.30f;

    private static Lens[] DistantLenses(float y) =>
    [
        new(new(-DistantPitch * 0.5f, y + DistantPitch * 0.5f, 0), LensMain, Lamp.Orange),
        new(new(DistantPitch * 0.5f, y + DistantPitch * 0.5f, 0), LensMain, Lamp.Orange),
        new(new(-DistantPitch * 0.5f, y - DistantPitch * 0.5f, 0), LensMain, Lamp.Green),
        new(new(DistantPitch * 0.5f, y - DistantPitch * 0.5f, 0), LensMain, Lamp.Green),
    ];

    private static int DistantLit(RailAspect a) => a switch
    {
        RailAspect.Warning or RailAspect.Stop => 1 | 2,
        RailAspect.Expect40 or RailAspect.Speed40 or RailAspect.Short40 => 1 | 8,
        RailAspect.Dark => 0,
        _ => 4 | 8,
    };

    // ---- type N: one light and the number -----------------------------------------------------

    private const float NRing = 0.9f, NDigitH = 0.34f;

    /// <summary>A seven-segment digit's bars (a, b, c, d, e, f, g), as centres and sizes in a cell of height h.</summary>
    internal static (Vector2 At, Vector2 Size)[] Segments(float h)
    {
        float w = h * 0.55f, t = h * 0.13f, half = h * 0.5f;
        return
        [
            (new(0, half - t * 0.5f), new(w, t)),
            (new(w * 0.5f - t * 0.5f, half * 0.5f), new(t, half)),
            (new(w * 0.5f - t * 0.5f, -half * 0.5f), new(t, half)),
            (new(0, -half + t * 0.5f), new(w, t)),
            (new(-w * 0.5f + t * 0.5f, -half * 0.5f), new(t, half)),
            (new(-w * 0.5f + t * 0.5f, half * 0.5f), new(t, half)),
            (new(0, 0), new(w, t)),
        ];
    }

    /// <summary>The segments lit for each digit 0-9 (bit 0 = a).</summary>
    internal static readonly int[] DigitSegments = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];

    private static Lens[] NLenses(float y)
    {
        var l = new List<Lens>
        {
            new(new(0, y + 0.13f, 0), LensSmall, Lamp.Red),
            new(new(-0.11f, y - 0.07f, 0), LensSmall, Lamp.Orange),
            new(new(0.11f, y - 0.07f, 0), LensSmall, Lamp.Green),
        };
        // the number: one digit's seven bars as lamps
        foreach (var (at, size) in Segments(NDigitH))
            l.Add(new(new(at.X, y - NRing * 0.5f - 0.32f + at.Y, 0), Mathf.Min(size.X, size.Y), Lamp.White, size * 0.9f));
        return l.ToArray();
    }

    private static int NLit(RailAspect a)
    {
        int light = a switch
        {
            RailAspect.Stop => 1,
            RailAspect.Warning => 2,
            RailAspect.Expect40 => 2,
            RailAspect.Dark => 0,
            _ => 4,
        };
        int digit = a switch { RailAspect.Speed40 or RailAspect.Expect40 or RailAspect.Short40 => 4, RailAspect.Speed60 => 6, RailAspect.Speed90 => 9, _ => -1 };
        return digit < 0 ? light : light | DigitSegments[digit] << 3;
    }

    // ---- dwarf -------------------------------------------------------------------------------

    private static Lens[] DwarfLenses() =>
    [
        new(new(-0.12f, 0.30f, 0), 0.10f, Lamp.White),   // bottom left
        new(new(0.12f, 0.30f, 0), 0.10f, Lamp.White),    // bottom right
        new(new(-0.12f, 0.52f, 0), 0.10f, Lamp.White),   // top left
    ];

    private static int DwarfLit(RailAspect a) => a switch
    {
        RailAspect.Stop => 1 | 2,          // horizontal: stop
        RailAspect.Caution => 2 | 4,       // slanting: caution
        RailAspect.Dark => 0,
        _ => 1 | 4,                        // upright: proceed
    };

    // ---- heads, bodies --------------------------------------------------------------------------

    /// <summary>The heights of the main and distant heads on their mast (lamp centres over the rail top).</summary>
    public const float MainY = 5.0f, DistantUnderY = 3.55f, DistantAloneY = 4.4f, NY = 4.9f;

    public static Head HeadOf(RailSignalKind kind) => Heads[(int)kind];

    private static readonly Head[] Heads =
    [
        new(MainLenses(MainY), MainLit),
        new(DistantLenses(DistantAloneY), DistantLit),
        new([.. MainLenses(MainY), .. DistantLenses(DistantUnderY)], a => MainLit(a) | DistantLit(Next(a)) << 6),
        new(NLenses(NY), NLit),
        new(DwarfLenses(), DwarfLit),
    ];

    /// <summary>The distant aspect a combined L head shows under its main one in the viewer: the next signal's.</summary>
    private static RailAspect Next(RailAspect main) => main switch
    {
        RailAspect.Stop => RailAspect.Dark,          // a main signal at stop darkens the distant under it
        RailAspect.Speed40 or RailAspect.Short40 => RailAspect.Expect40,
        _ => RailAspect.Clear,
    };

    private static readonly ArrayMesh?[] Bodies = new ArrayMesh?[5];

    /// <summary>A head's screen, visors, mast and ladder: one mesh per kind, built once.</summary>
    public static ArrayMesh Body(RailSignalKind kind)
    {
        lock (Bodies) return Bodies[(int)kind] ??= BodyParts(kind).Build();
    }

    public static RailParts BodyParts(RailSignalKind kind)
    {
        var p = new RailParts();
        var black = RailGeometry.Black;
        var white = RailGeometry.White;
        float top = RailGeometry.RailTop;
        switch (kind)
        {
            case RailSignalKind.MainL:
                Mast(p, MainY + MainScreenH * 0.5f + 0.1f);
                Screen(p, new Vector3(0, top + MainY, 0), MainScreenW, MainScreenH);
                break;
            case RailSignalKind.DistantL:
                Mast(p, DistantAloneY + DistantSide * 0.5f + 0.1f);
                Screen(p, new Vector3(0, top + DistantAloneY, 0), DistantSide, DistantSide);
                break;
            case RailSignalKind.CombinedL:
                Mast(p, MainY + MainScreenH * 0.5f + 0.1f);
                Screen(p, new Vector3(0, top + MainY, 0), MainScreenW, MainScreenH);
                Screen(p, new Vector3(0, top + DistantUnderY, 0), DistantSide, DistantSide);
                break;
            case RailSignalKind.CombinedN:
            {
                Mast(p, NY + NRing * 0.5f + 0.1f);
                var c = new Vector3(0, top + NY, 0.06f);
                p.Box(c + new Vector3(0, -0.25f, -0.06f), new Vector3(NRing + 0.04f, NRing + 0.55f, 0.08f), black);   // the plate
                p.Prism(c, Vector3.Back, NRing, 0.02f, white, 24);           // the white ring
                p.Prism(c + new Vector3(0, 0, 0.012f), Vector3.Back, NRing - 0.14f, 0.02f, black, 24);
                foreach (var l in NLenses(NY))
                    if (l.Colour != Lamp.White) Hood(p, new Vector3(l.At.X, top + l.At.Y, 0.12f), l.Diameter);
                break;
            }
            case RailSignalKind.Dwarf:
                p.Box(new Vector3(0, top + 0.12f, -0.05f), new Vector3(0.22f, 0.24f, 0.22f), RailGeometry.ConcreteDark);
                p.Box(new Vector3(0, top + 0.42f, -0.03f), new Vector3(0.46f, 0.42f, 0.14f), black);
                p.Box(new Vector3(0, top + 0.42f, -0.10f), new Vector3(0.50f, 0.46f, 0.02f), white);   // the rim behind
                foreach (var l in DwarfLenses())
                    Hood(p, new Vector3(l.At.X, top + l.At.Y, 0.07f), l.Diameter);
                break;
        }
        return p;

        void Screen(RailParts parts, Vector3 c, float w, float h)
        {
            parts.Box(c + new Vector3(0, 0, -0.02f), new Vector3(w + 0.06f, h + 0.06f, 0.03f), white);   // the rim
            parts.Box(c, new Vector3(w, h, 0.05f), black);
            parts.Box(c + new Vector3(0, 0, -0.18f), new Vector3(0.30f, h * 0.7f, 0.3f), RailGeometry.SteelDark);   // the lamp case
            // a visor over each lamp
            foreach (var l in HeadLensesNear(kind, c.Y - top, h))
                Hood(parts, new Vector3(l.At.X, top + l.At.Y, 0.04f), l.Diameter);
        }
    }

    /// <summary>A visor over a lens at <paramref name="lens"/>: a hood over its top half and its sides, open below and in front.</summary>
    private static void Hood(RailParts p, Vector3 lens, float d)
    {
        float depth = d * 0.7f, t = 0.015f;
        var c = lens + new Vector3(0, 0, depth * 0.5f);
        p.Box(c + new Vector3(0, d * 0.5f + t, 0), new Vector3(d + 0.04f, t, depth), RailGeometry.Black);
        foreach (float sx in (ReadOnlySpan<float>)[-1f, 1f])
            p.Box(c + new Vector3(sx * (d * 0.5f + 0.02f), d * 0.2f, 0), new Vector3(t, d * 0.65f, depth), RailGeometry.Black);
    }

    private static IEnumerable<Lens> HeadLensesNear(RailSignalKind kind, float y, float h)
    {
        foreach (var l in Heads[(int)kind].Lenses)
            if (Mathf.Abs(l.At.Y - y) <= h * 0.5f) yield return l;
    }

    /// <summary>A tubular mast up to <paramref name="height"/> over the rail top, a ladder on its back and a platform under the head.</summary>
    private static void Mast(RailParts p, float height)
    {
        float top = RailGeometry.RailTop;
        p.Box(new Vector3(0, -0.2f, 0), new Vector3(0.6f, 0.5f, 0.6f), RailGeometry.ConcreteDark);   // the footing
        p.Post(new Vector3(0, 0.05f, -0.08f), top + height, 0.16f, RailGeometry.Mast);
        // the ladder: two rails and rungs, on the back of the mast
        float ladderTop = top + height - 1.4f;
        foreach (float x in (ReadOnlySpan<float>)[-0.2f, 0.2f])
            p.Box(new Vector3(x, 1.0f + (ladderTop - 1.0f) * 0.5f, -0.32f), new Vector3(0.03f, ladderTop - 1.0f, 0.03f), RailGeometry.Mast);
        for (float y = 1.2f; y < ladderTop; y += 0.3f)
            p.Box(new Vector3(0, y, -0.32f), new Vector3(0.4f, 0.025f, 0.025f), RailGeometry.Mast);
        // a small platform with a guard where the ladder ends
        p.Box(new Vector3(0, ladderTop, -0.28f), new Vector3(0.9f, 0.04f, 0.6f), RailGeometry.SteelDark);
        p.Box(new Vector3(0, ladderTop + 0.55f, -0.58f), new Vector3(0.9f, 0.03f, 0.03f), RailGeometry.Mast);
        foreach (float x in (ReadOnlySpan<float>)[-0.45f, 0.45f])
            p.Box(new Vector3(x, ladderTop + 0.28f, -0.58f), new Vector3(0.03f, 0.56f, 0.03f), RailGeometry.Mast);
        // a small white identification plate (the signal's name) at eye height
        p.Box(new Vector3(0, 2.4f, 0.0f), new Vector3(0.26f, 0.18f, 0.02f), RailGeometry.White);
        p.Box(new Vector3(0, 2.4f, 0.012f), new Vector3(0.16f, 0.06f, 0.004f), RailGeometry.Black);
    }

    // ---- lens meshes and material ---------------------------------------------------------------

    private static ArrayMesh? _lens, _square;
    private static StandardMaterial3D? _lensMaterial;

    /// <summary>A lens: a flat disc facing +z, 1 m across (instances scale it).</summary>
    public static ArrayMesh LensMesh
    {
        get
        {
            if (_lens != null) return _lens;
            var p = new RailParts();
            p.Prism(Vector3.Zero, Vector3.Back, 1f, 0.05f, Colors.White, 14);
            return _lens = p.Build();
        }
    }

    /// <summary>A square lamp facing +z, 1 m across: a type N number's bar.</summary>
    public static ArrayMesh SquareMesh
    {
        get
        {
            if (_square != null) return _square;
            var p = new RailParts();
            p.Box(Vector3.Zero, new Vector3(1f, 1f, 0.05f), Colors.White);
            return _square = p.Build();
        }
    }

    /// <summary>The lenses' shared material: unshaded, coloured by the instance (lit or dark).</summary>
    public static StandardMaterial3D LensMaterial => _lensMaterial ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
    };
}

/// <summary>
/// One signal as a node (#2087): its body mesh and its lenses as instances of two <see cref="MultiMesh"/>es, coloured by
/// <see cref="SetAspect"/>. Changing the aspect recolours the instances only when it changes; nothing is rebuilt.
/// In a tile the lenses of all its signals share one MultiMesh the same way (the wiring of <c>RSIG</c>).
/// </summary>
public partial class RailSignal : Node3D
{
    public RailSignalKind Kind { get; private set; }
    public RailAspect Aspect { get; private set; } = RailAspect.Dark;
    private bool _shown;
    private MultiMesh? _round, _square;
    private readonly List<(MultiMesh Mesh, int Index, int Lens)> _slots = new();

    /// <summary>A signal showing <paramref name="aspect"/>; <paramref name="range"/>: drawn to that far, m (0: always, the viewer's).</summary>
    public static RailSignal Create(RailSignalKind kind, RailAspect aspect, float range = 0f)
    {
        var s = new RailSignal { Name = kind.ToString(), Kind = kind, _range = range };
        s.AddChild(Ranged(new MeshInstance3D { Name = "Body", Mesh = RailSignals.Body(kind), MaterialOverride = StopFurniture.BodyMaterial }, range));
        var head = RailSignals.HeadOf(kind);
        int rounds = 0, squares = 0;
        foreach (var l in head.Lenses) if (IsSquare(kind, l)) squares++; else rounds++;
        s._round = Lenses(s, "Lenses", RailSignals.LensMesh, rounds);
        if (squares > 0) s._square = Lenses(s, "Number", RailSignals.SquareMesh, squares);
        int ri = 0, si = 0;
        float top = RailGeometry.RailTop;
        for (int i = 0; i < head.Lenses.Length; i++)
        {
            var l = head.Lenses[i];
            bool sq = IsSquare(kind, l);
            var mm = sq ? s._square! : s._round!;
            int index = sq ? si++ : ri++;
            float z = kind == RailSignalKind.CombinedN ? 0.12f : kind == RailSignalKind.Dwarf ? 0.07f : 0.04f;
            var scale = l.Bar != Vector2.Zero ? new Vector3(l.Bar.X, l.Bar.Y, 1f) : new Vector3(l.Diameter, l.Diameter, 1f);
            mm.SetInstanceTransform(index, new Transform3D(Basis.Identity.Scaled(scale), new Vector3(l.At.X, top + l.At.Y, z)));
            s._slots.Add((mm, index, i));
        }
        s.SetAspect(aspect);
        return s;
    }

    private static bool IsSquare(RailSignalKind kind, RailSignals.Lens l) => kind == RailSignalKind.CombinedN && l.Colour == RailSignals.Lamp.White;

    private float _range;

    /// <summary>The signals in the tree now (checks: <c>--switchshots</c> pictures the nearest).</summary>
    public static readonly HashSet<RailSignal> Live = new();
    public override void _EnterTree() => Live.Add(this);
    public override void _ExitTree() => Live.Remove(this);

    private static T Ranged<T>(T node, float range) where T : GeometryInstance3D
    {
        if (range <= 0f) return node;
        node.VisibilityRangeEnd = range;
        return Styles.ZoomRanges.Track(node);
    }

    private static MultiMesh Lenses(RailSignal parent, string name, Mesh mesh, int count)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = count };
        parent.AddChild(Ranged(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = RailSignals.LensMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off }, parent._range));
        return mm;
    }

    /// <summary>Shows <paramref name="aspect"/>: recolours the lenses if it differs from the one shown.</summary>
    public void SetAspect(RailAspect aspect)
    {
        if (_shown && aspect == Aspect) return;
        _shown = true;
        Aspect = aspect;
        var head = RailSignals.HeadOf(Kind);
        int lit = head.Lit(aspect);
        foreach (var (mm, index, lens) in _slots)
            mm.SetInstanceColor(index, RailSignals.Colour(head.Lenses[lens].Colour, (lit >> lens & 1) != 0).SrgbToLinear());
    }
}

/// <summary>
/// A tile's signals' lamps (#2087): four times a second each signal's head is set from its block's aspect on this client's rail
/// network (<see cref="World.Rail.RailNetwork.Current"/>; the AI trains' occupancy, per client until #2062); a lens is recoloured
/// only when its aspect changes (<see cref="RailSignal.SetAspect"/>). At rest with no network.
/// </summary>
public partial class RailSignalLamps : Node
{
    private readonly List<(RailSignal Signal, ulong Id)> _signals = new();
    private double _next;
    private const double Every = 0.25;

    public RailSignalLamps() => Name = "SignalLamps";

    public void Add(RailSignal signal, ulong id) => _signals.Add((signal, id));

    public override void _Process(double delta)
    {
        if ((_next -= delta) > 0) return;
        _next = Every;
        var network = World.Rail.RailNetwork.Current;
        foreach (var (signal, id) in _signals)
            signal.SetAspect(RailSignals.AspectOf(signal.Kind, network?.AspectOf(id)));
    }
}
