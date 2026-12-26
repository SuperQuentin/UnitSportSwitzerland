using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Terrain.Fixture;
using UnitSport.Vehicles;
using UnitSport.Terrain.Format;
using UnitSport.World;

namespace UnitSport.Player;

/// <summary>
/// <c>--steamercheck [shots]</c> on <c>--chunks fixture:lake</c> (#303), one client offline, headless
/// or windowed (<c>shots</c>: pictures in <c>test_output/steamer/&lt;style&gt;/</c>). With the real input
/// paths (the telegraph rung by the throttle and brake, the walk by <see cref="FootPlayer.WalkControls"/>):
/// <list type="bullet">
/// <item>calm: the steamer floats level at its draught; the berth search finds deep water off the
/// fixture's shelf; four pushes ring FULL AHEAD, it gathers way slowly to ~29 km/h with a wake; FULL
/// ASTERN stops it, long;</item>
/// <item>up from the wheel into the wheelhouse, the sea gamey: out and aft along the upper deck,
/// standing there in the swell (carried by the tilting deck, the stumble feels the heel), down the
/// stairs, along the side deck into the saloon, the gangway's gate opened by its button and out on
/// the plank, forward to the bow (38 m from the middle: the deck is still built), over the rail into
/// the water swimming, back up the boarding ladder on the hull (#384), and into a saloon seat and up
/// again; then E from a quay alongside both ways of "Get in buses and ships from outside" (#384).</item>
/// </list>
/// <c>pier</c> (#377): the fixture's landing, the steamer at its berth, a walk from the pier over the
/// gangway onto the deck and back, a speedboat's driver stepping out onto a jetty (<see cref="Piers"/>);
/// <c>nyon</c> the same on the real tiles at Nyon.
/// Prints <c>[steamercheck] RESULT: ok</c> or <c>RESULT: FAILED (n)</c>.
/// </summary>
public partial class SteamerCheck : Node
{
    public static string? Role
    {
        get
        {
            var args = OS.GetCmdlineUserArgs();
            int i = Array.IndexOf(args, "--steamercheck");
            return i < 0 ? null : i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : "";
        }
    }

    private readonly Func<FootPlayer?> _local;
    private readonly bool _shots;
    private readonly string _role;

    /// <summary><c>walk</c>: straight from the calm float to the walk (no run ahead and astern).</summary>
    private readonly bool _walkOnly;
    private int _failures;
    private Action? _each;
    private Camera3D? _cam;
    private Func<Transform3D>? _follow;

    public SteamerCheck(string role, Func<FootPlayer?> local)
    {
        _local = local;
        _shots = role.Contains("shots") && DisplayServer.GetName() != "headless";
        _walkOnly = role.Contains("walk");
        _role = role;
        Name = "SteamerCheck";
    }

    public override void _Ready()
    {
        MouseCapture.Disabled = true;
        _ = Run();
    }

    public override void _PhysicsProcess(double delta) => _each?.Invoke();

    public override void _Process(double delta)
    {
        if (_cam != null && _follow != null) _cam.GlobalTransform = _follow();
    }

    private static void Log(string what) => GD.Print($"[steamercheck] {what}");

