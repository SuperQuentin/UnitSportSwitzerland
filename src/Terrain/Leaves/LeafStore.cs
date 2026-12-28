using System.Collections.Concurrent;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// Reads a leaf's entry from somewhere other than this copy's disk (#1655): the client's cache, else the server. Called on a
/// worker and may block for a transfer. Null when the leaf did not come (not connected, busy, timed out, or the server no
/// longer has it): the caller asks again later. <paramref name="section"/> null asks for the whole entry, else an entry
/// holding that one section (the globe's heights, the traffic's roads): a few hundred KB instead of a few MB.
/// </summary>
public delegate byte[]? LeafFetch(CubeKey key, LeafIndex.Entry entry, LeafKind? section);

/// <summary>
/// A region's built leaves (#1510, G2 C1): every <c>.cubl</c> bundle's index read once, a leaf's entry read and decoded
/// on first ask (<see cref="CubeLeafContent.Decode"/>), the last <see cref="Kept"/> held, the oldest dropped first. What
/// the earth world's ground, the globe's leaves and the collision patches read. Thread-safe; a leaf asked from two threads
/// at once is decoded once.
/// <para>
/// The source chain (#1655): the leaves on this copy's disk first, then those the server holds (<see cref="UseRemote"/>,
/// its <see cref="LeafIndex"/>), read through a <see cref="LeafFetch"/> (the client's cache, then the stream). A remote leaf
/// that did not come is not remembered as empty: the next ask fetches again.
/// </para>
/// </summary>
public sealed class LeafStore : ILeafSource
{
    /// <summary>Decoded leaves held (a leaf with roads and buildings is a few MB).</summary>
    public const int DefaultKept = 96;

    private readonly Dictionary<CubeKey, (string Path, long Offset, int Length)> _index;
    private readonly Dictionary<string, uint> _stamps;

    /// <summary>Each bundle as it was indexed, and those written again since (<see cref="Moved"/>).</summary>
    private readonly Dictionary<string, (long Length, DateTime Written)> _versions = new();
    private readonly ConcurrentDictionary<string, ((long Length, DateTime Written) Version, Dictionary<CubeKey, (long Offset, int Length)> Rows)> _moved = new();
    private readonly ConcurrentDictionary<CubeKey, Lazy<CubeLeafContent?>> _cache = new();
    private readonly ConcurrentQueue<CubeKey> _order = new();

    /// <summary>Each leaf's rules profile (#2216) as its entry's head gave it, kept once read (a byte a leaf, never dropped).</summary>
    private readonly ConcurrentDictionary<CubeKey, RulesProfileId> _profiles = new();

    /// <summary>The server's leaves that this copy's disk lacks, and how to read them; null offline or before the index came.</summary>
    private volatile Remote? _remote;

    private sealed record Remote(IReadOnlyDictionary<CubeKey, LeafIndex.Entry> Index, LeafFetch Fetch);

    public int Kept { get; }

    /// <summary>
    /// What is done to a leaf as it is decoded, before anyone reads it (the game's: the data inside a stadium's facade goes,
    /// #1723, as an LV95 tile's at its decode); set before the first read. Nothing in the tools.
    /// </summary>
    public Action<CubeLeafContent>? Dress { get; set; }

    /// <summary>What the game changes on a leaf's roads as they are read, with the leaf or alone (#2970); null: nothing. It gives another tile, never this one changed.</summary>
    public Func<CubeKey, RoadTile, RoadTile>? DressRoads { get; set; }

    /// <summary>The folder the bundles were read from.</summary>
    public string Dir { get; }

    private LeafStore(string dir, Dictionary<CubeKey, (string, long, int)> index, Dictionary<string, uint> stamps, int kept)
    {
        Dir = dir;
        _index = index;
        _stamps = stamps;
        Kept = Math.Max(1, kept);
    }

