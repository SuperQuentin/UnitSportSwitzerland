using System.Globalization;
using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Journey;

/// <summary>The street side of the journey: in by the road signs, the car park, the fingerposts.</summary>
public partial class AirportJourneyProbe
{
    /// <summary>No faster than this by car, m/s; and how far right of a road's middle.</summary>
    private const float Fast = 50 / 3.6f, Lane = 1.7f;

    private SignedRoad? _road;
    /// <summary>The road signs lead to the car park itself; else to the kerb.</summary>
    private bool _signedPark;
    private List<SitePoint> _drive = [];
    /// <summary>How high the road is at each point of <see cref="_drive"/>, over the airport's plane.</summary>
    private double[] _driveUp = [];
    private AccessWalk? _walk;

    private LandsideReady Street => LandsideStore.Of(_place, Plan)!;

    /// <summary>A place on the street side in this world, on what one stands on there.</summary>
    private Vector3 World(SitePoint p, float up = 0)
    {
        var at = Me!.Origin!.ToWorld(GlobalPos.FromEcef(Site.ToGeo(p, Site.Origin.H).ToEcef()));
        return Me.Terrain?.TryGetSurface(at, out float y) == true ? at with { Y = y + up } : at + Vector3.Up * up;
    }

    private SitePoint Here => Me!.Global.Geodetic is var g ? Site.FromGeo(g.LatDeg, g.LonDeg) : default;

    /// <summary>A point of the plan's ground floor on the airport's plane.</summary>
    private SitePoint OnSite(Vector2 plan)
    {
        var f = TerminalPlace.Stand(Plan) * new Vector3(plan.X, 0, plan.Y);
        var g = GlobalPos.FromEcef(_place.Frame.ToEcef(f.X, 0, f.Z)).Geodetic;
        return Site.FromGeo(g.LatDeg, g.LonDeg);
    }

    private SitePoint OnSiteOf(Vector3 world) => Me!.Origin!.ToGlobal(world).Geodetic is var g ? Site.FromGeo(g.LatDeg, g.LonDeg) : default;

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    private bool _stretch;

