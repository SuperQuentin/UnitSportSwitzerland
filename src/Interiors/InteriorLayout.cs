using System.IO.Compression;
using System.Text;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

public enum RoomType
{
    Hall, Living, Kitchen, Dining, Bedroom, Bathroom, WC, Office, Shop, Storage,
    Classroom, Nave, Workshop, Barn, Garage, Lobby, Landing,
    // stored plans hold these as numbers: new types go on the end
    Porch, Belfry,
    // #213: more variety, basements, banks
    Laundry, GuestRoom, HomeCinema, Carnotzet, MusicRoom, Shelter, Cellar, Playroom, Study, Pantry,
    BankHall, Vault,
    // #497: industrial sites
    WarehouseHall, ProductionHall, TruckBay, ServiceBay, Showroom,
    ControlRoom, LockerRoom, BreakRoom, PartsStore, Dispatch, PaintBooth,
    /// <summary>The blue box's shop floor: one hall, full height (#501). Numbered, to pin it.</summary>
    IkeaMarket = 42,
    // #557: apartment blocks
    Elevator, CarPark, TechRoom, Corridor,
    // #571: a block of flats' own stair, round a half landing
    Stairwell,
    // #558: the ramp down to an apartment block's car park, behind its garage door
    Ramp,
    // #822: a building site's office container (its mess room next door is a BreakRoom)
    SiteOffice,
    // #827: the site office's upper containers, off the gallery: the site manager's office over the
    // office, the drawing office over the mess room
    SiteManager, DrawingOffice,
    // #1235: a bowling centre: the lane hall, the concourse in front of it, a mezzanine over that
    BowlingLanes, Concourse, Mezzanine,
    // #1238: a cinema: its lobby, its auditoriums, the staff corridor and the projection room
    CinemaLobby, Auditorium, StaffCorridor, ProjectionRoom,
    // #1240: an amusement arcade's hall of machines
    ArcadeHall,
    // #1242: a dining venue's guest room, by its kind, and its kitchen
    Gaststube, Pizzeria, CafeRoom, FastFoodRoom, KebabRoom, BarRoom, PubRoom, ClubRoom, GastroKitchen,
    // #1250: an arcade that is a billiard hall by its name (Bluff Billard, Geneva): pool tables under their lamps
    BilliardHall,
    // #1285: public toilets: an anteroom with the basins (a gendered room's, or the shared one), the women's and the
    // men's washroom behind it, a stall off either, the accessible WC
    ToiletLobby, WomensToilet, MensToilet, ToiletStall, AccessibleToilet,
    // #2000: a Moon colony's modules (InteriorGenerator.Colony): the hub's control room, a can's room by its use, a
    // dome's greenhouse or store, the hangar, an airlock's chamber, a tube or an alley between two modules
    ColonyControl, CrewQuarters, Galley, ColonyLab, Medbay, Gym, Greenhouse, ColonyStore, ColonyWorkshop, AirlockChamber,
    Hangar, Tube,
}

/// <summary>
/// A room whose walls and ceiling are one curved shell (#2000, a Moon colony's modules), drawn and given collision by
/// <see cref="InteriorMeshBuilder"/> in place of the rectangle's four walls.
/// </summary>
public enum ShellKind : byte
{
    /// <summary>Plain walls: the rectangle's or the shape's.</summary>
    None,
    /// <summary>A barrel vault along Z: a cylinder's inside (<see cref="RoomPlan.ShellR"/>, <see cref="RoomPlan.ShellRy"/>
    /// over its axis at <see cref="RoomPlan.ShellY"/>), flat end walls at Z0 and Z1. A can, an airlock, a tube, the hangar.</summary>
    Barrel,
    /// <summary>A drum: an upright cylinder of <see cref="RoomPlan.ShellR"/> round the room's middle, a flat ceiling. The hub, a stack.</summary>
    Drum,
    /// <summary>A dome: an ellipsoid's inside (<see cref="RoomPlan.ShellR"/> across, <see cref="RoomPlan.ShellRy"/> up) round a centre
    /// <see cref="RoomPlan.ShellY"/> over the floor (below it when negative).</summary>
    Dome,
    /// <summary>Glazed: the building draws its own glass and floor (a biodome, an alley); only collision here, the walls
    /// along the shape or the rectangle up to <see cref="RoomPlan.ShellY"/>, the floor, and a roof at
    /// <see cref="RoomPlan.ShellRy"/> when it is over 0.</summary>
    Glass,
}

public enum OpeningKind { Door, Window, Entry, Arch }

/// <summary>Which wall of a room: 0 = −Z (front), 1 = +X, 2 = +Z (back), 3 = −X.</summary>
public enum Side { Front = 0, Right = 1, Back = 2, Left = 3 }

/// <summary>
/// A cut in one room's wall. <see cref="Center"/> is the absolute interior-local coordinate
/// along the wall — X for front/back walls, Z for side walls — so the two rooms either side of
/// a doorway carry identical numbers and their cuts line up.
/// </summary>
public sealed class OpeningPlan
{
    public Side Side { get; set; }
    public float Center { get; set; }
    public float Width { get; set; }
    public float Bottom { get; set; }
    public float Top { get; set; }
    public OpeningKind Kind { get; set; }
    /// <summary>Index of the room on the other side, −1 for the outside.</summary>
    public int Other { get; set; } = -1;
    /// <summary>
    /// A window between two rooms left unglazed: a cinema's projection port (#1250). An inner window
    /// (<see cref="Other"/> ≥ 0) without it is glazed dark, see-through (the booth's viewing windows).
    /// Left out of the JSON when false.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Open { get; set; }
    /// <summary>
    /// On a shaped room's edge (#1290): the index of the corner the edge starts at in
    /// <see cref="RoomPlan.Shape"/>, and <see cref="Center"/> is then the distance along that edge
    /// instead of <see cref="Side"/>'s coordinate. Null, and left out of the JSON, on the rectangle's walls.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Edge { get; set; }
    /// <summary>
    /// On a drum's or a dome's shell (#2000): the way out through the opening, radians from +Z toward +X
    /// (<c>atan2(x, z)</c>), and <see cref="Center"/> is unused. On a barrel's sides (<see cref="Side.Left"/>,
    /// <see cref="Side.Right"/>) <see cref="Center"/> is the Z of its middle as on a wall. Null, and left out of the JSON, elsewhere.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public float? Angle { get; set; }
}

