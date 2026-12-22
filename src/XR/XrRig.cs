using Godot;
using UnitSport.Player;
using UnitSport.Core;

namespace UnitSport.XR;

/// <summary>
/// The headset and the two controllers, carried by whatever camera the game wants to look
/// through.
///
/// <para>
/// The game keeps placing its cameras exactly as it does flat: a player's first-person eye, a
/// cockpit eye on the car body, the spectator. Whenever one of them is made current this takes
/// it as the <see cref="Anchor"/> and makes its own XR camera current again. Every frame, after
/// the game has placed the anchor, the tracking space is put so that the head, at the pose it
/// had when last recentred, sits exactly on the anchor; moving your real head moves you from
/// there. In a vehicle the anchor carries the body's pitch and roll, so the cockpit stays put
/// around you; on foot it only yaws (the player's VR eyes are level, <see cref="FootPlayer"/>).
/// </para>
///
/// <para>
/// The head is then written back onto the player's own camera, so everything that aims along
/// <see cref="FootPlayer.Camera"/> (guns, the camera item, birds being looked at) aims where
/// you look.
/// </para>
/// </summary>
public partial class XrRig : Node3D, Core.IOriginShiftAware
{
    /// <summary>On foot, the right stick snaps the body round by this much.</summary>
    /// <summary>A smooth turn at full right stick, radians per second (#439).</summary>
    private const float SmoothTurnRate = 2.2f;
    /// <summary>Hold the right stick in this long to recentre on where the head is now.</summary>
    private const float RecentreHold = 0.8f;

    public Camera3D? Anchor { get; private set; }

    /// <summary>The headset camera's near plane (a doorway shortens it, Interiors/DoorPortals).</summary>
    public const float HeadNear = 0.05f;

    /// <summary>The headset camera and tracking origin, for the monitor's eye views.</summary>
    internal XRCamera3D Head => _camera;
    /// <summary>The headset's own viewport: what the GPU spends a VR frame on (PerfRecorder times it).</summary>
    internal SubViewport HeadsetView => _view;
    /// <summary>A standalone headset's dynamic resolution; null elsewhere.</summary>
    internal XrDynamicResolution? Resolution { get; private set; }
    internal XROrigin3D Origin => _origin;

    private SubViewport _view = null!;
    private XrMonitor _monitor = null!;
    private XROrigin3D _origin = null!;
    private XRCamera3D _camera = null!;
    private XRController3D _left = null!, _right = null!;
    private XrPad _pad = null!;
    private XrWristMenu _wrist = null!;
    private XrWristRing _ring = null!;
    private int? _ringShot;
    private XrCabControls _cab = null!;
    private XrTeleport _teleport = null!;
    private XrWatch _watch = null!;
    private XrStaminaRing _stamina = null!;   // #1225
    private XrMap _map = null!;
    private XrPhone _phone = null!;
    private XrClimb _climb = null!;

    /// <summary>Opens or shuts the hand-held map (#439, the wrist menu's entry).</summary>
    public void ToggleHandMap() => _map.Toggle(Anchor?.GetParent() as FootPlayer);
    private bool _leftHanded;
    private Vector3 _prevLeftLocal, _prevRightLocal;
    private float _flapCooldown;

    /// <summary>Following a camera in the world: not the title's backdrop, not before any camera.</summary>
    public bool InWorld => Anchor != null && !_anchorIsBackdrop;

    /// <summary>The (logical) right controller's aim pose, -Z along the pointer; null when not tracked.</summary>
    public Transform3D? AimHand => _right.GetHasTrackingData() ? _right.GlobalTransform : null;
    private XrHands _hands = null!;
    private XrUi _ui = null!;
    private MeshInstance3D _vignette = null!;
    private MeshInstance3D _space = null!;
    private ShaderMaterial _spaceMat = null!;
    /// <summary>In the loading space: the headset camera's world mask, kept to put back.</summary>
    private bool _inSpace, _spaceShot;
    private uint _worldCull;
    private ShaderMaterial _vignetteMat = null!;

    /// <summary>Tracking space → anchor: the inverse of the (yaw-only) head pose at the last recentre.</summary>
    private Transform3D _calib = Transform3D.Identity;
    private bool _calibrated;
    private float _trackedFor;

    // the anchor as the game left it, and the head we wrote back over it, to tell them apart
    private Transform3D _lastAnchor = Transform3D.Identity, _lastHead = Transform3D.Identity;
    private Vector3 _prevAnchorPos;
    private float _prevAnchorYaw;
    private float _vignetteLevel;
    /// <summary>All black, fading back to clear: the cover for a cut (<see cref="Blink"/>).</summary>
    private float _blink;
    /// <summary>Where each controller node's hand is held: the wheel rim moves it off the controller (<see cref="XrHands"/>).</summary>
    private Node3D _leftMarker = null!, _rightMarker = null!;
    /// <summary>The real hands (#648), on each physical hand's grip pose: a left-handed swap moves the nodes, not these.</summary>
    private XRController3D _leftGrip = null!, _rightGrip = null!;
    private XrHand _leftHand = null!, _rightHand = null!;
    /// <summary>The player whose skin and gloves the hands wear: the last one the rig followed.</summary>
    private FootPlayer? _handsLook;
    private Avatar.HumanPalette? _handsPalette;
    /// <summary>The heading kept for an anchor that is not a player's, taken when it was adopted.</summary>
    private float _heldYaw;
    private bool _anchorIsBackdrop, _holdPending;

    private bool _snapArmed = true;
    private float _recentreHeld;
    private bool _recentreDone;

    // skiing
    private Vector3 _prevLeft, _prevRight;

