using Godot;
using UnitSport.Net;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The cutscene's half of the story service (#2622, <c>docs/notes/adventure/story-cutscenes.md</c>): everyone in the attempt starts
/// together. Each client says when its place is loaded (<see cref="AskCutReady"/>); the server tells them all when it starts, on the
/// shared simulated clock (<see cref="CutGoes"/>), by the rules of <see cref="CutStart"/>. Only the players there at the start are
/// waited for at the end, and never past the cutscene's length and a grace: who joins later sees the rest, and a frozen or
/// lost peer holds nobody.
/// </summary>
public partial class StoryService
{
    /// <summary>One showing of a cutscene step of an attempt: its try, who has it loaded, when it went.</summary>
    private sealed class Showing
    {
        public (int Step, int Tries) At;
        public string Cutscene = "";
        public double Seconds;
        public readonly HashSet<long> Ready = new();
        public double FirstReadyAt = double.NaN;
        /// <summary>When it started, simulated seconds; NaN before.</summary>
        public double WentAt = double.NaN;
        /// <summary>Who was in the attempt when it started, the host first: who plays "you" and "friend1", and who is waited for.</summary>
        public long[] Players = [];
        public bool Gone => !double.IsNaN(WentAt);
    }

    // ---- server -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A player of the attempt has the cutscene of this step and try loaded, or wants it as it is (a client without a player for
    /// it, a companion). Null when accepted, else why not (late: its attempt has moved on).
    /// </summary>
    public string? CutReady(long peer, string missionId, int step, int tries)
    {
        if (!Authority) return "Not here.";
        if (Attending(peer, missionId) is not { } a || a.Mission != missionId || a.State.Step != step || a.State.Tries != tries) return "That part of the story is over.";
        if (ShowingOf(a) is not { } show) return "No cutscene now.";
        if (show.Ready.Count == 0) show.FirstReadyAt = ClockSync.SimNow;
        show.Ready.Add(peer);
        if (show.Gone) SendGo(peer, a, show);   // late: it joins where the others are
        else WatchCutscene(a);
        return null;
    }

    /// <summary>The showing of the attempt's cutscene step, made on its first use in this try; null on another step.</summary>
    private Showing? ShowingOf(Attempt a)
    {
        if (_adventure.Quests.Resolve(a.Mission) is not { } def || a.State.Step >= def.Steps.Length || def.Steps[a.State.Step] is not CutsceneStep cut) return a.Show = null;
        if (a.Show is { } on && on.At == (a.State.Step, a.State.Tries)) return on;
        a.CutDone.Clear();
        return a.Show = new Showing { At = (a.State.Step, a.State.Tries), Cutscene = cut.Cutscene, Seconds = StoryCutscenes.Get(cut.Cutscene)?.Seconds ?? 0 };
    }

    /// <summary>The 2 Hz watch and each answer: starts the cutscene when it is time, and ends it when everyone is done or it has run out.</summary>
    private void WatchCutscene(Attempt a)
    {
        if (ShowingOf(a) is not { } show) return;
        double now = ClockSync.SimNow;
        if (!show.Gone)
        {
            int waiting = 0;
            FillPlayers(a);
            foreach (long p in _players) if (_adventure.Progress(p) != null) waiting++;
            if (!CutStart.Goes(show.Ready.Count, waiting, show.FirstReadyAt, now)) return;
            show.WentAt = now + CutStart.LeadSeconds;
            show.Players = [.. _players];
            GD.Print($"[story] cutscene {show.Cutscene} of {a.Mission} starts for {show.Players.Length} ({show.Ready.Count} ready)");
            foreach (long p in show.Players) if (show.Ready.Contains(p)) SendGo(p, a, show);
            return;
        }
        bool late = StoryCutscenePlayer.Instance is not { HeldAt: not null } && CutStart.Over(show.WentAt + (StoryCutscenePlayer.Instance?.HeldFor ?? 0), show.Seconds, now);
        if (!late && !CutsceneOver(a, show)) return;
        if (late) GD.Print($"[story] cutscene {show.Cutscene} of {a.Mission} ran out: on without waiting any longer");
        if (_adventure.Progress(a.Host) is not { } hp) return;
        a.Show = null;
        _adventure.Events.Raise(new CutsceneDone(a.Host, hp.Key, show.Cutscene));
    }

    /// <summary>Everyone who was there at its start, and still is, has seen or skipped it.</summary>
    private bool CutsceneOver(Attempt a, Showing show)
    {
        foreach (long p in show.Players)
            if (!a.CutDone.Contains(p) && (p == a.Host || a.Members.Contains(p)) && _adventure.Progress(p) != null) return false;
        return true;
    }

    /// <summary>A player is done with the cutscene (it ended, or was skipped): counted for this try only, once it has said it was ready.</summary>
    private string? CutSeen(long peer, Attempt a)
    {
        // said before the attempt went back to its checkpoint: this try's is still to come
        if (ShowingOf(a) is not { } show || !show.Ready.Contains(peer)) return "That showing is over.";
        a.CutDone.Add(peer);
        WatchCutscene(a);
        return null;
    }

    private void SendGo(long peer, Attempt a, Showing show)
    {
        if (Connected(peer)) RpcId(peer, MethodName.CutGo, a.Mission, show.At.Step, show.At.Tries, show.WentAt, show.Players);
        else if (!_networked && peer == AdventureService.LocalPeer) CutGo(a.Mission, show.At.Step, show.At.Tries, show.WentAt, show.Players);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestCutReady(string missionId, int step, int tries) { if (_server) CutReady(Multiplayer.GetRemoteSenderId(), missionId, step, tries); }

    // ---- client -------------------------------------------------------------------------------------------------

    /// <summary>Client: a cutscene starts (mission, step, try, when on <see cref="ClockSync.SimNow"/>, its players with the host first).</summary>
    public event Action<string, int, int, double, long[]>? CutGoes;

    /// <summary>Client: this player has the cutscene's place loaded.</summary>
    public void AskCutReady(StoryCue cue)
    {
        if (Authority) CutReady(AdventureService.LocalPeer, cue.Mission.Id, cue.StepIndex, cue.Tries);
        else RpcId(1, MethodName.RequestCutReady, cue.Mission.Id, cue.StepIndex, cue.Tries);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void CutGo(string missionId, int step, int tries, double at, long[] players) => CutGoes?.Invoke(missionId, step, tries, at, players);

    /// <summary>No cutscene player here (a run without it): over at once.</summary>
    private void StubCutscene(StoryCue cue)
    {
        GD.Print($"[story] cutscene {((CutsceneStep)cue.Step).Cutscene}: no player here, done");
        AskCutReady(cue);
        cue.Done();
    }
}
