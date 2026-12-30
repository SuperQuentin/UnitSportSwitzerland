using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.People;

/// <summary>A place somebody stands at, and where they look there.</summary>
public sealed record CrowdSpot(int Id, int Level, Vector2 At, float Yaw)
{
    /// <summary>Taking it hides them (the toilets).</summary>
    public bool Hides { get; init; }
    /// <summary>For a seat: where one sits; <see cref="At"/> is the floor before it.</summary>
    public Vector2? Seat { get; init; }
    /// <summary>For a place at a belt: how far along the belt its bag is taken, metres.</summary>
    public float Along { get; init; }
}

/// <summary>A place to wait for who lands (#3251), looking at the way out of customs, with room before it for a party that is met.</summary>
/// <param name="Exit">The way out they go by together, of <see cref="CrowdPlaces.Exits"/>.</param>
public sealed record CrowdMeeting(CrowdSpot At, CrowdSpot[] Theirs, CrowdSpot[] Trolleys, int Exit);

public enum ServerKind : byte { Desk, BagDrop, Lane, Booth, EGate, Reader }

/// <summary>One who serves a line: a desk, a security lane, a booth.</summary>
public sealed class CrowdServer
{
    public required int Id { get; init; }
    public required ServerKind Kind { get; init; }
    public required TerminalAnchor Anchor { get; init; }
    /// <summary>The desk's number, from 1.</summary>
    public int Number { get; init; }
    public CrowdLine Line = null!;
    /// <summary>In the order they come from the front of their line to the way out: where they are served is <see cref="Served"/>.</summary>
    public required CrowdSpot[] Way { get; init; }
    public int Served { get; init; }
    public CrowdSpot Out => Way[^1];
}

/// <summary>A line of places, the front first.</summary>
public sealed class CrowdLine
{
    public required int Id { get; init; }
    public required int Level { get; init; }
    public CrowdSpot[] Slots = [];
    /// <summary>How many of them are between the tapes, where only the line walks.</summary>
    public int Taped;
    /// <summary>Where one enters between the tapes.</summary>
    public required CrowdSpot Mouth { get; init; }
    public readonly List<CrowdServer> Servers = [];
}

/// <summary>A gate as the crowd sees it.</summary>
public sealed class CrowdGate
{
    public required TerminalGate Gate { get; init; }
    public required CrowdLine Line { get; init; }
    public required CrowdSpot Door { get; init; }
    public required TerminalWalk.Flow Flow { get; init; }
    public required int FlowId { get; init; }
    public CrowdSpot[] Waits = [];
    /// <summary>The border stands between security and it.</summary>
    public bool Abroad;
    /// <summary>Whoever lands here passes the border.</summary>
    public bool ArrivesAbroad;
    /// <summary>Shops and rooms on the last part of the way there.</summary>
    public CrowdVisit[] Visits = [];
    public bool Reached, Leaves;
}

/// <summary>The cabin to another building as the crowd sees it (#2977).</summary>
public sealed class CrowdCabin
{
    public required TerminalPassage Way { get; init; }
    /// <summary>In the middle before its doors, and the flow there.</summary>
    public required CrowdSpot Front { get; init; }
    public required int FlowId { get; init; }
    /// <summary>In its doorway.</summary>
    public required CrowdSpot Sill { get; init; }
    /// <summary>Where one waits for it, and where one stands in it.</summary>
    public CrowdSpot[] Waits = [], Inside = [];
    public CrowdVisit[] Visits = [];
    public bool Reached, Leaves;
    /// <summary>As a gate's: beyond the border for who leaves, and for who comes.</summary>
    public bool Abroad, ArrivesAbroad;
}

/// <summary>A shop, a counter or a room somebody goes to, with the places taken in it.</summary>
public sealed record CrowdVisit(ZoneKind Kind, CrowdSpot[] Spots)
{
    /// <summary>The room, by the plan's zones; -1 for a counter.</summary>
    public int Zone { get; init; } = -1;
}

public sealed record CrowdBelt(int Number, TerminalAnchor Anchor, CrowdSpot[] Spots)
{
    /// <summary>
    /// The flow to it (#3196). Not an exit's: the ways of a gate and of a place at the belt may only meet beyond the customs' one-way door,
    /// and nobody walks back through that. -1: it has no places.
    /// </summary>
    public int FlowId { get; init; } = -1;
    /// <summary>Further back, for who finds every place at it taken: two flights share a belt in a busy hour.</summary>
    public CrowdSpot[] Behind { get; init; } = [];
    /// <summary>
    /// Clear of all that in the same hall, the nearest first: who finds no place there either waits here until one is free (#3490).
    /// </summary>
    public CrowdSpot[] Away { get; init; } = [];
    /// <summary>
    /// If the hall is small: before the door they come in by, and the flow to there. By the belt's own the ways of a gate and of a place
    /// beside the door may only meet behind it, where nobody walks back.
    /// </summary>
    public CrowdSpot[] Before { get; init; } = [];
    public int BeforeFlow { get; init; } = -1;
    private float R => Math.Min(Anchor.W, Anchor.D) / 2 - 0.5f;
    private float Half => (Math.Max(Anchor.W, Anchor.D) - Math.Min(Anchor.W, Anchor.D)) / 2;
    public float Round => 4 * Half + 2 * MathF.PI * R;
    public const float Speed = 0.45f, High = 0.43f;
    /// <summary>A bag's room along it, m; from the hood down on it, and a cart emptied, ms; who misses theirs as it first comes by, of a hundred (#3210).</summary>
    public const float Pitch = 0.9f;
    public const int DownMs = 1800, CartMs = 70000, Missed = 35;

    private Vector2 Out(float a, float b) => Anchor.Frame.Out(Anchor.W > Anchor.D ? new Vector2(b, -a) : new Vector2(a, b));

    /// <summary>A point of the belt and where it goes there, by the metres along it: down one side, round the end, back.</summary>
    public (Vector2 At, float Yaw) Point(float along)
    {
        float s = along % Round, straight = 2 * Half, arc = MathF.PI * R;
        if (s < 0) s += Round;
        Vector2 p, d;
        if (s < straight) (p, d) = (new Vector2(R, s - Half), new Vector2(0, 1));
        else if ((s -= straight) < arc) { float t = s / R; (p, d) = (new Vector2(R * PlanMath.Cos(t), Half + R * PlanMath.Sin(t)), new Vector2(-PlanMath.Sin(t), PlanMath.Cos(t))); }
        else if ((s -= arc) < straight) (p, d) = (new Vector2(-R, Half - s), new Vector2(0, -1));
        else { float t = MathF.PI + (s - straight) / R; (p, d) = (new Vector2(R * PlanMath.Cos(t), -Half + R * PlanMath.Sin(t)), new Vector2(-PlanMath.Sin(t), PlanMath.Cos(t))); }
        var at = Out(p.X, p.Y);
        return (at, Turn.Facing(Out(p.X + d.X, p.Y + d.Y) - at));
    }

    /// <summary>How far from there it runs as one piece: to the end of a straight, a short step round a bend.</summary>
    public float Next(float along)
    {
        const float step = 0.55f, end = 0.001f;
        float s = along % Round, straight = 2 * Half, arc = MathF.PI * R;
        if (s < 0) s += Round;
        if (s >= straight + arc) s -= straight + arc;
        return s < straight - end ? straight - s : Math.Min(step, Math.Max(end, straight + arc - s));
    }

