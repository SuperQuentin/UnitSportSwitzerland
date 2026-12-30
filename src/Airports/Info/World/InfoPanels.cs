using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>What hangs in the air as a flat box: its middle, the way it looks, its width, its lower and upper edge, half its depth.</summary>
public readonly record struct InfoPanel(int Level, Vector2 At, Vector2 Faces, float W, float Y0, float Y1, float Half = 0.05f)
{
    private Vector2 Across => new(-Faces.Y, Faces.X);

    /// <summary>Whether two panels cut into each other, or are nearer than <paramref name="gap"/>.</summary>
    public bool Crosses(InfoPanel o, float gap = 0.04f)
    {
        if (Level != o.Level || Y0 >= o.Y1 || o.Y0 >= Y1) return false;
        var d = o.At - At;
        foreach (var axis in (ReadOnlySpan<Vector2>)[Faces, Across, o.Faces, o.Across])
            if (Math.Abs(d.Dot(axis)) > Reach(axis) + o.Reach(axis) + gap) return false;
        return true;
    }

    /// <summary>Whether one hangs right before the other's face, so that it cannot be read.</summary>
    public bool Hides(InfoPanel o)
    {
        if (Level != o.Level || Y0 >= o.Y1 || o.Y0 >= Y1) return false;
        var d = At - o.At;
        return d.Dot(o.Faces) is > 0 and < 2 && Math.Abs(d.Dot(o.Across)) < Reach(o.Across) + o.W / 2;
    }

    /// <summary>Where a panel's two rods hang, as parts of its width from its middle.</summary>
    public const float Rods = 0.35f;

    /// <summary>Whether it is in the way of the rods another below it hangs by.</summary>
    public bool OnRodsOf(InfoPanel o)
    {
        if (Level != o.Level || Y0 < o.Y1) return false;
        foreach (float x in (ReadOnlySpan<float>)[-Rods, Rods])
        {
            var d = o.At + o.Across * (x * o.W) - At;
            if (Math.Abs(d.Dot(Faces)) < Half + 0.03f && Math.Abs(d.Dot(Across)) < W / 2 + 0.03f) return true;
        }
        return false;
    }

    private float Reach(Vector2 axis) => Math.Abs(axis.Dot(Across)) * W / 2 + Math.Abs(axis.Dot(Faces)) * Half;
}

/// <summary>
/// Where a terminal's signs hang once their size is known (#2608): the plan places them by their middles, here each is moved
/// a little when its panel would cut into another or into a board; with no place beside, it hangs above what is in its way (#3438).
/// </summary>
public sealed class InfoPanels
{
    /// <summary>The furthest a panel is moved: its readers still stand where the plan had them.</summary>
    private const float Most = 1.5f;

    /// <summary>What is left between a panel and the one that hangs above it.</summary>
    private const float Over = 0.06f;

    private readonly List<InfoPanel> _hung = [];
    private readonly List<string> _names = [];
    private readonly BoardSight _sight;
    /// <summary>How far each sign hangs from its place in the plan (Y: higher).</summary>
    public Dictionary<int, Vector3> Moved { get; } = [];
    /// <summary>Panels that still cut into another, for the check.</summary>
    public List<string> Crossing { get; } = [];
    /// <summary>Panels that hang above another, there being no place beside: for the check and its pictures.</summary>
    public List<InfoPanel> Raised { get; } = [];

    private static readonly Vector2[] Steps = [.. from x in new[] { 0f, 0.35f, -0.35f, 0.7f, -0.7f, 1, -1, 1.4f, -1.4f } from y in new[] { 0f, 0.3f, -0.3f, 0.6f, -0.6f, 1, -1, 1.4f, -1.4f }
        let v = new Vector2(x, y) where v.Length() <= Most orderby v.Length(), x, y select v];

