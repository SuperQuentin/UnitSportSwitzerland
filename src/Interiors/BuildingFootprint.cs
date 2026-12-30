using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// Where one of a building's front doors is, in tile-local metres (X east, Y altitude, Z south —
/// the frame the building triangles and the chunk node share). <see cref="Outward"/> is horizontal.
/// </summary>
public readonly record struct DoorSpot(int Index, Vector3 Position, Vector3 Outward, float Width, float Height)
{
    /// <summary>A stoop of this many steps down from the sill to the ground in front (#1417); 0 for a door level with its ground.</summary>
    public int Steps { get; init; }

    /// <summary>The rise of each step of the stoop, metres (at most <see cref="BuildingFootprint.MaxStoopRise"/>).</summary>
    public float Rise { get; init; }

    /// <summary>The form of a housing estate's stairwell entrance (#3145): its leaf is glazed, a panel and its dressing stand round it. Null on every other door.</summary>
    public Terrain.EstateEntrance.Shape? Entrance { get; init; }

    /// <summary>The wall an estate entrance's panel covers, along the entrance's +X (right, seen from the street) from the door's
    /// middle, m: a shop's glass beside it ends there. Both 0 without one.</summary>
    public float PanelFrom { get; init; }
    public float PanelTo { get; init; }

    /// <summary>Which of its building's doors this is: 0 the main one, 1 and up the extra ones (#498).</summary>
    public int Slot { get; init; }

    /// <summary>
    /// How this door's leaf moves, which is a fact about the door and not about its building
    /// (#498): a barn's side door is <see cref="DoorHang.Inward"/> on an Agricultural building.
    /// </summary>
    public DoorHang Hang { get; init; }

    /// <summary>
    /// Whether a ground vehicle is driven through this door: a barn's or a garage's main door, or
    /// a loading bay. Never a pedestrian side door, however big the barn it is on.
    /// </summary>
    public bool Vehicle { get; init; }

    /// <summary>
    /// What joins a garage door to the road in front of it (#558): a pavement with bollards or an
    /// access road. <see cref="LinkKind.None"/> (the default) on every other door.
    /// </summary>
    public GarageLink Link { get; init; }

    /// <summary>The ramp behind a garage door (#694): square to the front wall or along the facade; none on every other door.</summary>
    public GarageRule.RampKind Ramp { get; init; }

    /// <summary>Along the facade, which way the descent runs: +1 toward +X of the plan frame (the garage at its low end), -1 the other way.</summary>
    public int RampDir { get; init; }

    /// <summary>The building's kind, so door consumers need not keep the tile.</summary>
    public BuildingKind Kind { get; init; }
    /// <summary>A bank (<see cref="BuildingFootprint.IsBank"/>): a sign over the door, a teller desk inside.</summary>
    public bool Bank { get; init; }
    /// <summary>What it sells, if it is a shop (#273, <see cref="BuildingFootprint.ShopOf"/>): a sign over the door, a counter inside.</summary>
    public Loot.ShopType Shop { get; init; }

    /// <summary>
    /// The entertainment venue the building is (#1232): one more than its index for <see cref="Venues.At"/>,
    /// 0 for none (so a default spot is none). On the main door, like <see cref="Shop"/>: its neon sign hangs there;
    /// a dining venue with a door of its own (<see cref="Unit"/>, #1292) is on that door instead, each venue on one door.
    /// </summary>
    public int Venue { get; init; }

    /// <summary>
    /// The top of the door's building, m, as <see cref="Position"/>'s Y (#1250): a hall venue's big sign
    /// stands under it. Set on main doors carrying a <see cref="Venue"/>; 0 elsewhere.
    /// </summary>
    public float Top { get; init; }

    /// <summary>Whether the venue on this door is a hall that takes its whole building (<see cref="Venues.WholeBuilding"/>): a blind box with a glazed entrance.</summary>
    public bool WholeHall { get; init; }

    /// <summary>
    /// The straight run of wall the door stands in the middle of, m (0 when it stands on a curved
    /// wall's piece): how wide a hall's glazed entrance can be (#1250). Not part of its key.
    /// </summary>
    public float Run { get; init; }

    /// <summary>
    /// A door of its own unit (#1292): a shop unit's under flats, or a dining venue's (<see cref="Venue"/> says
    /// which). It opens straight into that unit's room, never into a stairwell, and builds no stairwell of its own.
    /// </summary>
    public bool Unit { get; init; }

    /// <summary>
    /// The width of the glazed front round the door (#1292), m, centred on it along its wall: the unit's room
    /// as wide as it is on the street. 0 for none. Not part of its key.
    /// </summary>
    public float Span { get; init; }

    /// <summary>The top of that front's glass over the door's foot (#1292), m: <see cref="VenueFront.Top"/>, under the ground storey's ceiling.</summary>
    public float FrontTop { get; init; }

    /// <summary>
    /// What the shop behind this door's glazed front is (#2261, <see cref="StreetShops"/>): its sign, its awning and what stands
    /// outside. <see cref="ShopFrontKind.None"/> on every door with no shop front (a venue's door shows the venue). Not part of its key.
    /// </summary>
    public ShopFrontKind Front { get; init; }

    /// <summary>
    /// What kind of place the door stands in (<see cref="StreetShops.PlaceAt"/>, S1's stand-in): an old town's shops hang projecting
    /// signs and its houses flags (#2278, street life S8). Set on every door <c>ComputeDoors</c> gives a footprint; not part of its key.
    /// </summary>
    public SettlementClass Place { get; init; }

    /// <summary>The top of the door's building, m, as <see cref="Position"/>'s Y: what a flag or a sign on its facade stays under. 0 where unknown.</summary>
    public float BuildingTop { get; init; }

    /// <summary>
    /// Storeys above its building's ground floor the door opens onto (#827): a site office's upper
    /// container, off its walkway. 0, the ground floor, on every other door. Not part of its key.
    /// </summary>
    public int Level { get; init; }

    public DoorKey KeyIn(TileId tile) => new(tile.E, tile.N, Index, Slot);
}

/// <summary>
/// A building's plan-view box and its door, derived from nothing but its wall triangles. The
/// <c>.bldg</c> format carries no outline, no orientation and no entrance, so all three are
/// reconstructed here — deterministically, because every client draws the door from this and
/// the server checks entry requests against it.
/// </summary>
public sealed record Footprint(
    BuildingKey Key, BuildingKind Kind,
    Vector2 Center, Vector2 AxisU, float Width, float Depth,
    DoorSpot Door)
{
    /// <summary>
    /// The building's other doors (#498), slot 1 and up: more entrances along a long facade and a
    /// side or back door, all of them plain pedestrian doors. Empty on a house or a shed.
    /// </summary>
    public IReadOnlyList<DoorSpot> Extra { get; init; } = Array.Empty<DoorSpot>();

    /// <summary>The shop the region's map names in this building (#2229, <see cref="ShopPoints"/>); None where it names none.</summary>
    public Loot.ShopType OsmShop { get; init; }

    /// <summary>
    /// A block of flats whose ground floor is shop units (#2261, <see cref="StreetShops.GroundShops"/>): it faces a street of a town
    /// centre or holds a mapped shop, so it is planned as shops under flats (<see cref="BuildingType.MixedUse"/>).
    /// </summary>
    public bool GroundShops { get; init; }

    /// <summary>
    /// The plan box's back wall faces a street or lane too (#2573): an old town's row between two streets. Its shop units run
    /// through to the back as one sales floor, and a unit reaching the back wall gets a second street door there
    /// (<see cref="BuildingFootprint"/>'s own doors); a deep block's back strip is shops too.
    /// </summary>
    public bool StreetBack { get; init; }

    /// <summary>
    /// Whether a street or lane runs along the plan's left (-U) or right (+U) end wall too (#3024): a deep block's shop units go
    /// along it (<see cref="InteriorGenerator.EndDepth"/>).
    /// </summary>
    public bool StreetLeft { get; init; }
    public bool StreetRight { get; init; }

    /// <summary>
    /// Its doors stand at an estate block's register entrances (#3145): the planner builds a stairwell behind each, with one flat
    /// or shop between two, instead of spacing them for the rooms.
    /// </summary>
    public bool RegisterDoors { get; init; }

    /// <summary>Its main door stands at its register entrance (#3267): a drawn plan's way in follows it there.</summary>
    public bool AtEntrance { get; init; }
    /// <summary>A block whose main door stays at the street, its register entrance costing it its shops or its way in (#3267).</summary>
    public bool KeptStreetDoor { get; init; }

    /// <summary>Every door of the building, the main one first.</summary>
    public IEnumerable<DoorSpot> Doors => Extra.Count == 0 ? [Door] : Extra.Prepend(Door);

    /// <summary>Back of the building, i.e. away from the door, horizontal unit (x, z).</summary>
    public Vector2 AxisV => new(-AxisU.Y, AxisU.X);

    /// <summary>
    /// Yaw of the interior frame: local +X maps to <see cref="AxisU"/>, local +Z to
    /// <see cref="AxisV"/>, which is a proper rotation (X × Y = Z) by construction.
    /// </summary>
    public float Yaw => Mathf.Atan2(-AxisU.Y, AxisU.X);

    /// <summary>The door's position along the entry wall, in interior-local X.</summary>
    public float EntryX
    {
        get
        {
            var d = new Vector2(Door.Position.X, Door.Position.Z) - Center;
            float half = Width * 0.5f - Door.Width * 0.5f - 0.35f;
            return half <= 0 ? 0 : Mathf.Clamp(d.Dot(AxisU), -half, half);
        }
    }
}

public static partial class BuildingFootprint
{
    /// <summary>
    /// Whether a building is a bank (#213). The data has no banks, so about one shop or office
    /// building in five of some size is one, by a stable hash of its key: a pure function of the tile,
    /// so the server's plan and every client's door sign agree without sending anything.
    /// </summary>
    public static bool IsBank(Footprint fp) => IsBank(fp.Key.ToString(), fp.Kind, fp.Width, fp.Depth);

    /// <summary>
    /// <see cref="IsBank(Footprint)"/> before the footprint exists: the garage door is placed in
    /// <see cref="Compute"/>, which has to know the generator will not plan the block as a bank
    /// (a bank has no ramp, and its garage door would read as locked, #558).
    /// </summary>
    public static bool IsBank(string key, BuildingKind kind, float width, float depth) =>
        kind == BuildingKind.Commercial && width * depth >= 60f && Math.Min(width, depth) >= 6f
        && (uint)InteriorGenerator.StableHash(key + "|bank") % 5 == 0;

    /// <summary>
    /// A building's shop (#273), the same pure function of the tile as <see cref="IsBank"/>, so the
    /// server's plan (<see cref="InteriorLayout.Shop"/>) and every client's door sign agree.
    /// <paramref name="rural"/>: its tile is countryside (<see cref="Loot.ShopTables.IsRural"/>). A shop the map names in it
    /// (#2229, <see cref="Footprint.OsmShop"/>) decides what a shop building sells; it makes no shop of a building the hash
    /// would not (a house, a bank).
    /// </summary>
    public static Loot.ShopType ShopOf(Footprint fp, bool rural)
    {
        var drawn = Loot.ShopTables.TypeFor(fp.Key.ToString(), fp.Kind, fp.Width * fp.Depth, IsBank(fp), rural);
        return drawn != Loot.ShopType.None && fp.Kind == BuildingKind.Commercial && fp.OsmShop != Loot.ShopType.None ? fp.OsmShop : drawn;
    }

    /// <summary>Rooms need somewhere to stand; a 1.5 m shed is still entered, as a 3 m box.</summary>
    public const float MinSide = 3.0f;

    /// <summary>Beyond this the interior is clamped — a 300 m warehouse is one hall either way.</summary>
    public const float MaxSide = 120f;

    /// <summary>
    /// The longest side of a city block's plan, m (#3024): Geneva's blocks drawn as one solid run past <see cref="MaxSide"/>, and a plan
    /// cut short at both ends stood its end walls metres inside the street's, with no shop or doorway on them.
    /// </summary>
    public const float BlockMaxSide = 200f;

    /// <summary>The longest side this building's plan may have: a block of flats' or an unknown use's of three storeys or more, or any other's.</summary>
    internal static float SideMax(Building b) =>
        EndShops && (b.Kind is BuildingKind.Apartment or BuildingKind.Other) && InteriorGenerator.Storeys(b).Count >= 3 ? BlockMaxSide : MaxSide;

    /// <summary>A landmark store's entrance (#501): the glass front, as wide as a trolley crowd.</summary>
    public const float StoreDoorWidth = 7.0f, StoreDoorHeight = 3.4f;
    /// <summary>A hall venue's double glass door (#1235).</summary>
    public const float VenueDoorWidth = 2.4f;

    public static float DoorWidthFor(BuildingKind kind) => kind switch
    {
        BuildingKind.House or BuildingKind.Other => 1.0f,
        BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Civic or BuildingKind.Sacral => 1.8f,
        BuildingKind.Agricultural => 4.0f, // a barn's double door at the least, a hay wagon wide
        _ => 2.8f, // works, garages
    };

    /// <summary>A barn's pair spans its facade but for this much wall at each end, for the jambs.</summary>
    public const float BarnDoorMargin = 0.6f;

    /// <summary>However long the barn, its door stops here: a leaf is half of it, swinging out.</summary>
    public const float MaxBarnDoorWidth = 10f;

    /// <summary>
    /// Any door stops this far under the eave, for the lintel: on the long side the eave is the
    /// wall plate, on a gable end the level the slopes start from, so the door's top corners stay
    /// on wall instead of poking through the roof. A barn's door was the first to obey it (#135).
    /// </summary>
    public const float DoorUnderEave = 0.35f;

    /// <summary>
    /// No door is planned shorter than this, even under a very low eave: below it a doorway is a
    /// hatch, not a way in. A wall that cannot clear the kind's own door height is demoted
    /// (<see cref="LowWallPenalty"/>) so a taller wall takes the door where the building has one.
    /// </summary>
    public const float MinDoorHeight = 2.0f;

    /// <summary>
    /// A door, and the glass round it, only where the wall behind stands as high as it does (#3070, <see cref="DoorWall"/>);
    /// <c>--no-doorwalls</c> turns it off, for a comparison.
    /// </summary>
    public static bool WallsBehind = !Core.CmdArgs.Has("--no-doorwalls");

    /// <summary>What a main door gives up to stand elsewhere on its own wall, where the wall is high enough (#3070).</summary>
    private const float SlidePenalty = 0.3f;

    /// <summary>How far a low building's main door may stand over its wall, m, where no wall of it is a door high (#3070): a shed keeps its way in.</summary>
    private const float LowShedSlack = 0.25f;

    /// <summary>Metres: how far in front of a door the ground is read (#1417), and the most of a wide door's half width that is spread to the jambs.</summary>
    public const float FrontReach = 0.8f, MaxJambReach = 1.5f;

    /// <summary>Metres: ground this far above a sill buries the door, this far below it floats it (#1417); the doorstep covers the rest.</summary>
    public const float BuriedTolerance = 0.1f, FloatTolerance = 0.15f;

    /// <summary>Metres: the most a sill is raised to meet the ground in front of it, and the most a stoop is asked to close (three steps).</summary>
    public const float MaxLandingRaise = 0.9f, MaxStoopDrop = 0.9f;

    /// <summary>
    /// A door's first sill over the ground at its wall: the ground floor (<see cref="Building.FloorY"/>, lifted to the street,
    /// #2271) where the ground is up to a stoop under it, else the ground itself (a lower door where the ground falls away
    /// further, as before the lift), never under the solid's base.
    /// </summary>
    public static float SillBase(Building b, float ground) =>
        ground < b.FloorY - MaxStoopDrop ? Math.Max(ground, b.MinY) : Math.Max(ground, b.FloorY);

    /// <summary>The most steps in a door's stoop.</summary>
    public const int MaxStoopSteps = 3;

    /// <summary>
    /// A shop unit's sill on a sloped street (#2418): as <see cref="SillBase"/>, but where its stretch of walk lies more than a
    /// stoop under the ground floor, the unit steps down to it, its own floor level as old Lausanne's and Lutry's do, down to a
    /// storey under the floor (<paramref name="storey"/>); a stoop closes what is left. The interior is unchanged: the unit's
    /// floor is its door's sill at the portal (<see cref="InteriorLayout.EntranceY"/>), its own space at 0.
    /// </summary>
    public static float UnitSill(Building b, float ground, float storey) =>
        ground < b.FloorY - MaxStoopDrop ? Math.Max(ground, b.FloorY - storey) : Math.Max(ground, b.FloorY);

    /// <summary>
    /// The ground storey's window sill stone over its floor, m (#2418): the facade shader's glass starts 0.32 of the storey
    /// up (<c>building.gdshaderinc</c>, <c>wlo</c>; 0.36 on a regional look, higher still), its sill stone about 0.1 m under.
    /// </summary>
    public static float GroundWindowSill(float storey) => 0.32f * storey - 0.1f;

    /// <summary>Metres: a unit stepped down this far under the floor has its standard front's fascia under the ground storey's
    /// window sills, a front of its own under them; one stepped less carries its glass up to the ground storey's ceiling
    /// (#2418), over that storey's windows, so no window is cut by a fascia. About 2.2 m on a 3 m storey.</summary>
    public static float StepUnderWindows(float storey) => VenueFront.Top + VenueFront.FasciaH - GroundWindowSill(storey);

    /// <summary>
    /// The glass's top over a unit's sill (#2418): <see cref="VenueFront.Top"/> on the ground floor, capped under the ground
    /// storey's ceiling. A unit stepped down under the floor (<paramref name="drop"/> over 0) reaches up to that ceiling, unless
    /// it stepped so far its own front stands under the ground storey's windows (<see cref="StepUnderWindows"/>). A unit on the
    /// floor or raised up the hill keeps the floor's glass, as before #2418 (capped under the ceiling, a 0.1 m raise would cost a
    /// 3 m storey its front).
    /// </summary>
    public static float UnitGlassTop(float storey, float drop)
    {
        // the fascia over the glass tops out at the next floor (#2573): 2.25 m of glass on the lowest storey, 2.7 m, over its
        // 2.1 m door (0.3 m under the ceiling left a 2.7-2.85 m storey, most of Carouge's, with no front at all)
        float floorTop = Math.Min(VenueFront.Top, storey - VenueFront.FasciaH);
        if (drop <= 0.05f || drop >= StepUnderWindows(storey)) return floorTop;
        return storey - InteriorGenerator.Slab - 0.3f + drop;
    }

