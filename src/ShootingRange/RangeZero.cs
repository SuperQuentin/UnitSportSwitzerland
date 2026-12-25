using System.Text.Json;
using System.Text.Json.Serialization;
using UnitSport.Items;

namespace UnitSport.ShootingRange;

// Plain C#, no Godot: linked into the unit tests (docs/notes/combat/shooting-range.md). The clock and the random are passed in.

/// <summary>
/// How well one gun is sighted in at one distance (#2498), all in <b>rings</b> like <see cref="RangeAim"/>, so every distance is as hard. The hits sit off the sight by
/// the <b>zero error</b>, which the shooter cancels with <b>clicks</b> (right/left, up/down, <see cref="MaxClicks"/> each way, one click = one ring, clicking right moves the hits
/// right). The sum, <see cref="Offset"/>, is added to a shot and never to the sight picture. A gun new to the player is fully out
/// (<see cref="OutMin"/> to <see cref="OutMax"/> rings, a random way) and stays so until the first click; after that it drifts lightly: about a ring after
/// <see cref="ShootingSeconds"/> of shooting, 1 to 2 rings on coming back from another range or after <see cref="AwaySeconds"/> away, never more than
/// <see cref="CapRings"/> from where the shooter last changed the clicks, and never during a scored series (a due shift waits for the next sighting shots).
/// </summary>
public sealed class RangeZero
{
    public const int MaxClicks = 15;
    public const double OutMin = 6, OutMax = 9, CapRings = 3, TimeRings = 1, BackMin = 1, BackMax = 2;
    public const double ShootingSeconds = 20 * 60, AwaySeconds = 10 * 60;
    /// <summary>The most error a stored number is believed to have; anything beyond is a damaged file.</summary>
    public const double MaxError = 12;

    /// <summary>Where the hits sit off the sight with no clicks, rings right and up.</summary>
    public double ErrRight { get; private set; }
    public double ErrUp { get; private set; }

    /// <summary>The clicks set, positive right and up.</summary>
    public int ClicksRight { get; private set; }
    public int ClicksUp { get; private set; }

    /// <summary>The error has been rolled: it is a gun the shooter has met (without it, the setting was off and the gun is centred).</summary>
    public bool Rolled { get; private set; }

    /// <summary>The shooter has changed the clicks since the roll: from here the gun drifts lightly.</summary>
    public bool Corrected { get; private set; }

    /// <summary>How far it has drifted since the clicks last changed, rings (the 3-ring cap is on its length).</summary>
    public double DriftRight { get; private set; }
    public double DriftUp { get; private set; }

    /// <summary>Seconds on the lane since the last time shift, and whether one is due and waiting for the next sighting shots.</summary>
    public double Shooting { get; private set; }
    public bool Due { get; private set; }

    /// <summary>When it was last on a lane, unix seconds UTC, and at which range ("" for none).</summary>
    public long LastSeen { get; private set; }
    public string LastRange { get; private set; } = "";

    /// <summary>The hits' offset from the sight now, rings right and up: error plus clicks. <paramref name="drift"/> false (the setting off) is always centred, (0, 0): the stored error and clicks are kept untouched for when it goes on again.</summary>
    public (double Right, double Up) Offset(bool drift) => drift ? (ErrRight + ClicksRight, ErrUp + ClicksUp) : (0, 0);

    /// <summary>The same with only the error, no clicks (what a check sets to know where a shot should land).</summary>
    public (double Right, double Up) Error(bool drift) => drift ? (ErrRight, ErrUp) : (0, 0);

    /// <summary>Rolls the error of a gun new to the player: 6 to 9 rings, a random way, no clicks. Done once, then saved.</summary>
    public void Roll(Random rng, long now, string range)
    {
        double r = OutMin + rng.NextDouble() * (OutMax - OutMin), a = rng.NextDouble() * Math.Tau;
        (ErrRight, ErrUp, ClicksRight, ClicksUp) = (r * Math.Cos(a), r * Math.Sin(a), 0, 0);
        (Rolled, Corrected, DriftRight, DriftUp, Shooting, Due) = (true, false, 0, 0, 0, false);
        (LastSeen, LastRange) = (now, range);
    }

