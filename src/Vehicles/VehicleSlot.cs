using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Construction;

namespace UnitSport.Vehicles;

/// <summary>
/// One dormant vehicle: where it stands, which way it faces and what it looks like (#499, and
/// #496 phase 3). <b>Pure data, no Godot</b>, so it is linked into the unit tests and pinned there
/// — the industrial plan's own risk list calls a client/server fleet disagreement "a new
/// consistency surface", and this record is that surface.
///
/// <para>
/// <see cref="KindId"/> is a <c>RideKind</c> as an int on purpose: this file must not reach into
/// <c>src/Player</c>, which pulls Godot in and would put the whole thing out of tier 0.
/// </para>
/// </summary>
public readonly record struct VehicleSlot(
    // The owner that produced it (a tile for a car park, a site key for a yard) and the ordinal
    // within that owner. Together they name the vehicle, so every peer promotes the same slot once.
    string Owner, int Ordinal,
    // LV95, with the ground it stands on.
    double E, double N, double Height,
    // Radians about +Y, 0 = -Z (north), as the tile records store a heading.
    float Yaw,
    int KindId, byte Paint, bool Van,
    // A `TrailerCatalog` code with its load, `(index + 1) | load% << 8`, as `VehicleState.Train`
    // carries it (#70, `trucks-buses`): what a lone `RideKind.Trailer` IS, or the trailer coupled to
    // a truck. 0 = none. A coupled artic is ONE slot with this set, never two slots side by side —
    // the pin angles are part of the parked state and reconstructing them from two poses drifts
    // (#496 phase 3 asked for exactly this).
    int Train = 0,
    // THE TRACTOR'S OWN payload, not the trailer's. These are two different vehicles' loads and a
    // coupled artic carries both independently:
    //   the TRAILER's is inside `Train`'s high byte — `ParkedTrailer` reads `TrailerCatalog.Load(code)`
    //   and never sees this field at all;
    //   this one is the tractor's or the rigid's, `Truck(heavy, Train, Load)` — the MAN TGS's swap
    //   body — and is not in the code.
    // Setting this and expecting the trailer to look loaded fails silently and reads as a physics
    // bug, which is why it is spelled out here.
    float Load = 0.5f,
    // Taken away, it comes back (#554): a marina's boats are put back at their places a while after
    // one is taken, once nobody is near. A parked car does not: whoever drove it off has it.
    bool Respawns = false,
    // Solid only near an anchor (#2258): a street's kerbside cars, thousands on a city tile's 3 x 3, get their bodies from a
    // pool round the players as the trees' trunks do, not one each with the tile (`DormantVehicles.PoolNear`).
    bool Pooled = false)
{
    /// <summary>The tile its place and yaw are in (an earth leaf's stand-in past <c>LeafStandIn.FirstPlaceE</c>, #1799).</summary>
    public TileId Tile => TileId.FromLv95(E, N);

    /// <summary>
    /// The node name the server promotes this slot under. Deterministic, so a second wake of the
    /// same slot finds the vehicle already there instead of spawning another
    /// (the check <c>AfricaTwinEgg</c> makes for its bike).
    ///
    /// <para>
    /// <c>slot</c>, not <c>bay</c>: a car park has bays, a haulier's yard and a dealership forecourt
    /// do not, and this layer serves all three. The name is the wake-once key, so it was free to
    /// settle before the first push and impossible afterwards.
    /// </para>
    /// </summary>
    public string NodeName => $"veh_slot_{Owner}_{Ordinal}";
}

