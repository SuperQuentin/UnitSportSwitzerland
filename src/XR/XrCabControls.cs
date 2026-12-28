using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.XR;

/// <summary>
/// The cab's and the cockpit's controls by hand (#438): knobs placed round the driver's eye that a
/// VR hand grips, pushes or pokes, each pressing the action its key does, so the game learns no
/// second way in.
///
/// <para>
/// Kinds: a <b>spring</b> lever taps an action a notch at a time as it is pushed or pulled along
/// its axis and springs back when let go (flaps, speedbrake, retarder, a sequential gear lever,
/// the landing gear); a <b>hold</b> lever holds its action while pushed (trim, the whistle cord); a
/// <b>gate</b> is an H-pattern gear lever, the gate it sits in being the gear; a <b>poke</b> is a
/// button the controller's tip presses (bus kneel and sign, autopilot, parking brake, radio).
/// </para>
///
/// <para>
/// Places are in the driver's eye frame (x right, y up, −z ahead), the frame the rig puts the
/// calibrated head at, so they sit at hand whatever the cab: an approximation of each dash, not
/// its drawn switches. The knobs are drawn in the headset only.
/// </para>
/// </summary>
internal sealed partial class XrCabControls : Node3D
{
    private enum Kind { Spring, Hold, Gate, Poke }

    private sealed class Control
    {
        public required Kind Kind;
        public required Vector3 At;
        public Vector3 Axis = Vector3.Back;
        /// <summary>Spring / hold: pushed along +Axis. Poke: the press. Gate: unused.</summary>
        public string? Plus;
        /// <summary>Spring / hold: pulled along −Axis.</summary>
        public string? Minus;
        /// <summary>Spring: one notch, m.</summary>
        public float Step = 0.05f;
        public MeshInstance3D Knob = null!;
        public bool Armed = true;
    }

    private sealed class Grab
    {
        public Control? Held;
        public Vector3 Start, Now;
        public int Notch;
        public string? Holding;
        public int Gate = -2;
        public bool Closed;
    }

    private const float GripReach = 0.09f, PokeReach = 0.035f, PokeRearm = 0.07f;
    /// <summary>The gate pitch across an H-pattern, and how far forward or back is in a gear, m.</summary>
    private const float GateAcross = 0.06f, GateThrow = 0.05f;

    private readonly XRController3D _left, _right;
    private readonly Grab _l = new(), _r = new();
    private readonly List<Control> _controls = new();
    private string _context = "";
    private StandardMaterial3D? _knobMat, _pokeMat;

    public XrCabControls(XRController3D left, XRController3D right)
    {
        _left = left;
        _right = right;
        Name = "CabControls";
        TopLevel = true;
    }

    /// <summary>A grip that holds a cab control: not also a shoulder, nor a hand grab.</summary>
    public bool LeftHeld => _l.Held != null;
    public bool RightHeld => _r.Held != null;

    /// <param name="eye">The driver's eye in the world, the vehicle's frame (<see cref="XrRig"/>'s anchor before the head is written back).</param>
    public void Update(FootPlayer? player, Transform3D eye)
    {
        // --xrcab truck-h-bus|truck-seq|car|airliner|steamer: that cab's controls round any view, for checks
        string context = Forced ?? ContextOf(player);
        if (context != _context) Build(context, player);
        if (_controls.Count == 0) return;

        Hand(_left, _l, eye);
        Hand(_right, _r, eye);
        foreach (var c in _controls)
        {
            // a held lever shows where the hand has it; anything else sits at rest
            var at = _l.Held == c ? Moved(c, _l) : _r.Held == c ? Moved(c, _r) : c.At;
            c.Knob.GlobalTransform = new Transform3D(eye.Basis, eye * at);
        }
    }

    // ---- which controls ----------------------------------------------------------------------

    private static readonly string? Forced = CmdArgs.Value("--xrcab", notFlag: true);

