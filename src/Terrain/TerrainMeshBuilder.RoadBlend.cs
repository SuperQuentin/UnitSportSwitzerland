using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// The road blend: plain C# over TerrainFormat, no Godot types, so tools/BlendCheck compiles it.
public static partial class TerrainMeshBuilder
{
    /// <summary>
    /// The visual mesh's blend target sits this far below each road's own drawn surface —
    /// matching <c>RoadExtractor.DrapeOffset</c> (tools/TerrainPreprocessor, a separate
    /// project so the constant can't be shared directly) so the terrain rises to just under
    /// the ribbon instead of erasing the deliberate lift that keeps the two from z-fighting.
    /// Collision uses 0 instead — see <see cref="ComputeRoadBlend"/>.
    /// </summary>
    public const double VisualBlendClearance = 0.35;

    /// <summary>
    /// Every lattice cell an at-grade road's cross-section or slopes constrain, with the band the
    /// ground is clamped into: <c>clamp(ground, Lo - clearance, Hi - clearance)</c>. Under a road
    /// <c>Lo = Hi</c> = the road; on its embankment <c>Lo</c> is the fill slope and <c>Hi</c> the
    /// cut slope, and ground already between them stays where it is. Sparse: a tile's corridors
    /// cover a few percent of it. Computed once per tile and applied twice — to the collision
    /// floor at clearance 0 and to the visual mesh at <see cref="VisualBlendClearance"/> — which
    /// is why the clearance is not baked in.
    /// </summary>
    public sealed record RoadBlend(int[] Cells, float[] Lo, float[] Hi, float[] Clear);

    /// <summary>
    /// The visual clearance holds under a road, its sidewalks and corners, and fades out over this
    /// many metres of its slopes: a road lying at the ground (#119) would otherwise sit in a trench
    /// as deep as the clearance along both edges.
    /// </summary>
    private const double ClearanceFadeM = 1.5;

    private static float BlendedHeight(float ground, RoadBlend blend, int k, double clearance)
    {
        double c = clearance * blend.Clear[k];
        float lo = (float)(blend.Lo[k] - c), hi = (float)(blend.Hi[k] - c);
        return ground < lo ? lo : ground > hi ? hi : ground;
    }

    /// <summary>The walked height of blend cell <paramref name="k"/> over <paramref name="ground"/>: the collision floor's (clearance 0).</summary>
    internal static float WalkHeight(float ground, RoadBlend blend, int k) => BlendedHeight(ground, blend, k, 0.0);

    /// <summary>The height of blend cell <paramref name="k"/> over <paramref name="ground"/> at a clearance: the drawn mesh's at <see cref="VisualBlendClearance"/>.</summary>
    internal static float ClearedHeight(float ground, RoadBlend blend, int k, double clearance) => BlendedHeight(ground, blend, k, clearance);

    /// <summary>Applies a blend to a full-resolution height map in place.</summary>
    public static void ApplyRoadBlend(float[] map, RoadBlend blend, double clearance)
    {
        for (int k = 0; k < blend.Cells.Length; k++)
        {
            int cell = blend.Cells[k];
            map[cell] = BlendedHeight(map[cell], blend, k, clearance);
        }
    }

    /// <summary>
    /// At most this far a piece is rasterised past each of its ends, so the slopes of two pieces
    /// meeting at a gentle bend overlap instead of leaving an unconstrained wedge on the outside
    /// of it (only as far as the bend needs: most pieces of a smoothed line barely turn). Sharper
    /// bends and the line's two ends get a disc as well.
    /// </summary>
    private const double PieceOverlapM = 1.0;

    /// <summary>The ground past a sidewalk's outer edge starts this far under its top (#119).</summary>
    private const double SlabEdgeDrop = 0.08;

    /// <summary>
    /// A town street's forecourt (#2388): this far past its edge the ground may stand above the street only by
    /// <see cref="ForecourtRise"/>, a pavement's fall, before the cut slope starts. On a street climbing a hillside the 1:1 cut let
    /// the ground rise a metre against a facade a metre off the edge (Lutry, Lausanne's old town, Carouge): mounds against the walls
    /// and over the pavement's edge. Only on town streets (<see cref="RoadAttrFlags.Urban"/>), only the ground above the street.
    /// </summary>
    public const double ForecourtM = 3.0, ForecourtRise = 0.125;

    /// <summary>Off: town streets cut the hillside as a lane does (the game's <c>--no-groundbyclass</c>, the "before").</summary>
    public static bool Forecourts = !Environment.GetCommandLineArgs().Contains("--no-groundbyclass");

