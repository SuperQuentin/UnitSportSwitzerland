using Godot;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Passenger;

// Plain C# (linked into the unit tests).

/// <summary>What is next on the way from the aircraft to the street.</summary>
public enum ArrivalStop : byte { None, Border, BagWaits, BagIsHere, NoBelt, Customs, Exit, Cabin }

/// <summary>A passenger's own bag on a reclaim belt, for everybody there to see.</summary>
/// <param name="Belt">The number on the belt's board.</param>
/// <param name="Along">Where it came out, metres along the belt at second 0 of the flights' clock.</param>
public sealed record BeltBag(string Token, string Terminal, int Belt, string Item, double Along);

/// <summary>A passenger's arrival (#2935): the border, the bag, customs, the street. Every stop is walked through; a bag left behind comes back in the street.</summary>
public static class ArrivalRules
{
    /// <summary>A bag comes this long after its owner is in the reclaim hall at the latest, whatever the board says: seconds.</summary>
    public const double BagAfter = 20;
    /// <summary>From how far a bag is taken off the belt, metres from the belt's edge.</summary>
    public const float TakeM = 1.6f;

    /// <summary>The journey is over: out in the street, or away.</summary>
    public static bool Over(PassengerRecord r, PassengerPlace place) => r.Step == PassengerStep.Arrived && place is (PassengerPlace.Landside or PassengerPlace.Away);

    /// <param name="zone">The zone they are in, null outside.</param>
    /// <param name="onBelt">Their bag is on its belt.</param>
    public static ArrivalStop Next(PassengerRecord r, TerminalPlan? plan, TerminalZone? zone, bool onBelt)
    {
        if (r.Step != PassengerStep.Arrived) return ArrivalStop.None;
        // a dock has neither the border nor a belt nor the street: all of them are in its terminal
        if (plan is { Role: TerminalRole.Satellite, Stations.Count: > 0 }) return ArrivalStop.Cabin;
        bool border = r.Trip?.Border == true && plan != null && plan.Zones.Exists(z => z.Kind == ZoneKind.PassportIn);
        if (border && zone is not { Access: Access.Arrived } || zone?.Kind == ZoneKind.PassportIn) return ArrivalStop.Border;
        if (r.BagDropped) return plan == null || !plan.Anchors.Exists(a => a.Kind == AnchorKind.Belt) ? ArrivalStop.NoBelt : onBelt ? ArrivalStop.BagIsHere : ArrivalStop.BagWaits;
        return zone?.Kind == ZoneKind.Customs ? ArrivalStop.Customs : ArrivalStop.Exit;
    }

    public static string Say(ArrivalStop stop, ArrivalStop was, string city, int belt)
    {
        string head = was == ArrivalStop.None ? $"Welcome to {city}. " : was == ArrivalStop.Border && stop is not (ArrivalStop.Border or ArrivalStop.Cabin) ? "Your passport is checked. " : "";
        return head + stop switch
        {
            ArrivalStop.Cabin => "Follow the signs to the cabin: it takes you to the terminal.",
            ArrivalStop.Border => "Follow the signs to Passport control.",
            ArrivalStop.BagWaits => $"Your bag comes on belt {belt}: follow the signs to Baggage reclaim.",
            ArrivalStop.BagIsHere => $"Your bag is on belt {belt}.",
            ArrivalStop.NoBelt => "Follow the signs to the exit. Your bag is given to you there.",
            ArrivalStop.Customs => "Nothing to declare: walk through to the exit.",
            _ => "Follow the signs to the exit.",
        };
    }

    // ---- the belts -------------------------------------------------------------------------------------------------------------

    /// <summary>The belts of a plan by their boards' numbers.</summary>
    public static List<CrowdBelt> Belts(TerminalPlan plan) =>
        [.. plan.Anchors.Where(a => a.Kind == AnchorKind.Belt).Select((a, i) => new CrowdBelt(int.TryParse(a.Ref, out int n) ? n : i + 1, a, [])).OrderBy(b => b.Number)];

    /// <summary>The belt a number of the timetable is on here, 0 where there is none: a flight without one has the first.</summary>
    public static int BeltOf(IReadOnlyList<CrowdBelt> belts, int number) => belts.Count == 0 ? 0 : belts[(Math.Max(1, number) - 1) % belts.Count].Number;

    /// <summary>Put on a belt now, out of its hood.</summary>
    public static BeltBag Put(string token, string terminal, CrowdBelt belt, string item, double clock) => new(token, terminal, belt.Number, item, Wrapped(belt.Mouth.Along - clock * CrowdBelt.Speed, belt.Round));

    public static (Vector2 At, float Yaw) Where(BeltBag bag, CrowdBelt belt, double clock) => belt.Point((float)Wrapped(bag.Along + clock * CrowdBelt.Speed, belt.Round));

    private static double Wrapped(double along, double round) => along - Math.Floor(along / round) * round;

    /// <summary>Whether somebody stands at a belt: a bag goes round, one waits for it and takes it from anywhere there.</summary>
    public static bool At(CrowdBelt belt, int level, Vector2 at)
    {
        var p = belt.Anchor.Frame.In(at);
        return level == belt.Anchor.Level && Math.Max(Math.Abs(p.X) - belt.Anchor.W / 2, Math.Abs(p.Y) - belt.Anchor.D / 2) <= TakeM;
    }
}
