using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UnitSport.PaintArena;

// Plain C#, no Godot: linked into the unit tests (PaintSiteTests).

/// <summary>
/// Where the arenas stand (#2408 phase 2, step 10, plan section 5): in the sky above the server's default spawn, 6,000 m up (above every summit, so nothing
/// reaches it), one slot per running match 400 m further east. A match's slot is its place for as long as it runs.
/// </summary>
public static class PaintSite
{
    public const double AltitudeM = 6000, SlotSpacingM = 400;
    public const int Slots = 8;

    /// <summary>Metres east of the first slot.</summary>
    public static double EastOf(int slot) => SlotSpacingM * slot;

    /// <summary>The lowest slot not in <paramref name="used"/>, or -1 when all are.</summary>
    public static int FreeSlot(IReadOnlyList<bool> used)
    {
        for (int i = 0; i < Math.Min(Slots, used.Count); i++)
            if (!used[i]) return i;
        return used.Count < Slots ? used.Count : -1;
    }
}

/// <summary>One player inside a match, kept in <c>user://paint_returns.json</c> from the countdown to the release: where they go back to if the server dies.</summary>
public sealed class PaintReturn
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The return place as ECEF metres.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public float Yaw { get; set; }
    public long Outfit { get; set; }
    public int Appearance { get; set; }
    public int Headwear { get; set; }

    /// <summary>Whether a value read from a file can be trusted: a key and a name of sane size, a finite place on or near the Earth's surface, a finite heading.</summary>
    public bool Valid()
    {
        if (Key.Length is 0 or > 128 || Name.Length > 64) return false;
        if (!double.IsFinite(X) || !double.IsFinite(Y) || !double.IsFinite(Z) || !float.IsFinite(Yaw)) return false;
        double r = Math.Sqrt(X * X + Y * Y + Z * Z);
        return r is > 6.30e6 and < 6.45e6;
    }
}

/// <summary>The returns file: a list of <see cref="PaintReturn"/>, validated on the way in.</summary>
public static class PaintReturns
{
    public const int MaxEntries = 256;

    public static string ToJson(IEnumerable<PaintReturn> list) => JsonSerializer.Serialize(list);

    /// <summary>The valid entries of a file's text (at most <see cref="MaxEntries"/>, a key once); anything that does not parse gives none.</summary>
    public static List<PaintReturn> Parse(string json)
    {
        var result = new List<PaintReturn>();
        try
        {
            var list = JsonSerializer.Deserialize<List<PaintReturn>>(json);
            if (list == null) return result;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in list)
            {
                if (result.Count >= MaxEntries) break;
                if (e != null && e.Valid() && keys.Add(e.Key)) result.Add(e);
            }
        }
        catch (JsonException) { result.Clear(); }
        return result;
    }
}
