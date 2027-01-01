using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Leaves;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.World;

/// <summary>
/// The airports' networks (#2580, <see cref="AirportSite"/>) this copy of the game has: the chunk source's own (a fixture
/// course makes its airport's), then each region folder's (<see cref="TerrainPaths.FindRegionDirs"/>), an airport once.
/// Read off the main thread, for whoever needs them: the debug view, the terminals, the flights. A client gets its server's on
/// join (<see cref="Net.AssetKind.AirportSites"/>), before its own of the same code: a reader that loads once also hears
/// <see cref="Came"/>. See <c>docs/notes/world/airports.md</c>.
/// </summary>
public static class AirportSites
{
    private static volatile IReadOnlyList<AirportSite> _served = [];

    /// <summary>The joined server's networks, once they are here; none offline or before.</summary>
    public static IReadOnlyList<AirportSite> Served => _served;

    /// <summary>The server's networks arrived (all of them). Raised on any thread; they may come long after the world stands.</summary>
    public static event Action<IReadOnlyList<AirportSite>>? Came;

    /// <summary>The joined server's networks, from now on part of <see cref="LoadAsync"/>.</summary>
    public static void Use(IReadOnlyList<AirportSite> served)
    {
        foreach (var site in served) Airports.Terminal.TerminalFit.Settle(site);
        _served = served;
        Came?.Invoke(served);
    }

    /// <summary>The server was left: its networks are not the next world's.</summary>
    public static void Forget() => _served = [];

    public static async Task<IReadOnlyList<AirportSite>> LoadAsync(IChunkSource? source, CancellationToken ct = default)
    {
        var all = new List<AirportSite>(_served);
        if (source != null)
            foreach (var site in await source.LoadAirportSitesAsync(ct))
                if (!all.Any(a => a.Code == site.Code)) all.Add(Airports.Terminal.TerminalFit.Settle(site));
        if (CmdArgs.Has("--airportdock")) for (int i = 0; i < all.Count; i++) all[i] = Airports.Terminal.ShuttleProbe.WithDock(all[i]);
        if (CmdArgs.Has("--airportbuses")) for (int i = 0; i < all.Count; i++) all[i] = Airports.Passenger.ApronBusProbe.ByBus(all[i]);
        if (CmdArgs.Has("--airportfoot")) for (int i = 0; i < all.Count; i++) all[i] = Airports.Passenger.ApronBusProbe.ByFoot(all[i]);
        // a fixture world is its course alone
        if (Systems.FixtureCourse == null)
        {
            var dirs = TerrainPaths.FindRegionDirs();
            foreach (var site in await Task.Run(() => dirs.SelectMany(Read).ToList(), ct))
                if (!all.Any(a => a.Code == site.Code)) all.Add(site);
        }
        return all;
    }

