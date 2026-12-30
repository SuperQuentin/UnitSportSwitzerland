using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain;

/// <summary>What stands on a sidewalk (#2297, S6 of the street life epic #2250).</summary>
public enum ClutterKind : byte
{
    /// <summary>A park bench, steel frame and wooden slats, facing the street.</summary>
    Bench = 0,
    /// <summary>A round city litter bin on its post (variant 0 green, 1 grey).</summary>
    CityBin = 1,
    /// <summary>The green Robidog dog-waste box with its bag dispenser, on a post.</summary>
    Robidog = 2,
    /// <summary>A row of steel hoops ("Velobügel") with up to three bikes parked across the kerb.</summary>
    BikeRack = 3,
    /// <summary>A bollard either side of a zebra's kerb ramp (variant 0 steel with a white band, 1 concrete).</summary>
    Bollard = 4,
    /// <summary>A concrete planter with a shrub (variant 0 trough, 1 round).</summary>
    Planter = 5,
    /// <summary>A round poster column (Litfasssäule), its posters in bands.</summary>
    PosterColumn = 6,
    /// <summary>A flat advertising pillar (a stele with a poster each side).</summary>
    AdPillar = 7,
    /// <summary>A utility cabinet (power, telephone, traffic lights): grey; in Ontario half of them the power company's green.</summary>
    Cabinet = 8,
    /// <summary>A letterbox: Swiss Post's yellow one on a post, in Ontario Canada Post's red one standing on the ground.</summary>
    PostBox = 9,
}

/// <summary>
/// One piece of clutter: where its foot stands (tile-local, on the sidewalk's top), the way it faces (horizontal, unit: towards
/// the street), its variant (colour, parked bikes) and whose streets it is drawn for (the leaf's rules profile, #3336).
/// </summary>
public readonly record struct ClutterItem(ClutterKind Kind, Vector3 Foot, Vector3 Front, int Variant, StreetLook Look = StreetLook.Swiss);

/// <summary>
/// Sidewalk clutter (#2297): where it goes, from S1's kerb slots by settlement class (<see cref="Place"/>), and how each piece
/// looks and collides (<see cref="Emit"/>). Godot types but no scene: the tile worker plans and bakes it once per tile, the
/// server collides with the same pieces, and the unit tests run the very rules the game plans with.
///
/// <para>
/// Density follows the class: a city centre gets most, a residential quarter less, a suburb and a village a few, a mountain
/// village only a bench and a bin, a hamlet and open country nothing. The narrow lanes of an old town get nothing (there is no
/// room between the facades); its squares get benches, bins and planters. Bollards stand either side of a zebra's kerb ramp in
/// town. Stop shelters, their benches and bins come with the stops (RoadGen, <c>StopFurniture</c>), café tables with the venues
/// (<c>VenueTerraces</c>), fountains with the village dressing (#2267): none of them is placed again here.
/// </para>
/// </summary>
public static class StreetClutter
{
    /// <summary>An old-town chain at least this wide (carriageway, m) is a street, not a lane: it gets the city centre's clutter.</summary>
    public const float OldTownStreetFrom = 7f;

    /// <summary>
    /// The spacing of each kind along a kerb line by class (m; 0: none there). Per side of the street: a kind every this far
    /// along each sidewalk, slid to room as the allocator does. Swiss streets as seen, not a norm: a bin at about every second
    /// shop in a centre, a bench every block or two, a rack at a few corners.
    /// </summary>
    public static float Spacing(ClutterKind k, SettlementClass c) => (k, c) switch
    {
        (ClutterKind.Bench, SettlementClass.CityCentre) => 60f,
        (ClutterKind.Bench, SettlementClass.CityResidential) => 110f,
        (ClutterKind.Bench, SettlementClass.Suburb) => 180f,
        (ClutterKind.Bench, SettlementClass.Village) => 140f,
        (ClutterKind.Bench, SettlementClass.MountainVillage) => 220f,
        (ClutterKind.CityBin, SettlementClass.CityCentre) => 40f,
        (ClutterKind.CityBin, SettlementClass.CityResidential) => 80f,
        (ClutterKind.CityBin, SettlementClass.Suburb) => 140f,
        (ClutterKind.CityBin, SettlementClass.Village) => 120f,
        (ClutterKind.CityBin, SettlementClass.MountainVillage) => 200f,
        (ClutterKind.Robidog, SettlementClass.CityResidential) => 180f,
        (ClutterKind.Robidog, SettlementClass.Suburb) => 150f,
        (ClutterKind.Robidog, SettlementClass.Village) => 220f,
        (ClutterKind.BikeRack, SettlementClass.CityCentre) => 85f,
        (ClutterKind.BikeRack, SettlementClass.CityResidential) => 150f,
        (ClutterKind.Planter, SettlementClass.CityCentre) => 120f,
        (ClutterKind.PosterColumn, SettlementClass.CityCentre) => 260f,
        (ClutterKind.PosterColumn, SettlementClass.CityResidential) => 380f,
        (ClutterKind.AdPillar, SettlementClass.CityCentre) => 200f,
        (ClutterKind.AdPillar, SettlementClass.CityResidential) => 320f,
        (ClutterKind.AdPillar, SettlementClass.Suburb) => 450f,
        (ClutterKind.Cabinet, SettlementClass.CityCentre) => 170f,
        (ClutterKind.Cabinet, SettlementClass.CityResidential) => 140f,
        (ClutterKind.Cabinet, SettlementClass.Suburb) => 160f,
        (ClutterKind.Cabinet, SettlementClass.Village) => 200f,
        (ClutterKind.PostBox, SettlementClass.CityCentre) => 280f,
        (ClutterKind.PostBox, SettlementClass.CityResidential) => 360f,
        (ClutterKind.PostBox, SettlementClass.Suburb) => 450f,
        (ClutterKind.PostBox, SettlementClass.Village) => 400f,
        _ => 0f,
    };

