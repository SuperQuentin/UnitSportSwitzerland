using Godot;
using UnitSport.Audio;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// What the item in hand <i>does</i>: the local player's inventory made to act on the world.
///
/// <para>
/// Owned by <see cref="ClientWorld"/>, not by the player node, for the same reason the ride
/// picker is: in multiplayer the player is spawned by the server and replaced on a reconnect,
/// while the inventory has to outlive that. The player is resolved every frame through
/// <see cref="ActivePlayer"/>, and everything this pushes onto it (FOV, look scale, the held item
/// id) is re-asserted each frame, so a fresh player node simply picks it up.
/// </para>
///
/// <para>
/// Items only work on foot. Mounted, the shoulder buttons are the trick and boost buttons and
/// the mouse buttons mean nothing to a bicycle; the hotbar is still shown, dimmed, so it is
/// obvious the items are there and why they do nothing.
/// </para>
/// </summary>
public partial class ItemController : Node
{
    internal const float PlaceReach = 6f;

    private readonly Inventory _inventory;
    private readonly WorldOrigin _origin;
    private InventoryUi _ui = null!;
    private SmartBinocularsHud _smart = null!;
    public SmartBinocularsHud SmartHud => _smart;
    private FlagGhost _flagGhost = null!;
    private ThrowAim _throw = null!;

    /// <summary>The live controller (the local player's), for the E key's pick-up; null when none.</summary>
    public static ItemController? Instance { get; private set; }

    /// <summary>The throw in progress, for probes and the prompt bar.</summary>
    public ThrowAim Throw => _throw;

    /// <summary>The fishing rod's cast, bite and fight (#493), for the hints and the probes.</summary>
    public Fishing.FishingRod Rod => _fishing;
    private Fishing.FishingRod _fishing = null!;
    private AudioStreamPlayer _sfx = null!;
    private bool _capturing;
    private bool _forceAim;
    private bool _wasKnockedOut;

    // a use that plays an animation first (eat, drink, put on a hat): the effect lands at the peak
    private bool _useBusy, _usePeaked;
    private ItemId _useItem;
    private static readonly Random SfxRng = new();

    // camera zoom: 35 mm-equivalent focal length, kept across aims; wheel / D-pad change it while aiming
    private const float FocalMin = 24f, FocalMax = 200f, ZoomStep = 1.12f;
    private float _focalMm = 35f;
    private bool _aimingPhoto;
    private bool _aimingScope;   // Aim held on a scoped item (optic / camera / gun): the wheel belongs to it

    /// <summary>
    /// The mouse wheel is the held item's this frame (hammer + Aim: the piece; Aim on a camera or scope: the focal
    /// length): the camera does not zoom with it (#1369). A flag, so the two <c>_UnhandledInput</c>s need no order.
    /// </summary>
    public static bool WheelClaimed { get; private set; }

    /// <summary>Idle seconds in hand before the item is put away (<see cref="GameSettings.AutoHolster"/>, #1369).</summary>
    public const double AutoHolsterSeconds = 8.0;
    /// <summary>A pad's D-pad right held this long holsters or draws; a tap steps the hotbar (#1369).</summary>
    public const double PadHolsterHold = 0.45;
    private double _lastActive;
    private bool _wasSprinting;
    private double _padNextAt = -1;
    private bool _padNextDone;
    private Build.TapHold _padTurn;   // D-pad up with the hammer: a tap turns the piece, a hold opens the build wheel (#2414)

    // the Polaroid: the print coming out and developing (DevelopSeconds), then the Photo item
    public const float DevelopSeconds = 3f;
    private PhotoUi _photoUi = null!;
    private string? _developing;
    private float _developT;
    private ShaderMaterial? _develop3D;
    private MeshInstance3D? _ghost;

    /// <summary>Vertical FOV in degrees of a 35 mm-equivalent focal length (35 mm is about 38 degrees).</summary>
    public static float FovFromFocal(float mm) => Mathf.RadToDeg(2f * Mathf.Atan(12f / mm));

    /// <summary>
    /// A shotgun shot left the eye along the aim (both given), the shell already spent and the
    /// blast already sent; set by the bird hunt, <c>Birds.BirdLife</c>.
    /// </summary>
    public Action<FootPlayer, Vector3, Vector3>? Fire { get; set; }

    /// <summary>Resolved per frame, never captured: the local on-foot player, or null (fly camera, replay).</summary>
    public Func<FootPlayer?>? ActivePlayer { get; set; }

    public Inventory Inventory => _inventory;

    /// <summary>A use is playing in the hand (checks wait for it to end).</summary>
    public bool UseBusy => _useBusy;

    /// <summary>A short line over the hotbar.</summary>
    public void Toast(string text) => _ui.Toast(text);
    /// <summary>A line kept up longer: something to read, not a refusal.</summary>
    public void Toast(string text, float seconds) => _ui.Toast(text, seconds);

    /// <summary>The hammer's ghost and builder (#274).</summary>
    public Build.BuildTool BuildTool => _build;
    private Build.BuildTool _build = null!;

    /// <summary>Gadgets in hand and in use: the zipline, ladder, trampoline, launch pad (#275).</summary>
    public Build.GadgetTool GadgetTool => _gadgets;
    private Build.GadgetTool _gadgets = null!;
    private TrafficTool _trafficTool = null!;
    private BalloonHint _balloonHint = null!;
    public InventoryUi Ui => _ui;

    /// <summary>Every item, for the offline player or an admin (#262).</summary>
    public CatalogueUi Catalogue => _catalogue;
    private CatalogueUi _catalogue = null!;

    /// <summary>Sends a chat command (<c>ChatManager.Send</c>): how the catalogue asks for items.</summary>
    public Action<string>? RunCommand { get; set; }
    public PhotoUi PhotoUi => _photoUi;

    /// <summary>Holds Use down as if pressed, for the throw's wind-up (<c>--dropcheck</c>).</summary>
    public bool ForceUse { get; set; }

    /// <summary>Holds Aim down as if pressed ("--aim", and the photo probes).</summary>
    public bool ForceAim { get => _forceAim; set => _forceAim = value; }

    /// <summary>The photo id being developed right now (it becomes an item when done), or null.</summary>
    public string? Developing => _developing;

    /// <summary>Raised when a developed print goes into the pack (or would not fit): the photo id.</summary>
    public event Action<string>? Printed;

    public ItemController(Inventory inventory, WorldOrigin origin)
    {
        _inventory = inventory;
        _origin = origin;
    }

    public ItemController() : this(new Inventory(), WorldOrigin.SwissDefault()) { }

