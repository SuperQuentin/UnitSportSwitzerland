using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The finished frames of a <c>--cube-network</c> run, kept in its temp folder so that a run stopped part way (the RAM guard, a
/// video game, a crash) goes on from them (#3219). Each frame's leaf sections go to <c>network_resume/&lt;frame&gt;.sections</c> as
/// soon as its work is done, written whole or not at all (a temp file renamed). The stage still writes every frame at the end, in
/// the driver's order, from memory or from here alike, so a resumed run writes the same bytes as a whole one.
/// <para>
/// A file carries the run's stamp: the preprocessor build (its module id), the stage's arguments, and the newest write time of
/// every file in the folders the stage reads (<see cref="InputsOf"/>: the raw roads, the OSM folder, the region with its
/// heights, buildings and JSON files), so a ground or a data file built again since makes every kept frame stale. One with another stamp is stale, never read, and replaced. The folder goes once
/// every frame is written (<see cref="Clear"/>).
/// </para>
/// </summary>
public sealed class NetworkResume
{
    public const string FolderName = "network_resume";
    private const uint Magic = 0x53455233;   // "3RES"
    private const ushort FormatVersion = 1;

    private readonly string _dir;
    private readonly byte[] _stamp;

    public NetworkResume(string temp, byte[] stamp)
    {
        _dir = Path.Combine(temp, FolderName);
        _stamp = stamp;
    }

    /// <summary>
    /// What a <c>--cube-network</c> run reads, as whole folders so that a file a loader opens later is never left out: the raw
    /// roads, the OSM folder (overlay, nodes, rail, tram stops, SITG signs, street names: everything <c>RegionData</c> finds
    /// beside the overlay) and the region (its bundles' heights and buildings, <c>places.json</c>, <c>transit_lines.json</c>).
    /// The stage writes into the region only at the very end, so a run stopped while writing it starts over: the safe side.
    /// </summary>
    public static string[] InputsOf(string rawDir, string osm, string region) => [rawDir, osm, region];

    /// <summary>Kept files found but not taken by <see cref="Load"/>: another stamp, or torn.</summary>
    public int Refused { get; private set; }

    /// <summary>
    /// The stamp of a run: the preprocessor build, the arguments in order, and the newest write time of every file under
    /// <paramref name="inputs"/> (folders or files; a missing one counts as none). Files under a <see cref="FolderName"/>
    /// folder are not inputs (the OSM folder may be the temp folder that holds it).
    /// </summary>
    public static byte[] StampOf(IReadOnlyList<string> args, IEnumerable<string> inputs)
    {
        var sb = new StringBuilder();
        sb.Append(typeof(NetworkResume).Assembly.ManifestModule.ModuleVersionId).Append('\n');
        foreach (var a in args) sb.Append(a).Append('\n');
        foreach (var path in inputs)
        {
            long newest = 0;
            if (Directory.Exists(path))
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    if (!IsKept(f)) newest = Math.Max(newest, File.GetLastWriteTimeUtc(f).Ticks);
            }
            else if (File.Exists(path)) newest = File.GetLastWriteTimeUtc(path).Ticks;
            sb.Append(path).Append('=').Append(newest).Append('\n');
        }
        return SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    private static bool IsKept(string file)
    {
        for (var d = Path.GetDirectoryName(file); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
            if (Path.GetFileName(d) == FolderName) return true;
        return false;
    }

    private string PathOf(CubeKey frame) => Path.Combine(_dir, $"F{frame.Face}_L{frame.Level}_{frame.X}_{frame.Y}.sections");

    /// <summary>Keeps a finished frame's sections; whole or not at all.</summary>
    public void Save(CubeKey frame, Dictionary<CubeKey, List<LeafSection>> sections)
    {
        Directory.CreateDirectory(_dir);
        string path = PathOf(frame), tmp = path + ".tmp";
        using (var w = new BinaryWriter(File.Create(tmp)))
        {
            w.Write(Magic);
            w.Write(FormatVersion);
            w.Write(_stamp.Length);
            w.Write(_stamp);
            WriteKey(w, frame);
            w.Write(sections.Count);
            foreach (var (leaf, list) in sections)
            {
                WriteKey(w, leaf);
                w.Write(list.Count);
                foreach (var s in list)
                {
                    w.Write((ushort)s.Kind);
                    w.Write(s.Version);
                    w.Write(s.Flags);
                    w.Write(s.Payload.Length);
                    w.Write(s.Payload);
                }
            }
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>A frame's sections kept by an earlier run with this run's stamp; null where none (or stale, or unreadable).</summary>
    public Dictionary<CubeKey, List<LeafSection>>? Load(CubeKey frame)
    {
        string path = PathOf(frame);
        if (!File.Exists(path)) return null;
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            if (r.ReadUInt32() != Magic || r.ReadUInt16() != FormatVersion) { Refused++; return null; }
            var stamp = r.ReadBytes(r.ReadInt32());
            if (!stamp.AsSpan().SequenceEqual(_stamp) || ReadKey(r) != frame) { Refused++; return null; }
            int leaves = r.ReadInt32();
            var sections = new Dictionary<CubeKey, List<LeafSection>>(leaves);
            for (int i = 0; i < leaves; i++)
            {
                var leaf = ReadKey(r);
                int n = r.ReadInt32();
                var list = new List<LeafSection>(n);
                for (int k = 0; k < n; k++)
                {
                    var kind = (LeafKind)r.ReadUInt16();
                    ushort version = r.ReadUInt16(), flags = r.ReadUInt16();
                    list.Add(new LeafSection(kind, version, flags, r.ReadBytes(r.ReadInt32())));
                }
                sections[leaf] = list;
            }
            if (r.BaseStream.Position == r.BaseStream.Length) return sections;
            Refused++;
            return null;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or InvalidDataException)
        {
            Refused++;
            return null;
        }
    }

    /// <summary>The kept frames gone: called once every frame is written.</summary>
    public void Clear()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static void WriteKey(BinaryWriter w, CubeKey k)
    {
        w.Write(k.Face);
        w.Write(k.Level);
        w.Write(k.X);
        w.Write(k.Y);
    }

    private static CubeKey ReadKey(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
}