    /// <summary>In a car where the signed way in begins.</summary>
    private async Task<bool> ToTheRoad()
    {
        var walks = Street.Plan.Walks;
        var parks = walks.Walks.Where(w => walks.Places[w.Place].Kind == AccessPlaceKind.CarPark).OrderBy(w => SiteGeometry.Length(walks.Whole(w))).ToList();
        _walk = parks.FirstOrDefault();
        var kerb = Site.Landside.Kerbs.Where(k => k.Terminal == _place.Terminal.Id && k.Layer == 0 && k.Line.Count > 1).MaxBy(k => SiteGeometry.Length(k.Line));
        var roadsOf = Bots.BotDriving.LeafRoads;
        Expect(kerb != null && roadsOf != null, "a kerb on the ground, and the world's roads");
        if (kerb == null || roadsOf == null) return false;
        bool stand = await Until(() => AirportLandside.Instance?.RoadSigns(Site) != null, 200);
        Expect(stand, "its road signs are planned");
        if (!stand) return false;
        var notes = new List<string>();
        // to the nearest car park that signs lead to; to the kerb where there is none
        var (road, park, count) = await Task.Run(() =>
        {
            if (AirportRoadSigns.Plan(Site, roadsOf, _ => { }) is not { } routes) return (new SignedRoad([], [], "no road signs"), null, 0);
            foreach (var w in parks)
                if (SignedRoad.ToPark(routes, walks.Places[w.Place].Label, notes) is { Why: "" } to) return (to, w, routes.Signs.Count);
                else notes.Add($"{walks.Places[w.Place].Label}: no road signs to it");
            return (SignedRoad.Of(routes, kerb, notes), (AccessWalk?)null, routes.Signs.Count);
        });
        foreach (string n in notes) GD.Print($"{Log} {n}");
        Expect(!notes.Exists(n => n.StartsWith("lost", StringComparison.Ordinal)), "nobody is lost who follows the signs");
        int drawn = AirportLandside.Instance!.RoadSigns(Site)!.Count;
        Expect(drawn == count, $"the signs read here are those that stand ({count}, {drawn})");
        _signedPark = park != null;
        _walk = park ?? _walk;
        Expect(road.Why.Length == 0, $"a way in to drive {road.Why}");
        if (road.Why.Length > 0) return false;
        _road = road;
        // (which road one is on is read along its middle: how high, and how far right of its middle there is room for a car)
        var middle = SignedRoad.Driven(road.Line, 0);
        (_driveUp, var room) = await Task.Run(() => RoadUp(middle, roadsOf));
        _drive = SignedRoad.Beside(middle, room);
        // --journeystretch <from>-<to>: these metres of the way alone, for a look at one bend
        if (CmdArgs.Value("--journeystretch")?.Split('-') is [var fromM, var toM])
        {
            double first = double.Parse(fromM, CultureInfo.InvariantCulture), last = double.Parse(toM, CultureInfo.InvariantCulture), gone = 0;
            int a = 0, b = 0;
            for (int i = 1; i < _drive.Count; i++)
            {
                gone += _drive[i].DistanceTo(_drive[i - 1]);
                if (gone < first) a = i;
                if (gone <= last) b = i;
            }
            (_drive, _driveUp, _stretch) = (_drive[a..(b + 1)], _driveUp[a..(b + 1)], true);
        }
        GD.Print(F($"{Log} in from {road.Line[0]}, {SiteGeometry.Length(road.Line):0} m past {road.Signs.Count} signs"));
        Me!.DebugLaunch(World(_drive[0], 1.5f), Vector3.Zero);
        await Until(() => Me.Terrain?.TryGetSurface(Me.GlobalPosition, out _) == true, 120);
        // (the ground's height is known before it carries: who fell through is set there again)
        bool rides = false;
        for (int again = 0; again < 8 && !rides; again++)
        {
            Me.DebugLaunch(World(_drive[0], 0.6f), Vector3.Zero);
            await Until(() => Me.IsOnFloor(), 8);
            await Seconds(1);
            Face(World(_drive[Math.Min(5, _drive.Count - 1)]));
            rides = Me.SetRide((RideKind)CarCatalog.First) && await Until(() => Me.Vehicle is Car, 5);
        }
        Expect(rides, rides ? "in a car at the start of it" : F($"in a car at the start of it: at {Me.Global.Geodetic}, {(World(_drive[0]) - Me.GlobalPosition).Length():0.0} m from it, on the floor {Me.IsOnFloor()}, limp {Me.Ragdolled}, indoors {Me.Indoors}, under water {UnitSport.World.WaterField.Submersion(Me.GlobalPosition):0.0} m"));
        if (rides) Face(World(_drive[Math.Min(5, _drive.Count - 1)]));
        return rides;
    }

    /// <summary>
    /// The heights of a line on the roads, from their own data: the ground is loaded only round the car, and a route with a cliff where that
    /// ends is braked for; over a bridge the ground is not the road.
    /// </summary>
    private (double[] Up, double[] Right) RoadUp(List<SitePoint> line, Func<CubeKey, RoadTile?> roadsOf)
    {
        var plane = Site.Frame();
        var keys = new HashSet<CubeKey>();
        foreach (var p in line.Where((_, i) => i % 5 == 0)) { var g = Site.ToGeo(p); keys.Add(Terrain.Leaves.LeafFrames.LeafAt(g.Lat, g.Lon)); }
        var legs = new List<(SitePoint A, SitePoint B, double UpA, double UpB, double Right)>();
        foreach (var key in keys)
            foreach (var s in roadsOf(key)?.Segments ?? [])
            {
                if (s.Class > RoadClass.Square || s.Class is RoadClass.Railway or RoadClass.Path or RoadClass.Track) continue;
                (SitePoint At, double Up)? last = null;
                double right = SignedRoad.KeepsRight(s.Width, s.Flags.HasFlag(RoadFlags.Divided) || s.Class is RoadClass.Ramp or RoadClass.Link, Lane);
                for (int i = 0; i < s.PointCount; i++)
                {
                    var (x, y, z) = plane.ToLocal(key.Anchor.ToEcef(s.Points[3 * i], s.Points[3 * i + 1], s.Points[3 * i + 2]));
                    var at = new SitePoint(x, -z);
                    if (last is var (from, up)) legs.Add((from, at, up, y, right));
                    last = (at, y);
                }
            }
        var (ups, rights) = (new double[line.Count], new double[line.Count]);
        for (int i = 0; i < line.Count; i++)
        {
            ups[i] = double.NaN;
            var (p, best) = (line[i], 6.0);
            var d = line[Math.Min(line.Count - 1, i + 1)] - line[Math.Max(0, i - 1)];
            double was = i > 0 ? ups[i - 1] : double.NaN;
            foreach (var l in legs)
            {
                if (Math.Min(l.A.X, l.B.X) > p.X + 6 || Math.Max(l.A.X, l.B.X) < p.X - 6 || Math.Min(l.A.Y, l.B.Y) > p.Y + 6 || Math.Max(l.A.Y, l.B.Y) < p.Y - 6) continue;
                var (on, t) = SiteGeometry.Project(p, l.A, l.B);
                double up = l.UpA + (l.UpB - l.UpA) * Math.Clamp(t, 0, 1), far = on.DistanceTo(p);
                // the road one is on: along it, and not the one over or under it
                var way = l.B - l.A;
                if (way.Length > 0.1 && d.Length > 0.1 && Math.Abs(SiteGeometry.Dot(way, d)) < 0.8 * way.Length * d.Length) far += 3;
                if (!double.IsNaN(was)) far += Math.Max(0, Math.Abs(up - was) - 0.5) * 3;
                if (far < best) (best, ups[i], rights[i]) = (far, up, l.Right);
            }
        }
        // (a junction's middle has no road line: from the one before it to the one after)
        for (int i = 0, had = -1; i <= ups.Length; i++)
        {
            if (i < ups.Length && double.IsNaN(ups[i])) continue;
            for (int k = had + 1; k < i; k++)
            {
                ups[k] = had < 0 ? i < ups.Length ? ups[i] : 0 : i == ups.Length ? ups[had] : ups[had] + (ups[i] - ups[had]) * (k - had) / (i - had);
                rights[k] = had < 0 ? i < ups.Length ? rights[i] : 0 : i == ups.Length ? rights[had] : rights[had] + (rights[i] - rights[had]) * (k - had) / (i - had);
            }
            had = i;
        }
        return (ups, rights);
    }

