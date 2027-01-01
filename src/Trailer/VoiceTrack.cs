using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace UnitSport.Trailer;

/// <summary>A recorded line (#3123): its clip, its length, and where in it there is speech (the gaps are pauses), s.</summary>
public sealed record VoiceClip(string Path, double Seconds, IReadOnlyList<(float From, float To)> Speech);

/// <summary>
/// A film's recorded voice (#3123): the <c>manifest.json</c> <c>tools/trailer-voice.py</c> writes beside its clips,
/// given to the director with <c>--trailer-voice DIR</c>. A clip is found by its line's exact text, so a reworded
/// line has none until it is recorded again.
/// </summary>
public sealed class VoiceTrack
{
    private sealed record Line(string Text, string File, double Seconds, float[][] Speech);
    private sealed record Manifest(List<Line> Lines);

    private readonly Dictionary<string, VoiceClip> _clips;

    private VoiceTrack(string dir, Dictionary<string, VoiceClip> clips) => (Dir, _clips) = (dir, clips);

    public string Dir { get; }

    public static VoiceTrack Load(string dir)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(System.IO.File.ReadAllText(Path.Combine(dir, "manifest.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var clips = new Dictionary<string, VoiceClip>();
        foreach (var l in manifest.Lines)
        {
            string clip = Path.Combine(dir, l.File);
            if (System.IO.File.Exists(clip))
                clips[l.Text] = new(clip, l.Seconds, l.Speech.Select(s => (s[0], s[1])).ToList());
        }
        return new(dir, clips);
    }

    public VoiceClip? Find(string text) => _clips.GetValueOrDefault(text);
}
