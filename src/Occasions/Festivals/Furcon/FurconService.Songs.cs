using Godot;
using UnitSport.Adventure;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Occasions.Festivals.Fasnacht;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>A song someone asked for and got: the CD and the name to show.</summary>
public readonly record struct SongRequest(int Cd, string Name);

/// <summary>
/// Songs asked from the ballroom's DJ (#2342, playtest note 5, <c>docs/notes/occasions/festival-furcon.md</c> "A song from the DJ"). The authority decides all
/// of it: who may ask (<see cref="SongRules.Refusal"/>), the audition (its seed; the tempo is the CD's, known to both sides), the grade of the taps sent back, and
/// what plays (<see cref="QueueSong"/>, which gives everyone the song from its beginning, late joiners the second it is at). Bots go the same way
/// (<see cref="ServeSongAsk"/>, <see cref="ServeSongTaps"/>).
/// </summary>
public partial class FurconService
{
    private readonly record struct Playing(int Cd, int Seed, double Since);

    private readonly Dictionary<long, Playing> _auditions = [];
    private readonly Dictionary<long, double> _askAgain = [];
    private readonly List<(long Peer, SongRequest Song)> _asked = [];
    private readonly Random _songRng = new();
    private double _botAsked = double.NegativeInfinity;

    /// <summary>The clock the DJ's waits run on (a check may warp it).</summary>
    public static Func<double> WaitNow { get; set; } = () => GameClock.Now;

    /// <summary>The asked songs on or waiting, in order, with who asked; every peer's.</summary>
    public IReadOnlyList<SongRequest> Requests { get; private set; } = [];

    /// <summary>Raised when <see cref="Requests"/> changes.</summary>
    public event Action? RequestsChanged;

    /// <summary>Client: the DJ lets this player play for a song (the CD, the seed).</summary>
    public event Action<int, int>? AuditionGiven;

    /// <summary>Client: the DJ answered (who asked, taken or not, his line, how long this player waits, s).</summary>
    public event Action<long, bool, string, double>? DjAnswered;

    /// <summary>
    /// Who has the DJ's headphones on, every peer's: whoever plays for a song now (a bot's id is negative), 0 when he has them himself. There is one pair, so one plays at a
    /// time; a visitor gets them from a bot.
    /// </summary>
    public long PhonesWearer { get; private set; }

    /// <summary>Authority: auditions passed and failed (checks).</summary>
    public int SongsTaken { get; private set; }
    public int SongsRefused { get; private set; }

    /// <summary>Whether the DJ can take a CD: a shared one with a tempo, long enough for the ballroom.</summary>
    public static bool Askable(CdInfo cd) => cd.Id >= 0 && cd.Bpm >= 20 && cd.Duration >= StageMusic.Shortest;

    /// <summary>The name asked with a CD that is on or waiting, or null.</summary>
    public string? AskedBy(int cd)
    {
        foreach (var r in Requests) if (r.Cd == cd) return r.Name;
        return null;
    }

    // ---- the authority --------------------------------------------------------------------------------

    /// <summary>The DJ's booth in the room a peer stands in, within <see cref="SongRules.Reach"/> of its front.</summary>
    private static bool AtBooth(long peer)
    {
        if (FurconInteriors.Where(peer) is not { } at || at.Room.Type != RoomType.Ballroom) return false;
        foreach (var p in at.Layout.Furniture)
        {
            if (p.Type != FurnitureType.DjBooth || p.Floor != at.Floor || !at.Room.Holds(p.X, p.Z)) continue;
            // in the booth's own frame, from the nearest point of its front edge
            var rel = new Basis(Vector3.Up, -p.Turns * Mathf.Pi / 2) * new Vector3(at.Local.X - p.X, 0, at.Local.Z - p.Z);
            float aside = Math.Max(0, Math.Abs(rel.X) - p.W / 2), off = rel.Z - p.D / 2;
            if (off > -0.6f && new Vector2(aside, Math.Max(0, off)).Length() <= SongRules.Reach) return true;
        }
        return false;
    }

