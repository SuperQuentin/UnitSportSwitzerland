using Godot;

namespace UnitSport.Terrain;

/// <summary>
/// The Swiss flag and the cantons' flags simplified to their colour fields on a 6 x 6 grid (sRGB), for the castles' flagpoles
/// (#859) and the village houses' flags (#2267): the bears, keys and eagles are beyond a metre or two of cloth seen from the street.
/// </summary>
public static class CantonFlags
{
    private static readonly Color FlagRed = new(0.85f, 0.10f, 0.12f), FlagWhite = new(0.96f, 0.96f, 0.94f),
        FlagGreen = new(0.05f, 0.55f, 0.25f), FlagBlue = new(0.05f, 0.35f, 0.72f), FlagYellow = new(0.98f, 0.80f, 0.10f),
        FlagBlack = new(0.08f, 0.08f, 0.08f);

    /// <summary>One cell of a flag's 6 x 6 grid, column <paramref name="i"/> from the pole, row <paramref name="j"/> from the top.</summary>
    public static Color Cell(string canton, int i, int j)
    {
        bool cross = (i is 2 or 3 && j is >= 1 and <= 4) || (j is 2 or 3 && i is >= 1 and <= 4);
        bool middle = i is 2 or 3 && j is >= 1 and <= 4;
        return canton switch
        {
            "VD" => j < 3 ? FlagWhite : FlagGreen,                          // white over green
            "GE" => i < 3 ? FlagYellow : FlagRed,                           // the eagle's yellow, the key's red
            "FR" or "SO" or "OW" => j < 3 ? (canton == "FR" ? FlagBlack : FlagRed) : FlagWhite,
            "LU" => j < 3 ? FlagBlue : FlagWhite,
            "ZG" => j is 2 or 3 ? FlagBlue : FlagWhite,
            "VS" => i < 3 ? FlagWhite : FlagRed,
            "TI" => i < 3 ? FlagRed : FlagBlue,
            "NE" => i < 2 ? FlagGreen : i < 4 ? FlagWhite : FlagRed,
            "ZH" => i + j < 6 ? FlagWhite : FlagBlue,                       // halved bend sinister
            "TG" => i > j ? FlagGreen : FlagWhite,                          // per bend, green over white
            "BE" => Math.Abs(i - j) < 1 || Math.Abs(i - j - 1) < 1 ? FlagYellow : FlagRed, // the yellow bend
            "AG" => i < 3 ? FlagBlack : FlagBlue,
            "JU" => i < 3 ? FlagWhite : j % 2 == 0 ? FlagRed : FlagWhite,
            "BS" or "BL" => middle ? (canton == "BS" ? FlagBlack : FlagRed) : FlagWhite, // the crozier
            "AR" or "AI" or "SH" or "UR" => middle ? FlagBlack : canton == "SH" || canton == "UR" ? FlagYellow : FlagWhite,
            "SG" => middle ? FlagWhite : FlagGreen,                         // the fasces
            "NW" => middle ? FlagWhite : FlagRed,                           // the keys
            "GL" => middle ? FlagBlack : FlagRed,                           // Saint Fridolin
            "SZ" => (i == 1 && j <= 2) || (j == 1 && i <= 2) ? FlagWhite : FlagRed, // the small cross by the pole
            _ => cross ? FlagWhite : FlagRed,                               // CH, and GR (its three leagues are too fine)
        };
    }
}
