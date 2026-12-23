using Godot;
using UnitSport.Player;

namespace UnitSport.XR;

/// <summary>
/// The Touch controllers replayed as a gamepad, so every <see cref="Core.PlayerInput"/> action
/// (all bound for "any pad") works in VR without a second input path through the game.
///
/// <para>
/// Layout (docs/notes/xr/controls.md):
/// left stick = left stick, walking where the head looks on foot; A B X Y = A B X Y;
/// left stick click = L3 (sprint); right stick on foot: left/right = snap turn (<see cref="XrRig"/>),
/// up = D-pad up, down = D-pad right; mounted: the D-pad, each way its own (#436);
/// right stick click = R3, held = recentre.
/// Triggers are the triggers when mounted (throttle, brake) and the shoulders on foot (use and
/// aim an item, the way a hand would); the grips are the shoulders. The left menu button is
/// Start, held it is Back (the inventory).
/// </para>
/// </summary>
internal sealed class XrPad
{
    /// <summary>
    /// The OpenXR action names every hand reads each frame, made once: a string there became a new
    /// <see cref="StringName"/> on every read (#1112, docs/notes/general/perf-no-per-frame-allocations.md).
    /// </summary>
    internal static class Inputs
    {
        public static readonly StringName Primary = "primary", PrimaryClick = "primary_click", Trigger = "trigger",
            Grip = "grip", AxButton = "ax_button", ByButton = "by_button", MenuButton = "menu_button";
    }

    /// <summary>A device number no real pad gets; the bindings listen to every device.</summary>
    private const int Device = 7;
    /// <summary>The virtual pad's device id, so other readers can tell it from a real pad.</summary>
    public const int DeviceId = Device;
    private const float MenuHold = 0.5f;
    /// <summary>The head this far below where it was calibrated, on foot, is a crouch: the slide / dive (#437), m.</summary>
    private const float CrouchDrop = 0.35f;

    private readonly XRController3D _left, _right;
    private readonly Dictionary<JoyAxis, float> _axes = new();
    private readonly Dictionary<JoyButton, bool> _buttons = new();
    private readonly HashSet<JoyButton> _pulses = new();

    private float _menuHeld;
    private bool _menuLong;
    private bool _r3Was;
    private bool _dpadUpWas, _dpadDownWas, _dpadLeftWas, _dpadRightWas;

    /// <summary>The teleport arc is up (#439): the left stick aims it and does not walk.</summary>
    public bool SuppressMove { get; set; }

    /// <summary>The right stick and A belong to a menu in the world this frame (the wrist ring, #1097): not the pad's.</summary>
    public bool SuppressRight { get; set; }

    /// <summary>The arms flying (#438, <see cref="XrRig"/>): added to the left stick, up +y.</summary>
    public Vector2 BodyStick { get; set; }

    /// <summary>Set by the rig while the right stick is held for a recentre: R3 is not sent then.</summary>
    public bool RecentreHeld { get; set; }

    /// <summary>Set by the hands (#243) while a grip holds the wheel or worked a door: it is not a shoulder then.</summary>
    public bool LeftGripBusy { get; set; }
    public bool RightGripBusy { get; set; }

    public XrPad(XRController3D left, XRController3D right)
    {
        _left = left;
        _right = right;
    }

