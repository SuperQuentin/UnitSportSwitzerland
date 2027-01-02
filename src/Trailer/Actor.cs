using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using UnitSport.Cinema;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// One <see cref="Cast"/> member in the world: a <see cref="FootPlayer"/> put at its spot (or on its
/// road), mounted, launched and moved as its <see cref="Drive"/> says, as the probes do
/// (<see cref="DriveProbe"/>, <see cref="RideProbe"/>, <see cref="FlightCheckProbe"/>,
/// <see cref="BoatCheck"/>). An NPC body (no camera, its own ground anchor) unless it walks: an NPC
/// on foot only stands.
/// </summary>
public sealed class Actor
{
    public readonly Cast Spec;
    public readonly int Index;
    public FootPlayer? Body { get; private set; }

    /// <summary>Placed, mounted and launched: ready for the director's "go".</summary>
    public bool Ready { get; private set; }
    public string? Failed { get; private set; }

    /// <summary>Prints where it is twice a second (<c>--trailer-log</c>), to time a shot.</summary>
    public static readonly bool Log = CmdArgs.Has("--trailer-log");

    private readonly ChunkManager _chunks;

    /// <summary>The director's ground: the earth world's under <c>--frame earth</c> (#2294).</summary>
    private IWorldGround Land => (_stage as TrailerDirector)?.Ground ?? _chunks.Ground;
    private readonly WorldOrigin _origin;
    private readonly Node _stage;
    private readonly RouteBook _routes;
    private AutoPilot? _pilot;
    private RaceRoute? _route;
    private string RouteKey => Spec.Route ?? $"#{Index}";
    private double _moving = -1, _logged;
    private Vector3 _ahead = Vector3.Forward;
    private bool _launched, _afloat, _onRamp;
    private double _swimWait;
    private int _fightShown = -1;
    private float _arc = float.NaN;

    /// <summary>The shot's other actors by index, for one that boards another's machine.</summary>
    private readonly System.Func<int, Actor?> _cast;

    public Actor(Cast spec, int index, Node stage, ChunkManager chunks, WorldOrigin origin, RouteBook routes, System.Func<int, Actor?> cast)
    {
        Spec = spec;
        Index = index;
        _stage = stage;
        _chunks = chunks;
        _origin = origin;
        _routes = routes;
        _cast = cast;
    }

    /// <summary>A point of the shot's set in world space (<see cref="Cast.InSet"/>); null with no set.</summary>
    public System.Func<Vector3, Vector3?> SetPoint { get; init; } = _ => null;

    private bool OnRoad => Spec.Drive is Drive.Road or Drive.Follow || Spec.Route != null;
    private bool Boat => Spec.Board != null && Spec.Drive != Drive.Fly && !Spec.Swim;

    /// <summary>
    /// The top of a landed saucer's open ramp for <see cref="Cast.DownRamp"/> (the director's: a
    /// craft's or an actor's, its board made solid): the feet there, the compass bearing down it, and
    /// the saucer's body to pass through (an actor's); null until the ramp is down.
    /// </summary>
    public System.Func<RampOf, (Vector3 Feet, float Bearing, PhysicsBody3D? Host)?> RampTop { get; init; } = _ => null;

    /// <summary>A spot on the surface, in this frame's world space (null: the ground is not in yet).</summary>
    private Vector3? Ground(Spot spot)
    {
        var at = _origin.ToWorld(spot.E, spot.N, 0);
        // the surface is enough: the body (an NPC anchors its own ground) waits for its collision itself
        if (!Land.TryGetSurface(at, out float g)) return null;
        return at with { Y = g };
    }

