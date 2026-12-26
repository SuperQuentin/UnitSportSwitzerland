using System.IO.Compression;
using UnitSport.Terrain.Format;

namespace UnitSport.Net;

/// <summary>Which generated file an asset request refers to.</summary>
public enum AssetKind
{
    /// <summary>The whole terrain manifest, sent once on join.</summary>
    Manifest = 0,

    /// <summary>.terr height grid, 2 MB (1001² uint16, stored raw) — by far the largest per-tile payload.</summary>
    Chunk = 1,

    /// <summary>.road polylines.</summary>
    Roads = 2,

    /// <summary>.cover ground-cover raster, already deflate-compressed inside the format.</summary>
    Cover = 3,

    /// <summary>.trees instances.</summary>
    Trees = 4,

    /// <summary>.bldg building solids — can be 2 MB on a dense town tile.</summary>
    Buildings = 5,

    /// <summary>.holes carved terrain quads; present on very few tiles.</summary>
    Holes = 6,

    /// <summary>
    /// places.json, the searchable town index behind the Tab teleport.
    /// <para>
    /// Not tile-scoped, and easy to forget: it is the only asset the *UI* reads rather than
    /// the streamer, so a client without it connects fine, streams terrain fine, and simply
    /// shows an empty city list.
    /// </para>
    /// </summary>
    Places = 7,

    /// <summary>
    /// .terrc, the decimated companion tile — 20 KB against the full tile's 2 MB.
    /// <para>
    /// Worth more over the wire than on disk: the outer LOD rings are 280 of a client's 361
    /// tiles and render one vertex in ten or twenty, so serving them the full grid was 137 MB
    /// per anchor to draw 5 MB of mountains.
    /// </para>
    /// </summary>
    ChunkCoarse = 8,

    /// <summary>
    /// horizon.bin, the whole region's 100 m lattice in one file. Not tile-scoped, like
    /// <see cref="Places"/>: fetched once during sync so a streaming client sees mountains past
    /// its rings too.
    /// </summary>
    Horizon = 9,

    /// <summary>
    /// <c>&lt;id&gt;.ogg</c>, a burnt CD (<c>Audio/Cd</c>). Not a terrain file: served out of the
    /// server's CD directory, with the CD id carried in the tile's E field. Ogg is already
    /// compressed, so it goes out as is.
    /// </summary>
    Cd = 10,

    /// <summary>
    /// .water, the still water level of a tile (#298), already deflate-compressed inside the
    /// format. Only tiles with water have one; an older server answers "missing".
    /// </summary>
    Water = 11,

    /// <summary>
    /// landings.json, the region's boat landings and harbour jetties (#377). Not tile-scoped, like
    /// <see cref="Places"/>: fetched once during sync; an older server answers "missing".
    /// </summary>
    Landings = 12,

    /// <summary>
    /// The base URL this server's tiles are also served from over HTTP (#651), as UTF-8 text.
    /// Asked once during sync; a server without one, or an older one (which does not know the
    /// kind), answers "missing" and every file streams over ENet as before.
    /// </summary>
    HttpBase = 13,

    /// <summary>
    /// <c>fields_E_N.fld</c>, a tile's farm fields (#494). Only tiles with fields have one: the
    /// others answer "missing" and their fields stay natural.
    /// </summary>
    Fields = 14,

    /// <summary>
    /// <c>pistes_E_N.pst</c>, a tile's ski slopes (#887). Only tiles a slope touches have one: the
    /// others answer "missing".
    /// </summary>
    Pistes = 15,

    /// <summary>
    /// <c>ropeways.json</c>, the region's OSM aerialways (#915). Not tile-scoped, like
    /// <see cref="Landings"/>: fetched once during sync; an older server answers "missing".
    /// </summary>
    Ropeways = 16,

    /// <summary>
    /// <c>pois.bin</c>, the region's points of interest (#1224). Not tile-scoped, like <see cref="Ropeways"/>:
    /// fetched once during sync; an older server answers "missing" (an empty catalogue: adventure places idle).
    /// </summary>
    Pois = 17,

    /// <summary>
    /// <c>atlas_facts.json</c>, the region's Wikidata facts for the Swiss Atlas's cards (#1224). Not
    /// tile-scoped, like <see cref="Pois"/>; an older server answers "missing" (cards keep their generated line).
    /// </summary>
    AtlasFacts = 18,

    /// <summary>
    /// The SHA-256 of the tile index and of each region file the server has (<see cref="AssetDigest"/>, #1380),
    /// as JSON. A returning client fetches only what differs from its cached copies. An older server does not
    /// know the kind and answers "missing" (no protocol bump): the client fetches everything.
    /// </summary>
    Digest = 19,

