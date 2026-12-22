using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The Map app's hologram (#1827): which device shows it, and its input. Desktop, pad and touch: the bar's 3D button,
/// H or the pad's Y on the Map, or the glass's Hologram button on touch; the phone lies flat and the camera tips onto
/// it. VR: it is the default map, over the held phone; the glass's Hologram button turns it off and on. Picking a place
/// travels by the Map's own path (<see cref="Travel(GlobalPos, string)"/>, the trip through the eye with it). Keys,
/// buttons and gestures: <c>docs/notes/ui/phone-hologram.md</c>.
/// </summary>
public partial class PhoneController
{
    private PhoneHologram _holo = null!;
    /// <summary>The player's choice on a screen (off until asked) and in VR (on: the default there).</summary>
    private bool _holoWanted, _holoVr = true;
    private bool _holoShown, _keepHolo;
    private bool _holoPressed, _holoDragged;
    private Vector2 _holoFrom;
    private readonly Dictionary<int, Vector2> _holoTouches = new();
    private float _holoPinch;
    private Vector3 _vrHoloAt = new(float.NaN, 0, 0);

    /// <summary>The hologram (checks).</summary>
    internal PhoneHologram Hologram => _holo;
    /// <summary>The hologram is up over the phone.</summary>
    internal bool HoloUp => _holoShown;

    /// <summary>Wanted now: open on the Map app, the player's choice for the device (VR: on unless turned off), on the Earth.</summary>
    private bool HoloWant => _stage is Stage.Opening or Stage.Open && _screens.Shown == PhoneScreens.Page.Map
        && (XR.XrSession.Active ? _holoVr : _holoWanted) && _player() is { } p && p.Global.Body == BodyId.Earth;

    private void ReadyHologram()
    {
        _holo = new PhoneHologram(_player, () => _map.Places, _chatOf);
        AddChild(_holo);
        _holo.TravelAsked += (at, name, place) =>
        {
            if (place != null) PhoneScreens.NoteTravel(place);
            Travel(at, name);
        };
        _holo.SelectionChanged += pick => _screens.SetHoloPick(pick?.Title);
        _screens.HologramToggled += ToggleHologram;
        _screens.HoloTravelPressed += () => _holo.TravelSelected();
        _map.HologramPressed += ToggleHologram;
    }

    /// <summary>The hologram on or off for this device (the Map stays the app): back to the flat map, or the list on the glass.</summary>
    public void ToggleHologram()
    {
        if (XR.XrSession.Active) _holoVr = !_holoVr;
        else _holoWanted = !_holoWanted;
        if (_player() is { } p && p.Global.Body != BodyId.Earth) InviteToasts.Instance?.Flash("The hologram shows the Earth only.");
        GD.Print($"[phone] hologram {(XR.XrSession.Active ? _holoVr : _holoWanted ? "on" : "off")}");
        Play(PhoneSounds.Tap);
    }

    /// <summary>Opens the phone on the Map with the hologram (VR's wrist menu, which had the hand-held map); shut again if it is up.</summary>
    public void ShowHologramMap()
    {
        if (_holoShown) { Fold(); return; }
        if (XR.XrSession.Active) _holoVr = true;
        else _holoWanted = true;
        Open(PhoneScreens.Page.Map);
    }

    /// <summary>Each frame the phone is out: the hologram up or down, the player's view onto it, the right stick's turn and zoom, the arrows' pan.</summary>
    private void SyncHolo(FootPlayer p, float dt)
    {
        bool want = HoloWant;
        bool vr = XR.XrSession.Active;
        if (want != _holoShown)
        {
            _holoShown = want;
            if (want) _holo.Show(vr);
            else _holo.Hide();
            _screens.HoloOn = want;
            _holoPressed = _holoDragged = false;
            _holoTouches.Clear();
        }
        p.PhoneHoloNode = _holo;
        p.PhoneHoloWant = TripRunning ? _keepHolo : want && !vr;
        PlayerInput.StickLookTaken = want && !vr && !TripRunning;
        if (!want) return;
        if (vr)
        {
            // over the held phone's glass, level, a little behind the hand's tremor
            if (p.PhoneModel is { Visible: true } m)
            {
                var at = m.GlobalTransform * PhoneModel.InnerScreenCentre + Vector3.Up * PhoneHologram.VrLift;
                _vrHoloAt = float.IsNaN(_vrHoloAt.X) || _vrHoloAt.DistanceTo(at) > 0.5f ? at : _vrHoloAt.Lerp(at, MathX.Damp(14f, dt));
                _holo.GlobalPosition = _vrHoloAt;
            }
            return;
        }
        if (Typing) return;
        // the pad's right stick turns (x) and zooms (y, up is in); the arrows and the D-pad move it
        var stick = PlayerInput.LookStick;
        if (Mathf.Abs(stick.X) > 0.15f) _holo.TurnBy(-stick.X * Mathf.Abs(stick.X) * 2.4f * dt);
        if (Mathf.Abs(stick.Y) > 0.15f) _holo.ZoomBy(-stick.Y * Mathf.Abs(stick.Y) * 3f * dt);
        var pan = MapPanDirection();
        if (pan != Vector2.Zero && GetViewport().GetCamera3D() is { } cam) _holo.PanBy(pan, cam.GlobalRotation.Y, dt);
    }

