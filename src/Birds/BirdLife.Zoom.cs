using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Birds;

/// <summary>
/// This client's zoom on a coot's solo (#3290): what <see cref="SoloZoom"/> is fed, and where its factor and turn go.
/// The turn is only drawn: it is given to the renderer's camera just before the frame, never to the node, so the
/// player's look, what it sends and what the game reads off the camera stay as they are.
/// </summary>
public partial class BirdLife
{
    private SoloZoom _zoom;
    private bool _pressed;
    private float _zoomHealth;
    private Vector3 _zoomAt;   // the ring's middle, which the drawn view turns to
    private Camera3D? _zoomCam;
    private Vector2 _turn;   // yaw and pitch from the player's view to the soloist
    private bool _turned, _handHidden;

    /// <summary>The turn of the drawn view now (yaw, pitch), zero with no zoom.</summary>
    internal Vector2 SoloTurn => _turn * _zoom.Weight;

    /// <summary>The camera's view as drawn: its own, turned by <see cref="SoloTurn"/>.</summary>
    internal Transform3D DrawnView(Camera3D cam)
    {
        var view = cam.GetCameraTransform();
        Aim(view);
        var turn = SoloTurn;
        if (turn == Vector2.Zero) return view;
        view.Basis = new Basis(Vector3.Up, turn.X) * view.Basis;
        view.Basis = new Basis(view.Basis.X.Normalized(), turn.Y) * view.Basis;
        return view;
    }

    /// <summary>The turn from <paramref name="view"/> to the ring, from the view being drawn: a mouse never still would shake a late one.</summary>
    private void Aim(Transform3D view)
    {
        if (!_zoom.Going) return;   // ended: the last turn eases out as it was
        var ahead = -view.Basis.Z;
        var to = _zoomAt - view.Origin;
        var (yaw, pitch) = SoloZoom.Turn(ahead.X, ahead.Y, ahead.Z, to.X, to.Y, to.Z);
        _turn = new Vector2(yaw, pitch);
    }

    /// <summary>Just before a frame is drawn (the node's transform has reached the renderer by then).</summary>
    private void DrawTurn()
    {
        if (_zoomCam == null || !IsInstanceValid(_zoomCam)) return;
        Aim(_zoomCam.GetCameraTransform());
        bool turn = SoloTurn != Vector2.Zero;
        if (!turn && !_turned) return;   // the last time round gives the renderer the node's own view back
        RenderingServer.CameraSetTransform(_zoomCam.GetCameraRid(), DrawnView(_zoomCam));
        _turned = turn;
    }

    public override void _Input(InputEvent @event)
    {
        // a modifier alone does nothing in the game (alt-tabbing is one)
        if (@event.IsPressed() && !@event.IsEcho()
            && @event is InputEventKey or InputEventMouseButton or InputEventJoypadButton or InputEventScreenTouch
            && @event is not InputEventKey { Keycode: Key.Shift or Key.Ctrl or Key.Alt or Key.Meta })
            _pressed = true;
    }

    /// <summary>What the player is doing that rules the zoom out, null for nothing. Looking about is judged by <see cref="SoloZoom"/>.</summary>
    private string? Stops(FootPlayer player, Camera3D cam)
    {
        bool pressed = _pressed, hit = player.Health < _zoomHealth;
        (_pressed, _zoomHealth) = (false, player.Health);
        // the mouse let go of is a menu up (MouseCapture), or another window; a finger or a probe has it free all along
        // Alt's free cursor (CursorToggle) is no menu: the game goes on, and alt-tabbing taps it
        bool menu = !MouseCapture.Disabled && !TouchControls.Shown && !CursorToggle.Free && MouseCapture.Mode == Input.MouseModeEnum.Visible;
        return !GameSettings.Current.SceneZoom ? "the setting is off"
            : cam != player.CameraOrNull ? "another camera"
            : menu ? "a menu or the mouse let go"
            : UiFocus.TextEntryActive ? "typing"
            : player.Ride != RideKind.OnFoot || player.RidingAlong ? "riding"
            : player.AtRange || player.Downed || player.Eliminated ? "not standing by"
            : player.FovOverride != null || player.ScopeView || player.GunAim || player.ThrowAim > 0f ? "aiming"
            : PlayerInput.Move != Vector2.Zero ? "walking"
            : PlayerInput.Held(PlayerInput.Jump) ? "jumping"
            : PlayerInput.Held(PlayerInput.Fire) || PlayerInput.Held(PlayerInput.AimItem) || PlayerInput.Held(PlayerInput.UseItem) ? "using an item"
            : hit ? "a hit"
            : pressed ? "a key or button"
            : null;
    }

    /// <summary><paramref name="soloist"/>: the nearest coot dancing its solo, or null.</summary>
    private void ZoomSolo(FootPlayer player, Camera3D cam, Bird? soloist, float dt)
    {
        bool early = false, framed = false, kept = false;
        if (soloist != null)
        {
            early = UnitSport.Net.ClockSync.SimNow - soloist.DanceStart < CootDance.SoloEnd - SoloZoom.MinLeft;
            var at = soloist.Node.GlobalPosition;
            var local = cam.GlobalTransform.AffineInverse() * at;
            bool near = Flat(at - player.GlobalPosition) <= CootDance.Range;
            framed = near && SoloZoom.Framed(local.X, local.Y, local.Z);
            kept = near && SoloZoom.Framed(local.X, local.Y, local.Z, SoloZoom.Slack);
            // the ring's middle, not the soloist: its side steps would shake the view
            _zoomAt = soloist.DanceCentre + Vector3.Up * 0.08f;
        }
        player.SceneZoom = _zoom.Update(dt, soloist?.DanceStart, early, framed, kept, Stops(player, cam), player.LookYaw, player.LookPitch,
            XR.XrSession.Active, out var said);
        if (said != null) GD.Print($"[birds] {said}");
        _zoomCam = cam;
        // what is held in first person stays out of the zoomed view: magnified, it would cover the birds
        if (_zoom.Weight > 0f != _handHidden)
        {
            _handHidden = !_handHidden;
            var held = Items.HeldItemVisual.ViewmodelLayer;
            player.Camera.CullMask = _handHidden ? player.Camera.CullMask & ~held : player.Camera.CullMask | held;
        }
        Aim(cam.GetCameraTransform());
    }
}
