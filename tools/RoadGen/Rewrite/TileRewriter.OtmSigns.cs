namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

public static partial class TileRewriter
{
    /// <summary>
    /// A tile's junction signs in its profile's sign set (#2223, <see cref="OtmSigns.Translate"/>): run once every sign is
    /// placed (nothing indexes the list after this). The Swiss set changes nothing. A sign on a pole of its own takes the new
    /// plate's height over the set's lower edge; one on a signal pole keeps its top.
    /// </summary>
    private static void ProfileSigns(List<RoadPointProp> props, TileId tile)
    {
        var set = Plane.Rules(tile).Signs;
        if (set == SignSet.SwissSsv) return;
        for (int i = props.Count - 1; i >= 0; i--)
        {
            var p = props[i];
            if (OtmSigns.Translate(p.Type, p.Variant, set) is not { } to) { props.RemoveAt(i); continue; }
            var (type, variant) = to;
            if (type == p.Type && variant == p.Variant) continue;
            float height = (p.Flags & PropFlags.OnSignalPole) != 0 || type != PointPropType.OtmSign ? p.Height : OtmSigns.Height(variant);
            props[i] = p with { Type = type, Variant = variant, Height = height };
        }
    }
}
