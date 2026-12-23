using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The convention's main stage (#2342, phase 4): where the stage's dressing stands in a plan, the dance contest's judging (order, turns, cheers, bots,
/// places, the Halloween award), the puppet show's script and the party rig's functions of time. Pure rules; the nodes, the wire and the sound are
/// <c>--furconstage</c> and <c>tools/furconstagenetcheck.sh</c>.
/// </summary>
public class FurconStageTests
{
    // ---- the stage's frame ---------------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_stage_frame_round_trips_and_the_front_faces_the_way_it_says(int turns)
    {
        var g = StageGeo.Of(12f, 7f, 8f, 4f, turns, 0.5f);
        var (px, pz) = g.ToPlan(1.5f, 2.5f);
        var (lx, lz) = g.ToLocal(px, pz);
        Assert.Equal(1.5f, lx, 3);
        Assert.Equal(2.5f, lz, 3);
        // a point in front of the stage is further along its front direction than the stage's middle
        var (fx, fz) = g.Front;
        var front = g.ToPlan(0, 3f);
        Assert.Equal(12f + fx * 3f, front.X, 3);
        Assert.Equal(7f + fz * 3f, front.Z, 3);
        Assert.Equal(8f, g.Across);
        Assert.Equal(4f, g.Depth);
        // the puppet booth stands on the deck, whichever way the stage faces: 1 m from its back edge
        var booth = g.Booth;
        Assert.Equal(12f - fx * 1f, booth.X, 3);
        Assert.Equal(7f - fz * 1f, booth.Z, 3);
    }

    [Fact]
    public void The_stage_and_its_apron_are_the_dance_floor_and_the_booth_is_on_the_deck()
    {
        var g = StageGeo.Of(10f, 4f, 8f, 4f, 0, 0.5f);
        Assert.True(g.OnStage(10f, 4f));
        var apron = g.ToPlan(0, 2f + StageGeo.Apron - 0.5f);
        Assert.True(g.OnStage(apron.X, apron.Z));
        var behind = g.ToPlan(0, -2.8f);
        Assert.False(g.OnStage(behind.X, behind.Z));
        var beside = g.ToPlan(4.8f, 0);
        Assert.False(g.OnStage(beside.X, beside.Z));
        var booth = g.Booth;
        Assert.True(g.OnStage(booth.X, booth.Z));
        var (_, boothZ) = g.ToLocal(booth.X, booth.Z);
        Assert.True(boothZ < 0, "the booth stands in the back half of the deck");
    }

    [Fact]
    public void The_sign_up_stand_stands_in_the_room_beside_the_apron()
    {
        var g = StageGeo.Of(10f, 2f, 8f, 4f, 0, 0.5f);
        var stand = g.Stand(0, 0, 20, 14);
        Assert.InRange(stand.X, 0.6f, 19.4f);
        Assert.InRange(stand.Z, 0.6f, 13.4f);
        Assert.False(g.OnStage(stand.X, stand.Z, 0f), "the stand is not on the stage");
        // a room too narrow for either side: the stand falls back to the middle of the apron's far end
        var narrow = g.Stand(5.5f, 0, 14.5f, 14);
        Assert.InRange(narrow.Z, 0.6f, 13.4f);
    }

    // ---- the contest ---------------------------------------------------------------------------------

    private static ContestRun Round(params (long Peer, bool Bot, bool Suit)[] entries)
    {
        var run = new ContestRun(7);
        foreach (var e in entries) Assert.Null(run.SignUp(e.Peer, $"P{e.Peer}", e.Bot, e.Suit, 100));
        return run;
    }

