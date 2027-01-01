using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Sink for an in-process caller (the game, building terrain tiles with no .NET SDK and no
/// subprocess) that wants progress without scraping it back out of stdout text, the way
/// MapSetup's subprocess runner does today (tools/MapCore/Pipeline.cs: CounterLine/BatchLine).
/// </summary>
public interface IPreprocessorLog
{
    /// <summary>A line the tool would have printed.</summary>
    void Line(string text);

    /// <summary>Fraction of the current stage, 0..1, and what it is working on.</summary>
    void Progress(string stage, double fraction);
}

/// <summary>
/// Library entry point: runs the same argument-driven pipeline the CLI (<c>Program.cs</c>) runs,
/// for the same argument strings, but in-process — with a <see cref="CancellationToken"/> the
/// caller can cancel and an <see cref="IPreprocessorLog"/> it can read progress from instead of a
/// subprocess's stdout. The CLI itself is now a thin wrapper around <see cref="RunAsync"/>, so
/// there is exactly one definition of what each flag does and what exit code means success.
/// </summary>
public static partial class Preprocessor
{
    public static Task<int> RunAsync(IReadOnlyList<string> args, IPreprocessorLog? log = null, CancellationToken ct = default)
    {
        if (log == null) return RunCoreAsync(args, null, ct);
        return RunWithLogAsync(args, log, ct);
    }

    private static async Task<int> RunWithLogAsync(IReadOnlyList<string> args, IPreprocessorLog log, CancellationToken ct)
    {
        // Every stage below (TerrainBuild, WaterStage, RoadStage, ...) still writes to
        // Console.Out/Error directly, exactly as the CLI does — they are shared code, and there is
        // one definition of what they print. Redirecting the console for the duration of this call
        // is what turns those same lines into Line/Progress callbacks instead of text on a stream
        // the caller does not own, without touching a single stage file. Console.Out/Error are
        // process-wide, so this assumes the game does not call RunAsync with a non-null log
        // concurrently from two threads at once; sequential calls are fine, since the previous
        // writer is always restored before this returns.
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var writer = new LogWriter(log);
        Console.SetOut(writer);
        Console.SetError(writer);
        try
        {
            return await RunCoreAsync(args, writer, ct);
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    // swissALTI3D XYZ zips -> .terr chunk files + manifest.json
    // Usage:
    //   dotnet run --project tools/TerrainPreprocessor -c Release -- --in <dir> [--in <dir> ...] --out terrain_chunks
    //       [--temp <cache dir>] [--jobs N] [--io-jobs N] [--force] [--fresh] [--verify] [--dump-png <dir>]
    //   ... --out terrain_chunks --photos [--tiles-file f] [--io-jobs N] [--force]   (SWISSIMAGE, PhotoStage)
    // --in is searched recursively and may be repeated (sources can live on any drive); the build is
    // incremental — see TerrainBuild.
    private static async Task<int> RunCoreAsync(IReadOnlyList<string> args, LogWriter? writer, CancellationToken ct)
    {
        int rc = await RunPassAsync(args, writer, ct);
        // every pass that writes tiles ends with their content hashes in the manifest (#924), so a
        // fresh build carries them; incremental, so a pass that changed a few tiles reads only those
        if (rc != 0 || !HashesAfter(args, out string outDir, out string tempDir, out int ioJobs)) return rc;
        if (writer != null) writer.Stage = "hash";
        return ManifestHashStage.Run(outDir, tempDir, ioJobs, ct);
    }

    /// <summary>
    /// Whether a successful run with <paramref name="args"/> may have changed tiles, so the manifest's
    /// hashes are brought up to date after it: a run with <c>--out</c> and a manifest there, not
    /// <c>--no-hash</c>, not <c>--manifest-hash</c> itself, nor a pass that writes nothing under it.
    /// </summary>
    private static bool HashesAfter(IReadOnlyList<string> args, out string outDir, out string tempDir, out int ioJobs)
    {
        outDir = tempDir = "";
        ioJobs = 4;
        string? o = null, t = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--out" when i + 1 < args.Count: o = args[++i]; break;
                case "--temp" when i + 1 < args.Count: t = args[++i]; break;
                case "--io-jobs" when i + 1 < args.Count && int.TryParse(args[i + 1], out int n): ioJobs = n; i++; break;
                case "--no-hash" or "--manifest-hash" or "--osm-check" or "--fields-check" or "--export-route-keys"
                    or "--dem-check" or "--rgealti-check" or "--dem-probe"
                    or "--osm-overlay" or "--motorway-signs" or "--landings-file" or "--airports-file" or "--sitg-signs"
                    or "--pois" or "--pois-file" or "--poisstats" or "--wikidata" or "--venues" or "--shooting-ranges" or "--givers" or "--npc-areas" or "--transit" or "--transit-check"
                    or "--addresses":
                    return false;
            }
        }
        if (o == null || !File.Exists(Path.Combine(o, "manifest.json"))) return false;
        outDir = o;
        tempDir = t ?? o.TrimEnd('/', '\\') + "_temp";
        return true;
    }

    private static async Task<int> RunPassAsync(IReadOnlyList<string> args, LogWriter? writer, CancellationToken ct)
    {
        // what the cadastral land cover reader makes of a file (#3565), writing nothing; before --cube-box's owners
        if (CadastreCheck.Wants(args)) return CadastreCheck.Run(args);
        // a cube region against the LV95 build of the same ground (#1507); before --cube, which it also takes
        if (CubeCompare.Wants(args)) return CubeCompare.Run(args, ct);
        // the road stage on work frames (#1507, G2 B3 PR 2), over a --cube region's heights; before --cube
        if (CubeRoadStage.Wants(args)) return await CubeRoadStage.RunAsync(args, ct);
        // RoadGen's network stage on work frames (#1507, G2 B3 4b), over the road stage's raw kinds
        if (CubeNetworkStage.Wants(args)) return CubeNetworkStage.Run(args);
        // the cover on work frames (#1507, G2 B3 PR 5a), over a --cube region's heights
        // the cover passes after the network stage (#1507, G2 B3 PR 5c); before --cube-cover, whose flag it contains
        if (CubeCoverNetworkStage.Wants(args)) return CubeCoverNetworkStage.Run(args, ct);
        // trees on work frames (#1507, G2 B3 PR 5b), over a region's cover and roads
        if (CubeTreesStage.Wants(args)) return CubeTreesStage.Run(args, ct);
        // the realistic engine's cover correction (#3565), after the cover passes and before the trees
        if (CubeSurfaceCoverStage.Wants(args)) return CubeSurfaceCoverStage.Run(args, ct);
        if (CubeCoverStage.Wants(args)) return CubeCoverStage.Run(args, ct);
        // the farm fields on work frames (#1507, G2 B3 row 7)
        if (CubeFieldStage.Wants(args)) return CubeFieldStage.Run(args);
        // the entrances' addresses on work frames (#2707)
        if (CubeAddressStage.Wants(args)) return CubeAddressStage.Run(args);
        // every lift of Switzerland with its stations, for the game to embed, and their survey (#3383)
        if (RopewayStage.Wants(args)) return RopewayStage.Run(args);
        // the ski slopes on work frames (#1507, G2 B3 row 7)
        if (CubePisteStage.Wants(args)) return CubePisteStage.Run(args);
        // the region-wide files in Earth positions (#1507, G2 B3 row 8)
        if (args.Contains("--airport-sites")) return AirportStage.RunSites(args);
        if (CubeRegionFiles.Wants(args)) return CubeRegionFiles.Run(args);
        if (CubeTestRegion.Wants(args)) return CubeTestRegion.Run(args);
        // two cube regions section by section (#1711, D1's bar)
        if (CubeDigest.Wants(args)) return CubeDigest.Run(args);
        // a built store's lanes per direction against OSM (#3360), offline
        if (LaneAudit.Wants(args)) return LaneAudit.Run(args);
        if (CubeProfileStage.Wants(args)) return CubeProfileStage.Run(args);
        // lake and river beds on work frames (#1507, G2 B3 PR 6), over a --cube region's heights and cover
        if (CubeWaterStage.Wants(args)) return CubeWaterStage.Run(args, ct);
        // the cube-sphere tiler (#1443, G1): its own options, beside the LV95 build
        if (CubeBuildingStage.Wants(args)) return await CubeBuildingStage.RunAsync(args, ct);
        // ground grading of the realistic engine (#3565): pads under buildings, the town ground between the roads
        if (CubeGradeStage.Wants(args)) return CubeGradeStage.Run(args, ct);
        // venues, shops and place names from OSM for a region built from OSM (#2229, Ontario P7a)
        if (GeoLivingStage.Wants(args)) return GeoLivingStage.Run(args);
        // measured traffic (AADT) for such a region (#2229)
        if (GeoCountStage.Wants(args)) return GeoCountStage.Run(args);
        if (GeoTransitStage.Wants(args)) return GeoTransitStage.Run(args);

        if (CubeStage.Wants(args)) return await CubeStage.RunAsync(args, ct);
        // the globe's coarse levels from ETOPO 2022 (#1430 H4), in the same format
        if (CubeGlobal.Wants(args)) return CubeGlobal.Run(args, ct);
        if (ShapeModel.Wants(args)) return ShapeModel.Run(args);
        if (CubeBody.Wants(args)) return CubeBody.Run(args, ct);
        // and its finer levels averaged from a --cube build's leaves
        if (CubeSwiss.Wants(args)) return CubeSwiss.Run(args, ct);
        if (CubeFeatureStage.Wants(args)) return CubeFeatureStage.Run(args);
        // the levels the game ships, on their own
        if (CubeSubset.Wants(args)) return CubeSubset.Run(args);
        // a timetabled bus line from GTFS, OSM and swissTLM3D into transit_lines.json (#2064)
        if (TransitStage.Wants(args)) return TransitStage.Run(args);

        void SetStage(string stage) { if (writer != null) writer.Stage = stage; }

        var inDirs = new List<string>();
        string? outDir = null, tempDir = null, pngDir = null;
        string? tlmGpkg = null, routeKeys = null, buildingsGpkg = null, gwrPath = null;
        string? exportRouteKeysDir = null;
        var buildingsGdb = new List<string>();
        int? batchSizeArg = null;
        bool verify = false;
        bool roadsOnly = false, noNetwork = false, featuresOnly = false, doCover = false, doPlaces = false, placesOnly = false;
        // --tiles-file: feature passes only touch these tiles ("E-N" in km per line), so adding one valley
        // to a built country does not re-extract every road in it
        string? tilesFile = null;
        // hand-traced cover TLM lacks (see docs/notes/tools/land-cover.md); --cover-only skips the road
        // stage and the network stage after it
        string? coverOverrides = File.Exists("docs/data/cover_overrides.json") ? "docs/data/cover_overrides.json" : null;
        bool coverOnly = false;
        bool coarseOnly = false, horizonOnly = false, photosOnly = false;
        // lake and river beds + the .water level layer (#298): standalone with --water, and after every
        // cover pass; --bathy points at the swissBATHY3D zips (without it every bed is synthetic)
        bool waterOnly = false;
        string? bathyDir = null;
        // boat landings and harbour jetties (#377): standalone with --landings, and after every water pass
        // run with --tlm (the piers stand on the beds and the still water)
        bool landingsOnly = false;
        // tram stops (#1057): standalone with --tram-stops (needs --out and --tlm), into <out>_temp/tram_stops.tsv for RoadGen
        bool tramStopsOnly = false;
        // railway stations (#2063 phase 5): standalone with --rail-stations (needs --out and --tlm), into <out>_temp/rail_stations.tsv
        bool railStationsOnly = false;
        string? motorwaySignsPbf = null;   // #2196: motorway sign sites from OSM, for RoadGen
        bool sitgSigns = false;   // #1110: canton Geneva's direction signs and gantries (SITG) for RoadGen
        // --landings-file: write landings.json elsewhere (reading a live region without touching it)
        string? landingsFile = null;
        // airports (#422): stands and runways from swissTLM3D and OpenStreetMap (--osm <pbf>) over the built tiles
        bool airportsOnly = false;
        string? airportsFile = null, airportsOsm = null;
        // castles (#859): which solids of the built tiles are castles, into a C# list the game compiles in
        string? castlesFile = null;
        // venues (#1232): bowling centres, cinemas, arcades, restaurants and bars from OSM, into venues.tsv.gz the game embeds
        string? venuesFile = null, shootingRangesFile = null;
        string? shopsFile = null;
        string? streetTreesFile = null;
        // errand givers (#1339): post offices, dairies, Beizen and farms from OSM and the built tiles, into givers.tsv.gz the game embeds
        bool addresses = false, buildingYears = false;
        string? giversFile = null;
        // neighbourhoods and localities for NPCs (#2346): GWR + BFS hectare data into npc_areas.tsv.gz the game embeds
        string? npcAreasFile = null, npcData = null, npcBox = null, npcModel = null, npcModelName = null, npcTexts = null;
        // points of interest (#1224): standalone with --pois (needs --out, --tlm), and after every --places pass
        // given --tlm; --boundaries <swissBOUNDARIES3D gpkg> for the cantons, --osm-pbf for castles
        bool poisOnly = false, poisStats = false, wikidata = false;
        string? poisFile = null, boundariesGpkg = null, atlasCards = null;
        var pngCrops = new List<(double E, double N, int Size)>();
        bool force = false, fresh = false, hashOnly = false;
        string? franceBox = null;
        // the neighbours' terrain (#936, #965): their DEMs for the LV95 tiles swissALTI3D lacks, in a box (km).
        // --dem <grid>,<dir>[,<dz m>] is repeatable; --rgealti <dir> [--rgealti-dz m] is --dem lambert93,<dir>,<dz>
        var demArgs = new List<string>();
        string? rgeAltiDir = null, demBox = null;
        double rgeAltiDz = 0;
        bool demCheck = false, demReparse = false;
        int demCacheMb = 384, demMinProbes = 13;
        bool demPlan = false;
        var demProbes = new List<(double E, double N)>();
        // optional OpenStreetMap overlay (#118): a region-wide intermediate for the road network stage
        string? osmPbf = null;
        bool osmCheck = false;
        // real farm fields (#494): federal LWB land use per canton from <dir>, OSM fallback for the gated cantons
        string? fieldsDir = null, osmFieldsPbf = null;
        bool fieldsCheck = false;
        // ski slopes (#887): OSM piste:type from --osm-pbf, pistes_E_N.pst per manifest tile
        bool pistes = false, pistesCheck = false;
        int jobs = Environment.ProcessorCount;
        int ioJobs = 4;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--in": inDirs.Add(args[++i]); break;
                case "--out": outDir = args[++i]; break;
                case "--temp": tempDir = args[++i]; break;
                case "--dump-png": pngDir = args[++i]; break;
                case "--tlm": tlmGpkg = args[++i]; break;
                case "--route-keys": routeKeys = args[++i]; break;
                // #537: build route_keys.sqlite from the ASTRA FileGDBs, with no GDAL
                case "--export-route-keys": exportRouteKeysDir = args[++i]; break;
                case "--buildings": buildingsGpkg = args[++i]; break;
                // #537: read the swissBUILDINGS3D FileGDB zips directly, with no GDAL export first.
                // Repeatable, and globs are expanded by the caller (one zip per map sheet).
                case "--buildings-gdb": buildingsGdb.Add(args[++i]); break;
                case "--batch-size": batchSizeArg = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--gwr": gwrPath = args[++i]; break;
                case "--cover": doCover = true; break;
                case "--cover-only": doCover = coverOnly = featuresOnly = true; break;
                case "--cover-overrides": coverOverrides = args[++i]; break;
                case "--places": doPlaces = true; break;
                // the place index alone: --places with --tlm (for summits) would otherwise re-run roads
                case "--places-only": doPlaces = placesOnly = true; featuresOnly = true; break;
                case "--tiles-file": tilesFile = args[++i]; break;
                case "--roads-only": roadsOnly = true; break;
                // the raw roads alone, no network stage: the reference a cube road stage is compared with (#1507)
                case "--no-network": noNetwork = true; break;
                case "--features-only": featuresOnly = true; break;
                case "--coarse": coarseOnly = true; break;
                case "--horizon": horizonOnly = true; break;
                case "--water": waterOnly = true; break;
                case "--landings": landingsOnly = true; break;
                case "--tram-stops": tramStopsOnly = true; break;
                case "--rail-stations": railStationsOnly = true; break;
                case "--sitg-signs": sitgSigns = true; break;
                case "--landings-file": landingsFile = args[++i]; break;
                case "--airports": airportsOnly = true; break;
                case "--airports-file": airportsFile = args[++i]; break;
                case "--castles": castlesFile = args[++i]; break;
                case "--venues": venuesFile = args[++i]; break;
                case "--shooting-ranges": shootingRangesFile = args[++i]; break;
                case "--shops": shopsFile = args[++i]; break;
                case "--streettrees": streetTreesFile = args[++i]; break;
                case "--givers": giversFile = args[++i]; break;
                case "--addresses": addresses = true; break;
                case "--building-years": buildingYears = true; break;
                case "--npc-areas": npcAreasFile = args[++i]; break;
                case "--npc-data": npcData = args[++i]; break;
                case "--npc-box": npcBox = args[++i]; break;
                case "--npc-model": npcModel = args[++i]; break;
                case "--npc-model-name": npcModelName = args[++i]; break;
                case "--npc-texts": npcTexts = args[++i]; break;
                case "--pois": poisOnly = true; break;
                case "--pois-file": poisFile = args[++i]; break;
                case "--poisstats": poisStats = true; break;
                // Wikidata facts for the Atlas cards (#1224): network, so a step of its own after --pois
                case "--wikidata": wikidata = true; break;
                case "--boundaries": boundariesGpkg = args[++i]; break;
                case "--atlas-cards": atlasCards = args[++i]; break;
                case "--osm": airportsOsm = args[++i]; break;
                case "--bathy": bathyDir = args[++i]; break;
                case "--png-crop":
                {
                    var p = args[++i].Split(',');
                    pngCrops.Add((double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture),
                        double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture),
                        p.Length > 2 ? int.Parse(p[2]) : 1500));
                    break;
                }
                case "--photos": photosOnly = true; break;
                case "--verify": verify = true; break;
                case "--france": franceBox = args[++i]; break;
                case "--dem": demArgs.Add(args[++i]); break;
                case "--rgealti": rgeAltiDir = args[++i]; break;
                case "--dem-box": case "--rgealti-box": demBox = args[++i]; break;
                case "--rgealti-dz": rgeAltiDz = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--dem-check": case "--rgealti-check": demCheck = true; break;
                // (#1399) tile height encoding: "wide" = format v3, -50..4900 m (France); "legacy" = v2, 0..4700 m (default)
                case "--height-format":
                    ChunkFormat.Use(args[++i].ToLowerInvariant() switch
                    {
                        "wide" or "3" => ChunkFormat.WideVersion,
                        "legacy" or "2" => ChunkFormat.LegacyVersion,
                        var v => throw new ArgumentException($"--height-format wide|legacy, not {v}"),
                    });
                    break;
                // only these départements of a France tree (RGEALTI_..._D074_... folders), for a test run
                case "--dem-only": ForeignDem.OnlyFolders = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); break;
                // of 25 probe points a new tile needs this many with data (default 13; 1 keeps every border tile, e.g. the Mont Blanc summit)
                case "--dem-min-probes": demMinProbes = int.Parse(args[++i]); break;
                // scan the rasters, pick the tiles, print how many and how long, build nothing
                case "--dem-plan": demPlan = true; break;
                case "--dem-cache-mb": demCacheMb = int.Parse(args[++i]); break;
                // swissALTI3D tiles with foreign data under them are parsed again, so their -9999 gaps
                // (0 m pits before #936) are filled from it; their old .edge files are set aside
                case "--dem-reparse": demReparse = true; break;
                case "--dem-probe":
                {
                    var p = args[++i].Split(',');
                    demProbes.Add((double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)));
                    break;
                }
                case "--osm-overlay": osmPbf = args[++i]; break;
                case "--motorway-signs": motorwaySignsPbf = args[++i]; break;   // #2196
                case "--osm-check": osmCheck = true; break;
                case "--fields": fieldsDir = args[++i]; break;
                case "--osm-pbf": osmFieldsPbf = args[++i]; break;
                case "--fields-check": fieldsCheck = true; break;
                case "--pistes": pistes = true; break;
                case "--pistes-check": pistesCheck = true; break;
                case "--jobs": jobs = int.Parse(args[++i]); break;
                case "--io-jobs": ioJobs = int.Parse(args[++i]); break;
                case "--force": force = true; break;
                case "--fresh": fresh = true; break;
                // the tiles' content hashes into the manifest, nothing else (#924, ManifestHashStage)
                case "--manifest-hash": hashOnly = true; break;
                // no hashing after this pass (RunCoreAsync)
                case "--no-hash": break;
                default:
                    Console.Error.WriteLine($"Unknown argument: {args[i]}");
                    return 2;
            }
        }

        if (osmCheck) return Math.Max(Math.Max(OsmOverlay.SelfCheck(), OsmRail.SelfCheck()), OsmRoads.SelfCheck());   // #2063: the rail overlay too; #2217 OSM's own roads

        // ---- tile content hashes (#924): read only the tiles, add their hashes to the manifest -----
        if (hashOnly)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--manifest-hash requires --out <chunk dir>");
                return 2;
            }
            SetStage("hash");
            return ManifestHashStage.Run(outDir, tempDir ?? outDir.TrimEnd('/', '\\') + "_temp", ioJobs, ct);
        }
        if (fieldsCheck) return FieldStage.SelfCheck();
        if (pistesCheck) return PisteStage.SelfCheck();

        // ---- ski slopes (#887): pistes_E_N.pst per manifest tile, standalone -------------------------
        if (pistes)
        {
            if (outDir == null || osmFieldsPbf == null)
            {
                Console.Error.WriteLine("--pistes requires --out <chunk dir> --osm-pbf <switzerland.osm.pbf> [--tiles-file f]");
                return 2;
            }
            var manifestPath = Path.Combine(outDir, "manifest.json");
            var region = tilesFile != null ? TileId.ReadList(tilesFile).ToHashSet()
                : File.Exists(manifestPath) ? TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToHashSet()
                : new HashSet<TileId>();
            SetStage("pistes");
            return PisteStage.Run(osmFieldsPbf, outDir, region, jobs);
        }

        // ---- farm fields (#494): fields_E_N.fld per manifest tile, standalone -------------------------
        // --gwr (the GWR data.sqlite) tells which OSM fields lie in the cantons without freely published data
        if (fieldsDir != null)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--fields <lwb dir> requires --out <chunk dir> [--osm-pbf <file>] [--gwr <data.sqlite>] [--tiles-file f]");
                return 2;
            }
            var manifestPath = Path.Combine(outDir, "manifest.json");
            var region = tilesFile != null ? TileId.ReadList(tilesFile).ToHashSet()
                : File.Exists(manifestPath) ? TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToHashSet()
                : new HashSet<TileId>();
            SetStage("fields");
            return FieldStage.Run(fieldsDir, osmFieldsPbf, gwrPath, outDir, region, jobs);
        }

        // ---- street trees (#2289): OSM tree points and sampled tree rows, on the ground where tiles are built
        if (streetTreesFile != null)
        {
            if (airportsOsm == null)
            {
                Console.Error.WriteLine("--streettrees <street_trees.tsv.gz> requires --osm <switzerland .osm.pbf> (and --out <chunk dir> for the ground's height)");
                return 2;
            }
            return StreetTreeStage.Run(outDir, airportsOsm, streetTreesFile, jobs);
        }

        // ---- street shops (#2261): OSM shops, pharmacies, banks and post offices; snapped to solids where tiles are built
        if (shopsFile != null)
        {
            if (airportsOsm == null)
            {
                Console.Error.WriteLine("--shops <shops.tsv.gz> requires --osm <switzerland .osm.pbf> (and --out <chunk dir> to snap points onto built solids)");
                return 2;
            }
            return ShopStage.Run(outDir, airportsOsm, shopsFile, jobs);
        }

        // ---- venues (#1232): OSM bowling centres, cinemas, arcades, restaurants, bars; snapped to solids where tiles are built
        if (venuesFile != null)
        {
            if (airportsOsm == null)
            {
                Console.Error.WriteLine("--venues <venues.tsv.gz> requires --osm <switzerland .osm.pbf> (and --out <chunk dir> to snap points onto built solids)");
                return 2;
            }
            return VenueStage.Run(outDir, airportsOsm, venuesFile, jobs);
        }

        // ---- shooting ranges (#2407): swissTLM3D target lines with the firing line facing them
        if (shootingRangesFile != null)
        {
            if (tlmGpkg == null || airportsOsm == null)
            {
                Console.Error.WriteLine("--shooting-ranges <shooting_ranges.tsv.gz> requires --tlm <swisstlm3d .gpkg> and --osm <switzerland .osm.pbf>");
                return 2;
            }
            return ShootingRangeStage.Run(tlmGpkg, airportsOsm, shootingRangesFile, jobs);
        }

        // ---- NPC areas (#2346): neighbourhoods and localities with their figures, tags and descriptions
        if (npcAreasFile != null)
        {
            var box = npcBox?.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (npcData == null || gwrPath == null || box is { Length: not 4 })
            {
                Console.Error.WriteLine("--npc-areas <npc_areas.tsv.gz> requires --npc-data <folder of tools/npc_area_sources.py> --gwr <data.sqlite> [--npc-box E0,N0,E1,N1] [--pois-file pois.bin] [--npc-model URL [--npc-model-name N]] [--npc-texts cache.tsv]");
                return 2;
            }
            return NpcAreaStage.Run(new NpcAreaStage.Options(npcAreasFile, npcData, gwrPath, box == null ? null : (box[0], box[1], box[2], box[3]), poisFile, npcModel, npcModelName, npcTexts));
        }

        // ---- addresses (#2462): the GWR entrances' numbers and streets, per tile, for the street signs
        // the register's years into built tiles, the rest unchanged (#2775)
        if (buildingYears)
        {
            if (outDir == null || gwrPath == null)
            {
                Console.Error.WriteLine("--building-years requires --gwr <data.sqlite> and --out <chunk dir>");
                return 2;
            }
            return BuildingYearsStage.Run(outDir, gwrPath, tilesFile);
        }

        if (addresses)
        {
            if (outDir == null || gwrPath == null)
            {
                Console.Error.WriteLine("--addresses requires --gwr <data.sqlite> and --out <chunk dir>");
                return 2;
            }
            return AddressStage.Run(outDir, gwrPath);
        }

        // ---- errand givers (#1339): OSM post offices, dairies, Beizen and farms, and the farms of the built tiles
        if (giversFile != null)
        {
            if (outDir == null || airportsOsm == null)
            {
                Console.Error.WriteLine("--givers <givers.tsv.gz> requires --osm <switzerland .osm.pbf> and --out <chunk dir> (the region's tiles: heights, farms, solids) [--boundaries <swissboundaries3d .gpkg>]");
                return 2;
            }
            return GiverStage.Run(outDir, airportsOsm, giversFile, boundariesGpkg, jobs);
        }

        // ---- castles (#859): OSM historic=castle and GWR names resolved to solids --------------------
        if (castlesFile != null)
        {
            if (outDir == null || gwrPath == null || airportsOsm == null)
            {
                Console.Error.WriteLine("--castles <file.cs> requires --out <chunk dir>, --gwr <gwr data.sqlite> and --osm <switzerland .osm.pbf>");
                return 2;
            }
            return CastleStage.Run(outDir, gwrPath, airportsOsm, castlesFile, jobs);
        }

        // ---- airports: stands and runways (#422) ---------------------------------------------------
        if (airportsOnly)
        {
            if (outDir == null || tlmGpkg == null || airportsOsm == null)
            {
                Console.Error.WriteLine("--airports requires --out <chunk dir>, --tlm <swisstlm3d .gpkg> and --osm <switzerland .osm.pbf>");
                return 2;
            }
            return AirportStage.Run(outDir, tlmGpkg, airportsOsm, airportsFile, jobs);
        }

        // ---- OSM overlay: OSM attributes conflated onto TLM road lines, for the built tiles ----------
        // Standalone and region-wide (not per batch), so it covers the whole region however the feature
        // passes were split. Without --osm-overlay nothing here runs and no build output changes.
        if (osmPbf != null)
        {
            if (outDir == null || tlmGpkg == null)
            {
                Console.Error.WriteLine("--osm-overlay <pbf> requires --out <chunk dir> and --tlm <gpkg>");
                return 2;
            }
            var manifestPath = Path.Combine(outDir, "manifest.json");
            var region = tilesFile != null ? TileId.ReadList(tilesFile).ToHashSet()
                : File.Exists(manifestPath) ? TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToHashSet()
                : new HashSet<TileId>();
            SetStage("osm-overlay");
            return OsmOverlay.Run(osmPbf, tlmGpkg, tempDir ?? outDir.TrimEnd('/', '\\') + "_temp", region, jobs, outDir);
        }

        // ---- SWISSIMAGE photos: one aerial JPEG per tile, for the realistic styles' terrain -------------
        // Standalone: it needs only the manifest (or --tiles-file), and fetches what is missing.
        if (photosOnly)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--photos requires --out <chunk dir>");
                return 2;
            }
            var manifestPath = Path.Combine(outDir, "manifest.json");
            var region = tilesFile != null ? TileId.ReadList(tilesFile).ToHashSet()
                : File.Exists(manifestPath) ? TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToHashSet()
                : new HashSet<TileId>();
            SetStage("photos");
            return await PhotoStage.Run(outDir, region, ioJobs, force, ct);
        }

        // ---- horizon: one region-wide 100 m lattice, from the tiles already built ------------------
        if (horizonOnly)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--horizon requires --out <chunk dir>");
                return 2;
            }
            SetStage("horizon");
            return HorizonStage.Run(outDir, jobs, ct);
        }

        // ---- water: beds into the .terr heights, the still level into .water ----------------------
        if (waterOnly)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--water requires --out <chunk dir>");
                return 2;
            }
            SetStage("water");
            int wrc = WaterStage.Run(outDir, WaterOptions(), ct);
            return wrc != 0 || tlmGpkg == null ? wrc : LandingStage.Run(outDir, tlmGpkg);
        }

        // ---- motorway signs (#2196): sites round the interchanges from OSM, for RoadGen's rewrite (also run after --osm-overlay) ----
        if (motorwaySignsPbf != null)
        {
            if (outDir == null) { Console.Error.WriteLine("--motorway-signs <pbf> requires --out <chunk dir>"); return 2; }
            var manifestPath = Path.Combine(outDir, "manifest.json");
            var region = tilesFile != null ? TileId.ReadList(tilesFile).ToHashSet()
                : File.Exists(manifestPath) ? TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToHashSet()
                : new HashSet<TileId>();
            SetStage("motorway-signs");
            return MotorwaySignStage.Run(motorwaySignsPbf, tempDir ?? outDir.TrimEnd('/', '\\') + "_temp", region, jobs, GeoInput.Over(outDir), outDir);
        }

        // ---- direction signs (#1110): SITG's signs, gantries and overhead heads in canton Geneva, for RoadGen's rewrite ----
        if (sitgSigns)
        {
            if (outDir == null) { Console.Error.WriteLine("--sitg-signs requires --out <chunk dir>"); return 2; }
            return SitgSignStage.Run(outDir, tempDir, force);
        }

        // ---- tram stops (#1057): swissTLM3D stops beside the tram tracks, for RoadGen's rewrite -----
        if (tramStopsOnly)
        {
            if (outDir == null || tlmGpkg == null)
            {
                Console.Error.WriteLine("--tram-stops requires --out <chunk dir> and --tlm <swisstlm3d .gpkg>");
                return 2;
            }
            return TramStopStage.Run(outDir, tlmGpkg);
        }

        // ---- railway stations (#2063 phase 5): swissTLM3D's rail stops on heavy rail, for RoadGen's platforms -----
        if (railStationsOnly)
        {
            if (outDir == null || tlmGpkg == null)
            {
                Console.Error.WriteLine("--rail-stations requires --out <chunk dir> and --tlm <swisstlm3d .gpkg>");
                return 2;
            }
            return RailStationStage.Run(outDir, tlmGpkg);
        }

        // ---- points of interest (#1224): pois.bin from swissTLM3D (+ castles, cantons) ---------------
        if (wikidata)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--wikidata requires --out <chunk dir> (with a pois.bin, or --pois-file f)");
                return 2;
            }
            SetStage("wikidata");
            return await WikidataStage.RunAsync(outDir, poisFile, tempDir ?? outDir.TrimEnd('/', '\\') + "_temp", ct);
        }
        if (poisStats)
        {
            if (outDir == null && poisFile == null)
            {
                Console.Error.WriteLine("--poisstats requires --out <chunk dir> or --pois-file <pois.bin>");
                return 2;
            }
            return PoiStage.Stats(outDir ?? "", poisFile, atlasCards);
        }
        if (poisOnly)
        {
            if (outDir == null || tlmGpkg == null || !File.Exists(Path.Combine(outDir, "manifest.json")))
            {
                Console.Error.WriteLine("--pois requires --out <built chunk dir> and --tlm <swisstlm3d .gpkg> " +
                                        "[--boundaries <swissboundaries3d .gpkg>] [--osm-pbf <switzerland .osm.pbf> [--gwr <data.sqlite>]] [--pois-file f]");
                return 2;
            }
            SetStage("pois");
            return PoiStage.Run(tlmGpkg, outDir, ManifestTiles(outDir), PoiOptions());
        }

        // ---- landings: piers and jetties from swissTLM3D over the built beds and water -------------
        if (landingsOnly)
        {
            if (outDir == null || tlmGpkg == null)
            {
                Console.Error.WriteLine("--landings requires --out <chunk dir> and --tlm <swisstlm3d .gpkg>");
                return 2;
            }
            return LandingStage.Run(outDir, tlmGpkg, landingsFile);
        }

        // ---- route keys from the ASTRA FileGDBs (#537), standalone: nothing else is needed ------
        if (exportRouteKeysDir != null)
        {
            SetStage("route keys");
            return RouteKeyStage.Run(exportRouteKeysDir, tempDir ?? Path.Combine(exportRouteKeysDir, "_temp"),
                Console.WriteLine);
        }

        WaterStage.Options WaterOptions() => new()
        {
            Jobs = jobs, BathyDir = bathyDir, PngDir = pngDir, Crops = pngCrops, TempDir = tempDir,
            Only = waterOnly && tilesFile != null ? TileId.ReadList(tilesFile).ToHashSet() : null,
        };

        // ---- coarse companion tiles: decimate what is already built -----------------------------
        // Standalone because it needs nothing but the .terr files themselves. A region built before
        // .terrc existed gets its horizon tiles for 5 KB apiece without re-parsing a single XYZ zip.
        if (coarseOnly)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--coarse requires --out <chunk dir>");
                return 2;
            }

            var coarseFiles = Directory.GetFiles(outDir, "chunk_*.terr");
            if (coarseFiles.Length == 0)
            {
                Console.Error.WriteLine($"No .terr files in {outDir}");
                return 2;
            }

            SetStage("coarse");
            var coarseClock = Stopwatch.StartNew();
            long readBytes = 0, wroteBytes = 0;
            int written = 0;

            Parallel.ForEach(coarseFiles, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = ct }, path =>
            {
                ChunkGrid grid;
                using (var fs = File.OpenRead(path)) grid = ChunkCodec.Decode(fs);
                if (grid.Stride != 1) return;   // already a companion; nothing to decimate

                var coarse = grid.Decimate(ChunkFormat.CoarseStride);

                // Construct then verify. The whole claim of this pass is that the horizon renders
                // *identically* from the small file, and that claim rests on the mesh builder reading
                // HeightAt(c * stride, r * stride) — so check exactly that, for every vertex the coarse
                // grid holds and at both strides the LOD rings use. 2,601 comparisons a tile is nothing
                // against having quietly reshaped the mountains.
                foreach (int renderStride in new[] { ChunkFormat.CoarseStride, ChunkFormat.CoarseStride * 2 })
                {
                    int m = (ChunkFormat.GridSize - 1) / renderStride + 1;
                    for (int r = 0; r < m; r++)
                        for (int c = 0; c < m; c++)
                        {
                            int fc = c * renderStride, fr = r * renderStride;
                            if (coarse.HeightAt(fc, fr) != grid.HeightAt(fc, fr))
                                throw new InvalidDataException(
                                    $"{grid.Id}: coarse tile differs at ({fc},{fr}) stride {renderStride}");
                        }
                }

                string outPath = Path.Combine(outDir, ChunkFormat.CoarseFileName(grid.Id));
                using (var fs = File.Create(outPath))
                    ChunkCodec.Encode(coarse, fs);

                // and that what lands on disk decodes back to what we checked
                using (var fs = File.OpenRead(outPath))
                {
                    var reread = ChunkCodec.Decode(fs);
                    if (reread.Stride != ChunkFormat.CoarseStride
                        || !reread.Heights.AsSpan().SequenceEqual(coarse.Heights))
                        throw new InvalidDataException($"{grid.Id}: coarse tile did not round-trip");
                }

                Interlocked.Add(ref readBytes, new FileInfo(path).Length);
                Interlocked.Add(ref wroteBytes, new FileInfo(outPath).Length);
                int n = Interlocked.Increment(ref written);
                if (n % 500 == 0) Console.WriteLine($"  [{n}/{coarseFiles.Length}]");
            });

            Console.WriteLine($"Coarse pass: {written} tiles in {coarseClock.Elapsed.TotalSeconds:F1}s, "
                + $"read {readBytes / 1048576.0:F0} MB -> wrote {wroteBytes / 1048576.0:F1} MB "
                + $"({(double)readBytes / Math.Max(1, wroteBytes):F0}x smaller)");
            // the horizon reads the companions just written, so a region gets both in one go
            SetStage("horizon");
            return HorizonStage.Run(outDir, jobs, ct);
        }

        // ---- French import: adds IGN BD TOPO features to tiles that already exist ---------------
        if (franceBox != null)
        {
            if (outDir == null)
            {
                Console.Error.WriteLine("--france requires --out <chunk dir>");
                return 2;
            }
            if (FranceStage.ParseBox(franceBox) is not { } box)
            {
                Console.Error.WriteLine("--france wants minLon,minLat,maxLon,maxLat in degrees");
                return 2;
            }
            SetStage("france");
            return await FranceStage.RunAsync(outDir, box.MinLon, box.MinLat, box.MaxLon, box.MaxLat);
        }

        if (rgeAltiDir != null) demArgs.Insert(0, FormattableString.Invariant($"lambert93,{rgeAltiDir},{rgeAltiDz}"));
        if (outDir == null || (inDirs.Count == 0 && demArgs.Count == 0 && !roadsOnly && !featuresOnly))
        {
            Console.Error.WriteLine("Required: --in <source dir> --out <chunk dir>");
            Console.Error.WriteLine("  (--in is not needed with --roads-only / --features-only)");
            return 2;
        }
        tempDir ??= outDir.TrimEnd('/', '\\') + "_temp";
        Directory.CreateDirectory(outDir);

        // ---- feature-only passes: reuse the .terr chunks already in outDir ------------------
        if (roadsOnly || featuresOnly)
        {
            if (tlmGpkg == null && buildingsGpkg == null && buildingsGdb.Count == 0 && !doPlaces)
            {
                Console.Error.WriteLine("Nothing to do: pass --tlm, --buildings, --buildings-gdb and/or --places");
                return 2;
            }
            return RunFeatures(TerrainManifest.FromJson(File.ReadAllText(Path.Combine(outDir, "manifest.json"))));
        }

        // ---- terrain: sources -> .terr + .terrc, parsed and finished in one parallel pass -------
        var sw = Stopwatch.StartNew();
        string manifestFile = Path.Combine(outDir, "manifest.json");
        if (File.Exists(manifestFile) && TerrainManifest.FromJson(File.ReadAllText(manifestFile)) is { Tiles.Count: > 0 } built
            && built.FormatVersion != ChunkFormat.Version)
        {
            Console.Error.WriteLine($"{outDir} holds height format v{built.FormatVersion} tiles but this run writes v{ChunkFormat.Version}; use a new --out or the matching --height-format");
            return 2;
        }
        var sources = TerrainBuild.Discover(inDirs);
        List<ForeignDem>? foreign = null;
        if (demArgs.Count > 0)
        {
            int[] b = demBox == "auto" ? Array.Empty<int>()
                : (demBox ?? "").Split(',').Select(v => int.Parse(v.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (b.Length != 4 && demBox != "auto")
            {
                Console.Error.WriteLine("--dem / --rgealti needs --dem-box minE,minN,maxE,maxN (LV95 km, e.g. 2495,1100,2565,1145) or auto");
                return 2;
            }
            foreign = new List<ForeignDem>();
            foreach (var d in demArgs)
            {
                // grid,dir[,dz]: the dir may hold a drive letter's colon, so commas split
                var parts = d.Split(',');
                double dz = parts.Length > 2 ? double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) : 0;
                var scan = Stopwatch.StartNew();
                var dem = new ForeignDem(DemProjection.Parse(parts[0]), parts[1], dz) { Jobs = jobs, CacheBytes = demCacheMb * 1048576L };
                Console.WriteLine($"DEM {dem.Name}: {dem.FileCount} rasters, dz {dz:+0.00;-0.00} m, scanned in {scan.Elapsed.TotalSeconds:F0}s");
                foreign.Add(dem);
            }
            if (demBox == "auto")
            {
                // the union of what each DEM covers
                var bb = foreign.Select(d => d.BoundsLv95Km()).ToList();
                b = new[] { bb.Min(x => x.MinE), bb.Min(x => x.MinN), bb.Max(x => x.MaxE), bb.Max(x => x.MaxN) };
                Console.WriteLine($"--dem-box auto: {string.Join(",", b)} (LV95 km)");
            }
            if (demProbes.Count > 0)
            {
                // each DEM's height (offset applied) at LV95 points, and where they land in its grid
                foreach (var (pe, pn) in demProbes)
                    foreach (var dem in foreign)
                    {
                        var (x, y) = DemProjection.FromLv95(dem.Crs, pe, pn);
                        var cur = new ForeignDem.Cursor();
                        double z = dem.Sample(x, y, ref cur);
                        Console.WriteLine(FormattableString.Invariant($"probe {pe:F2},{pn:F2} {dem.Name}: ({x:F3}, {y:F3}) -> {z + dem.OffsetZ:F3}"));
                    }
                return 0;
            }
            if (demCheck)
            {
                int worst = 0;
                foreach (var dem in foreign) worst = Math.Max(worst, ForeignDemCheck.Run(dem, outDir, b[0], b[1], b[2], b[3], jobs));
                return worst;
            }

            // every tile already real stays Swiss; the foreign tiles of earlier runs are ours to rebuild
            string listPath = Path.Combine(tempDir, "foreign_tiles.txt"), legacyList = Path.Combine(tempDir, "rgealti_tiles.txt");
            var previous = new HashSet<TileId>();
            foreach (var f in new[] { listPath, legacyList })
                if (File.Exists(f)) previous.UnionWith(TileId.ReadList(f));
            var swiss = sources.Select(t => t.Id).ToHashSet();
            string mPath = Path.Combine(outDir, "manifest.json");
            if (File.Exists(mPath))
                foreach (var t in TerrainManifest.FromJson(File.ReadAllText(mPath)).Tiles)
                    if (!previous.Contains(t.Id)) swiss.Add(t.Id);
            var tiles = new HashSet<TileId>();
            foreach (var dem in foreign)
            {
                // a new tile needs data under half of it; partial ones are the generated fill's
                var mine = dem.TilesIn(b[0], b[1], b[2], b[3], swiss, minProbes: demMinProbes);
                Console.WriteLine($"DEM {dem.Name}: {mine.Count} LV95 tiles with its data and no swissALTI3D");
                tiles.UnionWith(mine);
            }
            if (demPlan)
            {
                Console.WriteLine($"--dem-plan: {tiles.Count} tiles to build in {sw.Elapsed.TotalSeconds:F0}s; E {tiles.Min(t => t.E)}..{tiles.Max(t => t.E)}, N {tiles.Min(t => t.N)}..{tiles.Max(t => t.N)}"
                    + $"; heap {GC.GetTotalMemory(false) / 1048576} MB");
                return 0;
            }
            if (demReparse)
            {
                var sourceIds = sources.Where(t => t.Path != ForeignDem.SourcePath).Select(t => t.Id).ToHashSet();
                var notSwiss = new HashSet<TileId>();
                for (int n = b[1]; n < b[3]; n++)
                    for (int e = b[0]; e < b[2]; e++)
                        if (!sourceIds.Contains(new TileId(e, n))) notSwiss.Add(new TileId(e, n));
                string aside = Path.Combine(tempDir, "edges_before_dem");
                Directory.CreateDirectory(aside);
                int moved = 0;
                foreach (var dem in foreign)
                    foreach (var id in dem.TilesIn(b[0], b[1], b[2], b[3], notSwiss))
                    {
                        string edge = EdgeStrips.PathFor(tempDir, id);
                        if (!File.Exists(edge)) continue;
                        File.Move(edge, Path.Combine(aside, Path.GetFileName(edge)), overwrite: true);
                        moved++;
                    }
                Console.WriteLine($"--dem-reparse: {moved} swissALTI3D tiles with foreign data under them parsed again (old edges in {aside})");
            }
            Directory.CreateDirectory(tempDir);
            File.WriteAllLines(listPath, previous.Union(tiles).OrderBy(t => t.N).ThenBy(t => t.E).Select(t => $"{t.E}_{t.N}"));
            sources.AddRange(tiles.Select(ForeignDem.SourceFor));
        }
        if (sources.Count == 0)
        {
            Console.Error.WriteLine($"No swissalti3d 0.5 m *.xyz(.zip) files found under {string.Join(", ", inDirs)}");
            return 1;
        }
        Console.WriteLine($"Found {sources.Count} source tiles: E {sources.Min(t => t.Id.E)}..{sources.Max(t => t.Id.E)}, "
            + $"N {sources.Min(t => t.Id.N)}..{sources.Max(t => t.Id.N)}");

        SetStage("terrain");
        var manifest = TerrainBuild.Run(sources, outDir, tempDir, new TerrainBuild.Options
        {
            Jobs = jobs, IoJobs = ioJobs, Force = force, Fresh = fresh, Verify = verify, Foreign = foreign,
        }, ct);
        if (manifest == null) return 1;
        File.WriteAllText(Path.Combine(outDir, "manifest.json"), manifest.ToJson());
        // the far horizon is cut from the same tiles, one file for the whole region
        SetStage("horizon");
        if (HorizonStage.Run(outDir, jobs, ct) is var hrc && hrc != 0) return hrc;
        Console.WriteLine($"Terrain done in {sw.Elapsed.TotalSeconds:F1}s -> {manifest.Tiles.Count} chunks, " +
                          $"heights {manifest.Tiles.Min(t => t.Min):F0}..{manifest.Tiles.Max(t => t.Max):F0} m");

        if (verify)
        {
            SetStage("verify");
            if (TerrainBuild.VerifySeams(outDir, manifest.Tiles.Select(t => t.Id), jobs, ct) > 0) return 1;
        }

        // ---- roads (optional, needs the terrain chunks for draping) ------------------------
        if (tlmGpkg != null && RunFeatures(manifest) is var frc && frc != 0) return frc;

        ChunkGrid LoadChunk(TileId id)
        {
            using var fs = File.OpenRead(Path.Combine(outDir, ChunkFormat.ChunkFileName(id)));
            return ChunkCodec.Decode(fs);
        }

        if (pngDir != null)
        {
            sw.Restart();
            Directory.CreateDirectory(pngDir);
            int minE = manifest.Tiles.Min(t => t.E), maxE = manifest.Tiles.Max(t => t.E);
            int minN = manifest.Tiles.Min(t => t.N), maxN = manifest.Tiles.Max(t => t.N);
            int step = ChunkFormat.GridSize - 1; // 500 px per tile, shared edges overlap
            int width = (maxE - minE + 1) * step + 1;
            int height = (maxN - minN + 1) * step + 1;
            var elev = new float[width * height];
            var shadePix = new byte[width * height];
            float globalMin = manifest.Tiles.Min(t => t.Min), globalMax = manifest.Tiles.Max(t => t.Max);

            foreach (var t in manifest.Tiles)
            {
                var chunk = LoadChunk(t.Id);
                int ox = (t.E - minE) * step, oy = (maxN - t.N) * step;
                for (int r = 0; r < ChunkFormat.GridSize; r++)
                    for (int c = 0; c < ChunkFormat.GridSize; c++)
                        elev[(oy + r) * width + ox + c] = (float)chunk.HeightMetersAt(c, r);
            }

            var heightPix = new byte[width * height];
            for (int i = 0; i < elev.Length; i++)
                heightPix[i] = (byte)Math.Clamp((elev[i] - globalMin) / (globalMax - globalMin) * 255.0, 0, 255);

            // hillshade, light from the northwest — makes any seam step brutally visible
            (double lx, double ly, double lz) = (-0.5, 0.7, -0.5);
            double ll = Math.Sqrt(lx * lx + ly * ly + lz * lz);
            (lx, ly, lz) = (lx / ll, ly / ll, lz / ll);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int xl = Math.Max(x - 1, 0), xr = Math.Min(x + 1, width - 1);
                    int yu = Math.Max(y - 1, 0), yd = Math.Min(y + 1, height - 1);
                    double dzdx = (elev[y * width + xr] - elev[y * width + xl]) / ((xr - xl) * ChunkFormat.SpacingM);
                    double dzdy = (elev[yd * width + x] - elev[yu * width + x]) / ((yd - yu) * ChunkFormat.SpacingM);
                    double nl = Math.Sqrt(dzdx * dzdx + 1 + dzdy * dzdy);
                    double dot = (-dzdx * lx + ly + -dzdy * lz) / nl;
                    shadePix[y * width + x] = (byte)Math.Clamp(dot * 255.0, 0, 255);
                }

            PngWriter.WriteGray8(Path.Combine(pngDir, "mosaic_height.png"), heightPix, width, height);
            PngWriter.WriteGray8(Path.Combine(pngDir, "mosaic_shade.png"), shadePix, width, height);
            Console.WriteLine($"PNG mosaics ({width}x{height}) written to {pngDir} in {sw.Elapsed.TotalSeconds:F1}s");
        }

        return 0;

        PoiStage.Options PoiOptions() => new(boundariesGpkg, osmFieldsPbf, gwrPath, poisFile, atlasCards, jobs);

        static HashSet<TileId> ManifestTiles(string dir) =>
            TerrainManifest.FromJson(File.ReadAllText(Path.Combine(dir, "manifest.json"))).Tiles.Select(t => t.Id).ToHashSet();

        // Batched: loading every chunk grid at once is ~2 MB x tile count (13 GB for the 6,699-tile
        // import) before feature data is even extracted. Tiles are ordered by (E, N) so each batch is a
        // compact strip and its bbox query stays tight.
        int RunFeatures(TerrainManifest existing)
        {
            // the place index only needs tile coverage, so it runs before the heavy batches
            if (doPlaces)
            {
                if (gwrPath == null)
                {
                    Console.Error.WriteLine("--places requires --gwr <gwr data.sqlite>");
                    return 2;
                }
                SetStage("places");
                int rc = PlaceStage.Run(gwrPath, outDir, existing.Tiles.Select(t => t.Id).ToHashSet(), tlmGpkg);
                if (rc != 0) return rc;
                // the points of interest follow the place index (#1224): its towns name and place village stops
                if (tlmGpkg != null)
                {
                    SetStage("pois");
                    rc = PoiStage.Run(tlmGpkg, outDir!, existing.Tiles.Select(t => t.Id).ToHashSet(), PoiOptions());
                    if (rc != 0) return rc;
                }
                if (placesOnly || (tlmGpkg == null && buildingsGpkg == null && buildingsGdb.Count == 0)) return 0;
            }

            // 400 tiles is ~800 MB of chunk grids held at once. --batch-size exists so a check can
            // force several batches out of a small region (#570); it is not a tuning knob, because
            // a building's terrain re-seat samples only the grids of its own batch, so moving the
            // boundaries moves a few buildings at the seams by a few centimetres.
            int batchSize = batchSizeArg ?? 400;
            var ordered = existing.Tiles.OrderBy(t => t.E).ThenBy(t => t.N).ToList();
            if (tilesFile != null)
            {
                var wanted = TileId.ReadList(tilesFile).ToHashSet();
                ordered = ordered.Where(t => wanted.Contains(t.Id)).ToList();
                Console.WriteLine($"--tiles-file: {ordered.Count} of {wanted.Count} listed tiles are built");
                if (ordered.Count == 0) return 0;
            }
            int batches = (ordered.Count + batchSize - 1) / batchSize;

            // Built once and reused by every batch below (#570). It carries the GWR cadastre —
            // millions of records, seconds to load — and the per-sheet extents that let a batch
            // skip the sheets it cannot possibly contain, so rebuilding it per batch turned a
            // nationwide run from minutes into hours.
            BuildingExtractor? buildings = null;
            if (buildingsGdb.Count > 0)
                buildings = BuildingStage.OpenGdb(buildingsGdb, Path.Combine(tempDir!, "buildgdb"), gwrPath);
            else if (buildingsGpkg != null)
                buildings = BuildingStage.OpenGeoPackage(buildingsGpkg, gwrPath);
            if ((buildingsGdb.Count > 0 || buildingsGpkg != null) && buildings == null) return 1;

            Dictionary<TileId, ChunkGrid> LoadBatch(int b, out List<ManifestTile> slice)
            {
                slice = ordered.Skip(b * batchSize).Take(batchSize).ToList();
                var grids = new System.Collections.Concurrent.ConcurrentDictionary<TileId, ChunkGrid>();
                Parallel.ForEach(slice, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = ct }, t =>
                {
                    using var fs = File.OpenRead(Path.Combine(outDir!, ChunkFormat.ChunkFileName(t.Id)));
                    grids[t.Id] = ChunkCodec.Decode(fs);
                });
                return new Dictionary<TileId, ChunkGrid>(grids);
            }

            // roads and buildings first, every batch, then the network stage, which sees every batch at
            // once (a junction on a batch seam needs both sides) and measures streets against the facades
            // (#119); cover masks trees off the network stage's final lines
            bool roads = tlmGpkg != null && !coverOnly;
            if (roads)
            {
                SetStage("roads");
                for (int b = 0; b < batches; b++)
                {
                    ct.ThrowIfCancellationRequested();
                    var batch = LoadBatch(b, out var slice);
                    Console.WriteLine($"=== roads, batch {b + 1}/{batches}: {slice.Count} tiles, E {slice[0].E}..{slice[^1].E} ===");
                    int rc = RoadStage.Run(tlmGpkg!, routeKeys, outDir!, tempDir!, batch, coverOverrides);
                    if (rc != 0) return rc;
                    if (buildings != null)
                    {
                        rc = BuildingStage.Run(buildings, outDir!, batch);
                        if (rc != 0) return rc;
                    }
                }
                if (noNetwork) { Console.WriteLine("--no-network: the raw roads are written, the network stage is skipped"); return 0; }
                int nrc = RoadStage.RunNetwork(outDir!, tempDir!, ordered.Select(t => t.Id).ToList());
                if (nrc != 0) return nrc;
            }

            if (!doCover && ((buildingsGpkg == null && buildingsGdb.Count == 0) || roads)) return 0;
            if (doCover && tlmGpkg == null)
            {
                Console.Error.WriteLine("--cover requires --tlm <swisstlm3d .gpkg>");
                return 2;
            }
            SetStage(doCover ? "cover" : "buildings");
            for (int b = 0; b < batches; b++)
            {
                ct.ThrowIfCancellationRequested();
                var batch = LoadBatch(b, out var slice);
                Console.WriteLine($"=== batch {b + 1}/{batches}: {slice.Count} tiles, E {slice[0].E}..{slice[^1].E} ===");
                if (doCover)
                {
                    int rc = CoverStage.Run(tlmGpkg!, outDir!, batch, coverOverrides, RawRoads.DirFor(tempDir!));
                    if (rc != 0) return rc;
                }
                if ((buildingsGpkg != null || buildingsGdb.Count > 0) && !roads)
                {
                    int rc = buildings == null ? 1 : BuildingStage.Run(buildings, outDir!, batch);
                    if (rc != 0) return rc;
                }
            }
            // the cover says where the water is, so the beds follow every cover pass (whole region: the
            // water bodies and their depths are region-wide)
            if (doCover)
            {
                SetStage("water");
                int wrc = WaterStage.Run(outDir!, WaterOptions(), ct);
                return wrc != 0 ? wrc : LandingStage.Run(outDir!, tlmGpkg!);
            }
            return 0;
        }
    }

    /// <summary>
    /// Redirects Console.Out/Error into an <see cref="IPreprocessorLog"/> for the duration of a
    /// <see cref="RunAsync"/> call. The stages themselves are unaware of it — they call
    /// Console.WriteLine exactly as the CLI does — this is what lets an in-process caller get
    /// progress without scraping text, and without a signature change to every stage.
    ///
    /// <para>
    /// <see cref="Stage"/> names whatever pass is currently running (set by <see cref="RunCoreAsync"/>
    /// right before it); every line is forwarded to <see cref="IPreprocessorLog.Line"/>, and a line
    /// shaped like the counter lines MapSetup's own subprocess runner already parses — "[n/total]"
    /// or "...batch n/total..." (tools/MapCore/Pipeline.cs: CounterLine/BatchLine) — also raises
    /// <see cref="IPreprocessorLog.Progress"/>. Nothing here invents progress beyond what the CLI
    /// already prints.
    /// </para>
    /// </summary>
    private sealed partial class LogWriter : TextWriter
    {
        private readonly IPreprocessorLog _log;
        public string Stage = "";

        public LogWriter(IPreprocessorLog log) => _log = log;

        public override Encoding Encoding => Encoding.UTF8;

        // Only Console.WriteLine(string) / Console.Error.WriteLine(string) are used anywhere in this
        // tool (no bare Console.Write), so WriteLine(string?) is the one override that matters; the
        // others exist only to fulfil the TextWriter contract.
        public override void Write(char value) => Write(value.ToString());

        public override void Write(string? value)
        {
            if (!string.IsNullOrEmpty(value)) _log.Line(value);
        }

        public override void WriteLine(string? value)
        {
            value ??= "";
            _log.Line(value);
            var m = CounterLine().Match(value);
            if (!m.Success) m = BatchLine().Match(value);
            if (m.Success && double.TryParse(m.Groups[2].Value, out double total) && total > 0)
                _log.Progress(Stage, double.Parse(m.Groups[1].Value) / total);
        }

        [GeneratedRegex(@"\[(\d+)/(\d+)\]")]
        private static partial Regex CounterLine();

        [GeneratedRegex(@"(?:batch|source) (\d+)/(\d+)")]
        private static partial Regex BatchLine();
    }
}
