using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.PaintArena;

// Plain C#, no Godot: linked into the unit tests (docs/plans/paint-arena-phase2.md section 6).

/// <summary>A match's phases: <c>Lobby → Countdown → Playing → Reveal → Results → (Lobby | Closed)</c>.</summary>
public enum PaintPhase : byte { Lobby, Countdown, Playing, Reveal, Results, Closed }

/// <summary>Why a join was not taken.</summary>
public enum PaintJoin { Joined, Already, Full, NotNow }

/// <summary>One player of a match: who, the party they came with, their team, and whether they are still in it. The slot is their place for the whole match.</summary>
public sealed class PaintMember
{
    public int Slot { get; set; }
    public long Peer { get; set; }
    public string Name { get; set; } = "";
    public int Party { get; set; }
    public PaintTeam Team { get; set; }
    /// <summary>False once they left a running match: their paint stays, they play no more.</summary>
    public bool Present { get; set; } = true;
    /// <summary>A server-run bot holds the seat (#2590): <see cref="Peer"/> is its negative entrant id.</summary>
    public bool Bot { get; set; }
    /// <summary>Set at the Reveal with the rest of the score: scoring cells this player painted, hits it landed, times it went down.</summary>
    public int Painted { get; set; }
    public int Hits { get; set; }
    public int Downs { get; set; }
}

/// <summary>
/// The roster and phases of one match, pure and sent whole as JSON on every change (as <c>VsState</c>). Time is always passed in: the stamps
/// are <c>ClockSync.SimNow</c> seconds, so <c>/speed</c> paces a match. No score is in it before <see cref="PaintPhase.Reveal"/>.
/// </summary>
public sealed class PaintMatchState
{
    public const int MaxPlayers = PaintWire.MaxPlayers;
    public const double LobbySeconds = 90, CountdownSeconds = 5, PlaySeconds = 180, RevealSeconds = 8, ResultsSeconds = 20, LateJoinCutoff = 60;

    public int Id { get; set; }
    public long Opener { get; set; }
    public string Layout { get; set; } = "dorfplatz";
    public int MinPlayers { get; set; } = 2;
    /// <summary>Whether empty seats are filled with bots at the start, and how well they play (#2590).</summary>
    public bool Bots { get; set; }
    public UnitSport.Bots.BotDifficulty Skill { get; set; } = UnitSport.Bots.BotDifficulty.Normal;
    public PaintPhase Phase { get; set; }
    public double LobbyEnds { get; set; }
    /// <summary>When shooting starts (the end of the countdown).</summary>
    public double PlayingAt { get; set; }
    public double EndsAt { get; set; }
    public double RevealEnds { get; set; }
    public double ResultsEnds { get; set; }
    public List<PaintMember> Members { get; set; } = new();
    /// <summary>Set at the Reveal: the team with more cells, or None on a draw; the team that stayed when the other emptied.</summary>
    public PaintTeam Winner { get; set; }
    public bool Forfeit { get; set; }
    public int CellsA { get; set; }
    public int CellsB { get; set; }

    [JsonIgnore] public bool Concluded { get; private set; }

    public PaintMatchState()
    {
    }

    public PaintMatchState(int id, long opener, double now)
    {
        Id = id;
        Opener = opener;
        LobbyEnds = now + LobbySeconds;
    }

    [JsonIgnore] public IEnumerable<PaintMember> Present => Members.Where(m => m.Present);
    /// <summary>The players in it who are people: a match is opened, started, kept and closed by them alone.</summary>
    [JsonIgnore] public IEnumerable<PaintMember> Humans => Members.Where(m => m.Present && !m.Bot);
    [JsonIgnore] public int HumanCount => Members.Count(m => m.Present && !m.Bot);
    /// <summary>The people a start needs: one with bots, else <see cref="MinPlayers"/>.</summary>
    [JsonIgnore] public int Needed => BotsOnly ? 0 : Bots ? 1 : MinPlayers;
    /// <summary>A match of bots alone, for the simulation (<c>--paintsim</c>); never set for a game players see.</summary>
    [JsonIgnore] public bool BotsOnly { get; set; }
    [JsonIgnore] public int PresentCount => Members.Count(m => m.Present);
    public int Count(PaintTeam team) => Members.Count(m => m.Present && m.Team == team);
    public PaintMember? Find(long peer) => Members.FirstOrDefault(m => m.Peer == peer);
    public PaintMember? Slot(int slot) => Members.FirstOrDefault(m => m.Slot == slot);
    [JsonIgnore] public bool Running => Phase is PaintPhase.Countdown or PaintPhase.Playing;

