using Godot;
using UnitSport.Core;
using UnitSport.Airports.Terminal;

namespace UnitSport.Interiors;

// The two rooms a jet bridge ends in (#3327): the landing, glass toward the gate's lounge, and the stairwell with its turned stairs down to the way of who lands.
public static partial class InteriorMeshBuilder
{
    private static bool HeadRoom(TerminalZone z) => z.Kind is ZoneKind.Landing or ZoneKind.Stairwell;

    /// <summary>One of the two rooms: floor, ceiling and walls from inside, and the skin the hall sees of it.</summary>
    /// <param name="shafts">What comes up through its floor.</param>
    private static void HeadRoom(Scratch s, Scratch glass, TerminalPlan plan, TerminalZone z, float y0, List<(Turn, Rect)> shafts)
    {
        const float t = TerminalShape.Inset;
        var r = z.Room!.Value;
        float hall = plan.ClearAt(z.Parent, z.Middle), lid = Math.Min(hall, z.Clear + 0.3f);
        Vector3 At(float x, float zz, float y) => V3(z.Frame.Out(new Vector2(x, zz)), y0 + y);
        void Flat(IEnumerable<Region> parts, float y, Color col)
        {
            foreach (var part in parts)
            {
                var v = part.Triangles();
                for (int i = 0; i + 2 < v.Count; i += 3) s.Tri(V3(v[i], y0 + y), V3(v[i + 1], y0 + y), V3(v[i + 2], y0 + y), col, true);
            }
        }
        var floor = plan.Outline.ClipRect(r, z.Frame);
        Flat(TerminalShape.Without(floor, shafts), 0, C(0.52f, 0.55f, 0.58f).As(HallSurface.Vinyl));
        Flat(floor, z.Clear, TermCeiling);
        int lamps = Math.Max(1, (int)MathF.Round(r.W / 3));
        for (int i = 0; i < lamps; i++)
        {
            float x = r.X0 + r.W * (i + 0.5f) / lamps;
            foreach (float p in new[] { r.Z0 + r.D * 0.27f, r.Z0 + r.D * 0.73f })
                s.Quad(At(x - 0.6f, p - 0.12f, z.Clear - 0.02f), At(x + 0.6f, p - 0.12f, z.Clear - 0.02f), At(x + 0.6f, p + 0.12f, z.Clear - 0.02f), At(x - 0.6f, p + 0.12f, z.Clear - 0.02f), LampGlow, false);
        }
        for (int side = 0; side < 4; side++)
        {
            bool across = side is 0 or 2;
            float from = across ? r.X0 : r.Z0, len = across ? r.W : r.D, line = side switch { 0 => r.Z0, 1 => r.X1, 2 => r.Z1, _ => r.X0 }, inward = side is 0 or 3 ? 1 : -1;
            var cuts = new List<(float U0, float U1, float B, float T, bool Reveal)>();
            bool shared = false, lounge = false;
            foreach (var d in plan.Doors)
            {
                if (d.Level != z.Level || d.From != z.Id && d.To != z.Id) continue;
                var p = z.Frame.In(d.At);
                if (Math.Abs((across ? p.Y : p.X) - line) > 0.05f) continue;
                float u = (across ? p.X : p.Y) - from;
                cuts.Add((u - d.Width / 2, u + d.Width / 2, 0, d.Height, true));
                if (d.Kind != DoorKind.Landing) continue;
                if (d.From >= 0 && d.To >= 0 && HeadRoom(plan.Zones[d.From]) && HeadRoom(plan.Zones[d.To])) shared = true; else lounge = true;
            }
            Vector3 Map(float u, float y, float back) => across ? V3(z.Frame.Out(new Vector2(from + u, line + inward * (t - back))), y) : V3(z.Frame.Out(new Vector2(line + inward * (t - back), from + u)), y);
            Vector3 Skin(float u, float y, float back) => across ? V3(z.Frame.Out(new Vector2(from + u, line + inward * back)), y) : V3(z.Frame.Out(new Vector2(line + inward * back, from + u)), y);
            if (shared || lounge)
            {
                // who waits sees who comes and goes: glass in what the doors leave
                float at = 0;
                foreach (var c in cuts.OrderBy(c => c.U0).Append((len, len, 0f, 0f, false)).ToList())
                {
                    if (c.Item1 - at > 1.1f)
                    {
                        var (a, b, lo, hi) = (at + 0.2f, c.Item1 - 0.2f, 0.25f, z.Clear - 0.35f);
                        cuts.Add((a, b, lo, hi, true));
                        if (lounge || z.Kind == ZoneKind.Landing) Pane(s, glass, Map, a, b, y0 + lo, y0 + hi, t, false, stand: 0);   // (its posts flush: the door's leaves slide by before them)
                    }
                    at = c.Item2;
                }
            }
            Face(s, Map, len, y0, y0 + z.Clear, cuts, TermWall, TermFrame, t);
            if (shared || side == 2 && z.Walkway != null) continue;
            // the building's own wall stands behind it: a second face in its plane would fight with it
            if (new[] { 0.2f, 0.5f, 0.8f }.All(k => !plan.Outline.Contains(z.Frame.Out(across ? new Vector2(from + len * k, line - inward * 0.15f) : new Vector2(line - inward * 0.15f, from + len * k))))) continue;
            Face(s, Skin, len, y0, y0 + lid, cuts.Select(c => c with { Reveal = false }), TermWall, TermFrame, 0);
        }
        if (lid < hall - 0.05f) Flat(floor, lid, TermWall.Dim(0.8f).As(HallSurface.Paint));
    }

