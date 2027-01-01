using System.Linq;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Concert;

/// <summary>
/// <c>/concert song new</c> (#3000, the desk's "New song"): a song nobody has burnt yet goes into the server's library, then into the set and
/// to the video tracker when asked. What is asked for waits here, on the server, and one burn and one video run at a time. A <c>/concert track</c>
/// of a song already there (#3126) waits in the same line.
/// The library burns (<see cref="CdLibrary.TryBurn"/>) and tracks (<see cref="CdLibrary.TryTrack"/>); this only keeps the order.
/// </summary>
public partial class ConcertService
{
    /// <summary>Most songs waiting: of everyone, and of one player.</summary>
    public const int MaxNewSongs = 12, MaxNewSongsEach = 6;
    /// <summary>How long an announced upload may take to come and be scanned, s.</summary>
    private const double UploadWait = 600;

    private sealed class Waiting
    {
        public required long Peer;
        public required int Stadium;
        public required bool Admin;
        public required NewSong Ask;
        public double Since;
        public bool Burning, SaidWaiting;
        public CdInfo? Cd;
        /// <summary>Its videos may be files of this machine (the offline game's, the server console's).</summary>
        public bool Local;
    }

    private readonly List<Waiting> _newSongs = new();
    private CdLibrary? _burns;
    private double _pumpedAt;

    /// <summary>Songs asked for and not finished (checks).</summary>
    public int NewSongsWaiting => _newSongs.Count;

    /// <summary>Whether <paramref name="sender"/> changes a venue's songs: the operator of a hosted set, or an admin.</summary>
    private bool MayMoveSongs(long sender, int stadium, bool admin) =>
        admin || (_hosted.TryGetValue(stadium, out var h) && h.Seed >= 0 && h.Operator == sender);

    private string ServeNewSong(long sender, int stadium, string text, bool admin)
    {
        if (CdLibrary.Instance is not { } cds) return "There are no CDs here.";
        bool here = !Online || sender == ChatManager.ConsolePeerId;
        if (!NewSong.TryParse(text, here ? File.Exists : null, out var ask, out string error)) return error;
        if (here && ask.IsUpload) return "Give the file itself here: '/concert song new \"C:/music/song.mp3\"'.";
        long peer = Online ? sender : 0;
        if (peer != 0 && cds.MayBurn is { } may && !may(peer)) return "You may not burn CDs on this server.";
        if (ask.ToSet && !MayMoveSongs(sender, stadium, admin))
            return "Only the show's operator or an admin adds to the set ('/concert host' takes a show); without 'set' it goes to the server's library only.";
        if (_newSongs.Count >= MaxNewSongs || _newSongs.Count(w => w.Peer == peer) >= MaxNewSongsEach)
            return "Too many songs are waiting already; try again when one is done.";
        string untracked = "";
        if (ask.Track && CdLibrary.TrackerMissing() is { } missing)
        {
            ask = ask with { Track = false };
            untracked = $" It will not be tracked: {missing}";
        }
        Follow(cds);
        int before = _newSongs.Count(w => w.Cd == null);
        _newSongs.Add(new Waiting { Peer = peer, Stadium = stadium, Admin = admin, Ask = ask, Since = RealClock.Now, Local = here });
        _pumpedAt = double.NegativeInfinity;
        string then = (ask.ToSet, ask.Track) switch
        {
            (true, true) => ", then into the set, then its performance is tracked",
            (true, false) => ", then into the set",
            (false, true) => ", then its performance is tracked",
            _ => "",
        };
        string wait = ask.IsUpload || before == 0 ? "" : $" ({before} before it)";
        return $"New song: into the server's library{then}{wait}.{untracked}";
    }

    /// <summary>Server (and offline): hears the library's burns and its tracker.</summary>
    private void Follow(CdLibrary cds)
    {
        if (_burns != cds)
        {
            if (_burns != null) _burns.Burnt -= NewSongBurnt;
            (_burns = cds).Burnt += NewSongBurnt;
        }
        FollowTracker(cds);
    }