    private void Face(Vector3 to)
    {
        var d = to - Me!.GlobalPosition;
        Me.Rotation = new Vector3(0, MathF.Atan2(-d.X, -d.Z), 0);
    }

    private async Task<string?> DriveIn(JourneyPart part)
    {
        var plane = Site.Frame();
        var route = RaceRoute.FromPoints([.. _drive.Select((p, i) => Me!.Origin!.ToWorld(GlobalPos.FromEcef(plane.ToEcef(p.X, _driveUp[i], -p.Y))))], Enumerable.Repeat(3.6f, _drive.Count).ToList(), RoadClass.Road, Me!.Origin!.Frame);
        // (held: Me is whose camera is current, nobody while a picture is taken from beside the road)
        var car = Me;
        if (AutoPilot.For(route, car) is not { } pilot) return "nobody can drive this car";
        RideInput pedals = default;
        double[] pace = SignedRoad.Pace(_drive, Fast);
        int seen = 0;
        pilot.Log = s => GD.Print($"{Log} {s}; at {car.Global.Geodetic}, pedals {pedals}");
        double slid = -9;
        float widest = 1.5f;
        // (what the driver itself is at: where on its line, how far beside it, how high over it, what it would drive, and its way out when stuck)
        string Driver()
        {
            var on = pilot.Route.Line.PointAt(pilot.Arc);
            var by = Me!.GlobalPosition - on;
            return F($"the driver: at {pilot.Arc:0} m of its line, {new Vector2(by.X, by.Z).Length():0.0} m beside it and {by.Y:0.0} m over it, would drive {pilot.Profile[pilot.D.Near] * 3.6f:0} km/h, stuck {pilot.D.Stuck:0.0} s, backing {pilot.D.Reversing:0.0} s, lost {pilot.D.Lost:0.0} s, put back {pilot.Resets} times, off the road {pilot.D.Recovering}, pedals {pedals}; {Touches()}");
        }
        car.RideControls = () =>
        {
            pilot.MaxSpeed = (float)pace[Math.Clamp(pilot.D.Near, 0, pace.Length - 1)];
            pedals = pilot.Drive((float)car.GetPhysicsProcessDeltaTime(), true, []);
            // (a slide, twice a second: where, how fast, and what the car touches)
            if (Mathf.Abs(car.Motion.Slip) > 0.2f && car.Motion.Speed > 4 && GameClock.Now > slid + 0.5 && Me == car)
            {
                slid = GameClock.Now;
                GD.Print(F($"{Log} slides {Mathf.RadToDeg(car.Motion.Slip):0} degrees at {car.Global.Geodetic}, {car.Motion.Speed * 3.6f:0} km/h; {Driver()}"));
            }
            // (each time it is farther beside its line than ever before: which bend it runs wide in)
            if (Me == car && pilot.Arc > 40 && Flat(car.GlobalPosition - pilot.Route.Line.PointAt(pilot.Arc)) is var wide && wide > widest + 0.5f)
            {
                widest = wide;
                GD.Print(F($"{Log} {wide:0.0} m beside its line at {car.Global.Geodetic}, {pilot.Arc:0} m along, {car.Motion.Speed * 3.6f:0} km/h"));
            }
            return pedals;
        };
        var first = _stretch ? null : _road!.Signs.OrderBy(s => KerbPlan.Project(_road.Line, s.OnRoad, out _)).FirstOrDefault();
        double nearest = double.MaxValue, since = GameClock.Now, left = 0, at = 0, said = 0;
        bool Stands()
        {
            at = SignedRoad.Ahead(_drive, Here, at);
            left = SiteGeometry.Length(_drive) - at;
            if (left < nearest - 1) (nearest, since) = (left, GameClock.Now);
            double stood = GameClock.Now - since;
            // (a step in the ground of the lane itself, 20 m before the car: what throws a car is there for everybody)
            for (; seen + 1 < _drive.Count && seen < pilot.D.Near + 10; seen++)
                if (car.Terrain is { } ground && ground.TryGetSurface(World(_drive[seen]), out float a) && ground.TryGetSurface(World(_drive[seen + 1]), out float b)
                    && Math.Abs(b - a) > 0.15 * _drive[seen].DistanceTo(_drive[seen + 1]) + 0.1)
                    GD.Print(F($"{Log} the lane's ground goes {b - a:+0.00;-0.00} m in {_drive[seen].DistanceTo(_drive[seen + 1]):0.0} m at {Site.ToGeo(_drive[seen])}, its road {_driveUp[seen + 1] - _driveUp[seen]:+0.00;-0.00} m"));
            if (stood < 2) said = 0;
            if (stood > 4 && stood > said + 10) { said = stood; GD.Print(F($"{Log} no way made for {stood:0} s at {Me!.Global.Geodetic}, {left:0} m to go, {Me.RideSpeed * 3.6f:0} km/h: {Before()}; {Driver()}")); }
            // (in traffic one waits at a red, or behind who does)
            return stood > (UnitSport.World.Traffic.Current != null ? 90 : 12);
        }
        await Timed(part, async () =>
        {
            if (first != null)
            {
                await Until(() => Stands() || Flat(World(first.At) - Me.GlobalPosition) < 24, 600);
                await Look(part, "j1_road_sign");
            }
            if (_dir != null && CmdArgs.Value("--journeylook")?.Split(',') is [var lat, var lon])
            {
                var place = Site.FromGeo(double.Parse(lat, CultureInfo.InvariantCulture), double.Parse(lon, CultureInfo.InvariantCulture));
                await Until(() => Stands() || left < 14 || Here.DistanceTo(place) < 16, 900);
                if (Here.DistanceTo(place) < 30)
                {
                    _measured = null;
                    await Picture("j1_the_place", from: (Me.GlobalPosition + Vector3.Up * 2.8f, World(place)));
                    _frame.Restart();
                    _measured = part;
                }
                since = GameClock.Now;
            }
            if (_dir != null)
            {
                await Until(() => Stands() || left < 14 || left < 400 && UnderADeck(), 900);
                if (left >= 14 && UnderADeck()) await Look(part, "j1_under_the_deck");
                since = GameClock.Now;
            }
            await Until(() => Stands() || left < 14, 900);
            pilot.Finished = true;
            await Until(() => Me.RideSpeed < 0.6f, 15);
        });
        part.Metres = SiteGeometry.Length(_road.Line) - Math.Max(0, left);
        await Picture(_signedPark ? "j2_car_park" : "j2_kerb");
        if (left >= 14) return F($"stands at {Me.Global.Geodetic}, {left:0} m before the {(_signedPark ? "car park" : "kerb")}, against {Against()}; {Before()}");
        GD.Print(F($"{Log} the drive: {widest:0.0} m beside its line at most, put back {pilot.Resets} times"));
        if (pilot.Resets > 0) return $"the car had to be put back on the road {pilot.Resets} times";
        KerbPlan.Project(_road!.Line, Here, out double off);
        return off > 8 ? F($"{off:0} m off the road at its end") : null;
    }

