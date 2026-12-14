using Godot;
using UnitSport.Terrain.Format;
using Hand = UnitSport.Terrain.Format.SwitchHand;

namespace UnitSport.Terrain.Rail;

/// <summary>
/// A road tile's switches, crossings and buffer stops (#2087), from #2063's <c>RNOD</c> records (<see cref="RoadTile.Switches"/>):
/// the models of <see cref="RailSwitch"/> and <see cref="RailStation.BufferStop"/> placed in the tile's mesh, in its local frame
/// (x east, y up, z south), built once with the tile. The tracks' rails run on through every node uncut (#2063 phase 2), so a
/// switch adds only what they lack (<c>trackRails: false</c>): wing and check rails, the frog's casting, the point machine and
/// the blades. The blades lie set for the straight route until #71 throws them (by <see cref="RoadSwitch.SwitchId"/>); they are
/// in the tile's mesh, not nodes, until then.
///
/// <para>
/// The frame: the toe at the origin, the trunk along +z into the switch (<see cref="RoadSwitch.DirX"/>/<see cref="RoadSwitch.DirZ"/>),
/// +x a train's left (up × the direction), the track line at y 0. The toe is <see cref="RoadSwitch.ToeM"/> back from the node
/// (OSM's), else the frog <see cref="RoadSwitch.FrogM"/> on along the straight leg less √(2·R·g), the model's toe-to-frog
/// (no OSM node: TLM's split point is not where the blades start). A record without a radius is an R 190 m turnout (#2063:
/// slips have none yet).
/// </para>
/// </summary>
public static class RailSwitchBuilder
{
    /// <summary>The radius taken where a record has none (m): the SBB's smallest turnout, the usual slip.</summary>
    public const float DefaultRadius = 190f;

    private static readonly Dictionary<(SwitchKind, Hand, int, bool, int), (RailParts Parts, Aabb Box)> Cache = new();

    public static void Append(RoadTile tile, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        foreach (var sw in tile.Switches)
            if (Placed(sw) is { } placed)
                placed.Parts.AppendTo(placed.Frame, vertices, colors, uvs, uv2s, indices);
    }

    /// <summary>A record's parts (in the model's frame) and where they go in the tile; null for a kind not drawn (a three-way).</summary>
    public static (RailParts Parts, Transform3D Frame)? Placed(RoadSwitch sw)
    {
        var dir = new Vector3(sw.DirX, 0, sw.DirZ);
        if (dir.LengthSquared() < 1e-6f) return null;
        dir = dir.Normalized();
        var left = Vector3.Up.Cross(dir);
        var node = new Vector3(sw.X, sw.Y, sw.Z);
        bool metre = sw.Gauge < 1.2f;
        float radius = sw.RadiusM > 1f ? sw.RadiusM : DefaultRadius;
        switch (sw.Kind)
        {
            case SwitchKind.Turnout when sw.Hand != Hand.None:
            {
                float toe = sw.ToeM > 0f ? -sw.ToeM : sw.FrogM - RailSwitch.FrogDistance(radius, RailGeometry.Gauge(metre));
                var parts = Parts(SwitchKind.Turnout, sw.Hand, radius, metre, 0, () =>
                {
                    var m = RailSwitch.Turnout(radius, sw.Hand == Hand.Left ? SwitchHand.Left : SwitchHand.Right, metre, trackRails: false);
                    return WithBlades(m);
                });
                return (parts, new Transform3D(new Basis(left, Vector3.Up, dir), node + dir * toe));
            }
            case SwitchKind.Diamond:
            case SwitchKind.DoubleSlip:
            case SwitchKind.SingleSlip:
            {
                if (CrossingAngle(sw, dir, left) is not { } angle) return null;
                int deg10 = Mathf.RoundToInt(angle * 1800f / Mathf.Pi);   // the cache's key: tenths of a degree
                var parts = Parts(sw.Kind, Hand.None, radius, metre, deg10, () => WithBlades(sw.Kind == SwitchKind.Diamond
                    ? RailSwitch.Diamond(angle, metre, trackRails: false)
                    : RailSwitch.DoubleSlip(angle, radius, metre, trackRails: false)));
                return (parts, new Transform3D(new Basis(left, Vector3.Up, dir), node));
            }
            case SwitchKind.BufferStop:
                return (Parts(SwitchKind.BufferStop, Hand.None, 0, metre, 0, () => RailStation.BufferStop(metre, trackRails: false)),
                    new Transform3D(new Basis(left, Vector3.Up, dir), node));
            default:
                return null;
        }
    }

    /// <summary>
    /// The angle (radians, + towards the left) from the first straight route (legs 0-1, along <paramref name="dir"/>) to the
    /// second (legs 2-3), from the legs' far points; null without four legs.
    /// </summary>
    public static float? CrossingAngle(RoadSwitch sw, Vector3 dir, Vector3 left)
    {
        if (sw.Legs.Length < 4) return null;
        var b = new Vector3(sw.Legs[3].FarX - sw.Legs[2].FarX, 0, sw.Legs[3].FarZ - sw.Legs[2].FarZ);
        if (b.LengthSquared() < 1e-4f) return null;
        b = b.Normalized();
        if (b.Dot(dir) < 0) b = -b;
        return Mathf.Atan2(b.Dot(left), b.Dot(dir));
    }

    private static RailParts Parts(SwitchKind kind, Hand hand, float radius, bool metre, int extra, Func<RailParts> make)
    {
        var key = (kind, hand, Mathf.RoundToInt(radius), metre, extra);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var hit)) return hit.Parts;
        }
        var parts = make();
        lock (Cache) Cache[key] = (parts, parts.Bounds());
        return parts;
    }

    /// <summary>The fixed parts and the blades set for the straight route (until #71 throws them), as one parts list.</summary>
    public static RailParts WithBlades(SwitchModel m)
    {
        var all = new RailParts();
        all.AddRange(m.Fixed);
        foreach (var b in m.Blades)
        {
            // straight route: a blade closed for the diverging one stands open
            float yaw = b.ClosedWhenDiverging ? b.Swing : 0f;
            all.AddRange(b.Parts.Moved(new Transform3D(new Basis(Vector3.Up, yaw), b.Heel)));
        }
        return all;
    }
}