    /// <summary>
    /// Stairs of two flights side by side, closed all round but at their foot: walls from the lower floor up, a glass guard between the flights and a rail on both sides.
    /// </summary>
    private static void TurnedStairs(Scratch s, Scratch glass, float y0, TerminalLink l)
    {
        const float wall = 0.08f, mid = 0.04f, rail = 0.95f;
        var painted = TermWall.As(HallSurface.Paint);
        float w = l.Width / 2, run = l.Run, rise = l.Rise, half = rise / 2, flat = TerminalNorms.TurnedFlat, top = run - TerminalNorms.TurnedPlatform, under = rise - TerminalNorms.Slab;
        int low = l.Turned;   // the side of the lower flight
        Vector3 P(float x, float y, float z) => V3(l.Frame.Out(new Vector2(x, z)), y0 + y);
        void Sheet(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, bool solid = true) => s.Quad(a, b, c, d, col, solid);

        int n = Math.Max(2, (int)MathF.Ceiling(half / 0.17f));
        float going = (top - flat) / n, riser = half / n;
        foreach (bool upper in new[] { false, true })
        {
            float a = (upper ? -low : low) * mid, b = (upper ? -low : low) * (w - wall), y = upper ? half : 0;
            // the lower flight goes away from the foot, the upper one comes back
            float Z(int i) => upper ? top - going * i : flat + going * i;
            for (int i = 0; i < n; i++)
            {
                float za = Z(i), zb = Z(i + 1), ya = y + riser * i, yb = ya + riser, nose = yb - riser * 0.28f;
                Sheet(P(a, yb, za), P(b, yb, za), P(b, yb, zb), P(a, yb, zb), TermStair, false);
                Sheet(P(a, ya, za), P(b, ya, za), P(b, nose, za), P(a, nose, za), TermStair.Dim(0.7f), false);
                Sheet(P(a, nose, za), P(b, nose, za), P(b, yb, za), P(a, yb, za), TermNosing, false);
            }
            // what is stood on is the slope under the treads
            float z0 = Z(0), z1 = Z(n);
            Vector3[] slope = [P(a, y + 0.01f, z0), P(b, y + 0.01f, z0), P(b, y + half + 0.01f, z1), P(a, y + half + 0.01f, z1)];
            s.Col.AddRange([slope[0], slope[1], slope[2], slope[0], slope[2], slope[3]]);
            float end = upper ? rise : 0;
            Sheet(P(a, end + 0.022f, 0), P(b, end + 0.022f, 0), P(b, end + 0.022f, flat), P(a, end + 0.022f, flat), TermStair, false);
            Vector3[] foot = [P(a, end + 0.01f, -0.05f), P(b, end + 0.01f, -0.05f), P(b, end + 0.01f, flat), P(a, end + 0.01f, flat)];
            s.Col.AddRange([foot[0], foot[1], foot[2], foot[0], foot[2], foot[3]]);
            Rod(s, P(b * 0.96f, y + rail, z0), P(b * 0.96f, y + half + rail, z1), 0.03f, TermMetal);
        }
        Sheet(P(-w + wall, half, top), P(w - wall, half, top), P(w - wall, half, run - wall), P(-w + wall, half, run - wall), TermStair);
        // between the flights: closed under the upper one, glass over it, its end a post one goes round
        foreach (float x in new[] { -mid, mid })
        {
            Sheet(P(x, 0, 0), P(x, 0, top), P(x, half + 0.1f, top), P(x, rise + 0.1f, flat), painted, false);
            Sheet(P(x, 0, 0), P(x, rise + 0.1f, flat), P(x, rise + 0.1f, 0), P(x, 0, 0), painted, false);
            Vector3[] c = [P(x, 0, 0), P(x, 0, top), P(x, half + rail + 0.1f, top), P(x, rise + rail + 0.1f, flat), P(x, rise + rail + 0.1f, 0)];
            s.Col.AddRange([c[0], c[1], c[2], c[0], c[2], c[3], c[0], c[3], c[4]]);
        }
        Sheet(P(-mid, half + 0.1f, top), P(mid, half + 0.1f, top), P(mid, rise + 0.1f, flat), P(-mid, rise + 0.1f, flat), TermMetal, false);
        Sheet(P(-mid, rise + 0.1f, flat), P(mid, rise + 0.1f, flat), P(mid, rise + 0.1f, 0), P(-mid, rise + 0.1f, 0), TermMetal, false);
        Sheet(P(-mid, 0, top), P(mid, 0, top), P(mid, half + 0.1f, top), P(-mid, half + 0.1f, top), painted);
        Sheet(P(-mid, 0, 0), P(mid, 0, 0), P(mid, rise + 0.1f, 0), P(-mid, rise + 0.1f, 0), painted);
        glass.Quad(P(0, half + 0.1f, top), P(0, rise + 0.1f, flat), P(0, rise + rail, flat), P(0, half + rail, top), PaneTint, false);
        glass.Quad(P(0, rise + 0.1f, flat), P(0, rise + 0.1f, 0), P(0, rise + rail, 0), P(0, rise + rail, flat), PaneTint, false);
        Rod(s, P(0, half + rail, top), P(0, rise + rail, flat), 0.045f, TermMetal);
        Rod(s, P(0, rise + rail, flat), P(0, rise + rail, 0.02f), 0.045f, TermMetal);
        // the walls round it: their faces to the stairs go up to the floor above, the others to its slab (their top a little under the guard's foot, which stands on it)
        float lid = rise - 0.02f;
        foreach (int side in new[] { -1, 1 })
        {
            float xi = side * (w - wall), xo = side * w;
            Sheet(P(xi, 0, 0), P(xi, 0, run - wall), P(xi, lid, run - wall), P(xi, lid, 0), painted);
            Sheet(P(xo, 0, 0), P(xo, 0, run), P(xo, under, run), P(xo, under, 0), painted);
            Sheet(P(xi, lid, 0), P(xo, lid, 0), P(xo, lid, run), P(xi, lid, run), TermMetal);
            Sheet(P(xi, 0, 0), P(xo, 0, 0), P(xo, under, 0), P(xi, under, 0), TermFrame);
        }
        Sheet(P(-w + wall, 0, run - wall), P(w - wall, 0, run - wall), P(w - wall, lid, run - wall), P(-w + wall, lid, run - wall), painted);
        Sheet(P(-w, 0, run), P(w, 0, run), P(w, under, run), P(-w, under, run), painted);
        Sheet(P(-w + wall, lid, run - wall), P(w - wall, lid, run - wall), P(w - wall, lid, run), P(-w + wall, lid, run), TermMetal);
        // under the upper flight's end, beside the way in
        Sheet(P(-low * mid, 0, 0), P(-low * (w - wall), 0, 0), P(-low * (w - wall), under, 0), P(-low * mid, under, 0), painted);
    }

