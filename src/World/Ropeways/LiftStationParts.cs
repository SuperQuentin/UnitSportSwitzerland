using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.World.Ropeways;

/// <summary>
/// An open-air station (#3383, R3) as parts, from its <see cref="LiftStationPlan"/>: the platform on its foot, ways up to it
/// from the ground, the drive over the bull wheel on its columns (a cable car: a portal over both tracks), railings, the
/// queue's rails and the control cabin. In the plan's frame in Godot's axes (<c>x</c> right, <c>y</c> up from the station's
/// ground, <c>-z</c> up the line). Gates, carpet, boards and whatever moves are not here. Pure: Godot maths only.
/// </summary>
public static class LiftStationParts
{
    /// <summary>One falls further than this from an edge with a railing, m.</summary>
    private const float Fall = 0.5f;
    /// <summary>How far under the ground a foot goes, m: the terrain drawn is not the one asked to the centimetre.</summary>
    private const float Under = 0.6f;

    /// <param name="ground">The terrain at a place of the frame (right, up), m above the station's ground.</param>
    /// <param name="covered">Inside a building: the platform and the drive alone. The game's own hall round them (R6) where the plan has one.</param>
    public static List<LiftPart> Build(LiftStationPlan plan, Func<float, float, float> ground, bool covered = false)
    {
        var parts = new LiftParts();
        var walks = covered ? [] : plan.Walks(ground);   // a hall has its own doors
        if (plan.Hall is { } hall)
        {
            LiftHallParts.Build(parts, plan, hall, ground);
            foreach (var walk in plan.Walks(ground))
                if (walk.Leads) Deck(parts, plan, walk, ground);
        }
        else if (plan.Graded) Platform(parts, plan, walks, ground);
        if (plan.Line.Shuttle) Portal(parts, plan, ground, covered);
        else if (plan.Line.Kind is RopewayKind.TBar or RopewayKind.RopeTow) Mast(parts, plan, ground);
        else Drive(parts, plan, ground);
        Booth(parts, plan, ground);
        if (plan.Queue is { } queue && plan.Lane == null && walks.Count > 0 && walks[0].Leads) Rails(parts, plan, queue, walks[0]);
        if (plan.Hall is { } room)
            for (int i = 0; i < parts.All.Count; i++) parts.All[i] = parts.All[i] with { Finish = room.Finish(parts.All[i]) };
        return parts.All;
    }

    private static Vector3 At(float right, float up, float y) => new(right, y, -up);

    /// <summary>The colour a line wears.</summary>
    public static Color Livery(RopewayLine line) => LiftParts.Liveries[(int)((ulong)line.Key % (ulong)LiftParts.Liveries.Length)];

    /// <summary>The lowest terrain under a rectangle.</summary>
    private static float Lowest(LiftRect r, Func<float, float, float> ground)
    {
        float low = float.MaxValue;
        for (int i = 0; i <= 4; i++)
            for (int k = 0; k <= 4; k++)
                low = Math.Min(low, ground(r.Right0 + r.Width * i / 4, r.Up0 + r.Depth * k / 4));
        return low;
    }

    private static void Slab(LiftParts parts, LiftRect r, float top, Func<float, float, float> ground)
    {
        if (r.Width < 0.01f || r.Depth < 0.01f) return;
        float foot = Math.Min(top - 0.3f, Lowest(r, ground) - Under);
        parts.Between(At(r.Right0, r.Up0, foot), At(r.Right1, r.Up1, top), LiftSurface.Concrete, LiftParts.Concrete);
    }

    // ---- the platform --------------------------------------------------------------------------

    private static void Platform(LiftParts parts, LiftStationPlan plan, List<LiftWalk> walks, Func<float, float, float> ground)
    {
        var b = plan.Bounds;
        const float lift = 0.03f;   // over ground as high as the platform, which would flicker through it
        bool island = plan.Line.Shuttle && plan.Line.Island;
        bool aside = plan.Line.Served(plan.Top) != null;   // people on one track's outer side alone
        if (aside && plan.Lane is { } strip)
        {
            Slab(parts, strip, lift, ground);
            Slab(parts, b, plan.Floor, ground);
        }
        else if (island && plan.Lane is { } both)
        {
            // the platform between the cabins' two strips
            Slab(parts, both with { Right1 = b.Right0 }, lift, ground);
            Slab(parts, both with { Right0 = b.Right1 }, lift, ground);
            Slab(parts, b, plan.Floor, ground);
        }
        else if (plan.Lane is { } lane)
        {
            // the carriers' strip lies lower: their floor passes level with the platform's. It is open towards the line
            Slab(parts, lane, lift, ground);
            Slab(parts, b with { Right1 = lane.Right0 }, plan.Floor, ground);
            Slab(parts, b with { Right0 = lane.Right1 }, plan.Floor, ground);
            Slab(parts, plan.Top ? new LiftRect(lane.Right0, lane.Up1, lane.Right1, b.Up1) : new LiftRect(lane.Right0, b.Up0, lane.Right1, lane.Up0), plan.Floor, ground);
        }
        else Slab(parts, b, plan.Floor + lift, ground);

        // the ways off it: none over a drop, where the railing goes on
        float top = plan.Lane == null ? plan.Floor + lift : plan.Floor;
        var ways = new List<LiftRect>();
        foreach (var walk in walks)
        {
            if (!walk.Leads) continue;
            Deck(parts, plan, walk, ground);
            LiftSpot one = walk.At(0, -walk.Width / 2), other = walk.At(0, walk.Width / 2);
            ways.Add(LiftRect.Between(one.Right, one.Up, other.Right, other.Up).Grown(0.05f));
        }

        // a railing wherever one would fall further than a step down; the carriers' side stays open
        Railing(parts, plan, ground, ways, top, b.Right0, b.Up0, b.Right0, b.Up1);
        Railing(parts, plan, ground, ways, top, b.Right1, b.Up0, b.Right1, b.Up1);
        Railing(parts, plan, ground, ways, top, b.Right0, b.Up0, b.Right1, b.Up0);
        Railing(parts, plan, ground, ways, top, b.Right0, b.Up1, b.Right1, b.Up1);
    }

