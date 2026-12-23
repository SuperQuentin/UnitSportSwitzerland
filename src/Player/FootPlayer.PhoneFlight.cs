using UnitSport.Core;
using Godot;

namespace UnitSport.Player;

/// <summary>
/// A phone trip's flight through the eye (#2400): the lens goes from whatever the player sees round the head into the eye on the shoulder's
/// side, and comes out of it again at the new place. One path (<see cref="FlightPath"/>) from the live view to the eye, read at a leg and a time 0..1
/// the controller sets (<see cref="SetPhoneFlight"/>): In runs it one way, Out the other, a cancel backwards. At the view's end it <i>is</i> the live
/// view, so it starts and ends without a jump. Docs: <c>docs/notes/ui/phone.md</c>.
/// </summary>
public partial class FootPlayer
{
    internal const int FlightIn = 1, FlightOut = 2;

    /// <summary>The leg of the flight now: 0 none, <see cref="FlightIn"/> or <see cref="FlightOut"/> (the controller sets it).</summary>
    internal int PhoneFlightLeg { get; private set; }
    /// <summary>0..1 through the leg: In from the view to the eye, Out from the eye to the view.</summary>
    private float _flightWant;

    private int _flightLeg;
    private float _flightT, _flightNear, _flightFov, _flightTurn;
    private bool _flightEnter, _flightHeld;

    /// <summary>The lens's field of view on a face (degrees), how far it stands from its eye (m), and how near it goes to one it enters.</summary>
    private const float FaceFov = 30f, FaceMetres = 0.27f, EyeEndMetres = 0.035f;
    /// <summary>What is left in the view at the very end, as a share of the eye's half size: all of it pupil.</summary>
    private const float EyeEndShare = 0.3f;
    /// <summary>The head's ball grown by this is what the lens keeps out of, swinging round it; more for a closed helmet or a mask round the head.</summary>
    private const float FlightClear = 1.4f, CoveredClear = 2.1f;

    /// <summary>Sets the flight (the controller, every frame of a trip that has one); a leg of 0 ends it.</summary>
    internal void SetPhoneFlight(int leg, float t)
    {
        PhoneFlightLeg = leg;
        _flightWant = Mathf.Clamp(t, 0f, 1f);
    }

    /// <summary>The open phone is held in a suit's eye now: a trip goes straight on into it.</summary>
    internal bool PhoneEyeHeldNow => PhoneInEyes && PhoneEyesWanted && _eyesT >= 1f && PhoneCover >= 1f;

    /// <summary>There is a face the lens can fly to: a drawn figure with a head, in a view that shows it.</summary>
    internal bool CanFlyToEye => _camera != null && !XR.XrSession.Active && _thirdPerson && !ScopeView && _walker is { Visible: true } && FindEye() && HeadBall() != null;

    /// <summary>
    /// An eye the lens can go into: one the face draws as an eye, with nothing before it. A closed helmet or a mask round the head, glasses, crosses,
    /// hearts, shut eyes and a suit's smaller eyes are flown up to, not into.
    /// </summary>
    private bool EyeEnterable =>
        !HeadCovered && new Avatar.Outfit(OutfitBits)[Avatar.WearSlot.Eyes] == null && (string.IsNullOrEmpty(FursuitCode) || _eyeOk)
        && _face.State.Special is Avatar.Face.FaceEyes.Normal or Avatar.Face.FaceEyes.Sparkle or Avatar.Face.FaceEyes.Teary or Avatar.Face.FaceEyes.Big
            or Avatar.Face.FaceEyes.Angry or Avatar.Face.FaceEyes.Sad or Avatar.Face.FaceEyes.Half or Avatar.Face.FaceEyes.Smug;

    private bool HeadCovered => new Avatar.Outfit(OutfitBits)[Avatar.WearSlot.Head] == null
        && (Hat is Avatar.Headwear.PumpkinHead or Avatar.Headwear.SpaceHelmet || Hat is >= Avatar.Headwear.LarveWaggis and <= Avatar.Headwear.LarveUeli);

