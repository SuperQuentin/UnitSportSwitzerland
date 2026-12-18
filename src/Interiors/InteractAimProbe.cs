using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Occasions.Festivals.Furcon;
using UnitSport.Player;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--aimcheck</c> (#2342, playtest notes 5 and 6): what E picks indoors, through the interior manager's own rule
/// (<see cref="InteriorManager.Interacting"/>) and E itself (<see cref="FootPlayer.TryInteract"/>), in the convention's synthetic hotel
/// entered for real (<see cref="InteriorManager.EnterBeside"/>, its walls' collision built) on the fixture world:
/// <list type="number">
/// <item>a bar counter or a con desk (any piece the shared furniture picker <see cref="Loot.LootService.NearestOf"/> finds) seen from the
/// room next door, within its reach but behind the wall: nothing; from in front of it: the piece (and the bar's "Order" prompt);</item>
/// <item>a chair stood beside the main entrance, the player at the way out: looking at the chair, "Sit down" and E sits; looking at the
/// door, its prompt; looking at neither, the door as before.</item>
/// </list>
/// <c>--aimcheck --festival test --date 2027-10-28 --world fixture --chunks fixture:flat --systems ui,physics,occasions,adventure,interiors</c>.
/// </summary>
public partial class InteractAimProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--aimcheck");

    private readonly Func<FootPlayer?> _me;

    public InteractAimProbe(ItemController items, Func<FootPlayer?> me) : base(items, "aimcheck") => _me = me;
    public InteractAimProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        FurconBots.Cap = 0;
        try { await Run(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        await Finish(0);
    }

    private static string Prompt(FootPlayer me) => InteriorManager.Instance?.Interacting(me, out _)?.Text ?? "(none)";

    private async Task Run()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } me && me.IsOnFloor(), 120)) { Expect(false, "the player stands in the world"); return; }
        if (InteriorManager.Instance is not { } im) { Expect(false, "an interior manager (--systems ...,interiors)"); return; }
        var hotel = FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21);
        if (hotel == null) { Expect(false, "the synthetic hotel is planned"); return; }

        // a chair beside the main entrance, inside, facing the room (note 6: "a chair next to a door")
        var e = hotel.AllEntrances()[0];
        int floor = hotel.EntranceFloor(e);
        var inward = new Vector2(e.InX, e.InZ).Normalized();
        var side = new Vector2(-inward.Y, inward.X);
        var fp = hotel.Floors[floor];
        int entryRoom = InteriorNav.RoomAt(fp, new Vector2(e.X, e.Z) + inward * 0.5f);
        Vector2 ChairAt(float s) => new Vector2(e.X, e.Z) + inward * 0.85f + side * s * (e.Width / 2 + 0.55f);
        bool Free(Vector2 at) => InteriorNav.RoomAt(fp, at) == entryRoom
            && hotel.Furniture.All(f => f.Floor != floor || new Vector2(f.X - at.X, f.Z - at.Y).Length() > Math.Max(f.W, f.D) / 2 + 0.5f)
            && fp.Rooms[entryRoom].Holds(at.X + side.X * 0.4f, at.Y + side.Y * 0.4f) && fp.Rooms[entryRoom].Holds(at.X - side.X * 0.4f, at.Y - side.Y * 0.4f);
        float sideSign = Free(ChairAt(1)) ? 1 : Free(ChairAt(-1)) ? -1 : 0;
        Expect(entryRoom >= 0 && sideSign != 0, $"room for a chair beside the entrance {e.Door} (room {entryRoom})");
        if (sideSign == 0) return;
        var chairAt = ChairAt(sideSign);
        int turns = ((int)MathF.Round(MathF.Atan2(inward.X, inward.Y) / (MathF.PI / 2)) % 4 + 4) % 4;
        hotel.Furniture.Add(new FurniturePlan { Type = FurnitureType.Chair, Floor = floor, X = chairAt.X, Z = chairAt.Y, W = 0.46f, D = 0.48f, H = 0.9f, Turns = turns });

        float fy = hotel.FloorY(floor);
        var stand = new Vector2(e.X, e.Z) + inward * 0.55f + side * sideSign * (e.Width / 2 - 0.15f);
        if (!await im.EnterBeside(Me!, hotel, () => new Vector3(stand.X, fy + 0.05f, stand.Y)) || im.CurrentNode is not { } node)
        {
            Expect(false, "the player is inside the hotel");
            return;
        }
        Expect(Me!.Indoors && im.Current == hotel, $"the player is inside the hotel ({Me.InteriorKey})");
        await Seconds(0.5);

        await BehindWalls(im, hotel, node);
        await ChairByTheDoor(im, hotel, node, e, floor, chairAt, stand);
    }

    /// <summary>Puts the player at a plan point of the current interior, looking at a world point.</summary>
    private async Task StandAt(InteriorNode node, Vector3 plan, Vector3? lookAt)
    {
        var me = Me!;
        me.Velocity = Vector3.Zero;
        me.GlobalPosition = node.ToGlobal(plan + Vector3.Up * 0.05f);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await Until(() => me.IsOnFloor(), 2);
        if (lookAt is { } at) Look(me, at);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void Look(FootPlayer me, Vector3 at)
    {
        var eye = me.EarFrame.Origin;
        var to = at - eye;
        me.LookYaw = Mathf.Atan2(-to.X, -to.Z) - me.GlobalRotation.Y;
        me.LookPitch = Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length());
    }

    // ---- note 5: nothing behind a wall ------------------------------------------------------------------

    private async Task BehindWalls(InteriorManager im, InteriorLayout l, InteriorNode node)
    {
        int tried = 0;
        foreach (var type in new[] { FurnitureType.BarCounter, FurnitureType.ConDesk })
            for (int i = 0; i < l.Furniture.Count && tried < 3; i++)
            {
                var f = l.Furniture[i];
                if (f.Type != type || BehindAWall(l, f) is not { } behind) continue;
                tried++;
                float floorY = l.FloorY(f.Floor);
                var centre = node.ToGlobal(new Vector3(f.X, floorY + f.Lift + f.H / 2, f.Z));
                await StandAt(node, new Vector3(behind.X, floorY, behind.Y), centre);
                var me = Me!;
                bool wantBar = f.Type == FurnitureType.BarCounter;
                int found = Loot.LootService.NearestOf(me, l, node, t => t == f.Type, 1.8f);
                string prompt = Prompt(me);
                GD.Print($"{Log} {f.Type} #{i} from behind its wall at plan {behind} ({DistanceTo(f, behind):F2} m from it): picker {found}, prompt \"{prompt}\"");
                Expect(found != i, $"{f.Type} #{i} behind the wall, {DistanceTo(f, behind):F2} m away: the picker does not find it (found {found})");
                if (found == i) Rays(me, node, centre, l, f, behind);
                Expect(!prompt.Contains("Order") && !prompt.Contains("con desk"), $"and E offers nothing of it (\"{prompt}\")");
                if (wantBar) Expect(FurconInside.InteractionFor(me) == null, "the bar's own prompt is off behind the wall");

                // in front of it, facing it: found
                float a = f.Turns * MathF.PI / 2;
                float depth = f.Turns % 2 == 0 ? f.D : f.W;
                var front = new Vector2(f.X + MathF.Sin(a) * (depth / 2 + 0.7f), f.Z + MathF.Cos(a) * (depth / 2 + 0.7f));
                await StandAt(node, new Vector3(front.X, floorY, front.Y), centre);
                found = Loot.LootService.NearestOf(me, l, node, t => t == f.Type, 1.8f);
                prompt = Prompt(me);
                GD.Print($"{Log} {f.Type} #{i} from in front at plan {front}: picker {found}, prompt \"{prompt}\"");
                Expect(found == i, $"{f.Type} #{i} from in front: the picker finds it (found {found})");
                if (wantBar && FurconService.Instance is { State.On: true }) Expect(prompt.Contains("Order"), $"and the bar's prompt is up (\"{prompt}\")");
            }
        Expect(tried > 0, $"a bar counter or a con desk with a room behind its wall ({tried})");

        // through an open doorway (an arch) sight goes on into the next room; 1.5 m along the wall beside it, it does not
        int through = 0;
        var plan = l.Floors[0];
        foreach (var r in plan.Rooms)
            foreach (var o in r.Openings)
            {
                // an arch: a doorway that never has a leaf
                if (through >= 2 || o.Kind != OpeningKind.Arch || o.Other < 0 || o.Width < 0.9f || o.Top < 1.9f) continue;
                var (at, outward, along) = r.WallFrame(o);
                var stand = at - outward * 0.9f;
                var beyond = at + outward * 1.0f;
                var wall = at + along * (o.Width / 2 + 1.5f) + outward * 1.0f;
                if (InteriorNav.RoomAt(plan, stand) != plan.Rooms.IndexOf(r) || InteriorNav.RoomAt(plan, beyond) != o.Other
                    || InteriorNav.RoomAt(plan, wall) != o.Other || r.Openings.Any(w => w != o && r.WallFrame(w).At.DistanceTo(at + along * (o.Width / 2 + 1.5f)) < w.Width / 2 + 0.5f)
                    || l.Furniture.Any(f => f.Floor == 0 && (DistanceTo(f, stand) < 0.5f || DistanceTo(f, beyond) < 0.5f || DistanceTo(f, wall) < 0.5f))) continue;
                through++;
                float y = l.FloorY(0) + 1.2f;
                var target = node.ToGlobal(new Vector3(beyond.X, y, beyond.Y));
                await StandAt(node, new Vector3(stand.X, l.FloorY(0), stand.Y), target);
                bool seen = Items.InteractAim.Sees(Me!, target);
                bool hidden = !Items.InteractAim.Sees(Me!, node.ToGlobal(new Vector3(wall.X, y, wall.Y)));
                GD.Print(FormattableString.Invariant($"{Log} {o.Kind} {o.Width:F2} m wide at plan {at}: through it seen {seen}, beside it hidden {hidden}"));
                Expect(seen, $"through an open {o.Kind} into the next room, the eyes see");
                Expect(hidden, $"beside that {o.Kind}, through its wall, they do not");
            }
        Expect(through > 0, $"an open doorway between two rooms to look through ({through})");
    }

    /// <summary>What the line from the eyes to a piece meets, for a failure's log.</summary>
    private void Rays(FootPlayer me, InteriorNode node, Vector3 centre, InteriorLayout l, FurniturePlan f, Vector2 behind)
    {
        var space = me.GetWorld3D().DirectSpaceState;
        var from = me.EarFrame.Origin;
        var ex = new Godot.Collections.Array<Rid>(me.SelfExclude);
        for (int k = 0; k < 6; k++)
        {
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, centre, me.CollisionMask, ex));
            if (hit.Count == 0) { GD.Print($"{Log}   nothing more to the piece"); break; }
            var at = hit["position"].AsVector3();
            GD.Print(FormattableString.Invariant($"{Log}   hit {(hit["collider"].AsGodotObject() as Node)?.Name} at plan {node.ToLocal(at)}"));
            ex.Add(hit["rid"].AsRid());
        }
        var fp = l.Floors[f.Floor];
        int a = InteriorNav.RoomAt(fp, new Vector2(f.X, f.Z)), b = InteriorNav.RoomAt(fp, behind);
        GD.Print(FormattableString.Invariant($"{Log}   piece at {f.X:F2},{f.Z:F2} {f.W:F2}x{f.D:F2} turns {f.Turns}, room {a} {fp.Rooms[a].Type} {fp.Rooms[a].X0:F2}..{fp.Rooms[a].X1:F2} x {fp.Rooms[a].Z0:F2}..{fp.Rooms[a].Z1:F2} piece {fp.Rooms[a].Piece}, behind in room {b} {fp.Rooms[b].Type} {fp.Rooms[b].X0:F2}..{fp.Rooms[b].X1:F2} x {fp.Rooms[b].Z0:F2}..{fp.Rooms[b].Z1:F2} piece {fp.Rooms[b].Piece}"));
    }

    private static float DistanceTo(FurniturePlan f, Vector2 at)
    {
        float a = -f.Turns * Mathf.Pi / 2;
        var rel = new Vector2(at.X - f.X, at.Y - f.Z);
        var r = new Vector2(rel.X * Mathf.Cos(a) + rel.Y * Mathf.Sin(a), -rel.X * Mathf.Sin(a) + rel.Y * Mathf.Cos(a));
        float dx = Mathf.Max(0, Mathf.Abs(r.X) - f.W / 2), dz = Mathf.Max(0, Mathf.Abs(r.Y) - f.D / 2);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// A floor point in another room than <paramref name="f"/>'s, within 1.5 m of it, whose line to its middle crosses its room's wall where
    /// no opening is (a metre off any), with no furniture where one would stand; null when there is none.
    /// </summary>
    private static Vector2? BehindAWall(InteriorLayout l, FurniturePlan f)
    {
        var fp = l.Floors[f.Floor];
        int room = InteriorNav.RoomAt(fp, new Vector2(f.X, f.Z));
        if (room < 0) return null;
        var r = fp.Rooms[room];
        var mid = new Vector2(f.X, f.Z);
        for (float d = 0.5f; d <= 1.5f; d += 0.1f)
            for (int k = 0; k < 16; k++)
            {
                float ang = k * MathF.PI / 8;
                var q = mid + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * (Math.Max(f.W, f.D) / 2 + d);
                if (DistanceTo(f, q) > 1.5f || r.Holds(q.X, q.Y)) continue;
                int other = InteriorNav.RoomAt(fp, q);
                // well inside the other room: a body there stands clear of the wall (and of the room's own edge)
                if (other < 0 || other == room || !Inside(fp.Rooms[other], q, 0.45f) || r.Holds(q.X, q.Y)) continue;
                // the wall's crossing: where the line leaves the piece's room
                Vector2 cross = mid;
                for (float t = 0; t <= 1; t += 0.02f)
                {
                    var s = mid.Lerp(q, t);
                    if (!r.Holds(s.X, s.Y)) { cross = s; break; }
                }
                bool open = r.Openings.Any(o => r.WallFrame(o).At.DistanceTo(cross) < o.Width / 2 + 1.0f)
                    || fp.Rooms[other].Openings.Any(o => fp.Rooms[other].WallFrame(o).At.DistanceTo(cross) < o.Width / 2 + 1.0f);
                bool clear = l.Furniture.All(o => o.Floor != f.Floor || DistanceTo(o, q) > 0.45f);
                if (!open && !Between(cross, q, fp, other, room) && clear) return q;
            }
        return null;
    }

    /// <summary>A third room on the line from the wall's crossing to the point.</summary>
    private static bool Between(Vector2 cross, Vector2 q, FloorPlan fp, int other, int room)
    {
        for (float t = 0; t <= 1; t += 0.05f)
        {
            int at = InteriorNav.RoomAt(fp, cross.Lerp(q, t));
            if (at != other && at != room) return true;
        }
        return false;
    }

    private static bool Inside(RoomPlan r, Vector2 q, float m) =>
        r.Holds(q.X - m, q.Y) && r.Holds(q.X + m, q.Y) && r.Holds(q.X, q.Y - m) && r.Holds(q.X, q.Y + m);

    // ---- note 6: the chair beside the door --------------------------------------------------------------

    private async Task ChairByTheDoor(InteriorManager im, InteriorLayout l, InteriorNode node, EntrancePlan e, int floor, Vector2 chairAt, Vector2 stand)
    {
        float fy = l.FloorY(floor);
        var me = Me!;
        var chair = node.ToGlobal(new Vector3(chairAt.X, fy + 0.45f, chairAt.Y));
        var inward = new Vector2(e.InX, e.InZ).Normalized();
        var door = node.ToGlobal(new Vector3(e.X - inward.X * 0.05f, l.EntranceY(e) + 1.2f, e.Z - inward.Y * 0.05f));

        // looking at the chair
        await StandAt(node, new Vector3(stand.X, fy, stand.Y), chair);
        string prompt = Prompt(me);
        GD.Print($"{Log} at the way out {e.Door}, looking at the chair: \"{prompt}\" (at the exit {im.AtExit(me)}, a seat in reach {me.SitInReach() != null})");
        var feet = node.ToLocal(me.GlobalPosition);
        GD.Print(FormattableString.Invariant($"{Log} feet at plan {feet.X:F2},{feet.Y:F2},{feet.Z:F2}, chair at {chairAt.X:F2},{chairAt.Y:F2} ({new Vector2(feet.X - chairAt.X, feet.Z - chairAt.Y).Length():F2} m), on the floor {me.IsOnFloor()}, can emote {me.CanEmote}"));
        Expect(im.AtExit(me) && me.SitInReach() != null, "the player stands at the way out with the chair in reach");
        Expect(prompt == "Sit down", $"looking at the chair beside the door, E names the chair (\"{prompt}\")");
        me.TryInteract();
        Expect(await Until(() => me.Sitting, 2), "and E sits on it");
        if (me.Sitting) me.StandUpFromSeat();
        await Until(() => !me.Sitting, 2);

        // looking at the door
        await StandAt(node, new Vector3(stand.X, fy, stand.Y), door);
        prompt = Prompt(me);
        GD.Print($"{Log} looking at the door: \"{prompt}\"");
        Expect(prompt.Contains("door"), $"looking at the door, E names the door (\"{prompt}\")");

        // looking at the floor between the two, at neither: the door, as before (the way out comes first)
        await StandAt(node, new Vector3(stand.X, fy, stand.Y), null);
        Look(me, me.EarFrame.Origin + (me.EarFrame.Origin - chair) with { Y = 0 });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        prompt = Prompt(me);
        GD.Print($"{Log} looking away from the chair: \"{prompt}\"");
        Expect(prompt.Contains("door"), $"looking at neither, E is the door, as before (\"{prompt}\")");
    }
}
