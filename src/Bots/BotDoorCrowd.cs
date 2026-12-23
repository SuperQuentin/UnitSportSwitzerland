using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Bots;

/// <summary>
/// The checks of a crowd of bots at one street door (#2342): a player walks in and out by it as a person does (a wish at the sill, through the facade's
/// shell, over the sill), and how long any bot stays stuck in the doorway is measured. Used offline by <see cref="BotIndoorSolo"/> and
/// <c>--furconbots --botdoor</c>, and on a client among remote copies by <see cref="BotIndoorProbe"/>.
/// </summary>
public sealed class BotDoorCrowd
{
    private readonly FootPlayer _me;
    private readonly string _door;
    private readonly Func<List<FootPlayer>> _bots;
    private readonly Func<double, Task> _wait;
    private readonly Dictionary<FootPlayer, (double Since, bool Said)> _in = new();
    private readonly Dictionary<FootPlayer, bool> _side = new();
    private readonly HashSet<FootPlayer> _fallen = new();

    public BotDoorCrowd(FootPlayer me, string door, Func<List<FootPlayer>> bots, Func<double, Task> wait) =>
        (_me, _door, _bots, _wait) = (me, door, bots, wait);

    /// <summary>The door as this peer has it built; null while its inside is not.</summary>
    private DoorLink? Link() => InteriorManager.Instance?.BuiltLink(_door);

    /// <summary>The street door the first of <paramref name="bots"/> goes in by (nearest to where it last stood outside); null when none does in time.</summary>
    public static async Task<string?> FirstDoor(Func<List<FootPlayer>> bots, Func<double, Task> wait, double seconds)
    {
        var last = new Dictionary<FootPlayer, Vector3>();
        for (double t0 = GameClock.Now; GameClock.Now - t0 < seconds; await wait(0.1))
            foreach (var b in bots())
            {
                if (!InteriorManager.InInteriorSpace(b.GlobalPosition)) last[b] = b.GlobalPosition;
                else if (last.TryGetValue(b, out var at) && DoorIndex.NearestEntrance(at, 3f) is { } e) return e.Key.ToString();
            }
        return null;
    }

    /// <summary>Puts the player on the street <paramref name="out"/> metres before the door, facing it, as a game does that moves them (never through the door).</summary>
    public bool PutBefore(float @out, float aside = 0)
    {
        if (!DoorKey.TryParse(_door, out var key) || DoorIndex.Find(key) is not { } e) return false;
        var at = e.World + e.Outward * @out + e.Outward.Cross(Vector3.Up) * aside;
        if (_me.Terrain?.TryGetSurface(at, out float g) == true) at.Y = Math.Max(g, e.World.Y - 1f);
        _me.PlaceAt(at + Vector3.Up * 0.3f, Mathf.Atan2(e.Outward.X, e.Outward.Z));
        _me.Velocity = Vector3.Zero;
        return true;
    }

    /// <summary>The door open, its inside built here, and the player standing before it.</summary>
    public async Task<bool> Ready(double seconds)
    {
        for (double t0 = GameClock.Now; GameClock.Now - t0 < seconds; await _wait(0.1))
        {
            InteriorManager.Instance?.OpenDoorForCamera(_door);
            if (Link() is { Passable: true } && _me.IsOnFloor()) return true;
        }
        return false;
    }

    /// <summary>The longest any bot stood in the doorway without leaving it, s, since <see cref="Reset"/>.</summary>
    public double LongestInDoorway { get; private set; }
    /// <summary>Bots that went over the sill, in and out, since <see cref="Reset"/>.</summary>
    public int In { get; private set; }
    public int Out { get; private set; }
    /// <summary>Bots that fell out of the interior into the void.</summary>
    public int Fell { get; private set; }
    /// <summary>The most bots in the doorway at once.</summary>
    public int Most { get; private set; }

    public void Reset() { (LongestInDoorway, In, Out, Fell, Most) = (0, 0, 0, 0, 0); _in.Clear(); }

    public override string ToString() => $"{In} in, {Out} out, at most {Most} in the doorway at once, the longest {LongestInDoorway:F0} s, {Fell} fell";

    // ---- no bot jumps at the door (#2342) ----

    /// <summary>The farthest a bot near the door went between two frames beyond what a runner can, m: the two sides of a door are one place, so a walk through it has none.</summary>
    public float Jump { get; private set; }
    /// <summary>Bots that went over the sill while this peer's leaf was not open.</summary>
    public int ThroughShut { get; private set; }
    private readonly Dictionary<FootPlayer, (Vector3 At, bool Inside, double DrawnAt)> _seen = new();
    private double _gameStep;   // the last frame's, game time
    private const float Runner = 6f;
    private DoorLink? _linkSeen;
    private double _linkSince;

