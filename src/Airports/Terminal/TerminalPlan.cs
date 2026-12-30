using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>What a zone is for. Pinned in docs/plans/airports.md: add at the end, never rename.</summary>
public enum ZoneKind
{
    Kerb, CheckIn, TicketOffice, Security, DutyFree, Shop, Food, Lounge, PassportOut, PassportIn, GateLounge, BusGate, Pier,
    Reclaim, Customs, ArrivalsHall, CarRental, Toilets, Prayer, KidsArea, Observation, Staff, BaggageHall, Circulation,
    /// <summary>The way of who lands under the gates, to the border or a cabin (#3177); one gets into it from above only.</summary>
    WayOut,
    /// <summary>The room a jet bridge ends in (#3327): a door to its gate's lounge, one to its <see cref="Stairwell"/>.</summary>
    Landing,
    /// <summary>Stairs and a lift from a <see cref="Landing"/> down to the way of who lands; nobody gets from it onto the landing.</summary>
    Stairwell,
}

/// <summary>Who may be somewhere: what security, the border and customs separate.</summary>
public enum Access
{
    Landside,
    /// <summary>Past security, no border crossed.</summary>
    Airside,
    /// <summary>Past security and the border.</summary>
    International,
    /// <summary>Arrived, on the way out: reclaim and customs. No way back airside.</summary>
    Arrived,
    Staff,
}

public enum DoorKind
{
    /// <summary>The street's sliding doors.</summary>
    Entrance,
    /// <summary>A wide opening without a leaf.</summary>
    Opening,
    /// <summary>A room's or a shop's front.</summary>
    Room,
    /// <summary>The way through a control, passed in one direction only.</summary>
    OneWay,
    Staff,
    /// <summary>To a jet bridge.</summary>
    Gate,
    /// <summary>To the apron on foot or by bus.</summary>
    Apron,
    /// <summary>One of the two pairs of sliding leaves of a jet bridge's landing (#3327), which follow its flights.</summary>
    Landing,
}

public enum AnchorKind
{
    Desk, BagDrop, Kiosk, Lane, Queue, Seat, GateDesk, GateReader, BridgeDoor, BusDoor, Belt, PassportBooth, EGate, Board, Sign, Speaker,
    TicketDesk, RentalDesk, InfoDesk, Trolleys, CustomsBench,
    /// <summary>The cabin to another building of the airport (<see cref="TerminalPassage"/>), its doors at the front.</summary>
    Shuttle,
}

public enum LinkKind { EscalatorUp, EscalatorDown, Stairs, Lift, Travelator }

/// <summary>A floor passengers walk on: its height over the ground floor, and the room under the next one or the roof.</summary>
public sealed record TerminalLevel(int Index, float Y, float Clear, bool Mezzanine = false);

/// <summary>
/// One zone. A hall (<see cref="Room"/> null) is the floor between the walls, exact pieces of the outline; a room is a
/// turned rectangle with its own walls and ceiling standing in its hall (<see cref="Parent"/>); a patch
/// (<see cref="Patch"/>) is a part of its hall's floor without walls: a gate's lounge.
/// </summary>
public sealed class TerminalZone
{
    public int Id { get; init; }
    public ZoneKind Kind { get; internal set; }
    public Access Access { get; internal set; }
    public int Level { get; init; }
    public int Parent { get; init; } = -1;
    public bool Patch { get; init; }
    public List<Region> Pieces { get; init; } = [];
    /// <summary>The frame its furniture and rooms line up with.</summary>
    public Turn Frame { get; init; }
    /// <summary>A room's or a patch's rectangle in <see cref="Frame"/>; its front is +z.</summary>
    public Rect? Room { get; init; }
    /// <summary>What belongs to a landing outside its room (#3327): the walkway between it and the gate's door. Its floor, walls and roof are the hall's.</summary>
    public Region? Walkway { get; init; }
    /// <summary>Headroom, metres; lower in its <see cref="Arms"/>.</summary>
    public float Clear { get; internal set; }
    /// <summary>What sticks out of a high hall and is one storey high, and the hall's floor without it.</summary>
    public List<TerminalArm> Arms { get; internal set; } = [];
    public List<Region> Body { get => Arms.Count == 0 ? Pieces : _body; internal set => _body = value; }
    private List<Region> _body = [];
    public float ClearAt(Vector2 p)
    {
        foreach (var a in Arms) if (a.Floor.Contains(p)) return Math.Min(Clear, TerminalArm.Clear);
        return Clear;
    }
    /// <summary>The second country whose sector it is in (<see cref="TerminalPlan.Second"/>), null for the airport's own.</summary>
    public string? Land { get; internal set; }
    public string? Name { get; init; }
    public bool Mapped { get; init; }