/// <summary>
/// One industrial site's yard: the open ground its fleet stands on (#496 phase 3). The Godot side
/// works it out from <c>BuildingTypes.SiteFor</c> and the building's plan box and hands it over,
/// the same way <see cref="DormantSlots.ForParking"/> is handed a tile's <see cref="ParkingBay"/>s
/// — so this file stays free of Godot and of <c>src/Interiors</c>, and stays in tier 0.
/// </summary>
public readonly record struct SiteYard(
    // The building whose yard it is, as `BuildingKey` text, "E_N_Index". It becomes the slots'
    // owner, so `DormantVehicles.SlotOf` sees a three-part owner here and a two-part one for a car
    // park; its first two parts must be the tile.
    string Owner,
    // The `BuildingType` as an int, for the same reason `VehicleSlot.KindId` is one: that enum
    // lives in src/Interiors, which pulls Godot in.
    int SiteType,
    // Tile-local centre of the strip, X east and Z south, Y the ground it stands on.
    float X, float Y, float Z,
    // Radians about +Y, 0 = -Z (north): the way a vehicle in the yard faces, nose first — square
    // to the building's own wall, because that is how a yard is marked out.
    float Heading,
    // The strip, metres: across the building's wall, and out from it.
    float Width, float Depth);

/// <summary>A door on a site's front wall, as the apron sees it: its middle along the facade (the yard's own u) and its half width, m.</summary>
public readonly record struct DoorSpan(float Along, float Half);

/// <summary>
/// A site's yard with the front wall it lies against (#583 phase 3): the facade's span in the
/// yard's own u, which is centred on the main door and so not on the facade, and the doors along
/// it. What the apron's pallets and forklift keep clear of. Worked out by <c>SiteYards.Fronts</c>.
/// </summary>
public readonly record struct SiteFront(SiteYard Yard, float From, float To, DoorSpan[] Doors)
{
    /// <summary>
    /// The facade's span along a yard (#1769): the main door's own straight run of wall, the door in its middle
    /// (<paramref name="door"/> along the yard, <paramref name="run"/> long), within the plan box's extent along it
    /// (<paramref name="boxFrom"/>..<paramref name="boxTo"/>). A city block's door wall stands at any angle to its box,
    /// whose extent along that wall ran 188 m on a 158 x 102 m block in Geneva: pallets out across the street and the
    /// forklift 90 m off. A door with no run (on a curved wall's piece, <paramref name="run"/> 0) keeps the box's extent.
    /// </summary>
    public static (float From, float To) Span(float boxFrom, float boxTo, float door, float run) =>
        run <= 0 ? (boxFrom, boxTo) : (MathF.Max(boxFrom, door - run / 2), MathF.Min(boxTo, door + run / 2));
}

/// <summary>
/// Where dormant vehicles stand, as a <b>pure function of the tile's own bytes</b> — so the server
/// and every client work out the same fleet from the same files and not one byte of it is ever sent.
/// Car parks are the first provider (#499); an industrial site's yard is meant to be the second
/// (#496 phase 3) and needs nothing here but its own <c>ForSite</c>.
/// </summary>
public static class DormantSlots
{
    /// <summary>How full a lot can be. A station car park is nearly full, a rural one nearly empty.</summary>
    public const double MinFill = 0.15, MaxFill = 0.85;

