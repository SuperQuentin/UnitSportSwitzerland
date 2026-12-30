using System.Globalization;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World;

namespace UnitSport.Airports.Landside;

/// <summary>
/// <c>--landside A|B|SOLO|LOOK</c> with <c>--chunks fixture:airport</c> (#2633; online driven by <c>tools/landsidenetcheck.sh</c>):
/// from the car park to the check-in hall.
/// <list type="bullet">
/// <item>A (and SOLO) walks the marked way from the furthest car park to the door and into the hall, on its own feet, through every collision;</item>
/// <item>B stands at the kerb and watches: A comes along the way it worked out itself, and one of the server's bots does too;</item>
/// <item><c>--landsideterminal ID</c> takes another main terminal than the first, <c>--landsidefrom P2,Bus,Station</c> walks from those places one after the other (SOLO);</item>
/// <item>LOOK (windowed, offline, <c>--landsideshots DIR</c>): pictures of the walk, its posts and the kerb, and of the road signs, with <c>--landsidenight HOUR</c> each of them at that hour too;</item>
/// <item>SOLO and LOOK with <c>--landsideitems walk:way/1:P1,drive:way/1,look:way/1:P1:bridge+kerb,signs:way/1</c> do these one after the other, each with
/// its own time and result (#2999): walk from a place, drive a car the last of the ways in, the pictures whose names begin so, the road signs; under:way/1
/// takes pictures of the buildings a way in runs under (#3056), from the lane and from the side; upper:way/1 walks in from the street on the deck (#3177);</item>
/// <item>A and B with <c>--landsideupper way/1</c>: A does that and B, on the deck, sees it (<c>tools/upperdoornetcheck.sh</c>).</item>
/// </list>
/// </summary>
public partial class LandsideNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--landside");

    public LandsideNetProbe(ItemController items) : base(items, "landside", "LS") { }
    public LandsideNetProbe() : this(null!) { }

    private bool Solo => _role is "SOLO" or "LOOK";

    /// <summary>The player, kept while the pictures' own camera is the current one.</summary>
    private Player.FootPlayer? _body;
    protected override Player.FootPlayer? Me => _body ?? base.Me;

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (Solo ? !await OnFoot() : !await Joined(150)) { if (Solo) Expect(false, "a player on the ground"); await Finish(0); return; }
        bool known = await Until(() => AirportTerminals.Known.Any(p => p.Input.Role == TerminalRole.Main), 60);
        Expect(known, "the airport's network has a terminal with a street");
        if (!known) { await Finish(0); return; }
        if (Solo && CmdArgs.Value("--landsideitems") is { } items)
            foreach (string item in items.Split(',')) await Item(item.Split(':'));
        else if (CmdArgs.Value("--landsideupper") is { } upper)
        {
            if (await At(upper) is not var (at, hall, _)) { }
            else if (_role == "B") await SeenUp(hall);
            else { await Upper(at, hall); Say("back"); }
        }
        else if (await At(CmdArgs.Value("--landsideterminal") ?? "") is var (place, building, ready))
        {
            var walks = ready.Plan.Walks;
            var walk = walks.Walks.FirstOrDefault(w => walks.Places[w.Place].Kind == AccessPlaceKind.CarPark);
            Expect(walk != null, "one of them comes from a car park");
            if (walk == null) { }
            else if (_role == "SOLO" && CmdArgs.Value("--landsidefrom") is { } from)
                foreach (string name in from.Split(',')) await From(place, building, ready, name);
            else if (_role == "LOOK") { await Look(place, ready, walk, ""); await Signs(place); }
            else if (_role == "B") await Watch(place, ready.Way(walk));
            else await Walk(place, building, walks.Places[walk.Place].Label, ready.Way(walk));
        }
        await Finish(3);
    }

    /// <summary>When the item at work has had its time: every wait of it ends there.</summary>
    private double _itemEnds = double.MaxValue;

    private new async Task<bool> Until(Func<bool> condition, double seconds)
    {
        bool late = false;
        bool met = await base.Until(() => (late = GameClock.Now > _itemEnds) || condition(), seconds);
        return late ? throw new TimeoutException("its time is up") : met;
    }

    private new async Task Seconds(double s) => await Until(() => false, s);

    /// <summary>One thing to look at, alone: a fault or a hang in it costs this one, and its result is printed at once.</summary>
    /// <param name="item">What, the terminal's id, and which: walk (a place's label), drive, look (a place's label, the views' names with + between), signs.</param>
    private async Task Item(string[] item)
    {
        string what = string.Join(" ", item);
        string Arg(int i) => i < item.Length ? item[i] : "";
        double began = GameClock.Now;
        _itemEnds = began + (item[0] == "drive" ? 720 : 420);
        try
        {
            if (await At(Arg(1)) is not var (place, building, ready)) return;
            switch (item[0])
            {
                case "walk": await From(place, building, ready, Arg(2)); break;
                case "drive": await Roads(place, ready.Plan); break;
                case "look": if (Named(ready, Arg(2)) is { } walk) await Look(place, ready, walk, Arg(3)); else Expect(false, $"a way from {Arg(2)}"); break;
                case "signs": await Signs(place); break;
                case "under": await Under(place); break;
                case "deck": await Across(place); break;
                case "court": await Court(place); break;
                case "upper": await Upper(place, building); break;
                default: Expect(false, $"{item[0]} is an item"); break;
            }
        }
        catch (Exception e) { Expect(false, $"{what}: {e.GetType().Name}, {e.Message} {(e is TimeoutException ? "" : e.StackTrace)}"); }
        finally
        {
            _itemEnds = double.MaxValue;
            if (_body is { } me)
            {
                me.WalkControls = null;
                me.RideControls = null;
                if (me.Vehicle is Player.Car) me.SetRide(Player.RideKind.OnFoot);
            }
            else if (Me is { } on) { on.WalkControls = null; on.RideControls = null; if (on.Vehicle is Player.Car) on.SetRide(Player.RideKind.OnFoot); }
            Away();
        }
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log} item {what}: {GameClock.Now - began:F0} s"));
    }

    private static AccessWalk? Named(LandsideReady ready, string name)
    {
        var walks = ready.Plan.Walks;
        return walks.Walks.FirstOrDefault(w => walks.Places[w.Place] is var p && (p.Label.Length > 0 ? p.Label : p.Kind.ToString()) == name || $"{walks.Places[w.Place].Kind} {walks.Places[w.Place].Label}" == name);
    }

    private async Task From(TerminalPlace place, TerminalBuilding building, LandsideReady ready, string name)
    {
        var named = Named(ready, name);
        Expect(named != null, $"a way from {name}");
        if (named != null) await Walk(place, building, name, ready.Way(named));
    }

    /// <summary>
    /// On foot over every street carried over a lowered lane near the terminal (#3112): from the ground onto it, to its other end, and against
    /// both its railings over the lane; two pictures.
    /// </summary>
    private async Task Across(TerminalPlace place)
    {
        string dir = Path.Combine(CmdArgs.Value("--landsideshots", notFlag: true) ?? "test_output/landside", place.Terminal.Id.Replace('/', '-'));
        Directory.CreateDirectory(dir);
        int n = 0;
        foreach (var d in place.Site.Landside.Decks)
        {
            var all = d.Pieces.SelectMany(p => new[] { place.In(p.From), place.In(p.To) }).Concat(d.Line.Select(place.In)).ToList();
            var (over, on) = (place.In(d.Line[1]), (place.In(d.Line[^1]) - place.In(d.Line[0])).Normalized());
            var line = all.OrderBy(q => (q - over).Dot(on)).ToList();
            var (from, to) = (line[0] - on * 2, line[^1] + on * 2);
            float top = Local(place, Me!.Origin!.ToWorld(GlobalPos.FromEcef(place.Site.Frame().ToEcef(d.Line[1].X, d.Up[1], -d.Line[1].Y)))).Y;
            line = [from, .. line.Where((q, i) => i == 0 || q.DistanceTo(line[i - 1]) > 0.5f), to];
            Me.DebugLaunch(World(place, from, top + 1), Vector3.Zero);
            await Seconds(3);
            await Until(() => Me is { } me && me.IsOnFloor(), 30);
            int leg = 1;
            float least = float.MaxValue;
            Me.WalkControls = () =>
            {
                if (leg >= line.Count) return (Vector3.Zero, false);
                var way = World(place, line[leg]) - Me.GlobalPosition;
                way.Y = 0;
                if (way.Length() < 0.4f) leg++;
                least = Math.Min(least, Local(place, Me.GlobalPosition).Y);
                return (way.Normalized(), false);
            };
            await Until(() => leg >= line.Count, 90);
            Me.WalkControls = null;
            Expect(leg >= line.Count && least > top - 1.5f, string.Create(CultureInfo.InvariantCulture, $"walked over the lane by its deck, point {leg} of {line.Count}, never lower than {least - top:F2} m to its middle, at {Local(place, Me.GlobalPosition)}"));
            foreach (int side in new[] { -1, 1 })
            {
                Me.DebugLaunch(World(place, over, top + 0.6f), Vector3.Zero);
                await Until(() => Me is { } me && me.IsOnFloor(), 10);
                var aside = AirportTerminals.Instance!.Transform(place).Basis * (new Vector3(-on.Y, 0, on.X) * side);
                Me.WalkControls = () => (aside, true);
                await Seconds(4);
                Me.WalkControls = null;
                var at = Local(place, Me.GlobalPosition);
                Expect(at.Y > top - 0.5f, string.Create(CultureInfo.InvariantCulture, $"its railing holds who runs at it, {new Vector2(at.X, at.Z).DistanceTo(over):F1} m from the middle, {at.Y - top:F2} m up"));
            }
            var camera = _camera?.Own ?? Camera();
            var beside = on.Orthogonal();
            await Picture($"deck{n}_lane", World(place, over + beside * 18, Ground(place, over + beside * 18) + 1.7f), World(place, over, top - 2));
            await Picture($"deck{n++}_street", World(place, line[1] - on * 3, top + 2.5f), World(place, over, top));

            async Task Picture(string name, Vector3 eye, Vector3 target)
            {
                Me!.DebugLaunch(eye + (eye - target).Normalized() * 6 + Vector3.Up, Vector3.Zero);
                await Seconds(3);
                await Until(() => AirportLandside.Instance!.Settled(camera.GlobalPosition), 40);
                camera.LookAtFromPosition(eye, target);
                await Seconds(2);
                GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
                GD.Print($"{Log} wrote {name}.png");
            }
        }
        Expect(n > 0, $"{n} streets over a lane");
    }

    /// <summary>
    /// The covered forecourts (#3192): on foot along the upper street and along a street below it, against the parapets, and pictures from both
    /// levels, from inside the terminal and from above.
    /// </summary>
    private async Task Court(TerminalPlace place)
    {
        string dir = Path.Combine(CmdArgs.Value("--landsideshots", notFlag: true) ?? "test_output/landside", place.Terminal.Id.Replace('/', '-'));
        Directory.CreateDirectory(dir);
        var site = place.Site;
        Expect(site.Landside.Forecourts.Count > 0, $"{site.Landside.Forecourts.Count} covered forecourts");
        foreach (var (court, n) in site.Landside.Forecourts.Select((c, i) => (c, i)))
        {
            var shape = ForecourtLeaves.ShapeOf(site, court);
            if (shape.Deck.Count == 0) continue;
            float Up(SitePoint p, double up) => Local(place, Me!.Origin!.ToWorld(GlobalPos.FromEcef(site.Frame().ToEcef(p.X, up, -p.Y)))).Y;
            // the longest stretch of each level's streets under the deck or on it, the one through the solid first
            List<SitePoint> Longest(List<SiteLane> of)
            {
                var best = new List<SitePoint>();
                double most = -1;
                foreach (var l in of)
                {
                    var on = Forecourts.Points(l.Line, l.Up).Select(q => q.At).Where(q => shape.OnDeck(q) && !double.IsNaN(shape.Low(q))).ToList();
                    double score = on.Count - (on.Count == 0 ? 0 : on.Min(q => q.DistanceTo(court.At)) * 2);
                    if (on.Count > 8 && (best.Count == 0 || score > most)) (best, most) = (on, score);
                }
                return best.Take(50).ToList();
            }
            var (high, low) = (Longest(court.Upper), Longest(court.Lower));
            foreach (var (name, line, level) in new[] { ("upper", high, (Func<SitePoint, double>)(p => shape.High(p) + ForecourtShape.Over)), ("lower", low, shape.Low) })
            {
                Expect(line.Count > 8, $"a {name} street of {line.Count * 2} m on the forecourt");
                if (line.Count <= 8) continue;
                Me!.DebugLaunch(World(place, place.In(line[0]), Up(line[0], level(line[0])) + 1), Vector3.Zero);
                // the ground is solid before the buildings are, and the deck is one: only then onto it
                double asked = GameClock.Now;
                bool solid = await Until(() => Solid(World(place, place.In(line[0]), Up(line[0], level(line[0])))), 60);
                Expect(solid, string.Create(CultureInfo.InvariantCulture, $"the {name} street is solid {GameClock.Now - asked:F1} s after somebody came there"));
                Me!.DebugLaunch(World(place, place.In(line[0]), Up(line[0], level(line[0])) + 1), Vector3.Zero);
                await Seconds(1);
                await Until(() => Me is { } me && me.IsOnFloor(), 30);
                int leg = 1;
                float off = 0;
                Me.WalkControls = () =>
                {
                    if (leg >= line.Count) return (Vector3.Zero, false);
                    var way = World(place, place.In(line[leg])) - Me.GlobalPosition;
                    way.Y = 0;
                    if (way.Length() < 0.5f) leg++;
                    off = Math.Max(off, Math.Abs(Local(place, Me.GlobalPosition).Y - Up(line[leg - 1], level(line[leg - 1]))));
                    return (way.Normalized(), false);
                };
                await Until(() => leg >= line.Count, 100);
                Me.WalkControls = null;
                Expect(leg >= line.Count && off < 1.2f, string.Create(CultureInfo.InvariantCulture, $"walked the {name} street, point {leg} of {line.Count}, never more than {off:F2} m off its height, at {Local(place, Me.GlobalPosition)}"));
            }
            // against a parapet, over a drop: the ones nearest to the solid and farthest from it
            var rails = shape.Parapets.Where(r => !double.IsNaN(shape.Low(new(r.At.X - r.Out.X * 2, -(r.At.Y - r.Out.Y * 2))))).OrderBy(r => new SitePoint(r.At.X, -r.At.Y).DistanceTo(court.At)).ToList();
            foreach (var r in rails.Count == 0 ? [] : new[] { rails[0], rails[rails.Count / 2], rails[^1] })
            {
                var (at, back) = (new SitePoint(r.At.X, -r.At.Y), new SitePoint(r.At.X - r.Out.X * 3, -(r.At.Y - r.Out.Y * 3)));
                float top = Up(back, shape.High(back) + ForecourtShape.Over);
                var to = place.In(at);
                Me!.DebugLaunch(World(place, place.In(back), top + 0.6f), Vector3.Zero);
                Expect(await Until(() => Solid(World(place, place.In(back), top)), 60), string.Create(CultureInfo.InvariantCulture, $"the deck at {back.X:F0},{back.Y:F0} is solid"));
                Me!.DebugLaunch(World(place, place.In(back), top + 0.6f), Vector3.Zero);
                await Seconds(0.5);
                await Until(() => Me is { } me && me.IsOnFloor(), 10);
                Me.WalkControls = () => { var way = World(place, to + (to - place.In(back)) * 3) - Me.GlobalPosition; way.Y = 0; return (way.Normalized(), true); };
                await Seconds(4);
                Me.WalkControls = null;
                float now = Local(place, Me.GlobalPosition).Y;
                Expect(now > top - 0.6f, string.Create(CultureInfo.InvariantCulture, $"the parapet at {at.X:F0},{at.Y:F0} holds who runs at it, {now - top:F2} m to the deck, {Local(place, Me.GlobalPosition).DistanceTo(new Vector3(to.X, now, to.Y)):F1} m from it"));
            }
            var camera = _camera?.Own ?? Camera();
            if (high.Count > 8)
            {
                await Along("upper", high, p => shape.High(p) + ForecourtShape.Over);
                // out of the hall: from inside the wall nearest to the upper street, at its height
                var mid = high.MinBy(p => SiteGeometry.NearestOnRing(place.Terminal.Outline.Outer, p).Distance);
                var wall = SiteGeometry.NearestOnRing(place.Terminal.Outline.Outer, mid).At;
                var out1 = (mid - wall) * (1 / Math.Max(0.1, mid.DistanceTo(wall)));
                double floor = shape.High(mid);
                await Picture($"court{n}_hall", At(wall - out1 * 7, floor + 1.7), At(court.At, floor + 1));
                await Picture($"court{n}_door", At(wall + out1 * 1.5, floor + 1.7), At(court.At, floor + 1));
                await Picture($"court{n}_above", At(court.At + out1 * 55, floor + 38), At(court.At, floor));
                await Picture($"court{n}_above2", At(wall + out1 * 4 + (court.At - wall) * 2.2, floor + 16), At(court.At, floor));
            }
            if (low.Count > 8) await Along("lower", low, shape.Low);

            Vector3 At(SitePoint p, double up) => World(place, place.In(p), Up(p, up));

            // something to stand on within half a metre of a height
            bool Solid(Vector3 at)
            {
                var ray = PhysicsRayQueryParameters3D.Create(at + Vector3.Up * 0.5f, at + Vector3.Down * 0.5f);
                if (Me is { } me) ray.Exclude = [me.GetRid()];
                return GetViewport().World3D.DirectSpaceState.IntersectRay(ray).Count > 0;
            }

            async Task Along(string name, List<SitePoint> line, Func<SitePoint, double> level)
            {
                foreach (var (from, to, k) in new[] { (0, line.Count / 2, 0), (line.Count - 1, line.Count / 2, 1), (line.Count / 2, 0, 2) })
                    await Picture($"court{n}_{name}{k}", At(line[from], level(line[from]) + 1.75), At(line[to], level(line[to]) + 1.6));
            }

            async Task Picture(string name, Vector3 eye, Vector3 target)
            {
                Me!.DebugLaunch(eye + (eye - target).Normalized() * 4 + Vector3.Up, Vector3.Zero);
                await Seconds(3);
                await Until(() => AirportLandside.Instance!.Settled(camera.GlobalPosition), 40);
                camera.LookAtFromPosition(eye, target);
                await Seconds(2);
                GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
                GD.Print($"{Log} wrote {name}.png");
            }
        }
    }

    /// <summary>Goes to a terminal, and waits until it stands and its street side is planned; null where that does not come.</summary>
    private async Task<(TerminalPlace, TerminalBuilding, LandsideReady)?> At(string id)
    {
        var place = AirportTerminals.Known.Where(p => p.Input.Role == TerminalRole.Main).OrderBy(p => p.Terminal.Id == id ? 0 : 1).First();
        var kerb = place.Input.Kerb ?? new Vector2(0, place.Outline.Min.Y - 12);
        Me!.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(kerb.X, 3, kerb.Y))), Vector3.Zero);
        TerminalBuilding? building = null;
        LandsideReady? ready = null;
        bool planned = await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out building) == true
            && (ready = LandsideStore.Of(place, building!.Shape.Plan)) != null, 150);
        Expect(planned, $"{place.Key} stands and its street side is planned");
        if (!planned) return null;
        var walks = ready!.Plan.Walks;
        GD.Print($"{Log} ways {ready.Plan.Fingerprint():x16}");
        Expect(walks.Walks.Count > 0 && walks.Notes.Count == 0, $"every car park and stop has its way ({walks.Walks.Count} of {walks.Places.Count}) {string.Join("; ", walks.Notes)}");
        return (place, building!, ready);
    }

    /// <summary>The last of each way in by road, once each, driven in a car to the kerb: a wall and a cliff stood across the lane at Geneva.</summary>
    private async Task Roads(TerminalPlace place, LandsidePlan plan)
    {
        bool planned = await Until(() => AirportLandside.Instance!.RoadWays(place.Site) != null, 240);
        Expect(planned, "the ways in by road are planned");
        if (!planned) return;
        const double last = 250;
        var had = new List<GlobalPos>();
        foreach (var way in AirportLandside.Instance!.RoadWays(place.Site)!)
        {
            // (the last of it, and only where no other had the same)
            int first = way.Count - 1;
            for (double far = 0; first > 0 && far < last; first--) far += way[first].DistanceTo(way[first - 1]);
            if (had.Any(h => h.DistanceTo(way[first]) < 30)) continue;
            had.Add(way[first]);
            var line = way.Skip(first).ToList();
            Vector3 W(int i) => OnGround(place, Me!.Origin!.ToWorld(line[i]));
            if (!await InCar(W(0), W(1))) { Expect(false, $"into a car on the way in, at {Local(place, Me!.GlobalPosition)}, on the ground: {Me.IsOnFloor()}, the road at {Local(place, W(0))}"); continue; }
            double began = GameClock.Now;
            int stops = await Drive(place, W, line.Count, 6);
            Expect(stops == 0, string.Create(CultureInfo.InvariantCulture, $"drove a car the last {last:F0} m to the kerb in {GameClock.Now - began:F0} s, stopped {stops} times, at {Local(place, Me!.GlobalPosition)} of the terminal"));
            Me!.SetRide(Player.RideKind.OnFoot);
            await Seconds(1);
        }
        await BridgeEnd(place, plan);
    }

    /// <summary>Slowly from the ground onto a lane's bridge: its end slopes into the ground (#2999). The nearest whose end is over the ground.</summary>
    private async Task BridgeEnd(TerminalPlace place, LandsidePlan plan)
    {
        var ends = new List<(List<Vector3> Way, float Far)>();
        foreach (var d in plan.Decks)
        {
            if (!d.Shared || SiteGeometry.Length(d.Line) < 15) continue;
            foreach (bool first in new[] { true, false })
            {
                if ((first ? d.DropFrom : d.DropTo) is < 0.1 or > 0.5) continue;
                var line = first ? d.Line.ToList() : d.Line.Reverse().ToList();
                var on = AccessWalks.Along(line, 14).At;
                // along the street that leads there: straight behind the bridge may be the bank beside it (#3084)
                var before = AccessRoad.Onto(plan.Roads, line) ?? [line[0] + SitePoint.Dir(line[1].HeadingTo(line[0])) * 9];
                Vector3 W(SitePoint p) => World(place, place.In(p), (float)d.HeightAt(p));
                ends.Add(([.. before.Select(W), W(line[0]), W(on)], W(on).DistanceTo(Me!.GlobalPosition)));
            }
        }
        if (ends.Count == 0) { GD.Print($"{Log} no lane's bridge to drive onto"); return; }
        var (way, _) = ends.MinBy(e => e.Far);
        if (!await InCar(way[0], way[1])) { Expect(false, $"into a car before a bridge's end, at {Local(place, Me!.GlobalPosition)}"); return; }
        int stops = await Drive(place, i => way[i], way.Count, 2.5f);
        Expect(stops == 0, $"drove a car slowly onto a bridge by its end at {Local(place, way[^2])}, stopped {stops} times");
        Me!.SetRide(Player.RideKind.OnFoot);
    }

    /// <summary>A planned way has places and no heights: the point on the ground there, at the terminal's floor where that is not known yet.</summary>
    private Vector3 OnGround(TerminalPlace place, Vector3 at)
    {
        at = AirportTerminals.Instance!.Transform(place) * (Local(place, at) with { Y = 0 });
        return Me!.Terrain?.TryGetHeight(at, out float y) == true ? at with { Y = y } : at;
    }

    private static Vector3 Local(TerminalPlace place, Vector3 at) => AirportTerminals.Instance!.Transform(place).AffineInverse() * at;

    /// <summary>Into a car on the ground at a point, facing another; the world there may still have to be built.</summary>
    private async Task<bool> InCar(Vector3 at, Vector3 ahead)
    {
        var way = ahead - at;
        Me!.PlaceAt(at + Vector3.Up * 1.2f, Mathf.Atan2(-way.X, -way.Z));
        await Seconds(3);
        if (!await Until(() => Me is { } me && me.IsOnFloor(), 180)) return false;
        way = ahead - Me!.GlobalPosition;
        Me.PlaceAt(Me.GlobalPosition + Vector3.Up * 0.3f, Mathf.Atan2(-way.X, -way.Z));
        await Until(() => Me!.IsOnFloor(), 10);
        return Me!.SetRide(Player.CarCatalog.All[4].Kind);
    }

    /// <summary>
    /// Drives the car along points to the last; what stops it is said (the place, what it touches, how high it is ahead), and it goes on 10 m
    /// further, so that one run shows every obstacle. How often it was stopped.
    /// </summary>
    private async Task<int> Drive(TerminalPlace place, Func<int, Vector3> w, int count, float speed)
    {
        const int most = 8;
        int leg = 1, stops = 0;
        float nearest = float.MaxValue;
        double moved = GameClock.Now;
        float Flat(int i) => new Vector2(w(i).X - Me!.GlobalPosition.X, w(i).Z - Me.GlobalPosition.Z).Length();
        Me!.RideControls = () =>
        {
            while (leg < count && Flat(leg) < (leg == count - 1 ? 3 : 5)) { leg++; nearest = float.MaxValue; }
            if (leg >= count) return new Player.RideInput(0, 1, 0, false);
            if (Flat(leg) < nearest - 0.3f) (nearest, moved) = (Flat(leg), GameClock.Now);
            var to = Me!.GlobalTransform.Basis.Inverse() * (w(leg) - Me.GlobalPosition);
            float turn = Mathf.Atan2(to.X, -to.Z);
            float want = Math.Abs(turn) > 0.35f ? Math.Min(3, speed) : speed;
            return new Player.RideInput(Me.RideSpeed < want ? 0.6f : 0, Me.RideSpeed > want + 2 ? 0.5f : 0, Mathf.Clamp(turn * 2, -1, 1), false);
        };
        // (somebody else's car in the lane is waited for, a wall is not)
        bool Behind() => Enumerable.Range(0, Me!.GetSlideCollisionCount()).Any(i => Me.GetSlideCollision(i).GetCollider() is AnimatableBody3D or CharacterBody3D or RigidBody3D);
        while (true)
        {
            await Until(() => leg >= count || GameClock.Now - moved > (Behind() ? 60 : 12) || Me!.Vehicle is not Player.Car, 200);
            if (leg >= count) break;
            stops++;
            Stopped(place, w(leg), $"{leg} of {count}");
            if (stops >= most || Me!.Vehicle is not Player.Car) { GD.Print($"{Log}   given up, {(Me!.Vehicle is Player.Car ? "too many stops" : "out of the car")}"); stops = Math.Max(stops, 1); break; }
            // 10 m on along the way
            float gone = Flat(leg);
            var at = w(leg);
            if (gone > 10) at = Me.GlobalPosition.Lerp(at, 10 / gone);
            else while (gone < 10 && leg + 1 < count) { gone += w(leg + 1).DistanceTo(w(leg)); at = w(++leg); }
            var next = w(Math.Min(leg + (at == w(leg) ? 1 : 0), count - 1)) - at;
            if (next.LengthSquared() < 0.01f) next = at - Me.GlobalPosition;
            Me.PlaceAt(at + Vector3.Up * 0.8f, Mathf.Atan2(-next.X, -next.Z));
            (nearest, moved) = (float.MaxValue, GameClock.Now);
        }
        Me!.RideControls = null;
        return stops;
    }

    private void Stopped(TerminalPlace place, Vector3 to, string leg)
    {
        string N(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:F2}, {v.Y:F2}, {v.Z:F2})");
        GD.Print($"{Log}   the car stopped at {N(Local(place, Me!.GlobalPosition))} of the terminal, on the way to {N(Local(place, to))}, point {leg}");
        foreach (string on in Enumerable.Range(0, Me.GetSlideCollisionCount()).Select(i => Me.GetSlideCollision(i))
            .Select(c => $"{(c.GetCollider() as Node)?.GetPath()} at {N(Local(place, c.GetPosition()))}, normal {N(c.GetNormal())}").Distinct()) GD.Print($"{Log}   against {on}");
        var space = Me.GetWorld3D().DirectSpaceState;
        var fore = ((to - Me.GlobalPosition) with { Y = 0 }).Normalized();
        var tall = new List<string>();
        for (int m = 0; m <= 8; m++)
        {
            var from = Me.GlobalPosition + fore * m + Vector3.Up * 2;
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * 6, Me.CollisionMask, [Me.GetRid()]));
            tall.Add(hit.Count == 0 ? $"{m} m none" : string.Create(CultureInfo.InvariantCulture, $"{m} m {hit["position"].AsVector3().Y - Me.GlobalPosition.Y:F2} {(hit["collider"].AsGodotObject() as Node)?.Name}"));
        }
        GD.Print($"{Log}   heights ahead, over the car: {string.Join(", ", tall)}");
    }

    /// <summary>A course starts in the free camera: on foot, by the key.</summary>
    private async Task<bool> OnFoot()
    {
        for (int i = 0; i < 30; i++)
        {
            if (await Until(() => Me is { } me && me.IsOnFloor(), 4)) return true;
            if (Me != null) continue;
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
        }
        return false;
    }

    private static Vector3 World(TerminalPlace place, Vector2 p, float up = 0) => AirportTerminals.Instance!.Transform(place) * new Vector3(p.X, up, p.Y);

    private async Task Stand(TerminalPlace place, Vector2 at)
    {
        Me!.DebugLaunch(World(place, at, 1), Vector3.Zero);
        await Until(() => Me is { } me && me.IsOnFloor(), 30);
    }

    private async Task Walk(TerminalPlace place, TerminalBuilding building, string from, List<Vector2> line)
    {
        await Stand(place, line[0]);
        if (!Solo) await Heard("B", "watching", 120);
        Say("walking");
        int leg = 1;
        double began = GameClock.Now, moved = began;
        float nearest = float.MaxValue;
        Me!.WalkControls = () =>
        {
            if (leg >= line.Count) return (Vector3.Zero, false);
            var to = World(place, line[leg]) - Me.GlobalPosition;
            to.Y = 0;
            if (to.Length() < nearest - 0.2f) (nearest, moved) = (to.Length(), GameClock.Now);
            if (to.Length() < 0.4f) { leg++; nearest = float.MaxValue; }
            return (to.Normalized(), true);
        };
        await Until(() => leg >= line.Count || GameClock.Now - moved > 8, 400);
        Me.WalkControls = null;
        float length = 0;
        for (int i = 1; i < line.Count; i++) length += line[i].DistanceTo(line[i - 1]);
        Expect(leg >= line.Count, string.Create(CultureInfo.InvariantCulture, $"walked the marked way from {from} to the door: {length:F0} m in {GameClock.Now - began:F0} s (point {leg} of {line.Count})"));
        if (leg < line.Count)
        {
            var on = Enumerable.Range(0, Me.GetSlideCollisionCount()).Select(i => Me.GetSlideCollision(i)).Where(c => MathF.Abs(c.GetNormal().Y) < 0.7f).Select(c => c.GetCollider() is Node n ? $"{n.GetParent()?.Name}/{n.Name} at {c.GetPosition() - Me.GlobalPosition} from the feet, normal {c.GetNormal()}" : "?").Distinct();
            var here = AirportTerminals.Instance!.Transform(place).AffineInverse() * Me.GlobalPosition;
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log} stuck at {here} of the terminal, {Me.Global.Geodetic}, on the way to {line[leg]}, against {string.Join(", ", on)}"));
            // how high it is: what a planner that knows only heights would have to go by
            var fore = (World(place, line[leg]) - Me.GlobalPosition) with { Y = 0 };
            var space = Me.GetWorld3D().DirectSpaceState;
            foreach (float up in new[] { 0.15f, 0.3f, 0.5f, 0.8f, 1.2f, 1.7f })
            {
                var eye = Me.GlobalPosition + Vector3.Up * up;
                var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(eye, eye + fore.Normalized() * 1.5f, Me.CollisionMask, [Me.GetRid()]));
                GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log}   {up:F2} m over the feet, ahead: {(hit.Count == 0 ? "free" : $"{(hit["collider"].AsGodotObject() as Node)?.Name} after {hit["position"].AsVector3().DistanceTo(eye):F2} m")}"));
            }
            Say("back");
            return;
        }
        var plan = building.Shape.Plan;
        var trip = await Task.Run(() => AirportTerminals.TripToGate(plan, plan.Frame.In(line[^1]), 0));
        if (trip != null)
        {
            var route = new TerminalRoute(trip.In.Take(3).ToList());
            Me.WalkControls = () => (building.Ready(building.ToLocal(Me.GlobalPosition), 12) ? route.Wish(building, Me.GlobalPosition, GameClock.Now) : Vector3.Zero, false);
            await Until(() => route.Done || route.Stuck, 60);
            Me.WalkControls = null;
        }
        Expect(AirportTerminals.Inside(Me.GlobalPosition), "and in by it, into the hall");
        await Seconds(1);
        Say("back");
    }

    private async Task Watch(TerminalPlace place, List<Vector2> line)
    {
        await Stand(place, line[^1] + (line[^2] - line[^1]).Normalized().Orthogonal() * 4);
        Say("watching");
        int on = 0, off = 0, bot = 0;
        float first = float.MaxValue, last = float.MaxValue, botFirst = float.MaxValue, botLast = float.MaxValue;
        bool Ended() => _heard.Any(l => l.Contains("LS A back", StringComparison.Ordinal));
        await Until(() =>
        {
            foreach (var n in GetTree().GetNodesInGroup(FootPlayer.Group))
            {
                if (n is not FootPlayer p || p == Me || p.IsMultiplayerAuthority()) continue;
                var q = AirportTerminals.Instance!.Transform(place).AffineInverse() * p.GlobalPosition;
                var at = new Vector2(q.X, q.Z);
                float far = Enumerable.Range(1, line.Count - 1).Min(i => Geometry2D.GetClosestPointToSegment(at, line[i - 1], line[i]).DistanceTo(at));
                if (FootPlayer.NetId(p.Name) is long id && id < 0)
                {
                    if (far > 6) continue;
                    bot++;
                    (botFirst, botLast) = (Math.Min(botFirst, at.DistanceTo(line[0])), Math.Min(botLast, at.DistanceTo(line[^1])));
                }
                else if (_heard.Any(l => l.Contains("LS A walking", StringComparison.Ordinal)) && !place.Outline.Contains(at))
                {
                    if (far < 2.5f) on++; else off++;
                    (first, last) = (Math.Min(first, at.DistanceTo(line[0])), Math.Min(last, at.DistanceTo(line[^1])));
                }
            }
            return Ended() && (botLast < 4 || !CmdArgs.Has("--landsidebot"));
        }, 420);
        Expect(on > 100 && off * 50 < on && first < 5 && last < 4, string.Create(CultureInfo.InvariantCulture, $"B saw A on the way B worked out ({on} frames on it, {off} off it), from {first:F0} m of its start to {last:F0} m of the door"));
        if (CmdArgs.Has("--landsidebot"))
            Expect(bot > 100 && botFirst < 30 && botLast < 4, string.Create(CultureInfo.InvariantCulture, $"B saw the server's bot follow it ({bot} frames), from {botFirst:F0} m of its start to {botLast:F0} m of the door"));
    }

    /// <summary>The buildings a way in by road runs under (#3056), seen from the lane before each and from beside it.</summary>
    private async Task Under(TerminalPlace place)
    {
        if (!await Until(() => AirportLandside.Instance!.RoadWays(place.Site) != null, 240)) { Expect(false, "the ways in by road are planned"); return; }
        string dir = Path.Combine(CmdArgs.Value("--landsideshots", notFlag: true) ?? "test_output/landside", place.Terminal.Id.Replace('/', '-'));
        Directory.CreateDirectory(dir);
        var seen = new List<Vector2>();
        int n = 0;
        foreach (var way in AirportLandside.Instance!.RoadWays(place.Site)!)
        {
            // its last 250 m, every 2 m, in the terminal's plan
            var line = new List<Vector2>();
            double far = 0;
            for (int i = way.Count - 1; i > 0 && far < 250; i--)
            {
                var (a, b) = (Local(place, Me!.Origin!.ToWorld(way[i])), Local(place, Me.Origin.ToWorld(way[i - 1])));
                float length = new Vector2(b.X - a.X, b.Z - a.Z).Length();
                for (float s = 0; s < length; s += 2) line.Insert(0, new Vector2(a.X, a.Z).Lerp(new Vector2(b.X, b.Z), s / length));
                far += length;
            }
            // what is over it: a wait at each 60 m, for the collision there
            var over = new string?[line.Count];
            for (int i = 0; i < line.Count; i++)
            {
                if (i % 30 == 0) { Me!.DebugLaunch(World(place, line[i], Ground(place, line[i]) + 1), Vector3.Zero); await Seconds(3); }
                var from = World(place, line[i], Ground(place, line[i]) + 1);
                var hit = Me!.GetWorld3D().DirectSpaceState.IntersectRay(new PhysicsRayQueryParameters3D { From = from, To = from + Vector3.Up * 25, CollisionMask = Me.CollisionMask, Exclude = [Me.GetRid()], HitBackFaces = true });
                if (hit.Count > 0 && (hit["collider"].AsGodotObject() as Node)?.Name == "Buildings") over[i] = string.Create(CultureInfo.InvariantCulture, $"{(hit["collider"].AsGodotObject() as Node)?.GetPath()} {hit["position"].AsVector3().Y - from.Y + 1:F1} m up");
            }
            for (int i = 0; i < line.Count; i++)
            {
                if (over[i] == null || i > 0 && over[i - 1] != null) continue;
                int end = i;
                while (end + 1 < line.Count && over[end + 1] != null) end++;
                if (end - i < 3 || seen.Any(p => p.DistanceTo(line[i]) < 10)) continue;
                seen.Add(line[i]);
                GD.Print($"{Log} under {n}: {(end - i) * 2} m from {line[i]} to {line[end]}, first {over[i]}, middle {over[(i + end) / 2]}");
                var (mouth, before, inside) = (line[i], line[Math.Max(0, i - 8)], line[Math.Min(end, i + 5)]);
                var on = (inside - mouth).Normalized();
                await Shot($"under{n}_lane", before, 1.7f, inside, 1.7f);
                // straight at the mouth, along the lane's first metres inside
                await Shot($"under{n}_front", mouth - on * 10, 1.7f, inside, 1.7f);
                // from the side the building's corner does not hide
                var space = Me!.GetWorld3D().DirectSpaceState;
                var sides = new[] { on.Orthogonal(), -on.Orthogonal() }.Select(o => mouth - on * 16 + o * 14).ToList();
                bool Clear(Vector2 at) => space.IntersectRay(PhysicsRayQueryParameters3D.Create(World(place, at, Ground(place, at) + 6), World(place, mouth - on, Ground(place, mouth) + 2), Me.CollisionMask, [Me.GetRid()])).Count == 0;
                await Shot($"under{n++}_side", sides.FirstOrDefault(Clear, sides[0]), 6, mouth, 2);
            }
        }
        Expect(n > 0, $"{n} buildings over the ways in");

        async Task Shot(string name, Vector2 from, float up, Vector2 to, float toUp)
        {
            // the player behind the camera: the ground is finest round it
            var camera = _camera?.Own ?? Camera();
            Me!.DebugLaunch(World(place, from + (from - to).Normalized() * 6, Ground(place, from) + 1), Vector3.Zero);
            await Seconds(3);
            await Until(() => AirportLandside.Instance!.Settled(camera.GlobalPosition), 40);
            camera.LookAtFromPosition(World(place, from, Ground(place, from) + up), World(place, to, Ground(place, to) + toUp));
            await Seconds(2);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
            GD.Print($"{Log} wrote {name}.png");
        }
    }

    private async Task Look(TerminalPlace place, LandsideReady ready, AccessWalk walk, string only)
    {
        string dir = CmdArgs.Value("--landsideshots", notFlag: true) ?? "test_output/landside";
        dir = Path.Combine(dir, place.Terminal.Id.Replace('/', '-'));
        Directory.CreateDirectory(dir);
        var plan = ready.Plan;
        var views = new List<(string Name, Vector2 From, float Up, Vector2 To, float ToUp)>();
        var whole = plan.Walks.Whole(walk);
        double length = SiteGeometry.Length(whole);
        int n = 0;
        foreach (var post in plan.Walks.Posts.Where(p => SiteGeometry.NearestOnLine(whole, p.On).Distance < 0.5).OrderBy(p => KerbPlan.Project(whole, p.On, out _)))
        {
            // as somebody comes up to it
            double s = KerbPlan.Project(whole, post.On, out _);
            // (the first one by somebody coming back: behind the start may be a wall)
            var from = AccessWalks.Along(whole, s < 5 ? s + 5 : s - 5).At;
            views.Add(($"post{n++}", place.In(from), 1.75f, place.In(post.At), 1.9f));
        }
        // a bridge or an underpass from the side, then along it
        var over = plan.Walks.WholeOver(walk).Over;
        for (int i = 1; i < whole.Count; i++)
        {
            if (over[i] < 0 || whole[i].DistanceTo(whole[i - 1]) < 8) continue;
            var (a, b) = (place.In(whole[i - 1]), place.In(whole[i]));
            views.Add(($"bridge{n}_side", (a + b) / 2 + (b - a).Orthogonal().Normalized() * 32, 9, (a + b) / 2, 3));
            views.Add(($"bridge{n++}_on", a - (b - a).Normalized() * 6, 3.2f, b, 2));
            if (n > 14) break;
        }
        // the posts of doors no marked way starts at, as somebody comes out
        foreach (var post in plan.Walks.Posts.Where(p => p.Fingers.All(f => f.Place >= 0) && p.On.DistanceTo(whole[^1]) > 12).Take(3))
            views.Add(($"door{n++}", place.In(post.On - SitePoint.Dir(post.Fingers[0].Heading) * 5), 1.75f, place.In(post.At), 1.9f));
        if (plan.Walks.Crossings.FirstOrDefault(c => SiteGeometry.NearestOnLine(whole, c.From).Distance < 1) is { } c)
        {
            var (a, b) = (place.In(c.From), place.In(c.To));
            views.Add(("crossing", a - (b - a) * 1.2f + (b - a).Orthogonal() * 0.8f, 4, (a + b) / 2, 0));
        }
        foreach (var bay in plan.Bays)
        {
            // as a driver comes up to it
            var back = SitePoint.Dir(bay.Drives) * -13;
            var side = SitePoint.Dir(bay.Drives + (bay.TerminalOnRight ? -90 : 90)) * 3;
            views.Add(($"kerb_{bay.Use}", place.In(bay.Post + back + side), 2.4f, place.In(bay.Edge[Math.Min(bay.Edge.Count - 1, 3)]), 1.2f));
        }
        // the start of it over the bays, from above
        var (lot, on) = (place.In(whole[0]), place.In(AccessWalks.Along(whole, Math.Min(length, 40)).At));
        views.Add(("lot", lot - (on - lot).Normalized() * 14, 22, lot + (on - lot) * 0.4f, 0));
        var middle = place.In(AccessWalks.Along(whole, length * 0.6).At);
        views.Add(("above", middle + (place.In(whole[0]) - place.In(whole[^1])).Normalized() * 90, 70, place.In(whole[^1]), 0));

        if (only.Length > 0) views.RemoveAll(v => !only.Split('+').Any(o => v.Name.StartsWith(o, StringComparison.Ordinal)));
        var camera = Camera();
        foreach (var (name, from, up, to, toUp) in views)
        {
            // the player goes along: the ground is finest round it
            Me!.DebugLaunch(World(place, from + (from - to).Normalized() * 6, 1), Vector3.Zero);
            float foot = Ground(place, from), aim = Ground(place, to);
            camera.LookAtFromPosition(World(place, from, foot + up), World(place, to, aim + toUp));
            await Seconds(3);
            await Until(() => AirportLandside.Instance!.Settled(camera.GlobalPosition), 40);
            (foot, aim) = (Ground(place, from), Ground(place, to));
            camera.LookAtFromPosition(World(place, from, foot + up), World(place, to, aim + toUp));
            await Seconds(2);
            await Shot(dir, name);
        }

        Away();
    }

    /// <summary>The picture, and with <c>--landsidenight HOUR</c> the same one again at that hour (#3322).</summary>
    private async Task Shot(string dir, string name)
    {
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
        GD.Print($"{Log} wrote {name}.png");
        if (DayNight.Instance is not { } sky || !double.TryParse(CmdArgs.Value("--landsidenight"), CultureInfo.InvariantCulture, out double hour)) return;
        // (the clock may stand, and would stay at the night's hour)
        double day = sky.Hour;
        sky.HourOverride = hour;
        await Seconds(2);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}_night.png"));
        GD.Print($"{Log} wrote {name}_night.png");
        sky.HourOverride = day;
        await Seconds(1);
    }

    private (Camera3D Own, Camera3D? Before)? _camera;

    /// <summary>The pictures' own camera, the current one until <see cref="Away"/>.</summary>
    private Camera3D Camera()
    {
        Away();
        _body = Me;
        var camera = new Camera3D { Fov = 65, Near = 0.1f, Far = 60000 };
        _camera = (camera, GetViewport().GetCamera3D());
        AddChild(camera);
        camera.MakeCurrent();
        foreach (var layer in GetTree().Root.FindChildren("*", "CanvasLayer", true, false)) ((CanvasLayer)layer).Visible = false;
        return camera;
    }

    /// <summary>In from the street on the deck (#3177): from its middle, or 15 m out, to each door up there and into the hall on that floor; with LOOK the pictures of it too.</summary>
    private async Task Upper(TerminalPlace place, TerminalBuilding building)
    {
        var plan = building.Shape.Plan;
        var doors = plan.Doors.Where(d => d.Upper).ToList();
        Expect(doors.Count > 0, $"{doors.Count} doors to the upper street: {string.Join(", ", doors.Select(d => $"level {d.Level} at {d.At.X:F0},{d.At.Y:F0}"))}");
        string dir = Path.Combine(CmdArgs.Value("--landsideshots", notFlag: true) ?? "test_output/landside", place.Terminal.Id.Replace('/', '-'));
        Directory.CreateDirectory(dir);
        foreach (var (d, n) in doors.Select((d, i) => (d, i)))
        {
            Vector3 On(Vector2 at, float up) => building.ToGlobal(AirportTerminals.At3(plan, d.Level, at) + Vector3.Up * up);
            // the deck's street, straight before the door
            var line = place.Input.Upper.Select(r => plan.Frame.In(r.At)).ToList();
            float far = Enumerable.Range(1, line.Count - 1).Select(i => Geometry2D.SegmentIntersectsSegment(d.At, d.At + d.Out * 60, line[i - 1], line[i])).Where(q => q.VariantType != Variant.Type.Nil).Select(q => q.AsVector2().DistanceTo(d.At)).DefaultIfEmpty(15).Min();
            var from = d.At + d.Out * far;
            bool Solid(Vector3 at)
            {
                var ray = PhysicsRayQueryParameters3D.Create(at + Vector3.Up, at + Vector3.Down);
                if (Me is { } me) ray.Exclude = [me.GetRid()];
                return GetViewport().World3D.DirectSpaceState.IntersectRay(ray).Count > 0;
            }
            Me!.DebugLaunch(On(from, 1.2f), Vector3.Zero);
            Expect(await Until(() => Solid(On(from, 0)) && building.Ready(building.ToLocal(Me!.GlobalPosition), 12), 90), string.Create(CultureInfo.InvariantCulture, $"the upper street is solid {far:F0} m before the door"));
            Me!.DebugLaunch(On(from, 1.2f), Vector3.Zero);
            await Seconds(1);
            await Until(() => Me is { } me && me.IsOnFloor(), 20);
            if (!Solo && n == 0) { await Heard("B", "watching", 240); Say("walking"); }
            float least = float.MaxValue;
            var trip = await Task.Run(() => AirportTerminals.TripToGate(plan, d.At, 0, upper: true));
            Expect(trip != null, "a way from it to a gate");
            if (trip == null) continue;
            var route = new TerminalRoute(trip.In.Take(3).ToList());
            Me.WalkControls = () =>
            {
                least = Math.Min(least, building.ToLocal(Me.GlobalPosition).Y - plan.Levels[d.Level].Y);
                return (route.Wish(building, Me.GlobalPosition, GameClock.Now), false);
            };
            await Until(() => route.Done || route.Stuck, 90);
            Me.WalkControls = null;
            var q = building.ToLocal(Me.GlobalPosition);
            Expect(route.Done && plan.Outline.Contains(new(q.X, q.Z)) && least > -0.8f, string.Create(CultureInfo.InvariantCulture, $"walked from the upper street into the hall on level {d.Level}, never lower than {least:F2} m to its floor, at {q}"));
            if (_role != "LOOK") continue;
            var camera = _camera?.Own ?? Camera();
            var side = d.Out.Orthogonal();
            await Picture($"upper{n}_street", On(d.At + d.Out * 9 + side * 4, 1.7f), On(d.At, 1.5f));
            await Picture($"upper{n}_hall", On(d.At - d.Out * 11 + side * 3, 1.7f), On(d.At, 1.3f));
            await Picture($"upper{n}_above", On(d.At + d.Out * 38 + side * 20, 16), On(d.At, 1));

            async Task Picture(string name, Vector3 eye, Vector3 target)
            {
                Me!.DebugLaunch(eye + (eye - target).Normalized() * 2 + Vector3.Up * 0.5f, Vector3.Zero);
                await Seconds(3);
                await Until(() => AirportLandside.Instance!.Settled(camera.GlobalPosition), 40);
                camera.LookAtFromPosition(eye, target);
                await Seconds(3);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
                GD.Print($"{Log} wrote {name}.png");
            }
        }
    }

    /// <summary>The other's copy as it goes in by the upper doors: on the deck, then in the hall, at that floor's height all the way.</summary>
    private async Task SeenUp(TerminalBuilding building)
    {
        var plan = building.Shape.Plan;
        var d = plan.Doors.FirstOrDefault(x => x.Upper);
        Expect(d != null, "a door to the upper street here too");
        if (d == null) return;
        var on = building.ToGlobal(AirportTerminals.At3(plan, d.Level, d.At + d.Out * 9 + d.Out.Orthogonal() * 6) + Vector3.Up * 1.2f);
        // (what is there may still be on its way: put back until it holds)
        for (int i = 0; i < 30; i++)
        {
            Me!.DebugLaunch(on, Vector3.Zero);
            if (await Until(() => Me is { } me && me.IsOnFloor() && Math.Abs(me.GlobalPosition.DistanceTo(on)) < 3, 4)) break;
        }
        Expect(Me!.GlobalPosition.DistanceTo(on) < 3, "stands on the deck before the first of them");
        Say("watching");
        int deck = 0, hall = 0, off = 0;
        float worst = 0;
        await Until(() =>
        {
            if (_heard.Any(l => l.Contains("LS A walking", StringComparison.Ordinal)))
                foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
                {
                    if (node is not FootPlayer p || p == Me || p.IsMultiplayerAuthority() || FootPlayer.NetId(p.Name) is not > 0) continue;
                    var q = building.ToLocal(p.GlobalPosition);
                    float up = q.Y - plan.Levels[d.Level].Y;
                    if (Math.Abs(up) > Math.Abs(worst)) worst = up;
                    // (put down before the next door it falls the last metre)
                    if (up is < -0.8f or > 1.6f) off++;
                    else if (plan.Outline.Contains(new(q.X, q.Z))) hall++;
                    else deck++;
                }
            return _heard.Any(l => l.Contains("LS A back", StringComparison.Ordinal));
        }, 420);
        Expect(deck > 60 && hall > 60 && off == 0, string.Create(CultureInfo.InvariantCulture, $"B saw A on the deck ({deck} frames) and in the hall ({hall}) on level {d.Level}, {off} frames off its height, at most {worst:F2} m"));
    }

    private void Away()
    {
        if (_camera is not var (own, before)) return;
        if (IsInstanceValid(before)) before!.MakeCurrent();
        own.QueueFree();
        (_camera, _body) = (null, null);
    }

    /// <summary>The road signs as a driver sees them: each kind of destination, alone and over another board.</summary>
    private async Task Signs(TerminalPlace place)
    {
        string dir = CmdArgs.Value("--landsideshots", notFlag: true) ?? "test_output/landside";
        Directory.CreateDirectory(dir);
        await Until(() => AirportLandside.Instance!.RoadSigns(place.Site) != null, 120);
        var signs = AirportLandside.Instance!.RoadSigns(place.Site) ?? [];
        Expect(signs.Count > 0, $"{signs.Count} road signs lead here");
        var picked = signs.Select((s, i) => (s.Sign, i)).GroupBy(s => (s.Sign.On is Terrain.Format.RoadClass.Motorway or Terrain.Format.RoadClass.Expressway, s.Sign.For[0].Kind, Math.Min(1, s.Sign.Over), s.Sign.For.Count)).OrderByDescending(g => g.Key)
            .SelectMany(g => g.Take(2)).Take(14).ToList();
        var camera = Camera();
        foreach (var (sign, i) in picked)
        {
            float back = AirportRoadSigns.Back(sign.On);
            Vector3 At(float along, float up)
            {
                var (s, at, ahead) = AirportLandside.Instance!.RoadSigns(place.Site)![i];
                // (the driver, a little right of the middle of the road)
                float left = (float)s.At.DistanceTo(s.OnRoad) - 1.6f;
                var p = at + ahead * along + ahead.Cross(Vector3.Up).Normalized() * (along < 0 ? -left : 0);
                return p with { Y = (Me?.Terrain is { } t && t.TryGetHeight(p, out float y) ? y : p.Y) + up };
            }
            // (on the road they come along, which may bend; straight back from the sign only where that is not plain)
            Vector3 Eye()
            {
                if (AirportLandside.Instance!.SignDrivers(place.Site)![i] is not { } p) return At(-back, 1.5f);
                float ground = Me?.Terrain is { } t && t.TryGetHeight(p, out float y) ? y : p.Y;
                // (a driver on a bridge: its deck, about as high as the road at the sign, not the ground under it)
                var over = p with { Y = At(0, (float)sign.Lift).Y + 4 };
                using var ray = PhysicsRayQueryParameters3D.Create(over, over + Vector3.Down * 8, 1);
                using var hit = Me!.Space.IntersectRay(ray);
                if (hit.Count > 0 && (float)((Vector3)hit["position"]).Y is var deck && deck > ground + 2) ground = deck;
                return p with { Y = ground + 1.5f };
            }
            Me!.DebugLaunch(At(-back - 8, 1), Vector3.Zero);
            await Seconds(6);
            await Until(() => Me is { } me && me.IsOnFloor(), 30);
            camera.LookAtFromPosition(Eye(), At(0, 2.4f + (float)sign.Lift));
            await Seconds(3);
            camera.LookAtFromPosition(Eye(), At(0, 2.4f + (float)sign.Lift));
            await Seconds(1);
            await Shot(dir, $"sign{i}_{sign.For[0].Kind}{sign.For[0].Label}_{sign.Turn}");
        }
        Away();
    }

    /// <summary>The ground's height in the terminal's frame, 0 where it is not in yet.</summary>
    private float Ground(TerminalPlace place, Vector2 p)
    {
        var frame = AirportTerminals.Instance!.Transform(place);
        var at = frame * new Vector3(p.X, 0, p.Y);
        return Me?.Terrain is { } t && t.TryGetHeight(at, out float h) ? (frame.AffineInverse() * (at with { Y = h })).Y : 0;
    }
}
