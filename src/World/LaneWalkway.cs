using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Walkers on a village lane with no sidewalk (#2620). A Swiss village's lanes mostly have none, and the walk graph used to skip
/// every such road, so no walker ever walked one. Now each side of a sidewalk-less street in a village, mountain village or
/// hamlet gets a walkway along the tarmac's edge, <see cref="In"/> m in from it. That keeps it clear of the house walls, garden
/// walls, hedges and fences beside the lane. Stretches inside a building's footprint are left out. On a lane too narrow for two
/// such walkways and a car, the walkers use the lane itself.
/// <para>
/// A car meeting such a walker, either way, slows and moves over to pass it with <see cref="PassGap"/> m between them. It
/// crosses the centreline only with nobody coming. Where that room is not there, it waits behind. The walker then steps aside
/// to the lane's outer edge and stands (<see cref="AsideLook"/>), and the car crawls past with <see cref="AsideGap"/>. A walker
/// at the edge always leaves a car that room on a lane down to <see cref="NarrowPass.MinWidth"/> m with its overhang, so no car
/// stays behind a walker.
/// </para>
/// Plain numbers, no Godot: <c>LaneGraph.BuildWalks</c> and <c>Traffic</c> use them, and tier 0 checks them.
/// </summary>
public static class LaneWalkway
{
    /// <summary>The walkway's line lies this far in from the tarmac's edge (m): a person walking along the lane's edge.</summary>
    public const float In = 0.45f;
    /// <summary>Its width (m): one person, or two one behind the other.</summary>
    public const float Width = 0.8f;
    /// <summary>A spawn's weight on it (a sidewalk's is 1, a path's 0.4): people walk a village's lanes, but fewer than its sidewalks.</summary>
    public const float Weight = 0.3f;
    /// <summary>The room a car keeps from a walking walker as it passes (m), side to side.</summary>
    public const float PassGap = 1f;
    /// <summary>The room it keeps from one standing aside at the lane's edge (m).</summary>
    public const float AsideGap = 0.4f;
    /// <summary>A car starts slowing and moving over for a lane walker this far ahead (m).</summary>
    public const float PassLook = 30f;
    /// <summary>It passes a walking walker at this speed (m/s, 20 km/h), and one standing aside at <see cref="AsideSpeed"/> (10 km/h).</summary>
    public const float PassSpeed = 20f / 3.6f, AsideSpeed = 10f / 3.6f;
    /// <summary>A lane walker steps aside and stands for a car coming at it within this distance (m), from ahead or behind.</summary>
    public const float AsideLook = 16f;
    /// <summary>
    /// How far out from its walkway's middle a walker standing aside goes (m): its side at the tarmac's edge, never past it,
    /// because a house or garden wall may stand right there.
    /// </summary>
    public const float AsideShift = In - 0.25f;
    /// <summary>A car waiting behind a lane walker stops this far short of the walker's back (m).</summary>
    public const float WaitBack = 3f;
    /// <summary>A stretch of walkway clear of buildings shorter than this is left out (m).</summary>
    public const float MinRun = 4f;

    /// <summary>The places whose sidewalk-less streets get lane walkways.</summary>
    public static bool Walked(SettlementClass c) => c is SettlementClass.Village or SettlementClass.MountainVillage or SettlementClass.Hamlet;

    /// <summary>The streets a lane walkway follows: the local ones. A main road through a village has no walkers on its tarmac.</summary>
    public static bool Street(RoadClass c) => c is RoadClass.Road or RoadClass.Minor or RoadClass.Lane;

    /// <summary>How far from the centreline the walkway's line lies (m), for a carriageway <paramref name="halfWidth"/> m from middle to edge.</summary>
    public static float Offset(float halfWidth) => MathF.Max(halfWidth - In, 0.3f);

    /// <summary>
    /// The runs of consecutive clear points (index ranges, inclusive) at least <paramref name="minLength"/> m long by
    /// <paramref name="along"/> (each point's distance along the line).
    /// </summary>
    public static List<(int From, int To)> ClearRuns(bool[] clear, float[] along, float minLength = MinRun)
    {
        var runs = new List<(int, int)>();
        int start = -1;
        for (int i = 0; i <= clear.Length; i++)
        {
            bool ok = i < clear.Length && clear[i];
            if (ok && start < 0) start = i;
            if (!ok && start >= 0)
            {
                if (along[i - 1] - along[start] >= minLength) runs.Add((start, i - 1));
                start = -1;
            }
        }
        return runs;
    }

    /// <summary>
    /// Where a car's middle must be (m right of the centreline) to pass a walker whose middle is <paramref name="walkerRight"/> m
    /// right of it, on the car's right (<paramref name="onRight"/>) or left. <paramref name="lo"/> and <paramref name="hi"/>
    /// bound where the car's middle may go. Room: whether that place is within them.
    /// </summary>
    public static (bool Room, float Centre) Pass(float walkerRight, bool onRight, float walkerHalf, bool aside, float lo, float hi)
    {
        float need = NarrowPass.HalfBody + walkerHalf + (aside ? AsideGap : PassGap);
        float centre = onRight ? walkerRight - need : walkerRight + need;
        return (centre >= lo - 1e-4f && centre <= hi + 1e-4f, centre);
    }

    /// <summary>
    /// The most a car drives (m/s) with a lane walker <paramref name="ahead"/> m off that it passes: braking gently (2 m/s²) to
    /// <see cref="PassSpeed"/>, or <see cref="AsideSpeed"/> past one standing aside, by the time it is 6 m from it.
    /// </summary>
    public static float Approach(float ahead, bool aside)
    {
        float v = aside ? AsideSpeed : PassSpeed;
        return MathF.Sqrt(v * v + 2f * 2f * MathF.Max(0f, ahead - 6f));
    }
}