    /// <summary>The drawn figure and the middle of its head (the checks: is the lens ever in it).</summary>
    internal (MeshInstance3D Figure, Vector3 Head)? DrawnHead => _walker is { } w && HeadBall() is { } h ? (w, h.Centre) : null;

    /// <summary>The flight's eye is entered, not only flown up to (the checks).</summary>
    internal bool FlightEnters => _flightEnter;

    /// <summary>Before the frame's own camera work: the lens's near plane and field of view as they were before the flight's.</summary>
    private void BeginPhoneFlight()
    {
        if (_camera == null) return;
        if (_flightLeg != 0) { _camera.Near = _flightNear; _camera.Fov = _flightFov; }
        if (PhoneFlightLeg == _flightLeg) return;
        if (PhoneFlightLeg == 0 || !CanFlyToEye) { EndPhoneFlight(); return; }
        _flightLeg = PhoneFlightLeg;
        _flightEnter = EyeEnterable;
        _flightHeld = _flightLeg == FlightIn && PhoneEyeHeldNow;
        _flightTurn = float.NaN;
    }

    /// <summary>The camera as the game has it: the flight's near plane, field of view, eye cameras and reflection go.</summary>
    private void EndPhoneFlight()
    {
        if (_flightLeg == 0) return;
        _flightLeg = 0;
        if (_camera != null) { _camera.Near = _flightNear; _camera.Fov = _flightFov; }
        if (!PhoneEyeHeldNow) ShowPhoneEyes(0f, 0f, 0f);
    }

    /// <summary>After the frame's own camera work: the lens on its way, from that view.</summary>
    private void StepPhoneFlight()
    {
        if (_flightLeg == 0 || _camera == null) return;
        _flightT = _flightWant;
        _flightNear = _camera.Near;
        _flightFov = _camera.Fov;
        if (!EyeGeometry(out var eye)) return;
        var view = new FlightLens(_camera.GlobalTransform, _camera.Fov, _camera.Near);
        var (swing, dive) = Phone.PhoneTrip.Flight(_flightLeg == FlightOut, _flightHeld, _flightT);
        if (swing <= 0f && dive <= 0f)
        {
            ShowPhoneEyes(0f, 0f, 0f);
            return;
        }
        var lens = FlightPath(view, eye, swing, dive);
        SeeBodyFromEye(false);   // the square view of the phone hides it; here it is what is looked at
        _camera.GlobalTransform = lens.At;
        _camera.Fov = lens.Fov;
        _camera.Near = lens.Near;
        // the eye mirrors once the lens is round in front of it; then the pupil opens over the picture
        float facing = (lens.At.Origin - eye.Centre).Normalized().Dot(eye.Normal);
        float strength = !_flightEnter ? 0f : _flightHeld ? 1f : Mathf.SmoothStep(0.25f, 0.7f, facing);
        float hold = _flightHeld ? Mathf.SmoothStep(0f, 0.12f, _flightT) : Mathf.SmoothStep(0.1f, 0.5f, swing);
        ShowPhoneEyes(strength, 1f + Mathf.SmoothStep(0.4f, 1f, dive), hold);
    }

    /// <summary>A lens: where it is, its vertical field of view (degrees) and its near plane (m).</summary>
    private readonly record struct FlightLens(Transform3D At, float Fov, float Near);

