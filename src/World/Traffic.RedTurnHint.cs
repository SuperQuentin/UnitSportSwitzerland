using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

public partial class Traffic
{
    /// <summary>m: how near a stop line a driver must be for <see cref="RightOnRedAhead"/>.</summary>
    private const float HintReach = 25f;
    /// <summary>The least cosine between a driver's heading and an approach's way in.</summary>
    private const float HintFacing = 0.8f;

    /// <summary>
    /// Whether a driver at <paramref name="pos"/> heading along <paramref name="forward"/> (world, flat) is before a stop line where it
    /// may turn right on its red now (#2228, HTA s. 144(19)): a lit approach within <see cref="HintReach"/> ahead, facing in, under
    /// rules that allow it (the tile's profile or <c>--rules</c>), with no NO RIGHT TURN ON RED sign, its right turn's light red. For
    /// the HUD hint (<see cref="RedTurnHint"/>); the drivers' own rule is <see cref="TurnOnRed"/>.
    /// </summary>
    public bool RightOnRedAhead(Vector3 pos, Vector3 forward)
    {
        if (_roads is not { } g) return false;
        foreach (var a in g.Approaches)
        {
            if (a.Site is not { } site || !site.Rules.RightTurnOnRed || a.NoTurnOnRed) continue;
            var d = a.Stop - pos;
            d.Y = 0;
            if (d.LengthSquared() > HintReach * HintReach || d.Dot(forward) < -2f || -a.Out.Dot(forward) < HintFacing) continue;
            var groups = site.Plan.Groups;
            for (int k = 0; k < groups.Count; k++)
                if (groups[k].Arm == a.Arm && (groups[k].Moves & SignalMoves.Right) != 0
                    && groups[k].Kind is SignalGroupKind.Car or SignalGroupKind.RightArrow)
                    return site.Plan.State(k, _signalNow) == SignalAspect.Red;
        }
        return false;
    }
}
