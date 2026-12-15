using System.Text.Json;

namespace UnitSport.Avatar;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests), like FursuitCode.

/// <summary>One saved suit design (#2178): a name and its share code.</summary>
public sealed record FursuitDesign(string Name, string Code);

/// <summary>
/// The named list of saved suit designs (<c>user://fursuits.json</c>, read and written by <c>FursuitDesignStore</c>): the pure part,
/// parsing and editing. Parsing never throws; an entry that is not a name and a decodable code is dropped, so a hand-edited or
/// damaged file loses the bad rows and keeps the good ones. The file layout is <c>{"version":1,"designs":[{"name":"…","code":"…"}]}</c>.
/// </summary>
public static class FursuitDesigns
{
    public const int MaxDesigns = 64, MaxNameLength = 32;

    /// <summary>The designs in <paramref name="json"/>; <paramref name="ok"/> is false when the text is not the file's layout at all (empty is fine: no designs).</summary>
    public static List<FursuitDesign> Parse(string? json, out bool ok)
    {
        var list = new List<FursuitDesign>();
        ok = true;
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("designs", out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                ok = false;
                return list;
            }
            foreach (var e in arr.EnumerateArray())
            {
                if (list.Count >= MaxDesigns) break;
                if (e.ValueKind != JsonValueKind.Object) continue;
                string? name = e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                string? code = e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                name = CleanName(name);
                if (name.Length == 0 || Fursuit.Decode(code) is not { } suit) continue;
                Upsert(list, name, suit.Encode());
            }
        }
        catch (JsonException) { ok = false; list.Clear(); }
        return list;
    }

    /// <summary>The file's text for these designs (UTF-8 friendly, indented, invariant).</summary>
    public static string ToJson(IReadOnlyList<FursuitDesign> designs) =>
        JsonSerializer.Serialize(new { version = 1, designs = designs.Select(d => new { name = d.Name, code = d.Code }) }, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>A name as the list keeps it: trimmed, control characters gone, at most <see cref="MaxNameLength"/> long.</summary>
    public static string CleanName(string? name)
    {
        if (name == null) return "";
        var s = new string(name.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }

    /// <summary>Puts a design in the list: replaces the one with that name (case-insensitive), else appends. False when the name is empty, the code bad or the list full.</summary>
    public static bool Upsert(List<FursuitDesign> list, string? name, string? code)
    {
        name = CleanName(name);
        if (name.Length == 0 || Fursuit.Decode(code) == null) return false;
        int at = list.FindIndex(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) { list[at] = new(list[at].Name, code!.Trim()); return true; }
        if (list.Count >= MaxDesigns) return false;
        list.Add(new(name, code!.Trim()));
        return true;
    }

    /// <summary>Removes the design with that name; false when there is none.</summary>
    public static bool Remove(List<FursuitDesign> list, string? name) =>
        list.RemoveAll(d => d.Name.Equals(CleanName(name), StringComparison.OrdinalIgnoreCase)) > 0;
}
