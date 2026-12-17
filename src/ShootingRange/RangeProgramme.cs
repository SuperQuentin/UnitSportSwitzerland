using UnitSport.Items;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

// Plain C#, no Godot: linked into the unit tests (docs/notes/combat/shooting-programmes.md). The clock is passed in.

/// <summary>The Swiss shooting programmes a lane can be shot with (#2499). The number goes over the wire.</summary>
public enum ProgrammeId : byte { None, Compulsory300, Field300, Compulsory25, Field25 }

/// <summary>What a finished programme earns beside its points.</summary>
public enum ProgrammeAward : byte { None, Card, Wreath }

/// <summary>Shots fired in one go on one command: how many, and within how many seconds of "Feuer" (0: no limit).</summary>
public readonly record struct ProgrammeString(int Shots, double Seconds)
{
    public bool Timed => Seconds > 0;
}

/// <summary>One exercise of a programme: the card, whether every shot is shown as it falls or the whole string at its end, the sighting shots allowed before it, and its strings.</summary>
public sealed record ProgrammeStage(TargetType Target, bool Rapid, int Sighting, params ProgrammeString[] Strings)
{
    public int Shots { get; } = Strings.Sum(s => s.Shots);
    public int Most => Shots * TargetFace.Of(Target).Best;

    /// <summary>"Target B4, 2 + 3 shots, 20 s each".</summary>
    public string Describe()
    {
        string card = Target switch { TargetType.A5 => "Target A5", TargetType.B4 => "Target B4", _ => "Rapid target" };
        string shots = Strings.Length > 1 && Strings.All(s => s.Shots == 1) ? $"{Strings.Length} x 1 shot" : string.Join(" + ", Strings.Select(s => s.Shots)) + " shots";
        double limit = Strings[0].Seconds;
        return $"{card}, {shots}, {(limit <= 0 ? "no time limit" : limit >= 120 ? $"{limit / 60:0} min" : $"{limit:0} s")}{(Strings.Length > 1 ? " each" : "")}";
    }
}

