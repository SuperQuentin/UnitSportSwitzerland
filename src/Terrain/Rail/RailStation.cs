using Godot;

namespace UnitSport.Terrain.Rail;

/// <summary>
/// Platforms and their furniture, buffer stops (#2087). Frame of a platform: it runs along +z from z 0 to its length, its
/// track edge on x 0, the platform towards +x, the track's centre at x −<see cref="EdgeOffset"/>; heights over the
/// track's line (y 0; rail heads at <see cref="RailGeometry.RailTop"/>). Proportions: P55 (55 cm over the rail top,
/// standard gauge) or P35 (metre gauge), the edge 1.69 m from the track's centre (BAV), the white safety line 80 cm back
/// from the edge (SBB), ramps of 1:12 at both ends, canopies 3.3 m clear. Notes: <c>docs/notes/terrain/rail-furniture.md</c>.
/// </summary>
public static class RailStation
{
    public const float EdgeOffset = 1.69f, EdgeOffsetMetre = 1.35f, LineBack = 0.80f, LineWidth = 0.10f;

    public static float Height(bool metre) => metre ? 0.35f : 0.55f;

    /// <summary>The platform's top over the track's line.</summary>
    public static float Top(bool metre) => RailGeometry.RailTop + Height(metre);

    /// <summary>
    /// A side platform: <paramref name="length"/> m long, <paramref name="width"/> m wide, the coping and the white line
    /// along its edge, a ramp at each end (<paramref name="ramps"/>). Its collision is its slab and ramps (the wiring
    /// takes <see cref="Bounds"/>' boxes).
    /// </summary>
    public static RailParts Platform(float length, float width, bool metre = false, bool ramps = true)
    {
        var p = new RailParts();
        float top = Top(metre);
        float ramp = ramps ? Height(metre) * 12f : 0f;
        float z0 = ramp, z1 = length - ramp;
        float bottom = -0.25f;
        // the slab and its front wall down into the ballast
        p.Box(new Vector3(width * 0.5f, (top + bottom) * 0.5f, (z0 + z1) * 0.5f), new Vector3(width, top - bottom, z1 - z0), RailGeometry.Concrete);
        // the coping (a lighter edge stone) and the white safety line
        p.Box(new Vector3(0.2f, top + 0.006f, (z0 + z1) * 0.5f), new Vector3(0.4f, 0.012f, z1 - z0), RailGeometry.White.Darkened(0.12f));
        p.Box(new Vector3(LineBack + LineWidth * 0.5f, top + 0.008f, (z0 + z1) * 0.5f), new Vector3(LineWidth, 0.012f, z1 - z0), RailGeometry.White);
        // the tactile guide line along the middle (white ribbed strip)
        p.Box(new Vector3(width * 0.55f, top + 0.008f, (z0 + z1) * 0.5f), new Vector3(0.3f, 0.012f, z1 - z0), RailGeometry.White.Darkened(0.05f));
        // the asphalt behind the coping
        p.Box(new Vector3((width + 0.4f) * 0.5f, top + 0.003f, (z0 + z1) * 0.5f), new Vector3(width - 0.4f, 0.006f, z1 - z0), RailGeometry.Asphalt.Lightened(0.15f));
        if (ramps)
            foreach (float end in (ReadOnlySpan<float>)[0f, 1f])
            {
                // a ramp down to the ground: a wedge of tilted slab
                float h = Height(metre);
                float pitch = Mathf.Atan2(h, ramp);
                float mid = end == 0 ? ramp * 0.5f : length - ramp * 0.5f;
                var c = new Vector3(width * 0.5f, RailGeometry.RailTop + h * 0.5f - 0.1f, mid);
                var turn = new Basis(Vector3.Right, end == 0 ? pitch : -pitch);
                p.Add(new RailPart(c, new Vector3(width, 0.2f, Mathf.Sqrt(ramp * ramp + h * h)), RailGeometry.Concrete, turn));
                p.Box(new Vector3(width * 0.5f, (RailGeometry.RailTop + bottom) * 0.5f - 0.02f, mid), new Vector3(width, RailGeometry.RailTop - bottom, ramp), RailGeometry.ConcreteDark);
            }
        return p;
    }

