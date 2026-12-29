namespace UnitSport.Terrain;

// Which form an estate's entrance takes and what wall it covers (#3145): plain arithmetic along one wall, no Godot, so the rule
// is unit-tested and the survey, the building's mesh and the dressing all read the same answer.
public static partial class EstateEntrance
{
    /// <summary>
    /// One entrance's form: the door it stands round, how many flats have a letterbox (0: no room outside, they stay in the
    /// lobby), whether there is wall for the side glass, and which side it is on (letterboxes always on the other).
    /// </summary>
    public readonly record struct Shape(float DoorWidth, float DoorHeight, int Boxes, bool SideGlass, bool Mirrored);

    /// <summary>The door frame's width (the building mesh draws it), the side glass's and the glass over the door's height, m.</summary>
    public const float Jamb = 0.12f, GlassWidth = 0.9f, TransomHeight = 0.17f;

    /// <summary>One letterbox's face and depth, the most of them outside, and the height of the top row's upper edge, m.</summary>
    public const float BoxWidth = 0.36f, BoxHeight = 0.30f, BoxDepth = 0.28f, BoxTop = 1.78f;
    public const int BoxColumns = 3, MaxBoxes = 12;

    /// <summary>The bell panel's face and the height of its middle, m.</summary>
    public const float BellWidth = 0.16f, BellHeight = 0.38f, BellMid = 1.4f;

    private const float Gap = 0.12f;

    /// <summary>The wall panel behind the bells and the letterboxes: how far past them it runs, and its thickness, m.</summary>
    public const float PanelEdge = 0.12f, PanelOut = 0.02f;

    /// <summary>The wall an entrance takes from the middle of its door to the end of the panel behind its letterboxes, m (0 boxes: to the jamb).</summary>
    public static float BoxesReach(float doorWidth, int boxes) =>
        doorWidth / 2 + Jamb + (boxes > 0 ? Gap + BoxColumns * BoxWidth + PanelEdge : 0f);

    /// <summary>The wall it takes on the other side, to the end of the panel behind its bells, m.</summary>
    public static float GlassReach(float doorWidth, bool sideGlass) =>
        doorWidth / 2 + Jamb + (sideGlass ? GlassWidth : 0f) + Gap + BellWidth + PanelEdge;

    /// <summary>The wall the panel covers at least, along +X from the door's middle, m (<see cref="PanelSpan"/> takes in every window it touches).</summary>
    public static (float From, float To) Reach(Shape s)
    {
        float boxes = BoxesReach(s.DoorWidth, s.Boxes), glass = GlassReach(s.DoorWidth, s.SideGlass);
        return s.Mirrored ? (-glass, boxes) : (-boxes, glass);
    }

    /// <summary>The letterboxes of a stairwell: two flats a landing (the tiles do not say how many there are), whole rows of three, 12 at most.</summary>
    public static int BoxesFor(int storeys) =>
        Math.Min(MaxBoxes, (Math.Max(1, storeys) * 2 + BoxColumns - 1) / BoxColumns * BoxColumns);

    // ---- the window grid along a wall ---------------------------------------------------------------------------

    /// <summary>A window's opening in its column of the grid and with its folded shutters, as shares of the column, and its head as a
    /// share of the storey: building.gdshaderinc's (wlo, whi, leaf_w).</summary>
    public const float GlassLo = 0.30f, GlassHi = 0.70f, ShutterLo = 0.10f, ShutterHi = 0.90f, WindowHead = 0.76f;

    /// <summary>One wall's window grid: its length, m, how much the grid is stretched to fit whole columns, and whether its windows can have shutters.</summary>
    public readonly record struct Wall(float Length, float Scale, bool Shutters)
    {
        /// <summary>A column's width on the wall, m.</summary>
        public float Column => Balconies.WindowSpacing / Scale;
        public float Lo => Shutters ? ShutterLo : GlassLo;
        public float Hi => Shutters ? ShutterHi : GlassHi;
    }

    /// <summary>Blocks of more than five storeys, and tall storeys, have no shutters (the shader's rule); lower ones may.</summary>
    public static bool MayHaveShutters(float storeyCount, float storey) => storeyCount < 5.5f && storey < 3.6f;

    /// <summary>A stretch of wall (m from its start) moved out at each end past the window it would cut.</summary>
    public static (float From, float To) PanelSpan(Wall w, float from, float to)
    {
        return (MathF.Min(from, Past(from, -1f)), MathF.Max(to, Past(to, 1f)));

        float Past(float x, float way)
        {
            float c = x / w.Column, col = MathF.Floor(c), f = c - col;
            if (f <= w.Lo - 0.02f || f >= w.Hi + 0.02f) return x;
            return Math.Clamp((col + (way > 0f ? w.Hi : w.Lo)) * w.Column + way * 0.08f, 0f, w.Length);
        }
    }

    /// <summary>How many windows of the grid a stretch of wall touches.</summary>
    public static int Windows(Wall w, float from, float to)
    {
        int n = 0, columns = (int)MathF.Round(w.Length / w.Column);
        for (int c = 0; c < columns; c++)
            if ((c + w.Hi) * w.Column > from && (c + w.Lo) * w.Column < to) n++;
        return n;
    }

    // ---- the choice ---------------------------------------------------------------------------------------------

