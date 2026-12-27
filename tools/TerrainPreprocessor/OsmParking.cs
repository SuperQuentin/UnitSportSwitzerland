namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// OpenStreetMap's surface car parks (#2650), where a region has no swissTLM3D: which areas they are, each once, and each as the
/// one ring the raw kinds hold. <see cref="ParkingAreaExtractor{TTile}"/> files them for the network stage, which lays them out as it
/// does the Swiss ones (docs/notes/tools/parking-lots.md); <see cref="GeoCover"/> paves the same areas.
/// </summary>
public static class OsmParking
{
    /// <summary>
    /// A car park on the ground: <c>amenity=parking</c> with no <c>parking</c> type or <c>surface</c>. Multi-storey, underground,
    /// rooftop and shed parking are buildings; street-side and lane parking belong to their street.
    /// </summary>
    public static bool IsSurfaceLot(OsmAreas.Area a) =>
        a.Tag("amenity") == "parking"
        && a.Tag("parking") is null or "surface"
        && a.Tag("building") is null or "no"
        && a.Tag("location") is not ("underground" or "roof" or "rooftop" or "indoor")
        && a.Tag("layer")?.StartsWith('-') != true;

    /// <summary>
    /// The surface lots, the largest first, each piece of ground once: an area more than half inside one already taken is that car park
    /// mapped again (a relation and its outer way, a lot and its sections).
    /// </summary>
    public static List<OsmAreas.Area> SurfaceLots(IEnumerable<OsmAreas.Area> areas)
    {
        var taken = new List<(OsmAreas.Area Area, Box Box)>();
        foreach (var a in areas.Where(IsSurfaceLot).OrderByDescending(a => Math.Abs(DoubleArea(a.Rings[0]))).ThenBy(a => a.Id).ThenBy(a => a.Relation))
        {
            var box = Box.Of(a.Rings[0]);
            if (!taken.Any(t => t.Box.Meets(box) && MostlyInside(a, box, t.Area))) taken.Add((a, box));
        }
        return taken.Select(t => t.Area).ToList();
    }

    /// <summary>
    /// An outer ring and its holes as one ring: each hole is joined by a cut that runs there and back, which an even-odd test does not
    /// see, and runs the other way round, so the area and the centroid are net of it. The raw kinds and the planner hold one ring a lot.
    /// Rings may repeat their first point; the result does not.
    /// </summary>
    public static List<(double X, double Y)> OneRing(IReadOnlyList<List<(double X, double Y)>> rings)
    {
        var ring = Open(rings[0]);
        if (ring.Count < 3) return ring;
        double turn = Math.Sign(DoubleArea(ring));
        foreach (var closed in rings.Skip(1))
        {
            var hole = Open(closed);
            if (hole.Count < 3) continue;
            if (Math.Sign(DoubleArea(hole)) == turn) hole.Reverse();
            int at = 0, from = 0;
            double best = double.MaxValue;
            for (int i = 0; i < ring.Count; i++)
                for (int j = 0; j < hole.Count; j++)
                {
                    double dx = ring[i].X - hole[j].X, dy = ring[i].Y - hole[j].Y, d = dx * dx + dy * dy;
                    if (d < best) (best, at, from) = (d, i, j);
                }
            var cut = new List<(double X, double Y)>(hole.Count + 2);
            for (int k = 0; k <= hole.Count; k++) cut.Add(hole[(from + k) % hole.Count]);
            cut.Add(ring[at]);
            ring.InsertRange(at + 1, cut);
        }
        return ring;
    }

    private static List<(double X, double Y)> Open(List<(double X, double Y)> ring) =>
        ring.Count > 1 && ring[0] == ring[^1] ? ring.GetRange(0, ring.Count - 1) : [.. ring];

    private static double DoubleArea(IReadOnlyList<(double, double)> r)
    {
        double sum = 0;
        // about the first point: degrees are large numbers next to a car park
        var (x0, y0) = r[0];
        for (int i = 0; i < r.Count; i++)
        {
            var (ax, ay) = r[i];
            var (bx, by) = r[(i + 1) % r.Count];
            sum += (ax - x0) * (by - y0) - (bx - x0) * (ay - y0);
        }
        return sum;
    }

    /// <summary>Whether most of an area lies in another, over a 16 x 16 grid on its box.</summary>
    private static bool MostlyInside(OsmAreas.Area a, Box box, OsmAreas.Area other)
    {
        const int side = 16;
        int own = 0, shared = 0;
        for (int j = 0; j < side; j++)
            for (int i = 0; i < side; i++)
            {
                double lat = box.S + (box.N - box.S) * (j + 0.5) / side, lon = box.W + (box.E - box.W) * (i + 0.5) / side;
                if (!OsmAreas.Contains(a, lat, lon)) continue;
                own++;
                if (OsmAreas.Contains(other, lat, lon)) shared++;
            }
        return shared * 2 > own;
    }

    private readonly record struct Box(double S, double W, double N, double E)
    {
        public static Box Of((double Lat, double Lon)[] r) => new(r.Min(p => p.Lat), r.Min(p => p.Lon), r.Max(p => p.Lat), r.Max(p => p.Lon));

        public bool Meets(Box b) => S <= b.N && b.S <= N && W <= b.E && b.W <= E;
    }
}