    /// <summary>One physics step before the go: road, placement, mount, launch. Idempotent once ready.</summary>
    public void Prepare()
    {
        if (Ready || Failed != null) return;
        if (OnRoad && _route == null)
        {
            switch (_routes.Get(RouteKey, Spec, _chunks, _origin))
            {
                case RouteBook.State.Building: return;
                case RouteBook.State.None: Failed = "no road near its spot"; return;
            }
            _route = _routes.Route(RouteKey);
        }

        if (Body == null)
        {
            Spawn();
            return;
        }

        if (Spec.Swim && !_afloat)
        {
            // stood on the shore (or the shallows): now at the surface at its spot. The water is asked at
            // the surface's height, and a body not yet down on its floor is put in all the same after a
            // second: a walker dropped on a wet spot floats and never stands (it timed out placing, #882)
            var into = _origin.ToWorld(Spec.At.E, Spec.At.N, Body.GlobalPosition.Y);
            _swimWait += Body.GetPhysicsProcessDeltaTime();
            if (!Body.IsOnFloor() && !Body.IsSwimming && _swimWait < 1.0) return;
            if (!World.WaterField.TryLevelAt(into, out float surface))
            {
                if (_swimWait > 20.0) Failed = "no water at its spot";
                return;
            }
            if (!Body.Swim.StartAtSurface(into with { Y = surface }))
            {
                if (_swimWait > 20.0) Failed = "it could not start swimming there";
                return;
            }
            Body.Rotation = new Vector3(0, -Mathf.DegToRad(WorldBearing(into, Spec.Heading)), 0);
            _afloat = true;
        }
        if (!Body.IsOnFloor() && !_launched && !_afloat) return;
        // a boat is mounted and put on the water in one step: a steamer left mounted on its dry spot
        // for a frame stands in whatever is there (Chillon's castle and railway), and is wrecked
        if (Boat && !_afloat && !World.WaterField.TryLevelAt(_origin.ToWorld(Spec.At.E, Spec.At.N, 0), out _)) return;
        if (Spec.Ride != RideKind.OnFoot && Body.Ride != Spec.Ride)
        {
            if (!Body.SetRide(Spec.Ride)) { Failed = $"mount {Spec.Ride} refused"; return; }
            if (Spec.Setup != 0) Body.SetCarSetup(Spec.Setup);
            if (Body.Vehicle is Car car) car.Headlights = Spec.Lights;
            Body.DoorsOpen = Spec.Doors;
            if (Spec.Trailer >= 0 && !Body.SpawnTrailer(Spec.Trailer, 1f)) GD.PrintErr($"[trailer] actor {Index}: trailer {Spec.Trailer} refused");
        }
        if (Boat && !_afloat)
        {
            // got in on the shore: now on the water at its spot
            var at = _origin.ToWorld(Spec.At.E, Spec.At.N, 0);
            if (!World.WaterField.TryLevelAt(at, out float level)) return;
            float heading = WorldBearing(at, Spec.Heading);
            Body.PlaceBoat(at with { Y = level - Spec.Draught }, -Mathf.DegToRad(heading), Forward(heading) * Spec.Launch);
            _afloat = true;
        }
        if (Spec.Drive == Drive.Fly && !_launched)
        {
            var at = _origin.ToWorld(Spec.At.E, Spec.At.N, 0);
            float floor = Land.TryGetSurface(at, out float g) ? g : Body.GlobalPosition.Y;
            float y = Spec.At.Agl ? floor + Spec.At.H : Spec.At.H;
            float heading = WorldBearing(at, Spec.Heading);
            Body.Rotation = new Vector3(0, -Mathf.DegToRad(heading), 0);
            float climb = Mathf.DegToRad(Spec.Climb);
            Body.DebugLaunch(at with { Y = y }, (Forward(heading) * Mathf.Cos(climb) + Vector3.Up * Mathf.Sin(climb)) * Spec.Launch);
            _launched = true;
        }
        if (_route != null && Spec.Drive == Drive.Road)
        {
            _pilot = AutoPilot.For(_route, Body);
            if (_pilot == null) { Failed = $"no autopilot for {Spec.Ride}"; return; }
            _pilot.Temperament(Spec.Skill, Spec.Aggression, 4000 + Index);
            _pilot.Go = false;
            // the pilot looks for its place on the line forward from the start: one put down along a
            // zigzag would stop at the leg before, metres away, and drive that one
            _pilot.D.Near = _route.Line.IndexAt(_arc);
        }
        if (Spec.Lowered && Body.Vehicle is Truck farm) farm.Lowered = true;
        Body.DanceId = Spec.Dance;
        Body.HeldItemId = Spec.Item;
        Body.HeadwearId = Spec.Headwear;
        if (Spec.Radio > 0) Body.HeldRadio = new Items.RadioPlay(Spec.Radio, Net.ClockSync.ServerNow, 36000f).Encode();
        if (Spec.FirstPerson) Body.ViewForCheck(thirdPerson: false);
        Ready = true;
    }

