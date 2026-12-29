namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using System.Text.Json.Nodes;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Junctions;

/// <summary>
/// The junction planner's output written into the tiles (#818 phase 3; the user's decision, Oct 13
/// 2026): at every planned single-node junction whose checks pass the core is its cap, the arms' streets are trimmed (or run on)
/// to the core's mouths, and the pieces each transition covers carry <see cref="RoadAttrFlags.InTransition"/> with their
/// <c>TRNS</c> records and the transition's paint; the street's own paint is laid again on what is left of it. The old pocket
/// layout and the exterior (stop lines, crosswalks, poles, corners, signs) are not built there: phase 4 lays them from the core.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>What the planner wrote, for the region report.</summary>
    public sealed class LayoutWriteStats
    {
        public int Junctions, Skipped, Unplanned, Transitions, Pieces, Lines, Marks, Trimmed, Extended, Orphaned, CoreVertices, CapVertices, Bars, Refuges, Signs, Ramps, Signals, SignalsInvalid, RiderLeftsDropped, Poles, CoreLines, SingleLeftGuides, CoreLinesLeftOut, BikeMarksLeftOut, BikeCrossings, BikeRightTurns, PathCrossings, PathsCarried, PathsThrough, PathsCrossingInCorner, CornersLanded, Paths, PathsLeftOut, PathRides, SignalsRetimed, SignalsNotRetimed, RiderGroups, TwoStage, TwoStageDropped, RiderBoxes, RiderBoxAll, RiderRights, RidersRightOnRed, ConflictPairs, ConflictLines, InnerEmptied, Aprons, Fallbacks, RingsAsLaid, Caps, HeldAtCrossing, KerbWins, HeldOld, CoresAtCap, PolesRejected, SignsOnPoles,
            OverheadArms, OverheadRefugeArms, OverheadPortals, OverheadSpans, OverheadsRejected,
            FarSideArms, FarSideHeads, FarSideNoCorner, FarSideNoHeads, FarSideHeadsOutOfReach, FarSideAcrossT, FarSideOnCorner, FarSideOutOfRange, FarSideOwnLeft, FarSideTransit, FarSideNoTurnOnRed, FarSideStopHere, FarSideStopHereNoRoom,
            SharedPermissive, SharedProtected, SharedDualLefts, SharedAdvanceLefts, SharedBrtLefts, SharedRightArrows, SharedBrtJunctions,
            GantriesSitg, GantriesRule, GantrySigns, GantrySignsOsm, GantriesRejected,
            TramCores, TramPaths, TramLitPaths, TramLanes, TramStopLines, TramGroups, TramWaysLeftOut, TramStops, TramLeads, TramLeadsLong, TramNoLead, TramLeadsDropped, TramTimedShort, TramUntimed, TramPolesOwn, CyclesSqueezed, StagesLit, StagesUnlit, StageRefuges, ExitCrossingPoles, TrackCrossingsPaved, TramStopLinesUnpaved, BusStops, BusStopsUnplaced, StopShelters, StopBenches, StopBins, TramPlatforms, TramPlatformsNoRoom,
            BusGroups, BusPolesOwn, BusHeadsNone, BusLeads, BusLeadsLong, BusNoLead, BusLeadsDropped,
            MainHeadsLeft, MainHeadsNear, MainHeadsNone, MainHeadsRefuge, MainHeadsMastArm, ApproachesHeadless, BandsKept, BandsNarrowed, SignsMoved, SignsNoRoom;
        public readonly Dictionary<StripKind, int> BandsKeptOf = new();
        public readonly List<Vec2> BandsKeptAt = new();
        /// <summary>Main poles with no clear spot (#1709): by what kept their tries off, every blocker once, joined by '+'.</summary>
        public readonly SortedDictionary<string, int> MainPolesBlocked = new(StringComparer.Ordinal);
        /// <summary>Plans over 120 s with every green at its minimum (#1161): where, cycle, phases.</summary>
        public readonly List<string> CyclesOver = new();
        /// <summary>Junctions whose trams are not in the conflict times (#1057: the cycle past its maximum with them).</summary>
        public readonly List<Vec2> TramUntimedAt = new();
        /// <summary>Junctions with a tram group leading no car group (#1057).</summary>
        public readonly List<Vec2> TramNoLeadAt = new();
        /// <summary>Junctions with a bus lane's transit group leading no car group (#1107).</summary>
        public readonly List<Vec2> BusNoLeadAt = new();
        /// <summary>Written junctions with a transition (LV95), for the seam check and pictures.</summary>
        public readonly List<Vec2> WithTransitions = new();
        public readonly List<Vec2> OrphanedAt = new();
        /// <summary>Where a plan came out invalid (up to five), and its first error.</summary>
        public readonly List<string> InvalidAt = new();
        /// <summary>The merged cores written (#818 phase 5c) and their node counts.</summary>
        public readonly List<(Vec2 At, int Nodes)> MergedAt = new();
        /// <summary>The roundabouts written whole (#854).</summary>
        public readonly List<Vec2> RingsAt = new();
        /// <summary>Of them, those whose written cap leaves some of the ring's carriageway unpaved (#2759): none, a check.</summary>
        public readonly List<(Vec2 At, double Share)> RingsUnpaved = new();
        /// <summary>Of them, those <see cref="RoundaboutCore"/> refused, written as any junction: a star of asphalt round their island (#2759).</summary>
        public readonly List<Vec2> RingsPlain = new();
        public readonly SortedDictionary<string, int> Why = new(StringComparer.Ordinal);
        /// <summary>The first nodes of three car roads and more without a plan (<see cref="CountUnplanned"/>).</summary>
        public readonly List<Vec2> UnplannedAt = new();

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    junction planner written (#818 phase 3): {Junctions:N0} junctions as cores ({Aprons:N0} flush aprons of service roads; {Fallbacks:N0} plain cores where the planned one failed its checks, {RingsAsLaid:N0} rings written as laid, {Caps:N0} today's caps), {Skipped:N0} not written{(Skipped > 0 ? $" (WARNING: today's cap without paint there: {string.Join(", ", Why.Select(kv => $"{kv.Key} {kv.Value}"))})" : "")}; ")
            + (Unplanned > 0 ? string.Create(CultureInfo.InvariantCulture, $"WARNING: {Unplanned:N0} nodes of three car roads or more, or with lights, without a plan (at {string.Join(" ", UnplannedAt.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}")))}); ") : "")
            + string.Create(CultureInfo.InvariantCulture, $"{CoresAtCap:N0} written cores with a mouth held at the most (#2930); ")
            + (HeldAtCrossing + KerbWins + HoldsReleased > 0 ? string.Create(CultureInfo.InvariantCulture,
                $"mouths held at their mapped crossing (#2930) {HeldAtCrossing:N0} ({KerbWins:N0} at a kerb line nearer than the crossing, {HoldsReleased:N0} let go where the core failed held, {HeldOld:N0} junctions with a held mouth not written, {ClaimsMoved:N0} crosswalks not where the mouth was held); ") : "")
            + string.Create(CultureInfo.InvariantCulture, $"{Transitions:N0} transitions over {Pieces:N0} pieces ({BandsKept:N0} side bands kept from the street where the transition had none{(BandsKeptOf.Count > 0 ? " (" + string.Join(", ", BandsKeptOf.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")) + ")" : "")}, {BandsNarrowed:N0} of them narrowed off a building{(BandsKeptAt.Count > 0 ? "; at " + string.Join(" ", BandsKeptAt.OrderBy(v => v.X).ThenBy(v => v.Y).Take(6).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) : "")}, #1770), {Lines:N0} lines and {Marks:N0} marks; arms trimmed to their mouth {Trimmed:N0}, run on to it {Extended:N0}; pieces lost by a later cut {Orphaned:N0}{(OrphanedAt.Count > 0 ? " (at " + string.Join("; ", OrphanedAt.Take(6).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) + ")" : "")}; cap vertices {CapVertices:N0} of the cores' {CoreVertices:N0}; exterior: {Bars:N0} bars, {Refuges:N0} refuges, {Signs:N0} signs ({SignsMoved:N0} moved off a car's way, {SignsNoRoom:N0} left out with no clear spot, #1929), {Ramps:N0} crosswalks with lowered kerbs; lights {Signals:N0} ({SignalsInvalid:N0} plans invalid, {RiderLeftsDropped:N0} kept by dropping their riders' left-turn groups (#3262), {SignalsRetimed:N0} timed from conflict times, {SignalsNotRetimed:N0} not, {RiderGroups:N0} with riders given a group of their own, {TwoStage:N0} crosswalks in two stages (#1030; {TwoStageDropped:N0} more crossing in one go, their island wait not kept within 3 s more cycle), {RiderBoxes:N0} riders' left-turn groups waiting in a bike box (never ending before the cars behind them), {RiderBoxAll:N0} riders' groups off a lone bike lane into a box, every move (#1184), {RiderRights:N0} riders' right-turn lanes with a group and head of their own (#1165), {RidersRightOnRed:N0} approaches where riders turn right on red (#711, signal 5.18), {ConflictLines:N0} movements and {ConflictPairs:N0} pairs for the debug trails and movers (each green start's and end's tightest)), {Poles:N0} poles ({PolesRejected:N0} with no clear spot{(MainPolesBlocked.Count > 0 ? $"; {MainHeadsLeft:N0} main heads on the approach's left for want of a spot on its right, {MainHeadsNear:N0} on the clear spot nearest it, {MainHeadsRefuge:N0} on a refuge and {MainHeadsMastArm:N0} on a mast arm further back (#3395), {MainHeadsNone:N0} with none (#1709); main poles by what blocked them: " + string.Join(", ", MainPolesBlocked.Select(kv => $"{kv.Key} x{kv.Value}")) : "")}; {ApproachesHeadless:N0} approaches with no car head facing them (#3395, the [WARN] lines), {SignsOnPoles:N0} priority signs on them), overhead heads (#1037) on {OverheadArms:N0} mast arms, {OverheadRefugeArms:N0} from refuges, {OverheadPortals:N0} portals, {OverheadSpans:N0} span wires ({OverheadsRejected:N0} with nothing to stand on), {(FarSideArms + FarSideNoCorner > 0 ? $"far-side mast arms (#2223) {FarSideArms:N0} with {FarSideHeads:N0} heads ({FarSideOnCorner:N0} on a corner's walkers' pole, {FarSideOwnLeft:N0} BRT approaches with their own left-arrow head, {FarSideTransit:N0} with a transit pair, {FarSideAcrossT:N0} across a T, {FarSideOutOfRange:N0} outside OTM Book 12's 12-55 m past the line; {FarSideNoCorner:N0} approaches with no clear far corner, {FarSideNoHeads:N0} with no head in reach, {FarSideHeadsOutOfReach:N0} heads past an arm's reach, {FarSideNoTurnOnRed:N0} NO RIGHT TURN ON RED plates on their poles, {FarSideStopHere:N0} STOP HERE ON RED signs at the line ({FarSideStopHereNoRoom:N0} with no clear spot, #2438); cycles (#2246): {SharedPermissive:N0} junctions permissive only, {SharedProtected:N0} with protected turns ({SharedDualLefts:N0} dual-left arrows, {SharedAdvanceLefts:N0} advance arrows, {SharedRightArrows:N0} right arrows), {SharedBrtJunctions:N0} BRT junctions with {SharedBrtLefts:N0} protected-only left heads), " : "")}gantries of lane signs with heads in them (#1110) {GantriesSitg:N0} from SITG and {GantriesRule:N0} by the rule ({GantrySigns:N0} signs, {GantrySignsOsm:N0} of them named by OSM's destinations; {GantriesRejected:N0} wanted with no clear ground for a post), {CoreLines:N0} lines through the cores ({SingleLeftGuides:N0} of them single left lanes' guides toward an exit's median, #2930){(CoreLinesLeftOut + BikeMarksLeftOut > 0 ? $" ({CoreLinesLeftOut:N0} guides and {BikeMarksLeftOut:N0} riders' marks left out by the profile, #2441)" : "")}, {BikeCrossings:N0} bike lanes through them ({BikeRightTurns:N0} right-turn bike lanes round the corner, #1165), {PathCrossings:N0} path crossings ({PathsCarried:N0} ends carried to the kerb, {PathsCrossingInCorner:N0} of them crossing another in a corner: left to it), {PathsThrough:N0} paths carried along a kerb, {CornersLanded:N0} corners a path crossing ends on; paths for traffic (JPTH) {Paths:N0} ({PathRides:N0} riders' ways from path to path), left out {PathsLeftOut:N0}; merged cores written {MergedAt.Count:N0} (of {MergedAt.Sum(m => m.Nodes):N0} nodes{(MergedAt.Count > 0 ? "; at " + string.Join(" ", MergedAt.GroupBy(m => m.Nodes).OrderBy(g => g.Key).SelectMany(g => g.OrderBy(m => m.At.X).Take(4)).Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.At.X:F0},{m.At.Y:F0}x{m.Nodes}"))) : "")}), streets under them {InnerEmptied:N0}; roundabouts written whole {RingsAt.Count:N0}{(RingsAt.Count > 0 ? " (at " + string.Join(" ", RingsAt.OrderBy(v => v.X).Take(8).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) + ")" : "")} (#854{(RingsUnpaved.Count > 0 ? ", UNPAVED in their carriageway at " + string.Join(" ", RingsUnpaved.OrderBy(v => v.At.X).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.At.X:F0},{v.At.Y:F0} {v.Share:P0}"))) : "")}{(RingsPlain.Count > 0 ? ", NOT AS A RING at " + string.Join(" ", RingsPlain.OrderBy(v => v.X).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) : "")})")
            + string.Create(CultureInfo.InvariantCulture, $"\n      trams (#1057): {TramPaths:N0} tram paths through {TramCores:N0} cores ({TramLitPaths:N0} at lights, {TramGroups:N0} tram groups, {TramLanes:N0} tram lanes on approaches ({TramStopLines:N0} with their stop line across the track, #1155), {TramPolesOwn:N0} tram heads on a pole of their own right of the track), {TramWaysLeftOut:N0} tracks through a core not from one arm to another; {TramStops:N0} tram stop signs; tram groups leading the cars starting after them: {TramLeads:N0} by 1-3 s, {TramLeadsLong:N0} by 3 s or more, {TramNoLead:N0} not at all ({TramLeadsDropped:N0} junctions not timed with their tram leads: of those {TramTimedShort:N0} timed for a 26 m tram, {TramUntimed:N0} with their trams out of the conflict times{(TramUntimedAt.Count > 0 ? " at " + string.Join(" ", TramUntimedAt.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) : "")}){(TramNoLeadAt.Count > 0 ? " (at " + string.Join(" ", TramNoLeadAt.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) + ")" : "")}")
            + string.Create(CultureInfo.InvariantCulture, $"\n      bus lanes at the lights (#1107): {BusGroups:N0} bus transit groups ({BusPolesOwn:N0} heads on a pole of their own, {BusHeadsNone:N0} approaches with no pole for them); leading the cars starting after them: {BusLeads:N0} by 1-3 s, {BusLeadsLong:N0} by 3 s or more, {BusNoLead:N0} not at all{(BusNoLeadAt.Count > 0 ? " (at " + string.Join(" ", BusNoLeadAt.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) + ")" : "")}; {BusLeadsDropped:N0} junctions not timed with their leads")
            + string.Create(CultureInfo.InvariantCulture, $"\n      bus stops (#2064, #2071): {BusStops:N0} totems, {BusStopsUnplaced:N0} stops with no carriageway or no clear spot beside them; {StopShelters:N0} shelters, {StopBenches:N0} benches, {StopBins:N0} bins; tram platforms {TramPlatforms:N0} ({TramPlatformsNoRoom:N0} stops with no room beside the track)")
            + string.Create(CultureInfo.InvariantCulture, $"\n      crossings over a tram reservation in three stages (#1176): {StagesLit:N0} with the tracks' stage lit, {StagesUnlit:N0} unlit (walkers give way to the trams), {StageRefuges:N0} paved refuges on the reservation (#1179); {ExitCrossingPoles:N0} walkers' poles for a leaving carriageway's crossing; {TrackCrossingsPaved:N0} tram beds paved under a crossing, {TramStopLinesUnpaved:N0} tram stop lines left out on a ballast bed")
            + string.Create(CultureInfo.InvariantCulture, $"\n      cycles (#1161): {CyclesSqueezed:N0} squeezed to 120 s, {CyclesOver.Count:N0} over it with every green at its minimum (kept, until #1120){(CyclesOver.Count > 0 ? ": " + string.Join("; ", CyclesOver.Take(20)) : "")}")
            + (InvalidAt.Count > 0 ? "\n      invalid plans at " + string.Join("; ", InvalidAt) : "")
            + (WithTransitions.Count > 0 ? "\n      with transitions at " + string.Join("; ", WithTransitions.Take(12).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}"))) : "");
    }

    /// <summary>One piece of a street from a junction outward: its link, tile, whole segment and piece, and whether it is drawn toward the junction.</summary>
    private sealed record StreetPiece(int Link, TileId Tile, RoadSegment Whole, RoadSegment Piece, bool TowardJunction)
    {
        public double Length => RoadPaintGeometry.Length(Piece.Points);
    }

    /// <summary>A polyline (x, y, z per point) with a point added at each distance along it (plan metres) where none lies within 0.2 m.</summary>
    internal static float[] WithPointsAt(float[] points, IEnumerable<double> distances)
    {
        var list = new List<float>(points);
        foreach (double d in distances.OrderByDescending(x => x))
        {
            double run = 0;
            for (int i = 0; i + 1 < list.Count / 3; i++)
            {
                float x0 = list[i * 3], z0 = list[i * 3 + 2], x1 = list[i * 3 + 3], z1 = list[i * 3 + 5];
                double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                if (run + len < d) { run += len; continue; }
                double f = len < 1e-6 ? 0 : (d - run) / len;
                if (f * len > 0.2 && (1 - f) * len > 0.2)
                    list.InsertRange(i * 3 + 3, [(float)(x0 + (x1 - x0) * f), (float)(list[i * 3 + 1] + (list[i * 3 + 4] - list[i * 3 + 1]) * f), (float)(z0 + (z1 - z0) * f)]);
                break;
            }
        }
        return list.ToArray();
    }

    /// <summary>Whether an arriving bike lane lies between two arriving car lanes at a mouth (a through bike lane beside a right pocket).</summary>
    private static bool BikeBetweenCars(Section s)
    {
        for (int k = 1; k + 1 < s.Strips.Count; k++)
            if (s.Strips[k] is { Kind: StripKind.BikeLane, Way: StripWay.In } && s.Strips[k - 1] is { IsCarLane: true, Way: StripWay.In }
                && s.Strips[k + 1] is { IsCarLane: true, Way: StripWay.In } && (s.Strips[k].Moves & SignalMoves.Through) != 0) return true;
        return false;
    }

    /// <summary>
    /// The junctions the planner writes: every one planned, its core settled (<see cref="Settle"/>). None is left out (#2934:
    /// <see cref="PlanAndMerge"/> plans again what cannot be written); should one be, its place keeps today's cap without any paint,
    /// counted and warned of.
    /// </summary>
    private static HashSet<int> WritableLayouts(List<JunctionPlan> plans, RoadGenResult result, Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf,
        LayoutWriteStats stats)
    {
        var junctions = result.Junctions.ToDictionary(j => j.NodeId);
        // (a merged core is written for all its members, #818 phase 5c)
        var written = new HashSet<int>();
        foreach (var jp in plans)
        {
            string? no = Settle(jp, result, segmentOf, junctions);
            // (WHYDBG=1: a transition starting wider or narrower than its mouth, the far end's changes reaching it: #2934 holds only one that moves a lane off it)
            if (!jp.Beyond && Environment.GetEnvironmentVariable("WHYDBG") is not null)
                foreach (var a in jp.Arms.Where(a => a.Transition is not null))
                    if (ExteriorPlanner.SectionAt(a, 0) is var at && Math.Max(Math.Abs(at.CarriagewayLeft - a.Mouth.CarriagewayLeft), Math.Abs(at.CarriagewayRight - a.Mouth.CarriagewayRight)) is > 0.1 and var step)
                        Console.WriteLine(FormattableString.Invariant($"[mouth step] {jp.Centre.X:F0},{jp.Centre.Y:F0} arm {a.Arm}: {step:F2} m"));
            if (jp.Core is { } settled && !jp.Beyond)
            {
                if (settled.IsCap) stats.Caps++;
                else if (settled.AsLaid) stats.RingsAsLaid++;
                else if (settled.IsFallback) stats.Fallbacks++;
            }
            if (no is not null && jp.Merged?.Ring is not null) no = "a roundabout: " + no;
            if (!jp.Beyond && jp.Core is { } heldCore)
            {
                if (no is null && heldCore.MouthsAtMost > 0) stats.CoresAtCap++;
                stats.HeldAtCrossing += heldCore.HeldAtCrossing.Count;
                stats.KerbWins += heldCore.KerbWins.Count;
                if (no is not null && heldCore.HeldAtCrossing.Count > 0) stats.HeldOld++;
            }
            if (no is null) { written.UnionWith(jp.Nodes); continue; }
            // (the block's own junctions counted: one planned for what it lays in the block is its own block's)
            if (jp.Beyond) continue;
            stats.Why[no] = stats.Why.GetValueOrDefault(no) + 1;
            stats.Skipped++;
            StillNotWritten(jp.Centre);
            Console.Error.WriteLine(FormattableString.Invariant(
                $"  [WARN] junction planner: a junction not written ({no}) at LV95 {jp.Centre.X:F1},{jp.Centre.Y:F1} (tile {Plane.TileAt(jp.Centre.X, jp.Centre.Y)}, node {jp.Node}, {jp.Arms.Count} arms{(jp.Merged is { Ring: null } ? ", merged" : "")}): today's cap without paint"));
        }
        return written;
    }

    /// <summary>
    /// Settles a junction's core for writing, and why none can be written (null where one can). It has passed its checks (kerbs
    /// inside the mouths, connectors inside the outline, an outline not crossing itself), every arm a car road of the block, no core
    /// overlapping its neighbour's, no road joining short of a mouth; where one fails, a plain core from its mouths stands for it
    /// (<see cref="CorePlanner.Fallback"/>), a ring or a merged core is written as laid, and one node's is today's cap written by the
    /// planner (<see cref="CorePlanner.Cap"/>), whatever refused it (#2934). A merged junction or a ring with a reason left is not
    /// one junction: <see cref="PlanAndMerge"/> lays its nodes apart.
    /// </summary>
    private static string? Settle(JunctionPlan jp, RoadGenResult result, Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf,
        IReadOnlyDictionary<int, Junctions.Junction> junctions)
    {
        if (jp.Settled) return jp.NotWritten;
        jp.Settled = true;
        return jp.NotWritten = Written(jp, result, segmentOf, junctions);
    }

    /// <summary>A roundabout whose core leaves part of its ring's carriageway unpaved (#2759).</summary>
    private static bool RingUnpaved(JunctionPlan jp) => jp.Merged?.Ring is { } circle && jp.Core is { Refused: null } laid
        && RoundaboutCore.Unpaved(laid.Outline, laid.Triangles, circle) > RoundaboutCore.MostUnpaved;

    private static string? Written(JunctionPlan jp, RoadGenResult result, Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf,
        IReadOnlyDictionary<int, Junctions.Junction> junctions)
    {
        string? no = null;
        bool slabMerge = false;
        // the core that stands for the planned one, its surface on the arms' heights at the mouths
        void Lay(JunctionCore core)
        {
            jp.Core = core;
            CorePlanner.Lift(core, m => result.Network.Links[jp.Arms.First(a => a.Arm == m.Arm).LinkId].Tag is Source source
                ? source.SampleHeight((m.Left + m.Right) * 0.5) : 0);
        }
        // a ring its builder refuses (an arm running past it): laid as any junction instead (#854)
        if (jp.Core is { Refused: not null } && jp.Merged?.Ring is not null)
            Lay(CorePlanner.Plan(jp));
        // a core failing its checks: a ring written as laid (its island, its teeth), any other as a plain core from its mouths
        // (#854, the user, Oct 20)
        if (jp.Core is { Refused: null } failing && jp.CoreFails)
        {
            if (!jp.Beyond)
            {
                Interlocked.Increment(ref FailingWritten);
                // (#3241) which checks it fails: an outline crossing itself, or only kerbs not tangent or connectors outside
                if (!failing.Simple) Interlocked.Increment(ref FailingNotSimple);
                else if (failing.KerbsNotTangent > 0 && failing.ConnectorsOutside > 0) Interlocked.Increment(ref FailingTangentAndOutside);
                else if (failing.KerbsNotTangent > 0) Interlocked.Increment(ref FailingTangentOnly);
                else Interlocked.Increment(ref FailingOutsideOnly);
            }
            if (failing.IsRing) failing.AsLaid = true;
            else
            {
                // (#3019) a plain core paving far more than today's cap run out to the same mouths: counted, written (today's cap
                // instead was tried and left out: where the mouths sit inside today's cap its area to them is negative, and caps
                // were laid over straight road)
                var plain = CorePlanner.Fallback(jp, failing, a => JoinLimit(result, a));
                if (PlainSlab(jp, plain.Area))
                {
                    slabMerge = TakenApart(jp, plain.Area);
                    if (!jp.Beyond)
                    {
                        if (slabMerge) Interlocked.Increment(ref MergesWrittenTooLarge);
                        else Interlocked.Increment(ref FallbacksLarge);
                        Console.WriteLine(FormattableString.Invariant($"[fallback-large] {(jp.Merged is null ? $"node {jp.Node}" : "merged")} {jp.Centre.X:F0},{jp.Centre.Y:F0}: {plain.Area:F0} m² for today's {jp.OldAreaToMouths:F0} m² to its mouths{(slabMerge ? ", taken apart" : "")}"));
                    }
                }
                Lay(plain);
            }
        }
        // (a ring's core must pave its ring: kerbs drawn straight between the arms of one its builder refused cut unpaved wedges into
        // the carriageway, #2759: its nodes are laid apart then, #2934)
        if (RingUnpaved(jp) && jp.Core is { } laid)
            laid.Refused = "its ring's carriageway is not all paved";
        if (jp.Core is not { } core) no = "no core";
        else if (core.Refused is { } refused) no = refused;
        // two junctions under InternalLink apart stay two cores where both fit on the link between (the user, Oct 15), held at
        // half of it where they wanted more (Oct 17); a group where that fails a check was merged (TileRewriter.Merge), or
        // could not be: "cores overlap"
        else if (jp.CoresOverlap && jp.CoreFails)
        {
            no = "cores overlap";
            if (Environment.GetEnvironmentVariable("OVERLAPDBG") is not null && !jp.Beyond)
                Console.WriteLine(FormattableString.Invariant($"[overlap] {jp.Centre.X:F0},{jp.Centre.Y:F0} merged {jp.Merged is not null} local {jp.Local} arms {jp.Arms.Count} kerbs {core.KerbsNotTangent} outside {core.ConnectorsOutside} simple {core.Simple}"));
        }
        else if (jp.CoreFails)
            no = jp.Arms.Any(a => a.Internal) ? "a check failed next to a junction under 30 m" : "a check failed";
        // (a path meeting a roundabout's node is its crossing's: no arm of it, #854)
        else if ((jp.Merged ?? junctions.GetValueOrDefault(jp.Node)) is not { } j
            || (j.Ring is null ? Directions(j.Arms.Where(x => !Degenerate(result.Network.Links[x.LinkId])).Select(x => x.OutwardHeading))
                : j.Arms.Count(x => InfoOf(result.Network.Links[x.LinkId]) is { } i && Junctions.PriorityPlanner.IsCarRoad(i.Class)))
                != (j.Ring is null ? Directions(jp.Arms.Select(x => x.Heading)) : jp.Arms.Count))
            no = "a path or track joins";
        else if (jp.Arms.Any(a => a.Axis is null || !core.Mouths.Any(m => m.Arm == a.Arm))) no = "an arm without a mouth";
        // a road joining an arm short of its mouth: a plain core, its mouths held in short of it (#854, the user, Oct 20)
        else if (jp.Merged?.Ring is null && !core.IsFallback && jp.Arms.Any(a => RoadJoinsShortOfMouth(result, a, core.Mouths.First(m => m.Arm == a.Arm).Station))
            && CorePlanner.Fallback(jp, core, a => JoinLimit(result, a)) is { Simple: true, Refused: null } held
            && !jp.Arms.Any(a => RoadJoinsShortOfMouth(result, a, held.Mouths.First(m => m.Arm == a.Arm).Station)))
        {
            Lay(held);
            if (jp.Arms.Any(MissesMouth)) no = "a transition misses its mouth";
        }
        else if (jp.Arms.Any(a => RoadJoinsShortOfMouth(result, a, core.Mouths.First(m => m.Arm == a.Arm).Station)))
        {
            no = "a road joins short of a mouth";
            if (Environment.GetEnvironmentVariable("JOINDBG") is not null && !jp.Beyond)
                foreach (var a in jp.Arms)
                    if (NodeShortOfMouth(result, a, core.Mouths.First(m => m.Arm == a.Arm).Station) is int node)
                    {
                        var n = result.Network.Nodes[node];
                        var kinds = n.Approaches.Select(x => InfoOf(result.Network.Links[x.LinkId]) is { } i ? (Junctions.PriorityPlanner.IsCarRoad(i.Class) ? "car" : i.Class.ToString()) : "?");
                        Console.WriteLine(FormattableString.Invariant($"[join] {jp.Centre.X:F0},{jp.Centre.Y:F0} merged {jp.Merged is not null} node {n.Position.X:F0},{n.Position.Y:F0} at {a.Axis!.StationPast(n.Position):F1} of mouth {core.Mouths.First(m => m.Arm == a.Arm).Station:F1}: {string.Join(" ", kinds)} "));
                    }
        }
        else if (jp.Arms.Any(MissesMouth)) no = "a transition misses its mouth";
        else
            foreach (var a in jp.Arms)
                foreach (int link in a.StreetOn.Select(x => x.Link).Prepend(a.LinkId))
                    if (!segmentOf.TryGetValue(link, out var so)) no ??= "a street beyond the block";
                    // (no transition runs over a bridge or tunnel: such an arm keeps its street's section, #2934)
                    else if ((so.Segment.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0 && a.Transition is not null) no ??= "a bridge or tunnel";
        // what no plain core can hold (a road joining right at the node, a path's stub meeting it; #2934: a planner that threw, an
        // outline still crossing itself): today's cap, written by the planner (#854, the user, Oct 20)
        if (slabMerge) no ??= MergedSlab;
        if (no is not (null or "a transition misses its mouth" or "a street beyond the block" or "a bridge or tunnel") && jp.Merged is null
            && junctions.GetValueOrDefault(jp.Node) is { } today)
        {
            Lay(CorePlanner.CapOf(jp, today, jp.Core?.Connectors ?? []));
            no = null;
        }
        // (a ring or a merged core a road joins right at, or a stub meets: written as laid, the joining node's own cap meeting
        // its mouth as today's caps' do, a stub's end under its paving)
        if (no is "a road joins short of a mouth" or "a path or track joins" && jp.Merged is not null && jp.Core is { } ringCore)
        {
            ringCore.AsLaid = true;
            no = null;
        }
        // (#3201) every gore written where the profile guards against slabs, counted; one between a loop's two legs listed: no slip
        // road or ramp is ever one
        if (no is null && !jp.Beyond && jp.SlabGuards && jp.Core is { } written)
            foreach (var c in written.Corners.Where(c => c.Shape == CornerShape.Gore))
            {
                Interlocked.Increment(ref GoresWritten);
                if (jp.Arms.Any(a => (a.Arm == c.ArmA || a.Arm == c.ArmB) && a.Lane)) Interlocked.Increment(ref LaneGoresWritten);
                if (jp.Arms.FirstOrDefault(a => a.Arm == c.ArmA)?.Twin == c.ArmB) Interlocked.Increment(ref TwinGoresWritten);
                if (jp.Arms.FirstOrDefault(a => a.Arm == c.ArmA)?.LoopPartner == c.ArmB)
                {
                    Interlocked.Increment(ref LoopGoresWritten);
                    // (each leg's road class, one-way legs marked: a Ramp or Link class, or a one-way leg, here would be a slip road, not a loop)
                    string Leg(int arm) => jp.Arms.FirstOrDefault(a => a.Arm == arm) is { } a && segmentOf.TryGetValue(a.LinkId, out var so)
                        ? so.Segment.Class + (so.Segment.Attributes.OneWay != 0 ? " one-way" : "") : "?";
                    Console.WriteLine(FormattableString.Invariant($"[loop-gore] {(jp.Merged is null ? $"node {jp.Node}" : "merged")} {jp.Centre.X:F0},{jp.Centre.Y:F0} tile {Plane.TileAt(jp.Centre.X, jp.Centre.Y).E}_{Plane.TileAt(jp.Centre.X, jp.Centre.Y).N}: arms {c.ArmA} ({Leg(c.ArmA)}) and {c.ArmB} ({Leg(c.ArmB)}) {c.Angle * 180 / Math.PI:F0} deg apart, core {written.Area:F0} m² (today's {jp.OldAreaToMouths:F0} m² to its mouths)"));
                }
            }
        return no;
    }

    /// <summary>
    /// Another road joins the arm's street short of its mouth (the user, Oct 14 2026): a node the street runs on through within
    /// <see cref="JoinMargin"/> past the mouth where anything else meets it (a road dividing, a link, a track). The junction spans
    /// several nodes.
    /// </summary>
    private static bool RoadJoinsShortOfMouth(RoadGenResult result, ArmPlan a, double mouth) => NodeShortOfMouth(result, a, mouth) is not null;

    /// <summary>The node <see cref="RoadJoinsShortOfMouth"/> finds: the first along the arm's street where anything else joins.</summary>
    private static int? NodeShortOfMouth(RoadGenResult result, ArmPlan a, double mouth)
    {
        var net = result.Network;
        var l0 = net.Links[a.LinkId];
        var nodes = new List<(int Link, int Node)> { (a.LinkId, a.AtEnd ? l0.StartNode : l0.EndNode) };
        foreach (var (link, atEnd) in a.StreetOn) { var l = net.Links[link]; nodes.Add((link, atEnd ? l.StartNode : l.EndNode)); }
        // (a street looping back to the junction's own node is no road joining it)
        int self = a.AtEnd ? l0.EndNode : l0.StartNode;
        foreach (var (link, node) in nodes)
        {
            if (node < 0 || node >= net.Nodes.Count) break;
            if (node == self) continue;
            if (a.Axis!.StationPast(net.Nodes[node].Position) > mouth + JoinMarginAt(result, link, node)) break;
            if (net.Nodes[node].Degree > 2) return node;
        }
        return null;
    }

    /// <summary>
    /// A car lane of the arm's mouth whose middle lies on no car lane where its transition starts (#818: two pockets merged back to
    /// back across a short street, <c>TransitionPlanner.Joined</c>, can end on a hatch there): the core's paths would leave off a lane.
    /// </summary>
    private static bool MissesMouth(ArmPlan a)
    {
        return a.Transition is not null && TransitionPlanner.MissesLane(ExteriorPlanner.SectionAt(a, 0), a.Mouth);
    }

    /// <summary>A link from a node back to itself under a metre long (a stitch left on a tile's border): no arm.</summary>
    private static bool Degenerate(RoadLink l) => l.StartNode == l.EndNode && PolylineLength(l.Centreline) < 1;

    /// <summary>How many directions a junction's arms leave in (within 2 degrees one).</summary>
    private static int Directions(IEnumerable<double> headings)
    {
        var kept = new List<double>();
        foreach (double h in headings)
            if (!kept.Any(k => Math.Abs(Angles.Normalize(h - k)) < 2 * Math.PI / 180)) kept.Add(h);
        return kept.Count;
    }

    /// <summary>
    /// How far out an arm's mouth may stand: short of the first node along its street where anything else joins it, by that node's
    /// join margin (as <see cref="NodeShortOfMouth"/> reckons it); unbounded where none does.
    /// </summary>
    private static double JoinLimit(RoadGenResult result, ArmPlan a)
    {
        var net = result.Network;
        var l0 = net.Links[a.LinkId];
        var nodes = new List<(int Link, int Node)> { (a.LinkId, a.AtEnd ? l0.StartNode : l0.EndNode) };
        foreach (var (link, atEnd) in a.StreetOn) { var l = net.Links[link]; nodes.Add((link, atEnd ? l.StartNode : l.EndNode)); }
        int self = a.AtEnd ? l0.EndNode : l0.StartNode;
        foreach (var (link, node) in nodes)
        {
            if (node < 0 || node >= net.Nodes.Count) break;
            if (node == self || net.Nodes[node].Degree <= 2) continue;
            return a.Axis!.StationPast(net.Nodes[node].Position) - JoinMarginAt(result, link, node) - 0.1;
        }
        return double.MaxValue;
    }

    /// <summary>A road joining an arm's street this far past its mouth (m, its crosswalk's reach) still joins the junction.</summary>
    private const double JoinMargin = 4.0;

    /// <summary>A slip lane (TLM's Verbindung) is its own roadway: one leaving or joining this far past a mouth (m) is outside it (#854).</summary>
    private const double SlipMargin = 1.0;

    /// <summary>
    /// The join margin at a node the street reaches along <paramref name="link"/>: where only slip lanes join it there,
    /// <see cref="SlipMargin"/> or the node's own cap's trim on the street (its lanes stop there), else <see cref="JoinMargin"/>.
    /// </summary>
    private static double JoinMarginAt(RoadGenResult result, int link, int node)
    {
        var net = result.Network;
        bool slip = net.Nodes[node].Approaches.All(x => InfoOf(net.Links[x.LinkId]) is { } i && (Junctions.PriorityPlanner.IsCarRoad(i.Class) || i.Class == RoadClass.Link))
            && net.Nodes[node].Approaches.Count(x => InfoOf(net.Links[x.LinkId]) is { } i && Junctions.PriorityPlanner.IsCarRoad(i.Class)) <= 2;
        if (!slip) return JoinMargin;
        var caps = CapsOf.GetValue(result, r => r.Junctions.GroupBy(j => j.NodeId).ToDictionary(g => g.Key, g => g.First()));
        double trim = caps.TryGetValue(node, out var cap) ? cap.Arms.Where(x => x.LinkId == link).Select(x => x.Trim).DefaultIfEmpty(0).Max() : 0;
        return Math.Max(SlipMargin, trim + 0.5);
    }

    /// <summary>Today's caps by node, per result (<see cref="JoinMarginAt"/>).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoadGenResult, Dictionary<int, Junctions.Junction>> CapsOf = new();

    /// <summary>A tile's transitions whose segment it still holds (a check: any other is counted and left out, its piece drawn plain).</summary>
    private static List<RoadTransition> Placed(TileId id, List<RoadTransition>? transitions, List<RoadSegment> segments, LayoutWriteStats stats)
    {
        if (transitions is null || transitions.Count == 0) return [];
        var held = new HashSet<RoadSegment>(segments, ReferenceEqualityComparer.Instance);
        var placed = transitions.Where(t => held.Contains(t.Segment)).ToList();
        stats.Orphaned += transitions.Count - placed.Count;
        foreach (var t in transitions.Where(t => !held.Contains(t.Segment)))
            stats.OrphanedAt.Add(new Vec2(Plane.West(id) + t.Segment.Points[0], Plane.North(id) - t.Segment.Points[2]));
        return placed;
    }

    /// <summary>
    /// How far from a tram track's axis a signal pole keeps (m, #1709): half a Geneva tram's 2.3 m width and 0.35 m to spare
    /// (no source for the spare).
    /// </summary>
    internal const double TramPoleHalf = 1.5;

    /// <summary>
    /// Counts the nodes no plan writes that should have one: lights, or three car roads and more (#2934: nodes of a roundabout's
    /// circle). Their cap has its signs and give-way teeth and nothing else.
    /// </summary>
    private static void CountUnplanned(PriorityResult unplanned, RoadNetwork net, HashSet<TileId> block, HashSet<TileId> wanted, LayoutWriteStats stats)
    {
        foreach (var (junction, plan) in unplanned.Plans)
        {
            var home = Home(junction);
            if (!block.Contains(home) || !wanted.Contains(home)) continue;
            if (plan.Kind != PriorityPlanner.Kind.Signal
                && junction.Arms.Count(a => InfoOf(net.Links[a.LinkId]) is { } i && PriorityPlanner.IsCarRoad(i.Class)) < 3) continue;
            stats.Unplanned++;
            if (stats.UnplannedAt.Count < 12) stats.UnplannedAt.Add(junction.Centre);
        }
    }

    /// <summary>The priority plans without the junctions the planner writes.</summary>
    private static PriorityResult WithoutWritten(PriorityResult priority, HashSet<int> written)
    {
        if (written.Count == 0) return priority;
        var rest = new PriorityResult();
        rest.Plans.AddRange(priority.Plans.Where(p => !written.Contains(p.Junction.NodeId)));
        foreach (var (k, v) in priority.Yield) rest.Yield[k] = v;
        return rest;
    }

    /// <summary>
    /// Writes the planner's junctions (<see cref="WritableLayouts"/>): caps, trims, transitions and their paint. Runs once the
    /// street pieces are final and before the bike lanes are painted on them (they skip a transition's pieces: its paint has them).
    /// </summary>
    private static void WriteLayouts(List<JunctionPlan> plans, HashSet<int> written, RoadGenResult result,
        Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf, Dictionary<RoadSegment, List<RoadSegment>> finalPieces,
        Dictionary<TileId, List<RoadSegment>> output, Dictionary<int, (TileId Home, RoadJunction Cap)> capOf, Dictionary<TileId, List<RoadJunction>> caps,
        HashSet<RoadJunction> writtenCaps, Dictionary<TileId, List<RoadPaint>> paint, Dictionary<int, (double Station, bool Start, bool End)> paintStation,
        Dictionary<TileId, List<RoadTransition>> transitionsOf, Dictionary<TileId, List<RoadAreaProp>> areas, Dictionary<TileId, List<RoadPointProp>> signs,
        Dictionary<TileId, List<RoadSignal>> signals, Dictionary<TileId, List<RoadApproach>> approaches, Cantons? cantons, SignalStats signalStats, LayoutWriteStats stats,
        Dictionary<TileId, Dictionary<RoadJunction, List<CornerPlanner.CornerInput>>> coreCorners, Dictionary<TileId, List<CornerPlanner.PathEnd>> pathEnds,
        Dictionary<TileId, List<(RoadAreaProp Band, List<Vec2> Ring)>> bridges, Dictionary<TileId, List<RoadJunctionPath>> pathsOf,
        Func<TileId, bool> writes, Footprints? buildings = null, GantryContext? gantries = null)
    {
        // a signal pole's spot is clear of every road's carriageway, the cores, the widening strips and the buildings (#350/#711; #1000)
        PriorityPlanner.Clearance? clearance = null;
        var cores = plans.Where(p => p.Core is { Outline.Count: >= 3 }).Select(p => p.Core!.Outline).ToList();
        bool PoleClear(Vec2 at) => PoleBlock(at) is null;
        // a tram's track keeps a pole off by a tram's width and its clearance, not by the railway profile's 4.5 m (#1709: in a
        // street the tracks run beside the kerb, and the profile reached over it onto every spot a main pole had)
        Meshing.Ribbon TramEnvelope(Meshing.Ribbon r)
        {
            if (result.Network.Links[r.LinkId].Tag is not Source { Segment: { Class: RoadClass.Railway } seg } || (seg.Flags & RoadFlags.Tramway) == 0
                || r.Profile.HalfWidth <= TramPoleHalf) return r;
            var narrow = new Meshing.Ribbon { LinkId = r.LinkId, Profile = r.Profile with { Width = 2 * TramPoleHalf }, Layer = r.Layer };
            narrow.Stations.AddRange(r.Stations);
            return narrow;
        }
        // what keeps a pole off a spot (#1709): a road's class, a building, a widening strip, a core; null where it is clear
        string? PoleBlock(Vec2 at)
        {
            clearance ??= new PriorityPlanner.Clearance(result.Ribbons.Select(TramEnvelope), []);
            int link = clearance.Blocking(at, RoadSigns.PoleDiameter);
            if (link >= 0) return result.Network.Links[link].Tag is Source src ? src.Segment.Class.ToString() : "road";
            if (link != PriorityPlanner.Clearance.Clear) return "junction";
            if (buildings?.Contains(at) == true) return "building";
            if (OnPavement(at, areas)) return "widening";
            foreach (var ring in cores)
                if (PriorityPlanner.Inside(ring, at)) return "core";
            if (OnCarPath(at)) return "car path";
            return null;
        }
        // a car's way through a core: within its lane's half width of a written core's car path (#1929)
        CarPaths? carPaths = null;
        bool OnCarPath(Vec2 at) => (carPaths ??= new CarPaths(plans.Where(p => written.Contains(p.Node)))).Blocks(at, RoadSigns.PoleDiameter * 0.5);

        var net = result.Network;
        // in a fixed order, whichever block writes them (#818: a tile's records alike from every block, its nodes numbered apart)
        var mine = plans.Where(p => written.Contains(p.Node)).OrderBy(p => p.Centre.X).ThenBy(p => p.Centre.Y).ToList();
        var touched = new HashSet<int>();
        var capOfPlan = new Dictionary<JunctionPlan, (TileId Home, RoadJunction Cap)>();
        // (a link the mouth passed whole has none left: it lies under the core)
        List<RoadSegment> PiecesOf(RoadSegment whole) => finalPieces.TryGetValue(whole, out var p) ? p : [whole];
        // the street from an arm's junction outward, piece by piece
        List<StreetPiece> Street(ArmPlan a)
        {
            var list = new List<StreetPiece>();
            foreach (var (link, atEnd) in a.StreetOn.Prepend((a.LinkId, a.AtEnd)))
            {
                var so = segmentOf[link];
                var pieces = PiecesOf(so.Segment);
                // junction at the link's last point: drawn toward it, so the pieces run backwards from it
                foreach (var piece in atEnd ? Enumerable.Reverse(pieces) : pieces) list.Add(new StreetPiece(link, so.Tile, so.Segment, piece, atEnd));
            }
            return list;
        }
        // replaces a whole's pieces in its tile and in finalPieces
        void Replace(RoadSegment whole, TileId tile, List<RoadSegment> pieces)
        {
            var old = PiecesOf(whole);
            var list = output[tile];
            if (old.Count == 0) return;
            int first = list.FindIndex(x => ReferenceEquals(x, old[0]));
            if (first < 0) return;
            list.RemoveRange(first, old.Count);
            list.InsertRange(first, pieces);
            finalPieces[whole] = pieces;
        }
        // a street piece's junction end: its yield bit and its control (#2231)
        static (bool Yield, RoadEndControl? Control) JunctionEnd(StreetPiece sp)
        {
            var at = sp.Piece.Attributes;
            return sp.TowardJunction ? (at.Has(RoadAttrFlags.YieldAtEnd), at.EndControl) : (at.Has(RoadAttrFlags.YieldAtStart), at.StartControl);
        }
        // the piece's attributes with a removed piece's junction end on its own junction end (none carried: its own)
        static RoadAttributes? Carried(StreetPiece sp, (bool Yield, RoadEndControl? Control)? end)
        {
            if (end is not { } e) return null;
            var at = sp.Piece.Attributes;
            var bit = sp.TowardJunction ? RoadAttrFlags.YieldAtEnd : RoadAttrFlags.YieldAtStart;
            var flags = e.Yield ? at.Flags | bit : at.Flags & ~bit;
            return sp.TowardJunction ? at with { Flags = flags, EndControl = e.Control } : at with { Flags = flags, StartControl = e.Control };
        }

        static RoadSegment Copy(RoadSegment s, float[] points, RoadAttributes? attributes = null) => new()
        {
            Class = s.Class, Surface = s.Surface, Flags = s.Flags, Width = s.Width, Points = points, Attributes = attributes ?? s.Attributes,
        };

        // (phase 5, #709) every connector of a written core as a path for traffic (JPTH): from its lane at its arm's mouth to the exit's,
        // each end named by the arm's piece at the mouth and the lane's offset there, its points on the cap's surface
        void WritePaths(JunctionPlan jp, TileId home, RoadJunction cap, SignalPlan? plan, short signalIndex, IEnumerable<Connector> connectors)
        {
            var core = jp.Core!;
            int PlanArm(int arm) => jp.Arms.FindIndex(x => x.Arm == arm);
            int GroupOf(int arm, SignalMoves move, ConnectorKind kind) => plan is null ? -1 : PathGroup(plan, PlanArm(arm), move, kind);
            // an end: where the arm's road meets the mouth, on its centreline (the axis), the lane's offset right of a driver arriving
            JunctionPathEnd EndOf(int arm, double offset)
            {
                var a = jp.Arms.First(x => x.Arm == arm);
                var p = a.Axis!.PointAt(core.Mouths.First(m => m.Arm == arm).Station);
                return new JunctionPathEnd((float)(p.X - Plane.West(home)), CapHeightAt(cap, home, p), (float)(Plane.North(home) - p.Y), (float)offset);
            }
            foreach (var c in connectors)
            {
                if (c.Centre.Count < 2) { stats.PathsLeftOut++; continue; }
                var onto = OntoPath(jp, c);
                var points = RoadPaintGeometry.Simplify(Local(home, onto?.Way ?? c.Centre, p => CapHeightAt(cap, home, p), 0f));
                var from = EndOf(c.FromArm, c.FromOffset);
                var to = EndOf(c.ToArm, onto?.Offset ?? c.ToOffset);
                int g = GroupOf(c.FromArm, c.Move, c.Kind);
                Get(pathsOf, home).Add(new RoadJunctionPath
                {
                    Junction = cap, From = from, To = to, Move = c.Move,
                    // (carried onto a separated path it is a riders' way to a path: off the core, its end on no lane)
                    Kind = c.Kind == ConnectorKind.Path || onto is not null ? JunctionPathKind.Path : c.Kind switch
                    {
                        ConnectorKind.Bike => JunctionPathKind.Bike,
                        ConnectorKind.Bus => JunctionPathKind.Bus,
                        _ => JunctionPathKind.Car,
                    },
                    Signal = g >= 0 ? signalIndex : (short)-1, Group = (byte)Math.Max(0, g), Width = (float)c.Width, ToWidth = (float)c.ToWidth, Points = points,
                });
                stats.Paths++;
            }
        }

        // 0. a merged core's other members have no cap of their own: the core covers them, whichever block writes it (#1660: a
        // member homed in another block's tile lost its cap only where the core's own block held it); nor has the one standing for
        // it where the core lies in another tile
        foreach (var jp in plans.Where(p => p.Merged is not null && written.Contains(p.Node) && p.Core is { } c && Writable(c)))
            foreach (int node in jp.Nodes)
                if (capOf.TryGetValue(node, out var member) && (node != jp.Node || member.Home != Plane.TileAt(jp.Centre.X, jp.Centre.Y)))
                    caps[member.Home].Remove(member.Cap);
        static bool Writable(Layout.JunctionCore c) => c.Outline.Count >= 3 && c.Outline.Count <= ushort.MaxValue && c.Triangles.Count >= 3;

        // 1. the cores as caps
        Dictionary<int, Junctions.Junction>? junctionOf = null;
        int written0 = 0;
        foreach (var jp in mine)
        {
            BuildProgress.Within(written0++, mine.Count);
            var core = jp.Core!;
            if (!Writable(core)) continue;
            bool hasOld = capOf.TryGetValue(jp.Node, out var old);
            // a merged core in its centre's tile, written by the block holding that tile, as its member nearest the centre (#1660:
            // wherever the tile edges run between its members); a junction of one node where its cap is
            var home = jp.Merged is null ? old.Home : Plane.TileAt(jp.Centre.X, jp.Centre.Y);
            if (jp.Merged is null ? !hasOld : !writes(home)) continue;
            if (!hasOld || old.Home != home)
            {
                junctionOf ??= result.Junctions.ToDictionary(j => j.NodeId);
                if (!junctionOf.TryGetValue(jp.Node, out var rep)) continue;
                old = (home, new RoadJunction { Class = CapClass(rep, net), Layer = CapLayer(rep), Vertices = [], Indices = [] });
                Get(caps, home).Add(old.Cap);
            }
            // the outline as the cap keeps it: its kerbs sampled every half metre simplified to the tolerance of the sides (the
            // mouths' corners kept, where the ribbons meet it), a point again at least every CapMaxEdge along a long straight kerb
            // so the triangles reach across between both sides, not fan out of one vertex (#1771), triangulated again
            var (ring, ringHeights) = KeptEvery(SimplifiedRing(core.Outline, core.Heights, core.Mouths.SelectMany(m => new[] { m.Left, m.Right }).ToList()),
                core.Outline, core.Heights, Junctions.EarClip.CapMaxEdge);
            var triangles = Junctions.EarClip.TriangulateDelaunay(ring);
            if (triangles.Count < 3) (ring, ringHeights, triangles) = (core.Outline, core.Heights, core.Triangles);
            var vertices = new float[ring.Count * 3];
            for (int i = 0; i < ring.Count; i++)
            {
                vertices[i * 3] = (float)(ring[i].X - Plane.West(home));
                vertices[i * 3 + 1] = (float)ringHeights[i];
                vertices[i * 3 + 2] = (float)(Plane.North(home) - ring[i].Y);
            }
            stats.CoreVertices += core.Outline.Count;
            stats.CapVertices += ring.Count;
            var cap = new RoadJunction { Class = old.Cap.Class, Layer = old.Cap.Layer, Vertices = vertices, Indices = triangles.Select(i => (ushort)i).ToArray() };
            var list = caps[home];
            list[list.IndexOf(old.Cap)] = cap;
            writtenCaps.Add(cap);
            capOfPlan[jp] = (home, cap);
            if (jp.Merged is not null) stats.MergedAt.Add((jp.Centre, jp.Nodes.Count()));
            stats.Junctions++;
            // a roundabout laid whole (#854): its splitter islands on the cap, its central island for the ring as laid (wider than
            // TLM's line, so the shaper's island is replaced)
            foreach (var splitter in core.Islands)
            {
                var tris = Junctions.EarClip.Triangulate(splitter);
                if (tris.Count < 3) continue;
                Get(areas, home).Add(new RoadAreaProp
                {
                    Type = AreaPropType.Island, Variant = 2, Flags = PropFlags.Solid, Height = RoundaboutShaper.IslandKerb,
                    Vertices = splitter.SelectMany(p => new[] { (float)(p.X - Plane.West(home)), CapHeightAt(cap, home, p), (float)(Plane.North(home) - p.Y) }).ToArray(),
                    Indices = tris.Select(i => (ushort)i).ToArray(),
                });
                stats.Refuges++;
            }
            if (jp.Merged?.Ring is { } shaped)
            {
                stats.RingsAt.Add(shaped.Centre);
                if (jp.Core is not { IsRing: true }) stats.RingsPlain.Add(shaped.Centre);
                if (RoundaboutCore.Unpaved(ring, triangles, shaped) is var unpaved and > RoundaboutCore.MostUnpaved) stats.RingsUnpaved.Add((shaped.Centre, unpaved));
                var at = Plane.TileAt(shaped.Centre.X, shaped.Centre.Y);
                if (areas.TryGetValue(at, out var props))
                    props.RemoveAll(x => x.Type == AreaPropType.Island && x.Variant is 0 or 1 && x.Vertices.Length >= 3
                        && Math.Abs(x.Vertices[0] + Plane.West(at) - shaped.Centre.X) < 1.5 && Math.Abs(Plane.North(at) - x.Vertices[2] - shaped.Centre.Y) < 1.5);
                if (RoundaboutShaper.Island(shaped with { Width = RoundaboutCore.RingWidth(shaped.Width) }, at) is { } centre) Get(areas, at).Add(centre);
            }
            if (JunctionList is { } listFile)
                File.AppendAllText(listFile, string.Create(CultureInfo.InvariantCulture,
                    $"{jp.Centre.X:F0},{jp.Centre.Y:F0} arms {jp.Arms.Count} lights {(jp.Lights ? 1 : 0)} left {jp.Arms.Count(a => a.HasLeft)} right {jp.Arms.Count(a => a.HasRight)} split {jp.Arms.Count(a => Math.Abs(a.Split) > 0.01)} bikelanes {jp.Arms.Count(a => a.Mouth.Strips.Any(x => x.Kind == StripKind.BikeLane))} paths {jp.Arms.Count(a => a.Mouth.Strips.Any(x => x.Kind == StripKind.Path))} nodes {jp.Nodes.Count()} between {jp.Arms.Count(a => BikeBetweenCars(a.Mouth))}\n"));
        }

        // a piece run on toward the node along its arm's axis from station <from> (its junction end) to <to> (the mouth), a point a
        // metre, its heights from its line's own; null where its line has no source
        float[]? RunOn(ArmPlan a, StreetPiece sp, double from, double to)
        {
            if (net.Links[sp.Link].Tag is not Source source) return null;
            var p = sp.Piece.Points;
            var extra = new List<float>();
            for (double s = to; s < from - 0.05; s += 1)
            {
                var q = a.Axis!.PointAt(s);
                extra.Add((float)(q.X - Plane.West(sp.Tile))); extra.Add(source.SampleHeight(q)); extra.Add((float)(Plane.North(sp.Tile) - q.Y));
            }
            // the junction end first, outward: drawn toward the junction they go after the piece's points, reversed
            if (!sp.TowardJunction) return [.. extra, .. p];
            var back = new List<float>(p);
            for (int k = extra.Count - 3; k >= 0; k -= 3) back.AddRange(extra.Skip(k).Take(3));
            return back.ToArray();
        }

        // 2. every arm's street trimmed to its mouth, or run on to it along the axis: every run-on first (#2998: a short street's
        // one piece, between one mouth and the far junction's old trim, went whole under the first mouth's trim before the far
        // arm could run it on to its own, and the street between the two mouths was gone)
        for (int phase = 0; phase < 2; phase++)
        foreach (var jp in mine)
            foreach (var a in jp.Arms)
            {
                double mouth = jp.Core!.Mouths.First(m => m.Arm == a.Arm).Station;
                var street = Street(a);
                if (street.Count == 0) continue;
                var first = street[0];
                var p = first.Piece.Points;
                int endAt = first.TowardJunction ? p.Length - 3 : 0;
                var end = new Vec2(Plane.West(first.Tile) + p[endAt], Plane.North(first.Tile) - p[endAt + 2]);
                double delta = mouth - a.Axis!.StationPast(end);
                if (phase == 0 ? delta >= -0.01 : delta <= 0.01) continue;
                touched.Add(a.LinkId);
                if (delta > 0.01)
                {
                    // cut off the junction end, piece by piece, each at the mouth's station along the axis (a street run on through a
                    // node has a gap there, today's cap for that node: lengths alone cut that much too far)
                    var byWhole = new Dictionary<RoadSegment, List<RoadSegment>>(ReferenceEqualityComparer.Instance);
                    // a piece wholly under the mouth goes; its junction end (yield bit, #2231 control) passes to the piece left nearest
                    (bool Yield, RoadEndControl? Control)? carried = null;
                    foreach (var sp in street)
                    {
                        var v = sp.Piece.Points;
                        int nearAt = sp.TowardJunction ? v.Length - 3 : 0;
                        double sNear = a.Axis.StationPast(new Vec2(Plane.West(sp.Tile) + v[nearAt], Plane.North(sp.Tile) - v[nearAt + 2]));
                        var pieces = byWhole.TryGetValue(sp.Whole, out var got) ? got : byWhole[sp.Whole] = PiecesOf(sp.Whole).ToList();
                        int at = pieces.FindIndex(x => ReferenceEquals(x, sp.Piece));
                        if (sNear >= mouth - 0.01)
                        {
                            // past a node the street was cut back for (today's cap there): run on back to the mouth
                            if (sNear > mouth + 0.05 && RunOn(a, sp, sNear, mouth) is { } on) { pieces[at] = Copy(sp.Piece, on, Carried(sp, carried)); touched.Add(sp.Link); }
                            else if (carried is not null) { pieces[at] = Copy(sp.Piece, sp.Piece.Points, Carried(sp, carried)); touched.Add(sp.Link); }
                            break;
                        }
                        double len = sp.Length, left = mouth - sNear;
                        touched.Add(sp.Link);
                        if (len <= left + 0.05) { carried ??= JunctionEnd(sp); pieces.RemoveAt(at); continue; }
                        var points = sp.TowardJunction ? StreetPlanner.Slice(sp.Piece, 0, len - left) : StreetPlanner.Slice(sp.Piece, left, double.PositiveInfinity);
                        pieces[at] = Copy(sp.Piece, points, Carried(sp, carried));
                        break;
                    }
                    // (a link the mouth passes whole goes: it lies under the core)
                    foreach (var (whole, pieces) in byWhole)
                        Replace(whole, segmentOf[street.First(x => ReferenceEquals(x.Whole, whole)).Link].Tile, pieces);
                    stats.Trimmed++;
                }
                else if (delta < -0.01 && RunOn(a, first, mouth - delta, mouth) is { } points)
                {
                    // run on toward the node along the axis
                    var pieces = PiecesOf(first.Whole).ToList();
                    pieces[pieces.FindIndex(x => ReferenceEquals(x, first.Piece))] = Copy(first.Piece, points);
                    Replace(first.Whole, first.Tile, pieces);
                    stats.Extended++;
                }
            }

        // a merged core's streets between its members lie under it: none left (#818 phase 5c)
        var mergedOf = mine.Where(p => p.Merged is not null).SelectMany(p => p.Nodes.Select(n => (n, p))).ToDictionary(x => x.n, x => x.p);
        // (a roundabout's ring too, whatever node splits it: a tile's edge, #854)
        var rings = mine.Where(p => p.Merged?.Ring is not null).ToList();
        bool OnRing(int node, JunctionPlan p) => node >= 0 && p.Merged!.Ring is { } r && Math.Abs(net.Nodes[node].Position.DistanceTo(r.Centre) - r.Radius) <= 2.5;
        bool Under(RoadLink l) => mergedOf.TryGetValue(l.StartNode, out var ps) && mergedOf.TryGetValue(l.EndNode, out var pe) && ps == pe
            || rings.Any(p => OnRing(l.StartNode, p) && OnRing(l.EndNode, p));
        if (mergedOf.Count > 0)
            for (int link = 0; link < net.Links.Count; link++)
                if (Under(net.Links[link]) && segmentOf.TryGetValue(link, out var so))
                {
                    Replace(so.Segment, so.Tile, []);
                    touched.Add(link);
                    stats.InnerEmptied++;
                }

        // a street's piece split at <at> m from its junction end: the junction side returned, the yield flags kept on their ends
        RoadSegment? Split(StreetPiece sp, double at)
        {
            double len = sp.Length;
            if (at < 0.05 || at > len - 0.05) return null;
            var near = sp.TowardJunction ? StreetPlanner.Slice(sp.Piece, len - at, double.PositiveInfinity) : StreetPlanner.Slice(sp.Piece, 0, at);
            var far = sp.TowardJunction ? StreetPlanner.Slice(sp.Piece, 0, len - at) : StreetPlanner.Slice(sp.Piece, at, double.PositiveInfinity);
            if (near.Length < 6 || far.Length < 6) return null;
            var a = sp.Piece.Attributes;
            // (#2231: an end's control goes with its yield bit)
            var nearPiece = Copy(sp.Piece, near, a.Cut(keepsStart: !sp.TowardJunction, keepsEnd: sp.TowardJunction));
            var farPiece = Copy(sp.Piece, far, a.Cut(keepsStart: sp.TowardJunction, keepsEnd: !sp.TowardJunction));
            var pieces = PiecesOf(sp.Whole).ToList();
            int i = pieces.FindIndex(x => ReferenceEquals(x, sp.Piece));
            pieces.RemoveAt(i);
            pieces.InsertRange(i, sp.TowardJunction ? [farPiece, nearPiece] : [nearPiece, farPiece]);
            Replace(sp.Whole, sp.Tile, pieces);
            return nearPiece;
        }
        // the street split at <at> m out from the arm's mouth
        void SplitStreetAt(ArmPlan a, double at)
        {
            double d = 0;
            foreach (var sp in Street(a))
            {
                double len = sp.Length;
                if (at > d + 0.05 && at < d + len - 0.05) { Split(sp, at - d); return; }
                d += len;
                if (d > at) return;
            }
        }

        // 2b. the kerbs lowered where a crosswalk crosses the sides (#711): its stretch and 0.6 m either way, its own pieces
        foreach (var jp in mine)
            foreach (var ex in jp.Exterior)
            {
                if (ex.Crosswalk is not { } cw) continue;
                double from = Math.Max(0, cw.From - RampMargin), to = cw.To + RampMargin;
                SplitStreetAt(ex.Arm, from);
                SplitStreetAt(ex.Arm, to);
                double d = 0;
                var lower = new List<StreetPiece>();
                foreach (var sp in Street(ex.Arm))
                {
                    double len = sp.Length;
                    if (d >= from - 0.06 && d + len <= to + 0.06) lower.Add(sp);
                    d += len;
                    if (d > to) break;
                }
                foreach (var sp in lower)
                {
                    var pieces = PiecesOf(sp.Whole).ToList();
                    int i = pieces.FindIndex(x => ReferenceEquals(x, sp.Piece));
                    if (i < 0) continue;
                    // where the walkers cross, the path takes the grass strips' width and its sloped kerb meets the road (as Lower, #711)
                    static RoadSide Fold(RoadSide s) => s.HasTrack ? s with { BikeDm = (byte)(s.BikeDm + s.VergeDm + s.BufferDm), VergeDm = 0, BufferDm = 0 } : s;
                    var at = sp.Piece.Attributes;
                    pieces[i] = Copy(sp.Piece, sp.Piece.Points, at with { Flags = at.Flags | RoadAttrFlags.LoweredKerbs, Left = Fold(at.Left), Right = Fold(at.Right) });
                    Replace(sp.Whole, sp.Tile, pieces);
                    touched.Add(sp.Link);
                }
                stats.Ramps++;
            }

        // 3. the transitions: every one cut at its end first (so no cut splits a piece another one flagged), then the pieces each
        // covers flagged, each with its TRNS record and the paint on it
        var all =mine.SelectMany(p => p.Arms).Select(a => a.Transition).OfType<Transition>().Distinct().ToList();
        // (#2930) a transition run on to the seam ends where its arm's own link does (planned to the link's end from the mouth's
        // station: a piece's sliver left beyond it would hold the old median across the lanes that run on)
        foreach (var t in all.Where(t => t.HeldToSeam && t.Far is null))
        {
            double own = 0;
            foreach (var sp in Street(t.Arm))
            {
                if (sp.Link != t.Arm.LinkId) break;
                own += sp.Length;
            }
            double old = t.Length;
            if (own <= old + 0.01) continue;
            if (own > old + 2)
            {
                // (#2944) more than a sliver past the planned seam: left as planned, the old median's piece may hold across the lanes
                Interlocked.Increment(ref HeldSeamsShort);
                var at = t.Arm.Axis?.At(0, 0) ?? default;
                Console.Error.WriteLine(FormattableString.Invariant(
                    $"  [WARN] layout write (#2944): link {t.Arm.LinkId}'s held transition ends {own - old:F1} m before its link's end (planned {old:F1} m, link {own:F1} m), mouth at {at.X:F1},{at.Y:F1}; left as planned"));
                continue;
            }
            t.Stations[^1] = own;
            if (t.Markings is { } m)
                for (int k = 0; k < m.Lines.Count; k++)
                    if (m.Lines[k].To >= old - 0.01) m.Lines[k] = m.Lines[k] with { To = own };
        }
        double streetFound = 0;   // (#2998) the street Cover found last (m), its pieces' chords
        List<(StreetPiece Piece, double From, double To)> Cover(Transition t, bool cut)
        {
            var street = Street(t.Arm);
            double d = 0, length = t.Length;
            var covered = new List<(StreetPiece Piece, double From, double To)>();
            for (int k = 0; k < street.Count && d < length - 0.01; k++)
            {
                var sp = street[k];
                double len = sp.Length;
                // the far mouth of a shared transition: the last piece covers to its end
                bool last = t.Far is not null && (k == street.Count - 1 || d + len >= length - 0.5);
                // cut where the transition ends: the junction side is the transition's
                if (cut && !last && d + len > length + 0.01 && Split(sp, length - d) is { } near)
                {
                    sp = sp with { Piece = near };
                    len = sp.Length;
                }
                // a piece another transition already holds (the two overlap there: a street too short for both) stays with it
                if (!sp.Piece.Attributes.Has(RoadAttrFlags.InTransition)) covered.Add((sp, d, Math.Min(length, d + len)));
                touched.Add(sp.Link);
                d += len;
            }
            // (#2998) a street that runs out a little before its transition does (its pieces' chords, a centimetre off the alignment
            // on a bend): the transition's far end on the street's last piece, not just short of it. One much shorter than planned
            // is a warning, its paint never squeezed onto what is there
            if (!cut && d < length - 0.01 && length - d <= 0.5 && covered.Count > 0 && covered[^1].To >= d - 0.01)
                covered[^1] = covered[^1] with { To = length };
            streetFound = d;
            return covered;
        }
        BuildProgress.Enter(BuildProgress.Stage.Paint);
        foreach (var t in all) Cover(t, cut: true);
        foreach (var t in all)
        {
            var covered = Cover(t, cut: false);
            // (#2998) the street written is the one planned: a transition over less of it ends in the street's middle
            // (the street as its pieces' chords: on a bend a quarter percent shorter than the alignment the mouths stand on)
            double got = covered.Count == 0 ? 0 : streetFound;
            // (no street left between two mouths that meet: one junction, #3017)
            if (got == 0 && t.Length <= Layout.TransitionPlanner.ShortestStreet + Layout.TransitionPlanner.MouthTolerance) Interlocked.Increment(ref MouthsMeeting);
            else if (got < t.Length - Layout.TransitionPlanner.MouthTolerance - 0.0025 * t.Length)
            {
                Interlocked.Increment(ref TransitionsWrittenShort);
                var at = t.Arm.Axis?.At(0, 0) ?? default;
                Console.Error.WriteLine(FormattableString.Invariant(
                    $"  [WARN] layout write (#2998): link {t.Arm.LinkId}'s {(t.Far is null ? "transition" : "joined transition")} is written over {got:F2} m of street, planned over {t.Length:F2} m, mouth at {at.X:F1},{at.Y:F1}"));
            }
            var clear = ClearOf(t, mine);
            var clearRiders = ClearOf(t, mine, riders: true);
            foreach (var (sp, from, to) in covered)
            {
                // a point at every station the transition's widths change at: the game builds the section at the piece's points only,
                // so a kerb between two far points ran straight past a pocket's taper (the user, Oct 17)
                double pieceLen = sp.Length;
                var at = t.Stations.Where(s => s > from + 0.05 && s < to - 0.05).Select(s => sp.TowardJunction ? pieceLen - (s - from) : s - from);
                var flagged = Copy(sp.Piece, WithPointsAt(sp.Piece.Points, at), sp.Piece.Attributes with { Flags = sp.Piece.Attributes.Flags | RoadAttrFlags.InTransition });
                var pieces = PiecesOf(sp.Whole).ToList();
                pieces[pieces.FindIndex(x => ReferenceEquals(x, sp.Piece))] = flagged;
                Replace(sp.Whole, sp.Tile, pieces);
                var rt = PieceTransition(t, flagged, from, to, sp.TowardJunction, out int leftAdded, sp.Tile, buildings is null ? null : buildings.Contains, stats);
                Get(transitionsOf, sp.Tile).Add(rt);
                stats.Pieces++;
                var into = Get(paint, sp.Tile);
                foreach (var l in t.Markings?.Lines ?? [])
                    foreach (var (lf, lt) in Without(l.From, l.To, l.Rgba == PaintEmitter.Yellow ? clearRiders : clear))
                    {
                        double f = Math.Max(lf, from), e = Math.Min(lt, to);
                        if (e - f < 0.05) continue;
                        var (pf, pe) = sp.TowardJunction ? (to - e, to - f) : (f - from, e - from);
                        int n = t.Strips.Count;
                        int boundary = (sp.TowardJunction ? l.Boundary : n - l.Boundary) + leftAdded;
                        if (l.Lift > 0)
                        {
                            // a separated path's line (#2850): at the sidewalk's height, as plain vertices (the file rebuilds a
                            // transition's own lines on the carriageway)
                            var raised = RoadPaintGeometry.AlongTransition(rt, boundary, RoadPaint.FileOffset(sp.TowardJunction ? l.Offset : -l.Offset), (float)pf, (float)pe);
                            if (raised.Length < 6) continue;
                            for (int k = 1; k < raised.Length; k += 3) raised[k] += l.Lift;
                            into.Add(new RoadPaint { Shape = PaintShape.Polyline, Type = l.Type, Rgba = l.Rgba, Width = l.Width, Dash = l.Dash, Gap = l.Gap, Vertices = raised });
                            stats.Lines++;
                            continue;
                        }
                        if (l.OffsetTo is { } offTo)
                        {
                            // an easing line (#2381, an edge line onto the road's own): free, its points between the line at each end's offset
                            double OffAt(double s) => l.Offset + (offTo - l.Offset) * Math.Clamp((s - l.From) / Math.Max(1e-6, l.To - l.From), 0, 1);
                            float o0 = (float)(sp.TowardJunction ? OffAt(f) : -OffAt(f)), o1 = (float)(sp.TowardJunction ? OffAt(e) : -OffAt(e));
                            var v0 = RoadPaintGeometry.AlongTransition(rt, boundary, o0, (float)pf, (float)pe);
                            var v1 = RoadPaintGeometry.AlongTransition(rt, boundary, o1, (float)pf, (float)pe);
                            if (v0.Length != v1.Length || v0.Length < 6) continue;
                            // (the piece runs pf to pe; at f's end the offset is o0 whichever way: toward the junction pf is e's end)
                            var run = new double[v0.Length / 3];
                            for (int k = 1; k < run.Length; k++)
                                run[k] = run[k - 1] + Math.Sqrt(Math.Pow(v0[k * 3] - v0[k * 3 - 3], 2) + Math.Pow(v0[k * 3 + 2] - v0[k * 3 - 1], 2));
                            var v = new float[v0.Length];
                            for (int k = 0; k < run.Length; k++)
                            {
                                double g = run[^1] > 1e-6 ? run[k] / run[^1] : 0;   // 0 at pf, 1 at pe
                                double toF = sp.TowardJunction ? 1 - g : g;           // 0 at f's end, 1 at e's
                                for (int c = 0; c < 3; c++) v[k * 3 + c] = (float)(v0[k * 3 + c] + (v1[k * 3 + c] - v0[k * 3 + c]) * toF);
                            }
                            into.Add(new RoadPaint { Shape = PaintShape.Polyline, Type = l.Type, Rgba = l.Rgba, Width = l.Width, Dash = l.Dash, Gap = l.Gap, Vertices = v });
                            stats.Lines++;
                            continue;
                        }
                        into.Add(RoadPaint.AlongTransition(rt, boundary, l.Type, l.Rgba, l.Width, l.Dash, l.Gap,
                            sp.TowardJunction ? l.Offset : -l.Offset, pf, pe));
                        stats.Lines++;
                    }
            }
            Marks(t, covered, paint, stats, clear);
            if (mine.First(p => p.Arms.Contains(t.Arm)) is { } owner && !stats.WithTransitions.Contains(owner.Centre)) stats.WithTransitions.Add(owner.Centre);
            stats.Transitions++;
        }

        // 4. the streets' own paint laid again on what the transitions leave of them
        foreach (int link in touched)
        {
            if (!segmentOf.TryGetValue(link, out var so) || !paintStation.TryGetValue(link, out var ps)) continue;
            // an explicit cross section's street (#2113) is painted by its strips (WriteExplicitStreets), never by the rules
            if (so.Segment.Attributes.Explicit is not null) continue;
            var into = Get(paint, so.Tile);
            into.RemoveAll(p => p.IsOf(so.Painted));   // (its letters too, #2980: "BUS" stood twice)
            var pieces = PiecesOf(so.Segment);
            double s = 0;
            for (int i = 0; i < pieces.Count;)
            {
                if (pieces[i].Attributes.Has(RoadAttrFlags.InTransition)) { s += RoadPaintGeometry.Length(pieces[i].Points); i++; continue; }
                int j = i;
                var points = new List<float>();
                double runFrom = s;
                while (j < pieces.Count && !pieces[j].Attributes.Has(RoadAttrFlags.InTransition))
                {
                    var pp = pieces[j].Points;
                    points.AddRange(points.Count == 0 ? pp : pp.Skip(3));
                    s += RoadPaintGeometry.Length(pp);
                    j++;
                }
                if (points.Count >= 6)
                    PaintEmitter.Emit(Copy(so.Painted, points.ToArray()), ps.Station + runFrom, into, i == 0 && ps.Start, j == pieces.Count && ps.End, bikeLanes: false, tile: so.Tile);
                i = j;
            }
        }

        // 4b. the sidewalk corners each core gives its corner builder (phase 4): between two arms, their first pieces' ends at the
        // mouths and the core's kerb from arm A's mouth corner round to arm B's, on the core's heights
        foreach (var jp in mine)
        {
            if (!capOfPlan.TryGetValue(jp, out var hc)) continue;
            var (home, cap) = hc;
            var core = jp.Core!;
            var anchors = new List<(Vec2 At, float Height)>();
            foreach (var m in core.Mouths)
                if (net.Links[jp.Arms.First(a => a.Arm == m.Arm).LinkId].Tag is Source s) anchors.Add(((m.Left + m.Right) * 0.5, s.SampleHeight((m.Left + m.Right) * 0.5)));
            Vec2 Local2(Vec2 p) => new(p.X - Plane.West(home), p.Y - Plane.North(home));
            Vec2? EndOf(ArmPlan a)
            {
                var street = Street(a);
                if (street.Count == 0) return null;   // (any tile: a block has one frame, #1660)
                var p = street[0].Piece.Points;
                int at = street[0].TowardJunction ? p.Length - 3 : 0;
                return new Vec2(p[at], -p[at + 2]);
            }
            var list = new List<CornerPlanner.CornerInput>();
            foreach (var c in core.Corners)
            {
                if (c.Shape == CornerShape.Gore || c.Kerb.Count == 0) continue;
                var a = jp.Arms.First(x => x.Arm == c.ArmA);
                var b = jp.Arms.First(x => x.Arm == c.ArmB);
                if (EndOf(a) is not { } ea || EndOf(b) is not { } eb) continue;
                var ma = core.Mouths.First(m => m.Arm == c.ArmA);
                var mb = core.Mouths.First(m => m.Arm == c.ArmB);
                var line = new List<(Vec2 P, float Y)>();
                foreach (var p in c.Kerb.Prepend(ma.Right).Append(mb.Left))
                    if (line.Count == 0 || line[^1].P.DistanceTo(Local2(p)) > 0.01) line.Add((Local2(p), HeightAt(anchors, p)));
                if (line.Count < 2) continue;
                list.Add(new CornerPlanner.CornerInput(ea, eb, new CornerPlanner.KerbArc(line, a.Axis!.DirAt(ma.Station), b.Axis!.DirAt(mb.Station))));
            }
            if (!coreCorners.TryGetValue(home, out var byCap)) coreCorners[home] = byCap = new(ReferenceEqualityComparer.Instance);
            // (a paved apron: flush, no sidewalk corner round its core, #854)
            // (today's cap written as a core keeps today's sidewalk corners)
            // (but where an arm has no piece left, its whole street under the cores of the junctions beyond: today's corners pair the
            // pieces that meet the cap, and would run a sidewalk across that arm, #2934: a roundabout's node laid apart)
            if (core.IsCap && jp.Arms.All(a => EndOf(a) is not null)) continue;
            byCap[cap] = jp.Apron || core.IsCap ? [] : list;
            if (jp.Apron && !jp.Beyond)
            {
                stats.Aprons++;
                if (Environment.GetEnvironmentVariable("APRONDBG") is not null) Console.WriteLine(FormattableString.Invariant($"[apron] {jp.Centre.X:F0},{jp.Centre.Y:F0} {jp.Arms.Count} arms"));
            }
        }

        // 5. the exterior (phase 4): every arm's bars, refuge and signs
        TramNet? tramNet = null;   // the block's tram tracks, read once a core has trams (#1057)
        BuildProgress.Enter(BuildProgress.Stage.Lights);
        int lit = 0;
        foreach (var jp in mine)
        {
            BuildProgress.Within(lit++, mine.Count);
            WriteExterior(jp, result, segmentOf, finalPieces, paint, areas, signs, signalStats, stats, PoleClear);
            var capHere = capOfPlan.TryGetValue(jp, out var hc2) ? hc2.Cap : null;
            WriteCoreLines(jp, result, capHere, paint, stats);
            // the trams' ways through the core (#1057): their approaches' tram groups, lanes and heads, their paths
            // (#1660: a junction of the band too, whose core another block writes: its signal plan, and so its walkers' lines, as that block's)
            var tramWays = capHere is null && !jp.Beyond ? [] : TramWays(jp, tramNet ??= new TramNet(result), jp.Beyond ? new LayoutWriteStats() : stats);
            var plan = jp.Lights ? WriteSignals(jp, result, signals, approaches, cantons, signalStats, stats, signs, PoleClear, buildings is null ? null : buildings.Contains,
                TransitArms(jp, tramWays), gantries, areas, PoleBlock) : null;
            // (#1691) a band junction's record too, filed under its centre's tile as WriteSignals files it: its trams' stop lines
            // lie where they lie, maybe in this block's tiles (the home block's, past a cut, were never written)
            short signalIndex = plan is null ? (short)-1
                : capOfPlan.TryGetValue(jp, out var hs) ? (short)(Get(signals, hs.Home).Count - 1)
                : jp.Beyond ? (short)(Get(signals, Plane.TileAt(jp.Centre.X, jp.Centre.Y)).Count - 1) : (short)-1;
            if (plan is not null && tramWays.Count > 0)
                TramLanes(jp, tramWays, Get(approaches, Plane.TileAt(jp.Centre.X, jp.Centre.Y)), signalIndex, jp.Beyond ? new LayoutWriteStats() : stats, paint);
            var tramLines = plan is not null && tramWays.Count > 0 ? TramLines(jp, plan, tramWays) : null;
            if (capHere is not null && capOfPlan.TryGetValue(jp, out var hp))
            {
                WritePaths(jp, hp.Home, capHere, plan, signalIndex, jp.Core!.Connectors);
                WriteTramPaths(jp, hp.Home, capHere, plan, signalIndex, tramWays, pathsOf, stats);
            }
            var landings = new List<Vec2>();
            var rides = new List<Connector>();
            WriteBikeCrossings(jp, result, segmentOf, finalPieces, plan, capHere, paint, bridges, pathEnds, stats, landings, rides);
            // the riders' ways from path to path (#971), as junction paths beside the core's
            if (capHere is not null && capOfPlan.TryGetValue(jp, out var hr) && rides.Count > 0)
            {
                WritePaths(jp, hr.Home, capHere, plan, signalIndex, rides);
                stats.PathRides += rides.Count;
            }
            // the lights timed from the conflict times between their movements, now that every way through is laid (#979)
            if (plan is not null && jp.Core is not null)
            {
                var table = ConflictTimes.Of(jp, plan, rides, c => PathGroup(plan, jp.Arms.FindIndex(x => x.Arm == c.FromArm), c.Move, c.Kind), laid: c => OntoPath(jp, c)?.Way, trams: tramLines);
                bool dbgHere = Environment.GetEnvironmentVariable("CTDBG") is { } dbgAt && dbgAt.Split(',') is [var de, var dn]
                    && Math.Abs(jp.Centre.X - double.Parse(de, System.Globalization.CultureInfo.InvariantCulture)) < 20
                    && Math.Abs(jp.Centre.Y - double.Parse(dn, System.Globalization.CultureInfo.InvariantCulture)) < 20;
                SignalPlan.DebugTiming = dbgHere && Environment.GetEnvironmentVariable("CTDBG2") is not null;
                if (dbgHere && Environment.GetEnvironmentVariable("CTDBG2") is null)
                {
                    string Name(int g) => $"{plan.Groups[g].Kind}/{plan.Groups[g].Moves}/a{plan.Groups[g].Arm}";
                    var lines = ConflictTimes.Lines(jp, plan, rides, c => PathGroup(plan, jp.Arms.FindIndex(x => x.Arm == c.FromArm), c.Move, c.Kind), c => OntoPath(jp, c)?.Way, tramLines);
                    for (int g = 0; g < plan.Groups.Count; g++)
                        for (int h = 0; h < plan.Groups.Count; h++)
                            if (!float.IsNaN(table[g, h]) && table[g, h] > 4)
                            {
                                // the worst pair of lines
                                var worst = lines.Where(l => l.Group == g).SelectMany(a => lines.Where(l => l.Group == h).Select(b => (a, b, t: ConflictTimes.Time(a, b))))
                                    .Where(x => x.t is not null).MaxBy(x => x.t!.Value);
                                var m = ConflictTimes.Meet(worst.a, worst.b);
                                Console.WriteLine($"[ct] {Name(g)} -> {Name(h)}: {table[g, h]:F1} s (amber {worst.a.Amber:F1}, clear {m?.Clear:F1} m at {worst.a.Clear:F1} m/s, enter {m?.Enter:F1} m at {worst.b.Enter:F1} m/s, {worst.a.Mover} vs {worst.b.Mover})");
                            }
                }
                bool retimed = plan.Retime(table);
                // a plan the conflict times cannot time with its trams (#1057; not for its length: past 120 s it is squeezed, then
                // kept and reported, #1161): their leads dropped first, then timed for a short tram (26 m, three sections), then for
                // the cars' phases alone (their trams not in the conflict times)
                // (a bus lane's transit groups lead too, #1107: their leads go first as well; the rest is the trams')
                bool buses = plan.Groups.Any(g => g.Bus);
                if ((tramWays.Count > 0 || buses) && !retimed)
                {
                    plan.TramLeads = false;
                    retimed = plan.Retime(table);
                    if (tramWays.Count > 0) stats.TramLeadsDropped++; else stats.BusLeadsDropped++;
                    if (!retimed && tramWays.Count > 0)
                    {
                        tramLines = TramLines(jp, plan, tramWays, ConflictTimes.TramShortLength);
                        table = ConflictTimes.Of(jp, plan, rides, c => PathGroup(plan, jp.Arms.FindIndex(x => x.Arm == c.FromArm), c.Move, c.Kind), laid: c => OntoPath(jp, c)?.Way, trams: tramLines);
                        retimed = plan.Retime(table);
                        stats.TramTimedShort++;
                    }
                    if (!retimed && tramWays.Count > 0)
                    {
                        tramLines = null;
                        table = ConflictTimes.Of(jp, plan, rides, c => PathGroup(plan, jp.Arms.FindIndex(x => x.Arm == c.FromArm), c.Move, c.Kind), laid: c => OntoPath(jp, c)?.Way);
                        retimed = plan.Retime(table);
                        stats.TramUntimed++;
                        if (stats.TramUntimedAt.Count < 8) stats.TramUntimedAt.Add(new Vec2(Math.Round(jp.Centre.X), Math.Round(jp.Centre.Y)));
                    }
                }
                if (tramWays.Count > 0 || buses) CountTransitLeads(jp, plan, stats);
                // squeezed to 120 s, else over it (#1161: "squeeze to 120s, and then only allow overflow but report until 1120 lands")
                if (plan.Squeezed) stats.CyclesSqueezed++;
                if (plan.Overflows) stats.CyclesOver.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{jp.Centre.X:F0},{jp.Centre.Y:F0} {plan.Cycle:F0} s {plan.PhaseCount} phases{(tramWays.Count > 0 ? " trams" : "")}"));
                if (retimed) stats.SignalsRetimed++; else stats.SignalsNotRetimed++;
                SignalPlan.DebugTiming = false;
                // its movements and the pairs that set each green start and end, for the debug view's trails and movers (#979, the user)
                // (not timed from them: its walkers' lines all the same, the walk graph's crossings, #1176)
                var movements = ConflictTimes.Lines(jp, plan, rides, c => PathGroup(plan, jp.Arms.FindIndex(x => x.Arm == c.FromArm), c.Move, c.Kind), c => OntoPath(jp, c)?.Way, tramLines);
                if (!retimed) movements = movements.Where(l => l.Mover == ConflictTimes.Mover.Walker).ToList();
                // every planned junction's walkers' crossings, whichever block writes its signal (#1660): the tram beds under them (#1179)
                foreach (var l in movements.Where(l => l.Mover == ConflictTimes.Mover.Walker && l.Points.Count >= 2)) (_walkerCrossings ??= []).Add((l.Points[0], l.Points[^1]));
                if (UnlitStages.TryGetValue(plan, out var unlitWalkers)) foreach (var (ua, ub) in unlitWalkers) (_walkerCrossings ??= []).AddRange([(ua, ub), (ub, ua)]);
                if (signalIndex >= 0 && capOfPlan.TryGetValue(jp, out var hc))
                {
                    var record = Get(signals, hc.Home)[signalIndex];
                    var lines = movements;
                    var timedLines = new Dictionary<ConflictTimes.Line, RoadConflictLine>(ReferenceEqualityComparer.Instance);
                    foreach (var l in lines)
                        record.ConflictLines.Add(timedLines[l] = new RoadConflictLine
                        {
                            Group = (byte)l.Group, Mover = (ConflictMover)l.Mover, ClearSpeed = (float)l.Clear, EnterSpeed = (float)l.Enter,
                            Amber = (float)l.Amber, Length = (float)l.Length,
                            Points = Local(hc.Home, Polyline.Simplify(l.Points, 0.05), p => capHere is null ? 0f : CapHeightAt(capHere, hc.Home, p), 0f),
                        });
                    // an unlit middle stage's walkers (#1176): their line, both ways, no group (255): they give way to the trams there
                    if (UnlitStages.TryGetValue(plan, out var unlitStages))
                        foreach (var (ua, ub) in unlitStages)
                            foreach (var (from, to) in (ReadOnlySpan<(Vec2, Vec2)>)[(ua, ub), (ub, ua)])
                                record.ConflictLines.Add(new RoadConflictLine
                                {
                                    Group = RoadConflictLine.NoGroup, Mover = ConflictMover.Walker, ClearSpeed = (float)ConflictTimes.WalkClear,
                                    EnterSpeed = (float)ConflictTimes.WalkEnter, Amber = 0f, Length = (float)ConflictTimes.WalkLength,
                                    Points = Local(hc.Home, [from, to], p => capHere is null ? 0f : CapHeightAt(capHere, hc.Home, p), 0f),
                                });
                    if (retimed) record.ConflictPairs.AddRange(BindingPairs(plan, table, lines, timedLines));
                    stats.ConflictPairs += record.ConflictPairs.Count;
                    stats.ConflictLines += record.ConflictLines.Count;
                }
                // CTTABLE=E,N,file.json: a junction's table with its groups, for a look at it
                if (Environment.GetEnvironmentVariable("CTTABLE") is { } tableAt && tableAt.Split(',') is [var te, var tn, var tfile]
                    && Math.Abs(jp.Centre.X - double.Parse(te, System.Globalization.CultureInfo.InvariantCulture)) < 20
                    && Math.Abs(jp.Centre.Y - double.Parse(tn, System.Globalization.CultureInfo.InvariantCulture)) < 20)
                {
                    // JSON nodes, not an anonymous type: the reflection serializer is off in a trimmed build (#2088); same bytes
                    static JsonArray Arr<T>(IEnumerable<T> items, Func<T, JsonNode?> node) => new(items.Select(node).ToArray());
                    var names = Arr(plan.Groups, g => new JsonObject
                    {
                        ["kind"] = g.Kind.ToString(), ["moves"] = g.Moves.ToString(), ["arm"] = g.Arm,
                        ["heading"] = plan.Arms[g.Arm].Heading,
                        ["green"] = Arr(g.Intervals.Where(v => v.Aspect == SignalAspect.Green), v => new JsonArray(v.From, v.To)),
                    });
                    var rows = Arr(Enumerable.Range(0, plan.Groups.Count), g => Arr(Enumerable.Range(0, plan.Groups.Count),
                        h => float.IsNaN(table[g, h]) ? null : (JsonNode)table[g, h]));
                    var conflict = plan.Conflicts();
                    var kinds = Arr(Enumerable.Range(0, plan.Groups.Count), g => Arr(Enumerable.Range(0, plan.Groups.Count),
                        h => (JsonNode)conflict[g, h].ToString()));
                    File.WriteAllText(tfile, new JsonObject
                    {
                        ["centre"] = new JsonArray(jp.Centre.X, jp.Centre.Y), ["cycle"] = plan.Cycle, ["groups"] = names, ["times"] = rows,
                        ["conflicts"] = kinds,
                    }.ToJsonString());
                }
            }
            // a corner a path crossing ends on is laid as beside a crosswalk (the user, Oct 14 2026)
            if (landings.Count == 0 || !capOfPlan.TryGetValue(jp, out var hc3) || !coreCorners.TryGetValue(hc3.Home, out var byCap3)
                || !byCap3.TryGetValue(hc3.Cap, out var inputs)) continue;
            for (int k = 0; k < inputs.Count; k++)
            {
                var line = inputs[k].Arc.Line.Select(q => new Vec2(q.P.X + Plane.West(hc3.Home), q.P.Y + Plane.North(hc3.Home))).ToList();
                if (landings.Any(p => DistanceToPolyline(line, p) < LandingReach)) { inputs[k] = inputs[k] with { Landing = true }; stats.CornersLanded++; }
            }
        }
    }

    /// <summary>
    /// A transition's record over one piece it covers, from station <paramref name="from"/> to <paramref name="to"/> (from its
    /// mouth): its stations there along the piece's drawing, its strips seen along the drawing (mirrored where the piece is drawn
    /// away from the junction), every number rounded as the file keeps it.
    /// </summary>
    private static RoadTransition PieceTransition(Transition t, RoadSegment piece, double from, double to, bool towardJunction, out int leftAdded,
        TileId tile = default, Func<Vec2, bool>? wall = null, LayoutWriteStats? stats = null)
    {
        float pieceLength = SegmentSections.Stations(piece)[^1];
        var knots = t.Stations.Where(s => s > from + 0.01 && s < to - 0.01).Prepend(from).Append(to).ToList();
        // the piece's stations, ascending along its drawing, scaled onto its own length
        double span = Math.Max(1e-6, to - from);
        var order = knots.Select(s => (Piece: (towardJunction ? to - s : s - from) / span * pieceLength, At: Math.Min(s, t.Length))).OrderBy(x => x.Piece).ToList();
        var stations = order.Select(x => RoadTransition.Cm(x.Piece)).ToArray();
        stations[0] = 0;
        stations[^1] = RoadTransition.Cm(pieceLength);
        int n = t.Strips.Count;
        int first = t.Strips.FindIndex(x => x.Strip.InCarriageway), last = t.Strips.FindLastIndex(x => x.Strip.InCarriageway);
        var strips = new List<RoadTransitionStrip>(n);
        for (int j = 0; j < n; j++)
        {
            int k = towardJunction ? j : n - 1 - j;
            var x = t.Strips[k].Strip;
            sbyte travel = x.Way == StripWay.None || x.Kind == StripKind.Hatch ? (sbyte)0 : (x.Way == StripWay.In) == towardJunction ? (sbyte)1 : (sbyte)-1;
            // a band is the piece's own (the street planner's: a gap for a driveway, a narrower sidewalk) changed as the transition
            // changes it from the normal section: a transition changes widths, the street decides the rest
            double? own = null;
            if (k < first || k > last)
            {
                // the side it lies on, along the piece's drawing
                bool rightOfDrawing = (k > last) == towardJunction;
                own = BandWidth(rightOfDrawing ? piece.Attributes.Right : piece.Attributes.Left, x.Kind);
            }
            double normal = 0;
            foreach (var y in t.Arm.Normal.Strips) if (y.Id == x.Id) normal = y.Width;
            strips.Add(new RoadTransitionStrip
            {
                Kind = x.Kind, Id = x.Id, Travel = travel, Moves = x.Moves, Flags = x.SharedWithBikes ? TransitionStripFlags.SharedWithBikes : 0,
                Widths = order.Select(o => RoadTransition.Cm(own is { } w ? Math.Max(0, w + t.WidthAt(k, o.At) - normal) : t.WidthAt(k, o.At))).ToArray(),
            });
        }
        // a band the piece has and the transition does not (its arm's normal section came from the street's last piece, bare
        // beside a tram: #1770) is the piece's own all along
        var added = new List<RoadTransitionStrip>();
        leftAdded = AddOwnBands(strips, piece.Attributes.Left, piece.Attributes.Right, stations.Length, added);
        var rt = new RoadTransition
        {
            Segment = piece, Stations = stations, Strips = strips, Anchor = (towardJunction ? t.Anchor : n - t.Anchor) + leftAdded,
            Centre = order.Select(o => RoadTransition.Cm(towardJunction ? t.CentreAt(o.At) : -t.CentreAt(o.At))).ToArray(),
        };
        if (stats is not null && added.Count > 0)
        {
            stats.BandsKept += added.Count;
            foreach (var x in added) stats.BandsKeptOf[x.Kind] = stats.BandsKeptOf.GetValueOrDefault(x.Kind) + 1;
            if (stats.BandsKeptAt.Count < 400 && piece.PointCount > 0)
                stats.BandsKeptAt.Add(new Vec2(Plane.West(tile) + piece.Points[0], Plane.North(tile) - piece.Points[2]));
        }
        if (wall is not null && added.Count > 0)
        {
            int narrowed = KeepOffWalls(rt, added, tile, wall);
            if (stats is not null) stats.BandsNarrowed += narrowed;
        }
        return rt;
    }

    /// <summary>
    /// An added band (<see cref="AddOwnBands"/>) the street planner measured from the piece's own kerb, not from the transition's
    /// widened one: where it would reach a building pushed out, it keeps its outer edge where the street laid it and narrows as
    /// the carriageway widens (to nothing where the widening takes it all). A band clear of walls stays as wide as the street's.
    /// </summary>
    private static int KeepOffWalls(RoadTransition rt, List<RoadTransitionStrip> added, TileId tile, Func<Vec2, bool> wall)
    {
        int count = 0;
        var seg = rt.Segment;
        var p = seg.Points;
        int np = seg.PointCount;
        var along = SegmentSections.Stations(seg);
        // the point at plan metre s along the piece and its right-hand normal, in the network's plane (E, N)
        (Vec2 At, Vec2 Right) Frame(double s)
        {
            int i = 1;
            while (i < np - 1 && along[i] < s) i++;
            double len = Math.Max(1e-6, along[i] - along[i - 1]);
            double f = Math.Clamp((s - along[i - 1]) / len, 0, 1);
            double e0 = p[i * 3 - 3], n0 = -p[i * 3 - 1], e1 = p[i * 3], n1 = -p[i * 3 + 2];
            double de = (e1 - e0) / len, dn = (n1 - n0) / len;
            return (new Vec2(Plane.West(tile) + e0 + (e1 - e0) * f, Plane.North(tile) + n0 + (n1 - n0) * f), new Vec2(dn, -de));
        }
        float half = seg.Width * 0.5f;
        foreach (var strip in added)
        {
            int k = rt.Strips.IndexOf(strip);
            var (first, last) = rt.Carriageway;
            bool onRight = k > last;
            // its outer edge in the street's own section: the kerb and the bands from it out to this one at their own widths
            var side = onRight ? seg.Attributes.Right : seg.Attributes.Left;
            double ownOuter = half;
            foreach (var kind in BandOrder)
            {
                double w = BandWidth(side, kind);
                if (kind != StripKind.Sidewalk && side.KerbCm <= 0) w = 0;
                ownOuter += w;
                if (kind == strip.Kind) break;
            }
            bool Hits(double s)
            {
                var (from, to) = rt.SpanAt(k, s);
                var (at, right) = Frame(s);
                foreach (double f in (ReadOnlySpan<double>)[0.5, 0.95])
                {
                    double off = from + (to - from) * f;
                    if (wall(at + right * off)) return true;
                }
                return false;
            }
            var st = rt.Stations;
            var narrowed = new bool[st.Length];
            for (int j = 0; j < st.Length; j++)
            {
                narrowed[j] |= Hits(st[j]);
                if (j + 1 < st.Length && Hits((st[j] + st[j + 1]) * 0.5)) narrowed[j] = narrowed[j + 1] = true;
            }
            bool any = false;
            for (int j = 0; j < st.Length; j++)
            {
                if (!narrowed[j]) continue;
                var (from, to) = rt.SpanAt(k, st[j]);
                double inner = onRight ? from : -to;
                float w = RoadTransition.Cm(Math.Clamp(ownOuter - inner, 0, strip.Widths[j]));
                any |= w < strip.Widths[j];
                strip.Widths[j] = w;
            }
            if (any) count++;
        }
        return count;
    }

    /// <summary>A side's bands outward from the kerb, in the street planner's order (<c>Section.Bands</c>).</summary>
    private static readonly StripKind[] BandOrder = [StripKind.Verge, StripKind.Path, StripKind.Buffer, StripKind.Sidewalk];

    /// <summary>
    /// Adds to a piece's transition strips (<paramref name="strips"/>, along the piece's drawing, left to right) every band its
    /// street sides have and the strips lack on that side, at the side's own width at every one of <paramref name="stations"/>,
    /// in its place outward from the kerb (#1770: a transition changes widths, the street decides which bands there are; a
    /// transition planned from a normal section without a side's sidewalk took that sidewalk off every piece it covered).
    /// Returns how many went in on the left (before the carriageway), so the anchor and paint boundaries move by as many.
    /// </summary>
    public static int AddOwnBands(List<RoadTransitionStrip> strips, RoadSide left, RoadSide right, int stations, List<RoadTransitionStrip>? added = null)
    {
        int first = strips.FindIndex(x => x.InCarriageway), last = strips.FindLastIndex(x => x.InCarriageway);
        if (first < 0) return 0;
        int nextId = strips.Count == 0 ? 1 : strips.Max(x => x.Id) + 1;
        int onLeft = 0;
        foreach (bool onRight in (ReadOnlySpan<bool>)[false, true])
        {
            var side = onRight ? right : left;
            foreach (var kind in BandOrder)
            {
                double width = BandWidth(side, kind);
                if (kind != StripKind.Sidewalk && side.KerbCm <= 0) width = 0;   // a path's bands only beside a kerb (Section.Bands)
                if (width < 0.05) continue;
                // the side's bands, outward from the kerb, as indices into the strips
                first = strips.FindIndex(x => x.InCarriageway);
                last = strips.FindLastIndex(x => x.InCarriageway);
                var outward = onRight ? Enumerable.Range(last + 1, strips.Count - last - 1).ToList() : Enumerable.Range(0, first).Reverse().ToList();
                if (outward.Any(k => strips[k].Kind == kind)) continue;
                int rank = Array.IndexOf(BandOrder, kind);
                // before the first band further out than it, else outermost
                int before = outward.FindIndex(k => Array.IndexOf(BandOrder, strips[k].Kind) > rank);
                int at = onRight
                    ? (before >= 0 ? outward[before] : strips.Count)
                    : (before >= 0 ? outward[before] + 1 : 0);
                float cm = RoadTransition.Cm(width);
                var band = new RoadTransitionStrip { Kind = kind, Id = nextId++, Travel = 0, Widths = Enumerable.Repeat(cm, stations).ToArray() };
                strips.Insert(at, band);
                added?.Add(band);
                if (!onRight) onLeft++;
            }
        }
        return onLeft;
    }

    /// <summary>A cap's outline may leave its kerb by this much in plan and in height (as the sides' vertices, <c>RoadStreetBuilder</c>).</summary>
    /// <summary>A crosswalk lowers the kerbs either side this far past its bars each way (#711).</summary>
    private const double RampMargin = 0.6;

    /// <summary>
    /// The signal group a junction path goes on: its arm's group for its move and kind (riders: the bike group); riders with none
    /// for the move go with the cars making it, a left turn with the left arrow (#971), else the arm's main group. -1 none.
    /// A bus path (#1107) goes on its approach's bus transit group for its move (<see cref="SignalArm.BusMoves"/>); with none (a
    /// plan built without them) with the cars making its move, else the arm's main group, so none is left unsignalled.
    /// </summary>
    public static int PathGroup(SignalPlan plan, int a, SignalMoves move, ConnectorKind kind)
    {
        if (kind == ConnectorKind.Bus)
        {
            int transit = plan.Groups.FindIndex(x => x.Arm == a && x is { Kind: SignalGroupKind.Transit, Bus: true } && (x.Moves & move) != 0);
            if (transit >= 0) return transit;
            int car = plan.Groups.FindIndex(x => x.Arm == a && x.Kind is SignalGroupKind.Car or SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow && (x.Moves & move) != 0);
            return car >= 0 ? car : plan.Groups.FindIndex(x => x.Arm == a && x.Kind == SignalGroupKind.Car && (x.Moves & SignalMoves.Through) != 0);
        }
        bool bike = kind is ConnectorKind.Bike or ConnectorKind.Path;
        int g = plan.Groups.FindIndex(x => x.Arm == a && (bike ? x.Kind == SignalGroupKind.Bike : x.Kind is SignalGroupKind.Car or SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow) && (x.Moves & move) != 0);
        if (g < 0 && bike && move == SignalMoves.Left)
            g = plan.Groups.FindIndex(x => x.Arm == a && x.Kind is SignalGroupKind.LeftArrow or SignalGroupKind.Car && (x.Moves & SignalMoves.Left) != 0
                && (x.Kind == SignalGroupKind.LeftArrow || !plan.Groups.Any(y => y.Arm == a && y.Kind == SignalGroupKind.LeftArrow)));
        if (g < 0 && bike) g = plan.Groups.FindIndex(x => x.Arm == a && x.Kind == SignalGroupKind.Car && (x.Moves & SignalMoves.Through) != 0);
        return g;
    }

    /// <summary>
    /// The pairs that set the plan's green starts (#979): for each green of each group, the group ending before it it conflicts
    /// with that leaves it the least slack against its conflict time; and for each green end, the group starting after it that
    /// it leaves the least (the user: every ending stream shown closing, the walkers' too, whose early end seldom binds); each
    /// with the pair of their lines that gives that time, each pair once, on those lines as <paramref name="written"/>.
    /// </summary>
    private static List<RoadConflictPair> BindingPairs(SignalPlan plan, float[,] table, List<ConflictTimes.Line> lines,
        Dictionary<ConflictTimes.Line, RoadConflictLine> written)
    {
        var conflicts = plan.Conflicts();
        var pairs = new List<RoadConflictPair>();
        var seen = new HashSet<(int, int)>();
        float cycle = plan.Cycle;
        List<SignalInterval> Greens(int g) => plan.Groups[g].Intervals.Where(v => v.Aspect == SignalAspect.Green).ToList();
        // the slack of g's green end before h's green start round the cycle, against their time (MaxValue where they have none)
        float Slack(int g, float end, int h, float start) =>
            g == h || conflicts[g, h] != SignalPlan.Conflict.Hard || float.IsNaN(table[g, h]) ? float.MaxValue
                : ((start - end) % cycle + cycle) % cycle - Math.Max(0f, table[g, h]);
        // a green over the cycle's seam: its piece from 0 is the end of the one up to the cycle's end
        bool Seam(int g, SignalInterval v) => v.From < 1e-3f && plan.Groups[g].Intervals[^1].Aspect == SignalAspect.Green;
        for (int h = 0; h < plan.Groups.Count; h++)
            foreach (var green in Greens(h).Where(v => !Seam(h, v)))
            {
                var (slack, best) = Enumerable.Range(0, plan.Groups.Count)
                    .Select(g => (Greens(g).Select(v => Slack(g, v.To, h, green.From)).DefaultIfEmpty(float.MaxValue).Min(), g)).Min();
                if (slack < float.MaxValue) Add(best, h);
            }
        for (int g = 0; g < plan.Groups.Count; g++)
            foreach (var green in Greens(g).Where(v => plan.Groups[g].Intervals.Count == 1 || v.To < cycle - 1e-3f || !Seam(g, plan.Groups[g].Intervals[0])))
            {
                var (slack, best) = Enumerable.Range(0, plan.Groups.Count)
                    .Select(h => (Greens(h).Where(v => !Seam(h, v)).Select(v => Slack(g, green.To, h, v.From)).DefaultIfEmpty(float.MaxValue).Min(), h)).Min();
                if (slack < float.MaxValue) Add(g, best);
            }
        return pairs;

        void Add(int g, int h)
        {
            if (!seen.Add((g, h))) return;
            var worst = lines.Where(l => l.Group == g).SelectMany(a => lines.Where(l => l.Group == h).Select(b => (a, b, t: ConflictTimes.Time(a, b))))
                .Where(x => x.t is not null).DefaultIfEmpty().MaxBy(x => x.t ?? double.MinValue);
            if (worst.a is null || ConflictTimes.Meet(worst.a, worst.b) is not var (clear, enter)) return;
            pairs.Add(new RoadConflictPair
            {
                Ending = (byte)g, Starting = (byte)h, EndingMover = (ConflictMover)worst.a.Mover, StartingMover = (ConflictMover)worst.b.Mover,
                Clear = (float)clear, Enter = (float)enter, ClearSpeed = (float)worst.a.Clear, EnterSpeed = (float)worst.b.Enter,
                Length = (float)worst.a.Length, Amber = (float)worst.a.Amber, Time = table[g, h],
                EndingLine = written[worst.a].Points, StartingLine = written[worst.b].Points,
            });
        }
    }

    /// <summary>
    /// Riders on a bike lane into an exit with no bike lane but a separated path (#971, the user: a left turn ended at the kerb edge
    /// of the exit's outer lane): carried on from their end into the path's middle a few metres out along the exit, as written and
    /// as timed (#979: the ghosts and the conflict times on it, not on the connector); null for any other connector.
    /// </summary>
    private static (List<Vec2> Way, double Offset)? OntoPath(JunctionPlan jp, Connector c)
    {
        var core = jp.Core!;
        if (c.Kind != ConnectorKind.Bike || jp.Arms.FirstOrDefault(x => x.Arm == c.ToArm) is not { Axis: { } axis } b
            || b.Mouth.Strips.Any(x => x.Kind == StripKind.BikeLane && x.Way == StripWay.Out)
            || ExteriorPlanner.SectionAt(b, 0).PathBand(right: false) is not var (centreB, _)) return null;
        // one turn from its lane to the path, wide enough to arrive along the exit (the user: not a bend on at its end)
        var mb = core.Mouths.First(m => m.Arm == b.Arm);
        var start = c.Centre[0];
        var inward = (c.Centre[1] - start) / Math.Max(c.Centre[1].DistanceTo(start), 1e-9);
        var target = axis.At(mb.Station + PathJoin, centreB);
        var outward = axis.DirAt(mb.Station);
        // straight on along its lane as far as the cars making the same turn from the arm go before they bend (the user:
        // the arc starts as late as the car's), then the turn
        double lead = core.Connectors.Where(x => x.Kind == ConnectorKind.Car && x.FromArm == c.FromArm && x.Move == c.Move && x.Centre.Count > 2)
            .Select(x => StraightLead(x.Centre)).DefaultIfEmpty(0).Max();
        lead = Math.Min(lead, Math.Max(0, (target - start).Dot(inward) - 2));
        var way = new List<Vec2> { start };
        start += inward * lead;
        // the legs of a quarter circle's Bezier through the corner the two lines make, else a third of the chord
        double chord = start.DistanceTo(target), l = chord * 0.45;
        for (int k = lead > 0 ? 0 : 1; k <= 32; k++)
        {
            double t = k / 32.0, mt = 1 - t;
            way.Add(start * (mt * mt * mt) + (start + inward * l) * (3 * mt * mt * t) + (target - outward * l) * (3 * mt * t * t) + target * (t * t * t));
        }
        return (way, centreB);
    }

    /// <summary>How far a connector runs on straight from its start before it bends by more than a few degrees (m).</summary>
    private static double StraightLead(List<Vec2> centre)
    {
        var d0 = (centre[1] - centre[0]) / Math.Max(centre[1].DistanceTo(centre[0]), 1e-9);
        double along = 0;
        for (int i = 1; i < centre.Count; i++)
        {
            var d = (centre[i] - centre[i - 1]) / Math.Max(centre[i].DistanceTo(centre[i - 1]), 1e-9);
            if (d.Dot(d0) < Math.Cos(3 * Math.PI / 180)) break;
            along += centre[i].DistanceTo(centre[i - 1]);
        }
        return along;
    }

    /// <summary>How far out along the exit a riders' turn from a bike lane joins the exit's separated path (m, #971).</summary>
    private const double PathJoin = 6;

    private const double CapPlanTolerance = 0.015, CapHeightTolerance = 0.01;

    /// <summary>
    /// The ring of <paramref name="keep"/> (indices into <paramref name="ring"/>, in order) and its heights, with a point added
    /// wherever two kept ones lie more than <paramref name="most"/> apart along the ring: on the ring's own line between its own
    /// points, its height between theirs, so the outline and its heights are the same lines; only the triangles change. A long
    /// straight kerb facing a dense corner arc otherwise had two points, and every triangle of the cap fanned out of them (#1771).
    /// </summary>
    public static (List<Vec2> Ring, List<double> Heights) KeptEvery(List<int> keep, IReadOnlyList<Vec2> ring, IReadOnlyList<double> heights, double most)
    {
        int n = ring.Count;
        var points = new List<Vec2>(keep.Count * 2);
        var ups = new List<double>(keep.Count * 2);
        for (int k = 0; k < keep.Count; k++)
        {
            int a = keep[k], b = keep[(k + 1) % keep.Count];
            points.Add(ring[a]);
            ups.Add(heights[a]);
            if (keep.Count < 2) break;
            // the ring's line from a to b, and its length
            int len = (b - a + n) % n;
            if (len == 0) len = n;
            double total = 0;
            for (int s = 0; s < len; s++) total += ring[(a + s + 1) % n].DistanceTo(ring[(a + s) % n]);
            int pieces = (int)Math.Ceiling(total / most - 1e-9);
            if (pieces < 2) continue;
            // points every total/pieces along the line, each between the ring's two points it falls between
            double step = total / pieces, at = 0;
            int seg = 0;
            double segStart = 0;
            for (int q = 1; q < pieces; q++)
            {
                at = q * step;
                while (seg < len - 1)
                {
                    double l = ring[(a + seg + 1) % n].DistanceTo(ring[(a + seg) % n]);
                    if (segStart + l >= at) break;
                    segStart += l;
                    seg++;
                }
                int i0 = (a + seg) % n, i1 = (a + seg + 1) % n;
                double sl = ring[i1].DistanceTo(ring[i0]);
                double f = sl < 1e-9 ? 0 : Math.Clamp((at - segStart) / sl, 0, 1);
                points.Add(ring[i0] + (ring[i1] - ring[i0]) * f);
                ups.Add(heights[i0] + (heights[i1] - heights[i0]) * f);
            }
        }
        return (points, ups);
    }

    /// <summary>
    /// The indices of a ring's points worth keeping (Douglas-Peucker in plan and height on each run between two points that stay):
    /// every point of <paramref name="fixedAt"/> stays.
    /// </summary>
    private static List<int> SimplifiedRing(List<Vec2> ring, List<double> heights, List<Vec2> fixedAt)
    {
        int n = ring.Count;
        var keep = new bool[n];
        for (int i = 0; i < n; i++) keep[i] = fixedAt.Any(f => f.DistanceTo(ring[i]) < 1e-6);
        if (!keep.Any(k => k)) keep[0] = true;
        void Run(int a, int b)
        {
            // points strictly between a and b round the ring
            int len = (b - a + n) % n;
            if (len < 2) return;
            double worst = 0;
            int at = -1;
            var pa = ring[a];
            var ab = ring[b] - pa;
            double l2 = ab.LengthSquared;
            for (int s = 1; s < len; s++)
            {
                int i = (a + s) % n;
                double t = l2 < 1e-12 ? 0 : Math.Clamp((ring[i] - pa).Dot(ab) / l2, 0, 1);
                double plan = ring[i].DistanceTo(pa + ab * t) / CapPlanTolerance;
                double up = Math.Abs(heights[a] + (heights[b] - heights[a]) * t - heights[i]) / CapHeightTolerance;
                double off = Math.Max(plan, up);
                if (off > 1 && off > worst) { worst = off; at = i; }
            }
            if (at < 0) return;
            keep[at] = true;
            Run(a, at);
            Run(at, b);
        }
        var fixedIdx = Enumerable.Range(0, n).Where(i => keep[i]).ToList();
        for (int k = 0; k < fixedIdx.Count; k++) Run(fixedIdx[k], fixedIdx[(k + 1) % fixedIdx.Count]);
        return Enumerable.Range(0, n).Where(i => keep[i]).ToList();
    }

    /// <summary>A band's width on a side as the street planner laid it (0 where the side has none).</summary>
    private static double BandWidth(RoadSide side, StripKind kind) => kind switch
    {
        StripKind.Sidewalk => side.SidewalkDm / 10.0,
        StripKind.Path => side.HasTrack ? side.BikeDm / 10.0 : 0,
        StripKind.Verge => side.HasTrack ? side.VergeDm / 10.0 : 0,
        StripKind.Buffer => side.HasTrack ? side.BufferDm / 10.0 : 0,
        _ => 0,
    };

    /// <summary>
    /// What a transition's paint keeps clear of (#818 phase 4): its arms' exteriors, in its own stations: at the lights everything
    /// up to the cars' line (lane lines end at a stop line), else the crosswalk and a little either side.
    /// </summary>
    private static List<(double From, double To)> ClearOf(Transition t, List<JunctionPlan> plans, bool riders = false)
    {
        var clear = new List<(double, double)>();
        foreach (var jp in plans)
            foreach (var ex in jp.Exterior)
            {
                bool near = ex.Arm == t.Arm;
                if (!near && ex.Arm != t.Far) continue;
                (double From, double To)? zone = null;
                // a bike lane's lines (<riders>) run on to its riders' line, every other one ends at the cars' line
                double stop = ex.Bars.Where(b => riders ? b.Kind == BarKind.RidersLine : b.Kind is BarKind.StopLine or BarKind.RidersLine).Select(b => b.To).DefaultIfEmpty(0).Max();
                if (jp.Lights && stop > 0) zone = (0, stop);
                else if (ex.Crosswalk is { } cw) zone = (cw.From - 0.3, cw.To + 0.3);
                if (zone is not { } z) continue;
                clear.Add(near ? z : (t.Length - z.To, t.Length - z.From));
            }
        return clear;
    }

    /// <summary>The pieces of [<paramref name="from"/>, <paramref name="to"/>] outside every range of <paramref name="clear"/>.</summary>
    private static List<(double From, double To)> Without(double from, double to, List<(double From, double To)> clear)
    {
        var parts = new List<(double, double)> { (from, to) };
        foreach (var (c0, c1) in clear)
        {
            var next = new List<(double, double)>();
            foreach (var (a, b) in parts)
            {
                if (c1 <= a || c0 >= b) { next.Add((a, b)); continue; }
                if (c0 > a) next.Add((a, c0));
                if (c1 < b) next.Add((c1, b));
            }
            parts = next;
        }
        return parts;
    }

    /// <summary>
    /// A transition's hatch stripes, arrows and bike symbols as geometry on the pieces it covers: each point (station, offset)
    /// found on its piece, on the road's height there.
    /// </summary>
    private static void Marks(Transition t, List<(StreetPiece Piece, double From, double To)> covered, Dictionary<TileId, List<RoadPaint>> paint, LayoutWriteStats stats,
        List<(double From, double To)> clear)
    {
        if (t.Markings is not { } m || covered.Count == 0) return;
        // a point of the transition on its piece: tile-local position, and the drawing's forward direction there
        (TileId Tile, float X, float Y, float Z, float Fx, float Fz, bool Toward)? At(double s, double o)
        {
            var hit = covered.FirstOrDefault(c => s >= c.From - 1e-6 && s <= c.To + 1e-6);
            if (hit.Piece is null) return null;
            var sp = hit.Piece;
            var p = sp.Piece.Points;
            double len = sp.Length, span = Math.Max(1e-6, hit.To - hit.From);
            double along = (sp.TowardJunction ? hit.To - s : s - hit.From) / span * len;
            double travelled = 0;
            for (int i = 0; i + 1 < sp.Piece.PointCount; i++)
            {
                float ax = p[i * 3], az = p[i * 3 + 2], bx = p[i * 3 + 3], bz = p[i * 3 + 5];
                double seg = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (travelled + seg < along - 1e-6 && i + 2 < sp.Piece.PointCount) { travelled += seg; continue; }
                double u = seg < 1e-9 ? 0 : Math.Clamp((along - travelled) / seg, 0, 1);
                float fx = (float)((bx - ax) / Math.Max(seg, 1e-9)), fz = (float)((bz - az) / Math.Max(seg, 1e-9));
                // right of the drawing (x east, z south): (-fz, fx); a piece drawn away from the junction sees offsets mirrored
                double off = sp.TowardJunction ? o : -o;
                float x = (float)(ax + (bx - ax) * u - fz * off), z = (float)(az + (bz - az) * u + fx * off);
                float y = (float)(p[i * 3 + 1] + (p[i * 3 + 4] - p[i * 3 + 1]) * u);
                return (sp.Tile, x, y, z, fx, fz, sp.TowardJunction);
            }
            return null;
        }
        // a hatch's stripes one mesh, as the old layout's (#406): a run of them in one tile, broken where the exterior keeps clear
        var mesh = new List<float>();
        var indices = new List<ushort>();
        (int Strip, TileId Tile)? run = null;
        void Flush()
        {
            if (run is { } r && indices.Count > 0)
                Get(paint, r.Tile).Add(new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.Hatch, Rgba = PaintEmitter.White, Vertices = mesh.ToArray(), Indices = indices.ToArray() });
            mesh.Clear();
            indices.Clear();
            run = null;
        }
        foreach (var (strip, quad) in m.Stripes)
        {
            var pts = quad.Select(q => At(q.S, q.O)).ToList();
            if (pts.Any(q => q is null) || pts.Select(q => q!.Value.Tile).Distinct().Count() > 1 || quad.Any(q => clear.Any(c => q.S > c.From && q.S < c.To)))
            {
                Flush();
                continue;
            }
            if (run != (strip, pts[0]!.Value.Tile)) { Flush(); run = (strip, pts[0]!.Value.Tile); }
            ushort b = (ushort)(mesh.Count / 3);
            mesh.AddRange(pts.SelectMany(q => new[] { q!.Value.X, q.Value.Y, q.Value.Z }));
            indices.AddRange([b, (ushort)(b + 1), (ushort)(b + 2), b, (ushort)(b + 2), (ushort)(b + 3)]);
            stats.Marks++;
        }
        Flush();
        foreach (var mark in m.Marks)
        {
            // a mark clear of the exterior: none in its stretch
            double markFrom = mark.Station - (mark.Bike ? BikePlanner.SymbolSize : mark.Bus ? PaintEmitter.BusLetterLength : PaintEmitter.ArrowLength);
            if (clear.Any(c => markFrom < c.To && mark.Station > c.From)) continue;
            var (f0, f1) = t.SpanAt(mark.Strip, mark.Station);
            double o = (f0 + f1) * 0.5;
            if (mark.Bus)
            {
                // the "BUS" letters (#1107) over the lane's middle, read by its buses: arriving ones come toward the mouth (s falling)
                if (At(markFrom, o) is not { } n0 || At(mark.Station, o) is not { } n1 || n0.Tile != n1.Tile) continue;
                var (back, front) = mark.TowardFar ? (n0, n1) : (n1, n0);
                Get(paint, n0.Tile).Add(PaintEmitter.BusText([back.X, back.Y, back.Z], [front.X, front.Y, front.Z]));
                stats.Marks++;
                continue;
            }
            if (mark.Bike)
            {
                // the symbol a metre along the lane, toward the mouth (the riders arriving) or away from it
                double s0 = mark.Station - BikePlanner.SymbolSize, s1 = mark.Station;
                if (At(s0, o) is not { } a || At(s1, o) is not { } b || a.Tile != b.Tile) continue;
                // the riders go toward the mouth (an arriving lane, s falling) or away from it; the glyph reads along the drawing
                bool ridersAlongDrawing = mark.TowardFar ? !a.Toward : a.Toward;
                var (p0, p1) = a.Toward ? (b, a) : (a, b);
                Get(paint, a.Tile).Add(new RoadPaint
                {
                    Shape = PaintShape.Polyline, Type = PaintType.BikeSymbol, Rgba = PaintEmitter.Yellow, Width = BikePlanner.SymbolSize,
                    Variant = ridersAlongDrawing ? (byte)0 : RoadPaintGeometry.BikeReversed, Vertices = [p0.X, p0.Y, p0.Z, p1.X, p1.Y, p1.Z],
                });
                stats.Marks++;
                continue;
            }
            // an arrow from its tail toward the mouth
            double tipAt = mark.Station - PaintEmitter.ArrowLength;
            if (At(mark.Station, o) is not { } tail || At(tipAt, o) is not { } tip || tail.Tile != tip.Tile) continue;
            float dx = tip.X - tail.X, dz = tip.Z - tail.Z;
            Get(paint, tail.Tile).Add(PaintEmitter.Arrow(tail.X, tail.Y, tail.Z, dx, dz, mark.Arrow, tip.Y));
            stats.Marks++;
        }
    }
}
