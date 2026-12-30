using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Fixture;

/// <summary>
/// The ski area (#3435, <c>docs/notes/world/ski-lifts.md</c>): one of every type of lift, side by side on one snow slope, so that each
/// can be seen, ridden and checked without the real map. Metres from the start (the spawn, in the valley), X east, Y north;
/// every lift runs due north. West, a gentle nursery slope with the two shortest; from <see cref="FirstX"/> on, the others, one every
/// <see cref="Apart"/> m, in the order of <see cref="Main"/>. Five start in a closed hall and the last ends in one; the last but one has a walled building over both ends that stays closed.
/// A new type gets a row here (<c>FixtureLiftsTests</c> fails until it has one).
/// </summary>
public static class FixtureLifts
{
    public const double Flat = FixtureCourse.FlatHeight;
    /// <summary>The bottom and top stations' ends; the ground is level round both.</summary>
    public const double FootY = 30, TopY = 545;
    /// <summary>Where the slope starts and where its plateau does, and how high that is.</summary>
    public const double RiseY = 70, BrowY = 500, High = 110;
    public const double FirstX = -364, Apart = 56;
    /// <summary>The nursery slope: its lifts' top, its plateau's start and height.</summary>
    public const double NurseryTopY = 215, NurseryBrowY = 175, NurseryHigh = 14, NurseryX0 = -660, NurseryX1 = -500;

    /// <param name="Mast">How high its cable is over the ground at its pylons, m; <paramref name="Span"/>: from one to the next, m.</param>
    /// <param name="Hall">Width and depth of the closed hall round its bottom end, m.</param>
    public sealed record Kind(string Name, RoadClass Class, string Type, int Seats, double Mast, double Span,
        (float Width, float Depth)? Hall = null)
    {
        public bool? Detachable { get; init; }
        public bool Bubble { get; init; }
        public bool Island { get; init; }
        public int? Only { get; init; }
        /// <summary>A walled building over both ends that stays closed: no hall of it is known.</summary>
        public bool Walled { get; init; }
        /// <summary>A station half way.</summary>
        public bool Middle { get; init; }
        /// <summary>Its hall is cut out of a building that goes on so far behind it, m, with a passage through that to the door.</summary>
        public float Passage { get; init; }
        /// <summary>The closed hall round its top end, as the lift data has it: its walls right of the way-up cable's end and up the line from it, m.</summary>
        public float[]? TopHall { get; init; }
    }

    /// <summary>How wide a <see cref="Kind.Walled"/> lift's buildings are, m.</summary>
    public const float WalledWidth = 28;

    /// <summary>On the nursery slope, from the west.</summary>
    public static readonly Kind[] Nursery =
    [
        new("Rope tow", RoadClass.RopeTow, "rope_tow", 1, 1, 20),
        new("Magic carpet", RoadClass.RopeTow, "magic_carpet", 1, 1, 20),
    ];

    /// <summary>On the slope, from the west.</summary>
    public static readonly Kind[] Main =
    [
        new("Platter lift", RoadClass.SkiLift, "platter", 1, 7, 60),
        new("J-bar lift", RoadClass.SkiLift, "j-bar", 1, 7, 60),
        new("T-bar lift", RoadClass.SkiLift, "t-bar", 2, 7, 60),
        new("Two-seat chairlift", RoadClass.Chairlift, "chair_lift", 2, 9, 60) { Detachable = false },
        new("Four-seat chairlift", RoadClass.Chairlift, "chair_lift", 4, 10, 75) { Detachable = true },
        new("Six-seat chairlift with bubbles", RoadClass.Chairlift, "chair_lift", 6, 11, 75) { Detachable = true, Bubble = true },
        new("Combined lift", RoadClass.Cableway, "mixed_lift", 6, 13, 80) { Detachable = true, Bubble = true },
        new("Gondola", RoadClass.Cableway, "gondola", 8, 14, 90) { Detachable = true },
        new("Gondola with a mid-station", RoadClass.Cableway, "gondola", 10, 14, 90) { Detachable = true, Middle = true },
        new("Cable car", RoadClass.Cableway, "cable_car", 80, 26, 103),
        new("Cable car, platform between", RoadClass.Cableway, "cable_car", 60, 26, 103) { Island = true },
        new("Small cable car, one cabin", RoadClass.Cableway, "cable_car", 12, 22, 103) { Only = 0 },
        new("Gondola from a hall", RoadClass.Cableway, "gondola", 8, 14, 90, (22, 30)) { Detachable = true },
        new("Cable car from a hall", RoadClass.Cableway, "cable_car", 80, 26, 103, (28, 26)),
        new("Small cable car from a hall", RoadClass.Cableway, "cable_car", 12, 22, 103, (17, 20)),
        new("Chairlift from a hall", RoadClass.Chairlift, "chair_lift", 4, 10, 75, (24, 24)) { Detachable = true },
        new("Gondola from a large building", RoadClass.Cableway, "gondola", 8, 14, 90, (22, 26)) { Detachable = true, Passage = 9 },
        new("Chairlift between closed buildings", RoadClass.Chairlift, "chair_lift", 4, 10, 75) { Detachable = true, Walled = true },
        // the hall of Verdasio-Rasa's top: the only way in is behind the cabins
        new("Small cable car to a tight hall", RoadClass.Cableway, "cable_car", 8, 22, 103) { Island = true, TopHall = [-7.9f, -7.2f, 2.1f, 6.6f] },
    ];

