using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// The apron round a stand as squares (#2818): where a vehicle may drive, how far each is from what is in the way, and where it had
/// better not (a taxi lane). In the frame of the aircraft on the stand. Made once a stand; read from any thread.
/// </summary>
public sealed class RampGround
{
    public const float Cell = 0.5f;
    /// <summary>How far round the stand it reaches, m.</summary>
    public const float Reach = 120;
    public const int Side = (int)(2 * Reach / Cell);
    private readonly bool[] _shut = new bool[Side * Side];
    private readonly bool[] _lane = new bool[Side * Side];
    private ushort[]? _far;   // in fifths of a cell

    private static int At(float v) => (int)MathF.Floor((v + Reach) / Cell);
    private static Vector2 Middle(int x, int y) => new((x + 0.5f) * Cell - Reach, (y + 0.5f) * Cell - Reach);

    /// <summary>Nothing of it is open until said so (<see cref="Open"/>), when only the paved apron is.</summary>
    public RampGround(bool open) { if (!open) Array.Fill(_shut, true); }

    public RampGround(RampGround o)
    {
        o._shut.CopyTo(_shut, 0);
        o._lane.CopyTo(_lane, 0);
    }

    /// <summary>The same ground in a frame whose origin lies back: every place gets <paramref name="by"/> added.</summary>
    public RampGround Moved(Vector2 by)
    {
        var g = new RampGround(open: false);
        int dx = (int)MathF.Round(by.X / Cell), dy = (int)MathF.Round(by.Y / Cell);
        int x0 = Math.Max(0, dx), wide = Math.Min(Side, Side + dx) - x0;
        for (int y = Math.Max(0, dy); y < Math.Min(Side, Side + dy) && wide > 0; y++)
        {
            Array.Copy(_shut, (y - dy) * Side + x0 - dx, g._shut, y * Side + x0, wide);
            Array.Copy(_lane, (y - dy) * Side + x0 - dx, g._lane, y * Side + x0, wide);
        }
        return g;
    }

    private void Each(in RampBox b, float grow, bool[] what, bool value)
    {
        float r = b.Reach + grow * 1.5f;
        var wide = new RampBox(b.At, b.Along, b.Half + grow, b.Across + grow);
        for (int y = Math.Max(0, At(b.At.Y - r)); y <= Math.Min(Side - 1, At(b.At.Y + r)); y++)
            for (int x = Math.Max(0, At(b.At.X - r)); x <= Math.Min(Side - 1, At(b.At.X + r)); x++)
                if (wide.Has(Middle(x, y))) what[y * Side + x] = value;
        _far = null;
    }

    public void Shut(in RampBox b, float grow = 0) => Each(b, grow, _shut, true);
    public void Open(in RampBox b) => Each(b, 0, _shut, false);
    public void Lane(in RampBox b) => Each(b, 0, _lane, true);

