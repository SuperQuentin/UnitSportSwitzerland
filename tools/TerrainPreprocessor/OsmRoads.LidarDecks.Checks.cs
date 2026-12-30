using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

public static partial class OsmRoads
{
    /// <summary>
    /// The surface model's decks on made-up bridges (#3514, run by <c>--osm-check</c>): each W-E at its own N, over a valley 6 m under the
    /// plain (240 m) whose banks rise over 10 m. Most end 3 m up the bank, as OSM ends them, 4.2 m under the plain.
    /// </summary>
    internal static List<string> LidarDeckChecks()
    {
        const double Plain = 240, Valley = 234, OnBank = 235.8;
        var fails = new List<string>();
        void Expect(bool ok, string what) { if (!ok) fails.Add("lidar decks (#3514): " + what); }
        var plane = SourceCrs.Parse("tm:43,-81,1,0,0:wgs84");
        var nodes = new Dictionary<long, (double E, double N)>();
        var onPlane = new Dictionary<(double, double), (double, double)>();
        var roads = new List<Part>();
        var half = new Dictionary<int, double>();   // the valley floor's half width, by the bridge's N / 100
        var decks = new Dictionary<int, Func<double, double, double?>>();   // the surface over the ground, by E and the metres off the axis

        long node = 1;
        long Node(double e, double n) { nodes[node] = (e, n); return node++; }
        Part Way(long id, string highway, bool bridge, params long[] refs)
        {
            var ll = refs.Select(r => plane.ToLatLon(nodes[r].E, nodes[r].N)).ToArray();
            for (int i = 0; i < refs.Length; i++) onPlane[(ll[i].LatDeg, ll[i].LonDeg)] = nodes[refs[i]];
            var e = refs.Select(r => nodes[r].E).ToArray();
            var n = refs.Select(r => nodes[r].N).ToArray();
            var tags = new Dictionary<string, string> { ["highway"] = highway };
            if (bridge) { tags["bridge"] = "yes"; tags["layer"] = "1"; }
            var part = new Part { Id = id, Index = 0, Lat = ll.Select(x => x.LatDeg).ToArray(), Lon = ll.Select(x => x.LonDeg).ToArray(), E = e, N = n, Refs = refs, Tags = tags, Length = Length(e, n) };
            roads.Add(part);
            return part;
        }
        // a bridge from -to to +to (in two ways where split) and its two approaches; ids 10 k (the deck), + 1 (its second way), + 2 and + 3
        void Bridge(int k, double floor, double to, Func<double, double, double?> deck, string highway = "primary", bool split = false)
        {
            half[k] = floor;
            decks[k] = deck;
            double n = k * 100;
            long w = Node(-to, n), e = Node(to, n);
            if (split) { long m = Node(4, n); Way(k * 10, highway, true, w, m); Way(k * 10 + 1, highway, true, m, e); }
            else Way(k * 10, highway, true, w, e);
            Way(k * 10 + 2, highway, false, Node(-150, n), w);
            Way(k * 10 + 3, highway, false, e, Node(150, n));
        }
        static double? On(double o, double z) => Math.Abs(o) < 8 ? z : null;
        Bridge(1, 15, 18, (x, o) => On(o, Plain));
        Way(15, "track", false, Node(0, 60), Node(0, 140));   // passes under the clear one
        Bridge(2, 15, 18, (x, o) => On(o, x is > -6 and < 3 ? Plain + 5 + x % 3 : Plain));                  // trees over a quarter of it
        Bridge(3, 15, 18, (x, o) => On(o, (x + 100) % 10 < 3.6 ? Plain + 1.5 : Plain));                     // cars on over a third
        Bridge(4, 15, 18, (x, o) => Math.Abs(x) < 2 ? On(o, Plain) : null);                                 // the parkway: only its pier
        Bridge(5, 30, 33, (x, o) => On(o, Plain - 1 + x * x / (33 * 33)));                                  // sags 1 m
        Bridge(6, 15, 18, (x, o) => On(o, Plain + 0.02 * x), split: true);
        Bridge(7, 15, 10, (x, o) => Math.Abs(x) < 10.5 && Math.Abs(o) < 2 ? Valley + 0.3 : null, "footway");   // low, on the valley's floor
        Bridge(8, 15, 18, (x, o) => On(o, Math.Abs(x) > 11 ? Plain : Plain + 1 + 3 * Math.Abs(Math.Sin(x * 7))));   // rough, its ends clear
        Bridge(9, 15, 18, (x, o) => double.NaN);                                                            // outside the surface model
        Bridge(10, 15, 18, (x, o) => Math.Abs(o) is > 4 and < 13 ? Plain : null);                           // two carriageways 8 m apart
        Bridge(11, 15, 18, (x, o) => o is > -0.8 and < 9 ? Plain : null);                                      // drawn beside its deck
        Bridge(12, -20, 18, (x, o) => On(o, Plain + 4));                                                    // a hedge, or a roof, over flat ground
        Bridge(13, 15, 18, (x, o) => Math.Abs(o) > 8 ? null : Math.Abs(x) < 17 && Math.Abs(o) < 7 ? Plain + 1.5 + (Math.Round(o * 2) % 2 == 0 ? 1.5 : 0) : Plain);   // lorries on it, end to end
        // a ramp from the junction on the split bridge's deck, S over the valley onto the plain's level at its far end
        long joint = roads.First(p => p.Id == 60).Refs[^1], far = Node(30, 560);
        Way(65, "primary_link", true, joint, far);
        Way(66, "primary_link", false, far, Node(120, 550));

        var (lat0, lon0) = plane.ToLatLon(-300, -100);
        var (lat1, lon1) = plane.ToLatLon(300, 1500);
        double Ground(double x, double y)
        {
            int k = (int)Math.Round(y / 100);
            return half.TryGetValue(k, out double f) && f > 0 ? Math.Clamp(Valley + (Math.Abs(x) - f) * 0.6, Valley, Plain) : Plain;
        }
        var region = new Region
        {
            Pbf = "selfcheck.osm.pbf", Crs = "tm:43,-81,1,0,0:wgs84", Plane = plane, Box = (lat0, lon0, lat1, lon1), Roads = roads, Rails = [],
            Platforms = [], Points = [], RailPoints = [], Relations = [], Nodes = nodes, Rules = RulesProfile.Ontario,
        };
        Prepare(region);
        var dual = region.Roads.First(p => p.Id == 100);
        dual.Width = 24;
        dual.Merged = [new MergedSpan(0, dual.Length, dual, 8)];
        var space = new CheckSpace(onPlane, new AnyGround(Ground), writes: true);
        Dictionary<string, RoadExtractor.SourceLine> Run() => Lines(region, space).GroupBy(l => l.Uuid).ToDictionary(g => g.Key, g => g.First());
        var plain = Run();
        region.Surface = (lat, lon) =>
        {
            var (x, y) = plane.FromLatLon(lat, lon);
            int k = (int)Math.Round(y / 100);
            return decks.TryGetValue(k, out var d) && Math.Abs(x) < Math.Abs(half[k]) + 10 && d(x, y - k * 100) is { } z ? z : Ground(x, y);
        };
        var laid = Run();

        double[] Z(Dictionary<string, RoadExtractor.SourceLine> of, long id) => of["w" + id].Line.Z.Select(z => z - EndLift).ToArray();
        string Show(long id) => string.Join(" ", Z(laid, id).Select(z => z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)));
        bool Flat(long id, double at, double within = 0.06) => Z(laid, id).All(z => Math.Abs(z - at) < within);
        bool AsBefore(int k) => new[] { 0, 2, 3 }.All(i => Z(laid, k * 10 + i).SequenceEqual(Z(plain, k * 10 + i))
            && (laid["w" + (k * 10 + i)].Notches ?? []).SequenceEqual(plain["w" + (k * 10 + i)].Notches ?? []));
        Expect(Math.Abs(Z(plain, 10)[0] - OnBank) < 0.01, $"without a surface the end takes the bank's ground ({Z(plain, 10)[0]:F2})");
        Expect(Flat(10, Plain), $"a clear deck is taken whole ({Show(10)})");
        var up = laid["w13"].Notches;
        Expect(up is { Length: 1 } && up[0].Raise && up[0].From == 0 && Math.Abs(up[0].ZFrom - Plain) < 0.06 && Math.Abs(up[0].ZTo - Plain) < 0.06 && up[0].To is > 6 and < 9,
            $"its approach runs level from it to the bank's brink ({(up is { Length: > 0 } ? $"{up[0].From:F1}-{up[0].To:F1} m from {up[0].ZFrom:F2}" : "none")})");
        Expect(Flat(20, Plain), $"trees over a deck do not lift it ({Show(20)})");
        Expect(Flat(30, Plain), $"cars on a deck do not lift it ({Show(30)})");
        Expect(AsBefore(4), $"a deck missing in the surface stays as it was ({Show(40)})");
        var sag = laid["w50"].Line;
        int mid = Enumerable.Range(0, sag.Count).MinBy(i => Math.Abs(sag.E[i]));
        Expect(sag.Count > 8 && Math.Abs(sag.Z[mid] - EndLift - (Plain - 1)) < 0.08 && Math.Abs(sag.Z[0] - EndLift - Plain) < 0.08 && Math.Abs(sag.Z[^1] - EndLift - Plain) < 0.08,
            $"a sagging deck sags ({Show(50)})");
        var (a, b) = (laid["w60"].Line, laid["w61"].Line);
        Expect(Math.Abs(a.Z[^1] - b.Z[0]) < 0.001 && Math.Abs(a.Z[0] - EndLift - (Plain - 0.36)) < 0.06 && Math.Abs(b.Z[^1] - EndLift - (Plain + 0.36)) < 0.06
            && Math.Abs((a.Z[^1] - a.Z[0]) / 22 - (b.Z[^1] - b.Z[0]) / 14) < 0.002, $"a bridge of two ways has one line, no step and no kink ({Show(60)} | {Show(61)})");
        Expect(Math.Abs(laid["w65"].Line.Z[0] - a.Z[^1]) < 0.001, $"a branch starts at its deck's height ({Show(65)})");
        Expect(Flat(70, Valley + 0.3, 0.1), $"a low footbridge stays low ({Show(70)})");
        Expect(Flat(80, Plain, 0.01) && region.LidarBridges.Values.Count(q => q.Rule == 2) == 2, $"a rough deck's ends are raised where pit and surface agree ({Show(80)})");
        Expect(AsBefore(9), $"outside the surface model a bridge stays as it was ({Show(90)})");
        Expect(Flat(100, Plain), $"a merged road's deck is read off its carriageways, not the gap ({Show(100)})");
        Expect(Flat(110, Plain), $"a deck a little beside its line is found ({Show(110)})");
        Expect(AsBefore(12), $"a surface that hangs over its approaches is no deck ({Show(120)})");
        Expect(Flat(130, Plain, 0.01), $"lorries end to end are not the deck, its ends agree with the pit ({Show(130)})");
        Expect(region.DeckCrossings.Values.SingleOrDefault(c => c.Under == "w15") is { } under && under.After - under.Before > 3 && under.After > 4.5,
            $"the clearance over the track is logged ({string.Join(", ", region.DeckCrossings.Values)})");
        Expect(region.DeckEndChanges.Values.Count(c => c.Way == "w10") == 2, "both changed ends of the clear bridge are logged");
        region.Surface = null;
        region.LidarBridges.Clear();
        var again = Run();
        Expect(plain.All(e => again[e.Key].Line.Z.SequenceEqual(e.Value.Line.Z) && (again[e.Key].Notches ?? []).SequenceEqual(e.Value.Notches ?? [])), "without a surface model every line is as it was");
        return fails;
    }

    private sealed class AnyGround(Func<double, double, double> at) : IGround
    {
        public double? Sample(double x, double y) => at(x, y);
    }
}