    /// <summary>
    /// The server's <see cref="Terrain.Leaves.LeafIndex"/> under <c>--frame earth</c> (#1655): every leaf it holds, its entry's
    /// size and its bundle's stamp. Not tile-scoped; asked once per join. Built in memory from the server's leaves, never read
    /// from the chunk directory; a server with no leaves (or an older one) answers "missing".
    /// </summary>
    LeafIndex = 20,

    /// <summary>
    /// One leaf's <c>.cubl</c> entry (#1655), keyed by its <c>CubeKey</c> through <c>RequestCubeAsset</c>, not by a tile:
    /// the whole entry, or an entry holding only the section asked for. Cached as <see cref="AssetStream.LeafCacheName"/>.
    /// </summary>
    Leaf = 21,

    /// <summary>
    /// The server's <see cref="Terrain.Leaves.PyramidIndex"/> under <c>--frame earth</c> (#1656): every tile of the globe's
    /// pyramid on its disk, its bits, size and stamp, and the pyramid's lakes. Asked once per join; a server with no pyramid
    /// of its own (or an older one) answers "missing" (no protocol bump), and the client keeps its own and the shipped base.
    /// </summary>
    PyramidIndex = 22,

    /// <summary>
    /// One tile of the pyramid (#1656), by its <c>CubeKey</c> through <c>RequestCubeAsset</c>: section 0 its heights (a
    /// <c>CUBT</c> entry), section 1-12 that month's colour (a one-image <c>CUBC</c> entry). Cached as
    /// <see cref="AssetStream.PyramidCacheName"/>; sent as stored (both are compressed already).
    /// </summary>
    Pyramid = 23,

    /// <summary>
    /// <c>addr_E_N.adr</c>, a tile's GWR entrances (#2462, #2525): the street names and house numbers its signs show. Only
    /// tiles with addresses have one; the others, and an older server (which does not know the kind), answer "missing"
    /// (no protocol bump), and that tile shows no plates.
    /// </summary>
    Addresses = 24,

    /// <summary>
    /// <c>airport_sites.json</c>, the networks of every airport the server has (<see cref="Terrain.Format.Airports.AirportSitePack"/>,
    /// #2580), from all its region folders. Not tile-scoped; built in memory, never read from the chunk directory; asked once per
    /// join. A server with none, or an older one, answers "missing" (no protocol bump): the client keeps its own.
    /// </summary>
    AirportSites = 25,
}

/// <summary>
/// Shared constants and helpers for streaming generated terrain files over the ENet link.
///
/// <para>
/// The unit of transfer is the <b>raw file</b>, byte for byte. Re-encoding on the server
/// would cost CPU, risk drifting from what the preprocessor wrote, and defeat the client's
/// on-disk cache — which stores what it receives under the ordinary filename so the ordinary
/// decoders read it back with no special case.
/// </para>
/// </summary>
public static class AssetStream
{
    /// <summary>
    /// Payload bytes per fragment.
    ///
    /// ENet fragments reliable packets itself, but handing it a 2 MB packet stalls the
    /// channel until the whole thing is acknowledged. Slicing in the application keeps each
    /// send small enough to interleave, and lets the server meter bandwidth per peer.
    /// </summary>
    public const int FragmentBytes = 24 * 1024;

    /// <summary>
    /// Transfer channel for bulk data.
    ///
    /// Player transforms ride the default channel. ENet guarantees ordering per channel, so
    /// putting a multi-megabyte building tile on the same one would head-of-line block every
    /// position update behind it and make everyone else visibly stutter.
    /// </summary>
    public const int Channel = 2;

