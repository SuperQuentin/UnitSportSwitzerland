using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A <see cref="LiftHall"/> as parts: its floor with the carriers' strip in it, walls of two skins with their openings, frames, ceiling,
/// roof, doors standing open and lamps. The drive or the portal inside is the open station's own (<see cref="LiftStationParts"/>).
/// One design a kind of lift: a gondola's is a flat-roofed box of ribbed metal and glass, a cable car's concrete with timber over it
/// under a gable, a chairlift's timber under a gable. Pure.
/// </summary>
public static class LiftHallParts
{
    private const float Skin = 0.18f, Under = 0.6f;

    private static readonly Color Lining = new Color(0.66f, 0.66f, 0.64f).SrgbToLinear(), Roof = new Color(0.36f, 0.37f, 0.39f).SrgbToLinear(), Larch = new Color(0.47f, 0.33f, 0.21f).SrgbToLinear();

    private static Vector3 At(float right, float up, float y) => new(right, y, -up);

    public static void Build(LiftParts parts, LiftStationPlan plan, LiftHall hall, Func<float, float, float> ground)
    {
        float foot = float.MaxValue;
        for (int i = 0; i <= 6; i++)
            for (int k = 0; k <= 6; k++) foot = Math.Min(foot, ground(hall.Area.Right0 + hall.Area.Width * i / 6, hall.Area.Up0 + hall.Area.Depth * k / 6));
        foot = Math.Min(foot, 0) - Under;
        Floor(parts, plan, hall, foot);
        foreach (var wall in Enum.GetValues<LiftWall>()) Wall(parts, plan, hall, wall, foot);
        Frames(parts, hall);
        Top(parts, plan, hall);
        foreach (var door in hall.Openings.Where(o => o.Kind == LiftOpens.Door)) Leaves(parts, plan, hall, door);
        foreach (var lamp in hall.Lamps)
            Room(parts, LiftRoom.None, p => p.Box(At(lamp.Right, lamp.Up, lamp.Y), new Vector3(LiftHall.LampWide, 0.08f, LiftHall.LampLong), LiftSurface.Lamp, new Color(1f, 0.93f, 0.8f), false));
        Benches(parts, plan, hall);
        foreach (var door in hall.Doors.Where(d => d.Passage > 0)) Passage(parts, door, foot);
        foreach (var bay in hall.Ahead) Bay(parts, bay, ground);
    }

    /// <summary>A bay of the carriers' way through the rest of a large building: two walls from the ground up, and the ceiling as high as the cable needs.</summary>
    private static void Bay(LiftParts parts, in LiftBay bay, Func<float, float, float> ground)
    {
        var a = bay.Area;
        float foot = Math.Min(Math.Min(ground(a.Right0, a.Up0), ground(a.Right1, a.Up0)), Math.Min(ground(a.Right0, a.Up1), ground(a.Right1, a.Up1))) - Under;
        foreach (float x in new[] { a.Right0, a.Right1 - LiftHall.Thick })
            parts.Between(At(x, a.Up0, Math.Min(foot, bay.High - 1)), At(x + LiftHall.Thick, a.Up1, bay.High), LiftSurface.Concrete, LiftParts.Concrete);
        parts.Between(At(a.Right0, a.Up0, bay.High), At(a.Right1, a.Up1, bay.High + LiftHall.BayRoof), LiftSurface.Painted, Lining);
    }

