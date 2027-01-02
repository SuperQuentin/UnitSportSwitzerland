using System.Security.Cryptography;

namespace UnitSport.Interiors;

/// <summary>
/// The server's puzzles for staff doors opened without their key or card (#3567): a fresh random dial combination or pad
/// sequence per attempt, for one player at one door. One waits per player, a new one replacing it, and any answer uses it
/// up. An answer is right only to that puzzle, for that door, in time, and not sooner than a person could have played it.
/// The player's screen needs the numbers, so a program that reads them and waits like a person still gets through.
/// Plain C#, unit-tested; the caller gives the time.
/// </summary>
public sealed class StaffPuzzles
{
    /// <summary>A puzzle left open longer is set anew, s.</summary>
    public const double LastsSeconds = 600;

    /// <summary>After a refused answer no new puzzle is set for this long, s.</summary>
    public const double WrongSeconds = 1;

    private readonly record struct Puzzle(string Building, int Door, DoorOpener With, int[] Numbers, double Earliest, double Latest);

    private readonly Dictionary<long, Puzzle> _waiting = new();
    private readonly Dictionary<long, double> _blockedUntil = new();

    /// <summary>
    /// A new puzzle for a lock, or null so soon after a refused answer. <paramref name="atLeast"/>: the seconds its screen
    /// cannot be played in less than.
    /// </summary>
    public int[]? Start(long peer, string building, int door, DoorLock kind, double atLeast, double now)
    {
        if (kind == DoorLock.None || _blockedUntil.TryGetValue(peer, out double until) && now < until) return null;
        bool card = kind == DoorLock.Card;
        var numbers = new int[card ? StaffDoorLock.Pads : InnerDoorLock.Tumblers];
        for (int i = 0; i < numbers.Length; i++) numbers[i] = RandomNumberGenerator.GetInt32(card ? 4 : 100);
        _waiting[peer] = new Puzzle(building, door, card ? DoorOpener.Pads : DoorOpener.Dial, numbers, now + atLeast, now + LastsSeconds);
        return (int[])numbers.Clone();
    }

    /// <summary>Whether the player's answer is right. It uses the puzzle up either way.</summary>
    public bool Answer(long peer, string building, int door, DoorOpener with, int[] tried, double now)
    {
        bool right = _waiting.Remove(peer, out var p) && p.Building == building && p.Door == door && p.With == with
            && now >= p.Earliest && now <= p.Latest && tried.AsSpan().SequenceEqual(p.Numbers);
        if (!right) _blockedUntil[peer] = now + WrongSeconds;
        return right;
    }

    /// <summary>The player left.</summary>
    public void Forget(long peer)
    {
        _waiting.Remove(peer);
        _blockedUntil.Remove(peer);
    }
}
