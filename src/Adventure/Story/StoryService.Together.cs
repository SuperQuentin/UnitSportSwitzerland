using Godot;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// "Go on together" (#2949): two of a party who each run an attempt at the same mission, and are near each other. The one who is no
/// further is asked once, by the invite card (keyboard, pad, VR), to put their own aside and help on the other's, with full credit at its
/// end. Nothing changes without a yes. Their own (<see cref="QuestsProgress.Aside"/>, saved) comes back at its checkpoint when the friend's
/// ends without the mission done, when they leave the party, or after a disconnect (<see cref="TakeUpAside"/>). Rules: <see cref="StoryRules.OffersTogether"/>, <see cref="StoryRules.GivesUp"/>.
/// </summary>
public partial class StoryService
{
    public const string TogetherKind = "storytogether";

    /// <summary>The open offers: the invite's key -> who is asked, whose attempt they would join, and the two attempts it was about.</summary>
    private readonly Dictionary<long, (long Peer, long Host, long Own, long Theirs)> _together = new();
    /// <summary>The pairs of attempts asked about, and not answered yet, or answered with a no or not at all: the lower id first.</summary>
    private readonly HashSet<(long, long)> _togetherAsked = new();

    private static (long, long) Ordered(long a, long b) => a < b ? (a, b) : (b, a);

    private void RegisterTogether(Net.InviteService invites) => invites.Register(new Net.InviteKind
    {
        Id = TogetherKind, Label = "Story", Seconds = StoryRules.TogetherAskSeconds, TellAccepted = false,
        Accept = (peer, invite) => GoOnTogether(peer, invite.Key),
        Declined = (_, invite) => _together.Remove(invite.Key),
        Lapsed = invite => _together.Remove(invite.Key),
    });

    /// <summary>A party member near this attempt's host runs the same mission and is no further: they are asked, once.</summary>
    private void OfferTogether(Attempt a, QuestDef def, GlobalPos? hostAt)
    {
        if (hostAt is not { } hpos || Net.InviteService.Server is not { } invites || PartyOf?.Invoke(a.Host) is not { } party) return;
        foreach (long m in party)
        {
            if (m == a.Host || m <= 0 || !_byHost.TryGetValue(m, out var own)) continue;
            double d = _adventure.PositionOf?.Invoke(m) is { } at ? at.HorizontalDistanceTo(hpos) : double.PositiveInfinity;
            if (!StoryRules.OffersTogether(own.Mission == a.Mission, _adventure.Active(m) && _adventure.Active(a.Host), d)) continue;
            if (!StoryRules.GivesUp(own.State, a.State, m, a.Host)) continue;
            // not over a talk or a cutscene of theirs (nor in the moment between the two): when it is over
            if (own.Show != null || own.Run != null || own.State.Step < def.Steps.Length && def.Steps[own.State.Step] is CutsceneStep) continue;
            if (HasWalkedAway(a, def) || !_togetherAsked.Add(Ordered(own.Id, a.Id))) continue;
            long key = _nextAsk++;
            _together[key] = (m, a.Host, own.Id, a.Id);
            string sent = invites.Send(TogetherKind, 0, m, $"Go on with {NameOf?.Invoke(a.Host) ?? "your friend"} on \"{def.Title}\"?",
                "Your own attempt is put aside. It counts for you in full, with their choices.", out var invite, key);
            if (invite != null) continue;
            _together.Remove(key);
            GD.Print($"[story] could not ask {m} to go on together: {sent}");
        }
    }

