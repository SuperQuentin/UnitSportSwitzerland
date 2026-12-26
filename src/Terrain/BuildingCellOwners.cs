using System;
using System.Collections.Generic;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Which occlusion cell draws each building (#2839): the cell under the centre of the building's
/// plan, never the cell under each of its triangles. Without it, a building across a cell edge was
/// split between two instances, and its full mesh and its stand-in were split differently; the two
/// switched at different distances and for a few metres neither drew part of it.
///
/// <para>
/// The built meshes carry no building index, so a triangle finds its building by where it stands:
/// the building whose plan box holds its centroid, or the nearest within <see cref="Reach"/>
/// (an overhang, a door, a porch, a footing). Where two boxes hold it (a row's shared wall), the one
/// whose roof covers the point wins, then the smaller box. The full mesh and the stand-in ask the
/// same lookup, so a building is in the same cell in both. A triangle no building is near keeps its
/// own centroid's cell.
/// </para>
/// </summary>
public sealed class BuildingCellOwners
{
    /// <summary>How far outside its plan box a part still belongs to a building, m: a porch, an overhang, a door's step.</summary>
    public const float Reach = 6f;

    /// <summary>The lookup grid's step, m.</summary>
    private const float Bucket = 25f;

    private readonly int _cells;
    private readonly float _cellSize;
    private readonly float[] _minX, _maxX, _minZ, _maxZ;
    private readonly int[] _cellOf;
    private readonly Building[] _buildings;
    private readonly Dictionary<long, List<int>> _grid = new();

    /// <param name="cells">Cells per tile side.</param>
    /// <param name="tileSize">The tile's side, m (tile-local X east, Z south from 0).</param>
    public BuildingCellOwners(BuildingTile tile, int cells, float tileSize)
    {
        _cells = cells;
        _cellSize = tileSize / cells;
        int n = tile.Buildings.Count;
        _buildings = tile.Buildings.ToArray();
        _minX = new float[n]; _maxX = new float[n]; _minZ = new float[n]; _maxZ = new float[n];
        _cellOf = new int[n];
        for (int i = 0; i < n; i++)
        {
            var t = _buildings[i].Triangles;
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                x0 = MathF.Min(x0, t[k]); x1 = MathF.Max(x1, t[k]);
                z0 = MathF.Min(z0, t[k + 2]); z1 = MathF.Max(z1, t[k + 2]);
            }
            if (x0 > x1) { _cellOf[i] = -1; continue; }
            _minX[i] = x0; _maxX[i] = x1; _minZ[i] = z0; _maxZ[i] = z1;
            _cellOf[i] = CellAt((x0 + x1) / 2f, (z0 + z1) / 2f);
            int gx0 = G(x0 - Reach), gx1 = G(x1 + Reach), gz0 = G(z0 - Reach), gz1 = G(z1 + Reach);
            for (int gz = gz0; gz <= gz1; gz++)
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    long key = Key(gx, gz);
                    if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<int>(4);
                    list.Add(i);
                }
        }
    }

    /// <summary>The cell (row-major, <c>z * cells + x</c>) under a tile-local plan point, clamped to the tile.</summary>
    public int CellAt(float x, float z) =>
        Math.Clamp((int)MathF.Floor(z / _cellSize), 0, _cells - 1) * _cells + Math.Clamp((int)MathF.Floor(x / _cellSize), 0, _cells - 1);

    /// <summary>Building <paramref name="i"/>'s cell: the one under its plan box's centre (-1 for a building with no triangles).</summary>
    public int CellOfBuilding(int i) => _cellOf[i];

    /// <summary>The building a point of a built mesh belongs to, or -1 when none is within <see cref="Reach"/>.
    /// The roof test runs only where two or more boxes hold the point: with one, that box is the nearest
    /// whatever its roof says, so the answer is <see cref="OwnerAtRoofAlways"/>'s, at a fraction of the cost
    /// (the test walks the building's every triangle; on Lausanne's tiles it doubled the tile's build).</summary>
    public int OwnerAt(float x, float z) => Owner(x, z, roofOnTiesOnly: true);

    /// <summary>The same answer with the roof test on every box holding the point, as first written: the bench's
    /// and the tests' reference for <see cref="OwnerAt"/>.</summary>
    public int OwnerAtRoofAlways(float x, float z) => Owner(x, z, roofOnTiesOnly: false);

    /// <summary>How many plan boxes hold the point.</summary>
    public int HoldersAt(float x, float z)
    {
        if (!_grid.TryGetValue(Key(G(x), G(z)), out var list)) return 0;
        int n = 0;
        foreach (int i in list)
            if (x >= _minX[i] && x <= _maxX[i] && z >= _minZ[i] && z <= _maxZ[i]) n++;
        return n;
    }

    /// <summary>Whether building <paramref name="i"/>'s roof covers the plan point.</summary>
    public bool RoofCovers(int i, float x, float z) => _buildings[i].Covers(x, z);

    private int Owner(float x, float z, bool roofOnTiesOnly)
    {
        if (!_grid.TryGetValue(Key(G(x), G(z)), out var list)) return -1;
        bool roof = !roofOnTiesOnly || HoldersAt(x, z) > 1;
        // the nearest box; among boxes holding the point, the one whose roof covers it, then the smallest
        int best = -1;
        float bestD = float.MaxValue, bestArea = float.MaxValue;
        int bestRank = 1;
        foreach (int i in list)
        {
            float dx = MathF.Max(0f, MathF.Max(_minX[i] - x, x - _maxX[i]));
            float dz = MathF.Max(0f, MathF.Max(_minZ[i] - z, z - _maxZ[i]));
            float d = MathF.Sqrt(dx * dx + dz * dz);
            if (d > Reach || d > bestD) continue;
            int rank = d == 0f && roof && _buildings[i].Covers(x, z) ? 0 : 1;
            float area = (_maxX[i] - _minX[i]) * (_maxZ[i] - _minZ[i]);
            if (d == bestD && (rank > bestRank || (rank == bestRank && area >= bestArea))) continue;
            best = i;
            bestD = d;
            bestRank = rank;
            bestArea = area;
        }
        return best;
    }

    /// <summary>The cell that draws a triangle with this centroid: its building's, else its own.</summary>
    public int CellFor(float x, float z) => OwnerAt(x, z) is int b and >= 0 && _cellOf[b] >= 0 ? _cellOf[b] : CellAt(x, z);

    /// <summary><see cref="CellFor"/> by <see cref="OwnerAtRoofAlways"/>: the bench's reference.</summary>
    public int CellForRoofAlways(float x, float z) => OwnerAtRoofAlways(x, z) is int b and >= 0 && _cellOf[b] >= 0 ? _cellOf[b] : CellAt(x, z);

    /// <summary>Building <paramref name="i"/>'s plan box, tile-local.</summary>
    public (float MinX, float MaxX, float MinZ, float MaxZ) BoxOf(int i) => (_minX[i], _maxX[i], _minZ[i], _maxZ[i]);

    private static int G(float m) => (int)MathF.Floor(m / Bucket);

    private static long Key(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;
}
