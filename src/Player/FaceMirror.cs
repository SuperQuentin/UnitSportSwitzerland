using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Player;

/// <summary>
/// The first-person face mirror (#2495, docs/notes/avatar/face-mirror.md): a small window at the bottom left that slides
/// up from the screen's edge while the player's own picked face (<see cref="FootPlayer.HeldFace"/>) is held or an emote or a
/// dance plays (<see cref="FootPlayer.DanceId"/>), lingers a couple of seconds after it, then slides back down. It shows the
/// player's own figure, the face close up or the body further out (<see cref="Subject"/>), and the effects over the head, which the eye itself never sees (the figure is on <see cref="OwnBody.Layer"/>), through a small
/// <see cref="SubViewport"/> sharing the world with a camera that draws that layer only: no second render of the world.
/// Local only, built the first time a face is picked, rendering only while it is on screen. The timing is
/// <see cref="FaceMirrorWindow"/>.
/// </summary>
public partial class FaceMirror : CanvasLayer
{
    // the HUD's corner: left gutter 16 px as the chat; above the health and air bars (PlayerFeel: up to 44 px)
    private const float PcWidth = 160f, PcHeight = 182f, PcLeft = 16f, PcBottom = 56f;
    /// <summary>The picture's pixels a display pixel has: the face's pixels stay clean under the rounded mask.</summary>
    private const float Supersample = 2f;
    // touch: above the floating stick's resting place (TouchLayout.StickHomeMm 20 mm up, 12 mm radius), 14 mm wide
    private const float TouchWidthMm = 14f, TouchBottomMm = 35f;

    private const float FovDegrees = 30f;
    /// <summary>The effects over the head reach this high over its mount and this far to a side, m (<c>head_fx.gdshader</c>), whatever the head's size.</summary>
    private const float FxTop = 0.5f, FxSide = 0.34f;
    /// <summary>How fast the view eases out to take in the effects and back in to the face.</summary>
    private const float ZoomRate = 5f;
    /// <summary>While the singer holds the microphone the picture reaches this far under the head's middle and is this wide, m: the grille and the hand under the chin.</summary>
    private const float MicDrop = 0.27f, MicWidth = 0.44f;
    /// <summary>The view of the body: from the waist for a gesture, from under the feet for a dance, to this far over the head for raised arms, m.</summary>
    private const float GestureFrom = 0.75f, DanceFrom = -0.12f, ArmsOver = 0.3f;
    private static readonly Color Backdrop = new(0.46f, 0.53f, 0.63f);

    /// <summary>What the window shows: the face close up, a gesture from the waist up, a dance whole.</summary>
    public enum Subject { None, Face, Gesture, Dance }

    /// <summary>What it shows, or showed last, for probes.</summary>
    public Subject Showing => _subject;

    private static Shader? _shader;

    private readonly FootPlayer _owner;
    private readonly FaceMirrorWindow _window = new();
    private Control? _frame;
    private SubViewport? _port;
    private Camera3D? _camera;
    private ShaderMaterial? _glass;
    private Vector2 _home;
    private float _canvasHeight, _shownAt = -1f;
    /// <summary>The camera does not see the singer's face (third person, #2501), with the hysteresis of <see cref="FaceMirrorWindow.FaceHidden"/>.</summary>
    private bool _faceHidden;
    private Vector2I _canvas;
    private float _aspect = 0.88f, _fxMix, _micMix, _bodyMix, _bodyFrom;
    private Subject _subject = Subject.Face;
    private bool _framed;

    public FaceMirror(FootPlayer owner)
    {
        _owner = owner;
        Name = "FaceMirror";
        Layer = 3;   // under the health bars (4), the wheel (6), the inventory (12) and the touch controls (13)
    }

    /// <summary>The window is on screen, in any part: the picture is rendered and the face looks at it.</summary>
    public bool Active => _window.Active;

    /// <summary>0 away .. 1 fully up, for probes.</summary>
    public float Position => _window.Position;

    /// <summary>The picture is being rendered (the window is up and the HUD shown), for probes.</summary>
    public bool Rendering => _port is { RenderTargetUpdateMode: SubViewport.UpdateMode.Always };

    /// <summary>The picture's camera, for probes (null before the first time the window is needed).</summary>
    public Camera3D? PictureCamera => _camera;

    /// <summary>The window's rectangle on the screen, for probes (empty before it is built).</summary>
    public Rect2 Rect => _frame != null ? new Rect2(_frame.Position, _frame.Size) : default;