public sealed class RoomPlan
{
    public float X0 { get; set; }
    public float Z0 { get; set; }
    public float X1 { get; set; }
    public float Z1 { get; set; }
    public RoomType Type { get; set; }
    /// <summary>
    /// What kind of shop a <see cref="RoomType.Shop"/> room is (#3301), from the front of the door that opens into it:
    /// its furniture follows it (<c>InteriorGenerator.ShopLayout</c>). None, and left out of the JSON, for every other room.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ShopFrontKind Front { get; set; }
    /// <summary>Rooms sharing a unit id belong to one flat/office; −1 for circulation.</summary>
    public int Unit { get; set; } = -1;
    /// <summary>
    /// Storeys the room is tall: a nave rises through several while the tower beside it has a
    /// floor per storey. The floors it reaches into must leave its rectangle empty.
    /// </summary>
    public int Span { get; set; } = 1;
    /// <summary>
    /// Headroom in metres, when it is not <see cref="Span"/> whole storeys: the goods office and the
    /// mess room built as a low block inside a 9 m works hall (#497). 0 = derived from
    /// <see cref="Span"/> (<see cref="InteriorLayout.ClearOf"/>).
    /// </summary>
    public float Clear { get; set; }
    /// <summary>
    /// One rectangle of a room drawn as a polygon on the web (#1186), cut into strips: it may be narrower than a
    /// room may be, and opens onto the room's other pieces. Left out of the JSON when false.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Piece { get; set; }
    public List<OpeningPlan> Openings { get; set; } = new();
    /// <summary>
    /// What the room really covers when that is not its rectangle (#1290): corners x0, z0, x1, z1, …
    /// counter-clockwise. Its walls, floor and ceiling follow it; the rectangle stays the room's core
    /// (furniture, the walk map, doors between rooms), inside it when the shape grew the room out to
    /// an angled facade, round it when the facade cut it. Null, and left out of the JSON, for a plain room.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public float[]? Shape { get; set; }

    /// <summary>Its walls and ceiling as one curved shell (#2000), <see cref="ShellKind.None"/> for plain walls. Left out of the JSON then.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ShellKind Shell { get; set; }
    /// <summary>The shell's radius across (a barrel's half width at its axis, a drum's or a dome's), metres.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float ShellR { get; set; }
    /// <summary>The shell's radius up (a barrel's or a dome's; the hangar's half cylinder is flattened), metres; 0 = <see cref="ShellR"/>.
    /// A glazed room's roof height.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float ShellRy { get; set; }
    /// <summary>A barrel's axis or a dome's centre over the room's floor, metres; a glazed room's wall height.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float ShellY { get; set; }

    public float Width => X1 - X0;
    public float Depth => Z1 - Z0;
    public float Area => Width * Depth;

    /// <summary>The corners of <see cref="Shape"/>, or the rectangle's, counter-clockwise from its front left.</summary>
    public Godot.Vector2[] Corners()
    {
        if (Shape is not { Length: >= 6 } s)
            return [new(X0, Z0), new(X1, Z0), new(X1, Z1), new(X0, Z1)];
        var p = new Godot.Vector2[s.Length / 2];
        for (int i = 0; i < p.Length; i++) p[i] = new Godot.Vector2(s[2 * i], s[2 * i + 1]);
        return p;
    }

    public void SetShape(IReadOnlyList<Godot.Vector2>? corners)
    {
        if (corners == null) { Shape = null; return; }
        var s = new float[corners.Count * 2];
        for (int i = 0; i < corners.Count; i++) { s[2 * i] = corners[i].X; s[2 * i + 1] = corners[i].Y; }
        Shape = s;
    }

    /// <summary>Whether a point of the plan is in the room: its shape if it has one, else its rectangle.</summary>
    public bool Holds(float x, float z) => Shape == null
        ? x >= X0 && x <= X1 && z >= Z0 && z <= Z1
        : RoomShapes.Contains(Corners(), new Godot.Vector2(x, z)) || x >= X0 && x <= X1 && z >= Z0 && z <= Z1 && RoomShapes.EdgeDistance(Corners(), new Godot.Vector2(x, z)) < 0.02f;

    /// <summary>The floor area: the shape's if it has one.</summary>
    public float FloorArea => Shape == null ? Area : Math.Abs(RoomShapes.Area(Corners()));

    /// <summary>
    /// Where an opening is and which way its wall faces out of the room: its centre on the wall line,
    /// the outward unit normal, and the wall's direction (the room on its left).
    /// </summary>
    public (Godot.Vector2 At, Godot.Vector2 Out, Godot.Vector2 Along) WallFrame(OpeningPlan o)
    {
        if (o.Edge is int k && Shape != null)
        {
            var c = Corners();
            var a = c[k % c.Length];
            var b = c[(k + 1) % c.Length];
            var along = (b - a).Normalized();
            return (a + along * o.Center, new Godot.Vector2(along.Y, -along.X), along);
        }
        return o.Side switch
        {
            Side.Front => (new(o.Center, Z0), new(0, -1), new(1, 0)),
            Side.Back => (new(o.Center, Z1), new(0, 1), new(-1, 0)),
            Side.Left => (new(X0, o.Center), new(-1, 0), new(0, -1)),
            _ => (new(X1, o.Center), new(1, 0), new(0, 1)),
        };
    }
}

/// <summary>An axis-aligned rectangle in interior-local X/Z.</summary>
public sealed class RectPlan
{
    public float X0 { get; set; }
    public float Z0 { get; set; }
    public float X1 { get; set; }
    public float Z1 { get; set; }
    public RectPlan() { }
    public RectPlan(float x0, float z0, float x1, float z1) { X0 = x0; Z0 = z0; X1 = x1; Z1 = z1; }
    public bool Overlaps(RectPlan o, float eps = 0.01f) =>
        X0 < o.X1 - eps && o.X0 < X1 - eps && Z0 < o.Z1 - eps && o.Z0 < Z1 - eps;
    /// <summary>The same rectangle, <paramref name="by"/> larger on every side.</summary>
    public RectPlan Grow(float by) => new(X0 - by, Z0 - by, X1 + by, Z1 + by);
}