    /// <summary>
    /// The dormant fleet of one tile's car parks, in <c>PARK</c> order.
    ///
    /// <para>
    /// The fill is hashed from the tile, so a whole tile's lots share a mood (a town tile is busy, a
    /// hamlet's is not); whether a given bay is taken is hashed from the bay itself, so adding a
    /// vehicle to one lot never shuffles another. A bay that is not
    /// <see cref="ParkingBay.Occupiable"/> — a loading bay, the one kept free by the entrance, one
    /// with a trolley shelter standing in it — is skipped, which is the whole point of that flag.
    /// </para>
    /// </summary>
    public static void ForParking(
        TileId id, IReadOnlyList<ParkingBay> bays, IReadOnlyList<int> carKinds, List<VehicleSlot> into)
    {
        if (bays.Count == 0 || carKinds.Count == 0) return;
        string owner = $"{id.E}_{id.N}";
        double fill = MinFill + (Hash(Key(id.E, id.N), 0x5EED) & 0xFFFF) / 65535.0 * (MaxFill - MinFill);

        for (int i = 0; i < bays.Count; i++)
        {
            var bay = bays[i];
            if (!bay.Occupiable) continue;

            // the bay's own roll, off its position so it never moves when a neighbour changes
            ulong h = Hash(Key((long)(bay.X * 100), (long)(bay.Z * 100)), 0xB47);
            // (and in a parking house off its floor, or every floor would hold the same cars)
            bool stacked = (bay.Flags & ParkingBayFlags.Stacked) != 0;
            if (stacked) h = Hash(h, (ulong)(long)Math.Round(bay.Y));
            bool kerb = (bay.Flags & ParkingBayFlags.Kerbside) != 0;
            var (be, bn) = id.Global(bay.X, bay.Z);
            if ((h & 0xFFFF) / 65535.0 > (kerb ? KerbFill(bay.Zone, be, bn) : fill)) continue;

            // a parked car faces either way out of a lot's bay, as they do; along a kerb or nose in at 45° it faces the traffic
            // (VRV Art. 18: parked on the right in the direction of travel), as the bay's heading says (#2258)
            bool keep = kerb && (bay.Flags & (ParkingBayFlags.Parallel | ParkingBayFlags.Angled)) != 0;
            float yaw = bay.Heading + (keep || (h >> 17 & 1) == 0 ? 0f : MathF.PI);
            into.Add(new VehicleSlot(owner, i,
                be, bn, bay.Y, Wrap(yaw),
                carKinds[(int)(h >> 20 & 0xFFFF) % carKinds.Count],
                (byte)(h >> 36 & 7),
                // a van or estate in roughly one bay in eight, and never in a motorcycle bay
                (h >> 40 & 7) == 0 && bay.Kind != ParkingBayKind.Motorcycle,
                Pooled: kerb || stacked));
        }
    }

    /// <summary>
    /// How full a street's kerbside bays are (#2258), by their zone: a metered centre street's white bays and a blue zone's are
    /// mostly taken, a quiet street's white ones less, private ones half. A street's own, not the tile's mood: one fill all day,
    /// since the fleet is worked out once per tile and a car appearing or leaving as the clock turns would pop in sight.
    /// </summary>
    public static double KerbFill(ParkingZone zone) => zone switch
    {
        ParkingZone.Blue => 0.7,   // a Geneva residential blue zone is 70-85 % taken
        ParkingZone.Private => 0.45,
        _ => 0.55,
    };

    /// <summary>
    /// A kerbside bay's chance of a car at Swiss LV95 (<paramref name="e"/>, <paramref name="n"/>): its zone's mean
    /// (<see cref="KerbFill(ParkingZone)"/>) moved by up to ±<see cref="KerbFillSwing"/> by a smooth value noise on a
    /// <see cref="KerbFillCell"/> m lattice, so a street has full stretches (by the shops, the homes) and empty ones in runs, not one
    /// even sprinkle (#2258 review). A function of the position alone: every peer rolls the same cars.
    /// </summary>
    public static double KerbFill(ParkingZone zone, double e, double n)
    {
        double gx = e / KerbFillCell, gy = n / KerbFillCell;
        long x0 = (long)Math.Floor(gx), y0 = (long)Math.Floor(gy);
        double fx = gx - x0, fy = gy - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        double V(long x, long y) => (Hash(Key(x, y), 0xF111) & 0xFFFF) / 65535.0 * 2 - 1;
        double v = (V(x0, y0) * (1 - fx) + V(x0 + 1, y0) * fx) * (1 - fy) + (V(x0, y0 + 1) * (1 - fx) + V(x0 + 1, y0 + 1) * fx) * fy;
        return Math.Clamp(KerbFill(zone) + KerbFillSwing * v, 0.05, 0.97);
    }

    /// <summary>The fill noise's lattice (m) and swing: runs of some 20-60 m fuller or emptier than the street's mean.</summary>
    public const double KerbFillCell = 40.0, KerbFillSwing = 0.45;

    /// <summary>Water under a marina boat's keel enough to float it, m (#383).</summary>
    public const float MarinaMinDepth = 0.7f;

    /// <summary>How far under the still surface a moored boat's keel sits (its origin), m: speedboat, jetski.</summary>
    public const float SpeedboatDraught = 0.28f, JetskiDraught = 0.23f;

