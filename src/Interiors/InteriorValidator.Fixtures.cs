namespace UnitSport.Interiors;

/// <summary>
/// The fixture rule of the convention's buildings (#2342, step 4): <b>a piece that is used from its front stands with its back to a real wall and its front to free floor</b>.
/// For every such piece: its back within 0.15 m of the wall behind it, not in front of a doorway, a window opening (but a hatch's counter, which must stand at one) or the stairs; the
/// floor it is used from (<see cref="Use"/> m deep, as wide as the piece) inside the room and clear of every other piece but the chair of someone using it. A bunk has a way in:
/// 0.7 m of free floor along one long side of it. Only <see cref="InteriorGenerator.IsCon"/> plans are held to it: <see cref="InteriorValidator.Validate"/> asks it of them alone.
/// </summary>
public static partial class InteriorValidator
{
    /// <summary>How far in front of a fixture the floor must be free, m; null for a piece that is not used from its front.</summary>
    public static float? Use(FurnitureType t) => t switch
    {
        FurnitureType.Toilet or FurnitureType.Urinal or FurnitureType.Sink => 0.6f,
        FurnitureType.SinkRow => 0.7f,
        FurnitureType.Counter or FurnitureType.ShopCounter or FurnitureType.CookLine => 0.9f,
        FurnitureType.ConDesk => 1.0f,
        FurnitureType.ServingCounter => 1.2f,
        FurnitureType.Fridge or FurnitureType.Stove => 0.8f,
        FurnitureType.Wardrobe or FurnitureType.Bookcase or FurnitureType.Desk or FurnitureType.Bed => 0.7f,
        _ => null,
    };

    /// <summary>The way into a bunk: free floor this wide along one long side, m.</summary>
    public const float BunkWayIn = 0.7f;

    /// <summary>The fixture rule's errors for a plan (see the class).</summary>
    public static List<string> Fixtures(InteriorLayout l)
    {
        var errors = new List<string>();
        foreach (var group in l.Furniture.GroupBy(p => p.Floor))
        {
            if (group.Key < 0 || group.Key >= l.Floors.Count) continue;
            var floor = l.Floors[group.Key];
            // what stands on the floor and in the way: not a rug or paint, and not a chair (someone using a fixture sits at it)
            var solids = group.Where(p => p.H > 0.05f && p.Lift < 0.5f && p.Type is not (FurnitureType.Rug or FurnitureType.Confetti or FurnitureType.FloorMarking
                or FurnitureType.GrabRail or FurnitureType.HandDryer or FurnitureType.WallSconce or FurnitureType.Mirror or FurnitureType.CoatHook or FurnitureType.Whiteboard
                or FurnitureType.WcSignWomen or FurnitureType.WcSignMen or FurnitureType.WcSignAll or FurnitureType.WcSignAccessible or FurnitureType.PosterFrame
                or FurnitureType.SafetySign or FurnitureType.Banner or FurnitureType.ExitSign)).ToList();
            foreach (var p in group)
            {
                var room = floor.Rooms.FirstOrDefault(r => p.X > r.X0 && p.X < r.X1 && p.Z > r.Z0 && p.Z < r.Z1);
                if (room == null) continue;
                if (p.Type == FurnitureType.BunkBed) { Bunk(l, group.Key, room, p, solids, errors); continue; }
                if (Use(p.Type) is not { } use || room.Type == RoomType.DealersHall) continue;
                if (p.Type == FurnitureType.Desk && p.Lift > 0) continue;
                Fixture(l, group.Key, floor, room, p, use, solids, errors);
            }
            foreach (var p in solids)
                foreach (var fl in floor.AllFlights())
                    if (!fl.Ramp && Rect(p).Overlaps(fl.Area(), 0.02f)) errors.Add($"{p.Type} on floor {group.Key} stands on a flight of stairs");
        }
        return errors;
    }

    private static RectPlan Rect(FurniturePlan p)
    {
        bool odd = p.Turns % 2 != 0;
        float w = (odd ? p.D : p.W) / 2, d = (odd ? p.W : p.D) / 2;
        return new RectPlan(p.X - w, p.Z - d, p.X + w, p.Z + d);
    }