    /// <summary>A landing with its stairwell as passengers get off, as they board, and between two flights.</summary>
    [Showcase("Airport")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> TerminalHeads()
    {
        foreach (var (name, gate, stairs) in new[] { ("passengers get off", false, true), ("boarding", true, false), ("no flight", false, false) })
            yield return ($"Jet bridge landing, {name}", () =>
            {
                var plan = TerminalLanding.Example();
                var shape = new TerminalShape(plan);
                var (s, glass) = (new Scratch(), new Scratch());
                float up = plan.Levels[1].Y;
                foreach (var z in plan.Zones.Where(HeadRoom)) HeadRoom(s, glass, plan, z, up, [.. plan.Links.Select(l => (l.Frame, TerminalShape.Shaft(l)))]);
                foreach (var l in plan.Links)
                {
                    Link(s, glass, [], [], 0, plan.Levels[1].Clear, l);
                    Shaft(s, glass, shape, l);
                }
                var node = new Node3D();
                node.AddChild(new MeshInstance3D { Mesh = Shown(s.V, s.C) });
                node.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(new MeshData(glass.V.ToArray(), glass.C.ToArray(), []), TerminalGlass()) });
                node.AddChild(TerminalLanding.Shown(plan, new Airports.People.LandingDoors(gate, stairs), Airports.Info.InfoWords.Languages(Terrain.Format.StreetLanguage.French)));
                return node;
            });
    }
}
