using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// The debug menu's rail tracks (#2063, <c>--debugview tracks</c>, <c>/debug tracks</c>): the trains' rail graph round the camera
/// seen from anywhere (no depth test). Each track a ribbon of its own colour (hashed from its ends, so neighbours differ and a
/// track keeps its colour), chevrons every 25 m along its direction of running (white; none on a track run both ways), and
/// where its data came from as its edges: a generated track (no source drew it) magenta, a double-track axis still drawn as two
/// tracks (an old tile, or no partner to tell) red, a track from the network stage's records plain.
///
/// <para>
/// Built once into one <see cref="ArrayMesh"/> when switched on, when the graph is rebuilt, when the camera has moved 300 m and
/// on an origin shift, from the edges already in world space: nothing is made per frame.
/// </para>
/// </summary>
public partial class RailDebug : Node3D, IOriginShiftAware
{
    private const float Radius = 1200f, MoveToRebuild = 300f, Lift = 0.5f, HalfWidth = 0.6f, ChevronStep = 25f;
    private const double PollSeconds = 0.5;

    /// <summary>The menu switch's tooltip.</summary>
    public const string Tooltip =
        "The trains' rail tracks within 1.2 km, seen through everything (#2063): each track its own colour, white\n"
        + "chevrons the way it is run (left-hand double track; none where it is run both ways), magenta a generated\n"
        + "track (no source drew it), red a double-track axis still drawn as two tracks (an old tile).";

    public static readonly Color Generated = new(0.95f, 0.2f, 0.85f), Doubled = new(0.95f, 0.15f, 0.1f), Chevron = new(1f, 1f, 1f);
    /// <summary><c>railsource</c> (phase 3): a track OSM's attributes reached (green), TLM alone (slate blue).</summary>
    public static readonly Color FromOsm = new(0.25f, 0.85f, 0.35f, 0.85f), TlmOnly = new(0.35f, 0.45f, 0.75f, 0.85f);

    /// <summary>The <c>railsource</c> switch's tooltip.</summary>
    public const string SourceTooltip =
        "The rail tracks within 1.2 km by where their attributes came from (#2063): green where the OSM rail overlay matched\n"
        + "(role, track number, speed), slate blue swissTLM3D alone, magenta generated (no source drew the track), red still doubled.";

    private readonly MeshInstance3D _mesh = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private bool _on, _source, _points, _platforms, _dirty;
    private readonly List<Label3D> _labels = new();
    private const int MaxLabels = 40;
    public static readonly Color Diverging = new(1f, 0.55f, 0.1f, 0.95f), Toe = new(1f, 1f, 1f), Frog = new(1f, 0.9f, 0.15f), Crossing = new(0.9f, 0.2f, 0.9f);

    /// <summary>The <c>switches</c> switch's tooltip.</summary>
    public const string PointsTooltip =
        "The rail switches within 1.2 km (#2063): the diverging route's first 20 m orange, the toe a white bar across the trunk,\n"
        + "the frog a yellow one, crossings and slips a magenta cross; a label with the diverging radius, speed, hand and OSM's ref.";
    /// <summary><c>platforms</c> (phase 5): OSM outlines cyan (an island green), generated ones orange, edges yellow.</summary>
    public static readonly Color OsmPlatform = new(0.2f, 0.85f, 0.95f, 0.95f), IslandPlatform = new(0.3f, 0.95f, 0.35f, 0.95f),
        GeneratedPlatform = new(1f, 0.55f, 0.15f, 0.95f), Edge = new(1f, 0.92f, 0.1f, 0.95f);

    /// <summary>The <c>platforms</c> switch's tooltip.</summary>
    public const string PlatformsTooltip =
        "The railway platforms within 1.2 km (#2063): OSM outlines cyan (an island green), generated ones orange, each edge\n"
        + "along its track yellow; a label with the station's name, the platform's ref and its edges' track numbers.";
    private LaneGraph? _builtFrom;
    private Vector3 _builtAt;
    private double _poll;

