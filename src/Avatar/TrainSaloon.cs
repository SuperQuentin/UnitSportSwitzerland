using Godot;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// The hollow saloon of a unit car or a coach (#2135), built from its <see cref="SaloonLayout"/> so the model, the deck you
/// walk on (<see cref="VehicleDeck"/>) and the seats (<see cref="SeatAnchor"/>) share every number: walls lofted in the
/// livery's bands with holes at the doors, the window band as pillars and panes you see through, the roof over a ceiling,
/// the floor, end walls with the gangway's passage, the half bellows outside it (a frame, open in the middle), seats in bays
/// of facing rows, poles at the vestibules. Authored as <see cref="TrainMeshBuilder"/> is: +Z the vehicle's front, origin at
/// the rail head under its pivots' middle, z = the pivots' middle less the station. Built once per vehicle.
/// </summary>
public static class TrainSaloon
{
    private static readonly Color Lining = new(0.86f, 0.86f, 0.83f);
    private static readonly Color Ceiling = new(0.93f, 0.93f, 0.91f);
    private static readonly Color FloorColour = new(0.33f, 0.34f, 0.37f);
    private static readonly Color Jamb = new(0.2f, 0.2f, 0.22f);
    private static readonly Color Rubber = new(0.08f, 0.08f, 0.09f);
    private static readonly Color Plate = new(0.3f, 0.31f, 0.33f);
    private static readonly Color SeatBlue = new(0.16f, 0.24f, 0.42f);
    private static readonly Color SeatRed = new(0.62f, 0.12f, 0.14f);
    private static readonly Color SeatFrame = new(0.55f, 0.56f, 0.58f);
    private static readonly Color Headrest = new(0.85f, 0.85f, 0.82f);
    private static readonly Color Pole = new(0.86f, 0.86f, 0.88f);
    private static readonly Color Light = new(1f, 0.98f, 0.9f);
    private static readonly Color Rack = new(0.6f, 0.61f, 0.63f);
    private static readonly Color DoorPanel = new(0.42f, 0.43f, 0.46f);
    private static readonly Color Glass = new(0.22f, 0.3f, 0.38f, 0.45f);

    /// <summary>A window pillar's length along the side, and the glass between two (m).</summary>
    private const float Pillar = 0.12f;

    /// <summary>The door steps' foot below the rail head (m): buried in the ballast, never a lip to walk up against.</summary>
    public const float StepFoot = -0.45f;

    private static float Cg(RailVehicleSpec v) => (v.PivotFront + v.PivotRear) * 0.5f;
    private static float Z(SaloonLayout l, float at) => Cg(l.Spec) - at;

    /// <summary>The doors' openings as station ranges.</summary>
    private static List<(float, float)> DoorCuts(SaloonLayout l) =>
        l.Spec.Doors.Select(d => (d.At - d.Width * 0.5f, d.At + d.Width * 0.5f)).OrderBy(c => c.Item1).ToList();

    /// <summary>The runs of [<paramref name="from"/>, <paramref name="to"/>] between the cuts.</summary>
    private static List<(float A, float B)> Runs(float from, float to, List<(float, float)> cuts)
    {
        var runs = new List<(float, float)>();
        float at = from;
        foreach (var (c0, c1) in cuts)
        {
            if (c1 <= at) continue;
            if (c0 > at) runs.Add((at, Mathf.Min(c0, to)));
            at = Mathf.Max(at, c1);
            if (at >= to) return runs;
        }
        if (at < to) runs.Add((at, to));
        return runs;
    }

    /// <summary>A profile (x, y) at authored z.</summary>
    private static Vector3[] At(float z, Vector2[] profile) => profile.Select(p => new Vector3(p.X, p.Y, z)).ToArray();

    /// <summary>A closed loft of one convex profile between two stations.</summary>
    private static void Piece(MeshScratch m, SaloonLayout l, float a, float b, Vector2[] profile, Color[] colours, Color cap)
    {
        if (b - a < 0.01f) return;
        m.Loft([At(Z(l, b), profile), At(Z(l, a), profile)], colours, cap);
    }

