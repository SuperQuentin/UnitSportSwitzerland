using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Info;

/// <summary>A panel with a name over a door, a stair, a gate or the way out: its lower edge over the floor, the width there is for it.</summary>
/// <param name="Ref">What it names, as the plan calls it (<see cref="TerminalPlan.NoEntry"/>: nothing, one does not go on there); null for the way out.</param>
/// <param name="Gate">It is a gate's number.</param>
public sealed record NameSign(int Level, Vector2 At, Vector2 Faces, float Y, float Room, float Clear, string? Ref, bool Gate);

/// <summary>
/// The names that hang in a terminal beside the signs with arrows (#3007): which are needed, and none before a board. A pure function
/// of the plan and its signs.
/// </summary>
public static class NameSigns
{
    public const float High = 0.34f;

    public static List<NameSign> Of(WayPlan ways)
    {
        var plan = ways.Plan;
        var all = new List<NameSign>();
        foreach (var a in plan.Of(AnchorKind.Sign))
        {
            if (a.Ref is null or "barrier") continue;
            var faces = a.Frame.AxisZ;
            bool gate = plan.Gates.Exists(g => g.Ref == a.Ref);
            // an arrow hangs there already
            if (!gate && a.Ref != TerminalPlan.NoEntry && ways.Signs.Exists(s => !s.AtBorder && s.Level == a.Level && s.At.DistanceTo(a.At) < (Math.Abs(s.Faces.Dot(faces)) > 0.7f ? 1.6f : 2.2f))) continue;
            // one name for the doors and the stairs side by side
            if (all.Exists(n => n.Level == a.Level && n.Ref == a.Ref && n.Faces.Dot(faces) > 0.7f && n.At.DistanceTo(a.At) < 6)) continue;
            Add(new NameSign(a.Level, a.At, faces, a.Y, Math.Max(a.W, 1.4f) + 0.6f, plan.ClearAt(a.Zone, a.At), a.Ref, gate));
        }
        // the way out, over the street's doors; a cabin's doors have their board, which says so
        foreach (var t in ways.Targets.Where(t => t.Kind == WayKind.Exit))
            foreach (var (level, at, faces) in t.Marks)
                if (faces is { } f && !plan.Stations.Exists(s => plan.Doors[s.Door] is var d && d.Level == level && d.At.DistanceTo(at) < 1.5f))
                    Add(new NameSign(level, at - f * 0.55f, f, 2.7f, 4, plan.ZoneAt(level, at, patches: false) is >= 0 and var zone ? plan.ClearAt(zone, at) : 4, null, false));
        return all;

        // one that would hide a board hangs under the ceiling, or not at all: only a gate's number and a "no entry" have to be there
        void Add(NameSign n)
        {
            if (Hides(ways, n))
            {
                var up = n with { Y = n.Clear - High };
                if (up.Y > n.Y && !Hides(ways, up)) n = up;
                else if (!n.Gate && n.Ref != TerminalPlan.NoEntry) return;
            }
            all.Add(n);
        }
    }

    public static bool Hides(WayPlan ways, NameSign n) => ways.Sight.Hidden(n.Level, n.At, n.Faces, n.Room, n.Y, n.Y + High) > BoardSight.Least;
}
