using System.Threading.Tasks;
using Godot;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furcondesk</c> at the real buildings (<c>--furcon --frame flat --chunks X:/UnitSportSwitzerland/terrain_chunks --at 2658804,1176024</c>), offline, or with
/// <c>--connect</c> to a dedicated server on the same tiles (<c>tools/furcondeskcheck.sh</c>), #2342: what a visitor does by hand and what they read.
/// <list type="number">
/// <item>at the hotel and at the hostel: E opens the main door, they walk in, walk to the lobby's con desk, read the prompt, press E, are told they are registered and find the
/// badge in their pack; a second press, and the other building's desk, say they are registered already and give no second badge; offline three bots stand at the desk meanwhile;</item>
/// <item><c>/tp</c> to a bot by its name in lower case without accents: one outside is stood beside on the ground; one inside is met in its building, on its floor, the player's
/// indoor state and the built interior that building's; and a name nobody has is an error.</item>
/// </list>
/// </summary>
public partial class FurconDeskProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furcondesk");

    private readonly Func<FootPlayer?> _me;
    private readonly List<string> _toasts = new();

    public FurconDeskProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furcondesk", "", "furcon/desk_") => _me = me;
    public FurconDeskProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    private static bool Online => Permissions.Online;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        await Finish(0);
    }

    private List<FootPlayer> Bots() => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().Where(p => p.Bot && p.BotName.Length > 0).ToList();

    private async Task Press(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static string Prompt(FootPlayer me) => InteriorManager.Instance?.Interacting(me, out _)?.Text ?? "(none)";

    private int Badges() => Enumerable.Range(0, Inventory.Size).Where(i => !_items.Inventory[i].IsEmpty && _items.Inventory[i].Id == ItemId.ConBadge).Sum(i => _items.Inventory[i].Count);

    private async Task Run()
    {
        await Until(() => GetViewport().GetCamera3D() != null && Chat != null, 120);
        if (!CmdArgs.Has("--connect") && Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } p && p.IsOnFloor() && FurconService.Instance is { State.On: true, Running: not null }, 300)) { Fail("no player on the ground at a running convention"); return; }
        var svc = FurconService.Instance!;
        var prev = svc.Toast;
        svc.Toast = t => { _toasts.Add(t); GD.Print($"{Log} toast: {t}"); prev?.Invoke(t); };
        Chat!.LineReceived += (line, kind) => { _heard.Add(line); GD.Print($"{Log} chat {kind}: {line}"); };
        Expect(Badges() == 0 && !svc.MyBadge, "a new visitor has no badge");

        bool first = true;
        foreach (var type in new[] { BuildingType.ConHotel, BuildingType.ConHostel })
        {
            await Desk(svc, type, first);
            first = false;
        }
        await ToBots();
    }

    /// <summary>In by the main door, to the desk, and E there.</summary>
    private async Task Desk(FurconService svc, BuildingType type, bool first)
    {
        var im = InteriorManager.Instance!;
        var me = Me!;
        string? door = null;
        await Until(() => (door = im.BotDoorsNear(me, 400f).Select(d => d.Door).FirstOrDefault(d => im.BotDoorType(d) == type && DoorKey.TryParse(d, out var k) && k.Slot == 0)) != null, 120);
        if (door == null) { Expect(false, $"{type}: no main door"); return; }
        var crowd = new BotDoorCrowd(me, door, Bots, Seconds);
        if (!await Until(() => crowd.PutBefore(1.4f), 120)) { Expect(false, $"{type}: its door is not in the world"); return; }
        await Seconds(1);
        // E at the door until it stands open (a bot may have opened it, and E would shut it)
        for (int i = 0; i < 12 && im.BuiltLink(door) is not { Open: true }; i++)
        {
            if (!im.IsOpen(door)) await Press(PlayerInput.InteractMount);
            await Until(() => im.BuiltLink(door) is { Open: true }, 10);
        }
        Expect(await Until(() => im.BuiltLink(door) is { Passable: true }, 30), $"{type}: E opens the main door {door}");
        string? why = await crowd.Walk(true, 1.5f, 40);
        if (why != null) { crowd.PutBefore(3f); await Until(() => im.BuiltLink(door) is { Passable: true }, 30); why = await crowd.Walk(true, 1.5f, 40); }
        Expect(why == null, $"{type}: the player walks in ({why ?? "inside"})");
        if (why != null || im.Current is not { } l) return;

        var desk = l.Furniture.FirstOrDefault(p => p.Type == FurnitureType.ConDesk
            && InteriorNav.RoomAt(l.Floors[p.Floor], new Vector2(p.X, p.Z)) is >= 0 and var r && l.Floors[p.Floor].Rooms[r].Type == RoomType.Lobby);
        if (desk == null) { Expect(false, $"{type}: no con desk in the lobby"); return; }
        // the guests' side: the piece's own +Z
        var front = new Vector3(desk.X, l.FloorY(desk.Floor), desk.Z) + new Basis(Vector3.Up, desk.Turns * Mathf.Pi / 2) * new Vector3(0, 0, desk.D / 2 + 0.6f);
        why = await WalkTo(l, front);
        Expect(why == null, $"{type}: and up to the con desk ({why ?? "there"})");

        if (!Online)
        {
            // three guests at the desk, shoulder to shoulder with the player
            await Until(() => Bots().Count(b => b.InteriorKey == me.InteriorKey && !b.Sitting) >= 3, first ? 240 : 60);
            var here = me.GlobalPosition;
            int at = 0;
            foreach (var b in Bots().Where(b => b.InteriorKey == me.InteriorKey && !b.Sitting).Take(3))
            {
                b.PlaceAt(here + InteriorManager.PlacementFor(l, me.Origin!).Basis * (new Basis(Vector3.Up, desk.Turns * Mathf.Pi / 2) * new Vector3(new[] { -0.7f, 0.7f, 0f }[at], 0.02f, at == 2 ? 0.7f : 0f)), 0);
                at++;
            }
            await Seconds(0.3);
            int near = Bots().Count(b => b.GlobalPosition.DistanceTo(me.GlobalPosition) < 1.5f);
            GD.Print($"{Log} {type}: {near} bots stand at the desk with the player");
            if (first) Expect(near > 0, $"{type}: bots stand at the desk too ({near})");
        }

        var face = InteriorManager.PlacementFor(l, me.Origin!) * new Vector3(desk.X, 0, desk.Z) - me.GlobalPosition;
        me.LookYaw = Mathf.Atan2(-face.X, -face.Z);
        await Seconds(0.2);
        string prompt = Prompt(me);
        Expect(first ? prompt.Contains("Register at the con desk") : prompt.Contains("you are registered"), $"{type}: the prompt says so ({prompt})");
        int had = Badges(), told = _toasts.Count;
        await Press(PlayerInput.InteractMount);
        bool answered = await Until(() => _toasts.Count > told, 60);
        string toast = answered ? _toasts[told] : "(nothing)";
        if (first)
        {
            Expect(toast.StartsWith("Welcome to") && toast.Contains("You are registered"), $"{type}: E registers and says it worked ({toast})");
            Expect(await Until(() => Badges() == had + 1, 10), $"{type}: the badge is in the pack ({Badges()})");
            Expect(await Until(() => svc.MyBadge && Prompt(me).Contains("you are registered"), 10), $"{type}: the prompt now says registered ({Prompt(me)})");
            told = _toasts.Count;
            had = Badges();
            await Press(PlayerInput.InteractMount);
            answered = await Until(() => _toasts.Count > told, 60);
            toast = answered ? _toasts[told] : "(nothing)";
        }
        Expect(toast.StartsWith("You are registered already"), $"{type}: asked again, it says so ({toast})");
        await Seconds(1);
        Expect(Badges() == had, $"{type}: and gives no second badge ({Badges()})");
        if (DisplayServer.GetName() != "headless") GD.Print($"{Log} shot {Shot(type.ToString())}");
    }

    /// <summary>The player walks the bots' walkable surface to a point of the plan. Null once there, else where they were stopped.</summary>
    private async Task<string?> WalkTo(InteriorLayout l, Vector3 goal)
    {
        var me = Me!;
        Transform3D Place() => InteriorManager.PlacementFor(l, me.Origin!);
        var faces = InteriorMeshBuilder.Build(l).Collision;
        var mesh = await Task.Run(() => InteriorManager.Bake(faces));
        var map = NavigationServer3D.MapCreate();
        NavigationServer3D.MapSetCellSize(map, mesh.CellSize);
        NavigationServer3D.MapSetCellHeight(map, mesh.CellHeight);
        NavigationServer3D.MapSetActive(map, true);
        var region = NavigationServer3D.RegionCreate();
        NavigationServer3D.RegionSetMap(region, map);
        NavigationServer3D.RegionSetNavigationMesh(region, mesh);
        await Seconds(0.5);
        try
        {
            foreach (var leg in InteriorManager.WayOn(map, Place().AffineInverse() * me.GlobalPosition, goal))
                for (double t0 = GameClock.Now; ; await Seconds(0.05))
                {
                    var p = Place().AffineInverse() * me.GlobalPosition;
                    var to = leg - p;
                    if (new Vector2(to.X, to.Z).Length() < 0.2f && Math.Abs(to.Y) < 1.2f) break;
                    if (GameClock.Now - t0 > 15) return $"stopped at {p} before {leg}";
                    var wish = (Place().Basis * (to with { Y = 0 })).Normalized();
                    me.LookYaw = Mathf.Atan2(-wish.X, -wish.Z);
                    me.WalkControls = () => (wish, false);
                }
            float off = (Place().AffineInverse() * me.GlobalPosition - goal with { Y = 0 } is var d ? new Vector2(d.X, d.Z) : default).Length();
            return off < 1f ? null : $"ended {off:F1} m from it";
        }
        finally
        {
            me.WalkControls = null;
            me.Velocity = Vector3.Zero;
            NavigationServer3D.FreeRid(region);
            NavigationServer3D.FreeRid(map);
        }
    }

    /// <summary>A bot met in a doorway, its first step in or its last one out: the player must not be over the sill and out again.</summary>
    private async Task InDoorways(InteriorManager im, InteriorLayout l)
    {
        int held = 0, tried = 0;
        foreach (var e in l.AllEntrances())
            foreach (float into in new[] { 0.05f, -0.02f })
            {
                tried++;
                var sill = new Vector3(e.X, l.EntranceY(e) + 0.02f, e.Z) + new Vector3(e.InX, 0, e.InZ).Normalized() * into;
                bool said = await im.EnterBeside(Me!, l, () => sill);
                await Seconds(0.5);
                if (said && Me!.InteriorKey == l.Key && Me.IsOnFloor()) held++;
                else GD.Print($"{Log} doorway {e.Door}, {into} m in: said {said}, player in {Me!.InteriorKey ?? "none"} at {Me.GlobalPosition}, on the floor {Me.IsOnFloor()}");
            }
        Expect(held == tried, $"beside a bot standing in a doorway they stay in the building ({held} of {tried})");
    }

    /// <summary><c>/tp</c> to bots, inside and outside.</summary>
    private async Task ToBots()
    {
        var im = InteriorManager.Instance!;
        // which building a bot is in, as every peer knows it: a remote copy has no indoor state of its own
        string Space(FootPlayer b) => IsInstanceValid(b) && FootPlayer.NetId(b.Name) is { } id ? im.SpaceOf(id) : "";
        if (Online)
        {
            string name = Bots().FirstOrDefault()?.BotName ?? "nobody";
            var here = Me!.GlobalPosition;
            int said = _heard.Count;
            Chat!.Send($"/tp {name}");
            Expect(await Until(() => _heard.Count > said, 10) && Me!.GlobalPosition.DistanceTo(here) < 3, $"a player without the rights is not taken to a bot, as not to a player ({_heard.Last()})");
            if (!await LogIn(CmdArgs.Value("--furcondesk-password") ?? "")) return;
        }
        FootPlayer? Named(string n) => Bots().FirstOrDefault(b => b.BotName == n);
        bool Alone(FootPlayer b) => Bots().Count(o => StadiumLookup.Fold(o.BotName) == StadiumLookup.Fold(b.BotName)) == 1;
        bool Settled(FootPlayer b) => Alone(b) && b.Velocity.Length() < 0.3f;
        for (int round = 0; round < 3; round++)
        {
            // inside: one in another building first (the world's, not the one the player stands in), then any
            FootPlayer? bot = null;
            await Until(() => (bot = Bots().FirstOrDefault(b => Space(b).Length > 0 && Settled(b) && (round > 0 || Space(b) != Me!.InteriorKey))) != null, 300);
            if (bot == null) { Expect(false, $"round {round}: no bot inside to go to"); continue; }
            string name = bot.BotName, typed = StadiumLookup.Fold(name);
            string key = Space(bot);
            int said = _heard.Count;
            // from standing: the drop-in of the teleport before is over, their height the same for a second
            float y = float.NaN;
            double still = GameClock.Now;
            await Until(() =>
            {
                if (float.IsNaN(y) || Math.Abs(Me!.GlobalPosition.Y - y) > 0.02f || !Me.IsOnFloor()) (y, still) = (Me!.GlobalPosition.Y, GameClock.Now);
                return GameClock.Now - still > 1;
            }, 30);
            // until the building stands they stay where they are: standing, the world round them still drawn
            var (from, was, fell, dark) = (Me!.GlobalPosition, Me.InteriorKey, 0f, 0);
            void Watch()
            {
                if (Me is not { } p) return;
                if (p.InteriorKey == was && was != key) { fell = Math.Max(fell, from.Y - p.GlobalPosition.Y); if (was == null && !im.OutsideShown) dark++; }
                else if (p.Indoors && im.CurrentNode is { } n) fell = Math.Max(fell, n.Layout.FloorY(0) - n.ToLocal(p.GlobalPosition).Y);
            }
            GetTree().PhysicsFrame += Watch;
            Chat!.Send($"/tp {typed}");
            bool there = await Until(() => _heard.Skip(said).Any(l => l.StartsWith($"Teleported to {name}")), 90);
            GetTree().PhysicsFrame -= Watch;
            Expect(fell < 1 && dark == 0, $"round {round}: from {was ?? "the street"}, they never fall on the way ({fell:F1} m) and the street stays in sight till they go ({dark} frames without)");
            await Seconds(1.5);
            var me = Me!;
            // a client far from a bot loses its copy and gets a new one: asked by name again
            bot = Named(name);
            string state = $"player in {me.InteriorKey ?? "none"} at {me.GlobalPosition}, {name} in {(bot == null ? "no building here" : $"{Space(bot)} at {bot.GlobalPosition}")}, on the floor {me.IsOnFloor()}";
            Expect(there && me.Indoors && me.InteriorKey == key && im.Current?.Key == key && im.CurrentNode != null, $"round {round}: /tp {typed} goes into the bot's building ({state})");
            Expect(me.IsOnFloor() && im.CurrentNode is { } node && node.ToLocal(me.GlobalPosition) is var p && InteriorNav.RoomAt(node.Layout.Floors[InteriorManager.FloorAt(node.Layout, p.Y)], new Vector2(p.X, p.Z)) >= 0, $"round {round}: on a floor of one of its rooms");
            if (bot == null) Expect(false, $"round {round}: {name} is not there");
            else Expect(Space(bot) != key || bot.GlobalPosition.DistanceTo(me.GlobalPosition) is > 0.4f and < 5, $"round {round}: beside it ({bot.GlobalPosition.DistanceTo(me.GlobalPosition):F1} m)");

            if (round == 2 && im.Current is { } l) await InDoorways(im, l);

            // outside: out of the building the teleport's own way
            bot = null;
            await Until(() => (bot = Bots().FirstOrDefault(b => Space(b).Length == 0 && Settled(b) && b.GlobalPosition.DistanceTo(Me!.GlobalPosition) > 20)) != null, 60);
            if (bot == null) { GD.Print($"{Log} round {round}: no bot outside"); continue; }
            said = _heard.Count;
            string upper = bot.BotName.ToUpperInvariant();
            string outer = bot.BotName;
            Chat!.Send($"/tp {upper}");
            there = await Until(() => Named(outer) is { } target && !Me!.Indoors && Me.IsOnFloor() && Math.Abs(target.GlobalPosition.Y - Me.GlobalPosition.Y) < 8 && new Vector2(target.GlobalPosition.X - Me.GlobalPosition.X, target.GlobalPosition.Z - Me.GlobalPosition.Z).Length() < 25, 60);
            Expect(there, $"round {round}: /tp {upper} goes to the bot outside (player in {Me!.InteriorKey ?? "none"} at {Me.GlobalPosition}, the bot at {Named(outer)?.GlobalPosition})");
        }
        int before = _heard.Count;
        Chat!.Send("/tp nobodyhere");
        Expect(await Until(() => _heard.Skip(before).Any(l => l.StartsWith("No ") && l.Contains("matching 'nobodyhere'")), 10), $"a name nobody has is said to be so ({_heard.Last()})");
    }
}
