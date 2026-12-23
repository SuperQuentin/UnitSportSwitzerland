// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "A song from the DJ").

using UnitSport.Concert;
using UnitSport.Occasions.Festivals.Fasnacht;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// What you play for the DJ (#2342, playtest note 5): about ten seconds on the beat of the song you ask for, a pure function of its tempo and a seed. Four
/// beats of count-in, then one paw a beat with a gap in some bars, so holding a rhythm blindly is not enough. A very fast song is played on every other
/// beat, a very slow one on its half beats, so paws are always 0.4 to 1 s apart.
/// </summary>
public sealed class SongAudition
{
    public const int LeadBeats = 4;

    /// <summary>About how long the paws last, s, after the count-in.</summary>
    public const double PlaySeconds = 8;

    /// <summary>Seconds between two counts of the game: the song's beat, or twice or half of it.</summary>
    public double Step { get; }

    /// <summary>When each paw is due, s from the start (the first count-in beat is 0).</summary>
    public double[] Due { get; }

    /// <summary>The whole audition, s.</summary>
    public double Seconds { get; }

    public SongAudition(int seed, double bpm)
    {
        Step = 60.0 / Math.Clamp(bpm, 20, 400);
        while (Step < 0.4) Step *= 2;
        while (Step > 1.0) Step /= 2;
        int bars = Math.Max(2, (int)Math.Round(PlaySeconds / Step / 4));
        var rng = new Random(seed);
        var due = new List<double>();
        for (int bar = 0; bar < bars; bar++)
        {
            int gap = bar > 0 && rng.Next(3) > 0 ? 1 + rng.Next(3) : -1;   // the first bar is whole, and no bar lacks its first beat
            for (int k = 0; k < 4; k++)
                if (k != gap) due.Add((LeadBeats + bar * 4 + k) * Step);
        }
        Due = [.. due];
        Seconds = (LeadBeats + bars * 4) * Step;
    }

    /// <summary>Where in the song the audition starts, s: the first beat of a bar about a third in, where a song is in full swing.</summary>
    public static double From(double duration, double bpm, double firstBeat, int downbeat, double seconds)
    {
        double beat = 60.0 / Math.Clamp(bpm, 20, 400);
        double at = firstBeat + (downbeat + 4 * Math.Floor(duration * 0.3 / (4 * beat))) * beat;
        return Math.Clamp(at, 0, Math.Max(0, duration - seconds - 1));
    }
}

/// <summary>What the DJ makes of an audition.</summary>
public enum SongVerdict { Yes, No, Left, Implausible }

/// <summary>One graded audition.</summary>
public readonly record struct SongScore(SongVerdict Verdict, int Hit, int Paws, double Share);

/// <summary>The rules of asking the DJ for a song (#2342, playtest note 5): who may ask when, what is good enough, and what no hand can have played. Pure.</summary>
public static class SongRules
{
    /// <summary>The share of the most points that is good enough.</summary>
    public const double Pass = 0.55;

    /// <summary>How long before asking again, s: after a no, and after a song was taken.</summary>
    public const double WaitAfterNo = 45, WaitAfterYes = 180;

    /// <summary>The most asked songs waiting; the stage's own queue (<see cref="StageMusic.MaxQueued"/>) holds more.</summary>
    public const int MaxWaiting = 3;

    /// <summary>A bot asks at most this often, all bots together, s, and only while no visitor's song waits.</summary>
    public const double BotEvery = 900;

    /// <summary>How near the booth's front one must stand, m (E reaches less).</summary>
    public const float Reach = 2.4f;

    /// <summary>An audition's answer may come this much after its end, s.</summary>
    public const double Late = 15;

    /// <summary>
    /// How long the DJ's headphones take to change heads, s: the song's first count comes after it. Known to the client only: the answer is that much later, well within
    /// <see cref="Late"/>, and one sent before the song was through is refused as ever.
    /// </summary>
    public const double Handover = 1.0;

    /// <summary>The DJ's word as he takes his headphones off for someone.</summary>
    public const string Lend = "Here, take my headphones. Tap along!";

    /// <summary>Two taps of one hand are farther apart than this, s.</summary>
    public const double FastestTap = 0.05;

    /// <summary>Everything the DJ looks at before letting someone play for a song.</summary>
    public readonly record struct Ask(bool Party, bool Contest, bool Show, bool Near, bool Known, bool OnOrWaiting, bool Playing, bool MineWaits, int Waiting, double Wait, bool Bot, bool BotTurn, bool MusicOff = false, bool Lent = false);

