using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// When a geo building was built (#2226, Ontario P6b; docs/notes/tools/geo-eras.md): what a house catalogue picks its
/// look by (a Victorian brick house, a postwar bungalow, a 1970s ranch). Written in <see cref="Building.YearBuilt"/>.
/// <list type="bullet">
/// <item>OSM's <c>start_date</c> where it is tagged (<see cref="ParseStartDate"/>).</item>
/// <item>Otherwise, for a house, estimated from the <b>lot pattern</b> round it (<see cref="Estimate"/>): how many of the
/// houses within <see cref="RadiusM"/> have two storeys, and how big they are. A North American city's eras are laid out
/// in that pattern: streets of two-storey houses before the war, then small bungalows, then the car suburb's big low
/// houses with the garage inside, then two-storey houses again but big ones.</item>
/// </list>
/// Nothing names a place: the same rule reads any town. Other uses keep their tagged year, or 0.
/// </summary>
public static class GeoEras
{
    /// <summary>The neighbourhood a house's lot pattern is read in, metres.</summary>
    public const double RadiusM = 70;

    /// <summary>The year an era's houses are given (the middle of the era as the catalogue reads it).</summary>
    public const ushort Victorian = 1895, Interwar = 1930, Postwar = 1955, CarSuburb = 1975, Recent = 2000;

    /// <summary>The year in OSM's <c>start_date</c> (<c>1890</c>, <c>1890-05-01</c>, <c>~1890</c>, <c>1890s</c>, <c>C19</c>), or 0.</summary>
    public static ushort ParseStartDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        var s = value.Trim().TrimStart('~').Trim();
        if (s.StartsWith("before ", StringComparison.OrdinalIgnoreCase) || s.StartsWith("after ", StringComparison.OrdinalIgnoreCase))
            s = s[(s.IndexOf(' ') + 1)..].Trim();
        // a century: C19 = the 1800s, taken in its middle
        if (s.Length >= 3 && (s[0] == 'C' || s[0] == 'c') && int.TryParse(s.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int c)
            && c is >= 10 and <= 21)
            return (ushort)((c - 1) * 100 + 50);
        if (s.Length >= 4 && int.TryParse(s.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int y) && y is >= 1000 and <= 2100)
            // a decade (1890s) in its middle
            return (ushort)(s.Length >= 5 && s[4] == 's' ? y + 5 : y);
        return 0;
    }

    /// <summary>
    /// What a house's neighbourhood looks like: houses within <see cref="RadiusM"/>, the share of them with two storeys or
    /// more, their median footprint, the detached garages and sheds among them (reported, not used: London's 1970s
    /// suburbs have as many garden sheds as its Victorian lanes).
    /// </summary>
    public readonly record struct Lot(int Houses, double TwoStoreyShare, double MedianHouseM2, int Outbuildings);

    /// <summary>
    /// The era a house's lot pattern says (one of the constants above). Read off London, Ontario against neighbourhoods of
    /// known age (the note's table): the old city's streets are of two-storey houses (a third to two thirds of them), every
    /// later one of bungalows (a tenth); among bungalows the postwar ones are small (a median under 115 m²) and the car
    /// suburb's big (130-180 m², the garage inside). Two-storey streets of big houses are the newest.
    /// </summary>
    public static ushort Estimate(Lot lot)
    {
        if (lot.TwoStoreyShare >= 0.25) return lot.MedianHouseM2 >= 165 ? Recent : Victorian;
        if (lot.MedianHouseM2 < 115) return Postwar;
        return lot.MedianHouseM2 >= 240 ? Recent : CarSuburb;
    }

    /// <summary>
    /// The year of every footprint: its tag where it has one, a house's estimate otherwise, 0 for the rest. Counts what
    /// came from where in <paramref name="tagged"/> and <paramref name="estimated"/>.
    /// </summary>
    public static ushort[] Years(IReadOnlyList<(double Lat, double Lon, BuildingKind Kind, double AreaM2, int Floors, ushort Tagged)> fps,
        out int tagged, out int estimated, Action<int, Lot, ushort>? report = null)
    {
        var years = new ushort[fps.Count];
        // a grid of RadiusM cells over latitude and longitude, metres from the box's first point
        double lat0 = fps.Count > 0 ? fps[0].Lat : 0, mPerLat = 111_320, mPerLon = 111_320 * Math.Cos(lat0 * Math.PI / 180);
        (int, int) Cell(double lat, double lon) => ((int)Math.Floor(lat * mPerLat / RadiusM), (int)Math.Floor(lon * mPerLon / RadiusM));
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < fps.Count; i++)
        {
            var c = Cell(fps[i].Lat, fps[i].Lon);
            if (!grid.TryGetValue(c, out var l)) grid[c] = l = new List<int>();
            l.Add(i);
        }
        int t = 0, e = 0;
        var areas = new List<double>();
        for (int i = 0; i < fps.Count; i++)
        {
            var f = fps[i];
            if (f.Tagged != 0) { years[i] = f.Tagged; t++; continue; }
            if (f.Kind != BuildingKind.House) continue;
            var (cy, cx) = Cell(f.Lat, f.Lon);
            int houses = 0, outs = 0, two = 0;
            areas.Clear();
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!grid.TryGetValue((cy + dy, cx + dx), out var l)) continue;
                    foreach (int j in l)
                    {
                        double my = (fps[j].Lat - f.Lat) * mPerLat, mx = (fps[j].Lon - f.Lon) * mPerLon;
                        if (my * my + mx * mx > RadiusM * RadiusM) continue;
                        if (fps[j].Kind == BuildingKind.House) { houses++; areas.Add(fps[j].AreaM2); if (fps[j].Floors >= 2) two++; }
                        else if (fps[j].Kind is BuildingKind.Garage or BuildingKind.Annex) outs++;
                    }
                }
            areas.Sort();
            var lot = new Lot(houses, two / (double)Math.Max(1, houses), areas.Count > 0 ? areas[areas.Count / 2] : f.AreaM2, outs);
            years[i] = Estimate(lot);
            report?.Invoke(i, lot, years[i]);
            e++;
        }
        tagged = t;
        estimated = e;
        return years;
    }
}
