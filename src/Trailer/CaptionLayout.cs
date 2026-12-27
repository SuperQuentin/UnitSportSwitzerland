namespace UnitSport.Trailer;

/// <summary>Letter sizes and margins of the captions of a tall frame, px.</summary>
public readonly record struct TallCaptions(int Text, int Sub, int Title, int TitleSub, float Side, float Top, float Bottom);

/// <summary>
/// The captions of a frame taller than wide (a phone's video, #3123): sized from its width, wrapped, and clear of the
/// apps' own top 12 % and bottom 22 %. A wide frame keeps <see cref="Captions"/>' own layout. Plain C#, tier-0 tested.
/// </summary>
public static class CaptionLayout
{
    public const float TopSafe = 0.12f, BottomSafe = 0.22f;

    public static bool Tall(float width, float height) => height > width;

    public static TallCaptions For(float width, float height) => new(
        Round(width * 0.072f), Round(width * 0.042f), Round(width * 0.1f), Round(width * 0.045f),
        width * 0.08f, height * TopSafe, height * BottomSafe);

    private static int Round(float px) => (int)System.MathF.Round(px);
}
