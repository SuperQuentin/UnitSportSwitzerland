using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Audio.Cd;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, NewSongTests).

/// <summary>
/// A song asked for at the concert desk or with <c>/concert song new &lt;link&gt; [set] [track [video links]]</c> (#3000): where it comes
/// from, whether it joins the set once burnt, and whether its performance is tracked, from which videos (none: its own).
/// </summary>
public sealed record NewSong(string Source, bool ToSet, bool Track, string[] Videos)
{
    /// <summary>In place of a link: the audio file this player uploads next (<see cref="CdUpload"/>).</summary>
    public const string Upload = "upload";
    public const string Usage = "'/concert song new <YouTube link> [set] [track [video links]]': burns it into the server's library, puts it in the set, tracks its performance.";

    public bool IsUpload => Source == Upload;

    /// <summary>
    /// Free memory needed to track while a new CD's singer is still being separated, bytes: each takes gigabytes, and a 16 GB server with
    /// about 10 GB available has run both at once.
    /// </summary>
    public const long TrackBesideSeparation = 8L << 30;

    /// <summary>Whether a waiting video is tracked now; <paramref name="free"/> null: unknown.</summary>
    public static bool TrackNow(bool tracking, bool analysing, long? free) => !tracking && (!analysing || free >= TrackBesideSeparation);

    /// <summary>What who asked is told when it is not: a line of the tracker's (<see cref="BurnProgress"/>).</summary>
    public static string TrackWaits(bool tracking) => tracking
        ? "Tracking waits: another video is being tracked first."
        : "Tracking waits: a CD's singer is being separated, and there is not the memory for both.";

    /// <summary>Linux's <c>MemAvailable</c> of <c>/proc/meminfo</c>, bytes; null when it is not there.</summary>
    public static long? MemAvailable(IEnumerable<string> meminfo)
    {
        foreach (string line in meminfo)
            if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                return long.TryParse(line.AsSpan(13).Trim().TrimEnd("kB").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long kb) ? kb * 1024 : null;
        return null;
    }

    /// <summary>What the tracker is given.</summary>
    public string[] Inputs => Videos.Length > 0 ? Videos : new[] { Source };

    /// <summary>
    /// Reads what follows <c>new</c>. <paramref name="isFile"/> says whether a word is a file this asker may use (the offline game's or the
    /// console's own); null: links only.
    /// </summary>
    public static bool TryParse(string text, Func<string, bool>? isFile, out NewSong song, out string error)
    {
        song = new NewSong("", false, false, Array.Empty<string>());
        var words = CdMotion.SplitInputs(text);
        if (words.Length == 0) { error = Usage; return false; }
        bool set = false, track = false;
        var videos = new List<string>();
        foreach (string w in words.Skip(1))
        {
            if (!track && w.Equals("set", StringComparison.OrdinalIgnoreCase)) set = true;
            else if (!track && w.Equals("track", StringComparison.OrdinalIgnoreCase)) track = true;
            else if (track) videos.Add(SongLink.Expand(w));
            else { error = $"'{w}' is not understood. {Usage}"; return false; }
        }
        string source = words[0].Equals(Upload, StringComparison.OrdinalIgnoreCase) ? Upload : SongLink.Expand(words[0]);
        song = new NewSong(source, set, track, videos.ToArray());
        error = song.Fault(isFile) ?? "";
        return error.Length == 0;
    }

    /// <summary>Why it cannot be asked for, or null: said by the desk before it sends anything, and by the server again.</summary>
    public string? Fault(Func<string, bool>? isFile)
    {
        bool file = isFile?.Invoke(Source) == true;
        if (!IsUpload && !file && !SongLink.Allowed(Source))
            return isFile == null ? "Only YouTube links can be burnt." : $"'{Source}' is neither a YouTube link nor a file here.";
        if (!Track) return null;
        if (Videos.Length == 0 && (IsUpload || (file && CdUploadRules.AudioFile(Source))))
            return "An audio file has no picture to track: give a video link of the song too.";
        if (Videos.Length > CdLimits.TrackInputs) return $"At most {CdLimits.TrackInputs} videos to track.";
        return Videos.FirstOrDefault(v => !SongLink.Allowed(v) && isFile?.Invoke(v) != true) is { } bad ? $"'{bad}' is not a YouTube link." : null;
    }

    /// <summary>The words after <c>/concert song new</c> that ask for this.</summary>
    public string Words()
    {
        static string Quoted(string s) => s.Contains(' ') ? $"\"{s}\"" : s;
        string text = Quoted(Source);
        if (ToSet) text += " set";
        if (Track) text += " track" + string.Concat(Videos.Select(v => " " + Quoted(v)));
        return text;
    }
}

/// <summary>Limits both sides of a CD request know.</summary>
public static class CdLimits
{
    /// <summary>Most videos one track is made from.</summary>
    public const int TrackInputs = 12;
}

/// <summary>What a status line of the burner, the upload or the tracker means for a progress bar (the radio's and the desk's).</summary>
public static class BurnProgress
{
    public enum Kind { Working, Done, Failed, Tracking, Tracked }

    /// <summary>The line's kind and how far along its bar is, 0..1 (a failure: 0).</summary>
    public static (Kind Kind, float Share) Of(string line) =>
        line.StartsWith("Uploading", StringComparison.Ordinal) ? (Kind.Working, 0.05f + 0.3f * Percent(line))
        : line.StartsWith("Scanning", StringComparison.Ordinal) ? (Kind.Working, 0.4f)
        : line.StartsWith("Downloading", StringComparison.Ordinal) ? (Kind.Working, 0.2f)
        : line.StartsWith("Analysing", StringComparison.Ordinal) ? (Kind.Working, 0.6f)
        : line.StartsWith("Encoding", StringComparison.Ordinal) ? (Kind.Working, 0.85f)
        : line.StartsWith("Burnt", StringComparison.Ordinal) ? (Kind.Done, 1f)
        : line.StartsWith("Tracking stopped", StringComparison.Ordinal) || line.StartsWith("Tracking failed", StringComparison.Ordinal) ? (Kind.Failed, 0f)
        : line.StartsWith("Tracking", StringComparison.Ordinal) ? (Kind.Tracking, Percent(line))
        : line.StartsWith("Tracked", StringComparison.Ordinal) ? (Kind.Tracked, 1f)
        : (Kind.Failed, 0f);

    /// <summary>"Uploading… 45 %" as 0.45; 0 without a percentage.</summary>
    private static float Percent(string line)
    {
        int pct = line.IndexOf('%');
        if (pct < 0) return 0f;
        int start = line.LastIndexOf(' ', Math.Max(0, pct - 2)) + 1;
        return int.TryParse(line.AsSpan(start, pct - start).Trim(), out int n) ? Math.Clamp(n / 100f, 0f, 1f) : 0f;
    }
}
