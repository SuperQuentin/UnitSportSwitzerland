using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Render colours of town buildings by region and era (#2460, S22 of #2250). Before it, every Swiss block of flats, shop
/// and office had one kind colour (a near-neutral beige that the Cartoon shade turns blue-grey), so Geneva, Lausanne and
/// Nyon read as one pale blue-grey city. A town building (old town, city centre, a city's residential quarter) now draws
/// its render from its canton's palette for its era, picked by a seed of its own position (so neighbours differ along a
/// street and a rebuild keeps each colour), with a small lightness spread so no two are exactly alike.
/// The colour rides in the vertex colour the mesh is built with once (no shader change, nothing per frame); the far
/// stand-in takes the same one. docs/notes/terrain/facade-colours.md.
/// </summary>
public static class FacadeColours
{
    /// <summary><c>--no-facadecolours</c>: the kind colours and the blue building shade of before S22, for before/after shots.</summary>
    public static bool Off { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-facadecolours");

    /// <summary>The palettes' regions: what a town's old buildings were built and rendered with.</summary>
    public enum Region : byte
    {
        /// <summary>Geneva: ochres, creams, sandstone greys.</summary>
        Geneva,
        /// <summary>The Vaud: Lausanne's molasse greens and greys, the lake towns' pastels.</summary>
        Vaud,
        /// <summary>Neuchâtel: the yellow Hauterive limestone, creams.</summary>
        Neuchatel,
        /// <summary>Fribourg: molasse grey-green, creams.</summary>
        Fribourg,
        /// <summary>The other Romand cantons (Valais, Jura): limewash whites, creams, pale ochre.</summary>
        Romand,
        /// <summary>Ticino: warm ochre, apricot, terracotta, pink.</summary>
        Ticino,
        /// <summary>Bern: green-grey sandstone, cream.</summary>
        Bern,
        /// <summary>Graubünden: white render, pale ochre.</summary>
        Grisons,
        /// <summary>The German-Swiss old towns: ox-blood, deep ochre, green-grey, blue-grey, sandstone.</summary>
        German,
    }

    /// <summary>The era a building's render belongs to.</summary>
    public enum Era : byte
    {
        /// <summary>Before 1920, or an old town's building of no year: the region's own colours.</summary>
        Historic,
        /// <summary>1920-1945: creams, light ochres, pale greys.</summary>
        Interwar,
        /// <summary>1946-1985: concrete greys, beige, pale brown, washed yellow.</summary>
        Postwar,
        /// <summary>1986 on: light render, off-white, a few strong accents.</summary>
        Modern,
    }

    /// <summary>The canton's region; "" (off the Swiss lattice) is none.</summary>
    public static Region? RegionOf(string canton) => canton.ToUpperInvariant() switch
    {
        "" => null,
        "GE" => Region.Geneva,
        "VD" => Region.Vaud,
        "NE" => Region.Neuchatel,
        "FR" => Region.Fribourg,
        "VS" or "JU" => Region.Romand,
        "TI" => Region.Ticino,
        "BE" => Region.Bern,
        "GR" => Region.Grisons,
        _ => Region.German,
    };

    /// <summary>A building's era by its year; a building of no year by its place (an old town's are old).</summary>
    public static Era EraOf(ushort year, SettlementClass place, uint seed) => year switch
    {
        0 => place == SettlementClass.OldTown ? Era.Historic
            : place == SettlementClass.CityCentre ? (Hash(seed, 11) < 0.6f ? Era.Historic : Era.Postwar)
            : Hash(seed, 11) < 0.35f ? Era.Historic : Hash(seed, 12) < 0.6f ? Era.Postwar : Era.Modern,
        < 1920 => Era.Historic,
        < 1946 => Era.Interwar,
        < 1986 => Era.Postwar,
        _ => Era.Modern,
    };

    /// <summary>Whether a building in this place, of this kind, takes a palette colour: town render only.</summary>
    public static bool Applies(SettlementClass place, BuildingKind kind) =>
        place is SettlementClass.OldTown or SettlementClass.CityCentre or SettlementClass.CityResidential
        && kind is BuildingKind.House or BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Civic;

    /// <summary>
    /// The render colour (sRGB) of a town building, or null where it keeps its kind colour: off, off the Swiss lattice,
    /// outside a town, or a kind that is not rendered (barns, sheds, churches, sheet metal).
    /// </summary>
    public static Color? Of(string canton, SettlementClass place, BuildingKind kind, ushort year, uint seed)
    {
        if (Off || !Applies(place, kind) || RegionOf(canton) is not { } region) return null;
        var palette = Palette(region, EraOf(year, place, seed));
        var c = palette[(int)(Hash(seed, 1) * palette.Length) % palette.Length];
        // a little lightness each way, so two of one colour side by side still part at their seam
        float l = 0.94f + 0.10f * Hash(seed, 2);
        return new Color(Mathf.Min(c.R * l, 1f), Mathf.Min(c.G * l, 1f), Mathf.Min(c.B * l, 1f));
    }

    /// <summary>A building's own seed: its tile's id (hashed, no LV95 maths: #1443) and its first vertex, not its index (a rebuild keeps its colour).</summary>
    public static uint Seed(TileId tile, float x, float z) =>
        (uint)tile.GetHashCode() * 73856093u
        ^ (uint)(int)MathF.Floor(x * 4f) * 40503u ^ (uint)(int)MathF.Floor(z * 4f) * 9973u;

    /// <summary>
    /// A wall's colour (linear) a hair's breadth off, by its house's own seed (#3089): at most two of 255 steps a channel, which
    /// nobody sees, but the shader reads the house's own number from it (<c>own_number</c>: shutters or none, festive lights).
    /// A village's houses share their kind's one colour, and the storey height that told them apart is a centimetre
    /// other on the Earth than on the flat map; the seed is the same on both (<see cref="BuildingPlace.Place.Seed"/>).
    /// The number is what each byte leaves over 5, not the colour itself: two builds that know a house's year differently
    /// age its colour differently, and it is still the same house.
    /// </summary>
    public static Color Own(Color wall, uint seed)
    {
        // the middle of a step: the mesh stores a colour in bytes
        float Step(float c, uint salt)
        {
            int was = Mathf.Clamp((int)MathF.Round(c * 255f), 0, 255), digit = (int)(Hash(seed, salt) * 5f);
            int now = was + (digit - was % 5 + 7) % 5 - 2;
            return ((now < 0 ? now + 5 : now > 254 ? now - 5 : now) + 0.4f) / 255f;
        }
        return new Color(Step(wall.R, 11), Step(wall.G, 12), Step(wall.B, 13), wall.A);
    }

    /// <summary>0..1 from a seed and a salt.</summary>
    public static float Hash(uint seed, uint salt)
    {
        uint h = seed ^ (salt * 0x9E3779B9u);
        h ^= h >> 16; h *= 0x7FEB352Du; h ^= h >> 15; h *= 0x846CA68Bu; h ^= h >> 16;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }

    private static Color C(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);

    /// <summary>The colours a region's buildings of an era are rendered in (sRGB).</summary>
    public static Color[] Palette(Region region, Era era) => era switch
    {
        Era.Historic => Historic[(int)region],
        Era.Interwar => Interwar[(int)region],
        Era.Postwar => Postwar,
        _ => Modern,
    };

    // The historic palettes, by Region. Saturated enough to survive the Cartoon's blue shade.
    private static readonly Color[][] Historic =
    [
        // Geneva: ochre, cream, sandstone grey, buff, pale apricot, stone
        [C(214, 178, 112), C(232, 216, 178), C(178, 172, 156), C(222, 196, 146), C(228, 190, 150), C(196, 188, 168)],
        // Vaud: molasse green-grey, warm grey, cream, pastel yellow, pastel pink, pale green
        [C(160, 168, 140), C(176, 170, 158), C(232, 218, 182), C(236, 214, 140), C(226, 182, 166), C(190, 206, 170)],
        // Neuchâtel: Hauterive yellow, deep yellow, cream, pale ochre
        [C(222, 196, 118), C(212, 176, 92), C(234, 220, 180), C(226, 200, 144)],
        // Fribourg: molasse grey-green, green-grey, cream, warm grey
        [C(162, 166, 140), C(176, 180, 156), C(228, 214, 180), C(184, 176, 160)],
        // Romand: limewash white, cream, pale ochre, pale pink
        [C(238, 234, 222), C(232, 218, 184), C(222, 196, 142), C(228, 198, 182)],
        // Ticino: ochre, apricot, terracotta, pink, warm yellow
        [C(220, 168, 92), C(232, 172, 124), C(196, 116, 84), C(228, 164, 150), C(236, 202, 120)],
        // Bern: green-grey sandstone, cream, buff
        [C(168, 172, 140), C(150, 158, 128), C(230, 216, 182), C(212, 194, 150)],
        // Grisons: white render, pale ochre, cream, pale grey
        [C(240, 238, 230), C(226, 204, 152), C(234, 222, 192), C(206, 204, 196)],
        // German: ox-blood, deep ochre, green-grey, blue-grey, sandstone, cream, pale green
        [C(170, 86, 70), C(206, 152, 74), C(150, 162, 136), C(140, 156, 170), C(204, 178, 140), C(232, 218, 182), C(176, 200, 164)],
    ];

    // The interwar palettes: the region's lighter, softer colours.
    private static readonly Color[][] Interwar =
    [
        [C(232, 214, 172), C(222, 200, 156), C(206, 200, 186)],
        [C(230, 220, 190), C(214, 208, 184), C(232, 210, 170)],
        [C(234, 216, 164), C(230, 220, 190)],
        [C(214, 210, 188), C(232, 220, 192)],
        [C(236, 228, 206), C(228, 210, 172)],
        [C(234, 196, 148), C(236, 210, 160), C(230, 186, 168)],
        [C(220, 214, 188), C(234, 222, 192)],
        [C(236, 232, 220), C(230, 214, 176)],
        [C(226, 206, 160), C(214, 196, 168), C(196, 204, 184)],
    ];

    // 1946-1985 everywhere: concrete greys, beige, pale brown, washed yellow, a pale blue-grey of the sixties.
    private static readonly Color[] Postwar =
        [C(184, 182, 174), C(206, 198, 180), C(176, 160, 136), C(226, 214, 168), C(168, 172, 172), C(196, 196, 186)];

    // 1986 on everywhere: off-white, light grey render, a warm white, and the odd strong accent.
    private static readonly Color[] Modern =
        [C(240, 238, 232), C(224, 222, 216), C(236, 228, 212), C(242, 240, 236), C(92, 94, 98), C(196, 118, 86)];
}
