using Godot;

namespace UnitSport.Styles;

/// <summary>
/// The realistic ground's materials (#2732, docs/notes/styles/realistic.md) as two texture arrays, one layer a material:
/// colour with height, and normal x, y with roughness (<c>shaders/body/terrain_real</c>). Any number of materials then
/// costs the ground two samplers. Made once from the imported sets (<c>assets/realistic/materials</c>), kept for as long
/// as the game runs once a realistic style was drawn.
/// </summary>
public static class RealGround
{
    private const string Dir = "res://assets/realistic/materials/";

    /// <summary>The layers, in the order of the shader's <c>G_*</c> constants.</summary>
    public static readonly string[] Layers =
    [
        "meadow", "pasture", "alpine", "needles", "litter", "soil", "dirt", "scree", "gravel", "pebbles", "snow", "ice",
        "limestone", "gneiss", "rockface", "rockfar", "moss", "asphalt", "slabs",
    ];

    private static readonly StringName ColourHeight = "ground_ah", NormalRough = "ground_nr", RockMap = "rock_map";
    private static Texture2DArray? _ah, _nr;
    private static bool _tried, _halved;

    /// <summary>Gives a realistic ground material its arrays. Main thread; nothing on a headless run, which draws nothing.</summary>
    internal static void Apply(ShaderMaterial m, bool half)
    {
        // not downloaded (#3299): nothing to load yet, and no failure to remember
        if (DisplayServer.GetName() == "headless" || RealisticPack.Missing) return;
        if (!_tried || _halved != half)
        {
            _tried = true;
            _halved = half;
            double from = Core.RealClock.Now;
            _ah = Array("_ah.webp", half);
            _nr = Array("_nr.jpg", half);
            if (_ah != null && _nr != null) GD.Print($"[ground] {Layers.Length} materials at {(half ? 1024 : 2048)} px in {(Core.RealClock.Now - from) * 1000:F0} ms");
        }
        if (_ah == null || _nr == null) return;
        m.SetShaderParameter(ColourHeight, _ah);
        m.SetShaderParameter(NormalRough, _nr);
        m.SetShaderParameter(RockMap, RockRegions.Map());
    }

    /// <summary>One array of every layer's picture, compressed as imported; at half size its first mipmap is left out.</summary>
    private static Texture2DArray? Array(string suffix, bool half)
    {
        var layers = new Godot.Collections.Array<Image>();
        foreach (string name in Layers)
        {
            string file = Dir + name + suffix;
            if (!ResourceLoader.Exists(file) || GD.Load<Texture2D>(file)?.GetImage() is not { } image)
            {
                GD.PushWarning($"[ground] no {file}: the ground keeps its plain colours (import the project)");
                return null;
            }
            if (half) image = HalfOf(image);
            if (layers.Count > 0 && (layers[0].GetFormat() != image.GetFormat() || layers[0].GetSize() != image.GetSize()))
            {
                GD.PushWarning($"[ground] {file} is {image.GetFormat()} {image.GetSize()}, the others {layers[0].GetFormat()} {layers[0].GetSize()}");
                return null;
            }
            layers.Add(image);
        }
        var array = new Texture2DArray();
        return array.CreateFromImages(layers) == Error.Ok ? array : null;
    }

    private static Image HalfOf(Image image)
    {
        if (!image.HasMipmaps()) return image;
        return Image.CreateFromData(image.GetWidth() / 2, image.GetHeight() / 2, true, image.GetFormat(),
            image.GetData()[(int)image.GetMipmapOffset(1)..]);
    }
}
