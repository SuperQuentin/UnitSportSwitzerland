using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.People;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The two sliding doors of a jet bridge's landing (#3327): to its gate's lounge and to the stairs down to the arrivals. When they stand open follows from the
/// stand's flights (<see cref="LandingDoors"/>), so every peer has the same without a word. Whoever is on the landing gets out by the stairs' door at any hour,
/// and nobody comes in by it, open or not: it stays solid for a body on the stairs' side.
/// </summary>
public partial class TerminalLanding : Node3D
{
    /// <summary>How near on the landing somebody opens the stairs' door when it is shut, how fast the leaves go, and how near an eye has to be for the flights to be asked.</summary>
    private const float Near = 1.3f, Speed = 1.6f, EyeM = 80;
    /// <summary>The leaves run this far past the wall's line; a body is through this far past them.</summary>
    private const float Slot = 0.11f, Past = 0.45f;

    private sealed class Leaves
    {
        public required Node3D Node;
        public required TerminalDoor Door;
        public readonly Node3D?[] Leaf = new Node3D?[2];
        public required StaticBody3D Body;
        public required CollisionShape3D Shape;
        public float Open = -1;
        public float Half => Door.Width / 2;
    }

    private Leaves _gate = null!, _stairs = null!;
    private readonly List<FootPlayer> _through = [];
    private HashSet<string> _stands = [];
    private double _look, _asked = double.NegativeInfinity;
    private bool _wantsGate, _wantsStairs;
    private LandingDoors _said;

    /// <summary>The building it is in; null (a plan by itself): both doors shut, but for who wants out.</summary>
    public TerminalPlace? Place { get; set; }
    /// <summary>Told by a check instead of the flights.</summary>
    public LandingDoors? Told { get; set; }
    /// <summary>Till when the stairs' door stays aside for one of the crowd who just came off the bridge (<see cref="GameClock.Now"/>): only its leaves, no body gets by for it.</summary>
    public double Held { get; set; }
    /// <summary>The gate's door in the plan.</summary>
    public int Door { get; private set; }
    public LandingDoors Said => Told ?? _said;
    /// <summary>How far the two doors are open, 0 to 1.</summary>
    public (float Gate, float Stairs) Open => (_gate.Open, _stairs.Open);
    /// <summary>The middle of its floor, in the building's frame.</summary>
    public Vector3 Middle { get; private set; }

    public static TerminalLanding Create(TerminalPlan plan, int door, float floor, bool solidOnly, Material? look)
    {
        var l = plan.LandingAt(door)!;
        var its = new TerminalLanding
        {
            Name = $"Landing{door}", Door = door, _stands = plan.Gates.Where(g => g.Door == door).Select(g => g.Stand).ToHashSet(StringComparer.Ordinal),
            Middle = new Vector3(l.Middle.X, floor, l.Middle.Y),
        };
        its._gate = its.Make("Gate", plan.WayTo(door), floor, solidOnly, look);
        its._stairs = its.Make("Stairs", plan.Doors.Find(d => d.From == l.Id && d.To >= 0 && d.To != l.Id)!, floor, solidOnly, look);
        its.Set(its._gate, 0);
        its.Set(its._stairs, 0);
        return its;
    }

