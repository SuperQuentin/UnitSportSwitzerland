using System;

namespace UnitSport.Concert;

/// <summary>How a press landed on the beat (#1150).</summary>
public enum PogoGrade : byte { None, Perfect, Good, Miss }

/// <summary>The special moves of a new best (#2501): three new emotes and the existing break set (a windmill, a headspin).</summary>
public enum PogoSpecial : byte { SpinJump, StarJump, KneeSlide, Break }

/// <summary>
/// The concert pogo's rhythm judge (#1150): a jump pressed on the song's beat as heard is Perfect
/// or Good and keeps the dancer pogoing, a press off the beat (or twice on one beat) is a Miss, and
/// a beat let go by while pogoing breaks the combo; two in a row end the pogo. Beats in, as a beat
/// count (<c>beat + phase</c>) and the beat's length in seconds, so the windows are in time, not in
/// beats. Pure C# (tier 0: <c>PogoBeatTests</c>).
/// </summary>
public sealed class PogoBeat
{
    /// <summary>Half windows round the beat, s.</summary>
    public const double PerfectSeconds = 0.07, GoodSeconds = 0.14;
    /// <summary>At a fast tempo the Good window never takes more than this share of the beat on each side.</summary>
    public const double MaxBeatShare = 0.4;
    /// <summary>Beats let go by in a row that end the pogo.</summary>
    public const int MissesToStop = 2;
    /// <summary>A second hit within this many beats of the first starts the rhythm cue (#2501).</summary>
    public const int CueWithinBeats = 4;
    /// <summary>The rhythm cue holds this many beats after the last hit.</summary>
    public const int CueHoldBeats = 2;
    /// <summary>The first combo that plays a special move, and the steps after it in the same run (#2501).</summary>
    public const int SpecialMin = 8, SpecialStep = 16;

    public int Combo { get; private set; }
    public int Best { get; private set; }
    public bool Pogoing { get; private set; }
    /// <summary>The last grade and the beat it was given on, for the screen.</summary>
    public PogoGrade Last { get; private set; }
    public int LastBeat { get; private set; } = int.MinValue;

    /// <summary>The player is tapping in rhythm (#2501): two hits within <see cref="CueWithinBeats"/>, held until <see cref="CueHoldBeats"/> after the last.</summary>
    public bool Cueing { get; private set; }

    /// <summary>The best combo kept between sessions (<c>GameSettings.PogoBest</c>), set by the owner of the judge; raised as the combo passes it.</summary>
    public int Stored { get; set; }

    private int _floor;     // the stored best as the current run began: what a special move must pass
    private int _special;   // the combo the run's last special move came at, 0 none
    private bool _specialDue;
    private int _hit = int.MinValue, _checked = int.MinValue, _missed;

    /// <summary>The Good half window for this tempo, s.</summary>
    public static double Window(double secondsPerBeat) => Math.Min(GoodSeconds, secondsPerBeat * MaxBeatShare);

    /// <summary>A jump pressed at <paramref name="beats"/>.</summary>
    public PogoGrade Press(double beats, double secondsPerBeat)
    {
        int n = (int)Math.Round(beats);
        double off = Math.Abs(beats - n) * secondsPerBeat;
        var grade = n == _hit || off > Window(secondsPerBeat) ? PogoGrade.Miss
            : off <= Math.Min(PerfectSeconds, Window(secondsPerBeat) * 0.5) ? PogoGrade.Perfect : PogoGrade.Good;
        Last = grade;
        LastBeat = n;
        if (grade == PogoGrade.Miss)
        {
            EndRun();
            return grade;
        }
        // a hit within a few beats of the one before: the player is tapping in rhythm (#2501)
        if (_hit != int.MinValue && n - _hit is >= 1 and <= CueWithinBeats) Cueing = true;
        _hit = n;
        _missed = 0;
        Pogoing = true;
        if (Combo == 0) _floor = Stored;
        Best = Math.Max(Best, ++Combo);
        if (Combo > Stored) Stored = Combo;
        int need = _special == 0 ? Math.Max(SpecialMin, _floor + 1) : _special + SpecialStep;
        if (Combo >= need) { _special = Combo; _specialDue = true; }
        return grade;
    }

    /// <summary>A special move is due (#2501): a new best of at least <see cref="SpecialMin"/>, once a run, then every <see cref="SpecialStep"/> more. Read once.</summary>
    public bool TakeSpecial()
    {
        bool due = _specialDue;
        _specialDue = false;
        return due;
    }

    private void EndRun() => Combo = _special = 0;

    /// <summary>
    /// Every frame: the beats whose window closed by <paramref name="beats"/> with no hit count as
    /// let go by while pogoing. True when that ended the pogo.
    /// </summary>
    public bool Tick(double beats, double secondsPerBeat)
    {
        int closed = (int)Math.Floor(beats - Window(secondsPerBeat) / secondsPerBeat);
        if (_checked == int.MinValue || closed < _checked || closed - _checked > 8) _checked = closed;   // a start, a seek, a new song
        bool stopped = false;
        for (; _checked < closed; )
        {
            int n = ++_checked;
            if (!Pogoing || n == _hit) continue;
            EndRun();
            Last = PogoGrade.Miss;
            LastBeat = n;
            if (++_missed >= MissesToStop) { Pogoing = false; stopped = true; }
        }
        if (Cueing && beats - _hit > CueHoldBeats) Cueing = false;
        return stopped;
    }

    /// <summary>Off the floor, or a new show: everything but the best combo forgotten.</summary>
    public void Reset()
    {
        Combo = _missed = _special = 0;
        Pogoing = Cueing = _specialDue = false;
        Last = PogoGrade.None;
        _hit = _checked = LastBeat = int.MinValue;
    }

    /// <summary>
    /// The special move for a new best (#2501), never the one before it (<paramref name="last"/>, null for the first): the break set
    /// only when <paramref name="breakFits"/> (its two-bar halves must start on a fourth bar). <paramref name="salt"/> varies the pick.
    /// </summary>
    public static PogoSpecial PickSpecial(PogoSpecial? last, bool breakFits, uint salt)
    {
        Span<PogoSpecial> options = stackalloc PogoSpecial[4];
        int n = 0;
        foreach (var special in Enum.GetValues<PogoSpecial>())
            if (special != last && (breakFits || special != PogoSpecial.Break)) options[n++] = special;
        return options[(int)((salt * 2654435761u >> 8) % (uint)n)];
    }
}