    /// <summary>What the car touches: its body as it last moved and if it went 0.3 m on, and the ground under each wheel, from the body's own foot.</summary>
    private string Touches()
    {
        static string Name(GodotObject? o) => o is Node n ? $"{n.GetParent()?.Name}/{n.Name}" : "?";
        var (ahead, right, at) = (-Me!.GlobalBasis.Z, Me.GlobalBasis.X, Me.GlobalPosition);
        var words = new List<string>();
        for (int i = 0; i < Me.GetSlideCollisionCount(); i++)
        {
            var c = Me.GetSlideCollision(i);
            var p = c.GetPosition() - at;
            words.Add(F($"{Name(c.GetCollider())} at {p.Dot(ahead):0.0} ahead {p.Dot(right):0.0} right {p.Y:0.0} up, normal up {c.GetNormal().Y:0.00}"));
        }
        foreach (float way in (ReadOnlySpan<float>)[0.3f, -0.3f])
            if (Me.MoveAndCollide(ahead * way + Vector3.Up * 0.05f, testOnly: true) is { } hit)
            {
                var p = hit.GetPosition() - at;
                words.Add(F($"{(way > 0 ? "on" : "back")} it would meet {Name(hit.GetCollider())} after {hit.GetTravel().Length():0.00} m, {p.Dot(ahead):0.0} ahead {p.Dot(right):0.0} right {p.Y:0.0} up, normal up {hit.GetNormal().Y:0.00}"));
            }
            else words.Add($"{(way > 0 ? "on" : "back")} is free");
        foreach (var (name, z, x) in (ReadOnlySpan<(string, float, float)>)[("front left", 1.3f, -0.75f), ("front right", 1.3f, 0.75f), ("rear left", -1.3f, -0.75f), ("rear right", -1.3f, 0.75f)])
        {
            var foot = at + ahead * z + right * x;
            var ray = PhysicsRayQueryParameters3D.Create(foot + Vector3.Up, foot + Vector3.Down * 3);
            ray.Exclude = [Me.GetRid()];
            var under = Me.GetWorld3D().DirectSpaceState.IntersectRay(ray);
            words.Add(under.Count == 0 ? $"{name} nothing under it" : F($"{name} {Name(under["collider"].AsGodotObject())} {((Vector3)under["position"]).Y - foot.Y:0.00}"));
        }
        return "touches: " + string.Join("; ", words);
    }

