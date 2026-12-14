using Godot;

namespace UnitSport.Player;

/// <summary>
/// A parked train's numbers (#2135), pure so tier 0 checks them: what its <c>VehicleState.Flags</c> hold (the consist, which
/// end leads, the reverser, the doors), the code the driven train replicates in <c>FootPlayer.TrailerCode</c>, and which cab
/// someone getting in is at. Its place is in the state's <c>Track</c> (the legs' ids) and <c>TrackArc</c> (the head's
/// <see cref="World.Rail.TrackPath.Along"/>).
/// </summary>
public static class TrainParking
{
    /// <summary>In <see cref="Code"/>: the train runs from its last slot's end (<see cref="RollingStock.Reversed"/>).</summary>
    public const int ReversedCode = 256;

    /// <summary>A cab's door is this far from its end of the train (m): where someone gets in, and the reach is measured from.</summary>
    public const float CabDoor = 3f;

    /// <summary>How far (flat) from a cab's door, on the track's centre line, a body may stand and climb in (m): half a car's width and an arm.</summary>
    public const float CabReach = 3f;

    /// <summary>
    /// The flags: the consist in bits 0-7, the reversed end in bit 8, the reverser + 1 in bits 9-10, the doors (wanted open)
    /// in bit 11.
    /// </summary>
    public static int Pack(int consist, bool reversed, int reverser, bool doors) =>
        (consist & 255) | (reversed ? 1 << 8 : 0) | ((Mathf.Clamp(reverser, -1, 1) + 1) << 9) | (doors ? 1 << 11 : 0);

    /// <summary><see cref="Pack"/> read back; a reverser out of range reads as forward. The consist is the caller's to clamp.</summary>
    public static (int Consist, bool Reversed, int Reverser, bool Doors) Unpack(int flags)
    {
        int reverser = ((flags >> 9) & 3) - 1;
        return (flags & 255, (flags & (1 << 8)) != 0, reverser > 1 ? 1 : reverser, (flags & (1 << 11)) != 0);
    }

    /// <summary>The driven train's replicated code: the consist + 1 (0 is none), <see cref="ReversedCode"/> added when it runs reversed.</summary>
    public static int Code(int consist, bool reversed) => consist + 1 + (reversed ? ReversedCode : 0);

    /// <summary><see cref="Code"/> read back.</summary>
    public static (int Consist, bool Reversed) FromCode(int code) => (Mathf.Max(0, (code & (ReversedCode - 1)) - 1), (code & ReversedCode) != 0);

    /// <summary>
    /// Whether someone standing at <paramref name="feet"/> gets in at the far cab rather than the leading one: nearer its door
    /// (flat), where there is one. Null <paramref name="far"/>: no cab at that end, so the leading one.
    /// </summary>
    public static bool AtFarCab(Vector3 feet, Vector3 lead, Vector3? far) =>
        far is { } f && Flat(feet, f) < Flat(feet, lead);

    /// <summary>Whether <paramref name="feet"/> is within <see cref="CabReach"/> of a cab's door (flat), and near its height.</summary>
    public static bool Reaches(Vector3 feet, Vector3 door) => Flat(feet, door) <= CabReach && Mathf.Abs(door.Y - feet.Y) < 2.5f;

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
}
