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
    /// the body's own position. Taken: <see cref="Rephotographed"/>, which completes the step for the attempt.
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
                var ground = await rewards.Map.SightGround(at.Lv95.E, at.Lv95.N, photo.TargetE, photo.TargetN);
                verdict = Rephoto.Judge(photo, at, (float)at.Alt + EyeM, yawDeg, pitchDeg, fovDeg, ground);
            }
            finally { _judging.Remove(peer); }
            if (!IsInstanceValid(this)) return PhotoVerdict.Unknown;
            if (Wanted(peer) != photo) return TellVerdict(peer, photoId, PhotoVerdict.Unknown);   // the story moved on meanwhile
        }
        TellVerdict(peer, photoId, verdict);
        if (verdict != PhotoVerdict.Taken) return verdict;
        // the photographer looks at then and now first; the story (a cutscene, the end of the mission) goes on after it
        _judging.Add(peer);
        await ToSignal(GetTree().CreateTimer(PairReveal.Seconds), SceneTreeTimer.SignalName.Timeout);
        if (!IsInstanceValid(this)) return verdict;
        _judging.Remove(peer);
        if (Wanted(peer) == photo && _adventure.KeyOf(peer) is { } key) _adventure.Events.Raise(new Rephotographed(peer, key, photo.Id));
        return verdict;
    }

    private const float EyeM = 1.6f;
    private static readonly Func<double, double, float?> NoGround = (_, _) => null;

    /// <summary>Server: the old photo a peer's attempt is on, or null.</summary>
    private OldPhoto? Wanted(long peer) =>
        AttemptOf(peer) is { } a && _adventure.Quests.Resolve(a.Mission) is { } def && a.State.Step < def.Steps.Length
            ? (def.Steps[a.State.Step] as RephotoStep)?.Photo : null;

    private PhotoVerdict TellVerdict(long peer, string photo, PhotoVerdict verdict)
    {
        GD.Print($"[story] peer {peer}: old photo {photo}: {verdict}");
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
