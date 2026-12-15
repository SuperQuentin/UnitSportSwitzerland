using UnitSport.Core;
using Godot;

namespace UnitSport.Player;

/// <summary>
/// The phone in a fursuit's eyes (#2178). Worn in a suit, opened, not in VR, the lens swings round in front of the
/// player's own face and dollies into the nearer eye, where the open phone is reflected (shader <c>face_phone</c>,
/// <c>face_phone_px</c> in <c>shaders/body/face.gdshaderinc</c>) until its screen fills the window. Everyone else sees only
/// a soft glint of the wallpaper in that player's eyes while their phone is open (<see cref="PhoneFold"/> is already on
/// every peer). Docs: <c>docs/notes/ui/phone.md</c>.
/// </summary>
public partial class FootPlayer
{
    /// <summary>The open phone's screen texture (the owner's controller sets it), the reflection's source.</summary>
    public Texture2D? PhoneEyeTexture { get; set; }

    private static readonly StringName FacePhone = "face_phone", EyeTexParam = "phone_eye_tex", EyeFitParam = "phone_eye_fit";
    private static readonly Vector4 Unsent4 = new(float.NaN, 0f, 0f, 0f);

    private Avatar.FigureSkin? _eyeSkin;
    private string _eyeSuit = "";
    private bool _eyeOk;
    private Vector3 _eyeLocal, _eyeNormal;
    private float _eyeUnit, _eyeRx, _eyeRy, _eyeHeld;
    private bool _eyeRight = true;
    private GodotObject? _facePhoneNode;
    private Vector4 _facePhoneSent = Unsent4, _eyeFitSent = Unsent4;
    private Texture2D? _eyeTexSent;
    private uint _eyeCullBase;

    /// <summary>The lens's start and end of the eye path: far enough to see both eyes, close enough that the window sits in the eye.</summary>
    private const float EyeFov = 34f, EyeStartRadii = 12f, EyeHoldRadii = 6.5f;

    /// <summary>The suit's big round or pie eyes are on a figure we can aim at, and this is the owner on a desktop.</summary>
    public bool PhoneInEyes
    {
        get
        {
            if (!IsMultiplayerAuthority() || Npc || XR.XrSession.Active || string.IsNullOrEmpty(FursuitCode)) return false;
            if (_walker is not Avatar.SkinnedFigure { HasHead: true, Skin: { } skin } figure) return false;
            bool right = !Core.GameSettings.Current.LeftShoulder;
            if (skin != _eyeSkin || FursuitCode != _eyeSuit || right != _eyeRight)
            {
                _eyeSkin = skin;
                _eyeSuit = FursuitCode;
                _eyeRight = right;
                _eyeOk = false;
                if (Avatar.Fursuit.Decode(FursuitCode) is { } suit && skin.Body.Shape.Fur > 0)
                {
                    var face = Avatar.Face.FaceGenome.Preset(Avatar.FursuitColours.FaceOf(suit));
                    if (face.Eyes is Avatar.Face.EyeShape.KemonoRound or Avatar.Face.EyeShape.ToonPie)
                    {
                        (_eyeLocal, _eyeNormal, _eyeUnit) = Avatar.HumanMeshBuilder.FurEye(skin.Body.Shape, face, right);
                        float size = 1f + 0.14f * Mathf.Clamp(face.EyeSize, 0, 3);
                        bool pie = face.Eyes == Avatar.Face.EyeShape.ToonPie;
                        _eyeRx = (pie ? 2.4f : 2.3f) * size;
                        _eyeRy = (pie ? 2.8f : 2.5f) * size;
                        _eyeOk = true;
                    }
                }
            }
            return _eyeOk && figure.IsInsideTree();
        }
    }

    /// <summary>A suit's head (ears and all) as a sphere, world space, for the selfie lens: its middle and a radius that takes in the ears. Null without a suit.</summary>
    public (Vector3 Centre, float Radius)? SuitHead()
    {
        if (string.IsNullOrEmpty(FursuitCode) || _walker is not Avatar.SkinnedFigure { HasHead: true } figure) return null;
        var head = figure.HeadPose;
        // the head's bone frame is scaled by its length; its profile by the suit's head scale over 0.19: the skull's middle is about 0.6 of
        // that scale up the bone (a little more for the ears), and head and ears fit a sphere of about 2 of it
        float scale = figure.Skin?.Body.Shape.Head ?? 1f;
        float len = head.Basis.Y.Length();
        return (_walker.GlobalTransform * (head.Origin + head.Basis.Y * (0.75f * scale)), 1.0f * scale * len * _walker.GlobalBasis.Y.Length());
    }

