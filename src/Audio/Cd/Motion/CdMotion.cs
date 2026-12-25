using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace UnitSport.Audio.Cd.Motion;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, CdMotionTests).

/// <summary>
/// What a CD's list entry says of its tracked performance (<see cref="MotionTrack"/>), so a client knows there is one, and what is in
/// it, before it has the file: the file's SHA-256 (what a fetched copy is checked against), its size, the share of the song each part
/// was seen and the camera positions the video was cut from.
/// </summary>
public sealed record CdMotion(string Hash, int Bytes, float Dance, float Lips, float Stage, int Cameras, float Duration)
{
    /// <summary>The largest file kept, sent or taken: 15 minutes at 50 Hz is 5.3 MB before it is compressed.</summary>
    public const int MaxBytes = 6 * 1024 * 1024;

    /// <summary>A file's entry, or null when it is not a track (or too big).</summary>
    public static CdMotion? Of(byte[] file)
    {
        if (file.Length > MaxBytes || MotionTrack.Read(file) is not { } t) return null;
        return new CdMotion(HashOf(file), file.Length, t.DanceShare, t.LipShare, t.StageShare, t.Cameras, t.Duration);
    }

    public static string HashOf(byte[] file) => Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();

    /// <summary>The track in a file's bytes when they are the ones this entry is of; null otherwise. Any thread.</summary>
    public MotionTrack? Open(byte[] file) => file.Length <= MaxBytes && HashOf(file) == Hash ? MotionTrack.Read(file) : null;

    /// <summary>Whether an entry off the wire is one: a hash and sane numbers.</summary>
    public bool Valid => Hash is { Length: 64 } && IsHex(Hash) && Bytes is > 0 and <= MaxBytes
        && float.IsFinite(Dance) && float.IsFinite(Lips) && float.IsFinite(Stage) && float.IsFinite(Duration);

    private static bool IsHex(string s)
    {
        foreach (char c in s) if (!char.IsAsciiHexDigit(c)) return false;
        return true;
    }

    /// <summary>"dance 82 %, lips 64 %, stage 70 % of 3:12, 5 camera(s)".</summary>
    public string Describe() => string.Create(CultureInfo.InvariantCulture,
        $"dance {Dance * 100:F0} %, lips {Lips * 100:F0} %, stage {Stage * 100:F0} % of {(int)Duration / 60}:{(int)Duration % 60:D2}, {Cameras} camera(s)");

    /// <summary>A progress line of <c>tools/video-track.py</c>: <c>[track] 37% finding the singer</c>.</summary>
    public static bool TryProgress(string line, out int percent, out string text)
    {
        percent = 0;
        text = "";
        const string tag = "[track] ";
        line = line.Trim();
        if (!line.StartsWith(tag, StringComparison.Ordinal)) return false;
        int end = line.IndexOf('%');
        if (end < 0 || !int.TryParse(line.AsSpan(tag.Length, end - tag.Length), NumberStyles.None, CultureInfo.InvariantCulture, out percent) || percent > 100) return false;
        var sb = new StringBuilder();
        foreach (char c in line.AsSpan(end + 1)) if (!char.IsControl(c) && sb.Length < 120) sb.Append(c);
        text = sb.ToString().Trim();
        return true;
    }

    /// <summary>What was typed after <c>/concert track</c>, split at the spaces; a path with spaces goes in double quotes.</summary>
    public static string[] SplitInputs(string text)
    {
        var parts = new List<string>();
        var word = new StringBuilder();
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (word.Length > 0) parts.Add(word.ToString());
                word.Clear();
            }
            else word.Append(c);
        }
        if (word.Length > 0) parts.Add(word.ToString());
        return parts.ToArray();
    }
}
