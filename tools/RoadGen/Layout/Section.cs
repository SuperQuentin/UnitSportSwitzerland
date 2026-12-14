namespace UnitSport.Tools.RoadGen.Layout;

using System.Globalization;
using System.Text;
using UnitSport.Terrain.Format;

/// <summary>
/// Where an arriving bike lane's riders stop at the lights (#818, the user's rule, the same for every move): ahead of the
/// cars at an advanced line where the street they go into carries their way on (a bike lane or path), else in a bike box
/// in front of the cars (SSV 6.26; ASTRA: box 4.0 m, advanced line 3.0 m). None without lights.
/// </summary>
public enum BikeStop : byte { None, Advanced, Box }

/// <summary>Which way a strip's traffic goes, seen from the junction: toward it (in), away from it (out), or none.</summary>
public enum StripWay : sbyte { Out = -1, None = 0, In = 1 }

/// <summary>
/// One strip across an arm (#818): its kind, its width (m), its traffic's way, the moves an in-lane makes at the junction
/// and an id that stays the same along the arm, so the same id at both ends of a transition is the same lane.
/// <see cref="SharedWithBikes"/>: a car lane cyclists ride in too (a right pocket beside a bike lane between, the user's rule:
/// riders turning right share it where their own lane at the kerb did not fit: a bike connector from it, no bike symbol in it).
/// </summary>
public readonly record struct Strip(StripKind Kind, double Width, StripWay Way = StripWay.None, SignalMoves Moves = SignalMoves.None, int Id = 0,
    bool SharedWithBikes = false, BikeStop Stop = BikeStop.None)
{
    /// <summary>Lies between the carriageway's kerbs (lanes, hatches, islands).</summary>
    public bool InCarriageway => StripKinds.InCarriageway(Kind);

    public bool IsCarLane => Kind == StripKind.CarLane;

    /// <summary>A bus lane (#1107): neither a car lane nor a bike lane.</summary>
    public bool IsBusLane => Kind == StripKind.BusLane;

    public Strip WithWidth(double width) => this with { Width = width };
}

/// <summary>
/// An arm's cross-section at one station (#818): its strips left to right as seen driving in (toward the junction), side
/// bands included, and where the carriageway lies across the arm's axis. Offsets are metres to the right of the axis for a
/// driver arriving. The street's normal section comes from its tile attributes (<see cref="Normal"/>); the junction planner
/// makes the mouth section; a transition runs from one to the other.
/// </summary>
public sealed class Section
{
    public IReadOnlyList<Strip> Strips { get; }

    /// <summary>Offset of the carriageway's left edge (its left kerb) from the arm's axis.</summary>
    public double CarriagewayLeft { get; }

    /// <summary>Kerb heights, left and right (cm, 0 flush).</summary>
    public int KerbLeftCm { get; init; }
    public int KerbRightCm { get; init; }

    public Section(IReadOnlyList<Strip> strips, double carriagewayLeft)
    {
        Strips = strips;
        CarriagewayLeft = carriagewayLeft;
        int first = -1, last = -1;
        for (int k = 0; k < strips.Count; k++)
            if (strips[k].InCarriageway) { if (first < 0) first = k; last = k; }
        for (int k = first + 1; k < last; k++)
            if (!strips[k].InCarriageway) throw new ArgumentException("the carriageway's strips must lie side by side", nameof(strips));
        FirstCarriageway = first;
        LastCarriageway = last;
    }

    /// <summary>Index of the leftmost and rightmost carriageway strip, -1 without any.</summary>
    public int FirstCarriageway { get; }
    public int LastCarriageway { get; }

    public double CarriagewayWidth
    {
        get
        {
            double w = 0;
            for (int k = FirstCarriageway; k >= 0 && k <= LastCarriageway; k++) w += Strips[k].Width;
            return w;
        }
    }

    public double CarriagewayRight => CarriagewayLeft + CarriagewayWidth;

    /// <summary>
    /// A path band beside the carriageway on one side, before any sidewalk (a verge between allowed): its centre's offset and its
    /// width; null without one.
    /// </summary>
    public (double Centre, double Width)? PathBand(bool right)
    {
        double at = right ? CarriagewayRight : CarriagewayLeft;
        var bands = right ? Strips.Skip(LastCarriageway + 1) : Strips.Take(Math.Max(0, FirstCarriageway)).Reverse();
        foreach (var b in bands)
        {
            if (b.Kind == StripKind.Path) return (right ? at + b.Width * 0.5 : at - b.Width * 0.5, b.Width);
            if (b.Kind == StripKind.Sidewalk) return null;
            at += right ? b.Width : -b.Width;
        }
        return null;
    }

    /// <summary>Where strip <paramref name="index"/> lies across the arm: its left and right offsets from the axis.</summary>
    public (double From, double To) Span(int index)
    {
        double at = CarriagewayLeft;
        if (FirstCarriageway < 0) return (at, at);
        if (index >= FirstCarriageway)
            for (int k = FirstCarriageway; k < index; k++) at += Strips[k].Width;
        else
            for (int k = FirstCarriageway - 1; k >= index; k--) at -= Strips[k].Width;
        return (at, at + Strips[index].Width);
    }

