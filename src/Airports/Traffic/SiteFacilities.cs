using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// An airport's network as the flights need it (#2606): the stands an aircraft can really reach and leave without touching one
/// parked beside it, their gates, the longest runway. Every peer works it out from the same <see cref="AirportSite"/> and gets the
/// same, so nobody is told a stand or a gate. A stand is named by its id there and on the boards.
/// </summary>
public sealed class SiteFacilities
{
    /// <summary>
    /// Kept between a rolling aircraft and a parked one, m. The rules ask for more; but stands are mapped with the aircraft that really
    /// use them, often smaller than the largest of their letter, which is what is drawn.
    /// </summary>
    internal const double Clearance = 0.5;

    public required AirportInfo Airport { get; init; }
    /// <summary>The IANA zone its timetable is in.</summary>
    public required string Zone { get; init; }
    public required AirportFacilities Facilities { get; init; }
    /// <summary>The stands flights are given.</summary>
    public required IReadOnlySet<string> Usable { get; init; }
    public required AirfieldMap Map { get; init; }
    /// <summary>What may be parked on each of them: the largest aircraft it is used for. And what stays parked beside the flights, its stand "".</summary>
    public required IReadOnlyList<(string Stand, AircraftCode Size, Footprint At)> Standing { get; init; }

    /// <param name="known">The airport as the schedules name it; null when they do not have it.</param>
    /// <param name="parked">What stays parked there beside the flights: no flight gets the stands it is in the way of.</param>
    /// <param name="bridges">The jet bridges: a stand with one has the terminal's gate, also where the network has none for it.</param>
    /// <returns>Null when no aircraft can use it: no runway long enough, or no stand with a way to it.</returns>
    public static SiteFacilities? Of(AirportSite site, AirportInfo? known, ParkedAircraft? parked = null, SiteBridges? bridges = null)
    {
        var map = new AirfieldMap(site);
        if (map.Runways.Count == 0) return null;
        var stands = Reachable(map, parked);
        if (stands.Count == 0) return null;
        var gates = site.Gates.GroupBy(g => g.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        foreach (var b in bridges?.ByStand.Values ?? [])
            if (!gates.Exists(g => g.Stand == b.Stand.Id))
                gates.Add(new SiteGate { Id = b.Plan.Gates[b.Bridge.Gate].Ref, Ref = b.Plan.Gates[b.Bridge.Gate].Ref, Stand = b.Stand.Id, Terminal = b.Place.Terminal.Id });
        // a stand boarded by bus: the door of its terminal the bus leaves from, by the name the building has over it (#2977)
        var buses = new Dictionary<string, SiteGate>(StringComparer.Ordinal);
        foreach (var (stand, (terminal, name)) in TerminalPlace.BusGates(site).OrderBy(b => b.Key, StringComparer.Ordinal))
        {
            var door = gates.Find(g => g.Stand == null && g.Terminal == terminal && g.Ref == name);
            if (door == null) gates.Add(door = new SiteGate { Id = $"bus {terminal} {name}", Ref = name, Terminal = terminal });
            buses[stand] = door;
        }
        // one at the building's wall that no gate is mapped for: its door has the stand's own name (#3007)
        foreach (var (s, _) in stands)
            if (s is { Kind: StandKind.Contact, Terminal: { } at, Use: ApronUse.Passenger, Ref.Length: > 0 } && !gates.Exists(g => g.Stand == s.Id))
                gates.Add(new SiteGate { Id = $"stand {s.Id}", Ref = s.Ref, Stand = s.Id, Terminal = at });
        var abroad = TerminalPlace.Abroad(site);
        // the second country's part of the terminal (#3027): it has no passports
        var (second, sector) = (SecondCountry.At(site.Code)?.Country, TerminalPlace.Sector(site));
        var its = gates.Where(g => g.Stand != null && sector.Contains(g.Stand)).Concat(buses.Where(b => sector.Contains(b.Key)).Select(b => b.Value)).ToHashSet();
        var refs = gates.GroupBy(g => g.Ref, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        string Name(SiteGate g) => g.Ref.Length > 0 && refs[g.Ref] == 1 ? g.Ref : g.Id;
        var cut = BusWalls.Cut(site);
        var spots = stands.Select(o => new StandSpot(o.Stand.Id, (StandSize)o.Size, o.Stand.Kind == StandKind.Contact, o.Stand.Terminal ?? "",
            buses.TryGetValue(o.Stand.Id, out var bus) ? [Name(bus)] : [.. gates.Where(g => g.Stand == o.Stand.Id).Select(Name)], o.Stand.Use == ApronUse.Cargo) { Land = sector.Contains(o.Stand.Id) ? second : null, Cut = cut.Contains(o.Stand.Id) }).ToArray();
        int passenger = spots.Count(s => !s.Cargo);
        var (country, zone) = Where(site.Code);
        return new SiteFacilities
        {
            Airport = known ?? new AirportInfo(site.Code, site.Iata, site.Name, site.Name, country, site.Origin.Lat, site.Origin.Lon),
            Zone = zone,
            // counters and belts are not in the site: by the stands, as many as their flights fill
            Facilities = new AirportFacilities(spots, [.. gates.Select(g => new GateSpot(Name(g), g.Terminal, its.Contains(g) ? BorderSide.Open : abroad.Contains(g.Terminal) ? BorderSide.Controlled : null, g.Stand == null, g.Ref.Length > 0 ? g.Ref : null) { Land = its.Contains(g) ? second : null })],
                (int)Math.Ceiling(4 + passenger * 1.8), Math.Max(1, (int)Math.Ceiling(passenger / 7.0)), (int)map.Runways.Max(r => r.Length)),
            Usable = stands.Select(s => s.Stand.Id).ToHashSet(StringComparer.Ordinal),
            Map = map,
            Standing = [.. stands.Select(s => (s.Stand.Id, s.Size, Parked(s.Stand, s.Size))), .. (parked?.Places ?? []).Select(p => ("", AircraftCode.A, p))],
        };
    }

    /// <summary>A country and its zone by the first letters of an ICAO code: the areas the game has rules for.</summary>
    private static (string Country, string Zone) Where(string code) => code.Length == 4 && code[0] == 'C' ? ("CA", "America/Toronto") : ("CH", "Europe/Zurich");

    /// <summary>
    /// The stands with a way in and out, none of which stands in the way to another, each with the largest aircraft it is used for. Where
    /// they are in each other's way, the one in the way of most takes a letter smaller (then the remote one, then the larger), and goes
    /// when it has none left. (Stands are mapped with their markings' letter, also where two of the largest never stand side by side.)
    /// </summary>
    private static List<(SiteStand Stand, AircraftCode Size)> Reachable(AirfieldMap map, ParkedAircraft? stay)
    {
        var planner = new RailPlanner(map);
        var all = map.Site.Stands.Where(s => s.Node >= 0 && s.Use != ApronUse.Maintenance && s.Size >= AircraftCode.B)
            .GroupBy(s => s.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var size = all.Select(s => s.Size).ToArray();
        var parked = all.Select((s, i) => Parked(s, size[i])).ToArray();
        // what comes to a stand would touch another there: [who, whom]; two that are never used together
        var blocks = new bool[all.Count, all.Count];
        var never = new bool[all.Count, all.Count];
        var good = new bool[all.Count];
        var ways = new List<(Rail Rail, double From)>[all.Count];
        for (int i = 0; i < all.Count; i++)
        {
            good[i] = Ways(i);
            for (int k = 0; k < all.Count; k++)
                if (k != i && all[i].Excludes?.Contains(all[k].Id) == true) never[i, k] = never[k, i] = true;
        }
        // what stands there for good
        if (stay?.Settle(there => [.. all.Where((_, i) => good[i] && Meets(i, there)).Select(s => s.Id)]) is { Count: > 0 } gone)
            for (int i = 0; i < all.Count; i++) good[i] &= !gone.Contains(all[i].Id);
        for (int i = 0; i < all.Count; i++)
            for (int k = 0; k < all.Count; k++) if (k != i) blocks[i, k] = Meets(i, parked[k]);
        // of two that are never used together the one the terminal has its gate for is
        var served = TerminalPlace.Served(map.Site);
        foreach (int i in Enumerable.Range(0, all.Count).OrderByDescending(i => all[i].Size).ThenBy(i => all[i].Id, StringComparer.Ordinal))
            if (good[i])
                for (int k = 0; k < all.Count; k++) if (never[i, k] && (all[k].Size < all[i].Size || served.Contains(all[i].Id) && !served.Contains(all[k].Id))) good[k] = false;
        while (true)
        {
            int worst = -1, most = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (!good[i]) continue;
                int n = 0;
                for (int k = 0; k < all.Count; k++) if (k != i && good[k]) n += (blocks[k, i] || never[k, i] ? 2 : 0) + (blocks[i, k] || never[i, k] ? 1 : 0);
                if (n == 0) continue;
                n = n * 100 + (all[i].Kind == StandKind.Remote ? 10 : 0) + (int)size[i];
                if (n > most) (most, worst) = (n, i);
            }
            if (worst < 0) break;
            bool alone = Enumerable.Range(0, all.Count).Any(k => good[k] && never[worst, k]);
            if (alone || size[worst] <= AircraftCode.B) { good[worst] = false; continue; }
            size[worst]--;
            parked[worst] = Parked(all[worst], size[worst]);
            if (!Ways(worst)) { good[worst] = false; continue; }
            // a smaller one touches nothing the larger did not
            for (int k = 0; k < all.Count; k++)
            {
                if (k == worst || !good[k]) continue;
                blocks[worst, k] = blocks[worst, k] && Meets(worst, parked[k]);
                blocks[k, worst] = blocks[k, worst] && Meets(k, parked[worst]);
            }
        }
        return [.. all.Select((s, i) => (s, size[i])).Where((_, i) => good[i])];

        // its ways in and out, from the first runway end that has both
        bool Ways(int i)
        {
            var frame = AirFrame.For(size[i]);
            ways[i] = [];
            foreach (var (r, end) in map.Runways.SelectMany((w, k) => new[] { (k, w.A), (k, w.B) }))
            {
                var arrive = planner.Arrivals(frame, r, end, all[i]);
                if (arrive.Count == 0 || planner.Departure(frame, all[i], r, end) is not { } leave) continue;
                foreach (var way in arrive) ways[i].Add((way, way.Vacated));
                ways[i].Add((leave, 0));
                return true;
            }
            return false;
        }

        // whether what comes to a stand touches an aircraft standing somewhere
        bool Meets(int who, Footprint there)
        {
            if (parked[who].Touches(there)) return true;
            foreach (var (rail, from) in ways[who])
                for (double s = from; s < rail.GroundTo;)
                {
                    var p = rail.At(s);
                    var f = new Footprint(rail.Frame, p.X, p.Y, p.Heading, Clearance);
                    if (f.Touches(there)) return true;
                    // as far on as it is from it at least
                    double gap = Math.Sqrt((p.X - there.X) * (p.X - there.X) + (p.Y - there.Y) * (p.Y - there.Y)) - f.Radius - there.Radius;
                    s += Math.Max(2, gap);
                }
            return false;
        }
    }

    private static Footprint Parked(SiteStand s, AircraftCode size)
    {
        var f = AirFrame.For(size);
        double h = RailBuilder.Rad(s.Heading);
        return new Footprint(f, s.At.X - Math.Sin(h) * f.Wheelbase, s.At.Y - Math.Cos(h) * f.Wheelbase, h);
    }
}