    /// <summary>How far along the belt is nearest a point.</summary>
    public float Nearest(Vector2 world)
    {
        var l = Anchor.Frame.In(world);
        var (a, b) = Anchor.W > Anchor.D ? (-l.Y, l.X) : (l.X, l.Y);
        float straight = 2 * Half, arc = MathF.PI * R;
        if (Math.Abs(b) <= Half) return a > 0 ? b + Half : straight + arc + Half - b;
        if (b > 0) return straight + Math.Clamp(PlanMath.Atan2(b - Half, a), 0, MathF.PI) * R;
        return 2 * straight + arc + Math.Clamp(PlanMath.Atan2(-(b + Half), -a), 0, MathF.PI) * R;
    }

    /// <summary>Where bags come out of the hood, and where they lie on the belt first, metres along it.</summary>
    public (Vector2 Hatch, float Along) Mouth
    {
        get
        {
            float hz = Math.Min(1.4f, Half + 0.3f);
            return (Out(0, hz - 0.3f), Math.Min(2 * Half, Half + hz));
        }
    }
}

/// <summary>
/// A terminal's plan as a crowd uses it (#2609): the lines and who serves them, seats, shops, belts and doors, and the ways
/// between them. Worked out once a plan, on a worker; read by one thread at a time (<see cref="Way"/> keeps what it found).
/// </summary>
public sealed class CrowdPlaces
{
    /// <summary>From one in a line to the next, metres.</summary>
    public const float Pitch = 0.78f;
    private const int LongestLine = 34;

    public TerminalPlan Plan { get; }
    public TerminalWalk Walk { get; }
    public int Spots { get; private set; }

    public List<CrowdLine> Lines { get; } = [];
    public CrowdServer[] Desks { get; }
    public CrowdServer[] Lanes { get; }
    public CrowdServer[] BoothsOut { get; }
    public CrowdServer[] BoothsIn { get; }
    public List<CrowdServer> Servers { get; } = [];
    public CrowdGate[] Gates { get; }
    /// <summary>The cabins to other buildings, as the plan has them.</summary>
    public CrowdCabin[] Cabins { get; }
    /// <summary>A dock: its passengers come from the terminal they checked in at, and go there with their bags still to claim.</summary>
    public bool Away => Plan.Role == TerminalRole.Satellite && Cabins.Length > 0;
    public CrowdBelt[] Belts { get; }
    /// <summary>The doors to the street (a satellite's: to its passage), inside; the next one's place is outside before it.</summary>
    public (CrowdSpot In, CrowdSpot Out)[] Doors { get; }
    public (CrowdSpot In, CrowdSpot Out, int Flow)[] Exits { get; }
    public CrowdSpot[] Kiosks { get; }
    /// <summary>Where who keeps a shop or a counter for food stands: inside, across from its front.</summary>
    public List<CrowdSpot> Keepers { get; } = [];
    /// <summary>Before security, and between it and the border; in a hall of shops everything there.</summary>
    public CrowdVisit[] LandVisits { get; }
    public CrowdVisit[] MidVisits { get; }
    /// <summary>What lies on the way of who lands alone (<see cref="ZoneKind.WayOut"/>): nobody else gets back up from there.</summary>
    public CrowdVisit[] OutVisits { get; }
    public CrowdVisit[] Rentals { get; }
    /// <summary>The desks of the ticket offices: first who is served, then room for who came with them.</summary>
    public CrowdVisit[] Tickets { get; }
    /// <summary>The information desks (#3296), as the ticket offices' are: those on the way to a flight, and those of who lands.</summary>
    public CrowdVisit[] AsksOut { get; }
    public CrowdVisit[] AsksIn { get; } = [];
    /// <summary>Seats before security by floor, those near it first: nobody goes back down for one.</summary>
    public IReadOnlyDictionary<int, CrowdSpot[]> LandSeats { get; }
    public CrowdSpot[] MidSeats { get; }
    public CrowdSpot[] Trolleys { get; }
    /// <summary>Right out of customs; null where nobody comes out of one.</summary>
    public CrowdSpot? Landed { get; }
    /// <summary>Toilets, shops and food who lands passes on the way to the street.</summary>
    public CrowdVisit[] WayVisits { get; } = [];
    /// <summary>Where people wait for who lands, the nearest first.</summary>
    public CrowdMeeting[] Meetings { get; } = [];
    /// <summary>Desks and belts as the plan numbers them.</summary>
    public int DeskCount { get; }

    /// <summary>Floor near the end of a control's lines, by the flow there: for those the lines have no room for.</summary>
    public Dictionary<int, CrowdSpot[]> Holds { get; } = [];

    private readonly List<TerminalWalk.Flow?> _flows = [];
    private readonly Dictionary<(int Flow, int From, int To), List<TerminalWalk.WayPoint>?> _ways = [];
    /// <summary>The flows to behind the lines of the desks, of security and of the border.</summary>
    public int ToDesks { get; } = -1;
    public int ToSecurity { get; } = -1;
    public int ToBorderOut { get; } = -1;
    public int ToBorderIn { get; } = -1;

    /// <summary>The same for the second country's part of a terminal of two (#3027); null where there is none, and there itself.</summary>
    public CrowdPlaces? Other { get; }
    private readonly string? _land;
    /// <summary>Whether something in a zone is this part's own: the halls and all in them, but not the gates.</summary>
    public bool Mine(int zone) => Plan.Second == null || zone < 0 || Plan.Zones[zone].Land == _land;

    /// <summary>Whether a flight's passengers get to it from here, or from it to the street.</summary>
    public bool Serves(CrowdFlight f) => f.Cabin >= 0 ? f.Arrives ? Cabins[f.Cabin].Leaves : Cabins[f.Cabin].Reached : f.Arrives ? Gates[f.Gate].Leaves : Gates[f.Gate].Reached;

    public CrowdPlaces(TerminalPlan plan) : this(plan, null) { }

