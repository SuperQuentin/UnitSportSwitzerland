using System.Globalization;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// <code>--cadastre-check FILE --canton XX [--cube-box minE,minN,maxE,maxN]</code>
/// What the reader makes of a cadastral GeoPackage: areas per class and what is skipped. Writes nothing (#3565).
/// </summary>
public static class CadastreCheck
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cadastre-check");

    public static int Run(IReadOnlyList<string> args)
    {
        string? file = null, canton = null;
        double[] box = { CadastreGeometry.MinE, CadastreGeometry.MinN, CadastreGeometry.MaxE, CadastreGeometry.MaxN };
        for (int i = 0; i < args.Count; i += 2)
        {
            string? value = i + 1 < args.Count && !args[i + 1].StartsWith('-') ? args[i + 1] : null;
            switch (args[i])
            {
                case "--cadastre-check" when value != null: file = value; break;
                case "--canton" when value != null: canton = value; break;
                case "--cube-box" when value != null:
                    var parts = value.Split(',');
                    if (parts.Length != 4) return Usage();
                    for (int k = 0; k < 4; k++)
                        if (!double.TryParse(parts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out box[k]) || !double.IsFinite(box[k]))
                            return Usage();
                    if (box[0] >= box[2] || box[1] >= box[3]) return Usage();
                    break;
                default: return Usage();
            }
        }
        if (file == null || canton == null) return Usage();

        try
        {
            var cover = new CadastreGeoPackage(file, canton);
            foreach (var _ in cover.AreasIn(box[0], box[1], box[2], box[3])) { }
            var report = cover.Report;
            Console.WriteLine(cover.Attribution);
            Console.WriteLine(CantonPolicy.RedistributionReminder);
            foreach (var (cls, count) in report.Areas.OrderBy(a => a.Key))
                Console.WriteLine($"  {cls}: {count}");
            Console.WriteLine($"areas {report.Areas.Values.Sum()}; skipped: buildings {report.Buildings}, water {report.Water}, " +
                $"no class {report.NoClass}, bad geometry {report.BadGeometry}, oversized {report.Oversized}, " +
                $"unknown class {report.Unknown.Values.Sum()}");
            foreach (var (value, count) in report.Unknown.OrderByDescending(u => u.Value))
                Console.WriteLine($"  unknown \"{value}\": {count}");
            return 0;
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine($"cadastre refused: {ex.Message}");
            return 3;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            Console.Error.WriteLine($"cadastre: {CadastreClasses.Sanitise(ex.Message)}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("--cadastre-check FILE --canton XX [--cube-box minE,minN,maxE,maxN (LV95 m)]");
        return 2;
    }
}
