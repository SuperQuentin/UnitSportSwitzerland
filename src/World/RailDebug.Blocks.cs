using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

public partial class RailDebug
{
    /// <summary>The <c>blocks</c> switch's tooltip.</summary>
    public const string BlocksTooltip =
        "The rail blocks and signals within 1.2 km (#2063): each block's tracks its own colour from its entry signal to the next\n"
        + "of its direction, red while a train is on them; each signal a post with an arrow the way its trains run (white, OSM's\n"
        + "cyan), its name on a label (entry, exit, block).";

    public static readonly Color Occupied = new(0.95f, 0.1f, 0.1f, 0.9f), SignalMark = new(1f, 1f, 1f), OsmSignalMark = new(0.3f, 0.9f, 1f);

    private bool _blocks;
    private int _builtAspects = -1;

    /// <summary>The <c>blocks</c> view (phase 6): blocks coloured one by one, occupied ones red, signals as marks with their names.</summary>
    public bool Blocks
    {
        get => _blocks;
        set { _blocks = value; Changed(); }
    }

    /// <summary>Whether the trains' occupancy changed since the view was drawn (it redraws then).</summary>
    private bool AspectsChanged => _blocks && Traffic.Current is { } t && t.AspectVersion != _builtAspects;

    private void BlockView(LaneGraph rails, Vector3 at, List<Vector3> v, List<Color> c)
    {
        var traffic = Traffic.Current;
        _builtAspects = traffic?.AspectVersion ?? -1;
        foreach (var b in rails.RailBlocks)
        {
            if (b.Entry.Edge is null || Flat(b.Entry.At - at) > Radius + 2000f) continue;
            bool stop = traffic?.SignalStop(b.Id) == true;
            var colour = stop ? Occupied : TrackColour((long)b.Id, (long)(b.Id >> 7));
            // a block's tracks lie on the two directions' sides: each direction drawn half a metre to its right, so both show
            foreach (var (e, from, to) in b.Pieces)
            {
                if (to - from < 0.5f || !e.Points.Any(p => Flat(p - at) < Radius)) continue;
                Ribbon(Stretch(e, from, to, b.Entry.Forward ? 0.6f : -0.6f), 0.35f, colour, v, c);
            }
        }
        var near = rails.RailSignals.Where(s => s.Edge is not null && Flat(s.At - at) < Radius).OrderBy(s => Flat(s.At - at)).ToList();
        foreach (var s in near)
        {
            var mark = s.Osm ? OsmSignalMark : SignalMark;
            var side = new Vector3(-s.Dir.Z, 0, s.Dir.X) * (s.Side == PlatformSide.Right ? 1f : -1f);
            var post = s.At + side * s.Offset;
            Bar(post + Vector3.Up * (Lift + 0.2f), side, 0.8f, mark, v, c);
            // an arrowhead the way its trains run
            var tip = post + s.Dir * 3f + Vector3.Up * (Lift + 0.25f);
            var back = post - s.Dir * 1f + Vector3.Up * (Lift + 0.25f);
            var across = new Vector3(-s.Dir.Z, 0, s.Dir.X) * 1.4f;
            v.Add(tip); v.Add(back + across); v.Add(back - across);
            c.Add(mark); c.Add(mark); c.Add(mark);
            if (_labels.Count >= MaxLabels) continue;
            bool red = traffic?.SignalStop(s.Id) == true;
            var label = new Label3D
            {
                Text = s.Name + " " + s.Role.ToString().ToLowerInvariant(), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                FontSize = 44, PixelSize = 0.02f, Modulate = red ? Occupied with { A = 1f } : mark, OutlineSize = 8, Position = post + Vector3.Up * 4f,
            };
            AddChild(label);
            _labels.Add(label);
        }
    }

    /// <summary>An edge's line from <paramref name="from"/> to <paramref name="to"/> m along its drawing, moved sideways by <paramref name="right"/> m.</summary>
    private static Vector3[] Stretch(LaneEdge e, float from, float to, float right)
    {
        int steps = Math.Max(1, (int)Mathf.Ceil((to - from) / 10f));
        var pts = new Vector3[steps + 1];
        for (int k = 0; k <= steps; k++)
        {
            var (p, t) = e.Sample(from + (to - from) * k / steps);
            var side = new Vector3(-t.Z, 0, t.X).Normalized();
            pts[k] = p + side * right;
        }
        return pts;
    }
}
