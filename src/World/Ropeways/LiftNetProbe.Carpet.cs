using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Player;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World.Ropeways;

/// <summary>
/// <c>--liftnet A|B|SOLO --carpet</c>: the ski area's magic carpet (#3383). Two players, A on foot and B on skis, stand on the belt near
/// its top and touch nothing: each is carried up and off past the end, and sees the other's copy carried at the belt's speed. SOLO walks
/// on from the snow in front, off to one side and on again, then stands there on skis and on a board, with pictures.
/// </summary>
public partial class LiftNetProbe
{
    private static bool OnBelt => Core.CmdArgs.Has("--carpet");

    /// <summary>Where a body is on a carpet: up it, and to the right of its middle, m.</summary>
    private static (float Along, float Across) Where(FootPlayer body, RopewayLine line)
    {
        var (e, n) = body.Origin!.ToLv95(body.GlobalPosition);
        var (along, across, _, _) = LiftCarpet.On(line, e, n);
        return (along, across);
    }

    /// <summary>The carpet, with this player put down at a place on it or beside it.</summary>
    private async Task<RopewayLine?> CarpetAt(System.Func<RopewayLine, float> along, float across)
    {
        double x = FixtureLifts.NurseryX(System.Array.FindIndex(FixtureLifts.Nursery, k => k.Type == "magic_carpet"));
        var (e, n) = CoursePlace.Active!.Lv95(x, FixtureLifts.FootY);
        RopewayLine? line = null;
        bool loaded = await Until(() => (line = RopewayService.Instance?.CarpetsNear(e, n).FirstOrDefault()) != null, 60);
        Expect(loaded, "the ski area's magic carpet is there");
        return loaded && await PutOn(line!, along(line!), across) ? line : null;
    }

    private async Task<bool> PutOn(RopewayLine line, float along, float across)
    {
        Vector3 at = default;
        // its belt is laid once somebody is near: first onto the ground there, then onto the belt
        bool ground = await Until(() => Spot(out at), 90);
        Expect(ground, "the ground under the carpet loaded");
        if (!ground) return false;
        Me!.DebugLaunch(at + Vector3.Up * 0.5f, Vector3.Zero);
        bool solid = await Until(() => Me!.GetParent().GetNodeOrNull<Node3D>($"MagicCarpets/Carpet_{line.Id}") != null, 60);
        Expect(solid, "its belt lies there");
        if (!solid || !Spot(out at)) return false;
        Me!.DebugLaunch(at + Vector3.Up * 0.3f, Vector3.Zero);
        bool standing = await Until(() => Me!.IsOnFloor(), 10);
        Expect(standing, "stands there");
        return standing;

        bool Spot(out Vector3 world)
        {
            world = default;
            if (Me is not { Origin: { } origin, Terrain: { } terrain }) return false;
            var (e, n, _, de, dn) = line.At(along);
            float past = along - Mathf.Clamp(along, 0, line.Length);
            world = origin.ToWorld(e + de * past + dn * across, n + dn * past - de * across, 0);
            if (!terrain.TryGetHeight(world, out float h) || !terrain.HasCollisionAt(world)) return false;
            world.Y = h;
            return true;
        }
    }

    private async Task RunCarpetPair()
    {
        string other = _role == "A" ? "B" : "A";
        // both well below the top at first; each says so before either looks
        if (await CarpetAt(l => l.Length - (_role == "A" ? 26 : 30), 0) is not { } line) return;
        if (_role == "B") Expect(await Until(() => Me!.SetRide(RideKind.Skis), 20), "B is on skis");
        Say("ready");
        if (!await Heard(other, "ready", 150)) { Expect(false, $"{other} was never ready"); return; }
        // together again, whatever one waited for the other
        if (!await PutOn(line, line.Length - (_role == "A" ? 18 : 22), 0)) return;
        await Seconds(2);
        float mine = Where(Me!, line).Along, theirs = 0;
        bool seen = await Until(() => Other() is { } o && (theirs = Where(o, line).Along) > line.Length - 24, 10);
        Expect(seen, $"the other's copy is on the belt ({theirs:F1} of {line.Length:F1} m)");
        if (!seen) return;
        double from = Now;
        await Seconds(10);
        double took = Now - from;
        var (along, across) = Where(Me!, line);
        var (copy, side) = Where(Other()!, line);
        double own = (along - mine) / took, seenAt = (copy - theirs) / took;
        GD.Print($"{Log} belt {line.Speed:F2} m/s: carried at {own:F2}, the copy at {seenAt:F2}, {across:F2} and {side:F2} m off its middle, {took:F1} s");
        Expect(Mathf.Abs(own - line.Speed) < 0.1 && Me!.OnCarpet && Me.IsOnFloor(), $"carried up at the belt's speed with no key ({own:F2} m/s of {line.Speed:F2})");
        Expect(Mathf.Abs(seenAt - line.Speed) < 0.15, $"the copy is carried as fast ({seenAt:F2} m/s)");
        Expect(Mathf.Abs(across) < 0.3f && Mathf.Abs(side) < 0.4f, "both still in its middle");
        Expect(await Until(() => Where(Me!, line).Along > line.Length + 1.5f && !Me!.OnCarpet, 40), $"taken off past the top ({Where(Me!, line).Along - line.Length:F1} m past it)");
        Say("off");
        Expect(await Heard(other, "off", 40), $"{other} came off too");
        await Seconds(1);
        float past = Other() is { } there ? Where(there, line).Along - line.Length : -99;
        Expect(past is > 1 and < 8, $"the copy stands past the top ({past:F1} m)");
    }