    /// <summary>
    /// The door <see cref="Cast.FromDoor"/> comes out of: the nearest one to the spot, a person's door
    /// before a vehicle's, within 60 m flat, whichever side of the house the spot is and whatever the
    /// storey's height. The game's own search (<see cref="Interiors.DoorIndex.NearestEntrance"/>) asks
    /// what a player standing there could open, and ruled out a farmhouse's door from its yard (behind
    /// its wall) and IKEA's (raised); the director only wants the house's door (#882). Null (and the
    /// doors near it in the log) when none is drawn.
    /// </summary>
    private Interiors.DoorIndex.Entry? DoorFor(Vector3 near)
    {
        Interiors.DoorIndex.Entry? best = null;
        float bestScore = 60f;
        foreach (var e in Interiors.DoorIndex.All())
        {
            float d = MathX.Flat(e.World - near).Length();
            float score = d + (e.Vehicle ? 15f : 0f) + (e.Key.Slot == 0 ? 0f : 5f);
            if (score < bestScore) { bestScore = score; best = e; }
        }
        if (best == null && !_doorLogged)
        {
            _doorLogged = true;
            var nearest = Interiors.DoorIndex.All().OrderBy(e => MathX.Flat(e.World - near).Length()).Take(3)
                .Select(e => $"{MathX.Flat(e.World - near).Length():F0} m ({e.Kind})");
            GD.PrintErr($"[trailer] actor {Index}: no door within 60 m of its spot; nearest: {string.Join(", ", nearest)}");
        }
        return best;
    }

    private bool _doorLogged;

    /// <summary>A flat unit vector along a world bearing (degrees clockwise from −Z, +X at 90).</summary>
    private static Vector3 Forward(float bearing) =>
        new(Mathf.Sin(Mathf.DegToRad(bearing)), 0f, -Mathf.Cos(Mathf.DegToRad(bearing)));

    /// <summary>
    /// Its compass bearing (degrees from true north: the director loaded the shot so, #1504) at a world point as a
    /// world bearing in this frame.
    /// </summary>
    private float WorldBearing(Vector3 at, float trueBearing) =>
        -Mathf.RadToDeg(TrueNorth.WorldYaw(_origin.Frame, at, -Mathf.DegToRad(trueBearing)));

