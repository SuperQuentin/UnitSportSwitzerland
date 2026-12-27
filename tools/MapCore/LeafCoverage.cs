using System.Collections.Concurrent;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;

namespace UnitSport.Map;

/// <summary>
/// Which kilometre tiles the Earth leaves on disk cover (#2680): what "real terrain is ready here" means in the default
/// world. A leaf is a cell of the cube sphere (~575 m), so a tile lies on several and shares those at its edge.
/// </summary>
public static class LeafCoverage
{
    /// <summary>The level the leaves are built at (<c>--cube</c>'s default).</summary>
    public const int Level = 14;

    private static readonly ConcurrentDictionary<TileId, CubeKey[]> Under = new();

    /// <summary>The leaves under a tile, as the heights stage picks them (<see cref="FrameDriver.LeavesUnderLv95"/>).</summary>
    public static CubeKey[] LeavesOf(TileId tile) =>
        Under.GetOrAdd(tile, t => FrameDriver.LeavesUnderLv95([t], Level).ToArray());

    /// <summary>Every leaf in a region folder's own bundles; one that cannot be read counts for nothing.</summary>
    public static HashSet<CubeKey> Read(string region)
    {
        var leaves = new HashSet<CubeKey>();
        if (!Directory.Exists(region)) return leaves;
        foreach (var path in Directory.EnumerateFiles(region, "*.cubl"))
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                leaves.UnionWith(CubeBundle.ReadIndex(fs, CubeBundle.LeafMagic).Keys);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        return leaves;
    }

    /// <summary>
    /// The tiles that are finished: every leaf under them on disk, and no run that stopped half way over them. A tile a run
    /// did finish needs only one of its leaves: a leaf with no height at all under it is never written.
    /// </summary>
    public static HashSet<TileId> Ready(IReadOnlySet<CubeKey> leaves, SetupState state)
    {
        var candidates = new HashSet<TileId>();
        foreach (var leaf in leaves)
        {
            var c = leaf.Centre;
            var (e, n) = SwissGeodesy.ToLv95(c.LatDeg, c.LonDeg);
            var at = TileId.FromLv95(e, n);
            for (int de = -1; de <= 1; de++)
                for (int dn = -1; dn <= 1; dn++)
                    if (CountryData.InGrid(at.E + de, at.N + dn)) candidates.Add(new TileId(at.E + de, at.N + dn));
        }
        return candidates.AsParallel().Where(t =>
        {
            string key = SetupState.Key(t);
            if (state.LeavesStarted.Contains(key)) return false;
            var under = LeavesOf(t);
            return state.LeavesDone.ContainsKey(key) ? under.Any(leaves.Contains) : under.All(leaves.Contains);
        }).ToHashSet();
    }
}

/// <summary>
/// What a cube run has to do for a selection (#2680): the tiles to build, the box the stages run over and every tile whose
/// leaves they rewrite. The box reaches past the tiles, so that a stage that takes leaves by their centre takes the same
/// ones as the heights stage, which takes every leaf a tile touches.
/// </summary>
public sealed class CubeWork
{
    /// <summary>Past the tiles: more than from a leaf's edge to its centre.</summary>
    public const double PadM = 450;

    /// <summary>The layers that go into the leaves: a tile built without one of them is built again when it is asked for.</summary>
    public const Layers InLeaves = Layers.Roads | Layers.Buildings | Layers.Cadastre | Layers.Routes | Layers.Osm | Layers.Fields | Layers.Pistes;

    /// <summary>The selected tiles that are not ready, or lack a layer asked for.</summary>
    public required IReadOnlyList<TileId> ToBuild { get; init; }

    /// <summary>
    /// Finished tiles beside them that share a leaf with what is built: their leaves are written again, so their sources are
    /// needed again.
    /// </summary>
    public required IReadOnlyList<TileId> Again { get; init; }

    /// <summary>
    /// Tiles beside them whose heights are on disk but that were not asked for: the box makes some of their leaves, without
    /// all they need, so they must not read as ready.
    /// </summary>
    public required IReadOnlyList<TileId> Partly { get; init; }

    /// <summary>LV95 metres; null when there is nothing to build.</summary>
    public (double MinE, double MinN, double MaxE, double MaxN)? Box { get; init; }

    public static CubeWork None { get; } = new() { ToBuild = [], Again = [], Partly = [] };

    public bool Any => ToBuild.Count > 0;

    /// <summary>Every tile whose leaves the run rewrites.</summary>
    public IEnumerable<TileId> Tiles => ToBuild.Concat(Again);

    public static CubeWork For(IReadOnlyCollection<TileId> selected, LocalState local, SetupState state, Layers layers)
    {
        var toBuild = selected.Where(t => !local.LeafReady.Contains(t)
            || (state.LeavesDone.TryGetValue(SetupState.Key(t), out var done) && (layers & InLeaves & ~done) != 0)).ToList();
        if (toBuild.Count == 0) return None;

        var box = (MinE: toBuild.Min(t => t.MinE) - PadM, MinN: toBuild.Min(t => t.MinN) - PadM,
                   MaxE: toBuild.Max(t => t.MinE) + 1000 + PadM, MaxN: toBuild.Max(t => t.MinN) + 1000 + PadM);
        var building = toBuild.ToHashSet();
        // the heights stage builds every leaf in the box over any height source on disk, not the selected tiles' alone
        var beside = local.Downloaded.Where(t => t.MinE + 1000 > box.MinE && t.MinE < box.MaxE && t.MinN + 1000 > box.MinN && t.MinN < box.MaxN
            && !building.Contains(t)).ToList();
        var again = new HashSet<TileId>();
        if (local.LeafReady.Count > 0)
        {
            bool Inside(TileId t) => t.MinE >= box.MinE && t.MinN >= box.MinN && t.MinE + 1000 <= box.MaxE && t.MinN + 1000 <= box.MaxN;
            var next = new Queue<TileId>(building.Concat(beside));
            var seen = next.ToHashSet();
            while (next.TryDequeue(out var t))
            {
                if (local.LeafReady.Contains(t) && !building.Contains(t)) again.Add(t);
                IEnumerable<CubeKey> under = Inside(t) ? LeafCoverage.LeavesOf(t) : FrameDriver.LeavesUnderLv95([t], LeafCoverage.Level, box);
                var rewritten = under.ToHashSet();
                for (int de = -1; de <= 1; de++)
                    for (int dn = -1; dn <= 1; dn++)
                    {
                        var other = new TileId(t.E + de, t.N + dn);
                        if (seen.Contains(other) || !local.LeafReady.Contains(other)) continue;
                        if (LeafCoverage.LeavesOf(other).Any(rewritten.Contains) && seen.Add(other)) next.Enqueue(other);
                    }
            }
        }
        return new CubeWork
        {
            ToBuild = toBuild, Again = again.OrderBy(t => t.E).ThenBy(t => t.N).ToList(),
            Partly = beside.Where(t => !local.LeafReady.Contains(t)).ToList(), Box = box,
        };
    }
}
