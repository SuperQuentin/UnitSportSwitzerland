namespace UnitSport.Terrain.Format;

/// <summary>What a kerb slot is handed out for (#2252). The allocator treats every kind alike; the kind is kept on the slot.</summary>
public enum SlotKind : byte
{
    Lamp = 0,
    Tree = 1,
    BikeRack = 2,
    Bin = 3,
    Bench = 4,
    Bollard = 5,
    ParkedCar = 6,
    Other = 7,
}

/// <summary>Which sides of a street a request fills.</summary>
public enum SlotSides : byte
{
    /// <summary>Both sides, each on its own rhythm.</summary>
    Both = 0,
    /// <summary>Both sides, the left one half a spacing on (lamps staggered across a wide street).</summary>
    Staggered = 1,
    /// <summary>One side only: the one with a sidewalk, else the right of the street's drawing.</summary>
    One = 2,
}

/// <summary>
/// A request for slots (#2252): what, how far apart, how far from the kerb and from everything else. Spacing comes from
/// <see cref="SpacingFor"/> by the settlement class where the slot would be (0 there: none); without it, <see cref="Spacing"/>.
/// </summary>
public sealed record SlotRequest(SlotKind Kind, float Spacing)
{
    /// <summary>The spacing by settlement class (0: no slots there); null: <see cref="Spacing"/> everywhere.</summary>
    public Func<SettlementClass, float>? SpacingFor { get; init; }

    /// <summary>Which kerb lines are served (null: all of them), after <see cref="Roads"/>.</summary>
    public Func<KerbSlots.KerbLine, bool>? Lines { get; init; }

    /// <summary>The road classes served (null: car streets, <see cref="KerbSlots.IsStreet"/>).</summary>
    public Func<RoadClass, bool>? Roads { get; init; }

    /// <summary>The slot's own radius: what it takes, kept clear of everything else's.</summary>
    public float Radius { get; init; } = 0.4f;

    /// <summary>
    /// Where across the street: metres from the sidewalk's road edge (its kerb) towards the buildings on a sidewalk, from the
    /// carriageway's edge outward on a road edge without one; negative: onto the carriageway (a parked car's middle).
    /// </summary>
    public float FromKerb { get; init; } = 0.5f;

    /// <summary>
    /// Where across the street from the back instead (#2371): metres in from the sidewalk's far edge (its building side) to the
    /// slot's middle, so a bench stands with its back to the wall or the fence and a bin or a post box against it, the walkway
    /// (<see cref="Walkway"/>) left between it and the kerb. On a road edge without a sidewalk the back edge is the verge's outer
    /// side, <see cref="VergeBack"/> out from the carriageway. NaN (the default): <see cref="FromKerb"/>.
    /// </summary>
    public float FromBack { get; init; } = float.NaN;

    /// <summary>
    /// With <see cref="FromBack"/>, how far the slot reaches out from the back edge towards the kerb (m), the walkway counted
    /// from there: a bench's depth and the legs of whoever sits on it. NaN: twice <see cref="FromBack"/> (its depth).
    /// </summary>
    public float Reach { get; init; } = float.NaN;

    /// <summary>On a road edge without a sidewalk, how far out from the carriageway's edge the back edge is for <see cref="FromBack"/> (m): a village road's verge.</summary>
    public float VergeBack { get; init; } = 1.6f;

    /// <summary>Only sidewalk lines (no road edges).</summary>
    public bool NeedsSidewalk { get; init; }

    /// <summary>Road edges without a sidewalk too (a village road's verge).</summary>
    public bool RoadEdges { get; init; } = true;

    /// <summary>
    /// The walkway a slot on a sidewalk leaves free beside it (m): the slot moves up to the kerb for it, and is not placed
    /// where the sidewalk is narrower still. 1.0 m lets a lamp stand on the common 2 m sidewalk.
    /// </summary>
    public float Walkway { get; init; } = 1.0f;

    /// <summary>Kept this far from a junction's paved core (m): a corner's sight lines and its crossings.</summary>
    public float JunctionClear { get; init; } = 4f;

    /// <summary>How far a slot may slide along the kerb from its rhythm's spot to find room (m); default a third of the spacing.</summary>
    public float Slide { get; init; } = float.NaN;

    public SlotSides Sides { get; init; } = SlotSides.Both;

    /// <summary>
    /// The kerb runs straight (within 20 degrees), the slot squarely across it, and keeps the slot's sidewalk this far along either side (m): a long piece
    /// such as a bench stands along a straight stretch, never across a line's end or round a corner. 0: no check.
    /// </summary>
    public float Straight { get; init; }

    /// <summary>
    /// Extra room kept from what was already there (m), on top of <see cref="Radius"/>, without widening the slot's own circle or
    /// the walkway it needs: a bench keeps a cabinet, a pay machine or a stop's pole a metre off its arms. 0: none.
    /// </summary>
    public float Clear { get; init; }

    /// <summary>A last test on a slot that passed every other, with its kerb line; false: no slot there. Null: none.</summary>
    public Func<KerbSlots.KerbLine, KerbSlot, bool>? Where { get; init; }
}

/// <summary>
/// One slot handed out: where it stands (tile-local, its foot at <see cref="Y"/>, the sidewalk's top or the road edge), the
/// kerb's direction (<see cref="AlongX"/>, <see cref="AlongZ"/>, the street's way) and the way away from the road
/// (<see cref="OutX"/>, <see cref="OutZ"/>, towards the buildings), the settlement class there, the segment and side it
/// belongs to, the sidewalk's width (0 on a road edge), the kerb's own point and the street's grade along the kerb (rise per metre).
/// </summary>
public readonly record struct KerbSlot(SlotKind Kind, float X, float Y, float Z, float AlongX, float AlongZ, float OutX, float OutZ,
    SettlementClass Class, int Segment, bool RightOfSegment, float SidewalkWidth, float KerbX, float KerbZ, float Grade)
{
    /// <summary>On a sidewalk (else a road edge).</summary>
    public bool OnSidewalk => SidewalkWidth > 0;
}