    /// <summary>
    /// The centre line: the boundary between the last strip whose traffic leaves and the first whose traffic arrives, as an
    /// offset from the axis; on a one-way carriageway its edge on the side nothing comes from. Null without car lanes. A bus
    /// lane does not count (#1107: a one-way's contraflow bus lane lies at the kerb, not at the centre).
    /// </summary>
    public double? CentreLine
    {
        get
        {
            int lastOut = -1, firstIn = -1;
            for (int k = FirstCarriageway; k >= 0 && k <= LastCarriageway; k++)
            {
                if (Strips[k].IsBusLane) continue;
                if (Strips[k].Way == StripWay.Out) lastOut = k;
                if (Strips[k].Way == StripWay.In && firstIn < 0) firstIn = k;
            }
            if (firstIn >= 0) return Span(firstIn).From;
            if (lastOut >= 0) return Span(lastOut).To;
            return null;
        }
    }

    /// <summary>The strips that are car lanes going <paramref name="way"/>, left to right, with their index.</summary>
    public IEnumerable<(int Index, Strip Strip)> CarLanes(StripWay way)
    {
        for (int k = 0; k < Strips.Count; k++)
            if (Strips[k].IsCarLane && Strips[k].Way == way) yield return (k, Strips[k]);
    }

    /// <summary>The departing side carries riders on: a departing bike lane, or a path on that side (left, seen driving in).</summary>
    public bool CarriesBikesAway =>
        Strips.Any(x => x.Kind == StripKind.BikeLane && x.Way == StripWay.Out)
        || Strips.Take(Math.Max(0, FirstCarriageway)).Any(x => x.Kind == StripKind.Path);

    /// <summary>The car lanes arriving, left to right, as the test region names them: "L|T|R" (#386).</summary>
    public string CarLanesIn() =>
        string.Join("|", CarLanes(StripWay.In).Select(l => MovesName(l.Strip.Moves)));

    public static string MovesName(SignalMoves m) =>
        (m.HasFlag(SignalMoves.Left) ? "L" : "") + (m.HasFlag(SignalMoves.Through) ? "T" : "") + (m.HasFlag(SignalMoves.Right) ? "R" : "");

