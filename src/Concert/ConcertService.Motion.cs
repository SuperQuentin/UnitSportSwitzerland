using System.Globalization;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Concert;

/// <summary>A tracking job of a CD, for everyone at a desk (#3126): waiting its turn, running, or how its last run ended.</summary>
public enum TrackState : byte { Waiting, Tracking, Stopped, Failed }

/// <summary>
/// A CD's tracking job as this peer knows it: how far (percent and the tracker's words), how many jobs are before it while it waits,
/// why it failed, and whether this player asked for it. "Tracked" and "not tracked" are the CD's own (<see cref="CdInfo.Motion"/>).
/// </summary>
public readonly record struct TrackJob(int CdId, TrackState State, int Percent, string Step, int Ahead, string Why, bool Mine);

/// <summary>
/// <c>/concert track [song] &lt;link...&gt;</c>, <c>off [song]</c> and <c>stop [song]</c>: the tracked performance of a song of the set (without one,
/// the song playing), made from a video or several clips of it by the CD library of the server (<see cref="CdLibrary.TryTrack"/>), taken off again,
/// or its job stopped. Jobs wait in the line of <c>/concert song new</c> (#3000), and what they are at goes to everyone (#3126).
/// </summary>
public partial class ConcertService
{
    /// <summary>Most jobs told at once: the waiting ones, the running one and the last ended.</summary>
    public const int MaxTrackJobs = 32;
    private const int MaxEnded = MaxTrackJobs - MaxNewSongs - 1;
    /// <summary>How long a stopped or failed job is told, s.</summary>
    private const double EndedKept = 600;

    private Action<string>? _say;
    private CdLibrary? _cds;

    /// <summary>Server: the job the library is running for this line.</summary>
    private Waiting? _running;
    private readonly Dictionary<int, (TrackState State, string Why, long By, double At)> _ended = new();
    /// <summary>Server: the board as last sent, and when it was last looked at.</summary>
    private List<(int Cd, TrackState State, int Percent, string Step, int Ahead, string Why, long By)> _board = new();
    private double _boardAt = double.NegativeInfinity;
    /// <summary>This peer's copy.</summary>
    private readonly Dictionary<int, TrackJob> _tracks = new();

    /// <summary>The job of a CD, or null: none waits, runs or ended lately.</summary>
    public TrackJob? TrackOf(int cdId) => _tracks.TryGetValue(cdId, out var job) ? job : null;

    /// <summary>A job's state, percent, step or place in the line changed here.</summary>
    public event Action? TracksChanged;

    /// <summary>The CD a venue's set is on now (stopped or between songs too), or null.</summary>
    private CdInfo? PlayingCd(int stadium)
    {
        double now = ClockSync.ServerNow;
        var set = SetNow(stadium, now);
        return set.Count == 0 ? null : CdLibrary.Instance?.Find(set.Ids[set.Now(now).Index]);
    }

    private const string TrackUsage = "'/concert track [song] <link> [more links]' tracks the lead of a video of the song (several clips make one), "
        + "'/concert track stop [song]' stops it, '/concert track off [song]' takes it off; a song is its number, its title or #cd id.";
    private const string NotYours = "Only the show's operator or an admin changes a song's tracked performance.";

