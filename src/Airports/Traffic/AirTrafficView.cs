using Godot;
using UnitSport.Audio;
using UnitSport.Airports.Fleet;
using UnitSport.Avatar;
using UnitSport.Avatar.Fleet;
using UnitSport.Core;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// What a peer draws, hears and bumps into of air traffic: from afar one plain mesh and its lamps, the whole aircraft near the camera,
/// nothing where a body stands for it (<c>VehicleBody.Rail.cs</c>, which draws itself).
/// </summary>
public partial class AirTraffic
{
    /// <summary>The whole model within this of the camera, m, for so many at most; none drawn at all past <see cref="Sight"/>.</summary>
    private const float Whole = 600f, WholeOut = 750f, Sight = 16_000f, GroundSight = 7000f, Soon = 2500f;
    private const int MostWhole = 6, Voices = 4;
    private const float Heard = 1500f, Touch = 90f;

    internal sealed class Drawn
    {
        public required Node3D Root;
        public required MeshInstance3D Hull, Gear;
        public required MeshInstance3D[] Lamps;
        public AirlinerRig? Rig;
        public float Distance = float.PositiveInfinity;
        /// <summary>What it shows now: only a change is written to its nodes.</summary>
        public Transform3D At;
        public int On;
        public float LampsFor;
        public float Cabin = -1f;
        private bool _seen = true;
        public bool Seen { get => _seen; set { if (_seen != value) Root.Visible = _seen = value; } }

        public void Free()
        {
            if (IsInstanceValid(Root)) Root.QueueFree();
        }
    }

    private static readonly bool Headless = DisplayServer.GetName() == "headless";
    private readonly List<Craft> _near = [];
    private double _pickIn;
    private bool _madeOne;
    /// <summary>One at rest is looked at anew every so many frames only: whether the camera has come near or gone (#2645). Most of an airport's are.</summary>
    private const int RestFrames = 8;
    private int _frame;
    private double _time;

