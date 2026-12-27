using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// The streets of the neighbouring tiles at a tile's edge (#2707), for what is planned at its junctions: a junction belongs to
/// one tile, but a street of it may start past the edge, in the neighbour's records. Without them a one-way street that goes
/// on into the next leaf seemed to end there and got a "no entry" (9 of 990 signs round Hermance and Carouge). For an
/// LV95 tile and a leaf's stand-in alike. Pure, any thread.
/// </summary>
public static class RoadsBeyond
{
    /// <summary>The tiles that ground-level junctions reach into: within <paramref name="reach"/> metres past a junction's radius.</summary>
    public static List<TileId> Tiles(TileId id, RoadTile roads, float reach)
    {
        var tiles = new List<TileId>();
        foreach (var j in roads.Junctions)
        {
            if (j.Layer != 0 || j.VertexCount == 0) continue;
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue, y = j.Vertices[1];
            for (int i = 0; i < j.VertexCount; i++)
            {
                x0 = MathF.Min(x0, j.Vertices[i * 3]); x1 = MathF.Max(x1, j.Vertices[i * 3]);
                z0 = MathF.Min(z0, j.Vertices[i * 3 + 2]); z1 = MathF.Max(z1, j.Vertices[i * 3 + 2]);
            }
            foreach (float x in (ReadOnlySpan<float>)[x0 - reach, x1 + reach])
                foreach (float z in (ReadOnlySpan<float>)[z0 - reach, z1 + reach])
                    if (At(id, x, y, z) is var t && t != id && !tiles.Contains(t)) tiles.Add(t);
        }
        return tiles;
    }

    /// <summary>The tile a point of tile <paramref name="id"/>'s frame lies in.</summary>
    private static TileId At(TileId id, float x, float y, float z)
    {
        if (!LeafTileName.TryLeaf(id, out var leaf))
        {
            const double side = ChunkFormat.TileSizeM;
            return id.Neighbour((int)Math.Floor(x / side), (int)Math.Floor(z / side));
        }
        return LeafTileName.Id(CubeKey.FromEcef(leaf.Anchor.ToEcef(x - LeafStandIn.Offset, y, z - LeafStandIn.Offset), LeafTileName.Level));
    }

    /// <summary>
    /// The ground-level town streets of <paramref name="roads"/> that start or end within reach of a junction of
    /// <paramref name="mine"/> (tile <paramref name="id"/>'s roads, in its frame), moved into that frame.
    /// <paramref name="roads"/> are tile <paramref name="from"/>'s: a leaf's in its anchor frame, as the leaves hold them, an LV95
    /// tile's in the tile's.
    /// </summary>
    public static List<StreetSignPlan.BeyondStreet> Into(TileId id, RoadTile mine, TileId from, RoadTile roads)
    {
        bool leaves = LeafTileName.TryLeaf(id, out var to) & LeafTileName.TryLeaf(from, out var source);
        var (target, origin) = leaves ? (to.Anchor, source.Anchor) : default;
        var (cornerE, cornerN) = from.Global(0, 0);
        var shift = id.Local(cornerE, cornerN);
        Vector3 Move(float[] p, int i)
        {
            if (!leaves) return new((float)(p[i] + shift.X), p[i + 1], (float)(p[i + 2] + shift.Z));
            var (x, y, z) = target.ToLocal(origin.ToEcef(p[i], p[i + 1], p[i + 2]));
            return new((float)(x + LeafStandIn.Offset), (float)y, (float)(z + LeafStandIn.Offset));
        }
        var discs = Discs(mine);
        var near = new List<(RoadSegment Segment, bool Start, bool End)>();
        foreach (var s in roads.Segments)
        {
            if (!StreetSignPlan.Street(s.Class) || s.Attributes.Layer != 0 || s.Points.Length < 6) continue;
            bool start = Reached(discs, Move(s.Points, 0)), end = Reached(discs, Move(s.Points, s.Points.Length - 3));
            if (start || end) near.Add((s, start, end));
        }
        var list = new List<StreetSignPlan.BeyondStreet>(near.Count);
        if (near.Count == 0) return list;
        // the mouths the neighbour's own junctions sign: only the junctions that reach these streets are asked
        var theirs = new RoadTile { Segments = roads.Segments, Junctions = [.. roads.Junctions.Where(j =>
        {
            if (j.Layer != 0 || j.VertexCount == 0) return false;
            List<(Vector3, float)> disc = [StreetSignPlan.Disc(j)];
            return near.Any(n => n.Start && Reached(disc, new(n.Segment.Points[0], 0, n.Segment.Points[2]))
                || n.End && Reached(disc, new(n.Segment.Points[^3], 0, n.Segment.Points[^1])));
        })] };
        var signed = new HashSet<(RoadSegment, bool)>(StreetSignPlan.Junctions(theirs, arms => arms.Count >= 2)
            .SelectMany(j => j.Arms).Select(a => (a.Segment, a.StartsHere)));
        foreach (var (s, _, _) in near)
        {
            var p = new float[s.Points.Length];
            for (int i = 0; i + 2 < p.Length; i += 3) { var v = Move(s.Points, i); (p[i], p[i + 1], p[i + 2]) = (v.X, v.Y, v.Z); }
            list.Add(new(new RoadSegment { Class = s.Class, Surface = s.Surface, Flags = s.Flags, Width = s.Width, Attributes = s.Attributes, Points = p },
                signed.Contains((s, true)), signed.Contains((s, false))));
        }
        return list;
    }

    private static List<(Vector3 Centre, float Radius)> Discs(RoadTile roads) =>
        [.. roads.Junctions.Where(j => j.Layer == 0 && j.VertexCount > 0).Select(StreetSignPlan.Disc)];

    private static bool Reached(List<(Vector3 Centre, float Radius)> discs, Vector3 p)
    {
        foreach (var (c, r) in discs)
        {
            float x = p.X - c.X, z = p.Z - c.Z, reach = r + StreetSignPlan.MouthReach;
            if (x * x + z * z <= reach * reach) return true;
        }
        return false;
    }
}
