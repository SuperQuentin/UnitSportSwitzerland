using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The Map app's hologram (#1827, 1C of #1824): a 3D relief of the real heights projected above the open phone, the
/// player and the map's markers on it. Turn it, zoom it, pick a place and travel there through the same path as the
/// flat map. On desktop, pad and touch the controller lays the phone flat and the camera tips onto it (FootPlayer's
/// hologram view); in VR it floats over the held phone and is the default map.
///
/// <para>
/// The relief (<see cref="HologramRelief"/>) is built on a worker only when what it shows changes: the zoom band, the
/// region (a pan near the edge of what was built, the player far from the local ground) or the data (the client's
/// ground loaded round the player). Turning rotates a node, zooming within a band scales one, panning moves one and
/// sets the shader's disc; <see cref="Builds"/> counts the meshes made. Five bands of three times each, from the whole
/// country (420 km across) to the ground round the player (1.6 km), with the client's own heights blended in from the
/// fourth. Positions are Earth places (<see cref="GlobalPos"/>) through the relief's projection, the same oblique
/// stereographic one the flat map draws on, so a marker stands where the flat map draws it. Docs:
/// <c>docs/notes/ui/phone-hologram.md</c>.
/// </para>
/// </summary>
public sealed partial class PhoneHologram : Node3D
{
    /// <summary>The disc's radius over the phone on desktop and in VR, m; its height over the phone's glass.</summary>
    public const float DiscRadius = 0.16f, VrDiscRadius = 0.15f, Lift = 0.06f, VrLift = 0.20f;
    /// <summary>The vertical factor in use: <see cref="HologramRelief.DefaultVerticalFactor"/> unless a check or a comparison picture sets another.</summary>
    public static float VerticalFactor { get; set; } = HologramRelief.DefaultVerticalFactor;
    /// <summary>Zoom bands, each three times the last; the disc's radius in map metres at a band's widest.</summary>
    public const int Bands = 5;
    private const double CountryShownM = 210_000, BandRatio = 3, RegionOverShown = 1.5;
    private const int Grid = 192;
    /// <summary>Contour line spacing per band, m.</summary>
    private static readonly float[] Contours = [500f, 250f, 200f, 100f, 50f];
    /// <summary>The bands that blend in the client's own ground round the player.</summary>
    private const int LocalFromBand = 3;
    /// <summary>
    /// The bands that read the terrain tiles' own heights: the two closest (the disc's 5.5 and 16 km square, some 36 and 270 coarse
    /// tiles of a few KB, read on the terrain's build scheduler); further out the lattice's 500 m is as fine as the grid.
    /// </summary>
    private const int FineFromBand = Bands - 2;
    /// <summary>The client's ground: sampled this many a side, this far apart (m), full detail within the inner radius, none past the outer.</summary>
    private const int LocalN = 81;
    private const float LocalCell = 40f, LocalInner = 1100f, LocalOuter = 1550f;
    private const int LocalRowsPerFrame = 9;
    private const float MarkerRefresh = 0.2f, PeerScan = 1f, LocalCheck = 1.5f;
    /// <summary>The zoom eases to where it is wanted with this rate (1/s).</summary>
    private const float ZoomRate = 14f;
    /// <summary>The zoom it first opens at: most of the country (the owner's M03).</summary>
    public const float OpenZoom = 0.3f;

    private static readonly StringName BaseP = "base_m", MetresP = "metres_per_unit", DiscP = "disc", StyleP = "style", RevealP = "reveal", FadeP = "fade", ContourP = "contour_m";
    private static Shader? _shader;

    private readonly Func<FootPlayer?> _player;
    private readonly Func<IReadOnlyList<Place>?> _places;
    private readonly Func<ChatManager?> _chat;

    private Node3D _turn = null!, _zoom = null!, _pan = null!, _marks = null!;
    private MeshInstance3D _relief = null!, _ring = null!, _cone = null!, _selRing = null!;
    private Label3D _north = null!;
    private ShaderMaterial _mat = null!;
    private StandardMaterial3D _glow = null!;

    private bool _shown, _vr;
    private float _radius = DiscRadius;
    private double _lat, _lon;
    private float _z, _zWant, _yaw;
    private (double Lat, double Lon)? _zoomAbout;
    private HologramRelief? _built;
    private int _builtBand = -1;
    private Task<HologramRelief>? _job;
    private int _jobBand;
    private Tween? _reveal;
    private float _revealNow;
    private Vector3 _discShown = new(float.NaN, 0, 0);

    // the client's ground round the player
    private HologramRelief.LocalHeights? _local, _sampling;
    private int _sampleRow;
    private Vector3 _localAt = new(float.NaN, 0, 0);
    private float _sinceLocal;
    private bool _localStale;

    // markers
    private readonly List<MapMarker> _markerData = new();
    private readonly List<Marker> _markerNodes = new();
    private readonly List<FootPlayer> _peerBodies = new();
    private readonly List<string> _peerNames = new();
    private Marker _me = null!;
    private float _sinceMarkers, _sincePeers;
    private bool _markersDirty = true;

    private Pick? _selected;

    /// <summary>A place picked on the relief: where, its name and what it is, the place-search place if it is one.</summary>
    public readonly record struct Pick(GlobalPos At, string Title, string Detail, Place? Place);

