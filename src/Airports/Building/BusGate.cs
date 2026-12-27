using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The door of a gate whose passengers go by bus (#3010) or on foot (#3102): two glass leaves that slide aside for whoever comes near, from boarding until the aircraft has
/// left and while an arrival's passengers come in; from outside always, so nobody is shut out on the apron. On every peer by itself.
/// </summary>
public partial class BusGate : Node3D
{
    private const float Near = 2.6f, Speed = 1.6f;
    /// <summary>An arrival's passengers have come in after it, minutes.</summary>
    private const double ArrivalsMin = 50;

    private readonly Node3D[] _leaves = new Node3D[2];
    private CollisionShape3D _shut = null!;
    private TerminalDoor _door = null!;
    private float _open = -1, _half;
    private double _look;
    private bool _wants;
    private double _asked = double.NegativeInfinity;
    private bool _calls;
    private HashSet<string>? _stands;

    /// <summary>The building it is in; null (a plan by itself): it opens at any time.</summary>
    public TerminalPlace? Place { get; set; }
    /// <summary>The stands one walks to from it; null: those it has buses for.</summary>
    public IReadOnlyCollection<string>? Its { get; set; }
    /// <summary>Until when it is held open for people who walk through it now, on this peer's <see cref="GameClock"/>.</summary>
    public double Held { get; set; } = double.NegativeInfinity;
    public string Gate => _door.Ref ?? "";

    /// <param name="door">One of the plan's.</param>
    /// <param name="floor">Over the building's ground floor, m.</param>
    public static BusGate Create(TerminalDoor door, float floor, bool solidOnly, Material? look)
    {
        var g = new BusGate { Name = $"BusGate{door.Ref}", _door = door, _half = door.Width / 2, Transform = BridgeParts.Level(door.At, floor, door.Out) };
        for (int i = 0; i < 2 && !solidOnly; i++)
        {
            var leaf = InteriorMeshBuilder.BridgeGateLeaf(g._half, door.Height);
            var node = new Node3D { Name = $"Leaf{i}" };
            foreach (var (part, with) in new[] { (leaf.Outside, Avatar.HumanMeshBuilder.Material()), (leaf.Inside, look!) })
                if (part.Vertices.Length > 0) node.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(part, with), MaterialOverride = with, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            node.AddChild(new MeshInstance3D { Name = "Glass", Mesh = InteriorNode.BuildMesh(leaf.Glass, InteriorMeshBuilder.TerminalGlass()), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            g._leaves[i] = node;
            g.AddChild(node);
        }
        var body = new StaticBody3D { Name = "Shut" };
        body.AddChild(g._shut = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(door.Width, door.Height, 0.06f) }, Position = new Vector3(0, door.Height / 2, Slot) });
        g.AddChild(body);
        g.Set(0);
        return g;
    }

    /// <summary>How far out of the wall's line the leaves run, m.</summary>
    private const float Slot = 0.13f;

    private void Set(float open)
    {
        if (open == _open) return;
        _open = open;
        for (int i = 0; i < 2; i++)
            if (_leaves[i] is { } leaf) leaf.Transform = new Transform3D(new Basis(Vector3.Up, i * MathF.PI), new Vector3((i == 0 ? 1 : -1) * open * (_half - 0.03f), 0, Slot));
        bool off = open > 0.4f;
        if (_shut.Disabled != off) _shut.SetDeferred(CollisionShape3D.PropertyName.Disabled, off);
    }

    public float Open => _open;

    public override void _Process(double delta)
    {
        if ((_look -= delta) <= 0)
        {
            _look = 0.1;
            // for a flight's people on their way it stays open
            _wants = GameClock.Now < Held || Its == null && Place != null && Ramp.AirRamp.Instance?.Through(Place.Site.Code, Gate) == true;
            var into = GlobalTransform.AffineInverse();
            foreach (var s in PlayerSnapshot.Of(GetTree()))
            {
                var q = into * s.Pos;
                if (MathF.Abs(q.Y) > 1.5f || new Vector2(Math.Max(0, MathF.Abs(q.X) - _half * 0.6f), q.Z).LengthSquared() > Near * Near) continue;
                if (q.Z < Slot && !Calls()) continue;
                _wants = true;
                break;
            }
        }
        Set(Mathf.MoveToward(_open, _wants ? 1 : 0, (float)delta * Speed));
    }

    /// <summary>Whether a flight of this door's stands boards or comes in now; asked once a second at most.</summary>
    private bool Calls()
    {
        if (Place is not { } place) return true;
        double clock = GameClock.Now;
        if (Math.Abs(clock - _asked) < 1) return _calls;
        _asked = clock;
        if (AirportFlights.Book(place.Site.Code) is not { } book) return _calls = false;
        _stands ??= Its != null ? [.. Its] : TerminalPlace.BusGates(place.Site).Where(g => g.Value.Terminal == place.Terminal.Id && g.Value.Gate == _door.Ref).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var now = AirportFlights.Now;
        foreach (var f in book.Between(now.AddMinutes(-ArrivalsMin), now.AddMinutes(75)))
            if (!f.Cancelled && f.Stand is { } stand && _stands.Contains(stand)
                && (f.Arrives ? now >= f.Blocks && now < f.Blocks.AddMinutes(ArrivalsMin) : now >= f.At(FlightEventKind.Boarding) && now < f.Blocks)) return _calls = true;
        return _calls = false;
    }
}
