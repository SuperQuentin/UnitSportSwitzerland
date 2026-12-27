namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// The network stage's last step for what stands beside the road (#3009), for every profile: once every placer has run, a solid
/// point prop whose foot stands on the final carriageway (<see cref="TileRewriter.CarriagewayIndex"/>: a transition's widened lanes,
/// a plain piece, a junction core) moves out across the nearest kerb, or onto a raised island beside it wide enough. The placers
/// took their kerb from the street before the junction planner widened it (London: 970 props more than 0.25 m inside a car lane,
/// most 0.6-1.3 m behind the old kerb); this step is the one place that sees the carriageway as the game builds it.
/// <list type="bullet">
/// <item>What means something at its place across the road (<see cref="Role.Keeps"/>: a stop's totem, STOP, yield, priority and
/// DO NOT ENTER signs, STOP HERE ON RED, street-name blades) moves sideways only and is never dropped: where no spot is free it
/// takes the first past the kerb and is listed.</item>
/// <item>What repeats along the street (<see cref="Role.Repeats"/>: lights, poles, hydrants, bins, MAXIMUM signs, a lot's
/// fixtures) moves sideways, else slides along the street, else is dropped.</item>
/// <item>Named rules keep some on the road (<see cref="Role.Stays"/>): a crossover's marking, a sign on a signal pole, a lot's
/// barrier across its drive, a tram stop's sign at its track.</item>
/// <item>Props on one spot (a pole and what is mounted on it, two name blades) move together; a stop's shelter, bench and bin
/// move with its totem.</item>
/// </list>
/// The new spot is clear of every carriageway and core, and of what <c>blocked</c> says (buildings, crosswalks and their waiting
/// room, corners for what repeats) and of the other props. The runtime reads every one of these props from the tile (walkers at
/// a totem, a wooden pole's wires to the one before it, the stop's board by the nearest platform within 40 m): nothing keeps an
/// old position.
/// </summary>
public static class LaneFurniture
{
    /// <summary>What a prop may do when it stands on the carriageway.</summary>
    public enum Role
    {
        /// <summary>A named rule keeps it where it is.</summary>
        Stays,
        /// <summary>It means something at its place across the road: moved sideways only, never dropped.</summary>
        Keeps,
        /// <summary>It repeats along the street: moved sideways, else slid along the street, else dropped.</summary>
        Repeats,
    }

    /// <summary>A moved prop's foot this far behind the kerb, past its own radius (m): OTM Book 12 s. 5.6's 0.6 m minimum.</summary>
    public const double KerbClear = 0.6;

    /// <summary>A foot less than this far onto the carriageway is left alone (m): the placers' own rounding, not a misplacement.</summary>
    public const double MinDepth = 0.1;

    /// <summary>How far out past the first spot a prop is tried (m), in steps of <see cref="Step"/>.</summary>
    private const double OutReach = 3, Step = 0.25;

    /// <summary>How far past a kerb the last resort for what keeps its meaning looks (m), over every kerb and island, nearest first.</summary>
    private const double AnyReach = 8;

    /// <summary>A raised island is ground off the road for a prop at most this far from it (m): a lane's width.</summary>
    private const double IslandReach = 3.5;

    /// <summary>How far along the street a repeating prop may slide (m), in 1 m steps either way.</summary>
    private const int SlideReach = 10;

    /// <summary>A stop's furniture belongs to the totem it stands within this far of (m).</summary>
    private const double StopReach = 12;

    /// <summary>Props this close stand on one post and move together (m): back-to-back plates stand 12 cm apart (the ramps' ONE WAY).</summary>
    private const double SameSpot = 0.15;

    /// <summary>What the step did, for the network report.</summary>
    public sealed class Stats
    {
        public int Moved, Slid, Dropped;
        public SortedDictionary<string, int> MovedBy { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> DroppedBy { get; } = new(StringComparer.Ordinal);
        public List<(float X, float Z, string What)> KeptAt { get; } = [];

        public void Add(Stats o)
        {
            Moved += o.Moved; Slid += o.Slid; Dropped += o.Dropped;
            foreach (var (k, v) in o.MovedBy) MovedBy[k] = MovedBy.GetValueOrDefault(k) + v;
            foreach (var (k, v) in o.DroppedBy) DroppedBy[k] = DroppedBy.GetValueOrDefault(k) + v;
            KeptAt.AddRange(o.KeptAt);
        }

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"furniture off the carriageway (#3009): {Moved:N0} moved across the kerb ({Slid:N0} of them slid along the street), {Dropped:N0} dropped, "
            + $"{KeptAt.Count:N0} kept with no free spot; moved {Join(MovedBy)}; dropped {Join(DroppedBy)}");