/// <summary>One straight flight from this floor to the next: lane X0..X1, bottom at ZBottom, top at ZTop.</summary>
public sealed class FlightPlan
{
    public float X0 { get; set; }
    public float X1 { get; set; }
    public float ZBottom { get; set; }
    public float ZTop { get; set; }
    /// <summary>
    /// Where it starts and ends, as a fraction of the storey above its floor: a house's flight
    /// climbs a whole storey (0 to 1); a block of flats' stairwell (#571) climbs it in two
    /// flights, 0 to 0.5 to a half landing and 0.5 to 1 from it.
    /// </summary>
    public float From { get; set; }
    public float To { get; set; } = 1f;
    /// <summary>The side a solid parapet with a handrail runs along: -1 its X0 edge, +1 its X1, 0 none.</summary>
    public int Parapet { get; set; }

    /// <summary>Whether this flight is half of a stairwell's turn rather than a whole storey's stair.</summary>
    public bool Half => From > 0 || To < 1;

    /// <summary>
    /// A flight running along X rather than Z (#577: a wing of a building turned a quarter from
    /// the plan's frame). Then <see cref="X0"/>/<see cref="X1"/> are its lane's extent in Z and
    /// <see cref="ZBottom"/>/<see cref="ZTop"/> are X positions; read it through
    /// <see cref="Point"/> and <see cref="Area"/>.
    /// </summary>
    public bool AlongX { get; set; }

    /// <summary>
    /// A garage's ramp (#558), not a stair: a smooth wedge a car drives down (<see cref="RampProfile"/>),
    /// from <see cref="ZTop"/> (the end of the flat apron, at the storey above's floor level) to
    /// <see cref="ZBottom"/> (its foot on this floor). It may run on past the room it starts in,
    /// into the car park.
    /// </summary>
    public bool Ramp { get; set; }

    /// <summary>A point of the flight's own frame (across its lane, along its run) in the plan's (X, Z).</summary>
    public (float X, float Z) Point(float across, float along) => AlongX ? (along, across) : (across, along);

    /// <summary>The middle of its bottom and top ends, plan (X, Z).</summary>
    public (float X, float Z) Bottom => Point((X0 + X1) / 2, ZBottom);
    public (float X, float Z) TopEnd => Point((X0 + X1) / 2, ZTop);

    /// <summary>Which way a ramp's run goes along its axis: +1 from <see cref="ZTop"/> toward larger values (always, for a ramp square to the front wall), -1 the other way.</summary>
    public int RunDir => ZBottom >= ZTop ? 1 : -1;

    /// <summary>
    /// The ground round the end of a ramp's run, plan frame: from <paramref name="before"/> metres up the run from the foot to
    /// <paramref name="after"/> metres past it, and <paramref name="side"/> metres beyond the lane each side.
    /// </summary>
    public RectPlan FootZone(float before, float after, float side)
    {
        float a0 = ZBottom - RunDir * before, a1 = ZBottom + RunDir * after;
        float lo = Math.Min(a0, a1), hi = Math.Max(a0, a1);
        return AlongX ? new RectPlan(lo, X0 - side, hi, X1 + side) : new RectPlan(X0 - side, lo, X1 + side, hi);
    }

    /// <summary>The rectangle it stands on, plan frame.</summary>
    public RectPlan Area(float before = 0, float after = 0)
    {
        float r0 = Math.Min(ZBottom, ZTop) - before, r1 = Math.Max(ZBottom, ZTop) + after;
        return AlongX ? new RectPlan(r0, X0, r1, X1) : new RectPlan(X0, r0, X1, r1);
    }
}

/// <summary>A landing partway up a storey (#571): the half landing a stairwell's flights turn on.</summary>
public sealed class LandingPlan
{
    public float X0 { get; set; }
    public float Z0 { get; set; }
    public float X1 { get; set; }
    public float Z1 { get; set; }
    /// <summary>Its height above its floor, as a fraction of the storey.</summary>
    public float Level { get; set; }
}

public sealed class FloorPlan
{
    public List<RoomPlan> Rooms { get; set; } = new();
    /// <summary>Openings in this floor's slab: the stair shaft from the floor below.</summary>
    public List<RectPlan> Holes { get; set; } = new();
    /// <summary>Flight rising from this floor to the next, if any.</summary>
    public FlightPlan? Flight { get; set; }
    /// <summary>
    /// More flights from this floor, one per stairwell of a block with several (#557). Kept
    /// apart from <see cref="Flight"/> so every plan with one stair reads as it always did.
    /// </summary>
    public List<FlightPlan> Flights { get; set; } = new();
    /// <summary>Every flight rising from this floor.</summary>
    public IEnumerable<FlightPlan> AllFlights() => Flight == null ? Flights : Flights.Prepend(Flight);
    /// <summary>Guard rails along hole edges, as (x0,z0)-(x1,z1) segments stored in a rect.</summary>
    public List<RectPlan> Rails { get; set; } = new();
    /// <summary>
    /// Open railings standing where a wall was left out (#680): a stair's edge on its passage. A
    /// segment as a rail's, drawn with balusters and a handrail, solid to walk against.
    /// </summary>
    public List<RectPlan> Guards { get; set; } = new();
    /// <summary>Half landings between this floor and the next (#571).</summary>
    public List<LandingPlan> Landings { get; set; } = new();
}

/// <summary>How a shop's or a bank's ground floor is planned (#3301): stored as a number, never renumber.</summary>
public enum GroundStyle { Corridor, OpenFront, CornerOffice, Small, SideOffice }

/// <summary>A bank's ground floor (#3301): stored as a number, never renumber.</summary>
public enum BankStyle { None, CounterHall, Advice, Village }