    public override void _Ready()
    {
        Name = "Items";
        _sfx = new AudioStreamPlayer { Name = "Sfx", VolumeDb = -8f, Bus = SfxBus.Name };
        AddChild(_sfx);
        _ui = new InventoryUi(this) { Name = "InventoryUi" };
        AddChild(_ui);
        _lastActive = GameClock.Now;
        _inventory.HandChanged += () => _lastActive = GameClock.Now;
        _photoUi = new PhotoUi(this) { Name = "PhotoUi" };
        AddChild(_photoUi);
        _catalogue = new CatalogueUi(this) { Name = "CatalogueUi" };
        AddChild(_catalogue);
        _smart = new SmartBinocularsHud();
        AddChild(_smart);
        _flagGhost = new FlagGhost { Name = "FlagGhost" };
        AddChild(_flagGhost);
        _throw = new ThrowAim { Name = "ThrowAim" };
        AddChild(_throw);
        _fishing = new Fishing.FishingRod(this, _inventory, _origin);
        AddChild(_fishing);
        _build = new Build.BuildTool(this) { Name = "BuildTool" };
        AddChild(_build);
        _gadgets = new Build.GadgetTool(this) { Name = "GadgetTool" };
        AddChild(_gadgets);
        _balloonHint = new BalloonHint { Name = "BalloonHint" };
        AddChild(_balloonHint);
        _trafficTool = new TrafficTool(_origin) { Name = "TrafficTool" };
        AddChild(_trafficTool);
        Instance = this;
        DroppedItems.Refused += OnDropRefused;

        _inventory.Changed += () => _ui.Refresh();

        // a throw the server turned down (too many radios, say): the radio goes back in the pack
        RadioManager.Refused += OnRadioRefused;

        // "--hold <item>" puts that item in the hand, for screenshotting the viewmodel
        var args = OS.GetCmdlineUserArgs();
        _forceAim = Array.IndexOf(args, "--aim") >= 0;   // and "--aim" holds Aim down
        int gi = Array.IndexOf(args, "--give");   // "--give <item>": a dev flag, puts one in hotbar slot 1 (for screenshots)
        if (gi >= 0 && gi + 1 < args.Length && Enum.TryParse<ItemId>(args[gi + 1], true, out var give) && !_inventory.Contains(give))
            _inventory.Put(0, new ItemStack(give, 1));   // hotbar slot 1, so --hold finds it
        int at = Array.IndexOf(args, "--hold");
        if (at >= 0 && at + 1 < args.Length && Enum.TryParse<ItemId>(args[at + 1], true, out var hold))
            for (int i = 0; i < Inventory.HotbarSize; i++)
                if (_inventory[i].Id == hold) _inventory.Select(i);
        int zi = Array.IndexOf(args, "--zoom");   // "--zoom <mm>" starts the camera at that focal length
        if (zi >= 0 && zi + 1 < args.Length
            && float.TryParse(args[zi + 1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var zmm))
            _focalMm = Mathf.Clamp(zmm, FocalMin, FocalMax);
    }

    private void OnRadioRefused(string text)
    {
        _ui.Toast(text);
        if (text.Contains("throw", StringComparison.OrdinalIgnoreCase)) Give(new ItemStack(ItemId.Radio, 1));
    }

    private void OnDropRefused(string text, ItemStack back)
    {
        _ui.Toast(text);
        if (!back.IsEmpty) _inventory.Add(back);
    }

    public override void _ExitTree()
    {
        RadioManager.Refused -= OnRadioRefused;
        DroppedItems.Refused -= OnDropRefused;
        if (Instance == this) Instance = null;
        Highlight.Point(null);
    }

    /// <summary>The player if items can be used right now: on foot (not in a passenger seat, not swimming), on screen, not in a menu.</summary>
    public FootPlayer? UsablePlayer
    {
        get
        {
            var p = CurrentPlayer();
            // downed (#475): no items until a team-mate picks you up; in a fist fight (#495) the hands are fists
            // the phone out (#889): both hands are on it
            return p is { IsViewing: true, RidingAlong: false, IsSwimming: false, IsClimbing: false, Downed: false, InDuel: false, GameBusy: false, PhoneState: 0, LiftSeated: false } && p.Ride == RideKind.OnFoot ? p : null;
        }
    }

    /// <summary>
    /// The resolver's answer, else whichever player owns the camera on screen — only the local
    /// player ever has one, and that also covers bodies made outside <see cref="ClientWorld"/>
    /// (the probes).
    /// </summary>
    private FootPlayer? CurrentPlayer() =>
        ActivePlayer?.Invoke() ?? GetViewport().GetCamera3D()?.GetParent() as FootPlayer;

    public override void _Process(double delta)
    {
        var player = CurrentPlayer();
        RadioTap.Tick((float)delta);
        _ui.PlayerPresent = player is { IsViewing: true };
        _ui.ItemsActive = UsablePlayer != null;
        UpdateDevelop((float)delta);
        if (player == null)
        {
            _build.SetTakeBack(false);   // no body, no mode (#2434)
            PutToolsAway((float)delta);
            return;
        }

        // cash you carry is lost when you go down; what you claimed to the account is not
        if (player.KnockedOut && !_wasKnockedOut && _inventory.Cash > 0 && !_inventory.InMatch)
        {
            int lost = _inventory.Cash;
            _inventory.TakeCash(lost);
            _ui.Toast($"You dropped {lost} CHF you had not banked.");
        }
        _wasKnockedOut = player.KnockedOut;

        // at a held lane of a shooting range (#2407) the gun in hand is the lane's, not the inventory's
        if (ShootingRange.RangeSession.Present(player, player.GetNodeOrNull<HeldItemVisual>("HeldItem"), _ui))
        {
            PutToolsAway((float)delta);
            _aimingPhoto = _aimingScope = WheelClaimed = false;
            return;
        }

        player.HeldItemId = player.PhoneState != 0 ? 0 : (int)_inventory.HeldId;
        // under the box only while it is what one holds (#3294): another slot, holstered, dropped or the phone takes it off
        if (player.Boxed && (_inventory.HeldId != ItemId.CardboardBox || _inventory.Holstered || player.PhoneState != 0)) player.LeaveBox();
        // a radio plays in the hand too, and on the back once put away: everyone near hears what
        // the stack's data says (#168, #261); one not in the hand is drawn on the back
        int radio = _inventory.RadioSlot();
        player.HeldRadio = radio >= 0 ? _inventory[radio].Data ?? "" : "";
        player.BackItemId = radio >= 0 && _inventory.HeldId != ItemId.Radio ? (int)ItemId.Radio : 0;
        var visual = player.GetNodeOrNull<HeldItemVisual>("HeldItem");
        // a gun's data is its serial number: it changes nothing about how the gun looks (#2498)
        if (visual != null) visual.HeldData = Guns.IsGun(_inventory.HeldId) ? null : _inventory.Held.Data;

        // switching item mid-animation cancels it (once the effect has landed, the item may be gone: let it finish)
        if (_useBusy && (visual == null || !visual.OneShotActive || (!_usePeaked && _inventory.HeldId != _useItem)))
        {
            if (visual?.OneShotActive == true) visual.CancelOneShot();
            _useBusy = false;
        }

        bool usable = UsablePlayer != null;
        // Aim puts a holstered item in the hand (#1369), before anything below reads what is held
        if (usable && _inventory.Holstered && !_inventory.Held.IsEmpty && !_ui.IsOpen && !UiFocus.TextEntryActive
            && (PlayerInput.Held(PlayerInput.AimItem) || _forceAim))
            DrawHeld(player);
        StepHolster(player, usable);
        StepPadTurn(usable);
        var def = ItemDefs.Get(_inventory.HeldId);
        bool aiming = usable && !UiFocus.TextEntryActive
                      && (PlayerInput.Held(PlayerInput.AimItem) || _forceAim)
                      && def?.Use is ItemUse.Optic or ItemUse.Photo or ItemUse.Shoot;

        // everything pushed onto the player is re-asserted every frame, so letting go of Aim,
        // switching item or getting on a bike all fall back to normal without a special case
        _aimingPhoto = aiming && def!.Use == ItemUse.Photo;
        _aimingScope = aiming;
        // the hammer's ghost has the wheel (#3092): plain turns it, with Aim it picks the piece; zoom stays on = and -
        WheelClaimed = _aimingPhoto || _aimingScope
                       || (_inventory.HeldId == ItemId.Hammer && (PlayerInput.Held(PlayerInput.AimItem) || (usable && !_build.TakeBack)));
        _ui.PhotoFocalMm = _focalMm;
        // binoculars breathe: a slow tiny zoom drift, and the overlay drifts with it
        float breath = (float)Time.GetTicksMsec() / 1000f;
        float breathFov = 1f + 0.012f * Mathf.Sin(breath * 1.3f);
        _ui.OpticSway = aiming && def!.Use == ItemUse.Optic
            ? new Vector2(0.0035f * Mathf.Sin(breath * 0.9f + 1f), 0.005f * Mathf.Sin(breath * 1.3f)) : Vector2.Zero;
        var weapon = Weapons.Get(_inventory.HeldId);
        // a scoped gun is held to the eye like the binoculars, and drawn as their overlay
        bool scoped = aiming && weapon is { AimFov: < 20f };
        // any other gun is shouldered over a close shoulder camera, zoomed to its aim FOV (#460);
        // first person and VR stay at the eye, down the barrel
        bool shouldered = aiming && def!.Use == ItemUse.Shoot && !scoped && !XR.XrSession.Active && !player.ChoseFirstPerson;
        player.GunAim = shouldered;
        player.FovOverride = aiming ? def!.Use switch { ItemUse.Optic => 9f * breathFov, ItemUse.Photo => FovFromFocal(_focalMm), _ => weapon?.AimFov ?? 50f } : null;
        player.ScopeView = aiming && !shouldered;
        player.ItemAction = _planting || _useBusy ? 2 : aiming ? 1 : 0;   // replicated: remote peers pose the arms from it
        player.LookScale = aiming ? def!.Use switch { ItemUse.Optic => 0.2f, ItemUse.Photo => Mathf.Clamp(FovFromFocal(_focalMm) / 76f, 0.04f, 1f), _ => scoped ? 0.15f : 0.6f } : 1f;
        // held items stay visible while aiming: they are raised to a pose. Binoculars and the
        // camera hide once at the eye (you look through them: the overlay is the view).
        bool poseSettled = visual?.PoseSettled ?? true;
        // a photo in hand with Aim held: a ghost where it would stick (the print stays low, out of the way)
        bool sticking = usable && !UiFocus.TextEntryActive && def?.Use == ItemUse.Print
                        && (PlayerInput.Held(PlayerInput.AimItem) || _forceAim);
        ShowGhost(sticking ? StickTarget(player).At : null);
        // a placeable in hand shows where it goes; an empty hand, the fire or bench it would take back
        var placeable = Placeables.ForItem(_inventory.HeldId);
        _flagGhost.Step(player, usable && !_planting && !_ui.IsOpen && (placeable != null || _inventory.Held.IsEmpty), placeable);
        // take-back mode ends when the hammer is put away, so nobody comes back to it later and removes something by surprise (#2434)
        if (_inventory.HeldId != ItemId.Hammer || _inventory.Holstered) _build.SetTakeBack(false);
        _build.Step(player, usable && !UiFocus.TextEntryActive && _inventory.HeldId == ItemId.Hammer,
            PlayerInput.Held(PlayerInput.AimItem) || _forceAim);
        _gadgets.Step(usable && !UiFocus.TextEntryActive ? player : null, _inventory.HeldId, PlayerInput.Held(PlayerInput.AimItem) || _forceAim);
        _gadgets.Tick(usable ? player : null);
        _balloonHint.Step(player, usable && !_ui.IsOpen && !UiFocus.TextEntryActive, _inventory.HeldId);
        _trafficTool.Step(player, usable && !UiFocus.TextEntryActive && _inventory.HeldId == ItemId.TrafficTool);
        if (visual != null)
        {
            visual.SetPose(_raiseFlag ? ViewPose.Raise : !aiming ? ViewPose.Rest : def!.Use switch
            {
                ItemUse.Shoot => shouldered ? ViewPose.Rest : ViewPose.Aim,
                _ => ViewPose.Eye,
            });
            if (!aiming && def?.Use == ItemUse.Readout) visual.SetPose(ViewPose.Read);   // the GPS is held up to read
            visual.ScreenText = _inventory.HeldId == ItemId.Gps && usable ? GpsScreen(player) : null;
            visual.Suppressed = (aiming && (def!.Use is (ItemUse.Optic or ItemUse.Photo) || scoped) && poseSettled);
        }

        // the viewfinder / binocular overlay appears once the item has been raised
        _ui.RifleScope = scoped;   // the picture of a rifle scope, not the binoculars' two circles
        _ui.Scope = scoped ? (poseSettled ? ItemUse.Optic : null)
            : aiming && (def!.Use == ItemUse.Shoot || poseSettled) ? def!.Use : null;
        StepThrow(player, def, usable, aiming, (float)delta);
        // the sword (#1371): the held buttons are its intent; the body's machine acts on them (PlayerSword)
        player.Sword.Intent = usable && !UiFocus.TextEntryActive && !_ui.IsOpen && _inventory.HeldId == ItemId.Sword
            ? new Combat.SwordInput { Attack = PlayerInput.Held(PlayerInput.UseItem) || ForceUse, Dodge = PlayerInput.Held(PlayerInput.SwordDodge) }
            : default;
        // the rod (#493): put away, in a menu or off foot, the line comes in
        bool fishing = usable && _inventory.HeldId == ItemId.FishingRod && !_ui.IsOpen && !UiFocus.TextEntryActive;
        _fishing.Step(fishing ? player : null, PlayerInput.Held(PlayerInput.UseItem) || ForceUse,
            PlayerInput.Held(PlayerInput.AimItem) || _forceAim, (float)delta);
        bool lineInUse = fishing && _fishing.State != UnitSport.Items.Fishing.FishingRod.Phase.Idle;
        if (lineInUse) player.ItemAction = 2;
        player.SquareToView = lineInUse;

        // the smart binoculars read out the building at hand while held (#165): no aiming
        _smart.Held = usable && _inventory.HeldId == ItemId.SmartBinoculars;
        _smart.Player = UsablePlayer;
        _smart.ScanWait = ScanWait;
        // in first person the readout is on the device's own screen; the HUD panel is for third person
        _ui.Readout = usable && _inventory.HeldId == ItemId.Gps && !player.IsFirstPerson ? GpsReadout(player) : null;
    }

    /// <summary>Nothing of the inventory is in use: no ghost, no tool, nothing pointed at.</summary>
    private void PutToolsAway(float dt)
    {
        ShowGhost(null);
        _build.Step(null, false, false);
        _gadgets.Step(null, ItemId.None, false);
        _balloonHint.Step(null, false, ItemId.None);
        _trafficTool.Step(null, false);
        Highlight.Point(null);
        Vehicles.VehicleReach.Point(null);
        _throw.Step(null, false, false, dt);
        _fishing.Step(null, false, false, dt);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (UiFocus.TextEntryActive || !e.IsPressed() || e.IsEcho()) return;
        if (UsablePlayer is not { } player) return;

        // a click that is not aimed at the world (a released pointer over a menu) is not a use
        if (e is InputEventMouseButton { ButtonIndex: not (MouseButton.WheelUp or MouseButton.WheelDown) }
            && MouseCapture.Mode != Input.MouseModeEnum.Captured) return;

        if (e.IsActionPressed(PlayerInput.UseItem))
        {
            UseHeld(player);
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed(PlayerInput.DropItem))
        {
            DropHeld(player, all: e is InputEventKey { CtrlPressed: true });
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed(PlayerInput.InteractMount) && _gadgets.TryInteract(player))
        {
            // E by a zipline's top post, a ladder's foot, on a launch pad: ride it (#275)
            GetViewport().SetInputAsHandled();
        }
        else if (_inventory.HeldId == ItemId.Hammer && e.IsActionPressed(PlayerInput.BuildTurn))
        {
            // the hammer in hand: R turns the piece, Aim + R changes its material (the travel picker waits). The pad's
            // D-pad up is also the build wheel's (#2414), Aim held or not: a tap turns when it lets go, a hold opens the wheel (StepPadTurn)
            if (e is InputEventJoypadButton) _padTurn.Press(GameClock.Now);
            else if (PlayerInput.Held(PlayerInput.AimItem)) { _build.CycleMaterial(); Click(); }
            else if (_build.Turn()) Click();   // take-back mode has nothing to turn (#2434)
            GetViewport().SetInputAsHandled();
        }
        else if (HammerAimPad(e))
        {
            // Aim + D-pad left: the next material, the mirror of Aim + D-pad right, the next piece (#2448); the quick wheel waits
            _build.CycleMaterial();
            Click();
            GetViewport().SetInputAsHandled();
        }
        else if (_inventory.HeldId == ItemId.Hammer && PlayerInput.Held(PlayerInput.AimItem) && (StepNext(e) || StepPrev(e)))
        {
            // Aim + wheel: the next piece instead of the camera's zoom
            _build.CyclePiece(StepNext(e) ? 1 : -1);
            Click();
            GetViewport().SetInputAsHandled();
        }
        else if (HammerOut && !_build.TakeBack && !PlayerInput.Held(PlayerInput.AimItem)
                 && e is InputEventMouseButton { AltPressed: false, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            // the mouse wheel turns the piece (#3092), up clockwise seen from above; a free-spinning wheel or a
            // trackpad sends a burst, so one step per gap
            if (GameClock.Now - _wheelTurnAt >= WheelTurnGap)
            {
                _wheelTurnAt = GameClock.Now;
                if (_build.Turn(wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1) && _build.TurnShows) Click();
            }
            GetViewport().SetInputAsHandled();
        }
        else if (_aimingPhoto && (StepNext(e) || StepPrev(e)))
        {
            // aiming the camera, the wheel / D-pad set its focal length (not the view's zoom): wheel up = in
            bool next = StepNext(e);
            bool pad = e is InputEventJoypadButton;
            if (pad && next && _focalMm >= FocalMax - 0.5f) _focalMm = FocalMin;   // the pad has one key: wrap
            else _focalMm = Mathf.Clamp(_focalMm * (next == pad ? ZoomStep : 1f / ZoomStep), FocalMin, FocalMax);
            GetViewport().SetInputAsHandled();
        }
        else if (_aimingScope && e is InputEventMouseButton && (StepNext(e) || StepPrev(e)))
        {
            // aiming an optic or gun: the wheel is not the camera's zoom, but it is still not left to leak elsewhere
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventJoypadButton && e.IsActionPressed(PlayerInput.NextItem))
        {
            // a tap steps the hotbar when it lets go, a hold holsters (StepHolster, #1369)
            _padNextAt = GameClock.Now;
            _padNextDone = false;
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed(PlayerInput.NextItem))
        {
            // Alt + wheel (#1369): the plain wheel is the camera's zoom (FootPlayer)
            _inventory.Cycle(+1);
            Click();
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed(PlayerInput.Holster))
        {
            if (!_inventory.Held.IsEmpty) _inventory.ToggleHolster();
            Click();
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed(PlayerInput.PrevItem))
        {
            _inventory.Cycle(-1);
            Click();
            GetViewport().SetInputAsHandled();
        }
        else if (PlayerInput.SlotPressed(e) is var slot and >= 0 && slot < Inventory.HotbarSize)
        {
            // the slot_1..6 actions (physical keys: the same keys on AZERTY; rebindable, #391);
            // the slot already in hand puts the item away or takes it out (#1369)
            if (slot == _inventory.Selected && !_inventory.Held.IsEmpty) _inventory.ToggleHolster();
            else _inventory.Select(slot);
            Click();
            GetViewport().SetInputAsHandled();
        }
    }

    private const double WheelTurnGap = 0.12;
    private double _wheelTurnAt;

    private void Click() => Play(SfxSynth.Tick, 1.4f);

    /// <summary>The hammer in hand and Aim held: a pad's D-pad left (the quick wheel's button) is the material's (#2448). A key, or VR's hip wheel (an action), is not.</summary>
    internal bool HammerAimPad(InputEvent e) => e is InputEventJoypadButton && e.IsActionPressed(PlayerInput.QuickWheel)
        && _inventory.HeldId == ItemId.Hammer && PlayerInput.Held(PlayerInput.AimItem);

    /// <summary>The hammer is in a usable hand: R turns its piece there, so the travel picker is not R's (#2448).</summary>
    internal bool HammerOut => _inventory.HeldId == ItemId.Hammer && UsablePlayer != null;

    private static bool StepNext(InputEvent e) =>
        e.IsActionPressed(PlayerInput.NextItem) || e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown };

    private static bool StepPrev(InputEvent e) =>
        e.IsActionPressed(PlayerInput.PrevItem) || e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp };

