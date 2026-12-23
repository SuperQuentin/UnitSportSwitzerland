using Godot;
using UnitSport.Audio;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Terrain.Format.Airports;
using static UnitSport.Avatar.A320Layout;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// What a peer draws, hears and bumps into of air traffic: from afar one plain mesh and its lamps, the whole aircraft near the camera,
/// nothing where a body stands for it (<c>VehicleBody.Rail.cs</c>, which draws itself).
/// </summary>
public partial class AirTraffic
{
    /// <summary>The whole model within this of the camera, m, for so many at most; none drawn at all past <see cref="Sight"/>.</summary>
    private const float Whole = 600f, WholeOut = 750f, Sight = 16_000f, GroundSight = 7000f;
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
    private double _time;

    public override void _Process(double delta)
    {
        if (Headless || _ground.Origin is not { } origin || GetViewport().GetCamera3D() is not { } camera) return;
        long t0 = Begin();
        double now = Clock;
        var eye = camera.GlobalPosition;
        _time += delta;
        _madeOne = false;
        foreach (var f in _fields)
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
            double wheelbase = AirFrame.For(AircraftCode.C).Wheelbase * c.Card.Scale;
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
            if (_madeOne) return;
            _madeOne = true;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            d = c.Drawn = Make(c.Card);
            Took("a plain one", t0);
        }
        d.Distance = distance;
        d.Seen = true;
        var there = new Transform3D(attitude.Scaled(Vector3.One * c.Card.Scale), at);
        if (d.At != there) d.Root.GlobalTransform = d.At = there;
        if (d.Rig is { } rig)
        {
            rig.Show(LookOf(s), dt);
            return;
        }
        bool gear = (s.Look & TrafficLook.GearDown) != 0;
        if (d.Gear.Visible != gear) d.Gear.Visible = gear;
        Lamps(d, s.Look, distance, c.Card);
    }

    private static AirlinerLook LookOf(in AircraftSample s) => new()
    {
        Gear = (s.Look & TrafficLook.GearDown) != 0 ? 1f : 0f, Flaps = s.Flaps, FlapLever = s.Flaps, Spoilers = (s.Look & TrafficLook.Spoilers) != 0 ? 1f : 0f,
        Spool = s.Spool, Lights = Lights(s.Look), Doors = Doors(s.Look), Airborne = (s.Look & TrafficLook.Airborne) != 0,
        GearLever = (s.Look & TrafficLook.GearDown) != 0, Reverse = (s.Look & TrafficLook.Reverse) != 0, Lit = (s.Look & TrafficLook.Engines) != 0 ? 2 : 0, Power = true,
    };

    // ---- the plain one --------------------------------------------------------------------------------

    private static readonly (Vector3 At, TrafficLook When, int Colour, float Size)[] LampAt =
    [
        (new(-WingTipX, 4.6f, -(WingTipTrailingZ - 0.4f)), TrafficLook.Nav, 0, 0.3f), (new(WingTipX, 4.6f, -(WingTipTrailingZ - 0.4f)), TrafficLook.Nav, 1, 0.3f),
        (new(0f, FinTopY - 0.4f, -(FinTopRearZ - 0.1f)), TrafficLook.Nav, 2, 0.25f), (new(0f, TopY + 0.1f, -3.5f), TrafficLook.Beacon, 0, 0.35f),
        (new(-WingTipX, 3.9f, -(WingTipTrailingZ - 0.2f)), TrafficLook.Strobe, 2, 0.5f), (new(WingTipX, 3.9f, -(WingTipTrailingZ - 0.2f)), TrafficLook.Strobe, 2, 0.5f),
        (new(-2.7f, 2.9f, -6.6f), TrafficLook.Landing, 2, 0.55f), (new(2.7f, 2.9f, -6.6f), TrafficLook.Landing, 2, 0.55f),
    ];

    private static BoxMesh? _lamp;
    private static StandardMaterial3D[]? _lampPaint;

    private Drawn Make(AircraftCard card)
    {
        var root = new Node3D { Name = $"Aircraft{card.Number}" };
        MeshInstance3D Mesh(string name, Mesh mesh) => new() { Name = name, Mesh = mesh, MaterialOverride = HumanMeshBuilder.FigureMaterial() };
        var hull = Mesh("Hull", A320MeshBuilder.Far(AirTrafficLivery.Of(card.Airline)));
        var gear = Mesh("Gear", A320MeshBuilder.FarGear());
        root.AddChild(hull);
        root.AddChild(gear);
        _lamp ??= new BoxMesh { Size = Vector3.One };
        _lampPaint ??= [Paint(new Color(1f, 0.1f, 0.08f)), Paint(new Color(0.1f, 1f, 0.2f)), Paint(new Color(1f, 1f, 0.95f))];
        var lamps = new MeshInstance3D[LampAt.Length];
        for (int i = 0; i < lamps.Length; i++)
        {
            lamps[i] = new MeshInstance3D
            {
                Name = $"Lamp{i}", Mesh = _lamp, MaterialOverride = _lampPaint[LampAt[i].Colour], Position = LampAt[i].At, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(lamps[i]);
        }
        AddChild(root);
        return new Drawn { Root = root, Hull = hull, Gear = gear, Lamps = lamps };

        static StandardMaterial3D Paint(Color c) => new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c, DisableFog = true };
    }

    /// <summary>A lamp is seen from far beyond where its glass is a pixel: it grows with the distance. The landing lights only from in front.</summary>
    private void Lamps(Drawn d, TrafficLook look, float distance, AircraftCard card)
    {
        double t = _time + card.Number * 0.37;
        // their size follows the distance, by steps nobody sees
        bool resize = Mathf.Abs(distance - d.LampsFor) > d.LampsFor * 0.03f;
        if (resize) d.LampsFor = distance;
        for (int i = 0; i < LampAt.Length; i++)
        {
            var (_, when, _, size) = LampAt[i];
            bool on = (look & when) != 0 && (when != TrafficLook.Beacon || t % 1.1 < 0.18) && (when != TrafficLook.Strobe || t % 1.3 is < 0.06 or > 0.16 and < 0.22);
            bool was = (d.On >> i & 1) != 0;
            var lamp = d.Lamps[i];
            if (was != on) { lamp.Visible = on; d.On ^= 1 << i; }
            if (on && (resize || !was)) lamp.Scale = Vector3.One * Mathf.Max(size, distance * size * 0.0045f) / card.Scale;
        }
    }

    // ---- the whole one ---------------------------------------------------------------------------------

    /// <summary>Now and then: which are drawn whole, the nearest first, one new one at a time; and whose engines are heard.</summary>
    private void Pick()
    {
        _near.Clear();
        foreach (var f in _fields)
            foreach (var c in f.Craft.Values)
                if (c.Drawn is { } d && d.Distance < WholeOut) _near.Add(c);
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
            if (d.Rig != null || !d.Seen || d.Distance > Whole) continue;
            var tail = AirTrafficLivery.Of(c.Card.Airline);
            if (!A320Models.Ready(tail)) continue;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var rig = d.Rig = AirlinerRig.CreateA320(tail, shared: true);
            d.Root.AddChild(rig);
            rig.Show(LookOf(c.Track.At(Clock)), 0f);
            Shown(d, false);
            Took("a whole model", t0);
            break;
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
        foreach (var c in f.Craft.Values)
        {
            if (!c.Track.Any) continue;
            bool near = false;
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
                if (c.Solid != null) { if (IsInstanceValid(c.Solid)) c.Solid.QueueFree(); (c.Solid, c.SolidAt) = (null, null); }
                continue;
            }
            // (drawn and moved from the same samples; on a server nothing else works out where it is)
            var (at, attitude) = Place(f, c, c.Track.At(now), origin, dt);
            c.Solid ??= Boxes(c.Card);
            var there = new Transform3D(attitude, at);
            if (c.SolidAt != there) (c.Solid.GlobalTransform, c.SolidAt) = (there, there);
        }
    }

    private readonly List<(float X, float Y)> _here = [];

    private AnimatableBody3D Boxes(AircraftCard card)
    {
        var body = new AnimatableBody3D { Name = $"Solid{card.Number}", SyncToPhysics = false };
        float k = card.Scale;
        void Box(Vector3 size, Vector3 at) => body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size * k }, Position = at * k });
        Box(new Vector3(3.9f, 3.9f, NoseZ - TailZ - 5f), new Vector3(0f, (TopY + BellyY) / 2, -(NoseZ + TailZ + 5f) / 2));
        Box(new Vector3(WingTipX * 2 - 3f, 0.7f, 4f), new Vector3(0f, 3.1f, -1f));
        foreach (int side in new[] { -1, 1 })
        {
            Box(new Vector3(2.2f, 2.2f, 4.6f), new Vector3(side * EngineX, EngineY, -(EngineInletZ - 2.3f)));
            Box(new Vector3(1.4f, 2f, 1.4f), new Vector3(side * MainGearX, 1f, 0f));
        }
        Box(new Vector3(0.8f, 2f, 0.9f), new Vector3(0f, 1f, -NoseGearZ));
        AddChild(body);
        return body;
    }

    // ---- to hear ---------------------------------------------------------------------------------------

    private readonly EngineSynth?[] _voices = new EngineSynth?[Voices];
    private readonly Craft?[] _voiceOf = new Craft?[Voices];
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
                voice.Set(s.Spool, s.Spool, s.Spool, (0.3f + 0.7f * s.Spool + reverse) * Mathf.Sqrt(c.Card.Scale));
            }
            else voice.Set(0f, 0f, 0f, 0f);
        }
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
                if (_voices[free] == null) AddChild(_voices[free] = new EngineSynth(EngineProfile.Turbofan, spatial: true, seed: 20 + free) { Aside = true });
            }
    }
}
