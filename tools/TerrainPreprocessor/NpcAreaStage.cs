using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// <c>--npc-areas</c> (#2346): the neighbourhoods and localities of the GWR's municipalities with their figures, tags, places and
/// descriptions, written to <c>npc_areas.tsv.gz</c> (<see cref="NpcAreaFormat"/>), which the game embeds. A rerun on the same inputs gives the
/// same bytes: every order here is an ordinal sort, every number goes through the invariant culture.
/// </summary>
public static class NpcAreaStage
{
    public const int MaxPlaces = 6, MaxPerKind = 2;
    /// <summary>A smaller named water is a pond, not a lake people live by.</summary>
    public const double LakeM2 = 100_000;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed record Options(string OutFile, string DataDir, string GwrPath, (double, double, double, double)? Box, string? PoisFile,
        string? ModelUrl, string? ModelName, string? TextsFile, TextWriter? Log = null);

    public static int Run(Options o)
    {
        var sw = Stopwatch.StartNew();
        var log = o.Log ?? Console.Out;
        if (!File.Exists(o.GwrPath) || !Directory.Exists(o.DataDir))
        {
            Console.Error.WriteLine($"npc-areas: need --gwr <data.sqlite> and --npc-data <folder> ({o.GwrPath}, {o.DataDir})");
            return 2;
        }
        var data = NpcAreaInputs.Read(o.DataDir);
        var gwr = NpcGwr.Read(o.GwrPath, o.Box);
        var bs = gwr.Buildings;

        string MuniName(int bfs) => data.Municipalities.TryGetValue(bfs, out var m) ? m.Name : gwr.Municipalities[bfs].Name;
        string Canton(int bfs) => data.Municipalities.TryGetValue(bfs, out var m) && m.Canton.Length > 0 ? m.Canton : gwr.Municipalities[bfs].Canton;
        var quarters = data.Quarters.GroupBy(q => q.Bfs).ToDictionary(g => g.Key, g => g.OrderBy(q => q.Number).ToList());

        // everything is assigned for the whole country, so a box changes only what is written and asked, never an area's record
        string[] id = NpcAreaAssign.AreaIds(bs, gwr.Locality, quarters, MuniName, out var infos);
        var order = infos.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count; i++) index[order[i]] = i;
        var area = id.Select(k => index[k]).ToArray();
        id = null!;

        var counts = order.Select(_ => new NpcAreaCounts()).ToArray();
        var cellKeys = new long[bs.Length];
        var hectareKeys = new long[bs.Length];
        for (int i = 0; i < bs.Length; i++)
        {
            var (lat, lon) = SwissGeodesy.ToLatLon(bs[i].E, bs[i].N);
            counts[area[i]].Add(bs[i], lat, lon);
            cellKeys[i] = NpcAreaCells.Key(NpcAreaCells.Row(lat), NpcAreaCells.Col(lon));
            hectareKeys[i] = NpcAreaCells.Key((int)(bs[i].E / 100), (int)(bs[i].N / 100));
        }
        var cellOwner = NpcAreaAssign.BestPerKey(cellKeys, area);
        var byHectare = NpcAreaAssign.BestPerKey(hectareKeys, area);
        cellKeys = hectareKeys = null!;
        log.WriteLine($"npc-areas: {bs.Length} buildings of {gwr.Municipalities.Count} municipalities read nationwide ({sw.Elapsed.TotalSeconds.ToString("F0", Inv)} s)");

        // hectares: STATPOP and STATENT sums per area, and per municipality
        var sums = order.Select(_ => new long[NpcAreaFigures.Slots]).ToArray();
        var muniSums = new SortedDictionary<int, long[]>();
        int dropped = 0;
        long droppedResidents = 0;
        foreach (var h in data.Hectares)
        {
            int a = NpcAreaAssign.HectareArea(byHectare, h.E, h.N);
            if (a < 0) { dropped++; droppedResidents += h.Pop; continue; }
            NpcAreaFigures.Add(sums[a], h);
            int bfs = infos[order[a]].Bfs;
            if (!muniSums.TryGetValue(bfs, out var ms)) muniSums[bfs] = ms = new long[NpcAreaFigures.Slots];
            NpcAreaFigures.Add(ms, h);
        }