    /// <param name="calibrated">The head in the anchor's frame, for walking where you look.</param>
    /// <param name="uiActive">A hand is pointing at the UI panel: its trigger is a click, not a pull.</param>
    /// <param name="uiLeft">That hand is the left one (the right otherwise).</param>
    public void Update(FootPlayer? player, Transform3D calibrated, bool uiActive, bool uiLeft, float dt)
    {
        // pulses (a tap of R3, a long menu press) go up the frame after they went down, so the
        // action is seen pressed for at least one frame
        foreach (var b in _pulses) Button(b, false);
        _pulses.Clear();

        // at a crane's controls (#618) the sticks are its levers, as when mounted
        bool crane = player?.CraneWorking == true;
        bool onFoot = player == null || player.Ride == RideKind.OnFoot && player.RidingWith == 0 && !crane;
        // the pigeon (#217) drops on the right trigger, like using an item on foot; it flaps on A
        bool shoulders = onFoot || player?.Ride == RideKind.Pigeon;
        // the triggers change role on mounting: the prompts name them again (#435)
        if (shoulders != TriggersAsShoulders)
        {
            TriggersAsShoulders = shoulders;
            Core.PlayerInput.HintsChanged();
        }

        // --- left stick: on foot, forward is where the head looks, not where the body faces ---
        var stick = SuppressMove ? Vector2.Zero : (_left.GetVector2(XrPad.Inputs.Primary) + BodyStick).LimitLength(1f);
        if (onFoot && player != null)
        {
            float yaw = XrRig.YawOf(calibrated.Basis);
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            stick = new Vector2(stick.X * c - stick.Y * s, stick.X * s + stick.Y * c);
        }
        Axis(JoyAxis.LeftX, stick.X);
        Axis(JoyAxis.LeftY, -stick.Y);

        // --- triggers and grips ---
        float lt = uiActive && uiLeft ? 0f : _left.GetFloat(XrPad.Inputs.Trigger), rt = uiActive && !uiLeft ? 0f : _right.GetFloat(XrPad.Inputs.Trigger);
        float lg = LeftGripBusy ? 0f : _left.GetFloat(XrPad.Inputs.Grip), rg = RightGripBusy ? 0f : _right.GetFloat(XrPad.Inputs.Grip);
        if (shoulders)
        {
            Axis(JoyAxis.TriggerLeft, 0f);
            Axis(JoyAxis.TriggerRight, 0f);
            // the grips grab on foot (XrHands, #437): use and aim are the triggers' alone
            Button(JoyButton.LeftShoulder, lt > 0.6f);
            Button(JoyButton.RightShoulder, rt > 0.6f);
        }
        else
        {
            Axis(JoyAxis.TriggerLeft, lt);
            Axis(JoyAxis.TriggerRight, rt);
            Button(JoyButton.LeftShoulder, lg > 0.6f);
            Button(JoyButton.RightShoulder, rg > 0.6f);
        }

        // --- face buttons ---
        Button(JoyButton.A, !SuppressRight && _right.IsButtonPressed(XrPad.Inputs.AxButton));
        // crouching for real slides (running) or dives (swimming), like B (#437); not while a menu
        // is open, where B is back
        bool crouched = onFoot && player != null && calibrated.Origin.Y < -CrouchDrop
                        && Core.MouseCapture.Mode == Input.MouseModeEnum.Captured;
        RealCrouch = crouched;
        RightB = _right.IsButtonPressed(XrPad.Inputs.ByButton);
        Button(JoyButton.B, RightB || crouched);
        Button(JoyButton.X, _left.IsButtonPressed(XrPad.Inputs.AxButton));
        Button(JoyButton.Y, _left.IsButtonPressed(XrPad.Inputs.ByButton));
        Button(JoyButton.LeftStick, _left.IsButtonPressed(XrPad.Inputs.PrimaryClick));

        // --- right stick: on foot, up / down are the two D-pad directions that matter most (left /
        // right snap-turn, XrRig); mounted, where the head is the look, it is the whole D-pad (#436):
        // up engine, right lights, left roof / horn / couple / speedbrake, down tune ---
        var r = SuppressRight ? Vector2.Zero : _right.GetVector2(XrPad.Inputs.Primary);
        // the stronger axis only, so a diagonal never presses two directions
        bool vertical = Mathf.Abs(r.Y) >= Mathf.Abs(r.X);
        // a crane's hoist is the right stick's Y (#618): back raises, as on a pad; ← stays the hook (couple)
        Axis(JoyAxis.RightY, crane ? -r.Y : 0f);
        // at a held range lane (#2498) the stick is the sights' four clicks, the whole D-pad as when mounted, and nothing turns
        bool lane = ShootingRange.RangeSession.Held;
        bool wide = !shoulders || lane;
        bool up = Hysteresis(vertical && !crane ? r.Y : 0f, ref _dpadUpWas), down = Hysteresis(vertical && !crane ? -r.Y : 0f, ref _dpadDownWas);
        bool left = Hysteresis(!wide || vertical ? 0f : -r.X, ref _dpadLeftWas);
        bool right = Hysteresis(!wide || vertical ? 0f : r.X, ref _dpadRightWas);
        Button(JoyButton.DpadUp, up);
        // a list open beside the view (#2342) is stepped by the stick both ways: down is D-pad down then, not the next item
        bool list = Ui.SidePicker.AnyOpen;
        Button(JoyButton.DpadDown, (wide || list) && down);
        Button(JoyButton.DpadLeft, left);
        Button(JoyButton.DpadRight, shoulders && !lane ? down && !list : right);

        // --- R3: a tap is the view switch; a hold belongs to the rig's recentre ---
        bool r3 = _right.IsButtonPressed(XrPad.Inputs.PrimaryClick);
        if (_r3Was && !r3 && !RecentreHeld) Pulse(JoyButton.RightStick);
        _r3Was = r3;

        // --- menu: tap = Start, hold = Back ---
        if (_left.IsButtonPressed(XrPad.Inputs.MenuButton))
        {
            _menuHeld += dt;
            if (_menuHeld > MenuHold && !_menuLong)
            {
                Pulse(JoyButton.Back);
                _menuLong = true;
            }
        }
        else
        {
            if (_menuHeld > 0f && !_menuLong) Pulse(JoyButton.Start);
            _menuHeld = 0f;
            _menuLong = false;
        }
    }

