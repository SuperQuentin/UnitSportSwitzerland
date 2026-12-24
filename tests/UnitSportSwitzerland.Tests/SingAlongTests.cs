using System;
using UnitSport.Audio.Cd;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2501 part C: the singer-led director, the guest on the stage and the lead turning to them (src/Concert/VocalMap, StageGuest, LeadGaze, ShotPicker, linked in).</summary>
public class SingAlongTests
{
    // ---- the vocal map ---------------------------------------------------------------------------------

    private static byte[] Lane(params (double From, double To)[] parts)
    {
        var lane = new byte[(int)(60 * VocalMap.Rate)];
        foreach (var (a, b) in parts)
            for (int i = (int)(a * VocalMap.Rate); i < (int)(b * VocalMap.Rate); i++) lane[i] = 200;
        return lane;
    }

    [Fact]
    public void A_breath_between_phrases_stays_in_the_part_and_a_blip_does_not()
    {
        var map = new VocalMap(Lane((5, 10), (10.8, 15), (30, 30.2)), 1);
        Assert.True(map.SungAt(7));
        Assert.True(map.SungAt(10.4), "0.8 s of silence between two phrases is bridged");
        Assert.False(map.SungAt(20));
        Assert.False(map.SungAt(30.1), "a 0.2 s blip is not a sung part");
        Assert.InRange(map.SongShare, 0.15f, 0.2f);
    }

    [Fact]
    public void A_long_silence_ends_the_part_and_the_share_counts_the_window()
    {
        var map = new VocalMap(Lane((0, 10), (14, 20)), 1);
        Assert.False(map.SungAt(12));
        Assert.Equal(1f, map.Share(2, 8), 3);
        Assert.Equal(0.5f, map.Share(8, 12), 2);
        Assert.Equal(0f, map.Share(25, 30));
        Assert.Equal(0f, map.Share(5, 5));
    }

    [Fact]
    public void No_vocal_is_never_sung()
    {
        Assert.Equal(0f, VocalMap.None.SongShare);
        Assert.False(VocalMap.None.SungAt(3));
        Assert.Equal(0f, VocalMap.None.Share(0, 10));
        // the stride is the lane's: the level is the first byte of each frame
        var six = new byte[6 * 200];
        for (int i = 0; i < 200; i++) six[i * 6] = 255;
        Assert.True(new VocalMap(six, 6).SungAt(5));
    }

    // ---- the guest on the stage ---------------------------------------------------------------------------

    private static readonly DeckArea Deck = new(-10f, 10f, -8f, 0f, 2.5f);

    private static void Run(StageGuest g, float seconds, GuestCandidate[] players, bool leadSings = true, float dt = 0.05f)
    {
        for (float t = 0; t < seconds; t += dt) g.Step(players, Deck, 0f, -3f, leadSings, dt);
    }

    private static GuestCandidate On(long id, float x, bool sing = true, float z = -3f) => new(id, x, z, 0f, sing);

    [Fact]
    public void Attention_rises_over_a_few_seconds_of_singing_and_not_before()
    {
        var g = new StageGuest();
        Run(g, 1f, new[] { On(7, 3f) });
        Assert.Equal(7, g.Id);
        Assert.InRange(g.Attention, 0.01f, 0.2f);
        Run(g, 1.5f, new[] { On(7, 3f) });
        Assert.InRange(g.Attention, 0.2f, 0.8f);
        Run(g, 3f, new[] { On(7, 3f) });
        Assert.Equal(1f, g.Attention, 3);
        Assert.True(g.Engaged);
    }

    [Fact]
    public void Nothing_without_singing_on_the_deck_in_a_sung_part()
    {
        var quiet = new StageGuest();
        Run(quiet, 10f, new[] { On(1, 3f, sing: false) });
        Assert.Equal(0f, quiet.Attention);
        Assert.Equal(0, quiet.Id);
        var off = new StageGuest();
        Run(off, 10f, new[] { On(1, 30f) });
        Assert.Equal(0f, off.Attention);
        var instrumental = new StageGuest();
        Run(instrumental, 10f, new[] { On(1, 3f) }, leadSings: false);
        Assert.Equal(0f, instrumental.Attention);
        // below the deck, in the pit
        var pit = new StageGuest();
        Run(pit, 10f, new[] { new GuestCandidate(1, 3f, -3f, -2f, true) });
        Assert.Equal(0f, pit.Attention);
    }