    /// <summary>Takes a holstered item out: Use, Aim, a slot pick (#1369). Remote peers see it through the replicated HeldItemId.</summary>
    private void DrawHeld(FootPlayer player)
    {
        _inventory.SetHolstered(false);
        player.HeldItemId = player.PhoneState != 0 ? 0 : (int)_inventory.HeldId;
    }

    /// <summary>
    /// A pad's D-pad right (tap: next slot, hold: holster) and the auto holster (#1369): the item in hand goes away
    /// after <see cref="AutoHolsterSeconds"/> without being used, aimed or picked, unless something needs it out.
    /// </summary>
    private void StepHolster(FootPlayer player, bool usable)
    {
        double now = GameClock.Now;
        if (_padNextAt >= 0)
        {
            if (!Input.IsActionPressed(PlayerInput.NextItem))
            {
                if (!_padNextDone) { _inventory.Cycle(+1); Click(); }
                _padNextAt = -1;
            }
            else if (!_padNextDone && now - _padNextAt >= PadHolsterHold)
            {
                _padNextDone = true;
                if (!_inventory.Held.IsEmpty) _inventory.ToggleHolster();
                Click();
            }
        }

        // being used or aimed, a throw, a cast, a phone, a menu: the clock restarts (no item type is exempt)
        bool busy = !usable || player.Boxed || !GameSettings.Current.AutoHolster || _inventory.Holstered || _inventory.Held.IsEmpty
                    || _inventory.InMatch || _useBusy || _planting || _throw.Active || _aimingScope || _aimingPhoto
                    || _ui.IsOpen || _ui.WheelOpen || _photoUi.Blocking || UiFocus.TextEntryActive || player.PhoneState != 0
                    || _fishing.State != UnitSport.Items.Fishing.FishingRod.Phase.Idle
                    || PlayerInput.Held(PlayerInput.UseItem) || PlayerInput.Held(PlayerInput.AimItem) || ForceUse || _forceAim
                    // walking about for a spot is using the hammer (#3092): it stays until the player puts it away, idle or
                    // sprinting (a jump or a step while sprinting read as a new sprint and pocketed it)
                    || _inventory.HeldId == ItemId.Hammer
                    || player.Sword.Shown != Combat.SwordMove.None;   // a sword mid-blow, charge or dodge (#1371)
        // a NEW sprint start puts the item in the pocket at once (Genshin-style); drawing on the run is allowed and stays out
        // (not with a sword: its dodge shares the sprint's Shift, and a dodge must not put the blade away, #1371)
        bool sprintStart = player.SprintIntent && !_wasSprinting && _inventory.HeldId != ItemId.Sword;
        _wasSprinting = player.SprintIntent;
        if (busy) _lastActive = now;
        else if (sprintStart || now - _lastActive >= AutoHolsterSeconds) _inventory.SetHolstered(true);
    }

    /// <summary>The hammer's pad turn (#2414): D-pad up let go early turns the piece, held for <see cref="PadHolsterHold"/> opens the build wheel.</summary>
    private void StepPadTurn(bool usable)
    {
        if (!_padTurn.Active) return;
        bool hammer = usable && _inventory.HeldId == ItemId.Hammer;
        var gesture = _padTurn.Update(GameClock.Now, hammer && Input.IsActionPressed(PlayerInput.BuildTurn), PadHolsterHold);
        if (!hammer) _padTurn.Cancel();
        else if (gesture == Build.PressGesture.Tap) { if (_build.Turn()) Click(); }
        else if (gesture == Build.PressGesture.Hold) _build.Wheel.Open();
    }

    /// <summary>A sound in the player's ears (the item channel): the rod's reel and its plop (#493).</summary>
    internal void PlaySound(AudioStream stream, float pitch = 1f) => Play(stream, pitch);

    private void Play(AudioStream stream, float pitch = 1f)
    {
        _sfx.Stream = stream;
        _sfx.PitchScale = pitch;
        _sfx.Play();
    }

    // ------------------------------------------------------------------------------------
    // using things
    // ------------------------------------------------------------------------------------

    internal void UseHeld(FootPlayer player)
    {
        // Use on a holstered item draws it and uses it on the same press (#1369)
        if (_inventory.Holstered) DrawHeld(player);
        _lastActive = GameClock.Now;
        _ui.PulseHotbar();
        // aiming a throw: Use winds it up, letting go throws (StepThrow)
        if (_throw.Active)
        {
            _throw.BeginCharge();
            return;
        }
        // with nothing in the hand, a click on the radio you point at takes it in the hand (#261), on
        // anything else lying there picks it up; a held tool still does its own thing (#390)
        if (_inventory.Held.IsEmpty && Highlight.Pointed is RadioBody radio && IsInstanceValid(radio))
        {
            TakeRadio(player, radio);
            return;
        }
        if (_inventory.Held.IsEmpty && Highlight.Pointed is DroppedItem dropped && IsInstanceValid(dropped))
        {
            PickUp(dropped);
            return;
        }
        // an empty hand takes back a photo of yours you are looking at, or puts out a campfire,
        // clears its ashes, packs up a field workbench (#272)
        if (_inventory.Held.IsEmpty && FlagGhost.Aim(player, null) is { Kind: FlagAimKind.PickUp } byHand)
        {
            TakeBack(player, byHand);
            return;
        }
        if (_inventory.Held.IsEmpty)
        {
            if (StickTarget(player).PhotoId is long id) PickUpPhoto(id);
            return;
        }
        UseSlot(player, _inventory.Selected);
    }

