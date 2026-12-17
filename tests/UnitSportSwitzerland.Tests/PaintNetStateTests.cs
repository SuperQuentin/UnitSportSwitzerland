using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The pure halves of the paint arena's networking (#2408 phase 2, steps 11 and 12): src/PaintArena/PaintNetState.cs, the vitals a client mirrors and the notes a match makes.</summary>
public class PaintNetStateTests
{
    private static readonly ArenaLayout Dorf = ArenaLayout.Dorfplatz();

    /// <summary>A server's match at Playing with two players and a good number of splats in its log, and the batches it would send.</summary>
    private static PaintMatch Painted(out List<byte[]> batches, int shots = 14)
    {
        var m = new PaintMatch(new PaintMatchState(1, 100, 0), Dorf);
        m.Join(100, "a", 0, 0); m.Join(101, "b", 0, 0);
        m.Start(100, 1);
        for (int i = 0; i < 2; i++) m.Moved(i, m.SpawnOf(i).Position, new PaintPose(i == 0 ? PaintTeam.A : PaintTeam.B, false, false, false, 0, false, false, true, i), 4.9);
        m.Tick(0.016f, 6.0);
        double t = 6.0;
        var muzzle = m.SpawnOf(0).Position + new Vector3(0.5f, 1.4f, 0);
        batches = new();
        int sent = 0;
        for (ushort i = 1; i <= shots; i++, t += 0.17)
        {
            m.Fire(0, FireMsg.Make(i, muzzle, new Vector3(1, -0.25f, 0.1f * (i % 5 - 2)).Normalized(), 0f), t);
            for (int k = 0; k < 10; k++)
            {
                m.Tick(1f / 60f, t + k / 60.0);
                if (m.Log.Count > sent)
                {
                    var b = new byte[PaintWire.SplatHeader + (m.Log.Count - sent) * PaintWire.SplatSize];
                    PaintWire.PackSplats(1, (uint)sent, m.LogFrom(sent), b);
                    sent = m.Log.Count;
                    batches.Add(b);
                }
            }
        }
        for (int k = 0; k < 120; k++)
        {
            m.Tick(1f / 60f, t + k / 60.0);
            if (m.Log.Count > sent)
            {
                var b = new byte[PaintWire.SplatHeader + (m.Log.Count - sent) * PaintWire.SplatSize];
                PaintWire.PackSplats(1, (uint)sent, m.LogFrom(sent), b);
                sent = m.Log.Count;
                batches.Add(b);
            }
        }
        return m;
    }

    private static PaintClientSync Synced(PaintMatch m, byte match = 1)
    {
        var s = new PaintClientSync(Dorf, match);
        Assert.True(s.OnSnapshot(PaintWire.PackSnapshot(0, new PaintGrid(Dorf)), 0));
        return s;
    }

    [Fact]
    public void Splats_in_order_give_the_servers_grid_and_its_checksum_at_every_number()
    {
        var m = Painted(out var batches);
        Assert.True(batches.Count > 3 && m.Log.Count > 20);
        var s = Synced(m);
        foreach (var b in batches) Assert.Equal(PaintSyncVerdict.Ok, s.OnSplats(b));
        Assert.Equal((uint)m.Log.Count, s.Next);
        Assert.Equal(m.Grid.Checksum(), s.Grid.Checksum());
        Assert.Equal(PaintCheckVerdict.Same, s.OnCheck(new CheckMsg((uint)m.Log.Count, m.Grid.Checksum())));
        Assert.Equal(m.Grid.Count(PaintTeam.A), s.Grid.Confirmed.Count(PaintTeam.A));
    }

