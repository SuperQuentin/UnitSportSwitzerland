using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Journey;

/// <summary>
/// <c>--journeyhouse</c> (#3398): the parking houses of the airport alone. In a car from the street to the top floor, into a bay, out of it
/// and down to the street again; then on foot in at the gate and up the stairs. <c>--journeyhouse ID</c>: that one only.
/// <c>--journeydoor</c>: only in from the street and out again, for all of an airport's in a few minutes.
/// </summary>
public partial class AirportJourneyProbe
{
    /// <summary>In a house, m/s; how tightly it is driven round a corner, metres.</summary>
    private const float Slow = 3.2f, Bend = 4.1f;

    private readonly record struct On(SitePoint At, double Up);

    private SiteParkHouse _house = null!;
    private SiteCarPark _housePark = null!;

    private Vector3 World(On p, float over = 0) => Me!.Origin!.ToWorld(GlobalPos.FromEcef(Site.Frame().ToEcef(p.At.X, p.Up + over, -p.At.Y)));
    private On Where => Site.Frame().ToLocal(Me!.Global.ToEcef()) is var (x, y, z) ? new(new(x, -z), y) : default;

    private async Task Houses()
    {
        string only = CmdArgs.Value("--journeyhouse") is { } id && !id.StartsWith("--", StringComparison.Ordinal) ? id : "";
        var parks = Site.Landside.CarParks.FindAll(p => p.House != null && (only.Length == 0 || p.Id == only));
        Expect(parks.Count > 0, $"{Site.Code} has {parks.Count} parking houses {only}");
        foreach (var park in parks)
        {
            (_housePark, _house) = (park, park.House!);
            string name = park.Name.Length > 0 ? park.Name : park.Id;
            if (!await AtTheHouse()) continue;
            SayTheWayIn();
            if (CmdArgs.Has("--journeydoor"))
            {
                await Picture($"house_{park.Id.Replace('/', '_')}_door", from: (World(new On(_house.Street + (_house.Street - _house.Door) * 0.5, _house.StreetUp + 4)), World(new On(_house.Door, _house.Base))));
                await Part($"{name}: in from the street", part => Drive(part, [new(_house.Street, _house.StreetUp), new(_house.Door, _house.Base), new(_house.Inside, _house.Base)]), null);
                if (!await Seated(new On(_house.Inside, _house.Base), _house.Door)) continue;
                await Part($"{name}: out to the street", part => Drive(part, [new(_house.Inside, _house.Base), new(_house.Door, _house.Base), new(_house.Street, _house.StreetUp)]), null);
                continue;
            }
            await HousePictures();
            await Part($"{name}: up to floor {_house.Floors - 1}", UpTheHouse, null);
            if (_parts[^1].Why == null) await Part($"{name}: a bay, and down to the street", DownTheHouse, null);
            if (Me!.Ride != RideKind.OnFoot) { Me.RideControls = () => new RideInput(0, 0, 0, false, Handbrake: true); await Until(() => Me.RideSpeed < 0.3f, 10); Me.RideControls = null; Me.ExitVehicle(); await Until(() => Me.Ride == RideKind.OnFoot, 5); }
            await Part($"{name}: the stairs", UpTheStairs, null);
        }
    }

    private async Task<bool> AtTheHouse()
    {
        var h = _house;
        var start = new On(h.Street, h.StreetUp);
        Me!.DebugLaunch(World(start, 1.5f), Vector3.Zero);
        await Until(() => Me.Terrain?.TryGetSurface(Me.GlobalPosition, out _) == true, 120);
        await Seconds(8);   // (the floors, the cars)
        Me.DebugLaunch(World(start, 0.8f), Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 20);
        var hit = Under(World(new On(h.At(h.RampU - 3, h.RampV + 3), h.Up(h.Floors - 1)), 1));
        Expect(hit is { } y && Math.Abs(y - World(new On(h.At(h.RampU - 3, h.RampV + 3), h.Up(h.Floors - 1))).Y) < 0.3, "its top floor is there to stand on");
        return await Seated(start, h.Door) && hit != null;
    }