        private static string Join(SortedDictionary<string, int> by) => by.Count == 0 ? "none" : string.Join(", ", by.Select(kv => $"{kv.Key} {kv.Value:N0}"));
    }

    /// <summary>A prop's kind as the report names it.</summary>
    public static string Name(RoadPointProp p) => p.Type switch
    {
        PointPropType.StreetFurniture => $"StreetFurniture:{StreetPieces.Piece(p.Variant)}",
        PointPropType.OtmSign => OtmSigns.SpeedOf(p.Variant) is not null ? "OtmSign:MAXIMUM" : $"OtmSign:{OtmSigns.KindOf(p.Variant)?.ToString() ?? p.Variant.ToString(CultureInfo.InvariantCulture)}",
        _ => p.Type.ToString(),
    };

    /// <summary>
    /// What a prop may do on the carriageway. Only what is named here may slide along the street or be dropped (lights, wood poles,
    /// hydrants, bollards, bins, MAXIMUM signs, car-park fixtures), and only what is named stays (by a rule of its own); everything
    /// else, a type nobody thought of included, keeps its station and is never dropped (#3009).
    /// </summary>
    public static Role RoleOf(RoadPointProp p)
    {
        if ((p.Flags & PropFlags.OnSignalPole) != 0) return Role.Stays;   // follows its pole (ClearPoles)
        return p.Type switch
        {
            // across the way in (a boom), a crossover's own assembly, a tram stop whose platform is what is missing (#3016)
            PointPropType.Pxo or PointPropType.TicketBarrier or PointPropType.TramStop => Role.Stays,
            PointPropType.StreetFurniture => StreetPieces.Piece(p.Variant) is StreetPieces.WoodPole or StreetPieces.WoodPoleLight or StreetPieces.LightSingle
                or StreetPieces.LightTwin or StreetPieces.Hydrant or StreetPieces.Bollard ? Role.Repeats : Role.Keeps,
            PointPropType.StopFurniture => (StopPiece)p.Variant == StopPiece.Bin ? Role.Repeats : Role.Keeps,
            PointPropType.OtmSign => OtmSigns.SpeedOf(p.Variant) is not null ? Role.Repeats : Role.Keeps,
            PointPropType.ParkingSign or PointPropType.TicketKiosk or PointPropType.CartShelter => Role.Repeats,
            _ => Role.Keeps,
        };
    }

    /// <summary>The radius a prop's foot needs (m).</summary>
    public static double Radius(RoadPointProp p) => p.Type switch
    {
        PointPropType.StreetFurniture => StreetPieces.Piece(p.Variant) switch
        {
            StreetPieces.Hydrant => 0.25,
            StreetPieces.Bollard or StreetPieces.BusStopPole => 0.15,
            _ => 0.2,
        },
        PointPropType.BusStop => 0.3,
        PointPropType.StopFurniture => (StopPiece)p.Variant is StopPiece.ShelterGlass or StopPiece.ShelterGlassLong or StopPiece.ShelterWood ? 1.0 : 0.35,
        PointPropType.TicketKiosk => 0.5,
        PointPropType.CartShelter => 1.5,
        _ => 0.1,
    };

