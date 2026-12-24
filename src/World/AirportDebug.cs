using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.World;

/// <summary>
/// The debug menu's airport network (#2580, <c>--debugview airport</c>, <c>/debug airport</c>): the <see cref="AirportSite"/>s near
/// the camera drawn on the ground, seen through everything, coloured by where each record came from: blue as mapped, orange made
/// by a rule. Runways (outline, centreline, displaced threshold), the taxi graph with its holding positions (a red bar, broken
/// where a rule placed it), stands (a cross the size of the largest aircraft, the nose on the stop), gates and jet bridges,
/// aprons, terminals, other buildings, kerbs, car parks and stops; the names nearest the camera on labels.
///
/// <para>
/// Built once into one mesh when switched on, when the ground round it changes, when the camera has moved 400 m and on an origin
/// shift: nothing is made per frame.
/// </para>
/// </summary>
public partial class AirportDebug : Node3D, IOriginShiftAware
{
    /// <summary>The menu switch's tooltip.</summary>
    public const string Tooltip =
        "The airports' networks within 6 km, seen through everything (#2580): blue as mapped, orange made by a rule.\n"
        + "Runways, taxiways (thick) and stands' lead-ins (thin), holding positions (red bars), stands as crosses the size of\n"
        + "the largest aircraft, gates, jet bridges, terminals (green), kerbs (magenta), car parks and stops.";

    public static readonly Color Mapped = new(0.15f, 0.55f, 1f, 0.95f), Inferred = new(1f, 0.5f, 0.05f, 0.95f), Hold = new(1f, 0.1f, 0.1f),
        Terminal = new(0.2f, 0.9f, 0.35f, 0.95f), Building = new(0.7f, 0.45f, 0.95f, 0.95f), Apron = new(0.75f, 0.75f, 0.75f, 0.8f),
        Kerb = new(1f, 0.2f, 0.8f, 0.95f), CarPark = new(0.95f, 0.85f, 0.3f, 0.9f), Stop = new(0.2f, 0.95f, 0.9f);

    private const float Radius = 6000f, MoveToRebuild = 400f, Lift = 0.4f, Step = 25f;
    private const double PollSeconds = 0.5;
    /// <summary>While tiles stream in, drawn again at most this often, s.</summary>
    private const double StreamedSeconds = 3;
    private const int MaxLabels = 90;
    private const float LabelRadius = 900f;

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly MeshInstance3D _mesh = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private readonly ArrayMesh _lines = new();
    private readonly Traffic.LineBuffer _buffer = new();
    private readonly List<Label3D> _labels = new();
    private readonly List<(Vector3 At, string Text, Color Colour)> _names = new();
    private IReadOnlyList<AirportSite>? _sites;
    private bool _on, _dirty, _loading;
    private volatile bool _came;
    private Vector3 _builtAt;
    private int _builtVersion;
    private double _poll, _sinceBuilt;

    public AirportDebug(IWorldGround ground, WorldOrigin origin)
    {
        (_ground, _origin) = (ground, origin);
        Name = "AirportDebug";
    }

    public AirportDebug() : this(null!, null!) { }

    public bool On
    {
        get => _on;
        set
        {
            _on = _dirty = value;
            _mesh.Visible = value;
            if (value) return;
            _lines.ClearSurfaces();
            ClearLabels();
        }
    }

    /// <summary>What is drawn now: airports, vertices, labels (for checks).</summary>
    public (int Sites, int Vertices, int Labels) Drawn { get; private set; }

    /// <summary>The networks it has read, near or not (for checks).</summary>
    public IReadOnlyList<AirportSite> Known => _sites ?? [];

    public override void _EnterTree() => AirportSites.Came += OnCame;

    public override void _ExitTree() => AirportSites.Came -= OnCame;

    // the server's networks came after ours were read (any thread): read again
    private void OnCame(IReadOnlyList<AirportSite> sites) => _came = true;