    /// <summary>Puts the hologram down at once (the phone dropped or put away).</summary>
    private void DropHolo()
    {
        if (_holoShown)
        {
            _holoShown = false;
            _holo.Hide();
            _screens.HoloOn = false;
        }
        PlayerInput.StickLookTaken = false;
    }

    /// <summary>The Map's hologram keys and buttons (true when taken): H / Y toggle; while up, zoom, centre on me, pick and travel.</summary>
    private static bool IsHoloKey(InputEvent e) =>
        e.IsActionPressed(PlayerInput.MapHologram) || e.IsActionPressed(PlayerInput.MapZoomIn) || e.IsActionPressed(PlayerInput.MapZoomOut)
        || e is InputEventKey { PhysicalKeycode: Key.Home } || e is InputEventJoypadButton { ButtonIndex: JoyButton.X };

    private bool HoloKey(InputEvent e)
    {
        if (Direction(e) != null) return true;   // the arrows and the D-pad pan, polled each frame
        if (!e.IsPressed() || e.IsEcho()) return IsSelect(e) || IsHoloKey(e);
        if (e.IsActionPressed(PlayerInput.MapHologram)) { ToggleHologram(); return true; }
        if (e.IsActionPressed(PlayerInput.MapZoomIn)) { _holo.ZoomBy(+1); return true; }
        if (e.IsActionPressed(PlayerInput.MapZoomOut)) { _holo.ZoomBy(-1); return true; }
        if (e is InputEventKey { PhysicalKeycode: Key.Home } || e is InputEventJoypadButton { ButtonIndex: JoyButton.X })
        {
            if (_player() is { } p) _holo.CentreOn(p.Global);
            Play(PhoneSounds.Tap);
            return true;
        }
        if (IsSelect(e))
        {
            // Enter / A: travel from the card, else pick what is at the disc's centre
            if (_holo.CardShown && _holo.Selected != null && Permissions.CanTeleport) _holo.TravelSelected();
            else _holo.Select(_holo.PickAtCentre());
            Play(PhoneSounds.Tap);
            return true;
        }
        return false;
    }

    /// <summary>Back over the hologram: the card first, then (on a screen) the flat map. False: nothing of the hologram's to close.</summary>
    private bool HoloBack()
    {
        if (!_holoShown) return false;
        if (_holo.Selected != null) { _holo.Select(null); return true; }
        if (XR.XrSession.Active || Platform.IsTouch) return false;
        ToggleHologram();
        return true;
    }

