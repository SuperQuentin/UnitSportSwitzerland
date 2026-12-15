using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace UnitSport.Terrain.Format;

public enum NpcAreaKind : byte { Quarter = 1, Locality = 2 }

/// <summary>Where a figure was published, finest first: the area itself down to the whole country.</summary>
public enum NpcFigureLevel : byte { Area = 0, District = 1, Municipality = 2, Canton = 3, Country = 4 }

/// <summary>
/// The tags an area can carry (#2346). Rules and thresholds: <c>NpcAreaRules</c>. There is no tag for low income, low education
/// or nationality, on purpose: figures drive topics and mood, never a person's traits.
/// </summary>
public static class NpcAreaTags
{
    public const string City = "city", Village = "village", Hamlet = "hamlet", Quiet = "quiet", Lively = "lively", OldTown = "old_town",
        OldHouses = "old_houses", NewHomes = "new_homes", Houses = "houses", Apartments = "apartments", Farming = "farming",
        Tourism = "tourism", Industrial = "industrial", Offices = "offices", Student = "student", Families = "families",
        Elderly = "elderly", SingleHouseholds = "single_households", Settled = "settled", Newcomers = "newcomers",
        HomesScarce = "homes_scarce", RentsRising = "rents_rising", Costly = "costly", Safe = "safe", SafetyTopic = "safety_topic",
        Lakeside = "lakeside", Station = "station";

    public static readonly string[] All =
    {
        City, Village, Hamlet, Quiet, Lively, OldTown, OldHouses, NewHomes, Houses, Apartments, Farming, Tourism, Industrial, Offices,
        Student, Families, Elderly, SingleHouseholds, Settled, Newcomers, HomesScarce, RentsRising, Costly, Safe, SafetyTopic, Lakeside, Station,
    };
}

public sealed record NpcSource(string Id, string Title, int Year, string Licence, string Url);

/// <summary>One published figure of an area: <see cref="Level"/> says how coarse the source was.</summary>
public sealed record NpcFigure(string Key, double Value, int Year, string Source, NpcFigureLevel Level);

/// <summary>Columns <see cref="Col0"/> .. <see cref="Col0"/> + <see cref="Count"/> - 1 of a cell row (<see cref="NpcAreaCells"/>).</summary>
public sealed record NpcCellRun(int Row, int Col0, int Count);

public sealed record NpcAreaRecord(string Id, NpcAreaKind Kind, string Name, string Municipality, int Bfs, string Canton, double Lat, double Lon,
    string[] Tags, string[] Places, string Description, NpcFigure[] Figures, NpcCellRun[] Cells);

public sealed record NpcAreaFile(string Source, NpcSource[] Sources, NpcAreaRecord[] Areas);

/// <summary>The lookup grid: latitude and longitude cells (an Earth grid, not LV95: <c>docs/notes/general/working-during-g2.md</c>).</summary>
public static class NpcAreaCells
{
    public const double RowDeg = 0.001, ColDeg = 0.0015;

    public static int Row(double latDeg) => (int)Math.Floor(latDeg / RowDeg);
    public static int Col(double lonDeg) => (int)Math.Floor(lonDeg / ColDeg);
    public static long Key(int row, int col) => (long)row << 32 | (uint)col;
}

/// <summary>
/// <c>npc_areas.tsv.gz</c> (#2346), written by <c>TerrainPreprocessor --npc-areas</c> and embedded in the game: the neighbourhoods
/// and localities with their tags, places, figures and descriptions. Line 1 is <c># npc_areas v1 &lt;source&gt;</c>, then rows told apart
/// by the first column, each kind sorted: <c>S id title year licence url</c>, <c>A id kind name municipality bfs canton lat lon tags(space
/// separated) places(;) description</c>, <c>F area key value year source level</c> and <c>C area row col0 count</c>, where an area is its
/// index among the A rows. The same rows give the same bytes.
/// </summary>
public static class NpcAreaFormat
{
    public const string Header = "# npc_areas v1";

