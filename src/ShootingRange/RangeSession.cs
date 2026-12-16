using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Ui;

namespace UnitSport.ShootingRange;

/// <summary>
/// The client's side of a shooting range (#2407, <c>docs/notes/terrain/shooting-ranges.md</c>): the prompt at a free lane, the posture and the gun while the
/// server says the lane is held, the aim (<see cref="RangeAim"/>), the shot and where it meets a card, and what everyone near sees: the marks on the
/// real target and the score on the shooter's name tag. The server (<see cref="RangeService"/>) decides who holds a lane and what a shot is worth.
/// <para>
/// <b>The lent gun is never in the inventory.</b> While a lane is held this node, not <see cref="ItemController"/>, says what is in the hand
/// (<see cref="Present"/>) and <see cref="FootPlayer.GameBusy"/> stops every use of the items, so there is nothing to drop, store or save, and
/// letting the lane go (or losing the connection) leaves the inventory as it was.
/// </para>
/// Controls: E at the lane and to get up (or walk off), hold <c>aim_item</c> to look through the sight, <c>sprint</c> to hold the breath,
/// <c>use_item</c> to shoot, <c>jump</c> to start the series.
/// </summary>
public partial class RangeSession : Node
{
    public static RangeSession? Instance { get; private set; }

    /// <summary>How near a firing point the prompt shows, m.</summary>
    private const double PromptReach = 1.5;
    /// <summary>The share of the view's height the 1 ring takes through the sight.</summary>
    private const double RingShare = 0.2;
    /// <summary>How far the aim may be turned from the target, radians.</summary>
    private const float MaxYaw = 0.35f, MaxPitch = 0.2f;
    /// <summary>VR: the hand's turn is geared down this much, for nobody holds a controller still to a tenth of a degree.</summary>
    private const float HandGear = 0.03f;

    private readonly Func<FootPlayer?> _me;
    private readonly WorldOrigin _origin;
    private readonly IWorldGround _ground;
    private readonly RangeMonitor _monitor = new();
    private readonly RangeSight _sight = new();
    /// <summary>The eye is at the sight's tube: the compass makes way.</summary>
    public bool Sighting => _sight.Visible;
    private readonly Random _rng = new();
    private RangeService? _service;

    // the free lane at hand, four times a second
    private (RangeLayout Layout, RangeLane Lane, Transform3D Pad)? _near;
    private readonly List<(RangeLayout Layout, RangeLane Lane, double Off)> _atHand = new();
    private readonly Dictionary<LaneKey, int> _shot = new();   // how often each lane at hand was taken since walking up
    private double _refreshAt;
    private string? _prompt;
    private (LaneKey Key, InputDevice Device, ItemId Own)? _promptKey;

    // the lane held
    private FootPlayer? _body;
    private RangeLayout? _layout;
    private RangeAim? _aim;
    private double _askUntil, _nextShotAt;
    private float _swayYaw, _swayPitch, _axisYaw, _axisPitch, _distance;
    private Vector3? _handFrom;
    private Vector2 _handAim;
    private bool _aiming;

    /// <summary>The lane this player holds, as the server last told it; null when none.</summary>
    public LaneState? State { get; private set; }

    /// <summary>The free lane the prompt offers now (checks).</summary>
    public LaneKey? Offered => _near is { } n ? new LaneKey(n.Layout.Row.Id, n.Lane.Number) : null;

    /// <summary>What the monitor says (checks).</summary>
    public string MonitorText => _monitor.Visible ? _monitor.Text : "";

    /// <summary>Checks: hold the aim, hold the breath; and the hold and the stray left out, so a shot goes where it is pointed.</summary>
    public bool ForceAim { get; set; }
    public bool ForceBreath { get; set; }
    public bool Rested { get; set; }

    /// <summary>Where the last shot was traced to (checks): the lane whose card it met (0: none) and the place on it.</summary>
    public (int Target, float Right, float Up) LastTrace { get; private set; }

