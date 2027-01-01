using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UnitSport.Map.Engines;

/// <summary>Runs one pass in this process: the preprocessor, or a test's stand-in. Returns its exit code.</summary>
public delegate Task<int> PassRunner(IReadOnlyList<string> args, Action<string> log, CancellationToken ct);

/// <summary>What is known of the tool and the machine, so that a test can say it.</summary>
public sealed record BuildHost(PassRunner Run, string ToolBuild, Action<string> Say, Func<long> FreeMemory, Func<string, long> FreeDisk);

/// <summary>
/// Builds one region with one engine (#3565, docs/notes/tools/terrain-engines.md) below a root of its own:
///
/// <code>
/// root/NAME/region            the leaves (the game's --leaves), root/NAME/terrain_build.json what made them, root/NAME/logs
/// root/.staging/NAME          the build under way; NAME.old the build it replaces, until it is in place
/// root/.cache                 parsed heights, and the snapshots passes start from
/// </code>
///
/// The published folder changes once, by a rename, after the check passed. A failed or cancelled build leaves it as it was.
/// </summary>
public sealed class RegionBuild
{
    public const int MaxKm2 = 400, RingKm = 1;
    private const long MinFreeMemory = 2_500_000_000, DiskPerKm2 = 60_000_000, DiskSpare = 5_000_000_000, MaxSnapshots = 20_000_000_000;

    private readonly string _root, _name;
    private readonly TerrainEngine _engine;
    private readonly (int E0, int N0, int E1, int N1) _box;
    private readonly Sources _sources;
    private readonly int _jobs;
    private readonly BuildHost _host;
    private readonly bool _useCache;
    private readonly Dictionary<string, string> _prints = new();

    public RegionBuild(string root, string name, TerrainEngine engine, (int E0, int N0, int E1, int N1) boxM, Sources sources, int jobs, BuildHost host, bool useCache = true, int maxKm2 = MaxKm2)
    {
        _root = Path.GetFullPath(root);
        _name = SafePaths.Name(name);
        _engine = engine;
        _sources = sources;
        _jobs = jobs is >= 1 and <= 64 ? jobs : throw new BadArgumentException("--jobs is 1 to 64");
        _host = host;
        _useCache = useCache;
        _box = CheckBox(boxM, maxKm2);
        if (engine.NeedsSurface && sources.Surface == null) throw new BadArgumentException($"{engine.Name} needs swissSURFACE3D: --surface DIR (and --download to fetch the region's tiles into it)");
    }

    public int Km2 => (_box.E1 - _box.E0) / 1000 * ((_box.N1 - _box.N0) / 1000);

    public static (int E0, int N0, int E1, int N1) CheckBox((int E0, int N0, int E1, int N1) b, int maxKm2)
    {
        if (b.E0 % 1000 != 0 || b.N0 % 1000 != 0 || b.E1 % 1000 != 0 || b.N1 % 1000 != 0) throw new BadArgumentException("the box is in whole kilometres (LV95 metres ending in 000)");
        if (b.E0 < 2_480_000 || b.E1 > 2_840_000 || b.N0 < 1_070_000 || b.N1 > 1_300_000) throw new BadArgumentException("the box is outside Switzerland's LV95 range");
        if (b.E0 >= b.E1 || b.N0 >= b.N1) throw new BadArgumentException("the box is empty");
        long km2 = (long)((b.E1 - b.E0) / 1000) * ((b.N1 - b.N0) / 1000);
        if (km2 > maxKm2) throw new RefusedException($"{km2} km2 is more than {maxKm2}: pick a smaller region or raise --max-km2");
        return b;
    }

    private string Published => SafePaths.Under(_root, _name);
    private string Staging => SafePaths.Under(_root, ".staging", _name);
    private string Old => SafePaths.Under(_root, ".staging", _name + ".old");
    private string Cache => SafePaths.Under(_root, ".cache");
    private string Snapshot(string key) => SafePaths.Under(_root, ".cache", "snapshots", key);

    private PassContext Context(PassRun r) => new(Path.Combine(Staging, "region"), Path.Combine(Staging, "region_temp"),
        // the parsed heights are named by tile alone: another set of source files gets a folder of its own
        SafePaths.Under(_root, ".cache", "heights-" + Print(_sources.Alti)[..12]), _box, _jobs, _sources, r.Options);

