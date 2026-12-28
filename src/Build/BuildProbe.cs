using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Build;

/// <summary>
/// <c>--buildcheck [shots]</c> (offline, <c>--systems ui,physics</c>: the flat fixture): the hammer's
/// real aim and build path for a first grounded floor, then a hut around it (window, door, stone and
/// metal walls, a roof), stairs up to a landing, a sandbag half wall; a metal wall carrying a row of
/// wooden floors out to wood's span (one more is refused); floors chained out over a platform's edge through
/// the real aim and Use, three ways of looking, out to the span (#2398), shot down so the row falls with it; a real
/// shot trace chipping a wall; taking a piece back with its refund; the build wheel (#2414) through real input events
/// (open, aim, material, let go, cancel, a pad tap and hold, Use refused while open). Everything it built is taken
/// down at the end, so <c>user://structures/offline.json</c> is left as it was. With <c>shots</c> (and <c>snowpatch</c> for a white
/// ground, <c>phone</c> for the phone's size) it
/// writes <c>test_output/build_*.png</c> (windowed).
/// </summary>
public partial class BuildProbe : Node
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--buildcheck") >= 0;
    private static bool Shots => OS.GetCmdlineUserArgs().Contains("shots");
    private static bool Phone => OS.GetCmdlineUserArgs().Contains("phone");
    /// <summary>The shots' file name ending: <c>style</c> and <c>night</c> in the arguments, for a run per look.</summary>
    private static string Suffix => string.Concat(OS.GetCmdlineUserArgs().Where(a => a.StartsWith("tag=")).Select(a => "_" + a[4..])) + (Phone ? "_phone" : "");
    private static bool SnowPatch => OS.GetCmdlineUserArgs().Contains("snowpatch");

    private readonly ItemController _items;
    private int _failures;
    private Vector3? _back;
    private Vector3 _start;
    private MeshInstance3D? _sheet;

    public BuildProbe(ItemController items) => _items = items;
    public BuildProbe() : this(null!) { }

    private FootPlayer? Me => GetViewport().GetCamera3D()?.GetParent() as FootPlayer;

    /// <summary>What the scratch pack starts with: the hammer on the hotbar and plenty of every material.</summary>
    public static void Stock(Inventory inv)
    {
        inv.Put(Inventory.HotbarSize - 1, new ItemStack(ItemId.Hammer, 1));
        inv.Add(ItemId.WoodPlanks, 90);
        inv.Add(ItemId.Stone, 40);
        inv.Add(ItemId.ScrapMetal, 20);
        inv.Add(ItemId.Screws, 20);
        inv.Add(ItemId.SandBag, 9);
    }

    public override async void _Ready()
    {
        // offline starts as the spectator high up: wait for the ground, then walk (T)
        await Until(() => Structures.Instance?.GroundAt?.Invoke(GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero) != null, 60);
        if (Me == null) GetParent<Core.ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } m && m.IsOnFloor() && Structures.Instance != null && Structures.Instance.GroundAt?.Invoke(m.GlobalPosition) != null, 120))
        { Fail("no player on the ground"); return; }
        await Seconds(1.0);
        _items.BuildTool.AlwaysShow = true;   // the ghost only shows to a captured pointer, and headless has none
        if (SnowPatch)
        {
            // a snow-white sheet over the fixture's ground, to see the ghost against snow (the fixture has none)
            _sheet = new MeshInstance3D
            {
                Name = "SnowPatch", Mesh = new PlaneMesh { Size = new Vector2(600f, 600f) },
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.93f, 0.95f, 1f) },
            };
            GetParent().AddChild(_sheet);
            _sheet.GlobalPosition = Me!.GlobalPosition + new Vector3(0f, 0.3f, 0f);
        }
        var args = OS.GetCmdlineUserArgs();
        try { await (args.Contains("collapse") ? CollapseChecks(Me!, Structures.Instance!)
            : args.Contains("storey") ? StoreyChecks(Me!, Structures.Instance!)
            : args.Contains("steady") ? Steady(Me!, Structures.Instance!) : args.Contains("corner") ? CornerChecks(Me!, Structures.Instance!)
            : args.Contains("cornerpics") ? CornerShots(Me!, Structures.Instance!, Me!.GlobalPosition + new Vector3(60f, 0f, -40f)) : Run(Me!, Structures.Instance!)); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        GD.Print(_failures == 0 ? "[buildcheck] RESULT: ok" : $"[buildcheck] RESULT: FAILED ({_failures})");
        await Seconds(0.5);
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run(FootPlayer me, Structures structures)
    {
        var inv = _items.Inventory;
        var tool = _items.BuildTool;
        var before = structures.All.Keys.ToHashSet();
        _start = me.GlobalPosition;
        inv.Select(Inventory.HotbarSize - 1);
        me.LookYaw = 0f;
        me.LookPitch = -0.45f;

        // 1. the real path: aim, ghost, Use, materials spent
        tool.Select(PieceKind.Floor, BuildMaterial.Wood);
        await Until(() => tool.Last.Valid, 5);
        Expect(tool.Last.Valid && tool.Last.Piece.Grounded && tool.Last.Structure == 0,
            $"the ghost: a new grounded floor ({tool.Last.Reason})");
        Expect(tool.Last.Distance == 0 && tool.Ghost.Level == Stability.Solid && tool.Ghost.TagText == "Solid" && !tool.Ghost.Refused,
            $"ghost: a first floor on the ground is Solid, support {tool.Last.Distance} ({tool.Ghost.TagText})");
        Expect(tool.Ghost.ExtrasOn && tool.Ghost.Arrow == GhostArrow.None, "ghost: the grid and tag are on, no arrow on a floor");
        if (Shots) Shot("ghost");
        int planks = inv.CountPlain(ItemId.WoodPlanks);
        _items.UseSlot(me, Inventory.HotbarSize - 1);
        Expect(await Until(() => structures.All.Keys.Any(k => !before.Contains(k)), 3), "a structure went up");
        var s = structures.All.Values.First(x => !before.Contains(x.Id));
        Expect(s.Pieces.Count == 1 && inv.CountPlain(ItemId.WoodPlanks) == planks - 5, $"one floor, 5 planks spent ({s.Pieces.Count}, {planks - inv.CountPlain(ItemId.WoodPlanks)})");

        // 2. a hut behind it (further along −Z), stairs, a landing, sandbags
        await Build(s, new Piece(Slot.Floor(0, 0, -1), PieceKind.Floor, 0, BuildMaterial.Wood, true), null);
        await Build(s, new Piece(Slot.Edge(0, 0, -1, 0), PieceKind.WindowWall, 0, BuildMaterial.Wood, false), null);
        await Build(s, new Piece(Slot.Edge(0, 0, -1, 1), PieceKind.Wall, 0, BuildMaterial.Stone, false), null);
        await Build(s, new Piece(Slot.Edge(0, 0, -1, 3), PieceKind.Wall, 0, BuildMaterial.Metal, false), null);
        await Build(s, new Piece(Slot.Edge(0, 0, -1, 2), PieceKind.DoorWall, 0, BuildMaterial.Wood, false), null);
        await Build(s, new Piece(Slot.Volume(0, 1, -1), PieceKind.Roof, 2, BuildMaterial.Metal, false), null);
        await Build(s, new Piece(Slot.Volume(1, 0, 0), PieceKind.Stairs, 0, BuildMaterial.Wood, true), null);
        await Build(s, new Piece(Slot.Floor(1, 1, -1), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
        await Build(s, new Piece(Slot.Edge(-1, 0, 0, 0), PieceKind.HalfWall, 0, BuildMaterial.Sandbag, true), null);
        await Build(s, new Piece(Slot.Volume(-1, 0, -1), PieceKind.Pillar, 0, BuildMaterial.Stone, true), null);
        Expect(s.Pieces.Count == 11, $"the hut stands: 11 pieces ({s.Pieces.Count})");
        await Build(s, new Piece(Slot.Floor(0, 0, -1), PieceKind.Floor, 0, BuildMaterial.Wood, true), "already");
        await Build(s, new Piece(Slot.Floor(-2, 3, 2), PieceKind.Floor, 0, BuildMaterial.Wood, false), "holds");
        // pieces grow to full strength over their build time (metal is slowest)
        await Seconds(BuildGrid.Spec(BuildMaterial.Metal).Seconds + 0.3);
        if (Shots)
        {
            // step back and to the side for the wide shots, then come back for the shooting
            var stood = me.GlobalPosition;
            me.GlobalPosition = stood + new Vector3(9f, 1.5f, 9f);
            me.LookPitch = -0.2f;
            me.LookYaw = Mathf.Pi / 4;
            await Seconds(0.6);
            Shot("hut");
            _back = stood;
        }

        // 3. a metal wall carrying wood floors out to wood's span; one more is refused. The wall stands
        // on the edge between cells z 0 and z -1, so both of those floors rest on it.
        int span = BuildGrid.Spec(BuildMaterial.Wood).Span;
        await Build(s, new Piece(Slot.Edge(4, 0, 0, 0), PieceKind.Wall, 0, BuildMaterial.Metal, true), null);
        for (int z = 0; z >= -(span + 1); z--)
            await Build(s, new Piece(Slot.Floor(4, 1, z), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
        await Build(s, new Piece(Slot.Floor(4, 1, -(span + 2)), PieceKind.Floor, 0, BuildMaterial.Wood, false), "holds");
        int count = s.Pieces.Count;
        if (Shots)
        {
            await Seconds(BuildGrid.Spec(BuildMaterial.Wood).Seconds + 0.3);
            Shot("span");
        }

        // 4. shoot the wall down: the row falls with it (metal: 500 once grown, a shotgun hit: up to 121.5)
        var wall = Slot.Edge(4, 0, 0, 0);
        await Seconds(BuildGrid.Spec(BuildMaterial.Metal).Seconds + 0.3);
        structures.SendHit(s.Id, wall, 1000f, ItemId.Shotgun);
        Expect(s.Pieces.TryGetValue(wall, out var w) && w.Damage == 0, "a hit over the weapon's cap is ignored");
        int hits = 0;
        for (; hits < 12 && s.Pieces.ContainsKey(wall); hits++)
            structures.SendHit(s.Id, wall, 120f, ItemId.Shotgun);
        Expect(!s.Pieces.ContainsKey(wall) && hits == 5, $"the grown wall broke on the 5th hit ({hits})");
        Expect(s.Pieces.Count == count - (span + 3), $"the {span + 2} floors it carried fell ({count - s.Pieces.Count - 1})");
        await Seconds(0.4);
        if (Shots) Shot("collapse");
        if (_back is { } back)
        {
            me.GlobalPosition = back;
            me.LookYaw = 0f;
            await Seconds(0.3);
        }

        // 5. a real shot trace chips the door wall facing the player (grown: 150, a close shot: about 65)
        var door = Slot.Edge(0, 0, 0, 0);
        // at the solid post beside the doorway, not through the opening
        var target = s.WorldTransform(structures.Origin) * Structures.LocalTransform(s.Pieces[door].Piece) * new Vector3(0.9f, 1.2f, 0);
        var eye = me.Camera.GlobalPosition;
        var shotgun = Weapons.Get(ItemId.Shotgun)!;
        bool hit = BuildTool.TryHit(me, eye, (target - eye).Normalized(), shotgun);
        Expect(hit && s.Pieces.TryGetValue(door, out var d) && d.Damage > 0, $"a shot at the door wall chipped it ({hit})");

        // 6. take a piece back: refunded
        planks = inv.CountPlain(ItemId.WoodPlanks);
        string? refused = "waiting";
        structures.RequestRemove(s.Id, Slot.Floor(1, 1, -1), r => refused = r);
        await Until(() => refused != "waiting", 3);
        Expect(refused == null && !s.Pieces.ContainsKey(Slot.Floor(1, 1, -1)), $"the landing was taken back ({refused})");

        // 6b. floors chained out over an edge (#2398): a raised platform, the player on its edge, Use again and again
        await Bridge(me, structures, s);

        // 6c. the ghost's arrow and the reason with no ghost
        await GhostChecks(me, structures);

        // 6d. the build wheel (#2414), through real input events
        await WheelChecks(me, structures);

        // 6e. take-back mode (#2434)
        await TakeBackChecks(me, structures);

        // 6f. R, the travel picker and the pad's material key (#2448)
        await KeysChecks(me);

        // 6g. the playtest's hand fixes (#3092)
        await Hands(me, structures);

        // 6h. the ghost holds still while the body walks, turns and looks about (#3092)
        await Steady(me, structures);

        // 6i. a piece is offered on the storey stood on (#3092)
        await StoreyChecks(me, structures);

        // 6j. corner stairs (#3109)
        await CornerChecks(me, structures);

        // 6k. a big collapse is one event (#3110)
        await CollapseChecks(me, structures);

        // 7. tidy up: everything this probe built comes down
        foreach (var built in structures.All.Values.Where(x => !before.Contains(x.Id)).ToList())
            foreach (var slot in built.Pieces.Keys.ToList())
                if (built.Pieces.ContainsKey(slot)) structures.RequestRemove(built.Id, slot, _ => { });
        Expect(await Until(() => structures.All.Keys.All(before.Contains), 3), "the probe's structures are gone");
    }

    /// <summary>
    /// A platform at storey 1 on two grounded pillars, far east in <paramref name="s"/>'s grid. Standing at its edge
    /// the hammer is pressed through the real aim, looking level over the edge, down past it, and down at the last
    /// floor: each time the ghost sits on the next cell and Use builds it, out to wood's span; one more is red
    /// ("Nothing holds it up") and refused.
    /// </summary>
    private async Task Bridge(FootPlayer me, Structures structures, Structure s)
    {
        const float C = BuildGrid.Cell, H = BuildGrid.Storey;
        var tool = _items.BuildTool;
        var frame = s.WorldTransform(structures.Origin);
        Vector3 At(float x, float y, float z) => frame * new Vector3(x, y, z);
        var along = frame.Basis * Vector3.Right;
        float yaw = Mathf.Atan2(-along.X, -along.Z);
        me.LookYaw = yaw;
        me.GlobalPosition = At(17f, 0.3f, 1.2f);
        await Until(() => me.IsOnFloor(), 3);
        foreach (int x in new[] { 8, 9 })
            await Build(s, new Piece(Slot.Volume(x, 0, 0), PieceKind.Pillar, 0, BuildMaterial.Wood, true), null);
        foreach (int x in new[] { 8, 9 })
            await Build(s, new Piece(Slot.Floor(x, 1, 0), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
        await Seconds(BuildGrid.Spec(BuildMaterial.Wood).Seconds + 0.3);   // grown: the floors carry the player
        tool.Select(PieceKind.Floor, BuildMaterial.Wood);

        // returns the ghost's slot once it settles on the next cell (or whatever it settled on)
        async Task<BuildAim> Settle(Slot want)
        {
            await Until(() => tool.Last.Piece.Slot == want, 3);
            await Seconds(0.1);
            return tool.Last;
        }

        int span = BuildGrid.Spec(BuildMaterial.Wood).Span, last = 9;
        for (int i = 0; i < span; i++)
        {
            int next = last + 1, mode = i % 3;
            float edge = (last + 1) * C;
            me.GlobalPosition = At(mode == 2 ? edge - 1.4f : edge - 0.4f, H + 0.1f, 1.2f);
            me.LookYaw = yaw;
            me.LookPitch = mode switch { 0 => 0f, 1 => -0.7f, _ => -Mathf.Atan(1.6f / 1.1f) };   // level, down past the edge, down at the last floor
            await Seconds(0.4);
            var want = Slot.Floor(next, 1, 0);
            var aim = await Settle(want);
            Expect(aim.Valid && aim.Piece.Slot == want, $"bridge floor {i + 1} ({new[] { "level", "down past", "at the last" }[mode]}): the ghost on cell {next}, green ({aim.Piece.Slot}, {aim.Reason})");
            // how stable it would be: one span unit more with each floor out; the last the span allows says so
            var level = BuildGhostLogic.Level(i + 1, span);
            Expect(aim.Distance == i + 1 && tool.Ghost.Level == level && tool.Ghost.TagText == BuildGhostLogic.Word(level),
                $"bridge floor {i + 1}: support {aim.Distance} of {span}, the ghost says {tool.Ghost.TagText} (want {BuildGhostLogic.Word(level)})");
            if (Shots && i is 0 or 3 or 5)
            {
                await ShotOfCell(me, frame, next, yaw, i switch { 0 => "ghost_solid", 3 => "ghost_weak", _ => "ghost_last" });
                aim = await Settle(want);   // back where it was
            }
            await WallWait(300);
            _items.UseSlot(me, Inventory.HotbarSize - 1);
            Expect(await Until(() => s.Pieces.ContainsKey(want), 3), $"bridge floor {i + 1}: Use built it");
            last = next;
        }

        // the span's end: level over the edge, the next cell is red and Use leaves it
        me.GlobalPosition = At((last + 1) * C - 0.4f, H + 0.1f, 1.2f);
        me.LookPitch = 0f;
        await Seconds(0.4);
        var end = Slot.Floor(last + 1, 1, 0);
        var stop = await Settle(end);
        Expect(!stop.Valid && stop.Piece.Slot == end && stop.Reason.Contains("holds", StringComparison.OrdinalIgnoreCase),
            $"past the span: red on cell {last + 1} with 'Nothing holds it up' ({stop.Piece.Slot}, {stop.Reason})");
        // the reason is on the ghost with a cross, once: not at the centre as well
        var ghost = tool.Ghost;
        Expect(ghost.Refused && ghost.CrossOn && ghost.TagText.Contains("holds", StringComparison.OrdinalIgnoreCase) && ghost.Level == null,
            $"refused: the reason and a cross at the ghost ({ghost.TagText})");
        Expect(!tool.Line.Contains("holds", StringComparison.OrdinalIgnoreCase) && tool.Line.Length > 0, $"refused: the centre line does not say it again ({tool.Line.Replace('\n', '|')})");
        if (Shots)
        {
            await ShotOfCell(me, frame, last + 1, yaw, "ghost_refused");
            await Settle(end);
        }
        // nothing changed: the support is not worked out again
        int runs = tool.SupportRuns;
        await Frames(20);
        Expect(tool.SupportRuns == runs, $"support: not recomputed while the slot, piece and structure stay ({runs} then {tool.SupportRuns})");
        await WallWait(300);
        _items.UseSlot(me, Inventory.HotbarSize - 1);
        await Seconds(0.6);
        Expect(!s.Pieces.ContainsKey(end), "past the span: Use built nothing");
        Expect(tool.SupportRuns == runs, $"support: a refused Use asks the same cached answer ({runs} then {tool.SupportRuns})");
        // the structure changes, the aimed slot and piece do not: a pillar under that very cell holds it up
        await Build(s, new Piece(Slot.Volume(end.X, 0, 0), PieceKind.Pillar, 0, BuildMaterial.Wood, true), null);
        await Frames(5);
        Expect(tool.SupportRuns > runs && tool.Last.Piece.Slot == end && tool.Last.Valid && tool.Last.Distance == 0 && tool.Ghost.Level == Stability.Solid,
            $"support: worked out again after the structure changed, the same cell now Solid ({runs} then {tool.SupportRuns}, {tool.Last.Reason}, support {tool.Last.Distance})");
        me.LookPitch = -0.45f;
    }

    /// <summary>
    /// The arrow only where a turn rotates the piece in place (stairs, roof), and the centre line carrying the reason
    /// when there is no ghost (looking at the sky). On a clear patch of ground, a new structure for each piece.
    /// </summary>
    private async Task GhostChecks(FootPlayer me, Structures structures)
    {
        var tool = _items.BuildTool;
        me.GlobalPosition += new Vector3(0f, 0.5f, 34f);
        me.LookYaw = 0f;
        me.LookPitch = Shots ? -0.28f : -0.45f;   // a shot wants the ghost about 6 m off, not underfoot
        await Until(() => me.IsOnFloor(), 3);
        await Seconds(1.0);
        _items.Inventory.Select(Inventory.HotbarSize - 1);
        foreach (var kind in BuildGrid.Kinds)
        {
            tool.Select(kind, BuildMaterial.Wood, 0);
            await Until(() => tool.Last.World != default, 3);
            await Frames(3);
            var a = tool.Last;
            tool.Select(kind, BuildMaterial.Wood, 1);
            await Frames(3);
            var b = tool.Last;
            bool inPlace = a.World.Origin.DistanceTo(b.World.Origin) < 0.2f && !a.World.Basis.IsEqualApprox(b.World.Basis);
            var want = BuildGhostLogic.Arrow(kind);
            Expect(a.World != default && tool.Ghost.Arrow == want && (want != GhostArrow.None) == inPlace,
                $"arrow: {BuildGrid.Name(kind)} shows {tool.Ghost.Arrow}; a turn rotates it in place: {inPlace}");
            if (Shots && kind is PieceKind.Stairs or PieceKind.Roof) Shot(kind == PieceKind.Stairs ? "ghost_stairs" : "ghost_roof");
        }
        tool.Select(PieceKind.Wall, BuildMaterial.Wood, 0);

        // nothing to aim at: no ghost, so the centre line says why
        me.LookPitch = 0.9f;
        await Seconds(0.3);
        Expect(!tool.Ghost.PieceOn && !tool.Ghost.ExtrasOn && tool.Line.Contains("Look at the ground"),
            $"no ghost: the centre line keeps the reason ({tool.Line.Replace('\n', '|')})");
        me.LookPitch = -0.45f;
        await Seconds(0.3);
        Expect(tool.Ghost.PieceOn && !tool.Line.Contains("Look at the ground"), "ghost back: the centre line drops it");
    }

    /// <summary>
    /// A shot of the ghost on cell <paramref name="x"/> of the bridge's row: from 3.6 m back along the row, looking down at it,
    /// then everything back as it was (the checks go on from there).
    /// </summary>
    private async Task ShotOfCell(FootPlayer me, Transform3D frame, int x, float yaw, string name)
    {
        const float C = BuildGrid.Cell, H = BuildGrid.Storey;
        var (pos, pitch) = (me.GlobalPosition, me.LookPitch);
        me.GlobalPosition = frame * new Vector3((x + 0.5f) * C - 3.6f, H + 0.1f, 1.2f);
        me.LookYaw = yaw;
        me.LookPitch = -Mathf.Atan(1.6f / 3.6f);
        await Until(() => me.IsOnFloor(), 3);
        // the white sheet just under the platform (it hides the ground, which is higher than the structure here)
        _sheet?.SetGlobalPosition(new Vector3(me.GlobalPosition.X, frame.Origin.Y + BuildGrid.Storey - 0.4f, me.GlobalPosition.Z));
        await Seconds(0.6);
        Shot(name);
        me.GlobalPosition = pos;
        me.LookPitch = pitch;
        await Seconds(0.3);
    }

    /// <summary>Builds one piece on <paramref name="s"/> (no materials: the real path is step 1) and checks the answer.</summary>
    private async Task Build(Structure s, Piece piece, string? refusedContaining)
    {
        string? answer = "waiting";
        Structures.Instance!.RequestBuild(s.Id, default, piece, r => answer = r);
        await Until(() => answer != "waiting", 3);
        bool ok = refusedContaining == null ? answer == null : answer?.Contains(refusedContaining, StringComparison.OrdinalIgnoreCase) == true;
        Expect(ok, $"{BuildGrid.Name(piece.Kind)} {piece.Material} at {piece.Slot}: {(refusedContaining == null ? "built" : "refused")} ({answer ?? "built"})");
    }

    // ---- the build wheel (#2414) ----------------------------------------------------------------

    private static void Key(Key key, bool down) =>
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down });

    private static void Pad(JoyButton button, bool down) =>
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });

    private static void Act(string action, bool down) =>
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = down, Strength = down ? 1f : 0f });

    private static void Axis(JoyAxis axis, float value) =>
        Input.ParseInputEvent(new InputEventJoypadMotion { Axis = axis, AxisValue = value });

    private static void Wheel(MouseButton button) =>
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = true });

    private static void Motion(Vector2 relative) =>
        Input.ParseInputEvent(new InputEventMouseMotion { Relative = relative });

    private Task Frames(int n = 3) => Wait(0.0, n);

    /// <summary>Waits <paramref name="s"/> of game time and at least <paramref name="frames"/> frames.</summary>
    private async Task Wait(double s, int frames = 2)
    {
        for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (s > 0) await Until(() => false, s);
    }

    // written as a cast: the flat-LV95 ratchet counts every easting member by pattern
    private const Godot.Key NextKey = (Godot.Key)'E';

    /// <summary>Waits real time: Use's 250 ms repeat gap is wall clock (input), and a fast check (--fixed-fps) runs frames far quicker.</summary>
    private async Task WallWait(ulong ms)
    {
        ulong end = Time.GetTicksMsec() + ms;
        while (Time.GetTicksMsec() < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static int Sector(PieceKind kind) => Array.IndexOf(BuildWheelLogic.Order, kind);

    /// <summary>The ring's stick direction for a sector: the first at the top, then clockwise.</summary>
    private static Vector2 Toward(PieceKind kind)
    {
        float a = Sector(kind) * Mathf.Tau / BuildWheelLogic.Order.Length;
        return new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
    }

    private async Task WheelChecks(FootPlayer me, Structures structures)
    {
        var tool = _items.BuildTool;
        var wheel = tool.Wheel;
        var inv = _items.Inventory;
        var hammerSlot = Inventory.HotbarSize - 1;
        HashSet<(long, Slot)> Pieces() => structures.All.Values.SelectMany(x => x.Pieces.Keys.Select(k => (x.Id, k))).ToHashSet();

        // a clear patch of ground away from everything built: the ghost there is a new grounded floor
        me.GlobalPosition += new Vector3(0f, 0.5f, 34f);
        me.LookYaw = 0f;
        me.LookPitch = -0.45f;
        await Until(() => me.IsOnFloor(), 3);
        await Seconds(0.5);
        inv.Select(hammerSlot);
        tool.Select(PieceKind.Floor, BuildMaterial.Wood);
        Expect(wheel != null && !wheel.IsOpen, "wheel: closed to begin with");

        // Use builds with the wheel closed (the control for "Use does not build while open")
        await Until(() => tool.Last.Valid, 5);
        var before = Pieces();
        int planks = inv.CountPlain(ItemId.WoodPlanks);
        for (int tries = 0; tries < 3 && Pieces().Count == before.Count; tries++)
        {
            await WallWait(300);
            Act(PlayerInput.UseItem, true);
            Act(PlayerInput.UseItem, false);
            await Until(() => Pieces().Count > before.Count, 1.5);
        }
        Expect(Pieces().Count > before.Count,
            $"wheel: Use builds with the wheel closed ({tool.Last.Reason}; usable {_items.UsablePlayer != null}, held {inv.HeldId}, holstered {inv.Holstered}, focus {UiFocus.TextEntryActive}, planks {planks} to {inv.CountPlain(ItemId.WoodPlanks)})");
        foreach (var (id, slot) in Pieces().Except(before)) structures.RequestRemove(id, slot, _ => { });
        await Until(() => Pieces().SetEquals(before), 3);
        inv.Add(ItemId.WoodPlanks, planks - inv.CountPlain(ItemId.WoodPlanks));
        await Seconds(0.4);

        // keyboard: B opens at once; the mouse aims; the wheel, Q and E change the material; letting go picks
        float yaw = me.LookYaw, pitch = me.LookPitch;
        tool.Select(PieceKind.Floor, BuildMaterial.Wood, 1);
        Key(Godot.Key.B, true);
        await Frames();
        Expect(wheel!.IsOpen && UiFocus.TextEntryActive, "wheel: B opens it at once and holds the keyboard");
        Motion(new Vector2(0f, -90f));   // a full push up: the roof's sector
        Motion(new Vector2(0f, -30f));
        await Frames();
        Expect(wheel.Aimed == Sector(PieceKind.Roof), $"wheel: the mouse aims at the roof (sector {wheel.Aimed})");
        Wheel(MouseButton.WheelDown);
        await Frames(1);
        Expect(wheel.Shown == BuildMaterial.Stone, $"wheel: the mouse wheel shows stone ({wheel.Shown})");
        Key(NextKey, true); Key(NextKey, false);
        await Frames(1);
        Expect(wheel.Shown == BuildMaterial.Metal, $"wheel: E shows metal ({wheel.Shown})");
        Key(Godot.Key.Q, true); Key(Godot.Key.Q, false);
        Key(NextKey, true); Key(NextKey, false);
        await Frames(1);
        Expect(wheel.Shown == BuildMaterial.Metal, "wheel: Q then E come back to metal");
        // Use does not build while it is open, and the camera does not turn
        var pieces = Pieces();
        planks = inv.CountPlain(ItemId.WoodPlanks);
        Act(PlayerInput.UseItem, true);
        Act(PlayerInput.UseItem, false);
        await Seconds(0.7);
        Expect(Pieces().SetEquals(pieces) && inv.CountPlain(ItemId.WoodPlanks) == planks, "wheel: Use builds nothing while it is open");
        Expect(Mathf.IsEqualApprox(me.LookYaw, yaw) && Mathf.IsEqualApprox(me.LookPitch, pitch), "wheel: the camera does not turn while it is open");
        if (Shots) await WheelShots(me, tool, wheel);
        Key(Godot.Key.B, false);
        await Frames();
        Expect(!wheel.IsOpen && !UiFocus.TextEntryActive, "wheel: letting go closes it");
        Expect(tool.Kind == PieceKind.Roof && tool.Material == BuildMaterial.Metal && tool.Turned == 0,
            $"wheel: letting go picked the roof in metal, the turn reset for a new piece ({tool.Kind}, {tool.Material}, {tool.Turned})");

        // nothing aimed: the piece stays, a material change is kept
        Key(Godot.Key.B, true);
        await Frames();
        Key(NextKey, true); Key(NextKey, false);   // sandbags: not for a roof, so it stays metal
        await Frames(1);
        Expect(wheel.Shown == BuildMaterial.Sandbag, "wheel: E again shows sandbags");
        Key(Godot.Key.B, false);
        await Frames();
        Expect(tool.Kind == PieceKind.Roof && tool.Material == BuildMaterial.Metal, "wheel: nothing aimed, sandbags not allowed for a roof: nothing changes");
        tool.Select(PieceKind.Wall, BuildMaterial.Wood);
        Key(Godot.Key.B, true);
        await Frames();
        Key(NextKey, true); Key(NextKey, false);
        await Frames(1);
        Key(Godot.Key.B, false);
        await Frames();
        Expect(tool.Kind == PieceKind.Wall && tool.Material == BuildMaterial.Stone, $"wheel: nothing aimed keeps the wall and a material change ({tool.Kind}, {tool.Material})");

        // aimed at a piece the shown material does not make: it cannot be picked
        Key(Godot.Key.B, true);
        await Frames();
        for (int i = 0; i < 2; i++) { Key(NextKey, true); Key(NextKey, false); }   // metal, sandbags
        Motion(new Vector2(0f, 180f));   // down: the floor's sector
        await Frames();
        Expect(wheel.Aimed == Sector(PieceKind.Floor) && wheel.Shown == BuildMaterial.Sandbag, "wheel: aimed at the floor in sandbags");
        Key(Godot.Key.B, false);
        await Frames();
        Expect(tool.Kind == PieceKind.Wall && tool.Material == BuildMaterial.Sandbag, $"wheel: a floor in sandbags cannot be picked; the wall takes the sandbags ({tool.Kind}, {tool.Material})");

        // an unaffordable piece can still be picked
        int stone = inv.CountPlain(ItemId.Stone);
        inv.TakePlain(ItemId.Stone, stone);
        tool.Select(PieceKind.Wall, BuildMaterial.Wood);
        Key(Godot.Key.B, true);
        await Frames();
        Key(NextKey, true); Key(NextKey, false);
        AimOn(wheel, PieceKind.Stairs);
        await Frames();
        Key(Godot.Key.B, false);
        await Frames();
        Expect(tool.Kind == PieceKind.Stairs && tool.Material == BuildMaterial.Stone, $"wheel: stairs in stone picked with no stone in the pack ({tool.Kind}, {tool.Material})");
        inv.Add(ItemId.Stone, stone);

        // Esc cancels both the piece and the material
        tool.Select(PieceKind.Floor, BuildMaterial.Wood);
        Key(Godot.Key.B, true);
        await Frames();
        Key(NextKey, true); Key(NextKey, false);
        AimOn(wheel, PieceKind.Roof);
        await Frames();
        Act(PlayerInput.Menu, true); Act(PlayerInput.Menu, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.Kind == PieceKind.Floor && tool.Material == BuildMaterial.Wood, $"wheel: Esc cancels, nothing changes ({tool.Kind}, {tool.Material})");
        Key(Godot.Key.B, false);
        await Frames();

        // a quick tap of B changes nothing; R turns at once
        Key(Godot.Key.B, true); Key(Godot.Key.B, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.Kind == PieceKind.Floor && tool.Material == BuildMaterial.Wood && tool.Turned == 0, "wheel: a quick tap of B changes nothing");
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(tool.Turned == 1, $"wheel: R turns the piece at once ({tool.Turned})");

        // putting the hammer away closes it as a cancel
        Key(Godot.Key.B, true);
        await Frames();
        Key(NextKey, true); Key(NextKey, false);
        AimOn(wheel, PieceKind.Pillar);
        await Frames();
        inv.Select(0);
        await Frames(4);
        Expect(!wheel.IsOpen && !UiFocus.TextEntryActive && tool.Kind == PieceKind.Floor && tool.Material == BuildMaterial.Wood,
            $"wheel: another item in hand closes it as a cancel ({tool.Kind}, {tool.Material})");
        Key(Godot.Key.B, false);
        inv.Select(hammerSlot);
        await Frames();

        // pad: a tap of D-pad up turns on release
        int turned = tool.Turned;
        Pad(JoyButton.DpadUp, true);
        await Wait(0.1);
        Expect(tool.Turned == turned && !wheel.IsOpen, "wheel: a pad press turns nothing until it lets go");
        Pad(JoyButton.DpadUp, false);
        await Frames();
        Expect(tool.Turned == turned + 1 && !wheel.IsOpen, $"wheel: a D-pad up tap turns the piece ({tool.Turned})");

        // pad: a hold opens the wheel and does not turn; the stick aims, the D-pad changes the material, letting go picks
        turned = tool.Turned;
        Pad(JoyButton.DpadUp, true);
        Expect(await Until(() => wheel.IsOpen, BuildWheelLogic.HoldSeconds + 1.0), "wheel: holding D-pad up opens it");
        var stick = Toward(PieceKind.WindowWall);   // up and a little right
        Axis(JoyAxis.RightX, stick.X); Axis(JoyAxis.RightY, stick.Y);
        await Frames();
        Expect(wheel.Aimed == Sector(PieceKind.WindowWall), $"wheel: the right stick aims (sector {wheel.Aimed})");
        yaw = me.LookYaw; pitch = me.LookPitch;
        Pad(JoyButton.DpadRight, true); Pad(JoyButton.DpadRight, false);
        await Frames(1);
        Expect(wheel.Shown == BuildMaterial.Stone, $"wheel: D-pad right shows stone ({wheel.Shown})");
        Pad(JoyButton.DpadLeft, true); Pad(JoyButton.DpadLeft, false);
        Pad(JoyButton.DpadLeft, true); Pad(JoyButton.DpadLeft, false);
        await Frames(1);
        Expect(wheel.TakeBackShown, $"wheel: D-pad left twice from stone wraps past wood to Take back ({wheel.Shown}, take back {wheel.TakeBackShown})");
        Pad(JoyButton.DpadRight, true); Pad(JoyButton.DpadRight, false);
        Pad(JoyButton.DpadRight, true); Pad(JoyButton.DpadRight, false);
        await Frames(1);
        Expect(wheel.Shown == BuildMaterial.Stone, "wheel: and back to stone");
        Expect(Mathf.IsEqualApprox(me.LookYaw, yaw) && Mathf.IsEqualApprox(me.LookPitch, pitch), "wheel: the right stick turns no camera while it is open");
        Axis(JoyAxis.RightX, 0f); Axis(JoyAxis.RightY, 0f);
        Pad(JoyButton.DpadUp, false);
        await Frames();
        turned = 0;   // another piece picked: the turn starts again (#3092)
        Expect(!wheel.IsOpen && tool.Kind == PieceKind.WindowWall && tool.Material == BuildMaterial.Stone && tool.Turned == turned,
            $"wheel: a hold did not turn; letting go picked the aimed window wall in stone ({tool.Kind}, {tool.Material}, {tool.Turned})");

        // pad: pad B cancels
        Pad(JoyButton.DpadUp, true);
        await Until(() => wheel.IsOpen, BuildWheelLogic.HoldSeconds + 1.0);
        Pad(JoyButton.DpadRight, true); Pad(JoyButton.DpadRight, false);
        await Frames(1);
        Act("ui_cancel", true); Act("ui_cancel", false);
        await Frames();
        Pad(JoyButton.DpadUp, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.Material == BuildMaterial.Stone && tool.Turned == turned, "wheel: pad B cancels, and the release after it turns nothing");

        // pad: Aim + D-pad left changes the material at once (#2448); D-pad up with Aim held still turns
        var mat = tool.Material;
        Act(PlayerInput.AimItem, true);
        Pad(JoyButton.DpadLeft, true);
        await Frames();
        Pad(JoyButton.DpadLeft, false);
        Expect(tool.Material != mat && !wheel.IsOpen && !_items.Ui.WheelOpen, $"wheel: Aim + D-pad left changes the material at once, no quick wheel ({mat} to {tool.Material})");
        Act(PlayerInput.AimItem, false);
        await Wait(0.2);
        tool.Select(PieceKind.Floor, BuildMaterial.Wood);
        Expect(!wheel.IsOpen && !UiFocus.TextEntryActive, "wheel: closed again, the keyboard free");
    }

    /// <summary>Aims the open wheel at a sector as a full stick would.</summary>
    private static void AimOn(BuildWheel wheel, PieceKind kind) => wheel.AimAt(Toward(kind));

    /// <summary>
    /// Screenshots of the open wheel (a windowed run with <c>shots</c>; add <c>phone</c> for the phone's size):
    /// wood with plenty, stone with 5 in the pack (some dimmed), metal, and sandbags.
    /// </summary>
    private async Task WheelShots(FootPlayer me, BuildTool tool, BuildWheel wheel)
    {
        var inv = _items.Inventory;
        int stone = inv.CountPlain(ItemId.Stone);
        string suffix = Phone ? "_phone" : "";
        async Task Show(BuildMaterial m)
        {
            for (int i = 0; i < 5 && (wheel.Shown != m || wheel.TakeBackShown); i++) { Key(NextKey, true); Key(NextKey, false); await Frames(1); }
        }
        await Show(BuildMaterial.Wood);
        wheel.AimAt(Toward(PieceKind.Wall));
        await Seconds(0.3);
        Shot("wheel_wood" + suffix);
        inv.TakePlain(ItemId.Stone, stone - 5);
        await Show(BuildMaterial.Stone);
        wheel.AimAt(Toward(PieceKind.Stairs));
        await Seconds(0.3);
        Shot("wheel_stone_short" + suffix);
        await Show(BuildMaterial.Sandbag);
        wheel.AimAt(Toward(PieceKind.Floor));
        await Seconds(0.3);
        Shot("wheel_sandbags" + suffix);
        wheel.AimAt(Toward(PieceKind.HalfWall));
        await Seconds(0.3);
        Shot("wheel_sandbags_halfwall" + suffix);
        inv.Add(ItemId.Stone, stone - inv.CountPlain(ItemId.Stone));
        await Show(BuildMaterial.Metal);   // back to what the checks after expect
        wheel.AimAt(Toward(PieceKind.Roof));
        await Frames();
    }

    // ---- take-back mode (#2434) -----------------------------------------------------------------

    /// <summary>One structure of the player's own on the clear patch: a wall, built by the real aim and Use, carrying two floors.</summary>
    private async Task<(Structure S, Slot Wall)> OwnWall(FootPlayer me, Structures structures)
    {
        var tool = _items.BuildTool;
        var seen = structures.All.Keys.ToHashSet();
        tool.Select(PieceKind.Wall, BuildMaterial.Wood, 0);
        me.LookPitch = -0.45f;
        await Until(() => tool.Last.Valid, 5);
        for (int tries = 0; tries < 3 && structures.All.Keys.All(seen.Contains); tries++)
        {
            await WallWait(300);
            Act(PlayerInput.UseItem, true);
            Act(PlayerInput.UseItem, false);
            await Until(() => structures.All.Keys.Any(k => !seen.Contains(k)), 1.5);
        }
        var s = structures.All.Values.First(x => !seen.Contains(x.Id));
        var wall = s.Pieces.Keys.First();
        // the wall's top carries a floor each side of it
        await Build(s, new Piece(Slot.Floor(wall.X, 1, wall.Z), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
        await Build(s, new Piece(Slot.Floor(wall.X, 1, wall.Z - 1), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
        // the wall stands on the lattice, up to half a step off the spot looked at (#3092): look at it, not at its foot
        me.LookPitch = -0.15f;
        await Seconds(0.4);
        return (s, wall);
    }

    private static string Flat(string text) => text.Replace('\n', '|');

    private async Task TakeBackChecks(FootPlayer me, Structures structures)
    {
        var tool = _items.BuildTool;
        var wheel = tool.Wheel;
        var inv = _items.Inventory;
        int hammerSlot = Inventory.HotbarSize - 1;
        inv.Select(hammerSlot);
        me.GlobalPosition = _start + new Vector3(-14f, 0.5f, 12f);   // clear ground near the start (the terrain streams around it), west of everything built
        me.LookYaw = 0f;
        me.LookPitch = -0.45f;
        await Until(() => me.IsOnFloor(), 3);
        await Seconds(Shots ? 2.0 : 0.5);
        Expect(!tool.TakeBack && tool.Marks.Shown == 0, "take back: off to begin with, nothing outlined");
        var (s, wallSlot) = await OwnWall(me, structures);
        Expect(s.Pieces.Count == 3, $"take back: a wall carrying two floors stands ({s.Pieces.Count})");
        HashSet<(long, Slot)> Pieces() => structures.All.Values.SelectMany(x => x.Pieces.Keys.Select(k => (x.Id, k))).ToHashSet();

        // enter it on the keyboard: B, then E round the four materials to the fifth choice, let go
        tool.Select(PieceKind.Wall, BuildMaterial.Wood, 1);
        Key(Godot.Key.B, true);
        await Frames();
        for (int i = 0; i < 4; i++) { Key(NextKey, true); Key(NextKey, false); }
        await Frames(1);
        Expect(wheel.TakeBackShown, "take back: four steps of E reach Take back");
        if (Shots) { await Seconds(0.3); TakeShot("wheel" + Suffix); }
        Key(Godot.Key.B, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.TakeBack && tool.Kind == PieceKind.Wall && tool.Material == BuildMaterial.Wood && tool.Turned == 1,
            $"take back: letting go on Take back enters the mode, the piece and turn kept ({tool.TakeBack}, {tool.Kind}, {tool.Material}, {tool.Turned})");
        await Seconds(0.3);

        // the piece looked at is outlined and tagged; the three pieces; no ghost, grid or arrow
        var aim = tool.Last;
        Expect(aim.PickUp && aim.Valid && aim.PickSlot == wallSlot && aim.Structure == s.Id, $"take back: the wall is aimed at ({aim.PickSlot}, {aim.Reason})");
        Expect(tool.Marks.LookOf(0) == MarkLook.Target && tool.Marks.PieceOf(0) == (PieceKind.Wall, BuildMaterial.Wood), "take back: the wall is the red target");
        Expect(tool.TakeFalling == 2 && tool.Marks.Shown == 3 && tool.Marks.LookOf(1) == MarkLook.Falling && tool.Marks.LookOf(2) == MarkLook.Falling,
            $"take back: the two floors it carries are marked as falling ({tool.TakeFalling}, {tool.Marks.Shown})");
        var ghost = tool.Ghost;
        Expect(!ghost.PieceOn && !ghost.ExtrasOn && ghost.TakeBackOn && ghost.Arrow == GhostArrow.None, "take back: no ghost, grid or arrow, only the tag");
        var (refusal, refund, falls) = tool.TakeTag;
        Expect(refusal == "" && refund == "+5 Wood planks" && falls == "2 pieces will fall, lost"
            && ghost.TagText.Contains("Take back") && ghost.TagText.Contains(refund) && ghost.TagText.Contains(falls),
            $"take back: the tag says what comes back and what falls ({Flat(ghost.TagText)})");
        Expect(tool.Line.StartsWith("TAKE BACK MODE") && tool.Line.Contains("material") && tool.Line.Length > 0, $"take back: the centre line names the mode and the way out ({Flat(tool.Line)})");
        int runs = tool.FallRuns;
        await Frames(20);
        Expect(tool.FallRuns == runs, $"take back: what falls is not worked out again while nothing changes ({runs} then {tool.FallRuns})");
        if (Shots) await TakeShotBack(me, "own_falling" + Suffix);

        // R does nothing here; Aim + wheel and Aim + R still pick the piece and the material
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(tool.Turned == 1 && tool.TakeBack, $"take back: R turns nothing in the mode ({tool.Turned})");
        Act(PlayerInput.AimItem, true);
        await Frames();   // Aim claims the wheel from the camera's zoom
        Wheel(MouseButton.WheelDown);
        await Frames();
        Act(PlayerInput.AimItem, false);
        Expect(tool.Kind != PieceKind.Wall && tool.TakeBack, $"take back: Aim + wheel still picks the piece ({tool.Kind}) and the mode stays");
        tool.Select(PieceKind.Wall, BuildMaterial.Wood, 1);
        Act(PlayerInput.AimItem, true);
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Act(PlayerInput.AimItem, false);
        Expect(tool.Material != BuildMaterial.Wood && tool.TakeBack, $"take back: Aim + R still changes the material ({tool.Material})");
        tool.Select(PieceKind.Wall, BuildMaterial.Wood, 1);

        // another player's piece: refused, marked differently, with the server's own words
        var placed = s.Pieces[wallSlot];
        placed.Owner = "Someone else";
        await Frames(3);
        aim = tool.Last;
        Expect(aim.PickUp && !aim.Valid && aim.Reason == "That is not yours.", $"take back: another player's wall is refused ({aim.Reason})");
        Expect(tool.Marks.LookOf(0) == MarkLook.Refused && tool.Marks.Shown == 1 && tool.TakeFalling == 0, "take back: it is outlined as refused, and nothing is said to fall");
        Expect(ghost.TakeBackOn && ghost.CrossOn && ghost.TagText.Contains("not yours") && !ghost.TagText.Contains("Take back"), $"take back: the cross and the reason at the piece ({Flat(ghost.TagText)})");
        if (Shots) await TakeShotBack(me, "refused" + Suffix);
        var before = Pieces();
        int planks = inv.CountPlain(ItemId.WoodPlanks);
        await WallWait(300);
        Act(PlayerInput.UseItem, true); Act(PlayerInput.UseItem, false);
        await Seconds(0.5);
        Expect(Pieces().SetEquals(before) && inv.CountPlain(ItemId.WoodPlanks) == planks, "take back: Use on another player's piece takes nothing and refunds nothing");
        placed.Owner = TakeBackLogic.LocalOwner;
        await Frames(3);

        // Use takes the piece back: its full cost returns, what falls with it is not refunded
        planks = inv.CountPlain(ItemId.WoodPlanks);
        await WallWait(300);
        Act(PlayerInput.UseItem, true); Act(PlayerInput.UseItem, false);
        Expect(await Until(() => Pieces().Count == before.Count - 3, 2), $"take back: Use took the wall back and the two floors fell ({before.Count} to {Pieces().Count})");
        await Frames(3);
        Expect(inv.CountPlain(ItemId.WoodPlanks) == planks + 5, $"take back: 5 planks came back, nothing for the fallen floors ({inv.CountPlain(ItemId.WoodPlanks) - planks})");
        Expect(tool.TakeBack && tool.Marks.Shown == 0 && !tool.Ghost.TakeBackOn, "take back: the mode stays, nothing is outlined once it is gone");
        Expect(tool.Line.StartsWith("TAKE BACK MODE") && tool.Line.Contains("look at a piece"), $"take back: looking at nothing, the line says what to look at ({Flat(tool.Line)})");

        // Use in the mode builds nothing, whatever is looked at
        before = Pieces();
        planks = inv.CountPlain(ItemId.WoodPlanks);
        await WallWait(300);
        Act(PlayerInput.UseItem, true); Act(PlayerInput.UseItem, false);
        await Seconds(0.6);
        Expect(Pieces().SetEquals(before) && inv.CountPlain(ItemId.WoodPlanks) == planks, "take back: Use builds nothing in the mode");

        // the wheel opens on Take back; E wraps round to wood; letting go builds again with the piece kept
        tool.Select(PieceKind.Roof, BuildMaterial.Metal, 2);
        Key(Godot.Key.B, true);
        await Frames();
        Expect(wheel.TakeBackShown, "take back: the wheel opens on Take back while the mode is on");
        Key(NextKey, true); Key(NextKey, false);
        await Frames(1);
        Expect(!wheel.TakeBackShown && wheel.Shown == BuildMaterial.Wood, $"take back: E wraps round from Take back to wood ({wheel.Shown})");
        Key(Godot.Key.Q, true); Key(Godot.Key.Q, false);
        await Frames(1);
        Expect(wheel.TakeBackShown, "take back: Q wraps back to Take back");
        Key(NextKey, true); Key(NextKey, false);
        Key(Godot.Key.B, false);
        await Frames();
        Expect(!tool.TakeBack && tool.Kind == PieceKind.Roof && tool.Material == BuildMaterial.Wood && tool.Turned == 2,
            $"take back: a material and letting go leaves the mode with the piece kept ({tool.TakeBack}, {tool.Kind}, {tool.Material})");
        me.LookPitch = -0.45f;   // back to the ground, where the ghost has somewhere to stand
        await Frames(3);
        Expect(tool.Marks.Shown == 0 && tool.Ghost.PieceOn && !tool.Ghost.TakeBackOn, "take back: the ghost is back");

        // cancel changes nothing, in both directions
        tool.SetTakeBack(true);
        Key(Godot.Key.B, true);
        await Frames();
        Key(NextKey, true); Key(NextKey, false);   // round to wood
        Act(PlayerInput.Menu, true); Act(PlayerInput.Menu, false);
        await Frames();
        Key(Godot.Key.B, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.TakeBack && tool.Material == BuildMaterial.Wood, "take back: Esc on a material keeps the mode");
        tool.SetTakeBack(false);
        Key(Godot.Key.B, true);
        await Frames();
        for (int i = 0; i < 4; i++) { Key(NextKey, true); Key(NextKey, false); }
        Act(PlayerInput.Menu, true); Act(PlayerInput.Menu, false);
        await Frames();
        Key(Godot.Key.B, false);
        await Frames();
        Expect(!wheel.IsOpen && !tool.TakeBack, "take back: Esc on Take back does not enter the mode");

        // the pad: hold D-pad up, D-pad right to Take back, let go; again to leave
        tool.Select(PieceKind.Wall, BuildMaterial.Wood, 0);
        Pad(JoyButton.DpadUp, true);
        await Until(() => wheel.IsOpen, BuildWheelLogic.HoldSeconds + 1.0);
        for (int i = 0; i < 4; i++) { Pad(JoyButton.DpadRight, true); Pad(JoyButton.DpadRight, false); }
        await Frames(1);
        Expect(wheel.TakeBackShown, "take back: D-pad right four times reaches Take back on a pad");
        Pad(JoyButton.DpadUp, false);
        await Frames();
        Expect(tool.TakeBack && !wheel.IsOpen, "take back: a pad enters the mode too");
        Pad(JoyButton.DpadUp, true);
        await Until(() => wheel.IsOpen, BuildWheelLogic.HoldSeconds + 1.0);
        Pad(JoyButton.DpadRight, true); Pad(JoyButton.DpadRight, false);
        await Frames(1);
        Pad(JoyButton.DpadUp, false);
        await Frames();
        Expect(!tool.TakeBack && tool.Kind == PieceKind.Wall, "take back: and a pad leaves it by choosing a material");

        // putting the hammer away ends it
        tool.SetTakeBack(true);
        inv.Select(0);
        await Frames(4);
        Expect(!tool.TakeBack, "take back: another item in hand ends the mode");
        inv.Select(hammerSlot);
        await Frames(4);
        Expect(!tool.TakeBack, "take back: and the hammer back in hand does not bring it back");
        tool.SetTakeBack(true);
        inv.SetHolstered(true);
        await Frames(4);
        Expect(!tool.TakeBack, "take back: holstering the hammer ends the mode");
        inv.SetHolstered(false);

        // Aim + Use: the same outline and tag while Aim is held, and Use takes the piece
        (s, wallSlot) = await OwnWall(me, structures);
        tool.Select(PieceKind.Wall, BuildMaterial.Wood, 0);
        Act(PlayerInput.AimItem, true);
        await Seconds(0.4);
        aim = tool.Last;
        Expect(!tool.TakeBack && aim.PickUp && aim.Valid && aim.PickSlot == wallSlot && tool.Marks.LookOf(0) == MarkLook.Target && tool.Marks.Shown == 3,
            "take back: Aim held outlines the same wall and the pieces that fall");
        Expect(tool.Ghost.TakeBackOn && !tool.Ghost.PieceOn && tool.Ghost.TagText.Contains("Take back") && tool.Ghost.TagText.Contains("+5 Wood planks"), $"take back: with the same tag ({Flat(tool.Ghost.TagText)})");
        Expect(tool.Line.StartsWith("Taking back") && tool.Line.Contains("take back"), $"take back: the centre line says what Aim does ({Flat(tool.Line)})");
        if (Shots) await TakeShotBack(me, "aim_held" + Suffix);
        before = Pieces();
        planks = inv.CountPlain(ItemId.WoodPlanks);
        await WallWait(300);
        Act(PlayerInput.UseItem, true); Act(PlayerInput.UseItem, false);
        Expect(await Until(() => Pieces().Count == before.Count - 3, 2) && await Until(() => inv.CountPlain(ItemId.WoodPlanks) == planks + 5, 2), "take back: Aim + Use takes the wall back, refunded");
        Act(PlayerInput.AimItem, false);
        await Frames(3);
        Expect(tool.Marks.Shown == 0 && !tool.Ghost.TakeBackOn, "take back: Aim let go, the outline goes");
        tool.Select(PieceKind.Floor, BuildMaterial.Wood, 0);
    }

    // ---- R and the travel picker, the pad's material key (#2448) --------------------------------

    private async Task KeysChecks(FootPlayer me)
    {
        var tool = _items.BuildTool;
        var wheel = tool.Wheel;
        var inv = _items.Inventory;
        int hammerSlot = Inventory.HotbarSize - 1;
        var world = GetParent<Core.ClientWorld>();
        var rides = world.GetChildren().OfType<RideUi>().First();
        bool Travel() => world.Prompts().Any(r => r.Item1 == PlayerInput.RideMenu && r.Item2 == "Travel");
        async Task Close() { if (rides.IsOpen) { Key(Godot.Key.R, true); Key(Godot.Key.R, false); await Frames(); } }
        me.LookYaw = 0f;
        me.LookPitch = -0.45f;
        inv.Select(hammerSlot);
        inv.SetHolstered(false);
        tool.SetTakeBack(false);
        tool.Select(PieceKind.Floor, BuildMaterial.Wood, 0);
        await Seconds(0.4);

        // the hammer in hand: no "Travel" row, R turns, and the picker stays shut
        Expect(_items.HammerOut && !Travel(), $"keys: the hammer out, the corner list has no Travel row (out {_items.HammerOut}, row {Travel()})");
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(tool.Turned == 1 && !rides.IsOpen, $"keys: R turns the piece and does not travel (turned {tool.Turned}, picker {rides.IsOpen})");
        if (Shots) { await Seconds(0.3); Shot("keys_hammer_keyboard"); }

        // the menus' way in is an action event (XrPad.Tap): the hammer must not read it as its own R
        XR.XrPad.Tap(PlayerInput.RideMenu);
        await Frames();
        Expect(rides.IsOpen && tool.Turned == 1, $"keys: the menus' Travel opens the picker with the hammer out, turning nothing (picker {rides.IsOpen}, turned {tool.Turned})");
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(!rides.IsOpen && tool.Turned == 1, $"keys: R closes the open picker, the hammer does not turn (picker {rides.IsOpen}, turned {tool.Turned})");

        // Aim + R: material, never travel
        var mat = tool.Material;
        Act(PlayerInput.AimItem, true);
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Act(PlayerInput.AimItem, false);
        Expect(tool.Material != mat && !rides.IsOpen, $"keys: Aim + R changes the material, no travel ({mat} to {tool.Material})");
        tool.Select(PieceKind.Floor, BuildMaterial.Wood, 1);

        // the build wheel open: R does not travel either
        Key(Godot.Key.B, true);
        await Frames();
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(wheel.IsOpen && !rides.IsOpen, $"keys: R with the build wheel open does not open the picker (wheel {wheel.IsOpen}, picker {rides.IsOpen})");
        Key(Godot.Key.B, false);
        await Frames();
        tool.Select(PieceKind.Floor, BuildMaterial.Wood, 1);

        // take-back mode: R does nothing
        tool.SetTakeBack(true);
        await Frames();
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(!rides.IsOpen && tool.Turned == 1 && !Travel(), $"keys: take-back mode: R does nothing, no Travel row (picker {rides.IsOpen}, turned {tool.Turned})");
        tool.SetTakeBack(false);

        // pad: D-pad up with Aim held is turn and wheel, as without it; D-pad left alone is still the quick wheel
        int turned = tool.Turned;
        mat = tool.Material;
        Act(PlayerInput.AimItem, true);
        Pad(JoyButton.DpadUp, true); Pad(JoyButton.DpadUp, false);
        await Frames();
        Expect(tool.Turned == turned + 1 && tool.Material == mat && !wheel.IsOpen, $"keys: Aim + D-pad up tap turns, the material stays ({tool.Turned}, {tool.Material})");
        Pad(JoyButton.DpadUp, true);
        Expect(await Until(() => wheel.IsOpen, BuildWheelLogic.HoldSeconds + 1.0), "keys: Aim + D-pad up held opens the build wheel");
        Act("ui_cancel", true); Act("ui_cancel", false);
        await Frames();
        Pad(JoyButton.DpadUp, false);
        Act(PlayerInput.AimItem, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.Turned == turned + 1, "keys: and the release after cancelling turns nothing");
        Expect(PlayerInput.HintDevice == InputDevice.Gamepad && BuildTool.MaterialKey == InputHints.Label(PlayerInput.QuickWheel) && BuildTool.MaterialKey.Contains('\u2190'),
            $"keys: on a pad the Aim line names D-pad left for the material ({BuildTool.MaterialKey})");
        if (Shots) { await Seconds(0.3); Shot("keys_hammer_pad"); }
        Pad(JoyButton.DpadLeft, true);
        await Frames();
        Expect(_items.Ui.WheelOpen && tool.Material == mat, $"keys: D-pad left without Aim is still the quick wheel (open {_items.Ui.WheelOpen})");
        Act("ui_cancel", true); Act("ui_cancel", false);
        await Frames();
        Pad(JoyButton.DpadLeft, false);
        await Frames();
        Expect(!_items.Ui.WheelOpen, "keys: the quick wheel closes");

        // the hammer put away or holstered: the row is back and R travels
        inv.SetHolstered(true);
        await Seconds(0.4);
        Expect(!_items.HammerOut && Travel(), $"keys: holstered, the Travel row is back (out {_items.HammerOut}, row {Travel()})");
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(rides.IsOpen && tool.Turned == turned + 1, $"keys: holstered, R opens the travel picker (picker {rides.IsOpen}, turned {tool.Turned})");
        if (Shots) { await Close(); await Seconds(0.8); Shot("keys_away_keyboard"); }
        await Close();
        inv.SetHolstered(false);
        inv.Select(0);
        await Seconds(0.4);
        Expect(Travel(), "keys: another item in hand, the Travel row shows");
        Key(Godot.Key.R, true); Key(Godot.Key.R, false);
        await Frames();
        Expect(rides.IsOpen, "keys: another item in hand, R opens the picker");
        await Close();
        inv.Select(hammerSlot);
        await Seconds(0.4);
        Expect(!Travel() && !rides.IsOpen, "keys: the hammer back, the row goes again");
    }

    /// <summary>A shot from 3 m further back, looking lower down the wall: the piece and its tag in the picture, then everything as it was.</summary>
    private async Task TakeShotBack(FootPlayer me, string name)
    {
        var (pos, pitch) = (me.GlobalPosition, me.LookPitch);
        me.GlobalPosition = pos + new Vector3(0f, 0f, 3f);
        me.LookPitch = -0.12f;
        await Seconds(0.7);
        TakeShot(name);
        me.GlobalPosition = pos;
        me.LookPitch = pitch;
        await Seconds(0.4);
    }

    private void TakeShot(string name)
    {
        var dir = ProjectSettings.GlobalizePath("res://test_output");
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"takeback_{name}.png"));
    }

    private void Shot(string name)
    {
        var dir = ProjectSettings.GlobalizePath("res://test_output");
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"build_{name}.png"));
    }

    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        double end = GameClock.Now + seconds;
        while (!condition())
        {
            if (GameClock.Now > end) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return true;
    }

    private async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Expect(bool ok, string what)
    {
        GD.Print($"[buildcheck] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    private void Fail(string why)
    {
        GD.Print($"[buildcheck] RESULT: FAILED - {why}");
        GetTree().Quit(1);
    }
}