    public InfoPanels(WayPlan ways, Func<int, Vector2, StreetLanguage[]> lang)
    {
        var plan = ways.Plan;
        _sight = ways.Sight;
        foreach (var a in plan.Of(AnchorKind.Board))
        {
            float y = plan.Levels[a.Level].Y + a.Y;
            Add(new InfoPanel(a.Level, a.At, a.Frame.AxisZ, a.W, y, y + TerminalFootprint.BoardHeight(a.W), 0.08f), $"board {a.Ref}");
        }
        // (a sign over stairs has its place first)
        foreach (var s in ways.Signs.OrderBy(s => s.Link >= 0 || s.Behind >= 0 && ways.Signs[s.Behind].Link >= 0 ? 0 : 1).ThenBy(s => s.Id))
        {
            if (s.AtBorder || Moved.ContainsKey(s.Id)) continue;
            var behind = s.Behind >= 0 ? ways.Signs[s.Behind] : null;
            var by = Hang(plan, InfoLayout.PanelOf(s, behind, plan.Levels[s.Level].Y, lang(s.Level, s.At)), behind != null, plan.Levels[s.Level].Y + s.Clear, $"sign {s.Id}");
            Moved[s.Id] = by;
            if (behind != null) Moved[behind.Id] = by;
        }
    }

    /// <summary>Whether there is room for a panel as it is.</summary>
    public bool Free(InfoPanel p) => !_hung.Exists(o => o.Crosses(p));

    private void Add(InfoPanel p, string name) { _hung.Add(p); _names.Add(name); }

    /// <summary>Hangs a panel at the nearest free place under the <paramref name="ceiling"/>, and says how far that is from where it was meant (Y: higher).</summary>
    public Vector3 Hang(TerminalPlan plan, InfoPanel p, bool both, float ceiling, string name)
    {
        var across = new Vector2(-p.Faces.Y, p.Faces.X);
        int zone = plan.ZoneAt(p.Level, p.At, patches: false);
        float Hidden(InfoPanel q) => _sight.Hidden(q.Level, q.At, q.Faces, q.W, q.Y0 - plan.Levels[q.Level].Y, q.Y1 - plan.Levels[q.Level].Y);
        // no further before a board than the plan has it
        float least = Math.Max(Hidden(p), BoardSight.Least);
        if (!Free(p))
        {
            foreach (var step in Steps)
            {
                var by = p.Faces * step.X + across * step.Y;
                var q = p with { At = p.At + by };
                var back = q with { Faces = -q.Faces };
                if (!Free(q) || _hung.Exists(o => o.Hides(q) || q.Hides(o) || both && o.Hides(back)) || Hidden(q) > least) continue;
                if (new[] { -0.5f, 0, 0.5f }.Any(x => plan.ZoneAt(q.Level, q.At + across * (x * q.W), patches: false) != zone)) continue;
                Add(q, name);
                return new Vector3(by.X, 0, by.Y);
            }
            // nothing beside: above what is in the way, the lowest there is room for
            foreach (float up in _hung.Where(o => o.Level == p.Level && o.Y1 > p.Y0).Select(o => o.Y1 + Over - p.Y0).Order())
            {
                var q = p with { Y0 = p.Y0 + up, Y1 = p.Y1 + up };
                if (q.Y1 > ceiling) break;
                if (!Free(q) || _hung.Exists(o => o.Hides(q) || q.Hides(o) || both && o.Hides(q with { Faces = -q.Faces }) || q.OnRodsOf(o) || o.OnRodsOf(q)) || Hidden(q) > least) continue;
                Add(q, name);
                Raised.Add(q);
                return new Vector3(0, up, 0);
            }
            Crossing.Add(FormattableString.Invariant($"{name} at {p.At} on level {p.Level}, into {string.Join(", ", _hung.Select((o, i) => (o, i)).Where(o => o.o.Crosses(p)).Select(o => _names[o.i]))}"));
        }
        Add(p, name);
        return Vector3.Zero;
    }
}