/// <summary>
/// The kerb-slot allocator (#2252, S1 of #2250): positions along a road tile's sidewalks (and village road edges without
/// one) that later street furniture shares, so lamps, trees, bike racks, bins and parked cars never stand on a door, a
/// driveway, a stop, a crossing, a junction's corner or each other. Godot-free and deterministic (a function of the tile's
/// bytes, its buildings and the order of requests), so the game, the server and RoadGen hand out the same slots.
///
/// <para>
/// <see cref="FromTile"/> builds the kerb lines (every at-grade street piece's two sides, chained through the pieces that
/// carry a street on, so a rhythm does not restart at every cut) and blocks what the road tile itself holds: junction cores,
/// crossings (lowered kerbs, zebras, the walkers' lines at lights), stops and signs, signal poles. The caller adds what the
/// road tile does not know (<see cref="BlockDoor"/>, <see cref="Block"/>), then asks with <see cref="Take"/>, most important
/// first: every slot handed out blocks the next requests. API and examples: <c>docs/notes/world/kerb-slots.md</c>.
/// </para>
/// </summary>
public sealed class KerbSlots
{
    /// <summary>A street the allocator serves by default: a car street in town or village (not a motorway, ramp, track or path).</summary>
    /// <summary>
    /// The circle kept clear round a marked bay's centre (m). A parallel bay's centre lies about 1.2 m out from the kerb, so this
    /// keeps a slot 0.5 m inside the sidewalk off the middle ~3.6 m of the bay (the car's doors) and lets it stand at the bay's ends.
    /// </summary>
    public const float BayClear = 2.2f;

    /// <summary>
    /// The circle kept clear round a bike corral's centre (#2374, m): the whole bay and half a metre past its ends, where people
    /// wheel their bikes in and out, so no pole or bin stands at it.
    /// </summary>
    public const float CorralClear = 3.3f;

    public static bool IsStreet(RoadClass c) => c is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane or RoadClass.Square;

    /// <summary>A line the allocator chains: a street, or a footway (an old town's lanes, <see cref="Chains"/>).</summary>
    private static bool Chained(RoadClass c) => IsStreet(c) || c is RoadClass.Path or RoadClass.Link;

    /// <summary>One vertex of a kerb line, at a piece's point, in the chain's direction.</summary>
    public readonly record struct KerbPoint(
        // the centreline point and the across direction (horizontal, unit, towards this side)
        float CX, float CY, float CZ, float AX, float AZ,
        // the kerb line's offset from the centreline along across (m), the sidewalk band's start and end from the kerb (0, 0: none)
        float Kerb, float WalkFrom, float WalkTo, float WalkHeight, int Segment, bool RightOfSegment);

    /// <summary>One side of a chain of street pieces.</summary>
    public sealed class KerbLine
    {
        public required KerbPoint[] Points { get; init; }
        public required float[] Stations { get; init; }
        public required RoadClass Class { get; init; }
        /// <summary>The chain's right side (else its left).</summary>
        public bool Right { get; init; }
        public int Chain { get; init; }
        public float Length => Stations[^1];
    }

    /// <summary>
    /// A chain of pieces carrying one street on between junctions or ends: its centreline (x, y, z per point) in order, the
    /// carriageway's width and class (its first piece's). Old towns hang lamps over these (#2252).
    /// </summary>
    public sealed class Chain
    {
        public required float[] Points { get; init; }
        public required float Width { get; init; }
        public required RoadClass Class { get; init; }
        public int PointCount => Points.Length / 3;
    }

    private readonly List<KerbLine> _lines = new();
    private readonly List<Chain> _chains = new();
    private readonly SettlementMap? _map;
    private readonly Func<float, float, float, bool>? _solid;
    private readonly List<(float X, float Z, float R)> _blocks = new();
    private readonly Dictionary<long, List<int>> _hash = new();
    private readonly List<float[]> _junctions = new();   // triangles: 6 floats each, plan
    private readonly List<(float MinX, float MinZ, float MaxX, float MaxZ)> _junctionBoxes = new();
    private readonly List<KerbSlot> _taken = new();
    // every street's carriageway as capsules by hash cell (#2440): what nothing beside the road may stand in
    private readonly Dictionary<long, List<(float AX, float AZ, float BX, float BZ, float Half, sbyte Layer, int Seg)>> _carriageways = new();
    private readonly List<sbyte> _segmentLayers = new();
    private readonly Dictionary<int, int> _segmentChain = new();   // a chained segment's chain

    /// <summary>The kerb lines (both sides of every chain).</summary>
    public IReadOnlyList<KerbLine> Lines => _lines;

    /// <summary>The chained centrelines, streets and footways.</summary>
    public IReadOnlyList<Chain> Chains => _chains;

    /// <summary>Every slot handed out so far, in order.</summary>
    public IReadOnlyList<KerbSlot> Taken => _taken;

    /// <summary>The blockers' count (checks).</summary>
    public int Blocks => _blocks.Count;

    private const float HashCell = 8f, HashReach = 3f;

    private KerbSlots(SettlementMap? map, Func<float, float, float, bool>? solid) { _map = map; _solid = solid; }

    /// <summary>
    /// The road as it is drawn (#3335): whether (x, z) is on a carriageway or a junction core with its transitions and shifted
    /// kerbs, which the segments' plain width this allocator knows leaves out. A slot is never handed out there; null: the plain
    /// width alone. The game sets <c>RoadSurfaces.Of(roads).OnRoad</c>.
    /// </summary>
    public Func<float, float, bool>? Drawn { get; set; }

    /// <summary><c>--kerbs-by-width</c>: <see cref="Drawn"/> left unasked, the slots as before #3335 (a count's before side).</summary>
    public static bool ByWidth = Environment.GetCommandLineArgs().Contains("--kerbs-by-width");

    /// <summary>Whether (x, z) is on the road as drawn (<see cref="Drawn"/>); false without it.</summary>
    public bool OnDrawnRoad(float x, float z) => !ByWidth && Drawn != null && Drawn(x, z);

    /// <summary>
    /// The allocator over a road tile: its kerb lines and what it blocks itself. <paramref name="map"/> gives each slot its
    /// class (null: open country everywhere, so a request by class gets nothing); <paramref name="solid"/> (x, z, radius)
    /// says whether a building stands within a radius of a point (null: nothing does).
    /// </summary>
    public static KerbSlots FromTile(RoadTile roads, SettlementMap? map, Func<float, float, float, bool>? solid = null)
    {
        var k = new KerbSlots(map, solid);
        k.BuildLines(roads);
        k.BlockTile(roads);
        return k;
    }

    // ---- blockers ---------------------------------------------------------------------------------