    /// <summary>Filename a kind maps to inside the chunk directory.</summary>
    public static string FileNameFor(AssetKind kind, TileId id) => kind switch
    {
        AssetKind.Manifest => "manifest.json",
        AssetKind.Places => PlaceIndex.FileName,
        AssetKind.Horizon => HorizonFormat.FileName,
        AssetKind.Chunk => ChunkFormat.ChunkFileName(id),
        AssetKind.ChunkCoarse => ChunkFormat.CoarseFileName(id),
        AssetKind.Roads => RoadFormat.FileName(id),
        AssetKind.Cover => CoverFormat.FileName(id),
        AssetKind.Trees => TreeFormat.FileName(id),
        AssetKind.Buildings => BuildingFormat.FileName(id),
        AssetKind.Holes => HoleFormat.FileName(id),
        // N picks the file (#1153): 0 the CD, 1 its voice stem, 2 its music stem, 3 its tracked performance
        AssetKind.Cd => id.N switch { 1 => $"{id.E}.voc.ogg", 2 => $"{id.E}.inst.ogg", 3 => $"{id.E}.motion", _ => $"{id.E}.ogg" },
        AssetKind.Water => WaterFormat.FileName(id),
        AssetKind.Landings => LandingIndex.FileName,
        AssetKind.HttpBase => "",
        AssetKind.Fields => FieldFormat.FileName(id),
        AssetKind.Pistes => PisteFormat.FileName(id),
        AssetKind.Addresses => AddressFormat.FileName(id),
        AssetKind.Ropeways => RopewayInfoIndex.FileName,
        AssetKind.Pois => PoiFile.FileName,
        AssetKind.AtlasFacts => "atlas_facts.json",
        AssetKind.AirportSites => Terrain.Format.Airports.AirportSitePack.FileName,
        AssetKind.Digest => "",
        AssetKind.LeafIndex => Terrain.Leaves.LeafIndex.FileName,
        AssetKind.Leaf => "",   // by CubeKey: LeafCacheName
        AssetKind.PyramidIndex => Terrain.Leaves.PyramidIndex.FileName,
        AssetKind.Pyramid => "",   // by CubeKey: PyramidCacheName
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Kinds a client may fetch from the HTTP mirror (#651): files that sit in the chunk directory as
    /// they are. Not the manifest, the landings or the places (a server may serve an override in their place: #2236
    /// merges other regions' places), nor CDs (another directory).
    /// </summary>
    public static bool ServedOverHttp(AssetKind kind) =>
        kind is not (AssetKind.Manifest or AssetKind.Landings or AssetKind.Places or AssetKind.Cd or AssetKind.HttpBase or AssetKind.Digest
            or AssetKind.LeafIndex or AssetKind.Leaf or AssetKind.PyramidIndex or AssetKind.Pyramid or AssetKind.AirportSites);

    /// <summary>
    /// True for kinds whose format already compresses its own payload, so deflating again
    /// only burns CPU to add a few bytes.
    /// </summary>
    public static bool IsAlreadyCompressed(AssetKind kind) => kind is AssetKind.Cover or AssetKind.Cd or AssetKind.Water or AssetKind.Pistes;

    /// <summary>
    /// The client's cache file for a streamed leaf entry (#1655), in the tile cache beside the flat tiles (the same cap,
    /// Clear and trim): its key, its bundle's stamp (a rebuilt bundle's leaves miss and are fetched again; the old files
    /// age out), and the section when only one was fetched.
    /// </summary>
    public static string LeafCacheName(CubeKey key, uint stamp, LeafKind? section) =>
        $"leaf_{key.FileStem}_{stamp:x8}{(section is { } s ? $".s{(int)s}" : "")}.culf";

    /// <summary>
    /// The client's cache file for a streamed pyramid tile (#1656), beside the leaves in the tile cache: its key, its stamp
    /// (a rebuilt tile misses and is fetched again), and the section (0 heights, 1-12 a month's colour).
    /// </summary>
    public static string PyramidCacheName(CubeKey key, uint stamp, int section, int body = 0) =>
        body == 0 ? $"pyr_{key.FileStem}_{stamp:x8}.s{section}.cubt" : $"pyr{body}_{key.FileStem}_{stamp:x8}.s{section}.cubt";

    /// <summary>
    /// The body a cube request is for (#1656, room for H7's planets): <c>RequestCubeAsset</c>'s section argument carries it in
    /// its high bits, the section (a <c>LeafKind</c>, a pyramid month) in the low byte. The Earth is body 0, so its requests are
    /// the same bytes as before (protocol 95's RPC unchanged); a server answers "missing" for a body it does not serve. The
    /// index asks (<see cref="AssetKind.LeafIndex"/>, <see cref="AssetKind.PyramidIndex"/>) name a body by their tile's E
    /// the same way, 0 the Earth. <c>CubeKey</c> stays body-free.
    /// </summary>
    public static class CubeSection
    {
        public static int Pack(int body, int section) => (body & 0xFF) << 8 | (section & 0xFF);

        public static (int Body, int Section) Unpack(int packed) => ((packed >> 8) & 0xFF, packed & 0xFF);
    }

    /// <summary>Deflates a payload, returning null when the result is not smaller.</summary>
    public static byte[]? TryCompress(byte[] payload)
    {
        using var output = new MemoryStream(payload.Length);
        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
            deflate.Write(payload, 0, payload.Length);

        return output.Length < payload.Length ? output.ToArray() : null;
    }

    /// <summary>Inflates a payload produced by <see cref="TryCompress"/>.</summary>
    public static byte[] Decompress(byte[] compressed, int expectedLength)
    {
        using var input = new MemoryStream(compressed);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        var output = new MemoryStream(expectedLength);
        deflate.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>
    /// CRC-32 of a payload, used to reject a transfer that arrived truncated or interleaved
    /// wrongly before it is written into the cache. A corrupt cached chunk would otherwise be
    /// believed forever.
    /// </summary>
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)(-(int)(crc & 1)));
        }
        return ~crc;
    }
}
