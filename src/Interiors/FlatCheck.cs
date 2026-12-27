using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--flatcheck</c> (#557): apartment blocks end to end through the real code, without a world.
/// Synthetic box solids of the shapes a Swiss town has — a three-family house, a block with one
/// entrance, a long block with three, a tower, a deep block over a car park, a city block with
/// shops under its flats (turned, see <c>DoorCheck</c>) — go through
/// <see cref="BuildingFootprint.ComputeDoors"/> and <see cref="InteriorGenerator"/>, and this asks
/// what a visitor would: is there a stairwell behind every front door, an elevator in a block of
/// three levels or more, a bed, a kitchen and a bathroom in every flat, the same flats on every
/// floor, a shared basement with its laundry, shelter and storage, a car park under a big block?
/// Writes each plan as an SVG to <c>test_output/flats/</c>. Prints a RESULT line and exits 0 or 1.
/// </summary>
public static class FlatCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--flatcheck") >= 0;

    /// <param name="Parts">
    /// A shaped building (#577): the rectangles of its outline, (x0, z0, x1, z1) round its centre;
    /// null for a plain box of <see cref="Width"/> by <see cref="Depth"/>.
    /// </param>
    private sealed record Box(string What, BuildingKind Kind, float Width, float Depth, float Height,
        int Wells, bool CarPark = false, bool Shops = false, float Turn = 0f, float[][]? Parts = null);

    private static readonly Box[] Boxes =
    [
        new("a three-family house", BuildingKind.Apartment, 13, 10, 9.5f, 1),
        new("a block with one entrance", BuildingKind.Apartment, 24, 12, 15, 1),
        new("a long block", BuildingKind.Apartment, 66, 13, 15, 3),
        new("a tower", BuildingKind.Apartment, 24, 22, 42, 1, CarPark: true),
        new("a deep block", BuildingKind.Apartment, 40, 26, 18, 1, CarPark: true),
        new("a narrow block", BuildingKind.Apartment, 9, 11, 12, 1),
        new("a big plain building", BuildingKind.Other, 30, 14, 15, 1),
        // shops under flats is a roll of the key (MixedUse): three, so the case is there
        new("a city block", BuildingKind.Commercial, 48, 16, 18, 1, Shops: true, Turn: 31f),
        new("another city block", BuildingKind.Commercial, 48, 16, 18, 1, Shops: true, Turn: 31f),
        new("a third city block", BuildingKind.Commercial, 48, 16, 18, 1, Shops: true, Turn: 31f),
        // shaped blocks (#577): the inside follows the outline, wing by wing
        new("an L-shaped block", BuildingKind.Apartment, 30, 26, 15, -1,
            Parts: [[-15, -13, 15, -1], [3, -1, 15, 13]]),
        new("a U-shaped block", BuildingKind.Apartment, 36, 28, 15, -1,
            Parts: [[-18, -14, 18, -2], [-18, -2, -6, 14], [6, -2, 18, 14]]),
        new("a courtyard block", BuildingKind.Apartment, 40, 40, 18, -1, Turn: 12f,
            Parts: [[-20, -20, 20, -8], [-20, 8, 20, 20], [-20, -8, -8, 8], [8, -8, 20, 8]]),
    ];

    public static int Run()
    {
        int failures = 0;
        void Expect(bool ok, string what)
        {
            if (!ok) failures++;
            GD.Print($"[flatcheck] {(ok ? "ok  " : "FAIL")} {what}");
        }

        // flats of every size the cutter can be handed: no room under the validator's metre (a 4.65 m deep studio had a 0.98 m
        // kitchenette, which rejected 12 of the first garage blocks, #694)
        int thin = 0, swept = 0;
        string firstThin = "";
        var sweptWc = new List<float>();
        var sweptBath = new List<float>();
        for (float v = GarageRule.MinFlatSide; v <= 9f; v += 0.05f)
            for (float u = 4.4f; u <= 21f; u += 0.37f)
                foreach (var e in new[] { InteriorGenerator.Ext.Plain(true, false, true), InteriorGenerator.Ext.Plain(true, true, true), InteriorGenerator.Ext.Plain(false, false, true), InteriorGenerator.Ext.Plain(false, true, false) })
                    foreach (float door in u < 7.4f ? new[] { 0.7f, u - 0.7f } : new[] { 0.7f, u / 2, u - 0.7f })   // Flat() puts a narrow flat's door at an end
                    {
                        swept++;
                        var rooms = InteriorGenerator.FlatRooms(u, v, door, e, new Random(swept));
                        foreach (var r in rooms)
                            if (r.Type == RoomType.WC) sweptWc.Add((r.U1 - r.U0) * (r.V1 - r.V0));
                            else if (r.Type == RoomType.Bathroom) sweptBath.Add((r.U1 - r.U0) * (r.V1 - r.V0));
                        if (rooms.Find(r => Math.Min(r.U1 - r.U0, r.V1 - r.V0) < 1.0f) is { } bad)
                        {
                            thin++;
                            if (System.Environment.GetEnvironmentVariable("FLATSWEEP") != null) GD.Print($"[flatcheck] thin u {u:F2} v {v:F2} door {door:F2} {bad}");
                            if (firstThin.Length == 0) firstThin = $"u {u:F2} v {v:F2} door {door:F2}: {bad}";
                        }
                    }
        Expect(thin == 0, $"{swept} flats from 4.4 x 3.4 to 21 x 9 m: {thin} with a room under 1 m ({firstThin})");
        WetSizes("swept flats", sweptWc, sweptBath, Expect);
        OneStorey(Expect);

        string dir = ProjectSettings.GlobalizePath("res://test_output/flats");
        System.IO.Directory.CreateDirectory(dir);
        var tile = Tile();
        var doors = BuildingFootprint.ComputeDoors(tile, null, null);
        int flats = 0, locked = 0, lit = 0, livings = 0, wetLit = 0, wet = 0, deadEnds = 0;
        var walkedThrough = new List<string>();
        var wcs = new List<float>();
        var baths = new List<float>();
        var dark = new List<string>();
        var blockedRooms = new List<string>();
        var turnedAway = new List<string>();
        int tvs = 0, tvsFacing = 0;

        for (int i = 0; i < Boxes.Length; i++)
        {
            var box = Boxes[i];
            // a commercial block is shops under flats only for some (the MixedUse dice): find one
            // whose key rolls it, so the case is always there
            var l = InteriorGenerator.Generate(tile, i, null, null);
            if (l == null) { Expect(false, $"{box.What}: no plan"); continue; }
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"{i}_{box.What.Replace(' ', '_')}.svg"), InteriorValidator.ToSvg(l));
            var problems = InteriorValidator.Validate(l);
            Expect(problems.Count == 0, $"{box.What}: the plan validates{(problems.Count > 0 ? " — " + string.Join("; ", problems.Take(4)) : "")}");
            if (box.Shops && l.Type != BuildingType.MixedUse)
            {
                GD.Print($"[flatcheck] {box.What}: not rolled as shops under flats ({l.Type}), skipped");
                continue;
            }
            Expect(l.Type == (box.Shops ? BuildingType.MixedUse : BuildingType.Apartments),
                $"{box.What}: planned as {(box.Shops ? "shops under flats" : "a block of flats")} ({l.Type})");
            if (l.Type is not (BuildingType.Apartments or BuildingType.MixedUse)) continue;

            var ground = l.GroundFloor;
            int above = l.Floors.Count - l.Below;
            // a stairwell is a flight stack: count the flights up from the bottom floor
            // a stairwell is a flight stack: count the flights up from the bottom floor's own level
            int wells = l.Floors.Count > 1 ? l.Floors[0].AllFlights().Count(x => x.From <= 0.001f) : 1;
            Expect(box.Wells < 0 || wells == box.Wells, $"{box.What}: {wells} stairwell(s), wanted {box.Wells}");
            if (box.Parts != null)
            {
                // the inside follows the outline: every room within one of its parts, and the
                // courtyard or the yard empty (#577)
                // a plan point to the world (the plan is turned to face its main door) and into the
                // parts' own frame (Shaped)
                float yaw = l.Yaw, turn = Mathf.DegToRad(box.Turn), cz = 150f * i + 60f;
                bool Inside(float x, float z)
                {
                    float wx = l.CenterX + Mathf.Cos(yaw) * x + Mathf.Sin(yaw) * z - 500;
                    float wz = l.CenterZ - Mathf.Sin(yaw) * x + Mathf.Cos(yaw) * z - cz;
                    float px = wx * Mathf.Cos(turn) + wz * Mathf.Sin(turn), pz = -wx * Mathf.Sin(turn) + wz * Mathf.Cos(turn);
                    return box.Parts.Any(q => px >= q[0] - 0.6f && px <= q[2] + 0.6f && pz >= q[1] - 0.6f && pz <= q[3] + 0.6f);
                }
                var plan = l.Floors.SelectMany(f => f.Rooms).ToList();
                int outside = plan.Count(r => !Inside((r.X0 + r.X1) / 2, (r.Z0 + r.Z1) / 2));
                Expect(outside == 0, $"{box.What}: every room inside the outline ({outside} outside)");
                float roomArea = l.GroundFloor.Rooms.Sum(r => r.Area), outline = box.Parts.Sum(q => (q[2] - q[0]) * (q[3] - q[1]));
                Expect(roomArea <= outline * 1.02f && roomArea >= outline * 0.6f,
                    $"{box.What}: the ground floor is {roomArea:F0} m² of a {outline:F0} m² outline (the box is {box.Width * box.Depth:F0} m²)");
            }
            Expect(ground.Rooms.Count(r => r.Type == RoomType.Lobby && r.Openings.Any(o => o.Kind == OpeningKind.Entry)) >= wells,
                $"{box.What}: a street door into every stairwell's lobby");
            if (l.Floors.Count >= 3)
            {
                Expect(l.Lifts.Count == wells && wells > 0, $"{box.What}: {l.Lifts.Count} elevator(s) for {wells} stairwell(s)");
                foreach (var lift in l.Lifts)
                    Expect(lift.Bottom == 0 && lift.Top == l.Floors.Count - 1, $"{box.What}: an elevator from the bottom floor to the top");
            }
            if (l.Floors.Count > 1)
                Expect(l.Floors.Take(l.Floors.Count - 1).All(f => f.AllFlights().Count(x => x.From <= 0.001f) == wells
                        && f.AllFlights().Count(x => x.Half) == 2 * wells && f.Landings.Count == wells),
                    $"{box.What}: two flights round a half landing up from every floor in every stairwell");

            // every flat: a bed, a kitchen, a bathroom, a hall at its front door
            for (int f = l.Below; f < l.Floors.Count; f++)
            {
                var floor = l.Floors[f];
                bool shopsHere = f == l.Below && box.Shops;
                foreach (var unit in floor.Rooms.Where(r => r.Unit >= 0).GroupBy(r => r.Unit))
                {
                    var types = unit.Select(r => r.Type).ToList();
                    if (shopsHere && types.Contains(RoomType.Shop)) continue;
                    flats++;
                    wcs.AddRange(unit.Where(r => r.Type == RoomType.WC).Select(r => r.Area));
                    baths.AddRange(unit.Where(r => r.Type == RoomType.Bathroom).Select(r => r.Area));
                    Expect(types.Contains(RoomType.Bedroom) && types.Contains(RoomType.Kitchen) && types.Contains(RoomType.Bathroom),
                        $"{box.What} floor {f} flat {unit.Key}: a bed, a kitchen and a bathroom ({string.Join(",", types)})");
                    var door = l.InnerDoors.FirstOrDefault(d => d.Floor == f && d.Unit == unit.Key);
                    Expect(door != null && floor.Rooms[door.Room].Type == RoomType.Hall,
                        $"{box.What} floor {f} flat {unit.Key}: its front door opens into its hall");
                    if (door?.Locked == true) locked++;
                    // daylight (#571): every room people live in has a window, a wet room only if it is on a facade
                    foreach (var r in unit)
                    {
                        // and a bedroom, a bathroom or a WC is a dead end: one door (#576)
                        if (r.Type is RoomType.Bedroom or RoomType.Bathroom or RoomType.WC)
                        {
                            deadEnds++;
                            int ways = r.Openings.Count(o => o.Kind is OpeningKind.Door or OpeningKind.Arch);
                            if (ways != 1) walkedThrough.Add($"{box.What} floor {f} flat {unit.Key} {r.Type} ({ways} doors)");
                        }
                        bool window = r.Openings.Any(o => o.Kind == OpeningKind.Window);
                        if (r.Type is RoomType.Living or RoomType.Bedroom)
                        {
                            livings++;
                            if (window) lit++;
                            else dark.Add($"{box.What} floor {f} flat {unit.Key} {r.Type}");
                        }
                        else if (r.Type is RoomType.Kitchen or RoomType.Bathroom or RoomType.WC)
                        {
                            wet++;
                            if (window) wetLit++;
                        }
                    }
                    Expect(l.Furniture.Any(p => p.Floor == f && (p.Type is FurnitureType.Bed or FurnitureType.SingleBed)
                            && unit.Any(r => p.X > r.X0 && p.X < r.X1 && p.Z > r.Z0 && p.Z < r.Z1)),
                        $"{box.What} floor {f} flat {unit.Key}: a bed stands in it");
                }
            }
            // the floors of flats are one plan stacked
            int first = l.Below + (box.Shops ? 1 : 0);
            for (int f = first + 1; f < l.Floors.Count; f++)
                Expect(SamePlan(l.Floors[first], l.Floors[f]), $"{box.What}: floor {f} is floor {first}'s plan again");

            if (l.Below > 0)
            {
                var basement = l.Floors[0].Rooms.Select(r => r.Type).ToList();
                foreach (var t in l.Width * l.Depth >= 200 ? new[] { RoomType.Laundry, RoomType.Shelter, RoomType.Cellar } : new[] { RoomType.Laundry })
                    Expect(basement.Contains(t), $"{box.What}: the basement has a {t}");
                if (box.CarPark) Expect(basement.Contains(RoomType.CarPark), $"{box.What}: a car park in the basement");
                if (basement.Contains(RoomType.CarPark))
                    Expect(l.Furniture.Count(p => p.Floor == 0 && p.Type == FurnitureType.Car) > 0, $"{box.What}: cars parked in it");
            }
            else Expect(!box.CarPark, $"{box.What}: has a basement");
            if (box.Shops)
                Expect(ground.Rooms.Any(r => r.Type == RoomType.Shop), $"{box.What}: shops on the ground floor");

            // furniture leaves a way through (#680): from a room's first doorway, every other is reachable
            for (int f = 0; f < l.Floors.Count; f++)
                foreach (var r in l.Floors[f].Rooms)
                {
                    var pieces = l.Furniture.Where(p => p.Floor == f && p.H > 0.05f && p.X > r.X0 && p.X < r.X1 && p.Z > r.Z0 && p.Z < r.Z1)
                        .Select(p => p.Turns % 2 == 0
                            ? new RectPlan(p.X - p.W / 2, p.Z - p.D / 2, p.X + p.W / 2, p.Z + p.D / 2)
                            : new RectPlan(p.X - p.D / 2, p.Z - p.W / 2, p.X + p.D / 2, p.Z + p.W / 2)).ToList();
                    if (InteriorGenerator.ShutDoorways(r, pieces) > 0) blockedRooms.Add($"{box.What} floor {f} {r.Type} {r.X0:F1},{r.Z0:F1}");
                    // and no corner of it is walled off by a cage or a cupboard (a 1.5 m² pocket at most)
                    if (InteriorGenerator.SealedFloor(r, pieces) > 1.5f) blockedRooms.Add($"{box.What} floor {f} {r.Type} {r.X0:F1},{r.Z0:F1}: {InteriorGenerator.SealedFloor(r, pieces):F1} m² sealed off");
                    // a TV looks at its sofa
                    if (r.Type != RoomType.Living) continue;
                    foreach (var tv in l.Furniture.Where(p => p.Floor == f && p.Type == FurnitureType.Tv && p.X > r.X0 && p.X < r.X1 && p.Z > r.Z0 && p.Z < r.Z1))
                    {
                        var sofa = l.Furniture.FirstOrDefault(p => p.Floor == f && p.Type == FurnitureType.Sofa && p.X > r.X0 && p.X < r.X1 && p.Z > r.Z0 && p.Z < r.Z1);
                        if (sofa == null) continue;
                        tvs++;
                        var (fx, fz) = (tv.Turns & 3) switch { 0 => (0f, 1f), 1 => (1f, 0f), 2 => (0f, -1f), _ => (-1f, 0f) };
                        if (fx * (sofa.X - tv.X) + fz * (sofa.Z - tv.Z) > -0.5f) tvsFacing++;
                        else turnedAway.Add($"{box.What} floor {f} room {r.X0:F1},{r.Z0:F1}-{r.X1:F1},{r.Z1:F1} sofa {sofa.X:F1},{sofa.Z:F1} t{sofa.Turns} tv {tv.X:F1},{tv.Z:F1} t{tv.Turns}");
                    }
                }

            var mine = doors.Where(d => d.Index == i && d.Width > 0).ToList();
            // a side door whose doorway inside would stand more than 3 m from it reads as locked (#1290, #1304);
            // the main door never does
            int mainSlot = mine.Count > 0 ? mine.Min(x => x.Slot) : 0;
            foreach (var d in mine)
                Expect(l.EntranceOf(d.KeyIn(tile.Id).ToString()) != null || d.Slot != mainSlot,
                    $"{box.What} slot {d.Slot}: the door arrives at a doorway inside{(l.EntranceOf(d.KeyIn(tile.Id).ToString()) == null ? " (locked: no room behind it)" : "")}");
            GD.Print($"[flatcheck] {box.What}: {l.Floors.Count} floor(s) ({l.Below} below), {wells} stairwell(s), "
                + $"{l.Lifts.Count} elevator(s), {l.Floors[^1].Rooms.Where(r => r.Unit >= 0).Select(r => r.Unit).Distinct().Count()} flat(s) on top, "
                + $"{mine.Count} door(s), {l.Furniture.Count} pieces");
        }
        WetSizes("the test blocks", wcs, baths, Expect);
        Expect(flats > 0 && locked > 0 && locked < flats, $"{locked} of {flats} flats' front doors locked");
        Expect(livings > 0 && lit == livings, $"{lit} of {livings} living rooms and bedrooms have a window"
            + (dark.Count > 0 ? ": dark " + string.Join("; ", dark.Distinct().Take(6)) : ""));
        GD.Print($"[flatcheck] {wetLit} of {wet} kitchens, bathrooms and WCs have one (those on a facade)");
        Expect(walkedThrough.Count == 0, $"{deadEnds - walkedThrough.Count} of {deadEnds} bedrooms, bathrooms and WCs have one door"
            + (walkedThrough.Count > 0 ? ": " + string.Join("; ", walkedThrough.Distinct().Take(6)) : ""));
        Expect(blockedRooms.Count == 0, "no room has a doorway or a corner shut off by its furniture" + (blockedRooms.Count > 0 ? ": " + string.Join("; ", blockedRooms.Take(6)) : ""));
        Expect(tvs == 0 || tvsFacing == tvs, $"{tvsFacing} of {tvs} TVs face their sofa" + (turnedAway.Count > 0 ? ": " + string.Join("; ", turnedAway.Distinct().Take(8)) : ""));
        failures += Ramps(dir);
        failures += CityBlocks(dir);
        GD.Print($"[flatcheck] plans in {dir}");
        GD.Print($"[flatcheck] RESULT: {(failures == 0 ? "ok" : $"FAILED ({failures})")}");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// A flat's WC and bathroom stop at <see cref="InteriorGenerator.MaxWc"/> and <see cref="InteriorGenerator.MaxBathroom"/>
    /// where the shape allows (#3128): the median and nine in ten, since a deep side of a hall or a daylight swap leaves a few big.
    /// </summary>
    private static void WetSizes(string what, List<float> wc, List<float> bath, Action<bool, string> expect)
    {
        foreach (var (room, areas, most) in new[] { ("WC", wc, InteriorGenerator.MaxWc), ("bathroom", bath, InteriorGenerator.MaxBathroom) })
        {
            if (areas.Count == 0) continue;
            areas.Sort();
            float median = areas[areas.Count / 2], high = areas[areas.Count * 9 / 10];
            int over = areas.Count(a => a > most * 1.1f);
            expect(median <= most * 1.05f && high <= most * 1.6f,
                $"{what}: {areas.Count} {room}s, median {median:F1} m², nine in ten under {high:F1} m², {over} over {most * 1.1f:F1} m²");
        }
    }

    /// <summary>
    /// One storey height for facade and inside (#3128): a register's 13 floors in a 36.9 m solid were 2.2 m window rows
    /// with 2.7 m floors behind them.
    /// </summary>
    private static void OneStorey(Action<bool, string> expect)
    {
        var box = new Box("a squat tower", BuildingKind.Apartment, 24, 24, 36.9f, 1);
        foreach (var (what, rise, lift, floors) in new[] { ("flat-roofed", 0f, 0f, 13), ("pitched", 6f, 0f, 12), ("flat-roofed, floor lifted 1.3 m", 0f, 1.3f, 13), ("flat-roofed, floor lifted 1.5 m", 0f, 1.5f, 12) })
        {
            var b = Solid(box, 60f, 13, rise);
            b.FloorLift = lift;
            var (outside, rows) = BuildingMeshBuilder.Storeys(b);
            var (inside, levels) = InteriorGenerator.Storeys(b);
            expect(rows == floors && levels == floors && Math.Abs(outside - inside) < 0.001f && outside >= BuildingMeshBuilder.MinStorey
                    && lift + rows * outside <= box.Height,
                $"13 floors in 36.9 m, {what}: {rows} rows of {outside:F2} m outside, {levels} floors of {inside:F2} m inside");
        }
    }

    /// <summary>
    /// The synthetic blocks of <see cref="Ramps"/>: <see cref="Copies"/> long blocks 80 x 18 m, square to the
    /// world, then <see cref="Copies"/> 80 x 24 m turned 31 degrees, then 80 x 14.5 m and 80 x 15 m turned (too shallow for the square ramp: it runs along the facade), each beside a street running along its front,
    /// 110 m apart. Garages are a roll of each key, so there are enough of each for both to have some.
    /// </summary>
    internal const int Copies = 12;

    internal static (BuildingTile Tile, RoadTile Roads) RampTile()
    {
        // the first set is as shallow as a ramp fits (80 x 18 m), the turned one has room to spare
        // the last two are L-shaped (#694): a 60 x 14 m wing on the street (the ramp runs along it) and a 40 x 24 m one (a square ramp), a wing behind each
        float[][] lAlong = [[-30, 6, 30, 20], [10, -10, 30, 6]], lSquare = [[-20, -4, 20, 20], [-20, -16, -8, -4]];
        // and two with a wing joined off the end of the garage's wing, standing out toward the street (#694): the wing the door is on is joined
        // off its side, which used to leave the door locked; the ramp is there now, or the door is at the other end of the wall
        float[][] jAlong = [[-40, 6, 20, 20], [20, 6, 40, 24]], jSquare = [[-20, -4, 20, 20], [-36, -4, -20, 24]];
        var kinds = new List<(float Turn, int N, float Depth, float[][]? Parts)>
        {
            (0f, Copies, 18f, null), (31f, Copies, 24f, null), (0f, Copies, 14.5f, null), (31f, Copies, 15f, null),
            (0f, Copies, 40f, lAlong), (31f, Copies, 40f, lSquare),
            (0f, Copies, 44f, jAlong), (31f, Copies, 44f, jSquare),
        };
        var blocks = new List<Building>();
        var segments = new List<RoadSegment>();
        foreach (var (turn, n, depth, parts) in kinds)
            for (int i = 0; i < n; i++)
            {
                float cz = 110f * blocks.Count + 60f;
                blocks.Add(Solid(new Box("a long block", BuildingKind.Apartment, parts == null ? 80 : 60, depth, 15, 3, Turn: turn, Parts: parts), cz));
                // a minor street 6 m in front, parallel to the wall the door faces (+Z, turned with the block)
                float t = Mathf.DegToRad(turn), gap = depth / 2 + 6f + 2f;
                var along = new Vector2(Mathf.Cos(t), Mathf.Sin(t));
                var normal = new Vector2(-Mathf.Sin(t), Mathf.Cos(t));
                var mid = new Vector2(500, cz) + normal * gap;
                // a point every 10 m: the facade looks for the nearest road point, not the nearest road
                var pts = new List<float>();
                for (int k = -12; k <= 12; k++)
                {
                    var p = mid + along * (10f * k);
                    pts.AddRange([p.X, 0f, p.Y]);
                }
                segments.Add(new RoadSegment
                {
                    Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = RoadFormat.DefaultWidth(RoadClass.Minor),
                    Points = pts.ToArray(),
                });
            }
        var tile = new BuildingTile { Id = new TileId(2583, 1113), Buildings = blocks };
        return (tile, new RoadTile { Id = tile.Id, Segments = segments });
    }

    /// <summary>
    /// Whole city blocks drawn as one solid with a street on each of their four sides (#3024), the shape of Rue des Eaux-Vives' plain ones:
    /// the footprint finds the streets at the ends and keeps a plan longer than <see cref="BuildingFootprint.MaxSide"/> whole, the plan
    /// validates, and a shop unit stands on every street wall, each one with a way out of it to the rest of the building.
    /// </summary>
    private static int CityBlocks(string dir)
    {
        int failures = 0;
        void Expect(bool ok, string what)
        {
            if (!ok) failures++;
            GD.Print($"[flatcheck] {(ok ? "ok  " : "FAIL")} {what}");
        }
        Box[] shapes =
        [
            new("a deep city block", BuildingKind.Apartment, 70, 40, 24, -1),
            new("a turned city block", BuildingKind.Other, 90, 45, 24, -1, Turn: 31f),
            new("a city block past 120 m", BuildingKind.Apartment, 150, 60, 30, -1, Turn: 12f),
        ];
        var blocks = new List<Building>();
        var segments = new List<RoadSegment>();
        for (int i = 0; i < shapes.Length; i++)
        {
            float cz = 250f * i + 130f, t = Mathf.DegToRad(shapes[i].Turn);
            blocks.Add(Solid(shapes[i], cz));
            Vector2 along = new(Mathf.Cos(t), Mathf.Sin(t)), normal = new(-Mathf.Sin(t), Mathf.Cos(t)), mid = new(500, cz);
            float hw = shapes[i].Width / 2 + 7f, hd = shapes[i].Depth / 2 + 7f;
            foreach (var (from, to) in new[] { (along * -hw + normal * hd, along * hw + normal * hd), (along * -hw - normal * hd, along * hw - normal * hd),
                (along * hw - normal * hd, along * hw + normal * hd), (along * -hw - normal * hd, along * -hw + normal * hd) })
            {
                var pts = new List<float>();
                int n = (int)(from.DistanceTo(to) / 10f) + 1;
                for (int k = 0; k <= n; k++)
                {
                    var p = mid + from.Lerp(to, k / (float)n);
                    pts.AddRange([p.X, 0f, p.Y]);
                }
                segments.Add(new RoadSegment
                {
                    Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = RoadFormat.DefaultWidth(RoadClass.Minor), Points = pts.ToArray(),
                });
            }
        }
        var tile = new BuildingTile { Id = new TileId(2583, 1113), Buildings = blocks };
        var roads = new RoadTile { Id = tile.Id, Segments = segments };
        int ends = 0;
        for (int i = 0; i < shapes.Length; i++)
        {
            string what = $"streets all round: {shapes[i].What}";
            if (BuildingFootprint.Compute(tile, i, roads, null) is not { } found) { Expect(false, $"{what}: no footprint"); continue; }
            Expect(found.StreetBack && found.StreetLeft && found.StreetRight, $"{what}: a street behind and at both ends");
            float longest = Math.Max(shapes[i].Width, shapes[i].Depth);
            Expect(Math.Abs(Math.Max(found.Width, found.Depth) - longest) < 1f, $"{what}: its plan is {Math.Max(found.Width, found.Depth):F0} m long, the block {longest:F0} m");
            // the tile stands in no town, whose streets give the shops: said here
            var fp = found with { GroundShops = true };
            var l = InteriorGenerator.Generate(fp, blocks[i]);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"city_{i}.svg"), InteriorValidator.ToSvg(l));
            var problems = InteriorValidator.Validate(l);
            Expect(problems.Count == 0, $"{what}: the plan validates{(problems.Count > 0 ? " - " + string.Join("; ", problems.Take(4)) : "")}");
            Expect(l.Type == BuildingType.MixedUse, $"{what}: planned as shops under flats ({l.Type})");
            var shops = l.GroundFloor.Rooms.Where(r => r.Type == RoomType.Shop).ToList();
            float hw = fp.Width / 2, hd = fp.Depth / 2;
            float front = shops.Where(r => r.Z0 < -hd + 0.6f).Sum(r => r.X1 - r.X0), back = shops.Where(r => r.Z1 > hd - 0.6f).Sum(r => r.X1 - r.X0);
            float left = shops.Where(r => r.X0 < -hw + 0.6f).Sum(r => r.Z1 - r.Z0), right = shops.Where(r => r.X1 > hw - 0.6f).Sum(r => r.Z1 - r.Z0);
            GD.Print($"[flatcheck] {what}: {shops.Count} shops over {front:F0} m of {fp.Width:F0} in front, {back:F0} behind, {left:F0} and {right:F0} m of {fp.Depth:F0} at the ends");
            // a garage ramp square to the front keeps a column of the building solid behind it (#558): at an end, no shop stands there
            bool rampLeft = l.GroundFloor.Rooms.Any(r => r.Type == RoomType.Ramp && r.X0 < -hw + 1f), rampRight = l.GroundFloor.Rooms.Any(r => r.Type == RoomType.Ramp && r.X1 > hw - 1f);
            ends += (rampLeft ? 0 : 1) + (rampRight ? 0 : 1);
            Expect(front > fp.Width * 0.4f && back > fp.Width * 0.4f && (rampLeft || left > fp.Depth * 0.6f) && (rampRight || right > fp.Depth * 0.6f),
                $"{what}: shops along all four streets{(rampLeft || rampRight ? ", but the end the garage ramp is at" : "")}");
            int shut = shops.Count(r => !r.Openings.Any(o => o.Kind is OpeningKind.Door or OpeningKind.Arch));
            Expect(shut == 0, $"{what}: {shut} shops with no way to the rest of the building");
        }
        Expect(ends >= 3, $"streets all round: {ends} end walls with no garage ramp at them");
        return failures;
    }

    /// <summary>
    /// The garage ramp of a block of flats (#558), through the real footprint (a garage door needs a
    /// road tile) and generator: every block that rolled a garage door plans a ramp from it down to the
    /// car park, on the plan's own frame (a turned block too), with the ground floor open over it, a lane
    /// and a turning area free of furniture, and a car's height under every slab it passes. One plan is
    /// written as an SVG, <c>test_output/flats/garage_ramp.svg</c>.
    /// </summary>
    private static int Ramps(string dir)
    {
        int failures = 0;
        void Expect(bool ok, string what)
        {
            if (!ok) failures++;
            GD.Print($"[flatcheck] {(ok ? "ok  " : "FAIL")} {what}");
        }
        var (tile, roads) = RampTile();
        var doors = BuildingFootprint.ComputeDoors(tile, roads, null);
        var garages = doors.Where(d => d.Link.Any).ToList();
        Expect(garages.Count > 0, $"ramps: {garages.Count} of {tile.Buildings.Count} blocks rolled a garage door");
        int turnedGarages = garages.Count(g => g.Index >= Copies && g.Index < 2 * Copies);
        int squares = garages.Count(g => g.Ramp == GarageRule.RampKind.Square), alongs = garages.Count(g => g.Ramp == GarageRule.RampKind.Along);
        Expect(garages.Any(g => g.Index < Copies) && turnedGarages > 0, $"ramps: some square to the world and {turnedGarages} turned 31 degrees");
        Expect(squares > 0 && alongs > 0, $"ramps: {squares} square to the front wall, {alongs} along the facade");
        int joinedAlong = garages.Count(g => g.Index >= 6 * Copies && g.Index < 7 * Copies), joinedSquare = garages.Count(g => g.Index >= 7 * Copies);
        Expect(joinedAlong > 0 && joinedSquare > 0, $"ramps: {joinedAlong} along and {joinedSquare} square garage doors in a wing another wing joins");
        bool written = false, writtenAlong = false;
        foreach (var g in garages)
        {
            bool alongKind = g.Ramp == GarageRule.RampKind.Along;
            string what = $"ramps: block {g.Index} ({g.Ramp}{(g.Index >= 6 * Copies ? " in a wing another wing joins" : g.Index >= 4 * Copies ? " in the wing of an L" : "")}{(g.Index >= Copies && g.Index < 2 * Copies || g.Index >= 3 * Copies && g.Index < 4 * Copies || g.Index >= 5 * Copies && g.Index < 6 * Copies || g.Index >= 7 * Copies ? ", turned" : "")})";
            var l = InteriorGenerator.Generate(tile, g.Index, roads, null);
            if (l == null) { Expect(false, $"{what}: no plan"); continue; }
            var problems = InteriorValidator.Validate(l);
            Expect(problems.Count == 0, $"{what}: the plan validates{(problems.Count > 0 ? " - " + string.Join("; ", problems.Take(4)) : "")}");
            var way = l.EntranceOf(g.KeyIn(tile.Id).ToString());
            var below = l.Floors[Math.Max(0, l.Below - 1)];
            var ramp = below.AllFlights().FirstOrDefault(x => x.Ramp);
            Expect(way != null && ramp != null, $"{what}: the door leads to a ramp");
            if (way == null || ramp == null) continue;
            Expect(ramp.AlongX == alongKind, $"{what}: the ramp runs {(ramp.AlongX ? "along X (the facade)" : "along Z (square to it)")}");
            if (!written && !alongKind)
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "garage_ramp.svg"), InteriorValidator.ToSvg(l));
                written = true;
            }
            if (!writtenAlong && alongKind)
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "garage_ramp_along.svg"), InteriorValidator.ToSvg(l));
                writtenAlong = true;
            }
            float fall = l.StoreyHeight, len = Math.Abs(ramp.ZBottom - ramp.ZTop);
            Expect(Math.Abs(len - RampProfile.Length(fall)) < 0.01f && ramp.X1 - ramp.X0 >= 3f,
                $"{what}: the ramp drops {fall:F2} m over {len:F1} m, {ramp.X1 - ramp.X0:F1} m wide (a grade of {RampProfile.Slope * 100:F0} %)");
            var top = l.GroundFloor.Rooms.FirstOrDefault(r => r.Type == RoomType.Ramp);
            Expect(top != null && top.Openings.Any(o => o.Kind == OpeningKind.Entry && o.Width >= 3f), $"{what}: the ground floor ramp room has the 3 m doorway");
            var lane = ramp.Area();
            var hole = l.GroundFloor.Holes.FirstOrDefault(h => alongKind
                ? h.Z0 <= lane.Z0 + 0.01f && h.Z1 >= lane.Z1 - 0.01f
                : h.X0 <= lane.X0 + 0.01f && h.X1 >= lane.X1 - 0.01f);
            Expect(hole != null, $"{what}: the ground floor is open over the ramp");
            // a car's height (1.6 m) under whatever stands over it: the slab, or nothing in the hole
            float clear = l.StoreyHeight - InteriorGenerator.Slab;
            float worst = float.MaxValue;
            for (float t = 0; t <= len; t += 0.25f)
            {
                float z = ramp.ZTop + ramp.RunDir * t;
                bool open = hole != null && (alongKind ? z >= hole.X0 - 0.01f && z <= hole.X1 + 0.01f : z >= hole.Z0 - 0.01f && z <= hole.Z1 + 0.01f);
                if (!open) worst = Math.Min(worst, clear - RampProfile.Height(t, fall));
            }
            Expect(worst >= 2.1f, $"{what}: at least {worst:F2} m of headroom under the slab it passes beneath");
            // the lane through the doorway and the foot's turn are free
            var park = below.Rooms.FirstOrDefault(r => r.Type == RoomType.CarPark && ramp.Bottom.X > r.X0 && ramp.Bottom.X < r.X1 && ramp.Bottom.Z > r.Z0 && ramp.Bottom.Z < r.Z1);
            float beyond = park == null ? 0 : alongKind ? (ramp.RunDir > 0 ? park.X1 - ramp.ZBottom : ramp.ZBottom - park.X0) : park.Z1 - ramp.ZBottom;
            Expect(park != null && beyond >= (alongKind ? GarageRule.AlongParkLength - 0.6f : GarageRule.RampTurn - 0.3f),
                $"{what}: {beyond:F1} m of car park beyond the foot, to turn in");
            int bays = l.Furniture.Count(p => p.Floor == l.Below - 1 && p.Type == FurnitureType.FloorMarking && l.RoomOf(p)?.Type == RoomType.CarPark);
            Expect(l.Furniture.Count(p => p.Floor == l.Below - 1 && p.Type == FurnitureType.Car) > 0 && bays >= GarageRule.MinBays, $"{what}: cars stand in its {bays} bays");
            BayCars(l, what, Expect);
            // one stairwell beside an along-the-facade ramp; two either side of a square one
            if (!alongKind) Expect(l.Floors[l.Below].Rooms.Count(r => r.Type == RoomType.Lobby) >= 1, $"{what}: a stairwell beside the ramp");
            else Expect(l.Floors[l.Below].Rooms.Count(r => r.Type == RoomType.Lobby) >= 1, $"{what}: a stairwell beyond the car park hall");
        }
        return failures;
    }

    /// <summary>
    /// The cars in a car park's bays are vehicles asleep (#558, PR 3): each has a slot named for its
    /// building, the same one every time, standing in its bay with the whole hull of the car it wakes
    /// as inside the car park room and inside its own 2.5 m bay, nose where the plan's piece faces.
    /// The nose is checked the long way round, to LV95 and back through a vehicle's own yaw convention,
    /// because a slot's yaw and a rig's node frame are two mirrors that can each be wrong and agree.
    /// </summary>
    private static void BayCars(InteriorLayout l, string what, Action<bool, string> expect)
    {
        var origin = WorldOrigin.SwissDefault();
        var bay = Enumerable.Range(0, l.Furniture.Count).Where(i => HallCars.IsBayCar(l, l.Furniture[i])).ToList();
        expect(bay.Count > 0 && bay.All(i => l.Furniture[i].Floor == l.Below - 1), $"{what}: {bay.Count} bay cars, all in the basement car park");
        expect(l.Furniture.All(p => p.Type != FurnitureType.Car || p.Floor != l.Below - 1 || HallCars.IsBayCar(l, p)), $"{what}: every car of the car park is a bay car");
        bool named = true, same = true, nose = true, inRoom = true, inBay = true;
        var kinds = new HashSet<int>();
        var place = InteriorManager.PlacementFor(l, origin);
        foreach (int i in bay)
        {
            if (HallCars.SlotOf(l, i, origin) is not { } slot) { named = false; continue; }
            named &= slot.Owner == HallCars.OwnerOf(l.Key) && HallCars.BuildingOf(slot.Owner) == l.Key && slot.Ordinal == i
                && slot.NodeName == $"veh_slot_{l.Key}_c_{i}";
            same &= HallCars.SlotOf(l, i, origin) == slot;
            kinds.Add(slot.KindId);
            var f = l.Furniture[i];
            var frame = HallCars.LocalFrame(l, f);
            // the nose 2 m ahead of the origin by the slot's own yaw (-Z turned: (-sin, -cos)), back into the interior's frame
            var at = origin.ToWorld(slot.E, slot.N, slot.Height);
            var ahead = at + new Vector3(-Mathf.Sin(slot.Yaw), 0, -Mathf.Cos(slot.Yaw)) * 2f;
            var got = place.AffineInverse() * ahead;
            var want = frame * new Vector3(0, 0, -2f);
            nose &= new Vector2(got.X - want.X, got.Z - want.Z).Length() < 0.02f && Mathf.Abs(got.Y - want.Y) < 0.02f;
            // and the piece's own front (+Z at turn 0) is the same way: its origin to its nose is the piece's half length
            var front = frame * new Vector3(0, 0, -1f) - frame.Origin;
            var turned = new Basis(Vector3.Up, f.Turns * Mathf.Pi / 2) * new Vector3(0, 0, 1);
            nose &= front.DistanceTo(turned) < 0.001f;
            // the hull of the car it wakes as, in the room and in its bay
            var (centre, size) = Player.Rideable.Create((Player.RideKind)slot.KindId) is { } ride ? ride.ParkedBox : (Vector3.Zero, new Vector3(1.8f, 1.4f, 4.2f));
            var room = l.RoomOf(f)!;
            foreach (var (sx, sz) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
            {
                var corner = frame * (centre + new Vector3(sx * size.X / 2, 0, sz * size.Z / 2));
                inRoom &= corner.X > room.X0 && corner.X < room.X1 && corner.Z > room.Z0 && corner.Z < room.Z1;
                // a bay is 2.5 m wide and 5 m deep around the piece's centre, turned with it
                var rel = new Basis(Vector3.Up, -f.Turns * Mathf.Pi / 2) * (corner - new Vector3(f.X, corner.Y, f.Z));
                inBay &= Mathf.Abs(rel.X) <= 1.25f && Mathf.Abs(rel.Z) <= 2.5f;
            }
        }
        expect(named, $"{what}: every bay car's slot is named for its building (veh_slot_<building>_c_<piece>)");
        expect(same, $"{what}: a bay car's slot is the same every time it is worked out");
        expect(nose, $"{what}: every slot faces the way its piece does (nose through LV95 and the vehicle's own yaw)");
        expect(inRoom, $"{what}: every woken car's whole hull lies inside the car park");
        expect(inBay, $"{what}: every woken car's whole hull lies inside its own bay");
        expect(kinds.Count > 1 || bay.Count < 4, $"{what}: the bay cars are of {kinds.Count} different kinds");
    }

    /// <summary>The synthetic tile every box stands on, 150 m apart (also what <c>--flattour</c> walks).</summary>
    internal static BuildingTile Tile() => new()
    {
        Id = new TileId(2583, 1113),
        Buildings = Boxes.Select((b, i) => Solid(b, 150f * i + 60f)).ToList(),
    };

    /// <summary>Index of the box called <paramref name="what"/>.</summary>
    internal static int IndexOf(string what) => Array.FindIndex(Boxes, b => b.What == what);

    /// <summary>
    /// A building of several rectangles (#577): walls only where the outline runs (an edge between
    /// a covered and an open 0.5 m cell, run together), a flat roof over each part, nothing over a
    /// courtyard. Centred on the parts' own origin, turned like <see cref="Solid"/>.
    /// </summary>
    private static Building Shaped(Box box, float cz)
    {
        const float cell = 0.5f;
        float h = box.Height;
        float minX = box.Parts!.Min(q => q[0]), minZ = box.Parts.Min(q => q[1]);
        float maxX = box.Parts.Max(q => q[2]), maxZ = box.Parts.Max(q => q[3]);
        int nx = (int)MathF.Round((maxX - minX) / cell), nz = (int)MathF.Round((maxZ - minZ) / cell);
        bool In(int i, int j) => i >= 0 && j >= 0 && i < nx && j < nz
            && box.Parts.Any(q => minX + (i + 0.5f) * cell > q[0] && minX + (i + 0.5f) * cell < q[2]
                && minZ + (j + 0.5f) * cell > q[1] && minZ + (j + 0.5f) * cell < q[3]);
        var tris = new List<float>();
        float turn = Mathf.DegToRad(box.Turn);
        Vector3 P(float x, float z) => new(500 + x * Mathf.Cos(turn) - z * Mathf.Sin(turn), 0, cz + x * Mathf.Sin(turn) + z * Mathf.Cos(turn));
        void Tri(Vector3 a, Vector3 b, Vector3 c) => tris.AddRange([a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z]);
        void Wall(Vector3 p0, Vector3 p1)
        {
            Tri(p0, p1, p1 + Vector3.Up * h);
            Tri(p0, p1 + Vector3.Up * h, p0 + Vector3.Up * h);
        }
        // runs of outline along z (walls facing x), then along x (walls facing z)
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j < nz;)
            {
                if (In(i - 1, j) == In(i, j)) { j++; continue; }
                bool side = In(i - 1, j);
                int j0 = j;
                while (j < nz && In(i - 1, j) != In(i, j) && In(i - 1, j) == side) j++;
                float x = minX + i * cell;
                Wall(P(x, minZ + j0 * cell), P(x, minZ + j * cell));
            }
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i < nx;)
            {
                if (In(i, j - 1) == In(i, j)) { i++; continue; }
                bool side = In(i, j - 1);
                int i0 = i;
                while (i < nx && In(i, j - 1) != In(i, j) && In(i, j - 1) == side) i++;
                float z = minZ + j * cell;
                Wall(P(minX + i0 * cell, z), P(minX + i * cell, z));
            }
        foreach (var q in box.Parts)
        {
            Vector3 R(float x, float z) => P(x, z) + Vector3.Up * h;
            Tri(R(q[0], q[1]), R(q[2], q[1]), R(q[2], q[3]));
            Tri(R(q[0], q[1]), R(q[2], q[3]), R(q[0], q[3]));
        }
        return new Building
        {
            Kind = box.Kind, MinY = 0, MaxY = h,
            Floors = (byte)Math.Max(1, (int)(h / 3f)),
            Triangles = tris.ToArray(),
        };
    }

    /// <summary>Same rooms in the same places, units and all.</summary>
    private static bool SamePlan(FloorPlan a, FloorPlan b)
    {
        var ra = a.Rooms.Where(r => r.Unit >= 0).ToList();
        var rb = b.Rooms.Where(r => r.Unit >= 0).ToList();
        return ra.Count == rb.Count && ra.Zip(rb).All(p => p.First.Type == p.Second.Type
            && Math.Abs(p.First.X0 - p.Second.X0) < 0.01f && Math.Abs(p.First.Z0 - p.Second.Z0) < 0.01f
            && Math.Abs(p.First.X1 - p.Second.X1) < 0.01f && Math.Abs(p.First.Z1 - p.Second.Z1) < 0.01f);
    }

    /// <summary>
    /// A plain box solid: four walls and a flat roof, at <paramref name="cz"/> south (as <c>DoorCheck</c>'s); with a
    /// <paramref name="rise"/>, a gable roof that high inside its height.
    /// </summary>
    private static Building Solid(Box box, float cz, int floors = 0, float rise = 0f)
    {
        if (box.Parts != null) return Shaped(box, cz);
        float hw = box.Width / 2, hd = box.Depth / 2, h = box.Height - rise;
        var tris = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => tris.AddRange([a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z]);
        void Wall(Vector3 p0, Vector3 p1)
        {
            Tri(p0, p1, p1 + Vector3.Up * h);
            Tri(p0, p1 + Vector3.Up * h, p0 + Vector3.Up * h);
        }
        float turn = Mathf.DegToRad(box.Turn);
        Vector3 Corner(float x, float z) =>
            new(500 + x * Mathf.Cos(turn) - z * Mathf.Sin(turn), 0, cz + x * Mathf.Sin(turn) + z * Mathf.Cos(turn));
        var nw = Corner(-hw, -hd);
        var ne = Corner(hw, -hd);
        var se = Corner(hw, hd);
        var sw = Corner(-hw, hd);
        Wall(nw, ne); Wall(ne, se); Wall(se, sw); Wall(sw, nw);
        if (rise > 0)
        {
            Vector3 w = Corner(-hw, 0) + Vector3.Up * box.Height, e = Corner(hw, 0) + Vector3.Up * box.Height, up = Vector3.Up * h;
            Tri(nw + up, ne + up, e); Tri(nw + up, e, w);
            Tri(sw + up, se + up, e); Tri(sw + up, e, w);
            Tri(nw + up, sw + up, w); Tri(ne + up, se + up, e);
        }
        else
        {
            Tri(nw + Vector3.Up * h, ne + Vector3.Up * h, se + Vector3.Up * h);
            Tri(nw + Vector3.Up * h, se + Vector3.Up * h, sw + Vector3.Up * h);
        }
        return new Building
        {
            Kind = box.Kind, MinY = 0, MaxY = box.Height,
            Floors = (byte)(floors > 0 ? floors : Math.Max(1, (int)(h / 3f))),
            Triangles = tris.ToArray(),
        };
    }
}