    private string GoOnTogether(long peer, long key)
    {
        if (!_together.Remove(key, out var ask) || ask.Peer != peer) return "That question is over.";
        // whatever comes of it, it may be asked again: only a no and a lapse are kept
        _togetherAsked.Remove(Ordered(ask.Own, ask.Theirs));
        if (!_byHost.TryGetValue(peer, out var own) || own.Id != ask.Own || !_byHost.TryGetValue(ask.Host, out var a) || a.Id != ask.Theirs
            || PartyOf?.Invoke(peer)?.Contains(ask.Host) != true || !_adventure.Active(peer) || !_adventure.Active(ask.Host)
            || _adventure.Progress(peer) is not { } p || _adventure.Quests.Resolve(a.Mission) is not { } def) return "Not any more.";
        string host = NameOf?.Invoke(a.Host) ?? "your friend";
        if (HasWalkedAway(a, def)) return $"{host} has walked away from the story: you go on with your own.";
        // an old photo of theirs the server has taken counts first: it may put them further
        SettlePhoto(own);
        if (!Current(own)) return "You have just finished it yourself.";
        if (!StoryRules.GivesUp(own.State, a.State, peer, a.Host))
            return $"You are further than {host} by now: they are asked instead.";   // at the next look
        double d = _adventure.PositionOf?.Invoke(peer) is { } at && _adventure.PositionOf.Invoke(a.Host) is { } h ? at.HorizontalDistanceTo(h) : double.PositiveInfinity;
        if (d > StoryRules.StayM)
            return $"You are too far from {host} now. Meet again to go on together.";
        string me = NameOf?.Invoke(peer) ?? "Your friend";
        foreach (long m in own.Members) Tell(m, $"{me} goes on with {host}: stay near them to help.");
        GiveUp(own, aside: true);
        TakeIn(a, peer, p, def);
        Tell(a.Host, $"{me} goes on with you: {def.Title}.");
        return "Your own attempt is put aside. It comes back if theirs ends early.";
    }

    /// <summary>The attempt's host has chosen the ending that stops the story (now, or before it was opened again): nobody is asked into it.</summary>
    private bool HasWalkedAway(Attempt a, QuestDef def) => _adventure.Progress(a.Host) is { } hp && _adventure.Quests.ChainOf(def) is { } chain
        && StoryRules.WalksAway(chain, StoryRules.HandedOn(def, hp.Get(QuestsProgress.Section), a.State.Set));

    /// <summary>Told that their own attempt waits in its area.</summary>
    private readonly HashSet<long> _toldAside = new();

    /// <summary>
    /// A peer with no story mission and helping on none: the attempt they put aside runs again. Seen here, from the state alone, so it
    /// holds however the friend's ended: abandoned, out of its area, the friend gone, the party left, this player back after a disconnect.
    /// </summary>
    private bool TakeUpAside(long peer, PlayerProgress p, QuestsProgress q)
    {
        if (q.Aside is not { } aside || _adventure.Quests.Resolve(aside.Mission) is not { Story: { } story } def || !_adventure.Quests.Playable(def)) return false;
        bool? inside = story.Area is { } area ? _adventure.PositionOf?.Invoke(peer) is { } at && Within(at, area, 0) : null;
        bool behind = LeftBehind(peer, aside.Mission);
        if (StoryRules.AsideWaits(behind, inside))
        {
            if (!behind && _toldAside.Add(peer)) Tell(peer, $"Your own attempt at {def.Title} waits for you where it was: go back there to go on.");
            return false;
        }
        _toldAside.Remove(peer);
        bool runs = _adventure.Quests.TakeUp(q, Now);
        p.Touch(QuestsProgress.Section);
        if (!runs) return false;
        GD.Print($"[story] {Short(p.Key)} goes on with their own {aside.Mission}, step {aside.State.Step + 1}");
        Tell(peer, $"Your own attempt goes on, from its last checkpoint: {def.Title}.");
        if (q.Active.TryGetValue(aside.Mission, out var state)) Open(peer, aside.Mission, state);
        else Finished(peer, def);
        return true;
    }

    /// <summary>A party member's attempt at this mission runs on and got too far from this peer: back near them, they help again.</summary>
    private bool LeftBehind(long peer, string mission)
    {
        if (PartyOf?.Invoke(peer) is not { } party) return false;
        foreach (long m in party)
            if (_byHost.TryGetValue(m, out var a) && a.Mission == mission && a.Behind.Contains(peer) && _adventure.Active(m)) return true;
        return false;
    }

    /// <summary>An attempt closes: the offers about it are void.</summary>
    private void DropTogether(Attempt a)
    {
        if (_together.Count == 0) return;
        foreach (var (key, ask) in _together.ToList())
        {
            if (ask.Own != a.Id && ask.Theirs != a.Id) continue;
            _together.Remove(key);
            _togetherAsked.Remove(Ordered(ask.Own, ask.Theirs));   // unanswered: open again (after a match), it may be asked again
            Net.InviteService.Server?.Withdraw(TogetherKind, key);
        }
    }
}
