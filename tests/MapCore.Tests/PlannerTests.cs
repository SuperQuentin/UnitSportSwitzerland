using System.Text.Json;
using UnitSport.Map;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Map.Tests;

/// <summary>
/// What a download from the map screen builds (#2680): the Earth leaves, which are what the game reads. Everything runs on
/// empty folders and made-up leaves: no source data, no network.
/// </summary>
public sealed class PlannerTests : IDisposable
{
    private static readonly CountryData Country = CountryData.LoadEmbedded();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N"));
    private readonly Paths _paths;

    public PlannerTests() => _paths = Paths.ForGame(Path.Combine(_dir, "data"), Path.Combine(_dir, "terrain_chunks"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static Selection Pick(int e0, int n0, int e1, int n1)
    {
        var sel = new Selection(Country);
        sel.AddRect(new TileId(e0, n0), new TileId(e1, n1));
        return sel;
    }

    private List<Step> Plan(Selection sel, SetupState? state = null, Layers? layers = null)
    {
        state ??= SetupState.Load(_paths);
        return Planner.Build(new SetupContext
        {
            Paths = _paths, Country = Country, Local = LocalState.Scan(_paths, !(layers ?? state.Layers).BuildsLeaves()), Selection = sel,
            Layers = layers ?? state.Layers, Stats = new Stats(), State = state,
        });
    }

    private static HashSet<string> Running(IEnumerable<Step> steps) => steps.Where(s => s.Skip == null).Select(s => s.Title).ToHashSet();

    /// <summary>Leaves under these tiles on disk, each with one small section: enough for an index.</summary>
    private void WriteLeaves(IEnumerable<TileId> tiles)
    {
        Directory.CreateDirectory(_paths.CubeRegion);
        foreach (var frame in FrameDriver.LeavesUnderLv95(tiles, LeafCoverage.Level).GroupBy(k => k.AncestorAt(9)))
            CubeBundle.UpdateLeaves(Path.Combine(_paths.CubeRegion, CubeBundle.LeafFileName(frame.Key)), frame.Key,
                frame.ToDictionary(k => k, _ => new List<LeafSection> { new(LeafKind.Heights, 1, 0, new byte[64]) }), [LeafKind.Heights]);
    }

    private void Downloaded(params TileId[] tiles)
    {
        Directory.CreateDirectory(_paths.AltiDir);
        foreach (var t in tiles) File.WriteAllText(Path.Combine(_paths.AltiDir, $"swissalti3d_2019_{t.E}-{t.N}_0.5_2056_5728.xyz.zip"), "");
    }

    [Fact]
    public void AFreshMachineBuildsTheLeavesAndNoLv95Tiles()
    {
        var steps = Plan(Pick(2499, 1116, 2500, 1117));
        var running = Running(steps);
        // none of the sources is here yet: the steps that read swissTLM3D still run, since this run downloads it
        foreach (var title in new[] { "Download terrain tiles", "Download swissTLM3D", "Unpack swissTLM3D", "Cube heights", "Cube roads", "Cube buildings",
            "Cube road sources", "Cube places", "Cube road network", "Cube land cover", "Cube water", "Cube cover from the network", "Cube trees", "Cube addresses", "Cube region files" })
            Assert.Contains(title, running);
        Assert.Empty(running.Intersect(Planner.Lv95Steps));
        // the names the skip goes by are the steps' own
        Assert.Empty(Planner.Lv95Steps.Except(steps.Select(s => s.Title)));
        Assert.True(steps.Single(s => s.Title == "Cube heights").DiskBytes > 0);
    }

    [Fact]
    public void TheLeavesAddressesAreSkippedWhenNothingBringsTheRegister()
    {
        var steps = Plan(Pick(2499, 1116, 2500, 1117), layers: new SetupState().Layers & ~(Layers.Cadastre | Layers.Places));
        Assert.Contains("no register", steps.Single(s => s.Title == "Cube addresses").Skip);
        Assert.Contains("Cube buildings", Running(steps));
    }

    [Fact]
    public void EveryStepTheGameRunsNeedsNoRepository()
    {
        var all = SetupStateLayers() | Layers.Osm | Layers.Pistes | Layers.Fields | Layers.Routes;
        var steps = Plan(Pick(2499, 1116, 2500, 1117), layers: all);
        Assert.Contains("repository", steps.Single(s => s.Title == "Cube timetabled lines").Skip);
        Assert.Contains("repository", steps.Single(s => s.Title == "Download timetable").Skip);
        Assert.Equal("built into the game", steps.Single(s => s.Title == "Prepare processing tools").Skip);
        Assert.Contains("Cube ski slopes", Running(steps));
        Assert.Contains("Cube farm fields", Running(steps));
        // the flat world's LV95 build in the game has the same gap
        Assert.Contains("repository", Plan(Pick(2499, 1116, 2500, 1117), layers: all.For(flat: true)).Single(s => s.Title == "Timetabled lines").Skip);

        static Layers SetupStateLayers() => new SetupState().Layers;
    }

    [Fact]
    public void ATownIsEstimatedSlowerThanTheAlps()
    {
        TileId[] geneva = [new(2499, 1117), new(2500, 1117)], alps = [new(2645, 1142), new(2646, 1142)];
        Assert.InRange(Country.BuiltDensity(geneva[0]), 2, 5);
        Assert.InRange(Country.BuiltDensity(alps[0]), 0, 0.2);
        // two tiles of Geneva took 22 minutes on a busy machine, all of it but seconds in the junctions
        Assert.InRange(Planner.NetworkSeconds(Country, geneva), 300, 1500);
        Assert.InRange(Planner.NetworkSeconds(Country, alps), 30, 60);
        Assert.Equal(0, Planner.NetworkSeconds(Country, []));
    }

    [Fact]
    public void AStateSavedBeforeTheEarthWorldBuildsLeavesOnResume()
    {
        Directory.CreateDirectory(_paths.Temp);
        // as the version before wrote it: the layers as a number (terrain, roads, buildings, cadastre, places), no Version
        File.WriteAllText(_paths.StateFile, """
            { "Tiles": ["2499-1116"], "Layers": 47, "FeaturesDone": { "2499-1116": 6 }, "GwrCantons": ["ge"], "JunctionsDone": ["2499-1116"], "LastRun": null }
            """);
        // and its LV95 tile is built
        Directory.CreateDirectory(_paths.Chunks);
        File.WriteAllText(Path.Combine(_paths.Chunks, "manifest.json"),
            new TerrainManifest { Tiles = { new ManifestTile { E = 2499, N = 1116 } } }.ToJson());

        var state = SetupState.Load(_paths);
        Assert.Equal(47, (int)(state.Layers & ~LayerSets.Earth));
        Assert.True(state.Layers.BuildsLeaves());
        Assert.False(state.Layers.BuildsLv95());
        Assert.Equal(["ge"], state.GwrCantons);

        var local = LocalState.Scan(_paths);
        Assert.Contains(new TileId(2499, 1116), local.Built);
        Assert.DoesNotContain(new TileId(2499, 1116), local.Ready);
        Assert.Contains("Cube heights", Running(Plan(Pick(2499, 1116, 2499, 1116), state)));
        // the flat rollback still finds it
        Assert.Contains(new TileId(2499, 1116), LocalState.Scan(_paths, flat: true).Ready);
    }

    [Fact]
    public void AChosenLv95BuildSurvivesSaving()
    {
        var state = new SetupState { Layers = Layers.Terrain | Layers.Roads };
        state.Save(_paths);
        Assert.Equal(Layers.Terrain | Layers.Roads, SetupState.Load(_paths).Layers);
        var running = Running(Plan(Pick(2499, 1116, 2499, 1116)));
        Assert.Contains("Build terrain", running);
        Assert.DoesNotContain(running, t => t.StartsWith("Cube"));
    }

    [Fact]
    public void ReadyMeansEveryLeafIsThereAndNoRunStoppedOverIt()
    {
        var a = new TileId(2499, 1116);
        WriteLeaves([a]);
        Assert.Equal([a], LocalState.Scan(_paths).Ready);     // not its neighbours, which share only some
        Assert.Empty(Running(Plan(Pick(2499, 1116, 2499, 1116))));
        Assert.All(Plan(Pick(2499, 1116, 2499, 1116)), s => Assert.NotNull(s.Skip));

        var state = new SetupState { LeavesStarted = { SetupState.Key(a) } };
        state.Save(_paths);
        Assert.Empty(LocalState.Scan(_paths).Ready);
        Assert.Contains("Cube heights", Running(Plan(Pick(2499, 1116, 2499, 1116))));
    }

    [Fact]
    public void ALayerAddedLaterBuildsTheTileAgain()
    {
        var a = new TileId(2499, 1116);
        WriteLeaves([a]);
        var state = new SetupState();
        state.LeavesDone[SetupState.Key(a)] = state.Layers & CubeWork.InLeaves;
        state.Save(_paths);
        Assert.Empty(Running(Plan(Pick(2499, 1116, 2499, 1116))));
        Assert.Contains("Cube ski slopes", Running(Plan(Pick(2499, 1116, 2499, 1116), layers: state.Layers | Layers.Pistes)));
    }

    [Fact]
    public void ASecondRegionTakesTheSourcesOfTheLeavesItShares()
    {
        TileId a = new(2499, 1116), b = new(2500, 1116), far = new(2520, 1140);
        WriteLeaves([a, far]);
        var work = CubeWork.For([b], LocalState.Scan(_paths), new SetupState(), new SetupState().Layers);
        Assert.Equal([b], work.ToBuild);
        Assert.Equal([a], work.Again);     // its zip is gone: without it the shared leaves would lose that side
        Assert.Contains("2 swissALTI3D tiles", Plan(Pick(2500, 1116, 2500, 1116)).Single(s => s.Title == "Download terrain tiles").Detail);
    }

    [Fact]
    public void AStrayDownloadInTheBoxIsNotCalledReady()
    {
        TileId a = new(2499, 1116), corner = new(2500, 1117), c = new(2501, 1118);
        Downloaded(a, corner, c);
        var work = CubeWork.For([a, c], LocalState.Scan(_paths), new SetupState(), new SetupState().Layers);
        Assert.Equal([corner], work.Partly);
        Assert.Empty(work.Again);
    }

    /// <summary>The other stages take a leaf by its centre, the heights stage by any point under it: the box must give both the same.</summary>
    [Fact]
    public void TheBoxHoldsTheCentreOfEveryLeafUnderTheTiles()
    {
        var sel = Pick(2499, 1116, 2503, 1119);
        var box = CubeWork.For(sel.Tiles, LocalState.Scan(_paths), new SetupState(), new SetupState().Layers).Box!.Value;
        foreach (var leaf in FrameDriver.LeavesUnderLv95(sel.Tiles, LeafCoverage.Level))
            Assert.True(CubeRoadStage.InBox(leaf, box), leaf.ToString());
    }

    [Fact]
    public void ABundleIsReplacedWhileItIsBeingRead()
    {
        WriteLeaves([new TileId(2499, 1116)]);
        string path = Directory.EnumerateFiles(_paths.CubeRegion, "*.cubl").First();
        var reader = File.OpenRead(path);   // as the game's reads: no sharing for a delete
        Task.Delay(300).ContinueWith(_ => reader.Dispose());
        var before = LeafCoverage.Read(_paths.CubeRegion);
        WriteLeaves([new TileId(2499, 1116)]);
        Assert.Equal(before, LeafCoverage.Read(_paths.CubeRegion));
        Assert.Empty(Directory.EnumerateFiles(_paths.CubeRegion, "*.tmp"));
    }

    [Fact]
    public void AKeptSurfaceIsDroppedForTheLeavesBuiltAgain()
    {
        string dir = Path.Combine(_dir, "surface");
        var leaves = FrameDriver.LeavesUnderLv95([new TileId(2499, 1116)], LeafCoverage.Level).GroupBy(k => k.AncestorAt(9)).First();
        var store = new LeafStore(dir, 9);
        store.Keep(leaves.Key, leaves.ToDictionary(k => k, _ => new LeafSection(LeafKind.Heights, 1, 0, new byte[64])));
        var gone = leaves.First();
        store.Drop(leaves.Key, new HashSet<CubeKey> { gone });
        Assert.False(store.Has(gone));
        Assert.All(leaves.Skip(1), k => Assert.True(store.Has(k)));
    }

    [Fact]
    public void RegionFilesOfTheTwoBuildsReadAsOne()
    {
        static PoiRecord Poi(ulong hash, string canton, string name) => new() { Hash = hash, Kind = PoiKind.Peak, Tier = 1, Canton = canton, Name = name, E = 2_500_000, N = 1_117_000 };
        var first = new PoiData();
        first.Cantons.Add(new PoiCanton("GE", 1, 0, 10));
        first.Pois.Add(Poi(1, "GE", "A"));
        var second = new PoiData();
        second.Cantons.Add(new PoiCanton("GE", 2, 0, 12));
        second.Cantons.Add(new PoiCanton("VD", 1, 0, 5));
        second.Pois.AddRange([Poi(1, "GE", "A"), Poi(2, "GE", "B"), Poi(3, "VD", "C")]);
        byte[] a = PoiFile.Encode(first), b = PoiFile.Encode(second);
        var both = PoiFile.Decode(RegionMerge.Pois(a, b)!);
        Assert.Equal(["A", "B", "C"], both.Pois.Select(p => p.Name));
        Assert.Equal([new PoiCanton("GE", 2, 0, 12), new PoiCanton("VD", 1, 0, 5)], both.Cantons);
        Assert.Same(b, RegionMerge.Pois(null, b));
        Assert.Same(a, RegionMerge.Pois(a, null));
    }
}
