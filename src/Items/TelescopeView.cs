using Godot;
using UnitSport.Core;

namespace UnitSport.Items;

/// <summary>
/// Looking through a set-up telescope (#1440, <c>items/telescope</c>): the view from its tube, a focal
/// length from <see cref="TelescopeOptics.FocalMin"/> to <see cref="TelescopeOptics.FocalMax"/> mm,
/// the tube turned slowly (the look slowed with the zoom, <see cref="TelescopeOptics.LookScale"/>), and
/// a lock that keeps the moon in the middle as the sky turns. The world stays where it is; only the
/// tube node turns and a camera rides it (nothing rebuilt).
///
/// <para>
/// Mouse and right stick turn it; the wheel, + / -, or the D-pad up / down (right) zoom; Use (left
/// button, RT) locks on the moon or lets go; E or Esc / B steps back. In VR the head stays the
/// camera: the eyepiece's picture floats before the eyes, the tube follows where the head looks,
/// the right stick up / down zooms (<c>XrPad</c>'s D-pad up / right) and the trigger locks.
/// </para>
/// </summary>
public partial class TelescopeView : CanvasLayer, Core.IYieldsToActivity
{
    /// <summary>An activity takes the player over (#2562).</summary>
    void Core.IYieldsToActivity.Yield(bool instantly) => Close();

    public static TelescopeView? Current { get; private set; }

    private static readonly StringName ActUse = PlayerInput.UseItem, ActLeave = PlayerInput.InteractMount, ActCancel = "ui_cancel",
        ActLookLeft = PlayerInput.LookLeft, ActLookRight = PlayerInput.LookRight, ActLookUp = PlayerInput.LookUp, ActLookDown = PlayerInput.LookDown,
        ActNext = PlayerInput.TelescopeNext, ActPrev = PlayerInput.TelescopePrev, ActInfo = PlayerInput.TelescopeInfo;

    /// <summary>The placed telescope's id.</summary>
    public long Id { get; private set; }

    /// <summary>The focal length now, mm (35 mm equivalent).</summary>
    public float Focal { get; private set; } = TelescopeOptics.FocalStart;

    /// <summary>Following the moon.</summary>
    public bool Locked { get; private set; }

    /// <summary>Where the tube points, radians: yaw about up (0 = north, -Z), pitch above the horizon.</summary>
    public float Yaw { get; private set; }
    public float Pitch { get; private set; }

    private Telescopes _service = null!;
    private Player.FootPlayer? _player;
    private Core.TrueNorth.Near _north;
    private Node3D _scope = null!;
    private Node3D? _tube;
    private Camera3D? _cam, _own;
    private bool _vr, _closing;
    private SubViewport? _eyepiece;
    private MeshInstance3D? _panel;
    private Label _readout = null!, _hint = null!, _menu = null!, _info = null!;
    private bool _infoOn;

    /// <summary>The info HUD shown (Up / pad Y; a check sets it).</summary>
    public bool InfoOn { get => _infoOn; set => _infoOn = value; }
    private double _infoAt;
    private string _menuShown = "", _infoShown = "";
    private Control _mask = null!;
    private string _hintShown = "";
    private (float Focal, bool Locked, string Target) _readoutShown = (-1f, false, "");

    /// <summary>Opens the view through telescope <paramref name="id"/> (its node <paramref name="scope"/>).</summary>
    public static void Begin(Telescopes service, long id, Node3D scope, Player.FootPlayer? player)
    {
        if (Current != null) return;
        var view = new TelescopeView { Name = "TelescopeView", Layer = 11, _service = service, Id = id, _scope = scope, _player = player };
        (Engine.GetMainLoop() as SceneTree)?.Root.AddChild(view);
    }

