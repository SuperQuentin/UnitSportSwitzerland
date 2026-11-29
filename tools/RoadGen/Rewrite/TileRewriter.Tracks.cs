namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;

/// <summary>Separate tracks (#2063 phase 2): every rail line one track, before anything reads the lines (<see cref="RailTracks"/>).</summary>
public static partial class TileRewriter
{
    /// <summary>
    /// Replaces each planned rail line's segment by its decision (flags, width, <see cref="RoadSegment.Rail"/>) and appends the
    /// generated partners as lines of their own. The lines are on <see cref="BlockFrame.Lines"/>; only samples on the
    /// <paramref name="context"/> tiles count.
    /// </summary>
    private static void PlanTracks(List<CrossSectionPlanner.Line> lines, HashSet<TileId> context, OsmRailReader? osm, RailTracks.Stats stats)
    {
        var index = new List<int>();
        var inputs = new List<RailTracks.Input>();
        for (int k = 0; k < lines.Count; k++)
        {
            var line = lines[k];
            if (!RailTracks.Handles(line.Segment) || line.Segment.PointCount < 2) continue;
            index.Add(k);
            inputs.Add(new RailTracks.Input(line.Segment, PlanOf(line.Segment, line.Tile), line.Write));
        }
        if (inputs.Count == 0) return;

        var (decisions, generated) = RailTracks.Plan(inputs, p => context.Contains(Plane.TileAt(p.X, p.Y)), stats);
        for (int n = 0; n < index.Count; n++)
        {
            var line = lines[index[n]];
            var seg = line.Segment;
            var d = decisions[n];
            var rail = WithSource(d.Rail, line, osm, stats);
            lines[index[n]] = new CrossSectionPlanner.Line
            {
                Tile = line.Tile, Key = line.Key, Write = line.Write,
                Segment = new RoadSegment
                {
                    Class = seg.Class, Surface = seg.Surface, Flags = d.Flags, Width = d.Width, Points = seg.Points,
                    Attributes = seg.Attributes, Rail = rail,
                },
            };
        }
        foreach (var g in generated)
        {
            var axis = lines[index[g.Of]];
            var from = axis.Segment;
            var points = new float[g.Plan.Count * 3];
            double west = Plane.West(axis.Tile), north = Plane.North(axis.Tile);
            for (int i = 0; i < g.Plan.Count; i++)
            {
                points[i * 3] = (float)(g.Plan[i].X - west);
                points[i * 3 + 1] = from.Points[Math.Min(i, from.PointCount - 1) * 3 + 1];   // the axis' height beside it
                points[i * 3 + 2] = (float)(north - g.Plan[i].Y);
            }
            lines.Add(new CrossSectionPlanner.Line
            {
                Tile = axis.Tile, Key = null, Write = axis.Write,
                Segment = new RoadSegment
                {
                    Class = from.Class, Surface = from.Surface, Flags = g.Flags, Width = g.Width, Points = points,
                    Attributes = from.Attributes,
                    // a generated partner is a track of its own: its id from the axis' and a mark
                    Rail = g.Rail with { TrackId = axis.Key is { } ak ? TrackId(ak.Uuid, ak.Part, "partner") : 0 },
                },
            });
        }
    }

    /// <summary>
    /// The record with what the sources say (#2063 phase 3): OSM's role (<c>service</c>, else <c>usage</c>), speed and track number
    /// from the <c>osm_rail.tsv</c> row covering the line most, TLM's siding flag where OSM gives no role, and the track's id from
    /// its TLM row (every piece of one row the same id).
    /// </summary>
    private static RoadRail WithSource(RoadRail rail, CrossSectionPlanner.Line line, OsmRailReader? osm, RailTracks.Stats stats)
    {
        if (line.Key is not { } key) return rail;
        rail = rail with { TrackId = TrackId(key.Uuid, key.Part) };
        double length = Polyline.Length(PlanOf(line.Segment, line.Tile));
        var row = osm?.Best(key.Uuid, key.Part, key.FromM, key.FromM + length);
        var role = row?.Role ?? RailRole.Unknown;
        if (role == RailRole.Unknown && line.Segment.Attributes.Has(RoadAttrFlags2.RailSiding)) role = RailRole.Siding;
        if (role != RailRole.Unknown) rail = rail with { Role = role };
        if (row is not null)
        {
            rail = rail with
            {
                Flags = rail.Flags | RailFlags.Osm,
                MaxKmh = (byte)Math.Clamp(row.MaxKmh, 0, 255),
                TrackRef = row.TrackRef.Length > 0 ? row.TrackRef : null,
            };
            if (line.Write)
            {
                stats.OsmLines++;
                stats.OsmKm += length / 1000;
                if (rail.TrackRef is not null) stats.TrackRefs++;
                if (rail.MaxKmh > 0) stats.Speeds++;
            }
        }
        if (line.Write) stats.Roles[(int)rail.Role]++;
        return rail;
    }

    /// <summary>A track's id from its TLM row (FNV-1a 64 of uuid, part and a mark): the same in every tile and block.</summary>
    public static ulong TrackId(string uuid, int part, string mark = "")
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in uuid + "|" + part.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + mark)
        {
            h ^= c;
            h *= 1099511628211UL;
        }
        return h == 0 ? 1 : h;
    }

    /// <summary>
    /// Ties each leg of the tile's switches (#2063 phase 4) to the tile's rail segment that starts or ends at the node (within
    /// 0.15 m) and leaves it toward the leg's far point; a leg whose segment lies in another tile keeps -1.
    /// </summary>
    private static void ResolveSwitchLegs(RoadTile tile)
    {
        if (tile.Switches.Count == 0) return;
        foreach (var sw in tile.Switches)
            sw.Legs = sw.Legs.Select(leg =>
            {
                float fx = leg.FarX - sw.X, fz = leg.FarZ - sw.Z, fl = MathF.Sqrt(fx * fx + fz * fz);
                if (fl < 1e-3f) return leg with { Segment = -1 };
                int best = -1;
                bool atStart = leg.AtStart;
                float bestCos = 0.9f;
                for (int i = 0; i < tile.Segments.Count; i++)
                {
                    var seg = tile.Segments[i];
                    if (seg.Class != RoadClass.Railway || seg.PointCount < 2) continue;
                    var p = seg.Points;
                    foreach (bool start in (ReadOnlySpan<bool>)[true, false])
                    {
                        int a = start ? 0 : seg.PointCount - 1, b = start ? 1 : seg.PointCount - 2;
                        float ex = p[a * 3] - sw.X, ez = p[a * 3 + 2] - sw.Z;
                        if (ex * ex + ez * ez > 0.15f * 0.15f) continue;
                        float dx = p[b * 3] - p[a * 3], dz = p[b * 3 + 2] - p[a * 3 + 2], dl = MathF.Sqrt(dx * dx + dz * dz);
                        if (dl < 1e-4f) continue;
                        float cos = (dx * fx + dz * fz) / (dl * fl);
                        if (cos > bestCos) (bestCos, best, atStart) = (cos, i, start);
                    }
                }
                return leg with { Segment = best, AtStart = atStart };
            }).ToArray();
    }

    /// <summary>A segment's points on the plane (tile-local x, z to east, north).</summary>
    private static List<Vec2> PlanOf(RoadSegment seg, TileId tile)
    {
        double west = Plane.West(tile), north = Plane.North(tile);
        var plan = new List<Vec2>(seg.PointCount);
        for (int i = 0; i < seg.PointCount; i++) plan.Add(new Vec2(west + seg.Points[i * 3], north - seg.Points[i * 3 + 2]));
        return plan;
    }
}
