using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace UnitSport.PaintArena;

// Plain C#, no Godot: linked into the unit tests (PaintLobbyTests; docs/notes/combat/paint-lobby.md).

/// <summary>
/// The server's games of the paint arena (#2408 phase 2, step 9): every <see cref="PaintMatchState"/> a server runs at once, and the
/// rules of <c>/paint open | join [id] | start | leave | team a|b | list</c>. The node (<c>PaintManager</c>) only asks it
/// and sends what it holds; every phase follows the <c>now</c> stamps it is given (<c>ClockSync.SimNow</c>), never a clock of its own.
/// Until the arena is built (step 10) the phases run with nobody moved: the Reveal is concluded at 0 : 0.
/// </summary>
public sealed class PaintLobbies
{
    public const int MaxGames = 4;
    /// <summary>A peer's burst of commands, and how many it earns a second.</summary>
    public const double BurstCommands = 6, CommandsPerSecond = 3;
    public const int MaxNameLength = 32;

    private readonly List<PaintMatchState> _games = new();
    private readonly Dictionary<long, (double At, double Tokens)> _buckets = new();
    private int _nextId = 1;

    /// <summary>The least players a game starts with (<c>--paintmin n</c>).</summary>
    public int MinPlayers { get; set; } = DefaultMin;
    public const int DefaultMin = 2;

    /// <summary>What a newly opened game starts with: bots in the empty seats or not, and how well they play (#2590).</summary>
    public bool Bots { get; set; }
    public UnitSport.Bots.BotDifficulty Skill { get; set; } = UnitSport.Bots.BotDifficulty.Normal;

    /// <summary>Why <paramref name="peer"/> may not enter a game now (a rider, in another mode), or null. Asked on open and join.</summary>
    public Func<long, string?> Barred { get; set; } = _ => null;

    public IReadOnlyList<PaintMatchState> Games => _games;

    /// <summary>The cells each team holds when a game's Reveal starts; null: the arena is not built (a plain lobby check), a draw 0 : 0.</summary>
    public Func<PaintMatchState, (int A, int B)>? Counts { get; set; }

    /// <summary>Each player's tally when a game's Reveal starts (null: none, the results show zeros).</summary>
    public Func<PaintMatchState, PaintPlayerStat[]?>? Stats { get; set; }

    /// <summary>A line for everyone ("A opened a paint match"), set by an open or a join; the node takes it.</summary>
    public string? Announcement { get; set; }

    /// <summary>True when a state a client shows changed since the last <see cref="TakeChanged"/>.</summary>
    private bool _changed;
    public bool TakeChanged()
    {
        bool c = _changed;
        _changed = false;
        return c;
    }

    public PaintMatchState? GameOf(long peer) => _games.FirstOrDefault(g => g.Find(peer) is { Present: true });

    /// <summary>Whether a peer is an entrant of a lobby or a game, until it leaves.</summary>
    public bool Has(long peer) => GameOf(peer) != null;

    /// <summary>
    /// A token bucket per peer: <see cref="BurstCommands"/> at once, <see cref="CommandsPerSecond"/> after. A peer's later request is
    /// dropped without a reply, so a flood cannot make the server answer it.
    /// </summary>
    public bool Allow(long peer, double now)
    {
        var (at, tokens) = _buckets.TryGetValue(peer, out var b) ? b : (now, BurstCommands);
        tokens = Math.Min(BurstCommands, tokens + Math.Max(0, now - at) * CommandsPerSecond);
        if (tokens < 1) { _buckets[peer] = (now, tokens); return false; }
        _buckets[peer] = (now, tokens - 1);
        if (_buckets.Count > 256) _buckets.Clear();
        return true;
    }