    /// <summary>
    /// A way's deck where it is above the ground: its top in one piece as far as its slope is one, under it a retaining wall down into the
    /// ground metre by metre, steps where it is steep, and a railing where one would fall.
    /// </summary>
    private static void Deck(LiftParts parts, LiftStationPlan plan, LiftWalk walk, Func<float, float, float> ground)
    {
        var places = walk.Places;
        var along = new Vector3(walk.Start.FaceRight, 0, -walk.Start.FaceUp);
        const float over = 0.02f;   // over the ground it comes down to
        for (int i = 0; i < walk.Decked.Count; i++)
        {
            if (!walk.Decked[i]) continue;
            int k = i + 1;
            float slope = places[i].Y - places[k].Y;
            while (k < walk.Decked.Count && walk.Decked[k] && Math.Abs(places[k].Y - places[k + 1].Y - slope) < 0.005f) k++;
            float drop = places[i].Y - places[k].Y, length = places[k].S - places[i].S;
            var from = walk.At(places[i].S);
            var to = walk.At(places[k].S);
            Vector3 a = At(from.Right, from.Up, places[i].Y + over), b = At(to.Right, to.Up, places[k].Y + over);
            bool steps = slope > (LiftWalk.Steep + LiftWalk.Snow) / 2;
            if (steps)
            {
                // steps to see, a slope to walk on
                int n = Math.Max(1, (int)MathF.Ceiling(drop / 0.17f));
                parts.All.Add(new LiftPart(LiftShape.Ramp, new Transform3D(new Basis(Vector3.Up.Cross(along), Vector3.Up, along), (a + b) / 2), new Vector3(walk.Width, drop, length), LiftSurface.None, default, true));
                for (int step = 0; step < n; step++)
                {
                    LiftSpot p = walk.At(places[i].S + length * step / n, -walk.Width / 2), q = walk.At(places[i].S + length * (step + 1) / n, walk.Width / 2);
                    parts.Between(At(p.Right, p.Up, b.Y - 0.05f), At(q.Right, q.Up, a.Y - drop * (step + 1) / n), LiftSurface.Concrete, LiftParts.Concrete, false);
                }
            }
            else if (drop > 0.01f) parts.Ramp(a, along, walk.Width, drop, length, LiftSurface.Concrete, LiftParts.Concrete);
            else if (drop < -0.01f) parts.Ramp(b, -along, walk.Width, -drop, length, LiftSurface.Concrete, LiftParts.Concrete);
            // its wall, as deep as the ground beside it goes
            for (int m = i; m < k; m++)
            {
                LiftSpot p = walk.At(places[m].S, -walk.Width / 2), q = walk.At(places[m + 1].S, walk.Width / 2);
                float foot = Math.Min(places[m].Low, places[m + 1].Low) - Under;
                parts.Between(At(p.Right, p.Up, foot), At(q.Right, q.Up, Math.Max(foot + 0.1f, Math.Min(a.Y, b.Y))), LiftSurface.Concrete, LiftParts.Concrete);
                foreach (float s in new[] { -1f, 1f })
                {
                    LiftSpot e = walk.At(places[m].S, s * (walk.Width / 2 - 0.06f)), f = walk.At(places[m + 1].S, s * (walk.Width / 2 - 0.06f)), beside = walk.At(places[m].S + 0.5f, s * (walk.Width / 2 + 0.7f));
                    if ((places[m].Y + places[m + 1].Y) / 2 - ground(beside.Right, beside.Up) < Fall || Swept(plan, LiftRect.Between(e.Right, e.Up, f.Right, f.Up).Grown(0.1f))) continue;
                    // (over the platform's own edge the way has not begun)
                    if (plan.Bounds.Contains(beside.Right, beside.Up)) continue;
                    Rail(parts, At(e.Right, e.Up, places[m].Y + over), At(f.Right, f.Up, places[m + 1].Y + over));
                }
            }
            i = k - 1;
        }
    }

