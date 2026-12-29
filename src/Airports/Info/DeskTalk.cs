using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Info;

/// <summary>What one can ask for at an information desk (#3296), in the order it is offered.</summary>
public enum DeskTopic : byte { CheckIn, Security, Bags, Toilets, Food, Rental, Station, Tram, Bus, Taxi }

/// <summary>Where something is from an information desk: the metres on foot, the floors up (down below 0), and the way to turn in words.</summary>
public readonly record struct DeskWay(float Metres, int Floors, string Side);

/// <summary>A stop or a rank outside: the metres from a street door on.</summary>
public readonly record struct DeskOutside(DeskTopic Topic, float Metres);

/// <summary>
/// What the clerk of an information desk tells (#3296): where the nearest of each thing is, for who stands before the desk and looks at it. A
/// pure function of the plan, on this side of the controls only: nobody is sent through security for a coffee. For a worker thread.
/// </summary>
public sealed class DeskTalk
{
    /// <summary>So far along a way its direction is taken, metres: where one turns to first, not round the first bench.</summary>
    private const float Look = 12;
    /// <summary>Who asks stands so far before the desk, metres.</summary>
    public const float Before = 0.6f;

    private readonly Dictionary<DeskTopic, DeskWay> _ways = [];
    /// <summary>To the nearest door to the street.</summary>
    public DeskWay? Street { get; }

    public DeskTalk(TerminalPlan plan, TerminalWalk walk, TerminalAnchor desk)
    {
        var at = desk.Frame.Out(new Vector2(0, desk.D / 2 + Before));
        var side = plan.Zones[desk.Zone].Access;
        string? land = plan.Zones[desk.Zone].Land;
        var field = walk.From(desk.Level, at, shut: z => z.Access != side || z.Land != land);

        DeskWay? Nearest(IEnumerable<(int Level, Vector2 At)> marks)
        {
            float least = float.PositiveInfinity;
            (int Level, Vector2 At) best = default;
            foreach (var m in marks) if (field.To(m.Level, m.At) is var d && d < least) (least, best) = (d, m);
            if (!float.IsFinite(least)) return null;
            return new DeskWay(least, best.Level - desk.Level, Side(at, -desk.Frame.AxisZ, field.Path(best.Level, best.At), best.At));
        }
        IEnumerable<(int, Vector2)> Doors(params ZoneKind[] kinds) => plan.Doors.Where(d => d.To >= 0 && kinds.Contains(plan.Zones[d.To].Kind)).Select(d => (d.Level, d.At - d.Out * 0.8f));
        IEnumerable<(int, Vector2)> Front(params AnchorKind[] kinds) => plan.Anchors.Where(a => kinds.Contains(a.Kind)).Select(a => (a.Level, a.Frame.Out(new Vector2(0, a.D / 2 + 0.6f))));
        void Add(DeskTopic topic, IEnumerable<(int, Vector2)> marks) { if (Nearest(marks) is { } w) _ways[topic] = w; }

        Add(DeskTopic.CheckIn, Front(AnchorKind.Desk, AnchorKind.BagDrop));
        if (!_ways.ContainsKey(DeskTopic.CheckIn)) Add(DeskTopic.CheckIn, Front(AnchorKind.TicketDesk, AnchorKind.Kiosk));
        Add(DeskTopic.Security, Doors(ZoneKind.Security));
        Add(DeskTopic.Toilets, Doors(ZoneKind.Toilets));
        Add(DeskTopic.Food, Doors(ZoneKind.Food));
        Add(DeskTopic.Rental, Front(AnchorKind.RentalDesk));
        Street = Nearest(plan.Doors.Where(d => d.Kind == DoorKind.Entrance && d.To == TerminalDoor.Outside).Select(d => (d.Level, d.At - d.Out * 0.8f)));
    }

    public DeskWay? To(DeskTopic topic) => _ways.TryGetValue(topic, out var w) ? w : null;

