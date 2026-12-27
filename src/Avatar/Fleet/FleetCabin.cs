using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

/// <summary>
/// The cabin of a type one can walk into (#2637), laid out from its row: the flight deck's wall ahead of the first door, a galley and a
/// lavatory by it, the seat rows, the same at the back. The model and the deck one walks on both take it from here.
/// AUTHORED frame (<see cref="FleetShape"/>). The flight deck is shut: these are the airport's aircraft, nobody flies them.
/// </summary>
public sealed class FleetCabin
{
    public readonly FleetShape K;
    public readonly float Floor, Ceiling, Front, Rear, Inner;
    public readonly float FirstRow, AisleHalf = 0.25f;
    public readonly int Rows;
    public const float Pitch = 0.787f, SeatWidth = 0.44f, SeatStep = 0.46f, SeatHeight = 0.45f, BackHeight = 1.15f;
    /// <summary>Seats across, authored x, from the left window to the right one.</summary>
    public readonly float[] SeatX;
    /// <summary>The blocks beside the doors, forward and aft: from, to (stations), what of the aisle side they leave free.</summary>
    public readonly (float From, float To, int Side)[] Blocks;
    public const float BlockIn = 0.5f;

    private FleetCabin(FleetShape k)
    {
        K = k;
        var t = k.T;
        Floor = t.Sill;
        Ceiling = Floor + Mathf.Min(2.15f, k.CentreY + 0.85f * k.HalfH - Floor);
        float half = t.DoorWidth / 2, first = float.MaxValue, firstEnd = 0f, last = 0f, lastFront = float.MaxValue;
        foreach (var d in t.Doors)
        {
            bool aft = d.FromNose > t.Length / 2;
            if (!aft) (first, firstEnd) = (Mathf.Min(first, d.FromNose - half), Mathf.Max(firstEnd, d.FromNose + half));
            else (lastFront, last) = (Mathf.Min(lastFront, d.FromNose - half), Mathf.Max(last, d.FromNose + half));
        }
        Front = k.Z(first - 0.2f);
        Rear = k.Z(last + 1.1f);
        Inner = k.InnerX(0f, Floor + 1f) - 0.02f;
        FirstRow = k.Z(firstEnd + 1.25f);
        float end = k.Z(lastFront - 1.0f);
        Rows = Mathf.FloorToInt((FirstRow - end) / Pitch);
        var (l, r) = t.Abreast;
        SeatX = new float[l + r];
        for (int i = 0; i < l; i++) SeatX[i] = AisleHalf + SeatStep / 2 + (l - 1 - i) * SeatStep;
        for (int i = 0; i < r; i++) SeatX[l + i] = -(AisleHalf + SeatStep / 2 + i * SeatStep);
        float f0 = k.Z(firstEnd + 0.95f), f1 = k.Z(firstEnd + 0.1f), a0 = k.Z(lastFront - 0.1f), a1 = k.Z(lastFront - 0.75f);
        Blocks = [(f0, f1, 1), (f0, f1, -1), (a0, a1, 1), (a0, a1, -1), (Rear + 0.05f, k.Z(last + 0.15f), 1), (Rear + 0.05f, k.Z(last + 0.15f), -1)];
    }

    /// <summary>Front of a row's cushions.</summary>
    public float RowZ(int row) => FirstRow - row * Pitch;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, FleetCabin> Made = new();
    /// <summary>Main thread only.</summary>
    public static FleetCabin Of(AircraftType t) => Made.TryGetValue(t.Code, out var c) ? c : Made[t.Code] = new FleetCabin(FleetShape.Of(t));

    // ---- to walk on ---------------------------------------------------------------------------------------

    private const float Wall = 0.1f;
    private VehicleDeck? _deck;
    private SeatAnchor[]? _seats;

    public VehicleDeck Deck => _deck ??= BuildDeck();

    /// <summary>The pilots' two behind their shut door, then the cabin row by row from the left window.</summary>
    public SeatAnchor[] Seats => _seats ??= BuildSeats();

    /// <summary>Where one stands for a seat: the aisle beside its row.</summary>
    public Vector3? StandSpot(int i) => i < 0 || i >= Seats.Length ? null : new Vector3(0f, Floor + 0.05f, i < 2 ? -(Front - 0.5f) : Seats[i].Hip.Z);

