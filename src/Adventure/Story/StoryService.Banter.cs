using Godot;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Adventure.Story;

/// <summary>
/// What a mission does to its players beside its steps (#2662, <c>docs/notes/adventure/story-banter.md</c>): the lines said on
/// the way, the load the host carries, the guide's rope. The server's 2 Hz watch decides the lines (<see cref="StoryBanter"/>)
/// and tells every player of the attempt; each client shows them (<see cref="StoryDialogue.Overhear"/>). The load is in the
/// host's own pack, so the server only says how much of it there should be. The rope is read from the step, on each client.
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
        if (a.Run != null || a.Photo != null || def.Steps[a.State.Step] is CutsceneStep or ChoiceStep)
        {
            a.Banter.Busy(now);
            return;
        }
        var view = _banterView ??= new BanterView(this);
        (view.A, view.At, view.Host) = (a, at, q);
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

    // ---- server: the load --------------------------------------------------------------------------------------------

    /// <summary>The host carries what the step lends, no more and no less: told on a change and when the attempt opens.</summary>
    private void WatchLoads(Attempt a, StoryMission story)
    {
        for (int i = 0; i < story.Loads.Length; i++)
        {
            var load = story.Loads[i];
            bool on = load.On(a.State.Step);
            if (on == a.Loaded.Contains(i)) continue;
            if (on) a.Loaded.Add(i);
            else a.Loaded.Remove(i);
            TellLoad(a.Host, load, on);
        }
    }

    /// <summary>The attempt is over or waits: whatever it lent goes back.</summary>
    private void Unload(Attempt a)
    {
        if (a.Loaded.Count == 0 || _adventure.Quests.Resolve(a.Mission)?.Story is not { } story) return;
        foreach (int i in a.Loaded) TellLoad(a.Host, story.Loads[i], on: false);
        a.Loaded.Clear();
    }

    private void TellLoad(long host, StoryLoad load, bool on)
    {
        if (load.Kept && !on) return;
        GD.Print($"[story] {(on ? "lends" : "takes back")} {load.Count} {load.Item}");
        if (Connected(host)) RpcId(host, MethodName.Lent, (int)load.Item, load.Count, on);
        else if (!_networked && host == AdventureService.LocalPeer) Lent((int)load.Item, load.Count, on);
    }

    // ---- client ----------------------------------------------------------------------------------------------------------

    /// <summary>Client: a line is said on the way (its speaker and its words).</summary>
    public event Action<BanterLine>? Overheard;

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Bantered(string missionId, int line)
    {
        if (_adventure.Quests.Resolve(missionId)?.Story is { } story && line >= 0 && line < story.Banter.Length) Overheard?.Invoke(story.Banter[line]);
    }

    /// <summary>Tops the pack up to what is lent (a quit in the middle leaves some there), or takes that many out.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Lent(int item, int count, bool on)
    {
        if (_adventure.Pack is not { } pack) return;
        var id = (ItemId)item;
        int has = pack.CountPlain(id);
        if (on && has < count && pack.Wears(id)) return;   // a present put on already
        if (!on) pack.TakePlain(id, Math.Min(has, count));
        else if (has < count) _adventure.GiveItems?.Invoke(new ItemStack(id, count - has));
        GD.Print($"[story] {(on ? "carrying" : "handed back")} {count} {id}");
    }

    /// <summary>
    /// Client: the cast member whose rope the attempt's host is on now, and the host (0: this player). Null when nobody is roped.
    /// </summary>
    public (long Host, string Cast)? Rope { get; private set; }

    /// <summary>Client: this player is on a guide's rope, who finds the way: no hidden crevasse opens under them.</summary>
    public bool Guided => Rope is { Host: 0 };

    private void RefreshRope()
    {
        var q = _adventure.Mine.Get(QuestsProgress.Section);
        string? mission = null;
        long host = 0;
        int step = 0;
        if (_adventure.Quests.RunningStory(q) is { } running && q.Active.TryGetValue(running, out var state)) (mission, step) = (running, state.Step);
        else if (q.Joined is { } j) (mission, host, step) = (j.Mission, j.Host, j.Step);
        Rope = null;
        if (mission == null || !On || _adventure.Quests.Resolve(mission)?.Story is not { } story) return;
        foreach (var r in story.Ropes)
            if (r.On(step)) Rope = (host, r.Cast);
    }
}
