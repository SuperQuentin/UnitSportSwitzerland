namespace UnitSport.World.Ropeways;

/// <summary>
/// What a lift's part is made of (#3383): every vertex of a station, a pylon, a gate or a carpet carries its number in CUSTOM0.x
/// and UVs in metres on its face, for the Realistic styles' shader. Never in the colour's alpha, which the prop shaders take for
/// a lamp. <b>Append-only</b>: the numbers are the shader's too.
/// </summary>
public enum LiftSurface : byte
{
    /// <summary>Not drawn: there for bodies alone.</summary>
    None = 0,
    /// <summary>Galvanised steel: pylons, railings, gates' posts.</summary>
    Galvanised = 1,
    /// <summary>Painted steel or plastic: covers, cladding, columns.</summary>
    Painted = 2,
    Concrete = 3,
    Timber = 4,
    Glass = 5,
    Rubber = 6,
    /// <summary>A loading carpet's belt.</summary>
    Belt = 7,
    Lamp = 8,
    /// <summary>Snow grating: one sees through it.</summary>
    Grating = 9,
}
