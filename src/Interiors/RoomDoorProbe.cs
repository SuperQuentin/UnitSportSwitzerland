using System.Threading.Tasks;
using Godot;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Occasions;
using UnitSport.Occasions.Festivals.Furcon;
using UnitSport.Player;

namespace UnitSport.Interiors;

/// <summary>
/// The doors between rooms and what they hide (#2342, <see cref="RoomSight"/>).
///
/// <para>
/// <c>--roomdoorcheck --roomdoors all --bots 1 --world fixture --chunks fixture:town</c> (offline, quick tier): in the first building of the town with a room
/// behind one door only: the shut door hides the room (its node and the bot in it) and stops a ray, E opens it and the room is drawn before the leaf has moved,
/// it shuts by itself but not on somebody in the doorway, the camera in the room draws it, from the street only what an open way leads to is drawn, and a bot
/// walks from the entrance into the room and back out through the shut door, which closes behind it both times.
/// </para>
/// <para>
/// <c>--roomdoorcheck A|B</c> with <c>--connect</c> (<c>tools/roomdoornetcheck.sh</c>): A holds a door open, B joins late and finds it open; A goes into the
/// room, the server shuts the door, B no longer draws A; B opens it and draws A again.
/// </para>
/// <para>
/// <c>--roomdoorshots [dir]</c> on the real tiles in a window: pictures of the hotel's doors and the frame and GPU time at four spots
/// (<c>--roomdoors off</c>: the same spots as they were).
/// </para>
/// </summary>
public partial class RoomDoorProbe : ChatProbe
{
    private const string Flag = "--roomdoorcheck", ShotsFlag = "--roomdoorshots";

    public static bool Requested => CmdArgs.Has(Flag) || CmdArgs.Has(ShotsFlag);

    private readonly Func<FootPlayer?> _me;
    private readonly Action _onFoot;

    public RoomDoorProbe(ItemController items, Func<FootPlayer?> me, Action onFoot) : base(items, "roomdoor", "RD", "doors/") => (_me, _onFoot) = (me, onFoot);
    public RoomDoorProbe() : this(null!, () => null, () => { }) { }

    protected override FootPlayer? Me => _me() ?? base.Me;

    private InteriorManager Im => InteriorManager.Instance!;

    /// <summary>The door under test: its plan, its number, and the room behind it.</summary>
    private InteriorLayout _l = null!;
    private int _door;
    private InnerDoorPlan D => _l.InnerDoors[_door];
    private int _room;
    private Vector3 _at, _into;

    public override async void _Ready()
    {
        try
        {
            if (CmdArgs.Has(ShotsFlag)) { await Until(() => GetViewport().GetCamera3D() != null, 60); _onFoot(); await Shots(); await Finish(0); }
            else if (RoleArg(Flag) is "A" or "B") { _role = RoleArg(Flag)!; await Net(); }
            else { await Until(() => GetViewport().GetCamera3D() != null, 60); _onFoot(); await Offline(); await Finish(0); }
        }
        catch (Exception e) { Fail($"threw: {e.Message}\n{e.StackTrace}"); }
    }

    // ---- finding a room, getting in ---------------------------------------------------------------------

    /// <summary>A room of the ground floor with one way in, a door with a leaf that is not locked, and no window onto another room; the largest. False: none.</summary>
    private bool PickDoor(InteriorLayout l)
    {
        float best = 6f;
        bool found = false;
        for (int i = 0; i < l.InnerDoors.Count; i++)
        {
            var d = l.InnerDoors[i];
            if (d.Floor != l.Below || d.Locked) continue;
            var floor = l.Floors[d.Floor];
            var (at, outward) = InteriorManager.InnerDoorway(l, d);
            int inside = InteriorNav.RoomAt(floor, new Vector2(at.X - outward.X * 0.5f, at.Z - outward.Z * 0.5f));
            int outside = InteriorNav.RoomAt(floor, new Vector2(at.X + outward.X * 0.5f, at.Z + outward.Z * 0.5f));
            if (inside < 0 || outside < 0) continue;
            var r = floor.Rooms[inside];
            if (r.Openings.Count(o => o.Other >= 0 || o.Kind == OpeningKind.Entry) != 1 || r.Area < best) continue;
            if (floor.Holes.Any(h => h.Overlaps(new RectPlan(r.X0, r.Z0, r.X1, r.Z1))) || floor.AllFlights().Any(f => f.Area().Overlaps(new RectPlan(r.X0, r.Z0, r.X1, r.Z1)))) continue;
            (best, _l, _door, _room, _at, _into) = (r.Area, l, i, inside, at, -outward);
            found = true;
        }
        return found;
    }