    // ---- the model ---------------------------------------------------------------------------

    /// <summary>
    /// The shell (into <paramref name="body"/>, drawn to the near range) and the furniture (into <paramref name="inside"/>,
    /// drawn nearer): what replaces the solid loft of a vehicle people walk about in.
    /// </summary>
    public static void Build(MeshScratch body, MeshScratch inside, SaloonLayout l)
    {
        var v = l.Spec;
        var livery = v.Livery;
        var (foot, belt, winLow, winHigh, shoulder) = TrainInterior.Bands(v);
        float h = l.Half, t = TrainInterior.Wall, floor = l.Floor;
        float f22 = foot + 0.22f, under = Mathf.Min(f22, floor);
        var cuts = DoorCuts(l);
        var runs = Runs(l.From, l.To, cuts);
        float skirtTop = f22 > floor + 0.005f ? f22 : floor;

        // under the floor: the solebars and the skirt, the floor's top
        var sideLow = f22 > floor + 0.005f ? livery.Skirt : livery.Body;
        Piece(body, l, l.From, l.To,
            [new(-(h - 0.06f), foot), new(h - 0.06f, foot), new(h, under), new(h, floor), new(-h, floor), new(-h, under)],
            [livery.Skirt, livery.Skirt, sideLow, FloorColour, sideLow, livery.Skirt], livery.Skirt);

        foreach (float s in new[] { 1f, -1f })
        {
            // the walls below the windows, cut at the doors: the skirt (a low floor's), the body, the belt band; lined inside
            var low = new List<Vector2> { new(s * h, floor - 0.02f) };
            var lowColours = new List<Color>();
            if (skirtTop > floor) { low.Add(new(s * h, skirtTop)); lowColours.Add(livery.Skirt); }
            low.Add(new(s * h, belt)); lowColours.Add(livery.Body);
            low.Add(new(s * h, winLow)); lowColours.Add(livery.Band);
            low.Add(new(s * (h - t), winLow)); lowColours.Add(Lining);
            low.Add(new(s * (h - t), floor - 0.02f)); lowColours.Add(Lining);
            lowColours.Add(FloorColour);
            var lowProfile = low.ToArray();
            var lowCols = lowColours.ToArray();
            foreach (var (a, b) in runs) Piece(body, l, a, b, lowProfile, lowCols, Jamb);
            // over the windows to the shoulder, uncut (the doors' tops are the windows')
            Piece(body, l, l.From, l.To, [new(s * h, winHigh), new(s * (h - 0.03f), shoulder), new(s * (h - 0.03f - t), shoulder), new(s * (h - t), winHigh)],
                [livery.Body, livery.Body, Lining, Jamb], livery.Body);
            // the window band: pillars at each end of every run and between the panes
            Windows(body, l, runs, s, winLow, winHigh, livery.Window);
        }
        // the roof over the ceiling
        Piece(body, l, l.From, l.To,
            [new(h - 0.03f, l.Ceiling), new(h - 0.03f, shoulder), new(h * 0.62f, v.Roof), new(-h * 0.62f, v.Roof), new(-(h - 0.03f), shoulder), new(-(h - 0.03f), l.Ceiling)],
            [livery.Body, livery.Roof, livery.Roof, livery.Roof, livery.Body, Ceiling], livery.Roof);

        // the ends: a cab's bulkhead below its raised floor (the cab builds the rest), or the end wall with its passage
        for (int end = 0; end < 2; end++)
        {
            bool cab = end == 0 ? v.CabFront : v.CabRear;
            float e = end == 0 ? l.From : l.To;
            float into = end == 0 ? 1f : -1f;
            if (cab)
            {
                float cabFloor = Mathf.Max(floor, v.Kind == RailVehicleKind.UnitCar ? 1.15f : floor);
                if (cabFloor > floor + 0.01f)
                    Across(body, l, e - into * 0.06f, e, floor, cabFloor + 0.02f, 2f * (h - t), 0f, Lining);
                // the door into the cab, shut to riders: the driver's
                Across(inside, l, e, e + into * 0.02f, floor, floor + 1.95f, 0.72f, 0.55f, DoorPanel);
                Across(inside, l, e + into * 0.02f, e + into * 0.035f, floor + 0.95f, floor + 1.0f, 0.12f, 0.3f, SeatFrame);
                continue;
            }
            EndWall(body, l, e, into);
        }
        // the seats, the poles, the luggage racks and the lights
        foreach (var seat in l.Seats) SeatMesh(inside, l, seat, v.Kind == RailVehicleKind.Coach);
        foreach (var pole in l.Poles)
            inside.Tube(new Vector3(pole.X, floor, Z(l, pole.At)), new Vector3(pole.X, l.Ceiling, Z(l, pole.At)), 0.02f, Pole, 6);
        foreach (var (a, b) in Runs(l.From + 0.3f, l.To - 0.3f, cuts.Select(c => (c.Item1 - 0.4f, c.Item2 + 0.4f)).ToList()))
            foreach (float s in new[] { 1f, -1f })
            {
                if (v.Kind == RailVehicleKind.Coach)
                    Along(inside, l, a, b, winHigh + 0.12f, winHigh + 0.15f, 0.38f, s * (l.Inner - 0.2f), Rack);
                Along(inside, l, a, b, l.Ceiling - 0.02f, l.Ceiling - 0.005f, 0.14f, s * 0.42f, Light);
            }
    }

