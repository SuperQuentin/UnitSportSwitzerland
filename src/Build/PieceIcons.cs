using Godot;
using UnitSport.Ui;

namespace UnitSport.Build;

/// <summary>
/// Flat silhouettes of the pieces for the build wheel (#2414), drawn with canvas polygons in a unit box
/// (−1..1 both ways): a slab, a wall, a wall with a window, a wall with a door, a half wall, stairs, a roof, a
/// pillar; corner stairs from above, the way up from the bottom turning left or right. Fixed point lists, nothing built per draw but the colours.
/// </summary>
public static class PieceIcons
{
    private static readonly Vector2[] FloorTop = { new(-0.95f, 0.15f), new(-0.45f, -0.35f), new(0.95f, -0.35f), new(0.45f, 0.15f) };
    private static readonly Vector2[] FloorFront = { new(-0.95f, 0.15f), new(0.45f, 0.15f), new(0.45f, 0.45f), new(-0.95f, 0.45f) };
    private static readonly Vector2[] FloorSide = { new(0.45f, 0.15f), new(0.95f, -0.35f), new(0.95f, -0.05f), new(0.45f, 0.45f) };
    private static readonly Vector2[] Stairs =
    {
        new(-0.95f, 0.9f), new(-0.95f, 0.5f), new(-0.5f, 0.5f), new(-0.5f, 0.1f), new(-0.05f, 0.1f), new(-0.05f, -0.3f),
        new(0.4f, -0.3f), new(0.4f, -0.7f), new(0.95f, -0.7f), new(0.95f, 0.9f),
    };
    private static readonly Vector2[] Roof = { new(-1f, 0.55f), new(0f, -0.85f), new(1f, 0.55f) };
    private static readonly Vector2[] TurnRight =
    {
        new(-0.85f, 0.95f), new(-0.85f, -0.75f), new(0.4f, -0.75f), new(0.4f, -1f), new(1f, -0.42f), new(0.4f, 0.16f),
        new(0.4f, -0.09f), new(-0.19f, -0.09f), new(-0.19f, 0.95f),
    };
    private static readonly Vector2[] TurnLeft = TurnRight.Select(p => new Vector2(-p.X, p.Y)).ToArray();

    /// <summary>Draws <paramref name="kind"/> centred on <paramref name="c"/>, <paramref name="half"/> px from the middle to each edge.</summary>
    public static void Draw(CanvasItem ci, PieceKind kind, Vector2 c, float half, Color color)
    {
        var edge = color.Darkened(0.45f);
        var hole = new Color(UiTheme.Glass.R, UiTheme.Glass.G, UiTheme.Glass.B, 0.95f);
        switch (kind)
        {
            case PieceKind.Floor:
                Poly(ci, FloorFront, c, half, edge);
                Poly(ci, FloorSide, c, half, edge.Darkened(0.25f));
                Poly(ci, FloorTop, c, half, color);
                break;
            case PieceKind.Wall:
                Rect(ci, c, half, -0.5f, -0.95f, 0.5f, 0.95f, color);
                Rect(ci, c, half, -0.5f, -0.05f, 0.5f, -0.01f, edge);   // plank seams
                break;
            case PieceKind.WindowWall:
                Rect(ci, c, half, -0.5f, -0.95f, 0.5f, 0.95f, color);
                Rect(ci, c, half, -0.28f, -0.6f, 0.28f, -0.05f, hole);
                Rect(ci, c, half, -0.28f, -0.35f, 0.28f, -0.3f, color);   // the window's bar
                break;
            case PieceKind.DoorWall:
                Rect(ci, c, half, -0.5f, -0.95f, 0.5f, 0.95f, color);
                Rect(ci, c, half, -0.25f, -0.45f, 0.25f, 0.95f, hole);
                break;
            case PieceKind.HalfWall:
                Rect(ci, c, half, -0.9f, -0.05f, 0.9f, 0.7f, color);
                Rect(ci, c, half, -0.9f, 0.3f, 0.9f, 0.34f, edge);
                break;
            case PieceKind.Stairs:
                Poly(ci, Stairs, c, half, color);
                break;
            case PieceKind.CornerLeft or PieceKind.CornerRight:
            {
                bool left = kind == PieceKind.CornerLeft;
                Poly(ci, left ? TurnLeft : TurnRight, c, half, color);
                // the steps of the two flights; the platform between them stays flat
                float a = left ? 0.19f : -0.85f, b = left ? 0.85f : -0.19f;
                foreach (float y in new[] { 0.22f, 0.57f }) Rect(ci, c, half, a, y, b, y + 0.07f, edge);
                Rect(ci, c, half, a, -0.11f, b, -0.04f, edge);
                Rect(ci, c, half, left ? 0.14f : -0.21f, -0.75f, left ? 0.21f : -0.14f, -0.09f, edge);
                Rect(ci, c, half, left ? -0.2f : 0.13f, -0.75f, left ? -0.13f : 0.2f, -0.09f, edge);
                break;
            }
            case PieceKind.Roof:
                Poly(ci, Roof, c, half, color);
                Rect(ci, c, half, -1f, 0.55f, 1f, 0.75f, edge);
                break;
            case PieceKind.Pillar:
                Rect(ci, c, half, -0.22f, -0.7f, 0.22f, 0.7f, color);
                Rect(ci, c, half, -0.5f, -0.95f, 0.5f, -0.7f, edge);
                Rect(ci, c, half, -0.5f, 0.7f, 0.5f, 0.95f, edge);
                break;
        }
    }

    private static void Rect(CanvasItem ci, Vector2 c, float half, float x0, float y0, float x1, float y1, Color color) =>
        ci.DrawRect(new Rect2(c + new Vector2(x0, y0) * half, new Vector2(x1 - x0, y1 - y0) * half), color);

    private static void Poly(CanvasItem ci, Vector2[] unit, Vector2 c, float half, Color color)
    {
        var pts = new Vector2[unit.Length];
        for (int i = 0; i < unit.Length; i++) pts[i] = c + unit[i] * half;
        ci.DrawColoredPolygon(pts, color);
    }
}
