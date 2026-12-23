using System;
using System.Globalization;
using System.IO;
using System.Linq;
using UnitSport.Audio.Cd.Lyrics;

namespace UnitSport.Audio.Cd;

/// <summary>
/// <c>--cdtable &lt;folder&gt;</c> (#2501): reads the CD <c>.json</c> files of a folder (a COPY of a library, never the
/// player's own) and prints, per CD, the grid tempo, the style, the hard-dance verdict and, per section, its kind, the
/// tempo the dancers move at, the music's mood and the feel with its words (#2552), then how often each feel switches. Read only; for tuning <see cref="HardDance"/> and <see cref="SongMoodMath"/> on real songs.
/// </summary>
public static class CdTable
{
    public static bool Run(string dir)
    {
        var inv = CultureInfo.InvariantCulture;
        foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            if (Path.GetFileName(f) == "library.json" || CdInfo.FromJson(File.ReadAllText(f)) is not { } cd || cd.Bpm <= 0) continue;
            var v = HardDance.Measure(cd);
            Console.WriteLine(string.Create(inv, $"[cdtable] CD {cd.Id} \"{cd.Title}\" {cd.Duration:F0}s grid {cd.Bpm:F1} bpm {cd.Style} hard={v.Hard} tempo={v.Tempo:F1} drops={v.Drops} vocal={cd.Analysis?.VocalSource}"));
            if (cd.Analysis is not { } a) continue;
            // the grid's octave: the kicks walked at half, the grid and double its tempo (the real one has a kick on every beat)
            foreach (float k in new[] { 0.5f, 1f, 2f })
            {
                var w = HardDance.Walk(cd, cd.Bpm * k);
                Console.WriteLine(string.Create(inv, $"[cdtable]   walk at {cd.Bpm * k,6:F1} bpm: kick on {w.FourFloor:F2} of beats, crest {w.Crest:F2}, grit {w.Grit:F2}/{w.GritLevel:F2}, {w.Beats} beats"));
            }
            for (int i = 0; i < Math.Max(1, a.SectionStarts.Length); i++)
            {
                double t = i < a.SectionStarts.Length ? a.SectionStarts[i] : 0.0, mid = t + 3.0;
                var kind = CdAnalysisRuntime.SectionAt(cd, mid, out _);
                var m = SongMoodReader.MusicAt(cd, mid + SongMoodReader.Ease);
                var said = SongMoodReader.At(cd, mid + SongMoodReader.Ease).Feel;
                float dance = cd.Hard && HardDance.At(cd, mid) ? HardDance.Tempo(cd) : cd.Bpm;
                Console.WriteLine(string.Create(inv, $"[cdtable]   {t,6:F1}s {kind,-6} dance {dance,6:F1} bpm  valence {m.Valence,5:F2} energy {m.Energy,4:F2} {m.Feel,-11} with words {said}, section {SongMoodReader.SectionFeel(cd, mid)}"));
            }
            var (music, short1) = Switches(cd, t => SongMoodReader.MusicAt(cd, t).Feel);
            var (words, short2) = Switches(cd, t => SongMoodReader.At(cd, t).Feel);
            Console.WriteLine(string.Create(inv, $"[cdtable]   {cd.Lyrics?.Events.Length ?? 0} lyric event(s); feel switches a minute: music {music:F1}, with words {words:F1}; shortest feel held: music {short1:F1} s, with words {short2:F1} s"));
            if (v.Sections != null)
                foreach (var s in v.Sections) Console.WriteLine($"[cdtable]   hard {s}");
        }
        return true;
    }

    /// <summary>Feel switches a minute over the song, and the shortest time a feel is held between two (the song's length with none).</summary>
    private static (double PerMinute, double Shortest) Switches(CdInfo cd, Func<double, SongFeel> feel)
    {
        const double step = 0.05;
        var last = feel(0);
        int n = 0;
        double since = 0, shortest = cd.Duration;
        for (int i = 1; i * step < cd.Duration; i++)
        {
            var now = feel(i * step);
            if (now == last) continue;
            // from the second switch on: the stretch the song starts on has no beginning
            if (n++ > 0) shortest = Math.Min(shortest, i * step - since);
            since = i * step;
            last = now;
        }
        return (n * 60.0 / Math.Max(cd.Duration, 1f), shortest);
    }
}