    public static void Write(Stream stream, NpcAreaFile file)
    {
        using var gz = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var w = new StreamWriter(gz, new UTF8Encoding(false)) { NewLine = "\n" };
        var inv = CultureInfo.InvariantCulture;
        var areas = file.Areas.OrderBy(a => a.Id, StringComparer.Ordinal).ToArray();
        w.WriteLine($"{Header} {Clean(file.Source)}");
        foreach (var s in file.Sources.OrderBy(s => s.Id, StringComparer.Ordinal))
            w.WriteLine(string.Join('\t', "S", Clean(s.Id), Clean(s.Title), s.Year.ToString(inv), Clean(s.Licence), Clean(s.Url)));
        foreach (var a in areas)
            w.WriteLine(string.Join('\t', "A", Clean(a.Id), a.Kind.ToString(), Clean(a.Name), Clean(a.Municipality), a.Bfs.ToString(inv), Clean(a.Canton),
                a.Lat.ToString("F6", inv), a.Lon.ToString("F6", inv), string.Join(' ', a.Tags.Distinct().OrderBy(t => t, StringComparer.Ordinal)),
                string.Join(';', a.Places.Select(p => Clean(p).Replace(';', ','))), Clean(a.Description)));
        for (int i = 0; i < areas.Length; i++)
            foreach (var f in areas[i].Figures.OrderBy(f => f.Key, StringComparer.Ordinal))
                w.WriteLine(string.Join('\t', "F", i.ToString(inv), Clean(f.Key), f.Value.ToString("0.####", inv), f.Year.ToString(inv), Clean(f.Source), f.Level.ToString()));
        for (int i = 0; i < areas.Length; i++)
            foreach (var c in areas[i].Cells.OrderBy(c => c.Row).ThenBy(c => c.Col0))
                w.WriteLine(string.Join('\t', "C", i.ToString(inv), c.Row.ToString(inv), c.Col0.ToString(inv), c.Count.ToString(inv)));
    }

    public static NpcAreaFile Read(Stream stream)
    {
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        var inv = CultureInfo.InvariantCulture;
        string? line = r.ReadLine();
        if (line == null || line != Header && !line.StartsWith(Header + " ", StringComparison.Ordinal)) throw new InvalidDataException("not an npc_areas v1 file");
        string source = line.Length > Header.Length ? line[(Header.Length + 1)..] : "";
        var sources = new List<NpcSource>();
        var heads = new List<string[]>();
        var figures = new List<(int Area, NpcFigure F)>();
        var cells = new List<(int Area, NpcCellRun C)>();
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var c = line.Split('\t');
            int need = c[0] switch { "S" => 6, "A" => 12, "F" => 7, "C" => 5, _ => 0 };
            if (c.Length < need) throw new InvalidDataException($"npc_areas: {c.Length} columns in \"{line}\"");
            switch (c[0])
            {
                case "S": sources.Add(new NpcSource(c[1], c[2], int.Parse(c[3], inv), c[4], c[5])); break;
                case "A": heads.Add(c); break;
                case "F":
                    if (!Enum.TryParse(c[6], out NpcFigureLevel level)) throw new InvalidDataException($"npc_areas: level {c[6]}");
                    figures.Add((int.Parse(c[1], inv), new NpcFigure(c[2], double.Parse(c[3], inv), int.Parse(c[4], inv), c[5], level)));
                    break;
                case "C": cells.Add((int.Parse(c[1], inv), new NpcCellRun(int.Parse(c[2], inv), int.Parse(c[3], inv), int.Parse(c[4], inv)))); break;
            }   // another row letter is a later version's: skipped
        }
        var figs = heads.Select(_ => new List<NpcFigure>()).ToArray();
        var runs = heads.Select(_ => new List<NpcCellRun>()).ToArray();
        foreach (var (a, f) in figures) figs[Index(a, heads.Count)].Add(f);
        foreach (var (a, run) in cells) runs[Index(a, heads.Count)].Add(run);
        var areas = new NpcAreaRecord[heads.Count];
        for (int i = 0; i < areas.Length; i++)
        {
            var c = heads[i];
            if (!Enum.TryParse(c[2], out NpcAreaKind kind)) throw new InvalidDataException($"npc_areas: kind {c[2]}");
            areas[i] = new NpcAreaRecord(c[1], kind, c[3], c[4], int.Parse(c[5], inv), c[6], double.Parse(c[7], inv), double.Parse(c[8], inv),
                c[9].Split(' ', StringSplitOptions.RemoveEmptyEntries), c[10].Split(';', StringSplitOptions.RemoveEmptyEntries), c[11],
                figs[i].ToArray(), runs[i].ToArray());
        }
        return new NpcAreaFile(source, sources.ToArray(), areas);
    }

    private static int Index(int area, int count) =>
        area >= 0 && area < count ? area : throw new InvalidDataException($"npc_areas: area {area} of {count}");

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
}