    /// <summary>
    /// A canopy over a platform from <paramref name="z0"/> to <paramref name="z1"/>: a row of columns down the platform's
    /// middle and a roof cantilevered both ways, its track edge 0.4 m back from the platform's edge.
    /// </summary>
    public static RailParts Canopy(float width, float z0, float z1, bool metre = false)
    {
        var p = new RailParts();
        float top = Top(metre);
        float clear = 3.3f;
        float cx = width * 0.5f;
        for (float z = z0 + 2f; z <= z1 - 2f + 0.01f; z += 10f)
        {
            p.Post(new Vector3(cx, top, z), clear, 0.22f, RailGeometry.SteelDark, 10);
            p.Beam(new Vector3(0.4f, top + clear + 0.05f, z), new Vector3(width - 0.2f, top + clear + 0.05f, z), 0.16f, 0.30f, RailGeometry.SteelDark);
        }
        // the roof: a slab, its edge fascia, a light strip under it
        p.Box(new Vector3(cx + 0.1f, top + clear + 0.32f, (z0 + z1) * 0.5f), new Vector3(width - 0.2f, 0.24f, z1 - z0), RailGeometry.Mast.Darkened(0.25f));
        p.Box(new Vector3(0.42f, top + clear + 0.25f, (z0 + z1) * 0.5f), new Vector3(0.06f, 0.42f, z1 - z0), RailGeometry.Mast);
        p.Box(new Vector3(cx, top + clear + 0.19f, (z0 + z1) * 0.5f), new Vector3(0.12f, 0.03f, z1 - z0 - 1f), RailGeometry.White);
        return p;
    }

    /// <summary>
    /// The SBB station name board: SBB blue with a white edge, the name's letters as white bars on both faces, hung from
    /// two posts (or the canopy) with its lower edge at 2.5 m. Its centre at <paramref name="at"/> (platform level), facing ±x.
    /// </summary>
    public static RailParts NameBoard(Vector3 at, int letters = 7, bool posts = true)
    {
        var p = new RailParts();
        float w = 0.32f * letters + 0.5f, h = 0.48f;
        var c = at + new Vector3(0, 2.5f + h * 0.5f, 0);
        if (posts)
            foreach (float z in (ReadOnlySpan<float>)[-w * 0.38f, w * 0.38f])
                p.Post(at + new Vector3(0, 0, z), 2.5f + h, 0.07f, RailGeometry.Mast, 8);
        p.Box(c, new Vector3(0.05f, h + 0.05f, w + 0.05f), RailGeometry.White);
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            p.Box(c + new Vector3(side * 0.027f, 0, 0), new Vector3(0.006f, h - 0.04f, w - 0.04f), RailGeometry.SbbBlue);
            // the letters: bars of a word, a cap height of 0.24 m
            float start = -w * 0.5f + 0.25f;
            for (int i = 0; i < letters; i++)
            {
                float lz = start + i * 0.32f + 0.12f;
                float lh = i == 0 ? 0.26f : 0.19f;
                p.Box(c + new Vector3(side * 0.032f, (lh - 0.26f) * 0.5f, -lz * side), new Vector3(0.004f, lh, 0.2f), RailGeometry.White);
            }
        }
        return p;
    }

    /// <summary>A platform's number board (its track number, white on blue), on a post at the platform's end.</summary>
    public static RailParts TrackBoard(Vector3 at, int number)
    {
        var p = new RailParts();
        p.Post(at, 2.9f, 0.07f, RailGeometry.Mast, 8);
        var c = at + new Vector3(0, 2.7f, 0);
        p.Box(c, new Vector3(0.05f, 0.5f, 0.5f), RailGeometry.White);
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            p.Box(c + new Vector3(side * 0.027f, 0, 0), new Vector3(0.006f, 0.46f, 0.46f), RailGeometry.SbbBlue);
            RailTrackside.Number(p, c + new Vector3(side * 0.032f, 0, 0), new Vector3(side, 0, 0), number, 0.3f, RailGeometry.White);
        }
        return p;
    }

    // ---- the buffer stop ------------------------------------------------------------------------

    /// <summary>
    /// A buffer stop (Prellbock) at the end of a track running +z, its beam at z 0: two bent rails up from the track to the
    /// beam on each side, the beam with two timber blocks at buffer height (1.06 m over the rail, standard gauge; a metre
    /// gauge's central coupler at 0.6 m), red and white bars, a red lamp on top.
    /// </summary>
    /// <param name="trackRails">False in a tile: the track's rails are its own.</param>
    public static RailParts BufferStop(bool metre = false, bool trackRails = true)
    {
        var p = new RailParts();
        float g = RailGeometry.Gauge(metre);
        float top = RailGeometry.RailTop;
        float y = top + (metre ? 0.6f : 1.06f);
        float beamW = metre ? 1.8f : 2.4f;
        // the rails it stands on, a few metres
        foreach (float x in (ReadOnlySpan<float>)[-g * 0.5f, g * 0.5f])
        {
            if (trackRails) p.Rail(RailGeometry.Line(new Vector3(x, top, -8f), new Vector3(x, top, 0.6f), 4f), RailGeometry.Steel);
            // the frame: a rail sloping up from the track to the beam, and a strut back down
            p.Beam(new Vector3(x, top - 0.1f, 1.6f), new Vector3(x, y + 0.15f, 0.25f), 0.08f, 0.14f, RailGeometry.Rust);
            p.Beam(new Vector3(x, y - 0.1f, 0.2f), new Vector3(x, top - 0.08f, -0.6f), 0.08f, 0.12f, RailGeometry.Rust);
        }
        // the beam, painted in red and white bars, and its two timber blocks (or one in the middle)
        int bars = 6;
        for (int i = 0; i < bars; i++)
        {
            float x = -beamW * 0.5f + beamW * (i + 0.5f) / bars;
            p.Box(new Vector3(x, y, 0.1f), new Vector3(beamW / bars, 0.32f, 0.3f), i % 2 == 0 ? RailGeometry.Red : RailGeometry.White);
        }
        foreach (float x in metre ? (ReadOnlySpan<float>)[0f] : (ReadOnlySpan<float>)[-0.88f, 0.88f])
            p.Box(new Vector3(x, y, -0.12f), new Vector3(0.38f, 0.30f, 0.16f), new Color(0.40f, 0.27f, 0.16f));
        // the lamp: a red disc facing the track on a small post
        p.Box(new Vector3(0, y + 0.25f, 0.15f), new Vector3(0.05f, 0.18f, 0.05f), RailGeometry.Black);
        p.Box(new Vector3(0, y + 0.44f, 0.15f), new Vector3(0.24f, 0.24f, 0.12f), RailGeometry.Black);
        p.Prism(new Vector3(0, y + 0.44f, 0.08f), Vector3.Forward, 0.15f, 0.03f, new Color(0.95f, 0.10f, 0.08f), 12);
        // a sand or gravel bed behind it
        p.Box(new Vector3(0, top - 0.12f, 2.2f), new Vector3(beamW + 0.6f, 0.3f, 3.2f), RailGeometry.Ballast.Darkened(0.1f));
        return p;
    }
}