    /// <summary>The window band of one side: a pillar at each end of every run and between its panes; glass in the outer plane.</summary>
    private static void Windows(MeshScratch m, SaloonLayout l, List<(float A, float B)> runs, float s, float y0, float y1, Color frame)
    {
        float h = l.Half, t = TrainInterior.Wall;
        float window = l.Spec.Kind == RailVehicleKind.Coach ? 1.25f : 1.45f;
        foreach (var (a, b) in runs)
        {
            float span = b - a;
            if (span < Pillar * 2f + 0.25f) { Along(m, l, a, b, y0, y1, t, s * (h - t * 0.5f), frame); continue; }
            int panes = Mathf.Max(1, Mathf.RoundToInt((span - Pillar) / (window + Pillar)));
            float glass = (span - Pillar * (panes + 1)) / panes;
            for (int i = 0; i <= panes; i++)
            {
                float p0 = a + i * (glass + Pillar);
                Along(m, l, p0, p0 + Pillar, y0, y1, t, s * (h - t * 0.5f), frame);
                if (i == panes) continue;
                float z0 = Z(l, p0 + Pillar), z1 = Z(l, p0 + Pillar + glass);
                float x = s * (h - 0.01f);
                m.Pane([new Vector3(x, y0, z0), new Vector3(x, y0, z1), new Vector3(x, y1, z1), new Vector3(x, y1, z0)], Glass);
            }
        }
    }

    /// <summary>An end wall at station <paramref name="e"/> (the saloon on its <paramref name="into"/> side) with the gangway's passage through it.</summary>
    private static void EndWall(MeshScratch m, SaloonLayout l, float e, float into)
    {
        float inner = l.Inner, pw = l.PassageWidth * 0.5f;
        float side = inner - pw;
        foreach (float s in new[] { 1f, -1f })
            Across(m, l, e, e + into * 0.06f, l.Floor, l.Ceiling, side, s * (pw + side * 0.5f), Lining);
        Across(m, l, e, e + into * 0.06f, l.PassageTop, l.Ceiling, 2f * pw, 0f, Lining);
        // the passage's frame, dark
        foreach (float s in new[] { 1f, -1f })
            Across(m, l, e + into * 0.06f, e + into * 0.08f, l.Floor, l.PassageTop, 0.05f, s * (pw + 0.025f), Jamb);
    }

