using Godot;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The next point of a chain, as this client shows it (map, compass, tracker): its mission, its line, the map's label (title and
/// window, built once), where (LV95 notation).
/// </summary>
public sealed record StoryPoint(StoryChain Chain, QuestDef Mission, string Line, string MapLabel, double StartE, double StartN, float RadiusM, HourWindow? Window);

/// <summary>
/// A story step the owner's client plays (#2445): a talk, a cutscene or a choice of the attempt it is in. The hook that plays
/// it (<see cref="StoryHooks"/>) calls <see cref="Done"/> once, with the option picked for a choice.
/// </summary>
public sealed class StoryCue
{
    public required QuestDef Mission { get; init; }
    public required int StepIndex { get; init; }
    public required Step Step { get; init; }
    /// <summary>This player hosts the attempt (a helper only watches the host's talks and choices; it plays the cutscenes too).</summary>
    public required bool Host { get; init; }
    /// <summary>The attempt's try (a restart at a checkpoint is a new one): a cutscene's start is for one try (<see cref="StoryService.CutGoes"/>).</summary>
    public int Tries { get; init; }
    internal Action<string>? OnDone;
    internal Action? OnRetry;
    private bool _done;

    /// <summary>
    /// The step is still this player's to play. False once it is done, or the story moved on without it (a failure, the
    /// mission ended, the server refused it): whoever plays it stops and closes, and calls nothing.
    /// </summary>
    public bool Live { get; private set; } = true;
    internal void Drop() => Live = false;

    /// <summary>The step could not be played to its end (the player was carried off): it is cued again a little later.</summary>
    public void Retry()
    {
        if (!Live) return;
        Live = false;
        OnRetry?.Invoke();
    }

    /// <summary>The step is over for this player: the talk ended, the cutscene was watched or skipped, the option picked.</summary>
    public void Done(string option = "")
    {
        if (_done || !Live) return;
        _done = true;
        Live = false;
        OnDone?.Invoke(option);
    }
}

/// <summary>
/// The client hooks the later steps of #2393 fill (#2445): the dialogue (<see cref="StoryDialogue"/>) sets <see cref="Talk"/> and <see cref="Choice"/>,
/// the cutscene player (<see cref="StoryCutscenePlayer"/>) <see cref="Cutscene"/>, the phone <see cref="Call"/>. Unset (no
/// UI here), a stub walks a talk's scene through and ends a cutscene at once, and picks a choice's
/// <see cref="ChoiceStep.Default"/>, so the runtime is whole without them.
/// </summary>
public static class StoryHooks
{
    public static Action<StoryCue>? Talk { get; set; }
    public static Action<StoryCue>? Cutscene { get; set; }
    public static Action<StoryCue>? Choice { get; set; }
    /// <summary>The once-ringing call that points at the next mission. Unset: a toast.</summary>
    public static Action<StoryCall>? Call { get; set; }

    /// <summary>Back to the stubs (world teardown, checks).</summary>
    public static void Reset()
    {
        Talk = Cutscene = Choice = null;
        Call = null;
    }
}

public partial class StoryService
{
    private const double CueRetry = 3;

    private readonly List<StoryPoint> _points = new();
    /// <summary>The step last played: once per mission, step, attempt and try (a restart at a checkpoint plays it again).</summary>
    private (string Mission, int Step, long Attempt, int Tries) _cued;
    private double _cueAgain;
    /// <summary>The cue being played, dropped when the story leaves its step.</summary>
    private StoryCue? _cue;

    private void DropCue()
    {
        _cue?.Drop();
        _cue = null;
    }

    /// <summary>Client: the story's next points, one per chain with a next mission (the main story first). Empty during a mission.</summary>
    public IReadOnlyList<StoryPoint> Points => _points;
    /// <summary>Client: the first next point (the main story's), or null.</summary>
    public StoryPoint? Next => _points.Count > 0 ? _points[0] : null;
    /// <summary>Client: the ending this player is at in a chain, or null (the Journal offers "Start the story anyway").</summary>
    public StoryEnding? EndedIn(StoryChain chain) => chain.Ended(_adventure.Mine.Get(QuestsProgress.Section));
    /// <summary>Client: the next points or the running mission changed (the tracker, the map, the compass rebuild their text then).</summary>
    public event Action? Changed;
    /// <summary>Client: bumped on every <see cref="Changed"/>.</summary>
    public int Version { get; private set; }

