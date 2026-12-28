using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Terrain.Earth;

namespace UnitSport.Concert;

/// <summary>
/// A concert's broadcast cameras (#885): the rigs a crew rigs (<see cref="CameraRig"/>: a long lens at
/// front of house, a dolly on rails in the pit, a track down the side of the pitch, a wire cam on four
/// cables from the roof, a jib, a Steadicam on stage, a crowd camera, two wides, a drone, the artist's
/// point of view), each drawn as its kit (the rails, the cables, the arm, the rotors) and moving on its
/// own from the clock until a player operates it. The program is the camera on air: held by the show's
/// operator (<see cref="LightDesk.Camera"/>) or cut by the auto-director on the music, the same cut on
/// every peer, favouring a camera somebody operates.
///
/// <para>
/// Renders, each only while something shows it: a small one (the Concert screens setting, 256 to
/// 1024 wide, nearest; <c>/concert imag</c> overrides it for the run) for the screens' camera clip (IMAG), the program (1280 x 720) for the program view and NDI, and this player's
/// viewfinder while operating a camera. SubViewports sharing the world, as the wall mirrors are.
/// </para>
/// </summary>
public partial class ConcertCameras : Node3D
{
    public static string[] Names => CameraRig.Names;

    private readonly StagePlan _plan;
    private readonly LightDesk _desk;
    private List<CameraRig> _rigs = new();
    private SubViewport _imag = null!, _program = null!, _finder = null!;
    private Camera3D _imagCam = null!, _programCam = null!, _finderCam = null!;
    private Node3D[] _bodies = Array.Empty<Node3D>();
    private MeshInstance3D[][] _cables = Array.Empty<MeshInstance3D[]>();
    private MeshInstance3D[] _arms = Array.Empty<MeshInstance3D>();
    /// <summary>A dolly's carriage (its deck, wheels and column): upright and along its rails, never turned with the camera's look.</summary>
    private Node3D?[] _dollies = Array.Empty<Node3D?>();
    private StandardMaterial3D _kit = null!;

    public IReadOnlyList<CameraRig> Rigs => _rigs;
    /// <summary>The camera on air now, and whether the operator holds it there.</summary>
    public int OnAir { get; private set; }
    public bool Manual => _desk.Camera >= 0;
    /// <summary>The camera this player operates, or -1.</summary>
    public int Operating { get; set; } = -1;

    public bool ImagWanted { get; set; }
    /// <summary>Whether anybody gets a picture or sees the stage (the rig's say): unwatched, no sight rays are cast and no operator is posed.</summary>
    public bool Watched { get; set; } = true;
    /// <summary><c>/concert imag &lt;width&gt;</c>: this run's IMAG width over the setting, 0 to follow it (#996).</summary>
    public static int ImagOverride;
    public static int ImagWidth => ImagOverride > 0 ? ImagOverride : Core.GameSettings.Current.ConcertScreenWidth;
    private static Vector2I ImagSize => new(ImagWidth, ImagWidth * 9 / 16);
    public static int ProgramWanted;
    /// <summary>The program and IMAG feeds draw every frame: for a probe that reads them after a few frames (#3115).</summary>
    public static bool EveryFrame;
    /// <summary><see cref="RealClock"/> time the feeds' 1/30 s slots count from: a recording's start, so each of its slots gets one picture.</summary>
    public static double FeedPhase;
    private int _imagSlot = -1, _programSlot = -1;
    private double _askedAt = -1, _drawnAt = -1;
    private int _askedFrame, _imagFrame;

    /// <summary>
    /// The <see cref="RealClock"/> time the program's picture now in <see cref="ProgramTexture"/> was asked for, -1 with none
    /// drawn (#3115). One asked this frame is drawn at its end: it counts from the next.
    /// </summary>
    public double ProgramDrawnAt
    {
        get
        {
            if (_askedAt >= 0 && Engine.GetFramesDrawn() > _askedFrame) (_drawnAt, _askedAt) = (_askedAt, -1);
            return _drawnAt;
        }
    }

    public Texture2D ImagTexture => _imag.GetTexture();
    public Texture2D ProgramTexture => _program.GetTexture();
    /// <summary>1280 x 720, or the size a recording asks for (<see cref="ConcertRecorder"/>).</summary>
    public Vector2I ProgramSize
    {
        get => _program.Size;
        set
        {
            if (_program.Size == value) return;
            _program.Size = value;
            // the picture is gone with the old size: draw at once
            (_programSlot, _askedAt, _drawnAt) = (-1, -1, -1);
        }
    }
    public Texture2D FinderTexture => _finder.GetTexture();

    /// <summary>The floor's height at a point of the stadium frame (<see cref="CameraRig.For"/>): the rigs stand on it.</summary>
    public Func<Vector2, float>? Floor { get; init; }

    /// <summary>The artists: the lead's posed head carries the artist POV, and the cameras on the artist follow it (#2059).</summary>
    public ConcertPerformers? Performers { get; init; }

    /// <summary>Where the lead artist is now (their upper chest, smoothed; stadium frame), null until posed: the cameras on the artist aim there.</summary>
    public Vector3? ArtistAt => _artistAt;
    private Vector3? _artistAt;
    private double _lastT = double.NaN;
    private bool _mounted;
    private double _clock;

    public ConcertCameras(StagePlan plan, LightDesk desk)
    {
        _plan = plan;
        _desk = desk;
        Name = "Cameras";
    }

    public ConcertCameras() : this(null!, null!) { }

    public override void _Ready()
    {
        _rigs = CameraRig.For(_plan, Floor, () => _artistAt);
        (_imag, _imagCam) = Port("Imag", ImagSize);
        // the screens' feed sees the bowl, not the country: a second render of the whole world cost as much as the concert
        _imagCam.Far = 450f;
        (_program, _programCam) = Port("Program", new Vector2I(1280, 720));
        (_finder, _finderCam) = Port("Viewfinder", new Vector2I(1280, 720));
        BuildKit();
        BuildShotRigs();
        BuildSteadicams();
        BuildSight();
    }

    private (SubViewport, Camera3D) Port(string name, Vector2I size)
    {
        var port = new SubViewport
        {
            Name = name, Size = size, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            HandleInputLocally = false, Msaa3D = Viewport.Msaa.Disabled,
        };
        AddChild(port);
        // near past the rig's own kit (the lens hood ends 0.55 m out, a drone's rotors 0.68 m): the
        // screens' feed never hides the body on air, and filmed the back of its hood as a black square
        // no ground shadow in the feeds (#3115): the ground's light shadow mesh went into every cascade of three more views
        var cam = new Camera3D { Name = "Camera", Near = 0.7f, Far = 3000f, CullMask = 0xFFFFFu & ~LeafLods.GroundShadowLayer };
        port.AddChild(cam);
        cam.MakeCurrent();
        return (port, cam);
    }

    // ---- the kit you see -----------------------------------------------------------------------------

    private MeshInstance3D Box(Node parent, Vector3 size, string? name = null)
    {
        var m = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = _kit, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        if (name != null) m.Name = name;
        parent.AddChild(m);
        return m;
    }