    private static string ContextOf(FootPlayer? p)
    {
        if (p == null || p.RidingWith != 0 || !XrSession.Active) return "";
        // a tower crane's cab (#618): no ride at all, the player is carried in it
        if (p.CraneInCab) return "crane";
        return p.Vehicle switch
        {
            Truck t when p.InCockpit => (t.EffectiveMode is HeavyShift.HPattern or HeavyShift.HPatternSplitter ? "truck-h" : "truck-seq")
                                        // a farm machine (#494) has the bus's two pokes: kneel lowers its implement, destination its auger or delivery
                                        + (t.IsBus || t.Spec.Farm ? "-bus" : "") + (t.Spec.Body is TruckBody.Tipper or TruckBody.Mixer or TruckBody.Blade ? "-work" : t.Spec.Body == TruckBody.Monitor ? "-water" : ""),
            Car when p.InCockpit => "car",
            // a train's cab (#71): the controller lever, the reverser, the emergency button, the doors and the horn on the desk
            Train when p.InCockpit => "train",
            Airliner { Spec.Spacecraft: true } => "shuttle",
            Airliner => "airliner",
            _ when p.Ride == RideKind.Steamer => "steamer",
            _ when p.Ride == RideKind.Forklift => "forklift",
            _ when p.Ride == RideKind.Excavator => "excavator",
            _ when p.Ride == RideKind.MiniExcavator => "miniexcavator",
            _ when p.Ride is RideKind.WheelLoader or RideKind.WheelLoaderForks => "loader",
            _ when p.Ride == RideKind.CompactRoller => "roller",
            _ when p.Ride == RideKind.MiniDumper => "minidumper",
            _ when p.Ride == RideKind.Telehandler => "telehandler",
            // the e-bike's remote on the bar (#1167): its mode button by hand
            Bicycle { Spec.Assist: not null } => "ebike",
            _ => "",
        };
    }