    /// <summary>In a car at a place, looking at another.</summary>
    private async Task<bool> Seated(On at, SitePoint to)
    {
        if (Me!.Ride != RideKind.OnFoot) { Me.RideControls = null; Me.ExitVehicle(); await Until(() => Me.Ride == RideKind.OnFoot, 5); }
        Me.DebugLaunch(World(at, 0.8f), Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 20);
        Face(World(new On(to, _house.Base)));
        bool rides = Me.SetRide((RideKind)CarCatalog.First) && await Until(() => Me.Vehicle is Car, 5);
        Expect(rides, $"in a car {(at.At == _house.Street ? "on the street before it" : "on its ground floor")}");
        if (rides) Face(World(new On(to, _house.Base)));
        return rides;
    }

    /// <summary>What lies under the way in, over the ground floor: from an aisle to the street's middle, each metre, its middle and where the wheels run.</summary>
    private void SayTheWayIn()
    {
        var h = _house;
        var way = (h.Street - h.Door) * (1 / Math.Max(0.1, h.Street.DistanceTo(h.Door)));
        double to = h.Street.DistanceTo(h.Door);
        GD.Print(F($"{Log} its way in from {h.In(h.Street)}, {h.StreetUp - h.Base:0.00} m over its floor, to {h.In(h.Door)} in the wall and {h.In(h.Inside)}"));
        string on = "";
        foreach (double side in new[] { -0.8, 0, 0.8 })
            GD.Print($"{Log} at {side.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} m beside it: " + string.Join(" ", Enumerable.Range(-4, (int)to + 5).Select(d =>
            {
                var p = h.Door + way * d + new SitePoint(-way.Y, way.X) * side;
                var hit = Me!.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(World(new On(p, h.Base), 2.2f), World(new On(p, h.Base), -3), uint.MaxValue, [Me.GetRid()]));
                if (hit.Count == 0) return "-";
                // (what it is, where that changes)
                string what = hit["collider"].As<Node>() is { } n ? $"{n.GetParent()?.Name}/{n.Name}" : "?";
                string said = what == on ? "" : $" [{what}]";
                on = what;
                return F($"{said}{((Vector3)hit["position"]).Y - World(new On(p, h.Base)).Y:0.00}");
            })));
    }

    private float? Under(Vector3 from)
    {
        var hit = Me!.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * 3));
        return hit.Count == 0 ? null : ((Vector3)hit["position"]).Y;
    }

    private async Task HousePictures()
    {
        var h = _house;
        var middle = SiteGeometry.Centroid(_housePark.Area.Outer);
        var outward = (h.Street - h.Door) * (1 / Math.Max(1, h.Street.DistanceTo(h.Door)));
        double mid = h.RampU + SiteParkHouse.RampLong / 2, lane = h.RampV - SiteParkHouse.Aisle / 2;
        string n = "house_" + _housePark.Id.Replace('/', '_');
        await Picture($"{n}_1_street", from: (World(new On(h.Door + outward * 26 + new SitePoint(-outward.Y, outward.X) * 12, h.Base + 5)), World(new On(h.Door - outward * 8, h.Up(1)))));
        await Picture($"{n}_2_above", from: (World(new On(middle + outward * 110 + new SitePoint(-outward.Y, outward.X) * 60, h.Up(h.Floors) + 55)), World(new On(middle, h.Up(1)))));
        await Picture($"{n}_3_floor", from: (World(new On(h.At(h.RampU - 5, lane), h.Up(1) + 1.6)), World(new On(h.At(mid, lane - 2), h.Up(1) + 1.1))));
        await Picture($"{n}_4_ramp", from: (World(new On(h.At(h.RampU - 6, h.RampV + 2), h.Up(1) + 1.6)), World(new On(h.At(mid, h.RampV + 3.5), h.Up(1) + 1.6))));
        await Picture($"{n}_5_top", from: (World(new On(h.At(h.RampU - 6, lane), h.Up(h.Floors - 1) + 2.2)), World(new On(h.At(mid + 20, lane), h.Up(h.Floors - 1) + 0.5))));
        await Picture($"{n}_6_stairs", from: (World(new On(h.At(h.StairU + 2.5, h.StairV + (h.StairUp ? 11 : -6)), h.Up(1) + 1.6)), World(new On(h.At(h.StairU + 1.5, h.StairV + 2.5), h.Up(1) + 1))));
    }

    // ---- by car ----------------------------------------------------------------------------------

    /// <summary>A quarter or half round from one point of the house to another that lies across, on one floor: (u, v), the first way run, + to the left.</summary>
    private void Round(List<On> way, double u, double v, double heading, double turn, double up)
    {
        var h = _house;
        double side = Math.Sign(turn);
        var c = new SitePoint(u - Math.Sin(heading) * Bend * side, v + Math.Cos(heading) * Bend * side);
        int n = (int)Math.Ceiling(Math.Abs(turn) / 0.2);
        for (int i = 0; i <= n; i++)
        {
            double a = heading + turn * i / n;
            way.Add(new(h.At(c.X + Math.Sin(a) * Bend * side, c.Y - Math.Cos(a) * Bend * side), up));
        }
    }

    /// <summary>Open floor of the ground floor for a body's middle, so far from what stands.</summary>
    private Func<SitePoint, bool> OpenFloor(double half)
    {
        var h = _house;
        var bays = h.Bays(0).Select(b => h.In(b.At)).ToList();
        return p =>
        {
            var q = h.In(p);
            if (SiteGeometry.NearestOnRing(_housePark.Area.Outer, p).Distance < half + 0.2 && Math.Min(p.DistanceTo(h.Door), p.DistanceTo(h.Gate)) > 1.2) return false;
            if (q.X > h.RampU - half && q.X < h.RampU + SiteParkHouse.RampLong + half && q.Y > h.RampV - half && q.Y < h.RampV + SiteParkHouse.RampWide + half) return false;
            if (q.X > h.StairU - half && q.X < h.StairU + SiteParkHouse.StairWide + half && q.Y > h.StairV - half && q.Y < h.StairV + SiteParkHouse.StairDeep + half) return false;
            if (h.Columns.Exists(c => c.DistanceTo(p) < half + 0.35) || h.Towers.Exists(t => SiteGeometry.InRing(t.Outer, p) || SiteGeometry.NearestOnRing(t.Outer, p).Distance < half)) return false;
            return !bays.Exists(b => Math.Abs(b.X - q.X) < ParkingBay.StandardWidth / 2 + half - 0.2 && Math.Abs(b.Y - q.Y) < ParkingBay.StandardDepth / 2 + half - 0.2);
        };
    }

    /// <summary>The lines beside the ramp, from <see cref="SiteParkHouse.RampV"/>: on it as far from the aisle as a car can be, and in the aisle so that one bend joins them.</summary>
    private const double OnRamp = SiteParkHouse.RampWide - 1.9, InLane = OnRamp - 2 * Bend;

    /// <summary>Whether the way in comes to the ramp from before its foot, not along the aisle beside it.</summary>
    private bool ComesBefore => _house.In(_house.Inside).X < _house.RampU - 1;

    private List<On> WayUp()
    {
        var h = _house;
        double foot = h.RampU, head = h.RampU + SiteParkHouse.RampLong, ramp = h.RampV + OnRamp, lane = h.RampV + InLane;
        List<On> way = [new(h.Street, h.StreetUp), new(h.Door, h.Base), new(h.Inside, h.Base)];
        // (who comes along the aisle turns round into the ramp; who comes from before its foot drives straight up)
        bool before = ComesBefore;
        way.AddRange(LotWay.Find(h.Inside, before ? h.At(foot - 4, ramp) : h.At(foot + 5, lane), OpenFloor(1.2), 40).Skip(1).Select(p => new On(p, h.Base)));
        for (int k = 0; k + 1 < h.Floors; k++)
        {
            if (k > 0 || !before) Round(way, foot, lane, Math.PI, -Math.PI, h.Up(k));
            for (double s = 2; s < SiteParkHouse.RampLong; s += 2) way.Add(new(h.At(foot + s, ramp), h.Up(k) + SiteParkHouse.Rise(s)));
            Round(way, head, ramp, 0, -Math.PI, h.Up(k + 1));
        }
        return way;
    }

    private List<On> WayDown()
    {
        var h = _house;
        double foot = h.RampU, head = h.RampU + SiteParkHouse.RampLong, ramp = h.RampV + OnRamp, lane = h.RampV + InLane;
        var way = new List<On> { Where with { Up = h.Up(h.Floors - 1) } };
        for (int k = h.Floors - 2; k >= 0; k--)
        {
            Round(way, head, lane, 0, Math.PI, h.Up(k + 1));
            for (double s = SiteParkHouse.RampLong - 2; s > 0; s -= 2) way.Add(new(h.At(foot + s, ramp), h.Up(k) + SiteParkHouse.Rise(s)));
            if (k > 0 || !ComesBefore) Round(way, foot, ramp, Math.PI, Math.PI, h.Up(k));
        }
        way.AddRange(LotWay.Find(ComesBefore ? h.At(foot - 4, ramp) : h.At(foot + 2, lane), h.Inside, OpenFloor(1.2), 40).Skip(1).Select(p => new On(p, h.Base)));
        way.AddRange([new(h.Inside, h.Base), new(h.Door, h.Base), new(h.Street, h.StreetUp)]);
        return way;
    }

    /// <summary>Along a line that crosses itself on other floors; null when at its end, else where it stands.</summary>
    private async Task<string?> Drive(JourneyPart part, List<On> way, string? picture = null, int pictureAt = 0)
    {
        // evenly, so that where it is on it is a number
        var line = new List<On> { way[0] };
        for (int i = 1; i < way.Count; i++)
        {
            var (a, b) = (line[^1], way[i]);
            int n = Math.Max(1, (int)Math.Round(a.At.DistanceTo(b.At) / 0.5));
            for (int k = 1; k <= n; k++) line.Add(new(a.At + (b.At - a.At) * ((double)k / n), a.Up + (b.Up - a.Up) * k / n));
        }
        int at = 0, best = 0, backed = 0;
        double since = GameClock.Now, back = 0, off = 0, high = 0;
        Me!.RideControls = () =>
        {
            var here = Where;
            for (int i = at; i <= Math.Min(at + 6, line.Count - 1); i++) if (line[i].At.DistanceTo(here.At) < line[at].At.DistanceTo(here.At)) at = i;
            off = Math.Max(off, line[at].At.DistanceTo(here.At));
            high = Math.Max(high, Math.Abs(here.Up - line[at].Up));
            var to = (World(line[Math.Min(line.Count - 1, at + 7)]) - Me.GlobalPosition) with { Y = 0 };
            var ahead = (-Me.GlobalBasis.Z with { Y = 0 }).Normalized();
            float turn = ahead.SignedAngleTo(to, Vector3.Up), v = Me.RideSpeed;   // + it is to the left
            double now = GameClock.Now;
            if (at > best) (best, since) = (at, now);
            else if (now - since > 5) { (back, since) = (now + 1.5, now + 1.5); backed++; GD.Print(F($"{Log} against {Against()} at {_house.In(here.At)}, its line at {_house.In(line[at].At)}, {here.Up - _house.Base:0.0} m up, {at / 2} m on")); }
            if (now < back) return new RideInput(0, 0.5f, Math.Clamp(turn * 1.6f, -1, 1), false);
            float want = at >= line.Count - 5 ? 0 : Mathf.Lerp(Slow, 1.8f, Math.Min(1, Math.Abs(turn) / 0.8f));
            return new RideInput(v < want ? Math.Clamp((want - v) * 0.6f + 0.2f, 0, 1) : 0, v > want + 0.4f ? Math.Clamp((v - want) * 0.4f, 0.1f, 1) : 0, Math.Clamp(-turn * 2f, -1, 1), false);
        };
        await Timed(part, async () =>
        {
            if (picture != null) { await Until(() => at / 2 >= pictureAt || backed > 5, 300); await Look(part, picture); }
            await Until(() => at >= line.Count - 5 || backed > 5, 900);
        });
        part.Metres += at / 2.0;
        part.Notes.Add(F($"at most {off:0.0} m off the line, {high:0.0} m over or under it, backed out {backed} times"));
        GD.Print($"{Log} {part.Notes[^1]}");
        if (at < line.Count - 5) return F($"stands at {_house.In(Where.At)}, {Where.Up - _house.Base:0.0} m up, {(line.Count - at) / 2} m before the end, against {Against()}");
        return high > 1.2 ? F($"left its floor by {high:0.0} m") : backed > 0 ? $"had to back out {backed} times" : null;
    }

    private Task<string?> UpTheHouse(JourneyPart part) => Drive(part, WayUp(), "house_on_the_ramp", (int)(_house.Street.DistanceTo(_house.Inside) + SiteParkHouse.RampLong));

    private async Task<string?> DownTheHouse(JourneyPart part)
    {
        // into a bay with nobody beside it, along the aisle at the ramp
        var h = _house;
        double top = h.Up(h.Floors - 1), lane = h.RampV + InLane, row = h.RampV - SiteParkHouse.Aisle - ParkingBay.StandardDepth / 2;
        var cars = DormantVehicles.Instance?.Slots().Where(s => !DormantVehicles.Instance.IsAwake(s)).Select(s => Me!.Origin!.ToWorld(DormantVehicles.PlaceOf(s))).ToList() ?? [];
        int Near(SitePoint p) => cars.Count(c => c.DistanceTo(World(new On(p, top))) < ParkingBay.StandardWidth * 1.4f);
        var bays = h.Bays(h.Floors - 1).Where(b => h.In(b.At) is var q && Math.Abs(q.Y - row) < 0.1 && q.X > h.RampU - 2 && q.X < h.RampU + SiteParkHouse.RampLong - Bend).Select(b => b.At).ToList();
        GD.Print($"{Log} {cars.Count(c => Math.Abs(c.Y - World(new On(h.Door, top)).Y) < 1 && c.DistanceTo(Me!.GlobalPosition) < 250)} cars parked on the top floor");
        if (bays.Count == 0) return "no bay beside the ramp";
        var bay = h.In(bays.OrderBy(Near).ThenBy(b => b.DistanceTo(h.At(h.RampU + 8, row))).First());
        // (the way up ended at the ramp's head, looking back along the aisle)
        List<On> way = [Where with { Up = top }];
        Round(way, bay.X + Bend, Math.Min(lane + 1.4, h.RampV - 1.4), Math.PI, Math.PI / 2, top);
        way.Add(new(h.At(bay.X, bay.Y - 0.5), top));
        if (await Drive(part, way) is { } why) return "into the bay: " + why;
        Me!.RideControls = () => new RideInput(0, 0, 0, false, Handbrake: true);
        await Until(() => Me.RideSpeed < 0.3f, 10);
        await Picture("house_in_a_bay");
        double from = GameClock.Now;
        Me.RideControls = () =>
        {
            // backwards, straight and then round, until it looks along the aisle the other way
            var q = h.In(Where.At);
            return new RideInput(0, 0.45f, q.Y < bay.Y + 2.2 ? 0 : 1, false);
        };
        float Along() => (-Me.GlobalBasis.Z).AngleTo(World(new On(h.At(1, 0), top)) - World(new On(h.At(0, 0), top)));
        bool round = await Until(() => Along() < 0.3f, 25);
        Me.RideControls = () => new RideInput(0, 0, 0, false, Handbrake: true);
        await Until(() => Me.RideSpeed < 0.3f, 10);
        part.Seconds += GameClock.Now - from;
        if (!round) return F($"cannot back out of the bay: {Mathf.RadToDeg(Along()):0}° to go, against {Against()}");
        return await Drive(part, WayDown());
    }

    // ---- on foot ---------------------------------------------------------------------------------

    private async Task<string?> UpTheStairs(JourneyPart part)
    {
        var h = _house;
        Me!.DebugLaunch(World(new On(h.Gate + h.GateOut * (h.GateLong + 1), h.Base), 1), Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 20);
        await Picture("house_gate");
        // (a flight takes the half with less u, the landing beside it the other)
        double way = h.StairUp ? -1 : 1, front = h.StairV + (h.StairUp ? SiteParkHouse.StairDeep : 0);
        SitePoint S(double u, double s) => h.At(h.StairU + u, front + way * s);
        var foot = S(1.3, -1);
        List<Func<Vector3>> points = [() => World(new On(h.Gate + h.GateOut * 0.3, h.Base)), () => World(new On(h.Gate - h.GateOut * 1.2, h.Base))];
        // (its cells are a metre: a place that near to the flight may be in one that is not free)
        foreach (var p in LotWay.Find(h.Gate - h.GateOut * 1.2, S(1.3, -2.2), OpenFloor(0.5), 40).Skip(1)) points.Add(() => World(new On(p, h.Base)));
        if (points.Count > 2) points.Add(() => World(new On(foot, h.Base)));
        if (points.Count == 2) return "no way from the gate to the stairs";
        for (int k = 0; k + 1 < h.Floors; k++)
        {
            foreach (var p in new[] { S(1.3, 4.6), S(3.7, 4.6), S(3.7, -1), foot })
            {
                double up = h.Up(k + 1);
                points.Add(() => World(new On(p, up)));
            }
        }
        if (await OnFoot(part, points, "house_stairs") is { } why) return why;
        return Math.Abs(Where.Up - h.Up(h.Floors - 1)) < 0.5 ? null : F($"stands {Where.Up - h.Base:0.0} m up, the top is at {h.Up(h.Floors - 1) - h.Base:0.0}");
    }
}