    /// <summary>
    /// The flight's one path: <paramref name="swing"/> 0 the live view, 1 before the eye; <paramref name="dive"/> 0 there, 1 at the pupil. The swing goes
    /// round the head's middle by angle and distance, never through it, and is pulled in before a wall or the ground; the dive closes
    /// in by a steady factor, so the eye grows evenly. No state but which way round it went.
    /// </summary>
    private FlightLens FlightPath(in FlightLens view, in EyeGeo eye, float swing, float dive)
    {
        var size = GetViewport().GetVisibleRect().Size;
        float aspect = size.Y > 0f ? size.X / size.Y : 16f / 9f;
        var before = LensBeforeEye(eye);
        float dist = before.At.Origin.DistanceTo(eye.Centre);
        var at = view.At;
        float fov = view.Fov, near = view.Near;
        if (!_flightHeld)
        {
            at = swing >= 1f ? before.At : SwingAt(view.At, before.At, eye.Centre, swing);
            // the tangent, not the angle: the picture grows evenly
            fov = HalfToFov(Mathf.Lerp(FovToHalf(view.Fov), FovToHalf(before.Fov), swing));
            near = Mathf.Lerp(view.Near, before.Near, Mathf.Pow(swing, 6f));   // only right before the eye does it pass a muzzle or an ear
        }
        if (dive <= 0f) return new FlightLens(at, fov, near);
        // the last look: the eye straight on, so close and narrow that only the pupil is left
        float endDist = _flightEnter ? Mathf.Min(Mathf.Max(EyeEndMetres, eye.HalfW * 0.8f), dist * 0.7f) : dist * 0.8f;
        float half = _flightEnter ? EyeEndShare * Mathf.Min(eye.HalfH, eye.HalfW / aspect) : 1.1f * eye.HalfH;
        float startHalf = FovToHalf(before.Fov) * dist;
        float d = dist * Mathf.Pow(endDist / dist, dive), h = startHalf * Mathf.Pow(half / startHalf, dive);
        var from = (before.At.Origin - eye.Centre) / dist;
        var end = new Transform3D(Basis.LookingAt(-eye.Normal, eye.Vy), Vector3.Zero);
        var way = from.Dot(eye.Normal) > 0.9999f ? eye.Normal : from.Slerp(eye.Normal, dive).Normalized();
        var turn = before.At.Basis.GetRotationQuaternion();
        var dived = new Transform3D(new Basis(turn.Slerp(end.Basis.GetRotationQuaternion(), dive)), eye.Centre + way * d);
        // the swing's last bit goes on while the dive begins: the dive's own change is laid over it
        var rel = before.At.AffineInverse() * dived;
        at = new Transform3D(at.Basis.Orthonormalized() * rel.Basis, at.Origin + (dived.Origin - before.At.Origin));
        float gap = Mathf.Lerp(dist - before.Near, 0.4f * endDist, dive);
        // into the eye the near plane passes what stands between (a muzzle, a lock of hair); up to one it stays right before the lens
        if (_flightEnter) near = Mathf.Min(Mathf.Lerp(near, Mathf.Max(0.01f, d - gap), Mathf.SmoothStep(0f, 0.25f, dive)), d * 0.8f);
        float diveFov = HalfToFov(h / d);
        return new FlightLens(at.Orthonormalized(), Mathf.Clamp(diveFov + (fov - before.Fov), 1f, 120f), Mathf.Max(near, 0.005f));
    }

    private static float FovToHalf(float fov) => Mathf.Tan(Mathf.DegToRad(fov) * 0.5f);
    private static float HalfToFov(float half) => Mathf.RadToDeg(2f * Mathf.Atan(half));

    /// <summary>The lens before the eye, where the swing ends and the dive begins: a suit's big eye as the open phone is held in it, any other a little off its axis, the face round it.</summary>
    private FlightLens LensBeforeEye(in EyeGeo eye)
    {
        if (_eyeOk && _flightEnter)
        {
            var held = PhoneEyeHeld(eye);
            return new FlightLens(held, _eyeHoldFov, _eyeHoldNear);
        }
        var front = eye.AxZ;   // toward the schematic's eye: a little outward and down of the face's front
        var dir = (eye.Normal + MathX.Flat(front) * 0.35f).Normalized();
        var head = HeadBall()!.Value;
        float clear = head.Radius * (HeadCovered ? CoveredClear : FlightClear);
        var o = eye.Centre - head.Centre;
        float b = o.Dot(dir), c = o.LengthSquared() - clear * clear;
        float dist = Mathf.Max(FaceMetres, c < 0f ? -b + Mathf.Sqrt(b * b - c) : 0f);
        var at = eye.Centre + dir * dist;
        // further out, narrower: the face keeps its size
        return new FlightLens(new Transform3D(Basis.LookingAt(-dir, Vector3.Up), at), HalfToFov(FovToHalf(FaceFov) * FaceMetres / dist * (HeadCovered ? 1.6f : 1f)), Mathf.Min(0.05f, dist * 0.3f));
    }