    /// <summary>The window's picture, for probes.</summary>
    public SubViewport? Picture => _port;

    /// <summary>Where the face looks while the window is up: the lens of the picture's camera.</summary>
    public Vector3 LookTarget => _camera is { } c && c.IsInsideTree() ? c.GlobalPosition : _owner.GlobalPosition;

    public override void _Process(double delta)
    {
        bool firstPerson = _owner.FaceMirrorAllowed;
        // singing along (#2501): the mirror shows the singer's face when it is not visible to them: always from the eye,
        // from third person while the camera is round the back of the head
        bool sing = _owner.SingingAlong && _owner.FaceMirrorSingAllowed;
        _faceHidden = sing && !firstPerson && FaceMirrorWindow.FaceHidden(_owner.FaceCameraDegrees(), _faceHidden);
        var subject = _owner.FaceMirrorSubject;
        if (subject != Subject.None) _subject = subject;   // lingering, it goes on showing what it showed
        bool allowed = firstPerson || sing;
        _window.Step(delta, firstPerson && subject != Subject.None || sing && (firstPerson || _faceHidden), allowed);
        if (!_window.Active)
        {
            if (_frame is { Visible: true }) Away();
            return;
        }
        if (_frame == null) Build();
        var vp = GetViewport();
        if (vp == null || _frame == null || _port == null || _camera == null) return;
        var canvas = (Vector2I)vp.GetVisibleRect().Size;
        if (canvas != _canvas) Relayout(canvas);
        float at = _window.Position;
        if (!_frame.Visible) _frame.Visible = true;
        if (at != _shownAt)
        {
            _shownAt = at;
            // from just under the screen's edge up to its place
            _frame.Position = new Vector2(_home.X, Mathf.Lerp(_canvasHeight + 8f, _home.Y, at));
        }
        // a HUD hidden for a shot or a photo draws nothing: nor does the picture render
        var mode = Visible && _frame.IsVisibleInTree() ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (_port.RenderTargetUpdateMode != mode) _port.RenderTargetUpdateMode = mode;
        if (_owner.TryFaceHeadFrame(out var head, out float rise) && _owner.TryBodyFrame(out var body, out float top)) Aim(head, rise, body, top, (float)delta);
    }

