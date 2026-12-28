using System.Numerics;

namespace UnitSport.Build;

// Plain C#, no Godot: linked into the unit tests (docs/notes/general/testing.md). How the hammer's ghost holds
// still (#3092): a new structure on a fixed lattice and yaw steps, and which way a piece faces from where the
// player stands. Directions are BuildPick's: 0 -Z, 1 +X, 2 +Z, 3 -X.

public static class BuildAimLogic
{
    /// <summary>A new structure's spot moves in half cells.</summary>
    public const float Lattice = BuildGrid.Cell / 2;
    /// <summary>A new structure's yaw moves in steps of 15 degrees.</summary>
    public const float YawStep = MathF.PI / 12;
    /// <summary>How far past a step's middle border the held yaw is kept (4 degrees), and a held quarter turn (8).</summary>
    public const float YawMargin = MathF.PI / 45, DirMargin = MathF.PI * 8 / 180;
    /// <summary>Closer than this (horizontally) to the spot, the line from the player to it swings too fast: the view counts.</summary>
    public const float Near = 1.5f;
    /// <summary>Aimed within this of a cell's edge, an edge piece takes that edge.</summary>
    public const float ClearEdge = BuildGrid.Cell / 4;

    public static float Snap(float v, float step) => MathF.Round(v / step) * step;

    /// <summary>The compass-like angle of a horizontal line: 0 toward -Z, a quarter turn toward +X.</summary>
    public static float Heading(float x, float z) => MathF.Atan2(x, -z);

    /// <summary><paramref name="angle"/> on steps of <paramref name="step"/>, the held step kept until clearly past its border.</summary>
    public static float SnapAngle(float angle, float step, float? held, float margin) =>
        held is { } h && MathF.Abs(MathF.IEEERemainder(angle - h, MathF.Tau)) <= step / 2 + margin ? h : Snap(angle, step);

    /// <summary>The direction a horizontal line points, the held one kept past the diagonal by <see cref="DirMargin"/>.</summary>
    public static int Dir(float x, float z, int? held) =>
        (int)MathF.Round(SnapAngle(Heading(x, z), MathF.PI / 2, held * (MathF.PI / 2), DirMargin) / (MathF.PI / 2)) & 3;

    /// <summary>
    /// The way stairs climb (and a roof turns): away from the player, along the line from the player to the cell's
    /// middle; in or right by the cell, along the view.
    /// </summary>
    public static int Facing(Vector2 toCell, Vector2 view, int? held) =>
        toCell.Length() < Near ? Dir(view.X, view.Y, held) : Dir(toCell.X, toCell.Y, held);

    /// <summary>
    /// The edge of a cell for an edge piece aimed at (<paramref name="fx"/>, <paramref name="fz"/>) inside it.
    /// Clearly near one edge: that edge (<paramref name="facing"/> is -1). In the middle, the player's place decides,
    /// so the wall faces them: standing in the cell, the edge in front of them; from outside, the edge nearest them.
    /// </summary>
    public static int EdgeSide(float fx, float fz, bool inside, Vector2 toCell, Vector2 view, int? held, out int facing)
    {
        const float S = BuildGrid.Cell;
        int side = 0;
        float best = fz;
        if (S - fx < best) { best = S - fx; side = 1; }
        if (S - fz < best) { best = S - fz; side = 2; }
        if (fx < best) { best = fx; side = 3; }
        facing = -1;
        if (best <= ClearEdge) return side;
        facing = inside ? Dir(view.X, view.Y, held) : Facing(toCell, view, held);
        return inside ? facing : (facing + 2) & 3;
    }
}
