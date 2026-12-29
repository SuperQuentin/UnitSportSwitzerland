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
        foreach (var p in DeckIslands.Props(tile))   // on a lifted deck island too (#3309)
        {
            if (!IsPiece(p)) continue;
            var (foot, front, right) = Frame(p);
            StopFurniture.AppendTo((StopPiece)p.Variant, foot, front, right, Sink, vertices, colors, uvs, uv2s, indices);
        }
        OntarioFurniture.Append(tile, vertices, colors, uvs, uv2s, indices);   // #2242: Ontario's poles, lights, hydrants and lines
    }

    /// <summary>What a <see cref="Spot"/> is: a stop's totem, a platform's clock (#2087) or a rail signal (#2087, <c>RSIG</c>).</summary>
    public enum SpotKind : byte { Stop, Clock, Signal }

    /// <summary>
    /// A node of the tile's furniture, standing at <paramref name="Foot"/> in the tile:
    /// <list type="bullet">
    /// <item>a stop's totem: the way its face looks (horizontal) and <paramref name="Pole"/>, the pole it is without data;</item>
    /// <item>a platform's station clock (<see cref="Rail.RailPlatformBuilder.ClockSpot"/>): its centre, the track's direction
    /// in <paramref name="Front"/> (its faces look along it) and <paramref name="Stem"/>;</item>
    /// <item>a rail signal: its mast's foot, <paramref name="Front"/> the way its lamps look (back at the trains it speaks to),
    /// <paramref name="Head"/> its <see cref="Rail.RailSignalKind"/> and <paramref name="Id"/> the record's <c>SignalId</c>.</item>
    /// </list>
    /// </summary>
    public readonly record struct Spot(Vector3 Foot, Vector3 Front, StopPiece Pole, SpotKind Kind = SpotKind.Stop, float Stem = 0f,
        Rail.RailSignalKind Head = default, ulong Id = 0);

    /// <summary>The tile's totems, its platforms' clocks and its rail signals (nodes of their own: text, turning hands, lamps), null when it has none.</summary>
    public static Spot[]? Spots(RoadTile tile)
    {
        List<Spot>? spots = null;
        foreach (var p in DeckIslands.Props(tile))   // on a lifted deck island too (#3309)
        {
            if (!IsTotem(p)) continue;
            var (foot, front, _) = Frame(p);
            (spots ??= new()).Add(new Spot(foot, front, p.Type == PointPropType.TramStop ? StopPiece.TramPole : StopPiece.BusPole));
        }
        foreach (var c in Rail.RailPlatformBuilder.Clocks(tile))
            (spots ??= new()).Add(new Spot(c.Centre, c.Along, StopPiece.BusPole, SpotKind.Clock, c.Stem));
        foreach (var s in tile.RailSignals)
            if (Rail.RailSignals.SpotOf(s) is { } signal) (spots ??= new()).Add(signal);
        return spots?.ToArray();
    }

    /// <summary>Collision triangles of the tile's stops: the totems' columns and the furniture.</summary>
    public static Vector3[] BuildCollisionFaces(RoadTile tile)
    {
        var faces = new List<Vector3>();
        foreach (var p in DeckIslands.Props(tile))   // on a lifted deck island too (#3309)
        {
            if (!IsStopProp(p) || (p.Flags & PropFlags.Solid) == 0) continue;
            var (foot, front, right) = Frame(p);
            if (IsTotem(p))
                StopFurniture.CollisionBox(new StopFurniture.Part(new Vector3(0, StopPieces.TotemHeight * 0.5f, 0),
                    new Vector3(StopPieces.TotemWidth, StopPieces.TotemHeight, StopPieces.TotemDepth), Colors.White), foot, front, right, Sink, faces);
            else if (IsPiece(p))
                StopFurniture.CollisionFaces((StopPiece)p.Variant, foot, front, right, Sink, faces);
        }
        OntarioFurniture.CollisionFaces(tile, faces);   // #2242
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
