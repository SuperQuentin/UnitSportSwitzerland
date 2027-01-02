using System.Net;
using System.Security.Cryptography;
using UnitSport.Map.Engines;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The terrain engines (#3565): what can be typed, what is run, and that nothing outside the region's own folder is touched.</summary>
public sealed class TerrainEngineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("engine-test-").FullName;
    private string Root => Path.Combine(_dir, "regions");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private Sources Files()
    {
        string F(string n) { var p = Path.Combine(_dir, n); if (!File.Exists(p)) File.WriteAllText(p, n); return p; }
        string D(string n) { var p = Path.Combine(_dir, n); Directory.CreateDirectory(p); var f = Path.Combine(p, "a.zip"); if (!File.Exists(f)) File.WriteAllText(f, n); return p; }
        return new Sources(F("tlm.gpkg"), F("gwr.sqlite"), F("o.pbf"), D("alti"), [F("sheet.gdb.zip")], Surface: D("dsm"));
    }

    private readonly List<IReadOnlyList<string>> _ran = [];

    private RegionBuild Build(TerrainEngine e, string name = "sion", Sources? s = null, Func<IReadOnlyList<string>, int>? run = null, long memory = long.MaxValue, int jobs = 2) =>
        new(Root, name, e, (2596000, 1119000, 2598000, 1121000), s ?? Files(), jobs, new BuildHost((a, log, _) =>
        {
            _ran.Add(a);
            log("x\u001b[31m\ny");
            string region = a[a.ToList().IndexOf("--cube-out") + 1];
            Assert.StartsWith(Path.Combine(Root, ".staging", name), region);
            File.AppendAllText(Path.Combine(region, "leaves"), a[0] + "\n");
            return Task.FromResult(run?.Invoke(a) ?? 0);
        }, "tool-1", _ => { }, () => memory, _ => long.MaxValue));

    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    [Trait("Reads", "Repo")]
    public void Classic_runs_the_scripts_stages_in_its_order()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "build-swiss-region.sh"));
        var stages = System.Text.RegularExpressions.Regex.Match(script, @"STAGES=\(([^)]*)\)").Groups[1].Value.Split(' ');
        Assert.Equal(stages, TerrainEngine.Load("classic").Runs.Select(r => r.Pass.Id));
    }

    [Fact]
    public async Task A_build_is_published_whole_and_a_failed_one_changes_nothing()
    {
        var e = TerrainEngine.Load("classic");
        Assert.Equal(0, await Build(e).RunAsync(None));
        string leaves = Path.Combine(Root, "sion", "region", "leaves"), before = File.ReadAllText(leaves);
        Assert.Equal(e.Runs.Count, _ran.Count);
        Assert.Equal(("sion", "classic"), RegionBuild.List(Root).Select(r => (r.Name, r.Engine)).Single());
        Assert.Equal(1, await Build(e.With("network.blocks=2"), run: a => a[0] == "--cube-trees" ? 1 : 0).RunAsync(None));
        Assert.Equal(before, File.ReadAllText(leaves));
        // no escape sequence and no forged line reaches a log
        Assert.DoesNotContain('\u001b', File.ReadAllText(Directory.EnumerateFiles(Path.Combine(Root, "sion", "logs")).First()));
    }

    [Fact]
    public async Task A_second_build_starts_at_the_first_pass_that_differs()
    {
        var e = TerrainEngine.Load("realistic");
        await Build(e).RunAsync(None);
        _ran.Clear();
        // another thread count is the same build
        await Build(e, "other", jobs: 7).RunAsync(None);
        Assert.Equal(["--cube"], _ran.Select(a => a[0]));
        _ran.Clear();
        await Build(e.With("trees.minHeight=6")).RunAsync(None);
        Assert.Equal("--cube-surface-cover", _ran[0][0]);
        _ran.Clear();
        // a source that changed makes everything that read it stale
        File.WriteAllText(Path.Combine(_dir, "gwr.sqlite"), "a newer register");
        await Build(e).RunAsync(None);
        Assert.Equal("--cube", _ran[0][0]);
        Assert.Equal(e.Runs.Count, _ran.Count);
    }

    [Fact]
    public async Task A_region_or_folder_of_someone_else_stays()
    {
        Directory.CreateDirectory(Path.Combine(Root, "sion"));
        File.WriteAllText(Path.Combine(Root, "sion", "mine.txt"), "mine");
        await Assert.ThrowsAsync<RefusedException>(() => Build(TerrainEngine.Load("classic")).RunAsync(None));
        Assert.Throws<RefusedException>(() => RegionBuild.Clean(Root, "sion"));
        Assert.True(File.Exists(Path.Combine(Root, "sion", "mine.txt")));
        await Assert.ThrowsAsync<RefusedException>(() => Build(TerrainEngine.Load("classic"), "low", memory: 1_000_000).RunAsync(None));
    }

    [Fact]
    public async Task One_build_at_a_time_and_a_crash_between_the_renames_is_undone()
    {
        var e = TerrainEngine.Load("classic");
        await Build(e).RunAsync(None);
        Directory.Move(Path.Combine(Root, "sion"), Path.Combine(Root, ".staging", "sion.old"));
        int inner = 0;
        await Build(e.With("network.blocks=3"), run: a =>
        {
            if (inner++ == 0)
            {
                Assert.True(Directory.Exists(Path.Combine(Root, "sion")));
                Assert.Throws<RefusedException>(() => Build(e).RunAsync(None).GetAwaiter().GetResult());
            }
            return 0;
        }).RunAsync(None);
        Assert.False(Directory.Exists(Path.Combine(Root, ".staging", "sion.old")));
    }

    [Fact]
    public async Task Cancelling_keeps_the_published_region()
    {
        var e = TerrainEngine.Load("classic");
        await Build(e).RunAsync(None);
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Build(e.With("network.blocks=4"), run: _ => { stop.Cancel(); return 0; }).RunAsync(stop.Token));
        Assert.True(File.Exists(Path.Combine(Root, "sion", "region", "leaves")));
    }

    [Theory]
    [InlineData("../evil")] [InlineData("..")] [InlineData("a/b")] [InlineData("a\\b")] [InlineData("C:")] [InlineData("con")] [InlineData("com1")] [InlineData("")]
    [InlineData("-rf")] [InlineData("a;rm -rf x")] [InlineData("$(id)")] [InlineData("a\n")] [InlineData("a\0")] [InlineData("Sion")] [InlineData("a.b")] [InlineData(".cache")]
    public void A_name_is_a_plain_folder_name(string name) => Assert.Throws<BadArgumentException>(() => SafePaths.Name(name));

    [Fact]
    public void A_path_stays_under_its_root()
    {
        Assert.Throws<RefusedException>(() => SafePaths.Under(Root, "..", "x"));
        Assert.Throws<RefusedException>(() => SafePaths.Under(Root, Path.Combine(_dir, "x")));
        Assert.Throws<RefusedException>(() => SafePaths.Under(Root, "."));
        Assert.Equal("la-chaux-de-fonds", SafePaths.Slug("La Chaux-de-Fonds"));
        Assert.Equal("zurich-rm-rf", SafePaths.Slug("Z\u00fcrich; rm -rf /"));
    }

    [Fact]
    public void Nothing_is_deleted_through_a_link()
    {
        string outside = Path.Combine(_dir, "outside"), inside = Path.Combine(Root, "sion");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep"), "");
        Directory.CreateDirectory(inside);
        File.WriteAllText(Path.Combine(inside, SafePaths.Marker), "{}");
        try { Directory.CreateSymbolicLink(Path.Combine(inside, "link"), outside); }
        catch (IOException) { return; }   // Windows without the right to make links
        Assert.Throws<RefusedException>(() => RegionBuild.Clean(Root, "sion"));
        Assert.Throws<RefusedException>(() => SafePaths.Under(Root, "sion", "link", "x"));
        Assert.True(File.Exists(Path.Combine(outside, "keep")));
    }

    [Theory]
    [InlineData("trees.minHeight=99")] [InlineData("trees.minHeight=4;rm")] [InlineData("trees.minHeight=NaN")] [InlineData("trees.minHeight=1e1")] [InlineData("trees.minHeight=")]
    [InlineData("trees.source=--tlm")] [InlineData("trees.path=C:/x")] [InlineData("shell.cmd=x")] [InlineData("trees")] [InlineData("=.")]
    public void An_option_is_known_and_in_its_range(string set) => Assert.Throws<BadArgumentException>(() => TerrainEngine.Load("realistic").With(set));

    [Theory]
    [InlineData("""{"name":"x","summary":"","passes":[{"pass":"heights"},{"pass":"curl"},{"pass":"check"}]}""")]
    [InlineData("""{"name":"x","summary":"","passes":[{"pass":"heights","exec":"cmd"},{"pass":"check"}]}""")]
    [InlineData("""{"name":"x","summary":"","url":"https://x","passes":[{"pass":"heights"},{"pass":"check"}]}""")]
    [InlineData("""{"name":"../x","summary":"","passes":[{"pass":"heights"},{"pass":"check"}]}""")]
    [InlineData("""{"name":"x","summary":"","passes":[{"pass":"heights"},{"pass":"roads"},{"pass":"buildings"},{"pass":"pads"},{"pass":"check"}]}""")]
    [InlineData("""{"name":"x","summary":"","passes":[{"pass":"heights"}]}""")]
    [InlineData("""{"name":1}""")] [InlineData("[]")] [InlineData("[[[[[[[[1]]]]]]]]")] [InlineData("not json")]
    public void An_engine_file_says_nothing_but_passes(string json) => Assert.Throws<BadArgumentException>(() => TerrainEngine.Parse(json));

    [Theory]
    [InlineData("run")] [InlineData("build|--engine|--yes")] [InlineData("build|--exec|x")] [InlineData("build|--name")] [InlineData("build|--name|a|--name|b")]
    [InlineData("build|--data|a\nb")] [InlineData("clean|../x")]
    public void The_command_line_is_read_strictly(string args) => Assert.Throws<BadArgumentException>(() => EngineArgs.Parse(args.Split('|')));

    [Fact]
    public void A_region_is_checked()
    {
        ((int, int, int, int), string) R(params string[] a) => EngineArgs.Parse(["plan", .. a]).Region(t => t == "Sion" ? ("Sion", 2597250, 1120250) : null);
        Assert.Equal(((2596000, 1119000, 2598000, 1121000), "sion"), R("--town", "Sion", "--radius", "1"));
        foreach (var bad in new[] { new[] { "--town", "'; drop table x" }, ["--bbox", "1,2,3"], ["--bbox", "2596000,1119000,2598000,$(id)"], ["--town", "Sion", "--bbox", "1,2,3,4"], [] })
            Assert.Throws<BadArgumentException>(() => R(bad));
        Assert.Throws<BadArgumentException>(() => RegionBuild.CheckBox((2596500, 1119000, 2598000, 1121000), 400));
        Assert.Throws<BadArgumentException>(() => RegionBuild.CheckBox((1000, 1000, 2000, 2000), 400));
        Assert.Throws<RefusedException>(() => RegionBuild.CheckBox((2500000, 1100000, 2600000, 1200000), 400));
    }

    // ---- the surface download ------------------------------------------------------------------------------------

    private sealed class Web(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(answer(r));
    }

    private const string File0 = "swisssurface3d-raster_2022_2596-1119_0.5_2056_5728.tif";

    private static string Page(string file, string href, byte[] content) =>
        $$"""{"features":[{"assets":{"{{file}}":{"href":"{{href}}","file:checksum":"1220{{Convert.ToHexString(SHA256.HashData(content))}}"} } }]}""";

    [Theory]
    [InlineData("http://data.geo.admin.ch/x.tif")] [InlineData("https://evil.example/x.tif")] [InlineData("https://data.geo.admin.ch.evil.example/x")]
    [InlineData("https://data.geo.admin.ch@evil.example/x")] [InlineData("https://data.geo.admin.ch:8443/x")] [InlineData("file:///c:/x")] [InlineData(null)]
    public void Only_the_catalogues_own_host_is_asked(string? url) => Assert.Throws<RefusedException>(() => SurfaceDownload.Checked(url));

    [Fact]
    public async Task A_download_is_named_sized_and_summed()
    {
        var km = (2595, 1118, 2598, 1121);
        string good = "https://data.geo.admin.ch/a/" + File0;
        // a name that is not the pattern is not a file of ours
        Assert.Empty(SurfaceDownload.Read(Page("../../" + File0, good, [1]), km).Items);
        var items = SurfaceDownload.Read(Page(File0, good, [1, 2]), km).Items;
        string dir = Path.Combine(_dir, "dl");
        using (var d = new SurfaceDownload(new Web(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) })))
            await d.FetchAsync(dir, items, _ => { }, None);
        Assert.Equal([1, 2], File.ReadAllBytes(Path.Combine(dir, File0)));
        using (var d = new SurfaceDownload(new Web(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([6, 6, 6]) })))
            await Assert.ThrowsAsync<RefusedException>(() => d.FetchAsync(dir, items, _ => { }, None));
        using (var d = new SurfaceDownload(new Web(_ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://evil.example/") } })))
            await Assert.ThrowsAsync<RefusedException>(() => d.FetchAsync(dir, items, _ => { }, None));
        Assert.Equal([1, 2], File.ReadAllBytes(Path.Combine(dir, File0)));
    }

    // ---- the cover pass ------------------------------------------------------------------------------------------

    [Fact]
    public void A_woods_edge_follows_the_canopy_and_only_there()
    {
        const int n = 64;
        var o = new SurfaceCover.Options();
        int m = SurfaceCover.Margin(1.2, o), side = n + 1, w = side + 2 * m;
        var cover = new byte[w * w];
        var canopy = new float[w * w];
        for (int y = 0; y < w; y++)
            for (int x = 0; x < w; x++)
            {
                // mapped wood left of the middle; the crowns reach 8 vertices further, and a lone crop of them stands far off
                int i = x - m;
                cover[y * w + x] = (byte)(i < 32 ? CoverClass.Forest : CoverClass.Open);
                canopy[y * w + x] = i < 40 || i >= 58 ? 12 : 0;
            }
        int W(int i, int j) => (j + m) * w + i + m;
        cover[W(35, 10)] = (byte)CoverClass.Water;
        cover[W(36, 10)] = (byte)CoverClass.Vineyard;
        var built = new bool[side * side];
        for (int j = 40; j < 50; j++) for (int i = 32; i < 40; i++) built[j * side + i] = true;
        var r = SurfaceCover.Refine(n, m, 1.2, cover, canopy, built, (_, _) => 0, o, new SurfaceCover.Stats());
        CoverClass At(int i, int j) => (CoverClass)r[j * side + i];
        Assert.Equal(CoverClass.Forest, At(36, 30));
        Assert.Equal(CoverClass.Open, At(48, 30));
        Assert.Equal(CoverClass.Open, At(62, 30));     // trees further than the band are not a mapped edge's
        Assert.Equal(CoverClass.Water, At(35, 10));
        Assert.Equal(CoverClass.Vineyard, At(36, 10));
        Assert.Equal(CoverClass.Open, At(36, 45));     // a roof
        // no surface data: nothing changes
        Array.Fill(canopy, float.NaN);
        var same = SurfaceCover.Refine(n, m, 1.2, cover, canopy, built, (_, _) => 0, o, new SurfaceCover.Stats());
        for (int j = 0; j <= n; j++) for (int i = 0; i <= n; i++) Assert.Equal(cover[W(i, j)], same[j * side + i]);
    }

    // ---- the canopy ----------------------------------------------------------------------------------------------

    private const int N = SwissCanopy.Cells;

    /// <summary>A kilometre of flat ground at 500 m (from the height cache) and a surface raster named <paramref name="name"/> over it.</summary>
    private SwissCanopy Canopy(string name, Action<float[]> draw, double originE = 2596000, int epsg = 2056)
    {
        string alti = Path.Combine(_dir, "ground"), cache = Path.Combine(_dir, "cache"), dsm = Path.Combine(_dir, "surface");
        foreach (var d in new[] { alti, cache, dsm }) Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(alti, "swissalti3d_2024_2596-1119_0.5_2056_5728.xyz.zip"), "");
        var h = new float[N * N];
        Array.Fill(h, 500f);
        File.WriteAllBytes(Path.Combine(cache, "2596_1119.f32"), System.Runtime.InteropServices.MemoryMarshal.AsBytes(h.AsSpan()).ToArray());
        draw(h);
        // one uncompressed float strip with its tags after it
        using (var w = new BinaryWriter(File.Create(Path.Combine(dsm, name))))
        {
            int data = N * N * 4, doubles = 8 + data;
            w.Write("II"u8); w.Write((ushort)42); w.Write(doubles + 72 + 16);
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(h.AsSpan()));
            foreach (double v in new[] { 0.5, 0.5, 0, 0, 0, 0, originE, 1120000, 0 }) w.Write(v);
            foreach (ushort k in new ushort[] { 1, 1, 0, 1, 3072, 0, 1, (ushort)epsg }) w.Write(k);
            (ushort Tag, ushort Type, int Count, int Value)[] tags =
            [
                (256, 4, 1, N), (257, 4, 1, N), (258, 4, 1, 32), (259, 4, 1, 1), (273, 4, 1, 8), (277, 4, 1, 1), (278, 4, 1, N), (279, 4, 1, data), (339, 4, 1, 3),
                (33550, 12, 3, doubles), (33922, 12, 6, doubles + 24), (34735, 3, 8, doubles + 72),
            ];
            w.Write((ushort)tags.Length);
            foreach (var (tag, type, count, value) in tags) { w.Write(tag); w.Write(type); w.Write(count); w.Write(value); }
            w.Write(0);
        }
        return new SwissCanopy(dsm, [alti], cache);
    }

    [Fact]
    public void The_canopy_is_the_surface_less_the_ground_and_a_roof_is_smooth()
    {
        // a roof of 20 m at (100, 100) m from the north-west corner, a rough crown at (300, 300), a hole without data at (500, 500)
        using var c = Canopy(File0, h =>
        {
            for (int r = 0; r < 40; r++)
                for (int k = 0; k < 40; k++)
                {
                    h[(200 + r) * N + 200 + k] = 509;
                    h[(600 + r) * N + 600 + k] = 512 + (r * 7 + k * 5) % 3;
                    h[(1000 + r) * N + 1000 + k] = -9999;
                }
        });
        Assert.Equal(9, c.Height(2596110, 1119890), 3);
        Assert.Equal(0, c.Height(2596050, 1119890), 3);
        Assert.InRange(c.Top(2596310, 1119690), 13.9, 14.1);
        Assert.True(c.Roughness(2596110, 1119890) < SwissTrees.MinRoughness);
        Assert.True(c.Roughness(2596310, 1119690) > SwissTrees.MinRoughness);
        Assert.True(float.IsNaN(c.Height(2596510, 1119490)));
        Assert.True(float.IsNaN(c.Height(2599000, 1119490)));
        Assert.Equal(0, c.SlopeDeg(2596110, 1119890), 3);
    }

    [Fact]
    public void A_surface_raster_is_what_its_name_says_or_is_refused()
    {
        using (var moved = Canopy(File0, _ => { }, originE: 2597000)) Assert.Throws<InvalidDataException>(() => moved.Height(2596500, 1119500));
        using (var system = Canopy(File0, _ => { }, epsg: 21781)) Assert.Throws<InvalidDataException>(() => system.Height(2596500, 1119500));
        File.WriteAllText(Path.Combine(_dir, "surface", File0), "not a raster");
        using (var junk = new SwissCanopy(Path.Combine(_dir, "surface"), [Path.Combine(_dir, "ground")], Path.Combine(_dir, "cache")))
            Assert.ThrowsAny<IOException>(() => { try { junk.Height(2596500, 1119500); } catch (InvalidDataException e) { throw new IOException(e.Message); } });
        File.Delete(Path.Combine(_dir, "surface", File0));
        using var other = Canopy("my surface.tif", _ => { });
        Assert.Equal(0, other.TileCount);
    }

    [Fact]
    public void Trees_are_thinned_from_the_lowest_and_conifers_grow_with_altitude()
    {
        var trees = Enumerable.Range(0, 20).Select(k => new TreeInstance(k, 0, 1, 5 + k, 0)).ToList();
        Assert.Equal([18f, 19f, 20f, 21f, 22f, 23f, 24f], SwissTrees.Thin(trees, 28).Select(t => t.Height));
        Assert.True(SwissTrees.ConiferShare(CoverClass.Forest, 1600) > 0.9);
        Assert.True(SwissTrees.ConiferShare(CoverClass.Forest, 500) < 0.2);
        Assert.True(SwissTrees.ConiferShare(CoverClass.Park, 900) < SwissTrees.ConiferShare(CoverClass.Forest, 900));
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "UnitSportSwitzerland.csproj"))) return d.FullName;
        throw new DirectoryNotFoundException();
    }
}
