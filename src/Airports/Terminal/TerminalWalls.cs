using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A stretch of wall round a hall: from <see cref="A"/> to <see cref="B"/> with <see cref="Zone"/> on its left, the way
/// <see cref="Out"/> leads to <see cref="Other"/>: another hall, <see cref="Outside"/> the building, or a
/// <see cref="Drop"/> (a mezzanine's edge over the hall below).
/// </summary>
public readonly record struct TerminalWall(int Level, Vector2 A, Vector2 B, int Zone, int Other)
{
    public const int Outside = -1, Drop = -2;
    public float Length => A.DistanceTo(B);
    public Vector2 Along => (B - A).Normalized();
    public Vector2 Out { get { var d = Along; return new Vector2(d.Y, -d.X); } }

    /// <summary>Every wall between a level's halls once, and its outside: what the shell, the partitions and the plan's picture are drawn from.</summary>
    public static List<TerminalWall> Of(TerminalPlan plan, int level)
    {
        var o = new List<TerminalWall>();
        var halls = plan.Zones.Where(z => z.Level == level && z.IsHall).ToList();
        foreach (var z in halls)
            foreach (var p in z.Pieces)
                foreach (var (a, b) in p.Edges())
                {
                    float len = a.DistanceTo(b);
                    if (len < 0.02f) continue;
                    var d = (b - a) / len;
                    var way = new Vector2(d.Y, -d.X);
                    // what of the edge meets other floor: the hall's own (no wall), or a neighbour's (one wall for both)
                    var met = new List<(float T0, float T1, int Zone)>();
                    foreach (var q in halls)
                        foreach (var r in q.Pieces)
                        {
                            if (r == p || r.Max.X < p.Min.X - 0.1f || p.Max.X < r.Min.X - 0.1f || r.Max.Y < p.Min.Y - 0.1f || p.Max.Y < r.Min.Y - 0.1f) continue;
                            foreach (var (s, e) in r.Edges())
                            {
                                float el = s.DistanceTo(e);
                                if (el < 0.02f || d.Dot((e - s) / el) > -0.999f || Math.Abs(d.Cross(s - a)) > 0.03f || Math.Abs(d.Cross(e - a)) > 0.03f) continue;
                                float t0 = Math.Max(0, d.Dot(e - a)), t1 = Math.Min(len, d.Dot(s - a));
                                if (t1 - t0 > 0.01f) met.Add((t0, t1, q.Id));
                            }
                        }
                    met.Sort((x, y) => x.T0.CompareTo(y.T0));
                    float at = 0;
                    foreach (var (t0, t1, other) in met)
                    {
                        Free(at, t0);
                        float from = Math.Max(at, t0);
                        if (t1 <= from) continue;
                        if (other > z.Id) o.Add(new TerminalWall(level, a + d * from, a + d * t1, z.Id, other));
                        at = t1;
                    }
                    Free(at, len);

                    void Free(float t0, float t1)
                    {
                        if (t1 - t0 < 0.05f) return;
                        bool inside = plan.Outline.Contains(a + d * (t0 + t1) / 2 + way * 0.1f);
                        if (!inside) o.Add(new TerminalWall(level, a + d * t0, a + d * t1, z.Id, Outside));
                        else if (plan.Levels[level].Mezzanine) o.Add(new TerminalWall(level, a + d * t0, a + d * t1, z.Id, Drop));
                    }
                }
        return o;
    }
}