    private CrowdPlaces(TerminalPlan plan, string? land)
    {
        Plan = plan;
        _land = land;
        if (land == null && plan.Second is { } second) Other = new CrowdPlaces(plan, second.Country);
        IEnumerable<TerminalAnchor> All(AnchorKind kind) => plan.Of(kind).Where(a => Mine(a.Zone));
        Walk = new TerminalWalk(plan, lifts: false);
        // the controls are passed in line only
        foreach (var a in plan.Anchors)
            if (a.Kind is AnchorKind.Queue or AnchorKind.Lane or AnchorKind.PassportBooth or AnchorKind.EGate)
                Walk.Shut(a.Level, a.Frame, new Rect(-a.W / 2, -a.D / 2, a.W / 2, a.D / 2));

        Desks = [.. plan.Anchors.Where(a => a.Kind is AnchorKind.Desk or AnchorKind.BagDrop && Mine(a.Zone)).Select((a, i) => Desk(a, i + 1))];
        DeskCount = Desks.Length;
        InLines(Desks, "desks", 1.0f);
        Lanes = [.. All(AnchorKind.Lane).Select(Lane)];
        InLines(Lanes, "security", 1.0f);
        BoothsOut = Booths(ZoneKind.PassportOut);
        BoothsIn = Booths(ZoneKind.PassportIn);

        ToDesks = Tail(Desks);
        ToSecurity = Tail(Lanes);
        ToBorderOut = Tail(BoothsOut);
        ToBorderIn = Tail(BoothsIn);

        var streets = plan.Doors.Where(d => d.Kind == DoorKind.Entrance && Mine(d.From)).ToList();
        if (streets.Count == 0) streets = [.. plan.Doors.Where(d => d.Ref == "link")];
        Doors = [.. streets.Select(d => (Spot(d.Level, d.At - d.Out * 1.3f), Spot(d.Level, d.At + d.Out * 2.6f)))];
        var hall = plan.Doors.FirstOrDefault(d => d.Ref == "arrivals" && Mine(d.From));
        var from = hall?.At ?? (plan.Outline.Min + plan.Outline.Max) / 2;
        Exits = [.. Doors.OrderBy(d => (hall != null && d.Item1.Level != hall.Level ? 1000 : 0) + d.Item1.At.DistanceTo(from)).ThenBy(d => d.Item1.Id).Take(3)
            .Select(d => (d.Item1, d.Item2, Flow(d.Item1, lands: true)))];

        Kiosks = [.. All(AnchorKind.Kiosk).Select(a => Spot(a.Level, a.Frame.Out(new Vector2(0, a.D / 2 + 0.42f)), a.Yaw + MathF.PI)).Where(s => ToSecurity >= 0 && Reaches(ToSecurity, s))];
        var rooms = plan.Doors.Where(d => d.Kind == DoorKind.Room && d.To >= 0 && Mine(d.To) && !(d.From >= 0 && plan.Zones[d.From].Kind == ZoneKind.WayOut)).Select(d => Visit(d) with { Zone = d.To }).Where(v => v.Spots.Length > 0).ToList();
        // from the desks, and from the street for who has nothing to drop
        var lands = new[] { Desks.Length > 0 ? Desks[Desks.Length / 2].Way[0] : null, Doors.Select(d => d.In).FirstOrDefault(s => ToSecurity >= 0 && Reaches(ToSecurity, s)) }
            .OfType<CrowdSpot>().Where(s => ToSecurity >= 0).ToList();
        LandVisits = [.. rooms.Where(v => v.Kind is not (ZoneKind.CarRental or ZoneKind.Lounge) && lands.Any(s => Comes(ToSecurity, s, v.Spots[0])))];
        Rentals = [.. All(AnchorKind.RentalDesk).Select(a => new CrowdVisit(ZoneKind.CarRental, [Spot(a.Level, a.Frame.Out(new Vector2(0, a.D / 2 + 0.45f)), a.Yaw + MathF.PI)]))
            .Where(v => Exits.Any(e => Reaches(e.Flow, v.Spots[0])))];
        Tickets = [.. All(AnchorKind.TicketDesk).Select(Office).Where(v => ToSecurity >= 0 && Reaches(ToSecurity, v.Spots[0]))];
        var asked = All(AnchorKind.InfoDesk).Select(a => Office(a) with { Kind = ZoneKind.Circulation }).ToList();
        AsksOut = [.. asked.Where(v => ToSecurity >= 0 && Reaches(ToSecurity, v.Spots[0]))];
        AsksIn = [.. asked.Where(v => hall != null && v.Spots[0].Level == hall.Level && Exits.Any(e => Reaches(e.Flow, v.Spots[0])))];
        Trolleys = [.. All(AnchorKind.Trolleys).SelectMany(a => new[] { 1, -1 }.Select(s => (Side: s, At: a.Frame.Out(new Vector2(0, s * (a.D / 2 + 0.5f)))))
            .Where(s => Walk.Free(a.Level, s.At) && SameSide(a, s.At)).Select(s => Spot(a.Level, s.At, a.Yaw + (s.Side > 0 ? MathF.PI : 0))))];

        // (nobody waits for a flight in a room for prayer)
        var seats = plan.Of(AnchorKind.Seat).Where(a => Mine(a.Zone) && plan.Zones[a.Zone].Kind != ZoneKind.Prayer).Select(a => (a.Zone, Places: Seats(a))).ToList();
        LandSeats = Before(seats);
        if (hall != null)
        {
            foreach (float off in new[] { 1.2f, 0.8f, 1.7f, 2.3f })
                if (Walk.Free(hall.Level, hall.At + hall.Out * off)) { Landed = Spot(hall.Level, hall.At + hall.Out * off, Turn.Facing(hall.Out)); break; }
            if (Landed != null) { WayVisits = Passed(rooms, Landed); Meetings = Waiting(hall, Landed); }
        }
        var after = Lanes.Length > 0 ? Lanes[Lanes.Length / 2].Out : null;
        var home = after ?? (Doors.Length > 0 ? Doors[0].In : null);
        var beyond = BoothsOut.Length > 0 ? BoothsOut[BoothsOut.Length / 2].Out : null;
        var made = new Dictionary<int, CrowdGate>();
        Gates = [.. plan.Gates.Select((g, i) => Gate(g, seats, rooms, home, beyond))];
        Cabins = [.. plan.Stations.Select(s => Cabin(s, rooms, after, beyond))];
        if (plan.Role == TerminalRole.Satellite && Gates.Length == 0 && Cabins.Length > 0)
        {
            // a hall of shops: all of it is for who comes over
            var c = Cabins[0];
            MidVisits = [.. rooms.Where(v => Comes(c.FlowId, c.Front, v.Spots[0]))];
            MidSeats = [.. seats.SelectMany(s => s.Places).Where(s => Ways(c.FlowId, c.Front, s))];
        }
        else
        {
            MidVisits = ToBorderOut < 0 ? [] : [.. rooms.Where(v => after != null && Comes(ToBorderOut, after, v.Spots[0]))];
            MidSeats = after == null ? [] : [.. seats.SelectMany(s => s.Places).Where(s => s.Level == after.Level && s.At.DistanceTo(after.At) < 90)
                .Where(s => ToBorderOut >= 0 && Ways(ToBorderOut, after, s) || Gates.Any(g => !g.Abroad && g.Reached && Reaches(g.FlowId, s) && Way(g.FlowId, after, s) != null)
                    || Cabins.Any(c => c.Reached && Ways(c.FlowId, after, s))).Take(160)];
        }
        _from.Clear();
        // (numbered within the part, as the schedule's numbers are counted round there)
        Belts = [.. All(AnchorKind.Belt).Select((a, i) => (A: a, Number: int.TryParse(a.Ref, out int n) ? n : i + 1)).OrderBy(b => b.Number).Select((b, i) => Belt(b.A, plan.Second == null ? b.Number : i + 1))];
        // (once all belts have their own places: two stand close)
        for (int i = 0; i < Belts.Length; i++) Belts[i] = Belts[i] with { Behind = Behind(Belts[i]) };
        foreach (var its in Enumerable.Range(0, Belts.Length).Where(i => Belts[i].FlowId >= 0).GroupBy(i => Belts[i].Anchor.Zone).ToList()) WaitingPlaces([.. its]);
        // from a gate or a cabin by the way they leave: a cabin, the border, else the doors
        List<int> leaving = Away ? [Cabins[0].FlowId] : [.. Exits.Select(e => e.Flow).Prepend(ToBorderIn).Where(f => f >= 0)];
        List<CrowdSpot> come = [.. Gates.Select(g => g.Door), .. Away ? [] : Cabins.Select(c => c.Front)];
        OutVisits = [.. plan.Doors.Where(d => d.Kind == DoorKind.Room && d.To >= 0 && Mine(d.To) && d.From >= 0 && plan.Zones[d.From].Kind == ZoneKind.WayOut)
            .Select(d => Visit(d) with { Zone = d.To }).Where(v => v.Spots.Length > 0 && leaving.Exists(f => come.Exists(s => Comes(f, s, v.Spots[0]))))];
        _from.Clear();
    }

    // ---- places ---------------------------------------------------------------------------------------------------------

    private CrowdSpot Spot(int level, Vector2 at, float yaw = float.NaN) { _spots.Add((level, at)); return new(Spots++, level, at, yaw); }
    private readonly List<(int Level, Vector2 At)> _spots = [];
    private int[][] _beside = [];