    /// <summary>
    /// The triggers act as the shoulders (on foot, the pigeon) rather than as the triggers
    /// (mounted). Read by <see cref="Control"/>, which names what the prompts show.
    /// </summary>
    public static bool TriggersAsShoulders { get; private set; } = true;

    /// <summary>
    /// The head is down in a real crouch (it also sends B). A fist fight (#495) crouches on it and
    /// guards on <see cref="RightB"/> alone, since there B is the guard and the crouch is the body's.
    /// </summary>
    public static bool RealCrouch { get; private set; }

    /// <summary>The right controller's B button itself, without the real crouch folded in.</summary>
    public static bool RightB { get; private set; }

    /// <summary>
    /// Names controls as in another context for a moment (the controls overlay lists the vehicle
    /// groups as mounted while you stand): sets <see cref="TriggersAsShoulders"/>, returns what it was.
    /// </summary>
    public static bool AssumeShoulders(bool shoulders)
    {
        bool was = TriggersAsShoulders;
        TriggersAsShoulders = shoulders;
        return was;
    }

    /// <summary>
    /// The controller input that <see cref="Update"/> replays as this pad event, right now; null
    /// when none does (D-pad ← / ↓ on foot, Guide, the triggers' axes on foot). The reverse of the layout
    /// above (#435): change the two together.
    /// </summary>
    public static XrControl? Control(InputEvent e) => e switch
    {
        InputEventJoypadButton b => b.ButtonIndex switch
        {
            JoyButton.A => XrControl.A,
            JoyButton.B => XrControl.B,
            JoyButton.X => XrControl.X,
            JoyButton.Y => XrControl.Y,
            // on foot the trigger and the grip both press the shoulder; the trigger is the one to name
            JoyButton.LeftShoulder => TriggersAsShoulders ? XrControl.LeftTrigger : XrControl.LeftGrip,
            JoyButton.RightShoulder => TriggersAsShoulders ? XrControl.RightTrigger : XrControl.RightGrip,
            JoyButton.LeftStick => XrControl.LeftStickClick,
            JoyButton.RightStick => XrControl.RightStickClick,
            JoyButton.DpadUp => XrControl.RightStickUp,
            JoyButton.DpadRight => TriggersAsShoulders && !ShootingRange.RangeSession.Held ? XrControl.RightStickDown : XrControl.RightStickRight,
            JoyButton.DpadDown when !TriggersAsShoulders || ShootingRange.RangeSession.Held || Ui.SidePicker.AnyOpen => XrControl.RightStickDown,
            JoyButton.DpadLeft when !TriggersAsShoulders || ShootingRange.RangeSession.Held => XrControl.RightStickLeft,
            JoyButton.Start => XrControl.Menu,
            JoyButton.Back => XrControl.MenuHold,
            _ => null,
        },
        InputEventJoypadMotion m => m.Axis switch
        {
            JoyAxis.LeftX or JoyAxis.LeftY => XrControl.LeftStick,
            JoyAxis.RightX or JoyAxis.RightY => XrControl.RightStick,
            JoyAxis.TriggerLeft when !TriggersAsShoulders => XrControl.LeftTrigger,
            JoyAxis.TriggerRight when !TriggersAsShoulders => XrControl.RightTrigger,
            _ => null,
        },
        _ => null,
    };

    /// <summary>
    /// Presses <paramref name="action"/> for one frame, as a key would: for the hands and the wrist
    /// menu, whose gestures are actions with no pad button of their own.
    /// </summary>
    /// <summary>Holds <paramref name="action"/> down, or lets it go: for a gesture that lasts (#489).</summary>
    public static void Press(string action, bool on) =>
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = on, Strength = on ? 1f : 0f });

    public static void Tap(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        Callable.From(() => Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false })).CallDeferred();
    }

    private static bool Hysteresis(float v, ref bool was) => was = was ? v > 0.4f : v > 0.75f;

    private void Pulse(JoyButton b)
    {
        Button(b, true);
        _pulses.Add(b);
    }

    private void Axis(JoyAxis axis, float value)
    {
        value = Mathf.Clamp(value, -1f, 1f);
        if (_axes.TryGetValue(axis, out float was) && Mathf.Abs(was - value) < 0.004f) return;
        _axes[axis] = value;
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = Device, Axis = axis, AxisValue = value });
    }

    private void Button(JoyButton button, bool pressed)
    {
        if (_buttons.TryGetValue(button, out bool was) && was == pressed) return;
        _buttons[button] = pressed;
        Input.ParseInputEvent(new InputEventJoypadButton
        {
            Device = Device,
            ButtonIndex = button,
            Pressed = pressed,
        });
    }
}