/// <summary>
/// One of the Confederation's or the federation's programmes as data (#2499): sources and what each number rests on are in <c>docs/notes/combat/shooting-programmes.md</c>.
/// Limits are the ones for elite and seniors, for everybody: the game knows no age. A recreation: no logo, no badge, and the result sheet says it is not an official result.
/// </summary>
/// <param name="Key">The name the best result is kept under.</param>
/// <param name="Pass">The points needed to pass; 0 for a programme with no pass mark.</param>
/// <param name="MostZeros">The zeros allowed to pass.</param>
/// <param name="Card">The points for the recognition card.</param>
/// <param name="Wreath">The points for the wreath; 0 for a programme without one.</param>
/// <param name="FigureWreath">Every shot on the bust earns the wreath too, whatever the points.</param>
public sealed record RangeProgramme(ProgrammeId Id, string Key, int DistanceM, string German, string French, string Italian, string English,
    int Pass, int MostZeros, int Card, int Wreath, bool FigureWreath, params ProgrammeStage[] Stages)
{
    /// <summary>How long after its time a shot still counts, s. A client starts its clock when the server's "Feuer" reaches it and its last shot needs the way back, so an
    /// honest shot in the last moment arrives one round trip late; this covers one of half a second. The shooter's own clock stops at the limit itself.</summary>
    public const double NetworkGrace = 0.5;

    /// <summary>From the first command to "Feuer" (rifle) or "Achtung" (pistol), s: ours, the ordinance gives none. From "Achtung" to "Feuer", s: the ordinance's for 25 m stands.</summary>
    public const double CommandSeconds = 3, AttentionSeconds = 7;

    private static ProgrammeString S(int shots, double seconds) => new(shots, seconds);

    public static readonly IReadOnlyList<RangeProgramme> All =
    [
        new(ProgrammeId.Compulsory300, "compulsory300", 300, "Obligatorisches Programm", "Programme obligatoire", "Programma obbligatorio", "Compulsory programme",
            42, 3, 66, 0, false,
            new(TargetType.A5, false, 3, S(5, 600)), new(TargetType.B4, false, 3, S(5, 600)), new(TargetType.B4, true, 0, S(2, 20), S(3, 20)), new(TargetType.B4, true, 0, S(5, 40))),
        new(ProgrammeId.Field300, "field300", 300, "Feldschiessen", "Tir en campagne", "Tiro in campagna", "Field shooting",
            0, 0, 55, 57, true,
            new(TargetType.B4, false, 0, S(6, 360)), new(TargetType.B4, true, 0, S(3, 60), S(3, 60)), new(TargetType.B4, true, 0, S(6, 60))),
        new(ProgrammeId.Compulsory25, "compulsory25", 25, "Obligatorisches Programm", "Programme obligatoire", "Programma obbligatorio", "Compulsory programme, pistol",
            120, 3, 175, 0, false,
            new(TargetType.RapidPistol, false, 0, S(5, 0)), new(TargetType.RapidPistol, true, 0, S(5, 50)), new(TargetType.RapidPistol, true, 0, S(5, 40)), new(TargetType.RapidPistol, true, 0, S(5, 30))),
        new(ProgrammeId.Field25, "field25", 25, "Feldschiessen", "Tir en campagne", "Tiro in campagna", "Field shooting, pistol",
            0, 0, 153, 159, false,
            new(TargetType.RapidPistol, false, 0, S(1, 20), S(1, 20), S(1, 20)), new(TargetType.RapidPistol, true, 0, S(5, 50)), new(TargetType.RapidPistol, true, 0, S(5, 40)), new(TargetType.RapidPistol, true, 0, S(5, 30))),
    ];

    public static RangeProgramme? Of(ProgrammeId id) => id == ProgrammeId.None || (int)id > All.Count ? null : All[(int)id - 1];

    /// <summary>The programme after <paramref name="id"/> that is shot at a distance, round to none (the free series); none where there is none.</summary>
    public static ProgrammeId After(ProgrammeId id, int distanceM)
    {
        for (int i = (int)id; i < All.Count; i++)
            if (All[i].DistanceM == distanceM) return All[i].Id;
        return ProgrammeId.None;
    }

    public bool Pistol => DistanceM < 50;

    public int Shots { get; } = Stages.Sum(s => s.Shots);
    public int Most { get; } = Stages.Sum(s => s.Most);

    /// <summary>The service weapon it is shot with: the normal Fass 90 in any colour, or the pistol. The precision Fass 90 and the hunting rifle are none.</summary>
    public bool Allows(ItemId gun) => Pistol ? gun == ItemId.Pistol : Fass90.Of(gun) is { Precision: false };

    /// <summary>The name in a region's language; English where none of the three is spoken.</summary>
    public string Name(StreetLanguage language) => language switch
    {
        StreetLanguage.German => German, StreetLanguage.French => French, StreetLanguage.Italian => Italian, _ => English,
    };

    /// <summary>Passed or not; null for a programme that has no pass mark.</summary>
    public bool? Passed(int points, int zeros) => Pass == 0 ? null : points >= Pass && zeros <= MostZeros;

    /// <summary>What the points, and the shots on the bust, earn.</summary>
    public ProgrammeAward Award(int points, int figures) =>
        Wreath > 0 && (points >= Wreath || FigureWreath && figures >= Shots) ? ProgrammeAward.Wreath : points >= Card ? ProgrammeAward.Card : ProgrammeAward.None;
}

/// <summary>
/// One programme being shot (#2499), as the server runs it: the stage, the string, the clock, and the points. The phases:
/// <see cref="RangePhase.Sighting"/> (untimed, up to the stage's allowance) - the shooter's go - <see cref="RangePhase.Command"/> -
/// (pistol) <see cref="RangePhase.Attention"/> - <see cref="RangePhase.Fire"/> - <see cref="RangePhase.Ready"/> (what was hit is shown) - go ... <see cref="RangePhase.Done"/>.
/// A string ends with its last shot or <see cref="RangeProgramme.NetworkGrace"/> after its time; a shot not fired by then is a zero. A shot outside "Feuer" is refused.
/// </summary>
public sealed class ProgrammeRun
{
    private readonly List<RangeMark> _marks = new(8), _hidden = new(8);
    private readonly int[] _points;