    /// <summary>A flag of this player's own story, for a name not told yet (<see cref="StoryRules.CastName"/>); null with no story.</summary>
    public static string? Knows(string flag) => Instance?.MyFlag(flag);

    /// <summary>Client: whether a call has nothing left to say, as the mission it points at runs for this player.</summary>
    public bool CallOver(StoryCall call) => _adventure.Quests.CallOver(_adventure.Mine.Get(QuestsProgress.Section), call);

    private void OnSection(string id)
    {
        if (id != QuestsProgress.Section.Id) return;
        RefreshNext();
        RefreshWanted();
        RefreshRope();
        Cue();
    }

    /// <summary>
    /// The Journal's line for a chain (<see cref="StoryChain.Journal"/>), or, when its next mission starts off this map, that.
    /// </summary>
    public (string Line, string Call, bool Resumes)? Journal(StoryChain chain, QuestsProgress q)
    {
        if (_adventure.Quests.RunningStory(q) == null && chain.Next(q) is { Story: { } s } next && !Here(next))
            return ($"This part of the story takes place around {(s.Around.Length > 0 ? s.Around : s.Place)}, which this map does not have.", "", false);
        return chain.Journal(q);
    }

    /// <summary>Whether every next mission is on the map, when last looked: a server's tiles are known some time after the story.</summary>
    private int _here = -1;

    private void WatchMap()
    {
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        int here = 0, bit = 1;
        foreach (var chain in _adventure.Quests.Chains)
        {
            if (chain.Next(q) is { } next && Here(next)) here |= bit;
            bit <<= 1;
        }
        if (here == _here) return;
        _here = here;
        RefreshNext();
    }

    private (string Mission, int Step, int Tries) _unmarked;
    private double _unmarkedUntil;

    /// <summary>
    /// Client: this step's place is not marked yet (<see cref="Step.UnmarkedSeconds"/>, counted from its first look here).
    /// </summary>
    internal bool Unmarked(QuestDef def, int step, int tries)
    {
        if (def.Steps[step].UnmarkedSeconds <= 0) return false;
        if (_unmarked != (def.Id, step, tries)) (_unmarked, _unmarkedUntil) = ((def.Id, step, tries), GameClock.Now + def.Steps[step].UnmarkedSeconds);
        return GameClock.Now < _unmarkedUntil;
    }

    private void RefreshNext()
    {
        if (_adventure == null) return;
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        int was = _points.Count;
        string before = was > 0 ? _points[0].Mission.Id + _points[0].Line : "";
        _points.Clear();
        if (On && _adventure.Quests.RunningStory(q) == null && q.Joined == null)
            foreach (var chain in _adventure.Quests.Chains)
            {
                if (chain.Next(q) is not { Story: { } s } next || !_adventure.Quests.Playable(next) || !Here(next)
                    || _adventure.Quests.Locate(s.StartAt) is not (var e, var n, var r)) continue;
                string label = s.Window is { } w ? $"{next.Title} · {w.Describe()}" : next.Title;
                _points.Add(new StoryPoint(chain, next, "Next: " + s.NextLine(next.Title), label, e, n, r, s.Window));
            }
        string after = _points.Count > 0 ? _points[0].Mission.Id + _points[0].Line : "";
        if (was == _points.Count && before == after) return;
        Version++;
        Changed?.Invoke();
        _adventure.UpdateTracked();
    }