    /// <summary>
    /// Puts something new in the inventory (a developed photo, a flag picked up, a spawned item):
    /// what does not fit is dropped on the ground in front of the player rather than lost. Returns
    /// how many could go nowhere at all (no player, nowhere to drop).
    /// </summary>
    public int Give(ItemStack stack)
    {
        int left = _inventory.Add(stack);
        if (left <= 0) return 0;
        var rest = stack with { Count = left };
        if (!DropStack(null, rest)) return left;
        _ui.Toast($"No room in your pack: {ItemDefs.Get(stack.Id)?.Name ?? "it"} dropped at your feet.");
        return 0;
    }

    private double _scanReady;

    /// <summary>Seconds until the smart binoculars can scan again, 0 when ready.</summary>
    public double ScanWait => Math.Max(0, _scanReady - Core.GameClock.Now);

    /// <summary>The smart binoculars' terrain scan (#3292): outdoors, on a recharge; everyone near sees it.</summary>
    private void Scan(FootPlayer player)
    {
        if (player.Indoors || player.Terrain?.InTunnel(player.GlobalPosition) == true)
        {
            _ui.Toast("The scan needs open sky.");
            return;
        }
        if (ScanWait > 0 || ItemEvents.Instance is not { } events) return;   // the panel shows the recharge
        _scanReady = Core.GameClock.Now + TerrainScan.Recharge;
        var (_, aim) = AimFrom(player, 2f);
        events.Send(ItemEventKind.ScanPulse, player.GlobalPosition + Vector3.Up * 1.4f, aim);
    }

    /// <summary>Uses whatever is in <paramref name="slot"/>; the inventory panel calls this for "Use" on any slot.</summary>
    public void UseSlot(FootPlayer? player, int slot)
    {
        player ??= UsablePlayer;
        var stack = _inventory[slot];
        if (player == null || stack.IsEmpty || ItemDefs.Get(stack.Id) is not { } def) return;
        if (player.Boxed && def.Use != ItemUse.Box) { _ui.Toast("Not from under the box."); return; }   // #3294

        switch (def.Use)
        {
            case ItemUse.Consume:
                if (_useBusy) break;
                if (player.Health >= FootPlayer.MaxHealth - 0.01f && !(def.Abv > 0f && def.DrinkMl > 0f))
                {
                    _ui.Toast("Already at full health.");
                    break;
                }
                bool drink = def.Category == ItemCategory.Water;
                bool alcoholic = def.Abv > 0f && def.DrinkMl > 0f && Adventure.Alcohol.AlcoholService.Instance is { Mode: not Adventure.Alcohol.AlcoholMode.Off };
                // dressing a wound takes a while, in the hand (#455): a fight does not reset on a click
                float apply = MedicalSeconds(def.Id);
                if (apply > 0f)
                {
                    if (!Inventory.IsHotbar(slot))
                    {
                        _ui.Toast($"Put the {def.Name.ToLowerInvariant()} on your hotbar to apply it.");
                        break;
                    }
                    _inventory.Select(slot);
                }
                StartUse(player, slot, def, ViewPose.Mouth, 0.35f, apply > 0f ? apply : 0.6f, 0.3f, () =>
                {
                    // refused only when neither health nor stamina would change (#1225)
                    bool feeds = player.StaminaWouldTake(def.Stamina, def.Buff);
                    // a drink with alcohol (#1271) is drunk at full health too
                    if (!player.Heal(def.Heal) && !feeds && !alcoholic) return;
                    float gained = feeds ? player.RestoreStamina(def.Stamina) : 0f;
                    if (feeds && def.Buff != StaminaBuff.None) player.BuffStamina(def.Buff, def.BuffSeconds);
                    _inventory.TakeOne(slot);
                    if (alcoholic) Adventure.Alcohol.AlcoholService.Instance?.Drank(def.Id, player.StaminaMeter.BuffLeft(StaminaBuff.Fed) > 0f);
                    Kick(player);
                    var bank = drink ? SfxSynth.GulpBank : SfxSynth.CrunchBank;
                    Play(bank.Variants[SfxRng.Next(bank.Variants.Length)]);
                    _ui.Toast(def.Name + ": +" + def.Heal.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " health"
                        + (gained >= 1f ? ", +" + gained.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " stamina" : "")
                        + (feeds && def.Buff == StaminaBuff.Warm ? ", warm" : feeds && def.Buff == StaminaBuff.Fed ? ", fed" : ""));
                });
                break;

            case ItemUse.Breath:
                UseBreath(player, slot, def);
                break;

            case ItemUse.Firework:
                // a birthday rocket (#1423): only on the player's birthday, the server keeps the count; else a box of the 1 August
                // stand's fireworks (#1355): the server decides, the box is used up when it may be lit
                if (def.Id == ItemId.BirthdayRocket)
                {
                    string? notNow = "Not now.";
                    if (Occasions.Birthdays.BirthdayService.Instance is { } birthdays && birthdays.TryLight(player, out notNow)) _inventory.TakeOne(slot);
                    else _ui.Toast(notNow ?? "Not now.");
                }
                else if (Occasions.Festivals.August1.August1Game.TryLight(player, out string? why)) _inventory.TakeOne(slot);
                else _ui.Toast(why ?? "Not now.");
                break;

            case ItemUse.Read:
                _ui.Toast(def.Id == ItemId.CarKey ? Airports.Rental.RentalDesks.UseKey(player) : Airports.Passenger.AirPassengers.PassText(_inventory[slot].Data));
                break;

            case ItemUse.Open:
                OpenGift(player, slot);
                break;

            case ItemUse.Photo:
                // the picture is what the viewfinder frames: the camera shoots from the eye only
                if (_ui.Scope != ItemUse.Photo)
                    _ui.Toast(InputHints.Format("Hold Aim ({aim_item}) to look through the viewfinder, then {use_item} takes the picture."));
                else if (!_capturing) TakePhoto(player);
                break;

            case ItemUse.Place:
                PlaceOrPickUp(player, slot);
                break;

            case ItemUse.Build:
                _build.Use(player, PlayerInput.Held(PlayerInput.AimItem) || _forceAim);
                break;

            case ItemUse.Balloon:
                Balloons.Instance?.Use(player, this, slot);
                break;

            case ItemUse.Gadget:
                _gadgets.Use(player, slot, PlayerInput.Held(PlayerInput.AimItem) || _forceAim);
                break;

            case ItemUse.TrafficTool:
                _trafficTool.Use(player, Toast);
                break;

            case ItemUse.Optic:
                _ui.Toast(InputHints.Format("Hold Aim ({aim_item}) to look through them."));
                break;

            case ItemUse.Readout:
                // the smart binoculars send out a terrain scan (#3292); the other held readouts do nothing
                if (def.Id == ItemId.SmartBinoculars) Scan(player);
                break;

            case ItemUse.Round:
                // a Versteckis round tool (#1268): the game's server checks it all
                Adventure.Versteckis.VersteckisManager.Instance?.UseTool(player, def.Id, PlayerInput.Held(PlayerInput.AimItem) || _forceAim);
                break;

            case ItemUse.Detector:
                // the treasure detector (#1227): one strong ping, a direction for 3 s
                Adventure.Rewards.RewardHud.Instance?.Ping();
                break;

            case ItemUse.Confetti:
            {
                // a handful of Räppli (#1357): paper on every peer near, one used up; at a Fasnacht the server counts the throw
                if (Core.GameClock.Now < _nextShotAt) break;
                _nextShotAt = Core.GameClock.Now + 0.35;
                var (eye, aim) = AimFrom(player, 2f);
                _inventory.TakeOne(slot);
                Kick(player);
                ItemEvents.Instance?.Send(ItemEventKind.Confetti, eye + aim * 0.6f - Vector3.Up * 0.25f, aim);
                if (Occasions.Festivals.FestivalService.Instance is { } fest && fest.FasnachtNow() != null) fest.AskFasnacht(Occasions.Festivals.FestivalService.FasnachtRaeppli);
                else if (Occasions.Festivals.FestivalService.Instance is { } zf && zf.ZibeleNow() != null) zf.AskZibele(Occasions.Festivals.FestivalService.ZibeleThrow);   // the Zibelemärit's confetti fight (#1373)
                break;
            }

            case ItemUse.Gust:
            {
                // a bottled gust (#1227): thrown ahead like the smoke, an updraft where it lands
                if (Core.GameClock.Now < _nextShotAt) break;
                _nextShotAt = Core.GameClock.Now + 0.8;
                var (eye, aim) = AimFrom(player, SwissItems.SmokeThrow);
                var space = player.GetWorld3D().DirectSpaceState;
                var hit = AimRay.Cast(space, eye, eye + aim * SwissItems.SmokeThrow, uint.MaxValue, player.SelfExclude);
                var at = hit.Count > 0 ? hit["position"].AsVector3() : eye + aim * SwissItems.SmokeThrow;
                if (hit.Count == 0 && AimRay.Cast(space, at, at + Vector3.Down * 40f, uint.MaxValue, player.SelfExclude) is { Count: > 0 } ground)
                    at = ground["position"].AsVector3();
                _inventory.TakeOne(slot);
                Kick(player);
                ItemEvents.Instance?.Send(ItemEventKind.Gust, at, aim);
                break;
            }

            case ItemUse.Shoot:
            {
                if (Weapons.Get(stack.Id) is not { } weapon) break;
                // the action has to cycle before the next round (the shotgun's pump, a rifle's bolt)
                if (Core.GameClock.Now < _nextShotAt) break;
                int ammo = -1;
                for (int i = 0; i < Inventory.Size && ammo < 0; i++)
                    if (_inventory[i].Id == weapon.Ammo && !_inventory[i].IsEmpty) ammo = i;
                if (ammo < 0)
                {
                    Play(SfxSynth.Tick, 0.5f);
                    _ui.Toast(weapon.Ammo == ItemId.Shells ? "Out of shells." : $"Out of {ItemDefs.Get(weapon.Ammo)?.Name ?? "ammunition"}.");
                    break;
                }
                _inventory.TakeOne(ammo);
                _nextShotAt = Core.GameClock.Now + weapon.Interval;
                Recoil(player, weapon);
                Shoot(player, weapon);
                break;
            }

            case ItemUse.Melee:
            {
                if (Weapons.Get(stack.Id) is not { } blade || Core.GameClock.Now < _nextShotAt) break;
                _nextShotAt = Core.GameClock.Now + blade.Interval;
                Kick(player);
                Play(SfxSynth.WhooshBank.Variants[SfxRng.Next(SfxSynth.WhooshBank.Variants.Length)], 1.3f);
                var (eye, aim) = AimFrom(player, blade.Range);
                if (!PlayerHits.Stab(player, eye, aim, blade)
                    && BattleRoyale.BrCrates.Instance?.TryBreak(eye, aim, blade.Range) != true)
                    Build.BuildTool.TryHit(player, eye, aim, blade);
                break;
            }

            // ---- Swiss match items (#478, SwissItems) ----
            case ItemUse.Horn:
            {
                if (_useBusy) break;
                double now = Core.GameClock.Now;
                if (now < _hornReadyAt)
                {
                    _ui.Toast($"Out of breath: blow again in {_hornReadyAt - now:F0} s.");
                    break;
                }
                StartUse(player, slot, def, ViewPose.Mouth, 2.8f, 0.3f, 0.4f, () =>
                {
                    _hornReadyAt = Core.GameClock.Now + SwissItems.HornCooldown;
                    var bell = player.GlobalPosition + Vector3.Up * 1.2f - player.Camera.GlobalTransform.Basis.Z * 1.6f;
                    ItemEvents.Instance?.Send(ItemEventKind.Horn, bell, Vector3.Up);
                    _ui.Toast("The alphorn rings out: you see who is near, and they know where you are.");
                });
                break;
            }
            case ItemUse.Share:
            {
                if (_useBusy) break;
                // at a burning fire it is the shared pot's caquelon (#1266): the table's session starts
                if (Adventure.Together.TogetherService.Instance?.TryStartAtFire(player, slot) == true) break;
                StartUse(player, slot, def, ViewPose.Mouth, 5.5f, 0.3f, 0.4f, () =>
                {
                    _inventory.TakeOne(slot);
                    // the event feeds everyone near, this player too (SwissItems.OnFondue)
                    ItemEvents.Instance?.Send(ItemEventKind.Fondue, player.GlobalPosition + Vector3.Up * 0.3f, Vector3.Up);
                });
                break;
            }
            case ItemUse.Smoke:
            {
                if (Core.GameClock.Now < _nextShotAt) break;
                _nextShotAt = Core.GameClock.Now + 0.8;
                var (eye, aim) = AimFrom(player, SwissItems.SmokeThrow);
                var space = player.GetWorld3D().DirectSpaceState;
                var hit = AimRay.Cast(space, eye, eye + aim * SwissItems.SmokeThrow, uint.MaxValue, player.SelfExclude);
                var at = hit.Count > 0 ? hit["position"].AsVector3() : eye + aim * SwissItems.SmokeThrow;
                // in the air: down to the ground under it
                if (hit.Count == 0 && AimRay.Cast(space, at, at + Vector3.Down * 40f, uint.MaxValue, player.SelfExclude) is { Count: > 0 } ground)
                    at = ground["position"].AsVector3();
                _inventory.TakeOne(slot);
                Kick(player);
                ItemEvents.Instance?.Send(ItemEventKind.Smoke, at, aim);
                break;
            }

            case ItemUse.Box:
                if (slot != _inventory.Selected) _ui.Toast("Put the box in your hand to get under it.");
                else
                {
                    DrawHeld(player);   // from a holstered slot too, else the frame after takes it off again
                    if (player.ToggleBox() is { } noBox) _ui.Toast(noBox);
                }
                break;

            case ItemUse.Fish:
                // only from the hand: the pack panel's Use has nothing to cast with (#493)
                if (slot == _inventory.Selected) _fishing.Press(player);
                else _ui.Toast("Put the rod in your hand to fish.");
                break;

            case ItemUse.Recall:
            {
                // a fallen team-mate's tag (#480): at a Postauto stop, they come back
                string? refused = BattleRoyale.BrManager.Instance is { } br ? br.TryRecall() : "A dogtag is for a Battle Royale team-mate.";
                _ui.Toast(refused ?? "The tag is handed in: your team-mate is on the way back.");
                break;
            }

            case ItemUse.Signal:
            {
                // a flare calls a supply drop (#198): only where there is a match to drop into
                if (BattleRoyale.BrManager.Instance?.CallDrop() != true)
                {
                    _ui.Toast("The flare would only call a supply drop in a Battle Royale.");
                    break;
                }
                _inventory.TakeOne(slot);
                Kick(player);
                var up = (Vector3.Up * 3f - player.Camera.GlobalTransform.Basis.Z).Normalized();
                ItemEvents.Instance?.Send(ItemEventKind.Flare, ItemEvents.MuzzleOf(player, up), up);
                // a hay hideout it was fired from or at goes up in flames (#359)
                Build.GadgetTool.TryBurn(player, player.Camera.GlobalPosition, -player.Camera.GlobalTransform.Basis.Z);
                _ui.Toast("Flare up: a supply drop is on its way.");
                break;
            }

            case ItemUse.Armor:
                if (_useBusy) break;
                if (player.Armor >= FootPlayer.MaxArmor - 0.01f)
                {
                    _ui.Toast("Your vest is already whole.");
                    break;
                }
                StartUse(player, slot, def, ViewPose.Head, 0.4f, 0.5f, 0.3f, () =>
                {
                    if (!player.AddArmor(FootPlayer.MaxArmor)) return;
                    _inventory.TakeOne(slot);
                    Play(SfxSynth.Tick, 0.8f);
                    _ui.Toast($"{def.Name} on: {FootPlayer.MaxArmor:F0} armour.");
                });
                break;

            case ItemUse.Wear:
                // worn: off into the pack; carried: on in its body slot, swapping with what was there
                if (Inventory.IsWearSlot(slot))
                {
                    _inventory.QuickMove(slot);
                    Play(SfxSynth.Tick, 0.9f);
                    break;
                }
                if (_useBusy) break;
                var worn = stack.Id;
                StartUse(player, slot, def, ViewPose.Head, 0.3f, 0.2f, 0.3f, () =>
                {
                    // the stack may have moved during the wind-up: wear it from wherever it is now
                    int at = _inventory[slot].Id == worn ? slot : -1;
                    for (int i = 0; at < 0 && i < _inventory.Capacity; i++)
                        if (_inventory[i].Id == worn) at = i;
                    if (at < 0 || !_inventory.Wear(at)) return;
                    Play(SfxSynth.Tick, 1.2f);
                    _ui.Toast($"You put on the {def.Name.ToLowerInvariant()}.");
                });
                break;

            case ItemUse.Throw:
            {
                // Use alone in the hand: a tap switches the radio on or off, a hold opens its panel
                // (#725; Use again closes it at once, #375); Aim + Use throws it (#168)
                if (!PlayerInput.Held(PlayerInput.AimItem) && !_forceAim && slot == _inventory.Selected)
                {
                    if (RadioUi.Instance?.IsOpen == true) { RadioUi.Instance.OpenHeld(slot); break; }
                    RadioTap.Begin(PlayerInput.UseItem, () => RadioTap.ToggleHeld(_inventory, slot),
                        () => RadioUi.Instance?.OpenHeld(slot),
                        () => _inventory.Selected == slot && _inventory.HeldId == ItemId.Radio);
                    break;
                }
                // Aim + Use from the pack panel (no wind-up there): a medium throw
                ThrowSlot(player, slot, 0.45f);
                break;
            }

            case ItemUse.Material:
                _ui.Toast($"{def.Name}: keep it for trading or building.");
                break;

            case ItemUse.Farm:
                // the hoe, a seed, fertiliser: the field cell ahead (#494, Farming/HandFarming)
                if (Farming.HandFarming.Instance is { } farming) farming.Use(player, slot, stack.Id);
                else _ui.Toast("No field here.");
                break;

            case ItemUse.Bag:
                // worn: off into the pack; carried: on, swapping with the one worn
                if (slot == Inventory.BagSlot) _inventory.QuickMove(slot);
                else if (_inventory.WearBag(slot)) _ui.Toast($"You put on the {def.Name.ToLowerInvariant()}: {_inventory.PackSize} pack slots.");
                Play(SfxSynth.Tick, 1.1f);
                break;

            case ItemUse.Print:
                // Aim + Use sticks it (or takes back a stuck one); Use alone looks at it
                if (slot == _inventory.Selected && !_ui.IsOpen
                    && (PlayerInput.Held(PlayerInput.AimItem) || _forceAim))
                    StickOrPickUpPhoto(player, slot);
                else
                {
                    if (slot == _inventory.Selected && player.GetNodeOrNull<HeldItemVisual>("HeldItem") is { } hv)
                        hv.PlayOneShot(ViewPose.Inspect, 0.25f, 0.6f, 0.3f);
                    _photoUi.Inspect(stack.Data);
                }
                break;
        }
    }

