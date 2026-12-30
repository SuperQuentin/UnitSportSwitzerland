using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.TerrainPreprocessor;

public static partial class OsmRoads
{
    /// <summary>A two-way car street, which may be mapped twice (<see cref="WaysOnTop"/>): no ramp, freeway, one-way or roundabout, whose neighbours are roads of their own.</summary>
    private static bool MayBeTwice(Part p) =>
        p.Cls is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane && p.Attr.OneWay == 0
        && (p.Flags & RoadFlags.Stairs) == 0 && !p.Attr.Has(RoadAttrFlags.Roundabout) && !p.Attr.Has(RoadAttrFlags.BusOnly);

    /// <summary>Drops the stretches of streets mapped twice (#3213, <see cref="WaysOnTop"/>), before the sidewalks and the dual carriageways are read.</summary>
    internal static void DropWaysOnTop(Region region)
    {
        var parts = region.Roads.Where(MayBeTwice).ToList();
        var ways = parts.Select(p => new WaysOnTop.Way(p.Id,
            string.Create(CultureInfo.InvariantCulture, $"{p.Attr.Layer}:{(int)(p.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel))}"),
            !string.IsNullOrEmpty(p.Tags.GetValueOrDefault("name")), -(int)p.Cls, p.Refs, p.E, p.N)).ToList();
        var mine = parts.ToHashSet(ReferenceEqualityComparer.Instance);
        var used = region.Roads.Where(p => !mine.Contains(p)).SelectMany(p => p.Refs).Concat(region.Points.Select(q => q.Id)).ToHashSet();
        var result = WaysOnTop.Drop(ways, used.Contains);
        if (result.Found.Count == 0) return;

        foreach (var t in result.Found)
        {
            region.OnTop.Add((ways[t.Kept].Id, ways[t.Dropped].Id, t.Metres));
            var (lat, lon) = region.Plane.ToLatLon(t.E, t.N);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  mapped twice (#3213): way {ways[t.Dropped].Id} lies on way {ways[t.Kept].Id} for {t.Metres:F0} m at {lat:F5},{lon:F5}: that stretch dropped"));
        }
        foreach (var (at, pieces) in result.Pieces.OrderBy(x => x.Key))
        {
            var p = parts[at];
            int place = region.Roads.IndexOf(p);
            if (pieces.Count == 0) { region.Roads.RemoveAt(place); continue; }
            SetPlan(region, p, pieces[0].E, pieces[0].N, pieces[0].Refs);
            int index = region.Roads.Where(q => q.Id == p.Id).Max(q => q.Index);
            foreach (var more in pieces.Skip(1))
            {
                var q = new Part
                {
                    Id = p.Id, Index = ++index, Tags = p.Tags, Cls = p.Cls, Surface = p.Surface, Flags = p.Flags, Width = p.Width, Attr = p.Attr,
                    Lat = [], Lon = [], E = [], N = [], Refs = [],
                };
                SetPlan(region, q, more.E, more.N, more.Refs);
                region.Roads.Insert(++place, q);
            }
        }
        // whatever hung on a dropped stretch hangs on the way that stays
        var moved = result.Moved;
        foreach (var p in region.Roads)
        {
            if (!p.Refs.Any(moved.ContainsKey)) continue;
            var (e, n, refs) = ((double[])p.E.Clone(), (double[])p.N.Clone(), (long[])p.Refs.Clone());
            for (int i = 0; i < refs.Length; i++)
                if (moved.TryGetValue(refs[i], out var m)) (refs[i], e[i], n[i]) = (m.Id, m.E, m.N);
            SetPlan(region, p, e, n, refs);
        }
        for (int i = 0; i < region.Points.Count; i++)
            if (moved.TryGetValue(region.Points[i].Id, out var m)) region.Points[i] = region.Points[i] with { Id = m.Id, E = m.E, N = m.N };
        foreach (var (id, m) in moved) region.Nodes[id] = (m.E, m.N);
    }
}
