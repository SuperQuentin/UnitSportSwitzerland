using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Road bridges as Swiss structures (#2194): a deck with cantilevers over a box (or rib), an edge
/// beam (Konsolkopf) at each side, a Leitmauer on a motorway's, piers placed by span, abutments and
/// expansion joints at the structure's real ends. Numbers and sources: <c>docs/notes/tools/bridge-structures.md</c>.
///
/// <para>
/// Runs on the tile's worker with the rest of <see cref="RoadMeshBuilder"/>: arrays only. Each
/// carriageway is its own deck, as on the real twin viaducts; where a twin deck runs beside it the
/// edge beam on that side narrows so the two leave the ASTRA gap between them.
/// </para>
/// </summary>
public static class BridgeBuilder
{
    /// <summary>The slope that collides at a deck's free end, metres: as far as the end may hang over the ground and still be walked onto.</summary>
    public const float ApronLength = 1.4f, ApronDrop = 0.6f;

    /// <summary>
    /// Where no other deck goes on, a slope down into the ground, for collision only: a deck's lift over its road and a few centimetres of the
    /// data are more than a foot climbs (#2999).
    /// </summary>
    /// <param name="ends">Both ends of every deck of the tile, this one's too.</param>
    public static void EndSlopes(IReadOnlyList<Vector3> line, Vector3[] left, Vector3[] right, IReadOnlyList<Vector3> ends, List<Vector3> faces)
    {
        int n = line.Count;
        foreach (var (end, before) in new[] { (0, 1), (n - 1, n - 2) })
        {
            int met = 0;
            foreach (var p in ends) if (p.DistanceSquaredTo(line[end]) < 0.25f) met++;
            var away = line[end] - line[before];
            away.Y = 0;
            if (met > 1 || away.LengthSquared() < 1e-8f) continue;
            var down = away.Normalized() * ApronLength + Vector3.Down * ApronDrop;
            var (l, r) = (left[end], right[end]);
            faces.Add(l); faces.Add(r); faces.Add(l + down);
            faces.Add(r); faces.Add(r + down); faces.Add(l + down);
        }
    }

    /// <summary>Ground height at a tile-local (x, z), or null where none is known.</summary>
    public delegate float GroundAt(float x, float z);

    public enum Kind : byte
    {
        /// <summary>Footbridges and railways: the plain slab and parapets of <see cref="RoadMeshBuilder"/>.</summary>
        Plain,
        /// <summary>Motorway, expressway and ramp decks (Hochleistungsstrassen): 0.70 m edge beams and a Leitmauer.</summary>
        Motorway,
        /// <summary>Every other road's deck: 0.50 m edge beams and a parapet on them.</summary>
        Road,
    }

    // ---- cross section (ASTRA 12004 Teil 4, 11001; see the note) ----------------------------------------

    /// <summary>Konsolkopf width on a Hochleistungsstrasse (ASTRA 12004 Teil 4, Tab. 4.3).</summary>
    public const float EdgeBeamMotorway = 0.70f;
    /// <summary>Konsolkopf width on other roads (Tab. 4.3).</summary>
    public const float EdgeBeamRoad = 0.50f;
    /// <summary>The narrowest edge beam twin decks may close down to (Tab. 4.3: 500 + 250 mm).</summary>
    public const float EdgeBeamMin = 0.25f;
    /// <summary>Gap left between twin decks' edge beams (12004 Teil 4 §3.2.3: at least 200 mm on new structures).</summary>
    public const float TwinGap = 0.20f;
    /// <summary>Kerb (Anschlag) height of the edge beam over the surfacing (§3.2.3: 70 mm on average).</summary>
    public const float KerbHeight = 0.07f;
    /// <summary>How far the edge beam's face hangs below the road surface (a shadow line under the cantilever).</summary>
    private const float EdgeDepthMotorway = 0.60f, EdgeDepthRoad = 0.45f;
    /// <summary>The edge beam's underside, inward from its face, before the cantilever slab starts.</summary>
    private const float EdgeBeamUnder = 0.35f;
    /// <summary>Cantilever slab thickness at its tip and at the web.</summary>
    private const float CantileverTip = 0.28f, CantileverRoot = 0.45f;

    /// <summary>
    /// Off: a motorway deck's edge carries the concrete Leitmauer (ASTRA system 93). On once the railings work
    /// (#2197) draws ASTRA's steel system (LS 2x150'180-50'100, 1.15 m, ASTRA 11005 §5.2.4) on the Konsolkopf
    /// from <see cref="Decks"/>: the Leitmauer is then left out.
    /// </summary>
    public static readonly bool SteelRailing = false;

    /// <summary>Leitmauer (ASTRA system 93): height over the edge beam, base and crown widths.</summary>
    public const float BarrierHeight = 0.90f;
    private const float BarrierBase = 0.50f, BarrierTop = 0.20f, BarrierToe = 0.12f;

    /// <summary>A plain road bridge's parapet on its edge beam.</summary>
    public const float ParapetHeight = 1.00f;
    private const float ParapetThickness = 0.25f;

    /// <summary>Clear height an overpass leaves over a road under it (ASTRA 11001 §4.1.6: 4.50 + 0.10 m).</summary>
    public const float Clearance = 4.60f;

    /// <summary>A deck is a viaduct (box girder, long spans) where it stands at least this high over the ground.</summary>
    private const float ViaductGap = 10f;

    // ---- colours: concrete, lit faces lighter ------------------------------------------------------------

    // the Cartoon grade lifts these a long way: the old slab's greys (0.30-0.52) are where they read as concrete
    private static readonly Color EdgeBeamColor = new(0.54f, 0.53f, 0.50f);
    private static readonly Color BarrierColor = new(0.60f, 0.59f, 0.56f);
    private static readonly Color CantileverColor = new(0.30f, 0.29f, 0.28f);
    private static readonly Color WebColor = new(0.42f, 0.41f, 0.39f);
    private static readonly Color BottomColor = new(0.26f, 0.25f, 0.24f);
    private static readonly Color PierColor = new(0.46f, 0.45f, 0.42f);
    private static readonly Color BearingColor = new(0.18f, 0.18f, 0.19f);
    private static readonly Color AbutmentColor = new(0.44f, 0.43f, 0.40f);
    private static readonly Color JointColor = new(0.20f, 0.20f, 0.21f);

    public static Kind KindOf(RoadSegment seg) => seg.Class switch
    {
        RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp => Kind.Motorway,
        RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane or RoadClass.Track
            or RoadClass.Link or RoadClass.Square or RoadClass.Unknown => Kind.Road,
        _ => Kind.Plain,
    };

    /// <summary>The structure's dimensions for one deck, decided once per segment.</summary>
    public readonly record struct Section(Kind Kind, float Half, float EdgeBeam, float EdgeDepth, float Depth,
        float BoxTopHalf, float BoxBottomHalf, float Span);

    /// <summary>
    /// One bridge segment's deck: its line (lifted to the road surface), the lateral unit vector at
    /// each point (to the right of the point order), and each side's edge-beam width there.
    /// </summary>
    public sealed class Deck
    {
        public required RoadSegment Seg;
        public required Vector3[] Line;
        public required Vector3[] Side;
        public required float[] BeamLeft, BeamRight;
        public required float[] Station;
        public required bool TrueStart, TrueEnd;
        public Section S;
        public float Length => Station[^1];
    }

    /// <summary>
    /// The decks of a tile's road bridges, with each one's edge beams narrowed beside a twin deck.
    /// Shared by the mesh and the collision so the walkable edge is where the drawn one is.
    /// </summary>
    public static List<Deck> Decks(RoadTile tile, float lift)
    {
        var decks = new List<Deck>();
        foreach (var seg in tile.Segments)
        {
            if ((seg.Flags & RoadFlags.Bridge) == 0 || seg.PointCount < 2 || seg.Slab < 0) continue;
            var kind = KindOf(seg);
            if (kind == Kind.Plain) continue;
            decks.Add(MakeDeck(tile, seg, kind, lift));
        }
        for (int a = 0; a < decks.Count; a++)
            NarrowBesideTwins(decks[a], decks, a);
        return decks;
    }

    private static Deck MakeDeck(RoadTile tile, RoadSegment seg, Kind kind, float lift)
    {
        int n = seg.PointCount;
        var line = new Vector3[n];
        var side = new Vector3[n];
        var station = new float[n];
        for (int i = 0; i < n; i++)
            line[i] = new Vector3(seg.Points[i * 3], seg.Points[i * 3 + 1] + lift, seg.Points[i * 3 + 2]);
        for (int i = 0; i < n; i++)
        {
            // as the road ribbon and the old slab: the chord through the neighbours
            Vector3 f = i == 0 ? line[1] - line[0] : i == n - 1 ? line[n - 1] - line[n - 2] : line[i + 1] - line[i - 1];
            f.Y = 0;
            f = f.LengthSquared() < 1e-8f ? Vector3.Forward : f.Normalized();
            side[i] = new Vector3(-f.Z, 0, f.X);
            if (i > 0) station[i] = station[i - 1] + Flat(line[i] - line[i - 1]);
        }
        float beam = kind == Kind.Motorway ? EdgeBeamMotorway : EdgeBeamRoad;
        var left = new float[n];
        var right = new float[n];
        Array.Fill(left, beam);
        Array.Fill(right, beam);
        return new Deck
        {
            Seg = seg, Line = line, Side = side, BeamLeft = left, BeamRight = right, Station = station,
            TrueStart = IsTrueEnd(tile, seg, 0), TrueEnd = IsTrueEnd(tile, seg, n - 1),
            S = new Section(kind, seg.Width * 0.5f, beam, 0, 0, 0, 0, 0),
        };
    }

    private static float Flat(Vector3 v) => Mathf.Sqrt(v.X * v.X + v.Z * v.Z);

    /// <summary>
    /// A structure's real end (an abutment): not a tile cut, and not where another bridge feature
    /// carries on (a TLM <c>Bruecke</c> ends wherever its attributes change, mid-span included).
    /// </summary>
    public static bool IsTrueEnd(RoadTile tile, RoadSegment seg, int i)
    {
        float x = seg.Points[i * 3], z = seg.Points[i * 3 + 2];
        const float Edge = 0.05f;
        float size = (float)ChunkFormat.TileSizeM;
        if (x <= Edge || z <= Edge || x >= size - Edge || z >= size - Edge) return false;
        foreach (var other in tile.Segments)
        {
            if (ReferenceEquals(other, seg) || (other.Flags & RoadFlags.Bridge) == 0 || other.PointCount < 2) continue;
            for (int k = 0; k < 2; k++)
            {
                int j = k == 0 ? 0 : other.PointCount - 1;
                float dx = other.Points[j * 3] - x, dz = other.Points[j * 3 + 2] - z, dy = other.Points[j * 3 + 1] - seg.Points[i * 3 + 1];
                if (dx * dx + dz * dz < 0.25f && Math.Abs(dy) < 1.5f) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Where a twin deck runs beside this one (the other carriageway, a ramp splitting off), the edge
    /// beam on that side closes down so both leave <see cref="TwinGap"/>, never below <see cref="EdgeBeamMin"/>.
    /// </summary>
    private static void NarrowBesideTwins(Deck deck, List<Deck> all, int self)
    {
        float reach = deck.S.Half + 2 * deck.S.EdgeBeam + TwinGap + 8f;
        for (int i = 0; i < deck.Line.Length; i++)
        {
            var p = deck.Line[i];
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                var dir = deck.Side[i] * sgn;
                float best = float.MaxValue;
                for (int o = 0; o < all.Count; o++)
                {
                    if (o == self) continue;
                    var other = all[o];
                    for (int j = 0; j + 1 < other.Line.Length; j++)
                    {
                        var a = other.Line[j];
                        var b = other.Line[j + 1];
                        if (Math.Abs((a.Y + b.Y) * 0.5f - p.Y) > 1.5f) continue;   // a deck stacked over or under
                        if (RayHit(p, dir, a, b, reach) is not { } t) continue;
                        float edge = t - deck.S.Half - other.S.Half;
                        if (edge < best) best = edge;
                    }
                }
                if (best == float.MaxValue) continue;
                // the room between the two paved edges, shared out evenly
                float w = Math.Clamp((best - TwinGap) * 0.5f, EdgeBeamMin, deck.S.EdgeBeam);
                if (sgn < 0) deck.BeamLeft[i] = Math.Min(deck.BeamLeft[i], w);
                else deck.BeamRight[i] = Math.Min(deck.BeamRight[i], w);
            }
        }
    }

    /// <summary>Plan distance along <paramref name="dir"/> from <paramref name="p"/> to the segment ab, if within reach.</summary>
    private static float? RayHit(Vector3 p, Vector3 dir, Vector3 a, Vector3 b, float reach)
    {
        float ex = b.X - a.X, ez = b.Z - a.Z;
        float den = dir.X * ez - dir.Z * ex;
        if (Math.Abs(den) < 1e-6f) return null;
        float wx = a.X - p.X, wz = a.Z - p.Z;
        float t = (wx * ez - wz * ex) / den;
        float u = (wx * dir.Z - wz * dir.X) / den;
        if (t <= 0 || t > reach || u < 0 || u > 1) return null;
        return t;
    }

    /// <summary>
    /// Appends every road bridge of the tile. <paramref name="ground"/> stands piers and abutments
    /// on the terrain; without it the decks are drawn alone.
    /// </summary>
    public static void Append(RoadTile tile, float lift, GroundAt? ground,
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        var decks = Decks(tile, lift);
        if (decks.Count == 0) return;
        var under = Obstacles(tile);
        var m = new Mesh(vertices, colors, uvs, uv2s, indices);
        foreach (var deck in decks)
        {
            deck.S = Size(deck, ground, under);
            AppendDeck(deck, m);
            if (deck.TrueStart) AppendEnd(deck, 0, ground, m);
            if (deck.TrueEnd) AppendEnd(deck, deck.Line.Length - 1, ground, m);
            if (ground != null) AppendPiers(deck, ground, under, m);
        }
    }

    // ---- sizing ------------------------------------------------------------------------------------------

    /// <summary>A line on the ground a pier may not stand on: a road or railway under the deck.</summary>
    private readonly record struct Obstacle(Vector3[] Line, float Half, bool Motorway);

    private static List<Obstacle> Obstacles(RoadTile tile)
    {
        var list = new List<Obstacle>();
        foreach (var s in tile.Segments)
        {
            if ((s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0 || s.PointCount < 2) continue;
            bool road = s.Class <= RoadClass.Link || s.Class == RoadClass.Square || s.Class == RoadClass.Railway;
            if (!road || s.Class == RoadClass.Path) continue;
            var line = new Vector3[s.PointCount];
            for (int i = 0; i < line.Length; i++) line[i] = new Vector3(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);
            list.Add(new Obstacle(line, s.Width * 0.5f, KindOf(s) == Kind.Motorway));
        }
        return list;
    }

    /// <summary>
    /// The deck's depth and span: a box girder on long spans where it stands high (a viaduct), a
    /// slab with a rib on short ones; never deeper than leaves an overpass's clearance over a road.
    /// </summary>
    private static Section Size(Deck deck, GroundAt? ground, List<Obstacle> under)
    {
        bool motorway = deck.S.Kind == Kind.Motorway;
        float gapMax = 0;
        if (ground != null)
            for (int i = 0; i < deck.Line.Length; i++)
                gapMax = Math.Max(gapMax, deck.Line[i].Y - ground(deck.Line[i].X, deck.Line[i].Z));
        bool viaduct = gapMax >= ViaductGap;
        float depth = motorway ? (viaduct ? 2.2f : 1.3f) : (viaduct ? 1.5f : 0.9f);
        float span = motorway ? (viaduct ? 36f : 24f) : (viaduct ? 28f : 18f);
        // over a road: the deck keeps the clearance under it
        float clear = float.MaxValue;
        for (int i = 0; i < deck.Line.Length; i++)
            foreach (var o in under)
                if (Near(o, deck.Line[i], o.Half + 1f) is { } y)
                    clear = Math.Min(clear, deck.Line[i].Y - y);
        if (clear < float.MaxValue) depth = Math.Clamp(clear - Clearance, 0.6f, depth);
        float edge = motorway ? EdgeDepthMotorway : EdgeDepthRoad;
        if (deck.Seg.Slab > 0) (depth, edge) = (Math.Min(depth, deck.Seg.Slab), Math.Min(edge, deck.Seg.Slab));

        float beam = motorway ? EdgeBeamMotorway : EdgeBeamRoad;
        float half = deck.Seg.Width * 0.5f;
        float deckHalf = half + beam;
        // a box about half the deck's width under a wide deck; a narrow deck is all rib
        float boxTop = Math.Max(deckHalf * 0.5f, Math.Min(deckHalf - 0.6f, 1.6f));
        float boxBottom = Math.Max(boxTop * 0.6f, boxTop - depth * 0.25f);
        return new Section(deck.S.Kind, half, beam, edge, depth, boxTop, boxBottom, span);
    }

    /// <summary>The height of an obstacle's line where it passes within <paramref name="reach"/> of p, in plan.</summary>
    private static float? Near(Obstacle o, Vector3 p, float reach)
    {
        float best = reach * reach;
        float? y = null;
        for (int j = 0; j + 1 < o.Line.Length; j++)
        {
            var a = o.Line[j];
            var b = o.Line[j + 1];
            float ex = b.X - a.X, ez = b.Z - a.Z;
            float len2 = ex * ex + ez * ez;
            float t = len2 < 1e-8f ? 0 : Math.Clamp(((p.X - a.X) * ex + (p.Z - a.Z) * ez) / len2, 0, 1);
            float dx = a.X + ex * t - p.X, dz = a.Z + ez * t - p.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < best) { best = d2; y = a.Y + (b.Y - a.Y) * t; }
        }
        return y;
    }

    // ---- the deck ----------------------------------------------------------------------------------------

    /// <summary>
    /// One side's outline from the paved edge round the edge beam and under the cantilever to the box,
    /// as (outward, up) from the centreline at the road surface; the box bottom joins the two sides.
    /// </summary>
    private static int Outline(in Section s, float beam, Span<Vector2> o)
    {
        float e = s.Half + beam;
        float under = Math.Min(EdgeBeamUnder, beam * 0.7f);
        float tip = Math.Min(CantileverTip, s.Depth * 0.5f);
        float root = Math.Min(CantileverRoot, s.Depth * 0.6f);
        float web = Math.Min(s.BoxTopHalf, e - under - 0.05f);
        float bottom = Math.Min(s.BoxBottomHalf, web);
        int k = 0;
        o[k++] = new Vector2(s.Half, 0);
        o[k++] = new Vector2(s.Half, KerbHeight);
        o[k++] = new Vector2(e, KerbHeight);
        o[k++] = new Vector2(e, -s.EdgeDepth);
        o[k++] = new Vector2(e - under, -s.EdgeDepth);
        o[k++] = new Vector2(e - under, -tip);
        o[k++] = new Vector2(web, -root);
        o[k++] = new Vector2(bottom, -s.Depth);
        return k;
    }

    private static readonly Color[] OutlineColors =
        [EdgeBeamColor, EdgeBeamColor, EdgeBeamColor, EdgeBeamColor, EdgeBeamColor, CantileverColor, WebColor];

    private static void AppendDeck(Deck d, Mesh m)
    {
        int n = d.Line.Length;
        Span<Vector2> la = stackalloc Vector2[8], ra = stackalloc Vector2[8];
        Span<Vector2> lb = stackalloc Vector2[8], rb = stackalloc Vector2[8];
        for (int i = 0; i + 1 < n; i++)
        {
            int k = Outline(d.S, d.BeamLeft[i], la);
            Outline(d.S, d.BeamRight[i], ra);
            Outline(d.S, d.BeamLeft[i + 1], lb);
            Outline(d.S, d.BeamRight[i + 1], rb);
            for (int j = 0; j + 1 < k; j++)
            {
                m.Quad(OutlineColors[j], At(d, i, -1, la[j]), At(d, i, -1, la[j + 1]), At(d, i + 1, -1, lb[j]), At(d, i + 1, -1, lb[j + 1]));
                m.Quad(OutlineColors[j], At(d, i, 1, ra[j]), At(d, i, 1, ra[j + 1]), At(d, i + 1, 1, rb[j]), At(d, i + 1, 1, rb[j + 1]));
            }
            // the box's bottom slab, web foot to web foot
            m.Quad(BottomColor, At(d, i, -1, la[k - 1]), At(d, i, 1, ra[k - 1]), At(d, i + 1, -1, lb[k - 1]), At(d, i + 1, 1, rb[k - 1]));
            AppendTopping(d, i, -1, m);
            AppendTopping(d, i, 1, m);
        }
    }

    /// <summary>A point of a side's outline at deck point i: <paramref name="o"/> is (outward, up).</summary>
    private static Vector3 At(Deck d, int i, int sgn, Vector2 o) =>
        d.Line[i] + d.Side[i] * (sgn * o.X) + new Vector3(0, o.Y, 0);

    /// <summary>What stands on the edge beam: a motorway's Leitmauer, another road's parapet.</summary>
    private static void AppendTopping(Deck d, int i, int sgn, Mesh m)
    {
        float ba = sgn < 0 ? d.BeamLeft[i] : d.BeamRight[i];
        float bb = sgn < 0 ? d.BeamLeft[i + 1] : d.BeamRight[i + 1];
        Span<Vector2> pa = stackalloc Vector2[5];
        Span<Vector2> pb = stackalloc Vector2[5];
        int k = Topping(d.S, ba, pa);
        Topping(d.S, bb, pb);
        for (int j = 0; j + 1 < k; j++)
            m.Quad(BarrierColor, At(d, i, sgn, pa[j]), At(d, i, sgn, pa[j + 1]), At(d, i + 1, sgn, pb[j]), At(d, i + 1, sgn, pb[j + 1]));
    }

    /// <summary>
    /// The topping's outline from its road-side foot over its crown to its back, flush with the edge
    /// beam's face: the Leitmauer's safety shape (a toe, then the steep face), a parapet's plain wall.
    /// </summary>
    private static int Topping(in Section s, float beam, Span<Vector2> o)
    {
        float e = s.Half + beam;
        float y0 = KerbHeight;
        if (s.Kind == Kind.Motorway)
        {
            if (SteelRailing) return 0;
            float baseW = Math.Min(BarrierBase, beam);
            float top = Math.Min(BarrierTop, baseW * 0.5f);
            o[0] = new Vector2(e - baseW, y0);
            o[1] = new Vector2(e - baseW + BarrierToe * baseW / BarrierBase, y0 + 0.25f);
            o[2] = new Vector2(e - top, y0 + BarrierHeight);
            o[3] = new Vector2(e, y0 + BarrierHeight);
            o[4] = new Vector2(e, y0);
            return 5;
        }
        float t = Math.Min(ParapetThickness, beam);
        o[0] = new Vector2(e - t, y0);
        o[1] = new Vector2(e - t, y0 + ParapetHeight);
        o[2] = new Vector2(e, y0 + ParapetHeight);
        o[3] = new Vector2(e, y0);
        return 4;
    }

    // ---- ends: the deck's end face, the joint, the abutment ------------------------------------------------

    /// <summary>Length of the abutment's seat under the deck end, and of its wing walls back into the bank.</summary>
    private const float SeatLength = 1.2f, WingLength = 5f, WingThickness = 0.4f;

    private static void AppendEnd(Deck d, int i, GroundAt? ground, Mesh m)
    {
        int n = d.Line.Length;
        // along the deck, pointing out of it at this end
        var outward = i == 0 ? d.Line[0] - d.Line[1] : d.Line[n - 1] - d.Line[n - 2];
        outward.Y = 0;
        outward = outward.LengthSquared() < 1e-8f ? Vector3.Forward : outward.Normalized();

        // the deck's end face: both sides' outlines closed round their middle
        Span<Vector2> l = stackalloc Vector2[8];
        Span<Vector2> r = stackalloc Vector2[8];
        int kl = Outline(d.S, d.BeamLeft[i], l);
        Outline(d.S, d.BeamRight[i], r);
        var mid = d.Line[i] + new Vector3(0, -d.S.Depth * 0.5f, 0);
        for (int k = 0; k + 1 < kl; k++)
        {
            m.Tri(WebColor, mid, At(d, i, -1, l[k]), At(d, i, -1, l[k + 1]));
            m.Tri(WebColor, mid, At(d, i, 1, r[k]), At(d, i, 1, r[k + 1]));
        }
        m.Tri(WebColor, mid, At(d, i, -1, l[0]), At(d, i, 1, r[0]));
        m.Tri(WebColor, mid, At(d, i, -1, l[kl - 1]), At(d, i, 1, r[kl - 1]));

        // the expansion joint (Fahrbahnübergang): a steel strip across the carriageway, just on the deck
        var inward = -outward;
        var j0 = d.Line[i] + inward * 0.25f + new Vector3(0, 0.03f, 0);
        var j1 = d.Line[i] + inward * 0.65f + new Vector3(0, 0.03f, 0);
        var half = d.Side[i] * d.S.Half;
        m.Quad(JointColor, j0 - half, j0 + half, j1 - half, j1 + half);

        if (ground == null) return;
        float deckBottom = d.Line[i].Y - d.S.Depth;
        float g = ground(d.Line[i].X, d.Line[i].Z);
        if (deckBottom - g < 0.3f) return;   // the deck lands on the ground: the bank hides the seat

        // the abutment: its seat under the deck's end, the backwall (Kammerwand) up to the road behind it,
        // and a wing wall along each edge back into the bank
        float halfW = Math.Max(d.S.Half + d.BeamLeft[i], d.S.Half + d.BeamRight[i]);
        var c = d.Line[i];
        var front = c + inward * SeatLength;
        var back = c + outward * 0.6f;
        float bottom = Math.Min(g, ground(front.X, front.Z)) - 1f;
        Box(m, AbutmentColor, front, c, d.Side[i], halfW, deckBottom, bottom);
        Box(m, AbutmentColor, c, back, d.Side[i], halfW, c.Y - 0.05f, bottom);
        for (int sgn = -1; sgn <= 1; sgn += 2)
        {
            var s0 = c + d.Side[i] * (sgn * (halfW - WingThickness * 0.5f));
            var s1 = s0 + outward * WingLength;
            float g1 = ground(s1.X, s1.Z);
            var w = d.Side[i] * (WingThickness * 0.5f);
            // its crown falls from the edge beam's toward the ground behind, as the bank does
            float t0 = c.Y + KerbHeight, t1 = Math.Max(g1 + 0.3f, t0 - WingLength * 0.6f);
            float b0 = bottom, b1 = g1 - 1f;
            if (t1 <= b1) continue;
            m.Quad(AbutmentColor, At(s0 - w, t0), At(s0 - w, b0), At(s1 - w, t1), At(s1 - w, b1));
            m.Quad(AbutmentColor, At(s0 + w, t0), At(s0 + w, b0), At(s1 + w, t1), At(s1 + w, b1));
            m.Quad(EdgeBeamColor, At(s0 - w, t0), At(s0 + w, t0), At(s1 - w, t1), At(s1 + w, t1));
            m.Quad(AbutmentColor, At(s1 - w, t1), At(s1 + w, t1), At(s1 - w, b1), At(s1 + w, b1));
        }
    }

    private static Vector3 At(Vector3 v, float y) => v with { Y = y };

    private static Vector3 Up(float y) => new(0, y, 0);

    /// <summary>An upright box from <paramref name="a"/> to <paramref name="b"/> (plan), ±<paramref name="half"/> along <paramref name="side"/>.</summary>
    private static void Box(Mesh m, Color color, Vector3 a, Vector3 b, Vector3 side, float half, float top, float bottom)
    {
        Span<Vector3> c = stackalloc Vector3[4];
        c[0] = a - side * half; c[1] = a + side * half; c[2] = b + side * half; c[3] = b - side * half;
        for (int k = 0; k < 4; k++)
        {
            var p = c[k] with { Y = 0 };
            var q = c[(k + 1) % 4] with { Y = 0 };
            m.Quad(color, p + Up(top), p + Up(bottom), q + Up(top), q + Up(bottom));
        }
        m.Quad(color, c[0] with { Y = top }, c[1] with { Y = top }, c[3] with { Y = top }, c[2] with { Y = top });
    }

    // ---- piers ---------------------------------------------------------------------------------------------

    private const float MinPierGap = 3f;
    /// <summary>
    /// Above this the crossing is taken for a single span (arch, frame): TLM3D records no bridge type,
    /// and a 130 m column under a gorge crossing looks far worse than an unsupported deck.
    /// </summary>
    private const float MaxPierHeight = 60f;
    /// <summary>A pier keeps this far off a road or railway's paved edge under the deck (a motorway's is its hard shoulder's).</summary>
    private const float PierClearance = 0.5f;

    /// <summary>A pier the builder placed: where along its deck, and its foot on the ground.</summary>
    /// <param name="Axis">The pier's long axis: across the deck, or along the motorway in a median it stands in.</param>
    public readonly record struct Pier(RoadSegment Seg, float Station, Vector3 Top, float Ground, Vector3 Axis);

    /// <summary>A place for a pier along the deck; <c>Axis</c> set for a median pier, turned with the road below.</summary>
    private readonly record struct Station(float S, Vector3? Axis);

    /// <summary>Every pier of the tile's road bridges, as <see cref="Append"/> stands them (for checks).</summary>
    public static List<Pier> Piers(RoadTile tile, float lift, GroundAt ground)
    {
        var piers = new List<Pier>();
        var under = Obstacles(tile);
        foreach (var deck in Decks(tile, lift))
        {
            deck.S = Size(deck, ground, under);
            piers.AddRange(PlacePiers(deck, ground, under));
        }
        return piers;
    }

    private static IEnumerable<Pier> PlacePiers(Deck d, GroundAt ground, List<Obstacle> under)
    {
        foreach (var st in PierStations(d, under))
        {
            if (Clear(d, st, under) is not { } at) continue;
            var (p, side) = Sample(d, at);
            float g = ground(p.X, p.Z);
            float gap = p.Y - d.S.Depth - g;
            if (gap < MinPierGap || gap > MaxPierHeight) continue;
            yield return new Pier(d.Seg, at, p, g, st.Axis ?? side);
        }
    }

    private static void AppendPiers(Deck d, GroundAt ground, List<Obstacle> under, Mesh m)
    {
        foreach (var pier in PlacePiers(d, ground, under))
            AppendPier(d, pier.Top, pier.Axis, pier.Top.Y - d.S.Depth, pier.Ground, m);
    }

    /// <summary>The deck's structural depth under its road surface (for checks).</summary>
    internal static float DepthOf(RoadTile tile, RoadSegment seg, float lift, GroundAt ground) =>
        Size(Decks(tile, lift).First(d => d.Seg == seg), ground, Obstacles(tile)).Depth;

    /// <summary>The median stations the deck would put piers at (for checks).</summary>
    internal static List<float> MedianStations(RoadTile tile, RoadSegment seg, float lift) =>
        [.. Medians(Decks(tile, lift).First(d => d.Seg == seg), Obstacles(tile)).Select(m => m.S)];

    /// <summary>
    /// Where the piers go along the deck, in metres from its start. A whole structure in the tile is
    /// split into equal spans; one cut by the tile (or carried on by another feature) counts its spans
    /// from the cut, half a span off it, so the neighbour's piece, counting from the same point, carries
    /// the rhythm on. Over a motorway, a pier in each median the deck crosses.
    /// </summary>
    private static List<Station> PierStations(Deck d, List<Obstacle> under)
    {
        var list = new List<float>();
        float len = d.Length, span = d.S.Span;
        var medians = Medians(d, under);
        if (d.TrueStart && d.TrueEnd)
        {
            int spans = Math.Max(1, (int)MathF.Round(len / span));
            for (int k = 1; k < spans; k++) list.Add(len * k / spans);
        }
        else if (!d.TrueStart)
        {
            for (float s = span * 0.5f; s < len - (d.TrueEnd ? span * 0.4f : 0); s += span) list.Add(s);
        }
        else
        {
            for (float s = span * 0.5f; s < len - span * 0.4f; s += span) list.Add(len - s);
        }
        // over a motorway the median piers stand; others only well away from them
        return [.. medians, .. list.Where(s => medians.All(md => Math.Abs(md.S - s) > span * 0.6f)).Select(s => new Station(s, null))];
    }

    /// <summary>The middle of every motorway median the deck crosses (two carriageways within 40 m of each other along it).</summary>
    private static List<Station> Medians(Deck d, List<Obstacle> under)
    {
        var crossings = new List<(float S, Vector3 Dir)>();
        foreach (var o in under)
        {
            if (!o.Motorway) continue;
            for (int i = 0; i + 1 < d.Line.Length; i++)
                for (int j = 0; j + 1 < o.Line.Length; j++)
                    if (Cross(d.Line[i], d.Line[i + 1], o.Line[j], o.Line[j + 1]) is { } t
                        && d.Line[i].Y - o.Line[j].Y > Clearance)
                    {
                        var dir = (o.Line[j + 1] - o.Line[j]) with { Y = 0 };
                        crossings.Add((d.Station[i] + (d.Station[i + 1] - d.Station[i]) * t, dir.Normalized()));
                    }
        }
        crossings.Sort((a, b) => a.S.CompareTo(b.S));
        var medians = new List<Station>();
        for (int k = 0; k + 1 < crossings.Count; k++)
            if (crossings[k + 1].S - crossings[k].S is > 4f and < 40f)
            {
                // the pier's long axis along the carriageways (they run opposite ways: either sign will do)
                var a = crossings[k].Dir;
                var b = crossings[k + 1].Dir;
                var axis = a.Dot(b) < 0 ? a - b : a + b;
                medians.Add(new Station((crossings[k].S + crossings[k + 1].S) * 0.5f, axis.LengthSquared() < 1e-6f ? null : axis.Normalized()));
            }
        return medians;
    }

    /// <summary>Where ab crosses cd in plan, as the fraction along ab.</summary>
    private static float? Cross(Vector3 a, Vector3 b, Vector3 c, Vector3 e)
    {
        float rx = b.X - a.X, rz = b.Z - a.Z, sx = e.X - c.X, sz = e.Z - c.Z;
        float den = rx * sz - rz * sx;
        if (Math.Abs(den) < 1e-6f) return null;
        float qx = c.X - a.X, qz = c.Z - a.Z;
        float t = (qx * sz - qz * sx) / den, u = (qx * rz - qz * rx) / den;
        return t is >= 0 and <= 1 && u is >= 0 and <= 1 ? t : null;
    }

    /// <summary>The station itself, or the nearest one within a third of a span whose pier stands clear of the roads under the deck.</summary>
    private static float? Clear(Deck d, Station st, List<Obstacle> under)
    {
        float s = st.S;
        // a median pier stays in its median: no sliding along the deck onto a carriageway
        float reach = st.Axis is null ? d.S.Span / 3f : 0f;
        for (float off = 0; off <= reach; off += 1f)
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                float at = s + sgn * off;
                if (at < 2f || at > d.Length - 2f) continue;
                var (p, deckSide) = Sample(d, at);
                var side = st.Axis ?? deckSide;
                var (across, alongHalf) = PierSize(d);
                var along = new Vector3(side.Z, 0, -side.X);
                bool blocked = false;
                // the pier's footprint: its corners and the middles of its long sides
                for (int c = 0; c < 6 && !blocked; c++)
                {
                    var q = p + side * (c < 2 ? 0 : c < 4 ? across : -across) + along * (c % 2 == 0 ? alongHalf : -alongHalf);
                    foreach (var o in under)
                        if (Near(o, q, o.Half + PierClearance) is { } y && y < p.Y - 2f) { blocked = true; break; }
                }
                if (!blocked) return at;
                if (off == 0) break;
            }
        return null;
    }

    private static (Vector3 P, Vector3 Side) Sample(Deck d, float s)
    {
        int i = 0;
        while (i + 2 < d.Station.Length && d.Station[i + 1] < s) i++;
        float span = d.Station[i + 1] - d.Station[i];
        float t = span < 1e-6f ? 0 : Math.Clamp((s - d.Station[i]) / span, 0, 1);
        var side = (d.Side[i] + (d.Side[i + 1] - d.Side[i]) * t).Normalized();
        return (d.Line[i].Lerp(d.Line[i + 1], t), side);
    }

    /// <summary>The pier's half-extents: across the deck (a box's width, or the two columns' spread) and along it.</summary>
    private static (float Across, float AlongHalf) PierSize(Deck d)
    {
        float deckHalf = d.S.Half + d.S.EdgeBeam;
        bool box = d.S.Depth >= 1.2f;
        if (box || deckHalf < 4.5f) return (Math.Max(1.0f, Math.Min(d.S.BoxBottomHalf, deckHalf) * 0.95f), box ? 0.95f : 0.65f);
        return (deckHalf * 0.75f, 0.55f);
    }

    /// <summary>
    /// A pier under the deck: under a box one chamfered column the box's width, with its bearings; under
    /// a wide slab two columns; a narrow deck one. Sunk a metre into the ground.
    /// </summary>
    private static void AppendPier(Deck d, Vector3 p, Vector3 side, float top, float ground, Mesh m)
    {
        var along = new Vector3(side.Z, 0, -side.X);
        float bottom = ground - 1f;
        float deckHalf = d.S.Half + d.S.EdgeBeam;
        bool box = d.S.Depth >= 1.2f;
        // bearings: two plinths under the webs
        float bearingH = 0.25f;
        float web = Math.Min(d.S.BoxBottomHalf, deckHalf) * 0.75f;
        for (int sgn = -1; sgn <= 1; sgn += 2)
            Column(m, BearingColor, p + side * (sgn * web), side, along, 0.45f, 0.35f, 0.1f, top, top - bearingH);
        top -= bearingH;
        if (box || deckHalf < 4.5f)
        {
            float across = Math.Max(1.0f, Math.Min(d.S.BoxBottomHalf, deckHalf) * 0.95f);
            float alongHalf = box ? 0.8f : 0.5f;
            // a pier head the bearings sit on, then the shaft
            Column(m, PierColor, p, side, along, across, alongHalf + 0.15f, 0.2f, top, top - 0.6f);
            Column(m, PierColor, p, side, along, across * 0.85f, alongHalf, 0.25f, top - 0.6f, bottom);
        }
        else
        {
            float off = deckHalf * 0.45f;
            Column(m, PierColor, p, side, along, deckHalf * 0.75f, 0.55f, 0.15f, top, top - 0.7f);   // the crosshead
            for (int sgn = -1; sgn <= 1; sgn += 2)
                Column(m, PierColor, p + side * (sgn * off), side, along, 0.45f, 0.45f, 0.15f, top - 0.7f, bottom);
        }
    }

    /// <summary>An upright octagonal prism: a rectangle ±across by ±along with its corners chamfered.</summary>
    private static void Column(Mesh m, Color color, Vector3 c, Vector3 side, Vector3 along,
        float across, float alongHalf, float chamfer, float top, float bottom)
    {
        chamfer = Math.Min(chamfer, Math.Min(across, alongHalf) * 0.5f);
        Span<Vector2> o = stackalloc Vector2[8];
        o[0] = new(across, alongHalf - chamfer); o[1] = new(across - chamfer, alongHalf);
        o[2] = new(-across + chamfer, alongHalf); o[3] = new(-across, alongHalf - chamfer);
        o[4] = new(-across, -alongHalf + chamfer); o[5] = new(-across + chamfer, -alongHalf);
        o[6] = new(across - chamfer, -alongHalf); o[7] = new(across, -alongHalf + chamfer);
        var flat = c with { Y = 0 };
        for (int k = 0; k < 8; k++)
        {
            var a = flat + side * o[k].X + along * o[k].Y;
            var b = flat + side * o[(k + 1) % 8].X + along * o[(k + 1) % 8].Y;
            m.Quad(color, a + Up(top), a + Up(bottom), b + Up(top), b + Up(bottom));
        }
        // the underside of a head shows from below; a shaft's foot is in the ground
        var centre = flat + Up(bottom);
        for (int k = 0; k < 8; k++)
            m.Tri(color, centre, flat + side * o[k].X + along * o[k].Y + Up(bottom), flat + side * o[(k + 1) % 8].X + along * o[(k + 1) % 8].Y + Up(bottom));
    }

    // ---- the arrays ----------------------------------------------------------------------------------------

    /// <summary>The tile's arrays; structure carries no markings (uv, uv2 zero), colour linear.</summary>
    private sealed class Mesh(List<Vector3> v, List<Color> c, List<Vector2> uv, List<Vector2> uv2, List<int> ix)
    {
        public void Quad(Color color, Vector3 a, Vector3 b, Vector3 cc, Vector3 d)
        {
            int i0 = v.Count;
            v.Add(a); v.Add(b); v.Add(cc); v.Add(d);
            var lin = color.SrgbToLinear();
            for (int k = 0; k < 4; k++) { c.Add(lin); uv.Add(Vector2.Zero); uv2.Add(Vector2.Zero); }
            // the road material is cull_disabled: the winding only has to be consistent
            ix.Add(i0); ix.Add(i0 + 1); ix.Add(i0 + 2);
            ix.Add(i0 + 1); ix.Add(i0 + 3); ix.Add(i0 + 2);
        }

        public void Tri(Color color, Vector3 a, Vector3 b, Vector3 cc)
        {
            int i0 = v.Count;
            v.Add(a); v.Add(b); v.Add(cc);
            var lin = color.SrgbToLinear();
            for (int k = 0; k < 3; k++) { c.Add(lin); uv.Add(Vector2.Zero); uv2.Add(Vector2.Zero); }
            ix.Add(i0); ix.Add(i0 + 1); ix.Add(i0 + 2);
        }
    }
}
