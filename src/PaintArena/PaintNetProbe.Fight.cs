using System.Globalization;
using Godot;
using UnitSport.Combat;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The fight in the sky (#2408 phase 2, steps 11 and 12; scenarios 2, 4, 5, 6, 7, 10 and the refusals of the design), roles of <c>--paintnet</c> run by
/// <c>tools/paintcheck.sh</c> (phase <c>fight</c>): <c>P</c> and <c>U</c> play match 1 (P is team A and opens, U is B), <c>X</c> joins it late, <c>I</c> and <c>J</c>
/// play match 2 at the same time and fire at full rate for the cost figures. Every assertion is about what the REMOTE peer or the server holds:
/// the same splat number and checksum on P, U, X and in the server's own <c>Check</c>; P hits U until it is down and both see the burst, the respawn and the
/// protection; every message P forges is refused by the server and said in its log (the script reads it); one cell of U's grid is changed and repaired within
/// 5 s; X, joining late, has the same sum; the two matches never cross; <c>/tp</c>, <c>/goto</c>, <c>/city</c> and the fly and creative modes are refused in a match.
/// </summary>
public partial class PaintNetProbe
{
    private static bool IsFightRole(string role) => role is "P" or "U" or "X" or "I" or "J";

    private static readonly Vector2[] RouteA = { new(-21, -1), new(-12.5f, -1), new(-6, 1), new(-4, 2) };
    private static readonly Vector2[] RouteB = { new(21, 1), new(12.5f, 1), new(6, 1), new(4, 2) };
    private const float North = 0f, East = -MathF.PI / 2f, West = MathF.PI / 2f;
    private readonly bool _pictures = CmdArgs.Has("--paintshots");

    private async Task FightRole()
    {
        Say("ready");
        Prepare();
        GD.Print($"{Log} peer {Pm.Me}{(Pm.Lagged ? " (lagged)" : "")}");
        if (_role is "P" or "U") await Duel();
        else if (_role == "X") await Late();
        else await Heavy();
    }

    private double _walkLogAt;
    private PaintPlay Play => Pm.Play!;

    private void Aim(float yaw, bool fire = false, float pitch = 0f) => Play.Controls = () => new PaintIntent(Vector2.Zero, yaw, pitch, false, false, fire);

    /// <summary>Walks the body along arena-local points (x, z), then stands facing <paramref name="yaw"/>.</summary>
    private async Task Walk(Vector2[] route, float yaw)
    {
        int i = 0;
        Play.Controls = () =>
        {
            var l = Pm.Arena!.ToLocal(Me!.GlobalPosition);
            int was = i;
            if (GameClock.Now - _walkLogAt > 2.0) { _walkLogAt = GameClock.Now; GD.Print($"{Log} walk at {l} vel {Me!.Velocity} floor {Me.IsOnFloor()} alive {Play.Vitals.Alive}"); }
            while (i < route.Length && new Vector2(route[i].X - l.X, route[i].Y - l.Z).Length() < 0.5f) i++;
            if (i != was) GD.Print($"{Log} walk: point {i - 1} reached at {l}");
            if (i >= route.Length) return new PaintIntent(Vector2.Zero, yaw, 0, false, false, false);
            var d = new Vector2(route[i].X - l.X, route[i].Y - l.Z);
            return new PaintIntent(new Vector2(0, -1), MathF.Atan2(-d.X, -d.Y), 0, false, false, false);
        };
        Expect(await Until(() => i >= route.Length, 150), $"{_role} walked to {route[^1]}");
        if (i < route.Length) GD.Print($"{Log} stuck at {LocalNow()} heading for {route[i]} (point {i} of {route.Length})");
        Aim(yaw);
    }

    private Vector3 LocalNow() => Pm.Arena!.ToLocal(Me!.GlobalPosition);

    /// <summary>The paint has stopped coming: no shot in the air, no new splat for a while.</summary>
    private async Task<bool> Quiet(double seconds = 1.6)
    {
        uint was = uint.MaxValue;
        double since = GameClock.Now;
        return await Until(() =>
        {
            uint next = Pm.Sync!.Next;
            if (next != was || Play.Shots.Live > 0 || Pm.Sync.Grid.Pending > 0 && GameClock.Now - since < 4) { was = next; since = GameClock.Now; return false; }
            return GameClock.Now - since >= seconds;
        }, 60);
    }

    private string Sum() => $"{Pm.Sync!.Next} {Pm.Sync.Grid.Checksum():X8}";

    /// <summary>What <paramref name="who"/> said as "<paramref name="tag"/> number sum": this client has all those splats, the same sum, and the server's own check at that number says it too.</summary>
    private async Task Agree(string who, string tag)
    {
        string? line = await HeardStarting(who, tag + " ", 120);
        if (line == null) { Fail($"{who} never said {tag}"); return; }
        var v = line.Split(' ');
        uint n = uint.Parse(v[1], CultureInfo.InvariantCulture), sum = Convert.ToUInt32(v[2], 16);
        Expect(await UntilHeld(() => Pm.Sync!.Next == n, 0.4, 40), $"{_role} holds the same {n} splats as {who}");
        Expect(Pm.Sync!.Grid.Checksum() == sum, $"{_role}'s sum {Pm.Sync.Grid.Checksum():X8} is {who}'s {sum:X8} at splat {n}");
        Expect(await Until(() => Pm.LastCheckSplat == n && Pm.LastCheckSum == sum, 30), $"and the server's own check at splat {n} ({Pm.LastCheckSum:X8}) is the same");
    }

    /// <summary>Says its own sum and waits for the server's check to match it (the server's number and sum are those of the match).</summary>
    private async Task Declare(string tag)
    {
        Expect(await Quiet(), $"{_role}'s paint is quiet");
        string sum = Sum();
        uint n = Pm.Sync!.Next, c = Pm.Sync.Grid.Checksum();
        Expect(await Until(() => Pm.LastCheckSplat == n && Pm.LastCheckSum == c, 30), $"{_role}'s own sum {c:X8} at splat {n} is the server's");
        Say($"{tag} {sum}");
        GD.Print($"{Log} {tag} {sum}");
    }

    private async Task Picture(string name)
    {
        if (!_pictures) return;
        await Frames2(14);
        string dir = ProjectSettings.GlobalizePath("res://test_output/paint_fight");
        System.IO.Directory.CreateDirectory(dir);
        var err = GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
        Expect(err == Error.Ok, $"picture {dir}/{name}.png ({err})");
    }

    // ==== match 1: P and U =========================================================================================

    private async Task Duel()
    {
        bool p = _role == "P";
        if (p)
        {
            Expect(await Heard("U", "ready", 400) && await Heard("X", "ready", 400) && (_pictures || await Heard("I", "ready", 400) && await Heard("J", "ready", 400)), "all are on");
            Command("/paint open");
            Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), "P opened");
            Say($"open {S!.Id}");
            Expect(await Until(() => S is { PresentCount: 2 }, 90), "U joined");
            await Until(() => false, 1.0);
            Command("/paint start");
        }
        else if (!await JoinOf("P")) return;
        await InSky(_role);
        int mySlot = Pm.MySlot;
        var other = S!.Present.First(m => m.Peer != Pm.Me);
        Expect(p ? Pm.Play!.Team == PaintTeam.A : Pm.Play!.Team == PaintTeam.B, $"{_role} is on its own team ({Pm.Play!.Team})");
        Expect(await Until(() => S is { Phase: PaintPhase.Playing } && ClockSync.SimNow >= S.PlayingAt, 60), "the match is playing");
        await Walk(p ? RouteA : RouteB, p ? East : West);
        Say("placed");
        Expect(await Heard(p ? "U" : "P", "placed", 90), "both are in place, 8 m apart");

        // ---- scenario 2: P shoots a wall; the same splat number and sum on P, U and the server
        long bytes0 = Pm.PaintBytes;
        if (p)
        {
            Aim(North, fire: true);
            Expect(await Until(() => Pm.ShotsSent >= 12, 30), "P fired 12 shots at the north wall");
            Aim(North);
            Expect(await Until(() => Pm.Sync!.Grid.Pending >= 0 && Play.Shots.Live == 0, 10), "its shots have landed");
            await Declare("sumwall");
            Expect(Pm.Sync!.Next > 24, $"the shots left {Pm.Sync.Next} splats");
            GD.Print($"{Log} paint bytes for the wall shots {Pm.PaintBytes - bytes0}");
        }
        else
        {
            if (_pictures) { Aim(0.9f, pitch: -0.12f); }
            await Agree("P", "sumwall");
            Say("seenwall");
            await Picture("1_the_other_painted");
        }

        // ---- scenario 4: P hits U until it is down; the burst, the respawn and the protection on both
        if (p)
        {
            Expect(await Heard("U", "seenwall", 90), "U has seen the wall paint");
            var u = S.Find(other.Peer)!;
            await HideInOwnPaint();
            // shoots with the dive key held: pops out, fires and hits U until it is down
            int shots0 = Pm.ShotsSent, sounds0 = Play.BodySounds;
            Say("dsfire");
            Hold(East, true, fire: true);
            Expect(await Until(() => Pm.DownsSeen >= 1 && Pm.LastDownSlot == other.Slot, 40), "P hit U until it was down, shooting with the dive key held");
            Hold(East, true);
            double released = GameClock.Now;
            Expect(await Until(() => PaintPose.TryUnpack(Me!.PaintPoseBits, out var hp) && hp.Dive && hp.InPaint, 20), "P is hidden in its paint again");
            Expect(GameClock.Now - released <= 1.0, $"within about a second of the last shot ({GameClock.Now - released:F2} s)");
            Say($"dsdone {Pm.ShotsSent - shots0}");
            GD.Print($"{Log} dive-shoot: {Pm.ShotsSent - shots0} shots, {Play.BodySounds - sounds0} pop/dive sounds, {Pm.HitsTold} confirmed hits");
            // it stays under until U has looked: U's frames can be late and a P that walks off meanwhile shows no hidden shooter to look at
            Expect(await Heard("U", "dshidseen", 120), "U has seen P hidden again");
            Hold(East, false);
            Expect(await Until(() => !Me!.PaintDiving, 5), "P stands up");
            await Walk(new[] { new Vector2(-8f, 1f) }, East);   // off its own paint: the forged dive below needs a floor with none
            Expect(Pm.ClaimsSent >= 3 && Pm.HitsTold is >= 3 and <= 5, $"in {Pm.HitsTold} confirmed hits ({Pm.ClaimsSent} claims, {Pm.ShotsSent} shots)");
            Expect(Pm.LastDownBy == mySlot, "the server named P as the one who splatted U");
            var feet = OtherBodies().FirstOrDefault() is { } ob ? Pm.Arena!.ToLocal(ob.GlobalPosition) : Vector3.Zero;
            Expect(Pm.Sync!.Grid.Confirmed.Near(feet, Vector3.Up, 2.2f, out _) == PaintTeam.A || Pm.Sync.Grid.Confirmed.Near(new Vector3(4, 1.25f, 2), Vector3.Up, 2.2f, out _) == PaintTeam.A,
                "the burst of A's colour lies where U fell (P's copy)");
            Expect(await Until(() => Pm.UpsSeen >= 1 && Pm.LastUpSlot == other.Slot && Pm.IsAlive(other.Slot), 30), "P is told U is back");
            Expect(Pm.ProtectedUntil(other.Slot) > ClockSync.SimNow - 0.5, "and protected for a moment");
            Say("fought");
        }
        else
        {
            await WatchHiddenShooter(other.Slot);
            Expect(Play.Vitals.Splats >= 1 && Pm.DownsSeen >= 1, "and told it by the Down event");
            await Picture("2_the_other_hit_me");
            var feet = LocalNow();
            Expect(Pm.Sync!.Grid.Confirmed.Near(feet, Vector3.Up, 2.2f, out _) == PaintTeam.A, "the burst of the attacker's colour lies at U's feet (U's copy)");
            double down = ClockSync.SimNow;
            Expect(await Until(() => Play.Vitals.Alive, 20), "U respawns");
            Expect(ClockSync.SimNow - down is > 3 and < 12, $"after about {PaintTuning.RespawnSeconds:F0} s ({ClockSync.SimNow - down:F1} s)");
            Expect(Play.Vitals.Protected > 0f && Play.Vitals.Health >= PaintTuning.HealthMax - 1f, $"with full health and protection ({Play.Vitals.Protected:F1} s)");
            var spawn = Pm.Arena!.Layout.SpawnsB;
            Expect(await Until(() => spawn.Any(s => new Vector2(LocalNow().X - s.Position.X, LocalNow().Z - s.Position.Z).Length() < 1.5f), 20), "at one of team B's spawns");
            Expect(Pm.UpsSeen >= 1, "U was told Up");
            Say("backup");
            Expect(await Heard("P", "fought", 90), "P saw it all");
        }

        // ---- scenario 7: X joins late
        if (p) { Expect(await Heard("U", "backup", 60), "U is back up"); Say("joinnow"); Expect(await Heard("X", "in", 200), "X joined the running match"); }
        else Expect(await Heard("X", "in", 200), "X joined the running match");

        // ---- scenario 5: the forgeries (P), each refused by the server and said in its log
        if (p) await Forgeries(other.Slot);
        else await Heard("P", "forged", 300);

        // ---- scenario 6: one cell of U's grid is changed; the server's check finds it and a snapshot repairs it
        if (!p)
        {
            Expect(await Quiet(), "U's paint is quiet");
            int cell = Array.FindIndex(Pm.Sync!.Grid.Confirmed.Cells, c => c != 0);
            double t0 = ClockSync.SimNow;
            int differed = Pm.ChecksDiffered;
            Pm.Sync.Grid.Confirmed.Cells[cell] ^= 3;
            uint n = Pm.Sync.Next;
            Expect(Pm.Sync.Grid.Checksum() != Pm.LastCheckSum, "U's copy no longer matches the last check");
            Expect(await Until(() => Pm.ChecksDiffered > differed, 8), $"the server's check found it ({ClockSync.SimNow - t0:F1} s)");
            Expect(await Until(() => Pm.Sync.Grid.Checksum() == Pm.LastCheckSum && Pm.Sync.Next == n && Pm.RepairedAt > t0, 8), "a snapshot repaired it");
            double took = ClockSync.SimNow - t0;
            Expect(took <= 5.0, $"within 5 s ({took:F1} s)");
            GD.Print($"{Log} repair took {took:F2} s{(Pm.Lagged ? " with lag" : "")}");
            Say("repaired");
        }
        else Expect(await Heard("U", "repaired", 120), "U's corrupted cell was repaired");

        // ---- the same sum everywhere, the late joiner too
        await Declare("final");
        if (!p) await Agree("P", "final");
        else Expect(await Heard("U", "final ", 60) && await Heard("X", "final ", 60), "U and X declared too");
        GD.Print($"{Log} paint bytes {Pm.PaintBytes}, diffs {Pm.Sync!.Differs}, gaps {Pm.Sync.Gaps}, foreign {Pm.Sync.Foreign}, snapshots {Pm.Sync.Snapshots}");

        // ---- the commands that would move a player out of a match are refused
        if (!p) await Refusals();
        Say("tested");
        Expect(await Heard(p ? "U" : "P", "tested", 120), "both are through");
        Command("/paint leave");
        await Back(_role);
    }

    /// <summary>P paints the disc under its feet its own, dives into it and tells the server two lies about it: a shot from the dive, and a shot that claims a pop the pose never showed.</summary>
    private async Task HideInOwnPaint()
    {
        var team = Pm.Play!.Team;
        Play.Controls = () => new PaintIntent(Vector2.Zero, East, -1.45f, false, false, true);
        Expect(await Until(() => PaintDiveRules.OwnFraction(Pm.Arena!.Grid, LocalNow(), team) >= PaintTuning.DiveEnterFraction + 0.1f, 40), "P painted the ground under its feet");
        Hold(East, false);
        Expect(await Quiet(), "the paint is quiet");
        Hold(East, true);
        Expect(await Until(() => PaintPose.TryUnpack(Me!.PaintPoseBits, out var p) && p.Dive && p.InPaint, 10), "P dives in its own paint");
        var muzzle = LocalNow() + new Vector3(0.3f, 1.25f, 0);
        int edge = Me!.PaintEdge;
        Pm.Forge(FireMsg.Make(50000, muzzle, Vector3.Right, 0f, (byte)edge));               // from the edge it is diving at
        Pm.Forge(FireMsg.Make(50001, muzzle, Vector3.Right, 0f, (byte)((edge + 1) & 15)));   // from a pop the pose never shows: held, then refused
        Say("dshidden");
        Expect(await Heard("U", "dssaw", 90), "U sees nothing of P");
        await Until(() => false, 0.6);
    }

    /// <summary>U: P hidden in paint shows no figure; P's first shot makes it appear in the same frame (no shot out of nothing), it does not flicker while firing, and it hits U.</summary>
    private async Task WatchHiddenShooter(int shooter)
    {
        Expect(await Heard("P", "dshidden", 90), "P is hiding");
        Expect(await Until(() => Pm.ShownOf(shooter) is { Figure: false, Concealed: true }, 20), "P is hidden in its paint on U (no figure)");
        Say("dssaw");
        Expect(await Heard("P", "dsfire", 90), "P starts shooting");
        int shots0 = Pm.ShotsDrawn;
        long shotFrame = -1, figFrame = -1;
        int hides = 0;
        bool was = false;
        Expect(await Until(() =>
        {
            long f = (long)Engine.GetProcessFrames();
            bool fig = Pm.ShownOf(shooter) is { Figure: true };
            if (fig && figFrame < 0) figFrame = f;
            if (figFrame >= 0 && was && !fig) hides++;
            was = fig;
            if (Pm.ShotsDrawn > shots0 && shotFrame < 0) shotFrame = f;
            return !Play.Vitals.Alive;
        }, 60), "U is splatted (the server's word, never its own)");
        Expect(shotFrame >= 0 && figFrame >= 0 && figFrame <= shotFrame + 1, $"P was on screen by the frame its first shot was ({figFrame} vs {shotFrame})");
        Expect(hides == 0, $"P did not flicker while it fired ({hides} times hidden)");
        string? done = await HeardStarting("P", "dsdone ", 60);
        int n = done == null ? -1 : int.Parse(done.Split(' ')[1], CultureInfo.InvariantCulture);
        Expect(await Until(() => Pm.ShotsDrawn - shots0 >= n, 10) && Pm.ShotsDrawn - shots0 == n, $"every one of P's {n} shots from the dive reached U ({Pm.ShotsDrawn - shots0}): none refused");
        Expect(await Until(() => Pm.ShownOf(shooter) is { Figure: false }, 30), "and P is hidden again");   // P hides within a second of its own time: the wait is for the event, and a cap
        Say("dshidseen");
    }

    /// <summary>What P forges, each said in the server's log as <c>refused: peer N what</c>: the script reads them.</summary>
    private async Task Forgeries(int victim)
    {
        var muzzle = Pm.Arena!.ToLocal(Me!.GlobalPosition) + new Vector3(0.3f, 1.25f, 0);
        ushort seq = 40000;
        byte edge = (byte)Me!.PaintEdge;   // the forgeries are about the rate, the charge and the claims: they say the pose P really has
        void Said(string what) => GD.Print($"{Log} forged {what}");

        // a dive with no paint under it: the server sees a body that is not hidden. First, while nothing of P's paint lies under it: the forged shots below paint around P, and a
        // pose that claims paint over a floor that is 0.31 own (the stay threshold is 0.25) is no lie the server can call, which is what made the note come and go
        Said("dive");
        float own = PaintDiveRules.OwnFraction(Pm.Arena!.Grid, Pm.Arena.ToLocal(Me!.GlobalPosition), PaintTeam.A);
        Me.PaintPoseOverride = new PaintPose(PaintTeam.A, true, true, false, 0, false, false, true, Pm.MySlot, edge).Pack();
        // the server judges the pose on each state it gets, and tells the match a swimmer its grid does not back: hold the forgery until it has said so (a fixed 1.6 s
        // let a slow machine drop the pose before one state carried it, and no note was ever logged)
        bool called = await Until(() => Pm.Exposed(Pm.MySlot), 30);
        GD.Print($"{Log} dive: own paint under the feet {own:F2} (stay at {PaintTuning.DiveStayFraction:F2}); the server {(called ? "called it exposed" : "never called it exposed")}");
        Expect(called, $"the server called a dive with no paint under it exposed (own paint under the feet {own:F2})");
        Me.PaintPoseOverride = null;

        // 30 shots a second for a second: the bucket takes three and what refills
        Said("rate");
        for (int i = 0; i < 30; i++) { Pm.Forge(FireMsg.Make(seq++, muzzle, Vector3.Forward, 0f, edge)); await Until(() => false, 0.033); }
        await Until(() => false, 0.5);

        // a full charge right after a shot: the server flies what the time allows. The shot comes first and is waited for until the server says it took it (the bucket the flood
        // above emptied may still refuse a few), so the charge always follows an accepted shot by about the link's round trip, never by a time the machine decides
        Said("charge");
        bool taken = false;
        for (int tries = 0; tries < 12 && !taken; tries++)
        {
            ushort shot = seq++;
            Pm.Forge(FireMsg.Make(shot, muzzle, Vector3.Forward, 0f, edge));
            taken = await Until(() => (ushort)(Pm.LastAckedSeq - shot) < 0x8000, 1.5);
            if (!taken) await Until(() => false, 0.3);
        }
        Expect(taken, "the server took a plain shot in before the charge");
        Pm.Forge(FireMsg.Make(seq++, muzzle, Vector3.Forward, 1f, edge));
        await Until(() => false, 1.0);

        // a hit through a wall: the arc ended on the north wall long before the step claimed
        Said("wall");
        ushort wall = seq++;
        Pm.Forge(FireMsg.Make(wall, muzzle, Vector3.Forward, 0f, edge));
        await Until(() => false, 0.5);
        Pm.Forge(new ClaimMsg(wall, (byte)victim, PaintPoint.At(new Vector3(4, 2.5f, 2)), 60));

        // a hit on a far victim: a point on the arc, 3 m from P, and U is 8 m away
        Said("far");
        ushort far = seq++;
        var dir = Vector3.Right;
        var msg = FireMsg.Make(far, muzzle, dir, 0f, edge);
        Pm.Forge(msg);
        PaintArc.PointAfter(Pm.Arena!.Layout, msg.Muzzle.ToVector(), msg.Dir, PaintTeam.A, 0f, 6, out _, out var onArc);
        await Until(() => false, 0.4);
        Pm.Forge(new ClaimMsg(far, (byte)victim, PaintPoint.At(onArc), 6));

        // a claim for a shot never fired
        Said("unknown");
        Pm.Forge(new ClaimMsg(61234, (byte)victim, PaintPoint.At(new Vector3(4, 2.5f, 2)), 10));

        // a claim for a victim that is not in the match, and one for itself
        Said("badvictim");
        Pm.Forge(new ClaimMsg(far, 7, PaintPoint.At(onArc), 6));
        Pm.Forge(new ClaimMsg(far, (byte)Pm.MySlot, PaintPoint.At(onArc), 6));

        // a flood of messages in one frame
        Said("flood");
        for (int i = 0; i < 120; i++) Pm.Forge(FireMsg.Make(seq++, muzzle, Vector3.Forward, 0f, edge));
        await Until(() => false, 1.0);

        // a jump of four metres three times in two seconds: three strikes, and the body is put back
        Said("jump");
        var good = LocalNow();
        int putBacks = Pm.PutBacks;
        var jumped = Me.GlobalPosition + Vector3.Up * 4f;
        Me.GlobalPosition = jumped;
        // the body stays up there as long as the server has not put it back (a loaded machine sends its state slowly)
        Expect(await Until(() => { if (Pm.PutBacks == putBacks) Me.GlobalPosition = jumped; return Pm.PutBacks > putBacks; }, 30), "a jump of 4 m was put back by the server");
        Expect(await Until(() => new Vector2(LocalNow().X - good.X, LocalNow().Z - good.Z).Length() < 1.5f, 10), "at the last good place");

        // and one of fifteen metres: out of the arena, the body is respawned at its spawn
        await Until(() => false, 3.0);   // the checks rest for a moment after a put-back
        Said("far jump");
        putBacks = Pm.PutBacks;
        Me.GlobalPosition += Vector3.Up * 15f;
        Expect(await Until(() => Pm.PutBacks > putBacks, 20), "a jump of 15 m was put back by the server");
        Expect(await Until(() => Pm.Arena!.Layout.SpawnsA.Any(s => new Vector2(LocalNow().X - s.Position.X, LocalNow().Z - s.Position.Z).Length() < 1.5f), 10), "at one of its spawns");
        Say("forged");
    }

    /// <summary>/tp, /goto and /city refused in a match, and the fly and creative modes closed (the design said so; nothing ever tried).</summary>
    private async Task Refusals()
    {
        if (!await LogIn(Password)) return;
        async Task Refused(string command)
        {
            int before = _heard.Count;
            Command(command);
            Expect(await Until(() => _heard.Skip(before).Any(l => l.Contains("Not in a paint match") || l.Contains("No teleporting out of a paint match")), 20), $"{command} is refused in a match");
        }
        var here = Me!.GlobalPosition;
        await Refused("/tp 2600000 1200000");
        await Refused("/goto earth 46.9 7.4");
        await Refused("/city bern");
        // nothing of free roaming works in a match (#2408): a fist fight asked of the match's other player, an aura, a bout, the prompt, E, a dance
        foreach (var verb in new[] { "/fight", "/aura", "/schwing" })
        {
            int before = _heard.Count;
            Command($"{verb} PaintP");
            Expect(await Until(() => _heard.Skip(before).Any(l => l.Contains("Not during a match")), 20), $"{verb} at a player of the match is refused");
        }
        Expect(FightManager.Client is not { } fc || fc.Outgoing.Target <= 0, "no challenge went out");
        Expect(Me!.FighterInteraction() == null, "no \"Challenge to a fight\" prompt in a match");
        Expect(Me.TryInteract(), "E is taken by the match and acts on nothing");
        Expect(!Me.CanEmote, "no dance or gesture moves the body in a match");
        var cw = GetParent<ClientWorld>();
        cw.ToggleCreative();
        Expect(!Me.Creative, "no creative mode (no flying) in a match");
        cw.ToggleMode();
        await Until(() => false, 0.5);
        Expect(Me.PaintMode != null && Pm.InMatch && Me.GlobalPosition.DistanceTo(here) < 5f, "no fly camera: the body stays in the arena");
        Say("refusals");
    }

    // ==== X: the late joiner =======================================================================================

    private async Task Late()
    {
        string? o = await HeardStarting("P", "open ", 600);
        if (o == null) { Fail("P never opened a match"); return; }
        Expect(await Heard("P", "joinnow", 600), "P says the fight is done and the match is on");
        Command("/paint join " + o.Split(' ')[1]);
        await InSky("X");
        Expect(await Until(() => Pm.Sync is { Synced: true }, 30), "X was sent the snapshot");
        Expect(Pm.Sync!.Snapshots >= 1 && Pm.Sync.Next > 10, $"of a grid with {Pm.Sync.Next} splats already");
        Say("in");
        await Agree("P", "final");
        Expect(Pm.Sync.Differs == 0 && Pm.Sync.Gaps == 0, "with no wrong sum and no gap since");
        await Declare("final");
        Say("tested");
        Expect(await Heard("P", "tested", 200), "P is through");
        Command("/paint leave");
        await Back("X");
    }

    // ==== match 2: I and J, at full rate ===========================================================================

    private async Task Heavy()
    {
        bool i = _role == "I";
        if (i)
        {
            Command("/paint open");
            Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), "I opened match 2");
            Say($"open {S!.Id}");
            Expect(await Until(() => S is { PresentCount: 2 }, 90), "J joined");
            await Until(() => false, 1.0);
            Command("/paint start");
        }
        else if (!await JoinOf("I")) return;
        await InSky(_role);
        Expect(await Until(() => S is { Phase: PaintPhase.Playing } && ClockSync.SimNow >= S.PlayingAt, 60), "the match is playing");
        // both hold the trigger as long as the tank lasts, at different walls: the most paint the match can make
        float yaw = i ? North : MathF.PI;
        Aim(yaw, fire: true, pitch: i ? 0f : -0.1f);
        long bytes0 = Pm.PaintBytes;
        double t0 = ClockSync.SimNow;
        Expect(await Until(() => Pm.ShotsSent >= 50, 40), $"{_role} fired {Pm.ShotsSent} shots");
        Aim(yaw);
        double dt = ClockSync.SimNow - t0;
        Expect(await Quiet(), $"{_role}'s paint is quiet");
        uint n = Pm.Sync!.Next;
        GD.Print($"{Log} cost: {Pm.PaintBytes - bytes0} B in the {dt:F1} s of fire ({(Pm.PaintBytes - bytes0) / dt:F0} B/s to this client), {n} splats ({n / dt:F0} a second), {Pm.ShotsSent} shots");
        await Declare("sum2");
        if (i) await Agree("J", "sum2"); else await Agree("I", "sum2");
        Expect(Pm.Sync.Foreign == 0 && Pm.Sync.Differs == 0 && Pm.Sync.Gaps == 0, "nothing of another match reached it, no wrong sum, no gap");
        Say("tested");
        Expect(await Heard(i ? "J" : "I", "tested", 120), "both are through");
        Command("/paint leave");
        await Back(_role);
    }
}
