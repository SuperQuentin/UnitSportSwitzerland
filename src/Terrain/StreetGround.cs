using System;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// What a street's ground is made of (#2276, street life S9): setts in an old town's streets, paving stones on squares
/// and pedestrian ways, asphalt elsewhere. Decided per tile when its road mesh is built, from the tile's road records
/// alone (nothing per frame).
///
/// <para>
/// <b>Old town is a stand-in for S1's settlement class</b> (#2250): <see cref="OldTownCells"/> scores each 100 m cell by
/// the narrow town streets (<see cref="RoadAttrFlags.Urban"/>, at most <see cref="NarrowWidth"/> m) within 150 m, the
/// tight web of lanes an old core is made of; a suburb's streets are as narrow but far fewer to the hectare. S1 replaces
/// this one function.
/// </para>
/// </summary>
public static class StreetGround
{
    /// <summary>A tile is this many cells a side, each <see cref="CellSize"/> m.</summary>
    public const int Cells = 10;
    public const float CellSize = 100f;

    /// <summary>A street this wide or narrower counts toward an old town (a TLM 4 m street, a 3 m lane, a square's way).</summary>
    public const float NarrowWidth = 5.5f;

    /// <summary>
    /// Narrow town street metres within the 3 x 3 cells (300 m square) from which a cell is old town (measured on the
    /// Geneva, Lausanne and village tiles: see the PR).
    /// </summary>
    public const float OldTownMetres = 1500f;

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

    /// <summary>Whether each 100 m cell of <paramref name="tile"/> is old town, row by row from the north-west (x east, z south).</summary>
    public static bool[] OldTownCells(RoadTile tile)
    {
        var metres = NarrowMetres(tile);
        var old = new bool[Cells * Cells];
        for (int cz = 0; cz < Cells; cz++)
        for (int cx = 0; cx < Cells; cx++)
            old[cz * Cells + cx] = Around(metres, cx, cz) >= OldTownMetres;
        return old;
    }

    /// <summary>The narrow town street metres in each cell of <paramref name="tile"/>.</summary>
    public static float[] NarrowMetres(RoadTile tile)
    {
        var metres = new float[Cells * Cells];
        foreach (var s in tile.Segments)
        {
            if (!Narrow(s)) continue;
            var p = s.Points;
            for (int i = 0; i + 1 < s.PointCount; i++)
            {
                float x0 = p[i * 3], z0 = p[i * 3 + 2], x1 = p[i * 3 + 3], z1 = p[i * 3 + 5];
                float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                int steps = Math.Max(1, (int)MathF.Ceiling(len / 5f));
                for (int k = 0; k < steps; k++)
                {
                    float t = (k + 0.5f) / steps;
                    int c = CellOf(x0 + (x1 - x0) * t, z0 + (z1 - z0) * t);
                    if (c >= 0) metres[c] += len / steps;
                }
            }
        }
        return metres;
    }

    /// <summary>The metres of the 3 x 3 cells round (<paramref name="cx"/>, <paramref name="cz"/>), the tile's edge cells counted from inside.</summary>
    public static float Around(float[] metres, int cx, int cz)
    {
        float sum = 0f;
        int n = 0;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int x = cx + dx, z = cz + dz;
            if (x < 0 || z < 0 || x >= Cells || z >= Cells) continue;
            sum += metres[z * Cells + x];
            n++;
        }
        // a cell at the tile's edge sees fewer neighbours: scaled to nine, as if the street web carried on
        return n == 0 ? 0f : sum * 9f / n;
    }

    /// <summary>A narrow town street: a kerbed street (or a square, a town lane) no wider than <see cref="NarrowWidth"/>, at grade.</summary>
    public static bool Narrow(RoadSegment s) =>
        s.Class is RoadClass.Minor or RoadClass.Lane or RoadClass.Square
        && s.Width <= NarrowWidth
        && (s.Attributes.Flags & RoadAttrFlags.Urban) != 0
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0;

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