    /// <summary>A length of railing between two feet: posts, two bars, and one thin wall for bodies, for a bar between two posts stops nobody.</summary>
    private static void Rail(LiftParts parts, Vector3 a, Vector3 b, float height = 1.1f)
    {
        parts.Post(a, height, 0.03f, LiftSurface.Galvanised, LiftParts.Steel, false);
        parts.Post(b, height, 0.03f, LiftSurface.Galvanised, LiftParts.Steel, false);
        parts.Bar(a + Vector3.Up * height, b + Vector3.Up * height, 0.03f, LiftSurface.Galvanised, LiftParts.Steel);
        parts.Bar(a + Vector3.Up * height * 0.55f, b + Vector3.Up * height * 0.55f, 0.02f, LiftSurface.Galvanised, LiftParts.Steel);
        var size = (b - a).Abs() + new Vector3(0, height, 0);
        parts.All.Add(new LiftPart(LiftShape.Box, new Transform3D(Basis.Identity, (a + b) / 2 + Vector3.Up * height / 2), size with { X = Math.Max(size.X, 0.06f), Z = Math.Max(size.Z, 0.06f) }, LiftSurface.None, default, true));
    }

    private static void Railing(LiftParts parts, LiftStationPlan plan, Func<float, float, float> ground, List<LiftRect> ways, float top,
        float right0, float up0, float right1, float up1)
    {
        float length = Math.Abs(right1 - right0) + Math.Abs(up1 - up0);
        int n = Math.Max(1, (int)Math.Round(length / 1.5f));
        float dr = (right1 - right0) / n, du = (up1 - up0) / n;
        bool side = dr == 0;
        float inward = side ? (right0 < plan.Bounds.Centre.Right ? 1 : -1) : (up0 < plan.Bounds.Centre.Up ? 1 : -1);
        for (int i = 0; i < n; i++)
        {
            float ra = right0 + dr * i, ua = up0 + du * i, rb = ra + dr, ub = ua + du, rm = (ra + rb) / 2, um = (ua + ub) / 2;
            float outR = side ? -inward : 0, outU = side ? 0 : -inward;
            if (top - ground(rm + outR * 0.8f, um + outU * 0.8f) < Fall) continue;
            var span = LiftRect.Between(ra, ua, rb, ub).Grown(0.02f);
            if (ways.Exists(w => w.Overlaps(span)) || Swept(plan, span.Grown(0.1f)) || plan.Booth.Area.Overlaps(span)) continue;
            float r = side ? inward * 0.06f : 0, u = side ? 0 : inward * 0.06f;
            Rail(parts, At(ra + r, ua + u, top), At(rb + r, ub + u, top));
        }
    }

    /// <summary>Whether a carrier or its riders pass over a rectangle of the station.</summary>
    public static bool Swept(LiftStationPlan plan, in LiftRect r)
    {
        float half = plan.HalfWidth, side = plan.Line.Side, wheel = plan.WheelRadius;
        float end = plan.Line.Shuttle ? plan.Reach : wheel + half;   // past the end; the other way the line goes on
        var way = plan.Top ? new LiftRect(-side - half, -1000, half, end) : new LiftRect(-side - half, -end, half, 1000);
        if (!way.Overlaps(r)) return false;
        // between the two ways nothing passes: the drive's columns stand there
        var island = plan.Top ? new LiftRect(-side + half, -1000, -half, Math.Max(0, wheel - half)) : new LiftRect(-side + half, Math.Min(0, half - wheel), -half, 1000);
        return !(r.Right0 >= island.Right0 && r.Right1 <= island.Right1 && r.Up0 >= island.Up0 && r.Up1 <= island.Up1);
    }

    // ---- what carries the cable ------------------------------------------------------------------

