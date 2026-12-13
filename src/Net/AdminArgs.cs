using System.Globalization;

namespace UnitSport.Net;

/// <summary>
/// Parsing for the money admin commands (<c>/money</c>, <c>/bank</c>, #262), <c>/despawn</c> and <c>/tp</c>'s coordinates. Pure, no Godot, so the
/// unit tests cover it and the offline chat and the server share one reading.
/// </summary>
public static class AdminArgs
{
    /// <summary>Most an account can hold, so a typo cannot overflow anything downstream.</summary>
    public const long MaxBalance = 1_000_000_000;

    /// <summary><c>&lt;amount&gt;</c> as typed: "500", "-200", "+1k", "2.5k", "1m". Culture-free.</summary>
    public static bool TryAmount(string word, out long amount)
    {
        amount = 0;
        word = word.Trim().ToLowerInvariant();
        double scale = 1;
        if (word.EndsWith('k')) { scale = 1_000; word = word[..^1]; }
        else if (word.EndsWith('m')) { scale = 1_000_000; word = word[..^1]; }
        if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return false;
        value *= scale;
        if (double.IsNaN(value) || Math.Abs(value) > MaxBalance) return false;
        amount = (long)Math.Round(value);
        return true;
    }

    /// <summary>
    /// <c>/bank [player] [set|add|take &lt;amount&gt;]</c>, split: who (null: the sender, or the one
    /// offline account), and the change (null set and 0 add: just read it).
    /// </summary>
    public static bool TryBank(string[] args, out string? who, out long? set, out long add, out string error)
    {
        who = null;
        set = null;
        add = 0;
        error = "Usage: /bank [player] [set|add|take <amount>]";
        int i = 0;
        if (i < args.Length && !IsBankVerb(args[i])) who = args[i++];
        if (i == args.Length) return true;
        if (i + 2 != args.Length || !TryAmount(args[i + 1], out long amount)) return false;
        switch (args[i].ToLowerInvariant())
        {
            case "set": set = amount; break;
            case "add": add = amount; break;
            case "take": add = -amount; break;
            default: return false;
        }
        return true;
    }

    private static bool IsBankVerb(string word) => word.ToLowerInvariant() is "set" or "add" or "take";

    /// <summary><c>/despawn</c>'s radius when none is typed, m (#1200).</summary>
    public const float DespawnRadius = 30f;

    /// <summary>The widest <c>/despawn</c> radius, m; past it, <c>everywhere</c>.</summary>
    public const float MaxDespawnRadius = 5000f;

    public const string DespawnUsage = "Usage: /despawn <vehicles | items | all> [radius m | everywhere]";

    /// <summary>
    /// <c>/despawn &lt;vehicles | items | all&gt; [radius m | everywhere]</c> (#1200): what to take out of
    /// the world, and within how many metres of the asker (null: everywhere).
    /// </summary>
    public static bool TryDespawn(string[] args, out bool vehicles, out bool items, out float? radius)
    {
        vehicles = items = false;
        radius = DespawnRadius;
        if (args.Length is 0 or > 2) return false;
        string what = args[0].ToLowerInvariant();
        vehicles = what is "vehicles" or "vehicle" or "all";
        items = what is "items" or "item" or "all";
        if (!vehicles && !items) return false;
        if (args.Length == 1) return true;
        if (args[1].ToLowerInvariant() == "everywhere") { radius = null; return true; }
        if (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float r) || !(r > 0) || r > MaxDespawnRadius)
            return false;
        radius = r;
        return true;
    }

    /// <summary>
    /// <c>/tp &lt;E&gt; &lt;N&gt;</c> (#994): an LV95 point, "2600000 1200000" or "2600000,1200000" (what
    /// the F3 overlay and map.geo.admin.ch show, apostrophes allowed). Only points round Switzerland,
    /// so a player name made of digits or a swapped pair is not a jump into nowhere.
    /// </summary>
    public static bool TryLv95(string text, out double e, out double n)
    {
        e = n = 0;
        string[] words = text.Replace("'", "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 2
            && double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out e)
            && double.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out n)
            && e is >= 2_400_000 and <= 2_900_000
            && n is >= 1_000_000 and <= 1_350_000;
    }

    /// <summary>
    /// A latitude and longitude as typed (#2195): <c>42.9849,-81.2453</c>, <c>42.9849 -81.2453</c> or <c>geo:42.9849,-81.2453</c>,
    /// degrees on WGS84, latitude first (as maps and GPS give them). Two numbers within ±90 and ±180, so an LV95 pair
    /// (millions of metres) is never read as one.
    /// </summary>
    public static bool TryLatLon(string text, out double lat, out double lon)
    {
        lat = lon = 0;
        string t = text.Trim();
        if (t.StartsWith("geo:", StringComparison.OrdinalIgnoreCase)) t = t[4..];
        string[] words = t.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 2
            && double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out lat)
            && double.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lon)
            && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
    }

    /// <summary>
    /// The ellipsoidal height a typed latitude and longitude is put into LV95 notation at (#2195). LV95 is only the
    /// notation the spawn and <c>/tp</c> still carry places in until G2's step D; a place is then read back at its own
    /// height, and the two normals part by ~3e-5 m a metre near Bern, ~1.05e-4 at London, Ontario: taken at 0 and read
    /// back on the ground it is within a few centimetres, at the spawn's 4.8 km preload altitude 0.51 m (the ground then
    /// settles it vertically).
    /// </summary>
    public const double LatLonPlaceHeightM = 0;

    /// <summary><c>/tp</c>'s place: an LV95 point (<see cref="TryLv95"/>) or a latitude and longitude, given back in LV95 notation.</summary>
    public static bool TryPlace(string text, out double e, out double n)
    {
        if (TryLv95(text, out e, out n)) return true;
        if (!TryLatLon(text, out double lat, out double lon)) return false;
        (e, n) = UnitSport.Terrain.Format.SwissGeodesy.ToLv95(lat, lon, LatLonPlaceHeightM);
        return true;
    }
}
