using Microsoft.Data.Sqlite;
using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;

namespace UnitSport.Tools.RangeSight;

/// <summary>A range's frame against LV95 over its few hundred metres: X and Z along the frame's axes, heights as the tiles give them.</summary>
public sealed class PlanFrame
{
    private readonly double _e, _n, _xe, _xn, _ze, _zn;

    public PlanFrame(RangeLayout l)
    {
        (double E, double N) At(double x, double z)
        {
            var (e, n, _) = SwissGeodesy.FromWgs84(Ellipsoid.Wgs84.ToGeodetic(l.ToEcef(new RangePoint(x, 0, z))));
            return (e, n);
        }
        (_e, _n) = At(0, 0);
        var x = At(100, 0); var z = At(0, 300);
        (_xe, _xn, _ze, _zn) = ((x.E - _e) / 100, (x.N - _n) / 100, (z.E - _e) / 300, (z.N - _n) / 300);
    }

    public (double E, double N) At(double x, double z) => (_e + x * _xe + z * _ze, _n + x * _xn + z * _zn);

    public (double X, double Z) From(double e, double n)
    {
        double de = e - _e, dn = n - _n, det = _xe * _zn - _ze * _xn;
        return ((de * _zn - dn * _ze) / det, (_xe * dn - _xn * de) / det);
    }
}

/// <summary>What stands on the real ground, read from the built tiles (heights, buildings, roads) and the swissTLM3D footprints; one per worker, with a small cache.</summary>
public sealed class RealGround(string chunks, string tlm) : IDisposable
{
    private readonly SqliteConnection _conn = GeoPackageReader.Open(tlm);
    private readonly Dictionary<TileId, (ChunkGrid? Grid, BuildingTile? Houses, RoadTile? Roads)> _tiles = new();
    private readonly Queue<TileId> _order = new();

    private (ChunkGrid? Grid, BuildingTile? Houses, RoadTile? Roads) Tile(TileId id)
    {
        if (_tiles.TryGetValue(id, out var t)) return t;
        T? Read<T>(string name, Func<Stream, T> decode) where T : class
        {
            string path = Path.Combine(chunks, name);
            if (!File.Exists(path)) return null;
            using var fs = new MemoryStream(File.ReadAllBytes(path));
            return decode(fs);
        }
        t = (Read(ChunkFormat.ChunkFileName(id), s => ChunkCodec.Decode(s)), Read(BuildingFormat.FileName(id), BuildingCodec.Decode), Read(RoadFormat.FileName(id), s => RoadCodec.Decode(s)));
        _tiles[id] = t;
        _order.Enqueue(id);
        while (_order.Count > 24) _tiles.Remove(_order.Dequeue());
        return t;
    }

    public double? Height(double e, double n) => Tile(TileId.FromLv95(e, n)).Grid?.SampleMeshHeight(e, n);

    private static IEnumerable<TileId> Over(double e0, double n0, double e1, double n1)
    {
        var a = TileId.FromLv95(e0, n0); var b = TileId.FromLv95(e1, n1);
        for (int e = a.E; e <= b.E; e++) for (int n = a.N; n <= b.N; n++) yield return new TileId(e, n);
    }

    /// <summary>The built buildings' triangles reaching the box: nine numbers each, E, N, height; one array a building.</summary>
    public List<double[]> Houses(double e0, double n0, double e1, double n1)
    {
        var found = new List<double[]>();
        foreach (var id in Over(e0 - 100, n0 - 100, e1 + 100, n1 + 100))   // a building is filed under the tile of its centre
            foreach (var b in Tile(id).Houses?.Buildings ?? [])
            {
                var t = new double[b.Triangles.Length];
                double le = double.MaxValue, ln = double.MaxValue, he = double.MinValue, hn = double.MinValue;
                for (int i = 0; i < t.Length; i += 3)
                {
                    var (e, n) = id.Global(b.Triangles[i], b.Triangles[i + 2]);
                    (t[i], t[i + 1], t[i + 2]) = (e, n, b.Triangles[i + 1]);
                    le = Math.Min(le, e); he = Math.Max(he, e); ln = Math.Min(ln, n); hn = Math.Max(hn, n);
                }
                if (t.Length > 0 && he >= e0 && le <= e1 && hn >= n0 && ln <= n1) found.Add(t);
            }
        return found;
    }

