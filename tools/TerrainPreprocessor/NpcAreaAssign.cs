using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

public sealed record NpcAreaInfo(string Id, NpcAreaKind Kind, string Name, int Bfs);

/// <summary>Which area a building, a lookup cell or a hectare belongs to (#2346).</summary>
public static class NpcAreaAssign
{
    /// <summary>A postal locality with fewer residential buildings joins the largest one of its municipality.</summary>
    public const int SmallLocality = 60;
    /// <summary>A hectare with no building of its own takes the area of the nearest hectare with buildings within this many hectares (100 m each).</summary>
    public const int HectareReach = 5;

    /// <summary>
    /// The id of each building's area. In a municipality with BFS quarters: <c>q:&lt;GMDEQNR&gt;</c> of the quarter polygon holding the building,
    /// else the nearest quarter. Elsewhere <c>l:&lt;bfs&gt;:&lt;slug&gt;</c> of the postal locality of its first entrance.
    /// </summary>
    public static string[] AreaIds(NpcBuilding[] buildings, IReadOnlyDictionary<int, string> locality, IReadOnlyDictionary<int, List<NpcQuarter>> quarters,
        Func<int, string> municipalityName, out Dictionary<string, NpcAreaInfo> infos)
    {
        var ids = new string[buildings.Length];
        infos = new Dictionary<string, NpcAreaInfo>(StringComparer.Ordinal);
        var byMunicipality = new SortedDictionary<int, List<int>>();
        for (int i = 0; i < buildings.Length; i++)
        {
            if (!byMunicipality.TryGetValue(buildings[i].Bfs, out var list)) byMunicipality[buildings[i].Bfs] = list = new List<int>();
            list.Add(i);
        }
        foreach (var (bfs, members) in byMunicipality)
        {
            if (quarters.TryGetValue(bfs, out var qs))
            {
                foreach (int i in members)
                {
                    var b = buildings[i];
                    var q = qs.FirstOrDefault(x => x.Contains(b.E, b.N)) ?? qs.MinBy(x => x.EdgeDistanceSquared(b.E, b.N))!;
                    ids[i] = $"q:{q.Number}";
                    infos[ids[i]] = new NpcAreaInfo(ids[i], NpcAreaKind.Quarter, q.Name, bfs);
                }
                continue;
            }
            var slugs = new SortedDictionary<string, (int Residential, string Name)>(StringComparer.Ordinal);
            foreach (int i in members)
            {
                if (!locality.TryGetValue(buildings[i].Egid, out var name) || name.Length == 0) continue;
                string slug = PoiId.Slug(name);
                slugs.TryGetValue(slug, out var have);
                slugs[slug] = (have.Residential + (buildings[i].Residential ? 1 : 0), have.Name == null || string.CompareOrdinal(name, have.Name) < 0 ? name : have.Name);
            }
            string largest = "";
            int most = -1;
            foreach (var (slug, v) in slugs)
                if (v.Residential > most) { most = v.Residential; largest = slug; }
            string muni = municipalityName(bfs);
            if (slugs.Count == 0) { largest = PoiId.Slug(muni); slugs[largest] = (0, muni); }
            foreach (int i in members)
            {
                string slug = locality.TryGetValue(buildings[i].Egid, out var name) && name.Length > 0 ? PoiId.Slug(name) : "";
                if (!slugs.TryGetValue(slug, out var v) || v.Residential < SmallLocality) slug = largest;
                ids[i] = $"l:{bfs}:{slug}";
                if (!infos.ContainsKey(ids[i])) infos[ids[i]] = new NpcAreaInfo(ids[i], NpcAreaKind.Locality, WithoutCanton(slugs[slug].Name), bfs);
            }
        }
        return ids;
    }

    /// <summary>The post writes "Kilchberg ZH" to tell two places apart; nobody living there does.</summary>
    public static string WithoutCanton(string name) =>
        name.Length > 3 && name[^3] == ' ' && name[^2..].All(char.IsAsciiLetterUpper) ? name[..^3] : name;

    /// <summary>The area index with most entries per key (ties: the lower index), keys and areas side by side.</summary>
    public static Dictionary<long, int> BestPerKey(long[] keys, int[] areas)
    {
        var pairs = new (long Key, int Area)[keys.Length];
        for (int i = 0; i < pairs.Length; i++) pairs[i] = (keys[i], areas[i]);
        Array.Sort(pairs);
        var best = new Dictionary<long, int>();
        int at = 0;
        while (at < pairs.Length)
        {
            long key = pairs[at].Key;
            int bestArea = -1, bestCount = 0;
            while (at < pairs.Length && pairs[at].Key == key)
            {
                int area = pairs[at].Area, run = 0;
                while (at < pairs.Length && pairs[at].Key == key && pairs[at].Area == area) { run++; at++; }
                if (run > bestCount) { bestCount = run; bestArea = area; }
            }
            best[key] = bestArea;
        }
        return best;
    }

    /// <summary>The hectare's area: the one with most buildings in it, else that of the nearest hectare with buildings within <see cref="HectareReach"/>; -1 when none.</summary>
    public static int HectareArea(Dictionary<long, int> byHectare, int e, int n)
    {
        int he = e / 100, hn = n / 100;
        if (byHectare.TryGetValue(NpcAreaCells.Key(he, hn), out int own)) return own;
        int bestArea = -1, bestD = int.MaxValue;
        for (int dx = -HectareReach; dx <= HectareReach; dx++)
            for (int dy = -HectareReach; dy <= HectareReach; dy++)
            {
                int d = dx * dx + dy * dy;
                if (d > HectareReach * HectareReach || !byHectare.TryGetValue(NpcAreaCells.Key(he + dx, hn + dy), out int area)) continue;
                if (d < bestD || d == bestD && area < bestArea) { bestD = d; bestArea = area; }
            }
        return bestArea;
    }
}
