using System.Security.Cryptography;
using System.Text;
using UnitSport.Core;

namespace UnitSport.Interiors;

/// <summary>
/// What a staff key or card carries in its stack data (#3567): the lock's kind, the building and the unit in clear, which a
/// client finds the door's item by (<see cref="Head"/>), then an HMAC-SHA256 of them under a secret only the server has.
/// The server makes it when it grants the item and checks it at the door; offline this client is its own server. Whoever
/// has held an item can keep a copy of its text: it proves the item was once handed out, not that it is still carried.
/// Plain C#, unit-tested.
/// </summary>
public sealed class StaffPass
{
    public const int SecretBytes = 32;

    /// <summary>The longest text looked at, of what a client sends (<c>/transfer</c> cuts a stack's data at 256).</summary>
    public const int MaxLength = 200;

    private readonly byte[] _secret;

    public StaffPass(byte[] secret)
    {
        if (secret.Length != SecretBytes) throw new ArgumentException($"a secret is {SecretBytes} bytes, not {secret.Length}");
        _secret = secret;
    }

    /// <summary>The readable part: a pass for this lock starts with it.</summary>
    public static string Head(DoorLock kind, string building, int unit) => FormattableString.Invariant($"staff1|{kind}|{building}|{unit}|");

    public string Mint(DoorLock kind, string building, int unit)
    {
        string head = Head(kind, building, unit);
        return head + Convert.ToHexString(HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(head)));
    }

    /// <summary>Whether <paramref name="pass"/> is the one this server makes for this kind of lock, building and unit.</summary>
    public bool Proves(string? pass, DoorLock kind, string building, int unit) =>
        pass is { Length: <= MaxLength }
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(pass), Encoding.UTF8.GetBytes(Mint(kind, building, unit)));

    /// <summary>
    /// With the secret kept at <paramref name="path"/> (an OS path), made there the first time, so passes outlive a restart.
    /// One that does not read is kept aside (<see cref="StoreFile"/>) and a new one made; one that cannot be written lasts
    /// this session, <paramref name="error"/> saying so.
    /// </summary>
    public static StaffPass LoadOrCreate(string path, Action<string> error)
    {
        StaffPass? kept = null;
        if (StoreFile.Read(path, text => kept = new StaffPass(Convert.FromHexString(text.Trim())))) return kept!;
        var secret = RandomNumberGenerator.GetBytes(SecretBytes);
        try
        {
            SaveQueue.WriteAtomic(path, Convert.ToHexString(secret));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception e) { error($"{path} not written, staff keys and cards will not outlive this session: {e.Message}"); }
        return new StaffPass(secret);
    }
}