    /// <summary>
    /// A gondola's or a chairlift's drive over the wheel and the carriers' slow way, after the usual detachable station: a faceted
    /// cover (a belly drawn in below, an upright band in the line's colour with a strip of windows, a roof drawn in above, a seam
    /// every panel), its long edges rounded, its pipes and rails open to below, on two round columns between the ways. The wheel turns in sight at its back.
    /// </summary>
    private static void Drive(LiftParts parts, LiftStationPlan plan, Func<float, float, float> ground)
    {
        bool slow = plan.Line.Detachable;
        int past = plan.Past, on = -past;
        float side = plan.Line.Side, mid = -side / 2, cable = plan.Cable, wheel = plan.WheelRadius;
        float reach = slow ? (float)plan.Line.Profile.Platform + 4f : wheel + 1.6f, back = wheel + 0.6f;
        if (plan.Hall is { } hall) reach = Math.Min(reach, on * (on > 0 ? hall.Inside.Up1 : hall.Inside.Up0) - 0.25f);   // short of the wall
        float wide = side + 1.5f, length = reach + back, centre = (on * reach + past * back) / 2, under = cable + 0.45f;
        var livery = Livery(plan.Line);
        float belly = slow ? 0.7f : 0.3f, band = slow ? 1.15f : 0.5f, roof = slow ? 0.7f : 0.3f, lean = slow ? 0.35f : 0.15f;
        float y1 = under + belly, y2 = y1 + band, top = y2 + roof;
        int panels = Math.Max(2, (int)Math.Round(length / 2.4f));
        parts.Hood(At(mid, centre, y1), new Vector3(wide, belly, length), new Vector2(lean, lean), panels, LiftSurface.Moulded, LiftParts.Cover, hanging: true);
        parts.Hood(At(mid, centre, y2), new Vector3(wide, roof, length), new Vector2(wide * 0.2f, slow ? 0.7f : 0.3f), panels, LiftSurface.Moulded, LiftParts.Cover, hanging: false);
        // the band between them, one body, seen as walls round a dark inside
        parts.Box(At(mid, centre, y1 + band / 2), new Vector3(wide, band, length), LiftSurface.None, default);
        parts.Box(At(mid, centre, y1 + 0.01f), new Vector3(wide - 0.1f, 0.02f, length - 0.1f), LiftSurface.Painted, LiftParts.Dark, false);
        parts.Box(At(mid, centre, y2 - 0.01f), new Vector3(wide - 0.1f, 0.02f, length - 0.1f), LiftSurface.Painted, LiftParts.Dark, false);
        float pane0 = y2 - 0.57f, pane1 = y2 - 0.15f;
        foreach (float s in new[] { -1f, 1f })
        {
            // for whoever works in there: windows along both sides, a panel short of each end
            for (int i = 0; i < panels; i++)
                BandPanel(parts, At(mid + s * wide / 2, centre - length / 2 + length * (i + 0.5f) / panels, 0), new Vector3(s, 0, 0), length / panels, y1, y2, livery,
                    slow && i > 0 && i < panels - 1 ? 1 : 0, pane0, pane1);
            // the end over the wheel is glazed, in panes
            BandPanel(parts, At(mid, centre + s * length / 2, 0), new Vector3(0, 0, -s), wide - 2 * BandWall, y1, y2, livery, slow && s == past ? 4 : 0, y1 + 0.11f, y2 - 0.11f);
        }
        if (slow)
        {
            // what one sees through them: the drive's upper wheel and the conveyors
            parts.Post(At(mid, 0, y1 + 0.2f), 0.22f, wheel * 0.9f, LiftSurface.Painted, LiftParts.Dark, false);
            foreach (float x in new[] { 0f, -side })
                parts.Box(At(x, centre, pane0 + 0.12f), new Vector3(0.3f, 0.24f, length - 0.6f), LiftSurface.WornSteel, LiftParts.Dark, false);
            // the safety line along the roof
            float a = centre - length / 2 + 1, b = centre + length / 2 - 1;
            for (int i = 0; i <= 3; i++) parts.Post(At(mid, Mathf.Lerp(a, b, i / 3f), top), 0.75f, 0.025f, LiftSurface.Galvanised, LiftParts.Steel, false);
            parts.Bar(At(mid, a, top + 0.72f), At(mid, b, top + 0.72f), 0.008f, LiftSurface.Galvanised, LiftParts.Steel);
        }
        // the frame under the cover, in sight from the platform
        float open = under + 0.02f;
        foreach (float x in new[] { mid - side * 0.28f, mid + side * 0.28f })
            parts.Bar(At(x, centre - length / 2 + lean + 0.3f, open), At(x, centre + length / 2 - lean - 0.3f, open), 0.14f, LiftSurface.Galvanised, LiftParts.Steel);
        float[] columns = slow ? [on * (wheel + 0.75f), on * (reach - 1.3f)] : [on * (wheel + 0.75f)];
        float free = side / 2 - plan.HalfWidth - 0.12f, radius = Math.Clamp(free, 0.14f, 0.48f);
        foreach (float up in columns)
        {
            parts.Bar(At(mid - side / 2 - 0.35f, up, open), At(mid + side / 2 + 0.35f, up, open), 0.17f, LiftSurface.Galvanised, LiftParts.Steel);
            float foot = Math.Min(0, ground(mid, up)) - Under;
            parts.Post(At(mid, up, foot), under - foot, radius, LiftSurface.Galvanised, LiftParts.Steel, top: radius * 0.8f);
            float plate = Math.Min(radius * 1.4f, free + 0.1f), stands = (plan.Lane is { } strip && strip.Contains(mid, up) ? 0 : plan.Floor) + 0.03f;
            if (!plan.Bounds.Contains(mid, up))
            {
                // past the platform: on a foot of its own
                stands = ground(mid, up) + 0.15f;
                parts.Post(At(mid, up, stands - 0.15f - Under), 0.15f + Under, Math.Min(plate + 0.08f, free + 0.1f), LiftSurface.Concrete, LiftParts.Concrete, false);
            }
            BasePlate(parts, At(mid, up, stands), radius, plate);
        }
        if (!slow) return;
        // the rails the carriers' wheels run on, and the tyres that push them along
        foreach (float x in new[] { 0f, -side })
        {
            float inward = x == 0 ? -1 : 1;
            parts.Box(At(x, on * reach / 2, cable + 0.24f), new Vector3(0.12f, 0.16f, reach + 0.6f), LiftSurface.WornSteel, LiftParts.Worn, false);
            for (float s = 0.5f; s < reach - 0.4f; s += 0.55f)
                parts.Bar(At(x + inward * 0.2f, on * s, cable + 0.3f), At(x + inward * 0.3f, on * s, cable + 0.3f), 0.2f, LiftSurface.Rubber, LiftParts.Rubber);
        }
    }

