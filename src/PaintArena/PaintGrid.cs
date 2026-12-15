using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// The paint of an arena: one byte per 0.25 m cell of every panel, packed into one atlas that is also the texture
/// the shader reads (docs/notes/combat/paint-arena.md). <see cref="Apply"/> decides cells with integer
/// arithmetic in millimetres only (no float, no trigonometry, no System.Random), so the same splats in the same
/// order give the same bytes on every machine. Pure: no engine object is touched, tier 0 tests it.
/// </summary>
public sealed class PaintGrid
{
    /// <summary>A cell's side in metres.</summary>
    public const float Cell = 0.25f;

    private const int CellMm = 250;
    /// <summary>Empty cells around every panel in the atlas, so a neighbour can never be read as its paint.</summary>
    private const int Gutter = 1;
    private const int AtlasWidth = 256;
    /// <summary>A splat centre this far (mm) behind a panel's plane still counts as in front of it (a centre ON the surface).</summary>
    private const int FrontSlackMm = 30;
    private const int Lobes = 9, Droplets = 4, Discs = 1 + Lobes + Droplets;
    private const int MaxRadiusCm = 2000;

    private struct Rt
    {
        public int Ox, Oy, Oz;
        public int Ux, Uy, Uz, Vx, Vy, Vz;   // the panel's two extents, mm
        public int Cu, Cv;
        public int AxU, AxV;                  // the axis (0 x, 1 y, 2 z) each extent runs along
        public int StepU, StepV;              // signed mm per cell along those axes
        public int CellX, CellY;
        public long Nx, Ny, Nz, NLen;         // Ue x Ve, and its length
        public bool Paintable, Scoring;
    }

    private readonly Rt[] _rt;
    private readonly PaintPanel[] _panels;
    private readonly Vector3[] _unitNormal;
    private readonly int[] _scoring = new int[3];   // per team (0 = unpainted) over scoring cells

    public IReadOnlyList<PaintPanel> Panels => _panels;
    /// <summary>The atlas: <see cref="Width"/> x <see cref="Height"/> bytes, a <see cref="PaintTeam"/> each.</summary>
    public byte[] Cells { get; }
    public int Width { get; }
    public int Height { get; }
    public int ScoringCells { get; }
    /// <summary>Bumped whenever a cell changed: what a texture upload watches.</summary>
    public int Version { get; private set; }

