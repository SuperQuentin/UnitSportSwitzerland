using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The tile formats the preprocessor writes and the game reads (both through TerrainFormat):
/// a round trip here is the contract between the two.
/// </summary>
public class TerrainFormatTests
{
    private static readonly TileId Id = new(2579, 1109);

    private static string IndexJson(int version, double e, double n) =>
        new TerrainManifest { FormatVersion = version, SuggestedOriginLv95 = new Lv95Point { E = e, N = n } }.ToJson();

    [Fact]
    public void Cached_index_of_another_origin_leaves_the_height_format_alone()
    {
        ChunkFormat.Use(2);
        try
        {
            Assert.Null(TerrainManifest.ReadForOrigin(IndexJson(3, 2600000, 1200000), 2579000, 1109000, false, out var why));
            Assert.Contains("another origin", why);
            Assert.Equal(2, ChunkFormat.Version);

            // no local map (a fresh clone): the saved index names the format
            var same = TerrainManifest.ReadForOrigin(IndexJson(3, 2579000, 1109000), 2579000, 1109000, false, out why);
            Assert.NotNull(same);
            Assert.Null(why);
            Assert.Equal(3, ChunkFormat.Version);
        }
        finally { ChunkFormat.Use(2); }
    }

    [Fact]
    public void Cached_index_in_another_height_format_than_the_local_map_is_ignored()
    {
        ChunkFormat.Use(2);
        try
        {
            Assert.Null(TerrainManifest.ReadForOrigin(IndexJson(3, 2579000, 1109000), 2579000, 1109000, true, out var why));
            Assert.Contains("v3", why);
            Assert.Contains("v2", why);
            Assert.Equal(2, ChunkFormat.Version);

            // the local map's own format still merges
            Assert.NotNull(TerrainManifest.ReadForOrigin(IndexJson(2, 2579000, 1109000), 2579000, 1109000, true, out why));
            Assert.Null(why);
        }
        finally { ChunkFormat.Use(2); }
    }

    private static ushort[] RandomHeights(int size, int seed)
    {
        var rng = new Random(seed);
        var h = new ushort[size * size];
        for (int i = 0; i < h.Length; i++) h[i] = (ushort)rng.Next(0, 65536);
        return h;
    }

    private static T RoundTrip<T>(Action<Stream> write, Func<Stream, T> read)
    {
        using var ms = new MemoryStream();
        write(ms);
        ms.Position = 0;
        var result = read(ms);
        Assert.Equal(ms.Length, ms.Position); // the reader consumed exactly what was written
        return result;
    }

    [Theory]
    [InlineData(2579000.0, 1109000.0, 2579, 1109)]
    [InlineData(2579999.999, 1109999.999, 2579, 1109)]
    [InlineData(2580000.0, 1110000.0, 2580, 1110)]
    public void TileId_FromLv95_floors_to_the_owning_kilometre(double e, double n, int te, int tn)
    {
        var id = TileId.FromLv95(e, n);
        Assert.Equal(new TileId(te, tn), id);
        Assert.True(e >= id.MinE && e < id.MinE + 1000 && n >= id.MinN && n < id.MaxN);
    }

    [Fact]
    public void TileId_ToString_matches_the_file_names()
    {
        Assert.Equal("2579_1109", Id.ToString());
        Assert.Equal("chunk_2579_1109.terr", ChunkFormat.ChunkFileName(Id));
        Assert.Equal("cover_2579_1109.cover", CoverFormat.FileName(Id));
    }

    [Fact]
    public void SwissProjection_matches_the_swisstopo_reference_point()
    {
        // swisstopo's worked example: 46 02 38.87 N, 8 43 49.79 E -> E 2 700 000, N 1 100 000 (within 1 m)
        var (e, n) = SwissProjection.ToLv95(46 + 2 / 60.0 + 38.87 / 3600, 8 + 43 / 60.0 + 49.79 / 3600);
        Assert.InRange(e, 2699999.0, 2700001.0);
        Assert.InRange(n, 1099999.0, 1100001.0);
    }

