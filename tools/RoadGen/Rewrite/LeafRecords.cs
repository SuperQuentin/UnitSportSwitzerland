namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// A road tile's records between the stage's tile-local frame on a work frame (<see cref="FrameUnits"/>: a
/// plane-aligned square round the leaf, y the height above sea level) and the leaf's own anchor frame (x east,
/// y up, z south at the leaf's centre, as every leaf section holds its features) (#1507, G2 B3 4b). Every
/// position goes through the leaf's <see cref="LeafTransform"/> (<see cref="LeafTransform.PlaneToLocal"/> /
/// <see cref="LeafTransform.LocalToPlane"/>), every heading through its Jacobian at that point; widths,
/// offsets and stations along a line are metres in both (the plane is true to 3 ppm).
///
/// <para>
/// The tile is changed in place: point and vertex arrays are rewritten where they are (paint along a
/// segment, transitions, junction paths and conflict pairs hold references to them, which stay valid; an
/// array two records share is turned once), and the few init-only scalar positions (signals, overheads,
/// gantries, approaches, catenary supports, junction path ends) are set through their property setters.
/// </para>
/// </summary>
public static class LeafRecords
{
    /// <summary>The stage's finished tile into its leaf's anchor frame.</summary>
    public static void ToLeaf(RoadTile tile, FrameUnits units) =>
        Map(tile, new ToAnchor(units.TransformOf(tile.Id), units.West(tile.Id), units.North(tile.Id)));

    /// <summary>A leaf's records (its anchor frame) into the stage's tile-local frame of <paramref name="id"/>.</summary>
    public static void FromLeaf(RoadTile tile, FrameUnits units, TileId id) =>
        Map(tile, new FromAnchor(units.TransformOf(id), units.West(id), units.North(id)));

    /// <summary>A plane point and height above sea level from the stage's tile-local frame of <paramref name="id"/>.</summary>
    public static (double X, double Y) PlaneOf(FrameUnits units, TileId id, double x, double z) =>
        (units.West(id) + x, units.North(id) - z);

    /// <summary>
    /// A move of a road tile's records from one frame to another (#1509: the game's producers move tiles made in a
    /// source's own coordinates, LV95 or a course's, into leaves through it).
    /// </summary>
    public interface IMap
    {
        (float X, float Y, float Z) Point(float x, float y, float z);
        /// <summary>A heading about +Y, 0 facing −Z (north), at a point (before the move).</summary>
        float Godot(float heading, float x, float y, float z);
        /// <summary>An angle counter-clockwise from east (x), at a point (before the move).</summary>
        float Math(float angle, float x, float y, float z);
    }

    private sealed class ToAnchor(LeafTransform t, double west, double north) : IMap
    {
        public (float X, float Y, float Z) Point(float x, float y, float z)
        {
            var (lx, ly, lz) = t.PlaneToLocal(west + x, north - z, y);
            return ((float)lx, (float)ly, (float)lz);
        }

        public float Godot(float heading, float x, float y, float z)
        {
            var (dx, dz) = t.DirectionToLocal(west + x, north - z, -System.Math.Sin(heading), System.Math.Cos(heading), y);
            return (float)System.Math.Atan2(-dx, -dz);
        }

        public float Math(float angle, float x, float y, float z)
        {
            var (dx, dz) = t.DirectionToLocal(west + x, north - z, System.Math.Cos(angle), System.Math.Sin(angle), y);
            return (float)System.Math.Atan2(-dz, dx);
        }
    }

    private sealed class FromAnchor(LeafTransform t, double west, double north) : IMap
    {
        public (float X, float Y, float Z) Point(float x, float y, float z)
        {
            var (px, py, h) = t.LocalToPlane(x, y, z);
            return ((float)(px - west), (float)h, (float)(north - py));
        }

        public float Godot(float heading, float x, float y, float z)
        {
            var (px, py, h) = t.LocalToPlane(x, y, z);
            var (dx, dy) = t.DirectionToPlane(px, py, -System.Math.Sin(heading), -System.Math.Cos(heading), h);
            return (float)System.Math.Atan2(-dx, dy);
        }

        public float Math(float angle, float x, float y, float z)
        {
            var (px, py, h) = t.LocalToPlane(x, y, z);
            var (dx, dy) = t.DirectionToPlane(px, py, System.Math.Cos(angle), -System.Math.Sin(angle), h);
            return (float)System.Math.Atan2(dy, dx);
        }
    }