    /// <summary>The held eye's centre in the world, for the checks (null when not in a suit's eyes).</summary>
    internal Vector3? PhoneEyeCentre => PhoneInEyes && PhoneEyeFrame(out var eye, out _, out _, out _) ? eye : null;

    /// <summary>
    /// The phone screen's point (0..1 across and down) under a point of the window, through the reflection in the near eye: the
    /// window's ray onto the eye's plane, then the shader's own warp (<c>face_phone_px</c>) run the other way. Null off the
    /// reflection (outside the eye's disk or the screen), so a click elsewhere does nothing.
    /// </summary>
    private Vector2? PhoneEyeScreenPoint(Vector2 window)
    {
        if (_camera == null || _walker is not Avatar.SkinnedFigure figure || !PhoneEyeFrame(out var eye, out var normal, out _, out _)) return null;
        var plane = new Godot.Plane(normal, eye);
        if (plane.IntersectsRay(_camera.ProjectRayOrigin(window), _camera.ProjectRayNormal(window)) is not { } hit) return null;
        var g = _walker.GlobalTransform * figure.HeadPose;
        float unit = _eyeUnit * g.Basis.Y.Length();
        // the face's x runs to the viewer's right (the figure's left), y down
        var off = hit - eye;
        var d = new Vector2(off.Dot(-g.Basis.X.Normalized()), off.Dot(-g.Basis.Y.Normalized())) / unit;
        float r = (d / new Vector2(_eyeRx, _eyeRy)).Length();
        if (r > Mathf.Lerp(0.9f, 0.97f, _eyeHeld)) return null;
        float aspect = Phone.PhoneModel.InnerW / Phone.PhoneModel.InnerH;
        var ei = d / _eyeRy;
        float hy = Mathf.Lerp(0.5f, 0.56f, _eyeHeld);
        var t = new Vector2(ei.X / (hy * aspect), ei.Y / hy) * (1f + 0.55f * (1f - 0.6f * _eyeHeld) * r * r);
        var uv = new Vector2(0.5f + 0.5f * t.X, 0.5f + 0.5f * t.Y);
        return uv.X is < 0f or > 1f || uv.Y is < 0f or > 1f ? null : uv;
    }

    /// <summary>The eye's centre, the way it faces, the way out from the face's middle and its radius, in the world.</summary>
    private bool PhoneEyeFrame(out Vector3 eye, out Vector3 normal, out Vector3 outward, out float radius) =>
        PhoneEyeFrame(out eye, out normal, out outward, out radius, out _);

    private bool PhoneEyeFrame(out Vector3 eye, out Vector3 normal, out Vector3 outward, out float radius, out Vector3 front, bool steady = false)
    {
        eye = normal = outward = front = Vector3.Zero;
        radius = 0f;
        if (_walker is not Avatar.SkinnedFigure figure) return false;
        var g = _walker.GlobalTransform * (steady && !float.IsNaN(_headSteady.Origin.X) ? _headSteady : figure.HeadPose);
        // the head bone is in the mesh's space (faces -Z): the author's x and z are flipped
        eye = g * new Vector3(-_eyeLocal.X, _eyeLocal.Y, -_eyeLocal.Z);
        normal = (g.Basis * new Vector3(-_eyeNormal.X, _eyeNormal.Y, -_eyeNormal.Z)).Normalized();
        outward = g.Basis.X.Normalized() * (_eyeLocal.X < 0f ? 1f : -1f);   // the head frame's +X is the figure's right
        front = -g.Basis.Z.Normalized();
        radius = _eyeUnit * _eyeRy * g.Basis.Y.Length();
        return radius > 1e-4f;
    }

    /// <summary>
    /// A low angle (contre-plongee): below the face, out in front and a little to the side, looking up at the eyes, which look down at the
    /// phone, so the reflection shows in both. <paramref name="cover"/> 0 far, 1 held: the lens closes in and comes lower. The world
    /// stays in the picture behind the head.
    /// </summary>
    private Transform3D PhoneEyeView(float cover)
    {
        StepHeadSteady((float)GetProcessDeltaTime());
        if (!PhoneEyeFrame(out var eye, out _, out var outward, out float radius, out var front, steady: true)) return _camera!.GlobalTransform;
        float dist = EyeStartRadii * radius * Mathf.Pow(EyeHoldRadii / EyeStartRadii, cover);
        float up = Mathf.DegToRad(Mathf.Lerp(14f, 30f, Mathf.SmoothStep(0f, 1f, cover)));
        var flat = MathX.Flat(front);
        flat = flat.LengthSquared() > 1e-4f ? flat.Normalized() : Vector3.Forward;
        var dir = (flat * Mathf.Cos(up) - Vector3.Up * Mathf.Sin(up) + outward * 0.12f).Normalized();
        // look at a point a little towards the face's middle, so the far eye stays in the picture
        var aim = eye - outward * (1.7f * radius);
        var at = aim + dir * dist;
        return new Transform3D(Basis.LookingAt(aim - at, Vector3.Up), at);
    }