    private void Expect(bool ok, string what)
    {
        if (ok) Log($"ok   {what}");
        else
        {
            _failures++;
            Log($"FAIL {what}");
        }
    }

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private async Task<bool> Until(Func<bool> done, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            if (done()) return true;
            await Wait(0.1);
        }
        return done();
    }

    private Net.ChatManager? Chat => GetTree().Root.FindChild(Net.ChatManager.NodeName, true, false) as Net.ChatManager;

    private static Vector3 At(double x, double y)
    {
        var (e, n) = SpawnPoint.ParseTarget();
        WaterField.TryWorld(e + x, n + y, out var w);
        return w;
    }

    private static float Deg(float rad) => rad * 180f / Mathf.Pi;
    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
    private const float East = -Mathf.Pi / 2f;

    private async Task SeaState(string state, float value)
    {
        Chat?.Send($"/seastate {state}");
        await Until(() => Mathf.Abs(WaterField.SeaState - value) < 1e-4f, 3);
    }

    // ---- the ship's frame ------------------------------------------------------------------------

    private VehicleBody? Parked() =>
        VehicleManager.Instance?.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Kind == RideKind.Steamer && !v.IsQueuedForDeletion());

    /// <summary>The steamer's frame as drawn: the driven one's visual, else the parked one's.</summary>
    private Node3D? Frame(FootPlayer me) => me.Ride == RideKind.Steamer ? me.Visual : Parked()?.Visual;

    /// <summary>A point of the ship (authored x: + port, height over the keel, station aft of the stem), world.</summary>
    private Vector3? Deck(FootPlayer me, float x, float y, float at) =>
        Frame(me) is { } f ? f.GlobalTransform * BoatMeshBuilder.Flip(new Vector3(x, y, SteamerMeshBuilder.Z(at))) : null;

    /// <summary>Where the player stands on the ship: authored x, height over the keel, station.</summary>
    private (float X, float Y, float At) Where(FootPlayer me)
    {
        if (Frame(me) is not { } f) return (float.NaN, float.NaN, float.NaN);
        var l = f.GlobalTransform.AffineInverse() * me.GlobalPosition;
        return (-l.X, l.Y, SteamerMeshBuilder.Bow + l.Z);
    }

    private string WhereText(FootPlayer me)
    {
        var w = Where(me);
        return F($"x {w.X:F2} y {w.Y:F2} at {w.At:F1}, on '{me.DeckOn}', floor {me.IsOnFloor()}");
    }

    /// <summary>Walks a path of (authored x, station) points on the deck at height <paramref name="y"/>; false if it never got there.</summary>
    private async Task<bool> Walk(FootPlayer me, (float X, float At)[] path, float y, bool run = false, double timeout = 40)
    {
        int i = 0;
        me.WalkControls = () =>
        {
            if (i >= path.Length || Deck(me, path[i].X, y, path[i].At) is not { } target) return (Vector3.Zero, false);
            var to = (target - me.GlobalPosition) with { Y = 0 };
            if (to.Length() < 0.35f) { i++; return (Vector3.Zero, false); }
            // the last stretch at an amble, easing in: running, a walker overshot the spot by a metre
            if (i == path.Length - 1 && to.Length() < 2.5f) return (to.Normalized() * Mathf.Clamp(to.Length() / 2.5f, 0.2f, 1f), false);
            return (to.Normalized(), run);
        };
        bool done = await Until(() => i >= path.Length, timeout);
        me.WalkControls = () => (Vector3.Zero, false);
        if (!done) Log($"  stuck walking to {path[Mathf.Min(i, path.Length - 1)]}: {WhereText(me)}, {me.WalkState}");
        return done;
    }

    // ---- the run -------------------------------------------------------------------------------

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1800; i++)
        {
            me = _local();
            if (me != null && me.IsOnFloor()) break;
            if (me == null && i % 50 == 25)
            {
                // the client starts in the fly camera: on foot
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Wait(0.1);
        }
        if (me == null) { Finish("no local player"); return; }
        if (_shots)
        {
            AddChild(_cam = new Camera3D { Name = "SteamerCheckCamera", Fov = 60f, Far = 4000f });
            me.ViewForCheck(true);
        }
        if (_role.Contains("nyon")) { await Nyon(me); Finish(null); return; }
        if (_role.Contains("pier")) { await FixturePier(me); Finish(null); return; }
        if (!await Until(() => WaterField.TryGetStill(At(Lake.ShoreX + 700, 0), out _, out _), 90)) { Finish("the lake's water layer never loaded"); return; }
        Log(F($"on the lake fixture, wave clock {WaterField.Now:F1} s"));

        await SeaState("calm", 0f);
        Berth(me);
        if (!Expect2(me.SetRide(RideKind.Steamer), "picked the paddle steamer on the beach (RideKind 123)")) { Finish("no steamer"); return; }
        if (me.SteamerDriven is not { } steamer) { Finish("not in the steamer"); return; }

        await Calm(me, steamer);
        if (!_walkOnly)
        {
            await Ahead(me, steamer);
            await Astern(me, steamer);
        }
        if (!await UpFromTheWheel(me)) { Finish("never stood up into the wheelhouse"); return; }
        await SeaState("gamey", 1f);
        await UpperDeck(me);
        await StairsAndSaloon(me);
        await Gangway(me);
        await Bow(me);
        await Overboard(me);
        await Seat(me);
        await Boarding(me);
        Finish(null);
    }

    /// <summary>
    /// <c>nyon</c> (real tiles, <c>--at</c> the landing): the steamer the berth placed lies alongside the
    /// Nyon pier (#377) and floats at its draught; then <see cref="Piers"/>.
    /// </summary>
    private async Task Nyon(FootPlayer me)
    {
        VehicleBody? Berth() => VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(SteamerBerth.BerthName);
        if (!await Until(() => Berth() != null, 90)) { Expect(false, "the steamer is placed at the Nyon landing"); return; }
        await Wait(12);
        var v = Berth()!;
        var chunks = me.Terrain!;
        chunks.TryGetWater(v.GlobalPosition, out float still, out _);
        chunks.TryGetHeight(v.GlobalPosition, out float bed);
        float draught = still - v.GlobalPosition.Y;
        var (e, n) = chunks.Origin!.ToLv95(v.GlobalPosition);
        Log(F($"at Nyon: LV95 {e:F0}/{n:F0}, heading {Mathf.RadToDeg(v.Rotation.Y):F0}°, draught {draught:F2} m, {still - bed:F1} m of water, keel {v.GlobalPosition.Y - bed:F1} m over the bed"));
        Expect(draught > 1.45f && draught < 1.9f, "floats at its draught");
        Expect(v.GlobalPosition.Y - bed > 0.3f, "clear of the lake bed");
        if (Landings.Find(SteamerBerth.LandingName)?.Berth == null) { Expect(false, "the landings have Nyon's pier (landings.json, or --landings <file>)"); return; }
        await Piers(me, v, SteamerBerth.LandingName);
    }

    /// <summary>
    /// <c>pier</c> (<c>--chunks fixture:lake</c>, quick): the fixture's landing (#377), planned like the
    /// real ones; a steamer placed at its berth by <see cref="SteamerBerth.AtPier"/>; then <see cref="Piers"/>.
    /// </summary>
    private async Task FixturePier(FootPlayer me)
    {
        await SeaState("calm", 0f);
        if (!await Until(() => Landings.Find(Lake.LandingName)?.Berth != null, 30)) { Expect(false, "the fixture's landing has a berth"); return; }
        var berth = Landings.Find(Lake.LandingName)!.Berth!;
        var chunks = me.Terrain!;
        SteamerBerth.Berth? at = null;
        if (!await Until(() => (at = SteamerBerth.AtPier(chunks, chunks.Origin!, berth)) != null, 60)) { Expect(false, "the water at the berth loads"); return; }
        SteamerBerth.Place(VehicleManager.Instance!, chunks.Origin!, at!.Value.Keel, at.Value.Yaw, "veh_steamer_pier", (byte)(1 << berth.Side));
        VehicleBody? v = null;
        if (!await Until(() => (v = VehicleManager.Instance?.GetNodeOrNull<VehicleBody>("veh_steamer_pier")) is { Posed: true }, 20)) { Expect(false, "the steamer is placed at the berth"); return; }
        await Wait(8);
        await Piers(me, v!, Lake.LandingName);
    }

    /// <summary>
    /// A landing's pier with the steamer alongside (#377): the berth floats it, the steamer lies there
    /// with its gangway open, the plank's foot is flush with the head's deck, the pier is solid; a
    /// player walks along the neck to the head, over the plank onto the main deck, and back onto the
    /// pier; then a boat is brought alongside the nearest jetty and its driver steps out onto it.
    /// </summary>
    private async Task Piers(FootPlayer me, VehicleBody steamer, string name)
    {
        var chunks = me.Terrain!;
        var origin = chunks.Origin!;
        var landing = Landings.Find(name)!;
        var berth = landing.Berth!;
        Log(F($"landing {landing.Name}: berth LV95 {berth.E:F1}/{berth.N:F1}, heading {berth.Heading:F0}°, {berth.Depth:F2} m of water (fits {berth.Fits}), head deck {berth.Deck - berth.Level:F2} m over the water, {landing.Ribbons.Count} ribbons"));
        Expect(berth.Fits && berth.Depth >= SteamerLines.Draught + SteamerBerth.Clearance, "the berth floats the steamer with its clearance");
        var keel = Landings.KeelWorld(berth, origin, SteamerBerth.FloatDraught);
        float off = MathX.FlatDistance(steamer.GlobalPosition, keel);
        float turn = Mathf.RadToDeg(Mathf.Abs(Mathf.AngleDifference(steamer.Rotation.Y, Landings.Yaw(berth, origin))));
        Expect(off < 1.0f && turn < 3f, F($"the steamer lies at the berth ({off:F2} m, {turn:F1}° off)"));
        Expect((steamer.BusDoors & (1 << berth.Side)) != 0, $"its gangway on the pier side stands open (gates {steamer.BusDoors})");

        // the plank (#383): tilted from its hinge to the head's face, its foot flush with the head's deck
        float deckY = origin.ToWorld(berth.E, berth.N, berth.Deck).Y;
        float side = berth.Side == 0 ? 1f : -1f;   // authored x: + port
        var (run, drop) = GangwayFit.Of(Frame(me)!.GlobalTransform, berth.Side);
        var plankFoot = Deck(me, side * (SteamerMeshBuilder.PlankEdge + run), SteamerMeshBuilder.DeckY - drop, 44.2f)!.Value;
        var space = me.GetWorld3D().DirectSpaceState;
        Vector3? DeckHit(Vector3 at)
        {
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(at + Vector3.Up * 3f, at + Vector3.Down * 3f, 1));
            return hit.Count > 0 ? hit["position"].AsVector3() : null;
        }
        var onHead = Deck(me, side * (SteamerMeshBuilder.PlankEdge + run + 1.2f), SteamerMeshBuilder.DeckY, 44.2f)!.Value;
        bool solid = await Until(() => DeckHit(onHead) is { } h && Mathf.Abs(h.Y - deckY) < 0.1f, 30);
        Log(F($"the plank: {run:F2} m out, {drop:+0.00;-0.00} m down ({Mathf.RadToDeg(Mathf.Atan2(drop, run)):F0}°), its foot {plankFoot.Y - deckY:+0.000;-0.000;0.000} m against the head's deck; the deck beside it hit at {(DeckHit(onHead)?.Y ?? float.NaN) - deckY:+0.000;-0.000} m"));
        Expect(solid, "the pier's head is solid where the gangway lands");
        Expect(Mathf.Abs(run - (float)(LandingPlanner.Default.FaceOffset - SteamerMeshBuilder.PlankEdge)) < 0.15f,
            "the plank reaches the head's face (it was fitted to the pier, not the plank as built)");
        Expect(Mathf.Abs(plankFoot.Y - deckY) < 0.012f, "the plank's foot is flush with the head's deck");

        // on the way to the head: 12 m along the pier's own neck, or 8 m back on the surveyed pier (a
        // road the roads draw, #377), across any ramp from it to the head
        var head = landing.Ribbons.First(r => !r.Rails);
        var hc = new[] { (head.Points[0][0] + head.Points[1][0]) / 2, (head.Points[0][1] + head.Points[1][1]) / 2 };
        // square from the ship toward the pier (its port side: left of the bow)
        double hdg = berth.Heading * Math.PI / 180, ax = -Math.Cos(hdg) * side, ay = Math.Sin(hdg) * side;
        var backMid = new[] { hc[0] + ax * head.Width / 2, hc[1] + ay * head.Width / 2, head.Points[0][2] };
        var neck = landing.Ribbons.FirstOrDefault(r => r.Rails);
        double D(double[] p) => (p[0] - berth.E) * (p[0] - berth.E) + (p[1] - berth.N) * (p[1] - berth.N);
        var near = neck == null ? backMid : D(neck.Points[0]) < D(neck.Points[^1]) ? neck.Points[0] : neck.Points[^1];
        var far = neck == null ? backMid : near == neck.Points[0] ? neck.Points[^1] : neck.Points[0];
        double len = Math.Sqrt((far[0] - near[0]) * (far[0] - near[0]) + (far[1] - near[1]) * (far[1] - near[1]));
        bool surveyed = len < 12;
        double[] start = surveyed
            ? new[] { far[0] + ax * 8, far[1] + ay * 8, far[2] }
            : new[] { near[0] + (far[0] - near[0]) * 12 / len, near[1] + (far[1] - near[1]) * 12 / len, near[2] + (far[2] - near[2]) * 12 / len };
        Log(F($"the head's deck {head.Points[0][2] - berth.Level:F2} m over the water; {(neck == null ? "no ramp: the head meets the surveyed pier at its height" : $"a {(surveyed ? "ramp" : "neck")} of {len:F1} m")}"));
        var neckSpot = origin.ToWorld(start[0], start[1], start[2] + 0.3);
        var headBack = origin.ToWorld(near[0], near[1], near[2] + 0.3);
        var path = surveyed && neck != null ? new[] { origin.ToWorld(far[0], far[1], far[2]), headBack, Vector3.Zero } : new[] { headBack, Vector3.Zero };
        await Until(() => chunks.HasCollisionAt(neckSpot), 30);
        me.Velocity = Vector3.Zero;
        me.GlobalPosition = neckSpot;
        bool standing = await Until(() => me.IsOnFloor(), 10);
        await Wait(1);
        float overNeck = me.GlobalPosition.Y - (neckSpot.Y - 0.3f);
        Expect(standing && Mathf.Abs(overNeck) < 0.35f, F($"standing on the {(surveyed ? "surveyed pier (a road)" : "pier's neck")} ({overNeck:+0.00;-0.00} m off its deck)"));
        await Shot("pier_moored", () =>
        {
            // from over the pier's side, its neck in front, the ship beyond
            var bow = Landings.Bow(berth, origin);
            var towardPier = new Vector3(bow.Z, 0, -bow.X) * side;
            var target = keel + Vector3.Up * 4f - bow * 8f;
            var eye = target + towardPier * 60f - bow * 45f + Vector3.Up * 20f;
            return new Transform3D(Basis.LookingAt(target - eye, Vector3.Up), eye);
        });

        // along the neck to the head, beside the gangway
        path[^1] = onHead;
        Expect(await WalkTo(me, path), $"along the {(surveyed ? (neck == null ? "surveyed pier" : "surveyed pier and its ramp") : "neck")} to the head, by the gangway ({WhereText(me)})");
        await Wait(0.5);
        Expect(!me.Aboard && Mathf.Abs(me.GlobalPosition.Y - deckY) < 0.15f, F($"on the head's deck ({me.GlobalPosition.Y - deckY:+0.00;-0.00} m), not aboard"));
        await Shot("pier_player", () =>
        {
            // from the pier's shore side, the player in front, the ship and its gangway behind
            var bow = Landings.Bow(berth, origin);
            var towardPier = new Vector3(bow.Z, 0, -bow.X) * side;
            var eye = me.GlobalPosition + towardPier * 8f - bow * 3.5f + Vector3.Up * 2.4f;
            var target = me.GlobalPosition + Vector3.Up * 1.3f - towardPier * 3f + bow * 1.5f;
            return new Transform3D(Basis.LookingAt(target - eye, Vector3.Up), eye);
        });
        // the plank edge-on from aft along the face, low: its tilt from the deck's edge to the head
        await Shot("gangway", () => OnShip(me, side * 5.3f, SteamerMeshBuilder.DeckY + 0.55f, 48.2f, side * 4.9f, SteamerMeshBuilder.DeckY, 43.6f));

        // over the plank onto the main deck
        float d = SteamerMeshBuilder.DeckY;
        Expect(await Walk(me, new[] { (side * 5.9f, 44.2f), (side * 3.4f, 44.2f), (side * 2.2f, 44.2f) }, d), $"over the gangway's plank ({WhereText(me)})");
        await Wait(0.8);
        Expect(me.Aboard && Mathf.Abs(Where(me).Y - d) < 0.25f, $"on the steamer's main deck, aboard ({WhereText(me)})");
        // and back ashore
        Expect(await Walk(me, new[] { (side * 3.4f, 44.2f), (side * 7.4f, 44.2f) }, d), $"back over the plank ({WhereText(me)})");
        await Wait(0.8);
        Expect(!me.Aboard && me.IsOnFloor() && Mathf.Abs(me.GlobalPosition.Y - deckY) < 0.15f, F($"back on the pier's head ({me.GlobalPosition.Y - deckY:+0.00;-0.00} m), ashore"));

        await JettyBoat(me, landing, neckSpot);
    }

    /// <summary>
    /// The harbour by the landing (#383): its jetty's marina boats moored at their places, a speedboat
    /// brought alongside a free place whose driver steps out onto the jetty (#377), one marina boat
    /// woken, taken and put back, and the boats counted per harbour. Since #554 the boats are dormant
    /// slots (<see cref="DormantVehicles"/>): drawn instanced until somebody touches one.
    /// </summary>
    private async Task JettyBoat(FootPlayer me, Landing landing, Vector3 away)
    {
        var chunks = me.Terrain!;
        var origin = chunks.Origin!;
        var vehicles = VehicleManager.Instance!;
        var jetty = Landings.Current.Jetties.MinBy(j => Math.Abs(j.Ribbon.Points[0][0] - landing.E) + Math.Abs(j.Ribbon.Points[0][1] - landing.N));
        if (jetty == null || DormantVehicles.Instance is not { } dormant) { Expect(false, "a jetty near the landing, and the dormant layer"); return; }
        bool Wet(BoatBerth b) => chunks.TryGetWater(origin.ToWorld(b.E, b.N, 0), out float l, out _)
            && chunks.TryGetHeight(origin.ToWorld(b.E, b.N, 0), out float bed) && l - bed >= DormantSlots.MarinaMinDepth;
        var berths = jetty.BoatBerths();
        VehicleSlot? At(BoatBerth b) => dormant.SlotAt(b.E, b.N);
        await Until(() => berths.All(b => !Wet(b) || At(b) != null), 30);
        int wet = berths.Count(Wet), moored = berths.Count(b => At(b) != null);
        // a moored boat floats: its keel under the still water, by its own draught
        float worst = berths.Where(b => At(b) != null).Select(b =>
        {
            var s = At(b)!.Value;
            var keel = origin.ToWorld(s.E, s.N, s.Height);
            return chunks.TryGetWater(keel, out float still, out _) ? Mathf.Abs(still - keel.Y - (b.Speedboat ? DormantSlots.SpeedboatDraught : DormantSlots.JetskiDraught)) : 99f;
        }).DefaultIfEmpty(0f).Max();
        Log(F($"jetty {jetty.Id}: {jetty.BoatSlots().Count} places, {berths.Count} chosen, {wet} with water enough: {moored} boats moored ({berths.Count(b => b.Speedboat && At(b) != null)} speedboats), keels {worst:F2} m off their draught at most"));
        Expect(moored == wet && moored > 0 && worst < 0.15f, "the jetty's marina boats lie at their places, afloat");

        // a free place with water, as far from the moored boats as there is
        var free = jetty.BoatSlots().Where(s => !berths.Any(b => b.Id == s.Id) && Wet(s))
            .OrderByDescending(s => berths.Select(b => (s.E - b.E) * (s.E - b.E) + (s.N - b.N) * (s.N - b.N)).DefaultIfEmpty(1e9).Min()).FirstOrDefault();
        if (free.Id == null) { Expect(false, "a free place along the jetty"); return; }
        var water = origin.ToWorld(free.E, free.N, 0);
        var (deckSpot, along) = OnRibbon(jetty.Ribbon, origin, water);
        float jettyDeck = deckSpot.Y;
        Log(F($"a speedboat at the free place {free.Id}, the jetty's deck {jettyDeck:F2} (world)"));
        if (!await Until(() => chunks.HasCollisionAt(deckSpot), 40)) Log("  the jetty's tile has no collision yet");
        me.Velocity = Vector3.Zero;
        me.GlobalPosition = deckSpot + Vector3.Up * 0.3f;
        await Until(() => me.IsOnFloor(), 8);
        await Wait(0.5);
        if (!me.SetRide(RideKind.Speedboat)) { Expect(false, $"a speedboat from the jetty ({WhereText(me)}, {me.WalkState})"); return; }
        WaterField.TryLevelAt(water, out float level);
        float yaw = Mathf.Atan2(-along.X, -along.Z);
        me.PlaceBoat(water with { Y = level - 0.25f }, yaw);
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        await Wait(4);
        me.RideControls = null;
        me.ExitVehicle();
        await Wait(1.2);
        Log(F($"out of the boat: swimming {me.IsSwimming}, on the floor {me.IsOnFloor()}, {me.GlobalPosition.Y - jettyDeck:+0.00;-0.00} m off the jetty's deck, {MathX.FlatDistance(me.GlobalPosition, deckSpot):F1} m from the spot beside the boat"));
        Expect(!me.IsSwimming && me.IsOnFloor() && Mathf.Abs(me.GlobalPosition.Y - jettyDeck) < 0.25f, "the driver steps out of the boat onto the jetty, not into the water");
        var boat = vehicles.GetChildren().OfType<VehicleBody>().Where(v => v.Kind == RideKind.Speedboat).MinBy(v => v.GlobalPosition.DistanceTo(water));
        var beside = new Vector3(along.Z, 0, -along.X);
        await Shot("jetty_boat", () =>
        {
            var at = boat?.GlobalPosition ?? water;
            var side = (at - deckSpot) with { Y = 0 };
            side = side.LengthSquared() > 0.01f ? side.Normalized() : beside;
            var eye = at + side * 12f - along * 7f + Vector3.Up * 4.5f;
            var target = (at + deckSpot) * 0.5f + Vector3.Up * 0.8f;
            return new Transform3D(Basis.LookingAt(target - eye, Vector3.Up), eye);
        });

        // the whole harbour from above its jetties
        var harbour = Landings.Current.Harbours().First(h => h.Contains(jetty));
        double he = harbour.SelectMany(j => j.Ribbon.Points).Average(p => p[0]), hn = harbour.SelectMany(j => j.Ribbon.Points).Average(p => p[1]);
        var centre = origin.ToWorld(he, hn, 0);
        if (WaterField.TryLevelAt(centre, out float hl)) centre.Y = hl;
        else centre.Y = jettyDeck;
        await Shot("marina", () =>
        {
            var eye = centre + new Vector3(-0.6f, 0, 0.8f).Normalized() * 70f + Vector3.Up * 28f;
            return new Transform3D(Basis.LookingAt(centre - eye, Vector3.Up), eye);
        });

        // one woken, then taken away, comes back dormant once its place is clear and nobody is near
        if (berths.Select(At).FirstOrDefault(s => s is { } d && !dormant.IsAwake(d)) is { } taken)
        {
            dormant.Wake(taken);
            bool live = await Until(() => vehicles.GetNodeOrNull<VehicleBody>(taken.NodeName) != null, 5);
            var woken = vehicles.GetNodeOrNull<VehicleBody>(taken.NodeName);
            Expect(live && dormant.IsAwake(taken) && woken != null
                && MathX.FlatDistance(woken.GlobalPosition, origin.ToWorld(taken.E, taken.N, taken.Height)) < 1.5f,
                $"a marina boat woken where it lay ({taken.NodeName})");
            if (woken != null)
            {
                double was = DormantVehicles.RespawnSeconds;
                DormantVehicles.RespawnSeconds = 2;
                vehicles.Claim(woken, _ => { });
                await Wait(0.5);
                Expect(vehicles.GetNodeOrNull(taken.NodeName) == null, "and taken away");
                me.Velocity = Vector3.Zero;
                me.GlobalPosition = away;
                bool back = await Until(() => !dormant.IsAwake(taken), 20);
                DormantVehicles.RespawnSeconds = was;
                Expect(back, "and put back at its place a while later, nobody near");
            }
        }

        // a count per harbour, of the jetties seen
        foreach (var h in Landings.Current.Harbours())
        {
            var places = h.SelectMany(j => j.BoatBerths()).ToList();
            int n = places.Count(b => At(b) != null);
            if (n == 0) continue;
            Log(F($"harbour of {h.Count} jetties at {h[0].Ribbon.Points[0][0]:F0}/{h[0].Ribbon.Points[0][1]:F0}: {n} boats moored of {places.Count} places"));
        }
    }

    /// <summary>The point of a ribbon's deck nearest a world point (world, on the deck), and the ribbon's direction there.</summary>
    private static (Vector3 At, Vector3 Along) OnRibbon(PierRibbon r, Core.WorldOrigin origin, Vector3 to)
    {
        Vector3 best = default, dir = Vector3.Forward;
        float bestD = float.MaxValue;
        for (int i = 1; i < r.Points.Count; i++)
        {
            var a = origin.ToWorld(r.Points[i - 1][0], r.Points[i - 1][1], r.Points[i - 1][2]);
            var b = origin.ToWorld(r.Points[i][0], r.Points[i][1], r.Points[i][2]);
            var ab = (b - a) with { Y = 0 };
            float t = ab.LengthSquared() < 1e-6f ? 0f : Mathf.Clamp(((to - a) with { Y = 0 }).Dot(ab) / ab.LengthSquared(), 0f, 1f);
            var p = a.Lerp(b, t);
            float d = MathX.FlatDistance(p, to);
            if (d < bestD) { bestD = d; best = p; dir = ab.Normalized(); }
        }
        return (best, dir);
    }

    /// <summary>Walks to world points in turn (level); false if it never got there.</summary>
    private async Task<bool> WalkTo(FootPlayer me, Vector3[] path, double timeout = 40)
    {
        int i = 0;
        me.WalkControls = () =>
        {
            if (i >= path.Length) return (Vector3.Zero, false);
            var to = (path[i] - me.GlobalPosition) with { Y = 0 };
            if (to.Length() < 0.35f) { i++; return (Vector3.Zero, false); }
            if (i == path.Length - 1 && to.Length() < 2.5f) return (to.Normalized() * Mathf.Clamp(to.Length() / 2.5f, 0.2f, 1f), false);
            return (to.Normalized(), false);
        };
        bool done = await Until(() => i >= path.Length, timeout);
        me.WalkControls = () => (Vector3.Zero, false);
        if (!done) Log($"  stuck walking to {path[Mathf.Min(i, path.Length - 1)]}: at {me.GlobalPosition}, {me.WalkState}");
        return done;
    }

    private bool Expect2(bool ok, string what) { Expect(ok, what); return ok; }

    private void Finish(string? fatal)
    {
        _each = null;
        if (_local() is { } me) { me.RideControls = null; me.WalkControls = null; }
        if (fatal != null) { _failures++; Log($"FAIL {fatal}"); }
        Log(_failures == 0 ? "RESULT: ok" : $"RESULT: FAILED ({_failures})");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    /// <summary>The berth search (<see cref="SteamerBerth.FindBerth"/>) from the fixture's shore: deep water past the shelf.</summary>
    private void Berth(FootPlayer me)
    {
        if (me.Terrain is not { } chunks) { Expect(false, "terrain for the berth search"); return; }
        var shore = At(Lake.ShoreX + 5, 200);
        var berth = SteamerBerth.FindBerth(chunks, shore);
        Expect(berth != null, berth is { } b
            ? F($"the berth search finds water to float it {b.FromLanding:F0} m off the shore ({b.Depth:F1} m deep, heading {Deg(b.Yaw):F0}°)")
            : "the berth search finds water to float it off the fixture's shore");
        if (berth is { } found)
            Expect(found.FromLanding > Lake.ShelfM - 30 && found.Depth >= SteamerLines.Draught + SteamerBerth.Clearance,
                "past the shelf, where the bed drops off");
    }

    /// <summary>Pulses an input <paramref name="n"/> times: the telegraph steps once per push.</summary>
    private async Task Ring(FootPlayer me, int n, bool ahead)
    {
        for (int k = 0; k < n; k++)
        {
            me.RideControls = () => new RideInput(ahead ? 1f : 0f, ahead ? 0f : 1f, 0f, false);
            await Wait(0.15);
            me.RideControls = () => new RideInput(0f, 0f, 0f, false);
            await Wait(0.15);
        }
    }

    private Func<RideInput> Hold(FootPlayer me, float yaw) => () =>
        new RideInput(0f, 0f, Mathf.Clamp(-3f * Mathf.AngleDifference(me.Rotation.Y, yaw), -1f, 1f), false);

    private async Task Calm(FootPlayer me, Steamer steamer)
    {
        var at = At(Lake.ShoreX + 600, 0);
        WaterField.TryLevelAt(at, out float level);
        me.PlaceBoat(at with { Y = level - 1.6f }, East);
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        await Wait(10);
        var s = me.BoatMotion;
        WaterField.TryLevelAt(me.GlobalPosition, out level);
        float draught = level - me.GlobalPosition.Y;
        Log(F($"calm, afloat: draught {draught:F2} m (La Suisse 1.68), pitch {Deg(s.Pitch):F2}°, roll {Deg(s.Roll):F2}°, drift {s.Velocity.Length():F2} m/s"));
        Expect(draught > 1.45f && draught < 1.9f, "floats at its draught");
        Expect(Mathf.Abs(Deg(s.Pitch)) < 1f && Mathf.Abs(Deg(s.Roll)) < 1f, "floats level in a calm");
        Expect(me.Decks.SetsBuilt == 0, "its driver builds no decks of its own");
        await Shot("parked_calm", () => Look(me, side: -1f, back: -0.35f, up: 0.16f, distance: 0.75f));
    }

    private async Task Ahead(FootPlayer me, Steamer steamer)
    {
        await Ring(me, 4, ahead: true);
        Expect(steamer.Order == Telegraph.Max, $"four pushes ring {Telegraph.Name(steamer.Order)} (FULL AHEAD)");
        me.RideControls = Hold(me, East);
        float at10 = 0f, t = 0f;
        _each = () =>
        {
            t += 1f / Engine.PhysicsTicksPerSecond;
            if (t < 10f) at10 = me.BoatMotion.WaterSpeed;
        };
        for (int i = 0; i < 55; i++)
        {
            await Wait(1);
            if (i == 44) await Shot("underway_wake", () => Look(me, side: 0.75f, back: 1f, up: 0.38f, distance: 1.05f));
            if (i == 48 && _shots)
            {
                // the helmsman's own view, with the HUD: first person for the picture, not saved
                me.ViewForCheck(false);
                await Wait(0.5);
                await Shot("wheelhouse_hud", null);
                me.ViewForCheck(true);
            }
        }
        _each = null;
        float speed = me.BoatMotion.WaterSpeed;
        Log(F($"FULL AHEAD from rest: {at10 * 3.6f:F1} km/h after 10 s, {speed * 3.6f:F1} km/h after 55 s, shaft {me.BoatMotion.Shaft:F2}, {steamer.Rpm:F0} rpm"));
        Expect(at10 < 3f, "gathers way slowly");
        Expect(speed > 5.5f, "and runs at speed with the paddles turning");
    }

    private async Task Astern(FootPlayer me, Steamer steamer)
    {
        var from = me.GlobalPosition;
        float v0 = me.BoatMotion.WaterSpeed;
        await Ring(me, 8, ahead: false);
        Expect(steamer.Order == -Telegraph.Max, $"eight pulls ring {Telegraph.Name(steamer.Order)} (FULL ASTERN)");
        me.RideControls = Hold(me, East);
        double start = GameClock.Now;
        bool stopped = await Until(() => me.BoatMotion.WaterSpeed < 0.1f, 120);
        float took = (float)(GameClock.Now - start);
        float run = MathX.FlatDistance(from, me.GlobalPosition);
        Log(F($"FULL ASTERN from {v0 * 3.6f:F0} km/h: stopped in {took:F0} s and {run:F0} m"));
        Expect(stopped && took > 15f && run > 60f, "a long stop");
        await Ring(me, 4, ahead: true);
        Expect(steamer.Order == 0, $"back to {Telegraph.Name(steamer.Order)}");
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        await Until(() => me.BoatMotion.Velocity.Length() < 0.3f, 40);
    }

    private async Task<bool> UpFromTheWheel(FootPlayer me)
    {
        me.RideControls = null;
        me.ExitVehicle();
        bool aboard = await Until(() => me.Aboard && me.DeckOn.StartsWith("v:"), 8);
        Expect(aboard, $"up from the wheel: standing in the wheelhouse of the parked steamer ({WhereText(me)})");
        await Wait(1);
        var w = Where(me);
        Expect(Mathf.Abs(w.Y - SteamerMeshBuilder.UpperY) < 0.3f && w.At > SteamerMeshBuilder.HouseFrom && w.At < SteamerMeshBuilder.HouseTo,
            F($"on the wheelhouse floor ({w.Y:F2} m over the keel, station {w.At:F1})"));
        return aboard;
    }

    private async Task UpperDeck(FootPlayer me)
    {
        me.Decks.MaxTilt = 0f;
        me.Decks.MaxAccel = 0f;
        float u = SteamerMeshBuilder.UpperY;
        Expect(await Walk(me, new[] { (0f, 34.6f), (1.5f, 35.6f), (1.5f, 41f), (0f, 43f), (0f, 55f) }, u),
            $"out of the wheelhouse and aft along the upper deck ({WhereText(me)})");
        // standing in the swell: carried by the deck as it heaves, pitches and rolls
        float lo = 99f, hi = -99f, worst = 0f, heaveLo = 9999f, heaveHi = -9999f;
        string start = me.DeckOn;
        bool off = false;
        _each = () =>
        {
            var w = Where(me);
            lo = Mathf.Min(lo, w.Y); hi = Mathf.Max(hi, w.Y);
            worst = Mathf.Max(worst, Mathf.Abs(w.X) + Mathf.Abs(w.At - 55f));
            if (me.DeckOn != start) off = true;
            if (Parked() is { } p) { heaveLo = Mathf.Min(heaveLo, p.GlobalPosition.Y); heaveHi = Mathf.Max(heaveHi, p.GlobalPosition.Y); }
        };
        for (int i = 0; i < 20; i++)
        {
            await Wait(1);
            if (i == 10) await Shot("upper_deck_swell", () => OnShip(me, 0.3f, u + 1.75f, 61f, 0f, u + 1.3f, 40f));
        }
        _each = null;
        Log(F($"20 s standing on the upper deck, gamey: feet {lo - u:F2}..{hi - u:F2} m off the deck, wandered {worst:F2} m, ") +
            F($"deck tilt up to {Deg(me.Decks.MaxTilt):F2}°, deck acceleration up to {me.Decks.MaxAccel:F2} m/s², stumble {me.Decks.Stumble.Length():F2} m/s, the ship heaving {heaveHi - heaveLo:F2} m"));
        Expect(!off && me.Aboard, "stays aboard the whole time");
        Expect(lo - u > -0.1f && hi - u < 0.35f, "on the deck, neither through it nor thrown off it");
        Expect(me.Decks.MaxTilt > Mathf.DegToRad(0.2f), "the deck heels and trims under the walker (the stumble feels it)");
        Expect(heaveHi - heaveLo > 0.08f, "the parked steamer rides the swell");
        Expect(worst < 2.5f, "and the walker is not slid across the deck");
    }

    private async Task StairsAndSaloon(FootPlayer me)
    {
        float u = SteamerMeshBuilder.UpperY, d = SteamerMeshBuilder.DeckY, sx = SteamerMeshBuilder.StairX;
        Expect(await Walk(me, new[] { (0f, 60.5f), (sx, 61.2f), (sx, 66f), (sx, 69.5f) }, u), $"down the stairs to the main deck ({WhereText(me)})");
        await Wait(0.5);
        Expect(Mathf.Abs(Where(me).Y - d) < 0.25f, F($"on the main deck at the stairs' foot ({Where(me).Y:F2})"));
        Expect(await Walk(me, new[] { (sx, 66f), (sx, 61.2f), (0f, 60.5f) }, d), $"and back up them ({WhereText(me)})");
        await Wait(0.5);
        Expect(Mathf.Abs(Where(me).Y - u) < 0.25f, F($"on the upper deck again ({Where(me).Y:F2})"));
        // down again, then forward under the upper deck between the two stairs, and along the side deck
        Expect(await Walk(me, new[] { (sx, 61.2f), (sx, 66f), (sx, 69.6f), (0f, 69.6f), (0f, 63f), (sx, 59f), (sx, 47f), (sx, 30f), (2.35f, 28.3f), (2.35f, 27f), (0.3f, 26.8f), (0.3f, 22f) }, d, run: true, timeout: 70),
            $"along the side deck past the paddle box and into the saloon ({WhereText(me)})");
        await Wait(0.5);
        var w = Where(me);
        Expect(Mathf.Abs(w.Y - d) < 0.25f && w.At > SteamerMeshBuilder.SaloonFrom && w.At < SteamerMeshBuilder.SaloonTo && Mathf.Abs(w.X) < SteamerMeshBuilder.SaloonHalf,
            F($"in the saloon ({w.X:F1}, station {w.At:F1})"));
        await Shot("saloon", () => OnShip(me, 0f, d + 1.65f, 27.6f, 0f, d + 1.2f, 14f));
    }

    private async Task Gangway(FootPlayer me)
    {
        float d = SteamerMeshBuilder.DeckY;
        Expect(await Walk(me, new[] { (0.3f, 26.8f), (2.35f, 27f), (2.35f, 28.3f), (2.9f, 30f), (3.5f, 42.9f) }, d, run: true), $"out to the port gangway ({WhereText(me)})");
        await Wait(0.5);
        var parked = Parked();
        if (me.ButtonInReach() == null && parked?.Visual is { } pv)
            foreach (var b in parked.Ride.Decks[0].Buttons)
                Log(F($"  button {b.Door} at {b.At} (node), chest {pv.GlobalTransform.AffineInverse() * (me.GlobalPosition + Vector3.Up * 1.1f)} (node), {(pv.GlobalTransform * b.At).DistanceTo(me.GlobalPosition + Vector3.Up * 1.1f):F2} m"));
        Expect(me.ButtonInReach() is { Door: 0 }, $"the gangway's button in reach ({me.ButtonInReach()?.Door})");
        Expect(me.TryInteract() && await Until(() => (parked?.BusDoors ?? 0) == 1, 3), $"E at the button opens the port gangway (gates {parked?.BusDoors})");
        Expect(await Walk(me, new[] { (3.5f, 44.2f), (5.3f, 44.2f) }, d - 0.2f), $"out on the plank ({WhereText(me)})");
        await Wait(0.5);
        Expect(me.Aboard && Where(me).Y < d - 0.05f, F($"on the plank, still aboard ({Where(me).Y:F2} over the keel)"));
        await Shot("gangway", () => OnShip(me, 16f, 4.6f, 52f, 4.2f, 3.8f, 44.2f));
        Expect(await Walk(me, new[] { (3.5f, 44.2f), (3.5f, 42.9f) }, d), $"back aboard ({WhereText(me)})");
    }

    private async Task Bow(FootPlayer me)
    {
        float d = SteamerMeshBuilder.DeckY;
        Expect(await Walk(me, new[] { (3.8f, 40f), (3.8f, 29f), (3.8f, 12f), (1.6f, 6.5f), (1.0f, 2.4f) }, d, run: true, timeout: 50), $"forward to the bow ({WhereText(me)})");
        await Wait(1);
        float fromMiddle = Parked() is { } p ? MathX.FlatDistance(p.GlobalPosition, me.GlobalPosition) : 0f;
        Expect(me.Aboard && me.Decks.SetsBuilt > 0 && Mathf.Abs(Where(me).Y - d) < 0.25f,
            F($"at the bow, {fromMiddle:F1} m from the ship's middle: still aboard, on its deck ({me.Decks.SetsBuilt} deck sets built)"));
        Expect(fromMiddle > 30f, "farther out than a bus's 30 m deck reach");
    }

    private async Task Overboard(FootPlayer me)
    {
        float d = SteamerMeshBuilder.DeckY, at = 12f;
        float rail = SteamerMeshBuilder.DeckHalf(SteamerMeshBuilder.Z(at)) - 0.05f;
        Expect(await Walk(me, new[] { (2.0f, 9.5f), (rail - 0.6f, at) }, d), $"to the rail on the foredeck ({WhereText(me)})");
        // over the rail: up on its cap, then a step out
        if (Deck(me, rail, d + SteamerMeshBuilder.RailHeight + 0.05f, at) is { } top) me.GlobalPosition = top;
        int i = 0;
        me.WalkControls = () => i++ < 30 && Deck(me, rail + 3f, d, at) is { } out_ ? (((out_ - me.GlobalPosition) with { Y = 0 }).Normalized(), false) : (Vector3.Zero, false);
        bool swimming = await Until(() => me.IsSwimming, 8);
        me.WalkControls = () => (Vector3.Zero, false);
        Expect(swimming && !me.Aboard, $"over the rail: in the water, swimming (#301), not carried ({WhereText(me)})");
        if (swimming && Parked() is { } ship) await HullContact(me, ship);
        // back up the boarding ladder on the hull (#384), forward climbing it as a rope ladder
        float lx = SteamerMeshBuilder.LadderX, la = SteamerMeshBuilder.LadderAt;
        if (Deck(me, lx + 1.2f, d, la) is { } foot) me.Swim.StartAtSurface(foot);
        await Wait(0.5);
        bool swimmingThere = me.IsSwimming, grabbed = swimmingThere && me.TryInteract();
        Expect(swimmingThere && grabbed && me.OnShipLadder,
            $"E swimming by the ladder gets onto it ({WhereText(me)}, swimming {swimmingThere}, E took {grabbed}, on it {me.OnShipLadder})");
        me.ForceLadderClimb = 1f;
        await Wait(0.5);
        await Shot("ladder_climb", () => OnShip(me, lx + 7f, SteamerMeshBuilder.DeckY + 0.6f, la + 6f, lx, SteamerMeshBuilder.DeckY - 0.6f, la));
        float midway = Where(me).Y;
        bool aboard = await Until(() => me.Aboard && !me.IsSwimming && !me.OnShipLadder, 8);
        me.ForceLadderClimb = null;
        await Wait(0.5);
        Log(F($"on the ladder: {midway:F2} m over the keel after 0.5 s of climbing"));
        Expect(aboard && Mathf.Abs(Where(me).Y - d) < 0.3f, $"climbs the ladder over the rail onto the deck ({WhereText(me)})");
        await Shot("ladder", () => OnShip(me, lx + 9f, SteamerMeshBuilder.DeckY + 1.2f, la + 7f, lx, SteamerMeshBuilder.DeckY - 0.4f, la));
    }

    /// <summary>
    /// #378: in the water beside the parked ship's foredeck on the gamey swell, the swimmer strokes into its side
    /// and meets the hull's collision box where the hull is drawn (heave, pitch, roll), not pushed under.
    /// </summary>
    private async Task HullContact(FootPlayer me, VehicleBody ship)
    {
        if (_shots) HullTouch.Overlay(ship);
        // at the surface off the foredeck, 1.2 m out from the hull's widest (it has come up from its plunge)
        var swim = HullTouch.Swim(this, me, ship, 10, along: 20f);
        if (_shots)
        {
            await Until(() => me.GetSlideCollisionCount() > 0 && !me.Swim.HeadUnderwater, 8);
            float side = Mathf.Sign((me.GlobalPosition - ship.GlobalPosition).Dot(ship.GlobalTransform.Basis.X));
            // beside the swimmer, from out on the water; then the whole ship abeam, at the water
            await Shot("hull_touch", () =>
            {
                var across = (ship.GlobalTransform.Basis.X with { Y = 0 }).Normalized() * side;
                var aft = (ship.GlobalTransform.Basis.Z with { Y = 0 }).Normalized();
                var target = me.GlobalPosition + Vector3.Up * 1.4f;
                var eye = target + across * 9f + aft * 4f + Vector3.Up * 2.2f;
                return new Transform3D(Basis.LookingAt(target - eye, Vector3.Up), eye);
            });
            await Shot("hull_side", () => Look(me, side: side, back: 0.02f, up: 0.03f, distance: 0.75f));
        }
        var touch = await swim;
        Log($"swimming into its side, gamey: {touch}");
        Expect(touch.Frames > 100 && touch.WorstPose < 0.03f, "the hull's collision box is posed as the ship is drawn");
        Expect(touch.MaxTilt > 0.3f, F($"the box pitches and rolls with it on the swell ({touch.MaxTilt:F1}°)"));
        // one convex shape: the topsides' flare is drawn curving out, the shape's side is straight (~10 cm)
        Expect(touch.Contacts > 10 && touch.WorstOff < 0.15f, "a swimmer meets the hull where it is drawn");
        // against the flare a crest can wash over the swimmer for a moment (feet 2.6 m down once): not held under
        Expect(touch.UnderFor < 1.5f, "and is not held under by it");
    }

    private async Task Seat(FootPlayer me)
    {
        float d = SteamerMeshBuilder.DeckY;
        Expect(await Walk(me, new[] { (3.5f, 42.9f), (2.9f, 30f), (2.35f, 28.3f), (2.35f, 27f), (0.3f, 26.4f), (0.45f, 26f) }, d), $"back to the saloon's last row ({WhereText(me)})");
        Expect(me.TryInteract() && await Until(() => me.Ride == RideKind.Steamer && me.SeatIndex > 0, 5), $"E sits down (seat {me.SeatIndex}, the steamer taken driverless)");
        await Wait(2);
        bool up = me.TryInteract();
        for (int i = 0; i < 16 && !(me.Ride == RideKind.OnFoot && me.Aboard); i++)
        {
            await Wait(0.5);
            Log(F($"  standing up: ride {me.Ride}, at {me.GlobalPosition}, parked {Parked()?.GlobalPosition}, posed {Parked()?.Posed}, {WhereText(me)}, {me.WalkState}"));
        }
        Expect(up && me.Ride == RideKind.OnFoot && me.Aboard, $"E stands up into the saloon ({WhereText(me)})");
    }

    /// <summary>
    /// E from a quay beside the parked steamer, both ways of "Get in buses and ships from outside"
    /// (#384): on (the default) it takes the wheel, as a bus; off it does nothing, and the player walks
    /// aboard by the gangway (its button opens it) instead.
    /// </summary>
    private async Task Boarding(FootPlayer me)
    {
        await SeaState("calm", 0f);
        await Wait(3);
        var settings = GameSettings.Current;
        bool was = settings.BoardWalkableFromOutside;
        float d = SteamerMeshBuilder.DeckY, top = d - SteamerMeshBuilder.PlankDrop;
        float inner = SteamerMeshBuilder.PlankEdge + SteamerMeshBuilder.PlankOut, outer = inner + 7f;
        var size = new Vector3(outer - inner, 8f, 14f);
        var quay = new StaticBody3D { Name = "TestQuay" };
        quay.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        quay.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.55f, 0.52f) } });
        GetTree().CurrentScene.AddChild(quay);
        // on the quay at the port gangway (or along it, out of the buttons' reach), the ship as it lies now
        async Task<bool> OnQuay(float at, float x)
        {
            if (Frame(me) is not { } f) return false;
            var t = f.GlobalTransform;
            quay.GlobalTransform = new Transform3D(new Basis(Vector3.Up, t.Basis.GetEuler().Y),
                t * BoatMeshBuilder.Flip(new Vector3((inner + outer) * 0.5f, top - size.Y * 0.5f, SteamerMeshBuilder.Z(44.2f))));
            me.GlobalPosition = t * BoatMeshBuilder.Flip(new Vector3(x, top + 0.05f, SteamerMeshBuilder.Z(at)));
            me.Velocity = Vector3.Zero;
            await Wait(1.5);
            return !me.Aboard && me.Ride == RideKind.OnFoot;
        }

        settings.BoardWalkableFromOutside = true;
        Expect(await OnQuay(44.2f, inner + 0.3f), $"on a quay beside the port gangway ({WhereText(me)})");
        Log($"  E would: {VehicleReach.Find(me)?.Action ?? "nothing"} ({(Parked() is { } pk ? pk.Name : "no parked steamer")}, enterable {(Parked() is { } pp && VehicleManager.Instance!.Enterable(pp))})");
        Expect(me.TryInteract() && await Until(() => me.Ride == RideKind.Steamer && me.SeatIndex == 0, 5),
            "\"Get in buses and ships from outside\" on (the default): E from the quay takes the wheel, as a bus");
        me.ExitVehicle();
        await Until(() => me.Aboard, 8);

        settings.BoardWalkableFromOutside = false;
        Expect(await OnQuay(49f, inner + 0.3f), $"back on the quay, along the ship ({WhereText(me)})");
        me.TryInteract();
        await Wait(2);
        Expect(me.Ride == RideKind.OnFoot && !me.Aboard, $"off: E from the quay does nothing to the ship ({me.Ride}, {WhereText(me)})");
        // so walk aboard: the gangway's button opens it, over the plank onto the deck
        var parked = Parked();
        Expect(await Walk(me, new[] { (inner + 0.45f, 43.1f) }, top), $"to the gangway's outside button ({WhereText(me)})");
        await Wait(0.5);
        if (me.ButtonInReach() == null && parked?.Visual is { } pv)
            foreach (var b in parked.Ride.Decks[0].Buttons)
                Log(F($"  button {b.Door} at {b.At} normal {b.Normal}, chest {pv.GlobalTransform.AffineInverse() * (me.GlobalPosition + Vector3.Up * 1.1f)} (node)"));
        // shut, as someone aboard may have left it: its button outside, reached from the quay, opens it
        if ((parked?.BusDoors & 1) == 1) parked!.ToggleDoor(1);
        await Wait(0.5);
        Expect(me.ButtonInReach() is { Door: 0 } && me.TryInteract() && await Until(() => (parked?.BusDoors & 1) == 1, 3), $"its button, reached from the quay, opens the gangway (gates {parked?.BusDoors})");
        Expect(await Walk(me, new[] { (inner + 0.4f, 44.2f), (3.4f, 44.2f), (2.4f, 44.2f) }, d), $"over the plank ({WhereText(me)})");
        await Wait(1);
        Expect(me.Aboard && Mathf.Abs(Where(me).Y - d) < 0.25f, $"off: walked aboard by the gangway instead ({WhereText(me)})");
        settings.BoardWalkableFromOutside = was;
        quay.QueueFree();
    }

    // ---- pictures ---------------------------------------------------------------------------------

    /// <summary>A camera looking at the ship from its side (+1 starboard), behind, above, at a distance in ship lengths.</summary>
    private Transform3D Look(FootPlayer me, float side, float back, float up, float distance)
    {
        var body = (Node3D?)Parked() ?? me;
        var b = body.GlobalTransform.Basis;
        var right = (b.X with { Y = 0 }).Normalized();
        var aft = (b.Z with { Y = 0 }).Normalized();
        var target = body.GlobalPosition + Vector3.Up * 5f;
        var eye = target + (right * side + aft * back).Normalized() * (76f * distance) + Vector3.Up * (76f * distance * up);
        return new Transform3D(Basis.LookingAt(target - eye, Vector3.Up), eye);
    }

    /// <summary>A camera fixed to the ship, from (x, y, station) toward (x, y, station), authored: the horizon tilts as the deck does.</summary>
    private Transform3D OnShip(FootPlayer me, float x, float y, float at, float tx, float ty, float tat)
    {
        if (Frame(me) is not { } f) return Transform3D.Identity;
        var t = f.GlobalTransform;
        var eye = t * BoatMeshBuilder.Flip(new Vector3(x, y, SteamerMeshBuilder.Z(at)));
        var target = t * BoatMeshBuilder.Flip(new Vector3(tx, ty, SteamerMeshBuilder.Z(tat)));
        return new Transform3D(Basis.LookingAt(target - eye, t.Basis.Y.Normalized()), eye);
    }

    /// <summary>A picture: from <paramref name="where"/> (followed while it settles), or through the player's own camera with the HUD when null.</summary>
    private async Task Shot(string name, Func<Transform3D>? where)
    {
        if (!_shots || _cam == null) return;
        var before = GetViewport().GetCamera3D();
        if (where != null)
        {
            _follow = where;
            _cam.GlobalTransform = where();
            _cam.MakeCurrent();
        }
        for (int i = 0; i < 6; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var args = OS.GetCmdlineUserArgs();
        int si = Array.IndexOf(args, "--style");
        string style = si >= 0 && si + 1 < args.Length ? args[si + 1].Replace('+', 'p').Replace('-', 'm') : "default";
        string dir = ProjectSettings.GlobalizePath($"res://test_output/steamer/{style}");
        System.IO.Directory.CreateDirectory(dir);
        string file = System.IO.Path.Combine(dir, $"{name}.png");
        var error = GetViewport().GetTexture().GetImage().SavePng(file);
        Log($"shot {file}: {error}");
        _follow = null;
        if (where != null) before?.MakeCurrent();
    }
}
