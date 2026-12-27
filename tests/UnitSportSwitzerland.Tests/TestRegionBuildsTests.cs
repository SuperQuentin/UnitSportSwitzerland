using Xunit;

namespace UnitSport.Tests;

/// <summary>What a killed test run leaves in the temp folder is deleted by a later one (#2593).</summary>
public sealed class TestRegionBuildsTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("regionleftovers-").FullName;
    private static readonly DateTime Now = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private string Folder(string name, TimeSpan age)
    {
        string dir = Path.Combine(_temp, name);
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        File.WriteAllText(Path.Combine(dir, "sub", "tile.bldg"), "x");
        Directory.SetLastWriteTimeUtc(dir, Now - age);
        return dir;
    }

    [Fact]
    public void DeletesOldRegionsAndKeepsTheRest()
    {
        string id = Guid.NewGuid().ToString("N");
        TimeSpan old = TestRegionBuilds.LeftoverAge + TimeSpan.FromMinutes(1), young = TestRegionBuilds.LeftoverAge - TimeSpan.FromMinutes(1);
        string[] leftovers =
        [
            Folder("unitsport-386-" + id, old), Folder("unitsport-386-" + id + "_temp", old),
            Folder("unitsport-818-" + id, old), Folder("unitsport-2323-" + id, old),
        ];
        string[] kept =
        [
            Folder("unitsport-818-" + Guid.NewGuid().ToString("N"), young), // a run going on in another worktree
            Folder("unitsport-heavy.lock", old),                            // tools/test.sh's own
            Folder("unitsport-386-notes", old),
            Folder("someone-else-" + id, old),
        ];

        Assert.Equal(leftovers.Length, TestRegionBuilds.DeleteLeftovers(_temp, Now));

        Assert.All(leftovers, d => Assert.False(Directory.Exists(d), d));
        Assert.All(kept, d => Assert.True(File.Exists(Path.Combine(d, "sub", "tile.bldg")), d));
    }
}
