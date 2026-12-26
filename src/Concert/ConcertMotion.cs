using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Net;

namespace UnitSport.Concert;

/// <summary>Which parts of a CD's tracked performance a show uses; a part that is off, or was not seen, is the game's own. Extend: with Dance, the gaps take the moves made up from the performer's own. Sent as a byte: append only.</summary>
[System.Flags]
public enum MotionUse : byte { None = 0, Dance = 1, Lips = 2, Stage = 4, Extend = 8 }

/// <summary>What the concert's performers and the desk both ask about tracked performances (<see cref="MotionTrack"/>).</summary>
public static class ConcertMotion
{
    public const MotionUse All = MotionUse.Dance | MotionUse.Lips | MotionUse.Stage | MotionUse.Extend;

    /// <summary>Tracks kept unpacked: the song's, the next one's and what the desk looks at (5 MB for a long one).</summary>
    private const int Kept = 4;

    private sealed class Entry
    {
        public MotionTrack? Track;
        public Task<MotionTrack?>? Task;
        public ulong RetryAt, Used;
        public int Tries;
    }

    private static readonly Dictionary<string, Entry> Tracks = new();

    /// <summary>The CD's track once it is on this machine; null when it has none or while it is being fetched (asking starts the fetch). Main thread, cheap to call every frame.</summary>
    public static MotionTrack? For(CdInfo? cd)
    {
        if (cd?.Motion is not { } motion) return null;
        ulong now = Time.GetTicksMsec();
        if (!Tracks.TryGetValue(motion.Hash, out var e))
        {
            Drop();
            Tracks[motion.Hash] = e = new Entry();
        }
        e.Used = now;
        if (e.Track != null) return e.Track;
        if (e.Task == null)
        {
            if (now >= e.RetryAt) e.Task = CdCache.MotionAsync(CdLibrary.Instance?.GetNodeOrNull<ChunkStreamer>("../" + ChunkStreamer.NodeName), cd);
            return null;
        }
        if (!e.Task.IsCompleted) return null;
        if (e.Task.IsFaulted) GD.PushWarning($"[cd] CD {cd.Id}'s tracked performance: {e.Task.Exception?.InnerException?.Message}");
        e.Track = e.Task.IsCompletedSuccessfully ? e.Task.Result : null;
        e.Task = null;
        // not here yet, or the link was down: again in a while, less and less often
        if (e.Track == null) e.RetryAt = now + 5000ul * (ulong)System.Math.Min(++e.Tries, 12);
        return e.Track;
    }

    /// <summary>Room for one more: the least recently asked for goes.</summary>
    private static void Drop()
    {
        while (Tracks.Count >= Kept)
        {
            string? oldest = null;
            foreach (var (hash, e) in Tracks)
                if (oldest == null || e.Used < Tracks[oldest].Used) oldest = hash;
            Tracks.Remove(oldest!);
        }
    }

    /// <summary>What the show hosted at a stadium uses now, the same on every peer. None (all the game's own) until the desk turns something on.</summary>
    public static MotionUse UseAt(int stadium) => ConcertService.Instance?.MotionOf(stadium) ?? MotionUse.None;

    /// <summary>Asks the server to turn a part on or off, with the rights of any other desk cue.</summary>
    public static void Ask(int stadium, MotionUse part, bool on) => ConcertService.Instance?.AskMotion(stadium, part, on);

    /// <summary>A check's CD, in no library, with a track of its own in memory.</summary>
    internal static CdInfo Give(CdInfo cd, byte[] file)
    {
        var motion = CdMotion.Of(file)!;
        Drop();
        Tracks[motion.Hash] = new Entry { Track = MotionTrack.Read(file), Used = Time.GetTicksMsec() };
        return cd with { Motion = motion };
    }
}