    [Fact]
    public void A_pause_between_phrases_does_not_drop_it_and_a_long_stop_lets_it_go_gradually()
    {
        var g = new StageGuest();
        Run(g, 8f, new[] { On(1, 3f) });
        Assert.Equal(1f, g.Attention, 3);
        Run(g, 2f, new[] { On(1, 3f, sing: false) });
        Assert.True(g.Engaged, "a two second pause is still singing along");
        Assert.Equal(1f, g.Attention, 3);
        // then a real stop: the attention falls over about six seconds, never in a jump
        float was = g.Attention;
        for (int i = 0; i < 400; i++)
        {
            g.Step(new[] { On(1, 3f, sing: false) }, Deck, 0f, -3f, true, 0.05f);
            Assert.InRange(was - g.Attention, 0f, 0.05f);
            was = g.Attention;
        }
        Assert.Equal(0f, g.Attention);
        Assert.Equal(0, g.Id);
    }

    [Fact]
    public void The_sung_part_ending_lets_it_go_after_the_lead_hold()
    {
        var g = new StageGuest();
        Run(g, 8f, new[] { On(1, 3f) });
        Run(g, 1f, new[] { On(1, 3f) }, leadSings: false);
        Assert.True(g.Engaged, "the lead's part goes on 2 s after the voice stops");
        Run(g, 4f, new[] { On(1, 3f) }, leadSings: false);
        Assert.False(g.Engaged);
        Assert.InRange(g.Attention, 0.01f, 0.99f);
    }

    [Fact]
    public void The_deck_edge_has_a_hysteresis_band()
    {
        var g = new StageGuest();
        // 0.2 m inside the right edge: not in (the box is shrunk 0.3 m to let a body in)
        Run(g, 3f, new[] { On(1, 9.8f) });
        Assert.Equal(0f, g.Attention);
        // 0.5 m inside: in
        Run(g, 3f, new[] { On(1, 9.5f) });
        Assert.True(g.Engaged);
        // out 0.4 m past the edge: still in (put out only 0.7 m past), so a body swaying on the edge does not flicker
        for (int i = 0; i < 100; i++) { g.Step(new[] { On(1, i % 2 == 0 ? 9.8f : 10.4f) }, Deck, 0f, -3f, true, 0.05f); Assert.True(g.Engaged); }
        Run(g, 0.2f, new[] { On(1, 10.9f) });
        Assert.False(g.Engaged);
    }

    [Fact]
    public void Of_two_singers_the_nearest_the_lead_keeps_it_until_another_is_clearly_nearer()
    {
        var g = new StageGuest();
        var both = new[] { On(1, 2f), On(2, 4f) };
        Run(g, 3f, both);
        Assert.Equal(1, g.Id);
        // the order of the list is nothing
        Run(g, 3f, new[] { On(2, 4f), On(1, 2f) });
        Assert.Equal(1, g.Id);
        // the second comes a little nearer than the first: no change
        Run(g, 5f, new[] { On(1, 2f), On(2, 1.5f) });
        Assert.Equal(1, g.Id);
        // clearly nearer (more than 1.5 m), after the dwell: it takes over, the attention carried and not restarted
        float a = g.Attention;
        Run(g, 4f, new[] { On(1, 5f), On(2, 0.5f) });
        Assert.Equal(2, g.Id);
        Assert.True(g.Attention >= a - 0.01f);
    }

    [Fact]
    public void A_player_who_leaves_or_respawns_mid_hold_is_safe_and_fades_where_they_stood()
    {
        var g = new StageGuest();
        Run(g, 8f, new[] { On(1, 3f) });
        // gone from the list altogether
        g.Step(ReadOnlySpan<GuestCandidate>.Empty, Deck, 0f, -3f, true, 0.05f);
        Assert.False(g.Engaged);
        Assert.Equal(3f, g.X);
        Assert.InRange(g.Attention, 0.9f, 1f);
        for (int i = 0; i < 160; i++) g.Step(ReadOnlySpan<GuestCandidate>.Empty, Deck, 0f, -3f, true, 0.05f);
        Assert.Equal(0f, g.Attention);
        Assert.Equal(0, g.Id);
        // a respawn far away and a not-a-number position
        var h = new StageGuest();
        Run(h, 8f, new[] { On(1, 3f) });
        h.Step(new[] { new GuestCandidate(1, 500f, 900f, 0f, true), new GuestCandidate(2, float.NaN, 0f, 0f, true) }, Deck, 0f, -3f, true, 0.05f);
        Assert.False(h.Engaged);
        Assert.True(float.IsFinite(h.X) && float.IsFinite(h.Attention));
        // a zero, a negative or a huge frame time changes nothing it should not
        h.Step(new[] { On(1, 3f) }, Deck, 0f, -3f, true, 0f);
        h.Step(new[] { On(1, 3f) }, Deck, 0f, -3f, true, -1f);
        h.Step(new[] { On(1, 3f) }, Deck, 0f, -3f, true, 99f);
        Assert.InRange(h.Attention, 0f, 1f);
    }