    private void Spawn()
    {
        Vector3 at;
        // its bearing from true north until a branch below finds a world one (from a host, a door, a road, a ramp)
        float bearing = Spec.Heading;
        bool scripted = true;
        Vector3? carried = null;
        FootPlayer? carrier = null;
        if (Spec.Aboard >= 0)
        {
            // on another actor's machine once that one is afloat or in the air, moving as it moves
            if (_cast(Spec.Aboard) is not { Ready: true, Body: { } host }) return;
            at = host.GlobalTransform * Spec.Deck;
            bearing = Mathf.RadToDeg(-host.Rotation.Y) + Spec.Heading;
            scripted = false;
            carried = host.Velocity;
            carrier = host;
        }
        else if (Spec.InSet is { } local)
        {
            // in the shot's set: on its floor, inside (see below)
            if (SetPoint(local) is not { } inSet) return;
            at = inSet;
            // a set's own axes, built under the ground: no north of the Earth in there
            scripted = false;
        }
        else if (Spec.DownRamp is { } ramp)
        {
            // at the top of a landed saucer's open ramp, facing down it, its board solid under the feet
            if (RampTop(ramp) is not { } top) return;
            at = top.Feet;
            bearing = top.Bearing;
            scripted = false;
            carrier = top.Host as FootPlayer;
            _onRamp = true;
        }
        else if (Spec.FromDoor)
        {
            // on the step of the door nearest its spot, facing out, the door asked open
            var near = _origin.ToWorld(Spec.At.E, Spec.At.N, 0);
            if (!Land.TryGetSurface(near, out float ng)) return;
            if (DoorFor(near with { Y = ng }) is not { } door) return;
            var outward = (door.Outward with { Y = 0 }).Normalized();
            at = door.World + outward * 0.8f;
            if (Land.TryGetSurface(at, out float dg)) at.Y = dg;
            bearing = Mathf.RadToDeg(Mathf.Atan2(outward.X, -outward.Z));
            scripted = false;
            Interiors.InteriorManager.Instance?.OpenDoorForCamera(door.World + outward * 1.5f, 6f);
        }
        else if (_route != null)
        {
            float s = Mathf.Clamp(_routes.StartArc(RouteKey) + Spec.Arc, 2f, _route.Line.Length - 2f);
            at = _route.Line.PointAt(s);
            var fwd = MathX.Flat(_route.Line.PointAt(s + 2f) - _route.Line.PointAt(s - 2f)).Normalized();
            bearing = Mathf.RadToDeg(Mathf.Atan2(fwd.X, -fwd.Z));
            scripted = false;
            if (!Land.TryGetHeight(at, out float rg)) return;
            at.Y = rg;
            _arc = s;
        }
        else if (Ground(Spec.Board ?? Spec.At) is { } g) at = g;
        else return;
        if (scripted) bearing = WorldBearing(at, bearing);

        // an NPC body anchors its own ground and has no camera; one on foot only stands (on the ground,
        // under a deck: it never boards one), so a walker is not one, nor one aboard a machine
        // a walker with scripted jumps and crouches is one too: an NPC reads them (FootActions), a player the keys;
        // and a swimmer is not (it strokes with its walk)
        bool npc = (Spec.Drive != Drive.Walk || Spec.Actions != null) && Spec.Aboard < 0 && !Spec.Swim && Spec.DownRamp == null;
        // a figure's look is found by its rider index (Appearance.For): a player's is its peer's, the
        // same for every actor here, so an NPC is named as a race entrant of owner 0 (an index of its
        // own) and its look registered there; a walker registers its own, the one walking in its shot
        var name = npc ? Net.PlayerReplication.NodeName(Net.PlayerReplication.NpcId(0, Index + 1)) : $"Actor{Index}";
        var body = new FootPlayer { Name = name, Terrain = Land, Npc = npc };
        body.Rotation = new Vector3(0, -Mathf.DegToRad(bearing), 0);
        body.AppearanceBits = Spec.Who?.AppearanceBits ?? Avatar.Appearance.ForSeed(Spec.Seed).Pack();
        if (npc) Avatar.Appearance.Register(body.RiderIndex(), body.AppearanceBits);
        if (Spec.Who is { } who) body.OutfitBits = who.OutfitBits;
        if (Spec.Who?.Suit is { } suit) body.FursuitCode = suit.Encode();
        // a suit is kept by rider index, the same for every shot's actor here: set, or taken off, before the figure is built
        if (npc) Avatar.FursuitRegistry.Register(body.RiderIndex(), body.FursuitCode);
        _stage.AddChild(body);
        // put down inside the machine's hull, which would take it for a crash (a wrecked steamer, a
        // wrecked freighter): only the deck the walk builds round it is solid to it, as for a player aboard
        if (carrier != null)
        {
            body.AddCollisionExceptionWith(carrier);
            carrier.AddCollisionExceptionWith(body);
        }
        if (carried is { } v)
        {
            body.DebugLaunch(at + Vector3.Up * 0.3f, v);
            _launched = true;
        }
        // in a set, far under the ground: inside, as in an interior, so nothing measures it against the terrain
        else if (Spec.InSet != null) body.EnterInterior("trailer-set", at + Vector3.Up * 0.95f, -Mathf.DegToRad(bearing));
        else body.GlobalPosition = at + Vector3.Up * (Spec.FromDoor || _onRamp ? 0.95f : 1.2f);
        _ahead = Forward(bearing);
        Body = body;
    }

