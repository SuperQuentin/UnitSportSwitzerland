using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// <c>--shuttleride A|B|SOLO</c> with <c>--chunks fixture:airport --airportdock</c> (#2977; online driven by
/// <c>tools/shuttleridecheck.sh</c>): the cabin to another building as players meet it. The test airport gets a dock.
/// <list type="bullet">
/// <item>A (and SOLO) walks into the terminal's cabin when its doors open, cannot leave it while they are shut, gets out in the dock and rides back;</item>
/// <item>B stands in the dock: A's body comes out of the cabin there, and is never seen anywhere between the two buildings.</item>
/// </list>
/// A real airport: <c>--shuttleride solo --shuttlebetween A:way/974071187</c> rides between those two of its buildings, and with
/// <c>--shuttleshots DIR</c> pictures are taken of the station, the ride and the hall over there with its people (<c>tools/shuttlelook.sh</c>).
/// </summary>
public partial class ShuttleProbe : ChatProbe
{
    public static string? Role => RoleArg("--shuttleride");

    public ShuttleProbe(ItemController items) : base(items, "shuttleride", "SR") { }
    public ShuttleProbe() : this(null!) { }

    private const string DockId = "dock";
    private static readonly string[] Between = CmdArgs.Value("--shuttlebetween", notFlag: true)?.Split(':') ?? [];
    private static readonly string? Shots = CmdArgs.Value("--shuttleshots", notFlag: true);

    /// <summary><c>--airportdock</c>, a check's: the airport with one building more, a dock of six stands 135 m beside its first terminal.</summary>
    public static AirportSite WithDock(AirportSite site)
    {
        if (site.Terminals.Count == 0 || site.Terminals.Exists(t => t.Id == DockId)) return site;
        var made = AirportSite.FromJson(site.ToJson());
        var main = made.Terminals[0];
        double x0 = main.Outline.Outer.Max(p => p.X) + 135, y0 = main.Outline.Outer.Average(p => p.Y) - 55;
        made.Terminals.Add(new SiteTerminal
        {
            Id = DockId, Name = "Dock", Base = main.Base, Height = 9, Levels = 1,
            Outline = new SiteArea { Outer = [new(x0, y0), new(x0 + 40, y0), new(x0 + 40, y0 + 110), new(x0, y0 + 110)] },
        });
        for (int i = 0; i < 6; i++)
        {
            bool east = i % 2 == 0;
            made.Stands.Add(new SiteStand
            {
                Id = $"D{i + 1}", Ref = $"D{i + 1}", At = new(east ? x0 + 65 : x0 - 25, y0 + 18 + i / 2 * 37), Heading = east ? 270 : 90, Size = AircraftCode.C,
                Kind = StandKind.Contact, Use = ApronUse.Passenger, Terminal = DockId,
            });
        }
        return made;
    }

    private FootPlayer? _me;
    /// <summary>Its player, also while a picture is taken with another camera.</summary>
    protected override FootPlayer? Me => base.Me is { } p ? _me = p : IsInstanceValid(_me) ? _me : null;

    private AirportTerminals Here => AirportTerminals.Instance!;