    [Fact]
    public void A_batch_that_repeats_what_was_applied_adds_only_what_is_new_and_one_that_skips_ahead_asks_for_a_snapshot()
    {
        var m = Painted(out var batches);
        var s = Synced(m);
        Assert.Equal(PaintSyncVerdict.Ok, s.OnSplats(batches[0]));
        Assert.Equal(PaintSyncVerdict.Ok, s.OnSplats(batches[0]));          // twice: nothing twice
        uint next = s.Next;
        Assert.Equal(PaintSyncVerdict.Gap, s.OnSplats(batches[2]));         // batch 1 never came
        Assert.Equal(next, s.Next);
        Assert.True(s.TakeResync(10));
        Assert.False(s.TakeResync(10.5), "at most one ask in two seconds");
        Assert.True(s.TakeResync(13), "it asks again while the snapshot has not come");
        Assert.True(s.OnSnapshot(m.Snapshot(), 13.2));
        Assert.False(s.TakeResync(20), "and not at all once it has");
        Assert.Equal((uint)m.Log.Count, s.Next);
        Assert.Equal(m.Grid.Checksum(), s.Grid.Checksum());
    }

    [Fact]
    public void Another_matchs_batch_is_dropped_before_it_is_read_and_a_batch_before_the_snapshot_waits_for_it()
    {
        var m = Painted(out var batches);
        var s = Synced(m, match: 2);   // this client is in match 2; the batches are match 1's
        Assert.Equal(PaintSyncVerdict.Foreign, s.OnSplats(batches[0]));
        Assert.Equal(1, s.Foreign);
        Assert.Equal(0u, s.Next);
        Assert.Equal(new PaintGrid(Dorf).Checksum(), s.Grid.Checksum());
        var fresh = new PaintClientSync(Dorf, 1);
        Assert.Equal(PaintSyncVerdict.NotSynced, fresh.OnSplats(batches[0]));
        Assert.True(fresh.TakeResync(0));
        Assert.Equal(PaintSyncVerdict.Malformed, s.OnSplats(new byte[] { 1, 2, 3 }));
        Assert.Equal(PaintSyncVerdict.Malformed, s.OnSplats(Array.Empty<byte>()));
    }

    [Fact]
    public void One_wrong_cell_is_found_by_the_checksum_and_a_snapshot_repairs_it()
    {
        var m = Painted(out var batches);
        var s = Synced(m);
        foreach (var b in batches) s.OnSplats(b);
        var check = new CheckMsg((uint)m.Log.Count, m.Grid.Checksum());
        int cell = Array.FindIndex(s.Grid.Confirmed.Cells, c => c != 0);
        s.Grid.Confirmed.Cells[cell] ^= 3;
        Assert.NotEqual(m.Grid.Checksum(), s.Grid.Checksum());
        Assert.Equal(PaintCheckVerdict.Differs, s.OnCheck(check));
        Assert.True(s.TakeResync(5));
        Assert.True(s.OnSnapshot(m.Snapshot(), 5.2));
        Assert.Equal(m.Grid.Checksum(), s.Grid.Checksum());
        Assert.Equal(PaintCheckVerdict.Same, s.OnCheck(check));
        Assert.Equal(1, s.Differs);
    }

    [Fact]
    public void A_check_for_a_number_the_client_has_not_reached_is_a_gap_and_one_it_has_passed_is_ignored()
    {
        var m = Painted(out var batches);
        var s = Synced(m);
        s.OnSplats(batches[0]);
        Assert.Equal(PaintCheckVerdict.Behind, s.OnCheck(new CheckMsg((uint)m.Log.Count, m.Grid.Checksum())));
        Assert.True(s.TakeResync(1));
        Assert.Equal(PaintCheckVerdict.Ahead, s.OnCheck(new CheckMsg(s.Next - 1, 0)));
        Assert.Equal(PaintCheckVerdict.NotSynced, new PaintClientSync(Dorf, 1).OnCheck(new CheckMsg(0, 0)));
    }

    [Fact]
    public void A_snapshot_that_does_not_fit_changes_nothing()
    {
        var m = Painted(out var batches);
        var s = Synced(m);
        foreach (var b in batches) s.OnSplats(b);
        uint sum = s.Grid.Checksum();
        var bad = m.Snapshot();
        bad[^1] ^= 0xFF; bad[^2] ^= 0xFF;
        Assert.False(s.OnSnapshot(bad.AsSpan(0, bad.Length / 2), 1));
        Assert.False(s.OnSnapshot(new byte[] { 9, 9, 9 }, 1));
        Assert.Equal(sum, s.Grid.Checksum());
    }

