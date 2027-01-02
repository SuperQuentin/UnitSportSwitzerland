namespace UnitSport.Interiors;

/// <summary>The lock on a staff door (#3301): none, a key lock (small shops) or a card reader (banks, larger shops).</summary>
public enum DoorLock { None, Key, Card }

/// <summary>How someone tries a staff door: with the item, or by force of skill.</summary>
public enum DoorOpener { Hand, Key, Card, Dial, Pads }

/// <summary>
/// The rules of a shop's or a bank's staff door (#3301). One key or card opens the staff doors of one business (a building
/// and its unit): the item carries a pass the server signed (<see cref="StaffPass"/>). Without it, a key lock is picked with
/// the dial and a card reader hacked with the pads, a puzzle the server sets for each attempt (<see cref="StaffPuzzles"/>).
/// The server decides with both, and with the lock's kind, the building, the reach and the side. Positions are the
/// client's own, as everywhere in the game: one that lies about standing on the staff side is believed. Plain C#, unit-tested.
/// </summary>
public static class StaffDoorLock
{
    /// <summary>How long the sequence of a hacked card reader is.</summary>
    public const int Pads = 5;

    /// <summary>
    /// Whether a try opens the door. From the staff side it always does, with anything or nothing, so nobody can be
    /// locked in; from the other side only what is <paramref name="proven"/> (a right pass, a right answer), and a key
    /// never opens a card reader, nor a card a key lock.
    /// </summary>
    public static bool Opens(DoorLock kind, DoorOpener with, bool staffSide, float distance, float reach, bool proven)
    {
        if (!(distance <= reach)) return false;
        if (kind == DoorLock.None || staffSide) return true;
        return proven && with switch
        {
            DoorOpener.Key or DoorOpener.Dial => kind == DoorLock.Key,
            DoorOpener.Card or DoorOpener.Pads => kind == DoorLock.Card,
            _ => false,
        };
    }
}
