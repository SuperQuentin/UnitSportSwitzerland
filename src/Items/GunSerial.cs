using System.Security.Cryptography;
using System.Text;

namespace UnitSport.Items;

// Plain C#, no Godot: linked into the unit tests (docs/notes/combat/gun-serials.md).

/// <summary>
/// A firearm's serial number (#2498): 60 random bits from the operating system's cryptographic generator, written as twelve characters of an
/// alphabet with nothing to mix up (no 0, 1, I or O) in three groups of four, <c>K7QM-3XPD-R94T</c>. It lives in <c>ItemStack.Data</c> and is given once,
/// when a gun first enters a pack, so no server has to hand any out. A gun's number is the only thing that tells two guns of one kind apart; whatever is
/// kept per gun (the sights' zero) is keyed by it. Not a protection against a modified client, which can copy any number.
/// </summary>
public static class GunSerial
{
    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";   // 32 characters: 5 bits each
    public const int Chars = 12, Group = 4;
    public const int Length = Chars + Chars / Group - 1;

    private static readonly bool[] Valid = BuildValid();

    private static bool[] BuildValid()
    {
        var table = new bool[128];
        foreach (char c in Alphabet) table[c] = true;
        return table;
    }

    /// <summary>A new number: 60 random bits.</summary>
    public static string Mint()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return Write(BitConverter.ToUInt64(bytes));
    }

    /// <summary>The same number every time for one name: the range's lent gun on a lane (<c>row:lane</c>), the same for everyone.</summary>
    public static string Fixed(string name) => Write(BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes("serial:" + name)), 0));

    private static string Write(ulong bits)
    {
        Span<char> text = stackalloc char[Length];
        int at = 0;
        for (int i = 0; i < Chars; i++)
        {
            if (i > 0 && i % Group == 0) text[at++] = '-';
            text[at++] = Alphabet[(int)(bits & 31)];
            bits >>= 5;
        }
        return new string(text);
    }

    /// <summary>Whether <paramref name="data"/> is a serial as written here: the length, the dashes and only the alphabet. What arrives from the network or a file is checked with this.</summary>
    public static bool IsValid(string? data)
    {
        if (data is not { Length: Length }) return false;
        for (int i = 0; i < Length; i++)
        {
            char c = data[i];
            if (i % (Group + 1) == Group) { if (c != '-') return false; }
            else if (c >= Valid.Length || !Valid[c]) return false;
        }
        return true;
    }
}