    /// <summary>No leaves (a fixture course's world).</summary>
    public static LeafStore Empty { get; } = new("", new Dictionary<CubeKey, (string, long, int)>(), new Dictionary<string, uint>(), 1);

    /// <summary>A store with no leaves on disk, to be fed by a server (<see cref="UseRemote"/>).</summary>
    public static LeafStore None(int kept = DefaultKept) => new("", new Dictionary<CubeKey, (string, long, int)>(), new Dictionary<string, uint>(), kept);

    /// <summary>
    /// Every <c>.cubl</c> bundle in <paramref name="dir"/> and in each of its other regions (<see cref="RegionFolders"/>,
    /// #2236: London's beside Switzerland's), indexed. Empty if it holds none.
    /// </summary>
    public static LeafStore Open(string dir, int kept = DefaultKept)
    {
        var index = new Dictionary<CubeKey, (string, long, int)>();
        var stamps = new Dictionary<string, uint>();
        var versions = new Dictionary<string, (long, DateTime)>();
        foreach (var region in Directory.Exists(dir) ? RegionFolders.Dirs(dir) : [])
            foreach (var path in Directory.EnumerateFiles(region, "*.cubl"))
            {
                using var fs = File.OpenRead(path);
                var rows = CubeBundle.ReadIndex(fs, CubeBundle.LeafMagic);
                foreach (var (key, at) in rows) index[key] = (path, at.Offset, at.Length);
                versions[path] = VersionOf(fs);
                stamps[path] = LeafIndex.StampOf(fs.Length, rows.Select(r => (r.Key, r.Value.Offset, r.Value.Length)));
            }
        var store = new LeafStore(dir, index, stamps, kept);
        foreach (var (path, version) in versions) store._versions[path] = version;
        return store;
    }

    /// <summary>
    /// The server's leaves (#1655), read through <paramref name="fetch"/> where this copy's disk has none. Returns the leaves
    /// whose content may now differ from what was served before (new, gone or rebuilt on the server, and not on disk here):
    /// whoever drew or blended them reads them again. Replaces an earlier index (a second join, a rebuilt server).
    /// </summary>
    public List<CubeKey> UseRemote(LeafIndex index, LeafFetch fetch)
    {
        var rows = new Dictionary<CubeKey, LeafIndex.Entry>();
        foreach (var (k, e) in index.Leaves)
            if (!_index.ContainsKey(k)) rows[k] = e;
        var changed = LeafIndex.Changed(_remote?.Index, rows);
        _remote = new Remote(rows, fetch);
        foreach (var k in changed) _cache.TryRemove(k, out _);
        return changed;
    }

    /// <summary>
    /// How a leaf on this copy's disk stands to the server's <paramref name="index"/> (null: it holds none), #3187. This copy's own is
    /// read whatever the server has (<see cref="UseRemote"/>), so a difference is ground two players do not share. Told by the entry's
    /// length and its bundle's stamp: a leaf that is the same in a bundle that is not counts as another build.
    /// </summary>
    public MapDifference DifferenceFrom(LeafIndex? index, CubeKey key) =>
        !_index.TryGetValue(key, out var at) ? MapDifference.None
        : index == null || !index.Leaves.TryGetValue(key, out var e) ? MapDifference.OnlyHere
        : e.Length != at.Length || e.Stamp != Stamp(key) ? MapDifference.OtherBuild : MapDifference.None;

    /// <summary>The leaves the region holds: on this copy's disk, then the server's.</summary>
    public IReadOnlyCollection<CubeKey> Keys => _remote is { } r ? [.. _index.Keys, .. r.Index.Keys] : _index.Keys;

    /// <summary>The leaves on this copy's disk alone (what a server serves).</summary>
    public IReadOnlyCollection<CubeKey> LocalKeys => _index.Keys;

    public int Count => _index.Count + (_remote?.Index.Count ?? 0);

    /// <summary>Leaves the server holds that this copy's disk lacks.</summary>
    public int RemoteCount => _remote?.Index.Count ?? 0;