    private bool ShowOn(double now) => _showStart != 0 && now < _showStart + PuppetTimeline.Duration || State.Now.Any(i => i.Activity == FurconActivity.PuppetShow);

    private bool ContestOn => ContestItem != null || _contest is { Phase: not ContestPhase.Closed };

    private string? NotNow(long peer, int cd, bool answering)
    {
        bool bot = IsBotPeer(peer);
        double now = WaitNow();
        return SongRules.Refusal(new SongRules.Ask(
            Party: PartyRules.PartyOn(State.Now), Contest: ContestOn, Show: ShowOn(SharedNow()), Near: AtBooth(peer),
            Known: CdLibrary.Instance?.Find(cd) is { } info && Askable(info),
            OnOrWaiting: cd == _music.Song || _music.Queued.Contains(cd),
            Playing: !answering && _auditions.ContainsKey(peer),
            MineWaits: _asked.Any(r => r.Peer == peer && r.Song.Cd != _music.Song),
            Waiting: _asked.Count(r => r.Song.Cd != _music.Song),
            Wait: answering ? 0 : Math.Max(0, _askAgain.GetValueOrDefault(peer) - now),
            Bot: bot,
            BotTurn: answering || now - _botAsked >= SongRules.BotEvery && _auditions.Count == 0 && _asked.All(r => r.Song.Cd == _music.Song),
            MusicOff: _musicStopped,
            Lent: !answering && _auditions.Keys.Any(p => p != peer && (bot || !IsBotPeer(p)))));
    }

    private static double Bpm(int cd) => CdLibrary.Instance?.Find(cd)?.Bpm ?? 120;

    /// <summary>
    /// Authority: <paramref name="peer"/> (or a bot) asks the DJ for a CD. Null when they may play for it (the audition is theirs, its seed and
    /// start kept here), else why not, in the DJ's words.
    /// </summary>
    public string? ServeSongAsk(long peer, int cd)
    {
        if (!Authority || !State.On) return "Not here.";
        if (!IsBotPeer(peer) && !_adventure.Active(peer)) return "No adventuring now.";
        if (BodyOf?.Invoke(peer) is not { } body || !GodotObject.IsInstanceValid(body)) return "No one there.";
        TakeBack();
        if (NotNow(peer, cd, answering: false) is { } why) return why;
        foreach (long other in _auditions.Keys.ToArray()) _auditions.Remove(other);   // a bot's: visitors first
        if (IsBotPeer(peer)) _botAsked = WaitNow();
        var a = _auditions[peer] = new Playing(cd, _songRng.Next(1, int.MaxValue), WaitNow());
        GD.Print($"[furcon] {AskerName(peer)} (peer {peer}) plays for CD {cd}");
        SendPhones();
        if (!_networked) { if (peer == LocalPeerId) TellAudition(a.Cd, a.Seed); }
        else if (Reachable(peer)) RpcId(peer, MethodName.TellAudition, a.Cd, a.Seed);
        return null;
    }

    /// <summary>Authority: the audition a peer is at (a bot plays its own), or null.</summary>
    internal SongAudition? AuditionOf(long peer) => _auditions.TryGetValue(peer, out var a) ? new SongAudition(a.Seed, Bpm(a.Cd)) : null;