        var places = Places(o.PoisFile, cellOwner, order.Count);
        var sources = SourceRows(data, gwr.Year, out int popYear, out int jobsYear);
        var country = data.Figures.Where(f => f.Level == "country").GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var byLevel = data.Figures.GroupBy(f => (f.Level, f.Code)).ToDictionary(g => g.Key, g => g.ToList());
        List<NpcFigureRow> Rows(string level, string code) => byLevel.TryGetValue((level, code), out var l) ? l : new List<NpcFigureRow>();

        using var model = o.ModelUrl == null ? null : new NpcAreaModel(o.ModelUrl, o.ModelName);
        var texts = model == null ? null : new NpcAreaTexts(model, o.TextsFile);

        var records = new List<NpcAreaRecord>();
        var written = new List<int>();
        var tagCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var levelCounts = new SortedDictionary<NpcFigureLevel, int>();
        var shareValues = new SortedDictionary<string, List<double>>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count; i++)
        {
            var info = infos[order[i]];
            if (!gwr.Region.Contains(info.Bfs)) continue;
            var c = counts[i];
            data.Municipalities.TryGetValue(info.Bfs, out var published);
            var muni = muniSums.TryGetValue(info.Bfs, out var ms) ? ms : new long[NpcAreaFigures.Slots];
            string canton = Canton(info.Bfs);

            var figs = new List<NpcFigure>();
            if (info.Kind == NpcAreaKind.Quarter)
                figs.AddRange(Rows("quarter", info.Id[2..]).Select(r => new NpcFigure(r.Key, r.Value, r.Year, r.Source, NpcFigureLevel.Area)));
            figs.AddRange(NpcAreaFigures.FromHectares(sums[i], muni, published, popYear, jobsYear));
            figs.AddRange(NpcAreaFigures.FromGwr(c, gwr.Year));
            if (info.Kind == NpcAreaKind.Quarter && data.QuarterDistrict.TryGetValue(int.Parse(info.Id[2..], Inv), out var district))
                figs.AddRange(Rows("district", district).Select(r => new NpcFigure(r.Key, r.Value, r.Year, r.Source, NpcFigureLevel.District)));
            figs.AddRange(Rows("municipality", info.Bfs.ToString(Inv)).Select(r => new NpcFigure(r.Key, r.Value, r.Year, r.Source, NpcFigureLevel.Municipality)));
            figs.AddRange(Rows("canton", canton).Select(r => new NpcFigure(r.Key, r.Value, r.Year, r.Source, NpcFigureLevel.Canton)));
            figs.AddRange(Rows("country", "CH").Select(r => new NpcFigure(r.Key, r.Value, r.Year, r.Source, NpcFigureLevel.Country)));
            var finest = NpcAreaRules.Finest(figs);
            foreach (var f in finest.Values)
            {
                levelCounts[f.Level] = levelCounts.GetValueOrDefault(f.Level) + 1;
                if (f.Key.StartsWith("share_", StringComparison.Ordinal))
                {
                    if (!shareValues.TryGetValue(f.Key, out var list)) shareValues[f.Key] = list = new List<double>();
                    list.Add(f.Value);
                }
            }

            var found = places[i].OrderBy(p => p.Kind).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
            var names = found.GroupBy(p => p.Kind).SelectMany(g => g.DistinctBy(p => p.Name).Take(MaxPerKind)).Select(p => p.Name).Distinct(StringComparer.Ordinal).Take(MaxPlaces).ToArray();
            var facts = new NpcAreaFacts(info.Kind, info.Name, MuniName(info.Bfs), sums[i][14] > 0 ? finest["population"].Value : null,
                c.Residential, c.Farms, c.Hotels, c.Churches, c.Schools,
                found.Any(p => p.Kind == PoiKind.Lake), found.Any(p => p.Kind == PoiKind.RailStation), finest, country, names);
            string[] tags = NpcAreaRules.Tags(facts);
            foreach (string t in tags) tagCounts[t] = tagCounts.GetValueOrDefault(t) + 1;
            string text = texts?.Describe(NpcAreaRules.Prompt(facts, tags)) ?? "";

            records.Add(new NpcAreaRecord(info.Id, info.Kind, info.Name, facts.Municipality, info.Bfs, canton, Math.Round(c.SumLat / c.Buildings, 6), Math.Round(c.SumLon / c.Buildings, 6),
                tags, names, text, finest.Values.ToArray(), Array.Empty<NpcCellRun>()));
            written.Add(i);
        }
        texts?.Save();

        var runs = order.Select(_ => new List<NpcCellRun>()).ToArray();
        int regionCells = 0;
        foreach (var (key, owner) in cellOwner.OrderBy(kv => kv.Key))
        {
            if (!gwr.Region.Contains(infos[order[owner]].Bfs)) continue;
            regionCells++;
            int row = (int)(key >> 32), col = (int)(key & 0xFFFFFFFF);
            var list = runs[owner];
            if (list.Count > 0 && list[^1].Row == row && list[^1].Col0 + list[^1].Count == col) list[^1] = list[^1] with { Count = list[^1].Count + 1 };
            else list.Add(new NpcCellRun(row, col, 1));
        }
        for (int i = 0; i < records.Count; i++) records[i] = records[i] with { Cells = runs[written[i]].ToArray() };

        var used = records.SelectMany(r => r.Figures.Select(f => f.Source)).Distinct(StringComparer.Ordinal).Where(s => sources.All(x => x.Id != s)).ToList();
        if (used.Count > 0)
        {
            Console.Error.WriteLine($"npc-areas: figures name sources missing from sources.tsv: {string.Join(", ", used)}");
            return 2;
        }
        string source = $"gwr={gwr.Year}" + (o.Box is { } bx ? string.Create(Inv, $" box={bx.Item1:0},{bx.Item2:0},{bx.Item3:0},{bx.Item4:0}") : "");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.OutFile))!);
        using (var fs = File.Create(o.OutFile))
            NpcAreaFormat.Write(fs, new NpcAreaFile(source, sources.ToArray(), records.ToArray()));

        log.WriteLine($"npc-areas: {records.Count} areas ({records.Count(r => r.Kind == NpcAreaKind.Quarter)} quarters, {records.Count(r => r.Kind == NpcAreaKind.Locality)} localities), {regionCells} cells");
        log.WriteLine($"npc-areas: nationwide, {dropped} hectares with {droppedResidents} residents reach no building within 500 m and are dropped");
        log.WriteLine("npc-areas figures by level: " + string.Join(", ", levelCounts.Select(kv => $"{kv.Key} {kv.Value}")));
        log.WriteLine("npc-areas shares min/median/max over areas: " + string.Join(", ", shareValues.Select(kv => $"{kv.Key} {Spread(kv.Value)}")));
        log.WriteLine("npc-areas tags: " + string.Join(", ", tagCounts.Select(kv => $"{kv.Key} {kv.Value}")));
        log.WriteLine(texts == null ? "npc-areas texts: no model, all empty"
            : $"npc-areas texts: {texts.Accepted} accepted, {texts.Refused} refused, {texts.Asked} asked of the model" + (texts.Refused == 0 ? "" : "; refused: " + string.Join(", ", texts.Reasons.Select(r => $"{r.Key} {r.Value}"))));
        log.WriteLine($"npc-areas: -> {o.OutFile} ({new FileInfo(o.OutFile).Length.ToString(Inv)} bytes, {sw.Elapsed.TotalSeconds.ToString("F0", Inv)} s, peak memory {(Process.GetCurrentProcess().PeakWorkingSet64 >> 20).ToString(Inv)} MB)");
        if (texts is { Down: true })
        {
            log.WriteLine($"npc-areas: THE MODEL STOPPED ANSWERING, the texts are incomplete ({records.Count(r => r.Description.Length == 0)} areas without one): run again with the same --npc-texts cache to finish them");
            return 3;
        }
        return 0;
    }

    private static string Spread(List<double> v)
    {
        v.Sort();
        double median = v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
        return string.Create(Inv, $"{v[0]:0.000}/{median:0.000}/{v[^1]:0.000}");
    }

    /// <summary>The sources of sources.tsv, plus the three the stage names itself when the folder does not; the years the hectare figures carry.</summary>
    private static List<NpcSource> SourceRows(NpcAreaInputs data, int gwrYear, out int popYear, out int jobsYear)
    {
        var rows = data.Sources.ToList();
        void Ensure(string id, string title, int year) { if (rows.All(r => r.Id != id)) rows.Add(new NpcSource(id, title, year, "OPEN-BY", "https://www.housing-stat.ch")); }
        Ensure(NpcAreaFigures.SourceGwr, "Federal Register of Buildings and Dwellings (GWR)", gwrYear);
        Ensure(NpcAreaFigures.SourcePop, "BFS STATPOP hectare data", 0);
        Ensure(NpcAreaFigures.SourceJobs, "BFS STATENT hectare data", 0);
        popYear = rows.First(r => r.Id == NpcAreaFigures.SourcePop).Year;
        jobsYear = rows.First(r => r.Id == NpcAreaFigures.SourceJobs).Year;
        return rows;
    }

    private static readonly HashSet<PoiKind> Landmarks = new() { PoiKind.Peak, PoiKind.Pass, PoiKind.Waterfall, PoiKind.Lake, PoiKind.LookoutTower,
        PoiKind.Church, PoiKind.Castle, PoiKind.Dam, PoiKind.RailStation };

    private readonly record struct Place(PoiKind Kind, string Id, string Name);

    /// <summary>Per area, the landmarks of pois.bin in or at its cells: a lake within 500 m, anything else within a cell; a church only when the source names it.</summary>
    private static List<Place>[] Places(string? poisFile, Dictionary<long, int> cellOwner, int areas)
    {
        var found = Enumerable.Range(0, areas).Select(_ => new List<Place>()).ToArray();
        if (poisFile == null || !File.Exists(poisFile)) return found;
        foreach (var poi in PoiFile.Decode(File.ReadAllBytes(poisFile)).Pois)
        {
            if (!Landmarks.Contains(poi.Kind) || poi.Name.Length == 0 || poi.Kind == PoiKind.Church && (poi.Flags & PoiFlags.Named) == 0) continue;
            bool lake = poi.Kind == PoiKind.Lake;
            if (lake && RingArea(poi.Outline) < LakeM2) continue;
            // the timetable writes a tram or bus stop "Zürich, Bellevue" and a railway station "Zürich HB"
            if (poi.Kind == PoiKind.RailStation && poi.Name.Contains(',')) continue;
            var points = new List<(double, double)>();
            if (lake && poi.Outline is { Length: >= 2 } ring) for (int i = 0; i + 1 < ring.Length; i += 2) points.Add((ring[i], ring[i + 1]));
            else points.Add((poi.E, poi.N));
            var seen = new HashSet<long>();
            var owners = new SortedSet<int>();
            foreach (var (e, n) in points)
            {
                var (lat, lon) = SwissGeodesy.ToLatLon(e, n);
                int row = NpcAreaCells.Row(lat), col = NpcAreaCells.Col(lon);
                if (seen.Add(NpcAreaCells.Key(row, col)) && Nearest(cellOwner, row, col, lake ? 5 : 1, lake ? 4 : 1) is { } a && a >= 0) owners.Add(a);
            }
            foreach (int a in owners) found[a].Add(new Place(poi.Kind, poi.Id, poi.Name));
        }
        return found;
    }

    private static double RingArea(double[]? ring)
    {
        double a = 0;
        for (int i = 0, j = (ring?.Length ?? 0) - 2; i + 1 < (ring?.Length ?? 0); j = i, i += 2) a += ring![j] * ring[i + 1] - ring[i] * ring[j + 1];
        return Math.Abs(a) / 2;
    }

    private static int? Nearest(Dictionary<long, int> cellOwner, int row, int col, int rows, int cols)
    {
        int? best = null;
        double bestD = double.MaxValue;
        for (int dr = -rows; dr <= rows; dr++)
            for (int dc = -cols; dc <= cols; dc++)
            {
                if (!cellOwner.TryGetValue(NpcAreaCells.Key(row + dr, col + dc), out int owner)) continue;
                double d = dr * dr * 111.0 * 111 + dc * dc * 114.0 * 114;
                if (d < bestD || d == bestD && owner < best) { bestD = d; best = owner; }
            }
        return best;
    }
}
