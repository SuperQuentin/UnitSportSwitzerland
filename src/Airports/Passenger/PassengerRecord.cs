using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Airports.Passenger;

// Plain C# (linked into the unit tests).

/// <summary>How far a passenger is with their flight (#2935). Added at the end only: it is in the server's file and on the wire.</summary>
public enum PassengerStep : byte
{
    None,
    /// <summary>Holds a ticket.</summary>
    Ticket,
    /// <summary>Checked in: a seat, a boarding pass.</summary>
    CheckedIn,
    /// <summary>The gate has read the pass.</summary>
    Boarded,
    /// <summary>The doors shut with them aboard, whatever ticket they had: <see cref="PassengerRecord.Trip"/> says where to.</summary>
    Flying,
    /// <summary>At the destination, off the aircraft (or put there), until they are out of its airport.</summary>
    Arrived,
}

/// <summary>Why the server holds something of a player's.</summary>
public enum HeldKind : byte { Weapons, Bag }

/// <summary>Some items as an inventory has them. By the item's name, as in the inventory's own file: numbers may be given anew.</summary>
public sealed record HeldStack(string Item, int Count, string? Data = null);

/// <summary>
/// Things of a player's the server keeps until it has given them back and was told they came (<see cref="Token"/>): no way out
/// of here but that answer.
/// </summary>
public sealed record HeldThing(string Token, HeldKind Kind, string Airport, List<HeldStack> Stacks)
{
    /// <summary>The owner has been past security since: a bag comes back once they are out again.</summary>
    public bool Through { get; set; }
    /// <summary>To be given back, whatever happens next.</summary>
    public bool Due { get; set; }
}

/// <summary>
/// Where a flight takes its passengers, set as its doors shut and kept until the journey is over (#2935). All the arrival needs: the
/// destination's book may not have this flight, or no longer.
/// </summary>
public sealed record PassengerTrip
{
    /// <summary>ICAO of the destination when it is an airport of this world, "" when only its coordinates are known.</summary>
    public string Airport { get; init; } = "";
    /// <summary>The destination's coordinates, degrees.</summary>
    public double Lat { get; init; }
    public double Lon { get; init; }
    /// <summary>The arrival in the destination's book, "" when it has none for it; its stand, gate and reclaim belt there (0: none).</summary>
    public string Flight { get; init; } = "";
    public string Stand { get; init; } = "";
    public string Gate { get; init; } = "";
    public int Belt { get; init; }
    /// <summary>The flight crosses a border with controls (<c>FlightRules.Border</c>).</summary>
    public bool Border { get; init; }
    /// <summary>When it is there, seconds of the flights' clock (<c>AirTraffic.Clock</c>).</summary>
    public double Due { get; init; }
    /// <summary>It has left the ground: who is gone since comes back at the destination, before that at the departure airport.</summary>
    public bool Airborne { get; init; }
}

/// <summary>What the server keeps of one player as a passenger. Saved by the player's id; its owner gets a copy at every change.</summary>
public sealed class PassengerRecord
{
    public PassengerStep Step { get; set; }
    /// <summary>ICAO.</summary>
    public string Airport { get; set; } = "";
    public string Flight { get; set; } = "";
    /// <summary>For the pass and what is said of it when the book no longer has the flight.</summary>
    public string Number { get; set; } = "";
    public string City { get; set; } = "";
    public string Airline { get; set; } = "";
    /// <summary>When it leaves by the timetable, the airport's wall: "14:05".</summary>
    public string Time { get; set; } = "";
    /// <summary>The seat's place in the cabin's list (<see cref="SeatPlan"/>), 0 without one, and its name.</summary>
    public int Seat { get; set; }
    public string SeatName { get; set; } = "";
    /// <summary>From <see cref="PassengerStep.Flying"/> on.</summary>
    public PassengerTrip? Trip { get; set; }
    public List<HeldThing> Held { get; set; } = [];

    [JsonIgnore] public bool Travels => Step != PassengerStep.None;
    [JsonIgnore] public bool HasPass => Step >= PassengerStep.CheckedIn && Seat > 0;
    [JsonIgnore] public bool Empty => !Travels && Held.Count == 0;
    [JsonIgnore] public bool BagDropped => Held.Exists(h => h.Kind == HeldKind.Bag);

    /// <summary>The journey is over or given up; what is held stays held until it is back.</summary>
    public void EndJourney()
    {
        (Step, Airport, Flight, Number, City, Airline, Time, Seat, SeatName) = (PassengerStep.None, "", "", "", "", "", "", 0, "");
        Trip = null;
    }

    public string ToJson() => JsonSerializer.Serialize(this);
    public static PassengerRecord? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<PassengerRecord>(json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// The passenger seats of a cabin as numbers and names. The cabin's list (<c>FleetCabin.Seats</c>) begins with the pilots'
/// two, then goes row by row from the left window; "12A" is row 12 from the front, the left window.
/// </summary>
public readonly record struct SeatPlan(int Rows, int Left, int Right)
{
    /// <summary>The first passenger's in the cabin's list.</summary>
    public const int First = 2;
    public int Across => Left + Right;
    public int Count => Rows * Across;
    public bool Has(int seat) => seat >= First && seat < First + Count;
    public int Row(int seat) => (seat - First) / Across;
    private int Column(int seat) => (seat - First) % Across;
    public bool Window(int seat) => Column(seat) is 0 || Column(seat) == Across - 1;
    public bool Aisle(int seat) => Column(seat) == Left - 1 || Column(seat) == Left;

    /// <summary>The letters airlines use: two and two are A C D F, the B and E of three and three left out; two and three A C D E F.</summary>
    private string Letters => (Left, Right) switch { (2, 2) => "ACDF", (1, 2) => "ACD", (2, 3) => "ACDEF", (3, 3) => "ABCDEF", _ => "ABCDEFGHJK" };

    public string Name(int seat) => Has(seat) ? (Row(seat) + 1).ToString(CultureInfo.InvariantCulture) + Letters[Column(seat)] : "";
}