public enum FurnitureType
{
    Bed, SingleBed, Wardrobe, Nightstand, Sofa, CoffeeTable, Table, Chair, Counter, Fridge, Stove,
    Toilet, Sink, Bathtub, Desk, Shelf, ShopCounter, Rack, Crate, HayBale, Pew, Altar, Car,
    Blackboard, Tv, Rug, Workbench, Plant,
    Bell, Lectern, Cross, Dais,
    // stored plans hold these as numbers: new types go on the end
    GunLocker, Safe, PastorRat, FrontPew,
    // #213
    WashingMachine, Dryer, BunkBed, WineRack, Barrel, DrumKit, Piano, Keyboard, GuitarStand,
    AcousticFoam, CinemaScreen, Armchair, Bookcase, ToyBox, TellerDesk, VaultSafe, WaterTank,
    IroningBoard, Amplifier,
    // #273: a PAUSA vending machine (Loot/ShopService)
    VendingMachine,
    // #370: the church radio by the pastor rat
    ChurchRadio,
    // #497: industrial sites
    PalletRack, Pallet, BarrelStack, SackStack, Conveyor, Machine, Gantry, ToolChest, CarLift,
    TyreStack, OilDrum, Compressor, JerryCan, SafetySign, HardHatRack, FireExtinguisher, Locker,
    Forklift, ShowroomPlinth, TruckProp, DeskCounter, Whiteboard, TimeClock, Banner, FloorMarking,
    Bench,
    /// <summary>A bin of Blåhajs on the shop floor (#501): a wire basket heaped with plush sharks.</summary>
    BlahajBin = 83,
    // #557: apartment blocks
    Pillar, StorageCage, Mailboxes, BikeRack,
    // #822: a building site's office and mess room, and its toilet cabins
    CoffeeMachine, Heater, Urinal, PaperRoll, Mirror, CoatHook,
    // #1235: a bowling centre's lanes and settees, its counters, bar and games
    LanePair, Settee, ShoeCounter, ShoeRack, BallRack, BarCounter, BackBar, BarStool, PoolTable,
    Pinball, ArcadeCabinet, DartBoard,
    /// <summary>A bowling carpet's print (#1235): neon shapes scattered over a room's floor, walked over like paint.</summary>
    Confetti,
    // #1238: a cinema's halls, lobby and booth
    SeatingBank, MovieScreen, ExitSign, Porthole, BoxOffice, ConcessionStand, PosterFrame, Standee, Stanchions,
    Projector, ServerRack, FilmPlatter, BoothPanel,
    // #1240: an amusement arcade's machines and counters
    PrizeCounter, ChangeMachine, ClawMachine, Racer, SimPod, DanceMachine, DrumGame, BasketballGame, AirHockey,
    // #1242: restaurants, cafés, bars and clubs
    TableSet, BanquetteSet, HighTable, Kachelofen, PizzaOven, PastryCase, OrderCounter, KebabCounter, TableFootball,
    Jukebox, Stage, DjBooth, DanceFloor, CookLine,
    // #1250: a billiard hall's cues in their wall rack; an auditorium's loudspeakers and wall lights
    CueRack, Loudspeaker, WallSconce,
    /// <summary>A floor-level booth's raised floor (#1250): its projectionist's eyes at the viewing windows, steps up from its door.</summary>
    BoothDeck,
    // #1285: public toilets: a counter of basins, a hand dryer, the screen between urinals, an accessible WC's rails,
    // and the signs over the doorways
    SinkRow, HandDryer, UrinalScreen, GrabRail, WcSignWomen, WcSignMen, WcSignAll, WcSignAccessible,
    /// <summary>The steps from a hall's top walkway up to its service doorway into the booth (#1279).</summary>
    ServiceSteps,
    // #2000: a Moon colony's fittings (InteriorGenerator.ColonyFurniture, drawn by InteriorMeshBuilder.Colony), and a
    // box only walked against (something the building draws itself)
    ColonyBunk, ColonyLocker, GalleyCounter, MessTable, LabBench, MedBed, MedCabinet, GymMat, GymMachine, GymFrame,
    ColonyWorkbench, ColonyCrates, SuitRack, StoreRack, ColonyConsole, MapTable, HydroRack, CrateStack, BayPaint, HangarBench,
    ColonyLamp, ColonyScreen, Solid,
    // #2486: the decor of a custom interior (InteriorGenerator.Harmony, drawn by InteriorMeshBuilder.Decor): numbered from 400, so the
    // members other branches add after Solid do not move them
    Painting = 400, Curtains = 401, FloorLamp = 402, TableLamp = 403, Vase = 404, Candles = 405, WallClock = 406, WallShelf = 407,
    Bowl = 408, Aquarium = 409, Cushions = 410, PlantBig = 411, RoundRug = 412, RunnerRug = 413,
    // #3301: banks and shops (InteriorGenerator.Bank and .Shops, drawn by InteriorMeshBuilder.Commerce): from 500
    CashMachine = 500, DepositBoxes = 501, Gondola = 502, ChilledCabinet = 503, ProduceTable = 504, ClothesRail = 505,
    FittingCabin = 506, DisplayTable = 507, GlassCase = 508, SalonChair = 509, BikeStand = 510, Mannequin = 511,
    MagazineRack = 512,
    /// <summary>A beauty salon's bed (#3301).</summary>
    TreatmentBed = 513,
    /// <summary>A folding screen between two places (#3301).</summary>
    FoldingScreen = 514,
}