    private static double Now => RopewayService.Sim;

    private async Task RunCarpetSolo()
    {
        if (await CarpetAt(_ => -2, 0) is not { } line) return;
        var me = _mine!;
        var eye = new Camera3D { Fov = 50, Far = 2000 };
        GetParent().AddChild(eye);
        var (_, _, _, de, dn) = line.At(1);
        Vector3 fwd = new(de, 0, -dn), right = new(dn, 0, de);
        void Look(float side, float ahead, float up)
        {
            var on = me.GlobalPosition + Vector3.Up * 0.7f;
            eye.LookAtFromPosition(on + right * side + fwd * ahead + Vector3.Up * up, on);
            eye.MakeCurrent();
        }
        async Task Shoot(string name, float side, float ahead, float up)
        {
            Look(side, ahead, up);
            await Seconds(0.15);
            Look(side, ahead, up);
            await Picture(name);
        }
        await Shoot("1_before", 4, -4, 2.5f);

        // on over its foot, walking; then nothing
        me.WalkControls = () => (fwd, false);
        bool on = await Until(() => me.OnCarpet && Where(me, line).Along > 0.8f, 10);
        me.WalkControls = () => (Vector3.Zero, false);
        Expect(on, $"walks onto it from the snow in front ({Where(me, line).Along:F1} m up it)");
        await Rides(me, line, 4, "on foot");
        await Shoot("2_on_foot", 3, 2.5f, 1.2f);
        await Shoot("3_from_below", 0.8f, -4.5f, 2f);

        // off to the side and back on, over its edge
        me.WalkControls = () => (right, false);
        bool off = await Until(() => Where(me, line).Across > 1.6f, 10);
        me.WalkControls = () => (Vector3.Zero, false);
        await Seconds(1);
        float stood = Where(me, line).Along;
        await Seconds(2);
        Expect(off && !me.OnCarpet && Mathf.Abs(Where(me, line).Along - stood) < 0.2f, "steps off sideways and stays there");
        await Shoot("4_stepped_off", 4, 3, 1.5f);
        me.WalkControls = () => (-right, false);
        on = await Until(() => Mathf.Abs(Where(me, line).Across) < 0.3f, 10);
        me.WalkControls = null;
        Expect(on, "and back on over its edge");
        await Rides(me, line, 2, "back on it");

        foreach (var kind in new[] { RideKind.Skis, RideKind.Snowboard })
        {
            me.SetRide(RideKind.OnFoot);
            // where it is steepest
            if (!await PutOn(line, line.Length * 0.5f, 0)) return;
            Expect(await Until(() => me.SetRide(kind), 20), $"puts on {kind}");
            await Seconds(1);
            await Rides(me, line, 5, $"on {kind}");
            await Shoot(kind == RideKind.Skis ? "5_skis" : "6_board", 3, 2.5f, 1.2f);
        }
        if (!await PutOn(line, line.Length - 5, 0)) return;
        await Shoot("7_near_the_top", 4, 6, 2.5f);
        Expect(await Until(() => Where(me, line).Along > line.Length + 1.5f && !me.OnCarpet, 30), "off past the top by itself");
        await Seconds(1);
        await Shoot("8_off", 4, -5, 2.5f);
        Expect(me.IsOnFloor() && !me.Ragdolled, "on its feet up there");
        Look(14, -70, 12);
        await Seconds(1);
        await Picture("9_along_it");
    }

    /// <summary>Carried at the belt's speed for some seconds, on its middle and on its floor.</summary>
    private async Task Rides(FootPlayer me, RopewayLine line, double seconds, string how)
    {
        await Seconds(0.7);
        var (from, _) = Where(me, line);
        double start = Now;
        await Seconds(seconds);
        var (to, across) = Where(me, line);
        double speed = (to - from) / (Now - start);
        Expect(Mathf.Abs(speed - line.Speed) < 0.1 && me.OnCarpet && Mathf.Abs(across) < 0.5f, $"{how}: carried at {speed:F2} m/s of {line.Speed:F2}, {across:F2} m off its middle");
    }
}
