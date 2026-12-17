using Godot;
using UnitSport.Net;

namespace UnitSport.PaintArena;

/// <summary>The client's half (#2408 step 9): the list of games the server sends, which one is this player's, and what the Activities tab reads.</summary>
public partial class PaintManager
{
    /// <summary>The client's node, for the Activities tab and the probes.</summary>
    public static PaintManager? Instance { get; private set; }

    /// <summary>Raised on a client after the games changed.</summary>
    public event Action? StateChanged;

    private List<PaintMatchState> _all = new();
    /// <summary>Every game on the server.</summary>
    public IReadOnlyList<PaintMatchState> Games => _all;
    /// <summary>The game this player is in (lobby or running), else null.</summary>
    public PaintMatchState? Mine { get; private set; }
    public PaintMember? MyEntry { get; private set; }
    /// <summary>The server runs the match (<c>--paintmatch</c>); false until it said so.</summary>
    public bool Enabled { get; private set; }
    public long Me => Multiplayer.MultiplayerPeer != null ? Multiplayer.GetUniqueId() : 1;

    public static PaintManager CreateClient() => new() { Name = NodeName };

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SetGames(string json, bool enabled)
    {
        if (_server) return;
        if (enabled && !Enabled) ArenaLayout.Prebuild();   // the arena is built off the main thread now, not in the frame the countdown starts
        Enabled = enabled;
        Apply(PaintLobbies.FromListJson(json));
    }

    /// <summary>Takes a new list of games (from the server, or a probe's own).</summary>
    public void Apply(List<PaintMatchState> games)
    {
        var before = Mine;
        _all = games;
        Mine = null;
        MyEntry = null;
        long me = Me;
        foreach (var g in _all)
            if (g.Find(me) is { Present: true } e) { Mine = g; MyEntry = e; break; }
        if (Mine?.Phase != before?.Phase || Mine?.Id != before?.Id || Mine?.Opener != before?.Opener)
            GD.Print($"[paint] here: {(Mine == null ? "in no game" : $"game {Mine.Id} {Mine.Phase}, opener {(Mine.Opener == me ? "me" : "other")}, {Mine.PresentCount} players, team {MyEntry!.Team}")} ({_all.Count} game(s) told)");
        StateChanged?.Invoke();
    }
}