    public override void _Ready()
    {
        AddChild(_mesh);
        _mesh.Mesh = _lines;
        _mesh.Visible = _on;
        _mesh.MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, NoDepthTest = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 2,
        };
    }

    public void OnOriginShifted(OriginShift shift) => _dirty = _on;

    public override void _Process(double delta)
    {
        if (!_on || (_poll -= delta) > 0) return;
        _poll = PollSeconds;
        if (_came && !_loading) _sites = null;
        if (_sites == null)
        {
            if (!_loading) Load();
            return;
        }
        if (GetViewport().GetCamera3D() is not { } camera) return;
        var at = camera.GlobalPosition;
        bool streamed = _ground.Version != _builtVersion && (_sinceBuilt += PollSeconds) >= StreamedSeconds;
        if (!_dirty && !streamed && (at - _builtAt).Length() < MoveToRebuild) return;
        _sinceBuilt = 0;
        _dirty = false;
        Build(at);
    }

    private async void Load()
    {
        _loading = true;
        _came = false;
        var sites = await AirportSites.LoadAsync(_ground.Content);
        if (!IsInstanceValid(this)) return;
        _loading = false;
        _sites = sites;
        _dirty = _on;
        GD.Print($"[airports] debug view: {sites.Count} networks ({string.Join(", ", sites.Select(s => s.Code))})");
    }

    private void ClearLabels()
    {
        foreach (var l in _labels) l.QueueFree();
        _labels.Clear();
    }

    private void Build(Vector3 camera)
    {
        _builtAt = camera;
        _builtVersion = _ground.Version;
        _buffer.Clear();
        _names.Clear();
        ClearLabels();
        GlobalTransform = Transform3D.Identity;   // the vertices are in this frame's world space
        int drawn = 0;
        foreach (var site in _sites!)
        {
            var centre = _origin.ToWorld(GlobalPos.FromEcef(site.Origin.ToEcef()));
            if (new Vector2(centre.X - camera.X, centre.Z - camera.Z).Length() > Radius) continue;
            new Pen(this, site).Draw();
            drawn++;
        }
        _buffer.Commit(_lines);
        foreach (var (at, text, colour) in _names.Where(n => n.At.DistanceTo(camera) < LabelRadius).OrderBy(n => n.At.DistanceSquaredTo(camera)).Take(MaxLabels))
        {
            var label = new Label3D
            {
                Text = text, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FontSize = 48, PixelSize = 0.0007f, FixedSize = true,
                Modulate = colour with { A = 1f }, OutlineSize = 12, Position = at + Vector3.Up * 3f,
            };
            AddChild(label);
            _labels.Add(label);
        }
        Drawn = (drawn, _buffer.Count, _labels.Count);
    }

    /// <summary>Draws one site into the view's buffer.</summary>
    private readonly struct Pen(AirportDebug view, AirportSite site)
    {
        private readonly EnuFrame _frame = site.Frame();

        private static Color Of(Provenance p) => p == Provenance.Mapped ? Mapped : Inferred;

        /// <summary>A plan point on the world's ground; where no tile stands yet, at the height the site was built on.</summary>
        private Vector3 World(SitePoint p, double height = double.NaN)
        {
            var w = view._origin.ToWorld(GlobalPos.FromEcef(_frame.ToEcef(p.X, double.IsNaN(height) ? 0 : height, -p.Y)));
            return (view._ground.TryGetHeight(w, out float h) ? w with { Y = h } : w) + Vector3.Up * Lift;
        }

        private void Line(IReadOnlyList<SitePoint> pts, Color colour, float width, bool closed = false)
        {
            if (pts.Count == 0) return;
            var last = World(pts[0]);
            for (int i = 1; i < pts.Count + (closed ? 1 : 0); i++)
            {
                var (a, b) = (pts[i - 1], pts[i % pts.Count]);
                int steps = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / Step));
                for (int k = 1; k <= steps; k++)
                {
                    var next = World(a + (b - a) * ((double)k / steps));
                    Traffic.Ribbon(view._buffer, last, next, colour, width);
                    last = next;
                }
            }
        }

        private void Area(SiteArea a, Color colour, float width)
        {
            Line(a.Outer, colour, width, closed: true);
            foreach (var h in a.Holes) Line(h, colour, width, closed: true);
        }

        private void Name(SitePoint at, string text, Color colour)
        {
            if (text.Length > 0) view._names.Add((World(at), text, colour));
        }

        public void Draw()
        {
            foreach (var a in site.Aprons) Area(a.Area, Apron, 0.4f);
            foreach (var c in site.Landside.CarParks) Area(c.Area, CarPark, 0.5f);
            foreach (var b in site.Buildings)
            {
                Area(b.Outline, b.Provenance == Provenance.Mapped ? Building : Inferred, 0.8f);
                if (b.Role is BuildingRole.Tower or BuildingRole.FireStation) Name(SiteGeometry.Centroid(b.Outline.Outer), b.Role == BuildingRole.Tower ? "tower" : "fire station", Building);
            }
            foreach (var t in site.Terminals)
            {
                Area(t.Outline, t.Provenance == Provenance.Mapped ? Terminal : Inferred, 1f);
                Name(SiteGeometry.Centroid(t.Outline.Outer), t.Name.Length > 0 ? t.Name : "terminal", Terminal);
            }
            foreach (var k in site.Landside.Kerbs)
            {
                Line(k.Line, k.Provenance == Provenance.Mapped ? Kerb : Inferred, 1.5f);
                if (k.Line.Count > 0) Name(k.Line[k.Line.Count / 2], "kerb", Kerb);
            }
            foreach (var s in site.Landside.Stops)
            {
                var at = World(s.At);
                Traffic.Ribbon(view._buffer, at, at + Vector3.Up * 5f, Stop, 0.5f);
                Name(s.At, s.Kind.ToString(), Stop);
            }

            foreach (var r in site.Runways)
            {
                var side = SitePoint.Dir(r.A.Heading + 90) * (r.Width / 2);
                var colour = Of(r.Provenance);
                Line([r.A.At, r.B.At], colour, 1.2f);
                // the edges orange where the width is a rule's
                Line([r.A.At + side, r.B.At + side, r.B.At - side, r.A.At - side], r.IsInferred(nameof(SiteRunway.Width)) ? Inferred : colour, 0.8f, closed: true);
                foreach (var end in new[] { r.A, r.B })
                {
                    Line([end.Threshold + side, end.Threshold - side], new Color(1, 1, 1), 2f);
                    Name(end.At, end.Designator, colour);
                }
                Name((r.A.At + r.B.At) * 0.5, FormattableString.Invariant($"{r.Ref} {r.Length:F0} x {r.Width:F0} m"), colour);
            }

            foreach (var e in site.Taxi.Edges)
            {
                if (e.Kind == TaxiEdgeKind.Runway) continue;
                List<SitePoint> line = [site.Taxi.Nodes[e.A].At, .. e.Via, site.Taxi.Nodes[e.B].At];
                Line(line, Of(e.Provenance), e.Kind == TaxiEdgeKind.LeadIn ? 0.5f : 1.1f);
                if (e.Kind != TaxiEdgeKind.LeadIn && e.Ref.Length > 0) Name(line[line.Count / 2] * 0.5 + line[(line.Count - 1) / 2] * 0.5, e.Ref, Of(e.Provenance));
            }
            for (int i = 0; i < site.Taxi.Nodes.Count; i++)
            {
                var n = site.Taxi.Nodes[i];
                if (n.Kind is not (TaxiNodeKind.Hold or TaxiNodeKind.HoldIls)) continue;
                // across the taxiway it is on
                int at = i;
                var edge = site.Taxi.Edges.FirstOrDefault(e => (e.A == at || e.B == at) && e.Kind != TaxiEdgeKind.Runway);
                if (edge == null) continue;
                var next = edge.A == i ? (edge.Via.Count > 0 ? edge.Via[0] : site.Taxi.Nodes[edge.B].At) : edge.Via.Count > 0 ? edge.Via[^1] : site.Taxi.Nodes[edge.A].At;
                var across = SitePoint.Dir(n.At.HeadingTo(next) + 90) * Math.Max(8, edge.Width / 2);
                if (n.Provenance == Provenance.Mapped) Line([n.At - across, n.At + across], Hold, 1.5f);
                else
                    foreach (double k in (ReadOnlySpan<double>)[-0.8, 0, 0.8]) Line([n.At + across * (k - 0.2), n.At + across * (k + 0.2)], Hold, 1.5f);
                Name(n.At, $"hold {n.Ref ?? n.Runway}", Hold);
            }

            foreach (var s in site.Stands)
            {
                var (span, _) = StandRules.Of(s.Size);
                var nose = SitePoint.Dir(s.Heading);
                var side = SitePoint.Dir(s.Heading + 90) * (span / 2);
                var colour = Of(s.Provenance);
                var wing = s.At - nose * (span * 0.45);
                Line([s.At, s.At - nose * span], colour, 1f);
                Line([wing - side, wing + side], colour, 1f);
                Name(wing, $"{(s.Ref.Length > 0 ? s.Ref : s.Id)} {s.Size}{(s.Kind == StandKind.Contact ? "" : " remote")}", colour);
            }
            foreach (var b in site.JetBridges)
            {
                var stand = site.Stands.FirstOrDefault(s => s.Id == b.Stand);
                Line(b.Line.Count > 0 ? b.Line : stand == null ? [b.Root] : [b.Root, stand.At], Of(b.Provenance), 2.5f);
            }
            foreach (var g in site.Gates)
            {
                var along = SitePoint.Dir(g.Facing + 90) * 1.5;
                Line([g.At - along, g.At + along], Of(g.Provenance), 3f);
                Name(g.At, $"gate {g.Ref}", Of(g.Provenance));
            }
        }
    }
}
