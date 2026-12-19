using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;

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
    /// <summary><c>/concert imag &lt;width&gt;</c>: this run's IMAG width over the setting, 0 to follow it (#996).</summary>
    public static int ImagOverride;
    public static int ImagWidth => ImagOverride > 0 ? ImagOverride : Core.GameSettings.Current.ConcertScreenWidth;
    private static Vector2I ImagSize => new(ImagWidth, ImagWidth * 9 / 16);
    private int _tick;
    public static int ProgramWanted;

    public Texture2D ImagTexture => _imag.GetTexture();
    public Texture2D ProgramTexture => _program.GetTexture();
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
        var cam = new Camera3D { Name = "Camera", Near = 0.7f, Far = 3000f };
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

    // ---- who is on air -------------------------------------------------------------------------------

    /// <summary>The song, for the director: which part is sung, how it feels (set by <see cref="ConcertRig"/>).</summary>
    public ConcertMusic? Music { get; set; }

    /// <summary>A guest on the stage and how much the show has picked them out, 0..1 (#2501, <see cref="ConcertGuest"/>); where they stand, stadium frame, their feet.</summary>
    public Vector3? GuestAt { get; set; }
    public float GuestAttention { get; set; }

    /// <summary>The shot on air, and whether the singer leads it (the lead is singing through this cut).</summary>
    public Shot OnAirShot { get; private set; }
    public bool SingerLed { get; private set; }
    /// <summary>Bars the cut on air lasts (it changes with the section and the singer's part: the cuts are numbered again when it does), for the checks.</summary>
    internal int CutBars { get; private set; }
    /// <summary>A shot held on air whatever the director says (a check's: <c>--concertstagecheck</c>); null lets it direct.</summary>
    internal Shot? Forced { get; set; }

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
        _shotRigs = new ShotRigs { Count = n, MinView = new float[n], Operated = new bool[n], Wide = new bool[n], Frontal = new bool[n], FullOk = new bool[n] };
        _leadMark = _rigs.FirstOrDefault(r => r.OnArtist)?.Target(0) ?? Vector3.Zero;
        _stageRight = _plan.StagePoint(1, 0, 0) - _plan.StagePoint(0, 0, 0);
        var fwd0 = _plan.StagePoint(0, 0, 1) - _plan.StagePoint(0, 0, 0);
        _leadFace0 = _leadFace = new Vector3(fwd0.X, 0f, fwd0.Z).Normalized();
        float tan = MathF.Tan(Mathf.DegToRad(CameraRig.ShotMinFov) / 2f);
        for (int i = 0; i < n; i++)
        {
            var r = _rigs[i];
            _shotRigs.Wide[i] = i is 7 or 8 or 9;
            if (!r.OnArtist) { _shotRigs.MinView[i] = float.PositiveInfinity; continue; }
            // from where it stands: a track's or a jib's nearest useful place, a wire cam's front arc, a fixed lens where it is
            float d = r.Kind switch
            {
                RigKind.Rail => MathF.Max(r.A.DistanceTo(_leadMark), r.B.DistanceTo(_leadMark)),
                RigKind.Jib => r.A.DistanceTo(_leadMark) + r.Arm * 0.5f,
                RigKind.Wire => WireReach,
                _ => r.Position.DistanceTo(_leadMark),
            };
            _shotRigs.MinView[i] = 2f * d * tan;
            float best = BestAngle(r);
            _shotRigs.Frontal[i] = best <= Mathf.DegToRad(35f);
            // a lens out at the mixing desk films a whole figure through the crowd's heads: it keeps to the shots no one else can take
            _shotRigs.FullOk[i] = best <= Mathf.DegToRad(65f) && !(r.Kind == RigKind.Fixed && r.Position.DistanceTo(_leadMark) > 25f);
            // a camera whose view of the lead is mostly through another artist's back takes no close shots of them: it would film a backing singer
            if (r.Kind is RigKind.Fixed or RigKind.Steadicam && Blocked(r) > 0.5f) _shotRigs.MinView[i] = float.PositiveInfinity;
        }
    }

    /// <summary>How far, m, a wire cam keeps from the lead for a shot of them (in front, over the crowd's heads).</summary>
    private const float WireReach = 12f;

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
                best = 0f;
                break;
            case RigKind.Steadicam:
                for (int k = 0; k < 8; k++)
                {
                    float a = k * MathF.PI / 4f;
                    best = MathF.Min(best, AngleOff(_leadMark, _leadFace0, r.A + new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)) * r.BoxMax.X));
                }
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
        // a shot of the lead is taken from where they face, but never from further round than 35 degrees off the stage's front (a camera on the
        // rail or the wire could not follow a lead turned to a guest further, and from there a three-quarter face is still seen); a shot of the
        // guest or of the two of them, from the front of the stage
        var front = _leadFace0;
        if (onLead)
        {
            float turn = MathF.Atan2(_leadFace0.X * _leadFace.Z - _leadFace0.Z * _leadFace.X, _leadFace0.Dot(_leadFace));
            front = _leadFace0.Rotated(Vector3.Up, Math.Clamp(-turn, -0.61f, 0.61f));
        }
        var dir = front.Rotated(Vector3.Up, arc);
        r.ShotMove = r.Kind is RigKind.Rail or RigKind.Jib or RigKind.Wire;
        if (!r.ShotMove) return;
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
        var marks = Performers.Marks();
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
        reading = new ShotReading(angle, nx, ny, r.Fov, covered, leadSize, biggest);
        return true;
    }

    /// <summary>The share, 0..1, of the places a rig works from from which another artist stands in the way of the lead (a flat check over the deck).</summary>
    private float Blocked(CameraRig r)
    {
        var marks = Performers?.Marks();
        if (marks == null || marks.Count < 2) return 0f;
        float[] samples = r.Kind == RigKind.Rail ? new[] { 0f, 0.25f, 0.5f, 0.75f, 1f } : r.Kind == RigKind.Jib ? new[] { -0.8f, -0.4f, 0f, 0.4f, 0.8f } : new[] { 0f };
        int blocked = 0, n = 0;
        float s0 = r.S;
        foreach (float s in samples)
        {
            var places = new List<Vector3>();
            if (r.Kind is RigKind.Rail or RigKind.Jib) { r.S = s; places.Add(r.Position); }
            else if (r.Kind == RigKind.Steadicam)
            {
                float rad = r.BoxMax.X;
                foreach (var o in new[] { new Vector3(rad, 0, 0), new Vector3(-rad, 0, 0), new Vector3(0, 0, rad), new Vector3(0, 0, -rad), Vector3.Zero }) places.Add(r.A + o);
            }
            else places.Add(r.A);
            foreach (var from in places)
            {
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

    /// <summary>Where a shot looks and how tall a view it keeps there, <paramref name="progress"/> 0..1 through its cut: a slow drift to one side and a slow push in.</summary>
    private Vector3 Subject(in Shot s, float progress, out float view)
    {
        var lead = LeadAt;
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

    /// <summary>How near the lead (flat, m) another person must stand for a shot on the lead to take them in.</summary>
    private const float PairRange = 5f;

    /// <summary>
    /// A shot on the lead films whoever else is in its frame: another artist on the deck or a player (the
    /// guest) standing near the lead and inside the lens's view. The framing eases to the middle of the two
    /// of them and widens to hold both (<see cref="CameraRig.ShotPair"/> how much), and back to the lead
    /// alone when they step out. The test is against the shot's own framing, so widening never pulls in
    /// somebody the shot would not have shown; the framing math is the two-shot's (<see cref="Subject"/>).
    /// </summary>
    private void Pair(CameraRig r, float dt, bool snap)
    {
        var lead = LeadAt;   // their feet
        Vector3? near = null;
        float nearD = PairRange;
        var marks = Performers?.Marks();
        if (marks != null)
            for (int k = 1; k < marks.Count; k++)
            {
                float d = Flat(lead, marks[k]);
                if (d < nearD) { nearD = d; near = marks[k]; }
            }
        if (GuestAt is { } g)
        {
            float d = Flat(lead, g);
            if (d < nearD) { nearD = d; near = g; }
        }
        bool inFrame = false;
        if (near is { } c)
        {
            // the shot's own frame: aimed at ShotAt, the lens its ShotView gives at that distance
            var cam = r.Position;
            var aim = r.ShotAt - cam;
            float dist = MathF.Max(1f, aim.Length());
            if (aim.LengthSquared() > 1e-4f)
            {
                var dir = aim / dist;
                var look = Basis.LookingAt(dir, MathF.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
                float fov = Mathf.Clamp(Mathf.RadToDeg(2f * MathF.Atan(r.ShotView / 2f / dist)), CameraRig.ShotMinFov, r.FovWide);
                float tanV = MathF.Tan(Mathf.DegToRad(fov) / 2f), tanH = tanV * 16f / 9f;
                var local = look.Inverse() * (c + new Vector3(0, 1.3f, 0) - cam);
                if (local.Z < -0.1f)
                {
                    float nx = local.X / -local.Z / tanH, ny = local.Y / -local.Z / tanV;
                    inFrame = MathF.Abs(nx) <= 1f && MathF.Abs(ny) <= 1.15f;
                }
            }
        }
        float want = inFrame ? 1f : 0f;
        r.ShotPair = snap ? want : Math.Clamp(r.ShotPair + (want > r.ShotPair ? dt * 2.5f : -dt * 1.5f), 0f, 1f);
        if (r.ShotPair <= 0f || near is not { } comp) return;
        float sep = Flat(lead, comp);
        float wide = Math.Clamp((sep + 2.6f) / 1.78f, r.ShotView, 7f);
        var mid = (lead + comp + new Vector3(0, 1.3f, 0)) * 0.5f + new Vector3(0, 0.1f, 0);
        float e = r.ShotPair * r.ShotPair * (3f - 2f * r.ShotPair);
        r.ShotAt = r.ShotAt.Lerp(mid, e);
        r.ShotView = Mathf.Lerp(r.ShotView, wide, e);
    }

    /// <summary>The flat (xz) distance between two points.</summary>
    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    private void Ease(CameraRig r, in Shot shot, float progress, float dt, bool on, bool snap)
    {
        if (on)
        {
            r.ShotAt = Subject(shot, progress, out float view);
            r.ShotView = view;
            // a slow arc across the front: a sweep of up to 20 degrees (12 for a face) over the cut, the way it starts by the shot's side
            float sweep = Mathf.DegToRad(shot.Kind == ShotKind.Face ? 12f : 20f);
            bool pair = shot.Kind is ShotKind.Guest or ShotKind.TwoShot && GuestAt != null;
            Place(r, pair ? GuestAt!.Value + new Vector3(0, 1.3f, 0) : LeadAt, sweep * shot.Side * (1f - 2f * progress), onLead: !pair);
            // somebody else in the frame with the lead: the shot widens to film the two of them
            if (shot.OnLead) Pair(r, dt, snap);
            else r.ShotPair = snap ? 0f : MathF.Max(0f, r.ShotPair - dt * 1.5f);
        }
        else
        {
            r.ShotMove = false;
            r.ShotPair = snap ? 0f : MathF.Max(0f, r.ShotPair - dt * 1.5f);
        }
        r.ShotBlend = snap ? (on ? 1f : 0f) : Math.Clamp(r.ShotBlend + (on ? dt * 2.5f : -dt * 1.2f), 0f, 1f);
    }

    /// <summary>
    /// The auto-director (#885, #2501): the camera and the framing on air, the same on every peer from the shared beat, the song's own time
    /// and its vocal lane. While the lead sings (<see cref="ShotPicker"/>) the cuts are on them, closer and steadier for a tender song, and a
    /// guest on the stage takes a share; otherwise the old rota. The cut after is prepared while this one runs: its camera eases to the next
    /// framing before it is on air. A camera somebody operates is never reframed or taken.
    /// </summary>
    private void Direct(float dt)
    {
        int n = _rigs.Count;
        for (int i = 0; i < n; i++) _shotRigs.Operated[i] = _rigs[i].Operator != 0;
        Shot now, next = new Shot(-1, ShotKind.Default, 0f);
        float progress = 0f;
        bool led = false, snap = false;
        if (Forced is { } forced)
        {
            now = forced;
            led = snap = true;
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
            led = Led(map, song, songT, beat, 0f);
            int bars = ShotPicker.Bars(section, feel, led);
            CutBars = bars;
            int cut = (int)MathF.Floor(beat / 4f / bars);
            progress = beat / 4f / bars - cut;
            uint seed = (uint)_plan.Event.Seed;
            now = ShotPicker.Pick(cut, seed, section, led, feel, led ? GuestAttention : 0f, _shotRigs);
            bool ledNext = Led(map, song, songT, beat, (cut + 1) * bars * 4f - beat);
            next = ShotPicker.Pick(cut + 1, seed, section, ledNext, feel, ledNext ? GuestAttention : 0f, _shotRigs);
        }
        SingerLed = led;
        OnAirShot = now;
        OnAir = Math.Clamp(now.Cam, 0, n - 1);
        for (int i = 0; i < n; i++)
        {
            var r = _rigs[i];
            if (r.Operator != 0 || r.Kind == RigKind.Head) { r.ShotBlend = 0f; r.ShotPair = 0f; continue; }
            if (i == OnAir && now.Kind != ShotKind.Default) Ease(r, now, progress, dt, on: true, snap);
            else if (i == next.Cam && next.Kind != ShotKind.Default) Ease(r, next, 0f, dt, on: true, snap: false);
            else Ease(r, default, 0f, dt, on: false, snap);
        }
    }

    /// <summary>A player took or left a camera (<see cref="ConcertService"/>).</summary>
    public void SetOperator(int cam, long peer)
    {
        if (cam >= 0 && cam < _rigs.Count) _rigs[cam].Operator = peer;
    }

    /// <summary>An operated camera's state from its operator, relayed.</summary>
    public void SetState(int cam, float[] state)
    {
        if (cam >= 0 && cam < _rigs.Count && cam != Operating) _rigs[cam].Unpack(state);
    }

    /// <summary>One frame: the rigs that nobody operates move on their own, the program is chosen and the renders asked for switched on.</summary>
    public void Step(double t)
    {
        float dt = double.IsNaN(_lastT) ? 0f : (float)Math.Clamp(t - _lastT, 0.0, 0.1);
        _lastT = t;
        FollowLead(dt);
        Direct(dt);
        foreach (var r in _rigs)
            if (r.Operator == 0) r.Auto(t);
        PlaceKit();
        var program = Pose(_rigs[OnAir]);
        bool imag = ImagWanted, prog = ProgramWanted > 0, finder = Operating >= 0;
        if (imag) Aim(_imagCam, program, _rigs[OnAir].Fov);
        if (prog) Aim(_programCam, program, _rigs[OnAir].Fov);
        if (finder) Aim(_finderCam, Pose(_rigs[Operating]), _rigs[Operating].Fov);
        // the screens' feed at half the frame rate: 256x144 on an LED wall does not need more
        _tick++;
        // Once must be asked again every time: the server drops back to disabled after the render, but
        // the property still reads Once, so comparing with it froze the feed on its first frame
        if (imag && _imag.Size.X != ImagWidth) _imag.Size = ImagSize;
        if (imag && (_tick & 1) == 0) _imag.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        else if (!imag && _imag.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled) _imag.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        Mode(_program, prog);
        Mode(_finder, finder);
        // an operator's own camera hides its body from its own lens
        for (int i = 0; i < _bodies.Length; i++)
        {
            bool hide = i == Operating || i == OnAir && prog;
            if (_bodies[i].Visible == hide) _bodies[i].Visible = !hide;
        }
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
        _artistAt = first || _artistAt is not { } was ? chest : was.Lerp(chest, 1f - MathF.Exp(-dt * 3f));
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

    private static void Mode(SubViewport port, bool on)
    {
        var want = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (port.RenderTargetUpdateMode != want) port.RenderTargetUpdateMode = want;
    }
}

/// <summary>
/// The artists on stage (#885): a DJ, a singer and two dancers, or a band of four, by genre — the game's
/// own figures, dancing the music's moves on the show's beat: skinned figures posed by their bones
/// (#1202), each built once. What the cameras film. They are not statues: each roams about their mark on
/// the shared show clock (a slow walk that turns to steps when they move and a dance on the spot when they
/// slow), and a rock band's players hold their instruments (a guitar, a bass, the drummer's kit), arms in
/// the hold pose so the instrument stays in their hands.
/// </summary>
public partial class ConcertPerformers : Node3D
{
    private readonly StagePlan _plan;
    private readonly LightDesk _desk;

    /// <summary>One artist on the deck: the figure, its look, and how it moves about its mark.</summary>
    private sealed class Performer
    {
        public required SkinnedFigure Node { get; init; }
        public required HumanPalette Palette { get; init; }
        /// <summary>The artist's own number for the move picks and the faces.</summary>
        public int Offset { get; init; }
        /// <summary>The mark on the deck (stage frame, x across, z towards the audience) the artist roams about.</summary>
        public float MarkX { get; init; }
        public float MarkZ { get; init; }
        /// <summary>The way the artist faces at rest (the audience); the lead's turn is the gaze's, not this.</summary>
        public float Yaw { get; init; }
        /// <summary>How far the artist roams from the mark, m; 0 for one who keeps a post (a drummer at the kit).</summary>
        public float Roam { get; init; }
        /// <summary>The artist's own phase in the roam and the sway, so no two move alike.</summary>
        public float Phase { get; init; }
        /// <summary>An instrument the artist carries (its mesh); null for a dancer or the singer.</summary>
        public JazzInstruments.Kind? Instrument { get; init; }
        /// <summary>The fist its look is built with (the fretting hand's for a guitar, both for sticks); None for a dancer or the singer.</summary>
        public GripId Grip { get; init; }
        /// <summary>The instrument's arms it plays with; null for a dancer or the singer.</summary>
        public HumanMeshBuilder.InstrumentKind? Play { get; init; }
        /// <summary>The instrument node placed from the hand's grip frame at each pose (a guitar or bass); null for a drummer or a dancer.</summary>
        public Node3D? Held { get; set; }
        /// <summary>The drummer's two stick nodes, placed from each hand's grip frame at each pose.</summary>
        public Node3D? StickItem { get; set; }
        public Node3D? StickOther { get; set; }
    }

    private readonly List<Performer> _people = new();

    /// <summary>
    /// <see cref="PerBeat"/> poses a beat over a move's 8 counts: the artists move in those steps.
    /// 12 (24 fps at 120 bpm) rather than 8 halves the stepping the IMAG camera shows at close range
    /// for half again the cached-pose builds; the pose cache (one new pose a frame at most) is what
    /// keeps concerts cheap, so this does not go to 16.
    /// </summary>
    private const int PerBeat = 12;
    /// <summary>
    /// The pose each artist shows. Its mesh is never swapped once shown: the figure material's face
    /// parameters are per instance, and Godot registers them again on every new mesh without freeing
    /// the old (the buffer overflowed); a skinned figure keeps its look's mesh and only moves its bones.
    /// </summary>
    private readonly List<long> _showing = new();
    private Audio.Cd.MusicStyle _style;

    /// <summary>The lead artist (centre stage, the first) sings the song's vocal (#1153); the others keep the shader's idle face.</summary>
    private const int Singer = 0;

    /// <summary>Where the artists stand on the deck (rig frame), the lead first: what stands between a camera and the lead.</summary>
    public List<Vector3> Marks()
    {
        var marks = new List<Vector3>(_people.Count);
        foreach (var p in _people) marks.Add(p.Node.Position);
        return marks;
    }

    /// <summary>The lead artist's figure (the singer, the DJ, the saxophonist): its head carries the artist POV (#2059).</summary>
    public SkinnedFigure? Lead => _people.Count > Singer ? _people[Singer].Node : null;
    private readonly Avatar.Face.FaceAnimator _singerFace = new();

    public ConcertPerformers(StagePlan plan, LightDesk desk)
    {
        _plan = plan;
        _desk = desk;
        Name = "Performers";
    }

    public ConcertPerformers() : this(null!, null!) { }

    /// <summary>
    /// A guest on the stage and how much the show has picked them out (#2501, <see cref="ConcertGuest"/>): the lead turns to them, the eyes first, then
    /// the head, then the body (<see cref="LeadGaze"/>), now and then back to the crowd. Rig frame, their feet; null with nobody.
    /// </summary>
    public Vector3? GuestAt { get; set; }
    public float GuestAttention { get; set; }
    private readonly LeadGaze _gaze = new();
    private Basis _leadRest = Basis.Identity;
    /// <summary>How the lead is turned now: for the checks.</summary>
    public LeadGaze Gaze => _gaze;

    /// <summary>The lead's turn to the guest for this frame: the body about its mark, the head on its neck, the eyes in <see cref="Sing"/>'s face.</summary>
    private void Turn(float dt)
    {
        if (_people.Count <= Singer || _band.Count > 0 || dt <= 0f) return;
        var lead = _people[Singer].Node;
        float bearing = 0f;
        if (GuestAt is { } g)
        {
            var d = new Vector2(g.X - lead.Position.X, g.Z - lead.Position.Z);
            if (d.LengthSquared() > 0.04f)
            {
                var f = new Vector2(-_leadRest.Z.X, -_leadRest.Z.Z);
                bearing = MathF.Atan2(f.Y * d.X - f.X * d.Y, f.X * d.X + f.Y * d.Y);
            }
        }
        _gaze.Step(dt, bearing, GuestAt != null ? GuestAttention : 0f, Net.ClockSync.ServerNow, SeedOf(Singer));
        lead.Basis = new Basis(Vector3.Up, _gaze.Body) * _leadRest;
        lead.SetGaze(_gaze.Head);
    }

    public override void _Ready()
    {
        var e = _plan.Event;
        _style = e.Genre switch
        {
            Genre.Rock => Audio.Cd.MusicStyle.Rock, Genre.Electronic => Audio.Cd.MusicStyle.Electronic,
            Genre.HipHop => Audio.Cd.MusicStyle.HipHop, Genre.Ballad or Genre.Jazz => Audio.Cd.MusicStyle.Chill, _ => Audio.Cd.MusicStyle.Pop,
        };
        float h = e.DeckHeight, z = _plan.Round ? 0 : -e.Depth * 0.35f;
        if (e.Genre == Genre.Jazz)
        {
            BuildBand(e, h);
            return;
        }
        float[] xs = e.Genre switch
        {
            Genre.Electronic => new[] { 0f },
            Genre.Rock => new[] { 0f, -5f, 5f, -1.5f },
            _ => new[] { 0f, -3.5f, 3.5f },
        };
        for (int i = 0; i < xs.Length; i++)
        {
            // the drummer (a band's fourth) sits back on a riser
            float back = e.Genre == Genre.Rock && i == 3 ? -4f : 0f;
            var at = _plan.StagePoint(xs[i], h, z + back);
            var face = (_plan.StagePoint(xs[i], h, z + back + 10f) - at) with { Y = 0 };
            float yaw = Mathf.Atan2(-face.X, -face.Z);
            var node = new SkinnedFigure
            {
                Name = $"Artist{i}", Position = at, MaterialOverride = HumanMeshBuilder.FigureMaterial(),
                Basis = new Basis(Vector3.Up, yaw),
            };
            var palette = HumanPalette.ForRider(e.Seed + i * 7);
            // a rock band's players play their instruments by the hand-object rules (#2560): a guitar, an electric
            // bass, and the kit the drummer keeps to — the fists built into their looks, the arms solved to the
            // instruments, the instruments placed from the hands' grip frames
            JazzInstruments.Kind? instrument = e.Genre == Genre.Rock && i > Singer ? i switch
            {
                1 => JazzInstruments.Kind.Guitar,
                2 => JazzInstruments.Kind.ElectricBass,
                _ => JazzInstruments.Kind.Kit,
            } : null;
            GripId grip = instrument is JazzInstruments.Kind.Guitar or JazzInstruments.Kind.ElectricBass ? GripId.Guitar
                : instrument is JazzInstruments.Kind.Kit ? GripId.Stick : GripId.None;
            HumanMeshBuilder.InstrumentKind? play = instrument is JazzInstruments.Kind.Guitar ? HumanMeshBuilder.InstrumentKind.Guitar
                : instrument is JazzInstruments.Kind.ElectricBass ? HumanMeshBuilder.InstrumentKind.Bass
                : instrument is JazzInstruments.Kind.Kit ? HumanMeshBuilder.InstrumentKind.Drums : null;
            node.Show(new FigureLook(palette, Grip: grip));
            var performer = new Performer
            {
                Node = node, Palette = palette, Offset = i * 3,
                MarkX = xs[i], MarkZ = z + back, Yaw = yaw,
                Roam = instrument is JazzInstruments.Kind.Kit ? 0f : i == Singer ? 0.6f : instrument != null ? 1.0f : 1.7f,
                Phase = i * 2.399f,
                Instrument = instrument, Grip = grip, Play = play,
            };
            if (play is { } pk)
            {
                // posed with its instrument's arms from the first frame, the instrument placed from the hand's grip frame
                var play0 = new HumanMeshBuilder.InstrumentPlay(pk, 0f);
                if (instrument is JazzInstruments.Kind.Kit)
                {
                    // the drummer keeps to the kit: seated at it, the sticks placed from the hands' grip frames
                    HumanMeshBuilder.PoseDrummer(node, play0);
                    var mounts = HumanMeshBuilder.MountsForDrummer(play0);
                    node.AddChild(JazzInstruments.Node(instrument.Value));   // the kit stands on the floor around the drummer
                    performer.StickItem = JazzInstruments.Node(JazzInstruments.Kind.Stick);
                    performer.StickOther = JazzInstruments.Node(JazzInstruments.Kind.Stick);
                    node.AddChild(performer.StickItem);
                    node.AddChild(performer.StickOther);
                    performer.StickItem.Transform = HumanMeshBuilder.StickNodeAt(mounts, true);
                    performer.StickOther.Transform = HumanMeshBuilder.StickNodeAt(mounts, false);
                }
                else
                {
                    HumanMeshBuilder.PoseStride(node, 0f, 0f, instrument: play0);
                    var mounts = HumanMeshBuilder.MountsFor(0f, 0f, instrument: play0);
                    performer.Held = JazzInstruments.Node(instrument.Value);
                    node.AddChild(performer.Held);
                    performer.Held.Transform = HumanMeshBuilder.GuitarNodeAt(mounts);
                }
            }
            else
            {
                HumanMeshBuilder.PoseStride(node, 0f, 0f);
                if (instrument is { } kind) node.AddChild(JazzInstruments.Node(kind));
            }
            AddChild(node);
            _people.Add(performer);
            _showing.Add(long.MinValue);
        }
        if (_people.Count > Singer) _leadRest = _people[Singer].Node.Basis;
    }

    // ---- the jazz quartet (#1394) -------------------------------------------------------------------------

    /// <summary>One player of the quartet: a pivot at the post (turned to face), the figure and its instrument as children, swaying as a node.</summary>
    private readonly List<(Node3D Pivot, Basis Yaw, float Phase)> _band = new();
    private bool _bandShown = true;

    /// <summary>
    /// A quartet at fixed posts of the deck (stage frame, x across, z towards the audience): the saxophonist at the front, the bassist stage left, the
    /// pianist stage right at a piano turned side-on (the stool pushed back), the drummer on the back line. Instruments are nodes
    /// (<see cref="JazzInstruments"/>), the figures idle skinned ones holding them; the sway is the pivot's roll.
    /// </summary>
    private void BuildBand(ConcertEvent e, float deck)
    {
        (float X, float Z, float FaceX, float FaceZ, JazzInstruments.Kind Kind)[] posts =
        {
            (-1.2f, -1.9f, 0f, 1f, JazzInstruments.Kind.Sax),
            (-4.3f, -3.0f, 0f, 1f, JazzInstruments.Kind.Bass),
            (4.0f, -3.6f, -1f, 0.35f, JazzInstruments.Kind.Piano),
            (1.4f, -5.1f, 0f, 1f, JazzInstruments.Kind.Kit),
        };
        for (int i = 0; i < posts.Length; i++)
        {
            var post = posts[i];
            var at = _plan.StagePoint(post.X, deck, post.Z);
            var face = (_plan.StagePoint(post.X + post.FaceX * 10f, deck, post.Z + post.FaceZ * 10f) - at) with { Y = 0 };
            var yaw = new Basis(Vector3.Up, Mathf.Atan2(-face.X, -face.Z));
            var pivot = new Node3D { Name = $"Band{i}", Position = at, Basis = yaw };
            var node = new SkinnedFigure { Name = $"Artist{i}", MaterialOverride = HumanMeshBuilder.FigureMaterial() };
            var palette = HumanPalette.ForRider(e.Seed + i * 7);
            node.Show(new FigureLook(palette));
            HumanMeshBuilder.PoseStride(node, 0f, 0f, ItemArmPose.Hold, 1f);
            pivot.AddChild(node);
            pivot.AddChild(JazzInstruments.Node(post.Kind));
            AddChild(pivot);
            _people.Add(new Performer
            {
                Node = node, Palette = palette, Offset = i * 3,
                MarkX = post.X, MarkZ = post.Z, Yaw = Mathf.Atan2(-face.X, -face.Z),
                Roam = 0f, Phase = i * 0.7f, Instrument = post.Kind,
            });
            _showing.Add(long.MinValue);
            _band.Add((pivot, yaw, i * 0.7f));
        }
    }

    /// <summary>The band sways a little to the beat, each on its own phase (the pivot's roll); out of sight while it is off for the encore.</summary>
    private void StepJazz()
    {
        var part = _desk.Jazz.Part;
        bool away = part is JazzPart.Call or JazzPart.Rest && _desk.HeldSection == null;
        if (away == _bandShown)
        {
            _bandShown = !away;
            foreach (var (pivot, _, _) in _band) pivot.Visible = _bandShown;
        }
        if (away) return;
        bool playing = _desk.Section is not (ShowSection.Blackout or ShowSection.WalkIn);
        float beat = _desk.Beat;
        for (int i = 0; i < _band.Count; i++)
        {
            var (pivot, yaw, phase) = _band[i];
            float roll = playing ? 0.045f * MathF.Sin(beat * MathF.PI * 0.5f + phase) : 0f;
            pivot.Basis = yaw * new Basis(Vector3.Back, roll);
        }
    }

    /// <summary>
    /// The singer's face (#1153, #2501) at <paramref name="heardT"/> (the listener's delayed song time): the song's mood on the
    /// brows, eyes and smile, then the lips on the CD's vocal, the jaw on the voice and its syllables, the lips' "oo" and "ee".
    /// Without a vocal analysis, or between songs, a closed-mouthed smile.
    /// </summary>
    private void Sing(Audio.Cd.CdInfo? song, double heardT, float dt)
    {
        if (_people.Count <= Singer || dt <= 0f) return;
        var face = Avatar.Face.FaceState.Neutral;
        face.Smile = 0.3f;
        if (song != null && heardT >= 0)
        {
            Audio.Cd.CdAnalysisRuntime.Sample(song, heardT, out _, out float kick);
            Audio.Cd.CdAnalysisRuntime.MelodyAt(song, heardT, out _, out float hold, out _);
            int phrase = (int)Math.Floor(GridBeats(song, heardT) / 8.0);
            Avatar.Face.DanceFace.Mood(ref face, Audio.Cd.SongMoodReader.At(song, heardT), kick, hold, phrase, SeedOf(Singer));
            if (Audio.Cd.CdAnalysisRuntime.SampleVocal(song, heardT + Audio.Cd.CdAnalysisRuntime.LipLead,
                    out float voice, out float syllable, out float vowel, out _, out float aperture, out float consonant))
                Avatar.Face.DanceFace.Sing(ref face, voice, syllable, vowel, 1f, aperture, consonant);
        }
        // the eyes make up the turn the head and body have not yet made (the lead looking at a guest)
        face.GazeX = Math.Clamp(face.GazeX + _gaze.Eyes, -1f, 1f);
        _singerFace.Step(_people[Singer].Node, face, null, dt, ease: Avatar.Face.FaceAnimator.LipEase);
    }

    /// <summary>The song's beat count from its real bar one, at <paramref name="songT"/> seconds into it (<c>RadioBody.BeatOf</c>'s count).</summary>
    private static double GridBeats(Audio.Cd.CdInfo song, double songT) =>
        (songT - song.BeatOffset) * song.Bpm / 60.0 - (song.Analysis?.Downbeat ?? 0);

    /// <summary>An artist's own number for the move picks and the faces: the same on every peer, from the show's seed.</summary>
    private uint SeedOf(int person) => Avatar.DancePick.Hash((uint)_plan.Event.Seed ^ (uint)(person + 1) * 0x9E3779B1u) | 1u;

    /// <summary>What an artist's move was picked from: the same key, the same move.</summary>
    private readonly record struct PickKey(int Cd, int Slot, int Section, float Bpm);
    private readonly List<PickKey> _pickKeys = new();
    private readonly List<int> _picks = new();

    /// <summary>
    /// One frame: each artist's move, on the beat. With a song, the dance is the song's (#2501): its own style (not the event's
    /// genre), the moves picked as a dancer picks them (<see cref="Avatar.DancePick"/>, by the section's feel, the tempo, no
    /// repeat of the last two), each on its own clock (x0.5, x1 or x2 to stay in the move's tempo range) and at the song as this
    /// listener hears it (<paramref name="heardT"/>, the PA's delay, eased), the energy from the song's mood. Without one, the desk's
    /// beat and the genre's style. Between songs they still roam about their marks, walking. Under a fast strobe (<paramref name="strobeHz"/>, on the rig's clock
    /// <paramref name="strobeT"/>) each flash shows a new pose, a move's hit picked at random, held until the next: the
    /// freeze-frame dance of a strobe.
    /// </summary>
    public void Step(float strobeHz = 0f, float strobeT = 0f, Audio.Cd.CdInfo? song = null, double heardT = -1, float dt = 0f)
    {
        Turn(dt);
        Sing(song, heardT, dt);
        if (_band.Count > 0)
        {
            StepJazz();
            return;
        }
        bool dancing = _desk.Section is not (ShowSection.Blackout or ShowSection.WalkIn);
        var cd = dancing && song is { Bpm: >= 1f } && heardT >= 0 && heardT <= song.Duration ? song : null;
        var style = cd?.Style ?? _style;
        double gridBeats = cd != null ? GridBeats(cd, heardT) : _desk.Beat;
        int bar = (int)Math.Floor(gridBeats / 4.0);
        int slot = (int)Math.Floor(bar / (double)HumanMeshBuilder.BarsPerMove);
        var mood = cd != null ? Audio.Cd.SongMoodReader.At(cd, heardT) : Audio.Cd.SongMood.Neutral;
        int energyStep = Math.Clamp((int)(mood.Energy * 2.999f), 0, 2);
        int moves = HumanMeshBuilder.MoveCount(style);
        uint flashHash = 0;
        int flashFrame = 0;
        if (dancing && strobeHz > 0f)
        {
            // a flash's pose: one of each move's eight hits (on the beats), so few poses to build
            flashHash = (uint)(int)MathF.Floor(strobeT * strobeHz) * 2654435761u;
            flashHash ^= flashHash >> 15;
            flashFrame = (int)(flashHash % 8u) * PerBeat;
        }
        var section = cd != null ? Items.RadioBody.SectionOfBar(cd.Id, bar, slot * HumanMeshBuilder.BarsPerMove, out _) : new DanceSlotMusic(1, 0, false);
        // the deck, shrunk by a metre at its edges: how far a roam may carry an artist
        var ev = _plan.Event;
        float deckHw = ev.Width / 2f;
        float minX = -deckHw + 1f, maxX = deckHw - 1f;
        float minZ = _plan.Round ? -deckHw + 1f : -ev.Depth + 1f, maxZ = _plan.Round ? deckHw - 1f : -1f;
        float deckY = ev.DeckHeight;
        // the roam runs on the shared show clock (the same on every peer, as the concert itself does)
        float roamT = (float)(Net.ClockSync.ServerNow % 86400.0);
        float swayBpm = MathF.Max(40f, cd?.Bpm ?? ev.Bpm);
        for (int p = 0; p < _people.Count; p++)
        {
            var person = _people[p];
            var node = person.Node;
            bool musician = person.Play != null;
            // where they are now: a slow roam about their mark, so the stage is not a row of statues
            float speed = 0f, phase = 0f;
            if (person.Roam > 0f)
            {
                const float wx = 0.33f, wz = 0.21f;
                float ax = roamT * wx + person.Phase, az = roamT * wz + person.Phase * 1.7f + 1.3f;
                float x = Math.Clamp(person.MarkX + person.Roam * MathF.Sin(ax), minX, maxX);
                float zz = Math.Clamp(person.MarkZ + person.Roam * 0.55f * MathF.Sin(az), minZ, maxZ);
                node.Position = _plan.StagePoint(x, deckY, zz);
                // their velocity, m/s, for the gait: walking, the legs step and the upper body dances on
                float vx = person.Roam * wx * MathF.Cos(ax), vz = person.Roam * 0.55f * wz * MathF.Cos(az);
                speed = MathF.Sqrt(vx * vx + vz * vz);
                phase = Mathf.PosMod(person.Phase + roamT * 0.8f, 1f);
            }
            // how they hold themselves: the audience with a slow look round, a musician's sway on the beat
            // (the lead's turn is the gaze's, set by Turn)
            if (p != Singer)
            {
                var basis = new Basis(Vector3.Up, person.Yaw + 0.3f * MathF.Sin(roamT * 0.09f + person.Phase * 2.3f));
                if (musician && dancing)
                    basis *= new Basis(Vector3.Back, 0.045f * MathF.Sin(roamT * (swayBpm / 60f) * MathF.PI + person.Phase));
                node.Basis = basis;
            }
            int move = -1, frame = 0;
            float scale = 1f;
            if (dancing && !musician)
            {
                move = PickMove(p, style, slot, cd, section);
                if (flashHash != 0) move = (int)((flashHash >> 4) + (uint)person.Offset * 7u) % moves;
                else if (cd != null)
                {
                    float danceBpm = section.Bpm > 0f ? section.Bpm : cd.Bpm;   // a hard drop's kicks are at twice its grid
                    scale = DanceTempo.Scale(danceBpm, HumanMeshBuilder.TempoOf(style, move)) * (danceBpm / cd.Bpm);
                }
                DanceClock.At(gridBeats, scale, out _, out float barPhase, out int moveBar);
                // the frame within the move's two bars, snapped
                frame = flashHash != 0 ? flashFrame : (int)MathF.Floor(((moveBar & 1) * 4f + barPhase * 4f) * PerBeat) % (8 * PerBeat);
            }
            // the gait and the playing motion join the key while the artist walks or plays, so the legs step and the
            // hands move (quantised: the pose cache is what keeps concerts cheap); a musician keeps to their instrument
            int speedQ = (int)Math.Clamp(speed * 10f, 0f, 7f);
            int phaseQ = speedQ > 0 ? (int)(phase * 16f) & 15 : 0;
            float beatFrac = (float)(gridBeats - Math.Floor(gridBeats));
            int instrQ = musician ? (int)(beatFrac * 8f) & 7 : 0;
            long key = ((long)style << 40) | ((long)(move + 1) << 24) | ((long)(section.SectionKind & 3) << 22) | ((long)energyStep << 20)
                | (long)frame | ((long)speedQ << 8) | ((long)phaseQ << 12) | ((long)instrQ << 16);
            if (_showing[p] == key) continue;
            float fBeats = (frame + 0.5f) / PerBeat;
            int fBar = (int)(fBeats / 4f);
            float fBarPhase = fBeats / 4f - fBar, fPhase = fBeats - MathF.Floor(fBeats);
            // a restyle to or from a lit style (#311) is a new look; a pose only moves the bones
            node.Show(new FigureLook(person.Palette, Grip: person.Grip));
            var dance = dancing && !musician
                ? new DanceParams(style, move, fPhase, fBarPhase, fBar, 1f, Level: cd != null ? 0.65f + 0.15f * energyStep : 0.8f, Section: section.SectionKind)
                : (DanceParams?)null;
            HumanMeshBuilder.InstrumentPlay? play = person.Play is { } pk ? new HumanMeshBuilder.InstrumentPlay(pk, beatFrac) : null;
            if (play is { Kind: HumanMeshBuilder.InstrumentKind.Drums } pd)
            {
                // the drummer keeps to the kit: seated at it, the arms solved to the sticks on the beat
                HumanMeshBuilder.PoseDrummer(node, pd);
                var mounts = HumanMeshBuilder.MountsForDrummer(pd);
                if (person.StickItem is { } si) si.Transform = HumanMeshBuilder.StickNodeAt(mounts, true);
                if (person.StickOther is { } so) so.Transform = HumanMeshBuilder.StickNodeAt(mounts, false);
            }
            else
            {
                HumanMeshBuilder.PoseStride(node, speed, phase, ItemArmPose.None, 0f, dance: dance, instrument: play);
                if (play is { } pl)
                {
                    // the instrument placed from the hand's grip frame at this pose (rule 2: the object is the hand's child)
                    var mounts = HumanMeshBuilder.MountsFor(speed, phase, ItemArmPose.None, 0f, dance, null, null, pl);
                    if (person.Held is { } held) held.Transform = HumanMeshBuilder.GuitarNodeAt(mounts);
                }
            }
            _showing[p] = key;
        }
    }

    /// <summary>
    /// The table move artist <paramref name="person"/> does in move slot <paramref name="slot"/>: with a song, picked by what the
    /// song is there (section, feel, tempo) and never the last two again; without, by the slot alone. Kept while the music is the same.
    /// </summary>
    private int PickMove(int person, Audio.Cd.MusicStyle style, int slot, Audio.Cd.CdInfo? cd, in DanceSlotMusic section)
    {
        var key = new PickKey(cd?.Id ?? 0, slot, section.SectionIndex, section.Bpm);
        while (_picks.Count <= person) { _pickKeys.Add(default); _picks.Add(-1); }
        if (_picks[person] >= 0 && _pickKeys[person] == key) return _picks[person];
        var energy = HumanMeshBuilder.MoveEnergy(style);
        int move = cd != null
            ? DancePick.Pick(slot, (int)style, SeedOf(person), false, section, new Items.RadioBody.Slots(cd.Id), energy, HumanMeshBuilder.MoveTempo(style), breaks: false).Index
            : DancePick.Pick(slot, (int)style, SeedOf(person), false, section, section, section, energy).Index;
        _pickKeys[person] = key;
        return _picks[person] = move;
    }
}