/// <summary>
/// The SBB station clock (#2087) after Hans Hilfiker's: a white face in a grey case, black bars for hours and minutes,
/// black hands, the red second hand with its disc. The second hand sweeps round in 58.5 s and waits at the top for the
/// minute hand to jump; both faces. The hands are nodes turned each frame from the sky's clock
/// (<see cref="World.WorldClock.CurrentHour"/>, which every clock shown in the game reads); no mesh is rebuilt.
/// </summary>
public partial class RailClock : Node3D
{
    public const float Diameter = 0.8f;
    /// <summary>How far a tile's clock is drawn and turned, m (an 80 cm face: a few pixels past it).</summary>
    public const float TileRange = 250f;

    private Node3D[] _hour = [], _minute = [], _second = [];
    /// <summary>The clocks in the tree now (checks: <c>--switchshots</c> pictures the nearest).</summary>
    public static readonly HashSet<RailClock> Live = new();
    public override void _EnterTree() => Live.Add(this);
    public override void _ExitTree() => Live.Remove(this);

    /// <summary>Squared distance from the camera past which the hands stand still (0: always turned).</summary>
    private float _turnWithin2;

    /// <summary>
    /// The clock's meshes, built once and shared by every clock (#2087: a station's clocks are a tile's furniture, built at
    /// each tile commit): its body by stem, its hands by face.
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<(int Part, float Arg), ArrayMesh> Meshes = new();

    private static MeshInstance3D Shared(string name, int part, float arg, System.Func<RailParts> build, float range)
    {
        if (!Meshes.TryGetValue((part, arg), out var mesh)) Meshes[(part, arg)] = mesh = build().Build();
        var node = new MeshInstance3D { Name = name, Mesh = mesh, MaterialOverride = StopFurniture.BodyMaterial };
        if (range > 0f)
        {
            node.VisibilityRangeEnd = range;
            Styles.ZoomRanges.Track(node);
        }
        return node;
    }