    /// <summary>What a driver sees before them: the nearest solid thing in the lane, and the traffic round the car (metres ahead, metres to the right, km/h).</summary>
    private string Before()
    {
        var (from, ahead, right) = (Me!.GlobalPosition, -Me.GlobalBasis.Z, Me.GlobalBasis.X);
        var words = new List<string>();
        foreach (float up in (ReadOnlySpan<float>)[0.4f, 1.2f])
        {
            var ray = PhysicsRayQueryParameters3D.Create(from + Vector3.Up * up, from + Vector3.Up * up + ahead * 40);
            ray.Exclude = [Me.GetRid()];
            var hit = Me.GetWorld3D().DirectSpaceState.IntersectRay(ray);
            if (hit.Count > 0 && hit["collider"].AsGodotObject() is Node n) words.Add(F($"{n.GetParent()?.Name}/{n.Name} {from.DistanceTo((Vector3)hit["position"]):0.0} m ahead at {up} m"));
        }
        if (words.Count == 0) words.Add("nothing solid for 40 m ahead");
        foreach (var c in (UnitSport.World.Traffic.Current?.CarsNear(from, 40) ?? []).OrderBy(c => c.Pos.DistanceSquaredTo(from)).Take(6))
            words.Add(F($"traffic {(c.Pos - from).Dot(ahead):0} m ahead {(c.Pos - from).Dot(right):0} m right {c.Vel.Length() * 3.6f:0} km/h{(c.Holding ? " waiting" : "")}"));
        return string.Join("; ", words);
    }

    private bool UnderADeck()
    {
        var from = Me!.GlobalPosition + Vector3.Up * 2.5f;
        var ray = PhysicsRayQueryParameters3D.Create(from, from + Vector3.Up * 8);
        ray.Exclude = [Me.GetRid()];
        return Me.GetWorld3D().DirectSpaceState.IntersectRay(ray).Count > 0;
    }