    public RangeSession(Func<FootPlayer?> me, WorldOrigin origin, IWorldGround ground)
    {
        Name = "RangeSession";
        _me = me;
        _origin = origin;
        _ground = ground;
    }

    public RangeSession() : this(() => null, WorldOrigin.SwissDefault(), null!) { }

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        var layer = new CanvasLayer { Name = "RangeHud", Layer = 7 };
        layer.AddChild(_sight);
        layer.AddChild(_monitor);
        AddChild(layer);
        _service = RangeService.Instance;
        if (_service == null) return;
        _service.Changed += OnChanged;
        _service.Refused += OnRefused;
        _service.Released += OnReleased;
    }

    public override void _ExitTree()
    {
        End(tell: false);
        if (_service != null)
        {
            _service.Changed -= OnChanged;
            _service.Refused -= OnRefused;
            _service.Released -= OnReleased;
        }
        if (Instance == this) Instance = null;
    }

    private static void Toast(string text) => ItemController.Instance?.Toast(text);

    // ---- taking a lane -------------------------------------------------------------------------------------------------

    /// <summary>The fitting gun in the player's hand with a round for it; None when the range has to lend one.</summary>
    private static ItemId OwnGun(int distanceM)
    {
        if (ItemController.Instance?.Inventory is not { } pack || !RangeBook.Fits(pack.HeldId, distanceM)) return ItemId.None;
        return Weapons.Get(pack.HeldId) is { } w && AmmoSlot(pack, w) >= 0 ? pack.HeldId : ItemId.None;
    }

    private static int AmmoSlot(Inventory pack, WeaponDef weapon)
    {
        for (int i = 0; i < Inventory.Size; i++)
            if (pack[i].Id == weapon.Ammo && !pack[i].IsEmpty) return i;
        return -1;
    }

    private void Refresh()
    {
        _refreshAt = GameClock.Now + 0.25;
        _near = null;
        ShowWorld();
        if (State != null || _service == null || _me() is not { } p || !CanTake(p)) return;
        var at = p.Global.Ecef;
        _atHand.Clear();
        double best = PromptReach;
        foreach (var row in RangePlacement.Source(at, RangeService.NearReach))
        {
            if (row.FiringA == null) continue;
            var l = _service.LayoutOf(row);
            foreach (var lane in l.Lanes)
            {
                if (!lane.Shootable || !lane.HasTarget || lane.Firing == null || _service.Lanes.ContainsKey(new LaneKey(row.Id, lane.Number))) continue;
                double off = RangeBook.Off(l, lane, at);
                if (off > PromptReach || RangePlacement.FaceOf(row.Id, lane.Number) == null) continue;
                best = Math.Min(best, off);
                _atHand.Add((l, lane, off));
            }
        }
        if (_atHand.Count == 0)
        {
            _shot.Clear();
            return;
        }
        // ranges of several distances often fire from one pad: the one shot there least comes first, so getting up offers the next distance
        (RangeLayout Layout, RangeLane Lane, double Off)? pick = null;
        int fewest = 0;
        foreach (var c in _atHand)
        {
            int shot = _shot.GetValueOrDefault(new LaneKey(c.Layout.Row.Id, c.Lane.Number));
            if (c.Off > best + RangeBook.SamePlace / 2 || pick is { } had && (shot > fewest || shot == fewest && c.Off >= had.Off)) continue;
            (pick, fewest) = (c, shot);
        }
        _near = (pick!.Value.Layout, pick.Value.Lane, PadOf(pick.Value.Layout, pick.Value.Lane));
    }

    private static bool CanTake(FootPlayer p) => p.CanEmote && !p.Indoors && !p.Aboard && !p.Sitting && p.RidingWith == 0 && !p.GameBusy && !p.Eliminated;

    /// <summary>A lane's pad in the world: its top at the firing point, turned to the shooters' right and away from the target.</summary>
    public Transform3D PadOf(RangeLayout l, RangeLane lane)
    {
        var f = lane.Firing!.Value;
        var at = _origin.Frame.FromEcef(l.ToEcef(f));
        var behind = _origin.Frame.FromEcef(l.ToEcef(f with { Z = f.Z + 1 }));
        var back = ((behind - at) with { Y = 0 }).Normalized();
        if (_ground.TryGetHeight(at, out float h)) at.Y = h;
        at.Y += (float)lane.PadLift + RangeService.PadTop;
        return new Transform3D(new Basis(Vector3.Up.Cross(back), Vector3.Up, back), at);
    }

    /// <summary>"[E] Shoot on lane 5, 300 m" at a free lane, its mat or its table outlined; null elsewhere.</summary>
    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (Instance is not { State: null, _near: { } near } s || !CanTake(p)) return null;
        bool prone = RangeBook.Prone(near.Layout.Row.DistanceM);
        var box = near.Pad * new Transform3D(Basis.Identity, prone ? new Vector3(0, 0.05f, 0) : new Vector3(0, 0.45f, -0.5f));
        return new(s.PromptText(near.Layout, near.Lane), Outline.Box(null, box, prone ? new Vector3(0.8f, 0.1f, 2f) : new Vector3(0.9f, 0.9f, 0.5f)));
    }

    private string PromptText(RangeLayout l, RangeLane lane)
    {
        var key = (new LaneKey(l.Row.Id, lane.Number), PlayerInput.HintDevice, OwnGun(l.Row.DistanceM));
        if (_prompt != null && _promptKey == key) return _prompt;
        _promptKey = key;
        string gun = key.Item3 != ItemId.None ? "your own gun" : RangeBook.Prone(l.Row.DistanceM) ? "a range rifle" : "a range pistol";
        return _prompt = InputHints.Prompt(PlayerInput.InteractMount, $"Shoot on lane {lane.Number}, {l.Row.DistanceM} m, with {gun}");
    }

    /// <summary>E / Y, or a VR hand's grip: takes the lane at hand, or gets up from the one held. False when there is none.</summary>
    public static bool TryInteract(FootPlayer p)
    {
        if (Instance is not { _service: { } service } s) return false;
        if (s.State != null)
        {
            s.End(tell: true);
            return true;
        }
        if (s._near is not { } near || !CanTake(p)) return false;
        if (GameClock.Now < s._askUntil) return true;
        s._askUntil = GameClock.Now + 2;
        service.SendTake(new LaneKey(near.Layout.Row.Id, near.Lane.Number), OwnGun(near.Layout.Row.DistanceM) != ItemId.None);
        return true;
    }

    private void OnRefused(RangeTake why)
    {
        _askUntil = 0;
        Toast(why switch
        {
            RangeTake.Taken => "Somebody is shooting there.",
            RangeTake.WrongGun => "That gun is not for this distance.",
            _ => "The lane is not free for you now.",
        });
    }

    private void OnReleased(RangeRelease why)
    {
        if (why == RangeRelease.Idle) Toast("You left the lane idle: it is free again.");
        End(tell: false);
    }

    private void OnChanged(LaneState state)
    {
        if (state.Holder == _service!.MyPeer && State == null) Begin(state);
        else if (state.Holder == _service.MyPeer && State!.Key == state.Key)
        {
            State = state;
            _monitor.Show(_layout!, state);
        }
        else if (State?.Key == state.Key) End(tell: false);
        ShowWorld();
    }

    private void Begin(LaneState state)
    {
        _askUntil = 0;
        // walked off or got on something while the answer was on its way: give it back
        if (_me() is not { } p || !CanTake(p) || Row(p, state.Key.Row) is not { } row || !(RangeBook.Off(_service!.LayoutOf(row), _service.LayoutOf(row).Lanes[state.Key.Lane - 1], p.Global.Ecef) <= RangeBook.HoldReach)
            || RangePlacement.FaceOf(state.Key.Row, state.Key.Lane) is not { } face)
        {
            _service!.SendLeave();
            return;
        }
        _layout = _service!.LayoutOf(row);
        var lane = _layout.Lanes[state.Key.Lane - 1];
        _body = p;
        State = state;
        _shot[state.Key] = _shot.GetValueOrDefault(state.Key) + 1;
        p.GameBusy = true;
        RangeService.Settle(p, _layout, lane, PadOf(_layout, lane).Origin.Y);
        var to = face.Centre - p.EyePosition;
        _distance = to.Length();
        _axisYaw = Mathf.Atan2(-to.X, -to.Z);
        _axisPitch = Mathf.Asin(to.Y / _distance);
        _aim = new RangeAim(_rng.Next());
        // looking at the target, a few rings off its middle: the rest is the shooter's
        float off = Rested ? 0 : 4 * Ring, a = _rng.NextSingle() * Mathf.Tau;
        _swayYaw = _swayPitch = 0;
        p.LookYaw = _axisYaw + off * Mathf.Cos(a);
        p.LookPitch = _axisPitch + off * Mathf.Sin(a);
        _handFrom = null;
        _near = null;
        _monitor.Show(_layout, state);
    }

    private static ShootingRangeRecord? Row(FootPlayer p, string id)
    {
        foreach (var r in RangePlacement.Source(p.Global.Ecef, RangeService.NearReach)) if (r.Id == id) return r;
        return null;
    }

    /// <summary>One ring's width at the target as an angle, radians.</summary>
    private float Ring => (float)(RangeAim.Ring(_layout!.Face) / _distance);

    private void End(bool tell)
    {
        if (State == null) return;
        State = null;
        _aiming = false;
        if (tell) _service?.SendLeave();
        if (_body != null && IsInstanceValid(_body))
        {
            _body.LookYaw -= _swayYaw;
            _body.LookPitch = 0;
            _body.LeaveRangePose();
            _body.GameBusy = false;
            _body.JumpTaken = false;
        }
        _body = null;
        _monitor.Close();
        _sight.Visible = false;
    }

    // ---- every frame -----------------------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (GameClock.Now >= _refreshAt) Refresh();
        if (State == null) return;
        if (_body is not { } p || !IsInstanceValid(p) || !p.AtRange)
        {
            End(tell: true);   // it walked off, was knocked out, got into something
            return;
        }
        p.JumpTaken = true;
        bool vr = XR.XrSession.Active;
        _aiming = !UiFocus.TextEntryActive && (PlayerInput.Held(PlayerInput.AimItem) || ForceAim);
        // the sway lies on top of where the player looks: last frame's comes off, the look is held to the target's side, this frame's goes on
        float yaw = Mathf.Clamp(Mathf.AngleDifference(_axisYaw, p.LookYaw - _swayYaw), -MaxYaw, MaxYaw);
        float pitch = Mathf.Clamp(p.LookPitch - _swayPitch - _axisPitch, -MaxPitch, MaxPitch);
        var (right, up) = _aim!.Step(delta, _aiming && (PlayerInput.Held(PlayerInput.Sprint) || ForceBreath));
        (_swayYaw, _swayPitch) = _aiming && !Rested ? (-(float)right * Ring, (float)up * Ring) : (0, 0);
        if (vr) HandAim();
        else
        {
            p.LookYaw = _axisYaw + yaw + _swayYaw;
            p.LookPitch = _axisPitch + pitch + _swayPitch;
        }
        _sight.Show(_aiming && !vr, SightFov, _layout!.Face, _distance, (float)_aim.Breath, _aim.Held);
        // VR: no telescope over the player's eyes; the monitor's target shows where the gun points
        _monitor.Aim(vr && _aiming ? (_handAim + new Vector2(-_swayYaw, _swayPitch)) * _distance : null);
    }

    /// <summary>Checks: points at a place on the own target's card, m right and up of its middle.</summary>
    public void Point(float right, float up)
    {
        if (State == null || _body == null || RangePlacement.FaceOf(State.Key.Row, State.Key.Lane) is not { } face) return;
        var to = face.Root.GlobalTransform * (face.Local + new Vector3(right, up, 0)) - _body.EyePosition;
        _body.LookYaw = Mathf.Atan2(-to.X, -to.Z) + _swayYaw;
        _body.LookPitch = Mathf.Asin(to.Y / to.Length()) + _swayPitch;
    }

    /// <summary>Checks: how far to the right of the own target's middle the next lane's is, m.</summary>
    public float LaneStep(int lanes) => (float)(_layout!.Lanes[State!.Key.Lane - 1 + lanes].Target.X - _layout.Lanes[State.Key.Lane - 1].Target.X);

    /// <summary>VR: the hand's turn since the aim was taken up moves the aim, geared down; the sight starts at the middle.</summary>
    private void HandAim()
    {
        if (!_aiming || XR.XrSession.ItemHand is not { } hand)
        {
            _handFrom = null;
            return;
        }
        var d = -hand.Basis.Z.Normalized();
        _handFrom ??= d;
        var turn = d - _handFrom.Value;
        _handAim = new Vector2(turn.Dot(new Vector3(Mathf.Cos(_axisYaw), 0, -Mathf.Sin(_axisYaw))), turn.Y) * HandGear;
    }

    /// <summary>The sight's field of view, degrees: the 1 ring takes a fifth of the picture's height at any distance (Godot's least is 1).</summary>
    private float SightFov => Mathf.Max(1f, Mathf.RadToDeg(2f * Mathf.Atan((float)(_layout!.Face.RingRadii[9] / RingShare) / _distance)));

    /// <summary>What <see cref="ItemController"/> leaves to the lane while one is held: the gun in the hand, the view, the arms. True when one is.</summary>
    public static bool Present(FootPlayer player, HeldItemVisual? visual, InventoryUi ui)
    {
        if (Instance is not { State: { } state } s || s._body != player) return false;
        bool sight = s._aiming && !XR.XrSession.Active;
        player.HeldItemId = (int)state.Gun;
        player.GunAim = false;
        player.ScopeView = sight;
        player.FovOverride = sight ? s.SightFov : null;
        player.LookScale = sight ? s.SightFov / 76f : 1f;
        player.ItemAction = s._aiming ? 1 : 0;
        player.SwordIntent = default;
        player.SquareToView = false;
        ui.Scope = null;
        ui.Readout = null;
        if (visual != null)
        {
            visual.HeldData = null;
            visual.SetPose(s._aiming ? ViewPose.Aim : ViewPose.Rest);
            visual.Suppressed = sight;
        }
        return true;
    }

    // ---- the shot -----------------------------------------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent e)
    {
        if (State == null || UiFocus.TextEntryActive || !e.IsPressed() || e.IsEcho()) return;
        if (e is InputEventMouseButton && MouseCapture.Mode != Input.MouseModeEnum.Captured) return;
        if (e.IsActionPressed(PlayerInput.UseItem)) Fire();
        else if (e.IsActionPressed(PlayerInput.Jump)) Next();
        else return;
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Starts the series, or new sighting shots after one.</summary>
    public void Next()
    {
        if (State is { Phase: not RangePhase.Series }) _service!.SendNext();
    }

    /// <summary>Shoots, when the sight is up, the gun is ready and the series takes a shot. True when a shot went off.</summary>
    public bool Fire()
    {
        if (State is not { Phase: not RangePhase.Done } state || _body is not { AtRange: true } p || !_aiming || GameClock.Now < _nextShotAt || Weapons.Get(state.Gun) is not { } weapon) return false;
        if (!state.Borrowed && !SpendOwn(weapon)) return false;
        _nextShotAt = GameClock.Now + weapon.Interval;

        var (strayX, strayY) = Rested ? (0, 0) : RangeAim.StrayOf(_rng);
        float yaw = p.LookYaw, pitch = p.LookPitch;
        if (XR.XrSession.Active) (yaw, pitch) = (_axisYaw - _handAim.X + _swayYaw, _axisPitch + _handAim.Y + _swayPitch);
        var aim = new Basis(Vector3.Up, yaw - (float)strayX * Ring) * new Basis(Vector3.Right, pitch + (float)strayY * Ring) * Vector3.Forward;
        var eye = p.EyePosition;
        ItemEvents.Instance?.Send(ItemEventKind.Shot, ItemEvents.MuzzleOf(p, aim, weapon.Id), aim, ((int)weapon.Id).ToString(CultureInfo.InvariantCulture));
        // the player's own gun stays a gun; the range's hurts nobody
        if (!state.Borrowed)
        {
            PlayerHits.Shoot(p, eye, aim, weapon, spreadDeg: 0f);
            Build.BuildTool.TryHit(p, eye, aim, weapon);
        }
        _aim!.Fired();
        PlayerInput.Rumble(0.5f, 0.7f, 0.15f);
        LastTrace = Trace(p, eye, aim);
        _service!.SendShot(LastTrace.Right, LastTrace.Up, LastTrace.Target);
        return true;
    }

    /// <summary>A round of the player's own for its own gun; without one (or without the gun) the range lends a gun and the next shot is with that.</summary>
    private bool SpendOwn(WeaponDef weapon)
    {
        var pack = ItemController.Instance?.Inventory;
        int slot = pack != null && pack.Contains(weapon.Id) ? AmmoSlot(pack, weapon) : -1;
        if (slot >= 0)
        {
            pack!.TakeOne(slot);
            return true;
        }
        if (GameClock.Now >= _askUntil)
        {
            _askUntil = GameClock.Now + 2;
            _service!.SendTake(State!.Key, own: false);
            Toast("No rounds left: the range lends you a gun.");
        }
        return false;
    }

    /// <summary>The card a shot meets: the lane it belongs to and the place on it right and up of its middle, m; lane 0 when it meets none or something stands in the way.</summary>
    private (int Target, float Right, float Up) Trace(FootPlayer p, Vector3 eye, Vector3 aim)
    {
        if (RangePlacement.FaceOf(State!.Key.Row, State.Key.Lane) is not { } own) return default;
        var inverse = own.Frame.AffineInverse();
        Vector3 from = inverse * eye, way = inverse.Basis * aim;
        if (way.Z > -1e-3f) return default;
        var at = from + way * (-from.Z / way.Z);
        float reach = (float)(_layout!.Face.CardHalf + RangeBook.Calibre(_layout.Row.DistanceM) / 2);
        foreach (var lane in _layout.Lanes)
        {
            if (RangePlacement.FaceOf(State.Key.Row, lane.Number) is not { } face) continue;
            var off = at - face.Local;
            if (Mathf.Abs(off.X) > reach || Mathf.Abs(off.Y) > reach) continue;
            // a hand short of the card, which is solid
            var query = PhysicsRayQueryParameters3D.Create(eye, own.Frame * at - aim * 0.1f, uint.MaxValue, p.SelfExclude);
            return p.GetWorld3D().DirectSpaceState.IntersectRay(query).Count > 0 ? default : (lane.Number, off.X, off.Y);
        }
        return default;
    }

    // ---- what everyone near sees -------------------------------------------------------------------------------------------

    /// <summary>What is drawn of a held lane: the marks on its target, the player whose tag says the score, and the state they show.</summary>
    private sealed class Shown
    {
        public MultiMeshInstance3D? Marks;
        public FootPlayer? Tagged;
        public LaneState? OnTarget, OnTag;
        public float BlackM;
    }

    private readonly Dictionary<LaneKey, Shown> _shown = new();
    private readonly List<LaneKey> _stale = new();
    private static StandardMaterial3D? _markMaterial, _blackMaterial;
    private static readonly Color MarkColour = new(1f, 0.45f, 0.05f), LastColour = new(1f, 0.95f, 0.2f);
    /// <summary>The same two on the pale card outside the black, where gold and white are lost.</summary>
    private static readonly Color MarkOnCard = new(0.1f, 0.1f, 0.12f), LastOnCard = new(0.8f, 0.1f, 0.05f);

    /// <summary>The marks drawn on a lane's real target and what its shooter's tag says (checks).</summary>
    public int MarksShown(LaneKey key) => _shown.TryGetValue(key, out var s) && s.Marks is { } m && IsInstanceValid(m) && m.IsInsideTree() ? m.Multimesh.VisibleInstanceCount : 0;
    public string TagOf(LaneKey key) => _shown.TryGetValue(key, out var s) && s.Tagged is { } p && IsInstanceValid(p) ? p.TagNote : "";

    /// <summary>
    /// Puts the marks of every lane known here on its real target and the score on its shooter's tag. Only what changed is touched; also four times a second,
    /// for targets and players that come and go.
    /// </summary>
    private void ShowWorld()
    {
        if (_service == null) return;
        _stale.Clear();
        foreach (var key in _shown.Keys) if (!_service.Lanes.ContainsKey(key)) _stale.Add(key);
        foreach (var key in _stale)
        {
            _shown.Remove(key, out var gone);
            if (gone!.Marks is { } marks && IsInstanceValid(marks)) marks.QueueFree();
            if (gone.Tagged is { } p && IsInstanceValid(p)) p.TagNote = "";
        }
        foreach (var (key, state) in _service.Lanes)
        {
            if (!_shown.TryGetValue(key, out var s)) _shown[key] = s = new Shown();
            ShowMarks(key, state, s);
            if (state.Holder != _service.MyPeer) ShowTag(state, s);
        }
    }

    private void ShowTag(LaneState state, Shown s)
    {
        bool there = s.Tagged != null && IsInstanceValid(s.Tagged);
        if (there && ReferenceEquals(s.OnTag, state)) return;
        if (!there) s.Tagged = GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(state.Holder));
        if (s.Tagged == null) return;
        s.OnTag = state;
        s.Tagged.TagNote = state.Phase == RangePhase.Sighting ? $"Lane {state.Key.Lane}: sighting shots"
            : $"Lane {state.Key.Lane}: {state.Total} of 100 after {state.Marks.Count} shots";
    }

    private static void ShowMarks(LaneKey key, LaneState state, Shown s)
    {
        bool there = s.Marks != null && IsInstanceValid(s.Marks);
        if (there && ReferenceEquals(s.OnTarget, state)) return;
        if (!there)
        {
            if (RangePlacement.FaceOf(key.Row, key.Lane) is not { } face) return;
            _markMaterial ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true };
            // a disc over half a ring across: a real 8 mm hole could not be seen from anywhere
            float r = (float)(face.RingM * 0.3);
            s.BlackM = (float)face.BlackM;
            s.Marks = new MultiMeshInstance3D
            {
                Name = $"Marks{key.Lane}",
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = RangeSeries.Shots, VisibleInstanceCount = 0,
                    Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.004f, RadialSegments = 10, Rings = 0 },
                },
                MaterialOverride = _markMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = new Transform3D(Basis.Identity, face.Local + new Vector3(0, 0, 0.012f)),
            };
            // the black as a round disc: a long range's faces are drawn with eight corners, which the sight shows
            _blackMaterial ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.07f, 0.07f, 0.08f) };
            s.Marks.AddChild(new MeshInstance3D
            {
                Name = "Black", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = _blackMaterial, Transform = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), new Vector3(0, 0, -0.005f)),
                Mesh = new CylinderMesh { TopRadius = (float)face.BlackM, BottomRadius = (float)face.BlackM, Height = 0.004f, RadialSegments = 48, Rings = 0 },
            });
            face.Root.AddChild(s.Marks);
        }
        s.OnTarget = state;
        int shown = 0;
        var flat = new Basis(Vector3.Right, Mathf.Pi / 2);
        for (int i = 0; i < state.Marks.Count; i++)
        {
            var m = state.Marks[i];
            if (!m.OnCard) continue;
            bool last = i == state.Marks.Count - 1;
            s.Marks!.Multimesh.SetInstanceTransform(shown, new Transform3D(flat, new Vector3(m.Right, m.Up, last ? 0.004f : 0)));
            s.Marks.Multimesh.SetInstanceColor(shown++, MathF.Sqrt(m.Right * m.Right + m.Up * m.Up) > s.BlackM ? last ? LastOnCard : MarkOnCard : last ? LastColour : MarkColour);
        }
        s.Marks!.Multimesh.VisibleInstanceCount = shown;
    }
}
