using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// Ontario's houses (#2226, P6b of #2183; docs/notes/terrain/ontario-houses.md): where a tile's rules profile names the
// Ontario catalogue, each building is dressed by OntarioHouses (wall and roof colours, the facade code the shader reads in
// the wall colour's alpha) and its front door gets the catalogue's parts: a porch on columns, a gabled dormer over it, an
// attached double garage's door beside it. All of them are built with the tile's mesh, once: nothing here moves.
public static partial class BuildingMeshBuilder
{
    /// <summary>Whether a tile's buildings are drawn from Ontario's catalogue (its leaf's rules profile, #2216).</summary>
    public static bool OntarioCatalogue(BuildingTile tile) => RulesProfile.Of(tile.Profile).Houses == HouseCatalogue.Ontario;

    /// <summary>A building's Ontario style, from its record, its plan area seen from above and whether its roof is pitched.</summary>
    public static OntarioStyle OntarioStyleOf(Building b, int index)
    {
        float plan = 0f, cx = 0f, cz = 0f;
        bool pitched = false;
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            float area = 0.5f * Mathf.Abs((c.X - a.X) * (d.Z - a.Z) - (c.Z - a.Z) * (d.X - a.X));
            if (area < 0.005f || (a.Y + c.Y + d.Y) / 3f < b.MinY + 1f) continue; // a wall, or the floor
            plan += area;
            cx += a.X;
            cz += a.Z;
            pitched |= PitchedRoof(a, c, d, out _, out _);
        }
        var facts = new OntarioHouses.Facts(b.Kind, b.YearBuilt, b.Floors, plan, b.MaxY - b.MinY, pitched,
            OntarioHouses.Seed(index, b.Triangles.Length > 0 ? b.Triangles[0] : 0f, b.Triangles.Length > 2 ? b.Triangles[2] : 0f));
        return OntarioHouses.Pick(facts);
    }

    /// <summary>Each building's Ontario style, or null for a tile outside the catalogue.</summary>
    public static OntarioStyle[]? OntarioStyles(BuildingTile tile)
    {
        if (!OntarioCatalogue(tile)) return null;
        var styles = new OntarioStyle[tile.Buildings.Count];
        for (int i = 0; i < styles.Length; i++) styles[i] = OntarioStyleOf(tile.Buildings[i], i);
        return styles;
    }

    /// <summary>Whether any of a building's roof faces is pitched (shingles; a flat one is a membrane).</summary>
    private static bool StyleRoofPitched(Building b)
    {
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            if (PitchedRoof(a, c, d, out _, out _)) return true;
        }
        return false;
    }

    /// <summary>The seed a building's colours are picked by (the same as <see cref="OntarioStyleOf"/>'s).</summary>
    private static uint OntarioSeed(Building b, int index) =>
        OntarioHouses.Seed(index, b.Triangles.Length > 0 ? b.Triangles[0] : 0f, b.Triangles.Length > 2 ? b.Triangles[2] : 0f);

    /// <summary>
    /// A porch in front of a door (in the door's frame: along the wall, up from the sill, out): its ends along the wall,
    /// its depth, the height its columns carry the roof at, and the deck's foot (down to the ground the stoop reaches).
    /// </summary>
    public readonly record struct Porch(float A0, float A1, float Depth, float ColumnTop, float Bottom);

    /// <summary>The porch this main door gets, or null: not a porch style, no front wall wide enough, or no room under the eave.</summary>
    public static Porch? PorchOf(BuildingTile tile, OntarioStyle[]? styles, DoorSpot d)
    {
        if (styles == null || d.Slot != 0 || d.Width <= 0 || d.Index < 0 || d.Index >= styles.Length
            || !OntarioHouses.HasPorch(styles[d.Index]) || Interiors.DoorLeaf.RollsUp(d.Hang)) return null;
        var b = tile.Buildings[d.Index];
        var (lo, hi) = FrontSpan(b, d);
        float a0 = Mathf.Max(lo + 0.1f, -2.8f), a1 = Mathf.Min(hi - 0.1f, 2.8f);
        if (a1 - a0 < d.Width + 1.2f) return null;
        float columnTop = d.Height + 0.4f;
        // the porch roof's back edge (0.45 m over the columns' tops) stays under the eave over the door
        float eave = EaveAbove(b, d);
        if (columnTop + 0.6f > eave) return null;
        return new Porch(a0, a1, 2.2f, columnTop, -d.Steps * d.Rise - 0.3f);
    }

    /// <summary>
    /// The stretch of the door's own wall plane round the door, along the wall (metres either side of the door's middle):
    /// the union of the wall triangles in that plane, the part that holds the door.
    /// </summary>
    private static (float Lo, float Hi) FrontSpan(Building b, DoorSpot d)
    {
        var t = new Vector3(-d.Outward.Z, 0, d.Outward.X);
        var spans = new List<(float, float)>();
        for (int k = 0; k < b.TriangleCount; k++)
        {
            var (a, c, e) = b.Tri(k);
            var n = (c - a).Cross(e - a);
            var flat = new Vector2(n.X, n.Z);
            if (flat.LengthSquared() < 1e-8f || Mathf.Abs(n.Y) > 0.1f * n.Length()) continue;
            flat = flat.Normalized();
            if (Mathf.Abs(flat.X * d.Outward.X + flat.Y * d.Outward.Z) < 0.98f) continue;
            if (Mathf.Abs((a - d.Position).Dot(d.Outward)) > 0.3f) continue;
            float u0 = float.MaxValue, u1 = float.MinValue;
            foreach (var p in new[] { a, c, e })
            {
                float u = (p - d.Position).Dot(t);
                u0 = Mathf.Min(u0, u);
                u1 = Mathf.Max(u1, u);
            }
            spans.Add((u0, u1));
        }
        spans.Sort();
        // grow the stretch round 0 through every span touching it (5 cm slack)
        float lo = 0f, hi = 0f;
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var (s0, s1) in spans)
                if (s0 <= hi + 0.05f && s1 >= lo - 0.05f && (s0 < lo || s1 > hi))
                {
                    lo = Mathf.Min(lo, s0);
                    hi = Mathf.Max(hi, s1);
                    grew = true;
                }
        }
        return (lo, hi);
    }

    /// <summary>The wall's height over the door's sill where the roof meets it above the door (the lowest roof point within a metre of it).</summary>
    private static float EaveAbove(Building b, DoorSpot d)
    {
        float eave = b.MaxY - d.Position.Y;
        var at = new Vector2(d.Position.X, d.Position.Z);
        for (int k = 0; k < b.TriangleCount; k++)
        {
            var (a, c, e) = b.Tri(k);
            if (!IsRoof(a, c, e, float.MaxValue)) continue;
            foreach (var p in new[] { a, c, e })
                if (new Vector2(p.X, p.Z).DistanceTo(at) < 3.5f) eave = Mathf.Min(eave, p.Y - d.Position.Y);
        }
        return eave;
    }

    private static readonly Color PorchDeck = new Color(0.56f, 0.53f, 0.49f).SrgbToLinear();
    private static readonly Color Trim = new Color(0.93f, 0.93f, 0.91f).SrgbToLinear();
    private static readonly Color Glass = new Color(0.12f, 0.15f, 0.19f).SrgbToLinear();
    private static readonly Color GarageDoor = new Color(0.90f, 0.89f, 0.86f).SrgbToLinear();

    /// <summary>The Ontario parts at every main door of a dressed building: porch, dormer, garage door.</summary>
    private static void AppendOntarioParts(BuildingTile tile, OntarioStyle[] styles, DoorSpot[] doors,
        List<Vector3> v, List<Color> c, List<float> f)
    {
        foreach (var d in doors)
        {
            if (d.Slot != 0 || d.Width <= 0 || d.Index < 0 || d.Index >= styles.Length || !Drawn(tile.Buildings[d.Index])) continue;
            var b = tile.Buildings[d.Index];
            var style = styles[d.Index];
            var roof = OntarioHouses.Roof(style, true, OntarioSeed(b, d.Index)).SrgbToLinear();
            var frame = new DoorFrame(d, v, c, f);
            if (PorchOf(tile, styles, d) is { } porch) AppendPorch(frame, d, porch, roof);
            if (OntarioHouses.HasDormer(style)) AppendDormer(b, d, roof, v, c, f);
            if (OntarioHouses.HasGarage(style)) AppendGarageDoor(b, d, frame);
        }
    }

    /// <summary>Boxes and quads in a door's frame (along, up, out), both windings, as <c>AppendDoor</c> draws them.</summary>
    private readonly struct DoorFrame(DoorSpot d, List<Vector3> v, List<Color> c, List<float> f)
    {
        private readonly Vector3 _t = new(-d.Outward.Z, 0, d.Outward.X);

        public Vector3 P(float along, float up, float out_) => d.Position + _t * along + Vector3.Up * up + d.Outward * out_;

        public void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 dd, Color col)
        {
            v.Add(a); v.Add(b); v.Add(cc); v.Add(a); v.Add(cc); v.Add(dd);
            v.Add(a); v.Add(cc); v.Add(b); v.Add(a); v.Add(dd); v.Add(cc);
            for (int i = 0; i < 12; i++) { c.Add(col); f.Add(0f); }
        }

        public void Box(float a0, float a1, float u0, float u1, float o0, float o1, Color col)
        {
            var side = col * 0.85f;
            Quad(P(a0, u0, o1), P(a1, u0, o1), P(a1, u1, o1), P(a0, u1, o1), col);   // face
            Quad(P(a0, u1, o0), P(a1, u1, o0), P(a1, u1, o1), P(a0, u1, o1), col);   // top
            Quad(P(a0, u0, o0), P(a0, u1, o0), P(a0, u1, o1), P(a0, u0, o1), side);  // ends
            Quad(P(a1, u0, o0), P(a1, u0, o1), P(a1, u1, o1), P(a1, u1, o0), side);
            Quad(P(a0, u0, o0), P(a1, u0, o0), P(a1, u0, o1), P(a0, u0, o1), side * 0.8f);
        }
    }

    /// <summary>The deck's boxes (and its front steps) in the door's frame: the mesh and the collision both read these.</summary>
    private static IEnumerable<(float A0, float A1, float U0, float U1, float O0, float O1)> PorchDeckBoxes(DoorSpot d, Porch p)
    {
        // the deck 2 cm over the sill (the stoop's top tread is level with it, under it)
        yield return (p.A0, p.A1, p.Bottom, 0.02f, 0f, p.Depth);
        // the steps down from its front, the door's own stoop moved out to the deck's edge
        foreach (var (a0, a1, u0, u1, o0, o1) in StoopBoxes(d))
            yield return (a0, a1, u0, u1 - d.Rise, p.Depth + o0, p.Depth + o1 - 0.1f);
    }

    private static void AppendPorch(DoorFrame fr, DoorSpot d, Porch p, Color roof)
    {
        foreach (var (a0, a1, u0, u1, o0, o1) in PorchDeckBoxes(d, p)) fr.Box(a0, a1, u0, u1, o0, o1, PorchDeck);
        // columns at the front corners, one more every 2.6 m between them
        int bays = Math.Max(1, Mathf.RoundToInt((p.A1 - p.A0 - 0.3f) / 2.6f));
        for (int i = 0; i <= bays; i++)
        {
            float a = Mathf.Lerp(p.A0 + 0.15f, p.A1 - 0.15f, i / (float)bays);
            fr.Box(a - 0.11f, a + 0.11f, 0.02f, p.ColumnTop, p.Depth - 0.32f, p.Depth - 0.1f, Trim);
            // a low railing between this column and the next, not across the steps' gap
            if (i < bays)
            {
                float b = Mathf.Lerp(p.A0 + 0.15f, p.A1 - 0.15f, (i + 1) / (float)bays);
                float gap0 = -d.Width / 2 - 0.25f, gap1 = d.Width / 2 + 0.25f;
                foreach (var (r0, r1) in new[] { (a + 0.11f, Mathf.Min(b - 0.11f, gap0)), (Mathf.Max(a + 0.11f, gap1), b - 0.11f) })
                    if (r1 - r0 > 0.3f)
                    {
                        fr.Box(r0, r1, 0.85f, 0.92f, p.Depth - 0.25f, p.Depth - 0.17f, Trim);
                        fr.Box(r0, r1, 0.12f, 0.17f, p.Depth - 0.25f, p.Depth - 0.17f, Trim);
                    }
            }
        }
        // the beam over the columns and the roof: a slab falling from the wall to past the columns
        fr.Box(p.A0 + 0.04f, p.A1 - 0.04f, p.ColumnTop, p.ColumnTop + 0.22f, p.Depth - 0.34f, p.Depth - 0.08f, Trim);
        float back = p.ColumnTop + 0.6f, front = p.ColumnTop + 0.2f, over = p.Depth + 0.25f;
        fr.Quad(fr.P(p.A0 - 0.15f, back, 0f), fr.P(p.A1 + 0.15f, back, 0f), fr.P(p.A1 + 0.15f, front, over), fr.P(p.A0 - 0.15f, front, over), roof);
        fr.Quad(fr.P(p.A0 - 0.15f, back - 0.1f, 0f), fr.P(p.A1 + 0.15f, back - 0.1f, 0f), fr.P(p.A1 + 0.15f, front - 0.1f, over), fr.P(p.A0 - 0.15f, front - 0.1f, over), Trim);
        fr.Quad(fr.P(p.A0 - 0.15f, front - 0.1f, over), fr.P(p.A1 + 0.15f, front - 0.1f, over), fr.P(p.A1 + 0.15f, front, over), fr.P(p.A0 - 0.15f, front, over), Trim);
    }

    /// <summary>
    /// A gabled dormer on the roof plane facing the door's street, if it is steep enough (24°) and deep enough: a front wall
    /// with a window, cheeks and a little roof running back into the main roof, which hides their back.
    /// </summary>
    private static void AppendDormer(Building b, DoorSpot d, Color roof, List<Vector3> v, List<Color> c, List<float> f)
    {
        // the biggest pitched plane whose slope rises away from the street
        var planes = new Dictionary<(int, int, int, int), (Vector3 Up, Vector3 Sum, float Area, float S0, float S1)>();
        for (int k = 0; k < b.TriangleCount; k++)
        {
            var (a, cc, e) = b.Tri(k);
            if (!PitchedRoof(a, cc, e, out var up, out var key)) continue;
            if (new Vector3(up.X, 0, up.Z).Normalized().Dot(d.Outward) > -0.8f) continue;
            float area = 0.5f * (cc - a).Cross(e - a).Length();
            float s0 = Mathf.Min(a.Dot(up), Mathf.Min(cc.Dot(up), e.Dot(up))), s1 = Mathf.Max(a.Dot(up), Mathf.Max(cc.Dot(up), e.Dot(up)));
            planes[key] = planes.TryGetValue(key, out var pl)
                ? (up, pl.Sum + (a + cc + e) / 3f * area, pl.Area + area, Mathf.Min(pl.S0, s0), Mathf.Max(pl.S1, s1))
                : (up, (a + cc + e) / 3f * area, area, s0, s1);
        }
        if (planes.Count == 0) return;
        var best = planes.Values.MaxBy(p => p.Area);
        if (best.Area < 25f) return;
        var upS = best.Up;
        float horiz = new Vector2(upS.X, upS.Z).Length();
        if (horiz < 1e-3f || upS.Y / horiz < 0.45f) return;
        float tan = upS.Y / horiz;
        var centre = best.Sum / best.Area;
        float slopeLen = best.S1 - best.S0;
        // the front a third of the way up the slope, over the plane's middle along its eave
        var front = centre + upS * (best.S0 + 0.3f * slopeLen - centre.Dot(upS));
        const float halfW = 0.9f, wallH = 1.15f, gable = 0.55f;
        float depth = (wallH + gable) / tan + 0.25f;
        if (depth > 0.7f * slopeLen * horiz) return;
        var outward = -new Vector3(upS.X, 0, upS.Z) / horiz;
        var along = new Vector3(-outward.Z, 0, outward.X);
        Vector3 P(float a, float u, float o) => front + along * a + Vector3.Up * u + outward * o;
        var fr = new DoorFrame(d, v, c, f);
        // front wall, gable, cheeks
        fr.Quad(P(-halfW, -0.4f, 0), P(halfW, -0.4f, 0), P(halfW, wallH, 0), P(-halfW, wallH, 0), Trim);
        int at = v.Count;
        v.Add(P(-halfW, wallH, 0)); v.Add(P(halfW, wallH, 0)); v.Add(P(0, wallH + gable, 0));
        v.Add(P(-halfW, wallH, 0)); v.Add(P(0, wallH + gable, 0)); v.Add(P(halfW, wallH, 0));
        for (int i = 0; i < 6; i++) { c.Add(Trim); f.Add(0f); }
        foreach (float s in new[] { -halfW, halfW })
            fr.Quad(P(s, -0.4f, 0), P(s, -0.4f, -depth), P(s, wallH, -depth), P(s, wallH, 0), roof * 1.15f);
        // its roof, two slopes from just past the cheeks to the ridge, running back into the main roof
        fr.Quad(P(-halfW - 0.15f, wallH - 0.08f, 0.2f), P(0, wallH + gable + 0.05f, 0.2f), P(0, wallH + gable + 0.05f, -depth), P(-halfW - 0.15f, wallH - 0.08f, -depth), roof);
        fr.Quad(P(halfW + 0.15f, wallH - 0.08f, 0.2f), P(0, wallH + gable + 0.05f, 0.2f), P(0, wallH + gable + 0.05f, -depth), P(halfW + 0.15f, wallH - 0.08f, -depth), roof);
        // a sash window: white frame, dark glass, the meeting rail
        fr.Quad(P(-0.5f, 0.05f, 0.02f), P(0.5f, 0.05f, 0.02f), P(0.5f, 1.0f, 0.02f), P(-0.5f, 1.0f, 0.02f), Trim);
        fr.Quad(P(-0.42f, 0.12f, 0.03f), P(0.42f, 0.12f, 0.03f), P(0.42f, 0.93f, 0.03f), P(-0.42f, 0.93f, 0.03f), Glass);
        fr.Quad(P(-0.42f, 0.5f, 0.04f), P(0.42f, 0.5f, 0.04f), P(0.42f, 0.55f, 0.04f), P(-0.42f, 0.55f, 0.04f), Trim);
        _ = at;
    }

    /// <summary>
    /// An attached double garage's door (4.9 x 2.15 m, four raised panels) on the door's wall beside it, on whichever side
    /// has the room; none where neither has.
    /// </summary>
    private static void AppendGarageDoor(Building b, DoorSpot d, DoorFrame fr)
    {
        var (lo, hi) = FrontSpan(b, d);
        const float w = 4.9f, h = 2.15f;
        float near = d.Width / 2 + 0.8f;
        float centre;
        if (hi - near >= w + 0.4f) centre = near + w / 2;
        else if (-lo - near >= w + 0.4f) centre = -near - w / 2;
        else return;
        float floor = -d.Steps * d.Rise;
        if (EaveAbove(b, d) - floor < h + 0.3f) return;
        float a0 = centre - w / 2, a1 = centre + w / 2;
        fr.Box(a0 - 0.1f, a1 + 0.1f, floor, floor + h + 0.1f, 0f, 0.05f, Trim);
        fr.Quad(fr.P(a0, floor, 0.06f), fr.P(a1, floor, 0.06f), fr.P(a1, floor + h, 0.06f), fr.P(a0, floor + h, 0.06f), GarageDoor);
        // the panels' grooves: three across, and the stiles between four columns of panels
        for (int i = 1; i < 4; i++)
        {
            float u = floor + h * i / 4f;
            fr.Quad(fr.P(a0, u - 0.02f, 0.065f), fr.P(a1, u - 0.02f, 0.065f), fr.P(a1, u + 0.02f, 0.065f), fr.P(a0, u + 0.02f, 0.065f), GarageDoor * 0.72f);
        }
        for (int i = 1; i < 8; i++)
        {
            float a = a0 + w * i / 8f;
            fr.Quad(fr.P(a - 0.015f, floor, 0.065f), fr.P(a + 0.015f, floor, 0.065f), fr.P(a + 0.015f, floor + h, 0.065f), fr.P(a - 0.015f, floor + h, 0.065f), GarageDoor * 0.86f);
        }
    }

    /// <summary>
    /// The porches' decks and steps as collision faces, both windings, so a walker climbs onto a porch and does not sink
    /// through its deck. Like <see cref="StoopFaces"/>; the columns and the roof are drawn, not collided.
    /// </summary>
    public static Vector3[] PorchFaces(BuildingTile? tile, DoorSpot[]? doors)
    {
        if (tile == null || doors == null || OntarioStyles(tile) is not { } styles) return [];
        var faces = new List<Vector3>();
        foreach (var d in doors)
        {
            if (PorchOf(tile, styles, d) is not { } p) continue;
            var t = new Vector3(-d.Outward.Z, 0, d.Outward.X);
            Vector3 P(float along, float up, float o) => d.Position + t * along + Vector3.Up * up + d.Outward * o;
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 e)
            {
                faces.AddRange([a, b, c, a, c, e]);
                faces.AddRange([a, c, b, a, e, c]);
            }
            foreach (var (a0, a1, u0, u1, o0, o1) in PorchDeckBoxes(d, p))
            {
                Quad(P(a0, u1, o0), P(a1, u1, o0), P(a1, u1, o1), P(a0, u1, o1));   // top
                Quad(P(a0, u0, o1), P(a1, u0, o1), P(a1, u1, o1), P(a0, u1, o1));   // front
                Quad(P(a0, u0, o0), P(a0, u1, o0), P(a0, u1, o1), P(a0, u0, o1));   // ends
                Quad(P(a1, u0, o0), P(a1, u0, o1), P(a1, u1, o1), P(a1, u1, o0));
            }
        }
        return faces.ToArray();
    }
}
