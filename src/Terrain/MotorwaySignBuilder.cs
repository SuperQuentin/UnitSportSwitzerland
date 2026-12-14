using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Swiss motorway signs round interchanges (#2196, <c>docs/notes/tools/motorway-signs.md</c>) from the <c>.road</c>
/// <c>MWSG</c> records, each laid out as its SSV (SR 741.21) Anhang 2 picture: 4.60 / 4.61 / 4.62 before an Anschluss, 4.63 in
/// its gore, 4.66 / 4.67 / 4.68 before a Verzweigung, 4.69 over the lanes and 4.64 in its gore, 4.01-4.04 on the ramps. White
/// on green to motorway destinations, white on blue to the exit's places (SSV Art. 84), white borders; the exit number plate
/// (4.59, black on white) under 4.60 and 4.62, the route number plates (4.58, white on red) on a Verzweigung's signs. Low-poly
/// into the road mesh (posts, the aluminium back, the faces a centimetre apart, arrows and pictograms); the words are
/// <c>Label3D</c>s (<see cref="Labels"/>). Collision: the posts.
/// </summary>
public static class MotorwaySignBuilder
{
    private static readonly Color Green = new(0.0f, 0.43f, 0.26f);     // RAL 6024 traffic green
    private static readonly Color Blue = new(0.0f, 0.33f, 0.62f);      // RAL 5017 traffic blue
    private static readonly Color White = new(0.95f, 0.95f, 0.93f);
    private static readonly Color Black = new(0.06f, 0.06f, 0.06f);
    private static readonly Color Red = new(0.80f, 0.10f, 0.12f);
    private static readonly Color Back = new(0.60f, 0.62f, 0.64f);     // the panels' aluminium back
    private static readonly Color Steel = new(0.55f, 0.57f, 0.58f);    // galvanised posts and truss

    /// <summary>A line's letter height (em, m): the 35 cm capitals of the intermediate format are about 0.7 em.</summary>
    private const float Em = 0.48f;
    /// <summary>Margin round a field's contents, line pitch (m), the white border, a field's depth layers apart (cm: z-fight's gap is 8 mm).</summary>
    private const float Margin = 0.35f, Pitch = Em * 1.15f, Border = 0.07f, Layer = 0.012f, Depth = 0.10f;
    /// <summary>An arrow's box (m) beside the lines.</summary>
    private const float ArrowBox = 1.1f;
    /// <summary>Posts: a roadside sign's tubes, a gantry's legs and truss (half widths, m); they run this far below the foot.</summary>
    private const float PostHalf = 0.08f, LegHalf = 0.22f, TrussHalf = 0.35f, Sink = 4f;

    /// <summary>A line's width estimate: a character is about 0.56 em of the default font.</summary>
    private static float TextWidth(string s, float em = Em) => s.Length * em * 0.56f;

    // ---- layout: a sign's parts in its own plane, u right as the driver sees it, v up from the lowest plate's bottom ----------

    private enum Glyph : byte { Up, UpRight, Down, DownLeft, DownRight, Fork, ExitPictogram, Motorway, Car }

    private abstract record Part;
    /// <summary>A rectangle of colour, <paramref name="Z"/> layers out from the panel's back.</summary>
    private sealed record Rect(float U0, float V0, float U1, float V1, Color Colour, int Z) : Part;
    private sealed record Arrow(Glyph Glyph, float U, float V, float Size, Color Colour, int Z) : Part;
    private sealed record Words(string Text, float U, float V, float Width, float Em, bool Dark) : Part;
    /// <summary>The red route number plate (4.58): a hexagon on a white plate, its number.</summary>
    private sealed record Shield(string Ref, float U, float V, int Z) : Part;

    private sealed class Layout
    {
        public float Width, Height;
        public readonly List<Part> Parts = new();
        /// <summary>Panel boxes (u0, v0, u1, v1): their aluminium backs and where the posts go.</summary>
        public readonly List<(float U0, float V0, float U1, float V1)> Panels = new();
    }

    /// <summary>A field: a bordered panel of a colour, its parts laid on it.</summary>
    private static void Panel(Layout l, float u0, float v0, float u1, float v1, Color field)
    {
        l.Panels.Add((u0, v0, u1, v1));
        l.Parts.Add(new Rect(u0, v0, u1, v1, White, 1));
        l.Parts.Add(new Rect(u0 + Border, v0 + Border, u1 - Border, v1 - Border, field, 2));
    }

    /// <summary>The exit number plate (4.59): white, a black edge, the exit pictogram and the number; 1.4 x 0.7 m.</summary>
    private static void NumberPlate(Layout l, float uMid, float v0, string number, bool junction)
    {
        const float W = 1.4f, H = 0.7f;
        float u0 = uMid - W * 0.5f;
        l.Panels.Add((u0, v0, u0 + W, v0 + H));
        l.Parts.Add(new Rect(u0, v0, u0 + W, v0 + H, Black, 1));
        l.Parts.Add(new Rect(u0 + 0.04f, v0 + 0.04f, u0 + W - 0.04f, v0 + H - 0.04f, White, 2));
        l.Parts.Add(new Arrow(junction ? Glyph.Fork : Glyph.ExitPictogram, u0 + 0.38f, v0 + H * 0.5f, 0.5f, Black, 3));
        l.Parts.Add(new Words(number, u0 + 0.98f, v0 + H * 0.5f, 0.7f, 0.5f, Dark: true));
    }

    /// <summary>Lines of words stacked down from <paramref name="top"/>, centred on <paramref name="uMid"/>; returns the v under them.</summary>
    private static float Lines(Layout l, IEnumerable<string> lines, float uMid, float top, float width, bool dark = false)
    {
        float v = top;
        foreach (var line in lines)
        {
            l.Parts.Add(new Words(line, uMid, v - Pitch * 0.5f, width, Em, dark));
            v -= Pitch;
        }
        return v;
    }

    private static float Widest(IEnumerable<string> lines) => lines.Select(x => TextWidth(x)).DefaultIfEmpty(0f).Max();

    /// <summary>The exit's places as 4.62 lists them: its name, then up to two more (SSV Art. 86 al. 5), none twice.</summary>
    private static List<string> ExitPlaces(MotorwaySign s)
    {
        var list = new List<string>();
        if (s.Name.Length > 0) list.Add(s.Name);
        foreach (var d in s.Exit)
            if (list.Count < 3 && !list.Any(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase))) list.Add(d);
        if (list.Count == 0) list.Add("Ausfahrt");
        return list;
    }

    private static List<string> Few(List<string> places, int n, string fallback) =>
        places.Count > 0 ? places.Take(n).ToList() : [fallback];

    private static Layout Lay(MotorwaySign s)
    {
        var l = new Layout();
        string dist = s.Distance > 0 ? $"{s.Distance} m" : "";
        switch (s.Signal)
        {
            case MotorwaySignal.NextExit:   // 4.60: the name and the distance, the number plate under it
            {
                string name = s.Name.Length > 0 ? s.Name : ExitPlaces(s)[0];
                float w = MathF.Max(3.0f, MathF.Max(TextWidth(name), TextWidth(dist)) + 2 * Margin);
                float plate = s.Number.Length > 0 ? 0.85f : 0f, h = 2 * Pitch + 2 * Margin;
                Panel(l, 0, plate, w, plate + h, Blue);
                Lines(l, [name, dist], w * 0.5f, plate + h - Margin, w - 2 * Margin);
                if (plate > 0) NumberPlate(l, w * 0.5f, 0, s.Number, junction: false);
                (l.Width, l.Height) = (w, plate + h);
                break;
            }
            case MotorwaySignal.ExitAdvance:   // 4.61: ↑ the next exit (green) over ↗ the exit's places and "500 m" (blue)
            {
                var places = ExitPlaces(s);
                var on = s.Through.Take(1).ToList();
                float text = MathF.Max(Widest(places), MathF.Max(Widest(on), TextWidth(dist)));
                float w = MathF.Max(4.0f, ArrowBox + text + 3 * Margin);
                float lower = (places.Count + 1) * Pitch + 2 * Margin, upper = on.Count > 0 ? Pitch + 2 * Margin : 0;
                float tu = ArrowBox + 2 * Margin + (w - ArrowBox - 3 * Margin) * 0.5f, tw = w - ArrowBox - 3 * Margin;
                Panel(l, 0, 0, w, lower + upper, Blue);
                if (upper > 0)
                {
                    l.Parts.Add(new Rect(Border, lower, w - Border, lower + upper - Border, Green, 3));
                    l.Parts.Add(new Rect(Border, lower - 0.04f, w - Border, lower, White, 3));
                    l.Parts.Add(new Arrow(Glyph.Up, Margin + ArrowBox * 0.5f, lower + upper * 0.5f, ArrowBox * 0.8f, White, 4));
                    Lines(l, on, tu, lower + upper - Margin, tw);
                }
                l.Parts.Add(new Arrow(Glyph.UpRight, Margin + ArrowBox * 0.5f, lower * 0.5f, ArrowBox, White, 4));
                float under = Lines(l, places, tu, lower - Margin, tw);
                l.Parts.Add(new Words(dist, w - Margin - TextWidth(dist) * 0.5f, under - Pitch * 0.5f, TextWidth(dist) + 0.2f, Em, false));
                (l.Width, l.Height) = (w, lower + upper);
                break;
            }
            case MotorwaySignal.ExitDirection:   // 4.62: the name and two places, ↗ under them; the number plate under it
            {
                var places = ExitPlaces(s);
                float w = MathF.Max(3.2f, Widest(places) + 2 * Margin);
                float plate = s.Number.Length > 0 ? 0.85f : 0f, h = places.Count * Pitch + ArrowBox + 2 * Margin;
                Panel(l, 0, plate, w, plate + h, Blue);
                Lines(l, places, w * 0.5f, plate + h - Margin, w - 2 * Margin);
                l.Parts.Add(new Arrow(Glyph.UpRight, w * 0.5f, plate + Margin + ArrowBox * 0.45f, ArrowBox, White, 3));
                if (plate > 0) NumberPlate(l, w * 0.5f, 0, s.Number, junction: false);
                (l.Width, l.Height) = (w, plate + h);
                break;
            }
            case MotorwaySignal.ExitGore:   // 4.63: blue square, a big ↗, AUSFAHRT / SORTIE / USCITA
            {
                const float W = 2.0f;
                Panel(l, 0, 0, W, W, Blue);
                l.Parts.Add(new Arrow(Glyph.UpRight, W * 0.5f, W * 0.6f, 1.25f, White, 3));
                l.Parts.Add(new Words(MotorwaySign.ExitWord(s.Language), W * 0.5f, 0.3f, W - 0.3f, 0.36f, false));
                (l.Width, l.Height) = (W, W);
                break;
            }
            case MotorwaySignal.Split:   // 4.64: two green panels side by side, ↙ the carriageway's places, ↘ the branch's
            {
                var left = Few(s.Through, 3, "");
                var right = Few(s.Exit, 3, s.Name);
                float wl = MathF.Max(2.6f, Widest(left) + 2 * Margin), wr = MathF.Max(2.6f, Widest(right) + 2 * Margin);
                float h = MathF.Max(left.Count, right.Count) * Pitch + ArrowBox + 2 * Margin + 0.6f;
                float gap = 0.2f;
                Panel(l, 0, 0, wl, h, Green);
                Panel(l, wl + gap, 0, wl + gap + wr, h, Green);
                if (s.ThroughRefs.Count > 0) l.Parts.Add(new Shield(s.ThroughRefs[0], wl * 0.5f, h - Margin - 0.25f, 3));
                if (s.ExitRefs.Count > 0) l.Parts.Add(new Shield(s.ExitRefs[0], wl + gap + wr * 0.5f, h - Margin - 0.25f, 3));
                Lines(l, left.Where(x => x.Length > 0), wl * 0.5f, h - Margin - 0.6f, wl - 2 * Margin);
                Lines(l, right, wl + gap + wr * 0.5f, h - Margin - 0.6f, wr - 2 * Margin);
                l.Parts.Add(new Arrow(Glyph.DownLeft, wl * 0.5f, Margin + ArrowBox * 0.5f, ArrowBox, White, 3));
                l.Parts.Add(new Arrow(Glyph.DownRight, wl + gap + wr * 0.5f, Margin + ArrowBox * 0.5f, ArrowBox, White, 3));
                (l.Width, l.Height) = (wl + gap + wr, h);
                break;
            }
            case MotorwaySignal.Branch:   // 4.66: the fork and the distance; the name plate and the number plate (4.59.1) under it
            {
                const float W = 2.5f, H = 2.75f;
                float name = s.Name.Length > 0 ? Pitch + 2 * Margin : 0, plate = s.Number.Length > 0 ? 0.85f : 0;
                float w = MathF.Max(W, TextWidth(s.Name) + 2 * Margin);
                float v0 = plate + name;
                Panel(l, (w - W) * 0.5f, v0, (w + W) * 0.5f, v0 + H, Green);
                l.Parts.Add(new Arrow(Glyph.Fork, w * 0.5f, v0 + H * 0.6f, 1.6f, White, 3));
                l.Parts.Add(new Words(dist, w * 0.5f, v0 + Margin + Em * 0.5f, W - 2 * Margin, Em, false));
                if (name > 0)
                {
                    Panel(l, 0, plate, w, plate + name, Green);
                    Lines(l, [s.Name], w * 0.5f, plate + name - Margin, w - 2 * Margin);
                }
                if (plate > 0) NumberPlate(l, w * 0.5f, 0, s.Number, junction: true);
                (l.Width, l.Height) = (w, v0 + H);
                break;
            }
            case MotorwaySignal.BranchFirst or MotorwaySignal.BranchSecond:   // 4.67 / 4.68: ↑ the carriageway's places over ↗ the branch's
            {
                int n = s.Signal == MotorwaySignal.BranchFirst ? 1 : 3;
                var on = Few(s.Through, n, "");
                var off = Few(s.Exit, n, s.Name);
                float text = MathF.Max(Widest(on), MathF.Max(Widest(off), TextWidth(dist)));
                float shield = s.ThroughRefs.Count + s.ExitRefs.Count > 0 ? 1.0f : 0f;
                float w = MathF.Max(4.0f, ArrowBox + shield + text + 3 * Margin);
                float lower = (off.Count + 1) * Pitch + 2 * Margin, upper = on.Count * Pitch + 2 * Margin;
                float tu = ArrowBox + shield + 2 * Margin + (w - ArrowBox - shield - 3 * Margin) * 0.5f, tw = w - ArrowBox - shield - 3 * Margin;
                Panel(l, 0, 0, w, lower + upper, Green);
                l.Parts.Add(new Rect(Border, lower - 0.03f, w - Border, lower + 0.03f, White, 3));
                l.Parts.Add(new Arrow(Glyph.Up, Margin + ArrowBox * 0.5f, lower + upper * 0.5f, ArrowBox * 0.85f, White, 4));
                l.Parts.Add(new Arrow(Glyph.UpRight, Margin + ArrowBox * 0.5f, lower * 0.55f, ArrowBox, White, 4));
                if (s.ThroughRefs.Count > 0) l.Parts.Add(new Shield(s.ThroughRefs[0], ArrowBox + Margin + shield * 0.5f + 0.1f, lower + upper - Margin - 0.25f, 4));
                if (s.ExitRefs.Count > 0) l.Parts.Add(new Shield(s.ExitRefs[0], ArrowBox + Margin + shield * 0.5f + 0.1f, lower - Margin - 0.25f, 4));
                Lines(l, on.Where(x => x.Length > 0), tu, lower + upper - Margin, tw);
                float under = Lines(l, off, tu, lower - Margin, tw);
                l.Parts.Add(new Words(dist, w - Margin - TextWidth(dist) * 0.5f, under - Pitch * 0.5f, TextWidth(dist) + 0.2f, Em, false));
                (l.Width, l.Height) = (w, lower + upper);
                break;
            }
            case MotorwaySignal.LaneSigns:   // 4.69: laid by Gantry, panel by panel
                break;
            default:   // 4.01-4.04: green, the motorway's or the car's symbol, the end's red bar
            {
                const float W = 0.9f, H = 1.25f;
                Panel(l, 0, 0, W, H, Green);
                bool car = s.Signal is MotorwaySignal.Expressway or MotorwaySignal.ExpresswayEnd;
                l.Parts.Add(new Arrow(car ? Glyph.Car : Glyph.Motorway, W * 0.5f, H * 0.55f, 0.62f, White, 3));
                if (s.Signal is MotorwaySignal.MotorwayEnd or MotorwaySignal.ExpresswayEnd)
                    l.Parts.Add(new Arrow(Glyph.DownRight, W * 0.5f, H * 0.5f, -1f, Red, 4));   // the bar (Size < 0)
                (l.Width, l.Height) = (W, H);
                break;
            }
        }
        return l;
    }

    /// <summary>A 4.69 panel over a lane: its route plate, its places and a ↓ (SSV Art. 87 al. 1 d).</summary>
    private static Layout LanePanel(List<string> places, List<string> refs)
    {
        var l = new Layout();
        var lines = places.Take(3).ToList();
        float shield = refs.Count > 0 ? 0.75f : 0f;
        float w = MathF.Max(3.0f, Widest(lines) + 2 * Margin);
        float h = shield + lines.Count * Pitch + ArrowBox + 2 * Margin;
        Panel(l, 0, 0, w, h, Green);
        if (refs.Count > 0) l.Parts.Add(new Shield(refs[0], w * 0.5f, h - Margin - 0.25f, 3));
        Lines(l, lines, w * 0.5f, h - Margin - shield, w - 2 * Margin);
        l.Parts.Add(new Arrow(Glyph.Down, w * 0.5f, Margin + ArrowBox * 0.5f, ArrowBox * 0.9f, White, 3));
        (l.Width, l.Height) = (w, h);
        return l;
    }

    // ---- placing: a layout in the world ---------------------------------------------------------------------------------------

    /// <summary>The panel faces this way (horizontal) and the driver's right; the sign's foot.</summary>
    private static (Vector3 Foot, Vector3 Front, Vector3 Right) Frame(MotorwaySign s)
    {
        var front = new Vector3(-Mathf.Sin(s.Heading), 0f, -Mathf.Cos(s.Heading));
        return (new Vector3(s.X, s.Y, s.Z), front, new Vector3(front.Z, 0f, -front.X));
    }

    /// <summary>Where a roadside layout's (u, v) is: its near edge at the foot, reaching away from the road on the sign's side.</summary>
    private static Func<float, float, float, Vector3> Placer(MotorwaySign s, Layout l)
    {
        var (foot, front, right) = Frame(s);
        float shift = s.Side > 0 ? 0f : s.Side < 0 ? -l.Width : -l.Width * 0.5f;
        float bottom = foot.Y + s.Bottom;
        return (u, v, z) => new Vector3(foot.X, bottom, foot.Z) + right * (u + shift) + Vector3.Up * v + front * z;
    }

    /// <summary>The gantry's panels (4.69): the carriageway's over its lanes, the branch's over the exit lane, each with its own placer.</summary>
    private static IEnumerable<(Layout L, Func<float, float, float, Vector3> At)> GantryPanels(MotorwaySign s)
    {
        var (foot, front, _) = Frame(s);
        var b = new Vector3(s.EndX, s.EndY, s.EndZ);
        var along = (b - foot) with { Y = 0 };
        float length = along.Length();
        if (length < 1f) yield break;
        along /= length;
        foreach (var (places, refs, at) in new[] { (s.Through, s.ThroughRefs, s.ThroughAlong), (s.Exit.Count > 0 ? s.Exit : [s.Name], s.ExitRefs, s.ExitAlong) })
        {
            var l = LanePanel(places, refs);
            // the panel's u runs left to right as the driver sees it: along the gantry from A (right) to B (left) is right to left
            var mid = foot + along * at;
            float bottom = foot.Y + s.Bottom;
            var right = -along;
            yield return (l, (u, v, z) => new Vector3(mid.X, bottom, mid.Z) + right * (u - l.Width * 0.5f) + Vector3.Up * v + front * (z + TrussHalf + 0.05f));
        }
    }

    /// <summary>Appends every motorway sign of the tile to a road mesh under construction.</summary>
    public static void Append(RoadTile tile, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        var m = new Mesh(vertices, colors, uvs, uv2s, indices);
        foreach (var s in tile.MotorwaySigns)
        {
            var (foot, front, right) = Frame(s);
            if (s.Overhead)
            {
                var b = new Vector3(s.EndX, s.EndY, s.EndZ);
                float top = 0f;
                foreach (var (l, at) in GantryPanels(s))
                {
                    Draw(m, l, at, front);
                    top = MathF.Max(top, l.Height);
                }
                // two legs and a box truss over the panels' tops
                float beamY = foot.Y + s.Bottom + top + 0.1f + TrussHalf;
                var across = (b - foot) with { Y = 0 };
                m.Box(foot with { Y = foot.Y - Sink }, foot with { Y = beamY + TrussHalf }, front, LegHalf, Steel);
                m.Box(b with { Y = b.Y - Sink }, b with { Y = beamY + TrussHalf }, front, LegHalf, Steel);
                m.Box(foot with { Y = beamY }, (foot + across) with { Y = beamY }, front, TrussHalf, Steel, horizontal: true);
                continue;
            }
            var layout = Lay(s);
            var place = Placer(s, layout);
            Draw(m, layout, place, front);
            // posts behind the main panel: two tubes under a wide one, one under a narrow one
            var (u0, _, u1, v1) = layout.Panels.Count > 0 ? layout.Panels[0] : (0f, 0f, layout.Width, layout.Height);
            float topV = layout.Height;
            var posts = layout.Width > 1.5f ? new[] { u0 + (u1 - u0) * 0.2f, u0 + (u1 - u0) * 0.8f } : new[] { layout.Width * 0.5f };
            foreach (float u in posts)
            {
                var p = place(u, 0, -Depth - PostHalf);
                m.Box(new Vector3(p.X, foot.Y - Sink, p.Z), new Vector3(p.X, foot.Y + s.Bottom + topV - 0.1f, p.Z), front, PostHalf, Steel);
            }
        }
    }

    /// <summary>A layout's panel backs, fields and glyphs (its words are <see cref="Labels"/>').</summary>
    private static void Draw(Mesh m, Layout l, Func<float, float, float, Vector3> at, Vector3 front)
    {
        foreach (var (u0, v0, u1, v1) in l.Panels)
            m.Slab(at(u0, v0, -Depth), at(u1, v0, -Depth), at(u1, v1, -Depth), at(u0, v1, -Depth), front * Depth, Back);
        foreach (var part in l.Parts)
            switch (part)
            {
                case Rect r:
                    m.Quad(at(r.U0, r.V0, r.Z * Layer), at(r.U1, r.V0, r.Z * Layer), at(r.U1, r.V1, r.Z * Layer), at(r.U0, r.V1, r.Z * Layer), r.Colour);
                    break;
                case Arrow a:
                    foreach (var poly in GlyphPolygons(a.Glyph, a.Size))
                        m.Polygon(poly.Select(p => at(a.U + p.X, a.V + p.Y, a.Z * Layer)).ToArray(), a.Colour);
                    break;
                case Shield sh:
                {
                    float w = 0.35f + 0.22f * sh.Ref.TrimStart('A', 'E').Length, h = 0.5f;
                    m.Quad(at(sh.U - w * 0.5f, sh.V - h * 0.5f, sh.Z * Layer), at(sh.U + w * 0.5f, sh.V - h * 0.5f, sh.Z * Layer),
                        at(sh.U + w * 0.5f, sh.V + h * 0.5f, sh.Z * Layer), at(sh.U - w * 0.5f, sh.V + h * 0.5f, sh.Z * Layer), White);
                    float hw = w * 0.5f - 0.05f, hh = h * 0.5f - 0.05f, tip = 0.12f;
                    var hex = new Vector2[] { new(-hw, 0), new(-hw + tip, -hh), new(hw - tip, -hh), new(hw, 0), new(hw - tip, hh), new(-hw + tip, hh) };
                    m.Polygon(hex.Select(p => at(sh.U + p.X, sh.V + p.Y, (sh.Z + 1) * Layer)).ToArray(), Red);
                    break;
                }
            }
    }

    /// <summary>A glyph as convex polygons about its middle, <paramref name="size"/> metres tall; a negative size: the end signs' red bar.</summary>
    private static IEnumerable<Vector2[]> GlyphPolygons(Glyph g, float size)
    {
        if (size < 0)
        {
            // 4.02 / 4.04: a red bar from the lower left to the upper right
            yield return Turn([new(-0.06f, -0.62f), new(0.06f, -0.62f), new(0.06f, 0.62f), new(-0.06f, 0.62f)], -0.62f);
            yield break;
        }
        float s = size;
        // an upright arrow in a unit box: the shaft and the head
        Vector2[] shaft = [new(-0.11f, -0.5f), new(0.11f, -0.5f), new(0.11f, 0.12f), new(-0.11f, 0.12f)];
        Vector2[] head = [new(-0.32f, 0.08f), new(0.32f, 0.08f), new(0f, 0.5f)];
        switch (g)
        {
            case Glyph.Up or Glyph.UpRight or Glyph.Down or Glyph.DownLeft or Glyph.DownRight:
            {
                float turn = g switch { Glyph.UpRight => -0.95f, Glyph.Down => MathF.PI, Glyph.DownLeft => 2.4f, Glyph.DownRight => -2.4f, _ => 0f };
                yield return Scale(Turn(shaft, turn), s);
                yield return Scale(Turn(head, turn), s);
                break;
            }
            case Glyph.Fork:
            {
                // the stem, and two arms turned out with their heads
                yield return Scale([new(-0.09f, -0.5f), new(0.09f, -0.5f), new(0.09f, 0f), new(-0.09f, 0f)], s);
                foreach (float turn in new[] { 0.65f, -0.65f })
                {
                    var arm = Turn([new(-0.08f, -0.05f), new(0.08f, -0.05f), new(0.08f, 0.3f), new(-0.08f, 0.3f)], turn);
                    var tip = Turn([new(-0.2f, 0.27f), new(0.2f, 0.27f), new(0f, 0.52f)], turn);
                    var shift = new Vector2(0, 0.02f);
                    yield return Scale(arm.Select(p => p + shift).ToArray(), s);
                    yield return Scale(tip.Select(p => p + shift).ToArray(), s);
                }
                break;
            }
            case Glyph.ExitPictogram:
            {
                // the carriageway's two slanted edges, the exit's curve as a bar and its oblique arrow
                yield return Scale([new(-0.5f, -0.5f), new(-0.36f, -0.5f), new(-0.24f, 0.5f), new(-0.32f, 0.5f)], s);
                yield return Scale([new(-0.22f, -0.5f), new(-0.08f, -0.5f), new(-0.06f, 0.5f), new(-0.12f, 0.5f)], s);
                yield return Scale(Turn(shaft, -0.75f).Select(p => p * 0.8f + new Vector2(0.18f, -0.02f)).ToArray(), s);
                yield return Scale(Turn(head, -0.75f).Select(p => p * 0.8f + new Vector2(0.18f, -0.02f)).ToArray(), s);
                break;
            }
            case Glyph.Motorway:
            {
                // SSV 4.01 simplified: a bridge (deck and two piers) over a road narrowing away
                yield return Scale([new(-0.5f, 0.18f), new(0.5f, 0.18f), new(0.5f, 0.32f), new(-0.5f, 0.32f)], s);
                yield return Scale([new(-0.42f, -0.5f), new(-0.3f, -0.5f), new(-0.3f, 0.18f), new(-0.42f, 0.18f)], s);
                yield return Scale([new(0.3f, -0.5f), new(0.42f, -0.5f), new(0.42f, 0.18f), new(0.3f, 0.18f)], s);
                yield return Scale([new(-0.2f, -0.5f), new(-0.12f, -0.5f), new(-0.04f, 0.1f), new(-0.07f, 0.1f)], s);
                yield return Scale([new(0.12f, -0.5f), new(0.2f, -0.5f), new(0.07f, 0.1f), new(0.04f, 0.1f)], s);
                break;
            }
            case Glyph.Car:
            {
                // SSV 4.03 simplified: a car from the side
                yield return Scale([new(-0.5f, -0.15f), new(0.5f, -0.15f), new(0.5f, 0.08f), new(-0.5f, 0.08f)], s);
                yield return Scale([new(-0.28f, 0.08f), new(0.22f, 0.08f), new(0.12f, 0.3f), new(-0.2f, 0.3f)], s);
                foreach (float x in new[] { -0.3f, 0.3f })
                    yield return Scale([new(x - 0.1f, -0.28f), new(x + 0.1f, -0.28f), new(x + 0.1f, -0.1f), new(x - 0.1f, -0.1f)], s);
                break;
            }
        }
    }

    private static Vector2[] Turn(Vector2[] poly, float radians) => poly.Select(p => p.Rotated(radians)).ToArray();
    private static Vector2[] Scale(Vector2[] poly, float s) => poly.Select(p => p * s).ToArray();

    // ---- words and collision ---------------------------------------------------------------------------------------------------

    /// <summary>The words on the tile's motorway signs (Label3Ds beside the road mesh); null when it has none.</summary>
    public static List<RoadSignBuilder.Label>? Labels(RoadTile tile)
    {
        List<RoadSignBuilder.Label>? labels = null;
        foreach (var s in tile.MotorwaySigns)
        {
            var (_, front, _) = Frame(s);
            IEnumerable<(Layout L, Func<float, float, float, Vector3> At)> panels = s.Overhead ? GantryPanels(s) : [(Lay(s), Placer(s, Lay(s)))];
            foreach (var (l, at) in panels)
                foreach (var part in l.Parts)
                {
                    switch (part)
                    {
                        case Words w when w.Text.Length > 0:
                        {
                            // the letters shrink to fit their width (a long name); a label's em is 0.1 m at scale 1
                            float em = MathF.Min(w.Em, w.Width / MathF.Max(1f, w.Text.Length * 0.56f));
                            (labels ??= new()).Add(new RoadSignBuilder.Label(at(w.U, w.V, 6 * Layer), front, w.Text, w.Width + 1f,
                                w.Dark ? Black : White, em / 0.1f));
                            break;
                        }
                        case Shield sh:
                        {
                            string number = sh.Ref.TrimStart('A', 'E').Trim();
                            (labels ??= new()).Add(new RoadSignBuilder.Label(at(sh.U, sh.V, (sh.Z + 4) * Layer), front, number, 1f, White, 3.2f));
                            break;
                        }
                    }
                }
        }
        return labels;
    }

    /// <summary>Collision triangles for the posts and gantry legs: what a vehicle can hit (the panels are above it).</summary>
    public static void CollisionFaces(RoadTile tile, List<Vector3> faces)
    {
        foreach (var s in tile.MotorwaySigns)
        {
            var (foot, front, right) = Frame(s);
            if (s.Overhead)
            {
                Column(faces, foot, front, right, LegHalf, 6f);
                Column(faces, new Vector3(s.EndX, s.EndY, s.EndZ), front, right, LegHalf, 6f);
                continue;
            }
            var l = Lay(s);
            var place = Placer(s, l);
            var posts = l.Width > 1.5f ? new[] { l.Width * 0.2f, l.Width * 0.8f } : new[] { l.Width * 0.5f };
            foreach (float u in posts)
            {
                var p = place(u, 0, -Depth - PostHalf);
                Column(faces, new Vector3(p.X, foot.Y, p.Z), front, right, PostHalf, s.Bottom + 1f);
            }
        }
    }

    private static void Column(List<Vector3> faces, Vector3 foot, Vector3 front, Vector3 right, float half, float height)
    {
        var corners = new[] { front * half + right * half, front * half - right * half, -front * half - right * half, -front * half + right * half };
        for (int k = 0; k < 4; k++)
        {
            var a0 = foot + corners[k] + Vector3.Down * 1f;
            var b0 = foot + corners[(k + 1) % 4] + Vector3.Down * 1f;
            var a1 = foot + corners[k] + Vector3.Up * height;
            var b1 = foot + corners[(k + 1) % 4] + Vector3.Up * height;
            faces.Add(a0); faces.Add(b0); faces.Add(b1);
            faces.Add(a0); faces.Add(b1); faces.Add(a1);
        }
    }

    /// <summary>The road mesh's lists under construction, and the few shapes this builder makes.</summary>
    private readonly record struct Mesh(List<Vector3> V, List<Color> C, List<Vector2> Uv, List<Vector2> Uv2, List<int> I)
    {
        public void Polygon(Vector3[] ring, Color colour)
        {
            var c = colour.SrgbToLinear();
            int start = V.Count;
            foreach (var p in ring) { V.Add(p); C.Add(c); Uv.Add(Vector2.Zero); Uv2.Add(Vector2.Zero); }
            for (int i = 1; i + 1 < ring.Length; i++) { I.Add(start); I.Add(start + i); I.Add(start + i + 1); }
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour) => Polygon([a, b, c, d], colour);

        /// <summary>A flat box: the face a-b-c-d and the same moved by <paramref name="thick"/>, joined round its edge.</summary>
        public void Slab(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 thick, Color colour)
        {
            Quad(a, b, c, d, colour);
            Quad(a + thick, b + thick, c + thick, d + thick, colour);
            Vector3[] ring = [a, b, c, d];
            for (int k = 0; k < 4; k++)
            {
                var p = ring[k];
                var q = ring[(k + 1) % 4];
                Quad(p, q, q + thick, p + thick, colour);
            }
        }

        /// <summary>A square bar from <paramref name="from"/> to <paramref name="to"/> (upright, or level with <paramref name="horizontal"/>), <paramref name="half"/> its half side.</summary>
        public void Box(Vector3 from, Vector3 to, Vector3 front, float half, Color colour, bool horizontal = false)
        {
            var e1 = (horizontal ? front : front.Cross(Vector3.Up).Normalized()) * half;
            var e2 = (horizontal ? Vector3.Up : front) * half;
            var run = to - from;
            Vector3[] c0 = [from + e1 + e2, from - e1 + e2, from - e1 - e2, from + e1 - e2];
            for (int k = 0; k < 4; k++)
            {
                var a = c0[k];
                var b = c0[(k + 1) % 4];
                Quad(a, b, b + run, a + run, colour);
            }
            Quad(c0[0], c0[1], c0[2], c0[3], colour);
            Quad(c0[0] + run, c0[1] + run, c0[2] + run, c0[3] + run, colour);
        }
    }
}
