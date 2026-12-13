namespace UnitSport.Terrain.Format;

/// <summary>
/// A leaf folder's other regions (#2236, Ontario P7c): each built cube region (<c>--cube-out REGION</c>: its <c>.cubl</c>
/// bundles, <c>cube_manifest.json</c> and its region-wide files, such as <c>places.json</c>) copied whole into
/// <c>&lt;leaf folder&gt;/regions/&lt;name&gt;/</c>. That is how London ships beside Switzerland: the leaves of every region
/// are one store (their keys never meet), and the region-wide files, whose names are the same in every region, keep
/// to their own folder. The leaf folder's own files stay where they are: a folder with no <c>regions</c> reads as before.
/// </summary>
public static class RegionFolders
{
    /// <summary>The sub-folder that holds the other regions.</summary>
    public const string Folder = "regions";

    /// <summary>The leaf folder itself, then each region under <see cref="Folder"/>, in name order (ordinal).</summary>
    public static IReadOnlyList<string> Dirs(string leafDir)
    {
        var dirs = new List<string> { leafDir };
        dirs.AddRange(Extra(leafDir));
        return dirs;
    }

    /// <summary>
    /// The regions under <see cref="Folder"/> alone, in name order (ordinal); none without the folder. A folder whose name
    /// holds a dot is not one (a publish's <c>london.incoming</c>, the copy it replaced, <c>london.pre-20261212-1900</c>).
    /// </summary>
    public static IReadOnlyList<string> Extra(string leafDir)
    {
        if (string.IsNullOrEmpty(leafDir)) return [];
        string root = Path.Combine(leafDir, Folder);
        if (!Directory.Exists(root)) return [];
        // a name with a dot is a copy on its way in or out (tools/publish-region.sh: london.incoming, london.pre-<stamp>)
        var dirs = Directory.GetDirectories(root).Where(d => !Path.GetFileName(d).Contains('.')).ToArray();
        Array.Sort(dirs, StringComparer.Ordinal);
        return dirs;
    }
}
