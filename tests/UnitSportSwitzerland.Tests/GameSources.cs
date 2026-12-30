using System.Text.RegularExpressions;

namespace UnitSport.Tests;

/// <summary>
/// The game's own code (every <c>.cs</c> under <c>src/</c>), read once a run for the tests that hold a rule over all of it
/// (#2804): each of them read the 36 MB again, and took the comments out again.
/// </summary>
internal static class GameSources
{
    private static readonly Regex Comment = new(@"//.*?$|/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.Singleline);
    private static readonly Regex Strings = new(@"@?""(?:[^""\\\n]|\\.)*""", RegexOptions.Compiled);

    /// <param name="Path">From the repository's root, with slashes: <c>src/Core/Main.cs</c>.</param>
    /// <param name="Text">The file as it is written.</param>
    internal sealed record Source(string Path, string Text)
    {
        private readonly Lazy<string> _bare = new(() => Strings.Replace(Comment.Replace(Text, ""), "\"\""));

        public string Name => System.IO.Path.GetFileName(Path);
        /// <summary>The code alone: comments gone, every string empty.</summary>
        public string Bare => _bare.Value;
    }

    private static readonly Lazy<string> TheRoot = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException($"no project.godot above {AppContext.BaseDirectory}");
    });

    private static readonly Lazy<IReadOnlyList<Source>> TheFiles = new(() =>
        [.. Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .AsParallel().AsOrdered().WithDegreeOfParallelism(8)   // it waits for the disk: one by one took 70 s
            .Select(f => new Source(Path.GetRelativePath(Root, f).Replace('\\', '/'), File.ReadAllText(f)))]);

    private static readonly Lazy<IReadOnlyDictionary<string, Source>> ByPath = new(() => Files.ToDictionary(f => f.Path, StringComparer.Ordinal));

    /// <summary>The repository's root.</summary>
    public static string Root => TheRoot.Value;
    public static IReadOnlyList<Source> Files => TheFiles.Value;
    /// <summary>One file by its path, null when there is none.</summary>
    public static Source? Find(string path) => ByPath.Value.GetValueOrDefault(path);
}