    /// <summary>
    /// Plays the current story step when it is this client's to play: the host's talk (once within its place) and choice, and
    /// every player's cutscene. Once per attempt and step; again after a refusal.
    /// </summary>
    private void Cue()
    {
        if (_adventure == null) return;
        // a match: the mission waits (the server closed the attempt), and its step is cued afresh after it
        if (Permissions.InMatch)
        {
            DropCue();
            _cued = default;
            _cueAgain = 0;
            return;
        }
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        string? mission = null;
        int step = 0;
        long attempt = 0;
        int tries = 0;
        bool host = false;
        if (_adventure.Quests.RunningStory(q) is { } running && q.Active.TryGetValue(running, out var state))
        {
            (mission, step, attempt, tries, host) = (running, state.Step, state.Started, state.Tries, true);
        }
        else if (q.Joined is { } j) (mission, step, attempt, tries) = (j.Mission, j.Step, j.Attempt, j.Tries);
        if (_cue != null && _cued != (mission ?? "", step, attempt, tries)) DropCue();
        if (mission == null) _cued = default;   // out of the attempt: joining it again (a helper), its step is cued again
        if (mission == null || _adventure.Quests.Resolve(mission) is not { } def || step >= def.Steps.Length || _adventure.Quests.Paused(def)) return;
        if (_cued == (mission, step, attempt, tries)) return;
        var s = def.Steps[step];
        Action<StoryCue>? hook;
        switch (s)
        {
            case TalkStep talk when host:
                if (talk.At != null && !(_adventure.PositionOf?.Invoke(AdventureService.LocalPeer) is { } me && Within(me, talk.At, 0))) return;
                // a cast member the mission placed (or the escort walking with the host): once beside this client's copy of it
                if (talk.At == null && ShownMissionCast(talk.Cast) is { } with
                    && !(_adventure.PositionOf?.Invoke(AdventureService.LocalPeer) is { } me2 && me2.HorizontalDistanceTo(with.At.WithAlt(me2.Alt)) <= TalkCueM)) return;
                hook = StoryHooks.Talk ?? StubTalk;
                break;
            case ChoiceStep when host:
                hook = StoryHooks.Choice ?? StubChoice;
                break;
            case CutsceneStep:
                hook = StoryHooks.Cutscene ?? StubCutscene;
                break;
            default:
                return;
        }
        _cued = (mission, step, attempt, tries);
        _cueAgain = 0;
        var cue = new StoryCue { Mission = def, StepIndex = step, Step = s, Host = host, Tries = tries };
        cue.OnDone = option => AskStepDone(def.Id, step, option);
        cue.OnRetry = () =>
        {
            if (_cue != cue) return;
            _cue = null;
            _cueAgain = GameClock.Now + CueRetry;
        };
        _cue = cue;
        hook(cue);
    }

    private void StubChoice(StoryCue cue)
    {
        var choice = (ChoiceStep)cue.Step;
        GD.Print($"[story] choice {choice.Flag}: no dialogue here, picked {choice.Picked}");
        cue.Done(choice.Picked);
    }

    /// <summary>Client: a story step this player played is over (the hooks' <see cref="StoryCue.Done"/>).</summary>
    public void AskStepDone(string missionId, int step, string option = "")
    {
        if (Authority) StepDone(AdventureService.LocalPeer, missionId, step, option);
        else RpcId(1, MethodName.RequestStepDone, missionId, step, option);
    }

    /// <summary>Client: "Start the story anyway" at an ending of a chain.</summary>
    public void AskResume(string chainId)
    {
        if (Authority) Resume(AdventureService.LocalPeer, chainId);
        else RpcId(1, MethodName.RequestResume, chainId);
    }

    private double _nextCue;

    /// <summary>Client, 2 Hz: a talk waiting for the player to reach its place; a refused step again.</summary>
    private void ClientTick()
    {
        double now = GameClock.Now;
        if (now < _nextCue) return;
        _nextCue = now + WatchEvery;
        if (_cueAgain > 0 && now >= _cueAgain)
        {
            _cued = default;
            _cueAgain = 0;
        }
        if (_unmarkedUntil > 0 && now >= _unmarkedUntil)
        {
            _unmarkedUntil = 0;
            _adventure.UpdateTracked();
        }
        WatchMap();
        RefreshWanted();
        WatchLoads();
        Cue();
    }
}