    private static void Fixture(InteriorLayout l, int f, FloorPlan floor, RoomPlan room, FurniturePlan p, float use, List<FurniturePlan> solids, List<string> errors)
    {
        int t = p.Turns & 3;
        // its back is on the wall opposite the way it faces: facing +Z (0) the Z0 wall, +X (1) the X0 wall, -Z (2) the Z1 wall, -X (3) the X1 wall
        float back = t switch { 0 => p.Z - p.D / 2 - room.Z0, 1 => p.X - p.D / 2 - room.X0, 2 => room.Z1 - (p.Z + p.D / 2), _ => room.X1 - (p.X + p.D / 2) };
        string at = FormattableString.Invariant($"{p.Type} at {p.X:F1}, {p.Z:F1} on floor {f} ({room.Type})");
        if (back > 0.15f || back < -0.02f) errors.Add($"{at} is {back:F2} m from the wall behind it");
        Side wall = t switch { 0 => Side.Front, 1 => Side.Left, 2 => Side.Back, _ => Side.Right };
        float along = t % 2 == 0 ? p.X : p.Z;
        bool hatch = false;
        foreach (var o in room.Openings.Where(o => o.Side == wall && o.Edge == null && Math.Abs(o.Center - along) < (o.Width + p.W) / 2 - 0.01f))
        {
            if (o.Kind == OpeningKind.Window && o.Open) { hatch = true; continue; }
            if (o.Kind is OpeningKind.Door or OpeningKind.Arch or OpeningKind.Entry) errors.Add($"{at} stands in front of a doorway");
        }
        if (p.Type == FurnitureType.ServingCounter && !hatch) errors.Add($"{at} is not at a hatch");
        // the floor it is used from
        var (fx, fz) = (MathF.Sin(t * MathF.PI / 2), MathF.Cos(t * MathF.PI / 2));
        var rect = Rect(p);
        var front = t % 2 == 0
            ? new RectPlan(p.X - p.W / 2, fz > 0 ? rect.Z1 : rect.Z0 - use, p.X + p.W / 2, fz > 0 ? rect.Z1 + use : rect.Z0)
            : new RectPlan(fx > 0 ? rect.X1 : rect.X0 - use, p.Z - p.W / 2, fx > 0 ? rect.X1 + use : rect.X0, p.Z + p.W / 2);
        if (front.X0 < room.X0 - 0.01f || front.X1 > room.X1 + 0.01f || front.Z0 < room.Z0 - 0.01f || front.Z1 > room.Z1 + 0.01f)
            errors.Add($"{at} has under {use:F1} m of room in front of it");
        foreach (var q in solids)
            if (q != p && q.Type != FurnitureType.ConChair && Rect(q).Overlaps(front, 0.02f))
                errors.Add($"{at} has a {q.Type} in the {use:F1} m before it");
    }

    private static void Bunk(InteriorLayout l, int f, RoomPlan room, FurniturePlan p, List<FurniturePlan> solids, List<string> errors)
    {
        var rect = Rect(p);
        // the long sides: the bunk is the piece's W across and D long, so along Z when it is turned an even number of times
        bool alongZ = p.Turns % 2 == 0;
        foreach (float s in new[] { -1f, 1f })
        {
            var strip = alongZ
                ? new RectPlan(s < 0 ? rect.X0 - BunkWayIn : rect.X1, rect.Z0, s < 0 ? rect.X0 : rect.X1 + BunkWayIn, rect.Z1)
                : new RectPlan(rect.X0, s < 0 ? rect.Z0 - BunkWayIn : rect.Z1, rect.X1, s < 0 ? rect.Z0 : rect.Z1 + BunkWayIn);
            bool inside = strip.X0 >= room.X0 - 0.01f && strip.X1 <= room.X1 + 0.01f && strip.Z0 >= room.Z0 - 0.01f && strip.Z1 <= room.Z1 + 0.01f;
            if (inside && !solids.Any(q => q != p && Rect(q).Overlaps(strip, 0.02f))) return;
        }
        errors.Add(FormattableString.Invariant($"BunkBed at {p.X:F1}, {p.Z:F1} on floor {f} has no {BunkWayIn:F1} m way in on either long side"));
    }
}