    /// <summary>The selection changed (null: none).</summary>
    public event Action<Pick?>? SelectionChanged;

    public PhoneHologram(Func<FootPlayer?> player, Func<IReadOnlyList<Place>?> places, Func<ChatManager?> chat)
    {
        _player = player;
        _places = places;
        _chat = chat;
        Name = "PhoneHologram";
        Visible = false;
        TopLevel = true;
    }

    public PhoneHologram() : this(() => null, () => null, () => null) { }

    // ---------------------------------------------------------------------------------------- state for the controller and checks

    public bool Shown => _shown;
    /// <summary>Relief meshes made since the start (a turn or a zoom within a band makes none).</summary>
    public int Builds { get; private set; }
    /// <summary>A relief is building on a worker now.</summary>
    public bool Building => _job != null || _sampling != null || _refineBand >= 0;
    /// <summary>The relief shown, null before the first is built.</summary>
    public HologramRelief? Relief => _built;
    /// <summary>The zoom: 0 the whole country, <see cref="Bands"/> the ground round the player; its band.</summary>
    public float ZoomLevel => _z;
    public int Band => BandOf(_z);
    /// <summary>The turn about the vertical, radians (0: north away from the world's -Z).</summary>
    public float Yaw => _yaw;
    /// <summary>The view's centre.</summary>
    public (double LatDeg, double LonDeg) Centre => (_lat, _lon);
    /// <summary>The disc's radius now, m.</summary>
    public float Radius => _radius;
    /// <summary>The disc shows this many metres of ground from its centre to its edge now.</summary>
    public double ShownHalfM => ShownM(BandOf(_z)) / Scale(_z, BandOf(_z));
    /// <summary>The build-up's progress, 0..1.</summary>
    public float Revealed => _revealNow;
    public Pick? Selected => _selected;
    /// <summary>The markers on the relief now (checks): kind, place, label and the node.</summary>
    internal IReadOnlyList<Marker> MarkerNodes => _markerNodes;
    internal Marker MeMarker => _me;
    /// <summary>The node the relief and markers turn with (checks project through it).</summary>
    internal Node3D TurnNode => _turn;
    internal Node3D PanNode => _pan;

    private static int BandOf(float z) => Math.Clamp((int)MathF.Floor(z), 0, Bands - 1);
    private static double ShownM(int band) => CountryShownM / Math.Pow(BandRatio, band);
    private static float Scale(float z, int band) => (float)Math.Pow(BandRatio, z - band);

    // ---------------------------------------------------------------------------------------- the model viewer

    /// <summary>The hologram's material, as the phone's has it (the viewer and the pictures share it).</summary>
    internal static ShaderMaterial NewMaterial(float radius, float contourM)
    {
        _shader ??= GD.Load<Shader>("res://src/Phone/phone_hologram.gdshader");
        var mat = new ShaderMaterial { Shader = _shader };
        mat.SetShaderParameter(DiscP, new Vector3(0f, 0f, radius));
        mat.SetShaderParameter(ContourP, contourM);
        mat.SetShaderParameter(StyleP, Styles.StyleKit.Applied switch { Styles.VisualStyle.Ps1 => 0, Styles.VisualStyle.Cartoon => 1, _ => 2 });
        return mat;
    }

    /// <summary>The model's heights back to metres (the vertex colours are 8 bits a channel: too coarse for contours).</summary>
    private static void SetHeights(ShaderMaterial mat, HologramRelief r)
    {
        mat.SetShaderParameter(BaseP, r.BaseM);
        mat.SetShaderParameter(MetresP, 1f / Mathf.Max(r.Of.Factor * r.Units, 1e-9f));
    }