    /// <summary>A box of length 1 along its Z stretched from <paramref name="a"/> to <paramref name="b"/> (a rail, a cable): scaled along its own axis.</summary>
    public static Transform3D Span(Vector3 a, Vector3 b, float over = 1f)
    {
        var d = b - a;
        float len = Math.Max(1e-3f, d.Length());
        var dir = d / len;
        var look = Basis.LookingAt(dir, MathF.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        // Basis.Scaled scales along the parent's axes: the box grew along the world's Z, not its own
        return new Transform3D(look * Basis.FromScale(new Vector3(1, 1, len * over)), a + d / 2);
    }

    private void BuildKit()
    {
        _kit = Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = new Color(0.09f, 0.09f, 0.1f), Roughness = 0.5f });
        _bodies = new Node3D[_rigs.Count];
        _cables = new MeshInstance3D[_rigs.Count][];
        _arms = new MeshInstance3D[_rigs.Count];
        _dollies = new Node3D?[_rigs.Count];
        for (int i = 0; i < _rigs.Count; i++)
        {
            var r = _rigs[i];
            var body = new Node3D { Name = $"Cam{i + 1}" };
            AddChild(body);
            // the camera itself: a body and a lens hood, -Z forward
            _bodies[i] = body;
            if (r.Hidden) continue;
            Box(body, new Vector3(0.32f, 0.34f, 0.55f));
            Box(body, new Vector3(0.22f, 0.22f, 0.3f)).Position = new Vector3(0, 0, -0.4f);
            if (r.Kind == RigKind.Drone)
                foreach (var (x, z) in new[] { (-0.45f, -0.45f), (0.45f, -0.45f), (-0.45f, 0.45f), (0.45f, 0.45f) })
                    Box(body, new Vector3(0.45f, 0.03f, 0.45f)).Position = new Vector3(x, 0.25f, z);
            _bodies[i] = body;
            switch (r.Kind)
            {
                case RigKind.Rail:
                    BuildTrack(i, r);
                    break;
                case RigKind.Wire:
                    _cables[i] = new MeshInstance3D[4];
                    for (int c = 0; c < 4; c++) _cables[i][c] = Box(this, new Vector3(0.03f, 0.03f, 1f), $"Cam{i + 1}Cable{c}");
                    // an open air has no roof: its cables hang from four masts at the field's corners
                    if (_plan.Event.Stadium.Kind == Terrain.Stadiums.VenueKind.OpenAir)
                        foreach (var top in Anchors())
                        {
                            float foot = Floor?.Invoke(new Vector2(top.X, top.Z)) ?? 0f;
                            Box(this, new Vector3(0.5f, top.Y - foot, 0.5f), $"Cam{i + 1}Mast").Position = new Vector3(top.X, (top.Y + foot) / 2, top.Z);
                        }
                    break;
                case RigKind.Jib:
                    // its foot a hair above the deck or the pitch: never coplanar (zfight)
                    Box(this, new Vector3(0.6f, 1.8f, 0.6f)).Position = r.A + new Vector3(0, 0.915f, 0);
                    _arms[i] = Box(this, new Vector3(0.18f, 0.18f, 1f));
                    break;
                case RigKind.Fixed when r.A.Y > 2f:
                    // a tripod on its platform, upright: only the head turns
                    Box(this, new Vector3(0.08f, 1.2f, 0.08f), $"Cam{i + 1}Stand").Position = r.A + new Vector3(0, -0.75f, 0);
                    break;
            }
        }
    }

    /// <summary>
    /// A track (#2059): two rails from end to end at the rails' top (<see cref="CameraRig.Rise"/> over the floor),
    /// on a trestle when raised (legs down to the floor, a cross beam under each pair), and the dolly: its own node
    /// riding the rails, its deck <see cref="CameraRig.Carriage"/> over them on four wheels, a column up to the head.
    /// </summary>
    private void BuildTrack(int i, CameraRig r)
    {
        const float gauge = 0.35f, rail = 0.06f;
        float drop = CameraRig.Dolly + CameraRig.Carriage;
        Vector3 a = r.A - new Vector3(0, drop + rail / 2, 0), b = r.B - new Vector3(0, drop + rail / 2, 0);
        var flat = (r.B - r.A) with { Y = 0 };
        var side = flat.LengthSquared() > 1e-4f ? new Vector3(flat.Z, 0, -flat.X).Normalized() : Vector3.Right;
        for (int k = 0; k < 2; k++)
        {
            var off = side * (k == 0 ? -gauge : gauge);
            Box(this, new Vector3(rail, rail, 1f), $"Cam{i + 1}Rail{k}").Transform = Span(a + off, b + off);
        }
        if (r.Rise > 0.15f)
        {
            // the trestle: a leg pair every few metres, the floor `Rise` under the rails' top
            int bays = Math.Max(1, (int)MathF.Ceiling(flat.Length() / 3.5f));
            for (int k = 0; k <= bays; k++)
            {
                var top = a.Lerp(b, (float)k / bays) - new Vector3(0, rail / 2, 0);
                var beam = Box(this, new Vector3(2 * gauge + 0.3f, 0.1f, 0.1f));
                beam.Transform = new Transform3D(Basis.LookingAt(flat.Normalized(), Vector3.Up), top - new Vector3(0, 0.05f, 0));
                foreach (float s in new[] { -1f, 1f })
                    Box(this, new Vector3(0.08f, r.Rise - 0.1f, 0.08f)).Position = top + side * (s * (gauge + 0.1f)) - new Vector3(0, 0.1f + (r.Rise - 0.1f) / 2, 0);
            }
        }
        // the dolly, its origin at the lens: the deck's top Dolly under it, the wheels on the rails' top
        var dolly = new Node3D { Name = $"Cam{i + 1}Dolly" };
        AddChild(dolly);
        Box(dolly, new Vector3(2 * gauge + 0.3f, 0.12f, 1.2f)).Position = new Vector3(0, -CameraRig.Dolly - 0.06f, 0);
        foreach (float x in new[] { -gauge, gauge })
            foreach (float z in new[] { -0.45f, 0.45f })
                Box(dolly, new Vector3(0.08f, CameraRig.Carriage - 0.12f, 0.16f)).Position = new Vector3(x, -drop + (CameraRig.Carriage - 0.12f) / 2, z);
        // the column from the deck up to the head's underside
        float column = CameraRig.Dolly - 0.17f;
        Box(dolly, new Vector3(0.1f, column, 0.1f)).Position = new Vector3(0, -CameraRig.Dolly + column / 2, 0);
        _dollies[i] = dolly;
    }

    /// <summary>The wire cam's four cables run from the roof's inner corners, at its underside (an open air's: its masts' tops).</summary>
    public Vector3[] Anchors()
    {
        var s = _plan.Event.Stadium;
        float u = s.FrontHalfU + s.RoofInset, v = s.FrontHalfV + s.RoofInset, y = s.RoofInner - s.RoofThickness;
        return new[] { new Vector3(-u, y, -v), new Vector3(u, y, -v), new Vector3(u, y, v), new Vector3(-u, y, v) };
    }

    private Vector3[]? _anchors;

    private void PlaceKit()
    {
        _anchors ??= Anchors();
        for (int i = 0; i < _rigs.Count; i++)
        {
            var r = _rigs[i];
            var at = r.Position;
            // a fixed camera on a stand keeps its stand upright: only its head turns
            _bodies[i].Transform = new Transform3D(r.Basis, at);
            // a dolly stays upright along its rails and rides them with the lens
            if (_dollies[i] is { } dolly)
            {
                var flat = (r.B - r.A) with { Y = 0 };
                dolly.Transform = new Transform3D(flat.LengthSquared() > 1e-4f ? Basis.LookingAt(flat.Normalized(), Vector3.Up) : Basis.Identity, at);
            }
            if (_cables[i] is { } cables)
                for (int c = 0; c < 4; c++)
                    cables[c].Transform = Span(_anchors[c], at);
            if (_arms[i] is { } arm)
            {
                // the arm runs on past the pivot as its counterweight: from 0.3 of it behind to the head
                var pivot = r.A + new Vector3(0, 1.8f, 0);
                arm.Transform = Span(pivot - (at - pivot) * 0.3f, at);
            }
        }
    }

    /// <summary>
    /// Whether a rig's lens has its own body, dolly or arm in its picture (not the cables it hangs from), past the feeds' near plane (for the checks): points
    /// through each of its boxes' volumes against the lens's view.
    /// </summary>
    internal bool SeesOwnKit(int i)
    {
        var r = _rigs[i];
        if (r.Hidden) return false;
        var into = (GlobalTransform * new Transform3D(r.Basis, r.Position)).AffineInverse();
        float tall = MathF.Tan(Mathf.DegToRad(r.Fov) / 2f), wide = tall * 16f / 9f;
        bool Seen(MeshInstance3D m)
        {
            var box = m.GetAabb();
            var at = into * m.GlobalTransform;
            for (int x = 0; x <= 2; x++)
                for (int y = 0; y <= 2; y++)
                    for (int z = 0; z <= 20; z++)
                    {
                        var p = at * (box.Position + box.Size * new Vector3(x / 2f, y / 2f, z / 20f));
                        if (p.Z < -0.7f && MathF.Abs(p.X) < -p.Z * wide && MathF.Abs(p.Y) < -p.Z * tall) return true;
                    }
            return false;
        }
        foreach (var n in _bodies[i].GetChildren().Concat(_dollies[i]?.GetChildren() ?? new()))
            if (n is MeshInstance3D m && Seen(m)) return true;
        return _arms[i] is { } arm && Seen(arm);
    }

    // ---- who is on air -------------------------------------------------------------------------------

    /// <summary>The song, for the director: which part is sung, how it feels (set by <see cref="ConcertRig"/>).</summary>
    public ConcertMusic? Music { get; set; }

    /// <summary>A guest on the stage and how much the show has picked them out, 0..1 (#2501, <see cref="ConcertGuest"/>); where they stand, stadium frame, their feet.</summary>
    public Vector3? GuestAt { get; set; }
    public float GuestAttention { get; set; }
    /// <summary>The guest's peer: somebody who works one of the cameras never widens a shot (#2597).</summary>
    public long GuestPeer { get; set; }

    private bool GuestWorksACamera()
    {
        if (GuestPeer != 0)
            foreach (var r in _rigs)
                if (r.Operator == GuestPeer) return true;
        return false;
    }

    /// <summary>The shot on air, and whether the singer leads it (the lead is singing through this cut).</summary>
    public Shot OnAirShot { get; private set; }
    public bool SingerLed { get; private set; }

    /// <summary>Whether the camera on air has a stage screen in its picture (#2597): a grid of points over each screen's face.</summary>
    public bool ScreenInFrame()
    {
        var r = _rigs[OnAir];
        var into = new Transform3D(r.Basis, r.Position).AffineInverse();
        float tall = MathF.Tan(Mathf.DegToRad(r.Fov) / 2f), wide = tall * 16f / 9f;
        foreach (var f in _plan.Patch.Fixtures)
        {
            if (f.Group != RigGroup.Screens || (r.Position - f.Position).Dot(f.Home) <= 0f) continue;
            var across = f.Home.Cross(Vector3.Up).Normalized();
            for (int x = -2; x <= 2; x++)
                for (int y = -1; y <= 1; y++)
                {
                    var p = into * (f.Position + across * (x * f.ScreenSize.X / 4f) + Vector3.Up * (y * f.ScreenSize.Y / 2f));
                    if (p.Z < 0f && MathF.Abs(p.X) < -p.Z * wide && MathF.Abs(p.Y) < -p.Z * tall) return true;
                }
        }
        return false;
    }
    /// <summary>Bars the cut on air lasts (it changes with the section and the singer's part: the cuts are numbered again when it does), for the checks.</summary>
    internal int CutBars { get; private set; }
    /// <summary>A shot held on air whatever the director says (a check's: <c>--concertstagecheck</c>); null lets it direct.</summary>
    internal Shot? Forced { get; set; }
    /// <summary>Whether a forced shot puts the cameras there at once, as a check's picture wants; off, they travel to it as to any cut.</summary>
    internal bool ForcedSnaps { get; set; } = true;
    /// <summary>The technique a forced shot is filmed with: locked on the subject unless a check asks for another.</summary>
    internal Technique ForcedTechnique { get; set; } = Technique.LockedOn;
    /// <summary>The technique of the cut on air (#2597).</summary>
    public Technique OnAirTechnique { get; private set; }
    private RigTraits[] _traits = Array.Empty<RigTraits>();

    private ShotRigs _shotRigs = new();
    private Vector3 _leadMark;
    /// <summary>The way the lead faces now, flat, smoothed: what a shot of them is framed from the front of (for the checks).</summary>
    internal Vector3 LeadFace => _leadFace;
    private Vector3 _stageRight = Vector3.Right;

    /// <summary>The lead's smoothed place, or their mark on the deck before they are posed.</summary>
    public Vector3 LeadAt => _artistAt ?? _leadMark;

    /// <summary>What each rig can do for the director: how close it can frame the lead with its tightest shot lens, from where it can stand, and whether it can do it from the front.</summary>
    private void BuildShotRigs()
    {
        int n = _rigs.Count;
        _shotRigs = new ShotRigs { Count = n, MinView = new float[n], Operated = new bool[n], Wide = new bool[n], Frontal = new bool[n], FullOk = new bool[n], Crowd = new bool[n], Off = new float[n * 3] };
        _leadMark = _rigs.FirstOrDefault(r => r.OnArtist)?.Target(0) ?? Vector3.Zero;
        _stageRight = _plan.StagePoint(1, 0, 0) - _plan.StagePoint(0, 0, 0);
        var fwd0 = _plan.StagePoint(0, 0, 1) - _plan.StagePoint(0, 0, 0);
        _leadFace0 = _leadFace = new Vector3(fwd0.X, 0f, fwd0.Z).Normalized();
        _traits = new RigTraits[n];
        for (int i = 0; i < n; i++) _traits[i] = Traits(_rigs[i], i);
        float tan = MathF.Tan(Mathf.DegToRad(CameraRig.ShotMinFov) / 2f);
        for (int i = 0; i < n; i++)
        {
            var r = _rigs[i];
            _shotRigs.Wide[i] = i is 7 or 8 or 9;
            _shotRigs.Crowd[i] = r.OnCrowd;
            if (!r.OnArtist) { _shotRigs.MinView[i] = float.PositiveInfinity; continue; }
            // from where it stands: a track's or a jib's nearest useful place, a wire cam's front arc, a fixed lens where it is
            float d = r.Kind switch
            {
                RigKind.Rail => MathF.Max(r.A.DistanceTo(_leadMark), r.B.DistanceTo(_leadMark)),
                RigKind.Jib => r.A.DistanceTo(_leadMark) + r.Arm * 0.5f,
                RigKind.Wire => WireReach,
                RigKind.Steadicam => SteadicamReach,
                _ => r.Position.DistanceTo(_leadMark),
            };
            _shotRigs.MinView[i] = 2f * d * tan;
            float best = BestAngle(r);
            _shotRigs.Frontal[i] = best <= Mathf.DegToRad(35f);
            // a lens out at the mixing desk films a whole figure through the crowd's heads: it keeps to the shots no one else can take
            _shotRigs.FullOk[i] = best <= Mathf.DegToRad(65f) && !(r.Kind == RigKind.Fixed && r.Position.DistanceTo(_leadMark) > 25f);
            // a camera whose view of the lead is mostly through another artist's back takes no close shots of them: it would film a backing singer
            if (r.Kind == RigKind.Fixed && Blocked(r) > 0.5f) _shotRigs.MinView[i] = float.PositiveInfinity;
        }
    }

    /// <summary>What a rig can do for a technique, from where it stands and how far it can go: sampled along its travel.</summary>
    private RigTraits Traits(CameraRig r, int i)
    {
        float near = float.MaxValue, far = 0f, low = float.MaxValue, high = float.MinValue;
        bool side = false;
        float s0 = r.S, b0 = r.Boom;
        bool moves = r.Kind is RigKind.Rail or RigKind.Jib;
        for (int k = 0; k <= (moves ? 20 : 0); k++)
        {
            if (moves)
            {
                r.S = r.Kind == RigKind.Rail ? k / 20f : -1f + k / 10f;
                r.Boom = (k % 5) / 4f;
            }
            var p = r.Position;
            float d = Flat(p, _leadMark), off = AngleOff(_leadMark, _leadFace0, p);
            near = MathF.Min(near, d);
            far = MathF.Max(far, d);
            low = MathF.Min(low, p.Y - _leadMark.Y);
            high = MathF.Max(high, p.Y - _leadMark.Y);
            side |= off > Mathf.DegToRad(60f) && off < Mathf.DegToRad(120f);
        }
        r.S = s0;
        r.Boom = b0;
        bool free = r.Kind is RigKind.Wire or RigKind.Steadicam or RigKind.Drone;
        return new RigTraits(r.Kind,
            Push: free || r.Kind == RigKind.Jib || r.Kind == RigKind.Rail && far > near * 1.35f,
            Side: free || side,
            High: r.Kind is RigKind.Wire or RigKind.Jib or RigKind.Drone || high > 4f,
            Low: r.Kind == RigKind.Steadicam || r.Kind != RigKind.Drone && r.Kind != RigKind.Wire && low < 0.4f,
            WideLens: _shotRigs.Wide[i] || r.Kind is RigKind.Wire or RigKind.Drone);
    }

    /// <summary>How far, m, a wire cam keeps from the lead for a shot of them (in front, over the crowd's heads).</summary>
    private const float WireReach = 12f;
    /// <summary>...and how far a Steadicam's operator stands from them.</summary>
    private const float SteadicamReach = 2.5f;

    private Vector3 _leadFace0 = Vector3.Forward, _leadFace = Vector3.Forward;

    /// <summary>The angle, rad, between the way the lead faces and the direction from them to <paramref name="from"/>, flat.</summary>
    private static float AngleOff(Vector3 lead, Vector3 face, Vector3 from)
    {
        var d = new Vector3(from.X - lead.X, 0f, from.Z - lead.Z);
        if (d.LengthSquared() < 1e-4f) return MathF.PI;
        return MathF.Acos(Math.Clamp(d.Normalized().Dot(face), -1f, 1f));
    }

    /// <summary>The smallest angle off the lead's front from any place the rig can work from (about their rest facing).</summary>
    private float BestAngle(CameraRig r)
    {
        float best = MathF.PI, s0 = r.S, b0 = r.Boom;
        switch (r.Kind)
        {
            case RigKind.Rail:
                for (int k = 0; k <= 20; k++) { r.S = k / 20f; best = MathF.Min(best, AngleOff(_leadMark, _leadFace0, r.Position)); }
                break;
            case RigKind.Jib:
                for (int k = 0; k <= 20; k++) { r.S = -1f + k / 10f; best = MathF.Min(best, AngleOff(_leadMark, _leadFace0, r.Position)); }
                break;
            case RigKind.Wire:
            case RigKind.Steadicam:   // walks to wherever it is wanted
                best = 0f;
                break;
            default:
                best = AngleOff(_leadMark, _leadFace0, r.Position);
                break;
        }
        r.S = s0; r.Boom = b0;
        return best;
    }

    /// <summary>
    /// Where a rig that can move for a shot should stand to film <paramref name="at"/> from the front of the lead: on the ray leaving them
    /// <paramref name="arc"/> radians off the way they face. A track takes the point where the ray crosses it, a jib the swing that
    /// comes nearest, a wire cam a place 12 m out on the ray; a fixed lens or a Steadicam stays (its capability decided the pick).
    /// </summary>
    private void Place(CameraRig r, Vector3 at, float arc, bool onLead)
    {
        // a shot of the lead is taken from where they face; a shot of the guest or of the two of them, from the front of the stage
        var dir = (onLead ? Front(_shotFace) : _leadFace0).Rotated(Vector3.Up, arc);
        r.ShotMove = r.Kind is RigKind.Rail or RigKind.Jib or RigKind.Wire;
        if (r.ShotMove) Stand(r, at, dir);
    }

    /// <summary>
    /// The side a shot of a lead facing <paramref name="face"/> is taken from: their own, but never further round than 35 degrees off the stage's front
    /// (a camera on the rail or the wire could not follow a lead turned to a guest further, and from there a three-quarter face is still seen).
    /// </summary>
    private Vector3 Front(Vector3 face)
    {
        float turn = MathF.Atan2(_leadFace0.X * face.Z - _leadFace0.Z * face.X, _leadFace0.Dot(face));
        return _leadFace0.Rotated(Vector3.Up, Math.Clamp(-turn, -0.61f, 0.61f));
    }

    /// <summary>A moving rig's <see cref="CameraRig.ShotS"/>, boom or place for a shot of <paramref name="at"/> from <paramref name="dir"/>.</summary>
    private static void Stand(CameraRig r, Vector3 at, Vector3 dir)
    {
        switch (r.Kind)
        {
            case RigKind.Rail:
                {
                    float ex = r.B.X - r.A.X, ez = r.B.Z - r.A.Z;
                    float den = ex * dir.Z - ez * dir.X;
                    float u = MathF.Abs(den) < 1e-4f ? 0.5f : ((at.X - r.A.X) * dir.Z - (at.Z - r.A.Z) * dir.X) / den;
                    r.ShotS = Math.Clamp(u, 0f, 1f);
                    break;
                }
            case RigKind.Jib:
                {
                    float s0 = r.S, b0 = r.Boom, bestErr = float.MaxValue, bestS = 0f;
                    r.Boom = 0.4f;
                    for (int k = 0; k <= 40; k++)
                    {
                        r.S = -1f + k / 20f;
                        var p = r.Position;
                        var d = new Vector3(p.X - at.X, 0f, p.Z - at.Z);
                        if (d.LengthSquared() < 1f) continue;
                        float err = MathF.Acos(Math.Clamp(d.Normalized().Dot(dir), -1f, 1f));
                        if (err < bestErr) { bestErr = err; bestS = r.S; }
                    }
                    r.S = s0; r.Boom = b0;
                    r.ShotS = bestS;
                    r.ShotBoom = 0.4f;
                    break;
                }
            case RigKind.Wire:
                r.ShotP = new Vector3(at.X + dir.X * WireReach, at.Y + 0.8f, at.Z + dir.Z * WireReach);
                break;
        }
    }

    /// <summary>How a shot on the singer stands now, as a camera sees it: for <c>--concertstagecheck</c>, which asserts them.</summary>
    internal readonly record struct ShotReading(float AngleDeg, float NdcX, float NdcY, float FovDeg, bool Covered, float LeadSize, float OtherSize);

    /// <summary>
    /// Reads the shot on air: the angle between the way the lead's face looks (the head bone) and the direction to the camera, where the lead's
    /// head falls in the frame (-1..1 each way), whether another artist nearer the camera covers them, and how tall the lead's and the
    /// biggest other artist's heads are on screen (fractions of the frame). False when no close shot of the lead is on air.
    /// </summary>
    internal bool Read(out ShotReading reading)
    {
        reading = default;
        var shot = OnAirShot;
        if (!(shot.OnLead || shot.Kind == ShotKind.TwoShot) || Performers?.Lead is not { HasHead: true } lead || !lead.IsInsideTree()) return false;
        var r = _rigs[Math.Clamp(shot.Cam, 0, _rigs.Count - 1)];
        var head = GlobalTransform.AffineInverse() * lead.GlobalTransform * lead.HeadPose;
        float len = head.Basis.Y.Length();
        var up = head.Basis.Y / Math.Max(1e-4f, len);
        var fwd = -head.Basis.Z.Normalized();
        var face = head.Origin + up * (len * 0.55f);
        var cam = r.Position;
        var toCam = new Vector3(cam.X - face.X, 0f, cam.Z - face.Z);
        var flat = new Vector3(fwd.X, 0f, fwd.Z);
        if (toCam.LengthSquared() < 1e-4f || flat.LengthSquared() < 1e-4f) return false;
        float angle = Mathf.RadToDeg(MathF.Acos(Math.Clamp(toCam.Normalized().Dot(flat.Normalized()), -1f, 1f)));
        float tanV = MathF.Tan(Mathf.DegToRad(r.Fov) / 2f), tanH = tanV * 16f / 9f;
        var local = r.Basis.Inverse() * (face - cam);
        if (local.Z >= -0.1f) return false;
        float nx = local.X / -local.Z / tanH, ny = local.Y / -local.Z / tanV;
        float dl = -local.Z, leadSize = 0.28f / (dl * tanV * 2f);
        bool covered = false;
        float biggest = 0f;
        var marks = Marks();
        for (int k = 1; k < marks.Count; k++)
        {
            var chest = marks[k] + new Vector3(0f, 1.3f, 0f);
            var lo = r.Basis.Inverse() * (chest - cam);
            if (lo.Z >= -0.1f) continue;
            float d = -lo.Z, ox = lo.X / d / tanH, oy = lo.Y / d / tanV;
            float size = 0.28f / (d * tanV * 2f);
            bool inFrame = MathF.Abs(ox) < 1f && MathF.Abs(oy) < 1.2f;
            if (inFrame) biggest = MathF.Max(biggest, size);
            // nearer than the lead and across them: their body (0.35 m each side) meets the lead's head
            if (d < dl && MathF.Abs(ox - nx) < (0.35f / (d * tanH) + 0.15f / (dl * tanH)) * 0.85f) covered = true;
        }
        // and by what has no artist's mark: a fixture's body, a camera, the stage (#2597)
        covered |= Blocked(shot);
        reading = new ShotReading(angle, nx, ny, r.Fov, covered, leadSize, biggest);
        return true;
    }

    /// <summary>
    /// What is wrong with a face or a bust of the lead on air, or null (for the checks): their eyes or the top of their head out of the
    /// frame, something across their eyes, or the camera behind their head.
    /// </summary>
    internal string? HeadLost()
    {
        var shot = OnAirShot;
        if (shot.Kind is not (ShotKind.Face or ShotKind.Bust) || Performers?.Lead is not { HasHead: true } lead || !lead.IsInsideTree()) return null;
        var r = _rigs[OnAir];
        if (r.Kind == RigKind.Head || r.Operator != 0) return null;
        return LostBy(OnAir);
    }

    /// <summary>What has taken the lead's head from a rig's picture, or null: out of the frame, hidden, or turned away.</summary>
    private string? LostBy(int cam)
    {
        if (Performers?.Lead is not { HasHead: true } lead || !lead.IsInsideTree()) return null;
        var r = _rigs[cam];
        if (HeadOff(r) is { } off) return off;
        var head = GlobalTransform.AffineInverse() * lead.GlobalTransform * lead.HeadPose;
        float len = head.Basis.Y.Length();
        var eyes = head.Origin + head.Basis.Y / Math.Max(1e-4f, len) * (len * 0.55f);
        var lens = r.Position;
        Balls(cam);
        if (Hidden(lens, eyes)) return "hidden";
        var fwd = -head.Basis.Z.Normalized();
        return AngleOff(eyes, new Vector3(fwd.X, 0f, fwd.Z).Normalized(), lens) > Mathf.DegToRad(100f) ? "from behind" : null;
    }

    /// <summary>Whether a rig's picture, as it stands, lacks the lead's eyes or the top of their head: which, or null.</summary>
    private string? HeadOff(CameraRig r)
    {
        if (Performers?.Lead is not { HasHead: true } lead || !lead.IsInsideTree()) return null;
        var head = GlobalTransform.AffineInverse() * lead.GlobalTransform * lead.HeadPose;
        float len = head.Basis.Y.Length();
        var up = head.Basis.Y / Math.Max(1e-4f, len);
        var into = new Transform3D(r.Basis, r.Position).AffineInverse();
        float tall = MathF.Tan(Mathf.DegToRad(r.Fov) / 2f), wide = tall * 16f / 9f;
        bool Out(Vector3 p)
        {
            var l = into * p;
            return l.Z >= -CameraSight.Near || MathF.Abs(l.X) > -l.Z * wide || MathF.Abs(l.Y) > -l.Z * tall;
        }
        return Out(head.Origin + up * (len * 0.55f)) ? "out of frame" : Out(head.Origin + up * (len * 0.95f)) ? "cropped" : null;
    }

    private static readonly float[] RailSamples = { 0f, 0.25f, 0.5f, 0.75f, 1f }, JibSamples = { -0.8f, -0.4f, 0f, 0.4f, 0.8f }, OneSample = { 0f };

    /// <summary>The share, 0..1, of the places a rig works from from which another artist stands in the way of the lead (a flat check over the deck).</summary>
    private float Blocked(CameraRig r)
    {
        var marks = Marks();
        if (marks.Count < 2) return 0f;
        float[] samples = r.Kind == RigKind.Rail ? RailSamples : r.Kind == RigKind.Jib ? JibSamples : OneSample;
        int blocked = 0, n = 0;
        float s0 = r.S;
        foreach (float s in samples)
        {
            var from = r.A;
            if (r.Kind is RigKind.Rail or RigKind.Jib) { r.S = s; from = r.Position; }
            n++;
            var a = new Vector2(from.X, from.Z);
            var b = new Vector2(_leadMark.X, _leadMark.Z);
            var ab = b - a;
            float len2 = Math.Max(1e-4f, ab.LengthSquared());
            for (int k = 1; k < marks.Count; k++)
            {
                var m = new Vector2(marks[k].X, marks[k].Z);
                if (m.DistanceTo(b) < 1f) continue;
                float t = Math.Clamp((m - a).Dot(ab) / len2, 0f, 1f);
                if (m.DistanceTo(a + ab * t) < 0.6f && t < 1f) { blocked++; break; }
            }
        }
        r.S = s0;
        return n == 0 ? 0f : blocked / (float)n;
    }

    /// <summary>Whether the lead is singing through the cut that holds <paramref name="beat"/> + <paramref name="ahead"/> (beats): the song is sung enough and a 2-bar block of it mostly.</summary>
    private bool Led(VocalMap map, CdInfo? song, double songT, float beat, float ahead)
    {
        if (song == null || songT < 0 || song.Bpm < 1f || _desk.Section is ShowSection.Blackout or ShowSection.WalkIn) return false;
        double spb = 60.0 / song.Bpm;
        float block = MathF.Floor((beat + ahead) / 8f) * 8f;
        double t0 = songT + (block - beat) * spb;
        return ShotPicker.IsSingerLed(map.SongShare, map.Share(t0, t0 + 8 * spb));
    }

    /// <summary>
    /// The director's picks over a whole song, a cut at a time with no camera moved (<c>--concertstagecheck --stagetally</c>): how often each rig, framing and
    /// technique is taken.
    /// </summary>
    internal List<(Shot Shot, Technique How)> Tally(CdInfo song)
    {
        var picks = new List<(Shot, Technique)>();
        var map = VocalMaps.For(song);
        uint seed = (uint)_plan.Event.Seed;
        (int Cut, int Bars) last = (int.MinValue, 0);
        for (double t = song.BeatOffset; t < song.Duration; t += 60.0 / song.Bpm)
        {
            float beat = (float)((t - song.BeatOffset) * song.Bpm / 60.0 - (song.Analysis?.Downbeat ?? 0));
            var section = CdAnalysisRuntime.SectionAt(song, t, out _) switch
            {
                SectionKind.Calm => ShowSection.Calm, SectionKind.Peak => ShowSection.Peak, SectionKind.Chorus => ShowSection.Chorus, _ => ShowSection.Groove,
            };
            var feel = SongMoodReader.SectionFeel(song, t);
            bool led = Led(map, song, t, beat, 0f);
            int bars = ShotPicker.Bars(section, feel, led);
            int cut = (int)MathF.Floor(beat / 4f / bars);
            if ((cut, bars) == last) continue;
            last = (cut, bars);
            PlanFor(song, t, beat);
            // the song's own plan: this peer's lead may still be walking in from between songs
            _planned = Performers?.PlanFor(song);
            var shot = PickCut(cut, bars, seed, section, led, feel, 0f);
            picks.Add((shot, ShotGrammar.Pick(cut, seed, section, feel, shot.Kind, _traits[Math.Clamp(shot.Cam, 0, _rigs.Count - 1)], bars * 4f)));
        }
        return picks;
    }

    /// <summary>Where a shot looks and how tall a view it keeps there, <paramref name="progress"/> 0..1 through its cut: a slow drift to one side and a slow push in.</summary>
    private Vector3 Subject(in Shot s, float progress, out float view)
    {
        var lead = _shotLead;
        var drift = _stageRight.Normalized() * (s.Side * 0.4f * (progress - 0.5f));
        view = s.View;
        switch (s.Kind)
        {
            case ShotKind.Guest when GuestAt is { } g:
                view *= 1f - 0.12f * progress;
                return g + new Vector3(0, 1.3f, 0) + drift;
            case ShotKind.TwoShot when GuestAt is { } g:
                var mid = (lead + g + new Vector3(0, 1.3f, 0)) * 0.5f + new Vector3(0, 0.1f, 0);
                float sep = new Vector2(lead.X - g.X, lead.Z - g.Z).Length();
                view = Math.Clamp((sep + 2.6f) / 1.78f, s.View, 7f);
                return mid + drift;
            case ShotKind.Face:
                view *= 1f - 0.18f * progress;
                return lead + new Vector3(0, 0.27f, 0) + drift * 0.5f;
            case ShotKind.Full:
                view *= 1f - 0.08f * progress;
                return lead + new Vector3(0, -0.25f, 0) + drift;
            default:
                // a guest who left between the pick and the shot: the lead from the chest up
                view = s.Kind is ShotKind.Guest or ShotKind.TwoShot ? ShotRigsBust : s.View;
                view *= 1f - 0.15f * progress;
                return lead + new Vector3(0, 0.1f, 0) + drift;
        }
    }

    private const float ShotRigsBust = 1.25f;

    /// <summary>Who might share a shot of the lead: the other artists and the guest, refilled a frame.</summary>
    private PairOther[] _others = Array.Empty<PairOther>();

    /// <summary>
    /// A shot on the lead films whoever else is in its frame at about the lead's depth (<see cref="PairFraming"/>): another artist on the deck
    /// or the guest. The framing eases to the middle of the two and widens to hold both (<see cref="CameraRig.ShotPair"/> how much), and back
    /// to the lead alone when they step out. The test is against the shot's own framing, so widening never pulls in somebody the shot would
    /// not have shown.
    /// </summary>
    private void Pair(CameraRig r, float dt, bool snap)
    {
        var lead = _shotLead;
        var marks = Marks();
        if (_others.Length < marks.Count + 1) _others = new PairOther[marks.Count + 1];
        var up = new Vector3(0, 1.3f, 0);
        int n = 0;
        for (int k = 1; k < marks.Count; k++) _others[n++] = new PairOther((marks[k] + up).ToNumerics(), k);
        if (GuestAt is { } g) _others[n++] = new PairOther((g + up).ToNumerics(), -1, GuestWorksACamera());
        // the shot's own frame: aimed at ShotAt, the lens its ShotView gives at that distance
        var cam = r.Position;
        float dist = MathF.Max(1f, cam.DistanceTo(r.ShotAt));
        float fov = Mathf.Clamp(Mathf.RadToDeg(2f * MathF.Atan(r.ShotView / 2f / dist)), r.ShotTight, r.FovWide);
        var view = new PairView(cam.ToNumerics(), r.ShotAt.ToNumerics(), lead.ToNumerics(), MathF.Tan(Mathf.DegToRad(fov) / 2f));
        int taken = PairFraming.Choose(view, _others.AsSpan(0, n), ref r.PairState, dt, snap);
        Vector3? near = null;
        r.PairTaken = null;
        if (taken >= 0)
        {
            var chest = _others[taken].Chest;
            near = new Vector3(chest.X, chest.Y - up.Y, chest.Z);
            r.PairTaken = near;
            r.PairLeadDepth = PairFraming.DepthOf(view.Cam, view.Aim, view.Lead);
            r.PairGap = PairFraming.DepthOf(view.Cam, view.Aim, chest) - r.PairLeadDepth;
        }
        float want = near != null ? 1f : 0f;
        r.ShotPair = snap ? want : Math.Clamp(r.ShotPair + (want > r.ShotPair ? dt * 2.5f : -dt * 1.5f), 0f, 1f);
        if (near is { } found) r.PairAt = snap || r.ShotPair <= 0.05f ? found : r.PairAt.Lerp(found, 1f - MathF.Exp(-dt * 3f));
        if (r.ShotPair <= 0f) return;
        var comp = r.PairAt;
        float sep = PairFraming.Across(view.Cam, view.Aim, view.Lead, (comp + up).ToNumerics());
        float wide = Math.Clamp((sep + 2.6f) / 1.78f, r.ShotView, 7f);
        var mid = (lead + comp + up) * 0.5f + new Vector3(0, 0.1f, 0);
        float e = r.ShotPair * r.ShotPair * (3f - 2f * r.ShotPair);
        r.ShotAt = r.ShotAt.Lerp(mid, e);
        r.ShotView = Mathf.Lerp(r.ShotView, wide, e);
    }

    /// <summary>Whether a two-shot's guest is level with the lead as this camera sees them (#2597); if not it films the lead alone.</summary>
    private bool TwoLevel(CameraRig r, Vector3 guest)
    {
        var chest = guest + new Vector3(0, 1.3f, 0);
        var cam = r.Position.ToNumerics();
        var mid = ((_shotLead + chest) * 0.5f).ToNumerics();
        return r.TwoLevel = !GuestWorksACamera()
            && PairFraming.Level(PairFraming.DepthOf(cam, mid, _shotLead.ToNumerics()), PairFraming.DepthOf(cam, mid, chest.ToNumerics()), r.TwoLevel);
    }

    private readonly List<Vector3> _marks = new();
    private readonly List<Node3D> _artists = new();

    /// <summary>Where the artists stand now, the lead first (<see cref="ConcertPerformers.Marks"/> into a kept list: no allocation a frame).</summary>
    private List<Vector3> Marks()
    {
        _marks.Clear();
        if (Performers == null) return _marks;
        if (_artists.Count == 0 || !IsInstanceValid(_artists[0]))
        {
            _artists.Clear();
            for (int i = 0; i < Performers.GetChildCount(); i++)
                if (Performers.GetChild(i) is Node3D n) _artists.Add(n);
        }
        foreach (var n in _artists) _marks.Add(n.Position);
        return _marks;
    }

    /// <summary>The flat (xz) distance between two points.</summary>
    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    /// <summary>What a rig is asked to film this frame: a shot of the singer or a guest, or (Default) its own framing.</summary>
    private void Frame(CameraRig r, in Shot shot, Technique technique, float progress, float due, float dt, bool snap)
    {
        Foresee(due);
        var given = shot;
        if (shot.Kind is ShotKind.Pair or ShotKind.PairClose)
        {
            if (FramePair(r, shot)) return;
            // the duet over between the pick and the shot: the lead from the chest up
            given = shot with { Kind = ShotKind.Bust };
        }
        float side = given.Side != 0f ? given.Side : (given.Cam & 1) == 0 ? 1f : -1f;
        // a camera that cannot go round goes the way it already stands
        if (technique == Technique.Profile && r.Kind is RigKind.Fixed or RigKind.Rail or RigKind.Jib)
            side = _leadFace0.Cross(r.Position - _shotLead).Y >= 0f ? 1f : -1f;
        r.Style = given.Cam < 0 ? TechniqueMove.None : ShotGrammar.At(technique, progress, side, given.Kind, _clock);
        bool still = technique is Technique.LockedOn or Technique.CentralFraming or Technique.Tableau or Technique.FourthWall;
        if (given.Kind == ShotKind.Default)
        {
            r.ShotBlend = r.ShotPair = 0f;
            r.PairState = default;
            r.TwoLevel = false;
            r.ShotMove = false;
            return;
        }
        // a two-given only of two at about the same depth from this camera; else a single of the lead
        bool single = given.Kind == ShotKind.TwoShot && GuestAt is { } two && !TwoLevel(r, two);
        if (given.Kind != ShotKind.TwoShot) r.TwoLevel = false;
        var filmed = single ? given with { Kind = ShotKind.Bust } : shot;
        r.ShotAt = Subject(still ? filmed with { Side = 0f } : filmed, still ? 0f : progress, out float view);
        r.ShotView = view;
        r.ShotBlend = 1f;
        // a slow arc across the front: a sweep of up to 20 degrees (12 for a face) over the cut, the way it starts by the given's side
        float sweep = Mathf.DegToRad(filmed.Kind == ShotKind.Face ? 12f : 20f);
        bool pair = filmed.Kind is ShotKind.Guest or ShotKind.TwoShot && GuestAt != null;
        Place(r, pair ? GuestAt!.Value + new Vector3(0, 1.3f, 0) : _shotLead, still ? 0f : sweep * given.Side * (1f - 2f * progress), onLead: !pair);
        // somebody else in the frame with the lead: the given widens to film the two of them
        if (given.OnLead) Pair(r, dt, snap);
        else (r.ShotPair, r.PairState) = (0f, default);
    }

    /// <summary>
    /// The auto-director (#885, #2501): the camera and the framing on air, the same on every peer from the shared beat, the song's own time
    /// and its vocal lane. While the lead sings (<see cref="ShotPicker"/>) the cuts are on them, closer and steadier for a tender song, and a
    /// guest on the stage takes a share; otherwise round the cameras on the show. The two cuts after are prepared while this one runs: their cameras set off for
    /// the next framing as early as they can (#2597), and one still on its way at its cut is simply a moving shot. A camera somebody operates
    /// is never reframed or taken.
    /// </summary>
    private void Direct(float dt, bool snap)
    {
        int n = _rigs.Count;
        for (int i = 0; i < n; i++) _shotRigs.Operated[i] = _rigs[i].Operator != 0;
        var none = new Shot(-1, ShotKind.Default, 0f);
        Shot now, next = none, after = none;
        Technique how = Technique.LockedOn, howNext = how, howAfter = how;
        float progress = 0f;
        bool led = false;
        if (Forced is { } forced)
        {
            now = forced;
            how = ForcedTechnique;
            // a check's forced technique is shown from its middle, where most of it is to be seen
            progress = 0.5f;
            led = true;
            snap |= ForcedSnaps;
        }
        else if (_desk.Camera >= 0)
            now = new Shot(Math.Min(_desk.Camera, n - 1), ShotKind.Default, 0f);
        else
        {
            var song = Music?.Song;
            var map = song != null ? VocalMaps.For(song) : VocalMap.None;
            double songT = Music?.SongTime ?? -1.0;
            var feel = song != null && songT >= 0 ? SongMoodReader.SectionFeel(song, songT) : SongFeel.Neutral;
            float beat = _desk.Beat;
            var section = _desk.Section;
            PlanFor(song, songT, beat);
            led = Led(map, song, songT, beat, 0f);
            int bars = ShotPicker.Bars(section, feel, led);
            bars = SeeDuet(bars);
            CutBars = bars;
            int cut = (int)MathF.Floor(beat / 4f / bars);
            progress = beat / 4f / bars - cut;
            uint seed = (uint)_plan.Event.Seed;
            now = PickCut(cut, bars, seed, section, led, feel, led ? GuestAttention : 0f);
            bool ledNext = Led(map, song, songT, beat, (cut + 1) * bars * 4f - beat);
            next = PickCut(cut + 1, bars, seed, section, ledNext, feel, ledNext ? GuestAttention : 0f);
            bool ledAfter = Led(map, song, songT, beat, (cut + 2) * bars * 4f - beat);
            after = PickCut(cut + 2, bars, seed, section, ledAfter, feel, ledAfter ? GuestAttention : 0f);
            _cutSeconds = bars * 4f * 60f / Math.Max(40f, song is { Bpm: >= 1f } ? song.Bpm : _plan.Event.Bpm);
            how = Choose(cut, now);
            howNext = Choose(cut + 1, next);
            howAfter = Choose(cut + 2, after);
            if (_pairing != null) (how, howNext, howAfter) = (ForTwo(now, how), ForTwo(next, howNext), ForTwo(after, howAfter));
            // sight rays only for a picture somebody gets; looked at afresh the moment somebody does again
            if (Watched) (now, how) = InSight(now, how, cut * 8 + bars, dt, snap);
            else _sightCut = _instead = -1;
            // a Steadicam the lead plays to stands in front of them: nothing that goes round behind (#2597)
            Technique Choose(int c, in Shot shot) => _rigs[Math.Clamp(shot.Cam, 0, n - 1)].Kind == RigKind.Steadicam && PlaysToLens(shot, c, bars)
                ? Technique.FourthWall
                : ShotGrammar.Pick(c, seed, section, feel, shot.Kind, _traits[Math.Clamp(shot.Cam, 0, n - 1)], bars * 4f);
        }
        SingerLed = led;
        OnAirCut = _desk.Camera >= 0 || Forced != null ? -1 : (int)MathF.Floor(_desk.Beat / 4f / Math.Max(1, CutBars));
        _cue = (now, how, progress, next, howNext, after, howAfter);
        (_wasOnAir, _wasKind) = (OnAir, OnAirShot.Kind);
        OnAirShot = now;
        OnAirTechnique = how;
        OnAir = Math.Clamp(now.Cam, 0, n - 1);
        for (int i = 0; i < n; i++)
        {
            var r = _rigs[i];
            // a duet's cut onto a two-shot or the partner: framed already, not seen zooming there from the camera's last shot
            r.FramedNow = _pairing != null && i == OnAir && (OnAir != _wasOnAir || now.Kind != _wasKind) && now.Kind is ShotKind.Pair or ShotKind.PairClose or ShotKind.Guest;
            if (r.Operator != 0 || r.Kind == RigKind.Head) { r.ShotBlend = 0f; r.ShotPair = 0f; r.PairState = default; r.Style = TechniqueMove.None; continue; }
            if (i == OnAir) Frame(r, now, how, progress, 0f, dt, snap);
            else if (i == next.Cam) Frame(r, next, howNext, 0f, (1f - progress) * _cutSeconds, dt, snap);
            else if (i == after.Cam) Frame(r, after, howAfter, 0f, (2f - progress) * _cutSeconds, dt, snap);
            else
            {
                Frame(r, none, Technique.LockedOn, 0f, 0f, dt, snap);
                if (_pairing != null && r.Kind == RigKind.Rail) Park(r);
            }
        }
    }

    // ---- what stands in the way (#2597) ----------------------------------------------------------------

    /// <summary>The fixtures' bodies (they have no collider), then what moves, refilled for each test.</summary>
    private readonly List<CameraSight.Ball> _balls = new();
    private int _fixtureBalls;
    private PhysicsRayQueryParameters3D? _ray;
    /// <summary>The fallbacks of a blocked shot, the first with a clear view: the FOH long lens, the two wides, the drone.</summary>
    private static readonly int[] Fallbacks = { 0, 7, 8, 9 };
    private int _sightCut = -1, _instead = -1;
    private float _blockedFor, _sightIn;
    private bool _wasBlocked;

    private void BuildSight()
    {
        foreach (var f in _plan.Patch.Fixtures)
            switch (f.Type.Kind)
            {
                case FixtureKind.Spot or FixtureKind.Beam or FixtureKind.Wash or FixtureKind.Blinder or FixtureKind.Strobe:
                    _balls.Add(new(f.Position.ToNumerics(), 0.35f));
                    break;
                case FixtureKind.PixelBar:
                    // 2.4 m long across its face
                    var across = f.Home.Cross(Vector3.Up).LengthSquared() > 1e-4f ? f.Home.Cross(Vector3.Up).Normalized() : Vector3.Right;
                    for (int k = -4; k <= 4; k++) _balls.Add(new((f.Position + across * (k * 0.3f)).ToNumerics(), 0.18f));
                    break;
            }
        _fixtureBalls = _balls.Count;
    }

    /// <summary>The balls as they stand now, for camera <paramref name="cam"/>: the fixtures, the other artists, the other cameras and who works them.</summary>
    private void Balls(int cam)
    {
        _balls.RemoveRange(_fixtureBalls, _balls.Count - _fixtureBalls);
        var marks = Marks();
        for (int k = 1; k < marks.Count; k++)
            foreach (float y in new[] { 0.5f, 1f, 1.55f })
                _balls.Add(new((marks[k] + new Vector3(0, y, 0)).ToNumerics(), 0.3f));
        for (int i = 0; i < _rigs.Count; i++)
        {
            var r = _rigs[i];
            if (i == cam || r.Hidden) continue;
            // a Steadicam's operator stands behind it, not under it
            if (r.Kind == RigKind.Steadicam)
            {
                CameraSight.Steadicam(r.Position.ToNumerics(), BodyYaw(i), _deckOrigin.Y, _balls);
                continue;
            }
            _balls.Add(new(r.Position.ToNumerics(), 0.3f));
            if (r.Crewed > 0f) _balls.Add(new((r.Position - new Vector3(0, r.Crewed / 2f, 0)).ToNumerics(), 0.35f));
        }
    }

    /// <summary>Whether something the picture shows stands between the lens and a point: a ball, or a collider (the stage, the PA, a player).</summary>
    private bool Hidden(Vector3 lens, Vector3 point)
    {
        if (CameraSight.Hides(lens.ToNumerics(), point.ToNumerics(), _balls)) return true;
        var line = point - lens;
        float len = line.Length();
        if (len < CameraSight.Near + 0.5f || !IsInsideTree()) return false;
        _ray ??= new PhysicsRayQueryParameters3D();
        _ray.From = GlobalTransform * (lens + line * (CameraSight.Near / len));
        // short of the subject: a guest's own body is not in their way
        _ray.To = GlobalTransform * (point - line * (0.45f / len));
        return GetWorld3D().DirectSpaceState.IntersectRay(_ray).Count > 0;
    }

    /// <summary>
    /// Whether a shot's view is blocked from where its camera is now: of the lead (or the guest), two of their head, chest and
    /// the shot's aim hidden; a picture with no one subject, something filling its middle.
    /// </summary>
    internal bool Blocked(in Shot shot)
    {
        int cam = Math.Clamp(shot.Cam, 0, _rigs.Count - 1);
        var r = _rigs[cam];
        if (r.Kind == RigKind.Head) return false;
        Balls(cam);
        var lens = r.Position;
        if (shot.Kind is ShotKind.Pair or ShotKind.PairClose && r.ShotBlend > 0f) return PairHidden(lens);
        if (shot.Kind == ShotKind.Default || r.ShotBlend <= 0f)
            return CameraSight.Fills(lens.ToNumerics(), (-r.Basis.Z).ToNumerics(), r.Fov, _balls);
        var who = shot.Kind == ShotKind.Guest && GuestAt is { } g ? g + new Vector3(0, 1.3f, 0) : LeadAt;
        bool head = Hidden(lens, who + new Vector3(0, 0.27f, 0));
        // a face or a bust is the head: an operator's camera across it is enough (the chest under it still shows)
        if (head && shot.Kind is ShotKind.Face or ShotKind.Bust) return true;
        int hidden = (head ? 1 : 0) + (Hidden(lens, who) ? 1 : 0);
        return hidden == 2 || hidden == 1 && Hidden(lens, r.ShotAt);
    }

    /// <summary>
    /// The director never cuts to, nor stays on, a shot whose view is blocked (#2597): a blocked one gives way for the rest of
    /// its cut to a fixed lens or the drone with a clear view. Looked at on each new cut and ten times a second, the shot on
    /// air given a quarter second (a camera passing behind a post); a face or a bust with its head out of the frame, less.
    /// </summary>
    private (Shot, Technique) InSight(Shot picked, Technique how, int cut, float dt, bool snap)
    {
        // a camera a player operates is theirs, whatever it sees
        if (_rigs[Math.Clamp(picked.Cam, 0, _rigs.Count - 1)].Operator != 0)
        {
            _instead = -1;
            return (picked, how);
        }
        bool fresh = cut != _sightCut;
        if (fresh)
        {
            _sightCut = cut;
            _instead = -1;
            _blockedFor = _sightIn = 0f;
            _wasBlocked = false;
        }
        var shot = _instead < 0 ? picked : new Shot(_instead, ShotKind.Default, 0f);
        // on a snap the cameras are not there yet
        if (snap) return (shot, _instead < 0 ? how : Technique.LockedOn);
        _blockedFor = _wasBlocked ? _blockedFor + dt : 0f;
        if ((_sightIn -= dt) <= 0f)
        {
            _sightIn = 0.1f;
            bool blocked = Blocked(shot), behind = !blocked && Behind(shot, how), gone = !blocked && !behind && HeadGone(shot, how);
            _wasBlocked = blocked || behind || gone;
            // a head gone from the frame has less grace than something passing: with a poll either side of it that stays under half a second
            if (_wasBlocked && (fresh && !gone || _blockedFor >= (gone ? 0.15f : 0.25f)))
                // a two-shot gives way to a wide or the drone, never to the long lens: it would crop one of the two
                foreach (int c in shot.Kind is ShotKind.Pair or ShotKind.PairClose ? PairFallbacks : Fallbacks)
                    if (c < _rigs.Count && c != shot.Cam && _rigs[c].Operator == 0 && !Blocked(new Shot(c, ShotKind.Default, 0f)))
                    {
                        _instead = c;
                        _wasBlocked = false;
                        shot = new Shot(c, ShotKind.Default, 0f);
                        break;
                    }
        }
        return (shot, _instead < 0 ? how : Technique.LockedOn);
    }

    /// <summary>A player took or left a camera (<see cref="ConcertService"/>).</summary>
    public void SetOperator(int cam, long peer)
    {
        if (cam >= 0 && cam < _rigs.Count) _rigs[cam].Operator = peer;
    }

    /// <summary>An operated camera's state from its operator, relayed.</summary>
    public void SetState(int cam, float[] state)
    {
        if (cam >= 0 && cam < _rigs.Count && cam != Operating && state.Length >= 8 && Array.TrueForAll(state, float.IsFinite)) _rigs[cam].Relay = state;
    }

    /// <summary>
    /// One frame: the program is chosen, every rig travels towards where it should be (#2597: never jumps, but on the first frame or a
    /// jump of the clock), and the renders asked for are switched on.
    /// </summary>
    public void Step(double t)
    {
        bool snap = double.IsNaN(_lastT) || Math.Abs(t - _lastT) > 0.5;
        float dt = snap ? 0f : (float)Math.Clamp(t - _lastT, 0.0, 0.1);
        _lastT = t;
        _clock = t;
        FollowLead(dt);
        Direct(dt, snap);
        WalkSteadicams(dt, snap);
        for (int i = 0; i < _rigs.Count; i++)
        {
            var r = _rigs[i];
            if (r.Operator == 0) r.Step(t, dt, snap || Forced != null && ForcedSnaps);
            else if (i == Operating) r.Hold();
            else r.Follow(dt);
        }
        PlaceKit();
        PlaceSteadicams(dt);
        var program = Pose(_rigs[OnAir]);
        bool imag = ImagWanted, prog = ProgramWanted > 0, finder = Operating >= 0;
        if (imag) Aim(_imagCam, program, _rigs[OnAir].Fov);
        if (prog) Aim(_programCam, program, _rigs[OnAir].Fov);
        if (finder) Aim(_finderCam, Pose(_rigs[Operating]), _rigs[Operating].Fov);
        // the feeds at 30 a second (#3115), the screens' half a slot later so the two do not share a frame at 60 fps
        double now = RealClock.Now, seconds = now - FeedPhase;
        if (imag && _imag.Size.X != ImagWidth) (_imag.Size, _imagSlot) = (ImagSize, -1);
        // never two frames running: under 60 fps the screens keep to every other frame, a slow machine pays no more than before
        if (!imag || _imagSlot < 0 || EveryFrame || Engine.GetFramesDrawn() - _imagFrame > 1)
            if (Feed(_imag, imag, seconds + 0.5 / RecordPlan.Fps, ref _imagSlot)) _imagFrame = Engine.GetFramesDrawn();
        _ = ProgramDrawnAt;   // the last one asked for is settled before another replaces it
        if (!prog) (_askedAt, _drawnAt) = (-1, -1);
        if (Feed(_program, prog, seconds, ref _programSlot)) (_askedAt, _askedFrame) = (now, Engine.GetFramesDrawn());
        Mode(_finder, finder);   // every frame: an operator steers through it
        // no body is ever hidden: a lens sits inside its own camera, and the feeds' near plane (0.7 m) is past all of it (#2597)
    }

    /// <summary>
    /// The lead artist's head, read from their posed bones (no mesh touched), carries the head-cam: its lens at the
    /// eyes, a little out in front, facing the way the head faces with half its nod and none of its roll, smoothed
    /// (position quickly, turn slowly: a dancer's head snaps). Their upper chest, smoothed slower, is where the
    /// cameras on the artist aim. Every peer poses the artists from the same beat: the same on every peer.
    /// </summary>
    private void FollowLead(float dt)
    {
        if (Performers?.Lead is not { HasHead: true } lead || !lead.IsInsideTree()) return;
        var head = GlobalTransform.AffineInverse() * lead.GlobalTransform * lead.HeadPose;
        float len = head.Basis.Y.Length();
        var up = head.Basis.Y / Math.Max(1e-4f, len);
        // the head bone's Z is its back of the head in the mesh's space (−Z forward): the face looks down −Z
        var fwd = -head.Basis.Z.Normalized();
        var eye = head.Origin + up * (len * 0.55f) + fwd * 0.12f;
        var look = new Vector3(fwd.X, fwd.Y * 0.5f, fwd.Z);
        if (look.LengthSquared() < 1e-4f) look = Vector3.Forward;
        var turn = Basis.LookingAt(look.Normalized(), Vector3.Up).GetRotationQuaternion();
        var chest = head.Origin - Vector3.Up * 0.15f;
        bool first = !_mounted || dt <= 0f;
        foreach (var r in _rigs)
        {
            if (r.Kind != RigKind.Head) continue;
            r.Mount = first ? new Transform3D(new Basis(turn), eye)
                : new Transform3D(new Basis(r.Mount.Basis.GetRotationQuaternion().Slerp(turn, 1f - MathF.Exp(-dt * 5f))), r.Mount.Origin.Lerp(eye, 1f - MathF.Exp(-dt * 15f)));
        }
        // their height quicker than their place: a crouch and the rise from it left a close shot's head at the frame's edge
        _artistAt = first || _artistAt is not { } was ? chest
            : was.Lerp(chest, 1f - MathF.Exp(-dt * 3f)) with { Y = Mathf.Lerp(was.Y, chest.Y, 1f - MathF.Exp(-dt * 8f)) };
        // the way the lead faces, flat and slow (a dancer's head snaps): the front the shots are taken from
        var flat = new Vector3(fwd.X, 0f, fwd.Z);
        if (flat.LengthSquared() > 0.04f) _leadFace = (first ? flat.Normalized() : _leadFace.Lerp(flat.Normalized(), 1f - MathF.Exp(-dt * 2f)).Normalized());
        _mounted = true;
    }

    /// <summary><c>/concert imag [width|auto]</c>: the screens' feed size for this run, live; client-local.</summary>
    public static string ImagCommand(string[] a)
    {
        if (a.Length == 0) return $"Concert screens feed: {ImagSize.X}x{ImagSize.Y} ({(ImagOverride > 0 ? "/concert imag" : "setting")}). /concert imag <64..1920>|auto";
        if (a[0] == "auto") ImagOverride = 0;
        else if (int.TryParse(a[0], out int w) && w >= 64 && w <= 1920) ImagOverride = w & ~15;
        else return "/concert imag <64..1920>|auto";
        return $"Concert screens feed: {ImagSize.X}x{ImagSize.Y}.";
    }

    private Transform3D Pose(CameraRig r) => GlobalTransform * new Transform3D(r.Basis, r.Position);

    private static void Aim(Camera3D cam, Transform3D pose, float fov)
    {
        cam.GlobalTransform = pose;
        cam.Fov = fov;
    }

    /// <summary>Asks a feed for a picture when one is due; whether it did.</summary>
    private static bool Feed(SubViewport port, bool on, double seconds, ref int slot)
    {
        if (!on)
        {
            slot = -1;   // wanted again: draw at once
            Mode(port, false);
            return false;
        }
        if (!RecordPlan.Due(seconds, ref slot) && !EveryFrame) return false;
        // Once must be asked again every time: the server drops back to disabled after the render, but
        // the property still reads Once, so comparing with it froze the feed on its first frame
        port.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        return true;
    }

    private static void Mode(SubViewport port, bool on)
    {
        var want = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (port.RenderTargetUpdateMode != want) port.RenderTargetUpdateMode = want;
    }
}