    [Fact]
    public void More_candidates_than_it_can_hold_do_not_overflow()
    {
        var crowd = new GuestCandidate[40];
        for (int i = 0; i < crowd.Length; i++) crowd[i] = On(i + 1, -9f + i * 0.4f, sing: i % 3 == 0);
        var g = new StageGuest();
        Run(g, 5f, crowd);
        Assert.InRange(g.Attention, 0f, 1f);
    }

    // ---- the lead turning ---------------------------------------------------------------------------------

    private static LeadGaze Turn(float bearing, float attention, float seconds, out float maxBodySpeed, double t0 = 0.0, uint seed = 7u)
    {
        var gaze = new LeadGaze();
        float prev = 0f;
        maxBodySpeed = 0f;
        for (float t = 0; t < seconds; t += 0.02f)
        {
            gaze.Step(0.02f, bearing, attention, t0 + t, seed);
            maxBodySpeed = MathF.Max(maxBodySpeed, MathF.Abs(gaze.Body - prev) / 0.02f);
            prev = gaze.Body;
        }
        return gaze;
    }

    [Fact]
    public void The_neck_never_turns_past_its_limit_and_the_body_takes_the_rest()
    {
        foreach (float bearing in new[] { 0.3f, 0.9f, 1.6f, 2.5f, -1.2f, -3f })
        {
            var gaze = new LeadGaze();
            for (float t = 0; t < 30f; t += 0.02f)
            {
                gaze.Step(0.02f, bearing, 1f, t, 3u);
                Assert.InRange(gaze.Head, -LeadGaze.HeadMax - 1e-4f, LeadGaze.HeadMax + 1e-4f);
                Assert.InRange(gaze.Body, -LeadGaze.BodyMax - 1e-4f, LeadGaze.BodyMax + 1e-4f);
                Assert.InRange(gaze.Eyes, -1f, 1f);
            }
        }
        // a guest well to the side: the head is at its easy limit or past it and the body has turned
        var side = Turn(1.5f, 1f, 3f, out _, 0.0, 1u);
        Assert.True(MathF.Abs(side.Body) > 0.4f);
        Assert.True(MathF.Abs(side.Head) < LeadGaze.HeadMax + 1e-4f);
    }

    [Fact]
    public void The_eyes_go_first_then_the_head_then_the_body()
    {
        var gaze = new LeadGaze();
        double first(Func<LeadGaze, bool> reached)
        {
            gaze.Reset();
            for (float t = 0; t < 12f; t += 0.02f)
            {
                // a guest 70 degrees to the left, the attention ramping 0 -> 1 over 4 s
                gaze.Step(0.02f, 1.2f, MathF.Min(1f, t / 4f), 0.0, 5u);
                if (reached(gaze)) return t;
            }
            return 99;
        }
        double eyes = first(g => g.Eyes > 0.5f), head = first(g => g.Head > 0.3f), body = first(g => g.Body > 0.3f);
        Assert.True(eyes < head, $"eyes {eyes} before head {head}");
        Assert.True(head < body, $"head {head} before body {body}");
    }

    [Fact]
    public void The_turn_is_rate_limited_and_nothing_without_attention()
    {
        // a guest suddenly at 80 degrees, at full attention: the body still turns no faster than its limit
        var gaze = Turn(1.4f, 1f, 8f, out float speed, 0.0, 9u);
        Assert.True(speed <= LeadGaze.BodyRate + 1e-3f, $"body {speed} rad/s");
        var none = Turn(1.4f, 0f, 8f, out _);
        Assert.Equal(0f, none.Body);
        Assert.Equal(0f, none.Head);
        Assert.Equal(0f, none.Eyes, 3);
        Assert.NotEqual(0f, gaze.Head);
    }