    /// <summary>Starts it moving (the pre-roll begins): the controls are handed over from now on.</summary>
    public void Go(System.Func<Actor, IEnumerable<AutoPilot.Other>> others)
    {
        if (Body == null || !Ready) return;
        _moving = 0;
        var body = Body;
        switch (Spec.Drive)
        {
            case Drive.Road when _pilot != null:
                var pilot = _pilot;
                body.RideControls = () => pilot.Drive((float)body.GetPhysicsProcessDeltaTime(), _moving >= Spec.GoAt, others(this));
                break;
            case Drive.Follow when _route != null:
                body.RideControls = () => _moving < Spec.GoAt ? new RideInput(0f, 1f, 0f, false, Handbrake: true) : Follow(body);
                break;
            case Drive.Controls when Spec.Controls != null:
                body.RideControls = () => Spec.Controls(_moving);
                break;
            case Drive.Fly:
                body.FlyControls = Spec.Flight != null
                    ? () => Spec.Flight(_moving)
                    : () => new FlightInput(Vector2.Zero, 0f, 0f, 0f, 0f, false, false, 0f);
                break;
            case Drive.Walk when Spec.Walk != null:
                body.WalkControls = () =>
                {
                    var (wish, run) = Spec.Walk(_moving);
                    var b = body.GlobalBasis;
                    var right = (b.X with { Y = 0 }).Normalized();
                    var ahead = (-b.Z with { Y = 0 }).Normalized();
                    return ((right * wish.X + ahead * wish.Y).LimitLength(1f), run);
                };
                // jumps and crouches scripted (a slide, a wall jump, a base jump), the wingsuit flown after
                if (Spec.Actions != null) body.FootActions = () => { var (jump, crouch) = Spec.Actions(_moving); return (jump, crouch, false); };
                if (Spec.Flight != null) body.FlyControls = () => Spec.Flight(_moving);
                break;
            case Drive.Stand when Body.Vehicle is Flyer:
                // a flyer left standing (a landed saucer): no stick, so it sits on its legs, or hovers where it is
                body.FlyControls = () => new FlightInput(Vector2.Zero, 0f, 0f, 0f, 0f, false, false, 0f);
                break;
            case Drive.Stand when Spec.Ride != RideKind.OnFoot:
                body.RideControls = () => new RideInput(0f, 0f, 0f, false, Handbrake: true);
                break;
            case Drive.Stand when Spec.Aboard >= 0 || !body.Npc:
                // a walking body (see Spawn) standing on the deck, a swimmer treading water, one at the top
                // of a ramp: no keys of the player's moving it
                body.WalkControls = () => (Vector3.Zero, false);
                break;
        }
    }

