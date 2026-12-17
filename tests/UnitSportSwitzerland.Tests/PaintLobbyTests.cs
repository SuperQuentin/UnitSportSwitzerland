using System.Linq;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The server's paint lobbies (#2408 phase 2, step 9): src/PaintArena/PaintLobbies.cs, linked in.</summary>
public class PaintLobbyTests
{
    private static string? Run(PaintLobbies l, long peer, string args, double now, int party = 0) => l.Command(peer, "p" + peer, party, args, now);

    [Fact]
    public void Open_join_team_start_and_the_phases_run_on_the_stamps_given()
    {
        var l = new PaintLobbies();
        Assert.Contains("open", Run(l, 10, "open", 0)!);
        Assert.Contains("opened", l.Announcement);
        Assert.Contains("You are in match #1", Run(l, 11, "join 1", 1)!);
        var g = l.Games.Single();
        var teamOfB = g.Find(11)!.Team;
        var other = teamOfB == PaintTeam.A ? "b" : "a";
        Assert.Contains("You are in team", Run(l, 11, "team " + other, 2)!);
        Assert.NotEqual(teamOfB, g.Find(11)!.Team);
        Assert.Equal("The opener starts the match.", Run(l, 11, "start", 3));
        Assert.Equal("Starting.", Run(l, 10, "start", 4));
        Assert.Equal(PaintPhase.Countdown, g.Phase);
        Assert.Equal("Teams are fixed once the match starts.", Run(l, 11, "team a", 5));
        Assert.False(l.Tick(8.9));
        Assert.True(l.Tick(9.0)); Assert.Equal(PaintPhase.Playing, g.Phase);
        Assert.True(l.Tick(189.0)); Assert.Equal(PaintPhase.Reveal, g.Phase);
        Assert.True(g.Concluded); Assert.Equal(PaintTeam.None, g.Winner);
        Assert.True(l.Tick(197.0)); Assert.Equal(PaintPhase.Results, g.Phase);
        Assert.True(l.Tick(217.0)); Assert.Equal(PaintPhase.Lobby, g.Phase);   // rematch
        Assert.True(l.TakeChanged()); Assert.False(l.TakeChanged());
    }

    [Fact]
    public void The_minimum_players_is_the_games_and_a_lobby_below_it_stays_open()
    {
        var l = new PaintLobbies { MinPlayers = 3 };
        Run(l, 10, "open", 0); Run(l, 11, "join", 1);
        Assert.Equal("At least 3 players.", Run(l, 10, "start", 2));
        l.Tick(PaintMatchState.LobbySeconds + 1);
        Assert.Equal(PaintPhase.Lobby, l.Games[0].Phase);
        Run(l, 12, "join", 100);
        Assert.Equal("Starting.", Run(l, 10, "start", 101));
    }

    [Fact]
    public void A_server_with_one_as_the_minimum_starts_and_plays_a_one_player_match()
    {
        var l = new PaintLobbies { MinPlayers = 1 };
        Run(l, 10, "open", 0);
        Assert.Equal("Starting.", Run(l, 10, "start", 1));
        l.Tick(1 + PaintMatchState.CountdownSeconds + 0.1);
        Assert.Equal(PaintPhase.Playing, l.Games[0].Phase);
        l.Tick(1 + PaintMatchState.CountdownSeconds + PaintMatchState.PlaySeconds + 0.2);
        Assert.Equal(PaintPhase.Reveal, l.Games[0].Phase);
    }

    [Fact]
    public void The_opener_role_passes_on_and_an_empty_lobby_closes()
    {
        var l = new PaintLobbies();
        Run(l, 10, "open", 0); Run(l, 11, "join", 1); Run(l, 12, "join", 1);
        Run(l, 10, "leave", 2);
        Assert.Equal(11, l.Games[0].Opener);
        Assert.Equal("Starting.", Run(l, 11, "start", 3));
        Assert.Equal("You are in no paint match.", Run(l, 10, "start", 3));
        Run(l, 11, "leave", 4); Run(l, 12, "leave", 4);
        Assert.Empty(l.Games);
        Assert.Equal("No paint match is open: /paint open starts one.", Run(l, 13, "join", 5));
    }