    /// <summary>Every frame: each bot's place in the door's own frame (the same on both sides of the sill) against the last one.</summary>
    private void Track()
    {
        // What a body may go between the two places compared is a runner's way in the time between the two draws (#2342). The
        // places were drawn in the last two frames' processing (this runs at ProcessFrame, before it), so a body of this peer's
        // own counts the LAST frame's game time. A remote copy is drawn on the wall clock (RemoteInterpolator), between its own
        // two draws (FootPlayer.DrawnAt): Godot's frame delta stops at 8 physics steps (133 ms) when a frame took longer, and a
        // client that stood 1-3 s under load (the [stall] lines) drew every copy that much farther on, as it should: that read
        // as a jump of 1-2 m against 133 ms, or against the frame before a stall in the middle of processing.
        float gameReach = Runner * (float)_gameStep;
        _gameStep = _me.GetProcessDeltaTime();
        if (Link() is not { } link) { _seen.Clear(); _linkSeen = null; return; }
        if (!ReferenceEquals(link, _linkSeen)) (_linkSeen, _linkSince) = (link, GameClock.Now);
        foreach (var b in _bots())
        {
            bool inside = InteriorManager.InInteriorSpace(b.GlobalPosition);
            var p = (inside ? link.Inside : link.Outside).AffineInverse() * b.GlobalPosition;
            bool near = Mathf.Abs(p.X) < 2f && Mathf.Abs(p.Z) < 2.5f && Mathf.Abs(p.Y) < 2f;
            if (_seen.TryGetValue(b, out var last) && (near || last.Inside != inside))
            {
                float reach = b.IsMultiplayerAuthority() ? gameReach : Runner * (float)(b.DrawnAt - last.DrawnAt);
                float jump = new Vector2(p.X - last.At.X, p.Z - last.At.Z).Length() - reach;
                if (jump > Jump)
                {
                    Jump = jump;
                    if (jump > 0.3f)
                        GD.Print(System.FormattableString.Invariant($"[doorcrowd] {b.Name} jumps {jump + reach:F2} m in a frame, {reach / Runner * 1000:F0} ms: {last.At} {(last.Inside ? "inside" : "outside")} -> {p} {(inside ? "inside" : "outside")}{(b.IsMultiplayerAuthority() ? "" : ", " + b.InterpState)}"));
                }
                if (last.Inside != inside && !link.Passable && GameClock.Now - _linkSince > 2)
                {
                    ThroughShut++;
                    GD.Print($"[doorcrowd] {b.Name} goes {(inside ? "in" : "out")} through the leaf, open {link.Open}, swung {link.Swing:F2}");
                }
            }
            if (near) _seen[b] = (p, inside, b.DrawnAt); else _seen.Remove(b);
        }
    }

    /// <summary>How many bots stand in the doorway now (1.5 m either side of the sill); counts crossings, stays and falls. Call it every poll.</summary>
    public int Poll()
    {
        var link = Link();
        int here = 0;
        foreach (var b in _bots())
        {
            bool inside = InteriorManager.InInteriorSpace(b.GlobalPosition);
            if (_side.TryGetValue(b, out bool was) && was != inside) { if (inside) In++; else Out++; }
            _side[b] = inside;
            if (link == null) continue;
            var p = (inside ? link.Inside : link.Outside).AffineInverse() * b.GlobalPosition;
            if (inside && p.Y < -15f) { if (_fallen.Add(b)) Fell++; }
            else _fallen.Remove(b);
            if (Mathf.Abs(p.X) < 1.5f && Mathf.Abs(p.Z) < 1.5f && Mathf.Abs(p.Y) < 2f)
            {
                here++;
                if (!_in.TryGetValue(b, out var s)) _in[b] = s = (GameClock.Now, false);
                LongestInDoorway = Math.Max(LongestInDoorway, GameClock.Now - s.Since);
            }
            else _in.Remove(b);
        }
        Most = Math.Max(Most, here);
        return here;
    }

    /// <summary>Polls until <paramref name="until"/> or the time is up.</summary>
    public async Task<bool> Watch(Func<int, bool> until, double seconds)
    {
        double t0 = GameClock.Now;
        while (!until(Poll()))
        {
            if (GameClock.Now - t0 > seconds) return false;
            await _wait(0.1);
        }
        return true;
    }

    /// <summary>What the player's last move met, for the log.</summary>
    private string Against()
    {
        var met = new List<string>();
        for (int i = 0; i < _me.GetSlideCollisionCount(); i++)
        {
            var c = _me.GetSlideCollision(i);
            if (c.GetNormal().Y < 0.7f) met.Add($"{(c.GetCollider() as Node)?.GetPath()} normal {c.GetNormal()}");
        }
        return met.Count == 0 ? ", against nothing" : ", against " + string.Join(", ", met);
    }

