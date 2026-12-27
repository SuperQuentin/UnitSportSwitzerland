namespace UnitSport.Airports.Terminal;

/// <summary>
/// Sine, cosine, arc tangent and exponential out of sums, products and quotients only. Every machine rounds those the same
/// way, while <see cref="Math"/>'s come from the platform's C library and may differ in the last bit between a Linux server
/// and a Windows client. The planner compares scores made of them: one bit could give two peers two terminals (#2579). Good to
/// a few 1e-15, then rounded to a float. <c>TerminalPlanTests</c> keeps the library's out of the planner.
/// </summary>
public static class PlanMath
{
    private const double HalfPi = Math.PI / 2;

    public static float Sin(float x) => (float)Wave(x, 0);
    public static float Cos(float x) => (float)Wave(x, 1);

    [ThreadStatic] private static (float Angle, float Sin, float Cos) _last;

    /// <summary>Both at once; a floor's cells ask for the same angle one after the other.</summary>
    internal static (float Sin, float Cos) SinCos(float x)
    {
        // (no angle has both 0: that is a thread's first)
        if (_last is var l && l.Angle.Equals(x) && (l.Sin != 0 || l.Cos != 0) && float.IsNegative(l.Angle) == float.IsNegative(x)) return (l.Sin, l.Cos);
        _last = (x, Sin(x), Cos(x));
        return (_last.Sin, _last.Cos);
    }

    private static double Wave(double x, int quarter)
    {
        double turns = Math.Round(x / HalfPi);
        double r = x - turns * HalfPi, r2 = r * r;
        long q = ((long)turns + quarter) & 3;
        // Taylor's series on an eighth of a turn either way; each term is under a third of the one before: one that changes nothing is the last that could
        double sum, term;
        if ((q & 1) == 0)
        {
            sum = term = r;
            for (int n = 2; n <= 18; n += 2) { term *= -r2 / (n * (n + 1)); double was = sum; sum += term; if (sum == was) break; }
        }
        else
        {
            sum = term = 1;
            for (int n = 1; n <= 19; n += 2) { term *= -r2 / (n * (n + 1)); double was = sum; sum += term; if (sum == was) break; }
        }
        return q >= 2 ? -sum : sum;
    }

    /// <summary>The angle of (x, y), as <see cref="Math.Atan2"/>.</summary>
    public static float Atan2(float y, float x)
    {
        double ay = Math.Abs((double)y), ax = Math.Abs((double)x);
        if (ax == 0 && ay == 0) return 0;
        bool steep = ay > ax;
        double t = steep ? ax / ay : ay / ax;
        // to under tan(pi/8), where the series is short
        bool half = t > 0.41421356237309503;
        if (half) t = (t - 1) / (t + 1);
        double t2 = t * t, power = t, a = t;
        for (int n = 3; n <= 45; n += 2) { power *= -t2; double was = a; a += power / n; if (a == was) break; }
        if (half) a += Math.PI / 4;
        if (steep) a = HalfPi - a;
        if (x < 0) a = Math.PI - a;
        return (float)(y < 0 ? -a : a);
    }

    public static float Exp(float x)
    {
        if (x < -100) return 0;
        // halved until small, then squared back
        double r = x / 256.0, term = 1, sum = 1;
        for (int n = 1; n <= 12; n++) { term *= r / n; sum += term; }
        for (int i = 0; i < 8; i++) sum *= sum;
        return (float)sum;
    }
}