    /// <summary>The way from a door through the rest of a large building: floor, two walls, a flat roof with lamps under it, and a frame at its end.</summary>
    private static void Passage(LiftParts parts, in LiftDoor door, float foot)
    {
        var s = door.Sill;
        float half = door.Width / 2, floor = s.Y, length = door.Passage;
        // across to the right of the way out, and back from the door
        void Piece(float a0, float a1, float b0, float b1, float y0, float y1, LiftSurface surface, Color colour, bool solid = true)
        {
            LiftSpot p = s.Moved(s.FaceUp * a0 - s.FaceRight * b0, -s.FaceRight * a0 - s.FaceUp * b0), q = s.Moved(s.FaceUp * a1 - s.FaceRight * b1, -s.FaceRight * a1 - s.FaceUp * b1);
            parts.Between(At(p.Right, p.Up, y0), At(q.Right, q.Up, y1), surface, colour, solid);
        }
        const float thick = LiftHall.Thick, high = LiftHall.PassageHigh;
        Piece(-half - thick, half + thick, 0, length, foot, floor, LiftSurface.Concrete, LiftParts.Concrete);
        foreach (float w in new[] { -half - thick, half }) Piece(w, w + thick, 0, length, floor, floor + high, LiftSurface.Painted, Lining);
        Piece(-half - thick, half + thick, 0, length, floor + high, floor + LiftHall.PassageTop, LiftSurface.Painted, Lining);
        for (float b = 1.5f; b < length; b += 4) Piece(-0.6f, 0.6f, b - 0.1f, b + 0.1f, floor + high - 0.07f, floor + high, LiftSurface.Lamp, new Color(1f, 0.93f, 0.8f), false);
        foreach (float w in new[] { -half, half - 0.12f }) Piece(w, w + 0.12f, -0.03f, 0.2f, floor, floor + high, LiftSurface.Painted, LiftParts.Accent, false);
        Piece(-half, half, -0.03f, 0.2f, floor + high - 0.12f, floor + high, LiftSurface.Painted, LiftParts.Accent, false);
    }

    /// <summary>What a part of the station is made of as a face of this room; outside the walls' inner skin, glass and lamps: none.</summary>
    public static LiftFinish Finish(this LiftHall hall, in LiftPart part)
    {
        if (part.Room != LiftRoom.None) return part.Room switch { LiftRoom.Floor => LiftFinish.Concrete, LiftRoom.Wall => LiftFinish.Paint, _ => LiftFinish.Ceiling };
        var at = part.Box.GetCenter();
        if (at.Y > hall.Ceiling || !hall.Area.Grown(-0.2f).Contains(at.X, -at.Z)) return LiftFinish.None;
        bool frame = !hall.Inside.Contains(at.X, -at.Z);
        return part.Surface switch
        {
            LiftSurface.None or LiftSurface.Glass or LiftSurface.Lamp => LiftFinish.None,
            LiftSurface.Concrete => LiftFinish.Concrete,
            LiftSurface.Timber => LiftFinish.Wood,
            LiftSurface.Rubber or LiftSurface.Belt => LiftFinish.Rubber,
            LiftSurface.Moulded or LiftSurface.Printed => LiftFinish.Plastic,
            LiftSurface.Padding => LiftFinish.Fabric,
            _ => frame ? LiftFinish.Frame : LiftFinish.Metal,
        };
    }

    /// <summary>Marks what is added as a face of the room.</summary>
    private static void Room(LiftParts parts, LiftRoom room, Action<LiftParts> add)
    {
        int from = parts.All.Count;
        add(parts);
        for (int i = from; i < parts.All.Count; i++) parts.All[i] = parts.All[i] with { Room = room };
    }

    // ---- the floor -------------------------------------------------------------------------------

    private static void Floor(LiftParts parts, LiftStationPlan plan, LiftHall hall, float foot)
    {
        const float lift = 0.03f;
        float top = plan.Lane == null ? hall.Floor + lift : hall.Floor;
        void Slab(LiftRect r, float y)
        {
            if (r.Width < 0.01f || r.Depth < 0.01f) return;
            Room(parts, LiftRoom.Floor, p => p.Between(At(r.Right0, r.Up0, foot), At(r.Right1, r.Up1, y), LiftSurface.Concrete, LiftParts.Concrete));
        }
        var a = hall.Inside;
        // out to the outer face at the carriers' way
        a = plan.Top ? a with { Up0 = hall.Area.Up0 } : a with { Up1 = hall.Area.Up1 };
        var strips = hall.Strips(plan);
        float right = a.Right0;
        foreach (var s in strips)
        {
            Slab(new LiftRect(right, a.Up0, s.Right0, a.Up1), top);
            Slab(s, lift);
            Slab(plan.Top ? new LiftRect(s.Right0, s.Up1, s.Right1, a.Up1) : new LiftRect(s.Right0, a.Up0, s.Right1, s.Up0), top);
            // its edge, in the colour of a platform's
            foreach (float x in new[] { s.Right0 - 0.06f, s.Right1 + 0.06f })
                parts.Between(At(x - 0.05f, s.Up0, top), At(x + 0.05f, s.Up1, top + 0.006f), LiftSurface.Painted, LiftParts.Yellow, false);
            right = s.Right1;
        }
        Slab(new LiftRect(right, a.Up0, a.Right1, a.Up1), top);
    }

