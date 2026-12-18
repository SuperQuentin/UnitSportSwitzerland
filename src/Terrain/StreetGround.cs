using System;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// What a street's ground is made of (#2276, street life S9): setts in an old town's streets, paving stones on squares
/// and pedestrian ways, asphalt elsewhere. Decided per tile when its road mesh is built, from the tile's road records
/// alone (nothing per frame).
///
/// <para>
/// <b>Old town is S1's</b> (#2252, #2296): the tile's <see cref="SettlementMap"/>, its old-town cells with their holes filled
/// (<see cref="OldTownCells"/>). With no map (a fixture, the model viewer, a tile with no buildings) nothing is old town.
/// </para>
/// </summary>
public static class StreetGround
{
    /// <summary>A tile is this many cells a side, each <see cref="CellSize"/> m: S1's map's grid.</summary>
    public const int Cells = SettlementMap.Side;
    public const float CellSize = SettlementMap.CellM;

    /// <summary>A street this wide or narrower gets setts in an old town (a TLM 4 m street, a 3 m lane, a square's way).</summary>
    public const float NarrowWidth = 5.5f;

    /// <summary>
    /// A cell not classed old town is one when at least this many of its 8 neighbours are (one pass): a square or a wide
    /// block inside the old town, classed centre by its own numbers, keeps its setts.
    /// </summary>
    public const int FillLeast = 5;

    public enum Ground : byte { Asphalt, Setts, Paving }

    /// <summary>
    /// The road shader's style ids (uv2.x, <c>shaders/body/road.gdshaderinc</c>): paving stones and setts on world axes,
    /// a manhole cover and a drain grate on their own small quad (uv -1..1 across it), drawn nearer the eye as paint is.
    /// </summary>
    public const float PavingStyle = 10f, SettsStyle = 11f, ManholeStyle = 12f, GrateStyle = 13f;

    /// <summary>The style id a ground is drawn with; asphalt keeps <paramref name="asphalt"/> (its markings).</summary>
    public static float StyleOf(Ground g, float asphalt) => g switch
    {
        Ground.Setts => SettsStyle,
        Ground.Paving => PavingStyle,
        _ => asphalt,
    };

    /// <summary>A junction's cap: as its streets' (a square's paving; setts at a narrow street's junction in an old town).</summary>
    public static Ground Of(RoadJunction j, bool[] oldTown)
    {
        if (j.Layer != 0 || j.VertexCount < 3) return Ground.Asphalt;
        if (j.Class == RoadClass.Square) return Ground.Paving;
        if (j.Class is not (RoadClass.Minor or RoadClass.Lane)) return Ground.Asphalt;
        float x = 0f, z = 0f;
        for (int i = 0; i < j.VertexCount; i++) { x += j.Vertices[i * 3]; z += j.Vertices[i * 3 + 2]; }
        int c = CellOf(x / j.VertexCount, z / j.VertexCount);
        return c >= 0 && oldTown[c] ? Ground.Setts : Ground.Asphalt;
    }

    /// <summary>A sidewalk's top in an old town is paving stones, as the setts beside it; elsewhere asphalt.</summary>
    public static bool PavedSidewalk(RoadSegment s, bool[] oldTown)
    {
        if (s.PointCount < 2) return false;
        int m = s.PointCount / 2;
        int c = CellOf(s.Points[m * 3], s.Points[m * 3 + 2]);
        return c >= 0 && oldTown[c];
    }

    /// <summary>
    /// Whether each 25 m cell of the tile is old town, row by row from the north-west (x east, z south): S1's
    /// <see cref="SettlementClass.OldTown"/> cells, holes filled (<see cref="FillLeast"/>). Null map: none.
    /// </summary>
    public static bool[] OldTownCells(SettlementMap? map)
    {
        var old = new bool[Cells * Cells];
        if (map == null) return old;
        var filled = map.Filled(c => c == SettlementClass.OldTown, FillLeast, 1);
        for (int r = 0; r < Cells; r++)
        for (int c = 0; c < Cells; c++)
            old[r * Cells + c] = filled.Cell(r, c) == SettlementClass.OldTown;
        return old;
    }

    /// <summary>A narrow town street: a kerbed street (or a square, a town lane) no wider than <see cref="NarrowWidth"/>, at grade.</summary>
    public static bool Narrow(RoadSegment s) =>
        s.Class is RoadClass.Minor or RoadClass.Lane or RoadClass.Square
        && s.Width <= NarrowWidth
        && (s.Attributes.Flags & RoadAttrFlags.Urban) != 0
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0;

    /// <summary>
    /// An Engadin village lane (#2533): a narrow town street or lane (<see cref="Narrow"/>, not a square) in an Engadin tile
    /// (<see cref="EngadinHouses.At"/>). Stone paving from house to house and no kerbs: its sidewalks, kerbs and kerbed
    /// corners are left out of the mesh and the collision alike (<c>RoadStreetBuilder</c>), its carriageway gets setts.
    /// </summary>
    public static bool Flush(TileId tile, RoadSegment s) =>
        s.Class is RoadClass.Minor or RoadClass.Lane && Narrow(s) && EngadinHouses.At(tile);

    /// <summary>A junction cap among Engadin lanes (#2533): a minor street's or a lane's junction in an Engadin tile.</summary>
    public static bool Flush(TileId tile, RoadJunction j) =>
        j.Class is RoadClass.Minor or RoadClass.Lane && j.Layer == 0 && EngadinHouses.At(tile);

    /// <summary>The cell of a tile-local point, -1 outside the tile.</summary>
    public static int CellOf(float x, float z)
    {
        int cx = (int)MathF.Floor(x / CellSize), cz = (int)MathF.Floor(z / CellSize);
        return cx < 0 || cz < 0 || cx >= Cells || cz >= Cells ? -1 : cz * Cells + cx;
    }

    /// <summary>
    /// A carriageway's ground: a square's always paving stones; in an old town (<paramref name="oldTown"/>, from
    /// <see cref="OldTownCells"/>) a narrow street's setts; else asphalt.
    /// </summary>
    public static Ground Of(RoadSegment s, bool[] oldTown)
    {
        if (s.Class == RoadClass.Square && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0) return Ground.Paving;
        if (!Narrow(s) || s.PointCount < 2) return Ground.Asphalt;
        // the segment's middle point decides it: one segment, one ground
        int m = s.PointCount / 2;
        int c = CellOf(s.Points[m * 3], s.Points[m * 3 + 2]);
        return c >= 0 && oldTown[c] ? Ground.Setts : Ground.Asphalt;
    }
}
