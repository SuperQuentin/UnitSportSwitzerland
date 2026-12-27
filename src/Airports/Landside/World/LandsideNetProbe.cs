using System.Globalization;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>
/// <c>--landside A|B|SOLO|LOOK</c> with <c>--chunks fixture:airport</c> (#2633; online driven by <c>tools/landsidenetcheck.sh</c>):
/// from the car park to the check-in hall.
/// <list type="bullet">
/// <item>A (and SOLO) walks the marked way from the furthest car park to the door and into the hall, on its own feet, through every collision;</item>
/// <item>B stands at the kerb and watches: A comes along the way it worked out itself, and one of the server's bots does too;</item>
/// <item><c>--landsideterminal ID</c> takes another main terminal than the first, <c>--landsidefrom P2,Bus,Station</c> walks from those places one after the other (SOLO);</item>
/// <item>LOOK (windowed, offline, <c>--landsideshots DIR</c>): pictures of the walk, its posts and the kerb; with <c>--landsidefrom</c> those ways are walked first and
/// pictured on their bridges; <c>--landsideviews bridge,kerb</c> takes only the pictures so named (each takes up to a minute);</item>
/// <item>several terminals one after the other: <c>--landsideterminal A,B --landsidefrom "P1,Station;P11"</c>. SOLO and LOOK also go over the last 300 m of each
/// way in by road: no step in it, nothing solid on it (#2999).</item>
/// </list>
/// </summary>
public partial class LandsideNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--landside");

    public LandsideNetProbe(ItemController items) : base(items, "landside", "LS") { }
    public LandsideNetProbe() : this(null!) { }

    private bool Solo => _role is "SOLO" or "LOOK";

    /// <summary>The player, kept while the pictures' own camera is the current one.</summary>
    private Player.FootPlayer? _body;
    protected override Player.FootPlayer? Me => _body ?? base.Me;

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (Solo ? !await OnFoot() : !await Joined(150)) { if (Solo) Expect(false, "a player on the ground"); await Finish(0); return; }
        bool known = await Until(() => AirportTerminals.Known.Any(p => p.Input.Role == TerminalRole.Main), 60);
        Expect(known, "the airport's network has a terminal with a street");
        if (!known) { await Finish(0); return; }
        string[] ids = CmdArgs.Value("--landsideterminal")?.Split(',') ?? [""], froms = CmdArgs.Value("--landsidefrom")?.Split(';') ?? [];
        for (int i = 0; i < ids.Length; i++) if (!await At(ids[i], i < froms.Length ? froms[i] : null, last: i == ids.Length - 1)) { await Finish(0); return; }
        await Finish(3);
    }

    private async Task<bool> At(string id, string? froms, bool last)
    {
        var place = AirportTerminals.Known.Where(p => p.Input.Role == TerminalRole.Main).OrderBy(p => p.Terminal.Id == id ? 0 : 1).First();
        var kerb = place.Input.Kerb ?? new Vector2(0, place.Outline.Min.Y - 12);
        Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(kerb.X, 3, kerb.Y))), Vector3.Zero);
        TerminalBuilding? building = null;
        LandsideReady? ready = null;
        bool planned = await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out building) == true
            && (ready = LandsideStore.Of(place, building!.Shape.Plan)) != null, 150);
        Expect(planned, $"{place.Key} stands and its street side is planned");
        if (!planned) return false;
        var walks = ready!.Plan.Walks;
        GD.Print($"{Log} ways {ready.Plan.Fingerprint():x16}");
        Expect(walks.Walks.Count > 0 && walks.Notes.Count == 0, $"every car park and stop has its way ({walks.Walks.Count} of {walks.Places.Count}) {string.Join("; ", walks.Notes)}");
        var walk = walks.Walks.FirstOrDefault(w => walks.Places[w.Place].Kind == AccessPlaceKind.CarPark);
        Expect(walk != null, "one of them comes from a car park");
        if (walk != null)
        {
            var line = ready.Way(walk);
            if (Solo && froms is { } from)
                foreach (string name in from.Split(','))
                {
                    var named = walks.Walks.FirstOrDefault(w => walks.Places[w.Place] is var p && (p.Label.Length > 0 ? p.Label : p.Kind.ToString()) == name || $"{walks.Places[w.Place].Kind} {walks.Places[w.Place].Label}" == name);
                    Expect(named != null, $"a way from {name}");
                    if (named == null) continue;
                    await Walk(place, building!, name, ready.Way(named));
                    walk = named;
                }
            if (Solo && CmdArgs.Value("--chunks")?.StartsWith("fixture") != true) await Roads(place);
            if (_role == "LOOK") await Look(place, ready, walk, last);
            else if (Solo && froms != null) { }
            else if (_role == "B") await Watch(place, line); else await Walk(place, building!, walks.Places[walk.Place].Label, line);
        }
        return true;
    }

    /// <summary>The last of each way in by road, as the ground a car meets there: a wall across the lane to the kerb stood at Geneva.</summary>
    private async Task Roads(TerminalPlace place)
    {
        if (!await Until(() => AirportLandside.Instance!.RoadWays(place.Site) != null, 150)) { Expect(false, "the ways in are planned"); return; }
        var done = new HashSet<(int, int)>();
        int steps = 0;
        var faults = new List<string>();
        foreach (var way in AirportLandside.Instance!.RoadWays(place.Site)!)
        {
            float road = float.NaN, left = 0;
            for (int i = 1; i < way.Count; i++) left += (float)way[i].DistanceTo(way[i - 1]);
            for (int i = 1; i < way.Count; i++)
            {
                float len = (float)way[i].DistanceTo(way[i - 1]);
                for (float at = 0; at < len; at += 1)
                {
                    if (left - at > 300) continue;
                    Vector3 P(float s) => Me!.Origin!.ToWorld(way[i - 1]).Lerp(Me.Origin!.ToWorld(way[i]), Math.Min(1, s / len));
                    var here = AirportTerminals.Instance!.Transform(place).AffineInverse() * P(at);
                    if (!done.Add(((int)MathF.Round(here.X), (int)MathF.Round(here.Z)))) { road = float.NaN; continue; }
                    if (steps++ % 40 == 0)
                    {
                        Me!.DebugLaunch(P(at) with { Y = P(at).Y + 1 }, Vector3.Zero);
                        await Until(() => Me is { } me && me.IsOnFloor(), 20);
                    }
                    var p = P(at);
                    float ground = Me!.Terrain is { } t && t.TryGetHeight(p, out float y) ? y : p.Y, up = float.IsNaN(road) ? ground + 1.5f : road + 1.5f;
                    var space = Me.GetWorld3D().DirectSpaceState;
                    var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(p with { Y = up }, p with { Y = up - 5 }, Me.CollisionMask, [Me.GetRid()]));
                    if (hit.Count == 0) { road = float.NaN; continue; }
                    float on = hit["position"].AsVector3().Y;
                    if (!float.IsNaN(road) && Math.Abs(on - road) > 0.4f) faults.Add(string.Create(CultureInfo.InvariantCulture, $"a step of {on - road:F1} m at {here.X:F0},{here.Z:F0}"));
                    road = on;
                    var eye = p with { Y = on + 1 };
                    var ahead = ((P(len) - P(0)) with { Y = 0 }).Normalized();
                    var wall = space.IntersectRay(PhysicsRayQueryParameters3D.Create(eye, eye + ahead * 1.2f, Me.CollisionMask, [Me.GetRid()]));
                    if (wall.Count > 0 && MathF.Abs(wall["normal"].AsVector3().Y) < 0.6f) faults.Add(string.Create(CultureInfo.InvariantCulture, $"{(wall["collider"].AsGodotObject() as Node)?.GetParent()?.Name} across it at {here.X:F0},{here.Z:F0}"));
                }
                left -= len;
            }
        }
        Expect(steps > 0 && faults.Count == 0, $"the last 300 m of the ways in by road are open and even, {steps} m of them: {string.Join("; ", faults.Take(40))}");
    }

    /// <summary>A course starts in the free camera: on foot, by the key.</summary>
    private async Task<bool> OnFoot()
    {
        for (int i = 0; i < 30; i++)
        {
            if (await Until(() => Me is { } me && me.IsOnFloor(), 4)) return true;
            if (Me != null) continue;
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
        }
        return false;
    }

    private static Vector3 World(TerminalPlace place, Vector2 p, float up = 0) => AirportTerminals.Instance!.Transform(place) * new Vector3(p.X, up, p.Y);

    private async Task Stand(TerminalPlace place, Vector2 at)
    {
        Me!.DebugLaunch(World(place, at, 1), Vector3.Zero);
        await Until(() => Me is { } me && me.IsOnFloor(), 30);
    }

    private async Task Walk(TerminalPlace place, TerminalBuilding building, string from, List<Vector2> line)
    {
        await Stand(place, line[0]);
        if (!Solo) await Heard("B", "watching", 120);
        Say("walking");
        int leg = 1;
        double began = GameClock.Now, moved = began;
        float nearest = float.MaxValue;
        Me!.WalkControls = () =>
        {
            if (leg >= line.Count) return (Vector3.Zero, false);
            var to = World(place, line[leg]) - Me.GlobalPosition;
            to.Y = 0;
            if (to.Length() < nearest - 0.2f) (nearest, moved) = (to.Length(), GameClock.Now);
            if (to.Length() < 0.4f) { leg++; nearest = float.MaxValue; }
            return (to.Normalized(), true);
        };
        await Until(() => leg >= line.Count || GameClock.Now - moved > 8, 400);
        Me.WalkControls = null;
        float length = 0;
        for (int i = 1; i < line.Count; i++) length += line[i].DistanceTo(line[i - 1]);
        Expect(leg >= line.Count, string.Create(CultureInfo.InvariantCulture, $"walked the marked way from {from} to the door: {length:F0} m in {GameClock.Now - began:F0} s (point {leg} of {line.Count})"));
        if (leg < line.Count)
        {
            var on = Enumerable.Range(0, Me.GetSlideCollisionCount()).Select(i => Me.GetSlideCollision(i)).Where(c => MathF.Abs(c.GetNormal().Y) < 0.7f).Select(c => c.GetCollider() is Node n ? $"{n.GetParent()?.Name}/{n.Name} at {c.GetPosition() - Me.GlobalPosition} from the feet, normal {c.GetNormal()}" : "?").Distinct();
            var here = AirportTerminals.Instance!.Transform(place).AffineInverse() * Me.GlobalPosition;
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log} stuck at {here} of the terminal, {Me.Global.Geodetic}, on the way to {line[leg]}, against {string.Join(", ", on)}"));
            // how high it is: what a planner that knows only heights would have to go by
            var fore = (World(place, line[leg]) - Me.GlobalPosition) with { Y = 0 };
            var space = Me.GetWorld3D().DirectSpaceState;
            foreach (float up in new[] { 0.15f, 0.3f, 0.5f, 0.8f, 1.2f, 1.7f })
            {
                var eye = Me.GlobalPosition + Vector3.Up * up;
                var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(eye, eye + fore.Normalized() * 1.5f, Me.CollisionMask, [Me.GetRid()]));
                GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log}   {up:F2} m over the feet, ahead: {(hit.Count == 0 ? "free" : $"{(hit["collider"].AsGodotObject() as Node)?.Name} after {hit["position"].AsVector3().DistanceTo(eye):F2} m")}"));
            }
            Say("back");
            return;
        }
        var plan = building.Shape.Plan;
        var trip = await Task.Run(() => AirportTerminals.TripToGate(plan, plan.Frame.In(line[^1]), 0));
        if (trip != null)
        {
            var route = new TerminalRoute(trip.In.Take(3).ToList());
            Me.WalkControls = () => (building.Ready(building.ToLocal(Me.GlobalPosition), 12) ? route.Wish(building, Me.GlobalPosition, GameClock.Now) : Vector3.Zero, false);
            await Until(() => route.Done || route.Stuck, 60);
            Me.WalkControls = null;
        }
        Expect(AirportTerminals.Inside(Me.GlobalPosition), "and in by it, into the hall");
        await Seconds(1);
        Say("back");
    }

    private async Task Watch(TerminalPlace place, List<Vector2> line)
    {
        await Stand(place, line[^1] + (line[^2] - line[^1]).Normalized().Orthogonal() * 4);
        Say("watching");
        int on = 0, off = 0, bot = 0;
        float first = float.MaxValue, last = float.MaxValue, botFirst = float.MaxValue, botLast = float.MaxValue;
        bool Ended() => _heard.Any(l => l.Contains("LS A back", StringComparison.Ordinal));
        await Until(() =>
        {
            foreach (var n in GetTree().GetNodesInGroup(FootPlayer.Group))
            {
                if (n is not FootPlayer p || p == Me || p.IsMultiplayerAuthority()) continue;
                var q = AirportTerminals.Instance!.Transform(place).AffineInverse() * p.GlobalPosition;
                var at = new Vector2(q.X, q.Z);
                float far = Enumerable.Range(1, line.Count - 1).Min(i => Geometry2D.GetClosestPointToSegment(at, line[i - 1], line[i]).DistanceTo(at));
                if (FootPlayer.NetId(p.Name) is long id && id < 0)
                {
                    if (far > 6) continue;
                    bot++;
                    (botFirst, botLast) = (Math.Min(botFirst, at.DistanceTo(line[0])), Math.Min(botLast, at.DistanceTo(line[^1])));
                }
                else if (_heard.Any(l => l.Contains("LS A walking", StringComparison.Ordinal)) && !place.Outline.Contains(at))
                {
                    if (far < 2.5f) on++; else off++;
                    (first, last) = (Math.Min(first, at.DistanceTo(line[0])), Math.Min(last, at.DistanceTo(line[^1])));
                }
            }
            return Ended() && (botLast < 4 || !CmdArgs.Has("--landsidebot"));
        }, 420);
        Expect(on > 100 && off * 50 < on && first < 5 && last < 4, string.Create(CultureInfo.InvariantCulture, $"B saw A on the way B worked out ({on} frames on it, {off} off it), from {first:F0} m of its start to {last:F0} m of the door"));
        if (CmdArgs.Has("--landsidebot"))
            Expect(bot > 100 && botFirst < 30 && botLast < 4, string.Create(CultureInfo.InvariantCulture, $"B saw the server's bot follow it ({bot} frames), from {botFirst:F0} m of its start to {botLast:F0} m of the door"));
    }

    private async Task Look(TerminalPlace place, LandsideReady ready, AccessWalk walk, bool roads)
    {
        string dir = CmdArgs.Value("--landsideshots", notFlag: true) ?? "test_output/landside";
        dir = Path.Combine(dir, place.Terminal.Id.Replace('/', '-'));
        Directory.CreateDirectory(dir);
        var plan = ready.Plan;
        var views = new List<(string Name, Vector2 From, float Up, Vector2 To, float ToUp)>();
        var whole = plan.Walks.Whole(walk);
        double length = SiteGeometry.Length(whole);
        int n = 0;
        foreach (var post in plan.Walks.Posts.Where(p => SiteGeometry.NearestOnLine(whole, p.On).Distance < 0.5).OrderBy(p => KerbPlan.Project(whole, p.On, out _)))
        {
            // as somebody comes up to it
            double s = KerbPlan.Project(whole, post.On, out _);
            // (the first one by somebody coming back: behind the start may be a wall)
            var from = AccessWalks.Along(whole, s < 5 ? s + 5 : s - 5).At;
            views.Add(($"post{n++}", place.In(from), 1.75f, place.In(post.At), 1.9f));
        }
        // a bridge or an underpass from the side, then along it
        var over = plan.Walks.WholeOver(walk).Over;
        for (int i = 1; i < whole.Count; i++)
        {
            if (over[i] < 0 || whole[i].DistanceTo(whole[i - 1]) < 8) continue;
            var (a, b) = (place.In(whole[i - 1]), place.In(whole[i]));
            views.Add(($"bridge{n}_side", (a + b) / 2 + (b - a).Orthogonal().Normalized() * 32, 9, (a + b) / 2, 3));
            views.Add(($"bridge{n++}_on", a - (b - a).Normalized() * 6, 3.2f, b, 2));
            if (n > 14) break;
        }
        // the posts of doors no marked way starts at, as somebody comes out
        foreach (var post in plan.Walks.Posts.Where(p => p.Fingers.All(f => f.Place >= 0) && p.On.DistanceTo(whole[^1]) > 12).Take(3))
            views.Add(($"door{n++}", place.In(post.On - SitePoint.Dir(post.Fingers[0].Heading) * 5), 1.75f, place.In(post.At), 1.9f));
        if (plan.Walks.Crossings.FirstOrDefault(c => SiteGeometry.NearestOnLine(whole, c.From).Distance < 1) is { } c)
        {
            var (a, b) = (place.In(c.From), place.In(c.To));
            views.Add(("crossing", a - (b - a) * 1.2f + (b - a).Orthogonal() * 0.8f, 4, (a + b) / 2, 0));
        }
        foreach (var bay in plan.Bays)
        {
            // as a driver comes up to it
            var back = SitePoint.Dir(bay.Drives) * -13;
            var side = SitePoint.Dir(bay.Drives + (bay.TerminalOnRight ? -90 : 90)) * 3;
            views.Add(($"kerb_{bay.Use}", place.In(bay.Post + back + side), 2.4f, place.In(bay.Edge[Math.Min(bay.Edge.Count - 1, 3)]), 1.2f));
        }
        var middle = place.In(AccessWalks.Along(whole, length * 0.6).At);
        views.Add(("above", middle + (place.In(whole[0]) - place.In(whole[^1])).Normalized() * 90, 70, place.In(whole[^1]), 0));

        if (CmdArgs.Value("--landsideviews") is { } only) views.RemoveAll(v => !only.Split(',').Any(o => v.Name.StartsWith(o, StringComparison.Ordinal)));
        _body = Me;
        var before = GetViewport().GetCamera3D();
        var camera = new Camera3D { Fov = 65, Near = 0.1f, Far = 60000 };
        AddChild(camera);
        camera.MakeCurrent();
        foreach (var layer in GetTree().Root.FindChildren("*", "CanvasLayer", true, false)) ((CanvasLayer)layer).Visible = false;
        foreach (var (name, from, up, to, toUp) in views)
        {
            // the player goes along: the ground is finest round it
            Me!.DebugLaunch(World(place, from + (from - to).Normalized() * 6, 1), Vector3.Zero);
            float foot = Ground(place, from), aim = Ground(place, to);
            camera.LookAtFromPosition(World(place, from, foot + up), World(place, to, aim + toUp));
            await Seconds(3);
            await Until(() => AirportLandside.Instance!.Settled(camera.GlobalPosition), 40);
            (foot, aim) = (Ground(place, from), Ground(place, to));
            camera.LookAtFromPosition(World(place, from, foot + up), World(place, to, aim + toUp));
            await Seconds(2);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
            GD.Print($"{Log} wrote {name}.png");
        }

        if (!roads) { before.MakeCurrent(); _body = null; camera.QueueFree(); return; }
        // the road signs as a driver sees them: every one from a motorway, and a few of each kind of road
        await Until(() => AirportLandside.Instance!.RoadSigns(place.Site) != null, 120);
        var signs = AirportLandside.Instance!.RoadSigns(place.Site) ?? [];
        Expect(signs.Count > 0, $"{signs.Count} road signs lead here");
        var picked = signs.Select((s, i) => (s.Sign, i)).GroupBy(s => (s.Sign.For[0].Kind, Math.Min(1, s.Sign.Over), s.Sign.For.Count)).OrderByDescending(g => g.Key)
            .SelectMany(g => g.Take(2)).Take(12).ToList();
        foreach (var (sign, i) in picked)
        {
            float back = sign.On is Terrain.Format.RoadClass.Motorway or Terrain.Format.RoadClass.Expressway ? 38 : 16;
            Vector3 At(float along, float up)
            {
                var (s, at, ahead) = AirportLandside.Instance!.RoadSigns(place.Site)![i];
                // (the driver, a little right of the middle of the road)
                float left = (float)s.At.DistanceTo(s.OnRoad) - 1.6f;
                var p = at + ahead * along + ahead.Cross(Vector3.Up).Normalized() * (along < 0 ? -left : 0);
                return p with { Y = (Me?.Terrain is { } t && t.TryGetHeight(p, out float y) ? y : p.Y) + up };
            }
            Me!.DebugLaunch(At(-back - 8, 1), Vector3.Zero);
            await Seconds(6);
            await Until(() => Me is { } me && me.IsOnFloor(), 30);
            camera.LookAtFromPosition(At(-back, 1.5f), At(0, 2.4f));
            await Seconds(3);
            camera.LookAtFromPosition(At(-back, 1.5f), At(0, 2.4f));
            await Seconds(1);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"sign{i}_{sign.For[0].Kind}{sign.For[0].Label}_{sign.Turn}.png"));
            GD.Print($"{Log} wrote sign{i}_{sign.For[0].Kind}{sign.For[0].Label}_{sign.Turn}.png");
        }
    }

    /// <summary>The ground's height in the terminal's frame, 0 where it is not in yet.</summary>
    private float Ground(TerminalPlace place, Vector2 p)
    {
        var frame = AirportTerminals.Instance!.Transform(place);
        var at = frame * new Vector3(p.X, 0, p.Y);
        return Me?.Terrain is { } t && t.TryGetHeight(at, out float h) ? (frame.AffineInverse() * (at with { Y = h })).Y : 0;
    }
}