    /// <summary>
    /// Moves the props of <paramref name="lists"/> (every list of the block, in one frame) off <paramref name="road"/>.
    /// <paramref name="blocked"/>: whether a spot of a radius is taken for a prop of a role (buildings, crosswalks, corners...).
    /// </summary>
    public static void Clear(IReadOnlyList<List<RoadPointProp>> lists, TileRewriter.CarriagewayIndex road,
        Func<double, double, double, Role, bool> blocked, Stats stats)
    {
        // every prop, and the spots they stand on: one group per spot
        var all = new List<(int List, int Index)>();
        for (int l = 0; l < lists.Count; l++)
            for (int i = 0; i < lists[l].Count; i++) all.Add((l, i));
        RoadPointProp Get((int List, int Index) at) => lists[at.List][at.Index];
        var groupOf = new int[all.Count];
        var groups = new List<List<int>>();
        var bySpot = new Dictionary<(long, long), List<int>>();
        for (int k = 0; k < all.Count; k++)
        {
            var p = Get(all[k]);
            var cell = ((long)Math.Floor(p.X), (long)Math.Floor(p.Z));
            int found = -1;
            for (long dx = -1; dx <= 1 && found < 0; dx++)
                for (long dz = -1; dz <= 1 && found < 0; dz++)
                    if (bySpot.TryGetValue((cell.Item1 + dx, cell.Item2 + dz), out var near))
                        foreach (int g in near)
                        {
                            var q = Get(all[groups[g][0]]);
                            if (Math.Abs(q.X - p.X) <= SameSpot && Math.Abs(q.Z - p.Z) <= SameSpot) { found = g; break; }
                        }
            if (found < 0)
            {
                found = groups.Count;
                groups.Add([]);
                (bySpot.TryGetValue(cell, out var l) ? l : bySpot[cell] = []).Add(found);
            }
            groups[found].Add(k);
            groupOf[k] = found;
        }

        // the spots taken, on a 2 m grid: each group's foot and radius, kept up to date as groups move
        var spots = new (double X, double Z, double R, bool Gone)[groups.Count];
        var grid = new Dictionary<(int, int), List<int>>();
        (int, int) G(double x, double z) => ((int)Math.Floor(x / 2), (int)Math.Floor(z / 2));
        for (int g = 0; g < groups.Count; g++)
        {
            var p = Get(all[groups[g][0]]);
            spots[g] = (p.X, p.Z, groups[g].Max(k => Radius(Get(all[k]))), false);
            var c = G(p.X, p.Z);
            (grid.TryGetValue(c, out var l) ? l : grid[c] = []).Add(g);
        }
        var origin = spots.Select(sp => (sp.X, sp.Z)).ToArray();   // each group's first member where it was: members move by its move
        bool TakenNear(double x, double z, double r, int self, int? also = null)
        {
            var c = G(x, z);
            for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                    if (grid.TryGetValue((c.Item1 + dx, c.Item2 + dz), out var l))
                        foreach (int g in l)
                        {
                            if (g == self || g == also || spots[g].Gone) continue;
                            if (Math.Sqrt((spots[g].X - x) * (spots[g].X - x) + (spots[g].Z - z) * (spots[g].Z - z)) < r + spots[g].R + 0.3) return true;
                        }
            return false;
        }
        void Place(int g, double x, double z)
        {
            var old = G(spots[g].X, spots[g].Z);
            grid[old].Remove(g);
            spots[g] = spots[g] with { X = x, Z = z };
            var c = G(x, z);
            (grid.TryGetValue(c, out var l) ? l : grid[c] = []).Add(g);
        }

        Role RoleOfGroup(int g)
        {
            var members = groups[g].Select(k => Get(all[k])).ToList();
            if (!members.Any(p => (p.Flags & PropFlags.Solid) != 0)) return Role.Stays;
            var roles = members.Select(RoleOf).ToList();
            return roles.Contains(Role.Stays) ? Role.Stays : roles.Contains(Role.Keeps) ? Role.Keeps : Role.Repeats;
        }
        var roleOf = Enumerable.Range(0, groups.Count).Select(RoleOfGroup).ToArray();
        bool IsTotem(int g) => groups[g].Any(k => Get(all[k]).Type == PointPropType.BusStop);
        // what means something claims its spot first, totems first of all; then by place, for the same result every run
        var order = Enumerable.Range(0, groups.Count).Where(g => roleOf[g] != Role.Stays)
            .OrderBy(g => IsTotem(g) ? 0 : roleOf[g] == Role.Keeps ? 1 : 2).ThenBy(g => spots[g].X).ThenBy(g => spots[g].Z).ToList();
        var done = new bool[groups.Count];
        var drop = new HashSet<int>();
        var lift = new Dictionary<int, float>();   // a moved group's height change: every member by the same, from its foot
        float Foot(int g) => groups[g].Min(k => Get(all[k]).Y);

        bool Free(int g, double x, double z, double r, Role role) => road.IsClear(x, z, r) && !blocked(x, z, r, role) && !TakenNear(x, z, r, g);

        // the first free spot off the carriageway at hit h for group g: over each way off it, nearest first
        (double X, double Z, double Y)? Sideways(int g, TileRewriter.CarriagewayIndex.Hit h, double r, Role role, bool any)
        {
            // the nearest kerb only (never across the street), and a raised island within a lane of the foot; the last resort
            // (any) takes the first spot off every carriageway, AnyReach past each kerb or on any island it fits on, nearest first
            bool kerbSeen = false;
            foreach (var w in h.Ways)
            {
                if (double.IsPositiveInfinity(w.Room))
                {
                    if (kerbSeen && !any) continue;
                    kerbSeen = true;
                }
                else if (w.Dist > IslandReach && !any) continue;
                if (double.IsPositiveInfinity(w.Room))
                {
                    double reach = any ? AnyReach : OutReach;
                    for (double o = r + KerbClear; o <= r + KerbClear + reach + 1e-9; o += Step)
                    {
                        double x = w.X + w.DirX * o, z = w.Z + w.DirZ * o;
                        if (any ? road.IsClear(x, z, r) : Free(g, x, z, r, role)) return (x, z, h.RoadY + w.Kerb);
                    }
                }
                else if (w.Room >= 2 * r + (any ? 0 : 0.4))
                {
                    // onto a raised island: its middle where it is narrow, else just past its edge
                    double o = Math.Min(r + 0.3, w.Room * 0.5);
                    double x = w.X + w.DirX * o, z = w.Z + w.DirZ * o;
                    if (any || (!blocked(x, z, r, role) && !TakenNear(x, z, r, g))) return (x, z, h.RoadY + w.Kerb);
                }
            }
            return null;
        }

        foreach (int g in order)
        {
            if (done[g]) continue;
            done[g] = true;
            var (x0, z0, r, _) = spots[g];
            var h = road.Find(x0, z0);
            if (h.Depth < MinDepth) continue;
            var role = roleOf[g];
            string what = Name(Get(all[groups[g][0]]));
            (double X, double Z, double Y)? to = Sideways(g, h, r, role, false);
            bool slid = false;
            if (to is null && role == Role.Repeats)
                for (int s = 1; s <= SlideReach && to is null; s++)
                    foreach (int sign in (ReadOnlySpan<int>)[1, -1])
                    {
                        double qx = x0 + h.AlongX * s * sign, qz = z0 + h.AlongZ * s * sign;
                        var hq = road.Find(qx, qz);
                        to = hq.Depth <= 0 ? (Free(g, qx, qz, r, role) ? (qx, qz, h.RoadY + (h.Ways.Count > 0 ? h.Ways[0].Kerb : 0)) : null)
                            : Sideways(g, hq, r, role, false);
                        if (to is not null) { slid = true; break; }
                    }
            if (to is null && role == Role.Keeps)
            {
                // never dropped: the first spot past the kerb that is off the road, listed
                to = Sideways(g, h, r, role, true);
                stats.KeptAt.Add(((float)x0, (float)z0, what));
                if (to is null) continue;
            }
            if (to is not { } spot)
            {
                drop.Add(g);
                spots[g] = spots[g] with { Gone = true };
                stats.Dropped += groups[g].Count;
                foreach (int k in groups[g]) { var n = Name(Get(all[k])); stats.DroppedBy[n] = stats.DroppedBy.GetValueOrDefault(n) + 1; }
                continue;
            }
            double vx = spot.X - x0, vz = spot.Z - z0;
            Place(g, spot.X, spot.Z);
            lift[g] = (float)spot.Y - Foot(g);
            stats.Moved += groups[g].Count;
            if (slid) stats.Slid += groups[g].Count;
            foreach (int k in groups[g]) { var n = Name(Get(all[k])); stats.MovedBy[n] = stats.MovedBy.GetValueOrDefault(n) + 1; }
            // a stop's shelter, bench and bin go with its totem, where their own new spot is free
            if (IsTotem(g))
                for (int f = 0; f < groups.Count; f++)
                {
                    if (done[f] || roleOf[f] == Role.Stays || !groups[f].All(k => Get(all[k]).Type == PointPropType.StopFurniture)) continue;
                    var (fx, fz, fr, _) = spots[f];
                    if ((fx - x0) * (fx - x0) + (fz - z0) * (fz - z0) > StopReach * StopReach) continue;
                    double nx = fx + vx, nz = fz + vz;
                    if (!Free(f, nx, nz, fr, Role.Keeps)) continue;
                    done[f] = true;
                    Place(f, nx, nz);
                    var hf = road.Find(fx, fz);
                    lift[f] = hf.Depth > 0 ? (float)spot.Y - Foot(f) : 0f;   // off the road already: it keeps its ground
                    stats.Moved += groups[f].Count;
                    foreach (int k in groups[f]) { var n = Name(Get(all[k])); stats.MovedBy[n] = stats.MovedBy.GetValueOrDefault(n) + 1; }
                }
        }

        // write back: moved groups' members by their group's move, each where it was on the post and as high; dropped ones out, from the back
        foreach (var (g, dy) in lift)
            foreach (int k in groups[g])
            {
                var (l, i) = all[k];
                var p = lists[l][i];
                lists[l][i] = p with { X = p.X + (float)(spots[g].X - origin[g].X), Z = p.Z + (float)(spots[g].Z - origin[g].Z), Y = p.Y + dy };
            }
        foreach (var at in drop.SelectMany(g => groups[g]).Select(k => all[k]).OrderByDescending(a => a.Index))
            lists[at.List].RemoveAt(at.Index);
    }

