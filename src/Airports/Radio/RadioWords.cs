using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnitSport.Adventure.Story;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Radio;

// Plain C# (linked into the unit tests).

/// <summary>One transmission: who presses the button, and the words as they are read.</summary>
public readonly record struct RadioLine(bool Pilot, string Text);

/// <summary>
/// What controllers and pilots say (#2642): ICAO phraseology in English, from templates. <see cref="Lines"/> is for the eye;
/// <see cref="Spoken"/> is the same for the ear, digit by digit, which is what a spoken clip will be cut from.
/// </summary>
public static class RadioWords
{
    /// <summary>The call signs of airlines that are not called by their name.</summary>
    private static readonly Dictionary<string, string> Telephony = new(StringComparer.Ordinal)
    {
        ["SWR"] = "Swiss", ["EDW"] = "Edelweiss", ["EZY"] = "Easy", ["EZS"] = "Topswiss", ["EJU"] = "Alpine", ["BAW"] = "Speedbird", ["CFE"] = "Flyer", ["EFW"] = "Griffin",
        ["DLH"] = "Lufthansa", ["AFR"] = "Airfrans", ["HOP"] = "Air Hop", ["AUA"] = "Austrian", ["BEL"] = "Beeline", ["EIN"] = "Shamrock", ["EXS"] = "Channex", ["EWG"] = "Eurowings",
        ["RYR"] = "Ryanair", ["SAS"] = "Scandinavian", ["TAP"] = "Air Portugal", ["THY"] = "Turkish", ["UAE"] = "Emirates", ["QTR"] = "Qatari", ["ETD"] = "Etihad", ["IBE"] = "Iberia",
        ["ITY"] = "Itarrow", ["ELY"] = "Elal", ["AEE"] = "Aegean", ["ANE"] = "Nostrum", ["AEA"] = "Europa", ["CTN"] = "Croatia", ["LOT"] = "Lot", ["ICE"] = "Iceair", ["NAX"] = "Nor Shuttle",
        ["PGT"] = "Sunturk", ["TAR"] = "Tunair", ["MEA"] = "Cedar Jet", ["CFG"] = "Condor", ["DAL"] = "Delta", ["AAL"] = "American", ["UAL"] = "United", ["DHK"] = "World Express", ["BCS"] = "Eurotrans",
        ["NJE"] = "Fraction", ["JZA"] = "Jazz", ["POE"] = "Porter", ["TSC"] = "Transat", ["WJA"] = "Westjet", ["CPA"] = "Cathay", ["ETH"] = "Ethiopian", ["KAC"] = "Kuwaiti", ["LGL"] = "Luxair",
    };

    private static readonly string[] Digits = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner"];
    private static readonly string[] Letters = ["Alfa", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliett", "Kilo", "Lima", "Mike", "November", "Oscar", "Papa",
        "Quebec", "Romeo", "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu"];

    /// <summary>"Swiss 1013" from <c>SWR1013</c>; an airline without a call sign here goes by its name.</summary>
    public static string Callsign(string icao, string airline)
    {
        // (a registration, "HB-KLA", is said as it is)
        if (icao.Length < 4 || !char.IsAsciiLetterUpper(icao[0]) || !char.IsAsciiLetterUpper(icao[1]) || !char.IsAsciiLetterUpper(icao[2])) return icao;
        return $"{(Telephony.TryGetValue(icao[..3], out var name) ? name : airline.Length > 0 ? airline : icao[..3])} {icao[3..]}";
    }

    /// <summary>The registration of a player's aircraft: by the country it is in, the same for the same <paramref name="who"/>.</summary>
    public static string Registration(string airport, string who)
    {
        string prefix = airport.Length < 2 ? "N" : airport[0] switch
        {
            'C' => "C-", 'K' => "N",
            _ => airport[..2] switch { "LS" => "HB-", "LF" => "F-", "ED" => "D-", "LO" => "OE-", "LI" => "I-", "EG" => "G-", _ => "N" },
        };
        int h = FlightRules.Hash(who + ".registration");
        if (prefix == "N") return "N" + (100 + h % 900).ToString(CultureInfo.InvariantCulture) + (char)('A' + h / 900 % 8);
        int letters = 5 - (prefix.Length - 1);
        var b = new StringBuilder(prefix);
        for (int i = 0; i < letters; i++, h /= 26) b.Append((char)('A' + h % 26));
        return b.ToString();
    }