    /// <summary>The most one step of a door's stoop rises (#1417): a walker climbs it without a jump.</summary>
    public const float MaxStoopRise = 0.3f;

    /// <summary>A barn's pair is never planned shorter than this, low eave or not.</summary>
    public const float MinBarnDoorHeight = 2.5f;

    /// <summary>What a wall too low for its building's own door height loses in the ranking.</summary>
    public const float LowWallPenalty = 1.5f;

    /// <summary>
    /// A door on a wall whose eave is <paramref name="eave"/> metres above the sill: the kind's
    /// own <paramref name="want"/>, cut down to leave the lintel its wall, and never below the
    /// floor for its kind. Every door goes through here, so the baked facade door
    /// (<c>BuildingMeshBuilder.AppendDoor</c>) and the opening planned inside it are the same hole.
    /// </summary>
    public static float FitUnderEave(float want, float eave, bool barn) =>
        Math.Min(want, Math.Max(barn ? MinBarnDoorHeight : MinDoorHeight, eave - DoorUnderEave));

    public static float DoorHeightFor(BuildingKind kind) => kind switch
    {
        BuildingKind.Agricultural => 4.0f,
        _ => DoorWidthFor(kind) > 2f ? 2.8f : kind == BuildingKind.Sacral ? 2.6f : 2.1f,
    };

    /// <summary>
    /// The door's height in a building whose ground floor has <paramref name="clear"/> metres of
    /// headroom: a barn's as tall as its hall allows, a garage's too up to its usual height, others
    /// as <see cref="DoorHeightFor(BuildingKind)"/>. What a door on a *wall* ends up as is this cut
    /// down by <see cref="FitUnderEave"/> — every kind's, not just a barn's (#509) — and the
    /// interior plan takes the height the footprint settled on (<see cref="DoorSpot.Height"/>), so
    /// the two openings are the same hole.
    /// </summary>
    public static float DoorHeightFor(BuildingKind kind, float clear) => kind switch
    {
        BuildingKind.Agricultural => clear - 0.15f,
        BuildingKind.Garage => Math.Min(DoorHeightFor(kind), clear - 0.15f),
        _ => DoorHeightFor(kind),
    };

    /// <summary>
    /// Whether a kind of building's *main* door is driven through: a garage's or a barn's. It opens
    /// for a vehicle driving up to it, a vehicle crosses its portal, and the room behind keeps a
    /// lane clear. Per door this is <see cref="DoorSpot.Vehicle"/> (#498): a barn's pedestrian side
    /// door is not one, however big the barn, and a loading bay is one on an Industrial building.
    /// </summary>
    public static bool VehicleDoor(BuildingKind kind) => DoorBudget.VehicleFor(kind);

    /// <summary>
    /// How wide and tall a building's secondary pedestrian doors are (#498): the same as its main door where
    /// that is already a pedestrian one (a long shop front gets more shop doors), and a plain
    /// <see cref="DoorBudget.ServiceWidth"/> x <see cref="DoorBudget.ServiceHeight"/> door where the
    /// main one is wagon- or car-sized.
    /// </summary>
    public static (float Width, float Height) ServiceDoorFor(BuildingKind kind) =>
        DoorWidthFor(kind) <= 1.8f
            ? (DoorWidthFor(kind), DoorHeightFor(kind))
            : (DoorBudget.ServiceWidth, DoorBudget.ServiceHeight);

    /// <summary>The front door's leaf, linear: the facade's baked leaf and the interior's swinging one.</summary>
    public static Color DoorLeafColorFor(BuildingKind kind) => (kind switch
    {
        BuildingKind.Agricultural or BuildingKind.Annex => new Color(0.42f, 0.30f, 0.20f),
        BuildingKind.Industrial => new Color(0.46f, 0.50f, 0.54f),
        BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Civic => new Color(0.22f, 0.26f, 0.30f),
        BuildingKind.Sacral => new Color(0.30f, 0.18f, 0.10f), // old oak
        BuildingKind.UnderConstruction => new Color(0.16f, 0.30f, 0.52f), // a site office's blue door (#822)
        _ => new Color(0.40f, 0.25f, 0.15f),
    }).SrgbToLinear();

    /// <summary>The door frame on the facade, linear.</summary>
    public static readonly Color DoorFrameColor = new Color(0.86f, 0.84f, 0.79f).SrgbToLinear();

    /// <summary>The front door's street-side handle, linear: on the facade and on the swinging leaf.</summary>
    public static readonly Color DoorHandleColor = DoorFrameColor * 0.7f;

    /// <summary>The terrain mesh's height under a tile-local plan point (x east, y south; #1443).</summary>
    private static double MeshHeight(ChunkGrid grid, TileId id, Vector2 xz)
    {
        var (e, n) = id.Global(xz.X, xz.Y);
        return grid.SampleMeshHeight(e, n);
    }

