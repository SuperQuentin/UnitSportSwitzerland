using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The phone trip's way through the eye (#2400): In (the lens goes into the player's eye, or the lids close, to pitch black), Black (the jump,
/// the phone put away unseen, the place loading), Out (the same way back at the new place, to the ordinary view). Every time of it is here, and every
/// curve: how far a leg is at a time 0..1 (<see cref="Flight"/>, <see cref="BlackAt"/>). The lens itself is <c>FootPlayer.PhoneFlight.cs</c>.
/// </summary>
public static partial class PhoneTrip
{
    /// <summary>In: seconds from the held eye (or the open lids) to full black, slow at the start.</summary>
    public const float InSeconds = 1.2f;
    /// <summary>In, when the lens is not on the eye yet: this much longer, to swing round the head first.</summary>
    public const float SwingSeconds = 0.5f;
    /// <summary>Out: seconds from black to the ordinary view, slow at the end. It starts only once the place is loaded and settled.</summary>
    public const float OutSeconds = 1.5f;
    /// <summary>A trip abandoned (death, a safety) clears the black this fast.</summary>
    public const float ClearSeconds = 0.25f;
    /// <summary>The progress line appears when the black has lasted this long.</summary>
    public const float ProgressAfterSeconds = 2f;
    /// <summary>The black lasts at least this long after the jump: the phone goes to the pocket unseen and the eye's two cameras see the new place.</summary>
    public const float PocketSeconds = 0.7f;
    /// <summary>On touch the Cancel button is up this long before the lens leaves.</summary>
    public const float TouchCancelSeconds = 1.2f;
    /// <summary>The place has this long to load; then the trip comes out wherever the body is, with a message.</summary>
    public const double LoadSeconds = 20.0;
    /// <summary>Whatever happens, the black is gone this long after the trip began (every phase at its longest and a margin).</summary>
    public const double HardLimitSeconds = LoadSeconds + TouchCancelSeconds + InSeconds + SwingSeconds + OutSeconds + 5.0;
    /// <summary>A long frame (the place appearing) moves a leg by no more than this, so the move is never jumped over.</summary>
    public const float MaxStepSeconds = 0.05f;

    /// <summary>How a trip goes into the black and out of it: the lens through the eye, the eyelids, or a plain fade.</summary>
    public enum Way { Fade, Lens, Lids }

    /// <summary>
    /// Where the lens is at <paramref name="t"/> 0..1 of a leg: how far round the head to the eye, and how far into it. In starts slowly, Out ends slowly;
    /// <paramref name="held"/> is In from a suit's eye the lens is already on.
    /// </summary>
    public static (float Swing, float Dive) Flight(bool outward, bool held, float t)
    {
        if (outward) return (1f - Mathf.SmoothStep(0.3f, 1f, t), 1f - Mathf.SmoothStep(0f, 0.62f, t));
        if (held) return (1f, t * t);
        float x = Part(t, 0.5f, 1f);
        return (Mathf.SmoothStep(0f, 0.8f, t), x * x);
    }

    /// <summary>How black the picture is at <paramref name="t"/> of a leg: only the last of the way in and the first of the way out with the lens.</summary>
    public static float BlackAt(Way way, bool outward, float t) => way switch
    {
        Way.Lens => outward ? 1f - Mathf.SmoothStep(0f, 0.12f, t) : Mathf.SmoothStep(0.82f, 1f, t),
        Way.Fade => outward ? 1f - t : t,
        _ => 0f,   // the lids are the black
    };

    /// <summary>How far the eyelids are shut at <paramref name="t"/> of a leg.</summary>
    public static float LidsAt(bool outward, float t) => outward ? 1f - Smoother(t) : Smoother(t);

    private static float Part(float t, float from, float to) => Mathf.Clamp((t - from) / (to - from), 0f, 1f);
    private static float Smoother(float x) => x * x * x * (x * (x * 6f - 15f) + 10f);

    /// <summary>Black over the picture while the phone trip runs: one full-screen sheet (the fade, and the eyelids of first person), and the progress line.</summary>
    public sealed partial class Sheet : CanvasLayer
    {
        // the lids: two curved edges that meet a little below the middle, soft, lower toward the corners as an eye's are; at shut 1 all of it is black
        private const string Code = """
            shader_type canvas_item;
            uniform float black = 0.0;
            uniform float shut = 0.0;
            void fragment() {
                vec2 p = UV * 2.0 - 1.0;
                float soft = mix(0.30, 0.10, shut);
                float gap = (1.0 - shut) * (1.9 - 0.65 * p.x * p.x) - soft * smoothstep(0.6, 1.0, shut);
                float y = abs(p.y - 0.12 * shut * (1.0 - p.x * p.x));
                float lid = shut <= 0.0 ? 0.0 : smoothstep(gap - soft, gap, y);
                COLOR = vec4(0.0, 0.0, 0.0, max(black, max(lid, smoothstep(0.93, 1.0, shut))));
            }
            """;
        private static readonly StringName BlackParam = "black", ShutParam = "shut";
        private ColorRect _black = null!;
        private ShaderMaterial _lids = null!;
        private Label _line = null!;

        /// <summary>0..1 how black the picture is now: 1 only when all of it is.</summary>
        public float Alpha { get; private set; }

        /// <summary>0..1 how far the eyelids are shut now.</summary>
        public float Shut { get; private set; }

        public override void _Ready()
        {
            Name = "PhoneTripBlack";
            Layer = 70;
            _lids = new ShaderMaterial { Shader = new Shader { Code = Code } };
            _black = new ColorRect { Material = _lids, MouseFilter = Control.MouseFilterEnum.Ignore };
            _black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(_black);
            var centre = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
            centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(centre);
            _line = UiKit.Text("", UiTheme.FontHeading, UiTheme.Text, bold: true, align: HorizontalAlignment.Center);
            centre.AddChild(_line);
            Visible = false;
        }

        public void Set(float black, float shut = 0f, string progress = "")
        {
            black = Mathf.Clamp(black, 0f, 1f);
            shut = Mathf.Clamp(shut, 0f, 1f);
            float alpha = Mathf.Max(black, shut);
            if (alpha != Alpha || shut != Shut)
            {
                _lids.SetShaderParameter(BlackParam, black);
                _lids.SetShaderParameter(ShutParam, shut);
                Alpha = alpha;
                Shut = shut;
                Visible = alpha > 0.001f;
            }
            if (_line.Text != progress) _line.Text = progress;
        }
    }
}
