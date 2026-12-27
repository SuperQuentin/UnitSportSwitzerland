using System;

namespace UnitSport.Audio.Cd;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, NewSongTests).

/// <summary>The links a CD is burnt from and a performance tracked from: YouTube's, and nothing else (a link is user input).</summary>
public static class SongLink
{
    public const int MaxLength = 512;

    /// <summary>Only video links, from the site yt-dlp is meant for here.</summary>
    public static bool Allowed(string url) => url.Length <= MaxLength && Parse(url) != null;

    private static Uri? Parse(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != "https" && uri.Scheme != "http") return null;
        return uri.Host.ToLowerInvariant() is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtu.be" ? uri : null;
    }

    /// <summary>
    /// The shortest link to the same video (<c>https://youtu.be/&lt;id&gt;</c>), so several fit a chat line and a playlist or a start time
    /// pasted with it is left behind; the text as it is when no video id is found in it.
    /// </summary>
    public static string Short(string url)
    {
        url = url.Trim();
        if (Parse(url) is not { } uri) return url;
        string id = "";
        string[] path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)) id = path.Length > 0 ? path[0] : "";
        else if (path is ["shorts" or "live" or "embed" or "v", var named, ..]) id = named;
        else
            foreach (string part in uri.Query.TrimStart('?').Split('&'))
                if (part.StartsWith("v=", StringComparison.Ordinal)) id = part[2..];
        return IsId(id) ? "https://youtu.be/" + id : url;
    }

    private static bool IsId(string id)
    {
        if (id.Length != 11) return false;
        foreach (char c in id) if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) return false;
        return true;
    }
}
