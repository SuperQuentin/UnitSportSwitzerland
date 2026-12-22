using System;
using System.IO;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// <c>&lt;id&gt;.lyr.json</c> beside a CD: its transcript, so a rescore (new anchors, thresholds) never
/// transcribes again. Deleted with the CD. Pure.
/// </summary>
public static class LyricCache
{
    public static string PathFor(string audio, string? folder = null) =>
        Path.Combine(folder ?? Path.GetDirectoryName(audio) ?? "", Path.GetFileNameWithoutExtension(audio) + ".lyr.json");

    /// <summary>The cached transcript of this model and version, else null. A forced language must match too.</summary>
    public static LyricTranscript? Load(string path, string model, string language = "auto")
    {
        try
        {
            if (!File.Exists(path) || LyricTranscript.FromJson(File.ReadAllText(path)) is not { } t || t.Model != model) return null;
            return language == "auto" || t.Language == language ? t : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Save(string path, LyricTranscript transcript)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string part = path + ".part";
        File.WriteAllText(part, transcript.ToJson());
        File.Move(part, path, overwrite: true);
    }
}