    private Leaves Make(string name, TerminalDoor door, float floor, bool solidOnly, Material? look)
    {
        var node = new Node3D { Name = name, Transform = BridgeParts.Level(door.At, floor, door.Out) };
        var body = new StaticBody3D { Name = "Shut" };
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(door.Width, door.Height, 0.06f) }, Position = new Vector3(0, door.Height / 2, Slot) };
        body.AddChild(shape);
        node.AddChild(body);
        var l = new Leaves { Node = node, Door = door, Body = body, Shape = shape };
        for (int i = 0; i < 2 && !solidOnly; i++)
        {
            var leaf = InteriorMeshBuilder.BridgeGateLeaf(l.Half, door.Height);
            var n = new Node3D { Name = $"Leaf{i}" };
            foreach (var (part, with) in new[] { (leaf.Outside, Avatar.HumanMeshBuilder.Material()), (leaf.Inside, look!) })
                if (part.Vertices.Length > 0) n.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(part, with), MaterialOverride = with, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            n.AddChild(new MeshInstance3D { Name = "Glass", Mesh = InteriorNode.BuildMesh(leaf.Glass, InteriorMeshBuilder.TerminalGlass()), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            l.Leaf[i] = n;
            node.AddChild(n);
        }
        AddChild(node);
        return l;
    }

    /// <summary>
    /// The no entry signs on the leaves of both doors, each on the side nobody comes in from: the gate's as seen from the landing, the stairs' as seen from the stairs.
    /// </summary>
    public void Signs(StreetLanguage[] lang)
    {
        foreach (var l in new[] { _gate, _stairs })
            for (int i = 0; i < 2; i++)
            {
                if (l.Leaf[i] is not { } leaf || leaf.HasNode("NoEntry")) continue;
                // (the second leaf is the first turned round)
                var faces = i == 0 ? Vector3.Back : Vector3.Forward;
                var m = new InfoMesh();
                NoEntrySign.Draw(m, new Vector3(l.Half / 2 + 0.02f, NoEntrySign.Eye, 0) + faces * 0.02f, faces, lang);
                leaf.AddChild(new MeshInstance3D { Name = "NoEntry", Mesh = m.Commit(this), VisibilityRangeEnd = 60, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            }
    }

    private void Set(Leaves l, float open)
    {
        if (open == l.Open) return;
        l.Open = open;
        for (int i = 0; i < 2; i++)
            if (l.Leaf[i] is { } leaf) leaf.Transform = new Transform3D(new Basis(Vector3.Up, i * MathF.PI), new Vector3((i == 0 ? 1 : -1) * open * (l.Half - 0.03f), 0, Slot));
        // (the stairs' stays solid, but for those it lets through)
        if (l == _stairs) return;
        bool off = open > 0.4f;
        if (l.Shape.Disabled != off) l.Shape.SetDeferred(CollisionShape3D.PropertyName.Disabled, off);
    }

    /// <summary>A step: the bodies this peer moves, and whether anybody looks.</summary>
    /// <param name="eyes">In the building's frame.</param>
    public void Step(double delta, List<FootPlayer> bodies, List<Vector3> eyes)
    {
        if ((_look -= delta) <= 0)
        {
            _look = 0.1;
            bool seen = false;
            foreach (var e in eyes) seen |= e.DistanceSquaredTo(Middle) < EyeM * EyeM;
            if (!seen) { Set(_gate, 0); Set(_stairs, 0); (_wantsGate, _wantsStairs) = (false, false); return; }
            Ask();
            var now = Said;
            (_wantsGate, _wantsStairs) = (now.Gate, now.Stairs || !now.Gate && GameClock.Now < Held);
            var (gate, stairs) = (_gate.Node.GlobalTransform.AffineInverse(), _stairs.Node.GlobalTransform.AffineInverse());
            foreach (var s in PlayerSnapshot.Of(GetTree()))
            {
                // nothing shuts on somebody in the doorway
                if (_gate.Open > 0.1f && In(_gate, gate * s.Pos, 0.6f)) _wantsGate = true;
                var q = stairs * s.Pos;
                if (_stairs.Open > 0.1f && In(_stairs, q, 0.6f)) _wantsStairs = true;
                // who is on the landing and goes to the stairs' door gets out
                if (q.Z < Slot && MathF.Abs(q.Y) < 1.5f && new Vector2(Math.Max(0, MathF.Abs(q.X) - _stairs.Half), q.Z).LengthSquared() < Near * Near) _wantsStairs = true;
            }
        }
        Set(_gate, Mathf.MoveToward(_gate.Open, _wantsGate ? 1 : 0, (float)delta * Speed));
        Set(_stairs, Mathf.MoveToward(_stairs.Open, _wantsStairs ? 1 : 0, (float)delta * Speed));
        Pass(bodies);
    }

    private static bool In(Leaves l, Vector3 q, float deep) => MathF.Abs(q.Y) < 1.5f && MathF.Abs(q.X) < l.Half + 0.2f && MathF.Abs(q.Z - Slot) < deep;

    /// <summary>Lets the bodies on the landing through the stairs' door once it is open, and no other.</summary>
    private void Pass(List<FootPlayer> bodies)
    {
        for (int i = _through.Count - 1; i >= 0; i--)
        {
            var p = _through[i];
            if (IsInstanceValid(p) && p.IsInsideTree() && _stairs.Node.ToLocal(p.GlobalPosition) is var q && MathF.Abs(q.X) < _stairs.Half + 1.5f && q.Z > -2 && q.Z < Slot + Past && MathF.Abs(q.Y) < 2) continue;
            _through.RemoveAt(i);
            if (!IsInstanceValid(p)) continue;
            p.RemoveCollisionExceptionWith(_stairs.Body);
            _stairs.Body.RemoveCollisionExceptionWith(p);
        }
        if (_stairs.Open < 0.4f) return;
        foreach (var p in bodies)
        {
            if (!IsInstanceValid(p) || _through.Contains(p)) continue;
            var q = _stairs.Node.ToLocal(p.GlobalPosition);
            if (q.Z > Slot - 0.1f || q.Z < -1.5f || MathF.Abs(q.X) > _stairs.Half + 1 || MathF.Abs(q.Y) > 1.5f) continue;
            _through.Add(p);
            p.AddCollisionExceptionWith(_stairs.Body);
            _stairs.Body.AddCollisionExceptionWith(p);
        }
    }

    /// <summary>A check's own body, no player: past the stairs' door as one who gets off is, or no longer.</summary>
    internal void Lets(PhysicsBody3D body, bool through)
    {
        if (through) body.AddCollisionExceptionWith(_stairs.Body); else body.RemoveCollisionExceptionWith(_stairs.Body);
    }

    // ---- the viewer --------------------------------------------------------------------------------------------------------------

    /// <summary>One bridge's landing and stairwell by themselves, at the sizes the planner gives them: for the viewer.</summary>
    internal static TerminalPlan Example()
    {
        const float rise = 4.6f, deep = 5.5f, half = 2.9f, strip = 1.8f, clear = 3;
        float run = TerminalNorms.TurnedRun(rise), end = half + strip + run + 0.1f, foot = half + strip;
        var floor = new Region([new(-half - 1, -deep - 6), new(end + 1, -deep - 6), new(end + 1, 0), new(-half - 1, 0)]);
        var into = new Vector2(1, 0);
        Turn At(float z) => new(new Vector2(foot, z), Turn.Facing(into));
        return new TerminalPlan
        {
            Key = "landing", Outline = floor, Height = rise + 4,
            Levels = [new TerminalLevel(0, 0, rise - TerminalNorms.Slab), new TerminalLevel(1, rise, 4)],
            Zones =
            [
                new TerminalZone { Id = 0, Kind = ZoneKind.WayOut, Access = Access.Arrived, Level = 0, Pieces = [floor], Clear = rise - TerminalNorms.Slab },
                new TerminalZone { Id = 1, Kind = ZoneKind.Pier, Access = Access.Airside, Level = 1, Pieces = [floor], Clear = 4 },
                new TerminalZone { Id = 2, Kind = ZoneKind.Landing, Access = Access.Airside, Level = 1, Parent = 1, Room = new Rect(-half, -deep, half, 0), Clear = clear },
                new TerminalZone { Id = 3, Kind = ZoneKind.Stairwell, Access = Access.Airside, Level = 1, Parent = 1, Room = new Rect(half, -deep, end, 0), Clear = clear },
            ],
            Doors =
            [
                new TerminalDoor(DoorKind.Gate, 1, 2, TerminalDoor.Outside, default, new Vector2(0, 1), 1.6f, 2.4f, false, "1"),
                new TerminalDoor(DoorKind.Landing, 1, 1, 2, new Vector2(0, -deep), new Vector2(0, 1), 2, 2.4f, true, "1"),
                new TerminalDoor(DoorKind.Landing, 1, 2, 3, new Vector2(half, -2.4f), into, strip, 2.4f, true),
            ],
            Links =
            [
                new TerminalLink(LinkKind.Stairs, 0, 1, 0, 3, At(-0.08f - TerminalNorms.TurnedWidth / 2), TerminalNorms.TurnedWidth, run, rise, true) { Turned = At(0).AxisX.Y < 0 ? 1 : -1 },
                new TerminalLink(LinkKind.Lift, 0, 1, 0, 3, At(-0.18f - TerminalNorms.TurnedWidth - 1.2f), 2.4f, 2.4f, rise, true),
            ],
            Gates = [new TerminalGate("1", "1", true, Access.Airside, 1, 0, 180, true, 0)],
        };
    }

    /// <summary>It with its doors as they stand at one time, and its signs.</summary>
    internal static TerminalLanding Shown(TerminalPlan plan, LandingDoors doors, StreetLanguage[] lang)
    {
        var l = Create(plan, 0, plan.Levels[1].Y, solidOnly: false, TerminalBuilding.EvenLook());
        l.Set(l._gate, doors.Gate ? 1 : 0);
        l.Set(l._stairs, doors.Stairs ? 1 : 0);
        InfoMesh.Warm();
        l.Signs(lang);
        return l;
    }

    /// <summary>What the flights of its stand say; asked once a second at most.</summary>
    private void Ask()
    {
        if (Place is not { } place || Told != null) return;
        double clock = GameClock.Now;
        if (Math.Abs(clock - _asked) < 1) return;
        _asked = clock;
        _said = default;
        if (AirportFlights.Book(place.Site.Code) is not { } book) return;
        var now = AirportFlights.Now;
        _said = LandingDoors.At(book.Between(now.AddHours(-3), now.AddHours(3)).Where(f => !f.Cancelled && f.Stand != null && _stands.Contains(f.Stand)), id => book.Find(id, now), now);
    }
}