    private async Task<DoorIndex.Entry?> FindBuilding(string? key = null)
    {
        if (!await Until(() => DoorIndex.All().Any(), 90)) return null;
        await Seconds(2);
        var from = Me!.GlobalPosition;
        foreach (var c in DoorIndex.All().Where(d => d.Key.Slot == 0 && (key == null || d.Key.ToString() == key)).OrderBy(d => d.World.DistanceTo(from)).Take(60).ToList())
        {
            InteriorLayout? l = null;
            try { l = await Im.GetOrCreate(c.Key.ToString()); } catch (Exception e) { GD.Print($"{Log} {c.Key}: {e.Message}"); }
            if (l == null || !PickDoor(l)) continue;
            GD.Print(FormattableString.Invariant($"{Log} {c.Key} ({l.Type}): {l.InnerDoors.Count} room doors; door {_door} into {l.Floors[D.Floor].Rooms[_room].Type}, {D.Width:F1} m wide"));
            return c;
        }
        return null;
    }

    private InteriorNode Node => Im.BuiltNode(_l.Key)!;
    private Vector3 World(Vector3 plan) => Node.GlobalTransform * plan;

    /// <summary>The player at a point of the plan, looking along <paramref name="look"/> (the plan's).</summary>
    private async Task Stand(Vector3 plan, Vector3 look)
    {
        var way = Node.GlobalTransform.Basis * look;
        Me!.EnterInterior(_l.Key, World(plan + Vector3.Up * 0.05f), Mathf.Atan2(-way.X, -way.Z));
        Me.Velocity = Vector3.Zero;
        await Seconds(0.6);
    }

    private Task Before() => Stand(_at - _into * 1.0f, _into);
    private bool Drawn => Node.Sight!.Shown(D.Floor, _room) && Node.Sight.ContentOf(D.Floor, _room) is not { Visible: false };
    private bool Open => Im.InnerDoorOpen(_l.Key, _door);

    /// <summary>In by the street door <paramref name="entry"/>: opened, its inside built, then the game puts the player before the room's door.</summary>
    private async Task<bool> GoIn(DoorIndex.Entry entry)
    {
        var me = Me!;
        string door = entry.Key.ToString();
        entry = DoorIndex.Find(entry.Key) ?? entry;
        me.LeaveInterior(entry.World + entry.Outward * 1.2f + Vector3.Up * 0.3f, Mathf.Atan2(entry.Outward.X, entry.Outward.Z));
        me.Velocity = Vector3.Zero;
        await Seconds(1);
        await Until(() => me.IsOnFloor(), 10);
        // this door's own link, not the building: a guest who went in by another door has it built already
        for (int i = 0; i < 6 && (Im.BuiltLink(door) == null || !Im.IsOpen(door)); i++)
        {
            if (!Im.IsOpen(door)) me.TryInteract();
            await Until(() => Im.BuiltLink(door) != null && Im.IsOpen(door), 8);
        }
        if (Im.BuiltLink(door) is not { } link)
        {
            GD.Print($"{Log} {door} did not open: open {Im.IsOpen(door)}, the player at {me.GlobalPosition}, the door at {entry.World}, on the floor {me.IsOnFloor()}, looked at {Im.Interacting(me, out _)}");
            return false;
        }
        await Seconds(1);
        if (await WalkInThrough(me, link.Outside, () => me.Indoors && Im.Current?.Key == _l.Key)) return true;
        var to = me.GlobalPosition - link.Outside.Origin;
        GD.Print(FormattableString.Invariant($"{Log} walked at {door} and not in: open {Im.IsOpen(door)}, swing {link.Swing:F2}, {to.Dot(link.Outside.Basis.Z):F2} m before the door, {to.Dot(link.Outside.Basis.X):F2} m aside, {to.Y:F2} m up, indoors {me.Indoors}, in {Im.Current?.Key ?? "none"}, wanted {_l.Key}, sitting {me.Sitting}, prompt {Im.Interacting(me, out _)?.Text}"));
        return false;
    }