public sealed class FurniturePlan
{
    public FurnitureType Type { get; set; }
    public int Floor { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    /// <summary>Quarter turns; 0 means the piece's back faces −Z.</summary>
    public int Turns { get; set; }
    /// <summary>
    /// A turn in radians on top of <see cref="Turns"/> (#2000: the hub's consoles stand 30° off its diagonals). Left out of
    /// the JSON when 0.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float Angle { get; set; }
    public float W { get; set; }
    public float D { get; set; }
    public float H { get; set; }
    /// <summary>Height of its base above the floor: an altar on the chancel step, a bell in its frame.</summary>
    public float Lift { get; set; }
    /// <summary>
    /// Which look a decor piece has (#2486): the low 4 bits pick its room's palette, the next 4 its shape or motif (a painting's picture, a plant's
    /// species, a rug's pattern). 0 for everything else; left out of the JSON then.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Look { get; set; }
}

/// <summary>
/// An elevator (#557): one cabin running in a shaft through floors <see cref="Bottom"/> to
/// <see cref="Top"/>. On each of them the cabin's rectangle is a <see cref="RoomType.Elevator"/>
/// room whose sliding doors open on side <see cref="DoorSide"/>. The ride is a teleport: the
/// cabin is at one floor at a time (server state), and everyone in it is moved together.
/// </summary>
public sealed class LiftPlan
{
    public float X0 { get; set; }
    public float Z0 { get; set; }
    public float X1 { get; set; }
    public float Z1 { get; set; }
    public int Bottom { get; set; }
    public int Top { get; set; }
    public Side DoorSide { get; set; }
    /// <summary>Middle of the doorway along its wall, interior-local, as <see cref="OpeningPlan.Center"/>.</summary>
    public float DoorCenter { get; set; }
    public float DoorWidth { get; set; }
    public float DoorTop { get; set; }

    public bool Serves(int floor) => floor >= Bottom && floor <= Top;

    /// <summary>Height of the call button and of the middle of the cabin's panel above the floor.</summary>
    public const float ButtonHeight = 1.15f;

    /// <summary>Unit vector out of the cabin through its doors, onto the landing (interior-local X, Z).</summary>
    public (float X, float Z) Outward => DoorSide switch
    {
        Side.Front => (0, -1),
        Side.Back => (0, 1),
        Side.Left => (-1, 0),
        _ => (1, 0),
    };

    /// <summary>
    /// A point on the door wall: <paramref name="along"/> metres from the doorway's middle (toward
    /// +X or +Z), <paramref name="y"/> up, <paramref name="off"/> out onto the landing from the
    /// cabin's rectangle edge.
    /// </summary>
    public Godot.Vector3 WallPoint(float along, float y, float off) => DoorSide switch
    {
        Side.Front => new(DoorCenter + along, y, Z0 - off),
        Side.Back => new(DoorCenter + along, y, Z1 + off),
        Side.Left => new(X0 - off, y, DoorCenter + along),
        _ => new(X1 + off, y, DoorCenter + along),
    };

    /// <summary>Where the call button is along the door wall, from the doorway's middle.</summary>
    public float CallAlong => DoorWidth / 2 + 0.28f;

    /// <summary>The call button on the landing of the floor standing at <paramref name="y0"/>, interior-local.</summary>
    public Godot.Vector3 CallPoint(float y0) => WallPoint(CallAlong, y0 + ButtonHeight, InteriorGenerator.WallInset + 0.03f);

    /// <summary>
    /// The wall the cabin's button panel hangs on, beside the doors, as a unit normal pointing
    /// into the cabin.
    /// </summary>
    public (float X, float Z) PanelNormal => DoorSide switch
    {
        Side.Front or Side.Back => (-1, 0),
        _ => (0, -1),
    };

    /// <summary>The middle of the cabin's panel at height <paramref name="y"/>, on its wall's face, near the doors.</summary>
    public Godot.Vector3 PanelPoint(float y)
    {
        float w = InteriorGenerator.WallInset;
        return DoorSide switch
        {
            Side.Front => new(X1 - w, y, Z0 + 0.45f),
            Side.Back => new(X1 - w, y, Z1 - 0.45f),
            Side.Left => new(X0 + 0.45f, y, Z1 - w),
            _ => new(X1 - 0.45f, y, Z1 - w),
        };
    }

    /// <summary>The panel's height for <paramref name="buttons"/> buttons, one above the other.</summary>
    public static float PanelHeight(int buttons) => Math.Max(0.4f, 0.08f * buttons + 0.12f);

    /// <summary>
    /// Button <paramref name="index"/> (0 = the bottom floor, <see cref="Bottom"/>) on the panel of
    /// the cabin standing on the floor at height <paramref name="y0"/>, interior-local.
    /// </summary>
    public Godot.Vector3 ButtonPoint(float y0, int index)
    {
        float h = PanelHeight(Top - Bottom + 1);
        var (nx, nz) = PanelNormal;
        return PanelPoint(y0 + ButtonHeight) + new Godot.Vector3(nx * 0.02f, -h / 2 + 0.1f + 0.08f * index, nz * 0.02f);
    }
    public bool Contains(float x, float z, float margin = 0) =>
        x > X0 - margin && x < X1 + margin && z > Z0 - margin && z < Z1 + margin;
}

/// <summary>
/// A door with a real leaf inside the building (#557): a flat's front door off the stairwell.
/// It hangs in the doorway of room <see cref="Room"/> (the flat's side) on floor
/// <see cref="Floor"/>, and swings into that room. Its open state is server state, like a
/// street door's; a <see cref="Locked"/> one is cracked with the dial first.
/// </summary>
public sealed class InnerDoorPlan
{
    public int Floor { get; set; }
    public int Room { get; set; }
    public Side Side { get; set; }
    public float Center { get; set; }
    public float Width { get; set; }
    public float Top { get; set; }
    /// <summary>The sill over its floor, m: 0 for a flat's door; a cinema's service door is up a few steps (#1279).
    /// Left out of the JSON at 0, so a flat's plan is byte for byte what it was (the door baseline hashes it).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float Bottom { get; set; }
    /// <summary>The flat it closes (<see cref="RoomPlan.Unit"/>), -1 for none.</summary>
    public int Unit { get; set; }
    public bool Locked { get; set; }
    /// <summary>A staff door's lock (#3301, <see cref="StaffDoorLock"/>): <see cref="Room"/> is the staff side. Left out of the JSON at None.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public DoorLock Lock { get; set; }
}

/// <summary>
/// One way in: a real door outside and the doorway it arrives at inside. A church has one per
/// solid (nave, tower), a long block or a warehouse one per facade door (#498), a house one.
/// </summary>
public sealed class EntrancePlan
{
    /// <summary>Key of the door this is (<see cref="DoorKey"/> text, what <see cref="DoorIndex"/> hands out).</summary>
    public string Door { get; set; } = "";
    /// <summary>Middle of the doorway on the inside wall line, interior-local, on its floor (<see cref="Level"/>).</summary>
    public float X { get; set; }
    public float Z { get; set; }
    /// <summary>Unit direction into the room, interior-local.</summary>
    public float InX { get; set; }
    public float InZ { get; set; }
    public float Width { get; set; }