    [Theory]
    [InlineData(46.9480, 7.4474, 1.0)]   // Bern
    [InlineData(46.5197, 6.6323, 1.0)]   // Lausanne
    [InlineData(45.9766, 7.6586, 1.0)]   // Matterhorn
    [InlineData(47.6950, 8.6380, 1.0)]   // Schaffhausen
    // Veigy-Foncenex, France: outside Switzerland the inverse formula drifts ~1.5 m (measured)
    [InlineData(46.2380, 6.3010, 2.0)]
    public void SwissProjection_round_trips_within_tolerance(double lat, double lon, double tolM)
    {
        var (e, n) = SwissProjection.ToLv95(lat, lon);
        var (lat2, lon2) = SwissProjection.ToWgs84(e, n);
        var (e2, n2) = SwissProjection.ToLv95(lat2, lon2);
        Assert.True(Math.Abs(e2 - e) < tolM && Math.Abs(n2 - n) < tolM, $"drift {e2 - e:F3} / {n2 - n:F3} m");
    }

    [Fact]
    public void Quantize_clamps_and_round_trips_within_half_a_step()
    {
        Assert.Equal(0, ChunkFormat.Quantize(-50));
        Assert.Equal(65535, ChunkFormat.Quantize(99999));
        foreach (double m in new[] { 0.0, 372.4, 1234.56, 4634.0 })
            Assert.InRange(ChunkFormat.Dequantize(ChunkFormat.Quantize(m)) - m, -ChunkFormat.HeightScale / 2, ChunkFormat.HeightScale / 2);
    }

    [Fact]
    public void Legacy_encoding_decodes_exactly_as_before_the_wide_format()
    {
        // version 2: metres = q * 4700 / 65535, no offset; these are the values every Swiss tile on disk means
        var legacy = HeightEncoding.Legacy;
        Assert.Equal(2, legacy.Version);
        foreach (ushort q in new ushort[] { 0, 1, 4096, 31337, 65534, 65535 })
            Assert.Equal(q * (4700.0 / 65535.0), legacy.Dequantize(q));
        Assert.Equal(4700.0 / 65535.0, ChunkFormat.HeightScale);
        Assert.Equal(0, legacy.Quantize(-10));          // below the range clamps, as it always did
        Assert.Equal(65535, legacy.Quantize(4806));     // Mont Blanc is clipped in the old format
        Assert.Equal(legacy.Quantize(1234.5), ChunkFormat.Quantize(1234.5));
    }

    [Fact]
    public void Wide_encoding_holds_mont_blanc_and_land_below_sea_level()
    {
        var wide = HeightEncoding.Wide;
        Assert.Equal(3, wide.Version);
        Assert.Equal((-50.0, 4900.0), (wide.MinM, wide.MaxM));
        Assert.Equal(4950.0 / 65535.0, wide.Scale);
        foreach (double m in new[] { -10.0, -1.7, 0.0, 372.14, 4806.0, 4807.9 })
            Assert.InRange(wide.Dequantize(wide.Quantize(m)) - m, -wide.Scale / 2, wide.Scale / 2);
        Assert.Equal(0, wide.Quantize(-50));
        Assert.Equal(0, wide.Quantize(-500));
        Assert.Equal(65535, wide.Quantize(4900));
        Assert.Equal(65535, wide.Quantize(9000));
        Assert.True(wide.Quantize(-10) > 0 && wide.Dequantize(wide.Quantize(-10)) < 0);
        Assert.True(wide.Scale < 0.08); // under 8 cm a step
    }

