using System.Text.Json;
using System.Text.Json.Nodes;

namespace UnitSport.Avatar;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests).

/// <summary>One named look in <c>user://looks.json</c> (#2550): the fields of an <c>Appearance</c>, not packed bits.</summary>
public sealed record SavedLook(string Name, AppearanceCode Look);

/// <summary>
/// The player's saved looks (#2550): <c>{"looks":[{"name":"...","appearance":{"build":0,"face":0,"eyes":2,"skin":1,"hair":0,"hairColour":3}}]}</c>,
/// the format <c>tools/refsheet</c> appends to with <c>--install</c> (see its README). A missing, empty or corrupt file is an empty list
/// (<see cref="Warning"/> says why), never an exception; indices past a table are clamped on load.
/// </summary>
public sealed class SavedLooks
{
    /// <summary>The sizes of the tables a look indexes (<c>Appearance.Builds</c>, face presets, eye / skin / hair colours, hair styles).</summary>
    public readonly record struct Limits(int Builds, int Faces, int Eyes, int Skins, int Hairs, int HairColours);

    public const int MaxNameLength = 24;

    private readonly List<SavedLook> _items = new();

    public IReadOnlyList<SavedLook> Items => _items;

    /// <summary>Why the last <see cref="Parse"/> found nothing usable, or null.</summary>
    public string? Warning { get; private set; }

    public static SavedLooks Parse(string? json, Limits limits)
    {
        var result = new SavedLooks();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["looks"] is not JsonArray looks)
            {
                result.Warning = "no \"looks\" list";
                return result;
            }
            foreach (var node in looks)
            {
                if (node is not JsonObject o || o["name"] is not JsonValue nameValue || !nameValue.TryGetValue<string>(out var raw)) continue;
                string name = Clean(raw);
                if (name.Length == 0 || o["appearance"] is not JsonObject a) continue;
                var code = new AppearanceCode(
                    Field(a, "build", limits.Builds), Field(a, "face", limits.Faces), Field(a, "eyes", limits.Eyes),
                    Field(a, "skin", limits.Skins), Field(a, "hair", limits.Hairs), Field(a, "hairColour", limits.HairColours));
                result.Set(name, code);
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            result._items.Clear();
            result.Warning = e.Message;
        }
        return result;
    }

    /// <summary>A name as the list shows it: trimmed, one line, at most <see cref="MaxNameLength"/> characters.</summary>
    public static string Clean(string? name)
    {
        string s = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }

    private static int Field(JsonObject a, string key, int count)
    {
        int v = 0;
        if (a[key] is JsonValue j)
        {
            if (j.TryGetValue<int>(out int i)) v = i;
            else if (j.TryGetValue<double>(out double d) && double.IsFinite(d)) v = (int)Math.Clamp(d, int.MinValue, int.MaxValue);
        }
        return Math.Clamp(v, 0, Math.Max(count - 1, 0));
    }

    /// <summary>Adds the look, or replaces the one with the same name (case-insensitive) in place.</summary>
    public void Set(string name, AppearanceCode look)
    {
        name = Clean(name);
        if (name.Length == 0) return;
        int at = _items.FindIndex(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        var item = new SavedLook(name, look);
        if (at >= 0) _items[at] = item;
        else _items.Add(item);
    }

    public bool Has(string name) => _items.Exists(x => string.Equals(x.Name, Clean(name), StringComparison.OrdinalIgnoreCase));

    public bool Remove(string name) => _items.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The file's content as a tree; <c>JsonStore.Save</c> takes it as it is.</summary>
    public JsonObject ToNode()
    {
        var looks = new JsonArray();
        foreach (var x in _items)
            looks.Add(new JsonObject
            {
                ["name"] = x.Name,
                ["appearance"] = new JsonObject
                {
                    ["build"] = x.Look.Build, ["face"] = x.Look.Face, ["eyes"] = x.Look.Eyes,
                    ["skin"] = x.Look.Skin, ["hair"] = x.Look.Hair, ["hairColour"] = x.Look.HairColour,
                },
            });
        return new JsonObject { ["looks"] = looks };
    }

    public string ToJson() => ToNode().ToJsonString(Indented);
}