    private SeatAnchor[] BuildSeats()
    {
        var seats = new List<SeatAnchor>();
        foreach (float x in new[] { 0.45f, -0.45f }) seats.Add(new SeatAnchor(0, AircraftMeshBuilder.Flip(new Vector3(x, Floor + 0.48f, Front + 0.8f)), 0.2f, Floor));
        for (int row = 0; row < Rows; row++)
            foreach (float x in SeatX) seats.Add(new SeatAnchor(0, AircraftMeshBuilder.Flip(new Vector3(x, Floor + 0.5f, RowZ(row) - 0.3f)), 0.28f, Floor));
        return [.. seats];
    }

    // ---- the crew (#3049) ----------------------------------------------------------------------------------

    /// <summary>A flight attendant's place, in the seats' frame (the nose at -Z): the floor under them, and how far they are turned from looking ahead.</summary>
    public readonly record struct CrewPlace(Vector3 At, float Yaw, bool Stands);

    /// <summary>The seats that fold down from the walls, authored: the middle, the wall's face, the way they look (1 ahead).</summary>
    internal (float X, float Wall, int Way)[] JumpSeats
    {
        get
        {
            // in front beside the flight deck's door, away from the door one boards by; at the back two side by side, behind the last doors
            float x = -K.Door(0).Side * Mathf.Max(0.62f, Inner - 0.45f);
            return [(x, Front - 0.05f, -1), (0.24f, Rear + 0.05f, 1), (-0.24f, Rear + 0.05f, 1)];
        }
    }

    private CrewPlace[]? _crew;
    /// <summary>First the one who stands by the front door while it is open, across the cabin from it, then that one's seat and the two at the back.</summary>
    public CrewPlace[] Crew => _crew ??= BuildCrew();

    private CrewPlace[] BuildCrew()
    {
        int side = K.Door(0).Side;
        var l = new List<CrewPlace> { new(AircraftMeshBuilder.Flip(new Vector3(-side * (Inner - 0.42f), Floor, Front - 0.88f)), side * Mathf.Pi / 2, true) };
        foreach (var (x, wall, way) in JumpSeats) l.Add(new(AircraftMeshBuilder.Flip(new Vector3(x, Floor, wall + way * 0.24f)), way > 0 ? 0 : Mathf.Pi, false));
        return [.. l];
    }

    private VehicleDeck BuildDeck()
    {
        var dk = new DeckBuilder(0f);
        var t = K.T;
        // a DeckBuilder station is −z
        void Along(float from, float to, float y0, float y1, float width, float x = 0f, DeckPart part = DeckPart.Solid, int door = 0) => dk.Along(-from, -to, y0, y1, width, x, part, door);
        float wallX = Inner + Wall / 2;
        Along(Front, Rear, Floor - 0.12f, Floor, Inner * 2 + Wall);
        Along(Front, Rear, Ceiling, Ceiling + 0.1f, Inner * 2 + Wall);
        Along(Front + 0.12f, Front, Floor, Ceiling, Inner * 2);
        Along(Rear, Rear - 0.12f, Floor, Ceiling, Inner * 2);
        float half = t.DoorWidth / 2, high = K.Levels[K.DoorTo + 1] - Floor;
        foreach (int side in new[] { 1, -1 })
        {
            float from = Front;
            foreach (var (z, door) in Enumerable.Range(0, t.Doors.Length).Where(i => K.Door(i).Side == side).Select(i => (K.Door(i).Z, i)).OrderByDescending(d => d.Z))
            {
                float front = z + half, rear = z - half, skin = Mathf.Abs(K.Sill(door).X);
                Along(from, front, Floor, Ceiling, Wall, side * wallX);
                Along(front, rear, Floor + high, Ceiling, Wall, side * wallX);
                Along(front, rear, Floor, Floor + high, Wall, side * wallX, DeckPart.DoorShut, door);
                // the sill, out through the skin: what stairs or a jet bridge dock to
                float edge = skin + 0.15f, start = Mathf.Min(Inner, skin - 0.1f);
                Along(front, rear, Floor - 0.12f, Floor, edge - start, side * (start + edge) / 2, DeckPart.DoorStep, door);
                float button = front + 0.12f;
                dk.Button(door, new Vector3(side * (Mathf.Min(Inner, skin) - 0.06f), Floor + 1.2f, button), new Vector3(-side, 0, 0));
                dk.Button(door, new Vector3(side * (K.HalfW + 0.02f), Floor + 1.2f, button), new Vector3(side, 0, 0));
                from = rear;
            }
            Along(from, Rear, Floor, Ceiling, Wall, side * wallX);
            Along(FirstRow + 0.2f, RowZ(Rows - 1) - 0.6f, Ceiling - 0.45f, Ceiling, Inner - BinIn, side * (BinIn + Inner) / 2);
        }
        for (int row = 0; row < Rows; row++)
        {
            float z = RowZ(row);
            foreach (int side in new[] { 1, -1 })
            {
                float x1 = (side > 0 ? SeatX[0] : -SeatX[^1]) + SeatWidth / 2;
                dk.Box(new Vector3(side * (AisleHalf + x1) / 2, Floor + BackHeight / 2, z - 0.3f), new Vector3(x1 - AisleHalf, BackHeight, 0.55f));
            }
            if (row % 2 == 0) { dk.Hold(0.3f, -(z - 0.5f)); dk.Hold(-0.3f, -(z - 0.5f)); }
        }
        foreach (var (from, to, side) in Blocks) Along(to, from, Floor, Ceiling, Inner - BlockIn, side * (Inner + BlockIn) / 2);
        return dk.Build(0, new Aabb(new Vector3(-Inner, Floor - 0.3f, Rear), new Vector3(Inner * 2, Ceiling - Floor + 0.3f, Front - Rear)));
    }

