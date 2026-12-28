using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Net;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Concert;

/// <summary>
/// <c>/concert track &lt;link...&gt;</c> and <c>/concert track off</c>: the tracked performance of the song playing, made from a video or
/// several clips of it by the CD library of the server (<see cref="CdLibrary.TryTrack"/>), or taken off again.
/// </summary>
public partial class ConcertService
{
    private Action<string>? _say;
    private CdLibrary? _cds;

    /// <summary>The CD a venue's set is on now (stopped or between songs too), or null.</summary>
    private CdInfo? PlayingCd(int stadium)
    {
        double now = ClockSync.ServerNow;
        var set = SetNow(stadium, now);
        return set.Count == 0 ? null : CdLibrary.Instance?.Find(set.Ids[set.Now(now).Index]);
    }

    private const string TrackUsage = "'/concert track <link> [more links]' tracks the lead of a video of this song (several clips make one), '/concert track off' takes it off.";

    private string ServeTrack(long sender, int stadium, string text, bool admin)
    {
        if (CdLibrary.Instance is not { } cds) return "There are no CDs here.";
        if (PlayingCd(stadium) is not { } cd) return $"{StadiumCatalog.All[stadium].Name}: no CD to track a video for ('/concert song add <cd>').";
        if (text.Length == 0)
            return $"\"{cd.Title}\": {(cd.Motion is { } m ? m.Describe() : "no tracked performance")}. {(cds.TrackStatus.Length > 0 ? cds.TrackStatus + " " : "")}{TrackUsage}";
        // what another made is the show's operator's or an admin's to replace or drop, as its songs are
        if (cd.Motion != null && !admin && !(_hosted.TryGetValue(stadium, out var h) && h.Seed >= 0 && h.Operator == sender))
            return "Only the show's operator or an admin changes a song's tracked performance.";
        if (text.Equals("off", StringComparison.OrdinalIgnoreCase))
            return cds.RemoveMotion(cd.Id) ? $"\"{cd.Title}\": the tracked performance is gone; the game's own moves play." : $"\"{cd.Title}\" has no tracked performance.";
        // a file is only ever this process's own: the offline game's, or the server's console
        bool here = !Online || sender == ChatManager.ConsolePeerId;
        FollowTracker(cds);
        if (!cds.TryTrack(!Online ? 0 : sender, cd.Id, CdMotion.SplitInputs(text), here, out string refusal)) return refusal;
        _newSongs.RemoveAll(w => w.Cd?.Id == cd.Id);   // a new song still waiting for this: done by hand now
        return $"\"{cd.Title}\": tracking its lead from the video, the show goes on meanwhile.";
    }

    /// <summary>What the tracker says goes to who asked, in the chat.</summary>
    private void FollowTracker(CdLibrary cds)
    {
        if (_cds == cds) return;
        if (_cds != null) _cds.TrackSaid -= TrackSaid;
        (_cds = cds).TrackSaid += TrackSaid;
    }

    private void TrackSaid(long peer, string line, bool loud)
    {
        if (!loud) return;
        if (Chat != null) Chat.Tell(peer, line, ChatKind.Private);
        else _say?.Invoke(line);
    }
}
