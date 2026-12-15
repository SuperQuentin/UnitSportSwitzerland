using System.Text.RegularExpressions;
using UnitSport.Map;
using UnitSport.Npc.News;
using UnitSport.Terrain.Format;

namespace UnitSport.NewsService;

/// <summary>Where things are, from the game's own place data (<see cref="CountryData"/>): towns, summits and the canton of a tile.</summary>
public sealed partial class PlaceFinder
{
    readonly CountryData _data;
    readonly Dictionary<string, List<Town>> _byName = new();
    readonly Town[] _towns;
    readonly int _maxWords;

    // after the headline's own word: "à Sion", "a Lugano", "in Au", "bei Au". Compared normalised, so à = a.
    static readonly HashSet<string> Prepositions = ["a", "in", "bei"];
    [GeneratedRegex(@"[\p{L}\p{M}0-9]+")] private static partial Regex WordRe();

    public PlaceFinder(CountryData data)
    {
        _data = data;
        foreach (var t in data.Towns)
        {
            var key = Key(t.Name);
            if (key.Length == 0) continue;
            if (!_byName.TryGetValue(key, out var l)) _byName[key] = l = [];
            l.Add(t);
        }
        _maxWords = _byName.Keys.Max(k => k.Count(c => c == ' ') + 1);
        _towns = data.Towns.Where(t => t.Kind == PlaceKind.Town).ToArray();
    }

    public static PlaceFinder Embedded() => new(CountryData.LoadEmbedded());
    public CountryData Data => _data;

    static string Key(string name) => string.Join(' ', WordRe().Matches(PlaceIndex.Normalize(name)).Select(m => m.Value));

    public NewsPlace ToPlace(Town t)
    {
        var (lat, lon) = SwissGeodesy.ToLatLon(t.E, t.N);
        return new NewsPlace(t.Name, t.Canton, lat, lon);
    }

    // the hinted canton first, then towns before summits before passes, then the biggest
    static Town Pick(List<Town> l, string? canton) => l
        .OrderBy(t => string.Equals(t.Canton, canton, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
        .ThenBy(t => t.Kind).ThenByDescending(t => t.Rank).First();

    /// <summary>A town or summit by its name, accents and case ignored.</summary>
    public NewsPlace? Find(string name, string? canton = null) =>
        _byName.TryGetValue(Key(name), out var l) ? ToPlace(Pick(l, canton)) : null;

    /// <summary>The nearest town (or, with <paramref name="summits"/>, summit or pass too).</summary>
    public NewsPlace? Nearest(double lat, double lon, bool summits = false)
    {
        var (e, n) = SwissGeodesy.ToLv95(lat, lon);
        Town? best = null;
        double bd = double.MaxValue;
        foreach (var t in summits ? _data.Towns.ToArray() : _towns)
        {
            double d = (t.E - e) * (t.E - e) + (t.N - n) * (t.N - n);
            if (d < bd) { bd = d; best = t; }
        }
        return best is null ? null : ToPlace(best);
    }

    /// <summary>The canton code under a point; a tile with none (a lake, the border) asks the tiles around it. Null outside Switzerland.</summary>
    public string? CantonAt(double lat, double lon)
    {
        var (e, n) = SwissGeodesy.ToLv95(lat, lon);
        var tile = TileId.FromLv95(e, n);
        if (_data.CantonAt(tile) is { } c) return c.Code;
        for (int ring = 1; ring <= 2; ring++)
            for (int dx = -ring; dx <= ring; dx++)
                for (int dz = -ring; dz <= ring; dz++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == ring && _data.CantonAt(tile.Neighbour(dx, dz)) is { } nc) return nc.Code;
        return null;
    }

    /// <summary>
    /// The place a headline names: the longest whole-word match whose original spelling is capitalised; a name under four
    /// letters only after a preposition, so "Au" at the start of "Au feu" is not the town. With a canton, only its own
    /// places count: a cantonal police reports from its canton, and a namesake elsewhere would be a wrong place.
    /// </summary>
    public NewsPlace? InHeadline(string text, string? canton = null)
    {
        var words = WordRe().Matches(text);
        var keys = words.Select(w => PlaceIndex.Normalize(w.Value)).ToArray();
        Town? best = null;
        int bestLetters = 0;
        for (int i = 0; i < words.Count; i++)
        {
            if (!char.IsUpper(words[i].Value[0])) continue;
            for (int n = Math.Min(_maxWords, words.Count - i); n >= 1; n--)
            {
                if (!Joined(text, words, i, n)) continue;
                var key = string.Join(' ', keys[i..(i + n)]);
                if (!_byName.TryGetValue(key, out var l)) continue;
                if (canton != null && (l = l.FindAll(t => t.Canton == canton)).Count == 0) continue;
                int letters = key.Count(char.IsLetterOrDigit);
                if (letters < 4 && !(i > 0 && Prepositions.Contains(keys[i - 1]))) continue;
                if (letters > bestLetters) { bestLetters = letters; best = Pick(l, canton); }
                break;
            }
        }
        return best is null ? null : ToPlace(best);
    }

    // words of one name are separated by spaces, hyphens, apostrophes or an abbreviation's dot, never a comma or a colon
    static bool Joined(string text, MatchCollection w, int from, int count)
    {
        for (int k = from; k < from + count - 1; k++)
        {
            int a = w[k].Index + w[k].Length, b = w[k + 1].Index;
            for (int p = a; p < b; p++) if (text[p] is not (' ' or '-' or '\'' or '’' or '.' or ' ')) return false;
        }
        return true;
    }
}
