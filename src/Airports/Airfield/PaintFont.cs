namespace UnitSport.Airports.Airfield;

/// <summary>
/// The figures and letters of an airfield, painted and on signs: straight strokes in a box 1 wide and 1 high, origin at its lower
/// left. The runway figures are drawn from these with the thick level strokes of Annex 14's figure 5-3.
/// </summary>
public static class PaintFont
{
    /// <summary>A stroke in the unit box.</summary>
    public readonly record struct Stroke(float X0, float Y0, float X1, float Y1);

    private static readonly Dictionary<char, Stroke[]> Glyphs = Build();

    public static IReadOnlyList<Stroke> Of(char c) => Glyphs.TryGetValue(char.ToUpperInvariant(c), out var g) ? g : [];

    public static bool Has(char c) => c == ' ' || Glyphs.ContainsKey(char.ToUpperInvariant(c));

    /// <summary>A glyph's share of a full box's width.</summary>
    public static float WidthOf(char c) => char.ToUpperInvariant(c) switch { '1' or 'I' => 0.3f, ' ' => 0.5f, '-' or '.' => 0.6f, 'M' or 'W' => 1.25f, _ => 1 };

    /// <summary>
    /// A text's strokes as metres across (rightward from its middle) and up from its foot, with each stroke's width; level strokes
    /// take <paramref name="level"/>, the others <paramref name="upright"/>.
    /// </summary>
    public static IEnumerable<(double X0, double Y0, double X1, double Y1, double Width)> Lay(string text, double height, double glyphWidth,
        double gap, double upright, double level)
    {
        double x = -WidthOfText(text, glyphWidth, gap) / 2;
        foreach (char c in text)
        {
            double w = glyphWidth * WidthOf(c), inX = Math.Max(0, w - upright), inY = height - level;
            foreach (var s in Of(c))
            {
                double x0 = x + upright / 2 + s.X0 * inX, x1 = x + upright / 2 + s.X1 * inX;
                double y0 = level / 2 + s.Y0 * inY, y1 = level / 2 + s.Y1 * inY;
                double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                bool isLevel = Math.Abs(y1 - y0) < 1e-6;
                // run on to the outside of the strokes it meets, so corners are square
                double on = isLevel ? upright / 2 : level / 2 * Math.Abs(y1 - y0) / Math.Max(len, 1e-9);
                double ux = (x1 - x0) / Math.Max(len, 1e-9) * on, uy = (y1 - y0) / Math.Max(len, 1e-9) * on;
                yield return (x0 - ux, y0 - uy, x1 + ux, y1 + uy, isLevel ? level : upright);
            }
            x += w + gap;
        }
    }

    public static double WidthOfText(string text, double glyphWidth, double gap)
    {
        double w = -gap;
        foreach (char c in text) w += glyphWidth * WidthOf(c) + gap;
        return Math.Max(0, w);
    }

    private static Dictionary<char, Stroke[]> Build()
    {
        // points on a 0..4 (across) by 0..4 (up) grid; a space lifts the brush
        var lines = new Dictionary<char, string>
        {
            ['0'] = "00 04 44 40 00", ['1'] = "20 24", ['2'] = "04 44 42 00 40", ['3'] = "04 44 40 00|12 42", ['4'] = "30 34 01 41",
            ['5'] = "44 04 02 42 40 00", ['6'] = "44 04 00 40 42 02", ['7'] = "04 44 10", ['8'] = "00 04 44 40 00|02 42", ['9'] = "00 40 44 04 02 42",
            ['A'] = "00 04 44 40|02 42", ['B'] = "00 04 34 32|02 42 40 00", ['C'] = "44 04 00 40", ['D'] = "00 04 34 43 41 30 00", ['E'] = "44 04 00 40|02 32",
            ['F'] = "44 04 00|02 32", ['G'] = "44 04 00 40 42 22", ['H'] = "00 04|40 44|02 42", ['I'] = "20 24", ['J'] = "44 40 00 01",
            ['K'] = "00 04|44 02 40", ['L'] = "04 00 40", ['M'] = "00 04 22 44 40", ['N'] = "00 04 40 44", ['O'] = "00 04 44 40 00", ['P'] = "00 04 44 42 02",
            ['Q'] = "00 04 44 40 00|21 40", ['R'] = "00 04 44 42 02|22 40", ['S'] = "44 04 02 42 40 00", ['T'] = "04 44|24 20", ['U'] = "04 00 40 44",
            ['V'] = "04 20 44", ['W'] = "04 10 22 30 44", ['X'] = "00 44|04 40", ['Y'] = "04 22 44|22 20", ['Z'] = "04 44 00 40", ['-'] = "02 42",
            // arrows, the way they point: ahead, left, right, and between
            ['^'] = "20 24|02 24 42", ['<'] = "02 42|20 02 24", ['>'] = "02 42|20 42 24", ['{'] = "40 04|01 04 34", ['}'] = "00 44|14 44 41",
            ['.'] = "10 11",
        };
        return lines.ToDictionary(l => l.Key, l => l.Value.Split('|').SelectMany(run =>
        {
            var pts = run.Split(' ').Select(p => ((p[0] - '0') / 4f, (p[1] - '0') / 4f)).ToArray();
            return Enumerable.Range(1, pts.Length - 1).Select(i => new Stroke(pts[i - 1].Item1, pts[i - 1].Item2, pts[i].Item1, pts[i].Item2));
        }).ToArray());
    }
}