    /// <summary>The spacing on a square (RoadClass.Square) in town, old town included; 0: none.</summary>
    public static float SquareSpacing(ClutterKind k, SettlementClass c) =>
        c is SettlementClass.OldTown or SettlementClass.CityCentre or SettlementClass.CityResidential
            ? k switch { ClutterKind.Bench => 14f, ClutterKind.CityBin => 28f, ClutterKind.Planter => 18f, _ => 0f }
            : 0f;

    /// <summary>The order kinds take their slots, the bulkiest and rarest first (each slot taken blocks the next).</summary>
    public static readonly ClutterKind[] Order =
    [
        ClutterKind.PosterColumn, ClutterKind.AdPillar, ClutterKind.BikeRack, ClutterKind.Bench, ClutterKind.Planter,
        ClutterKind.Cabinet, ClutterKind.PostBox, ClutterKind.CityBin, ClutterKind.Robidog,
    ];

    /// <summary>
    /// Whether a kind is placed on these streets at all: Ontario has no dog-waste box of Robidog's, no poster column, no
    /// advertising pillar, and no bollards at its crosswalks (those mapped in OSM come with the road's own props), #3336.
    /// </summary>
    public static bool StandsIn(ClutterKind k, StreetLook look) => look == StreetLook.Swiss
        || k is not (ClutterKind.Robidog or ClutterKind.PosterColumn or ClutterKind.AdPillar or ClutterKind.Bollard);

    /// <summary>The circle a piece keeps to itself (m): its half length along the kerb and a little.</summary>
    public static float Radius(ClutterKind k) => k switch
    {
        ClutterKind.Bench => 1.0f,
        ClutterKind.BikeRack => 1.3f,
        ClutterKind.Planter => 0.75f,
        ClutterKind.PosterColumn => 0.8f,
        ClutterKind.AdPillar => 0.75f,
        ClutterKind.Cabinet => 0.55f,
        ClutterKind.Bollard => 0.2f,
        _ => 0.35f,
    };

    /// <summary>The kinds a walker or a car stops at (collision faces); the small ones on a post are passed through.</summary>
    public static bool Solid(ClutterKind k) => k is not (ClutterKind.Robidog or ClutterKind.PostBox);

    /// <summary><see cref="Solid(ClutterKind)"/>, and Canada Post's box, which stands on the ground.</summary>
    public static bool Solid(in ClutterItem it) => Solid(it.Kind) || RedBox(it.Kind, it.Look);

    /// <summary>Whether a post box is Canada Post's: broader than the Swiss one, with a foot of its own.</summary>
    private static bool RedBox(ClutterKind k, StreetLook look) => k == ClutterKind.PostBox && look == StreetLook.Ontario;

    /// <summary>Only on a sidewalk (a city's kinds); the others also on a village road's verge.</summary>
    private static bool NeedsSidewalk(ClutterKind k) => k is ClutterKind.BikeRack or ClutterKind.Planter or ClutterKind.PosterColumn or ClutterKind.AdPillar;

    /// <summary>How far in from the kerb the piece's middle stands (m): a bench and a rack need their depth before the walkway.</summary>
    private static float FromKerb(ClutterKind k) => k switch
    {
        ClutterKind.Bench => 0.6f,
        ClutterKind.BikeRack => 0.9f,
        ClutterKind.PosterColumn => 0.9f,
        ClutterKind.Planter => 0.6f,
        _ => 0.45f,
    };

    /// <summary>
    /// How far in from the sidewalk's far edge the piece's middle stands (m, #2371): its half-depth and a hand's width, so a
    /// bench's back, a bin, a cabinet or a post box stands against the wall or the fence, a column
    /// its own radius off it; a bike rack stays at the kerb (<see cref="AtKerb"/>). The square's pieces keep <see cref="FromKerb"/>: a square has no back edge of its own.
    /// </summary>
    public static float FromBack(ClutterKind k) => k switch
    {
        ClutterKind.Bench => 0.4f,
        ClutterKind.PosterColumn => 0.75f,
        ClutterKind.AdPillar => 0.7f,
        ClutterKind.Planter => 0.55f,
        ClutterKind.PostBox => 0.25f,
        ClutterKind.Cabinet => 0.3f,
        _ => 0.35f,
    };

    /// <summary>
    /// The kinds that stay in the kerb's furniture strip (#2371), with the lamps and the trees: a bike rack, its bikes square
    /// to the kerb (the zebras' bollards are placed on their own, at the kerb too).
    /// </summary>
    public static bool AtKerb(ClutterKind k) => k == ClutterKind.BikeRack;

