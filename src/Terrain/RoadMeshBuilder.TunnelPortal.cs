using Godot;

namespace UnitSport.Terrain;

public static partial class RoadMeshBuilder
{
    /// <summary>
    /// One tunnel mouth's placement, shared between the bore extrusion here and
    /// <c>TerrainMeshBuilder</c>'s portal wall so both draw the identical arch at the
    /// identical position instead of two independently-computed shapes.
    /// </summary>
    /// <param name="Ring">A motorway tube's own profile in the portal's frame (x right looking in, y up, metres; #2193), or null: <c>BoreProfile</c>.</param>
    public readonly record struct TunnelPortal(Vector3 Mouth, Vector3 Inward, float HalfWidth, float Height, Vector2[]? Ring = null);

    /// <summary>How far a mouth's face reaches past the bore's half width, the disc the hole is carved to, and how deep its top is, m.</summary>
    internal const float PortalSideMargin = 1.6f, PortalDepth = 3.0f;
}
