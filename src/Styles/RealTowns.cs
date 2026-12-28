using Godot;

namespace UnitSport.Styles;

/// <summary>
/// The realistic towns' materials (#2733, docs/notes/styles/realistic.md) as two texture arrays, one layer a set, shared by the
/// Road and Building roles: colour with height, and normal x, y with roughness (<c>shaders/common/real_surface</c>). Made once
/// from the imported sets, kept for as long as the game runs once a realistic style was drawn.
/// </summary>
public static class RealTowns
{
    private const string Dir = "res://assets/realistic/materials/";

    /// <summary>The layers, in the order of the shader's <c>T_*</c> constants.</summary>
    public static readonly string[] Layers =
    [
        "asphalt", "asphalt_dark", "concrete", "setts_arc", "slabs", "gravel", "dirt", "rubble",
        "render", "render_old", "ashlar", "stone_pale", "logs", "boards", "brick", "siding",
        "tiles_flat", "tiles_roman", "slates", "shingles", "bitumen",
    ];

    private static readonly StringName ColourHeight = "town_ah", NormalRough = "town_nr";
    private static Texture2DArray? _ah, _nr;
    private static bool _tried, _halved;

    /// <summary>Gives a street's or a building's material the arrays. Main thread; nothing on a headless run, which draws nothing.</summary>
    internal static void Apply(ShaderMaterial m, bool half)
    {
        // not downloaded (#3299): nothing to load yet, and no failure to remember
        if (DisplayServer.GetName() == "headless" || RealisticPack.Missing) return;
        if (!_tried || _halved != half)
        {
            _tried = true;
            _halved = half;
            double from = Core.RealClock.Now;
            _ah = Pack("_ah.webp", half);
            _nr = Pack("_nr.jpg", half);
            if (_ah != null && _nr != null) GD.Print($"[towns] {Layers.Length} materials at {_ah.GetWidth()} px in {(Core.RealClock.Now - from) * 1000:F0} ms");
        }
        if (_ah == null || _nr == null) return;
        m.SetShaderParameter(ColourHeight, _ah);
        m.SetShaderParameter(NormalRough, _nr);
    }

    /// <summary>One array of every set's picture, compressed as imported; at half size its first mipmap is left out.</summary>
    private static Texture2DArray? Pack(string suffix, bool half)
    {
        var layers = new Godot.Collections.Array<Image>();
        foreach (string name in Layers)
        {
            string file = Dir + name + suffix;
            if (!ResourceLoader.Exists(file) || GD.Load<Texture2D>(file)?.GetImage() is not { } image)
            {
                GD.PushWarning($"[towns] no {file}: streets and houses keep plain colours (import the project)");
                return null;
            }
            if (half && image.HasMipmaps())
                image = Image.CreateFromData(image.GetWidth() / 2, image.GetHeight() / 2, true, image.GetFormat(),
                    image.GetData()[(int)image.GetMipmapOffset(1)..]);
            if (layers.Count > 0 && (layers[0].GetFormat() != image.GetFormat() || layers[0].GetSize() != image.GetSize()))
            {
                GD.PushWarning($"[towns] {file} is {image.GetFormat()} {image.GetSize()}, the others {layers[0].GetFormat()} {layers[0].GetSize()}");
                return null;
            }
            layers.Add(image);
        }
        var array = new Texture2DArray();
        return array.CreateFromImages(layers) == Error.Ok ? array : null;
    }
}
