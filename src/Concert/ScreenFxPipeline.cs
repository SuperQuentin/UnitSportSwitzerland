using System;
using Godot;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// Draws the screens' effect (#2597, <see cref="ScreenFx"/>): one canvas pass over the camera picture into a viewport of its own
/// size, shown on the feeds in place of the camera. The effects made of earlier frames keep six half size copies of the feed, a
/// quarter of a beat apart. Both exist only while an effect needs them: with none on, this draws and holds nothing.
/// </summary>
public partial class ScreenFxPipeline : Node
{
    private enum Family { Geometry, Colour, Print, Signal, Time, Frame }

    private static readonly StringName Src = "src", Mode = "mode", Amt = "amt", BeatName = "beat", Since = "since",
        Variant = "variant", Res = "res", ColA = "col_a", ColB = "col_b", Head = "head";
    private static readonly StringName[] Past = { "h0", "h1", "h2", "h3", "h4", "h5" };
    private static readonly Shader?[] Shaders = new Shader?[6];

    private readonly ShaderMaterial?[] _materials = new ShaderMaterial?[6];
    private SubViewport? _out;
    private ColorRect _rect = null!;
    private Label _title = null!;
    private string? _titled;
    private SubViewport[]? _ring;
    private TextureRect[] _copies = null!;
    private ScreenEffect _effect;
    private Texture2D? _input;
    private Vector2I _size;
    private int _head, _quarter, _drawn;

    /// <summary>The show's two colours: the duotone, the gradient map, the neon ink and the title's rule.</summary>
    public Color ColourA = new(0.1f, 0.2f, 0.8f), ColourB = new(1f, 0.6f, 0.2f);

    /// <summary>Whether anything is allocated (a check's: nothing may be while no effect is on).</summary>
    public bool Busy => _out != null;
    public bool History => _ring != null;
    public Rid OutViewport => _out?.GetViewportRid() ?? default;

    private static (Family Family, int Mode) Of(ScreenEffect e) => e switch
    {
        <= ScreenEffect.Shatter => (Family.Geometry, e - ScreenEffect.Kaleidoscope),
        <= ScreenEffect.GradientMap => (Family.Colour, e - ScreenEffect.Duotone),
        <= ScreenEffect.Comic => (Family.Print, e - ScreenEffect.Halftone),
        <= ScreenEffect.Crt => (Family.Signal, e - ScreenEffect.RgbSplit),
        <= ScreenEffect.ScreenInScreen => (Family.Time, e - ScreenEffect.Echo),
        _ => (Family.Frame, e - ScreenEffect.Vignette),
    };

    /// <summary>The shader that draws an effect, for a check.</summary>
    public static Shader ShaderOf(ScreenEffect e)
    {
        int f = (int)Of(e).Family;
        return Shaders[f] ??= GD.Load<Shader>($"res://shaders/concert/fx_{((Family)f).ToString().ToLowerInvariant()}.gdshader");
    }

