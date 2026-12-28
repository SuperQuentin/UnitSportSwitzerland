using System.Security.Cryptography;
using UnitSport.Core;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The realistic pack's stamp, file check and pruning (src/Core/PackFile.cs, linked in, #3299).</summary>
public class PackFileTests
{
    private const string Name = "realistic-materials-s3tc-0123456789abcdef.zip";
    private static readonly string Sha = new('a', 64);

    [Fact]
    public void Parses_the_stamp() =>
        Assert.Equal(new PackFile.Spec(Name, 42, Sha), PackFile.Parse($"{Name}|42|{Sha.ToUpperInvariant()}"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("realistic-materials-x.zip|42")]
    [InlineData("realistic-materials-x.zip|0|aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("realistic-materials-x.zip|42|abc")]
    [InlineData("other.zip|42|aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("realistic-materials-../x.zip|42|aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Refuses_what_is_no_stamp(string? stamp) => Assert.Null(PackFile.Parse(stamp));

    [Fact]
    public void Verifies_size_and_hash()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] bytes = [1, 2, 3, 4];
            File.WriteAllBytes(path, bytes);
            var spec = new PackFile.Spec(Name, 4, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
            Assert.True(PackFile.Looks(path, spec));
            Assert.True(PackFile.Verify(path, spec));
            File.WriteAllBytes(path, [1, 2, 3, 5]);       // same length, damaged
            Assert.False(PackFile.Verify(path, spec));
            File.WriteAllBytes(path, [1, 2, 3]);          // cut short
            Assert.False(PackFile.Looks(path, spec));
            Assert.False(PackFile.Verify(path, spec));
        }
        finally { File.Delete(path); }
        Assert.False(PackFile.Looks(path, new PackFile.Spec(Name, 4, Sha)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a child process inherited the download's handle: no rename then, a copy
    public void A_finished_download_takes_its_name(bool held)
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(dir, Name), part = path + ".part";
        byte[] bytes = [1, 2, 3, 4];
        File.WriteAllBytes(part, bytes);
        using (held ? new FileStream(part, FileMode.Open, FileAccess.Write, FileShare.ReadWrite) : null)
            Assert.True(PackFile.Keep(part, path, new PackFile.Spec(Name, 4, Convert.ToHexString(SHA256.HashData(bytes)))));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Only_this_features_older_files_are_stale()
    {
        string old = "realistic-materials-s3tc-old.zip";
        string[] names = [Name, old, old + ".part", "notes.txt", "realistic-materials.cfg", "mine.zip"];
        Assert.Equal([old, old + ".part"], PackFile.Stale(names, Name));
    }
}