    /// <summary>
    /// Every door of every building of a tile, in building order and, within a building, main door
    /// first (#498). A building with no wall to hang one on still contributes its empty door spot,
    /// so nothing downstream has to tell "no doors" from "not computed".
    /// <para>
    /// A building site's doors are its site office's (#822): one per ground-floor container, the
    /// first its slot 0, worked out from the site the planner lays out from the same tile and roads
    /// (<paramref name="sites"/> when the caller has already planned them, so they are not planned twice).
    /// </para>
    /// </summary>
    public static DoorSpot[] ComputeDoors(BuildingTile tile, RoadTile? roads, ChunkGrid? grid,
        IReadOnlyList<Terrain.Construction.ConstructionSite>? sites = null)
    {
        var roadIndex = (RoadPoints.Build(roads), RoadPoints.Build(roads, paths: true));
        bool rural = Loot.ShopTables.IsRural(tile.Buildings.Count);
        var types = BuildingTypes.For(tile);
        var doors = new List<DoorSpot>(tile.Buildings.Count);
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var kind = tile.Buildings[i].Kind;
            // a building site's shell is walked into in the world (#608); its doors are the site
            // office's (#822)
            if (kind == BuildingKind.UnderConstruction)
            {
                var office = OfficeDoors(tile, i, roads, grid, sites);
                if (office.Length > 0) doors.AddRange(office);
                else doors.Add(new DoorSpot(i, Vector3.Zero, Vector3.Forward, 0f, 0f) { Kind = kind });
                continue;
            }
            var fp = Compute(tile, i, roadIndex, grid);
            // a landmark's shop is given by where it is, not by the key's hash (#501), and the main
            // door carries it so the sign over it reads IKEA rather than whatever the roll said
            var shop = types.TypeOf(i) == BuildingType.Ikea ? Loot.ShopType.Ikea
                : fp != null ? ShopOf(fp, rural)
                : Loot.ShopType.None;
            // an empty spot still names its own building, so the array can be read by Index
            // the sign over the door, and the shop behind it, belong to the building: they go on
            // its main door only, or a long shop front would grow a sign per entrance
            // the venue the building is hangs its sign on the main door, unless it has a door of its own (#1292)
            int venue = types.VenueOf(i) + 1;
            if (fp != null && fp.Door.Venue != venue && fp.Extra.Any(e => e.Venue == venue)) venue = 0;
            doors.Add((fp?.Door ?? new DoorSpot(i, Vector3.Zero, Vector3.Forward, 0f, 0f)) with
            {
                Kind = kind, Bank = fp != null && IsBank(fp), Shop = shop, Venue = venue,
                Top = types.VenueOf(i) >= 0 ? tile.Buildings[i].MaxY : 0f,
                Place = fp != null ? StreetShops.PlaceAt(tile, fp.Door.Position.X, fp.Door.Position.Z) : default,
                BuildingTop = tile.Buildings[i].MaxY,
                WholeHall = Venues.Planned(Venues.HallOf(types, i)) && Venues.WholeBuilding(tile.Buildings[i]),
            });
            if (fp == null) continue;
            foreach (var extra in fp.Extra)
                doors.Add(extra with { Kind = kind, Place = StreetShops.PlaceAt(tile, extra.Position.X, extra.Position.Z), BuildingTop = tile.Buildings[i].MaxY });
        }
        return doors.ToArray();
    }

    /// <summary>
    /// A building site's doors (#822): its office's, slot 0 first, on the ground the containers are
    /// drawn on. Empty when the planner found no room for an office.
    /// </summary>
    public static DoorSpot[] OfficeDoors(BuildingTile tile, int index, RoadTile? roads, ChunkGrid? grid,
        IReadOnlyList<Terrain.Construction.ConstructionSite>? sites = null)
    {
        string key = new BuildingKey(tile.Id.E, tile.Id.N, index).ToString();
        Terrain.Construction.ConstructionSite? site = null;
        if (sites != null)
        {
            foreach (var s in sites)
                if (s.Key == key) { site = s; break; }
        }
        else site = Terrain.Construction.SitePlans.Of(tile, roads, index);
        if (site == null || Terrain.Construction.SiteShellBuilder.Office(tile, site, grid) is not { } office) return [];
        return Terrain.Construction.SiteShellBuilder.OfficeDoors(office, site, index);
    }

    public static Footprint? Compute(BuildingTile tile, int index, RoadTile? roads, ChunkGrid? grid) =>
        Compute(tile, index, (RoadPoints.Build(roads), RoadPoints.Build(roads, paths: true)), grid);

    /// <summary>Several buildings of one tile, its road index built once (#1277: <c>/locate</c> checks its garage candidates).</summary>
    public static Footprint?[] Compute(BuildingTile tile, IReadOnlyList<int> indices, RoadTile? roads, ChunkGrid? grid)
    {
        var roadIndex = (RoadPoints.Build(roads), RoadPoints.Build(roads, paths: true));
        var fps = new Footprint?[indices.Count];
        for (int i = 0; i < indices.Count; i++) fps[i] = Compute(tile, indices[i], roadIndex, grid);
        return fps;
    }

    /// <summary>A tile's street centrelines as a garage door's road link reads them (#694 probe).</summary>
    internal static List<GarageLink.Road> StreetRoads(RoadTile? roads) => RoadPoints.Build(roads).Roads;

    /// <summary>The street point a front door here would face, as <see cref="Compute"/> aims doors.</summary>
    public static Vector2? StreetNear(RoadTile? roads, Vector2 at) =>
        RoadPoints.Build(roads).Nearest(at, 60f) ?? RoadPoints.Build(roads, paths: true).Nearest(at, 40f);

    /// <summary>
    /// The doors of a building. An underground garage door (#694) is kept only when the generator plans a ramp behind it
    /// (<see cref="InteriorGenerator.PlansGarageRamp"/>, which runs the planner itself, so the two cannot disagree: a block planned wing by
    /// wing, a stairwell where a joined wing's door stands...): the other end of the facade is tried, then none, so no door reads as locked.
    /// </summary>
    private static Footprint? Compute(BuildingTile tile, int index, (RoadPoints Streets, RoadPoints Paths) roads, ChunkGrid? grid, bool entrance)
    {
        for (int skip = 0; ; skip++)
        {
            var fp = Compute(tile, index, roads, grid, skip, entrance);
            if (fp == null || !fp.Extra.Any(d => d.Ramp != GarageRule.RampKind.None)) return fp;
            if (InteriorGenerator.PlansGarageRamp(fp, tile.Buildings[index], BuildingTypes.For(tile).GroupOf(index)?.Type ?? BuildingType.None)) return fp;
        }
    }

    /// <param name="entrance">Whether the main door follows the register's entrance (#3267).</param>
    /// <param name="skipGarage">How many of the garage door's candidate places to pass over (the ones the planner found no ramp behind).</param>
    private static Footprint? Compute(BuildingTile tile, int index, (RoadPoints Streets, RoadPoints Paths) roads, ChunkGrid? grid, int skipGarage, bool entrance)
    {
        var b = tile.Buildings[index];
        if (b.Shaft) return null;   // a control tower's (#2965): the lift's door is its only one
        if (b.Passage) return null; // a street runs through it (#3056): rooms on its whole plan would stand in the street
        var key = new BuildingKey(tile.Id.E, tile.Id.N, index);

        // ---- plan box, shared with type detection ------------------------------------------
        var map = BuildingTypes.For(tile);
        if (map.Boxes[index] is not { } box) return null;
        Vector2 u = box.AxisU, center = box.Center;
        float w = box.Width, dpt = box.Depth;
        // a church's tower gets a church door, whatever kind the cadastre match made it
        var group = map.GroupOf(index);
        var kind = group?.Type == BuildingType.Church ? BuildingKind.Sacral : b.Kind;
        // the other solids of the same building: a door on a wall one of them stands against
        // would open into it
        var fellows = group?.Members.Where(m => m != index && map.Boxes[m] != null).Select(m => map.Boxes[m]!.Value).ToList();
        bool Covered(Vector2 xz) => fellows != null && fellows.Any(f => f.DistanceTo(xz) < 0.6f);

        // the wall behind a door (#3070): asked only of the doors that would be placed
        DoorWall? doorWall = null;
        DoorWall WallOf() => doorWall ??= new DoorWall(b);
        // the door as high as the wall behind it holds, at least `least`; null where it holds none
        DoorSpot? Backed(DoorSpot d, float least)
        {
            if (!WallsBehind) return d;
            float h = WallOf().Fits(d.Position, d.Outward, d.Width, d.Height, least);
            return h <= 0 ? null : h < d.Height ? d with { Height = h } : d;
        }

        // ---- wall triangles -------------------------------------------------------------
        var walls = new List<(Vector3 A, Vector3 B, Vector3 C, Vector2 N)>();
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            var n = (c - a).Cross(d - a);
            float len = n.Length();
            if (len < 1e-6f || Mathf.Abs(n.Y / len) >= BuildingTriangles.RoofNormalY) continue;
            var flat = new Vector2(n.X, n.Z);
            if (flat.LengthSquared() < 1e-10f) continue;
            walls.Add((a, c, d, flat.Normalized()));
        }

        // the roof laid flat: what is under the building and what is not (#577), so a wall on the
        // inside of an L or round a courtyard faces out of the building, not away from its box
        // each with its bounds (#2844): a big roof has thousands of triangles and every wall asks about four points
        var roof = new List<(Vector2 A, Vector2 B, Vector2 C, Vector2 Lo, Vector2 Hi)>();
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            var n = (c - a).Cross(d - a);
            float len = n.Length();
            if (len < 1e-6f || Mathf.Abs(n.Y / len) < BuildingTriangles.RoofNormalY) continue;
            Vector2 ra = new(a.X, a.Z), rb = new(c.X, c.Z), rc = new(d.X, d.Z), slack = new(0.05f, 0.05f);
            roof.Add((ra, rb, rc, ra.Min(rb).Min(rc) - slack, ra.Max(rb).Max(rc) + slack));
        }
        bool Under(Vector2 p)
        {
            foreach (var r in roof)
                if (p.X >= r.Lo.X && p.X <= r.Hi.X && p.Y >= r.Lo.Y && p.Y <= r.Hi.Y && InTriangle(p, r.A, r.B, r.C)) return true;
            return false;
        }

        // the courtyards the roof closes round (#1304): a door there opens where no one from the street
        // stands, and the plan inside never has a room on that wall, so none goes there
        bool[,]? shut = null;
        bool shutRead = false;
        float sw = Math.Max(1f, w), sd = Math.Max(1f, dpt);
        bool Courtyard(Vector2 wall, Vector2 n)
        {
            if (!shutRead)
            {
                shutRead = true;
                if (PlanOutline.Grid(b, center, u, sw, sd, PlanOutline.Cell) is { } g) shut = PlanOutline.Enclosed(g);
            }
            if (shut == null) return false;
            var q = wall + n * 1.0f - center;
            int i = (int)((q.Dot(u) + sw / 2) / PlanOutline.Cell), j = (int)((q.Dot(new Vector2(-u.Y, u.X)) + sd / 2) / PlanOutline.Cell);
            return i >= 0 && j >= 0 && i < shut.GetLength(0) && j < shut.GetLength(1) && shut[i, j];
        }

        // ---- facade facets: coplanar wall triangles, merged along their wall line --------
        var facets = new Dictionary<(int, int), Facet>();
        var cuts = new List<(Vector2 Mid, Vector2 Normal, float Ground)>();
        var segments = new List<(Vector2 A, Vector2 B, Vector2 Normal)>();   // the same cuts whole, for the shop units' runs (#2715)
        foreach (var (a, c, d, n0) in walls)
        {
            var mid = new Vector2((a.X + c.X + d.X) / 3f, (a.Z + c.Z + d.Z) / 3f);
            // TIN winding is not consistent; outward is away from the box centre, unless the roof
            // says otherwise: roofed a step out and open a step in is a wall facing into the
            // building, the inner corner of an L or a courtyard's wall (#577). A step clears the eaves.
            var n = n0.Dot(mid - center) < 0 ? -n0 : n0;
            if (roof.Count > 0 && Under(mid + n * 1.2f) && !Under(mid - n * 1.2f)) n = -n;
            int angle = Mathf.RoundToInt(Mathf.RadToDeg(Mathf.Atan2(n.Y, n.X)) / 6f);
            // tight: coplanar TIN triangles agree to the millimetre, while a recess or a bay only
            // 0.3 m back is a different wall - a coarse bin merged the two and put the door in
            // the air between them
            int offset = Mathf.RoundToInt(n.Dot(mid) / 0.08f);
            var k = (angle, offset);
            if (!facets.TryGetValue(k, out var f)) facets[k] = f = new Facet(n, n.Dot(mid));
            // The run is the wall's cross-section a metre above the ground in front of it, not the
            // triangle's full width: a gable, or an upper storey over a porch roof, is wall where
            // no door can go, and taking its whole extent put doors in mid-air under it.
            float groundHere = grid != null
                ? (float)MeshHeight(grid, tile.Id, mid)
                : b.MinY + 0.8f;
            if (!CutAt(a, c, d, SillBase(b, groundHere) + 1.0f, out var p0, out var p1)) continue;
            cuts.Add(((p0 + p1) * 0.5f, n, SillBase(b, groundHere)));
            segments.Add((p0, p1, n));
            var t = new Vector2(-n.Y, n.X);
            float u0 = t.Dot(p0), u1 = t.Dot(p1);
            f.Spans.Add((Math.Min(u0, u1), Math.Max(u0, u1)));
        }

        float doorW = DoorWidthFor(kind);
        float doorH = DoorHeightFor(kind, InteriorGenerator.Storeys(b).Height - InteriorGenerator.Slab);
        // a landmark store's entrance is a wall of glass, not a front door: a 1.8 m Commercial door
        // on 190 m of blue sheet is the detail that makes it read as a warehouse again (#501)
        if (group?.Type == BuildingType.Ikea)
        {
            doorW = Math.Min(StoreDoorWidth, w * 0.25f);
            doorH = Math.Min(StoreDoorHeight, InteriorGenerator.Storeys(b).Height - InteriorGenerator.Slab - 0.15f);
        }
        // a bowling centre's or a cinema's way in is a pair of glass doors (#1235, #1238), not a shop's single one
        else if (Venues.Planned(Venues.HallOf(map, index)))
            doorW = Math.Min(VenueDoorWidth, w * 0.3f);
        // a door's worth of height, for judging a wall and for the odd doors that are no barn gate
        float plainH = Math.Min(doorH, DoorHeightFor(kind));
        bool barn = DoorLeaf.SwingsOut(kind);
        var roadTarget = roads.Streets.Nearest(center, 60f) ?? roads.Paths.Nearest(center, 40f);

        // ---- the ground in front of a door (#1417) ------------------------------------------
        // One sample in the wall plane buried a door on ground rising in front of it and left a downhill one
        // over a gap the 0.3 m step does not close. The ground is read 0.8 m out at both jambs and in the
        // middle, and in the wall plane: a sill below it is raised to it (a level landing) when the wall
        // has the headroom and the rise is a landing's; a sill above the lowest of the three gets a stoop of
        // up to three steps (mesh and collision), and the wall a penalty when it is a climb rather than a stoop.
        // Doors a vehicle drives through are left as they are.
        DoorSpot Settle(DoorSpot d, out float penalty)
        {
            penalty = 0;
            if (grid == null || d.Width <= 0 || d.Vehicle) return d;
            var o2 = new Vector2(d.Outward.X, d.Outward.Z);
            var side = new Vector2(-o2.Y, o2.X) * Math.Min(d.Width / 2, MaxJambReach);
            var at = new Vector2(d.Position.X, d.Position.Z);
            float G(Vector2 q) { var (e, n) = tile.Id.Global(q.X, q.Y); return (float)grid.SampleMeshHeight(e, n); }
            var front = at + o2 * FrontReach;
            float gm = G(front), gl = G(front - side), gr = G(front + side), gw = G(at);
            float high = Math.Max(Math.Max(gm, gl), Math.Max(gr, gw)), low = Math.Min(gm, Math.Min(gl, gr));
            float sill = d.Position.Y;
            if (high > sill + BuriedTolerance)
            {
                float room = box.Eave - high - DoorUnderEave;
                if (high - sill <= MaxLandingRaise && room >= Math.Min(d.Height, MinDoorHeight))
                {
                    d = d with { Position = d.Position with { Y = high }, Height = FitUnderEave(d.Height, box.Eave - high, barn: false) };
                    sill = high;
                }
                else penalty += 3f;                        // buried: another wall wins
            }
            float drop = sill - low;
            if (drop > FloatTolerance)
            {
                int steps = Math.Min(MaxStoopSteps, (int)Math.Ceiling(drop / MaxStoopRise - 1e-4f));
                if (drop > MaxStoopDrop) penalty += 4f;    // more than a stoop: a climb
                penalty += 0.2f * steps;                   // a level door wins a tie
                d = d with { Steps = steps, Rise = Math.Min(MaxStoopRise, drop / steps) };
            }
            return d;
        }

        var ranked = new List<Cand>();
        foreach (var f in facets.Values)
        {
            var (s0, s1) = f.LongestRun();
            float length = s1 - s0;
            if (length < 0.9f) continue;
            // a barn's pair spans nearly the whole wall, its leaves standing out square when open
            float width = barn ? Math.Min(length - 2 * BarnDoorMargin, MaxBarnDoorWidth) : Math.Min(doorW, length - 0.3f);
            var t = new Vector2(-f.Normal.Y, f.Normal.X);
            var xz = f.Normal * f.Offset + t * ((s0 + s1) * 0.5f);
            if (Covered(xz)) continue;

            float ground = grid != null
                ? (float)MeshHeight(grid, tile.Id, xz)
                : b.MinY + 0.8f;
            float baseY = SillBase(b, ground);
            // every door stops under the eave, not just a barn's (#509): a 2.6 m shed used to take
            // the 2.8 m door of a works and push it through its own roof
            float headroom = box.Eave - baseY;
            float height = FitUnderEave(doorH, headroom, barn);

            float score = Math.Min(length, 12f) * 0.08f;
            if (roadTarget is { } r)
            {
                var to = r - xz;
                float dist = to.Length();
                if (dist > 1e-3f) score += f.Normal.Dot(to / dist) * 1.5f;
                score -= dist * 0.01f;
            }
            else score += f.Normal.Dot(new Vector2(0.3f, 0.95f)) * 0.3f; // south-ish, like Swiss entrances
            if (ground < b.MinY - 0.6f) score -= 2f;          // on stilts over a slope
            if (Courtyard(xz, f.Normal)) score -= 4f;         // on a courtyard the roof closes round
            if (ground > b.MaxY - plainH - 0.3f) score -= 3f; // buried side of a hillside house
            if (width < doorW * 0.8f) score -= 1f;
            // too little wall here for the door this building wants: it can still take a shorter
            // one, but the uphill end of a hillside house loses to the end with wall to spare
            if (headroom - DoorUnderEave < doorH - 0.01f) score -= LowWallPenalty;

            var pos = new Vector3(xz.X + f.Normal.X * 0.03f, baseY, xz.Y + f.Normal.Y * 0.03f);
            var spot0 = Settle(new DoorSpot(index, pos, new Vector3(f.Normal.X, 0, f.Normal.Y), Math.Max(0.7f, width), height)
            {
                Hang = DoorBudget.HangFor(kind), Vehicle = DoorBudget.VehicleFor(kind), Run = length,
            }, out float landing);
            ranked.Add(new Cand(score - landing, f.Normal, f.Offset, s0, s1, spot0));
        }

        // best-scoring door that is actually on a wall; the score alone can pick a run whose
        // middle falls in a gap the cross-section never saw (a pillar between two bays)
        DoorSpot door = default;
        Cand? main = null;
        bool found = false;
        // and only where that wall is as high as the door (#3070): a wall of a joined solid may be a low yard wall where the
        // building's eave is storeys up. The door slides along its wall to where it is high enough, or is cut to what the wall
        // holds; either gives way to a wall further down the list that takes it as it is
        float least = barn ? MinBarnDoorHeight : MinDoorHeight;
        float bestScore = float.NegativeInfinity;
        foreach (var candidate in ranked.OrderByDescending(r => r.Score))
        {
            if (candidate.Score <= bestScore) break;
            if (!DoorOnWall(b, candidate.Door)) continue;
            var (at, score) = (Backed(candidate.Door, candidate.Door.Height), candidate.Score);
            if (at == null) (at, score) = (Slid(candidate), score - SlidePenalty);
            if (at == null) (at, score) = (Backed(candidate.Door, least), score + SlidePenalty - LowWallPenalty);
            if (at is not { } stands || score <= bestScore) continue;
            (door, main, found, bestScore) = (stands, candidate, true, score);
        }
        // a shed low all round: no wall of it is a door high, but nearly; the lowest door one walks through (MinDoorHeight)
        // stands a hand over its wall rather than the shed being shut
        if (!found)
            foreach (var candidate in ranked.OrderByDescending(r => r.Score))
            {
                var d = candidate.Door;
                if (!DoorOnWall(b, d) || WallOf().Fits(d.Position, d.Outward, d.Width, least - LowShedSlack, least - LowShedSlack) <= 0) continue;
                (door, main, found) = (d with { Height = Math.Min(d.Height, least) }, candidate, true);
                break;
            }
        // the main door elsewhere on its wall run, nearest its middle first
        DoorSpot? Slid(Cand c)
        {
            var t = new Vector2(-c.Normal.Y, c.Normal.X);
            float reach = (c.S1 - c.S0 - c.Door.Width) / 2 - 0.15f;
            for (int k = 0; (k / 2 + 1) * MainSlideStep <= reach; k++)
            {
                var xz = c.Normal * c.Offset + t * ((c.S0 + c.S1) / 2 + (k % 2 == 0 ? 1 : -1) * (k / 2 + 1) * MainSlideStep);
                if (Covered(xz) || Courtyard(xz, c.Normal)) continue;
                float ground = grid != null ? (float)MeshHeight(grid, tile.Id, xz) : b.MinY + 0.8f;
                float baseY = SillBase(b, ground);
                if (ground < b.MinY - 0.6f || ground > b.MaxY - plainH - 0.3f) continue;
                var spot = Settle(c.Door with
                {
                    Position = new Vector3(xz.X + c.Normal.X * 0.03f, baseY, xz.Y + c.Normal.Y * 0.03f),
                    Height = FitUnderEave(doorH, box.Eave - baseY, barn), Steps = 0, Rise = 0,
                }, out float buried);
                if (buried < 3f && DoorOnWall(b, spot) && Backed(spot, spot.Height) is { } stands) return stands;
            }
            return null;
        }
        if (!found && cuts.Count > 0)
        {
            // a round tank or a many-sided silo: no flat run is door-wide, so stand the door on
            // whichever real piece of wall faces the street best
            var aim = roadTarget ?? center + new Vector2(0.3f, 0.95f) * 50f;
            var open = cuts.Where(k => !Covered(k.Mid)).ToList();
            foreach (var cut in (open.Count > 0 ? open : cuts).OrderByDescending(k => k.Normal.Dot((aim - k.Mid).Normalized()) - k.Mid.DistanceTo(aim) * 0.01f))
            {
                var pos = new Vector3(cut.Mid.X + cut.Normal.X * 0.03f, cut.Ground, cut.Mid.Y + cut.Normal.Y * 0.03f);
                var spot = Settle(new DoorSpot(index, pos, new Vector3(cut.Normal.X, 0, cut.Normal.Y), Math.Min(doorW, 1.0f),
                    FitUnderEave(plainH, box.Eave - cut.Ground, barn: false))
                {
                    Hang = DoorBudget.HangFor(kind), Vehicle = DoorBudget.VehicleFor(kind),
                }, out _);
                // a round wall turns away from the door's jambs: its middle alone is asked (#3070)
                float h = WallsBehind ? WallOf().Fits(spot.Position, spot.Outward, 0f, spot.Height, MinDoorHeight) : spot.Height;
                if (h <= 0) continue;
                door = spot with { Height = h };
                found = true;
                break;
            }
        }
        if (!found && !WallsBehind && ranked.Count > 0) { main = ranked.MaxBy(r => r.Score); door = main!.Door; found = true; }
        if (main == null && StreetShops.Why != null)
            StreetShops.Tell(key.ToString(), ranked.Count == 0 ? $"{b.Kind}: no wall run of 0.9 m, the door on a wall cut"
                : $"{b.Kind}: {ranked.Count} runs, none on a wall at its middle; the door on a wall cut", false);
        // No wall anywhere a door's height above the ground: a roof on posts, a canopy, a reservoir sunk
        // into the slope. Nothing to walk into, so no door (Width 0) rather than one in mid-air.
        if (!found)
        {
            var v = new Vector2(-u.Y, u.X);
            var xz = center - v * (dpt * 0.5f);
            door = new DoorSpot(index, new Vector3(xz.X, b.MinY, xz.Y), new Vector3(-v.X, 0, -v.Y), 0f, plainH);
        }

        // a plain pedestrian door at a point of a wall run, whatever the building is (a barn's side door swings into the hall and no
        // tractor comes through it), or why none stands there. Not on stilts over a slope, not on the buried side of a hillside
        // house, and not on a solid too low to take a door at all: its size is fixed, so a wall with no room for one simply does not
        // get one (#509), unlike the main door, which is cut down to fit
        string? Stand(Cand c, Vector2 xz, float width, float height, out DoorSpot spot)
        {
            spot = default;
            if (Covered(xz) || Courtyard(xz, c.Normal)) return "covered or courtyard";
            float ground = grid != null ? (float)MeshHeight(grid, tile.Id, xz) : b.MinY + 0.8f;
            float baseY = SillBase(b, ground);
            if (ground < b.MinY - 0.6f || ground > b.MaxY - height - 0.3f) return "on stilts or buried";
            if (box.Eave - baseY - DoorUnderEave < height) return "under the eave";
            spot = Settle(new DoorSpot(index, new Vector3(xz.X + c.Normal.X * 0.03f, baseY, xz.Y + c.Normal.Y * 0.03f),
                new Vector3(c.Normal.X, 0, c.Normal.Y), width, height) { Hang = DoorHang.Inward, Vehicle = false }, out float buried);
            if (buried >= 3f) return "buried";   // a side door in the hill: no door rather than a buried one
            return !DoorOnWall(b, spot) || Backed(spot, spot.Height) == null ? "no wall behind" : null;
        }

        // ---- the building's other doors (#498) -------------------------------------------
        // A 100 m block with one front door reads as a prop. Doors go first along the wall the
        // main door stands on, DoorBudget.Spacing apart, then on the next-best walls (a back or
        // side door), until the building's budget is spent. All of them are service doors: plain
        // pedestrian doors, so a barn's pair and a garage's roll-up door gain a man-sized one.
        var extras = new List<DoorSpot>();
        int budget = DoorBudget.Total(kind, w, dpt);
        // a cinema has its one way in (#1279, the owner's call): the extras landed in its halls' side walls, beside the seats
        if (Venues.HallOf(map, index) == VenueType.Cinema) budget = 1;

        // ---- loading bays (#528) ----------------------------------------------------------
        // An industrial site's front wall is mostly bays, so they are placed before the generic
        // street-front rule and claim the budget first: a works with one pedestrian door and no way
        // to get a trailer inside is the thing this fixes. They go on the wall the MAIN door is on,
        // which is the wall `SiteYards` lays the yard in front of (#516) — so the bays face their
        // own fleet rather than the back hedge.
        var site = BuildingTypes.SiteFor(key.ToString(), b.Kind, box.Width, box.Depth, b.MaxY - b.MinY);
        // A showroom's front is glass, not a shutter. The building is GKLAS 1242 and so
        // `BuildingKind.Garage`, whose main door defaults to a roll-up one — right for a workshop,
        // wrong for the one site type whose front wall is meant to be looked through. Per door, as
        // #498 made possible.
        if (site == BuildingType.Dealership)
            door = door with { Hang = DoorHang.Inward, Vehicle = false };

        // ---- an estate block's stairwells (#3145): its doors stand where the register has its entrances ------------
        List<EstateDoor> estate = [];
        List<EstateDoor> EstateAt(Func<Cand, Vector2, bool>? blocked) => EstateDoors(b, FacadeRuns.Of(segments).Select(r => new Cand(0f, r.Normal, r.Offset, r.S0, r.S1, default)).ToList(),
            center, u, w, dpt, new Vector2(door.Position.X, door.Position.Z), (Cand c, Vector2 xz, out DoorSpot spot) =>
                blocked != null && blocked(c, xz) ? Refuse(out spot, "the garage ramp") : Stand(c, xz, DoorBudget.ServiceWidth, DoorBudget.ServiceHeight, out spot));
        static string Refuse(out DoorSpot spot, string why) { spot = default; return why; }
        void MainFrom(List<EstateDoor> doors)
        {
            var at = new Vector2(door.Position.X, door.Position.Z);
            var first = doors.Where(d => d.Front == 0).MinBy(d => Flat(d.Door).DistanceSquaredTo(at));
            (main, door) = (first!.Run, first.Door);
        }
        if (found && door.Width > 0 && main != null && b.Estate != EstateRule.Form.None && b.EntrancePoints.Length > 0 && site == BuildingType.None
            && map.TypeOf(index) == BuildingType.None && Venues.HallOf(map, index) == VenueType.None
            && !IsBank(key.ToString(), kind, Mathf.Clamp(w, MinSide, SideMax(b)), Mathf.Clamp(dpt, MinSide, SideMax(b)))
            && GarageRule.BlockType(key.ToString(), w * dpt, kind, InteriorGenerator.Storeys(b).Count, false) != BuildingType.None)
        {
            estate = EstateAt(null);
            if (estate.Count > 0) MainFrom(estate);
        }

        // ---- any other building's main door at its register entrance (#3267) ---------------------------------------
        bool atEntrance = false;
        var streetDoor = Flat(door);   // the door aimed at the street: whether a block's ground floor holds shops is asked there, wherever its entrance is
        if (entrance && found && main != null && b.Estate == EstateRule.Form.None && b.EntrancePoints.Length > 0
            && door.Width > 0 && !door.Vehicle && site == BuildingType.None && map.TypeOf(index) == BuildingType.None && !HouseLayouts.HasCustom(b.Egid))
        {
            var runs = FacadeRuns.Of(segments);
            var grids = UnitSport.Terrain.BuildingMeshBuilder.WindowGrids(b, tile.Houses is { } rows && index < rows.Length ? rows[index] : null, UnitSport.Terrain.BuildingPlace.Of(tile, index).Seed);
            if (MainAtEntrance(b, runs, doorW, Flat(door), roadTarget, grids, At) is { } moved)
            {
                (main, door) = (new Cand(0f, moved.Run.Normal, moved.Run.Offset, moved.Run.S0, moved.Run.S1, moved.Door), moved.Door);
                atEntrance = true;
            }

            // the building's main door at a point of a wall, as high as the wall there lets it be; none on a climb, buried, on stilts,
            // onto a carriageway or against another building
            DoorSpot? At(FacadeRuns.Run run, Vector2 xz)
            {
                if (Covered(xz) || Courtyard(xz, run.Normal)) return null;
                float ground = grid != null ? (float)MeshHeight(grid, tile.Id, xz) : b.MinY + 0.8f;
                float baseY = SillBase(b, ground);
                if (ground < b.MinY - 0.6f || ground > b.MaxY - plainH - 0.3f || box.Eave - baseY - DoorUnderEave < MinDoorHeight) return null;
                var spot = Settle(door with
                {
                    Position = new Vector3(xz.X + run.Normal.X * 0.03f, baseY, xz.Y + run.Normal.Y * 0.03f), Outward = new Vector3(run.Normal.X, 0, run.Normal.Y),
                    Width = doorW, Height = FitUnderEave(doorH, box.Eave - baseY, barn: false), Steps = 0, Rise = 0, Run = run.S1 - run.S0,
                }, out float landing);
                if (OpensOnto(tile, map, index, roads.Streets.Tile, Flat(spot) + run.Normal * DoorFoot) != null) return null;
                return landing >= 3f || !DoorOnWall(b, spot) ? null : Backed(spot, MinDoorHeight);
            }
        }

        // the wall itself, base to eave: a bay cannot be taller than the wall it is cut in
        float wallHeight = Math.Max(0f, box.Eave - b.MinY);
        if (found && door.Width > 0 && main != null && site != BuildingType.None
            && DoorBudget.Bays(site, main.S1 - main.S0, wallHeight) is { } bays)
        {
            float mid = (main.S0 + main.S1) * 0.5f;
            var t = new Vector2(-main.Normal.Y, main.Normal.X);
            foreach (float off in DoorBudget.BayOffsets(main.S1 - main.S0, door.Width / 2, bays))
            {
                if (extras.Count + 1 >= budget) break;
                var xz = main.Normal * main.Offset + t * (mid + off);
                if (Covered(xz)) continue;
                float ground = grid != null
                    ? (float)MeshHeight(grid, tile.Id, xz)
                    : b.MinY + 0.8f;
                float baseY = SillBase(b, ground);
                if (ground < b.MinY - 0.6f || ground > b.MaxY - bays.Height - 0.3f) continue;
                var bay = new DoorSpot(index,
                    new Vector3(xz.X + main.Normal.X * 0.03f, baseY, xz.Y + main.Normal.Y * 0.03f),
                    new Vector3(main.Normal.X, 0, main.Normal.Y), bays.Width, bays.Height)
                {
                    Slot = extras.Count + 1, Hang = DoorHang.RollUp, Vehicle = true,
                };
                if (!DoorOnWall(b, bay)) continue;
                if (Backed(bay, bay.Height * 0.8f) is not { } highBay) continue;
                bay = highBay;
                // the pier between two bays, not a pedestrian door's 3 m, or every bay after the
                // first is rejected; the main door still keeps its own elbow room
                if (extras.Any(q => TooClose(q, bay, bays.Pier))) continue;
                if (TooClose(door, bay, DoorBudget.BayToDoorGap)) continue;
                extras.Add(bay);
            }
        }

        // ---- an underground garage door, ramp first (#694) --------------------------------
        // Decided from the plan box and the road alone (GarageRule.RampFor: a ramp square to the front wall
        // or along the facade fits, the roll passes, a street is in reach): no front-door count, no car park
        // to wait for. The door takes its own slot beyond the budget, flush with one end of the front wall;
        // the entrance (and its stairwell) keeps clear of the lane, and moves along the wall if it stood in it.
        DoorSpot? garage = null;
        GarageRule.RampKind rampKind = GarageRule.RampKind.None;
        GarageWhyNot = null;
        bool garageLeft = true;
        float keepX = 0;   // front-wall entrances stay at or beyond this plan x (from the garage's end)
        Func<Vector2, float>? planX = null;
        if (found && door.Width > 0 && main != null && roads.Streets.Roads.Count > 0
            && roof.Count > 0 && GarageRect(b, center, u, new Vector2(door.Outward.X, door.Outward.Z), w, dpt, new Vector2(door.Position.X, door.Position.Z)) is { } grect)
        {
            var (storeyH, above) = InteriorGenerator.Storeys(b);
            var type = GarageRule.BlockType(key.ToString(), w * dpt, kind, above, false);
            // the generator plans a bank as a bank, never as a block with a car park behind a ramp
            if (IsBank(key.ToString(), kind, Mathf.Clamp(w, MinSide, SideMax(b)), Mathf.Clamp(dpt, MinSide, SideMax(b)))) type = BuildingType.None;
            var frontOut = new Vector2(door.Outward.X, door.Outward.Z);
            // the plan's own frame: the box edge the main door is on is its front wall
            // the box, or the one wing of an outline that is no box (#694): the garage is planned in it, its centre the frame's
            float frontW = grect.X1 - grect.X0, frontD = grect.Z1 - grect.Z0, wingX = (grect.X0 + grect.X1) / 2;
            rampKind = GarageRule.RampFor(key.ToString(), type, above, frontW, frontD, storeyH);
            if (rampKind != GarageRule.RampKind.None)
            {
                bool lift = GarageRule.LiftIn(above);
                float hw = frontW / 2, wellW = GarageRule.WellWidth(lift);
                // the plan frame's U axis, as the interior frame below derives it
                var planCandidates = new[] { u, -u, new Vector2(-u.Y, u.X), new Vector2(u.Y, -u.X) };
                var planBack = -planCandidates.OrderByDescending(c => c.Dot(frontOut)).First();
                var planU = new Vector2(planBack.Y, -planBack.X);
                var tw = new Vector2(-main.Normal.Y, main.Normal.X);
                float wallX0 = (main.Normal * main.Offset - center).Dot(planU) - wingX, along = tw.Dot(planU);
                float mainX = (new Vector2(door.Position.X, door.Position.Z) - center).Dot(planU) - wingX;
                Vector2 AtX(float x) => main.Normal * main.Offset + tw * ((x - wallX0) / along);
                planX = xz => (xz - center).Dot(planU) - wingX;
                float GroundAt(Vector2 xz) => grid != null
                    ? (float)MeshHeight(grid, tile.Id, xz)
                    : b.MinY + 0.8f;

                DoorSpot? Why(string why) { GarageWhyNot = why; return null; }
                DoorSpot? GarageAt(float x)
                {
                    float gw = GarageRule.Width;
                    var xz = AtX(x);
                    float s = tw.Dot(xz);
                    if (s - gw / 2 < main.S0 + DoorBudget.EndMargin || s + gw / 2 > main.S1 - DoorBudget.EndMargin) return Why($"the front wall run ends before the lane (run {main.S1 - main.S0:F1} of {frontW:F1}, door at {s - main.S0:F1} x {x:F1})");
                    if (Covered(xz)) return Why("covered by another solid");
                    float ground = GroundAt(xz);
                    float baseY = SillBase(b, ground);
                    float gh = Math.Min(GarageRule.Height, box.Eave - baseY - DoorUnderEave);
                    if (gh < 2.2f || ground < b.MinY - 0.6f || ground > b.MaxY - gh - 0.3f) return Why("the wall is too low or on stilts there");
                    var link = GarageLink.Choose(xz + main.Normal * 0.03f, main.Normal, roads.Streets.Roads);
                    if (!link.Any) return Why("no road link from that end of the wall");
                    if (link.Kind == LinkKind.Stub && grid != null)
                    {
                        // the stub is a straight line between two heights: where the ground between them
                        // stands higher it would lie buried, so the stub is humped over it
                        var samples = new List<(float, float)>();
                        for (int i = 1; i < 16; i++)
                            foreach (float side in new[] { -2.2f, -1f, 0f, 1f, 2.2f })
                            {
                                float at = i / 16f, o = link.Length * at;
                                var p = xz + main.Normal * o + tw * side;
                                float gy = (float)MeshHeight(grid, tile.Id, p);
                                samples.Add((at, gy - (baseY + (link.RoadY - baseY) * at) - 0.03f));
                            }
                        if (!GarageLink.Humpable(samples)) return Why("the ground rises too far to the road");
                        link = link with { Hump = GarageLink.HumpFor(samples) };
                    }
                    var spot = new DoorSpot(index,
                        new Vector3(xz.X + main.Normal.X * 0.03f, baseY, xz.Y + main.Normal.Y * 0.03f),
                        new Vector3(main.Normal.X, 0, main.Normal.Y), gw, gh)
                    {
                        Slot = extras.Count + 1, Hang = DoorHang.RollUp, Vehicle = true, Link = link,
                    };
                    if (!DoorOnWall(b, spot)) return Why("not on a wall (the facade has a recess)");
                    return Backed(spot, 2.2f) ?? Why("the wall is too low there");
                }

                // the stretch of the plan's X the front wall's run covers (a facade is often stepped: the run the
                // door can stand on is shorter than the box), the door a metre and a half either side of its centre
                float xr0 = Math.Min(wallX0 + main.S0 * along, wallX0 + main.S1 * along);
                float xr1 = Math.Max(wallX0 + main.S0 * along, wallX0 + main.S1 * along);
                float doorLo = xr0 + DoorBudget.EndMargin + GarageRule.Width / 2 + 0.03f, doorHi = xr1 - DoorBudget.EndMargin - GarageRule.Width / 2 - 0.03f;
                float keepOut = GarageRule.AlongKeepOut(storeyH), laneHalf = GarageRule.RampWidth / 2;
                // each candidate: the garage door's x, the stretch of the facade the ramp holds, and which way the
                // descent runs (+1 toward +X from the low end of the facade, -1 from the high end)
                var cand = new List<(float Gx, float Lo, float Hi, int Dir)>();
                if (rampKind == GarageRule.RampKind.Along)
                {
                    float gl = Math.Max(-hw + GarageRule.AlongDoorX, doorLo);
                    if (gl <= doorHi) cand.Add((gl, gl - GarageRule.AlongDoorX, gl - GarageRule.AlongDoorX + keepOut, +1));
                    float gr = Math.Min(hw - GarageRule.AlongDoorX, doorHi);
                    if (gr >= doorLo) cand.Add((gr, gr + GarageRule.AlongDoorX - keepOut, gr + GarageRule.AlongDoorX, -1));
                }
                else
                {
                    float gl = Math.Max(-hw + GarageRule.EndMargin + laneHalf, doorLo);
                    float gr = Math.Min(hw - GarageRule.EndMargin - laneHalf, doorHi);
                    if (gl <= Math.Min(hw - GarageRule.EndMargin - laneHalf, doorHi)) cand.Add((gl, gl - laneHalf, gl + laneHalf, +1));
                    if (gr >= Math.Max(-hw + GarageRule.EndMargin + laneHalf, doorLo)) cand.Add((gr, gr - laneHalf, gr + laneHalf, -1));
                }
                // the one the entrance is already clear of first, then the one further from it
                cand = cand.OrderBy(c => (c.Dir > 0 ? mainX < c.Hi + GarageRule.LaneGap + wellW / 2 : mainX > c.Lo - GarageRule.LaneGap - wellW / 2) ? 1 : 0)
                    .ThenByDescending(c => Math.Abs(mainX - c.Gx)).ToList();
                if (cand.Count == 0) GarageWhyNot = $"the front wall run is {main.S1 - main.S0:F1} m of the box's {frontW:F1}: no room for the lane on it";
                foreach (var (gx, laneLo, laneHi, dir) in cand)
                {
                    bool left = dir > 0;
                    float minIn = left ? laneHi + GarageRule.LaneGap + wellW / 2 : laneLo - GarageRule.LaneGap - wellW / 2;
                    if (GarageAt(gx) is not { } spot) continue;
                    var movedDoor = door;
                    // the entrance: where it stands if clear of the lane, else slid along the wall to just clear of it
                    bool inLane = left ? mainX < minIn : mainX > minIn;
                    if (inLane)
                    {
                        // a stairwell cannot stand there: the main door moves to the lane's edge, if its wall run reaches
                        float lim = hw - wellW / 2;
                        if (left ? minIn > lim + 0.01f : minIn < -lim - 0.01f) { GarageWhyNot = "no room for the entrance beside the lane"; continue; }
                        var xz = AtX(minIn);
                        float sm = tw.Dot(xz);
                        if (sm - door.Width / 2 < main.S0 + 0.3f || sm + door.Width / 2 > main.S1 - 0.3f) { GarageWhyNot = "the entrance would stand off the wall run beside the lane"; continue; }
                        float g0 = GroundAt(xz), by = Math.Max(g0, b.MinY);
                        var moved = door with { Position = new Vector3(xz.X + main.Normal.X * 0.03f, by, xz.Y + main.Normal.Y * 0.03f) };
                        if (!DoorOnWall(b, moved) || Backed(moved, moved.Height) == null || Covered(xz) || g0 < b.MinY - 0.6f || g0 > b.MaxY - moved.Height - 0.3f) { GarageWhyNot = "the entrance cannot move beside the lane"; continue; }
                        movedDoor = moved;
                    }
                    if (skipGarage-- > 0) continue;   // the planner found no ramp behind the door there: the next place
                    door = movedDoor;
                    garage = spot with { Ramp = rampKind, RampDir = dir };
                    garageLeft = left;
                    keepX = minIn;
                    break;
                }
                if (garage == null) rampKind = GarageRule.RampKind.None;
            }
        }
        if (garage is { } garageDoor) extras.Add(garageDoor);

        // the estate's entrances again, clear of the garage's lane: the main door is one of them, the others follow it
        if (estate.Count > 0)
        {
            if (garage is { } ramp)
                estate = EstateAt((c, xz) => planX != null && c.Normal.Dot(main!.Normal) > 0.9f && (garageLeft ? planX(xz) < keepX - 0.01f : planX(xz) > keepX + 0.01f)
                    || Flat(ramp).DistanceTo(xz) < GarageRule.StairClear);
            if (estate.Count > 0)
            {
                MainFrom(estate);
                foreach (var e in estate)
                    if (e.Door != door) extras.Add(e.Door with { Slot = extras.Count + 1 });
            }
            else door = door with { Entrance = null, PanelFrom = 0f, PanelTo = 0f };   // the garage's code may have moved it off its panel
        }

        int pedBudget = budget + (garage != null ? 1 : 0);   // the garage door has a slot of its own (#694)
        if (found && door.Width > 0 && estate.Count == 0 && pedBudget > 1 + extras.Count)
        {
            var (serviceW, serviceH) = ServiceDoorFor(kind);
            // a block of flats (#1304) is entered by the stairwells its planner builds behind the doors on each
            // wing's front: one facade a wing (the main door's for a block in one piece; a wing of an L, a U or a
            // courtyard block, planned apart, #577, the facade of its first door), as TryWings gives them out
            var flatWings = kind == BuildingKind.Apartment ? PlanOutline.Wings(b, center, u, w, dpt) : null;
            var v = new Vector2(-u.Y, u.X);
            int WingOf(Vector2 xz, Vector2 n) => WingAt(flatWings, xz - center, n, u, v);
            var fronts = new Dictionary<int, Vector2>();
            if (kind == BuildingKind.Apartment) fronts[WingOf(new Vector2(door.Position.X, door.Position.Z), new Vector2(door.Outward.X, door.Outward.Z))] = new Vector2(door.Outward.X, door.Outward.Z);
            var placed = new List<DoorSpot> { door };
            placed.AddRange(extras);   // the bays are already on the wall and keep their room
            var order = new List<Cand>();
            if (main != null) order.Add(main);
            // a register door's wall is a run of its own: the ranked pieces of the same wall are not asked again
            order.AddRange(ranked.OrderByDescending(r => r.Score).Where(c => c != main && !(atEntrance && c.Normal.Dot(main!.Normal) > 0.999f
                && Math.Abs(main.Normal.Dot(OnRun(c, (c.S0 + c.S1) / 2)) - main.Offset) < FacadeRuns.Flat && c.S0 < main.S1 && c.S1 > main.S0)));
            foreach (var c in order)
            {
                if (placed.Count >= pedBudget) { ExtraTrace?.Add((null, "budget spent")); break; }
                float mid = (c.S0 + c.S1) * 0.5f;
                var t = new Vector2(-c.Normal.Y, c.Normal.X);
                foreach (float off in DoorBudget.AlongRun(c.S1 - c.S0, serviceW, DoorBudget.MaxPerWall))
                {
                    if (placed.Count >= pedBudget) break;
                    if (off == 0 && c == main && !atEntrance) continue; // the main door already stands there
                    var xz = c.Normal * c.Offset + t * (mid + off);
                    void No(string why) => ExtraTrace?.Add((xz, why));
                    if (Stand(c, xz, serviceW, serviceH, out var spot) is { } cannot) { No(cannot); continue; }
                    spot = spot with { Slot = placed.Count };
                    if (placed.Any(q => TooClose(q, spot))) { No("too close to a door"); continue; }
                    // a block of flats is entered by its stairwells (#1304), and the planner builds one behind each
                    // front door far enough from the next: so its doors are on the main door's facade, a street
                    // front's spacing apart however the TIN breaks that facade up; on an end or at the back, or
                    // closer, a door would open into a flat
                    if (kind == BuildingKind.Apartment)
                    {
                        int wing = WingOf(xz, c.Normal);
                        if (wing < 0 || fronts.TryGetValue(wing, out var front) && c.Normal.Dot(front) < 0.95f) { No("not the main door's facade"); continue; }
                        if (placed.Any(q => SameFacade(q, spot) && Flat(q).DistanceTo(xz) < DoorBudget.Spacing - 1f)) { No("under 21 m from the next door"); continue; }
                        fronts.TryAdd(wing, c.Normal);
                    }
                    // a front-wall entrance (and its stairwell) keeps clear of the ramp's lane and car park (#694), any other door of the garage door
                    if (garage != null && planX != null && c.Normal.Dot(main!.Normal) > 0.9f && (garageLeft ? planX(xz) < keepX - 0.01f : planX(xz) > keepX + 0.01f)) { No("the garage ramp"); continue; }
                    if (placed.Any(q => q.Link.Any && new Vector2(q.Position.X, q.Position.Z).DistanceTo(xz) < GarageRule.StairClear)) { No("the garage ramp"); continue; }
                    placed.Add(spot);
                    extras.Add(spot);
                }
            }
        }

        // ---- interior frame: the box edge the door is on becomes local -Z ----------------
        var outward = new Vector2(door.Outward.X, door.Outward.Z);
        var candidates = new[] { u, -u, new Vector2(-u.Y, u.X), new Vector2(u.Y, -u.X) };
        var edge = candidates.OrderByDescending(c => c.Dot(outward)).First();
        var back = -edge;
        var axisU = new Vector2(back.Y, -back.X); // so that AxisV == back
        bool alongU = Mathf.Abs(axisU.Dot(u)) > 0.5f;
        float width2 = alongU ? w : dpt, depth2 = alongU ? dpt : w;

        var built = new Footprint(key, kind, center, axisU,
            Mathf.Clamp(width2, MinSide, SideMax(b)), Mathf.Clamp(depth2, MinSide, SideMax(b)), door)
        {
            Extra = extras,
            OsmShop = map.OsmShopOf(index),
            RegisterDoors = estate.Count > 0,
            AtEntrance = atEntrance,
        };
        // a row between two streets (#2573): a run along the plan's back half, open to the sky, a street or lane in front of it
        foreach (var c in ranked)
        {
            if (c.Normal.Dot(back) < 0.95f || c.S1 - c.S0 < 3f || c.Offset - c.Normal.Dot(center) < built.Depth * 0.25f) continue;
            var t = new Vector2(-c.Normal.Y, c.Normal.X);
            var mid = c.Normal * c.Offset + t * ((c.S0 + c.S1) / 2);
            if (Covered(mid) || Courtyard(mid, c.Normal) || StreetAhead(roads.Streets, roads.Paths, mid, c.Normal) > StreetShops.FacingM) continue;
            built = built with { StreetBack = true };
            break;
        }
        // a whole city block drawn as one solid (#3024): the streets along its two ends
        if (EndShops)
            foreach (var c in ranked)
            {
                float turn = c.Normal.Dot(built.AxisU);
                if (Math.Abs(turn) < 0.95f || c.S1 - c.S0 < 3f || (turn > 0 ? built.StreetRight : built.StreetLeft)
                    || c.Offset - c.Normal.Dot(center) < built.Width * 0.25f) continue;
                var mid = c.Normal * c.Offset + new Vector2(-c.Normal.Y, c.Normal.X) * ((c.S0 + c.S1) / 2);
                if (Covered(mid) || Courtyard(mid, c.Normal) || StreetAhead(roads.Streets, roads.Paths, mid, c.Normal) > StreetShops.FacingM) continue;
                built = turn > 0 ? built with { StreetRight = true } : built with { StreetLeft = true };
            }

        // --shopfrontsurvey (#2573): the wall runs a street or lane faces, to measure the ground floor's doorless stretches
        if (StreetFronts != null)
        {
            var fronts = new List<StreetFront>();
            foreach (var c in ranked)
            {
                if (c.S1 - c.S0 < 3f) continue;
                var t = new Vector2(-c.Normal.Y, c.Normal.X);
                var mid = c.Normal * c.Offset + t * ((c.S0 + c.S1) / 2);
                if (Covered(mid) || Courtyard(mid, c.Normal)) continue;
                float street = StreetAhead(roads.Streets, roads.Paths, mid, c.Normal);
                if (street <= StreetShops.FacingM) fronts.Add(new StreetFront(c.Normal, c.Offset, c.S0, c.S1, street));
            }
            StreetFronts[key.ToString()] = fronts;
        }

        // a tall town house or an office block the map puts shops in (#3024): its ground floor is theirs, as under a block of flats
        if (EndShops && found && door.Width > 0 && HoldsShops(tile, index, map, built)) built = built with { GroundShops = true };

        // ---- shops on the ground floor (#2261): shop units under flats, or a glazed front round a shop's main door ----------
        // a building holding a dining venue: the venue's own door and front first, the shop beside it takes the wall left (#2715)
        bool venueFirst = VenueShares && map.DiningOf(index).Count > 0 && Venues.HallOf(map, index) == VenueType.None;
        if (found && door.Width > 0 && main != null && !venueFirst) built = ShopGround(tile, index, map, built, main, extras, roads.Streets, roads.Paths, WallOf(), streetDoor);
        // an estate's stairwell doors, now that the plan's kind is settled: only the ones it has a doorway behind (#3145)
        if (estate.Count > 0) built = built with { Extra = extras = Opening(built, b, extras, map.DiningOf(index).Count > 0) };

        // ---- doors of their own (#1292): each shop unit's and each dining venue's -------------------
        if (!found || door.Width <= 0) return built;
        float GroundOf(Vector2 xz) => grid != null
            ? (float)MeshHeight(grid, tile.Id, xz)
            : b.MinY + 0.8f;
        var own = OwnDoors(tile, index, map, built, ranked, Covered, Under, Courtyard, GroundOf, box.Eave, d => Settle(d, out _),
            (at, o) => StreetIn(roads.Streets, roads.Paths, at, o), segments, WallOf());
        if (own.Count > 0) built = built with { Extra = extras.Concat(own).ToList() };
        // every venue behind a door of its own: the main door is free to be a shop's (a venue left on it keeps it)
        if (venueFirst && main != null && map.DiningOf(index).All(v => own.Any(d => d.Venue == v + 1)))
            built = ShopGround(tile, index, map, built, main, built.Extra, roads.Streets, roads.Paths, WallOf(), streetDoor);
        return built;
    }

    /// <summary>
    /// Whether a house or a commercial block of three storeys or more in a town, planned with no shop units, holds more shops than its
    /// main door can show (#3024): two the map names, or one and a dining venue. Not a bank, a landmark or a hall.
    /// </summary>
    private static bool HoldsShops(BuildingTile tile, int index, BuildingTypeMap map, Footprint fp)
    {
        var b = tile.Buildings[index];
        if (StreetShops.Off || b.Kind is not (BuildingKind.House or BuildingKind.Commercial) || fp.Width * fp.Depth < 200f || IsBank(fp)
            || map.TypeOf(index) != BuildingType.None || Venues.HallOf(map, index) != VenueType.None) return false;
        int storeys = InteriorGenerator.Storeys(b).Count, held = StreetShops.HeldBy(tile, index).Count(h => h.Kind != ShopFrontKind.None);
        if (storeys < 3 || held == 0 || held + map.DiningOf(index).Count < 2
            || GarageRule.BlockType(fp.Key.ToString(), fp.Width * fp.Depth, b.Kind, storeys, false) != BuildingType.None
            || !UnitSport.Terrain.TownBlocks.Town(StreetShops.PlaceAt(tile, fp.Door.Position.X, fp.Door.Position.Z))) return false;
        if (StreetShops.Why != null) StreetShops.Tell(fp.Key.ToString(), $"{b.Kind}, {storeys} storeys in a town, holding {held} mapped shops: shop units", true);
        return true;
    }

    /// <summary>
    /// A building's ground floor as a town's street sees it (#2261, <see cref="StreetShops"/>): a block of flats facing a town
    /// centre's street (or holding a mapped shop) is planned as shops under flats (<see cref="Footprint.GroundShops"/>; its units get
    /// their doors in <see cref="OwnDoors"/>); a shop, a bank or a house holding a mapped shop gets a glazed front round its main
    /// door, as wide as five bays where its wall holds them. Not a landmark, a hall venue, an industrial site, a church or a shed.
    /// A building holding dining venues (#2715) asks once they have their own doors: they keep those and their fronts, and its main
    /// door gets a shop's front only for a mapped shop, a play shop or a bank, never by the place's dice.
    /// </summary>
    private static Footprint ShopGround(BuildingTile tile, int index, BuildingTypeMap map, Footprint fp, Cand main,
        IReadOnlyList<DoorSpot> extras, RoadPoints streets, RoadPoints paths, DoorWall wall, Vector2 streetDoor)
    {
        var b = tile.Buildings[index];
        bool dining = map.DiningOf(index).Count > 0;
        if (map.TypeOf(index) != BuildingType.None || (dining ? !VenueShares || Venues.HallOf(map, index) != VenueType.None : map.VenueOf(index) >= 0)
            || b.Kind is not (BuildingKind.House or BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Other)
            || BuildingTypes.SiteFor(fp.Key.ToString(), b.Kind, fp.Width, fp.Depth, b.MaxY - b.MinY) != BuildingType.None)
        {
            if (StreetShops.Why != null) StreetShops.Tell(fp.Key.ToString(), $"{b.Kind}, typed {map.TypeOf(index)}, venue {map.VenueOf(index)}: not a shop candidate", false);
            return fp;
        }
        if (fp.GroundShops) return fp;   // its shops have their units (HoldsShops, #3024)
        var d = fp.Door;
        var (storeyH, storeys) = InteriorGenerator.Storeys(b);
        string key = fp.Key.ToString();
        bool bank = IsBank(fp);
        var block = GarageRule.BlockType(key, fp.Width * fp.Depth, b.Kind, storeys, bank);
        var at = block == BuildingType.Apartments ? streetDoor : new Vector2(d.Position.X, d.Position.Z);
        var street = streets.NearestStreet(at, 40f);
        // an old town's lanes are mostly footways and pedestrian streets (imported as paths and tracks, #2386): there a door
        // on one faces its lane, as a shop's does
        if (street is not { Distance: <= StreetShops.FacingM }
            && StreetShops.PlaceAt(tile, at.X, at.Y) is SettlementClass.OldTown or SettlementClass.CityCentre
            && paths.NearestStreet(at, StreetShops.FacingM) is { } lane)
        {
            street = new StreetShops.Street(lane.Distance, RoadClass.Lane);
            StreetShops.Note(fp.Key.ToString(), $"a {lane.Class} {lane.Distance:F1} m from the door taken as its lane");
        }
        // a block of flats holding a venue plans its whole ground floor as shop units (OwnDoors), the venue in one of them
        if (dining && block != BuildingType.None)
        {
            if (StreetShops.Why != null) StreetShops.Note(key, $"a {block} block: shop units round its venue");
            return fp;
        }
        if (block == BuildingType.Apartments)
            return StreetShops.GroundShops(tile, index, at, street, key) ? fp with { GroundShops = true } : fp;
        if (block != BuildingType.None) { if (StreetShops.Why != null) StreetShops.Tell(key, $"{b.Kind}, {storeys} storeys: a {block} block", false); return fp; }

        var shop = ShopOf(fp, Loot.ShopTables.IsRural(tile.Buildings.Count));
        bool sells = shop is not (Loot.ShopType.None or Loot.ShopType.Garage or Loot.ShopType.FarmCoop or Loot.ShopType.Ikea);
        // an old town's or a centre's house with a shop below (#2386): its main door gets a front drawn from the place's mix
        bool townHouse = !sells && !bank && !dining && b.Kind is BuildingKind.House or BuildingKind.Other
            && StreetShops.TownHouseShop(tile, at, street, key, storeys);
        if (!StreetShops.MainFront(tile, index, at, street, sells || bank || townHouse)) return fp;
        float glassTop = Math.Min(VenueFront.Top, storeyH - InteriorGenerator.Slab - 0.3f);
        if (glassTop < Math.Max(DoorBudget.ServiceHeight, d.Height) + 0.3f)
        {
            StreetShops.Note(key, $"no front: glass to {glassTop:F1} m over a {d.Height:F1} m door");
            return fp;
        }
        // five bays round the door where the wall holds them, cut short of every other door on it
        var t = new Vector2(-main.Normal.Y, main.Normal.X);
        float s = t.Dot(at);
        float span = Math.Min(Math.Min(d.Width + 4 * VenueFront.Bay, 2 * Math.Min(s - main.S0, main.S1 - s) - 0.2f),
            JointRoom(JointsOf(tile, index), main.Normal, main.Offset, s));
        foreach (var q in extras)
        {
            var qp = new Vector2(q.Position.X, q.Position.Z);
            if (Math.Abs(main.Normal.Dot(qp) - main.Offset) > 0.5f || new Vector2(q.Outward.X, q.Outward.Z).Dot(main.Normal) < 0.9f) continue;
            // a venue's front beside it ends where its glass does, not at its door (#2715)
            span = Math.Min(span, 2 * (Math.Abs(t.Dot(qp) - s) - Math.Max(q.Width, q.Span) / 2 - 0.3f));
        }
        if (WallsBehind) span = wall.SpanWithin(d.Position, d.Outward, span, glassTop);
        // an old town's narrow house (#2432): a slim bay each side of the door, or the door alone under its fascia on a wall of 3 m
        float fit = VenueFront.Fit(span, d.Width);
        if (fit > 0 && fit < VenueFront.GlazedSpan(d.Width) && main.S1 - main.S0 < NarrowWall) fit = 0f;
        if (fit <= 0) { StreetShops.Note(key, $"no front: {span:F1} m of wall round the door"); return fp; }
        if (fit < VenueFront.MinSpan) StreetShops.Note(key, $"a narrow front: {fit:F1} m round the door{(fit < VenueFront.GlazedSpan(d.Width) ? ", the door alone" : "")}");
        span = fit;
        var place = StreetShops.PlaceAt(tile, at.X, at.Y);
        var kind = StreetShops.Assign(tile, index, [at], [key + "|0"])[0];
        if (StreetShops.HeldBy(tile, index).Count == 0)
            kind = bank ? ShopFrontKind.Bank : StreetShops.FrontOfPlayShop(shop, place, key) is var k && k != ShopFrontKind.None ? k : kind;
        return fp with { Door = d with { Span = span, FrontTop = glassTop, Front = StreetShops.Localise(kind, place) } };
    }

    /// <summary>
    /// A wall run a street or lane faces within <see cref="StreetShops.FacingM"/> (#2573): its plane, its run along it and the street's
    /// distance in front.
    /// </summary>
    internal readonly record struct StreetFront(Vector2 Normal, float Offset, float S0, float S1, float Street);

    /// <summary>
    /// <c>--shopfrontsurvey</c>'s street fronts by building key (#2573), filled by <see cref="Compute"/> while set; null outside the
    /// probe, so the game pays nothing for it.
    /// </summary>
    internal static System.Collections.Concurrent.ConcurrentDictionary<string, List<StreetFront>>? StreetFronts;

    /// <summary>Time spent asking the apartment planner for a block's units (#1292), Stopwatch ticks, for <c>--shopsurvey</c>.</summary>
    internal static long StreetUnitsTicks;

    /// <summary>How far inside the plan box's edge a unit's street wall may stand, m (#2386): a crooked facade's recess.</summary>
    public const float UnitRecess = 6f;

    /// <summary>
    /// How far in front of a unit's side its street wall may stand, m (#2573): the planner's units stop short of a facade that
    /// stands out past the plan's rectangle (2.2 m at #2573's Carouge street), and the rooms grow to it when the plan is fitted to
    /// the outline. Past <see cref="UnitAhead"/> the wall must face a street or lane.
    /// </summary>
    public const float UnitForward = 3.5f, UnitAhead = 1.5f;

    /// <summary>What a wall facing no street loses in the choice of a unit's front, more than facing the main door's way is worth (#3024).</summary>
    private const float OffStreet = 300f;

    /// <summary>How far a unit's street facade may turn off its side of the plan box (#2432): cos 35°, a crooked old-town row's bend.</summary>
    public const float UnitTurn = 0.82f;

    /// <summary>Crooked rows' units (#2432) on; <c>--shopfrontsurvey</c> turns it off a pass to tell the units it adds, as
    /// <see cref="StreetShops.Off"/> does for the shops.</summary>
    internal static bool CrookedRows = true;

    /// <summary>
    /// For <c>--shopfrontsurvey</c> (#2432): how far the nearest street, or an old town's lane (a footway or pedestrian street), stands
    /// in front of a door, m; 99 where none is within 40 m in front (the street nearer a point outside the wall than one inside it).
    /// </summary>
    internal static Func<Vector3, Vector3, float> StreetInFront(RoadTile? roads)
    {
        var streets = RoadPoints.Build(roads);
        var paths = RoadPoints.Build(roads, paths: true);
        return (pos, outward) => StreetAhead(streets, paths, new Vector2(pos.X, pos.Z), new Vector2(outward.X, outward.Z));
    }

    /// <summary>The street in front of a door, its class too, for the survey (#2715).</summary>
    internal static Func<Vector3, Vector3, StreetShops.Street?> StreetOf(RoadTile? roads)
    {
        var streets = RoadPoints.Build(roads);
        var paths = RoadPoints.Build(roads, paths: true);
        return (pos, outward) => StreetIn(streets, paths, new Vector2(pos.X, pos.Z), new Vector2(outward.X, outward.Z));
    }

    /// <summary>How far the nearest street or lane stands in front of a wall point facing <paramref name="outward"/>, m; 99 where
    /// none is within 40 m in front (#2432).</summary>
    private static float StreetAhead(RoadPoints streets, RoadPoints paths, Vector2 p, Vector2 outward) =>
        StreetIn(streets, paths, p, outward)?.Distance ?? 99f;

    /// <summary>The nearest street or lane in front of a wall point, or null with none within 40 m.</summary>
    private static StreetShops.Street? StreetIn(RoadPoints streets, RoadPoints paths, Vector2 p, Vector2 outward)
    {
        var o = outward.Normalized();
        StreetShops.Street? best = null;
        foreach (var r in new[] { streets, paths })
        {
            if (r.NearestStreet(p + o * 1.5f, 40f) is not { } a) continue;
            if (a.Distance < (r.NearestStreet(p - o * 1.5f, 40f)?.Distance ?? 99f) && a.Distance < (best?.Distance ?? 99f)) best = a;
        }
        return best;
    }

    /// <summary>How far a unit's door slides along its wall off a door already there (#2386): steps, each side, and the step, m.</summary>
    private const int UnitSlides = 6;
    private const float UnitSlideStep = 0.6f;

    /// <summary>The least wall a door-only front stands on, m (#2432): a narrow house's street front, about 3 m.</summary>
    public const float NarrowWall = 3f;

    /// <summary>A unit's own street door (#1292): a shop door, man-sized.</summary>
    public const float UnitDoorWidth = 1.2f;

    /// <summary>
    /// The least glass over a unit's door, m (#2573): the door's head rail and a strip of transom (<see cref="VenueFront"/> draws
    /// the rail 0.06-0.13 m over the door).
    /// </summary>
    public const float UnitTransom = 0.15f;

    /// <summary>
    /// The least glass over a venue's door, m (#2573), its top 0.3 m under the ceiling as before: a 2.9 m storey. A venue's guest room is walled off to its glazed
    /// front (#1292), and a low storey's front, narrower than its unit, left the rest a room off the guest room's side wall, where
    /// its WCs go (`--diningcheck`'s office).
    /// </summary>
    public const float VenueTransom = 0.3f;

    /// <summary>
    /// A unit's side doors along its other street walls, one each <see cref="SideDoorEvery"/> m (#2573): an old town's or a centre's
    /// shop on a corner, or running deep along a side street, has a door on that street too. Each lands in the unit's sales
    /// floor (a unit is its sales floor's rectangle), plain: the glass stays on the unit's front.
    /// </summary>
    public const float SideDoorEvery = 15f;

    /// <summary><see cref="SideDoorEvery"/> on, the default; off for the survey's before pass.</summary>
    internal static bool SideDoors = true;

    /// <summary>
    /// #2715's rules, all on in the game; <c>--shopfrontsurvey --reasons</c> turns them off to count what each one gives.
    /// <see cref="WholeRuns"/>: a unit's street wall is looked for on the facades' whole runs (<see cref="FacadeRuns.Of"/>).
    /// <see cref="GlassSlides"/>: a unit's door slides to where its front has glass, not to the first place it can stand.
    /// <see cref="SideFronts"/>: a unit's door on its other street wall has glass round it. <see cref="VenueShares"/>: a dining
    /// venue leaves the rest of its building to the shops.
    /// </summary>
    internal static bool WholeRuns = !PlainUnits, GlassSlides = !PlainUnits, SideFronts = !PlainUnits, VenueShares = !PlainUnits;

    /// <summary>Also #2715's: a front only where the plan opens a doorway behind it, and offices under a city's tall blocks (<see cref="StreetShops.IsOffice"/>).</summary>
    internal static bool OfficeUnits = !PlainUnits;

    /// <summary>Also #2715's: side streets show a share of their unnamed shops (<see cref="StreetShops.UnnamedShare"/>).</summary>
    internal static bool QuietSides = !PlainUnits;

    /// <summary>#3024: shop units along every street wall of a deep block, its ends and its wings' too.</summary>
    internal static bool EndShops = !PlainUnits && !OneSideShops;

    /// <summary><c>--one-side-shops</c>: #3024's rules alone off, #2715's on: the before half of a pair from one build.</summary>
    private static bool OneSideShops =>