    /// <summary>
    /// A gangway's half bellows outside an end of the body (#2135): a frame round the passage, as deep as from the body to the
    /// joint, open in the middle so the way through is clear; its floor plate. The old solid block, hollowed.
    /// </summary>
    public static void Bellows(MeshScratch m, SaloonLayout l, int end, float depth, float outerWidth, float outerTop)
    {
        float e = end == 0 ? l.BodyFront : l.BodyRear;
        float outward = end == 0 ? -1f : 1f;
        float a = Mathf.Min(e, e + outward * depth), b = Mathf.Max(e, e + outward * depth);
        float pw = l.PassageWidth * 0.5f, ow = outerWidth * 0.5f;
        foreach (float s in new[] { 1f, -1f })
            Along(m, l, a, b, l.Floor, outerTop, ow - pw, s * (pw + (ow - pw) * 0.5f), Rubber);
        Along(m, l, a, b, l.PassageTop, outerTop, 2f * pw, 0f, Rubber);
        Along(m, l, a, b, l.Floor - 0.06f, l.Floor, 2f * pw, 0f, Plate);
    }

    /// <summary>The door shutting an end's passage where nothing walkable is coupled there (a coach behind the loco): its own mesh.</summary>
    public static ArrayMesh Gangway(SaloonLayout l, int end)
    {
        var m = new MeshScratch();
        float e = end == 0 ? l.BodyFront : l.BodyRear;
        float outward = end == 0 ? -1f : 1f;
        float y0 = l.Floor, y1 = l.PassageTop;
        Along(m, l, Mathf.Min(e, e + outward * 0.04f), Mathf.Max(e, e + outward * 0.04f), y0, y1, l.PassageWidth, 0f, DoorPanel);
        // its window and handle, toward the saloon and outward alike
        float z = Z(l, e + outward * 0.02f);
        foreach (float f in new[] { -1f, 1f })
        {
            float zz = z - f * 0.022f;
            m.Pane([new Vector3(-0.22f, y0 + 1.25f, zz), new Vector3(0.22f, y0 + 1.25f, zz), new Vector3(0.22f, y0 + 1.75f, zz), new Vector3(-0.22f, y0 + 1.75f, zz)], Glass);
        }
        Along(m, l, Mathf.Min(e, e + outward * 0.06f), Mathf.Max(e, e + outward * 0.06f), y0 + 0.95f, y0 + 1.0f, 0.14f, l.PassageWidth * 0.5f - 0.15f, SeatFrame);
        return m.Build();
    }

    /// <summary>One seat facing forward or back: the cushion on its frame, the back leaning away from the hip, a headrest.</summary>
    private static void SeatMesh(MeshScratch m, SaloonLayout l, SaloonSeat seat, bool coach)
    {
        // authored: +Z is the vehicle's front, so a seat facing forward has its back toward -Z (a larger station)
        float f = seat.FacingBack ? -1f : 1f;
        var hip = new Vector3(seat.X, l.HipY, Z(l, seat.At));
        float r = SaloonLayout.Recline;
        var back = new Vector3(0, Mathf.Cos(r), -f * Mathf.Sin(r));
        var tilt = new Basis(Vector3.Right, -f * r);
        float cushion = hip.Y - 0.08f;
        var colour = coach ? SeatBlue : seat.Window ? SeatBlue : SeatRed;
        m.Box(new Vector3(hip.X, cushion - 0.04f, hip.Z + f * 0.12f), new Vector3(0.44f, 0.09f, 0.46f), colour);
        m.Box(new Vector3(hip.X, (cushion - 0.08f + l.Floor) * 0.5f, hip.Z + f * 0.1f), new Vector3(0.06f, cushion - 0.08f - l.Floor, 0.3f), SeatFrame);
        const float height = 0.68f;
        m.Box(hip + back * (height * 0.5f) - new Vector3(0, 0, f * 0.14f), new Vector3(0.44f, height, 0.08f), colour, tilt);
        m.Box(hip + back * (height + 0.06f) - new Vector3(0, 0, f * 0.16f), new Vector3(0.4f, 0.13f, 0.06f), Headrest, tilt);
    }

    private static void Along(MeshScratch m, SaloonLayout l, float a, float b, float y0, float y1, float width, float x, Color colour)
    {
        if (Mathf.Abs(b - a) < 0.005f || y1 - y0 < 0.005f) return;
        m.Box(new Vector3(x, (y0 + y1) * 0.5f, Z(l, (a + b) * 0.5f)), new Vector3(width, y1 - y0, Mathf.Abs(b - a)), colour);
    }

