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
    private bool _on, _source, _dirty;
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

    private bool Any => _on || _source;

    private void Changed()
    {
        _mesh.Visible = Any;
        _dirty = Any;
        if (!Any) _mesh.Mesh = null;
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
        if (!_dirty && ReferenceEquals(rails, _builtFrom) && Flat(at - _builtAt) < MoveToRebuild) return;
        Build(rails, at);
        _dirty = false;
    }

    private void Build(LaneGraph rails, Vector3 at)
    {
        _builtFrom = rails;
        _builtAt = at;
        var v = new List<Vector3>();
        var c = new List<Color>();
        foreach (var e in rails.Edges)
        {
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
