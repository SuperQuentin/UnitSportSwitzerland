using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

public sealed partial class TerminalPlace
{
    /// <summary>Of a terminal's stands at its walls, the share a second country has where no gate's name says more; and the fewest there must be for it.</summary>
    private const double SectorShare = 0.12;
    private const int SectorLeast = 4;

    /// <summary>
    /// The stands of the second country's sector (#3027), by their ids, in the largest terminal with a street; none where the airport has
    /// no second country. No map says which they are. A sector is an end of the building with gates of its own, so: the gates whose
    /// letter no other gate of the terminal between them and that end has. Without such letters: at the end with the smaller aircraft (a flight
    /// inside a country is short) the outermost stands.
    /// </summary>
    private static HashSet<string> Sector(AirportSite site, List<SiteTerminal> mains, List<SiteStand> stands, Dictionary<string, string> homes, Dictionary<string, string> buses)
    {
        if (SecondCountry.At(site.Code) == null || mains.Count == 0) return [];
        var t = mains.OrderByDescending(m => Math.Abs(Area(m.Outline.Outer))).ThenBy(m => m.Id, StringComparer.Ordinal).First();
        // along the building: between its two corners furthest apart
        var ring = t.Outline.Outer;
        var (a, b) = ring.SelectMany((p, i) => ring.Skip(i + 1).Select(q => (P: p, Q: q))).MaxBy(p => p.P.DistanceTo(p.Q));
        double Along(SitePoint p) => ((p.X - a.X) * (b.X - a.X) + (p.Y - a.Y) * (b.Y - a.Y)) / a.DistanceTo(b);
        var its = stands.Where(s => homes[s.Id] == t.Id).ToList();
        string Gate(SiteStand s) => (buses.TryGetValue(s.Id, out string? bus) ? bus : GateName(site, s)) ?? "";
        double At(SiteStand s) => Along(site.Gates.FirstOrDefault(g => g.Stand == s.Id)?.At ?? s.At);
        var contact = its.Where(Contact).OrderBy(At).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
        if (contact.Count < SectorLeast) return [];

        static string Letters(string gate) => TerminalNames.Split(gate).Letters.Trim();
        var doors = contact.Select(s => (Letters: Letters(Gate(s)), At: At(s)))
            .Concat(site.Gates.Where(g => g.Terminal == t.Id && g.Stand == null && g.Ref.Length > 0).Select(g => (Letters: Letters(g.Ref), At: Along(g.At)))).ToList();
        var letters = contact.Select(s => Letters(Gate(s))).Where(l => l.Length > 0).GroupBy(l => l, StringComparer.Ordinal)
            .Where(g => g.Count() * 2 < contact.Count && (doors.Where(d => d.Letters == g.Key).Max(d => d.At) < doors.Where(d => d.Letters != g.Key).Min(d => d.At)
                || doors.Where(d => d.Letters == g.Key).Min(d => d.At) > doors.Where(d => d.Letters != g.Key).Max(d => d.At)))
            .OrderBy(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
        if (letters != null) return its.Where(s => Letters(Gate(s)) == letters).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);

        int n = Math.Max(1, (int)Math.Round(contact.Count * SectorShare));
        var ends = new[] { contact.Take(n).ToList(), contact.TakeLast(n).ToList() };
        return ends.OrderBy(e => e.Sum(s => Seats(s.Size))).First().Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The stands of the second country's sector, without making a plan; none where the airport has none.</summary>
    public static HashSet<string> Sector(AirportSite site)
    {
        if (SecondCountry.At(site.Code) == null) return [];
        var (known, mains) = Buildings(site);
        if (known.Count == 0) return [];
        var stands = Passengers(site);
        var homes = Homes(site, known, mains, stands);
        return Sector(site, mains, stands, homes, BusGates(site, known, stands, homes));
    }
}