    private void Build(string context, FootPlayer? player)
    {
        foreach (var g in new[] { _l, _r }) Release(g);
        foreach (var c in _controls) c.Knob.QueueFree();
        _controls.Clear();
        _context = context;
        if (context.StartsWith("truck"))
        {
            if (context.StartsWith("truck-h")) Add(Kind.Gate, new(0.32f, -0.5f, -0.25f));
            // a sequential lever: pull back up a gear, push forward down one
            else Add(Kind.Spring, new(0.32f, -0.5f, -0.25f), Vector3.Back, PlayerInput.ShiftUp, PlayerInput.ShiftDown, 0.06f);
            // the retarder stalk right of the wheel: down for more, up for less
            Add(Kind.Spring, new(0.3f, -0.2f, -0.45f), Vector3.Down, PlayerInput.RetarderUp, PlayerInput.RetarderDown, 0.04f);
            // the speed regulator's button right of the wheel, opposite the bus's two (#494)
            Add(Kind.Poke, new(0.18f, -0.32f, -0.5f), plus: PlayerInput.Cruise);
            // a tipper's body or a mixer's discharge (#613): the destination poke, where a bus has it
            if (context.EndsWith("-work"))
                Add(Kind.Poke, new(-0.18f, -0.32f, -0.5f), plus: PlayerInput.Destination);
            // a fire engine's monitor stick (#3163) on the console right of the seat: gripped and pulled back it sprays, where the head looks
            if (context.EndsWith("-water"))
                Add(Kind.Hold, new(0.42f, -0.42f, -0.4f), Vector3.Back, PlayerInput.Destination, null);
            if (context.EndsWith("-bus"))
            {
                Add(Kind.Poke, new(-0.28f, -0.32f, -0.5f), plus: PlayerInput.Kneel);
                Add(Kind.Poke, new(-0.18f, -0.32f, -0.5f), plus: PlayerInput.Destination);
            }
        }
        else if (context == "car")
        {
            Add(Kind.Poke, new(0.17f, -0.33f, -0.5f), plus: PlayerInput.RadioPrev);
            Add(Kind.Poke, new(0.27f, -0.33f, -0.5f), plus: PlayerInput.RadioNext);
            Add(Kind.Poke, new(0.22f, -0.27f, -0.5f), plus: PlayerInput.RadioPanel);
            // the speed regulator's button under the radio's (#494)
            Add(Kind.Poke, new(0.22f, -0.39f, -0.5f), plus: PlayerInput.Cruise);
        }
        else if (context is "airliner" or "shuttle")
        {
            // the flap lever on the pedestal: back a notch for more flap, forward for less
            Add(Kind.Spring, new(0.26f, -0.42f, -0.3f), Vector3.Back, PlayerInput.FlapsDown, PlayerInput.FlapsUp, 0.05f);
            // the speedbrake lever left of it: each pull back a step (retracted, half, full)
            Add(Kind.Spring, new(-0.1f, -0.42f, -0.3f), Vector3.Back, PlayerInput.Speedbrake, null, 0.06f);
            // the gear lever on the panel: up or down, either way works it (the game knows which)
            Add(Kind.Spring, new(0.05f, -0.14f, -0.6f), Vector3.Up, PlayerInput.CarDoor, PlayerInput.CarDoor, 0.06f);
            Add(Kind.Poke, new(0.14f, -0.4f, -0.22f), plus: PlayerInput.ParkingBrake);
            Add(Kind.Poke, new(0f, -0.03f, -0.6f), plus: PlayerInput.Autopilot);
            // the radio (#2642): the next frequency
            Add(Kind.Poke, new(0.34f, -0.28f, -0.42f), plus: PlayerInput.RadioNext);
            // the trim wheel beside the seat: rolled forward, nose down; back, nose up
            Add(Kind.Hold, new(0.22f, -0.52f, -0.12f), Vector3.Forward, PlayerInput.TrimNoseDown, PlayerInput.TrimNoseUp);
            // the shuttle's cruise drive (#1492): the guarded switch on the centre console, where the model
            // draws it (ShuttleLayout.DriveSwitch, 0.5 m right of the commander's eye, 0.63 down, 0.64 ahead),
            // gripped and thrown forward: the engine switch's action, which above 60 km is the drive
            if (context == "shuttle")
                Add(Kind.Spring, new(0.5f, -0.63f, -0.64f), Vector3.Forward, PlayerInput.EngineToggle, null, 0.05f);
        }
        else if (context == "forklift")
            // the mast lever right of the wheel (#583): pulled back the forks rise, pushed forward
            // they fall, and it holds the action down while the hand holds it there
            Add(Kind.Hold, new(-0.26f, -0.3f, -0.4f), Vector3.Back, PlayerInput.ShiftUp, PlayerInput.ShiftDown);
        else if (context is "excavator" or "miniexcavator")
        {
            // the two joysticks either side of the seat (#611), each as the two levers it is: the
            // left (−x: this frame's x is the driver's right) slews (side to side) and runs the stick
            // (fore and aft), the right raises the boom (aft is up) and curls the bucket (side to
            // side); dig mode on the left console. They were mirrored until #614.
            Add(Kind.Hold, new(-0.32f, -0.42f, -0.18f), Vector3.Left, PlayerInput.ArmSlewLeft, PlayerInput.ArmSlewRight);
            Add(Kind.Hold, new(-0.32f, -0.42f, -0.32f), Vector3.Forward, PlayerInput.ArmStickOut, PlayerInput.ArmStickIn);
            Add(Kind.Hold, new(0.32f, -0.42f, -0.18f), Vector3.Back, PlayerInput.ArmBoomUp, PlayerInput.ArmBoomDown);
            Add(Kind.Hold, new(0.32f, -0.42f, -0.32f), Vector3.Left, PlayerInput.ArmBucketCurl, PlayerInput.ArmBucketDump);
            Add(Kind.Poke, new(-0.26f, -0.34f, -0.45f), plus: PlayerInput.DigMode);
            // a mini's blade lever (#614), low and outboard of the left joystick: aft raises it
            if (context == "miniexcavator")
                Add(Kind.Hold, new(-0.48f, -0.48f, -0.06f), Vector3.Back, PlayerInput.BladeRaise, PlayerInput.BladeLower);
        }
        else if (context == "crane")
        {
            // a tower crane's cab (#618): its two joysticks either side of the seat in the ISO crane
            // pattern, each as the levers it is: the left slews (side to side) and runs the trolley
            // (forward is out), the right hoists (aft is up); the hook's button on the left console
            Add(Kind.Hold, new(-0.32f, -0.42f, -0.18f), Vector3.Left, PlayerInput.ArmSlewLeft, PlayerInput.ArmSlewRight);
            Add(Kind.Hold, new(-0.32f, -0.42f, -0.32f), Vector3.Forward, PlayerInput.ArmStickOut, PlayerInput.ArmStickIn);
            Add(Kind.Hold, new(0.32f, -0.42f, -0.25f), Vector3.Back, PlayerInput.ArmBoomUp, PlayerInput.ArmBoomDown);
            Add(Kind.Poke, new(-0.26f, -0.34f, -0.45f), plus: PlayerInput.Couple);
        }
        else if (context == "loader")
        {
            // the arm's two levers right of the seat (#612, +x: on the left until #614): the near
            // one lifts (aft is up), the far one tilts the bucket (aft rolls it back); work mode on the console
            Add(Kind.Hold, new(0.34f, -0.36f, -0.28f), Vector3.Back, PlayerInput.ArmBoomUp, PlayerInput.ArmBoomDown);
            Add(Kind.Hold, new(0.34f, -0.36f, -0.4f), Vector3.Back, PlayerInput.ArmBucketCurl, PlayerInput.ArmBucketDump);
            Add(Kind.Poke, new(0.24f, -0.32f, -0.46f), plus: PlayerInput.DigMode);
        }
        else if (context == "minidumper")
            // the skip's button on the console right of the wheel (#614), the tipper's action
            Add(Kind.Poke, new(0.28f, -0.48f, -0.34f), plus: PlayerInput.Destination);
        else if (context == "roller")
            // the vibration's red button on the console right of the wheel (#614)
            Add(Kind.Poke, new(0.3f, -0.5f, -0.36f), plus: PlayerInput.DigMode);
        else if (context == "telehandler")
        {
            // the boom's joystick right of the seat (#614), as the loader's levers: aft lifts, aft
            // tilts the forks back; the extend rocker beside it, pushed forward to run the boom out;
            // work mode and the steering mode as two buttons on the dash
            Add(Kind.Hold, new(0.32f, -0.4f, -0.22f), Vector3.Back, PlayerInput.ArmBoomUp, PlayerInput.ArmBoomDown);
            Add(Kind.Hold, new(0.32f, -0.4f, -0.36f), Vector3.Back, PlayerInput.ArmBucketCurl, PlayerInput.ArmBucketDump);
            Add(Kind.Hold, new(0.44f, -0.42f, -0.28f), Vector3.Forward, PlayerInput.ShiftUp, PlayerInput.ShiftDown);
            Add(Kind.Poke, new(0.22f, -0.3f, -0.48f), plus: PlayerInput.DigMode);
            Add(Kind.Poke, new(-0.16f, -0.26f, -0.5f), plus: PlayerInput.RoofToggle);
        }
        else if (context == "ebike")
        {
            // the Bosch remote inboard of the left grip (#1167): where the mesh draws it, from the rider's
            // eye on this bike's fit. Both are bike space flipped to the eye frame's (−x the rider's left,
            // −z ahead), so the poke sits on the drawn remote; it steps the assist level
            Add(Kind.Poke, player?.Vehicle is Bicycle bike ? EBikeRemote(bike) : new Vector3(-0.2f, -0.45f, -0.35f),
                plus: PlayerInput.EngineToggle);
        }
        else if (context == "train")
        {
            // the master controller on the desk, left of the driver (#71, TrainMeshBuilder.Cab's lever): pushed forward is
            // power, pulled back braking; it holds the action while the hand holds it there, and stays where it is let go
            Add(Kind.Hold, new(-0.42f, -0.6f, -0.62f), Vector3.Forward, PlayerInput.Throttle, PlayerInput.Brake);
            // the reverser beside it: forward a step toward F, back a step toward R (standing)
            Add(Kind.Spring, new(-0.25f, -0.62f, -0.5f), Vector3.Forward, PlayerInput.ShiftUp, PlayerInput.ShiftDown, 0.05f);
            // the red emergency button and the doors' button right of the dials
            Add(Kind.Poke, new(0.32f, -0.55f, -0.6f), plus: PlayerInput.Jump);
            Add(Kind.Poke, new(0.45f, -0.55f, -0.55f), plus: PlayerInput.CarDoor);
            // the service button above the doors' (#76 T3): takes the soonest timetabled trip leaving here, twice ends it
            Add(Kind.Poke, new(0.45f, -0.45f, -0.6f), plus: PlayerInput.EngineToggle);
            // the horn's valve lever on the desk right of the driver (#2135): gripped and pushed down it sounds while held
            Add(Kind.Hold, new(0.2f, -0.52f, -0.5f), Vector3.Down, PlayerInput.Horn, null);
        }
        else if (context == "steamer")
            // the whistle cord overhead: pulled down, it blows
            Add(Kind.Hold, new(0.15f, 0.3f, -0.25f), Vector3.Down, PlayerInput.Horn, null);
        if (context != "") GD.Print($"[xr] cab controls: {context}, {_controls.Count}");
    }