    /// <summary>Authority: the taps of a peer's audition (<see cref="GuggenWire"/>; "" when they left). Graded here; a pass puts the song in the queue. True when taken.</summary>
    public bool ServeSongTaps(long peer, string taps)
    {
        if (!Authority || !_auditions.Remove(peer, out var a)) return false;
        SendPhones();
        double now = WaitNow();
        var score = GuggenWire.Decode(taps) is { } list ? SongRules.Judge(new SongAudition(a.Seed, Bpm(a.Cd)), list, now - a.Since)
            : new SongScore(SongVerdict.Implausible, 0, 0, 0);
        // the room may have changed meanwhile: the contest opened, the party ended, they walked off, someone else got the song in
        string? why = score.Verdict == SongVerdict.Yes ? NotNow(peer, a.Cd, answering: true) : null;
        string name = AskerName(peer), title = SongRules.Short(CdLibrary.Instance?.Find(a.Cd)?.Title ?? "it", 60);
        int ahead = _music.Queued.Count;
        if (score.Verdict == SongVerdict.Yes && why == null && !QueueSong(a.Cd)) why = "My list is full. Dance a little, then ask again!";
        bool yes = score.Verdict == SongVerdict.Yes && why == null;
        // good enough but not possible any more costs no wait
        double wait = yes ? SongRules.WaitAfterYes : why != null ? 0 : SongRules.WaitAfterNo;
        if (wait > 0) _askAgain[peer] = now + wait;
        GD.Print(FormattableString.Invariant($"[furcon] {name} (peer {peer}) for CD {a.Cd}: {score.Verdict} ({score.Hit}/{score.Paws}, {score.Share:F2}){(why != null ? $", {why}" : "")}"));
        if (yes)
        {
            SongsTaken++;
            _asked.Add((peer, new SongRequest(a.Cd, name)));
            SendRequests();
        }
        else SongsRefused++;
        AnswerDj(peer, yes, why ?? SongRules.Word(score, title, name, ahead), wait);
        return yes;
    }

    /// <summary>Authority: the headphones back from who is gone, walked off, went down or never answered; it costs them the wait, as giving up does.</summary>
    private void TakeBack()
    {
        if (_auditions.Count == 0) return;
        double now = WaitNow();
        foreach (var (peer, a) in _auditions.ToArray())
        {
            var song = new SongAudition(a.Seed, Bpm(a.Cd));
            bool here = BodyOf?.Invoke(peer) is { } body && GodotObject.IsInstanceValid(body) && body.Down == 0 && AtBooth(peer);
            if (here && now <= a.Since + song.Seconds + SongRules.Late) continue;
            _auditions.Remove(peer);
            _askAgain[peer] = now + SongRules.WaitAfterNo;
            SongsRefused++;
            GD.Print($"[furcon] {AskerName(peer)} (peer {peer}) for CD {a.Cd}: the headphones taken back");
            AnswerDj(peer, false, SongRules.Word(new(SongVerdict.Left, 0, song.Due.Length, 0), "", "", 0), SongRules.WaitAfterNo);
        }
        SendPhones();
    }

    /// <summary>Authority: a CD a bot would ask for, or -1.</summary>
    internal int BotSong(int n)
    {
        var list = CdLibrary.Instance?.All.Values.Where(c => Askable(c) && c.Id != _music.Song && !_music.Queued.Contains(c.Id)).OrderBy(c => c.Id).ToArray() ?? [];
        return list.Length == 0 ? -1 : list[(int)((uint)(n * 7919 + State.Day) % (uint)list.Length)].Id;
    }

    private string AskerName(long peer)
    {
        string name = _adventure.NameOf?.Invoke(peer) is { Length: > 0 } n ? n
            : Bots.BotDirector.Instance?.Get(peer)?.Profile.Name ?? (IsBotPeer(peer) ? "a guest" : $"Guest {peer}");
        return SongRules.Short(name, 32);
    }

    private bool Reachable(long peer) => _networked && peer > 0 && Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Contains((int)peer);

    /// <summary>Once a second beside the music, and at once when an admin skips or stops it: a song played (or dropped) leaves the list.</summary>
    private void SongStep()
    {
        TakeBack();
        if (_asked.Count > 0 && _asked.RemoveAll(r => r.Song.Cd != _music.Song && !_music.Queued.Contains(r.Song.Cd)) > 0) SendRequests();
    }

