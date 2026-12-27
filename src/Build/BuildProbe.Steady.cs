using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Build;

/// <summary>
/// The ghost's steadiness (#3092): a real walking and turning body at 60 frames a second, on open ground, beside a
/// structure and on a raised platform's edge, in third and first person. Per scenario it counts what the ghost did:
/// frames it changed, how far it moved, reversals (A, B, A again within 0.3 s), and frames whose ghost was not what
/// Use would build from the camera as drawn. Run on its own with <c>--buildcheck steady</c>.
/// </summary>
public partial class BuildProbe
{
    private readonly record struct Ghosted(long Structure, Slot Slot, int Dir, Vector3I At, int Yaw, bool Valid)
    {
        public static Ghosted Of(in BuildAim a) => new(a.Structure, a.Piece.Slot, a.Piece.Dir,
            (Vector3I)(a.World.Origin * 20f).Round(), Mathf.RoundToInt(a.World.Basis.GetEuler().Y * 100f), a.Valid);
    }

    private readonly record struct Jitter(int Frames, int Changes, int Reversals, float Moved, float Turned, int Stale)
    {
        public override string ToString() => FormattableString.Invariant(
            $"{Frames} frames: {Changes} changes, {Reversals} reversals, moved {Moved:F2} m, turned {Mathf.RadToDeg(Turned):F0} deg, {Stale} stale");
    }

    /// <summary>Watches the ghost for <paramref name="seconds"/>; <paramref name="each"/> drives the body, given the time gone by.</summary>
    private async Task<Jitter> Watch(FootPlayer me, double seconds, Action<double>? each = null)
    {
        var tool = _items.BuildTool;
        var seen = new List<(double T, Ghosted G)>();
        int frames = 0, changes = 0, reversals = 0, stale = 0;
        float moved = 0f, turned = 0f;
        Transform3D last = default;
        double from = GameClock.Now;
        // sampled last in the frame: the ghost and the camera as they are drawn
        _late ??= AddLate();
        while (GameClock.Now - from < seconds)
        {
            each?.Invoke(GameClock.Now - from);
            await ToSignal(_late, LateTick.SignalName.Ticked);
            var shown = tool.Last;
            if (shown.World == default) continue;
            frames++;
            var g = Ghosted.Of(shown);
            // what a click would build now, from the camera as it was drawn
            if (Ghosted.Of(tool.Aim(me, false)) != g) stale++;
            double now = GameClock.Now;
            if (seen.Count > 0 && seen[^1].G != g)
            {
                changes++;
                if (OS.GetCmdlineUserArgs().Contains("trace"))
                    GD.Print($"[steady] {GameClock.Now - from:F2} {seen[^1].G} -> {g} from {me.Camera.GlobalPosition} {shown.Reason}");
                for (int i = seen.Count - 2; i >= 0 && now - seen[i].T <= 0.3; i--)
                    if (seen[i].G == g) { reversals++; break; }
            }
            if (last != default)
            {
                moved += last.Origin.DistanceTo(shown.World.Origin);
                turned += last.Basis.GetRotationQuaternion().AngleTo(shown.World.Basis.GetRotationQuaternion());
            }
            last = shown.World;
            if (seen.Count == 0 || seen[^1].G != g) seen.Add((now, g));
            else seen[^1] = (now, g);
        }
        return new Jitter(frames, changes, reversals, moved, turned, stale);
    }

    private partial class LateTick : Node
    {
        [Signal] public delegate void TickedEventHandler();
        public override void _Process(double delta) => EmitSignal(SignalName.Ticked);
    }

    private LateTick? _late;

    private LateTick AddLate()
    {
        var late = new LateTick { ProcessPriority = 1000 };
        AddChild(late);
        return late;
    }

