namespace UnitSport.World;

/// <summary>
/// The timetabled trains' own rules (#76 T2), pure: where a train's head stands at a platform (SBB's H-board for its length), how
/// long it dwells at least, how hard it brakes for a stop, and which train a line runs. The rest of a train's timetable is the buses'
/// (<see cref="BusTimetable"/>, <see cref="BusPacing"/>). Docs: <c>docs/notes/world/traffic-trains-timetabled.md</c>.
/// </summary>
public static class TrainTimetable
{
    /// <summary>A train stands at a stop at least this long (s): GTFS gives the trains whole minutes, often the same for both.</summary>
    public const double MinDwell = 30;

    /// <summary>A train's service brake for a stop (m/s²): a gentle stop the passengers stand through.</summary>
    public const float Brake = 0.7f;

    /// <summary>Its head stands this far short of the platform's far end (m), where it does not stand centred.</summary>
    public const float BoardShort = 10f;

    /// <summary>
    /// Where a train's head stands at a platform, in metres along the platform's track in the train's direction of travel, the
    /// platform from <paramref name="from"/> to <paramref name="to"/> on that measure (#76 T2, SBB's H-board): centred when the train
    /// fits with <see cref="BoardShort"/> m to spare at each end, else <see cref="BoardShort"/> m short of the far end (a longer one
    /// overhangs the near end); on a platform under twice that, a quarter of it short of the far end.
    /// </summary>
    public static float BoardAt(float from, float to, float trainLength)
    {
        if (to < from) (from, to) = (to, from);
        float length = to - from;
        if (length < 2f * BoardShort) return to - length * 0.25f;
        if (trainLength <= length - 2f * BoardShort) return from + (length + trainLength) * 0.5f;
        return to - BoardShort;
    }

    /// <summary>The consists a line runs: <c>Player.RollingStock.Consists</c>' indices.</summary>
    public const int Regional = 0, InterCity = 1;

    /// <summary>
    /// The train a line runs (#76 T2, more rolling stock later): an S-Bahn, R or Léman Express line (<c>S3</c>, <c>R1</c>,
    /// <c>RL2</c>, <c>L1</c>) the regional FLIRT, an RE, IR, IC or EC line the InterCity push-pull.
    /// </summary>
    public static int ConsistOf(string number)
    {
        string n = number.Trim().ToUpperInvariant();
        return n.StartsWith("RE", StringComparison.Ordinal) || n.StartsWith("IR", StringComparison.Ordinal)
            || n.StartsWith("IC", StringComparison.Ordinal) || n.StartsWith("EC", StringComparison.Ordinal) ? InterCity : Regional;
    }

    /// <summary>
    /// Whether a platform edge's track numbers (OSM's <c>ref</c>, <c>"3;4"</c>, <c>"3/4"</c>, <c>"3AB"</c>) hold track
    /// <paramref name="track"/> (a stop's, sectors already dropped); false for an empty one.
    /// </summary>
    public static bool HoldsTrack(string? refs, string track)
    {
        if (string.IsNullOrWhiteSpace(refs) || track.Length == 0) return false;
        foreach (var part in refs.Split([';', '/', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int digits = 0;
            while (digits < part.Length && char.IsAsciiDigit(part[digits])) digits++;
            string one = digits > 0 ? part[..digits] : part;
            if (string.Equals(one, track, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
