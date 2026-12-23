using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The local player's phone (#889): taken out, used folded from its cover screen, opened, put away.
/// While it is out the body stands still and every key and the mouse work the phone; the figure's
/// free hand points its index finger where the cursor is on the screen, and swipes across it on
/// WASD. It drives <see cref="FootPlayer.PhoneState"/> (replicated) and the owner's phone camera:
/// over the shoulder (<see cref="FootPlayer.PhoneLook"/>), behind the raised phone, level, for the
/// camera app (<see cref="FootPlayer.PhoneCameraApp"/>), and square onto it for the map
/// (<see cref="FootPlayer.PhoneCover"/>): there the lens closes in first, then the world fades to
/// black behind the phone (<see cref="FootPlayer.PhoneBackdrop"/>). A teleport asked while the phone
/// is out waits for that black (<see cref="Teleporter.Curtain"/>), then the phone stays on
/// "Travelling…" until the ground there has streamed in, and folds away at the new place.
/// Docs: <c>docs/notes/ui/phone.md</c>.
/// <list type="bullet">
/// <item>Keyboard (#1825): Y is a toggle: takes it out folded, again opens it on the last app, again puts it away
/// (not while a text box has the keys). Folded: Up opens it, Left Right pick, Enter or a digit runs a tile, Down or Esc puts it
/// away. Open: the arrows move on the screen, Enter presses, Esc / Backspace / mouse 4 go back, then fold. WASD walk throughout.</item>
/// <item>Mouse: folded, it looks as with no phone; open, the cursor shows; click presses, a drag swipes (up and down scroll a
/// list, a swipe to the right goes back), holding the right button captures it and turns the view.</item>
/// <item>Pad: hold Back → Phone in the quick menu; D-pad and A / B inside, D-pad up opens it.</item>
/// <item>Camera app: the phone is raised and level before the face; the mouse aims, click / Enter / RT
/// shoots, the wheel / LB RB zoom, Esc goes back.</item>
/// <item>VR (#920, <c>XR.XrPhone</c>): held in the real hand, the real fingertip on the glass
/// (<see cref="VrPointer"/>), the hinge swung by the free hand (<see cref="VrHinge"/>), X opens and folds,
/// B goes back; the camera app aimed by the arm, shot by the holding hand's trigger, turned round for a
/// selfie; a travel waits for the phone at the eyes, a call is answered at the ear. No camera moves.</item>
/// </list>
/// </summary>
public partial class PhoneController : Node
{
    private enum Stage { Pocket, Drawing, Folded, Opening, Open, Closing, Stowing }

    /// <summary>Seconds for the camera to come over the shoulder, onto the map, behind the raised phone.</summary>
    private const float LookSeconds = 0.12f, CoverSeconds = 0.2f, CameraAppSeconds = 0.5f;
    /// <summary>After landing at a travel's end: this long on "Travelling…" so the place is built before it is seen.</summary>
    private const double SettleSeconds = 0.9;
    /// <summary>The fingertip above the glass while it hovers, and on it while it touches (metres).</summary>
    private const float Hover = 0.016f, Touching = 0.002f;
    /// <summary>The main camera's field of view for a selfie, up the tall cover screen.</summary>
    private const float SelfieFov = 80f;
    /// <summary>In VR, a travel waits this long (game seconds, <see cref="GameClock"/>) for the phone raised to the eyes, then blinks.</summary>
    private const double VrRaiseSeconds = 1.5;

    public static PhoneController? Instance { get; private set; }

    /// <summary>The open phone's viewmodel sits where the corner key list and the hand chip are: they hide meanwhile (#1825).</summary>
    public static bool HidesHud { get; private set; }

    /// <summary>The over-the-shoulder view is on: the chat's idle hint line steps aside (real chat lines keep showing).</summary>
    public static bool HidesHint { get; private set; }
    /// <summary>Then and now fills the view (#2639): the tracker and the target\'s marker leave the picture alone.</summary>
    public static bool PictureUp { get; private set; }

    private readonly Func<FootPlayer?> _player;
    private readonly Func<bool> _blocked;
    private PhoneScreens _screens = null!;
    private PhoneMap _map = null!;
    private Label _hint = null!;
    private AudioStreamPlayer _sound = null!;
    private readonly Random _rng = new();

    private Stage _stage = Stage.Pocket;
    private float _look, _cover, _fold, _camApp;
    private int _quick;
    /// <summary>The newest incoming call, shown as a banner on the cover (id, text); -1 when none rings.</summary>
    private int _callId = -1;
    private string? _callText;
    private readonly List<PhoneScreens.Quick> _quicks = new();
    private readonly List<Action> _quickActions = new();
    /// <summary>A teleport held back until the world is hidden.</summary>
    private Func<bool>? _pendingJump;
    /// <summary>Travelling: since when (real clock), and when the body landed there (−1: not yet).</summary>
    private double _travelSince = -1, _landedAt = -1;
    private bool _arrived;
    private double _vrTravelAsked;
    /// <summary>Folds and goes back in the pocket once closed (put away while open, or opened by a teleport).</summary>
    private bool _stowWhenFolded;
    /// <summary>0..1 how black the phone trip has made the picture (checks).</summary>
    public float TripBlack => _sheet?.Alpha ?? 0f;
    /// <summary>A trip is under way, from the pick to the ordinary view at the new place (checks).</summary>
    public bool TripRunning => _trip != Trip.None;
    /// <summary>The phase, how it goes into the black or out of it, how far the phase's leg is, 0..1, and the leg's seconds (checks).</summary>
    internal (Trip Phase, PhoneTrip.Way Way, float T, float Seconds) TripNow => (_trip, _tripWay, (float)_tripT, (float)_tripSeconds);
    /// <summary>In, Back (In cancelled: the same way backwards), Black (the jump has run), Out.</summary>
    internal enum Trip { None, In, Back, Black, Out }
    private Trip _trip;
    private PhoneTrip.Way _tripWay;
    /// <summary>0..1 through the leg, and its seconds (0: In has not started moving).</summary>
    private double _tripT, _tripSeconds, _tripStart, _blackSince;
    /// <summary>The view the trip left, kept as it was while the lens flies from it: square on the phone, over the shoulder, in the suit's eyes.</summary>
    private bool _keepCover, _keepShoulder, _keepEyes;
    private FootPlayer? _tripBody;
    private PhoneTrip.Sheet? _sheet;
    private string _tripLabel = "", _tripLine = "";
    private string? _tripNote;
    /// <summary>What the last trip said at its end when it went wrong, or null (checks).</summary>
    internal string? TripNote => _tripNote;
    /// <summary>The checks' place that never loads: no arrival is heard.</summary>
    internal bool DeafToArrival { get; set; }
    private bool _shooting;
    private string _hintShown = "";
    /// <summary>The app last open this session (Home until one is): the second press opens on it (#1825).</summary>
    private PhoneScreens.Page _lastApp = PhoneScreens.Page.Home;
    /// <summary>The right button is held: the mouse is captured and turns the view; where the cursor was is <see cref="_lookFrom"/> (#1825).</summary>
    private bool _lookHeld, _wasSprint;
    private Vector2 _lookFrom;
    private InviteService? _invites;

    // the finger: where the cursor points on the screen in view, or (led by the keys) over what is selected
    private Vector2? _cursorUv;
    private bool _cursorOnCover, _keysLead;
    private float _touch;
    private double _tapUntil;
    /// <summary>The camera app turned round: the main camera films you, the cover shows you.</summary>
    private bool _selfie;
    private PhoneWallpaper.Choice _walls = new();
    // a mouse press waiting to be a click or a swipe
    private bool _pressed, _dragging;
    /// <summary>The press is on then and now's picture (#2639): it moves the line, and is no tap or swipe.</summary>
    private bool _pairDrag, _vrPairDrag;
    private Vector2 _pressAt, _lastAt;
    private Vector2? _pressUv;
    /// <summary>Canvas pixels in a millimetre (the finger's slop, swipe and targets are millimetres, #1253), measured each frame.</summary>
    private float _pxPerMm = 10f;
    /// <summary>The press waiting to be a click or a swipe came from a finger (touch), not a mouse.</summary>
    private bool _pressFinger;

    /// <summary>The id of the last photo the camera app took, for the checks.</summary>
    public string? LastPhoto { get; private set; }

    /// <summary>Where the cursor is on the screen in view (0..1, unclamped), for the checks; null off it.</summary>
    internal Vector2? CursorUv => _cursorUv;

    /// <summary>The two screens, for the checks.</summary>
    internal PhoneScreens Screens => _screens;

    /// <summary>The Map app's big map over the view (#1826).</summary>
    internal PhoneMap Map => _map;

    /// <summary>The Map app is a large map over the view (desktop and pad); in VR and on touch it stays the list on the glass.</summary>
    private static bool MapWanted => !XR.XrSession.Active && !Platform.IsTouch;

    /// <summary>The big map is up: the Map app is shown on an open (or opening) phone and the device shows it over the view.</summary>
    internal bool MapUp => _map.IsUp;

    /// <summary>Puts the keys in the Map's search box ("/"), in the drawer over the map or on the glass.</summary>
    internal void FocusSearch() { if (_mapShown) _map.FocusSearch(); else _screens.FocusSearch(); }

    /// <summary>What the Map's search box holds, for the checks.</summary>
    internal string SearchText => _mapShown ? _map.SearchText : _screens.SearchText;

    /// <summary>The Map's place rows, for the checks.</summary>
    internal int MapRowCount => _mapShown ? _map.RowCount : _screens.MapRowCount;

    private bool _mapShown;

    public bool IsOut => _stage != Stage.Pocket;
    /// <summary>Out and folded, settled (for the checks).</summary>
    internal bool IsFolded => _stage == Stage.Folded;
    /// <summary>Open and settled (on whatever page: square on the map with the world black behind it, or in the hands).</summary>
    public bool IsCovering => _stage == Stage.Open;
    public bool CameraApp => _stage is Stage.Open or Stage.Opening && _screens.Shown == PhoneScreens.Page.Camera;
    /// <summary>The camera app turned round, filming its owner.</summary>
    public bool Selfie => _selfie;
    /// <summary>The newest call waiting for an answer (its invite id), −1 when none rings.</summary>
    public int RingingId => SimCall ?? InviteService.Client?.Newest?.Id ?? -1;
    /// <summary>A call ringing for a check (offline there is no invite service); answered, it moves to <see cref="SimAnswered"/>.</summary>
    internal int? SimCall { get; set; }
    internal int SimAnswered { get; private set; } = -1;
    /// <summary>In VR, the phone's screen is raised to the eyes (set each frame by <c>XR.XrPhone</c>).</summary>
    public bool VrAtEyes { get; set; }
    /// <summary>Out and in the hand, the hinge can be swung by hand (not while travelling).</summary>
    public bool CanSwing => _stage is Stage.Folded or Stage.Opening or Stage.Open or Stage.Closing && _travelSince < 0;

    /// <summary>The emote wheel or the quick menu is open over the phone (#2342): the keys are theirs.</summary>
    private static bool WheelUp => EmoteWheel.AnyOpen || Ui.QuickMenu.Instance is { IsOpen: true };

    /// <param name="player">The local body, on foot; null when there is none.</param>
    /// <param name="blocked">A menu or the loading screen owns the screen.</param>
    public PhoneController(Func<FootPlayer?> player, Func<bool> blocked, Func<PlaceSearchUi?> places, Func<ChatManager?> chat)
    {
        _player = player;
        _blocked = blocked;
        Name = "Phone";
        _screens = new PhoneScreens(places, chat);
        _map = new PhoneMap(player, places, chat);
        _chatOf = chat;
    }