    [Fact]
    public void A_late_joiner_after_a_snapshot_and_the_batches_since_has_the_servers_checksum_while_the_match_runs_on()
    {
        var m = Painted(out var batches);
        var late = Synced(m);
        Assert.True(late.OnSnapshot(m.Snapshot(), 20));
        Assert.Equal(m.Grid.Checksum(), late.Grid.Checksum());
        // more paint after the snapshot: the next batch starts at its number
        var muzzle = m.SpawnOf(0).Position + new Vector3(0.5f, 1.4f, 0);
        double t = 30;
        for (ushort i = 100; i < 106; i++, t += 0.17) m.Fire(0, FireMsg.Make(i, muzzle, new Vector3(1, -0.3f, -0.2f).Normalized(), 0f), t);
        for (int k = 0; k < 120; k++) m.Tick(1f / 60f, t + k / 60.0);
        int from = (int)late.Next;
        Assert.True(m.Log.Count > from);
        var b = new byte[PaintWire.SplatHeader + (m.Log.Count - from) * PaintWire.SplatSize];
        PaintWire.PackSplats(1, (uint)from, m.LogFrom(from), b);
        Assert.Equal(PaintSyncVerdict.Ok, late.OnSplats(b));
        Assert.Equal(m.Grid.Checksum(), late.Grid.Checksum());
    }

    [Fact]
    public void Two_matches_never_cross_each_other_whatever_arrives()
    {
        var one = Painted(out var b1, shots: 14);
        var two = Painted(out var b2, shots: 5);
        var c1 = Synced(one, 1);
        var c2 = Synced(two, 2);
        foreach (var b in b1.Concat(b2)) { c1.OnSplats(b); }          // everything of both reaches client 1
        foreach (var b in b2.Concat(b1)) { c2.OnSplats(b); }
        Assert.Equal(one.Grid.Checksum(), c1.Grid.Checksum());
        Assert.Equal(PaintSyncVerdict.Foreign, c2.OnSplats(b1[0]));
        Assert.NotEqual(c1.Grid.Checksum(), c2.Grid.Checksum());
    }

    [Fact]
    public void A_peers_message_budget_lets_a_burst_through_then_the_rate_and_refills()
    {
        var b = new PaintMsgBucket();
        int taken = 0;
        for (int i = 0; i < 200; i++) if (b.TryTake(1.0)) taken++;
        Assert.Equal((int)PaintMsgBucket.Depth, taken);
        Assert.False(b.TryTake(1.0));
        int later = 0;
        for (int i = 0; i < 50; i++) if (b.TryTake(2.0)) later++;
        Assert.InRange(later, (int)PaintMsgBucket.PerSecond - 1, (int)PaintMsgBucket.PerSecond + 1);
    }

    [Fact]
    public void Refusals_are_told_once_and_then_counted_in_a_line_every_five_seconds()
    {
        var r = new PaintRefusals();
        var sb = new StringBuilder();
        Assert.True(r.Add(7, "fire:Rate", 10));
        for (int i = 0; i < 500; i++) Assert.False(r.Add(7, "fire:Rate", 10 + i * 0.001));
        Assert.True(r.Add(7, "claim:UnknownShot", 10.2));
        Assert.True(r.Add(8, "fire:Rate", 10.3));
        Assert.False(r.Drain(11, sb));
        Assert.True(r.Drain(15.1, sb));
        Assert.Contains("peer 7 fire:Rate x501", sb.ToString());
        Assert.DoesNotContain("claim", sb.ToString());   // seen once: told when it came
        Assert.Equal(503, r.Total);
        sb.Clear();
        Assert.False(r.Drain(40, sb));
        Assert.True(r.Add(7, "fire:Rate", 41), "a new window tells the first again");
    }