    public RangeProgramme Programme { get; }
    public int Stage { get; private set; }

    /// <summary>The string being shot, or the next one; the stage's count of strings once all are shot.</summary>
    public int Round { get; private set; }
    public RangePhase Phase { get; private set; }

    /// <summary>When the phase began, on the clock the caller passes in.</summary>
    public double Since { get; private set; }

    /// <summary>Shots fired in this string (or of the sighting allowance), the ones not shown yet included.</summary>
    public int Fired { get; private set; }

    /// <summary>What everybody may see of the stage: the sighting shots, or the scored ones shown so far. The shots of a rapid string are not here before its end.</summary>
    public IReadOnlyList<RangeMark> Marks => _marks;

    /// <summary>The points shown so far, per stage.</summary>
    public IReadOnlyList<int> Points => _points;
    public int Total => _points.Sum();
    public int Zeros { get; private set; }

    /// <summary>The shots on the bust of the field target, the 4 included.</summary>
    public int Figures { get; private set; }

    public ProgrammeStage Exercise => Programme.Stages[Stage];
    public TargetFace Face => TargetFace.Of(Exercise.Target);

    public ProgrammeRun(RangeProgramme programme, double now)
    {
        Programme = programme;
        _points = new int[programme.Stages.Length];
        EnterStage(0, now);
    }

    /// <summary>A command or a timed string is running: the clock, not the shooter, says how it goes on.</summary>
    public bool Clocked => Phase is RangePhase.Command or RangePhase.Attention || Phase == RangePhase.Fire && Exercise.Strings[Round].Timed;

    private void EnterStage(int stage, double now)
    {
        (Stage, Round) = (stage, 0);
        _marks.Clear();
        if (Exercise.Sighting > 0) Set(RangePhase.Sighting, now);
        else Begin(now);
    }

    private void Set(RangePhase phase, double at) => (Phase, Since, Fired) = (phase, at, phase is RangePhase.Sighting or RangePhase.Fire ? 0 : Fired);

    /// <summary>The next string: on command, or at once when it has no time limit.</summary>
    private void Begin(double now)
    {
        if (Round == 0) _marks.Clear();   // the sighting shots make way
        _hidden.Clear();
        Fired = 0;
        Set(Exercise.Strings[Round].Timed ? RangePhase.Command : RangePhase.Fire, now);
    }

    /// <summary>The shooter is ready: the sighting shots are over, or the next string may be called. False while a string is called or shot, and once all is done.</summary>
    public bool Go(double now)
    {
        Advance(now);
        if (Phase == RangePhase.Sighting) Begin(now);
        else if (Phase != RangePhase.Ready) return false;
        else if (Round < Exercise.Strings.Length) Begin(now);
        else EnterStage(Stage + 1, now);
        return true;
    }

    /// <summary>Moves the clock on: the commands follow each other, a string whose time is over ends. True when anything changed.</summary>
    public bool Advance(double now)
    {
        bool changed = false;
        while (true)
        {
            double over = Phase switch
            {
                RangePhase.Command => Since + RangeProgramme.CommandSeconds,
                RangePhase.Attention => Since + RangeProgramme.AttentionSeconds,
                RangePhase.Fire when Exercise.Strings[Round].Timed => Since + Exercise.Strings[Round].Seconds + RangeProgramme.NetworkGrace,
                _ => double.PositiveInfinity,
            };
            // the last instant of the grace still counts
            if (Phase == RangePhase.Fire ? !(now > over) : !(now >= over)) return changed;
            if (Phase == RangePhase.Fire) Close(now);
            else Set(Phase == RangePhase.Command && Programme.Pistol ? RangePhase.Attention : RangePhase.Fire, over);   // from when it was due, not from when somebody looked
            changed = true;
        }
    }

