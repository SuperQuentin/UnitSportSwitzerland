using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The phone trip's way through the eye (#2400): In (the view eases into the eye and fades to pitch black), Black (the jump, the phone put
/// away unseen, the place loading), Out (fades up from black, slowly at the end). Every time of it is here.
/// </summary>
public static partial class PhoneTrip
{
    /// <summary>In: seconds from the raised phone to full black, slow at the start (the fade follows the square of the time).</summary>
    public const float InSeconds = 1.2f;
    /// <summary>Out: seconds from black to the new place, slow at the end. It starts only once the place is loaded and settled.</summary>
    public const float OutSeconds = 1.5f;
    /// <summary>Without a suit the third-person view swings round behind the player over this long after the fade out has started.</summary>
    public const float NoSuitSwingSeconds = 0.5f;
    /// <summary>A trip abandoned (cancelled, refused, failed) clears the black this fast.</summary>
    public const float ClearSeconds = 0.25f;
    /// <summary>The progress line appears when the black has lasted this long.</summary>
    public const float ProgressAfterSeconds = 2f;
    /// <summary>Whatever happens, the black is gone this long after the trip began (the 20 s load limit plus the In and Out times and a margin).</summary>
    public const double HardLimitSeconds = 20.0 + InSeconds + OutSeconds + 5.0;

    /// <summary>Black over the picture while the phone trip runs: one full-screen sheet, and the progress line.</summary>
    public sealed partial class Sheet : CanvasLayer
    {
        private ColorRect _black = null!;
        private Label _line = null!;

        /// <summary>0..1 how black the picture is now.</summary>
        public float Alpha { get; private set; }

        public override void _Ready()
        {
            Name = "PhoneTripBlack";
            Layer = 70;
            _black = new ColorRect { Color = Colors.Black with { A = 0f }, MouseFilter = Control.MouseFilterEnum.Ignore };
            _black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(_black);
            var centre = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
            centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _black.AddChild(centre);
            _line = UiKit.Text("", UiTheme.FontHeading, UiTheme.Text, bold: true, align: HorizontalAlignment.Center);
            centre.AddChild(_line);
            Visible = false;
        }

        public void Set(float alpha, string progress = "")
        {
            Alpha = Mathf.Clamp(alpha, 0f, 1f);
            Visible = Alpha > 0.001f;
            _black.Color = _black.Color with { A = Alpha };
            if (_line.Text != progress) _line.Text = progress;
        }
    }
}