    public PaintGrid(IReadOnlyList<PaintPanel> panels)
    {
        int n = panels.Count;
        _rt = new Rt[n];
        _panels = new PaintPanel[n];
        _unitNormal = new Vector3[n];
        for (int i = 0; i < n; i++) _rt[i] = Prepare(panels[i], i);

        // shelf packing: tallest first, a shelf at a time; the order is a function of the sizes alone
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            int c = _rt[b].Cv.CompareTo(_rt[a].Cv);
            return c != 0 ? c : a.CompareTo(b);
        });
        int x = 0, y = 0, shelf = 0;
        foreach (int i in order)
        {
            int w = _rt[i].Cu + 2 * Gutter, h = _rt[i].Cv + 2 * Gutter;
            if (x + w > AtlasWidth) { y += shelf; x = 0; shelf = 0; }
            _rt[i].CellX = x + Gutter;
            _rt[i].CellY = y + Gutter;
            x += w;
            shelf = Math.Max(shelf, h);
        }
        Width = AtlasWidth;
        Height = y + shelf;
        Cells = new byte[Width * Height];

        for (int i = 0; i < n; i++)
        {
            _panels[i] = panels[i].Placed(_rt[i].CellX, _rt[i].CellY);
            _unitNormal[i] = panels[i].Normal.Normalized();
            if (_rt[i].Paintable && _rt[i].Scoring) ScoringCells += _rt[i].Cu * _rt[i].Cv;
        }
        _scoring[0] = ScoringCells;
    }

    private static Rt Prepare(PaintPanel p, int index)
    {
        static int Mm(float m) => (int)MathF.Round(m * 1000f);
        static void Axis(Vector3 v, string what, int index, out int x, out int y, out int z)
        {
            (x, y, z) = ((int)MathF.Round(v.X), (int)MathF.Round(v.Y), (int)MathF.Round(v.Z));
            if (Math.Abs(x) + Math.Abs(y) + Math.Abs(z) != 1 || MathF.Abs(v.X - x) + MathF.Abs(v.Y - y) + MathF.Abs(v.Z - z) > 1e-3f)
                throw new ArgumentException($"panel {index}: {what} is not along an axis");
        }
        var r = new Rt { Paintable = p.Paintable, Scoring = p.Scoring, Cu = p.CellsU, Cv = p.CellsV };
        int su = Mm(p.SizeU), sv = Mm(p.SizeV);
        if (su != r.Cu * CellMm || sv != r.Cv * CellMm || r.Cu < 1 || r.Cv < 1)
            throw new ArgumentException($"panel {index}: sizes {p.SizeU} x {p.SizeV} are not whole cells");
        (r.Ox, r.Oy, r.Oz) = (Mm(p.Origin.X), Mm(p.Origin.Y), Mm(p.Origin.Z));
        Axis(p.U, "U", index, out int ax, out int ay, out int az);
        (r.Ux, r.Uy, r.Uz) = (ax * su, ay * su, az * su);
        if (p.IsRamp)
        {
            // V tilts: its horizontal part names the run's axis, the rise is the height gained
            var h = new Vector3(p.V.X, 0, p.V.Z);
            var run = MathF.Abs(h.X) >= MathF.Abs(h.Z) ? new Vector3(MathF.Sign(h.X), 0, 0) : new Vector3(0, 0, MathF.Sign(h.Z));
            Axis(run, "V's run", index, out int hx, out _, out int hz);
            (r.Vx, r.Vy, r.Vz) = (hx * sv, Mm(p.Rise), hz * sv);
        }
        else
        {
            Axis(p.V, "V", index, out int bx, out int by, out int bz);
            (r.Vx, r.Vy, r.Vz) = (bx * sv, by * sv, bz * sv);
        }
        r.AxU = Math.Abs(ax) == 1 ? 0 : Math.Abs(ay) == 1 ? 1 : 2;
        r.StepU = (ax + ay + az) * CellMm;
        int vx = Math.Sign(r.Vx), vz = Math.Sign(r.Vz), vy = p.IsRamp ? 0 : Math.Sign(r.Vy);
        r.AxV = vx != 0 ? 0 : vz != 0 ? 2 : 1;
        r.StepV = (vx + vy + vz) * CellMm;
        r.Nx = (long)r.Uy * r.Vz - (long)r.Uz * r.Vy;
        r.Ny = (long)r.Uz * r.Vx - (long)r.Ux * r.Vz;
        r.Nz = (long)r.Ux * r.Vy - (long)r.Uy * r.Vx;
        r.NLen = ISqrt(r.Nx * r.Nx + r.Ny * r.Ny + r.Nz * r.Nz);
        var n = p.Normal;
        if (r.NLen == 0 || n.X * r.Nx + n.Y * r.Ny + n.Z * r.Nz <= 0)
            throw new ArgumentException($"panel {index}: U x V disagrees with its extents");
        return r;
    }

    public int Count(PaintTeam team) => _scoring[(int)team];

    /// <summary>Recounts the scoring cells from the atlas (what the incremental counters must equal): for tests.</summary>
    public int Recount(PaintTeam team)
    {
        int total = 0;
        for (int p = 0; p < _rt.Length; p++)
        {
            ref readonly var r = ref _rt[p];
            if (!r.Paintable || !r.Scoring) continue;
            for (int j = 0; j < r.Cv; j++)
                for (int i = 0; i < r.Cu; i++)
                    if (Cells[(r.CellY + j) * Width + r.CellX + i] == (byte)team) total++;
        }
        return total;
    }

    public void Clear()
    {
        Array.Clear(Cells);
        Array.Clear(_scoring);
        _scoring[0] = ScoringCells;
        Version++;
    }

    /// <summary>FNV-1a over the atlas: what two peers compare to know they hold the same paint.</summary>
    public uint Checksum()
    {
        uint h = 2166136261u;
        foreach (byte b in Cells) h = (h ^ b) * 16777619u;
        return h;
    }

    /// <summary>The paint at (<paramref name="u"/>, <paramref name="v"/>) metres on a panel; None outside it.</summary>
    public PaintTeam At(int panel, float u, float v)
    {
        if ((uint)panel >= (uint)_rt.Length) return PaintTeam.None;
        ref readonly var r = ref _rt[panel];
        int i = (int)MathF.Floor(u / Cell), j = (int)MathF.Floor(v / Cell);
        if ((uint)i >= (uint)r.Cu || (uint)j >= (uint)r.Cv) return PaintTeam.None;
        return (PaintTeam)Cells[(r.CellY + j) * Width + r.CellX + i];
    }

    /// <summary>
    /// The paint on the surface at <paramref name="local"/>: the nearest panel within <paramref name="maxDistance"/> whose
    /// normal is within 60 degrees of <paramref name="normal"/> (up for feet, the wall's own normal for a wall) and
    /// that the point lies over. Floats: a read for the player's own tick, never a decision the paint depends on.
    /// </summary>
    public PaintTeam Near(Vector3 local, Vector3 normal, float maxDistance, out int panel)
    {
        panel = -1;
        float best = maxDistance;
        PaintTeam found = PaintTeam.None;
        for (int p = 0; p < _panels.Length; p++)
        {
            if (_unitNormal[p].Dot(normal) < 0.5f) continue;
            ref readonly var pp = ref _panels[p];
            float dist = MathF.Abs(pp.Project(local, out float u, out float v));
            if (dist >= best || u < 0 || v < 0 || u >= pp.SizeU || v >= pp.SizeV) continue;
            best = dist;
            panel = p;
            found = At(p, u, v);
        }
        return found;
    }

    /// <summary>
    /// Paints every paintable cell of the panels facing the splat's centre that lies in its sphere and in its outline:
    /// a core disc that is always filled, plus seeded lobes and droplets. Returns the cells that became
    /// <c>s.Team</c> (new or taken from the other team); their atlas indices are added to <paramref name="changed"/>.
    /// Allocates nothing (the outline lives on the stack).
    /// </summary>
    public int Apply(in Splat s, List<int>? changed = null)
    {
        if (s.Team == PaintTeam.None || s.Radius <= 0) return 0;
        int radiusCm = Math.Min(s.Radius, MaxRadiusCm);
        int cx = s.X * 10, cy = s.Y * 10, cz = s.Z * 10, rad = radiusCm * 10;
        long r2 = (long)rad * rad;

        Span<int> disc = stackalloc int[Discs * 4];   // x, y, z, radius^2 of each disc
        BuildOutline(disc, cx, cy, cz, rad, s.Seed);
        long core2 = disc[3];

        byte team = (byte)s.Team;
        int gained = 0;
        for (int p = 0; p < _rt.Length; p++)
        {
            ref readonly var r = ref _rt[p];
            if (!r.Paintable) continue;
            // the centre must be on the panel's front side (a little slack: a centre on the surface counts)
            long side = (long)(cx - r.Ox) * r.Nx + (long)(cy - r.Oy) * r.Ny + (long)(cz - r.Oz) * r.Nz;
            if (side < -(long)FrontSlackMm * r.NLen || side > (long)rad * r.NLen) continue;

            Range(r.Ox, r.Oy, r.Oz, r.AxU, r.StepU, r.Cu, cx, cy, cz, rad, out int i0, out int i1);
            Range(r.Ox, r.Oy, r.Oz, r.AxV, r.StepV, r.Cv, cx, cy, cz, rad, out int j0, out int j1);
            for (int j = j0; j <= j1; j++)
            {
                int vx = (2 * j + 1) * r.Vx / (2 * r.Cv), vy = (2 * j + 1) * r.Vy / (2 * r.Cv), vz = (2 * j + 1) * r.Vz / (2 * r.Cv);
                int row = (r.CellY + j) * Width + r.CellX;
                for (int i = i0; i <= i1; i++)
                {
                    int ux = (2 * i + 1) * r.Ux / (2 * r.Cu), uy = (2 * i + 1) * r.Uy / (2 * r.Cu), uz = (2 * i + 1) * r.Uz / (2 * r.Cu);
                    long dx = r.Ox + ux + vx - cx, dy = r.Oy + uy + vy - cy, dz = r.Oz + uz + vz - cz;
                    long d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 > r2) continue;
                    bool hit = d2 <= core2;
                    if (!hit)
                    {
                        // outside the core: any lobe or droplet disc, each measured from its own centre
                        for (int k = 1; k < Discs && !hit; k++)
                        {
                            long ex = r.Ox + ux + vx - disc[k * 4], ey = r.Oy + uy + vy - disc[k * 4 + 1], ez = r.Oz + uz + vz - disc[k * 4 + 2];
                            hit = ex * ex + ey * ey + ez * ez <= disc[k * 4 + 3];
                        }
                        if (!hit) continue;
                    }
                    int idx = row + i;
                    byte old = Cells[idx];
                    if (old == team) continue;
                    Cells[idx] = team;
                    if (r.Scoring) { _scoring[old]--; _scoring[team]++; }
                    gained++;
                    changed?.Add(idx);
                }
            }
        }
        if (gained > 0) Version++;
        return gained;
    }

    /// <summary>The cell indices along <paramref name="axis"/> whose centre lies within <paramref name="rad"/> of the splat's centre.</summary>
    private static void Range(int ox, int oy, int oz, int axis, int step, int count, int cx, int cy, int cz, int rad, out int lo, out int hi)
    {
        long o = axis == 0 ? ox : axis == 1 ? oy : oz, c = axis == 0 ? cx : axis == 1 ? cy : cz;
        long half = step / 2;
        if (step > 0)
        {
            lo = (int)CeilDiv(c - rad - o - half, step);
            hi = (int)FloorDiv(c + rad - o - half, step);
        }
        else
        {
            long a = -step;
            lo = (int)CeilDiv(o - a / 2 - c - rad, a);
            hi = (int)FloorDiv(o - a / 2 - c + rad, a);
        }
        lo = Math.Max(lo, 0);
        hi = Math.Min(hi, count - 1);
    }

    private static long FloorDiv(long a, long b) => a / b - ((a % b != 0 && (a < 0) != (b < 0)) ? 1 : 0);
    private static long CeilDiv(long a, long b) => -FloorDiv(-a, b);

    /// <summary>
    /// The outline: disc 0 is the core, then <see cref="Lobes"/> big discs round it and <see cref="Droplets"/> small
    /// ones near the rim, all placed by an integer hash of the seed.
    /// </summary>
    private static void BuildOutline(Span<int> disc, int cx, int cy, int cz, int rad, ushort seed)
    {
        int core = Math.Max(rad * 60 / 100, Math.Min(rad, 180));
        disc[0] = cx; disc[1] = cy; disc[2] = cz; disc[3] = core * core;
        for (int k = 0; k < Lobes + Droplets; k++)
        {
            uint h1 = Hash(seed, k * 2), h2 = Hash(seed, k * 2 + 1);
            int ax = (int)(h1 & 0x7FF) - 1024, ay = (int)((h1 >> 11) & 0x7FF) - 1024, az = (int)(h2 & 0x7FF) - 1024;
            int len = (int)ISqrt((long)ax * ax + (long)ay * ay + (long)az * az);
            if (len == 0) { ax = 1024; len = 1024; }
            int off, rd;
            if (k < Lobes)
            {
                off = rad * (52 + (int)((h2 >> 11) & 15)) / 100;
                rd = Math.Min(rad * (26 + (int)((h2 >> 15) & 15)) / 100, rad - off);
            }
            else
            {
                off = rad * (78 + (int)((h2 >> 11) & 15)) / 100;
                rd = Math.Max(rad * 7 / 100, 140);
            }
            int d = (1 + k) * 4;
            disc[d] = cx + ax * off / len;
            disc[d + 1] = cy + ay * off / len;
            disc[d + 2] = cz + az * off / len;
            disc[d + 3] = rd * rd;
        }
    }

    /// <summary>The murmur3 finaliser of (seed, k): a stable 32-bit hash, whatever the machine.</summary>
    private static uint Hash(ushort seed, int k)
    {
        uint x = (uint)seed * 0x9E3779B1u + (uint)k * 0x85EBCA6Bu + 0x27D4EB2Fu;
        x ^= x >> 16; x *= 0x85EBCA6Bu;
        x ^= x >> 13; x *= 0xC2B2AE35u;
        x ^= x >> 16;
        return x;
    }

    /// <summary>The integer square root, floor: the double only seeds it and the loops make it exact.</summary>
    internal static long ISqrt(long v)
    {
        if (v <= 0) return 0;
        long r = (long)Math.Sqrt(v);
        while (r * r > v) r--;
        while ((r + 1) * (r + 1) <= v) r++;
        return r;
    }
}