    /// <summary>How far a door may be moved along its wall from the register's point, and the steps tried, m.</summary>
    public const float MaxShift = 1.5f, ShiftStep = 0.25f;

    /// <summary>Where an entrance goes: its door's middle along the wall, m, its form, and the wall its panel covers with how many windows.</summary>
    public readonly record struct Place(float At, Shape Shape, float From, float To, int Windows);

    /// <summary>
    /// The place and form of the entrance whose register point is at <paramref name="at"/> along the wall, in the stretch
    /// <paramref name="free"/> left to it. The fullest form that fits (letterboxes and side glass, then side glass, then the bells
    /// alone); then the fewest windows taken; then the least shift. <paramref name="sign"/> is +1 where the wall's own
    /// direction is the entrance's +X. Null when not even the bells fit.
    /// </summary>
    public static Place? Choose(Wall wall, (float From, float To) free, float at, float sign, float doorWidth, float doorHeight,
        int boxes, float maxShift = MaxShift)
    {
        Place? best = null;
        var bestRank = (Form: int.MaxValue, Windows: 0, Shift: 0f, Mirrored: 0);
        int steps = (int)MathF.Round(maxShift / ShiftStep);
        for (int k = -steps; k <= steps; k++)
            for (int form = 0; form < 3; form++)
                foreach (bool mirrored in (ReadOnlySpan<bool>)[false, true])
                {
                    var shape = new Shape(doorWidth, doorHeight, form == 0 ? boxes : 0, form < 2, mirrored);
                    var (a, b) = Reach(shape);
                    float u = at + k * ShiftStep, from = sign > 0f ? u + a : u - b, to = sign > 0f ? u + b : u - a;
                    if (from < free.From || to > free.To) continue;
                    var (p0, p1) = PanelSpan(wall, from, to);
                    var rank = (form, Windows(wall, p0, p1), MathF.Abs(k * ShiftStep), mirrored ? 1 : 0);
                    if (rank.CompareTo(bestRank) >= 0) continue;
                    bestRank = rank;
                    best = new Place(u, shape, p0, p1, rank.Item2);
                }
        return best;
    }

    // ---- which entrances of a block get a door --------------------------------------------------------------------

    /// <summary>The most entrances one block gets: each is a stairwell in its plan.</summary>
    public const int MaxDoors = 16;

    /// <summary>
    /// One side of a block, from <see cref="Lo"/> to <see cref="Hi"/> along it, m, with a stairwell <see cref="WellW"/> wide behind each
    /// door. Doors are asked in order along it; the interior planner keeps every one this line keeps.
    /// </summary>
    public struct Stairwells(float lo, float hi, float wellW)
    {
        private float _last = float.NegativeInfinity;
        public readonly float Lo => lo;
        public readonly float Hi => hi;
        public readonly float WellW => wellW;

        /// <summary>The least from one stairwell's middle to the next: a stairwell and one flat, or a shop, with the planner's walls and a hand of slack, m.</summary>
        public readonly float Gap => wellW + Interiors.GarageRule.MinFlatSide + 0.35f;

        /// <summary>
        /// Whether the wing holds a stairwell behind this side at all, <paramref name="deep"/> m from it to the back, as the planner decides:
        /// the stairwell (without its passage in a narrow wing) and a flat beside it, and two flights with their landings behind each other.
        /// </summary>
        public readonly bool Fits(float deep, float storeyHeight) =>
            hi - lo >= wellW - Interiors.GarageRule.WalkWidth + Interiors.GarageRule.MinFlatSide
            && deep >= Interiors.GarageRule.FrontLanding + Interiors.GarageRule.MidLanding + Interiors.GarageRule.CorridorWidth
                + 0.22f * MathF.Ceiling(storeyHeight / 2 / Interiors.GarageRule.StairRiser);

        /// <summary>The middle of the stairwell behind a door: inside the plan, as the planner moves it.</summary>
        public readonly float Well(float along) => Math.Clamp(along, lo + wellW / 2, hi - wellW / 2);

        /// <summary>Whether a door there is far enough from the last one kept.</summary>
        public readonly bool Takes(float along) => Well(along) - _last >= Gap;

        /// <summary>Whether a door at <paramref name="next"/> can be kept beside one at <paramref name="along"/>.</summary>
        public readonly bool Apart(float along, float next) => Well(next) - Well(along) >= Gap;

        public void Keep(float along) => _last = Well(along);
    }

    /// <summary>Which of <paramref name="count"/> doors in a row are kept when there are more than <paramref name="most"/>: spread along it, the first and the last among them.</summary>
    public static IEnumerable<int> Spread(int count, int most) =>
        count <= most ? Enumerable.Range(0, count) : Enumerable.Range(0, most).Select(i => i * (count - 1) / (most - 1));

    /// <summary>
    /// How far a shop's glass may reach from its door toward another door on its wall, m: short of that door, and of an entrance's
    /// panel. <paramref name="from"/>: the shop's door from the other one, along the wall run (against the entrance's +X).
    /// </summary>
    public static float GlassRoom(float from, float doorWidth, float panelFrom, float panelTo)
    {
        float taken = doorWidth / 2 + 0.3f;
        if (panelTo > panelFrom) taken = MathF.Max(taken, (from > 0f ? -panelFrom : panelTo) + 0.1f);
        return MathF.Abs(from) - taken;
    }
}