    /// <summary>Why not now, in the DJ's words, or null: go on, play.</summary>
    public static string? Refusal(in Ask a)
    {
        if (a.Contest) return "Not during the contest: the dancers choose the pace now.";
        if (a.Show) return "Hush, the puppets are on. Ask me at the party!";
        if (!a.Party) return "I play at the dance parties. Ask me then!";
        if (a.MusicOff) return "The music is off for now. Ask me when it's back!";
        if (!a.Near) return "Come to my booth, I can't hear you from there.";
        if (!a.Known) return "I don't have that one with me.";
        if (a.Playing) return "One at a time: play me the one you began.";
        if (a.Lent) return "Someone has my headphones on. You're next!";
        if (a.OnOrWaiting) return "That one is on already, or up soon.";
        if (a.MineWaits) return "Your song is still to come. Let the others have a turn!";
        if (a.Wait > 0) return $"Give me a moment: ask again in {(int)Math.Ceiling(a.Wait)} s.";
        if (a.Waiting >= MaxWaiting) return "My list is full. Dance a little, then ask again!";
        if (a.Bot && !a.BotTurn) return "Visitors first.";
        return null;
    }

    /// <summary>
    /// Grades taps (s from the start) sent <paramref name="elapsed"/> s after the audition was given: the Guggenmusik's windows and points
    /// (10 perfect, 6 good, 3 off for a tap on nothing). Taps no hand could have played, or sent before the song was through, are
    /// <see cref="SongVerdict.Implausible"/>; none at all is <see cref="SongVerdict.Left"/>.
    /// </summary>
    public static SongScore Judge(SongAudition song, IReadOnlyList<double> taps, double elapsed)
    {
        int paws = song.Due.Length;
        if (taps.Count == 0) return new(SongVerdict.Left, 0, paws, 0);
        if (elapsed < song.Seconds - 0.5 || elapsed > song.Seconds + Late || taps.Count > paws * 3 + 8) return new(SongVerdict.Implausible, 0, paws, 0);
        for (int i = 0; i < taps.Count; i++)
            if (!double.IsFinite(taps[i]) || taps[i] < 0 || taps[i] > song.Seconds + 1 || i > 0 && taps[i] - taps[i - 1] < FastestTap) return new(SongVerdict.Implausible, 0, paws, 0);
        var taken = new bool[paws];
        int hit = 0, points = 0;
        double least = double.MaxValue, most = double.MinValue;
        foreach (double t in taps)
        {
            int i = Nearest(song, taken, t);
            var g = i < 0 ? GuggenGrade.Miss : GuggenRules.GradeOff(t - song.Due[i], song.Step);
            if (g == GuggenGrade.Miss) { points -= GuggenRules.ExtraCost; continue; }
            taken[i] = true;
            hit++;
            points += g == GuggenGrade.Perfect ? GuggenRules.PerfectPoints : GuggenRules.GoodPoints;
            least = Math.Min(least, t - song.Due[i]);
            most = Math.Max(most, t - song.Due[i]);
        }
        // the same offset to the millisecond on every paw is a program's, not a paw's
        if (hit >= 6 && most - least < 0.0025) return new(SongVerdict.Implausible, hit, paws, 0);
        double share = Math.Clamp((double)points / (paws * GuggenRules.PerfectPoints), 0, 1);
        return new(share >= Pass ? SongVerdict.Yes : SongVerdict.No, hit, paws, share);
    }

    /// <summary>The paw a tap is for: the nearest not taken yet, or -1.</summary>
    public static int Nearest(SongAudition song, IReadOnlyList<bool> taken, double t)
    {
        int best = -1;
        for (int i = 0; i < song.Due.Length; i++)
            if (!taken[i] && (best < 0 || Math.Abs(t - song.Due[i]) < Math.Abs(t - song.Due[best]))) best = i;
        return best;
    }

    /// <summary>What a bot plays: every paw a little off, now and then one missed; good enough more often than not.</summary>
    public static double[] BotTaps(SongAudition song, Random rng) =>
        [.. song.Due.Where(_ => rng.NextDouble() > 0.12).Select(t => t + (rng.NextDouble() * 2 - 1) * 0.11)];

    /// <summary>The DJ's word after an audition; <paramref name="ahead"/> songs play before it.</summary>
    public static string Word(in SongScore s, string title, string name, int ahead) => s.Verdict switch
    {
        SongVerdict.Yes => ahead > 0 ? $"Good ears, {name}! {title} it is, after {ahead} more." : $"Good ears, {name}! {title} is next.",
        SongVerdict.Left => "Off already? Come back when you feel the beat.",
        _ => $"Not quite on the beat yet ({s.Hit} of {s.Paws}). Dance a bit, then try again!",
    };

    /// <summary>A title or a name as it fits a line.</summary>
    public static string Short(string text, int max) => text.Length <= max ? text : text[..(max - 3)].TrimEnd() + "...";
}
