using Godot;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Build;

/// <summary>
/// <c>--buildcheck</c>'s corner stairs (#3109; alone with <c>corner</c>): both turns in all four directions, on the
/// ground and on a raised deck, a real body walked up to the next storey and back down (along the middle, and once
/// hugging the inner corner); the fourth cell walked into; a floor on the exit; walls refused on the inner edges;
/// taking one back through the hammer (the full cost, the landing falls); the ghost on sloping ground. With
/// <c>shots</c> it writes <c>test_output/corner_*.png</c> (windowed, <c>--world fixture</c>).
/// </summary>
public partial class BuildProbe
{
    private static readonly PieceKind[] Corners = { PieceKind.CornerLeft, PieceKind.CornerRight };

    /// <summary>A point of a corner stairs' own frame (climbing +Z, left is +X: <see cref="StructureMeshes"/>) in the world.</summary>
    private static Vector3 OnPiece(Structures structures, Structure s, Piece p, Vector3 local) =>
        s.WorldTransform(structures.Origin) * (Structures.LocalTransform(p) * local);

    private static int SideOf(PieceKind kind) => kind == PieceKind.CornerLeft ? 1 : -1;

    /// <summary>The height a walker's feet should be at over a point of the piece's frame.</summary>
    private static float Surface(Vector3 at, int side)
    {
        const float S = BuildGrid.Cell, H = BuildGrid.Storey;
        float across = at.X * side;
        if (across > S / 2 && at.Z > S / 2) return H / 2 + H / 2 * Mathf.Clamp((across - S / 2) / S, 0f, 1f);
        return H / 2 * Mathf.Clamp((at.Z + S / 2) / S, 0f, 1f);
    }

    /// <summary>
    /// Walks the body through <paramref name="way"/> (the piece's frame). Fails a point it does not reach, and any moment it
    /// is under the surface there (fallen through).
    /// </summary>
    private async Task<(bool Arrived, float Under, string At)> Walk(FootPlayer me, Structures structures, Structure s, Piece p, Vector3[] way)
    {
        float under = 0f;
        var frame = s.WorldTransform(structures.Origin) * Structures.LocalTransform(p);
        try
        {
            foreach (var point in way)
            {
                var to = frame * point;
                me.WalkControls = () => ((to - me.GlobalPosition) with { Y = 0 } is var d && d.Length() > 0.05f ? d.Normalized() : Vector3.Zero, false);
                bool there = await Until(() =>
                {
                    var local = frame.AffineInverse() * me.GlobalPosition;
                    under = Mathf.Max(under, Surface(local, SideOf(p.Kind)) - local.Y);
                    return ((to - me.GlobalPosition) with { Y = 0 }).Length() < 0.2f;
                }, 6);
                if (!there) return (false, under, $"stuck at {frame.AffineInverse() * me.GlobalPosition} going to {point}");
            }
        }
        finally { me.WalkControls = () => (Vector3.Zero, false); }
        await Seconds(0.3);
        return (true, under, $"{frame.AffineInverse() * me.GlobalPosition}");
    }

    private async Task<Structure?> NewStructure(Structures structures, Vector3 corner, Piece first)
    {
        var had = structures.All.Keys.ToHashSet();
        string? answer = "waiting";
        structures.RequestBuild(0, new Transform3D(Basis.Identity, corner), first, r => answer = r);
        await Until(() => answer != "waiting", 3);
        if (answer != null) Expect(false, $"a new structure with {first.Kind}: {answer}");
        return structures.All.Values.FirstOrDefault(x => !had.Contains(x.Id));
    }

