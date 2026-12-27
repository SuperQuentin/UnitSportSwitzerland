namespace UnitSport.Core;

// Plain C# (linked into the unit tests).

/// <summary>The sums behind <see cref="FrameCap"/> (#3115); 0 is no limit throughout.</summary>
public static class FrameCapPlan
{
    /// <summary>The background limit now: <paramref name="fps"/> without the focus, unless something needs every frame.</summary>
    public static int Background(int fps, bool focused, bool busy) => focused || busy || fps <= 0 ? 0 : fps;

    /// <summary>The frame rate to run at: the lowest of the game's own limit and the caps over it.</summary>
    public static int Limit(int own, int loading, int background) => Lower(Lower(own, loading), background);

    private static int Lower(int a, int b) => a <= 0 ? b : b <= 0 ? a : Math.Min(a, b);
}