    /// <summary>Keeps every slot's circle off a circle of <paramref name="radius"/> round (x, z).</summary>
    public void Block(float x, float z, float radius)
    {
        int id = _blocks.Count;
        _blocks.Add((x, z, radius));
        float reach = radius + HashReach;
        int c0 = (int)MathF.Floor((x - reach) / HashCell), c1 = (int)MathF.Floor((x + reach) / HashCell);
        int r0 = (int)MathF.Floor((z - reach) / HashCell), r1 = (int)MathF.Floor((z + reach) / HashCell);
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                long key = ((long)r << 32) ^ (uint)c;
                if (!_hash.TryGetValue(key, out var list)) _hash[key] = list = new List<int>(4);
                list.Add(id);
            }
    }

    /// <summary>
    /// A building's door at (x, z) looking along (outX, outZ), <paramref name="width"/> wide: its threshold kept clear, and for a
    /// vehicle door (a garage, a barn, a loading bay) the driveway to the street, every 2 m for <paramref name="drive"/> metres.
    /// </summary>
    public void BlockDoor(float x, float z, float outX, float outZ, float width, bool vehicle, float drive = 16f)
    {
        Block(x + outX * 0.8f, z + outZ * 0.8f, width * 0.5f + 0.8f);
        if (!vehicle) return;
        for (float d = 2f; d <= drive; d += 2f) Block(x + outX * d, z + outZ * d, width * 0.5f + 0.8f);
    }

    /// <summary>
    /// Keeps a front's strip of the sidewalk free (#2371): <paramref name="depth"/> m out from a facade at (x, z) facing
    /// (outX, outZ), along <paramref name="span"/> m of it and half a metre past either end. A glazed shop front, its goods out
    /// on the pavement and a venue's terrace stay clear of what stands at the back edge.
    /// </summary>
    public void BlockFront(float x, float z, float outX, float outZ, float span, float depth)
    {
        float r = depth * 0.5f, half = span * 0.5f + 0.5f, alx = -outZ, alz = outX;
        int n = Math.Max(1, (int)MathF.Ceiling(2f * half / r));
        for (int i = 0; i <= n; i++)
        {
            float t = -half + 2f * half * i / n;
            Block(x + alx * t + outX * r, z + alz * t + outZ * r, r);
        }
    }

    /// <summary>
    /// Indexes every street's carriageway (#2440): its width and any bike or bus lane along its edges, as the street look's own
    /// check does. A slot beside one street was handed out in the next one's lanes where two run close: a split dual carriageway's
    /// inner edge, a one-way pair, a street ending at another's side.
    /// </summary>
    private void IndexCarriageways(RoadTile roads)
    {
        for (int si = 0; si < roads.Segments.Count; si++)
        {
            var s = roads.Segments[si];
            _segmentLayers.Add(s.Attributes.Layer);
            if (!IsStreet(s.Class) || s.Class == RoadClass.Square || s.PointCount < 2) continue;
            float half = s.Width * 0.5f + MathF.Max(s.Attributes.Left.EdgeLanes, s.Attributes.Right.EdgeLanes);
            var p = s.Points;
            for (int i = 0; i + 1 < s.PointCount; i++)
            {
                float ax = p[i * 3], az = p[i * 3 + 2], bx = p[i * 3 + 3], bz = p[i * 3 + 5];
                int c0 = (int)MathF.Floor((MathF.Min(ax, bx) - half - HashReach) / HashCell), c1 = (int)MathF.Floor((MathF.Max(ax, bx) + half + HashReach) / HashCell);
                int r0 = (int)MathF.Floor((MathF.Min(az, bz) - half - HashReach) / HashCell), r1 = (int)MathF.Floor((MathF.Max(az, bz) + half + HashReach) / HashCell);
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        long key = ((long)r << 32) ^ (uint)c;
                        if (!_carriageways.TryGetValue(key, out var list)) _carriageways[key] = list = new(4);
                        list.Add((ax, az, bx, bz, half, s.Attributes.Layer, si));
                    }
            }
        }
    }

    /// <summary>
    /// Whether a circle at (x, z) reaches into any street's carriageway on <paramref name="layer"/> (#2440) but that of
    /// <paramref name="except"/>'s chain: a slot's own street is kept off by its kerb line, which knows the section's real edge.
    /// </summary>
    public bool OnCarriageway(float x, float z, float radius, sbyte layer = 0, int except = -1)
    {
        long key = ((long)(int)MathF.Floor(z / HashCell) << 32) ^ (uint)(int)MathF.Floor(x / HashCell);
        if (!_carriageways.TryGetValue(key, out var list)) return false;
        int own = except >= 0 && _segmentChain.TryGetValue(except, out int c) ? c : -1;
        foreach (var (ax, az, bx, bz, half, l, seg) in list)
        {
            if (l != layer || seg == except || (own >= 0 && _segmentChain.TryGetValue(seg, out int sc) && sc == own)) continue;
            float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            float t = l2 < 1e-9f ? 0f : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0f, 1f);
            float ex = x - ax - dx * t, ez = z - az - dz * t;
            float r = half + radius;
            if (ex * ex + ez * ez < r * r) return true;
        }
        return false;
    }

    /// <summary>Whether a circle of <paramref name="radius"/> at (x, z) is free of every blocker (not of junctions or buildings).</summary>
    public bool IsClear(float x, float z, float radius)
    {
        long key = ((long)(int)MathF.Floor(z / HashCell) << 32) ^ (uint)(int)MathF.Floor(x / HashCell);
        if (!_hash.TryGetValue(key, out var list)) return true;
        foreach (int i in list)
        {
            var b = _blocks[i];
            float dx = b.X - x, dz = b.Z - z, r = b.R + radius;
            if (dx * dx + dz * dz < r * r) return false;
        }
        return true;
    }

    /// <summary>Whether (x, z) is within <paramref name="clear"/> of a junction's paved core (inside it included).</summary>
    public bool NearJunction(float x, float z, float clear)
    {
        for (int j = 0; j < _junctions.Count; j++)
        {
            var box = _junctionBoxes[j];
            if (x < box.MinX - clear || x > box.MaxX + clear || z < box.MinZ - clear || z > box.MaxZ + clear) continue;
            var t = _junctions[j];
            for (int i = 0; i + 5 < t.Length; i += 6)
                if (TriangleDistance(x, z, t[i], t[i + 1], t[i + 2], t[i + 3], t[i + 4], t[i + 5]) < clear) return true;
        }
        return false;
    }

    private void BlockTile(RoadTile roads)
    {
        IndexCarriageways(roads);
        foreach (var j in roads.Junctions)
        {
            if (j.Layer != 0) continue;
            var v = j.Vertices;
            var tri = new float[j.Indices.Length * 2];
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < j.Indices.Length; i++)
            {
                int k = j.Indices[i] * 3;
                tri[i * 2] = v[k];
                tri[i * 2 + 1] = v[k + 2];
                minX = MathF.Min(minX, v[k]); maxX = MathF.Max(maxX, v[k]);
                minZ = MathF.Min(minZ, v[k + 2]); maxZ = MathF.Max(maxZ, v[k + 2]);
            }
            _junctions.Add(tri);
            _junctionBoxes.Add((minX, minZ, maxX, maxZ));
        }
        // a crossing's kerb ramps: the pieces with lowered kerbs (#711), their whole length and 1.5 m round
        foreach (var s in roads.Segments)
            if (s.Attributes.Has(RoadAttrFlags.LoweredKerbs))
                for (int i = 0; i < s.PointCount; i++)
                    Block(s.Points[i * 3], s.Points[i * 3 + 2], s.Width * 0.5f + 2.5f);
        // zebras: yellow bars side by side (the walkers' rule, LaneGraph.Walkers): their box, 1.5 m round
        foreach (var p in roads.Paint)
        {
            if (p.Type != PaintType.YellowSolid || p.Shape != PaintShape.Triangles || p.Vertices.Length < 36 || p.Vertices.Length % 12 != 0) continue;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i + 2 < p.Vertices.Length; i += 3)
            {
                minX = MathF.Min(minX, p.Vertices[i]); maxX = MathF.Max(maxX, p.Vertices[i]);
                minZ = MathF.Min(minZ, p.Vertices[i + 2]); maxZ = MathF.Max(maxZ, p.Vertices[i + 2]);
            }
            // the bars' line as circles 2 m apart
            float dx = maxX - minX, dz = maxZ - minZ, len = MathF.Sqrt(dx * dx + dz * dz);
            int n = Math.Max(1, (int)MathF.Ceiling(len / 2f));
            for (int i = 0; i <= n; i++) Block(minX + dx * i / n, minZ + dz * i / n, 2.5f);
        }
        foreach (var sig in roads.Signals)
        {
            foreach (var pole in sig.Poles) Block(pole.X, pole.Z, 0.8f);
            foreach (var line in sig.ConflictLines)
            {
                if (line.Mover != ConflictMover.Walker || line.Points.Length < 6) continue;
                var pts = line.Points;
                int last = pts.Length / 3 - 1;
                Block(pts[0], pts[2], 3f);
                Block(pts[last * 3], pts[last * 3 + 2], 3f);
            }
        }
        // marked bays (PARK: car parks, #499; kerbside strips, S4 #2259): the middle of each kept clear, where a parked
        // car's doors open, so a pole beside a strip stands at a bay's end, between two cars
        foreach (var bay in roads.Parking) Block(bay.X, bay.Z, bay.Kind == ParkingBayKind.Bicycle ? CorralClear : BayClear);
        foreach (var p in roads.PointProps)
        {
            float r = p.Type switch
            {
                PointPropType.StopFurniture => p.Variant <= (byte)StopPiece.ShelterWood && p.Variant >= (byte)StopPiece.ShelterGlass ? 4f : 1.5f,
                PointPropType.BusStop or PointPropType.TramStop => 2.5f,   // the totem and its boarding door's room
                PointPropType.Pxo => 4f,
                PointPropType.None => 0f,
                _ => 0.8f,
            };
            if (r > 0) Block(p.X, p.Z, r);
        }
    }

    // ---- lines --------------------------------------------------------------------------------------

    private void BuildLines(RoadTile roads)
    {
        var segs = roads.Segments;
        var transitions = SegmentSections.TransitionsOf(roads);
        bool Usable(RoadSegment s) => Chained(s.Class) && s.PointCount >= 2 && s.Attributes.Layer == 0
            && (s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge | RoadFlags.Stairs)) == 0;
        // endpoints keyed to the centimetre: a street carries on where exactly two usable pieces meet
        static long Key(float x, float z) => ((long)MathF.Round(z * 100) << 32) ^ (uint)(int)MathF.Round(x * 100);
        var ends = new Dictionary<long, List<(int Seg, bool AtStart)>>();
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            if (!Usable(s)) continue;
            foreach (bool start in (ReadOnlySpan<bool>)[true, false])
            {
                int p = start ? 0 : s.PointCount - 1;
                long key = Key(s.Points[p * 3], s.Points[p * 3 + 2]);
                if (!ends.TryGetValue(key, out var l)) ends[key] = l = new List<(int, bool)>(2);
                l.Add((i, start));
            }
        }
        var seen = new bool[segs.Count];
        // a chain starts where a piece does not carry on (a junction, an end); loops last
        IEnumerable<int> Order()
        {
            for (int i = 0; i < segs.Count; i++)
            {
                if (!Usable(segs[i])) continue;
                var s = segs[i];
                if (ends[Key(s.Points[0], s.Points[2])].Count != 2 || ends[Key(s.Points[^3], s.Points[^1])].Count != 2) yield return i;
            }
            for (int i = 0; i < segs.Count; i++) if (Usable(segs[i])) yield return i;
        }
        foreach (int first in Order())
        {
            if (seen[first]) continue;
            var s0 = segs[first];
            // walk from the end that does not carry on (or either, in a loop)
            bool fromStart = ends[Key(s0.Points[0], s0.Points[2])].Count != 2;
            var chain = new List<(int Seg, bool Reversed)>();
            int cur = first;
            bool reversed = !fromStart;
            while (true)
            {
                seen[cur] = true;
                chain.Add((cur, reversed));
                var s = segs[cur];
                int endP = reversed ? 0 : s.PointCount - 1;
                var at = ends[Key(s.Points[endP * 3], s.Points[endP * 3 + 2])];
                if (at.Count != 2) break;
                var next = at[0].Seg == cur && at[0].AtStart == reversed ? at[1] : at[0];
                if (seen[next.Seg] || next.Seg == cur) break;
                // a street does not carry on into another class (a lane meeting a road at a bend is a junction to us)
                if (IsStreet(segs[next.Seg].Class) != IsStreet(s.Class)) break;
                cur = next.Seg;
                reversed = !next.AtStart;
            }
            AddChain(roads, chain, transitions);
        }
    }

    private void AddChain(RoadTile roads, List<(int Seg, bool Reversed)> chain, RoadTransition?[] transitions)
    {
        var segs = roads.Segments;
        var centre = new List<float>();
        var left = new List<KerbPoint>();
        var right = new List<KerbPoint>();
        foreach (var (si, rev) in chain)
        {
            var s = segs[si];
            var sec = SegmentSections.Of(s, transitions[si]);
            int n = s.PointCount;
            for (int k = 0; k < n; k++)
            {
                int i = rev ? n - 1 - k : k;
                if (centre.Count > 0 && k == 0) continue;   // the joint is the previous piece's last point
                float x = s.Points[i * 3], y = s.Points[i * 3 + 1], z = s.Points[i * 3 + 2];
                // the bisector of the neighbouring directions, in the chain's direction, horizontal
                int ip = Math.Max(0, i - 1), inx = Math.Min(n - 1, i + 1);
                float fx = s.Points[inx * 3] - s.Points[ip * 3], fz = s.Points[inx * 3 + 2] - s.Points[ip * 3 + 2];
                float fl = MathF.Sqrt(fx * fx + fz * fz);
                if (fl < 1e-4f) { fx = 1; fz = 0; fl = 1; }
                fx /= fl; fz /= fl;
                if (rev) { fx = -fx; fz = -fz; }
                // right of the direction of travel, with z south: (-fz, fx)
                float ax = -fz, az = fx;
                centre.Add(x); centre.Add(y); centre.Add(z);
                // the segment's right side is the chain's right unless reversed
                var (rk, rp) = rev ? (-sec.SideLeft[i], sec.LeftProfile[i]) : (sec.SideRight[i], sec.RightProfile[i]);
                var (lk, lp) = rev ? (sec.SideRight[i], sec.RightProfile[i]) : (-sec.SideLeft[i], sec.LeftProfile[i]);
                right.Add(Point(x, y, z, ax, az, rk, rp, si, !rev));
                left.Add(Point(x, y, z, -ax, -az, lk, lp, si, rev));
            }
        }
        var first = segs[chain[0].Seg];
        int id = _chains.Count;
        foreach (var c in chain) _segmentChain[c.Seg] = id;
        _chains.Add(new Chain { Points = centre.ToArray(), Width = first.Width, Class = first.Class });
        if (!IsStreet(first.Class)) return;   // a footway has no kerb of its own
        _lines.Add(Line(right, first.Class, true, id));
        _lines.Add(Line(left, first.Class, false, id));
    }

    private static KerbPoint Point(float x, float y, float z, float ax, float az, float kerb, RoadStreetSection.Profile? profile, int seg, bool rightOfSegment)
    {
        float from = 0, to = 0, h = 0;
        if (profile != null)
            for (int i = 0; i < profile.Surface.Length; i++)
                if (profile.Surface[i] is StreetSurface.Sidewalk or StreetSurface.Paving)
                {
                    if (to == 0) from = profile.D[i];
                    to = profile.D[i + 1];
                    h = profile.H[i + 1];
                }
        return new KerbPoint(x, y, z, ax, az, kerb, from, to, h, seg, rightOfSegment);
    }

    private static KerbLine Line(List<KerbPoint> pts, RoadClass cls, bool right, int chain)
    {
        var at = new float[pts.Count];
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            float ax = a.CX + a.AX * a.Kerb, az = a.CZ + a.AZ * a.Kerb, bx = b.CX + b.AX * b.Kerb, bz = b.CZ + b.AZ * b.Kerb;
            at[i] = at[i - 1] + MathF.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        }
        return new KerbLine { Points = pts.ToArray(), Stations = at, Class = cls, Right = right, Chain = chain };
    }

    // ---- where a point stands -------------------------------------------------------------------------

    /// <summary>
    /// A point against its nearest kerb line (#2289): the line, the station along it, the kerb point there and its across
    /// direction (towards the buildings), and <see cref="Across"/>, how far the point stands out from the kerb (negative: on the
    /// carriageway side of it).
    /// </summary>
    public readonly record struct KerbPlace(int Line, float Station, float Across, KerbPoint Point, float KerbX, float KerbZ, float AX, float AZ)
    {
        /// <summary>The line has a sidewalk here.</summary>
        public bool HasSidewalk => Point.WalkTo - Point.WalkFrom > 0.3f;

        /// <summary>The point stands on the sidewalk's band.</summary>
        public bool OnSidewalk => HasSidewalk && Across >= Point.WalkFrom && Across <= Point.WalkTo;

        /// <summary>The sidewalk's top here (the street's height off it).</summary>
        public float SidewalkY => Point.CY + (HasSidewalk ? Point.WalkHeight : 0f);

        /// <summary>The point at <paramref name="across"/> out from the kerb here.</summary>
        public (float X, float Z) At(float across) => (KerbX + AX * across, KerbZ + AZ * across);
    }

    private Dictionary<long, List<(int Line, int I)>>? _segments;

    /// <summary>The nearest kerb line's place within <paramref name="reach"/> of (x, z) in plan; null when none is that close.</summary>
    public KerbPlace? Nearest(float x, float z, float reach)
    {
        _segments ??= KerbSegments();
        int c0 = (int)MathF.Floor((x - reach) / SegmentCell), c1 = (int)MathF.Floor((x + reach) / SegmentCell);
        int r0 = (int)MathF.Floor((z - reach) / SegmentCell), r1 = (int)MathF.Floor((z + reach) / SegmentCell);
        float best = reach;
        int bestLine = -1;
        float bestStation = 0;
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                if (!_segments.TryGetValue(((long)r << 32) ^ (uint)c, out var list)) continue;
                foreach (var (li, i) in list)
                {
                    var line = _lines[li];
                    var (ax, az) = KerbOf(line.Points[i]);
                    var (bx, bz) = KerbOf(line.Points[i + 1]);
                    float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                    float t = l2 > 0 ? Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1) : 0;
                    float ex = ax + dx * t - x, ez = az + dz * t - z, d = MathF.Sqrt(ex * ex + ez * ez);
                    if (d >= best) continue;
                    best = d;
                    bestLine = li;
                    bestStation = line.Stations[i] + (line.Stations[i + 1] - line.Stations[i]) * t;
                }
            }
        if (bestLine < 0) return null;
        var (kx, kz) = Sample(_lines[bestLine], bestStation, 0, out var p, out float nax, out float naz);
        float across = (x - kx) * nax + (z - kz) * naz;
        return new KerbPlace(bestLine, bestStation, across, p, kx, kz, nax, naz);

        static (float X, float Z) KerbOf(in KerbPoint p) => (p.CX + p.AX * p.Kerb, p.CZ + p.AZ * p.Kerb);
    }

    private const float SegmentCell = 16f;

    private Dictionary<long, List<(int, int)>> KerbSegments()
    {
        var hash = new Dictionary<long, List<(int, int)>>();
        for (int li = 0; li < _lines.Count; li++)
        {
            var pts = _lines[li].Points;
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                float ax = pts[i].CX + pts[i].AX * pts[i].Kerb, az = pts[i].CZ + pts[i].AZ * pts[i].Kerb;
                float bx = pts[i + 1].CX + pts[i + 1].AX * pts[i + 1].Kerb, bz = pts[i + 1].CZ + pts[i + 1].AZ * pts[i + 1].Kerb;
                int c0 = (int)MathF.Floor(MathF.Min(ax, bx) / SegmentCell), c1 = (int)MathF.Floor(MathF.Max(ax, bx) / SegmentCell);
                int r0 = (int)MathF.Floor(MathF.Min(az, bz) / SegmentCell), r1 = (int)MathF.Floor(MathF.Max(az, bz) / SegmentCell);
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        long key = ((long)r << 32) ^ (uint)c;
                        if (!hash.TryGetValue(key, out var list)) hash[key] = list = new List<(int, int)>(4);
                        list.Add((li, i));
                    }
            }
        }
        return hash;
    }

    // ---- requests -------------------------------------------------------------------------------------

    /// <summary>
    /// Hands out slots for a request along every kerb line, in the lines' order: each line from its start on the request's
    /// rhythm (the class's spacing where the last slot stood), each slot slid along the kerb up to <see cref="SlotRequest.Slide"/>
    /// to find room clear of the junctions, the buildings, the blockers and every slot handed out before (this request's
    /// included). The slots returned block every later request.
    /// </summary>
    public List<KerbSlot> Take(SlotRequest req)
    {
        var got = new List<KerbSlot>();
        var roads = req.Roads ?? IsStreet;
        // One side: per chain, the side with more sidewalk, else the right
        var oneSide = req.Sides == SlotSides.One ? PickSides() : null;
        foreach (var line in _lines)
        {
            if (!roads(line.Class) || req.Lines?.Invoke(line) == false) continue;
            if (oneSide != null && oneSide[line.Chain] != line.Right) continue;
            float phase = req.Sides == SlotSides.Staggered && !line.Right ? 0.5f : 0f;
            // the first slot half a spacing in (a staggered left side one more half): the class at the line's start, else 20 m
            float spacing = SpacingAt(req, line, 0);
            if (spacing <= 0) spacing = 20f;
            float pos = spacing * (0.5f + phase);
            int guard = 0;
            while (pos < line.Length && guard++ < 10000)
            {
                float here = SpacingAt(req, line, pos);
                if (here <= 0)
                {
                    pos += 5f;
                    continue;
                }
                float slide = float.IsNaN(req.Slide) ? here / 3f : req.Slide;
                if (TryAt(req, line, pos, slide, out var slot, out float placedAt))
                {
                    got.Add(slot);
                    _taken.Add(slot);
                    Block(slot.X, slot.Z, req.Radius);
                    pos = placedAt + here;
                }
                else pos += MathF.Max(1f, slide);
            }
        }
        return got;
    }

    /// <summary>Per chain, whether a one-sided request takes its right side: the side with the wider sidewalk, else the right.</summary>
    private bool[] PickSides()
    {
        var pick = new bool[_chains.Count];
        var walk = new float[_chains.Count * 2];
        foreach (var l in _lines)
        {
            float w = 0;
            foreach (var p in l.Points) w += p.WalkTo - p.WalkFrom;
            walk[l.Chain * 2 + (l.Right ? 1 : 0)] = w / l.Points.Length;
        }
        for (int c = 0; c < pick.Length; c++) pick[c] = walk[c * 2 + 1] + 0.1f >= walk[c * 2];
        return pick;
    }

    private float SpacingAt(SlotRequest req, KerbLine line, float station)
    {
        if (req.SpacingFor == null) return req.Spacing;
        var (x, z) = Sample(line, station, 0, out _, out _, out _);
        return req.SpacingFor(_map?.At(x, z) ?? SettlementClass.OpenCountry);
    }

    private bool TryAt(SlotRequest req, KerbLine line, float pos, float slide, out KerbSlot slot, out float placedAt)
    {
        slot = default;
        placedAt = pos;
        for (int step = 0; step * 0.5f <= slide; step++)
        {
            // 0, +0.5, -0.5, +1, -1 ...
            float d = (step + 1) / 2 * 0.5f * (step % 2 == 1 ? 1 : -1);
            float at = pos + d;
            if (at < 0 || at > line.Length) continue;
            if (Candidate(req, line, at, out slot)) { placedAt = at; return true; }
        }
        return false;
    }

    /// <summary>
    /// The kerb at <paramref name="at"/> ± <paramref name="reach"/> on the line, both within its length, its chord before the
    /// slot and its chord after turned less than 20 degrees from each other (the across direction is blended over a whole piece,
    /// so a bend shows in the kerb's points, not in it), the slot's across (<paramref name="ax"/>, <paramref name="az"/>) square
    /// to that kerb within 20 degrees (it is blended too: near a bend it leans), and a sidewalk reaching <paramref name="walk"/> at both ends (0: any).
    /// </summary>
    private static bool StraightAt(KerbLine line, float at, float reach, float ax, float az, float walk)
    {
        if (at - reach < 0 || at + reach > line.Length) return false;
        var (bx, bz) = Sample(line, at - reach, 0, out var pb, out _, out _);
        var (mx, mz) = Sample(line, at, 0, out _, out _, out _);
        var (nx, nz) = Sample(line, at + reach, 0, out var pn, out _, out _);
        float ux = mx - bx, uz = mz - bz, vx = nx - mx, vz = nz - mz;
        float lu = MathF.Sqrt(ux * ux + uz * uz), lv = MathF.Sqrt(vx * vx + vz * vz);
        if (lu < 1e-3f || lv < 1e-3f || (ux * vx + uz * vz) / (lu * lv) < 0.94f) return false;
        // and the slot's across square to the kerb (within 20 degrees): what stands there faces the street
        float wx = ux / lu + vx / lv, wz = uz / lu + vz / lv, lw = MathF.Sqrt(wx * wx + wz * wz);
        if (MathF.Abs(wx * ax + wz * az) / lw > 0.34f) return false;
        return walk <= 0 || (pb.WalkTo >= walk && pn.WalkTo >= walk);
    }

    private bool Candidate(SlotRequest req, KerbLine line, float at, out KerbSlot slot)
    {
        slot = default;
        var (kx, kz) = Sample(line, at, 0, out var p, out float ax, out float az);
        bool walk = p.WalkTo - p.WalkFrom > 0.3f;
        if (req.NeedsSidewalk && !walk) return false;
        if (!walk && !req.RoadEdges) return false;
        float off;
        bool back = !float.IsNaN(req.FromBack);
        if (req.FromKerb < 0) off = req.FromKerb;
        else if (walk && back)
        {
            // against the far edge, the walkway kept between it and the kerb (#2371); no room: none here, never back at the kerb
            off = p.WalkTo - req.FromBack;
            float reach = float.IsNaN(req.Reach) ? 2f * req.FromBack : req.Reach;
            if (p.WalkTo - reach - p.WalkFrom < req.Walkway) return false;
        }
        else if (back)
        {
            // a road edge: the verge's outer side, past a band if there is one, never nearer the carriageway than FromKerb
            off = MathF.Max(p.WalkTo, 0f) + MathF.Max(req.VergeBack - req.FromBack, req.FromKerb);
        }
        else if (walk)
        {
            off = p.WalkFrom + req.FromKerb;
            // the walkway left beside it, on the building side: closer to the kerb (its radius and 10 cm) before giving up
            if (p.WalkTo - (off + req.Radius) < req.Walkway) off = p.WalkFrom + MathF.Min(req.FromKerb, req.Radius + 0.1f);
            if (p.WalkTo - (off + req.Radius) < req.Walkway) return false;
        }
        else off = p.WalkTo > 0 ? p.WalkTo + req.FromKerb : req.FromKerb;   // past a verge or path, else the carriageway's edge
        float x = kx + ax * off, z = kz + az * off;
        if (NearJunction(x, z, req.JunctionClear)) return false;
        if (!IsClear(x, z, req.Radius + req.Clear)) return false;
        // beside the road, never in any street's lanes (#2440); a parked car's middle is on its own carriageway by design
        if (req.FromKerb >= 0 && OnCarriageway(x, z, req.Radius, p.Segment >= 0 && p.Segment < _segmentLayers.Count ? _segmentLayers[p.Segment] : (sbyte)0, p.Segment)) return false;
        // and never on the road as it is drawn, where a transition or a shifted kerb takes the lanes past the plain width (#3335)
        if (req.FromKerb >= 0 && OnDrawnRoad(x, z)) return false;
        if (_solid != null && _solid(x, z, req.Radius + 0.2f)) return false;
        if (req.Straight > 0 && !StraightAt(line, at, req.Straight, ax, az, walk ? (back ? p.WalkTo - 0.05f : off + req.Radius) : 0f)) return false;
        // the direction along the kerb
        var (nx, nz) = Sample(line, MathF.Min(line.Length, at + 2f), 0, out var pn, out _, out _);
        var (bx, bz) = Sample(line, MathF.Max(0, at - 2f), 0, out var pb, out _, out _);
        float dx = nx - bx, dz = nz - bz, dl = MathF.Sqrt(dx * dx + dz * dz);
        float grade = dl > 0.5f ? (pn.CY - pb.CY) / dl : 0f;
        if (dl < 1e-4f) { dx = -az; dz = ax; dl = 1; }
        float y = p.CY + (req.FromKerb >= 0 ? (walk ? p.WalkHeight : 0f) : 0f);
        var cls = _map?.At(x, z) ?? SettlementClass.OpenCountry;
        if (req.SpacingFor != null && req.SpacingFor(cls) <= 0) return false;
        slot = new KerbSlot(req.Kind, x, y, z, dx / dl, dz / dl, ax, az, cls, p.Segment, p.RightOfSegment, walk ? p.WalkTo - p.WalkFrom : 0f, kx, kz, grade);
        if (req.Where != null && !req.Where(line, slot)) { slot = default; return false; }
        return true;
    }

    // the street chains' centreline pieces by 16 m cell, for BesideWider (built on first use)
    private Dictionary<long, List<(int Chain, int Point)>>? _chainCells;
    private const float ChainCell = 16f;

    /// <summary>
    /// Whether (x, z), on chain <paramref name="chain"/> heading (alongX, alongZ), lies beside a wider street running the same
    /// way (#2286: a quay's lane, a boulevard's service lane): another street chain at least <paramref name="minWidth"/> wide
    /// whose carriageway edge is within <paramref name="reach"/> of the point, and whose way there is within about 25 degrees
    /// of this one (a lane leaving it at a junction does not count).
    /// </summary>
    public bool BesideWider(int chain, float x, float z, float alongX, float alongZ, float minWidth, float reach)
    {
        _chainCells ??= ChainCells();
        float r = reach + 10f;   // the widest carriageway's half
        int x0 = (int)MathF.Floor((x - r) / ChainCell), x1 = (int)MathF.Floor((x + r) / ChainCell);
        int z0 = (int)MathF.Floor((z - r) / ChainCell), z1 = (int)MathF.Floor((z + r) / ChainCell);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                if (!_chainCells.TryGetValue(((long)cz << 32) ^ (uint)cx, out var list)) continue;
                foreach (var (c, i) in list)
                {
                    var ch = _chains[c];
                    if (c == chain || ch.Width < minWidth) continue;
                    var pts = ch.Points;
                    float ax = pts[i * 3], az = pts[i * 3 + 2], bx = pts[i * 3 + 3], bz = pts[i * 3 + 5];
                    if (SegDist(x, z, ax, az, bx, bz) - ch.Width * 0.5f > reach) continue;
                    float dx = bx - ax, dz = bz - az, dl = MathF.Sqrt(dx * dx + dz * dz);
                    if (dl < 1e-3f) continue;
                    if (MathF.Abs((dx * alongX + dz * alongZ) / dl) >= 0.9f) return true;
                }
            }
        return false;
    }

    private Dictionary<long, List<(int Chain, int Point)>> ChainCells()
    {
        var cells = new Dictionary<long, List<(int, int)>>();
        for (int c = 0; c < _chains.Count; c++)
        {
            var ch = _chains[c];
            if (!IsStreet(ch.Class)) continue;
            var pts = ch.Points;
            for (int i = 0; i + 1 < ch.PointCount; i++)
            {
                float ax = pts[i * 3], az = pts[i * 3 + 2], bx = pts[i * 3 + 3], bz = pts[i * 3 + 5];
                int x0 = (int)MathF.Floor(MathF.Min(ax, bx) / ChainCell), x1 = (int)MathF.Floor(MathF.Max(ax, bx) / ChainCell);
                int z0 = (int)MathF.Floor(MathF.Min(az, bz) / ChainCell), z1 = (int)MathF.Floor(MathF.Max(az, bz) / ChainCell);
                for (int cz = z0; cz <= z1; cz++)
                    for (int cx = x0; cx <= x1; cx++)
                    {
                        long key = ((long)cz << 32) ^ (uint)cx;
                        if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<(int, int)>();
                        list.Add((c, i));
                    }
            }
        }
        return cells;
    }

    /// <summary>
    /// The kerb point at <paramref name="station"/> along a line (plus <paramref name="offset"/> out from it), the vertex data
    /// interpolated there (<paramref name="p"/>) and the across direction.
    /// </summary>
    private static (float X, float Z) Sample(KerbLine line, float station, float offset, out KerbPoint p, out float ax, out float az)
    {
        var st = line.Stations;
        int i = Array.BinarySearch(st, station);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, st.Length - 2);
        float seg = st[i + 1] - st[i];
        float t = seg > 1e-5f ? Math.Clamp((station - st[i]) / seg, 0, 1) : 0;
        var a = line.Points[i];
        var b = line.Points[i + 1];
        float L(float u, float v) => u + (v - u) * t;
        ax = L(a.AX, b.AX); az = L(a.AZ, b.AZ);
        float al = MathF.Sqrt(ax * ax + az * az);
        if (al > 1e-5f) { ax /= al; az /= al; }
        p = new KerbPoint(L(a.CX, b.CX), L(a.CY, b.CY), L(a.CZ, b.CZ), ax, az, L(a.Kerb, b.Kerb),
            MathF.Min(a.WalkFrom, b.WalkFrom), MathF.Min(a.WalkTo, b.WalkTo), MathF.Min(a.WalkHeight, b.WalkHeight),
            t < 0.5f ? a.Segment : b.Segment, t < 0.5f ? a.RightOfSegment : b.RightOfSegment);
        float k = p.Kerb + offset;
        return (p.CX + ax * k, p.CZ + az * k);
    }

    private static float TriangleDistance(float px, float pz, float ax, float az, float bx, float bz, float cx, float cz)
    {
        float d0 = (bx - ax) * (pz - az) - (bz - az) * (px - ax);
        float d1 = (cx - bx) * (pz - bz) - (cz - bz) * (px - bx);
        float d2 = (ax - cx) * (pz - cz) - (az - cz) * (px - cx);
        bool neg = d0 < 0 || d1 < 0 || d2 < 0, pos = d0 > 0 || d1 > 0 || d2 > 0;
        if (!(neg && pos)) return 0;
        return MathF.Min(SegDist(px, pz, ax, az, bx, bz), MathF.Min(SegDist(px, pz, bx, bz, cx, cz), SegDist(px, pz, cx, cz, ax, az)));
    }

    private static float SegDist(float px, float pz, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
        float t = l2 > 0 ? Math.Clamp(((px - ax) * dx + (pz - az) * dz) / l2, 0, 1) : 0;
        float ex = ax + dx * t - px, ez = az + dz * t - pz;
        return MathF.Sqrt(ex * ex + ez * ez);
    }
}