    /// <summary>
    /// The boats moored along a tile's harbour jetties (#554, before it #383's <c>MarinaBoats</c>).
    /// A jetty belongs to the tile its ribbon's middle is in, as its deck does; its boats are
    /// <see cref="Jetty.BoatBerths"/> — already a pure, named choice of one place in three, at most
    /// four — wherever there is <see cref="MarinaMinDepth"/> of water. Each slot stands at its keel:
    /// the still level less the boat's draught, which is exactly the state the boats used to be
    /// placed with.
    ///
    /// <para>
    /// The owner is the tile plus the jetty's own name (<c>E_N_m1a2b3c4d</c>, the berths' id prefix)
    /// and the ordinal is the berth's index along it, so a dry berth dropped here keeps the others'
    /// names. A boat respawns (<see cref="VehicleSlot.Respawns"/>): a harbour is restocked.
    /// </para>
    /// </summary>
    /// <param name="water">The still water level and the bed at a point (LV95), or null where dry or unknown.</param>
    public static void ForMarina(TileId id, IReadOnlyList<Jetty> jetties,
        Func<double, double, (float Level, float Bed)?> water, int speedboatKind, int jetskiKind, List<VehicleSlot> into)
    {
        foreach (var jetty in jetties)
        {
            var (me, mn) = jetty.Ribbon.Middle;
            if (TileId.FromLv95(me, mn) != id) continue;
            var berths = jetty.BoatBerths();
            for (int k = 0; k < berths.Count; k++)
            {
                var b = berths[k];
                double e = b.E, n = b.N;
                if (water(e, n) is not { } w || w.Level - w.Bed < MarinaMinDepth) continue;
                string owner = $"{id.E}_{id.N}_{b.Id[..b.Id.IndexOf('_')]}";
                float draught = b.Speedboat ? SpeedboatDraught : JetskiDraught;
                // the berth's heading is degrees clockwise from true north (a yaw turns the other way), kept in the
                // slot's offset axes (#1504)
                float yaw = TrueNorth.OffsetYaw(GlobalPos.FromLv95(e, n, w.Level), -(float)(b.Heading * Math.PI / 180));
                into.Add(new VehicleSlot(owner, k, e, n, w.Level - draught, Wrap(yaw),
                    b.Speedboat ? speedboatKind : jetskiKind, 0, false, Respawns: true));
            }
        }
    }

    /// <summary>The earth leaf a jetty belongs to (#1735): the one its ribbon's middle is on, as an LV95 tile's is.</summary>
    public static CubeKey LeafOf(Jetty jetty)
    {
        var (me, mn) = jetty.Ribbon.Middle;
        return CubeKey.FromEcef(SwissGeodesy.ToEcef(me, mn, 0), Terrain.Leaves.LeafFrames.LeafLevel);
    }

    /// <summary>
    /// <see cref="ForMarina"/> on an earth leaf's stand-in tile <paramref name="id"/> (#1735): the jetties whose middle is
    /// on <paramref name="leaf"/>, each berth named by the stand-in's E/N (<c>GlobalPos.InTileEn</c>) and its height in
    /// the stand-in's frame; <paramref name="water"/> is asked at those E/N. The heading is from true north, which the
    /// leaf's anchor axes are (no grid convergence). Owners and ordinals as on a tile: the stand-in's name and the jetty's.
    /// </summary>
    public static void ForLeafMarina(TileId id, CubeKey leaf, IReadOnlyList<Jetty> jetties,
        Func<double, double, (float Level, float Bed)?> water, int speedboatKind, int jetskiKind, List<VehicleSlot> into)
    {
        foreach (var jetty in jetties)
        {
            if (LeafOf(jetty) != leaf) continue;
            var berths = jetty.BoatBerths();
            for (int k = 0; k < berths.Count; k++)
            {
                var b = berths[k];
                var (_, berthE, berthN, _, _, _) = b;
                var (e, n, _) = GlobalPos.FromLv95(berthE, berthN, 0).InTileEn(id);
                if (water(e, n) is not { } w || w.Level - w.Bed < MarinaMinDepth) continue;
                // the stand-in's name, as a tile's owner is named by its E_N
                string owner = $"{id}_{b.Id[..b.Id.IndexOf('_')]}";
                float draught = b.Speedboat ? SpeedboatDraught : JetskiDraught;
                into.Add(new VehicleSlot(owner, k, e, n, w.Level - draught, Wrap(-(float)(b.Heading * Math.PI / 180)),
                    b.Speedboat ? speedboatKind : jetskiKind, 0, false, Respawns: true));
            }
        }
    }

