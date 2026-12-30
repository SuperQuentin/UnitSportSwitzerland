using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Airports.Landside;

/// <summary>
/// <c>--landsideplans DIR --landsidefixture FIXTURES</c> (#3386): writes into the roads of the unit tests (<c>airport_roads_ICAO.json.gz</c>)
/// what a region's leaves hold beside them: lanes beyond a road's width, the ground by the large roads, railings and walls. The roads stay.
/// </summary>
public static class RoadFixture
{
    public static bool Write(string dir, AirportSite site, string fixtures, Action<string> say)
    {
        string path = Path.Combine(fixtures, $"airport_roads_{site.Code}.json.gz");
        if (!File.Exists(path)) { say($"[landsidefixture] {site.Code}: no {path}"); return true; }
        JsonNode root;
        using (var z = new GZipStream(File.OpenRead(path), CompressionMode.Decompress)) root = JsonNode.Parse(z)!;
        var leaves = EarthLeaves.Region(LeafStore.Open(dir));
        var kerb = site.Landside.Kerbs.Where(k => k.Line.Count > 1).OrderBy(k => Math.Abs(k.Layer)).ThenByDescending(k => SiteGeometry.Length(k.Line)).First();
        var middle = AccessWalks.Along(kerb.Line, SiteGeometry.Length(kerb.Line) / 2).At;
        var read = new HashSet<CubeKey>();
        var near = LandsideReader.ReadRoads(site, middle, RoadSignPlan.Reach, leaves.RoadsOf, read, leaves.HeightsOf);
        var far = LandsideReader.Follow(site, middle, RoadSignPlan.Further, leaves.RoadsOf, read, near.Roads, leaves.HeightsOf);
        bool ok = Put(root["near"], near, "near");
        if (root["far"] is { } further) ok &= Put(further, far, "far");
        if (!ok) return false;
        using (var z = new GZipStream(File.Create(path), CompressionLevel.SmallestSize)) z.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
        say($"[landsidefixture] {site.Code}: {new FileInfo(path).Length / 1024} KB");
        return true;

        bool Put(JsonNode? part, AccessNetwork now, string name)
        {
            var roads = part!["roads"]!.AsArray().Select(r => new AccessRoad(Line(r![7]!.AsArray()), (RoadClass)(int)r[0]!, (float)r[1]!, 0, (int)r[3]!, Tunnel: ((int)r[4]! & 2) != 0)).ToList();
            // (a region built anew has other roads: then the whole file is to be made again)
            int same = roads.Count(r => now.Roads.Any(n => n.Class == r.Class && n.Line[0].DistanceTo(r.Line[0]) < 0.3 && n.Line[^1].DistanceTo(r.Line[^1]) < 0.3));
            say($"[landsidefixture] {site.Code} {name}: {same} of {roads.Count} roads are the region's");
            if (same < roads.Count * 0.95) return false;

            var paving = new JsonArray();
            foreach (var q in now.Paving)
            {
                var at = SiteGeometry.Centroid(q.Ring);
                if (!roads.Any(r => r.Layer == q.Layer && SiteGeometry.NearestOnLine(r.Line, at).Distance < r.Width / 2 + 5)) continue;
                var (ring, x, y) = (new JsonArray(), 0, 0);
                foreach (var c in q.Ring) { ring.Add(Dm(c.X) - x); ring.Add(Dm(c.Y) - y); (x, y) = (Dm(c.X), Dm(c.Y)); }
                paving.Add(new JsonArray(q.Layer, ring));
            }

            var cells = roads.Where(AccessSight.Matters).SelectMany(AccessSight.Along).ToHashSet();
            var rows = new JsonArray();
            foreach (var row in cells.Where(now.Sight.Cells.ContainsKey).GroupBy(c => c.Y).OrderBy(g => g.Key))
            {
                JsonArray? line = null;
                var (last, up) = (0, 0);
                foreach (var c in row.OrderBy(c => c.X))
                {
                    if (line == null || c.X != last + 1) { rows.Add(line = new JsonArray(c.X, c.Y)); up = 0; }
                    int dm = Dm(now.Sight.Cells[c]);
                    line.Add(dm - up);
                    (last, up) = (c.X, dm);
                }
            }

            var screens = new JsonArray();
            foreach (var w in now.Sight.Screens)
                if (cells.Contains(((int)Math.Round(w.A.X / AccessSight.Cell), (int)Math.Round(w.A.Y / AccessSight.Cell))))
                    screens.Add(new JsonArray(Dm(w.A.X), Dm(w.A.Y), Dm(w.B.X) - Dm(w.A.X), Dm(w.B.Y) - Dm(w.A.Y), Dm(w.TopA), Dm(w.TopB)));
            (part["paving"], part["ground"], part["screens"]) = (paving, rows, screens);
            say($"[landsidefixture] {site.Code} {name}: {paving.Count} pieces of paving, {cells.Count} cells of ground, {screens.Count} of railings and walls");
            return true;
        }

        static int Dm(double metres) => (int)Math.Round(metres * 10);
        static List<SitePoint> Line(JsonArray a)
        {
            var (list, x, y) = (new List<SitePoint>(), 0, 0);
            for (int i = 0; i + 1 < a.Count; i += 2) { (x, y) = (x + (int)a[i]!, y + (int)a[i + 1]!); list.Add(new(x / 10.0, y / 10.0)); }
            return list;
        }
    }
}