    /// <summary>The player walks through the door, in or out, and <paramref name="beyond"/> metres on. Null once there, else where they were stopped.</summary>
    public async Task<string?> Walk(bool inward, float beyond, double seconds = 25)
    {
        var me = _me;
        double t0 = GameClock.Now;
        try
        {
            while (Link() is { } link)
            {
                Poll();
                bool indoors = me.Indoors && InteriorManager.InInteriorSpace(me.GlobalPosition);
                var frame = indoors ? link.Inside : link.Outside;
                var p = frame.AffineInverse() * me.GlobalPosition;
                float sign = indoors ? -1 : 1;   // the room is at -Z, the street at +Z
                if (indoors == inward && p.Z * sign >= beyond) return null;
                if (GameClock.Now - t0 > seconds)
                    return $"still {(indoors ? "inside" : "outside")} at door ({p.X:F2}, {p.Y:F2}, {p.Z:F2}) after {seconds:F0} s, indoor state {me.InteriorKey ?? "none"}, {_in.Count} bots in the doorway{Against()}";
                // before the opening first, then straight through it
                var aim = indoors == inward ? new Vector3(0, 0, sign * (beyond + 1f))
                    : Mathf.Abs(p.X) > 0.35f && p.Z * sign > 1f ? new Vector3(0, 0, sign * 1.2f) : new Vector3(0, 0, -0.6f * sign);
                var wish = (frame * aim - me.GlobalPosition) with { Y = 0 };
                wish = wish.LengthSquared() > 1e-4f ? wish.Normalized() : Vector3.Zero;
                // relative to where they look, as a person's keys: the door turns the look with its inside (CrossDoor), and a wish kept
                // in the street's axes walked them straight back out of a door whose inside lies another way round
                me.LookYaw = Mathf.Atan2(-wish.X, -wish.Z);
                bool go = wish != Vector3.Zero;
                me.WalkControls = () => (go ? new Vector3(-Mathf.Sin(me.LookYaw), 0, -Mathf.Cos(me.LookYaw)) : Vector3.Zero, false);
                // shut meanwhile: opened again (offline; online the bots going in and out hold it open)
                if (!link.Open) InteriorManager.Instance!.OpenDoorForCamera(_door);
                await _wait(0.05);
            }
            return $"the door's inside is gone, player at {me.GlobalPosition}, indoor state {me.InteriorKey ?? "none"}";
        }
        finally { me.WalkControls = null; me.Velocity = Vector3.Zero; }
    }

    /// <summary>
    /// The whole check: <paramref name="rounds"/> times, as soon as bots are in the doorway, the player walks in, <paramref name="beyond"/> metres on, and out
    /// again; before the last round the game puts them back on the street from inside, as a playtest's reset does. It ends once
    /// <paramref name="crossings"/> bots have gone over the sill as well. <paramref name="expect"/> is the probe's own.
    /// </summary>
    public async Task Rounds(Action<bool, string> expect, int rounds, float beyond, int crossings, double longest = 20)
    {
        var tree = _me.GetTree();
        tree.ProcessFrame += Track;
        try { await Rounds2(expect, rounds, beyond, crossings, longest); }
        finally { tree.ProcessFrame -= Track; }
    }

    private async Task Rounds2(Action<bool, string> expect, int rounds, float beyond, int crossings, double longest)
    {
        Reset();
        expect(PutBefore(6f) && await Ready(90), "the door is open, its inside built and the player before it");
        for (int r = 1; r <= rounds; r++)
        {
            if (r == rounds && !_me.Indoors) { string? s = await Walk(true, beyond); expect(s == null, $"round {r}: in, to be moved out by the game ({s ?? "there"})"); }
            if (!_me.Indoors || r == rounds) { PutBefore(5f); await Ready(20); }   // also after a round that failed: each starts on the street
            int there = 0;
            await Watch(n => (there = n) >= 2, 40);   // the crowd at the door; none in time: an empty door is walked through too
            string? why = await Walk(true, beyond);
            expect(why == null, $"round {r}: the player walks in, {there} bots in the doorway ({why ?? "inside"})");
            if (why != null) continue;
            await Watch(n => (there = n) >= 2, 40);
            why = await Walk(false, 2.5f);
            expect(why == null, $"round {r}: the player walks out, {there} bots in the doorway ({why ?? "on the street"})");
        }
        bool busy = await Watch(_ => In + Out >= crossings, 180);
        expect(busy, $"bots go in and out meanwhile ({this})");
        expect(LongestInDoorway < longest, $"no bot stays stuck in the doorway (the longest {LongestInDoorway:F0} s)");
        expect(Fell == 0, $"no bot fell out of the building ({Fell})");
        expect(Jump < 0.3f, $"every bot walks over the sill, none jumps (at most {Jump:F2} m more than a step in a frame)");
        expect(ThroughShut == 0, $"and only through an open leaf ({ThroughShut} through a shut one)");
    }
}