    private async Task AtTheKerb()
    {
        Me!.DebugLaunch(World(_drive[^1], 0.8f), Vector3.Zero);
        Face(World(_drive[^1] + (_drive[^1] - _drive[^4])));
        await Seconds(2);
    }

    /// <summary>Where the car stands and which way it looks, once left.</summary>
    private (SitePoint At, SitePoint Ahead)? _parked;

    private List<SitePoint> ParkedCars() => _walk == null ? [] : DormantVehicles.Instance?.Slots().Where(s => !DormantVehicles.Instance.IsAwake(s))
        .Select(s => DormantVehicles.PlaceOf(s).Geodetic).Select(g => Site.FromGeo(g.LatDeg, g.LonDeg)).Where(p => p.DistanceTo(_walk.Line[0]) < 300).ToList() ?? [];

    /// <summary>Whether a car's middle may be at a point: clear of walls, trees and the cars that are parked.</summary>
    private Func<SitePoint, bool> OpenToCars()
    {
        const double car = 2.9, solid = 1.4, pole = 1.8;
        var cars = ParkedCars();
        var ground = Street.Plan.Ground;
        // (what the plan of the street side put up itself is not in its ground)
        List<SitePoint> poles = [.. Street.Plan.Walks.Posts.Select(p => p.At), .. AirportLandside.Instance?.RoadSigns(Site)?.Select(s => s.Sign.At) ?? [], .. Street.StopPoles, .. Street.Plan.Bays.Select(b => b.Post)];
        return p =>
        {
            if (cars.Exists(c => c.DistanceTo(p) < car) || poles.Exists(c => c.DistanceTo(p) < pole)) return false;
            for (int i = 0; i < 8; i++) if (ground.At(p + SitePoint.Dir(i * 45) * solid) == AccessSurface.Blocked) return false;
            return true;
        };
    }

    private async Task<string?> ParkTheCar(JourneyPart part)
    {
        if (_walk == null) return "no car park has a marked way to the door";
        var place = Street.Plan.Walks.Places[_walk.Place];
        part.Notes.Add(_signedPark ? $"the road signs lead to {place.Label}" : $"no road sign leads to a car park with a marked way: driven from the kerb over open ground to {place.Label}");
        var park = Site.Landside.CarParks.Find(c => c.Id == place.Id);
        var open = OpenToCars();
        var from = Here;
        var found = await Task.Run(() => LotWay.ToFree(from, _walk.Line[0], open, p => (park == null || SiteGeometry.InRing(park.Area.Outer, p)) && SiteGeometry.NearestOnLine(_walk.Line, p).Distance > 3));
        if (found is not var (bay, way)) return $"no free place to be driven to in {place.Label}";
        double at = 0, best = 0, since = GameClock.Now, back = 0, len = SiteGeometry.Length(way);
        int backed = 0;
        var was = Me!.GlobalPosition;
        double gone = 0;
        float Far() => Flat(World(bay) - Me.GlobalPosition);
        Me.RideControls = () =>
        {
            gone += Math.Min(2, Flat(Me.GlobalPosition - was));
            was = Me.GlobalPosition;
            at = Math.Max(at, KerbPlan.Project(way, Here, out double off) is var s && off < 6 ? Math.Min(s, at + 3) : at);
            var to = (World(AccessWalks.Along(way, Math.Min(len, at + 5)).At) - Me.GlobalPosition) with { Y = 0 };
            var ahead = (-Me.GlobalBasis.Z with { Y = 0 }).Normalized();
            float turn = ahead.SignedAngleTo(to, Vector3.Up), v = Me.RideSpeed;   // + it is to the left
            double now = GameClock.Now;
            if (at > best + 0.5) (best, since) = (at, now);
            // against something: back out of it, the wheels the other way
            else if (now - since > 4) { (back, since) = (now + 2.5, now + 2.5); backed++; }
            if (now < back) return new RideInput(0, 0.5f, Math.Clamp(turn * 1.6f, -1, 1), false);
            float want = Far() < 2.5f ? 0 : Math.Min(5, 1 + Far() * 0.25f) * Mathf.Lerp(1, 0.4f, Math.Min(1, Math.Abs(turn) / 1.2f));
            return new RideInput(v < want ? Math.Clamp((want - v) * 0.5f + 0.2f, 0, 1) : 0, v > want + 0.5f ? Math.Clamp((v - want) * 0.4f, 0.1f, 1) : 0, Math.Clamp(-turn * 1.6f, -1, 1), false);
        };
        await Timed(part, () => Until(() => Far() < 2.5f || backed > 6, 240));
        Me.RideControls = () => new RideInput(0, 0, 0, false, Handbrake: true);
        await Until(() => Me.RideSpeed < 0.3f, 10);
        part.Metres = gone;
        float left = Far();
        if (backed > 0) part.Notes.Add($"had to back out {backed} times");
        if (left > 5) return F($"stands at {Me.Global.Geodetic}, {left:0} m from the place, against {Against()}");
        await Picture("j3_parked");
        var nose = OnSiteOf(Me.ToGlobal(new Vector3(0, 0, -5))) - Here;
        _parked = (Here, nose * (1 / nose.Length));
        Me.ExitVehicle();
        return await Until(() => Me.Ride == RideKind.OnFoot && Me.IsOnFloor(), 10) ? null : "cannot get out of the car";
    }