    [Fact]
    public void The_lead_looks_back_to_the_crowd_now_and_then_and_every_peer_does_so_together()
    {
        int stare = 0, total = 0;
        for (double t = 0; t < 600; t += 0.5, total++) if (LeadGaze.Staring(t, 11u)) stare++;
        float share = stare / (float)total;
        Assert.InRange(share, 0.55f, 0.9f);
        // the longest glance back is short
        double run = 0, longest = 0;
        for (double t = 0; t < 600; t += 0.1)
        {
            run = LeadGaze.Staring(t, 11u) ? 0 : run + 0.1;
            longest = Math.Max(longest, run);
        }
        Assert.InRange(longest, 0.5, 3.2);
        for (double t = 0; t < 100; t += 0.37) Assert.Equal(LeadGaze.Staring(t, 11u), LeadGaze.Staring(t, 11u));
    }

    // ---- the director ---------------------------------------------------------------------------------------

    /// <summary>The eleven rigs as the stage builds them: FOH long lens 0, pit dolly 1, side track 2, wire 3, jib 4, steadicam 5, crowd 6, three wides, the artist's own head-cam.</summary>
    /// <summary>The real rigs' capabilities: the FOH lens, the pit dolly, the jib and the wire cam are frontal; the side track and the steadicam are not.</summary>
    private static ShotRigs FrontRigs()
    {
        var r = Rigs();
        r.Frontal = new[] { true, true, false, true, true, false, false, false, false, false, false };
        r.FullOk = new[] { true, true, true, true, true, false, false, false, false, false, false };
        return r;
    }

    [Fact]
    public void A_face_or_a_bust_is_never_taken_from_a_side_camera_and_a_full_figure_from_a_back_one()
    {
        var rigs = FrontRigs();
        var kinds = new Dictionary<ShotKind, int>();
        for (int c = 0; c < 3000; c++)
        {
            var shot = ShotPicker.Pick(c, 77u, ShowSection.Groove, true, SongFeel.Neutral, 0f, rigs);
            if (!shot.OnLead) continue;
            kinds[shot.Kind] = kinds.GetValueOrDefault(shot.Kind) + 1;
            if (shot.Kind != ShotKind.Full) Assert.True(rigs.CanFace(shot.Cam), $"{shot.Kind} from camera {shot.Cam}");
            Assert.True(rigs.CanFull(shot.Cam), $"{shot.Kind} from camera {shot.Cam}");
            Assert.True(rigs.MinView[shot.Cam] <= shot.View + 1e-4f || shot.Kind == ShotKind.Full, $"{shot.Kind} from camera {shot.Cam} with reach {rigs.MinView[shot.Cam]}");
        }
        Assert.True(kinds.GetValueOrDefault(ShotKind.Face) > 100 && kinds.GetValueOrDefault(ShotKind.Bust) > 100 && kinds.GetValueOrDefault(ShotKind.Full) > 100, string.Join(", ", kinds));
    }

    [Fact]
    public void With_no_front_camera_free_the_best_front_long_lens_is_taken_not_a_side_one()
    {
        var rigs = FrontRigs();
        // only the long lens (0) can face the lead, and it cannot frame a face: a looser shot from it
        for (int i = 1; i < 11; i++) rigs.Frontal[i] = false;
        for (int c = 0; c < 400; c++)
        {
            var shot = ShotPicker.Pick(c, 5u, ShowSection.Groove, true, SongFeel.Tender, 0f, rigs);
            if (!shot.OnLead) continue;
            Assert.True(rigs.CanFull(shot.Cam));
            if (shot.Kind != ShotKind.Full) Assert.True(rigs.CanFace(shot.Cam));
        }
    }

