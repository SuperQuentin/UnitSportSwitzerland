using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>A stopped <c>--cube-network</c> run's finished frames, kept and read back (#3219, tools/TerrainPreprocessor/NetworkResume.cs).</summary>
public class NetworkResumeTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "network-resume-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    private static readonly CubeKey Frame = new(0, 9, 249, 254);

    private static Dictionary<CubeKey, List<LeafSection>> Sections() => new()
    {
        [new CubeKey(0, 14, 7984, 8145)] = [new LeafSection(LeafKind.Roads, 7, 1, [1, 2, 3, 4, 5])],
        [new CubeKey(0, 14, 7985, 8145)] = [new LeafSection(LeafKind.Roads, 7, 0, [])],
        [new CubeKey(0, 14, 7986, 8145)] = [],
    };

    private static byte[] Stamp(string arg) => NetworkResume.StampOf(["--cube-network", arg], []);

    [Fact]
    public void A_frame_reads_back_as_it_was_kept()
    {
        var resume = new NetworkResume(_temp, Stamp("a"));
        var kept = Sections();
        resume.Save(Frame, kept);
        var back = resume.Load(Frame);
        Assert.NotNull(back);
        Assert.Equal(kept.Keys.OrderBy(k => k.X), back!.Keys.OrderBy(k => k.X));
        foreach (var (leaf, list) in kept)
        {
            Assert.Equal(list.Count, back[leaf].Count);
            for (int i = 0; i < list.Count; i++)
            {
                Assert.Equal(list[i].Kind, back[leaf][i].Kind);
                Assert.Equal(list[i].Version, back[leaf][i].Version);
                Assert.Equal(list[i].Flags, back[leaf][i].Flags);
                Assert.Equal(list[i].Payload, back[leaf][i].Payload);
            }
        }
    }

    [Fact]
    public void Another_runs_frame_is_stale_and_none_is_none()
    {
        new NetworkResume(_temp, Stamp("a")).Save(Frame, Sections());
        Assert.Null(new NetworkResume(_temp, Stamp("b")).Load(Frame));
        Assert.Null(new NetworkResume(_temp, Stamp("a")).Load(new CubeKey(0, 9, 250, 254)));
    }

    [Fact]
    public void A_torn_file_is_not_read_and_clear_leaves_nothing()
    {
        var resume = new NetworkResume(_temp, Stamp("a"));
        resume.Save(Frame, Sections());
        var file = Directory.GetFiles(Path.Combine(_temp, NetworkResume.FolderName)).Single();
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(file, bytes[..^3]);
        Assert.Null(resume.Load(Frame));
        resume.Clear();
        Assert.False(Directory.Exists(Path.Combine(_temp, NetworkResume.FolderName)));
    }

    [Fact]
    public void The_stamp_follows_the_inputs()
    {
        Directory.CreateDirectory(_temp);
        var input = Path.Combine(_temp, "raw.bin");
        File.WriteAllBytes(input, [1]);
        File.SetLastWriteTimeUtc(input, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = NetworkResume.StampOf(["--cube-network"], [input]);
        File.SetLastWriteTimeUtc(input, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.NotEqual(before, NetworkResume.StampOf(["--cube-network"], [input]));
    }

    /// <summary>A stage's folders, each with one file of a fixed time: raw roads, the OSM folder (also the temp folder), the region.</summary>
    private (string Raw, string Osm, string Region) Folders()
    {
        string osm = Path.Combine(_temp, "temp"), raw = Path.Combine(osm, "raw"), region = Path.Combine(_temp, "region");
        foreach (var (dir, name) in new[] { (raw, "F0_L9_249_254.cubl"), (osm, "osm_overlay.tsv"), (region, "F0_L9_249_254.cubl") })
        {
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, name);
            File.WriteAllBytes(f, [1]);
            File.SetLastWriteTimeUtc(f, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        }
        return (raw, osm, region);
    }

    private static byte[] StampOf((string Raw, string Osm, string Region) d) =>
        NetworkResume.StampOf(["--cube-network"], NetworkResume.InputsOf(d.Raw, d.Osm, d.Region));

    /// <summary>The kept frames of a run, then whether a run after <paramref name="change"/> on the same folders takes them.</summary>
    private bool TakenAfter(Action<(string Raw, string Osm, string Region)> change, out int refused)
    {
        var d = Folders();
        new NetworkResume(d.Osm, StampOf(d)).Save(Frame, Sections());
        change(d);
        var again = new NetworkResume(d.Osm, StampOf(d));
        bool taken = again.Load(Frame) != null;
        refused = again.Refused;
        return taken;
    }

    [Fact]
    public void Kept_frames_are_taken_when_nothing_changed()
    {
        // the kept file itself, in the OSM folder's network_resume, is no input
        Assert.True(TakenAfter(_ => { }, out int refused));
        Assert.Equal(0, refused);
    }

    [Fact]
    public void A_height_bundle_built_again_makes_the_kept_frames_stale()
    {
        Assert.False(TakenAfter(d => File.SetLastWriteTimeUtc(Path.Combine(d.Region, "F0_L9_249_254.cubl"),
            new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc)), out int refused));
        Assert.Equal(1, refused);
    }

    [Fact]
    public void A_file_added_to_the_osm_folder_makes_the_kept_frames_stale()
    {
        Assert.False(TakenAfter(d =>
        {
            var f = Path.Combine(d.Osm, "tram_stops.tsv");
            File.WriteAllBytes(f, [2]);
            File.SetLastWriteTimeUtc(f, new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc));
        }, out int refused));
        Assert.Equal(1, refused);
    }
}