    /// <summary>
    /// The ground under and beside every at-grade road, path and rail line: the road's embankment
    /// (#125, <see cref="RoadEmbankment"/>). Shared by the collision floor and the visual mesh, so
    /// what a player sees is what they stand on.
    ///
    /// <para>
    /// Cross-section: level at the centreline height out to each side's edge
    /// (<see cref="RoadEmbankment.EdgeOffset"/>); a cell under a road takes the height of the
    /// centreline at its own perpendicular foot, nearest segment wins (stamps a metre apart were
    /// measured leaving 0.1-0.4 m of scatter). Past the edge the ground is clamped between the
    /// fill slope below and the cut slope above, out to <see cref="RoadEmbankment.Reach"/>; ground
    /// already inside that band is left alone, so a road on gentle ground changes nothing beside
    /// it. Each cell keeps the tightest bound any road gives it (an envelope, so the order roads
    /// are drawn in does not matter); a shoulder never reaches under another road's surface.
    /// </para>
    ///
    /// <para>
    /// Retaining walls (<see cref="LinearPropType.RetainingWallFill"/>/<c>Cut</c> props, placed
    /// by the network stage) release the ground past their free line from every slope: beyond a
    /// fill wall it is the valley floor, behind a cut wall the hillside. The wall itself is
    /// <c>RoadWallBuilder</c>'s mesh and collision.
    /// </para>
    ///
    /// <para>
    /// Bridges and tunnels are excluded (<see cref="RoadEmbankment.IsAtGrade"/>): a heightfield
    /// has one height per column, so blending toward a deck would fill the gorge it crosses.
    /// Aerial ropeways, watercourses and walls are not ground surfaces.
    /// </para>
    ///
    /// <para>
    /// Each polyline piece is rasterised as one oriented strip, row by row, so a cell is visited
    /// about once per piece rather than once per 1 m stamp of a disc around it.
    /// </para>
    /// </summary>
    /// <param name="roofs">False: without the ground raised over tunnels (<see cref="OverBore"/>).</param>
    /// <param name="ground">The bare ground the blend will be applied to, where known (a leaf's): an end whose hold it rejects
    /// keeps the ground as it was (<see cref="HoldRoundEnds"/>).</param>
    public static RoadBlend ComputeRoadBlend(RoadTile roadTile, bool roofs = true, BareGround? ground = null)
    {
        int n = ChunkFormat.GridSize;
        var floats = System.Buffers.ArrayPool<float>.Shared;
        // dense scratch, pooled (4 MB each); initialised on first touch, so only the mask is cleared
        float[] lo = floats.Rent(n * n);
        float[] hi = floats.Rent(n * n);
        // distance to the centreline of the road whose core holds the cell, or +inf on a slope
        float[] coreDist = floats.Rent(n * n);
        // on a slope, the distance out from the nearest edge (for the clearance's fade)
        float[] edgeDist = floats.Rent(n * n);
        // 0 = full clearance: every pass that does not measure an edge distance (islands, walls)
        // keeps the old behaviour; the pool hands back old values otherwise
        Array.Clear(edgeDist, 0, n * n);
        byte[] seen = System.Buffers.ArrayPool<byte>.Shared.Rent(n * n);
        Array.Clear(seen, 0, n * n);
        var touched = new List<int>(16384);
        var scratch = new Scratch(lo, hi, coreDist, edgeDist, seen, touched, n);

        try
        {
            var carries = CarriedOn(roadTile);
            var transitions = SegmentSections.TransitionsOf(roadTile);   // a transition's piece holds its own section (#818)
            for (int si = 0; si < roadTile.Segments.Count; si++)
            {
                var seg = roadTile.Segments[si];
                if (!RoadEmbankment.IsAtGrade(seg) || seg.PointCount < 2) continue;
                var line = new Line(seg, carries.Contains((si, true)), carries.Contains((si, false)), transitions[si]);
                for (int i = 0; i < seg.PointCount - 1; i++)
                    line.Piece(scratch, i);
                for (int i = 0; i < seg.PointCount; i++)
                    if (line.NeedsDisc(i)) line.Disc(scratch, i);
            }
            // the ground past a sidewalk's open end (#3355), as past its outer edge alongside
            HoldRoundEnds(scratch, roadTile, ground, count: roofs);

            // junction caps: their ground is the cap, as a carriageway's is the carriageway. The arms
            // stop at the cap's edge and only their round ends reached in; with roads at the ground
            // (#119) a cell left on their slopes stood at the cap's own height and showed through it
            foreach (var cap in roadTile.Junctions)
                if (cap.Layer == 0) UnderSurface(scratch, cap.Vertices, cap.Indices, core: true);
            // sidewalk corners (#119): the ground under a patch is its base, so it never pokes through
            foreach (var area in roadTile.AreaProps)
                // and a path's bands through a junction (#120); a kerb strip's vertices are its top, its neighbours hold the ground
                if (StreetAreas.Is(area.Type) && area.Type != AreaPropType.Kerb)
                    UnderSurface(scratch, area.Vertices, area.Indices, core: false);

            // the ground round a flush pad's edge (#603): a slope like a road's, so a wall releases
            // it, and a neighbouring pad held below takes its own cells back
            foreach (var pad in roadTile.AreaProps)
                if (pad.Type is AreaPropType.Pavement or AreaPropType.ParkingPad && pad.Vertices.Length >= 9)
                    RimAroundPavement(scratch, pad);

            foreach (var wall in roadTile.LinearProps)
                if (wall.Type is LinearPropType.RetainingWallFill or LinearPropType.RetainingWallCut)
                    FreeBehindWall(scratch, wall);

            var deckIslands = DeckIslands.Lifts(roadTile);   // (#3309: an island on a deck stands on its drawn surface)
            for (int k = 0; k < roadTile.AreaProps.Count; k++)
            {
                var island = roadTile.AreaProps[k];
                // a car park's planter is a kerbed bed like a roundabout's island, and its pad is
                // flush like a turn lane's widening (#499)
                if (island.Type is AreaPropType.Island or AreaPropType.ParkingIsland
                    && island.Height > 0 && island.Vertices.Length >= 9)
                    HoldUnderIsland(scratch, island, DeckIslands.At(deckIslands, k));
                else if (island.Type is AreaPropType.Pavement or AreaPropType.ParkingPad
                    && island.Vertices.Length >= 9)
                    HoldUnderPavement(scratch, island);
            }

            // tunnels (#119): the ground over a bore never lies under its crown, so a mouth always has
            // a roof and a shallow tunnel never shows its tube (the hole is the mouth only). Last,
            // so no wall frees it again
            if (roofs) foreach (var (pts, count, half, height) in RoadTunnels.Bores(roadTile))
                OverBore(scratch, pts, count, half, height);

            var cells = new List<int>(touched.Count);
            var los = new List<float>(touched.Count);
            var his = new List<float>(touched.Count);
            var clears = new List<float>(touched.Count);
            foreach (int idx in touched)
            {
                float l = lo[idx], h = hi[idx];
                if (float.IsNegativeInfinity(l) && float.IsPositiveInfinity(h)) continue;   // freed
                // a fill slope from above meets a cut slope from below (two roads stacked on a
                // hillside with no wall between them): split the difference
                if (l > h) l = h = (l + h) * 0.5f;
                cells.Add(idx);
                los.Add(l);
                his.Add(h);
                clears.Add(coreDist[idx] < float.PositiveInfinity ? 1f
                    : (float)Math.Max(0, 1 - edgeDist[idx] / ClearanceFadeM));
            }
            return new RoadBlend(cells.ToArray(), los.ToArray(), his.ToArray(), clears.ToArray());
        }
        finally
        {
            floats.Return(lo);
            floats.Return(hi);
            floats.Return(coreDist);
            floats.Return(edgeDist);
            System.Buffers.ArrayPool<byte>.Shared.Return(seen);
        }
    }

    /// <summary>
    /// The segment ends where the line simply carries on into exactly one other at-grade segment,
    /// straight (the network stage cuts a street wherever its sidewalks change, #119, always on a
    /// straight run). Such an end is no end: no round disc (a whole slope radius of cells, for
    /// nothing) and no line-end treatment; the next piece covers its own side of the cut.
    /// So is an end where the line runs on into a tunnel (#2515): its disc's cut slopes scooped a round bowl out of the
    /// hill round the portal; the cut ends square at the mouth, and past it <see cref="OverBore"/> holds the ground.
    /// </summary>
    private static HashSet<(int Seg, bool AtStart)> CarriedOn(RoadTile tile)
    {
        var ends = new Dictionary<(int, int), List<(int Seg, bool AtStart, double Ox, double Oz)>>();
        for (int s = 0; s < tile.Segments.Count; s++)
        {
            var seg = tile.Segments[s];
            if (!(RoadEmbankment.IsAtGrade(seg) || (seg.Flags & RoadFlags.Tunnel) != 0) || seg.PointCount < 2) continue;
            var p = seg.Points;
            foreach (bool atStart in (ReadOnlySpan<bool>)[true, false])
            {
                int i = atStart ? 0 : seg.PointCount - 1, j = atStart ? 1 : seg.PointCount - 2;
                // outward: from the next point in toward this end
                double ox = p[i * 3] - p[j * 3], oz = p[i * 3 + 2] - p[j * 3 + 2], ol = Math.Sqrt(ox * ox + oz * oz);
                if (ol < 1e-6) continue;
                var key = ((int)Math.Round(p[i * 3] * 100), (int)Math.Round(p[i * 3 + 2] * 100));
                if (!ends.TryGetValue(key, out var list)) ends[key] = list = new();
                list.Add((s, atStart, ox / ol, oz / ol));
            }
        }
        var result = new HashSet<(int, bool)>();
        foreach (var list in ends.Values)
        {
            if (list.Count != 2) continue;
            var (a, b) = (list[0], list[1]);
            bool aTunnel = (tile.Segments[a.Seg].Flags & RoadFlags.Tunnel) != 0, bTunnel = (tile.Segments[b.Seg].Flags & RoadFlags.Tunnel) != 0;
            if (aTunnel && bTunnel) continue;
            // into a tunnel: a mouth, where the line may turn a little (the wedge outside it is the hill's)
            double straight = aTunnel || bTunnel ? -TunnelMouthStraight : -0.9998;
            if (a.Ox * b.Ox + a.Oz * b.Oz > straight) continue;   // a bend, not a cut
            if (!aTunnel) result.Add((a.Seg, a.AtStart));
            if (!bTunnel) result.Add((b.Seg, b.AtStart));
        }
        return result;
    }

    /// <summary>An at-grade end runs on into a tunnel if the two turn less than this cosine apart (about 25 degrees).</summary>
    private const double TunnelMouthStraight = 0.9;

    /// <summary>
    /// Past a sidewalk's open end the ground is held level this far (#3355), and falls at the fill slope for half a
    /// lattice cell more; under the slab's last <see cref="EndHoldM"/> it is not cleared. Wherever the end falls between
    /// two lattice cells, the drawn ground across it then lies no deeper than a kerb under the top.
    /// </summary>
    private const double EndHoldM = 1.0;