    /// <summary>Where the bins begin, from the middle: over the seats, clear of a standing head in the aisle.</summary>
    public float BinIn => Mathf.Max(0.62f, Inner - 0.9f);
}

public sealed partial class FleetMeshBuilder
{
    private static readonly Color Cream = new(0.88f, 0.87f, 0.83f), WallPaint = new(0.80f, 0.70f, 0.52f), CeilingPaint = new(1.0f, 0.90f, 0.62f), BinPaint = new(0.86f, 0.80f, 0.66f),
        Carpet = new(0.30f, 0.32f, 0.38f), Upholstery = new(0.30f, 0.37f, 0.50f), UpholsteryDark = new(0.20f, 0.22f, 0.27f);

    private float CabinFront => _t.Walkable ? FleetCabin.Of(_t).Front : 0f;

    private Color InnerColour(int row, float z) => row < _k.DoorFrom ? Hull : z > CabinFront ? Dark : _k.Levels[row] > FleetCabin.Of(_t).Ceiling - 0.5f ? CeilingPaint : WallPaint;

    private void Cabin(MeshScratch m)
    {
        var c = FleetCabin.Of(_t);
        float floor = c.Floor, ceiling = c.Ceiling;
        Vector3[] Plate(float z, float y0, float y1)
        {
            float w = Mathf.Max(0.1f, Mathf.Min(_k.InnerX(z, y0), _k.InnerX(z, y1)) - 0.01f);
            return [new(-w, y1, z), new(w, y1, z), new(w, y0, z), new(-w, y0, z)];
        }
        var zs = _k.Between(c.Rear, c.Front);
        m.Loft(zs.ConvertAll(z => Plate(z, floor - 0.12f, floor)), [Carpet, Hull, Hull, Hull], Hull);
        m.Loft(zs.ConvertAll(z => Plate(z, ceiling, ceiling + 0.05f)), Rep(CeilingPaint, 4), CeilingPaint);
        // the walls at both ends, the flight deck's with its shut door
        foreach (float z in new[] { c.Front, c.Rear })
        {
            foreach (int sg in new[] { 1, -1 }) Block(m, sg, z - 0.05f, z + 0.05f, 0f, floor, ceiling, WallPaint);
            if (z == c.Front) m.Box(new Vector3(0, floor + 0.95f, z - 0.06f), new Vector3(0.7f, 1.88f, 0.04f), Grey);
        }
        foreach (int sg in new[] { 1, -1 }) Block(m, sg, c.RowZ(c.Rows - 1) - 0.6f, c.FirstRow + 0.2f, c.BinIn, ceiling - 0.45f, ceiling - 0.012f, BinPaint);
        foreach (var (from, to, side) in c.Blocks)
        {
            Block(m, side, from, to, FleetCabin.BlockIn, floor, floor + 1.95f, Cream);
            m.Box(new Vector3(side * (FleetCabin.BlockIn - 0.01f), floor + 0.95f, (from + to) / 2), new Vector3(0.02f, 1.75f, 0.8f * (to - from)), Grey);
        }
        foreach (var (x, wall, way) in c.JumpSeats)
        {
            m.Box(new Vector3(x, floor + 0.42f, wall + way * 0.23f), new Vector3(0.42f, 0.07f, 0.40f), UpholsteryDark);
            m.Box(new Vector3(x, floor + 0.86f, wall + way * 0.03f), new Vector3(0.42f, 0.66f, 0.05f), UpholsteryDark);
        }
        var (left, right) = _t.Abreast;
        for (int row = 0; row < c.Rows; row++)
        {
            float z = c.RowZ(row);
            foreach (float x in c.SeatX)
            {
                m.Box(new Vector3(x, floor + FleetCabin.SeatHeight - 0.06f, z - 0.225f), new Vector3(FleetCabin.SeatWidth, 0.12f, 0.45f), Upholstery);
                m.Box(new Vector3(x, floor + (FleetCabin.SeatHeight - 0.05f + FleetCabin.BackHeight) / 2, z - 0.5f), new Vector3(FleetCabin.SeatWidth, FleetCabin.BackHeight - FleetCabin.SeatHeight + 0.05f, 0.09f),
                    Upholstery, new Basis(Vector3.Right, -0.12f));
            }
            foreach (var (a, b) in new[] { (c.SeatX[0], c.SeatX[left - 1]), (c.SeatX[left], c.SeatX[left + right - 1]) })
                m.Box(new Vector3((a + b) / 2, floor + 0.17f, z - 0.225f), new Vector3((a - b + FleetCabin.SeatWidth) * 0.8f, 0.3f, 0.08f), UpholsteryDark);
        }
    }