    /// <summary>The mapped footprints reaching the box, every kind that stands over the ground.</summary>
    public List<(double E, double N, double H)[]> Footprints(double e0, double n0, double e1, double n1)
    {
        var found = new List<(string, (double, double, double)[])>();
        using var cmd = GeoPackageReader.BboxQuery(_conn, "tlm_bauten_gebaeude_footprint", "geom", ["uuid", "objektart"], e0, n0, e1, n1);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (!r.IsDBNull(1) && r.GetString(1) == "Unterirdisches Gebaeude") continue;
            foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r.GetValue(2)).Take(1))
            {
                var p = ring.Xyz;
                found.Add((r.GetString(0), Enumerable.Range(0, ring.Count - 1).Select(i => ((double)p[i * 3], (double)p[i * 3 + 1], (double)p[i * 3 + 2])).ToArray()));
            }
        }
        return found.OrderBy(f => f.Item1, StringComparer.Ordinal).Select(f => f.Item2).ToList();
    }

    /// <summary>What stands upright along a line of the road data near the box: the two ends, the ground or foot and the top at each, and what it is.</summary>
    public List<(string What, double E0, double N0, double Low0, double Top0, double E1, double N1, double Low1, double Top1)> Upright(double e0, double n0, double e1, double n1)
    {
        var found = new List<(string, double, double, double, double, double, double, double, double)>();
        foreach (var id in Over(e0, n0, e1, n1))
        {
            if (Tile(id).Roads is not { } roads) continue;
            void Add(string what, float[] p, int stride, Func<int, (double Low, double Top)> at)
            {
                for (int i = 0; i + 2 * stride <= p.Length; i += stride)
                {
                    var a = id.Global(p[i], p[i + 2]); var b = id.Global(p[i + stride], p[i + stride + 2]);
                    if (Math.Max(a.E, b.E) < e0 || Math.Min(a.E, b.E) > e1 || Math.Max(a.N, b.N) < n0 || Math.Min(a.N, b.N) > n1) continue;
                    var (la, ta) = at(i); var (lb, tb) = at(i + stride);
                    found.Add((what, a.E, a.N, la, ta, b.E, b.N, lb, tb));
                }
            }
            foreach (var s in roads.Segments)
            {
                var p = s.Points;
                if (RoadFormat.IsWall(s.Class))
                    Add("a wall", p, 3, i =>
                    {
                        // as RoadMeshBuilder draws it: from the ground to its surveyed top, at least and at most its class's height
                        var (e, n) = id.Global(p[i], p[i + 2]);
                        double g = Height(e, n) ?? p[i + 1];
                        var (min, max) = RoadFormat.WallHeight(s.Class);
                        return (g - 0.2, g + Math.Clamp(p[i + 1] - g, min, max));
                    });
                else if ((s.Flags & RoadFlags.Bridge) != 0) Add("a bridge", p, 3, i => (p[i + 1] - 1.0, p[i + 1] + 1.1));
            }
            foreach (var l in roads.LinearProps)
                if (l.Variant != RoadEmbankment.VariantTlmWall || l.Type is not (LinearPropType.RetainingWallFill or LinearPropType.RetainingWallCut))
                    Add(l.Type is LinearPropType.RetainingWallFill or LinearPropType.RetainingWallCut ? "a retaining wall" : "a railing or fence", l.Points, 4, i => (l.Points[i + 1] - 0.5, l.Points[i + 1] + l.Points[i + 3]));
        }
        return found;
    }

    public void Dispose() => _conn.Dispose();
}