    /// <summary>
    /// The camera in front of its subject, looking back at it. The face: held to the head, which fills the window (its half height is how
    /// far the figure's mesh rises over the head's middle: ears, a hat, a big fursuit head), easing out to take in the effects over it.
    /// A gesture or a dance: held to the body's place, not the head, so the move shows; from the waist up, or the whole figure.
    /// </summary>
    private void Aim(Transform3D head, float rise, Transform3D body, float top, float dt)
    {
        float ease = _framed ? MathX.Damp(ZoomRate, dt) : 1f;   // the window's first frame is framed at once
        _framed = true;
        _fxMix = Mathf.Lerp(_fxMix, _owner.HeadFxShown != HeadFx.None ? 1f : 0f, ease);
        bool face = _subject == Subject.Face;
        _bodyMix = Mathf.Lerp(_bodyMix, face ? 0f : 1f, ease);
        if (!face)
        {
            float from = _subject == Subject.Gesture ? GestureFrom : DanceFrom;
            _bodyFrom = _bodyMix < 0.05f ? from : Mathf.Lerp(_bodyFrom, from, ease);
        }

        float half = Mathf.Clamp(rise, 0.12f, 0.8f);
        _micMix = Mathf.Lerp(_micMix, _owner.SingingAlong ? 1f : 0f, MathX.Damp(ZoomRate, dt));
        float lo = Mathf.Lerp(-half * 1.15f, Mathf.Min(-half * 1.15f, -MicDrop), _micMix);   // the microphone's grille is under the lips (face picture only)
        float hi = Mathf.Lerp(half * 1.1f, Mathf.Max(half * 1.1f, FxTop), _fxMix);
        float width = Mathf.Lerp(half * 2.6f, Mathf.Max(half * 2.6f, 2f * FxSide), _fxMix);
        width = Mathf.Lerp(width, Mathf.Max(width, MicWidth), _micMix);
        float faceHeight = Mathf.Max(hi - lo, width / _aspect);
        var faceAt = head * new Vector3(0f, (hi + lo) * 0.5f, 0f);

        float bodyTo = top + ArmsOver;
        var bodyAt = body * new Vector3(0f, (bodyTo + _bodyFrom) * 0.5f, 0f);

        float height = Mathf.Lerp(faceHeight, bodyTo - _bodyFrom, _bodyMix);
        var turn = head.Basis.GetRotationQuaternion().Slerp(body.Basis.GetRotationQuaternion(), _bodyMix);
        float distance = height * 0.5f / Mathf.Tan(Mathf.DegToRad(FovDegrees) * 0.5f);
        _camera!.GlobalTransform = new Transform3D(new Basis(turn), faceAt.Lerp(bodyAt, _bodyMix))
                                   * new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(0f, 0f, -distance));
    }

    private void Away()
    {
        if (_frame != null) _frame.Visible = false;
        if (_port != null) _port.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _shownAt = -1f;
        _framed = false;
    }

    /// <summary>Built the first time it is needed: the picture's world view, its camera and light, the glass.</summary>
    private void Build()
    {
        _frame = new Control { Name = "Window", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        AddChild(_frame);
        _port = new SubViewport
        {
            Name = "View",
            // shares the player's world: its own camera, nothing rendered twice but the own-body layer
            OwnWorld3D = false,
            Msaa3D = Viewport.Msaa.Msaa2X,
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        _frame.AddChild(_port);
        _camera = new Camera3D
        {
            Name = "Camera",
            // the own-body layer (first person), and the extra one the figure takes while the mirror shows it from third person (#2501)
            CullMask = OwnBody.Layer | OwnBody.MirrorLayer,
            Fov = FovDegrees,
            Near = 0.1f,
            Far = 8f,
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = Backdrop,
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.82f, 0.84f, 0.9f),
                AmbientLightEnergy = 1.1f,
            },
        };
        _port.AddChild(_camera);
        _camera.MakeCurrent();
        var picture = new TextureRect
        {
            Name = "Glass",
            Texture = _port.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = _glass = Glass(),
        };
        picture.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _frame.AddChild(picture);
        Relayout(Vector2I.Zero);
    }

    /// <summary>Places and sizes the window for a canvas this size (a resize, a rotation, a safe area).</summary>
    private void Relayout(Vector2I canvas)
    {
        var vp = GetViewport();
        if (canvas == Vector2I.Zero) canvas = (Vector2I)vp.GetVisibleRect().Size;
        _canvas = canvas;
        _canvasHeight = canvas.Y;
        float w = PcWidth, h = PcHeight, left = PcLeft, bottom = PcBottom;
        if (Platform.IsTouch)
        {
            var (safe, ppm) = TouchControls.MeasureScreen(vp, canvas);
            w = TouchWidthMm * ppm;
            h = w * PcHeight / PcWidth;
            left = safe.Position.X + 2f * ppm;
            bottom = canvas.Y - safe.End.Y + TouchBottomMm * ppm;
        }
        _aspect = w / h;
        _home = new Vector2(left, canvas.Y - bottom - h);
        _frame!.Size = new Vector2(w, h);
        _port!.Size = new Vector2I(Mathf.RoundToInt(w * Supersample), Mathf.RoundToInt(h * Supersample));
        _glass!.SetShaderParameter("aspect", w / h);
        _shownAt = -1f;
    }

    /// <summary>The glass: a rounded window, a thin light rim and a faint diagonal sheen over the picture.</summary>
    private static ShaderMaterial Glass()
    {
        _shader ??= new Shader
        {
            Code = """
                shader_type canvas_item;
                uniform vec4 rim : source_color;
                uniform float aspect = 0.88;
                void fragment() {
                    vec2 half_size = vec2(aspect, 1.0) * 0.5;
                    vec2 p = (UV - 0.5) * vec2(aspect, 1.0);
                    vec2 q = abs(p) - (half_size - vec2(0.08));
                    float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - 0.08;
                    float inside = 1.0 - smoothstep(-0.003, 0.003, d);
                    float edge = smoothstep(-0.026, -0.016, d);
                    vec3 pic = texture(TEXTURE, UV).rgb;
                    float sheen = max(0.0, 1.0 - abs(UV.x + (1.0 - UV.y) * 0.7 - 0.8) * 5.0) * 0.07;
                    COLOR = vec4(mix(pic + sheen, rim.rgb, edge * rim.a), inside);
                }
                """,
        };
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("rim", new Color(UiTheme.Text, 0.7f));
        return m;
    }
}