    public bool Has(CubeKey key) => _index.ContainsKey(key) || _remote?.Index.ContainsKey(key) == true;

    public bool IsReal(CubeKey key) => Has(key);

    /// <summary>Whether the leaf is on this copy's disk (not only on the server).</summary>
    public bool IsLocal(CubeKey key) => _index.ContainsKey(key);

    /// <summary>A leaf's entry size, bytes (0 where the region holds none): the densest leaf has the most.</summary>
    public int Bytes(CubeKey key) => _index.TryGetValue(key, out var at) ? at.Length
        : _remote is { } r && r.Index.TryGetValue(key, out var e) ? e.Length : 0;

    /// <summary>The stamp of the bundle that holds a leaf on disk (<see cref="LeafIndex.StampOf"/>); 0 where none.</summary>
    public uint Stamp(CubeKey key) => _index.TryGetValue(key, out var at) && _stamps.TryGetValue(at.Path, out uint s) ? s : 0;

    /// <summary>
    /// A leaf's rules profile (#2216, <see cref="CubeLeaf.Profile"/>) once any of its sections has been read (the near
    /// leaves always are); null before, or where the region holds none. Never touches the disk: safe per frame.
    /// </summary>
    public RulesProfileId? ProfileOf(CubeKey key) => _profiles.TryGetValue(key, out var p) ? p : null;

    /// <summary>A leaf decoded, null where the region holds none or a remote one did not come. Reads on the first ask.</summary>
    public CubeLeafContent? Get(CubeKey key)
    {
        if (!Has(key)) return null;
        bool added = false;
        var lazy = _cache.GetOrAdd(key, k => { added = true; return new Lazy<CubeLeafContent?>(() => Read(k)); });
        if (added)
        {
            _order.Enqueue(key);
            while (_cache.Count > Kept && _order.TryDequeue(out var old)) _cache.TryRemove(old, out _);
        }
        var value = lazy.Value;
        // a remote leaf that did not come is asked again next time, never kept as empty
        if (value == null && !_index.ContainsKey(key)) _cache.TryRemove(new KeyValuePair<CubeKey, Lazy<CubeLeafContent?>>(key, lazy));
        return value;
    }

    /// <summary>A leaf only if it is already decoded: never touches the disk or the network (for a per-frame query).</summary>
    public CubeLeafContent? Cached(CubeKey key) =>
        _cache.TryGetValue(key, out var lazy) && lazy.IsValueCreated ? lazy.Value : null;

    /// <summary>
    /// A leaf's heights alone, decoded from its entry without the other sections and not kept (the blend's summaries
    /// read every real leaf near the fill once); the decoded leaf's own when it is held, and the same when it is not: with what the
    /// game laid on it (<see cref="Dress"/>, #3062). Null where the region holds none
    /// (or a remote one did not come). A remote leaf's heights come alone, not its whole entry.
    /// </summary>
    public CubeTile? HeightsOf(CubeKey key)
    {
        if (Cached(key) is { } held) return held.Heights;
        if (Entry(key, LeafKind.Heights) is not { } bytes || !Noted(key, bytes) || CubeLeafCodec.ReadSection(bytes, LeafKind.Heights) is not { } s) return null;
        var c = new CubeLeafContent { Key = key, Heights = LeafHeights.Decode(s) };
        Dress?.Invoke(c);
        return c.Heights;
    }