    public bool IsHall => Room == null;
    /// <summary>Floor, square metres (a hall's with its rooms still in it).</summary>
    public float Area => Room is { } r ? r.Area : Pieces.Sum(p => p.Area);
    public bool Holds(Vector2 p) => Room is { } r ? r.Holds(Frame.In(p)) || Walkway != null && Walkway.Contains(p) : Pieces.Any(q => q.Contains(p));
    public Vector2 Middle => Room is { } r ? Frame.Out(r.Center) : Pieces.OrderByDescending(p => p.Area).Select(p => (p.Min + p.Max) / 2).First();
}

/// <summary>
/// A way between two zones on one level, or out of the building (<see cref="To"/> = <see cref="Outside"/>).
/// <see cref="Out"/> points from <see cref="From"/> to <see cref="To"/>; a one-way door lets nobody back.
/// </summary>
public sealed record TerminalDoor(DoorKind Kind, int Level, int From, int To, Vector2 At, Vector2 Out, float Width, float Height, bool OneWay = false, string? Ref = null)
{
    public const int Outside = -1;
}

/// <summary>
/// A thing at a place: where phases 6 to 9 put screens, queues and people, and what the furniture is built from.
/// <see cref="Yaw"/> is where its front looks (<see cref="Turn.Facing"/>), <see cref="W"/> across, <see cref="D"/> deep.
/// </summary>
public sealed record TerminalAnchor(AnchorKind Kind, int Zone, int Level, Vector2 At, float Yaw, float W = 0, float D = 0, float Y = 0, string? Ref = null, bool Solid = false)
{
    public Turn Frame => new(At, Yaw);
}

/// <summary>
/// A way between floors, or a moving walkway on one. <see cref="Frame"/> is at the lower end's edge, its z along the run;
/// the machine covers <see cref="Width"/> by <see cref="Run"/>, with a landing clear at both ends. When
/// <see cref="Hole"/>, the upper floor is open over it.
/// </summary>
public sealed record TerminalLink(LinkKind Kind, int LowerLevel, int UpperLevel, int LowerZone, int UpperZone, Turn Frame, float Width, float Run, float Rise, bool Hole, bool Forward = true)
{
    /// <summary>Stairs of two flights side by side with a platform at the far end, both ends at z 0: the side of the lower one, 1 or -1 along x; 0 for a straight one.</summary>
    public int Turned { get; init; }
    /// <summary>The middle of a flight of turned stairs, along x.</summary>
    public float Lane(bool upper) => (upper ? -Turned : Turned) * Width / 4;
    /// <summary>Whether one gets on and off at the same end on both floors.</summary>
    public bool FromFront => Kind == LinkKind.Lift || Turned != 0;
    public Vector2 Lower => Frame.Out(new Vector2(Lane(false), -0.6f));
    public Vector2 Upper => Frame.Out(new Vector2(Lane(true), FromFront ? -0.6f : Run + 0.6f));
    /// <summary>The way up turned stairs in their frame, <c>Y</c> over the lower floor: up one flight, across the platform, up the other.</summary>
    public Vector3[] Climb()
    {
        float a = Lane(false), b = Lane(true), flat = TerminalNorms.TurnedFlat, top = Run - TerminalNorms.TurnedPlatform, turn = Run - TerminalNorms.TurnedPlatform / 2;
        return [new(a, 0, 0), new(a, 0, flat), new(a, Rise / 2, top), new(a, Rise / 2, turn), new(b, Rise / 2, turn), new(b, Rise / 2, top), new(b, Rise, flat), new(b, Rise, 0)];
    }
    /// <summary>Which way it carries people: up, down or both.</summary>
    public bool CarriesUp => Kind is not LinkKind.EscalatorDown;
    public bool CarriesDown => Kind is not (LinkKind.EscalatorUp or LinkKind.Travelator);
}