    /// <summary>Whether a shot is taken at this moment of the phase (its time apart: <see cref="Advance"/> first).</summary>
    public bool Open => Phase == RangePhase.Fire || Phase == RangePhase.Sighting && Fired < Exercise.Sighting;

    /// <summary>One more shot; false (and nothing changed but the clock) outside the sighting allowance and the strings.</summary>
    public bool Add(RangeMark mark, double now)
    {
        Advance(now);
        if (!Open) return false;
        Fired++;
        if (Phase == RangePhase.Sighting)
        {
            _marks.Add(mark);
            return true;
        }
        if (Exercise.Rapid) _hidden.Add(mark); else Show(mark);
        if (Fired >= Exercise.Strings[Round].Shots) Close(now);
        return true;
    }

    private void Show(RangeMark mark)
    {
        _marks.Add(mark);
        _points[Stage] += mark.Rings;
        if (mark.Rings == 0) Zeros++;
        if (Exercise.Target == TargetType.B4 && mark.Rings >= 3) Figures++;
    }

    /// <summary>The string is over: what it hid is shown, what was not fired is a zero.</summary>
    private void Close(double now)
    {
        foreach (var mark in _hidden) Show(mark);
        _hidden.Clear();
        for (int i = Fired; i < Exercise.Strings[Round].Shots; i++) Show(default);
        Round++;
        Set(Round == Exercise.Strings.Length && Stage == Programme.Stages.Length - 1 ? RangePhase.Done : RangePhase.Ready, now);
    }
}

/// <summary>What is called out on a range, in the region's language with its English meaning (#2499). Text only.</summary>
public static class RangeCalls
{
    /// <summary>
    /// A command and its meaning. The rifle's are the ordinance's for the Feldschiessen (annex 1, 5), the pistol's those for a 25 m stand with fixed targets (13, 9), each from its German,
    /// French and Italian text. The ordinance has no word to end a rifle string, so none is given there. English only where none of the three is spoken.
    /// </summary>
    public static (string Local, string English) Command(RangePhase phase, bool pistol, StreetLanguage language)
    {
        (string De, string Fr, string It, string En) = (phase, pistol) switch
        {
            (RangePhase.Command, false) => ("Anschlagen", "Epaulez", "Per sparare pronti", "Take aim"),
            (RangePhase.Command, true) => ("Sind Sie bereit?", "Tireurs prêts?", "È pronto?", "Are you ready?"),
            (RangePhase.Attention, _) => ("Achtung", "Attention", "Attenzione", "Attention"),
            (RangePhase.Fire, _) => ("Feuer", "Feu", "Fuoco", "Fire"),
            (RangePhase.Ready or RangePhase.Done, true) => ("Halt", "Halte", "Alt", "Stop"),
            _ => ("", "", "", ""),
        };
        return (language switch { StreetLanguage.German => De, StreetLanguage.French => Fr, StreetLanguage.Italian => It, _ => En }, language == StreetLanguage.English ? "" : En);
    }

    /// <summary>
    /// The time called <paramref name="elapsed"/> seconds into a string of <paramref name="limit"/>: in the ordinance's way the seconds gone, every 10, in the long single fire every 60 and after
    /// five minutes every 10; the last five seconds are counted down. 0 when nothing is being called (a call stands for <see cref="CallStands"/> s).
    /// </summary>
    public static (int Seconds, bool Count) Time(double limit, double elapsed)
    {
        if (limit <= 0 || elapsed < 0 || elapsed >= limit) return default;
        double left = limit - elapsed;
        if (left <= 5) return ((int)Math.Ceiling(left), true);
        int step = limit > 60 && elapsed < 300 ? 60 : 10, called = (int)(elapsed / step) * step;
        return called > 0 && elapsed - called < CallStands ? (called, false) : default;
    }

    /// <summary>How long a call of the time stays up, s.</summary>
    public const double CallStands = 2.5;
}