    /// <summary>
    /// What stands in an industrial site's yard (#496 phase 3), as rows across the strip. The fleet
    /// is the site's own: a haulier's tractors and artics and the trailers dropped beside them, a
    /// dealership's stock rows, a works' staff cars.
    ///
    /// <para>
    /// Rows run across the building's wall and march out from it, at the pitch the longest thing in
    /// the fleet needs, so a 13.6 m artic and a 4 m hatchback are never laid out on the same grid.
    /// A dealership's rows face one way and are packed tight, because a forecourt is arranged to be
    /// looked at; everything else faces either way and leaves gaps, because a working yard is not.
    /// </para>
    ///
    /// <para>
    /// Every roll comes from the slot's own place in its own yard, never from a running counter, so
    /// one site's fleet never shifts when a neighbour's changes — the same rule
    /// <see cref="ForParking"/> follows, and the reason the ordinal can name the vehicle.
    /// </para>
    /// </summary>
    /// <param name="cars">Ordinary car <c>RideKind</c>s. <paramref name="heavies"/>: tractors and
    /// rigids. <paramref name="trailers"/>: <c>TrailerCatalog</c> codes, already loaded.</param>
    /// <param name="accepts">Whether a puller (its kind) takes a trailer (its code): <c>YardFleet.Accepts</c>.</param>
    public static void ForSite(TileId id, IReadOnlyList<SiteYard> yards,
        IReadOnlyList<int> cars, IReadOnlyList<int> heavies, IReadOnlyList<int> trailers,
        int trailerKind, Func<int, int, bool> accepts, List<VehicleSlot> into)
    {
        if (cars.Count == 0) return;
        foreach (var yard in yards)
        {
            // how full, and of what: the site's own roll, so two depots on one tile differ
            ulong yh = Hash(Key((long)(yard.X * 100), (long)(yard.Z * 100)), 0x5173);
            var site = (SiteFleet)yard.SiteType;
            bool heavy = site is SiteFleet.Depot or SiteFleet.Warehouse && heavies.Count > 0 && trailers.Count > 0;
            // a forecourt is packed and tidy; a working yard is not
            bool neat = site == SiteFleet.Dealership;
            float fill = neat ? 0.92f : site switch
            {
                SiteFleet.Depot => 0.72f,
                SiteFleet.Mechanic => 0.60f,
                SiteFleet.Warehouse => 0.48f,
                _ => 0.40f,
            };

            // the grid: a bay as wide and deep as the longest thing that parks in it
            float cell = heavy ? 4.2f : 3.2f;
            float row = heavy ? 16.5f : 6.0f;
            int across = (int)(yard.Width / cell);
            int deep = (int)(yard.Depth / row);
            if (across < 1 || deep < 1) continue;

            float cos = MathF.Cos(yard.Heading), sin = MathF.Sin(yard.Heading);
            int ordinal = 0;
            for (int d = 0; d < deep; d++)
                for (int a = 0; a < across; a++, ordinal++)
                {
                    // along the wall, and out from it, in the yard's own frame
                    float u = (a + 0.5f) * cell - yard.Width / 2;
                    float v = (d + 0.5f) * row - yard.Depth / 2;
                    // Yaw 0 faces -Z, so the way out of the wall is (-sin, -cos) and the way along
                    // it is (cos, -sin). +v is further from the building, +u is along its face.
                    float x = yard.X + u * cos - v * sin;
                    float z = yard.Z - u * sin - v * cos;

                    ulong h = Hash(Key((long)(x * 100), (long)(z * 100)), 0xFA17);
                    if ((h & 0xFFFF) / 65535.0 > fill) continue;

                    // a forecourt's stock all faces the way it is meant to be seen from
                    float yaw = neat ? yard.Heading : yard.Heading + ((h >> 17 & 1) == 0 ? 0f : MathF.PI);
                    var (se, sn) = id.Global(x, z);
                    var slot = new VehicleSlot(yard.Owner, ordinal,
                        se, sn, yard.Y, Wrap(yaw),
                        cars[(int)(h >> 20 & 0xFFFF) % cars.Count],
                        (byte)(neat ? (h >> 36 & 7) : h >> 36 & 3),   // a forecourt is brighter
                        !neat && (h >> 40 & 7) == 0);

                    if (heavy) slot = Heavy(slot, site, h, heavies, trailers, trailerKind, accepts);
                    into.Add(slot);
                }
        }
    }

