using System.Text;
using UnitSport.Tools.Preprocessor;

namespace UnitSport.Map.Engines;

/// <summary>The real host: the preprocessor as a library (no process, no shell), this machine's disk and memory.</summary>
public static class EngineTool
{
    private sealed class Log(Action<string> line) : IPreprocessorLog
    {
        public void Line(string text) => line(text);
        public void Progress(string stage, double fraction) { }
    }

    public static BuildHost Host(string repoRoot, Action<string> say) => new(
        async (args, log, ct) =>
        {
            // the stages read their rules and tables (docs/data) from the repository
            Directory.SetCurrentDirectory(repoRoot);
            return await Preprocessor.RunAsync(args, new Log(log), ct);
        },
        ToolBuild(repoRoot), say,
        () => { var m = GC.GetGCMemoryInfo(); GC.Collect(0); m = GC.GetGCMemoryInfo(); return m.TotalAvailableMemoryBytes - m.MemoryLoadBytes; },
        dir => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace);

    /// <summary>The compiled code and the tables it reads: a snapshot of another tool is not reused.</summary>
    private static string ToolBuild(string repoRoot)
    {
        var text = new StringBuilder();
        var tool = typeof(Preprocessor).Assembly;
        text.Append(tool.ManifestModule.ModuleVersionId).Append(Environment.Version);   // a runtime rounds its own way
        foreach (var name in tool.GetReferencedAssemblies().Where(a => a.Name is "TerrainFormat" or "RoadGen").OrderBy(a => a.Name, StringComparer.Ordinal))
            text.Append('|').Append(System.Reflection.Assembly.Load(name).ManifestModule.ModuleVersionId);
        var tables = new DirectoryInfo(Path.Combine(repoRoot, "docs", "data"));
        if (tables.Exists)
            foreach (var f in tables.EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.FullName, StringComparer.Ordinal))
                text.Append('|').Append(f.Name).Append(f.Length).Append(f.LastWriteTimeUtc.Ticks);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32].ToLowerInvariant();
    }
}
