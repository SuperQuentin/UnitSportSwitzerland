using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Birds;

/// <summary>This client's zoom on a coot's solo (#3290): what <see cref="SoloZoom"/> is fed, and where its factor goes.</summary>
public partial class BirdLife
{
    private SoloZoom _zoom;
    private bool _pressed;
    private float _zoomYaw, _zoomPitch, _zoomHealth;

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
    }
}
