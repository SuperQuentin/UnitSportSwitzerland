namespace UnitSport.Tools.RoadGen.Design;

using System.Text.Json;
using UnitSport.Terrain.Format;

/// <summary>
/// What an edit changed between two designs of one frame (#2077), element by element by id, and what it can reach: the roads
/// whose records may change (<see cref="Reach"/>: a few hops of <see cref="DesignGraph"/> from the changed ones, old and new
/// places), the tiles they write into, and the roads those tiles are planned from (<see cref="Context"/>). A rebuild plans the
/// context alone and keeps every other tile (<see cref="DesignBuild.Rebuild"/>, docs/notes/tools/roadgen-junction-rebuild.md).
/// </summary>
public sealed class DesignEdit
{
    /// <summary>
    /// How far an edit's effects and a tile's inputs reach (docs/notes/tools/roadgen-junction-rebuild.md has the experiments).
    /// </summary>
    /// <param name="ReachHops">Hops of the road graph from what changed whose records may change (one was exact on every edit tried).</param>
    /// <param name="ContextHops">Hops beyond the tiles' roads planned with them (one was exact on every edit tried).</param>
    /// <param name="Near">Roads whose lines pass this close are neighbours in the graph (m).</param>
    /// <param name="TileMargin">A road's records lie within this of its line (m): its tiles, and the roads a tile holds records of.</param>
    /// <param name="BuildingReach">A building changes the roads this close (m): the density field reads walls 168 m off.</param>
    /// <param name="WantedOnly">The context finishes the edit's tiles only (its other junctions planned as far as those need them, the
    /// stage's band). <b>Not exact</b> (#2164): on Geneva Rive with #2153's carriageway widths a segment beside a tile edge came out
    /// otherwise, its neighbour's junction planned by the band alone; off by default, the context finishing every tile of its blocks
    /// as a full build does.</param>
    /// <param name="Strokes">Follow bike strokes (a street's path layout is its chain's within 500 m) for the reach and the context.</param>
    public sealed record Scope(int ReachHops = 4, int ContextHops = 3, double Near = DesignGraph.Near, double TileMargin = 30, double BuildingReach = 200,
        bool WantedOnly = false, bool Strokes = true)
    {
        public static readonly Scope Default = new();

        /// <summary><c>reach,context,near,tileMargin[,wanted[,strokes]]</c> (<c>--rebuild-scopes</c>, ';' between), e.g. <c>2,3,30,30,1,1</c>.</summary>
        public static Scope Parse(string text)
        {
            var v = text.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            return new Scope((int)v[0], (int)v[1], v[2], v[3], WantedOnly: v.Length > 4 && v[4] != 0, Strokes: v.Length <= 5 || v[5] != 0);
        }
    }

    /// <summary>The ids of the roads added, removed or changed (any field), old or new.</summary>
    public required HashSet<string> Roads { get; init; }
    public required HashSet<string> Signals { get; init; }
    public required HashSet<string> Crossings { get; init; }
    public required HashSet<string> TramStops { get; init; }
    public required HashSet<string> Buildings { get; init; }
    /// <summary>Whether the zones (cantons) changed: their marks and heads, a whole build.</summary>
    public required bool Zones { get; init; }

    public bool IsEmpty => Roads.Count + Signals.Count + Crossings.Count + TramStops.Count + Buildings.Count == 0 && !Zones;

    /// <summary>The roads whose records the edit may change (ids, in either design).</summary>
    public HashSet<string> Reach { get; private set; } = [];
    /// <summary>The tiles whose bytes the edit may change.</summary>
    public HashSet<TileId> Tiles { get; private set; } = [];
    /// <summary>The roads of the edited design those tiles are planned from.</summary>
    public HashSet<string> Context { get; private set; } = [];

