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
/// </summary>
public partial class ShuttleProbe : ChatProbe
{
    public static string? Role => RoleArg("--shuttleride");

    public ShuttleProbe(ItemController items) : base(items, "shuttleride", "SR") { }
    public ShuttleProbe() : this(null!) { }

    private const string DockId = "dock";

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

    private AirportTerminals Here => AirportTerminals.Instance!;

    public override async void _Ready()
    {
        _role = Role ?? "SOLO";
        if (_role == "SOLO" ? !await OnFoot() : !await Joined(150)) { if (_role == "SOLO") Expect(false, "a player on the ground"); await Finish(0); return; }
        bool known = await Until(() => AirportTerminals.Known.Count > 1, 60);
        Expect(known, "the airport has two buildings");
        if (!known) { await Finish(0); return; }
        var dock = AirportTerminals.Known.First(p => p.Terminal.Id == DockId);
        var main = AirportTerminals.Known.First(p => p.Terminal.Id != DockId);
        var kerb = main.Input.Kerb ?? new Vector2(0, main.Outline.Min.Y - 12);
        Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(main.Frame.ToEcef(kerb.X, 3, kerb.Y))), Vector3.Zero);
        TerminalBuilding? there = null, home = null;
        bool stand = await Until(() => Here.Standing.TryGetValue(main.Key, out home) && Here.Standing.TryGetValue(dock.Key, out there), 180);
        Expect(stand && home!.Shuttles.Count == 1 && there!.Shuttles.Count == 1, $"both stand with a cabin each: {home?.Shuttles.Count}, {there?.Shuttles.Count}");
        if (!stand || home!.Shuttles.Count == 0 || there!.Shuttles.Count == 0) { await Finish(0); return; }
        if (_role == "B") await Watch(home, there);
        else
        {
            if (_role == "A") await Heard("B", "watching", 240);
            await Before(home.Shuttles[0], home);
            await Seconds(2);
            Say("riding");
            if (await Ride(home, there)) { Say("in the dock"); await Seconds(3); await Ride(there, home); }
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
        Me!.DebugLaunch(cabin.ToGlobal(new Vector3(aside, 0.3f, 5)), Vector3.Zero);
        await Until(() => building.Ready(building.ToLocal(Me!.GlobalPosition), 12) && Me.IsOnFloor(), 40);
    }

    private async Task<bool> Ride(TerminalBuilding from, TerminalBuilding to)
    {
        var (cabin, far) = (from.Shuttles[0], to.Shuttles[0]);
        string way = $"{from.Name} to {to.Name}";
        Vector3 goal = cabin.ToGlobal(new Vector3(0.8f, 0, -0.5f));
        Me!.WalkControls = () => (cabin.OpenFor(4) || cabin.Holds(Me.GlobalPosition) ? Toward(goal) : Vector3.Zero, false);
        bool inside = await Until(() => cabin.Holds(Me.GlobalPosition) && Flat(goal) < 0.6f, 100);
        Expect(inside, string.Create(CultureInfo.InvariantCulture, $"{way}: walked into the cabin, at {cabin.ToLocal(Me.GlobalPosition).Snapped(0.1f)}"));
        if (!inside) { Me.WalkControls = null; return false; }
        await Until(() => cabin.Ride > 0.05f, 70);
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