    private static readonly StandardMaterial3D Material = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
        VertexColorIsSrgb = true,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        NoDepthTest = true,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        RenderPriority = 2,
    };

    /// <summary>The <c>tracks</c> view: a colour per track, chevrons for its direction of running.</summary>
    public bool On
    {
        get => _on;
        set { _on = value; Changed(); }
    }

    /// <summary>The <c>railsource</c> view (phase 3): coloured by where the track's attributes came from.</summary>
    public bool Source
    {
        get => _source;
        set { _source = value; Changed(); }
    }

    private bool Any => _on || _source || _points || _platforms || _blocks;

    /// <summary>The <c>platforms</c> view (phase 5): platform outlines, their edges and a label each.</summary>
    public bool Platforms
    {
        get => _platforms;
        set { _platforms = value; Changed(); }
    }

    /// <summary>The <c>switches</c> view (phase 4): each switch's diverging route, toe, frog and a label.</summary>
    public bool Points
    {
        get => _points;
        set { _points = value; Changed(); }
    }

    private void Changed()
    {
        _mesh.Visible = Any;
        _dirty = Any;
        if (!Any) _mesh.Mesh = null;
        if (!_points && !_platforms && !_blocks) ClearLabels();
    }

    private void ClearLabels()
    {
        foreach (var l in _labels) l.QueueFree();
        _labels.Clear();
    }

    public override void _Ready()
    {
        AddChild(_mesh);
        _mesh.MaterialOverride = Material;
        _mesh.Visible = Any;   // --debugview may have switched it on before it entered the tree
    }

    public void OnOriginShifted(OriginShift shift) => _dirty = Any;

    public override void _Process(double delta)
    {
        if (!Any) return;
        _poll -= delta;
        if (_poll > 0 && !_dirty) return;
        _poll = PollSeconds;
        var rails = Traffic.Current?.Rails;
        var camera = GetViewport().GetCamera3D();
        if (rails is null || camera is null) return;
        var at = camera.GlobalPosition;
        if (!_dirty && !AspectsChanged && ReferenceEquals(rails, _builtFrom) && Flat(at - _builtAt) < MoveToRebuild) return;
        Build(rails, at);
        _dirty = false;
    }

    private void Build(LaneGraph rails, Vector3 at)
    {
        _builtFrom = rails;
        _builtAt = at;
        var v = new List<Vector3>();
        var c = new List<Color>();
        ClearLabels();
        if (_points) Switches(rails, at, v, c);
        if (_platforms) PlatformView(rails, at, v, c);
        if (_blocks) BlockView(rails, at, v, c);
        foreach (var e in rails.Edges)
        {
            if (!_on && !_source) break;
            if (e.Points.Length < 2 || !e.Points.Any(p => Flat(p - at) < Radius)) continue;
            bool doubled = (e.Flags & RoadFlags.DoubleTrack) != 0;
            bool generated = e.Rail is { } r && r.Has(RailFlags.Generated);
            bool osm = e.Rail is { } o && o.Has(RailFlags.Osm);
            var colour = generated ? Generated : doubled ? Doubled : !_on ? (osm ? FromOsm : TlmOnly) : TrackColour(e.KeyStart, e.KeyEnd);
            float half = doubled ? RoadFormat.TrackOffset(e.Flags) + HalfWidth : HalfWidth;
            Ribbon(e.Points, half, colour, v, c);
            if (_on && e.Running != 0) Chevrons(e, e.Running > 0, v, c);
        }
        if (v.Count == 0) { _mesh.Mesh = null; return; }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = c.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _mesh.Mesh = mesh;
    }

    /// <summary>Each switch near: its diverging leg, toe and frog bars, a cross on a crossing; labels on the nearest.</summary>
    private void Switches(LaneGraph rails, Vector3 at, List<Vector3> v, List<Color> c)
    {
        var near = rails.Switches.Values.Where(s => Flat(s.Node - at) < Radius).OrderBy(s => Flat(s.Node - at)).ToList();
        foreach (var s in near)
        {
            var up = Vector3.Up * (Lift + 0.1f);
            int straight = Array.FindIndex(s.Legs, l => l.Role == SwitchLegRole.Straight);
            var along = straight >= 0 ? s.Legs[straight].Out : s.Legs[0].Out;
            var across = new Vector3(-along.Z, 0, along.X);
            if (s.Kind is SwitchKind.Diamond or SwitchKind.SingleSlip or SwitchKind.DoubleSlip)
            {
                Bar(s.Node + up, (along + across).Normalized(), 3f, Crossing, v, c);
                Bar(s.Node + up, (along - across).Normalized(), 3f, Crossing, v, c);
            }
            foreach (var leg in s.Legs)
                if (leg.Role == SwitchLegRole.Diverging)
                    Ribbon([s.Node + up, s.Node + up + leg.Out * 20f], HalfWidth * 1.4f, Diverging, v, c);
            if (s.Kind is SwitchKind.Turnout or SwitchKind.ThreeWay)
            {
                Bar(s.Node - along * s.ToeM + up, across, 2.4f, Toe, v, c);
                Bar(s.Node + along * s.FrogM + up, across, 1.6f, Frog, v, c);
            }
            if (_labels.Count >= MaxLabels) continue;
            string text = s.Kind switch
            {
                SwitchKind.Turnout or SwitchKind.ThreeWay => FormattableString.Invariant(
                    $"{(s.Kind == SwitchKind.ThreeWay ? "3-way " : "")}R{s.RadiusM:F0} {s.DivergingKmh} km/h {(s.Hand == SwitchHand.Left ? "L" : s.Hand == SwitchHand.Right ? "R" : "")}"),
                _ => s.Kind.ToString(),
            } + (s.Ref is { } r ? " " + r : "");
            var label = new Label3D
            {
                Text = text, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FontSize = 48, PixelSize = 0.02f,
                Modulate = new Color(1f, 1f, 1f), OutlineSize = 8, Position = s.Node + Vector3.Up * 4f,
            };
            AddChild(label);
            _labels.Add(label);
        }
    }

    /// <summary>Each platform near: its outline a ring, its edges yellow lines, labels on the nearest.</summary>
    private void PlatformView(LaneGraph rails, Vector3 at, List<Vector3> v, List<Color> c)
    {
        var near = rails.Platforms.Where(p => Flat(p.Middle - at) < Radius).OrderBy(p => Flat(p.Middle - at)).ToList();
        int labels = 0;
        foreach (var p in near)
        {
            var colour = p.Flags.HasFlag(PlatformFlags.Generated) ? GeneratedPlatform : p.Flags.HasFlag(PlatformFlags.Island) ? IslandPlatform : OsmPlatform;
            var up = Vector3.Up * (p.Height + RoadPlatform.RailTop);
            if (p.Outline.Length >= 2) Ribbon(p.Outline.Select(q => q + up).ToArray(), 0.2f, colour, v, c);
            foreach (var (line, _) in p.Edges) Ribbon(line.Select(q => q + up + Vector3.Up * 0.05f).ToArray(), 0.3f, Edge, v, c);
            if (labels >= MaxLabels / 2) continue;
            labels++;
            var refs = string.Join("/", p.Edges.Select(e => e.TrackRef).Where(r => r is not null).Distinct());
            string text = p.StationName + (p.Ref is { } r ? " · " + r : "") + (refs.Length > 0 && refs != p.Ref ? " (" + refs + ")" : "");
            var label = new Label3D
            {
                Text = text, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FontSize = 48, PixelSize = 0.02f,
                Modulate = colour with { A = 1f }, OutlineSize = 8, Position = p.Middle + Vector3.Up * 5f,
            };
            AddChild(label);
            _labels.Add(label);
        }
    }

    private static void Bar(Vector3 middle, Vector3 dir, float half, Color colour, List<Vector3> v, List<Color> c) =>
        Ribbon([middle - dir * half, middle + dir * half], 0.25f, colour, v, c);

    /// <summary>A colour per track that its neighbours do not share: a hue from its two ends, never red or magenta.</summary>
    public static Color TrackColour(long a, long b)
    {
        ulong h = (ulong)Math.Min(a, b) * 0x9E3779B97F4A7C15UL ^ (ulong)Math.Max(a, b) * 0xC2B2AE3D27D4EB4FUL;
        h ^= h >> 31;
        // from orange to violet: red and magenta stay the doubled and generated tracks' own
        float hue = 0.08f + 0.66f * (h % 1000) / 1000f;
        return Color.FromHsv(hue, 0.75f, 0.95f, 0.85f);
    }

    private static void Ribbon(Vector3[] p, float half, Color colour, List<Vector3> v, List<Color> c)
    {
        for (int i = 1; i < p.Length; i++)
        {
            var d = p[i] - p[i - 1];
            d.Y = 0;
            if (d.LengthSquared() < 1e-6f) continue;
            var side = new Vector3(-d.Z, 0, d.X).Normalized() * half;
            var up = Vector3.Up * Lift;
            Quad(p[i - 1] - side + up, p[i - 1] + side + up, p[i] + side + up, p[i] - side + up, colour, v, c);
        }
    }

    /// <summary>A white arrowhead every <see cref="ChevronStep"/> m, pointing the way the track is run.</summary>
    private static void Chevrons(LaneEdge e, bool forward, List<Vector3> v, List<Color> c)
    {
        for (float s = ChevronStep * 0.5f; s < e.Length; s += ChevronStep)
        {
            var (pos, dir) = e.Sample(s);
            if (!forward) dir = -dir;
            dir.Y = 0;
            dir = dir.Normalized();
            var side = new Vector3(-dir.Z, 0, dir.X);
            var tip = pos + dir * 1.6f + Vector3.Up * (Lift + 0.05f);
            var back = pos - dir * 1.0f + Vector3.Up * (Lift + 0.05f);
            v.Add(tip); v.Add(back + side * 1.1f); v.Add(back - side * 1.1f);
            c.Add(Chevron); c.Add(Chevron); c.Add(Chevron);
        }
    }

    private static void Quad(Vector3 a, Vector3 b, Vector3 d, Vector3 e, Color colour, List<Vector3> v, List<Color> c)
    {
        v.Add(a); v.Add(b); v.Add(d);
        v.Add(a); v.Add(d); v.Add(e);
        for (int k = 0; k < 6; k++) c.Add(colour);
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
}