    private static void Across(MeshScratch m, SaloonLayout l, float a, float b, float y0, float y1, float width, float x, Color colour) =>
        Along(m, l, Mathf.Min(a, b), Mathf.Max(a, b), y0, y1, width, x, colour);

    // ---- the deck -----------------------------------------------------------------------------

    private static readonly Dictionary<(string, bool, bool), VehicleDeck> _decks = new();
    private static readonly Dictionary<string, (SeatAnchor[], Vector3[])> _seats = new();

    /// <summary><see cref="Deck"/>, built once per vehicle and gangways.</summary>
    public static VehicleDeck DeckOf(SaloonLayout l, bool frontOpen, bool rearOpen)
    {
        var key = (l.Spec.Name, frontOpen, rearOpen);
        return _decks.TryGetValue(key, out var d) ? d : _decks[key] = Deck(l, frontOpen, rearOpen);
    }

    /// <summary><see cref="Seats"/>, built once per vehicle.</summary>
    public static (SeatAnchor[] Seats, Vector3[] Stand) SeatsOf(SaloonLayout l) =>
        _seats.TryGetValue(l.Spec.Name, out var s) ? s : _seats[l.Spec.Name] = Seats(l);

    /// <summary>
    /// What a walker collides with in this vehicle, in its own frame (<see cref="TrainCarRig.Content"/>'s, section 0): the
    /// floor, ceiling and the skirt under the floor, the walls with the doors' holes (a leaf while they are shut, a step down
    /// to the ballast while open), the cab shut to riders, the end walls with their passage and, where
    /// <paramref name="frontOpen"/> / <paramref name="rearOpen"/>, the gangway on to the joint and past it to the neighbour's
    /// (its floor, walls and roof); the seats as blocks, the poles; aboard from the cab's bulkhead or the end wall to the far
    /// end, into the gangway to 0.3 m past the joint, so two cars' decks overlap there and a walker passes from one to the
    /// other without a jump.
    /// </summary>
    public static VehicleDeck Deck(SaloonLayout l, bool frontOpen, bool rearOpen)
    {
        var v = l.Spec;
        float h = l.Half, t = TrainInterior.Wall, floor = l.Floor, cg = Cg(v);
        var dk = new DeckBuilder(cg);
        var cuts = DoorCuts(l);
        dk.Along(l.BodyFront, l.BodyRear, floor - 0.12f, floor, 2f * h);
        dk.Along(l.BodyFront, l.BodyRear, StepFoot, floor - 0.12f, 2f * h);
        dk.Along(l.BodyFront, l.BodyRear, l.Ceiling, l.Ceiling + 0.12f, 2f * h);
        foreach (float s in new[] { 1f, -1f })
        {
            float x = s * (h - t * 0.5f);
            foreach (var (a, b) in Runs(l.BodyFront, l.BodyRear, cuts)) dk.Along(a, b, floor - 0.12f, l.Ceiling + 0.12f, t, x);
            for (int i = 0; i < v.Doors.Length; i++)
            {
                var d = v.Doors[i];
                float a = d.At - d.Width * 0.5f, b = d.At + d.Width * 0.5f;
                dk.Along(a, b, l.WinHigh, l.Ceiling + 0.12f, t, x);
                // shut, the leaf; open, a step down to the ballast meeting the floor flush (the walk has no step-up), at most 37 deg
                dk.Along(a, b, floor, l.WinHigh, t, x, DeckPart.DoorShut, i);
                float drop = floor - StepFoot;
                float run = Mathf.Max(0.8f, drop / 0.75f);
                dk.RampAcross(d.At, s * (h + run), StepFoot, s * h, floor, d.Width - 0.06f, DeckPart.DoorStep, i);
            }
        }
        // a cab is the driver's: solid to riders from the rail head to the roof
        if (v.CabFront) dk.Along(l.BodyFront - 0.3f, l.From, StepFoot, v.Roof, 2f * h);
        if (v.CabRear) dk.Along(l.To, l.BodyRear + 0.3f, StepFoot, v.Roof, 2f * h);
        float frontAt = v.CabFront ? l.From + 0.06f : l.BodyFront + 0.08f;
        float rearAt = v.CabRear ? l.To - 0.06f : l.BodyRear - 0.08f;
        for (int end = 0; end < 2; end++)
        {
            if (end == 0 ? v.CabFront : v.CabRear) continue;
            bool open = end == 0 ? frontOpen : rearOpen;
            float e = end == 0 ? l.BodyFront : l.BodyRear;
            float into = end == 0 ? 1f : -1f;
            float a = Mathf.Min(e, e + into * 0.08f), b = Mathf.Max(e, e + into * 0.08f);
            if (!open) { dk.Along(a, b, floor, l.Ceiling, 2f * h); continue; }
            float pw = l.PassageWidth * 0.5f, side = l.Inner - pw;
            foreach (float s in new[] { 1f, -1f }) dk.Along(a, b, floor, l.Ceiling, side + t, s * (pw + (side + t) * 0.5f));
            dk.Along(a, b, l.PassageTop, l.Ceiling, 2f * pw);
            // the gangway to the joint and 0.3 m past it, over the neighbour's own
            float joint = l.JointAt[end] - into * 0.3f;
            float g0 = Mathf.Min(e, joint), g1 = Mathf.Max(e, joint);
            dk.Along(g0, g1, floor - 0.12f, floor, 2f * pw + 0.2f);
            foreach (float s in new[] { 1f, -1f }) dk.Along(g0, g1, floor, l.PassageTop, 0.1f, s * (pw + 0.05f));
            dk.Along(g0, g1, l.PassageTop, l.PassageTop + 0.1f, 2f * pw + 0.2f);
            if (end == 0) frontAt = joint; else rearAt = joint;
        }
        foreach (var seat in l.Seats)
        {
            float f = seat.FacingBack ? -1f : 1f;
            float top = l.HipY + 0.7f;
            dk.Box(new Vector3(seat.X, (floor + top) * 0.5f, cg - seat.At - f * 0.06f), new Vector3(0.44f, top - floor, 0.58f));
        }
        foreach (var pole in l.Poles)
        {
            dk.Box(new Vector3(pole.X, (floor + l.Ceiling) * 0.5f, cg - pole.At), new Vector3(0.05f, l.Ceiling - floor, 0.05f));
            dk.Hold(pole.X, pole.At);
        }
        var aboard = new Aabb(new Vector3(-l.Inner, floor - 0.3f, cg - rearAt), new Vector3(2f * l.Inner, l.Ceiling - floor + 0.3f, rearAt - frontAt));
        return dk.Build(0, aboard);
    }

