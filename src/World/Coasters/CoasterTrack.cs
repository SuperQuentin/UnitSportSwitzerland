using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Godot;

namespace UnitSport.World.Coasters;

/// <summary>
/// A roller coaster's circuit (#2585, <c>docs/notes/world/coasters.md</c>), closed. The curve is the <b>heartline</b>, the
/// path of the rider's chest; the rails lie <see cref="Heart"/> below it along the rider's up, so the track rolls
/// round the rider. Metres in the layout's own frame (x east, y up from its ground, z south), sampled every
/// <see cref="Step"/> m of heartline off a smooth closed cubic through the layout's points. Pure: every peer builds the same.
/// </summary>
public sealed class CoasterTrack
{
    /// <summary>The spacing of the samples, m.</summary>
    public const double Step = 0.25;

    /// <summary>From the rails' centre up to the heartline, m.</summary>
    public float Heart { get; }

    /// <summary>The heartline's length, m. Every distance along the ride is on it.</summary>
    public double Length { get; }

    /// <summary>The rails' own length, m: what a coaster's published length measures.</summary>
    public double RailLength { get; }

    private readonly Vector3[] _at, _forward, _up, _curve;
    private readonly double _step;

    public int Samples => _at.Length;

    /// <summary>A place on the circuit: the heartline point, the way forward, the rider's up, and the curvature (toward the bend's centre, 1/m).</summary>
    public readonly record struct Frame(Vector3 At, Vector3 Forward, Vector3 Up, Vector3 Curve)
    {
        public Vector3 Right => Forward.Cross(Up);

        /// <summary>The basis of what rides here: −Z forward, Y the rider's up.</summary>
        public Basis Basis => new(Right, Up, -Forward);
    }

    /// <param name="points">The heartline's points in order, closed (the first is not repeated).</param>
    /// <param name="ups">The rider's up at each, roughly across the way forward.</param>
    public CoasterTrack(IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> ups, float heart)
    {
        if (points.Count < 8 || points.Count != ups.Count) throw new ArgumentException("a circuit needs eight points or more, and an up for each");
        Heart = heart;
        int n = points.Count;
        var p = new double[3][];
        var m = new double[3][];
        for (int a = 0; a < 3; a++)
        {
            p[a] = new double[n];
            for (int i = 0; i < n; i++) p[a][i] = points[i][a];
            m[a] = SecondDerivatives(p[a]);
        }
        // the arc length by fine chords, then samples evenly spaced along it
        const int Fine = 64;
        var at = new double[n * Fine + 1];
        Vector3 last = default;
        for (int k = 0; k <= n * Fine; k++)
        {
            var here = Point(p, m, n, (double)k / Fine);
            if (k > 0) at[k] = at[k - 1] + (here - last).Length();
            last = here;
        }
        Length = at[^1];
        int count = (int)Math.Round(Length / Step);
        _step = Length / count;
        (_at, _forward, _up, _curve) = (new Vector3[count], new Vector3[count], new Vector3[count], new Vector3[count]);
        int j = 0;
        for (int i = 0; i < count; i++)
        {
            double want = i * _step;
            while (at[j + 1] < want) j++;
            double u = (j + (want - at[j]) / Math.Max(1e-9, at[j + 1] - at[j])) / Fine;
            _at[i] = Point(p, m, n, u);
            var (d1, d2) = Derivatives(p, m, n, u);
            float speed2 = d1.LengthSquared();
            _forward[i] = d1 / Mathf.Sqrt(speed2);
            _curve[i] = (d2 - _forward[i] * d2.Dot(_forward[i])) / speed2;
            int cell = (int)u % n;
            float t = (float)(u - Math.Floor(u));
            var up = Smooth(ups[(cell + n - 1) % n], ups[cell], ups[(cell + 1) % n], ups[(cell + 2) % n], t);
            _up[i] = (up - _forward[i] * up.Dot(_forward[i])).Normalized();
        }
        for (int i = 0; i < count; i++) RailLength += (Rail(i + 1) - Rail(i)).Length();
    }

    private Vector3 Rail(int i) => _at[i % _at.Length] - _up[i % _at.Length] * Heart;

    /// <summary>A distance brought into the circuit, 0 to <see cref="Length"/>.</summary>
    public double Wrap(double s) => (s %= Length) < 0 ? s + Length : s;