    // ---- the walls -------------------------------------------------------------------------------

    private static void Wall(LiftParts parts, LiftStationPlan plan, LiftHall hall, LiftWall wall, float foot)
    {
        var (from, to, face, way) = hall.Of(wall, plan.Past);
        bool side = wall is LiftWall.Right or LiftWall.Left;
        if (!side) (from, to) = (from + Skin, to - Skin);   // the side walls' outer skin has the corners
        float inner = side ? Skin : LiftHall.Thick - Skin;   // and the lining none
        float eave = hall.Ceiling + 0.35f;
        var mine = hall.Openings.Where(o => o.Wall == wall).ToList();

        // a piece of the wall between two depths from its outer face, positive inwards
        void Piece(float a, float b, float y0, float y1, float d0, float d1, LiftSurface surface, Color colour, bool solid, int? along = null, LiftRoom room = LiftRoom.None)
        {
            if (b - a < 0.005f || y1 - y0 < 0.005f) return;
            float c0 = face - way * d0, c1 = face - way * d1;
            int first = parts.All.Count;
            if (side) parts.Between(At(c0, a, y0), At(c1, b, y1), surface, colour, solid);
            else parts.Between(At(a, c0, y0), At(b, c1, y1), surface, colour, solid);
            if (parts.All.Count > first) parts.All[^1] = parts.All[^1] with { Along = along, Room = room };
        }

        // what is left between the openings: column by column of one and the same set of them
        var cuts = mine.SelectMany(o => new[] { o.From, o.To }).Append(from).Append(to).Where(c => c >= from && c <= to).Distinct().Order().ToList();
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            float a = cuts[i], b = cuts[i + 1], y = foot;
            foreach (var o in mine.Where(o => o.From < (a + b) / 2 && o.To > (a + b) / 2).OrderBy(o => o.Y0).Append(new LiftOpening(wall, a, b, eave, eave, LiftOpens.Window)))
            {
                if (o.Y0 > y) Solid(a, b, y, o.Y0);
                y = o.Y1;
            }
        }
        void Solid(float a, float b, float y0, float y1)
        {
            foreach (var (low, high, surface, colour, along) in Skins(plan, hall))
                Piece(a, b, Math.Max(y0, low), Math.Min(y1, high), 0, Skin, surface, colour, true, along);
            Piece(Math.Max(a, from + inner), Math.Min(b, to - inner), Math.Max(y0, hall.Floor), Math.Min(y1, hall.Ceiling), Skin, LiftHall.Thick, LiftSurface.Painted, Lining, true, null, LiftRoom.Wall);
        }