    /// <summary>The head's pose in the body's frame with its walking bob and sway damped: the eye lens follows the body exactly and does not shake (the same idea as <see cref="PhoneSteady"/>).</summary>
    private Transform3D _headSteady = new(Basis.Identity, new Vector3(float.NaN, 0, 0));

    private void StepHeadSteady(float dt)
    {
        if (_walker is not Avatar.SkinnedFigure figure) return;
        var head = figure.HeadPose;
        if (float.IsNaN(_headSteady.Origin.X) || _headSteady.Origin.DistanceTo(head.Origin) > 1f) _headSteady = head;
        else _headSteady = _headSteady.InterpolateWith(head, MathX.Damp(6f, dt));
    }

    /// <summary>
    /// While the effect runs: the own head drawn for this lens, the reflection's texture and the window's fit in the shader's globals,
    /// and the figure's <c>face_phone</c>; all only when they change. <paramref name="strength"/> 0 puts everything back.
    /// </summary>
    private void ApplyPhoneEyes(float strength, float cover)
    {
        if (strength <= 0f) _headSteady.Origin = new Vector3(float.NaN, 0, 0);
        if (_camera != null)
        {
            bool on = strength > 0.01f;
            uint mask = _camera.CullMask;
            if (on && (mask & Avatar.OwnBody.Layer) == 0) { _eyeCullBase = mask; _camera.CullMask = mask | Avatar.OwnBody.Layer; }
            else if (!on && _eyeCullBase != 0)
            {
                _camera.CullMask = _eyeCullBase;
                _eyeCullBase = 0;
            }
        }
        if (strength > 0f && PhoneEyeTexture is { } tex)
        {
            if (!ReferenceEquals(tex, _eyeTexSent))
            {
                RenderingServer.GlobalShaderParameterSet(EyeTexParam, tex);
                _eyeTexSent = tex;
            }
            var v = new Vector4(1f, 1f, Phone.PhoneModel.InnerW / Phone.PhoneModel.InnerH, 0f);
            if (v != _eyeFitSent)
            {
                RenderingServer.GlobalShaderParameterSet(EyeFitParam, v);
                _eyeFitSent = v;
            }
        }
        _eyeHeld = cover;
        SetFacePhone(_shotGlint > 0f ? new Vector4(_shotGlint, 0f, 1f, 0f) : PhoneEyeTexture == null ? Vector4.Zero : new Vector4(strength, cover, 0f, 0f));
    }

    /// <summary>The figure's <c>face_phone</c>, written only when it moved (and again on a new figure node).</summary>
    private void SetFacePhone(Vector4 value)
    {
        if (_walker == null) return;
        if (!ReferenceEquals(_walker, _facePhoneNode))
        {
            _facePhoneNode = _walker;
            _facePhoneSent = Unsent4;
        }
        if (!float.IsNaN(_facePhoneSent.X) && Mathf.Abs(value.X - _facePhoneSent.X) < 0.01f && Mathf.Abs(value.Y - _facePhoneSent.Y) < 0.01f
            && value.Z == _facePhoneSent.Z && (value.X > 0f) == (_facePhoneSent.X > 0f)) return;
        _walker.SetInstanceShaderParameter(FacePhone, value);
        _facePhoneSent = value;
    }

    private float _shotGlint;

    /// <summary>For the phone check's picture of what others see: this figure's eyes show the glint as a remote copy's would.</summary>
    internal void ShowGlintForShot(float strength) => _shotGlint = strength;

    /// <summary>A remote copy's eyes while its phone is open: only a soft glint of the wallpaper, from the hinge every peer already eases.</summary>
    private void StepPhoneGlint()
    {
        if (IsMultiplayerAuthority()) return;
        SetFacePhone(string.IsNullOrEmpty(FursuitCode) || PhoneState < PhoneOpenState ? Vector4.Zero : new Vector4(PhoneFold * 0.8f, 0f, 1f, 0f));
    }
}
