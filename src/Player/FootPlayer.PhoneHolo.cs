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
        // a suit's big head beside the phone (#2178): the relief stands further out ahead, so a lens can see it clear of the head
        float out_ = string.IsNullOrEmpty(FursuitCode) ? 0.05f : SuitHoloAhead;
        return steadyPhone * Phone.PhoneModel.InnerScreenCentre + Vector3.Up * Phone.PhoneHologram.Lift + ahead * out_;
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
        var lens = HoloLensClearOfHead(at + (Vector3.Up * 0.6f + right * (0.42f * _shoulderSide) - ahead * 0.2f) * K, at, right * _shoulderSide);
        return new Transform3D(Basis.LookingAt(at - lens, Vector3.Up), lens);
    }

    /// <summary>How far ahead of the glass the relief stands in a suit, m (0.05 without).</summary>
    private const float SuitHoloAhead = 0.18f;

    /// <summary>The lens's field of view on the hologram (a suit's lens, moved further out, narrows it: <see cref="_holoZoom"/>).</summary>
    internal const float HoloFov = PhoneFov;

    /// <summary>How much further the lens stands from the relief than without a suit: the view narrows by it, so the relief keeps its size.</summary>
    private float _holoZoom = 1f;

    /// <summary>
    /// A fursuit's big head (#2178) beside the shoulder lens crowds the hologram (#1827): like <see cref="PhoneLensClearOfHead"/>, but
    /// the whole relief must clear the head, not a line to its middle, and the head must stay at the picture's edge at most. The lens
    /// rises and moves out until the head's sphere seen from it lies outside a cone round the relief and most of the picture's half
    /// width, then the view narrows by the longer way so the relief keeps the size it has without a suit.
    /// </summary>
    private Vector3 HoloLensClearOfHead(Vector3 lens, Vector3 at, Vector3 outward)
    {
        _holoZoom = 1f;
        if (string.IsNullOrEmpty(FursuitCode) || _walker is not Avatar.SkinnedFigure { HasHead: true } figure) return lens;
        var head = figure.HeadPose;
        var centre = _walker.GlobalTransform * (head.Origin + head.Basis.Y * 0.8f);
        const float HeadR = 0.32f, Relief = 0.26f, Margin = 0.05f, EdgeShare = 0.7f;
        var size = GetViewport().GetVisibleRect().Size;
        float aspect = size.Y > 0f ? size.X / size.Y : 16f / 9f;
        // up, and away from the head across the relief: the head sits beside the phone, about level with the relief, so a lens
        // further out along the same line never parts them; one higher and on the relief's far side from the head does
        var away = MathX.Flat(at - centre);
        away = away.LengthSquared() > 1e-4f ? away.Normalized() : Vector3.Zero;
        var way = (Vector3.Up * 0.8f + outward * 0.45f + away * 0.2f).Normalized();
        float before = lens.DistanceTo(at);
        for (int step = 0; step < 40; step++)
        {
            var toAt = at - lens;
            var toHead = centre - lens;
            float dAt = toAt.Length(), dHead = toHead.Length();
            if (dAt < 1e-3f || dHead <= HeadR) { lens += way * 0.06f; continue; }
            float apart = toAt.AngleTo(toHead);
            // the picture's half width at the view this lens would get (narrowed to keep the relief's size): the head beyond
            // most of it, at most its edge in the picture
            float zoom = Mathf.Max(dAt / Mathf.Max(before, 0.01f), 1f);
            float halfWide = Mathf.Atan(aspect * Mathf.Tan(Mathf.DegToRad(HoloFov) * 0.5f) / zoom);
            float need = Mathf.Max(Mathf.Atan(Relief / dAt) + Margin, halfWide * EdgeShare) + Mathf.Asin(HeadR / dHead);
            if (apart >= need) break;
            lens += way * 0.06f;
        }
        _holoZoom = Mathf.Max(lens.DistanceTo(at) / Mathf.Max(before, 0.01f), 1f);
        return lens;
    }

    private float HoloFovNow => Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(HoloFov) * 0.5f) / _holoZoom));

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
        _camera.Fov = Mathf.Lerp(_phoneFov, HoloFovNow, holo);
        _phoneSeen.Origin = new Vector3(float.NaN, 0, 0);
        ShowBackdrop(0f, dt);
        return true;
    }
}