    /// <summary>
    /// The e-bike's remote in the eye frame (#1167): <see cref="Avatar.BikeMeshBuilder.RemoteAt"/> and the
    /// rider's eye, both bike space flipped to the eye frame's (−x the rider's left, −z ahead).
    /// </summary>
    internal static Vector3 EBikeRemote(Bicycle bike)
    {
        var remote = Avatar.BikeMeshBuilder.RemoteAt(bike.Frame);
        return new Vector3(-remote.X, remote.Y, -remote.Z) - bike.FirstPersonEye;
    }

    private void Add(Kind kind, Vector3 at, Vector3? axis = null, string? plus = null, string? minus = null, float step = 0.05f)
    {
        _knobMat ??= new StandardMaterial3D { AlbedoColor = new Color(1f, 0.72f, 0.2f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _pokeMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.85f, 1f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var c = new Control { Kind = kind, At = at, Axis = axis ?? Vector3.Back, Plus = plus, Minus = minus, Step = step };
        c.Knob = new MeshInstance3D
        {
            Mesh = kind == Kind.Poke ? new BoxMesh { Size = new Vector3(0.035f, 0.035f, 0.015f) } : new SphereMesh { Radius = 0.022f, Height = 0.044f },
            MaterialOverride = kind == Kind.Poke ? _pokeMat : _knobMat,
            Layers = XrSession.HeadsetOnlyLayer,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(c.Knob);
        _controls.Add(c);
    }

    // ---- one hand ------------------------------------------------------------------------------

    private void Hand(XRController3D ctl, Grab g, Transform3D eye)
    {
        if (!ctl.GetHasTrackingData())
        {
            Release(g);
            return;
        }
        var local = eye.AffineInverse() * ctl.GlobalPosition;
        g.Now = local;

        // pokes: the tip in, then out again before the next
        foreach (var c in _controls)
        {
            if (c.Kind != Kind.Poke) continue;
            float d = local.DistanceTo(c.At);
            if (c.Armed && d < PokeReach && c.Plus != null)
            {
                c.Armed = false;
                XrPad.Tap(c.Plus);
                ctl.TriggerHapticPulse("haptic", 0.0, 0.35, 0.03, 0.0);
            }
            else if (d > PokeRearm) c.Armed = true;
        }

        float grip = ctl.GetFloat(XrPad.Inputs.Grip);
        if (g.Closed && grip < 0.35f)
        {
            g.Closed = false;
            Release(g);
        }
        else if (!g.Closed && grip > 0.7f)
        {
            g.Closed = true;
            foreach (var c in _controls)
                if (c.Kind != Kind.Poke && local.DistanceTo(c.At) < GripReach && _l.Held != c && _r.Held != c)
                {
                    g.Held = c;
                    g.Start = local;
                    g.Notch = 0;
                    g.Gate = -2;
                    ctl.TriggerHapticPulse("haptic", 0.0, 0.4, 0.04, 0.0);
                    break;
                }
        }
        if (g.Held is not { } held) return;

        var delta = local - g.Start;
        switch (held.Kind)
        {
            case Kind.Spring:
            {
                int notch = (int)Mathf.Round(delta.Dot(held.Axis) / held.Step);
                while (notch != g.Notch)
                {
                    int dir = Math.Sign(notch - g.Notch);
                    g.Notch += dir;
                    if ((dir > 0 ? held.Plus : held.Minus) is { } action) XrPad.Tap(action);
                    ctl.TriggerHapticPulse("haptic", 0.0, 0.25, 0.02, 0.0);
                }
                break;
            }
            case Kind.Hold:
            {
                float along = delta.Dot(held.Axis);
                string? want = along > 0.03f ? held.Plus : along < -0.03f ? held.Minus : null;
                if (want != g.Holding)
                {
                    if (g.Holding != null) Press(g.Holding, false);
                    if (want != null) Press(want, true);
                    g.Holding = want;
                }
                break;
            }
            case Kind.Gate:
            {
                int gate = XrControlNames.GateOf(delta.X, -delta.Z, GateAcross, GateThrow);
                if (gate != g.Gate)
                {
                    g.Gate = gate;
                    XrPad.Tap(gate switch
                    {
                        0 => PlayerInput.GearNeutral,
                        -1 => PlayerInput.GearReverse,
                        _ => PlayerInput.Gates[gate - 1],
                    });
                    ctl.TriggerHapticPulse("haptic", 0.0, 0.4, 0.03, 0.0);
                }
                break;
            }
        }
    }


    /// <summary>Where a held knob is drawn: its rest plus the hand's move, kept to its track.</summary>
    private static Vector3 Moved(Control c, Grab g)
    {
        var delta = g.Now - g.Start;
        return c.Kind switch
        {
            Kind.Gate => c.At + new Vector3(Mathf.Clamp(delta.X, -2.4f * GateAcross, 1.4f * GateAcross), 0f, Mathf.Clamp(delta.Z, -1.6f * GateThrow, 1.6f * GateThrow)),
            _ => c.At + c.Axis * Mathf.Clamp(delta.Dot(c.Axis), -0.12f, 0.12f),
        };
    }

    private void Release(Grab g)
    {
        if (g.Holding != null) Press(g.Holding, false);
        g.Holding = null;
        g.Held = null;
    }

    private static void Press(string action, bool on) =>
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = on, Strength = on ? 1f : 0f });
}