    /// <summary>For each spot, those right beside it, whoever they are for.</summary>
    public int[][] Beside
    {
        get
        {
            if (_beside.Length == Spots) return _beside;
            var by = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < Spots; i++)
            {
                var k = Cell(i, 0, 0);
                if (!by.TryGetValue(k, out var l)) by[k] = l = [];
                l.Add(i);
            }
            var all = new int[Spots][];
            for (int i = 0; i < all.Length; i++)
            {
                var l = new List<int>();
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        if (by.TryGetValue(Cell(i, x, y), out var there)) foreach (int o in there) if (o != i && _spots[o].At.DistanceSquaredTo(_spots[i].At) < 1.7f * 1.7f) l.Add(o);
                l.Sort();
                all[i] = [.. l];
            }
            return _beside = all;

            (int, int, int) Cell(int i, int x, int y) => (_spots[i].Level, (int)MathF.Floor(_spots[i].At.X / 1.7f) + x, (int)MathF.Floor(_spots[i].At.Y / 1.7f) + y);
        }
    }
    private CrowdSpot Spot(TerminalAnchor a, float x, float z, float yaw) => Spot(a.Level, a.Frame.Out(new Vector2(x, z)), a.Yaw + yaw);

    private CrowdServer Made(CrowdServer s) { Servers.Add(s); return s; }

    private CrowdServer Desk(TerminalAnchor a, int nth)
    {
        float x = a.Kind == AnchorKind.BagDrop ? 0 : -0.12f;
        return Made(new CrowdServer
        {
            Id = Servers.Count, Kind = a.Kind == AnchorKind.BagDrop ? ServerKind.BagDrop : ServerKind.Desk, Anchor = a, Number = Plan.Second != null ? nth : int.TryParse(a.Ref, out int n) ? n : 0,
            Way = [Spot(a, x, a.D / 2 + 0.42f, MathF.PI)],
        });
    }

    private CrowdServer Lane(TerminalAnchor a)
    {
        float x = -a.W / 2 + 1.84f, arch = TerminalFootprint.ArchX(a), z = a.D / 2, near = Math.Min(0.9f, z - 0.6f);
        return Made(new CrowdServer
        {
            Id = Servers.Count, Kind = ServerKind.Lane, Anchor = a, Served = 1,
            Way = [Spot(a, x, -z - 0.4f, 0), Spot(a, x, -z + 1.1f, -MathF.PI / 2), Spot(a, arch, -near, 0), Spot(a, arch, near, 0), Spot(a, x, z - 1.1f, -MathF.PI / 2), Spot(a, x, z + 0.75f, 0)],
        });
    }

    private CrowdServer[] Booths(ZoneKind zone)
    {
        var l = Plan.Anchors.Where(a => a.Kind is AnchorKind.PassportBooth or AnchorKind.EGate && Mine(a.Zone) && Plan.Zones[a.Zone].Kind == zone).Select(a =>
        {
            bool gate = a.Kind == AnchorKind.EGate;
            float x = gate ? 0 : a.W / 2 - TerminalFootprint.ArchHalf, z = a.D / 2;
            return Made(new CrowdServer
            {
                Id = Servers.Count, Kind = gate ? ServerKind.EGate : ServerKind.Booth, Anchor = a, Served = 1,
                Way = [Spot(a, x, -z - 0.45f, 0), Spot(a, x, gate ? -0.35f : 0.1f, gate ? 0 : -MathF.PI / 2), Spot(a, x, z + 0.75f, 0)],
            });
        }).ToArray();
        InLines(l, "passport", 0.9f);
        return l;
    }

    /// <summary>Gives each server its line: a lane between the tapes before it, or a line straight back from it.</summary>
    private void InLines(CrowdServer[] servers, string queue, float gap)
    {
        var made = new Dictionary<(int, int), CrowdLine>();
        var queues = Plan.Anchors.Select((a, i) => (A: a, I: i)).Where(q => q.A.Kind == AnchorKind.Queue && q.A.Ref != null && q.A.Ref.StartsWith(queue, StringComparison.Ordinal)).ToList();
        // without tapes a control has one line for three of its booths, or they would run into each other
        int row = 0;
        CrowdLine? shared = null;
        foreach (var s in servers)
        {
            var front = s.Way[0];
            var q = queues.Where(q => q.A.Zone == s.Anchor.Zone && Math.Abs(q.A.Frame.In(front.At).X) < q.A.W / 2 + 3 && q.A.Frame.In(front.At).Y is var y && y > 0 && y < q.A.D / 2 + 4)   // (not the other side of an island)
                .OrderBy(q => Math.Max(0, Math.Abs(q.A.Frame.In(front.At).X) - q.A.W / 2)).ThenBy(q => q.I).FirstOrDefault();
            if (q.A == null)
            {
                // (a desk's front looks at its passengers, a control's the way they go)
                bool faces = s.Kind is ServerKind.Desk or ServerKind.BagDrop;
                if (!faces && row++ % 3 is var third && (third != 0 || shared != null && servers.Length - row + 1 < 2)) { s.Line = shared!; shared!.Servers.Add(s); continue; }
                var back = s.Anchor.Frame.AxisZ * (faces ? 1 : -1);
                var at = front.At + back * gap;
                var line = new CrowdLine { Id = Lines.Count, Level = front.Level, Mouth = Spot(front.Level, at, Turn.Facing(-back)) };
                Join(s, line, [at], back, 0);
                if (!faces) shared = line;
                continue;
            }
            var a = q.A;
            int lanes = Math.Max(1, (int)(a.W / 1.8f));
            float wide = a.W / lanes;
            int k = Math.Clamp((int)((a.Frame.In(front.At).X + a.W / 2) / wide), 0, lanes - 1);
            if (made.TryGetValue((q.I, k), out var had)) { s.Line = had; had.Servers.Add(s); continue; }
            float x = -a.W / 2 + (k + 0.5f) * wide;
            var slots = new List<Vector2>();
            for (float z = a.D / 2 - 0.3f; z > -a.D / 2 + 0.2f; z -= Pitch) slots.Add(a.Frame.Out(new Vector2(x, z)));
            var l = made[(q.I, k)] = new CrowdLine { Id = Lines.Count, Level = a.Level, Mouth = Spot(a, x, -a.D / 2 - 0.75f, 0) };
            Join(s, l, slots, -a.Frame.AxisZ, slots.Count);
        }
    }

    private void Join(CrowdServer s, CrowdLine line, List<Vector2> slots, Vector2 back, int taped)
    {
        s.Line = line;
        line.Servers.Add(s);
        Lines.Add(line);
        line.Taped = taped;
        Extend(line, slots, back);
    }

    private readonly List<(int Level, Vector2 At)> _taken = [];

    /// <summary>
    /// On over the free floor, straight as long as it goes, else turned the least it takes, never into another line; along a wall so near that it
    /// is touched only where there is no other way.
    /// </summary>
    private void Extend(CrowdLine line, List<Vector2> at, Vector2 back)
    {
        ReadOnlySpan<(float C, float S)> turns = [(1, 0), (0.7071068f, 0.7071068f), (0.7071068f, -0.7071068f), (0, 1), (0, -1)];
        int own = _taken.Count;
        foreach (var p in at) _taken.Add((line.Level, p));
        while (at.Count < LongestLine)
        {
            var last = at[^1];
            bool found = false;
            for (int turn = 0; turn < 2 * turns.Length; turn++)
            {
                var (c, s) = turns[turn % turns.Length];
                var d = new Vector2(back.X * c - back.Y * s, back.X * s + back.Y * c);
                var p = last + d * Pitch;
                if (turn < turns.Length && (Walk.ByWall(line.Level, p) || Walk.AtWall(line.Level, p)) || Walk.Walled(line.Level, last, p)) continue;
                if (at.Count > line.Taped && !Walk.Clear(line.Level, last, p) || !Walk.Free(line.Level, p) || Crowded(p, own)) continue;
                for (int i = 0; i < at.Count - 1; i++) if (at[i].DistanceTo(p) < Pitch * 0.95f) goto next;
                (back, found) = (d, true);
                at.Add(p);
                _taken.Add((line.Level, p));
                break;
                next:;
            }
            if (!found) break;
        }
        line.Slots = [.. at.Select((p, i) => Spot(line.Level, p, Turn.Facing(i == 0 ? line.Servers[0].Way[0].At - p : at[i - 1] - p)))];
        bool Crowded(Vector2 p, int before)
        {
            for (int i = 0; i < before; i++) if (_taken[i].Level == line.Level && _taken[i].At.DistanceTo(p) < 0.7f) return true;
            return false;
        }
    }

    /// <summary>The flow to behind the lines of a control; -1 when there is none.</summary>
    private int Tail(CrowdServer[] servers)
    {
        if (servers.Length == 0) return -1;
        var lines = servers.Select(s => s.Line).Distinct().ToList();
        var tail = lines[lines.Count / 2].Mouth;
        int flow = Flow(tail, lands: servers == BoothsIn);
        var spots = new List<CrowdSpot>();
        for (int j = -14; j <= 14; j++)
            for (int i = -14; i <= 14; i++)
            {
                var p = tail.At + new Vector2(i * 0.95f + (j & 1) * 0.4f, j * 0.95f);
                if (!Walk.Free(tail.Level, p) || Walk.AtWall(tail.Level, p) || _taken.Any(t => t.Level == tail.Level && t.At.DistanceTo(p) < 0.85f)) continue;
                var s = new CrowdSpot(0, tail.Level, p, 0);
                if (Reaches(flow, s) && Walk.ZoneIn(tail.Level, p) == Walk.ZoneIn(tail.Level, tail.At)) spots.Add(s);
            }
        Holds[flow] = [.. spots.OrderBy(s => (int)(s.At.DistanceTo(tail.At) * 8)).ThenBy(s => s.At.X).ThenBy(s => s.At.Y).Take(60).Select(s => Spot(s.Level, s.At, Turn.Facing(tail.At - s.At)))];
        return flow;
    }

    private int Flow(CrowdSpot to, bool lands = false) { _flows.Add(Walk.Into(to.Level, to.At, lands)); return _flows.Count - 1; }

    public bool Reaches(int flow, CrowdSpot s) => _flows[flow]!.Reaches(s.Level, s.At);

    private CrowdVisit Visit(TerminalDoor d)
    {
        var kind = Plan.Zones[d.To].Kind;
        var side = new Vector2(-d.Out.Y, d.Out.X);
        float into = Turn.Facing(d.Out);
        if (kind is ZoneKind.Toilets or ZoneKind.Prayer or ZoneKind.Lounge or ZoneKind.KidsArea or ZoneKind.Observation)
            return new CrowdVisit(kind, [.. Enumerable.Range(0, kind == ZoneKind.Toilets ? 8 : 5).Select(_ => Spot(d.Level, d.At + d.Out * 1.1f, into) with { Hides = true })]);
        if (kind is not (ZoneKind.Shop or ZoneKind.DutyFree or ZoneKind.Food)) return new CrowdVisit(kind, []);
        var spots = new List<CrowdSpot>();
        // inside the wide front, and before the window beside it
        int n = Math.Max(1, (int)((d.Width - 0.6f) / 1.3f));
        for (int i = 0; i < n; i++)
        {
            var p = d.At + d.Out * (0.75f + i % 2 * 0.45f) + side * ((i - (n - 1) / 2f) * 1.3f);
            if (Walk.Free(d.Level, p)) spots.Add(Spot(d.Level, p, into + (i % 3 - 1) * 0.5f));
        }
        foreach (int s in new[] { 1, -1 })
        {
            var p = d.At - d.Out * 0.8f + side * s * (d.Width / 2 + 0.5f);
            if (Walk.Free(d.Level, p) && !Walk.AtWall(d.Level, p) && Plan.ZoneAt(d.Level, p, false) == d.From) spots.Add(Spot(d.Level, p, into));
        }
        // one keeper a room, deeper in than its customers go
        for (float deep = 4; deep >= 2.2f; deep -= 0.3f)
        {
            var p = d.At + d.Out * deep;
            if (Keepers.Exists(k => k.Level == d.Level && Plan.ZoneAt(d.Level, k.At, false) == d.To)) break;
            if (!Walk.Free(d.Level, p) || Plan.ZoneAt(d.Level, p, false) != d.To) continue;
            Keepers.Add(new CrowdSpot(0, d.Level, p, Turn.Facing(-d.Out)));
            break;
        }
        return new CrowdVisit(kind, [.. spots]);
    }

    /// <summary>Before a ticket or an information desk: one who is served, and behind them on both sides those they travel with.</summary>
    private CrowdVisit Office(TerminalAnchor a)
    {
        var spots = new List<CrowdSpot> { Spot(a, 0, a.D / 2 + 0.45f, MathF.PI) };
        foreach (float x in new[] { 0.75f, -0.75f })
        {
            var at = a.Frame.Out(new Vector2(x, a.D / 2 + 1.15f));
            if (Walk.Free(a.Level, at) && !Walk.AtWall(a.Level, at) && Plan.ZoneAt(a.Level, at, false) == a.Zone) spots.Add(Spot(a.Level, at, a.Yaw + MathF.PI));
        }
        return new CrowdVisit(ZoneKind.TicketOffice, [.. spots]);
    }

    // ---- the arrivals hall (#3251) ---------------------------------------------------------------------------------------

    /// <summary>How much further than straight out a room may be for who lands, metres, and at most where none is as near.</summary>
    private const float Round = 70, RoundAtMost = 200;

    private CrowdVisit[] Passed(List<CrowdVisit> rooms, CrowdSpot landed)
    {
        var l = new List<(CrowdVisit Visit, int More)>();
        foreach (var v in rooms)
        {
            if (v.Kind is not (ZoneKind.Toilets or ZoneKind.Food or ZoneKind.Shop) || v.Spots[0].Level != landed.Level || v.Spots[0].At.DistanceTo(landed.At) > RoundAtMost) continue;
            float more = float.PositiveInfinity;
            foreach (var e in Exits)
                if (Reaches(e.Flow, v.Spots[0]) && Way(e.Flow, landed, v.Spots[0]) is { } there && Way(e.Flow, v.Spots[0], e.In) is { } on && Way(e.Flow, landed, e.In) is { } straight)
                    more = Math.Min(more, Length(there) + Length(on) - Length(straight));
            if (more < RoundAtMost) l.Add((v, (int)(more * 4)));
        }
        l = [.. l.OrderBy(v => v.More).ThenBy(v => v.Visit.Zone)];
        // those it passes; failing that of each kind the nearest
        var near = l.Where(v => v.More < Round * 4).Select(v => v.Visit).ToList();
        foreach (var kind in l.Select(v => v.Visit).GroupBy(v => v.Kind)) if (!near.Exists(v => v.Kind == kind.Key)) near.Add(kind.First());
        return [.. near];
    }

    /// <summary>Places before the door out of customs, off the ways from there to the street.</summary>
    private CrowdMeeting[] Waiting(TerminalDoor door, CrowdSpot landed)
    {
        const int most = 20;
        const float apart = 1.7f;
        var f = new Turn(door.At, Turn.Facing(door.Out));
        var ways = Exits.Select(e => Way(e.Flow, landed, e.In)).ToArray();
        float Off(Vector2 p)
        {
            float least = float.PositiveInfinity;
            float y = Plan.Levels[landed.Level].Y;
            foreach (var w in ways)
                for (int i = 1; i < (w?.Count ?? 0); i++)
                {
                    if (w![i].Y != y || w[i - 1].Y != y) continue;
                    var (a, d) = (w[i - 1].At, w[i].At - w[i - 1].At);
                    float t = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp((p - a).Dot(d) / d.LengthSquared(), 0, 1);
                    least = Math.Min(least, p.DistanceTo(a + d * t));
                }
            return least;
        }
        var had = _spots.Where(s => s.Level == landed.Level && s.At.DistanceTo(landed.At) < 25).Select(s => s.At).ToList();
        bool Room(Vector2 p, float off) => Walk.Free(landed.Level, p) && Walk.ZoneIn(landed.Level, p) == Walk.ZoneIn(landed.Level, landed.At) && Off(p) >= off && !Walk.Walled(landed.Level, landed.At, p);
        var at = new List<Vector2>();
        for (int j = 0; j < 7; j++)
            for (int i = -6; i <= 6; i++) at.Add(f.Out(new Vector2(i * apart + (j & 1) * apart / 2, 3.6f + j * apart)));
        var l = new List<CrowdMeeting>();
        foreach (var p in at.OrderBy(p => (int)(p.DistanceTo(landed.At) * 4)).ThenBy(p => (int)(f.In(p).X * 100)))
        {
            if (l.Count == most) break;
            if (!Room(p, 1.3f) || had.Exists(o => o.DistanceTo(p) < 0.9f)) continue;
            var to = (landed.At - p).Normalized();
            var side = new Vector2(-to.Y, to.X);
            var before = new[] { to * 0.95f + side * 0.38f, to * 0.95f - side * 0.38f, to * 0.4f + side * 0.85f, to * 0.4f - side * 0.85f, to * 1.6f, to * 1.5f + side * 0.75f, to * 1.5f - side * 0.75f }.Select(o => p + o).Where(o => Room(o, 0.7f)).ToList();
            if (before.Count < 2) continue;
            var wait = new CrowdSpot(-1, landed.Level, p, Turn.Facing(to));
            int exit = Array.FindIndex(Exits, e => Reaches(e.Flow, wait) && Walk.Between(_flows[e.Flow]!, e.In.Level, e.In.At, wait.Level, p) != null
                && before.All(o => Walk.Between(_flows[e.Flow]!, landed.Level, landed.At, landed.Level, o) != null));
            if (exit < 0) continue;
            // with a trolley: further off, its front before who waits, or beside them with the trolley past them
            var trolleys = new List<CrowdStand>();
            foreach (var (r, deg) in new[] { (2f, 0), (2f, 25), (2f, -25) }) Trolley(p + new Turn(default, deg * MathF.PI / 180).Out(to) * r, p);
            foreach (float x in new[] { 0.95f, -0.95f }) Trolley(p + to * 0.5f + side * x, p + side * x);
            foreach (var (r, deg) in new[] { (2f, 50), (2f, -50), (2.4f, 0), (2.4f, 25), (2.4f, -25), (2f, 75), (2f, -75), (2.4f, 50), (2.4f, -50) }) Trolley(p + new Turn(default, deg * MathF.PI / 180).Out(to) * r, p);
            l.Add(new CrowdMeeting(Spot(landed.Level, p, Turn.Facing(to)), [.. before.Select(o => Spot(landed.Level, o, Turn.Facing((p - o).Normalized())))],
                [.. trolleys.Select(t => Spot(landed.Level, t.At, t.Yaw))], exit));

            void Trolley(Vector2 o, Vector2 toward)
            {
                var stand = new CrowdStand(o, Turn.Facing((toward - o).Normalized()), CrowdCarry.LoadedCart);
                if (Room(o, 0.7f) && stand.Corners().All(c => Room(c, 0.6f)) && !had.Exists(h => stand.Off(h) < CrowdStand.Body)
                    && Walk.Between(_flows[Exits[exit].Flow]!, landed.Level, landed.At, landed.Level, o) != null) trolleys.Add(stand);
            }
        }
        return [.. l];
    }

    private Dictionary<int, CrowdSpot[]> Before(List<(int Zone, CrowdSpot[] Places)> seats)
    {
        if (ToSecurity < 0) return [];
        var near = Lanes[Lanes.Length / 2].Line.Mouth.At;
        return seats.Where(s => s.Zone >= 0 && Plan.Zones[s.Zone].Access == Access.Landside).SelectMany(s => s.Places).Where(s => Reaches(ToSecurity, s))
            .GroupBy(s => s.Level).ToDictionary(g => g.Key, g => g.OrderBy(s => (int)(s.At.DistanceTo(near) * 4)).ThenBy(s => s.Id).Take(120).ToArray());
    }

    /// <summary>Whether a place at a thing is on its side of the walls: behind one that stands at a wall is another room.</summary>
    internal bool SameSide(TerminalAnchor a, Vector2 at) => !Walk.Walled(a.Level, a.Frame.Out(new Vector2(a.Frame.In(at).X, 0)), at);

    private CrowdSpot[] Seats(TerminalAnchor a)
    {
        var l = new List<CrowdSpot>();
        foreach (var s in TerminalSeats.Of(a, Walk))
        {
            var seat = Spot(a.Level, s.Stand, s.Yaw) with { Seat = s.Hip };
            // (their neighbours are those they sit beside)
            _spots[seat.Id] = (a.Level, seat.Seat.Value);
            l.Add(seat);
        }
        return [.. l];
    }

    private CrowdGate Gate(TerminalGate g, List<(int Zone, CrowdSpot[] Places)> seats, List<CrowdVisit> rooms, CrowdSpot? home, CrowdSpot? beyond)
    {
        var d = Plan.Doors[g.Door];
        var same = _gates.FirstOrDefault(x => x.Gate.Door == g.Door);
        var z = Plan.Zones[g.Zone];
        CrowdLine line;
        CrowdSpot door;
        int flow;
        CrowdSpot[] waits;
        if (same != null) (line, door, flow, waits) = (same.Line, same.Door, same.FlowId, same.Waits);
        else
        {
            var f = z.Patch ? z.Frame : new Turn(d.At, Turn.Facing(d.Out));
            var inside = d.At - d.Out * 0.7f;
            var across = new Vector2(-d.Out.Y, d.Out.X);
            foreach (var (back, off) in new[] { (0.7f, 0f), (0.5f, 0f), (0.95f, 0f), (0.7f, 0.3f), (0.7f, -0.3f), (0.5f, 0.3f), (0.5f, -0.3f), (0.5f, 0.5f), (0.5f, -0.5f), (1.3f, 0f) })
                if (d.At - d.Out * back + across * off is var q && Walk.Free(d.Level, q)) { inside = q; break; }
            door = Spot(d.Level, inside, Turn.Facing(d.Out));
            flow = Flow(door);
            var reader = Plan.Anchors.FirstOrDefault(a => a.Kind == AnchorKind.GateReader && a.Zone == g.Zone)
                ?? new TerminalAnchor(AnchorKind.GateReader, g.Zone, d.Level, f.Out(new Vector2(-0.95f, -1.4f)), f.Yaw + MathF.PI, 0.35f, 0.5f);
            float side = f.In(reader.At).X;
            var server = Made(new CrowdServer
            {
                Id = Servers.Count, Kind = ServerKind.Reader, Anchor = reader, Served = 0,
                Way = [Spot(d.Level, f.Out(new Vector2(side > 0 ? 0.1f : -0.1f, -1.45f)), f.Yaw)],
            });
            var first = f.Out(new Vector2(0, -2.35f));
            line = new CrowdLine { Id = Lines.Count, Level = d.Level, Mouth = Spot(d.Level, first, f.Yaw) };
            Join(server, line, [first], -f.AxisZ, 0);
            // the lounge's own seats, then those of its hall near by, then its floor
            var l = seats.Where(s => s.Zone == g.Zone).SelectMany(s => s.Places).ToList();
            var middle = z.Patch ? z.Middle : d.At;
            l.AddRange(seats.Where(s => s.Zone != g.Zone && !Plan.Zones[s.Zone].Patch).SelectMany(s => s.Places).Where(s => s.Level == d.Level && s.At.DistanceTo(middle) < 45).OrderBy(s => (int)(s.At.DistanceTo(middle) * 4)).ThenBy(s => s.Id).Take(120));
            for (int j = 0; j < 12; j++)
                for (int i = -6; i <= 6; i++)
                {
                    var p = f.Out(new Vector2(i * 1.15f + (j & 1) * 0.5f, -2.6f - j * 1.15f));
                    if (Math.Abs(f.In(p).X) < 1.2f || !Walk.Free(d.Level, p) || Walk.AtWall(d.Level, p) || line.Slots.Any(s => s.At.DistanceTo(p) < 0.8f) || Plan.ZoneAt(d.Level, p, false) is var at && (at < 0 || !Plan.Zones[at].IsHall)) continue;
                    if (Plan.Anchors.Any(a => a.Kind == AnchorKind.Seat && a.Level == d.Level && a.At.DistanceTo(p) < 4 && new Rect(-a.W / 2, -a.D / 2 - 0.8f, a.W / 2, a.D / 2 + 0.8f).Holds(a.Frame.In(p)))) continue;
                    l.Add(Spot(d.Level, p, f.Yaw + (i % 3 - 1) * 0.8f));
                }
            waits = [.. l.Where(s => Reaches(flow, s))];
            // a lounge a walkway away from its door: the way to the door rides there and nobody rides back to the line, which has a way of its own then
            if (waits.Append(home).Append(beyond).OfType<CrowdSpot>().Any(s => Reaches(flow, s) && Walk.Between(_flows[flow]!, s.Level, s.At, line.Level, line.Mouth.At) == null)) _toLine[flow] = Flow(line.Mouth);
            Holds[flow] = waits;
        }
        var o = new CrowdGate { Gate = g, Line = line, Door = door, Flow = _flows[flow]!, FlowId = flow, Waits = waits };
        o.Abroad = home != null && !Reaches(flow, home);
        var start = o.Abroad ? beyond : home;
        o.Reached = start != null && Reaches(flow, start);
        if (Exits.Length > 0) { o.ArrivesAbroad = !Reaches(Exits[0].Flow, door); o.Leaves = !o.ArrivesAbroad || ToBorderIn >= 0 && Reaches(ToBorderIn, door) && Reaches(Exits[0].Flow, BoothsIn[0].Out); }
        if (o.Reached)
        {
            o.Visits = same != null ? same.Visits : [.. rooms.Where(v => Comes(flow, start!, v.Spots[0]))];
            o.Waits = same != null ? same.Waits : [.. waits.Where(s => Ways(flow, start!, s))];
        }
        _gates.Add(o);
        return o;
    }

    private readonly List<CrowdGate> _gates = [];

    private CrowdCabin Cabin(TerminalStation s, List<CrowdVisit> rooms, CrowdSpot? home, CrowdSpot? beyond)
    {
        var d = Plan.Doors[s.Door];
        var f = new Turn(d.At, Turn.Facing(-d.Out));
        float into = Turn.Facing(d.Out);
        CrowdSpot At(float x, float z, float yaw) => Spot(d.Level, f.Out(new Vector2(x, z)), yaw);
        var front = At(0, 1.1f, into);
        var c = new CrowdCabin { Way = s.Way, Front = front, FlowId = Flow(front, lands: true), Sill = At(0, -0.3f, into) };
        var waits = new List<CrowdSpot>();
        // to both sides of its doors, those who get out go through the middle
        for (int j = 0; j < 5; j++)
            foreach (float x in new[] { 0.95f, -0.95f, 1.8f, -1.8f, 2.65f, -2.65f })
            {
                var p = f.Out(new Vector2(x + (j & 1) * 0.3f, 1 + j * 0.85f));
                if (Walk.Free(d.Level, p) && Walk.ZoneIn(d.Level, p) == Walk.ZoneIn(d.Level, front.At) && Reaches(c.FlowId, new CrowdSpot(0, d.Level, p, 0))) waits.Add(Spot(d.Level, p, into));
            }
        c.Waits = [.. waits];
        c.Inside = [.. Enumerable.Range(0, 20).Select(i => At((i % 5 - 2) * 0.85f + (i / 5 & 1) * 0.2f, -5 + i / 5 * 0.95f, into + MathF.PI + (i % 3 - 1) * 0.5f))];
        c.Abroad = home != null && !Reaches(c.FlowId, home);
        var start = c.Abroad ? beyond : home;
        c.Reached = home == null || start != null && Reaches(c.FlowId, start);
        c.ArrivesAbroad = home != null && Exits.Length > 0 && !Exits.Any(e => Reaches(e.Flow, front));
        c.Leaves = c.ArrivesAbroad ? ToBorderIn >= 0 && Reaches(ToBorderIn, front) && Reaches(Exits[0].Flow, BoothsIn[0].Out) : Exits.Any(e => Reaches(e.Flow, front));
        if (c.Reached && start != null) c.Visits = [.. rooms.Where(v => Comes(c.FlowId, start, v.Spots[0]))];
        return c;
    }

    // ---- rooms the flows do not lead by (#3228) --------------------------------------------------------------------------

    /// <summary>
    /// Flows into places on other floors: <see cref="Way"/> cannot walk back over stairs, so a gallery, or the hall below, had none by the
    /// flow to a gate. One serves all rooms of its floor; more than so many are not worth their memory (about 0.7 MB each).
    /// </summary>
    private readonly List<int> _asides = [];
    private const int MostAsides = 8;
    private readonly Dictionary<int, TerminalWalk.Field> _from = [];

    /// <summary>The way to a place from which a flow goes on: along that flow, else by one into the place's floor; null when there is none.</summary>
    public List<TerminalWalk.WayPoint>? Aside(int flow, CrowdSpot from, CrowdSpot to)
    {
        if (!Reaches(flow, to)) return null;
        if (Way(flow, from, to) is { } way) return way;
        List<TerminalWalk.WayPoint>? best = null;
        foreach (int f in _asides)
            if (Reaches(f, to) && Way(f, from, to) is { } w && (best == null || Length(w) < Length(best))) best = w;
        return best;
    }

    /// <summary>Whether one gets there from a place and on by a flow; a flow into its floor is made where that takes one.</summary>
    private bool Comes(int flow, CrowdSpot from, CrowdSpot to)
    {
        if (!Reaches(flow, to)) return false;
        if (Aside(flow, from, to) != null) return true;
        if (_asides.Count >= MostAsides) return false;
        if (!_from.TryGetValue(from.Id, out var field)) _from[from.Id] = field = Walk.From(from.Level, from.At);
        if (!float.IsFinite(field.To(to.Level, to.At))) return false;
        _asides.Add(Flow(to));
        return Way(_asides[^1], from, to) != null;
    }

    /// <summary>For the tests: how many flows there are, those for rooms aside, and what all take.</summary>
    internal (int All, int Aside, long Bytes) Flows => (_flows.Count, _asides.Count, _flows.Sum(f => (long)(f?.Step.Length ?? 0)));

    /// <summary>The rooms of this part that no passenger ever comes to: for the tests.</summary>
    public IEnumerable<TerminalZone> Unvisited()
    {
        var seen = LandVisits.Concat(MidVisits).Concat(OutVisits).Concat(Gates.SelectMany(g => g.Visits)).Concat(Cabins.SelectMany(c => c.Visits)).Select(v => v.Zone).ToHashSet();
        foreach (var v in Tickets.Concat(Rentals)) seen.Add(Walk.ZoneIn(v.Spots[0].Level, v.Spots[0].At));
        return Plan.Doors.Where(d => d.Kind == DoorKind.Room && d.To >= 0 && Mine(d.To)).Select(d => Plan.Zones[d.To]).DistinctBy(z => z.Id).Where(z => !seen.Contains(z.Id));
    }

    /// <summary>Whether one gets from the first to the second by a flow, and on from there.</summary>
    private bool Ways(int flow, CrowdSpot from, CrowdSpot to) => Reaches(flow, to) && Way(flow, from, to) != null;

    private CrowdBelt Belt(TerminalAnchor a, int number)
    {
        var belt = new CrowdBelt(number, a, []);
        // round it, an arm's length off; a second row behind it steps up between the first
        var l = Rows(belt, 0.42f, 1.25f);
        return belt with { Spots = [.. l], FlowId = l.Count > 0 ? Flow(l[0], lands: true) : -1 };
    }

    /// <summary>A third and a fourth row, where nobody else has a place.</summary>
    private CrowdSpot[] Behind(CrowdBelt belt)
    {
        if (belt.FlowId < 0) return [];
        var had = _spots.Where(s => s.Level == belt.Anchor.Level).Select(s => s.At).ToList();
        return [.. Rows(belt, 2.1f, 2.95f, at => Reaches(belt.FlowId, new CrowdSpot(0, belt.Anchor.Level, at, 0)) && !had.Exists(o => o.DistanceSquaredTo(at) < 0.75f * 0.75f))];
    }

    /// <summary>
    /// A hall's floor its belts' places leave: somebody a metre, not before a door, each for the belt next to it. A small hall has no more
    /// rows round its belt, but room at its ends and along its walls; where that is little too, they wait before the door they come in by.
    /// </summary>
    private void WaitingPlaces(int[] belts)
    {
        const float apart = 0.95f, door = 1.8f;
        const int most = 60, few = 15;
        var a = Belts[belts[0]].Anchor;
        var had = _spots.Where(s => s.Level == a.Level).Select(s => s.At).ToList();
        var places = belts.ToDictionary(b => b, _ => new List<(int Off, Vector2 At)>());
        Floor(a.Zone, (b, at) => Belts[b].Point(Belts[b].Nearest(at)).At.DistanceTo(at), b => Belts[b].FlowId);
        foreach (var (b, l) in places) Belts[b] = Belts[b] with { Away = Taken(b, l) };
        if (places.Values.All(l => l.Count >= few)) return;
        if (Plan.Doors.Where(d => d.To == a.Zone && d.OneWay && d.From >= 0 && d.Level == a.Level && Plan.Zones[d.From].Kind is ZoneKind.Circulation or ZoneKind.Pier or ZoneKind.WayOut).MaxBy(d => d.Width) is not { } into) return;
        // (inside is where a door's way leads away from the room it is of)
        var side = Walk.ZoneIn(a.Level, into.At - into.Out * 1.5f) == into.From ? -1 : 1;
        int flow = Flow(Spot(a.Level, into.At + into.Out * (side * 1.5f)), lands: true);
        foreach (var l in places.Values) l.Clear();
        Floor(into.From, (_, at) => into.At.DistanceTo(at), _ => flow);
        foreach (var (b, l) in places) Belts[b] = Belts[b] with { Before = Taken(b, l), BeforeFlow = flow };

        CrowdSpot[] Taken(int b, List<(int Off, Vector2 At)> l) =>
            [.. l.OrderBy(p => p.Off).Take(most).Select(p => Spot(a.Level, p.At, Turn.Facing(Belts[b].Point(Belts[b].Nearest(p.At)).At - p.At)))];

        void Floor(int zone, Func<int, Vector2, float> far, Func<int, int> by)
        {
            var doors = Plan.Doors.Where(d => d.From == zone || d.To == zone).ToList();
            foreach (var piece in Plan.Zones[zone].Pieces)
                for (float z = piece.Min.Y + 0.5f; z < piece.Max.Y; z += apart)
                    for (float x = piece.Min.X + 0.5f; x < piece.Max.X; x += apart)
                    {
                        var at = new Vector2(x, z);
                        if (Walk.ZoneIn(a.Level, at) != zone || !Walk.Free(a.Level, at) || had.Exists(o => o.DistanceSquaredTo(at) < apart * apart * 0.99f)) continue;
                        if (doors.Exists(d => d.At.DistanceTo(at) < d.Width / 2 + door)) continue;
                        var spot = new CrowdSpot(0, a.Level, at, 0);
                        // (in centimetres, for the same order on every machine)
                        var (off, b) = belts.Where(b => Reaches(Belts[b].FlowId, spot) && Reaches(by(b), spot)).Select(b => (Off: (int)(far(b, at) * 100), Belt: b)).DefaultIfEmpty((0, -1)).Min();
                        if (b < 0) continue;
                        had.Add(at);
                        places[b].Add((off, at));
                    }
        }
    }

    private List<CrowdSpot> Rows(CrowdBelt belt, float near, float far, Func<Vector2, bool>? may = null)
    {
        var a = belt.Anchor;
        var l = new List<CrowdSpot>();
        foreach (float off in new[] { near, far })
        {
            float w = a.W / 2 + off, d = a.D / 2 + off, shift = off == far ? 1 : 0.5f;
            int nx = (int)(a.W / 0.95f), nz = (int)(a.D / 0.95f);
            foreach (int s in new[] { 1, -1 })
            {
                for (int i = 0; i < nz; i++) Put(new Vector2(s * w, (i + shift) * a.D / nz - a.D / 2), new Vector2(-s, 0));
                for (int i = 0; i < nx; i++) Put(new Vector2((i + shift) * a.W / nx - a.W / 2, s * d), new Vector2(0, -s));
            }
        }
        return l;

        void Put(Vector2 p, Vector2 look)
        {
            var at = a.Frame.Out(p);
            if (!Walk.Free(a.Level, at) || Exits.Length == 0 || !Reaches(Exits[0].Flow, new CrowdSpot(0, a.Level, at, 0)) || may?.Invoke(at) == false) return;
            l.Add(Spot(a.Level, at, Turn.Facing(a.Frame.Out(p + look) - at)) with { Along = belt.Nearest(at) });
        }
    }

    // ---- ways -----------------------------------------------------------------------------------------------------------

    /// <summary>By a gate's flow: the flow to its line, where one does not come to it on the way to the door.</summary>
    private readonly Dictionary<int, int> _toLine = [];

    /// <summary>The way from one place to another by a flow, its ends the places themselves; null when there is none.</summary>
    public List<TerminalWalk.WayPoint>? Way(int flow, CrowdSpot from, CrowdSpot to)
    {
        if (_ways.TryGetValue((flow, from.Id, to.Id), out var had)) return had;
        var w = Walk.Between(_flows[flow]!, from.Level, from.At, to.Level, to.At);
        if (w == null && _toLine.TryGetValue(flow, out int line)) w = Walk.Between(_flows[line]!, from.Level, from.At, to.Level, to.At);
        if (w != null)
        {
            var (a, b) = (Point(from), Point(to));
            // the cells the ends lie in: straight to the way's next point where one can
            if (w.Count > 1 && w[0].Ride == null && Walk.Clear(from.Level, from.At, w[1].At)) w[0] = a; else w.Insert(0, a);
            if (w.Count > 2 && w[^2].Ride == null && Walk.Clear(to.Level, w[^2].At, to.At)) w[^1] = b; else w.Add(b);
            if (from.Level == to.Level && w.Count > 2 && w.TrueForAll(p => p.Ride == null) && Walk.Clear(from.Level, from.At, to.At)) { w.Clear(); w.Add(a); w.Add(b); }
        }
        return _ways[(flow, from.Id, to.Id)] = w;
    }

    private TerminalWalk.WayPoint Point(CrowdSpot s) => new(s.At.X, Plan.Levels[s.Level].Y, s.At.Y);

    public static float Length(List<TerminalWalk.WayPoint> way)
    {
        float l = 0;
        for (int i = 1; i < way.Count; i++) l += way[i].At.DistanceTo(way[i - 1].At);
        return l;
    }
}
