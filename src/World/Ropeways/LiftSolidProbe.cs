using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World.Ropeways;

/// <summary>
/// <c>--liftsolid "Cable car;Gondola" [--liftsolidfps N]</c> with <c>--world fixture --chunks fixture:lifts</c>, alone
/// (<c>tools/liftsolidcheck.sh</c>, #3383): how long the platform of a lift's bottom station takes to carry somebody who comes to it from
/// far away, from when the ground there is loaded, and whether it carries them all the while the lines are read again and it is built
/// anew. At N frames a second, a slow machine's.
/// </summary>
public partial class LiftSolidProbe : Core.ChatProbe
{
    public static bool Requested => Core.CmdArgs.Has("--liftsolid");

    /// <summary>The most it may take at 60 and at 5 frames a second, s: some four times what it took (Dec 30 2026).</summary>
    private static double Most => Fps > 0 && Fps < 20 ? 12 : 6;
    private static int Fps => int.TryParse(Core.CmdArgs.Value("--liftsolidfps"), out int n) ? n : 0;

    public LiftSolidProbe(ItemController items) : base(items, "liftsolid") { }
    public LiftSolidProbe() : this(null!) { }

    private FootPlayer? _mine;
    private double _pressed;
    private RopewayLine? _line;

    protected override FootPlayer? Me => _mine ?? base.Me;

    public override async void _Ready()
    {
        bool here = await Until(() =>
        {
            Airports.Traffic.AirTrafficCheck.OnFoot(Me, Core.GameClock.Now, ref _pressed);
            return Me is { } me && me.IsOnFloor();
        }, 150);
        Expect(here, "a player on the ground");
        if (here)
        {
            _mine = Me;
            if (Fps > 0) Engine.MaxFps = Fps;
            foreach (string name in (Core.CmdArgs.Value("--liftsolid") ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (!await One(name)) break;
        }
        await Finish(0);
    }

    private async Task<bool> One(string name)
    {
        int kind = Array.FindIndex(FixtureLifts.Main, k => k.Name == name);
        if (kind < 0) { Fail($"no lift '{name}' in the Ski area"); return false; }
        // so far off that nothing of the lifts stands
        Me!.DebugLaunch(Me.Origin!.ToWorld(Fun.FunWorld.At(FixtureLifts.X(kind) - 4000, FixtureLifts.FootY, 300)), Vector3.Zero);
        bool gone = await Until(() => LiftWorks.Instance is { } works && (_line == null || works.Station(_line.Key, false) == null) && !works.GetChildren().Any(c => c.Name.ToString().StartsWith("Station_", StringComparison.Ordinal)), 30);
        Expect(gone, "far away, no station stands");
        if (!gone) return false;

        var at = Fun.FunWorld.At(FixtureLifts.X(kind), FixtureLifts.FootY, 0);
        Vector3 spot = default;
        float ground = 0;
        Me.DebugLaunch(Me.Origin!.ToWorld(at) + Vector3.Up * 3, Vector3.Zero);
        var clock = Stopwatch.StartNew();
        bool loaded = await Until(() => Me!.Terrain!.TryGetHeight(spot = Me.Origin!.ToWorld(at), out ground), 60);
        Expect(loaded, $"{name}: the ground loaded");
        if (!loaded) return false;
        bool found = await Until(() => (_line = RopewayService.Instance?.Nearest(spot with { Y = ground }, 40)) is { } l && l.Name == name, 60);
        Expect(found, $"{name}: its line loaded");
        if (!found) return false;
        var plan = LiftStationPlan.Of(_line!, false);
        var stand = plan.Loading[0].Stand;
        Vector3 Place() => plan.Frame(Me!.Origin!, Me.Terrain).World(stand).Origin;
        Me!.DebugLaunch(Place() + Vector3.Up * 0.5f, Vector3.Zero);
        double known = clock.Elapsed.TotalSeconds;
        ulong frames = Engine.GetProcessFrames();
        bool solid = await Until(() => Carried(Place()), 240);
        double took = clock.Elapsed.TotalSeconds - known;
        GD.Print(FormattableString.Invariant($"{Log} {name}: ground and line after {known:0.0} s, solid {took:0.00} s and {Engine.GetProcessFrames() - frames} frames later"));
        Expect(solid && took < Most, $"{name}: its platform carries within {Most:0} s");
        if (!solid) return false;
        bool level = await Until(() => Me!.IsOnFloor() && Math.Abs(Me.GlobalPosition.Y - Place().Y) < 0.1f, 5);
        GD.Print(FormattableString.Invariant($"{Log} {name}: the player stands {Me!.GlobalPosition.Y - Place().Y:0.00} m over the platform's height ({(level ? "on it" : "NOT on it")})"));

        // the lines are read again, as when the lifts' details arrive
        await Until(() => LiftWorks.Instance!.Whole, 240);
        var stood = LiftWorks.Instance!.Station(_line!.Key, false);
        RopewayService.Instance!.Rebuild();
        clock.Restart();
        double last = 0, bare = 0, again = 0;
        while (clock.Elapsed.TotalSeconds < 240 && (again == 0 || clock.Elapsed.TotalSeconds < again + 2))
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            double now = clock.Elapsed.TotalSeconds;
            if (!Carried(Place())) bare += now - last;
            if (again == 0 && LiftWorks.Instance.Station(_line.Key, false) is { } node && node != stood) again = now;
            last = now;
        }
        GD.Print(FormattableString.Invariant($"{Log} {name}: read again, its new station stood after {again:0.0} s; nothing solid for {bare:0.00} s of it"));
        Expect(again > 0, $"{name}: the station was built anew");
        Expect(bare == 0, $"{name}: its platform carried all the while");
        return true;
    }

    /// <summary>Whether a station's solid is there at the platform's height.</summary>
    private bool Carried(Vector3 place)
    {
        var ray = PhysicsRayQueryParameters3D.Create(place + Vector3.Up * 1.5f, place + Vector3.Down * 0.1f);
        ray.Exclude = [Me!.GetRid()];
        using var hit = Me.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.Count > 0 && Math.Abs(((Vector3)hit["position"]).Y - place.Y) < 0.06f && hit["collider"].AsGodotObject() is StaticBody3D { Name: var n } && n == "Solid";
    }
}
