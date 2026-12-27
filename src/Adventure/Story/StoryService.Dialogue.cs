using Godot;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The dialogue's half of the story service (#2564, <c>docs/notes/adventure/story-dialogue.md</c>). The host's client shows the
/// scene and says where it is (<see cref="AskScene"/>) and what was answered (<see cref="AskPick"/>); the server plays the same
/// <see cref="SceneRun"/> beside it, moves it only where the scene allows, and passes each move on to the party members in the
/// attempt, who see the same lines and the answer given (<see cref="SceneMoved"/>, <see cref="SceneAnswered"/>). The answers'
/// flags are the attempt's only once the talk is done (<c>StepDone</c>): a scene left half way leaves no trace. Nobody outside
/// the attempt is sent anything.
/// </summary>
public partial class StoryService
{
    /// <summary>What <see cref="AskScene"/> says instead of a beat: the scene starts (from its first line), or was left (it starts again later).</summary>
    public const int SceneOpen = -1, SceneShut = -2;

    // ---- server -------------------------------------------------------------------------------------------------

    /// <summary>
    /// The host's scene is at a beat now (<see cref="SceneOpen"/>: it starts; <see cref="SceneShut"/>: it was left). Refused when the
    /// scene does not go there from where the server has it (past an open question, another branch). Null when accepted.
    /// </summary>
    public string? SceneTo(long peer, string missionId, int step, int beat)
    {
        if (!Authority) return "Not here.";
        if (SceneAttempt(peer, missionId, step) is not (var a, var hp, var s)) return "No such scene now.";
        if (beat == SceneShut)
        {
            ShutScene(a);
            return null;
        }
        if (beat != SceneOpen && !Runs(a)) return "No such scene now.";
        if (RunOf(a, hp, s, fresh: beat == SceneOpen) is not { } run) return "No such scene.";
        if (beat != SceneOpen && !run.Reach(beat)) return RefuseScene(a, step, "The talk starts again.");
        foreach (long m in a.Members) TellScene(m, a);
        return null;
    }

    /// <summary>The host answered the question at a beat with an option of it: refused unless the scene is there and offers it.</summary>
    public string? ScenePick(long peer, string missionId, int step, int beat, int option)
    {
        if (!Authority) return "Not here.";
        if (SceneAttempt(peer, missionId, step) is not (var a, var hp, TalkStep s)) return "No such scene now.";
        if (!Runs(a)) return "No such scene now.";
        if (RunOf(a, hp, s, fresh: false) is not { } run || !run.Reach(beat) || !run.Pick(option))
            return RefuseScene(a, step, "The talk starts again.");
        GD.Print($"[story] {Short(hp.Key)} answers {run.Scene.Id}[{beat}] with {option} ({missionId})");
        foreach (long m in a.Members) TellPicked(m, a, beat, option);
        return null;
    }

    /// <summary>The attempt a peer hosts, on a talk or choice step the message names; null otherwise (late, a helper's, a stranger's).</summary>
    private (Attempt A, PlayerProgress Host, Step Step)? SceneAttempt(long peer, string missionId, int step)
    {
        if (Attending(peer, missionId) is not { } a || a.Host != peer || a.Mission != missionId || a.State.Step != step) return null;
        if (_adventure.Quests.Resolve(missionId) is not { } def || step >= def.Steps.Length || def.Steps[step] is not (TalkStep or ChoiceStep)) return null;
        return _adventure.Progress(peer) is { } hp ? (a, hp, def.Steps[step]) : null;
    }

    /// <summary>
    /// The attempt's scene is open, at this step and try. When not, what its host's client still says of it was sent before it
    /// learnt that the scene was refused or the attempt restarted: it is cued again, so there is nothing to answer.
    /// </summary>
    private static bool Runs(Attempt a) => a.Run != null && a.RunAt == (a.State.Step, a.State.Tries);

    /// <summary>Refuses the host's scene: the members' panels close, and the host's client is cued again a little later.</summary>
    private string RefuseScene(Attempt a, int step, string why)
    {
        ShutScene(a);
        return RefuseStep(a.Host, a.Mission, step, why);
    }

    /// <summary>The server's run of the attempt's current step, made when there is none of this step and try. Null: the step has no scene.</summary>
    private static SceneRun? RunOf(Attempt a, PlayerProgress hp, Step step, bool fresh)
    {
        if (!fresh && Runs(a)) return a.Run;
        if (StoryScenes.Of(step) is not { } scene) return null;
        var state = a.State;
        a.RunAt = (state.Step, state.Tries);
        return a.Run = new SceneRun(scene, flag => QuestEngine.Flag(hp.Get(QuestsProgress.Section), state, flag));
    }

    /// <summary>The talk is over: true when no question is left open; its answers become the attempt's choices then.</summary>
    private bool FinishScene(Attempt a, PlayerProgress hp, TalkStep talk)
    {
        if (RunOf(a, hp, talk, fresh: false) is not { } run) return true;   // no scene written
        if (!run.Finish()) return false;
        foreach (var (flag, value) in run.Picked)
        {
            (a.State.Set ??= new Dictionary<string, string>(StringComparer.Ordinal))[flag] = value;
            GD.Print($"[story] {Short(hp.Key)} chose {flag} = {value} ({a.Mission})");
            _adventure.Events.Raise(new Chose(a.Host, hp.Key, flag, value));
        }
        if (run.Picked.Count > 0) hp.Touch(QuestsProgress.Section);
        return true;
    }