    public Frame At(double s)
    {
        double k = Wrap(s) / _step;
        int i = (int)k % _at.Length, j = (i + 1) % _at.Length;
        float t = (float)(k - Math.Floor(k));
        var forward = _forward[i].Lerp(_forward[j], t).Normalized();
        var up = _up[i].Lerp(_up[j], t);
        up = (up - forward * up.Dot(forward)).Normalized();
        return new Frame(_at[i].Lerp(_at[j], t), forward, up, _curve[i].Lerp(_curve[j], t));
    }

    /// <summary>The middle between the rails at a distance along the ride.</summary>
    public Vector3 RailAt(double s) => At(s) is var f ? f.At - f.Up * Heart : default;

    /// <summary>
    /// How fast the track rolls about the heartline, radians per metre: the turn of the rider's up that the bend of
    /// the path does not explain.
    /// </summary>
    public double RollPerMetre(double s)
    {
        var (a, b) = (At(s - 0.5), At(s + 0.5));
        var mid = At(s);
        return (b.Up - a.Up).Dot(mid.Right);
    }

    // ---- the closed cubic -------------------------------------------------------------------------------

    /// <summary>The second derivatives of the closed cubic spline through evenly numbered values (a cyclic tridiagonal system).</summary>
    private static double[] SecondDerivatives(double[] y)
    {
        // m[i-1] + 4 m[i] + m[i+1] = 6 (y[i-1] - 2 y[i] + y[i+1]), solved by Sherman-Morrison
        int n = y.Length;
        var r = new double[n];
        var u = new double[n];
        for (int i = 0; i < n; i++) r[i] = 6 * (y[(i + n - 1) % n] - 2 * y[i] + y[(i + 1) % n]);
        const double Gamma = -4;
        u[0] = Gamma;
        u[n - 1] = 1;
        double[] Solve(double[] d)
        {
            var c = new double[n];
            var x = new double[n];
            double Diagonal(int i) => i == 0 ? 4 - Gamma : i == n - 1 ? 4 - 1 / Gamma : 4;
            double b = Diagonal(0);
            x[0] = d[0] / b;
            for (int i = 1; i < n; i++)
            {
                c[i] = 1 / b;
                b = Diagonal(i) - c[i];
                x[i] = (d[i] - x[i - 1]) / b;
            }
            for (int i = n - 2; i >= 0; i--) x[i] -= c[i + 1] * x[i + 1];
            return x;
        }
        var a = Solve(r);
        var z = Solve(u);
        double f = (a[0] + a[n - 1] / Gamma) / (1 + z[0] + z[n - 1] / Gamma);
        for (int i = 0; i < n; i++) a[i] -= f * z[i];
        return a;
    }

    private static Vector3 Point(double[][] p, double[][] m, int n, double u)
    {
        int i = (int)u, a = i % n, b = (i + 1) % n;
        double t = u - i, s = 1 - t;
        double Axis(int k) => s * p[k][a] + t * p[k][b] + ((s * s * s - s) * m[k][a] + (t * t * t - t) * m[k][b]) / 6;
        return new Vector3((float)Axis(0), (float)Axis(1), (float)Axis(2));
    }

    private static (Vector3 First, Vector3 Second) Derivatives(double[][] p, double[][] m, int n, double u)
    {
        int i = (int)u, a = i % n, b = (i + 1) % n;
        double t = u - i, s = 1 - t;
        double D1(int k) => p[k][b] - p[k][a] + ((3 * t * t - 1) * m[k][b] - (3 * s * s - 1) * m[k][a]) / 6;
        double D2(int k) => s * m[k][a] + t * m[k][b];
        return (new Vector3((float)D1(0), (float)D1(1), (float)D1(2)), new Vector3((float)D2(0), (float)D2(1), (float)D2(2)));
    }

    private static Vector3 Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t) => b.CubicInterpolate(c, a, d, t);

    // ---- reading ----------------------------------------------------------------------------------------

    /// <summary>
    /// Reads a layout in the columns of NoLimits 2's spline CSV (tab separated: No., Pos, Front, Left, Up, three axes
    /// each; y up). Only the position and the up are used. Lines that start with # are remarks.
    /// </summary>
    public static CoasterTrack Read(TextReader reader, float heart)
    {
        var points = new List<Vector3>();
        var ups = new List<Vector3>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var c = line.Split('\t');
            if (c.Length < 13 || !int.TryParse(c[0].Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;
            float F(int i) => float.Parse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture);
            points.Add(new Vector3(F(1), F(2), F(3)));
            ups.Add(new Vector3(F(10), F(11), F(12)));
        }
        return new CoasterTrack(points, ups, heart);
    }
}
