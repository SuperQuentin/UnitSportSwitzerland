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
    private float _zoomYaw, _zoomPitch, _zoomHealth;
    private Camera3D? _zoomCam;
    private Vector2 _turn;   // yaw and pitch from the player's view to the soloist
    private bool _turned, _handHidden;

    /// <summary>The turn of the drawn view now (yaw, pitch), zero with no zoom.</summary>
    internal Vector2 SoloTurn => _turn * _zoom.Weight;

    /// <summary>The camera's view as drawn: its own, turned by <see cref="SoloTurn"/>.</summary>
    internal Transform3D DrawnView(Camera3D cam)
    {
        var view = cam.GetCameraTransform();
        var turn = SoloTurn;
        if (turn == Vector2.Zero) return view;
        view.Basis = new Basis(Vector3.Up, turn.X) * view.Basis;
        view.Basis = new Basis(view.Basis.X.Normalized(), turn.Y) * view.Basis;
        return view;
    }

    /// <summary>Just before a frame is drawn (the node's transform has reached the renderer by then).</summary>
    private void DrawTurn()
    {
        if (_zoomCam == null || !IsInstanceValid(_zoomCam)) return;
        bool turn = SoloTurn != Vector2.Zero;
        if (!turn && !_turned) return;   // the last time round gives the renderer the node's own view back
        RenderingServer.CameraSetTransform(_zoomCam.GetCameraRid(), DrawnView(_zoomCam));
        _turned = turn;
    }

    public override void _Input(InputEvent @event)
    {
        if (@event.IsPressed() && !@event.IsEcho()
            && @event is InputEventKey or InputEventMouseButton or InputEventJoypadButton or InputEventScreenTouch)
            _pressed = true;
    }

    /// <summary>Anything done since last frame: a press, a stick past its dead zone, the view turned, a hit.</summary>
    private bool Acted(FootPlayer player)
    {
        bool acted = _pressed || PlayerInput.Move != Vector2.Zero || PlayerInput.LookRate != Vector2.Zero || PlayerInput.WheelLookRate != 0f
            || PlayerInput.Held(PlayerInput.Jump) || PlayerInput.Held(PlayerInput.Fire)
            || PlayerInput.Held(PlayerInput.AimItem) || PlayerInput.Held(PlayerInput.UseItem)
            || Mathf.Abs(Mathf.AngleDifference(player.LookYaw, _zoomYaw)) > 0.001f
            || Mathf.Abs(player.LookPitch - _zoomPitch) > 0.001f
            || player.Health < _zoomHealth;
        _pressed = false;
        (_zoomYaw, _zoomPitch, _zoomHealth) = (player.LookYaw, player.LookPitch, player.Health);
        return acted;
    }

    /// <summary><paramref name="soloist"/>: the nearest coot dancing its solo, or null.</summary>
    private void ZoomSolo(FootPlayer player, Camera3D cam, Bird? soloist, float dt)
    {
        bool framed = false;
        if (soloist != null && UnitSport.Net.ClockSync.SimNow - soloist.DanceStart < CootDance.SoloEnd - SoloZoom.MinLeft)
        {
            var at = soloist.Node.GlobalPosition;
            var local = cam.GlobalTransform.AffineInverse() * at;
            framed = SoloZoom.Framed(local.X, local.Y, local.Z) && Flat(at - player.GlobalPosition) <= CootDance.Range;
        }
        // the mouse let go of is a menu up (MouseCapture); a finger or a probe has it free all along
        bool menu = !MouseCapture.Disabled && !TouchControls.Shown && MouseCapture.Mode == Input.MouseModeEnum.Visible;
        bool allowed = GameSettings.Current.SceneZoom && cam == player.CameraOrNull && !menu && !UiFocus.TextEntryActive
            && player.Ride == RideKind.OnFoot && !player.RidingAlong && !player.AtRange && !player.Downed && !player.Eliminated
            && player.FovOverride == null && !player.ScopeView && !player.GunAim && player.ThrowAim <= 0f;
        player.SceneZoom = _zoom.Update(dt, soloist?.DanceStart, framed, allowed, Acted(player), XR.XrSession.Active);
        _zoomCam = cam;
        // what is held in first person stays out of the zoomed view: magnified, it would cover the birds
        if (_zoom.Weight > 0f != _handHidden)
        {
            _handHidden = !_handHidden;
            var held = Items.HeldItemVisual.ViewmodelLayer;
            player.Camera.CullMask = _handHidden ? player.Camera.CullMask & ~held : player.Camera.CullMask | held;
        }
        // the ring's middle, not the soloist: its side steps would shake the view
        if (_zoom.Going && soloist != null)
        {
            var ahead = -cam.GlobalBasis.Z;
            var to = soloist.DanceCentre + Vector3.Up * 0.08f - cam.GlobalPosition;
            var (yaw, pitch) = SoloZoom.Turn(ahead.X, ahead.Y, ahead.Z, to.X, to.Y, to.Z);
            _turn = new Vector2(yaw, pitch);
        }
    }
}