#if GODOT
        Core.CmdArgs.Has("--one-side-shops");
#else
        false;
#endif

    /// <summary><see cref="PlainWhy"/>'s mark on a shop's second front, for the counts.</summary>
    internal const string SecondFront = "a shop's second front";

    /// <summary><c>--plain-units</c>: all of them off, the before half of a before/after shot from one build (as <c>--no-streetshops</c>).</summary>
    private static bool PlainUnits =>
#if GODOT
        Core.CmdArgs.Has("--plain-units");
#else
        false;
#endif

    /// <summary>The widest front round a unit's side door, m (#2715): the door and two bays each side, a corner shop's second window.</summary>
    public const float SideFrontMax = UnitDoorWidth + 4 * VenueFront.Bay;

    /// <summary>
    /// <c>--shopfrontsurvey --reasons</c> (#2715), null outside it: why a unit's door has no glass, by building key and place
    /// (<see cref="PlainKey"/>), and why a planned unit has no door, by building key and unit.
    /// </summary>
    internal static System.Collections.Concurrent.ConcurrentDictionary<string, string>? PlainWhy, UnplacedWhy;

    /// <summary>Shop fronts stop at the joints between a row's houses (#2711, #2715).</summary>
    internal static bool HouseFronts = !PlainUnits;

    /// <summary>Where the houses of a row drawn as one solid meet on its street walls (#2711): the point in plan and the wall's direction; null for any other solid.</summary>
    internal static List<(Vector2 At, Vector2 Tangent)>? JointsOf(BuildingTile tile, int index) =>
        HouseFronts && tile.Houses is { } rows && index < rows.Length && rows[index] is { } houses ? JointsOf(tile.Buildings[index], houses) : null;

    internal static List<(Vector2 At, Vector2 Tangent)> JointsOf(Building b, HouseRowRule.House[] houses) =>
        UnitSport.Terrain.BuildingMeshBuilder.HouseJoints(b, houses).ConvertAll(j => (new Vector2(j.Tangent.Y, -j.Tangent.X) * j.Plane + j.Tangent * j.At, j.Tangent));

    /// <summary>How wide a front centred at <paramref name="s"/> along a wall may be before it comes within 0.3 m of a house joint on that wall, m.</summary>
    internal static float JointRoom(List<(Vector2 At, Vector2 Tangent)>? joints, Vector2 normal, float offset, float s)
    {
        float room = float.MaxValue;
        if (joints == null) return room;
        var t = new Vector2(-normal.Y, normal.X);
        foreach (var (at, tangent) in joints)
            if (Math.Abs(tangent.Dot(t)) > 0.9f && Math.Abs(normal.Dot(at) - offset) <= 1f)
                room = Math.Min(room, 2 * (Math.Abs(t.Dot(at) - s) - 0.3f));
        return room;
    }

    internal static string PlainKey(string building, DoorSpot d) => FormattableString.Invariant($"{building}|{d.Position.X:F2},{d.Position.Z:F2}");

    /// <summary><c>--estatedoors</c>'s record (#3145): each extra door's spot refused on this thread and why; null in the game.</summary>
    [ThreadStatic] internal static List<(Vector2? At, string Why)>? ExtraTrace;

    /// <summary>
    /// The doors a building's shop units and dining venues get of their own (#1292), beyond its door budget, each
    /// <see cref="DoorSpot.Unit"/> with its glazed front's <see cref="DoorSpot.Span"/>. A block of flats with shops on its
    /// ground floor (a mixed block, or one holding a venue) gets a door in the middle of each unit's street wall, where the
    /// apartment planner puts its units (<see cref="InteriorGenerator.StreetUnits"/>); its venues take the unit doors nearest
    /// their points. Anywhere else each venue gets a door on the wall nearest its point, its front as wide as its kind
    /// (<see cref="VenueFront.SpanFor"/>).
    /// Only where the planner gives a venue a room: not an industrial site, a church, a landmark, a hall venue or a shed.
    /// </summary>
    private static List<DoorSpot> OwnDoors(BuildingTile tile, int index, BuildingTypeMap map, Footprint fp,
        List<Cand> ranked, Func<Vector2, bool> covered, Func<Vector2, bool> under, Func<Vector2, Vector2, bool> courtyard,
        Func<Vector2, float> groundAt, float eave, Func<DoorSpot, DoorSpot> settle, Func<Vector2, Vector2, StreetShops.Street?> streetIn,
        List<(Vector2 A, Vector2 B, Vector2 Normal)> segments, DoorWall wall)
    {
        float streetAhead(Vector2 at, Vector2 o) => streetIn(at, o)?.Distance ?? 99f;
        // a residential quarter's side street in front of a door or a wall point (#2715)
        bool Quiet(Vector2 at, Vector2 o) => QuietSides && streetIn(at, o) is { } st && StreetShops.IsQuiet(StreetShops.PlaceAt(tile, at.X, at.Y), st.Class);
        float Unnamed(Vector2 at, Vector2 o) => QuietSides && streetIn(at, o) is { } st ? StreetShops.UnnamedShare(StreetShops.PlaceAt(tile, at.X, at.Y), st.Class) : 1f;
        var b = tile.Buildings[index];
        var extra = new List<DoorSpot>();
        var dining = map.DiningOf(index);
        if (map.TypeOf(index) != BuildingType.None || Venues.HallOf(map, index) != VenueType.None
            || b.Kind is BuildingKind.Industrial or BuildingKind.Agricultural or BuildingKind.Annex or BuildingKind.Garage
                or BuildingKind.UnderConstruction or BuildingKind.Sacral
            || BuildingTypes.SiteFor(fp.Key.ToString(), b.Kind, fp.Width, fp.Depth, b.MaxY - b.MinY) != BuildingType.None)
            return extra;
        var (_, storeys) = InteriorGenerator.Storeys(b);
        var flats = InteriorGenerator.ApartmentTypeFor(fp, b.Kind, storeys, IsBank(fp) && dining.Count == 0);
        bool shops = flats == BuildingType.MixedUse || flats != BuildingType.None && dining.Count > 0;
        if (!shops && dining.Count == 0) return extra;

        var joints = JointsOf(tile, index);
        var placed = fp.Doors.ToList();
        int slot = placed.Max(d => d.Slot) + 1;
        // the glass stops under the ground storey's ceiling, a unit's own step's reaching up to it (UnitGlassTop, #2418); a
        // storey too low for glass over a door has none
        float storeyH = InteriorGenerator.Storeys(b).Height;
        var tid = tile.Id;
        Vector2 PointOf(VenueRecord v)
        {
            var (x, z) = Venues.LocalIn(v, tid);
            return new((float)x, (float)z);
        }

        // a door at s along wall run c, its front `span` wide round it (cut to what the run holds), or null
        string? plain = null;     // --reasons: what left the last spot's front no glass (#2715)
        string? refused = null;   // --why: the last reason At gave no door (#2386)
        (Cand C, float S, float Want) last = default;
        DoorSpot? At(Cand c, float s, float span)
        {
            last = (c, s, span);
            const float w = UnitDoorWidth, h = DoorBudget.ServiceHeight;
            if (s - w / 2 < c.S0 + 0.3f || s + w / 2 > c.S1 - 0.3f) { refused = "run end"; return null; }
            var t = new Vector2(-c.Normal.Y, c.Normal.X);
            var xz = c.Normal * c.Offset + t * s;
            // never on a courtyard the roof closes round (#1304): no street there, no room planned on that wall
            if (covered(xz) || courtyard(xz, c.Normal)) { refused = "covered or courtyard"; return null; }
            // a sloped street (#2386, #2418): the door stands on the ground floor's sill and takes a stoop down to the walk, as a
            // main door does (MaxStoopSteps x MaxStoopRise); further down the slope the unit steps down to its own walk, a storey
            // at most; only a bigger drop, or a sill buried in the hill, is refused
            float ground = groundAt(xz), baseY = UnitSill(b, ground, storeyH);
            if (baseY - ground > MaxStoopDrop + 1e-3f) { refused = $"drop {baseY - ground:F1} m to the walk"; return null; }
            if (ground > b.MaxY - h - 0.3f || eave - baseY - DoorUnderEave < h) { refused = "buried or under the eave"; return null; }
            span = Math.Min(span, 2 * Math.Min(s - c.S0, c.S1 - s) - 0.2f);
            // a row of houses drawn as one solid (#2711): the front ends short of the house next door
            float house = JointRoom(joints, c.Normal, c.Offset, s);
            if (house < w) { refused = "on a house joint"; return null; }
            span = Math.Min(span, house);
            float alone = span;
            // the glass stops short of every other door on the wall: a front never runs over the lobby's door
            foreach (var q in placed)
            {
                var qp = new Vector2(q.Position.X, q.Position.Z);
                if (Math.Abs(c.Normal.Dot(qp) - c.Offset) > 0.5f || new Vector2(q.Outward.X, q.Outward.Z).Dot(c.Normal) < 0.9f) continue;
                span = Math.Min(span, 2 * Terrain.EstateEntrance.GlassRoom(s - t.Dot(qp), q.Width, q.PanelFrom, q.PanelTo));   // an estate entrance's panel too (#3145)
            }
            var spot = new DoorSpot(index, new Vector3(xz.X + c.Normal.X * 0.03f, baseY, xz.Y + c.Normal.Y * 0.03f),
                new Vector3(c.Normal.X, 0, c.Normal.Y), w, h)
            {
                Slot = slot, Hang = DoorHang.Inward, Vehicle = false, Unit = true, Run = c.S1 - c.S0,
            };
            spot = settle(spot);
            if (WallsBehind && wall.Fits(spot.Position, spot.Outward, w, h, h) <= 0) { refused = "the wall is too low"; return null; }
            // the glass from the settled sill (a landing may have raised it) up under the ground storey's ceiling
            float glassTop = UnitGlassTop(storeyH, b.FloorY - spot.Position.Y);
            bool glazed = glassTop >= DoorBudget.ServiceHeight + UnitTransom - 1e-3f;
            if (WallsBehind && glazed) span = wall.SpanWithin(spot.Position, spot.Outward, span, glassTop);
            // a narrow unit's front (#2432): slim bays, or the door alone under its fascia
            spot = spot with { Span = glazed ? VenueFront.Fit(span, w) : 0f, FrontTop = glazed ? glassTop : 0f };
            if (PlainWhy != null) plain = !glazed ? "storey too low for glass over the door" : spot.Span > 0 ? null
                : VenueFront.Fit(alone, w) > 0 ? "a door beside it" : "door at the end of its wall";
            if (!DoorOnWall(b, spot)) { refused = "not on the wall"; return null; }
            if (placed.Any(q => TooClose(q, spot))) { refused = "too close to a door"; return null; }
            // --why: the units a step saved (#2418), which the stoop alone refused as "drop"
            if (StreetShops.Why != null && b.FloorY - spot.Position.Y > MaxStoopDrop)
                StreetShops.Note(fp.Key.ToString(), $"a unit stepped {b.FloorY - spot.Position.Y:F1} m under the floor to its walk, glass to {spot.FrontTop:F1} m");
            return spot;
        }
        // a venue's door has the glass it had before #2573 (VenueTransom): up to 0.3 m under the ceiling, over 0.3 m of transom
        DoorSpot VenueGlass(DoorSpot d)
        {
            if (d.Span <= 0) return d;
            float drop = b.FloorY - d.Position.Y;
            float top = drop <= 0.05f || drop >= StepUnderWindows(storeyH) ? Math.Min(VenueFront.Top, storeyH - InteriorGenerator.Slab - 0.3f) : d.FrontTop;
            return top < DoorBudget.ServiceHeight + VenueTransom - 1e-3f ? d with { Span = 0f, FrontTop = 0f } : d with { FrontTop = top };
        }
        var runOf = new Dictionary<int, (Cand C, float S, float Want)>();
        void Add(DoorSpot d)
        {
            runOf[extra.Count] = last;
            placed.Add(d);
            extra.Add(d);
            slot++;
        }

        // a side door's or a second front's glass ends where the next front's does (#2715)
        DoorSpot ClearOfFronts(DoorSpot d)
        {
            float span = Math.Min(d.Span, SideFrontMax);
            var n = new Vector2(d.Outward.X, d.Outward.Z);
            var t = new Vector2(-n.Y, n.X);
            var at = Flat(d);
            foreach (var q in extra)
                if (q.Span > 0 && new Vector2(q.Outward.X, q.Outward.Z).Dot(n) >= 0.9f && Math.Abs(n.Dot(Flat(q) - at)) <= 0.5f)
                    span = Math.Min(span, 2 * (Math.Abs(t.Dot(Flat(q) - at)) - q.Span / 2 - 0.3f));
            // a slim bay each side at least: a door alone under its fascia is a front door's, not a second one's
            return span >= VenueFront.GlazedSpan(d.Width) ? d with { Span = span } : d with { Span = 0f, FrontTop = 0f };
        }

        if (shops)
        {
            var walls = WholeRuns
                ? FacadeRuns.Of(segments).Where(r => !covered(r.Middle)).Select(r => new Cand(0f, r.Normal, r.Offset, r.S0, r.S1, default)).ToList()
                : ranked;
            var sides = new List<(int Side, int Front)>();   // a unit's glazed side doors and its front door (#2715)
            var mainOut = new Vector2(fp.Door.Outward.X, fp.Door.Outward.Z);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var units = InteriorGenerator.StreetUnits(fp, b, flats, dining.Count > 0);
            var refusals = new List<string>();
            // --why (#2432): the run nearest a unit with none, on any side: how far it turns from the side, how far in, how much overlaps
            string NearestRun(RectPlan u)
            {
                string best = "no run at all"; float bestScore = float.MaxValue;
                foreach (var (fx, fz) in new[] { (0f, -1f), (1f, 0f), (0f, 1f), (-1f, 0f) })
                {
                    bool alongX = fz != 0;
                    float mx = fx == 0 ? (u.X0 + u.X1) / 2 : fx > 0 ? u.X1 : u.X0;
                    float mz = fz == 0 ? (u.Z0 + u.Z1) / 2 : fz > 0 ? u.Z1 : u.Z0;
                    var p = fp.Center + fp.AxisU * mx + fp.AxisV * mz;
                    var dir = fp.AxisU * fx + fp.AxisV * fz;
                    var half = (alongX ? fp.AxisU : fp.AxisV) * ((alongX ? u.X1 - u.X0 : u.Z1 - u.Z0) / 2);
                    foreach (var c in walls)
                    {
                        float dot = c.Normal.Dot(dir), recess = c.Normal.Dot(p) - c.Offset;
                        var t = new Vector2(-c.Normal.Y, c.Normal.X);
                        float a0 = t.Dot(p - half), a1 = t.Dot(p + half);
                        float over = Math.Min(Math.Max(a0, a1), c.S1) - Math.Max(Math.Min(a0, a1), c.S0);
                        if (dot < 0.3f || over < 0.5f) continue;
                        float score = (1 - dot) * 20f + Math.Abs(recess);
                        if (score < bestScore) { bestScore = score; best = $"side {fx:F0},{fz:F0} {u.X1 - u.X0:F1}x{u.Z1 - u.Z0:F1}: run turned {MathF.Acos(Math.Min(1f, dot)) * 57.3f:F0} deg, {recess:F1} m in, {over:F1} m over"; }
                    }
                }
                return best;
            }
            var tally = new int[5];   // --why: runs off the unit's side, too short, roofed, no run left, every run refused the door
            // a through unit's back door (#2573): its index in extra, and the index of the unit's first door it shows the shop of
            var twins = new List<(int Back, int Front)>();
            // a unit's front door and its street runs, for its side doors (#2573)
            var sideWork = new List<(int Front, List<(Cand C, float S, float Lo, float Hi, float Rank, int Side)> Options)>();
            var backWork = new List<(int Front, List<(Cand C, float S, float Lo, float Hi, float Rank, int Side)> Options)>();
            Interlocked.Add(ref StreetUnitsTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            foreach (var u in units)
            {
                // its street wall: a side with no roof outside it and a wall run along it, the main door's way first, then the longest
                var options = new List<(Cand C, float S, float Lo, float Hi, float Rank, int Side)>();
                bool sawShort = false, sawRoof = false, sawNoStreet = false;   // --reasons (#2715)
                foreach (var (fx, fz) in new[] { (0f, -1f), (1f, 0f), (0f, 1f), (-1f, 0f) })
                {
                    bool alongX = fz != 0;
                    float mx = fx == 0 ? (u.X0 + u.X1) / 2 : fx > 0 ? u.X1 : u.X0;
                    float mz = fz == 0 ? (u.Z0 + u.Z1) / 2 : fz > 0 ? u.Z1 : u.Z0;
                    // which side it is, -1 for one inside the plan: a doorway is cut only in a wall on the plan's edge (#2715)
                    int edge = fz < 0 ? (u.Z0 <= -fp.Depth / 2 + 0.05f ? 0 : -1) : fx > 0 ? (u.X1 >= fp.Width / 2 - 0.05f ? 1 : -1)
                        : fz > 0 ? (u.Z1 >= fp.Depth / 2 - 0.05f ? 2 : -1) : u.X0 <= -fp.Width / 2 + 0.05f ? 3 : -1;
                    var p = fp.Center + fp.AxisU * mx + fp.AxisV * mz;
                    var dir = fp.AxisU * fx + fp.AxisV * fz;
                    var half = (alongX ? fp.AxisU : fp.AxisV) * ((alongX ? u.X1 - u.X0 : u.Z1 - u.Z0) / 2);
                    // the facing run's overlap with the unit along it, m
                    float Over(Cand c)
                    {
                        var t = new Vector2(-c.Normal.Y, c.Normal.X);
                        float a0 = t.Dot(p - half), a1 = t.Dot(p + half);
                        return Math.Min(Math.Max(a0, a1), c.S1) - Math.Max(Math.Min(a0, a1), c.S0);
                    }
                    // the street's facade across the unit (#2432): the front-most run facing its way in its half of the building
                    float front = float.MaxValue;
                    foreach (var c in walls)
                    {
                        float r = c.Normal.Dot(p) - c.Offset;
                        if (c.Normal.Dot(dir) >= UnitTurn && r >= -UnitForward && r < front && c.Offset > c.Normal.Dot(fp.Center)
                            && Over(c) >= UnitDoorWidth + 0.8f) front = r;
                    }
                    foreach (var c in walls)
                    {
                        // the plan box is a rectangle round the outline (#2386): an old town's crooked street facade stands up to
                        // UnitRecess inside the box's edge, so a unit's wall is the facing run behind its edge, not only the one on it;
                        // along a long crooked row (Lutry's Grand-Rue, #2432) the facade bends up to UnitTurn off the box's side and
                        // stands further in: the front-most facing run across the unit is its facade, however far in
                        float recess = c.Normal.Dot(p) - c.Offset;
                        bool own = recess <= UnitRecess || (CrookedRows && recess <= front + 0.5f && c.Offset > c.Normal.Dot(fp.Center));
                        if (c.Normal.Dot(dir) < (CrookedRows ? UnitTurn : 0.95f) || !own || recess < -UnitForward) { if (StreetShops.Why != null) tally[0]++; continue; }
                        var t = new Vector2(-c.Normal.Y, c.Normal.X);
                        float a0 = t.Dot(p - half), a1 = t.Dot(p + half);
                        float lo = Math.Max(Math.Min(a0, a1), c.S0), hi = Math.Min(Math.Max(a0, a1), c.S1);
                        if (hi - lo < UnitDoorWidth + 0.8f) { sawShort |= hi - lo > 0.5f; if (StreetShops.Why != null) tally[1]++; continue; }
                        // the street side has no roof outside it, measured at the wall itself
                        if (under(c.Normal * c.Offset + t * ((lo + hi) / 2) + c.Normal * 1.2f)) { sawRoof = true; if (StreetShops.Why != null) tally[2]++; continue; }
                        // a run only crooked rows take (turned past the box's side or deep inside it) faces a street or lane: a bend
                        // of an old town's row does, a square's or a courtyard's wall does not (#2432)
                        if ((recess > UnitRecess || c.Normal.Dot(dir) < 0.95f || recess < -UnitAhead)
                            && streetAhead(c.Normal * c.Offset + t * ((lo + hi) / 2), c.Normal) > StreetShops.FacingM)
                        { sawNoStreet = true; if (StreetShops.Why != null) tally[0]++; continue; }
                        options.Add((c, t.Dot(p), lo, hi, dir.Dot(mainOut) * 100f + (hi - lo) - Math.Max(0f, recess), edge));
                    }
                }
                // a unit running through from the street to a courtyard shows its shop to the street (#3024)
                if (EndShops && options.Count > 1)
                    for (int k = 0; k < options.Count; k++)
                    {
                        var o = options[k];
                        var along = new Vector2(-o.C.Normal.Y, o.C.Normal.X);
                        if (streetAhead(o.C.Normal * o.C.Offset + along * ((o.Lo + o.Hi) / 2), o.C.Normal) > StreetShops.FacingM) options[k] = o with { Rank = o.Rank - OffStreet };
                    }
                bool done = false;
                foreach (var (c, s, lo, hi, _, _) in options.OrderByDescending(o => GlassSlides && o.Side >= 0).ThenByDescending(o => o.Rank))
                {
                    float min = lo + UnitDoorWidth / 2 + 0.3f, max = hi - UnitDoorWidth / 2 - 0.3f;
                    float mid = Mathf.Clamp(s, min, max);
                    // the front fills the unit's street wall either side of its door, the door kept in its middle bay; where the
                    // lobby's door or a neighbour's stands there, the door slides along the unit's wall, nearest first (#2386), to
                    // the first place with a full front, else the one with the most glass (#2715: the first free place was often the
                    // wall's very end, a plain door on a wall with room for a shop window)
                    DoorSpot? best = null;
                    (Cand C, float S, float Want) bestAt = default;
                    string? bestPlain = null;
                    for (int k = 0; k <= 2 * UnitSlides; k++)
                    {
                        float at = mid + (k % 2 == 1 ? 1 : -1) * ((k + 1) / 2) * UnitSlideStep;
                        if (at < min - 1e-3f || at > max + 1e-3f) continue;
                        if (At(c, at, 2 * Math.Min(at - lo, hi - at) - 0.4f) is not { } d) continue;
                        if (best is not { } had || d.Span > had.Span + 0.01f) { best = d; bestAt = last; bestPlain = plain; }
                        if (!GlassSlides || d.Span >= VenueFront.MinSpan || d.FrontTop <= 0) break;
                    }
                    if (best is { } chosen)
                    {
                        last = bestAt;
                        Add(chosen);
                        done = true;
                        if (PlainWhy != null && bestPlain != null) PlainWhy[PlainKey(fp.Key.ToString(), chosen)] = bestPlain;
                    }
                    if (done) break;
                }
                // a unit running through to a back street (#2573, StreetBack: the planner made it one sales floor): its back door is
                // placed once the venues have taken their doors, a venue's WCs walled off its back wall
                if (done && fp.StreetBack && u.Z1 - u.Z0 >= fp.Depth - 0.05f)
                    backWork.Add((extra.Count - 1, options));
                // its other street walls in a town (#2573): placed once the venues have taken their doors, a venue's room planned round
                // its own walls (its WCs along a side wall)
                if (done && SideDoors && StreetShops.PlaceAt(tile, extra[^1].Position.X, extra[^1].Position.Z) is SettlementClass.OldTown or SettlementClass.CityCentre)
                    sideWork.Add((extra.Count - 1, options));
                if (!done && StreetShops.Why != null) { tally[options.Count == 0 ? 3 : 4]++; if (options.Count > 0) refusals.Add(refused ?? "?"); }
                if (!done && options.Count == 0 && StreetShops.Why != null) refusals.Add(NearestRun(u));
                if (!done && UnplacedWhy != null)
                    UnplacedWhy[FormattableString.Invariant($"{fp.Key}|{u.X0:F1},{u.Z0:F1}")] = options.Count > 0 ? $"door refused: {System.Text.RegularExpressions.Regex.Replace(refused ?? "?", "[-0-9.]+ m", "N m")}"
                        : sawShort ? "its facade in pieces under 2 m" : sawRoof ? "a roof over the walk" : sawNoStreet ? "its wall faces no street" : "no outside wall";
            }
            // each venue takes the free unit door nearest its point (a through unit's back door goes with its front one)
            foreach (int vi in dining)
            {
                var p = PointOf(Venues.At(vi));
                int best = -1;
                for (int i = 0; i < extra.Count; i++)
                    if (extra[i].Venue == 0 && !twins.Any(w => w.Back == i) && (best < 0 || new Vector2(extra[i].Position.X, extra[i].Position.Z).DistanceSquaredTo(p)
                            < new Vector2(extra[best].Position.X, extra[best].Position.Z).DistanceSquaredTo(p)))
                        best = i;
                // a venue's front is its bays round the door (MinSpan, #1292): a narrow unit's front (#2432) is a shop's, so a venue
                // taking that door keeps it plain, its name on a board over it
                if (best >= 0)
                {
                    var vd = VenueGlass(extra[best]);
                    extra[best] = vd with { Venue = vi + 1, Span = vd.Span >= VenueFront.MinSpan ? vd.Span : 0f };
                }
            }
            // a venue's front wins (#2573): a venue's door whose glass the doors of the units beside it cut short of MinSpan takes
            // the glass its unit asked for back, and the shop doors in it go (those units are reached through the one beside)
            var gone = new HashSet<int>();
            for (int i = 0; i < extra.Count; i++)
            {
                var v = extra[i];
                if (v.Venue == 0 || v.Span >= VenueFront.MinSpan || v.FrontTop <= 0 || !runOf.TryGetValue(i, out var run)) continue;
                var (c, sAt, want) = run;
                var t = new Vector2(-c.Normal.Y, c.Normal.X);
                float span = Math.Min(Math.Min(want, 2 * Math.Min(sAt - c.S0, c.S1 - sAt) - 0.2f), JointRoom(joints, c.Normal, c.Offset, sAt));
                var inside = new List<int>();
                bool OnWall(DoorSpot q) => Math.Abs(c.Normal.Dot(new Vector2(q.Position.X, q.Position.Z)) - c.Offset) <= 0.5f
                                           && new Vector2(q.Outward.X, q.Outward.Z).Dot(c.Normal) >= 0.9f;
                // every other door on the wall still cuts it, but a shop unit's
                foreach (var q in placed)
                {
                    if (!OnWall(q)) continue;
                    // placed keeps each door as it was added, before a venue took it: found by its place
                    int j = extra.FindIndex(e => e.Position == q.Position && e.Outward == q.Outward);
                    if (j == i || j >= 0 && extra[j].Venue == 0) continue;
                    span = Math.Min(span, 2 * (Math.Abs(t.Dot(new Vector2(q.Position.X, q.Position.Z)) - sAt) - q.Width / 2 - 0.3f));
                }
                if (WallsBehind) span = wall.SpanWithin(v.Position, v.Outward, span, v.FrontTop);
                float fit = VenueFront.Fit(span, v.Width);
                if (fit < VenueFront.MinSpan) continue;
                for (int j = 0; j < extra.Count; j++)
                    if (j != i && extra[j].Venue == 0 && OnWall(extra[j])
                        && Math.Abs(t.Dot(new Vector2(extra[j].Position.X, extra[j].Position.Z)) - sAt) < fit / 2 + extra[j].Width / 2 + 0.3f)
                        inside.Add(j);
                foreach (int j in inside) gone.Add(j);
                extra[i] = v with { Span = fit };
            }
            if (gone.Count > 0)
            {
                // the slots stay one after another: every door after one gone moves down
                var moved = new int[extra.Count];
                var kept = new List<DoorSpot>();
                int first = extra[0].Slot;
                for (int i = 0; i < extra.Count; i++)
                {
                    if (gone.Contains(i)) { moved[i] = -1; placed.RemoveAll(q => q.Position == extra[i].Position && q.Outward == extra[i].Outward); continue; }
                    moved[i] = kept.Count;
                    kept.Add(extra[i] with { Slot = first + kept.Count });
                }
                extra.Clear();
                extra.AddRange(kept);
                slot = first + extra.Count;
                // placed holds the kept doors under their old slots: only their places count there
                backWork = backWork.Where(w => moved[w.Front] >= 0).Select(w => (moved[w.Front], w.Options)).ToList();
                sideWork = sideWork.Where(w => moved[w.Front] >= 0).Select(w => (moved[w.Front], w.Options)).ToList();
            }
            // a through shop unit's door on the back street, the same shop's (a through unit no venue took)
            foreach (var (first, options) in backWork)
            {
                if (extra[first].Venue != 0) continue;
                var o0 = new Vector2(extra[first].Outward.X, extra[first].Outward.Z);
                bool twin = false;
                foreach (var (c, s, lo, hi, _, _) in options.Where(o => o.C.Normal.Dot(o0) <= -0.9f).OrderByDescending(o => o.Hi - o.Lo))
                {
                    var t = new Vector2(-c.Normal.Y, c.Normal.X);
                    if (streetAhead(c.Normal * c.Offset + t * ((lo + hi) / 2), c.Normal) > StreetShops.FacingM) continue;
                    float min = lo + UnitDoorWidth / 2 + 0.3f, max = hi - UnitDoorWidth / 2 - 0.3f;
                    float mid = Mathf.Clamp(s, min, max);
                    for (int k = 0; !twin && k <= 2 * UnitSlides; k++)
                    {
                        float at = mid + (k % 2 == 1 ? 1 : -1) * ((k + 1) / 2) * UnitSlideStep;
                        if (at < min - 1e-3f || at > max + 1e-3f) continue;
                        if (At(c, at, 2 * Math.Min(at - lo, hi - at) - 0.4f) is { } d) { Add(d); twins.Add((extra.Count - 1, first)); twin = true; }
                    }
                    if (twin) break;
                }
                if (StreetShops.Why != null && !twin) refusals.Add("no back door for a through unit");
            }
            // a shop unit's plain side doors along its other street walls: a plain door every SideDoorEvery m where no door on that
            // wall is within half of it, as near the middle of each stretch as the wall lets it stand
            foreach (var (fi, options) in sideWork)
            {
                if (extra[fi].Venue != 0) continue;
                int glazedSides = 0;   // the unit's sides with a second window (#2715): one a side, however the facade bends
                foreach (var (c, s, lo, hi, _, side) in options.OrderByDescending(o => o.Hi - o.Lo))
                {
                    var t = new Vector2(-c.Normal.Y, c.Normal.X);
                    if (hi - lo < UnitDoorWidth + 0.8f || streetAhead(c.Normal * c.Offset + t * ((lo + hi) / 2), c.Normal) > StreetShops.FacingM) continue;
                    // the doors on this wall already, along it
                    var on = placed.Where(q => Math.Abs(c.Normal.Dot(new Vector2(q.Position.X, q.Position.Z)) - c.Offset) < 0.6f
                                                && new Vector2(q.Outward.X, q.Outward.Z).Dot(c.Normal) > 0.9f)
                                   .Select(q => t.Dot(new Vector2(q.Position.X, q.Position.Z))).ToList();
                    int n = Math.Max(1, (int)MathF.Ceiling((hi - lo) / SideDoorEvery));
                    float step = (hi - lo) / n;
                    for (int k = 0; k < n; k++)
                    {
                        float want = lo + step * (k + 0.5f);
                        if (on.Any(x => Math.Abs(x - want) < SideDoorEvery / 2)) continue;
                        float min = lo + UnitDoorWidth / 2 + 0.3f, max = hi - UnitDoorWidth / 2 - 0.3f;
                        if (max < min) break;
                        float mid = Mathf.Clamp(want, min, max);
                        for (int j = 0; j <= 2 * UnitSlides; j++)
                        {
                            float at = mid + (j % 2 == 1 ? 1 : -1) * ((j + 1) / 2) * UnitSlideStep;
                            if (at < min - 1e-3f || at > max + 1e-3f) continue;
                            // glass round the unit's first door on each side (#2715), the shop's second window; the side's others
                            // stay plain: a real side street has one shop window and a back door, not a row of the same shop
                            bool glass = SideFronts && side >= 0 && (glazedSides & 1 << side) == 0
                                && !Quiet(c.Normal * c.Offset + t * at, c.Normal);
                            if (At(c, at, glass ? 2 * Math.Min(at - lo, hi - at) - 0.4f : 0f) is not { } d) continue;
                            d = glass ? ClearOfFronts(d) : d with { Span = 0f, FrontTop = 0f };
                            Add(d);
                            if (d.Span > 0)
                            {
                                sides.Add((extra.Count - 1, fi));
                                glazedSides |= 1 << side;
                                if (PlainWhy != null) PlainWhy[PlainKey(fp.Key.ToString(), d)] = SecondFront;
                            }
                            else if (PlainWhy != null) PlainWhy[PlainKey(fp.Key.ToString(), d)] = glass ? $"side door: {plain ?? "too little wall for glass"}" : "side door, plain by rule";
                            on.Add(at);
                            break;
                        }
                    }
                }
            }
            // what each glazed unit no venue took sells (#2261): the mapped shops first, the place's mix for the rest
            var free = Enumerable.Range(0, extra.Count).Where(i => extra[i].Venue == 0 && extra[i].Span > 0 && !twins.Any(w => w.Back == i)
                && !sides.Any(w => w.Side == i && (extra[w.Front].Span > 0 || sides.Any(v => v.Front == w.Front && v.Side < i)))).ToList();
            if (free.Count > 0)
            {
                var kinds = StreetShops.Assign(tile, index, free.Select(i => new Vector2(extra[i].Position.X, extra[i].Position.Z)).ToList(),
                    free.Select(i => $"{fp.Key}|{extra[i].Slot}").ToList(), OfficeUnits ? storeys : 0, out var mapped);
                for (int k = 0; k < free.Count; k++)
                {
                    int i = free[k];
                    // on a side street the shops the map names, and a share of the others; a corner shop keeps its window on the
                    // main street (#2715)
                    int shop = sides.Any(w => w.Side == i) ? sides.First(w => w.Side == i).Front : i;
                    if (!mapped[k] && !sides.Any(w => w.Front == shop)
                        && Fnv.Unit($"{fp.Key}|{extra[i].Slot}|quiet") >= Unnamed(Flat(extra[i]), new Vector2(extra[i].Outward.X, extra[i].Outward.Z)))
                    {
                        extra[i] = extra[i] with { Span = 0f, FrontTop = 0f };
                        if (PlainWhy != null) PlainWhy[PlainKey(fp.Key.ToString(), extra[i])] = "a quiet side street";
                        continue;
                    }
                    extra[i] = extra[i] with { Front = kinds[k] };
                }
            }
            // a unit's side fronts show its one shop: its front door's, or where that has no glass its first side front's (#2715)
            foreach (var (si, fi) in sides)
                if (extra[si].Front == ShopFrontKind.None)
                    extra[si] = extra[si] with { Front = extra[fi].Span > 0 ? extra[fi].Front : extra[sides.First(w => w.Front == fi).Side].Front };
            // a through unit's back door shows what its front does: the same shop, or the same venue under its board
            foreach (var (bi, fi) in twins)
            {
                var f0 = extra[fi];
                extra[bi] = extra[bi] with
                {
                    Venue = f0.Venue,
                    Front = f0.Venue == 0 && extra[bi].Span > 0 ? (f0.Front != ShopFrontKind.None ? f0.Front : extra[bi].Front) : extra[bi].Front,
                    Span = f0.Venue > 0 && extra[bi].Span < VenueFront.MinSpan ? 0f : f0.Span > 0 || f0.Venue > 0 ? extra[bi].Span : 0f,
                };
            }
            if (StreetShops.Why != null)
                StreetShops.Note(fp.Key.ToString(), $"{units.Count} units planned, {extra.Count} unit doors placed (runs off side {tally[0]}, short {tally[1]}, roofed {tally[2]}; units with no run {tally[3]}, door refused {tally[4]}{(refusals.Count > 0 ? ": " + string.Join(", ", refusals) : "")})");
            return extra;
        }

        // a building planned wing by wing (#1304: its outline peels into two or more) has rooms only where a wing stands:
        // a venue's door, and its glass, go only on a wall a wing is behind, or the plan has no room for them (the
        // wedge between two wings of an angled block). The door goes where the plan has a way in (#1292 with #1304).
        var wings = PlanOutline.Wings(b, fp.Center, fp.AxisU, fp.Width, fp.Depth);
        bool Backed(Vector2 xz, Vector2 n)
        {
            if (wings is not { Count: >= 2 }) return true;
            var q = xz - n * 1.0f - fp.Center;
            float x = q.Dot(fp.AxisU), z = q.Dot(fp.AxisV);
            return wings.Any(w => x >= w.X0 - 0.3f && x <= w.X1 + 0.3f && z >= w.Z0 - 0.3f && z <= w.Z1 + 0.3f);
        }

        // every venue its own door, even where the building has the one: the planner puts the stair behind the main
        // door, so the café beside it gets a door of its own rather than a lobby in front of it (owner, #1292)
        foreach (int vi in dining)
        {
            var v = Venues.At(vi);
            float want = VenueFront.SpanFor(v.Type, UnitDoorWidth);
            // the wall run nearest its point, the door as near the point as the front's span lets it stand, slid a bay
            // at a time off the doors already there
            var p = PointOf(v);
            // the main door's wall, the street front, unless the point is plainly nearer another (a point in the middle
            // of a block is no side's)
            foreach (var c in ranked.OrderBy(c => RunDistance(c, p) - (OnWall(c, fp.Door) ? StreetPull : 0f)))
            {
                var t = new Vector2(-c.Normal.Y, c.Normal.X);
                float half = Math.Min(want, c.S1 - c.S0 - 0.6f) / 2;
                float s0 = Mathf.Clamp(t.Dot(p), c.S0 + half + 0.3f, Math.Max(c.S0 + half + 0.3f, c.S1 - half - 0.3f));
                DoorSpot? d = null;
                // a quarter metre at a time either way, nearest first, over the whole run
                int slides = 2 * (int)MathF.Ceiling((c.S1 - c.S0) / SlideStep);
                for (int k = 0; k <= slides && d == null; k++)
                {
                    float s = s0 + (k % 2 == 1 ? 1 : -1) * ((k + 1) / 2) * SlideStep;
                    var xz = c.Normal * c.Offset + t * s;
                    if (!Backed(xz, c.Normal)) continue;
                    d = At(c, s, want) is { } at ? VenueGlass(at) : null;
                    // the glass only where a wing is behind it: a bay pair off at a time until both its ends are
                    if (d is { Span: > 0 } fronted)
                    {
                        float span = fronted.Span;
                        while (span >= VenueFront.MinSpan && !(Backed(xz + t * (span / 2), c.Normal) && Backed(xz - t * (span / 2), c.Normal)))
                            span -= 2 * VenueFront.Bay;
                        d = fronted with { Span = span >= VenueFront.MinSpan ? span : 0f };
                    }
                }
                if (d is not { } door) continue;
                Add(door with { Venue = vi + 1 });
                break;
            }
        }
        return extra;
    }

    /// <summary>How far a venue's door slides at a time along its wall to clear the doors already there, m.</summary>
    private const float SlideStep = 0.25f;

    /// <summary>How far a main door slides at a time along its wall to where the wall is high enough (#3070), m.</summary>
    private const float MainSlideStep = 0.5f;

    /// <summary>How much nearer than the street front another wall must be to a venue's point to take its door, m.</summary>
    private const float StreetPull = 4f;

    /// <summary>Whether a door stands on wall run <paramref name="c"/>.</summary>
    private static bool OnWall(Cand c, DoorSpot d) =>
        new Vector2(d.Outward.X, d.Outward.Z).Dot(c.Normal) > 0.95f && Math.Abs(c.Normal.Dot(new Vector2(d.Position.X, d.Position.Z)) - c.Offset) < 0.5f;

    /// <summary>How far a point is from a wall run, m.</summary>
    private static float RunDistance(Cand c, Vector2 p)
    {
        var t = new Vector2(-c.Normal.Y, c.Normal.X);
        float s = t.Dot(p), off = c.Normal.Dot(p) - c.Offset;
        float along = Math.Max(0, Math.Max(c.S0 - s, s - c.S1));
        return MathF.Sqrt(along * along + off * off);
    }

    /// <summary>One wall run a door could stand on: its plane, the run along it, and the door it would be.</summary>
    private sealed record Cand(float Score, Vector2 Normal, float Offset, float S0, float S1, DoorSpot Door);

    private static float Cross2(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        static float Cross(Vector2 o, Vector2 u, Vector2 v) => (u.X - o.X) * (v.Y - o.Y) - (u.Y - o.Y) * (v.X - o.X);
        float d1 = Cross(a, b, p), d2 = Cross(b, c, p), d3 = Cross(c, a, p);
        return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
    }

    /// <summary>
    /// Whether two doors of one building are too near each other to both be real, edge to edge:
    /// on the same wall, or round a corner, where two walls' runs both reach the same corner.
    /// </summary>
    private static bool TooClose(DoorSpot a, DoorSpot b, float gap = DoorBudget.MinGap)
    {
        var d = new Vector2(a.Position.X - b.Position.X, a.Position.Z - b.Position.Z);
        return d.Length() < a.Width / 2 + b.Width / 2 + gap;
    }

    private static Vector2 Flat(DoorSpot d) => new(d.Position.X, d.Position.Z);

    /// <summary>
    /// Whether two doors are on one facade (#1304): facing the same way, their walls within a step of each
    /// other. A facade the TIN breaks into slightly offset pieces is still one street front, and its doors
    /// keep <see cref="DoorBudget.Spacing"/> apart as they do along one run.
    /// </summary>
    private static bool SameFacade(DoorSpot a, DoorSpot b)
    {
        var n = new Vector2(a.Outward.X, a.Outward.Z);
        return n.Dot(new Vector2(b.Outward.X, b.Outward.Z)) > 0.95f && Math.Abs((Flat(a) - Flat(b)).Dot(n)) < 1.5f;
    }

    /// <summary>Where a triangle crosses the horizontal plane at <paramref name="y"/>, in plan (x, z).</summary>
    private static bool CutAt(Vector3 a, Vector3 b, Vector3 c, float y, out Vector2 p0, out Vector2 p1)
    {
        var hits = new List<Vector2>(3);
        void Edge(Vector3 u, Vector3 v)
        {
            if ((u.Y - y) * (v.Y - y) > 0 || Mathf.Abs(u.Y - v.Y) < 1e-6f) return;
            float s = (y - u.Y) / (v.Y - u.Y);
            hits.Add(new Vector2(u.X + (v.X - u.X) * s, u.Z + (v.Z - u.Z) * s));
        }
        Edge(a, b); Edge(b, c); Edge(c, a);
        p0 = p1 = default;
        if (hits.Count < 2) return false;
        p0 = hits[0];
        p1 = hits[1].DistanceSquaredTo(p0) > (hits.Count > 2 ? hits[2].DistanceSquaredTo(p0) : -1) ? hits[1] : hits[2];
        return p0.DistanceSquaredTo(p1) > 1e-6f;
    }

    /// <summary>Why the last garage door of this thread was not placed (the real-data probe, #694).</summary>
    [ThreadStatic] internal static string? GarageWhyNot;

    /// <summary>
    /// The rectangle a garage is planned in (#694), in the plan's frame (x across the front wall, z from the front, both from the
    /// box's centre): the whole box when the generator plans the building as one, else the wing of the outline (an L, a U, a ring,
    /// or the one wing a bent or skewed block peels into, #598) whose front edge is on the facade the main door is on and that
    /// stretches across it; the largest if several do. Null when no wing stands on that wall. <paramref name="door"/> is the main
    /// door in tile-local metres.
    /// </summary>
    internal static RectPlan? GarageRect(Building b, Vector2 center, Vector2 u, Vector2 outward, float w, float dpt, Vector2 door)
    {
        var candidates = new[] { u, -u, new Vector2(-u.Y, u.X), new Vector2(u.Y, -u.X) };
        var edge = candidates.OrderByDescending(c => c.Dot(outward)).First();
        var back = -edge;
        var axisU = new Vector2(back.Y, -back.X);
        bool alongU = Mathf.Abs(axisU.Dot(u)) > 0.5f;
        float width = Mathf.Clamp(alongU ? w : dpt, MinSide, SideMax(b)), depth = Mathf.Clamp(alongU ? dpt : w, MinSide, SideMax(b));
        var wings = PlanOutline.Wings(b, center, axisU, width, depth);
        if (wings is not { Count: >= 1 }) return new RectPlan(-width / 2, -depth / 2, width / 2, depth / 2);
        // the wing on the door's wall: its front edge at the facade, the door along it
        var q = door - center;
        float dx = q.Dot(axisU), dz = q.Dot(back);
        RectPlan? best = null;
        foreach (var r in wings)
            if (dx >= r.X0 - 0.5f && dx <= r.X1 + 0.5f && Math.Abs(r.Z0 - dz) <= 2.0f
                && (best is not { } cur || (r.X1 - r.X0) * (r.Z1 - r.Z0) > (cur.X1 - cur.X0) * (cur.Z1 - cur.Z0))) best = r;
        return best;
    }

    /// <summary>
    /// Whether the generator plans this building as its one box and not wing by wing (<see cref="PlanOutline"/>
    /// on the same frame <c>Compute</c> ends with).
    /// </summary>
    internal static bool PlannedAsBox(Building b, Vector2 center, Vector2 u, Vector2 outward, float w, float dpt)
    {
        var candidates = new[] { u, -u, new Vector2(-u.Y, u.X), new Vector2(u.Y, -u.X) };
        var edge = candidates.OrderByDescending(c => c.Dot(outward)).First();
        var back = -edge;
        var axisU = new Vector2(back.Y, -back.X);
        bool alongU = Mathf.Abs(axisU.Dot(u)) > 0.5f;
        float width = alongU ? w : dpt, depth = alongU ? dpt : w;
        return PlanOutline.Wings(b, center, axisU, Mathf.Clamp(width, MinSide, SideMax(b)), Mathf.Clamp(depth, MinSide, SideMax(b))) is not { Count: >= 1 };
    }

    /// <summary>
    /// Whether the door's centre, a metre up, lies on one of the building's own triangles, within
    /// 12 cm of it. A door that only scores well can still hang in the air beside the wall.
    /// </summary>
    public static bool DoorOnWall(Building b, DoorSpot door)
    {
        var p = door.Position + Vector3.Up * Math.Min(1.0f, door.Height * 0.5f) - door.Outward * 0.03f;
        // a unit stepped down a sloped street (#2418) opens in the footing under the solid's base: its wall is the one above
        p.Y = Math.Max(p.Y, b.MinY + 0.3f);
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            // most are nowhere near (#2844): outside the triangle's bounds by more than the 12 cm and the slack below allow
            if (Outside(p.X, a.X, c.X, d.X) || Outside(p.Z, a.Z, c.Z, d.Z) || Outside(p.Y, a.Y, c.Y, d.Y)) continue;
            var n = (c - a).Cross(d - a);
            float len = n.Length();
            if (len < 1e-6f) continue;
            n /= len;
            float dist = (p - a).Dot(n);
            if (Mathf.Abs(dist) > 0.12f) continue;
            var q = p - n * dist;
            // barycentric, with a little slack so a point on a shared edge counts
            var v0 = c - a; var v1 = d - a; var v2 = q - a;
            float d00 = v0.Dot(v0), d01 = v0.Dot(v1), d11 = v1.Dot(v1), d20 = v2.Dot(v0), d21 = v2.Dot(v1);
            float den = d00 * d11 - d01 * d01;
            if (Mathf.Abs(den) < 1e-9f) continue;
            float v = (d11 * d20 - d01 * d21) / den, w = (d00 * d21 - d01 * d20) / den;
            if (v >= -0.02f && w >= -0.02f && v + w <= 1.02f) return true;
        }
        return false;

        static bool Outside(float p, float a, float b, float c)
        {
            float lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c)), slack = 0.15f + (hi - lo) * 0.1f;
            return p < lo - slack || p > hi + slack;
        }
    }

    private sealed class Facet
    {
        public readonly Vector2 Normal;
        public readonly float Offset;
        public readonly List<(float, float)> Spans = new();
        public Facet(Vector2 normal, float offset) { Normal = normal; Offset = offset; }

        /// <summary>Longest continuous stretch of wall on this line (two wings of a U are two runs).</summary>
        public (float, float) LongestRun()
        {
            if (Spans.Count == 0) return (0, 0); // wall entirely above door height
            Spans.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            (float, float) best = (0, 0), cur = Spans[0];
            foreach (var s in Spans)
            {
                if (s.Item1 <= cur.Item2 + 0.05f) cur.Item2 = Math.Max(cur.Item2, s.Item2);
                else
                {
                    if (cur.Item2 - cur.Item1 > best.Item2 - best.Item1) best = cur;
                    cur = s;
                }
            }
            return cur.Item2 - cur.Item1 > best.Item2 - best.Item1 ? cur : best;
        }
    }

    /// <summary>Road vertices hashed into 20 m cells, so a tile's thousand buildings each find their street quickly.</summary>
    private sealed class RoadPoints
    {
        private const float Cell = 20f;
        private readonly Dictionary<(int, int), List<(Vector2 P, RoadClass C)>> _cells = new();
        /// <summary>The same centrelines with a point every <see cref="DenseStep"/> m, for <see cref="NearestStreet"/>: a straight
        /// street's vertices can stand 50 m apart, and a door 5 m from it was "no street" by its nearest vertex (#2386).</summary>
        private readonly Dictionary<(int, int), List<(Vector2 P, RoadClass C)>> _dense = new();
        private const float DenseStep = 2f;

        /// <summary>The streets' and motorways' centrelines, for a garage door's road link (#558); empty in the paths index.</summary>
        public readonly List<GarageLink.Road> Roads = new();

        /// <summary>The roads it was built from, for <see cref="OpensOnto"/>.</summary>
        public RoadTile? Tile { get; private init; }

        /// <summary>
        /// Streets only by default: a front door faces the street, and a footpath or farm track
        /// running past the back garden is often nearer than the road in front. With
        /// <paramref name="paths"/> the index holds paths and tracks instead, the fallback for a
        /// building no street reaches.
        /// </summary>
        public static RoadPoints Build(RoadTile? roads, bool paths = false)
        {
            var r = new RoadPoints { Tile = roads };
            if (roads == null) return r;
            foreach (var s in roads.Segments)
            {
                if (!paths && s.Class < RoadClass.Railway && s.PointCount >= 2) r.Roads.Add(new GarageLink.Road(s.Class, s.Width, s.Points));
                // somewhere a front door faces: not motorways, rail or rivers
                if (s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp
                    || s.Class >= RoadClass.Railway) continue;
                bool isPath = s.Class is RoadClass.Track or RoadClass.Path or RoadClass.Link;
                if (isPath != paths) continue;
                for (int i = 0; i < s.PointCount; i++)
                {
                    var p = new Vector2(s.Points[i * 3], s.Points[i * 3 + 2]);
                    var k = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell));
                    if (!r._cells.TryGetValue(k, out var list)) r._cells[k] = list = new();
                    list.Add((p, s.Class));
                    r.Dense(p, s.Class);
                    if (i == 0) continue;
                    var q = new Vector2(s.Points[(i - 1) * 3], s.Points[(i - 1) * 3 + 2]);
                    int n = (int)MathF.Ceiling(q.DistanceTo(p) / DenseStep);
                    for (int j = 1; j < n; j++) r.Dense(q.Lerp(p, j / (float)n), s.Class);
                }
            }
            return r;
        }

        private void Dense(Vector2 p, RoadClass c)
        {
            var k = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell));
            if (!_dense.TryGetValue(k, out var list)) _dense[k] = list = new();
            list.Add((p, c));
        }

        public Vector2? Nearest(Vector2 at, float reach)
        {
            if (_cells.Count == 0) return null;
            int span = (int)MathF.Ceiling(reach / Cell);
            int cx = (int)MathF.Floor(at.X / Cell), cz = (int)MathF.Floor(at.Y / Cell);
            Vector2? best = null;
            float bestD = reach * reach;
            for (int x = cx - span; x <= cx + span; x++)
                for (int z = cz - span; z <= cz + span; z++)
                    if (_cells.TryGetValue((x, z), out var list))
                        foreach (var (p, _) in list)
                        {
                            float d = p.DistanceSquaredTo(at);
                            if (d < bestD) { bestD = d; best = p; }
                        }
            return best;
        }

        /// <summary>The nearest street vertex's distance and class within <paramref name="reach"/> (#2261), or null.</summary>
        public StreetShops.Street? NearestStreet(Vector2 at, float reach)
        {
            if (_dense.Count == 0) return null;
            int span = (int)MathF.Ceiling(reach / Cell);
            int cx = (int)MathF.Floor(at.X / Cell), cz = (int)MathF.Floor(at.Y / Cell);
            StreetShops.Street? best = null;
            float bestD = reach * reach;
            for (int x = cx - span; x <= cx + span; x++)
                for (int z = cz - span; z <= cz + span; z++)
                    if (_dense.TryGetValue((x, z), out var list))
                        foreach (var (p, c) in list)
                        {
                            float d = p.DistanceSquaredTo(at);
                            if (d < bestD) { bestD = d; best = new StreetShops.Street(0, c); }
                        }
            return best is { } s ? s with { Distance = MathF.Sqrt(bestD) } : null;
        }
    }
}
