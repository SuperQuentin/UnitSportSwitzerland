using System;

namespace UnitSport.World;

/// <summary>
/// Which road a junction path's end belongs to (#3020). A path end lies on its road's centreline where the road meets the core's
/// mouth (<c>JunctionPathEnd</c>), and the lane graph ties ends by place (a half-metre cell and the eight round it), so every road
/// ending within about a metre is offered there: a ramp beside its motorway at the gore, the arms of a small core, two streets
/// leaving along one line. The path's own road is the one whose lane at the end's offset lies where the path's own end point does
/// (two arms on one line share the end point, never the lane's place), with the offset inside its carriageway (a one-lane street
/// drawn along a dual carriageway shares even its line). Pure, so the unit tests run it on real pieces.
/// </summary>
public static class PathRoadTie
{
    /// <summary>How far a road's end may lie from the path's end (m): as far as the lane graph's cells reach.</summary>
    public const float Reach = 1.25f;

    /// <summary>How far the path's own point may lie from the lane's place on a road (m); its own road's lies within millimetres.</summary>
    public const float LaneReach = 0.25f;

    /// <summary>Roads whose lane places lie this much nearer than the best one's count with it (m): stored points' noise.</summary>
    public const float Tie = 0.02f;

    /// <summary>How far past a carriageway's half width a lane's centre may lie (m).</summary>
    public const float WidthSlack = 0.25f;

    /// <summary>
    /// One road end where a path ends: its point, its direction out of the core along the road (a unit vector, plan x and z, x east
    /// and z south) and its carriageway's half width.
    /// </summary>
    public readonly record struct RoadEnd(float X, float Z, float OutX, float OutZ, float HalfWidth);

    /// <summary>
    /// The indices of the <paramref name="roads"/> the path end belongs to, written into <paramref name="own"/>; returns how many
    /// (0: none resolves, and the caller keeps every road, as before #3020). Give only roads that may be driven the path's way there.
    /// The end (<paramref name="endX"/>, <paramref name="endZ"/>) and its offset (metres right of a driver arriving on the arm) as the
    /// path records them; <paramref name="laneX"/>, <paramref name="laneZ"/> the path's own point at that end;
    /// <paramref name="outX"/>, <paramref name="outZ"/> the path's direction there, pointing out of the core.
    /// </summary>
    public static int Own(float endX, float endZ, float offset, float laneX, float laneZ, float outX, float outZ,
        ReadOnlySpan<RoadEnd> roads, Span<int> own)
    {
        float best = float.MaxValue;
        for (int i = 0; i < roads.Length; i++)
            if (Miss(roads[i], endX, endZ, offset, laneX, laneZ, outX, outZ) is var m && m < best) best = m;
        if (best > LaneReach) return 0;
        int n = 0;
        for (int i = 0; i < roads.Length && n < own.Length; i++)
            if (Miss(roads[i], endX, endZ, offset, laneX, laneZ, outX, outZ) <= best + Tie) own[n++] = i;
        return n;
    }

    /// <summary>How far the path's point lies from the lane's place on the road (m); +inf where the road cannot be its own.</summary>
    private static float Miss(in RoadEnd r, float endX, float endZ, float offset, float laneX, float laneZ, float outX, float outZ)
    {
        float dx = r.X - endX, dz = r.Z - endZ;
        if (dx * dx + dz * dz > Reach * Reach) return float.PositiveInfinity;
        if (r.OutX * outX + r.OutZ * outZ <= 0f) return float.PositiveInfinity;   // back into the core, or across it
        if (MathF.Abs(offset) > r.HalfWidth + WidthSlack) return float.PositiveInfinity;   // no lane of it lies there
        // a driver arriving heads -Out; right of that, seen from above with x east and z south, is (Out.Z, -Out.X)
        float px = r.X + r.OutZ * offset - laneX, pz = r.Z - r.OutX * offset - laneZ;
        return MathF.Sqrt(px * px + pz * pz);
    }
}
