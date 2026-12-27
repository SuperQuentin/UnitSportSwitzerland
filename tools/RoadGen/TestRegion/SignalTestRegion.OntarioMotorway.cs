using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Network;

namespace UnitSport.Tools.RoadGen.TestRegion;

/// <summary>
/// The Ontario zone's 400-series interchange (#2488, part of #2183): an east-west freeway across the zone's last two rows
/// (N 1330-1331), every tile under the <c>ontario</c> profile, so its ramp and gore markings, ramp signs, guide signs and terminal
/// signals are Ontario's (OTM Books 5, 6, 8, 11 and 15, docs/notes/tools/ontario-motorway.md). Two interchanges, each with a
/// 4-lane arterial on a bridge over the freeway:
/// <list type="bullet">
/// <item>a parclo A4 at <see cref="OntarioParcloE"/>: the Swiss highway network's parclo (#2372, #2381) turned onto the freeway,
/// only the exits at lights, the loops and the right-turn entrances free;</item>
/// <item>a diamond at <see cref="OntarioDiamondE"/>: each exit and entrance at one of two lit terminals (four-leg junctions).</item>
/// </list>
/// The interchanges are laid in the parclo's frame (x along the arterial, y along the freeway) turned a quarter clockwise: the
/// frame's north is the freeway's east, its east the arterial's south, so right-hand traffic stays right.
/// </summary>
public static partial class SignalTestRegion
{
    /// <summary>The freeway's centreline (N), and where it starts and ends (E).</summary>
    public const double OntarioFreewayN = 1331000, OntarioFreewayFromE = 2910020, OntarioFreewayToE = 2915980;

    /// <summary>The parclo A4's and the diamond's centres on the freeway (E): where their arterials cross it.</summary>
    public const double OntarioParcloE = 2911500, OntarioDiamondE = 2914000;
    /// <summary>The freeway carriageways' longest straight piece between two points (m).</summary>
    private const double FreewayStep = 50;

    /// <summary>A diamond's exits and entrances meet the freeway this far either side of its arterial (m).</summary>
    private const double DiamondRampY = 500;