    /// <summary>The changes from <paramref name="before"/> to <paramref name="after"/>, by id and JSON value.</summary>
    public static DesignEdit Between(RoadDesign before, RoadDesign after)
    {
        var ctx = DesignJsonContext.Default;
        return new DesignEdit
        {
            Roads = Changed(before.Roads, after.Roads, r => r.Id, ctx.DesignRoad),
            Signals = Changed(before.Signals, after.Signals, s => s.Id, ctx.DesignSignal),
            Crossings = Changed(before.Crossings, after.Crossings, c => c.Id, ctx.DesignCrossing),
            TramStops = Changed(before.TramStops, after.TramStops, t => t.Id, ctx.DesignTramStop),
            Buildings = Changed(before.Buildings, after.Buildings, b => b.Id, ctx.DesignBuilding),
            Zones = JsonSerializer.Serialize(before.Zones, ctx.ListDesignZone) != JsonSerializer.Serialize(after.Zones, ctx.ListDesignZone),
        };
    }

    private static HashSet<string> Changed<T>(IEnumerable<T> was, IEnumerable<T> now, Func<T, string> id,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> json)
    {
        var old = was.ToDictionary(id, x => JsonSerializer.Serialize(x, json), StringComparer.Ordinal);
        var @new = now.ToDictionary(id, x => JsonSerializer.Serialize(x, json), StringComparer.Ordinal);
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in old.Keys.Union(@new.Keys))
            if (!old.TryGetValue(key, out var o) || !@new.TryGetValue(key, out var n) || o != n) changed.Add(key);
        return changed;
    }

    /// <summary>
    /// Works out <see cref="Reach"/>, <see cref="Tiles"/> and <see cref="Context"/>: the seeds (the changed roads; the roads at a
    /// changed signal's nodes, a crossing's road; the roads near a changed tram stop or building), the roads within
    /// <see cref="Scope.ReachHops"/> of them in the old design and the new, the tiles those lines come within
    /// <see cref="Scope.TileMargin"/> of (and a changed building's), then every road of the edited design near those tiles and
    /// <see cref="Scope.ContextHops"/> beyond, with every road at a node of a lit junction it holds.
    /// </summary>
    public void Resolve(CompiledDesign before, CompiledDesign after, Scope scope, Grid? grid = null)
    {
        var (a, b) = (before.Design, after.Design);
        grid ??= Grid.Km(b.Area.Origin);
        var (seeds, oldGraph, newGraph, IsCar, Streets) = Prepare(before, after, scope.Near, scope.BuildingReach);

        // the roads the edit reaches, in the old design (records that go) and the new (records that come)
        var hops = new HashSet<string>(StringComparer.Ordinal);
        var strokes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in new[] { oldGraph, newGraph })
        {
            hops.UnionWith(Streets(g, seeds, scope.ReachHops));
            // a street's bike path layout, decided along its chain: from the seeds' neighbours too (a road gone, the arms it was
            // paired with at a node pair up anew)
            if (scope.Strokes) strokes.UnionWith(g.AlongStrokes(g.Around(seeds, 1)));
            hops.UnionWith(g.AlongChains(hops, IsCar));   // a street's ways through two-road nodes, whole (#2123)
        }
        Reach = hops.Union(strokes).ToHashSet(StringComparer.Ordinal);

        // the tiles: every reached road's whole line (a neighbour's tiles limited to 250 m of the edit missed two of 33 edits: a
        // street's paint and pieces change all along it)
        var tiles = new HashSet<TileId>();
        foreach (var d in new[] { a, b })
            foreach (var r in d.Roads.Where(r => Reach.Contains(r.Id)))
                tiles.UnionWith(DesignGraph.TilesOf(r, grid.TileAt, scope.TileMargin));
        foreach (var d in new[] { a, b })
            foreach (var x in d.Buildings.Where(x => Buildings.Contains(x.Id)))
                for (double e = x.Min.E; ; e = Math.Min(x.Max.E, e + grid.Step))
                {
                    for (double n = x.Min.N; ; n = Math.Min(x.Max.N, n + grid.Step))
                    {
                        tiles.Add(grid.TileAt(e, n));
                        if (n >= x.Max.N) break;
                    }
                    if (e >= x.Max.E) break;
                }
        Tiles = tiles;

        // what those tiles are planned from: every road of the edited design near one, and the graph a few hops round them
        var near = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in tiles)
        {
            var (e0, n0, e1, n1) = grid.Box(t);
            near.UnionWith(newGraph.Within(e0, n0, e1, n1, scope.TileMargin));
        }
        var context = Streets(newGraph, near, scope.ContextHops);
        context.UnionWith(newGraph.AlongChains(context, IsCar));
        if (scope.Strokes) context.UnionWith(newGraph.AlongStrokes(near));
        context.UnionWith(newGraph.AlongChains(context, IsCar));
        LitWhole(b, context);   // a lit junction is lit whole
        Context = context;
    }

    /// <summary>
    /// What both scopes start from: the seeds (the changed roads, old and new; the roads at a changed signal's nodes, a changed
    /// crossing's road, the roads near a changed stop or building), both designs' road graphs, which roads are car roads, and hops
    /// of streets (each step closes over the chains of ways it reaches, #2123).
    /// </summary>
    private (HashSet<string> Seeds, DesignGraph Old, DesignGraph New, Func<DesignRoad, bool> IsCar, Func<DesignGraph, IEnumerable<string>, int, HashSet<string>> Streets)
        Prepare(CompiledDesign before, CompiledDesign after, double near, double buildingReach)
    {
        var (a, b) = (before.Design, after.Design);
        // a car road, as the stage tells them (#2123: a footpath or track joining a street is no junction of it)
        var car = new HashSet<DesignRoad>(ReferenceEqualityComparer.Instance);
        foreach (var c in before.Roads.Concat(after.Roads))
            if (!c.IsTrack && c.Template.Class is not (RoadClass.Path or RoadClass.Track)) car.Add(c.Road);
        bool IsCar(DesignRoad r) => car.Contains(r);
        // hops of streets, not of ways: each step closes over the chains it reaches (#2123: OSM's street of five ways is one street
        // to the planners, and a junction reads the next junction's plan two streets out)
        HashSet<string> Streets(DesignGraph g, IEnumerable<string> from, int hops)
        {
            var set = g.AlongChains(from, IsCar);
            for (int h = 0; h < hops; h++) set = g.AlongChains(g.Around(set, 1), IsCar);
            return set;
        }
        var oldGraph = new DesignGraph(a.Roads, near);
        var newGraph = new DesignGraph(b.Roads, near);

        var seeds = new HashSet<string>(Roads, StringComparer.Ordinal);
        void RoadsAt(RoadDesign d, IEnumerable<DesignPoint> points)
        {
            var at = points.ToList();
            foreach (var r in d.Roads)
                if (at.Any(p => DesignGraph.Distance(r.Points, [p]) <= DesignGraph.Touch)) seeds.Add(r.Id);
        }
        void RoadsNear(RoadDesign d, DesignGraph g, double e0, double n0, double e1, double n1, double reach) =>
            seeds.UnionWith(g.Within(e0, n0, e1, n1, reach));
        foreach (var d in new[] { a, b })
        {
            var g = d == a ? oldGraph : newGraph;
            foreach (var s in d.Signals.Where(s => Signals.Contains(s.Id))) RoadsAt(d, (s.Nodes ?? [s.At]).Append(s.At));
            foreach (var c in d.Crossings.Where(c => Crossings.Contains(c.Id))) seeds.Add(c.Road);
            foreach (var t in d.TramStops.Where(t => TramStops.Contains(t.Id))) RoadsNear(d, g, t.At.E, t.At.N, t.At.E, t.At.N, 60);
            foreach (var x in d.Buildings.Where(x => Buildings.Contains(x.Id))) RoadsNear(d, g, x.Min.E, x.Min.N, x.Max.E, x.Max.N, buildingReach);
        }

        return (seeds, oldGraph, newGraph, IsCar, Streets);
    }

    /// <summary>
    /// The preview's scope (#2150): the seeds (a building's roads within 20 m only) and <paramref name="hops"/> streets round them
    /// in the edited design, by roads that meet (the 30 m neighbours of a dense OSM square are everything: a junction moved there
    /// previewed 444 of 540 roads), started from a removed road's old neighbours too; whole lit junctions; and the km tiles those
    /// lines (old and new) come within 30 m of, which the preview stands in for. Inexact by design: what lies beyond is left out,
    /// so a preview is drawn, never built on.
    /// </summary>
    public void ResolvePreview(CompiledDesign before, CompiledDesign after, int hops = 1)
    {
        var (a, b) = (before.Design, after.Design);
        var (seeds, oldGraph, newGraph, _, Streets) = Prepare(before, after, DesignGraph.Touch, 20);
        Reach = Streets(oldGraph, seeds, hops).Union(Streets(newGraph, seeds, hops)).ToHashSet(StringComparer.Ordinal);
        var start = seeds.Union(oldGraph.Around(seeds, 1)).Where(newGraph.Contains).ToList();
        var context = Streets(newGraph, start, hops);
        // the lit junctions it holds, once (repeated, Geneva's corridor of lights pulled in 480 of 540 roads): a signal whose roads
        // are not all there is left out of the preview, its junction drawn unlit
        LitWhole(b, context, once: true);
        Context = context;
        var km = Grid.Km(b.Area.Origin);
        var tiles = new HashSet<TileId>();
        foreach (var d in new[] { a, b })
            foreach (var r in d.Roads.Where(r => Reach.Contains(r.Id)))
                tiles.UnionWith(DesignGraph.TilesOf(r, km.TileAt, Scope.Default.TileMargin));
        Tiles = tiles;
    }

    /// <summary>A lit junction is lit whole: every road at every node of a signal one of <paramref name="context"/>'s roads ends at, added.</summary>
    private static void LitWhole(RoadDesign b, HashSet<string> context, bool once = false)
    {
        bool grown;
        do
        {
            grown = false;
            foreach (var s in b.Signals)
            {
                var nodes = (s.Nodes ?? [s.At]).Append(s.At).ToList();
                var at = b.Roads.Where(r => nodes.Any(p => DesignGraph.Distance(r.Points, [p]) <= DesignGraph.Touch)).Select(r => r.Id).ToList();
                if (!at.Any(context.Contains)) continue;
                foreach (var id in at) grown |= context.Add(id);
            }
        } while (grown && !once);
    }

    /// <summary>
    /// The tiles a rebuild keeps or replaces, in design metres: the km tiles (the game's), or a design's cells (#2123,
    /// <see cref="CellRegion"/>).
    /// </summary>
    public sealed record Grid(Func<double, double, TileId> TileAt, Func<TileId, (double E0, double N0, double E1, double N1)> Box, double Step)
    {
        public static Grid Km(DesignPoint origin) => new(
            (e, n) => TileId.FromLv95(e + origin.E, n + origin.N),
            t => (t.E * 1000.0 - origin.E, t.N * 1000.0 - origin.N, t.E * 1000.0 - origin.E + 1000, t.N * 1000.0 - origin.N + 1000), 500);

        public static Grid Cells(Geometry.GridUnits units, DesignPoint origin) => new(
            (e, n) => units.TileAt(e + origin.E, n + origin.N),
            t =>
            {
                var (x0, y0) = units.FromGrid(t.E, t.N);
                var (x1, y1) = units.FromGrid(t.E + 1, t.N + 1);
                return (x0 - origin.E, y0 - origin.N, x1 - origin.E, y1 - origin.N);
            }, units.CellM / 2);
    }

    /// <summary>The edited design with its <see cref="Context"/> roads alone: their signals, crossings, turn bans and stops; every building and zone.</summary>
    public RoadDesign Reduced(RoadDesign edited)
    {
        var d = DesignJson.Read(DesignJson.Write(edited));
        var keep = Context;
        d.Roads = d.Roads.Where(r => keep.Contains(r.Id)).ToList();
        var ends = d.Roads.Where(r => r.Kind == DesignRoadKind.Road).SelectMany(r => new[] { r.Points[0], r.Points[^1] }).ToList();
        bool End(DesignPoint p) => ends.Any(e => DesignValidator.Dist(e, p) < DesignValidator.NodeSnap);
        d.Signals = d.Signals.Where(s => (s.Nodes ?? [s.At]).All(End)).ToList();
        d.Crossings = d.Crossings.Where(c => keep.Contains(c.Road)).ToList();
        // (a turn ban needs both its roads: one at the edge of the context lost its other road, and the compiler refused the design)
        d.Restrictions = d.Restrictions?.Where(r => keep.Contains(r.From) && keep.Contains(r.To)).ToList();
        return d;
    }
}
