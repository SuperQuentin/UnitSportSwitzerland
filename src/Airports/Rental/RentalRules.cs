using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Rental;

// Plain C# (linked into the unit tests).

/// <summary>Answers of a rental desk. Added at the end only: on the wire.</summary>
public enum RentalAnswer : byte { Ok, NotHere, Gone, NoRental, GivenBack, Wrecked, Idle, Locked }

/// <summary>What a player asks a rental desk. Added at the end only: on the wire.</summary>
public enum RentalAsk : byte { Offers, Rent, GiveBack }

/// <summary>What the server keeps of a player's rented car. Saved by the player's id; its owner gets a copy at every change.</summary>
public sealed class RentalRecord
{
    /// <summary>The car's node name, which it keeps through every drive; "" without a rental.</summary>
    public string Car { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>The sign of the car park it stood in ("P1"), "" by the terminal.</summary>
    public string Park { get; set; } = "";
    /// <summary>ICAO, where it was rented.</summary>
    public string Airport { get; set; } = "";
    /// <summary>Where it stood last.</summary>
    public double Lat { get; set; }
    public double Lon { get; set; }
    /// <summary>When it last moved, or was rented (UTC).</summary>
    public DateTime Used { get; set; }

    [JsonIgnore] public bool Rents => Car.Length > 0;

    public string ToJson() => JsonSerializer.Serialize(this);
    public static RentalRecord? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<RentalRecord>(json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>A car asleep somewhere round a terminal, on the airport's plane.</summary>
public readonly record struct RentalCar(string Name, string Label, SitePoint At);

/// <summary>A car a desk offers: where it stands, by the park's sign and the way from the terminal's wall, metres.</summary>
public readonly record struct RentalOffer(string Name, string Label, string Park, int Metres);

/// <summary>
/// A rental desk's rules (#2935): it rents the ordinary cars that already stand in the airport's car parks, so each has a real
/// bay, and after the rental it is an ordinary car again. No airport by name.
/// </summary>
public static class RentalRules
{
    public const int MostOffers = 8;
    /// <summary>Not moved for so long, a car is given back by itself.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromHours(24);

    /// <summary>
    /// The cars a desk offers: those standing in one of <paramref name="parks"/> and nobody's, the nearest first, each model once
    /// before any comes twice.
    /// </summary>
    public static List<RentalOffer> Offers(IEnumerable<RentalCar> cars, IReadOnlyList<(string Label, SiteArea Area)> parks, SiteArea terminal, IReadOnlySet<string> taken, int most = MostOffers)
    {
        var here = new List<(RentalOffer Offer, int Times)>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (car, far) in cars.Select(c => (Car: c, Far: SiteGeometry.NearestOnRing(terminal.Outer, c.At).Distance)).OrderBy(c => c.Far).ThenBy(c => c.Car.Name, StringComparer.Ordinal))
        {
            if (taken.Contains(car.Name) || ParkOf(parks, car.At) is not { } park) continue;
            int times = seen.GetValueOrDefault(car.Label);
            seen[car.Label] = times + 1;
            here.Add((new RentalOffer(car.Name, car.Label, park, (int)Math.Round(far / 10) * 10), times));
        }
        return [.. here.OrderBy(h => h.Times).Take(most).Select(h => h.Offer).OrderBy(o => o.Metres)];
    }

    public static string? ParkOf(IReadOnlyList<(string Label, SiteArea Area)> parks, SitePoint at)
    {
        foreach (var (label, area) in parks) if (SiteGeometry.Contains(area, at)) return label;
        return null;
    }

    public static void Rent(RentalRecord r, RentalOffer o, string airport, double lat, double lon, DateTime now) =>
        (r.Car, r.Label, r.Park, r.Airport, r.Lat, r.Lon, r.Used) = (o.Name, o.Label, o.Park, airport, lat, lon, now);

    public static void End(RentalRecord r) => (r.Car, r.Label, r.Park, r.Airport, r.Lat, r.Lon, r.Used) = ("", "", "", "", 0, 0, default);

    /// <summary>The car was seen at a place; true when that is news (it moved more than a few metres).</summary>
    public static bool Seen(RentalRecord r, double lat, double lon, DateTime now)
    {
        if (Metres(r.Lat, r.Lon, lat, lon) < 5) return false;
        (r.Lat, r.Lon, r.Used) = (lat, lon, now);
        return true;
    }

    /// <summary>Why a rental is over by itself; <see cref="RentalAnswer.Ok"/> while it goes on.</summary>
    public static RentalAnswer Over(RentalRecord r, bool wrecked, DateTime now) =>
        !r.Rents ? RentalAnswer.NoRental : wrecked ? RentalAnswer.Wrecked : now - r.Used > Idle ? RentalAnswer.Idle : RentalAnswer.Ok;

    /// <summary>The words for an answer, "" when the screen shows it by itself.</summary>
    public static string Say(RentalAnswer a, RentalRecord r) => a switch
    {
        RentalAnswer.Ok => r.Rents ? $"The {r.Label} is yours{(r.Park.Length > 0 ? $", in {r.Park}" : "")}. Here is the key." : "",
        RentalAnswer.NotHere => "Come to the desk of a car rental.",
        RentalAnswer.Gone => "That car has just gone. Choose another.",
        RentalAnswer.NoRental => "You have no rental car.",
        RentalAnswer.GivenBack => "The car is given back. Thank you.",
        RentalAnswer.Wrecked => "Your rental car is a wreck. Any desk has another.",
        RentalAnswer.Idle => "Your rental car stood for a day and was given back.",
        RentalAnswer.Locked => "Somebody has rented this car. You can ride along.",
        _ => "",
    };

    /// <summary>Who may get behind a car's wheel: anybody, but of a rented one only who rents it.</summary>
    public static bool MayDrive(IReadOnlyDictionary<string, RentalRecord> records, string car, string id)
    {
        foreach (var (other, r) in records) if (r.Car == car && car.Length > 0) return other == id;
        return true;
    }

    // ---- words -----------------------------------------------------------------------------------------------------------------

    private static readonly string[] Winds = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];

    /// <summary>What the key says of its car, from where one stands.</summary>
    public static string Where(RentalRecord r, double lat, double lon)
    {
        double far = Metres(lat, lon, r.Lat, r.Lon);
        string park = r.Park.Length > 0 && r.Park[0] == 'P' ? $" in {r.Park}" : "";
        if (far < 12) return $"Your {r.Label} is right here.";
        double east = (r.Lon - lon) * Math.Cos(lat * Math.PI / 180), north = r.Lat - lat;
        int wind = (int)Math.Round(Math.Atan2(east, north) / (Math.PI / 4) + 8) % 8;
        string way = far < 995 ? $"{Math.Round(far / 10) * 10:0} m" : (far / 1000).ToString(far < 9950 ? "0.0" : "0", CultureInfo.InvariantCulture) + " km";
        return $"Your {r.Label} stands {way} to the {Winds[wind]}{park}.";
    }

    /// <summary>Metres between two places near each other.</summary>
    public static double Metres(double lat, double lon, double lat2, double lon2)
    {
        double north = (lat2 - lat) * 111_195, east = (lon2 - lon) * 111_195 * Math.Cos((lat + lat2) * Math.PI / 360);
        return Math.Sqrt(north * north + east * east);
    }
}