    // the real door, tile-local
    public float DoorX { get; set; }
    public float DoorY { get; set; }
    public float DoorZ { get; set; }
    public float DoorOutX { get; set; }
    public float DoorOutZ { get; set; }
    public float DoorWidth { get; set; }
    public float DoorHeight { get; set; }

    /// <summary>How this door's leaf moves (<see cref="DoorSpot.Hang"/>, #498).</summary>
    public DoorHang Hang { get; set; }

    /// <summary>Whether a ground vehicle is driven through it (<see cref="DoorSpot.Vehicle"/>).</summary>
    public bool Vehicle { get; set; }

    /// <summary>
    /// Storeys above the ground floor its doorway is on (#827): a raised door, its sill at that
    /// floor's height on the facade, as a site office's upper containers have off their walkway.
    /// 0 is the ground floor in every plan, cellar or not (the plan floor is
    /// <see cref="InteriorLayout.Below"/> + this). Not written when 0, so a ground entrance's JSON is
    /// byte for byte what it was, and a plan stored before reads as 0.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Level { get; set; }

    /// <summary>Its leaf is an estate stairwell's glazed one (<see cref="DoorSpot.Entrance"/>, #3145).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Glazed { get; set; }

    /// <summary>The stairwell's letterboxes hang outside beside this door (#3145), so its lobby has none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BoxesOutside { get; set; }
}

/// <summary>
/// Everything needed to rebuild one building's interior and to walk back out of it: the plan,
/// where it sits under the building, and where the real front door is. It is what the server
/// stores and sends, so it must never depend on anything the client computes for itself.
/// </summary>
public sealed class InteriorLayout
{
    /// <summary>
    /// Bumped whenever the generator changes enough that old plans should be regenerated. Take the next
    /// number last, when merging main just before the PR goes ready, one above main's, and add one line below.
    /// Two branches never share a number: a version going backwards regenerates the plans saved under the
    /// higher one and then collides when it is reissued. The history, oldest first:
    /// <list type="bullet">
    /// <item>2: doors on the wall cross-section, not the triangle extent</item>
    /// <item>3: Garage kind</item>
    /// <item>4: big barn doors</item>
    /// <item>5: barn doors nearly wall-sized</item>
    /// <item>6: garages driven into</item>
    /// <item>7: room/kind-aware furnishing, gun lockers and safes (#165)</item>
    /// <item>8: room variety, basements with shelters, banks (#213)</item>
    /// <item>9: the pastor rat by every altar (#241)</item>
    /// <item>10: the rat's congregation in the front pews</item>
    /// <item>11: shops (a counter guaranteed, garages' too) and PAUSA vending machines (#273)</item>
    /// <item>12: the church radio by the rat (#370)</item>
    /// <item>13: industrial sites — warehouses, works, depots, body shops and dealerships (#497)</item>
    /// <item>14: a doorway per facade door, so big buildings have several (#498)</item>
    /// <item>15: every main door kept under its own eave, and the opening inside it the same hole (#509)</item>
    /// <item>16: IKEA stores at their nine real locations, with bins of Blåhajs (#501)</item>
    /// <item>17: apartment blocks, a stairwell and elevator per entrance, flats, a shared basement (#557)</item>
    /// <item>18: flats' living rooms and bedrooms on a facade, stairwells with half landings (#571)</item>
    /// <item>19: a door driven through keeps its full width inside, so a loading bay is not a 1.8 m hole (#531)</item>
    /// <item>20: a bedroom, bathroom or WC has one door, wider corridors (#576)</item>
    /// <item>21: apartment blocks follow the building's outline, wing by wing (#577)</item>
    /// <item>22: a hall's forklift is the size of the real, drivable machine (#630)</item>
    /// <item>23: a block of flats' underground garage has its ramp down to the car park (#558)</item>
    /// <item>24: ramp-first garages, a ramp square to the front wall or along the facade beside a single stairwell (#694)</item>
    /// <item>25: a studio under 5.7 m deep keeps its kitchenette at least 1.2 m (#694)</item>
    /// <item>26: open stairwells with a railing, TVs facing the sofa, furniture that leaves a way through (#680)</item>
    /// <item>27: a building site's interior is its site office and its toilet cabins (#822)</item>
    /// <item>28: a site office's upper containers through raised doors off its gallery (#827)</item>
    /// <item>29: bowling centres at their real places (#1235)</item>
    /// <item>30: cinemas at their real places (#1238)</item>
    /// <item>31: amusement arcades at their real places (#1240)</item>
    /// <item>32: restaurants, cafés, bars and clubs take ground-floor rooms (#1242)</item>
    /// <item>33: a cooking venue's kitchen and WC walled off its room, big guest rooms split, varied tables, billiard halls, fuller foyers and arcades (#1250)</item>
    /// <item>34: guest rooms split until none is a hall, booth-side portholes, billiard halls of a hall's size (#1250)</item>
    /// <item>38: public toilets by gender in restaurants, cafés, bars and clubs, sized to the space (#1285)</item>
    /// <item>39: rooms follow the building's outline, angled facades included (#1290)</item>
    /// <item>40: dining venues and shop units entered by their own street doors, wide shops cut into units, compact toilets where space is short (#1292)</item>
    /// <item>41: shop units under the flats of a town centre's streets, glazed fronts round shops' main doors, OSM shops (#2261)</item>
    /// <item>42: the ground floor lifted to the street in front of it, storeys counted from it (#2271)</item>
    /// <item>43: storeys keep the whole solid's height on the lifted floor (#2271)</item>
    /// <item>44: town blocks the cadastre files as a shed, garage or works are planned as buildings of unknown use (#2385)</item>
    /// <item>45: narrow and door-only shopfronts, units on crooked old-town rows (#2432)</item>
    /// <item>46: shop units on a town street's every 15 m: units through to a back street with a door each side, units whose facade stands out in front of the plan, more shops on side streets (#2573)</item>
    /// <item>47: shop units on a facade's whole runs, their doors slid to where the glass fits, a glazed side door on a corner shop's other street (#2715)</item>
    /// <item>48: doors only where the wall behind them stands, some moved or gone (#3070)</item>
    /// <item>49: a flat's WC and bathroom capped, box rooms and hall niches from what they give up; storeys of 2.7 m on facade and inside (#3128)</item>
    /// <item>50: storeys raised to 2.7 m fill 99 % of a flat roof's wall (#3128)</item>
    /// <item>51: a doorway behind every shop's own door, up to 6 m from its door on a set-back or slanted front (#3095)</item>
    /// <item>52: a city block's plan whole to 200 m, shop units along every street wall of it, tall houses and offices holding mapped shops planned as shop units (#3024)</item>
    /// <item>53: castles, IKEA stores and hand-made interiors found on the leaves (#3269)</item>
    /// <item>54: a stairwell behind each register entrance of an estate block, glazed doors, letterboxes outside (#3145)</item>
    /// <item>55: Swiss venues matched on the leaves: their dining rooms, halls and own street doors (#3236)</item>
    /// <item>56: banks in three layouts and a layout per kind of shop, from the door's front (#3301)</item>
    /// </list>
    /// </summary>
    public const int CurrentVersion = 56;

