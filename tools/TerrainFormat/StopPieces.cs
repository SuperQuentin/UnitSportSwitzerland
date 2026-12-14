namespace UnitSport.Terrain.Format;

/// <summary>A piece of a public transport stop's furniture (#2071): see <c>StopFurniture</c>.</summary>
public enum StopPiece : byte
{
    /// <summary>A town bus stop's pole: the yellow plate with the green "H", the name strip, the timetable case.</summary>
    BusPole,
    /// <summary>A PostAuto stop's pole: the yellow plate with the black horn.</summary>
    PostAutoPole,
    /// <summary>A tram stop's pole: the white plate with the green edge and the blue tram.</summary>
    TramPole,
    /// <summary>A rail halt's pole: the blue name board over a white plate with the train.</summary>
    RailPole,
    /// <summary>The timetable case alone, on its own two legs.</summary>
    TimetableCase,
    /// <summary>A town shelter (Wartehalle), glass and steel, one bay of 3 m, a bench inside.</summary>
    ShelterGlass,
    /// <summary>A busy stop's shelter, glass and steel, two bays (6 m), a long bench and the timetable inside.</summary>
    ShelterGlassLong,
    /// <summary>A village shelter, timber walls and a shingle roof, open to the road, a bench inside.</summary>
    ShelterWood,
    /// <summary>A bench alone: wooden slats on two steel legs.</summary>
    Bench,
    /// <summary>A litter bin on its post.</summary>
    Bin,
}

/// <summary>
/// The stop furniture's sizes the network stage places by (#2071), shared with the game's <c>StopFurniture</c> that draws them:
/// each piece's footprint on the ground (along the kerb, out from it) and its height, metres. A shelter's footprint is its posts'
/// (the roof overhangs it a little).
/// </summary>
public static class StopPieces
{
    /// <summary>The totem's column (#2071, <c>StopTotem</c>): width, depth, height.</summary>
    public const float TotemWidth = 0.46f, TotemDepth = 0.12f, TotemHeight = 2.8f;

    public static (float Length, float Depth, float Height) Footprint(StopPiece piece) => piece switch
    {
        StopPiece.ShelterGlass => (3.0f, 1.5f, 2.64f),
        StopPiece.ShelterGlassLong => (6.0f, 1.5f, 2.64f),
        StopPiece.ShelterWood => (3.2f, 1.8f, 2.62f),
        StopPiece.Bench => (1.8f, 0.42f, 0.89f),
        StopPiece.Bin => (0.38f, 0.37f, 1.0f),
        StopPiece.TimetableCase => (0.42f, 0.09f, 1.75f),
        _ => (0.66f, 0.14f, 2.8f),   // the poles
    };
}
