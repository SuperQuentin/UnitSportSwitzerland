namespace UnitSport.ShootingRange;

// Plain C#, no Godot: linked into the unit tests (docs/notes/terrain/shooting-ranges.md).

/// <summary>
/// Where a held lane's shooting stands: free sighting shots, the ten that count, or a finished series. A programme (<see cref="ProgrammeRun"/>, #2499) has its sighting shots and its end
/// too, and between them <see cref="Ready"/> (waiting for the shooter's go, the last string shown), the two commands and <see cref="Fire"/> (a string is shot).
/// </summary>
public enum RangePhase : byte { Sighting, Series, Done, Ready, Command, Attention, Fire }

/// <summary>One shot on a lane: where it met the lane's own card (right and up of the middle, m) and its ring; a miss (0) has no place.</summary>
public readonly record struct RangeMark(float Right, float Up, byte Rings, bool OnCard);

/// <summary>
/// The shooting on one held lane (#2407): sighting shots as many as the shooter likes (the last <see cref="Shots"/> are kept), then a series of
/// <see cref="Shots"/> that counts, at most 100. The score is always the sum of the rings given here, by the server.
/// </summary>
public sealed class RangeSeries
{
    public const int Shots = 10;

    private readonly List<RangeMark> _marks = new(Shots);

    public RangePhase Phase { get; private set; } = RangePhase.Sighting;

    /// <summary>The series' shots in order, or the last sighting shots.</summary>
    public IReadOnlyList<RangeMark> Marks => _marks;

    /// <summary>Whether a shot is taken now: a finished series takes none until the next begins.</summary>
    public bool Open => Phase != RangePhase.Done;

    public int Total => Sum(_marks);

    /// <summary>Whether a shot taken in this phase counts: the one question "is a scored shot under way" is asked here (#2498), so a programme with several stages, some with no sighting shots, changes it in one place: from its first command to its end all of it counts, the pauses between two strings included.</summary>
    public static bool Scores(RangePhase phase) => phase is not (RangePhase.Sighting or RangePhase.Done);

    public bool Scored => Scores(Phase);

    public static int Sum(IReadOnlyList<RangeMark> marks)
    {
        int sum = 0;
        for (int i = 0; i < marks.Count; i++) sum += marks[i].Rings;
        return sum;
    }

    /// <summary>One more shot; false (and nothing kept) when the series is over.</summary>
    public bool Add(RangeMark mark)
    {
        if (!Open) return false;
        if (Phase == RangePhase.Sighting && _marks.Count == Shots) _marks.RemoveAt(0);
        _marks.Add(mark);
        if (Phase == RangePhase.Series && _marks.Count == Shots) Phase = RangePhase.Done;
        return true;
    }

    /// <summary>On to the next part: the series after the sighting shots, new sighting shots after a finished series. A running series is shot to its end (false).</summary>
    public bool Next()
    {
        if (Phase == RangePhase.Series) return false;
        Phase = Phase == RangePhase.Sighting ? RangePhase.Series : RangePhase.Sighting;
        _marks.Clear();
        return true;
    }
}