    private bool JoinOpen(double now) => Phase switch
    {
        PaintPhase.Lobby or PaintPhase.Countdown => true,
        PaintPhase.Playing => now < EndsAt - LateJoinCutoff,
        _ => false,
    };

    /// <summary>A player joins: in the lobby and the countdown, and while playing until <see cref="LateJoinCutoff"/> seconds are left (to the smaller team).</summary>
    public PaintJoin Join(long peer, string name, int party, double now)
    {
        if (Find(peer) is { } m && m.Present) return PaintJoin.Already;
        if (!JoinOpen(now)) return PaintJoin.NotNow;
        // the teams are balanced by the people in them: a bot only holds a seat until one comes
        var team = PaintRules.TeamFor(Humans.Select(x => (x.Team, x.Party)), party, Phase == PaintPhase.Playing);
        if (team == PaintTeam.None) return PaintJoin.Full;
        Members.RemoveAll(x => x.Peer == peer && !x.Present);
        int slot = -1;
        if (Count(team) >= PaintRules.MaxPerTeam && Members.LastOrDefault(x => x.Present && x.Bot && x.Team == team) is { } bot)
        {
            slot = bot.Slot;   // the bot gives up its seat: whoever takes it starts anew
            Members.Remove(bot);
        }
        if (slot < 0) slot = Enumerable.Range(0, MaxPlayers).FirstOrDefault(i => Members.All(x => x.Slot != i), -1);
        if (slot < 0) return PaintJoin.Full;
        if (!Humans.Any()) Opener = peer;
        Members.Add(new PaintMember { Slot = slot, Peer = peer, Name = name, Party = party, Team = team });
        Members.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        return PaintJoin.Joined;
    }

    /// <summary>
    /// A player leaves. Before the shooting they are removed; during it they stay on the roster as gone, and when a team has nobody left
    /// the match goes straight to the Reveal and the other team wins. The opener's role goes to the next player; nobody left closes it.
    /// </summary>
    public bool Leave(long peer, double now)
    {
        if (Find(peer) is not { Present: true } m) return false;
        if (Bots && !m.Bot && Running) MakeBot(m);   // a bot plays on in the leaver's place
        else if (Phase is PaintPhase.Lobby or PaintPhase.Countdown) Members.Remove(m);
        else m.Present = false;
        if (Opener == peer) Opener = Humans.FirstOrDefault()?.Peer ?? 0;
        if (HumanCount == 0) Phase = PaintPhase.Closed;
        else if (Phase == PaintPhase.Countdown && HumanCount < Needed) BackToLobby();
        else if (Phase == PaintPhase.Playing) CheckEmptyTeam(now);
        return true;
    }

    /// <summary>A placeholder entrant id for a bot's seat, until the server gives it a body's (<c>PaintSquad</c>).</summary>
    private long Placeholder(int slot) => -(10_000_000L + Id * 100L + slot);

    private void MakeBot(PaintMember m)
    {
        m.Bot = true;
        m.Peer = Placeholder(m.Slot);
        m.Name = "Bot";
        m.Party = 0;
    }

    private void FillBots()
    {
        foreach (var team in new[] { PaintTeam.A, PaintTeam.B })
            while (Count(team) < PaintRules.MaxPerTeam)
            {
                int slot = Enumerable.Range(0, MaxPlayers).FirstOrDefault(i => Members.All(x => x.Slot != i), -1);
                if (slot < 0) return;
                Members.Add(new PaintMember { Slot = slot, Team = team, Bot = true, Name = "Bot", Peer = Placeholder(slot) });
            }
        Members.Sort((a, b) => a.Slot.CompareTo(b.Slot));
    }

    private void BackToLobby()
    {
        Members.RemoveAll(m => m.Bot);
        Phase = PaintPhase.Lobby;
    }

    private void CheckEmptyTeam(double now)
    {
        bool a = Count(PaintTeam.A) > 0, b = Count(PaintTeam.B) > 0;
        if (a && b) return;
        Forfeit = true;
        Winner = a ? PaintTeam.A : b ? PaintTeam.B : PaintTeam.None;
        EnterReveal(now);
    }