    /// <summary>A cover's wall, m thick, and how far its panes lie in it.</summary>
    private const float BandWall = 0.06f, PaneIn = 0.04f;

    /// <summary>
    /// One panel of a cover's band: upright, its outer face's middle at <paramref name="at"/> (its height left out), <paramref name="n"/> the
    /// way out, with so many panes set into it and a dark joint at its end.
    /// </summary>
    private static void BandPanel(LiftParts parts, Vector3 at, Vector3 n, float length, float y0, float y1, Color colour, int panes, float pane0, float pane1)
    {
        var along = Vector3.Up.Cross(n);
        const float gap = 0.008f, frame = 0.07f;
        void Piece(float from, float to, float low, float high, float deep0, float deep1, LiftSurface surface, Color c) =>
            parts.Between(at + along * from - n * deep0 + Vector3.Up * low, at + along * to - n * deep1 + Vector3.Up * high, surface, c, false);
        float a = -length / 2 + gap, b = length / 2 - gap;
        // (behind the joint)
        Piece(b - 0.02f, length / 2 + 0.02f, y0, y1, 0.015f, BandWall - 0.005f, LiftSurface.Rubber, LiftParts.Dark);
        if (panes == 0)
        {
            Piece(a, b, y0, y1, 0, BandWall, LiftSurface.Moulded, colour);
            return;
        }
        Piece(a, b, y0, pane0, 0, BandWall, LiftSurface.Moulded, colour);
        Piece(a, b, pane1, y1, 0, BandWall, LiftSurface.Moulded, colour);
        float each = (b - a - frame) / panes;
        for (int i = 0; i <= panes; i++) Piece(a + each * i, a + each * i + frame, pane0, pane1, 0, BandWall, LiftSurface.Moulded, colour);
        for (int i = 0; i < panes; i++) Piece(a + each * i + frame, a + each * (i + 1), pane0, pane1, PaneIn, PaneIn + 0.01f, LiftSurface.Glass, LiftParts.Dark);
    }

    /// <summary>A round column's foot: a steel plate with its bolts.</summary>
    private static void BasePlate(LiftParts parts, Vector3 at, float column, float plate)
    {
        parts.Post(at, 0.04f, plate, LiftSurface.Galvanised, LiftParts.Dark, false);
        const int bolts = 8;
        float ring = (column + plate) / 2;
        for (int i = 0; i < bolts; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / bolts;
            parts.Post(at + new Vector3(Mathf.Cos(a) * ring, 0.04f, Mathf.Sin(a) * ring), 0.05f, Math.Min(0.025f, (plate - column) * 0.35f), LiftSurface.Galvanised, LiftParts.Steel, false);
        }
    }

    private static void Column(LiftParts parts, float right, float up, float half, float top, Func<float, float, float> ground)
    {
        float foot = Math.Min(0, ground(right, up)) - Under;
        parts.Between(At(right - half, up - half * 1.3f, foot), At(right + half, up + half * 1.3f, top), LiftSurface.Painted, LiftParts.Steel);
        parts.Between(At(right - half - 0.12f, up - half * 1.3f - 0.12f, foot), At(right + half + 0.12f, up + half * 1.3f + 0.12f, 0.3f), LiftSurface.Concrete, LiftParts.Concrete);
        // the plate it is bolted down with
        parts.Box(At(right, up, 0.32f), new Vector3(half * 2 + 0.18f, 0.04f, half * 2.6f + 0.18f), LiftSurface.Galvanised, LiftParts.Dark, false);
        foreach (float r in new[] { -1f, 1f })
            foreach (float u in new[] { -1f, 0f, 1f })
                parts.Post(At(right + r * (half + 0.05f), up + u * (half * 1.3f - 0.03f), 0.34f), 0.05f, 0.022f, LiftSurface.Galvanised, LiftParts.Steel, false);
    }