    private string ServeTrack(long sender, int stadium, string text, bool admin)
    {
        if (CdLibrary.Instance is not { } cds) return "There are no CDs here.";
        // a file is only ever this process's own: the offline game's, or the server's console
        bool here = !Online || sender == ChatManager.ConsolePeerId;
        long peer = Online ? sender : 0;
        var words = CdMotion.ReadTrack(text, here ? File.Exists : null);
        var set = SetNow(stadium, ClockSync.ServerNow);
        CdInfo? cd;
        if (words.Song.Length == 0) cd = PlayingCd(stadium);
        else if (SongInSet(set, words.Song) is var at && at >= 0) cd = cds.Find(set.Ids[at]);
        // a job's song may have left the set: it is still stopped by its CD's id
        else cd = words.Verb == TrackVerb.Stop && int.TryParse(words.Song.TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out int id) && JobOf(id) != null
            ? cds.Find(id) : null;

        if (words.Verb == TrackVerb.Stop)
        {
            // "stop" alone, with nothing for the song playing, is the job that runs
            if (words.Song.Length == 0 && (cd == null || JobOf(cd.Id) == null)) cd = _running?.Cd ?? cd;
            if (cd != null && JobOf(cd.Id) is { } job)
            {
                if (job.Peer != peer && !MayMoveSongs(sender, job.Stadium, admin)) return "Only who asked for it, the show's operator or an admin stops a tracking.";
                if (job == _running)
                {
                    cds.StopTracking(cd.Id);
                    return $"\"{cd.Title}\": the tracking stops; the song keeps the performance it had.";
                }
                _newSongs.Remove(job);
                End(cd.Id, TrackState.Stopped, "", job.Peer);
                return $"\"{cd.Title}\": taken out of the line; the song keeps the performance it had.";
            }
        }
        if (cd == null)
            return words.Song.Length > 0 ? $"No song '{words.Song}' in the set ('/concert song list')."
                : $"{StadiumCatalog.All[stadium].Name}: no CD to track a video for ('/concert song add <cd>').";
        if (words.Verb == TrackVerb.Stop) return $"\"{cd.Title}\" is not being tracked.";
        if (words.Verb == TrackVerb.Off)
        {
            if (!MayMoveSongs(sender, stadium, admin)) return NotYours;
            return cds.RemoveMotion(cd.Id) ? $"\"{cd.Title}\": the tracked performance is gone; the game's own moves play." : $"\"{cd.Title}\" has no tracked performance.";
        }
        if (words.Inputs.Length == 0)
        {
            string state = JobOf(cd.Id) is not { } waits ? "" : waits == _running ? $"{cds.TrackStatus} " : "It waits its turn. ";
            return $"\"{cd.Title}\": {(cd.Motion is { } m ? m.Describe() : "no tracked performance")}. {state}{TrackUsage}";
        }
        // what another made is the show's operator's or an admin's to replace or drop, as its songs are
        if (cd.Motion != null && !MayMoveSongs(sender, stadium, admin)) return NotYours;
        if (!cds.CanTrack(peer, cd.Id, words.Inputs, here, out _, out string refusal)) return refusal;
        if (JobOf(cd.Id) != null) return $"\"{cd.Title}\" is being tracked or waits for it already ('/concert track stop' takes it back).";
        if (_newSongs.Count >= MaxNewSongs || _newSongs.Count(w => w.Peer == peer) >= MaxNewSongsEach)
            return "Too many songs are waiting already; try again when one is done.";
        Follow(cds);
        var asked = new Waiting
        {
            Peer = peer, Stadium = stadium, Admin = admin, Cd = cd, Local = here, Since = RealClock.Now,
            Ask = new NewSong("", false, true, words.Inputs),
        };
        _newSongs.Add(asked);
        _ended.Remove(cd.Id);
        _pumpedAt = double.NegativeInfinity;
        PumpNewSongs();
        if (_running == asked) return $"\"{cd.Title}\": tracking its lead from the video, the show goes on meanwhile.";
        if (!_newSongs.Contains(asked)) return $"\"{cd.Title}\" is not tracked.";
        int before = (_running != null ? 1 : 0) + _newSongs.TakeWhile(w => w != asked).Count(w => w.Ask.Track);
        return $"\"{cd.Title}\": it waits its turn to be tracked{(before > 0 ? $" ({before} before it)" : "")}.";
    }

    /// <summary>Server: the job of a CD that waits or runs.</summary>
    private Waiting? JobOf(int cdId) => _running?.Cd?.Id == cdId ? _running : _newSongs.Find(w => w.Ask.Track && w.Cd?.Id == cdId);

    /// <summary>Server: keeps how a job ended, to be told for a while.</summary>
    private void End(int cdId, TrackState state, string why, long by)
    {
        _ended[cdId] = (state, TrackVideo.Clean(why), by, RealClock.Now);
        while (_ended.Count > MaxEnded) _ended.Remove(_ended.MinBy(e => e.Value.At).Key);
    }

    /// <summary>What the tracker says goes to who asked, in the chat.</summary>
    private void FollowTracker(CdLibrary cds)
    {
        if (_cds == cds) return;
        if (_cds != null) Unfollow(_cds);
        (_cds = cds).TrackSaid += TrackSaid;
        cds.TrackEnded += TrackEnded;
    }

