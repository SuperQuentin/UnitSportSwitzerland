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
    private float _eyeUnit, _eyeRx, _eyeRy;
    private bool _eyeRight = true;
    private GodotObject? _facePhoneNode;
    private Vector4 _facePhoneSent = Unsent4, _eyeFitSent = Unsent4;
    private Texture2D? _eyeTexSent;
    private uint _eyeCullBase;

    /// <summary>The lens's start and end of the eye path: far enough to see both eyes, close enough that the window sits in the eye.</summary>
    private const float EyeFov = 34f, EyeStartRadii = 12f;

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

    // ------------------------------------------------------------------ the reflection (#2400)
    // Tuned by the owner in test_output/eye_reflection/schematic.html. The numbers live here and in shaders/body/face.gdshaderinc
    // (PHONE_EYE_*): change both together.

    /// <summary>The eye's centre curve radius and rim curve k / 100, in the schematic's cm; its half size (the schematic's 9.4 x 10.2 cm eye, scaled onto the real one so the look is the same on any head).</summary>
    internal const float EyeCurveR = 108f, EyeCurveK = 0.16f, EyeStrength = 0.9f;
    internal static readonly Vector2 EyeHalfCm = new(4.7f, 5.1f);

    /// <summary>
    /// The lens, held: 10 cm from the eye of the schematic (10.2 cm tall), scaled with the real eye, at 34 degrees, where the mirror shows
    /// the phone in the middle of the eye, looking over its top edge. The phone's distance from the face: 26 cm there (the arm pose holds it).
    /// </summary>
    /// <summary>How much wider than the head's sphere (muzzle and ears inside it) the lens keeps clear.</summary>
    private const float EyeLensClear = 1.4f;
    internal const float EyeLensCm = 10f, EyeSchematicHeightCm = 10.2f;

    /// <summary>The eye camera: its picture's side in pixels, its view (wide: the rim of the dome throws the rays far off), its far plane, m.</summary>
    private const int EyeCamPixels = 1024;
    private const float EyeCamFov = 90f, EyeCamFar = 150f, EyeCamLift = 0.012f;

    /// <summary>
    /// The visual-layer bit only the eye camera has in its cull mask (no object is on it): the phone's screen shows its key colour to it
    /// (<c>PhoneModel</c>) and the face draws no reflection in its picture (<c>avatar.gdshaderinc</c>). Keep the three the same.
    /// </summary>
    internal const uint EyeCamBit = 1u << 24;

    /// <summary>One eye's geometry in the world: its middle, the way it faces, an orthonormal right and down in its plane, its half size in metres.</summary>
    private struct EyeGeo
    {
        public Vector3 Centre, Normal, Right, Down;
        public float HalfW, HalfH;
        /// <summary>The mirror's own normal at the eye's middle and its right and down (the face's turned onto it), and how far the dome spreads the rays (1 = the schematic's).</summary>
        public Vector3 Aim, AimRight, AimDown;
        public float Spread;
    }

    /// <summary>The open phone's inner screen in the world: its middle, right, up and the way it faces (to the holder), and half its size in metres.</summary>
    private struct ScreenGeo
    {
        public Vector3 Centre, Right, Up, Normal;
        public float HalfW, HalfH;
    }

    private bool EyeGeometry(out EyeGeo eye)
    {
        eye = default;
        if (!PhoneEyeFrame(out var centre, out var normal, out _, out _) || _walker is not Avatar.SkinnedFigure figure) return false;
        var g = _walker.GlobalTransform * figure.HeadPose;
        float unit = _eyeUnit * g.Basis.Y.Length();
        // the face's x runs to the viewer's right (the figure's left), y down
        var right = -g.Basis.X.Normalized();
        right = (right - normal * normal.Dot(right)).Normalized();
        var down = normal.Cross(right);
        if (down.Dot(-g.Basis.Y) < 0f) down = -down;
        eye = new EyeGeo { Centre = centre, Normal = normal, Right = right, Down = down, HalfW = _eyeRx * unit, HalfH = _eyeRy * unit };
        return eye.HalfW > 1e-4f && eye.HalfH > 1e-4f;
    }

    /// <summary>The eye and the phone's screen, the mirror aimed at the phone.</summary>
    private bool EyeScene(out EyeGeo eye, out ScreenGeo scr)
    {
        scr = default;
        if (!EyeGeometry(out eye) || !ScreenGeometry(out scr)) return false;
        EyeAimAt(ref eye, scr);
        return true;
    }

    private bool ScreenGeometry(out ScreenGeo scr)
    {
        scr = default;
        if (_phoneModel is not { } model) return false;
        var t = model.GlobalTransform;
        float scale = t.Basis.X.Length();
        scr = new ScreenGeo
        {
            Centre = t * Phone.PhoneModel.InnerScreenCentre, Right = t.Basis.X.Normalized(), Up = t.Basis.Y.Normalized(), Normal = t.Basis.Z.Normalized(),
            HalfW = Phone.PhoneModel.InnerW * 0.5f * scale, HalfH = Phone.PhoneModel.InnerH * 0.5f * scale,
        };
        return scale > 1e-4f;
    }

    /// <summary>
    /// The eye's normal at <paramref name="qn"/> (-1..1 across and down the eye, 1 at the rim): its dome bent in. The shader's
    /// <c>phone_eye_normal</c> is this same formula.
    /// </summary>
    private static Vector3 EyeNormal(in EyeGeo eye, Vector2 qn)
    {
        float r2 = Mathf.Min(qn.LengthSquared(), 1f);
        var q = qn * EyeHalfCm;
        return (eye.Aim + (eye.AimRight * q.X + eye.AimDown * q.Y) * ((1f / EyeCurveR + EyeCurveK * r2 * r2) * eye.Spread)).Normalized();
    }

    /// <summary>
    /// The mirror's own normal. The face is nearly flat and a suit's eye faces out to the side, the phone is held in front: it would be
    /// seen edge on. The dome is in the normal only, so the normal at the eye's middle is turned half way to the phone (the bisector of
    /// the way out and the way to the phone), and the lens looks straight at the eye. The dome's spread is scaled with the phone's
    /// apparent size, so the phone fills the eye as in the schematic (a 16.8 cm phone 26 cm away) whatever the arm holds it at.
    /// </summary>
    private static void EyeAimAt(ref EyeGeo eye, in ScreenGeo scr)
    {
        var toPhone = scr.Centre - eye.Centre;
        float dist = toPhone.Length();
        toPhone = dist > 1e-4f ? toPhone / dist : eye.Normal;
        var aim = (eye.Normal + toPhone).LengthSquared() > 0.04f ? (eye.Normal + toPhone).Normalized() : eye.Normal;
        var turn = new Quaternion(eye.Normal, aim);
        eye.Aim = aim;
        eye.AimRight = turn * eye.Right;
        eye.AimDown = turn * eye.Down;
        // the schematic: a 16.8 cm wide phone at 26 cm
        eye.Spread = Mathf.Clamp(scr.HalfW / Mathf.Max(dist, 0.05f) / (0.084f / 0.26f), 0.25f, 1.5f);
    }

    /// <summary>
    /// A view ray (from <paramref name="from"/>, <paramref name="ray"/> unit) onto the eye's flat plane, bent by the dome, reflected, and
    /// against the phone's screen: where it lands on the screen as -1..1 across and up (the shader's <c>su</c>), the eye point
    /// <paramref name="qn"/> and the distance along the reflected ray. False when the ray does not meet the eye or the screen's plane.
    /// Exactly the shader's (<c>face_phone_px</c>); the screen's image reads the right way (only u is flipped, see <see cref="PhoneEyeScreenPoint"/>).
    /// </summary>
    private static bool EyeReflect(in EyeGeo eye, in ScreenGeo scr, Vector3 from, Vector3 ray, out Vector2 qn, out Vector2 su, out float distance)
    {
        qn = su = Vector2.Zero;
        distance = 0f;
        float dn = ray.Dot(eye.Normal);
        if (dn > -0.02f) return false;
        var hit = from + ray * ((eye.Centre - from).Dot(eye.Normal) / dn);
        var off = hit - eye.Centre;
        qn = new Vector2(off.Dot(eye.Right) / eye.HalfW, off.Dot(eye.Down) / eye.HalfH);
        var refl = ray - 2f * ray.Dot(EyeNormal(eye, qn)) * EyeNormal(eye, qn);
        float k = refl.Dot(scr.Normal);
        if (Mathf.Abs(k) < 1e-5f) return false;
        distance = (scr.Centre - hit).Dot(scr.Normal) / k;
        if (distance <= 0f) return false;
        var loc = hit + refl * distance - scr.Centre;
        su = new Vector2(loc.Dot(scr.Right) / scr.HalfW, loc.Dot(scr.Up) / scr.HalfH);
        return true;
    }

    /// <summary>
    /// The phone screen's point (0..1 across and down, the texture's own) under a point of the window, through the reflection in the
    /// held eye: the window's ray through <see cref="EyeReflect"/>, the shader's own maths. The screen is drawn with its u flipped (it
    /// reads), so a point's u is the flip too. Null off the eye or the screen, so a click elsewhere does nothing.
    /// </summary>
    private Vector2? PhoneEyeScreenPoint(Vector2 window)
    {
        if (_camera == null || !EyeScene(out var eye, out var scr)) return null;
        var from = _camera.ProjectRayOrigin(window);
        if (!EyeReflect(eye, scr, from, _camera.ProjectRayNormal(window), out var qn, out var su, out _) || qn.Length() > 0.96f) return null;
        return Mathf.Abs(su.X) > 1f || Mathf.Abs(su.Y) > 1f ? null : new Vector2(0.5f - 0.5f * su.X, 0.5f - 0.5f * su.Y);
    }

    /// <summary>The mouse mapping, for the checks.</summary>
    internal Vector2? PhoneEyeScreenPointForChecks(Vector2 window) => PhoneEyeScreenPoint(window);

    /// <summary>Where the screen's point (0..1 across and down, the texture's) shows on the eye, as a window point: the checks click there. Null off the eye.</summary>
    internal Vector2? PhoneEyeWindowOf(Vector2 uv)
    {
        if (_camera == null || !EyeScene(out var eye, out var scr)) return null;
        // the eye is smooth: a coarse sweep of its disk, then a nearest point refined by the same sweep on a smaller one
        Vector2? best = null;
        float bestD = float.MaxValue;
        var size = GetViewport().GetVisibleRect().Size;
        var span = size;
        var centre = size * 0.5f;
        for (int pass = 0; pass < 4; pass++)
        {
            Vector2? passBest = null;
            for (int i = -12; i <= 12; i++)
                for (int j = -12; j <= 12; j++)
                {
                    var w = centre + new Vector2(i, j) * (span / 24f);
                    if (PhoneEyeScreenPoint(w) is not { } at) continue;
                    float d = at.DistanceTo(uv);
                    if (d < bestD) { bestD = d; best = passBest = w; }
                }
            if (passBest is not { } c) return best;
            centre = c;
            span /= 6f;
        }
        return bestD < 0.03f ? best : null;
    }

    /// <summary>The eye's centre, the way it faces, the way out from the face's middle and its radius, in the world.</summary>
    private bool PhoneEyeFrame(out Vector3 eye, out Vector3 normal, out Vector3 outward, out float radius) =>
        PhoneEyeFrame(out eye, out normal, out outward, out radius, out _);

    private bool PhoneEyeFrame(out Vector3 eye, out Vector3 normal, out Vector3 outward, out float radius, out Vector3 front)
    {
        eye = normal = outward = front = Vector3.Zero;
        radius = 0f;
        if (_walker is not Avatar.SkinnedFigure figure) return false;
        var g = _walker.GlobalTransform * figure.HeadPose;
        // the head bone is in the mesh's space (faces -Z): the author's x and z are flipped
        eye = g * new Vector3(-_eyeLocal.X, _eyeLocal.Y, -_eyeLocal.Z);
        normal = (g.Basis * new Vector3(-_eyeNormal.X, _eyeNormal.Y, -_eyeNormal.Z)).Normalized();
        outward = g.Basis.X.Normalized() * (_eyeLocal.X < 0f ? 1f : -1f);   // the head frame's +X is the figure's right
        front = -g.Basis.Z.Normalized();
        radius = _eyeUnit * _eyeRy * g.Basis.Y.Length();
        return radius > 1e-4f;
    }

    /// <summary>The held lens's field of view (vertical, degrees): 34, narrowed when the lens has to stand further out to clear the head.</summary>
    private float _eyeHoldFov = EyeFov;

    /// <summary>
    /// The lens as held: <see cref="EyeLensCm"/> out along the phone's direction mirrored about the eye's normal (so the mirror shows the
    /// phone in the middle of the eye), the distance scaled with the real eye. Kept clear of the suit's head, muzzle and ears (their
    /// sphere, <see cref="SuitHead"/>): pushed out along the same line, the view narrowed by as much, so the eye keeps its size.
    /// </summary>
    private Transform3D PhoneEyeHeld(in EyeGeo eye, in ScreenGeo scr)
    {
        // straight out from the eye: the mirror is aimed so that this is where the phone shows in the middle (EyeAimAt)
        var dir = eye.Normal;
        float dist = EyeLensCm * 0.01f * eye.HalfH * 2f / (EyeSchematicHeightCm * 0.01f);
        float want = dist;
        if (SuitHead() is { } head)
        {
            // the way out of the head's sphere along dir from the eye, with a hand's breadth to spare
            var o = eye.Centre - head.Centre;
            float rad = head.Radius * EyeLensClear, b = o.Dot(dir), c = o.LengthSquared() - rad * rad;
            float disc = b * b - c;
            if (disc > 0f) dist = Mathf.Max(dist, -b + Mathf.Sqrt(disc) + 0.04f);
        }
        _eyeHoldFov = Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(EyeFov) * 0.5f) * want / dist));
        var at = eye.Centre + dir * dist;
        // rolled so the phone's top is the picture's top in the mirror: its up vector, mirrored in the eye's normal, then across the view
        var up = scr.Up - 2f * scr.Up.Dot(eye.Aim) * eye.Aim;
        up -= dir * up.Dot(dir);
        return new Transform3D(Basis.LookingAt(-dir, up.LengthSquared() > 1e-4f ? up.Normalized() : Vector3.Up), at);
    }

    /// <summary>
    /// The lens: from the game's low angle (contre-plongee) below the face looking up, which finds the face, closing in and rising
    /// (<paramref name="cover"/> 0 far, 1 held) to where the mirror shows the phone in the middle of the eye (<see cref="PhoneEyeHeld"/>).
    /// The world stays in the picture behind the head.
    /// </summary>
    private Transform3D PhoneEyeView(float cover)
    {
        if (!EyeScene(out var geo, out var scr) || !PhoneEyeFrame(out var eye, out _, out var outward, out float radius, out var front)) return _camera!.GlobalTransform;
        float up = Mathf.DegToRad(14f);
        var flat = MathX.Flat(front);
        flat = flat.LengthSquared() > 1e-4f ? flat.Normalized() : Vector3.Forward;
        var dir = (flat * Mathf.Cos(up) - Vector3.Up * Mathf.Sin(up) + outward * 0.12f).Normalized();
        // look at a point a little towards the face's middle, so the far eye stays in the picture
        var aim = eye - outward * (1.7f * radius);
        var at = aim + dir * (EyeStartRadii * radius);
        var far = new Transform3D(Basis.LookingAt(aim - at, Vector3.Up), at);
        var held = PhoneEyeHeld(geo, scr);
        return far.InterpolateWith(held, Mathf.SmoothStep(0f, 1f, cover));
    }

    // ------------------------------------------------------------------ the eye camera (#2400)

    private SubViewport? _eyePort;
    private Camera3D? _eyeCam;
    private Vector4 _eyeFitSent2 = Unsent4;
    private static readonly StringName EyeCamParam = "phone_eye_cam", EyeCamXfParam = "phone_eye_cam_xf", EyeFrameParam = "phone_eye_frame", DomeParam = "phone_eye_dome", HeadParam = "phone_eye_head", ScrParam = "phone_scr";

    /// <summary>The eye camera exists and renders (the checks and the frame-time measurement ask).</summary>
    internal bool EyeCamOn => _eyePort is { RenderTargetUpdateMode: SubViewport.UpdateMode.Always };

    /// <summary>The eye camera's picture, for the checks (null when it is off).</summary>
    internal Texture2D? EyeCamTexture => EyeCamOn ? _eyePort!.GetTexture() : null;

    /// <summary>The eye camera's viewport, for the checks' pictures.</summary>
    internal SubViewport? EyePort => _eyePort;

    /// <summary>The eye's and the phone's geometry in one line, for the checks' logs.</summary>
    internal string EyeReport() => EyeScene(out var e, out var s)
        ? $"eye {e.Centre} n {e.Normal} half {e.HalfW * 100f:F1} x {e.HalfH * 100f:F1} cm; phone {s.Centre} {(s.Centre - e.Centre).Length() * 100f:F0} cm away, half {s.HalfW * 100f:F1} x {s.HalfH * 100f:F1}; below the head's front {HeadFrontAngle(e, s):F0} deg, below the horizon {Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(-(s.Centre - e.Centre).Normalized().Dot(Vector3.Up), -1f, 1f))):F0} deg, mirror turned {Mathf.RadToDeg(e.Normal.AngleTo(e.Aim)):F0} deg, hold fov {_eyeHoldFov:F1}, aim {e.Aim} spread {e.Spread:F2}"
        : "no eye or phone";

    /// <summary>Where the screen's four corners (and its middle) fall in the eye camera's own picture, in pixels (checks: they must be where the key colour is).</summary>
    internal string EyeCamCorners()
    {
        if (_eyeCam == null || !ScreenGeometry(out var s)) return "no eye camera";
        var sb = new System.Text.StringBuilder();
        foreach (var (x, y) in new[] { (-1f, 1f), (1f, 1f), (1f, -1f), (-1f, -1f), (0f, 0f) })
            sb.Append(_eyeCam.UnprojectPosition(s.Centre + s.Right * (x * s.HalfW) + s.Up * (y * s.HalfH)).ToString("F0")).Append(' ');
        return sb.ToString();
    }

    private float HeadFrontAngle(in EyeGeo e, in ScreenGeo s)
    {
        if (!PhoneEyeFrame(out _, out _, out _, out _, out var front)) return 0f;
        var to = (s.Centre - e.Centre).Normalized();
        // the angle below the head's own forward, in the head's vertical plane: how far down the phone is from where the face looks
        var headUp = _walker!.GlobalBasis.Y.Normalized();
        return Mathf.RadToDeg(Mathf.Atan2(-to.Dot(headUp), to.Dot(front)));
    }

    /// <summary>For the frame-time measurement: keep the eye camera off while the phone is in the eyes.</summary>
    internal bool EyeCamForcedOff { get; set; }

    /// <summary>
    /// A small second camera at the eye films what the eye mirrors: the hands, arms, body and world (not the viewmodel, not the door
    /// portals' quads; the screen of the phone as a flat key colour). Square, wide, no antialiasing; it exists, and renders, only
    /// for the owner while the phone is open in the suit's eyes (or a trip goes through them), and is freed when it is not.
    /// </summary>
    private void StepEyeCam(bool on)
    {
        if (!on || EyeCamForcedOff || !EyeScene(out var eye, out var scr))
        {
            if (_eyePort != null && GodotObject.IsInstanceValid(_eyePort))
            {
                _eyePort.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
                _eyePort.QueueFree();
            }
            _eyePort = null;
            _eyeCam = null;
            return;
        }
        if (_eyePort == null)
        {
            _eyePort = new SubViewport
            {
                Name = "PhoneEyeView",
                Size = new Vector2I(EyeCamPixels, EyeCamPixels),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                HandleInputLocally = false,
                GuiDisableInput = true,
                Msaa3D = Viewport.Msaa.Disabled,
                PositionalShadowAtlasSize = 0,
            };
            AddChild(_eyePort);
            _eyeCam = new Camera3D
            {
                Name = "Camera",
                Fov = EyeCamFov,
                Near = 0.02f,
                Far = EyeCamFar,
                // the world as the mirrors see it, the own body too (first person puts it on its own layer), and the key bit
                CullMask = (0xFFFFFu & ~Items.HeldItemVisual.ViewmodelLayer & ~Interiors.DoorPortals.AllQuadLayers) | Avatar.OwnBody.Layer | EyeCamBit,
            };
            _eyePort.AddChild(_eyeCam);
            _eyeCam.MakeCurrent();
            RenderingServer.GlobalShaderParameterSet(EyeCamParam, _eyePort.GetTexture());
        }
        // a little out from the eye, looking at the phone: it keeps the head and its face band behind it
        var toPhone = (scr.Centre - eye.Centre).Normalized();
        var at = eye.Centre + eye.Normal * EyeCamLift;
        var up = Mathf.Abs(toPhone.Dot(Vector3.Up)) > 0.98f ? Vector3.Forward : Vector3.Up;
        var cam = new Transform3D(Basis.LookingAt(toPhone, up), at);
        _eyeCam!.GlobalTransform = cam;
        RenderingServer.GlobalShaderParameterSet(EyeCamXfParam, new Projection(cam.AffineInverse()));
        // the eye (columns: centre, right and 1 / half width, down and 1 / half height, normal) and the screen (centre and half width, right and half height, up, normal)
        RenderingServer.GlobalShaderParameterSet(EyeFrameParam, new Projection(new Vector4(eye.Centre.X, eye.Centre.Y, eye.Centre.Z, 0f),
            new Vector4(eye.Right.X, eye.Right.Y, eye.Right.Z, 1f / eye.HalfW), new Vector4(eye.Down.X, eye.Down.Y, eye.Down.Z, 1f / eye.HalfH),
            new Vector4(eye.Normal.X, eye.Normal.Y, eye.Normal.Z, 0f)));
        RenderingServer.GlobalShaderParameterSet(DomeParam, new Projection(new Vector4(eye.Aim.X, eye.Aim.Y, eye.Aim.Z, eye.Spread),
            new Vector4(eye.AimRight.X, eye.AimRight.Y, eye.AimRight.Z, 0f), new Vector4(eye.AimDown.X, eye.AimDown.Y, eye.AimDown.Z, 0f), Vector4.Zero));
        if (SuitHead() is { } head) RenderingServer.GlobalShaderParameterSet(HeadParam, new Vector4(head.Centre.X, head.Centre.Y, head.Centre.Z, head.Radius));
        RenderingServer.GlobalShaderParameterSet(ScrParam, new Projection(new Vector4(scr.Centre.X, scr.Centre.Y, scr.Centre.Z, scr.HalfW),
            new Vector4(scr.Right.X, scr.Right.Y, scr.Right.Z, scr.HalfH), new Vector4(scr.Up.X, scr.Up.Y, scr.Up.Z, 0f),
            new Vector4(scr.Normal.X, scr.Normal.Y, scr.Normal.Z, 0f)));
    }

    /// <summary>
    /// While the effect runs: the own head drawn for this lens, the eye camera, the reflection's texture and the window's fit in the shader's
    /// globals, and the figure's <c>face_phone</c>; all only when they change. <paramref name="strength"/> 0 puts everything back.
    /// </summary>
    private void ApplyPhoneEyes(float strength, float cover)
    {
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
        bool open = strength > 0.01f && PhoneEyeTexture != null;
        StepEyeCam(open);
        if (strength > 0f && PhoneEyeTexture is { } tex)
        {
            if (!ReferenceEquals(tex, _eyeTexSent))
            {
                RenderingServer.GlobalShaderParameterSet(EyeTexParam, tex);
                _eyeTexSent = tex;
            }
            var v = new Vector4(1f / Mathf.Tan(Mathf.DegToRad(EyeCamFov) * 0.5f), 1f, Phone.PhoneModel.InnerW / Phone.PhoneModel.InnerH, 0f);
            if (v != _eyeFitSent)
            {
                RenderingServer.GlobalShaderParameterSet(EyeFitParam, v);
                _eyeFitSent = v;
            }
        }
        // the eye that reflects is the shoulder side's: +1 the viewer's right one (the figure's left), -1 the other
        float side = _eyeLocal.X >= 0f ? 1f : -1f;
        SetFacePhone(_shotGlint > 0f ? new Vector4(_shotGlint, 0f, 1f, 0f) : PhoneEyeTexture == null || !open ? Vector4.Zero : new Vector4(strength, cover, 0f, side));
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
            && value.Z == _facePhoneSent.Z && value.W == _facePhoneSent.W && (value.X > 0f) == (_facePhoneSent.X > 0f)) return;
        _walker.SetInstanceShaderParameter(FacePhone, value);
        _facePhoneSent = value;
    }

    // ------------------------------------------------------------------ breathing (#2400)

    /// <summary>The open phone breathes: both wrists rise and sink by this much (m) at this many breaths a minute, calmer (x0.4) while the cursor is on the screen. In the arm pose, so arms, hands and phone move together on bones.</summary>
    internal const float BreathMetres = 0.0035f, BreathsPerMinute = 14f, BreathCalm = 0.4f, BreathStepMetres = 0.0005f;
    private float _breathAmp;

    /// <summary>The wrists' lift in metres for the open phone (the owner's own, off with Reduce motion), keyed to half a millimetre so a pose is made only when it moves.</summary>
    private float PhoneBreath(float dt)
    {
        bool on = IsMultiplayerAuthority() && !Npc && !XR.XrSession.Active && PhoneState == PhoneOpenState && !Core.GameSettings.Current.ReduceMotion;
        bool calm = PhoneTilt != Vector2.Zero || PhonePointTip != null;
        _breathAmp = Mathf.MoveToward(_breathAmp, on ? (calm ? BreathCalm : 1f) : 0f, dt / 0.6f);
        if (_breathAmp <= 0f) return 0f;
        float lift = _breathAmp * BreathMetres * 0.5f * (1f + Mathf.Sin((float)GameClock.Now * Mathf.Tau * BreathsPerMinute / 60f));
        return Mathf.Round(lift / BreathStepMetres) * BreathStepMetres;
    }

    /// <summary>The phone's origin and the item hand's, both in the figure's frame, for the checks (breathing must not slide the phone in the hand).</summary>
    internal (Vector3 Phone, Vector3 Hand)? PhoneAndHand() =>
        _phoneModel is { Visible: true } && _walker != null && HandLocal is { } hand ? (_walker.ToLocal(_phoneModel.GlobalPosition), hand.Origin) : null;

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