    /// <summary>A cable car's: a portal over both tracks at the back of the cabins, its roof over the platform.</summary>
    private static void Portal(LiftParts parts, LiftStationPlan plan, Func<float, float, float> ground, bool covered)
    {
        int past = plan.Past, on = -past;
        float side = plan.Line.Side, half = plan.HalfWidth, mid = -side / 2, cable = plan.Cable;
        float x0 = -side - half - 2.6f, x1 = half + 2.6f, back = past * 4.6f, front = on * 1.8f;
        // with no room outside the tracks nor behind them it stands close beside the cabins, on the line's side
        if (plan.Line.Island) (x0, x1, back, front) = (-side - half - 0.6f, half + 0.6f, on * 0.5f, on * 4.5f);
        // nor before the platform's outer side where the people of the one cabin come from
        if (plan.Line.Only != null) (x0, x1, back, front) = (-side - half - 0.6f, half + 0.6f, on * 2.9f, on * 6f);
        float rail0 = plan.Line.Only != null ? past * 0.6f : back + past * 0.6f, rail1 = front + on * 0.6f;   // the rails the track cables end on
        foreach (float x in new[] { x0, x1 })
            foreach (float up in new[] { back, front })
                Column(parts, x, up, 0.28f, cable + 0.9f, ground);
        // the beams the track cables run over
        foreach (float up in new[] { back, front })
            parts.Box(At(mid, up, cable + 1.2f), new Vector3(x1 - x0 + 0.6f, 0.6f, 0.45f), LiftSurface.Painted, LiftParts.Steel);
        foreach (float x in new[] { 0f, -side })
        {
            parts.Box(At(x, (rail0 + rail1) / 2, cable + 0.62f), new Vector3(0.7f, 0.5f, Math.Abs(rail1 - rail0)), LiftSurface.WornSteel, LiftParts.Dark, false);
            parts.Box(At(x, back + past * 0.2f, cable + 2.2f), new Vector3(1.8f, 1.2f, 1.6f), LiftSurface.Painted, LiftParts.Steel);
        }
        if (covered) return;
        // the roof: sheet metal on its edge beam, the ribs running off along the line
        parts.Box(At(mid, (back + front) / 2, cable + 2.95f), new Vector3(x1 - x0 + 1.9f, 0.2f, Math.Abs(front - back) + 2.9f), LiftSurface.Painted, LiftParts.Steel);
        parts.All.Add(new LiftPart(LiftShape.Box, new Transform3D(Basis.Identity, At(mid, (back + front) / 2, cable + 3.1f)), new Vector3(x1 - x0 + 2f, 0.1f, Math.Abs(front - back) + 3f), LiftSurface.Cladding, LiftParts.Accent, true) { Along = 2 });
        foreach (float x in new[] { x0, x1 })
            foreach (float up in new[] { back, front })
                parts.Between(At(x - 0.15f, up - 0.15f, cable + 1.5f), At(x + 0.15f, up + 0.15f, cable + 2.85f), LiftSurface.Painted, LiftParts.Steel);
    }

    /// <summary>A drag lift's: a mast between the two ways with the wheel's arm and its motor box.</summary>
    private static void Mast(LiftParts parts, LiftStationPlan plan, Func<float, float, float> ground)
    {
        bool bar = plan.Line.Kind == RopewayKind.TBar;
        float mid = -plan.Line.Side / 2, cable = plan.Cable, up = -plan.Past * 0.1f, radius = Math.Clamp(plan.Line.Side / 2 - plan.HalfWidth - 0.05f, 0.07f, 0.16f);
        float foot = Math.Min(0, ground(mid, up)) - Under;
        parts.Post(At(mid, up, foot), cable + 0.35f - foot, radius, LiftSurface.Galvanised, LiftParts.Steel);
        parts.Box(At(mid, up, cable + (bar ? 0.65f : 0.4f)), bar ? new Vector3(1.1f, 0.7f, 1.5f) : new Vector3(0.5f, 0.35f, 0.7f), LiftSurface.Painted, plan.Top ? LiftParts.Steel : LiftParts.Accent, false);
    }

    /// <summary>A bull wheel lying at its hub's middle: hub, spokes, rim and the lining the rope lies in.</summary>
    public static List<LiftPart> Wheel(float radius)
    {
        var parts = new LiftParts();
        const float thick = 0.14f;
        parts.Post(new Vector3(0, -0.2f, 0), 0.4f, Math.Max(0.1f, radius * 0.12f), LiftSurface.Painted, LiftParts.Dark, false);
        int spokes = radius > 1.2f ? 8 : 5, rim = spokes * 4;
        for (int i = 0; i < spokes; i++)
        {
            var way = new Vector3(Mathf.Cos(Mathf.Tau * i / spokes), 0, Mathf.Sin(Mathf.Tau * i / spokes));
            parts.Bar(way * radius * 0.1f, way * radius * 0.92f, Math.Max(0.03f, radius * 0.03f), LiftSurface.Painted, LiftParts.Accent);
        }
        for (int i = 0; i < rim; i++)
        {
            float a = Mathf.Tau * i / rim, length = Mathf.Tau * radius / rim * 1.02f;
            var way = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            // (yawed: the box's z along the rim)
            parts.Box(way * radius * 0.94f, new Vector3(radius * 0.08f, thick, length), LiftSurface.Painted, LiftParts.Accent, false, -a);
            parts.Box(way * radius * 0.985f, new Vector3(0.03f, thick * 0.6f, length), LiftSurface.Rubber, LiftParts.Rubber, false, -a);
        }
        return parts.All;
    }

    // ---- the control cabin and the queue -----------------------------------------------------------