    /// <summary>
    /// The passenger seats in the vehicle's own node frame (<see cref="TrainCarRig.Content"/>'s), section 0, in the layout's
    /// order, and where one stands to take each: in the aisle in front of it (its knee room), the window seat's a hand's
    /// breadth nearer the window than the aisle seat's, so the nearest is always the one meant.
    /// </summary>
    public static (SeatAnchor[] Seats, Vector3[] Stand) Seats(SaloonLayout l)
    {
        float cg = Cg(l.Spec);
        var seats = new SeatAnchor[l.Seats.Length];
        var stand = new Vector3[l.Seats.Length];
        for (int i = 0; i < seats.Length; i++)
        {
            var s = l.Seats[i];
            // node space turns authored x and z; a seat facing the vehicle's rear is turned half round
            seats[i] = new SeatAnchor(0, TrainMeshBuilder.Node(new Vector3(s.X, l.HipY, cg - s.At)), SaloonLayout.Recline, l.Floor)
            {
                Yaw = s.FacingBack ? Mathf.Pi : 0f,
            };
            float knee = s.FacingBack ? s.At + 0.45f : s.At - 0.45f;
            float x = Mathf.Sign(s.X) * Mathf.Min(l.AisleHalf - 0.05f, s.Window ? 0.26f : 0.1f);
            stand[i] = TrainMeshBuilder.Node(new Vector3(x, l.Floor + 0.05f, cg - knee));
        }
        return (seats, stand);
    }
}
