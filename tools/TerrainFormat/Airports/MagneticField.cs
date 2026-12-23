namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The compass's error from true north, for naming runways that have no name (#2580): designators are magnetic, plans are true.
/// The IGRF-13 main field of 2020 to degree 4 (IAGA, public), within about 2° away from the poles: enough for tens of degrees,
/// not for navigation.
/// </summary>
public static class MagneticField
{
    // g(n,m), h(n,m) in nT, by n then m
    private static readonly double[][] G =
    [
        [], [-29404.8, -1450.9], [-2499.6, 2982.0, 1677.0], [1363.2, -2381.2, 1236.2, 525.7], [903.0, 809.5, 86.3, -309.4, 48.0],
    ];
    private static readonly double[][] H =
    [
        [], [0, 4652.5], [0, -2991.6, -734.6], [0, -82.1, 241.9, -543.4], [0, 281.9, -158.4, 199.7, -349.7],
    ];

    /// <summary>Degrees from true north to magnetic north, east positive.</summary>
    public static double Declination(double latDeg, double lonDeg)
    {
        double colat = (90 - latDeg) * Math.PI / 180, lon = lonDeg * Math.PI / 180;
        double c = Math.Cos(colat), s = Math.Max(1e-6, Math.Sin(colat));
        const int N = 4;
        // Schmidt semi-normalised Legendre functions and their derivatives over the colatitude
        var p = new double[N + 1, N + 1];
        var dp = new double[N + 1, N + 1];
        p[0, 0] = 1;
        for (int n = 1; n <= N; n++)
            for (int m = 0; m <= n; m++)
            {
                if (n == m)
                {
                    double k = n == 1 ? 1 : Math.Sqrt((2.0 * n - 1) / (2.0 * n));
                    p[n, m] = k * s * p[n - 1, m - 1];
                    dp[n, m] = k * (s * dp[n - 1, m - 1] + c * p[n - 1, m - 1]);
                    continue;
                }
                double a = (2.0 * n - 1) / Math.Sqrt(n * n - m * m);
                double b = n - 1 > m ? Math.Sqrt(((n - 1.0) * (n - 1) - m * m) / (n * n - m * m)) : 0;
                double p2 = n >= 2 ? p[n - 2, m] : 0, dp2 = n >= 2 ? dp[n - 2, m] : 0;
                p[n, m] = a * c * p[n - 1, m] - b * p2;
                dp[n, m] = a * (c * dp[n - 1, m] - s * p[n - 1, m]) - b * dp2;
            }
        double north = 0, east = 0;
        for (int n = 1; n <= N; n++)
            for (int m = 0; m <= n; m++)
            {
                double cm = Math.Cos(m * lon), sm = Math.Sin(m * lon);
                north += (G[n][m] * cm + H[n][m] * sm) * dp[n, m];
                east += m * (G[n][m] * sm - H[n][m] * cm) * p[n, m] / s;
            }
        return Math.Atan2(east, north) * 180 / Math.PI;
    }
}