    public int Version { get; set; } = CurrentVersion;
    public string Key { get; set; } = "";
    public BuildingKind Kind { get; set; }
    public BuildingType Type { get; set; }
    /// <summary>What the building sells, if it is a shop (#273, <c>Loot.ShopTables.TypeFor</c>); its counter is the shop.</summary>
    public Loot.ShopType Shop { get; set; }
    /// <summary><see cref="BuildingGroup.Fingerprint"/> of the group planned together, "" for one solid.</summary>
    public string Group { get; set; } = "";

    // fingerprint of the source building: a rebuilt .bldg invalidates stored plans
    public int TriangleCount { get; set; }
    public float MinY { get; set; }
    public float MaxY { get; set; }

    // footprint, tile-local
    public float CenterX { get; set; }
    public float CenterZ { get; set; }
    public float Yaw { get; set; }
    public float Width { get; set; }
    public float Depth { get; set; }

    // the real door, tile-local
    public float DoorX { get; set; }
    public float DoorY { get; set; }
    public float DoorZ { get; set; }
    public float DoorOutX { get; set; }
    public float DoorOutZ { get; set; }
    public float DoorWidth { get; set; }
    /// <summary>
    /// The facade door's height as the footprint settled it, under the eave
    /// (<see cref="BuildingFootprint.FitUnderEave"/>). Carried so a single-door plan's entrance
    /// knows it too and the opening outside matches the one inside (#509).
    /// </summary>
    public float DoorHeight { get; set; }

    public float StoreyHeight { get; set; }
    /// <summary>Interior X of the entry door on the front wall.</summary>
    public float EntryX { get; set; }
    public float EntryWidth { get; set; }

    public List<FloorPlan> Floors { get; set; } = new();
    /// <summary>
    /// How many of <see cref="Floors"/> are below ground (a cellar): floor <c>i</c> stands at
    /// <see cref="FloorY"/>(i), and the entrances are on floor <see cref="Below"/>.
    /// </summary>
    public int Below { get; set; }
    public List<FurniturePlan> Furniture { get; set; } = new();
    /// <summary>Every way in. Empty on single-door plans, which use the fields above instead.</summary>
    public List<EntrancePlan> Entrances { get; set; } = new();
    /// <summary>Elevators (#557).</summary>
    public List<LiftPlan> Lifts { get; set; } = new();
    /// <summary>Doors with a leaf inside the building: flats' front doors (#557).</summary>
    public List<InnerDoorPlan> InnerDoors { get; set; } = new();

    /// <summary>
    /// <see cref="HouseLayout.Hash"/> of the owner-drawn layout it was planned from (#1186), "" for a generated plan:
    /// an approval, a new version or a withdrawal makes a stored plan stale. Null on a generated plan and then left out
    /// of the JSON, so a generated plan's bytes are what they were before (the door baseline hashes them).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? House { get; set; }

    /// <summary>
    /// Built where its building stands, walked into in place (#2000: a Moon colony's module), not 3 km under it behind a
    /// door portal: no street doors, so <see cref="AllEntrances"/> is only <see cref="Entrances"/> (none).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool InPlace { get; set; }

    /// <summary>A Moon colony's theme (<c>ColonyTheme</c>) for its fittings' colours (#2000); null on the Earth.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Colony { get; set; }

    /// <summary>
    /// The register facts a stored plan was made from (<see cref="FactsOf"/>, #3104): a rebuilt tile can keep a solid's triangles
    /// and call it an apartment block where it was a garage. Set where a plan is stored, null on one fresh from the generator.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Facts { get; set; }

    /// <summary>An estate block's register entrances count too (#3145, <see cref="EstateRule.EntrancePrint"/>): its doors stand at them, and
    /// a plan made before the tile had addresses, or before one moved, would have others behind the same names.</summary>
    public static string FactsOf(Building b) => EstateRule.EntrancePrint(b) is { Length: > 0 } doors ? $"{b.Kind}|{b.Floors}|{doors}" : $"{b.Kind}|{b.Floors}";

    /// <summary>Whether a plan read back from the store is still this building's.</summary>
    public bool StillOf(Building b, string group) => Facts == FactsOf(b) && Matches(b, group);

    public bool Matches(Building b, string group) =>
        Version == CurrentVersion && TriangleCount == b.TriangleCount && Group == group
        && Math.Abs(MinY - b.FloorY) < 0.01f && Math.Abs(MaxY - b.MaxY) < 0.01f
        && HouseLayouts.Current(b.Egid, House);

    /// <summary>Height of a floor's surface in the interior frame: the ground floor is 0, a cellar below it.</summary>
    public float FloorY(int floor) => (floor - Below) * StoreyHeight;

