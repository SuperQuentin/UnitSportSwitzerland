using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A road tile's stops (#2071), from the <c>.road</c> point props RoadGen placed (<c>TileRewriter.Stops</c>): each stop's
/// shelter, bench and bin (<see cref="PointPropType.StopFurniture"/>, the piece in its variant) drawn into the tile's road mesh
/// with the family's parts (<see cref="StopFurniture.AppendTo"/>), and every stop's totem (<see cref="PointPropType.BusStop"/>)
/// handed to the tile node as a spot (<see cref="Spots"/>): its text is the stop's own, so it is a node of its own
/// (<c>World.Stops.StopTotem</c>). Collision for both: the totem's column, the furniture's walls, posts, roof, bench and bin.
/// </summary>
public static class StopBuilder
{
    /// <summary>Parts standing on the ground run on this far below their stored foot (a sidewalk's lattice under them).</summary>
    private const float Sink = 0.3f;

    public static bool IsStopProp(RoadPointProp p) => p.Type is PointPropType.BusStop or PointPropType.StopFurniture;

    private static bool IsPiece(RoadPointProp p) => p.Type == PointPropType.StopFurniture && p.Variant < (byte)StopPiece.Bin + 1;

    /// <summary>Appends the tile's stop furniture (not the totems) to a road mesh under construction.</summary>
    public static void Append(RoadTile tile, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        foreach (var p in tile.PointProps)
        {
            if (!IsPiece(p)) continue;
            var (foot, front, right) = Frame(p);
            StopFurniture.AppendTo((StopPiece)p.Variant, foot, front, right, Sink, vertices, colors, uvs, uv2s, indices);
        }
    }

    /// <summary>A stop's totem: where it stands in the tile and the way its face looks (horizontal).</summary>
    public readonly record struct Spot(Vector3 Foot, Vector3 Front);

    /// <summary>The tile's totems, null when it has none.</summary>
    public static Spot[]? Spots(RoadTile tile)
    {
        List<Spot>? spots = null;
        foreach (var p in tile.PointProps)
        {
            if (p.Type != PointPropType.BusStop) continue;
            var (foot, front, _) = Frame(p);
            (spots ??= new()).Add(new Spot(foot, front));
        }
        return spots?.ToArray();
    }

    /// <summary>Collision triangles of the tile's stops: the totems' columns and the furniture.</summary>
    public static Vector3[] BuildCollisionFaces(RoadTile tile)
    {
        var faces = new List<Vector3>();
        foreach (var p in tile.PointProps)
        {
            if (!IsStopProp(p) || (p.Flags & PropFlags.Solid) == 0) continue;
            var (foot, front, right) = Frame(p);
            if (p.Type == PointPropType.BusStop)
                StopFurniture.CollisionBox(new StopFurniture.Part(new Vector3(0, StopPieces.TotemHeight * 0.5f, 0),
                    new Vector3(StopPieces.TotemWidth, StopPieces.TotemHeight, StopPieces.TotemDepth), Colors.White), foot, front, right, Sink, faces);
            else if (IsPiece(p))
                StopFurniture.CollisionFaces((StopPiece)p.Variant, foot, front, right, Sink, faces);
        }
        return faces.ToArray();
    }

    /// <summary>Foot, the way the piece faces (horizontal) and its right as a viewer facing it sees it (as <c>RoadSignBuilder</c>'s).</summary>
    private static (Vector3 Foot, Vector3 Front, Vector3 Right) Frame(RoadPointProp p)
    {
        var front = new Vector3(-Mathf.Sin(p.Heading), 0f, -Mathf.Cos(p.Heading));
        var right = new Vector3(front.Z, 0f, -front.X);
        return (new Vector3(p.X, p.Y, p.Z), front, right);
    }
}
