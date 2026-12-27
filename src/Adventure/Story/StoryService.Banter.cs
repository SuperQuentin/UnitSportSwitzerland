using Godot;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Adventure.Story;

/// <summary>
/// What a mission does to its players beside its steps (#2662, <c>docs/notes/adventure/story-banter.md</c>): the lines said on
/// the way, the load the host carries, the guide's rope. The server's 2 Hz watch decides the lines (<see cref="StoryBanter"/>)
/// and tells every player of the attempt; each client shows them (<see cref="StoryDialogue.Overhear"/>). The load and the rope
/// are read from the step on each client: the pack is the player's own.
/// </summary>
public partial class StoryService
{
    // ---- server: the lines -----------------------------------------------------------------------------------------

    /// <summary>The attempt whose banter is asked about now (<see cref="IBanterWorld"/>), for the length of one look.</summary>
    private sealed class BanterView(StoryService story) : IBanterWorld
    {
        public Attempt A = null!;
        public GlobalPos At;
        public QuestsProgress Host = null!;

        public bool Hears(string cast) => story.CastAt(A.Host, cast) is { } them && them.HorizontalDistanceTo(At.WithAlt(them.Alt)) <= StoryBanter.HearM;
        public bool Reached(AreaTarget at) => story.Within(At, at, 0);
        public bool Rides(string kind) => StoryRules.RideMatches(kind, story.RideOf?.Invoke(A.Host));
        public bool Holds(FlagCond c) => c.Holds(QuestEngine.Flag(Host, A.State, c.Flag));
    }

    private BanterView? _banterView;

    private void WatchBanter(Attempt a, QuestDef def, StoryMission story, QuestsProgress q, GlobalPos? hostAt, double now)
    {
        if (story.Banter.Length == 0 || hostAt is not { } at || a.State.Step >= def.Steps.Length) return;
        a.Banter ??= new StoryBanter(story.Banter);
        var view = _banterView ??= new BanterView(this);
        (view.A, view.At, view.Host) = (a, at, q);
        if (a.Run != null || a.Photo != null || def.Steps[a.State.Step] is CutsceneStep or ChoiceStep)
        {
            a.Banter.Busy(a.State.Step, now, view);
            return;
        }
        int line = a.Banter.Next(a.State.Step, now, view);
        if (line < 0) return;
        GD.Print($"[story] {a.Mission}: said on the way, line {line + 1}");
        FillPlayers(a);
        foreach (long player in _players)
        {
            if (Connected(player)) RpcId(player, MethodName.Bantered, a.Mission, line);
            else if (!_networked && player == AdventureService.LocalPeer) Bantered(a.Mission, line);
        }
    }

    // ---- server: the presents ------------------------------------------------------------------------------------------

    /// <summary>What the step gives to keep (#2659): once ever for a player, whatever becomes of the attempt.</summary>
    /// <remarks>A helper gets them with the mission, when it counts for them too.</remarks>
    private void GivePresents(long peer, QuestDef def, QuestsProgress q, int step)
    {
        foreach (var gift in def.Story!.Presents)
        {
            string given = $"{def.Id}.given.{gift.Item}";
            if (step < gift.FromStep || q.Flags.ContainsKey(given)) continue;
            q.Flags[given] = "1";
            _adventure.Progress(peer)?.Touch(QuestsProgress.Section);
            _adventure.Grant(peer, new Item(gift.Item), "story:" + def.Id);
            if (gift.Says.Length > 0) Tell(peer, gift.Says);
        }
    }

    // ---- client ----------------------------------------------------------------------------------------------------------

    /// <summary>Client: a line is said on the way (its speaker and its words).</summary>
    public event Action<BanterLine>? Overheard;

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Bantered(string missionId, int line)
    {
        if (_adventure.Quests.Resolve(missionId)?.Story is { } story && line >= 0 && line < story.Banter.Length) Overheard?.Invoke(story.Banter[line]);
    }

    private bool _toldFull;

    /// <summary>
    /// Client, 2 Hz: the pack holds what the step of this player's own mission lends, no more and no less. Read from the progress
    /// each time, so nothing is owed after a quit, a match or a step missed: what is left over goes, what is missing comes back.
    /// The lent things are no errand's and no shop's (<see cref="StoryRules.LentItems"/>), so none of the player's own are counted.
    /// </summary>
    private void WatchLoads()
    {
        if (Permissions.InMatch || _adventure.Pack is not { } pack) return;
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        StoryLoad[] loads = [];
        int step = 0;
        if (On && _adventure.Quests.RunningStory(q) is { } running && q.Active.TryGetValue(running, out var state)
            && _adventure.Quests.Resolve(running)?.Story is { } story) (loads, step) = (story.Loads, state.Step);
        foreach (var id in StoryRules.LentItems)
        {
            int want = StoryRules.Lent(loads, id, step), has = pack.CountPlain(id) + (pack.Carried.Id == id ? pack.Carried.Count : 0);
            if (has == want) continue;
            if (has > want) pack.TakePlain(id, has - want);
            else if (pack.Add(id, want - has) > 0)
            {
                if (!_toldFull) Toast?.Invoke($"No room for the {ItemDefs.Get(id)?.Name.ToLowerInvariant()}: your pack is full.");
                _toldFull = true;
                continue;
            }
            _toldFull = false;
            GD.Print($"[story] {(has > want ? "handed back" : "carrying")} {Math.Abs(want - has)} {id}");
        }
    }

    /// <summary>
    /// Client: the cast member whose rope the attempt's host is on now, and the host (0: this player). Null when nobody is roped.
    /// </summary>
    public (long Host, string Cast)? Rope { get; private set; }

    /// <summary>How far the guide is on the rope drawn now (<see cref="StoryRopeLine"/>), m.</summary>
    internal float GuideAway { get; set; }
    private const float GuideMost = 40;

    /// <summary>Client: this player is on a guide's rope, who finds the way: no hidden crevasse opens under them, unless they left the guide behind.</summary>
    public bool Guided => Rope is { Host: 0 } && GuideAway <= GuideMost;

    private void RefreshRope()
    {
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        string? mission = null;
        long host = 0;
        int step = 0;
        if (_adventure.Quests.RunningStory(q) is { } running && q.Active.TryGetValue(running, out var state)) (mission, step) = (running, state.Step);
        else if (q.Joined is { } j) (mission, host, step) = (j.Mission, j.Host, j.Step);
        Rope = null;
        GuideAway = 0;
        if (mission == null || !On || _adventure.Quests.Resolve(mission)?.Story is not { } story) return;
        foreach (var r in story.Ropes)
            if (r.On(step)) Rope = (host, r.Cast);
    }
}
