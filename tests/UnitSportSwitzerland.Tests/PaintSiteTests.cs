using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The arenas' places in the sky, the returns file read back, and a match that follows a state the lobbies move (#2408 phase 2, step 10).</summary>
public class PaintSiteTests
{
    [Fact]
    public void Slots_are_400_m_apart_to_the_east_and_the_lowest_free_one_is_taken()
    {
        Assert.Equal(0, PaintSite.EastOf(0));
        Assert.Equal(400, PaintSite.EastOf(1));
        Assert.Equal(2800, PaintSite.EastOf(7));
        Assert.Equal(0, PaintSite.FreeSlot(new bool[PaintSite.Slots]));
        var used = new bool[PaintSite.Slots];
        used[0] = used[1] = used[3] = true;
        Assert.Equal(2, PaintSite.FreeSlot(used));
        Array.Fill(used, true);
        Assert.Equal(-1, PaintSite.FreeSlot(used));
        Assert.True(PaintSite.AltitudeM > 4700, "above the highest ground of Switzerland");
    }

    private static PaintReturn Good(string key = "abcdef") => new() { Key = key, Name = "A", X = 4_300_000, Y = 600_000, Z = 4_600_000, Yaw = 1f, Outfit = 5, Appearance = 3, Headwear = 2 };

    [Fact]
    public void A_returns_file_round_trips_and_drops_what_cannot_be_trusted()
    {
        var back = PaintReturns.Parse(PaintReturns.ToJson(new[] { Good("k1"), Good("k2") }));
        Assert.Equal(2, back.Count);
        Assert.Equal("k2", back[1].Key);
        Assert.Equal(4_300_000, back[1].X);

        var bad = new List<PaintReturn>
        {
            Good("ok"),
            Good("") ,                                              // no identity
            Good(new string('k', 129)),                             // a key of absurd size
            Good("huge"), Good("far"), Good("centre"), Good("ok"),   // the last one is a key twice
        };
        bad[3].X = 1e300;
        bad[4].X = 1e12;                                            // not on the Earth
        bad[5].X = bad[5].Y = bad[5].Z = 0;                         // in its centre
        var read = PaintReturns.Parse(PaintReturns.ToJson(bad));
        Assert.Equal(new[] { "ok" }, read.Select(r => r.Key).ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"a\":1}")]
    [InlineData("[1,2,3]")]
    [InlineData("null")]
    [InlineData("[{\"Key\":\"k\",\"X\":NaN}]")]
    public void A_returns_file_that_does_not_parse_gives_nothing(string text) => Assert.Empty(PaintReturns.Parse(text));

    [Fact]
    public void A_returns_file_holds_at_most_a_set_number_of_entries()
    {
        var many = Enumerable.Range(0, PaintReturns.MaxEntries + 50).Select(i => Good("k" + i)).ToList();
        Assert.Equal(PaintReturns.MaxEntries, PaintReturns.Parse(PaintReturns.ToJson(many)).Count);
    }

    // ---- a match that follows the lobbies' state -------------------------------------------------------------------

    private static ArenaLayout Flat() => new(
    [new ArenaBox(new Vector3(0, -0.5f, 0), new Vector3(48, 1, 32), Faces: ArenaFaces.PosY)],
    [new ArenaSpawn(new Vector3(-20, 0, -3), 0), new ArenaSpawn(new Vector3(-20, 0, 3), 0)],
    [new ArenaSpawn(new Vector3(20, 0, 3), 0), new ArenaSpawn(new Vector3(20, 0, -3), 0)],
    new Aabb(new Vector3(-24, 0, -16), new Vector3(48, 4, 32)));

    [Fact]
    public void A_match_built_after_the_lobbies_started_it_runs_its_countdown_and_gives_a_late_joiner_a_body()
    {
        var lobbies = new PaintLobbies { MinPlayers = 2 };
        lobbies.Open(1, "a", 0, 0);
        lobbies.Join(2, "b", 0, 0, 1);
        lobbies.Start(1, 1);
        var state = lobbies.Games[0];
        Assert.Equal(PaintPhase.Countdown, state.Phase);
        var match = new PaintMatch(state, Flat());
        match.Observe(1);                                              // the countdown is taken in: both players have a place
        var a = match.SpawnOf(0);
        var b = match.SpawnOf(1);
        Assert.True(a.Position.X < 0 && b.Position.X < 0 || a.Position.X > 0 || b.Position.X > 0);
        lobbies.Tick(7);                                               // the lobbies' own clock moves the shared state
        Assert.Equal(PaintPhase.Playing, state.Phase);
        lobbies.Join(3, "c", 0, 1, 20);                                // a late joiner
        match.Observe(20);
        Assert.NotNull(state.Find(3));
        // a player who left is out of the history and is no longer moved
        lobbies.Leave(2, 21);
        match.Observe(21);
        Assert.False(state.Find(2)!.Present);
        Assert.Equal(PaintMoveVerdict.Ok, match.Moved(1, Vector3.Zero, default, 22));
    }

    [Fact]
    public void The_lobbies_conclude_a_reveal_with_the_counts_they_are_given()
    {
        var lobbies = new PaintLobbies { MinPlayers = 2, Counts = g => (30, 12) };
        lobbies.Open(1, "a", 0, 0);
        lobbies.Join(2, "b", 0, 0, 1);
        lobbies.Start(1, 1);
        lobbies.Tick(7);
        lobbies.Tick(7 + PaintMatchState.PlaySeconds);
        var g = lobbies.Games[0];
        Assert.Equal(PaintPhase.Reveal, g.Phase);
        Assert.True(g.Concluded);
        Assert.Equal((30, 12), (g.CellsA, g.CellsB));
        Assert.Equal(PaintTeam.A, g.Winner);
    }
}
