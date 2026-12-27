namespace UnitSport.Build;

// Plain C#, no Godot: linked into the unit tests (docs/notes/general/testing.md). What the hammer's ghost
// says about itself (#2429): how stable the piece would be, whether turning it matters, what the centre line
// still says. The support itself is BuildGrid's; this only reads it.

/// <summary>How well a piece would stand: <see cref="Last"/> still stands but holds nothing further out.</summary>
public enum Stability : byte { Solid, Weak, Last }

/// <summary>The arrow on a ghost: none, the way stairs climb, the axis a roof's ridge runs along, or corner stairs' bent way up.</summary>
public enum GhostArrow : byte { None, Climb, Ridge, TurnLeft, TurnRight }

public static class BuildGhostLogic
{
    /// <summary>
    /// 1 for a piece on the ground or resting on one that is, down to 0 at the end of its material's span
    /// (<paramref name="distance"/> is <see cref="BuildGrid.Check"/>'s, in span units).
    /// </summary>
    public static float Support(int distance, int span) =>
        span <= 0 ? 0f : Math.Clamp(1f - distance / (float)span, 0f, 1f);

    /// <summary>Solid from half the span's strength up, Weak below, Last at the span's end.</summary>
    public static Stability Level(int distance, int span)
    {
        float v = Support(distance, span);
        return v <= 0f ? Stability.Last : v < 0.5f ? Stability.Weak : Stability.Solid;
    }

    public static string Word(Stability s) => s switch
    {
        Stability.Solid => "Solid",
        Stability.Weak => "Weak",
        _ => "Last one",
    };

    /// <summary>
    /// Whether turning the piece (R) changes anything you can see: only stairs, corner stairs (the way up) and a roof (which way
    /// the ridge runs). An edge piece's turn picks the cell edge, a floor and a pillar ignore it, and a window or
    /// door wall looks the same from both sides.
    /// </summary>
    public static GhostArrow Arrow(PieceKind kind) => kind switch
    {
        PieceKind.Stairs => GhostArrow.Climb,
        PieceKind.Roof => GhostArrow.Ridge,
        PieceKind.CornerLeft => GhostArrow.TurnLeft,
        PieceKind.CornerRight => GhostArrow.TurnRight,
        _ => GhostArrow.None,
    };

    /// <summary>The centre-of-screen line carries the reason only when there is no ghost to carry it (it is shown once).</summary>
    public static string CentreReason(bool ghostShown, string reason) => ghostShown ? "" : reason;
}