    // ---- offline ----------------------------------------------------------------------------------------

    /// <summary>A bot that goes into the room under test, stays till told, and comes out again.</summary>
    private sealed class Errand(BotVisit visit) : IBotBrain
    {
        public BotVisit Visit => visit;
        public double Think(Bot bot, double now) { visit.Think(bot, now, bot.Body.GetWorld3D().DirectSpaceState); return 0.1; }
        public string Status => visit.State;
    }

    private async Task Offline()
    {
        if (!await Until(() => Me is { } m && m.IsOnFloor() && BotDirector.Instance?.All.Any() == true, 120)) { Fail("no player and bot on the ground"); return; }
        var me = Me!;
        var bot = BotDirector.Instance!.All.First();
        bot.Brain = new Idle();
        if (await FindBuilding() is not { } entry) { Fail("no building with a room behind one door"); return; }
        if (!await GoIn(entry)) { Fail("the player never got in"); return; }

        await Before();
        var sight = Node.Sight;
        if (sight == null) { Fail("a building with room doors has no sight"); return; }
        Expect(await Until(() => !Open && !Drawn, 6), $"shut, the door hides the room ({sight.Count().Shown} of {sight.Count().Of} rooms drawn from before it)");
        Expect(sight.ContentOf(D.Floor, _room) is { Visible: false } content && content.GetChildCount() > 0, "what stands in the room hangs under one hidden node");
        Expect(sight.Shown(D.Floor, InteriorNav.RoomAt(_l.Floors[D.Floor], new Vector2((_at - _into).X, (_at - _into).Z))), "the room the player stands in is drawn");
        Expect(RayStopped(), "a look through the shut door is stopped by its leaf (nothing behind it to interact with)");

        // E: drawn before the leaf has uncovered anything
        Expect(me.TryInteract(), "E at the door does something");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Expect(Open && Drawn && Node.InnerSwing(_door) < 0.3f, FormattableString.Invariant($"the door told open, the room is drawn before the leaf has swung ({Node.InnerSwing(_door):F2})"));
        Expect(await Until(() => Node.InnerSwing(_door) >= 1f, 3), "the leaf swings open");
        Expect(!RayStopped(), "and a look goes through");
        // nobody in the doorway: it shuts by itself, and hides the room again once it is shut
        await Stand(_at - _into * 1.8f, _into);
        double t0 = GameClock.Now;
        bool early = false;
        Expect(await Until(() => { early |= !Drawn && Node.InnerSwing(_door) > 0f; return !Open && Node.InnerSwing(_door) <= 0f; }, 15), $"left alone it shuts by itself (after {GameClock.Now - t0:F1} s)");
        Expect(!early, "the room stays drawn until the leaf is shut");
        Expect(await Until(() => !Drawn, 1), "then it is hidden");

        // somebody in the doorway holds it
        await Before();
        me.TryInteract();
        await Seconds(0.8);
        await Stand(_at - _into * 0.05f, _into);
        await Seconds(6);
        Expect(Open, "it does not shut on somebody in the doorway");
        me.TryInteract();
        await Seconds(0.4);
        Expect(Open, "nor when they ask for it");

        // in the room, the door shut behind: the room is drawn, the corridor is not
        await Stand(_at + _into * 1.9f, _into);
        Expect(await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 20), "it shuts behind the player");
        Expect(Drawn, "from inside the room is drawn");
        Expect(!sight.Shown(D.Floor, InteriorNav.RoomAt(_l.Floors[D.Floor], new Vector2((_at - _into).X, (_at - _into).Z))), "and what is out of the door is not");

