using Godot;
using UnitSport.Audio.Cd;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The ballroom's music (#2342, <c>docs/notes/occasions/festival-furcon.md</c> "Stage"): the authority says which CD plays since when on the shared clock
/// (<see cref="StageMusic"/>, pure) and tells every peer when that changes, and a peer that loads later, so everyone hears the same second of the same song.
/// A party plays songs one after the other; each contest turn starts one from its beginning; at any other time the room is silent.
/// </summary>
public partial class FurconService
{
    private readonly StageMusic _music = new();

    /// <summary>The CD the ballroom plays now, or -1 while it is silent; every peer's.</summary>
    public int SongId { get; private set; } = -1;

    /// <summary>When <see cref="SongId"/> started, on the shared clock.</summary>
    public double SongStart { get; private set; }

    /// <summary>Raised when <see cref="SongId"/> or <see cref="SongStart"/> changes.</summary>
    public event Action? SongChanged;

    /// <summary>Authority: the CDs that play next, in order.</summary>
    public IReadOnlyCollection<int> QueuedSongs => _music.Queued;

    /// <summary>
    /// Authority: puts a CD of the library (<see cref="CdLibrary"/>) next in the ballroom, after the song on and those already queued; a contest turn takes
    /// from the same queue. True when accepted: false off the authority, for an unknown, personal or very short CD, one that plays or waits already, or a full queue.
    /// </summary>
    public bool QueueSong(int cdId) => Authority && cdId >= 0 && _music.Queue(cdId, SongLength(cdId));

    private static double SongLength(int cdId) => CdLibrary.Instance?.Find(cdId)?.Duration ?? 0;

    private void MusicStep(double now)
    {
        bool turn = _contest is { Phase: ContestPhase.Turn };
        bool wanted = PartyRules.MusicOn(PartyRules.PartyOn(State.Now), turn ? ContestPhase.Turn : ContestPhase.Closed) && !_musicStopped;
        if (!_music.Step(wanted, now, turn ? _contest!.TurnStart : double.NaN, CdLibrary.Instance?.RatBeatId ?? -1, SongLength)) return;
        GD.Print(_music.Song < 0 ? "[furcon] the ballroom's music stops" : $"[furcon] the ballroom plays CD {_music.Song} from its beginning");
        SendSong();
    }

    private void SendSong()
    {
        ApplySong(_music.Song, _music.Start);   // offline this peer's speaker, on a server its bots
        if (!_networked || Multiplayer.MultiplayerPeer == null) return;
        foreach (long peer in _adventure.Peers)
            SendSongTo(peer);
    }

    private void SendSongTo(long peer)
    {
        if (!_networked || peer <= 0 || Multiplayer.MultiplayerPeer == null || !Multiplayer.GetPeers().Contains((int)peer)) return;
        RpcId(peer, MethodName.TellSong, _music.Song, _music.Start);
        Sent++;
    }

    private void ApplySong(int cdId, double start)
    {
        SongId = cdId;
        SongStart = start;
        SongChanged?.Invoke();
    }

    /// <summary>Server → client: the ballroom plays this CD since this moment of the shared clock (-1: silent).</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellSong(int cdId, double start)
    {
        if (cdId < -1 || !double.IsFinite(start)) return;
        ApplySong(cdId, start);
    }
}