    private static void OntarioMotorway(List<DesignRoad> lines, List<Junction> junctions)
    {
        const double half = CrossSectionPlanner.TlmHalfSeparation, rise = ParcloRise;
        const string Freeway = "Autobahn", Hls = "Hochleistungsstrasse", Bund = "Bund";

        // ---- the carriageways: eastbound south of the centreline, westbound north, each cut at the ramps' nodes
        const double pc = OntarioParcloE, dc = OntarioDiamondE, loop = ParcloLoopMerge;
        double[] eastCuts = [pc - 500, pc + loop, pc + 500, dc - DiamondRampY, dc + DiamondRampY];
        double[] westCuts = [pc + 500, pc - loop, pc - 500, dc + DiamondRampY, dc - DiamondRampY];
        void Carriageway(string id, double n, double from, double to, double[] cuts)
        {
            var at = cuts.Order().ToList();
            if (to < from) at.Reverse();
            var stations = new List<double> { from };
            stations.AddRange(at);
            stations.Add(to);
            // (a point every FreewayStep m at most: the region's traffic walks its roads node by node, #2381's endpoints past the
            // interchange's nodes, and a 1 km piece of two points would carry the walk straight to the freeway's far end)
            for (int k = 0; k + 1 < stations.Count; k++)
            {
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(stations[k + 1] - stations[k]) / FreewayStep));
                var pts = Enumerable.Range(0, steps + 1).Select(i => (stations[k] + (stations[k + 1] - stations[k]) * i / steps, n)).ToArray();
                lines.Add(Line($"{id}{k}", Freeway, Hls, Bund, pts, "motorway", Divided: true));
            }
        }
        Carriageway("ON-FE", OntarioFreewayN - half, OntarioFreewayFromE, OntarioFreewayToE, eastCuts);
        Carriageway("ON-FW", OntarioFreewayN + half, OntarioFreewayToE, OntarioFreewayFromE, westCuts);

        // the frame of an interchange centred at e: x along the arterial (south), y along the freeway (east)
        static Func<double, double, (double E, double N)> Frame(double e) => (x, y) => (e + y, OntarioFreewayN - x);
        static (double X, double Y)[] Turned(IEnumerable<(double X, double Y)> pts) => [.. pts.Select(p => (-p.X, -p.Y))];   // half round

        // the arterial: 2+2, on a bridge over the freeway, level on its embankments out to `level`, down to the ground by `foot`,
        // cut at the deck's ends and at each x in `cuts` (terminals, where ramps leave or join); drawn from north to south
        void Arterial(string id, Func<double, double, (double E, double N)> P, double level, double[] cuts)
        {
            double foot = level + 150, end = foot + 320;   // 150 m at 4.7 %
            lines.Add(Line(id + "N", "10m Strasse", "Durchgangsstrasse", "Kanton", [P(-end, 0), P(-foot, 0), P(-level, 0), P(-cuts[^1], 0)],
                "primary", Rows: [Row(0, end - cuts[^1], Lanes: "4")], Rise: [0, 0, rise, rise]));
            double[] xs = [.. cuts.Select(c => -c).Reverse(), -50, 50, .. cuts];
            for (int k = 0; k + 1 < xs.Length; k++)
                lines.Add(Line($"{id}{k}", "10m Strasse", "Durchgangsstrasse", "Kanton", [P(xs[k], 0), P(xs[k + 1], 0)], "primary",
                    Rows: [Row(0, xs[k + 1] - xs[k], Lanes: "4")], Structure: xs[k] == -50 ? "Bruecke" : null, Rise: [rise, rise]));
            lines.Add(Line(id + "S", "10m Strasse", "Durchgangsstrasse", "Kanton", [P(cuts[^1], 0), P(level, 0), P(foot, 0), P(end, 0)],
                "primary", Rows: [Row(0, end - cuts[^1], Lanes: "4")], Rise: [rise, rise, 0, 0]));
        }
        static Dictionary<string, string?> Open() => new() { ["W"] = null, ["E"] = null, ["S"] = null, ["N"] = null };

        // ---- the parclo A4: the Swiss parclo's quadrants, the exits at lights at +-TerminalX, the loops leaving the arterial at
        // +-LoopX and the right turns at +-RightTurnX, free
        {
            var P = Frame(pc);
            var (exit, loopRamp, loopGraded, right) = ParcloQuadrant(half);
            void Ramp(string id, string cls, IEnumerable<(double X, double Y)> pts, bool isExit, double graded = 0) =>
                DesignRamp(lines, id, cls, [.. pts.Select(p => P(p.X, p.Y))], isExit, rise, graded);
            Arterial("ON-PA", P, RightTurnX + 50, [LoopX, TerminalX, RightTurnX]);
            Ramp("ON-PXE", "Ausfahrt", exit, true);                       // eastbound exit, to the south terminal
            Ramp("ON-PLE", "Einfahrt", loopRamp, false, loopGraded);     // the southbound arterial's loop onto eastbound
            Ramp("ON-PRE", "Einfahrt", right, false);                    // the northbound arterial's right turn onto eastbound
            Ramp("ON-PXW", "Ausfahrt", Turned(exit), true);               // westbound exit, to the north terminal
            Ramp("ON-PLW", "Einfahrt", Turned(loopRamp), false, loopGraded);
            Ramp("ON-PRW", "Einfahrt", Turned(right), false);
            var (se, sn) = P(TerminalX, 0);
            var (ne, nn) = P(-TerminalX, 0);
            junctions.Add(new Junction("ON-J-parclo-south", se, sn, "an Ontario parclo A4's south terminal: the eastbound exit in at lights (left and right); the loop and the right turn leave the arterial before it, free", Open()));
            junctions.Add(new Junction("ON-J-parclo-north", ne, nn, "the Ontario parclo's north terminal: the westbound exit in at lights", Open()));
        }

        // ---- the diamond: each exit up to a terminal at +-TerminalX, each entrance from it, the terminals four-leg junctions at lights
        {
            var P = Frame(dc);
            var (exit, _, _, _) = ParcloQuadrant(half);
            (double X, double Y)[] entrance = [.. exit.Select(p => (p.X, -p.Y)).Reverse()];   // the exit mirrored across the arterial
            void Ramp(string id, string cls, IEnumerable<(double X, double Y)> pts, bool isExit) =>
                DesignRamp(lines, id, cls, [.. pts.Select(p => P(p.X, p.Y))], isExit, rise);
            Arterial("ON-DA", P, TerminalX + 50, [TerminalX]);
            Ramp("ON-DXE", "Ausfahrt", exit, true);
            Ramp("ON-DEE", "Einfahrt", entrance, false);
            Ramp("ON-DXW", "Ausfahrt", Turned(exit), true);
            Ramp("ON-DEW", "Einfahrt", Turned(entrance), false);
            var (se, sn) = P(TerminalX, 0);
            var (ne, nn) = P(-TerminalX, 0);
            junctions.Add(new Junction("ON-J-diamond-south", se, sn, "an Ontario diamond's south terminal: the eastbound exit in, the eastbound entrance out, the arterial through, at lights", Open()));
            junctions.Add(new Junction("ON-J-diamond-north", ne, nn, "the Ontario diamond's north terminal: the westbound exit in, the westbound entrance out", Open()));
        }
    }
}