    /// <summary>Every position and heading of <paramref name="tile"/> through <paramref name="m"/>, in place.</summary>
    public static void Map(RoadTile tile, IMap m)
    {
        var done = new HashSet<float[]>(ReferenceEqualityComparer.Instance);
        void Triples(float[] a, int stride = 3)
        {
            if (!done.Add(a)) return;
            for (int k = 0; k + 2 < a.Length; k += stride)
            {
                if (float.IsNaN(a[k]) || float.IsNaN(a[k + 2])) continue;
                (a[k], a[k + 1], a[k + 2]) = m.Point(a[k], a[k + 1], a[k + 2]);
            }
        }
        /// a point's height after the move, for a height kept apart from its point (a structure's lower edge, a wire)
        float HeightAt(float x, float y, float z) => m.Point(x, y, z).Y;

        foreach (var s in tile.Segments) Triples(s.Points);
        foreach (var j in tile.Junctions) Triples(j.Vertices);
        foreach (var p in tile.Paint) Triples(p.Vertices);
        foreach (var l in tile.LinearProps) Triples(l.Points, 4);
        foreach (var a in tile.AreaProps) Triples(a.Vertices);
        for (int i = 0; i < tile.PointProps.Count; i++)
        {
            var p = tile.PointProps[i];
            var (x, y, z) = m.Point(p.X, p.Y, p.Z);
            tile.PointProps[i] = p with { X = x, Y = y, Z = z, Heading = m.Godot(p.Heading, p.X, p.Y, p.Z) };
        }
        foreach (var s in tile.Signals)
        {
            for (int i = 0; i < s.Poles.Count; i++)
            {
                var p = s.Poles[i];
                var (x, y, z) = m.Point(p.X, p.Y, p.Z);
                s.Poles[i] = p with
                {
                    X = x, Y = y, Z = z,
                    CarHeading = m.Godot(p.CarHeading, p.X, p.Y, p.Z), PedHeading = m.Godot(p.PedHeading, p.X, p.Y, p.Z),
                };
            }
            foreach (var o in s.Overheads)
            {
                var (ax, ay, az) = m.Point(o.X, o.Y, o.Z);
                var (bx, by, bz) = m.Point(o.EndX, o.EndY, o.EndZ);
                Set(o, (ax, ay, az, bx, by, bz), HeightAt(o.X, o.Bottom, o.Z), m.Godot(o.Heading, o.X, o.Y, o.Z));
            }
            foreach (var g in s.Gantries)
            {
                var (ax, ay, az) = m.Point(g.X, g.Y, g.Z);
                var (bx, by, bz) = m.Point(g.EndX, g.EndY, g.EndZ);
                Set(g, (ax, ay, az, bx, by, bz), HeightAt(g.X, g.Bottom, g.Z), m.Godot(g.Heading, g.X, g.Y, g.Z));
            }
            foreach (var c in s.ConflictLines) Triples(c.Points);
            Triples(s.Stops);
            var (sx, sy, sz) = m.Point(s.X, s.Y, s.Z);
            SetXyz(s, sx, sy, sz);
        }
        foreach (var a in tile.Approaches)
        {
            float heading = m.Math(a.Heading, a.X, a.Y, a.Z);
            var (x, y, z) = m.Point(a.X, a.Y, a.Z);
            SetXyz(a, x, y, z);
            Prop(a, nameof(RoadApproach.Heading), heading);
        }
        for (int i = 0; i < tile.Parking.Count; i++)
        {
            var b = tile.Parking[i];
            var (x, y, z) = m.Point(b.X, b.Y, b.Z);
            tile.Parking[i] = b with { X = x, Y = y, Z = z, Heading = m.Godot(b.Heading, b.X, b.Y, b.Z) };
        }
        foreach (var p in tile.JunctionPaths)
        {
            Triples(p.Points);
            Prop(p, nameof(RoadJunctionPath.From), End(p.From));
            Prop(p, nameof(RoadJunctionPath.To), End(p.To));
        }
        foreach (var c in tile.CatenarySupports)
        {
            var over = c.Over;
            var moved = new float[over.Length];
            for (int k = 0; k + 1 < over.Length; k += 2)
            {
                var (x, _, z) = m.Point(over[k], c.WireY, over[k + 1]);
                (moved[k], moved[k + 1]) = (x, z);
            }
            float wire = HeightAt(c.AX, c.WireY, c.AZ);
            var (ax, ay, az) = m.Point(c.AX, c.AY, c.AZ);
            var (bx, by, bz) = m.Point(c.BX, c.BY, c.BZ);
            foreach (var (name, v) in (ReadOnlySpan<(string, float)>)[(nameof(CatenarySupport.AX), ax), (nameof(CatenarySupport.AY), ay), (nameof(CatenarySupport.AZ), az),
                         (nameof(CatenarySupport.BX), bx), (nameof(CatenarySupport.BY), by), (nameof(CatenarySupport.BZ), bz), (nameof(CatenarySupport.WireY), wire)])
                Prop(c, name, v);
            c.Over = moved;
        }
        foreach (var w in tile.CatenaryWires) Triples(w.Points);
        // #2063 phase 4: switches, their direction turned with them, their legs' far points
        foreach (var sw in tile.Switches)
        {
            var (x, y, z) = m.Point(sw.X, sw.Y, sw.Z);
            var (x2, _, z2) = m.Point(sw.X + sw.DirX, sw.Y, sw.Z + sw.DirZ);
            float dl = MathF.Sqrt((x2 - x) * (x2 - x) + (z2 - z) * (z2 - z));
            (sw.X, sw.Y, sw.Z) = (x, y, z);
            if (dl > 1e-6f) (sw.DirX, sw.DirZ) = ((x2 - x) / dl, (z2 - z) / dl);
            sw.Legs = sw.Legs.Select(l =>
            {
                var (fx, fy, fz) = m.Point(l.FarX, l.FarY, l.FarZ);
                return l with { FarX = fx, FarY = fy, FarZ = fz };
            }).ToArray();
        }
        // #2063 phase 5: stations at their point, platforms' outlines (the edges' metres along their segments stay)
        foreach (var st in tile.Stations) (st.X, st.Y, st.Z) = m.Point(st.X, st.Y, st.Z);
        foreach (var pl in tile.Platforms) Triples(pl.Outline);
        // #2063 phase 6: signals at their point, their direction turned with them (the metres along their segment stay)
        foreach (var sg in tile.RailSignals)
        {
            var (x, y, z) = m.Point(sg.X, sg.Y, sg.Z);
            var (x2, _, z2) = m.Point(sg.X + sg.DirX, sg.Y, sg.Z + sg.DirZ);
            float dl = MathF.Sqrt((x2 - x) * (x2 - x) + (z2 - z) * (z2 - z));
            (sg.X, sg.Y, sg.Z) = (x, y, z);
            if (dl > 1e-6f) (sg.DirX, sg.DirZ) = ((x2 - x) / dl, (z2 - z) / dl);
        }

        // #2196: motorway signs at their feet, their facing turned with them (the panel's height is above its foot)
        foreach (var ms in tile.MotorwaySigns)
        {
            float heading = m.Godot(ms.Heading, ms.X, ms.Y, ms.Z);
            (ms.EndX, ms.EndY, ms.EndZ) = m.Point(ms.EndX, ms.EndY, ms.EndZ);
            (ms.X, ms.Y, ms.Z) = m.Point(ms.X, ms.Y, ms.Z);
            ms.Heading = heading;
        }

        JunctionPathEnd End(JunctionPathEnd e)
        {
            var (x, y, z) = m.Point(e.X, e.Y, e.Z);
            return e with { X = x, Y = y, Z = z };
        }
    }

    private static void Set<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T o,
        (float X, float Y, float Z, float EndX, float EndY, float EndZ) p, float bottom, float heading) where T : class
    {
        SetXyz(o, p.X, p.Y, p.Z);
        Prop(o, "EndX", p.EndX);
        Prop(o, "EndY", p.EndY);
        Prop(o, "EndZ", p.EndZ);
        Prop(o, "Bottom", bottom);
        Prop(o, "Heading", heading);
    }

    private static void SetXyz<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T o, float x, float y, float z)
        where T : class
    {
        Prop(o, "X", x);
        Prop(o, "Y", y);
        Prop(o, "Z", z);
    }


    /// <summary>
    /// Sets an init-only property of a record the stage built (the converter is its last writer). By <typeparamref name="T"/>,
    /// not the object's runtime type, so a trimmed build (the browser's, #2088) keeps the properties named here.
    /// </summary>
    internal static void Prop<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T o, string name, object value)
        where T : class => PropsOf<T>.Get(name).SetValue(o, value);

    private static class PropsOf<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PropertyInfo> Props = new();

        public static PropertyInfo Get(string name) =>
            Props.GetOrAdd(name, static n => typeof(T).GetProperty(n) ?? throw new MissingMemberException(typeof(T).Name, n));
    }
}