    /// <summary>
    /// Plays <paramref name="pose"/> as a one-shot, then runs <paramref name="effect"/> at its peak. Replicated
    /// as <c>ItemAction</c> = 2 for the animation's length. A use of a slot that is not the held one (from the
    /// pack panel) has nothing in hand to animate and applies at once.
    /// </summary>
    private void StartUse(FootPlayer player, int slot, ItemDef def, ViewPose pose, float inTime, float hold, float outTime, Action effect)
    {
        var visual = player.GetNodeOrNull<HeldItemVisual>("HeldItem");
        if (visual == null || slot != _inventory.Selected) { effect(); return; }
        _useBusy = true;
        _usePeaked = false;
        _useItem = def.Id;
        visual.PlayOneShot(pose, inTime, hold, outTime, () => { _usePeaked = true; effect(); },
            peakAfterHold: MedicalSeconds(def.Id) > 0f || def.Use == ItemUse.Breath);
    }

    /// <summary>A breathalyzer (#1271): five seconds blowing into it in the hand; then the server reading. The single-use test is used up at the end.</summary>
    private void UseBreath(FootPlayer player, int slot, ItemDef def)
    {
        if (_useBusy) return;
        if (Adventure.Alcohol.AlcoholService.Instance is not { } alcohol) { _ui.Toast("No breath tests here."); return; }
        if (!Inventory.IsHotbar(slot)) { _ui.Toast($"Put the {def.Name.ToLowerInvariant()} on your hotbar to blow into it."); return; }
        _inventory.Select(slot);
        bool single = def.Id == ItemId.BreathTestSingle;
        alcohol.BlowStart();
        StartUse(player, slot, def, ViewPose.Mouth, 0.35f, Adventure.Alcohol.AlcoholRules.BlowSeconds, 0.3f, () =>
        {
            if (single) _inventory.TakeOne(slot);
            alcohol.Blown(single);
        });
    }

    /// <summary>
    /// Seconds of dressing before a medical item heals (#455), 0 for food: switching items before
    /// then cancels it and keeps the item.
    /// </summary>
    public static float MedicalSeconds(ItemId id) => id switch
    {
        ItemId.Bandage => 2.2f,
        ItemId.FirstAidKit => 5.6f,
        _ => 0f,
    };

    // simulation time (#579), like _hornReadyAt above: a weapon's action cycling is part of the
    // world, so the rate of fire slows when the world does
    private double _nextShotAt;

    /// <summary>When the alphorn may be blown again (#478), local seconds.</summary>
    private double _hornReadyAt;

    /// <summary>Spread bloom (#455): how hot the gun in hand is, which gun, and when it last fired.</summary>
    private float _heat;
    private ItemId _heatGun;
    private double _heatAt;

