using Godot;
using UnitSport.Interiors;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A building's facades as whole runs, where its shop units look for their street wall (#2715).</summary>
public class FacadeRunsTests
{
    // a facade far from the tile's corner, turned 27 degrees: where an offset from the corner loses its centimetres
    private static readonly Vector2 Out = Vector2.FromAngle(Mathf.DegToRad(27f)), Along = new(-Out.Y, Out.X), Foot = new(870f, 640f);

    private static (Vector2, Vector2, Vector2) Cut(float s0, float s1, float off0 = 0f, float off1 = 0f, float turn = 0f) =>
        (Foot + Along * s0 + Out * off0, Foot + Along * s1 + Out * off1, Out.Rotated(Mathf.DegToRad(turn)));

    private static float Length(FacadeRuns.Run r) => r.S1 - r.S0;

    [Fact]
    public void AFacadeWhosePiecesDifferByCentimetresIsOneRun()
    {
        var runs = FacadeRuns.Of([Cut(0, 3), Cut(3, 5, 0.04f, 0.06f, 3.2f), Cut(5, 6.5f, 0.05f, 0.02f, -3.4f), Cut(6.5f, 12, -0.03f, 0.01f)]);
        var run = Assert.Single(runs);
        Assert.InRange(Length(run), 11.95f, 12.05f);
        Assert.True(run.Normal.Dot(Out) > 0.999f);
        Assert.InRange((run.Middle - (Foot + Along * 6)).Length(), 0f, 0.1f);
    }

    [Fact]
    public void ARecessIsAnotherWall()
    {
        var runs = FacadeRuns.Of([Cut(0, 6), Cut(6, 9, -0.3f, -0.3f), Cut(9, 14)]);
        Assert.Equal([3f, 5f, 6f], runs.Select(Length).Select(l => MathF.Round(l, 1)).Order());
    }

    [Fact]
    public void BothStretchesOfABrokenLineAreKept()
    {
        var runs = FacadeRuns.Of([Cut(0, 8), Cut(12, 17)]);
        Assert.Equal([5f, 8f], runs.Select(Length).Select(l => MathF.Round(l, 1)).Order());
    }

    [Fact]
    public void ABackWallOnTheSameLineIsNotTheFacade()
    {
        var runs = FacadeRuns.Of([Cut(0, 6), Cut(6, 10, turn: 180f)]);
        Assert.Equal(2, runs.Count);
        Assert.Contains(runs, r => r.Normal.Dot(Out) < -0.99f && Math.Abs(Length(r) - 4f) < 0.05f);
    }

    [Fact]
    public void TheOrderOfTheTrianglesChangesNothing()
    {
        var cuts = new[] { Cut(0, 3), Cut(3, 5.5f, 0.02f, 0.03f), Cut(5.5f, 7), Cut(9, 14), Cut(14, 15.2f, -0.02f) };
        var a = FacadeRuns.Of(cuts).Select(r => (MathF.Round(r.Middle.X, 1), MathF.Round(r.Middle.Y, 1), MathF.Round(Length(r), 1))).Order();
        var b = FacadeRuns.Of(cuts.Reverse().ToArray()).Select(r => (MathF.Round(r.Middle.X, 1), MathF.Round(r.Middle.Y, 1), MathF.Round(Length(r), 1))).Order();
        Assert.Equal(a, b);
    }

    [Fact]
    public void SliversAndNothingGiveNoRun()
    {
        Assert.Empty(FacadeRuns.Of([]));
        Assert.Empty(FacadeRuns.Of([Cut(0, 0.6f), Cut(3, 3.1f)]));
    }

    [Fact]
    public void An_entrance_takes_the_nearest_wall_its_door_fits_in()
    {
        // a wall along x at y = 0 and one 3 m behind it; a run's place along it is (-Normal.Y, Normal.X)
        FacadeRuns.Run front = new(new Vector2(0, -1), 0f, 0f, 10f), back = new(new Vector2(0, 1), 3f, -10f, 0f), stub = new(new Vector2(0, -1), -0.5f, 0f, 1.5f);
        Assert.Equal((0, 4f), FacadeRuns.WallOf([front, back], new Vector2(4f, 1f), 1f));
        Assert.Equal((1, -4f), FacadeRuns.WallOf([front, back], new Vector2(4f, 2f), 1f));
        // past the corner: moved in until the door fits, and no wall more than a metre past its end or 4 m away
        Assert.Equal((0, 0.85f), FacadeRuns.WallOf([front], new Vector2(-0.9f, 0f), 1f));
        Assert.Null(FacadeRuns.WallOf([front], new Vector2(-1.1f, 0f), 1f));
        Assert.Null(FacadeRuns.WallOf([front], new Vector2(4f, -4f), 1f));
        // a wall too short for the door is passed over, though it is nearer
        Assert.Equal((0, 0.85f), FacadeRuns.WallOf([front, stub], new Vector2(0.5f, 0.5f), 1f));
    }
}