    private async Task CornerChecks(FootPlayer me, Structures structures)
    {
        const float S = BuildGrid.Cell, H = BuildGrid.Storey;
        var inv = _items.Inventory;
        var tool = _items.BuildTool;
        var keep = structures.All.Keys.ToHashSet();
        var ground = structures.GroundAt!;
        var origin = me.GlobalPosition + new Vector3(60f, 0f, 0f);
        int lane = 0;

        Vector3 Spot() => origin + new Vector3((lane % 4) * 14f, 0f, (lane++ / 4) * 14f);
        float Level(Vector3 at) => ground(at) ?? origin.Y;

        foreach (bool raised in new[] { false, true })
            foreach (var kind in Corners)
                for (int dir = 0; dir < 4; dir++)
                {
                    var spot = Spot();
                    me.GlobalPosition = spot with { Y = Level(spot) + 1f };
                    var corner = spot with { Y = Level(spot) + 0.02f };
                    int y = raised ? 1 : 0, side = SideOf(kind);
                    var piece = new Piece(Slot.Volume(0, y, 0), kind, dir, BuildMaterial.Wood, !raised);
                    var (ax, az) = BuildGrid.Step(dir);
                    var (bx, bz) = BuildGrid.Step(BuildGrid.ExitDir(piece));
                    var cells = new[] { (X: 0, Z: 0), (X: ax, Z: az), (X: ax + bx, Z: az + bz) };
                    var entry = (X: -ax, Z: -az);
                    Structure? s;
                    if (!raised) s = await NewStructure(structures, corner, piece);
                    else
                    {
                        // a deck one storey up: a floor on a pillar under each cell and in front of the entry
                        s = await NewStructure(structures, corner, new Piece(Slot.Volume(0, 0, 0), PieceKind.Pillar, 0, BuildMaterial.Wood, true));
                        if (s != null)
                        {
                            foreach (var (x, z) in cells.Append(entry))
                            {
                                if ((x, z) != (0, 0)) await Build(s, new Piece(Slot.Volume(x, 0, z), PieceKind.Pillar, 0, BuildMaterial.Wood, true), null);
                                await Build(s, new Piece(Slot.Floor(x, 1, z), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
                            }
                            await Build(s, piece, null);
                        }
                    }
                    if (s == null) continue;
                    // the next storey's floor, on the far side of the exit
                    var landing = Slot.Floor(cells[2].X + bx, y + 1, cells[2].Z + bz);
                    await Build(s, new Piece(landing, PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
                    string name = $"{BuildGrid.Name(kind)} dir {dir}{(raised ? " on a deck" : "")}";

                    var start = new Vector3(0, 0.1f, -S / 2 - 0.9f);
                    me.GlobalPosition = OnPiece(structures, s, piece, start);
                    await Until(() => me.IsOnFloor(), 3);
                    var up = new[] { new Vector3(0, 0, 0), new Vector3(0, H / 2, S), new Vector3(side * S, 0, S), new Vector3(side * 2f * S, H, S) };
                    var (went, under, at) = await Walk(me, structures, s, piece, up);
                    var local = (s.WorldTransform(structures.Origin) * Structures.LocalTransform(piece)).AffineInverse() * me.GlobalPosition;
                    Expect(went && Mathf.Abs(local.Y - H) < 0.15f && under < 0.45f, $"{name}: walked up to the next storey (at {local}, {under:F2} m under the steps at most; {at})");
                    var down = new[] { new Vector3(side * S, 0, S), new Vector3(0, 0, S), new Vector3(0, 0, 0), start };
                    (went, under, at) = await Walk(me, structures, s, piece, down);
                    local = (s.WorldTransform(structures.Origin) * Structures.LocalTransform(piece)).AffineInverse() * me.GlobalPosition;
                    Expect(went && Mathf.Abs(local.Y) < 0.15f && under < 0.45f, $"{name}: walked back down (at {local}, {under:F2} m under at most; {at})");
                    if (dir == 0)
                    {
                        // close along the inner corner, where the two flights and the platform meet
                        var hug = new[] { new Vector3(side * 0.75f, 0, 0.6f), new Vector3(side * 0.8f, 0, 1.6f), new Vector3(side * 1.6f, 0, 1.6f), new Vector3(side * 2f * S, H, 1.6f) };
                        (went, under, at) = await Walk(me, structures, s, piece, hug);
                        Expect(went && under < 0.45f, $"{name}: round the inner corner without falling through ({under:F2} m; {at})");
                        var hugDown = new[] { hug[2], hug[1], hug[0], start };
                        (went, under, at) = await Walk(me, structures, s, piece, hugDown);
                        Expect(went && under < 0.45f, $"{name}: and down it ({under:F2} m; {at})");
                        // the fourth cell of the square stays open
                        me.GlobalPosition = OnPiece(structures, s, piece, new Vector3(side * S, 0.1f, -S / 2 - 0.9f));
                        await Until(() => me.IsOnFloor(), 3);
                        if (!raised)
                        {
                            (went, _, at) = await Walk(me, structures, s, piece, new[] { new Vector3(side * S, 0, 0) });
                            Expect(went, $"{name}: the fourth cell can be walked into ({at})");
                        }
                        // a wall would block the way on either inner edge; the outer ones take one
                        await Build(s, new Piece(Slot.Edge(0, y, 0, dir), PieceKind.Wall, 0, BuildMaterial.Wood, false), "already");
                        await Build(s, new Piece(Slot.Edge(cells[1].X, y, cells[1].Z, BuildGrid.ExitDir(piece)), PieceKind.HalfWall, 0, BuildMaterial.Wood, false), "already");
                        await Build(s, new Piece(Slot.Edge(cells[1].X, y, cells[1].Z, dir), PieceKind.Wall, 0, BuildMaterial.Wood, !raised), null);
                        foreach (var (x, z) in cells)
                            await Build(s, new Piece(Slot.Volume(x, y, z), PieceKind.Pillar, 0, BuildMaterial.Wood, false), "already");
                        // the server refuses a corner stairs of its own over another's cells
                        await Build(s, new Piece(Slot.Volume(cells[2].X, y, cells[2].Z), kind, dir, BuildMaterial.Wood, false), "already");
                    }
                }

        // the real path: aim, ghost, Use, the cost; then take back through the hammer, the landing falling with it
        foreach (var kind in Corners)
        {
            var spot = Spot();
            me.GlobalPosition = spot with { Y = Level(spot) + 1f };
            me.LookYaw = 0f;
            me.LookPitch = -0.45f;
            await Until(() => me.IsOnFloor(), 3);
            await Seconds(0.3);
            inv.Select(Inventory.HotbarSize - 1);
            inv.Add(ItemId.WoodPlanks, 40);
            tool.Select(kind, BuildMaterial.Wood);
            await Until(() => tool.Last.Valid && tool.Last.Piece.Kind == kind, 5);
            Expect(tool.Last.Valid && tool.Last.Piece.Grounded && tool.Ghost.PieceOn && tool.Ghost.Arrow == BuildGhostLogic.Arrow(kind),
                $"{BuildGrid.Name(kind)}: the ghost on flat ground with its bent arrow ({tool.Last.Reason}, {tool.Ghost.Arrow})");
            int planks = inv.CountPlain(ItemId.WoodPlanks);
            var had = structures.All.Keys.ToHashSet();
            await WallWait(300);
            _items.UseSlot(me, Inventory.HotbarSize - 1);
            await Until(() => structures.All.Keys.Any(k => !had.Contains(k)), 3);
            var s = structures.All.Values.FirstOrDefault(x => !had.Contains(x.Id));
            Expect(s is { Pieces.Count: 1 } && planks - inv.CountPlain(ItemId.WoodPlanks) == 10, $"{BuildGrid.Name(kind)}: Use builds one piece for 10 planks ({planks - inv.CountPlain(ItemId.WoodPlanks)})");
            if (s == null) continue;
            var piece = s.Pieces.Values.First().Piece;
            var (ax, az) = BuildGrid.Step(piece.Dir);
            var (bx, bz) = BuildGrid.Step(BuildGrid.ExitDir(piece));
            var landing = Slot.Floor(piece.Slot.X + ax + 2 * bx, piece.Slot.Y + 1, piece.Slot.Z + az + 2 * bz);
            await Build(s, new Piece(landing, PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
            await Seconds(BuildGrid.Spec(BuildMaterial.Wood).Seconds + 0.3);

            // looking at the second flight (not the piece's own cell): the whole piece is outlined
            var side = SideOf(kind);
            me.GlobalPosition = OnPiece(structures, s, piece, new Vector3(side * S, 0.1f, -S / 2 - 1.6f));
            var target = OnPiece(structures, s, piece, new Vector3(side * S * 1.2f, 1.2f, S - 1.1f));
            await Until(() => me.IsOnFloor(), 3);
            tool.SetTakeBack(true);
            var line = target - me.Camera.GlobalPosition;
            me.LookYaw = Mathf.Atan2(-line.X, -line.Z);
            me.LookPitch = Mathf.Atan2(line.Y, new Vector2(line.X, line.Z).Length());
            await Seconds(0.5);
            Expect(tool.Last.PickUp && tool.Last.Valid && tool.Last.PickSlot == piece.Slot, $"{BuildGrid.Name(kind)}: looking at its second flight picks it ({tool.Last.PickSlot}, {tool.Last.Reason})");
            Expect(tool.TakeTag.Refund.Contains("+10") && tool.TakeFalling == 1 && tool.Marks.Shown == 2,
                $"take back: all 10 planks come back and the landing would fall ({tool.TakeTag.Refund}; {tool.TakeTag.Falls})");
            if (Shots && kind == PieceKind.CornerRight) CornerShot("takeback");
            planks = inv.CountPlain(ItemId.WoodPlanks);
            await WallWait(300);
            _items.UseSlot(me, Inventory.HotbarSize - 1);
            Expect(await Until(() => !structures.All.ContainsKey(s.Id), 3) && inv.CountPlain(ItemId.WoodPlanks) - planks == 10,
                $"take back: the whole piece went for its full cost, the landing fell ({inv.CountPlain(ItemId.WoodPlanks) - planks} planks)");
            tool.SetTakeBack(false);
        }

        await CornerSlopes(me, structures, Spot());

        foreach (var built in structures.All.Values.Where(x => !keep.Contains(x.Id)).ToList())
            foreach (var slot in built.Pieces.Keys.ToList())
                if (built.Pieces.ContainsKey(slot)) structures.RequestRemove(built.Id, slot, _ => { });
        Expect(await Until(() => structures.All.Keys.All(keep.Contains), 3), "corner stairs: all taken down");
        if (Shots) await CornerShots(me, structures, origin + new Vector3(0f, 0f, -40f));
    }

    /// <summary>The ghost over ground that rises or falls away under the far cells (the height function swapped for a slope).</summary>
    private async Task CornerSlopes(FootPlayer me, Structures structures, Vector3 spot)
    {
        var tool = _items.BuildTool;
        var real = structures.GroundAt!;
        float level = real(spot) ?? spot.Y;
        me.GlobalPosition = spot with { Y = level + 0.2f };
        me.LookYaw = 0f;
        me.LookPitch = -0.45f;
        await Until(() => me.IsOnFloor(), 3);
        _items.Inventory.Select(Inventory.HotbarSize - 1);
        tool.Select(PieceKind.CornerRight, BuildMaterial.Wood);
        await Seconds(0.3);   // not the take-back aim still shown from before
        await Until(() => tool.Last.Valid && tool.Last.Piece.Kind == PieceKind.CornerRight, 5);
        var anchor = tool.Last.World.Origin;
        try
        {
            // flat under the aim and the first cell, then this much higher (or lower) two cells on to the right
            foreach (var (rise, reason, grounded) in new[] { (0.8f, "", true), (1.8f, "ground", false), (-4f, "", true), (-9f, "?", false) })
            {
                structures.GroundAt = at => level + (at.X - anchor.X > BuildGrid.Cell * 0.5f ? rise : 0f);
                tool.Select(PieceKind.Floor, BuildMaterial.Wood);
                await Frames(3);
                tool.Select(PieceKind.CornerRight, BuildMaterial.Wood);
                await Frames(5);
                var a = tool.Last;
                bool ok = reason == "" ? a.Valid && a.Piece.Grounded == grounded
                    : !a.Valid && a.Reason.Length > 0 && tool.Ghost.Refused && tool.Ghost.TagText == a.Reason;
                Expect(ok, $"corner stairs on a slope, {rise:+0.0;-0.0} m under the far cell: {(a.Valid ? "can stand" : a.Reason)}{(a.Piece.Grounded ? " (grounded)" : "")}");
            }
        }
        finally { structures.GroundAt = real; }
    }

    // ---- pictures -------------------------------------------------------------------------------

    private void CornerShot(string name)
    {
        var dir = ProjectSettings.GlobalizePath("res://test_output");
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"corner_{name}{Suffix}.png"));
    }

    private async Task CornerShots(FootPlayer me, Structures structures, Vector3 origin)
    {
        const float S = BuildGrid.Cell, H = BuildGrid.Storey;
        var tool = _items.BuildTool;
        var built = new List<(Structure S, Piece P)>();
        var looks = new[]
        {
            (PieceKind.CornerLeft, BuildMaterial.Wood, "left_wood"), (PieceKind.CornerRight, BuildMaterial.Wood, "right_wood"),
            (PieceKind.CornerLeft, BuildMaterial.Stone, "left_stone"), (PieceKind.CornerRight, BuildMaterial.Metal, "right_metal"),
        };
        for (int i = 0; i < looks.Length; i++)
        {
            var spot = origin + new Vector3(i * 16f, 0f, 0f);
            me.GlobalPosition = spot with { Y = (structures.GroundAt!(spot) ?? spot.Y) + 6f };
            var piece = new Piece(Slot.Volume(0, 0, 0), looks[i].Item1, 0, looks[i].Item2, true);
            var s = await NewStructure(structures, spot with { Y = (structures.GroundAt!(spot) ?? spot.Y) + 0.02f }, piece);
            if (s != null) built.Add((s, piece));
        }
        await Seconds(1.0);
        var eye = new Camera3D { Name = "ShotCamera", Fov = 60f };
        GetParent().AddChild(eye);
        for (int i = 0; i < built.Count; i++)
        {
            var (s, p) = built[i];
            int side = SideOf(p.Kind);
            me.GlobalPosition = OnPiece(structures, s, p, new Vector3(0, 0.1f, -9f));
            var middle = OnPiece(structures, s, p, new Vector3(side * S / 2, H / 3, S / 2));
            // front: from the entry side; side: from beyond the open fourth cell
            foreach (var (from, name) in new[] { (new Vector3(side * S / 2, 3.6f, -6.4f), "front"), (new Vector3(side * 8.2f, 3.2f, -1.6f), "side") })
            {
                eye.GlobalPosition = OnPiece(structures, s, p, from);
                eye.LookAt(middle);
                eye.Current = true;
                await Seconds(0.5);
                CornerShot($"{looks[i].Item3}_{name}");
            }
        }
        // a walker on the platform, and one foot of the way up the second flight
        {
            var (s, p) = built[1];
            int side = SideOf(p.Kind);
            me.GlobalPosition = OnPiece(structures, s, p, new Vector3(0, H / 2 + 0.05f, S));
            me.LookYaw = 0f;
            await Seconds(1.0);
            eye.GlobalPosition = OnPiece(structures, s, p, new Vector3(side * 5.6f, 3.4f, -3.4f));
            eye.LookAt(OnPiece(structures, s, p, new Vector3(0, 1.4f, S)));
            eye.Current = true;
            await Seconds(0.5);
            CornerShot("player_platform");
        }
        eye.Current = false;
        me.Camera.Current = true;
        eye.QueueFree();

        // the ghost and its arrow, from where the player stands
        foreach (var (kind, name) in new[] { (PieceKind.CornerLeft, "left"), (PieceKind.CornerRight, "right") })
        {
            var spot = origin + new Vector3(kind == PieceKind.CornerLeft ? 70f : 90f, 0f, 0f);
            me.GlobalPosition = spot with { Y = (structures.GroundAt!(spot) ?? spot.Y) + 0.2f };
            me.LookYaw = 0f;
            me.LookPitch = -0.33f;
            await Until(() => me.IsOnFloor(), 3);
            _items.Inventory.Select(Inventory.HotbarSize - 1);
            tool.Select(kind, BuildMaterial.Wood);
            await Seconds(1.0);
            CornerShot($"ghost_{name}");
        }

        // the ten-sector wheel, aimed at a corner stairs
        var wheel = tool.Wheel;
        Key(Godot.Key.B, true);
        await Seconds(0.4);
        AimOn(wheel, PieceKind.CornerRight);
        await Seconds(0.6);
        Expect(wheel.IsOpen && wheel.Aimed == Sector(PieceKind.CornerRight), $"wheel: the stick's way to Corner right aims at it (sector {wheel.Aimed})");
        CornerShot("wheel");
        Key(Godot.Key.B, false);
        await Frames();

        foreach (var (s, p) in built) structures.RequestRemove(s.Id, p.Slot, _ => { });
        await Seconds(0.3);
    }
}