    /// <summary>A known error and clicks, for a check.</summary>
    public void Set(double right, double up, int clicksRight = 0, int clicksUp = 0)
    {
        (ErrRight, ErrUp) = (right, up);
        (ClicksRight, ClicksUp) = (Math.Clamp(clicksRight, -MaxClicks, MaxClicks), Math.Clamp(clicksUp, -MaxClicks, MaxClicks));
        Rolled = true;
    }

    /// <summary>One click or more. True when the clicks changed (they stop at the limit). Changing them starts the drift's reckoning anew.</summary>
    public bool Click(int right, int up)
    {
        int r = Math.Clamp(ClicksRight + right, -MaxClicks, MaxClicks), u = Math.Clamp(ClicksUp + up, -MaxClicks, MaxClicks);
        if (r == ClicksRight && u == ClicksUp) return false;
        (ClicksRight, ClicksUp) = (r, u);
        if (Rolled) Corrected = true;
        (DriftRight, DriftUp) = (0, 0);
        return true;
    }

    /// <summary>
    /// The shooter steps up to a lane at <paramref name="range"/> at unix time <paramref name="now"/>. A gun left at another range, or for
    /// <see cref="AwaySeconds"/> or more (the game closed in between counts: the clock keeps going), shifts once, 1 to 2 rings. The clock going backwards is no absence.
    /// True when it shifted.
    /// </summary>
    public bool Arrive(long now, string range, Random rng, bool drift = true)
    {
        bool away = LastRange.Length > 0 && (LastRange != range || now - LastSeen >= AwaySeconds);
        if (now < LastSeen) now = LastSeen;   // a clock set back: no negative time, no shift
        (LastSeen, LastRange) = (now, range);
        if (!drift || !away || !Rolled || !Corrected) return false;
        return Shift(BackMin + rng.NextDouble() * (BackMax - BackMin), rng);
    }

    /// <summary>
    /// A frame on the lane. After <see cref="ShootingSeconds"/> a ring-sized shift is due; it is made at once in the sighting shots and waits through a scored series.
    /// True when it shifted now.
    /// </summary>
    public bool Step(double dt, bool series, Random rng)
    {
        if (!Rolled || !Corrected) return false;
        if (dt > 0 && dt <= 5) Shooting += dt;
        if (Shooting >= ShootingSeconds) Due = true;
        if (!Due || series) return false;
        (Due, Shooting) = (false, 0);
        return Shift(TimeRings * (0.8 + 0.4 * rng.NextDouble()), rng);
    }

    /// <summary>Leaving the lane: when, for the next absence.</summary>
    public void Leave(long now)
    {
        if (now > LastSeen) LastSeen = now;
    }

    /// <summary>A drift of <paramref name="rings"/> in a random direction, never more than <see cref="CapRings"/> from where the clicks last changed.</summary>
    private bool Shift(double rings, Random rng)
    {
        double a = rng.NextDouble() * Math.Tau, r = rings;
        double dr = DriftRight + r * Math.Cos(a), du = DriftUp + r * Math.Sin(a), len = Math.Sqrt(dr * dr + du * du);
        if (len > CapRings) (dr, du) = (dr * CapRings / len, du * CapRings / len);
        (double mr, double mu) = (dr - DriftRight, du - DriftUp);
        (ErrRight, ErrUp, DriftRight, DriftUp) = (ErrRight + mr, ErrUp + mu, dr, du);
        return Math.Abs(mr) + Math.Abs(mu) > 1e-9;
    }

    // ---- the file ---------------------------------------------------------------------------------------------------------

    internal sealed class Saved
    {
        public string Gun { get; set; } = "";
        public int Distance { get; set; }
        public double ErrRight { get; set; }
        public double ErrUp { get; set; }
        public int ClicksRight { get; set; }
        public int ClicksUp { get; set; }
        public bool Rolled { get; set; }
        public bool Corrected { get; set; }
        public double DriftRight { get; set; }
        public double DriftUp { get; set; }
        public double Shooting { get; set; }
        public bool Due { get; set; }
        public long LastSeen { get; set; }
        public string LastRange { get; set; } = "";
    }

    internal Saved ToSaved(string gun, int distance) => new()
    {
        Gun = gun, Distance = distance, ErrRight = ErrRight, ErrUp = ErrUp, ClicksRight = ClicksRight, ClicksUp = ClicksUp, Rolled = Rolled, Corrected = Corrected,
        DriftRight = DriftRight, DriftUp = DriftUp, Shooting = Shooting, Due = Due, LastSeen = LastSeen, LastRange = LastRange,
    };