    /// <summary>The four figures an aircraft is told to send, 1000 to 6777: octal, never one of the emergency ones.</summary>
    public static string Squawk(string callsign)
    {
        int h = FlightRules.Hash(callsign + ".squawk");
        return string.Create(CultureInfo.InvariantCulture, $"{1 + h % 6}{h / 8 % 8}{h / 64 % 8}{h / 512 % 8}");
    }

    private static string Wind(RadioCall c)
    {
        if (c.WindKnots < 2) return "wind calm";
        int from = (int)Math.Round(c.WindFrom / 10.0) * 10 % 360;
        return string.Create(CultureInfo.InvariantCulture, $"wind {(from == 0 ? 360 : from):000} degrees {c.WindKnots} knots");
    }

    private static string By(string via) => via.Length == 0 ? "" : ", via " + string.Join(", ", via.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The whole exchange, in order.</summary>
    public static RadioLine[] Lines(RadioCall c, RadioStation at)
    {
        string a = c.Callsign, rwy = "runway " + c.Runway.Split('/')[0], me = at.Name(c.Channel), wind = Wind(c);
        string Contact(RadioChannel to) => $"{to} {at.Frequency(to)}";
        string hold = c.Hold.Length > 0 ? $"holding point {c.Hold}" : "the holding point";
        var l = new List<RadioLine>(4);
        void P(string s) => l.Add(new(true, s));
        void C(string s) => l.Add(new(false, s));
        // what a busy frequency does without
        void Ask(string s) { if (!c.Short) P(s); }
        switch (c.Kind)
        {
            case RadioKind.Clearance:
                string to = $"cleared to {c.Other}, {rwy}, squawk {Squawk(a)}";
                Ask($"{me}, {a}, stand {c.Stand}, request clearance to {c.Other}.");
                C($"{a}, {to}.");
                P($"{Capital(to)}, {a}.");
                if (!c.Short) C(at.HasDelivery ? $"{a}, readback correct. Contact {Contact(RadioChannel.Ground)} when ready." : $"{a}, readback correct.");
                break;
            case RadioKind.StartPush:
                Ask($"{me}, {a}, stand {c.Stand}, request start-up and pushback.");
                C($"{a}, start-up and pushback approved, {rwy}.");
                P($"Start-up and pushback approved, {rwy}, {a}.");
                break;
            case RadioKind.HoldStand:
                Ask($"{me}, {a}, stand {c.Stand}, request pushback.");
                C($"{a}, stand by for pushback, traffic behind you.");
                P($"Standing by, {a}.");
                break;
            case RadioKind.Taxi:
                Ask($"{a}, request taxi.");
                C($"{a}, taxi to {hold}, {rwy}{By(c.Via)}. When ready, contact {Contact(RadioChannel.Tower)}.");
                P($"{Capital(hold)}, {rwy}{By(c.Via)}, {Contact(RadioChannel.Tower)}, {a}.");
                break;
            case RadioKind.GiveWay:
                C(c.Other.Length > 0 ? $"{a}, give way to {c.Other}." : $"{a}, hold position.");
                P(c.Other.Length > 0 ? $"Giving way to {c.Other}, {a}." : $"Holding position, {a}.");
                break;
            case RadioKind.GoOn: C($"{a}, continue taxi."); P($"Continue taxi, {a}."); break;
            case RadioKind.Blocked: C($"{a}, hold position, obstruction ahead."); P($"Holding position, {a}."); break;
            case RadioKind.WayClosed: C($"All stations, {me}, {(c.Via.Length > 0 ? $"taxiway {c.Via}" : "a taxiway")} is closed, obstruction."); break;
            case RadioKind.WayOpen: C($"All stations, {me}, {(c.Via.Length > 0 ? $"taxiway {c.Via}" : "the taxiway")} is open again."); break;
            case RadioKind.NewWay:
                string goal = c.Stand.Length > 0 ? $"stand {c.Stand}" : rwy;
                C($"{a}, new routing to {goal}{By(c.Via)}.");
                P($"New routing to {goal}{By(c.Via)}, {a}.");
                break;
            case RadioKind.PassBy: C($"{a}, pass the obstruction with caution."); P($"Passing with caution, {a}."); break;
            case RadioKind.StandAside: C($"{a}, hold where you are, expect delay."); P($"Holding, {a}."); break;
            case RadioKind.HoldShort: C($"{a}, hold short of {rwy}."); P($"Holding short of {rwy}, {a}."); break;
            case RadioKind.Cross: C($"{a}, cross {rwy}."); P($"Crossing {rwy}, {a}."); break;
            case RadioKind.LineUp:
                Ask($"{me}, {a}, {hold}, ready for departure.");
                C($"{a}, line up and wait, {rwy}.");
                P($"Line up and wait, {rwy}, {a}.");
                break;
            case RadioKind.TakeOff:
                C($"{a}, {wind}, {rwy}, cleared for take-off.");
                P($"Cleared for take-off, {rwy}, {a}.");
                break;
            case RadioKind.Departure: C($"{a}, contact {Contact(RadioChannel.Approach)}. Good day."); P($"{Contact(RadioChannel.Approach)}, {a}."); break;
            case RadioKind.Identified:
                P($"{me}, {a}, airborne, {rwy}.");
                C($"{a}, identified, continue climb.");
                P($"Continue climb, {a}.");
                break;
            case RadioKind.Arrival:
                Ask($"{me}, {a}, inbound for landing.");
                C($"{a}, cleared approach {rwy}, {wind}. Contact {Contact(RadioChannel.Tower)}.");
                P($"Cleared approach {rwy}, {Contact(RadioChannel.Tower)}, {a}.");
                break;
            case RadioKind.Land:
                Ask($"{me}, {a}, final, {rwy}.");
                C($"{a}, {wind}, {rwy}, cleared to land.");
                P($"Cleared to land, {rwy}, {a}.");
                break;
            case RadioKind.GoAround: C($"{a}, go around, {(c.Via.Length > 0 ? c.Via : "traffic on the runway")}."); P($"Going around, {a}."); break;
            case RadioKind.Divert: P($"{me}, {a}, we are diverting."); C($"{a}, roger, contact {Contact(RadioChannel.Approach)}."); P($"{Contact(RadioChannel.Approach)}, {a}."); break;
            case RadioKind.Vacate: C($"{a}, contact {Contact(RadioChannel.Ground)}."); P($"{Contact(RadioChannel.Ground)}, {a}."); break;
            case RadioKind.TaxiIn:
                Ask($"{me}, {a}, runway vacated.");
                C($"{a}, taxi to stand {c.Stand}{By(c.Via)}.");
                P($"Stand {c.Stand}{By(c.Via)}, {a}.");
                break;
            case RadioKind.OnStand: P($"{a}, on stand {c.Stand}, shutting down."); C($"{a}, roger, good day."); break;
            case RadioKind.NewStand: C($"{a}, change of stand, your stand is {c.Stand}."); P($"Stand {c.Stand}, {a}."); break;
            case RadioKind.RunwayChange: C($"All stations, {me}, {rwy} is now in use, {wind}."); break;
            case RadioKind.OwnStart:
                Ask($"{me}, {a}, request start-up.");
                C($"{a}, start-up approved, {rwy}, {wind}.");
                P($"Start-up approved, {rwy}, {a}.");
                break;
            case RadioKind.OwnTaxi:
                Ask($"{me}, {a}, request taxi.");
                C($"{a}, taxi to {hold}, {rwy}. When ready, contact {Contact(RadioChannel.Tower)}.");
                P($"{Capital(hold)}, {rwy}, {Contact(RadioChannel.Tower)}, {a}.");
                break;
            case RadioKind.OwnHold:
                Ask($"{me}, {a}, ready for departure.");
                C($"{a}, hold short of {rwy}, {c.Via}.");
                P($"Holding short of {rwy}, {a}.");
                break;
            case RadioKind.OwnContinue:
                Ask($"{me}, {a}, inbound for landing.");
                C($"{a}, continue approach {rwy}, {c.Via}.");
                P($"Continue approach {rwy}, {a}.");
                break;
            case RadioKind.OwnCancel:
                // a landing asked for and never given is no clearance
                string what = c.Other == "request" ? "landing request" : "clearance";
                C($"{a}, {what} cancelled, {c.Via}.");
                P($"{Capital(what)} cancelled, {a}.");
                break;
            case RadioKind.OwnPark: C($"{a}, taxi to the apron."); P($"Taxi to the apron, {a}."); break;
            case RadioKind.OwnFirst:
                Ask($"{me}, {a}, request take-off.");
                C($"{a}, taxi to {hold}, {rwy}, and report ready there.");
                P($"{Capital(hold)}, {rwy}, wilco, {a}.");
                break;
            case RadioKind.OwnJoin:
                Ask($"{me}, {a}, request landing.");
                C($"{a}, fly towards the airport for {rwy}, and report inbound.");
                P($"Towards the airport for {rwy}, wilco, {a}.");
                break;
        }
        return [.. l];
    }

    /// <summary>For the screen: "take-off" and "HB-KLA" stay on one line. An invisible word joiner after the hyphen, which the fonts keep (they lack the unbreaking one).</summary>
    public static string Unbroken(string text) => text.Replace("-", "-\u2060");

    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>
    /// The words as they are spoken: figures one by one, letters beside figures or alone by the spelling alphabet ("23K" → "two three
    /// Kilo"), a runway's L, R and C as left, right and centre, a frequency's point as "decimal".
    /// </summary>
    public static string Spoken(string text)
    {
        var b = new StringBuilder(text.Length * 3);
        string before = "";
        foreach (string raw in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string word = raw.TrimEnd('.', ',', '?', '!'), after = raw[word.Length..];
            if (b.Length > 0) b.Append(' ');
            bool figures = word.Any(char.IsAsciiDigit), spelled = figures || word.Length == 1 && char.IsAsciiLetterUpper(word[0]) || word.Length > 3 && word.Contains('-') && word.All(c => c == '-' || char.IsAsciiLetterUpper(c));
            if (!spelled) b.Append(word);
            else
            {
                bool first = true;
                for (int i = 0; i < word.Length; i++)
                {
                    char c = word[i];
                    string? say = char.IsAsciiDigit(c) ? Digits[c - '0'] : c == '.' ? "decimal"
                        : before == "runway" && i == word.Length - 1 ? c switch { 'L' => "left", 'R' => "right", 'C' => "centre", _ => null }
                        : char.IsAsciiLetter(c) ? Letters[char.ToUpperInvariant(c) - 'A'] : null;
                    if (say == null) continue;
                    if (!first) b.Append(' ');
                    b.Append(say);
                    first = false;
                }
            }
            b.Append(after);
            before = word.ToLowerInvariant();
        }
        return b.ToString();
    }

    // ---- the voices and the time they take ----------------------------------------------------------

    private static readonly BabbleVoice[] Pilots =
    [
        new("radio pilot 1", 108, 1.02f, 21) { Breath = 0.05f, Lilt = 0.10f }, new("radio pilot 2", 128, 1.0f, 22) { Breath = 0.05f, Lilt = 0.12f },
        new("radio pilot 3", 196, 1.14f, 21) { Breath = 0.05f, Lilt = 0.12f }, new("radio pilot 4", 96, 0.97f, 20) { Breath = 0.06f, Lilt = 0.08f },
        new("radio pilot 5", 178, 1.1f, 22) { Breath = 0.05f, Lilt = 0.14f }, new("radio pilot 6", 118, 1.05f, 23) { Breath = 0.07f, Lilt = 0.10f },
    ];

    private static readonly BabbleVoice[] Controllers =
    [
        new("radio delivery", 188, 1.12f, 22) { Breath = 0.04f, Lilt = 0.10f }, new("radio ground", 122, 1.01f, 22) { Breath = 0.04f, Lilt = 0.10f },
        new("radio tower", 168, 1.09f, 21) { Breath = 0.04f, Lilt = 0.10f }, new("radio approach", 104, 0.99f, 22) { Breath = 0.04f, Lilt = 0.08f },
    ];

    /// <summary>The same voice for the same aircraft, and one for each position.</summary>
    public static BabbleVoice Voice(RadioCall c, bool pilot) => pilot ? Pilots[FlightRules.Hash(c.Callsign) % Pilots.Length] : Controllers[(int)c.Channel];

    /// <summary>The button pressed before the words and let go after them; the quiet between two transmissions, seconds.</summary>
    public const double Key = 0.12, Tail = 0.14, Breath = 0.45;

    /// <summary>How long one transmission takes, seconds.</summary>
    public static double Seconds(RadioCall c, RadioLine line) => Key + BabbleLine.Plan(Spoken(line.Text), Voice(c, line.Pilot)).Seconds + Tail;

    /// <summary>When each transmission begins, seconds after the exchange does, and where it ends.</summary>
    public static double[] Times(RadioCall c, RadioLine[] lines)
    {
        var t = new double[lines.Length + 1];
        for (int i = 0; i < lines.Length; i++) t[i + 1] = t[i] + Seconds(c, lines[i]) + (i + 1 < lines.Length ? Breath : 0);
        return t;
    }

    /// <summary>The transmission heard so long after the start; -1 between two, before and after.</summary>
    public static int LineAt(double[] times, double seconds)
    {
        for (int i = 0; i + 1 < times.Length; i++)
            if (seconds >= times[i] && seconds < times[i + 1] - (i + 2 < times.Length ? Breath : 0)) return i;
        return -1;
    }
}