    /// <summary>Each pass with its key: its arguments (our folders and the thread count left out), its sources, the tool, and the key before it.</summary>
    public List<(PassRun Run, string Key, bool Cached)> Plan()
    {
        var plan = new List<(PassRun, string, bool)>();
        string key = _host.ToolBuild;
        foreach (var r in _engine.Runs)
        {
            var c = Context(r);
            var text = new StringBuilder(key).Append('\n').Append(r.Pass.Id);
            var args = r.Pass.Args(c with { Region = "@region", Temp = "@temp", Cache = "@cache", Jobs = 1 });
            foreach (var a in args) text.Append('\n').Append(a.Length).Append(':').Append(a);
            foreach (var s in r.Pass.Reads(_sources))
                if (s != null) text.Append('\n').Append(Print(s));
            key = Hash(text.ToString());
            plan.Add((r, key, _useCache && r.Pass.Keep && Directory.Exists(Snapshot(key))));
        }
        return plan;
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant();

    /// <summary>A source's fingerprint: names, sizes and times, not contents (the country's heights are 40,000 files).</summary>
    private string Print(string source)
    {
        if (_prints.TryGetValue(source, out var have)) return have;
        var text = new StringBuilder();
        if (File.Exists(source)) Add(new FileInfo(source));
        else if (Directory.Exists(source))
            foreach (var f in new DirectoryInfo(source).EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.FullName, StringComparer.Ordinal)) Add(f);
        else throw new BadArgumentException($"source not found: {SafePaths.Clean(source)}");
        return _prints[source] = Hash(text.ToString());
        void Add(FileInfo f) => text.Append(f.Name).Append('|').Append(f.Length).Append('|').Append(f.LastWriteTimeUtc.Ticks).Append('\n');
    }

    public void CheckMachine()
    {
        long memory = _host.FreeMemory(), disk = _host.FreeDisk(_root), want = DiskSpare + Km2 * DiskPerKm2;
        if (memory < MinFreeMemory) throw new RefusedException(string.Create(CultureInfo.InvariantCulture, $"only {memory / 1e9:F1} GB of memory free, a build wants {MinFreeMemory / 1e9:F1}: close something and run it again"));
        if (disk < want) throw new RefusedException(string.Create(CultureInfo.InvariantCulture, $"only {disk / 1e9:F1} GB free on the disk of {_root}, this region wants {want / 1e9:F1}"));
        if (Directory.Exists(Published) && !File.Exists(Path.Combine(Published, SafePaths.Marker)))
            throw new RefusedException($"{Published} exists and was not made by this tool: pick another --name or --out");
    }