    /// <summary>What a file says, checked and clamped: finite numbers, the limits, a range name of a sane length. Null when it is not a gun and distance.</summary>
    internal static RangeZero? FromSaved(Saved s)
    {
        if (!GunSerial.IsValid(s.Gun) || s.Distance < 1 || s.Distance > 5000) return null;
        static double Num(double v, double limit) => double.IsFinite(v) ? Math.Clamp(v, -limit, limit) : 0;
        var z = new RangeZero
        {
            ErrRight = Num(s.ErrRight, MaxError), ErrUp = Num(s.ErrUp, MaxError),
            ClicksRight = Math.Clamp(s.ClicksRight, -MaxClicks, MaxClicks), ClicksUp = Math.Clamp(s.ClicksUp, -MaxClicks, MaxClicks),
            Rolled = s.Rolled, Corrected = s.Rolled && s.Corrected, Due = s.Due,
            DriftRight = Num(s.DriftRight, CapRings), DriftUp = Num(s.DriftUp, CapRings),
            Shooting = double.IsFinite(s.Shooting) ? Math.Clamp(s.Shooting, 0, ShootingSeconds * 2) : 0,
            LastSeen = Math.Max(0, s.LastSeen), LastRange = s.LastRange is { Length: <= 64 } r ? r : "",
        };
        double len = Math.Sqrt(z.DriftRight * z.DriftRight + z.DriftUp * z.DriftUp);
        if (len > CapRings) (z.DriftRight, z.DriftUp) = (z.DriftRight * CapRings / len, z.DriftUp * CapRings / len);
        return z;
    }
}

/// <summary>
/// Every gun's zero the player has met, per serial number and distance, on their own machine (#2498). Bounded: the guns not touched for longest go beyond
/// <see cref="MaxGuns"/>. A missing or damaged file is an empty book, never an exception; what is read is validated.
/// </summary>
public sealed class RangeZeroBook
{
    public const int MaxGuns = 300;

    private readonly Dictionary<(string Gun, int Distance), RangeZero> _zeros = new();

    public int Guns => _zeros.Keys.Select(k => k.Gun).Distinct().Count();
    public int Count => _zeros.Count;

    /// <summary>The zero of this gun here, rolled when the gun is new to the player and the setting is on; false when it is only a centred stand-in (drift off, not kept).</summary>
    public RangeZero Of(string gun, int distance, bool drift, Random rng, long now, string range, out bool isNew)
    {
        isNew = false;
        if (!_zeros.TryGetValue((gun, distance), out var z)) _zeros[(gun, distance)] = z = new RangeZero();
        if (drift && !z.Rolled)
        {
            z.Roll(rng, now, range);
            isNew = true;
        }
        Trim(gun);
        return z;
    }

    public bool TryGet(string gun, int distance, out RangeZero zero) => _zeros.TryGetValue((gun, distance), out zero!);

    private void Trim(string keep)
    {
        while (Guns > MaxGuns)
        {
            string? oldest = null;
            long at = long.MaxValue;
            foreach (var (k, z) in _zeros)
                if (k.Gun != keep && z.LastSeen < at) (oldest, at) = (k.Gun, z.LastSeen);
            if (oldest == null) return;
            foreach (var k in _zeros.Keys.Where(k => k.Gun == oldest).ToList()) _zeros.Remove(k);
        }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    public string ToJson() => JsonSerializer.Serialize(_zeros.Select(p => p.Value.ToSaved(p.Key.Gun, p.Key.Distance)).ToList(), Json);

    /// <summary>The book a file says; whatever is wrong with the file (missing, empty, not JSON, wrong shape, one bad row) gives what could be read, or nothing.</summary>
    public static RangeZeroBook FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new RangeZeroBook();
        try { return Parse(json); }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { return new RangeZeroBook(); }
    }

    /// <summary>As <see cref="FromJson"/>, but throws when the text as a whole is not a book (the store keeps such a file aside); a bad row is still skipped.</summary>
    public static RangeZeroBook Parse(string json)
    {
        var book = new RangeZeroBook();
        foreach (var row in JsonSerializer.Deserialize<List<RangeZero.Saved>>(json, Json) ?? throw new JsonException("the file says null"))
            if (row != null && RangeZero.FromSaved(row) is { } z) book._zeros[(row.Gun, row.Distance)] = z;
        book.Trim("");
        return book;
    }
}
