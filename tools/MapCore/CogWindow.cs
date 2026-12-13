using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace UnitSport.Map;

/// <summary>
/// A window of a remote Cloud-Optimised GeoTIFF, read by HTTP range requests and never whole (#2195, Ontario P1):
/// NRCan's HRDEM products are one COG each, 36-111 GB, of which a city wants a few hundred MB.
///
/// <para>
/// <see cref="OpenAsync"/> reads the full-resolution image's header (a few KB; overviews are skipped). A window is a
/// rectangle of whole internal tiles: <see cref="PlanAsync"/> reads only those tiles' rows of the offset and byte-count
/// arrays (7.6 MB each in a 500 km mosaic, of which a window wants kilobytes) and knows the window's exact size before a
/// byte of data moves. <see cref="FetchAsync"/> takes the tiles in parallel, runs of neighbours as one request, each
/// tile kept as a file in a cache directory as it lands (a rerun skips what is there: resumable), then writes a local
/// tiled BigTIFF of the window: the source's compressed tiles copied as they are (no recompression, so every height is
/// the source's to the bit), its georeferencing, geokeys and nodata, which <c>TiffFloat</c> and GDAL both read.
/// </para>
/// </summary>
public sealed class CogWindow
{
    public string Url { get; private init; } = "";
    public int Width, Height, TileW, TileH;
    public int Compression, Predictor, Bits, Format, Samples;
    public double[] Scale = [], Tie = [];
    public ushort[] GeoKeys = [];
    public double[] GeoDoubles = [];
    public string GeoAscii = "", NoData = "";

    /// <summary>The image's projected CRS (ProjectedCSTypeGeoKey), or its geographic one, if the geokeys say.</summary>
    public int? Epsg
    {
        get
        {
            for (int k = 4; k + 3 < GeoKeys.Length; k += 4)
                if (GeoKeys[k] is 3072 or 2048 && GeoKeys[k + 1] == 0 && GeoKeys[k + 3] is > 0 and < 32767) return GeoKeys[k + 3];
            return null;
        }
    }

    public int TilesAcross => (Width + TileW - 1) / TileW;
    public int TilesDown => (Height + TileH - 1) / TileH;

    /// <summary>The corner of pixel (0, 0) in the CRS (the tie point read as a pixel corner, GeoTIFF's default "area").</summary>
    public double CornerX => Tie[3] - Tie[0] * Scale[0];
    public double CornerY => Tie[4] + Tie[1] * Scale[1];

    private bool _big;
    private (int Type, long Count, long At) _offsets, _counts;

    /// <summary>A window: whole tiles <c>[C0, C1] × [R0, R1]</c>, their offsets and byte counts in the source, row-major.</summary>
    public sealed record Window(CogWindow Cog, int C0, int R0, int C1, int R1, long[] Offsets, long[] Counts)
    {
        public int Across => C1 - C0 + 1;
        public int Down => R1 - R0 + 1;
        public long Bytes => Counts.Sum();
        public int Tiles => Offsets.Length;
        public int Sparse => Counts.Count(c => c == 0);
        public int Width => Math.Min((C1 + 1) * Cog.TileW, Cog.Width) - C0 * Cog.TileW;
        public int Height => Math.Min((R1 + 1) * Cog.TileH, Cog.Height) - R0 * Cog.TileH;
    }

