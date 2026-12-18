using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace UnitSport.Audio.Cd;

/// <summary>
/// <c>--cdtable &lt;folder&gt;</c> (#2501): reads the CD <c>.json</c> files of a folder (a COPY of a library, never the
/// player's own) and prints, per CD, the grid tempo, the style, the hard-dance verdict and, per section, its kind, the
/// tempo the dancers move at and the mood. Read only; for tuning <see cref="HardDance"/> and <see cref="SongMoodMath"/> on real songs.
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
                var m = SongMoodReader.At(cd, mid + SongMoodReader.Ease);
                float dance = cd.Hard && HardDance.At(cd, mid) ? HardDance.Tempo(cd) : cd.Bpm;
                Console.WriteLine(string.Create(inv, $"[cdtable]   {t,6:F1}s {kind,-6} dance {dance,6:F1} bpm  valence {m.Valence,5:F2} energy {m.Energy,4:F2} {m.Feel}"));
            }
            if (v.Sections != null)
                foreach (var s in v.Sections) Console.WriteLine($"[cdtable]   hard {s}");
        }
        return true;
    }
}