    /// <summary>The swing at <paramref name="t"/>: round the head from <paramref name="from"/> to <paramref name="to"/>, the look going over from where the view looked to the eye.</summary>
    private Transform3D SwingAt(in Transform3D from, in Transform3D to, Vector3 eye, float t)
    {
        var head = HeadBall()!.Value;
        float clear = head.Radius * FlightClear;
        Vector3 a = from.Origin - head.Centre, b = to.Origin - head.Centre;
        float ra = Mathf.Max(a.Length(), 0.01f), rb = Mathf.Max(b.Length(), 0.01f);
        float yawA = Mathf.Atan2(a.X, a.Z), yawB = Mathf.Atan2(b.X, b.Z);
        float pitchA = Mathf.Asin(Mathf.Clamp(a.Y / ra, -1f, 1f)), pitchB = Mathf.Asin(Mathf.Clamp(b.Y / rb, -1f, 1f));
        float turn = Mathf.AngleDifference(yawA, yawB);
        if (float.IsNaN(_flightTurn))
        {
            // from right behind, round the shoulder's side: the eye is on that side
            if (Mathf.Abs(turn) > 2.6f)
            {
                var side = eye - head.Centre;
                var quarter = Mathf.Sin(yawA + turn * 0.5f) * side.X + Mathf.Cos(yawA + turn * 0.5f) * side.Z;
                var other = turn - Mathf.Sign(turn) * Mathf.Tau;
                if (Mathf.Sin(yawA + other * 0.5f) * side.X + Mathf.Cos(yawA + other * 0.5f) * side.Z > quarter) turn = other;
            }
        }
        else
            // the same way round as it started, whatever the live view does meanwhile
            turn = _flightTurn + Mathf.AngleDifference(_flightTurn, turn);
        _flightTurn = turn;

        Vector3 Along(float k)
        {
            float yaw = yawA + turn * k, pitch = Mathf.Lerp(pitchA, pitchB, k);
            float r = Mathf.Max(Mathf.Lerp(ra, rb, k), Mathf.Min(clear, Mathf.Max(ra, rb)));
            if (k < 0.1f) r = Mathf.Lerp(ra, r, k / 0.1f);
            return new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch)) * r;
        }

        // pulled in before what stands in the way, as the ordinary camera is: looked for a little ahead and behind along the path too, each less the
        // further it is, so the lens eases in and out of it (and a given time is always the same place)
        float free = 1f;
        if (Space is { } space)
            for (int i = -3; i <= 3; i++)
            {
                float k = t + i * 0.06f;
                if (k is < 0f or > 1f) continue;
                var way = Along(k);
                float len = way.Length();
                if (ArmHit(space, head.Centre, head.Centre + way, SelfExclude) is { } hit)
                    free = Mathf.Min(free, Mathf.Clamp((hit - 0.25f) / len, 0.05f, 1f) + Mathf.Abs(i) * 0.12f);
            }
        var at = Along(t);
        if (free < 1f)
        {
            float r = at.Length(), least = Mathf.Min(head.Radius * 1.1f, r);
            float pulled = Mathf.Max(r * free, least);
            // at its two ends the path is the view's, which has its own, and the eye's
            at *= Mathf.Lerp(1f, pulled / r, Mathf.SmoothStep(0f, 0.12f, t) * (1f - Mathf.SmoothStep(0.9f, 1f, t)));
        }
        var pos = head.Centre + at;
        // it turns as it goes round, so the head keeps its place in the picture, and what is left to the eye comes in evenly on the way
        var carried = new Basis(Vector3.Up, turn * t) * from.Basis.Orthonormalized();
        var on = Basis.LookingAt(eye - pos, Vector3.Up);
        return new Transform3D(new Basis(carried.GetRotationQuaternion().Slerp(on.GetRotationQuaternion(), Mathf.SmoothStep(0f, 0.85f, t))), pos);
    }
}
