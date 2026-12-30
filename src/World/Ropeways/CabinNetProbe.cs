using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Fixture;

namespace UnitSport.World.Ropeways;

/// <summary>
/// <c>--cabinnet A|B</c> with <c>--connect</c> (driven by <c>tools/cabinnetcheck.sh</c>, #2341): two players walk into the same
/// moving cabin of the fun course's gondola (<see cref="FunCourse.GondolaFoot"/>), ride it up, walk out, and ride another down.
/// Neither presses a key, neither may leave the cabin on the way, and each must see the other stand in it at its place. On the way up
/// the lift's own people ride along (<see cref="LiftPeopleCrowd"/>): the same on both peers, and none where a player stands.
/// With <c>--cabinlift "Small cable car, one cabin"</c>: one of the Ski area's lifts instead (<see cref="FixtureLifts.Main"/>).
/// </summary>
public partial class CabinNetProbe : Core.ChatProbe
{
    public static string? Role => RoleArg("--cabinnet");
    private const string Password = "cabinnet";
    /// <summary>The middle of the ride, this many times faster.</summary>
    private const double Hurry = 4;
    /// <summary>Metres before the end where the clock slows down again: a machine that stalls for seconds must not take the cabin
    /// through the station meanwhile, nor its braking be ridden at that pace.</summary>
    private const double Calm = 80;

    public CabinNetProbe(ItemController items) : base(items, "cabinnet", "CN") { }
    public CabinNetProbe() : this(null!) { }

    private RopewayLine _line = null!;
    /// <summary>The Ski area's lift, null for the fun course's gondola.</summary>
    private static string? Lift => Core.CmdArgs.Value("--cabinlift");
    private string Other => _role == "A" ? "B" : "A";