    [Fact]
    public void The_lag_holds_everything_in_order_and_parses_its_flag()
    {
        var lag = new PaintLag { Delay = 0.08, Jitter = 0.03 };
        var seen = new List<int>();
        for (int i = 0; i < 40; i++) { int n = i; lag.Post(i * 0.01, () => seen.Add(n)); }
        lag.Pump(0.05);
        Assert.Empty(seen);
        lag.Pump(10);
        Assert.Equal(Enumerable.Range(0, 40), seen);   // jitter never reorders a reliable channel
        var off = new PaintLag();
        int ran = 0;
        off.Post(0, () => ran++);
        Assert.Equal(1, ran);
        var parsed = PaintLag.Parse("80,20")!;
        Assert.Equal((0.08, 0.02), (parsed.Delay, parsed.Jitter));
        Assert.Equal(0.04, PaintLag.Parse("40")!.Delay);
        Assert.Null(PaintLag.Parse("")); Assert.Null(PaintLag.Parse("abc")); Assert.Null(PaintLag.Parse("-5")); Assert.Null(PaintLag.Parse("80,200")); Assert.Null(PaintLag.Parse("99999"));
    }

    [Fact]
    public void A_mirrored_player_is_hurt_healed_and_brought_back_only_by_the_server()
    {
        var v = new PaintVitals { Mirrored = true };
        Assert.False(v.Tick(1f, onEnemyPaint: true, swimming: false, firing: false));
        Assert.Equal(PaintTuning.HealthMax, v.Health);                      // enemy paint is the server's to count
        v.Take(60f, 0f, tank: 40f);
        Assert.Equal((60f, 40f), (v.Health, v.Tank));
        v.Down();
        Assert.False(v.Alive);
        for (int i = 0; i < 20; i++) Assert.False(v.Tick(1f, false, false, false));   // 20 s later: still down
        Assert.False(v.Alive);
        v.Take(100f, 0f, 100f);
        Assert.False(v.Alive, "a vitals message does not bring the dead back");
        v.Respawn();
        Assert.True(v.Alive);
        Assert.Equal((PaintTuning.HealthMax, PaintTuning.ProtectSeconds), (v.Health, v.Protected));
        v.Take(500f, -3f, tank: 999f);
        Assert.Equal((PaintTuning.HealthMax, 0f, PaintTuning.TankMax), (v.Health, v.Protected, v.Tank));
    }

    [Fact]
    public void A_charge_the_server_clamps_a_dive_it_cannot_see_paint_for_and_a_move_it_refuses_are_noted_for_the_log()
    {
        var m = Painted(out _, shots: 1);
        m.Events.Clear();
        var muzzle = m.SpawnOf(0).Position + new Vector3(0.5f, 1.4f, 0);
        m.Tick(0.016f, 20);
        m.Fire(0, FireMsg.Make(500, muzzle, Vector3.Right, 0f), 20.0);
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, FireMsg.Make(501, muzzle, Vector3.Right, 1f), 20.1));   // full charge 0.1 s after a shot
        Assert.Contains(m.Events, e => e.Kind == PaintEventKind.Note && e.Value == (int)PaintNote.ChargeClamped);
        var shot = m.Events.Last(e => e.Kind == PaintEventKind.Shot).Shot;
        Assert.True(shot.Charge < 120, $"sent as {shot.Charge} of 255");

        m.Events.Clear();
        var feet = m.SpawnOf(0).Position;
        var diving = new PaintPose(PaintTeam.A, true, true, false, 0, false, false, true, 0);
        m.Moved(0, feet, diving, 21.0);
        Assert.Contains(m.Events, e => e.Kind == PaintEventKind.Note && e.Value == (int)PaintNote.DiveNoPaint);
        m.Events.Clear();
        m.Moved(0, feet + new Vector3(0, 3.5f, 0), diving with { Dive = false, InPaint = false }, 21.1);
        Assert.Contains(m.Events, e => e.Kind == PaintEventKind.Note && e.Value == (int)PaintNote.MoveTooHigh);
    }
}
