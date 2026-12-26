using System;

namespace UnitSport.Styles;

// The rule alone, without the engine: unit tested (RealGroundTests).
public static partial class RockRegions
{
    // longitude, latitude, from the west: crystalline rock lies south of it. Read off the general shape of the
    // Helvetic nappes' southern edge, good to a few kilometres
    private static readonly (double Lon, double Lat)[] Edge =
    [
        (5.8, 45.30), (6.60, 45.75), (6.85, 45.97), (7.05, 46.13), (7.30, 46.25), (7.63, 46.36), (7.75, 46.43), (7.98, 46.55),
        (8.10, 46.62), (8.35, 46.72), (8.65, 46.80), (8.90, 46.79), (9.30, 46.85), (9.55, 46.93), (9.90, 47.00), (10.8, 47.05),
    ];

    // limestone islands south of it: longitude, latitude, radius in km (the Engadine Dolomites, the Generoso, the Bergün Stöcke)
    private static readonly (double Lon, double Lat, double Km)[] Islands =
        [(10.30, 46.72, 13), (9.03, 45.92, 9), (9.72, 46.66, 6)];

    /// <summary>0 limestone to 1 gneiss at a place in or near Switzerland, over a few kilometres where they meet.</summary>
    public static double Gneiss(double lon, double lat)
    {
        double edge = Edge[^1].Lat;
        for (int i = 1; i < Edge.Length; i++)
        {
            if (lon > Edge[i].Lon) continue;
            var (a, b) = (Edge[i - 1], Edge[i]);
            edge = a.Lat + (b.Lat - a.Lat) * Math.Clamp((lon - a.Lon) / (b.Lon - a.Lon), 0, 1);
            break;
        }
        double gneiss = Math.Clamp(0.5 + (edge - lat) * 111.0 / 5.0, 0, 1);
        foreach (var (x, y, km) in Islands)
        {
            double dx = (lon - x) * 76.5, dy = (lat - y) * 111.0;
            gneiss = Math.Min(gneiss, Math.Clamp((Math.Sqrt(dx * dx + dy * dy) - km) / 4.0 + 0.5, 0, 1));
        }
        return gneiss;
    }
}
