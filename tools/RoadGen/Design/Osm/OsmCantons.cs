namespace UnitSport.Tools.RoadGen.Design.Osm;

using System.IO.Compression;
using System.Text;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// The canton of each Swiss LV95 km tile, for an OSM import's zones (#2090): the canton column of MapCore's
/// <c>switzerland.bin</c> alone, 3 KB gzipped (<c>cantons.bin</c>, embedded as <c>osm_cantons.bin</c>), where the whole file
/// is 425 KB and the browser's build leaves it out (#2088). So an import in the browser gets the same zones as one natively.
/// <c>RoadGen --design-osm-cantons FILE</c> remakes it from <c>switzerland.bin</c>; <c>OsmImportTests</c> checks they agree.
/// Format: gzip of "CHCANT1", min E, min N, width, height (km tiles, int32 each), a byte per tile (row by row from the south,
/// 0 none, else 1 + the code's index), the codes' count and the codes (BinaryWriter strings).
/// </summary>
public sealed class OsmCantons
{
    private const string Magic = "CHCANT1";
    private readonly int _minE, _minN, _width, _height;
    private readonly byte[] _ids;
    private readonly List<string> _codes;

    private OsmCantons(int minE, int minN, int width, int height, byte[] ids, List<string> codes) =>
        (_minE, _minN, _width, _height, _ids, _codes) = (minE, minN, width, height, ids, codes);

    // read once, whichever thread asks first: the others wait for it (#2703)
    private static readonly Lazy<OsmCantons?> LazyBuiltIn = new(() =>
    {
        using var stream = typeof(OsmCantons).Assembly.GetManifestResourceStream("osm_cantons.bin");
        return stream is null ? null : Read(stream);
    });

    /// <summary>The table built into RoadGen; null when it is missing (never in a normal build).</summary>
    public static OsmCantons? BuiltIn() => LazyBuiltIn.Value;

    /// <summary>The canton's code at an LV95 point (metres), null outside Switzerland.</summary>
    public string? CodeAt(double e, double n)
    {
        int te = (int)Math.Floor(e / 1000) - _minE, tn = (int)Math.Floor(n / 1000) - _minN;
        if (te < 0 || tn < 0 || te >= _width || tn >= _height) return null;
        int id = _ids[tn * _width + te];
        return id == 0 || id > _codes.Count ? null : _codes[id - 1];
    }

    public static OsmCantons Read(Stream file)
    {
        using var z = new GZipStream(file, CompressionMode.Decompress);
        using var r = new BinaryReader(z, Encoding.UTF8);
        if (r.ReadString() != Magic) throw new InvalidDataException("not a cantons table");
        int minE = r.ReadInt32(), minN = r.ReadInt32(), width = r.ReadInt32(), height = r.ReadInt32();
        var ids = r.ReadBytes(width * height);
        var codes = new List<string>();
        for (int i = r.ReadInt32(); i > 0; i--) codes.Add(r.ReadString());
        return new OsmCantons(minE, minN, width, height, ids, codes);
    }

    /// <summary>The table from the full cantons (<c>switzerland.bin</c>'s), asked at each tile's middle over Switzerland's tiles.</summary>
    public static OsmCantons From(TileRewriter.Cantons cantons)
    {
        int minE = DesignValidator.SwissMinE, minN = DesignValidator.SwissMinN;
        int width = DesignValidator.SwissMaxE - minE, height = DesignValidator.SwissMaxN - minN;
        var ids = new byte[width * height];
        var codes = new List<string>();
        for (int tn = 0; tn < height; tn++)
            for (int te = 0; te < width; te++)
            {
                if (cantons.CodeAt((minE + te) * 1000.0 + 500, (minN + tn) * 1000.0 + 500) is not { } code) continue;
                int k = codes.IndexOf(code);
                if (k < 0) { codes.Add(code); k = codes.Count - 1; }
                ids[tn * width + te] = (byte)(k + 1);
            }
        return new OsmCantons(minE, minN, width, height, ids, codes);
    }

    public void Write(Stream file)
    {
        using var z = new GZipStream(file, CompressionLevel.SmallestSize, leaveOpen: true);
        using var w = new BinaryWriter(z, Encoding.UTF8);
        w.Write(Magic);
        w.Write(_minE); w.Write(_minN); w.Write(_width); w.Write(_height);
        w.Write(_ids);
        w.Write(_codes.Count);
        foreach (string c in _codes) w.Write(c);
    }

    /// <summary><c>RoadGen --design-osm-cantons FILE</c>: the table remade from <c>switzerland.bin</c> (looked for as the network stage does).</summary>
    public static int Make(string path, Action<string> log)
    {
        if (TileRewriter.Cantons.Find() is not { } cantons) { log("[osm-cantons] no switzerland.bin found"); return 2; }
        var table = From(cantons);
        using (var f = File.Create(path)) table.Write(f);
        log($"[osm-cantons] {table._codes.Count} cantons on {table._ids.Count(b => b != 0)} km tiles from {cantons.Source} -> {path} ({new FileInfo(path).Length} bytes)");
        return 0;
    }
}