    // the files of this run whose heights and walls were seen to, by when they were written
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string File, DateTime Written), Lazy<string>> Filled = new();

    /// <summary>
    /// A site; one written before the ground at its terminals' walls and kerbs was (#2653) gets it from the folder's own leaves,
    /// so no region has to be built again for it. A terminal gives way to a street through a corner of it (<see cref="SitePassages"/>), and
    /// the ground at its new walls is read again. A client has its server's.
    /// </summary>
    private static AirportSite WithLevels(string file, string folder)
    {
        var site = AirportSite.FromJson(File.ReadAllText(file));
        if (!site.Terminals.Any(t => double.IsFinite(t.Base))) return site;
        string filled = Filled.GetOrAdd((Path.GetFullPath(file), File.GetLastWriteTimeUtc(file)), _ => new(() =>
        {
            var leaves = LeafStore.Open(folder, 1);
            if (leaves.Count == 0) return "";
            var held = new Dictionary<CubeKey, CubeTile?>();
            foreach (var t in site.Terminals.Where(t => t.Outline.Outer.Count >= 3))
                if (SitePassages.Cut(t.Outline.Outer, Streets(site, t, leaves)) is { } left)
                {
                    GD.Print($"[airports] {site.Code}: {t.Name} ({t.Id}) leaves {SiteGeometry.SignedArea(t.Outline.Outer) - SiteGeometry.SignedArea(left):0;0} m2 to a street");
                    (t.Outline.Outer, t.Round) = (left, []);
                }
            if (SiteLevels.Missing(site)) SiteLevels.Fill(site, p =>
            {
                var g = site.ToGeo(p);
                var (face, u, v) = CubeSphere.FromLatLon(g.Lat, g.Lon);
                var key = CubeKey.FromFace(face, u, v, LeafFrames.LeafLevel);
                if (!held.TryGetValue(key, out var tile)) held[key] = tile = leaves.HeightsOf(key);
                return tile == null ? double.NaN : SiteLevels.HeightOn(tile, u, v) - site.Origin.H;
            });
            (site.Landside.Lanes, site.Landside.Decks) = LaneGround.Of(site, leaves);
            if (site.Landside.Lanes.Count > 0)
            {
                GD.Print($"[airports] {site.Code}: {site.Landside.Lanes.Sum(l => SiteGeometry.Length(l.Line)):0} m of street to the kerb laid up to {site.Landside.Lanes.Max(l => l.Was.Zip(l.Up).Max(h => h.First - h.Second)):0.0} m lower");
                // the walls beside them stand on the ground they leave
                foreach (var t in site.Terminals)
                    t.Round = [.. t.Round.Zip(SiteLevels.Points(t.Outline.Outer)).Select(r => Math.Round(StreetGrades.Most(site.Landside.Lanes, r.Second.Off, r.First), 2))];
            }
            var laid = LaneGround.Laid(site, leaves);
            site.Landside.Forecourts = ForecourtLeaves.Find(site, leaves, laid);
            foreach (var c in site.Landside.Forecourts)
                GD.Print($"[airports] {site.Code}: {c.Source} is a covered forecourt ({(c.Open ? "a mapped deck, no roof" : c.Mapped ? "mapped as a roof" : "streets over streets")}): {c.Decks.Count} decks, {c.Upper.Count} upper and {c.Lower.Count} lower streets, {c.Houses.Count} houses in it, {c.Canopies.Count} canopies beside it, {c.Parks.Count} car parks");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            site.Landside.Lots = OpenParkLeaves.Find(site, leaves, laid);
            GD.Print($"[airports] {site.Code}: {site.Landside.Lots.Sum(l => l.Rows.Sum(r => r.Count))} bays laid in {site.Landside.Lots.Count(l => l.Rows.Count > 0)} of {site.Landside.CarParks.Count} car parks, the ground of {site.Landside.Lots.Count} evened, in {clock.ElapsedMilliseconds} ms");
            foreach (var k in site.Landside.Kerbs.Where(k => double.IsFinite(k.Up))) GD.Print($"[airports] {site.Code}: the upper kerb of {k.Terminal} lies {k.Up - k.Ground:0.0} m over the ground");
            return site.ToJson();
        })).Value;
        return filled.Length > 0 ? AirportSite.FromJson(filled) : site;
    }

    /// <summary>The public streets on the ground that come within reach of a terminal's walls, as the folder has them.</summary>
    private static List<SitePassages.Street> Streets(AirportSite site, SiteTerminal t, LeafStore leaves)
    {
        // (a leaf is far wider than the steps)
        var keys = new HashSet<CubeKey>();
        foreach (var p in LandsideRules.Every([.. t.Outline.Outer, t.Outline.Outer[0]], 20))
        {
            var g = site.ToGeo(p);
            var (face, u, v) = CubeSphere.FromLatLon(g.Lat, g.Lon);
            keys.Add(CubeKey.FromFace(face, u, v, LeafFrames.LeafLevel));
        }
        var plane = site.Frame();
        var near = new List<SitePassages.Street>();
        foreach (var key in keys.OrderBy(k => (k.Face, k.X, k.Y)))
            foreach (var s in leaves.RawRoadsOf(key)?.Segments ?? [])
            {
                if (s.Class > RoadClass.Lane || (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel | RoadFlags.Restricted)) != 0 || s.Attributes.Layer != 0) continue;
                var line = Enumerable.Range(0, s.PointCount).Select(i =>
                {
                    var (x, _, z) = plane.ToLocal(key.Anchor.ToEcef(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]));
                    return new SitePoint(x, -z);
                }).ToList();
                if (line.Any(p => SiteGeometry.InRing(t.Outline.Outer, p))) near.Add(new(line, s.Width / 2));
            }
        return near;
    }

    /// <summary>A folder's sites; one that does not parse, or is of a later version, is logged and skipped.</summary>
    public static List<AirportSite> Read(string folder)
    {
        var list = new List<AirportSite>();
        if (!Directory.Exists(folder)) return list;
        foreach (var file in AirportSite.FilesIn(folder))
            try { list.Add(Airports.Terminal.TerminalFit.Settle(WithLevels(file, folder))); }
            catch (Exception e) { GD.PushWarning($"[airports] {file}: {e.Message}"); }
        return list;
    }
}
