using Godot;

namespace UnitSport.Terrain;

/// <summary>
/// The six faces of a box for the furniture builders (<see cref="StopFurniture"/>, <see cref="StreetLights"/>): the way out N and
/// the face's own U and V, <b>U x V = N</b>, so the corners (-,-), (+,-), (+,+), (-,+) run counter-clockwise seen from outside
/// and are emitted reversed (Godot's front faces are clockwise). <c>BoxFacesTests</c> holds the rule (#3180).
/// </summary>
public static class BoxFaces
{
    public static readonly (Vector3 N, Vector3 U, Vector3 V)[] All =
    [
        (Vector3.Right, Vector3.Forward, Vector3.Up), (Vector3.Left, Vector3.Back, Vector3.Up),
        (Vector3.Up, Vector3.Right, Vector3.Forward), (Vector3.Down, Vector3.Right, Vector3.Back),
        (Vector3.Back, Vector3.Right, Vector3.Up), (Vector3.Forward, Vector3.Left, Vector3.Up),
    ];
}