    /// <summary>
    /// One <c>/paint</c> line (<paramref name="args"/> without the verb's slash) from <paramref name="peer"/>: the private reply, or null when
    /// the peer is over its rate. <paramref name="party"/> is the sender's party id (0: none), which keeps friends on one team.
    /// </summary>
    public string? Command(long peer, string name, int party, string args, double now, bool admin = false)
    {
        if (!Allow(peer, now)) return null;
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string verb = words.Length > 0 ? words[0].ToLowerInvariant() : "list";
        name = name.Length > MaxNameLength ? name[..MaxNameLength] : name;
        switch (verb)
        {
            case "list": return List();
            case "open": return Open(peer, name, party, now);
            case "join": return Join(peer, name, party, words.Length > 1 && int.TryParse(words[1], out int id) ? id : 0, now);
            case "start": return Start(peer, now);
            case "leave": return Leave(peer, now);
            case "team": return Team(peer, words.Length > 1 ? words[1] : "");
            case "bots": return SetBots(peer, words.Length > 1 ? words[1] : "", admin);
            default: return Usage;
        }
    }

    public const string Usage = "Usage: /paint open | join [id] | start | leave | team a|b | bots on|off|easy|normal|hard | invite <player> | list";

    /// <summary>
    /// <c>/paint bots …</c>: the opener sets their game's bots in the lobby, an admin any game they are in; an admin in no game sets what new
    /// games start with. With no word it says how they are set.
    /// </summary>
    public string SetBots(long peer, string word, bool admin)
    {
        var g = GameOf(peer);
        bool on = g?.Bots ?? Bots;
        var skill = g?.Skill ?? Skill;
        if (word.Length == 0) return on ? $"Bots are on ({skill.ToString().ToLowerInvariant()})." : "Bots are off.";
        if (g == null && !admin) return "You are in no paint match.";
        if (g != null && g.Opener != peer && !admin) return "The opener or an admin sets the bots.";
        if (g != null && g.Phase != PaintPhase.Lobby) return "The bots are set in the lobby.";
        switch (word.ToLowerInvariant())
        {
            case "on": on = true; break;
            case "off": on = false; break;
            default:
                if (UnitSport.Bots.BotProfile.ParseDifficulty(word) is not { } d) return "Bots on, off, easy, normal or hard.";
                on = true;
                skill = d;
                break;
        }
        if (g != null) { g.Bots = on; g.Skill = skill; _changed = true; }
        else { Bots = on; Skill = skill; }
        return (g == null ? "New games: " : "") + (on ? $"bots on ({skill.ToString().ToLowerInvariant()})." : "bots off.");
    }

    private string List() => _games.Count == 0
        ? "No paint match. /paint open starts one."
        : "Paint arena:\n" + string.Join("\n", _games.Select(g =>
            $"#{g.Id}: {g.Phase.ToString().ToLowerInvariant()}, {g.PresentCount} players ({g.Count(PaintTeam.A)} : {g.Count(PaintTeam.B)})"));

    public string Open(long peer, string name, int party, double now)
    {
        if (GameOf(peer) != null) return "You are in a paint match already (/paint leave first).";
        if (Barred(peer) is { } why) return why;
        if (_games.Any(g => g.Opener == peer && g.Phase != PaintPhase.Closed)) return "You have a match open already.";
        if (_games.Count >= MaxGames) return $"This server runs {MaxGames} paint matches already.";
        var game = new PaintMatchState(_nextId++, peer, now) { MinPlayers = MinPlayers, Bots = Bots, Skill = Skill };
        game.Join(peer, name, party, now);
        _games.Add(game);
        _changed = true;
        Announcement = $"{name} opened a paint match (#{game.Id}). /paint join {game.Id}";
        return $"Paint match #{game.Id} open. Start it when your friends are in (/paint start).";
    }

