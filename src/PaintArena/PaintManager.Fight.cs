using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The client's half of a match's traffic (#2408 phase 2, steps 11 and 12): the shooter's own shots (launched from the quantised message the server also flies, so the
/// prediction is the confirmed paint), the claims of hits, the numbered splats into the confirmed grid, the checksum every two seconds and the snapshot that repairs a
/// copy that is wrong, the player's vitals as the server states them (the tank predicted, the rest never), and the others' shots, downs and ups.
/// </summary>
public partial class PaintManager
{
    /// <summary>The client's copy of the match's paint, while inside; null outside a match.</summary>
    public PaintClientSync? Sync { get; private set; }
    /// <summary>This client's seat in its match.</summary>
    public int MySlot { get; private set; }

    private ushort _seq = 1;
    private uint _rng = 0xC0FFEE11u;
    private double _rtt = 0.1, _rosterAt;
    private readonly List<(ushort Seq, float Cost, double At)> _unacked = new(16);
    private readonly FootPlayer?[] _bodies = new FootPlayer?[PaintWire.MaxPlayers];
    private readonly PaintTeam[] _teamAt = new PaintTeam[PaintWire.MaxPlayers];
    private readonly bool[] _alive = new bool[PaintWire.MaxPlayers];
    private readonly long[] _peerAt = new long[PaintWire.MaxPlayers];
    private readonly double[] _protectUntil = new double[PaintWire.MaxPlayers];
    private bool _gapTold;

    // what a probe asks about
    public int ShotsSent { get; private set; }
    public int ClaimsSent { get; private set; }
    public int HitsTold { get; private set; }
    /// <summary>The number of the last shot the server took in, as its vitals said (a check forging shots waits for it instead of a time).</summary>
    public ushort LastAckedSeq { get; private set; }
    public int DownsSeen { get; private set; }
    public int UpsSeen { get; private set; }
    public int ShotsDrawn { get; private set; }
    public int ChecksSame { get; private set; }
    public int ChecksDiffered { get; private set; }
    public uint LastCheckSplat { get; private set; }
    public uint LastCheckSum { get; private set; }
    /// <summary>The game time of the last time a checksum was found to differ, and of the snapshot that repaired it (0: never).</summary>
    public double DifferedAt { get; private set; }
    public double RepairedAt { get; private set; }
    /// <summary>The slot of the last body to go down or come up, and the game time it was told.</summary>
    public int LastDownSlot { get; private set; } = -1;
    public int LastUpSlot { get; private set; } = -1;
    public double LastDownAt { get; private set; }
    public double LastUpAt { get; private set; }
    public int LastDownBy { get; private set; } = -1;

    /// <summary>Whether another seat of this match is alive and when its protection ends (game time), for the probes and the later views.</summary>
    /// <summary>Shots drawn of each other seat since the client started (for the probes).</summary>
    public int[] ShotsSeen { get; } = new int[PaintWire.MaxPlayers];
    public bool IsAlive(int slot) => (uint)slot < (uint)_alive.Length && _alive[slot];
    public double ProtectedUntil(int slot) => (uint)slot < (uint)_protectUntil.Length ? _protectUntil[slot] : 0;

    private void FightBegin(ArenaLayout layout, int id, int slot)
    {
        Sync = new PaintClientSync(layout, (byte)(id & 0xFF));
        MySlot = slot;
        _unacked.Clear();
        _gapTold = false;
        Array.Fill(_alive, true);
        Array.Clear(_peerAt);
        Array.Clear(_protectUntil);
        _exposed = 0;
        ShotsSent = ClaimsSent = HitsTold = DownsSeen = UpsSeen = ShotsDrawn = ChecksSame = ChecksDiffered = 0;
        DifferedAt = RepairedAt = 0;
        LastDownSlot = LastUpSlot = LastDownBy = -1;
    }

    private void FightEnd()
    {
        OthersEnd();
        Sync = null;
        Array.Clear(_bodies);
    }

    // ==== the player's own shots ===================================================================================

    /// <summary>A shot leaves the muzzle: the spread is the shooter's (the server flies what it is sent), the flight is launched from the quantised message, and the message goes.</summary>
    internal void FireShot(PaintPlay play, PaintTeam team, Vector3 muzzle, Vector3 dir, float charge)
    {
        if (Sync == null) return;
        dir = PaintBallistics.Spread(dir, charge > 0f ? PaintTuning.ChargeSpreadMax : PaintTuning.Spread, ref _rng);
        ushort seq = _seq++;
        var msg = FireMsg.Make(seq, muzzle, dir, charge, (byte)play.Player.PaintEdge);
        play.Shots.Launch(PaintArc.Launch(msg, team, msg.ChargeValue), seq);
        if (_unacked.Count >= 32) _unacked.RemoveAt(0);
        _unacked.Add((seq, charge > 0f ? PaintCharge.TankCost(msg.ChargeValue) : PaintTuning.TankPerShot, Now));
        var bytes = new byte[PaintWire.FireSize];
        PaintWire.Pack(msg, bytes);
        ShotsSent++;
        ToServer(MPaintFire, bytes);
    }

    internal void ClaimHit(ushort seq, int victim, Vector3 point, int ageSteps)
    {
        if (Sync == null || (uint)victim >= (uint)_alive.Length) return;
        var bytes = new byte[PaintWire.ClaimSize];
        PaintWire.Pack(new ClaimMsg(seq, (byte)victim, PaintPoint.At(point), (byte)Math.Clamp(ageSteps, 0, 255)), bytes);
        ClaimsSent++;
        ToServer(MPaintClaim, bytes);
    }

    /// <summary>A forged message for a check to send: the server must refuse it and say so in its log.</summary>
    public void Forge(FireMsg m)
    {
        var bytes = new byte[PaintWire.FireSize];
        PaintWire.Pack(m, bytes);
        ToServer(MPaintFire, bytes);
    }

    public void Forge(ClaimMsg m)
    {
        var bytes = new byte[PaintWire.ClaimSize];
        PaintWire.Pack(m, bytes);
        ToServer(MPaintClaim, bytes);
    }

    /// <summary>One of the player's own shots paints: shown until the server's splat arrives (or the prediction runs out).</summary>
    internal void Predict(in PackedSplat splat)
    {
        Sync?.Grid.Predict(splat.ToSplat(), Now, PaintShownGrid.Lifetime(_rtt));
    }

    /// <summary>Whether a segment of the player's shot touches the body of an enemy that is up, unprotected and not hidden in paint: its seat and how far along it.</summary>
    internal bool EnemyAt(Vector3 a, Vector3 b, out int slot, out float t)
    {
        slot = -1; t = 1f;
        var arena = Arena;
        if (arena == null || Sync == null) return false;
        double now = Now;
        float best = float.MaxValue;
        for (int i = 0; i < _bodies.Length; i++)
        {
            if (i == MySlot || _teamAt[i] == PaintTeam.None || _teamAt[i] == _myTeam || !_alive[i] || _protectUntil[i] > now) continue;
            if (_bodies[i] is not { } body || !IsInstanceValid(body) || !PaintPose.TryUnpack(body.PaintPoseBits, out var pose)) continue;
            if (!pose.Alive || (pose.Dive && pose.InPaint && !Exposed(i))) continue;   // splatted, or hidden swimming in paint (the server's word: not a liar)
            var feet = arena.ToLocal(body.GlobalPosition);
            if (PaintBallistics.SegmentHitsCapsule(a, b, feet, pose.Dive ? PaintTuning.MarmotHeight : 1.7f, pose.Dive ? PaintTuning.MarmotRadius : 0.32f, out float ti) && ti < best)
            {
                best = ti; slot = i; t = ti;
            }
        }
        return slot >= 0;
    }

    /// <summary>The roster and the bodies of the others, kept in arrays so a shot never searches for them.</summary>
    private void RefreshRoster()
    {
        for (int i = 0; i < _bodies.Length; i++)
        {
            var m = Mine?.Slot(i);
            // somebody else in the seat (a bot for a leaver, a player for a bot, #2590): up, and nothing left of the one before
            if (m is { Present: true } && _peerAt[i] != m.Peer)
            {
                if (_peerAt[i] != 0) { _alive[i] = true; _protectUntil[i] = 0; }
                _peerAt[i] = m.Peer;
            }
            _teamAt[i] = m is { Present: true } ? m.Team : PaintTeam.None;
            _bodies[i] = m is { Present: true } && m.Peer != Me && GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(m.Peer)) is { } b ? b : null;
        }
    }

    // ==== what the server tells ====================================================================================

    private void FightTick(double delta)
    {
        double now = Now;
        _lag.Pump(now);
        if (Sync is not { } sync) return;
        sync.Grid.Expire(now);
        if (_unacked.Count > 0 && now - _unacked[0].At > 3.0) _unacked.RemoveAt(0);
        if (now >= _rosterAt) { _rosterAt = now + 0.25; RefreshRoster(); }
        OthersTick((float)delta, now);
        if (sync.TakeResync(now))
        {
            var bytes = new byte[PaintWire.ResyncSize];
            PaintWire.Pack(new ResyncMsg(sync.Match, sync.Next), bytes);
            ToServer(MPaintResync, bytes);
        }
    }

    private void TookSplats(byte[] data)
    {
        if (Sync is not { } sync || data == null) return;
        PaintBytes += data.Length;
        var verdict = sync.OnSplats(data);
        if (verdict is PaintSyncVerdict.Gap && !_gapTold)
        {
            _gapTold = true;
            GD.Print($"[paint] a batch of splats skipped ahead of #{sync.Next}: asking for a snapshot");
        }
    }

    private void TookSnapshot(byte[] data)
    {
        if (Sync is not { } sync || data == null) return;
        PaintBytes += data.Length;
        double now = Now;
        if (!sync.OnSnapshot(data, now)) { GD.Print("[paint] a snapshot that does not fit was refused"); return; }
        RepairedAt = now;
        GD.Print($"[paint] snapshot: {sync.Next} splats, sum {sync.Grid.Checksum():X8}{(DifferedAt > 0 ? $" ({now - DifferedAt:F1} s after the sum differed)" : "")}");
    }

    private void TookCheck(byte[] data)
    {
        if (Sync is not { } sync || data == null || !PaintWire.TryUnpack(data, out CheckMsg c)) return;
        PaintBytes += data.Length;
        var verdict = sync.OnCheck(c);
        LastCheckSplat = c.Splat;
        LastCheckSum = c.Checksum;
        if (verdict == PaintCheckVerdict.Same) ChecksSame++;
        else if (verdict == PaintCheckVerdict.Differs)
        {
            ChecksDiffered++;
            DifferedAt = Now;
            GD.Print($"[paint] the sum at #{c.Splat} differs from the server's ({sync.Grid.Checksum():X8} vs {c.Checksum:X8}): asking for a snapshot");
        }
    }

    private void TookVitals(byte[] data)
    {
        if (Play is not { } play || data == null || !PaintWire.TryUnpack(data, out VitalsMsg v)) return;
        PaintBytes += data.Length;
        double now = Now;
        LastAckedSeq = v.LastSeq;
        // the shots the server has taken in are no longer owed: what is left in the tank is its word minus the ones still on their way
        float owed = 0f;
        for (int i = _unacked.Count - 1; i >= 0; i--)
        {
            if ((ushort)(v.LastSeq - _unacked[i].Seq) < 0x8000)
            {
                _rtt = Math.Clamp(_rtt * 0.8 + (now - _unacked[i].At) * 0.2, 0.02, 1.5);
                _unacked.RemoveRange(0, i + 1);
                break;
            }
        }
        foreach (var u in _unacked) owed += u.Cost;
        var vitals = play.Vitals;
        float serverTank = v.Tank - owed;
        float? tank = serverTank <= 0f ? 0f : MathF.Abs(vitals.Tank - serverTank) >= 3f ? serverTank : null;
        vitals.Take(v.Health, v.Protected / 10f, tank);
        if (!v.Alive && vitals.Alive) play.NetDown();
    }

    private void TookEvents(byte[] data)
    {
        if (data == null || Sync == null) return;
        PaintBytes += data.Length;
        double now = Now;
        int i = 0;
        while (i < data.Length)
        {
            byte tag = data[i++];
            int size = tag switch { 1 => PaintWire.DownSize, 2 => PaintWire.UpSize, 3 => PaintWire.HitSize, 4 => 1, _ => -1 };
            if (size < 0 || i + size > data.Length) return;
            var body = new ReadOnlySpan<byte>(data, i, size);
            i += size;
            if (tag == 4) _exposed = body[0];
            else if (tag == 1 && PaintWire.TryUnpack(body, out DownMsg d) && d.Victim < _alive.Length)
            {
                OtherDown(d.Victim, d.Attacker);
                Feed(d.Attacker, d.Victim);
                _alive[d.Victim] = false;
                DownsSeen++;
                LastDownSlot = d.Victim; LastDownBy = d.Attacker; LastDownAt = now;
                if (d.Victim == MySlot) Play?.NetDown();
            }
            else if (tag == 2 && PaintWire.TryUnpack(body, out UpMsg u) && u.Victim < _alive.Length)
            {
                _alive[u.Victim] = true;
                _protectUntil[u.Victim] = now + PaintTuning.ProtectSeconds;
                OtherUp(u.Victim, u.Spawn);
                UpsSeen++;
                LastUpSlot = u.Victim; LastUpAt = now;
                if (u.Victim == MySlot && Play != null && Arena != null)
                {
                    var list = _myTeam == PaintTeam.B ? Arena.Layout.SpawnsB : Arena.Layout.SpawnsA;
                    if (list.Count > 0) Play.NetUp(list[u.Spawn % list.Count]);
                }
            }
            else if (tag == 3 && PaintWire.TryUnpack(body, out HitTold h))
            {
                HitsTold++;
                if (h.Victim != MySlot) Play?.NetHit(false);   // a hit the player made
                else Play?.Play(PaintSounds.Hit, 0f);          // one it took: the server's damage shows on the next vitals
            }
        }
    }

    /// <summary>"A splatted B" under the clock, from the roster's names: the line every player of the match sees.</summary>
    private void Feed(int attacker, int victim)
    {
        if (Play?.Hud is not { } hud || Mine == null) return;
        string who = Mine.Slot(attacker) is { } a ? a.Name : "Someone";
        string whom = victim == MySlot ? "you" : Mine.Slot(victim)?.Name ?? "someone";
        hud.Feed($"{(attacker == MySlot ? "You" : who)} splatted {whom}");
    }

    private void TookShots(byte[] data)
    {
        if (Play is not { } play || data == null || Arena == null) return;
        PaintBytes += data.Length;
        for (int i = 0; i + PaintWire.ShotSize <= data.Length; i += PaintWire.ShotSize)
        {
            if (!PaintWire.TryUnpack(new ReadOnlySpan<byte>(data, i, PaintWire.ShotSize), out ShotMsg s) || s.Shooter >= _teamAt.Length || s.Shooter == MySlot) continue;
            var team = _teamAt[s.Shooter];
            if (team == PaintTeam.None) continue;
            play.Shots.Launch(PaintArc.Launch(s.Muzzle.ToVector(), PaintWire.DecodeDir(s.DirX, s.DirY), team, s.Charge / 255f), 0, drawOnly: true);
            ShotsDrawn++;
            ShotsSeen[s.Shooter]++;
            if (_others[s.Shooter] is { } shooter) shooter.ShotAt = Now;   // a shot comes from a body in plain view, whatever the pose has said so far
        }
    }
}
