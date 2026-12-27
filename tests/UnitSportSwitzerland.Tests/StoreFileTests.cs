using System.Text.Json;
using UnitSport.Core;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A saved file that does not read is kept aside, never overwritten (src/Core/StoreFile.cs, linked in, #2679).</summary>
public class StoreFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "usw_storefile_" + Guid.NewGuid().ToString("N"));
    private string Store => Path.Combine(_dir, "bank.json");
    private string Copy => Store + StoreFile.Suffix;

    public StoreFileTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>As a store loads: what the file holds, else empty.</summary>
    private Dictionary<string, long> Load()
    {
        Dictionary<string, long> data = new();
        StoreFile.Read(Store, json => data = JsonSerializer.Deserialize<Dictionary<string, long>>(json) ?? throw new JsonException("null"));
        return data;
    }

    [Fact]
    public void A_healthy_file_is_read_and_left_alone()
    {
        File.WriteAllText(Store, "{\"lea\":120}");
        Assert.Equal(120, Load()["lea"]);
        Assert.Equal("{\"lea\":120}", File.ReadAllText(Store));
        Assert.Equal([Store], Directory.GetFiles(_dir));
        SaveQueue.WriteAtomic(Store, "{\"lea\":130}");
        Assert.Equal(130, Load()["lea"]);
        Assert.Equal([Store], Directory.GetFiles(_dir));
    }

    [Fact]
    public void A_missing_file_is_empty_and_nothing_is_kept()
    {
        Assert.False(StoreFile.Read(Store, _ => Assert.Fail("no file, nothing to load")));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("{\"lea\":12")]          // cut short
    [InlineData("[1,2]")]                // another shape
    [InlineData("null")]
    [InlineData("")]
    public void A_bad_file_is_kept_before_the_next_save(string bad)
    {
        File.WriteAllText(Store, bad);
        Assert.Empty(Load());
        SaveQueue.WriteAtomic(Store, "{}");
        Assert.Equal("{}", File.ReadAllText(Store));
        Assert.Equal(bad, File.ReadAllText(Copy));
    }

    [Fact]
    public void A_second_bad_file_never_replaces_the_first_copy()
    {
        foreach (string bad in new[] { "first", "second", "second", "third" })
        {
            File.WriteAllText(Store, bad);
            Load();
        }
        Assert.Equal("first", File.ReadAllText(Copy));
        Assert.Equal("second", File.ReadAllText(Copy + ".2"));   // the same bad file at two starts: one copy
        Assert.Equal("third", File.ReadAllText(Copy + ".3"));
        Assert.Equal(4, Directory.GetFiles(_dir).Length);
    }

    [Fact]
    public void Without_a_copy_the_file_is_not_saved_over_until_one_can_be_made()
    {
        File.WriteAllText(Store, "bad");
        Directory.CreateDirectory(Copy);   // the copy's name is taken by a folder: no copy can be made
        Assert.Empty(Load());

        Assert.Throws<IOException>(() => SaveQueue.WriteAtomic(Store, "{}"));
        Exception? reported = null;
        SaveQueue.Enqueue(Store, "{}", e => reported = e);
        SaveQueue.Flush();
        Assert.IsType<IOException>(reported);
        Assert.Contains(Store, reported.Message);
        Assert.Equal("bad", File.ReadAllText(Store));
        Assert.Equal([Store], Directory.GetFiles(_dir));   // no .part left either

        Directory.Delete(Copy);
        SaveQueue.WriteAtomic(Store, "{}");
        Assert.Equal("{}", File.ReadAllText(Store));
        Assert.Equal("bad", File.ReadAllText(Copy));
    }

    [Fact]
    public void A_file_mended_by_hand_is_saved_over_again()
    {
        File.WriteAllText(Store, "bad");
        Directory.CreateDirectory(Copy);
        Load();
        File.WriteAllText(Store, "{\"lea\":5}");
        Assert.Equal(5, Load()["lea"]);
        SaveQueue.WriteAtomic(Store, "{\"lea\":6}");
        Assert.Equal(6, Load()["lea"]);
    }

    [Fact]
    public void The_error_names_the_file_and_its_copy()
    {
        // LogError is shared by every test: only the lines of this one's file count
        var said = new List<string>();
        var before = StoreFile.LogError;
        StoreFile.LogError = line => { lock (said) said.Add(line); };
        try
        {
            File.WriteAllText(Store, "bad");
            Load();
        }
        finally { StoreFile.LogError = before; }
        Assert.Contains(said, l => l.Contains(Store + " ") && l.Contains(Copy));
    }
}