    private async Task OnFootInThePark()
    {
        if (Me!.Ride != RideKind.OnFoot) Me.ExitVehicle();
        await Until(() => Me.Ride == RideKind.OnFoot, 5);
        if (_walk != null) Me.DebugLaunch(World(_walk.Line[0], 0.5f), Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 20);
    }

    /// <summary>The street door used: the one the posts led to.</summary>
    private TerminalDoor _door = null!;

    private async Task<string?> ToTheDoor(JourneyPart part)
    {
        int ground = Plan.Doors.Where(d => d.Kind == DoorKind.Entrance).Min(d => d.Level);
        var doors = Plan.Doors.Where(d => d.Kind == DoorKind.Entrance && d.Level == ground).Select(d => (Door: d, At: OnSite(d.At + d.Out * 1.6f))).ToList();
        _door = doors[0].Door;
        var walks = Street.Plan.Walks;
        var trip = PostReader.ToTerminal(walks.Posts, doors.ConvertAll(d => d.At), Here);
        part.Promised = trip.Minutes;
        GD.Print($"{Log} {trip.Posts} fingerposts, the first says {trip.Minutes} min {trip.Why}");
        if (!trip.Found) return trip.Why;
        _door = doors.MinBy(d => d.At.DistanceTo(trip.Way[^1])).Door;
        var way = _walk == null ? trip.Way : PostReader.Along(walks.Whole(_walk), trip);
        // round the cars, one's own as well, to where the way is past it: its first points can lie right beside where one gets out
        var cars = ParkedCars();
        var from = Here;
        int past = 1;
        Func<SitePoint, bool> own = _ => false;
        if (_parked is var (at, ahead))
        {
            var side = new SitePoint(ahead.Y, -ahead.X);
            own = p => Math.Abs(SiteGeometry.Dot(p - at, ahead)) <= 2.8 && Math.Abs(SiteGeometry.Dot(p - at, side)) <= 1.4;
            // (a step away from the door first, so that no way leads back through the car)
            double by = SiteGeometry.Dot(from - at, side);
            from += side * ((by < 0 ? -1 : 1) * Math.Max(0, 2.2 - Math.Abs(by)));
            for (int i = 1; i + 1 < way.Count; i++)
                if (Enumerable.Range(0, 21).Any(k => own(way[i] + (way[i + 1] - way[i]) * (k / 20.0)))) past = i + 1;
        }
        var round = LotWay.Find(from, way[past], p => cars.TrueForAll(c => c.DistanceTo(p) > 2.6) && !own(p), 20, 0);
        if (round.Count > 1) way = [Here, .. round, .. way.Skip(past + 1)];
        else if (round.Count == 0) GD.Print($"{Log} no way round the parked cars to {Site.ToGeo(way[past])}");
        List<Func<Vector3>> points = [.. way.Skip(1).Select(p => (Func<Vector3>)(() => World(p))), () => _building.ToGlobal(AirportTerminals.At3(Plan, _door.Level, _door.At - _door.Out * 1.5f))];
        if (await OnFoot(part, points, "j4_fingerpost") is { } why) return why;
        await Picture("j5_hall");
        return AirportTerminals.Inside(Me!.GlobalPosition) ? null : "not in the hall";
    }

    private Task InTheHall() => Put(_door.Level, _door.At - _door.Out * 1.5f);
}