    /// <summary>
    /// The origin moved (#185): where the rig was and where the hands were are somewhere else in
    /// world space, or the comfort vignette and the hand velocities read the shift as motion.
    /// </summary>
    public void OnOriginShifted(Core.OriginShift shift)
    {
        _lastAnchor = shift.Apply(_lastAnchor);
        _lastHead = shift.Apply(_lastHead);
        _prevAnchorPos = shift.Point(_prevAnchorPos);
        _prevLeft = shift.Point(_prevLeft);
        _prevRight = shift.Point(_prevRight);
    }
    private float _pole;
    private float _snowBuzz;

    public override void _Ready()
    {
        // after every game node has placed its camera this frame
        ProcessPriority = 1000;
        ProcessMode = ProcessModeEnum.Always;
        TopLevel = true;

        // The headset renders its own viewport (the documented way to keep the desktop window for
        // something else): the window keeps showing the game's camera, which XrMonitor turns into
        // the monitor view. Same World3D as the game: a SubViewport finds its parent's.
        _view = new SubViewport
        {
            Name = "Headset",
            UseXR = !XrSession.Simulated,
            RenderTargetUpdateMode = XrSession.Simulated ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.Always,
            GuiDisableInput = true,
            Size = new Vector2I(1832, 1920),   // the runtime overrides it with the eye size
        };
        // "--xrsim --xrload": the headset drawn as a Quest 2's two eyes at Link's default (one
        // picture of both eyes' pixels), so a frame-time check without a headset pays for it
        if (XrSession.LoadTest)
        {
            _view.Size = new Vector2I(2 * 1832, 1920);
            _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        }
        if (XrSession.Stats) _load = new double[3];
        AddChild(_view);
        if (_load != null) RenderingServer.ViewportSetMeasureRenderTime(_view.GetViewportRid(), true);
        _origin = new XROrigin3D { Name = "Origin", Current = true };
        _view.AddChild(_origin);
        _camera = new XRCamera3D
        {
            Name = "Head",
            Near = HeadNear,
            Far = Core.GameSettings.Current.CameraFar,
            // the player's own body is for the monitor: from inside the head it fills the view
            CullMask = 0xFFFFFu & ~XrSession.SpectatorOnlyLayer,
        };
        _origin.AddChild(_camera);
        _left = new XRController3D { Name = "Left", Tracker = "left_hand", Pose = "aim" };
        _right = new XRController3D { Name = "Right", Tracker = "right_hand", Pose = "aim" };
        _origin.AddChild(_left);
        _origin.AddChild(_right);
        _leftMarker = new Node3D { Name = "LeftMarker" };
        _rightMarker = new Node3D { Name = "RightMarker" };
        _left.AddChild(_leftMarker);
        _right.AddChild(_rightMarker);
        _leftGrip = new XRController3D { Name = "LeftGrip", Tracker = "left_hand", Pose = "grip" };
        _rightGrip = new XRController3D { Name = "RightGrip", Tracker = "right_hand", Pose = "grip" };
        _origin.AddChild(_leftGrip);
        _origin.AddChild(_rightGrip);
        _leftHand = new XrHand(right: false);
        _rightHand = new XrHand(right: true);
        _leftGrip.AddChild(_leftHand);
        _rightGrip.AddChild(_rightHand);

        _vignetteMat = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://shaders/xr_vignette.gdshader"),
            RenderPriority = (int)Material.RenderPriorityMax,   // over everything, the UI panel included
        };
        _vignette = new MeshInstance3D
        {
            Name = "Vignette",
            Mesh = new QuadMesh { Size = new Vector2(2f, 2f) },
            MaterialOverride = _vignetteMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // the shader draws it over the whole view; it must never be culled
            ExtraCullMargin = 16384f,
            Visible = false,
            Layers = XrSession.HeadsetOnlyLayer,
        };
        _camera.AddChild(_vignette);