    /// <summary>What a button for it says.</summary>
    public static string Name(DeskTopic t) => t switch
    {
        DeskTopic.CheckIn => "Check-in", DeskTopic.Security => "Security", DeskTopic.Bags => "Bags", DeskTopic.Toilets => "Toilets", DeskTopic.Food => "Something to eat",
        DeskTopic.Rental => "Rental cars", DeskTopic.Station => "Trains", DeskTopic.Tram => "Trams", DeskTopic.Bus => "Buses", _ => "Taxis",
    };

    /// <summary>What can be asked here: nothing the clerk would have no answer to.</summary>
    public IEnumerable<DeskTopic> Topics(IReadOnlyList<DeskOutside> outside)
    {
        foreach (var t in Enum.GetValues<DeskTopic>())
            if (t == DeskTopic.Bags || _ways.ContainsKey(t) || Street != null && outside.Any(o => o.Topic == t)) yield return t;
    }

    /// <summary>The clerk's answer. <paramref name="bags"/>: what is so for this passenger's own bag, "" for who has none.</summary>
    public string Say(DeskTopic t, IReadOnlyList<DeskOutside> outside, string bags = "")
    {
        if (t == DeskTopic.Bags)
            return bags.Length > 0 ? bags : To(DeskTopic.CheckIn) is { } drop ? $"Bags are dropped at check-in, {Words(drop)}. Who lands finds theirs in Baggage reclaim, before the way out."
                : "Who lands finds their bags in Baggage reclaim, before the way out.";
        if (To(t) is { } w)
            return t switch
            {
                DeskTopic.CheckIn => $"Check-in is {Words(w)}.",
                DeskTopic.Security => $"Security, and all gates behind it, is {Words(w)}.",
                DeskTopic.Toilets => $"The nearest toilets are {Words(w)}.",
                DeskTopic.Food => $"The nearest place to eat is {Words(w)}.",
                _ => $"The rental desks are {Words(w)}.",
            };
        if (Street is not { } street) return "";
        foreach (var o in outside)
            if (o.Topic == t)
                return $"{t switch { DeskTopic.Station => "The station is", DeskTopic.Tram => "The trams stop", DeskTopic.Bus => "The buses stop", _ => "The taxis wait" }} outside, about {Round(o.Metres)} m from the doors. The nearest door is {Words(street)}.";
        return "";
    }

    /// <summary>A way in words: "60 m away, one floor up, to your left".</summary>
    public static string Words(DeskWay w)
    {
        string floors = w.Floors switch { 0 => "", 1 => ", one floor up", -1 => ", one floor down", > 1 => $", {w.Floors} floors up", _ => $", {-w.Floors} floors down" };
        return $"{Round(w.Metres)} m away{floors}, {w.Side}";
    }

    private static int Round(float metres) => metres < 20 ? Math.Max(5, (int)MathF.Round(metres / 5) * 5) : (int)MathF.Round(metres / 10) * 10;

    /// <summary>Which way one turns, looking at the desk: by where the way is after its first metres.</summary>
    internal static string Side(Vector2 from, Vector2 looks, List<(int Level, Vector2 At)> path, Vector2 end)
    {
        var to = end;
        float gone = 0;
        for (int i = 1; i < path.Count; i++)
        {
            // (at the foot of the stairs: one goes there first)
            if (path[i].Level != path[0].Level) { to = path[i - 1].At; break; }
            float step = path[i].At.DistanceTo(path[i - 1].At);
            if (gone + step >= Look) { to = path[i - 1].At.Lerp(path[i].At, (Look - gone) / step); break; }
            gone += step;
        }
        var d = to - from;
        float ahead = d.Dot(looks), right = d.Dot(new Vector2(-looks.Y, looks.X));
        float turn = MathF.Atan2(right, ahead) * 180 / MathF.PI;
        string side = turn > 0 ? "right" : "left";
        return MathF.Abs(turn) switch { < 30 => "past this desk", < 110 => $"to your {side}", < 155 => $"behind you to the {side}", _ => "behind you" };
    }
}
