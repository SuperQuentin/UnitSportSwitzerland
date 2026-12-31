using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

/// <summary>The cabin to walk on: its deck, its seats, its crew.</summary>
public sealed partial class FleetCabin
{
    // ---- to walk on ---------------------------------------------------------------------------------------

    private const float Wall = 0.1f;
    private VehicleDeck? _deck;
    private SeatAnchor[]? _seats;

    public VehicleDeck Deck => _deck ??= BuildDeck();

    /// <summary>The pilots' two behind their shut door, then the cabin row by row from the left window.</summary>
    public SeatAnchor[] Seats => _seats ??= BuildSeats();

    /// <summary>Where one stands for a seat: the aisle beside its row.</summary>
    public Vector3? StandSpot(int i) => i < 0 || i >= Seats.Length ? null : new Vector3(i < 2 ? 0f : -AisleX, Floor + 0.05f, i < 2 ? -(Front - 0.5f) : Seats[i].Hip.Z);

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
            Along(FirstRow + 0.2f, RowZ(Rows - 1) - 0.6f, Ceiling - BinHeight, Ceiling, Inner - BinIn, side * (BinIn + Inner) / 2);
        }
        for (int row = 0; row < Rows; row++)
        {
            float z = RowZ(row);
            foreach (int side in new[] { 1, -1 })
            {
                float x0 = AisleX + side * AisleHalf, x1 = (side > 0 ? SeatX[0] : SeatX[^1]) + side * SeatWidth / 2;
                dk.Box(new Vector3((x0 + x1) / 2, Floor + BackHeight / 2, z - 0.3f), new Vector3(Mathf.Abs(x1 - x0), BackHeight, 0.55f));
            }
            if (row % 2 == 0) { dk.Hold(AisleX + 0.3f, -(z - 0.5f)); dk.Hold(AisleX - 0.3f, -(z - 0.5f)); }
        }
        foreach (var (from, to, side) in Blocks) Along(to, from, Floor, Ceiling, Inner - BlockIn, side * (Inner + BlockIn) / 2);
        return dk.Build(0, new Aabb(new Vector3(-Inner, Floor - 0.3f, Rear), new Vector3(Inner * 2, Ceiling - Floor + 0.3f, Front - Rear)));
    }
}

public sealed partial class FleetMeshBuilder
{
    // daylight fills the open cabin: what is over 0.8 here comes out plain white
    private static readonly Color Cream = new Color(0.66f, 0.65f, 0.62f).InCabin(), WallPaint = new Color(0.64f, 0.60f, 0.52f).InCabin(), CeilingPaint = new Color(0.60f, 0.59f, 0.56f).InCabin(), BinPaint = new Color(0.70f, 0.69f, 0.66f).InCabin(),
        BinLine = new Color(0.36f, 0.36f, 0.37f).InCabin(), Carpet = new Color(0.27f, 0.28f, 0.33f).InCabin(), Upholstery = new Color(0.30f, 0.37f, 0.50f).InCabin(), SeatBack = new Color(0.22f, 0.28f, 0.40f).InCabin(), UpholsteryDark = new Color(0.12f, 0.13f, 0.17f).InCabin(),
        HeadCover = new Color(0.66f, 0.68f, 0.70f).InCabin(), Door = new Color(0.46f, 0.48f, 0.52f).InCabin(), LightStrip = new(1f, 0.97f, 0.88f, 1f - (int)Finish.Lamp / 255f);