    /// <summary>Where a lift of <see cref="Main"/> or <see cref="Nursery"/> runs, metres east of the start.</summary>
    public static double X(int main) => FirstX + Apart * main;
    public static double NurseryX(int k) => -605 + 50 * k;

    /// <summary>The ground: the valley, the slope and its plateau, falling away on both sides; the nursery slope beside it.</summary>
    public static double Ground(double x, double y)
    {
        double main = High * Smooth((y - RiseY) / (BrowY - RiseY)) * Side(x, FirstX - 40, X(Main.Length - 1) + 50, 110);
        double nursery = NurseryHigh * Smooth((y - RiseY) / (NurseryBrowY - RiseY)) * Side(x, NurseryX0, NurseryX1, 40);
        return Flat + Math.Max(main, nursery);

        static double Side(double x, double from, double to, double fall) => Math.Min(Smooth((x - from + fall) / fall), Smooth((to + fall - x) / fall));
        static double Smooth(double t) => Math.Clamp(t, 0, 1) is var c ? c * c * (3 - 2 * c) : 0;
    }

    public static FixtureCourse Create()
    {
        double west = FirstX - 35, east = X(Main.Length - 1) + 45;
        var c = new FixtureCourse { Name = "lifts", Terrain = Ground, Extent = (NurseryX0 - 60, -160, east + 130, TopY + 110) };
        // the lane along the valley, clear of the stations' queues
        var lane = new List<(double X, double Y, double Z)>();
        for (double x = NurseryX0; x <= east; x += 2) lane.Add((x, -70, Flat));
        c.Road(RoadClass.Road, lane);
        c.Slopes.Add(new FixtureCourse.Slope("Lift slope", PisteDifficulty.Easy, Box(west, -30, east, TopY + 60)));
        c.Slopes.Add(new FixtureCourse.Slope("Nursery slope", PisteDifficulty.Novice, Box(NurseryX0, -30, NurseryX1, NurseryTopY + 40)));
        for (int k = 0; k < Nursery.Length; k++) Add(c, Nursery[k], NurseryX(k), NurseryTopY);
        for (int k = 0; k < Main.Length; k++) Add(c, Main[k], X(k), TopY);
        return c;

        static (double, double)[] Box(double x0, double y0, double x1, double y1) => [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
    }

    /// <summary>Where a passage leaves its hall's back wall, right of the way-up cable, m.</summary>
    private const float PassageAt = 4;
    private static double Middle(Kind kind) => kind.Type == "cable_car" ? kind.Seats <= World.Ropeways.RopewayLine.SmallSeats ? kind.Island ? 3 : 2.25 : 4 : 2.25;

    private static void Add(FixtureCourse c, Kind kind, double x, double top)
    {
        // the cable: near the ground at its ends (the game brings it to the height its carriers need), on a pylon every span
        int spans = Math.Max(1, (int)Math.Round((top - FootY) / kind.Span));
        var cable = new List<(double X, double Y, double Z)>();
        var pylons = new List<float>();
        for (int i = 0; i <= spans; i++)
        {
            double y = FootY + (top - FootY) * i / spans;
            bool end = i == 0 || i == spans;
            cable.Add((x, y, Ground(x, y) + (end ? Math.Min(4, kind.Mast) : kind.Mast)));
            if (!end) pylons.Add((float)(y - FootY));
        }
        double up = x + Middle(kind);   // the way-up cable, which a hall is measured from
        if (kind is { Passage: > 0, Hall: { } large })
        {
            // what the hall leaves of the building: on both sides of the passage (LiftLeaves cuts a real one so)
            const float beside = 1.4f;
            double behind = FootY + 9 - large.Depth, left = up - 3 - large.Width / 2, right = up - 3 + large.Width / 2, way = up + PassageAt;
            foreach (var (x0, x1) in new[] { (left - 6, way - beside), (way + beside, right + 6) })
                c.Blocks.Add(new FixtureCourse.Block((x0 + x1) / 2, behind - kind.Passage / 2, (float)(x1 - x0), kind.Passage - 0.1f, 9, Kind: BuildingKind.Commercial, Floors: 3));
        }
        if (kind.Walled)
            foreach (double y in new[] { FootY - 6, top + 6 })
                c.Blocks.Add(new FixtureCourse.Block(x, y, WalledWidth, 30, 9, Kind: BuildingKind.Commercial, Floors: 2));
        c.Lift(kind.Class, cable, new RopewayInfo(x, FootY, x, top, kind.Type, 0, kind.Seats, kind.Detachable, kind.Name)
        {
            Bubble = kind.Bubble ? true : null, Island = kind.Island ? true : null, Only = kind.Only, Pylons = [.. pylons],
            Stations = kind.Middle ? [(float)((top - FootY) / 2)] : null,
            Ground0 = (float)Ground(x, FootY), Ground1 = (float)Ground(x, top), Closed0 = kind.Hall != null || kind.Walled ? true : null, Closed1 = kind.TopHall != null || kind.Walled ? true : null,
            // in the frame of the way-up cable, half the track distance right of the line: its middle a little to the queue's side
            Hall0 = kind.Hall is { } h ? [-3 - h.Width / 2, 9 - h.Depth, h.Width / 2 - 3, 9] : null, Hall1 = kind.TopHall,
            Doors0 = kind.Passage > 0 ? [(float)World.Ropeways.LiftWall.Behind, PassageAt, kind.Passage] : null,
        });
    }
}