    public override void _Ready()
    {
        Current = this;
        // after everything that places what it follows this frame: the day's hour, the sky's bodies, the bodies' globes
        // (#2028: aimed before them, it held last frame's place, 15″ off at normal speed, wider than the field at the end)
        ProcessPriority = 900;
        UiFocus.Set(this, true);
        _tube = _scope.GetNodeOrNull<Node3D>(TelescopeVisual.TubeName);
        // start where the tripod was set facing, a little up
        // where it was left (#1813): the tube keeps its turn (it turns with the world at a re-anchor),
        // the zoom is remembered per telescope; never looked through: the way the tripod faces, a little up
        bool used = Left.TryGetValue(Id, out float focal) && _tube != null;
        var forward = used ? -_tube!.GlobalBasis.Z : -_scope.GlobalBasis.Z;
        Yaw = Mathf.Atan2(-forward.X, -forward.Z);
        Pitch = used ? Mathf.Asin(Mathf.Clamp(forward.Y, -1f, 1f)) : Mathf.DegToRad(12f);
        if (used) Focal = focal;
        _vr = XR.XrSession.Active;
        var own = GetViewport().GetCamera3D();
        _own = own;
        _cam = new Camera3D
        {
            Name = "TelescopeCamera",
            // nothing within a metre is in the picture: a near plane that far keeps the frustum's
            // size workable at a sixth of a degree (CameraLens)
            Near = 1f,
            Far = own?.Far ?? 20_000f,
            Environment = own?.Environment,
            Attributes = own?.Attributes,
            CullMask = own?.CullMask ?? 0xFFFFF,
        };
        if (_vr) BuildEyepiece(own);
        else
        {
            (_tube ?? _scope).AddChild(_cam);
            _cam.Position = TelescopeVisual.EyeOffset;
            _cam.MakeCurrent();
        }
        BuildHud();
        Apply();
        PlacePlayer();
    }

    /// <summary>The body behind the eyepiece, facing along the tube, so it never stands in the picture.</summary>
    private void PlacePlayer()
    {
        if (_player == null || !IsInstanceValid(_player) || _vr) return;
        var back = new Vector3(Mathf.Sin(Yaw), 0, Mathf.Cos(Yaw));
        _player.GlobalPosition = (_scope.GlobalPosition + back * 0.75f) with { Y = _player.GlobalPosition.Y };
        _player.LookYaw = Yaw;
        _player.Rotation = new Vector3(0, Yaw, 0);
    }