    /// <summary>
    /// Some of a leaf's sections alone (the globe's far leaves: heights, water, cover, trees, buildings, #1629), decoded
    /// from its entry without the rest and not kept, so the near leaves' cache is not churned; the decoded leaf itself
    /// when it is held. Null where the region holds none.
    /// </summary>
    public CubeLeafContent? Sections(CubeKey key, params LeafKind[] kinds)
    {
        if (Cached(key) is { } held) return held;
        // a leaf the server holds (#1657, the far band of a streaming client): each section asked alone (the tile cache keeps
        // each; the heights are the globe's own leaf level's), never the whole entry (~2 MB in a town); null when the first
        // did not come, a later one missing is left out
        bool remote = !_index.ContainsKey(key);
        byte[]? bytes = remote ? null : Entry(key);
        if (!remote && bytes == null) return null;
        var c = new CubeLeafContent { Key = key };
        foreach (var kind in kinds)
        {
            if (remote && (bytes = Entry(key, kind)) == null)
            {
                if (kind == kinds[0]) return null;
                continue;
            }
            Noted(key, bytes!);
            c.Profile = _profiles[key];
            if (CubeLeafCodec.ReadSection(bytes!, kind) is not { } s) continue;
            switch (kind)
            {
                case LeafKind.Heights: c.Heights = LeafHeights.Decode(s); break;
                case LeafKind.Cover: c.Cover = LeafCover.Decode(s); break;
                case LeafKind.Water: c.Water = LeafWater.Decode(s); break;
                case LeafKind.Buildings:
                    c.Buildings = LeafBuildings.Decode(s);
                    c.Buildings.Profile = c.Profile;
                    // the flat classes the leaf build sampled (#2697), as a whole read gives them: the far houses' colours (#3080)
                    if (CubeLeafCodec.ReadSection(bytes!, LeafKind.Settlement) is { } ss) c.Buildings.Settlement = c.Settlement = LeafSettlement.Decode(ss);
                    break;
                case LeafKind.Trees: c.Trees = LeafTrees.Decode(s); break;
                default: throw new ArgumentException($"{kind} is not read alone", nameof(kinds));
            }
        }
        Dress?.Invoke(c);
        return c;
    }

    /// <summary>
    /// A leaf's roads alone (#1636: the traffic's graphs read a few km of leaves), decoded from its entry without the other
    /// sections and not kept; the decoded leaf's own when it is held. Null where the region holds none or the leaf has no roads.
    /// </summary>
    public RoadTile? RoadsOf(CubeKey key)
    {
        if (Cached(key) is { } held) return held.Roads;
        if (Entry(key, LeafKind.Roads) is not { } bytes || !Noted(key, bytes) || CubeLeafCodec.ReadSection(bytes, LeafKind.Roads) is not { } s) return null;
        var roads = LeafRoads.Decode(s);
        roads.Profile = _profiles[key];
        return DressRoads?.Invoke(key, roads) ?? roads;
    }

    /// <summary>A leaf's roads as the region has them, before <see cref="DressRoads"/>, read anew and not kept.</summary>
    public RoadTile? RawRoadsOf(CubeKey key) =>
        Entry(key, LeafKind.Roads) is { } bytes && Noted(key, bytes) && CubeLeafCodec.ReadSection(bytes, LeafKind.Roads) is { } s ? LeafRoads.Decode(s) : null;

    /// <summary>
    /// (#2709) A leaf's roads as <see cref="RoadsOf"/> gives them and its buildings, dressed as <see cref="Sections"/> dresses
    /// them, from one read of its entry (the walkers' settlement classes and footprints come with the roads the traffic
    /// reads); the decoded leaf's own when it is held. A leaf the server holds sends its buildings as a section of their own.
    /// </summary>
    public (RoadTile? Roads, BuildingTile? Buildings) StreetOf(CubeKey key)
    {
        if (Cached(key) is { } held) return (held.Roads, held.Buildings);
        bool remote = !_index.ContainsKey(key);
        if (Entry(key, LeafKind.Roads) is not { } bytes || !Noted(key, bytes)) return (null, null);
        var profile = _profiles[key];
        RoadTile? roads = null;
        if (CubeLeafCodec.ReadSection(bytes, LeafKind.Roads) is { } s)
        {
            roads = LeafRoads.Decode(s);
            roads.Profile = profile;
            roads = DressRoads?.Invoke(key, roads) ?? roads;
        }
        if ((remote ? Entry(key, LeafKind.Buildings) : bytes) is not { } more || CubeLeafCodec.ReadSection(more, LeafKind.Buildings) is not { } bs)
            return (roads, null);
        var c = new CubeLeafContent { Key = key, Profile = profile, Buildings = LeafBuildings.Decode(bs) };
        c.Buildings.Profile = profile;
        // the flat classes the leaf build sampled (#2697), with the buildings as a whole read gives them
        if (CubeLeafCodec.ReadSection(more, LeafKind.Settlement) is { } ss) c.Buildings.Settlement = c.Settlement = LeafSettlement.Decode(ss);
        Dress?.Invoke(c);
        return (roads, c.Buildings);
    }

