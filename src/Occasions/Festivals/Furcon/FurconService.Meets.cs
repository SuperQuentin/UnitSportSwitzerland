using Godot;
using UnitSport.Adventure;
using UnitSport.Core;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>The meet board as a peer shows it: the open meets, one row each (arrays kept parallel), with this peer's own relation to each (1 = owner, 2 = joined).</summary>
public sealed record MeetView(int[] Ids, long[] Owners, string[] Names, int[] Themes, int[] Places, float[] Starts, int[] Counts, int[] Flags)
{
    public static readonly MeetView Empty = new([], [], [], [], [], [], [], []);

    public int Count => Ids.Length;

    public string TitleOf(int i) => MeetRules.Title(Themes[i], Places[i]);

    /// <summary>The index of the meet this peer opened, or -1.</summary>
    public int Mine => Array.FindIndex(Flags, f => (f & 1) != 0);

    public bool Joined(int i) => (Flags[i] & 2) != 0;
}

/// <summary>
/// The meet board (#2342, phase 5, <c>festival-furcon.md</c> "Dealers and meets (phase 5)"): a player opens a meet from fixed lists (<see cref="MeetRules"/>:
/// a species or theme, one of the convention's places, a start a few sky hours ahead), others join. The authority holds the <see cref="MeetBoard"/> (pure,
/// tested): at most six open at once, one per player, each lapses after fifteen real minutes, a meet closes when its owner leaves or the convention ends;
/// a human opens or joins only on the site. No player text travels: every choice is an index. The board is told to every adventuring peer on change (one
/// message with that peer's own flags); a bot may join (<see cref="ServeJoinMeet"/>) and never opens one.
/// <para>
/// <b>The invite service was not used</b>: an invite is a one-to-one or one-to-everyone ask that is answered once and gone, capped at eight a sender, with
/// no list to look at; a meet is a standing entry anyone reads and joins. The board is its own small state.
/// </para>
/// </summary>
public partial class FurconService
{
    public const int MeetOpen = 1, MeetJoin = 2, MeetLeave = 3, MeetCancel = 4;

    private readonly MeetBoard _meets = new();
    private int _meetOpened;

    /// <summary>The meet board as this peer has it.</summary>
    public MeetView Meets { get; private set; } = MeetView.Empty;

    /// <summary>Raised when <see cref="Meets"/> changes.</summary>
    public event Action? MeetsChanged;

    /// <summary>Messages received about the board (checks).</summary>
    public int MeetMessages { get; private set; }

    /// <summary>Authority: the board (checks).</summary>
    public MeetBoard Board => _meets;

    /// <summary>Authority: meets opened since start (checks).</summary>
    public int MeetsOpened => _meetOpened;

    /// <summary>Whether a peer is at the convention: inside its buildings, or within the site's radius.</summary>
    private bool OnSite(long peer) =>
        FurconInteriors.Where(peer) != null || Site is { } site && _adventure.PositionOf?.Invoke(peer) is { } at && site.DistanceTo(at) <= site.RadiusM;

    /// <summary>Authority: a visitor on the site opens a meet from the lists. Null when it is on the board, else why not.</summary>
    public string? ServeOpenMeet(long peer, int theme, int place, int start)
    {
        if (!Authority) return "Not here.";
        if (Running == null || !State.On) return "The convention is not on.";
        if (peer <= 0 || IsBotPeer(peer)) return "Only a visitor opens a meet.";
        if (!DenAllowed(peer)) return "Slow down.";
        if (!_adventure.Active(peer)) return "No adventuring now.";
        if (!OnSite(peer)) return $"Come to {FurconBrand.Name} to open a meet.";
        double hour = (Hour ?? _festivals.Hour)();
        string? why = _meets.Open(peer, NameFor(peer), theme, place, start, hour, GameClock.Now, out var meet);
        if (why != null) return why;
        _meetOpened++;
        GD.Print($"[furcon] meet #{meet!.Id}: {meet.OwnerName} opens \"{MeetRules.Title(meet.Theme, meet.Place)}\" at {MeetRules.Clock(meet.StartHour)}");
        SendMeets();
        return null;
    }

    /// <summary>Authority: a visitor on the site, or a bot, joins an open meet. Null when joined, else why not.</summary>
    public string? ServeJoinMeet(long peer, int id)
    {
        if (!Authority) return "Not here.";
        if (Running == null || !State.On) return "The convention is not on.";
        bool bot = IsBotPeer(peer);
        if (!bot && (peer <= 0 || !DenAllowed(peer))) return peer <= 0 ? "No one there." : "Slow down.";
        if (!bot && !_adventure.Active(peer)) return "No adventuring now.";
        if (!bot && !OnSite(peer)) return $"Come to {FurconBrand.Name} to join a meet.";
        string? why = _meets.Join(peer, id);
        if (why != null) return why;
        if (_meets.Find(id) is { } m)
        {
            GD.Print($"[furcon] meet #{id}: peer {peer}{(bot ? " (bot)" : "")} joins ({m.Attending} going)");
            if (!bot) Say(m.Owner, $"{NameFor(peer)} is coming to your meet.");
        }
        SendMeets();
        return null;
    }