    // ---- wire ----------------------------------------------------------------------------------------

    /// <summary>Client: asks for a CD; the answer is <see cref="AuditionGiven"/> or <see cref="DjAnswered"/>.</summary>
    public void AskSong(int cd)
    {
        if (Authority) { AskSongOf(LocalPeerId, cd); return; }
        RpcId(1, MethodName.AskSongRpc, cd);
    }

    /// <summary>Client: what was tapped, "" for leaving.</summary>
    public void SendSongTaps(string taps)
    {
        if (Authority) { ServeSongTaps(LocalPeerId, taps); return; }
        RpcId(1, MethodName.SongTapsRpc, taps);
    }

    private void AskSongOf(long peer, int cd)
    {
        if (ServeSongAsk(peer, cd) is { } why) AnswerDj(peer, false, why, Math.Max(0, _askAgain.GetValueOrDefault(peer) - WaitNow()));
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskSongRpc(int cd)
    {
        if (Authority) AskSongOf(Multiplayer.GetRemoteSenderId(), cd);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SongTapsRpc(string taps)
    {
        if (Authority) ServeSongTaps(Multiplayer.GetRemoteSenderId(), taps);
    }

    /// <summary>A song taken is told to everyone (the DJ says it to the room), a no only to who asked.</summary>
    private void AnswerDj(long peer, bool yes, string line, double wait)
    {
        if (!_networked) { if (yes || peer == LocalPeerId) TellDj(peer, yes, line, wait); return; }
        if (Multiplayer.MultiplayerPeer == null) return;
        if (yes) Rpc(MethodName.TellDj, peer, yes, line, wait);
        else if (Reachable(peer)) RpcId(peer, MethodName.TellDj, peer, yes, line, wait);
    }

    private void SendRequests()
    {
        ApplyRequests([.. _asked.Select(r => r.Song)]);
        foreach (long peer in _adventure.Peers) SendRequestsTo(peer);
    }

    private void SendRequestsTo(long peer)
    {
        if (!Reachable(peer)) return;
        RpcId(peer, MethodName.TellRequests, _asked.Select(r => r.Song.Cd).ToArray(), _asked.Select(r => r.Song.Name).ToArray());
        Sent++;
    }

    /// <summary>Everyone is told who has the headphones, when that changed.</summary>
    private void SendPhones()
    {
        long wearer = _auditions.Keys.FirstOrDefault();
        if (wearer == PhonesWearer) return;
        PhonesWearer = wearer;
        foreach (long peer in _adventure.Peers) SendPhonesTo(peer);
    }

    private void SendPhonesTo(long peer)
    {
        if (!Reachable(peer)) return;
        RpcId(peer, MethodName.TellPhones, PhonesWearer);
        Sent++;
    }

    private void ApplyRequests(SongRequest[] list)
    {
        Requests = list;
        RequestsChanged?.Invoke();
    }

    /// <summary>Server → client: who has the DJ's headphones on, 0 for himself (on a change, and to a peer that loads later).</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellPhones(long wearer) => PhonesWearer = wearer;

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellAudition(int cd, int seed) => AuditionGiven?.Invoke(cd, seed);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellDj(long peer, bool yes, string line, double wait)
    {
        if (line.Length > 200 || !double.IsFinite(wait)) return;
        FurconHost.Dj?.Say(line, yes ? HostMove.Yes : HostMove.No);
        DjAnswered?.Invoke(peer, yes, line, wait);
    }

    /// <summary>Server → client: the asked songs on or waiting and who asked (on a change, and to a peer that loads later).</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellRequests(int[] cds, string[] names)
    {
        if (cds.Length != names.Length || cds.Length > StageMusic.MaxQueued + 1 || names.Any(n => n.Length > 40)) return;
        ApplyRequests([.. cds.Select((c, i) => new SongRequest(c, names[i]))]);
    }
}
