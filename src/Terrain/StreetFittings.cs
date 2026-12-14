using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Manhole covers and drain grates in a town's streets (#2276, street life S9): small flat quads in the tile's road mesh,
/// the cover or grate drawn on each by the road shader (<see cref="StreetGround.ManholeStyle"/>,
/// <see cref="StreetGround.GrateStyle"/>: uv -1..1 across the quad, pulled toward the eye as paint is, gone once
/// smaller than a few pixels). Built with the tile, never per frame.
///
/// <para>
/// Where: kerbed town streets (<see cref="RoadAttrFlags.Urban"/>) at grade. A cover every 35-55 m in a lane, the
/// sides taking turns; a grate in the gutter at each kerb every 18-28 m, the two sides out of step. Spacings and
/// first places come from a hash of the tile and the segment, so a tile looks the same on every build and every peer.
/// Nothing within <see cref="EndClear"/> of a segment's ends, where a junction cap or a crossing lies.
/// </para>
/// </summary>
public static class StreetFittings
{
    /// <summary>A cover's quad, square (m); a grate's along and across the street.</summary>
    public const float CoverSize = 0.7f, GrateAlong = 0.55f, GrateAcross = 0.35f;

    /// <summary>A grate's middle this far in from the carriageway's edge (the gutter); a fitting stands this far above the road.</summary>
    private const float GutterIn = 0.3f, Lift = 0.012f;

    /// <summary>No fitting this close to a segment's end.</summary>
    public const float EndClear = 4f;

    private static readonly Color CoverColor = new(0.24f, 0.24f, 0.25f);   // cast iron, worn
    private static readonly Color GrateColor = new(0.17f, 0.17f, 0.18f);

    /// <summary>Whether a segment gets covers and grates: a kerbed street at grade, wide enough for a lane.</summary>
    public static bool Fitted(RoadSegment s) =>
        s.PointCount >= 2 && s.Width >= 3f
        && (s.Attributes.Flags & RoadAttrFlags.Urban) != 0
        && s.Class is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane or RoadClass.Square
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0;

    /// <summary>Appends the tile's covers and grates to its road mesh under construction.</summary>
    public static void Append(RoadTile tile, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs,
        List<Vector2> uv2s, List<int> indices)
    {
        var cover = CoverColor.SrgbToLinear();
        var grate = GrateColor.SrgbToLinear();
        for (int si = 0; si < tile.Segments.Count; si++)
        {
            var s = tile.Segments[si];
            if (!Fitted(s)) continue;
            uint h = Hash((uint)tile.Id.GetHashCode() * 73856093u ^ (uint)si * 83492791u); // a record struct of two ints: the same hash every run
            float half = s.Width * 0.5f;
            float total = Length(s);
            if (total < 2f * EndClear + 1f) continue;

            // covers: in a lane, the sides by turns (a lane of its own on a two-lane street, the middle on a narrow one)
            float lane = s.Width >= 5f ? half * 0.45f : 0f;
            int k = 0;
            for (float at = EndClear + Next(ref h) * 30f; at < total - EndClear; at += 35f + Next(ref h) * 20f, k++)
                Put(s, at, k % 2 == 0 ? lane : -lane, CoverSize, CoverSize, cover, StreetGround.ManholeStyle, vertices, colors, uvs, uv2s, indices);

            // grates: in the gutter at each kerbed side
            float gutter = half - GutterIn;
            if (gutter <= GrateAcross) continue;
            if (s.Attributes.Left.SidewalkDm > 0)
                for (float at = EndClear + Next(ref h) * 20f; at < total - EndClear; at += 18f + Next(ref h) * 10f)
                    Put(s, at, -gutter, GrateAlong, GrateAcross, grate, StreetGround.GrateStyle, vertices, colors, uvs, uv2s, indices);
            if (s.Attributes.Right.SidewalkDm > 0)
                for (float at = EndClear + Next(ref h) * 20f; at < total - EndClear; at += 18f + Next(ref h) * 10f)
                    Put(s, at, gutter, GrateAlong, GrateAcross, grate, StreetGround.GrateStyle, vertices, colors, uvs, uv2s, indices);
        }
    }

    /// <summary>
    /// One fitting's quad <paramref name="at"/> m along <paramref name="s"/>, <paramref name="lateral"/> m to its right,
    /// lying on the road (wound as the carriageway is: its face up).
    /// </summary>
    private static void Put(RoadSegment s, float at, float lateral, float along, float across, Color color, float style,
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        var (p, f) = Sample(s, at);
        var side = new Vector3(-f.Z, 0f, f.X);
        var c = p + side * lateral + new Vector3(0f, Lift, 0f);
        var fa = f * (along * 0.5f);
        var sa = side * (across * 0.5f);
        int i0 = vertices.Count;
        vertices.Add(c - fa - sa); uvs.Add(new Vector2(-1f, -1f));
        vertices.Add(c - fa + sa); uvs.Add(new Vector2(-1f, 1f));
        vertices.Add(c + fa - sa); uvs.Add(new Vector2(1f, -1f));
        vertices.Add(c + fa + sa); uvs.Add(new Vector2(1f, 1f));
        for (int k = 0; k < 4; k++) { colors.Add(color); uv2s.Add(new Vector2(style, 0f)); }
        indices.Add(i0); indices.Add(i0 + 1); indices.Add(i0 + 2);
        indices.Add(i0 + 1); indices.Add(i0 + 3); indices.Add(i0 + 2);
    }

    private static float Length(RoadSegment s)
    {
        float total = 0f;
        for (int i = 0; i + 1 < s.PointCount; i++) total += Point(s, i).DistanceTo(Point(s, i + 1));
        return total;
    }

    /// <summary>The centreline point <paramref name="at"/> m along, and the flat direction there.</summary>
    private static (Vector3 P, Vector3 F) Sample(RoadSegment s, float at)
    {
        for (int i = 0; i + 1 < s.PointCount; i++)
        {
            var a = Point(s, i);
            var b = Point(s, i + 1);
            float len = a.DistanceTo(b);
            if (at > len && i + 2 < s.PointCount) { at -= len; continue; }
            var f = new Vector3(b.X - a.X, 0f, b.Z - a.Z);
            f = f.LengthSquared() > 1e-8f ? f.Normalized() : Vector3.Forward;
            return (a.Lerp(b, len > 1e-4f ? Math.Clamp(at / len, 0f, 1f) : 0f), f);
        }
        return (Point(s, 0), Vector3.Forward);
    }

    private static Vector3 Point(RoadSegment s, int i) => new(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);

    private static uint Hash(uint x)
    {
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
        return x;
    }

    /// <summary>The next of <paramref name="h"/>'s draws, 0..1.</summary>
    private static float Next(ref uint h)
    {
        h = Hash(h + 0x9e3779b9u);
        return (h >> 8) * (1f / 16777216f);
    }
}