    /// <summary>The ground floor: the one the entrances are on, but for a raised one (<see cref="EntrancePlan.Level"/>).</summary>
    public FloorPlan GroundFloor => Floors[Math.Min(Below, Floors.Count - 1)];

    /// <summary>The plan floor an entrance's doorway is on (#827): the ground floor plus its <see cref="EntrancePlan.Level"/>.</summary>
    public int EntranceFloor(EntrancePlan e) => Below + e.Level;

    /// <summary>
    /// The height of an entrance's sill in the interior frame (#827): its floor's, 0 on the ground
    /// floor (exactly the 0 every ground doorway has always stood at).
    /// </summary>
    public float EntranceY(EntrancePlan e) => e.Level == 0 ? 0f : FloorY(EntranceFloor(e));

    /// <summary>The rooms of an entrance's floor, or none when the plan has no such floor.</summary>
    public IReadOnlyList<RoomPlan> EntranceRooms(EntrancePlan e)
    {
        int f = EntranceFloor(e);
        if (e.Level == 0) return Floors.Count == 0 ? Array.Empty<RoomPlan>() : GroundFloor.Rooms;
        return f >= 0 && f < Floors.Count ? Floors[f].Rooms : Array.Empty<RoomPlan>();
    }

    /// <summary>Whether any entrance is raised above the ground floor (#827).</summary>
    public bool HasRaisedEntrance() => Entrances.Any(e => e.Level != 0);

    public bool IsBank => Type == BuildingType.Bank;

    /// <summary>How a shop's or a bank's own ground floor is laid out (#3301), Corridor everywhere else. Left out of the JSON then.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public GroundStyle GroundPlan { get; set; }

    /// <summary>Whether the footprint could take a plan without the corridor (#3301), for <c>--commercecheck</c>; not stored.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool OpenFits { get; set; }

    /// <summary>Why it has the corridor after all, for <c>--commercecheck</c>; not stored.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? CorridorWhy { get; set; }

    /// <summary>Which of the three bank layouts its ground floor has (#3301), None outside a bank. Left out of the JSON then.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public BankStyle BankStyle { get; set; }

    /// <summary>
    /// Whether money moves somewhere in this plan (#3301): it holds a teller desk, as a bank does and a block with a bank
    /// unit. A method, so it is not written to the JSON; a loop, as the prompt asks it every frame.
    /// </summary>
    public bool HasTeller()
    {
        foreach (var f in Furniture)
            if (f.Type == FurnitureType.TellerDesk) return true;
        return false;
    }

    /// <summary>The kind its facade is dressed as (BuildingMeshBuilder.KindOf): a church as a church.</summary>
    public BuildingKind DressedKind() => Type == BuildingType.Church ? BuildingKind.Sacral : Kind;

    /// <summary>The ways in; a single-door plan's one entrance is built from its front-door fields.</summary>
    public IReadOnlyList<EntrancePlan> AllEntrances() => Entrances.Count > 0 || InPlace ? Entrances : new[]
    {
        new EntrancePlan
        {
            Door = Key, X = EntryX, Z = -Depth / 2, InX = 0, InZ = 1, Width = EntryWidth,
            DoorX = DoorX, DoorY = DoorY, DoorZ = DoorZ, DoorOutX = DoorOutX, DoorOutZ = DoorOutZ,
            DoorWidth = DoorWidth, DoorHeight = DoorHeight,
            Hang = DoorBudget.HangFor(DressedKind()),
            Vehicle = DoorBudget.VehicleFor(DressedKind()),
        },
    };

    /// <summary>
    /// The entrance behind exactly this door, or null. A facade door whose doorway the plan could
    /// not fit (#498) has none, and reads as locked: better than opening a portal onto another
    /// door's doorway.
    /// </summary>
    public EntrancePlan? EntranceOf(string door) => AllEntrances().FirstOrDefault(e => e.Door == door);

    /// <summary>The entrance behind a given door, or the main one.</summary>
    public EntrancePlan EntranceFor(string door) => EntranceOf(door) ?? AllEntrances()[0];

    /// <summary>
    /// Width and head height of the doorway an entrance arrives at: the entry cut nearest to it on
    /// its floor (the ground floor but for a raised door, #827). The door leaf and the door portal
    /// are sized from it.
    /// </summary>
    public (float Width, float Top) OpeningOf(EntrancePlan e)
    {
        var at = new Godot.Vector2(e.X, e.Z);
        (float Width, float Top) best = (e.Width, 2.1f);
        float bestD = float.MaxValue;
        if (Floors.Count == 0) return best;
        foreach (var r in EntranceRooms(e))
            foreach (var o in r.Openings)
            {
                if (o.Kind != OpeningKind.Entry) continue;
                var p = r.WallFrame(o).At;
                float d = p.DistanceTo(at);
                if (d < bestD) { bestD = d; best = (o.Width, o.Top - o.Bottom); }
            }
        return best;
    }

    /// <summary>
    /// The room a piece of furniture stands in: the room of its floor holding its centre, or a
    /// taller room from a floor below reaching up into it (a nave). Null if none does.
    /// </summary>
    public RoomPlan? RoomOf(FurniturePlan f)
    {
        for (int fl = Math.Min(f.Floor, Floors.Count - 1); fl >= 0; fl--)
            foreach (var r in Floors[fl].Rooms)
                if (fl + r.Span > f.Floor && r.Holds(f.X, f.Z))
                    return r;
        return null;
    }

    /// <summary>Clear height of a room: its storeys less the slab under the floor above.</summary>
    public float ClearOf(RoomPlan r) =>
        r.Clear > 0 ? r.Clear : r.Span * StoreyHeight - InteriorGenerator.Slab;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static InteriorLayout? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<InteriorLayout>(json, Json); }
        catch (JsonException) { return null; }
    }

    public byte[] ToCompressed()
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(ToJson());
            z.Write(bytes, 0, bytes.Length);
        }
        return ms.ToArray();
    }

    public static InteriorLayout? FromCompressed(byte[] data)
    {
        try
        {
            using var z = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress);
            using var r = new StreamReader(z, Encoding.UTF8);
            return FromJson(r.ReadToEnd());
        }
        catch (InvalidDataException) { return null; }
    }
}