        // ---- the bot, from the street into the room and out again through the shut door
        await Stand(_at - _into * 1.8f, _into);
        await Until(() => !Open && !Drawn, 20);
        int opened = 0, through = 0, frames = 0;
        bool wasOpen = Open;
        float lastDepth = float.NaN;
        void Watch()
        {
            if (Open && !wasOpen) opened++;
            wasOpen = Open;
            if (!bot.Body.Indoors || bot.Body.InteriorKey != _l.Key) { lastDepth = float.NaN; return; }
            var p = Node.ToLocal(bot.Body.GlobalPosition) - _at;
            float depth = p.Dot(_into) - 0.08f;
            if (Math.Abs(p.Cross(Vector3.Up).Dot(_into)) < D.Width / 2 + 0.3f && Math.Abs(p.Y) < 1.5f && !float.IsNaN(lastDepth) && depth > 0 != lastDepth > 0)
            {
                through++;
                if (Node.InnerSwing(_door) < 0.5f) { frames++; GD.Print(FormattableString.Invariant($"{Log} the bot goes through a leaf swung {Node.InnerSwing(_door):F2}")); }
            }
            lastDepth = depth;
        }
        GetTree().PhysicsFrame += Watch;
        var r = _l.Floors[D.Floor].Rooms[_room];
        var visit = new BotVisit(new Random(5), new HashSet<string>(), (m, b) => Pick(m, b, entry.Key.ToString()))
        {
            Goal = _ => (D.Floor, (r.X0 + r.X1) / 2, (r.Z0 + r.Z1) / 2),
        };
        bot.Brain = new Errand(visit);
        bool arrived = await Until(() => visit.Arrived || visit.Finished, 240) && visit.Arrived;
        var where = Node.ToLocal(bot.Body.GlobalPosition);
        Expect(arrived && InteriorNav.RoomAt(_l.Floors[D.Floor], new Vector2(where.X, where.Z)) == _room, $"the bot walks from the street into the room ({visit.State})");
        Expect(opened >= 1 && through >= 1, $"it opened the door itself (opened {opened} times, went through {through} times)");
        Expect(await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 25), "the door shuts behind it");
        Expect(await Until(() => !bot.Body.Visible, 2), "the bot behind the shut door is not drawn");
        await Before();
        me.TryInteract();
        Expect(await Until(() => bot.Body.Visible, 1), "opened, it is drawn again");
        await Stand(_at - _into * 1.8f, _into);
        await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 25);
        int before = opened;
        visit.Leave(BotDirector.Clock);
        Expect(await Until(() => visit.Finished && !bot.Body.Indoors, 240), $"the bot comes out again, to the street ({visit.State})");
        Expect(opened > before, "through the shut door, which it opened");
        Expect(await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 25), "and which shut again behind it");
        Expect(frames == 0, $"it never went through a leaf that was not open ({frames} times)");
        GetTree().PhysicsFrame -= Watch;

        // ---- from the street, by the open street door
        string street = entry.Key.ToString();
        me.LeaveInterior(entry.World + entry.Outward * 2f + Vector3.Up * 0.3f, Mathf.Atan2(entry.Outward.X, entry.Outward.Z));
        me.Velocity = Vector3.Zero;
        await Seconds(1);
        Im.OpenDoorForCamera(street);
        var e = _l.EntranceFor(street);
        int hall = InteriorNav.RoomAt(_l.Floors[_l.EntranceFloor(e)], new Vector2(e.X + e.InX * 0.3f, e.Z + e.InZ * 0.3f));
        Expect(await Until(() => Im.BuiltNode(_l.Key)?.Sight is { } s && s.Shown(_l.EntranceFloor(e), hall), 20), "from the street the room behind the open street door is drawn");
        Expect(Im.BuiltNode(_l.Key)?.Sight is { } sg && !sg.Shown(D.Floor, _room), "and not the one behind its own shut door");
    }

    private sealed class Idle : IBotBrain
    {
        public double Think(Bot bot, double now) { bot.Intent = BotIntent.Stand; return 0.5; }
    }

    private static (string, Vector3, Vector3)? Pick(InteriorManager m, FootPlayer body, string door)
    {
        foreach (var d in m.BotDoorsNear(body, 400f))
            if (d.Door == door) return (d.Door, d.At, d.Outward);
        return null;
    }

    /// <summary>Whether a ray at chest height through the doorway meets something in it.</summary>
    private bool RayStopped()
    {
        var q = PhysicsRayQueryParameters3D.Create(World(_at - _into * 0.9f + Vector3.Up * 1.3f), World(_at + _into * 0.9f + Vector3.Up * 1.3f), 1u, [Me!.GetRid()]);
        return Me!.GetWorld3D().DirectSpaceState.IntersectRay(q).Count > 0;
    }

    // ---- two clients ------------------------------------------------------------------------------------

    private async Task Net()
    {
        string other = _role == "A" ? "B" : "A";
        if (!await Joined(150, () => InteriorManager.Instance != null)) return;
        var me = Me!;
        if (_role == "A")
        {
            if (await FindBuilding() is not { } entry) { Fail("no building with a room behind one door"); return; }
            if (!await GoIn(entry)) { Fail("A never got in"); return; }
            await Before();
            Expect(await Until(() => !Open && !Drawn, 6), "shut, the room is hidden for A");
            Expect(me.TryInteract() && await Until(() => Open && Drawn, 5), "E opens it at the server and the room is drawn");
            await Seconds(0.8);
            await Stand(_at - _into * 0.05f, _into);   // in the doorway: it stays open
            GD.Print($"{Log} HOLDING {entry.Key}");   // the script starts B now
            bool got = false;
            for (int i = 0; i < 120 && !got; i++) { Say($"at {entry.Key}"); got = await Heard("B", "sees it open", 3); }
            if (!got) { Fail("B never saw the door open"); return; }
            await Stand(_at + _into * 2.2f, -_into);
            Expect(await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 20), "the server shuts it behind A");
            Expect(Drawn, "A in the room draws it");
            Say("inside");
            if (!await Heard("B", "opened it", 90)) { Fail("B never opened it"); return; }
            Expect(await Until(() => Open, 5), "A sees it opened by B");
        }
        else
        {
            if (await HeardStarting("A", "at ", 200) is not { } at) { Fail("A never said where"); return; }
            string key = at[3..].Trim();
            if (await FindBuilding(key) is not { } entry) { Fail($"no building {key}"); return; }
            Expect(await Until(() => Open, 5), "late to join, B knows the door is open before it goes in");
            if (!await GoIn(entry)) { Fail("B never got in"); return; }
            await Stand(_at - _into * 1.8f, _into);
            FootPlayer? A() => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => !p.IsMultiplayerAuthority() && !p.Bot && !p.Npc);
            Expect(await Until(() => Open && Node.InnerSwing(_door) >= 1f && Drawn, 5), "B sees it stand open and the room behind it");
            Expect(await Until(() => A() is { Visible: true }, 10), "B sees A in the doorway");
            for (int i = 0; i < 3; i++) Say("sees it open");
            if (!await Heard("A", "inside", 60)) { Fail("A never went in"); return; }
            Expect(await Until(() => !Open && Node.InnerSwing(_door) <= 0f && !Drawn, 20), "the door shuts for B too and hides the room");
            Expect(await Until(() => A() is { Visible: false }, 3), "A behind it is not drawn");
            Expect(A() is { } a && FootPlayer.NetId(a.Name) is { } id && Im.SpaceOf(id) == _l.Key, "A is still in the building as far as the game goes");
            await Before();
            Expect(me.TryInteract() && await Until(() => Open && A() is { Visible: true } && Drawn, 5), "B opens it with E and sees A again");
            Say("opened it");
        }
        await Finish(6);
    }

    // ---- the real hotel: pictures and frame times ---------------------------------------------------------

    /// <summary>What a spot costs, by the median frame: a hitch of the machine's does not count.</summary>
    private sealed class Sample
    {
        public readonly List<double> Frame = [], Gpu = [], Calls = [], Triangles = [];
        private static double Mid(List<double> of) => of.Count == 0 ? 0 : of.Order().ElementAt(of.Count / 2);
        public override string ToString() => FormattableString.Invariant($"frame {Mid(Frame):F1} ms, gpu {Mid(Gpu):F1} ms, {Mid(Calls):F0} draws, {Mid(Triangles) / 1000:F0} k triangles ({Frame.Count} frames)");
    }

    private async Task Shots()
    {
        string dir = CmdArgs.Value(ShotsFlag) is { Length: > 0 } d && !d.StartsWith('-') ? d : "test_output/doors";
        DirAccess.MakeDirRecursiveAbsolute(dir);
        if (!await Until(() => Me is { } m && m.IsOnFloor() && FurconService.Instance is { Running: not null } && FurconSite.Instance is { Built: true }, 300)) { Fail("no convention on the real site"); return; }
        var svc = FurconService.Instance!;
        var me = Me!;
        OccasionManager.Instance!.OverrideDate(new DateOnly(2027, 10, 28));
        await Until(() => svc.Running?.Day == 2, 20);
        svc.Hour = () => 22.0;
        svc.Tick();
        string? door = null;
        if (!await Until(() => (door = Im.BotDoorsNear(me, 400f).Select(x => x.Door).FirstOrDefault(x => Im.BotDoorType(x) == BuildingType.ConHotel && DoorKey.TryParse(x, out var k) && k.Slot == 0)) != null, 60)) { Fail("no hotel door"); return; }
        _l = await Im.GetOrCreate(door!) ?? throw new Exception("no plan");
        DoorKey.TryParse(door!, out var dk);
        if (DoorIndex.Find(dk) is not { } entry) { Fail("no hotel entrance"); return; }
        bool inside = false;
        for (int i = 0; i < 4 && !inside; i++) inside = await GoIn(entry);   // guests crowd that door, and shut it
        if (!inside) { Fail("the player never got into the hotel"); return; }
        if (CmdArgs.Has("--roomdoor-getin")) { GD.Print($"{Log} in"); return; }
        double gather = CmdArgs.Double("--roomdoor-gather") ?? 120;
        var vp = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);
        bool doors = InteriorGenerator.HasRoomDoors(_l);
        string tag = doors ? "" : "before_";

        (int F, int R, RoomPlan Room) Biggest(RoomType t) => _l.Floors.SelectMany((fl, f) => fl.Rooms.Select((r, i) => (f, i, r))).Where(x => x.r.Type == t).OrderByDescending(x => x.r.Area).First();
        // the doorway of a room onto a corridor or hall, in the plan: where, and the way into the room
        (Vector3 At, Vector3 Into) Way(RoomType t)
        {
            var (f, _, r) = Biggest(t);
            var o = r.Openings.Where(x => x.Kind == OpeningKind.Door && x.Other >= 0).OrderByDescending(x => _l.Floors[f].Rooms[x.Other].Type is RoomType.Corridor).ThenByDescending(x => x.Width).First();
            var (at, outward, _) = r.WallFrame(o);
            return (new Vector3(at.X, _l.FloorY(f), at.Y), new Vector3(-outward.X, 0, -outward.Y));
        }
        // stands in the corridor before a room's doorway, a little aside when the corridor is narrow
        var (bf, _, hall) = Biggest(RoomType.Ballroom);
        int Crowd() => svc.BotIds.Select(id => BotDirector.Instance?.Get(id)?.Body).OfType<FootPlayer>().Count(b => b.InteriorKey == _l.Key
            && Node.ToLocal(b.GlobalPosition) is var p && hall.Holds(p.X, p.Z) && InteriorManager.FloorAt(_l, p.Y) == bf);
        async Task Measure(string what, Vector3 at, Vector3 look)
        {
            await Stand(at, look);
            await Seconds(6);
            // every room drawn, then only what is seen, turn about in the same spot and run: the machine's other work weighs on both alike
            var with = new Sample();
            var all = new Sample();
            for (int round = 0; round < (doors ? 4 : 1); round++)
            {
                if (doors)
                {
                    RoomSight.ShowAll = true;
                    await Take(all);
                    RoomSight.ShowAll = false;
                }
                await Take(with);
            }
            var bots = svc.BotIds.Select(id => BotDirector.Instance?.Get(id)?.Body).OfType<FootPlayer>().ToList();
            if (doors) GD.Print($"{Log} MEASURE {what}, every room drawn: {all}");
            GD.Print($"{Log} MEASURE {what}{(doors ? ", only what is seen" : ", no doors")}: {with}; {bots.Count} bots, {bots.Count(b => b.InteriorKey == _l.Key)} in the hotel, {bots.Count(b => b.Visible && b.InteriorKey == _l.Key)} of them drawn, {Crowd()} in the ballroom, rooms {Node.Sight?.Count().Shown ?? -1}");
            GD.Print($"{Log} drawn: {Node.Sight?.Kinds()}");
            await Picture($"{tag}{what}");
        }
        async Task Take(Sample to)
        {
            await Seconds(0.7);
            ulong t0 = Time.GetTicksUsec(), last = t0;
            while (last - t0 < 5_000_000)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ulong now = Time.GetTicksUsec();
                to.Frame.Add((now - last) / 1000.0);
                last = now;
                to.Gpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp));
                to.Calls.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame));
                to.Triangles.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame));
            }
        }
        async Task Picture(string name)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
            GD.Print($"{Log} picture {dir}/{name}.png");
        }

        var ball = Way(RoomType.Ballroom);
        var bar = Way(RoomType.ConBar);
        await Stand(ball.At - ball.Into * 1.2f, ball.Into);
        // the party on: a crowd in the ballroom, or the time is up
        await Until(() => Crowd() >= 12, gather);
        GD.Print($"{Log} {svc.BotIds.Count} bots, {Crowd()} in the ballroom");
        // along the corridor before the ballroom, from its longer end, looking down it
        var c = _l.Floors[bf].Rooms[InteriorNav.RoomAt(_l.Floors[bf], new Vector2((ball.At - ball.Into).X, (ball.At - ball.Into).Z))];
        bool lengthwise = c.Width > c.Depth;
        var a0 = new Vector3(lengthwise ? c.X0 + 1 : (c.X0 + c.X1) / 2, ball.At.Y, lengthwise ? (c.Z0 + c.Z1) / 2 : c.Z0 + 1);
        var a1 = new Vector3(lengthwise ? c.X1 - 1 : (c.X0 + c.X1) / 2, ball.At.Y, lengthwise ? (c.Z0 + c.Z1) / 2 : c.Z1 - 1);
        if (a0.DistanceTo(ball.At) < a1.DistanceTo(ball.At)) (a0, a1) = (a1, a0);
        await Measure("corridor", a0.MoveToward(ball.At - ball.Into, a0.DistanceTo(ball.At) - 6f), (a1 - a0).Normalized());
        await Measure("corridor_bar", bar.At - bar.Into * 1.2f, bar.Into);
        await Measure("ballroom", ball.At + ball.Into * 1.6f, ball.Into);
        await Measure("bar", bar.At + bar.Into * 1.6f, bar.Into);
        if (!doors) return;
        foreach (var (name, way) in new[] { ("ballroom", ball), ("bar", bar) })
        {
            await Stand(way.At - way.Into * 2.0f, way.Into);
            _door = Enumerable.Range(0, _l.InnerDoors.Count).First(i => InteriorManager.InnerDoorway(_l, _l.InnerDoors[i]).At.DistanceTo(way.At) < 0.1f);
            await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 30);
            await Picture($"{name}_door_shut");
            await Stand(way.At - way.Into * 1.2f, way.Into);
            await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 30);   // a guest may be going through
            Im.TryInnerDoor(me, Node.ToLocal(me.GlobalPosition));
            await Until(() => Node.InnerSwing(_door) >= 0.5f, 3);
            await Picture($"{name}_door_half");
            await Until(() => Node.InnerSwing(_door) >= 1f, 3);
            await Picture($"{name}_door_open");
            await Stand(way.At + way.Into * 3.5f, -way.Into);
            await Until(() => !Open && Node.InnerSwing(_door) <= 0f, 30);
            await Picture($"{name}_door_from_inside");
        }
    }
}