    public static async Task<CogWindow> OpenAsync(HttpClient http, string url, CancellationToken ct = default)
    {
        var head = await RangeAsync(http, url, 0, 65536, ct);
        var c = new CogWindow { Url = url };
        bool le = head[0] == 'I' && head[1] == 'I';
        if (!le) throw new InvalidDataException($"{url}: only little-endian COGs are read (GDAL writes them so)");
        int magic = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(2));
        c._big = magic == 43;
        if (magic != 42 && !c._big) throw new InvalidDataException($"{url}: not a TIFF (magic {magic})");
        long ifd = c._big ? (long)BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(8)) : BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));

        async Task<byte[]> Bytes(long at, long length)
        {
            if (at + length <= head.Length) return head.AsSpan((int)at, (int)length).ToArray();
            return await RangeAsync(http, url, at, length, ct);
        }

        var countBytes = await Bytes(ifd, c._big ? 8 : 2);
        long count = c._big ? (long)BinaryPrimitives.ReadUInt64LittleEndian(countBytes) : BinaryPrimitives.ReadUInt16LittleEndian(countBytes);
        int entrySize = c._big ? 20 : 12;
        var entries = await Bytes(ifd + (c._big ? 8 : 2), count * entrySize);
        c.Compression = 1; c.Predictor = 1; c.Samples = 1; c.Format = 1;
        for (int i = 0; i < count; i++)
        {
            var e = entries.AsSpan(i * entrySize, entrySize);
            int tag = BinaryPrimitives.ReadUInt16LittleEndian(e), type = BinaryPrimitives.ReadUInt16LittleEndian(e[2..]);
            long n = c._big ? (long)BinaryPrimitives.ReadUInt64LittleEndian(e[4..]) : BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
            int unit = TypeSize(type);
            int inline = c._big ? 8 : 4;
            long at = c._big ? (long)BinaryPrimitives.ReadUInt64LittleEndian(e[12..]) : BinaryPrimitives.ReadUInt32LittleEndian(e[8..]);
            if (tag is 324 or 325)
            {
                // the tile arrays: kept as where they are, read by row when a window wants them
                var where = (type, n, unit * n <= inline ? -1L : at);
                if (tag == 324) c._offsets = where; else c._counts = where;
                if (unit * n <= inline) throw new InvalidDataException($"{url}: a one-tile image is not a COG worth windowing");
                continue;
            }
            byte[] val = unit * n <= inline ? e.Slice(c._big ? 12 : 8, inline).ToArray() : await Bytes(at, unit * n);
            long Int(int k) => type switch { 3 => BinaryPrimitives.ReadUInt16LittleEndian(val.AsSpan(2 * k)), 4 => BinaryPrimitives.ReadUInt32LittleEndian(val.AsSpan(4 * k)), 16 => (long)BinaryPrimitives.ReadUInt64LittleEndian(val.AsSpan(8 * k)), _ => val[k] };
            double[] Doubles() => Enumerable.Range(0, (int)n).Select(k => BinaryPrimitives.ReadDoubleLittleEndian(val.AsSpan(8 * k))).ToArray();
            string Ascii() => Encoding.ASCII.GetString(val, 0, (int)Math.Min(n, val.Length)).TrimEnd('\0');
            switch (tag)
            {
                case 256: c.Width = (int)Int(0); break;
                case 257: c.Height = (int)Int(0); break;
                case 258: c.Bits = (int)Int(0); break;
                case 259: c.Compression = (int)Int(0); break;
                case 277: c.Samples = (int)Int(0); break;
                case 317: c.Predictor = (int)Int(0); break;
                case 322: c.TileW = (int)Int(0); break;
                case 323: c.TileH = (int)Int(0); break;
                case 339: c.Format = (int)Int(0); break;
                case 33550: c.Scale = Doubles(); break;
                case 33922: c.Tie = Doubles(); break;
                case 34735: c.GeoKeys = Enumerable.Range(0, (int)n).Select(k => (ushort)Int(k)).ToArray(); break;
                case 34736: c.GeoDoubles = Doubles(); break;
                case 34737: c.GeoAscii = Ascii(); break;
                case 42113: c.NoData = Ascii(); break;
            }
        }
        if (c.TileW == 0 || c._offsets.Count == 0) throw new InvalidDataException($"{url}: not tiled");
        if (c.Scale.Length < 2 || c.Tie.Length < 6) throw new InvalidDataException($"{url}: no pixel scale / tie point");
        if (c.Samples != 1) throw new InvalidDataException($"{url}: {c.Samples} bands (one expected)");
        return c;
    }

    private static int TypeSize(int type) => type switch { 3 or 8 => 2, 4 or 9 or 11 => 4, 5 or 10 or 12 or 16 or 17 => 8, _ => 1 };

    /// <summary>
    /// The whole tiles under a box in the image's CRS (clamped to the image), with their offsets and byte counts:
    /// two range reads per tile row. Null when the box misses the image.
    /// </summary>
    public async Task<Window?> PlanAsync(HttpClient http, double minX, double minY, double maxX, double maxY, CancellationToken ct = default)
    {
        double px = Scale[0], py = Scale[1];
        int c0 = (int)Math.Floor((minX - CornerX) / px / TileW), c1 = (int)Math.Floor((maxX - CornerX) / px / TileW);
        int r0 = (int)Math.Floor((CornerY - maxY) / py / TileH), r1 = (int)Math.Floor((CornerY - minY) / py / TileH);
        c0 = Math.Max(c0, 0); r0 = Math.Max(r0, 0);
        c1 = Math.Min(c1, TilesAcross - 1); r1 = Math.Min(r1, TilesDown - 1);
        if (c0 > c1 || r0 > r1) return null;
        int across = c1 - c0 + 1, down = r1 - r0 + 1;
        var offsets = new long[across * down];
        var counts = new long[across * down];
        await Parallel.ForEachAsync(Enumerable.Range(r0, down), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (r, token) =>
        {
            long first = (long)r * TilesAcross + c0;
            var o = await ArraySliceAsync(http, _offsets, first, across, token);
            var n = await ArraySliceAsync(http, _counts, first, across, token);
            Array.Copy(o, 0, offsets, (r - r0) * across, across);
            Array.Copy(n, 0, counts, (r - r0) * across, across);
        });
        return new Window(this, c0, r0, c1, r1, offsets, counts);
    }

    private async Task<long[]> ArraySliceAsync(HttpClient http, (int Type, long Count, long At) array, long first, int n, CancellationToken ct)
    {
        int unit = TypeSize(array.Type);
        var bytes = await RangeAsync(http, Url, array.At + first * unit, (long)n * unit, ct);
        var v = new long[n];
        for (int k = 0; k < n; k++)
            v[k] = unit == 8 ? (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8 * k)) : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4 * k));
        return v;
    }

    /// <summary>
    /// Takes a window's tiles into <paramref name="cacheDir"/> (one file a tile, <c>.part</c> until whole; a tile
    /// already there at its size is skipped) and writes <paramref name="outPath"/>, a tiled BigTIFF of the window.
    /// Runs of neighbouring tiles within <paramref name="mergeBytes"/> go as one request.
    /// </summary>
    public static async Task<(long Fetched, int Skipped)> FetchAsync(HttpClient http, Window w, string cacheDir, string outPath,
        int parallel = 16, long mergeBytes = 8L << 20, Action<long>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(cacheDir);
        string TileFile(int k) => Path.Combine(cacheDir, $"{w.R0 + k / w.Across}_{w.C0 + k % w.Across}.tile");

        // the tiles still to fetch, in file order, merged into runs
        var todo = new List<int>();
        int skipped = 0;
        for (int k = 0; k < w.Tiles; k++)
        {
            if (w.Counts[k] == 0) continue;
            var f = new FileInfo(TileFile(k));
            if (f.Exists && f.Length == w.Counts[k]) { skipped++; continue; }
            todo.Add(k);
        }
        todo.Sort((a, b) => w.Offsets[a].CompareTo(w.Offsets[b]));
        var runs = new List<List<int>>();
        foreach (int k in todo)
        {
            var last = runs.Count > 0 ? runs[^1] : null;
            if (last != null)
            {
                long end = w.Offsets[last[^1]] + w.Counts[last[^1]];
                if (w.Offsets[k] >= end && w.Offsets[k] - end <= 64 << 10 && w.Offsets[k] + w.Counts[k] - w.Offsets[last[0]] <= mergeBytes)
                {
                    last.Add(k);
                    continue;
                }
            }
            runs.Add([k]);
        }

        long fetched = 0;
        await Parallel.ForEachAsync(runs, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct }, async (run, token) =>
        {
            long start = w.Offsets[run[0]], end = w.Offsets[run[^1]] + w.Counts[run[^1]];
            var bytes = await RangeAsync(http, w.Cog.Url, start, end - start, token);
            foreach (int k in run)
            {
                string path = TileFile(k), part = path + ".part";
                await File.WriteAllBytesAsync(part, bytes.AsMemory((int)(w.Offsets[k] - start), (int)w.Counts[k]).ToArray(), token);
                File.Move(part, path, overwrite: true);
            }
            progress?.Invoke(Interlocked.Add(ref fetched, end - start));
        });

        WriteTiff(w, TileFile, outPath);
        return (fetched, skipped);
    }

    /// <summary>The window as a little-endian tiled BigTIFF: the header and IFD, the arrays, then the tiles in row order.</summary>
    private static void WriteTiff(Window w, Func<int, string> tileFile, string outPath)
    {
        var cog = w.Cog;
        // the window's pixel (0, 0) corner, and the tie point there (same raster type as the source's geokeys say)
        double x0 = cog.CornerX + (double)w.C0 * cog.TileW * cog.Scale[0];
        double y0 = cog.CornerY - (double)w.R0 * cog.TileH * cog.Scale[1];
        double tieI = cog.Tie[0], tieJ = cog.Tie[1];
        // keep the source's convention: a tie at pixel (tieI, tieJ), moved by the window's offset
        double[] tie = [tieI, tieJ, 0, x0 + tieI * cog.Scale[0], y0 - tieJ * cog.Scale[1], 0];

        var tags = new List<(ushort Tag, ushort Type, long Count, byte[] Data)>();
        void Short(ushort tag, params ushort[] v) => tags.Add((tag, 3, v.Length, v.SelectMany(BitConverter.GetBytes).ToArray()));
        void Long(ushort tag, uint v) => tags.Add((tag, 4, 1, BitConverter.GetBytes(v)));
        void Doubles(ushort tag, double[] v) => tags.Add((tag, 12, v.Length, v.SelectMany(BitConverter.GetBytes).ToArray()));
        void Ascii(ushort tag, string s) { var b = Encoding.ASCII.GetBytes(s + "\0"); tags.Add((tag, 2, b.Length, b)); }

        Long(256, (uint)w.Width);
        Long(257, (uint)w.Height);
        Short(258, (ushort)cog.Bits);
        Short(259, (ushort)cog.Compression);
        Short(262, 1);
        Short(277, 1);
        Short(284, 1);
        if (cog.Predictor != 1) Short(317, (ushort)cog.Predictor);
        Long(322, (uint)cog.TileW);
        Long(323, (uint)cog.TileH);
        tags.Add((324, 16, w.Tiles, new byte[8 * w.Tiles])); // offsets, filled below
        tags.Add((325, 16, w.Tiles, w.Counts.SelectMany(c => BitConverter.GetBytes((ulong)c)).ToArray()));
        Short(339, (ushort)cog.Format);
        Doubles(33550, cog.Scale);
        Doubles(33922, tie);
        if (cog.GeoKeys.Length > 0) Short(34735, cog.GeoKeys);
        if (cog.GeoDoubles.Length > 0) Doubles(34736, cog.GeoDoubles);
        if (cog.GeoAscii.Length > 0) Ascii(34737, cog.GeoAscii);
        if (cog.NoData.Length > 0) Ascii(42113, cog.NoData);
        tags.Sort((a, b) => a.Tag.CompareTo(b.Tag));

        long ifdAt = 16, ifdBytes = 8 + 20L * tags.Count + 8;
        long extraAt = ifdAt + ifdBytes;
        var extraOffsets = new long[tags.Count];
        long cursor = extraAt;
        for (int t = 0; t < tags.Count; t++)
            if (tags[t].Data.Length > 8)
            {
                extraOffsets[t] = cursor;
                cursor += (tags[t].Data.Length + 7) & ~7;
            }
        long dataAt = cursor;
        var tileOffsets = new long[w.Tiles];
        for (int k = 0; k < w.Tiles; k++)
        {
            if (w.Counts[k] == 0) continue;
            tileOffsets[k] = cursor;
            cursor += w.Counts[k];
        }
        int offIndex = tags.FindIndex(t => t.Tag == 324);
        tags[offIndex] = (324, 16, w.Tiles, tileOffsets.SelectMany(o => BitConverter.GetBytes((ulong)o)).ToArray());

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        string tmp = outPath + ".part";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((byte)'I'); bw.Write((byte)'I'); bw.Write((ushort)43); bw.Write((ushort)8); bw.Write((ushort)0);
            bw.Write((ulong)ifdAt);
            bw.Write((ulong)tags.Count);
            for (int t = 0; t < tags.Count; t++)
            {
                var (tag, type, n, data) = tags[t];
                bw.Write(tag); bw.Write(type); bw.Write((ulong)n);
                if (data.Length <= 8) { bw.Write(data); bw.Write(new byte[8 - data.Length]); }
                else bw.Write((ulong)extraOffsets[t]);
            }
            bw.Write(0UL);
            for (int t = 0; t < tags.Count; t++)
                if (tags[t].Data.Length > 8)
                {
                    bw.Write(tags[t].Data);
                    bw.Write(new byte[((tags[t].Data.Length + 7) & ~7) - tags[t].Data.Length]);
                }
            if (fs.Position != dataAt) throw new InvalidOperationException("TIFF layout mismatch");
            for (int k = 0; k < w.Tiles; k++)
            {
                if (w.Counts[k] == 0) continue;
                var bytes = File.ReadAllBytes(tileFile(k));
                if (bytes.Length != w.Counts[k]) throw new InvalidDataException($"{tileFile(k)}: {bytes.Length} bytes, {w.Counts[k]} expected");
                bw.Write(bytes);
            }
        }
        File.Move(tmp, outPath, overwrite: true);
    }

    /// <summary>One byte range, retried on a dropped connection; an answer that is not the range asked for is refused.</summary>
    public static async Task<byte[]> RangeAsync(HttpClient http, string url, long start, long length, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Range = new RangeHeaderValue(start, start + length - 1);
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (resp.StatusCode != System.Net.HttpStatusCode.PartialContent && !(start == 0 && resp.IsSuccessStatusCode))
                    throw new HttpRequestException($"{url}: range {start}+{length} answered {(int)resp.StatusCode}");
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                if (bytes.Length < length && resp.Content.Headers.ContentRange?.Length is { } total && start + bytes.Length >= total)
                    return bytes; // the file's end
                if (bytes.Length < length) throw new IOException($"{url}: {bytes.Length} of {length} bytes");
                return bytes.Length == length ? bytes : bytes.AsSpan(0, (int)length).ToArray();
            }
            catch (Exception) when (attempt < 6 && !ct.IsCancellationRequested)
            {
                await Task.Delay(400 * attempt * attempt, ct);
            }
        }
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Width}x{Height} px of {Scale[0]} m, tiles {TileW}x{TileH}, compression {Compression}, predictor {Predictor}, EPSG:{Epsg}, nodata '{NoData}'");
}