/// <summary>A gate: its number, the stand, its door and where its lounge is.</summary>
public sealed record TerminalGate(string Ref, string Stand, bool Contact, Access Side, int Zone, int Door, int Seats, bool Mapped, float Displaced);

/// <summary>Where a <see cref="TerminalPassage"/> begins: the opening of its cabin (<see cref="AnchorKind.Shuttle"/>), behind it.</summary>
public sealed record TerminalStation(TerminalPassage Way, int Door);

/// <summary>
/// A terminal's plan, and the only copy of where anything in it is: levels, zones, doors, links and anchors in the plan's
/// frame (x along the street front, z from the street to the apron). Built by <see cref="TerminalPlanner"/>, a pure
/// function of <see cref="TerminalInput"/>.
/// </summary>
public sealed class TerminalPlan
{
    public required string Key { get; init; }
    public TerminalRole Role { get; init; }
    /// <summary>The plan's frame in the input's: <c>Frame.Out(p)</c> is where a plan point stands.</summary>
    public Turn Frame { get; init; }
    public required Region Outline { get; init; }
    public float BaseY { get; init; }
    public float Height { get; init; }
    public BorderRule Border { get; init; }
    /// <summary>The other country with a sector here, its zones marked (<see cref="TerminalZone.Land"/>); null for none.</summary>
    public SecondCountry? Second { get; init; }
    /// <summary>The name of the doors in the wall between the two countries (<see cref="TerminalDoor.Ref"/>); they lead from the airport's own side to the other.</summary>
    public const string Between = "sector";
    /// <summary>The side whose ground the upper floor is on (<see cref="TerminalInput.Uphill"/>).</summary>
    public UphillSide Uphill { get; init; }
    /// <summary>The level that is on the apron's ground: the street's own, or the one over it where the apron is a storey higher.</summary>
    public int ApronLevel => Uphill == UphillSide.Apron ? Math.Min(1, Levels.Count - 1) : 0;
    /// <summary>The ground round the outline (<see cref="TerminalApron"/>).</summary>
    public IReadOnlyList<TerminalRim> Rim { get; init; } = [];
    public IReadOnlyList<Region> Beside { get; init; } = [];
    /// <summary>What the outline leaves out for a control tower (<see cref="TerminalInput.Towers"/>).</summary>
    public IReadOnlyList<Region> Towers { get; init; } = [];
    /// <summary>Whether a wall at a point has a control tower behind it, not the open.</summary>
    public bool AtTower(Vector2 wall, Vector2 outward)
    {
        foreach (var t in Towers) if (t.Contains(wall + outward * 0.25f)) return true;
        return false;
    }
    public List<TerminalLevel> Levels { get; init; } = [];
    public List<TerminalZone> Zones { get; init; } = [];
    public List<TerminalDoor> Doors { get; init; } = [];
    public List<TerminalLink> Links { get; init; } = [];
    public List<TerminalAnchor> Anchors { get; init; } = [];
    public List<TerminalGate> Gates { get; init; } = [];
    /// <summary>The cabins to the airport's other buildings.</summary>
    public List<TerminalStation> Stations { get; init; } = [];
    /// <summary>Peak hour's departing passengers the plan was sized for.</summary>
    public float PeakPassengers { get; init; }
    /// <summary>What a rule could not do, in words: for the check and the debug view.</summary>
    public List<string> Notes { get; init; } = [];

    /// <summary>A storey of the building as it looks from outside, metres: over the hall's own ceiling the walls go on in such storeys.</summary>
    public float Storey { get; init; } = 6;

    /// <summary>What a sign (<see cref="AnchorKind.Sign"/>) is called where nobody may go on: at the foot of the stairs only who lands comes down.</summary>
    public const string NoEntry = "no entry";

