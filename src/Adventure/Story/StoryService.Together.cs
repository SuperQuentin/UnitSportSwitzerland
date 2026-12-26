using Godot;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// "Go on together" (#2949): two of a party who each run an attempt at the same mission, and are near each other. The one who is no
/// further is asked once, by the invite card (keyboard, pad, VR), to give up their own and help on the other's, with full credit at its
/// end. Nothing changes without a yes. Rules: <see cref="StoryRules.OffersTogether"/>, <see cref="StoryRules.GivesUp"/>.
/// </summary>
public partial class StoryService
{
    public const string TogetherKind = "storytogether";

    /// <summary>The open offers: the invite's key -> who is asked, whose attempt they would join, and the two attempts it was about.</summary>
    private readonly Dictionary<long, (long Peer, long Host, long Own, long Theirs)> _together = new();
    /// <summary>The pairs of attempts asked about already, whatever the answer: the lower id first.</summary>
    private readonly HashSet<(long, long)> _togetherAsked = new();

    private static (long, long) Pair(Attempt a, Attempt b) => a.Id < b.Id ? (a.Id, b.Id) : (b.Id, a.Id);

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
            // not over a talk or a cutscene of theirs: when it is over
            if (own.Show != null || own.Run != null || !_togetherAsked.Add(Pair(own, a))) continue;
            long key = _nextAsk++;
            _together[key] = (m, a.Host, own.Id, a.Id);
            string sent = invites.Send(TogetherKind, 0, m, $"Go on with {NameOf?.Invoke(a.Host) ?? "your friend"} on \"{def.Title}\"?",
                "You give up your own attempt and join theirs. It counts for you in full.", out var invite, key);
            if (invite != null) continue;
            _together.Remove(key);
            GD.Print($"[story] could not ask {m} to go on together: {sent}");
        }
    }

    private string GoOnTogether(long peer, long key)
    {
        if (!_together.Remove(key, out var ask) || ask.Peer != peer) return "That question is over.";
        if (!_byHost.TryGetValue(peer, out var own) || own.Id != ask.Own || !_byHost.TryGetValue(ask.Host, out var a) || a.Id != ask.Theirs
            || PartyOf?.Invoke(peer)?.Contains(ask.Host) != true || !_adventure.Active(peer) || !_adventure.Active(ask.Host)
            || _adventure.Progress(peer) is not { } p || _adventure.Quests.Resolve(a.Mission) is not { } def) return "Not any more.";
        string host = NameOf?.Invoke(a.Host) ?? "your friend";
        if (!StoryRules.GivesUp(own.State, a.State, peer, a.Host))
        {
            // the asked one has gone further since: the other is asked at the next look
            _togetherAsked.Remove(Pair(own, a));
            return $"You are further than {host} by now: they are asked instead.";
        }
        double d = _adventure.PositionOf?.Invoke(peer) is { } at && _adventure.PositionOf.Invoke(a.Host) is { } h ? at.HorizontalDistanceTo(h) : double.PositiveInfinity;
        if (d > StoryRules.StayM)
        {
            _togetherAsked.Remove(Pair(own, a));
            return $"You are too far from {host} now. Meet again to go on together.";
        }
        SettlePhoto(own);
        if (!Current(own)) return "You have just finished it yourself.";
        string me = NameOf?.Invoke(peer) ?? "Your friend";
        foreach (long m in own.Members) Tell(m, $"{me} goes on with {host}: stay near them to help.");
        GiveUp(own);
        TakeIn(a, peer, p, def);
        Tell(a.Host, $"{me} goes on with you: {def.Title}.");
        return "Your own attempt is given up.";
    }

    /// <summary>An attempt closes: the offers about it are void.</summary>
    private void DropTogether(Attempt a)
    {
        if (_together.Count == 0) return;
        foreach (var (key, ask) in _together.ToList())
        {
            if (ask.Own != a.Id && ask.Theirs != a.Id) continue;
            _together.Remove(key);
            Net.InviteService.Server?.Withdraw(TogetherKind, key);
        }
    }
}