    /// <summary>
    /// <see cref="Drive.Follow"/>: steer at the road a speed-scaled distance ahead (pure pursuit; a
    /// two-wheeler as a bank, <c>tan φ = v²κ/g</c>, as the race pilot does), and hold
    /// <see cref="Cast.Speed"/>, slowed for the bends ahead (6 m/s² across, braking at 4 m/s² to them).
    /// The arc is searched near the last one, so a road that comes back on itself is not jumped.
    /// </summary>
    private RideInput Follow(FootPlayer body)
    {
        var line = _route!.Line;
        var pos = body.GlobalPosition;
        float best = float.MaxValue, at = float.IsNaN(_arc) ? 0f : _arc;
        for (float s = Mathf.Max(0f, at - 10f); s <= Mathf.Min(line.Length, at + 40f); s += 1f)
        {
            float d = MathX.Flat(line.PointAt(s) - pos).LengthSquared();
            if (d < best) { best = d; _arc = s; }
        }
        float speed = body.RideSpeed;
        var fwd = (-body.GlobalBasis.Z with { Y = 0 }).Normalized();
        var target = line.PointAt(Mathf.Min(line.Length, _arc + Mathf.Clamp(speed * 1.1f, 7f, 30f)));
        var to = MathX.Flat(target - pos);
        var want = to.Normalized();
        float angle = Mathf.Atan2(fwd.Cross(want).Y, fwd.Dot(want));   // + = to the left
        float steer;
        if (body.Vehicle is Motorbike or Bicycle or SnowRide)
        {
            float kappa = 2f * Mathf.Sin(angle) / Mathf.Max(to.Length(), 1f);
            float bank = Mathf.Atan(Mathf.Max(speed, 2f) * Mathf.Max(speed, 2f) * kappa / Rideable.Gravity);
            steer = Mathf.Clamp(-bank / 0.75f, -1f, 1f);
        }
        else steer = Mathf.Clamp(-angle * 2.2f, -1f, 1f);

        float limit = Spec.Speed;
        for (float d = 4f; d < Mathf.Max(30f, speed * 3f); d += 4f)
        {
            float k = Curvature(line, _arc + d);
            float corner = Mathf.Sqrt(6f / Mathf.Max(k, 1e-4f));
            limit = Mathf.Min(limit, Mathf.Sqrt(corner * corner + 2f * 4f * d));
        }
        // a stop asked for along the road: braking to it at 3 m/s², stood still past it
        if (!float.IsNaN(Spec.StopAt))
        {
            float left = _routes.StartArc(RouteKey) + Spec.StopAt - _arc;
            limit = Mathf.Min(limit, left <= 0f ? 0f : Mathf.Sqrt(2f * 3f * left));
        }
        float err = limit - speed;
        bool end = _arc > line.Length - 15f || limit <= 0.01f;
        return new RideInput(end ? 0f : Mathf.Clamp(err * 0.35f, 0f, 1f), end ? 1f : Mathf.Clamp(-err * 0.3f, 0f, 1f), steer, false,
            Handbrake: end && speed < 0.5f);
    }

    /// <summary>How sharply the line bends at arc <paramref name="s"/>, 1/m.</summary>
    private static float Curvature(RaceLine line, float s)
    {
        var a = MathX.Flat(line.PointAt(s) - line.PointAt(s - 4f));
        var b = MathX.Flat(line.PointAt(s + 4f) - line.PointAt(s));
        if (a.LengthSquared() < 0.01f || b.LengthSquared() < 0.01f) return 0f;
        return Mathf.Abs(Mathf.Atan2(a.Cross(b).Y, a.Dot(b))) / 8f;
    }

    /// <summary>Each of <see cref="Cast.Lines"/>' mouth, built at the first frame.</summary>
    private Avatar.Face.LipLine[]? _lips;

    /// <summary>The line's shut mouth is held this long after it, s: the eased face has closed before the mood takes over.</summary>
    private const double LipTail = 0.2;

    /// <summary>A recorded line's lips are read this far ahead, s: the face eases a frame or two behind.</summary>
    private const double VoiceLead = 0.05;

    /// <summary>The film's recorded voice, if any: set by the director.</summary>
    public VoiceTrack? Voice { get; set; }

    /// <summary>The lips at <paramref name="t"/> seconds of the film: from that time alone, so a re-render is the same.</summary>
    public void Speak(double t)
    {
        if (Spec.Lines is not { } lines || Body == null || !GodotObject.IsInstanceValid(Body)) return;
        if (_lips == null)
        {
            _lips = new Avatar.Face.LipLine[lines.Count];
            for (int i = 0; i < lines.Count; i++)
                _lips[i] = Voice?.Find(lines[i].Text) is { } clip
                    ? new(lines[i].Text, clip.Seconds, clip.Speech)
                    : new(lines[i].Text, lines[i].Seconds);
        }
        Body.FilmLips = null;
        for (int i = 0; i < lines.Count; i++)
            if (t >= lines[i].T && t < lines[i].T + _lips[i].Seconds + LipTail)
                Body.FilmLips = _lips[i].Sample(t - lines[i].T + (Voice == null ? 0 : VoiceLead));
    }

    /// <summary>Its pilot's state for another car's racecraft.</summary>
    public AutoPilot? Pilot => _pilot;

