namespace UnitSport.Terrain.Format;

using System.Globalization;
using System.Text;

/// <summary>
/// An explicit cross section (#2113, phase 6 of #2066): a road's strips as a design gave them, left to right looking along its
/// drawing, each with its width, and for a lane or a bike lane which way its traffic goes. Where a road carries one, the network
/// stage builds those widths instead of the class rules: the carriageway is the strips between the kerbs (its middle on the drawn
/// line), each side's bands are the strips outside them. It rides on <see cref="RoadAttributes.Explicit"/> while the stage plans (in
/// memory only: <c>ATTR</c> never holds it) and is written as the segment's constant <c>TRNS</c> section, which the game, the
/// export and the lane graph read. Widths in centimetres, as <c>TRNS</c> keeps them. Immutable; equal by its text.
/// </summary>
public sealed class ExplicitSection : IEquatable<ExplicitSection>
{
    /// <summary>One strip: its kind, width (cm), travel (+1 along the drawing, -1 against it, 0 none) and an arriving lane's moves.</summary>
    public readonly record struct Strip(StripKind Kind, int WidthCm, sbyte Travel = 0, SignalMoves Moves = SignalMoves.None)
    {
        public float Width => WidthCm / 100f;
        public bool InCarriageway => StripKinds.InCarriageway(Kind);
    }

    public IReadOnlyList<Strip> Strips { get; }

    /// <summary>The canonical text (the overlay's <c>profile</c> column): <c>kind:cm[:travel[:moves]]</c> per strip, <c>|</c> between.</summary>
    public string Text { get; }

    /// <summary>The first and last strip between the kerbs, -1 without any.</summary>
    public int FirstCarriageway { get; }
    public int LastCarriageway { get; }

    /// <summary>The carriageway's width, kerb to kerb (m).</summary>
    public float CarriagewayWidth { get; }

    /// <summary>Car lanes going along the drawing and against it.</summary>
    public int LanesForward { get; }
    public int LanesBackward { get; }

    public ExplicitSection(IReadOnlyList<Strip> strips)
    {
        if (strips.Count == 0) throw new ArgumentException("an explicit section has strips", nameof(strips));
        Strips = strips.ToArray();
        int first = -1, last = -1, cm = 0;
        for (int k = 0; k < Strips.Count; k++)
        {
            var s = Strips[k];
            if (!s.InCarriageway) continue;
            if (first < 0) first = k;
            last = k;
        }
        for (int k = first; k >= 0 && k <= last; k++)
        {
            if (!Strips[k].InCarriageway) throw new ArgumentException("the carriageway's strips lie side by side", nameof(strips));
            cm += Strips[k].WidthCm;
        }
        (FirstCarriageway, LastCarriageway, CarriagewayWidth) = (first, last, cm / 100f);
        LanesForward = Strips.Count(s => s.Kind == StripKind.CarLane && s.Travel > 0);
        LanesBackward = Strips.Count(s => s.Kind == StripKind.CarLane && s.Travel < 0);
        Text = string.Join('|', Strips.Select(Format));
    }

    /// <summary>+1 every car lane goes along the drawing, -1 every one against it, 0 both ways (or none).</summary>
    public sbyte OneWay => LanesForward > 0 && LanesBackward == 0 ? (sbyte)1 : LanesBackward > 0 && LanesForward == 0 ? (sbyte)-1 : (sbyte)0;

    /// <summary>The carriageway's left edge from the drawn line (m, negative: its middle is on the line).</summary>
    public float CarriagewayLeft => -CarriagewayWidth * 0.5f;

    /// <summary>A side's strips outward from its kerb (the right one's left to right, the left one's right to left).</summary>
    public IEnumerable<Strip> Bands(bool right)
    {
        if (FirstCarriageway < 0) yield break;
        if (right) for (int k = LastCarriageway + 1; k < Strips.Count; k++) yield return Strips[k];
        else for (int k = FirstCarriageway - 1; k >= 0; k--) yield return Strips[k];
    }

    /// <summary>The painted bike lane on a side: the one nearest that kerb with no car lane between (parking may be), 0 cm without.</summary>
    public int EdgeBikeLaneCm(bool right)
    {
        if (FirstCarriageway < 0) return 0;
        int step = right ? -1 : 1;
        for (int k = right ? LastCarriageway : FirstCarriageway; k >= FirstCarriageway && k <= LastCarriageway; k += step)
        {
            if (Strips[k].Kind == StripKind.BikeLane) return Strips[k].WidthCm;
            if (Strips[k].Kind != StripKind.Parking) return 0;
        }
        return 0;
    }