    /// <summary>What lies on a face stands out this far: nearer, the two flicker (<c>--zfightcheck</c>).</summary>
    private const float Proud = 0.014f;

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
            if (z == c.Front) m.Box(new Vector3(0, floor + 0.95f, z - 0.06f), new Vector3(0.7f, 1.88f, 0.04f), Door);
        }
        foreach (int sg in new[] { 1, -1 }) Block(m, sg, c.RowZ(c.Rows - 1) - 0.6f, c.FirstRow + 0.2f, c.BinIn, ceiling - FleetCabin.BinHeight, ceiling - 0.012f, BinPaint);
        Bins(m, c);
        foreach (var (from, to, side) in c.Blocks)
        {
            Block(m, side, from, to, FleetCabin.BlockIn, floor, floor + 1.95f, Cream);
            m.Box(new Vector3(side * (FleetCabin.BlockIn - 0.01f), floor + 0.95f, (from + to) / 2), new Vector3(0.02f, 1.75f, 0.8f * (to - from)), Door);
        }
        foreach (var (x, wall, way) in c.JumpSeats)
        {
            m.Box(new Vector3(x, floor + 0.42f, wall + way * 0.23f), new Vector3(0.42f, 0.07f, 0.40f), UpholsteryDark);
            m.Box(new Vector3(x, floor + 0.86f, wall + way * 0.03f), new Vector3(0.42f, 0.66f, 0.05f), UpholsteryDark);
        }
        var (left, right) = _t.Abreast;
        float back = FleetCabin.BackHeight - FleetCabin.SeatHeight + 0.05f;
        var lean = new Basis(Vector3.Right, -0.12f);
        for (int row = 0; row < c.Rows; row++)
        {
            float z = c.RowZ(row);
            foreach (float x in c.SeatX)
            {
                m.Box(new Vector3(x, floor + FleetCabin.SeatHeight - 0.06f, z - 0.225f), new Vector3(FleetCabin.SeatWidth - 0.03f, 0.12f, 0.45f), Upholstery);
                m.Box(At(x, 0f), new Vector3(FleetCabin.SeatWidth - 0.05f, back, 0.09f), SeatBack, lean);
                // the cover over the head's end, seen from the front, from behind and over the rows
                m.Box(At(x, back / 2 + Proud - 0.09f), new Vector3(0.27f, 0.18f, 0.09f + Proud * 2), HeadCover, lean);
            }
            Vector3 At(float x, float up) => new Vector3(x, floor + (FleetCabin.SeatHeight - 0.05f + FleetCabin.BackHeight) / 2, z - 0.5f) + lean * new Vector3(0, up, 0);
            foreach (var (a, b) in new[] { (c.SeatX[0], c.SeatX[left - 1]), (c.SeatX[left], c.SeatX[left + right - 1]) })
            {
                // the dark between two backs: one thin board through the whole side
                m.Box(At((a + b) / 2, -0.06f), new Vector3(a - b + 0.1f, back - 0.12f, 0.03f), UpholsteryDark, lean);
                m.Box(new Vector3((a + b) / 2, floor + 0.17f, z - 0.225f), new Vector3((a - b + FleetCabin.SeatWidth) * 0.8f, 0.3f, 0.08f), UpholsteryDark);
            }
        }
    }

    /// <summary>What one sees of the bins from the aisle: their lower edge, a door over every second row, the rows' numbers, and the strip of light beside them.</summary>
    private static void Bins(MeshScratch m, FleetCabin c)
    {
        float rear = c.RowZ(c.Rows - 1) - 0.6f, front = c.FirstRow + 0.2f, low = c.Ceiling - FleetCabin.BinHeight;
        foreach (int sg in new[] { 1, -1 })
        {
            float x = sg * (c.BinIn - Proud);
            void Mark(float z0, float z1, float y0, float y1) => m.Face([new(x, y0, z0), new(x, y1, z0), new(x, y1, z1), new(x, y0, z1)], new Vector3(-sg, 0, 0), BinLine);
            Mark(rear, front, low + 0.11f, low + 0.125f);
            for (int row = 0; row <= c.Rows; row += 2)
                if (c.RowZ(row) + 0.1f is var z && z > rear + 0.1f) Mark(z - 0.008f, z + 0.008f, low + 0.125f, c.Ceiling - 0.03f);
            float y = c.Ceiling - Proud, x0 = sg * (c.BinIn - 0.16f), x1 = sg * (c.BinIn - 0.08f);
            m.Face([new(x0, y, rear), new(x1, y, rear), new(x1, y, front), new(x0, y, front)], Vector3.Down, LightStrip);
            for (int row = 0; row < c.Rows; row++) Number(row + 1, c.RowZ(row) - 0.3f);

            // seven strokes a figure, one reads them looking at the bins: the first figure is at the left
            void Number(int n, float middle)
            {
                string s = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                const float w = 0.046f, h = 0.034f, t = 0.014f, step = 0.066f;
                float bottom = low + 0.012f;
                for (int i = 0; i < s.Length; i++)
                {
                    float at = (i - (s.Length - 1) / 2f) * step;
                    int on = Strokes[s[i] - '0'];
                    void Stroke(int bit, float a, float b, float y0, float y1)
                    {
                        if ((on >> bit & 1) != 0) Mark(middle + sg * (at + a), middle + sg * (at + b), bottom + y0, bottom + y1);
                    }
                    for (int k = 0; k < 3; k++) Stroke(k, -w / 2, w / 2, k * h, k * h + t);
                    for (int k = 0; k < 2; k++)
                    {
                        // (with no middle stroke the upper one goes on from the lower)
                        float from = k * h + (k == 1 && (on & 2) == 0 ? 0 : t);
                        Stroke(3 + k, -w / 2, -w / 2 + t, from, (k + 1) * h);
                        Stroke(5 + k, w / 2 - t, w / 2, from, (k + 1) * h);
                    }
                }
            }
        }
    }

    /// <summary>The strokes of 0 to 9: bottom, middle, top, left low and high, right low and high.</summary>
    private static readonly int[] Strokes = [0b1111101, 0b1100000, 0b1001111, 0b1100111, 0b1110010, 0b0110111, 0b0111111, 0b1100100, 0b1111111, 0b1110111];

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