    private async Task Steady(FootPlayer me, Structures structures)
    {
        var tool = _items.BuildTool;
        _items.Inventory.Select(Items.Inventory.HotbarSize - 1);
        _items.Inventory.SetHolstered(false);
        var home = me.GlobalPosition;
        // a structure on open ground 30 m east, and a platform at storey 1 30 m west
        long beside = await Raise(structures, home + new Vector3(30f, 0f, 0f), false);
        long platform = await Raise(structures, home + new Vector3(-30f, 0f, 0f), true);
        await Seconds(2.5);
        foreach (bool first in new[] { false, true })
        {
            if (me.IsFirstPerson != first) { Act(PlayerInput.CameraToggle, true); Act(PlayerInput.CameraToggle, false); }
            string view = first ? "1st" : "3rd";
            foreach (var kind in new[] { PieceKind.Floor, PieceKind.Wall, PieceKind.Stairs })
            {
                tool.Select(kind, BuildMaterial.Wood);
                // open ground
                await Stand(me, home + new Vector3(0f, 0.3f, 0f), 0f, -0.45f);
                // a hand that is never quite still: a third of a degree at 3 Hz
                Report($"{view} {kind} still", await Watch(me, 3, t => { me.LookYaw = 0.006f * Mathf.Sin((float)t * 19f); me.LookPitch = -0.45f + 0.004f * Mathf.Sin((float)t * 23f); }));
                me.LookYaw = 0f;
                me.LookPitch = -0.45f;
                Report($"{view} {kind} turning", await Watch(me, 3, t => me.LookYaw = (float)t * 0.35f));
                await Stand(me, home + new Vector3(0f, 0.3f, 0f), 0f, -0.45f);
                Act(PlayerInput.MoveForward, true);
                Report($"{view} {kind} walking", await Watch(me, 3));
                Act(PlayerInput.MoveForward, false);
                await Stand(me, home + new Vector3(0f, 0.3f, 0f), 0f, -0.45f);
                Act(PlayerInput.MoveRight, true);
                Report($"{view} {kind} strafing", await Watch(me, 3));
                Act(PlayerInput.MoveRight, false);
                // beside the structure, walking along it
                var frame = structures.All[beside].WorldTransform(structures.Origin);
                await Stand(me, frame * new Vector3(-1f, 0.5f, 7f), 0f, -0.45f);
                Act(PlayerInput.MoveRight, true);
                Report($"{view} {kind} beside", await Watch(me, 3));
                Act(PlayerInput.MoveRight, false);
                // on the platform, its east edge: looking out over it, then walking along it
                var deck = structures.All[platform].WorldTransform(structures.Origin);
                await Stand(me, deck * new Vector3(4.4f, BuildGrid.Storey + 0.15f, 1.2f), -Mathf.Pi / 2, -0.7f);
                Report($"{view} {kind} edge still", await Watch(me, 3, t => me.LookPitch = -0.7f + 0.006f * Mathf.Sin((float)t * 17f)));
                Act(PlayerInput.MoveRight, true);
                Report($"{view} {kind} edge walking", await Watch(me, 1.2));
                Act(PlayerInput.MoveRight, false);
            }
        }
        if (me.IsFirstPerson) { Act(PlayerInput.CameraToggle, true); Act(PlayerInput.CameraToggle, false); }
        foreach (long id in new[] { beside, platform })
            foreach (var slot in structures.All[id].Pieces.Keys.ToList())
                if (structures.All.TryGetValue(id, out var s) && s.Pieces.ContainsKey(slot)) structures.RequestRemove(id, slot, _ => { });
        await Seconds(0.5);
    }

    /// <summary>Held still: nothing but the settling change. Moving: clean steps, never back and forth. Always what Use would build.</summary>
    private void Report(string what, Jitter j) => Expect(
        j.Reversals == 0 && j.Stale == 0 && j.Changes <= (what.EndsWith("still") ? 1 : 12), $"steady {what}: {j}");

    private async Task Stand(FootPlayer me, Vector3 at, float yaw, float pitch)
    {
        me.GlobalPosition = at;
        me.LookYaw = yaw;
        me.LookPitch = pitch;
        await Until(() => me.IsOnFloor(), 3);
        await Seconds(0.8);
    }

    /// <summary>A structure for the steadiness checks: a grounded floor, or a 2 x 1 platform on two pillars.</summary>
    private async Task<long> Raise(Structures structures, Vector3 at, bool platform)
    {
        var before = structures.All.Keys.ToHashSet();
        var ground = at with { Y = (structures.GroundAt!(at) ?? at.Y) + 0.02f };
        var first = platform ? new Piece(Slot.Volume(0, 0, 0), PieceKind.Pillar, 0, BuildMaterial.Wood, true)
            : new Piece(Slot.Floor(0, 0, 0), PieceKind.Floor, 0, BuildMaterial.Wood, true);
        string? answer = "waiting";
        structures.RequestBuild(0, new Transform3D(Basis.Identity, ground), first, r => answer = r);
        await Until(() => answer != "waiting", 3);
        var s = structures.All.Values.First(x => !before.Contains(x.Id));
        if (platform)
        {
            await Build(s, new Piece(Slot.Volume(1, 0, 0), PieceKind.Pillar, 0, BuildMaterial.Wood, true), null);
            for (int x = 0; x < 2; x++) await Build(s, new Piece(Slot.Floor(x, 1, 0), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
        }
        return s.Id;
    }
}