    /// <summary>
    /// A forklift's ordinal in its yard: past any grid a yard could hold, so adding it renamed none
    /// of the fleet that was already there.
    /// </summary>
    public const int ForkliftOrdinal = 1000;

    /// <summary>How far in from the yard's near edge a forklift stands, m: inside the 7 m apron.</summary>
    public const float ForkliftIn = 3.5f;

    /// <summary>
    /// The forklift a warehouse or a works keeps (#583 phase 3), or null for any other site: on the
    /// apron 1.5 m beyond one end of the facade — never in front of a door, never in a lorry's
    /// place — forks to the building, as one is left between loads. Which end is the site's own
    /// roll. A slot of the yard's like the fleet's, so it is woken, named and drawn as they are.
    /// </summary>
    public static VehicleSlot? ForkliftOf(TileId id, SiteFront front, int forklift)
    {
        var yard = front.Yard;
        if ((SiteFleet)yard.SiteType is not (SiteFleet.Warehouse or SiteFleet.Factory)) return null;
        ulong yh = Hash(Key((long)(yard.X * 100), (long)(yard.Z * 100)), 0xF0C7);
        float u = (yh & 1) == 0 ? front.To + 1.5f : front.From - 1.5f;
        float v = -yard.Depth / 2 - ForkliftIn;
        float cos = MathF.Cos(yard.Heading), sin = MathF.Sin(yard.Heading);
        float x = yard.X + u * cos - v * sin;
        float z = yard.Z - u * sin - v * cos;
        var (fe, fn) = id.Global(x, z);
        return new VehicleSlot(yard.Owner, ForkliftOrdinal, fe, fn, yard.Y,
            Wrap(yard.Heading + MathF.PI), forklift, 0, false);
    }

    /// <summary>
    /// The machines parked on a tile's building sites (#616): one slot per <see cref="MachineSlot"/>
    /// the planner placed, owned by the site's building and named by the slot's own ordinal, so a
    /// machine that found no room leaves a gap and renames nothing. A role with no rideable machine
    /// yet (<paramref name="kindOf"/> null) is left out, its place an empty gap in the yard until
    /// that machine exists; a van is the crew's car, one of <paramref name="cars"/>. The height is
    /// the site's base: the Godot side stands each on its own ground, as it does a yard's.
    /// </summary>
    /// <param name="kindOf">The <c>RideKind</c> a role parks as, or null for none yet, given the slot's
    /// own roll (a variant: a loader with forks, #615).</param>
    public static void ForConstruction(TileId id, IReadOnlyList<ConstructionSite> sites,
        Func<MachineRole, ulong, int?> kindOf, IReadOnlyList<int> cars, List<VehicleSlot> into)
    {
        foreach (var site in sites)
            foreach (var m in site.Machines)
            {
                ulong h = Hash(Key((long)(m.At.X * 100), (long)(m.At.Y * 100)), 0xB0D5);
                bool van = m.Role == MachineRole.Van;
                int? kind = !van ? kindOf(m.Role, h) : cars.Count > 0 ? cars[(int)(h >> 20 & 0xFFFF) % cars.Count] : null;
                if (kind is not { } k) continue;
                var (me, mn) = id.Global(m.At.X, m.At.Y);
                into.Add(new VehicleSlot(site.Key, m.Ordinal, me, mn, site.Base,
                    Wrap(m.Yaw), k, (byte)(h >> 36 & 3), van));
            }
    }

