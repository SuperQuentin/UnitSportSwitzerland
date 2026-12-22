using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A whole match through <see cref="PaintMatch"/> with eight scripted players (#2408 phase 2): the server's grid and a client's grid that is fed only
/// by packed splat batches end with the same checksum and score, a late joiner catches up by snapshot, and the numbers the design only estimated are
/// printed: splats and bytes a second and the server's own CPU time.
/// </summary>
public class PaintMatchSimTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const float Dt = 1f / 60f;

    private sealed class Bot
    {
        public int Slot;
        public PaintTeam Team;
        public Vector3 Pos, Goal;
        public Random Rng = new(1);
        public ushort Seq;
        public bool Alive = true, Firing;
        public double NextFire, LastFire = -99, NextCharged = 10;
        public readonly List<(PaintArc Arc, ushort Seq)> Arcs = new();
    }

    private static PaintPose Pose(Bot b) => new(b.Team, false, false, false, 0, b.Firing, false, b.Alive, b.Slot);

    /// <summary>Points of the arena's floor where a body fits: nothing solid within 0.4 m at foot, belly or head height.</summary>
    private static List<Vector3> FreeFloor(ArenaLayout layout)
    {
        var free = new List<Vector3>();
        for (float x = -22.5f; x <= 22.5f; x += 1f)
            for (float z = -14.5f; z <= 14.5f; z += 1f)
            {
                bool ok = true;
                foreach (float y in new[] { 0.1f, 0.9f, 1.7f })
                    foreach (var (dx, dz) in new[] { (0f, 0f), (0.4f, 0f), (-0.4f, 0f), (0f, 0.4f), (0f, -0.4f) })
                    {
                        var mm = new Vector3I((int)MathF.Round((x + dx) * 1000f), (int)MathF.Round(y * 1000f), (int)MathF.Round((z + dz) * 1000f));
                        foreach (var box in layout.Boxes)
                            if (box.Contains(mm, true) && box.Center.Y > 0f) ok = false;
                    }
                if (ok) free.Add(new Vector3(x, 0, z));
            }
        return free;
    }

    private static bool Clear(ArenaLayout layout, Vector3 a, Vector3 b) =>
        !layout.Raycast(a + Vector3.Up * 0.5f, b + Vector3.Up * 0.5f, out _, out _, out _) && !layout.Raycast(a + Vector3.Up * 1.2f, b + Vector3.Up * 1.2f, out _, out _, out _);

    [Fact]
    public void Eight_scripted_players_play_a_whole_match_and_the_clients_paint_matches_the_servers()
    {
        var dorf = ArenaLayout.Dorfplatz();
        var free = FreeFloor(dorf);
        Assert.True(free.Count > 200, $"{free.Count} free points");
        // the first arena's boxes with spawns on the floor, so the scripted bodies can walk (the real spawns are raised platforms)
        var west = free.Where(p => p.X < -14f).OrderBy(p => p.X).ThenBy(p => p.Z).Take(4).ToList();
        var layout = new ArenaLayout(dorf.Boxes, west.Select(p => new ArenaSpawn(p, 0)).ToList(), west.Select(p => new ArenaSpawn(new Vector3(-p.X, 0, -p.Z), 0)).ToList(), dorf.Bounds);

        var state = new PaintMatchState(1, 1000, 0);
        var match = new PaintMatch(state, layout);
        var bots = new List<Bot>();
        for (int i = 0; i < 7; i++)
        {
            Assert.Equal(PaintJoin.Joined, match.Join(1000 + i, "bot" + i, i < 2 ? 5 : 0, 0));
            bots.Add(new Bot { Slot = state.Find(1000 + i)!.Slot, Team = state.Find(1000 + i)!.Team, Rng = new Random(100 + i) });
        }
        Assert.True(match.Start(1000, 1.0));
        foreach (var b in bots) { b.Pos = b.Goal = match.SpawnOf(b.Slot).Position; match.Moved(b.Slot, b.Pos, Pose(b), 4.9); }

        var client = new PaintShownGrid(layout);          // a player's client, from the start: only packed splat batches reach it
        var lateClient = new PaintShownGrid(layout);      // one that joins at 60 s: snapshot, then batches from its number
        uint lateFrom = uint.MaxValue;
        int sent = 0, checks = 0;
        long splatBytes = 0, shotBytes = 0, eventBytes = 0, vitalsBytes = 0;
        long cpu = 0;
        int hitsTold = 0, downs = 0, ups = 0, putBacks = 0, moveRefused = 0, claims = 0;
        var fireVerdicts = new Dictionary<PaintFireVerdict, int>();
        var claimVerdicts = new Dictionary<PaintClaimVerdict, int>();
        var perSecond = new Dictionary<int, int>();
        var buf = new byte[PaintWire.SplatHeader + PaintWire.MaxBatch * PaintWire.SplatSize];
        var due = new List<(double At, int Slot, ClaimMsg Claim)>();
        var rng = new Random(5);
        long Now() => Stopwatch.GetTimestamp();

        double t = 1.0;
        int tick = 0;
        for (; state.Phase != PaintPhase.Reveal && tick < 60 * 400; tick++)
        {
            t += Dt;
            bool playing = state.Phase == PaintPhase.Playing;

            if (t >= 61 && bots.Count == 7)
            {
                long c = Now();
                Assert.Equal(PaintJoin.Joined, match.Join(2000, "late", 0, t));
                var m = state.Find(2000)!;
                var nb = new Bot { Slot = m.Slot, Team = m.Team, Rng = new Random(77) };
                nb.Pos = nb.Goal = match.SpawnOf(nb.Slot).Position;
                bots.Add(nb);
                var snapshot = match.Snapshot();
                cpu += Now() - c;
                Assert.True(lateClient.LoadSnapshot(snapshot, out lateFrom));
                Assert.Equal((uint)match.Log.Count, lateFrom);
                shotBytes += 0;
                eventBytes += snapshot.Length;
            }

            // the bodies: walk, aim, shoot, and tell the server 30 times a second
            foreach (var b in bots)
            {
                if (playing && b.Alive)
                {
                    if ((b.Goal - b.Pos).Length() < 0.3f)
                        for (int k = 0; k < 25; k++)
                        {
                            var g = free[b.Rng.Next(free.Count)];
                            if ((g - b.Pos).Length() < 18f && Clear(layout, b.Pos, g)) { b.Goal = g; break; }
                        }
                    var step = (b.Goal - b.Pos).Normalized() * (4f * Dt);
                    if ((b.Goal - b.Pos).Length() > step.Length()) b.Pos += step;
                    TryFire(b, t);
                }
                if (tick % 2 == 0)
                {
                    long c = Now();
                    if (match.Moved(b.Slot, b.Pos, Pose(b), t) != PaintMoveVerdict.Ok) moveRefused++;
                    cpu += Now() - c;
                }
            }

            // their own arcs: when one passes through an enemy, a claim goes to the server after a short delay
            foreach (var b in bots)
                for (int i = b.Arcs.Count - 1; i >= 0; i--)
                {
                    var (arc, seq) = b.Arcs[i];
                    arc.Step(layout, null, out _);
                    int victim = bots.FirstOrDefault(o => o.Team != b.Team && o.Alive && PaintHistory.AxisDistance(arc.Pos, o.Pos, o.Pos, 1.75f) <= 0.4f)?.Slot ?? -1;
                    if (victim >= 0)
                    {
                        due.Add((t + 0.05, b.Slot, new ClaimMsg(seq, (byte)victim, PaintPoint.At(arc.Pos), (byte)arc.Steps)));
                        b.Arcs.RemoveAt(i);
                    }
                    else if (arc.Ended) b.Arcs.RemoveAt(i);
                    else b.Arcs[i] = (arc, seq);
                }
            for (int i = due.Count - 1; i >= 0; i--)
                if (due[i].At <= t)
                {
                    long c = Now();
                    var v = match.Claim(due[i].Slot, due[i].Claim, t);
                    cpu += Now() - c;
                    claims++;
                    claimVerdicts[v] = claimVerdicts.GetValueOrDefault(v) + 1;
                    due.RemoveAt(i);
                }

            long t0 = Now();
            match.Tick(Dt, t);
            cpu += Now() - t0;

            int n = bots.Count;
            foreach (var e in match.Events)
                switch (e.Kind)
                {
                    case PaintEventKind.Shot: shotBytes += PaintWire.ShotSize * (n - 1); break;
                    case PaintEventKind.HitTold: hitsTold++; eventBytes += PaintWire.HitSize * 2; break;
                    case PaintEventKind.Down: downs++; eventBytes += PaintWire.DownSize * n; bots.First(b => b.Slot == e.Slot).Alive = false; break;
                    case PaintEventKind.Up:
                        ups++; eventBytes += PaintWire.UpSize * n;
                        var up = bots.First(b => b.Slot == e.Slot);
                        up.Alive = true; up.Pos = up.Goal = e.Pos;
                        break;
                    case PaintEventKind.PutBack: putBacks++; break;
                }
            match.Events.Clear();
            if (tick % 6 == 0) vitalsBytes += PaintWire.VitalsSize * n;

            // 20 Hz: the splats since the last batch, packed, unpacked and confirmed by the clients
            if (tick % 3 == 0 || state.Phase == PaintPhase.Reveal) Flush();
            if (tick % 120 == 0 && playing)
            {
                Flush();
                Assert.Equal(match.Grid.Checksum(), client.Checksum());
                if (lateFrom != uint.MaxValue) Assert.Equal(match.Grid.Checksum(), lateClient.Checksum());
                checks++;
            }
        }
        Flush();
        Assert.Equal(PaintPhase.Reveal, state.Phase);

        double seconds = PaintMatchState.PlaySeconds;
        double cpuMs = cpu * 1000.0 / Stopwatch.Frequency;
        int peak = perSecond.Values.Max();
        string build =
#if DEBUG
            "Debug";
#else
            "Release";
#endif
        output.WriteLine($"[{build}] {bots.Count} players, {seconds:F0} s of play, {tick} ticks");
        output.WriteLine($"splats: {match.Log.Count} ({match.Log.Count / seconds:F0} a second, peak {peak} in one second; kinds {string.Join(" ", match.Log.GroupBy(s => s.Kind).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count()))})");
        output.WriteLine($"bytes a second to one client: splats {splatBytes / seconds:F0} (batches of {(match.Log.Count > 0 ? splatBytes / Math.Max(1, tick / 3) : 0)} B average), shots of others {shotBytes / (double)bots.Count / seconds:F0}, vitals {vitalsBytes / (double)bots.Count / seconds:F0}, events and snapshot {eventBytes / (double)bots.Count / seconds:F0}; total {(splatBytes + (shotBytes + vitalsBytes + eventBytes) / (double)bots.Count) / seconds:F0}");
        output.WriteLine($"server CPU: {cpuMs:F0} ms for {seconds:F0} s of play = {cpuMs / (seconds * 1000.0) * 100.0:F2} % of a core (fire, claim, moved and tick only)");
        output.WriteLine($"fire: {string.Join(" ", fireVerdicts.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value))}");
        output.WriteLine($"claims {claims}: {string.Join(" ", claimVerdicts.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value))}; hits told {hitsTold}, down {downs}, up {ups}, moves refused {moveRefused}, put back {putBacks}, checksum checks {checks}");
        output.WriteLine($"score: A {state.CellsA} cells, B {state.CellsB}; winner {state.Winner}; final {string.Join(", ", match.Final().Players.Select(p => $"#{p.Slot} {p.Team} painted {p.Painted} hits {p.Hits} downs {p.Downs}"))}");

        Assert.True(match.Log.Count > 2000, "the players should paint");
        Assert.True(hitsTold > 10 && downs > 0 && ups > 0, "and hit each other");
        Assert.Equal(0, putBacks);
        Assert.Equal(0, moveRefused);
        Assert.True(checks >= 80);
        // the end: the same paint and the same score everywhere
        Assert.Equal(match.Grid.Checksum(), client.Checksum());
        Assert.Equal(match.Grid.Checksum(), lateClient.Checksum());
        foreach (var team in new[] { PaintTeam.None, PaintTeam.A, PaintTeam.B })
        {
            Assert.Equal(match.Grid.Count(team), client.Confirmed.Count(team));
            Assert.Equal(match.Grid.Count(team), lateClient.Confirmed.Count(team));
        }
        Assert.Equal(state.CellsA, client.Confirmed.Count(PaintTeam.A));
        Assert.Equal(state.CellsB, client.Confirmed.Count(PaintTeam.B));
        Assert.Equal(state.CellsA > state.CellsB ? PaintTeam.A : state.CellsB > state.CellsA ? PaintTeam.B : PaintTeam.None, state.Winner);
        var final = PaintWire.PackFinal(match.Final());
        Assert.True(PaintWire.TryUnpackFinal(final, out var back));
        Assert.Equal(state.CellsA, back!.CellsA);

        void Flush()
        {
            int total = match.Log.Count;
            while (sent < total)
            {
                int count = Math.Min(total - sent, PaintWire.MaxBatch);
                int len = PaintWire.PackSplats((byte)state.Id, (uint)sent, match.LogFrom(sent)[..count], buf);
                Assert.True(len > 0);
                splatBytes += len;
                Assert.True(PaintWire.TrySplats(buf.AsSpan(0, len), out _, out uint first, out int got));
                for (int i = 0; i < got; i++)
                {
                    var s = PaintWire.SplatAt(buf, i).ToSplat();
                    client.Confirm(s);
                    if (first + i >= lateFrom) lateClient.Confirm(s);
                }
                int sec = Math.Max(0, (int)(t - 6.0));
                perSecond[sec] = perSecond.GetValueOrDefault(sec) + got;
                sent += got;
            }
        }

        void TryFire(Bot b, double now)
        {
            if (now < b.NextFire || !match.TryVitals(b.Slot, out var vit)) return;
            if (b.Firing && vit.Tank < 5) b.Firing = false;
            else if (!b.Firing && vit.Tank >= 50) b.Firing = true;
            if (!b.Firing) return;
            var chest = b.Pos + Vector3.Up * 1.1f;
            Bot? target = bots.Where(o => o.Team != b.Team && o.Alive && (o.Pos - b.Pos).Length() < 25f).OrderBy(o => (o.Pos - b.Pos).Length()).FirstOrDefault();
            Vector3 dir;
            if (target != null && Clear(layout, b.Pos, target.Pos))
            {
                float d = (target.Pos - b.Pos).Length();
                dir = (target.Pos + Vector3.Up * (1.1f + (d / 30f) * (d / 30f)) - (b.Pos + Vector3.Up * 1.4f)).Normalized();
            }
            else
            {
                var flat = b.Goal - b.Pos; flat.Y = 0;
                dir = (flat.Normalized() + Vector3.Down * 0.25f).Normalized();
            }
            dir = (dir + new Vector3((float)b.Rng.NextDouble() - 0.5f, (float)b.Rng.NextDouble() - 0.5f, (float)b.Rng.NextDouble() - 0.5f) * 0.04f).Normalized();
            var flatDir = new Vector3(dir.X, 0, dir.Z).Normalized();
            var muzzle = b.Pos + Vector3.Up * 1.4f + flatDir * 0.5f;
            bool charged = target != null && now >= b.NextCharged && now - b.LastFire >= 1.0;
            var msg = FireMsg.Make(++b.Seq, muzzle, dir, charged ? 1f : 0f);
            long c = Now();
            var v = match.Fire(b.Slot, msg, now);
            cpu += Now() - c;
            fireVerdicts[v] = fireVerdicts.GetValueOrDefault(v) + 1;
            b.NextFire = now + PaintTuning.FireInterval + (charged ? PaintTuning.ChargeRecover : 0.0);
            if (charged) b.NextCharged = now + 6;
            if (v == PaintFireVerdict.Ok)
            {
                b.LastFire = now;
                b.Arcs.Add((PaintArc.Launch(msg, b.Team, msg.ChargeValue), msg.Seq));
            }
        }
    }
}