    /// <summary>The landing a gate's door opens on (#3327), or null where it opens on the lounge's hall.</summary>
    public TerminalZone? LandingOf(TerminalGate g) => LandingAt(g.Door);
    public TerminalZone? LandingAt(int door) => door >= 0 && Doors[door].From is >= 0 and var z && Zones[z].Kind == ZoneKind.Landing ? Zones[z] : null;
    /// <summary>Where one goes out of the lounge to a gate: the landing's door, or the gate's own.</summary>
    public TerminalDoor WayTo(TerminalGate g) => WayTo(g.Door);
    public TerminalDoor WayTo(int door) => LandingAt(door) is { } l ? Doors.Find(d => d.To == l.Id && d.From != l.Id)! : Doors[door];

    /// <summary>Headroom at a point of a zone, the hall's where it is a patch of one.</summary>
    public float ClearAt(int zone, Vector2 p)
    {
        while (Zones[zone].Patch && Zones[zone].Parent >= 0) zone = Zones[zone].Parent;
        return Zones[zone].ClearAt(p);
    }

    /// <summary>The zone standing at a point of a level: its room or patch before its hall; -1 outside.</summary>
    public int ZoneAt(int level, Vector2 p, bool patches = true)
    {
        int hall = -1;
        foreach (var z in Zones)
        {
            if (z.Level != level || z.Patch && !patches || !z.Holds(p)) continue;
            if (!z.IsHall) return z.Id;
            hall = z.Id;
        }
        return hall;
    }

    /// <summary>
    /// A number for everything a body or a rule could meet, every float to its last bit: two peers with the same one have the
    /// same terminal (<see cref="PlanMath"/>).
    /// </summary>
    public ulong Fingerprint()
    {
        ulong h = 14695981039346656037;
        void B(uint v) { for (int i = 0; i < 4; i++, v >>= 8) h = (h ^ (v & 255)) * 1099511628211; }
        void I(int v) => B((uint)v);
        void F(float v) => B(BitConverter.SingleToUInt32Bits(v == 0 ? 0 : v));
        void V(Vector2 v) { F(v.X); F(v.Y); }
        void S(string? s) { I(s?.Length ?? -1); foreach (char c in s ?? "") I(c); }
        void R(Region r) { foreach (var ring in r.Rings) { I(ring.Length); foreach (var p in ring) V(p); } }
        void T(Turn t) { V(t.Origin); F(t.Yaw); }
        T(Frame); R(Outline); F(Height);
        foreach (var l in Levels) { I(l.Index); F(l.Y); }
        foreach (var z in Zones)
        {
            I((int)z.Kind); I((int)z.Access); I(z.Level); I(z.Parent); T(z.Frame); F(z.Clear); if (z.Land != null) S(z.Land);
            foreach (var p in z.Pieces) R(p);
            foreach (var a in z.Arms) R(a.Floor);
            if (z.Room is { } r) { F(r.X0); F(r.Z0); F(r.X1); F(r.Z1); }
            if (z.Walkway is { } w) R(w);
        }
        foreach (var d in Doors) { I((int)d.Kind); I(d.Level); I(d.From); I(d.To); V(d.At); V(d.Out); F(d.Width); F(d.Height); I(d.OneWay ? 1 : 0); S(d.Ref); }
        foreach (var l in Links) { I((int)l.Kind); I(l.LowerLevel); I(l.UpperLevel); T(l.Frame); F(l.Width); F(l.Run); F(l.Rise); I(l.Forward ? 1 : 0); if (l.Turned != 0) I(l.Turned); }
        foreach (var a in Anchors) { I((int)a.Kind); I(a.Zone); I(a.Level); V(a.At); F(a.Yaw); F(a.W); F(a.D); F(a.Y); S(a.Ref); I(a.Solid ? 1 : 0); }
        foreach (var r in Rim) { V(r.At); F(r.Y); }
        foreach (var g in Gates) { S(g.Ref); S(g.Stand); I(g.Zone); I(g.Door); I(g.Seats); }
        return h;
    }

    public IEnumerable<TerminalAnchor> Of(AnchorKind kind) => Anchors.Where(a => a.Kind == kind);
}