    /// <summary>One physics step while it moves: the clock its scripts read, and its travel frame.</summary>
    public void Step(double dt, int shot)
    {
        if (Body == null || !GodotObject.IsInstanceValid(Body)) return;
        if (_moving >= 0) _moving += dt;
        if (Ready && Body.HeldItemId != Spec.Item) Body.HeldItemId = Spec.Item;
        if (Ready && Spec.Use != null) Body.ItemAction = _moving >= 0 && Spec.Use(_moving) ? 2 : 0;
        if (Ready && Spec.Fight != null)
        {
            int pose = Spec.Fight(System.Math.Max(_moving, 0));
            if (pose != _fightShown) Body.FightPose = _fightShown = pose;
        }
        if (Ready && Spec.Ufo != null && Body.Saucer is { } saucer)
        {
            var sw = Spec.Ufo(System.Math.Max(_moving, 0));
            saucer.SetBeam(sw.Beam);
            saucer.SetLights(sw.Lights);
            saucer.SetRamp(sw.Ramp);
            saucer.SetLegs(sw.Legs);
        }
        if (Ready && Spec.Cues != null) ShowCue(Body);
        if (Body.BackItemId != 0) Body.BackItemId = 0;
        var v = Body.IsFlying ? Body.Flight.Velocity : Body.Ride == RideKind.OnFoot ? Body.Velocity : Body.WorldVelocity;
        var flat = v with { Y = 0 };
        var want = flat.Length() > 2f ? flat.Normalized() : (-Body.GlobalBasis.Z with { Y = 0 }).Normalized();
        _ahead = _ahead.Slerp(want, Mathf.Clamp((float)dt * 4f, 0f, 1f)).Normalized();
        if (Log && _moving >= 0 && _moving - _logged >= 0.5)
        {
            _logged = _moving;
            var g = _origin.ToGlobal(Body.GlobalPosition);
            string arc = _pilot != null ? $" arc {_pilot.Arc:F0} m" : !float.IsNaN(_arc) ? $" arc {_arc:F0} m" : "";
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[trailer] shot {shot} t={_moving:F1} actor {Index} {Body.Ride} at {g.Lv95.E:F0},{g.Lv95.N:F0} alt {g.Alt:F0} {v.Length() * 3.6f:F0} km/h{arc}"));
        }
    }

    private void ShowCue(FootPlayer body)
    {
        var cues = Spec.Cues!;
        ActorCue? now = null;
        for (int i = 0; i < cues.Count && cues[i].T <= System.Math.Max(_moving, 0); i++) now = cues[i];
        if (now == null) return;
        int dance = 0;
        if (now.Emote is { } name)
        {
            int emote = Avatar.HumanMeshBuilder.EmoteIndex(name);
            if (emote >= 0) dance = FootPlayer.EmoteDanceBase + emote;
            else if (_moving < 0) GD.PrintErr($"[trailer] actor {Index}: no emote \"{name}\"");
        }
        if (body.DanceId != dance) body.DanceId = dance;
        // a held face lapses after a few seconds: held again while its cue lasts
        if (body.HeldFace != (int)now.Face) body.SetHeldFace(now.Face);
    }

    /// <summary>
    /// The driver's eye in the world and the way it looks, as the cockpit camera has it: the rig's
    /// <c>EyeFrame</c> on the vehicle's body (so the dash stays put when the nose dips); else the
    /// ride's first-person eye on the body.
    /// </summary>
    public (Vector3 Eye, Vector3 Ahead)? Seat
    {
        get
        {
            if (Body == null || !GodotObject.IsInstanceValid(Body) || Body.Vehicle is not { } ride) return null;
            if (Body.Visual is { } visual
                && ((visual as Avatar.CarRig)?.EyeFrame ?? (visual as Avatar.HeavyRig)?.EyeFrame) is { } frame)
            {
                var eye = visual.GlobalTransform * frame;
                return (eye.Origin, (-eye.Basis.Z).Normalized());
            }
            return (Body.GlobalTransform * ride.FirstPersonEye, (-Body.GlobalBasis.Z).Normalized());
        }
    }