    /// <summary>
    /// Turns a yard slot into part of the fleet where the site has one: a coupled artic, a lone
    /// trailer dropped on its legs, a bare tractor or a rigid. A warehouse is mostly trailers backed
    /// at the dock with a van among them; a depot is the whole mix, because that is what a haulier's
    /// yard holds between runs.
    /// </summary>
    private static VehicleSlot Heavy(VehicleSlot slot, SiteFleet site, ulong h,
        IReadOnlyList<int> heavies, IReadOnlyList<int> trailers, int trailerKind, Func<int, int, bool> accepts)
    {
        int roll = (int)(h >> 44 & 0xFF);
        // a trailer's own identity, and how loaded it is, in one code (TrailerCatalog)
        int code = trailers[(int)(h >> 24 & 0xFFFF) % trailers.Count];
        int tractor = heavies[(int)(h >> 28 & 0xFFFF) % heavies.Count];
        float load = (h >> 52 & 0xFF) / 255f;

        // a warehouse's yard is trailers at the dock; a depot's is tractors and whole trains too
        int lone = site == SiteFleet.Warehouse ? 190 : 105;
        if (roll < lone) return slot with { KindId = trailerKind, Train = code, Load = 0f };
        if (roll < lone + 70) return slot with { KindId = tractor, Train = Coupled(tractor, trailers, (int)(h >> 24 & 0xFFFF), accepts), Load = load };
        if (roll < lone + 115) return slot with { KindId = tractor, Train = 0, Load = load };
        return slot;   // a car among them: somebody drove to work
    }

    /// <summary>
    /// The trailer behind a puller: the first from <paramref name="from"/> on that hangs on it, so no pickup stands coupled to a
    /// semi-trailer (#3356); 0, it stands alone, where the yard has none for it.
    /// </summary>
    private static int Coupled(int puller, IReadOnlyList<int> trailers, int from, Func<int, int, bool> accepts)
    {
        for (int i = 0; i < trailers.Count; i++)
            if (trailers[(from + i) % trailers.Count] is var code && accepts(puller, code)) return code;
        return 0;
    }

    /// <summary>
    /// The site types this file needs to tell apart, as the ints <see cref="SiteYard.SiteType"/>
    /// carries. The names and numbers are <c>Interiors.BuildingType</c>'s and must not drift from
    /// it; the unit tests pin both sides.
    /// </summary>
    private enum SiteFleet { Warehouse = 3, Factory = 4, Depot = 5, Mechanic = 6, Dealership = 7 }

    internal static float Wrap(float a)
    {
        const float tau = MathF.PI * 2;
        a %= tau;
        return a < 0 ? a + tau : a;
    }

    /// <summary>
    /// A position to the nearest centimetre, for <see cref="Key"/>. Rounded, not truncated: a place laid out
    /// on a whole centimetre (a round-sized box, a 1.7 m pitch) comes out of the float maths a hair either side
    /// of it, and truncation then turns 3.4 m into 339 cm on one machine and 340 on another (#876).
    /// </summary>
    internal static long Cm(float metres) => (long)MathF.Round(metres * 100f);

    /// <summary>FNV-1a over two longs. Never <see cref="string.GetHashCode()"/>: that is randomised per process.</summary>
    internal static ulong Key(long a, long b)
    {
        ulong h = 14695981039346656037UL;
        foreach (long v in (long[])[a, b])
            for (int i = 0; i < 8; i++)
            {
                h ^= (byte)(v >> (i * 8));
                h *= 1099511628211UL;
            }
        return h;
    }

    internal static ulong Hash(ulong seed, ulong salt)
    {
        ulong h = seed ^ salt;
        h ^= h >> 33; h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53UL;
        return h ^ (h >> 33);
    }
}