    private static void Booth(LiftParts parts, LiftStationPlan plan, Func<float, float, float> ground)
    {
        var booth = plan.Booth;
        var a = booth.Area;
        float floor = plan.BoothFloor(ground), top = floor + booth.Height, wall = 0.1f;
        Slab(parts, a.Grown(0.05f), floor, ground);
        // which wall the door is in: the one its spot stands before
        var (cr, cu) = a.Centre;
        float dr = booth.Door.Right - cr, du = booth.Door.Up - cu;
        bool across = Math.Abs(dr) > Math.Abs(du);
        const float door = 0.95f, frame = 0.05f, proud = -0.012f;
        float sill = floor + 0.95f, head = floor + 2.05f;
        foreach (var (r0, u0, r1, u1, isDoor) in new[]
        {
            (a.Right0, a.Up0, a.Right0 + wall, a.Up1, across && dr < 0), (a.Right1 - wall, a.Up0, a.Right1, a.Up1, across && dr > 0),
            (a.Right0 + wall, a.Up0, a.Right1 - wall, a.Up0 + wall, !across && du < 0), (a.Right0 + wall, a.Up1 - wall, a.Right1 - wall, a.Up1, !across && du > 0),
        })
        {
            bool alongUp = r1 - r0 < u1 - u0;
            void Piece(float from, float to, float y0, float y1, LiftSurface surface, Color colour, float inset = 0)
            {
                if (alongUp) parts.Between(At(r0 + inset, from, y0), At(r1 - inset, to, y1), surface, colour);
                else parts.Between(At(from, u0 + inset, y0), At(to, u1 - inset, y1), surface, colour);
            }
            float s0 = alongUp ? u0 : r0, s1 = alongUp ? u1 : r1, m = (s0 + s1) / 2;
            if (isDoor)
            {
                Piece(s0, m - door / 2, floor, top, LiftSurface.Painted, LiftParts.Panel);
                Piece(m + door / 2, s1, floor, top, LiftSurface.Painted, LiftParts.Panel);
                Piece(m - door / 2, m + door / 2, head, top, LiftSurface.Painted, LiftParts.Panel);
                Piece(m - door / 2 - frame, m - door / 2, floor, head + frame, LiftSurface.Painted, LiftParts.Dark, proud);
                Piece(m + door / 2, m + door / 2 + frame, floor, head + frame, LiftSurface.Painted, LiftParts.Dark, proud);
                Piece(m - door / 2, m + door / 2, head, head + frame, LiftSurface.Painted, LiftParts.Dark, proud);
                DoorLeaf(parts, alongUp ? At((r0 + r1) / 2, m - door / 2 - 0.03f, floor) : At(m - door / 2 - 0.03f, (u0 + u1) / 2, floor),
                    across ? new Vector3(-Math.Sign(dr), 0, 0) : new Vector3(0, 0, Math.Sign(du)), wall / 2, door - 0.04f, head - floor - 0.02f);
                continue;
            }
            Piece(s0, s1, floor, sill, LiftSurface.Painted, LiftParts.Panel);
            Piece(s0, s1, head, top, LiftSurface.Painted, LiftParts.Panel);
            Piece(s0, s0 + 0.12f, sill, head, LiftSurface.Painted, LiftParts.Panel);
            Piece(s1 - 0.12f, s1, sill, head, LiftSurface.Painted, LiftParts.Panel);
            Piece(s0 + 0.12f, s1 - 0.12f, sill, head, LiftSurface.Glass, LiftParts.Pane, 0.045f);
            // its frame, with a post in the middle of a long one
            Piece(s0 + 0.12f, s1 - 0.12f, sill, sill + frame, LiftSurface.Painted, LiftParts.Dark, proud);
            Piece(s0 + 0.12f, s1 - 0.12f, head - frame, head, LiftSurface.Painted, LiftParts.Dark, proud);
            Piece(s0 + 0.12f, s0 + 0.12f + frame, sill + frame, head - frame, LiftSurface.Painted, LiftParts.Dark, proud);
            Piece(s1 - 0.12f - frame, s1 - 0.12f, sill + frame, head - frame, LiftSurface.Painted, LiftParts.Dark, proud);
            if (s1 - s0 > 1.7f) Piece(m - frame / 2, m + frame / 2, sill + frame, head - frame, LiftSurface.Painted, LiftParts.Dark, proud);
        }
        parts.Box(At(cr, cu, top + 0.05f), new Vector3(a.Width + 0.5f, 0.1f, a.Depth + 0.5f), LiftSurface.Painted, LiftParts.Accent);
        parts.Box(At(cr, cu, top + 0.115f), new Vector3(a.Width + 0.38f, 0.03f, a.Depth + 0.38f), LiftSurface.Painted, LiftParts.Dark, false);
        // the desk under the window opposite the door
        float fr = booth.Desk.FaceRight, fu = booth.Desk.FaceUp;
        float deep = (Math.Abs(fr) > 0.5f ? a.Width : a.Depth) / 2 - wall - 0.27f;
        bool wide = Math.Abs(fr) > 0.5f;   // the desk's length is along the line
        float span = (wide ? a.Depth : a.Width) - 0.5f;
        Vector3 desk = At(cr + fr * deep, cu + fu * deep, floor), face = new(fr, 0, -fu), right = face.Cross(Vector3.Up);
        void On(float across, float ahead, float y, Vector3 size, LiftSurface surface, Color colour, bool solid = false) =>
            parts.Box(desk + right * across + face * ahead + Vector3.Up * y, wide ? new Vector3(size.Z, size.Y, size.X) : size, surface, colour, solid);
        On(0, 0, 0.42f, new Vector3(span, 0.82f, 0.46f), LiftSurface.Painted, LiftParts.Dark, true);
        On(0, 0, 0.85f, new Vector3(span + 0.04f, 0.04f, 0.5f), LiftSurface.Painted, LiftParts.Panel);
        // a screen on it, a panel with its buttons and a lever (on Booth.Desk's own side: whoever works here faces the window)
        On(-span * 0.22f, 0.12f, 0.90f, new Vector3(0.16f, 0.06f, 0.12f), LiftSurface.Painted, LiftParts.Dark);
        On(-span * 0.22f, 0.13f, 1.08f, new Vector3(0.52f, 0.32f, 0.03f), LiftSurface.Painted, LiftParts.Dark);
        On(-span * 0.22f, 0.111f, 1.08f, new Vector3(0.48f, 0.28f, 0.01f), LiftSurface.Printed, LiftParts.Screen);
        On(span * 0.24f, 0, 0.90f, new Vector3(0.42f, 0.06f, 0.3f), LiftSurface.Painted, LiftParts.Steel);
        for (int i = 0; i < 4; i++)
            On(span * 0.24f - 0.14f + i * 0.09f, 0.05f, 0.94f, new Vector3(0.045f, 0.02f, 0.045f), LiftSurface.Moulded, i == 0 ? LiftParts.Accent : i == 1 ? LiftParts.Yellow : LiftParts.Dark);
        parts.Post(desk + right * (span * 0.24f + 0.12f) - face * 0.08f + Vector3.Up * 0.92f, 0.12f, 0.012f, LiftSurface.WornSteel, LiftParts.Worn, false);
    }