    /// <summary>This shot's cone half-angle, degrees, and the bloom it leaves for the next one.</summary>
    private float Bloom(WeaponDef weapon)
    {
        double now = Core.GameClock.Now;   // game time: the gun cools with the simulation (fast-checks)
        float heat = weapon.Id == _heatGun ? WeaponDef.Cool(_heat, (float)(now - _heatAt)) : 0f;
        float spread = weapon.SpreadAt(heat);
        _heat = weapon.Heat(heat);
        _heatGun = weapon.Id;
        _heatAt = now;
        return spread;
    }

    // ------------------------------------------------------------------------------------
    // throwing, dropping, picking up (#206)
    // ------------------------------------------------------------------------------------

    /// <summary>
    /// The throw, every frame: Aim held with a throwable item brings out <see cref="ThrowAim"/>, which
    /// in turn pushes the shoulder camera, the FOV, the shake and the wind-up arm pose onto the player
    /// (re-asserted each frame, like everything else here). Also moves the pointing border.
    /// </summary>
    private void StepThrow(FootPlayer player, ItemDef? def, bool usable, bool aiming, float dt)
    {
        bool throwing = usable && !aiming && !UiFocus.TextEntryActive && !_ui.IsOpen && !_useBusy && !_planting
                        && ItemDefs.Throwable(def) && (PlayerInput.Held(PlayerInput.AimItem) || _forceAim);
        _throw.Heft = ThrowAim.HeftOf(_inventory.HeldId);
        if (_throw.Step(player, throwing, PlayerInput.Held(PlayerInput.UseItem) || ForceUse, dt))
            ThrowSlot(player, _inventory.Selected, _throw.ReleasePower);

        player.ThrowAim = _throw.Active ? 1f : 0f;
        player.CameraShake = _throw.Shake;
        if (!aiming && _throw.Fov is { } fov) player.FovOverride = fov;
        if (_throw.Active)
        {
            player.LookScale = 0.75f;
            player.ItemAction = 3;
        }
        else if (_throw.SinceRelease < 0.4f) player.ItemAction = 4;

        // what E would act on before them (a crate at the feet, a crane's ladder) keeps these borders off (#1286)
        bool free = usable && !_throw.Active && !_ui.IsOpen;
        Highlight.Point(free && InteractOutline.Outranks != Outranking.ItemAndVehicle ? Highlight.Find(player) : null);
        // a world item pointed at comes first; else the car door (or machine) the player is at (#261)
        Vehicles.VehicleReach.Point(free && Highlight.Pointed == null && InteractOutline.Outranks == Outranking.None
            ? Vehicles.VehicleReach.Find(player) : null);
    }

    /// <summary>Throws one from <paramref name="slot"/> out of the hand along the view, at <paramref name="power"/> 0..1.</summary>
    private void ThrowSlot(FootPlayer player, int slot, float power)
    {
        if (_inventory[slot].IsEmpty) return;
        if (!Release(player, slot, 1, ThrowAim.Origin(player), ThrowAim.Launch(player, power, ThrowAim.HeftOf(_inventory[slot].Id)), power)) return;
        Kick(player);
        player.Punch(Mathf.DegToRad(1.2f + 2.5f * power));
        var bank = SfxSynth.WhooshBank;
        Play(bank.Variants[SfxRng.Next(bank.Variants.Length)], Mathf.Lerp(0.75f, 1.35f, power));
    }

    /// <summary>Drops one of the item in hand at the player's feet (<paramref name="all"/>: the whole stack).</summary>
    private void DropHeld(FootPlayer player, bool all)
    {
        if (_throw.Charging || _useBusy || _planting) return;
        DropSlot(player, _inventory.Selected, all);
    }

    /// <summary>Drops from any slot, a little ahead of the player: the hand's Q, and the pack panel's Drop.</summary>
    public void DropSlot(FootPlayer? player, int slot, bool all)
    {
        player ??= UsablePlayer;
        var stack = _inventory[slot];
        if (player == null || stack.IsEmpty || !CanRelease(stack)) return;
        DropStack(player, _inventory.TakeFrom(slot, all ? stack.Count : 1));
    }

    /// <summary>
    /// Drops a stack that is in no slot (the cursor's, a print with no room in the pack) a little
    /// ahead of <paramref name="player"/> (null: the local one), the same toss as Q. Keeps
    /// <see cref="ItemStack.Data"/>. False when there is nobody or nowhere to put it: the caller
    /// still holds the stack then.
    /// </summary>
    public bool DropStack(FootPlayer? player, ItemStack stack)
    {
        player ??= CurrentPlayer();
        if (player == null || stack.IsEmpty || !CanRelease(stack)) return false;
        var view = player.Camera.GlobalTransform.Basis;
        var ahead = new Vector3(-view.Z.X, 0, -view.Z.Z).Normalized();
        var origin = player.GlobalPosition + Vector3.Up * 1.15f + ahead * 0.45f;
        var velocity = ahead * 1.8f + Vector3.Up * 1.4f + player.Velocity;
        Launch(player, stack, origin, velocity, 0.1f);
        Kick(player);
        Play(SfxSynth.Whoosh, 1.5f);
        return true;
    }

    /// <summary>Whether the world can take <paramref name="stack"/> now (its manager exists); toasts when not.</summary>
    private bool CanRelease(ItemStack stack)
    {
        if (Adventure.Story.StoryRules.IsLent(stack.Id))
        {
            _ui.Toast("That is not yours to leave here.");
            return false;
        }
        if (stack.Id == ItemId.Radio ? RadioManager.Instance != null : DroppedItems.Instance != null) return true;
        _ui.Toast("Nowhere to put it.");
        return false;
    }

    /// <summary>Takes <paramref name="count"/> out of <paramref name="slot"/> and launches it (<see cref="Launch"/>). False when there is nowhere to put it.</summary>
    private bool Release(FootPlayer player, int slot, int count, Vector3 origin, Vector3 velocity, float power)
    {
        var stack = _inventory[slot];
        if (stack.IsEmpty || !CanRelease(stack)) return false;
        Launch(player, _inventory.TakeFrom(slot, count), origin, velocity, power);
        return true;
    }

    /// <summary>
    /// Puts <paramref name="stack"/> in the world at <paramref name="origin"/>, moving at
    /// <paramref name="velocity"/>: radios as <see cref="RadioBody"/> (each its own body, playing on
    /// where it lands), anything else as one <see cref="DroppedItem"/> tumbling end over end.
    /// <see cref="CanRelease"/> first.
    /// </summary>
    private void Launch(FootPlayer player, ItemStack stack, Vector3 origin, Vector3 velocity, float power)
    {
        var flat = new Vector3(velocity.X, 0, velocity.Z);
        var ahead = flat.LengthSquared() > 1e-4f ? flat.Normalized() : -player.GlobalTransform.Basis.Z;
        float yaw = Mathf.Atan2(-ahead.X, -ahead.Z);
        if (stack.Id == ItemId.Radio)
        {
            // a radio switched off flies with its CD in it, silent: a tap where it lands puts it back on (#732)
            var play = RadioPlay.Decode(stack.Data);
            var held = play ?? RadioPlay.DecodeAny(stack.Data);
            for (int i = 0; i < stack.Count; i++)
                RadioManager.Instance!.Throw(new RadioState("", 0, _origin.ToGlobal(origin + Vector3.Up * (0.25f * i)),
                    _origin.Frame.GridYawOf(origin, yaw), _origin.Frame.GridOfWorld(origin, velocity),   // GlobalPos's axes (#1503)
                    held?.CdId ?? 0, play?.StartedAt ?? 0, play != null, false, held?.Length ?? 0, player.RadioVolume,
                    Voice: player.RadioMix.X, Music: player.RadioMix.Y));
            return;
        }
        var right = ahead.Cross(Vector3.Up);
        var spin = right * -(3f + 14f * power)
                   + new Vector3(SfxRng.NextSingle() - 0.5f, SfxRng.NextSingle() - 0.5f, SfxRng.NextSingle() - 0.5f) * 3f;
        DroppedItems.Instance!.Drop(stack, origin, velocity, new Vector3(0, yaw, 0), spin);
    }

    /// <summary>
    /// E on a dropped item: room checked first, then the server asked (one winner). Here it flies
    /// into the hand at once; it goes in the pack when the server says so.
    /// </summary>
    public void PickUp(DroppedItem item)
    {
        if (DroppedItems.Instance is not { } dropped || UsablePlayer is not { } player) return;
        var stack = item.Stack;
        if (_inventory.Room(stack.Id, stack.Data) < stack.Count)
        {
            _ui.Toast("No room in your pack.");
            Play(SfxSynth.Tick, 0.5f);
            return;
        }
        if (item.Visual is { } visual)
        {
            FlyToHand(player, visual);
            visual.Visible = false;
        }
        Highlight.Point(null);
        Play(SfxSynth.Tick, 1.9f);
        dropped.PickUp(item, got =>
        {
            int left = _inventory.Add(got);
            if (left > 0)
            {
                // filled up in the meantime: what does not fit falls back down
                dropped.Drop(got with { Count = left }, player.GlobalPosition + Vector3.Up, Vector3.Up, Vector3.Zero, Vector3.Zero);
                _ui.Toast("Your pack is full: some of it fell back down.");
            }
            else _ui.Toast($"+ {(ItemDefs.Get(got.Id)?.Name ?? "item")}{(got.Count > 1 ? $" ×{got.Count}" : "")}");
            Play(SfxSynth.Chime, 1.8f);
            Kick(player);
        });
    }

    /// <summary>
    /// Takes a radio lying in the world straight into the hand (#261): it flies there at once,
    /// keeps playing what it played (the stack carries the CD, its start and its mode), and is
    /// selected, the item that was in the hand going to the pack if the hotbar is full.
    /// </summary>
    public void TakeRadio(FootPlayer player, RadioBody radio)
    {
        if (RadioManager.Instance is not { } manager) return;
        string? playing = radio.CarriedData;
        if (_inventory.Room(ItemId.Radio, playing) < 1)
        {
            _ui.Toast("No room in your pack.");
            Play(SfxSynth.Tick, 0.5f);
            return;
        }
        if (radio.GetNodeOrNull<MeshInstance3D>("Visual") is { } visual)
        {
            FlyToHand(player, visual);
            visual.Visible = false;
        }
        Highlight.Point(null);
        Play(SfxSynth.Tick, 1.9f);
        float volume = radio.Volume;
        var mix = radio.Mix;
        manager.PickUp(radio, () =>
        {
            player.RadioVolume = volume;   // it plays on in the hand as loud as it was (#734)
            player.RadioMix = mix;         // and mixed as it was (#1153)
            Give(new ItemStack(ItemId.Radio, 1, playing));
            InHand(ItemId.Radio, playing);
            Play(SfxSynth.Chime, 1.8f);
            Kick(player);
        });
    }

