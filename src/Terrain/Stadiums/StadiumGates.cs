using Godot;

namespace UnitSport.Terrain.Stadiums;

/// <summary>A slab on the facade round an opening: <paramref name="X0"/>-<paramref name="X1"/> along it from the
/// opening's first end, <paramref name="Y0"/>-<paramref name="Y1"/> over the pitch, <paramref name="Out"/> proud of it.</summary>
public readonly record struct PortalPart(float X0, float X1, float Y0, float Y1, float Out, PortalKind Kind);

public enum PortalKind : byte { Jamb, Header, Strip }

/// <summary>A line of lettering on a portal: <paramref name="At"/> its middle (x right seen from outside, z out).</summary>
public readonly record struct GateSign(Transform3D At, string Text, float MaxWidth, float Band, Color Ink);

/// <summary>
/// The ways into a stadium made to be seen (#3144): what a gate and a side door are called, their colours, the parts of
/// their portals. Pure rules (the unit tests compile this file); the builder
/// sweeps the parts and draws the lettering.
/// </summary>
public static class StadiumGates
{
    /// <summary>A gate's jambs and header: width, height, how far proud. Under 0.3 m proud, so visual only.</summary>
    public const float Jamb = 0.45f, JambOut = 0.18f, HeaderHeight = 1.1f, HeaderOut = 0.22f, StripHeight = 0.12f, StripOut = 0.25f;
    /// <summary>A side door's thin frame and small header.</summary>
    public const float DoorJamb = 0.12f, DoorJambOut = 0.1f, DoorHeaderHeight = 0.5f, DoorHeaderOut = 0.13f;
    /// <summary>The jambs stand this far off the opening: clear of a landing's parapet on the same line.</summary>
    public const float Gap = 0.02f;
    /// <summary>Lettering lies this far over its header.</summary>
    public const float TextLift = 0.02f;

    /// <summary>Whether a side's straight holds its gate and a seat block beside it: else the gate is dropped.</summary>
    public static bool HasGate(StadiumSpec s, StadiumSide side) =>
        2 * ((side is StadiumSide.North or StadiumSide.South ? s.FrontHalfU : s.FrontHalfV) - s.FrontCorner) > s.GateWidth + s.BlockLength;

    /// <summary>
    /// A gate's letter: A, B, C... clockwise from north over the sides the row names. A gate the ground closes keeps its
    /// letter unused, so a letter never depends on the ground.
    /// </summary>
    public static string Letter(StadiumSpec s, StadiumSide side) =>
        ((char)('A' + s.Gates.Distinct().Count(g => g < side))).ToString();

    /// <summary>A venue's name as its gates show it: without what the row adds in parentheses, in capitals.</summary>
    public static string Name(string name)
    {
        int at = name.IndexOf('(');
        return (at > 0 ? name[..at] : name).Trim().ToUpperInvariant();
    }

    private static readonly Color Red = new(0.8f, 0.1f, 0.12f), White = new(0.96f, 0.96f, 0.94f), Dark = new(0.08f, 0.08f, 0.09f);
    private static readonly Color Cream = new(0.93f, 0.9f, 0.82f), Stone = new(0.56f, 0.5f, 0.42f);

    private static float Luminance(Color c)
    {
        var l = c.SrgbToLinear();
        return 0.2126f * l.R + 0.7152f * l.G + 0.0722f * l.B;
    }

    /// <summary>The contrast ratio of two sRGB colours' lightness, 1 to 21.</summary>
    public static float Ratio(Color a, Color b)
    {
        float x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05f) / (Math.Min(x, y) + 0.05f);
    }

    /// <summary>Whether two colours are told apart at a distance: by lightness, or far enough apart in hue.</summary>
    public static bool Contrasts(Color a, Color b) =>
        Ratio(a, b) >= 1.8f || new Vector3(a.R - b.R, a.G - b.G, a.B - b.B).Length() >= 0.45f;

    /// <summary>
    /// A portal's colour: the seats' where it stands out from the facade and is not near black (as the opening it
    /// frames is), else red, else white.
    /// </summary>
    public static Color PortalColour(Color seat, Color facade) =>
        Math.Max(seat.R, Math.Max(seat.G, seat.B)) >= 0.3f && Contrasts(seat, facade) ? seat
        : Contrasts(Red, facade) ? Red : White;

    /// <summary>White lettering where it reads on <paramref name="on"/> (a header is often in shade, dark text is lost there), else dark.</summary>
    public static Color Ink(Color on) => Ratio(White, on) >= 3f ? White : Dark;

    /// <summary>The stairs' and ramps' masonry: a light cream, a darker stone before a facade as light as that.</summary>
    public static Color Masonry(Color facade) => Ratio(Cream, facade) >= 1.3f ? Cream : Stone;

    /// <summary>
    /// The parts round an opening <paramref name="width"/> wide, from <paramref name="sill"/> up to <paramref name="clear"/>:
    /// none of them inside it. <paramref name="top"/> caps the header (the roof's edge).
    /// </summary>
    public static PortalPart[] Parts(float width, float sill, float clear, float top, bool gate)
    {
        float jamb = gate ? Jamb : DoorJamb, jambOut = gate ? JambOut : DoorJambOut, x0 = -Gap - jamb, x1 = width + Gap + jamb;
        float head = Math.Min(clear + (gate ? HeaderHeight : DoorHeaderHeight), top);
        // (the foot a little into the ground, which slopes along a wide opening)
        var parts = new List<PortalPart>
        {
            new(x0, -Gap, sill - 0.3f, clear, jambOut, PortalKind.Jamb),
            new(width + Gap, x1, sill - 0.3f, clear, jambOut, PortalKind.Jamb),
            new(x0, x1, clear, head, gate ? HeaderOut : DoorHeaderOut, PortalKind.Header),
        };
        if (gate) parts.Add(new(x0 + 0.1f, x1 - 0.1f, clear + 0.02f, clear + 0.02f + StripHeight, StripOut, PortalKind.Strip));
        return [.. parts];
    }
}
