namespace UnitSport.Tools.RoadGen.Design;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// What two builds of a tile disagree on (#2077, <c>--design-check</c>'s failures): the sections whose bytes differ, their record
/// counts, and the first records found in one only (each section encoded alone, records compared by their own bytes).
/// </summary>
public static class TileDiff
{
    public static string Describe(RoadTile a, RoadTile b, int records = 4)
    {
        var parts = new List<string>();
        foreach (var w in Sections)
            if (!Encode(Only(a, w)).AsSpan().SequenceEqual(Encode(Only(b, w)))) parts.Add(w);
        parts.Add(string.Create(CultureInfo.InvariantCulture,
            $"(segments {a.Segments.Count}/{b.Segments.Count}, junctions {a.Junctions.Count}/{b.Junctions.Count}, paint {a.Paint.Count}/{b.Paint.Count}, area {a.AreaProps.Count}/{b.AreaProps.Count}, point {a.PointProps.Count}/{b.PointProps.Count}, signals {a.Signals.Count}/{b.Signals.Count}, lanes {a.Approaches.Count}/{b.Approaches.Count}, paths {a.JunctionPaths.Count}/{b.JunctionPaths.Count})"));
        void Records<T>(string name, List<T> l, List<T> r, Func<T, string> what, Func<T, RoadTile> alone)
        {
            var ls = l.Select(x => (What: what(x), Bytes: Convert.ToBase64String(Encode(alone(x))))).ToList();
            var rs = r.Select(x => (What: what(x), Bytes: Convert.ToBase64String(Encode(alone(x))))).ToList();
            var lset = ls.Select(x => x.Bytes).ToHashSet();
            var rset = rs.Select(x => x.Bytes).ToHashSet();
            foreach (var x in ls.Where(x => !rset.Contains(x.Bytes)).Take(records)) parts.Add($"\n      - {name} {x.What}");
            foreach (var x in rs.Where(x => !lset.Contains(x.Bytes)).Take(records)) parts.Add($"\n      + {name} {x.What}");
            if (lset.SetEquals(rset) && !ls.Select(x => x.Bytes).SequenceEqual(rs.Select(x => x.Bytes))) parts.Add($"\n      {name}: the same records in another order");
        }
        var inv = CultureInfo.InvariantCulture;
        Records("segment", a.Segments, b.Segments, x => string.Create(inv, $"{x.Class} {x.PointCount} points from {x.Points[0]:F1},{x.Points[2]:F1} w {x.Width}"),
            x => new RoadTile { Id = a.Id, Segments = [x] });
        Records("area", a.AreaProps, b.AreaProps, x => string.Create(inv, $"{x.Type}/{x.Variant} {x.Vertices.Length / 3} vertices from {x.Vertices[0]:F1},{x.Vertices[2]:F1}"),
            x => new RoadTile { Id = a.Id, Segments = [], AreaProps = [x] });
        Records("paint", a.Paint, b.Paint, x => string.Create(inv, $"{x.Shape}/{x.Type}/{x.Variant} {x.Vertices.Length / 3} vertices from {x.Vertices[0]:F1},{x.Vertices[2]:F1}"),
            x => new RoadTile { Id = a.Id, Segments = [], Paint = [x] });
        Records("point", a.PointProps, b.PointProps, x => string.Create(inv, $"{x.Type}/{x.Variant} at {x.X:F1},{x.Z:F1}"),
            x => new RoadTile { Id = a.Id, Segments = [], PointProps = [x] });
        return string.Join(" ", parts);
    }

    private static readonly string[] Sections = ["segments", "junctions", "paint", "point", "linear", "area", "signals", "lanes", "parking", "paths", "catenary"];

    private static RoadTile Only(RoadTile t, string what) => new()
    {
        Id = t.Id, Flags = t.Flags, Segments = what == "segments" ? t.Segments : [], Junctions = what == "junctions" ? t.Junctions : [],
        Paint = what == "paint" ? t.Paint : [], PointProps = what == "point" ? t.PointProps : [], LinearProps = what == "linear" ? t.LinearProps : [],
        AreaProps = what == "area" ? t.AreaProps : [], Signals = what == "signals" ? t.Signals : [], Approaches = what == "lanes" ? t.Approaches : [],
        Parking = what == "parking" ? t.Parking : [], JunctionPaths = what == "paths" ? t.JunctionPaths : [],
        CatenarySupports = what == "catenary" ? t.CatenarySupports : [], CatenaryWires = what == "catenary" ? t.CatenaryWires : [],
    };

    private static byte[] Encode(RoadTile t)
    {
        using var ms = new MemoryStream();
        RoadCodec.Encode(t, ms);
        return ms.ToArray();
    }
}