    /// <summary>
    /// The relief of the Bernese Oberland (Jungfrau, 35 km each way) at heights ×1, ×3 (the phone's) and ×6: what one uniform
    /// vertical factor does (#1827). A metre and a half across, from the country's 500 m lattice.
    /// </summary>
    [Showcase("Phone", "Hologram ")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> ReliefShowcase()
    {
        foreach (float factor in new[] { 1f, HologramRelief.DefaultVerticalFactor, 6f })
            yield return ($"Alps x{factor:0}", () => ShowcaseRelief(46.54, 7.96, 35_000, factor));
    }

    /// <summary>A relief as the phone shows it, on its own (the viewer, the factor pictures).</summary>
    internal static Node3D ShowcaseRelief(double lat, double lon, double halfM, float factor)
    {
        const float HalfModel = 0.75f;
        var r = HologramRelief.Build(new HologramRelief.Area(lat, lon, halfM, Grid, factor, (float)(HalfModel / halfM)), null);
        var root = new Node3D { Name = $"Hologram x{factor:0}" };
        var mat = NewMaterial(HalfModel, 200f);
        SetHeights(mat, r);
        root.AddChild(new MeshInstance3D { Name = "Relief", Mesh = r.ToMesh(), MaterialOverride = mat });
        return root;
    }

    // ---------------------------------------------------------------------------------------- building the nodes

    public override void _Ready()
    {
        _mat = NewMaterial(DiscRadius, Contours[0]);
        _glow = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DisableFog = true,
            AlbedoColor = new Color(0.56f, 0.91f, 1f, 0.55f),
        };
        _turn = new Node3D { Name = "Turn" };
        AddChild(_turn);
        _zoom = new Node3D { Name = "Zoom" };
        _turn.AddChild(_zoom);
        _pan = new Node3D { Name = "Pan" };
        _zoom.AddChild(_pan);
        _relief = new MeshInstance3D { Name = "Relief", MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _pan.AddChild(_relief);
        _marks = new Node3D { Name = "Markers" };
        _turn.AddChild(_marks);

        // the projector: a ring at the disc's rim and a faint cone of light from the phone up to it
        _ring = new MeshInstance3D
        {
            Name = "Ring", MaterialOverride = _glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new TorusMesh { InnerRadius = 0.985f, OuterRadius = 1f, Rings = 48, RingSegments = 6 },
        };
        AddChild(_ring);
        var beam = (StandardMaterial3D)_glow.Duplicate();
        beam.AlbedoColor = new Color(0.56f, 0.91f, 1f, 0.07f);
        _cone = new MeshInstance3D
        {
            Name = "Beam", MaterialOverride = beam, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new CylinderMesh { TopRadius = 1f, BottomRadius = 0.08f, Height = 1f, RadialSegments = 32, Rings = 1, CapTop = false, CapBottom = false },
        };
        AddChild(_cone);
        _north = new Label3D
        {
            Name = "North", Text = "N", FontSize = 40, PixelSize = 0.0005f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(0.75f, 0.96f, 1f), OutlineSize = 8, OutlineModulate = new Color(0, 0.1f, 0.15f, 0.8f), NoDepthTest = true,
        };
        _turn.AddChild(_north);
        _selRing = new MeshInstance3D
        {
            Name = "Picked", Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new TorusMesh { InnerRadius = 0.0075f, OuterRadius = 0.0095f, Rings = 24, RingSegments = 4 },
            MaterialOverride = Marker.Flat(UiTheme.Amber),
        };
        _turn.AddChild(_selRing);
        _me = new Marker(MapMarkerKind.Friend, isMe: true);
        _marks.AddChild(_me);
        SetRadius(DiscRadius, Lift);
    }

    public override void _ExitTree() => _reveal?.Kill();

    private void SetRadius(float radius, float lift)
    {
        _radius = radius;
        _ring.Scale = new Vector3(radius, radius, radius);
        _cone.Scale = new Vector3(radius, lift, radius);
        _cone.Position = new Vector3(0f, -lift * 0.5f, 0f);
        _north.Position = new Vector3(0f, 0.012f, -radius - 0.012f);
        _discShown = new Vector3(float.NaN, 0, 0);
        _markersDirty = true;
    }

    // ---------------------------------------------------------------------------------------- showing

    /// <summary>
    /// Comes up over the phone: centred on the player at the band of the region round them, turned so the way the body faces is
    /// away from the eye, built up by a scan line (a plain fade with Reduce motion). <paramref name="vr"/>: the VR sizes.
    /// </summary>
    public void Show(bool vr)
    {
        if (_shown) return;
        _shown = true;
        _vr = vr;
        SetRadius(vr ? VrDiscRadius : DiscRadius, vr ? VrLift : Lift);
        if (_player() is { } p)
        {
            var g = p.Global.Geodetic;
            _lat = g.LatDeg;
            _lon = g.LonDeg;
            // north away from the eye: the body's facing (the camera is behind it) is the hologram's up the picture
            if (_builtBand < 0) _yaw = 0f;
        }
        if (_builtBand < 0) _z = _zWant = OpenZoom;
        _mat.SetShaderParameter(StyleP, Styles.StyleKit.Applied switch { Styles.VisualStyle.Ps1 => 0, Styles.VisualStyle.Cartoon => 1, _ => 2 });
        Visible = true;
        ShowUi(!vr);
        ScanPeers();
        CollectMarkers();
        StartReveal();
    }

    /// <summary>Goes away (0.1 s fade); the relief stays built for the next time.</summary>
    public void Hide()
    {
        if (!_shown) return;
        _shown = false;
        Select(null);
        ShowUi(false);
        _reveal?.Kill();
        _reveal = CreateTween().SetIgnoreTimeScale(true);
        _mat.SetShaderParameter(FadeP, true);
        _reveal.TweenMethod(Callable.From<float>(SetReveal), _revealNow, 0f, UiMotion.CloseSeconds);
        _reveal.TweenCallback(Callable.From(() => { if (!_shown) Visible = false; }));
    }

    private void StartReveal()
    {
        _reveal?.Kill();
        bool reduced = UiMotion.Reduced;
        _mat.SetShaderParameter(FadeP, reduced);
        SetReveal(0f);
        _reveal = CreateTween().SetIgnoreTimeScale(true);
        _reveal.TweenMethod(Callable.From<float>(SetReveal), 0f, 1f, reduced ? UiMotion.ReducedSeconds : UiMotion.HologramSeconds)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
    }

    private void SetReveal(float v)
    {
        _revealNow = v;
        _mat.SetShaderParameter(RevealP, v);
        var c = _glow.AlbedoColor;
        _glow.AlbedoColor = c with { A = 0.55f * v };
        _marks.Visible = v > 0.6f;
    }

    // ---------------------------------------------------------------------------------------- moving it

    /// <summary>Turns the relief about its vertical (radians; positive counter-clockwise seen from above).</summary>
    public void TurnBy(float radians)
    {
        if (radians == 0f) return;
        _yaw = Mathf.Wrap(_yaw + radians, -Mathf.Pi, Mathf.Pi);
        _turn.Rotation = new Vector3(0f, _yaw, 0f);
    }

    /// <summary>Zooms by <paramref name="steps"/> halves of a band (in: positive), eased; about a point of the relief, else its centre.</summary>
    public void ZoomBy(float steps, GlobalPos? about = null)
    {
        _zWant = Math.Clamp(_zWant + steps * 0.5f, 0f, Bands - 0.001f);
        if (about is { } a)
        {
            var g = a.Geodetic;
            _zoomAbout = (g.LatDeg, g.LonDeg);
        }
        else _zoomAbout = null;
    }

    /// <summary>Sets the zoom at once (checks).</summary>
    internal void SetZoom(float z)
    {
        _z = _zWant = Math.Clamp(z, 0f, Bands - 0.001f);
        _zoomAbout = null;
        ApplyView();
    }

    /// <summary>Moves the centre by a direction in the picture (x right, y down; -1..1) seen from a camera turned <paramref name="viewYaw"/> (world, radians), at most a disc's radius a second.</summary>
    public void PanBy(Vector2 dir, float viewYaw, float dt)
    {
        if (dir == Vector2.Zero || _built is not { } r) return;
        // the picture's up is the camera's forward on the ground, in the relief's turned frame
        float a = viewYaw - _yaw;
        var fwd = new Vector2(-Mathf.Sin(a), -Mathf.Cos(a));
        var right = new Vector2(-fwd.Y, fwd.X);
        var model = (right * dir.X - fwd * dir.Y) * (float)(ShownHalfM * r.Units) * dt;
        var (px, py) = r.Projection.Forward(_lat, _lon);
        var (mx, my) = r.MapOfModel(model.X, model.Y);
        (_lat, _lon) = r.Projection.Inverse(px + mx, py + my);
        _zoomAbout = null;
        ApplyView();
    }

    /// <summary>Centres the relief on a place, eased by the zoom (a pick or "centre on me").</summary>
    public void CentreOn(GlobalPos at)
    {
        var g = at.Geodetic;
        _lat = g.LatDeg;
        _lon = g.LonDeg;
        _zoomAbout = null;
        ApplyView();
    }

    // ---------------------------------------------------------------------------------------- picking

    /// <summary>The place a world ray points at on the relief (snapped to a marker or a place near it), or null.</summary>
    public Pick? PickRay(Vector3 from, Vector3 dir)
    {
        if (_built is not { } r || !_shown) return null;
        var inv = _pan.GlobalTransform.AffineInverse();
        var o = inv * from;
        var d = inv.Basis * dir;
        float s = _zoom.Scale.X;
        if (r.Hit(o, d, -_pan.Position.X, -_pan.Position.Z, _radius / s) is not { } hit) return null;
        return PickAtModel(new Vector2(hit.X, hit.Z));
    }

    /// <summary>The ground a world ray points at, unsnapped (the wheel zooms about it), or null.</summary>
    public GlobalPos? SpotRay(Vector3 from, Vector3 dir)
    {
        if (_built is not { } r || !_shown) return null;
        var inv = _pan.GlobalTransform.AffineInverse();
        float s = _zoom.Scale.X;
        if (r.Hit(inv * from, inv.Basis * dir, -_pan.Position.X, -_pan.Position.Z, _radius / s) is not { } hit) return null;
        var (mx, my) = r.MapOfModel(hit.X, hit.Z);
        var (lat, lon) = r.Projection.Inverse(mx, my);
        return GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(lat, lon, 0)));
    }

    /// <summary>The place under a fingertip (world) touching the relief: within 1 cm above the ground, inside the disc.</summary>
    public Pick? PickTouch(Vector3 tip)
    {
        if (_built is not { } r || !_shown) return null;
        var m = _pan.GlobalTransform.AffineInverse() * tip;
        float s = _zoom.Scale.X;
        float dx = m.X + _pan.Position.X, dz = m.Z + _pan.Position.Z;
        if (dx * dx + dz * dz > (_radius / s) * (_radius / s)) return null;
        float ground = r.ModelYAt(m.X, m.Z);
        if (m.Y - ground > 0.01f / s) return null;
        return PickAtModel(new Vector2(m.X, m.Z));
    }

    /// <summary>The place at the disc's centre (the pad's and Enter's pick).</summary>
    public Pick? PickAtCentre() => _built == null || !_shown ? null : PickAtModel(new Vector2(-_pan.Position.X, -_pan.Position.Z));

    /// <summary>A model point to a pick: the nearest marker or place within 1.2 cm of the disc (as seen), else the spot itself.</summary>
    private Pick PickAtModel(Vector2 model)
    {
        var r = _built!;
        float snap = 0.012f / _zoom.Scale.X;
        float best = snap * snap;
        Pick? found = null;
        var here = _player()?.Global;
        foreach (var node in _markerNodes)
        {
            if (!node.Visible || node.Kind == MapMarkerKind.Friend && node.IsMe) continue;
            float d = ModelOf(r, node.At).DistanceSquaredTo(model);
            if (d < best)
            {
                best = d;
                found = new Pick(node.At, node.Label.Length > 0 ? node.Label : KindName(node.Kind), DistanceLine(KindName(node.Kind), here, node.At), null);
            }
        }
        if (_places() is { } places)
            foreach (var place in places)
            {
                var at = PhoneScreens.GlobalOf(place);
                float d = ModelOf(r, at).DistanceSquaredTo(model);
                if (d < best)
                {
                    best = d;
                    found = new Pick(at, place.Name, DistanceLine(PhoneScreens.DetailOf(place), here, at), place);
                }
            }
        if (found is { } f) return f;
        var (mx, my) = r.MapOfModel(model.X, model.Y);
        var (lat, lon) = r.Projection.Inverse(mx, my);
        float h = r.HeightAtModel(model.X, model.Y);
        var spot = GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(lat, lon, float.IsNaN(h) ? 500 : h + 50)));
        string height = float.IsNaN(h) ? "" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{MathF.Round(h / 10f) * 10f:0} m");
        return new Pick(spot, "A spot", DistanceLine(height, here, spot), null);
    }

    private static string KindName(MapMarkerKind kind) => kind switch
    {
        MapMarkerKind.Friend => "Player", MapMarkerKind.Pin => "Pin", MapMarkerKind.Quest => "Event", _ => "Travel point",
    };

    private static string DistanceLine(string what, GlobalPos? from, GlobalPos to) =>
        from is { } f ? (what.Length > 0 ? what + "  ·  " : "") + PhoneScreens.Metres(f.HorizontalDistanceTo(to)) + " from you" : what;

    private static Vector2 ModelOf(HologramRelief r, GlobalPos at)
    {
        var (x, y) = r.MapOf(at);
        return r.ModelXZ(x, y);
    }

    /// <summary>Selects a pick (its amber ring on the ground) or clears it.</summary>
    public void Select(Pick? pick)
    {
        _selected = pick;
        _selRing.Visible = pick != null;
        _markersDirty = true;
        SelectionChanged?.Invoke(pick);
    }

    // ---------------------------------------------------------------------------------------- VR

    private bool _grab, _freeWas = true, _tipDown;
    private float _grabAngle, _grabYaw, _grabSpan, _grabZoom;

    /// <summary>The VR hologram is held by the free hand now (checks).</summary>
    internal bool Grabbed => _grab;

    /// <summary>
    /// VR (#1827): a grip closing with the free hand in the hologram's space takes it: turned as the hand goes round its middle,
    /// zoomed as the two hands part (twice as far apart: about one and a half bands in) or close. The free fingertip touching the
    /// relief (not holding it) picks a place. True while the hand holds it (its grip is the hologram's).
    /// </summary>
    public bool VrHands(Vector3 free, Vector3 hold, bool freeClosed, Vector3? tip)
    {
        if (!_shown || !_vr) { _grab = false; _freeWas = freeClosed; return false; }
        var rel = free - GlobalPosition;
        float flat = new Vector2(rel.X, rel.Z).Length();
        bool reach = flat < _radius * 1.25f && rel.Y > -0.06f && rel.Y < 0.25f;
        if (!_grab && freeClosed && !_freeWas && reach)
        {
            _grab = true;
            _grabAngle = Mathf.Atan2(rel.X, rel.Z);
            _grabYaw = _yaw;
            _grabSpan = Mathf.Max(free.DistanceTo(hold), 0.05f);
            _grabZoom = _zWant;
        }
        if (_grab && !freeClosed) _grab = false;
        _freeWas = freeClosed;
        if (_grab)
        {
            float a = Mathf.Atan2(rel.X, rel.Z);
            if (flat > 0.02f) TurnBy(Mathf.Wrap(_grabYaw + Mathf.AngleDifference(_grabAngle, a) - _yaw, -Mathf.Pi, Mathf.Pi));
            float z = Math.Clamp(_grabZoom + 1.5f * Mathf.Log(Mathf.Max(free.DistanceTo(hold), 0.02f) / _grabSpan) / Mathf.Log(2f), 0f, Bands - 0.001f);
            if (!Mathf.IsEqualApprox(z, _zWant)) { _zWant = z; _zoomAbout = null; }
            _tipDown = false;
            return true;
        }
        if (tip is { } t)
        {
            var pick = PickTouch(t);
            if (pick != null && !_tipDown)
            {
                _tipDown = true;
                Select(pick);
            }
            else if (pick == null) _tipDown = false;
        }
        else _tipDown = false;
        return false;
    }

    // ---------------------------------------------------------------------------------------- each frame

    public override void _Process(double delta)
    {
        if (!_shown && !Visible) return;
        float dt = (float)delta;
        // the zoom eases; a zoom about a point keeps that point where it is on the disc
        if (_z != _zWant)
        {
            float before = _z;
            _z = Mathf.Abs(_zWant - _z) < 0.002f ? _zWant : Mathf.Lerp(_z, _zWant, 1f - Mathf.Exp(-ZoomRate * dt));
            if (_zoomAbout is { } about && _built is { } r)
            {
                // the point's map offset from the centre shrinks by the zoom's ratio
                double k = Math.Pow(BandRatio, before - _z);
                var (ax, ay) = r.Projection.Forward(about.Lat, about.Lon);
                var (cx, cy) = r.Projection.Forward(_lat, _lon);
                (_lat, _lon) = r.Projection.Inverse(ax + (cx - ax) * k, ay + (cy - ay) * k);
            }
            ApplyView();
        }
        StepBuild(dt);
        _sincePeers += dt;
        if (_sincePeers >= PeerScan) ScanPeers();
        _sinceMarkers += dt;
        if (_sinceMarkers >= MarkerRefresh) CollectMarkers();
        // the player's arrow and the friends move: placed again with the data, and whenever the view moved
        if (_markersDirty) PlaceMarkers();
        StepUi();
    }

    /// <summary>The nodes' transforms and the shader's disc from the zoom and the centre: nothing rebuilt.</summary>
    private void ApplyView()
    {
        if (_built is not { } r) return;
        float s = Scale(_z, _builtBand);
        _zoom.Scale = new Vector3(s, s, s);
        var (x, y) = r.Projection.Forward(_lat, _lon);
        var c = r.ModelXZ(x, y);
        // the lowest ground on the disc sits on it: nothing sinks into the phone, the relief stands on its base
        float low = LowestOnDisc(r, c, _radius / s);
        _pan.Position = new Vector3(-c.X, -low, -c.Y);
        var disc = new Vector3(c.X, c.Y, _radius / s);
        if (!disc.IsEqualApprox(_discShown))
        {
            _discShown = disc;
            _mat.SetShaderParameter(DiscP, disc);
        }
        _markersDirty = true;
    }

    /// <summary>The model's lowest known ground within a radius of a model point (no allocation; a few thousand nodes).</summary>
    private static float LowestOnDisc(HologramRelief r, Vector2 c, float radius)
    {
        int n = r.Grid + 1;
        float step = (float)(r.CellM * r.Units), half = r.HalfModel;
        int i0 = Math.Max(0, (int)((c.X - radius + half) / step)), i1 = Math.Min(n - 1, (int)Math.Ceiling((c.X + radius + half) / step));
        int j0 = Math.Max(0, (int)((c.Y - radius + half) / step)), j1 = Math.Min(n - 1, (int)Math.Ceiling((c.Y + radius + half) / step));
        float low = float.MaxValue, r2 = radius * radius;
        var heights = r.Heights;
        for (int j = j0; j <= j1; j++)
        {
            float z = -half + j * step - c.Y;
            for (int i = i0; i <= i1; i++)
            {
                float x = -half + i * step - c.X;
                if (x * x + z * z > r2) continue;
                float h = heights[j * n + i];
                if (!float.IsNaN(h) && h < low) low = h;
            }
        }
        return low == float.MaxValue ? 0f : (low - r.BaseM) * r.Of.Factor * r.Units;
    }

    // ---------------------------------------------------------------------------------------- building

    /// <summary>
    /// Starts a build when what is shown changed (band, region, data) and none is running; commits one that finished. The
    /// client's ground is sampled a few rows a frame first, on the main thread (the ground is the main thread's).
    /// </summary>
    private void StepBuild(float dt)
    {
        if (_job is { IsCompleted: true } done)
        {
            _job = null;
            if (done.IsCompletedSuccessfully) Commit(done.Result, _jobBand, _jobStarted);
            else GD.PushWarning($"[hologram] build failed: {done.Exception?.GetBaseException().Message}");
        }
        StepTiles();
        if (!_shown) return;
        int band = BandOf(_z);
        var p = _player();
        // the client's ground: is it still what was sampled (the player near it, the same tiles loaded)?
        if (band >= LocalFromBand && p?.Terrain != null && _sampling == null)
        {
            _sinceLocal += dt;
            bool moved = float.IsNaN(_localAt.X) || MathX.Flat(p.GlobalPosition - _localAt).Length() > 400f;
            if (moved || _sinceLocal >= LocalCheck && LocalChanged(p)) { _sinceLocal = 0; StartSampling(p); }
        }
        if (_sampling != null && p?.Terrain != null)
        {
            SampleRows(p);
            if (_sampling != null) return;
        }
        if (_job != null) return;
        bool need = _built == null || band != _builtBand || _localStale && band >= LocalFromBand;
        if (!need && _built is { } r)
        {
            // the disc's edge near the edge of what was built
            float s = Scale(_z, _builtBand);
            float reach = new Vector2(_pan.Position.X, _pan.Position.Z).Length() + _radius / s;
            need = reach > r.HalfModel * 0.97f;
        }
        if (need) StartJob(band, p);
    }

    private double _jobStarted;

    /// <summary>Terrain tiles asked for by the builds so far, the last tile wait and the last build (asked to committed), s (checks).</summary>
    public int TileRequests { get; private set; }
    public double LastTilesSeconds { get; private set; }
    public double LastBuildSeconds { get; private set; }
    /// <summary>The last lattice relief's build, asked to committed, s: what shows at once in a close band before the tiles refine it.</summary>
    public double FirstBuildSeconds { get; private set; }

    private void StartJob(int band, FootPlayer? p)
    {
        double shown = ShownM(band);
        float units = (float)(_radius / shown);
        var area = new HologramRelief.Area(_lat, _lon, shown * RegionOverShown, Grid, VerticalFactor, units, Lattice: p == null || p.Global.Body == BodyId.Earth);
        HologramRelief.LocalHeights? local = band >= LocalFromBand && _local != null && p?.Origin is { } origin ? Fit(_local, area, p, origin) : null;
        _localStale = false;
        _jobBand = band;
        _jobStarted = RealClock.Now;
        // the lattice's relief at once; in the close bands the terrain tiles' refine it when they have come (PhoneHologram.Tiles.cs)
        _job = Task.Run(() => HologramRelief.Build(area, local));
        CancelTiles();
        if (band >= FineFromBand && area.Lattice && p?.Terrain?.Content is { } tiles)
            // the disc and a little round it (the rest of the built square is for panning; the lattice stands there)
            StartTiles(tiles, HologramRelief.TilesOf(area, shown * 1.05), band, area, local);
    }

    private void Commit(HologramRelief r, int band, double asked)
    {
        _built = r;
        _builtBand = band;
        _relief.Mesh = r.ToMesh();
        Builds++;
        _mat.SetShaderParameter(ContourP, Contours[band]);
        SetHeights(_mat, r);
        _discShown = new Vector3(float.NaN, 0, 0);
        ApplyView();
        LastBuildSeconds = RealClock.Now - asked;
        if (r.FineNodes == 0) FirstBuildSeconds = LastBuildSeconds;
        GD.Print($"[hologram] built band {band}: {r.Grid}x{r.Grid}, {r.LocalNodes} nodes of the client's ground, {r.FineNodes} of the terrain tiles, {LastBuildSeconds * 1000:F0} ms (#{Builds})");
    }

    /// <summary>Forces the next frame to build again (checks: the factor changed).</summary>
    internal void Rebuild() => _builtBand = -2;

    private void StartSampling(FootPlayer p)
    {
        var at = p.GlobalPosition;
        float half = (LocalN - 1) * LocalCell * 0.5f;
        _sampling = new HologramRelief.LocalHeights
        {
            Nodes = LocalN, Cell = LocalCell, X0 = at.X - half, Z0 = at.Z - half, H = new float[LocalN * LocalN],
            CX = at.X, CZ = at.Z, Inner = LocalInner, Outer = LocalOuter,
        };
        _sampleRow = 0;
        _localAt = at;
    }

    private void SampleRows(FootPlayer p)
    {
        var s = _sampling!;
        var ground = p.Terrain!;
        // world heights to metres above sea level: the body's own offset (the anchor frame's up is the height near the player)
        float toSea = (float)(p.Global.Alt - p.GlobalPosition.Y);
        int end = Math.Min(_sampleRow + LocalRowsPerFrame, s.Nodes);
        for (; _sampleRow < end; _sampleRow++)
            for (int i = 0; i < s.Nodes; i++)
            {
                var w = new Vector3(s.X0 + i * s.Cell, 0f, s.Z0 + _sampleRow * s.Cell);
                float h = ground.TryGetHeight(w, out float g) ? g + toSea : float.NaN;
                s.H[_sampleRow * s.Nodes + i] = h;
                if (!float.IsNaN(h)) s.Have++;
            }
        if (_sampleRow < s.Nodes) return;
        bool changed = _local == null || _local.Have != s.Have || _local.X0 != s.X0 || _local.Z0 != s.Z0;
        _local = s;
        _sampling = null;
        if (changed) _localStale = true;
    }

    /// <summary>Whether the ground loaded since the sample: the same points every tenth sample, checked again (81 queries).</summary>
    private bool LocalChanged(FootPlayer p)
    {
        if (_local is not { } l || p.Terrain is not { } ground) return true;
        for (int j = 0; j < l.Nodes; j += 10)
            for (int i = 0; i < l.Nodes; i += 10)
            {
                bool had = !float.IsNaN(l.H[j * l.Nodes + i]);
                bool has = ground.TryGetHeight(new Vector3(l.X0 + i * l.Cell, 0f, l.Z0 + j * l.Cell), out _);
                if (had != has) return true;
            }
        return false;
    }

    /// <summary>The sampled ground with the affine from this area's map metres to the world (three points through the real conversions).</summary>
    private static HologramRelief.LocalHeights Fit(HologramRelief.LocalHeights s, HologramRelief.Area area, FootPlayer p, WorldOrigin origin)
    {
        var proj = new MapProjection(area.LatDeg, area.LonDeg);
        double alt = p.Global.Geodetic.H;
        Vector3 World(double x, double y)
        {
            var (lat, lon) = proj.Inverse(x, y);
            return origin.ToWorld(GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(lat, lon, alt))));
        }
        // fitted about the sample's centre, where it matters
        var (cx, cy) = proj.Forward(origin.ToGlobal(new Vector3(s.CX, p.GlobalPosition.Y, s.CZ)).Ecef);
        const double d = 1000;
        var o = World(cx, cy);
        var ex = World(cx + d, cy);
        var ny = World(cx, cy + d);
        double a11 = (ex.X - o.X) / d, a21 = (ex.Z - o.Z) / d, a12 = (ny.X - o.X) / d, a22 = (ny.Z - o.Z) / d;
        return new HologramRelief.LocalHeights
        {
            Nodes = s.Nodes, Cell = s.Cell, X0 = s.X0, Z0 = s.Z0, H = s.H, Have = s.Have,
            CX = s.CX, CZ = s.CZ, Inner = s.Inner, Outer = s.Outer,
            A11 = a11, A12 = a12, A21 = a21, A22 = a22,
            Wx = o.X - a11 * cx - a12 * cy, Wz = o.Z - a21 * cx - a22 * cy,
        };
    }

    // ---------------------------------------------------------------------------------------- markers

    private void ScanPeers()
    {
        _sincePeers = 0;
        if (!IsInsideTree()) return;
        PhoneMap.FindPeers(GetTree(), _chat(), _peerBodies, _peerNames);
        _markersDirty = true;
    }

    /// <summary>The markers' data from the player, the other players and the map's overlays (a few times a second, not per frame).</summary>
    private void CollectMarkers()
    {
        _sinceMarkers = 0;
        _markersDirty = true;
        _markerData.Clear();
        for (int i = 0; i < _peerBodies.Count; i++)
        {
            var body = _peerBodies[i];
            if (!IsInstanceValid(body) || !body.IsInsideTree()) continue;
            _markerData.Add(new MapMarker(MapMarkerKind.Friend, body.Global, _peerNames[i], FriendBlue));
        }
        AdventureMap.CollectMarkers(_markerData);
        while (_markerNodes.Count < _markerData.Count)
        {
            var m = new Marker(MapMarkerKind.Pin, isMe: false);
            _markerNodes.Add(m);
            _marks.AddChild(m);
        }
        for (int i = 0; i < _markerNodes.Count; i++)
        {
            if (i >= _markerData.Count) { _markerNodes[i].Hidden = true; continue; }
            var d = _markerData[i];
            _markerNodes[i].Hidden = false;
            _markerNodes[i].Set(d.Kind, d.At, d.Label, d.Colour);
        }
        if (_player() is { } p) _me.Set(MapMarkerKind.Friend, p.Global, "You", UiTheme.Amber);
    }

    private static readonly Color FriendBlue = new(0.36f, 0.66f, 1f);

    /// <summary>Puts every marker on the relief where its place is (when the view or the data changed).</summary>
    private void PlaceMarkers()
    {
        _markersDirty = false;
        if (_built is not { } r) return;
        float s = _zoom.Scale.X;
        var pan = _pan.Position;
        foreach (var node in _markerNodes)
        {
            if (node.Hidden) { node.Visible = false; continue; }
            Place(node, r, node.At, s, pan);
        }
        if (_player() is { } p)
        {
            Place(_me, r, _me.At, s, pan);
            // the arrow points the body's way, in the relief's turned frame
            float yaw = p.GlobalRotation.Y - _yaw;
            if (!Mathf.IsEqualApprox(_me.Rotation.Y, yaw)) _me.Rotation = new Vector3(0f, yaw, 0f);
        }
        if (_selected is { } sel)
        {
            var at = ModelOf(r, sel.At);
            float y = r.ModelYAt(at.X, at.Y);
            _selRing.Position = new Vector3((at.X + pan.X) * s, (y + pan.Y) * s + 0.002f, (at.Y + pan.Z) * s);
        }
    }

    /// <summary>A marker on the ground under its place, in the turned frame (not scaled: it keeps its size at any zoom); hidden off the disc.</summary>
    private void Place(Marker node, HologramRelief r, GlobalPos at, float s, Vector3 pan)
    {
        var m = ModelOf(r, at);
        var p = new Vector3((m.X + pan.X) * s, 0f, (m.Y + pan.Z) * s);
        bool inside = p.X * p.X + p.Z * p.Z <= _radius * _radius;
        node.Visible = inside;
        if (!inside) return;
        p.Y = (r.ModelYAt(m.X, m.Y) + pan.Y) * s;
        if (!node.Position.IsEqualApprox(p)) node.Position = p;
    }

    /// <summary>
    /// Where a marker stands, read back from its node (in map metres east and north of the hologram's centre): what a check
    /// compares with the flat map's own projection of its place. Null when it is off the disc or nothing is built.
    /// </summary>
    internal (double X, double Y)? MarkerOffset(Marker node)
    {
        if (_built is not { } r || !node.Visible) return null;
        float s = _zoom.Scale.X;
        var pan = _pan.Position;
        var (x, y) = r.MapOfModel(node.Position.X / s - pan.X, node.Position.Z / s - pan.Z);
        var (cx, cy) = r.Projection.Forward(_lat, _lon);
        return (x - cx, y - cy);
    }

    /// <summary>A place on the relief, in the world (on its ground, as the hologram stands now), or null off the disc.</summary>
    internal Vector3? WorldOf(GlobalPos at)
    {
        if (_built is not { } r) return null;
        var m = ModelOf(r, at);
        float s = _zoom.Scale.X;
        var pan = _pan.Position;
        if (new Vector2((m.X + pan.X) * s, (m.Y + pan.Z) * s).Length() > _radius) return null;
        return _pan.ToGlobal(new Vector3(m.X, r.ModelYAt(m.X, m.Y), m.Y));
    }
}