    /// <summary>Where each stands in the cabin, in its frame: between the two benches, on either side.</summary>
    private static Vector3 Spot(string role) => role == "A" ? new(-0.45f, 0, -0.2f) : new(0.1f, 0, 0.24f);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (await Joined(150) && await AtTheFoot())
        {
            await Ride(up: true);
            if (_failures == 0) await Ride(up: false);
        }
        await Finish(2.0);
    }

    private async Task<bool> AtTheFoot()
    {
        int kind = Lift == null ? -1 : Array.FindIndex(FixtureLifts.Main, k => k.Name == Lift);
        if (Lift != null && kind < 0) { Expect(false, $"a lift '{Lift}' in the Ski area"); return false; }
        var (x, y) = kind < 0 ? (FunCourse.GondolaFoot.X, FunCourse.GondolaFoot.Y) : (FixtureLifts.X(kind), FixtureLifts.FootY - 8);
        var foot = World.Fun.FunWorld.At(x + 6, y + (_role == "A" ? 0 : 3), 0);
        Vector3 spot = default;
        float ground = 0;
        bool loaded = await Until(() => Me is { Origin: { } o, Terrain: { } t } && t.TryGetHeight(spot = o.ToWorld(foot), out ground), 60);
        Expect(loaded, $"the ground at the course's {Lift ?? "gondola"} loaded");
        if (!loaded) return false;
        Me!.DebugLaunch(spot with { Y = ground + 0.5f }, Vector3.Zero);
        RopewayLine? line = null;
        bool found = await Until(() => Me is { } me && me.IsOnFloor() && (line = RopewayService.Instance?.Nearest(me.GlobalPosition, 40)) is { Cabin: true } && (Lift == null || line.Name == Lift), 60);
        Expect(found, $"the {Lift ?? "gondola"}'s line is known where it starts");
        if (found) _line = line!;
        return found;
    }

    /// <summary>In at one end, along to the other, and out.</summary>
    private async Task Ride(bool up)
    {
        var p = _line.Profile;
        string way = up ? "up" : "down";
        // metres round: where one gets in, 3 m into the platform's slow stretch; a cable car stands at the very end
        bool shuttle = _line.Shuttle;
        double from = shuttle ? up ? 0 : p.Length : up ? 3 : p.Length + p.Turn + 3;
        double leaves = shuttle ? (up ? p.Length : p.Round) - 0.05 : up ? p.Length - 6 : p.Round - p.Turn - 6;
        var (carrier, wait) = shuttle ? Standing(up) : (0, 0);
        await Put(from, carrier);
        Say($"waits {way}");
        if (!await Heard(Other, $"waits {way}", 60)) { Expect(false, $"{Other} waits for the way {way}"); return; }

        // A picks the cabin, so that both go for the same one
        if (_role == "A")
        {
            if (shuttle) (carrier, wait) = Standing(up);
            else
            {
                (carrier, wait) = RopewayMotion.NextAt(_line, from, RopewayService.TimeOf(_line));
                if (wait < 4) (carrier, wait) = RopewayMotion.NextAt(_line, from, RopewayService.TimeOf(_line) + wait + 1);
            }
            Say(FormattableString.Invariant($"cabin {way} {carrier}"));
        }
        else
        {
            string? said = await HeardStarting("A", $"cabin {way} ", 60);
            if (said == null) { Expect(false, "A named no cabin"); return; }
            carrier = int.Parse(said.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        }
        string key = CabinHost.KeyOf(_line.Id, carrier);
        CabinHost? Host() => DeckHosts.Of(key) as CabinHost;
        // a cable car's cabin that waits at the bottom is a whole round away from where it started, and 0 m into the next
        double Q() => RopewayMotion.Loop(_line, carrier, RopewayService.TimeOf(_line)) is var q && shuttle && up && q > p.Round - 1 ? q - p.Round : q;
        if (shuttle)
        {
            await Put(from, carrier);   // the other track's platform, when that cabin comes first
            if (_role == "A" && wait > 60 && await LogIn(Password))
            {
                Chat!.Send(FormattableString.Invariant($"/speed {Hurry}"));
                await Until(() => Arrives(carrier, up) < 20, wait);
                Chat!.Send("/speed 1");
            }
        }
        bool comes = await Until(() => Host() is { DeckDoors: not 0 } && Math.Abs(Q() - from) < 0.5, shuttle ? p.Period + 30 : 90);
        Expect(comes, $"cabin {carrier} comes by with its doors open (at {Q():F1} m round, doors {Host()?.DeckDoors})");
        if (!comes || Host() is not { } host) return;

        // one after the other through the door, with no key
        if (_role == "B" && !await Until(() => Copy()?.DeckOn == key, 15)) Expect(false, "A is in the cabin on B's screen");
        float side = host.Shape.DoorSide, w = host.Shape.HalfWidth;
        bool inside = await To(() => host.ToGlobal(new Vector3(side * (w + 0.6f), 0, 0)), 8) && await To(() => host.ToGlobal(Vector3.Zero), 6)
            && await To(() => host.ToGlobal(Spot(_role)), 6, 0.12f);
        Expect(inside && Me!.DeckOn == key, $"walked into the cabin (deck '{Me!.DeckOn}', {host.ToLocal(Me.GlobalPosition)} in its frame, {Q():F1} m round)");
        if (Me.DeckOn != key) return;
        // where each comes to rest: a walk rolls on for a step after it is let go of
        await Seconds(1);
        var rest = host.ToLocal(Me.GlobalPosition);
        Say(FormattableString.Invariant($"in {way} {rest.X:F2} {rest.Z:F2}"));
        string? theirs = await HeardStarting(Other, $"in {way} ", 20);
        Expect(theirs != null, $"{Other} is in it too");
        if (theirs == null) return;
        var at = theirs.Split(' ');
        var place = new Vector3(Metres(at[2]), 0, Metres(at[3]));

        if (_role == "A" && await LogIn(Password)) Chat!.Send(FormattableString.Invariant($"/speed {Hurry}"));
        bool hurried = _role == "A";
        int samples = 0, seen = 0, stayed = 0;
        float worst = 0, slid = 0, fastest = 0, misread = 0;
        Me.Decks.MaxAccel = 0;
        var crowd = new List<LiftInside>();
        var riders = new SortedSet<ulong>();
        float elbow = float.PositiveInfinity;
        while (Q() < leaves - 12 && samples < 2000)
        {
            await Seconds(0.25);
            samples++;
            // the lift's own people: who rides, and how near one comes to a player
            RopewayService.CrowdOf(_line).Inside(RopewayService.HoursOf(_line), crowd);
            foreach (var r in crowd)
            {
                if (r.Carrier != carrier) continue;
                riders.Add(r.Id);
                foreach (var player in new[] { rest, place }) elbow = Math.Min(elbow, Flat(new Vector3(r.X, 0, r.Z) - player));
            }
            if (hurried && Q() > leaves - Calm) { hurried = false; Chat!.Send("/speed 1"); }
            if (Me.DeckOn == key) stayed++;
            slid = Math.Max(slid, Flat(host.ToLocal(Me.GlobalPosition) - rest));
            // what measuring the cabin's speed from its frames would have made of it (the jolts of a slow frame)
            if (Me.Decks.Mine is { } deck && host.DeckVelocity is { } own) misread = Math.Max(misread, Flat(deck.Velocity - own));
            fastest = Math.Max(fastest, RopewayMotion.Speed(_line, carrier, RopewayService.TimeOf(_line)));
            if (Copy() is not { } copy || copy.DeckOn != key) continue;
            float off = host.ToLocal(copy.GlobalPosition).DistanceTo(place);
            worst = Math.Max(worst, off);
            if (off < 0.3f) seen++;
        }
        if (hurried) Chat!.Send("/speed 1");
        GD.Print(FormattableString.Invariant($"{Log} {way}: {samples} samples, aboard in {stayed}, {Other} at its place in {seen} (worst {worst:F2} m), slid {slid:F2} m, up to {fastest:F1} m/s, felt {Me.Decks.MaxAccel:F1} m/s², measured speed off by up to {misread:F1} m/s"));
        Expect(samples >= 20 && stayed == samples, $"aboard all the way {way} ({stayed} of {samples})");
        Expect(seen == samples, $"{Other} stands at its place in the cabin all the way {way} ({seen} of {samples}, worst {worst:F2} m)");
        Expect(slid < 0.15f, $"stands still in the cabin on the way {way} (slid {slid:F2} m)");
        string who = $"{riders.Count} {riders.Aggregate(17UL, (h, id) => h * 31 + id):x}";
        GD.Print(FormattableString.Invariant($"{Log} {way}: the lift's own people aboard {who}, at least {elbow:F2} m from a player; {_line.Seats} places"));
        Say($"with {way} {who}.");
        string? with = await HeardStarting(Other, $"with {way} ", 60);
        Expect(with != null && with.TrimEnd('.').EndsWith($"with {way} {who}"), $"the same of the lift's own people aboard on both peers ({who}; {Other}: {with})");
        if (up) Expect(riders.Count > 0 && riders.Count <= _line.Seats - 2, $"the lift's own people ride along and leave room for two ({riders.Count} of {_line.Seats} places)");
        Expect(riders.Count == 0 || elbow > 0.4f, FormattableString.Invariant($"none of them stands where a player does (the nearest {elbow:F2} m)"));
        Expect(await Until(() => Math.Abs(SimClock.Scale - 1) < 1e-6, 20), "the clock runs at its own pace again");

        // out at the other end while the doors are open; B, nearer the door, first
        bool open = await Until(() => Q() >= leaves && host.DeckDoors != 0, 60);
        Expect(open, $"the doors open at the other end ({Q():F1} m round)");
        if (_role == "A") await Until(() => Copy()?.DeckOn == "", 8);
        bool outside = await To(() => host.ToGlobal(new Vector3(0, 0, 0)), 5) && await To(() => host.ToGlobal(new Vector3(side * (w + 1.4f), 0, 0)), 8, 0.4f)
            && await Until(() => Me.DeckOn == "" && Me.IsOnFloor(), 5);
        Expect(outside, $"walked out at the other end (deck '{Me.DeckOn}', {Q():F1} m round)");
    }

    private static float Metres(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    /// <summary>The other player as this peer draws them.</summary>
    private FootPlayer? Copy() => FootPlayer.InTree.FirstOrDefault(f => IsInstanceValid(f) && !f.Npc && !f.IsMultiplayerAuthority());

    /// <summary>In how many seconds a cable car's cabin comes to a stand at an end.</summary>
    private double Arrives(int carrier, bool bottom)
    {
        var p = _line.Profile;
        double phase = (RopewayService.TimeOf(_line) + carrier * p.Interval) % p.Period;
        double left = (bottom ? p.Period - RopewayMotion.Dwell : p.RideTime) - phase;
        return left < 0 ? left + p.Period : left;
    }

    /// <summary>The cable car's cabin that comes to a stand at an end next, one that is due in less than 4 s left out.</summary>
    private (int Carrier, double Wait) Standing(bool bottom) =>
        Enumerable.Range(0, 2).Where(i => _line.Only is not { } only || i == only)
            .Select(i => (i, Wait: Arrives(i, bottom) is var w && w < 4 ? w + _line.Profile.Period : w)).MinBy(c => c.Wait);

    /// <summary>Beside the cabins' way, on their right, where they are <paramref name="q"/> m round; a cable car's at its cabin's door side.</summary>
    private async Task Put(double q, int carrier)
    {
        var p = _line.Profile;
        bool down = q > p.Length;
        var (e, n, alt, de, dn) = _line.At((float)(down ? 2 * p.Length + p.Turn - q : q));
        // beside the cable on the way up, or past the return side
        double off = down ? -_line.Side - 1.9 : 1.9, back = (_role == "A" ? 0 : 1.2) * (down ? 1 : -1);
        if (_line.Shuttle)
        {
            var shape = CabinShape.Of(_line, carrier);
            (e, n, alt, de, dn) = _line.At((float)q);
            off = (carrier == 1 ? -_line.Side : 0) + shape.DoorSide * (shape.HalfWidth + 1.1);
        }
        var spot = Me!.Origin!.ToWorld(e + dn * off + de * back, n - de * off + dn * back, alt - _line.Hang + 0.4f);
        Me.DebugLaunch(spot, Vector3.Zero);
        Expect(await Until(() => Me.IsOnFloor(), 20), "stands at the platform's place");
        if (!_line.Shuttle) return;
        // a station is built after its ground: somebody put there first stands on the ground until the platform comes, and must then be on it
        float Over(float y) => y - Me.Origin!.ToWorld(e, n, alt - _line.Hang).Y;
        bool level = await Until(() => Me.IsOnFloor() && Math.Abs(Over(Me.GlobalPosition.Y)) < 0.08f, 60);
        // (what lies there is asked for where the platform is now: the world's origin may have moved)
        float under = Over(PlatformAt(Me.Origin!.ToWorld(e + dn * off + de * back, n - de * off + dn * back, alt - _line.Hang)));
        Expect(level, FormattableString.Invariant($"stands level with the cabin's floor ({Over(Me.GlobalPosition.Y):F2} m over it, what is solid there {under:F2})"));
    }

    /// <summary>How high the solid thing under a place is that is not a player, from a metre over it; NaN: none within 3 m.</summary>
    private float PlatformAt(Vector3 at)
    {
        var ray = PhysicsRayQueryParameters3D.Create(at + Vector3.Up, at + Vector3.Down * 2, Me!.CollisionMask, [Me.GetRid()]);
        var hit = Me.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.Count > 0 ? ((Vector3)hit["position"]).Y : float.NaN;
    }

    private async Task<bool> To(Func<Vector3> goal, double seconds, float near = 0.25f)
    {
        bool There() => Flat(goal() - Me!.GlobalPosition) < near;
        Me!.WalkControls = () => There() ? (Vector3.Zero, false) : (((goal() - Me.GlobalPosition) with { Y = 0 }).Normalized(), false);
        bool ok = await Until(There, seconds);
        Me.WalkControls = null;
        if (!ok) GD.Print(FormattableString.Invariant($"{Log} stuck {Flat(goal() - Me.GlobalPosition):F2} m before it, deck '{Me.DeckOn}', {Me.WalkState}"));
        return ok;
    }
}