    /// <summary>A signal pole's foot radius (m).</summary>
    private const double PoleRadius = 0.15;

    /// <summary>
    /// Moves the signal poles of <paramref name="signals"/> that stand on <paramref name="road"/> sideways off it (rule 2 of #3009: a
    /// pole belongs to its stop line, so it keeps its station; it is never dropped), with the heads mounted on it
    /// (<see cref="PropFlags.OnSignalPole"/> props on its foot in <paramref name="lists"/>). A pole carrying an overhead (a mast arm,
    /// a span wire) stays where it is and is listed: its arm is drawn from that foot. Runs before <see cref="Clear"/>.
    /// </summary>
    public static void ClearPoles(IReadOnlyList<List<RoadSignal>> signals, IReadOnlyList<List<RoadPointProp>> lists,
        TileRewriter.CarriagewayIndex road, Func<double, double, double, Role, bool> blocked, Stats stats)
    {
        foreach (var list in signals)
            foreach (var signal in list)
                for (int i = 0; i < signal.Poles.Count; i++)
                {
                    var pole = signal.Poles[i];
                    // a named rule: a median's second head and a two-stage crossing's island pole stand between the carriageways by design
                    if ((pole.Flags & SignalPoleFlags.Second) != 0
                        || (pole.Flags & (SignalPoleFlags.ArrivingHalf | SignalPoleFlags.DepartingHalf)) == (SignalPoleFlags.ArrivingHalf | SignalPoleFlags.DepartingHalf)) continue;
                    var h = road.Find(pole.X, pole.Z);
                    if (h.Depth < MinDepth) continue;
                    if (signal.Overheads.Any(o => Math.Abs(o.X - pole.X) < 0.5 && Math.Abs(o.Z - pole.Z) < 0.5))
                    {
                        stats.KeptAt.Add((pole.X, pole.Z, "SignalPole (overhead)"));
                        continue;
                    }
                    (double X, double Z, double Y)? to = null;
                    foreach (bool any in (ReadOnlySpan<bool>)[false, true])
                    {
                        foreach (var w in h.Ways)
                        {
                            if (!double.IsPositiveInfinity(w.Room)) continue;
                            for (double o = PoleRadius + KerbClear; o <= PoleRadius + KerbClear + OutReach + 1e-9 && to is null; o += Step)
                            {
                                double x = w.X + w.DirX * o, z = w.Z + w.DirZ * o;
                                if (road.IsClear(x, z, PoleRadius) && (any || !blocked(x, z, PoleRadius, Role.Keeps))) to = (x, z, h.RoadY + w.Kerb);
                            }
                            break;   // the nearest kerb only
                        }
                        if (to is not null) break;
                    }
                    if (to is not { } spot) { stats.KeptAt.Add((pole.X, pole.Z, "SignalPole")); continue; }
                    foreach (var props in lists)
                        for (int k = 0; k < props.Count; k++)
                        {
                            var p = props[k];
                            if ((p.Flags & PropFlags.OnSignalPole) == 0 || Math.Abs(p.X - pole.X) > SameSpot || Math.Abs(p.Z - pole.Z) > SameSpot) continue;
                            props[k] = p with { X = p.X + (float)spot.X - pole.X, Z = p.Z + (float)spot.Z - pole.Z, Y = p.Y + (float)spot.Y - pole.Y };
                        }
                    signal.Poles[i] = pole with { X = (float)spot.X, Z = (float)spot.Z, Y = (float)spot.Y };
                    stats.Moved++;
                    stats.MovedBy["SignalPole"] = stats.MovedBy.GetValueOrDefault("SignalPole") + 1;
                }
    }
}