    public override async void _Ready()
    {
        _role = Role ?? "SOLO";
        if (_role == "SOLO" ? !await OnFoot() : !await Joined(150)) { if (_role == "SOLO") Expect(false, "a player on the ground"); await Finish(0); return; }
        bool known = await Until(() => AirportTerminals.Known.Count > 1, 60);
        var dock = AirportTerminals.Known.FirstOrDefault(p => p.Terminal.Id == (Between.Length > 1 ? Between[1] : DockId));
        var main = AirportTerminals.Known.FirstOrDefault(p => Between.Length > 0 ? p.Terminal.Id == Between[0] : p.Terminal.Id != DockId);
        Expect(known && dock != null && main != null, "the airport has the two buildings");
        if (!known || dock == null || main == null) { await Finish(0); return; }
        var kerb = main.Input.Kerb ?? new Vector2(0, main.Outline.Min.Y - 12);
        Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(main.Frame.ToEcef(kerb.X, 3, kerb.Y))), Vector3.Zero);
        TerminalBuilding? there = null, home = null;
        bool stand = await Until(() => Here.Standing.TryGetValue(main.Key, out home) && Here.Standing.TryGetValue(dock.Key, out there), 180);
        var (cabin, far) = (home?.Shuttles.FirstOrDefault(s => s.Way.To == dock.Terminal.Id), there?.Shuttles.FirstOrDefault(s => s.Way.To == main.Terminal.Id));
        Expect(stand && cabin != null && far != null, $"both stand with a cabin to the other: {home?.Shuttles.Count} and {there?.Shuttles.Count} cabins");
        if (!stand || cabin == null || far == null) { await Finish(0); return; }
        if (_role == "B") await Watch(home!, there!);
        else
        {
            if (_role == "A") await Heard("B", "watching", 240);
            await Before(cabin, home!);
            await Picture("1_station", cabin, Seen(cabin, home!), new Vector3(0, 1.6f, 0));
            await Seconds(2);
            Say("riding");
            if (await Ride(home!, there!, cabin, far)) { Say("in the dock"); await Seconds(3); await People(there!); await Ride(there!, home!, far, cabin); }
            Say("back");
        }
        await Finish(3);
    }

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

    /// <summary>In the hall before a cabin's doors.</summary>
    private async Task Before(TerminalShuttle cabin, TerminalBuilding building, float aside = 0)
    {
        // (a floor is solid only near an eye: put down before it is, one falls through and is put down again)
        for (int i = 0; i < 12; i++)
        {
            Me!.DebugLaunch(cabin.ToGlobal(new Vector3(aside, 0.3f, 5)), Vector3.Zero);
            if (await Until(() => building.Ready(building.ToLocal(Me!.GlobalPosition), 12) && Me.IsOnFloor() && Math.Abs(cabin.ToLocal(Me.GlobalPosition).Y) < 0.3f, 5)) return;
        }
    }

    private async Task<bool> Ride(TerminalBuilding from, TerminalBuilding to, TerminalShuttle cabin, TerminalShuttle far)
    {
        string way = $"{from.Name} to {to.Name}";
        Vector3 goal = cabin.ToGlobal(new Vector3(0.8f, 0, -0.5f));
        Me!.WalkControls = () => (cabin.OpenFor(4) || cabin.Holds(Me.GlobalPosition) ? Toward(goal) : Vector3.Zero, false);
        bool inside = await Until(() => cabin.Holds(Me.GlobalPosition) && Flat(goal) < 0.6f, 100);
        Expect(inside, string.Create(CultureInfo.InvariantCulture, $"{way}: walked into the cabin, at {cabin.ToLocal(Me.GlobalPosition).Snapped(0.1f)}"));
        if (!inside) { Me.WalkControls = null; return false; }
        await Until(() => cabin.Ride > 0.05f, 70);
        await Picture($"2_ride_to_{to.Name}", cabin, new Vector3(-1.3f, 1.75f, 1.5f), new Vector3(0.8f, 1.3f, -2));
        // against the shut doors: they hold
        var doors = cabin.ToGlobal(new Vector3(0.8f, 0, 6));
        Me.WalkControls = () => (Toward(doors), false);
        await Until(() => cabin.Ride > 0.35f, 40);
        Expect(cabin.Holds(Me.GlobalPosition), string.Create(CultureInfo.InvariantCulture, $"{way}: the shut doors hold, at {cabin.ToLocal(Me.GlobalPosition).Snapped(0.1f)}"));
        // where one last stood in this cabin, asked at every step of the body
        var before = cabin.ToLocal(Me.GlobalPosition);
        float faced = Angle(cabin);
        Me.WalkControls = () =>
        {
            if (cabin.Holds(Me.GlobalPosition)) (before, faced) = (cabin.ToLocal(Me.GlobalPosition), Angle(cabin));
            return (Vector3.Zero, false);
        };
        bool over = await Until(() => far.Holds(Me.GlobalPosition), 25);
        var after = far.ToLocal(Me.GlobalPosition);
        Expect(over && after.DistanceTo(before) < 0.3f && Mathf.Abs(Mathf.AngleDifference(faced, Angle(far))) < 0.05f,
            string.Create(CultureInfo.InvariantCulture, $"{way}: taken over to the same place in the other cabin ({before.Snapped(0.01f)}, {after.Snapped(0.01f)}) with {far.Ride * 100:F0} % of the ride over"));
        if (!over) { Me.WalkControls = null; return false; }
        var hall = far.ToGlobal(new Vector3(1.2f, 0, 6));
        Me.WalkControls = () => (far.OpenFor(0.3) ? Toward(hall) : Vector3.Zero, false);
        bool lay = await Until(() => Flat(hall) < 0.8f, 40);
        Me.WalkControls = null;
        Expect(lay && Me.IsOnFloor() && Here.At(Me.GlobalPosition)?.Building == to, $"{way}: walked out into the hall there");
        return lay;

        float Angle(TerminalShuttle c) => (c.GlobalTransform.AffineInverse() * Me!.GlobalTransform).Basis.GetEuler().Y;
    }

    /// <summary>Where a cabin's doors and who stands before them are seen from, as far off as may be and not out of another cabin.</summary>
    private Vector3 Seen(TerminalShuttle cabin, TerminalBuilding hall)
    {
        const float half = TerminalNorms.Station / 2 + 0.6f;
        var best = new Vector3(1.5f, 1.9f, 8);
        foreach (float z in new[] { 9f, 11f, 13f })
            foreach (float x in new[] { 5f, -5f, 3f, -3f, 1.5f, -1.5f })
            {
                var at = new Vector3(x, 1.9f, z);
                var eye = cabin.ToGlobal(at);
                if (hall.Shuttles.Any(s => s.ToLocal(eye) is var q && Math.Abs(q.X) < half && Math.Abs(q.Z) < half)) continue;
                if (new[] { new Vector3(0, 1.3f, 4.6f), new Vector3(0, 2.4f, half), new Vector3(1.5f, 1.2f, half) }.All(p =>
                    Me!.Space.IntersectRay(new PhysicsRayQueryParameters3D { From = eye, To = cabin.ToGlobal(p), CollisionMask = 1, Exclude = [Me.GetRid()] }).Count == 0)) { best = at; break; }
            }
        return best;
    }

    /// <summary>From one point of a node to another, with <c>--shuttleshots</c>.</summary>
    private async Task Picture(string name, Node3D of, Vector3 from, Vector3 to, double settle = 1.5)
    {
        if (Shots == null || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(Shots);
        var was = GetViewport().GetCamera3D();
        var camera = new Camera3D { Fov = 70, Near = 0.1f, Far = 60000 };
        GetTree().Root.AddChild(camera);
        camera.LookAtFromPosition(of.ToGlobal(from), of.ToGlobal(to));
        camera.MakeCurrent();
        var hidden = GetTree().Root.FindChildren("*", "CanvasLayer", true, false).Cast<CanvasLayer>().Where(c => c.Visible).ToList();
        foreach (var c in hidden) c.Visible = false;
        await Seconds(settle);
        // (what was said meanwhile has its words on a layer of its own)
        foreach (var c in GetTree().Root.FindChildren("*", "CanvasLayer", true, false).Cast<CanvasLayer>().Where(c => c.Visible)) { c.Visible = false; hidden.Add(c); }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(Shots, string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '-')) + ".png"));
        foreach (var c in hidden) c.Visible = true;
        was?.MakeCurrent();
        camera.QueueFree();
        GD.Print($"{Log} picture {name}");
    }

    /// <summary>Two pictures of a hall from where most of its people are seen, once some are there.</summary>
    private async Task People(TerminalBuilding hall)
    {
        if (Shots == null) return;
        Airports.People.TerminalPeople? people = null;
        await Until(() => (people = Airports.People.AirportPeople.Instance?.Standing.Values.FirstOrDefault(p => p.GetParent() == hall)) is { Ready: true }, 90);
        if (people is not { Ready: true, Places: { } places }) { Expect(false, "the hall over there has its crowd"); return; }
        List<Vector3> Here()
        {
            var now = Flights.AirportFlights.Now;
            int t = (int)(now - Airports.People.CrowdPlan.When(now, people.Longitude).Day).TotalMilliseconds, hint = 0;
            var l = new List<Vector3>();
            foreach (var p in people.Crowd!.People)
            {
                hint = 0;
                if (p.Role != Airports.People.CrowdRole.Staff && p.Track.From <= t && p.Track.To > t && p.Track.At(t, ref hint, out var pose)) l.Add(pose.At);
            }
            return l;
        }
        Expect(await Until(() => Here().Count >= 3, 600), $"passengers in the hall over there: {Here().Count}");
        var taken = new List<Vector3>();
        for (int n = 0; n < 2; n++)
        {
            var all = Here();
            (int Seen, float Far, Vector3 From, Vector3 To) best = default;
            foreach (var p in all)
                foreach (float far in new[] { 4f, 6f, 9f })
                    for (int i = 0; i < 16; i++)
                    {
                        var way = new Vector3(MathF.Sin(i * MathF.Tau / 16), 0, MathF.Cos(i * MathF.Tau / 16));
                        var eye = p + way * far;
                        if (!places.Walk.Free(0, new Vector2(eye.X, eye.Z)) || taken.Exists(o => o.DistanceTo(eye) < 8)) continue;
                        eye.Y = p.Y + 1.9f;
                        int seen = all.Count(q => (q - p + way * -far) is var d && (d with { Y = 0 }).Normalized().Dot(-way) > 0.8f
                            && Me!.Space.IntersectRay(PhysicsRayQueryParameters3D.Create(hall.ToGlobal(eye), hall.ToGlobal(q + Vector3.Up * 1.3f), 1)).Count == 0);
                        if (seen > best.Seen || seen == best.Seen && far > best.Far) best = (seen, far, eye, p + Vector3.Up * 1.1f);
                    }
            Expect(best.Seen > 0, $"a place to see {best.Seen} of {all.Count} passengers from");
            if (best.Seen == 0) return;
            taken.Add(best.From);
            await Picture($"{3 + n}_hall", hall, best.From, best.To, 2);
        }
    }

    private float Flat(Vector3 to) => new Vector2(to.X - Me!.GlobalPosition.X, to.Z - Me.GlobalPosition.Z).Length();

    private Vector3 Toward(Vector3 to) => Flat(to) < 0.25f ? Vector3.Zero : ((to - Me!.GlobalPosition) with { Y = 0 }).Normalized();

    private async Task Watch(TerminalBuilding home, TerminalBuilding there)
    {
        await Before(there.Shuttles[0], there, aside: -5);
        Say("watching");
        int inDock = 0, hall = 0, between = 0, badly = 0, bots = 0;
        var seen = new List<string>();
        await Until(() =>
        {
            foreach (var n in GetTree().GetNodesInGroup(FootPlayer.Group))
            {
                if (n is not FootPlayer p || p == Me || p.IsMultiplayerAuthority() || p.GlobalPosition.DistanceTo(Me!.GlobalPosition) > 400) continue;
                var q = there.ToLocal(p.GlobalPosition);
                bool dock = there.Shape.Plan.Outline.Contains(new Vector2(q.X, q.Z));
                if (FootPlayer.NetId(p.Name) is long id && id < 0) { if (dock) bots++; continue; }
                if (dock)
                {
                    inDock++;
                    if (!there.Shuttles[0].Holds(p.GlobalPosition)) hall++;
                    if (!p.IsVisibleInTree() || Math.Abs(q.Y) > 0.6f) badly++;
                }
                else if (_heard.Any(l => l.Contains("SR A riding", StringComparison.Ordinal)) && home.ToLocal(p.GlobalPosition) is var h
                    && home.Shape.Plan.Outline.EdgeDistance(new Vector2(h.X, h.Z)) > 8 && !home.Shape.Plan.Outline.Contains(new Vector2(h.X, h.Z)))
                {
                    between++;
                    if (seen.Count < 6) seen.Add(h.Snapped(0.1f).ToString());
                }
            }
            return _heard.Any(l => l.Contains("SR A back", StringComparison.Ordinal));
        }, 500);
        Expect(inDock > 100 && hall > 50 && badly == 0, $"B saw A in the dock ({inDock} frames, {hall} in its hall, {badly} hidden or off its floor)");
        Expect(between == 0, $"B never saw A between the buildings ({between} frames {string.Join(" ", seen)})");
        if (CmdArgs.Has("--shuttlebot"))
            Expect(bots > 0 || await Until(() => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().Any(p => FootPlayer.NetId(p.Name) is long id && id < 0
                && there.ToLocal(p.GlobalPosition) is var q && there.Shape.Plan.Outline.Contains(new Vector2(q.X, q.Z))), 400), "B saw the server's bot in the dock");
    }
}