    /// <summary>
    /// A clock, its centre at the node, faces ±x, hung from a stem up to <paramref name="stem"/> m over its centre (0: none).
    /// <paramref name="range"/>: drawn and turned to that far from the camera, m (0: always, the viewer's).
    /// </summary>
    public static RailClock Create(float stem = 0.9f, float range = 0f)
    {
        var c = new RailClock { Name = "Clock", _turnWithin2 = range * range };
        c.AddChild(Shared("Body", 0, stem, () => Body(stem), range));
        var hours = new List<Node3D>(); var minutes = new List<Node3D>(); var seconds = new List<Node3D>();
        float r = Diameter * 0.5f;
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            hours.Add(Hand(c, Shared("Mesh", 1, side, () => HandParts(side, 0.118f, r * 0.62f, 0.045f, -0.08f), range)));
            minutes.Add(Hand(c, Shared("Mesh", 2, side, () => HandParts(side, 0.122f, r * 0.88f, 0.036f, -0.08f), range)));
            seconds.Add(Hand(c, Shared("Mesh", 3, side, () => SecondParts(side), range), "Second"));
        }
        c._hour = hours.ToArray(); c._minute = minutes.ToArray(); c._second = seconds.ToArray();
        return c;
    }

    private static RailParts Body(float stem)
    {
        var body = new RailParts();
        float r = Diameter * 0.5f;
        if (stem > r) body.Box(new Vector3(0, (r + stem) * 0.5f, 0), new Vector3(0.05f, stem - r, 0.05f), RailGeometry.Mast);
        body.Prism(Vector3.Zero, Vector3.Right, Diameter + 0.06f, 0.22f, RailGeometry.Mast, 32);
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            body.Prism(new Vector3(side * 0.112f, 0, 0), Vector3.Right, Diameter, 0.004f, RailGeometry.White, 32);
            for (int i = 0; i < 60; i++)
            {
                float a = Mathf.Tau * i / 60f;
                bool hour = i % 5 == 0;
                float len = hour ? 0.10f : 0.03f, wid = hour ? 0.028f : 0.010f;
                float rad = r * 0.92f - len * 0.5f;
                var at = new Vector3(side * 0.116f, Mathf.Cos(a) * rad, -Mathf.Sin(a) * rad * side);
                body.Add(new RailPart(at, new Vector3(0.004f, len, wid), RailGeometry.Black, new Basis(Vector3.Right, -a * side)));
            }
        }
        return body;
    }

    private static Node3D Hand(Node3D clock, MeshInstance3D mesh, string name = "Hand")
    {
        var pivot = new Node3D { Name = name };
        pivot.AddChild(mesh);
        clock.AddChild(pivot);
        return pivot;
    }

    private static RailParts HandParts(float side, float x, float length, float width, float tail)
    {
        var p = new RailParts();
        p.Box(new Vector3(side * x, (length + tail) * 0.5f, 0), new Vector3(0.006f, length - tail, width), RailGeometry.Black);
        return p;
    }

    private static RailParts SecondParts(float side)
    {
        var p = new RailParts();
        float r = Diameter * 0.5f;
        var red = RailGeometry.SbbRed;
        p.Box(new Vector3(side * 0.128f, (r * 0.62f - 0.10f) * 0.5f, 0), new Vector3(0.005f, r * 0.62f + 0.10f, 0.012f), red);
        p.Prism(new Vector3(side * 0.128f, r * 0.62f, 0), Vector3.Right, 0.085f, 0.005f, red, 16);
        p.Prism(new Vector3(side * 0.13f, 0, 0), Vector3.Right, 0.03f, 0.006f, red, 10);
        return p;
    }

    /// <summary>Hour of day in [0, 24): the sky's (<see cref="World.WorldClock.CurrentHour"/>; noon in the model viewer, which has no sky).</summary>
    private static double HourNow() => World.WorldClock.CurrentHour;

    public override void _Process(double delta)
    {
        // a tile's clocks (#2087) stand in every loaded station: only a drawn one turns its hands
        if (!IsVisibleInTree()) return;
        if (_turnWithin2 > 0f && GetViewport()?.GetCamera3D() is { } eye && eye.GlobalPosition.DistanceSquaredTo(GlobalPosition) > _turnWithin2) return;
        double hour = HourNow();
        double secondsOfDay = hour * 3600.0;
        int minuteOfDay = (int)(secondsOfDay / 60.0);
        double second = secondsOfDay - minuteOfDay * 60.0;
        float sweep = (float)Math.Min(1.0, second / 58.5);           // the second hand waits at the top for the minute
        float minute = (minuteOfDay % 60) / 60f;
        float hourTurn = (minuteOfDay % 720) / 720f;
        for (int i = 0; i < _hour.Length; i++)
        {
            float side = i == 0 ? 1f : -1f;                            // the far face turns the other way round x
            _hour[i].Rotation = new Vector3(-Mathf.Tau * hourTurn * side, 0, 0);
            _minute[i].Rotation = new Vector3(-Mathf.Tau * minute * side, 0, 0);
            _second[i].Rotation = new Vector3(-Mathf.Tau * sweep * side, 0, 0);
        }
    }
}