    [Fact]
    public void Several_games_run_at_once_and_a_player_is_in_one_only()
    {
        var l = new PaintLobbies();
        Run(l, 10, "open", 0); Run(l, 20, "open", 0);
        Assert.Equal(2, l.Games.Count);
        Assert.Equal(1, l.GameOf(10)!.Id); Assert.Equal(2, l.GameOf(20)!.Id);
        Assert.Contains("already", Run(l, 10, "open", 1)!);
        Assert.Contains("another match", Run(l, 10, "join 2", 1)!);
        Run(l, 11, "join 2", 1);
        Assert.Equal(2, l.GameOf(11)!.Id);
        Assert.Equal("Starting.", Run(l, 20, "start", 2));
        Assert.Equal(PaintPhase.Lobby, l.Games[0].Phase);
        Assert.Equal(PaintPhase.Countdown, l.Games[1].Phase);
        for (long p = 30; l.Games.Count < PaintLobbies.MaxGames; p++) Run(l, p, "open", 3);
        Assert.Contains("already", Run(l, 99, "open", 3)!);
        Assert.Contains(PaintLobbies.MaxGames.ToString(), Run(l, 98, "open", 4)!);
    }

    [Fact]
    public void A_barred_peer_cannot_open_or_join_and_the_reason_is_told()
    {
        var l = new PaintLobbies { Barred = p => p == 66 ? "Get off your ride first." : null };
        Assert.Equal("Get off your ride first.", Run(l, 66, "open", 0));
        Run(l, 10, "open", 0);
        Assert.Equal("Get off your ride first.", Run(l, 66, "join", 1));
        Assert.Empty(l.Games.Single().Members.Where(m => m.Peer == 66));
    }

    [Fact]
    public void A_non_opener_cannot_start_a_stranger_has_no_match_and_bad_words_get_the_usage()
    {
        var l = new PaintLobbies();
        Run(l, 10, "open", 0); Run(l, 11, "join", 1);
        Assert.Equal("The opener starts the match.", Run(l, 11, "start", 2));
        Assert.Equal("You are in no paint match.", Run(l, 77, "start", 2));
        Assert.Equal("You are in no paint match.", Run(l, 77, "team a", 2));
        Assert.Equal("Team a or b.", Run(l, 11, "team purple", 2));
        Assert.Equal(PaintLobbies.Usage, Run(l, 11, "frobnicate", 2));
        Assert.Equal(PaintPhase.Lobby, l.Games[0].Phase);
    }

    [Fact]
    public void A_flood_is_dropped_without_a_reply_and_the_bucket_refills()
    {
        var l = new PaintLobbies();
        Run(l, 10, "open", 0);
        int answered = 0;
        for (int i = 0; i < 100; i++) if (Run(l, 10, "list", 1.0) != null) answered++;
        Assert.InRange(answered, 4, (int)PaintLobbies.BurstCommands);
        Assert.Null(Run(l, 10, "list", 1.0));
        Assert.NotNull(Run(l, 10, "list", 3.0));                // two seconds later: tokens again
        Assert.NotNull(Run(l, 11, "list", 1.0));                // another peer has its own bucket
    }

    [Fact]
    public void A_disconnect_leaves_and_parties_keep_a_team()
    {
        var l = new PaintLobbies();
        Run(l, 10, "open", 0, party: 7); Run(l, 11, "join", 1, party: 7);
        var g = l.Games[0];
        Assert.Equal(g.Find(10)!.Team, g.Find(11)!.Team);
        l.PeerLeft(10, 2);
        Assert.Equal(11, g.Opener);
        l.PeerLeft(11, 3);
        Assert.Empty(l.Games);
    }

    [Fact]
    public void The_list_round_trips_as_json_is_capped_and_a_bad_text_gives_none()
    {
        var l = new PaintLobbies();
        Run(l, 10, "open", 0); Run(l, 11, "join", 1); Run(l, 20, "open", 0);
        var back = PaintLobbies.FromListJson(l.ListJson());
        Assert.Equal(2, back.Count);
        Assert.Equal(new[] { 10L, 11L }, back[0].Members.Select(m => m.Peer));
        Assert.Equal(l.Games[0].LobbyEnds, back[0].LobbyEnds);
        Assert.Empty(PaintLobbies.FromListJson("{ nope"));
        Assert.Empty(PaintLobbies.FromListJson("{\"a\":1}"));
        string many = "[" + string.Join(",", Enumerable.Repeat(l.Games[0].ToJson(), 9)) + "]";
        Assert.Equal(PaintLobbies.MaxGames, PaintLobbies.FromListJson(many).Count);
    }
}
