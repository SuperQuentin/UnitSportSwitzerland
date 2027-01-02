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

    /// <summary>
    /// <paramref name="text"/> broken into the fewest lines <paramref name="maxWidth"/> allows, their lengths as even as
    /// they can be (no lone short word on the last one); <paramref name="width"/> measures a piece. A word wider than a
    /// line has one to itself.
    /// </summary>
    public static string Balance(string text, float maxWidth, System.Func<string, float> width)
    {
        var words = text.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        int n = words.Length;
        // best way to set the words from i on: fewest lines, then the smallest sum of squared slack
        var lines = new int[n + 1];
        var cost = new double[n + 1];
        var next = new int[n + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            lines[i] = int.MaxValue;
            for (int j = i + 1; j <= n; j++)
            {
                float w = width(string.Join(' ', words[i..j]));
                if (w > maxWidth && j > i + 1) break;
                double slack = System.Math.Max(0, maxWidth - w), c = cost[j] + slack * slack;
                if (lines[j] + 1 < lines[i] || (lines[j] + 1 == lines[i] && c < cost[i]))
                    (lines[i], cost[i], next[i]) = (lines[j] + 1, c, j);
            }
        }
        var set = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < n; i = next[i])
        {
            if (i > 0) set.Append('\n');
            set.AppendJoin(' ', words[i..next[i]]);
        }
        return set.ToString();
    }

    private static int Round(float px) => (int)System.MathF.Round(px);
}