    /// <summary>Moves a player to the other team in the lobby, when it has a seat.</summary>
    public bool SetTeam(long peer, PaintTeam team)
    {
        if (Phase != PaintPhase.Lobby || team == PaintTeam.None || Find(peer) is not { Present: true } m || m.Team == team) return false;
        if (Count(team) >= PaintRules.MaxPerTeam) return false;
        m.Team = team;
        return true;
    }

    /// <summary>The opener (or the clock, with <paramref name="peer"/> 0) starts the countdown: needs <see cref="MinPlayers"/>; an empty team is filled from the other.</summary>
    public bool Start(long peer, double now)
    {
        if (Phase != PaintPhase.Lobby || (peer != 0 && peer != Opener) || HumanCount < Needed) return false;
        if (Bots) FillBots();   // an empty team is the bots', the people stay where they chose to be
        else Balance();
        Phase = PaintPhase.Countdown;
        PlayingAt = now + CountdownSeconds;
        EndsAt = PlayingAt + PlaySeconds;
        Winner = PaintTeam.None; Forfeit = false; CellsA = CellsB = 0; Concluded = false;
        return true;
    }

    /// <summary>When one team is empty, moves the last joiners of the other across until it has at least one.</summary>
    private void Balance()
    {
        var from = Count(PaintTeam.A) == 0 ? PaintTeam.B : Count(PaintTeam.B) == 0 ? PaintTeam.A : PaintTeam.None;
        if (from == PaintTeam.None) return;
        var to = from == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
        int move = Math.Max(1, PresentCount / 2);
        foreach (var m in Present.Reverse().Where(m => m.Team == from).Take(move)) m.Team = to;
    }

    /// <summary>Records the score at the Reveal (the match counts the grid): the winner is the larger count, a draw on equal ones, unless a team forfeited.</summary>
    public void Conclude(int cellsA, int cellsB)
    {
        if (Concluded) return;
        Concluded = true;
        CellsA = cellsA; CellsB = cellsB;
        if (!Forfeit) Winner = cellsA > cellsB ? PaintTeam.A : cellsB > cellsA ? PaintTeam.B : PaintTeam.None;
    }

    /// <summary>Puts each player's tally on the roster at the Reveal (the results table reads them from the state a client already has).</summary>
    public void ApplyStats(IEnumerable<PaintPlayerStat> stats)
    {
        foreach (var s in stats)
            if (Slot(s.Slot) is { } m) { m.Painted = s.Painted; m.Hits = s.Hits; m.Downs = s.Downs; }
    }

    private void EnterReveal(double now)
    {
        Phase = PaintPhase.Reveal;
        RevealEnds = now + RevealSeconds;
    }

    /// <summary>Advances the clock. True when the phase changed.</summary>
    public bool Update(double now)
    {
        var before = Phase;
        switch (Phase)
        {
            case PaintPhase.Lobby:
                if (HumanCount >= MaxPlayers || now >= LobbyEnds)
                {
                    // a lone player with bots starts by hand: a lobby (or a rematch) never starts itself for fewer people than without them (#2590)
                    if (HumanCount < MinPlayers || !Start(0, now)) LobbyEnds = now + LobbySeconds;   // too few: the lobby stays open
                }
                break;
            case PaintPhase.Countdown:
                if (now >= PlayingAt) { Phase = PaintPhase.Playing; if (!Bots && MinPlayers > 1) CheckEmptyTeam(now); }   // a server that allows one player (--paintmin 1, a test flag) plays against nobody
                break;
            case PaintPhase.Playing:
                if (now >= EndsAt) EnterReveal(now);
                break;
            case PaintPhase.Reveal:
                if (now >= RevealEnds) { Phase = PaintPhase.Results; ResultsEnds = now + ResultsSeconds; }
                break;
            case PaintPhase.Results:
                if (now >= ResultsEnds) Rematch(now);
                break;
        }
        return Phase != before;
    }

    /// <summary>Back to the lobby with whoever stayed, or closed when nobody did.</summary>
    public void Rematch(double now)
    {
        Members.RemoveAll(m => !m.Present || m.Bot);
        if (Members.Count == 0) { Phase = PaintPhase.Closed; return; }
        if (Find(Opener) == null) Opener = Members[0].Peer;
        Phase = PaintPhase.Lobby;
        LobbyEnds = now + LobbySeconds;
        Winner = PaintTeam.None; Forfeit = false; CellsA = CellsB = 0; Concluded = false;
    }

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static PaintMatchState? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<PaintMatchState>(json, Options); }
        catch (JsonException) { return null; }
    }
}
