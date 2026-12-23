using Godot;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The convention's logo (#2342): an edelweiss paw. A rose paw pad under four toe beans that are edelweiss stars (cream petals
/// round a rose eye, a deep teal line), inside a cream ring on the teal field; the field fills the square so the same picture is a
/// flag's cloth and a banner's middle. Drawn once, on first use, into one texture every flag and banner shares
/// (<see cref="Texture"/>, <see cref="Material"/>): nothing is redrawn per frame or per prop. <see cref="Sample"/> is the pure picture
/// (signed distances in [-1, 1] squared), so a test or another size draws the same logo.
/// </summary>
public static class FurconLogo
{
    /// <summary>Pixels on a side: enough for a 1.6 m flag seen from the square.</summary>
    public const int Size = 256;

    private static ImageTexture? _texture;
    private static StandardMaterial3D? _material;

    /// <summary>The logo, drawn the first time it is asked for.</summary>
    public static ImageTexture Texture => _texture ??= ImageTexture.CreateFromImage(Draw(Size));

    /// <summary>The cloth's material: the logo both sides, matte, unlit by nothing special (flags and banners share it).</summary>
    public static StandardMaterial3D Material => _material ??= new StandardMaterial3D
    {
        AlbedoTexture = Texture,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        Roughness = 1f,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
    };

    /// <summary>The logo as an image of <paramref name="size"/> pixels, 2 x 2 samples a pixel.</summary>
    public static Image Draw(int size)
    {
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float px = 1f / size;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var c = Sample((x + 0.25f) * px, (y + 0.25f) * px) + Sample((x + 0.75f) * px, (y + 0.25f) * px)
                    + Sample((x + 0.25f) * px, (y + 0.75f) * px) + Sample((x + 0.75f) * px, (y + 0.75f) * px);
                image.SetPixel(x, y, c * 0.25f);
            }
        image.GenerateMipmaps();
        return image;
    }

    // the four toe beans: edelweiss stars over the pad
    private static readonly Vector2[] Toes = [new(-0.43f, -0.10f), new(-0.17f, -0.40f), new(0.17f, -0.40f), new(0.43f, -0.10f)];
    private const float ToeR = 0.17f, Line = 0.022f;

    /// <summary>The logo's colour at (u, v) in [0, 1] (v down, like an image).</summary>
    public static Color Sample(float u, float v)
    {
        var p = new Vector2(u * 2 - 1, v * 2 - 1);
        var col = FurconBrand.Teal;
        float r = p.Length();
        // the cream ring, a thin deep line inside it
        if (Math.Abs(r - 0.86f) < 0.05f) col = FurconBrand.Cream;
        else if (Math.Abs(r - 0.78f) < 0.012f) col = FurconBrand.DeepTeal;
        // the pad: three discs smoothly joined into a soft triangle
        float pad = SmoothMin(SmoothMin((p - new Vector2(-0.15f, 0.30f)).Length() - 0.21f, (p - new Vector2(0.15f, 0.30f)).Length() - 0.21f, 0.12f),
            (p - new Vector2(0, 0.17f)).Length() - 0.22f, 0.12f);
        if (pad < Line) col = FurconBrand.DeepTeal;
        if (pad < 0) col = FurconBrand.Rose;
        // the toes: a six-petal star each (the edelweiss), its eye rose
        foreach (var t in Toes)
        {
            var d = p - t;
            float a = MathF.Atan2(d.Y, d.X) + 0.26f;
            float edge = ToeR * (0.55f + 0.45f * MathF.Abs(MathF.Cos(3 * a)));
            float dist = d.Length() - edge;
            if (dist < Line) col = FurconBrand.DeepTeal;
            if (dist < 0) col = FurconBrand.Cream;
            if (d.Length() < ToeR * 0.30f) col = FurconBrand.Rose;
            if (Math.Abs(d.Length() - ToeR * 0.30f) < Line * 0.5f) col = FurconBrand.DeepTeal;
        }
        return col;
    }

    private static float SmoothMin(float a, float b, float k)
    {
        float h = Math.Clamp(0.5f + 0.5f * (b - a) / k, 0, 1);
        return b + (a - b) * h - k * h * (1 - h);
    }
}