    /// <summary>These leaves decoded and dressed (<see cref="Dress"/>) again on the next read: what they lose to the game's own buildings changed.</summary>
    public void Forget(IEnumerable<CubeKey> keys)
    {
        foreach (var k in keys) _cache.TryRemove(k, out _);
    }

    /// <summary>A leaf's entry as the bundle holds it (what a server sends); null where this copy's disk has none.</summary>
    public byte[]? LocalEntry(CubeKey key)
    {
        if (!_index.TryGetValue(key, out var at)) return null;
        using var fs = new FileStream(at.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (Moved(at.Path, fs) is { } rows)
        {
            if (!rows.TryGetValue(key, out var now)) return null;
            (at.Offset, at.Length) = now;
        }
        fs.Position = at.Offset;
        var bytes = new byte[at.Length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>
    /// Where a bundle's leaves are now, when a download wrote it again while this world is open (#2680: every leaf after the
    /// first new one moves); null while it is the file that was indexed. Read from the open handle, so the places and the bytes
    /// are of one file. Which leaves the region holds stays as it was opened: new ones come with the next world.
    /// </summary>
    private Dictionary<CubeKey, (long Offset, int Length)>? Moved(string path, FileStream fs)
    {
        var version = VersionOf(fs);
        if (!_versions.TryGetValue(path, out var opened) || opened == version) return null;
        if (_moved.TryGetValue(path, out var known) && known.Version == version) return known.Rows;
        fs.Position = 0;
        var rows = CubeBundle.ReadIndex(fs, CubeBundle.LeafMagic);
        _moved[path] = (version, rows);
        return rows;
    }

    private static (long Length, DateTime Written) VersionOf(FileStream fs) => (fs.Length, File.GetLastWriteTimeUtc(fs.SafeFileHandle));

    /// <summary>An entry with every section but <paramref name="kind"/> dropped (what a server sends for one section, #1655).</summary>
    public static byte[] OneSection(byte[] entry, LeafKind kind)
    {
        var others = CubeLeafCodec.ReadTable(entry).Table.Select(t => t.Kind).Where(k => k != kind).ToList();
        return others.Count == 0 ? entry : CubeLeafCodec.Replace(entry, [], others);
    }

    /// <summary>An entry from disk, else from the server (the whole, or one section); null where none came.</summary>
    private byte[]? Entry(CubeKey key, LeafKind? section = null)
    {
        if (_index.ContainsKey(key)) return LocalEntry(key);
        return _remote is { } r && r.Index.TryGetValue(key, out var e) ? r.Fetch(key, e, section) : null;
    }

    private CubeLeafContent? Read(CubeKey key)
    {
        if (Entry(key) is not { } bytes) return null;
        var c = CubeLeafContent.Decode(bytes);
        _profiles[key] = c.Profile;
        if (c.Roads is { } roads) c.Roads = DressRoads?.Invoke(key, roads) ?? roads;
        Dress?.Invoke(c);
        return c;
    }

    /// <summary>Keeps the entry's profile (its head); true, so it chains in a pattern.</summary>
    private bool Noted(CubeKey key, byte[] entry)
    {
        _profiles[key] = CubeLeafCodec.ReadProfile(entry);
        return true;
    }
}
