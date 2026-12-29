using System.Collections.Concurrent;
using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--kerbroadcheck [--leaves dir] [--kerbroadat lat,lon,metres] [--kerbs-by-width]</c> (#3335): the street lamps, street
/// trees and road signs of a store's earth leaves that stand on the road as drawn (<see cref="RoadSurfaces"/>: transitions,
/// shifted kerbs, junction cores), without a world. Each leaf is prepared as the collision source does. A lamp on a bridge's
/// deck is asked of the leaf's roads with their decks (<c>bridges: true</c>), every other thing of the shared instance without
/// them (<see cref="RoadSurfaces.Of"/>), the one the plans themselves ask. Counted per kind (a lamp's piece, a tree's source, a
/// sign's type; a wall lamp apart, its foot at a facade the road may reach), with each one on the road listed by its place. <c>--kerbs-by-width</c>: the slots judged by the plain width
/// alone, as before #3335. Prints a RESULT line; fails when a lamp or a tree stands on the road.
/// </summary>
public static class KerbRoadCheck
{
    public static bool Requested => CmdArgs.Has("--kerbroadcheck");

    public static int Run()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string dir = CmdArgs.Value("--leaves") ?? "E:/UnitSportSwitzerland/rebuild-street/cube";
        var store = LeafStore.Open(dir, kept: 48);
        var keys = store.Keys.OrderBy(k => k.Face).ThenBy(k => k.X >> 2).ThenBy(k => k.Y >> 2).ThenBy(k => k.X).ThenBy(k => k.Y).ToList();
        if (CmdArgs.Value("--kerbroadat")?.Split(',') is [var la, var lo, var ra])
        {
            double lat = Num(la), lon = Num(lo), metres = Num(ra);
            keys = keys.FindAll(k =>
            {
                var g = GlobalPos.OfTile(LeafStandIn.Id(k), LeafStandIn.Offset, 0, LeafStandIn.Offset).Geodetic;
                double north = (g.LatDeg - lat) * 111_200, east = (g.LonDeg - lon) * 111_200 * Math.Cos(lat * Math.PI / 180);
                return Math.Sqrt(north * north + east * east) <= metres;
            });
        }
        var counts = new ConcurrentDictionary<string, int>();
        void Count(string what, int n = 1) => counts.AddOrUpdate(what, n, (_, was) => was + n);
        var rows = new ConcurrentBag<string>();
        int failed = 0;
        int workers = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4);
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(keys, EnumerablePartitionerOptions.NoBuffering),
            new ParallelOptions { MaxDegreeOfParallelism = workers }, key =>
        {
            try
            {
                if (store.Get(key) is not { Heights: not null } content) return;
                Count("leaves");
                var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, drawn: false, neighbours: k => store.Get(k)).Stand;
                if (stand.Roads is not { Segments.Count: > 0 } roads) return;
                var ground = RoadSurfaces.Of(roads);
                var decks = new Dictionary<int, RoadSurfaces>();
                void On(string kind, Vector3 foot)
                {
                    Count($"{kind} on the road");
                    var g = GlobalPos.OfTile(stand.Id, foot.X, foot.Y, foot.Z).Geodetic;
                    rows.Add(string.Create(CultureInfo.InvariantCulture, $"{kind} {g.LatDeg:F6},{g.LonDeg:F6} {ClassAt(roads, foot.X, foot.Z)}"));
                }
                foreach (var l in stand.StreetLights ?? [])
                {
                    // a bracket and a cable hang from a wall, their foot at its foot: a lane drawn to the facade is no pole in the road
                    bool wall = l.Piece is StreetLightPiece.OldTownBracket or StreetLightPiece.OldTownCable or StreetLightPiece.CityWall;
                    string kind = l.Deck ? "lamp deck" : wall ? $"wall {l.Piece}" : $"lamp {l.Piece}";
                    Count(kind);
                    int layer = l.Deck ? DeckLayer(roads, l.Foot) : 0;
                    var judge = l.Deck ? decks.TryGetValue(layer, out var d) ? d : decks[layer] = RoadSurfaces.DecksOf(roads, layer) : ground;
                    if (judge.OnRoad(l.Foot.X, l.Foot.Z)) On(kind, l.Foot);
                    if (l.Deck && CmdArgs.Has("--kerbroadwhy") && judge.OnRoad(l.Foot.X, l.Foot.Z)) rows.Add("why " + Under(roads, l.Foot));
                }
                foreach (var t in stand.StreetTrees ?? [])
                {
                    string kind = $"tree {t.Source}";
                    Count(kind);
                    if (ground.OnRoad(t.X, t.Z)) On(kind, new Vector3(t.X, float.IsNaN(t.Y) ? 0 : t.Y, t.Z));
                }
                foreach (var p in roads.PointProps)
                {
                    string kind = $"sign {p.Type}";
                    Count(kind);
                    if (ground.OnRoad(p.X, p.Z)) On(kind, new Vector3(p.X, p.Y, p.Z));
                }
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failed) <= 5) GD.Print($"[kerbroadcheck] {key}: {e.Message}");
            }
        });
        var inv = CultureInfo.InvariantCulture;
        GD.Print(string.Create(inv, $"[kerbroadcheck] {counts.GetValueOrDefault("leaves")} leaves of {keys.Count} from {dir}{(KerbSlots.ByWidth ? ", slots by the plain width (before #3335)" : "")}, {failed} failed, {clock.Elapsed.TotalSeconds:F0} s"));
        foreach (var kind in counts.Keys.Where(k => k != "leaves" && !k.EndsWith(" on the road")).OrderBy(k => k))
            GD.Print(string.Create(inv, $"[kerbroadcheck]   {kind,-28} {counts[kind],7}, on the road {counts.GetValueOrDefault(kind + " on the road"),5}"));
        foreach (var r in rows.OrderBy(r => r)) GD.Print("[kerbroadcheck] " + r);
        int bad = counts.Where(c => c.Key.EndsWith(" on the road") && (c.Key.StartsWith("lamp") || c.Key.StartsWith("tree"))).Sum(c => c.Value);
        bool ok = failed == 0 && bad == 0;
        GD.Print($"RESULT kerbroadcheck {(ok ? "PASS" : "FAIL")}: {bad} lamps and street trees on the road");
        return ok ? 0 : 1;
    }

    /// <summary>The layer of the street bridge whose deck edge runs nearest a deck lamp's foot: the deck it stands on.</summary>
    private static int DeckLayer(RoadTile roads, Vector3 p)
    {
        int layer = 1;
        float best = float.MaxValue;
        foreach (var s in roads.Segments)
        {
            if ((s.Flags & RoadFlags.Bridge) == 0 || s.Attributes.Layer <= 0 || !KerbSlots.IsStreet(s.Class)) continue;
            for (int i = 0; i + 5 < s.Points.Length; i += 3)
            {
                var near = Geometry2D.GetClosestPointToSegment(new Vector2(p.X, p.Z), new Vector2(s.Points[i], s.Points[i + 2]), new Vector2(s.Points[i + 3], s.Points[i + 5]));
                float edge = Mathf.Abs(near.DistanceTo(new Vector2(p.X, p.Z)) - s.Width * 0.5f - StreetLightPlan.BridgeEdge);
                if (edge < best) (best, layer) = (edge, s.Attributes.Layer);
            }
        }
        return layer;
    }

    /// <summary><c>--kerbroadwhy</c>: which pieces a point is on by their plain width, layer and bridge flag; which junction cores hold it.</summary>
    private static string Under(RoadTile roads, Vector3 p)
    {
        var sb = new System.Text.StringBuilder(string.Create(CultureInfo.InvariantCulture, $"at {p.X:F1},{p.Y:F1},{p.Z:F1}:"));
        for (int si = 0; si < roads.Segments.Count; si++)
        {
            var s = roads.Segments[si];
            if ((s.Flags & RoadFlags.Tunnel) != 0) continue;
            for (int i = 0; i + 5 < s.Points.Length; i += 3)
            {
                var near = Geometry2D.GetClosestPointToSegment(new Vector2(p.X, p.Z), new Vector2(s.Points[i], s.Points[i + 2]), new Vector2(s.Points[i + 3], s.Points[i + 5]));
                float d = near.DistanceTo(new Vector2(p.X, p.Z));
                if (d > s.Width * 0.5f + 1.5f) continue;
                sb.Append(string.Create(CultureInfo.InvariantCulture, $" seg {si} {s.Class} layer {s.Attributes.Layer}{((s.Flags & RoadFlags.Bridge) != 0 ? " bridge" : "")} {d:F2} of {s.Width * 0.5f:F2};"));
                break;
            }
        }
        for (int ji = 0; ji < roads.Junctions.Count; ji++)
        {
            var j = roads.Junctions[ji];
            var poly = new Vector2[j.VertexCount];
            for (int i = 0; i < j.VertexCount; i++) poly[i] = new Vector2(j.Vertices[i * 3], j.Vertices[i * 3 + 2]);
            if (Geometry2D.IsPointInPolygon(new Vector2(p.X, p.Z), poly)) sb.Append($" junction {ji} layer {j.Layer};");
        }
        foreach (var t in roads.Transitions) if (roads.Segments.IndexOf(t.Segment) is var ti and >= 0 && sb.ToString().Contains($" seg {ti} ")) sb.Append($" transition on {ti};");
        return sb.ToString();
    }

    private static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>The class of the road whose middle line runs nearest: which street a thing stands on.</summary>
    private static string ClassAt(RoadTile roads, float x, float z)
    {
        float best = float.MaxValue;
        var name = "";
        foreach (var s in roads.Segments)
        {
            if (s.Class is RoadClass.Path or RoadClass.Railway or >= RoadClass.Unknown || (s.Flags & RoadFlags.Tunnel) != 0) continue;
            for (int i = 0; i + 5 < s.Points.Length; i += 3)
            {
                var near = Geometry2D.GetClosestPointToSegment(new Vector2(x, z), new Vector2(s.Points[i], s.Points[i + 2]), new Vector2(s.Points[i + 3], s.Points[i + 5]));
                float d = near.DistanceSquaredTo(new Vector2(x, z));
                if (d < best) (best, name) = (d, s.Class.ToString());
            }
        }
        return name;
    }
}