    /// <summary>
    /// The mouse over the hologram (desktop): a drag turns it, the wheel zooms about the ground under the pointer, a click picks a
    /// place (its card offers Travel); the right button held looks, the fourth button is Back. A click on the card is the card's.
    /// </summary>
    private void HoloMouse(InputEventMouse m)
    {
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.Right } rmb)
        {
            if (rmb.Pressed) StartLook();
            else EndLook();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_lookHeld) return;   // captured: the motion turns the view
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.Xbutton1, Pressed: true })
        {
            if (_stage == Stage.Open) Back();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_holo.CardRect.HasPoint(m.Position) && !_holoDragged) return;   // the card's buttons
        GetViewport().SetInputAsHandled();
        var cam = GetViewport().GetCamera3D();
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel)
        {
            var about = cam != null ? _holo.SpotRay(cam.ProjectRayOrigin(wheel.Position), cam.ProjectRayNormal(wheel.Position)) : null;
            _holo.ZoomBy(wheel.ButtonIndex == MouseButton.WheelUp ? 1f : -1f, about);
            return;
        }
        if (m is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            if (b.Pressed)
            {
                _holoPressed = true;
                _holoDragged = false;
                _holoFrom = b.Position;
                return;
            }
            if (_holoPressed && !_holoDragged && cam != null)
            {
                _holo.Select(_holo.PickRay(cam.ProjectRayOrigin(b.Position), cam.ProjectRayNormal(b.Position)));
                Play(PhoneSounds.Tap);
            }
            _holoPressed = _holoDragged = false;
            return;
        }
        if (m is InputEventMouseMotion mm && _holoPressed && mm.ButtonMask.HasFlag(MouseButtonMask.Left))
        {
            if (!_holoDragged && mm.Position.DistanceTo(_holoFrom) > GetViewport().GetVisibleRect().Size.Y * 0.012f) _holoDragged = true;
            if (_holoDragged) _holo.TurnBy(-mm.Relative.X * HoloTurnPerPixel);
        }
    }

    /// <summary>A drag across the whole window's width turns the relief about one and a half turns.</summary>
    private float HoloTurnPerPixel => 3f * Mathf.Pi / Mathf.Max(GetViewport().GetVisibleRect().Size.X, 1f);

    /// <summary>
    /// Fingers on the hologram (touch): one finger dragged turns it, two pinch to zoom, a tap picks; a tap on the card is the card's.
    /// The mouse Godot makes from a finger is ignored here.
    /// </summary>
    private bool HoloTouch(InputEvent e)
    {
        if (e is InputEventMouse em && em.Device == InputEvent.DeviceIdEmulation) { GetViewport().SetInputAsHandled(); return true; }
        if (e is InputEventScreenTouch t)
        {
            if (t.Pressed && _holo.CardRect.HasPoint(t.Position)) return false;
            GetViewport().SetInputAsHandled();
            if (t.Pressed)
            {
                _holoTouches[t.Index] = t.Position;
                if (_holoTouches.Count == 1) { _holoFrom = t.Position; _holoDragged = false; }
                if (_holoTouches.Count == 2) _holoPinch = PinchSpan();
                return true;
            }
            bool tap = _holoTouches.Count == 1 && !_holoDragged;
            _holoTouches.Remove(t.Index);
            if (tap && GetViewport().GetCamera3D() is { } cam)
            {
                _holo.Select(_holo.PickRay(cam.ProjectRayOrigin(t.Position), cam.ProjectRayNormal(t.Position)));
                Play(PhoneSounds.Tap);
            }
            if (_holoTouches.Count == 2) _holoPinch = PinchSpan();
            return true;
        }
        if (e is InputEventScreenDrag d)
        {
            GetViewport().SetInputAsHandled();
            if (!_holoTouches.ContainsKey(d.Index)) return true;
            _holoTouches[d.Index] = d.Position;
            if (_holoTouches.Count >= 2)
            {
                _holoDragged = true;
                float span = PinchSpan();
                if (_holoPinch > 1f && span > 1f) _holo.ZoomBy(2f * Mathf.Log(span / _holoPinch) / Mathf.Log(3f));
                _holoPinch = span;
                return true;
            }
            if (!_holoDragged && d.Position.DistanceTo(_holoFrom) > TouchLayout.TapSlopMm * _pxPerMm) _holoDragged = true;
            if (_holoDragged) _holo.TurnBy(-d.Relative.X * HoloTurnPerPixel);
            return true;
        }
        return false;
    }

    private float PinchSpan()
    {
        Vector2? a = null;
        foreach (var p in _holoTouches.Values)
        {
            if (a is not { } first) { a = p; continue; }
            return first.DistanceTo(p);
        }
        return 0f;
    }

    /// <summary>
    /// VR (#1827): the free hand's grip in the hologram holds it, turning it as the hand goes round and zooming as the two hands part
    /// or close; its fingertip touching the relief picks a place (the glass's Travel row goes there). True while the grip holds it.
    /// </summary>
    internal bool VrHologram(Vector3 free, Vector3 hold, bool freeClosed, Vector3? tip) =>
        _holoShown && XR.XrSession.Active && _holo.VrHands(free, hold, freeClosed, tip);
}
