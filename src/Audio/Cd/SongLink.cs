using System;
using System.Collections.Generic;
using System.Linq;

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
        return IsId(id) ? Page + id : url;
    }

    private const string Page = "https://youtu.be/";

    /// <summary>How a video is named where a line is bounded (#3126): 12 of them fit one chat line.</summary>
    public const string ShortForm = "yt:";

    /// <summary>A typed <c>yt:&lt;id&gt;</c> as its link; any other word as it is, so a wrong id is refused as not a link.</summary>
    public static string Expand(string word) =>
        word.StartsWith(ShortForm, StringComparison.Ordinal) && IsId(word[ShortForm.Length..]) ? Page + word[ShortForm.Length..] : word;

    /// <summary>A <c>youtu.be</c> link as <c>yt:&lt;id&gt;</c>, to be sent; any other as it is.</summary>
    public static string Wire(string url) =>
        url.StartsWith(Page, StringComparison.Ordinal) && IsId(url[Page.Length..]) ? ShortForm + url[Page.Length..] : url;

    private static bool IsId(string id)
    {
        if (id.Length != 11) return false;
        foreach (char c in id) if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) return false;
        return true;
    }
}

/// <summary>
/// One video a CD's tracked performance was made from (#3126): its link, its title when the downloader gave one, and whether anything of it was
/// used, else why not in a player's words. Stored with the CD and sent to players, so it is checked wherever it is read (<see cref="Sane"/>).
/// </summary>
public sealed record TrackVideo(string Url, string Title, bool Used, string Why)
{
    public const int MaxUrl = 300, MaxText = 120;

    /// <summary>A title or a reason as kept: one line, no control characters, bounded.</summary>
    public static string Clean(string? text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in text ?? "")
            if (!char.IsControl(c) && sb.Length < MaxText) sb.Append(c);
        if (sb.Length > 0 && char.IsHighSurrogate(sb[^1])) sb.Length--;
        return sb.ToString().Trim();
    }

    /// <summary>What of a list off the disk or the wire is kept: YouTube links only, <see cref="CdLimits.TrackInputs"/> at most; null when nothing is.</summary>
    public static TrackVideo[]? Sane(IEnumerable<TrackVideo?>? videos)
    {
        if (videos == null) return null;
        var kept = new List<TrackVideo>();
        foreach (var v in videos)
        {
            if (kept.Count == CdLimits.TrackInputs) break;
            if (v?.Url is { Length: <= MaxUrl } url && SongLink.Allowed(url))
                kept.Add(new TrackVideo(url, Clean(v.Title), v.Used, Clean(v.Why)));
        }
        return kept.Count == 0 ? null : kept.ToArray();
    }

    /// <summary>The list as plain arrays, one entry a video, for the CD's list entry on the wire.</summary>
    public static (string[] Url, string[] Title, byte[] Used, string[] Why) Pack(IReadOnlyList<TrackVideo> videos) =>
        (videos.Select(v => v.Url).ToArray(), videos.Select(v => v.Title).ToArray(), videos.Select(v => v.Used ? (byte)1 : (byte)0).ToArray(), videos.Select(v => v.Why).ToArray());

    /// <summary>The other way, checked: arrays of unequal length are no list.</summary>
    public static TrackVideo[]? Unpack(string[] url, string[] title, byte[] used, string[] why) =>
        url.Length != title.Length || url.Length != used.Length || url.Length != why.Length ? null
            : Sane(url.Select((u, i) => new TrackVideo(u, title[i], used[i] != 0, why[i])));
}