    /// <summary>Server (and offline), twice a second while songs wait: the next burn and the next video, each when the library is free.</summary>
    private void PumpNewSongs()
    {
        if (_newSongs.Count == 0 || RealClock.Now - _pumpedAt < 0.5) return;
        _pumpedAt = RealClock.Now;
        if (_burns is not { } cds || !IsInstanceValid(cds) || cds != CdLibrary.Instance) { _newSongs.Clear(); _running = null; return; }
        _newSongs.RemoveAll(w => w.Ask.IsUpload && w.Cd == null && RealClock.Now - w.Since > UploadWait);

        if (_newSongs.All(w => !w.Burning) && _newSongs.Find(w => w.Cd == null && !w.Ask.IsUpload && cds.CanBurn(w.Peer)) is { } next)
        {
            if (cds.TryBurn(next.Peer, next.Ask.Source, next.Peer == 0, out string refusal)) next.Burning = true;
            else { _newSongs.Remove(next); TellNew(next, refusal); }
        }
        // the singer's separation of a new CD takes gigabytes: beside it the tracker starts only when there is memory for both
        if (_newSongs.Find(w => w.Cd != null) is { } seen
            && NewSong.TrackNow(cds.Tracking, cds.Analysing, cds.Analysing ? FreeMemory() : null))
        {
            _newSongs.Remove(seen);
            int id = seen.Cd!.Id;
            // waiting took minutes: the show may be another's by now
            string refusal = cds.Find(id)?.Motion != null && !MayMoveSongs(seen.Peer == 0 ? 1 : seen.Peer, seen.Stadium, seen.Admin) ? NotYours : "";
            if (refusal.Length == 0 && cds.TryTrack(seen.Peer, id, seen.Ask.Inputs, seen.Local, out refusal))
            {
                _running = seen;
                _ended.Remove(id);
            }
            else
            {
                End(id, TrackState.Failed, refusal, seen.Peer);
                TellNew(seen, $"\"{seen.Cd.Title}\" is not tracked: {refusal}");
            }
        }
        // who waits is told once, on the desk's bar
        foreach (var w in _newSongs)
            if (w.Cd != null && !w.SaidWaiting)
            {
                w.SaidWaiting = true;
                cds.Report(w.Peer, NewSong.TrackWaits(cds.Tracking));
            }
    }

    /// <summary>
    /// The memory this machine could still give a program now, bytes; null: unknown. Godot's "free" is that on Windows; on Linux it leaves
    /// out the file cache, and the kernel's MemAvailable is read instead.
    /// </summary>
    private static long? FreeMemory()
    {
        if (!OperatingSystem.IsLinux()) return OS.GetMemoryInfo()["free"].AsInt64() is > 0 and var free ? free : null;
        try { return NewSong.MemAvailable(File.ReadLines("/proc/meminfo")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A burn of the library ended: the song it was of, if it was one asked for here, goes on to the set and the tracker.</summary>
    private void NewSongBurnt(CdLibrary.BurnEnd end)
    {
        bool Its(Waiting n) => n.Cd == null && n.Peer == end.Peer && (end.Upload ? n.Ask.IsUpload : n.Burning && n.Ask.Source == end.Source);
        // uploads come in the order they were announced; one the server would not take is the last announced
        var w = end.Refused ? _newSongs.FindLast(Its) : _newSongs.Find(Its);
        if (w == null) return;
        w.Burning = false;
        // the burner has said why on the status line; the chat says which
        if (end.Cd is not { } cd) { _newSongs.Remove(w); TellNew(w, $"The new song could not be burnt{(end.Upload ? "" : $" ({end.Source})")}.", status: false); return; }
        string said = $"\"{cd.Title}\" is in the server's library";
        if (w.Ask.ToSet) said += JoinSet(w, cd);
        if (w.Ask.Track)
        {
            w.Cd = cd;
            said += "; its performance is tracked as soon as the server has room for it, in a few minutes of work";
            _pumpedAt = RealClock.Now;   // the tracker's lines come after the burner's "Burnt"
        }
        else _newSongs.Remove(w);
        TellNew(w, said + ".", status: false);
    }

    /// <summary>Puts a CD just burnt at the end of the venue's set; what came of it, as the end of a sentence.</summary>
    private string JoinSet(Waiting w, CdInfo cd)
    {
        if (ConcertDirector.EventFor(StadiumCatalog.All[w.Stadium], w.Stadium) == null) return ", but concerts are off";
        // minutes may have passed: the show may be another's by now
        if (!MayMoveSongs(w.Peer == 0 ? 1 : w.Peer, w.Stadium, w.Admin)) return ", but the show is no longer yours to add to";
        if (!Playable(cd)) return ", but it is too short for a set or has no beat";
        double now = ClockSync.ServerNow;
        var set = SetNow(w.Stadium, now);
        if (Array.IndexOf(set.Ids, cd.Id) >= 0) return " and in tonight's set";
        if (set.Count >= MaxSetSongs) return $", but the set is full ({MaxSetSongs} songs)";
        SetSongs(w.Stadium, set.Add(cd.Id, cd.Duration, now));
        return $" and in the set as {set.Count + 1}/{set.Count + 1}";
    }

    private void TellNew(Waiting w, string line, bool status = true)
    {
        if (status) CdLibrary.Instance?.Report(w.Peer, line);
        if (Chat != null) Chat.Tell(w.Peer, line, ChatKind.Private);
        else _say?.Invoke(line);
    }
}
