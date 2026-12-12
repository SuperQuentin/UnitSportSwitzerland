using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A road tile's stops (#2071), from the <c>.road</c> point props RoadGen placed (<c>TileRewriter.Stops</c>): each stop's
/// shelter, bench and bin (<see cref="PointPropType.StopFurniture"/>, the piece in its variant) drawn into the tile's road mesh
/// with the family's parts (<see cref="StopFurniture.AppendTo"/>), and every stop's totem (<see cref="PointPropType.BusStop"/>)
/// handed to the tile node as a spot (<see cref="Spots"/>): its text is the stop's own, so it is a node of its own
/// (<c>World.Stops.StopTotem</c>). A tram stop's sign (<see cref="PointPropType.TramStop"/>, #1057) is a spot too: a totem where
/// the timetable data names the stop, else the family's tram pole, as a bus stop with no data gets the bus pole. Collision for
/// all: the totem's column, the furniture's walls, posts, roof, bench and bin.
/// </summary>
public static class StopBuilder
{
    /// <summary>Parts standing on the ground run on this far below their stored foot (a sidewalk's lattice under them).</summary>
    private const float Sink = 0.3f;

    public static bool IsStopProp(RoadPointProp p) => p.Type is PointPropType.BusStop or PointPropType.TramStop or PointPropType.StopFurniture;

    private static bool IsTotem(RoadPointProp p) => p.Type is PointPropType.BusStop or PointPropType.TramStop;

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

    /// <summary>
    /// A stop's totem: where it stands in the tile, the way its face looks (horizontal), and the pole it is without data. Or a
    /// platform's station clock (<paramref name="Clock"/>, #2087): its centre, the track's direction (its faces look along it)
    /// and its stem (<see cref="Rail.RailPlatformBuilder.ClockSpot"/>).
    /// </summary>
    public readonly record struct Spot(Vector3 Foot, Vector3 Front, StopPiece Pole, bool Clock = false, float Stem = 0f);

    /// <summary>The tile's totems and its platforms' clocks (nodes of their own, their hands turn), null when it has none.</summary>
    public static Spot[]? Spots(RoadTile tile)
    {
        List<Spot>? spots = null;
        foreach (var p in tile.PointProps)
        {
            if (!IsTotem(p)) continue;
            var (foot, front, _) = Frame(p);
            (spots ??= new()).Add(new Spot(foot, front, p.Type == PointPropType.TramStop ? StopPiece.TramPole : StopPiece.BusPole));
        }
        foreach (var c in Rail.RailPlatformBuilder.Clocks(tile))
            (spots ??= new()).Add(new Spot(c.Centre, c.Along, StopPiece.BusPole, Clock: true, Stem: c.Stem));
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
            if (IsTotem(p))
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