    /// <summary>
    /// One frame: <paramref name="input"/> with <paramref name="f"/>'s effect on it, at <paramref name="size"/>. Returns what the
    /// screens show: the input itself with no effect (and while the effect's first frame is still being drawn).
    /// </summary>
    public Texture2D Step(Texture2D input, Vector2I size, in ScreenFxFrame f, float beat, string title)
    {
        if (f.Effect == ScreenEffect.None || f.Strength <= 0.001f)
        {
            Idle();
            return input;
        }
        Build();
        var (family, mode) = Of(f.Effect);
        var mat = _materials[(int)family] ??= new ShaderMaterial { Shader = ShaderOf(f.Effect) };
        bool fresh = f.Effect != _effect || _input != input || _size != size;
        if (fresh)
        {
            _effect = f.Effect;
            _input = input;
            _size = size;
            _out!.Size = size;
            _rect.Size = size;
            _rect.Material = mat;
            mat.SetShaderParameter(Src, input);
            mat.SetShaderParameter(Mode, mode);
            mat.SetShaderParameter(Res, (Vector2)size);
            mat.SetShaderParameter(ColA, new Vector3(ColourA.R, ColourA.G, ColourA.B));
            mat.SetShaderParameter(ColB, new Vector3(ColourB.R, ColourB.G, ColourB.B));
            _title.Visible = f.Effect == ScreenEffect.Title;
            _titled = null;
        }
        // the words are laid out when the effect comes in and when the song's change under it
        if (f.Effect == ScreenEffect.Title && title != _titled) SetTitle(_titled = title, size);
        mat.SetShaderParameter(Amt, f.Strength);
        mat.SetShaderParameter(BeatName, beat);
        mat.SetShaderParameter(Since, f.Since);
        mat.SetShaderParameter(Variant, f.Variant);
        // the title slides in from the left and leaves with the effect
        if (f.Effect == ScreenEffect.Title)
        {
            _title.Position = new Vector2(size.X * (0.05f - 0.3f * (1f - f.Strength)), size.Y * 0.8f);
            _title.Modulate = new Color(1f, 1f, 1f, f.Strength);
        }
        if (family == Family.Time) Record(input, size, mat, beat, fresh);
        else FreeRing();
        // the first frame of a new viewport is not drawn yet: the plain feed stands in
        return _drawn++ > 0 ? _out!.GetTexture() : input;
    }

    /// <summary>No effect: the viewports go.</summary>
    public void Idle()
    {
        if (_out == null) return;
        _out.QueueFree();
        _out = null;
        _effect = ScreenEffect.None;
        _input = null;
        _drawn = 0;
        FreeRing();
    }

    private void Build()
    {
        if (_out != null) return;
        _out = Canvas("FxOut");
        _out.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        _rect = new ColorRect { Name = "Pass" };
        _out.AddChild(_rect);
        _title = UiKit.Text("", UiTheme.FontHeading, Colors.White, bold: true);
        _title.Visible = false;
        _out.AddChild(_title);
    }

    private void SetTitle(string title, Vector2I size)
    {
        string text = title.ToUpperInvariant();
        _title.Text = text;
        // as big as fits the width, so a long song's name still reads
        int font = Math.Max(10, size.Y / 9);
        float width = UiTheme.Bold.GetStringSize(text, HorizontalAlignment.Left, -1, font).X;
        if (width > size.X * 0.9f) font = Math.Max(8, (int)(font * size.X * 0.9f / width));
        _title.AddThemeFontSizeOverride("font_size", font);
        _title.ResetSize();
    }

    private SubViewport Canvas(string name)
    {
        var port = new SubViewport
        {
            Name = name, Disable3D = true, HandleInputLocally = false, GuiDisableInput = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        AddChild(port);
        return port;
    }

    private void Record(Texture2D input, Vector2I size, ShaderMaterial mat, float beat, bool fresh)
    {
        var half = new Vector2I(Math.Max(128, size.X / 2), Math.Max(72, size.Y / 2));
        bool built = _ring == null;
        if (_ring == null)
        {
            _ring = new SubViewport[Past.Length];
            _copies = new TextureRect[Past.Length];
            for (int i = 0; i < Past.Length; i++)
            {
                _ring[i] = Canvas("FxPast");
                _copies[i] = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
                _ring[i].AddChild(_copies[i]);
            }
        }
        int quarter = (int)MathF.Floor(beat * 4f);
        if (built || fresh)
        {
            // every slot starts as this moment
            _head = 0;
            _quarter = quarter;
            for (int i = 0; i < Past.Length; i++)
            {
                _ring[i].Size = half;
                _copies[i].Size = half;
                _copies[i].Texture = input;
                _ring[i].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                mat.SetShaderParameter(Past[i], _ring[i].GetTexture());
            }
            mat.SetShaderParameter(Head, _head);
        }
        // the freeze shows the frame it came in on: its ring stands still
        else if (quarter != _quarter && _effect != ScreenEffect.Freeze)
        {
            _quarter = quarter;
            _head = (_head + 1) % Past.Length;
            _ring[_head].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            mat.SetShaderParameter(Head, _head);
        }
    }

    private void FreeRing()
    {
        if (_ring == null) return;
        foreach (var port in _ring) port.QueueFree();
        _ring = null;
    }
}
