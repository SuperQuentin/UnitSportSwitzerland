using System;
using System.Linq;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// What a street's ground is made of (#2276, street life S9): setts in an old town's streets, paving stones on squares
/// and pedestrian ways, asphalt elsewhere. Decided per tile when its road mesh is built, from the tile's road records
/// alone (nothing per frame).
///
/// <para>
/// <b>OSM first</b> (#2282): where the road record carries OSM's <c>surface</c> (<see cref="RoadAttributes.Paving"/>) it decides
/// the carriageway, setts, paving or asphalt even in an old town; a pedestrian zone with no surface is paved. The rules
/// below are the stand-in for what OSM leaves unsaid (and for every tile built before #2282).
/// </para>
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

    /// <summary>Draws without OSM's surface (#2282): the stand-in rules alone, as before; `--no-osm-surface` for before/after shots.</summary>
    public static bool OsmOff { get; set; } = Environment.GetCommandLineArgs().Contains("--no-osm-surface");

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

    /// <summary>
    /// A junction's cap: as its streets'. OSM's ground of an arm of the junction's own class (<see cref="ArmGround"/>,
    /// the dominant arm's, as its tint) first; else a square's paving, setts at a narrow street's junction in an old town.
    /// </summary>
    public static Ground Of(RoadJunction j, bool[] oldTown, Ground? arm = null)
    {
        if (j.Layer != 0 || j.VertexCount < 3) return Ground.Asphalt;
        if (arm is { } known) return known;
        if (j.Class == RoadClass.Square) return Ground.Paving;
        if (j.Class is not (RoadClass.Minor or RoadClass.Lane)) return Ground.Asphalt;
        float x = 0f, z = 0f;
        for (int i = 0; i < j.VertexCount; i++) { x += j.Vertices[i * 3]; z += j.Vertices[i * 3 + 2]; }
        int c = CellOf(x / j.VertexCount, z / j.VertexCount);
        return c >= 0 && oldTown[c] ? Ground.Setts : Ground.Asphalt;
    }

    /// <summary>
    /// A sidewalk's top in an old town is paving stones, as the setts beside it, and beside a street OSM paves with setts or
    /// stones (#2282); elsewhere asphalt.
    /// </summary>
    public static bool PavedSidewalk(RoadSegment s, bool[] oldTown)
    {
        if (s.PointCount < 2) return false;
        if (Osm(s) is Ground.Setts or Ground.Paving) return true;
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
    /// A carriageway's ground as OSM gives it (#2282), null where it says nothing: its <c>surface</c>
    /// (<see cref="RoadAttributes.Paving"/>). Only for a street,
    /// lane, way or square at grade: a motorway, a ramp, a bridge's deck or a tunnel keep their own.
    /// </summary>
    public static Ground? Osm(RoadSegment s)
    {
        if (OsmOff) return null;
        if (s.Class is not (RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane or RoadClass.Track
                or RoadClass.Path or RoadClass.Link or RoadClass.Square)
            || (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) return null;
        return s.Attributes.Paving switch
        {
            RoadPaving.Setts => Ground.Setts,
            RoadPaving.Paving => Ground.Paving,
            RoadPaving.Asphalt => Ground.Asphalt,
            _ => null,
        };
    }

    /// <summary>
    /// The OSM ground of a junction's arm (#2282): of the segments at grade with an end within 1 m of the cap's outline box, the
    /// first of the junction's own class OSM paves (<see cref="Osm"/>). Null when none says (an older tile: all of them).
    /// </summary>
    public static Ground? ArmGround(RoadJunction j, System.Collections.Generic.IReadOnlyList<RoadSegment> segments)
    {
        if (j.Layer != 0 || j.VertexCount < 3) return null;
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        for (int i = 0; i < j.VertexCount; i++)
        {
            float x = j.Vertices[i * 3], z = j.Vertices[i * 3 + 2];
            x0 = MathF.Min(x0, x); x1 = MathF.Max(x1, x); z0 = MathF.Min(z0, z); z1 = MathF.Max(z1, z);
        }
        x0 -= 1f; z0 -= 1f; x1 += 1f; z1 += 1f;
        bool Near(RoadSegment s, int p) => s.Points[p * 3] is var x && x >= x0 && x <= x1 && s.Points[p * 3 + 2] is var z && z >= z0 && z <= z1;
        foreach (var s in segments)
        {
            if (s.Class != j.Class || s.PointCount < 2 || Osm(s) is not { } g) continue;
            if (Near(s, 0) || Near(s, s.PointCount - 1)) return g;
        }
        return null;
    }

    /// <summary>
    /// A carriageway's ground: OSM's where it says (<see cref="Osm"/>); a square's always paving stones; in an old town (<paramref name="oldTown"/>, from
    /// <see cref="OldTownCells"/>) a narrow street's setts; a pedestrian zone's paving stones (#2282); else asphalt.
    /// </summary>
    public static Ground Of(RoadSegment s, bool[] oldTown)
    {
        if (Osm(s) is { } osm) return osm;
        if (s.Class == RoadClass.Square && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0) return Ground.Paving;
        if (!Narrow(s) || s.PointCount < 2) return Pedestrian(s) ? Ground.Paving : Ground.Asphalt;
        // the segment's middle point decides it: one segment, one ground
        int m = s.PointCount / 2;
        int c = CellOf(s.Points[m * 3], s.Points[m * 3 + 2]);
        if (c >= 0 && oldTown[c]) return Ground.Setts;
        return Pedestrian(s) ? Ground.Paving : Ground.Asphalt;
    }

    /// <summary>A pedestrian zone's street (#2282, OSM <c>highway=pedestrian</c>, <see cref="RoadZone.Pedestrian"/>) at grade.</summary>
    private static bool Pedestrian(RoadSegment s) =>
        !OsmOff && s.Attributes.Zone == RoadZone.Pedestrian && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0;
}