    /// <summary>The scene is over or was left: the members' panels close.</summary>
    private void ShutScene(Attempt a)
    {
        if (a.Run == null) return;
        a.Run = null;
        foreach (long m in a.Members) SendScene(m, a, SceneShut, 0);
    }

    private void TellScene(long member, Attempt a)
    {
        if (a.Run is not { Over: false } run) return;
        int offers = 0;
        for (int i = 0; i < run.Now!.Options.Length; i++) if (run.Offers(i)) offers |= 1 << i;
        SendScene(member, a, run.Beat, offers);
    }

    // the host goes with each message: the member's own section that names it (Joined) comes up to a quarter of a second later
    private void SendScene(long member, Attempt a, int beat, int offers)
    {
        if (Connected(member)) RpcId(member, MethodName.SceneAt, a.Mission, a.RunAt.Step, beat, offers, a.Host, NameOf?.Invoke(a.Host) ?? "");
    }

    private void TellPicked(long member, Attempt a, int beat, int option)
    {
        if (Connected(member)) RpcId(member, MethodName.ScenePicked, a.Mission, a.State.Step, beat, option, a.Host, NameOf?.Invoke(a.Host) ?? "");
    }

    /// <summary>A member who joined while the host talks: the last answer and the line on now.</summary>
    private void CatchUp(long member, Attempt a)
    {
        if (!Runs(a) || a.Run is not { } run) return;
        if (run.AnsweredBeat >= 0) TellPicked(member, a, run.AnsweredBeat, run.AnsweredOption);
        TellScene(member, a);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestScene(string missionId, int step, int beat) { if (_server) SceneTo(Multiplayer.GetRemoteSenderId(), missionId, step, beat); }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestPick(string missionId, int step, int beat, int option) { if (_server) ScenePick(Multiplayer.GetRemoteSenderId(), missionId, step, beat, option); }

    // ---- client -------------------------------------------------------------------------------------------------

    /// <summary>Client: the host this player helps moved to a line (mission, step, beat, the options offered as bits), or left it (<see cref="SceneShut"/>).</summary>
    public event Action<string, int, int, int>? SceneMoved;
    /// <summary>Client: the host this player helps answered a question (mission, step, beat, option).</summary>
    public event Action<string, int, int, int>? SceneAnswered;

    /// <summary>Client: whose scene the last <see cref="SceneMoved"/> or <see cref="SceneAnswered"/> told of.</summary>
    public (long Peer, string Name) SceneHost { get; private set; } = (0, "");

    /// <summary>Client, the host's: its scene is at a beat (or starts, or was left).</summary>
    public void AskScene(StoryCue cue, int beat)
    {
        if (Authority) SceneTo(AdventureService.LocalPeer, cue.Mission.Id, cue.StepIndex, beat);
        else RpcId(1, MethodName.RequestScene, cue.Mission.Id, cue.StepIndex, beat);
    }

    /// <summary>Client, the host's: the answer to the question at a beat.</summary>
    public void AskPick(StoryCue cue, int beat, int option)
    {
        if (Authority) ScenePick(AdventureService.LocalPeer, cue.Mission.Id, cue.StepIndex, beat, option);
        else RpcId(1, MethodName.RequestPick, cue.Mission.Id, cue.StepIndex, beat, option);
    }

    /// <summary>Client: a flag as this player's running story mission has it (the attempt's choices first).</summary>
    public string? MyFlag(string flag)
    {
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        return QuestEngine.Flag(q, _adventure.Quests.RunningStory(q) is { } id ? q.Active.GetValueOrDefault(id) : null, flag);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SceneAt(string missionId, int step, int beat, int offers, long host, string hostName)
    {
        SceneHost = (host, hostName);
        SceneMoved?.Invoke(missionId, step, beat, offers);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ScenePicked(string missionId, int step, int beat, int option, long host, string hostName)
    {
        SceneHost = (host, hostName);
        SceneAnswered?.Invoke(missionId, step, beat, option);
    }

    /// <summary>No dialogue here (a run without the UI): the scene is walked through at once, a different answer each time a question comes round.</summary>
    private void StubTalk(StoryCue cue)
    {
        var talk = (TalkStep)cue.Step;
        if (StoryScenes.Of(talk) is { } scene)
        {
            AskScene(cue, SceneOpen);
            var run = new SceneRun(scene, MyFlag);
            for (int asked = 0; asked < 20; asked++)
            {
                run.SkipLines();
                if (!run.Asks) break;
                int o = asked % run.Now!.Options.Length;
                if (!run.Offers(o)) continue;
                AskPick(cue, run.Beat, o);
                run.Pick(o);
            }
        }
        GD.Print($"[story] talk with {talk.Cast}{(talk.Scene.Length > 0 ? " (" + talk.Scene + ")" : "")}: no dialogue here, done");
        cue.Done();
    }
}
