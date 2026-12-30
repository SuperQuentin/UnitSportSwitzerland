using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// What a surface of a lit hall is made of (#3467), as <c>shaders/real_terminal.gdshader</c> numbers them. A builder writes it into the
/// vertex colour's alpha; PS1's and Cartoon's interior shaders treat every alpha of 0.5 and more alike, so only the realistic styles
/// see it. Not for a mesh drawn with the figures' or the vehicles' material: those read the alpha as something else (<see cref="HallSurfaces.Bare"/>).
/// </summary>
public enum HallSurface : byte
{
    /// <summary>Not said: the shader goes by which way the face looks and its colour.</summary>
    None = 0,
    Stone = 1, Carpet = 2, Paint = 3, Ceiling = 4, Metal = 5, Frame = 6, Rubber = 7, Plastic = 8, Fabric = 9, Wood = 10, Tile = 11, Concrete = 12, Screen = 13,
    /// <summary>The building's own floor before security and behind it: the shader has its look from <see cref="HallFloor"/>, not from the vertex colour.</summary>
    FloorLand = 14, FloorAir = 15,
    /// <summary>The joints in those two.</summary>
    JointLand = 16, JointAir = 17,
    Vinyl = 18,
    /// <summary>A hall's wall: painted panels with joints between them and a skirting at the floor.</summary>
    Wall = 19,
    /// <summary>The outside of a room standing in a hall, a shop's or a toilet's: lacquered panels, in the realistic styles far less bright than its colour.</summary>
    Cladding = 20,
    /// <summary>The seats of the lounges: leather in the airport's own colour (<see cref="HallFloor.Seat"/>).</summary>
    Seat = 21,
}

public static class HallSurfaces
{
    /// <summary>The alpha that says a surface: a whole byte, four apart, so that half a step either way still reads right.</summary>
    public static float Alpha(HallSurface s) => s == HallSurface.None ? 1 : (130 + 4 * (int)s) / 255f;

    public static Color As(this Color c, HallSurface s) => c with { A = Alpha(s) };

    /// <summary>A shade of a colour that stays the surface it is; <c>Color * float</c> changes the alpha with it.</summary>
    public static Color Dim(this Color c, float by) => (c * by) with { A = c.A };

    /// <summary>The surface an alpha says, None where it says none.</summary>
    public static HallSurface Of(Color c)
    {
        float code = (c.A * 255 - 130) / 4;
        int n = (int)MathF.Round(code);
        return n is >= 1 and <= (int)HallSurface.Seat && MathF.Abs(code - n) < 0.13f ? (HallSurface)n : HallSurface.None;
    }

    /// <summary>The colour without its surface, for a mesh whose material reads the alpha as something else; what lights itself or is glass stays.</summary>
    public static Color Bare(Color c) => c.A >= 0.5f ? c with { A = 1 } : c;

    public static Color[] Bare(IEnumerable<Color> c) => [.. c.Select(Bare)];
}

/// <summary>
/// The floor of an airport's halls in the realistic styles, before security and behind it: a linear colour and, in its alpha, how it is made
/// (0 terrazzo with large chips, 1 granite, 2 carpet, 3 terrazzo with fine ones), and the colour of its lounges' seats. From photos of the place; an airport without one
/// has a light granite and black seats.
/// </summary>
public sealed record HallFloor(Color Land, Color Air, Color Seat)
{
    public const float Terrazzo = 0, Granite = 1, Pile = 2, FineTerrazzo = 3;

    public static readonly HallFloor Plain = new(new(0.36f, 0.35f, 0.33f, Granite), new(0.33f, 0.32f, 0.30f, Granite), new(0.030f, 0.031f, 0.034f));

    public static HallFloor Of(string? icao) => icao switch
    {
        // beige with large brown and white chips at check-in; a paler, greyer one of fine chips at the gates
        "LSGG" => new(new(0.406f, 0.361f, 0.301f, Terrazzo), new(0.345f, 0.318f, 0.268f, FineTerrazzo), new(0.008f, 0.105f, 0.36f)),
        // light grey slabs at check-in, near black ones under the lounges' steel roof
        "LSZH" => new(new(0.36f, 0.355f, 0.345f, Granite), new(0.135f, 0.137f, 0.143f, Granite), new(0.028f, 0.027f, 0.027f)),
        // a small terminal: carpet in stripes of olive and brown at the gates
        "CYXU" => new(new(0.38f, 0.35f, 0.31f, Granite), new(0.170f, 0.152f, 0.118f, Pile), new(0.22f, 0.23f, 0.24f)),
        _ => Plain,
    };
}