    /// <summary>A prism along z from <paramref name="xIn"/> out to the cabin's wall.</summary>
    private void Block(MeshScratch m, int sg, float z0, float z1, float xIn, float y0, float y1, Color c)
    {
        float ym = (y0 + y1) / 2;
        m.Loft(_k.Between(z0, z1).ConvertAll(z =>
        {
            float X(float y) => Mathf.Max(xIn + 0.05f, _k.InnerX(z, y) - 0.015f);
            return new Vector3[] { new(sg * xIn, y0, z), new(sg * X(y0), y0, z), new(sg * X(ym), ym, z), new(sg * X(y1), y1, z), new(sg * xIn, y1, z) };
        }), Rep(c, 5), c);
    }

    /// <summary>A door that opens, its origin in its front edge: it moves out and forward (<see cref="FleetShape.DoorTurn"/>).</summary>
    private Piece DoorLeaf(int i)
    {
        var (z, sg) = _k.Door(i);
        float z0 = z - _t.DoorWidth / 2, z1 = z + _t.DoorWidth / 2;
        var pivot = new Vector3(_k.Out(z1, 0f, sg).X, _k.Floor, z1);
        var part = new AircraftPart(pivot, Basis.Identity);
        int n = _k.DoorTo - _k.DoorFrom + 2;
        Vector3[] Ring(float at)
        {
            var r = new Vector3[n * 2];
            for (int j = 0; j < n; j++) (r[j], r[n * 2 - 1 - j]) = (_k.Out(at, _k.H[_k.DoorFrom + j], sg), _k.In(at, _k.H[_k.DoorFrom + j], sg));
            return r;
        }
        var edges = new Color[n * 2];
        for (int j = 0; j < edges.Length; j++) edges[j] = j < n ? RowColour(Mathf.Min(_k.DoorFrom + j, _k.DoorTo)) : Cream;
        part.Loft([Ring(z0), Ring(z1)], edges, _body, band: true);
        DoorWindow(part.P, part.S, z, sg);
        return Of($"Door{i}", part, pivot, Basis.Identity);
    }
}