    [Fact]
    public void A_close_shot_is_taken_only_from_a_rig_that_will_see_the_face_through_the_cut()
    {
        var rigs = FrontRigs();
        rigs.Off = new float[rigs.Count * 3];
        // by the lead's plan, the dolly (1) will be behind them and the jib (4) off to their side
        foreach (var (rig, off) in new[] { (1, 3f), (4, 1.4f) })
            for (int k = 0; k < 3; k++) rigs.Off[rig * 3 + k] = off;
        int close = 0;
        for (int c = 0; c < 2000; c++)
        {
            var shot = ShotPicker.Pick(c, 77u, ShowSection.Groove, true, SongFeel.Neutral, 0f, rigs);
            if (!shot.OnLead) continue;
            close++;
            Assert.True(shot.Cam is not (1 or 4), $"{shot.Kind} from camera {shot.Cam}");
        }
        Assert.True(close > 1000);
        // nobody sees them: no close shot of the back of their head
        Array.Fill(rigs.Off, 3f);
        for (int c = 0; c < 400; c++) Assert.False(ShotPicker.Pick(c, 77u, ShowSection.Groove, true, SongFeel.Neutral, 0f, rigs).OnLead);
    }

    [Theory]
    [InlineData(0.9f)]
    [InlineData(-0.9f)]
    [InlineData(2.7f)]
    public void At_full_attention_the_head_and_the_body_point_at_the_guest_up_to_their_limits(float bearing)
    {
        var gaze = new LeadGaze();
        int total = 0, on = 0;
        float since = 0f;
        for (float t = 0; t < 40f; t += 0.02f)
        {
            gaze.Step(0.02f, bearing, 1f, t, 31u);
            bool st = LeadGaze.Staring(t, 31u);
            since = st ? since + 0.02f : 0f;
            if (t < 12f || since < 3.0f || !LeadGaze.Staring(t + 0.3, 31u)) continue;
            total++;
            float reach = MathF.Min(MathF.Abs(bearing), LeadGaze.HeadMax + LeadGaze.BodyMax);
            float got = (gaze.Body + gaze.Head) * MathF.Sign(bearing);
            if (MathF.Abs(got - reach) < 0.26f) on++;
        }
        Assert.True(total > 100);
        Assert.True(on > total * 0.9f, $"{on}/{total} (bearing {bearing})");
    }

    private static ShotRigs Rigs(params int[] operated)
    {
        float inf = float.PositiveInfinity;
        var r = new ShotRigs
        {
            Count = 11,
            MinView = new[] { 2.4f, 0.4f, 1.0f, 1.2f, 0.5f, 0.3f, inf, inf, inf, inf, inf },
            Operated = new bool[11], Wide = new bool[11],
        };
        r.Wide[7] = r.Wide[8] = r.Wide[9] = true;
        foreach (int o in operated) r.Operated[o] = true;
        return r;
    }

    private static int OnLeadCount(bool singerLed, ShowSection s, SongFeel f, ShotRigs rigs, uint seed, int cuts = 400)
    {
        int n = 0;
        for (int c = 0; c < cuts; c++) if (ShotPicker.Pick(c, seed, s, singerLed, f, 0f, rigs).OnLead) n++;
        return n;
    }

    [Fact]
    public void A_sung_part_is_mostly_close_shots_of_the_singer_an_instrumental_none()
    {
        var rigs = Rigs();
        foreach (var s in new[] { ShowSection.Calm, ShowSection.Groove, ShowSection.Chorus, ShowSection.Peak })
        {
            int sung = OnLeadCount(true, s, SongFeel.Joyful, rigs, 5u), inst = OnLeadCount(false, s, SongFeel.Joyful, rigs, 5u);
            Assert.True(sung >= 300, $"{s}: {sung}/400 sung cuts on the singer");
            Assert.Equal(0, inst);
        }
    }

    [Fact]
    public void A_crew_camera_keeps_its_cuts_and_is_never_reframed()
    {
        var rigs = Rigs(6);   // somebody runs the crowd camera
        int crew = 0;
        for (int c = 0; c < 200; c++)
        {
            var shot = ShotPicker.Pick(c, 9u, ShowSection.Chorus, true, SongFeel.Joyful, 0f, rigs);
            if (shot.Cam == 6) { crew++; Assert.Equal(ShotKind.Default, shot.Kind); Assert.True(ShotPicker.CrewCut(c, true)); }
            // no other cut goes to it
            else Assert.NotEqual(6, shot.Cam);
        }
        Assert.InRange(crew, 40, 60);
        // not a singer on a camera a person works
        var rigs2 = Rigs(1, 5);
        for (int c = 0; c < 200; c++)
        {
            var shot = ShotPicker.Pick(c, 9u, ShowSection.Groove, true, SongFeel.Tender, 0f, rigs2);
            if (!ShotPicker.CrewCut(c, true)) Assert.False(rigs2.Operated[shot.Cam]);
        }
    }