    [Fact]
    public void Signing_up_opens_the_window_and_the_round_starts_when_it_closes_with_the_servers_order()
    {
        var run = new ContestRun(7);
        Assert.Equal(ContestPhase.Closed, run.Phase);
        Assert.Null(run.SignUp(1, "A", false, true, 100));
        Assert.Equal(ContestPhase.SignUp, run.Phase);
        Assert.Equal("You are on the list.", run.SignUp(1, "A", false, true, 101));
        for (long p = 2; p <= 5; p++) Assert.Null(run.SignUp(p, $"P{p}", false, false, 110));
        Assert.Equal(ContestEvent.None, run.Update(100 + ContestRules.SignUpSeconds - 1));
        Assert.Equal(ContestEvent.TurnStarted, run.Update(100 + ContestRules.SignUpSeconds));
        Assert.Equal(ContestPhase.Turn, run.Phase);
        Assert.Equal(0, run.Turn);
        Assert.Equal("The round has begun: sign up for the next one.", run.SignUp(9, "late", false, false, 150));
        // the order is a permutation, the same for the same seed
        var order = run.Contestants.Select(c => c.Peer).ToArray();
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, order.OrderBy(x => x).ToArray());
        var again = new ContestRun(7);
        again.SignUp(1, "A", false, true, 0);
        for (long p = 2; p <= 5; p++) again.SignUp(p, $"P{p}", false, false, 0);
        again.Update(ContestRules.SignUpSeconds);
        Assert.Equal(order, again.Contestants.Select(c => c.Peer).ToArray());
    }

    [Fact]
    public void A_full_list_starts_at_once_and_holds_no_more()
    {
        var run = new ContestRun(1);
        for (long p = 1; p <= ContestRules.MaxContestants; p++) Assert.Null(run.SignUp(p, $"P{p}", false, false, 5));
        Assert.Equal("The list is full.", run.SignUp(99, "x", false, false, 5));
        Assert.Equal(ContestEvent.TurnStarted, run.Update(5.1));
    }

    [Fact]
    public void Each_contestant_gets_a_turn_and_a_changeover_then_the_results_stand_and_close()
    {
        var run = Round((1, false, false), (2, false, false));
        double t = 100 + ContestRules.SignUpSeconds;
        Assert.Equal(ContestEvent.TurnStarted, run.Update(t));
        long first = run.Current!.Peer;
        Assert.Equal(ContestRules.TurnSeconds, run.TurnLeft(t), 6);
        Assert.True(run.Cheering(t + 1));
        Assert.False(run.Cheering(t + ContestRules.TurnSeconds + 0.1), "no cheers in the changeover");
        Assert.Equal(ContestEvent.None, run.Update(t + ContestRules.TurnSeconds + 1));
        t += ContestRules.TurnSeconds + ContestRules.BreakSeconds;
        Assert.Equal(ContestEvent.TurnStarted, run.Update(t));
        Assert.NotEqual(first, run.Current!.Peer);
        t += ContestRules.TurnSeconds + ContestRules.BreakSeconds;
        Assert.Equal(ContestEvent.Finished, run.Update(t));
        Assert.Equal(ContestPhase.Results, run.Phase);
        Assert.Equal(ContestEvent.None, run.Update(t + 1));
        Assert.Equal(ContestEvent.Closed, run.Update(t + ContestRules.ResultsSeconds));
        Assert.Equal(ContestPhase.Closed, run.Phase);
        Assert.Empty(run.Contestants);
    }

    [Fact]
    public void A_cheer_counts_once_a_voter_a_turn_a_bots_weighs_half_and_nobody_cheers_for_themselves()
    {
        var run = Round((1, false, false), (2, false, false));
        double t = 100 + ContestRules.SignUpSeconds;
        run.Update(t);
        long dancer = run.Current!.Peer;
        Assert.Equal("You cannot cheer for yourself.", run.Cheer(dancer, false, t + 1));
        Assert.Null(run.Cheer(10, false, t + 2));
        Assert.Equal("You have cheered for this dancer.", run.Cheer(10, false, t + 3));
        Assert.Null(run.Cheer(11, true, t + 3));
        Assert.Equal(1.5, run.Current.Cheers);
        Assert.Equal("1.5", ContestRules.Cheers(run.Current.Cheers));
        Assert.Equal("The next dancer is coming up: wait for the turn.", run.Cheer(12, false, t + ContestRules.TurnSeconds + 1));
        // the next dancer's turn is a fresh vote: voter 10 may cheer again
        run.Update(t + ContestRules.TurnSeconds + ContestRules.BreakSeconds);
        Assert.Null(run.Cheer(10, false, t + ContestRules.TurnSeconds + ContestRules.BreakSeconds + 1));
    }

    [Fact]
    public void The_style_score_rewards_dancing_and_variety_but_stays_under_a_cheer()
    {
        Assert.Equal(0, ContestRules.Style(0, 40, 0));
        Assert.Equal(0.7, ContestRules.Style(40, 40, 1), 6);
        Assert.Equal(1.0, ContestRules.Style(40, 40, 3), 6);
        Assert.True(ContestRules.Style(20, 40, 2) < ContestRules.Style(40, 40, 2));
        Assert.True(ContestRules.StyleMax < ContestRules.CheerPoints, "one cheer outweighs the best style");
        Assert.Equal(ContestRules.CheerPoints * 2 + ContestRules.StyleMax * 0.5, ContestRules.Score(2, 0.5), 6);
    }

    [Fact]
    public void The_top_three_humans_place_a_bot_never_does_and_the_prizes_follow()
    {
        var run = Round((1, false, true), (2, false, true), (3, false, false), (4, true, false), (5, false, false));
        double t = 100 + ContestRules.SignUpSeconds;
        run.Update(t);
        // everybody dances their whole turn; cheers: the bot (4) gets the most, then 2, 1, 3; 5 none
        var cheers = new Dictionary<long, int> { [1] = 2, [2] = 3, [3] = 1, [4] = 6, [5] = 0 };
        for (int i = 0; i < 5; i++)
        {
            var c = run.Current!;
            for (int s = 0; s < 40; s++) run.Sample(true, 1 + s % 3, t + 1 + s);
            for (int v = 0; v < cheers[c.Peer]; v++) Assert.Null(run.Cheer(100 + v, false, t + 5));
            t += ContestRules.TurnSeconds + ContestRules.BreakSeconds;
            run.Update(t);
        }
        Assert.Equal(ContestPhase.Results, run.Phase);
        var rank = run.Ranking();
        Assert.Equal(4, rank[0].Peer);
        Assert.Equal(0, rank[0].Place);
        Assert.Equal(2, rank.First(c => c.Place == 1).Peer);
        Assert.Equal(1, rank.First(c => c.Place == 2).Peer);
        Assert.Equal(3, rank.First(c => c.Place == 3).Peer);
        var five = run.Contestants.First(c => c.Peer == 5);
        Assert.Equal(0, five.Place);
        Assert.Equal(0, ContestRun.Prize(run.Contestants.First(c => c.Peer == 4), false));
        Assert.Equal(ContestRules.PlaceBatzen[0], ContestRun.Prize(run.Contestants.First(c => c.Peer == 2), false));
        Assert.Equal(ContestRules.ParticipationBatzen, ContestRun.Prize(five, false));
    }

    [Fact]
    public void A_contestant_who_never_danced_and_got_no_cheers_places_nowhere_and_earns_nothing()
    {
        var run = Round((1, false, false), (2, false, false));
        double t = 100 + ContestRules.SignUpSeconds;
        run.Update(t);
        for (int i = 0; i < 2; i++)
        {
            for (int s = 0; s < 40; s++) run.Sample(false, 0, t + 1 + s);
            t += ContestRules.TurnSeconds + ContestRules.BreakSeconds;
            run.Update(t);
        }
        Assert.All(run.Contestants, c => { Assert.Equal(0, c.Place); Assert.Equal(0, ContestRun.Prize(c, false)); });
    }

    [Fact]
    public void The_halloween_edition_gives_the_spookiest_suit_to_the_best_cheered_suit_who_did_not_win()
    {
        var run = Round((1, false, true), (2, false, true), (3, false, false));
        double t = 100 + ContestRules.SignUpSeconds;
        run.Update(t);
        var cheers = new Dictionary<long, int> { [1] = 5, [2] = 3, [3] = 4 };
        for (int i = 0; i < 3; i++)
        {
            var c = run.Current!;
            for (int s = 0; s < 40; s++) run.Sample(true, 1, t + 1 + s);
            for (int v = 0; v < cheers[c.Peer]; v++) run.Cheer(100 + v, false, t + 5);
            t += ContestRules.TurnSeconds + ContestRules.BreakSeconds;
            run.Update(t);
        }
        var winner = run.Contestants.First(c => c.Place == 1);
        Assert.Equal(1, winner.Peer);
        var spooky = run.Contestants.Single(c => c.Spookiest);
        Assert.Equal(2, spooky.Peer);   // 3 has no suit, 1 won
        Assert.Equal(3, spooky.Place);
        Assert.Equal(ContestRules.PlaceBatzen[2] + ContestRules.SpookiestBatzen, ContestRun.Prize(spooky, true));
        Assert.Equal(ContestRules.PlaceBatzen[2], ContestRun.Prize(spooky, false));
        Assert.True(ContestRules.Spooky(FurconProgramme.Now(4, 16, true)));
        Assert.False(ContestRules.Spooky(FurconProgramme.Now(4, 16, false)));
    }

    [Fact]
    public void A_contestant_who_left_loses_the_turn_they_had_not_had()
    {
        var run = Round((1, false, false), (2, false, false), (3, false, false));
        double t = 100 + ContestRules.SignUpSeconds;
        run.Update(t);
        long gone = run.Contestants[1].Peer;
        run.Drop(gone);
        t += ContestRules.TurnSeconds + ContestRules.BreakSeconds;
        Assert.Equal(ContestEvent.TurnStarted, run.Update(t));
        Assert.NotEqual(gone, run.Current!.Peer);
    }

    // ---- the puppet show -----------------------------------------------------------------------------

    [Fact]
    public void The_script_is_sound_and_every_time_has_a_pose_for_both_puppets()
    {
        Assert.Empty(PuppetTimeline.Problems());
        for (float t = 0; t <= PuppetTimeline.Duration; t += 0.25f)
            foreach (Puppet who in Enum.GetValues<Puppet>())
            {
                var (pose, frame, since) = PuppetTimeline.Of(who, t);
                Assert.True(Enum.IsDefined(pose));
                Assert.True(float.IsFinite(frame.X) && float.IsFinite(frame.Y) && float.IsFinite(frame.Roll) && frame.Scale > 0.5f);
                Assert.True(since >= 0);
            }
    }

    [Fact]
    public void The_timeline_is_deterministic_hides_the_puppets_at_both_ends_and_shows_each_line_for_its_hold()
    {
        Assert.Equal(PuppetTimeline.Of(Puppet.Murmel, 33.3f), PuppetTimeline.Of(Puppet.Murmel, 33.3f));
        Assert.Equal(PuppetPose.Hidden, PuppetTimeline.Of(Puppet.Murmel, 0).Pose);
        Assert.Equal(PuppetPose.Hidden, PuppetTimeline.Of(Puppet.Zottel, PuppetTimeline.Duration - 0.1f).Pose);
        Assert.Null(PuppetTimeline.Subtitle(0));
        var line = PuppetTimeline.Cues.First(c => c.Line.Length > 0);
        Assert.Equal(line, PuppetTimeline.Subtitle(line.T + 0.5f));
        Assert.NotEqual(line, PuppetTimeline.Subtitle(line.T + line.Hold + 0.1f));
        Assert.Equal(0f, PuppetTimeline.Curtain(0.5f));
        Assert.Equal(1f, PuppetTimeline.Curtain(30f));
        Assert.Equal(0f, PuppetTimeline.Curtain(PuppetTimeline.Duration));
        Assert.True(PuppetTimeline.Curtain(2f) is > 0 and < 1);
        // a sleeper is slumped, a hopper leaves the floor of its slot, a hidden puppet is below the window
        Assert.True(PuppetFrames.Frame(PuppetPose.Sleep, 1).Roll > 0.5f);
        Assert.True(PuppetFrames.Frame(PuppetPose.Hop, 0.25f).Y > 0.1f);
        Assert.True(PuppetFrames.Frame(PuppetPose.Hidden, 3).Y < -0.5f);
        Assert.Equal(PuppetTimeline.Cues.Length, PuppetTimeline.NextLine(PuppetTimeline.Duration));
        Assert.True(PuppetTimeline.Playing(0) && PuppetTimeline.Playing(PuppetTimeline.Duration - 0.01) && !PuppetTimeline.Playing(PuppetTimeline.Duration) && !PuppetTimeline.Playing(-1));
    }

    // ---- the parties ---------------------------------------------------------------------------------

    [Fact]
    public void The_party_runs_on_the_party_rows_and_the_music_on_a_party_or_a_contest_turn()
    {
        Assert.True(PartyRules.PartyOn(FurconProgramme.Now(2, 22, false)), "Thursday's dance party");
        Assert.True(PartyRules.PartyOn(FurconProgramme.Now(4, 22, false)), "Saturday's end party");
        Assert.True(PartyRules.PartyOn(FurconProgramme.Now(5, 1, false)), "the end party runs past midnight");
        Assert.True(PartyRules.PartyOn(FurconProgramme.Now(4, 22, true)), "Halloween's costume ball");
        Assert.False(PartyRules.PartyOn(FurconProgramme.Now(4, 12, false)));
        Assert.False(PartyRules.PartyOn(FurconProgramme.Now(5, 4, false)), "over by four");
        Assert.True(PartyRules.MusicOn(true, ContestPhase.Closed));
        Assert.True(PartyRules.MusicOn(false, ContestPhase.Turn));
        Assert.False(PartyRules.MusicOn(false, ContestPhase.SignUp));
    }

    [Fact]
    public void The_end_partys_fireworks_start_once_on_the_sundays_small_hours()
    {
        Assert.True(PartyRules.FireworksStarts(5, 1.99, 2.01));
        Assert.True(PartyRules.FireworksStarts(5, null, 2.4));
        Assert.False(PartyRules.FireworksStarts(5, 2.01, 2.06), "not twice");
        Assert.False(PartyRules.FireworksStarts(4, 1.99, 2.01), "only on the Sunday");
        Assert.False(PartyRules.FireworksStarts(5, null, 5));
        Assert.False(PartyRules.FireworksStarts(5, 23.99, 0.01));
    }

    [Fact]
    public void The_light_rig_is_a_function_of_the_shared_clock_and_stays_in_range()
    {
        for (double t = 0; t < 40; t += 0.37)
            for (int h = 0; h < 4; h++)
            {
                Assert.Equal(PartyRules.Hue(h, t), PartyRules.Hue(h, t));
                Assert.InRange(PartyRules.Hue(h, t), 0f, 1f);
                Assert.InRange(PartyRules.Across(h, t), -1.001f, 1.001f);
                Assert.InRange(PartyRules.Along(h, t), -1.001f, 1.001f);
            }
        Assert.NotEqual(PartyRules.Hue(0, 1), PartyRules.Hue(1, 1));
        Assert.Equal(PartyRules.Bpm / 60.0, PartyRules.BeatsPerSecond, 9);
        Assert.Equal(6, PartyRules.CrowdSize(10));
        Assert.Equal(24, PartyRules.CrowdSize(2000));
        Assert.Equal(20, PartyRules.CrowdSize(250));
        Assert.Equal(4, StageGeo.HeadXs(8f).Length);
        Assert.Equal(2, StageGeo.HeadXs(4f).Length);
    }

    [Fact]
    public void The_ballrooms_songs_start_from_their_beginning_and_follow_one_another()
    {
        const int house = 7;
        double Length(int id) => id switch { house => 120, 1 => 60, 2 => 200, _ => 0 };
        var m = new StageMusic();
        // sign-ups: silent
        Assert.False(m.Step(false, 1000, double.NaN, house, Length));
        Assert.Equal(-1, m.Song);
        // a turn: from its beginning, on the turn's own start, and to its end
        Assert.True(m.Step(true, 1100, 1099.5, house, Length));
        Assert.Equal((house, 1099.5), (m.Song, m.Start));
        for (double t = 1101; t < 1099.5 + ContestRules.TurnSeconds + ContestRules.BreakSeconds; t++) Assert.False(m.Step(true, t, 1099.5, house, Length), "the song lasts the turn");
        // the next turn: from the beginning again, a queued song first
        Assert.True(m.Queue(2, 200));
        Assert.False(m.Queue(2, 200), "it waits already");
        Assert.False(m.Queue(house, 120), "it is on");
        Assert.False(m.Queue(3, 20), "too short for a turn");
        Assert.True(m.Step(true, 1149, 1149, house, Length));
        Assert.Equal((2, 1149.0), (m.Song, m.Start));
        Assert.Empty(m.Queued);
        Assert.True(m.Step(false, 1200, double.NaN, house, Length));
        Assert.Equal(-1, m.Song);
        // a party: one after the other without a gap; a song that is gone is passed over
        Assert.True(m.Step(true, 2000, double.NaN, house, Length));
        Assert.True(m.Queue(9, 100));
        Assert.True(m.Queue(1, 60));
        Assert.False(m.Step(true, 2119, double.NaN, house, Length));
        Assert.True(m.Step(true, 2120.8, double.NaN, house, Length));
        Assert.Equal((1, 2120.0), (m.Song, m.Start));
        Assert.True(m.Step(true, 2180.5, double.NaN, house, Length));
        Assert.Equal((house, 2180.0), (m.Song, m.Start));
        // no song known at all: silent
        var none = new StageMusic();
        Assert.False(none.Step(true, 1, double.NaN, -1, Length));
        Assert.Equal(-1, none.Song);
    }

    [Fact]
    public void The_beams_sweep_the_floor_before_the_stage_and_never_leave_it()
    {
        // the real ballroom's rig, 4.7 m over a dance floor of 16.6 x 8.7 m, and a small room's; heads 2.4 m apart. Over a minute every pool (the whole ellipse) stays on the
        // floor (playtest of 22 Dec 2026, note 1), and over any two sweeps it crosses metres of it (18 Dec 2026, note 1)
        foreach (var (floor, height, least) in new[] { (new FloorRect(-4.35f, 2.2f, 4.35f, 18.8f), 4.7f, 3.5f), (new FloorRect(-3f, 2.5f, 3f, 6.5f), 2.8f, 1.2f) })
            foreach (var (head, x) in StageGeo.HeadXs(8f).Select((x, i) => (i, x)))
            {
                const float z = 1.7f;
                var patch = PartyRules.Patch(floor, x, z, height);
                float minX = float.MaxValue, maxX = float.MinValue, path = 0;
                (float X, float Z)? last = null;
                for (double t = 100; t < 160; t += 0.02)
                {
                    var spot = PartyRules.FloorSpot(head, t, patch);
                    var pool = LightPool.Of(spot.X - x, spot.Z - z, height, PartyRules.BeamHalf);
                    var (ex, ez) = pool.Extents;
                    Assert.True(x + pool.X - ex > floor.X0 - 0.01f && x + pool.X + ex < floor.X1 + 0.01f && z + pool.Z - ez > floor.Z0 - 0.01f && z + pool.Z + ez < floor.Z1 + 0.01f,
                        $"head {head}'s pool leaves the floor at {t:F2} s: middle {x + pool.X:F1}, {z + pool.Z:F1}, half {ex:F1} x {ez:F1}");
                    if (t < 103.7)
                    {
                        minX = Math.Min(minX, spot.X);
                        maxX = Math.Max(maxX, spot.X);
                        if (last is { } l) path += MathF.Sqrt(MathF.Pow(spot.X - l.X, 2) + MathF.Pow(spot.Z - l.Z, 2));
                        last = spot;
                    }
                }
                Assert.True(maxX - minX > least, $"head {head}'s spot sweeps {maxX - minX:F1} m across");
                Assert.True(path > 3 * least, $"head {head}'s spot travels {path:F1} m in two sweeps");
            }
    }

    [Fact]
    public void A_pool_of_light_is_where_the_cone_meets_the_floor()
    {
        foreach (var (dx, dz) in new[] { (0f, 0f), (3f, 0f), (-2f, 4f), (0f, 5f) })
        {
            const float h = 4.5f, half = 0.105f;
            var p = LightPool.Of(dx, dz, h, half);
            var len = MathF.Sqrt(dx * dx + dz * dz + h * h);
            float most = 0;
            for (int k = 0; k < 24; k++)
            {
                float a = k * MathF.PI / 12, along = MathF.Cos(a) * p.Long, side = MathF.Sin(a) * p.Wide;
                float x = p.X + p.DirX * along + p.DirZ * side, z = p.Z + p.DirZ * along - p.DirX * side;
                float d = MathF.Sqrt(x * x + z * z + h * h);
                Assert.Equal(half, MathF.Acos((x * dx + z * dz + h * h) / (d * len)), 3);
                most = Math.Max(most, d);
            }
            Assert.Equal(p.Far, most, 3);
        }
    }
}
