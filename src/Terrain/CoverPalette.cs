using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Ground colour per terrain vertex. Real swisstopo cover classes decide the surface;
/// altitude only fills in where TLM maps nothing (open farmland, meadow, alpine turf),
/// which is where the old altitude-band guesswork used to be wrong.
/// </summary>
public static class CoverPalette
{
    /// <summary>The permanent snow line: above it everything but open water is drawn white, and skis glide (#899).</summary>
    public const float SnowLine = 2900f;

    public static Color ColorFor(CoverClass cover, float altitude, float hash)
    {
        // hash in [0,1) gives stable per-vertex variation so large areas are not flat
        float v = (hash - 0.5f) * 0.06f;

        Color c = cover switch
        {
            CoverClass.Forest => new Color(0.16f, 0.29f, 0.15f),
            CoverClass.OpenForest => new Color(0.22f, 0.35f, 0.18f),
            CoverClass.Woodland => new Color(0.24f, 0.36f, 0.19f),
            CoverClass.Shrub => new Color(0.31f, 0.38f, 0.22f),
            CoverClass.Rock => new Color(0.46f, 0.43f, 0.40f),
            CoverClass.LooseRock => new Color(0.50f, 0.47f, 0.44f),
            CoverClass.Scree => new Color(0.55f, 0.52f, 0.47f),
            CoverClass.LooseScree => new Color(0.58f, 0.55f, 0.50f),
            CoverClass.Water => new Color(0.20f, 0.32f, 0.42f),
            CoverClass.Wetland => new Color(0.34f, 0.40f, 0.28f),
            CoverClass.Glacier => new Color(0.86f, 0.90f, 0.94f),
            CoverClass.Snowfield => new Color(0.80f, 0.84f, 0.88f),
            CoverClass.Boulders => new Color(0.49f, 0.46f, 0.42f),

            // cultivated ground: warmer and drier than pasture, because it is bare soil
            // between the plants for most of the year
            CoverClass.Vineyard => new Color(0.42f, 0.45f, 0.24f),
            CoverClass.Orchard => new Color(0.38f, 0.48f, 0.25f),
            CoverClass.Nursery => new Color(0.36f, 0.46f, 0.26f),
            CoverClass.Allotment => new Color(0.44f, 0.45f, 0.30f),
            CoverClass.Clearcut => new Color(0.40f, 0.42f, 0.26f),   // stumps and slash

            // managed green space: mown, so greener and more even than anything natural
            CoverClass.Park or CoverClass.Cemetery => new Color(0.30f, 0.47f, 0.24f),
            CoverClass.SportsField or CoverClass.Golf => new Color(0.26f, 0.50f, 0.22f),
            CoverClass.GrassStrip => new Color(0.34f, 0.49f, 0.25f),
            CoverClass.Campsite => new Color(0.35f, 0.46f, 0.27f),
            CoverClass.Leisure => new Color(0.38f, 0.44f, 0.30f),

            CoverClass.Pool => new Color(0.28f, 0.52f, 0.62f),
            CoverClass.Institution => new Color(0.46f, 0.46f, 0.42f),
            CoverClass.Industrial => new Color(0.42f, 0.42f, 0.41f),
            CoverClass.Quarry => new Color(0.60f, 0.56f, 0.48f),     // fresh cut rock
            CoverClass.Landfill => new Color(0.45f, 0.42f, 0.35f),
            CoverClass.Military => new Color(0.42f, 0.43f, 0.33f),
            CoverClass.Runway or CoverClass.Platform => new Color(0.33f, 0.33f, 0.33f),

            // Every car park is plain concrete now: #499 lays the bays out as geometry, and the
            // painted grid that used to stand in for them is gone (CoverFormat.PatternFor), so a
            // lot with real bays and one without read as the same surface instead of clashing.
            CoverClass.ParkingPublic or CoverClass.ParkingPrivate
                or CoverClass.ParkingPaved or CoverClass.RestArea => new Color(0.355f, 0.350f, 0.340f),
            CoverClass.PavedArea => new Color(0.36f, 0.36f, 0.35f),
            CoverClass.TownPaving => new Color(0.50f, 0.50f, 0.48f),   // stone and concrete slabs
            CoverClass.Gravel => new Color(0.60f, 0.56f, 0.47f),   // a village yard's grit, warm grey-beige (#2388)
            CoverClass.TunnelRoof => new Color(0.60f, 0.60f, 0.57f),   // poured concrete
            CoverClass.Border => new Color(0.56f, 0.25f, 0.69f),       // a test world's canton border (#1038), the stripes' purple

            // the earth fill's biomes (#1809): their own snow line is the biome's (FillBiome.SnowLineM), not the Alps'
            CoverClass.Sand => new Color(0.78f, 0.66f, 0.46f),
            CoverClass.DryGrass => new Color(0.62f, 0.57f, 0.36f),
            CoverClass.Tundra => new Color(0.47f, 0.45f, 0.33f),
            CoverClass.LushGround => new Color(0.24f, 0.44f, 0.18f),
            _ => OpenGround(altitude),
        };

        // snow caps everything above the permanent line except open water
        if (altitude > SnowLine && cover != CoverClass.Water && !IsBiomeGround(cover))
        {
            float t = Mathf.Clamp((altitude - SnowLine) / 250f, 0f, 1f);
            c = c.Lerp(new Color(0.92f, 0.94f, 0.96f), t);
        }

        // Alpha carries the surface pattern the shader should draw (bays, vine rows, mown
        // stripes), in quarter steps. Piggybacking on the vertex colour avoids a second
        // attribute stream; the cost is that alpha interpolates across a class boundary,
        // so a pattern can bleed one 2 m cell into its neighbour.
        float pattern = (byte)CoverFormat.PatternFor(cover) / 4f;
        return new Color(
            Mathf.Clamp(c.R + v, 0f, 1f),
            Mathf.Clamp(c.G + v, 0f, 1f),
            Mathf.Clamp(c.B + v, 0f, 1f),
            pattern);
    }

    /// <summary>The earth fill's biome grounds (#1809): drawn by their biome, which already put ice over its own snow line.</summary>
    public static bool IsBiomeGround(CoverClass cover) => cover is CoverClass.Sand or CoverClass.DryGrass or CoverClass.Tundra or CoverClass.LushGround;

    /// <summary>Unmapped ground: pasture low down, alpine turf then bare ground higher up.</summary>
    private static Color OpenGround(float altitude)
    {
        if (altitude < 900f) return new Color(0.33f, 0.47f, 0.22f);   // valley farmland
        if (altitude < 1500f) return new Color(0.36f, 0.47f, 0.24f);  // pasture
        if (altitude < 2100f) return new Color(0.43f, 0.47f, 0.27f);  // alpine meadow
        if (altitude < 2600f) return new Color(0.48f, 0.47f, 0.36f);  // sparse turf
        return new Color(0.52f, 0.50f, 0.45f);                        // bare ground
    }

    /// <summary>Cheap stable hash of a grid position, in [0,1).</summary>
    public static float Hash(int col, int row)
    {
        uint h = (uint)(col * 73856093) ^ (uint)(row * 19349663);
        h ^= h >> 13;
        h *= 0x85EBCA6B;
        h ^= h >> 16;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }
}