    /// <summary>Authority: a peer leaves a meet it joined.</summary>
    public string? ServeLeaveMeet(long peer, int id)
    {
        if (!Authority) return "Not here.";
        string? why = _meets.Leave(peer, id);
        if (why == null) SendMeets();
        return why;
    }

    /// <summary>Authority: the owner cancels theirs.</summary>
    public string? ServeCancelMeet(long peer)
    {
        if (!Authority) return "Not here.";
        string? why = _meets.Cancel(peer);
        if (why == null)
        {
            GD.Print($"[furcon] meet: peer {peer} cancels theirs");
            SendMeets();
        }
        return why;
    }

    /// <summary>Authority: a meet whose owner or a human guest has gone is closed or left (checked once a second). True if anything changed.</summary>
    private bool MeetsPeerCheck()
    {
        bool any = false;
        foreach (var m in _meets.All.ToArray())
        {
            if (!_adventure.Active(m.Owner)) { _meets.PeerLeft(m.Owner); any = true; continue; }
            foreach (long g in m.Joined.ToArray())
                if (g > 0 ? !_adventure.Active(g) : BodyOf?.Invoke(g) is not { } b || !GodotObject.IsInstanceValid(b))
                {
                    m.Joined.Remove(g);
                    any = true;
                }
        }
        return any;
    }

    // ---- the tells ---------------------------------------------------------------------------------------

    private MeetView MeetViewFor(long peer)
    {
        var all = _meets.All;
        return new MeetView(all.Select(m => m.Id).ToArray(), all.Select(m => m.Owner).ToArray(), all.Select(m => m.OwnerName).ToArray(),
            all.Select(m => m.Theme).ToArray(), all.Select(m => m.Place).ToArray(), all.Select(m => (float)m.StartHour).ToArray(),
            all.Select(m => m.Attending).ToArray(), all.Select(m => (m.Owner == peer ? 1 : 0) | (m.Joined.Contains(peer) ? 2 : 0)).ToArray());
    }

    private void SendMeets()
    {
        if (!_networked) { ApplyMeets(MeetViewFor(AdventureService.LocalPeer)); return; }
        if (Multiplayer.MultiplayerPeer == null) return;
        foreach (long peer in _adventure.Peers) SendMeetsTo(peer);
    }

    private void SendMeetsTo(long peer)
    {
        if (!_networked || peer <= 0 || Multiplayer.MultiplayerPeer == null || !Multiplayer.GetPeers().Contains((int)peer)) return;
        var v = MeetViewFor(peer);
        RpcId(peer, MethodName.TellMeets, v.Ids, v.Owners, v.Names, v.Themes, v.Places, v.Starts, v.Counts, v.Flags);
        Sent++;
    }

    private void ApplyMeets(MeetView v)
    {
        Meets = v;
        MeetMessages++;
        MeetsChanged?.Invoke();
    }

    /// <summary>Server → client: the board, one message a change, with this peer's flags (1 = its own meet, 2 = joined).</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellMeets(int[] ids, long[] owners, string[] names, int[] themes, int[] places, float[] starts, int[] counts, int[] flags)
    {
        int n = ids.Length;
        if (n > MeetRules.MaxOpen || owners.Length != n || names.Length != n || themes.Length != n || places.Length != n || starts.Length != n || counts.Length != n || flags.Length != n) return;
        for (int i = 0; i < n; i++)
            if (MeetRules.OpenProblem(themes[i], places[i], 0) != null || names[i].Length > 40) return;
        ApplyMeets(new MeetView(ids, owners, names, themes, places, starts, counts, flags));
    }

    // ---- the request -------------------------------------------------------------------------------------

    /// <summary>Client: one request of the board (<see cref="MeetOpen"/> a = theme, b = place, c = start choice; <see cref="MeetJoin"/> / <see cref="MeetLeave"/> a = meet; <see cref="MeetCancel"/>). The answer is a toast.</summary>
    public void AskMeet(int op, int a = 0, int b = 0, int c = 0)
    {
        if (Authority)
        {
            string? why = ServeMeet(AdventureService.LocalPeer, op, a, b, c);
            if (why != null) Toast?.Invoke(why);
            return;
        }
        RpcId(1, MethodName.AskMeetRpc, op, a, b, c);
    }

    private string? ServeMeet(long peer, int op, int a, int b, int c) => op switch
    {
        MeetOpen => ServeOpenMeet(peer, a, b, c),
        MeetJoin => ServeJoinMeet(peer, a),
        MeetLeave => ServeLeaveMeet(peer, a),
        MeetCancel => ServeCancelMeet(peer),
        _ => "Unknown request.",
    };

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskMeetRpc(int op, int a, int b, int c)
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (ServeMeet(peer, op, a, b, c) is { } why) Say(peer, why);
    }
}