    private void Unfollow(CdLibrary cds)
    {
        cds.TrackSaid -= TrackSaid;
        cds.TrackEnded -= TrackEnded;
    }

    private void TrackSaid(long peer, string line, bool loud)
    {
        if (!loud) return;
        if (Chat != null) Chat.Tell(peer, line, ChatKind.Private);
        else _say?.Invoke(line);
    }

    private void TrackEnded(int cdId, bool ok, bool stopped, string why)
    {
        if (_running?.Cd?.Id != cdId) return;
        long by = _running.Peer;
        _running = null;
        // done: the CD's own entry says it is tracked
        if (ok) _ended.Remove(cdId);
        else End(cdId, stopped ? TrackState.Stopped : TrackState.Failed, stopped ? "" : why, by);
    }

    // ---- what everyone sees -------------------------------------------------------------------------

    /// <summary>Server (and offline): the jobs to everyone, at most once a second and only when something changed.</summary>
    private void PublishTracks()
    {
        if (_running == null && _ended.Count == 0 && _newSongs.Count == 0 && _board.Count == 0) return;
        double now = RealClock.Now;
        if (now - _boardAt < 1) return;
        _boardAt = now;
        foreach (int id in _ended.Where(e => now - e.Value.At > EndedKept).Select(e => e.Key).ToList()) _ended.Remove(id);
        var board = new List<(int Cd, TrackState State, int Percent, string Step, int Ahead, string Why, long By)>();
        int ahead = 0;
        if (_running is { Cd: { } run })
        {
            var (percent, step) = _cds?.TrackProgress ?? (0, "");
            board.Add((run.Id, TrackState.Tracking, percent, step, 0, "", _running.Peer));
            ahead++;
        }
        foreach (var w in _newSongs)
        {
            if (!w.Ask.Track) continue;
            if (w.Cd is { } cd) board.Add((cd.Id, TrackState.Waiting, 0, "", ahead, "", w.Peer));
            ahead++;   // a new song still being burnt is before the ones behind it too
        }
        foreach (var (id, e) in _ended)
            if (board.All(b => b.Cd != id)) board.Add((id, e.State, 0, "", 0, e.Why, e.By));
        if (board.SequenceEqual(_board)) return;
        _board = board;
        foreach (int peer in Peers()) SendTracks(peer);
        if (!Online) Tracks(Pack(b => b.Cd), Pack(b => (int)b.State), Pack(b => b.Percent), Pack(b => b.Step), Pack(b => b.Ahead), Pack(b => b.Why), Pack(b => b.By));
    }

    private T[] Pack<T>(Func<(int Cd, TrackState State, int Percent, string Step, int Ahead, string Why, long By), T> of) => _board.Select(of).ToArray();

    private void SendTracks(long peer) =>
        RpcId(peer, MethodName.Tracks, Pack(b => b.Cd), Pack(b => (int)b.State), Pack(b => b.Percent), Pack(b => b.Step), Pack(b => b.Ahead), Pack(b => b.Why), Pack(b => b.By));

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Tracks(int[] cds, int[] states, int[] percents, string[] steps, int[] ahead, string[] why, long[] by)
    {
        // what the wire brought, checked
        if (cds == null || states == null || percents == null || steps == null || ahead == null || why == null || by == null) return;
        int n = cds.Length;
        if (n > MaxTrackJobs || states.Length != n || percents.Length != n || steps.Length != n || ahead.Length != n || why.Length != n || by.Length != n) return;
        _tracks.Clear();
        for (int i = 0; i < n; i++)
        {
            if (states[i] < 0 || states[i] > (int)TrackState.Failed) continue;
            _tracks[cds[i]] = new TrackJob(cds[i], (TrackState)states[i], Math.Clamp(percents[i], 0, 100), TrackVideo.Clean(steps[i]),
                Math.Clamp(ahead[i], 0, MaxTrackJobs), TrackVideo.Clean(why[i]), Online ? by[i] == Me : by[i] == 0);
        }
        TracksChanged?.Invoke();
    }
}
