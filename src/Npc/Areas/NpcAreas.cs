using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Npc.Areas;

// Plain C#, no Godot: linked into the unit tests.

/// <summary>A figure of an area and how coarse its source was (<see cref="NpcFigureLevel"/>): never an average, never a guess.</summary>
public readonly record struct NpcAreaFigure(double Value, NpcFigureLevel Level, int Year, string Source);

/// <summary>One neighbourhood or locality (#2346): what its people can talk about, from the official figures. Read-only.</summary>
public sealed class NpcArea
{
    private readonly string[] _tags, _keys;
    private readonly NpcAreaFigure[] _figures;

    public string Id { get; }
    public NpcAreaKind Kind { get; }
    public string Name { get; }
    public string Municipality { get; }
    public int Bfs { get; }
    public string Canton { get; }
    public double Lat { get; }
    public double Lon { get; }
    public string Description { get; }
    public IReadOnlyList<string> Places { get; }
    public IReadOnlyList<string> Tags => _tags;

    public NpcArea(NpcAreaRecord r)
    {
        Id = r.Id; Kind = r.Kind; Name = r.Name; Municipality = r.Municipality; Bfs = r.Bfs; Canton = r.Canton; Lat = r.Lat; Lon = r.Lon;
        Description = r.Description;
        Places = r.Places;
        _tags = r.Tags.OrderBy(t => t, StringComparer.Ordinal).ToArray();
        var sorted = r.Figures.OrderBy(f => f.Key, StringComparer.Ordinal).ToArray();
        _keys = sorted.Select(f => f.Key).ToArray();
        _figures = sorted.Select(f => new NpcAreaFigure(f.Value, f.Level, f.Year, f.Source)).ToArray();
    }

    public bool Has(string tag) => Array.BinarySearch(_tags, tag, StringComparer.Ordinal) >= 0;

    /// <summary>The finest published figure under a key (<c>population</c>, <c>share_65_plus</c>, <c>offences_per_1000</c>...), or null.</summary>
    public NpcAreaFigure? Figure(string key)
    {
        int i = Array.BinarySearch(_keys, key, StringComparer.Ordinal);
        return i >= 0 ? _figures[i] : null;
    }
}

/// <summary>
/// Every area of the build, found by Earth position (#2346): latitude and longitude cells of <see cref="NpcAreaCells"/>, each owned by the
/// area with most buildings in it, so it carries over to the round world as is. The same on the server and every client without a byte
/// sent, from the embedded <c>npc_areas.tsv.gz</c>. <see cref="At"/> allocates nothing.
/// </summary>
public sealed class NpcAreaCatalogue
{
    public const string ResourceName = "npc_areas.tsv.gz";
    /// <summary>A place outside every cell takes the area of the nearest cell within this many cells' reach (about a kilometre).</summary>
    private const int NearCells = 9;
    private const double RowM = 111.0, ColM = 114.0, NearM = 1000.0;

    private readonly NpcArea[] _all;
    private readonly Dictionary<long, int> _cells = new();
    private readonly Dictionary<string, NpcArea> _byId = new(StringComparer.Ordinal);

    public static NpcAreaCatalogue Empty { get; } = new(new NpcAreaFile("", Array.Empty<NpcSource>(), Array.Empty<NpcAreaRecord>()));

    public IReadOnlyList<NpcArea> All => _all;
    public int Count => _all.Length;

    public NpcAreaCatalogue(NpcAreaFile file)
    {
        _all = file.Areas.OrderBy(a => a.Id, StringComparer.Ordinal).Select(a => new NpcArea(a)).ToArray();
        var records = file.Areas.OrderBy(a => a.Id, StringComparer.Ordinal).ToArray();
        for (int i = 0; i < _all.Length; i++)
        {
            _byId[_all[i].Id] = _all[i];
            foreach (var run in records[i].Cells)
                for (int c = 0; c < run.Count; c++) _cells[NpcAreaCells.Key(run.Row, run.Col0 + c)] = i;
        }
    }

    public NpcArea? Resolve(string id) => id != null && _byId.TryGetValue(id, out var a) ? a : null;