        foreach (var o in mine)
        {
            const float frame = 0.07f, proud = -0.02f;
            var colour = o.Kind == LiftOpens.Mouth ? LiftParts.Accent : LiftParts.Dark;
            float wide = o.Kind == LiftOpens.Mouth ? 0.18f : frame;
            // its frame, in two halves: the outer face's and the room's
            foreach (var (d0, d1) in new[] { (proud, Skin), (Skin, LiftHall.Thick + 0.02f) })
            {
                Piece(o.From, o.From + wide, o.Y0, o.Y1, d0, d1, LiftSurface.Painted, colour, false);
                Piece(o.To - wide, o.To, o.Y0, o.Y1, d0, d1, LiftSurface.Painted, colour, false);
                Piece(o.From + wide, o.To - wide, o.Y1 - wide, o.Y1, d0, d1, LiftSurface.Painted, colour, false);
                if (o.Kind == LiftOpens.Window) Piece(o.From + wide, o.To - wide, o.Y0, o.Y0 + wide, d0 < 0 ? d0 - 0.03f : d0, d1, LiftSurface.Painted, colour, false);
            }
            if (o.Kind != LiftOpens.Window) continue;
            Piece(o.From, o.To, o.Y0, o.Y1, 0.10f, 0.13f, LiftSurface.Glass, LiftParts.Pane, true);
            int panes = Math.Max(1, (int)MathF.Round((o.To - o.From) / 1.5f));
            for (int i = 1; i < panes; i++)
            {
                float m = o.From + (o.To - o.From) * i / panes;
                Piece(m - 0.03f, m + 0.03f, o.Y0 + wide, o.Y1 - wide, 0.05f, 0.18f, LiftSurface.Painted, colour, false);
            }
        }
    }

    /// <summary>The outer skin from the ground up: what it is of, and which way its ribs or boards run.</summary>
    private static (float Low, float High, LiftSurface Surface, Color Colour, int? Along)[] Skins(LiftStationPlan plan, LiftHall hall)
    {
        float plinth = hall.Floor + 0.45f, top = hall.Ceiling + 0.35f, livery = top - 0.5f;
        return plan.Line.Kind switch
        {
            RopewayKind.CableCar => [(-1000, hall.Floor + 3.4f, LiftSurface.Concrete, LiftParts.Concrete, null), (hall.Floor + 3.4f, top, LiftSurface.Timber, Larch, 1)],
            RopewayKind.Chair => [(-1000, plinth, LiftSurface.Concrete, LiftParts.Concrete, null), (plinth, top, LiftSurface.Timber, Larch, 1)],
            _ => [(-1000, plinth, LiftSurface.Concrete, LiftParts.Concrete, null), (plinth, livery, LiftSurface.Cladding, LiftParts.Cover, 1), (livery, top, LiftSurface.Painted, LiftStationParts.Livery(plan.Line), null)],
        };
    }

    // ---- what holds it up ------------------------------------------------------------------------

    private static void Frames(LiftParts parts, LiftHall hall)
    {
        var a = hall.Inside;
        const float wide = 0.28f, deep = LiftHall.ColumnDeep;
        foreach (float up in hall.Frames)
        {
            foreach (var (x, s) in new[] { (a.Right0, 1), (a.Right1, -1) })
                parts.Between(At(x, up - deep / 2, hall.Floor), At(x + s * wide, up + deep / 2, hall.Ceiling), LiftSurface.Painted, LiftParts.Steel);
            parts.Between(At(a.Right0 + wide, up - deep / 2 + 0.02f, hall.Ceiling - LiftHall.BeamDeep), At(a.Right1 - wide, up + deep / 2 - 0.02f, hall.Ceiling), LiftSurface.Painted, LiftParts.Steel, false);
        }
    }

    private static void Top(LiftParts parts, LiftStationPlan plan, LiftHall hall)
    {
        var a = hall.Area;
        var (right, up) = a.Centre;
        float y = hall.Ceiling, eave = y + 0.35f;
        Room(parts, LiftRoom.Ceiling, p => p.Between(At(hall.Inside.Right0, hall.Inside.Up0, y), At(hall.Inside.Right1, hall.Inside.Up1, y + 0.3f), LiftSurface.Painted, Lining));
        if (plan.Line.Kind == RopewayKind.Gondola)
        {
            // flat, its edge standing out over the walls
            parts.Box(At(right, up, eave + 0.14f), new Vector3(a.Width + 1.4f, 0.28f, a.Depth + 1.4f), LiftSurface.Painted, Roof);
            parts.Box(At(right, up, eave + 0.33f), new Vector3(a.Width + 0.9f, 0.1f, a.Depth + 0.9f), LiftSurface.Cladding, Roof, false);
            return;
        }
        // a gable along the line, its sheet over the eaves all round
        float high = LiftHall.Gable(a);
        parts.Box(At(right, up, eave + 0.08f), new Vector3(a.Width + 1.6f, 0.16f, a.Depth + 1.6f), LiftSurface.Timber, Larch);
        parts.Frustum(At(right, up, eave + 0.16f + high / 2), new Vector3(a.Width, high, a.Depth - 0.1f), new Vector2(a.Width / 2 - 0.02f, 0), LiftSurface.Timber, Larch);
        float slope = MathF.Atan2(high, a.Width / 2), run = MathF.Sqrt(high * high + a.Width * a.Width / 4) + 1f;
        foreach (float s in new[] { -1f, 1f })
        {
            // each half from the ridge down past the eave
            var down = new Vector3(s * MathF.Cos(slope), -MathF.Sin(slope), 0);
            var n = new Vector3(s * MathF.Sin(slope), MathF.Cos(slope), 0);
            var at = At(right, up, eave + 0.16f + high) + down * (run / 2) + n * 0.09f;
            parts.All.Add(new LiftPart(LiftShape.Box, new Transform3D(new Basis(down * s, n, Vector3.Back), at),
                new Vector3(run, 0.14f, a.Depth + 1.8f), LiftSurface.Cladding, Roof, true) { Along = 0 });
        }
    }

    // ---- what people use -------------------------------------------------------------------------

    /// <summary>A door's two glass leaves, slid open along the inside of its wall, and the small roof over it outside.</summary>
    private static void Leaves(LiftParts parts, LiftStationPlan plan, LiftHall hall, LiftOpening door)
    {
        var (_, _, face, way) = hall.Of(door.Wall, plan.Past);
        bool side = door.Wall is LiftWall.Right or LiftWall.Left;
        float mid = (door.From + door.To) / 2, wide = (door.To - door.From) / 2;
        void Piece(float a, float b, float y0, float y1, float d0, float d1, LiftSurface surface, Color colour, bool solid = false)
        {
            float c0 = face - way * d0, c1 = face - way * d1;
            if (side) parts.Between(At(c0, a, y0), At(c1, b, y1), surface, colour, solid);
            else parts.Between(At(a, c0, y0), At(b, c1, y1), surface, colour, solid);
        }
        const float d = LiftHall.Thick + 0.06f, edge = 0.06f;
        float top = door.Y1 - 0.05f;
        foreach (float s in new[] { -1f, 1f })
        {
            // a hand's breadth of each still shows in the doorway
            float a = mid + s * (wide - 0.12f), b = a + s * wide;
            Piece(Math.Min(a, b) + edge, Math.Max(a, b) - edge, door.Y0 + edge, top - edge, d + 0.012f, d + 0.028f, LiftSurface.Glass, LiftParts.Pane);
            foreach (float x in new[] { Math.Min(a, b), Math.Max(a, b) - edge }) Piece(x, x + edge, door.Y0 + 0.01f, top, d, d + 0.04f, LiftSurface.Painted, LiftParts.Dark);
            Piece(Math.Min(a, b), Math.Max(a, b), door.Y0 + 0.01f, door.Y0 + 0.01f + edge, d, d + 0.04f, LiftSurface.Painted, LiftParts.Dark);
            Piece(Math.Min(a, b), Math.Max(a, b), top - edge, top, d, d + 0.04f, LiftSurface.Painted, LiftParts.Dark);
        }
        Piece(mid - 2 * wide, mid + 2 * wide, top, top + 0.14f, LiftHall.Thick, LiftHall.Thick + 0.16f, LiftSurface.Painted, LiftParts.Steel);   // the rail they hang on
        if (hall.Doors.Any(d => d.Passage > 0 && Math.Abs((side ? d.Sill.Up : d.Sill.Right) - mid) < 0.1f && (side ? d.Sill.FaceRight : d.Sill.FaceUp) == way)) return;   // the passage's own roof
        Piece(mid - wide - 0.5f, mid + wide + 0.5f, door.Y1 + 0.08f, door.Y1 + 0.2f, -1.5f, 0.02f, LiftSurface.Painted, LiftStationParts.Livery(plan.Line), true);
    }

    /// <summary>Benches along a side wall, where neither a door nor the way to the platform is.</summary>
    private static void Benches(LiftParts parts, LiftStationPlan plan, LiftHall hall)
    {
        var a = hall.Inside;
        for (int i = 0; i + 1 < hall.Frames.Count; i++)
            foreach (var (x, s, wall) in new[] { (a.Right0, 1, LiftWall.Left), (a.Right1, -1, LiftWall.Right) })
            {
                float up = (hall.Frames[i] + hall.Frames[i + 1]) / 2;
                var r = LiftRect.Between(x + s * 0.05f, up - 0.9f, x + s * 0.5f, up + 0.9f);
                var free = r.Grown(0.9f);
                if (plan.Bounds.Overlaps(free) || plan.Booth.Area.Overlaps(free) || plan.Queue is { } q && q.Area.Overlaps(free) || LiftStationParts.Swept(plan, r)
                    || hall.Openings.Any(o => o.Wall == wall && o.Kind == LiftOpens.Door && o.From < free.Up1 && o.To > free.Up0)) continue;
                parts.Between(At(r.Right0, r.Up0, hall.Floor + 0.40f), At(r.Right1, r.Up1, hall.Floor + 0.45f), LiftSurface.Timber, Larch);
                foreach (float e in new[] { r.Up0 + 0.2f, r.Up1 - 0.2f })
                    parts.Between(At(r.Right0 + 0.04f, e - 0.03f, hall.Floor), At(r.Right1 - 0.04f, e + 0.03f, hall.Floor + 0.40f), LiftSurface.Painted, LiftParts.Dark, false);
            }
    }
}
