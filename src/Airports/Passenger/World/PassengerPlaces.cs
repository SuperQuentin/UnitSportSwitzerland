using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar.Fleet;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Airports.Passenger;

/// <summary>Where somebody is by the airports' plans, and the flights as passengers have them. The same on every peer: nothing here needs the terminal to stand.</summary>
public static class PassengerPlaces
{
    /// <summary>A place, and the terminal whose plan says so (null away from all, or aboard).</summary>
    public readonly record struct Spot(PassengerPlace Place, TerminalPlace? Terminal, TerminalPlan? Plan, int Level, Vector2 At)
    {
        /// <summary>ICAO, "" at none.</summary>
        public string Airport => Terminal?.Site.Code ?? "";
    }

    private const string DeckPrefix = "v:" + AircraftPrefix, AircraftPrefix = "veh_air_";

    public static bool AboardAircraft(string deck) => deck.StartsWith(DeckPrefix, StringComparison.Ordinal);

    /// <summary>A pilot's place in an airport's aircraft: nobody else's, so nothing offers it.</summary>
    public static bool CrewSeat(string deck, int seat) => seat < SeatPlan.First && AboardAircraft(deck);

    public static Spot Of(FootPlayer p) => AboardAircraft(p.DeckOn) ? new Spot(PassengerPlace.Aboard, null, null, 0, default) : Of(p.Global);

    public static Spot Of(GlobalPos at)
    {
        if (at.Body != GlobalPos.FromEcef(at.Ecef).Body) return new Spot(PassengerPlace.Away, null, null, 0, default);
        bool waiting = !AirportTerminals.Loaded;
        Spot best = default;
        float near = float.MaxValue;
        foreach (var t in AirportTerminals.Known)
        {
            var (x, y, z) = t.Frame.ToLocal(at.Ecef);
            if (Math.Sqrt(x * x + z * z) > t.Radius + PassengerRules.AwayM || y < -50 || y > 120) continue;
            if (AirportTerminals.PlanOf(t, out bool none) is not { } plan) { waiting |= !none; continue; }
            var q = TerminalPlace.Stand(plan).AffineInverse() * new Vector3((float)x, (float)y, (float)z);
            var flat = new Vector2(q.X, q.Z);
            bool inside = q.Y > -3 && q.Y < plan.Height + 3 && plan.Outline.Contains(flat);
            float far = inside ? -1 : plan.Outline.EdgeDistance(flat);
            if (far >= near) continue;
            int level = AirportTerminals.LevelAt(plan, q.Y);
            (best, near) = (new Spot(inside ? PassengerRules.PlaceIn(plan, level, flat) : PassengerRules.Outside(plan, flat), t, plan, level, flat), far);
        }
        if (best.Terminal != null && (near < 0 || !waiting)) return best;
        return new Spot(waiting ? PassengerPlace.Unknown : PassengerPlace.Away, null, null, 0, default);
    }

    /// <summary>A place in the frame of a terminal's building.</summary>
    public static Vector3 Local(TerminalPlace t, TerminalPlan plan, GlobalPos at)
    {
        var (x, y, z) = t.Frame.ToLocal(at.Ecef);
        return TerminalPlace.Stand(plan).AffineInverse() * new Vector3((float)x, (float)y, (float)z);
    }

    // ---- flights ---------------------------------------------------------------------------------------------------------------

    private static readonly ConditionalWeakTable<TerminalPlan, InfoPlace> s_facts = new();

    /// <summary>
    /// A flight's gate, by the name on its door. <paramref name="walk"/>: whether one can get there on foot from the street; true
    /// while a plan is not made yet.
    /// </summary>
    public static string? GateOf(string airport, Flight f, out bool walk)
    {
        walk = false;
        foreach (var t in AirportTerminals.Known)
        {
            if (t.Site.Code != airport) continue;
            if (AirportTerminals.PlanOf(t, out bool none) is not { } plan) { walk |= !none; continue; }
            if (f.Stand is not { } stand || !s_facts.GetValue(plan, InfoPlace.Of).GateOfStand.TryGetValue(stand, out string? gate)) continue;
            // (a dock without security of its own is reached by the cabin from the terminal that has it, #2977)
            walk = plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane) || plan.Stations.Count > 0;
            return gate;
        }
        return f.Gate;
    }

    /// <summary>A flight's cabin, null when nobody can walk into it. Main thread.</summary>
    public static SeatPlan? SeatsOf(string airport, Flight f)
    {
        if (AircraftDress.Of(f).Type is not { Walkable: true } type) return null;
        GateOf(airport, f, out bool walk);
        return walk ? Cabin(type) : null;
    }

    private static SeatPlan Cabin(AircraftType type) => new(FleetCabin.Of(type).Rows, type.Abreast.Item1, type.Abreast.Item2);

    /// <summary>The aircraft a deck key is of, and the flight it leaves as; null for another vehicle or while the book does not know it.</summary>
    public static (string Airport, Flight Flight, SeatPlan Seats)? FlightOf(string deck)
    {
        if (!AboardAircraft(deck) || AirTraffic.Instance is not { } traffic) return null;
        foreach (var field in traffic.Fields)
        {
            if (string.CompareOrdinal(deck, DeckPrefix.Length, field.Code, 0, field.Code.Length) != 0) continue;
            foreach (var c in field.Craft.Values)
            {
                if (c.Body is not { } b || !GodotObject.IsInstanceValid(b) || !deck.AsSpan(2).SequenceEqual(b.Name.ToString())) continue;
                if (!c.Dress.Type.Walkable || LeavesAs(field.Code, c.Card.Callsign) is not { } f) return null;
                return (field.Code, f, Cabin(c.Dress.Type));
            }
        }
        return null;
    }

    /// <summary>The departure of an aircraft: its card may still say the flight it came as.</summary>
    private static Flight? LeavesAs(string airport, string callsign)
    {
        if (AirportFlights.Book(airport) is not { } book) return null;
        var now = AirportFlights.Now;
        var its = book.Between(now.AddHours(-12), now.AddHours(3)).Where(x => x.Callsign == callsign).MinBy(x => Math.Abs((x.Blocks - now).TotalMinutes));
        return its is { Direction: FlightDirection.Arrival, Turn: { } turn } ? book.Find(turn, now) : its is { Arrives: false } ? its : null;
    }
}
