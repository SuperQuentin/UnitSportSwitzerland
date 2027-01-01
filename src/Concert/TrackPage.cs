using System.Collections.Generic;
using System.Globalization;
using UnitSport.Audio.Cd;

namespace UnitSport.Concert;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, TrackPageTests).

/// <summary>A tracking job of a CD, for everyone at a desk (#3126): waiting its turn, running, or how its last run ended.</summary>
public enum TrackState : byte { Waiting, Tracking, Stopped, Failed }

/// <summary>
/// A CD's tracking job as this peer knows it: how far (percent and the tracker's words), how many jobs are before it while it waits,
/// why it failed, and whether this player asked for it. "Tracked" and "not tracked" are the CD's own (<see cref="CdInfo.Motion"/>).
/// </summary>
public readonly record struct TrackJob(int CdId, TrackState State, int Percent, string Step, int Ahead, string Why, bool Mine);

/// <summary>The one main button of the tracking page.</summary>
public enum TrackKey { Start, Stop, Again }

/// <summary>What the desk's tracking page says and allows, from a CD's job, its tracked performance and the player's list of videos.</summary>
public static class TrackPage
{
    public const string Full = "That does not fit in a server's chat line with the others: remove a video first.";

    public static bool Running(TrackJob? job) => job?.State is TrackState.Waiting or TrackState.Tracking;

    public static TrackKey Main(TrackJob? job, bool tracked) => Running(job) ? TrackKey.Stop : tracked ? TrackKey.Again : TrackKey.Start;

    public static string Label(TrackKey key) => key switch { TrackKey.Stop => "Stop", TrackKey.Again => "Track again", _ => "Start tracking" };

    /// <summary>Whether the list is the one the song was last tracked from.</summary>
    public static bool Same(IReadOnlyList<string> draft, IReadOnlyList<TrackVideo>? server)
    {
        if (draft.Count != (server?.Count ?? 0)) return false;
        for (int i = 0; i < draft.Count; i++)
            if (draft[i] != server![i].Url) return false;
        return true;
    }

    /// <summary>Why the main button cannot be used, or null; the server's rules, read only to grey what it would refuse.</summary>
    public static string? Refusal(TrackJob? job, bool tracked, IReadOnlyList<string> draft, IReadOnlyList<TrackVideo>? server, bool maySongs, int cd, int maxLine)
    {
        if (Running(job)) return job!.Value.Mine || maySongs ? null : "Only who asked for it, the show's operator or an admin stops it.";
        if (tracked && !maySongs) return "Only who runs the show or an admin replaces a tracked performance.";
        if (draft.Count == 0) return "Add a video of the song first.";
        // after a stopped or failed run the same videos may be tried again
        if (tracked && job == null && Same(draft, server)) return "Change the videos to track again.";
        return Command(cd, draft).Length > maxLine ? Full : null;
    }

    /// <summary>The line sent: links in their short form (<see cref="SongLink.Wire"/>), so the whole list fits a server's chat line.</summary>
    public static string Command(int cd, IReadOnlyList<string> draft)
    {
        var line = new System.Text.StringBuilder("/concert track #").Append(cd.ToString(CultureInfo.InvariantCulture));
        foreach (string url in draft) line.Append(' ').Append(SongLink.Wire(url));
        return line.ToString();
    }

    /// <summary>Why a link is not added to the list, or null with <paramref name="url"/> as it is kept.</summary>
    public static string? AddRefusal(string text, int cd, IReadOnlyList<string> draft, int maxLine, out string url)
    {
        url = SongLink.Short(text.Trim());
        if (url.Length == 0) return "Paste a YouTube link first.";
        if (!SongLink.Allowed(url) || url.Length > TrackVideo.MaxUrl || url.AsSpan().IndexOfAny(" \t\r\n") >= 0)
            return "That is not a YouTube link: it starts with https://youtu.be/ or https://www.youtube.com/.";
        foreach (string there in draft)
            if (there == url) return "That video is already in the list.";
        if (draft.Count >= CdLimits.TrackInputs) return $"{CdLimits.TrackInputs} videos at most: remove one first.";
        return Command(cd, draft).Length + 1 + SongLink.Wire(url).Length > maxLine ? Full : null;
    }

    public static string Title(TrackJob? job, bool tracked) => job switch
    {
        { State: TrackState.Waiting } => "Waiting its turn",
        { State: TrackState.Tracking } j => "Tracking, " + j.Percent.ToString(CultureInfo.InvariantCulture) + "%",
        { State: TrackState.Stopped } => "Stopped",
        { State: TrackState.Failed } => "Failed",
        _ => tracked ? "Tracked" : "Not tracked",
    };

    public static string Line(TrackJob? job, bool tracked, IReadOnlyList<TrackVideo>? server)
    {
        string kept = tracked ? "The song keeps the performance it had." : "The singer uses the game's own moves.";
        switch (job)
        {
            case { State: TrackState.Waiting } w:
                return w.Ahead == 0 ? "It is next." : w.Ahead == 1 ? "1 song before it." : $"{w.Ahead} songs before it.";
            case { State: TrackState.Tracking } t:
                return t.Step.Length > 0 ? t.Step : "The server is reading the videos.";
            case { State: TrackState.Stopped }:
                return kept;
            case { State: TrackState.Failed } f:
                return f.Why.Length > 0 ? $"{f.Why.TrimEnd('.')}. {kept}" : kept;
        }
        if (!tracked) return kept;
        if (server == null) return "The singer can copy the real video.";
        int used = 0;
        foreach (var v in server)
            if (v.Used) used++;
        return server.Count == 1 ? "From 1 video." : $"From {used} of {server.Count} videos.";
    }

    /// <summary>What a song's row in the set says while its job waits or runs.</summary>
    public static string Row(TrackJob? job) => job switch
    {
        { State: TrackState.Waiting } => "waiting",
        { State: TrackState.Tracking } j => j.Percent.ToString(CultureInfo.InvariantCulture) + "%",
        _ => "",
    };
}
