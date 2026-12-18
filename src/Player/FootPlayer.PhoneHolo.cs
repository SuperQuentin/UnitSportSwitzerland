using Godot;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// The Map app's hologram on desktop, pad and touch (#1827): the phone lies flat in the hand, the relief stands above it
/// (<see cref="Phone.PhoneHologram"/>, placed here each frame in the body's steady frame), and the camera comes over the
/// shoulder tipped down onto it, in 0.3 s (0.1 s with Reduce motion), never a slow dolly. In first person it borrows
/// third person for as long as it is up, as the camera app does; in a suit too (the big map already eases the eyes view
/// away). The body walks on. The owner's alone: others see the open phone as before. Not in VR (there it floats over the
/// real phone, <c>XR/XrPhone</c>). Docs: <c>docs/notes/ui/phone-hologram.md</c>.
/// </summary>
public partial class FootPlayer
{
    /// <summary>The controller wants the hologram view: the phone flat, the camera onto the relief.</summary>
    public bool PhoneHoloWant { get; set; }

    /// <summary>The hologram's root: placed over the flat phone each frame while the view is in force (set once by the controller).</summary>
    public Node3D? PhoneHoloNode { get; set; }

    /// <summary>The camera's way onto the hologram, s.</summary>
    internal const float HoloSeconds = 0.3f;

    private float _holoT;

    /// <summary>The hologram view is in force: wanted, the owner's, on foot, not in VR, the phone open.</summary>
    internal bool PhoneHoloOn => PhoneHoloWant && IsMultiplayerAuthority() && !Npc && !XR.XrSession.Active && PhoneState == PhoneOpenState && Ride == RideKind.OnFoot;

    /// <summary>0..1, eased: how far the phone is flat and the camera onto the hologram.</summary>
    public float PhoneHolo => Mathf.SmoothStep(0f, 1f, _holoT);

    private void StepPhoneHolo(float dt) =>
        _holoT = Mathf.MoveToward(_holoT, PhoneHoloOn ? 1f : 0f, dt / (GameSettings.Current.ReduceMotion ? 0.1f : HoloSeconds));

    /// <summary>The phone's basis turned flat (screen up, its long side ahead) by <see cref="PhoneHolo"/>.</summary>
    private Basis FlatPhone(Basis held)
    {
        float t = PhoneHolo;
        if (t <= 0f) return held;
        var ahead = MathX.Flat(-(_walker?.GlobalBasis.Z ?? GlobalBasis.Z));
        ahead = ahead.LengthSquared() > 1e-4f ? ahead.Normalized() : Vector3.Forward;
        // in this body's frame (the phone's transform is local to it): the screen up, the long side pointing ahead, a little tipped to the eye
        var inv = GlobalBasis.Orthonormalized().Inverse();
        var z = (inv * (Vector3.Up * 0.94f - ahead * 0.34f)).Normalized();
        var y = (inv * ahead).Normalized();
        y = (y - z * z.Dot(y)).Normalized();
        var flat = new Basis(y.Cross(z), y, z);
        return new Basis(held.GetRotationQuaternion().Slerp(flat.GetRotationQuaternion(), t));
    }

    /// <summary>The hologram's centre seen by the lens: over the flat phone's glass, in the body's steady frame, a little ahead.</summary>
    private Vector3 HoloCentre(Transform3D steadyPhone)
    {
        var ahead = MathX.Flat(-(_walker?.GlobalBasis.Z ?? GlobalBasis.Z));
        ahead = ahead.LengthSquared() > 1e-4f ? ahead.Normalized() : Vector3.Forward;
        return steadyPhone * Phone.PhoneModel.InnerScreenCentre + Vector3.Up * Phone.PhoneHologram.Lift + ahead * 0.05f;
    }

    /// <summary>
    /// Over the shoulder, tipped down onto the hologram: the owner's approved angle of the open phone (main's offsets, up, aside and a
    /// little back of what it looks at), its point moved from the glass to the relief's middle and its distance set so the disc
    /// fills about half the picture's height.
    /// </summary>
    private Transform3D HoloView(Vector3 at)
    {
        var ahead = MathX.Flat(-(_walker?.GlobalBasis.Z ?? GlobalBasis.Z));
        ahead = ahead.LengthSquared() > 1e-4f ? ahead.Normalized() : Vector3.Forward;
        var right = ahead.Cross(Vector3.Up);
        const float K = 1.35f;
        var lens = PhoneLensClearOfHead(at + (Vector3.Up * 0.6f + right * (0.42f * _shoulderSide) - ahead * 0.2f) * K, at, right * _shoulderSide);
        return new Transform3D(Basis.LookingAt(at - lens, Vector3.Up), lens);
    }

    /// <summary>The lens's field of view on the hologram.</summary>
    internal const float HoloFov = PhoneFov;

    /// <summary>
    /// The camera onto the hologram, after the frame's other phone camera has placed itself: true when it took the lens. Also puts
    /// the hologram over the flat phone.
    /// </summary>
    private bool HoloLens(float dt)
    {
        float holo = PhoneHolo;
        if (_camera == null || holo <= 0f || _phoneModel is not { Visible: true } || XR.XrSession.Active) return false;
        if (float.IsNaN(_phoneNear))
        {
            _phoneNear = _camera.Near;
            _phoneFov = _camera.Fov;
        }
        var seen = PhoneSteady(dt);
        var at = HoloCentre(seen);
        if (PhoneHoloNode is { } node && !node.GlobalPosition.IsEqualApprox(at)) node.GlobalPosition = at;
        _camera.GlobalTransform = _camera.GlobalTransform.InterpolateWith(HoloView(at), holo);
        _camera.Near = Mathf.Lerp(_phoneNear, 0.01f, holo);
        _camera.Fov = Mathf.Lerp(_phoneFov, HoloFov, holo);
        _phoneSeen.Origin = new Vector3(float.NaN, 0, 0);
        ShowBackdrop(0f, dt);
        return true;
    }
}