    /// <summary>The area of the cell holding the place, else of the nearest cell within about a kilometre, else null (the open country).</summary>
    public NpcArea? At(GlobalPos at)
    {
        if (at.Body != BodyId.Earth || _all.Length == 0) return null;
        var g = at.Geodetic;
        int row = NpcAreaCells.Row(g.LatDeg), col = NpcAreaCells.Col(g.LonDeg);
        if (_cells.TryGetValue(NpcAreaCells.Key(row, col), out int own)) return _all[own];
        int best = -1;
        double bestD = double.MaxValue;
        for (int ring = 1; ring <= NearCells; ring++)
        {
            for (int dRow = -ring; dRow <= ring; dRow++)
                for (int dCol = -ring; dCol <= ring; dCol += Math.Abs(dRow) == ring ? 1 : 2 * ring)
                {
                    if (!_cells.TryGetValue(NpcAreaCells.Key(row + dRow, col + dCol), out int owner)) continue;
                    double d = dRow * dRow * RowM * RowM + dCol * dCol * ColM * ColM;
                    if (d < bestD || d == bestD && owner < best) { bestD = d; best = owner; }
                }
            if (best >= 0 && bestD <= (double)ring * RowM * ring * RowM) break;
        }
        return best >= 0 && bestD <= NearM * NearM ? _all[best] : null;
    }

    /// <summary>The embedded list, empty when the build has none (a data step, not a code one).</summary>
    public static NpcAreaCatalogue FromEmbedded(System.Reflection.Assembly assembly)
    {
        using var s = assembly.GetManifestResourceStream(ResourceName);
        return s == null ? Empty : new NpcAreaCatalogue(NpcAreaFormat.Read(s));
    }

    /// <summary>
    /// The fixture set: three areas side by side round the fixture start, a city quarter with an old town and a station, a village
    /// with farms and a lakeside one, each with the cells of a 150 m block, so a probe finds one under the player.
    /// </summary>
    public static NpcAreaCatalogue Fixture(double startE = PoiCatalogue.FixtureE, double startN = PoiCatalogue.FixtureN)
    {
        var (lat, lon) = SwissGeodesy.ToLatLon(startE, startN);
        int row = NpcAreaCells.Row(lat), col = NpcAreaCells.Col(lon);
        NpcAreaRecord Make(string id, NpcAreaKind kind, string name, int dCol, string[] tags, string[] places, string text, params NpcFigure[] figures) =>
            new(id, kind, name, "Fixture Town", 0, "VS", row * NpcAreaCells.RowDeg, (col + dCol) * NpcAreaCells.ColDeg, tags, places, text, figures,
                new[] { new NpcCellRun(row - 1, col + dCol, 3), new NpcCellRun(row, col + dCol, 3), new NpcCellRun(row + 1, col + dCol, 3) });
        NpcFigure F(string key, double v, NpcFigureLevel level = NpcFigureLevel.Area) => new(key, v, 2024, "fixture", level);
        return new NpcAreaCatalogue(new NpcAreaFile("fixture", new[] { new NpcSource("fixture", "Fixture figures", 2024, "none", "") }, new[]
        {
            Make("q:0001", NpcAreaKind.Quarter, "Fixture Old Town", -3, new[] { "city", "lively", "old_town", "station" }, new[] { "Fixture Station" },
                "A lively old town round the station.", F("population", 4200), F("density_per_ha", 140), F("share_65_plus", 0.18)),
            Make("l:0:fixture-meadows", NpcAreaKind.Locality, "Fixture Meadows", 0, new[] { "farming", "quiet", "village" }, new[] { "Fixture Church" },
                "A quiet village among farms.", F("population", 640), F("density_per_ha", 12), F("share_65_plus", 0.24, NpcFigureLevel.Municipality)),
            Make("l:0:fixture-shore", NpcAreaKind.Locality, "Fixture Shore", 3, new[] { "lakeside", "tourism" }, new[] { "Fixture Lake" },
                "Visitors come to the lake shore.", F("population", 310), F("density_per_ha", 30)),
        }));
    }
}