    /// <summary>Strips left to right with widths, e.g. <c>walk 2.0 | bike> 1.5 | car> 3.0 | car< 3.0 L</c> (> leaves, &lt; arrives).</summary>
    public override string ToString()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        for (int k = 0; k < Strips.Count; k++)
        {
            var s = Strips[k];
            if (k > 0) sb.Append(k == FirstCarriageway || k == LastCarriageway + 1 ? " ‖ " : " | ");
            sb.Append(Name(s.Kind)).Append(s.Way == StripWay.Out ? ">" : s.Way == StripWay.In ? "<" : "")
              .Append(' ').Append(s.Width.ToString("F2", inv));
            if (s.Moves != SignalMoves.None) sb.Append(' ').Append(MovesName(s.Moves));
            if (s.SharedWithBikes) sb.Append(" +bikes");
            if (s.Stop != BikeStop.None) sb.Append(s.Stop == BikeStop.Box ? " [box]" : " [adv]");
        }
        sb.Append(inv, $"  (carriageway {CarriagewayLeft:F2} .. {CarriagewayRight:F2})");
        return sb.ToString();
    }

    public static string Name(StripKind k) => k switch
    {
        StripKind.Sidewalk => "walk",
        StripKind.Buffer => "buffer",
        StripKind.Path => "path",
        StripKind.Verge => "verge",
        StripKind.BikeLane => "bike",
        StripKind.CarLane => "car",
        StripKind.Hatch => "hatch",
        StripKind.Island => "island",
        StripKind.Parking => "park",
        StripKind.Tram => "tram",
        StripKind.BusLane => "bus",
        _ => "?",
    };

    /// <summary>
    /// A street's normal section from its tile attributes, seen driving in toward the junction at its last point
    /// (<paramref name="junctionAtEnd"/>) or its first: the side bands as the street planner laid them (#119, #120), the
    /// painted bike lanes, the bus lanes inside them (#1107: <see cref="RoadSide.BusDm"/> wide, their way from
    /// <see cref="RoadSide.BusTravel"/>), and the car lanes as the paint and traffic share out the rest (<see cref="RoadCrossSection.TwoWayLaneWidth"/>
    /// on the width less <see cref="RoadSide.EdgeLanes"/>, as <c>BusLanePlanner</c> and <c>PaintEmitter</c> do, #700); the
    /// carriageway centred on the axis. Lane ids count from 1 left to right; moves are unknown (none).
    /// </summary>
    public static Section Normal(RoadAttributes at, float width, bool junctionAtEnd)
    {
        if (at.Explicit is { } x) return Explicit(x, junctionAtEnd);
        // driving in along the drawing: its left is the drawing's left; against it, mirrored
        var leftSide = junctionAtEnd ? at.Left : at.Right;
        var rightSide = junctionAtEnd ? at.Right : at.Left;
        int fwd = at.LanesForward, bwd = at.LanesBackward;
        int lanesIn, lanesOut;
        if (at.OneWay != 0)
        {
            int n = Math.Max(1, Math.Max(fwd, bwd));
            bool arriving = (at.OneWay > 0) == junctionAtEnd;
            (lanesIn, lanesOut) = arriving ? (n, 0) : (0, n);
        }
        else
            (lanesIn, lanesOut) = junctionAtEnd ? (Math.Max(1, fwd), Math.Max(1, bwd)) : (Math.Max(1, bwd), Math.Max(1, fwd));
        float bikeLeft = leftSide.HasLane ? leftSide.BikeDm / 10f : 0, bikeRight = rightSide.HasLane ? rightSide.BikeDm / 10f : 0;
        float busLeft = leftSide.HasBusLane ? leftSide.BusDm / 10f : 0, busRight = rightSide.HasBusLane ? rightSide.BusDm / 10f : 0;
        double lane = (width - bikeLeft - bikeRight - busLeft - busRight) / Math.Max(1, lanesIn + lanesOut);
        // a bus lane's buses arrive where they run toward the junction (BusTravel is in the drawing's frame)
        StripWay BusWay(RoadSide side) => (side.BusTravel > 0) == junctionAtEnd ? StripWay.In : StripWay.Out;

        var strips = new List<Strip>();
        int id = 1;
        Bands(strips, leftSide, outward: false, ref id);
        if (bikeLeft > 0) strips.Add(new Strip(StripKind.BikeLane, bikeLeft, StripWay.Out, Id: id++));
        if (busLeft > 0) strips.Add(new Strip(StripKind.BusLane, busLeft, BusWay(leftSide), Id: id++));
        for (int k = 0; k < lanesOut; k++) strips.Add(new Strip(StripKind.CarLane, lane, StripWay.Out, Id: id++));
        for (int k = 0; k < lanesIn; k++) strips.Add(new Strip(StripKind.CarLane, lane, StripWay.In, Id: id++));
        if (busRight > 0) strips.Add(new Strip(StripKind.BusLane, busRight, BusWay(rightSide), Id: id++));
        if (bikeRight > 0) strips.Add(new Strip(StripKind.BikeLane, bikeRight, StripWay.In, Id: id++));
        Bands(strips, rightSide, outward: true, ref id);
        return new Section(strips, -width * 0.5) { KerbLeftCm = leftSide.KerbCm, KerbRightCm = rightSide.KerbCm };
    }

    /// <summary>
    /// An explicit cross section's normal section (#2113): its strips as the design gave them, seen driving in toward the junction at
    /// the street's last point (<paramref name="junctionAtEnd"/>: the drawing's left on the left) or its first (mirrored); a lane or a
    /// bike lane arrives where its travel goes toward the junction; the carriageway's middle on the axis. Ids count from 1 left to right.
    /// </summary>
    public static Section Explicit(ExplicitSection x, bool junctionAtEnd)
    {
        int n = x.Strips.Count;
        var strips = new List<Strip>(n);
        for (int j = 0; j < n; j++)
        {
            var s = x.Strips[junctionAtEnd ? j : n - 1 - j];
            var way = s.Travel == 0 || s.Kind is not (StripKind.CarLane or StripKind.BikeLane or StripKind.BusLane) ? StripWay.None
                : (s.Travel > 0) == junctionAtEnd ? StripWay.In : StripWay.Out;
            strips.Add(new Strip(s.Kind, s.WidthCm / 100.0, way, Id: j + 1));
        }
        var (left, right) = (x.Side(right: !junctionAtEnd), x.Side(right: junctionAtEnd));
        return new Section(strips, -x.CarriagewayWidth * 0.5) { KerbLeftCm = left.KerbCm, KerbRightCm = right.KerbCm };
    }

    /// <summary>A side's bands (#119, #120), outward from the kerb: verge, path, buffer, sidewalk; added left to right.</summary>
    private static void Bands(List<Strip> strips, RoadSide side, bool outward, ref int id)
    {
        var bands = new List<Strip>();
        if (side.HasTrack && side.KerbCm > 0)
        {
            if (side.VergeDm > 0) bands.Add(new Strip(StripKind.Verge, side.VergeDm / 10.0));
            bands.Add(new Strip(StripKind.Path, side.BikeDm / 10.0));
            if (side.BufferDm > 0) bands.Add(new Strip(StripKind.Buffer, side.BufferDm / 10.0));
        }
        if (side.SidewalkDm > 0) bands.Add(new Strip(StripKind.Sidewalk, side.SidewalkDm / 10.0));
        if (!outward) bands.Reverse();
        foreach (var b in bands) strips.Add(b with { Id = id++ });
    }
}
