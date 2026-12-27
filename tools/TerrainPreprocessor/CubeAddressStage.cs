using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The entrances' addresses on work frames (#2707, docs/notes/terrain/street-signs.md): the register's entrances as the LV95
/// build reads them (<see cref="AddressStage"/>), each written into every core leaf it lies on or within
/// <see cref="LeafAddresses.MarginM"/> of, its point in the leaf's anchor frame on the leaf's ground:
/// <see cref="LeafKind.Addresses"/>. Touches no other section; runs on any region with heights, in any order. Reruns give the
/// same bytes.
///
/// <code>--cube-addresses --cube-out REGION --gwr data.sqlite [--cube-box minE,minN,maxE,maxN]</code>
/// </summary>
public static class CubeAddressStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-addresses");

    public static int Run(IReadOnlyList<string> args)
    {
        string? region = null, gwr = null;
        (double MinE, double MinN, double MaxE, double MaxN)? box = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-addresses": break;
                case "--cube-out": region = args[++i]; break;
                case "--gwr": gwr = args[++i]; break;
                case "--cube-box":
                    var v = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (v.Length != 4) { Console.Error.WriteLine("--cube-box minE,minN,maxE,maxN (LV95 m)"); return 2; }
                    box = (v[0], v[1], v[2], v[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-addresses: unknown option {args[i]}"); return 2;
            }
        }
        if (region == null || gwr == null || !File.Exists(gwr)) { Console.Error.WriteLine("--cube-addresses needs --cube-out REGION and --gwr data.sqlite"); return 2; }

        var clock = Stopwatch.StartNew();
        var heights = new RegionHeights(region);
        var wanted = heights.Leaves.Where(k => box is not { } b || CubeFrames.InBox(k, b)).ToList();
        if (wanted.Count == 0) { Console.Error.WriteLine($"--cube-addresses: no leaf with heights in {region}"); return 2; }
        var driver = new FrameDriver(wanted, 0, heights.SeaLevel, heights.FrameLevel);
        var writer = new LeafWriter(region, driver.FrameLevel, [LeafKind.Addresses]);
        long copies = 0, bytes = 0;
        int filled = 0;
        foreach (var plan in driver.Frames)
        {
            var ground = new FrameGround(plan.Frame, heights.Read, driver.LeafLevel);
            var (e0, n0, e1, n1) = plan.QueryBox(Lv95Source.Instance);
            const double m = LeafAddresses.MarginM;
            var rows = AddressStage.Read(gwr, e0 - m, n0 - m, e1 + m, n1 + m)
                .Select(r => (Row: r, At: CubeFrames.FromLv95(plan.Frame, ground, r.E, r.N))).ToList();
            var sections = new Dictionary<CubeKey, List<LeafSection>>();
            foreach (var key in plan.Core)
            {
                var t = plan.Transform(key);
                var (x0, y0, x1, y1) = CubeFrames.PlaneBox(t, m);
                var here = new List<(uint, string, string, float, float, ushort, ushort)>();
                foreach (var (row, (x, y)) in rows)
                {
                    if (x < x0 || x > x1 || y < y0 || y > y1) continue;
                    var (lx, _, lz) = t.PlaneToLocal(x, y, ground.Sample(x, y) ?? 0);
                    here.Add((row.Egid, row.Number, row.Street, (float)lx, (float)lz, row.Year, row.Class));
                }
                sections[key] = here.Count == 0 ? [] : [LeafAddresses.Encode(AddressStage.Build(default, here))];
                copies += here.Count;
                if (here.Count > 0) { filled++; bytes += sections[key][0].Payload.Length; }
            }
            writer.WriteFrame(plan, sections);
            heights.Reload(plan.Cell);
        }
        var manifestPath = Path.Combine(region, CubeManifest.FileName);
        var sources = File.Exists(manifestPath) ? CubeManifest.FromJson(File.ReadAllText(manifestPath)).Sources : new List<string>();
        const string source = "addresses: federal register of buildings and dwellings (GWR), Federal Statistical Office";
        if (!sources.Contains(source)) sources.Add(source);
        LeafWriter.WriteManifest(region, driver.LeafLevel, driver.FrameLevel, sources);
        Console.WriteLine($"cube addresses: {copies:N0} entrances in {filled:N0} of {wanted.Count:N0} leaves, {bytes / 1024.0:N0} KB, {clock.Elapsed.TotalSeconds:F0} s");
        return 0;
    }
}