    /// <summary>
    /// The tile's clutter, taken from <paramref name="slots"/> (S1's allocator over the tile, its doors and lamps already blocked,
    /// so nothing stands on a door, a driveway, a stop, a crossing, a corner or a lamp): the zebras' bollards first, then every
    /// kind in <see cref="Order"/> along the streets and on the squares.
    /// </summary>
    /// <param name="surfaces">The road as drawn (#3280): no piece stands on it or on a crosswalk, it slides along the kerb or is left out. Null: not asked.</param>
    /// <param name="look">Whose streets these are: the kinds placed (<see cref="StandsIn"/>), the pieces drawn as that country's.</param>
    /// <param name="on">Whether a point is on the ground these roads are known for (a leaf in its stand-in); null: all of it. Asked with <paramref name="surfaces"/>.</param>
    public static List<ClutterItem> Place(KerbSlots slots, SettlementMap map, RoadTile roads, RoadSurfaces? surfaces = null, StreetLook look = StreetLook.Swiss,
        Func<float, float, bool>? on = null)
    {
        var items = new List<ClutterItem>();
        if (StandsIn(ClutterKind.Bollard, look)) Bollards(slots, map, roads, items, surfaces, on, look);
        // an old town's chain narrower than a street is a lane: nothing on it (its squares are served below)
        var lane = new bool[slots.Chains.Count];
        for (int c = 0; c < lane.Length; c++)
        {
            var ch = slots.Chains[c];
            int mid = ch.PointCount / 2;
            lane[c] = ch.Width < OldTownStreetFrom && map.At(ch.Points[mid * 3], ch.Points[mid * 3 + 2]) == SettlementClass.OldTown;
        }
        foreach (var kind in Order)
        {
            var k = kind;
            if (!StandsIn(k, look)) continue;
            Func<KerbSlots.KerbLine, KerbSlot, bool>? offRoad = surfaces == null ? null : (_, s) => OffRoad(surfaces, Item(k, s, look), on);
            var street = new SlotRequest(SlotKind.Other, 100f)
            {
                SpacingFor = c => Spacing(k, c == SettlementClass.OldTown ? SettlementClass.CityCentre : c),
                Roads = r => r is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane,
                Lines = line => !lane[line.Chain],
                // at the sidewalk's back edge, the walkway between it and the kerb (#2371)
                Radius = RedBox(k, look) ? 0.45f : Radius(k), FromKerb = FromKerb(k), FromBack = AtKerb(k) ? float.NaN : RedBox(k, look) ? 0.4f : FromBack(k), Reach = k == ClutterKind.Bench ? BenchReach : float.NaN, NeedsSidewalk = NeedsSidewalk(k),
                Walkway = k == ClutterKind.BikeRack ? 0.8f : 1.2f, JunctionClear = 5f,
                // a bench along a straight stretch of sidewalk, never across a line's end or round a corner (#2314)
                Straight = k == ClutterKind.Bench ? BenchStraight : 0f,
                // and a metre clear of the props already there (a pay machine, a signal's cabinet, a stop's bin)
                Clear = k == ClutterKind.Bench ? BenchClear : 0f,
                Where = offRoad,
            };
            foreach (var slot in slots.Take(street)) Add(k, slot);
            if (SquareSpacing(k, SettlementClass.CityCentre) <= 0) continue;
            var square = new SlotRequest(SlotKind.Other, 20f)
            {
                SpacingFor = c => SquareSpacing(k, c),
                Roads = r => r == RoadClass.Square,
                Radius = Radius(k), FromKerb = FromKerb(k), Walkway = 0.8f, JunctionClear = 2f, Where = offRoad,
            };
            foreach (var slot in slots.Take(square)) Add(k, slot);
        }
        return items;

        void Add(ClutterKind k, in KerbSlot slot)
        {
            items.Add(Item(k, slot, look));
            if (k != ClutterKind.Bench) return;
            // a metre clear past either end: no cabinet, post box or bin against a bench's arm (#2314)
            foreach (float e in (ReadOnlySpan<float>)[-BenchEndBlock, BenchEndBlock])
                slots.Block(slot.X + slot.AlongX * e, slot.Z + slot.AlongZ * e, BenchEndRadius);
        }
    }

    /// <summary>How far a piece keeps off the carriageway, and off a crosswalk where people wait to cross (m).</summary>
    public const float RoadClear = 0.25f, CrosswalkClear = 1f;

    /// <summary>And its foot off its leaf's edge (m): a road just past it is the next leaf's, not known here.</summary>
    public const float EdgeClear = 2f;

    /// <summary>Half a piece's size along the kerb and across it (m), as <see cref="Emit"/> draws it, for what it may not stand on.</summary>
    public static (float Along, float Across) HalfSize(ClutterKind k) => k switch
    {
        ClutterKind.Bench => (0.9f, 0.3f),
        ClutterKind.BikeRack => (1.3f, 0.6f),
        ClutterKind.Planter => (0.65f, 0.45f),
        ClutterKind.PosterColumn => (0.68f, 0.68f),
        ClutterKind.AdPillar => (0.65f, 0.15f),
        ClutterKind.Cabinet => (0.45f, 0.18f),
        ClutterKind.Bollard => (0.16f, 0.16f),
        _ => (0.22f, 0.25f),
    };

    /// <summary>
    /// Whether the whole piece stands off every carriageway, junction core and crosswalk. A rack's place at the kerb is its own
    /// (its front wheels reach the edge), and a zebra's bollards stand at the zebra: those two keep off the road itself only.
    /// With <paramref name="on"/>, also <see cref="EdgeClear"/> inside its leaf.
    /// </summary>
    public static bool OffRoad(RoadSurfaces surfaces, in ClutterItem it, Func<float, float, bool>? on = null)
    {
        if (on != null)
            for (int k = 0; k < 4; k++)
                if (!on(it.Foot.X + ((k & 1) * 2 - 1) * EdgeClear, it.Foot.Z + ((k >> 1) * 2 - 1) * EdgeClear)) return false;
        bool atEdge = AtKerb(it.Kind) || it.Kind == ClutterKind.Bollard;
        return !Touches(it, (x, z) => surfaces.OnRoad(x, z, atEdge ? 0 : RoadClear) || !atEdge && surfaces.OnCrosswalk(x, z, CrosswalkClear));
    }

    /// <summary>Whether the middle, a corner or the middle of a side of the piece's foot answers <paramref name="taken"/>.</summary>
    public static bool Touches(in ClutterItem it, Func<float, float, bool> taken)
    {
        var (along, across) = RedBox(it.Kind, it.Look) ? (0.3f, 0.3f) : HalfSize(it.Kind);
        for (int a = -1; a <= 1; a++)
            for (int b = -1; b <= 1; b++)
                if (taken(it.Foot.X + it.Front.Z * along * a + it.Front.X * across * b, it.Foot.Z - it.Front.X * along * a + it.Front.Z * across * b)) return true;
        return false;
    }

