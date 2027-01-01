using System.Globalization;
using UnitSport.Map;
using UnitSport.Map.Engines;
using UnitSport.Tools.Preprocessor;

namespace UnitSport.Tools.Engine;

/// <summary>
/// <c>TerrainEngine plan|build|engines|list|clean</c> (#3565), what <c>tools/terrain.sh</c> calls: one region, one engine, into a folder of its own.
/// Exit codes: 0 done, 1 failed, 2 bad arguments, 3 refused by a safety check. Notes: docs/notes/tools/terrain-engines.md.
/// </summary>
public static class EngineCommand
{
    private const string Help = """
        tools/terrain.sh plan   REGION --engine classic|realistic   what would run, and what is reused
        tools/terrain.sh build  REGION --engine classic|realistic   build it into a folder of its own
        tools/terrain.sh engines                                    the engines, their passes and options
        tools/terrain.sh list                                       the regions built
        tools/terrain.sh clean NAME                                 delete one of them

        REGION   --town NAME [--radius KM] | --bbox E0,N0,E1,N1 (LV95 metres, whole km) | --tiles-file FILE
        --set pass.option=value   change one option (several times)    --jobs N    --no-cache    --max-km2 N (400)
        --data DIR      the country-wide sources (only read; default: terrain_location.json, else ressources/data)
        --source DIR    this region's own swiss_chunks and buildings3d, when they are not in --data
        --surface DIR   swissSURFACE3D raster tiles (default DATA/swisssurface3d-raster); --download fetches the missing ones
        --out DIR       where the regions go (default terrain_regions/)    --name NAME    --yes (no question)
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] is "--help" or "-h" or "help") { Console.WriteLine(Help); return 0; }
            return await Run(EngineArgs.Parse(args));
        }
        catch (BadArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
        catch (RefusedException e) { Console.Error.WriteLine("refused: " + e.Message); return 3; }
        catch (OperationCanceledException) { Console.Error.WriteLine("stopped: the published region is as it was"); return 1; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException) { Console.Error.WriteLine("failed: " + SafePaths.Clean(e.Message)); return 1; }
    }

    private static async Task<int> Run(EngineArgs a)
    {
        var paths = Paths.Find(a["--data"]);
        string root = Path.GetFullPath(a["--out"] ?? Path.Combine(paths.RepoRoot, "terrain_regions"));
        switch (a.Command)
        {
            case "engines":
                foreach (var e in TerrainEngine.BuiltIn.Select(TerrainEngine.Load))
                {
                    Console.WriteLine($"{e.Name}: {e.Summary}");
                    foreach (var r in e.Runs)
                    {
                        Console.WriteLine($"  {r.Pass.Id,-13} {r.Pass.Help}");
                        foreach (var o in r.Pass.Options) Console.WriteLine($"    --set {r.Pass.Id}.{o.Name}={r.Options[o.Name]}   {o.Help}" + (o.Words == null ? string.Create(CultureInfo.InvariantCulture, $" ({o.Min} to {o.Max})") : ""));
                    }
                }
                return 0;
            case "list":
                foreach (var (n, e, built, s) in RegionBuild.List(root)) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{n,-32} {e,-10} {built}  {s:F0} s"));
                return 0;
            case "clean":
                if (a.Target == null) throw new BadArgumentException("clean NAME");
                if (!Directory.Exists(SafePaths.Under(root, a.Target))) throw new BadArgumentException($"no region {a.Target} in {root}");
                if (!Agreed(a, $"Delete {Path.Combine(root, a.Target)}?")) return 3;
                RegionBuild.Clean(root, a.Target);
                Console.WriteLine($"deleted {a.Target}");
                return 0;
        }

        var engine = TerrainEngine.Load(a["--engine"] ?? throw new BadArgumentException($"--engine is one of {string.Join(", ", TerrainEngine.BuiltIn)}"));
        foreach (var s in a.Set) engine = engine.With(s);
        var country = CountryData.LoadPreferringFile(paths.CountryFile);
        var (box, name) = a.Region(t => country.Search(t, 1).FirstOrDefault() is { } hit ? (hit.Name, hit.E, hit.N) : null);
        int maxKm2 = a.Int("--max-km2", RegionBuild.MaxKm2, 1, 50_000);
        RegionBuild.CheckBox(box, maxKm2);
        name = SafePaths.Name(a["--name"] ?? $"{name}-{engine.Name}");

        string surface = a["--surface"] ?? Path.Combine(paths.Data, "swisssurface3d-raster");
        if (engine.NeedsSurface) await Surface(a, surface, box);
        var build = new RegionBuild(root, name, engine, box, Find(paths, a, country, box, engine.NeedsSurface ? surface : null), a.Int("--jobs", Math.Clamp(Environment.ProcessorCount / 2, 1, 16), 1, 64),
            EngineTool.Host(paths.RepoRoot, Console.WriteLine), !a.Has("--no-cache"), maxKm2);
        var plan = build.Plan();
        int reused = plan.FindLastIndex(p => p.Cached);
        Console.WriteLine($"{name}: {engine.Name}, {box.E0},{box.N0},{box.E1},{box.N1} ({build.Km2} km2) -> {Path.Combine(root, name)}");
        for (int i = 0; i < plan.Count; i++)
            Console.WriteLine($"  {plan[i].Run.Pass.Id,-13} {(i <= reused ? "reused" : "run   ")} {string.Join(' ', plan[i].Run.Options.Select(o => $"{o.Key}={o.Value}"))}".TrimEnd());
        if (a.Command == "plan") return 0;
        build.CheckMachine();
        if (!Agreed(a, $"Build {name}?" + (Directory.Exists(Path.Combine(root, name)) ? " It replaces the region of that name once it is finished." : ""))) return 3;
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler onStop = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += onStop;
        try
        {
            int code = await build.RunAsync(stop.Token);
            if (code == 0) Console.WriteLine($"play it: <godot> --path . -- --leaves \"{Path.Combine(root, name, "region")}\"");
            return code;
        }
        finally { Console.CancelKeyPress -= onStop; }
    }

    private static bool Agreed(EngineArgs a, string question)
    {
        if (a.Has("--yes")) return true;
        if (Console.IsInputRedirected) { Console.Error.WriteLine($"{question} Nobody to ask: add --yes"); return false; }
        Console.Write(question + " [y/N] ");
        return Console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes";
    }

    /// <summary>The surface tiles of the box and its ring: what is missing is named, and fetched only with --download and a yes.</summary>
    private static async Task Surface(EngineArgs a, string dir, (int E0, int N0, int E1, int N1) box)
    {
        var km = (box.E0 / 1000 - 1, box.N0 / 1000 - 1, box.E1 / 1000, box.N1 / 1000);
        var have = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.tif").Select(f => Path.GetFileName(f)!).ToHashSet() : [];
        bool Has(int e, int n) => have.Any(f => f.Contains($"_{e}-{n}_0.5_", StringComparison.Ordinal));
        int missing = 0;
        for (int e = km.Item1; e <= km.Item3; e++)
            for (int n = km.Item2; n <= km.Item4; n++)
                if (!Has(e, n)) missing++;
        if (missing == 0) return;
        if (!a.Has("--download"))
        {
            if (have.Count == 0) throw new BadArgumentException($"no swissSURFACE3D tiles in {dir}: add --download (about {missing * 15} MB from {SurfaceDownload.HostName}), or --surface DIR");
            Console.WriteLine($"{missing} surface tiles of the region are missing: the classic cover and trees stay there (--download fetches them)");
            return;
        }
        using var d = new SurfaceDownload();
        var items = (await d.FindAsync(km, CancellationToken.None)).Where(i => !Has(i.E, i.N)).ToList();
        if (items.Count == 0) { Console.WriteLine($"the catalogue has none of the {missing} missing surface tiles"); return; }
        if (!Agreed(a, $"Download {items.Count} swissSURFACE3D tiles (about {items.Count * 15} MB) from {SurfaceDownload.HostName} into {dir}?")) throw new RefusedException("the download was not agreed to");
        await d.FetchAsync(dir, items, Console.WriteLine, CancellationToken.None);
    }

    private static Sources Find(Paths p, EngineArgs a, CountryData country, (int E0, int N0, int E1, int N1) box, string? surface)
    {
        string own = a["--source"] is { } s ? Path.GetFullPath(s) : p.Data;
        string alti = Path.Combine(own, "swiss_chunks"), sheets = Path.Combine(own, "buildings3d");
        if (!Directory.Exists(alti)) throw new BadArgumentException($"no swissALTI3D tiles: {alti}");
        string Need(string? file, string what) => file != null && File.Exists(file) ? file : throw new BadArgumentException($"no {what} in {p.Data} (tools/MapSetup fetches it)");
        // the sheets that touch the box and its ring, each at its newest flight; else the country's one GeoPackage
        var buildings = new List<string>();
        if (Directory.Exists(sheets))
        {
            foreach (var sheet in country.Sheets.Where(b => b.MinE < box.E1 + 1000 && b.MaxE > box.E0 - 1000 && b.MinN < box.N1 + 1000 && b.MaxN > box.N0 - 1000))
                if (SwissStacUtil.NewestSheetFile(Directory.EnumerateFiles(sheets, $"swissbuildings3d_3_0_*_{sheet.Key}_*.gdb.zip")) is { } zip) buildings.Add(zip);
            buildings.Sort(StringComparer.Ordinal);
            if (buildings.Count == 0 && Path.Combine(sheets, "buildings_ch.gpkg") is var country3D && File.Exists(country3D)) buildings.Add(country3D);
        }
        if (buildings.Count == 0) throw new BadArgumentException($"no swissBUILDINGS3D sheet of this region in {sheets}");
        if ((a["--cadastre"] == null) != (a["--canton"] == null)) throw new BadArgumentException("--cadastre FILE and --canton XX go together");
        if (a["--cadastre"] is { } c && !File.Exists(c)) throw new BadArgumentException("--cadastre: no such file");
        if (a["--canton"] is { } canton && !CantonPolicy.TryAllow(canton, out var why)) throw new RefusedException(why);
        if (a["--cadastre"] != null && surface == null) throw new BadArgumentException("--cadastre is read by the realistic engine");
        return new Sources(Need(p.TlmGpkg, "swissTLM3D"), Need(p.GwrSqlite, "register of buildings"), Need(p.OsmPbf, "OpenStreetMap extract"), alti, buildings,
            File.Exists(p.RouteKeys) ? p.RouteKeys : null, Directory.Exists(p.BathyDir) ? p.BathyDir : null, Directory.Exists(p.LwbDir) ? p.LwbDir : null, surface == null ? null : Path.GetFullPath(surface),
            a["--cadastre"] is { } f ? Path.GetFullPath(f) : null, a["--canton"]);
    }
}