    public async Task<int> RunAsync(CancellationToken ct)
    {
        CheckMachine();
        Directory.CreateDirectory(SafePaths.Under(_root, ".staging"));
        using var gate = Lock();
        Recover();
        SafePaths.DeleteOwned(_root, Staging);
        Directory.CreateDirectory(Staging);
        File.WriteAllText(Path.Combine(Staging, SafePaths.Marker), "{}");
        string region = Path.Combine(Staging, "region"), temp = Path.Combine(Staging, "region_temp"), logs = Path.Combine(Staging, "logs");
        Directory.CreateDirectory(logs);

        var plan = Plan();
        int first = plan.FindLastIndex(p => p.Cached) + 1;
        var clock = Stopwatch.StartNew();
        if (first > 0)
        {
            var from = Snapshot(plan[first - 1].Key);
            SafePaths.Copy(Path.Combine(from, "region"), region);
            if (Directory.Exists(Path.Combine(from, "region_temp"))) SafePaths.Copy(Path.Combine(from, "region_temp"), temp);
            Directory.SetLastWriteTimeUtc(from, DateTime.UtcNow);
            _host.Say($"{first} of {plan.Count} passes reused, up to {plan[first - 1].Run.Pass.Id}");
        }
        Directory.CreateDirectory(region);
        Directory.CreateDirectory(temp);
        var seconds = new List<object>();
        for (int i = 0; i < plan.Count; i++)
        {
            var (run, key, _) = plan[i];
            if (i < first) { seconds.Add(new { pass = run.Pass.Id, reused = true, options = run.Options }); continue; }
            ct.ThrowIfCancellationRequested();
            var args = run.Pass.Args(Context(run));
            var t = Stopwatch.StartNew();
            _host.Say($"[{i + 1}/{plan.Count}] {run.Pass.Id}: {run.Pass.Help}");
            string logPath = Path.Combine(logs, $"{i + 1:00}-{run.Pass.Id}.log");
            int code;
            var tail = new Queue<string>();
            using (var log = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true })
            {
                log.WriteLine(SafePaths.Clean(string.Join(' ', args)));
                void Line(string l)
                {
                    lock (tail)
                    {
                        l = SafePaths.Clean(l);
                        log.WriteLine(l);
                        tail.Enqueue(l);
                        if (tail.Count > 5) tail.Dequeue();
                    }
                }
                try { code = await _host.Run(args, Line, ct); }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) { Line($"{e.GetType().Name}: {e.Message}"); code = 1; }
            }
            if (code != 0)
            {
                _host.Say($"{run.Pass.Id} failed ({code}); the published region is as it was. Log: {logPath}");
                foreach (var l in tail) _host.Say("  " + l);
                return 1;
            }
            _host.Say(string.Create(CultureInfo.InvariantCulture, $"    done in {t.Elapsed.TotalSeconds:F1} s"));
            seconds.Add(new { pass = run.Pass.Id, seconds = Math.Round(t.Elapsed.TotalSeconds, 1), options = run.Options });
            if (run.Pass.Keep && _useCache) Keep(key, region, temp);
        }
        File.WriteAllText(Path.Combine(Staging, SafePaths.Marker), JsonSerializer.Serialize(new
        {
            name = _name, engine = _engine.Name, box = new[] { _box.E0, _box.N0, _box.E1, _box.N1 }, built = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            tool = _host.ToolBuild, totalSeconds = Math.Round(clock.Elapsed.TotalSeconds, 1), passes = seconds,
            sources = new[] { _sources.Tlm, _sources.Gwr, _sources.OsmPbf, _sources.Alti, _sources.Surface, _sources.Cadastre }.Where(s => s != null).Select(Path.GetFileName),
            credit = "Federal Office of Topography swisstopo; OpenStreetMap contributors (ODbL)",
        }, new JsonSerializerOptions { WriteIndented = true }));
        Publish();
        Prune();
        _host.Say(string.Create(CultureInfo.InvariantCulture, $"built in {clock.Elapsed.TotalSeconds:F0} s: {Path.Combine(Published, "region")}"));
        return 0;
    }

    /// <summary>Held by the open handle, so a crash frees it; the PID inside is for the person who finds it.</summary>
    private FileStream Lock()
    {
        string path = SafePaths.Under(_root, ".staging", _name + ".lock");
        try
        {
            var f = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 64, FileOptions.DeleteOnClose);
            f.SetLength(0);
            f.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString(CultureInfo.InvariantCulture)));
            f.Flush();
            return f;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new RefusedException($"{_name} is being built already ({path})"); }
    }

    /// <summary>A crash between the two renames: the build it was replacing goes back.</summary>
    private void Recover()
    {
        if (!Directory.Exists(Old)) return;
        if (Directory.Exists(Published)) SafePaths.DeleteOwned(_root, Old);
        else Directory.Move(Old, Published);
    }

    private void Publish()
    {
        string temp = Path.Combine(Staging, "region_temp");
        if (Directory.Exists(temp)) Directory.Delete(SafePaths.Under(_root, ".staging", _name, "region_temp"), recursive: true);
        bool had = Directory.Exists(Published);
        if (had) Directory.Move(Published, Old);
        try { Directory.Move(Staging, Published); }
        catch
        {
            if (had) Directory.Move(Old, Published);
            throw;
        }
        if (had) SafePaths.DeleteOwned(_root, Old);
    }

    private void Keep(string key, string region, string temp)
    {
        string to = Snapshot(key), part = Snapshot(key + "-part");
        if (Directory.Exists(to)) return;
        SafePaths.DeleteOwned(_root, part);
        Directory.CreateDirectory(part);
        File.WriteAllText(Path.Combine(part, SafePaths.Marker), "{}");
        SafePaths.Copy(region, Path.Combine(part, "region"));
        SafePaths.Copy(temp, Path.Combine(part, "region_temp"));
        // two builds may make the same one: the first stays
        try { Directory.Move(part, to); } catch (IOException) when (Directory.Exists(to)) { SafePaths.DeleteOwned(_root, part); }
    }

    /// <summary>The snapshots least recently used go once all of them pass <see cref="MaxSnapshots"/>.</summary>
    private void Prune()
    {
        string dir = SafePaths.Under(_root, ".cache", "snapshots");
        if (!Directory.Exists(dir)) return;
        long total = 0;
        foreach (var d in new DirectoryInfo(dir).EnumerateDirectories().OrderByDescending(d => d.LastWriteTimeUtc))
        {
            total += d.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            if (total > MaxSnapshots) SafePaths.DeleteOwned(_root, d.FullName);
        }
    }

    // ---- what is there -------------------------------------------------------------------------------------------

    public static IEnumerable<(string Name, string Engine, string Built, double Seconds)> List(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var d in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            string marker = Path.Combine(d, SafePaths.Marker), engine, built;
            double seconds;
            if (!File.Exists(marker)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(marker), new JsonDocumentOptions { MaxDepth = 8 });
                engine = SafePaths.Clean(doc.RootElement.GetProperty("engine").GetString() ?? "");
                built = SafePaths.Clean(doc.RootElement.GetProperty("built").GetString() ?? "");
                seconds = doc.RootElement.GetProperty("totalSeconds").GetDouble();
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { continue; }
            yield return (SafePaths.Clean(Path.GetFileName(d)), engine, built, seconds);
        }
    }

    public static void Clean(string root, string name) => SafePaths.DeleteOwned(root, SafePaths.Under(root, SafePaths.Name(name)));
}
