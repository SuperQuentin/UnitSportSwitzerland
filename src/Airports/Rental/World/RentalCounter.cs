using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Rental;

/// <summary>The rental desk somebody stands at, as a check-in desk is stood at.</summary>
public static class RentalCounter
{
    private static readonly ConditionalWeakTable<TerminalPlan, TerminalAnchor[]> s_desks = new();

    public static TerminalAnchor? At(TerminalPlan plan, int level, Vector2 at, float slack = 0)
    {
        TerminalAnchor? best = null;
        float near = float.MaxValue;
        foreach (var a in s_desks.GetValue(plan, static p => [.. p.Anchors.Where(a => a.Kind == AnchorKind.RentalDesk)]))
        {
            if (a.Level != level) continue;
            var p = a.Frame.In(at);
            float side = Math.Max(0, Math.Abs(p.X) - a.W / 2), front = p.Y - a.D / 2;
            if (front < -0.6f - slack || front > PassengerRules.FrontM + slack || side > PassengerRules.SideM + slack) continue;
            float far = Math.Abs(front) + side + Math.Abs(p.X) * 0.2f;
            if (far < near) (best, near) = (a, far);
        }
        return best;
    }
}
