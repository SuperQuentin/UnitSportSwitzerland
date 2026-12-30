using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// Street life S42 (#2717): cars where the player sees them, and as many as the roads round them carry.
public partial class Traffic
{
    /// <summary>The road is cut into pieces this long (m) to spawn on and to measure the disc by.</summary>
    private const float PieceLength = 40f;

    /// <summary>The pieces are cut again once a focus has moved this far (m), or the graph changed, at most once a second.</summary>
    private const float PiecesMoved = 40f;

    private readonly record struct CarPiece(LaneEdge Edge, float From, float To, float Near);

    private readonly List<CarPiece> _pieces = new();
    // cumulative weights: every piece past CarNear (a first fill), and only those past CarSpawnMin (out of sight)
    private readonly List<double> _fillSum = new(), _sightSum = new();
    private readonly List<int> _fillAt = new(), _sightAt = new();
    private readonly List<Vector3> _piecesFoci = new();
    private LaneGraph? _piecesGraph;
    private double _piecesAt = double.NegativeInfinity;

    /// <summary>Weighted road within <see cref="CarDespawn"/> of the foci (km), as last cut (#2717).</summary>
    public float RoadKm { get; private set; }

    /// <summary>
    /// The share of <see cref="GameSettings.TrafficCars"/> the roads round the foci carry (#2717): their weighted length against
    /// <see cref="TrafficRings.PlaceRefKm"/> a disc, clamped. 1 before the first cut.
    /// </summary>
    public float PlaceFactor { get; private set; } = 1f;

    /// <summary>Cuts the car pieces again when the graph changed or a focus moved (#2717); measures <see cref="RoadKm"/>.</summary>
    private void RefreshPieces()
    {
        if (_roads is null) return;
        bool newGraph = _piecesGraph != _roads;
        if (newGraph) _townFilled = false;   // #3411: a new town fills at once
        bool moved = newGraph || _piecesFoci.Count != _foci.Count;
        for (int k = 0; !moved && k < _foci.Count; k++)
            moved = MathX.Flat(_foci[k] - _piecesFoci[k]).Length() > PiecesMoved;
        if (!moved || _now - _piecesAt < 1.0 && _piecesGraph == _roads) return;
        _piecesAt = _now;
        _piecesGraph = _roads;
        _piecesFoci.Clear();
        _piecesFoci.AddRange(_foci);
        _pieces.Clear();
        _fillSum.Clear(); _sightSum.Clear(); _fillAt.Clear(); _sightAt.Clear();
        double fill = 0, sight = 0, road = 0;
        float reach = CarSpawnMax + PieceLength;
        bool town = InTown;   // the last cut's factor: a place changes slowly
        foreach (var e in _roads.Edges)
        {
            float w = CarWeight(e);
            if (w <= 0f) continue;
            // the edge's box first: most of a region's graph is far from every focus
            if (!NearAny(e, reach)) continue;
            for (float a = 0f; a < e.Length; a += PieceLength)
            {
                float b = Math.Min(e.Length, a + PieceLength);
                var (p, _) = e.Sample(0.5f * (a + b));
                float near = float.MaxValue;
                foreach (var f in _foci) near = Math.Min(near, MathX.Flat(p - f).Length());
                if (near <= CarDespawn) road += w * (b - a);
                if (near > CarSpawnMax || near < CarNear) continue;
                var piece = new CarPiece(e, a, b, near);
                _pieces.Add(piece);
                double weight = w * (b - a);
                // in a town nothing spawns past TownReach: the cars gather round the players (#2717)
                if (town && near > TownReach) continue;
                fill += weight * TownWeight(town, near); _fillSum.Add(fill); _fillAt.Add(_pieces.Count - 1);
                // out of sight: past CarSpawnMin in a village; in a town anywhere past arm's reach, the nearer the likelier,
                // and each spot is checked hidden when drawn (PieceSpot)
                if (town) { sight += weight * TownWeight(true, near); _sightSum.Add(sight); _sightAt.Add(_pieces.Count - 1); }
                else if (near >= CarSpawnMin) { sight += weight; _sightSum.Add(sight); _sightAt.Add(_pieces.Count - 1); }
            }
        }
        RoadKm = (float)(road / 1000.0);
        float discs = 0f;
        if (Foci is null || _shares.Length != _foci.Count) discs = 1f;
        else foreach (float s in _shares) discs += s;
        PlaceFactor = TrafficRings.PlaceShare(RoadKm, discs);
        RefreshOpen(CarDespawn);
        // once a graph, not per move: the numbers the density was set from (#2717)
        if (newGraph)
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[traffic] road within {CarDespawn:F0} m: {RoadKm:F1} km weighted, cars x{PlaceFactor:F2} ({_pieces.Count} pieces)"));
    }

    private bool NearAny(LaneEdge e, float reach)
    {
        // the edge's points' box against each focus
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var p in e.Points)
        {
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z);
        }
        foreach (var f in _foci)
        {
            float dx = Math.Max(0f, Math.Max(minX - f.X, f.X - maxX)), dz = Math.Max(0f, Math.Max(minZ - f.Z, f.Z - maxZ));
            if (dx * dx + dz * dz <= reach * reach) return true;
        }
        return false;
    }

    /// <summary>Spots a town draws for one car before it gives up till the next try (#2717).</summary>
    private const int SpotTries = 6;

    /// <summary>
    /// A spot on a car piece drawn by its weighted length (#2717): past <see cref="CarSpawnMin"/> of every focus, or past
    /// <see cref="CarNear"/> while <paramref name="filling"/>. Null with no piece.
    /// </summary>
    private (LaneEdge Edge, float Arc)? PieceSpot(bool filling)
    {
        var sums = filling ? _fillSum : _sightSum;
        var at = filling ? _fillAt : _sightAt;
        if (sums.Count == 0) return null;
        // in a town a spot in view is drawn again, a few times, then given up till the next try (#2717: none appears in view)
        bool town = InTown && !filling;
        for (int tries = town ? SpotTries : 1; tries > 0; tries--)
        {
            double pick = _rng.NextDouble() * sums[^1];
            int lo = sums.BinarySearch(pick);
            if (lo < 0) lo = ~lo;
            var piece = _pieces[at[Math.Min(lo, at.Count - 1)]];
            float arc = piece.From + (float)_rng.NextDouble() * (piece.To - piece.From);
            if (!town || Hidden(piece.Edge.Sample(arc).Item1)) return (piece.Edge, arc);
        }
        return null;
    }
}
