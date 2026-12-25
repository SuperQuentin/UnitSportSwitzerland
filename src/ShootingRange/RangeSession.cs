using System.Globalization;
using Godot;
using UnitSport.Audio;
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
/// <c>use_item</c> to shoot, <c>jump</c> to start the series, the arrows (D-pad, in VR the right stick) to click the sights (#2498).
/// <para>
/// <b>The sights</b> (#2498): the gun in hand has a serial number (<see cref="GunSerial"/>, the range's lent gun a fixed one per lane) and a zero per distance
/// (<see cref="RangeZero"/>, kept in <see cref="RangeZeroBook"/> on this machine). Its error plus the clicks is added in <see cref="Fire"/> where the stray is, never to the
/// sight picture: the player sees where the group sits on the monitor and clicks until it is centred. Combat anywhere else has no such error.
/// </para>
/// <para>
/// <b>The programmes</b> (#2499, <c>docs/notes/combat/shooting-programmes.md</c>): <c>range_programme</c> chooses one that is shot at the lane's distance, <c>jump</c> starts it and calls each
/// next string. The server runs it; this node shows its card over the lane's own, calls the commands and the time, and stops firing when its own clock says the string is over.
/// </para>
/// </summary>
public partial class RangeSession : Node
{
    public static RangeSession? Instance { get; private set; }

    /// <summary>A lane is held: the sticks are the sights' clicks (VR's right stick turns no more) and the phone and the emote wheel stay away.</summary>
    public static bool Held => Instance?.State != null;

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
    private readonly RangeCallBoard _calls = new();
    private readonly RangeResultSheet _sheet = new();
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

    // the sights (#2498)
    private const string ZeroFile = "user://range_zero.json";
    private static RangeZeroBook? _book;
    private RangeZero? _zero;
    private string? _zeroGun, _lentGun;
    private bool _zeroDirty, _scored;
    private double _zeroFlushAt, _groupRight, _groupUp;
    private int _groupN;
    private bool _moved, _driftSeen = true, _sightsStale;
    private string _offWay = "";
    private AudioStreamPlayer? _click;

    // the programmes (#2499)
    private ProgrammeId _chosen;
    private StreetLanguage _language = StreetLanguage.English;
    private int _firedHere;
    private double _firedAt;

    /// <summary>The programme the shooter's go would start; none: the free series.</summary>
    public ProgrammeId Chosen => _chosen;

    /// <summary>The card the shots are scored on now: the programme's, else the lane's own. The aim's and the sights' unit stays the lane's own ring.</summary>
    private TargetFace FaceNow => State?.Run?.Face ?? _layout!.Face;

    /// <summary>What is called out and what the result sheet says (checks).</summary>
    public string CallText => _calls.Text;
    public string SheetText => _sheet.Text;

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

    /// <summary>Checks: a known zero error (rings right and up) in place of the gun's own, the clicks as set; works with <see cref="Rested"/> too.</summary>
    public (double Right, double Up)? ForcedError { get; set; }

    /// <summary>The zero the sights have now (checks); null off a lane.</summary>
    public RangeZero? Zero => _zero;

    /// <summary>The serial number of the gun at the lane, the lent one's or the own one's (checks).</summary>
    public string? GunNumber => _zeroGun;

    /// <summary>Where the last shot met the card's plane, rings right and up of the middle (checks and the group); null when it never did.</summary>
    public (double Right, double Up)? LastPlace { get; private set; }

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

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Every zero this machine has met, read once; a missing or damaged file is an empty book.</summary>
    internal static RangeZeroBook Book
    {
        get
        {
            if (_book != null) return _book;
            string? json = null;
            try
            {
                using var f = Godot.FileAccess.FileExists(ZeroFile) ? Godot.FileAccess.Open(ZeroFile, Godot.FileAccess.ModeFlags.Read) : null;
                json = f?.GetAsText();
            }
            catch (Exception e) { GD.PushWarning($"[range] could not read {ZeroFile}: {e.Message}"); }
            return _book = RangeZeroBook.FromJson(json);
        }
    }