    /// <summary>The strip kept free before a glazed front (its goods, someone at the window) and before a venue's front (its terrace), m; a terrace's extra length (#2371).</summary>
    public const float FrontDepth = 1.6f, TerraceDepth = 3.6f, TerraceExtra = 2f;

    /// <summary>How far a bench reaches out from the back edge with someone on it (m): its 0.7 m and the sitter's feet.</summary>
    public const float BenchReach = 1.3f;

    /// <summary>A bench's straight sidewalk either side of its middle (m): its half-length and a metre and a half.</summary>
    public const float BenchStraight = 2.4f;

    /// <summary>The circles blocked past a bench's ends (centre from its middle, radius, m): ~1.2 m clear of its arms.</summary>
    public const float BenchEndBlock = 1.5f, BenchEndRadius = 0.6f;

    /// <summary>The bench's extra room from what stood before it (m): a 0.8 m prop's middle 2.3 m off the bench's, its side ~1 m off the arm.</summary>
    public const float BenchClear = 0.5f;

    private static ClutterItem Item(ClutterKind k, in KerbSlot s, StreetLook look) =>
        new(k, new Vector3(s.X, s.Y, s.Z), new Vector3(-s.OutX, 0, -s.OutZ), (int)(Hash(s.X, s.Z) & 0xFFFF), look);

    /// <summary>A stable hash of a place (to the decimetre): the same piece on every peer and every run.</summary>
    public static uint Hash(float x, float z)
    {
        uint h = (uint)(int)MathF.Round(x * 10f) * 73856093u ^ (uint)(int)MathF.Round(z * 10f) * 19349663u;
        h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
        return h;
    }

    /// <summary>The classes whose zebras get bollards.</summary>
    private static bool BollardsIn(SettlementClass c) => c is SettlementClass.OldTown or SettlementClass.CityCentre
        or SettlementClass.CityResidential or SettlementClass.Suburb;

    /// <summary>
    /// A bollard either side of each zebra's ramp, on the sidewalk at both ends: what keeps a car off the lowered kerb. The
    /// zebra is found as the allocator finds it (yellow bars side by side); its axis is its bars' long spread.
    /// </summary>
    private static void Bollards(KerbSlots slots, SettlementMap map, RoadTile roads, List<ClutterItem> items, RoadSurfaces? surfaces, Func<float, float, bool>? on, StreetLook look)
    {
        foreach (var p in roads.Paint)
        {
            if (p.Type != PaintType.YellowSolid || p.Shape != PaintShape.Triangles || p.Vertices.Length < 36 || p.Vertices.Length % 12 != 0) continue;
            var v = p.Vertices;
            int n = v.Length / 3;
            float cx = 0, cz = 0;
            for (int i = 0; i < n; i++) { cx += v[i * 3]; cz += v[i * 3 + 2]; }
            cx /= n; cz /= n;
            if (!BollardsIn(map.At(cx, cz))) continue;
            // the spread's main axis: the way across the street
            float sxx = 0, sxz = 0, szz = 0;
            for (int i = 0; i < n; i++)
            {
                float dx = v[i * 3] - cx, dz = v[i * 3 + 2] - cz;
                sxx += dx * dx; sxz += dx * dz; szz += dz * dz;
            }
            float angle = 0.5f * MathF.Atan2(2 * sxz, sxx - szz);
            float ux = MathF.Cos(angle), uz = MathF.Sin(angle);
            float lo = float.MaxValue, hi = float.MinValue, side = 0;
            for (int i = 0; i < n; i++)
            {
                float dx = v[i * 3] - cx, dz = v[i * 3 + 2] - cz;
                float a = dx * ux + dz * uz;
                lo = MathF.Min(lo, a); hi = MathF.Max(hi, a);
                side = MathF.Max(side, MathF.Abs(-dx * uz + dz * ux));
            }
            if (hi - lo < 4f || side < 1f) continue;
            foreach (float end in (ReadOnlySpan<float>)[lo, hi])
            {
                float ex = cx + ux * end, ez = cz + uz * end;
                if (!NearestWalk(slots, ex, ez, out var k, out float kx, out float kz)) continue;
                // the bollards on the sidewalk, 35 cm in from its edge, half a metre past the zebra's sides along the kerb
                float inset = k.WalkFrom + 0.35f;
                float bx = kx + k.AX * inset, bz = kz + k.AZ * inset;
                float alx = -k.AZ, alz = k.AX;
                foreach (float s in (ReadOnlySpan<float>)[-1f, 1f])
                {
                    float x = bx + alx * s * (side + 0.5f), z = bz + alz * s * (side + 0.5f);
                    int variant = (int)(Hash(x, z) & 0xFFFF);
                    var bollard = new ClutterItem(ClutterKind.Bollard, new Vector3(x, k.CY + k.WalkHeight, z), new Vector3(-k.AX, 0, -k.AZ), variant, look);
                    if (surfaces != null && !OffRoad(surfaces, bollard, on)) continue;
                    items.Add(bollard);
                    slots.Block(x, z, Radius(ClutterKind.Bollard) + 0.3f);
                }
            }
        }
    }