    /// <summary>
    /// The bus lane on a side (#2181): the one nearest that kerb with only bike lanes and parking between, and its travel; 0 cm without.
    /// </summary>
    public (int Cm, sbyte Travel) EdgeBusLane(bool right)
    {
        if (FirstCarriageway < 0) return (0, 0);
        int step = right ? -1 : 1;
        for (int k = right ? LastCarriageway : FirstCarriageway; k >= FirstCarriageway && k <= LastCarriageway; k += step)
        {
            if (Strips[k].Kind == StripKind.BusLane) return (Strips[k].WidthCm, Strips[k].Travel);
            if (Strips[k].Kind is not (StripKind.Parking or StripKind.BikeLane)) return (0, 0);
        }
        return (0, 0);
    }

    /// <summary>
    /// A side as <see cref="RoadSide"/> holds it, for what reads the record rather than the section (corners, blend, cover, signs):
    /// the sidewalk, verge, path and buffer widths summed by kind, a painted bike lane at the edge, its bus lane (#2181), a 12 cm kerb beside any band.
    /// <paramref name="kerbCm"/> the kerb a side with bands gets.
    /// </summary>
    public RoadSide Side(bool right, byte kerbCm = 12)
    {
        int walk = 0, verge = 0, path = 0, buffer = 0;
        foreach (var b in Bands(right))
            switch (b.Kind)
            {
                case StripKind.Sidewalk: walk += b.WidthCm; break;
                case StripKind.Verge: verge += b.WidthCm; break;
                case StripKind.Path: path += b.WidthCm; break;
                case StripKind.Buffer: buffer += b.WidthCm; break;
            }
        static byte Dm(int cm) => (byte)Math.Clamp((int)Math.Round(cm / 10.0, MidpointRounding.AwayFromZero), 0, 255);
        bool bands = walk + verge + path + buffer > 0;
        int lane = path > 0 ? 0 : EdgeBikeLaneCm(right);
        var bike = path > 0 ? BikeKind.Track : lane > 0 ? BikeKind.Lane : BikeKind.None;
        var (bus, busTravel) = EdgeBusLane(right);
        return new RoadSide(SidewalkDm: Dm(walk), Bike: bike, BikeDm: Dm(path > 0 ? path : lane), KerbCm: bands ? kerbCm : (byte)0,
            VergeDm: Dm(verge), BufferDm: path > 0 ? Dm(buffer) : (byte)0, BusDm: bus > 0 ? Dm(bus) : (byte)0, BusTravel: bus > 0 ? busTravel : (sbyte)0);
    }

    // ---- text

    /// <summary>The short name of a kind in the text.</summary>
    public static string Code(StripKind k) => k switch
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
        StripKind.TurnLane => "turn",
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    private static readonly Dictionary<string, StripKind> Kinds =
        Enum.GetValues<StripKind>().ToDictionary(Code, k => k, StringComparer.Ordinal);

    private static string Format(Strip s)
    {
        var sb = new StringBuilder(Code(s.Kind)).Append(':').Append(s.WidthCm.ToString(CultureInfo.InvariantCulture));
        if (s.Travel != 0 || s.Moves != SignalMoves.None) sb.Append(':').Append(s.Travel > 0 ? "+" : s.Travel < 0 ? "-" : "");
        if (s.Moves != SignalMoves.None)
            sb.Append(':').Append(s.Moves.HasFlag(SignalMoves.Left) ? "L" : "").Append(s.Moves.HasFlag(SignalMoves.Through) ? "T" : "")
              .Append(s.Moves.HasFlag(SignalMoves.Right) ? "R" : "");
        return sb.ToString();
    }

    /// <summary>A section from its <see cref="Text"/>; null for an empty text. Throws <see cref="FormatException"/> on a bad one.</summary>
    public static ExplicitSection? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var strips = new List<Strip>();
        foreach (var part in text.Split('|'))
        {
            var f = part.Split(':');
            if (f.Length < 2 || !Kinds.TryGetValue(f[0], out var kind) || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cm) || cm <= 0)
                throw new FormatException($"strip \"{part}\": kind:cm[:travel[:moves]]");
            sbyte travel = f.Length > 2 ? f[2] switch { "+" => (sbyte)1, "-" => (sbyte)-1, "" => (sbyte)0, _ => throw new FormatException($"strip \"{part}\": travel + or -") } : (sbyte)0;
            var moves = SignalMoves.None;
            if (f.Length > 3)
                foreach (char c in f[3])
                    moves |= c switch { 'L' => SignalMoves.Left, 'T' => SignalMoves.Through, 'R' => SignalMoves.Right, _ => throw new FormatException($"strip \"{part}\": moves of L, T, R") };
            strips.Add(new Strip(kind, cm, travel, moves));
        }
        return new ExplicitSection(strips);
    }

    public bool Equals(ExplicitSection? other) => other is not null && string.Equals(Text, other.Text, StringComparison.Ordinal);
    public override bool Equals(object? obj) => Equals(obj as ExplicitSection);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Text);
    public override string ToString() => Text;
}
