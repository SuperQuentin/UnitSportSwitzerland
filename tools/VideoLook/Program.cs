using System.Runtime.InteropServices;
using System.Text.Json;
using UnitSport.Audio.Cd;

// Mono 16-bit PCM at 22050 Hz on stdin -> JSON on stdout: tempo, drops, builds and sections of a recording.
//
// BeatAnalyzer expects one song. A concert is many, so a long recording is read in overlapping windows, each
// on its own tempo; a window only answers for its middle, where it has heard what comes before and after.

const int Rate = 22050;
const double WindowS = 240, Margin = 40, Step = WindowS - 2 * Margin;

using var raw = new MemoryStream();
using (var stdin = Console.OpenStandardInput()) stdin.CopyTo(raw);
var pcm = MemoryMarshal.Cast<byte, short>(raw.GetBuffer().AsSpan(0, (int)raw.Length & ~1));
var mono = new float[pcm.Length];
for (int i = 0; i < mono.Length; i++) mono[i] = pcm[i] / 32768f;
double duration = mono.Length / (double)Rate;

var starts = new List<double> { 0 };
while (starts[^1] + WindowS < duration) starts.Add(starts[^1] + Step);

var parts = new Part[starts.Count];
Parallel.For(0, parts.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, w =>
{
    double t0 = starts[w];
    double from = w == 0 ? 0 : t0 + Margin, to = w == parts.Length - 1 ? duration : t0 + WindowS - Margin;
    int s0 = (int)(t0 * Rate), s1 = Math.Min(mono.Length, (int)((t0 + WindowS) * Rate));
    var (bpm, offset, style, _, a) = BeatAnalyzer.AnalyseFull(mono[s0..s1], Rate);
    var drops = new List<double[]>();
    var sections = new List<Section>();
    if (a != null)
    {
        for (int i = 0; i < a.Drops.Length; i++)
            if (t0 + a.Drops[i] >= from && t0 + a.Drops[i] < to) drops.Add([Round(t0 + a.BuildStarts[i]), Round(t0 + a.Drops[i])]);
        for (int i = 0; i < a.SectionStarts.Length; i++)
        {
            double b = t0 + a.SectionStarts[i], e = i + 1 < a.SectionStarts.Length ? t0 + a.SectionStarts[i + 1] : t0 + WindowS;
            b = Math.Max(b, from);
            e = Math.Min(e, to);
            if (e - b > 0.5) sections.Add(new Section(Round(b), Round(e), ((SectionKind)a.SectionKinds[i]).ToString()));
        }
    }
    parts[w] = new Part(Round(from), Round(to), Math.Round(bpm, 1), Round(t0 + offset), style.ToString(), drops, sections);
});

Console.WriteLine(JsonSerializer.Serialize(new { duration = Round(duration), windows = parts },
    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

static double Round(double t) => Math.Round(t, 3);

internal sealed record Section(double Start, double End, string Kind);

/// <summary>What one window answers for; a drop is [build start, drop].</summary>
internal sealed record Part(double From, double To, double Bpm, double Beat0, string Style, List<double[]> Drops, List<Section> Sections);