    /// <summary>The focal length each telescope was left at, on this client (its aim is the tube's own turn).</summary>
    private static readonly Dictionary<long, float> Left = new();

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
        Left[Id] = Focal;
        UiFocus.Set(this, false);
        if (!_vr && _own != null && IsInstanceValid(_own)) _own.MakeCurrent();
        if (_cam != null && IsInstanceValid(_cam)) _cam.QueueFree();
        if (_panel != null && IsInstanceValid(_panel)) _panel.QueueFree();
        if (IsInstanceValid(_service)) _service.Leave(Id);
    }

    /// <summary>Steps back from the telescope (E, Esc, or it was packed up).</summary>
    public void Close()
    {
        if (_closing) return;
        _closing = true;
        QueueFree();
    }

    /// <summary>Zooms by <paramref name="notches"/> (in when positive).</summary>
    public void Zoom(int notches) => Focal = TelescopeOptics.Zoom(Focal, notches);

    /// <summary>Points the tube at a world direction (a check's, or the lock's).</summary>
    public void Aim(Vector3 direction)
    {
        var d = direction.Normalized();
        Yaw = Mathf.Atan2(-d.X, -d.Z);
        Pitch = Mathf.Asin(Mathf.Clamp(d.Y, -1f, 1f));
        _aim = d;
    }

    /// <summary>
    /// The aim as a direction while something sets it (a body, the drive, a check), null while turned by hand (#1835):
    /// the camera is turned straight from it. Through yaw and pitch as floats it stepped by their rounding, 2.4e-7 rad
    /// near 3 rad, three pixels at the longest end: the moon shook while followed. From the same vector the body is
    /// placed by, the two round alike.
    /// </summary>
    private Vector3? _aim;

    /// <summary>What it follows while <see cref="Locked"/>: the moon, a planet or a big moon (#1444).</summary>
    public SkyBody Target { get; private set; } = SkyBody.Moon;

    /// <summary>While <see cref="Locked"/>: following <see cref="Target"/> (picked in the menu), or else the sky's own turn.</summary>
    public bool FollowsBody { get; private set; }

    /// <summary>The tube's direction on the celestial sphere while the drive tracks the sky.</summary>
    private Vector3 _skyDir;

    /// <summary>Use: the drive on or off (#1813). On, it turns the tube against the Earth's rotation, so whatever is in the middle stays there.</summary>
    public bool ToggleLock()
    {
        if (Locked)
        {
            Locked = false;
            return false;
        }
        return TrackSky();
    }

    /// <summary>Tracks the sky where the tube points now: a star, a nebula, any spot; the moon and planets drift slowly off it.</summary>
    private bool TrackSky()
    {
        if (World.DayNight.Instance?.Sky is not { } sky)
        {
            ItemController.Instance?.Toast("No sky to track here.");
            return false;
        }
        _skyDir = sky.Stars.Inverse() * Direction;
        FollowsBody = false;
        Locked = true;
        return true;
    }

    /// <summary>
    /// While <see cref="FollowsBody"/>: the player followed instead of <see cref="Target"/> (#1852), a peer from the far-marker
    /// list (<see cref="Net.FarMarkers"/>), listed in the menu after the bodies.
    /// </summary>
    public long? TargetPeer { get; private set; }

    /// <summary>The target menu (#1852): follows a player out of this client's interest (on the Moon, say), as a body.</summary>
    public bool SelectPlayer(long peer)
    {
        TargetPeer = peer;
        FollowsBody = true;
        Locked = true;
        if (TargetDirection() is not { } d)
        {
            Locked = false;
            TargetPeer = null;
            ItemController.Instance?.Toast("That player is out of sight.");
            return false;
        }
        Aim(d);
        return true;
    }

    /// <summary>The target menu (#1530): slews to <paramref name="body"/> and keeps it centred, the moon, a planet or a big moon.</summary>
    public bool SelectTarget(SkyBody body)
    {
        TargetPeer = null;
        Target = body;
        FollowsBody = true;
        Locked = true;
        if (TargetDirection() is not { } d)
        {
            Locked = false;
            ItemController.Instance?.Toast($"{NameOf(body)} is not in the sky here.");
            return false;
        }
        Aim(d);
        return true;
    }

    /// <summary>
    /// The next (<paramref name="by"/> 1) or previous menu entry, from the one locked on (none: the first): the bodies, then
    /// the players of the far-marker list (#1852), wrapping round.
    /// </summary>
    public bool StepTarget(int by)
    {
        var peers = MenuPeers();
        int count = TelescopeTargets.Menu.Length + peers.Count;
        int at = !(Locked && FollowsBody) ? -1
            : TargetPeer is { } peer ? (peers.IndexOf(peer) is int k and >= 0 ? TelescopeTargets.Menu.Length + k : -1)
            : System.Array.IndexOf(TelescopeTargets.Menu, Target);
        int next = at < 0 ? (by >= 0 ? 0 : count - 1) : ((at + by) % count + count) % count;
        return next < TelescopeTargets.Menu.Length ? SelectTarget(TelescopeTargets.Menu[next]) : SelectPlayer(peers[next - TelescopeTargets.Menu.Length]);
    }

    /// <summary>The far-marker list's players, by peer id (the menu's order after the bodies).</summary>
    private static List<long> MenuPeers()
    {
        var peers = new List<long>();
        foreach (var m in Net.FarMarkers.Current) peers.Add(m.Peer);
        peers.Sort();
        return peers;
    }

    /// <summary>Where the tube is held this frame: the tracked spot of the sky, or <see cref="Target"/>, if the sky shows it.</summary>
    private Vector3? TargetDirection() => !FollowsBody ? (World.DayNight.Instance?.Sky is { } sky ? (sky.Stars * _skyDir).Normalized() : null)
        : TargetPeer is { } peer ? (Net.FarMarkers.Of(peer) is { } m ? MarkerSight(m.At)?.Direction : null)
        : Target == SkyBody.Moon ? (EarthForMoon ? GlobeDirection(BodyId.Earth) ?? EarthDirection() : GlobeDirection(BodyId.Moon) ?? World.DayNight.Instance?.Sky?.Moon)
        : GlobeDirection(Target) ?? World.SkyBodies.Instance?.DirectionOf(Target);

    /// <summary>
    /// Toward a body's globe as drawn this frame, while its globe (not the sky's disc) shows it (#1998): zoomed on a planet
    /// from the Moon, or the Earth from the Moon. Followed as drawn, not as worked out again: the globe is placed at its
    /// own reading of the sky's moment, which may be a frame apart from another's at the longest end (#2028).
    /// </summary>
    private Vector3? GlobeDirection(SkyBody body) =>
        Towards(World.Bodies.BodyViews.Instance?.DrawnGlobeOf(body)?.DrawnCentre);

    private Vector3? GlobeDirection(BodyId body) =>
        Towards(World.Bodies.BodyViews.Instance?.GlobeOf(body)?.DrawnCentre);

    private Vector3? Towards(Vector3? point) =>
        point is { } p && (_cam?.GlobalPosition ?? _scope.GlobalPosition) is var eye && p.DistanceSquaredTo(eye) > 1f ? (p - eye).Normalized() : null;

    /// <summary>The target's name for the readout.</summary>
    private string TargetName => !FollowsBody ? "the sky" : TargetPeer is { } peer ? PlayerName(peer)
        : Target == SkyBody.Moon ? (EarthForMoon ? "the Earth" : "the moon") : Target.ToString();

    /// <summary>
    /// Standing on the Moon (#1995): the menu's first entry is the Earth, not the Moon (the ground there; its direction from
    /// the sky's Moon pointed into it).
    /// </summary>
    public bool EarthForMoon => _player?.Origin is { Body: BodyId.Moon };

    /// <summary>A menu entry's name here: the Moon's is the Earth's on the Moon.</summary>
    private string NameOf(SkyBody body) => body == SkyBody.Moon && EarthForMoon ? "Earth" : TelescopeTargets.Name(body);

    /// <summary>
    /// The Earth's direction from the eyepiece in world axes, from another body (#1995): its centre through the frame tree
    /// (the local day keeps it still in the Moon's sky), into the anchor's axes. Null on the Earth.
    /// </summary>
    public Vector3? EarthDirection()
    {
        if (_player?.Origin is not { } origin || origin.Body == BodyId.Earth || origin.Frame.Axes is not { } axes) return null;
        var e = Frames.Convert(BodyId.Earth, DVec3.Zero, origin.Body, SkyClock.Now);
        var (x, y, z) = axes.FromEcef(e.AsEcef);
        var eye = _cam?.GlobalPosition ?? _scope.GlobalPosition;
        // from the world's origin in doubles, then the eye taken off: the Earth is 3.8e8 m away
        return new Vector3((float)(x - eye.X), (float)(y - eye.Y), (float)(z - eye.Z)).Normalized();
    }

    private static string PlayerName(long peer) => Net.FarMarkers.Client?.NameOf(peer) ?? $"player {peer}";

    /// <summary>
    /// Where a far place is seen from the eyepiece (#1852): the world direction and the distance, in doubles through the
    /// frame tree at the sky moment (a place on the Moon converted to the Earth's frame there), the floats only at the end.
    /// </summary>
    private (Vector3 Direction, double DistanceM)? MarkerSight(GlobalPos at)
    {
        if (_player?.Origin is not { } origin || _cam == null || origin.Frame.Axes is not { } axes) return null;
        var eye = _cam.GlobalPosition;
        var e = axes.ToEcef(eye.X, eye.Y, eye.Z);
        var p = (at.Body == axes.Body ? at : at.In(axes.Body, SkyClock.Now)).Ecef;
        var d = new Terrain.Format.EcefPos(p.X - e.X, p.Y - e.Y, p.Z - e.Z);
        double len = System.Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
        if (!(len > 1)) return null;
        var dir = new Vector3((float)(FrameAxes.Dot(d, axes.X) / len), (float)(FrameAxes.Dot(d, axes.Y) / len), (float)(FrameAxes.Dot(d, axes.Z) / len));
        return (dir.Normalized(), len);
    }

    /// <summary>A distance for a label: metres, km, or AU past a tenth of one.</summary>
    public static string Distance(double m) => m < 10_000 ? System.FormattableString.Invariant($"{m:0} m")
        : m < 0.1 * 149_597_870_700 ? System.FormattableString.Invariant($"{m / 1000:#,0} km")
        : System.FormattableString.Invariant($"{m / 149_597_870_700:0.00} AU");

    // ---- the far markers' labels (#1852) ------------------------------------------------------------

    /// <summary>A marker labelled in the eyepiece this frame: its peer, its place on screen, its words (for the checks).</summary>
    public readonly record struct Labelled(long Peer, Vector2 Screen, Vector3 Direction, string Text);

    /// <summary>The markers in the eyepiece's circle this frame.</summary>
    public IReadOnlyList<Labelled> Labels => _labelled;
    private readonly List<Labelled> _labelled = new();
    private readonly List<Label> _labelPool = new();
    private Control? _labelLayer;

    /// <summary>
    /// Each far marker in the round picture gets a label beside its place: the name, the body, the distance. Placed by the
    /// frame tree (a player on the Moon lands on the Moon's disc); not in VR, whose eyepiece is a panel before the eyes.
    /// </summary>
    private void UpdateLabels()
    {
        _labelled.Clear();
        if (_vr || _cam == null || _labelLayer == null) return;
        var size = GetViewport().GetVisibleRect().Size;
        var centre = size / 2;
        float radius = 0.47f * size.Y;
        foreach (var m in Net.FarMarkers.Current)
        {
            if (MarkerSight(m.At) is not { } sight) continue;
            var ahead = _cam.GlobalPosition + sight.Direction * 1000f;
            if (_cam.IsPositionBehind(ahead)) continue;
            var screen = _cam.UnprojectPosition(ahead);
            if (screen.DistanceTo(centre) > radius) continue;
            string text = $"{PlayerName(m.Peer)} · {CelestialBody.Of(m.At.Body).Name} · {Distance(sight.DistanceM)}";
            _labelled.Add(new Labelled(m.Peer, screen, sight.Direction, text));
        }
        while (_labelPool.Count < _labelled.Count)
        {
            var l = HudLabel(15);
            _labelLayer.AddChild(l);
            _labelPool.Add(l);
        }
        for (int i = 0; i < _labelPool.Count; i++)
        {
            var l = _labelPool[i];
            l.Visible = i < _labelled.Count;
            if (!l.Visible) continue;
            if (l.Text != _labelled[i].Text) l.Text = _labelled[i].Text;
            // a ring's worth right of the place, so the point itself stays clear
            l.Position = _labelled[i].Screen + new Vector2(10, -10);
        }
    }

    /// <summary>The tube's direction in world axes.</summary>
    public Vector3 Direction => new Basis(Vector3.Up, Yaw) * new Basis(Vector3.Right, Pitch) * Vector3.Forward;

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true } b && b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            Zoom(b.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventKey { Pressed: true, Echo: false } k && k.PhysicalKeycode is Key.Equal or Key.KpAdd or Key.Minus or Key.KpSubtract)
        {
            Zoom(k.PhysicalKeycode is Key.Equal or Key.KpAdd ? 1 : -1);
            GetViewport().SetInputAsHandled();
        }
        // the pad's D-pad, and VR's right stick up / down (XrPad replays it as D-pad up / right)
        else if (e is InputEventJoypadButton { Pressed: true } j && j.ButtonIndex is JoyButton.DpadUp or JoyButton.DpadDown or JoyButton.DpadRight)
        {
            Zoom(j.ButtonIndex == JoyButton.DpadUp ? 1 : -1);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseMotion m && !_vr && PlayerInput.IsLookMotion(m))
        {
            Turn(m.Relative * 0.0022f * TelescopeOptics.LookScale(Focal));
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>
    /// The press that opened the view is not its own (#1813): offline it opens in the frame of E's
    /// press, and E is also the key that steps back, still "just pressed" that frame.
    /// </summary>
    private FreshPress _leave, _cancel, _use;

    public override void _Process(double delta)
    {
        if (_closing) return;
        bool leave = _leave.Take(ActLeave), cancel = _cancel.Take(ActCancel), use = _use.Take(ActUse);
        if (leave || cancel)
        {
            Close();
            return;
        }
        if (use) ToggleLock();
        if (Input.IsActionJustPressed(ActNext)) StepTarget(1);
        else if (Input.IsActionJustPressed(ActPrev)) StepTarget(-1);
        if (Input.IsActionJustPressed(ActInfo)) InfoOn = !InfoOn;
        if (!_vr)
        {
            // the right stick, as PlayerInput.LookRate shapes it (that one is blocked while the view has the focus)
            var v = Input.GetVector(ActLookLeft, ActLookRight, ActLookUp, ActLookDown);
            float m = v.Length();
            if (m > 1e-4f)
            {
                var s = GameSettings.Current;
                v = v / m * (m * m) * PlayerInput.StickTurnRate * s.StickSensitivity;
                if (s.InvertY) v.Y = -v.Y;
                Turn(v * (float)delta * TelescopeOptics.LookScale(Focal));
            }
        }
        else if (!Locked && _own is { } head && IsInstanceValid(head))
        {
            // in VR the tube follows the head, eased so the picture does not shake with it
            var want = -head.GlobalBasis.Z;
            Aim(Direction.Slerp(want.Normalized(), Mathf.Min(1f, (float)delta * 6f)));
        }
        if (Locked && TargetDirection() is { } target) Aim(target);
        else if (Locked) Locked = false;
        if (!IsInstanceValid(_scope))
        {
            Close();
            return;
        }
        Apply();
        // the observer walks round the tripod with the tube, never in front of it
        PlacePlayer();
        UpdateHud();
    }

    /// <summary>A turn by the mouse or the stick, radians (x right, y down): it lets go of a body, and the drive (on) tracks the new spot.</summary>
    private void Turn(Vector2 by)
    {
        if (by.LengthSquared() < 1e-12f) return;
        _aim = null;
        Yaw -= by.X;
        Pitch = Mathf.Clamp(Pitch - by.Y, Mathf.DegToRad(-30f), Mathf.DegToRad(89f));
        if (Locked) TrackSky();
    }

    private void Apply()
    {
        var basis = _aim is { } aim && Mathf.Abs(aim.Y) < 0.9999f
            ? Basis.LookingAt(aim, Vector3.Up)
            : new Basis(Vector3.Up, Yaw) * new Basis(Vector3.Right, Pitch);
        if (_tube != null) _tube.GlobalBasis = basis;
        if (_cam == null) return;
        CameraLens.SetFov(_cam, TelescopeOptics.Fov(Focal));
        // the camera's own turn set directly, not through the tube's and the tripod's (each product rounds again)
        var eye = (_tube ?? _scope).GlobalTransform * TelescopeVisual.EyeOffset;
        _cam.GlobalTransform = new Transform3D(basis, eye);
    }

    // ---- VR: the eyepiece's picture before the eyes ------------------------------------------------

    private void BuildEyepiece(Camera3D? head)
    {
        _eyepiece = new SubViewport { Name = "Eyepiece", Size = new Vector2I(768, 768), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(_eyepiece);
        _eyepiece.AddChild(_cam);
        _cam!.MakeCurrent();
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoTexture = _eyepiece.GetTexture(),
            Transparency = BaseMaterial3D.TransparencyEnum.Disabled,
        };
        _panel = new MeshInstance3D
        {
            Name = "EyepiecePanel",
            Mesh = new QuadMesh { Size = new Vector2(0.34f, 0.34f) },
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0, 0, -0.5f),
        };
        head?.AddChild(_panel);
    }

    // ---- the HUD: a round eyepiece, the focal length, the keys ------------------------------------

    private void BuildHud()
    {
        _mask = new ColorRect
        {
            AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = new ShaderMaterial { Shader = new Shader { Code = EyepieceMask } },
            Visible = !_vr,
        };
        AddChild(_mask);
        // the far markers' labels (#1852), under the HUD's words
        _labelLayer = new Control { AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(_labelLayer);
        _readout = HudLabel(20);
        _readout.AnchorLeft = _readout.AnchorRight = 0.5f;
        _readout.AnchorTop = _readout.AnchorBottom = 1;
        _readout.OffsetLeft = -200;
        _readout.OffsetRight = 200;
        _readout.OffsetTop = -96;
        _readout.HorizontalAlignment = HorizontalAlignment.Center;
        AddChild(_readout);
        _hint = HudLabel(17);
        _hint.AnchorTop = _hint.AnchorBottom = 1;
        _hint.OffsetLeft = 24;
        _hint.OffsetTop = -76;
        AddChild(_hint);
        // the target menu down the left, the info of the target down the right: both outside the round picture
        _menu = HudLabel(17);
        _menu.OffsetLeft = 24;
        _menu.OffsetTop = 24;
        AddChild(_menu);
        _info = HudLabel(17);
        _info.AnchorLeft = _info.AnchorRight = 1;
        _info.OffsetLeft = -280;
        _info.OffsetRight = -24;
        _info.OffsetTop = 24;
        _info.HorizontalAlignment = HorizontalAlignment.Right;
        AddChild(_info);
    }

    private static Label HudLabel(int size)
    {
        var l = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", new Color(0.92f, 0.94f, 0.96f));
        l.AddThemeColorOverride("font_outline_color", Colors.Black);
        l.AddThemeConstantOverride("outline_size", 6);
        return l;
    }

    private void UpdateHud()
    {
        if (_readoutShown != (Focal, Locked, TargetName))
        {
            _readoutShown = (Focal, Locked, TargetName);
            _readout.Text = $"{Focal:0} mm   ×{TelescopeOptics.Magnification(Focal):0.#}{(!Locked ? "" : FollowsBody ? $"   following {TargetName}" : "   tracking the sky")}";
        }
        string hint = Hint();
        if (hint != _hintShown) _hint.Text = _hintShown = hint;
        UpdateMenu();
        UpdateInfo();
        UpdateLabels();
    }

    /// <summary>The target list, the locked one marked: text set only when it changes.</summary>
    private void UpdateMenu()
    {
        string text = MenuText(Locked && FollowsBody && TargetPeer == null ? Target : null, EarthForMoon);
        // the far-marker list's players after the bodies (#1852)
        if (Net.FarMarkers.Current.Count > 0)
        {
            var sb = new System.Text.StringBuilder(text);
            foreach (long peer in MenuPeers())
                if (Net.FarMarkers.Of(peer) is { } m)
                    sb.Append('\n').Append(Locked && FollowsBody && TargetPeer == peer ? "▶ " : "   ").Append(PlayerName(peer))
                        .Append(" (").Append(CelestialBody.Of(m.At.Body).Name).Append(')');
            text = sb.ToString();
        }
        if (text != _menuShown) _menu.Text = _menuShown = text;
    }

    /// <summary>The menu's text by the entry marked, on the Earth and (the Earth first, #1995) on the Moon.</summary>
    private static readonly string?[] MenuTexts = new string?[2 * (TelescopeTargets.Menu.Length + 1)];

    /// <summary>The menu, <paramref name="marked"/> marked; <paramref name="earth"/>: the Moon's entry is the Earth (on the Moon).</summary>
    public static string MenuText(SkyBody? marked, bool earth = false)
    {
        int slot = (marked == null ? 0 : 1 + System.Array.IndexOf(TelescopeTargets.Menu, marked.Value)) + (earth ? TelescopeTargets.Menu.Length + 1 : 0);
        if (MenuTexts[slot] is { } cached) return cached;
        var sb = new System.Text.StringBuilder();
        foreach (var b in TelescopeTargets.Menu)
            sb.Append(b == marked ? "▶ " : "   ").Append(b == SkyBody.Moon && earth ? "Earth" : TelescopeTargets.Name(b)).Append('\n');
        return MenuTexts[slot] = sb.ToString().TrimEnd();
    }

    /// <summary>The info HUD: the target's readings, worked out four times a second at most, the label set only on change.</summary>
    private void UpdateInfo()
    {
        _info.Visible = _infoOn;
        if (!_infoOn || RealClock.Now - _infoAt < 0.25) return;
        _infoAt = RealClock.Now;
        if (World.DayNight.Instance?.Sky is not { } sky) return;
        var body = Target;
        string text, nl = "\n";
        (double Azimuth, double Altitude)? horizon = TargetDirection() is { } d ? TelescopeTargets.Horizon(d.X, d.Y, d.Z) : null;
        // the azimuth from true north at the scope, not the world's −Z (#1504)
        if (horizon is { } h && _player?.Origin is { } origin)
            horizon = ((h.Azimuth - Mathf.RadToDeg(_north.World(origin.Frame, _scope.GlobalPosition)) + 360) % 360, h.Altitude);
        // tracking the sky: where the tube points, no body's readings
        if (!(Locked && FollowsBody)) text = "Tracking the sky" + nl + TelescopeTargets.Where(horizon);
        // a player (#1852): who, on which body, how far
        else if (TargetPeer is { } peer)
            text = Net.FarMarkers.Of(peer) is { } m && MarkerSight(m.At) is { } sight
                ? PlayerName(peer) + nl + "on the " + CelestialBody.Of(m.At.Body).Name + nl + Distance(sight.DistanceM) + nl + TelescopeTargets.Where(horizon)
                : PlayerName(peer) + nl + "out of sight";
        else if (body == SkyBody.Moon && EarthForMoon && EarthInfo() is { } earth) text = TelescopeTargets.Format(body, earth, horizon, "Earth");
        else text = TelescopeTargets.Format(body, TelescopeTargets.Read(body, sky.Moment.Utc), horizon);
        if (text != _infoShown) _info.Text = _infoShown = text;
    }

    /// <summary>The Earth's readings from the eyepiece on another body (#1995), all in that body's fixed axes.</summary>
    private TelescopeTargets.Info? EarthInfo()
    {
        if (_player?.Origin is not { } origin || origin.Body == BodyId.Earth) return null;
        var sky = SkyClock.Now;
        var eye = origin.ToGlobal(_cam?.GlobalPosition ?? _scope.GlobalPosition);
        if (eye.Body != origin.Body) return null;
        DVec3 me = eye.Ecef;
        var earth = Frames.Convert(BodyId.Earth, DVec3.Zero, origin.Body, sky);
        var sun = Frames.Convert(BodyId.Sun, DVec3.Zero, origin.Body, sky);
        return TelescopeTargets.ReadEarth(earth - me, sun - earth);
    }

    /// <summary>The keys while looking through it: zoom, lock, step back, the target menu, the info.</summary>
    private string Hint()
    {
        var device = PlayerInput.HintDevice;
        string zoom = device == InputDevice.Gamepad ? "[D-pad ↑ ↓] zoom" : _vr ? "[right stick ↑ ↓] zoom" : "[wheel] zoom";
        return $"{zoom}   {InputHints.Prompt(PlayerInput.UseItem, Locked ? "stop tracking" : "track the sky")}   " +
            $"{InputHints.Prompt(PlayerInput.InteractMount, "step back")}\n" +
            $"{InputHints.Prompt(PlayerInput.TelescopePrev, "previous")}  {InputHints.Prompt(PlayerInput.TelescopeNext, "next target")}   " +
            InputHints.Prompt(PlayerInput.TelescopeInfo, _infoOn ? "hide info" : "info");
    }

    /// <summary>Black round the eyepiece's circle, soft at its edge.</summary>
    private const string EyepieceMask = @"shader_type canvas_item;
void fragment() {
	vec2 size = 1.0 / SCREEN_PIXEL_SIZE;
	vec2 p = (SCREEN_UV - 0.5) * size / size.y;
	float r = length(p);
	COLOR = vec4(0.0, 0.0, 0.0, smoothstep(0.47, 0.5, r));
}";
}
