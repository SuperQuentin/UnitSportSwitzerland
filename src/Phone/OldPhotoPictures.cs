using Godot;
using UnitSport.Adventure.Rewards;

namespace UnitSport.Phone;

/// <summary>
/// The old photos' pictures (#2639): <c>assets/adventure/oldphotos/&lt;id&gt;.jpg</c>, a whole print with its white border
/// (<see cref="OldPhoto.Border"/>), with mipmaps for the ghost's blur. A photo with no file (the checks') gets a drawn one.
/// </summary>
public static class OldPhotoPictures
{
    public const string Folder = "res://assets/adventure/oldphotos";
    public static readonly Color Paper = new(0.93f, 0.90f, 0.82f);

    /// <summary>The picture inside its border, as a share of the print's width and height.</summary>
    public static Vector2 Inner => new(OldPhoto.Aspect * (1 - 2 * OldPhoto.Border) / OldPhoto.PrintAspect, 1 - 2 * OldPhoto.Border);

    private static readonly Dictionary<string, Texture2D> Prints = new();

    public static string PathOf(OldPhoto p) => $"{Folder}/{p.Id}.jpg";
    public static bool Ships(OldPhoto p) => ResourceLoader.Exists(PathOf(p));

    public static Texture2D Of(OldPhoto p)
    {
        if (Prints.TryGetValue(p.Id, out var t)) return t;
        Image image;
        if (Ships(p) && GD.Load<Texture2D>(PathOf(p))?.GetImage() is { } shipped)
        {
            image = shipped;
            if (image.IsCompressed()) image.Decompress();
        }
        else
        {
            image = Placeholder(p);
        }
        if (!image.HasMipmaps()) image.GenerateMipmaps();
        return Prints[p.Id] = ImageTexture.CreateFromImage(image);
    }

    /// <summary>A sepia plain with a hill at the middle of the picture: only for a photo that ships none.</summary>
    private static Image Placeholder(OldPhoto p)
    {
        const int h = 192;
        int w = Mathf.RoundToInt(h * OldPhoto.PrintAspect), b = Mathf.RoundToInt(h * OldPhoto.Border);
        var image = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        image.Fill(Paper);
        float horizon = 0.5f + 0.5f * Mathf.Tan(Mathf.DegToRad(p.Pitch)) / Mathf.Tan(Mathf.DegToRad(p.Fov / 2));
        for (int y = b; y < h - b; y++)
            for (int x = b; x < w - b; x++)
            {
                float u = (x - b) / (float)(w - 2 * b) * 2 - 1, v = (y - b) / (float)(h - 2 * b);
                float hill = horizon - 0.22f * Mathf.Exp(-u * u * 14f);
                float grey = v < hill ? 0.82f - 0.12f * v : v < horizon ? 0.45f : 0.62f - 0.2f * (v - horizon);
                image.SetPixel(x, y, new Color(grey, grey * 0.90f, grey * 0.74f));
            }
        return image;
    }
}