    [Fact]
    public void No_shot_follows_itself_and_every_peer_picks_the_same()
    {
        var a = Rigs();
        var b = Rigs();
        foreach (var feel in new[] { SongFeel.Tender, SongFeel.Joyful, SongFeel.Intense })
            for (int c = 1; c < 500; c++)
            {
                float guest = c % 7 < 3 ? 0f : 0.8f;
                var shot = ShotPicker.Pick(c, 12345u, ShowSection.Chorus, true, feel, guest, a);
                Assert.Equal(shot, ShotPicker.Pick(c, 12345u, ShowSection.Chorus, true, feel, guest, b));
                Assert.NotEqual(shot, ShotPicker.Pick(c - 1, 12345u, ShowSection.Chorus, true, feel, c % 7 - 1 < 3 ? 0f : 0.8f, a));
            }
        // the old rota is what it was
        for (int c = 1; c < 500; c++)
        {
            uint L(int k) { uint h = (uint)(k * 2654435761u ^ 77u); return h ^ (h >> 15); }
            int cam = (int)(L(c) % 11u);
            if (cam == (int)(L(c - 1) % 11u)) cam = (cam + 1) % 11;
            if (cam is 7 or 8 or 9) cam = (cam + 4) % 11;
            Assert.Equal(cam, ShotPicker.Pick(c, 77u, ShowSection.Peak, false, SongFeel.Neutral, 0.9f, a).Cam);
        }
    }

    [Fact]
    public void Tender_songs_get_closer_shots_and_longer_ones_than_intense_songs()
    {
        var rigs = Rigs();
        int Faces(SongFeel f)
        {
            int n = 0;
            for (int c = 0; c < 600; c++) if (ShotPicker.Pick(c, 3u, ShowSection.Calm, true, f, 0f, rigs).Kind == ShotKind.Face) n++;
            return n;
        }
        Assert.True(Faces(SongFeel.Tender) > Faces(SongFeel.Intense));
        foreach (var s in new[] { ShowSection.Calm, ShowSection.Groove, ShowSection.Chorus, ShowSection.Peak })
        {
            Assert.True(ShotPicker.Bars(s, SongFeel.Tender, true) >= ShotPicker.Bars(s, SongFeel.Joyful, true));
            Assert.True(ShotPicker.Bars(s, SongFeel.Joyful, true) >= ShotPicker.Bars(s, SongFeel.Intense, true));
            Assert.True(ShotPicker.Bars(s, SongFeel.Intense, true) >= 1);
            // unsung, the old rota
            Assert.Equal(s switch { ShowSection.Calm => 8, ShowSection.Groove => 4, ShowSection.Chorus => 2, _ => 1 }, ShotPicker.Bars(s, SongFeel.Tender, false));
        }
    }

    [Fact]
    public void A_guest_takes_a_share_of_the_cuts_that_grows_with_attention_and_never_all()
    {
        var rigs = Rigs();
        int Share(float attention)
        {
            int n = 0;
            for (int c = 0; c < 1000; c++)
                if (ShotPicker.Pick(c, 21u, ShowSection.Chorus, true, SongFeel.Joyful, attention, rigs).Kind is ShotKind.Guest or ShotKind.TwoShot) n++;
            return n;
        }
        Assert.Equal(0, Share(0f));
        int low = Share(0.3f), high = Share(0.7f), full = Share(1f);
        Assert.True(low > 0 && low < high && high < full, $"{low} < {high} < {full}");
        Assert.InRange(full, 420, 580);
        // both kinds appear: the guest alone, and two-shots with the lead
        bool alone = false, two = false;
        for (int c = 0; c < 400; c++)
        {
            var k = ShotPicker.Pick(c, 21u, ShowSection.Chorus, true, SongFeel.Joyful, 1f, rigs).Kind;
            alone |= k == ShotKind.Guest; two |= k == ShotKind.TwoShot;
        }
        Assert.True(alone && two);
    }

    [Fact]
    public void A_song_is_led_by_its_singer_only_when_enough_of_it_is_sung()
    {
        Assert.False(ShotPicker.IsSingerLed(0.05f, 1f));
        Assert.False(ShotPicker.IsSingerLed(0.6f, 0.2f));
        Assert.True(ShotPicker.IsSingerLed(0.6f, 0.9f));
        Assert.False(ShotPicker.IsSingerLed(0f, 0f));
    }
}