    [Fact]
    public void Wide_chunk_round_trips_and_is_told_apart_from_a_legacy_one()
    {
        var wide = HeightEncoding.Wide;
        var heights = new ushort[ChunkFormat.GridSize * ChunkFormat.GridSize];
        heights[0] = wide.Quantize(4806);
        heights[1] = wide.Quantize(-10);
        heights[2] = wide.Quantize(0);
        for (int i = 3; i < heights.Length; i++) heights[i] = (ushort)(i * 7);
        var grid = new ChunkGrid(Id, heights, (float)wide.Dequantize(heights.Min()), (float)wide.Dequantize(heights.Max()));

        using var ms = new MemoryStream();
        ChunkCodec.Encode(grid, ms, wide);
        var bytes = ms.ToArray();
        Assert.Equal(3, BitConverter.ToUInt16(bytes, 4)); // the version word of the 32-byte header
        Assert.Equal(ChunkFormat.HeaderSize + heights.Length * 2, bytes.Length); // same size as a v2 tile

        var back = ChunkCodec.Decode(new MemoryStream(bytes), out var found);
        Assert.Equal(3, found.Version);
        Assert.Equal(heights, back.Heights);
        Assert.InRange(found.Dequantize(back.Heights[0]), 4805.96, 4806.04);
        Assert.InRange(found.Dequantize(back.Heights[1]), -10.04, -9.96);

        // the same call on a v2 tile says v2; neither touches the process-wide choice
        using var old = new MemoryStream();
        ChunkCodec.Encode(grid, old, HeightEncoding.Legacy);
        ChunkCodec.Decode(new MemoryStream(old.ToArray()), out var oldFound);
        Assert.Equal(2, oldFound.Version);
        Assert.Throws<InvalidDataException>(() => HeightEncoding.ForVersion(4));
    }

    [Fact]
    public void Manifest_names_its_height_encoding()
    {
        var json = new TerrainManifest().ToJson();
        var back = TerrainManifest.FromJson(json);
        Assert.Equal(ChunkFormat.HeightScale, back.HeightScale);
        // a manifest from before the wide format has no offset: it reads as 0, the version-2 meaning
        var old = TerrainManifest.FromJson("{\"formatVersion\":2,\"heightScale\":0.0717}");
        Assert.Equal(2, old.FormatVersion);
        Assert.Equal(0.0, old.HeightOffsetM);
    }

    [Fact]
    public void Chunk_round_trips_bit_identical()
    {
        var grid = new ChunkGrid(Id, RandomHeights(ChunkFormat.GridSize, 1), 372.5f, 1680.25f);
        var back = RoundTrip(s => ChunkCodec.Encode(grid, s), ChunkCodec.Decode);
        Assert.Equal(grid.Id, back.Id);
        Assert.Equal(1, back.Stride);
        Assert.Equal(grid.MinHeight, back.MinHeight);
        Assert.Equal(grid.MaxHeight, back.MaxHeight);
        Assert.Equal(grid.Heights, back.Heights);
    }

    [Fact]
    public void Coarse_chunk_round_trips_and_keeps_the_full_grid_vertices()
    {
        var full = new ChunkGrid(Id, RandomHeights(ChunkFormat.GridSize, 2), 0, 1);
        var coarse = full.Decimate(ChunkFormat.CoarseStride);
        var back = RoundTrip(s => ChunkCodec.Encode(coarse, s), ChunkCodec.Decode);
        Assert.Equal(ChunkFormat.CoarseStride, back.Stride);
        Assert.Equal(101, back.Size);
        // decimation, not averaging: every kept vertex is the full grid's own, edges included
        foreach (int r in new[] { 0, 10, 500, 990, 1000 })
            foreach (int c in new[] { 0, 20, 730, 1000 })
                Assert.Equal(full.HeightAt(c, r), back.HeightAt(c, r));
    }

    [Fact]
    public void Chunk_written_with_stride_zero_reads_as_full_resolution()
    {
        var grid = new ChunkGrid(Id, RandomHeights(ChunkFormat.GridSize, 3), 0, 1);
        using var ms = new MemoryStream();
        ChunkCodec.Encode(grid, ms);
        var bytes = ms.ToArray();
        bytes[18] = bytes[19] = 0; // files from before the stride word was used
        var back = ChunkCodec.Decode(new MemoryStream(bytes));
        Assert.Equal(1, back.Stride);
        Assert.Equal(grid.Heights, back.Heights);
    }

