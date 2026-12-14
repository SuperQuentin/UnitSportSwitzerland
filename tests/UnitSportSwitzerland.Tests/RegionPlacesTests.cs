using UnitSport.Net;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2236 (Ontario P7c): the places of other regions published beside the leaves, merged with the chunk folder's.</summary>
public class RegionPlacesTests
{
    private static Place Town(string name, double e, double n, string canton = "VD") =>
        new() { Name = name, Canton = canton, E = e, N = n, Buildings = 100 };

    private static string Folder(string root, string name, params Place[] places)
    {
        string dir = Path.Combine(root, name);
        Directory.CreateDirectory(dir);
        if (places.Length > 0) File.WriteAllText(Path.Combine(dir, PlaceIndex.FileName), new PlaceIndex { Places = [.. places] }.ToJson());
        return dir;
    }

    [Fact]
    public void The_chunk_folder_first_then_each_region_and_a_repeat_once()
    {
        string root = Path.Combine(Path.GetTempPath(), "regionplaces_" + Guid.NewGuid().ToString("N"));
        try
        {
            string chunks = Folder(root, "terrain_chunks", Town("Lausanne", 2538000, 1152000), Town("Nyon", 2507000, 1137000));
            // the Swiss leaf folder repeats a town (within 50 m), London's region brings its own
            string leaves = Folder(root, "terrain_chunks_cube", Town("Nyon", 2507020, 1137010));
            string london = Folder(Path.Combine(leaves, RegionFolders.Folder), "london",
                Town("London", -3547467.9, 4322961.8, "ON"), Town("Glendale", -3551930.3, 4320107.9, "ON"));

            var index = PlaceIndex.Gather(chunks, RegionFolders.Dirs(leaves), out int added)!;
            Assert.Equal(2, added);
            Assert.Equal(new[] { "Lausanne", "Nyon", "London", "Glendale" }, index.Places.Select(p => p.Name));
            Assert.Equal("London", index.Search("london", 1).Single().Name);

            // nothing beside the leaves: the chunk folder's file is the whole index (the server serves it as it is)
            Assert.Equal(0, PlaceIndex.Gather(chunks, [chunks], out int none)!.Places.Count - 2);
            Assert.Equal(0, none);

            // London alone (no Swiss towns): its places are the index
            var alone = PlaceIndex.Gather(Path.Combine(root, "nothing"), [london], out int all)!;
            Assert.Equal(2, all);
            Assert.Null(PlaceIndex.Gather(Path.Combine(root, "nothing"), [], out _));

            // an unreadable region file is reported and skipped
            File.WriteAllText(Path.Combine(london, PlaceIndex.FileName), "{ not json");
            var errors = new List<string>();
            Assert.Equal(2, PlaceIndex.Gather(chunks, [london], out _, (path, _) => errors.Add(path))!.Places.Count);
            Assert.Single(errors);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_merged_index_served_in_place_of_the_file_is_what_the_digest_hashes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "regionplaces_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "manifest.json"), "{}");
            File.WriteAllText(Path.Combine(dir, PlaceIndex.FileName), new PlaceIndex { Places = [Town("Nyon", 2507000, 1137000)] }.ToJson());
            var plain = AssetDigest.Build(dir, null, null)!;
            Assert.Equal(JoinCache.Sha256Hex(File.ReadAllBytes(Path.Combine(dir, PlaceIndex.FileName))), plain.Files[PlaceIndex.FileName]);
            var merged = System.Text.Encoding.UTF8.GetBytes(new PlaceIndex { Places = [Town("Nyon", 2507000, 1137000), Town("London", -3547467.9, 4322961.8, "ON")] }.ToJson());
            var served = AssetDigest.Build(dir, null, null, merged)!;
            Assert.Equal(JoinCache.Sha256Hex(merged), served.Files[PlaceIndex.FileName]);
            Assert.Same(AssetDigest.BuildCached(dir, null, null, merged), AssetDigest.BuildCached(dir, null, null, merged));
            Assert.NotEqual(AssetDigest.BuildCached(dir, null, null)!.Files[PlaceIndex.FileName], served.Files[PlaceIndex.FileName]);
        }
        finally { Directory.Delete(dir, true); }
    }
}