/// <summary>
/// The street lights' kerb request (#2252), here beside the allocator so the tests run the very request the game plans with:
/// the spacing by settlement class, both sides staggered from <see cref="StaggerFrom"/>, else one side.
/// </summary>
public static class StreetLamps
{
    /// <summary>A carriageway this wide or wider gets lights on both sides, staggered.</summary>
    public const float StaggerFrom = 9f;

    /// <summary>The spacing of kerb lights by settlement class (0: none). Sources in <c>world/street-lights</c>.</summary>
    public static float SpacingFor(SettlementClass c) => c switch
    {
        SettlementClass.OldTown => 22f,
        SettlementClass.CityCentre => 28f,
        SettlementClass.CityResidential => 30f,
        SettlementClass.Suburb => 30f,
        SettlementClass.Village => 38f,
        SettlementClass.MountainVillage => 35f,
        _ => 0f,
    };

    /// <summary>
    /// The map the lamps are spaced by: the tile's classes with the unlit holes of a lit area filled
    /// (<see cref="SettlementMap.Filled"/>), so a street through a city's lawns or a gap between houses keeps its rhythm.
    /// </summary>
    public static SettlementMap Map(SettlementMap map) => map.Filled(c => SpacingFor(c) > 0);

    /// <summary>A lane this narrow (m) is lit by a wider street beside it rather than by lamps of its own (#2286).</summary>
    public const float LaneBelow = 6f;

