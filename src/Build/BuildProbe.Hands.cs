using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Build;

/// <summary>
/// The playtest's hand fixes (#3092), through real input events: the hammer stays out idle, sprinting and jumping
/// (another item still goes away), the mouse wheel turns the piece and leaves the zoom alone, the middle button
/// holds the build wheel open without swapping the shoulder, and Use builds what the ghost shows.
/// </summary>
public partial class BuildProbe
{
    private static void Button(MouseButton button, bool down, bool alt = false) =>
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = down, AltPressed = alt });

    private static void Tap(Godot.Key key) { Key(key, true); Key(key, false); }

    private async Task Hands(FootPlayer me, Structures structures)
    {
        var tool = _items.BuildTool;
        var wheel = tool.Wheel;
        var inv = _items.Inventory;
        int hammer = Inventory.HotbarSize - 1;
        bool auto = GameSettings.Current.AutoHolster;
        GameSettings.Current.AutoHolster = true;
        inv.Select(hammer);
        inv.SetHolstered(false);
        tool.SetTakeBack(false);
        me.GlobalPosition = _start + new Vector3(0f, 0.5f, -40f);
        me.LookYaw = 0f;
        me.LookPitch = -0.45f;
        await Until(() => me.IsOnFloor(), 3);
        await Seconds(0.5);

        // --- the hammer stays in the hand ---
        await Seconds(ItemController.AutoHolsterSeconds + 1.5);
        Expect(!inv.Holstered && inv.HeldId == ItemId.Hammer, $"hands: the hammer is still out after {ItemController.AutoHolsterSeconds + 1.5} s idle");
        async Task Sprint()
        {
            Act(PlayerInput.MoveForward, true);
            await Seconds(0.3);
            Act(PlayerInput.Sprint, true);
            await Seconds(0.6);
            // a jump while sprinting: landing reads as a new sprint start
            Act(PlayerInput.Jump, true);
            await Seconds(0.1);
            Act(PlayerInput.Jump, false);
            await Seconds(0.9);
            Act(PlayerInput.Sprint, false);
            Act(PlayerInput.MoveForward, false);
            await Seconds(0.4);
        }
        await Sprint();
        Expect(!inv.Holstered && inv.HeldId == ItemId.Hammer, "hands: the hammer is still out after a sprint and a jump in it");
        var was = inv[0];
        inv.Put(0, new ItemStack(ItemId.Torch, 1));
        inv.Select(0);
        await Seconds(0.3);
        await Sprint();
        Expect(inv.Holstered, "hands: another item still goes away on a sprint");
        inv.SetHolstered(false);
        await Seconds(ItemController.AutoHolsterSeconds + 1.5);
        Expect(inv.Holstered, "hands: another item still goes away when idle");
        inv.SetHolstered(false);
        inv.Put(0, was);
        inv.Select(hammer);
        GameSettings.Current.AutoHolster = auto;

        // --- the mouse wheel turns the piece ---
        me.GlobalPosition = _start + new Vector3(0f, 0.5f, -40f);
        await Seconds(0.8);
        tool.Select(PieceKind.Stairs, BuildMaterial.Wood);
        await Frames(4);
        float zoom = me.ViewZoom;
        var kind = tool.Kind;
        Wheel(MouseButton.WheelUp);
        await Wait(0.3);
        Expect(tool.Turned == 1, $"hands: wheel up turns the piece one quarter ({tool.Turned})");
        Wheel(MouseButton.WheelDown);
        await Wait(0.3);
        Expect(tool.Turned == 0 && tool.Kind == kind, $"hands: wheel down turns it back ({tool.Turned})");
        for (int i = 0; i < 10; i++) Wheel(MouseButton.WheelUp);
        await Wait(0.3);
        Expect(tool.Turned == 1, $"hands: a flick of ten notches at once turns once ({tool.Turned})");
        Expect(Mathf.IsEqualApprox(me.ViewZoom, zoom), $"hands: the wheel does not zoom with the hammer out ({zoom} to {me.ViewZoom})");
        tool.Select(PieceKind.Floor, BuildMaterial.Wood);
        Wheel(MouseButton.WheelDown);
        await Wait(0.3);
        Expect(Mathf.IsEqualApprox(me.ViewZoom, zoom), "hands: nor on a floor, which a turn does not change");
        Tap(Godot.Key.Minus);
        await Wait(0.3);
        Expect(me.ViewZoom > zoom + 0.01f, $"hands: - still zooms out ({zoom} to {me.ViewZoom})");
        Tap(Godot.Key.Equal);
        await Wait(0.3);
        tool.Select(PieceKind.Stairs, BuildMaterial.Wood);
        Tap(Godot.Key.R);
        await Frames();
        Expect(tool.Turned == 1, "hands: R still turns");
        Act(PlayerInput.AimItem, true);
        await Frames(4);
        Button(MouseButton.WheelDown, true);
        await Wait(0.3);
        Expect(tool.Kind != PieceKind.Stairs && inv.Selected == hammer, $"hands: Aim + wheel still picks the piece ({tool.Kind})");
        Act(PlayerInput.AimItem, false);
        await Frames();
        Button(MouseButton.WheelDown, true, alt: true);
        await Wait(0.3);
        Expect(inv.Selected != hammer, $"hands: Alt + wheel is still the hotbar's (slot {inv.Selected})");
        inv.Select(hammer);
        await Seconds(0.3);
        tool.SetTakeBack(true);
        tool.Select(PieceKind.Stairs, BuildMaterial.Wood);
        await Frames();
        zoom = me.ViewZoom;
        Wheel(MouseButton.WheelDown);
        await Wait(0.3);
        Expect(tool.Turned == 0 && me.ViewZoom > zoom + 0.01f, $"hands: in take-back mode the wheel turns nothing and zooms ({zoom} to {me.ViewZoom})");
        Wheel(MouseButton.WheelUp);
        await Wait(0.3);
        tool.SetTakeBack(false);

        // --- the middle button ---
        bool shoulder = GameSettings.Current.LeftShoulder;
        tool.Select(PieceKind.Floor, BuildMaterial.Wood);
        await Frames(4);
        Button(MouseButton.Middle, true);
        await Frames();
        Expect(wheel.IsOpen, "hands: holding the middle button opens the build wheel at once");
        Button(MouseButton.WheelDown, true);
        await Frames(1);
        Expect(wheel.Shown == BuildMaterial.Stone, $"hands: scrolling with it held changes the material ({wheel.Shown})");
        await Wait(0.4);
        Button(MouseButton.Middle, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.Material == BuildMaterial.Stone && GameSettings.Current.LeftShoulder == shoulder,
            $"hands: letting go picks; the shoulder is not swapped ({tool.Material})");
        int pings = wheel.ClickPings;
        Button(MouseButton.Middle, true);
        await Frames(1);
        Button(MouseButton.Middle, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.Material == BuildMaterial.Stone && tool.Kind == PieceKind.Floor && wheel.ClickPings == pings + 1
            && GameSettings.Current.LeftShoulder == shoulder, "hands: a quick click changes nothing and is passed on as a ping");
        Key(Godot.Key.B, true);
        await Frames();
        Expect(wheel.IsOpen, "hands: B still opens it");
        Key(Godot.Key.B, false);
        await Frames();
        Tap(Godot.Key.H);
        await Frames();
        Expect(GameSettings.Current.LeftShoulder != shoulder, "hands: H still swaps the shoulder");
        Tap(Godot.Key.H);
        await Frames();
        Expect(tool.Line.Contains(InputHints.Label(PlayerInput.InteractMount)), $"hands: the hint names the use key ({tool.Line.Replace('\n', '|')})");

        await UseKeyWheel(me);

        // --- Use builds what the ghost shows, turned and facing as drawn ---
        tool.Select(PieceKind.Stairs, BuildMaterial.Wood);
        Wheel(MouseButton.WheelUp);
        await Seconds(0.5);
        var shown = tool.Last;
        var before = structures.All.Keys.ToHashSet();
        await WallWait(300);
        _items.UseSlot(me, hammer);
        Expect(await Until(() => structures.All.Keys.Any(k => !before.Contains(k)), 3), $"hands: Use built ({shown.Reason})");
        var built = structures.All.Values.FirstOrDefault(x => !before.Contains(x.Id));
        var piece = built?.Pieces.Values.FirstOrDefault()?.Piece;
        var at = built == null || piece is not { } p ? default : built.WorldTransform(structures.Origin) * Structures.LocalTransform(p);
        Expect(piece is { } b && b.Slot == shown.Piece.Slot && b.Dir == shown.Piece.Dir
            && at.Origin.DistanceTo(shown.World.Origin) < 0.05f && at.Basis.IsEqualApprox(shown.World.Basis),
            $"hands: what was built is what the ghost showed ({at.Origin} / {shown.World.Origin})");
        if (built != null)
            foreach (var slot in built.Pieces.Keys.ToList()) structures.RequestRemove(built.Id, slot, _ => { });
        await Seconds(0.3);

        await PopChecks(me, structures);
        await Lap(me, structures);
    }

    /// <summary>E holds the build wheel open when there is nothing to use (#3092), and only then.</summary>
    private async Task UseKeyWheel(FootPlayer me)
    {
        var tool = _items.BuildTool;
        var wheel = tool.Wheel;
        static void Echo(Godot.Key k) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = true, Echo = true });
        tool.Select(PieceKind.Wall, BuildMaterial.Wood);
        await Frames(4);
        Key(Godot.Key.E, true);
        await Frames();
        Expect(wheel.IsOpen, "E: with nothing to use, holding it opens the build wheel");
        Echo(Godot.Key.E);
        await Frames(1);
        Expect(wheel.IsOpen && wheel.Shown == BuildMaterial.Wood, $"E: neither it nor its echo steps the material ({wheel.Shown})");
        Button(MouseButton.WheelDown, true);
        await Frames(1);
        var scrolled = wheel.Shown;
        Tap(Godot.Key.Q);
        await Frames(1);
        Expect(scrolled == BuildMaterial.Stone && wheel.Shown == BuildMaterial.Wood, $"E: the mouse wheel and Q step it ({scrolled}, then {wheel.Shown})");
        Button(MouseButton.Middle, true);
        Button(MouseButton.Middle, false);
        await Frames(1);
        Expect(wheel.IsOpen, "E: another key letting go does not close it");
        AimOn(wheel, PieceKind.Floor);
        Key(Godot.Key.E, false);
        await Frames();
        Expect(!wheel.IsOpen && tool.Kind == PieceKind.Floor && tool.Material == BuildMaterial.Wood, $"E: letting go picks ({tool.Kind}, {tool.Material})");
        Tap(Godot.Key.E);
        await Frames();
        Expect(!wheel.IsOpen && tool.Kind == PieceKind.Floor && tool.Material == BuildMaterial.Wood, "E: a tap with nothing aimed changes nothing");
        Key(Godot.Key.B, true);
        await Frames();
        Tap(Godot.Key.E);
        await Frames(1);
        Expect(wheel.IsOpen && wheel.Shown == BuildMaterial.Stone, $"E: in a wheel B opened it still steps the material ({wheel.Shown})");
        Key(Godot.Key.B, false);
        await Frames();

        // follows the binding
        var bound = InputMap.ActionGetEvents(PlayerInput.InteractMount);
        InputMap.ActionEraseEvents(PlayerInput.InteractMount);
        InputMap.ActionAddEvent(PlayerInput.InteractMount, new InputEventKey { PhysicalKeycode = Godot.Key.F12 });
        Key(Godot.Key.F12, true);
        await Frames();
        Expect(wheel.IsOpen, "E: rebound, the new key opens it");
        Key(Godot.Key.F12, false);
        await Frames();
        Expect(!wheel.IsOpen, "E: and closes it");
        InputMap.ActionEraseEvents(PlayerInput.InteractMount);
        foreach (var e in bound) InputMap.ActionAddEvent(PlayerInput.InteractMount, e);

        // pad Y is the travel picker's, as before
        var rides = GetTree().Root.FindChildren("*", "", true, false).OfType<RideUi>().FirstOrDefault();
        Pad(JoyButton.Y, true);
        Pad(JoyButton.Y, false);
        await Frames();
        Expect(!wheel.IsOpen && rides is { IsOpen: true }, $"E: pad Y opens the travel picker, not the wheel ({rides?.IsOpen})");
        Pad(JoyButton.B, true);
        Pad(JoyButton.B, false);
        await Frames();

        // something to use comes first: a parked car beside one
        var vehicles = Vehicles.VehicleManager.Instance ?? Vehicles.VehicleManager.Create(this, null, me.Origin!);
        var beside = me.GlobalPosition + new Vector3(1.4f, 0f, 0f);
        vehicles.Park(new Vehicles.VehicleState((RideKind)8, me.Origin!.ToGlobal(beside), 0f, Vector3.Zero, 400f, false, false, 0f, Vehicles.VehicleState.Now));
        await Seconds(2.0);
        Key(Godot.Key.E, true);
        await Frames();
        Expect(!wheel.IsOpen && me.Vehicle != null, $"E: by a car it gets in, no wheel (in {me.Vehicle != null}, wheel {wheel.IsOpen})");
        Key(Godot.Key.E, false);
        await Seconds(1.0);
        Tap(Godot.Key.E);
        Expect(await Until(() => me.Vehicle == null, 5) && !wheel.IsOpen, "E: in it, E gets out, no wheel");
        await Seconds(0.5);
        vehicles.Despawn(null, 1e7f);
        await Until(() => me.IsOnFloor(), 3);
        _items.Inventory.Select(Inventory.HotbarSize - 1);
        _items.Inventory.SetHolstered(false);
        await Frames(4);
    }

    /// <summary>The pop of a new piece (#3092): the piece is whole the frame it goes up, the next one builds on it, and it ends as it would have been.</summary>
    private async Task PopChecks(FootPlayer me, Structures structures)
    {
        var visuals = structures.Visuals!;
        var seen = structures.All.Keys.ToHashSet();
        int pops = visuals.PopsStarted;
        var at = _start + new Vector3(0f, 0f, -80f);
        string? answer = "waiting";
        structures.RequestBuild(0, new Transform3D(Basis.Identity, at with { Y = (structures.GroundAt!(at) ?? at.Y) + 0.02f }),
            new Piece(Slot.Floor(0, 0, 0), PieceKind.Floor, 0, BuildMaterial.Wood, true), r => answer = r);
        var s = structures.All.Values.First(x => !seen.Contains(x.Id));
        var body = GetTree().Root.FindChild($"S{s.Id}", true, false).GetChild<StaticBody3D>(0);
        var mesh = body.GetNode<MeshInstance3D>("Mesh");
        Expect(answer == null && visuals.PopsStarted == pops + 1 && visuals.Popping >= 1 && !mesh.Scale.IsEqualApprox(Vector3.One),
            $"pop: a new piece pops in ({visuals.PopsStarted - pops}, scale {mesh.Scale})");
        // on the very frame: colliders under the finished size, and the support for what stands on it
        Expect(body.Scale.IsEqualApprox(Vector3.One) && body.GetChildren().OfType<CollisionShape3D>().All(c => c.Shape != null && !c.Disabled)
            && BuildGrid.Check(s.Grid, new Piece(Slot.Edge(0, 0, 0, 0), PieceKind.Wall, 0, BuildMaterial.Wood, false), out _) == null,
            "pop: its colliders and its support are there at once, at full size");
        await Frames(1);   // the physics server has the body
        var space = me.GetWorld3D().DirectSpaceState;
        var centre = body.GlobalPosition;
        var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(centre + Vector3.Up, centre + Vector3.Down));
        bool stands = hit.Count > 0 && Structures.PieceOf(hit["collider"].AsGodotObject() as Node) != null;
        await Build(s, new Piece(Slot.Edge(0, 0, 0, 0), PieceKind.Wall, 0, BuildMaterial.Wood, false), null);
        Expect(stands && visuals.Popping >= 2, $"pop: it can be stood on and built on while it pops ({visuals.Popping} under way)");
        await Seconds(0.6);
        Expect(visuals.Popping == 0 && mesh.Position.IsZeroApprox() && mesh.Scale.IsEqualApprox(Vector3.One),
            $"pop: over, it stands as it would without ({mesh.Position}, {mesh.Scale})");
        // as a save or a join sends it: no pop
        pops = visuals.PopsStarted;
        visuals.AddPiece(s, s.Pieces[Slot.Floor(0, 0, 0)], false);
        Expect(visuals.PopsStarted == pops, "pop: a piece loaded or sent on joining does not pop");
        bool reduce = GameSettings.Current.ReduceMotion;
        GameSettings.Current.ReduceMotion = true;
        visuals.AddPiece(s, s.Pieces[Slot.Floor(0, 0, 0)], true);
        Expect(visuals.PopsStarted == pops, "pop: none with Reduce motion on");
        GameSettings.Current.ReduceMotion = reduce;
        for (int i = 0; i < 10; i++) visuals.AddPiece(s, s.Pieces[Slot.Floor(0, 0, 0)], true);
        Expect(visuals.Popping <= 6, $"pop: at most six at once ({visuals.Popping})");
        foreach (var slot in s.Pieces.Keys.ToList())
            if (structures.All.ContainsKey(s.Id) && s.Pieces.ContainsKey(slot)) structures.RequestRemove(s.Id, slot, _ => { });
        await Seconds(0.3);
    }

    /// <summary>
    /// Once round a cell, looking at its middle all the way: the stairs on it turn one quarter at each of the four
    /// diagonals, always the same way, and a wall there takes the edge on the player's side.
    /// </summary>
    private async Task Lap(FootPlayer me, Structures structures)
    {
        const float C = BuildGrid.Cell;
        var tool = _items.BuildTool;
        long id = await Raise(structures, _start + new Vector3(0f, 0f, -60f), false);
        var s = structures.All[id];
        var frame = s.WorldTransform(structures.Origin);
        var middle = frame * new Vector3(C / 2, 0f, C / 2);
        async Task Around(float angle)
        {
            var stand = middle + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * 3.5f;
            me.GlobalPosition = stand with { Y = me.GlobalPosition.Y };
            me.LookYaw = angle;   // looking back at the middle
            me.LookPitch = -Mathf.Atan(1.6f / 3.5f);
            await Frames(2);
        }
        me.GlobalPosition = middle + new Vector3(0f, 0.3f, 3.5f);
        await Until(() => me.IsOnFloor(), 3);
        _items.Inventory.Select(Inventory.HotbarSize - 1);
        tool.Select(PieceKind.Stairs, BuildMaterial.Wood);
        await Around(0f);
        await Seconds(0.5);
        var dirs = new List<int> { tool.Last.Piece.Dir };
        var cells = new HashSet<Slot> { tool.Last.Piece.Slot };
        for (int step = 1; step <= 72; step++)
        {
            await Around(step * Mathf.Tau / 72);
            cells.Add(tool.Last.Piece.Slot);
            if (tool.Last.Piece.Dir != dirs[^1]) dirs.Add(tool.Last.Piece.Dir);
        }
        var turns = dirs.Zip(dirs.Skip(1), (x, y) => (y - x) & 3).ToList();
        Expect(cells.Count == 1 && turns.Count == 4 && turns.Distinct().Count() == 1 && dirs[0] == dirs[^1],
            $"hands: a lap round a cell turns the stairs four times one way ({string.Join(" ", dirs)}, {cells.Count} cell(s))");
        tool.Select(PieceKind.Wall, BuildMaterial.Wood);
        await Around(0f);   // from the +Z side
        await Seconds(0.5);
        var near = tool.Last.Piece.Slot;
        await Around(Mathf.Pi);   // from the -Z side
        await Seconds(0.5);
        var far = tool.Last.Piece.Slot;
        Expect(near == Slot.Edge(0, 0, 0, 2) && far == Slot.Edge(0, 0, 0, 0),
            $"hands: a wall aimed at the middle of a cell takes the player's side of it ({near} / {far})");
        foreach (var slot in s.Pieces.Keys.ToList()) structures.RequestRemove(id, slot, _ => { });
        await Seconds(0.3);
    }
}