    /// <summary>
    /// The cabin's door, standing open into it along the wall: a leaf with a pane and a handle on both faces. Nobody is stopped by it.
    /// </summary>
    private static void DoorLeaf(LiftParts parts, Vector3 hinge, Vector3 inward, float from, float width, float height)
    {
        var across = inward.Cross(Vector3.Up);
        void Leaf(float a, float b, float y0, float y1, float thick, LiftSurface surface, Color colour) =>
            parts.Between(hinge + inward * (from + a) - across * (thick / 2) + Vector3.Up * y0, hinge + inward * (from + b) + across * (thick / 2) + Vector3.Up * y1, surface, colour, false);
        const float edge = 0.12f, thick = 0.045f;
        float sill = height * 0.5f, head = height - 0.12f;
        Leaf(0, width, 0.01f, sill, thick, LiftSurface.Painted, LiftParts.Panel);
        Leaf(0, width, head, height, thick, LiftSurface.Painted, LiftParts.Panel);
        Leaf(0, edge, sill, head, thick, LiftSurface.Painted, LiftParts.Panel);
        Leaf(width - edge, width, sill, head, thick, LiftSurface.Painted, LiftParts.Panel);
        Leaf(edge, width - edge, sill, head, 0.01f, LiftSurface.Glass, LiftParts.Pane);
        foreach (float s in new[] { -1f, 1f })
        {
            var at = hinge + inward * (from + width - 0.07f) + across * (s * (thick / 2 + 0.035f)) + Vector3.Up * 1.02f;
            parts.Bar(at, at - inward * 0.12f, 0.011f, LiftSurface.WornSteel, LiftParts.Worn);
            parts.Bar(at - across * (s * 0.035f), at, 0.011f, LiftSurface.WornSteel, LiftParts.Worn);
        }
    }

    /// <summary>The two rails along the queue, standing on the ground or its deck (a cabin station's has the deck's railing alone).</summary>
    private static void Rails(LiftParts parts, LiftStationPlan plan, LiftQueue queue, LiftWalk walk)
    {
        float side = queue.Width / 2 + 0.12f, end = walk.Lane - 0.6f;
        int n = Math.Max(1, (int)Math.Round((end - 0.2f) / 1.5f));
        foreach (float across in new[] { -side, side })
            for (int i = 0; i < n; i++)
            {
                float s0 = 0.2f + (end - 0.2f) * i / n, s1 = 0.2f + (end - 0.2f) * (i + 1) / n;
                LiftSpot a = walk.At(s0, across), b = walk.At(s1, across);
                if (Swept(plan, LiftRect.Between(a.Right, a.Up, b.Right, b.Up).Grown(0.04f)) || plan.Booth.Area.Overlaps(LiftRect.Between(a.Right, a.Up, b.Right, b.Up).Grown(0.04f))) continue;
                Rail(parts, At(a.Right, a.Up, walk.Height(s0)), At(b.Right, b.Up, walk.Height(s1)), 1f);
            }
    }
}
