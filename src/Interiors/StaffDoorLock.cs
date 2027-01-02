namespace UnitSport.Interiors;

/// <summary>The lock on a staff door (#3301): none, a key lock (small shops) or a card reader (banks, larger shops).</summary>
public enum DoorLock { None, Key, Card }

/// <summary>How someone tries a staff door: with the item, or by force of skill.</summary>
public enum DoorOpener { Hand, Key, Card, Dial, Pads }

/// <summary>
/// The rules of a shop's or a bank's staff door (#3301), shared by the server and the client. One key or card opens the
/// staff doors of one business (a building and its unit): the item carries <see cref="Code"/> in its stack data. Without
/// it, a key lock is picked with the dial (<see cref="InnerDoorLock"/>) and a card reader hacked with the pad puzzle.
/// Inventories are client-side, so the server cannot prove possession; it checks the code, the lock's kind, the building,
/// the reach and the side. As with <see cref="InnerDoorLock"/>, a modded client could derive all of it. Plain C#, unit-tested.
/// </summary>
public static class StaffDoorLock
{
    /// <summary>How long the sequence of a hacked card reader is.</summary>
    public const int Pads = 5;

    public static string Code(string building, int unit) =>
        ((uint)(Core.Fnv.Unit($"{building}|staffcode|{unit}") * uint.MaxValue)).ToString("x8");

    public static int[] Sequence(string building, int door)
    {
        var seq = new int[Pads];
        for (int i = 0; i < Pads; i++)
            seq[i] = (int)(Core.Fnv.Unit($"{building}|staffpads|{door}|{i}") * 4) % 4;
        return seq;
    }

    /// <summary>
    /// Whether a try opens the door. From the staff side it always does, with anything or nothing, so nobody can be
    /// locked in; from the other side a key never opens a card reader, nor a card a key lock.
    /// </summary>
    public static bool Opens(DoorLock kind, DoorOpener with, bool staffSide, float distance, float reach,
        string building, int unit, int door, string? code = null, int[]? tried = null)
    {
        if (!(distance <= reach)) return false;
        if (kind == DoorLock.None || staffSide) return true;
        return with switch
        {
            DoorOpener.Key => kind == DoorLock.Key && code == Code(building, unit),
            DoorOpener.Card => kind == DoorLock.Card && code == Code(building, unit),
            DoorOpener.Dial => kind == DoorLock.Key && tried != null && InnerDoorLock.Opens(building, door, tried),
            DoorOpener.Pads => kind == DoorLock.Card && tried != null && tried.AsSpan().SequenceEqual(Sequence(building, door)),
            _ => false,
        };
    }
}