    [Fact]
    public void Chunk_decode_rejects_bad_magic_and_truncation()
    {
        var grid = new ChunkGrid(Id, RandomHeights(ChunkFormat.GridSize, 4), 0, 1);
        using var ms = new MemoryStream();
        ChunkCodec.Encode(grid, ms);
        var bytes = ms.ToArray();

        var bad = (byte[])bytes.Clone();
        bad[0] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => ChunkCodec.Decode(new MemoryStream(bad)));
        Assert.Throws<EndOfStreamException>(() => ChunkCodec.Decode(new MemoryStream(bytes[..^2])));
    }

    [Fact]
    public void SampleHeight_hits_vertices_exactly_and_mesh_height_follows_the_triangles()
    {
        int n = ChunkFormat.GridSize;
        var h = new ushort[n * n];
        // a non-planar quad at (col 0..1, row 0..1): three corners low, the SE corner high
        h[n + 1] = 1000;
        var grid = new ChunkGrid(Id, h, 0, 100);
        double top = ChunkFormat.Dequantize(1000);
        double sp = ChunkFormat.SpacingM;

        Assert.Equal(top, grid.SampleHeight(Id.MinE + sp, Id.MaxN - sp), 9);
        Assert.Equal(0, grid.SampleHeight(Id.MinE, Id.MaxN), 9);
        // quad centre: bilinear averages the four corners, the rendered mesh lies on the diagonal v10-v01
        Assert.Equal(top / 4, grid.SampleHeight(Id.MinE + sp / 2, Id.MaxN - sp / 2), 9);
        Assert.Equal(0, grid.SampleMeshHeight(Id.MinE + sp / 2, Id.MaxN - sp / 2), 9);
        // outside the tile clamps to the edge instead of reading out of range
        Assert.Equal(0, grid.SampleHeight(Id.MinE - 50, Id.MaxN + 50), 9);
    }

    [Fact]
    public void ChunkGrid_rejects_a_stride_that_does_not_divide_the_tile()
    {
        Assert.Throws<ArgumentException>(() => new ChunkGrid(Id, new ushort[4], 0, 1, 3));
        var grid = new ChunkGrid(Id, new ushort[ChunkFormat.GridSize * ChunkFormat.GridSize], 0, 1);
        Assert.Throws<InvalidOperationException>(() => grid.Decimate(10).RequireFull("collision"));
    }

    [Fact]
    public void Cover_round_trips_through_deflate()
    {
        var cells = new byte[CoverFormat.Size * CoverFormat.Size];
        var rng = new Random(5);
        for (int i = 0; i < cells.Length; i += 37) cells[i] = (byte)rng.Next(0, (int)CoverClass.Platform + 1);
        using var ms = new MemoryStream();
        CoverFormat.Encode(Id, cells, ms);
        ms.Position = 0;
        Assert.Equal(cells, CoverFormat.Decode(ms));
        Assert.Throws<ArgumentException>(() => CoverFormat.Encode(Id, new byte[10], Stream.Null));
    }

    [Fact]
    public void Water_round_trips_through_deflate()
    {
        var layer = WaterGrid.Dry(Id);
        var rng = new Random(298);
        for (int i = 0; i < layer.Levels.Length; i += 41)
        {
            layer.Levels[i] = (ushort)rng.Next(1, 65536);
            layer.Fetch[i] = (byte)rng.Next(1, 256);
        }
        using var ms = new MemoryStream();
        WaterFormat.Encode(layer, ms);
        ms.Position = 0;
        var back = WaterFormat.Decode(ms); // deflate reads ahead, so no exact-consumption check
        Assert.Equal(Id, back.Id);
        Assert.Equal(layer.Levels, back.Levels);
        Assert.Equal(layer.Fetch, back.Fetch);
        Assert.Equal("water_2579_1109.water", WaterFormat.FileName(Id));
        Assert.Throws<ArgumentException>(() => new WaterGrid(Id, new ushort[10], new byte[10]));
    }

    [Fact]
    public void Water_level_samples_only_the_wet_corners()
    {
        var layer = WaterGrid.Dry(Id);
        int s = WaterGrid.Size;
        ushort q = ChunkFormat.Quantize(372.14);
        // one wet vertex at (10, 20): its cell's other corners are dry
        layer.Levels[20 * s + 10] = q;
        double e = Id.MinE + 10, n = Id.MaxN - 20;
        Assert.True(layer.TrySampleLevel(e + 0.5, n - 0.5, out double level));
        Assert.Equal(ChunkFormat.Dequantize(q), level, 6);
        Assert.True(layer.IsWet(10, 20));
        Assert.False(layer.IsWet(11, 20));
        Assert.Equal(1, layer.WetCount);
        Assert.False(layer.TrySampleLevel(e + 5.5, n - 5.5, out _));

        // a falling river: the level interpolates between wet corners
        layer.Levels[20 * s + 11] = ChunkFormat.Quantize(371.14);
        Assert.True(layer.TrySampleLevel(e + 0.5, n, out level));
        Assert.Equal((ChunkFormat.Dequantize(q) + ChunkFormat.Dequantize(layer.Levels[20 * s + 11])) / 2, level, 6);
        Assert.Equal(255, WaterFormat.QuantizeFetch(1e6));
        Assert.Equal(1, WaterFormat.QuantizeFetch(0));
    }

    [Fact]
    public void Cover_classification_maps_the_tlm_names()
    {
        Assert.Equal(CoverClass.Forest, CoverFormat.Parse("Wald"));
        Assert.Equal(CoverClass.Open, CoverFormat.Parse(null));
        Assert.Equal(CoverClass.Vineyard, CoverFormat.ParseLandUse("Reben"));
        Assert.Equal(CoverClass.PavedArea, CoverFormat.ParseTrafficArea("Gleisareal"));
        // no car park paints a bay grid any more: #499 lays real bays out as geometry, and a
        // world-aligned painted set on top of them read as a second lot at a different angle
        Assert.Equal(SurfacePattern.None, CoverFormat.PatternFor(CoverFormat.ParseTrafficArea("Rastplatzareal")));
        Assert.Equal(SurfacePattern.None, CoverFormat.PatternFor(CoverClass.ParkingPublic));
        Assert.Equal(SurfacePattern.None, CoverFormat.PatternFor(CoverClass.ParkingPrivate));
        // the patterns that are still drawn
        Assert.Equal(SurfacePattern.VineRows, CoverFormat.PatternFor(CoverClass.Vineyard));
        Assert.True(CoverFormat.IsWooded(CoverClass.Shrub));
        Assert.Equal(0f, CoverFormat.TreeDensity(CoverClass.Open));
    }

    [Fact]
    public void Holes_round_trip_including_the_far_corner()
    {
        int last = HoleFormat.QuadsPerSide - 1;
        var cells = new HashSet<int>
        {
            HoleFormat.CellIndex(0, 0), HoleFormat.CellIndex(last, 0), HoleFormat.CellIndex(0, last),
            HoleFormat.CellIndex(last, last), HoleFormat.CellIndex(123, 456),
        };
        var back = RoundTrip(s => HoleFormat.Encode(Id, cells, s), HoleFormat.Decode);
        Assert.Equal(cells, back);
    }

    [Fact]
    public void Trees_round_trip()
    {
        var trees = new List<TreeInstance> { new(0, 512.25f, 999.9f, 18.5f, 0), new(-0.5f, 2000f, 1f, 3f, 255) };
        var back = RoundTrip(s => TreeFormat.Encode(Id, trees, s), TreeFormat.Decode);
        Assert.Equal(trees, back);
        Assert.Empty(RoundTrip(s => TreeFormat.Encode(Id, [], s), TreeFormat.Decode));
    }

    [Fact]
    public void Buildings_round_trip()
    {
        var tile = new BuildingTile
        {
            Id = Id,
            Buildings =
            [
                new Building
                {
                    Kind = (BuildingKind)1, Floors = 3, YearBuilt = 1972, Egid = 190123456, MinY = 450.5f, MaxY = 462f,
                    Triangles = Enumerable.Range(0, 18).Select(i => i * 1.5f).ToArray(),
                },
                new Building { Kind = 0, Triangles = [] },
            ],
        };
        var back = RoundTrip(s => BuildingCodec.Encode(tile, s), BuildingCodec.Decode);
        Assert.Equal(Id, back.Id);
        Assert.Equal(2, back.Buildings.Count);
        var (a, b) = (tile.Buildings[0], back.Buildings[0]);
        Assert.Equal((a.Kind, a.Floors, a.YearBuilt, a.Egid, a.MinY, a.MaxY), (b.Kind, b.Floors, b.YearBuilt, b.Egid, b.MinY, b.MaxY));
        Assert.Equal(a.Triangles, b.Triangles);
        Assert.Equal(2, b.TriangleCount);
        Assert.Empty(back.Buildings[1].Triangles);
    }

    [Fact]
    public void Horizon_round_trips_the_extracted_lattice()
    {
        var grid = new ChunkGrid(Id, RandomHeights(ChunkFormat.GridSize, 6), 0, 1);
        var samples = HorizonFormat.Extract(grid);
        var other = new TileId(2580, 1109);
        var back = RoundTrip(
            s => HorizonFormat.Encode(new Dictionary<TileId, ushort[]> { [Id] = samples, [other] = samples }, s),
            HorizonFormat.Decode);
        Assert.Equal(2, back.Count);
        Assert.True(back.TryGet(Id, out var got));
        Assert.Equal(samples, got);
        // the lattice is a decimation of the grid: the SE corner sample is the SE corner vertex
        int last = HorizonFormat.SamplesPerSide - 1;
        Assert.Equal(grid.HeightMetersAt(ChunkFormat.GridSize - 1, ChunkFormat.GridSize - 1), back.HeightMetersAt(Id, last, last));
        Assert.Empty(back.Water);
    }

    [Fact]
    public void Horizon_carries_the_water_level_and_draws_the_higher_of_bed_and_water()
    {
        var bed = new ushort[HorizonFormat.SamplesPerTile];
        Array.Fill(bed, ChunkFormat.Quantize(330));
        bed[0] = ChunkFormat.Quantize(400);   // a bank above the lake's level
        var water = WaterGrid.Dry(Id);
        Array.Fill(water.Levels, ChunkFormat.Quantize(372.14));
        var levels = HorizonFormat.ExtractWater(water)!;
        Assert.Null(HorizonFormat.ExtractWater(WaterGrid.Dry(Id)));

        using var ms = new MemoryStream();
        HorizonFormat.Encode(new Dictionary<TileId, ushort[]> { [Id] = bed }, ms, new Dictionary<TileId, ushort[]> { [Id] = levels });
        Assert.Equal(HorizonFormat.Version, BitConverter.ToUInt16(ms.ToArray(), 4));
        ms.Position = 0;
        var back = HorizonFormat.Decode(ms);
        Assert.Equal(ms.Length, ms.Position);
        Assert.True(back.TryGet(Id, out var heights));
        Assert.Equal(bed, heights);   // the heights stay the bed: the generated fill blends on them
        Assert.Equal(ChunkFormat.Dequantize(levels[1]), back.SurfaceMetersAt(Id, 1, 0));
        Assert.Equal(400, back.SurfaceMetersAt(Id, 0, 0), 0);
        HorizonIndex.Surface(bed[1], levels, 1, out bool wet);
        Assert.True(wet);

        // no water: still written as version 1, which an older build reads
        using var dry = new MemoryStream();
        HorizonFormat.Encode(new Dictionary<TileId, ushort[]> { [Id] = bed }, dry, new Dictionary<TileId, ushort[]>());
        Assert.Equal(1, BitConverter.ToUInt16(dry.ToArray(), 4));
    }

    [Fact]
    public void Manifest_round_trips_as_camel_case_json()
    {
        var m = new TerrainManifest
        {
            SuggestedOriginLv95 = new Lv95Point { E = 2579500.5, N = 1109500.25 },
            BoundsLv95 = new Lv95Bounds { MinE = 2579000, MinN = 1109000, MaxE = 2581000, MaxN = 1110000 },
            Tiles = [new ManifestTile { E = 2579, N = 1109, Min = 372.5f, Max = 1680.25f }, new ManifestTile { E = 2580, N = 1109 }],
        };
        string json = m.ToJson();
        Assert.Contains("\"suggestedOriginLv95\"", json);
        Assert.Contains($"\"formatVersion\": {ChunkFormat.Version}", json);

        var back = TerrainManifest.FromJson(json);
        Assert.Equal(ChunkFormat.GridSize, back.GridSize);
        Assert.Equal(2579500.5, back.SuggestedOriginLv95.E);
        Assert.Equal(2581000, back.BoundsLv95.MaxE);
        Assert.Equal([Id, new TileId(2580, 1109)], back.Tiles.Select(t => t.Id));
        Assert.Equal(1680.25f, back.Tiles[0].Max);
        Assert.Throws<InvalidDataException>(() => TerrainManifest.FromJson("null"));
    }

    // ---- .road LANE (#353) --------------------------------------------------------------------

    private static RoadTile LaneTile() => new()
    {
        Id = Id,
        Segments = [new RoadSegment { Class = RoadClass.Road, Width = 6, Points = [0, 400, 0, 80, 400, 0] }],
        Signals = [new RoadSignal
        {
            X = 90, Y = 400, Z = 0, Stops = [75, 400, 1.5f, float.NaN, float.NaN, float.NaN],
            Plan = SignalPlan.Build([new SignalArm(Math.PI, true, true, LeftPocket: true), new SignalArm(0, false, true)]),
        }],
        Approaches =
        [
            new RoadApproach
            {
                X = 75, Y = 400, Z = 1.5f, Heading = (float)Math.PI, Signal = 0, SignalArm = 0, Banned = SignalMoves.Right, LaneCentre = 1.5f,
                Lanes =
                [
                    new ApproachLane(0f, 15.5f, 15.5f, SignalMoves.Left, ApproachLaneKind.Car, 4f),
                    new ApproachLane(2.25f, 15.5f, 15.5f, SignalMoves.Left, ApproachLaneKind.Bike, -3f),
                    new ApproachLane(4.5f, 15.5f, 35.5f, SignalMoves.Through | SignalMoves.Right, ApproachLaneKind.Car),
                ],
            },
            new RoadApproach { X = 5, Y = 401, Z = 6, Heading = 1.25f, LaneCentre = 1.2f, Lanes = [new ApproachLane(0f, 0f, 0f, SignalMoves.Left | SignalMoves.Through, ApproachLaneKind.Car)] },
        ],
    };

    private static byte[] Encoded(RoadTile tile)
    {
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        return ms.ToArray();
    }

    /// <summary>Where the LANE section's tag starts in an encoded tile (its version byte is 12 bytes on: tag, length, count).</summary>
    private static int LaneTag(byte[] bytes)
    {
        var tag = System.Text.Encoding.ASCII.GetBytes("LANE");
        for (int i = bytes.Length - 4; i >= 0; i--)
            if (bytes.AsSpan(i, 4).SequenceEqual(tag)) return i;
        throw new InvalidOperationException("no LANE section");
    }

    [Fact]
    public void Road_lane_section_round_trips()
    {
        var tile = LaneTile();
        var back = RoundTrip(s => RoadCodec.Encode(tile, s), RoadCodec.Decode);
        Assert.Equal(2, back.Approaches.Count);
        for (int k = 0; k < 2; k++)
        {
            var (a, b) = (tile.Approaches[k], back.Approaches[k]);
            Assert.Equal((a.X, a.Y, a.Z, a.Heading, a.Signal, a.SignalArm, a.Banned, a.LaneCentre), (b.X, b.Y, b.Z, b.Heading, b.Signal, b.SignalArm, b.Banned, b.LaneCentre));
            Assert.Equal(a.Lanes, b.Lanes);
        }
        Assert.Equal(-1, back.Approaches[1].Signal);
        Assert.Single(back.Signals);
        // a tile with no approach writes no section
        Assert.DoesNotContain("LANE", System.Text.Encoding.ASCII.GetString(Encoded(new RoadTile { Id = Id, Segments = [] })));
    }

    [Fact]
    public void Road_lane_section_of_a_newer_version_is_skipped_and_the_rest_still_reads()
    {
        var bytes = Encoded(LaneTile());
        bytes[LaneTag(bytes) + 12] = RoadApproach.SectionVersion + 1;
        var back = RoundTrip(s => s.Write(bytes), RoadCodec.Decode);
        Assert.Empty(back.Approaches);
        Assert.Single(back.Signals);
        Assert.Single(back.Segments);
    }

    [Fact]
    public void Road_lane_section_is_skipped_by_a_reader_that_does_not_know_it()
    {
        // what a build from before #353 sees: a tag it does not know, skipped by its length
        var bytes = Encoded(LaneTile());
        bytes[LaneTag(bytes) + 3] = (byte)'X';
        var back = RoundTrip(s => s.Write(bytes), RoadCodec.Decode);
        Assert.Empty(back.Approaches);
        Assert.Single(back.Signals);
        // and the older section version (0, never written) is refused like a newer one
        bytes = Encoded(LaneTile());
        bytes[LaneTag(bytes) + 12] = 0;
        Assert.Empty(RoundTrip(s => s.Write(bytes), RoadCodec.Decode).Approaches);
    }

    /// <summary>A sidewalk prop of <paramref name="quads"/> separate 1 m squares, two triangles each.</summary>
    private static RoadAreaProp Squares(int quads)
    {
        var v = new List<float>();
        var idx = new List<ushort>();
        for (int q = 0; q < quads; q++)
        {
            int at = v.Count / 3;
            float x = q % 900 * 1.1f, z = q / 900 * 1.1f;
            v.AddRange([x, 0, z, x + 1, 0, z, x + 1, 0, z + 1, x, 0, z + 1]);
            idx.AddRange([(ushort)at, (ushort)(at + 1), (ushort)(at + 2), (ushort)at, (ushort)(at + 2), (ushort)(at + 3)]);
        }
        return new RoadAreaProp
        {
            Type = AreaPropType.Sidewalk, Variant = 2, Flags = PropFlags.Solid, Height = 0.12f,
            Vertices = v.ToArray(), Indices = idx.ToArray(),
        };
    }

    /// <summary>Edges only one triangle of the prop uses: what the game draws kerb faces along.</summary>
    private static int OutlineEdges(RoadAreaProp p)
    {
        var uses = new Dictionary<(float, float, float, float), int>();
        for (int t = 0; t < p.Indices.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                int a = p.Indices[t + k], b = p.Indices[t + (k + 1) % 3];
                var pa = (p.Vertices[a * 3], p.Vertices[a * 3 + 2]);
                var pb = (p.Vertices[b * 3], p.Vertices[b * 3 + 2]);
                var key = pa.CompareTo(pb) < 0 ? (pa.Item1, pa.Item2, pb.Item1, pb.Item2) : (pb.Item1, pb.Item2, pa.Item1, pa.Item2);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        return uses.Values.Count(n => n == 1);
    }

    [Fact]
    public void AreaProp_over_the_u16_counts_is_split_into_whole_pieces() // #850
    {
        var big = Squares(12000);   // 24 000 triangles, 72 000 indices: over a u16
        var tile = new RoadTile { Id = Id, Segments = [], Flags = RoadTileFlags.Network, AreaProps = [big] };
        var back = RoundTrip(s => RoadCodec.Encode(tile, s), RoadCodec.Decode).AreaProps;

        Assert.True(back.Count > 1);
        Assert.All(back, p =>
        {
            Assert.True(p.Indices.Length <= ushort.MaxValue && p.Indices.Length % 3 == 0);
            Assert.Equal((big.Type, big.Variant, big.Flags, big.Height), (p.Type, p.Variant, p.Flags, p.Height));
            Assert.All(p.Indices, i => Assert.True(i < p.Vertices.Length / 3));
        });
        Assert.Equal(big.Indices.Length, back.Sum(p => p.Indices.Length));
        Assert.Equal(OutlineEdges(big), back.Sum(OutlineEdges));   // no kerb along a cut
    }

    [Fact]
    public void AreaProp_that_fits_is_written_unchanged() // #850
    {
        var small = Squares(300);
        var tile = new RoadTile { Id = Id, Segments = [], Flags = RoadTileFlags.Network, AreaProps = [small] };
        var back = Assert.Single(RoundTrip(s => RoadCodec.Encode(tile, s), RoadCodec.Decode).AreaProps);
        Assert.Equal(small.Vertices, back.Vertices);
        Assert.Equal(small.Indices, back.Indices);
    }
}