    /// <summary>Selects the slot holding <paramref name="id"/> with <paramref name="data"/>: the hotbar's, else swapped in from the pack.</summary>
    private void InHand(ItemId id, string? data)
    {
        for (int i = 0; i < _inventory.Capacity; i++)
        {
            var s = _inventory[i];
            if (s.IsEmpty || s.Id != id || s.Data != data) continue;
            if (Inventory.IsHotbar(i)) _inventory.Select(i);
            else _inventory.SwapWithHotbar(i, _inventory.Selected);
            return;
        }
    }

    /// <summary>A copy of the picked-up item sucked into the player's hand, spinning and shrinking.</summary>
    private void FlyToHand(FootPlayer player, MeshInstance3D visual)
    {
        var ghost = new MeshInstance3D
        {
            Name = "PickedUp", Mesh = visual.Mesh, MaterialOverride = visual.MaterialOverride, TopLevel = true,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(ghost);
        var start = visual.GlobalTransform;
        var turn = start.Basis.GetRotationQuaternion();
        ghost.GlobalTransform = start;
        var tween = ghost.CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!IsInstanceValid(player)) return;
            var hand = player.GlobalPosition + Vector3.Up * 1.15f;
            float e = t * t;
            var at = start.Origin.Lerp(hand, e) + Vector3.Up * (Mathf.Sin(t * Mathf.Pi) * 0.35f);
            var basis = new Basis(turn) * new Basis(Vector3.Up, t * 5f);
            ghost.GlobalTransform = new Transform3D(basis.Scaled(start.Basis.Scale * Mathf.Lerp(1f, 0.2f, e)), at);
        }), 0f, 1f, 0.26f);
        tween.TweenCallback(Callable.From(ghost.QueueFree));
    }

    /// <summary>A gun's kick: the viewmodel jolts, the view punches up a few degrees, a shotgun's action cycles.</summary>
    private static void Recoil(FootPlayer player, WeaponDef weapon)
    {
        bool shotgun = weapon.Id == ItemId.Shotgun;
        var family = Fass90.Family(weapon.Id);   // a Fass 90 kicks like its family's gun
        if (player.GetNodeOrNull<HeldItemVisual>("HeldItem") is { } v)
        {
            v.Kick = 1f;
            v.Recoil = shotgun || family == ItemId.HuntingRifle ? 1f : 0.45f;
            if (shotgun) v.Pump();
        }
        player.Punch(Mathf.DegToRad(family switch { ItemId.Shotgun => 4.5f, ItemId.HuntingRifle => 5f, ItemId.Pistol => 2.5f, _ => 1.4f }));
    }

    /// <summary>The crosshair's and the photo's view rays: one query, reused (#221).</summary>
    private static readonly Core.RayQuery AimRay = new();

    /// <summary>
    /// Where a shot from <paramref name="player"/> starts and goes. It leaves the EYE: in third
    /// person the camera is ~3 m behind and to the side, so the camera's ray finds what the
    /// crosshair is on and the barrel aims from the eye at that point.
    /// </summary>
    public static (Vector3 Eye, Vector3 Aim) AimFrom(FootPlayer player, float range)
    {
        // VR: a weapon goes where the hand holding it points
        if (XR.XrSession.ItemHand is { } hand && Weapons.Get((ItemId)player.HeldItemId) != null)
            return (hand.Origin, -hand.Basis.Z.Normalized());
        var cam = player.Camera;
        var eye = player.EyePosition;
        var look = -cam.GlobalTransform.Basis.Z;
        var aim = look;
        if (!player.IsFirstPerson && !player.ScopeView)
        {
            var start = cam.GlobalPosition + look * Mathf.Max(0f, (eye - cam.GlobalPosition).Dot(look));
            var end = start + look * (range + 10f);
            var ray = AimRay.Cast(player.GetWorld3D().DirectSpaceState, start, end, uint.MaxValue, player.SelfExclude);
            var point = ray.Count > 0 ? ray["position"].AsVector3() : end;
            if (point.DistanceTo(eye) > 1f) aim = (point - eye).Normalized();
        }
        return (eye, aim);
    }

    /// <summary>
    /// A shot: heard and seen by everyone near (an item event, this player included), traced
    /// against the other players, and for the shotgun against the birds.
    /// </summary>
    private void Shoot(FootPlayer player, WeaponDef weapon)
    {
        var (eye, aim) = AimFrom(player, weapon.Range);
        if (ItemEvents.Instance is { } events)
            events.Send(ItemEventKind.Shot, ItemEvents.MuzzleOf(player, aim, weapon.Id), aim, ((int)weapon.Id).ToString(System.Globalization.CultureInfo.InvariantCulture));
        else
        {
            // a probe world without the event node: a plain sound
            var (stream, pitch, db) = SfxSynth.Shotgun.Pick(SfxRng);
            Play(stream, pitch * weapon.Pitch);
        }
        PlayerHits.Shoot(player, eye, aim, weapon, Bloom(weapon));
        // a shot that meets a built piece first chips it (#274)
        Build.BuildTool.TryHit(player, eye, aim, weapon);
        // a shot through a supply crate breaks it open (#198)
        BattleRoyale.BrCrates.Instance?.TryBreak(eye, aim, weapon.Range);
        if (weapon.Id == ItemId.Shotgun) Fire?.Invoke(player, eye, aim);
    }

    internal static void Kick(FootPlayer player)
    {
        if (player.GetNodeOrNull<HeldItemVisual>("HeldItem") is { } v) v.Kick = 1f;
    }

    /// <summary>
    /// Takes the picture the viewfinder frames (<see cref="PhotoCapture"/>: rendered from the eye
    /// at the focal length, no HUD, no held item), saves the full frame to <c>user://photos/</c>
    /// and prints the Polaroid. Only called with the camera at the eye (see <see cref="UseSlot"/>).
    /// </summary>
    private async void TakePhoto(FootPlayer player)
    {
        _capturing = true;
        string path = "";
        string? photo = null;
        try
        {
            var image = await PhotoCapture.Render(this, player.Camera, FovFromFocal(_focalMm));
            DirAccess.MakeDirRecursiveAbsolute("user://photos");
            path = $"user://photos/photo_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
            image.SavePng(path);
            // the Polaroid print: square crop on the white card, named by its hash, with where and when
            if (IsInstanceValid(player))
            {
                var (e, n) = _origin.ToLv95(player.GlobalPosition);
                // by a birthday cake (#1423), the birthday frame
                bool party = Occasions.Birthdays.BirthdayService.Instance?.CakeNear(player.GlobalPosition) == true;
                photo = PhotoStore.Save(image, e, n, player.GlobalPosition.Y, _focalMm, path,
                    Adventure.Rewards.RewardPhotos.SpotFor(player, player.Camera, FovFromFocal(_focalMm)), party);
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"[items] photo failed: {e.Message}");
        }

        _capturing = false;
        if (!IsInstanceValid(player)) return;
        // the flash others see (and a light pulse here) — after the capture, not in it
        var look = -player.Camera.GlobalTransform.Basis.Z;
        ItemEvents.Instance?.Send(ItemEventKind.PhotoFlash, ItemEvents.MuzzleOf(player, look, 0.1f), look, path);
        Kick(player);
        Play(SfxSynth.Tick, 0.6f);
        _ui.Flash();
        if (photo == null)
        {
            _ui.Toast("Photo failed.");
            return;
        }
        // a photo spot framed, an animal in the frame (#1227): the server judges the view
        Adventure.Rewards.RewardPhotos.Report(player, player.Camera, FovFromFocal(_focalMm));
        // two frames for a camera lowered right after the shot to be drawn again, so the print
        // comes out of it
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(player)) StartDevelop(player, photo);
    }

    // ------------------------------------------------------------------------------------
    // the Polaroid: printing, sticking, taking back
    // ------------------------------------------------------------------------------------

    /// <summary>
    /// The print comes out: from the bottom of the camera when it is on screen in first person,
    /// else as a card rising at the bottom of the screen (the camera is at the eye then). It
    /// develops over <see cref="DevelopSeconds"/>, then goes in the pack. Film is unlimited.
    /// </summary>
    private void StartDevelop(FootPlayer player, string photo)
    {
        if (_developing != null) FinishDevelop();   // a quick second shot: the first is done
        var tex = PhotoStore.Texture(photo) ?? PhotoVisuals.Blank;
        _developing = photo;
        _developT = 0f;
        _develop3D = PhotoVisuals.Developing3D(tex);
        var visual = player.GetNodeOrNull<HeldItemVisual>("HeldItem");
        if (visual == null || !visual.ShowPrint(_develop3D)) _photoUi.StartDevelop(tex);
        Play(SfxSynth.Whoosh, 2.2f);   // the motor pushing the print out
    }

    private void UpdateDevelop(float dt)
    {
        if (_developing == null) return;
        _developT += dt;
        float t = Mathf.Clamp(_developT / DevelopSeconds, 0f, 1f);
        _develop3D?.SetShaderParameter("develop", t);
        _photoUi.SetDevelop(t);
        if (_developT >= DevelopSeconds + 0.3f) FinishDevelop();
    }

    private void FinishDevelop()
    {
        if (_developing is not { } photo) return;
        _developing = null;
        _photoUi.EndDevelop();
        if (CurrentPlayer()?.GetNodeOrNull<HeldItemVisual>("HeldItem") is { } v) v.HidePrint();
        if (_inventory.Room(ItemId.Photo, photo) < 1)
        {
            if (Give(new ItemStack(ItemId.Photo, 1, photo)) > 0) _ui.Toast("Pack full: the photo is only in your album.");
        }
        else
        {
            Give(new ItemStack(ItemId.Photo, 1, photo));
            Play(SfxSynth.Chime, 1.5f);
            _ui.Toast("Photo developed: in your pack.");
        }
        Printed?.Invoke(photo);
    }

    /// <summary>What Aim + Use would do with a photo right now: stick it at <c>At</c>, or take back placed photo <c>PhotoId</c>.</summary>
    private (Transform3D? At, long? PhotoId, string? Why) StickTarget(FootPlayer player)
    {
        var camera = player.Camera;
        var from = camera.GlobalPosition;
        var forward = -camera.GlobalTransform.Basis.Z;
        float reach = PlaceReach + from.DistanceTo(player.GlobalPosition + Vector3.Up * 1.6f);
        var hit = AimRay.Cast(player.GetWorld3D().DirectSpaceState, from, from + forward * reach, uint.MaxValue, player.SelfExclude);
        if (hit.Count == 0) return (null, null, "Nothing in reach to stick it on.");
        if (PlacedObjects.IdOf(hit["collider"].AsGodotObject() as Node) is long id
            && PlacedObjects.Instance?.All.TryGetValue(id, out var o) == true && o.Kind == PlacedKind.Photo)
            return (null, id, null);
        var point = hit["position"].AsVector3();
        if (point.DistanceTo(player.GlobalPosition) > PlaceReach) return (null, null, "Too far away.");
        return (PhotoVisuals.StickTransform(point, hit["normal"].AsVector3(), forward), null, null);
    }

    /// <summary>Aim + Use with a photo: sticks it where you look, or takes back the stuck photo you look at.</summary>
    public void StickOrPickUpPhoto(FootPlayer player, int slot)
    {
        if (PlacedObjects.Instance is not { } placed) return;
        var target = StickTarget(player);
        if (target.PhotoId is long id)
        {
            PickUpPhoto(id);
            return;
        }
        if (target.At is not { } at)
        {
            _ui.Toast(target.Why ?? "Cannot stick it there.");
            return;
        }
        var stack = _inventory[slot];
        if (stack.Id != ItemId.Photo || !PhotoStore.IsValidId(stack.Data) || !PhotoStore.Has(stack.Data!))
        {
            _ui.Toast("This print has no image to stick.");
            return;
        }
        // the image goes to the server first, so the others can fetch it once the photo is up
        PhotoTransfer.Instance?.Upload(stack.Data!);
        _inventory.TakeOne(slot);
        Kick(player);
        placed.RequestPlace(PlacedKind.Photo, at, stack.Data!, r =>
        {
            if (!r.Ok)
            {
                Give(stack with { Count = 1 });   // refused: the print comes back
                _ui.Toast($"Cannot stick it here: {r.Refused}");
                return;
            }
            Play(SfxSynth.Tick, 1.8f);
            _ui.Toast("Photo stuck. Use on it with an empty hand to take it back.");
        });
    }

    /// <summary>Takes a stuck photo back into the pack (the server only lets its owner).</summary>
    public void PickUpPhoto(long id)
    {
        if (PlacedObjects.Instance is not { } placed || !placed.All.TryGetValue(id, out var o)) return;
        placed.RequestRemove(id, r =>
        {
            if (!r.Ok)
            {
                _ui.Toast($"Cannot take it: {r.Refused}");
                return;
            }
            if (_inventory.Room(ItemId.Photo, o.Payload) >= 1) _ui.Toast("Photo taken back.");
            Give(new ItemStack(ItemId.Photo, 1, o.Payload));
            Play(SfxSynth.Whoosh, 1.6f);
        });
    }

    /// <summary>A see-through card where the held photo would stick, while Aim is held; null hides it.</summary>
    private void ShowGhost(Transform3D? at)
    {
        if (at == null)
        {
            if (_ghost != null && IsInstanceValid(_ghost)) _ghost.Visible = false;
            return;
        }
        if (_ghost == null || !IsInstanceValid(_ghost))
        {
            _ghost = new MeshInstance3D
            {
                Name = "PhotoGhost", TopLevel = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_ghost);
        }
        var tex = PhotoStore.Texture(_inventory.Held.Data) ?? PhotoVisuals.Blank;
        if (_ghost.MaterialOverride is not StandardMaterial3D m || m.AlbedoTexture != tex)
            _ghost.MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = tex, AlbedoColor = new Color(1, 1, 1, 0.55f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            };
        _ghost.Mesh = PhotoVisuals.MeshFor(at.Value);   // a poster on a wall, a Polaroid on the ground
        _ghost.GlobalTransform = at.Value;
        _ghost.Visible = true;
    }

    /// <summary>
    /// Plants a flag where the view meets the ground (the ghost shows the spot), or — if the view
    /// meets a planted flag — takes it back. Placing only on ground flat enough to stand on. Both are
    /// a short stroke: the flag is raised and stabbed down (the request goes out at the stab), or
    /// reached down for and pulled up. Planted flags are <see cref="PlacedObjects"/>: the server
    /// keeps and saves them, so the flag leaves the pack at the stab and comes back if refused.
    /// </summary>
    /// <summary>
    /// Use with a placeable in hand (<see cref="Placeables"/>): places it where <see cref="FlagGhost.Aim(FootPlayer, Placeable?)"/>
    /// says, or takes back the placed one of its kind it points at. The item leaves the pack at once
    /// and comes back if the server says no.
    /// </summary>
    private async void PlaceOrPickUp(FootPlayer player, int slot)
    {
        if (_planting || PlacedObjects.Instance is not { } placed || Placeables.ForItem(_inventory[slot].Id) is not { } spec) return;
        var aim = FlagGhost.Aim(player, spec);
        if (aim.Kind == FlagAimKind.None)
        {
            _ui.Toast(aim.Reason);
            return;
        }

        if (aim.Kind == FlagAimKind.PickUp)
        {
            TakeBack(player, aim);
            return;
        }

        if (!aim.Valid)
        {
            _ui.Toast(aim.Reason);
            return;
        }

        var at = new Transform3D(new Basis(Vector3.Up, aim.Yaw), aim.Point);
        await Stroke(player, raise: spec.Raise, () =>
        {
            if (_inventory[slot].Id != spec.Item) return;   // swapped away during the raise
            _inventory.TakeOne(slot);
            Kick(player);
            placed.RequestPlace(spec.Kind, at, "", r =>
            {
                if (!r.Ok)
                {
                    Give(new ItemStack(spec.Item, 1));   // the server said no: the item comes back
                    _ui.Toast($"Cannot put it here: {r.Refused}");
                    return;
                }
                _ui.Toast(spec.Done);
            });
        });
    }

    /// <summary>
    /// Opens a birthday gift (#1423): the party hat, the year's collectible (<see cref="ItemDefs.BirthdayCollectibles"/>), a cake, the
    /// rockets and the cash, into the pack (what does not fit falls at your feet); confetti for everyone near.
    /// </summary>
    private void OpenGift(FootPlayer player, int slot)
    {
        var stack = _inventory[slot];
        if (stack.Id != ItemId.BirthdayGift) return;
        int year = int.TryParse(stack.Data, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int y)
            ? y : Core.Calendar.Today.Year;
        _inventory.TakeOne(slot);
        var hat = ItemDefs.BirthdayCollectibles[Occasions.Birthdays.BirthdayRules.CollectibleIndex(year, ItemDefs.BirthdayCollectibles.Length)];
        Give(new ItemStack(hat, 1));
        Give(new ItemStack(ItemId.PartyHat, 1));
        Give(new ItemStack(ItemId.BirthdayCake, 1));
        Give(new ItemStack(ItemId.BirthdayRocket, Occasions.Birthdays.BirthdayRules.ShowsPerDay));
        _inventory.Add(ItemId.Francs, Occasions.Birthdays.BirthdayRules.GiftCash);
        Kick(player);
        ItemEvents.Instance?.Send(ItemEventKind.BirthdayWish, player.GlobalPosition + Vector3.Up * 1.9f, Vector3.Zero, "gift");
        _ui.Toast($"You unwrap your gift: a {ItemDefs.Get(hat)?.Name.ToLowerInvariant()} ({year}'s collectible), a party hat, a cake, "
            + $"{Occasions.Birthdays.BirthdayRules.ShowsPerDay} rockets and CHF {Occasions.Birthdays.BirthdayRules.GiftCash}.");
    }

    /// <summary>Takes back a placed object (<paramref name="aim"/> is a pick-up): the flag or the bench comes back to the pack, a fire is spent.</summary>
    private async void TakeBack(FootPlayer player, FlagAim aim)
    {
        if (_planting || PlacedObjects.Instance is not { } placed || !placed.All.TryGetValue(aim.Id, out var o)) return;
        string verb = Placeables.TakeVerb(o);
        await Stroke(player, raise: false, () => placed.RequestRemove(aim.Id, r =>
        {
            if (!r.Ok)
            {
                _ui.Toast($"Cannot {verb}: {r.Refused}");
                return;
            }
            var refund = Placeables.Refund(o.Kind);
            if (refund != ItemId.None)
            {
                if (_inventory.Room(refund) >= 1) _ui.Toast($"{ItemDefs.Get(refund)?.Name} picked up.");
                Give(new ItemStack(refund, 1));
            }
            else _ui.Toast(verb == "put it out" ? "Fire put out." : "Ashes cleared.");
            Play(SfxSynth.Whoosh, 1.3f);
        }));
    }

    private bool _planting, _raiseFlag;

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    /// <summary>
    /// The plant / pull-up stroke, timed here rather than in the viewmodel (which does not run in third
    /// person): <c>ItemAction = 2</c> for its whole length makes every peer pose the Plant arms.
    /// <paramref name="raise"/>: lift the flag, then stab (<paramref name="onPeak"/> at the stab);
    /// otherwise reach down and pull up (<paramref name="onPeak"/> when the hands close on the pole).
    /// </summary>
    private async Task Stroke(FootPlayer player, bool raise, Action onPeak)
    {
        _planting = true;
        try
        {
            var visual = player.GetNodeOrNull<HeldItemVisual>("HeldItem");
            if (raise)
            {
                _raiseFlag = true;
                await Wait(0.45);   // long enough for remote peers to ease into the Plant arms before the stab
                if (!IsInstanceValid(player)) return;
                visual?.PlayOneShot(ViewPose.Plant, 0.12f, 0.1f, 0.3f);
                await Wait(0.12);
                _raiseFlag = false;
            }
            else
            {
                visual?.PlayOneShot(ViewPose.Plant, 0.25f, 0.05f, 0.3f);
                await Wait(0.25);
            }
            onPeak();
            await Wait(raise ? 0.4 : 0.35);
        }
        finally
        {
            _raiseFlag = false;
            _planting = false;
        }
    }

    /// <summary>The same numbers in the short lines that fit the device's own screen.</summary>
    private string GpsScreen(FootPlayer player)
    {
        var p = player.GlobalPosition;
        var (e, n) = _origin.ToLv95(p);
        int bearing = GpsBearing(player);
        string[] points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        string point = points[(int)Mathf.Round(bearing / 45f) % 8];
        return $"E {e:# ### ###}\nN {n:# ### ###}\n{p.Y:F0} m\n{bearing:000}° {point}";
    }

    /// <summary>LV95 position, altitude and compass heading — what a hiking GPS shows.</summary>
    private string GpsReadout(FootPlayer player)
    {
        var p = player.GlobalPosition;
        var (e, n) = _origin.ToLv95(p);
        int bearing = GpsBearing(player);
        string[] points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        string point = points[(int)Mathf.Round(bearing / 45f) % 8];
        return $"E {e:# ### ###}   N {n:# ### ###}\n{p.Y:F0} m   {bearing:000}° {point}";
    }

    private TrueNorth.Near _gpsNorth;

    /// <summary>
    /// The camera's compass bearing from true north at the player (#1504), not the world's −Z; whole degrees as an
    /// int (formatting a float −0.0 prints "−000").
    /// </summary>
    private int GpsBearing(FootPlayer player)
    {
        var f = -player.Camera.GlobalTransform.Basis.Z;
        float north = _gpsNorth.World(_origin.Frame, player.GlobalPosition);
        return Mathf.PosMod(Mathf.RoundToInt(Mathf.RadToDeg(Mathf.Atan2(f.X, -f.Z) - north)), 360);
    }
}