        // the loading space (#1101): round the head while the world loads, in place of the world
        _spaceMat = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://shaders/xr_loading_space.gdshader"),
            RenderPriority = (int)Material.RenderPriorityMin,
        };
        _space = new MeshInstance3D
        {
            Name = "LoadingSpace",
            Mesh = new SphereMesh { Radius = 40f, Height = 80f, RadialSegments = 32, Rings = 16 },
            MaterialOverride = _spaceMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
            Layers = XrSession.HeadsetOnlyLayer,
        };
        _camera.AddChild(_space);
        _spaceShot = XrSession.Simulated && CmdArgs.Has("--xrspace");

        _pad = new XrPad(_left, _right);
        XrProfile.Watch();
        // the headset's own recentre (holding the Meta button) moves the tracking space: ours and the panel follow
        if (XRServer.FindInterface("OpenXR") is OpenXRInterface recentring) recentring.PoseRecentered += Recentre;
        _hands = new XrHands(_left, _leftMarker, _right, _rightMarker);
        _ui = new XrUi(_camera, _right, _left);
        AddChild(_ui);
        _wrist = new XrWristMenu(this);
        AddChild(_wrist);
        _ring = new XrWristRing(this, _wrist);
        AddChild(_ring);
        _ring.ComposeOn(_origin);   // after its _Ready made its picture and quad
        if (XrSession.Simulated) _ringShot = CmdArgs.Int("--xrring");
        _cab = new XrCabControls(_left, _right);
        AddChild(_cab);
        _teleport = new XrTeleport();
        AddChild(_teleport);
        // on the drawn left hand's wrist, so it is where the hand is, the wheel's rim included (#1097)
        _watch = new XrWatch();
        _leftHand.AddChild(_watch);
        _stamina = new XrStaminaRing();
        _watch.AddChild(_stamina);
        _map = new XrMap(_right);
        _left.AddChild(_map);
        _climb = new XrClimb(_left, _right);
        _phone = new XrPhone(this, _left, _right, _leftGrip, _rightGrip, _leftHand, _rightHand);
        ApplyHands();
        Notice = new XrNotice();
        AddChild(Notice);
        if (XrSession.Simulated) Notice.CallDeferred(XrNotice.MethodName.Show, "VR", "simulated");
        _monitor = new XrMonitor(this) { Name = "Monitor" };
        AddChild(_monitor);
        if (Platform.IsStandaloneVr && !XrSession.Simulated && XRServer.FindInterface("OpenXR") is OpenXRInterface openxr)
        {
            Resolution = new XrDynamicResolution(_view, openxr);
            AddChild(Resolution);
        }

        _camera.Current = true;

        // "--xrheadshot <png> [seconds]": what the headset camera itself renders, saved to a file
        // (with --xrsim the headset viewport is otherwise not drawn); for checks of the panel
        if (CmdArgs.Value("--xrheadshot") is { } path)
        {
            double wait = CmdArgs.Double("--xrheadshot", 2) ?? 2.0;
            if (XrSession.Simulated)
            {
                _view.Size = new Vector2I(1152, 648);
                _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
            }
            GetTree().CreateTimer(wait).Timeout += () =>
            {
                var err = _view.GetTexture().GetImage().SavePng(path);
                GD.Print($"[xr] headset shot {(err == Error.Ok ? "saved" : "FAILED")}: {path}");
            };
        }
        Core.GameSettings.Changed += OnSettings;
        ApplyQuality();
    }

    public override void _ExitTree()
    {
        if (XRServer.FindInterface("OpenXR") is OpenXRInterface openxr) openxr.PoseRecentered -= Recentre;
        Core.GameSettings.Changed -= OnSettings;
        XrProfile.Unwatch();
    }

    private void OnSettings()
    {
        _camera.Far = Core.GameSettings.Current.CameraFar;
        ApplyQuality();
        ApplyHands();
        XrSession.ApplyRefresh();
        XrSession.ApplySpaceWarp();
    }

    /// <summary>
    /// The headset's picture, set on its own viewport: the project's render settings are the
    /// window's. Over Link the picture is video-encoded, so what matters most is that it holds
    /// still: MSAA (TAA ghosts and FXAA crawls as the head moves), no debanding noise, and
    /// foveated shading for the frame time (docs/notes/xr/air-link.md).
    /// </summary>
    private void ApplyQuality()
    {
        var s = Core.GameSettings.Current;
        _view.Msaa3D = s.VrMsaa switch
        {
            >= 8 => Viewport.Msaa.Msaa8X,
            >= 4 => Viewport.Msaa.Msaa4X,
            >= 2 => Viewport.Msaa.Msaa2X,
            _ => Viewport.Msaa.Disabled,
        };
        _view.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        _view.UseTaa = false;
        _view.UseDebanding = false;
        _view.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        // a standalone headset scales by its render region instead (XrDynamicResolution, #1112)
        _view.Scaling3DScale = Platform.IsStandaloneVr ? 1f : s.VrRenderScale;
        // only on GPUs with variable rate shading; ignored elsewhere. A standalone headset's foveation is its level
        // (XrSession.ApplyFoveation): the mode stays on for its density map
        _view.VrsMode = s.VrFoveation || Platform.IsStandaloneVr ? Viewport.VrsModeEnum.XR : Viewport.VrsModeEnum.Disabled;
        XrSession.ApplyFoveation();
    }

    /// <summary>The one-line notices (recentred, monitor view), on the monitor and the panel.</summary>
    internal XrNotice Notice { get; private set; } = null!;

    /// <summary><c>--xrload</c>: frames, frame ms and headset GPU ms summed since the last report.</summary>
    private double[]? _load;
    private bool _eyesSaid;

    /// <summary>Every 5 s under <c>--xrload</c>: the frame time and what the headset view cost the GPU.</summary>
    private void ReportLoad(double delta)
    {
        if (_load == null) return;
        _load[0]++;
        _load[1] += delta * 1000.0;
        _load[2] += RenderingServer.ViewportGetMeasuredRenderTimeGpu(_view.GetViewportRid());
        if (_load[1] < 5000.0) return;
        double n = _load[0];
        if (!XrSession.Simulated && !_eyesSaid && XRServer.PrimaryInterface is { } xr && (_eyesSaid = true))
            GD.Print($"[xr] eyes {xr.GetRenderTargetSize()} x{_view.Scaling3DScale:F2}, {RenderingServer.GetCurrentRenderingMethod()}, MSAA {_view.Msaa3D}");
        GD.Print($"[xr] load: frame {_load[1] / n:F1} ms, headset gpu {_load[2] / n:F1} ms, "
            + $"{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame) / 1e6:F1} M prims, "
            + $"{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draws, "
            + (Resolution is { } dyn ? $"resolution {dyn.Scale * 100:F0} %, " : "")
            + $"physics {Engine.PhysicsTicksPerSecond} Hz, "
            + $"{Performance.GetMonitor(Performance.Monitor.Physics3DActiveObjects):F0} active bodies, "
            + $"{Performance.GetMonitor(Performance.Monitor.Physics3DCollisionPairs):F0} pairs, "
            + $"{Performance.GetMonitor(Performance.Monitor.Physics3DIslandCount):F0} islands, "
            + $"{Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000:F1} ms");
        Array.Clear(_load);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        ReportLoad(delta);
        // the window's camera is the game's: the player's eye, a cockpit, the spectator, a shot
        var current = GetViewport().GetCamera3D();
        if (current != Anchor && current != null)
        {
            Anchor = current;
            _heldYaw = YawOf(current.GlobalBasis);
            _anchorIsBackdrop = false;
            for (var n = current.GetParent(); n != null; n = n.GetParent())
                if (n is Ui.TitleDiorama) _anchorIsBackdrop = true;
            // held from where it is on the next frame: when it turns current it may not be placed yet
            _holdPending = _anchorIsBackdrop;
            // the window's copy of the game camera never shows the headset-only parts
            // (with --xrsim the window is the only view, so it keeps them)
            if (!XrSession.Simulated) Anchor.CullMask &= ~XrSession.HeadsetOnlyLayer;
            Anchor.CullMask &= ~XrSession.SpectatorOnlyLayer;
        }
        if (Anchor != null && !IsInstanceValid(Anchor)) Anchor = null;

        UpdateTonemap();


        var head = _camera.Transform;
        bool tracking = head.Origin != Vector3.Zero;
        _trackedFor = tracking ? _trackedFor + dt : 0f;
        // the first good head pose a moment after start is where you sit or stand: centre on it
        if (!_calibrated && _trackedFor > 0.5f) Recentre();

        var player = Anchor?.GetParent() as FootPlayer;
        ReseatOnRideChange(player);
        UpdateAnchor(player);
        SkipWarpOnJump();
        var calibrated = _calib * head;

        HandleSticks(player, calibrated, dt);
        // the cab's levers, then the hands: a grip that holds a lever, the wheel or worked a door
        // is not a shoulder press (#438)
        _cab.Update(player, _lastAnchor);
        // climbing (#439) before the hands: a grip on rock is a hold, not a grab
        _climb.Update(player, dt);
        bool leftClaimed = _cab.LeftHeld || _climb.LeftHeld, rightClaimed = _cab.RightHeld || _climb.RightHeld;
        // the phone (#920): out of the front pocket into the holding hand, whose grip then holds it
        _phone.Update(player, _camera.GlobalTransform, _leftHanded, dt);
        // the aim nodes are already swapped for left-handed play: the holding hand is always _left's
        leftClaimed |= _phone.HoldingGripClaimed;
        rightClaimed |= _phone.FreeGripClaimed;
        _hands.Update(player, _camera.GlobalTransform, dt, leftClaimed, rightClaimed);
        UpdateRealHands(player, dt);
        _pad.LeftGripBusy = _hands.LeftBusy || leftClaimed;
        _pad.RightGripBusy = _hands.RightBusy || rightClaimed;
        _pad.BodyStick = BodyFlight(player, dt);
        _map.Update(player);
        // the watch on the placed left hand, then the ring over it, aimed by the physical right hand
        _watch.Tick(player, _leftHand.Visible, _leftHand.WatchSpot, dt);
        PalmUp(player, dt);
        _stamina.Tick(player, dt);
        // "--xrring <wedge>" with --xrsim: the ring held open before the eyes, that wedge lit, for a headset shot
        if (_ringShot is int lit) _ring.ShowForShot(_camera.GlobalTransform, lit);
        else _ring.Update(_camera.GlobalTransform, _watch.GlobalTransform, _watch.Visible, _leftHanded ? _left : _right, player, InWorld && !Ui.LoadingScreen.Active, dt);   // no wheel over a load
        _pad.SuppressRight = _ring.IsOpen;
        _pad.Update(player, calibrated, uiActive: _ui.Pointing || _map.Pointing || _ring.HoldsTrigger, uiLeft: _ui.Pointing && _ui.PointsLeft, dt);
        UpdateHandAim();
        ShareHands(player);
        _ui.UpdatePanel(dt);
        UpdateSki(player, calibrated, dt);
        UpdateVignette(player, dt);
        UpdateLoadingSpace();

        // the player aims and is heard from where its head really is
        if (player != null && Anchor != null)
        {
            _lastHead = _camera.GlobalTransform.Orthonormalized();
            Anchor.GlobalTransform = _lastHead;
        }
        // --xrsim shows the window, not a headset: on the title, show it from the held head too,
        // or the backdrop drifts away from the panel the headset would be looking at
        else if (XrSession.Simulated && _anchorIsBackdrop && Anchor != null)
            Anchor.GlobalTransform = _camera.GlobalTransform.Orthonormalized();
    }

    /// <summary>
    /// The real hands (#648): each on its own side's grip pose, or on the rim where <see cref="XrHands"/>
    /// holds the wheel, wearing the player's skin and gloves, its fingers from the tracker or the controller.
    /// </summary>
    private void UpdateRealHands(FootPlayer? player, float dt)
    {
        if (player != null) _handsLook = player;
        // a palette compares by value: only a new skin or new clothes rebuild the hands
        if (_handsLook != null && IsInstanceValid(_handsLook) && _handsLook.WalkPalette != _handsPalette)
        {
            _handsPalette = _handsLook.WalkPalette;
            var look = Avatar.HumanMeshBuilder.HandsOf(_handsPalette);
            _leftHand.SetLook(look);
            _rightHand.SetLook(look);
        }
        // the physical left hand is the left node unless play is left-handed (#439)
        PlaceHand(_leftHand, _leftGrip, _leftHanded ? _right : _left, _leftHanded ? _rightMarker : _leftMarker, dt);
        PlaceHand(_rightHand, _rightGrip, _leftHanded ? _left : _right, _leftHanded ? _leftMarker : _rightMarker, dt);

        // --xrhands with --xrsim: held up before the eyes for a headset shot, the left a thumbs-up, the right pointing
        if (XrSession.Simulated && Core.CmdArgs.Has("--xrhands"))
        {
            var eye = _camera.GlobalTransform;
            // held as a Touch controller is: the handle (−Z) leaning 40° forward from upright
            var hold = new Basis(Vector3.Right, 0.69f);
            _leftHand.Visible = _rightHand.Visible = true;
            _leftHand.GlobalTransform = eye * new Transform3D(new Basis(Vector3.Up, -0.35f) * hold, new Vector3(-0.13f, -0.12f, -0.34f));
            _rightHand.GlobalTransform = eye * new Transform3D(new Basis(Vector3.Up, 0.35f) * hold, new Vector3(0.13f, -0.12f, -0.34f));
            _leftHand.Hold(1f, 1f, 0f);
            _rightHand.Hold(1f, 0f, 1f);
        }
    }

    private static void PlaceHand(XrHand hand, XRController3D grip, XRController3D ctl, Node3D marker, float dt)
    {
        // a controller that is not tracked sits at the origin, inside the head: not drawn then
        hand.Visible = grip.GetHasTrackingData();
        if (!hand.Visible) return;
        hand.Drive(ctl, dt);
        // on the wheel the closed hand's middle is the point held on the rim
        if (marker.Position != Vector3.Zero) hand.GlobalPosition = marker.GlobalPosition;
        else hand.Position = Vector3.Zero;
    }

    private Vector3 _aimZero;
    private FootPlayer? _handsOn;

    /// <summary>
    /// The real hands for the avatar (#439): on foot, each hand from the eyes in the body's yaw
    /// frame, written on the player and replicated in its pose so every peer's figure reaches
    /// where they are. Cleared off foot and when a hand is not tracked.
    /// </summary>
    private void ShareHands(FootPlayer? player)
    {
        if (_handsOn != null && _handsOn != player && IsInstanceValid(_handsOn)) _handsOn.VrHands = null;
        _handsOn = player;
        if (player == null) return;
        // --xrhands with --xrsim: a fixed pose (right hand raised ahead, left at the hip) to see the figure take it
        if (XrSession.Simulated && Core.CmdArgs.Has("--xrhands") && player.Ride == RideKind.OnFoot)
        {
            player.VrHands = new Avatar.HumanMeshBuilder.VrArms(new Vector3(0.25f, 0.15f, -0.45f), new Vector3(-0.25f, -0.75f, 0f));
            return;
        }
        if (player.Ride != RideKind.OnFoot || player.RidingWith != 0 || !_left.GetHasTrackingData() || !_right.GetHasTrackingData())
        {
            player.VrHands = null;
            return;
        }
        var eye = _camera.GlobalPosition;
        var body = new Basis(Vector3.Up, player.GlobalRotation.Y).Inverse();
        // the logical right hand uses: left-handed, the nodes are already swapped (#439)
        player.VrHands = new Avatar.HumanMeshBuilder.VrArms(body * (_right.GlobalPosition - eye), body * (_left.GlobalPosition - eye));
    }

    /// <summary>
    /// Flying with the arms (#438), as a stick added to the left one (up +y, right +x): the pigeon
    /// flaps when both hands beat down; the wingsuit, arms spread, rolls toward the lower hand; a
    /// canopy's brakes are the hands pulled down, one to turn, both to slow and flare.
    /// </summary>
    private Vector2 BodyFlight(FootPlayer? player, float dt)
    {
        var head = _camera.Transform;
        var l = _left.Position - head.Origin;
        var r = _right.Position - head.Origin;
        float vl = (_left.Position.Y - _prevLeftLocal.Y) / Mathf.Max(dt, 1e-3f);
        float vr = (_right.Position.Y - _prevRightLocal.Y) / Mathf.Max(dt, 1e-3f);
        _prevLeftLocal = _left.Position;
        _prevRightLocal = _right.Position;
        _flapCooldown -= dt;
        if (player == null || player.RidingWith != 0 || !_left.GetHasTrackingData() || !_right.GetHasTrackingData())
            return Vector2.Zero;

        switch (player.Ride)
        {
            case RideKind.Pigeon:
                // both wings beat down together, from about the shoulders
                if (vl < -1.6f && vr < -1.6f && _flapCooldown <= 0f && MouseCapture.Mode == Input.MouseModeEnum.Captured)
                {
                    _flapCooldown = 0.3f;
                    XrPad.Tap(Core.PlayerInput.Jump);
                }
                return Vector2.Zero;
            case RideKind.Wingsuit:
            {
                // arms out: the lower hand is the wing that dips
                if ((_left.Position - _right.Position).Length() < 1.0f) return Vector2.Zero;
                return new Vector2(Mathf.Clamp((l.Y - r.Y) / 0.3f, -1f, 1f), 0f);
            }
            case RideKind.Parachute or RideKind.Paraglider:
            {
                // the toggles hang at the shoulders: pulled down, a brake
                float bl = Mathf.Clamp((-l.Y - 0.3f) / 0.35f, 0f, 1f), br = Mathf.Clamp((-r.Y - 0.3f) / 0.35f, 0f, 1f);
                return new Vector2(br - bl, -Mathf.Min(bl, br));
            }
            default:
                return Vector2.Zero;
        }
    }

    /// <summary>The right hand across the view since it was zeroed, as a stick (<see cref="XrSession.HandAim"/>).</summary>
    private void UpdateHandAim()
    {
        var local = _camera.GlobalTransform.AffineInverse() * _right.GlobalPosition;
        if (XrSession.HandAimZeroAsked)
        {
            XrSession.HandAimZeroAsked = false;
            _aimZero = local;
        }
        var d = local - _aimZero;
        XrSession.HandAim = new Vector2(d.X, -d.Y) / 0.15f;
    }

    /// <summary>Puts the tracking space so the calibrated head sits on the anchor.</summary>
    private void UpdateAnchor(FootPlayer? player)
    {
        if (Anchor == null) return;
        var at = Anchor.GlobalTransform.Orthonormalized();
        // A frame where the game did not place its camera again still holds the head we wrote
        // back: carrying on from that would walk the origin away by the head's offset each frame.
        if (player != null && at.IsEqualApprox(_lastHead)) at = _lastAnchor;

        // A player's camera is VR-aware: level on foot, the body's frame in a vehicle. Anything
        // else (the title's turning backdrop, the spectator, a filmed shot) is followed in position
        // only: a camera that orbits or pans on its own would spin the world round the player.
        var basis = player != null ? at.Basis : new Basis(Vector3.Up, _heldYaw);
        // the title's backdrop camera drifts round the valley on its own: in VR you stand still
        // where it started instead of being carried
        if (_anchorIsBackdrop && !_holdPending) at.Origin = _lastAnchor.Origin;
        if (_holdPending)
        {
            _holdPending = false;
            _heldYaw = YawOf(at.Basis);
            basis = new Basis(Vector3.Up, _heldYaw);
        }
        _lastAnchor = new Transform3D(basis, at.Origin);
        _origin.GlobalTransform = _lastAnchor * _calib;
    }

    private const float BlinkSeconds = 0.4f;

    /// <summary>
    /// Goes black at once and fades back in: what hides a cut in a headset. A view that jumps
    /// in plain sight is a lurch; one that jumps behind a blink reads as a teleport.
    /// </summary>
    public void Blink() => _blink = 1f;

    /// <summary>
    /// The origin moving further than anything travels in a frame, or turning further than a head does, is a cut: a
    /// snap turn, a teleport, a seat change or the world's origin moving (#1112). SpaceWarp makes no frame across it.
    /// </summary>
    private void SkipWarpOnJump()
    {
        if (!XrSession.SpaceWarp) return;
        var now = _origin.GlobalTransform;
        if (now.Origin.DistanceTo(_warpLast.Origin) > WarpJumpM
            || now.Basis.GetRotationQuaternion().AngleTo(_warpLast.Basis.GetRotationQuaternion()) > WarpTurnRad)
            XrSession.SkipSpaceWarpFrame();
        _warpLast = now;
    }

    private Transform3D _warpLast;
    /// <summary>An airliner covers 7 m a frame at 36 fps; a snap turn is 30° at least.</summary>
    private const float WarpJumpM = 20f, WarpTurnRad = 0.35f;

    private static readonly StringName EyeHeight = "eye_height";

    /// <summary>
    /// While a session loads (<see cref="Ui.LoadingScreen.Active"/>) the headset draws only what is
    /// its own (the panel, the pointer, the hands, the watch) inside the loading space; the
    /// half-streamed world comes in behind a blink when the load is done (#1101).
    /// </summary>
    private void UpdateLoadingSpace()
    {
        bool want = Ui.LoadingScreen.Active || _spaceShot;
        if (want == _inSpace) return;
        _inSpace = want;
        if (want)
        {
            _worldCull = _camera.CullMask;
            _camera.CullMask = XrSession.HeadsetOnlyLayer;
            // the floor where yours is: the head's height in the tracking space, standing or sitting
            _spaceMat.SetShaderParameter(EyeHeight, Mathf.Clamp(_camera.Transform.Origin.Y, 1.0f, 2.0f));
        }
        else
        {
            _camera.CullMask = _worldCull;
            Blink();
        }
        _space.Visible = want;
        GD.Print($"[xr] loading space {(want ? "on" : "off")}");
    }

    /// <summary>What the player was riding last frame (−1: no player yet), to see a seat change.</summary>
    private (int Ride, long With) _seat = (-1, 0);

    /// <summary>
    /// Sitting down in a vehicle or getting out (playtest): your head, where it is now, goes onto
    /// the new eye, the heading kept. A calibration taken standing put a seated eye 40 cm up through
    /// the car's roof; one taken sitting put a walker's head as far down.
    /// </summary>
    private void ReseatOnRideChange(FootPlayer? player)
    {
        if (player == null) return;
        var seat = ((int)player.Ride, player.RidingWith);
        if (seat == _seat) return;
        bool first = _seat.Ride < 0;
        _seat = seat;
        if (first || !_calibrated) return;
        var head = _camera.Transform;
        if (head.Origin == Vector3.Zero) return;   // not tracked
        var yaw = _calib.AffineInverse().Basis;
        _calib = new Transform3D(yaw, head.Origin).AffineInverse();
        GD.Print($"[xr] reseated at head height {head.Origin.Y:F2} m ({player.Ride})");
    }

    /// <summary>Takes where the head is now as the neutral pose: straight ahead, at the avatar's eye.</summary>
    public void Recentre()
    {
        var head = _camera.Transform;
        _calib = new Transform3D(YawOnly(head.Basis), head.Origin).AffineInverse();
        _calibrated = true;
        _ui?.PlaceAgain();
        GD.Print($"[xr] recentred at head height {head.Origin.Y:F2} m");
    }

    /// <summary>
    /// Left-handed play (#439): the controller nodes swap trackers, so the hand that moves and the
    /// hand that uses are swapped everywhere at once; the prompts name the real hand (<see cref="XrProfile.Name"/>).
    /// </summary>
    private void ApplyHands()
    {
        bool swap = Core.GameSettings.Current.VrLeftHanded;
        if (_left == null || swap == _leftHanded && _left.Tracker != "") return;
        _leftHanded = swap;
        _left.Tracker = swap ? "right_hand" : "left_hand";
        _right.Tracker = swap ? "left_hand" : "right_hand";
        Core.PlayerInput.HintsChanged();
    }

    private void HandleSticks(FootPlayer? player, Transform3D calibrated, float dt)
    {
        var stick = _right.GetVector2(XrPad.Inputs.Primary);

        // the moving hand's stick pushed forward aims a teleport, when the setting asks (#439)
        _pad.SuppressMove = _teleport.Update(player, _left, _left.GetVector2(XrPad.Inputs.Primary).Y, Blink, dt);

        // turning on foot only: in a vehicle the head is the free look; a pigeon (#217) snaps
        // while perched or walking (PigeonSnap says no in the air)
        bool onFoot = player != null && player.Ride == RideKind.OnFoot && player.RidingWith == 0;
        // the spectator turns as on foot: its heading is the rig's held one, the camera's own is not followed (#1112)
        bool spectating = player == null && Anchor is SpectatorCamera;
        int snapDegrees = Core.GameSettings.Current.VrSnapDegrees;
        // the wrist ring open (#1097): the right stick aims its wedges, it does not turn
        bool turning = !_ui.Pointing && !_ring.IsOpen && !ShootingRange.RangeSession.Held;   // at a range lane the stick clicks the sights (#2498)
        if ((onFoot || spectating) && snapDegrees == 0 && turning)
        {
            // smooth, past a small deadzone (#439)
            if (Mathf.Abs(stick.X) > 0.2f)
            {
                if (spectating) _heldYaw -= stick.X * SmoothTurnRate * dt;
                else player!.LookYaw -= stick.X * SmoothTurnRate * dt;
            }
        }
        else if ((onFoot || spectating || player?.Ride == RideKind.Pigeon) && Mathf.Abs(stick.X) > 0.7f && _snapArmed && turning)
        {
            float turn = -Mathf.Sign(stick.X) * Mathf.DegToRad(snapDegrees == 0 ? 30 : snapDegrees);
            if (spectating) _heldYaw += turn;
            else if (onFoot) player!.LookYaw += turn;
            else player!.PigeonSnap(turn);
            _snapArmed = false;
        }
        else if (Mathf.Abs(stick.X) < 0.35f) _snapArmed = true;

        // hold the right stick in: recentre (a tap is still R3, passed through by the pad)
        if (_right.IsButtonPressed(XrPad.Inputs.PrimaryClick))
        {
            _recentreHeld += dt;
            if (_recentreHeld > RecentreHold && !_recentreDone)
            {
                Recentre();
                Notice.Show("Recentred");
                Rumble(0.4f, 0.1f, both: true);
                _recentreDone = true;
            }
        }
        else
        {
            _recentreHeld = 0f;
            _recentreDone = false;
        }
        _pad.RecentreHeld = _recentreHeld > 0.25f;
    }

    /// <summary>
    /// Skiing with the body (#186): lean the head to carve, crouch to tuck, stab a pole low and
    /// pull it back to push. The sticks and triggers still work alongside.
    /// </summary>
    private void UpdateSki(FootPlayer? player, Transform3D calibrated, float dt)
    {
        var leftPos = _calib * _left.Transform.Origin;
        var rightPos = _calib * _right.Transform.Origin;
        var leftVel = (leftPos - _prevLeft) / Mathf.Max(dt, 1e-3f);
        var rightVel = (rightPos - _prevRight) / Mathf.Max(dt, 1e-3f);
        _prevLeft = leftPos;
        _prevRight = rightPos;

        if (player == null || !Player.SnowRide.Is(player.Ride) || player.RidingWith != 0 || !_calibrated)
        {
            XrSession.SkiSteer = 0f;
            XrSession.SkiPole = 0f;
            XrSession.SkiTuck = false;
            _pole = 0f;
            return;
        }

        // calibrated space: the head was at the origin, looking down −Z
        var headAt = calibrated.Origin;
        XrSession.SkiSteer = Mathf.Clamp(headAt.X / 0.16f, -1f, 1f);
        XrSession.SkiTuck = headAt.Y < -0.28f;

        // a push: the hand well below the head, sweeping backwards fast
        float push = 0f;
        foreach (var (pos, vel, ctl) in new[] { (leftPos, leftVel, _left), (rightPos, rightVel, _right) })
        {
            if (pos.Y > headAt.Y - 0.55f || vel.Z < 1.1f) continue;
            float p = Mathf.Clamp((vel.Z - 1.1f) / 1.6f, 0.25f, 1f);
            if (p > push) push = p;
            if (_pole < 0.2f) ctl.TriggerHapticPulse("haptic", 0.0, 0.35, 0.05, 0.0);
        }
        // each stab carries on a moment, as the glide after a real push does
        _pole = Mathf.Max(push, _pole - dt * 1.8f);
        XrSession.SkiPole = _pole;

        // the snow under the edges, quicker and harder with speed
        _snowBuzz -= dt;
        if (player.IsOnFloor() && player.RideSpeed > 3f && _snowBuzz <= 0f && Core.GameSettings.Current.Vibration)
        {
            float a = Mathf.Clamp(player.RideSpeed / 30f, 0.05f, 0.35f);
            _left.TriggerHapticPulse("haptic", 0.0, a, 0.04, 0.0);
            _right.TriggerHapticPulse("haptic", 0.0, a, 0.04, 0.0);
            _snowBuzz = 0.11f;
        }
    }

    /// <summary>Narrows the view while the world moves or turns under you and you do not.</summary>
    private void UpdateVignette(FootPlayer? player, float dt)
    {
        float target = 0f;
        if (Anchor != null)
        {
            var at = _lastAnchor;
            float speed = (at.Origin - _prevAnchorPos).Length() / Mathf.Max(dt, 1e-3f);
            float yaw = YawOf(at.Basis);
            float turn = Mathf.Abs(Mathf.AngleDifference(_prevAnchorYaw, yaw)) / Mathf.Max(dt, 1e-3f);
            _prevAnchorPos = at.Origin;
            _prevAnchorYaw = yaw;
            // a teleport or a respawn is not motion
            if (speed < 200f)
            {
                // sitting in a cockpit gives the eye a frame that moves with it: half as much (a pigeon has none)
                float frame = player != null && (player.Ride is not (RideKind.OnFoot or RideKind.Pigeon) && player.IsFirstPerson || player.CoasterSeat != 0) ? 0.5f : 1f;
                target = (Mathf.Clamp((speed - 1.5f) / 14f, 0f, 0.55f) + Mathf.Clamp((turn - 0.4f) / 2.5f, 0f, 0.45f)) * frame;
            }
        }
        target *= Core.GameSettings.Current.VrVignette;
        // drunk (#1271): a soft vignette instead of the sway, whatever the comfort setting says of the motion one
        target = Mathf.Max(target, Adventure.Alcohol.AlcoholService.VrVignette);
        _vignetteLevel = Mathf.Lerp(_vignetteLevel, target, MathX.Damp(6f, dt));
        _blink = Mathf.Max(0f, _blink - dt / BlinkSeconds);
        _vignette.Visible = _vignetteLevel > 0.02f || _blink > 0f;
        // only while it shows (and once more as it goes): the parameters of a hidden quad are never seen
        if (_vignette.Visible || _vignetteShown)
        {
            _vignetteMat.SetShaderParameter(VignetteStrength, _vignetteLevel);
            // eased out: black long enough to hide the jump, then the world comes back quickly
            _vignetteMat.SetShaderParameter(VignetteBlackout, _blink * _blink);
        }
        _vignetteShown = _vignette.Visible;
    }

    private static readonly StringName VignetteStrength = "strength", VignetteBlackout = "blackout";
    private bool _vignetteShown;

    private Godot.Environment? _sceneEnv, _linearEnv;

    /// <summary>
    /// The headset sees the scene's environment with a linear tonemap. The UI panel is a 3D surface,
    /// and the Mobile renderer clamps before the tonemap, so under Filmic (the title's backdrop) its
    /// white could never be more than ~63 % grey. The game world is linear already; this only
    /// changes anything where a scene asks for another tonemapper.
    /// </summary>
    private void UpdateTonemap()
    {
        var env = _camera.GetWorld3D()?.Environment;
        if (env == null || env.TonemapMode == Godot.Environment.ToneMapper.Linear)
        {
            _camera.Environment = null;
            return;
        }
        if (env != _sceneEnv)
        {
            _sceneEnv = env;
            _linearEnv = (Godot.Environment)env.Duplicate();
            _linearEnv.TonemapMode = Godot.Environment.ToneMapper.Linear;
        }
        _camera.Environment = _linearEnv;
    }

    /// <summary>One pulse on one or both hands; strength 0..1.</summary>
    /// <summary>A pulse on the moving hand (the phone's holding hand, <paramref name="moving"/>) or the using hand, or both.</summary>
    public void RumbleHand(bool moving, float strength, float seconds, bool both)
    {
        if (!Core.GameSettings.Current.Vibration || strength <= 0f) return;
        double a = Mathf.Clamp(strength, 0f, 1f);
        if (moving || both) _left.TriggerHapticPulse("haptic", 0.0, a, seconds, 0.0);
        if (!moving || both) _right.TriggerHapticPulse("haptic", 0.0, a, seconds, 0.0);
    }

    public void Rumble(float strength, float seconds, bool both)
    {
        if (!Core.GameSettings.Current.Vibration || strength <= 0f) return;
        double a = Mathf.Clamp(strength, 0f, 1f);
        _right.TriggerHapticPulse("haptic", 0.0, a, seconds, 0.0);
        if (both) _left.TriggerHapticPulse("haptic", 0.0, a, seconds, 0.0);
    }

    internal static float YawOf(Basis b)
    {
        var f = -b.Z;
        return Mathf.Atan2(-f.X, -f.Z);
    }

    internal static Basis YawOnly(Basis b) => new(Vector3.Up, YawOf(b));

    // ---- the guiding gust's gesture (#1226, docs/notes/adventure/guide.md) ----------------------------

    private float _palmHeld;
    private bool _palmFired;

    /// <summary>
    /// The open left hand held palm up for 0.5 s summons the guiding gust ("feel the wind"): the physical left grip's
    /// +X (OpenXR: the palm's normal on the left hand) near straight up, grip and trigger let go. Once per raise.
    /// </summary>
    private void PalmUp(Player.FootPlayer? player, float dt)
    {
        bool open = _leftGrip.GetIsActive() && _left.GetFloat("grip") < 0.3f && _left.GetFloat("trigger") < 0.3f;
        bool up = open && player != null && _leftGrip.GlobalBasis.X.Normalized().Dot(Vector3.Up) > 0.75f;
        if (!up)
        {
            _palmHeld = 0;
            _palmFired = false;
            return;
        }
        _palmHeld += dt;
        if (_palmFired || _palmHeld < 0.5f) return;
        _palmFired = true;
        Adventure.Navigation.GuidingWind.Instance?.Summon();
    }

    /// <summary>A haptic tick on the left controller (the guide's start, a target coming near).</summary>
    public void PulseLeft(float amplitude, float seconds) => _leftGrip.TriggerHapticPulse("haptic", 0.0, amplitude, seconds, 0.0);
}
