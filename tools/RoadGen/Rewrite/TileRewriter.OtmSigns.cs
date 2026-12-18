namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Network;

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

    /// <summary>A sign of an approach's own stands this far behind its stop bar (the give-way sign's spacing, #121), m.</summary>
    private const double SignBehindBar = 2.0;

    /// <summary>
    /// A junction's signs under the Ontario set (#2223, from #2231's control <paramref name="d"/>): each give-way spot of a stopping
    /// or yielding approach gets the hint of its sign (STOP, STOP with ALL-WAY under an all-way stop, YIELD), an approach that
    /// stops without one (the through road of an all-way stop) gets a spot of its own, and a lit approach with
    /// <see cref="ArmFlags.NoTurnOnRedSign"/> one for its NO RIGHT TURN ON RED (on its mast-arm pole, <c>FarSideHeads</c>). A Swiss
    /// junction is left as it is.
    /// </summary>
    private static void OtmSignHints(Junction junction, RoadNetwork net, PriorityPlanner.Plan plan, ControlPlanner.Decision d, RulesProfile rules)
    {
        if (rules.Signs != SignSet.OntarioOtm) return;
        foreach (var a in d.Arms)
        {
            if (!a.Approach) continue;
            byte hint = a.Control switch
            {
                ArmControl.Stop => d.Kind == JunctionControl.AllWayStop ? OtmSigns.HintAllWay : OtmSigns.HintStop,
                ArmControl.Yield => OtmSigns.HintYield,
                _ => 0,
            };
            if (hint != 0)
            {
                bool found = false;
                for (int i = 0; i < plan.Signs.Count; i++)
                {
                    var s = plan.Signs[i];
                    if (s.LinkId != a.LinkId || s.Type != PointPropType.YieldSign) continue;
                    plan.Signs[i] = s with { Variant = OtmSigns.Hinted(s.Variant, hint) };
                    found = true;
                }
                if (!found && SpotFor(junction, net, a, hint) is { } spot) plan.Signs.Add(spot);
            }
            if ((a.Flags & ArmFlags.NoTurnOnRedSign) != 0 && SpotFor(junction, net, a, OtmSigns.HintNoTurnOnRed) is { } red) plan.Signs.Add(red);
        }
    }

    /// <summary>An approach's sign spot on its right, behind its stop bar, as the priority plan places a give-way sign (#121).</summary>
    private static PriorityPlanner.SignSpot? SpotFor(Junction junction, RoadNetwork net, ControlPlanner.ArmDecision a, byte hint)
    {
        foreach (var arm in junction.Arms)
        {
            if (arm.LinkId != a.LinkId || PriorityPlanner.EndAt(net, junction, arm) != a.End) continue;
            if (InfoOf(net.Links[arm.LinkId]) is not { } info) return null;
            var u = Vec2.FromHeading(arm.OutwardHeading);
            var right = u.Perp;   // the approaching driver's right (they drive along -u)
            double h = arm.HalfWidth;
            bool urban = info.Attributes.Has(RoadAttrFlags.Urban);
            byte size = urban && info.Class >= RoadClass.Minor ? RoadSigns.Small : RoadSigns.Normal;
            double lateral = h + RoadSigns.Clearance(urban) + RoadSigns.Side(PointPropType.YieldSign, size) * 0.5;
            var road = junction.Centre + u * (Math.Max(a.StopAt, arm.Trim) + SignBehindBar);
            var sidewalk = a.End == LinkEnd.End ? info.Attributes.Right : info.Attributes.Left;
            return new PriorityPlanner.SignSpot(a.LinkId, PointPropType.YieldSign, OtmSigns.Hinted(size, hint), road + right * lateral, u,
                road + right * h, sidewalk.OuterDm / 10.0 > lateral - h);
        }
        return null;
    }
}