    /// <summary>
    /// How far from a wider lit street's carriageway edge (m) a lane's lamp would stand in that street's light (#2286). A
    /// boulevard's service lane or a quay's lane a few metres off gets none; a promenade farther out keeps its own row.
    /// </summary>
    public const float LitBesideReach = 10f;

    /// <summary>
    /// The request for one pass: <paramref name="wide"/> the chains at least <see cref="StaggerFrom"/> wide (staggered), else
    /// the narrower ones (one side). The walkway is the allocator's default, so a pole stands on a 2 m sidewalk (a stricter
    /// 1.2 m left every such sidewalk unlit: Geneva's residential streets and Jussy's village road, #2252). A lane narrower
    /// than <see cref="LaneBelow"/> running beside a street lit on both sides gets no lamps within
    /// <see cref="LitBesideReach"/> of it: a second row a few metres from the first threw its pools onto the grass (#2286).
    /// </summary>
    public static SlotRequest Request(bool wide, KerbSlots slots)
    {
        var widths = new float[slots.Chains.Count];
        for (int i = 0; i < widths.Length; i++) widths[i] = slots.Chains[i].Width;
        return new SlotRequest(SlotKind.Lamp, 30f)
        {
            SpacingFor = SpacingFor,
            Radius = 0.4f,
            FromKerb = 0.6f,
            JunctionClear = 3f,
            Sides = wide ? SlotSides.Staggered : SlotSides.One,
            Lines = line => (widths[line.Chain] >= StaggerFrom) == wide,
            Where = wide ? null : (line, s) => widths[line.Chain] >= LaneBelow
                || !slots.BesideWider(line.Chain, s.X, s.Z, s.AlongX, s.AlongZ, StaggerFrom, LitBesideReach),
        };
    }
}