    public override void _Process(double delta)
    {
        if (Headless || _ground.Origin is not { } origin || GetViewport().GetCamera3D() is not { } camera) return;
        long t0 = Begin();
        double now = Clock;
        var eye = camera.GlobalPosition;
        _time += delta;
        _madeOne = false;
        _frame++;
        foreach (var f in _fields)
            if (Engine.GetProcessFrames() > f.Woke)
                foreach (var c in f.Craft.Values) Draw(f, c, now, eye, origin, (float)delta);
        Took("drawing them", t0);
        _pickIn -= delta;
        if (_pickIn <= 0)
        {
            _pickIn = 0.25;
            Pick();
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var f in _fields) StopBars(f, now);
            Took("stop bars", t1);
        }
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var f in _fields) ShowStairs(f);
        Took("their stairs", t2);
        Cost(ref _drawMs, t0);
    }

    private readonly HashSet<int> _barsOff = [];

    /// <summary>The red bars across the taxiways before a runway: out for an aircraft with leave to pass, lit behind it again. Every peer from what it sees.</summary>
    private void StopBars(Field f, double now)
    {
        if (Airfield.AirfieldLook.Instance?.For(f.Code) is not { } look || look.Made.Plan.StopBars is not { Count: > 0 } bars) return;
        _barsOff.Clear();
        foreach (var c in f.Craft.Values)
        {
            if (!c.Track.Any) continue;
            var s = c.Track.At(now);
            if ((s.Look & TrafficLook.Leave) == 0) continue;
            double wheelbase = c.Frame.Wheelbase;
            _barsOff.Add(AirfieldMap.BarAhead(bars, new SitePoint(s.X + Math.Sin(s.Heading) * wheelbase, s.Y + Math.Cos(s.Heading) * wheelbase), s.Heading));
        }
        for (int i = 0; i < bars.Count; i++) look.SetStopBar(i, !_barsOff.Contains(i));
    }

    private void Draw(Field f, Craft c, double now, Vector3 eye, WorldOrigin origin, float dt)
    {
        if (!c.Track.Any) return;
        bool body = c.Body is { } b && IsInstanceValid(b) && b.Posed;
        if (body)
        {
            if (c.Drawn is { } d0) (d0.Seen, d0.Distance) = (false, c.Position.DistanceTo(eye));
            c.RestsOn = -1;
            return;
        }
        // one not drawn yet (its model is on its way, or it is out of sight) is looked at as seldom as one at rest: they come by the dozen
        if (c.Drawn == null && (_frame + c.Card.Number) % RestFrames != 0) return;
        var here = (_ground.Version, origin.Epoch);
        if (c.RestsOn == c.Track.Changes && c.RestsAt == here && c.Drawn is { } still && (_frame + c.Card.Number) % RestFrames != 0)
        {
            if (!still.Seen) return;
            if (still.Rig is { } parked) parked.Show(c.RestRig, dt);
            else if ((c.RestLook & Lit) != 0) Lamps(still, c.RestLook, still.Distance, c.Card.Number);
            return;
        }
        var s = c.Track.At(now);
        var (at, attitude) = Place(f, c, s, origin, dt);
        c.Position = at;
        float distance = at.DistanceTo(eye);
        bool airborne = (s.Look & TrafficLook.Airborne) != 0;
        if (distance > (airborne ? Sight : GroundSight))
        {
            if (c.Drawn is { } d1) (d1.Seen, d1.Distance) = (false, distance);
            return;
        }
        if (c.Drawn is not { } d)
        {
            // one new one a frame: an airport wakes up with dozens
            if (_madeOne || !FleetModels.FarReady(c.Dress.Type, c.Dress.Scheme)) return;
            _madeOne = true;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            d = c.Drawn = Make(c.Card.Number, c.Dress);
            Took("a plain one", t0);
        }
        d.Distance = distance;
        d.Seen = true;
        c.RestsOn = -1;
        if (c.StoodAt == here && c.Track.Rests(now)) (c.RestsOn, c.RestsAt, c.RestLook, c.RestRig) = (c.Track.Changes, here, s.Look, LookOf(s, c.Dress.Type));
        CabinLight(d, s.Look);
        var there = new Transform3D(attitude, at);
        if (d.At != there) d.Root.GlobalTransform = d.At = there;
        if (d.Rig is { } rig)
        {
            rig.Show(LookOf(s, c.Dress.Type), dt);
            return;
        }
        bool gear = (s.Look & TrafficLook.GearDown) != 0;
        if (d.Gear.Visible != gear) d.Gear.Visible = gear;
        Lamps(d, s.Look, distance, c.Card.Number);
    }

    private const TrafficLook Lit = TrafficLook.Nav | TrafficLook.Beacon | TrafficLook.Strobe | TrafficLook.Landing;

    private static AirlinerLook LookOf(in AircraftSample s, AircraftType type) => LookOf(s, type.OwnStairs ? OwnDoor(s.Look) : Doors(s.Look));

    private static AirlinerLook LookOf(in AircraftSample s, byte doors) => new()
    {
        Gear = (s.Look & TrafficLook.GearDown) != 0 ? 1f : 0f, Flaps = s.Flaps, FlapLever = s.Flaps, Spoilers = (s.Look & TrafficLook.Spoilers) != 0 ? 1f : 0f,
        Spool = s.Spool, Lights = Lights(s.Look), Doors = doors, Airborne = (s.Look & TrafficLook.Airborne) != 0,
        GearLever = (s.Look & TrafficLook.GearDown) != 0, Reverse = (s.Look & TrafficLook.Reverse) != 0, Lit = (s.Look & TrafficLook.Engines) != 0 ? 2 : 0, Power = true,
    };

    /// <summary>The light behind the cabin's windows by night: full while people come and go, dimmed for take-off and landing, hardly any in one that stands closed.</summary>
    private static void CabinLight(Drawn d, TrafficLook look)
    {
        float light = (look & (TrafficLook.DoorsOpen | TrafficLook.FrontDoor)) != 0 ? 1f
            : (look & (TrafficLook.Airborne | TrafficLook.Landing)) != 0 ? 0.3f
            : (look & (TrafficLook.Engines | TrafficLook.Beacon)) != 0 ? 0.65f : 0.05f;
        if (light == d.Cabin) return;
        d.Cabin = light;
        FleetMeshBuilder.LightCabin(d.Root, light);
    }

    // ---- the plain one --------------------------------------------------------------------------------

    /// <summary>What each lamp is lit for, its colour and its size from near; where they are is the type's (<see cref="LampsOf"/>).</summary>
    private static readonly (TrafficLook When, int Colour, float Size)[] LampKinds =
    [
        (TrafficLook.Nav, 0, 0.3f), (TrafficLook.Nav, 1, 0.3f), (TrafficLook.Nav, 2, 0.25f), (TrafficLook.Beacon, 0, 0.35f),
        (TrafficLook.Strobe, 2, 0.5f), (TrafficLook.Strobe, 2, 0.5f), (TrafficLook.Landing, 2, 0.55f), (TrafficLook.Landing, 2, 0.55f),
    ];

    private static readonly Dictionary<string, Vector3[]> LampsAt = new(StringComparer.Ordinal);

    /// <summary>Node space, in <see cref="LampKinds"/>' order: left and right on the wing's tips, the tail, the roof; the landing lights in the wing's roots.</summary>
    private static Vector3[] LampsOf(FleetShape k)
    {
        if (LampsAt.TryGetValue(k.T.Code, out var had)) return had;
        float x = k.TipX, y = k.WingY(x), rear = -(k.TipTe - 0.3f), front = -k.TipLe, tail = k.FinTop - 0.35f, land = k.RootX + 0.6f, z = 0.1f * k.T.Length;
        return LampsAt[k.T.Code] =
        [
            new(-x, y, front), new(x, y, front), new(0f, tail, -(k.FinRear(tail) - 0.1f)), new(0f, k.TopY + k.Lift(z) + 0.1f, -z),
            new(-x, y, rear), new(x, y, rear), new(-land, k.WingY(land), -k.Le(land) - 0.2f), new(land, k.WingY(land), -k.Le(land) - 0.2f),
        ];
    }

    private static BoxMesh? _lamp;
    private static StandardMaterial3D[]? _lampPaint;

    private Drawn Make(ushort number, AircraftDress dress)
    {
        var root = new Node3D { Name = $"Aircraft{number}" };
        MeshInstance3D Mesh(string name, Mesh mesh) => new() { Name = name, Mesh = mesh, MaterialOverride = FleetMeshBuilder.FarMaterial(dress.Type, dress.Scheme) };
        var hull = Mesh("Hull", FleetMeshBuilder.Far(dress.Type, dress.Scheme));
        var gear = Mesh("Gear", FleetMeshBuilder.FarGear(dress.Type));
        root.AddChild(hull);
        root.AddChild(gear);
        Paints();
        var lamps = new MeshInstance3D[LampKinds.Length];
        var at = LampsOf(FleetShape.Of(dress.Type));
        for (int i = 0; i < lamps.Length; i++)
        {
            lamps[i] = new MeshInstance3D
            {
                Name = $"Lamp{i}", Mesh = _lamp, MaterialOverride = _lampPaint![LampKinds[i].Colour], Position = at[i], Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(lamps[i]);
        }
        AddChild(root);
        return new Drawn { Root = root, Hull = hull, Gear = gear, Lamps = lamps };
    }

    /// <summary>What every plain one shares.</summary>
    private static void Paints()
    {
        HumanMeshBuilder.VehicleMaterial();
        _lamp ??= new BoxMesh { Size = Vector3.One };
        _lampPaint ??= [Paint(new Color(1f, 0.1f, 0.08f)), Paint(new Color(0.1f, 1f, 0.2f)), Paint(new Color(1f, 1f, 0.95f))];

        static StandardMaterial3D Paint(Color c) => new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c, DisableFog = true };
    }

    /// <summary>A lamp is seen from far beyond where its glass is a pixel: it grows with the distance. The landing lights only from in front.</summary>
    private void Lamps(Drawn d, TrafficLook look, float distance, ushort number)
    {
        double t = _time + number * 0.37;
        // their size follows the distance, by steps nobody sees
        bool resize = Mathf.Abs(distance - d.LampsFor) > d.LampsFor * 0.03f;
        if (resize) d.LampsFor = distance;
        for (int i = 0; i < LampKinds.Length; i++)
        {
            var (when, _, size) = LampKinds[i];
            bool on = (look & when) != 0 && (when != TrafficLook.Beacon || t % 1.1 < 0.18) && (when != TrafficLook.Strobe || t % 1.3 is < 0.06 or > 0.16 and < 0.22);
            bool was = (d.On >> i & 1) != 0;
            var lamp = d.Lamps[i];
            if (was != on) { lamp.Visible = on; d.On ^= 1 << i; }
            if (on && (resize || !was)) lamp.Scale = Vector3.One * Mathf.Max(size, distance * size * 0.0045f);
        }
    }

    // ---- the whole one ---------------------------------------------------------------------------------

    /// <summary>Now and then: which are drawn whole, the nearest first, one new one at a time; and whose engines are heard.</summary>
    private void Pick()
    {
        _near.Clear();
        if (FleetModels.Restyled()) Redraw();
        foreach (var f in _fields)
            foreach (var c in f.Craft.Values)
            {
                if (c.Drawn is not { } d) continue;
                if (d.Distance < WholeOut) _near.Add(c);
                // meshed on a worker before it is near enough to be drawn whole
                else if (d.Distance < Soon) FleetModels.Ready(c.Dress.Type, c.Dress.Scheme);
            }
        _near.Sort(static (a, b) => a.Drawn!.Distance.CompareTo(b.Drawn!.Distance));
        for (int i = 0; i < _near.Count; i++)
        {
            var d = _near[i].Drawn!;
            if (d.Rig != null && (i >= MostWhole + 2 || !d.Seen)) Unrig(d);
        }
        foreach (var f in _fields)
            foreach (var c in f.Craft.Values)
                if (c.Drawn is { Rig: not null } d && d.Distance >= WholeOut) Unrig(d);
        for (int i = 0; i < _near.Count && i < MostWhole; i++)
        {
            var c = _near[i];
            var d = c.Drawn!;
            if (d.Rig != null || !d.Seen || d.Distance > Whole || !FleetModels.Ready(c.Dress.Type, c.Dress.Scheme)) continue;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var rig = d.Rig = AirlinerRig.CreateFleet(c.Dress.Type, c.Dress.Scheme);
            d.Root.AddChild(rig);
            rig.Show(LookOf(c.Track.At(Clock), c.Dress.Type), 0f);
            d.Cabin = -1f;
            CabinLight(d, c.Track.At(Clock).Look);
            Shown(d, false);
            Took("a whole model", t0);
            break;
        }
    }

    /// <summary>Another style has other models: each comes back as they are made.</summary>
    private void Redraw()
    {
        foreach (var f in _fields)
            foreach (var c in f.Craft.Values)
            {
                c.Drawn?.Free();
                (c.Drawn, c.StairsDrawn, c.RestsOn) = (null, null, -1);
            }
    }

    private static void Shown(Drawn d, bool plain)
    {
        d.Hull.Visible = d.Gear.Visible = plain;
        if (plain) return;
        foreach (var l in d.Lamps) l.Visible = false;
        d.On = 0;
    }

    private static void Unrig(Drawn d)
    {
        d.Rig?.QueueFree();
        d.Rig = null;
        Shown(d, true);
    }

    // ---- to bump into ----------------------------------------------------------------------------------

    /// <summary>Every peer: one with no body is solid where a player is near it, whoever's player that is.</summary>
    private void Solids(Field f, WorldOrigin origin, double now, float dt)
    {
        _madeSolid = false;
        foreach (var c in f.Craft.Values)
        {
            if (!c.Track.Any) continue;
            bool near = false;
            StairsStand(c);
            if (c.Body == null)
            {
                var last = c.Track.Last;
                if ((last.Look & TrafficLook.Airborne) == 0 || last.H < 30f)
                    foreach (var (x, y) in _here)
                    {
                        float dx = x - last.X, dy = y - last.Y;
                        if (dx * dx + dy * dy < Touch * Touch) { near = true; break; }
                    }
            }
            if (!near)
            {
                if (c.Solid != null) { if (IsInstanceValid(c.Solid)) c.Solid.QueueFree(); (c.Solid, c.SolidAt, c.SolidStairs) = (null, null, null); }
                continue;
            }
            // (drawn and moved from the same samples; on a server nothing else works out where it is)
            var (at, attitude) = Place(f, c, c.Track.At(now), origin, dt);
            if (c.Solid == null)
            {
                // one new one a step: walking up to a row of them, or landing by it, brought several at once (#2937)
                if (_madeSolid) continue;
                _madeSolid = true;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                c.Solid = Boxes(c.Card.Number, c.Dress.Type);
                Took("a solid one", t0);
            }
            var there = new Transform3D(attitude, at);
            if (c.SolidAt != there) (c.Solid.GlobalTransform, c.SolidAt) = (there, there);
            SolidStairs(c);
        }
    }

    private readonly List<(float X, float Y)> _here = [];
    private bool _madeSolid;

    private AnimatableBody3D Boxes(ushort number, AircraftType t)
    {
        var body = new AnimatableBody3D { Name = $"Solid{number}", SyncToPhysics = false };
        var k = FleetShape.Of(t);
        void Box(Vector3 size, Vector3 at) => body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Position = at });
        // the barrel, short of the tail's cone; the wing's middle, short of its tips
        float rear = k.TailZ + 0.13f * t.Length, wing = 0.65f * k.TipX;
        Box(new Vector3(t.Width, t.Depth, k.NoseZ - rear), new Vector3(0f, k.CentreY, -(k.NoseZ + rear) / 2));
        Box(new Vector3(t.Span - 3f, 0.7f, 0.11f * t.Length), new Vector3(0f, k.WingY(0.4f * k.TipX), -(k.Le(wing) + k.Te(wing)) / 2));
        float leg = 2f * t.WheelRadius, bogie = Mathf.Max(1.4f, t.Wheels / 2 * 2.35f * t.WheelRadius);
        foreach (int side in new[] { -1, 1 })
        {
            foreach (var e in t.Engines)
                Box(new Vector3(e.Diameter, e.Diameter, e.Length), new Vector3(side * e.Out, e.Clearance + (t.Propellers ? 0f : e.Diameter / 2), -(k.Z(e.Inlet) - e.Length / 2)));
            Box(new Vector3(2.4f * t.WheelRadius, Mathf.Max(2f, leg), bogie), new Vector3(side * t.Track / 2, Mathf.Max(1f, t.WheelRadius), 0f));
        }
        Box(new Vector3(0.8f, 2f, 0.9f), new Vector3(0f, 1f, -t.Wheelbase));
        AddChild(body);
        return body;
    }

    // ---- to hear ---------------------------------------------------------------------------------------

    private readonly EngineSynth?[] _voices = new EngineSynth?[Voices];
    private readonly Craft?[] _voiceOf = new Craft?[Voices];
    private readonly bool[] _propellers = new bool[Voices];
    private double _listenIn;

    /// <summary>The nearest few with their engines running; one that has a body sounds by itself.</summary>
    private void Hear(double now, double delta)
    {
        if (Headless || !Systems.On(Systems.Audio) || !Ears.Ready) return;
        _listenIn -= delta;
        if (_listenIn <= 0)
        {
            _listenIn = 0.5;
            Assign(now);
        }
        for (int i = 0; i < Voices; i++)
        {
            if (_voices[i] is not { } voice) continue;
            if (_voiceOf[i] is { Track.Any: true, Body: null } c && c.Track.At(now) is var s && (s.Look & TrafficLook.Engines) != 0)
            {
                voice.GlobalPosition = c.Position + new Vector3(0f, 2f, 0f);
                float reverse = (s.Look & TrafficLook.Reverse) != 0 ? 0.25f : 0f;
                voice.Set(s.Spool, s.Spool, s.Spool, (0.3f + 0.7f * s.Spool + reverse) * Loudness(c.Dress.Type));
            }
            else voice.Set(0f, 0f, 0f, 0f);
        }
    }

    /// <summary>By its size, an A320's 1.</summary>
    private static float Loudness(AircraftType t) => Mathf.Clamp(Mathf.Sqrt(t.Length / 37.6f), 0.6f, 1.4f);

    /// <summary>Jets and propellers sound of their own: a voice is made anew when it goes from one to the other.</summary>
    private void Voice(int i, bool propellers)
    {
        if (_voices[i] != null && _propellers[i] == propellers) return;
        _voices[i]?.QueueFree();
        _propellers[i] = propellers;
        AddChild(_voices[i] = new EngineSynth(propellers ? EngineProfile.Turboprop : EngineProfile.Turbofan, spatial: true, seed: 20 + i) { Aside = true });
    }

    private void Assign(double now)
    {
        var ear = Ears.Position;
        // those it follows already are kept while they are near: a voice handed over is heard to jump
        for (int i = 0; i < Voices; i++)
            if (_voiceOf[i] is { } old && (old.Body != null || old.Gone || old.Position.DistanceTo(ear) > Heard * 1.2f)) _voiceOf[i] = null;
        foreach (var f in _fields)
            foreach (var c in f.Craft.Values)
            {
                if (c.Body != null || !c.Track.Any || (c.Track.Last.Look & TrafficLook.Engines) == 0 || Array.IndexOf(_voiceOf, c) >= 0) continue;
                float d = c.Position.DistanceTo(ear);
                if (d > Heard) continue;
                int free = Array.IndexOf(_voiceOf, null);
                if (free < 0)
                {
                    // the furthest gives way to one a good deal nearer
                    float most = d + 150f;
                    for (int i = 0; i < Voices; i++)
                        if (_voiceOf[i]!.Position.DistanceTo(ear) is var far && far > most) (free, most) = (i, far);
                    if (free < 0) continue;
                }
                _voiceOf[free] = c;
                Voice(free, c.Dress.Type.Propellers);
            }
    }
}
