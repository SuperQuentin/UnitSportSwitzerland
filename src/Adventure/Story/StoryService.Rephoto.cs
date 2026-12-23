using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// Rephotography in the story (#2639, step 5 of #2393; <c>docs/notes/adventure/rephotography.md</c>). The phone's camera asks
/// which old photo is wanted now (<see cref="WantedPhoto"/>), shows its ghost, and reports each shot taken near its stand
/// (<see cref="AskRephoto"/>). The server judges it (<see cref="ServeRephoto"/>): the step must be on, the body where the
/// server has it, the line of sight over its own terrain; only the framing is the client's word, as for the photo spots.
/// </summary>
public partial class StoryService
{
    /// <summary>Client: the server's verdict on this player's shot of an old photo.</summary>
    public event Action<OldPhoto, PhotoVerdict>? RephotoJudged;

    /// <summary>Client: the old photo the step on now asks for (this player's mission, or the one it helps on), or null.</summary>
    public OldPhoto? WantedPhoto => _wanted;
    private OldPhoto? _wanted;

    /// <summary>Client: follows the quests section (a step done, a mission left, a match).</summary>
    private void RefreshWanted()
    {
        _wanted = null;
        if (_adventure == null || Permissions.InMatch) return;
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        var (mission, step) = _adventure.Quests.RunningStory(q) is { } running && q.Active.TryGetValue(running, out var state) ? (running, state.Step)
            : q.Joined is { } j ? (j.Mission, j.Step) : (null, 0);
        if (mission != null && _adventure.Quests.Resolve(mission) is { } def && step < def.Steps.Length && !_adventure.Quests.Paused(def))
            _wanted = (def.Steps[step] as RephotoStep)?.Photo;
    }

    /// <summary>Client: a shot of the wanted photo goes to the server (bearing from true north, degrees; the lens's vertical field of view).</summary>
    public void AskRephoto(string photo, float yawDeg, float pitchDeg, float fovDeg)
    {
        if (Authority) _ = ServeRephoto(AdventureService.LocalPeer, photo, yawDeg, pitchDeg, fovDeg);
        else RpcId(1, MethodName.RequestRephoto, photo, yawDeg, pitchDeg, fovDeg);
    }

    private readonly HashSet<long> _judging = new();

    /// <summary>
    /// A shot of an old photo by a player of an attempt, host or helper (or a companion bot standing in for one): judged from
    /// the body's own position. Taken: the attempt keeps it (<see cref="SettlePhoto"/>), and its step is done for everyone in it.
    /// </summary>
    public async Task<PhotoVerdict> ServeRephoto(long peer, string photoId, float yawDeg, float pitchDeg, float fovDeg)
    {
        if (!Authority || Wanted(peer) is not { } photo || photo.Id != photoId) return TellVerdict(peer, photoId, PhotoVerdict.Unknown);
        if (!float.IsFinite(yawDeg) || !float.IsFinite(pitchDeg) || !float.IsFinite(fovDeg) || fovDeg is < 1 or > 120)
            return TellVerdict(peer, photoId, PhotoVerdict.OffTarget);
        if (_judging.Contains(peer)) return PhotoVerdict.Unknown;
        if (_adventure.PositionOf?.Invoke(peer) is not { } at) return TellVerdict(peer, photoId, PhotoVerdict.NotThere);
        // the sight line loads terrain: one shot of a peer at a time, and none for a shot that is off anyway
        var verdict = Rephoto.Judge(photo, at, (float)at.Alt + EyeM, yawDeg, pitchDeg, fovDeg, NoGround);
        if (verdict == PhotoVerdict.Taken && RewardService.Instance is { } rewards)
        {
            _judging.Add(peer);
            try
            {
                var ground = await rewards.Map.SightGround(at, photo.TargetE, photo.TargetN);
                verdict = Rephoto.Judge(photo, at, (float)at.Alt + EyeM, yawDeg, pitchDeg, fovDeg, ground);
            }
            finally { _judging.Remove(peer); }
            if (!IsInstanceValid(this)) return PhotoVerdict.Unknown;
            if (Wanted(peer) != photo) return TellVerdict(peer, photoId, PhotoVerdict.Unknown);   // the story moved on meanwhile
        }
        if (verdict == PhotoVerdict.Taken && AttemptOf(peer) is { } a)
        {
            // it is the attempt's from now on, whatever becomes of who took it; the story goes on after then and now, the last
            // photographer's when two took it (a second shot of the same one waits no longer)
            double until = GameClock.Now + PairReveal.Seconds;
            if (a.Photo is not { } p || p.Step != a.State.Step || p.Tries != a.State.Tries)
                a.Photo = new TakenPhoto(peer, _adventure.KeyOf(peer) ?? "", photo.Id, a.State.Step, a.State.Tries, until);
            else if (p.Peer != peer) a.Photo = p with { Peer = peer, Key = _adventure.KeyOf(peer) ?? "", Until = until };
        }
        return TellVerdict(peer, photoId, verdict);
    }

    /// <summary>An accepted shot: who took it, for which step and try of the attempt, and when its step is done (the game's clock).</summary>
    private sealed record TakenPhoto(long Peer, string Key, string Photo, int Step, int Tries, double Until);

    /// <summary>
    /// The accepted photo's step is done, once: when then and now is over, or before it as the attempt fails, ends or pauses
    /// or its host leaves. An accepted photo is never asked again: the step after it becomes the checkpoint.
    /// </summary>
    private void SettlePhoto(Attempt a)
    {
        if (a.Photo is not { } taken) return;
        a.Photo = null;
        if (a.State.Step != taken.Step || a.State.Tries != taken.Tries || _adventure.Progress(a.Host) is not { } hp) return;
        var changes = _adventure.Quests.OnEvent(hp.Get(QuestsProgress.Section), new Rephotographed(taken.Peer, taken.Key, taken.Photo), Now, only: a.Mission);
        if (changes.Count > 0) a.State.Checkpoint = Math.Max(a.State.Checkpoint, a.State.Step);
        _adventure.ApplyChanges(a.Host, changes);
    }

    private void OnLeaving(long peer)
    {
        if (_byHost.TryGetValue(peer, out var a)) SettlePhoto(a);
    }

    private const float EyeM = 1.6f;
    private static readonly Func<double, double, float?> NoGround = (_, _) => null;

    /// <summary>Server: the old photo a peer's attempt is on, or null.</summary>
    private OldPhoto? Wanted(long peer) =>
        AttemptOf(peer) is { } a && _adventure.Quests.Resolve(a.Mission) is { } def && a.State.Step < def.Steps.Length
            ? (def.Steps[a.State.Step] as RephotoStep)?.Photo : null;

    private PhotoVerdict TellVerdict(long peer, string photo, PhotoVerdict verdict)
    {
        // the id is the client's word: only a known one is logged
        GD.Print($"[story] peer {peer}: old photo {OldPhotos.Resolve(photo)?.Id ?? "?"}: {verdict}");
        if (Connected(peer)) RpcId(peer, MethodName.TellRephoto, photo, (byte)verdict);
        else if (!_networked && peer == AdventureService.LocalPeer) TellRephoto(photo, (byte)verdict);
        return verdict;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestRephoto(string photo, float yaw, float pitch, float fov)
    {
        if (_server && photo.Length <= 64) _ = ServeRephoto(Multiplayer.GetRemoteSenderId(), photo, yaw, pitch, fov);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellRephoto(string photo, byte verdict)
    {
        if (OldPhotos.Resolve(photo) is { } p) RephotoJudged?.Invoke(p, (PhotoVerdict)verdict);
    }
}