    /// <summary>
    /// Round every open end of a raised side (<see cref="SidewalkEnds"/>, #3355), across the side's width, the
    /// ground past the end is held as past its outer edge alongside: never lower than just under the side's top
    /// for <see cref="EndHoldM"/>, falling at the fill slope beyond, and not cleared; under the slab's last metre the
    /// ground keeps the road's height, not cleared either. So the drawn ground meets the end face
    /// (<c>RoadStreetBuilder</c>) where the clearance left a third of a metre of air under it. Past the end a road's
    /// own cells are never touched (past a junction mouth lies the crossing street); a corner patch past the end sets
    /// its own ground afterwards.
    /// </summary>
    private static void HoldRoundEnds(Scratch s, RoadTile tile, BareGround? ground, bool count)
    {
        var plan = SidewalkEnds.Of(tile);
        int n = s.N;
        double sp = ChunkFormat.SpacingM, side = MostHoldRaiseM / HoldSlope;
        foreach (var end in plan.Ends)
        {
            // a wall end's face runs down to the wall's foot: the ground past it stays the hillside's (raised, it stood as a wedge)
            if (end.Kind == SidewalkEnds.EndKind.Wall) continue;
            bool ramp = end.Kind == SidewalkEnds.EndKind.Ramp;
            // a ramp's end lies on the road: the ground past it just under that; a face's top a kerb higher
            double held = ramp ? end.Y - RampHoldDrop : end.Y + Math.Max(0, end.Lift - SlabEdgeDrop), top = held;
            double px = end.X, pz = end.Z, ux = end.OutX, uz = end.OutZ, ax = end.AcrossX, az = end.AcrossZ;
            // the band held level past the end, and how far its slopes run out (ahead, and outward beside it)
            double w0 = end.From, w1 = end.To + sp * 0.5, far = EndHoldM + side + sp * 0.5, wide = w1 + side;
            double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (var (al, w) in (ReadOnlySpan<(double, double)>)[(-EndHoldM, w0), (-EndHoldM, wide), (far, w0), (far, wide)])
            {
                double x = px + ux * al + ax * w, z = pz + uz * al + az * w;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
            }
            int c0 = Math.Max(0, (int)Math.Ceiling(minX / sp)), c1 = Math.Min(n - 1, (int)Math.Floor(maxX / sp));
            int r0 = Math.Max(0, (int)Math.Ceiling(minZ / sp)), r1 = Math.Min(n - 1, (int)Math.Floor(maxZ / sp));
            double slope = HoldSlope;
            if (ground != null && !Covered(ground, end, w0, far, wide, count)) continue;
            if (ReachesIntoCarriageway(s, tile, end, w0, far, wide, r0, r1, c0, c1)) continue;
            // first under the end itself (its cells leave the road, so they never count as a surface beside the ground past it),
            // then the ground past it
            for (int pass = 0; pass < 2; pass++)
            {
            if (pass == 1 && ground != null)
            {
                // with the end's own cells out of the road: how steep the ground past it falls, and how low its band lies
                var (steeper, lower) = Steepness(s, ground, end, held, w0, w1, far, wide, minX, maxX, minZ, maxZ, count);
                (slope, held) = (steeper, held - lower);
            }
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    double dx = c * sp - px, dz = r * sp - pz;
                    double along = dx * ux + dz * uz, across = dx * ax + dz * az;
                    if (along <= -EndHoldM || along > far || across < w0 || across > wide) continue;
                    if ((along <= 0) != (pass == 0)) continue;
                    int idx = r * n + c;
                    if (along <= 0)
                    {
                        // under a standing slab (clear of the ribbon's edge): the road's height, uncleared; under a ramp just
                        // under that, so the ground never meets the ramp's surface and no skirt shows under its end
                        if (across > w1) continue;
                        if (s.Seen[idx] == 0 || s.CoreDist[idx] == float.PositiveInfinity || across < w0 + sp * 0.25 || across > end.To) continue;
                        s.CoreDist[idx] = float.PositiveInfinity;
                        s.EdgeDist[idx] = float.PositiveInfinity;
                        if (ramp) s.Lo[idx] = s.Hi[idx] = s.Lo[idx] - (float)RampHoldDrop;
                        continue;
                    }
                    if (NearSurface(s, idx)) continue;   // a road's, cap's or paved area's cell, or one beside it: its own clearance
                    // beside a road going on past the end (falling, say) never higher over it than at the end: never over its surface
                    float l = (float)Math.Min(held - slope * Off(along, across, w1), RoadBeside(s, idx) + (top - end.Y));
                    bool fresh = s.Seen[idx] == 0;
                    if (fresh)
                    {
                        s.Seen[idx] = 1;
                        s.Touched.Add(idx);
                        s.CoreDist[idx] = float.PositiveInfinity;
                        s.Lo[idx] = l;
                        s.Hi[idx] = float.PositiveInfinity;
                    }
                    else if (l > s.Lo[idx]) s.Lo[idx] = l;
                    if (s.Hi[idx] < s.Lo[idx]) s.Hi[idx] = s.Lo[idx];
                    // no clearance of its own (the ground meets the end); a road's nearby keeps what it gave
                    if (fresh) s.EdgeDist[idx] = float.PositiveInfinity;
                }
            }
        }
    }

    /// <summary>
    /// Whether a cell <paramref name="end"/> would hold past it lies inside a carriageway, more than half a metre in from its edge
    /// (#3355): where the blend did not take that road as road (a tunnel's mouth, a bridge's head, a cap off the ground) the hold
    /// would stand over it, so that end keeps the ground and face it had without one.
    /// </summary>
    private static bool ReachesIntoCarriageway(Scratch s, RoadTile tile, in SidewalkEnds.End end, double w0, double far, double wide,
        int r0, int r1, int c0, int c1)
    {
        int n = s.N;
        double sp = ChunkFormat.SpacingM;
        double x0 = c0 * sp, x1 = c1 * sp, z0 = r0 * sp, z1 = r1 * sp;
        foreach (var seg in tile.Segments)
        {
            if (seg.PointCount < 2 || !RoadEmbankment.IsAtGrade(seg)) continue;
            double half = Math.Max(seg.Width, seg.Attributes.WidthCm / 100.0) * 0.5 - 0.5;
            if (half <= 0) continue;
            var pts = seg.Points;
            for (int i = 0; i + 1 < seg.PointCount; i++)
            {
                double ax = pts[i * 3], az = pts[i * 3 + 2], bx = pts[i * 3 + 3], bz = pts[i * 3 + 5];
                if (Math.Max(ax, bx) + half < x0 || Math.Min(ax, bx) - half > x1 || Math.Max(az, bz) + half < z0 || Math.Min(az, bz) - half > z1) continue;
                double ex = bx - ax, ez = bz - az, l2 = ex * ex + ez * ez;
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        double x = c * sp, z = r * sp, dx = x - end.X, dz = z - end.Z;
                        double along = dx * end.OutX + dz * end.OutZ, across = dx * end.AcrossX + dz * end.AcrossZ;
                        if (along <= 0 || along > far || across < w0 || across > wide) continue;
                        double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - ax) * ex + (z - az) * ez) / l2, 0, 1);
                        double qx = ax + ex * t - x, qz = az + ez * t - z;
                        if (qx * qx + qz * qz >= half * half) continue;
                        if (!NearSurface(s, r * n + c)) return true;   // a cell the hold would take, in a carriageway the blend left as ground
                    }
            }
        }
        return false;
    }

    /// <summary>How far a point past an end lies out of its level band: ahead past the first metre, plus outward past its width.</summary>
    private static double Off(double along, double across, double w1) => Math.Max(0, along - EndHoldM) + Math.Max(0, across - w1);

    /// <summary>
    /// Whether the cell, or one of the eight round it, lies under a road, a junction cap or a paved area (#3355): past an end
    /// such cells are never held, so the hold never lifts the ground over a surface or takes away its clearance.
    /// </summary>
    private static bool NearSurface(Scratch s, int idx)
    {
        int n = s.N, r = idx / n, c = idx % n;
        for (int b = Math.Max(0, r - 1); b <= Math.Min(n - 1, r + 1); b++)
            for (int a = Math.Max(0, c - 1); a <= Math.Min(n - 1, c + 1); a++)
            {
                int k = b * n + a;
                if (s.Seen[k] != 0 && (s.CoreDist[k] < float.PositiveInfinity || s.EdgeDist[k] == 0)) return true;
            }
        return false;
    }

    /// <summary>The lowest road surface among the road cells (cores) in the two cells round this one; infinite where there is none.</summary>
    private static double RoadBeside(Scratch s, int idx)
    {
        int n = s.N, r = idx / n, c = idx % n;
        double low = double.PositiveInfinity;
        for (int b = Math.Max(0, r - 2); b <= Math.Min(n - 1, r + 2); b++)
            for (int a = Math.Max(0, c - 2); a <= Math.Min(n - 1, c + 2); a++)
            {
                int k = b * n + a;
                if (s.Seen[k] != 0 && s.CoreDist[k] < float.PositiveInfinity) low = Math.Min(low, s.Lo[k]);
            }
        return low;
    }

    /// <summary>
    /// The held ground's fall past the first metre (#3355), 1:3: past a sidewalk's end it runs out into the ground round it
    /// over a few metres, as a lawn's slope does, where a short fill slope stood on a bank as a faceted fan.
    /// </summary>
    public const double HoldSlope = 1.0 / 3.0;

    /// <summary>The hold never raises a leaf's ground more than this: beyond it its slope steepens (#3355).</summary>
    public const double MostHoldRaiseM = 1.5;

    /// <summary>
    /// A leaf's ends held at the usual slope, held steeper (the ground fell away), held where even the first metre raises the
    /// ground more than <see cref="MostHoldRaiseM"/> (the drop left is a street wall's, #3527), and not held at the leaf's edge
    /// (diagnostics, #3355).
    /// </summary>
    public static long HoldsKept, HoldsSteeper, HoldsTooHigh, HoldsDroppedAtEdge;

    /// <summary>
    /// Whether all of <paramref name="end"/>'s reach (and a metre round it) lies on this leaf's ground or its margin (#3355): where
    /// it runs past them neither leaf holds it, so both answer the same; an end off the leaf's own lattice is its own leaf's.
    /// </summary>
    private static bool Covered(BareGround ground, in SidewalkEnds.End end, double w0, double far, double wide, bool count)
    {
        // the end's own reach (a metre round it), looked at in half-metre steps: every point must lie on this leaf's ground
        // or its margin, and some on its own
        const double Margin = 1.0, Step = 0.5;
        bool mine = false, covered = true;
        for (double al = -EndHoldM - Margin; al <= far + Margin; al += Step)
            for (double w = w0 - Margin; w <= wide + Margin; w += Step)
            {
                double x = end.X + end.OutX * al + end.AcrossX * w, z = end.Z + end.OutZ * al + end.AcrossZ * w;
                int c = (int)Math.Round(x), r = (int)Math.Round(z);
                covered &= ground.Covers(c, r);
                mine |= ground.Mine(c, r);
            }
        if (!mine) return false;   // off this leaf's own lattice: nothing of it to hold here (its own leaf decides)
        if (!covered && count) System.Threading.Interlocked.Increment(ref HoldsDroppedAtEdge);
        return covered;
    }

    /// <summary>
    /// The slope of <paramref name="end"/>'s hold on this ground (#3355): <see cref="HoldSlope"/>, steeper where that would raise
    /// a vertex more than <see cref="MostHoldRaiseM"/>, so the hold ends there by its slope rather than lifting the ground; and how
    /// much lower its level band is held where even that would raise the ground more (the drop left is a street wall's).
    /// </summary>
    private static (double Slope, double Lower) Steepness(Scratch s, BareGround ground, in SidewalkEnds.End end, double held, double w0, double w1,
        double far, double wide, double minX, double maxX, double minZ, double maxZ, bool count)
    {
        int n = s.N;
        // the level band first: where it would raise the ground more than the most, it is held that much lower (the drop
        // left at the end's face is a street wall's, #3527); then the slope past it, steepened where it would
        double lower = 0, slope = HoldSlope;
        int c0 = Math.Max(0, (int)Math.Floor(minX)), c1 = Math.Min(n - 1, (int)Math.Ceiling(maxX));
        int r0 = Math.Max(0, (int)Math.Floor(minZ)), r1 = Math.Min(n - 1, (int)Math.Ceiling(maxZ));
        for (int pass = 0; pass < 2; pass++)
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    if (ground.At(c, r) is not var (x, y, z)) continue;
                    double dx = x - end.X, dz = z - end.Z;
                    double along = dx * end.OutX + dz * end.OutZ, across = dx * end.AcrossX + dz * end.AcrossZ;
                    if (along <= 0 || along > far || across < w0 || across > wide) continue;
                    int idx = (int)Math.Round(z) * n + (int)Math.Round(x);
                    if (idx < 0 || idx >= n * n || NearSurface(s, idx)) continue;
                    double rise = held - lower - y - MostHoldRaiseM, off = Off(along, across, w1);
                    if (pass == 0) { if (off < 0.25) lower = Math.Max(lower, rise); }
                    else if (rise > 0 && off >= 0.25) slope = Math.Max(slope, rise / off);
                }
        if (count)
        {
            if (lower > 0) System.Threading.Interlocked.Increment(ref HoldsTooHigh);
            else if (slope > HoldSlope) System.Threading.Interlocked.Increment(ref HoldsSteeper);
            else System.Threading.Interlocked.Increment(ref HoldsKept);
        }
        return (slope, lower);
    }

    /// <summary>
    /// A leaf's bare ground on the blend's grid (#3355): each lattice vertex (x, y, z in grid metres) kept at the cell it lies
    /// nearest; a cell is covered where a vertex lies within the lattice's step of it (~1.2 m, ~2.4 m on a coarser leaf).
    /// </summary>
    public sealed class BareGround
    {
        private readonly int[] _at;
        private readonly float[] _v;
        private readonly bool[] _mine;
        private readonly int _n, _reach;

        /// <param name="columns">Vertices per row of the lattice.</param>
        /// <param name="vertices">x y z per vertex of the lattice, row-major, in a frame whose (0, 0) is grid cell
        /// (<paramref name="offset"/>, <paramref name="offset"/>). A vertex without a height covers but has no ground; one without
        /// a position either (NaN: a lake, past the border, in a leaf's own lattice) is placed by the lattice's plan (an affine
        /// fit of the others). A vertex whose x is infinite is left out: it does not cover.</param>
        /// <param name="margin">Rows and columns round the lattice that are the neighbours' (<see cref="Mine"/>).</param>
        public BareGround(float[] vertices, int columns, double offset, int margin = 0)
        {
            _n = ChunkFormat.GridSize;
            _at = new int[_n * _n];
            _mine = new bool[_n * _n];
            Array.Fill(_at, -1);
            int count = vertices.Length / 3, side = columns;
            _v = new float[vertices.Length];
            // the lattice's plan: x and z as affine in the vertex's column and row, fitted on the vertices with data
            double s00 = 0, s01 = 0, s02 = 0, s11 = 0, s12 = 0, s22 = 0, x0 = 0, x1 = 0, x2 = 0, z0 = 0, z1 = 0, z2 = 0;
            for (int v = 0; v < count; v++)
            {
                if (!float.IsFinite(vertices[v * 3]) || !float.IsFinite(vertices[v * 3 + 2]) || float.IsNaN(vertices[v * 3 + 1])) continue;
                double a = v % side, b = v / side, x = vertices[v * 3], z = vertices[v * 3 + 2];
                s00 += 1; s01 += a; s02 += b; s11 += a * a; s12 += a * b; s22 += b * b;
                x0 += x; x1 += a * x; x2 += b * x; z0 += z; z1 += a * z; z2 += b * z;
            }
            var (px, pz) = (Solve(s00, s01, s02, s11, s12, s22, x0, x1, x2), Solve(s00, s01, s02, s11, s12, s22, z0, z1, z2));
            _reach = px is { } fx && pz is { } fz ? Math.Max(1, (int)Math.Ceiling(Math.Sqrt(fx.A * fx.A + fz.A * fz.A))) : 1;
            for (int v = 0; v < count; v++)
            {
                float y = vertices[v * 3 + 1];
                double x = vertices[v * 3], z = vertices[v * 3 + 2];
                if (double.IsInfinity(x)) continue;   // left out
                if (double.IsNaN(x) || double.IsNaN(z))
                {
                    if (px is not { } ax || pz is not { } az) continue;
                    double a = v % side, b = v / side;
                    (x, z) = (ax.C + ax.A * a + ax.B * b, az.C + az.A * a + az.B * b);
                }
                x += offset; z += offset;
                (_v[v * 3], _v[v * 3 + 1], _v[v * 3 + 2]) = ((float)x, y, (float)z);
                int c = (int)Math.Round(x), r = (int)Math.Round(z);
                if (c < 0 || r < 0 || c >= _n || r >= _n) continue;
                if (_at[r * _n + c] < 0 || !float.IsNaN(y)) _at[r * _n + c] = v * 3;
                int col = v % side, row = v / side, rows = count / side;
                if (col >= margin && col < side - margin && row >= margin && row < rows - margin) _mine[r * _n + c] = true;
            }
        }

        /// <summary>The least-squares c + a·col + b·row from the normal equations' sums, or null when they are singular.</summary>
        private static (double C, double A, double B)? Solve(double s00, double s01, double s02, double s11, double s12, double s22,
            double t0, double t1, double t2)
        {
            double det = s00 * (s11 * s22 - s12 * s12) - s01 * (s01 * s22 - s12 * s02) + s02 * (s01 * s12 - s11 * s02);
            if (Math.Abs(det) < 1e-9) return null;
            double c = (t0 * (s11 * s22 - s12 * s12) - s01 * (t1 * s22 - s12 * t2) + s02 * (t1 * s12 - s11 * t2)) / det;
            double a = (s00 * (t1 * s22 - s12 * t2) - t0 * (s01 * s22 - s12 * s02) + s02 * (s01 * t2 - t1 * s02)) / det;
            double b = (s00 * (s11 * t2 - t1 * s12) - s01 * (s01 * t2 - t1 * s02) + t0 * (s01 * s12 - s11 * s02)) / det;
            return (c, a, b);
        }

        public (float X, float Y, float Z)? At(int c, int r)
        {
            if (c < 0 || r < 0 || c >= _n || r >= _n || _at[r * _n + c] is not (>= 0 and var v) || float.IsNaN(_v[v + 1])) return null;
            return (_v[v], _v[v + 1], _v[v + 2]);
        }

        /// <summary>Whether one of the leaf's own vertices (not its margin's) lies at the cell.</summary>
        public bool Mine(int c, int r) => c >= 0 && r >= 0 && c < _n && r < _n && _mine[r * _n + c];

        public bool Covers(int c, int r)
        {
            for (int b = r - _reach; b <= r + _reach; b++)
                for (int a = c - _reach; a <= c + _reach; a++)
                    if (a >= 0 && b >= 0 && a < _n && b < _n && _at[b * _n + a] >= 0) return true;
            return false;
        }
    }

    /// <summary>Past a ramped end the ground is held this far under the road (#3355): the ramp's end stands just over it.</summary>
    private const double RampHoldDrop = 0.03;

    private sealed record Scratch(float[] Lo, float[] Hi, float[] CoreDist, float[] EdgeDist, byte[] Seen, List<int> Touched, int N);

    /// <summary>
    /// One segment's centreline, in lattice units (1 m), with its two edge offsets and, per side,
    /// the kerb of a sidewalk (#119): the ground under the slab (<c>RoadStreetBuilder</c>, whose
    /// own collision is what is stood on) stays at the road's height, and that side's slopes start
    /// at the sidewalk's top past its outer edge, so stepping off it carries on level and the one
    /// cell from road to slope height lies under the slab. Raising the ground under the slab
    /// itself let it poke through on the outside of a climbing bend, where the blend's
    /// perpendicular-foot height and the slab's level cross-section part by centimetres. Only
    /// alongside the piece, not round its ends: past an open end lies a junction mouth.
    /// </summary>
    private readonly struct Line
    {
        private readonly float[] _p;
        private readonly int _count;
        private readonly double _left, _right, _reach, _radius, _raiseLeft, _raiseRight, _endEdge, _forecourt;
        // a transition's level cross-section (#818): its edges per point, else _left and _right all along
        private readonly double[]? _leftAt, _rightAt;
        // the line really ends there (no straight continuation into another segment)
        private readonly bool _startOpen, _endOpen;

        public Line(RoadSegment seg, bool startCarries, bool endCarries, RoadTransition? transition = null)
        {
            _startOpen = !startCarries;
            _endOpen = !endCarries;
            _p = seg.Points;
            _count = seg.PointCount;
            _reach = RoadEmbankment.Reach(seg.Class);
            var a = seg.Attributes;
            _forecourt = Forecourts && (a.Flags & RoadAttrFlags.Urban) != 0 ? ForecourtM : 0;
            _reach += _forecourt;   // the cut slope runs its whole length past the forecourt, so the bound meets the hillside as before
            _leftAt = _rightAt = null;
            if (transition is not null)
            {
                // its section at every point: the carriageway's edges and the bands beyond, as wide as they are there
                var sections = SegmentSections.Of(seg, transition);
                _leftAt = new double[_count];
                _rightAt = new double[_count];
                for (int i = 0; i < _count; i++)
                {
                    _leftAt[i] = Math.Max(sections.OuterLeft(i), ChunkFormat.SpacingM);
                    _rightAt[i] = Math.Max(sections.OuterRight(i), ChunkFormat.SpacingM);
                }
                _left = _leftAt.Max();
                _right = _rightAt.Max();
                int last = _count - 1;
                _endEdge = Math.Max(Math.Max(Math.Max(-sections.RibbonLeft[0], sections.RibbonRight[0]),
                    Math.Max(-sections.RibbonLeft[last], sections.RibbonRight[last])), ChunkFormat.SpacingM);
                _raiseLeft = sections.LeftProfile[0]?.OuterHeight ?? 0;
                _raiseRight = sections.RightProfile[0]?.OuterHeight ?? 0;
            }
            else
            {
                _left = RoadEmbankment.EdgeOffset(seg, right: false);
                _right = RoadEmbankment.EdgeOffset(seg, right: true);
                // round the line's ends only the carriageway is level: a sidewalk stops at the end of
                // its piece, and past it may lie a corner patch (or nothing) at another height
                _endEdge = Math.Max(Math.Max(seg.Width, a.WidthCm / 100.0) * 0.5, ChunkFormat.SpacingM);
                // the side's outer height (#119 sidewalk top; #120 the sidewalk behind a bike path)
                _raiseLeft = RoadStreetSection.For(a.Left)?.OuterHeight ?? 0;
                _raiseRight = RoadStreetSection.For(a.Right)?.OuterHeight ?? 0;
            }
            _radius = Math.Max(_left, _right) + _reach;
        }

        private double X(int i) => _p[i * 3] / ChunkFormat.SpacingM;
        private double Y(int i) => _p[i * 3 + 1];
        private double Z(int i) => _p[i * 3 + 2] / ChunkFormat.SpacingM;

        /// <summary>The strip around piece i (i to i+1): every cell within the radius whose foot is on it.</summary>
        public void Piece(Scratch s, int i)
        {
            double ax = X(i), az = Z(i), bx = X(i + 1), bz = Z(i + 1);
            double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 1e-6) return;
            // a transition's piece runs from its one end's width to its other's: as wide as the wider all along, its slopes stood
            // up to a taper's width aside of the next piece's, a step across the bank steep enough to be drawn as rock (#2563)
            double left = _leftAt?[i] ?? _left, right = _rightAt?[i] ?? _right;
            double leftEnd = _leftAt?[i + 1] ?? _left, rightEnd = _rightAt?[i + 1] ?? _right;
            // past each end by what the bend there needs: the outside of a turn of θ opens a gap
            // of θ·radius at the slope's reach, which the two pieces close half each
            Strip(s, ax, az, Y(i), Y(i + 1), (bx - ax) / len, (bz - az) / len, len, -Overlap(i), len + Overlap(i + 1),
                startEnd: i == 0 && _startOpen, endEnd: i + 1 == _count - 1 && _endOpen, left, right, leftEnd, rightEnd);
        }

        /// <summary>Every cell within the radius of vertex i, at that vertex's height: a strip of no length.</summary>
        public void Disc(Scratch s, int i)
        {
            // the side a cell is on, from the direction through the vertex
            int a = Math.Max(0, i - 1), b = Math.Min(_count - 1, i + 1);
            double fx = X(b) - X(a), fz = Z(b) - Z(a), fl = Math.Sqrt(fx * fx + fz * fz);
            if (fl < 1e-6) return;
            double left = _leftAt?[i] ?? _left, right = _rightAt?[i] ?? _right;
            double rad = (Math.Max(left, right) + _reach) / ChunkFormat.SpacingM;
            Strip(s, X(i), Z(i), Y(i), Y(i), fx / fl, fz / fl, 0, -rad, rad, startEnd: i == 0, endEnd: i == _count - 1, left, right, left, right);
        }

        /// <summary>
        /// Every cell within the radius of the piece from (ax, az) along (ux, uz) for len, whose
        /// position along it lies in [a0, a1]: under the road (nearest centreline wins) or on its
        /// slope (tightest bound wins). One loop with the cell logic inline: it runs a few hundred
        /// thousand times a tile, and a Debug build does not inline a call. <paramref name="startEnd"/>
        /// / <paramref name="endEnd"/>: the strip's start / end is the line's own end (not a bend
        /// between two pieces, whose outside wedge only these overhangs cover). The section's edges run straight from
        /// <paramref name="left"/> and <paramref name="right"/> at the start to <paramref name="leftEnd"/> and <paramref name="rightEnd"/>.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        private void Strip(Scratch s, double ax, double az, double ay, double by, double ux, double uz,
            double len, double a0, double a1, bool startEnd, bool endEnd, double left, double right,
            double leftEnd, double rightEnd)
        {
            float[] lo = s.Lo, hi = s.Hi, coreDist = s.CoreDist, edgeDist = s.EdgeDist;
            byte[] seen = s.Seen;
            var touched = s.Touched;
            int n = s.N;
            double reach = _reach, spacing = ChunkFormat.SpacingM;
            double raiseLeft = _raiseLeft, raiseRight = _raiseRight, endEdge = _endEdge;
            double fill = RoadEmbankment.FillSlope, cut = RoadEmbankment.CutSlope, forecourt = _forecourt;
            // right of the drawing direction, X east and Z south
            double rx = -uz, rz = ux;
            double rad = (Math.Max(Math.Max(left, right), Math.Max(leftEnd, rightEnd)) + reach) / spacing;
            double leftGrow = leftEnd - left, rightGrow = rightEnd - right;

            // corners of the strip, for the row range
            double minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (var (al, pe) in (ReadOnlySpan<(double, double)>)[(a0, -rad), (a0, rad), (a1, -rad), (a1, rad)])
            {
                double z = az + uz * al + rz * pe;
                minZ = Math.Min(minZ, z);
                maxZ = Math.Max(maxZ, z);
            }
            int r0 = Math.Max(0, (int)Math.Ceiling(minZ)), r1 = Math.Min(n - 1, (int)Math.Floor(maxZ));
            double rad2 = rad * rad;

            for (int r = r0; r <= r1; r++)
            {
                double dz = r - az;
                // along(x) = (x - ax)·ux + dz·uz in [a0, a1]; perp(x) = (x - ax)·rx + dz·rz in [-rad, rad]
                double xMin = double.MinValue, xMax = double.MaxValue;
                if (!ClipRange(ux, dz * uz, a0, a1, ref xMin, ref xMax)) continue;
                if (!ClipRange(rx, dz * rz, -rad, rad, ref xMin, ref xMax)) continue;
                int c0 = Math.Max(0, (int)Math.Ceiling(ax + xMin)), c1 = Math.Min(n - 1, (int)Math.Floor(ax + xMax));
                int row = r * n;
                for (int c = c0; c <= c1; c++)
                {
                    double dx = c - ax;
                    double along = dx * ux + dz * uz, perp = dx * rx + dz * rz;
                    double over = along < 0 ? -along : along > len ? along - len : 0;
                    double d2 = perp * perp + over * over;
                    if (d2 > rad2) continue;   // the round ends
                    double dist = (over > 0 ? Math.Sqrt(d2) : Math.Abs(perp)) * spacing;
                    bool pastEnd = (along < 0 && startEnd) || (along > len && endEnd);
                    double t = len <= 0 || along <= 0 ? 0 : along >= len ? 1 : along / len;
                    double edge = perp >= 0 ? right + rightGrow * t : left + leftGrow * t;
                    double fromEdge = dist - (pastEnd ? Math.Min(endEdge, edge) : edge);
                    if (fromEdge > reach) continue;
                    double y = ay + (by - ay) * t;
                    int idx = row + c;
                    // a kerbed sidewalk's side, alongside the piece: its slopes start just under the
                    // sidewalk's top (the lattice cell across its outer edge interpolates toward the
                    // slope, and on a climbing street would rise through the slab's last metre)
                    double raise = pastEnd ? 0 : perp >= 0 ? raiseRight : raiseLeft;
                    if (raise > 0 && fromEdge > 0) y += Math.Max(0, raise - SlabEdgeDrop);

                    if (fromEdge <= 0)
                    {
                        // under the road: the centreline's height at this cell's own foot,
                        // nearest segment wins outright
                        if (seen[idx] == 0) { seen[idx] = 1; touched.Add(idx); }
                        else if (dist >= coreDist[idx]) continue;
                        coreDist[idx] = (float)dist;
                        lo[idx] = hi[idx] = (float)y;
                        continue;
                    }
                    float l = (float)(y - fill * fromEdge);
                    float h = (float)(forecourt <= 0 ? y + cut * fromEdge
                        : fromEdge <= forecourt ? y + ForecourtRise * fromEdge
                        : y + ForecourtRise * forecourt + cut * (fromEdge - forecourt));
                    if (seen[idx] == 0)
                    {
                        seen[idx] = 1;
                        touched.Add(idx);
                        coreDist[idx] = float.PositiveInfinity;
                        edgeDist[idx] = (float)fromEdge;
                        lo[idx] = l;
                        hi[idx] = h;
                        continue;
                    }
                    if (coreDist[idx] < float.PositiveInfinity) continue;   // a slope never reaches under a road
                    if (l > lo[idx]) lo[idx] = l;
                    if (h < hi[idx]) hi[idx] = h;
                    if (fromEdge < edgeDist[idx]) edgeDist[idx] = (float)fromEdge;
                }
            }
        }

        /// <summary>
        /// Whether vertex i needs a round cap: the line's two ends, and bends sharp enough that the
        /// pieces' overlap leaves a wedge on the outside at the slope's full reach.
        /// </summary>
        public bool NeedsDisc(int i) =>
            i == 0 ? _startOpen : i == _count - 1 ? _endOpen : Turn(i) * _radius * 0.5 > PieceOverlapM;

        /// <summary>How far the pieces meeting at vertex i run on past it: 0 at the line's ends.</summary>
        private double Overlap(int i) =>
            i == 0 || i == _count - 1 ? 0 : Math.Min(PieceOverlapM, Turn(i) * _radius * 0.5 + 0.05) / ChunkFormat.SpacingM;

        /// <summary>Angle the line turns through at interior vertex i, radians.</summary>
        private double Turn(int i)
        {
            double ux = X(i) - X(i - 1), uz = Z(i) - Z(i - 1), vx = X(i + 1) - X(i), vz = Z(i + 1) - Z(i);
            double lu = Math.Sqrt(ux * ux + uz * uz), lv = Math.Sqrt(vx * vx + vz * vz);
            if (lu < 1e-6 || lv < 1e-6) return 0;
            return Math.Acos(Math.Clamp((ux * vx + uz * vz) / (lu * lv), -1, 1));
        }
    }

    /// <summary>
    /// Every cell over a bore (its half width and a metre, plan) is lifted to at least the crown plus
    /// <see cref="RoadTunnels.GroundOverCrown"/>; a road's own surface is left alone (a street
    /// crossing over is the bore's roof, and the bore is sized under it). No visual clearance there:
    /// the ground is the roof. Nothing past the line's two ends (the plane square to it there) is lifted, by any of its pieces:
    /// past a mouth lies its approach, and a short first piece left the next one to round its own end out through the mouth,
    /// a wall of ground at the crown's height standing across the approach (#2515).
    /// </summary>
    private static void OverBore(Scratch s, float[] p, int count, float half, float height)
    {
        int n = s.N;
        double sp = ChunkFormat.SpacingM, reach = half + 1.0;
        if (count < 2) return;
        // the planes at the two ends: a point and the line's direction out of it there
        static (double X, double Z, double Ux, double Uz) Plane(float[] p, int end, int inner)
        {
            double ux = p[end * 3] - p[inner * 3], uz = p[end * 3 + 2] - p[inner * 3 + 2], l = Math.Sqrt(ux * ux + uz * uz);
            return l < 1e-9 ? (p[end * 3], p[end * 3 + 2], 0, 0) : (p[end * 3], p[end * 3 + 2], ux / l, uz / l);
        }
        var first = Plane(p, 0, 1);
        var last = Plane(p, count - 1, count - 2);
        for (int i = 0; i + 1 < count; i++)
        {
            double ax = p[i * 3], az = p[i * 3 + 2], bx = p[i * 3 + 3], bz = p[i * 3 + 5];
            int c0 = Math.Max(0, (int)Math.Floor((Math.Min(ax, bx) - reach) / sp)), c1 = Math.Min(n - 1, (int)Math.Ceiling((Math.Max(ax, bx) + reach) / sp));
            int r0 = Math.Max(0, (int)Math.Floor((Math.Min(az, bz) - reach) / sp)), r1 = Math.Min(n - 1, (int)Math.Ceiling((Math.Max(az, bz) + reach) / sp));
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    double x = c * sp, z = r * sp;
                    double raw = l2 < 1e-12 ? 0 : ((x - ax) * dx + (z - az) * dz) / l2;
                    // not past the line's ends: past a mouth lies its approach, at road height
                    if ((x - first.X) * first.Ux + (z - first.Z) * first.Uz > 0 || (x - last.X) * last.Ux + (z - last.Z) * last.Uz > 0) continue;
                    double t = Math.Clamp(raw, 0, 1);
                    double ex = ax + dx * t - x, ez = az + dz * t - z;
                    if (ex * ex + ez * ez > reach * reach) continue;
                    int idx = r * n + c;
                    if (s.Seen[idx] != 0 && s.CoreDist[idx] < float.PositiveInfinity) continue;   // a road surface
                    float lift = (float)(p[i * 3 + 1] + (p[i * 3 + 4] - p[i * 3 + 1]) * t + height + RoadTunnels.GroundOverCrown);
                    if (s.Seen[idx] == 0)
                    {
                        s.Seen[idx] = 1;
                        s.Touched.Add(idx);
                        s.CoreDist[idx] = float.PositiveInfinity;
                        s.Lo[idx] = lift;
                        s.Hi[idx] = float.PositiveInfinity;
                    }
                    else
                    {
                        if (lift > s.Lo[idx]) s.Lo[idx] = lift;
                        if (s.Hi[idx] < s.Lo[idx]) s.Hi[idx] = s.Lo[idx];
                    }
                    s.EdgeDist[idx] = float.PositiveInfinity;   // no clearance: the ground is the roof
                }
        }
    }

    /// <summary>
    /// The cells under a triangulated surface take its height there (the plane through each
    /// triangle's vertices), with the full clearance; a road's own surface keeps its height. A
    /// <paramref name="core"/> surface (a junction cap) becomes road surface itself: no slope
    /// reaches under it afterwards and walls never free it.
    /// </summary>
    private static void UnderSurface(Scratch s, float[] v, ushort[] indices, bool core)
    {
        int n = s.N;
        double sp = ChunkFormat.SpacingM;
        for (int k = 0; k + 2 < indices.Length; k += 3)
        {
            int i0 = indices[k] * 3, i1 = indices[k + 1] * 3, i2 = indices[k + 2] * 3;
            double ax = v[i0] / sp, az = v[i0 + 2] / sp, bx = v[i1] / sp, bz = v[i1 + 2] / sp, cx = v[i2] / sp, cz = v[i2 + 2] / sp;
            double det = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
            if (Math.Abs(det) < 1e-9) continue;
            int c0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)))), c1 = Math.Min(n - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx))));
            int r0 = Math.Max(0, (int)Math.Ceiling(Math.Min(az, Math.Min(bz, cz)))), r1 = Math.Min(n - 1, (int)Math.Floor(Math.Max(az, Math.Max(bz, cz))));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    double l0 = ((bz - cz) * (c - cx) + (cx - bx) * (r - cz)) / det;
                    double l1 = ((cz - az) * (c - cx) + (ax - cx) * (r - cz)) / det;
                    double l2 = 1 - l0 - l1;
                    if (l0 < -1e-9 || l1 < -1e-9 || l2 < -1e-9) continue;
                    int idx = r * n + c;
                    if (s.Seen[idx] != 0 && s.CoreDist[idx] < float.PositiveInfinity) continue;
                    if (s.Seen[idx] == 0) { s.Seen[idx] = 1; s.Touched.Add(idx); }
                    s.CoreDist[idx] = core ? 0f : float.PositiveInfinity;
                    s.EdgeDist[idx] = 0;   // under the surface: the full clearance
                    s.Lo[idx] = s.Hi[idx] = (float)(l0 * v[i0 + 1] + l1 * v[i1 + 1] + l2 * v[i2 + 1]);
                }
        }
    }

    /// <summary>
    /// Shapes the ground at a retaining wall so the heightfield's one-cell transition lies on the
    /// wall's solid side, under its cover, and the face side is clean (<see cref="RoadEmbankment"/>).
    /// Depth is measured from the face into the solid (left of the points).
    /// Fill wall: every cell shallower than <see cref="RoadEmbankment.FreeDepth"/>, the valley floor
    /// past the face included, loses its lower bound (the fill slope, or the road itself in the
    /// strip under the road's edge): the ground falls to the valley floor and the cover holds the
    /// road over it. The last <see cref="RoadEmbankment.FreeDepth"/> of a run keeps its road cells,
    /// so no dip opens under the road past the cover's end.
    /// Cut wall: every slope cell from just in front of the face to that depth is levelled with the
    /// road (the paved gutter, and the shelf under the crown); deeper, the hillside is released.
    /// A road's surface is never raised or lowered by a cut wall.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private static void FreeBehindWall(Scratch s, RoadLinearProp wall)
    {
        int count = wall.PointCount;
        if (count < 2) return;
        bool fill = wall.Type == LinearPropType.RetainingWallFill;
        double sp = ChunkFormat.SpacingM;
        double free = RoadEmbankment.FreeDepth / sp;
        double q0 = fill ? -(RoadEmbankment.RoadReachM + 1.0) / sp : -(RoadEmbankment.CutFaceOffset + 0.5) / sp;
        double q1 = fill ? free : (RoadEmbankment.CoverDepth + RoadEmbankment.RoadReachM) / sp;
        int n = s.N;

        double total = 0;
        for (int i = 0; i < count - 1; i++)
            total += Math.Sqrt(Sq(wall.Points[(i + 1) * 4] - wall.Points[i * 4]) + Sq(wall.Points[(i + 1) * 4 + 2] - wall.Points[i * 4 + 2])) / sp;

        double start = 0;
        for (int i = 0; i < count - 1; i++)
        {
            double ax = wall.Points[i * 4] / sp, az = wall.Points[i * 4 + 2] / sp;
            double bx = wall.Points[(i + 1) * 4] / sp, bz = wall.Points[(i + 1) * 4 + 2] / sp;
            float fa = wall.Points[i * 4 + 1], fb = wall.Points[(i + 1) * 4 + 1];
            double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 1e-6) continue;
            double ux = (bx - ax) / len, uz = (bz - az) / len;
            double lx = uz, lz = -ux;   // left, X east and Z south
            double a0 = i == 0 ? 0 : -PieceOverlapM / sp, a1 = i + 1 == count - 1 ? len : len + PieceOverlapM / sp;

            double minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (var (al, q) in (ReadOnlySpan<(double, double)>)[(a0, q0), (a0, q1), (a1, q0), (a1, q1)])
            {
                double z = az + uz * al + lz * q;
                minZ = Math.Min(minZ, z);
                maxZ = Math.Max(maxZ, z);
            }
            int r0 = Math.Max(0, (int)Math.Ceiling(minZ)), r1 = Math.Min(n - 1, (int)Math.Floor(maxZ));
            for (int r = r0; r <= r1; r++)
            {
                double dz = r - az;
                double xMin = double.MinValue, xMax = double.MaxValue;
                if (!ClipRange(ux, dz * uz, a0, a1, ref xMin, ref xMax)) continue;
                if (!ClipRange(lx, dz * lz, q0, q1, ref xMin, ref xMax)) continue;
                int c0 = Math.Max(0, (int)Math.Ceiling(ax + xMin)), c1 = Math.Min(n - 1, (int)Math.Floor(ax + xMax));
                int row = r * n;
                for (int c = c0; c <= c1; c++)
                {
                    int idx = row + c;
                    if (s.Seen[idx] == 0) continue;
                    bool core = s.CoreDist[idx] < float.PositiveInfinity;
                    double dx = c - ax, along = dx * ux + dz * uz, q = dx * lx + dz * lz;
                    if (fill)
                    {
                        if (q >= free) continue;
                        if (core)
                        {
                            // only this road's own cells inside the face: the planner keeps every
                            // other line out from under the cover
                            if (q < 0) continue;
                            double at = start + along;
                            if (at < free || at > total - free) continue;
                        }
                        s.Lo[idx] = float.NegativeInfinity;
                    }
                    else if (!core)
                    {
                        if (q < free)
                        {
                            float foot = (float)(fa + (fb - fa) * Math.Clamp(along / len, 0, 1));
                            s.Lo[idx] = s.Hi[idx] = foot;
                        }
                        else
                        {
                            s.Lo[idx] = float.NegativeInfinity;
                            s.Hi[idx] = float.PositiveInfinity;
                        }
                    }
                }
            }
            start += len;
        }
    }

    private static double Sq(double v) => v * v;

    /// <summary>
    /// A flush strip of carriageway beside a segment (#123, a turn lane's widening): its cells are
    /// road, held at the strip's height like a ribbon's core, so no slope reaches under them.
    /// </summary>
    private static void HoldUnderPavement(Scratch s, RoadAreaProp strip) =>
        Rasterise(s, strip, (idx, y) =>
        {
            if (s.Seen[idx] == 0) { s.Seen[idx] = 1; s.Touched.Add(idx); }
            else if (s.CoreDist[idx] < float.PositiveInfinity) return;   // a ribbon's own cell stays the ribbon's
            s.CoreDist[idx] = 0.5f;
            s.Lo[idx] = s.Hi[idx] = y;
        });

    /// <summary>
    /// The ground stays at a flush pad's height this far out from its edge, then climbs at the cut
    /// slope: one lattice diagonal, so every vertex of a terrain quad that overlaps the pad is held
    /// at or under it.
    /// </summary>
    private static readonly double PadRimM = ChunkFormat.SpacingM * Math.Sqrt(2);

    /// <summary>
    /// The embankment round a flush pad (#603): <see cref="HoldUnderPavement"/> pins only the lattice
    /// points inside it, so the terrain triangles across its edge rose from the pad to the raw ground
    /// one cell out and, wherever that stood higher, surfaced through the pad as straight-edged
    /// wedges on the lattice diagonals. Every cell within <see cref="RoadEmbankment.MinorReachM"/>
    /// of an outline edge (an edge only one of the prop's triangles uses) is clamped like a road's
    /// slope from the edge's height there: no lower than the fill slope, and no higher than the pad
    /// out to <see cref="PadRimM"/>, the cut slope past it. A road's own cell keeps its height, and
    /// a pad held afterwards takes its cells back.
    /// </summary>
    private static void RimAroundPavement(Scratch s, RoadAreaProp pad)
    {
        var v = pad.Vertices;
        var ix = pad.Indices;
        var edges = new Dictionary<(int, int), int>();
        for (int t = 0; t + 2 < ix.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                int a = ix[t + k], b = ix[t + (k + 1) % 3];
                var key = a < b ? (a, b) : (b, a);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }

        int n = s.N;
        double sp = ChunkFormat.SpacingM, reach = RoadEmbankment.MinorReachM;
        double fill = RoadEmbankment.FillSlope, cut = RoadEmbankment.CutSlope;
        foreach (var ((ia, ib), uses) in edges)
        {
            if (uses != 1) continue;   // shared by two triangles: inside the pad
            double ax = v[ia * 3], ay = v[ia * 3 + 1], az = v[ia * 3 + 2];
            double bx = v[ib * 3], by = v[ib * 3 + 1], bz = v[ib * 3 + 2];
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            int c0 = Math.Max(0, (int)Math.Ceiling((Math.Min(ax, bx) - reach) / sp)), c1 = Math.Min(n - 1, (int)Math.Floor((Math.Max(ax, bx) + reach) / sp));
            int r0 = Math.Max(0, (int)Math.Ceiling((Math.Min(az, bz) - reach) / sp)), r1 = Math.Min(n - 1, (int)Math.Floor((Math.Max(az, bz) + reach) / sp));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    int idx = r * n + c;
                    if (s.Seen[idx] != 0 && s.CoreDist[idx] < float.PositiveInfinity) continue;   // a road's own cell
                    double x = c * sp, z = r * sp;
                    double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
                    double ex = ax + dx * t - x, ez = az + dz * t - z;
                    double d = Math.Sqrt(ex * ex + ez * ez);
                    if (d > reach) continue;
                    double y = ay + (by - ay) * t;
                    float lo = (float)(y - fill * d), hi = (float)(y + cut * Math.Max(0, d - PadRimM));
                    if (s.Seen[idx] == 0)
                    {
                        s.Seen[idx] = 1;
                        s.Touched.Add(idx);
                        s.CoreDist[idx] = float.PositiveInfinity;
                        s.EdgeDist[idx] = (float)d;
                        s.Lo[idx] = lo;
                        s.Hi[idx] = hi;
                        continue;
                    }
                    if (lo > s.Lo[idx]) s.Lo[idx] = lo;
                    if (hi < s.Hi[idx]) s.Hi[idx] = hi;
                    if (d < s.EdgeDist[idx]) s.EdgeDist[idx] = (float)d;
                }
        }
    }

    /// <summary>Calls <paramref name="cell"/> for every lattice cell inside one of the prop's triangles, with the surface height there.</summary>
    private static void Rasterise(Scratch s, RoadAreaProp prop, Action<int, float> cell)
    {
        var v = prop.Vertices;
        var ix = prop.Indices;
        double sp = ChunkFormat.SpacingM;
        int n = s.N;
        for (int t = 0; t + 2 < ix.Length; t += 3)
        {
            int a = ix[t] * 3, b = ix[t + 1] * 3, c = ix[t + 2] * 3;
            double ax = v[a] / sp, az = v[a + 2] / sp, bx = v[b] / sp, bz = v[b + 2] / sp, cx = v[c] / sp, cz = v[c + 2] / sp;
            double det = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
            if (Math.Abs(det) < 1e-12) continue;
            int c0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)))), c1 = Math.Min(n - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx))));
            int r0 = Math.Max(0, (int)Math.Ceiling(Math.Min(az, Math.Min(bz, cz)))), r1 = Math.Min(n - 1, (int)Math.Floor(Math.Max(az, Math.Max(bz, cz))));
            for (int r = r0; r <= r1; r++)
                for (int col = c0; col <= c1; col++)
                {
                    double wa = ((bz - cz) * (col - cx) + (cx - bx) * (r - cz)) / det;
                    double wb = ((cz - az) * (col - cx) + (ax - cx) * (r - cz)) / det;
                    double wc = 1 - wa - wb;
                    if (wa < -1e-9 || wb < -1e-9 || wc < -1e-9) continue;
                    cell(r * n + col, (float)(wa * v[a + 1] + wb * v[b + 1] + wc * v[c + 1]));
                }
        }
    }

    /// <summary>How far under a raised island's top the ground is held.</summary>
    private const float IslandClearance = 0.05f;

    /// <summary>
    /// Holds the ground under a raised roundabout island (#122) below its top, so a mound in the
    /// terrain does not poke through the island's surface: each cell inside one of its triangles
    /// may lie no higher than the top there less <see cref="IslandClearance"/>. A road's own cell
    /// is never touched; the island's kerb and top are <c>IslandBuilder</c>'s mesh and collision.
    /// </summary>
    private static void HoldUnderIsland(Scratch s, RoadAreaProp island, float deckLift) =>
        Rasterise(s, island, (idx, y) =>
        {
            float top = y + deckLift + island.Height - IslandClearance;
            if (s.Seen[idx] == 0)
            {
                s.Seen[idx] = 1;
                s.Touched.Add(idx);
                s.CoreDist[idx] = float.PositiveInfinity;
                s.Lo[idx] = float.NegativeInfinity;
                s.Hi[idx] = top;
                return;
            }
            if (s.CoreDist[idx] < float.PositiveInfinity) return;
            if (top < s.Hi[idx]) s.Hi[idx] = top;
            if (s.Lo[idx] > s.Hi[idx]) s.Lo[idx] = s.Hi[idx];
        });

    /// <summary>Narrows [xMin, xMax] to where <c>k·x + c</c> lies in [lo, hi]; false if empty.</summary>
    private static bool ClipRange(double k, double c, double lo, double hi, ref double xMin, ref double xMax)
    {
        if (Math.Abs(k) < 1e-12) return c >= lo && c <= hi;
        double x0 = (lo - c) / k, x1 = (hi - c) / k;
        if (x0 > x1) (x0, x1) = (x1, x0);
        xMin = Math.Max(xMin, x0);
        xMax = Math.Min(xMax, x1);
        return xMin <= xMax;
    }
}
