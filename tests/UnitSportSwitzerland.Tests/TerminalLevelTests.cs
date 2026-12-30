using Godot;
using UnitSport.Airports.Info;
using UnitSport.Airports.Landside;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A terminal's floors meet its kerb and its apron (#2653), over real networks with their ground: Geneva on its slope, Zurich, London.
/// </summary>
public class TerminalLevelTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>What the ground before a door may still take up, metres.</summary>
    private const double Step = 1.2;

    private static AirportSite Site(string icao) => PlannedTerminals.Airport(icao).Site;

    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void DoorsMeetTheGroundOnTheirSide(string icao)
    {
        var site = Site(icao);
        Assert.False(SiteLevels.Missing(site));
        int planned = 0;
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan) continue;
            planned++;
            Assert.Empty(TerminalCheck.Problems(plan));
            double floor = p.Floor - site.Origin.H;
            string name = $"{p.Key} {p.Terminal.Name}";
            var kerb = site.Landside.Kerbs.Where(k => k.Terminal == p.Terminal.Id).OrderBy(k => k.Layer).FirstOrDefault();
            foreach (var d in plan.Doors.Where(d => d.Kind == DoorKind.Entrance))
                Assert.True(Math.Abs(floor + plan.Levels[d.Level].Y - kerb!.Ground) <= Step, $"{name}: a street door at {floor + plan.Levels[d.Level].Y:F2}, the kerb at {kerb.Ground:F2}");
            double apron = TerminalLevelling.Apron(site, p.Terminal, kerb);
            // the floor that is the apron's: the gates' own, or the one under them
            double at = floor + (p.Input.Uphill == UphillSide.Apron ? plan.Levels[1].Y : 0);
            Assert.True(Math.Abs(at - apron) <= Step, $"{name}: its floor at the apron at {at:F2}, the apron at {apron:F2}");
            foreach (var d in plan.Doors.Where(d => d.Kind == DoorKind.Apron && plan.Uphill == UphillSide.Apron)) Assert.Equal(1, d.Level);
            // and each such door the ground at its own stretch of wall
            foreach (var d in plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Kind == DoorKind.Apron && (plan.Levels.Count == 1 || plan.Uphill == UphillSide.Apron)))
            {
                float own = plan.Rim.MinBy(r => r.At.DistanceTo(d.At)).Y, y = plan.Levels[d.Level].Y;
                Assert.True(Math.Abs(own - y) <= 2.2f, $"{name}: {d.Kind} {d.Ref} at {y:F2}, the ground outside at {own:F2}");
                Assert.True(Math.Abs(new TerminalApron(plan).HeightAt(d.At + d.Out) - y) < 0.3f, $"{name}: a step at {d.Kind} {d.Ref}");
            }
            // every gate from the street, and back
            var walk = new TerminalWalk(plan, lifts: false);
            var street = plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Ref == "link").ToList();
            static Vector2 In(TerminalDoor d) => d.At - d.Out * 1.1f;
            foreach (var g in plan.Gates.GroupBy(g => g.Door).Select(g => plan.Doors[g.Key]))
            {
                Assert.True(street.Any(e => walk.From(e.Level, In(e)).Path(g.Level, In(g)).Count > 1), $"{name}: no way to gate {g.Ref}");
                Assert.True(street.Any(e => walk.From(g.Level, In(g)).Path(e.Level, In(e)).Count > 1), $"{name}: no way back from gate {g.Ref}");
            }
        }
        Assert.True(planned > 0);
    }

    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void TheApronKeepsItsHeightAtTheStands(string icao)
    {
        var site = Site(icao);
        int kept = 0, atDoors = 0;
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan) continue;
            var apron = new TerminalApron(plan);
            foreach (var s in site.Stands.Where(s => s.Terminal == p.Terminal.Id && double.IsFinite(s.Ground)))
            {
                float own = (float)(s.Ground - (p.Floor - site.Origin.H));
                var at = plan.Frame.In(p.In(s.At));
                if (p.Outline.Contains(p.In(s.At)) || apron.Ground(at, own) is not { } laid) continue;
                // a nose mapped a few metres from a door on the ground stands on that door's level
                if (Math.Abs(laid - own) < 0.6f) kept++;
                else if (plan.Doors.Any(d => d.To == TerminalDoor.Outside && d.At.DistanceTo(at) < 8 && Math.Abs(plan.Levels[d.Level].Y - own) < 2.5f)) atDoors++;
                else Assert.Fail($"{p.Key} stand {s.Ref}: {own:F2} m over the floor, laid at {laid:F2}");
            }
        }
        Assert.True(atDoors * 5 <= kept, $"{atDoors} stands at a door's level, {kept} at their own");
    }

    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void NoLowGroundIsLeftOpenAtAWall(string icao)
    {
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan) continue;
            var apron = new TerminalApron(plan);
            var strips = apron.Strips().Select(s => (S: s, R: apron.Reach(s))).ToList();
            int open = 0, seen = 0;
            var worst = Vector2.Zero;
            foreach (var (s, _) in strips.Where(s => s.S.A != s.S.B))
                foreach (float u in new[] { 0.1f, 0.5f, 0.9f })
                {
                    // where the ground is held down under the floor and wanted higher
                    var at = s.A.Lerp(s.B, u) + s.OutA * 1.2f;
                    if (plan.Outline.Contains(at) || apron.Ground(at, 0) == null || apron.HeightAt(at) < 0.1f) continue;
                    seen++;
                    if (strips.Any(o => Over(o.S, o.R, at))) continue;
                    open++;
                    worst = at;
                }
            Assert.True(open * 200 <= seen, $"{p.Key}: {open} of {seen} places open, one at {worst}");
        }
        static bool Over(TerminalApron.Strip s, (float A, float B) r, Vector2 at) =>
            UnitSport.Interiors.RoomShapes.Contains([s.A, s.B, s.B + s.OutB * r.B, s.A + s.OutA * r.A], at);
    }

    /// <summary>A building beside with a lower floor takes the ground at a wall down (#3365): every wall without a slab before it goes on down past that floor.</summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void NoWallEndsOverTheGroundOfTheBuildingBeside(string icao)
    {
        var known = PlannedTerminals.Airport(icao).Terminals.Where(t => t.Plan != null).ToList();
        foreach (var (p, plan) in known)
        {
            var apron = new TerminalApron(plan!);
            var feet = apron.Faces().Where(f => f.Foot).ToList();
            foreach (var s in apron.Strips())
            {
                if (s.A == s.B || apron.Reach(s) is var r && Math.Max(r.A, r.B) <= 0 || apron.HeightAt((s.A + s.B) / 2 + s.OutA * 0.05f) > 0) continue;
                var mid = (s.A + s.B) / 2;
                float lowest = 0;
                foreach (var (o, _) in known)
                    if (o != p && Moved(p, o, mid) is var there && o.Outline.EdgeDistance(there) < TerminalApron.Blend) lowest = Math.Min(lowest, (float)p.Frame.ToLocal(o.Frame.Origin).Y);
                var foot = feet.Where(f => new Vector2((f.A.X + f.B.X) / 2, (f.A.Z + f.B.Z) / 2).DistanceTo(mid) < 0.05f).ToList();
                Assert.True(foot.Count > 0, $"{p.Key}: no foot under the wall at {mid}");
                Assert.True(foot.Min(f => Math.Min(f.A.Y, f.C.Y)) < lowest - TerminalApron.Under, $"{p.Key}: the wall at {mid} ends over a floor at {lowest:F2}");
            }
        }
        static Vector2 Moved(TerminalPlace from, TerminalPlace to, Vector2 at) => to.Frame.ToLocal(from.Frame.ToEcef(at.X, 0, at.Y)) is var q ? new((float)q.X, (float)q.Z) : at;
    }

    /// <summary>
    /// A slab is seen from above and a wall's foot from outside (#2737): a material that draws one side draws clockwise. Every slab
    /// faced down once, and one looked past it at the wall below. And the ground at its edge is paved as it is.
    /// </summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void TheSlabIsSeenFromAboveInGroundOfItsOwnColour(string icao)
    {
        int slabs = 0, feet = 0, steep = 0;
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan) continue;
            var apron = new TerminalApron(plan);
            foreach (var (a, b, c, d, foot) in apron.Faces())
            {
                // (Godot's front: the normal of the corners in order points away from who sees it)
                var away = (b - a).Cross(c - a) + (c - a).Cross(d - a);
                if (away.Length() < 1e-4f) continue;
                away = away.Normalized();
                if (!foot)
                {
                    slabs++;
                    // (one cut short at the next wall may be a sliver as steep as a wall)
                    if (away.Y > -0.5f) steep++;
                    Assert.True(away.Y < 0.001f, $"{p.Terminal.Name}: a slab at {a} faces {-away}");
                    continue;
                }
                feet++;
                var mid = (a + b + c + d) / 4 - away * 0.05f;
                Assert.False(plan.Outline.Contains(new Vector2(mid.X, mid.Z)), $"{p.Terminal.Name}: a wall's foot at {a} faces in");
            }
            foreach (var s in apron.Strips())
            {
                var (at, o) = ((s.A + s.B) / 2, (s.OutA + s.OutB).Normalized());
                var edge = at + o * (TerminalApron.Flat + TerminalApron.Flange);
                if (apron.Reach(s) is not (TerminalApron.Flat + TerminalApron.Flange, TerminalApron.Flat + TerminalApron.Flange) || plan.Outline.Contains(edge)) continue;
                Assert.Equal(apron.HeightAt(edge) > 0.02f, apron.Paved(edge));
            }
            Assert.False(apron.Paved(plan.Outline.Max + new Vector2(20, 20)));
        }
        output.WriteLine($"{icao}: {slabs} faces of slab, {steep} of them steep, {feet} of the walls' feet");
        Assert.True(icao != "LSGG" || slabs > 1000);
        Assert.True(steep * 50 <= slabs, $"{steep} of {slabs} faces of slab are steep");
    }

    /// <summary>What a foot goes up or down at once, metres: a kerb's height.</summary>
    private const float Kerb = 0.2f;

    /// <summary>
    /// Out of every door on the ground, 6 m straight out over what the game stands there: the slab, and the ground between
    /// points as far apart as its own, wherever these happen to lie. The ground's own height is the one at the nearest wall.
    /// </summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void NobodyStepsDownAtADoor(string icao)
    {
        const float cell = 0.85f;
        int doors = 0, bridges = 0;
        var (sill, step) = ((At: "", By: 0f), (At: "", By: 0f));
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan) continue;
            var apron = new TerminalApron(plan);
            var slab = apron.Faces().Where(f => !f.Foot).ToList();
            foreach (var d in plan.Doors.Where(d => d.To == TerminalDoor.Outside && d.Kind != DoorKind.Opening && plan.Outline.EdgeDistance(d.At) <= 0.3f))
            {
                float y = plan.Levels[d.Level].Y, own = plan.Rim.Count == 0 ? 0 : plan.Rim.MinBy(r => r.At.DistanceTo(d.At)).Y;
                if (d.Kind == DoorKind.Gate && Math.Abs(own - y) > 2.5f) { bridges++; continue; }
                doors++;
                Assert.False(plan.Beside.Any(b => b.Contains(d.At + d.Out) || b.Contains(d.At + d.Out * 2.4f)), $"{p.Terminal.Name}: {d.Kind} {d.Ref} opens into the building beside it");
                var side = new Vector2(-d.Out.Y, d.Out.X);
                var near = slab.Where(f => new Vector2(f.A.X, f.A.Z).DistanceTo(d.At) < 12).ToList();
                foreach (var shift in new[] { new Vector2(0, 0), new Vector2(0.4f, 0.1f), new Vector2(0.2f, 0.6f) })
                    foreach (float u in new[] { -0.4f, 0, 0.4f })
                    {
                        float last = y;
                        for (float o = 0.05f; o <= 6; o += 0.1f)
                        {
                            var at = d.At + side * (u * d.Width) + d.Out * o;
                            if (plan.Outline.Contains(at)) break;
                            float h = Math.Max(Laid(at), near.Select(f => On(f, at)).DefaultIfEmpty(float.MinValue).Max());
                            string name = $"{p.Terminal.Name} {d.Kind} {d.Ref}";
                            if (o < 1 && Math.Abs(h - y) > sill.By) sill = (name, Math.Abs(h - y));
                            if (Math.Abs(h - last) > step.By) step = ($"{name} {o:F2} m out", Math.Abs(h - last));
                            last = h;
                        }

                        float Laid(Vector2 at)
                        {
                            var g = (at - shift) / cell;
                            var (x, z) = (MathF.Floor(g.X), MathF.Floor(g.Y));
                            float Point(float i, float j) { var q = new Vector2(x + i, z + j) * cell + shift; return apron.Ground(q, own) ?? own; }
                            return Mathf.Lerp(Mathf.Lerp(Point(0, 0), Point(1, 0), g.X - x), Mathf.Lerp(Point(0, 1), Point(1, 1), g.X - x), g.Y - z);
                        }
                    }
            }
        }
        string said = $"{icao}: {doors} doors on the ground, {bridges} gates of a bridge; the sill at most {sill.By:F2} m off the ground ({sill.At}), a step of at most {step.By:F2} m ({step.At})";
        output.WriteLine(said);
        Assert.True(doors > 0 && sill.By <= Kerb && step.By <= Kerb, said);

        // the height of a face over a place, by its two triangles
        static float On((Vector3 A, Vector3 B, Vector3 C, Vector3 D, bool) f, Vector2 at) => Math.Max(Tri(f.A, f.B, f.C, at), Tri(f.A, f.C, f.D, at));
        static float Tri(Vector3 a, Vector3 b, Vector3 c, Vector2 at)
        {
            float det = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (Math.Abs(det) < 1e-6f) return float.MinValue;
            float u = ((b.Z - c.Z) * (at.X - c.X) + (c.X - b.X) * (at.Y - c.Z)) / det, v = ((c.Z - a.Z) * (at.X - c.X) + (a.X - c.X) * (at.Y - c.Z)) / det;
            return u < -0.001f || v < -0.001f || u + v > 1.001f ? float.MinValue : u * a.Y + v * b.Y + (1 - u - v) * c.Y;
        }
    }

    /// <summary>Gates a storey over the apron where the building has the height and the bridges (#3177); buses, bags and staff under them.</summary>
    [Theory]
    [InlineData("LSZH", "A20", "B20", "M1")]    // (its two terminals have no stands at their own walls)
    [InlineData("LSGG", "way/14363362", "way/14363411", "way/26163558")]
    [InlineData("CYXU")]    // one floor, for its size
    public void GatesStandAStoreyOverTheApron(string icao, params string[] raised)
    {
        var up = new List<string>();
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan) continue;
            var gates = plan.Gates.Where(g => g.Contact).Select(g => plan.Doors[g.Door]).Where(d => d.Kind == DoorKind.Gate).ToList();
            float apron = plan.Levels[plan.ApronLevel].Y;
            Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Apron), d => Assert.True(Math.Abs(plan.Levels[d.Level].Y - apron) < 0.01f, $"{p.Terminal.Id}: {d.Ref} is not on the apron"));
            if (!plan.Levels.Skip(plan.ApronLevel + 1).Any() || gates.Count == 0) { Assert.All(gates, d => Assert.Equal(plan.ApronLevel, d.Level)); continue; }
            up.Add(p.Terminal.Id);
            Assert.All(gates, d => Assert.InRange(plan.Levels[d.Level].Y - apron, TerminalLevelling.LeastStorey, TerminalLevelling.MaxStorey + 1.5f));
        }
        Assert.Equal(raised, up.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The way of who lands (#3177) shows nobody up to the gates: no name of what lies above at the foot of its stairs but "no entry", no arrow to a gate.
    /// And it is a way, no lounge: a single row of seats now and then, its back to a wall. Who queues in it (for its passport control) stands in no wall.
    /// </summary>
    [Theory]
    [InlineData("LSZH")] [InlineData("LSGG")] [InlineData("CYXU")]
    public void TheWayOfWhoLandsIsSignedAndFurnishedForThemOnly(string icao)
    {
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan || !plan.Zones.Exists(z => z.Kind == ZoneKind.WayOut)) continue;
            string id = p.Terminal.Id;
            bool Lands(int level, Vector2 at) => plan.ZoneAt(level, at, patches: false) is >= 0 and var k && plan.Zones[k].Kind == ZoneKind.WayOut;
            var feet = plan.Links.Where(l => l.Kind != LinkKind.Travelator && plan.Zones[l.LowerZone].Kind == ZoneKind.WayOut).ToList();
            var signs = plan.Of(AnchorKind.Sign).Where(a => plan.Zones[a.Zone].Kind == ZoneKind.WayOut).ToList();
            foreach (var l in feet)
                Assert.True(signs.Exists(a => a.Zone == l.LowerZone && a.Ref == TerminalPlan.NoEntry && a.At.DistanceTo(l.Lower) < 0.6f), $"{id}: no sign at the foot of {l.Kind}");
            Assert.DoesNotContain(signs, a => a.Ref is "to Pier" or "to GateLounge" or "to BusGate");
            var ways = new WayPlan(plan);
            if (feet.Count > 0) Assert.Contains(NameSigns.Of(ways), n => n.Ref == TerminalPlan.NoEntry && Lands(n.Level, n.At));
            Assert.DoesNotContain(ways.Signs, s => Lands(s.Level, s.At) && s.Rows.Exists(r => r.Kind == WayKind.Gate));
            var places = new CrowdPlaces(plan);
            foreach (var line in places.Lines)
            {
                var beyond = line.Slots.Skip(line.Taped).Where(s => Lands(s.Level, s.At)).ToList();
                int touch = beyond.Count(s => places.Walk.ByWall(s.Level, s.At));
                if (beyond.Count > 0) output.WriteLine($"{id} line {line.Id}: {line.Slots.Length} places, {beyond.Count} in the corridor, {touch} by a wall");
                Assert.True(touch == 0, $"{id}: {touch} of line {line.Id} stand in a wall");
            }
            foreach (var z in plan.Zones.Where(z => z.Kind == ZoneKind.WayOut))
            {
                var seats = plan.Of(AnchorKind.Seat).Where(a => a.Zone == z.Id).ToList();
                output.WriteLine($"{id} zone {z.Id}: {z.Area:0} m2, {seats.Count} rows of seats");
                Assert.True(seats.Count > 0 || z.Area < 1200, $"{id}: {z.Area:0} m2 of corridor without a seat");
                Assert.True(seats.Count <= 5, $"{id}: {seats.Count} rows of seats in a corridor");
                foreach (var a in seats)
                {
                    Assert.True(a.D < 1, $"{id}: a double row of seats in a corridor");
                    // a wall or a room, close behind
                    bool Wall(float back) => a.Frame.Out(new Vector2(0, -a.D / 2 - back)) is var q && (!z.Holds(q) || plan.ZoneAt(z.Level, q) != z.Id);
                    Assert.True(Wall(0.3f) || Wall(0.6f), $"{id}: seats in the middle of a corridor at {a.At}");
                }
            }
        }
    }

    /// <summary>Who makes room for another in the corridor never steps so near a wall that an arm goes into it (seen in a dock).</summary>
    [Fact]
    public void WhoStepsAsideKeepsOffTheWalls()
    {
        int may = 0, walls = 0;
        foreach (var (p, made) in PlannedTerminals.Airport("LSZH").Terminals)
        {
            if (made is not { } plan || !plan.Zones.Exists(z => z.Kind == ZoneKind.WayOut)) continue;
            var walk = new TerminalWalk(plan);
            foreach (var z in plan.Zones.Where(z => z.Kind == ZoneKind.WayOut))
                foreach (var w in TerminalWall.Of(plan, z.Level))
                {
                    // from a metre off the middle of every wall, straight at it
                    var along = (w.B - w.A).Normalized();
                    var mid = (w.A + w.B) / 2;
                    foreach (var side in new[] { new Vector2(-along.Y, along.X), new Vector2(along.Y, -along.X) })
                    {
                        var from = mid + side;
                        if (plan.ZoneAt(z.Level, from, patches: false) != z.Id || !walk.Free(z.Level, from) || walk.AtWall(z.Level, from) || plan.Doors.Exists(d => d.Level == z.Level && d.At.DistanceTo(mid) < d.Width / 2 + 1)) continue;
                        walls++;
                        Assert.False(walk.Aside(z.Level, from, mid + side * 0.3f), $"{p.Terminal.Id}: into the wall at {mid}");
                        Assert.False(walk.Aside(z.Level, from, mid - side * 0.6f), $"{p.Terminal.Id}: through the wall at {mid}");
                        if (walk.Aside(z.Level, from, mid + side * 0.6f)) may++;
                    }
                }
        }
        output.WriteLine($"{walls} walls, room beside {may}");
        Assert.True(walls > 20 && may > walls / 2, $"{walls} walls, room beside {may}");
    }

    /// <summary>
    /// Who lands has a way of their own (#3177): where a building has one, everyone who comes off a bridge or out of a cabin and may use it goes down to it before long, no
    /// longer than by the lounge's stairs, and nobody who departs has to go through it, nor gets into it but from above or its end.
    /// </summary>
    [Theory]
    [InlineData("LSZH", "A20", "B", "M1")]   // (the dock of the B and D gates has six gates with bridges, and no stretch of it gets a corridor)
    [InlineData("LSGG", "way/14363362")]    // (its round satellites are small: one pair of stairs for both)
    [InlineData("CYXU")]
    public void WhoLandsHasTheirOwnWay(string icao, params string[] own)
    {
        var with = new List<string>();
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan || !plan.Zones.Exists(z => z.Kind == ZoneKind.WayOut)) continue;
            string id = p.Terminal.Id;
            with.Add(id);
            bool dock = plan.Role == TerminalRole.Satellite;
            var walk = new TerminalWalk(plan, lifts: false);
            var ends = plan.Doors.Where(d => dock ? d.Ref == "link" : d.Kind == DoorKind.Entrance).ToList();
            var lands = walk.Toward(ends.Select(d => (d.Level, d.At - d.Out * 1.2f)), lands: true);
            Assert.All(plan.Zones.Where(z => z.Kind == ZoneKind.WayOut), z => Assert.Equal(plan.ApronLevel, z.Level));
            // nobody gets in but by the moving stairs and the stairs beside them, or from one stretch to the next
            Assert.All(plan.Links.Where(l => l.LowerLevel == plan.ApronLevel && walk.ZoneOf(l.LowerLevel, l.Lower) is >= 0 and var z && plan.Zones[z].Kind == ZoneKind.WayOut), l => Assert.Contains(l.Kind, new[] { LinkKind.EscalatorDown, LinkKind.Stairs, LinkKind.Lift, LinkKind.Travelator }));
            // (whose moving walkways take them on, not back)
            Assert.All(plan.Links.Where(l => l.Kind == LinkKind.Travelator && plan.Zones[l.LowerZone].Kind == ZoneKind.WayOut),
                l => Assert.True(lands.From(l.LowerLevel, l.Frame.Out(new Vector2(0, l.Run + 1.5f))) < lands.From(l.LowerLevel, l.Frame.Out(new Vector2(0, -1.5f))), $"{id}: a walkway leads back"));
            foreach (var g in plan.Gates.Select(g => plan.Doors[g.Door]).Where(d => d.Level > plan.ApronLevel).Distinct())
            {
                var at = g.At - g.Out * 1.2f;
                Assert.True(float.IsFinite(lands.From(g.Level, at)), $"{id} {g.Ref}: no way out");
                float waiting = 0;
                bool below = false;
                foreach (var s in lands.Path(g.Level, at))
                {
                    int z = walk.ZoneOf(s.Level, s.At);
                    if (z < 0) continue;
                    below |= plan.Zones[z].Kind == ZoneKind.WayOut;
                    if (s.Level == g.Level && plan.Zones[z].Access is Access.Airside or Access.International) waiting += 0.5f;
                }
                // (a dock's gates near its middle have its stairs; those of this side of the border go straight to the belts)
                Assert.True(waiting <= 90, $"{id} {g.Ref}: {waiting:F0} m between who waits");
                if (!dock && plan.Zones[g.From].Access == Access.International) Assert.True(below, $"{id} {g.Ref}: not by the way out");
                // and there without it
                var there = walk.Toward((IEnumerable<(int, Vector2)>)[(g.Level, at)]);
                foreach (var e in ends)
                {
                    Assert.True(float.IsFinite(there.From(e.Level, e.At - e.Out * 1.2f)), $"{id} {g.Ref}: no way in");
                    Assert.DoesNotContain(there.Path(e.Level, e.At - e.Out * 1.2f), s => walk.ZoneOf(s.Level, s.At) is >= 0 and var z && plan.Zones[z].Kind == ZoneKind.WayOut);
                }
            }
        }
        Assert.Equal(own, with.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A drop-off street on a deck (#3177): where its height is known, doors on the floor nearest to it, which look at it and are walked from to every gate;
    /// the ground is not raised to them, the way out is still the lower street. Without a height, or with one no floor has, the plan is as before.
    /// </summary>
    [Theory]
    [InlineData("LSGG", "way/14363362")]
    [InlineData("LSZH", "A")]
    [InlineData("LSZH", "B")]
    public void AnUpperStreetHasItsDoors(string icao, string id)
    {
        var (p, made) = PlannedTerminals.Airport(icao).Terminals.First(t => t.Place.Terminal.Id == id);
        var plan = made!;
        Assert.DoesNotContain(plan.Doors, d => d.Upper);
        var line = p.Site.Landside.Kerbs.Where(k => k.Terminal == id && k.Layer > 0).MaxBy(k => k.Line.Count)!.Line.Select(p.In).ToList();
        // a deck from the wall to past the street, but for its last third
        var stand = TerminalPlace.Stand(plan);
        var sorted = line.OrderBy(q => q.X).ToList();
        float x0 = sorted[0].X - 60, x1 = sorted[^1].X + 60, z0 = line.Min(q => q.Y) - 60, z1 = line.Max(q => q.Y) + 60, end = x0 + (x1 - x0) * 2 / 3;
        Region Deck(float to) => new([new Vector2(x0, z0), new Vector2(to, z0), new Vector2(to, z1), new Vector2(x0, z1)]);
        TerminalPlan With(float y, float? to = null) => TerminalPlanner.Plan(p.Input with { Upper = [.. line.Select(q => new TerminalRim(q, y))], UpperDecks = to is { } t ? [Deck(t)] : [] }, out _)!;

        // (a floor of a height of its own: no more under it than a ramp makes up before this street, which may be near)
        float floor = plan.Levels[1].Y, under = p.Input.Uphill == UphillSide.None ? 0.4f : 0.1f;
        var up = With(floor - under, end);
        var doors = up.Doors.Where(d => d.Upper).ToList();
        Assert.True(doors.Count > 0, FormattableString.Invariant($"no door up there: floors {string.Join(" ", up.Levels.Select(l => l.Y))}, the deck {floor - under}, {p.Input.Uphill}, the street {line.Min(q => p.Outline.EdgeDistance(q))} to {line.Max(q => p.Outline.EdgeDistance(q))} m off; {string.Join("; ", up.Notes)}"));
        // (the floor is level with the deck where nothing else says how high it is)
        Assert.Equal(p.Input.Uphill == UphillSide.None ? floor - under : floor, up.Levels[1].Y, 0.01f);
        Assert.All(doors, d => Assert.Equal(1, d.Level));
        Assert.All(doors, d => Assert.True((stand * new Vector3(d.At.X, 0, d.At.Y)).X < end, $"{d.Ref} opens over a drop"));
        Assert.All(doors, d => Assert.Equal(Access.Landside, up.Zones[d.From].Access));
        // (the lower doors keep their places and numbers)
        Assert.Equal(plan.Doors.Where(d => d.Kind == DoorKind.Entrance).Select(d => (d.Ref, d.Level, d.At)), up.Doors.Where(d => d.Kind == DoorKind.Entrance && !d.Upper).Select(d => (d.Ref, d.Level, d.At)));
        Assert.Equal(doors.Count, doors.Select(d => d.Ref).Distinct().Count());
        Assert.Empty(TerminalCheck.Problems(up));
        var walk = new TerminalWalk(up);
        foreach (var d in doors)
        {
            var from = walk.From(d.Level, d.At - d.Out * 1.2f);
            Assert.All(up.Gates.Select(g => up.Doors[g.Door]), g => Assert.True(float.IsFinite(from.To(g.Level, g.At - g.Out * 1.2f)), $"{g.Ref} from {d.Ref}"));
        }

        // who is set down may come in there; who lands leaves by the street below
        var crowd = new UnitSport.Airports.People.CrowdPlaces(up);
        Assert.Contains(crowd.Doors, d => d.In.Level == 1);
        Assert.NotEmpty(crowd.Exits);
        Assert.All(crowd.Exits, e => Assert.Equal(0, e.In.Level));

        // from each a ramp down to the deck, over before the street
        Assert.All(doors, d => Assert.Equal(Math.Max(0, up.Levels[1].Y - (floor - under)), d.Rise, 0.011f));

        // a street that climbs along the building: the floor is level with its highest part, and no door opens under the deck
        float Climb(Vector2 q) => floor - 0.3f + 0.3f * (q.X - x0) / (x1 - x0);
        var climbing = TerminalPlanner.Plan(p.Input with { Upper = [.. line.Select(q => new TerminalRim(q, Climb(q)))], UpperDecks = [Deck(x1)] }, out _)!;
        Assert.NotEmpty(climbing.Doors.Where(d => d.Upper));
        Assert.All(climbing.Doors.Where(d => d.Upper), d => Assert.InRange(d.Rise, 0, 0.75f));
        if (p.Input.Uphill == UphillSide.None) Assert.Equal(line.Max(Climb), climbing.Levels[1].Y, 0.06f);

        // no more of the deck than a landing before each place: no way to the street, no door
        Vector2 Out(Vector2 q) { var o = stand * new Vector3(q.X, 0, q.Y); return new(o.X, o.Z); }
        var landings = doors.Select(d => (d.At, d.Out, Side: d.Out.Orthogonal() * 4)).Select(d => new Region([Out(d.At - d.Side), Out(d.At + d.Side), Out(d.At + d.Side + d.Out * 2), Out(d.At - d.Side + d.Out * 2)])).ToList();
        var split = TerminalPlanner.Plan(p.Input with { Upper = [.. line.Select(q => new TerminalRim(q, floor - under))], UpperDecks = landings }, out _)!;
        // (a street right before the wall is on the landing already)
        if (line.Min(q => p.Outline.EdgeDistance(q)) > 8) Assert.DoesNotContain(split.Doors, d => d.Upper);

        // a street a little over the floor, on a deck that falls towards the wall (Geneva's, 5.0 m and 4.6 m): its height at the door counts
        if (p.Input.Uphill != UphillSide.None) Assert.DoesNotContain(With(floor + 0.1f, end).Doors, d => d.Upper);
        var falls = TerminalPlanner.Plan(p.Input with { Upper = [.. line.Select(q => new TerminalRim(q, floor + 0.1f))], UpperDecks = [Deck(end)],
            UpperWall = [.. doors.Select(d => new TerminalRim(Out(d.At + d.Out * TerminalDoor.Landing), floor - under))] }, out _)!;
        Assert.Contains(falls.Doors, d => d.Upper);
        Assert.All(falls.Doors.Where(d => d.Upper), d => Assert.Equal(falls.Levels[1].Y - (floor - under), d.Rise, 0.011f));

        Assert.DoesNotContain(With(floor + 20, end).Doors, d => d.Upper);
        Assert.Equal(plan.Fingerprint(), With(floor - under).Fingerprint());
    }

    /// <summary>The street a region's roads put on a deck, and the deck that carries it, reach the plan (<see cref="SiteKerb.Up"/>); another building's do not.</summary>
    [Fact]
    public void TheDeckOfTheNetworkIsWhatThePlanGets()
    {
        const string code = "LSGG";
        var bare = PlannedTerminals.Airport(code);
        var site = PlannedTerminals.OwnSite(code);
        var kerb = site.Landside.Kerbs.Where(k => k.Layer > 0 && k.Terminal != "").MaxBy(k => k.Line.Zip(k.Line.Skip(1)).Sum(p => p.First.DistanceTo(p.Second)))!;
        double x0 = kerb.Line.Min(p => p.X) - 60, x1 = kerb.Line.Max(p => p.X) + 60, y0 = kerb.Line.Min(p => p.Y) - 60, y1 = kerb.Line.Max(p => p.Y) + 60;
        SiteArea Box(double a, double b, double c, double d) => new() { Outer = [new(a, b), new(c, b), new(c, d), new(a, d)] };
        var middle = kerb.Line[kerb.Line.Count / 2];
        site.Landside.Forecourts =
        [
            new SiteForecourt { Id = "far", Decks = [Box(x1 + 500, y0, x1 + 600, y1)] },
            new SiteForecourt { Id = "own", Open = true, Decks = [Box(x0, y0, x1, y1)], Houses = [new() { Area = Box(middle.X - 2, middle.Y - 2, middle.X + 2, middle.Y + 2), Up = double.NaN }] },
        ];

        // a mapped layer without a street up there says nothing yet
        Assert.All(TerminalPlace.Of(site), p => Assert.Empty(p.Input.Upper));

        // (just under the floor it has: where the slope of the ground says how high that is, the deck does not move it)
        var was = bare.Terminals.First(t => t.Place.Terminal.Id == kerb.Terminal);
        kerb.Up = was.Place.Floor - site.Origin.H + was.Plan!.Levels[1].Y - 0.1 - TerminalPlace.DeckOver;
        var places = TerminalPlace.Of(site);
        foreach (var other in places.Where(p => p.Terminal.Id != kerb.Terminal))
        {
            Assert.Empty(other.Input.Upper);
            Assert.Empty(other.Input.UpperDecks);
        }
        var place = places.Single(p => p.Terminal.Id == kerb.Terminal);
        Assert.True(place.Input.Upper.Count >= kerb.Line.Count);
        Assert.Equal(kerb.Up + ForecourtShape.Over, place.Floor - site.Origin.H + place.Input.Upper[0].Y, 0.3);
        Assert.Equal(ForecourtShape.Over, TerminalPlace.DeckOver);
        // right before the wall too, outside it and on the deck
        Assert.NotEmpty(place.Input.UpperWall);
        Assert.All(place.Input.UpperWall, r => Assert.True(!place.Outline.Contains(r.At) && place.Input.UpperDecks.Any(d => d.Contains(r.At)), $"{r.At}"));
        var deck = Assert.Single(place.Input.UpperDecks);
        Assert.False(deck.Contains(place.In(middle)), "a house in the deck is no way to a door");
        Assert.True(deck.Contains(place.In(new SitePoint(middle.X + 4, middle.Y))));

        var plan = TerminalPlanner.Plan(place.Input, out string why);
        Assert.True(plan != null, why);
        Assert.True(plan!.Doors.Exists(d => d.Upper), FormattableString.Invariant($"no door up there: floors {string.Join(" ", plan.Levels.Select(l => l.Y))}, the deck {place.Input.Upper[0].Y}, {place.Input.Uphill}; {string.Join("; ", plan.Notes)}"));
        Assert.All(plan.Doors.Where(d => d.Upper), d => Assert.Equal(1, d.Level));
        Assert.DoesNotContain(bare.Terminals.Where(t => t.Plan != null).SelectMany(t => t.Plan!.Doors), d => d.Upper);
    }

    [Fact]
    public void GenevasMiddleFloorIsItsAprons()
    {
        var site = Site("LSGG");
        var (p, made) = PlannedTerminals.Airport("LSGG").Terminals.Single(t => t.Place.Terminal.Name == "Terminal 1");
        Assert.Equal(UphillSide.Apron, p.Input.Uphill);
        var plan = made!;
        Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Entrance), d => Assert.Equal(0, d.Level));
        // the gates are a storey over it (#3177), the buses' doors on it
        Assert.Equal(1, plan.ApronLevel);
        Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Gate), d => Assert.Equal(2, d.Level));
        Assert.Contains(plan.Doors, d => d.Kind == DoorKind.Apron);
        Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Apron), d => Assert.Equal(1, d.Level));
        // at the airside wall the slab is the apron's height, while the ground under it is under the lower floor
        var apron = new TerminalApron(plan);
        var gate = plan.Doors.First(d => d.Kind == DoorKind.Apron);
        Assert.InRange(apron.HeightAt(gate.At + gate.Out), plan.Levels[1].Y - 0.1f, plan.Levels[1].Y + 0.1f);
        Assert.True(apron.Covers(gate.At + gate.Out));
        Assert.False(apron.Covers(gate.At + gate.Out * 2.5f));
    }

    [Theory]
    [InlineData(UphillSide.Apron)]
    [InlineData(UphillSide.Street)]
    public void ASlopeMakesASoundPlanWhateverTheOutline(UphillSide uphill)
    {
        int stacked = 0;
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var flat = TerminalSamples.Random(i);
            if (!TerminalPlanner.Stacks(flat, flat.RoofY, 5)) return;
            Interlocked.Increment(ref stacked);
            var plan = TerminalPlanner.Plan(flat with { Uphill = uphill, Storey = 5 }, out string why);
            Assert.True(plan != null, why);
            var problems = TerminalCheck.Problems(plan!);
            Assert.True(problems.Count == 0, $"{flat.Key}: {string.Join("; ", problems.Take(5))}");
            Assert.Equal(5, plan!.Levels[1].Y);
            Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Entrance), d => Assert.Equal(uphill == UphillSide.Street ? 1 : 0, d.Level));
            if (uphill == UphillSide.Apron) Assert.DoesNotContain(plan.Doors, d => d.Kind == DoorKind.Apron && d.Level == 0);
        });
        Assert.True(stacked > 3, $"{stacked} could have two floors");
    }

    [Fact]
    public void WithoutTheGroundTheFloorIsWhereItWas()
    {
        var site = PlannedTerminals.OwnSite("CYXU");
        foreach (var k in site.Landside.Kerbs) k.Ground = double.NaN;
        foreach (var s in site.Stands) s.Ground = double.NaN;
        foreach (var t in site.Terminals) t.Round.Clear();
        var p = TerminalPlace.Of(site)[0];
        Assert.Equal(site.Origin.H + p.Terminal.Base, p.Floor, 3);
        Assert.Empty(p.Input.Rim);
        Assert.Equal(0, new TerminalApron(TerminalPlanner.Plan(p.Input, out _)!).HeightAt(new Vector2(0, 500)));
    }
}
