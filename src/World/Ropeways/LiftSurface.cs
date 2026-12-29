namespace UnitSport.World.Ropeways;

/// <summary>
/// What a lift's part is made of (#3383): every vertex of a station, a pylon, a gate or a carpet carries its number in CUSTOM0.x
/// and UVs in metres on its face, for the Realistic styles' shader. Never in the colour's alpha, which the prop shaders take for
/// a lamp. <b>Append-only</b>: the numbers are the shader's too.
/// <para>UVs: on timber, cladding, a belt, grating and worn steel U runs along the length, the ribs or the travel. Each panel or
/// part starts at its own origin, so that joints and dirt can be put at its real edge.</para>
/// </summary>
public enum LiftSurface : byte
{
    /// <summary>Not drawn: there for bodies alone.</summary>
    None = 0,
    /// <summary>Galvanised steel, dull and spotted: pylons, railings, gates' posts.</summary>
    Galvanised = 1,
    /// <summary>Painted steel: columns, beams, a control cabin's walls.</summary>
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
    /// <summary>Smooth plastic or fibreglass, glossy: a drive's cover, a chair's hood, a cabin's shell.</summary>
    Moulded = 10,
    /// <summary>Ribbed or trapezoidal sheet metal on walls and roofs.</summary>
    Cladding = 11,
    /// <summary>Steel polished by use: running rails, sheaves' rims, grips, the bull wheel's groove.</summary>
    WornSteel = 12,
    /// <summary>Foam mats round columns and pylons.</summary>
    Padding = 13,
    /// <summary>Signs, maps, screens: no wear, no grain.</summary>
    Printed = 14,
}