    /// <summary>Writes the book now (leaving a lane, a new gun) or a moment after the last click; never every frame.</summary>
    private void Flush()
    {
        _zeroDirty = false;
        try { SaveQueue.Enqueue(ProjectSettings.GlobalizePath(ZeroFile), Book.ToJson(), e => GD.PushWarning($"[range] could not write {ZeroFile}: {e.Message}")); }
        catch (Exception e) { GD.PushWarning($"[range] could not write {ZeroFile}: {e.Message}"); }
    }

    public override void _Ready()
    {
        var layer = new CanvasLayer { Name = "RangeHud", Layer = 7 };
        layer.AddChild(_sight);
        layer.AddChild(_monitor);
        layer.AddChild(_calls);
        layer.AddChild(_sheet);
        AddChild(layer);
        _click = new AudioStreamPlayer { Name = "SightClick", Stream = SfxSynth.Tick, VolumeDb = -4 };
        AddChild(_click);
        _service = RangeService.Instance;
        if (_service == null) return;
        _service.Changed += OnChanged;
        _service.Refused += OnRefused;
        _service.Released += OnReleased;
        _service.NotStarted += OnNotStarted;
    }

    public override void _ExitTree()
    {
        End(tell: false);
        if (_service != null)
        {
            _service.Changed -= OnChanged;
            _service.Refused -= OnRefused;
            _service.Released -= OnReleased;
            _service.NotStarted -= OnNotStarted;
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
            // new sighting shots after a series: a fresh group to read (#2498)
            if (state.Phase == RangePhase.Sighting && (State.Phase != RangePhase.Sighting || state.Run?.Programme != State.Run?.Programme)) ResetGroup();
            if (state.Run is not { } run || State.Run is not { } before || run.Stage != before.Stage || run.Round != before.Round || state.Phase != State.Phase) _firedHere = 0;
            if (State.Run != null && State.Phase != RangePhase.Done && state.Run == null) Toast("The programme ended without a result.");
            State = state;
            _scored = Scored(state);
            ShowMonitor();
            UpdateSights();
        }
        else if (State?.Key == state.Key) End(tell: false);
        ShowWorld();
    }

    /// <summary>Whether a scored shot is under way, when the sights do not drift: in a series, and from a programme's first sighting shot to its end (#2499).</summary>
    private static bool Scored(LaneState state) => RangeSeries.Scores(state.Phase) || state.Run != null && state.Phase != RangePhase.Done;

    private void ShowMonitor()
    {
        _monitor.Show(_layout!, State!, _chosen, _language);
        _sheet.Show(State is { Phase: RangePhase.Done, Run: { } run } ? run : null, _language);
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
        _aim = new RangeAim(_rng.Next(), RangeAim.For(_layout.Row.DistanceM));
        // looking at the target, a few rings off its middle: the rest is the shooter's
        float off = Rested ? 0 : 4 * Ring, a = _rng.NextSingle() * Mathf.Tau;
        _swayYaw = _swayPitch = 0;
        p.LookYaw = _axisYaw + off * Mathf.Cos(a);
        p.LookPitch = _axisPitch + off * Mathf.Sin(a);
        _handFrom = null;
        _near = null;
        (_chosen, _language, _firedHere) = (ProgrammeId.None, World.Rules.PlaceRules.LanguageAt(p.Global), 0);
        ShowMonitor();
        // the gun's sights: its number, its zero here, a shift if it has been away (#2498)
        (_zero, _zeroGun, _moved, _scored) = (null, null, false, Scored(state));
        _lentGun = GunSerial.Fixed($"{state.Key.Row}:{state.Key.Lane}");
        ResetGroup();
        _driftSeen = GameSettings.Current.SightDrift;
        ResolveZero();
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
        if (_zero != null)
        {
            _zero.Leave(Now);
            Flush();
        }
        (_zero, _zeroGun) = (null, null);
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
        _calls.Close();
        _sheet.Show(null, _language);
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
        // time on the lane drifts the sights lightly, between the scored shots only
        var zero = ResolveZero();
        if (GameSettings.Current.SightDrift && zero.Step(delta, _scored, _rng))
        {
            (_moved, _zeroDirty, _zeroFlushAt) = (true, true, GameClock.Now);
            ResetGroup();
            UpdateSights();
        }
        if (_zeroDirty && GameClock.Now >= _zeroFlushAt) Flush();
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
        _sight.Show(_aiming && !vr, SightFov, FaceNow, _distance, (float)_aim.Breath, _aim.Held);
        Call();
        _sheet.Aside(_aiming && !vr);
        // VR: no telescope over the player's eyes; the monitor's target shows where the gun points
        _monitor.Aim(vr && _aiming ? (_handAim + new Vector2(-_swayYaw, _swayPitch)) * _distance : null);
    }

