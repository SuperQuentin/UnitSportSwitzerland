using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Phone;

/// <summary>
/// The close bands' terrain tiles (#1827): the lattice's relief shows at once, the tiles are asked a few at a time (the
/// client's tile source has six network slots, the terrain under the player keeps the rest), and once all have come the
/// relief is built again from them off the main thread and replaces the lattice's. Zooming out of the band, or a new
/// build, cancels what is still to come. Over the network the 11 km band is some 245 coarse tiles: about 4 s cold (docs/notes/ui/phone-hologram.md).
/// </summary>
public sealed partial class PhoneHologram
{
    /// <summary>Tile requests in flight at most: two of the source's six slots stay the terrain's.</summary>
    private const int TilesInFlight = 4;

    private readonly Queue<TileId> _tileQueue = new();
    private readonly List<Task<ChunkGrid?>> _tileLoads = new();
    private IChunkSource? _tileSource;
    private CancellationTokenSource? _tileCts;
    private int _refineBand = -1;
    private HologramRelief.Area _refineArea;
    private HologramRelief.LocalHeights? _refineLocal;
    private Task<HologramRelief>? _refineJob;
    private double _refineStarted;

    private void StartTiles(IChunkSource source, List<TileId> ids, int band, HologramRelief.Area area, HologramRelief.LocalHeights? local)
    {
        _tileSource = source;
        _tileCts = new CancellationTokenSource();
        foreach (var id in ids) _tileQueue.Enqueue(id);
        _refineBand = band;
        _refineArea = area;
        _refineLocal = local;
        _refineStarted = RealClock.Now;
    }

    private void CancelTiles()
    {
        _tileCts?.Cancel();
        _tileCts = null;
        _tileQueue.Clear();
        _tileLoads.Clear();
        _refineBand = -1;
        _refineJob = null;
        _tileSource = null;
    }

    /// <summary>Each frame: a refine that finished is committed; more tiles asked while few are in flight; the refine started once all came.</summary>
    private void StepTiles()
    {
        if (_refineJob is { IsCompleted: true } done)
        {
            int band = _refineBand;
            CancelTiles();
            if (!done.IsCompletedSuccessfully) GD.PushWarning($"[hologram] tile refine failed: {done.Exception?.GetBaseException().Message}");
            else if (band == _builtBand && band == BandOf(_z)) Commit(done.Result, band, _refineStarted);
            return;
        }
        if (_refineBand < 0 || _refineJob != null) return;
        if (_refineBand != BandOf(_z) || !_shown) { CancelTiles(); return; }
        int flying = 0;
        foreach (var t in _tileLoads) if (!t.IsCompleted) flying++;
        while (flying < TilesInFlight && _tileQueue.Count > 0 && _tileSource != null && _tileCts != null)
        {
            _tileLoads.Add(_tileSource.LoadCoarseChunkAsync(_tileQueue.Dequeue(), _tileCts.Token));
            TileRequests++;
            flying++;
        }
        // all come, and the lattice's relief of this band committed: build again from the tiles, off the main thread
        if (flying > 0 || _tileQueue.Count > 0 || _job != null || _builtBand != _refineBand) return;
        LastTilesSeconds = RealClock.Now - _refineStarted;
        var loads = new List<Task<ChunkGrid?>>(_tileLoads);
        var area = _refineArea;
        var local = _refineLocal;
        _refineJob = Task.Run(async () => HologramRelief.Build(area, local, await HologramRelief.TileHeights(loads).ConfigureAwait(false)));
    }
}