    private readonly Func<ChatManager?> _chatOf = () => null;

    public PhoneController() : this(() => null, () => true, () => null, () => null) { }

    public override void _EnterTree()
    {
        Instance = this;
        Teleporter.Curtain = Curtain;
        Teleporter.Arrived += OnArrived;
    }

    public override void _ExitTree()
    {
        if (Instance == this) { Instance = null; HidesHud = false; HidesHint = false; PictureUp = false; PlayerInput.StickLookTaken = false; }
        if (Teleporter.Curtain == Curtain) Teleporter.Curtain = null;
        EndTrip();
        LeaveStory();
        Teleporter.Arrived -= OnArrived;
        if (_invites != null) _invites.Arrived -= OnCall;
        UiFocus.Set(this, false);
    }

    public override void _Ready()
    {
        _sheet = new PhoneTrip.Sheet();
        AddChild(_sheet);
        AddChild(_screens);
        AddChild(_map);
        ReadyHologram();
        ReadyRephoto();
        _map.TravelAsked += Travel;
        _map.BackPressed += () => { if (_stage is Stage.Open or Stage.Opening) Back(); };
        _map.NoteChanged += note => _screens.SetMapNote(note.Length > 0 ? note : "Drag to move, wheel to zoom, click a place.");
        _screens.SetMapNote("Drag to move, wheel to zoom, click a place.");
        _screens.MapOnView = MapWanted;
        _screens.Here = () => _player() is { } pl ? pl.Global : null;
        _screens.BackPressed += () => { if (_stage is Stage.Open or Stage.Opening) Back(); };
        _screens.TravelPicked += place => Travel(place.E, place.N, place.Name);
        _screens.CommandPicked += cmd =>
        {
            GD.Print($"[phone] {cmd}");
            GameShell.Instance?.World?.GetNodeOrNull<ChatManager>(ChatManager.NodeName)?.Send(cmd);
            if (cmd.StartsWith("/tp", StringComparison.Ordinal) || cmd.StartsWith("/party", StringComparison.Ordinal) || cmd.StartsWith("/fight", StringComparison.Ordinal))
                InviteToasts.Instance?.Flash("Asking…");
        };
        _screens.CallAnswered += Answer;
        _screens.ActivitiesPicked += () => ActivitiesScreen.Open(ActivitiesScreen.Tab.BattleRoyale);
        _screens.JournalPicked += () => AdventureLog.Open();
        _screens.ShutterPressed += () => _ = TakePhoto();
        _screens.SelfiePressed += () => SetSelfie(!_selfie);
        _screens.ZoomPicked += () => Play(PhoneSounds.Tap);
        _screens.WallpaperPicked += SetWallpaper;
        _screens.PageShown += page =>
        {
            if (page != PhoneScreens.Page.Camera && _selfie) SetSelfie(false);
            _compareOn = false;
            if (page is not (PhoneScreens.Page.Home or PhoneScreens.Page.Travel)) _lastApp = page is PhoneScreens.Page.Photo or PhoneScreens.Page.Pair ? PhoneScreens.Page.Photos : page;
            Grip();
        };
        _walls = PhoneWallpaper.Load();
        Callable.From(ApplyWallpapers).CallDeferred();

        var hud = new CanvasLayer { Name = "PhoneHints", Layer = 5 };
        AddChild(hud);
        _hint = new Label { Visible = false, HorizontalAlignment = HorizontalAlignment.Center, Theme = UiTheme.Get() };
        _hint.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.7f));
        _hint.AddThemeConstantOverride("shadow_offset_y", 2);
        _hint.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        _hint.OffsetTop = -64; _hint.OffsetBottom = -36;
        hud.AddChild(_hint);
        _sound = new AudioStreamPlayer { Name = "PhoneSound", Bus = Audio.SfxBus.Name, VolumeDb = -8f };
        AddChild(_sound);
    }

    // ------------------------------------------------------------------ states

    /// <summary>Takes the phone out (folded). False when it cannot come out now.</summary>
    public bool TakeOut()
    {
        if (_stage != Stage.Pocket || !CanUse(out _)) return false;
        GD.Print("[phone] out");
        _stage = Stage.Drawing;
        _quick = 0;
        _screens.ShowPage(PhoneScreens.Page.Home);
        Grip();
        Play(PhoneSounds.Draw);
        return true;
    }

    /// <summary>Opens the phone onto <paramref name="page"/>, taking it out first if it is in the pocket.</summary>
    public void Open(PhoneScreens.Page page = PhoneScreens.Page.Home)
    {
        if (_stage == Stage.Pocket && !TakeOut()) return;
        if (_stage is Stage.Open or Stage.Opening) { _screens.ShowPage(page); return; }
        GD.Print($"[phone] open {page}");
        _stage = Stage.Opening;
        _screens.ShowPage(page);
        Grip();
        Play(PhoneSounds.Hinge);
    }

    /// <summary>The second press: opens on the app last used this session, Home the first time (#1825).</summary>
    public void OpenLast() => Open(_lastApp);

    /// <summary>The app the second press opens on, for the checks.</summary>
    internal PhoneScreens.Page LastApp => _lastApp;

    /// <summary>Back from an app to home; from home, folds the phone.</summary>
    private void Back()
    {
        // over the hologram: its card, then the flat map (#1827)
        if (_holoShown && _screens.Shown == PhoneScreens.Page.Map && HoloBack())
        {
            Play(PhoneSounds.Tap);
            return;
        }
        // over the big map: the drawer closes first, then the card, then the app (#1826)
        if (_mapShown && _screens.Shown == PhoneScreens.Page.Map && _map.StepBack())
        {
            Play(PhoneSounds.Tap);
            return;
        }
        if (_screens.Shown == PhoneScreens.Page.Contacts && _screens.CloseContactsSheet())
        {
            Play(PhoneSounds.Tap);
            return;
        }
        if (_screens.Shown == PhoneScreens.Page.Pair)
        {
            if (_screens.PairFresh || _screens.PairShown is not { } pair) _screens.ShowPage(PhoneScreens.Page.Camera);
            else _screens.ShowPhoto(pair.Now);
            Play(PhoneSounds.Tap);
            return;
        }
        if (_screens.Shown == PhoneScreens.Page.Photo)
        {
            _screens.ShowPage(PhoneScreens.Page.Photos);
            Play(PhoneSounds.Tap);
            return;
        }
        if (_selfie)
        {
            SetSelfie(false);
            return;
        }
        if (_screens.Shown == PhoneScreens.Page.Training)
        {
            _screens.ShowPage(PhoneScreens.Page.Activities);
            Play(PhoneSounds.Tap);
            return;
        }
        // any page but Home and Travel goes up one level, so a new app can never fold the phone by accident
        if (_screens.Shown is not (PhoneScreens.Page.Home or PhoneScreens.Page.Travel))
        {
            _screens.ShowPage(PhoneScreens.Page.Home);
            Play(PhoneSounds.Tap);
            return;
        }
        if (_screens.Shown == PhoneScreens.Page.Travel)
        {
            CancelTravel();   // before the jump runs; once there, the phone folds by itself
            return;
        }
        Fold();
    }

    /// <summary>Seconds Esc / B is held to put the phone away from any page (a tap is one step back).</summary>
    public const float StowHoldSeconds = 0.4f;
    private float _backHeld;

    /// <summary>Esc or the pad's B held for <see cref="StowHoldSeconds"/> puts the phone away from wherever it is (#1253).</summary>
    private void HoldBackToStow(float dt)
    {
        bool held = _stage is Stage.Folded or Stage.Open && !_blocked() && !WheelUp && !XR.XrSession.Active && !Typing && !TripRunning
            && _screens.Shown != PhoneScreens.Page.Travel && (Input.IsActionPressed("ui_cancel") || Input.IsActionPressed(PlayerInput.Menu));
        _backHeld = held ? _backHeld + dt : 0f;
        if (_backHeld < StowHoldSeconds) return;
        _backHeld = 0f;
        PutAway();
    }

    /// <summary>Folds the open phone back to its cover screen.</summary>
    public void Fold()
    {
        if (_stage is not (Stage.Open or Stage.Opening)) return;
        GD.Print("[phone] fold");
        _stage = Stage.Closing;
        _lookHeld = false;
        _map.PointerEnabled = true;
        if (_screens.Shown == PhoneScreens.Page.Camera) _screens.ShowPage(PhoneScreens.Page.Home);
        Grip();
        Play(PhoneSounds.Hinge);
    }

    /// <summary>Puts the phone away, folding it first if it is open.</summary>
    public void PutAway()
    {
        if (_stage == Stage.Pocket || _stage == Stage.Stowing) return;
        GD.Print("[phone] away");
        if (_stage is Stage.Open or Stage.Opening or Stage.Closing)
        {
            _stowWhenFolded = true;
            Fold();
            return;
        }
        _stage = Stage.Stowing;
    }

    /// <summary>Into the pocket at once, without the camera's way back (no body, a vehicle, swimming).</summary>
    private void Drop()
    {
        if (GhostAim != null) DropGhost();
        _stage = Stage.Pocket;
        _look = _cover = _fold = _camApp = 0f;
        _vrHinge = null;
        if (_trip is Trip.In or Trip.Back)
        {
            // the jump runs only in the black: what takes the phone away (water, a fall, a vehicle) ends the trip here
            if (_pendingJump != null) InviteToasts.Instance?.Flash($"The trip to {_tripLabel} was stopped.");
            _pendingJump = null;
            EndTrip();
        }
        _pendingJump?.Invoke();
        _pendingJump = null;
        if (_trip == Trip.None) _travelSince = -1;
        _stowWhenFolded = false;
        _cursorUv = null;
        HidesHud = HidesHint = TripRunning;
        PictureUp = false;   // no frame of a phone in the pocket would clear it: the tracker and the toasts would stay hidden
        _pressed = _dragging = _pairDrag = _lookHeld = false;
        _map.PointerEnabled = true;
        SyncMap();
        DropHolo();
        if (_selfie) SetSelfie(false);
        _screens.SetActive(false);
        _hint.Visible = false;
        Grip();
    }

    /// <summary>
    /// Who has the keys and the mouse (#1825): the phone never stops the body. It holds <see cref="UiFocus"/> only
    /// while a text box in it has the keys (letters type, the body stands), and on a touch device (its on-screen
    /// controls stay out of the enlarged screen's way). The cursor shows while the phone is out and works the
    /// screen; HOLDING the right button captures the mouse and turns the view (<see cref="StartLook"/>); the camera
    /// app has the mouse captured always (#1149).
    /// </summary>
    private void Grip()
    {
        // VR (#920): the body walks on while you read, as with a real phone; the fingertip is the pointer
        if (XR.XrSession.Active)
        {
            UiFocus.Set(this, false);
            return;
        }
        bool cameraApp = _stage is Stage.Open or Stage.Opening && _screens.Shown == PhoneScreens.Page.Camera;
        UiFocus.Set(this, HoldsFocus);
        if (_blocked()) return;
        // the cursor shows only while the phone is open (#1825); folded, in the pocket and coming back, the mouse looks as ever.
        // Touch keeps the pointer free whenever the phone is out (its finger plays the mouse).
        bool visible = TripRunning && !Platform.IsTouch ? false : Platform.IsTouch ? _stage != Stage.Pocket && !cameraApp
            : _stage is Stage.Open or Stage.Opening && !cameraApp && !_lookHeld;
        if (visible) MouseCapture.Mode = Input.MouseModeEnum.Visible;
        else MouseCapture.Capture();
    }

    /// <summary>The body stands through a trip (#2400), in the pocket too: the controls come back with the ordinary view.</summary>
    private bool HoldsFocus => !XR.XrSession.Active && (TripRunning || _stage != Stage.Pocket
        && (Typing || Platform.IsTouch && !(_stage == Stage.Open && _screens.Shown == PhoneScreens.Page.Camera)));

    /// <summary>A text box on the phone's screen has the keys (Map search).</summary>
    private bool Typing => _stage != Stage.Pocket && (_screens.Inner.GuiGetFocusOwner() is LineEdit || _map.Typing);

    /// <summary>The right button went down: the mouse is captured and turns the view until it is let go (the cursor hidden meanwhile).</summary>
    private void StartLook()
    {
        if (_lookHeld || Platform.IsTouch) return;
        _lookHeld = true;
        _lookFrom = GetViewport().GetMousePosition();
        _pressed = _dragging = _pairDrag = false;
        _map.PointerEnabled = false;
        Grip();
    }

    /// <summary>The right button went up: the cursor is back where it was.</summary>
    private void EndLook()
    {
        if (!_lookHeld) return;
        _lookHeld = false;
        _map.PointerEnabled = true;
        Grip();
        if (!MouseCapture.TestWindow && !MouseCapture.Disabled) Input.WarpMouse(_lookFrom);
    }

    private bool CanUse(out string? why)
    {
        why = null;
        var p = _player();
        if (p == null || _blocked()) { why = "Not now"; return false; }
        if (p is not { Ride: RideKind.OnFoot, RidingAlong: false, IsSwimming: false, IsClimbing: false, Ragdolled: false, Downed: false, Fighting: false })
        {
            why = "On foot only";
            return false;
        }
        return true;
    }

    /// <summary>Only the travelling curtain is seen square on, close, the world black behind (#1825); every app is in the hands, the world visible. A suit's eyes (#2178) show the open phone as their reflection instead.</summary>
    private bool FullView => _screens.Shown == PhoneScreens.Page.Travel || PairView || TouchSquare || EyesView;

    /// <summary>Then and now (#2639) is a picture to look at, not an app to use: seen square on and close, the world still round it.</summary>
    private bool PairView => _screens.Shown == PhoneScreens.Page.Pair;

    /// <summary>A suit's eyes (#2178): every app but the camera is seen in the reflection, then filling the window (open only; folded the camera is the gameplay one).</summary>
    private bool EyesView => _screens.Shown != PhoneScreens.Page.Camera && !BigMap && _player() is { PhoneInEyes: true };

    /// <summary>The Map app is the big see-through map (#1826): the lens is the gameplay one, in a suit too.</summary>
    private bool BigMap => _screens.Shown == PhoneScreens.Page.Map && MapWanted;

    /// <summary>Touch (#1253): every app but the camera is seen square on, enlarged to fill the phone, so a finger can hit 7 mm targets.</summary>
    private bool TouchSquare => Platform.IsTouch && !XR.XrSession.Active && _screens.Shown != PhoneScreens.Page.Camera && !_holoShown;

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        // the client's invite service comes with the connection, after this node: follow whichever is current
        if (InviteService.Client != _invites)
        {
            if (_invites != null) _invites.Arrived -= OnCall;
            _invites = InviteService.Client;
            if (_invites != null) _invites.Arrived += OnCall;
        }
        var p = _player();
        StepTrip(dt);   // before any early return: the black never outlives its trip
        HoldBackToStow(dt);
        if (_stage != Stage.Pocket && (p == null || !CanUse(out _) && !_blocked()))
        {
            if (p != null) Release(p);
            Drop();
            return;
        }
        if (_stage == Stage.Pocket || p == null) return;

        // the body walks on (#1825): the phone holds the keys only while a text box in it does
        UiFocus.Set(this, HoldsFocus);
        // folded, the mouse is the view's, so the finger follows the selected tile (keys lead it)
        if (!Platform.IsTouch && _stage is Stage.Folded or Stage.Drawing) _keysLead = true;
        // a NEW sprint start puts the phone away, as it holsters an item; not on the travel curtain, not in VR (its own buttons)
        bool sprint = p.SprintIntent;
        if (sprint && !_wasSprint && !XR.XrSession.Active && !TripRunning && _travelSince < 0 && _stage is Stage.Folded or Stage.Open or Stage.Opening) PutAway();
        _wasSprint = sprint;

        // the camera moves only once the phone is in the hands
        bool inHands = p.PhoneModel is { Visible: true };
        bool open = _stage is Stage.Opening or Stage.Open;
        float lookTo = _stage == Stage.Stowing ? 0f : 1f;
        _look = Mathf.MoveToward(_look, lookTo, dt / LookSeconds);
        // in VR the free hand may hold the front half (VrHinge): the hinge is where the hand has it
        _fold = _vrHinge ?? Mathf.MoveToward(_fold, open ? 1f : 0f, dt / PhoneModel.UnfoldSeconds);
        // the map: the lens closes in once the hinge is open, the world fades out only once it is there
        // a trip keeps the view it left: the lens flies from that (#2400)
        bool full = TripRunning ? _keepCover : FullView;
        float coverWant = open && full && _fold >= 1f ? 1f : 0f;
        _cover = Mathf.MoveToward(_cover, coverWant, dt / CoverSeconds);
        _camApp = Mathf.MoveToward(_camApp, open && _screens.Shown == PhoneScreens.Page.Camera && _fold >= 1f ? 1f : 0f, dt / CameraAppSeconds);

        switch (_stage)
        {
            case Stage.Drawing when _look >= 1f && inHands:
                _stage = Stage.Folded;
                break;
            case Stage.Opening when _fold >= 1f && _cover == coverWant:
                _stage = Stage.Open;
                Grip();
                break;
            case Stage.Closing when _cover <= 0f && _camApp <= 0f && _fold <= 0.05f:
                _stage = Stage.Folded;
                Grip();
                if (_stowWhenFolded) { _stowWhenFolded = false; _stage = Stage.Stowing; }
                break;
            case Stage.Stowing when _look <= 0f:
                Release(p);
                Drop();
                GD.Print("[phone] in the pocket");
                return;
        }

        _screens.MapOnView = MapWanted;
        SyncHolo(p, dt);
        SyncMap();
        if (_mapShown && open && !_lookHeld && !Typing && !_map.DrawerOpen) _map.PanBy(MapPanDirection(), dt);

        p.PhoneState = !open ? FootPlayer.PhoneFoldedState
            : _screens.Shown == PhoneScreens.Page.Camera ? _selfie ? FootPlayer.PhoneSelfieState : FootPlayer.PhoneCameraState
            : FootPlayer.PhoneOpenState;
        p.PhoneLook = _look;
        // open on an app, third person: the camera comes over the shoulder onto the phone in the hands (#1825); folded it never does
        // (not with the big map up: the camera eases back to the gameplay one under it, and the phone goes to its small corner pose, #1826)
        p.PhoneShoulderWant = TripRunning ? _keepShoulder : open && !FullView && !_mapShown && !_holoShown && _screens.Shown is not PhoneScreens.Page.Camera and not PhoneScreens.Page.Travel;
        p.PhoneEyesWanted = TripRunning ? _keepEyes : open && EyesView;
        p.PhoneCover = _cover;
        p.PhoneFold = _fold;
        p.PhoneCameraApp = _camApp;
        // black behind the phone only once the lens is all the way in: first closer, then the fade
        // a suit's eyes keep the world in view (#2178): no black sheet; the curtain still counts the held framing as covered (PhoneBackdropShown)
        p.PhoneBackdrop = _cover >= 1f && !p.PhoneInEyes && !(PairView && !TouchSquare) && !(TripRunning && _tripSeconds > 0) ? 1f : 0f;
        p.PhoneTilt = open && !FullView && _screens.Shown != PhoneScreens.Page.Camera && _cursorUv is { } c
            ? new Vector2(Mathf.Clamp(c.X * 2f - 1f, -1f, 1f), Mathf.Clamp(c.Y * 2f - 1f, -1f, 1f)) * 0.6f : Vector2.Zero;
        p.PhoneCursorOnScreen = open && _cursorUv is { } cu && cu.X is > 0f and < 1f && cu.Y is > 0f and < 1f;
        StepFinger(p, dt);

        _screens.SetActive(true);
        _screens.SetVr(XR.XrSession.Active);
        var view = GetViewport().GetVisibleRect().Size;
        _pxPerMm = TouchControls.MeasureScreen(GetViewport(), view).PxPerMm;
        _screens.SetTouch(Platform.IsTouch && !XR.XrSession.Active, view.Y / Mathf.Max(_pxPerMm, 0.01f));
        _screens.SetShoulder(p.PhoneShoulderOn || p.PhoneEyesWanted);
        p.PhoneEyeTexture = _screens.Inner.GetTexture();
        _screens.Fit(GetWindow().Size);
        if (p.PhoneModel is { HasLiveScreens: false } model) model.SetScreens(_screens.Cover.GetTexture(), _screens.Inner.GetTexture());
        if (p.PhoneViewmodel is { HasLiveScreens: false } vm) vm.SetScreens(_screens.Cover.GetTexture(), _screens.Inner.GetTexture());
        // the viewmodel fills the lower right while open: the corner's key list and hand chip step aside
        // the corner phone covers the corner key list and the hand chip; the shoulder view has no corner phone but wants the picture clean as on main
        bool eyesUp = p.PhoneEyesWanted && _cover > 0.5f;
        HidesHud = p.PhoneViewShown && _stage == Stage.Open || p.PhoneShoulderOn || eyesUp || TripRunning || p.PhoneHoloOn || open && PairView;
        HidesHint = p.PhoneShoulderOn || eyesUp || TripRunning || p.PhoneHoloOn || open && PairView;
        PictureUp = open && PairView && !XR.XrSession.Active;
        if (_screens.Shown == PhoneScreens.Page.Camera)
        {
            AimLens(p, dt);
            StepGhost(p, dt);
        }
        else if (GhostAim != null) DropGhost();
        _screens.Tick(ClockText(), DateText(), dt);
        RefreshQuick();
        _screens.ShowCover(_quicks, _quick, _callText);
        StepTravelVr();
        ShowHint();
    }

    /// <summary>
    /// The big map over the view is up while the phone is open (or opening) on the Map app and the device shows it (#1826): it
    /// springs in with the phone and goes with it, or when the app changes (the Travel curtain's black replaces it).
    /// </summary>
    private void SyncMap()
    {
        bool want = _stage is Stage.Opening or Stage.Open && _screens.Shown == PhoneScreens.Page.Map && MapWanted && !_holoShown;
        if (want == _mapShown) return;
        _mapShown = want;
        if (want) _map.Show();
        else _map.Hide();
    }

    /// <summary>The arrows and the D-pad as a pan (-1..1); the sticks are the body's (#1826). Read as keys, so it works while a key is held.</summary>
    private static Vector2 MapPanDirection()
    {
        float x = (Input.IsKeyPressed(Key.Right) ? 1f : 0f) - (Input.IsKeyPressed(Key.Left) ? 1f : 0f);
        float y = (Input.IsKeyPressed(Key.Down) ? 1f : 0f) - (Input.IsKeyPressed(Key.Up) ? 1f : 0f);
        for (int pad = 0; pad < 4; pad++)
        {
            x += (Input.IsJoyButtonPressed(pad, JoyButton.DpadRight) ? 1f : 0f) - (Input.IsJoyButtonPressed(pad, JoyButton.DpadLeft) ? 1f : 0f);
            y += (Input.IsJoyButtonPressed(pad, JoyButton.DpadDown) ? 1f : 0f) - (Input.IsJoyButtonPressed(pad, JoyButton.DpadUp) ? 1f : 0f);
        }
        return new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
    }

    private static void Release(FootPlayer p)
    {
        p.PhoneState = FootPlayer.PhonePocketState;
        p.PhoneLook = p.PhoneCover = p.PhoneFold = p.PhoneBackdrop = p.PhoneCameraApp = 0f;
        p.PhoneShoulderWant = false;
        p.PhoneHoloWant = false;
        p.PhoneTilt = Vector2.Zero;
        p.PhoneCursorOnScreen = false;
        p.PhonePointTip = null;
        p.PhonePointDir = null;
    }

    private void ShowHint()
    {
        string text = TripRunning ? "" : _stage is Stage.Folded or Stage.Drawing
            ? XR.XrSession.Active ? "X  open     swipe  choose     tap, or point and trigger  select     B  put away"
            : Platform.IsTouch ? "tap  open     swipe  choose     swipe down, or tap outside  put away"
            : InputHints.Pad ? "D-pad ↑ open     ← →  choose     A  select     B  put away     ·     L stick  walk     R stick  look"
                : "Y  open     ← →  choose     Enter  select     1-6  run     Y  or  ↓  put away     ·     WASD  walk     mouse  look"
            // turned to the face the glass with its own line is out of sight (#2342)
            : CameraApp && _selfie && !XR.XrSession.Active ? Platform.IsTouch ? "tap the cover  shoot     More  emotes"
            : InputHints.Pad ? "RT  shoot     Y  turn back     hold D-pad ↑  emotes     B  back"
                : "Click, Enter  shoot     F  turn back     hold B  emotes     Esc  back"
            : "";
        _hint.Visible = text.Length > 0 && !_blocked();
        if (text != _hintShown) _hint.Text = _hintShown = text;
    }

    // ------------------------------------------------------------------ the finger

    /// <summary>
    /// The free hand's index fingertip: over the cursor's point on the screen (and a little round it),
    /// down onto the glass while the mouse presses or a WASD swipe runs; off the phone when there is
    /// nothing to point at, the hand back on it. Only in the hands: square on the map or raised as a
    /// camera, the hand is out of the picture.
    /// </summary>
    private void StepFinger(FootPlayer p, float dt)
    {
        // VR: the real hand points, not the figure's (#920)
        if (XR.XrSession.Active)
        {
            p.PhonePointTip = p.PhonePointDir = null;
            return;
        }
        bool hands = _stage is Stage.Folded or Stage.Open && _cover <= 0f && _camApp <= 0f && !p.PhoneViewShown;
        Vector2? uv = null;
        bool cover = _cursorOnCover;
        if (_keysLead)
        {
            // led by the keys: over what is selected (the cover's quick action; the inner screen's focus)
            cover = _stage == Stage.Folded;
            uv = cover ? _screens.CoverCardUv() : _screens.FocusUv();
        }
        else if (_cursorUv is { } c && c.X is > -0.2f and < 1.2f && c.Y is > -0.2f and < 1.2f) uv = c;
        // not on the screen (or no cursor): the finger rests just below its bottom edge, off the content (#1825)
        else if (_stage == Stage.Open && p.PhoneShoulderOn) { uv = new Vector2(0.18f, 1.16f); cover = false; }
        bool down = _pressed || RealClock.Now < _tapUntil;
        _touch = Mathf.MoveToward(_touch, down ? 1f : 0f, dt / 0.08f);
        p.PhonePointTip = hands && uv is { } at ? p.PhoneScreenToWorld(at, cover, Mathf.Lerp(Hover, Touching, _touch)) : null;
        p.PhonePointDir = p.PhonePointTip != null ? p.PhoneFingerWay(_stage == Stage.Open && p.PhoneShoulderOn) : null;
    }

    /// <summary>A key pressed what is selected: the finger taps it.</summary>
    private void Tap() => _tapUntil = RealClock.Now + 0.16;

    // ------------------------------------------------------------------ photos and wallpapers

    private void SetWallpaper(string id, bool lockScreen)
    {
        _walls = lockScreen ? _walls with { Lock = id } : _walls with { Home = id };
        PhoneWallpaper.Save(_walls);
        ApplyWallpapers();
        Play(PhoneSounds.Tap);
        InviteToasts.Instance?.Flash(lockScreen ? "Set as the lock screen" : "Set as the home screen");
        GD.Print($"[phone] wallpaper {(lockScreen ? "lock" : "home")} = {id}");
    }

    private void ApplyWallpapers() => _screens.SetWallpapers(
        _walls.Lock is { } l ? PhoneWallpaper.FullOf(l) : null,
        _walls.Home is { } h ? PhoneWallpaper.FullOf(h) : null);

    /// <summary>The wallpapers chosen now, for the checks.</summary>
    internal PhoneWallpaper.Choice Wallpapers => _walls;

    // ------------------------------------------------------------------ the camera app

    /// <summary>
    /// The back lens where the phone's is, looking out of its back, its zoom gliding to the step picked.
    /// Turned for a selfie it films its owner, whose body the eye's camera leaves out (drawn from the eye).
    /// </summary>
    /// <summary>The view a suit's selfie frames its head with, degrees (the cover shows its tall middle, so the head fits across it too).</summary>
    private const float SuitSelfieFov = 80f;

    private void AimLens(FootPlayer p, float dt)
    {
        if (p.PhoneModel is not { Visible: true } phone || p.CameraOrNull is not { } eye) return;
        var lens = _screens.Lens;
        lens.GlobalTransform = phone.GlobalTransform.Orthonormalized() * new Transform3D(Basis.Identity, PhoneModel.LensPoint);
        // a selfie frames the face, as a phone's face tracking does: the lens turned onto the head, the phone's up kept
        if (_selfie)
        {
            var suit = p.SuitHead();
            var face = suit?.Centre ?? p.GlobalPosition + Vector3.Up * 1.58f;
            var at = lens.GlobalPosition;
            // a suit's big head does not fit an arm's length away: the lens stands off along the line from the head to the hand, a touch above
            // the face (it looks slightly down at it), far enough that head and ears fill the frame at a natural angle
            if (suit is { } big && !p.UsesSelfieStick)
            {
                var from = (at - face).Normalized() + Vector3.Up * 0.25f;
                float stand = big.Radius * 1.3f / Mathf.Tan(Mathf.DegToRad(SuitSelfieFov * 0.5f));
                at = face + from.Normalized() * Mathf.Max(stand, at.DistanceTo(face));
            }
            if (at.DistanceSquaredTo(face) > 0.01f) lens.GlobalTransform = new Transform3D(Basis.LookingAt(face - at, Vector3.Up), at);
        }
        // a zoom eases in, as a phone's does between its lenses
        // a selfie wide, at arm's length the face and what is behind it; a zoom eases in, as a phone's does between its lenses
        float fov = _selfie ? (p.UsesSelfieStick && p.SuitHead() != null ? FootPlayer.StickFov : SelfieFov) : _screens.LensFovNow;
        // a suit's big head and ears (#2178) are taken in whole: the lens widens just enough, by the longer side of the cover's shape
        if (_selfie && p.SuitHead() is { } head)
        {
            float need = Mathf.Atan(head.Radius * 1.05f / Mathf.Max(lens.GlobalPosition.DistanceTo(head.Centre), 0.1f));
            // the lens is wide but the cover shows its tall middle: the vertical view must hold the head, and its share across the cover's width too
            float tall = Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(need) * PhoneModel.CoverSize.Y / PhoneModel.CoverSize.X));
            fov = Mathf.Max(fov, Mathf.Min(tall, p.UsesSelfieStick ? 90f : 120f));
        }
        lens.Fov = Mathf.Lerp(lens.Fov, fov, MathX.Damp(7f, dt));
        // what the eye sees, less the viewmodel layer; a selfie also sees the body the eye leaves out
        lens.CullMask = (eye.CullMask | (_selfie ? Avatar.OwnBody.Layer : 0u)) & ~Items.HeldItemVisual.ViewmodelLayer;
        if (lens.Far != eye.Far) lens.Far = eye.Far;   // a range 10 km off is in the picture, as it is to the eye
        if (lens.Environment != eye.Environment) lens.Environment = eye.Environment;
        if (lens.Attributes != eye.Attributes) lens.Attributes = eye.Attributes;
    }

    /// <summary>The shutter: one frame through the back lens, into the photo album (as the Polaroid's shots go).</summary>
    private async Task TakePhoto()
    {
        if (_shooting || _player() is not { } p || _screens.Shown != PhoneScreens.Page.Camera) return;
        _shooting = true;
        try
        {
            Play(PhoneSounds.Shutter);
            float fov = _screens.Lens.Fov;
            // an old photo wanted near here (#2639): how the player had it framed, before anything moves
            var old = _screens.Ghost.Photo;
            var aim = GhostAim;
            var (yaw, pitch) = old != null ? Adventure.Rewards.RewardPhotos.Aim(_screens.Lens, p.Origin) : default;
            bool match = old != null && aim is { Match: true };
            var image = await Items.PhotoCapture.Render(this, match ? Straight(old!, p) : _screens.Lens, match ? CoverFov(old!) : fov, follow: !match, snowless: match);
            // what the screen showed, no more: the lens's frame cropped to the viewfinder's shape (the tall
            // cover for a selfie, the inner screen otherwise), the same height of view
            var finder = _screens.Finder.Size;
            image = CropTo(image, match ? Adventure.Rewards.OldPhoto.Aspect : (float)finder.X / finder.Y);
            // beside the album's prints (--photo-dir moves both, for the checks)
            string dir = System.IO.Path.GetDirectoryName(Items.PhotoStore.LocalDir)!;
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, $"phone_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            image.SavePng(path);
            var at = p.Global;
            float focal = 12f / Mathf.Tan(Mathf.DegToRad(fov) * 0.5f);
            // by a birthday cake (#1423): the birthday frame, a selfie with the cake too
            string id = Items.PhotoStore.Save(image, at.Lv95.E, at.Lv95.N, at.Alt, focal, path,
                birthday: Occasions.Birthdays.BirthdayService.Instance?.CakeNear(p.GlobalPosition) == true);
            GD.Print($"[phone] {(_selfie ? "selfie" : "photo")} {id} ({_screens.Zoom:0.#}×, {path})");
            LastPhoto = id;
            _screens.Shot(Items.PhotoStore.Texture(id));
            InviteToasts.Instance?.Flash("Photo saved to your album");
            if (old != null && aim is { } framed) AskRephoto(id, old, framed, yaw, pitch, fov);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[phone] the photo failed: {e.Message}");
        }
        finally
        {
            _shooting = false;
        }
    }

    /// <summary>
    /// The field of view to render a matched shot at: the old photo's; in a window narrower than its shape (a phone held
    /// upright) wider, so that the crop to that shape is the old photo's view again and not a magnified one.
    /// </summary>
    private float CoverFov(Adventure.Rewards.OldPhoto old)
    {
        var size = GetViewport().GetTexture().GetSize();
        float narrow = Mathf.Max(1f, Adventure.Rewards.OldPhoto.Aspect * size.Y / Mathf.Max(size.X, 1f));
        return Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(old.Fov) / 2f) * narrow));
    }

    /// <summary>The middle of <paramref name="image"/> at <paramref name="aspect"/> (width over height), as a screen covered by it shows.</summary>
    internal static Image CropTo(Image image, float aspect)
    {
        int w = image.GetWidth(), h = image.GetHeight();
        if (w <= 0 || h <= 0 || aspect <= 0f) return image;
        var region = (float)w / h > aspect
            ? new Rect2I((w - Mathf.RoundToInt(h * aspect)) / 2, 0, Mathf.RoundToInt(h * aspect), h)
            : new Rect2I(0, (h - Mathf.RoundToInt(w / aspect)) / 2, w, Mathf.RoundToInt(w / aspect));
        return region.Size == new Vector2I(w, h) ? image : image.GetRegion(region);
    }

    /// <summary>
    /// A selfie, the foldable's way: the open phone turned round so its main camera and its cover screen
    /// face you; the cover shows the main camera's view (the lens resized to the cover's shape).
    /// </summary>
    private void SetSelfie(bool on)
    {
        if (on && _screens.Shown != PhoneScreens.Page.Camera) return;
        _selfie = on;
        _screens.SetSelfie(on);
        var size = on ? new Vector2I(496, 734) : (Vector2I)((Vector2)_screens.Inner.Size * 0.6f);
        if (_screens.Finder.Size != size) _screens.Finder.Size = size;
        Play(PhoneSounds.Hinge);
        GD.Print($"[phone] selfie {(on ? "on" : "off")}");
    }

    // ------------------------------------------------------------------ quick actions

    private void RefreshQuick()
    {
        _quicks.Clear();
        _quickActions.Clear();
        if (InviteService.Client?.Newest is { } call) { _callId = call.Id; _callText = $"{call.PeerName}: {call.Title}"; }
        else { _callId = -1; _callText = null; }
        // a fixed order, so the same key or place is always the same app
        Add(new("Open"), OpenLast);
        Add(new("Map"), () => Open(PhoneScreens.Page.Map));
        Add(new("Camera"), () => Open(PhoneScreens.Page.Camera));
        Add(new("Contacts"), () => Open(PhoneScreens.Page.Contacts));
        Add(new("Photos"), () => Open(PhoneScreens.Page.Photos));
        Add(new("Activities"), () => Open(PhoneScreens.Page.Activities));
        _quick = Mathf.Clamp(_quick, 0, _quicks.Count - 1);

        void Add(PhoneScreens.Quick q, Action run)
        {
            _quicks.Add(q);
            _quickActions.Add(run);
        }
    }

    private void Answer(int id, bool accept)
    {
        if (InviteService.Client is not { } invites) return;
        GD.Print($"[phone] {(accept ? "answer" : "decline")} {id}");
        if (accept) invites.Accept(id);
        else invites.Decline(id);
        Play(PhoneSounds.Tap);
    }

    /// <summary>A call came in: the phone buzzes in the pocket (the toast chimes on screen); in VR it rings from the real pocket (<c>XR.XrPhone</c>).</summary>
    private void OnCall(InviteView call)
    {
        if (!XR.XrSession.Active) Play(PhoneSounds.Buzz);
    }

    /// <summary>VR: the phone raised to an ear answers the newest call (#920 phase 3).</summary>
    public void VrAnswer()
    {
        if (SimCall is { } sim)
        {
            GD.Print($"[phone] answer {sim} at the ear");
            SimAnswered = sim;
            SimCall = null;
            return;
        }
        if (InviteService.Client?.Newest is { } call) Answer(call.Id, true);
    }

    // ------------------------------------------------------------------ travel

    /// <summary>The Map app's pick: a teleport, run behind the phone.</summary>
    private void Travel(GlobalPos at, string label)
    {
        if (!Permissions.CanTeleport)
        {
            InviteToasts.Instance?.Flash("This server does not allow travelling.");
            return;
        }
        Teleporter.Instance?.TeleportTo(at, label);
    }

    private void Travel(double e, double n, string label)
    {
        if (!Permissions.CanTeleport)
        {
            InviteToasts.Instance?.Flash("This server does not allow travelling.");
            return;
        }
        Teleporter.Instance?.TeleportTo(e, n, label);
    }

    /// <summary>
    /// <see cref="Teleporter.Curtain"/>: with the phone out, a jump waits for the black of a trip through the eye (<see cref="StepTrip"/>), in VR
    /// for the phone before the eyes (<see cref="StepTravelVr"/>). In the pocket, the jump goes as it always did.
    /// </summary>
    private bool Curtain(string where, Func<bool> jump)
    {
        if (_trip is Trip.Black or Trip.Out) { GD.Print("[phone] already travelling"); return true; }
        if (_stage == Stage.Pocket || _player() is not { } p) return false;
        GD.Print($"[phone] travel behind the phone to {where}");
        _pendingJump = jump;
        _travelSince = RealClock.Now;
        _vrTravelAsked = GameClock.Now;
        _landedAt = -1;
        _arrived = false;
        // it goes away again once there, as a call answered from the cover does
        _stowWhenFolded = true;
        if (!XR.XrSession.Active && _trip == Trip.None)
        {
            _keepCover = FullView;
            _keepShoulder = p.PhoneShoulderWant;
            _keepHolo = p.PhoneHoloWant;
            _keepEyes = p.PhoneEyesWanted;
            _trip = Trip.In;
            _tripT = _tripSeconds = 0;
            _tripStart = RealClock.Now;
        }
        else if (_trip == Trip.Back) _trip = Trip.In;   // asked again on the way back: in again from there
        _tripLabel = where;
        _tripLine = $"Going to {where}…";
        _tripNote = null;
        _screens.ShowTravel(where, XR.XrSession.Active ? "Bring the phone to your eyes" : "");
        Grip();
        if (_stage != Stage.Open)
        {
            _stage = Stage.Opening;
            Play(PhoneSounds.Hinge);
        }
        return true;
    }

    /// <summary>Back before the jump has run: stay where we are; the lens goes back the way it came, the phone to its home screen.</summary>
    private void CancelTravel()
    {
        if (_pendingJump == null) return;
        GD.Print("[phone] travel cancelled");
        _pendingJump = null;
        _travelSince = -1;
        _stowWhenFolded = false;
        if (_trip == Trip.In) _trip = Trip.Back;
        _screens.ShowPage(PhoneScreens.Page.Home);
        Play(PhoneSounds.Tap);
    }

    /// <summary>Runs the held jump; false when there was nothing to move after all.</summary>
    private bool RunPendingJump()
    {
        _screens.HideTravelCancel();
        var jump = _pendingJump;
        _pendingJump = null;
        return jump?.Invoke() ?? false;
    }

    private void OnArrived()
    {
        if (_travelSince < 0 || DeafToArrival) return;
        _arrived = true;
    }

    /// <summary>In VR, where the eye never moves: the jump runs once the player's own hand has put the screen before the eyes, or behind a blink if it has not come (#920).</summary>
    private void StepTravelVr()
    {
        if (TripRunning) return;
        if (_pendingJump != null)
        {
            if (VrAtEyes && _fold >= 1f)
            {
                GD.Print("[phone] travel behind the phone at the eyes");
                RunPendingJump();
            }
            else if (GameClock.Now - _vrTravelAsked > VrRaiseSeconds)
            {
                XR.XrSession.Rig?.Blink();
                RunPendingJump();
            }
        }
        if (_travelSince < 0 || _pendingJump != null || !Landed()) return;
        GD.Print($"[phone] arrived ({RealClock.Now - _travelSince:F1} s)");
        _travelSince = -1;
        _screens.ShowPage(PhoneScreens.Page.Home);
        if (_stowWhenFolded) PutAway();
        else Fold();
    }

    /// <summary>Set down on loaded ground (or in water) and settled there, or out of time.</summary>
    private bool Landed()
    {
        if (_arrived && _landedAt < 0 && _player() is { } p && (p.IsOnFloor() || p.IsSwimming)) _landedAt = RealClock.Now;
        return _landedAt >= 0 && RealClock.Now - _landedAt > SettleSeconds || RealClock.Now - _travelSince > PhoneTrip.LoadSeconds;
    }

    /// <summary>The way into the black, or out of it, for the view the player has now (#2400).</summary>
    private static PhoneTrip.Way WayFor(FootPlayer p, bool outward)
    {
        if (GameSettings.Current.ReduceMotion) return PhoneTrip.Way.Fade;
        // a suit's eye the lens is held on, first person or not
        if (!outward && p.PhoneEyeHeldNow) return PhoneTrip.Way.Lens;
        if (p.ChoseFirstPerson) return PhoneTrip.Way.Lids;
        return p.CanFlyToEye ? PhoneTrip.Way.Lens : PhoneTrip.Way.Fade;
    }

    /// <summary>
    /// A trip's phases (#2400): In to full black, the jump there, the phone put away and the place loading behind it (a line says so after a while), Out
    /// to the ordinary view; a cancelled In goes backwards. The black never stays: the player dying or gone, a headset or the hard time limit clear
    /// it and give the view and the controls back.
    /// </summary>
    private void StepTrip(float dt)
    {
        if (_sheet == null) return;
        var p = _player();
        bool gone = p == null || p.Health <= 0f || p.Downed || p != _tripBody && _tripBody != null && TripRunning;
        if (TripRunning && (gone || RealClock.Now - _tripStart > PhoneTrip.HardLimitSeconds || XR.XrSession.Active))
        {
            GD.Print("[phone] trip ended by safety: " + (gone ? "player gone or dead" : XR.XrSession.Active ? "headset" : "time limit"));
            _pendingJump = null;
            _travelSince = -1;
            EndTrip();
            if (_stage != Stage.Pocket)
            {
                if (p != null) Release(p);
                Drop();
            }
        }
        if (!TripRunning)
        {
            if (_sheet.Alpha > 0f) _sheet.Set(Mathf.MoveToward(_sheet.Alpha, 0f, dt / PhoneTrip.ClearSeconds));
            return;
        }
        _tripBody = p;
        UiFocus.Set(this, HoldsFocus);
        HidesHud = HidesHint = true;
        float step = Mathf.Min(dt, PhoneTrip.MaxStepSeconds);
        string line = "";
        switch (_trip)
        {
            case Trip.In:
                if (_tripSeconds == 0)
                {
                    // touch: the phone is square on with its Cancel button, which a finger needs a moment to hit
                    if (Platform.IsTouch && RealClock.Now - _travelSince < PhoneTrip.TouchCancelSeconds) break;
                    _tripWay = WayFor(p!, false);
                    _tripSeconds = PhoneTrip.InSeconds + (_tripWay == PhoneTrip.Way.Lens && !p!.PhoneEyeHeldNow ? PhoneTrip.SwingSeconds : 0f);
                }
                if (_tripT >= 1 && _sheet.Alpha >= 1f) { JumpInTheBlack(p!); break; }   // the frame after the picture was drawn black
                _tripT = Math.Min(1, _tripT + step / _tripSeconds);
                break;
            case Trip.Back:
                if (_tripSeconds > 0) _tripT -= step / _tripSeconds;
                if (_tripSeconds == 0 || _tripT <= 0)
                {
                    _tripT = 0;
                    EndTrip();
                    return;
                }
                break;
            case Trip.Black:
                if (RealClock.Now - _blackSince > PhoneTrip.ProgressAfterSeconds) line = _tripLine;
                if (RealClock.Now - _blackSince < PhoneTrip.PocketSeconds || _travelSince >= 0 && !Landed()) break;
                if (_travelSince >= 0)
                {
                    GD.Print($"[phone] arrived ({RealClock.Now - _travelSince:F1} s)");
                    if (_landedAt < 0) _tripNote = $"{_tripLabel} is still loading.";
                    _travelSince = -1;
                }
                _tripWay = WayFor(p!, true);   // the view may have changed under the black (water, a ride)
                _tripSeconds = PhoneTrip.OutSeconds;
                _trip = Trip.Out;
                if (_tripNote != null) InviteToasts.Instance?.Flash(_tripNote);
                break;
            case Trip.Out:
                _tripT += step / _tripSeconds;
                if (_tripT < 1) break;
                EndTrip();
                _sheet.Set(0f);
                return;
        }
        bool outward = _trip is Trip.Black or Trip.Out;
        float t = (float)_tripT;
        p!.SetPhoneFlight(_tripWay == PhoneTrip.Way.Lens && _tripSeconds > 0 ? outward ? FootPlayer.FlightOut : FootPlayer.FlightIn : 0, t);
        if (_trip == Trip.Black) _sheet.Set(1f, 0f, line);
        else if (_tripSeconds > 0) _sheet.Set(PhoneTrip.BlackAt(_tripWay, outward, t), _tripWay == PhoneTrip.Way.Lids ? PhoneTrip.LidsAt(outward, t) : 0f);
    }

    /// <summary>The picture is all black: the jump, and the phone into the pocket unseen. A jump that fails comes out of the eye where it went in.</summary>
    private void JumpInTheBlack(FootPlayer p)
    {
        if (!RunPendingJump())
        {
            GD.Print("[phone] the jump failed: back out where we were");
            _tripNote = $"Could not travel to {_tripLabel}.";
            _travelSince = -1;
        }
        _trip = Trip.Black;
        _blackSince = RealClock.Now;
        _tripT = 0;
        _tripWay = WayFor(p, true);
        _screens.ShowPage(PhoneScreens.Page.Home);
        Release(p);
        Drop();
    }

    /// <summary>The trip is over, however it ended: the camera is the game's, the keys and the mouse are the body's (or the open phone's) again.</summary>
    private void EndTrip()
    {
        bool was = TripRunning;
        _trip = Trip.None;
        _tripSeconds = 0;
        if (_tripBody != null && IsInstanceValid(_tripBody)) _tripBody.SetPhoneFlight(0, 0f);
        _tripBody = null;
        if (!was) return;
        HidesHud = HidesHint = false; PictureUp = false;
        if (IsInsideTree()) Grip();
    }

    // ------------------------------------------------------------------ input

    /// <summary>
    /// A key's direction on the phone: the arrow keys or the pad's D-pad (or a <c>ui_*</c> action). Never WASD or a
    /// stick: those walk (#1825).
    /// </summary>
    private static Vector2? Direction(InputEvent e)
    {
        if (e is InputEventKey k)
            return k.PhysicalKeycode switch
            {
                Key.Up => Vector2.Up, Key.Down => Vector2.Down, Key.Left => Vector2.Left, Key.Right => Vector2.Right, _ => null,
            };
        if (e is InputEventJoypadButton j)
            return j.ButtonIndex switch
            {
                JoyButton.DpadUp => Vector2.Up, JoyButton.DpadDown => Vector2.Down,
                JoyButton.DpadLeft => Vector2.Left, JoyButton.DpadRight => Vector2.Right, _ => null,
            };
        if (e is InputEventAction)
        {
            if (e.IsActionPressed("ui_up")) return Vector2.Up;
            if (e.IsActionPressed("ui_down")) return Vector2.Down;
            if (e.IsActionPressed("ui_left")) return Vector2.Left;
            if (e.IsActionPressed("ui_right")) return Vector2.Right;
        }
        return null;
    }

    /// <summary>Enter, or the pad's A (Space and E stay the body's: jump, use).</summary>
    private static bool IsSelect(InputEvent e) =>
        e is InputEventKey { PhysicalKeycode: Key.Enter or Key.KpEnter }
        || e is InputEventJoypadButton { ButtonIndex: JoyButton.A }
        || e is InputEventAction && e.IsActionPressed("ui_accept");

    /// <summary>Esc, B, the menu key; Backspace and the mouse's fourth button when not typing: one step back.</summary>
    private static bool IsBack(InputEvent e, bool typing) =>
        e is InputEventKey { PhysicalKeycode: Key.Escape } || e is InputEventJoypadButton { ButtonIndex: JoyButton.B }
        || e.IsActionPressed("ui_cancel") || e.IsActionPressed(PlayerInput.Menu)
        || !typing && (e is InputEventKey { PhysicalKeycode: Key.Backspace } || e is InputEventMouseButton { ButtonIndex: MouseButton.Xbutton1 });

    /// <summary>The Map app's own keys (#1826): zoom (= - and the shoulders), centre on you (Home), the places drawer (the pad's X).</summary>
    private static bool IsMapKey(InputEvent e) =>
        e.IsActionPressed(PlayerInput.MapZoomIn) || e.IsActionPressed(PlayerInput.MapZoomOut)
        || e is InputEventKey { PhysicalKeycode: Key.Home } || e is InputEventJoypadButton { ButtonIndex: JoyButton.X };

    private static bool IsDigit(InputEvent e) => e is InputEventKey { PhysicalKeycode: >= Key.Key1 and <= Key.Key9 };

    /// <summary>
    /// The events the phone takes for itself (#1825); everything else, WASD, Shift, Space, the sticks and the
    /// mouse's look, goes on to the body.
    /// </summary>
    private bool Wanted(InputEvent e, bool typing)
    {
        if (e.IsActionPressed(PlayerInput.Phone)) return !typing;
        if (Direction(e) != null || IsSelect(e) || IsBack(e, typing)) return true;
        if (_stage != Stage.Open) return IsDigit(e);
        if (e is InputEventKey { PhysicalKeycode: Key.Slash }) return !typing;
        if (_mapShown && !typing && IsMapKey(e)) return true;
        if (_holoShown && !typing && IsHoloKey(e)) return true;
        if (_screens.Shown == PhoneScreens.Page.Map && !typing && e.IsActionPressed(PlayerInput.MapHologram)) return true;
        return e is InputEventJoypadButton { ButtonIndex: JoyButton.LeftShoulder or JoyButton.RightShoulder }
               && _screens.Shown is PhoneScreens.Page.Photos or PhoneScreens.Page.Photo;
    }

    /// <summary>A trip has the phone's keys, the pad's and the mouse (#2400): Back cancels it until the black, the rest does nothing. Touch keeps its Cancel button until the lens leaves.</summary>
    private void TripInput(InputEvent e)
    {
        if (IsBack(e, false) && e.IsPressed() && !e.IsEcho() && _trip == Trip.In) CancelTravel();
        if (e is InputEventMouse || Wanted(e, false) || IsDigit(e)) GetViewport().SetInputAsHandled();
    }

    public override void _Input(InputEvent e)
    {
        if (TripRunning && !(Platform.IsTouch && _trip == Trip.In && _tripSeconds == 0))
        {
            TripInput(e);
            return;
        }
        if (_stage == Stage.Pocket)
        {
            if (e.IsActionPressed(PlayerInput.Phone) && !e.IsEcho() && !UiFocus.TextEntryActive && !Ui.SidePicker.AnyOpen && !_blocked())
            {
                if (TakeOut()) GetViewport().SetInputAsHandled();
                // Up in a cab is the excavator's boom: only a body on foot hears why not
                else if (_player() is { Ride: RideKind.OnFoot } && !CanUse(out var why) && why != "Not now") InviteToasts.Instance?.Flash($"Phone: {why}");
            }
            return;
        }
        if (_blocked() || WheelUp) return;   // a page over the phone (Activities menu) takes its own keys, the emote wheel and the quick menu too
        if (Ui.SidePicker.AnyOpen && _stage is Stage.Folded or Stage.Drawing) return;   // a list open in the world (#2342) is stepped with the same arrows and D-pad as a folded phone (#1825)
        if (XR.XrSession.Active)
        {
            VrButtons(e);
            return;
        }

        if (_stage is Stage.Open && _screens.Shown == PhoneScreens.Page.Camera)
        {
            CameraInput(e);
            return;
        }
        // folded, the mouse is the body's and looks as with no phone; only its fourth button puts the phone away (#1825)
        if (e is InputEventMouse && !Platform.IsTouch && _stage is Stage.Folded or Stage.Drawing or Stage.Closing or Stage.Stowing)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Xbutton1, Pressed: true } && _stage is Stage.Folded or Stage.Drawing)
            {
                PutAway();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (_holoShown && _stage == Stage.Open && Platform.IsTouch && HoloTouch(e)) return;
        if (e is InputEventMouse holoMouse && _holoShown && !Platform.IsTouch)
        {
            HoloMouse(holoMouse);
            return;
        }
        if (e is InputEventMouse mapMouse && _mapShown)
        {
            MapMouse(mapMouse);
            return;
        }
        if (e is InputEventMouse mouse)
        {
            // the right button held: the mouse is captured and its motion is the body's look, not the phone's
            if (_lookHeld && mouse is InputEventMouseMotion) return;
            Mouse(mouse);
            GetViewport().SetInputAsHandled();
            return;
        }
        // touch keeps the body still: every key is the phone's (its on-screen controls are hidden)
        if (Platform.IsTouch)
        {
            GetViewport().SetInputAsHandled();
            if (_stage is Stage.Opening or Stage.Closing or Stage.Stowing or Stage.Drawing && !e.IsActionPressed(PlayerInput.Phone)) return;
            if (_stage is Stage.Open) OpenKey(e); else FoldedKey(e);
            return;
        }
        bool typing = Typing;
        if (typing && _map.Typing && e is InputEventKey && !IsBack(e, typing))
        {
            // the map's search box has the keys: the body stands, the letters go to the box; Up and Down walk the rows below it
            UiFocus.Set(this, true);
            if (e.IsPressed() && Direction(e) is { Y: not 0f } way)
            {
                GetViewport().SetInputAsHandled();
                _map.MoveFocus(way.Y < 0f ? -1 : 1);
            }
            return;
        }
        if (typing && e is InputEventKey && !IsBack(e, typing))
        {
            // a text box has the keys: letters type, the body stands (UiFocus), nothing reaches the world
            UiFocus.Set(this, true);
            GetViewport().SetInputAsHandled();
            _screens.Inner.PushInput(e, true);
            return;
        }
        if (!Wanted(e, typing)) return;
        GetViewport().SetInputAsHandled();
        // the phone key is a toggle from anywhere: the third press, open or opening, puts it away
        if (e.IsActionPressed(PlayerInput.Phone) && !e.IsEcho() && _travelSince < 0 && _stage is Stage.Open or Stage.Opening) { PutAway(); return; }
        if (_stage is Stage.Opening or Stage.Closing or Stage.Stowing or Stage.Drawing && !e.IsActionPressed(PlayerInput.Phone)) return;
        if (_stage is Stage.Open) OpenKey(e);
        else FoldedKey(e);
    }

    /// <summary>
    /// The mouse with the big map over the view (#1826): the pointer works the map directly (a screen-space layer), so only
    /// the right button (hold to look, as on every app) and the fourth button (back) are the phone's; the captured motion
    /// while the right button is held goes on to the body.
    /// </summary>
    private void MapMouse(InputEventMouse m)
    {
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.Right } rmb)
        {
            if (rmb.Pressed) StartLook();
            else EndLook();
            GetViewport().SetInputAsHandled();
        }
        else if (m is InputEventMouseButton { ButtonIndex: MouseButton.Xbutton1, Pressed: true })
        {
            if (_stage == Stage.Open) Back();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>Folded (or coming out): Up opens it on the last app, Down puts away, Left Right pick, Enter runs; the finger swipes along.</summary>
    private void FoldedKey(InputEvent e)
    {
        if (!e.IsPressed() || e.IsEcho()) return;
        if (e.IsActionPressed(PlayerInput.Phone)) { OpenLast(); return; }
        // a ringing call has Enter / A and Esc / B; the tiles keep their places
        if (_callId >= 0 && IsBack(e, false)) { Answer(_callId, false); return; }
        if (_callId >= 0 && IsSelect(e)) { Answer(_callId, true); return; }
        if (IsBack(e, false)) { PutAway(); return; }
        if (IsDigit(e) && ((InputEventKey)e).PhysicalKeycode - Key.Key1 < _quicks.Count)
        {
            _keysLead = true;
            _quick = (int)(((InputEventKey)e).PhysicalKeycode - Key.Key1);
            RunQuick();
            return;
        }
        if (Direction(e) is { } dir)
        {
            if (dir == Vector2.Up) OpenLast();
            else if (dir == Vector2.Down) PutAway();
            else
            {
                _keysLead = true;
                Pick(dir.X < 0 ? -1 : 1);
            }
            return;
        }
        if (IsSelect(e))
        {
            _keysLead = true;
            RunQuick();
        }
    }

    /// <summary>Open: the arrows and the D-pad move on the screen, Enter / A presses, Esc / Backspace / B / the mouse's fourth button go back; WASD walk.</summary>
    private void OpenKey(InputEvent e)
    {
        bool typing = Typing;
        if (e.IsPressed() && !e.IsEcho() && IsBack(e, typing))
        {
            Back();
            return;
        }
        if (!typing && e.IsPressed() && !e.IsEcho() && _screens.Shown == PhoneScreens.Page.Map && e is InputEventKey { PhysicalKeycode: Key.Slash })
        {
            FocusSearch();
            return;
        }
        if (_holoShown && !typing && HoloKey(e)) return;
        if (!typing && _screens.Shown == PhoneScreens.Page.Map && e.IsActionPressed(PlayerInput.MapHologram) && !e.IsEcho()) { ToggleHologram(); return; }
        if (_mapShown && !typing && MapKey(e)) return;
        // LB / RB: page the Photos grid, previous / next in the viewer (the pad's page keys, #1253)
        if (!typing && e is InputEventJoypadButton { ButtonIndex: JoyButton.LeftShoulder or JoyButton.RightShoulder, Pressed: true } bumper
            && _screens.Shown is PhoneScreens.Page.Photos or PhoneScreens.Page.Photo)
        {
            int way = bumper.ButtonIndex == JoyButton.RightShoulder ? 1 : -1;
            if (_screens.Shown == PhoneScreens.Page.Photos) _screens.PageGrid(way);
            else StepPhoto(way);
            return;
        }
        // Left and Right are previous and next photo in the viewer; Up and Down reach its two buttons
        if (!typing && _screens.Shown == PhoneScreens.Page.Photo && e.IsPressed() && Direction(e) is { } side && side.Y == 0f)
        {
            if (!e.IsEcho()) StepPhoto(side.X < 0f ? -1 : 1);
            return;
        }
        // then and now (#2639): Left and Right move the line, Enter / A shows one whole, then the other
        if (_screens.Shown == PhoneScreens.Page.Pair && (Direction(e) != null || IsSelect(e)))
        {
            if (!e.IsPressed()) return;
            if (Direction(e) is { } move) _screens.MovePair(move.X * (e is InputEventKey ? 0.05f : 0.1f));
            else if (!e.IsEcho()) _screens.FlipPair();
            return;
        }
        if (!typing && Direction(e) is { } dir)
        {
            if (!e.IsPressed()) return;
            _keysLead = true;
            Push(dir == Vector2.Up ? "ui_up" : dir == Vector2.Down ? "ui_down" : dir == Vector2.Left ? "ui_left" : "ui_right");
            return;
        }
        if (!typing && IsSelect(e))
        {
            if (!e.IsPressed() || e.IsEcho()) return;
            _keysLead = true;
            Tap();
            Push("ui_accept");
            return;
        }
        _screens.Inner.PushInput(e, true);
    }

    /// <summary>
    /// The keys on the big map (#1826). The arrows and the D-pad pan it (polled each frame, <see cref="MapPanDirection"/>) or, with the
    /// drawer open, walk its rows; = - and the shoulders zoom, Home centres on you, the pad's X opens the drawer; Enter / A presses the
    /// focused row, else Travel on the card, else selects what is at the centre cross. True when the event was the map's.
    /// </summary>
    private bool MapKey(InputEvent e)
    {
        if (Direction(e) is { } dir)
        {
            if (e.IsPressed() && !e.IsEcho() && _map.DrawerOpen && dir.Y != 0f) _map.MoveFocus(dir.Y < 0f ? -1 : 1);
            return true;
        }
        if (!e.IsPressed() || e.IsEcho()) return IsSelect(e) || IsMapKey(e);
        if (e.IsActionPressed(PlayerInput.MapZoomIn)) { _map.Zoom(+1); return true; }
        if (e.IsActionPressed(PlayerInput.MapZoomOut)) { _map.Zoom(-1); return true; }
        if (e is InputEventKey { PhysicalKeycode: Key.Home }) { _map.Recentre(); Play(PhoneSounds.Tap); return true; }
        if (e is InputEventJoypadButton { ButtonIndex: JoyButton.X })
        {
            _map.ToggleDrawer(typing: false);
            Play(PhoneSounds.Tap);
            return true;
        }
        if (IsSelect(e))
        {
            _map.Accept();
            Play(PhoneSounds.Tap);
            return true;
        }
        return false;
    }

    /// <summary>
    /// VR's buttons on the phone (#920): X (the pad's X, the holding hand's lower face button) opens and
    /// folds it, B goes back, then folds, then puts it away. Everything else is the body's: the stick walks.
    /// </summary>
    private void VrButtons(InputEvent e)
    {
        if (e is not InputEventJoypadButton { Pressed: true } b) return;
        if (b.ButtonIndex == JoyButton.X)
        {
            if (_stage is Stage.Open or Stage.Opening) Fold();
            else Open();
            GetViewport().SetInputAsHandled();
        }
        else if (b.ButtonIndex == JoyButton.B)
        {
            if (_stage is Stage.Open) Back();
            else PutAway();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>
    /// A sideways swipe of <paramref name="side"/> (1 right, -1 left) from a mouse, a finger or the VR fingertip:
    /// on the cover it picks, in the photo viewer it pages (left: next), on any other page a swipe right goes back.
    /// </summary>
    private void Swiped(int side, bool inner)
    {
        if (side == 0) return;
        if (_stage == Stage.Folded) Pick(-side);
        else if (inner && _screens.Shown == PhoneScreens.Page.Photo) StepPhoto(-side);
        else if (inner && side > 0) Back();
    }

    private bool _vrDown, _vrDrag, _vrCover;
    private float? _vrHinge;

    /// <summary>
    /// VR, phase 2: the free hand holds the front half at <paramref name="fold"/> (0 shut, 1 flat; null:
    /// let go). Held, the phone opens or folds with the hand; let go between, it settles to the nearer.
    /// </summary>
    public void VrHinge(float? fold)
    {
        if (fold is { } f && CanSwing)
        {
            if (_vrHinge == null) GD.Print("[phone] hinge in the hand");
            _vrHinge = f;
            if (f > 0.5f)
            {
                if (_stage != Stage.Open || f < 1f) _stage = Stage.Opening;
            }
            else if (_stage != Stage.Folded || f > 0.05f) _stage = Stage.Closing;
            return;
        }
        if (_vrHinge is not { } last) return;
        _vrHinge = null;
        GD.Print($"[phone] hinge let go at {last:F2}");
        if (last > 0.5f)
        {
            if (_stage != Stage.Open) _stage = Stage.Opening;
        }
        else
        {
            if (_screens.Shown == PhoneScreens.Page.Camera) _screens.ShowPage(PhoneScreens.Page.Home);
            if (_stage != Stage.Folded) _stage = Stage.Closing;
        }
        Play(PhoneSounds.Hinge);
    }

    /// <summary>VR, phase 2: the holding hand's trigger, the camera app's shutter (as a phone's volume key).</summary>
    public void VrShutter()
    {
        if (CameraApp) _ = TakePhoto();
    }

    /// <summary>VR, phase 2: the phone's back turned to the face (or away again) in the camera app.</summary>
    public void VrSelfie(bool on)
    {
        if (on != _selfie && CameraApp) SetSelfie(on);
    }
    private Vector2 _vrFrom, _vrLast;

    /// <summary>
    /// The real fingertip on the glass (#920, from <c>XR.XrPhone</c>): <paramref name="uv"/> where it is
    /// over a screen (null off it), <paramref name="down"/> while it touches. A touch and lift in place
    /// is a click there (on the cover, it runs the quick action); a slide is a drag: up and down
    /// scroll the list it started on, a sideways swipe picks on the cover and goes back on the inner
    /// screen. Hovering moves the pointer over the inner screen and shows the ring.
    /// </summary>
    public void VrPointer(Vector2? uv, bool cover, bool down)
    {
        _screens.ShowRing(_stage == Stage.Pocket ? null : uv, cover, down);
        if (uv is not { } at)
        {
            _vrDown = false;
            return;
        }
        if (down && !_vrDown)
        {
            _vrDown = true;
            _vrDrag = false;
            _vrFrom = _vrLast = at;
            _vrCover = cover;
            _vrPairDrag = !cover && _stage == Stage.Open && _screens.DragPair(ToPixels(at), press: true);
            return;
        }
        if (down)
        {
            if (_vrPairDrag)
            {
                _screens.DragPair(ToPixels(at), press: false);
                return;
            }
            // past about 8 mm across the glass, a slide
            if (!_vrDrag && (at - _vrFrom).Length() > 0.05f) _vrDrag = true;
            if (_vrDrag && !cover && _stage == Stage.Open && _screens.ScrollAt(ToPixels(_vrFrom)) is { } list)
                list.ScrollVertical -= Mathf.RoundToInt((at.Y - _vrLast.Y) * _screens.Inner.Size.Y / _screens.InnerScale);
            _vrLast = at;
            return;
        }
        if (_vrDown)
        {
            _vrDown = false;
            if (_vrPairDrag) return;
            var moved = at - _vrFrom;
            if (_vrDrag)
            {
                if (Mathf.Abs(moved.X) > Mathf.Abs(moved.Y) * 1.5f && Mathf.Abs(moved.X) > 0.15f) Swiped(moved.X > 0 ? 1 : -1, !_vrCover);
                return;
            }
            if (_vrCover && _stage == Stage.Folded) CoverTap(_vrFrom);
            else if (!_vrCover && _stage == Stage.Open && _vrFrom.X is >= 0f and <= 1f && _vrFrom.Y is >= 0f and <= 1f)
            {
                foreach (bool press in new[] { true, false })
                    PushMouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = press }, _vrFrom);
                Play(PhoneSounds.Tap);
            }
            return;
        }
        // hovering: the inner screen's buttons light under the finger
        if (!cover && _stage == Stage.Open && at.X is >= 0f and <= 1f && at.Y is >= 0f and <= 1f)
            PushMouse(new InputEventMouseMotion(), at);
    }

    /// <summary>A ui action pressed and released into the inner screen.</summary>
    private void Push(string action)
    {
        foreach (bool down in new[] { true, false })
            _screens.Inner.PushInput(new InputEventAction { Action = action, Pressed = down }, true);
        Play(PhoneSounds.Tap);
    }

    /// <summary>
    /// The mouse on the phone: the cursor's point on the screen moves the finger; a press and release
    /// in place is a click; a drag is a swipe (a list scrolls with it; a swipe right goes back; on the
    /// cover, left and right pick). The wheel scrolls.
    /// </summary>
    private void Mouse(InputEventMouse m)
    {
        var p = _player();
        if (p == null) return;
        // the right button held turns the view (#1825): the mouse is captured, the cursor comes back where it was on release
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.Right } rmb)
        {
            if (rmb.Pressed) StartLook();
            else EndLook();
            return;
        }
        if (_lookHeld) return;   // captured: the pointer is not on the glass
        _cursorUv = p.PhoneScreenPoint(m.Position, out _cursorOnCover);
        _keysLead = false;
        bool inner = _stage == Stage.Open && !_cursorOnCover;
        // a finger (touch, or the mouse Godot emulates from one) counts in millimetres: 2 mm slop, a 10 mm swipe;
        // a mouse in fractions of the window's height, so a small window is not harder to click
        bool finger = Platform.IsTouch || m.Device == InputEvent.DeviceIdEmulation;
        float height = GetViewport().GetVisibleRect().Size.Y;
        float slop = finger ? TouchLayout.TapSlopMm * _pxPerMm : height * 0.02f;
        float swipe = finger ? TouchLayout.BackSwipeMm * _pxPerMm : height * 0.057f;

        // the mouse's fourth button is Back
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.Xbutton1, Pressed: true })
        {
            if (_stage == Stage.Open) Back();
            else if (_stage == Stage.Folded) PutAway();
            return;
        }

        if (m is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            if (inner && _cursorUv is { } wu) PushMouse(wheel, wu);
            else if (wheel.Pressed && _stage == Stage.Folded) Pick(wheel.ButtonIndex == MouseButton.WheelUp ? -1 : 1);
            return;
        }
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            if (b.Pressed)
            {
                _pressed = true;
                _dragging = false;
                _pressAt = _lastAt = m.Position;
                _pressUv = _cursorUv;
                _pressFinger = finger;
                _pairDrag = inner && _pressUv is { } on && _screens.DragPair(ToPixels(on), press: true);
                return;
            }
            if (!_pressed) return;
            _pressed = false;
            if (_pairDrag)
            {
                _pairDrag = false;
                return;
            }
            var moved = m.Position - _pressAt;
            if (_dragging)
            {
                // a sideways swipe: on the cover it picks, in the photo viewer it pages, elsewhere a swipe right goes back;
                // folded, a swipe down puts the phone away
                if (TouchLayout.SideSwipe(moved, swipe) is var side and not 0) Swiped(side, inner);
                else if (_stage == Stage.Folded && TouchLayout.DownSwipe(moved, swipe) > 0) PutAway();
                _dragging = false;
                return;
            }
            // a click: where it was pressed; a finger tapping beside the folded phone puts it away
            if (_pressUv is not { } at || at.X is < 0f or > 1f || at.Y is < 0f or > 1f)
            {
                if (_pressFinger && _stage == Stage.Folded) PutAway();
                return;
            }
            if (_stage == Stage.Folded) { CoverTap(at); return; }
            if (_stage == Stage.Open && !_cursorOnCover)
            {
                var down = (InputEventMouseButton)b.Duplicate();
                down.Pressed = true;
                PushMouse(down, at);
                PushMouse(b, at);
            }
            return;
        }
        if (m is InputEventMouseMotion)
        {
            if (_pressed && _pairDrag)
            {
                if (inner && _cursorUv is { } to) _screens.DragPair(ToPixels(to), press: false);
                return;
            }
            if (_pressed && !_dragging && TouchLayout.Beyond(m.Position - _pressAt, slop)) _dragging = true;
            // a list follows the finger up and down
            if (_dragging && inner && _pressUv is { } from && _screens.ScrollAt(ToPixels(from)) is { } list)
            {
                float dy = (m.Position.Y - _lastAt.Y) * ScreenPixelsPerWindowPixel(p);
                list.ScrollVertical -= Mathf.RoundToInt(dy);
            }
            _lastAt = m.Position;
            if (inner && _cursorUv is { } mu && !_dragging) PushMouse(m, mu);
        }
    }

    private Vector2 ToPixels(Vector2 uv) => uv * (Vector2)_screens.Inner.Size;

    /// <summary>How many of the inner screen's pixels one window pixel spans where the phone is in view.</summary>
    private float ScreenPixelsPerWindowPixel(FootPlayer p)
    {
        var size = GetViewport().GetVisibleRect().Size;
        var a = p.PhoneScreenPoint(size * 0.5f, out _);
        var b = p.PhoneScreenPoint(size * 0.5f + new Vector2(0f, 10f), out _);
        if (a is not { } ua || b is not { } ub) return 1f;
        return Mathf.Abs(ub.Y - ua.Y) * _screens.Inner.Size.Y / 10f;
    }

    /// <summary>A mouse event into the inner screen at <paramref name="uv"/>.</summary>
    private void PushMouse(InputEventMouse m, Vector2 uv)
    {
        var copy = (InputEventMouse)m.Duplicate();
        copy.Position = ToPixels(uv);
        copy.GlobalPosition = copy.Position;
        _screens.Inner.PushInput(copy, true);
    }

    /// <summary>
    /// The camera app's keys and aim: the body stands (the phone holds the keys), so the mouse turns the
    /// view here, at the game's own look rate, slower with the zoom.
    /// </summary>
    private void CameraInput(InputEvent e)
    {
        // the emote wheel and the quick menu open over the camera with their own keys (#2342), which do nothing in it
        if (e.IsAction(PlayerInput.EmoteWheel) || e.IsAction(PlayerInput.QuickMenu)) return;
        GetViewport().SetInputAsHandled();
        if (e is InputEventMouseMotion motion)
        {
            // the captured mouse, or the touch overlay's look drag (never the mouse Godot emulates from a finger)
            if (PlayerInput.IsLookMotion(motion) && _player() is { } p)
            {
                float rate = 0.0022f / _screens.Zoom;
                p.LookYaw -= motion.Relative.X * rate;
                p.LookPitch -= motion.Relative.Y * rate;
            }
            return;
        }
        // a finger on the glass presses the buttons there (chips, shutter, Selfie, Back); a tap on the picture does not shoot (#1253)
        if (e is InputEventMouseButton touch && (Platform.IsTouch || touch.Device == InputEvent.DeviceIdEmulation))
        {
            if (touch.ButtonIndex == MouseButton.Left && touch.Pressed) CameraTouch(touch.Position);
            return;
        }
        if (!e.IsPressed() || e.IsEcho()) return;
        if (e.IsActionPressed("ui_cancel") || e.IsActionPressed(PlayerInput.Menu) || e is InputEventKey { PhysicalKeycode: Key.Escape }) Back();
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Xbutton1 }) Back();
        else if (e is InputEventKey { PhysicalKeycode: Key.F or Key.Tab }
                 || e is InputEventJoypadButton { ButtonIndex: JoyButton.Y }) SetSelfie(!_selfie);
        // WASD, Space and the pad's A walk and jump the body (#1149, read held by it): not the phone's
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } || e is InputEventKey { PhysicalKeycode: Key.Enter or Key.KpEnter }
                 || e.IsActionPressed(PlayerInput.TriggerRight)) _ = TakePhoto();
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp } || e is InputEventJoypadButton { ButtonIndex: JoyButton.RightShoulder }
                 || e is InputEventKey { PhysicalKeycode: Key.Up }) Zoom(1);
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.WheelDown } || e is InputEventJoypadButton { ButtonIndex: JoyButton.LeftShoulder }
                 || e is InputEventKey { PhysicalKeycode: Key.Down }) Zoom(-1);
    }

    /// <summary>A finger down at <paramref name="at"/> (canvas pixels) in the camera app: its buttons on the glass; turned round, the cover is the shutter.</summary>
    private void CameraTouch(Vector2 at)
    {
        if (_player() is not { } p || p.PhoneScreenPoint(at, out bool cover) is not { } uv) return;
        if (_selfie) { if (cover && uv.X is >= 0f and <= 1f && uv.Y is >= 0f and <= 1f) _ = TakePhoto(); return; }
        if (!cover) CameraTap(uv);
    }

    /// <summary>A press and release at <paramref name="uv"/> on the inner screen while the camera app is up (0..1; what is not a button there does nothing).</summary>
    internal void CameraTap(Vector2 uv)
    {
        if (uv.X is < 0f or > 1f || uv.Y is < 0f or > 1f) return;
        foreach (bool down in new[] { true, false })
            PushMouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down }, uv);
    }

    private void StepPhoto(int way)
    {
        if (_screens.StepPhoto(way)) Play(PhoneSounds.Tap);
    }

    private void Zoom(int step)
    {
        _screens.StepZoom(step);
        Play(PhoneSounds.Tap);
    }

    private void Pick(int step)
    {
        if (_quicks.Count == 0) return;
        _quick = (_quick + step + _quicks.Count) % _quicks.Count;
        if (_keysLead) Tap();
        Play(PhoneSounds.Tap);
    }

    /// <summary>A tap on the cover at <paramref name="uv"/>: the call banner's left half answers, its right half declines; elsewhere, the selected tile.</summary>
    private void CoverTap(Vector2 uv)
    {
        if (_callId >= 0 && _screens.CoverBannerUv() is { Size.X: > 0f } banner && banner.HasPoint(uv))
        {
            Answer(_callId, uv.X < banner.GetCenter().X);
            return;
        }
        RunQuick();
    }

    /// <summary>Puts the cover's selection on the tile named <paramref name="label"/> (for the checks).</summary>
    internal void SelectQuick(string label)
    {
        int i = _quicks.FindIndex(q => q.Label == label);
        if (i >= 0) _quick = i;
    }

    private void RunQuick()
    {
        if (_quick < 0 || _quick >= _quickActions.Count) return;
        GD.Print($"[phone] quick {_quicks[_quick].Label}");
        Tap();
        Play(PhoneSounds.Tap);
        _quickActions[_quick]();
    }

    // ------------------------------------------------------------------ bits

    private void Play(AudioStreamWav stream)
    {
        _sound.Stream = stream;
        _sound.PitchScale = 1f + ((float)_rng.NextDouble() - 0.5f) * 0.04f;
        _sound.Play();
    }

    private static string ClockText()
    {
        // the hour where the player stands (#2216: Toronto time in London)
        double h = World.WorldClock.LocalHour;
        int minutes = (int)(h * 60) % (24 * 60);
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    private static string DateText() => DateTime.Now.ToString("dddd d MMMM", System.Globalization.CultureInfo.InvariantCulture);
}