    /// <summary>
    /// The point of a kerb line with a sidewalk nearest a point (within 3 m): the line's vertex data interpolated there, and its
    /// kerb's point. Lines are projected on piece by piece: a straight street's vertices can be 50 m apart.
    /// </summary>
    private static bool NearestWalk(KerbSlots slots, float x, float z, out KerbSlots.KerbPoint best, out float bestX, out float bestZ)
    {
        best = default; bestX = bestZ = 0;
        float bestD = 9f;
        foreach (var line in slots.Lines)
        {
            var pts = line.Points;
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                var a = pts[i];
                var b = pts[i + 1];
                float ax = a.CX + a.AX * a.Kerb, az = a.CZ + a.AZ * a.Kerb;
                float bx = b.CX + b.AX * b.Kerb, bz = b.CZ + b.AZ * b.Kerb;
                float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                float t = l2 > 1e-6f ? Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1) : 0;
                float kx = ax + dx * t, kz = az + dz * t;
                float d = (kx - x) * (kx - x) + (kz - z) * (kz - z);
                if (d >= bestD) continue;
                float walkFrom = MathF.Max(a.WalkFrom, b.WalkFrom), walkTo = MathF.Min(a.WalkTo, b.WalkTo);
                if (walkTo - walkFrom < 1.2f) continue;
                float L(float u, float v) => u + (v - u) * t;
                float nx = L(a.AX, b.AX), nz = L(a.AZ, b.AZ), nl = MathF.Sqrt(nx * nx + nz * nz);
                if (nl > 1e-5f) { nx /= nl; nz /= nl; }
                best = new KerbSlots.KerbPoint(L(a.CX, b.CX), L(a.CY, b.CY), L(a.CZ, b.CZ), nx, nz, L(a.Kerb, b.Kerb),
                    walkFrom, walkTo, MathF.Min(a.WalkHeight, b.WalkHeight), a.Segment, a.RightOfSegment);
                bestD = d; bestX = kx; bestZ = kz;
            }
        }
        return bestD < 9f;
    }

    // ---- the pieces -------------------------------------------------------------------------------------------------------

    private static Color C(float r, float g, float b) => new Color(r, g, b).SrgbToLinear() with { A = 0f };

    private static readonly Color Steel = C(0.30f, 0.31f, 0.33f), Galvanised = C(0.66f, 0.67f, 0.68f), SlatWood = C(0.58f, 0.40f, 0.24f);
    private static readonly Color BinGreen = C(0.18f, 0.36f, 0.24f), BinGrey = C(0.46f, 0.48f, 0.49f), Lid = C(0.20f, 0.21f, 0.22f);
    private static readonly Color RobidogGreen = C(0.16f, 0.48f, 0.26f), Reflector = C(0.94f, 0.94f, 0.92f), Concrete = C(0.70f, 0.69f, 0.66f);
    private static readonly Color Soil = C(0.30f, 0.22f, 0.15f), Shrub = C(0.24f, 0.42f, 0.18f), ShrubLight = C(0.34f, 0.52f, 0.22f);
    private static readonly Color ColumnGreen = C(0.16f, 0.27f, 0.20f), CabinetGrey = C(0.62f, 0.63f, 0.60f), CabinetDark = C(0.45f, 0.46f, 0.44f);
    private static readonly Color PostYellow = C(0.98f, 0.80f, 0.05f), SlotBlack = C(0.08f, 0.08f, 0.08f), Tyre = C(0.10f, 0.10f, 0.11f);
    private static readonly Color PowerGreen = C(0.25f, 0.33f, 0.24f), PowerGreenDark = C(0.18f, 0.24f, 0.17f);
    private static readonly Color PostRed = C(0.80f, 0.10f, 0.12f), PostRedDark = C(0.56f, 0.06f, 0.08f);
    private static readonly Color[] Posters =
    [
        C(0.86f, 0.22f, 0.20f), C(0.20f, 0.42f, 0.78f), C(0.95f, 0.78f, 0.20f), C(0.92f, 0.92f, 0.88f), C(0.30f, 0.62f, 0.36f),
        C(0.60f, 0.30f, 0.62f), C(0.95f, 0.55f, 0.20f), C(0.15f, 0.15f, 0.18f),
    ];
    private static readonly Color[] BikePaint =
    [
        C(0.10f, 0.10f, 0.12f), C(0.75f, 0.12f, 0.12f), C(0.18f, 0.35f, 0.70f), C(0.85f, 0.85f, 0.82f), C(0.25f, 0.50f, 0.30f),
        C(0.55f, 0.55f, 0.58f),
    ];

    /// <summary>
    /// Draws (and collides) one piece into a tile's lists, in the piece's frame: +Z towards the street, +X along the kerb, the
    /// foot at the origin.
    /// </summary>
    public static void Emit(VillagePieces.Geo g, in ClutterItem it)
    {
        var front = it.Front.LengthSquared() > 1e-6f ? it.Front.Normalized() : Vector3.Back;
        var along = Vector3.Up.Cross(front);
        g.T = new Transform3D(new Basis(along, Vector3.Up, front), it.Foot);
        int v = it.Variant;
        switch (it.Kind)
        {
            case ClutterKind.Bench: Bench(g); break;
            case ClutterKind.CityBin: CityBin(g, v); break;
            case ClutterKind.Robidog: Robidog(g); break;
            case ClutterKind.BikeRack: BikeRack(g, v); break;
            case ClutterKind.Bollard: Bollard(g, v); break;
            case ClutterKind.Planter: Planter(g, v); break;
            case ClutterKind.PosterColumn: PosterColumn(g, v); break;
            case ClutterKind.AdPillar: AdPillar(g, v); break;
            case ClutterKind.Cabinet: Cabinet(g, it.Look == StreetLook.Ontario && (v & 1) == 0); break;
            case ClutterKind.PostBox:
                if (RedBox(it.Kind, it.Look)) RedPostBox(g);
                else PostBox(g);
                break;
        }
        g.T = Transform3D.Identity;
    }

    /// <summary>How far into the ground every foot reaches, so a piece on a slope never floats at its low end.</summary>
    private const float Sink = 0.15f;

    /// <summary>A park bench, 1.8 m: cast steel ends, three seat slats and two back slats, its back to the buildings.</summary>
    private static void Bench(VillagePieces.Geo g)
    {
        foreach (float x in (ReadOnlySpan<float>)[-0.8f, 0.8f])
        {
            g.Box(new Vector3(x, (0.42f - Sink) * 0.5f, 0.05f), new Vector3(0.06f, 0.42f + Sink, 0.5f), Steel);
            g.Beam(new Vector3(x, 0.42f, -0.18f), new Vector3(x, 0.85f, -0.26f), 0.06f, 0.06f, Steel);
        }
        for (int i = 0; i < 3; i++) g.Box(new Vector3(0, 0.44f, -0.12f + i * 0.15f), new Vector3(1.8f, 0.04f, 0.12f), SlatWood);
        g.Box(new Vector3(0, 0.6f, -0.21f), new Vector3(1.8f, 0.11f, 0.035f), SlatWood);
        g.Box(new Vector3(0, 0.77f, -0.25f), new Vector3(1.8f, 0.11f, 0.035f), SlatWood);
        g.Solid(new Vector3(0, (0.48f - Sink) * 0.5f, 0.02f), new Vector3(1.8f, 0.48f + Sink, 0.55f));
    }

    /// <summary>A round bin on a post: green or grey, a dark lid.</summary>
    private static void CityBin(VillagePieces.Geo g, int v)
    {
        var body = (v & 1) == 0 ? BinGreen : BinGrey;
        g.Box(new Vector3(0, (1.0f - Sink) * 0.5f, -0.2f), new Vector3(0.07f, 1.0f + Sink, 0.07f), Steel);
        g.Prism(new Vector3(0, 0.3f, 0), 0.2f, 0.22f, 0.6f, 10, body);
        g.Prism(new Vector3(0, 0.9f, 0), 0.235f, 0.12f, 0.08f, 10, Lid);
        g.Solid(new Vector3(0, (0.95f - Sink) * 0.5f, -0.02f), new Vector3(0.44f, 0.95f + Sink, 0.5f));
    }

    /// <summary>The green Robidog: a post, the bin box and the bag dispenser on top.</summary>
    private static void Robidog(VillagePieces.Geo g)
    {
        g.Box(new Vector3(0, (1.25f - Sink) * 0.5f, -0.05f), new Vector3(0.07f, 1.25f + Sink, 0.07f), RobidogGreen);
        g.Box(new Vector3(0, 0.75f, 0.12f), new Vector3(0.34f, 0.42f, 0.28f), RobidogGreen);
        g.Box(new Vector3(0, 0.98f, 0.14f), new Vector3(0.36f, 0.04f, 0.3f), Lid);
        g.Box(new Vector3(0, 1.18f, 0.05f), new Vector3(0.18f, 0.26f, 0.12f), RobidogGreen);
        g.Box(new Vector3(0, 1.12f, 0.115f), new Vector3(0.12f, 0.08f, 0.01f), Reflector);
    }

    /// <summary>
    /// Four galvanised hoops 0.8 m apart along the kerb, each across it, and up to three bikes (the variant's low bits) between
    /// them, parked across the kerb, front wheel towards the street.
    /// </summary>
    private static void BikeRack(VillagePieces.Geo g, int v)
    {
        for (int i = 0; i < 4; i++)
        {
            float x = -1.2f + i * 0.8f;
            g.Box(new Vector3(x, (0.75f - Sink) * 0.5f, -0.3f), new Vector3(0.05f, 0.75f + Sink, 0.05f), Galvanised);
            g.Box(new Vector3(x, (0.75f - Sink) * 0.5f, 0.3f), new Vector3(0.05f, 0.75f + Sink, 0.05f), Galvanised);
            g.Box(new Vector3(x, 0.77f, 0), new Vector3(0.05f, 0.05f, 0.65f), Galvanised);
        }
        int bikes = v % 4;
        // each bike its own gap between two hoops, the gaps' order turned by the variant
        int first = (v >> 2) % 3;
        for (int b = 0; b < bikes; b++)
        {
            int spot = (first + b) % 3;
            Bike(g, -0.8f + spot * 0.8f, BikePaint[(v >> (8 + b * 3)) % BikePaint.Length]);
        }
        g.Solid(new Vector3(0, (0.8f - Sink) * 0.5f, 0), new Vector3(2.5f, 0.8f + Sink, 0.7f));
    }

    /// <summary>A plain bike across the kerb at x: two wheels, a diamond frame, saddle and bars.</summary>
    private static void Bike(VillagePieces.Geo g, float x, Color paint)
    {
        const float r = 0.33f, wheelbase = 1.05f;
        var rear = new Vector3(x, r, -wheelbase * 0.5f);
        var frontHub = new Vector3(x, r, wheelbase * 0.5f);
        foreach (var hub in (ReadOnlySpan<Vector3>)[rear, frontHub])
            for (int s = 0; s < 8; s++)
            {
                float a0 = s * Mathf.Tau / 8, a1 = (s + 1) * Mathf.Tau / 8;
                g.Beam(hub + new Vector3(0, Mathf.Sin(a0), Mathf.Cos(a0)) * r, hub + new Vector3(0, Mathf.Sin(a1), Mathf.Cos(a1)) * r, 0.045f, 0.045f, Tyre);
            }
        var bb = new Vector3(x, 0.3f, -0.02f);
        var seat = new Vector3(x, 0.82f, -0.2f);
        var head = new Vector3(x, 0.8f, 0.38f);
        // stays and fork thinner than the tyre, so their sides never lie within a centimetre of the rim's
        g.Beam(rear, bb, 0.025f, 0.025f, paint);
        g.Beam(rear, seat, 0.025f, 0.025f, paint);
        g.Beam(bb, seat, 0.035f, 0.035f, paint);
        g.Beam(seat, head, 0.035f, 0.035f, paint);
        g.Beam(bb, head, 0.04f, 0.04f, paint);
        g.Beam(head, frontHub, 0.025f, 0.025f, paint);
        g.Box(seat + new Vector3(0, 0.07f, 0), new Vector3(0.1f, 0.04f, 0.24f), Tyre);
        g.Box(head + new Vector3(0, 0.12f, 0.02f), new Vector3(0.5f, 0.03f, 0.03f), Steel);
    }

    /// <summary>A bollard: a steel post with a white band, or a squat concrete one.</summary>
    private static void Bollard(VillagePieces.Geo g, int v)
    {
        if ((v & 3) == 3)
        {
            g.Prism(new Vector3(0, -Sink, 0), 0.16f, 0.13f, 0.6f + Sink, 8, Concrete);
            g.Solid(new Vector3(0, (0.6f - Sink) * 0.5f, 0), new Vector3(0.3f, 0.6f + Sink, 0.3f));
            return;
        }
        g.Prism(new Vector3(0, -Sink, 0), 0.07f, 0.07f, 0.72f + Sink, 8, Steel);
        g.Prism(new Vector3(0, 0.72f, 0), 0.072f, 0.072f, 0.08f, 8, Reflector, cap: false);
        g.Prism(new Vector3(0, 0.80f, 0), 0.07f, 0.05f, 0.12f, 8, Steel);
        g.Solid(new Vector3(0, (0.92f - Sink) * 0.5f, 0), new Vector3(0.16f, 0.92f + Sink, 0.16f));
    }

    /// <summary>A concrete planter with a clipped shrub: a long trough along the kerb, or a round tub.</summary>
    private static void Planter(VillagePieces.Geo g, int v)
    {
        if ((v & 1) == 0)
        {
            g.Box(new Vector3(0, (0.5f - Sink) * 0.5f, 0), new Vector3(1.3f, 0.5f + Sink, 0.55f), Concrete);
            g.Quad(new Vector3(-0.6f, 0.49f, -0.22f), new Vector3(0.6f, 0.49f, -0.22f), new Vector3(0.6f, 0.49f, 0.22f), new Vector3(-0.6f, 0.49f, 0.22f), Soil);
            g.Blob(new Vector3(-0.3f, 0.75f, 0), new Vector3(0.32f, 0.3f, 0.25f), Shrub, ShrubLight);
            g.Blob(new Vector3(0.3f, 0.72f, 0), new Vector3(0.3f, 0.27f, 0.24f), Shrub, ShrubLight);
            g.Solid(new Vector3(0, (0.5f - Sink) * 0.5f, 0), new Vector3(1.3f, 0.5f + Sink, 0.55f));
        }
        else
        {
            g.Prism(new Vector3(0, -Sink, 0), 0.42f, 0.46f, 0.6f + Sink, 10, Concrete, cap: false);
            g.Prism(new Vector3(0, 0.55f, 0), 0.43f, 0.43f, 0.0f, 10, Soil);
            g.Blob(new Vector3(0, 0.95f, 0), new Vector3(0.38f, 0.42f, 0.38f), Shrub, ShrubLight);
            g.Solid(new Vector3(0, (0.6f - Sink) * 0.5f, 0), new Vector3(0.85f, 0.6f + Sink, 0.85f));
        }
    }

    /// <summary>A Litfasssäule: a dark green plinth, three bands of posters round it, a fluted cap and a little dome.</summary>
    private static void PosterColumn(VillagePieces.Geo g, int v)
    {
        const int sides = 12;
        g.Prism(new Vector3(0, -Sink, 0), 0.68f, 0.66f, 0.35f + Sink, sides, ColumnGreen, cap: false);
        for (int band = 0; band < 3; band++)
        {
            float y0 = 0.35f + band * 0.72f;
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * Mathf.Tau / sides, a1 = (s + 1) * Mathf.Tau / sides;
                var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * 0.62f;
                var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * 0.62f;
                // a poster every two or three faces
                var col = Posters[(v / (band * 7 + s / 3 + 1) + band * 3 + s / 3) % Posters.Length];
                float shade = 0.82f + 0.18f * (0.5f + 0.5f * Mathf.Cos(a0 - 0.8f));
                g.Quad(new Vector3(d0.X, y0, d0.Z), new Vector3(d1.X, y0, d1.Z), new Vector3(d1.X, y0 + 0.72f, d1.Z), new Vector3(d0.X, y0 + 0.72f, d0.Z),
                    new Color(col.R * shade, col.G * shade, col.B * shade, 0f));
            }
        }
        g.Prism(new Vector3(0, 2.51f, 0), 0.66f, 0.72f, 0.14f, sides, ColumnGreen);
        g.Prism(new Vector3(0, 2.65f, 0), 0.5f, 0.12f, 0.3f, sides, ColumnGreen);
        g.Solid(new Vector3(0, (2.65f - Sink) * 0.5f, 0), new Vector3(1.3f, 2.65f + Sink, 1.3f));
    }

    /// <summary>A flat advertising stele across the kerb: a grey frame, a poster on each face.</summary>
    private static void AdPillar(VillagePieces.Geo g, int v)
    {
        g.Box(new Vector3(0, (2.5f - Sink) * 0.5f, 0), new Vector3(1.3f, 2.5f + Sink, 0.3f), CabinetDark);
        // posters 1 cm off the frame, the band 1 cm off the poster
        foreach (float z in (ReadOnlySpan<float>)[-0.16f, 0.16f])
        {
            var col = Posters[(v + (z > 0 ? 3 : 0)) % Posters.Length];
            g.Quad(new Vector3(-0.55f, 0.55f, z), new Vector3(0.55f, 0.55f, z), new Vector3(0.55f, 2.3f, z), new Vector3(-0.55f, 2.3f, z), col);
            var band = Posters[(v / 8 + (z > 0 ? 1 : 5)) % Posters.Length];
            g.Quad(new Vector3(-0.55f, 1.6f, z + Mathf.Sign(z) * 0.01f), new Vector3(0.55f, 1.6f, z + Mathf.Sign(z) * 0.01f), new Vector3(0.55f, 1.85f, z + Mathf.Sign(z) * 0.01f), new Vector3(-0.55f, 1.85f, z + Mathf.Sign(z) * 0.01f), band);
        }
        g.Solid(new Vector3(0, (2.5f - Sink) * 0.5f, 0), new Vector3(1.3f, 2.5f + Sink, 0.3f));
    }

    /// <summary>A utility cabinet on its plinth, its roof a little over the doors: grey, or the dark green of North American power boxes.</summary>
    private static void Cabinet(VillagePieces.Geo g, bool green)
    {
        Color body = green ? PowerGreen : CabinetGrey, seam = green ? PowerGreenDark : CabinetDark;
        g.Box(new Vector3(0, (0.12f - Sink) * 0.5f, 0), new Vector3(0.86f, 0.12f + Sink, 0.32f), CabinetDark);
        g.Box(new Vector3(0, 0.12f + 0.55f, 0), new Vector3(0.84f, 1.1f, 0.3f), body);
        g.Box(new Vector3(0, 1.24f, 0), new Vector3(0.9f, 0.04f, 0.36f), seam);
        g.Quad(new Vector3(-0.005f, 0.2f, 0.16f), new Vector3(0.005f, 0.2f, 0.16f), new Vector3(0.005f, 1.15f, 0.16f), new Vector3(-0.005f, 1.15f, 0.16f), seam);
        g.Solid(new Vector3(0, (1.26f - Sink) * 0.5f, 0), new Vector3(0.9f, 1.26f + Sink, 0.36f));
    }

    /// <summary>A Swiss Post letterbox: yellow, its slot towards the walkway, on a grey post.</summary>
    private static void PostBox(VillagePieces.Geo g)
    {
        g.Box(new Vector3(0, (0.85f - Sink) * 0.5f, 0.02f), new Vector3(0.07f, 0.85f + Sink, 0.07f), CabinetDark);
        g.Box(new Vector3(0, 1.1f, 0), new Vector3(0.42f, 0.52f, 0.26f), PostYellow);
        g.Box(new Vector3(0, 1.38f, 0), new Vector3(0.44f, 0.04f, 0.28f), PostYellow);
        // the slot and the posthorn on the side facing the walkway (-Z)
        g.Quad(new Vector3(-0.13f, 1.22f, -0.14f), new Vector3(0.13f, 1.22f, -0.14f), new Vector3(0.13f, 1.25f, -0.14f), new Vector3(-0.13f, 1.25f, -0.14f), SlotBlack);
        g.Quad(new Vector3(-0.06f, 1.0f, -0.14f), new Vector3(0.06f, 1.0f, -0.14f), new Vector3(0.06f, 1.1f, -0.14f), new Vector3(-0.06f, 1.1f, -0.14f), SlotBlack);
    }

    /// <summary>
    /// Canada Post's street letterbox (#3336): a red steel box on four short legs, its top curving down to the street, the pull-down
    /// hatch in the curve's foot, the collector's door under it, a plain white notice. No logo and no lettering.
    /// </summary>
    private static void RedPostBox(VillagePieces.Geo g)
    {
        const float w = 0.27f, foot = 0.14f, back = -0.25f;
        foreach (float x in (ReadOnlySpan<float>)[-0.22f, 0.22f])
            foreach (float z in (ReadOnlySpan<float>)[-0.2f, 0.2f])
                g.Box(new Vector3(x, (foot - Sink) * 0.5f, z), new Vector3(0.05f, foot + Sink, 0.05f), Lid);
        // the side's outline from the front's foot up over the top to the back (z towards the street, y up)
        ReadOnlySpan<(float Z, float Y)> side = [(0.25f, foot), (0.25f, 1.02f), (0.21f, 1.14f), (0.12f, 1.23f), (0f, 1.27f), (back, 1.27f), (back, foot)];
        for (int i = 0; i + 1 < side.Length; i++)
        {
            var (z0, y0) = side[i];
            var (z1, y1) = side[i + 1];
            // lighter the more it faces up
            float k = 0.86f + 0.14f * Mathf.Abs(z1 - z0) / Mathf.Max(1e-4f, Mathf.Sqrt((z1 - z0) * (z1 - z0) + (y1 - y0) * (y1 - y0)));
            g.Quad(new Vector3(-w, y0, z0), new Vector3(w, y0, z0), new Vector3(w, y1, z1), new Vector3(-w, y1, z1), new Color(PostRed.R * k, PostRed.G * k, PostRed.B * k, 0f));
        }
        var cheek = new Color(PostRed.R * 0.8f, PostRed.G * 0.8f, PostRed.B * 0.8f, 0f);
        foreach (float x in (ReadOnlySpan<float>)[-w, w])
            for (int i = 1; i + 1 < side.Length; i++)
                g.Tri(new Vector3(x, side[0].Y, side[0].Z), new Vector3(x, side[i].Y, side[i].Z), new Vector3(x, side[i + 1].Y, side[i + 1].Z), cheek);
        // the front, each part standing 1.5 cm proud of what is behind it
        g.Box(new Vector3(0, 0.93f, 0.257f), new Vector3(0.44f, 0.14f, 0.044f), PostRedDark);     // the hatch
        g.Box(new Vector3(0, 0.975f, 0.292f), new Vector3(0.20f, 0.025f, 0.03f), Galvanised);    // its handle
        g.Box(new Vector3(0, 0.45f, 0.255f), new Vector3(0.44f, 0.54f, 0.03f), PostRedDark);     // the door
        g.Box(new Vector3(0, 0.45f, 0.263f), new Vector3(0.40f, 0.50f, 0.044f), PostRed);
        g.Box(new Vector3(0.15f, 0.45f, 0.28f), new Vector3(0.03f, 0.05f, 0.04f), Galvanised);   // its lock
        g.Box(new Vector3(0, 0.79f, 0.255f), new Vector3(0.20f, 0.09f, 0.03f), Reflector);       // the notice
        g.Solid(new Vector3(0, (1.27f - Sink) * 0.5f, 0), new Vector3(2 * w, 1.27f + Sink, 0.5f));
    }
}
