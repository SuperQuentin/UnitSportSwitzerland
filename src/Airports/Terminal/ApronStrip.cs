using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The strip between a terminal's wall and an apron that is mapped a few metres short of it (#2901): apron too. Looking straight out
/// from the wall there is an apron within <see cref="Widest"/>, and nothing in between. In the terminal's own frame
/// (<see cref="TerminalPlace.Frame"/>). All else stays what it is: the street's side, the ground beside an apron's end, a wider
/// green, a car park, a green the apron is mapped round.
/// </summary>
public sealed class ApronStrip
{
    /// <summary>An apron this near to a wall was meant to reach it, metres.</summary>
    public const float Widest = 8;
    /// <summary>Paved this far under the floor too: more than the ground's points are apart, or its colour goes over into grass at the wall.</summary>
    public const float Past = TerminalApron.Low;

    private readonly Region _outline;
    private readonly List<Region> _aprons, _not;
    private readonly (Vector2 A, Vector2 B)[] _walls, _stop, _edges;
    private readonly Vector2 _min, _max;

    private ApronStrip(Region outline, List<Region> aprons, List<Region> not, List<Region> beside)
    {
        (_outline, _aprons, _not) = (outline, aprons, not);
        var by = new Vector2(Widest, Widest);
        (_min, _max) = (outline.Min - by, outline.Max + by);
        _walls = [.. outline.Edges().Where(e => e.A.DistanceSquaredTo(e.B) > 1e-4f)];
        _stop = [.. _walls, .. beside.SelectMany(b => b.Edges())];
        _edges = [.. aprons.SelectMany(a => a.Edges()).Where(e => Math.Min(e.A.X, e.B.X) < _max.X && Math.Max(e.A.X, e.B.X) > _min.X && Math.Min(e.A.Y, e.B.Y) < _max.Y && Math.Max(e.A.Y, e.B.Y) > _min.Y)];
    }

    /// <summary>A terminal's, null when no apron is near it or the field has no paved runway: its aprons are gravel or grass. <paramref name="at"/>: a point of the airport's plan in the terminal's frame.</summary>
    public static ApronStrip? Of(AirportSite site, SiteTerminal terminal, Region outline, Func<SitePoint, Vector2> at)
    {
        if (!site.Runways.Any(r => r.Surface == SiteSurface.Paved)) return null;
        Region Read(SiteArea a) => new(a.Outer.Select(at).ToList(), a.Holes.Where(h => h.Count >= 3).Select(h => (IReadOnlyList<Vector2>)h.Select(at).ToList()));
        bool Near(Region r) => r.Min.X < outline.Max.X + Widest && outline.Min.X < r.Max.X + Widest && r.Min.Y < outline.Max.Y + Widest && outline.Min.Y < r.Max.Y + Widest;
        List<Region> Those(IEnumerable<SiteArea> areas) => areas.Where(a => a.Outer.Count >= 3).Select(Read).Where(Near).ToList();
        var aprons = Those(site.Aprons.Select(a => a.Area));
        if (aprons.Count == 0) return null;
        // a hole in an apron is a green or a building of its own, unless it is where this terminal stands
        var not = aprons.SelectMany(a => a.Holes).Select(h => new Region(h)).Where(h => !outline.Outer.Any(h.Contains)).Concat(Those(site.Landside.CarParks.Select(c => c.Area))).ToList();
        return new ApronStrip(outline, aprons, not, Those(site.Terminals.Where(t => t != terminal).Select(t => t.Outline)));
    }

    /// <summary>Whether the ground at a point is paved as the apron is.</summary>
    public bool Paved(Vector2 p)
    {
        if (p.X < _min.X || p.Y < _min.Y || p.X > _max.X || p.Y > _max.Y) return false;
        bool under = _outline.Contains(p), apron = false;
        if (!under)
        {
            foreach (var n in _not) if (n.Contains(p)) return false;
            foreach (var a in _aprons) if (a.Contains(p)) { apron = true; break; }
        }
        float reach = under ? Past : Widest;
        foreach (var (a, b) in _walls)
        {
            // straight out from the wall, or round its corner from there
            float u = Math.Clamp((p - a).Dot(b - a) / (b - a).LengthSquared(), 0, 1);
            var foot = a.Lerp(b, u);
            float off = p.DistanceTo(foot);
            if (off > reach) continue;
            if (off < 0.05f || under)
            {
                var o = new Vector2(b.Y - a.Y, a.X - b.X).Normalized();
                if (_outline.Contains(foot + o * 0.02f)) o = -o;
                if (Meets(foot, o) is not null) return true;
                continue;
            }
            if (Meets(foot, (p - foot) / off) is { } gap && (apron || off <= gap)) return true;
        }
        return false;
    }

    /// <summary>How far out from a wall an apron begins, null when there is none within <see cref="Widest"/> or a wall comes first.</summary>
    private float? Meets(Vector2 wall, Vector2 o)
    {
        // (from a hand's breadth outside: the wall itself is no obstacle, and an apron drawn along it is met at once)
        var from = wall + o * 0.05f;
        if (_outline.Contains(from)) return null;
        float gap = 0;
        bool on = false;
        foreach (var a in _aprons) if (a.Contains(from)) { on = true; break; }
        if (!on)
        {
            gap = Hit(_edges, from, o);
            if (gap > Widest) return null;
        }
        return Hit(_stop, from, o) < gap ? null : gap + 0.05f;
    }

    /// <summary>The distance to the first of some edges, or further than <see cref="Widest"/>.</summary>
    private static float Hit((Vector2 A, Vector2 B)[] edges, Vector2 from, Vector2 o)
    {
        float best = float.MaxValue;
        foreach (var (a, b) in edges)
        {
            var d = b - a;
            float cross = o.Cross(d);
            if (Math.Abs(cross) < 1e-6f) continue;
            float t = (a - from).Cross(d) / cross, u = (a - from).Cross(o) / cross;
            if (t >= 0 && u is >= 0 and <= 1 && t < best) best = t;
        }
        return best;
    }
}