    /// <summary>A closed outline (its inside), by the rows it crosses.</summary>
    public void Area(IReadOnlyList<Vector2> ring, bool open)
    {
        var cuts = new List<float>();
        for (int y = 0; y < Side; y++)
        {
            float at = Middle(0, y).Y;
            cuts.Clear();
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                if (a.Y > at != b.Y > at) cuts.Add(a.X + (at - a.Y) / (b.Y - a.Y) * (b.X - a.X));
            }
            cuts.Sort();
            for (int i = 0; i + 1 < cuts.Count; i += 2)
                for (int x = Math.Max(0, At(cuts[i] + Cell / 2)); x < Side && Middle(x, y).X < cuts[i + 1]; x++) _shut[y * Side + x] = !open;
        }
        _far = null;
    }

    private ushort[] Far()
    {
        if (_far is { } f) return f;
        f = new ushort[_shut.Length];
        for (int i = 0; i < f.Length; i++) f[i] = _shut[i] ? (ushort)0 : (ushort)60000;
        // two sweeps, 5 a square and 7 a diagonal
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                int i = y * Side + x, v = f[i];
                if (v == 0) continue;
                if (x > 0) v = Math.Min(v, f[i - 1] + 5);
                if (y > 0) v = Math.Min(v, f[i - Side] + 5);
                if (x > 0 && y > 0) v = Math.Min(v, f[i - Side - 1] + 7);
                if (x < Side - 1 && y > 0) v = Math.Min(v, f[i - Side + 1] + 7);
                f[i] = (ushort)v;
            }
        for (int y = Side - 1; y >= 0; y--)
            for (int x = Side - 1; x >= 0; x--)
            {
                int i = y * Side + x, v = f[i];
                if (v == 0) continue;
                if (x < Side - 1) v = Math.Min(v, f[i + 1] + 5);
                if (y < Side - 1) v = Math.Min(v, f[i + Side] + 5);
                if (x < Side - 1 && y < Side - 1) v = Math.Min(v, f[i + Side + 1] + 7);
                if (x > 0 && y < Side - 1) v = Math.Min(v, f[i + Side - 1] + 7);
                f[i] = (ushort)v;
            }
        return _far = f;
    }

    /// <summary>How far it is from a place to the nearest thing in the way, m; 0 in one and off the map.</summary>
    public float Room(Vector2 p)
    {
        int x = At(p.X), y = At(p.Y);
        return x < 0 || y < 0 || x >= Side || y >= Side ? 0 : Far()[y * Side + x] * (Cell / 5);
    }

    public bool IsLane(Vector2 p)
    {
        int x = At(p.X), y = At(p.Y);
        return x >= 0 && y >= 0 && x < Side && y < Side && _lane[y * Side + x];
    }

    /// <summary>Whether a box stands clear, by discs along it.</summary>
    public bool Clear(in RampBox b, float gap)
    {
        int n = Math.Max(1, (int)MathF.Ceiling(b.Half / MathF.Max(0.3f, b.Across)));
        float step = 2 * b.Half / n, r = MathF.Sqrt(b.Across * b.Across + step * step / 4) + gap;
        for (int i = 0; i < n; i++)
            if (Room(b.At + b.Along * (-b.Half + step * (i + 0.5f))) < r) return false;
        return true;
    }

    // ---- how far it is to drive ------------------------------------------------------------------------

    public const int Coarse = Side / 2;
    [ThreadStatic] private static List<int>[]? _ring;

    /// <summary>
    /// How far each square metre is from a place by where a vehicle of a half width can drive, in tenths of a metre (a lane counts
    /// double); <see cref="int.MaxValue"/> where it cannot come from.
    /// </summary>
    /// <param name="into">Filled and given back, for who asks often; null: a new one.</param>
    public int[] From(Vector2 to, float half, int[]? into = null)
    {
        var d = into ?? new int[Coarse * Coarse];
        Array.Fill(d, int.MaxValue);
        // a bucket queue: no step is longer than 28
        var ring = _ring ??= [.. Enumerable.Range(0, 32).Select(_ => new List<int>())];
        var far = Far();
        // as Room says it, in its own steps
        int least = 0;
        while (least < 60000 && least * (Cell / 5) < half) least++;
        int start = IndexOf(to);
        if (start < 0) return d;
        d[start] = 0;
        ring[0].Add(start);
        int waiting = 1;
        for (int at = 0; waiting > 0; at++)
        {
            var now = ring[at % ring.Length];
            for (int k = 0; k < now.Count; k++)
            {
                int i = now[k];
                waiting--;
                if (d[i] != at) continue;
                int x = i % Coarse, y = i / Coarse;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((dx | dy) == 0 || nx < 0 || ny < 0 || nx >= Coarse || ny >= Coarse) continue;
                        int j = ny * Coarse + nx, step = dx == 0 || dy == 0 ? 10 : 14;
                        if (at + step >= d[j]) continue;
                        // the fine square round the middle of this one
                        int fine = (2 * ny + 1) * Side + 2 * nx + 1, n = at + (_lane[fine] ? 2 * step : step);
                        if (n >= d[j] || far[fine] < least && new Vector2(nx + 0.5f - Reach, ny + 0.5f - Reach).DistanceSquaredTo(to) > 100) continue;
                        d[j] = n;
                        ring[n % ring.Length].Add(j);
                        waiting++;
                    }
            }
            now.Clear();
        }
        return d;
    }

    public static int IndexOf(Vector2 p)
    {
        int x = (int)MathF.Floor(p.X + Reach), y = (int)MathF.Floor(p.Y + Reach);
        return x < 0 || y < 0 || x >= Coarse || y >= Coarse ? -1 : y * Coarse + x;
    }
}
