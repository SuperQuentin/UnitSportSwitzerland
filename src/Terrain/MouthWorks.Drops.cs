using Godot;
using UnitSport.Terrain.Construction;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// the ground before the walls (#3515): the old bank stood in lumps between a wall and the road at its foot
public sealed partial class MouthWorks
{
    /// <summary>A road's edge this near a wall's face has its level carried to the wall, m; a wider trench keeps its bank.</summary>
    private const float RoadWithin = 4f;

    /// <summary>No drop comes this near the leaf's edge: its last squares stay as the neighbour leaf has them, m.</summary>
    private const float EdgeKept = 2f;

    /// <summary>
    /// The ground to take down before walls, in the roads' frame: cut out of the leaf's drawn mesh and its collision alike. Whoever plans
    /// walls adds theirs.
    /// </summary>
    public List<GroundDrop> Drops { get; } = new();

    /// <summary>The drops in the leaf's anchor frame, and lower by the drawn ground's clearance under its roads.</summary>
    public List<GroundDrop> DropsInAnchor(float offset, float clearance = 0) => [.. Drops.Select(d => d.Moved(new Vector2(-offset, -offset), -clearance))];

    /// <summary>
    /// Plans the drops before the mouths' walls: at every point of a wall with a road under it and near its face, down to that road's
    /// height as far as its edge. A wall over a bore's way through has none there. The walls reach down to the new ground.
    /// </summary>
    /// <param name="corners">The leaf's corners in the roads' frame, in order round it; null: no leaf edge to keep off.</param>
    public void PlanDrops(RoadTile tile, Vector2[]? corners, Dictionary<string, int>? why = null)
    {
        void None(string reason) { if (why != null) why[reason] = why.GetValueOrDefault(reason) + 1; }
        for (int w = 0, walls = Walls.Count; w < walls; w++)
        {
            var wall = Walls[w];
            // the roads' stretches that come near this wall at all
            var box = new Rect2(wall[0].Outer, Vector2.Zero);
            foreach (var p in wall) box = box.Expand(p.Outer);
            box = box.Grow(RoadWithin + 15f);
            var roads = new List<(RoadSegment S, int I)>();
            foreach (var s in tile.Segments)
            {
                if (s.Class > RoadClass.Railway || (s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
                for (int i = 0; i + 1 < s.PointCount; i++)
                    if (new Rect2(s.Points[i * 3], s.Points[i * 3 + 2], 0, 0).Expand(new Vector2(s.Points[i * 3 + 3], s.Points[i * 3 + 5])).Grow(0.01f).Intersects(box)) roads.Add((s, i));
            }
            var under = new (float Level, float Flat)?[wall.Length];
            for (int k = 0; k < wall.Length; k++)
            {
                var o = (wall[k].Outer - wall[k].Inner).Normalized();
                if (Faces.Exists(f => OverWay(f.Portal, wall[k].Inner))) { None("over the way through"); continue; }
                if (RoadBefore(roads, wall[k].Outer, o, wall[k].Top) is not { } road) { None("no road under it"); continue; }
                if (road.Flat > RoadWithin) { None(road.Flat < 6 ? "the road 4 to 6 m off" : road.Flat < 10 ? "the road 6 to 10 m off" : "the road further off"); continue; }
                if (!Kept(wall[k].Outer, o, road.Flat, corners)) { None("by the leaf's edge"); continue; }
                under[k] = road;
            }
            for (int k = 0; k < wall.Length; k++)
            {
                if (under[k] == null) continue;
                int from = k;
                while (k + 1 < wall.Length && under[k + 1] != null) k++;
                if (k == from) continue;
                var part = wall[from..(k + 1)];
                Drops.Add(new GroundDrop([.. part.Select(p => p.Outer - (p.Outer - p.Inner) * 0.4f)], [.. part.Select(p => (p.Outer - p.Inner).Normalized())],
                    [.. under[from..(k + 1)].Select(u => u!.Value.Level)], [.. under[from..(k + 1)].Select(u => u!.Value.Flat)]));
                for (int i = from; i <= k; i++) wall[i] = wall[i] with { Bottom = Math.Min(wall[i].Bottom, under[i]!.Value.Level - Sink) };
            }
        }
    }

    /// <summary>Whether a point lies over a bore's way through, at its mouth.</summary>
    private static bool OverWay(RoadMeshBuilder.TunnelPortal p, Vector2 at)
    {
        var (inward, side) = Axes(p);
        var rel = at - Flat(p.Mouth);
        return Math.Abs(rel.Dot(side)) < p.HalfWidth + 0.5f && rel.Dot(inward) is > -4f and < 6f;
    }

    /// <summary>The road before a wall's face: its height, and how far out its edge is; null without one.</summary>
    private static (float Level, float Flat)? RoadBefore(List<(RoadSegment S, int I)> roads, Vector2 face, Vector2 o, float top)
    {
        (float Level, float Flat)? found = null;
        foreach (var (s, i) in roads)
        {
            Vector2 a = new(s.Points[i * 3], s.Points[i * 3 + 2]), b = new(s.Points[i * 3 + 3], s.Points[i * 3 + 5]);
            var ab = b - a;
            float l2 = ab.LengthSquared();
            if (l2 < 1e-8f) continue;
            float t = Math.Clamp((face - a).Dot(ab) / l2, 0, 1);
            var to = a + ab * t - face;
            float d = to.Length(), y = Mathf.Lerp(s.Points[i * 3 + 1], s.Points[i * 3 + 4], t);
            if (d > RoadWithin + 15f || y > top - Over * 0.5f) continue;
            float edge = (float)RoadEmbankment.EdgeOffset(s, right: ab.X * -to.Y + ab.Y * to.X > 0), along = d < 1e-3f ? 1 : to.Dot(o) / d;
            if (along < 0.35f) continue;   // beside the wall's end or behind it, not before it
            float flat = Math.Max(0.3f, (d - edge) / along);
            if (found == null || flat < found.Value.Flat) found = (y, flat);
        }
        return found;
    }

    /// <summary>Whether a drop at this point stays <see cref="EdgeKept"/> inside the leaf.</summary>
    private static bool Kept(Vector2 face, Vector2 o, float flat, Vector2[]? corners)
    {
        if (corners == null) return true;
        var middle = (corners[0] + corners[1] + corners[2] + corners[3]) / 4;
        for (int k = 0; k < 4; k++)
        {
            Vector2 a = corners[k], e = (corners[(k + 1) % 4] - a).Normalized(), n = new(-e.Y, e.X);
            if ((middle - a).Dot(n) < 0) n = -n;
            if ((face - a).Dot(n) < EdgeKept || (face + o * (flat + GroundDrop.Bank) - a).Dot(n) < EdgeKept) return false;
        }
        return true;
    }
}
