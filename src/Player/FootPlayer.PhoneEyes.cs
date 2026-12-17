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
            return FindEye() && _eyeOk;
        }
    }

    /// <summary>
    /// Measures the shoulder side's eye of the figure as it is now, a suit's or a human's (#2400), once per figure; <c>_eyeOk</c> is the
    /// suit's big eyes the open phone is seen in. False without a figure to aim at.
    /// </summary>
    private bool FindEye()
    {
        if (_walker is not Avatar.SkinnedFigure { HasHead: true, Skin: { } skin } figure) return false;
        bool right = !Core.GameSettings.Current.LeftShoulder;
        if (skin != _eyeSkin || FursuitCode != _eyeSuit || right != _eyeRight)
        {
            _eyeSkin = skin;
            _eyeSuit = FursuitCode;
            _eyeRight = right;
            var suit = skin.Body.Shape.Fur > 0 ? Avatar.Fursuit.Decode(FursuitCode) : null;
            var face = Avatar.Face.FaceGenome.Preset(suit != null ? Avatar.FursuitColours.FaceOf(suit) : _walkPalette.Appearance.Face);
            (_eyeLocal, _eyeNormal, _eyeUnit) = Avatar.HumanMeshBuilder.FaceEye(skin.Body.Shape, face, right);
            float size = 1f + 0.14f * Mathf.Clamp(face.EyeSize, 0, 3);
            var half = EyeHalves[(int)face.Eyes];
            _eyeRx = half.X * size;
            _eyeRy = half.Y * size;
            _eyeOk = suit != null && face.Eyes is Avatar.Face.EyeShape.KemonoRound or Avatar.Face.EyeShape.ToonPie;
        }
        return figure.IsInsideTree();
    }

    /// <summary>Half the width and height of each <see cref="Avatar.Face.EyeShape"/> in face units: the shader's <c>FACE_EYES</c>, change both together.</summary>
    private static readonly Vector2[] EyeHalves =
    {
        new(1.45f, 1.75f), new(1.85f, 1.20f), new(1.70f, 1.40f), new(1.80f, 1.15f), new(0.95f, 0.95f), new(1.55f, 2.30f),
        new(1.70f, 1.45f), new(1.85f, 1.95f), new(2.40f, 1.70f), new(2.30f, 2.50f), new(2.40f, 2.80f),
    };

    /// <summary>The head as a sphere in the world, a suit's with its ears (<see cref="SuitHead"/>) or a human's with its hair; null without a figure.</summary>
    private (Vector3 Centre, float Radius)? HeadBall()
    {
        if (SuitHead() is { } suit) return suit;
        if (_walker is not Avatar.SkinnedFigure { HasHead: true } figure) return null;
        var head = figure.HeadPose;
        // a human head's profile runs from -0.022 to 0.276 (the hair's top) of 0.19 along the bone, 0.1 m to the front and back
        float scale = figure.Skin?.Body.Shape.Head ?? 1f;
        return (_walker.GlobalTransform * (head.Origin + head.Basis.Y * (0.65f * scale)), 0.85f * scale * head.Basis.Y.Length() * _walker.GlobalBasis.Y.Length());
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
    // The owner's schematic (test_output/eye_reflection/schematic.html) in an ideal frame V of the eye, carried onto the real eye: the picture
    // is the schematic's on every species, whichever way the eye faces. The numbers live here and in shaders/body/face.gdshaderinc
    // (PHONE_EYE_*): change both together.

    /// <summary>The eye's centre curve radius and rim curve k / 100 (cm), and its half size: the schematic's 9.4 x 10.2 cm eye, scaled onto the real one.</summary>
    internal const float EyeCurveR = 108f, EyeCurveK = 0.16f, EyeStrength = 0.9f;
    internal static readonly Vector2 EyeHalfCm = new(4.7f, 5.1f);

    /// <summary>The lens 10 cm from the eye, the phone 26 cm from the face (about 28 degrees below the horizon), the eye's pitch down and yaw out: the schematic's.</summary>
    internal const float EyeLensCm = 10f, EyePhoneCm = 26f, SchYawDeg = 14f, SchPitchDeg = 26f, SchHeadCm = 7.5f;

    /// <summary>How much wider than the head's sphere (muzzle and ears inside it) the lens keeps clear.</summary>
    private const float EyeLensClear = 1.4f;

    /// <summary>The two cameras' picture sides (px), the world one's view (wide: the rim of the dome throws the rays far off), the near one's half size (m) and its distance from the phone.</summary>
    /// <summary>The cameras cut the own head's pieces within this many head radii (an ear's tip or a tuft stands beyond the radius itself).</summary>
    private const float EyeHeadCut = 1.12f;
    /// <summary>The near picture's height for each pixel of the window's, and its shape: it films only what the eye shows of the phone's plane, so a texel is about a pixel.</summary>
    internal static float EyeNearScale = 1f;
    private const float EyeNearAspect = 1.5f;
    /// <summary>How far the near camera turns from looking at the phone to facing its glass squarely (1 is half way).</summary>
    internal static float EyeNearTurn = 4f;
    /// <summary>The world camera's size (px) behind a held phone, where it is only seen blurred, and alone in the eye on a trip's way out; how far it sees (m) and its field (degrees).</summary>
    internal static int EyeWorldPixels = 256, EyeWorldAlonePixels = 1024;
    /// <summary>The blurred landscape's size (px, the whole eye) and how far it spreads (one sigma, in the eye's half width).</summary>
    private const int EyeBlurPixels = 96;
    internal static float EyeBlur = 0.07f;
    internal static float EyeFarCap = 4000f, EyeWorldFov = 140f;
    /// <summary>The world camera films every this many frames; the near layer, with the hands, every <see cref="EyeNearEvery"/>, on the frames between (looked up by the phone's place as filmed: nothing slides).</summary>
    internal static int EyeWorldEvery = 4, EyeNearEvery = 2;
    /// <summary>For measuring only: 1 never films the world, 2 never films the near layer.</summary>
    internal static int EyeSkip;
    private int _eyeFrame;
    private const float NearTan = 4f, NearBehind = 0.2f;

    /// <summary>
    /// Visual-layer bits no object is on: the near camera has <see cref="EyeCamBit"/> (the phone's screen is a hole to it, the
    /// own head is left out), the world camera <see cref="EyeWorldBit"/> (the own head and body are left out). <see cref="PhoneLayer"/> is
    /// the phone model's alone: the world camera does not see it, every other camera does. Keep these the same in <c>avatar.gdshaderinc</c> and <c>PhoneModel</c>.
    /// </summary>
    internal const uint EyeCamBit = 1u << 24, EyeWorldBit = 1u << 25, PhoneLayer = 1u << 13;

    private static Vector3 ToEye(float r, float u, float f)
    {
        float yaw = Mathf.DegToRad(SchYawDeg), pit = Mathf.DegToRad(SchPitchDeg);
        float x = -r, y = u * Mathf.Cos(pit) + f * Mathf.Sin(pit), z = -u * Mathf.Sin(pit) + f * Mathf.Cos(pit);
        return new Vector3(x * Mathf.Cos(yaw) - z * Mathf.Sin(yaw), y, x * Mathf.Sin(yaw) + z * Mathf.Cos(yaw));
    }

    /// <summary>The schematic's lens and phone in V (cm): V's z is the eye's normal, x runs outward, y up.</summary>
    private readonly struct Ideal
    {
        public readonly Vector3 Lens, Centre, Right, Up, Normal;

        public Ideal(float phoneCm)
        {
            float a = Mathf.DegToRad(20f + (phoneCm - 18f));
            var pc = ToEye(SchHeadCm, -phoneCm * Mathf.Sin(a), phoneCm * Mathf.Cos(a));
            var head = ToEye(SchHeadCm, 0f, 0f);
            var upw = ToEye(0f, 1f, 0f);
            var rgt = ToEye(1f, 0f, 0f);
            var pn = (-pc + head * 0.4f).Normalized();
            var x = upw.Cross(pn);
            var pr = (x * (x.Dot(rgt) < 0f ? -1f : 1f)).Normalized();
            var pu = pn.Cross(pr).Normalized();
            if (pu.Dot(upw) < 0f) pu = -pu;
            Lens = new Vector3(-pc.X, -pc.Y, pc.Z).Normalized() * EyeLensCm;
            Centre = pc;
            Right = pr;
            Up = pu;
            Normal = pn;
        }
    }

    private static readonly Ideal Sch = new(EyePhoneCm);

    /// <summary>One eye's geometry in the world, and the ideal frame V of the schematic at it.</summary>
    private struct EyeGeo
    {
        /// <summary>The real eye's middle and normal, its outward and up tangents (in its plane) and its half size in metres.</summary>
        public Vector3 Centre, Normal, Vx, Vy;
        public float HalfW, HalfH;
        /// <summary>V's axes in the world (from the player's heading and the world's up), and +1 for a figure's left eye (the schematic's), -1 for the right (its mirror).</summary>
        public Vector3 AxX, AxY, AxZ;
        public float Mirror;
        /// <summary>Metres to the cm of the schematic: the real eye over the schematic's.</summary>
        public float Scale;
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
        if (!PhoneEyeFrame(out var centre, out var normal, out var outward, out _, out var front) || _walker is not Avatar.SkinnedFigure figure || HeadBall() is not { } head) return false;
        var g = _walker.GlobalTransform * figure.HeadPose;
        float unit = _eyeUnit * g.Basis.Y.Length();
        // the face's x runs to the viewer's right (the figure's left), y down
        var right = -g.Basis.X.Normalized();
        right = (right - normal * normal.Dot(right)).Normalized();
        var down = normal.Cross(right);
        if (down.Dot(-g.Basis.Y) < 0f) down = -down;
        var fw = MathX.Flat(front);
        fw = fw.LengthSquared() > 1e-4f ? fw.Normalized() : Vector3.Forward;
        var rw = fw.Cross(Vector3.Up).Normalized();
        float m = (centre - head.Centre).Dot(rw) > 0f ? -1f : 1f;   // the figure's right eye is the schematic's mirror
        var cr = ToEye(1f, 0f, 0f);
        var cu = ToEye(0f, 1f, 0f);
        var cf = ToEye(0f, 0f, 1f);
        Vector3 Axis(Vector3 e) => m * cr.Dot(e) * rw + cu.Dot(e) * Vector3.Up + cf.Dot(e) * fw;
        eye = new EyeGeo
        {
            Centre = centre, Normal = normal, Vx = right * (outward.Dot(right) < 0f ? -1f : 1f), Vy = -down,
            HalfW = _eyeRx * unit, HalfH = _eyeRy * unit,
            AxX = Axis(Vector3.Right), AxY = Axis(Vector3.Up), AxZ = Axis(Vector3.Back), Mirror = m,
        };
        eye.Scale = eye.HalfH / (EyeHalfCm.Y * 0.01f);
        return eye.HalfW > 1e-4f && eye.HalfH > 1e-4f;
    }

    /// <summary>The eye and the phone's screen.</summary>
    private bool EyeScene(out EyeGeo eye, out ScreenGeo scr)
    {
        scr = default;
        return EyeGeometry(out eye) && ScreenGeometry(out scr);
    }

    /// <summary>On a trip's way out (#2400) the phone is away: the eye reflects the world alone.</summary>
    private bool EyeWithoutPhone => _flightLeg == FlightOut;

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
    /// The schematic's maths for one point of the eye, <paramref name="qn"/> (-1..1 across outward and up, 1 at the rim): the dome's normal
    /// there, the ray from the lens reflected, met with the ideal phone. <paramref name="su"/> is where it lands on the screen, -1..1
    /// along its own right and up; false when the reflected ray misses the phone's plane. The shader's <c>face_phone_px</c> is this.
    /// </summary>
    private static bool IdealReflect(Vector2 qn, float halfWidthCm, float halfHeightCm, float mirror, out Vector2 su, out Vector3 refl)
    {
        su = Vector2.Zero;
        var q = qn * EyeHalfCm;
        float r2 = Mathf.Min(qn.LengthSquared(), 1f);
        var n = new Vector3(q.X * (1f / EyeCurveR + EyeCurveK * r2 * r2), q.Y * (1f / EyeCurveR + EyeCurveK * r2 * r2), 1f).Normalized();
        var p = new Vector3(q.X, q.Y, 0f);
        var d = (p - Sch.Lens).Normalized();
        refl = d - 2f * d.Dot(n) * n;
        float k = refl.Dot(Sch.Normal);
        if (Mathf.Abs(k) < 1e-5f) return false;
        float t = (Sch.Centre - p).Dot(Sch.Normal) / k;
        if (t <= 0f) return false;
        var loc = p + refl * t - Sch.Centre;
        su = new Vector2(loc.Dot(Sch.Right) / halfWidthCm * mirror, loc.Dot(Sch.Up) / halfHeightCm);
        return true;
    }

    /// <summary>A point of the window onto the eye: -1..1 across (outward) and up it; null off the eye.</summary>
    private Vector2? EyePointAt(in EyeGeo eye, Vector2 window)
    {
        if (_camera == null) return null;
        var from = _camera.ProjectRayOrigin(window);
        var ray = _camera.ProjectRayNormal(window);
        float dn = ray.Dot(eye.Normal);
        if (dn > -0.02f) return null;
        var off = from + ray * ((eye.Centre - from).Dot(eye.Normal) / dn) - eye.Centre;
        return new Vector2(off.Dot(eye.Vx) / eye.HalfW, off.Dot(eye.Vy) / eye.HalfH);
    }

    /// <summary>
    /// The phone screen's point (0..1 across and down, the texture's own) under a point of the window, through the reflection in the
    /// held eye: the shader's own steps. The screen is drawn with its u flipped (it reads), so a point's u is the flip too. Null off
    /// the eye or the screen, so a click elsewhere does nothing.
    /// </summary>
    private Vector2? PhoneEyeScreenPoint(Vector2 window)
    {
        if (!EyeScene(out var eye, out var scr) || EyePointAt(eye, window) is not { } qn || qn.Length() > 0.96f) return null;
        if (!IdealReflect(qn, scr.HalfW * 100f, scr.HalfH * 100f, eye.Mirror, out var su, out _)) return null;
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

    /// <summary>
    /// For the checks: the window points where the screen's four corners show, found by the same sweep, against where the schematic puts them
    /// (its eye points, brute-forced on a grid, projected through the player's view); the largest gap as a share of the eye's width in the window.
    /// </summary>
    internal (string Report, float Worst) EyeCornerReport()
    {
        if (_camera == null || !EyeScene(out var eye, out var scr)) return ("no eye or phone", 1f);
        var sb = new System.Text.StringBuilder();
        float worst = 0f;
        var left = _camera.UnprojectPosition(eye.Centre - eye.Vx * eye.HalfW);
        var rightPx = _camera.UnprojectPosition(eye.Centre + eye.Vx * eye.HalfW);
        float eyePx = left.DistanceTo(rightPx);
        foreach (var uv in new[] { new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.02f), new Vector2(0.98f, 0.98f), new Vector2(0.02f, 0.98f) })
        {
            var want = new Vector2(1f - 2f * uv.X, 1f - 2f * uv.Y);   // su: the texture's u is flipped
            // the schematic's eye point for that corner
            Vector2? q = null;
            float bd = 0.05f;
            for (int i = -48; i <= 48; i++)
                for (int j = -48; j <= 48; j++)
                {
                    var qn = new Vector2(i, j) / 50f;
                    if (qn.Length() > 0.96f || !IdealReflect(qn, scr.HalfW * 100f, scr.HalfH * 100f, eye.Mirror, out var su, out _)) continue;
                    if (su.DistanceTo(want) < bd) { bd = su.DistanceTo(want); q = qn; }
                }
            var win = PhoneEyeWindowOf(uv);
            if (q is not { } qq || win is not { } w)
            {
                sb.Append($"{uv}: none ");
                worst = 1f;
                continue;
            }
            var expect = _camera.UnprojectPosition(eye.Centre + eye.Vx * (qq.X * eye.HalfW) + eye.Vy * (qq.Y * eye.HalfH));
            float gap = expect.DistanceTo(w) / eyePx;
            worst = Mathf.Max(worst, gap);
            sb.Append($"{uv}: schematic {expect:F0} game {w:F0} gap {gap:P1}; ");
        }
        return (sb.ToString(), worst);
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

    /// <summary>The held lens's field of view (vertical, degrees): 34, narrowed when the lens has to stand further out to clear the head; and its near plane, just in front of the eye.</summary>
    private float _eyeHoldFov = EyeFov, _eyeHoldNear = 0.02f;
    internal static float NearBefore = 0.02f;
    internal static bool LensTest;

    /// <summary>
    /// The lens as held: the schematic's (10 cm from the eye along the phone's direction mirrored about the eye's normal, looking at the eye)
    /// carried rigidly from V onto the real eye's own frame, the distance scaled with the real eye. Kept clear of the suit's head, muzzle
    /// and ears (their sphere): pushed out along the same line, the view narrowed by as much, so the eye keeps its size. Its near plane
    /// is just in front of the eye, so nothing between lens and eye can cover it.
    /// </summary>
    private Transform3D PhoneEyeHeld(in EyeGeo eye)
    {
        var ld = LensTest ? new Vector3(0f, 0f, 1f) : Sch.Lens / EyeLensCm;
        var dir = (eye.Vx * ld.X + eye.Vy * ld.Y + eye.Normal * ld.Z).Normalized();
        float want = EyeLensCm * 0.01f * eye.Scale;
        float dist = ClearHead(eye, dir, want);
        if (dist > want * LensTiltMaxPush && ld.Z < 0.999f)
        {
            // a head with big ears hanging at its sides (a dog's) has them across the schematic's tilted lens: it looks straight at the eye instead
            ld = new Vector3(0f, 0f, 1f);
            dir = eye.Normal;
            dist = ClearHead(eye, dir, want);
        }
        _eyeHoldFov = Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(EyeFov) * 0.5f) * want / dist));
        _eyeHoldNear = Mathf.Max(0.02f, dist - NearBefore);
        // the schematic's view basis (right = forward x up, in V), in the real eye's frame
        var cz = -ld;
        var cx = cz.Cross(Vector3.Up).Normalized();
        var cy = cx.Cross(cz);
        Vector3 vx = eye.Vx, vy = eye.Vy, vn = eye.Normal;
        Vector3 W(Vector3 v) => vx * v.X + vy * v.Y + vn * v.Z;
        var wx = W(cx);
        var wy = W(cy);
        if (wx.Cross(wy).Dot(dir) < 0f) wx = -wx;
        return new Transform3D(new Basis(wx, wy, dir), eye.Centre + dir * dist);
    }

    /// <summary>How far the lens may be pushed out to clear the head before it gives up the schematic's tilt (a share of the lens distance).</summary>
    private const float LensTiltMaxPush = 1.3f;

    /// <summary>The lens distance along <paramref name="dir"/>: <paramref name="want"/>, or further when the head's sphere (ears and all) is in the way.</summary>
    private float ClearHead(in EyeGeo eye, Vector3 dir, float want)
    {
        float dist = want;
        if (HeadBall() is { } head)
        {
            var o = eye.Centre - head.Centre;
            float rad = head.Radius * EyeLensClear, b = o.Dot(dir), c = o.LengthSquared() - rad * rad;
            float disc = b * b - c;
            if (disc > 0f) dist = Mathf.Max(dist, -b + Mathf.Sqrt(disc) + 0.04f);
        }
        return dist;
    }

    /// <summary>
    /// The lens: from the game's low angle (contre-plongee) below the face looking up, which finds the face, closing in and rising
    /// (<paramref name="cover"/> 0 far, 1 held) to the schematic's lens at the eye (<see cref="PhoneEyeHeld"/>).
    /// The world stays in the picture behind the head.
    /// </summary>
    private Transform3D PhoneEyeView(float cover)
    {
        if (!EyeScene(out var geo, out _) || !PhoneEyeFrame(out var eye, out _, out var outward, out float radius, out var front)) return _camera!.GlobalTransform;
        float up = Mathf.DegToRad(14f);
        var flat = MathX.Flat(front);
        flat = flat.LengthSquared() > 1e-4f ? flat.Normalized() : Vector3.Forward;
        var dir = (flat * Mathf.Cos(up) - Vector3.Up * Mathf.Sin(up) + outward * 0.12f).Normalized();
        // look at a point a little towards the face's middle, so the far eye stays in the picture
        var aim = eye - outward * (1.7f * radius);
        var at = aim + dir * (EyeStartRadii * radius);
        var far = new Transform3D(Basis.LookingAt(aim - at, Vector3.Up), at);
        var held = PhoneEyeHeld(geo);
        return far.InterpolateWith(held, Mathf.SmoothStep(0f, 1f, cover));
    }

    // ------------------------------------------------------------------ the two eye cameras (#2400)

    private SubViewport? _worldPort, _nearPort, _blurPort;
    private bool _worldSharp;
    private Camera3D? _worldCam, _nearCam;
    private static readonly StringName EyeCamParam = "phone_eye_cam", EyeWorldParam = "phone_eye_world", EyeCamXfParam = "phone_eye_cam_xf", WorldXfParam = "phone_world_xf",
        EyeFrameParam = "phone_eye_frame", DomeParam = "phone_eye_dome", IdealParam = "phone_ideal", AxesParam = "phone_v_axes", HeadParam = "phone_eye_head",
        HideParam = "phone_world_hide", ScrParam = "phone_scr";

    /// <summary>The eye cameras exist and render (the checks and the frame-time measurement ask).</summary>
    internal bool EyeCamOn => _nearPort is { RenderTargetUpdateMode: SubViewport.UpdateMode.Always };

    /// <summary>The near layer's and the world's pictures, for the checks (null when off).</summary>
    internal Texture2D? EyeCamTexture => EyeCamOn ? _nearPort!.GetTexture() : null;
    internal Texture2D? EyeWorldTexture => EyeCamOn ? _worldPort!.GetTexture() : null;

    /// <summary>The near camera's viewport, for the checks' pictures.</summary>
    internal SubViewport? EyePort => _nearPort;
    internal SubViewport? EyeWorldPort => _worldPort;

    /// <summary>The eye's and the phone's geometry in one line, for the checks' logs.</summary>
    internal string EyeReport() => EyeScene(out var e, out var s)
        ? $"eye {e.Centre} n {e.Normal} half {e.HalfW * 100f:F1} x {e.HalfH * 100f:F1} cm, {(e.Mirror > 0f ? "left" : "right")} eye (ideal frame scale {e.Scale:F2}); real phone {(s.Centre - e.Centre).Length() * 100f:F0} cm away, {PhoneBelowHorizon(e, s):F0} deg below the horizon, half {s.HalfW * 100f:F1} x {s.HalfH * 100f:F1}; hold fov {_eyeHoldFov:F1} near {_eyeHoldNear:F2}; {LensNote(e)}"
        : "no eye or phone";

    private string LensNote(in EyeGeo e)
    {
        var lens = PhoneEyeHeld(e);
        var head = SuitHead();
        return $"lens {(lens.Origin - e.Centre).Length() * 100f:F0} cm from the eye, {(head is { } h ? (lens.Origin - h.Centre).Length() * 100f : 0f):F0} cm from the head's middle (radius {(head?.Radius ?? 0f) * 100f:F0}), looks {(-lens.Basis.Z).Dot((e.Centre - lens.Origin).Normalized()):F2} at the eye";
    }

    private static float PhoneBelowHorizon(in EyeGeo e, in ScreenGeo s) =>
        Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(-(s.Centre - e.Centre).Normalized().Dot(Vector3.Up), -1f, 1f)));

    /// <summary>For the frame-time measurement: keep the eye cameras off while the phone is in the eyes.</summary>
    internal bool EyeCamForcedOff { get; set; }

    private Phone.PhoneModel? _layerModel;

    private static void SetLayersDeep(Node n, uint layers)
    {
        if (n is VisualInstance3D v) v.Layers = layers;
        foreach (var c in n.GetChildren()) SetLayersDeep(c, layers);
    }

    private static readonly StringName BlurTexParam = "world_tex", BlurSigmaParam = "sigma";
    private static ShaderMaterial? _blurMat;

    /// <summary>The landscape behind a held phone (<c>phone_eye_blur.gdshader</c>): a small picture of the whole eye, the world camera's blurred evenly over it.</summary>
    private static SubViewport NewBlurPort()
    {
        _blurMat ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/body/phone_eye_blur.gdshader") };
        _blurMat.SetShaderParameter(BlurSigmaParam, EyeBlur);
        var port = new SubViewport
        {
            Name = "PhoneEyeBlur", Size = new Vector2I(EyeBlurPixels, EyeBlurPixels), RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            HandleInputLocally = false, GuiDisableInput = true, Disable3D = true, UseHdr2D = true,
        };
        port.AddChild(new ColorRect { Size = new Vector2(EyeBlurPixels, EyeBlurPixels), Material = _blurMat });
        return port;
    }

    /// <summary>The near picture's size: about a texel for each pixel of the window, in steps so a resize does not make a new one every frame.</summary>
    private Vector2I NearSize()
    {
        int h = Mathf.Clamp(Mathf.CeilToInt(GetWindow().Size.Y * EyeNearScale / 64f) * 64, 384, 1600);
        return new Vector2I(Mathf.RoundToInt(h * EyeNearAspect), h);
    }

    /// <summary>
    /// The part of the phone's plane the held eye shows in the window, as the near camera sees it (tangents: middle and half size): the rays of the
    /// window's edge, reflected, on the real phone's plane. Never wider than <see cref="NearTan"/>.
    /// </summary>
    private static (Vector2 Mid, Vector2 Half) NearCrop(in Transform3D view, in ScreenGeo scr, float mirror)
    {
        Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
        for (int i = 0; i < 24; i++)
        {
            float a = Mathf.Tau * i / 24f;
            var qn = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * EyeNearCols;
            qn.Y = Mathf.Clamp(qn.Y, -EyeNearRows, EyeNearRows);
            if (!IdealReflect(qn, scr.HalfW * 100f, scr.HalfH * 100f, mirror, out var su, out _)) continue;
            su = su.Clamp(new Vector2(-EyeNearSide, -EyeNearSide), new Vector2(EyeNearSide, EyeNearTop));
            var p = view * (scr.Centre + scr.Right * (su.X * scr.HalfW) + scr.Up * (su.Y * scr.HalfH));
            var t = new Vector2(p.X, p.Y) / Mathf.Max(-p.Z, 0.02f);
            lo = lo.Min(t);
            hi = hi.Max(t);
        }
        lo = lo.Clamp(new Vector2(-NearTan, -NearTan), new Vector2(0f, 0f));
        hi = hi.Clamp(new Vector2(0f, 0f), new Vector2(NearTan, NearTan));
        var half = (hi - lo) * 0.5f;
        half = new Vector2(Mathf.Max(half.X, half.Y * EyeNearAspect), Mathf.Max(half.Y, half.X / EyeNearAspect));
        return ((lo + hi) * 0.5f, half);
    }

    /// <summary>How far up and down the eye the window shows it (a share of its half height; 34 degrees at 10 cm is 0.6).</summary>
    private const float EyeNearRows = 0.62f, EyeNearCols = 0.75f;

    /// <summary>How far above the phone's middle hands are filmed (its half heights): they come from below.</summary>
    private const float EyeNearTop = 1.6f, EyeNearSide = 3.6f;

    private SubViewport NewEyePort(string name, Vector2I size, bool transparent) => new()
    {
        Name = name,
        Size = size,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
        HandleInputLocally = false,
        GuiDisableInput = true,
        Msaa3D = transparent ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled,   // the near layer's outlines (hands, sleeves, phone) are smooth; the world is seen blurred
        PositionalShadowAtlasSize = 0,
        TransparentBg = transparent,
        MeshLodThreshold = transparent ? 0f : 6f,   // the world seen in an eye does not need the finest meshes
        UseHdr2D = true,   // linear, no tone map: the eye's surface is tone mapped once, like the direct view
    };

    /// <summary>
    /// Two small cameras film what the eye mirrors, in two layers: the world (at the eye, level along the heading, very wide, no own body and no
    /// phone; behind a held phone only a small blurred copy of it is shown), and the near layer (from the eye, cropped to what it shows of the phone's
    /// plane, transparent: the own body, head left out, and the phone, whose screen is a hole). They exist, and render, only for the owner while the phone is open in the suit's eyes (or a trip goes through them),
    /// and are freed when it is not.
    /// </summary>
    private void StepEyeCam(bool on)
    {
        bool alone = EyeWithoutPhone;
        EyeGeo eye = default;
        ScreenGeo scr = default;
        if (!on || EyeCamForcedOff || !(alone ? EyeGeometry(out eye) : EyeScene(out eye, out scr)))
        {
            if (_worldPort == null && _layerModel == null) return;
            foreach (var port in new[] { _worldPort, _nearPort, _blurPort })
                if (port != null && GodotObject.IsInstanceValid(port))
                {
                    port.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
                    port.QueueFree();
                }
            _worldPort = _nearPort = _blurPort = null;
            _worldCam = _nearCam = null;
            if (_layerModel != null && GodotObject.IsInstanceValid(_layerModel)) SetLayersDeep(_layerModel, 1u);
            _layerModel = null;
            return;
        }
        if (_phoneModel != null && !ReferenceEquals(_layerModel, _phoneModel))
        {
            _layerModel = _phoneModel;
            SetLayersDeep(_phoneModel, PhoneLayer);
        }
        uint worldMask = 0xFFFFFu & ~Items.HeldItemVisual.ViewmodelLayer & ~Interiors.DoorPortals.AllQuadLayers & ~Avatar.OwnBody.Layer & ~PhoneLayer;
        uint nearMask = (0xFFFFFu & ~Items.HeldItemVisual.ViewmodelLayer & ~Interiors.DoorPortals.AllQuadLayers) | Avatar.OwnBody.Layer;
        if (_worldPort == null)
        {
            _blurPort = NewBlurPort();
            AddChild(_blurPort);
            _worldPort = NewEyePort("PhoneEyeWorld", new Vector2I(EyeWorldPixels, EyeWorldPixels), false);
            _blurPort.AddChild(_worldPort);   // inside it: a viewport is drawn after those in it, so the copy is of this frame's picture
            _worldCam = new Camera3D { Name = "Camera", Fov = EyeWorldFov, Near = 0.05f, Far = _camera?.Far ?? 4000f, CullMask = worldMask | EyeWorldBit };
            // the same sky, haze and light as the player's own view, but linear (no tone map): the eye's surface is tone mapped once, with the rest of the picture
            if ((_camera?.Environment ?? _camera?.GetWorld3D()?.Environment) is { } sceneEnv && sceneEnv.Duplicate() is Godot.Environment linear)
            {
                linear.TonemapMode = Godot.Environment.ToneMapper.Linear;
                // the post effects cost a pass per viewport and a reflection in an eye does not need them
                linear.GlowEnabled = false; linear.SsaoEnabled = false; linear.SsilEnabled = false; linear.SsrEnabled = false; linear.SdfgiEnabled = false;
                linear.VolumetricFogEnabled = false; linear.AdjustmentEnabled = false;
                _worldCam.Environment = linear;
            }
            _worldPort.AddChild(_worldCam);
            _worldCam.MakeCurrent();
            _blurMat!.SetShaderParameter(BlurTexParam, _worldPort.GetTexture());
            RenderingServer.GlobalShaderParameterSet(EyeWorldParam, _blurPort.GetTexture());
            _worldSharp = false;
            _nearPort = NewEyePort("PhoneEyeNear", NearSize(), true);
            AddChild(_nearPort);
            _nearCam = new Camera3D
            {
                Name = "Camera", KeepAspect = Camera3D.KeepAspectEnum.Height,
                Near = 0.05f, Far = 1f, CullMask = nearMask | EyeCamBit,
                // nothing behind the near layer: transparent, no sky
                Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 0, 0), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.72f, 0.74f, 0.78f), AmbientLightEnergy = 1f },
            };
            _nearPort.AddChild(_nearCam);
            _nearCam.MakeCurrent();
            RenderingServer.GlobalShaderParameterSet(EyeCamParam, _nearPort.GetTexture());
        }
        // the world: at the eye, level along the heading
        var look = EyeHeading(eye);
        var wxf = new Transform3D(Basis.LookingAt(look, Vector3.Up), eye.Centre + eye.Normal * 0.01f);
        // the world is far and changes slowly: filmed every EyeWorldEvery frames, its pose and the shader's copy of it moving together
        _worldCam!.Far = Mathf.Min(_camera?.Far ?? 4000f, EyeFarCap);
        if (_worldCam.Fov != EyeWorldFov) _worldCam.Fov = EyeWorldFov;
        int worldPx = alone ? EyeWorldAlonePixels : EyeWorldPixels;
        if (_worldPort!.Size.X != worldPx)
        {
            _worldPort.Size = new Vector2I(worldPx, worldPx);
            _worldPort.MeshLodThreshold = alone ? 2f : 6f;
            _worldPort.Msaa3D = alone ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
            _eyeFrame = 0;   // filmed now, not in a few frames
        }
        if (alone != _worldSharp)
        {
            _worldSharp = alone;
            RenderingServer.GlobalShaderParameterSet(EyeWorldParam, (alone ? _worldPort : _blurPort!).GetTexture());
        }
        int phase = _eyeFrame++ % EyeWorldEvery;
        if (phase == 0 && EyeSkip is not (1 or 3))
        {
            _worldCam.GlobalTransform = wxf;
            // accessories next to the eye (a dog's flat ears are meshes of their own, not the figure's) would fill the picture: the camera starts beyond the head
            float worldNear = HeadBall() is { } wh ? wh.Radius + 0.05f : 0.05f;
            if (!Mathf.IsEqualApprox(_worldCam.Near, worldNear)) _worldCam.Near = worldNear;
            RenderingServer.GlobalShaderParameterSet(WorldXfParam, new Projection(wxf.AffineInverse()));
            _worldPort!.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        if (!alone && phase % 2 == 0) _blurPort!.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;   // as the head turns, from the world as last filmed
        if (!alone && phase % EyeNearEvery == EyeNearEvery - 1 && EyeSkip is not (2 or 3))
        {
            // from the eye, turned a good way to face the phone squarely: seen at its slant, the screen would be a few texels wide
            var nfrom = eye.Centre + eye.Normal * 0.02f;
            var toPhone = (scr.Centre - nfrom).Normalized();
            var nxf = new Transform3D(Basis.LookingAt((toPhone - scr.Normal * EyeNearTurn).Normalized(), scr.Up), nfrom);
            float tilt = toPhone.Dot(-nxf.Basis.Z);
            _nearCam!.GlobalTransform = nxf;
            // nothing nearer than the head's own pieces (an ear's tip, a tuft) is filmed: the arms and the phone are further away
            float nearPlane = (0.03f + 0.07f * Mathf.Min(eye.Scale, 2f)) * tilt;
            var nearSize = NearSize();
            if (_nearPort!.Size != nearSize) _nearPort.Size = nearSize;
            var view = nxf.AffineInverse();
            var (mid, half) = NearCrop(view, scr, eye.Mirror);
            _nearCam.SetFrustum(2f * half.Y * nearPlane, mid * nearPlane, nearPlane, nxf.Origin.DistanceTo(scr.Centre) * tilt + NearBehind);   // the hands behind the phone, not the ground
            // a point in the near camera's space, its x and y over the depth now -1..1 across the crop
            RenderingServer.GlobalShaderParameterSet(EyeCamXfParam, new Projection(new Vector4(1f / half.X, 0f, 0f, 0f), new Vector4(0f, 1f / half.Y, 0f, 0f),
                new Vector4(mid.X / half.X, mid.Y / half.Y, 1f, 0f), new Vector4(0f, 0f, 0f, 1f)) * new Projection(view));
            RenderingServer.GlobalShaderParameterSet(ScrParam, new Projection(new Vector4(scr.Centre.X, scr.Centre.Y, scr.Centre.Z, scr.HalfW),
                new Vector4(scr.Right.X, scr.Right.Y, scr.Right.Z, scr.HalfH), new Vector4(scr.Up.X, scr.Up.Y, scr.Up.Z, 0f),
                new Vector4(scr.Normal.X, scr.Normal.Y, scr.Normal.Z, 0f)));
            _nearPort!.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        // the eye (columns: centre, outward tangent and 1 / half width, up tangent and 1 / half height, normal)
        RenderingServer.GlobalShaderParameterSet(EyeFrameParam, new Projection(new Vector4(eye.Centre.X, eye.Centre.Y, eye.Centre.Z, 0f),
            new Vector4(eye.Vx.X, eye.Vx.Y, eye.Vx.Z, 1f / eye.HalfW), new Vector4(eye.Vy.X, eye.Vy.Y, eye.Vy.Z, 1f / eye.HalfH),
            new Vector4(eye.Normal.X, eye.Normal.Y, eye.Normal.Z, 0f)));
        RenderingServer.GlobalShaderParameterSet(DomeParam, new Projection(new Vector4(Sch.Lens.X, Sch.Lens.Y, Sch.Lens.Z, 0f), new Vector4(alone ? 0f : 1f, 0f, 0f, 0f), Vector4.Zero, Vector4.Zero));
        RenderingServer.GlobalShaderParameterSet(IdealParam, new Projection(new Vector4(Sch.Centre.X, Sch.Centre.Y, Sch.Centre.Z, scr.HalfW * 100f),
            new Vector4(Sch.Right.X, Sch.Right.Y, Sch.Right.Z, scr.HalfH * 100f), new Vector4(Sch.Up.X, Sch.Up.Y, Sch.Up.Z, 0f),
            // a phone with no normal is met by no ray: the shader leaves the near layer out
            alone ? Vector4.Zero : new Vector4(Sch.Normal.X, Sch.Normal.Y, Sch.Normal.Z, 0f)));
        RenderingServer.GlobalShaderParameterSet(AxesParam, new Projection(new Vector4(eye.AxX.X, eye.AxX.Y, eye.AxX.Z, 0f),
            new Vector4(eye.AxY.X, eye.AxY.Y, eye.AxY.Z, 0f), new Vector4(eye.AxZ.X, eye.AxZ.Y, eye.AxZ.Z, 0f), new Vector4(0f, 0f, 0f, eye.Mirror)));
        if (HeadBall() is { } head) RenderingServer.GlobalShaderParameterSet(HeadParam, new Vector4(head.Centre.X, head.Centre.Y, head.Centre.Z, head.Radius * EyeHeadCut));
        var body = GlobalPosition + Vector3.Up * 0.9f;
        RenderingServer.GlobalShaderParameterSet(HideParam, new Vector4(body.X, body.Y, body.Z, 1.1f));
    }

    /// <summary>
    /// How much of the phone's screen the near layer hides from the eye (#2400): the share of the screen's area where the near camera sees
    /// something over the screen's hole (arms, hands, a thumb), and how many of the Home's six tile centres that is. Read back from the
    /// near camera's picture, so it is the arms as the eye will mirror them.
    /// </summary>
    internal (float Share, int Tiles, string Note) EyeCoverage()
    {
        if (_nearPort == null || _nearCam == null || !EyeScene(out _, out var scr)) return (0f, 0, "no near layer");
        var img = _nearPort.GetTexture().GetImage();
        if (img == null) return (0f, 0, "no picture");
        bool Free(Vector2 uv)
        {
            // uv 0..1 across and down the screen
            var p = scr.Centre + scr.Right * ((uv.X * 2f - 1f) * scr.HalfW) + scr.Up * ((1f - uv.Y * 2f) * scr.HalfH);
            var px = _nearCam.UnprojectPosition(p);
            int x = Mathf.Clamp((int)px.X, 0, img.GetWidth() - 1), y = Mathf.Clamp((int)px.Y, 0, img.GetHeight() - 1);
            return img.GetPixel(x, y).A < 0.5f;
        }
        int total = 0, covered = 0;
        for (int j = 0; j < 24; j++)
            for (int i = 0; i < 40; i++)
            {
                total++;
                if (!Free(new Vector2((i + 0.5f) / 40f, (j + 0.5f) / 24f))) covered++;
            }
        // the Home's 3 x 2 big tiles (the eyes layout): their centres, a third across and a half up and down
        int tiles = 0;
        foreach (var uv in new[] { new Vector2(1f / 6f, 0.62f), new Vector2(0.5f, 0.62f), new Vector2(5f / 6f, 0.62f), new Vector2(1f / 6f, 0.86f), new Vector2(0.5f, 0.86f), new Vector2(5f / 6f, 0.86f) })
            if (!Free(uv)) tiles++;
        return ((float)covered / total, tiles, $"{covered} of {total} samples");
    }

    /// <summary>The player's heading (level, forward) from the ideal frame: V's forward is its (pitch down, yaw out) turned back.</summary>
    private Vector3 EyeHeading(in EyeGeo eye)
    {
        var f = ToEye(0f, 0f, 1f);   // forward, in V
        var w = eye.AxX * f.X + eye.AxY * f.Y + eye.AxZ * f.Z;
        w = MathX.Flat(w);
        return w.LengthSquared() > 1e-4f ? w.Normalized() : Vector3.Forward;
    }

    /// <summary>
    /// While the effect runs: the own head drawn for this lens, the eye cameras, the reflection's texture and the cameras' fit in the shader's
    /// globals, and the figure's <c>face_phone</c>; all only when they change. <paramref name="strength"/> 0 puts everything back.
    /// </summary>
    private void ApplyPhoneEyes(float strength, float cover)
    {
        if (_flightLeg == 0) ShowPhoneEyes(strength, cover, 0f);   // a trip's flight (FootPlayer.PhoneFlight.cs) has them meanwhile
    }

    /// <summary>The same, with <paramref name="hold"/> 0..1: the lids held open, on a trip's flight (any eye reflects then, a human's too); <paramref name="cover"/> over 1 is how far the pupil has opened over the eye.</summary>
    private void ShowPhoneEyes(float strength, float cover, float hold)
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
            var v = new Vector4(1f / Mathf.Tan(Mathf.DegToRad(EyeWorldFov) * 0.5f), 1f, Phone.PhoneModel.InnerW / Phone.PhoneModel.InnerH, 0f);
            if (v != _eyeFitSent)
            {
                RenderingServer.GlobalShaderParameterSet(EyeFitParam, v);
                _eyeFitSent = v;
            }
        }
        // the eye that reflects is the shoulder side's: +1 the viewer's right one (the figure's left), -1 the other
        float side = _eyeLocal.X >= 0f ? 1f : -1f;
        SetFacePhone(_shotGlint > 0f ? new Vector4(_shotGlint, 0f, 1f, 0f) : PhoneEyeTexture == null || !open ? new Vector4(0f, 0f, -hold, 0f) : new Vector4(strength, cover, -hold, side));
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
        if (!float.IsNaN(_facePhoneSent.X) && Mathf.Abs(value.X - _facePhoneSent.X) < 0.01f && Mathf.Abs(value.Y - _facePhoneSent.Y) < 0.005f
            && Mathf.Abs(value.Z - _facePhoneSent.Z) < 0.02f && value.W == _facePhoneSent.W && (value.X > 0f) == (_facePhoneSent.X > 0f)) return;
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
        bool calm = PhoneCursorOnScreen || PhoneTilt != Vector2.Zero || PhonePointTip != null;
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