    /// <summary>The commands and the time of a programme (#2499), from the phase and the clock: nothing made while nothing changes.</summary>
    private void Call()
    {
        if (State is not { Run: { } run } state)
        {
            _calls.Close();
            _monitor.Clock(-1);
            return;
        }
        double elapsed = run.Elapsed, limit = run.Now.Seconds;
        bool timed = state.Phase == RangePhase.Fire && limit > 0;
        _monitor.Clock(timed ? (int)Math.Ceiling(Math.Max(0, limit - elapsed)) : -1);
        if (state.Phase == RangePhase.Fire && (!timed || elapsed >= RangeCalls.CallStands))
        {
            var (seconds, count) = RangeCalls.Time(limit, elapsed);
            _calls.Time(seconds, count);
        }
        // the end is called for a moment, the others until the next comes
        else if (state.Phase is RangePhase.Command or RangePhase.Attention or RangePhase.Fire || run.Now.Timed && elapsed < RangeCalls.CallStands) _calls.Command(RangeCalls.Command(state.Phase, run.Programme.Pistol, _language));
        else _calls.Close();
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
        player.Sword.Intent = default;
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

    // ---- the sights (#2498) --------------------------------------------------------------------------------------------------

    /// <summary>The number of the gun at the lane: the own gun's (its stack's data) or, with the range's gun, the lane's fixed one.</summary>
    private string SerialNow()
    {
        if (State is { Borrowed: false } state && ItemController.Instance?.Inventory is { } pack && pack.Held is { } held && held.Id == state.Gun && GunSerial.IsValid(held.Data)) return held.Data!;
        return _lentGun ?? "";
    }

    /// <summary>The zero of the gun at the lane now; fetched (and rolled for a gun new to the player, shifted after an absence) when the gun is not the one before.</summary>
    private RangeZero ResolveZero()
    {
        string gun = SerialNow();
        bool drift = GameSettings.Current.SightDrift;
        if (drift != _driftSeen)
        {
            // the setting changed at the lane: the monitor says so, and a gun never rolled while it was off is rolled now (below)
            _driftSeen = drift;
            _sightsStale = true;
        }
        if (_zero != null && gun == _zeroGun)
        {
            if (_zero.Rolled || !drift)
            {
                if (_sightsStale) { _sightsStale = false; ResetGroup(); UpdateSights(); }
                return _zero;
            }
            // switched on: the gun is new to the player now. Rolled and kept at once; no arrival, it never left
            _zero = Book.Of(gun, _layout!.Row.DistanceM, true, _rng, Now, _layout.Row.Id, out _);
            _sightsStale = false;
            Flush();
            ResetGroup();
            UpdateSights();
            return _zero;
        }
        if (_zero != null)
        {
            _zero.Leave(Now);
            Flush();
        }
        var row = _layout!.Row;
        _sightsStale = false;
        _zero = Book.Of(gun, row.DistanceM, drift, _rng, Now, row.Id, out bool isNew);
        _zeroGun = gun;
        bool shifted = _zero.Arrive(Now, row.Id, _rng, drift);
        _moved = shifted;
        if (isNew || shifted) _zeroDirty = true;
        if (isNew || shifted) Flush();   // a new gun's roll is kept at once: leaving and coming back must not roll it again
        ResetGroup();
        UpdateSights();
        return _zero;
    }

    /// <summary>The hits' offset from the sight, rings right and up: the zero error plus the clicks. A check's <see cref="ForcedError"/> stands in for the error; <see cref="Rested"/> leaves both out.</summary>
    private (double Right, double Up) SightOffset()
    {
        var zero = ResolveZero();
        if (!GameSettings.Current.SightDrift) return (0, 0);   // the setting off: always centred, the stored zero untouched
        if (ForcedError is { } forced) return (forced.Right + zero.ClicksRight, forced.Up + zero.ClicksUp);
        return Rested ? (0, 0) : zero.Offset(GameSettings.Current.SightDrift);
    }

    /// <summary>Clicks the sights: right and up are +1, left and down -1. False when they are at their limit or no lane is held.</summary>
    public bool ClickSights(int right, int up)
    {
        if (State == null || _body == null || UiFocus.TextEntryActive || !GameSettings.Current.SightDrift) return false;   // off: nothing stored
        var zero = ResolveZero();
        if (!zero.Click(right, up))
        {
            PlayerInput.Rumble(0.1f, 0.1f, 0.05f);
            return false;
        }
        _moved = false;
        (_zeroDirty, _zeroFlushAt) = (true, GameClock.Now + 1.5);
        if (_click != null)
        {
            _click.PitchScale = right != 0 ? 1.1f : 0.9f;
            _click.Play();
        }
        PlayerInput.Rumble(0.15f, 0.25f, 0.06f);
        ResetGroup();   // the shots before were with other sights
        UpdateSights();
        return true;
    }

    private void ResetGroup() => (_groupRight, _groupUp, _groupN, _offWay) = (0, 0, 0, "");

    /// <summary>A shot went off: it joins the group the monitor reads, and the shift notice has been seen.</summary>
    private void NoteShot()
    {
        _moved = false;
        // a shot that missed the card says which way it went: with a gun far out of adjustment the first ones do
        _offWay = LastTrace.Target != 0 ? "" : LastPlace is { } off ? "Last shot off the card, " + OffWay(off.Right, off.Up) : "Last shot off the card";
        if (LastPlace is { } place)
        {
            _groupRight += place.Right;
            _groupUp += place.Up;
            _groupN++;
        }
        UpdateSights();
    }

    private static string Way(double right, double up, string rightWord, string leftWord, string upWord, string downWord)
    {
        int r = (int)Math.Round(right), u = (int)Math.Round(up);
        string x = r > 0 ? $"{r} {rightWord}" : r < 0 ? $"{-r} {leftWord}" : "";
        string y = u > 0 ? $"{u} {upWord}" : u < 0 ? $"{-u} {downWord}" : "";
        return x.Length > 0 && y.Length > 0 ? $"{x}, {y}" : x.Length > 0 ? x : y;
    }

    /// <summary>The monitor's lines about the gun and its sights, made when something on them changes: a click, a shot, a shift, another gun, a phase.</summary>
    private void UpdateSights()
    {
        if (_zero == null || State == null) return;
        string number = (State.Borrowed ? "Lent No. " : "No. ") + _zeroGun;
        string clicks = Way(_zero.ClicksRight, _zero.ClicksUp, "right", "left", "up", "down");
        string sights = !GameSettings.Current.SightDrift ? "Sights: centred (drift off)" : "Sights: " + (clicks.Length > 0 ? clicks : "not clicked");
        string group = "";
        if (State.Phase == RangePhase.Sighting)
        {
            if (_offWay.Length > 0) group = _offWay;
            else if (_groupN == 0) group = "Group: fire sighting shots";
            else
            {
                string way = Way(_groupRight / _groupN, _groupUp / _groupN, "right", "left", "up", "down");
                group = "Group: " + (way.Length > 0 ? way + " of centre" : "centred");
            }
        }
        _monitor.Sights(number, sights, group, _moved ? "Sights may have moved" : Warning());
    }

    /// <summary>
    /// What to know before the chosen programme starts (#2499): a gun that has never been clicked in hits rings off its sight, and a programme takes no more shots to find that out than its
    /// own; with fewer rounds than shots the range's gun takes over in the middle of it, with other sights.
    /// </summary>
    private string Warning()
    {
        if (!MayChoose || RangeProgramme.Of(_chosen) is not { } programme) return "";
        if (State is { Borrowed: false } state && programme.Allows(state.Gun) && Weapons.Get(state.Gun) is { } weapon && Rounds(weapon) is var rounds && rounds < programme.Shots + programme.Stages.Sum(s => s.Sighting))
            return $"Only {rounds} rounds for {programme.Shots} shots";
        return GameSettings.Current.SightDrift && _zero is { Corrected: false } ? "Gun not sighted in: set the sights" : "";
    }

    /// <summary>The rounds in the pack for a gun.</summary>
    private static int Rounds(WeaponDef weapon)
    {
        int n = 0;
        if (ItemController.Instance?.Inventory is { } pack)
            for (int i = 0; i < Inventory.Size; i++) if (pack[i].Id == weapon.Ammo) n += pack[i].Count;
        return n;
    }

    // ---- the programmes (#2499) ---------------------------------------------------------------------------------------------

    /// <summary>A programme may be chosen: at the free sighting shots, or after a finished series or programme.</summary>
    private bool MayChoose => State is { } s && (s.Phase == RangePhase.Done || s.Phase == RangePhase.Sighting && s.Run == null);

    /// <summary>Whether the lane's distance has programmes and one may be chosen now (the key's prompt).</summary>
    public bool OffersProgramme => MayChoose && RangeProgramme.After(ProgrammeId.None, _layout!.Row.DistanceM) != ProgrammeId.None;

    /// <summary>The next programme of the lane's distance is chosen, after the last the free series again. False where there is none.</summary>
    public bool ChooseProgramme()
    {
        if (!OffersProgramme) return false;
        _chosen = RangeProgramme.After(_chosen, _layout!.Row.DistanceM);
        ShowMonitor();
        UpdateSights();
        return true;
    }

    /// <summary>The chosen programme starts; with a gun it does not allow the range lends the service weapon first, and the next go starts it.</summary>
    private void StartProgramme(RangeProgramme programme)
    {
        if (GameClock.Now < _askUntil) return;
        _askUntil = GameClock.Now + 0.5;
        if (programme.Allows(State!.Gun)) _service!.SendStart(programme.Id);
        else
        {
            _service!.SendTake(State.Key, own: false);
            Toast(programme.Pistol ? "It is shot with the service pistol: the range lends you one." : "It is shot with the normal Fass 90: the range lends you one.");
        }
    }

    private void OnNotStarted(RangeStart why)
    {
        _askUntil = 0;
        Toast(why == RangeStart.WrongGun ? "That gun is not allowed in this programme." : "The programme cannot start now.");
    }

    /// <summary>What the shooter's go does now, for the key list; empty when it does nothing.</summary>
    public string NextText => State switch
    {
        null or { Phase: RangePhase.Series or RangePhase.Command or RangePhase.Attention or RangePhase.Fire } => "",
        { Run: { } run, Phase: RangePhase.Sighting } => run.Now.Timed ? "Start the stage, on command" : "Start the stage",
        { Run: { } run, Phase: RangePhase.Ready } => run.StageOver ? "Next stage" : "Next string, on command",
        _ when _chosen != ProgrammeId.None => "Start the programme",
        { Phase: RangePhase.Done } => "New sighting shots",
        _ => "Start the series of 10",
    };

    /// <summary>Whether the shooter's own clock and count still allow a shot in a programme: after the string's time nothing is fired, and no more than it takes.</summary>
    private bool MayFire(RunState run, RangePhase phase)
    {
        // what the server has not answered yet counts too, for a moment: a shot it refused is fired again
        int fired = GameClock.Now < _firedAt + 1 ? Math.Max(_firedHere, run.Fired) : run.Fired;
        return phase switch
        {
            RangePhase.Sighting => fired < run.Exercise.Sighting,
            RangePhase.Fire => fired < run.Now.Shots && (!run.Now.Timed || run.Elapsed <= run.Now.Seconds),
            _ => false,
        };
    }

    /// <summary>Which way a shot that missed the card went: "high right", "low", "left".</summary>
    private static string OffWay(double right, double up)
    {
        string v = up > 1 ? "high" : up < -1 ? "low" : "", h = right > 1 ? "right" : right < -1 ? "left" : "";
        return v.Length > 0 && h.Length > 0 ? $"{v} {h}" : v.Length > 0 ? v : h.Length > 0 ? h : "near it";
    }

    // ---- the shot -----------------------------------------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent e)
    {
        if (State == null || UiFocus.TextEntryActive || !e.IsPressed() || e.IsEcho()) return;
        if (e is InputEventMouseButton && MouseCapture.Mode != Input.MouseModeEnum.Captured) return;
        if (e.IsActionPressed(PlayerInput.UseItem)) Fire();
        else if (e.IsActionPressed(PlayerInput.Jump)) Next();
        else if (e.IsActionPressed(PlayerInput.RangeProgramme)) ChooseProgramme();
        else if (e.IsActionPressed(PlayerInput.SightRight)) ClickSights(1, 0);
        else if (e.IsActionPressed(PlayerInput.SightLeft)) ClickSights(-1, 0);
        else if (e.IsActionPressed(PlayerInput.SightUp)) ClickSights(0, 1);
        else if (e.IsActionPressed(PlayerInput.SightDown)) ClickSights(0, -1);
        else return;
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The shooter's go: the chosen programme, its next string or stage, the series, or new sighting shots after one.</summary>
    public void Next()
    {
        if (MayChoose && RangeProgramme.Of(_chosen) is { } programme) StartProgramme(programme);
        else if (State is { Phase: RangePhase.Sighting or RangePhase.Ready or RangePhase.Done }) _service!.SendNext();
    }

    /// <summary>Shoots, when the sight is up, the gun is ready and the series takes a shot. True when a shot went off.</summary>
    public bool Fire()
    {
        if (State is not { Phase: not RangePhase.Done } state || _body is not { AtRange: true } p || !_aiming || GameClock.Now < _nextShotAt || Weapons.Get(state.Gun) is not { } weapon) return false;
        if (state.Run is { } run && !MayFire(run, state.Phase)) return false;
        if (!state.Borrowed && !SpendOwn(weapon)) return false;
        _nextShotAt = GameClock.Now + weapon.Interval;

        var (strayX, strayY) = Rested ? (0, 0) : _aim!.StrayShot(_rng);
        // where the hits sit off the sight: the zero error and the clicks, added to the shot only, never to the sight picture (#2498)
        var (zeroX, zeroY) = SightOffset();
        (strayX, strayY) = (strayX + zeroX, strayY + zeroY);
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
        (_firedHere, _firedAt) = (Math.Max(_firedHere, state.Run?.Fired ?? 0) + 1, GameClock.Now);
        _service!.SendShot(LastTrace.Right, LastTrace.Up, LastTrace.Target);
        NoteShot();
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
        LastPlace = null;
        if (RangePlacement.FaceOf(State!.Key.Row, State.Key.Lane) is not { } own) return default;
        var inverse = own.Frame.AffineInverse();
        Vector3 from = inverse * eye, way = inverse.Basis * aim;
        if (way.Z > -1e-3f) return default;
        var at = from + way * (-from.Z / way.Z);
        // where it met the card's plane even when it missed the card, in rings: the monitor says which way it went (#2498)
        double ringM = RangeAim.Ring(_layout!.Face);
        LastPlace = (Math.Clamp((at.X - own.Local.X) / ringM, -30, 30), Math.Clamp((at.Y - own.Local.Y) / ringM, -30, 30));
        float hole = (float)RangeBook.Calibre(_layout.Row.DistanceM) / 2;
        foreach (var lane in _layout.Lanes)
        {
            if (RangePlacement.FaceOf(State.Key.Row, lane.Number) is not { } face) continue;
            var off = at - face.Local;
            var card = lane.Number == State.Key.Lane ? FaceNow : _layout.Face;
            if (Mathf.Abs(off.X) > card.HalfWidth + hole || Mathf.Abs(off.Y) > card.HalfHeight + hole) continue;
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
        public MeshInstance3D? Card;
        public TargetType? CardType;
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
            if (gone.Card is { } card && IsInstanceValid(card)) card.QueueFree();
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
        s.Tagged.TagNote = state.Run is { } run
            ? $"Lane {state.Key.Lane}, {run.Programme.English}: {(state.Phase == RangePhase.Sighting ? "sighting shots" : $"{run.Total} of {run.Programme.Most}")}"
            : state.Phase == RangePhase.Sighting ? $"Lane {state.Key.Lane}: sighting shots"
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
            s.Marks = new MultiMeshInstance3D
            {
                Name = $"Marks{key.Lane}",
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = RangeSeries.Shots, VisibleInstanceCount = 0,
                    Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.004f, RadialSegments = 10, Rings = 0 },
                },
                MaterialOverride = _markMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = new Transform3D(Basis.Identity, face.Local + new Vector3(0, 0, MarksZ)),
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
        HangCard(key, state, s);
        var card = state.Run?.Face ?? TargetFace.Of(RangePlacement.FaceOf(key.Row, key.Lane)?.Type ?? TargetType.Rifle300);
        int shown = 0;
        var flat = new Basis(Vector3.Right, Mathf.Pi / 2);
        for (int i = 0; i < state.Marks.Count; i++)
        {
            var m = state.Marks[i];
            if (!m.OnCard) continue;
            bool last = i == state.Marks.Count - 1;
            s.Marks!.Multimesh.SetInstanceTransform(shown, new Transform3D(flat, new Vector3(m.Right, m.Up, last ? 0.004f : 0)));
            s.Marks.Multimesh.SetInstanceColor(shown++, !card.OnDark(m.Right, m.Up) ? last ? LastOnCard : MarkOnCard : last ? LastColour : MarkColour);
        }
        s.Marks!.Multimesh.VisibleInstanceCount = shown;
    }

    /// <summary>The marks' place in front of the lane's own face, m.</summary>
    private const float MarksZ = 0.012f;

    /// <summary>
    /// Hangs the programme's card over the lane's own (#2499), or takes it away: only when the card is another one (a programme's start, its next target, its end), never in between. The
    /// marks and the lane's round black move out of its way.
    /// </summary>
    private static void HangCard(LaneKey key, LaneState state, Shown s)
    {
        var want = state.Run?.Face.Type;
        if (want == s.CardType && (want == null || s.Card != null && IsInstanceValid(s.Card) && s.Card.IsInsideTree())) return;
        if (s.Card is { } old && IsInstanceValid(old)) old.QueueFree();
        (s.Card, s.CardType) = (null, null);
        if (RangePlacement.FaceOf(key.Row, key.Lane) is not { } face || s.Marks is not { } marks) return;
        if (want is { } type)
        {
            s.Card = RangeScenery.HungCard(type, face.Type, face.Root.GetNodeOrNull<MeshInstance3D>("Structure")?.MaterialOverride);
            s.Card.Position = face.Local + new Vector3(0, 0, RangeParts.HungAt);
            face.Root.AddChild(s.Card);
            s.CardType = type;
        }
        marks.Position = face.Local + new Vector3(0, 0, want is { } on ? RangeParts.HungMarks(on, face.Type) : MarksZ);
        marks.GetChild<MeshInstance3D>(0).Visible = want == null;
    }

    /// <summary>The programme's card hanging on a lane's target (checks); null for the lane's own.</summary>
    public TargetType? CardOn(LaneKey key) => _shown.TryGetValue(key, out var s) && s.Card is { } c && IsInstanceValid(c) && c.IsInsideTree() ? s.CardType : null;
}