    public string Join(long peer, string name, int party, int id, double now)
    {
        if (GameOf(peer) is { } mine) return mine.Id == id || id == 0 ? "You are in already." : "You are in another match (/paint leave first).";
        if (Barred(peer) is { } why) return why;
        PaintMatchState? game = id > 0 ? _games.FirstOrDefault(g => g.Id == id) : _games.FirstOrDefault(g => g.Phase == PaintPhase.Lobby && g.HumanCount < PaintMatchState.MaxPlayers);
        if (game == null) return id > 0 ? $"No paint match #{id}." : "No paint match is open: /paint open starts one.";
        switch (game.Join(peer, name, party, now))
        {
            case PaintJoin.Joined:
                _changed = true;
                Announcement = $"{name} joined paint match #{game.Id} ({game.PresentCount}).";
                return $"You are in match #{game.Id}, team {game.Find(peer)!.Team}. The opener starts it.";
            case PaintJoin.Full: return "That match is full.";
            case PaintJoin.NotNow: return "That match is under way: join the next one.";
            default: return "You are in already.";
        }
    }

    public string Start(long peer, double now)
    {
        if (GameOf(peer) is not { } g) return "You are in no paint match.";
        if (g.Opener != peer) return "The opener starts the match.";
        if (g.Phase != PaintPhase.Lobby) return "It has started.";
        if (g.HumanCount < g.Needed) return $"At least {g.Needed} players.";
        if (!g.Start(peer, now)) return "It cannot start now.";
        _changed = true;
        return "Starting.";
    }

    public string Leave(long peer, double now)
    {
        if (GameOf(peer) is not { } g) return "You are in no paint match.";
        g.Leave(peer, now);
        _changed = true;
        if (g.Phase == PaintPhase.Closed) _games.Remove(g);
        return "You left the paint match.";
    }

    public string Team(long peer, string which)
    {
        if (GameOf(peer) is not { } g) return "You are in no paint match.";
        var team = which.ToLowerInvariant() switch { "a" => PaintTeam.A, "b" => PaintTeam.B, _ => PaintTeam.None };
        if (team == PaintTeam.None) return "Team a or b.";
        if (g.Phase != PaintPhase.Lobby) return "Teams are fixed once the match starts.";
        if (g.Find(peer)!.Team == team) return $"You are in team {team} already.";
        if (!g.SetTeam(peer, team)) return $"Team {team} is full.";
        _changed = true;
        return $"You are in team {team}.";
    }

    /// <summary>
    /// Advances every game's clock to <paramref name="now"/>. A Reveal is concluded at once (no arena yet: 0 : 0), a game that closed is dropped.
    /// True when a state changed.
    /// </summary>
    public bool Tick(double now)
    {
        bool any = false;
        for (int i = _games.Count - 1; i >= 0; i--)
        {
            var g = _games[i];
            if (g.Update(now)) any = true;
            if (g.Phase == PaintPhase.Reveal && !g.Concluded)
            {
                var (a, b) = Counts?.Invoke(g) ?? (0, 0);
                g.Conclude(a, b);
                if (Stats?.Invoke(g) is { } stats) g.ApplyStats(stats);
                any = true;
            }
            if (g.Phase == PaintPhase.Closed) { _games.RemoveAt(i); any = true; }
        }
        if (any) _changed = true;
        return any;
    }

    /// <summary>A peer is gone (a disconnect): as <see cref="Leave"/>, and its bucket is dropped.</summary>
    public void PeerLeft(long peer, double now)
    {
        _buckets.Remove(peer);
        if (GameOf(peer) != null) Leave(peer, now);
    }

    /// <summary>Every game as one JSON array: what a client is sent on every change.</summary>
    public string ListJson() => "[" + string.Join(",", _games.Select(g => g.ToJson())) + "]";

    /// <summary>The games of a list JSON, at most <see cref="MaxGames"/>; a text that does not parse gives none.</summary>
    public static List<PaintMatchState> FromListJson(string json)
    {
        var list = new List<PaintMatchState>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (list.Count >= MaxGames) break;
                if (PaintMatchState.FromJson(item.GetRawText()) is { } g && g.Members.Count <= PaintMatchState.MaxPlayers) list.Add(g);
            }
        }
        catch (JsonException) { list.Clear(); }
        return list;
    }
}