    /// <summary>Its position and flat travel direction, for actor-relative camera keys.</summary>
    public (Vector3 At, Vector3 Ahead)? Frame =>
        Body != null && GodotObject.IsInstanceValid(Body) ? (Body.GlobalPosition, _ahead) : null;

    public void Free()
    {
        if (Body != null && GodotObject.IsInstanceValid(Body)) Body.QueueFree();
        Body = null;
    }
}

/// <summary>
/// The roads a shot's actors drive, built once per name on a worker (<see cref="RaceRoute.BuildAsync"/>)
/// from the first actor's spot toward its <see cref="Cast.Toward"/> (or the way it faces).
/// </summary>
public sealed class RouteBook
{
    public enum State { Building, Ready, None }

    private readonly Dictionary<string, (State State, RaceRoute? Route, float Start)> _routes = new();
    private readonly int _shot;

    public RouteBook(int shot) => _shot = shot;

    public State Get(string key, Cast spec, ChunkManager chunks, WorldOrigin origin)
    {
        if (_routes.TryGetValue(key, out var entry)) return entry.State;
        if (chunks.Source is not { } source) return State.Building;
        var at = origin.ToWorld(spec.At.E, spec.At.N, 0);
        var far = spec.Toward ?? spec.At.TowardTrue(spec.Heading, 400f);
        var toward = origin.ToWorld(far.E, far.N, 0);
        _routes[key] = (State.Building, null, 0f);
        var frame = origin.Frame;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            var route = await RaceRoute.BuildAsync(source, frame, at, toward: toward);
            Callable.From(() =>
            {
                if (route == null) { _routes[key] = (State.None, null, 0f); return; }
                // the arc the actors' own arcs count from: the route's point nearest the spot
                var pts = route.Line.Points;
                int k = Enumerable.Range(0, pts.Count).MinBy(i => MathX.Flat(pts[i] - at).LengthSquared());
                _routes[key] = (State.Ready, route, route.Line.Arc[k]);
                GD.Print($"[trailer] road '{key}': {route.Class}, {route.Length:F0} m, the spot at {route.Line.Arc[k]:F0} m");
                if (Actor.Log) Dump(key, route, frame);
            }).CallDeferred();
        });
        return State.Building;
    }

    /// <summary>The route's line every 5 m in LV95 with its arc, to place a camera along it.</summary>
    private void Dump(string key, RaceRoute route, OriginFrame frame)
    {
        string dir = ProjectSettings.GlobalizePath("res://test_output/trailer/routes");
        Directory.CreateDirectory(dir);
        using var w = new StreamWriter(Path.Combine(dir, $"shot{_shot:00}_{key.Replace('#', 'a')}.csv"));
        w.WriteLine("arc,e,n,alt");
        for (float s = 0; s < route.Line.Length; s += 5f)
        {
            var g = frame.ToGlobal(route.Line.PointAt(s));
            w.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{s:F0},{g.Lv95.E:F1},{g.Lv95.N:F1},{g.Alt:F1}"));
        }
    }

    public RaceRoute? Route(string key) => _routes.TryGetValue(key, out var e) ? e.Route : null;

    /// <summary>A point on road <paramref name="key"/>: <c>at.Z</c> m along it from its spot, <c>at.X</c> to the right, <c>at.Y</c> over the ground.</summary>
    public Vector3? Point(string key, Vector3 at, ChunkManager chunks)
    {
        if (Route(key) is not { } route) return null;
        float s = Mathf.Clamp(StartArc(key) + at.Z, 0f, route.Line.Length);
        var p = route.Line.PointAt(s);
        var fwd = MathX.Flat(route.Line.PointAt(s + 2f) - route.Line.PointAt(Mathf.Max(0f, s - 2f))).Normalized();
        var right = fwd.Cross(Vector3.Up).Normalized();
        p += right * at.X;
        float g = chunks.Ground.TryGetSurface(p, out float h) ? h : p.Y;
        return p with { Y = Mathf.Max(g, p.Y) + at.Y };
    }
    public float StartArc(string key) => _routes.TryGetValue(key, out var e) ? e.Start : 0f;
}
